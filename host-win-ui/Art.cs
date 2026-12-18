using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LanScreen
{
    internal static class Art
    {
        public static Icon MakeIcon(int size)
        {
            using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    Rectangle r = new Rectangle(0, 0, size - 1, size - 1);
                    using (GraphicsPath p = T.Round(r, size / 4))
                    using (LinearGradientBrush b = new LinearGradientBrush(r,
                        Color.FromArgb(96, 154, 255), Color.FromArgb(52, 96, 205), 45f))
                    {
                        g.FillPath(b, p);
                    }

                    float s = size / 64f;
                    using (Pen pen = new Pen(Color.White, 4.2f * s))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawRectangle(pen, 15 * s, 19 * s, 34 * s, 22 * s);
                        g.DrawLine(pen, 32 * s, 41 * s, 32 * s, 47 * s);
                        g.DrawLine(pen, 23 * s, 47 * s, 41 * s, 47 * s);
                    }
                }
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(h);
                }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);
    }
}
