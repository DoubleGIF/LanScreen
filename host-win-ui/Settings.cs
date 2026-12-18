using System;
using System.IO;
using System.Text;

namespace LanScreen
{
    /// <summary>界面设置持久化到 %APPDATA%\LanScreen\settings.ini。</summary>
    internal static class Settings
    {
        public static int Mode = 0;          // 0=镜像 1=扩展
        public static int Fps = 0;           // 下拉框索引
        public static int Quality = 0;       // 下拉框索引
        public static int VirtualRes = 2;    // 虚拟屏分辨率索引，默认 1920×1080
        public static string DisplayDevice = "";

        private static string FilePath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LanScreen");
                return Path.Combine(dir, "settings.ini");
            }
        }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "Mode": int.TryParse(val, out Mode); break;
                        case "Fps": int.TryParse(val, out Fps); break;
                        case "Quality": int.TryParse(val, out Quality); break;
                        case "VirtualRes": int.TryParse(val, out VirtualRes); break;
                        case "Display": DisplayDevice = val; break;
                    }
                }
            }
            catch
            {
            }
        }

        public static void Save()
        {
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Mode=" + Mode);
                sb.AppendLine("Fps=" + Fps);
                sb.AppendLine("Quality=" + Quality);
                sb.AppendLine("VirtualRes=" + VirtualRes);
                sb.AppendLine("Display=" + DisplayDevice);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
