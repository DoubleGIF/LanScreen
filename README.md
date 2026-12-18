# LanScreen 局域网副屏

把 Windows 桌面实时投到安卓手机，全程走局域网，不经过任何服务器。两种用法：

- **镜像**：手机显示和电脑一模一样的画面
- **扩展**：装一块虚拟显示器，手机变成 Windows 的第二块屏，可以把窗口拖过去

- Windows 端带图形界面，双击即用，没有黑框框
- 投屏模式、显示器、帧率、画质改完即存，下次打开原样恢复
- 虚拟屏随程序开关：不运行 LanScreen 时桌面上不会多出一块看不见的右侧屏幕
- 手机打开 App 自动扫描网段并连接，断线自动重连（约 0.3 秒出画面）
- 硬件 H.264 编码（Intel QSV / NVIDIA NVENC / AMD AMF）+ 安卓硬解，720p 约 3 Mbps，延迟 60~100 ms

## 目录结构

```
lan-screen/
├── host-win-ui/            Windows 图形界面（C# WinForms）
│   ├── Program.cs          入口、DPI 设置
│   ├── MainForm.cs         主窗口与全部交互逻辑
│   ├── Theme.cs            暗色主题与自绘控件（卡片/按钮/下拉/分段）
│   ├── Displays.cs         显示器枚举、扩展桌面、改分辨率
│   ├── Vdd.cs              虚拟显示器的检测/安装/启用
│   ├── HostRunner.cs       以隐藏窗口方式拉起主机端并解析输出
│   ├── Settings.cs         界面设置持久化
│   ├── IconGen.cs          构建期生成 .ico / 安卓图标
│   ├── build.ps1           一键编译（用系统自带 .NET Framework 编译器）
│   └── LanScreen.exe
├── host-win/               Windows 主机端（Go + ffmpeg）
│   ├── main.go             参数、探测、启动
│   ├── discovery.go        UDP 广播发现（47810）
│   ├── stream.go           TCP 视频服务（47811）、等关键帧起播
│   ├── encode.go           ffmpeg 抓屏/编码参数、区域抓屏
│   ├── nal.go              Annex-B 解析与组帧
│   └── LanScreenHost.exe
├── driver/                 虚拟显示器驱动与安装脚本
│   ├── vdd/                Virtual Display Driver（SignPath 签名版）
│   ├── install-vdd.ps1     管理员安装
│   └── uninstall-vdd.ps1   管理员卸载
└── android/                手机端（Kotlin）
```

## 一、开始使用

1. 双击 `host-win-ui/LanScreen.exe`
2. 首次使用点「放行防火墙（首次使用必做）」，在弹出的 UAC 里点「是」
3. 需要扩展屏就先点「安装虚拟显示器」，同样在 UAC 里点「是」
4. 选择「镜像当前屏幕」或「扩展为第二屏」，点「开始投屏」
5. 手机装上 `LanScreen.apk`，打开后自动连上

界面右上角的状态胶囊会显示：未启动 / 正在启动 / 等待手机连接 / 投屏中 · 设备名。下方是运行日志，主机端与 ffmpeg 的输出都会实时显示在里面。

- 窗口最小化会收进托盘，双击托盘图标恢复
- 帧率可选 30 / 45 / 60；画质即码率，选「自动」时由手机端按屏幕尺寸决定
- 所有设置改动即时保存到 `%APPDATA%\LanScreen\settings.ini`，下次启动自动恢复

## 二、扩展屏（手机当第二块显示器）

扩展模式需要一块「虚拟显示器」来承载第二个桌面。项目内置了开源的 [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver)（SignPath 签名版，正常系统可直接安装，不需要开测试模式）。

安装做的事：

1. 把驱动签名证书导入「受信任的发布者」
2. 写入 `C:\VirtualDisplayDriver\vdd_settings.xml`（1920×1080 / 2560×1440 等手机常用分辨率，60Hz）
3. 用 `nefconc.exe` 安装驱动包并创建 `Root\MttVDD` 设备节点

虚拟显示器**只在 LanScreen 运行期间存在**：启动程序时自动启用，关闭程序（包括从托盘退出）时自动禁用。所以平时桌面上不会多出一块看不见的屏，窗口也就不会被拖到右侧黑区里。

如果程序被强制结束（任务管理器结束进程 / 崩溃），虚拟屏会留在桌面上；重新打开 LanScreen 再正常关闭一次即可移除，或管理员运行 `driver\uninstall-vdd.ps1`。

「开始投屏（扩展模式）」时程序会：

1. 用 `DisplaySwitch /extend` 把桌面扩展到虚拟屏
2. 按界面「虚拟屏分辨率」把虚拟屏设为 1280×720 / 1600×900 / 1920×1080（默认）/ 2560×1440（平板）
3. 只抓虚拟屏所在的那块矩形区域（`-region`），所以手机看到的是独立的第二桌面

