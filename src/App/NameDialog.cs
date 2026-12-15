using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AtmosTemps;

// This immutable packet survives a display pause, a rotation or a renderer
// restart. The streaming thread only needs to compare object references.
internal sealed class NamePlate
{
    internal string Text { get; }
    internal readonly byte[] Packet;

    internal NamePlate(string text)
    {
        Text=text;
        using var bitmap=NameArtwork.Draw(text);
        using var png=new MemoryStream();
        bitmap.Save(png,ImageFormat.Png);
        if(png.Length>196608)throw new InvalidDataException("The PC name image is too large.");
        byte[] header=Encoding.ASCII.GetBytes("title "+png.Length.ToString(CultureInfo.InvariantCulture)+"\n");
        Packet=new byte[header.Length+png.Length];
        header.CopyTo(Packet,0);
        png.GetBuffer().AsSpan(0,(int)png.Length).CopyTo(Packet.AsSpan(header.Length));
    }
}

internal sealed class NameDialog : Form
{
    private readonly TextBox input;
    private readonly Label count;
    private readonly Button save;
    private readonly Panel preview;
    private Bitmap artwork;
    private readonly Action<NamePlate> apply;
    private string normalized;

    internal NameDialog(Icon icon,string current,Action<NamePlate> apply)
    {
        this.apply=apply;
        Text="PC name · Atmos Temps";
        Icon=icon;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;
        float scale=DeviceDpi/96f;
        int Px(int n)=>(int)Math.Round(n*scale);
        ClientSize=new Size(Px(480),Px(274));
        BackColor=Color.White;
        ForeColor=Color.FromArgb(22,40,58);
        Font=new Font("Segoe UI",14*scale,GraphicsUnit.Pixel);

        T Place<T>(T c,int x,int y,int w,int h) where T:Control
        {
            c.SetBounds(Px(x),Px(y),Px(w),Px(h));
            Controls.Add(c);
            return c;
        }
        preview=Place(new Panel{AccessibleName="LCD title preview",BackColor=Color.FromArgb(26,56,88)},0,0,480,80);
        preview.Paint+=(_,e)=>
        {
            var rect=preview.ClientRectangle;
            using var sky=new LinearGradientBrush(rect,Color.FromArgb(16,33,50),Color.FromArgb(44,90,133),90);
            e.Graphics.FillRectangle(sky,rect);
            if(artwork!=null)e.Graphics.DrawImage(artwork,rect);
        };
        Place(new Label{Text="PC name",Font=new Font(Font,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft},
            24,97,200,24);
        count=Place(new Label{TextAlign=ContentAlignment.MiddleRight},232,97,224,24);
        input=Place(new TextBox{AccessibleName="PC name",MaxLength=LcdName.MaxLength,Text=current},24,126,432,28);
        Place(new Label{Text="Only the name shown on the Lakeside LCD will change.",
            ForeColor=Color.FromArgb(74,95,114),TextAlign=ContentAlignment.MiddleLeft},24,156,435,26);
        Place(new Panel{BackColor=Color.FromArgb(223,231,239)},0,201,480,1);
        var reset=Place(new Button{Text="Use computer name",UseVisualStyleBackColor=true},24,219,164,34);
        var cancel=Place(new Button{Text="Cancel",UseVisualStyleBackColor=true},254,219,94,34);
        save=Place(new Button{Text="Save",BackColor=Color.FromArgb(0,105,93),ForeColor=Color.White,
            FlatStyle=FlatStyle.Flat},356,219,100,34);
        save.FlatAppearance.BorderSize=0;
        AcceptButton=save;
        CancelButton=cancel;
        input.TextChanged+=(_,_)=>RefreshPreview();
        reset.Click+=(_,_)=>{input.Text=LcdName.Suggested; input.Focus();input.SelectAll();};
        cancel.Click+=(_,_)=>Close();
        save.Click+=(_,_)=>SaveName();
        Shown+=(_,_)=>{input.Focus();input.SelectAll();};
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        bool valid=LcdName.TryNormalize(input.Text,out normalized);
        save.Enabled=valid;
        count.Text=valid?$"{input.TextLength}/{LcdName.MaxLength}":"Enter a PC name";
        count.ForeColor=valid?Color.FromArgb(74,95,114):Color.FromArgb(159,64,24);
        artwork?.Dispose();
        artwork=valid?NameArtwork.Draw(normalized):null;
        preview.Invalidate();
    }

    private void SaveName()
    {
        if(normalized==null)return;
        try
        {
            apply(new NamePlate(normalized));
            Close();
        }
        catch(Exception error)
        {
            MessageBox.Show(this,error.Message,"Could not save PC name",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){artwork?.Dispose();artwork=null;}
        base.Dispose(disposing);
    }
}
