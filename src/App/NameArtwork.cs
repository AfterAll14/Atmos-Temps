using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace AtmosTemps;

// The strip shares the 2x coordinate space of glass.png. Rebuild only when
// the name changes. The renderer can use the same glass on every frame.
internal static class NameArtwork
{
    private const string Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 -_+./:'!,";
    private static readonly Color Shadow=Color.FromArgb(151,4,22,58);

    internal static Bitmap Draw(string name)
    {
        var bitmap=new Bitmap(960,160,PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(bitmap);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.ScaleTransform(2,2);

        string upper=name.ToUpperInvariant();
        bool vector=true,emoji=false;
        foreach(char c in upper)
        {
            if(!Alphabet.Contains(c))vector=false;
            // GDI+ won't reliably pick the emoji face for supplementary symbols.
            if(c is >= '\uD83C' and <= '\uD83E')emoji=true;
        }
        if(vector)name=upper;
        // Let Windows shape the entire run for scripts beyond the custom alphabet.
        using var font=vector?null:new Font(emoji?"Segoe UI Emoji":"Segoe UI",19,FontStyle.Bold,GraphicsUnit.Pixel);
        using var format=new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.NoClip
        };
        g.TextRenderingHint=TextRenderingHint.AntiAlias;
        float Width(string line)=>vector ? LogoWidth(line,7) :
            g.MeasureString(line,font,PointF.Empty,format).Width;
        void DrawLine(string line,float y,float limit)
        {
            float width=Width(line);
            float tracking=7;
            if(vector && line.Length>1 && width>limit)
            {
                tracking=Math.Max(5,7-(width-limit)/(line.Length-1));
                width=LogoWidth(line,tracking);
            }
            float scale=Math.Min(1,limit/Math.Max(width,1));
            foreach(var color in new[]{Shadow,Color.White})
            {
                var saved=g.Save();
                g.TranslateTransform(240,color==Shadow?y+1:y);
                if(vector)
                {
                    g.ScaleTransform(15f/17*1.13f*scale,15f/17);
                    Logo(g,line,tracking,color);
                }
                else
                {
                    g.ScaleTransform(scale,1);
                    using var brush=new SolidBrush(color);
                    g.DrawString(line,font,brush,PointF.Empty,format);
                }
                g.Restore(saved);
            }
        }

        // At 42 px down, the round display narrows to about 246 px at
        // the top of the letters. Use a wider lower row for long names.
        string top=null,bottom=null;
        if(Width(name)>320)
        {
            float best=float.MaxValue;
            foreach(int i in StringInfo.ParseCombiningCharacters(name))
            {
                if(i==0)continue;
                string a=name[..i].TrimEnd(),b=name[i..].TrimStart();
                if(a.Length==0 || b.Length==0)continue;
                float score=Math.Max(Width(a)/194,Width(b)/240);
                if(" -_".Contains(name[i-1]) || name[i]==' ')score*=.87f;
                if(score<best){top=a;bottom=b;best=score;}
            }
        }
        using var halo=new GraphicsPath();
        if(top==null)halo.AddEllipse(78,18,324,48);
        else halo.AddEllipse(61,11,358,64);
        var blue=Color.FromArgb(127,6,25,56);
        using var fill=new PathGradientBrush(halo){CenterColor=blue,SurroundColors=new[]{Color.FromArgb(0,blue)}};
        g.FillPath(fill,halo);
        if(top==null)DrawLine(name,42,218);
        else {DrawLine(top,33,194);DrawLine(bottom,53,240);}
        return bitmap;
    }

    // Keep the original Lakeside glyphs and
    // extend their chamfered strokes to the rest of the Latin alphabet.
    private static float Advance(char c)=>c switch {
        'I' or '.' or ':' or '!' or '\''=>0,
        ' ' or ','=>4, '1'=>7, 'M' or 'W'=>14, _=>12
    };

    private static float SpanWidth(string word,float tracking)
    {
        float total=-tracking;
        foreach(char c in word)total+=Advance(c)+tracking;
        return total;
    }

    private static float LogoWidth(string word,float tracking)=>(SpanWidth(word,tracking)+2.9f)*15/17*1.13f;

