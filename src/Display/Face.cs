using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Atmos
{
    internal static class Face
    {
        private const int Size = 480;
        private static readonly Color Ink = Color.FromArgb(225, 234, 232);
        private static readonly Color Mint = Color.FromArgb(171, 255, 175);
        private static readonly ImageCodecInfo Jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(),
            delegate(ImageCodecInfo c) { return c.FormatID == ImageFormat.Jpeg.Guid; });

        // Align on the visible contours, independent of font metrics or Windows DPI.
        private static void Label(Graphics g, FontFamily family, string text, RectangleF box, Color color)
        {
            using (var path = new GraphicsPath())
            using (var matrix = new Matrix())
            using (var brush = new SolidBrush(color))
            using (var format = StringFormat.GenericTypographic)
            {
                path.AddString(text, family, (int)FontStyle.Bold, 100, Point.Empty, format);
                RectangleF bounds = path.GetBounds();
                float scale = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
                matrix.Translate(box.X + (box.Width - bounds.Width * scale) / 2,
                                 box.Y + (box.Height - bounds.Height * scale) / 2);
                matrix.Scale(scale, scale);
                matrix.Translate(-bounds.X, -bounds.Y);
                path.Transform(matrix);
                g.FillPath(brush, path);
            }
        }

        private static void Symbol(Graphics g, bool cpu, int x, int y)
        {
            using (var p = new Pen(Ink, 3))
            {
                p.LineJoin = LineJoin.Round;
                if (cpu)
                {
                    g.DrawRectangle(p, x - 14, y - 14, 28, 28);
                    g.DrawRectangle(p, x - 7, y - 7, 14, 14);
                    for (int i = -8; i <= 8; i += 8)
                    {
                        g.DrawLine(p, x + i, y - 20, x + i, y - 14);
                        g.DrawLine(p, x + i, y + 14, x + i, y + 20);
                        g.DrawLine(p, x - 20, y + i, x - 14, y + i);
                        g.DrawLine(p, x + 14, y + i, x + 20, y + i);
                    }
                }
                else
                {
                    g.DrawRectangle(p, x - 24, y - 14, 48, 26);
                    g.DrawEllipse(p, x - 17, y - 8, 14, 14);
                    g.DrawEllipse(p, x + 3, y - 8, 14, 14);
                    g.DrawLine(p, x - 24, y + 12, x - 24, y + 19);
                    g.DrawLine(p, x - 13, y + 17, x + 8, y + 17);
                }
            }
        }

        // Match the configured green-to-red ranges. The scale is visual only.
        private static void Bar(Graphics g, int value, int max, int y)
        {
            const int count = 35;
            int active = Math.Max(0, Math.Min(count, (int)Math.Round(count * (value - 23.0) / (max - 23))));
            using (var brush = new SolidBrush(Color.Black))
            {
                for (int i = 0; i < count; i++)
                {
                    int red = Math.Min(255, 25 + 14 * i);
                    int green = Math.Min(244, 28 + 14 * (count - 1 - i));
                    brush.Color = i < active ? Color.FromArgb(red, green, 64) : Color.FromArgb(39, 49, 47);
                    g.FillRectangle(brush, 84 + 9 * i, y, 6, 14);
                }
            }
        }

        private static void Row(Graphics g, FontFamily family, bool cpu, int value, int y)
        {
            Symbol(g, cpu, 126, y + 22);
            Label(g, family, cpu ? "CPU" : "GPU", new RectangleF(84, y + 55, 84, 26), Ink);
            Label(g, family, value.ToString(), new RectangleF(179, y - 3, 163, 88), Mint);
            Label(g, family, "\u00b0C", new RectangleF(347, y + 1, 51, 34), Ink);
            Bar(g, value, cpu ? 90 : 80, y + 106);
        }

        internal static byte[] Render(Temperatures t, int clockwise)
        {
            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format24bppRgb))
            using (var family = new FontFamily("Segoe UI"))
            using (var stream = new MemoryStream())
            using (var options = new EncoderParameters(1))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TranslateTransform(240, 240);
                    g.RotateTransform(clockwise);
                    g.TranslateTransform(-240, -240);
                    Row(g, family, true, t.Cpu, 98);
                    Row(g, family, false, t.Gpu, 260);
                }
                options.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
                bmp.Save(stream, Jpeg, options);
                return stream.ToArray();
            }
        }
    }
}
