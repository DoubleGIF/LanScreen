using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace LanScreen
{
    internal class MainForm : Form
    {
        private enum RunState { Idle, Starting, Waiting, Streaming, Error }

        // 虚拟屏可选分辨率（需与驱动 vdd_settings.xml 中的模式一致）
        private static readonly string[] ResItems =
        {
            "1280 × 720", "1600 × 900", "1920 × 1080（推荐）", "2560 × 1440（平板）"
        };
        private static readonly int[] ResW = { 1280, 1600, 1920, 2560 };
        private static readonly int[] ResH = { 720, 900, 1080, 1440 };

        private readonly HostRunner host = new HostRunner();
        private readonly string exeDir;
        private readonly string hostPath;
        private readonly string driverDir;

        private Panel header;
        private Panel content;
        private Card cardMode, cardQuality, cardVdd, cardLog;
        private Segmented segMode;
        private Dropdown ddDisplay, ddRes, ddFps, ddQuality;
        private RButton btnStart, btnFirewall, btnVddMain;
        private Pill pill;
        private Label lblModeHint, lblQualityHint, lblVdd, lblVddHint;
        private Label lblDisplayCaption, lblResCaption;
        private RichTextBox log;
        private NotifyIcon tray;
        private Icon appIcon;

        private List<DisplayInfo> displays = new List<DisplayInfo>();
        private bool busy;
        private bool loading = true;
        private RunState state = RunState.Idle;

        public MainForm()
        {
            exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            hostPath = ResolveHost();
            driverDir = ResolveDriverDir();
            host.HostPath = hostPath;

            Text = "LanScreen · 局域网副屏";
            appIcon = Art.MakeIcon(64);
            Icon = appIcon;
            BackColor = T.Bg;
            ForeColor = T.Text;
            Font = T.Sans(9f, FontStyle.Regular);
            ClientSize = new Size(620, 884);
            MinimumSize = new Size(560, 620);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            BuildHeader();

            content = new Panel();
            content.Dock = DockStyle.Fill;
            content.BackColor = T.Bg;
            content.AutoScroll = true;
            Controls.Add(content);
            Controls.Add(header);

            BuildCards();
            BuildTray();

            host.Line += OnHostLine;
            host.Exited += OnHostExited;

            Load += delegate
            {
                LayoutCards();

                Settings.Load();
                segMode.SelectedIndex = Settings.Mode == 1 ? 1 : 0;
                ddFps.SelectedIndex = Settings.Fps;
                ddQuality.SelectedIndex = Settings.Quality;
                ddRes.SelectedIndex = Settings.VirtualRes;
                OnModeChanged();
                if (Settings.DisplayDevice.Length > 0)
                {
                    for (int i = 0; i < displays.Count; i++)
                    {
                        if (displays[i].DeviceName == Settings.DisplayDevice)
                        {
                            ddDisplay.SelectedIndex = i;
                            break;
                        }
                    }
                }
                loading = false;

                UpdateVddCard();
                SetState(RunState.Idle);
                AppendLog("准备就绪。手机与电脑连同一个 WiFi，点「开始投屏」后用手机 App 连接。", T.Faint);
                btnStart.Focus();
                BeginInvoke((MethodInvoker)PrepareVddOnStart);
            };
        }

        private void SaveSettings()
        {
            if (loading) return;
            Settings.Mode = segMode.SelectedIndex;
            Settings.Fps = ddFps.SelectedIndex;
            Settings.Quality = ddQuality.SelectedIndex;
            Settings.VirtualRes = ddRes.SelectedIndex;
            Settings.DisplayDevice = (ddDisplay.SelectedIndex >= 0 && ddDisplay.SelectedIndex < displays.Count)
                ? displays[ddDisplay.SelectedIndex].DeviceName
                : "";
            Settings.Save();
        }

        /// <summary>程序启动时启用虚拟显示器；不使用 LanScreen 时它不会占用桌面。</summary>
        private void PrepareVddOnStart()
        {
            if (Vdd.Detect() != VddState.Disabled) return;
            busy = true;
            lblVddHint.Text = "正在启用虚拟显示器…";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string msg;
                Vdd.SetEnabled(true, out msg);
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((MethodInvoker)delegate
                    {
                        busy = false;
                        WaitFor(700);
                        UpdateVddCard();
                        ReloadDisplays(true);
                        AppendLog("虚拟显示器已启用（关闭 LanScreen 后会自动移除）。", T.Faint);
                    });
                }
                catch { }
            });
        }

        /// <summary>退出时移除虚拟显示器，避免桌面上多出一块看不见的屏幕。</summary>
        private void RemoveVddOnExit()
        {
            if (Vdd.Detect() != VddState.Ready) return;
            string msg;
            Vdd.SetEnabled(false, out msg);
        }

        private string ResolveHost()
        {
            string[] tries =
            {
                Path.Combine(exeDir, "LanScreenHost.exe"),
                Path.Combine(exeDir, @"..\host-win\LanScreenHost.exe")
            };
            foreach (string p in tries)
            {
                if (File.Exists(p)) return Path.GetFullPath(p);
            }
            return Path.Combine(exeDir, "LanScreenHost.exe");
        }

        private string ResolveDriverDir()
        {
            string[] tries =
            {
                Path.Combine(exeDir, "driver"),
                Path.Combine(exeDir, @"..\driver")
            };
            foreach (string p in tries)
            {
                if (Directory.Exists(p)) return Path.GetFullPath(p);
            }
            return Path.Combine(exeDir, "driver");
        }

        // ---------------- 界面搭建 ----------------

        private void BuildHeader()
        {
            header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 84;
            header.BackColor = T.Bg;
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(T.Line))
                    e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            Label title = new Label();
            title.AutoSize = false;
            title.Text = "LanScreen";
            title.Font = T.Sans(17f, FontStyle.Bold);
            title.ForeColor = T.Text;
            title.BackColor = T.Bg;
            title.UseMnemonic = false;
            title.SetBounds(22, 16, 260, 34);
            header.Controls.Add(title);

            Label sub = new Label();
            sub.AutoSize = false;
            sub.Text = "局域网副屏 · 把手机变成第二块屏幕";
            sub.Font = T.Sans(9f, FontStyle.Regular);
            sub.ForeColor = T.Muted;
            sub.BackColor = T.Bg;
            sub.UseMnemonic = false;
            sub.SetBounds(24, 50, 360, 20);
            header.Controls.Add(sub);

            pill = new Pill();
            pill.SetBounds(400, 26, 196, 32);
            header.Controls.Add(pill);
            header.Resize += delegate { pill.Left = header.Width - pill.Width - 22; };
            pill.Left = header.Width - pill.Width - 22;
        }

        private void BuildCards()
        {
            // ---- 模式卡片 ----
            cardMode = new Card();
            content.Controls.Add(cardMode);

            Label l1 = SectionLabel("投屏模式");
            l1.SetBounds(18, 14, 200, 20);
            cardMode.Controls.Add(l1);

            segMode = new Segmented();
            segMode.Options = new string[] { "镜像当前屏幕", "扩展为第二屏" };
            segMode.SetBounds(18, 36, 300, 42);
            segMode.Changed += delegate { OnModeChanged(); };
            cardMode.Controls.Add(segMode);

            lblDisplayCaption = SectionLabel("投屏显示器");
            lblDisplayCaption.SetBounds(18, 92, 200, 20);
            cardMode.Controls.Add(lblDisplayCaption);

            ddDisplay = new Dropdown();
            ddDisplay.SetBounds(18, 114, 300, 38);
            ddDisplay.Changed += delegate { SaveSettings(); };
            cardMode.Controls.Add(ddDisplay);

            // 与「投屏显示器」共用同一行：扩展模式下换成虚拟屏分辨率
            lblResCaption = SectionLabel("虚拟屏分辨率");
            lblResCaption.SetBounds(18, 92, 200, 20);
            lblResCaption.Visible = false;
            cardMode.Controls.Add(lblResCaption);

            ddRes = new Dropdown();
            ddRes.Items = ResItems;
            ddRes.SetBounds(18, 114, 300, 38);
            ddRes.Changed += delegate { SaveSettings(); };
            ddRes.Visible = false;
            cardMode.Controls.Add(ddRes);

            lblModeHint = new Label();
            lblModeHint.AutoSize = false;
            lblModeHint.Font = T.Sans(8.25f, FontStyle.Regular);
            lblModeHint.ForeColor = T.Faint;
            lblModeHint.BackColor = T.CardBg;
            lblModeHint.UseMnemonic = false;
            lblModeHint.SetBounds(18, 158, 300, 18);
            cardMode.Controls.Add(lblModeHint);

            cardMode.Resize += delegate { LayoutModeCard(); };

            // ---- 画质卡片 ----
            cardQuality = new Card();
            content.Controls.Add(cardQuality);

            Label l3 = SectionLabel("帧率");
            l3.SetBounds(18, 14, 120, 20);
            cardQuality.Controls.Add(l3);

            Label l4 = SectionLabel("画质");
            l4.SetBounds(210, 14, 120, 20);
            cardQuality.Controls.Add(l4);

            ddFps = new Dropdown();
            ddFps.Items = new string[] { "30 帧 / 秒", "45 帧 / 秒", "60 帧 / 秒（流畅）" };
            ddFps.SetBounds(18, 36, 180, 38);
            ddFps.Changed += delegate { SaveSettings(); };
            cardQuality.Controls.Add(ddFps);

            ddQuality = new Dropdown();
            ddQuality.Items = new string[] { "自动（推荐）", "4 Mbps 省流量", "8 Mbps 均衡", "12 Mbps 高清", "16 Mbps 极清" };
            ddQuality.SetBounds(210, 36, 180, 38);
            ddQuality.Changed += delegate { SaveSettings(); };
            cardQuality.Controls.Add(ddQuality);

            lblQualityHint = new Label();
            lblQualityHint.AutoSize = false;
            lblQualityHint.Font = T.Sans(8.25f, FontStyle.Regular);
            lblQualityHint.ForeColor = T.Faint;
            lblQualityHint.BackColor = T.CardBg;
            lblQualityHint.UseMnemonic = false;
            lblQualityHint.SetBounds(18, 80, 400, 18);
            lblQualityHint.Text = "帧率越高越流畅；画质决定清晰度与占用带宽。";
            cardQuality.Controls.Add(lblQualityHint);

            cardQuality.Resize += delegate { LayoutQualityCard(); };

            // ---- 虚拟显示器卡片 ----
            cardVdd = new Card();
            content.Controls.Add(cardVdd);

            Label l5 = SectionLabel("虚拟显示器（扩展屏必需）");
            l5.SetBounds(18, 14, 320, 20);
            cardVdd.Controls.Add(l5);

            lblVdd = new Label();
            lblVdd.AutoSize = false;
            lblVdd.Font = T.Sans(11f, FontStyle.Bold);
            lblVdd.ForeColor = T.Text;
            lblVdd.BackColor = T.CardBg;
            lblVdd.UseMnemonic = false;
            lblVdd.SetBounds(18, 38, 300, 26);
            cardVdd.Controls.Add(lblVdd);

            btnVddMain = new RButton();
            btnVddMain.Kind = BtnKind.Ghost;
            btnVddMain.Font = T.Sans(9f, FontStyle.Regular);
            btnVddMain.Text = "安装虚拟显示器";
            btnVddMain.SetBounds(380, 32, 150, 36);
            btnVddMain.Click += delegate { OnVddButton(); };
            cardVdd.Controls.Add(btnVddMain);

            lblVddHint = new Label();
            lblVddHint.AutoSize = false;
            lblVddHint.Font = T.Sans(8.25f, FontStyle.Regular);
            lblVddHint.ForeColor = T.Faint;
            lblVddHint.BackColor = T.CardBg;
            lblVddHint.UseMnemonic = false;
            lblVddHint.SetBounds(18, 70, 470, 42);
            cardVdd.Controls.Add(lblVddHint);

            cardVdd.Resize += delegate { LayoutVddCard(); };

            // ---- 按钮 ----
            btnStart = new RButton();
            btnStart.Text = "开始投屏";
            btnStart.Font = T.Sans(11f, FontStyle.Bold);
            btnStart.Click += delegate { OnStartClick(); };
            content.Controls.Add(btnStart);

            btnFirewall = new RButton();
            btnFirewall.Kind = BtnKind.Ghost;
            btnFirewall.Text = "放行防火墙（首次使用必做）";
            btnFirewall.Font = T.Sans(9.25f, FontStyle.Regular);
            btnFirewall.Click += delegate { OnFirewallClick(); };
            content.Controls.Add(btnFirewall);

            // ---- 日志 ----
            cardLog = new Card();
            content.Controls.Add(cardLog);

            Label l6 = SectionLabel("运行日志");
            l6.SetBounds(18, 12, 200, 20);
            cardLog.Controls.Add(l6);

            log = new RichTextBox();
            log.BorderStyle = BorderStyle.None;
            log.BackColor = Color.FromArgb(16, 18, 24);
            log.ForeColor = T.Muted;
            log.Font = T.Mono(8.5f);
            log.ReadOnly = true;
            log.DetectUrls = false;
            log.WordWrap = true;
            log.ScrollBars = RichTextBoxScrollBars.Vertical;
            log.SetBounds(14, 38, 400, 120);
            log.TabStop = false;
            cardLog.Controls.Add(log);

            cardLog.Resize += delegate { LayoutLogCard(); };

            content.Resize += delegate { LayoutCards(); };
        }

        private Label SectionLabel(string text)
        {
            Label l = new Label();
            l.AutoSize = false;
            l.Text = text;
            l.Font = T.Sans(9f, FontStyle.Regular);
            l.ForeColor = T.Muted;
            l.BackColor = T.CardBg;
            l.UseMnemonic = false;
            return l;
        }

        private void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Icon = Art.MakeIcon(32);
            tray.Text = "LanScreen 局域网副屏";
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.BackColor = T.CardHi;
            menu.Font = T.Sans(9.5f, FontStyle.Regular);
            menu.Items.Add("显示窗口", null, delegate { RestoreFromTray(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { RestoreFromTray(); };
            tray.Visible = true;
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        // ---------------- 布局 ----------------

        private void LayoutCards()
        {
            int x = 22;
            int w = content.ClientSize.Width - 44 - SystemInformation.VerticalScrollBarWidth;
            if (w < 220) w = 220;
            int y = 16;

            cardMode.SetBounds(x, y, w, 184); y += 196;
            cardQuality.SetBounds(x, y, w, 110); y += 122;
            cardVdd.SetBounds(x, y, w, 124); y += 136;
            btnStart.SetBounds(x, y, w, 50); y += 60;
            btnFirewall.SetBounds(x, y, w, 40); y += 52;
            cardLog.SetBounds(x, y, w, 180); y += 192;

            content.AutoScrollMinSize = new Size(0, y + 6);

            LayoutModeCard();
            LayoutQualityCard();
            LayoutVddCard();
            LayoutLogCard();
        }

        private void LayoutModeCard()
        {
            int w = cardMode.ClientSize.Width;
            segMode.Width = w - 36;
            ddDisplay.Width = w - 36;
            ddRes.Width = w - 36;
            lblModeHint.Width = w - 36;
        }

        private void LayoutQualityCard()
        {
            int w = cardQuality.ClientSize.Width;
            int half = (w - 48) / 2;
            ddFps.Width = half;
            ddFps.Left = 18;
            int l4x = 18 + half + 12;
            ddQuality.Left = l4x;
            ddQuality.Width = half;
            foreach (Control c in cardQuality.Controls)
            {
                Label lb = c as Label;
                if (lb != null && lb.Text == "画质") lb.Left = l4x;
            }
            lblQualityHint.Width = w - 36;
        }

        private void LayoutVddCard()
        {
            int w = cardVdd.ClientSize.Width;
            btnVddMain.Left = w - 168;
            lblVdd.Width = w - 200;
            lblVddHint.Width = w - 36;
        }

        private void LayoutLogCard()
        {
            int w = cardLog.ClientSize.Width;
            log.SetBounds(14, 38, w - 28, cardLog.ClientSize.Height - 52);
        }

        // ---------------- 业务逻辑 ----------------

        private void ReloadDisplays(bool keepSelection)
        {
            string prevDevice = "";
            if (keepSelection && ddDisplay.SelectedIndex >= 0 && ddDisplay.SelectedIndex < displays.Count)
                prevDevice = displays[ddDisplay.SelectedIndex].DeviceName;

            displays = Displays.GetActive();

            List<string> items = new List<string>();
            int primaryIndex = -1;
            int prevIndex = -1;
            for (int i = 0; i < displays.Count; i++)
            {
                items.Add(displays[i].Label);
                if (displays[i].Primary) primaryIndex = i;
                if (displays[i].DeviceName == prevDevice) prevIndex = i;
            }
            if (items.Count == 0) items.Add("未检测到显示器");

            ddDisplay.Items = items.ToArray();
            int target = prevIndex >= 0 ? prevIndex : (primaryIndex >= 0 ? primaryIndex : 0);
            ddDisplay.SelectedIndex = Math.Min(target, items.Count - 1);

            if (segMode.SelectedIndex == 1)
            {
                DisplayInfo vd = FindVirtual();
                if (vd != null) ddDisplay.SelectedIndex = displays.IndexOf(vd);
            }
        }

        private DisplayInfo FindVirtual()
        {
            for (int i = 0; i < displays.Count; i++)
            {
                if (displays[i].IsVirtual) return displays[i];
            }
            return null;
        }

        private void OnModeChanged()
        {
            bool extend = segMode.SelectedIndex == 1;
            ddDisplay.Enabled = !extend;
            lblDisplayCaption.Visible = !extend;
            ddDisplay.Visible = !extend;
            lblResCaption.Visible = extend;
            ddRes.Visible = extend;
            lblModeHint.Text = extend
                ? "桌面会扩展到虚拟屏，手机只看到这块屏；分辨率越高画面越清晰，也越吃性能。"
                : "把当前屏幕完整镜像到手机，内容与电脑一致。";
            ReloadDisplays(false);
            UpdateVddCard();
            SaveSettings();
        }

        private void UpdateVddCard()
        {
            VddState st = Vdd.Detect();
            switch (st)
            {
                case VddState.NotInstalled:
                    lblVdd.Text = "未安装";
                    lblVdd.ForeColor = T.Muted;
                    btnVddMain.Visible = true;
                    btnVddMain.Enabled = true;
                    btnVddMain.Text = "安装虚拟显示器";
                    lblVddHint.Text = "扩展模式需要一块虚拟屏来承载第二个桌面。安装后无需重启，Windows 会立刻多出一块虚拟显示器。";
                    break;
                case VddState.Disabled:
                    lblVdd.Text = "已安装 · 已禁用";
                    lblVdd.ForeColor = T.Amber;
                    btnVddMain.Visible = true;
                    btnVddMain.Enabled = true;
                    btnVddMain.Text = "启用";
                    lblVddHint.Text = "虚拟显示器被禁用了，点右侧按钮重新启用。";
                    break;
                case VddState.Ready:
                    lblVdd.Text = "已安装 · 就绪";
                    lblVdd.ForeColor = T.Green;
                    btnVddMain.Visible = false;
                    lblVddHint.Text = "虚拟屏只在 LanScreen 运行期间存在，关闭程序会自动移除。切到「扩展为第二屏」后点开始即可。";
                    break;
                default:
                    lblVdd.Text = "设备异常";
                    lblVdd.ForeColor = T.Red;
                    btnVddMain.Visible = false;
                    lblVddHint.Text = "虚拟显示器状态异常，请在设备管理器中检查，或重新安装驱动。";
                    break;
            }
        }

        private void OnVddButton()
        {
            if (busy) return;
            VddState st = Vdd.Detect();

            if (st == VddState.Disabled)
            {
                string enableMsg;
                busy = true;
                lblVddHint.Text = "正在启用，请在 UAC 弹窗中确认…";
                Application.DoEvents();
                Vdd.SetEnabled(true, out enableMsg);
                busy = false;
                WaitFor(900);
                UpdateVddCard();
                ReloadDisplays(true);
                return;
            }

            if (MessageBox.Show(this,
                    "将安装开源「Virtual Display Driver」（SignPath 签名版），需要管理员权限，\n" +
                    "并在系统中添加一块虚拟显示器。\n\n是否继续？",
                    "安装虚拟显示器", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;

            busy = true;
            btnVddMain.Enabled = false;
            lblVddHint.Text = "正在安装，请在 UAC 弹窗中点击「是」…（约需 10~30 秒）";
            Application.DoEvents();

            string msg;
            bool ok = Vdd.Install(driverDir, out msg);

            busy = false;
            btnVddMain.Enabled = true;
            WaitFor(600);
            UpdateVddCard();
            ReloadDisplays(true);

            if (ok)
            {
                AppendLog("虚拟显示器安装成功。", T.Green);
            }
            else
            {
                AppendLog("虚拟显示器安装失败：" + msg, T.Red);
                string tail = Vdd.ReadLogTail(600);
                if (tail.Length > 0) AppendLog(tail, T.Faint);
                MessageBox.Show(this,
                    "安装未完成。\n\n" + msg + "\n\n可以查看日志：\n" + Vdd.LogPath,
                    "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnStartClick()
        {
            if (state == RunState.Streaming || state == RunState.Waiting || state == RunState.Starting)
            {
                StopScreen();
                return;
            }
            if (busy) return;

            busy = true;
            btnStart.Enabled = false;
            try
            {
                bool extend = segMode.SelectedIndex == 1;
                Rectangle region = Rectangle.Empty;
                bool useRegion = false;

                if (extend)
                {
                    VddState st = Vdd.Detect();
                    if (st != VddState.Ready)
                    {
                        MessageBox.Show(this, "扩展屏需要虚拟显示器，请先在上方安装。", "提示",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    ReloadDisplays(true);
                    DisplayInfo vd = FindVirtual();
                    if (vd == null)
                    {
                        AppendLog("正在开启扩展桌面…", T.Muted);
                        Displays.ExtendAll();
                        WaitFor(1400);
                        ReloadDisplays(true);
                        vd = FindVirtual();
                    }
                    if (vd == null)
                    {
                        MessageBox.Show(this,
                            "未能激活虚拟显示器。\n请打开「设置 → 系统 → 显示」，把虚拟屏设为「扩展」后重试。",
                            "扩展屏未就绪", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    int ri = ddRes.SelectedIndex;
                    if (ri < 0 || ri >= ResW.Length) ri = 2;
                    int wantW = ResW[ri], wantH = ResH[ri];
                    if (vd.Bounds.Width != wantW || vd.Bounds.Height != wantH)
                    {
                        int rc = Displays.SetResolution(vd.DeviceName, wantW, wantH);
                        WaitFor(900);
                        ReloadDisplays(true);
                        vd = FindVirtual();
                        if (vd == null) return;
                        if (rc != 0)
                            AppendLog("设置虚拟屏分辨率失败（错误码 " + rc + "），按当前分辨率投屏。", T.Amber);
                    }

                    region = vd.Bounds;
                    useRegion = true;
                    AppendLog(string.Format("虚拟屏：{0} @ {1},{2} {3}×{4}", vd.DeviceName,
                        vd.Bounds.X, vd.Bounds.Y, vd.Bounds.Width, vd.Bounds.Height), T.Faint);
                }
                else
                {
                    ReloadDisplays(true);
                    int i = ddDisplay.SelectedIndex;
                    if (i < 0 || i >= displays.Count)
                    {
                        MessageBox.Show(this, "没有检测到可用显示器。", "提示", MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        return;
                    }
                    DisplayInfo d = displays[i];
                    if (!d.Primary)
                    {
                        region = d.Bounds;
                        useRegion = true;
                    }
                }

                string args = "-fps " + FpsValue();
                int bitrate = BitrateValue();
                if (bitrate > 0) args += " -bitrate " + bitrate;
                if (useRegion)
                    args += string.Format(" -region {0},{1},{2},{3}",
                        region.X, region.Y, region.Width, region.Height);

                HostRunner.KillStray();
                AppendLog("启动主机端：" + args, T.Faint);

                if (!host.Start(args))
                {
                    SetState(RunState.Error);
                    AppendLog("启动失败：" + host.LastError, T.Red);
                    MessageBox.Show(this, host.LastError, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                SetState(RunState.Starting);
            }
            catch (Exception ex)
            {
                AppendLog("启动异常：" + ex.Message, T.Red);
                SetState(RunState.Error);
            }
            finally
            {
                busy = false;
                btnStart.Enabled = true;
            }
        }

        private void StopScreen()
        {
            host.Stop();
            HostRunner.KillStray();
            SetState(RunState.Idle);
            AppendLog("已停止投屏。", T.Muted);
        }

        private void OnFirewallClick()
        {
            if (MessageBox.Show(this,
                    "将以管理员权限添加两条入站规则：\nUDP 47810（发现）、TCP 47811（视频）。\n\n是否继续？",
                    "放行防火墙", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;

            string cmd =
                "netsh advfirewall firewall delete rule name='LanScreen Discovery' | Out-Null; " +
                "netsh advfirewall firewall delete rule name='LanScreen Video' | Out-Null; " +
                "netsh advfirewall firewall add rule name='LanScreen Discovery' dir=in action=allow protocol=UDP localport=47810; " +
                "netsh advfirewall firewall add rule name='LanScreen Video' dir=in action=allow protocol=TCP localport=47811; " +
                "exit 0";

            string msg = Vdd.RunElevatedCommand(cmd, 60000);
            if (msg == "")
                AppendLog("防火墙已放行（UDP 47810 / TCP 47811）。", T.Green);
            else
                AppendLog("防火墙放行失败：" + msg, T.Red);
        }

        private int FpsValue()
        {
            switch (ddFps.SelectedIndex)
            {
                case 1: return 45;
                case 2: return 60;
                default: return 30;
            }
        }

        private int BitrateValue()
        {
            switch (ddQuality.SelectedIndex)
            {
                case 1: return 4000000;
                case 2: return 8000000;
                case 3: return 12000000;
                case 4: return 16000000;
                default: return 0;
            }
        }

        // ---------------- 主机端输出 ----------------

        private void OnHostLine(string raw)
        {
            if (InvokeRequired)
            {
                BeginInvoke((MethodInvoker)delegate { OnHostLine(raw); });
                return;
            }

            string s = (raw ?? "").Trim();
            if (s.Length == 0) return;

            Color c = T.Muted;
            if (s.StartsWith("▶")) c = T.Green;
            else if (s.Contains("[错误]") || s.Contains("错误") || s.Contains("失败")) c = T.Red;
            else if (s.Contains("[ffmpeg]")) c = T.Faint;
            AppendLog(s, c);

            if (s.Contains("正在向"))
            {
                string dev = Between(s, "正在向 ", " 投屏");
                SetState(RunState.Streaming);
                pill.Caption = dev.Length > 0 ? "投屏中 · " + dev : "投屏中";
            }
            else if (s.Contains("等待手机连接"))
            {
                SetState(RunState.Waiting);
            }
            else if (s.Contains("采集已暂停"))
            {
                SetState(RunState.Waiting);
            }
        }

        private void OnHostExited(int code)
        {
            if (InvokeRequired)
            {
                BeginInvoke((MethodInvoker)delegate { OnHostExited(code); });
                return;
            }
            if (state == RunState.Idle) return;
            SetState(RunState.Error);
            AppendLog("主机端已退出（代码 " + code + "）。若提示找不到 ffmpeg，请先安装 ffmpeg。", T.Red);
        }

        private static string Between(string src, string a, string b)
        {
            int i = src.IndexOf(a);
            if (i < 0) return "";
            i += a.Length;
            int j = src.IndexOf(b, i);
            if (j < 0) return "";
            return src.Substring(i, j - i).Trim();
        }

        private void SetState(RunState s)
        {
            state = s;
            switch (s)
            {
                case RunState.Idle:
                    pill.Caption = "未启动";
                    pill.Dot = T.Faint;
                    btnStart.Text = "开始投屏";
                    break;
                case RunState.Starting:
                    pill.Caption = "正在启动…";
                    pill.Dot = T.Amber;
                    btnStart.Text = "停止投屏";
                    break;
                case RunState.Waiting:
                    pill.Caption = "等待手机连接";
                    pill.Dot = T.Amber;
                    btnStart.Text = "停止投屏";
                    break;
                case RunState.Streaming:
                    pill.Dot = T.Green;
                    btnStart.Text = "停止投屏";
                    break;
                case RunState.Error:
                    pill.Caption = "出错了";
                    pill.Dot = T.Red;
                    btnStart.Text = "重新开始";
                    break;
            }
        }

        private void AppendLog(string text, Color color)
        {
            if (log == null) return;
            if (log.TextLength > 60000) log.Clear();
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            log.SelectionColor = color;
            log.AppendText(text + "\n");
            log.SelectionStart = log.TextLength;
            log.ScrollToCaret();
        }

        private void WaitFor(int ms)
        {
            DateTime end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(40);
            }
        }

        // ---------------- 窗口行为 ----------------

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && tray != null && tray.Visible)
            {
                Hide();
                tray.ShowBalloonTip(1500, "LanScreen", "已最小化到托盘，双击图标可恢复。", ToolTipIcon.Info);
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (!busy && state == RunState.Idle)
            {
                ReloadDisplays(true);
                UpdateVddCard();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveSettings();
            host.Stop();
            HostRunner.KillStray();
            RemoveVddOnExit();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            base.OnFormClosing(e);
        }
    }
}
