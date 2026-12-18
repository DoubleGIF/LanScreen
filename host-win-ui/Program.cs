using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LanScreen
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try { SetProcessDpiAwareness(1); }
            catch { }
            try { SetProcessDPIAware(); }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
    }
}
