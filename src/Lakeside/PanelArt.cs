using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static System.Math;
using static Glass;

internal static class Glass
{
    internal static Color C(int rgb,int a=255)=>Color.FromArgb(a,(rgb>>16)&255,(rgb>>8)&255,rgb&255);
    internal static Color Tint(Color c,int a)=>Color.FromArgb(a,c);
    internal static void Blur(Graphics g,float x,float y,float w,float h,Color c)
    {
        using var path=new GraphicsPath();path.AddEllipse(x-w,y-h,w*2,h*2);
        using var fill=new PathGradientBrush(path){CenterColor=c,SurroundColors=new[]{Tint(c,0)}};
        g.FillPath(fill,path);
    }
    internal static LinearGradientBrush Fade(float x,float y,float x2,float y2,params Color[] colors)
    {
        var b=new LinearGradientBrush(new PointF(x,y),new PointF(x2,y2),colors[0],colors[^1]);
        float[] stops=new float[colors.Length];
        for(int i=0;i<colors.Length;i++)stops[i]=(float)i/(colors.Length-1);
        b.InterpolationColors=new ColorBlend{Positions=stops,Colors=colors};
        b.WrapMode=WrapMode.TileFlipXY; return b;
    }
    // Chamfered lettering drawn specifically for the narrow panel.
    internal static void Logo(Graphics g,string word,float cx,float cy,float height,float tracking,Color ink,float aspect=1)
    {
        using var pen=new Pen(ink,2.9f){LineJoin=LineJoin.Bevel,StartCap=LineCap.Square,EndCap=LineCap.Square};
        const float advance=12;
        float total=word.Length*(advance+tracking)-tracking;
        var old=g.Save();g.TranslateTransform(cx,cy);g.ScaleTransform(height/17*aspect,height/17);g.TranslateTransform(-total/2,-7);
        void Line(params float[] p){
            PointF[] pts=new PointF[p.Length/2];for(int j=0;j<pts.Length;j++) pts[j]=new PointF(p[j*2],p[2*j+1]);g.DrawLines(pen,pts);
        }
        foreach(char a in word){
            switch(a){
                case 'G':Line(11,0,2,0,0,2,0,12,2,14,12,14,12,7,7,7);break;
                case 'C':Line(12,0,2,0,0,2,0,12,2,14,12,14);break;
                case 'P':Line(0,14,0,0,10,0,12,2,12,6,10,8,0,8);break;
                case 'U':Line(0,0,0,12,2,14,10,14,12,12,12,0);break;
            }
            g.TranslateTransform(advance+tracking,0);
        }
        g.Restore(old);
    }
    internal static void Unit(Graphics g,float x,float y,float h,Color c)
    {
        Logo(g,"C",x+h*.31f,y,h,0,c);
        using var p=new Pen(c,h*.118f);
        g.DrawEllipse(p,x-h*.72f,y-h*.42f,h*.36f,h*.36f);
    }
    static readonly int[] bits={63,6,91,79,102,109,125,7,127,111};
    internal static void Digits(Graphics g,int val,float cx,float cy,float width,float height,Color top,Color bottom,Color off,Color halo,float slant=.045f)
    {
        var s=val.ToString("D2");
        var state=g.Save();g.TranslateTransform(cx,cy);
        using var shear=new Matrix(1,0,-slant,1,0,0);g.MultiplyTransform(shear);
        using var on=new GraphicsPath(FillMode.Winding);using var dark=new GraphicsPath(FillMode.Winding);
        float pitch=width/s.Length;
        float d=Min(pitch*.25f,height*.15f),r=d/2,w=pitch-d-7,h=(height-d)/2;
        for(int i=0;i<s.Length;i++){
            float x=pitch*(i-(s.Length-1)*.5f)-w/2;
            for(int j=0;j<7;j++){
                float X=x+(j==1||j==2?w:0),Y=j==3?h:j==2||j==4||j==6?0:-h;
                bool vert=j==1||j==2||j==4||j==5;
                float len=vert?h:w, gap=1.25f;
                PointF P(float u,float v)=>vert?new(X+v,Y+u):new(X+u,Y+v);
                var path=(bits[s[i]-48]&(1<<j))!=0?on:dark;
                path.AddPolygon(new[]{P(gap,0),P(r+gap,-r),P(len-r-gap,-r),P(len-gap,0),P(len-r-gap,r),P(r+gap,r)});
            }
        }
        if(halo.A>0){
            for(int j=1;j<=6;j++){
                using var bloom=new Pen(Tint(halo,(int)(halo.A*.16/j)),j*5.2f){LineJoin=LineJoin.Round};
                g.DrawPath(bloom,on);
            }
        }
        using var unlit=new SolidBrush(off);
        g.FillPath(unlit,dark);
        using var face=Fade(0,-height/2,0,height/2,top,bottom);
        g.FillPath(face,on);
        using var edge=new Pen(Tint(top,190),.85f);g.DrawPath(edge,on);
        g.Restore(state);
    }
}

// Rasterize the common display layer and the 00..99 temperature atlas.
// The tray sends a separate title at runtime to keep the base artwork reusable.
public static class PanelArt
{
    public static void Labels(string path)
    {
        using var bitmap=new Bitmap(960,960,PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(bitmap);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.ScaleTransform(2,2);
        for(int i=0;i<2;i++){
            float x=i==0?152:328;
            Blur(g,x,333,118,100,C(0x001121,200));
            Logo(g,i==0?"CPU":"GPU",x-17,275,21,5.2f,Color.White);
            Unit(g,x+43,275,21,Ink(i));
        }
        bitmap.Save(path,ImageFormat.Png);
    }

    static Color Ink(int i)=>C(i==0?0x71fbec:0x82caff);
    static void Readout(Graphics g,int val,int i,float x,float y) {
        var c=Ink(i);
        Digits(g,val,x,y,148,108,Color.White,c,Tint(c,25),Tint(c,120),0);
    }
    public static void Atlas(string path) {
        using var atlas=new Bitmap(1800,2680,PixelFormat.Format32bppPArgb);
        using var output=Graphics.FromImage(atlas);
        output.CompositingMode=CompositingMode.SourceCopy;
        output.InterpolationMode=InterpolationMode.HighQualityBicubic;
        output.PixelOffsetMode=PixelOffsetMode.Half;
        using var temp=new Bitmap(360,268,PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(temp);
        g.ScaleTransform(2,2);g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.Half;
        for(int i=0;i<2;i++)for(int n=0;n<100;n++) {
            g.Clear(Color.Transparent);
            Readout(g,n,i,90,67);
            output.DrawImage(temp,180*(n%10),134*(10*i+n/10),180,134);
        }
        atlas.Save(path,ImageFormat.Png);
    }
}