    private static void Logo(Graphics g,string word,float tracking,Color ink)
    {
        using var pen=new Pen(ink,2.9f){LineJoin=LineJoin.Bevel,StartCap=LineCap.Square,EndCap=LineCap.Square};
        g.TranslateTransform(-SpanWidth(word,tracking)/2,-7);
        void Line(params float[] p)
        {
            var pts=new PointF[p.Length/2];
            for(int j=0;j<pts.Length;j++)pts[j]=new PointF(p[2*j],p[2*j+1]);
            g.DrawLines(pen,pts);
        }
        foreach(char c in word)
        {
            switch(c)
            {
                case 'A':Line(0,14,0,3,3,0,9,0,12,3,12,14);Line(0,8,12,8);break;
                case 'B':Line(0,7,0,0,10,0,12,2,12,5,10,7,0,7,0,14,10,14,12,12,12,9,10,7);break;
                case 'C':Line(12,0,2,0,0,2,0,12,2,14,12,14);break;
                case 'D':Line(0,0,9,0,12,3,12,11,9,14,0,14,0,0);break;
                case 'E':Line(12,0,0,0,0,14,12,14);Line(0,7,9,7);break;
                case 'F':Line(12,0,0,0,0,14);Line(0,7,9,7);break;
                case 'G':Line(11,0,2,0,0,2,0,12,2,14,12,14,12,7,7,7);break;
                case 'H':Line(0,0,0,14);Line(12,0,12,14);Line(0,7,12,7);break;
                case 'I':Line(0,0,0,14);break;
                case 'J':Line(12,0,12,12,10,14,2,14,0,12,0,10);break;
                case 'K':Line(0,0,0,14);Line(0,8,11,0);Line(4,6,12,14);break;
                case 'L':Line(0,0,0,14,12,14);break;
                case 'M':Line(0,14,0,0,1,0,7,8,13,0,14,0,14,14);break;
                case 'N':Line(0,14,0,0,1,0,11,14,12,14,12,0);break;
                case 'O':Line(6,0,10,0,12,2,12,12,10,14,2,14,0,12,0,2,2,0,6,0);break;
                case 'P':Line(0,14,0,0,10,0,12,2,12,6,10,8,0,8);break;
                case 'Q':Line(6,0,10,0,12,2,12,11,9,14,2,14,0,12,0,2,2,0,6,0);Line(8,10,12,14);break;
                case 'R':Line(0,14,0,0,10,0,12,2,12,6,10,8,0,8);Line(6.5f,8,11.5f,14);break;
                case 'S':Line(12,0,2,0,0,2,0,5,2,7,10,7,12,9,12,12,10,14,0,14);break;
                case 'T':Line(0,0,12,0);Line(6,0,6,14);break;
                case 'U':Line(0,0,0,12,2,14,10,14,12,12,12,0);break;
                case 'V':Line(0,0,0,3,5.5f,14,6.5f,14,12,3,12,0);break;
                case 'W':Line(0,0,0,14,1,14,7,6,13,14,14,14,14,0);break;
                case 'X':Line(0,0,12,14);Line(0,14,12,0);break;
                case 'Y':Line(0,0,6,7,12,0);Line(6,7,6,14);break;
                case 'Z':Line(0,0,12,0,12,1,0,13,0,14,12,14);break;
                case '0':Line(6,0,10,0,12,2,12,12,10,14,2,14,0,12,0,2,2,0,6,0);Line(1,13,11,1);break;
                case '1':Line(0,4,5,0,5,14);Line(2,14,7,14);break;
                case '2':Line(0,0,10,0,12,2,12,5,10,7,2,7,0,9,0,14,12,14);break;
                case '3':Line(0,0,10,0,12,2,12,5,10,7,5,7);Line(10,7,12,9,12,12,10,14,0,14);break;
                case '4':Line(0,0,0,8,12,8);Line(10,0,10,14);break;
                case '5':Line(12,0,0,0,0,7,10,7,12,9,12,12,10,14,0,14);break;
                case '6':Line(11,0,2,0,0,2,0,12,2,14,10,14,12,12,12,9,10,7,0,7);break;
                case '7':Line(0,0,12,0,12,1,4,14);break;
                case '8':Line(2,7,0,5,0,2,2,0,10,0,12,2,12,5,10,7,2,7,0,9,0,12,2,14,10,14,12,12,12,9,10,7);break;
                case '9':Line(1,14,10,14,12,12,12,2,10,0,2,0,0,2,0,5,2,7,12,7);break;
                case '-':Line(1,7,11,7);break;
                case '_':Line(0,14,12,14);break;
                case '+':Line(1,7,11,7);Line(6,2,6,12);break;
                case '.':Line(0,13.8f,0,14);break;
                case ',':Line(3,12,1,15);break;
                case ':':Line(0,4,0,4.2f);Line(0,11,0,11.2f);break;
                case '!':Line(0,0,0,8);Line(0,13.8f,0,14);break;
                case '\'':Line(0,0,0,3);break;
                case '/':Line(0,14,12,0);break;
            }
            g.TranslateTransform(Advance(c)+tracking,0);
        }
    }
}
