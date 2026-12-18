using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace LanScreen
{
    /// <summary>以隐藏窗口方式运行 LanScreenHost.exe，并把它的控制台输出转成事件。</summary>
    internal class HostRunner
    {
        private Process proc;

        public event Action<string> Line;
        public event Action<int> Exited;

        public string HostPath = "";
        public string LastError = "";

        public bool Running
        {
            get
            {
                try { return proc != null && !proc.HasExited; }
                catch { return false; }
            }
        }

        public static void KillStray()
        {
            foreach (Process p in Process.GetProcessesByName("LanScreenHost"))
            {
                try { p.Kill(); }
                catch { }
            }
        }

        public bool Start(string args)
        {
            Stop();
            LastError = "";

            if (!File.Exists(HostPath))
            {
                LastError = "找不到 LanScreenHost.exe（" + HostPath + "）";
                return false;
            }

            ProcessStartInfo psi = new ProcessStartInfo(HostPath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.WorkingDirectory = Path.GetDirectoryName(HostPath);

            try
            {
                proc = Process.Start(psi);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
            if (proc == null)
            {
                LastError = "进程启动失败";
                return false;
            }

            Process p = proc;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data != null) Emit(e.Data);
            };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data != null) Emit(e.Data);
            };
            p.EnableRaisingEvents = true;
            p.Exited += delegate
            {
                int code = -1;
                try { code = p.ExitCode; }
                catch { }
                if (Exited != null) Exited(code);
            };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return true;
        }

        private void Emit(string line)
        {
            if (Line != null) Line(line);
        }

        public void Stop()
        {
            if (proc == null) return;
            try
            {
                if (!proc.HasExited) proc.Kill();
            }
            catch { }
            try { proc.Dispose(); }
            catch { }
            proc = null;
        }
    }
}
