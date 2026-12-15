using System;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// Shared by the .NET Framework setup program and the .NET 10 tray app.
// Read only the embedded text. Never load a notice from the current directory.
internal static class ProjectNotice
{
    internal static readonly string Disclaimer=Read("DISCLAIMER.txt");
    internal static readonly string License=Read("LICENSE.txt");
    internal static readonly string Revision=Fingerprint(Disclaimer);

    private static string Read(string name)
    {
        using(var stream=typeof(ProjectNotice).Assembly.GetManifestResourceStream(name))
        using(var reader=new StreamReader(stream,Encoding.UTF8))
        {
            string value=reader.ReadToEnd().Trim().Replace("\r\n","\n");
            if(value.Length==0)throw new InvalidDataException("Missing "+name);
            return value.Replace("\n",Environment.NewLine);
        }
    }

    private static string Fingerprint(string text)
    {
        using(var hash=SHA256.Create())
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
    }

    private static string Setting(bool portable)
    {
        return portable?"PortableDisclaimer":"InstalledDisclaimer";
    }

    internal static string AcceptedRevision(bool portable)
    {
        using(var key=Registry.CurrentUser.OpenSubKey(StartupTask.InstallKey))
            return key==null ? null : key.GetValue(Setting(portable),null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    internal static void Remember(bool portable)
    {
        using(var key=Registry.CurrentUser.CreateSubKey(StartupTask.InstallKey))
            key.SetValue(Setting(portable),Revision,RegistryValueKind.String);
    }
}

// Both programs display the same complete notice with an unchecked box.
// Keep this panel compatible with the C# 5 compiler used by Setup.
internal sealed class NoticePanel : Panel
{
    private readonly CheckBox acknowledgement;
    private readonly float dpi;
    private int Px(int n) { return (int)Math.Round(n*dpi); }
    internal bool Acknowledged { get { return acknowledgement.Checked; } }

    internal NoticePanel(float scale,Action<bool> changed)
    {
        dpi=scale;
        Size=new Size(Px(610),Px(290));
        BackColor=Color.White;
        ForeColor=Color.FromArgb(22,40,58);
        Font=new Font("Segoe UI",14*dpi,FontStyle.Regular,GraphicsUnit.Pixel);
        var title=new Label {
            Text="Before you continue", TextAlign=ContentAlignment.MiddleLeft,
            Font=new Font("Segoe UI",20*dpi,FontStyle.Bold,GraphicsUnit.Pixel)
        };
        title.SetBounds(Px(26),Px(6),Px(377),Px(32));
        var license=new LinkLabel {
            Text="View MIT license", TextAlign=ContentAlignment.MiddleRight,
            LinkColor=Color.FromArgb(0,105,93),TabIndex=1
        };
        license.SetBounds(Px(409),Px(6),Px(174),Px(32));
        license.LinkClicked+=delegate { ShowLicense(); };
        var body=new TextBox {
            Name="Disclaimer", AccessibleName="Disclaimer", ReadOnly=true, Multiline=true,
            BorderStyle=BorderStyle.None, BackColor=Color.White, ForeColor=ForeColor,
            Text=ProjectNotice.Disclaimer, TabIndex=2, WordWrap=true
        };
        body.SetBounds(Px(29),Px(42),Px(553),Px(214));
        if(TextRenderer.MeasureText(body.Text,Font,new Size(body.Width-Px(8),Int32.MaxValue),
            TextFormatFlags.WordBreak|TextFormatFlags.NoPadding).Height>body.Height-Px(3))
            body.ScrollBars=ScrollBars.Vertical;
        acknowledgement=new CheckBox {
            Name="Acknowledge",Text="I have read and understand the disclaimer.",
            TabIndex=0, Checked=false, Cursor=Cursors.Hand, UseVisualStyleBackColor=true
        };
        acknowledgement.SetBounds(Px(29),Px(256),Px(554),Px(28));
        acknowledgement.CheckedChanged+=delegate { changed(Acknowledged); };
        Controls.AddRange(new Control[]{title,license,body,acknowledgement});
    }

    private void ShowLicense()
    {
        using(var dialog=new Form {
            Text="Atmos Temps · MIT license", ShowInTaskbar=false, MinimizeBox=false,
            StartPosition=FormStartPosition.CenterParent, AutoScaleMode=AutoScaleMode.None,
            Font=Font, ClientSize=new Size(Px(590),Px(440)), Padding=new Padding(Px(16))
        })
        {
            var text=new TextBox { ReadOnly=true, Multiline=true, ScrollBars=ScrollBars.Vertical,
                Text=ProjectNotice.License, Dock=DockStyle.Fill, BackColor=Color.White,
                AccessibleName="MIT license" };
            var close=new Button { Text="Close", DialogResult=DialogResult.OK,
                Dock=DockStyle.Bottom, Height=Px(38), TabIndex=0 };
            dialog.Controls.Add(text);
            dialog.Controls.Add(close);
            dialog.CancelButton=close;
            dialog.AcceptButton=close;
            dialog.Shown+=delegate { close.Focus(); };
            dialog.ShowDialog(FindForm());
        }
    }
}
