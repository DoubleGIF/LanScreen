using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;

namespace LanScreen
{
    internal enum VddState { NotInstalled, Disabled, Ready, Problem }

    /// <summary>虚拟显示器（Virtual Display Driver）的检测与安装。</summary>
    internal static class Vdd
    {
        public static string InstanceId = "";
        public static string DeviceName = "";
        public static string LogPath
        {
            get { return Path.Combine(Path.GetTempPath(), "lanscreen-vdd.log"); }
        }

        public static VddState Detect()
        {
            InstanceId = "";
            DeviceName = "";
            string foundId = null;
            string foundName = "";
            int foundCode = -1;

            try
            {
                using (ManagementObjectSearcher searcher =
                       new ManagementObjectSearcher("SELECT * FROM Win32_PnPEntity WHERE PNPClass='Display'"))
                {
                    foreach (ManagementBaseObject o in searcher.Get())
                    {
                        string id = Convert.ToString(o["DeviceID"]);
                        string name = Convert.ToString(o["Name"]);

                        // 只认我们自己的 Virtual Display Driver（Root\MttVDD），
                        // 不能按名字模糊匹配，否则会误中 ToDesk/向日葵的虚拟屏。
                        bool ours = id != null && id.StartsWith("ROOT\\MTTVDD", StringComparison.OrdinalIgnoreCase);
                        if (!ours)
                        {
                            object hw = o["HardwareID"];
                            Array arr = hw as Array;
                            if (arr != null)
                            {
                                for (int i = 0; i < arr.Length; i++)
                                {
                                    string h = Convert.ToString(arr.GetValue(i));
                                    if (h != null && h.IndexOf("MttVDD", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        ours = true;
                                        break;
                                    }
                                }
                            }
                        }
                        if (!ours) continue;

                        foundId = id;
                        foundName = name ?? "";
                        object cm = o["ConfigManagerErrorCode"];
                        foundCode = -1;
                        if (cm != null) int.TryParse(Convert.ToString(cm), out foundCode);
                        break;
                    }
                }
            }
            catch
            {
            }

            if (foundId == null) return VddState.NotInstalled;
            InstanceId = foundId;
            DeviceName = foundName;
            if (foundCode == 22) return VddState.Disabled;
            if (foundCode == 0) return VddState.Ready;
            return VddState.Problem;
        }

        /// <summary>读取安装脚本留下的日志尾部。</summary>
        public static string ReadLogTail(int maxChars)
        {
            try
            {
                if (!File.Exists(LogPath)) return "";
                string all = File.ReadAllText(LogPath, Encoding.UTF8);
                if (all.Length <= maxChars) return all;
                return all.Substring(all.Length - maxChars);
            }
            catch
            {
                return "";
            }
        }

        public static bool Install(string driverDir, out string message)
        {
            string script = Path.Combine(driverDir, "install-vdd.ps1");
            if (!File.Exists(script))
            {
                message = "找不到驱动安装脚本：" + script;
                return false;
            }
            message = RunElevatedScript(script, 180000);
            return Detect() == VddState.Ready;
        }

        public static bool Uninstall(string driverDir, out string message)
        {
            string script = Path.Combine(driverDir, "uninstall-vdd.ps1");
            if (!File.Exists(script))
            {
                message = "找不到卸载脚本：" + script;
                return false;
            }
            message = RunElevatedScript(script, 120000);
            return Detect() == VddState.NotInstalled;
        }

        public static bool SetEnabled(bool enable, out string message)
        {
            if (InstanceId == "")
            {
                message = "未找到虚拟显示器设备";
                return false;
            }
            string id = InstanceId.Replace("'", "''");
            string cmd = enable
                ? "Enable-PnpDevice -InstanceId '" + id + "' -Confirm:$false"
                : "Disable-PnpDevice -InstanceId '" + id + "' -Confirm:$false";
            message = RunElevatedPowerShell("-Command \"" + cmd + "\"", 60000);
            return true;
        }

        public static string RunElevatedScript(string script, int timeoutMs)
        {
            return RunElevatedPowerShell("-File \"" + script + "\"", timeoutMs);
        }

        public static string RunElevatedCommand(string command, int timeoutMs)
        {
            return RunElevatedPowerShell("-Command \"" + command + "\"", timeoutMs);
        }

        private static string RunElevatedPowerShell(string arguments, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                psi.Arguments = "-NoLogo -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass " + arguments;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "无法启动管理员进程";
                    if (!p.WaitForExit(timeoutMs)) return "等待超时";
                    int code = -1;
                    try { code = p.ExitCode; }
                    catch { }
                    return code == 0 ? "" : "退出码 " + code;
                }
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