想卸载：以管理员运行 `driver\uninstall-vdd.ps1`。

> 虚拟显示器是内核/用户态显示驱动，少数情况下（例如大版本显卡驱动更新后）可能出现显示顺序错乱。真遇到黑屏，可按 `Win+P` 切回「仅电脑屏幕」，或进设备管理器卸载「Virtual Display Driver」。

## 三、直接用命令行跑主机端

不想用界面时，`host-win\LanScreenHost.exe` 仍可单独运行（会打印彩色控制台信息）：

| 参数 | 说明 |
| --- | --- |
| `-port 47811` | 视频端口 |
| `-fps 30` | 帧率，10~60 |
| `-codec auto` | `auto` / `qsv` / `nvenc` / `amf` / `x264` |
| `-capture auto` | `auto` / `ddagrab`（DXGI，推荐）/ `gdigrab`（兼容） |
| `-region 1920,0,1920,1080` | 只抓屏幕某块区域，扩展屏模式就是用这个 |
| `-bitrate 8000000` | 强制码率（bps），不填则由手机端决定 |
| `-mouse false` | 不采集鼠标指针 |
| `-ffmpeg "D:\ffmpeg\bin\ffmpeg.exe"` | 手动指定 ffmpeg |

依赖：本机需有 `ffmpeg.exe`（自动在 PATH、程序目录、`C:\Program Files\ffmpeg\bin` 中查找）。

## 四、手机端

已编译好的安装包：`lan-screen/LanScreen.apk`（debug 签名，直接传到手机安装，需允许「安装未知来源应用」）。

自行编译：

```powershell
cd android
$env:JAVA_HOME = "C:\Program Files\Java\jdk-17"   # 任意 JDK 17+
.\gradlew.bat assembleDebug
# 产物: app/build/outputs/apk/debug/app-debug.apk
```

手机与电脑连**同一个 WiFi/路由器**，打开 App 即自动连上，界面左上角会显示「正在搜索 / 已连接」，连上后提示条 4 秒自动隐藏，点一下屏幕可再次查看。

## 五、编译 Windows 端

```powershell
# 界面 + 主机端一起编译（需要 Go；界面用系统自带 .NET Framework 4.8 编译器，无需装 SDK）
powershell -ExecutionPolicy Bypass -File host-win-ui\build.ps1
```

产物：`host-win-ui\LanScreen.exe`，并自动把 `LanScreenHost.exe` 复制到同一目录。分发时把 `LanScreen.exe`、`LanScreenHost.exe`、`driver\` 放在一起即可。

## 六、工作原理

1. 手机向 `255.255.255.255:47810` 和各网卡子网广播地址发送 `LANSCREEN_DISCOVER`
2. 电脑回包：`{"app":"lanscreen","name":"主机名","port":47811}`
3. 手机连 TCP 47811，发一行握手 JSON（分辨率/帧率/码率，取手机屏幕尺寸）
4. 电脑按该尺寸启动 ffmpeg：`ddagrab`（或指定 `-region` 用 `gdigrab`）→ 等比缩放补黑边 → 硬件 H.264 → Annex-B 裸流
5. 每帧按 `4 字节长度 + 1 字节类型 + 数据` 推送；类型 1 为视频帧、2 为 SPS/PPS 配置
6. 新设备接入时电脑丢弃画面直到下一个关键帧（关键帧间隔 0.5 秒），避免花屏
7. 手机用 MediaCodec 硬解，直接渲染到 SurfaceView

## 七、常见问题

- **手机一直显示「未找到电脑」**：90% 是防火墙。先点界面里的「放行防火墙」；再确认手机和电脑在同一网段（公司 WiFi 常开 AP 隔离，会禁止设备互访）。
- **点开始后立刻退出**：多半是没装 ffmpeg，日志里会写「未找到 ffmpeg.exe」。
- **画面卡顿/帧率低**：看任务管理器里 `ffmpeg` 的 CPU 占用。集显机器上 1080p 抓屏 + 缩放是瓶颈，可以把帧率降到 30；独显机器确认编码器用的是 `nvenc`。
- **第一次连接要 2 秒**：ffmpeg 启动 + 等关键帧，属正常；之后断开重连约 0.3 秒。
- **黑边**：手机屏幕比例与 Windows 桌面不同，电脑端会等比缩放并补黑边，保证画面不变形。
- **扩展模式提示「未能激活虚拟显示器」**：打开「设置 → 系统 → 显示」，手动把虚拟屏设为「扩展」后重试。

## 八、后续可扩展

- 触控映射为鼠标（手机点按/拖动 → Windows 鼠标）
- 声音回传（WASAPI 采集 + AAC）
- 手机端自定义画质/帧率
