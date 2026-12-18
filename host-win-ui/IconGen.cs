using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

/// <summary>
/// 构建期小工具：把界面里的图标画成 .ico / .png。
/// 用法：IconGen ico out.ico | IconGen png out.png 96 | IconGen glyph out.png 432
/// </summary>
internal static class IconGen
{
    private static void Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: IconGen ico <out> | IconGen png <out> <size> | IconGen glyph <out> <size>");
            return;
        }
        string mode = args[0];
        string outPath = args[1];

        if (mode == "ico")
        {
            int[] sizes = new int[] { 16, 24, 32, 48, 64, 128, 256 };
            WriteIco(outPath, sizes);
            Console.WriteLine("ico: " + outPath);
            return;
        }

        int size = args.Length > 2 ? int.Parse(args[2]) : 256;
        using (Bitmap bmp = mode == "glyph" ? RenderGlyph(size) : RenderTile(size))
        {
            bmp.Save(outPath, ImageFormat.Png);
        }
        Console.WriteLine(mode + ": " + outPath);
    }

    /// <summary>蓝色渐变圆角方块 + 白色显示器。</summary>
    private static Bitmap RenderTile(int size)
    {
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            Rectangle r = new Rectangle(0, 0, size - 1, size - 1);
            using (GraphicsPath p = Round(r, size / 4))
            using (LinearGradientBrush b = new LinearGradientBrush(r,
                Color.FromArgb(96, 154, 255), Color.FromArgb(52, 96, 205), 45f))
            {
                g.FillPath(b, p);
            }
            DrawMonitor(g, 0, 0, size);
        }
        return bmp;
    }

    /// <summary>只有白色显示器（安卓自适应图标的前景层）。</summary>
    private static Bitmap RenderGlyph(int size)
    {
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float inner = size * 0.52f;
            DrawMonitor(g, (size - inner) / 2f, (size - inner) / 2f, inner);
        }
        return bmp;
    }

    private static void DrawMonitor(Graphics g, float ox, float oy, float box)
    {
        float s = box / 64f;
        using (Pen pen = new Pen(Color.White, 4.2f * s))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            g.DrawRectangle(pen, ox + 15 * s, oy + 19 * s, 34 * s, 22 * s);
            g.DrawLine(pen, ox + 32 * s, oy + 41 * s, ox + 32 * s, oy + 47 * s);
            g.DrawLine(pen, ox + 23 * s, oy + 47 * s, ox + 41 * s, oy + 47 * s);
        }
    }

    /// <summary>多尺寸 ICO（Vista+ 支持内嵌 PNG）。</summary>
    private static void WriteIco(string path, int[] sizes)
    {
        byte[][] pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            using (Bitmap bmp = RenderTile(sizes[i]))
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngs[i] = ms.ToArray();
            }
        }

        using (FileStream fs = File.Create(path))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)sizes.Length);

            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write((uint)pngs[i].Length);
                w.Write((uint)offset);
                offset += pngs[i].Length;
            }
            for (int i = 0; i < pngs.Length; i++) w.Write(pngs[i]);
        }
    }

    private static GraphicsPath Round(Rectangle r, int radius)
    {
        GraphicsPath p = new GraphicsPath();
        int d = radius * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d <= 0)
        {
            p.AddRectangle(r);
            return p;
        }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
