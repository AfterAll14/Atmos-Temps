using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AtmosTemps;

internal sealed class StartupMenuItem : ToolStripMenuItem
{
    private const string Label="Start at sign-in";
    private readonly Func<bool> read;
    private string readError;

    internal StartupMenuItem(Func<bool> read,Action<bool> write,Action<string> warn) : base(Label)
    {
        this.read=read;
        Click+=(_,_)=>
        {
            if(readError!=null){warn(readError);return;}
            bool next=!Checked;
            try { write(next); Checked=next; }
            catch(Exception e) { warn(e.Message); }
        };
    }

    // Read once per invocation. Don't poll the scheduler while sampling sensors.
    internal void RefreshState()
    {
        try { Checked=read(); Text=Label; readError=null; }
        catch(Exception e)
        {
            Checked=false;
            Text=Label+" (unavailable…)";
            readError=e.Message;
        }
    }
}

// WinForms owns notification icon registration, including Explorer restarts.
// A native popup puts our window into Windows menu mode for the entire interaction.
// Only the shell can decide whether the hidden-icons flyout itself stays expanded.
// NIM_SETFOCUS is a post-interaction focus request, not a way to hold that flyout.
internal sealed class TrayMenu : NativeWindow, IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip model;
    private readonly Action opening;
    private bool busy,tracking,closing;
    private string pendingTip;

    internal TrayMenu(NotifyIcon icon,ContextMenuStrip model,Action opening)
    {
        this.icon=icon;
        this.model=model;
        this.opening=opening;
        // An invisible top-level window owned by this UI thread, never Explorer.
        CreateHandle(new CreateParams {Style=unchecked((int)0x80000000),ExStyle=0x80}); // WS_POPUP, WS_EX_TOOLWINDOW
        icon.MouseUp+=OnMouseUp;
    }

    internal void SetTip(string tip)
    {
        if(busy)pendingTip=tip;
        else if(!closing)icon.Text=tip;
    }

    private void OnMouseUp(object sender,MouseEventArgs e)
    {
        if(e.Button!=MouseButtons.Right || busy || closing)return;
        busy=true;
        ToolStripMenuItem choice=null;
        try
        {
            Point anchor=Cursor.Position;
            opening();
            using var popup=new Snapshot(model.Items);
            if(closing)return;
            // Foreground ownership makes outside clicks dismiss normally. The
            // benign message after tracking also handles consecutive invocations.
            SetForegroundWindow(Handle);
            tracking=true;
            try
            {
                const uint ReturnCommand=0x100,RightButton=2,BottomAlign=0x20,RightAlign=8;
                uint align=GetSystemMetrics(40)!=0?RightAlign:0; // SM_MENUDROPALIGNMENT
                int id=TrackPopupMenuEx(popup.Root,ReturnCommand|RightButton|BottomAlign|align,
                                        anchor.X,anchor.Y,Handle,IntPtr.Zero);
                choice=popup.Command(id);
            }
            finally
            {
                tracking=false;
                PostMessageW(Handle,0,IntPtr.Zero,IntPtr.Zero); // WM_NULL
            }
        }
        catch(Win32Exception error)
        {
            MessageBox.Show(error.Message,"Atmos Temps",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        finally
        {
            busy=false;
            if(pendingTip!=null){ SetTip(pendingTip); pendingTip=null; }
        }
        if(!closing)choice?.PerformClick();
    }

    // Called on the same UI thread, including when the background worker
    // signals shutdown while TrackPopupMenuEx is pumping a nested message loop.
    internal void Dismiss()
    {
        closing=true;
        if(tracking)EndMenu();
    }

    public void Dispose()
    {
        Dismiss();
        icon.MouseUp-=OnMouseUp;
        DestroyHandle();
    }

    // Copy all labels and checkmarks once. Live updates to the status item
    // can neither resize the displayed menu nor move a command under the mouse.
    private sealed class Snapshot : IDisposable
    {
        private const uint Grayed=1,Checked=8,Popup=0x10,Separator=0x800;
        private readonly List<ToolStripMenuItem> commands=new();
        internal IntPtr Root { get; }
        internal Snapshot(ToolStripItemCollection items)=>Root=Build(items);
        internal ToolStripMenuItem Command(int id)=>id>0 && id<=commands.Count ? commands[id-1] : null;
        public void Dispose()=>DestroyMenu(Root);

        private IntPtr Build(ToolStripItemCollection items)
        {
            IntPtr menu=CreatePopupMenu();
            if(menu==IntPtr.Zero)throw new Win32Exception();
            try
            {
                foreach(ToolStripItem item in items)
                {
                    if(!item.Available)continue;
                    if(item is ToolStripSeparator)
                    {
                        if(!AppendMenuW(menu,Separator,IntPtr.Zero,null))throw new Win32Exception();
                        continue;
                    }
                    var option=(ToolStripMenuItem)item;
                    uint flags=option.Enabled?0:Grayed;
                    string label=option.Text.Replace("&","&&");
                    if(option.CheckState==CheckState.Indeterminate)label+=" (partial)";
                    else if(option.Checked)flags|=Checked;
                    if(option.HasDropDownItems)
                    {
                        IntPtr child=Build(option.DropDownItems);
                        if(!AppendMenuW(menu,flags|Popup,child,label))
                        {
                            var error=new Win32Exception();
                            DestroyMenu(child);
                            throw error;
                        }
                    }
                    else
                    {
                        commands.Add(option);
                        if(!AppendMenuW(menu,flags,new IntPtr(commands.Count),label))throw new Win32Exception();
                    }
                }
                return menu;
            }
            catch { DestroyMenu(menu); throw; } // also destroys all attached submenus
        }
    }

    // No icon, window, actual scheduled task, foreground change or visible menu.
    internal static void SelfTest()
    {
        int reads=0,writes=0,clicks=0;
        bool enabled=false,failRead=false,failWrite=false;
        string warning=null;
        using var model=new ContextMenuStrip();
        var status=new ToolStripMenuItem("CPU 42°C"){Enabled=false};
        var startup=new StartupMenuItem(
            ()=>{++reads;return failRead?throw new IOException("read"):enabled;},
            value=>{if(failWrite)throw new IOException("write");++writes;enabled=value;},
            message=>warning=message);
        var sub=new ToolStripMenuItem("Test");
        sub.DropDownItems.Add("Nested",null,(_,_)=>++clicks);
        model.Items.AddRange(new ToolStripItem[]{status,new ToolStripSeparator(),sub,startup});
        static void Require(bool pass)
        {
            if(!pass)throw new InvalidDataException("Tray menu state mismatch.");
        }
        Require(reads==0);
        startup.RefreshState();
        using(var snapshot=new Snapshot(model.Items))
        {
            status.Text="Waiting for GPU temperature";
            var text=new StringBuilder(64);
            const uint ByPosition=0x400;
            GetMenuStringW(snapshot.Root,0,text,text.Capacity,ByPosition);
            Require(text.ToString()=="CPU 42°C" && snapshot.Command(0)==null && reads==1);
            snapshot.Command(1).PerformClick();
            snapshot.Command(2).PerformClick();
            Require(clicks==1 && writes==0);
            snapshot.Command(3).PerformClick();
            Require(enabled && startup.Checked && writes==1);
        }
        failWrite=true;
        startup.PerformClick();
        Require(warning=="write" && startup.Checked && writes==1);
        failWrite=false;
        startup.PerformClick();
        Require(!enabled && !startup.Checked && writes==2);
        failRead=true;
        startup.RefreshState();
        startup.PerformClick();
        Require(warning=="read" && writes==2);
        failRead=false;
        enabled=true;
        startup.RefreshState();
        Require(startup.Checked && reads==3 && writes==2 && startup.Text=="Start at sign-in");
    }

    [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern bool AppendMenuW(IntPtr menu,uint flags,IntPtr id,string text);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr owner,IntPtr parameters);
    [DllImport("user32.dll")] private static extern bool EndMenu();
    [DllImport("user32.dll",ExactSpelling=true)] private static extern bool PostMessageW(IntPtr window,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int GetMenuStringW(IntPtr menu,uint item,StringBuilder text,int count,uint flags);
}
