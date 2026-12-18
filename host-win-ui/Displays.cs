using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace LanScreen
{
    internal class DisplayInfo
    {
        public string DeviceName = "";
        public string AdapterName = "";
        public string AdapterId = "";
        public string MonitorName = "";
        public Rectangle Bounds;
        public bool Primary;
        public bool IsVirtual;

        public string Label
        {
            get
            {
                string tag = IsVirtual ? "虚拟屏" : (Primary ? "主屏" : "副屏");
                string name = string.IsNullOrEmpty(AdapterName) ? "显示器" : AdapterName;
                return string.Format("{0}  {1}×{2}  ({3})", name, Bounds.Width, Bounds.Height, tag);
            }
        }
    }

    internal static class Displays
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice,
            uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum,
            IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd,
            uint dwflags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        private const int ENUM_CURRENT_SETTINGS = -1;

        private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
        private const uint DM_PELSWIDTH = 0x80000;
        private const uint DM_PELSHEIGHT = 0x100000;
        private const uint CDS_UPDATEREGISTRY = 0x01;

        public static List<DisplayInfo> GetActive()
        {
            List<DisplayInfo> result = new List<DisplayInfo>();
            Dictionary<string, DISPLAY_DEVICE> adapters =
                new Dictionary<string, DISPLAY_DEVICE>(StringComparer.OrdinalIgnoreCase);

            DISPLAY_DEVICE dd = new DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++)
            {
                if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0 && dd.DeviceName != null &&
                    !adapters.ContainsKey(dd.DeviceName))
                {
                    adapters[dd.DeviceName] = dd;
                }
                dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            }

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
                delegate(IntPtr hMon, IntPtr hdc, ref RECT rect, IntPtr data)
                {
                    MONITORINFOEX mi = new MONITORINFOEX();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                    if (GetMonitorInfo(hMon, ref mi))
                    {
                        DisplayInfo info = new DisplayInfo();
                        info.DeviceName = mi.szDevice ?? "";
                        info.Bounds = new Rectangle(mi.rcMonitor.Left, mi.rcMonitor.Top,
                            mi.rcMonitor.Right - mi.rcMonitor.Left, mi.rcMonitor.Bottom - mi.rcMonitor.Top);
                        info.Primary = (mi.dwFlags & 1) != 0;

                        // GetMonitorInfo 会被系统 DPI 虚拟化（虚拟屏 125% 缩放时 2560×1440 会报成 2048×1152），
                        // 而 ffmpeg 抓屏用的是真实像素坐标，所以这里用显示模式里的真实尺寸与位置覆盖。
                        DEVMODE cur = new DEVMODE();
                        cur.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
                        if (EnumDisplaySettings(info.DeviceName, ENUM_CURRENT_SETTINGS, ref cur))
                        {
                            info.Bounds = new Rectangle(cur.dmPositionX, cur.dmPositionY,
                                (int)cur.dmPelsWidth, (int)cur.dmPelsHeight);
                        }

                        DISPLAY_DEVICE ad;
                        if (adapters.TryGetValue(info.DeviceName, out ad))
                        {
                            info.AdapterName = ad.DeviceString ?? "";
                            info.AdapterId = ad.DeviceID ?? "";
                        }

                        DISPLAY_DEVICE md = new DISPLAY_DEVICE();
                        md.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                        if (EnumDisplayDevices(info.DeviceName, 0, ref md, 0))
                            info.MonitorName = md.DeviceString ?? "";

                        info.IsVirtual = LooksVirtual(info.AdapterName) || LooksVirtual(info.MonitorName) ||
                                         LooksVirtual(info.AdapterId);
                        result.Add(info);
                    }
                    return true;
                }, IntPtr.Zero);

            return result;
        }

        private static bool LooksVirtual(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string v = s.ToLowerInvariant();
            return v.IndexOf("vdd") >= 0 || v.IndexOf("virtual display") >= 0 || v.IndexOf("mttvdd") >= 0;
        }

        /// <summary>把所有可用显示器改为「扩展」模式。</summary>
        public static void ExtendAll()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(
                    System.IO.Path.Combine(Environment.SystemDirectory, "DisplaySwitch.exe"), "/extend");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch
            {
            }

            // DisplaySwitch 在部分虚拟显示器上不生效，再用 CCD 接口兜一次
            try
            {
                SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_TOPOLOGY_EXTEND | SDC_APPLY);
            }
            catch
            {
            }
        }

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(uint pathCount, IntPtr paths, uint modeCount, IntPtr modes,
            uint flags);

        private const uint SDC_TOPOLOGY_EXTEND = 0x2;
        private const uint SDC_APPLY = 0x80;

        /// <summary>设置指定显示器的分辨率（返回 0 表示成功）。</summary>
        public static int SetResolution(string deviceName, int width, int height)
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
            dm.dmDeviceName = deviceName;
            dm.dmPelsWidth = (uint)width;
            dm.dmPelsHeight = (uint)height;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT;
            try
            {
                int r = ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
                if (r != 0)
                    r = ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
                return r;
            }
            catch
            {
                return -1;
            }
        }
    }
}
