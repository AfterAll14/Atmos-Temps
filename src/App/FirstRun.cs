using System;
using System.Drawing;
using System.Windows.Forms;

namespace AtmosTemps;

internal sealed class FirstRun : Form
{
    internal static bool Review(string acceptedRevision,Func<bool> ask,Action save)
    {
        if(acceptedRevision==ProjectNotice.Revision)return true;
        if(!ask())return false;
        save();
        return true;
    }

    internal static bool EnsureAcknowledged(bool diagnostic)
    {
        bool portable=!string.Equals(StartupTask.Folder(AppContext.BaseDirectory),
            StartupTask.RegisteredFolder(),StringComparison.OrdinalIgnoreCase);
        return Review(ProjectNotice.AcceptedRevision(portable),()=>{
            if(diagnostic)throw new InvalidOperationException(
                "Open AtmosTemps.exe once to review the disclaimer before checking sensors.");
            using var dialog=new FirstRun();
            return dialog.ShowDialog()==DialogResult.OK;
        },()=>ProjectNotice.Remember(portable));
    }

    internal FirstRun()
    {
        Text="Atmos Temps";
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        MinimizeBox=false;
        BackColor=Color.FromArgb(239,244,248);
        Icon=Icon.ExtractAssociatedIcon(System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(typeof(FirstRun).Assembly.Location),"AtmosTemps.exe"));
        using var graphics=CreateGraphics();
        float dpi=graphics.DpiX/96f;
        int Px(int size)=>(int)Math.Round(dpi*size);
        Font=new Font("Segoe UI",14*dpi,FontStyle.Regular,GraphicsUnit.Pixel);
        ClientSize=new Size(Px(610),Px(366));
        var next=new Button {
            Name="Primary",Text="Continue",Enabled=false,TabIndex=1,FlatStyle=FlatStyle.Flat,
            ForeColor=Color.White,BackColor=Color.FromArgb(212,224,231),Cursor=Cursors.Hand
        };
        next.SetBounds(Px(407),Px(308),Px(176),Px(38));
        next.FlatAppearance.BorderSize=0;
        var page=new NoticePanel(dpi,accepted=>{
            next.Enabled=accepted;
            next.BackColor=accepted?Color.FromArgb(0,105,93):Color.FromArgb(212,224,231);
        });
        var cancel=new Button {
            Text="Cancel",DialogResult=DialogResult.Cancel,TabIndex=2,BackColor=Color.White
        };
        cancel.SetBounds(Px(296),Px(308),Px(99),Px(38));
        next.Click+=(_,_)=>{ if(page.Acknowledged)DialogResult=DialogResult.OK; };
        Controls.AddRange(new Control[]{page,next,cancel});
        AcceptButton=next;
        CancelButton=cancel;
    }
}
