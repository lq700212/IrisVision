using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using IrisVision.Controls;
using IrisVision.Models;
using IrisVision.Services;
using IrisVision.Utils;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Views
{
    /// <summary>
    /// 控制中心主窗体。
    /// 【界面布局】（V2.18.64：原生标题栏已删，改自绘标题栏；样式为无边框 + 自绘顶栏）
    /// ┌───────────────────────────────────────────────────────────────────┐
    /// │ [软件图标] 光阑视界                      [登录▣] [设置⚙]  ─  □  ✕ │ ← _appTitleBar
    /// │                                    （KxTitleBar；图标按钮=Dock 右对齐，│
    /// │                                      系统三钮=自绘，全屏=Bounds铺工作区）│
    /// ├───────────────────────────────────────────────────────────────────┤
    /// │ 产品型号:[cmbModel▾] 序列号:[框·只读][人工补录] 总数:0 OK:0 NG:0      │ ← pnlTitleBar
    /// │        [结算本件]                    ●PLC ●扫码枪 ●上相机 ●下相机    │   （业务条）
    /// │（业务条实际为单行，受注释宽度限制拆两行示意；                          │
    /// │  V2.18.64 起【登录】【设置】已移出自绘标题栏，本行只剩【结算本件】；   │
    /// │  【设置⚙】下拉：系统配置/软件调试/语言/主题/数据报表/软件授权，        │
    /// │  V2.18.16 按钮改名；V2.18.24 换圆角卡片菜单（文字行+悬停高亮+分隔线，   │
    /// │  键盘 ↑↓/Enter/Esc 可用，宽度按最长文字自适应）；                       │
    /// │  相机灯/下拉显示配置名称：有名称显名称，无名称回退"相机N"即序号；      │
    /// │  ≤2台相机名限长10字符超出"…"截断、灯宽自适应，悬停看完整名/IP/状态；  │
    /// │  ≥3台聚拢成"总标签+下拉"）                                            │
    /// ├───────────────────────────────────────────────────────────────────┤
    /// │  ┌──────┐ ┌──────┐ ┌──────┐ ┌──────┐ ┌──────┐                  │
    /// │  │ W1   │ │ W2   │ │ W3   │ │ W4   │ │ W5   │                   │
    /// │  │ [OK] │ │ [NG] │ │ [OK] │ │ ...  │ │ [NG] │                   │
    /// │  └──────┘ └──────┘ └──────┘ └──────┘ └──────┘                  │
    /// │  （Rows × Columns 个窗口，逐次环形刷新；外层 pnlWindowScroll      │
    /// │   AutoScroll=true，行多超高时右侧出滚动条、滚轮下滑）              │
    /// ├───────────────────────────────────────────────────────────────────┤
    /// │ 状态:等待PLC主站到位…（左下角；型号切换成功时变绿显示"型号切换完成"）     │
    /// └───────────────────────────────────────────────────────────────────┘
    /// 窗口放大/还原（V1.12.15）：鼠标左键双击任一显示窗口 → 该窗口全屏放大（整屏含任务栏），
    ///   再次双击 / 按 Esc → 还原回窗口矩阵原位置；全屏时画面仍随检测实时刷新（移动的是同一控件）。
    /// 序列号手动输入（V1.12.17 弹窗 / V1.12.19 框内直录 / V2.14.6 恢复弹窗）：标题栏"序列号"框
    ///   （lblSerial，V2.14.7 由 TextBox 换回历史 Label 只读框）为**只读展示 + 弹窗录入**交互——
    ///   扫码枪收码自动覆盖框内文本；
    ///   需要手动补录（无扫码枪 / 扫码枪没读到码 / SN 修改）时，点序列号框右侧**【人工补录】按钮**
    ///   （btnManualSerial，V2.14.7 起唯一入口，**双击框弹窗已取消、框上无 ToolTip**），
    ///   弹 SerialInputForm 录入对话框：预填当前 SN、点【确定】（非空才提交）/【取消】关闭。
    ///   确定后调 SetManualSerial（与扫码枪收码等效，可推进"等 SN"阶段）并刷新标题栏。
    ///   为什么恢复弹窗：框内直录时 txtSerial 本身可编辑，与扫码枪自动收码"抢"同一个输入框，
    ///   扫码枪一推码就把人工输入顶掉，且"无确认按钮"让现场不清楚什么时候生效——两条通道
    ///   应彻底隔离（扫码=自动覆盖只读框；手动=独立弹窗+确认按钮）。
/// 标题栏：左起信息字段（按配置开关）→ 产品型号下拉（V2.8，可直接切型号）→ 【结算本件】常驻按钮
///   （V2.18.12，从原【选项】下拉移出常驻，测试只拍几个点位就要传 MES 的高频操作）
///   → 【登录】（V2.18.16：未登录弹登录框、已登录弹账号菜单）
///   → 【设置 ▾】（系统配置/软件调试[仅开发者]/语言/主题/数据报表/软件授权）→ 连接指示灯；
    ///   - 连接指示灯从右到左：●相机N..●相机1 → ●扫码枪 → ●PLC（Dock.Right 先 Add 靠左）。
    ///     扫码枪灯显示"扫码枪：已连接/未连接"，绿=已连接、红=未连接（V1.12.6，聚合刷新）；
    ///     PLC 灯三态（V1.12.11 从站模式）：绿=主站已连入 / 黄=监听就绪等待主站 / 红=监听失败
    ///     （悬停 ToolTip 给出状态含义与排查方向，见 UpdatePlcStatus）。
    ///   - OK/NG 计数默认"实心彩色色块 + 白字"高亮（绿底=OK、红底=NG），关闭
    ///     DisplayConfig.TitleOkNgHighlight 则回退普通彩色文字；
    /// 底部栏：仅状态文本，固定在左下角。
    /// 职责：只做界面呈现 + 事件绑定，业务编排在 ProductionCoordinator。
    /// 静态布局控件（标题栏字段/设置按钮/PLC灯/扫码枪灯/状态栏/窗口矩阵容器）在
    /// MainForm.Designer.cs 中由设计器维护；动态控件（相机灯/窗口矩阵内容）在此运行时生成。
    /// 【设置】→【系统配置】保存后不重启：ApplyRuntimeConfig 停旧服务层、按新配置全量重建服务与界面
    /// （V1.6.0，连接惰性 + 后台心跳自动按新 IP 重连，等效"断开重连"）。
    /// </summary>
    public partial class MainForm : Form
    {
        private AppConfig _config;
        private PlcService _plc;
        private List<KeyenceIV4Camera> _cameras;   // 多台相机各一个服务实例（V1.1.0）
        private ImageStore _imageStore;
        private ProductionCoordinator _coordinator;
        private ConnectionMonitor _monitor;
        private S7RelayService _s7Relay;            // S7-300 中转服务（V2.18.0）：SN/判定写 S7 的 DB1 给 MES 读；归主窗体所有
        private ReportService _report;              // 本地数据报表（V2.18.2）：件级+点位级记录进 SQLite（复用 Kaleidoscope KxSqliteStore）；归主窗体所有
        private List<IScanner> _scanners = new List<IScanner>();   // 扫码枪列表（多台各一个实例，V1.8.1 起支持多台；串口/基恩士 TCP 无协议按各自 Mode 二选一）
        private Label[] _lblCamStatuses;            // 每台相机一个连接指示灯（≤2台模式，按相机下标对齐）
        private KxPillComboBox _cmbCamOverview;     // 相机下拉列表（≥3台模式）：自绘圆角外壳，项文本带状态圆点前缀
        private int[] _camOverviewOrder;            // ≥3台模式下拉项排序映射：下拉项下标 i → 相机下标（掉线相机排最前，V2.15.16）
        private Panel _pnlCamOverview;              // ≥3台模式的容器：装下拉框统一垂直居中（V2.15.16 起只剩下拉框，无总标签）
        private ToolTip _camTip;                    // 相机下拉框的悬停明细提示（列出每台相机连/断）
        private ToolTip _aboutTip;                  // 设置按钮的悬停提示（V2.17.0 引入，V2.18.16 改名，惰性创建）
        private ToolTip _settleTip;                 // 结算本件按钮悬停提示（V2.18.12，惰性创建）
        private ToolTip _loginTip;                  // 登录按钮悬停提示（V2.18.16，惰性创建）

        // ────────────── 登录会话（V2.18.16 正式用户系统）──────────────
        // 【为什么要有会话】旧版每次点【系统设置】都必须重新登录，一人一天要输几十遍密码，
        // 现场直接拿胶带把密码贴在显示器上——反而更不安全。现改为"登录一次、会话保持"：
        //   · _currentUser/_currentRole：当前登录账号与角色（None=未登录）；
        //   · _lastAuthUtc：最近一次登录成功/授权通过的时间，用于空闲超时判定；
        //   · 超时分钟数取 SecurityConfig.SessionTimeoutMinutes（默认 30，0=本次运行不过期）。
        // 会话只存内存（不落盘），重启软件必须重新登录——现场共用电脑不会留下免密入口。
        private string _currentUser = "";
        private LoginRole _currentRole = LoginRole.None;
        private DateTime _lastAuthUtc = DateTime.MinValue;

        // 授权门禁对【设置】下拉里"系统配置"项的可用性（V2.18.16）：未激活/试用到期时置 false。
        // 为什么用字段而不是直接改控件：系统配置已收进下拉，控件每次打开现建、没有常驻实例；
        // 下拉构建时读这个字段决定该项 Enabled。默认 true（启动后由授权巡检刷新）。
        private bool _menuSettingsEnabled = true;

        // 授权放行结论的**缓存**（V3.1.1）：状态栏每次写都要用它判断"红色未激活告警要不要独占状态栏"，
        // 而状态栏写入点包含协调器流程状态（100ms 级高频路径）——不能在那里问 native
        // （LicenseRuntime.IsAllowed 会走完整性校验，挂在高频路径上是项目明令禁止的）。
        // 故结论只在三个低频判定点刷新：启动同步 / 激活成功后 / 每小时巡检。
        private bool _licenseAllowed = true;
        private ToolTip _plcTip;                    // PLC 灯悬停提示（说明三态灯当前含义，V1.12.11）
        private bool _modelComboInit;     // 型号下拉程序内初始化/刷新时防误触 SelectedIndexChanged
        private bool _modelComboWired;    // 型号下拉事件是否已挂线（构造与热更都会走 InitModelCombo，只挂一次）

        // 扫码枪异常弹窗节流（V2.14.32）：避免扫码枪持续报 ERROR 时弹窗轰炸操作员。
        // 记录上次弹窗的时间点，两次真实弹窗间隔必须 ≥ 该窗口，中间再次失败只进日志不再弹窗。
        private static readonly TimeSpan ScannerFailPromptThrottle = TimeSpan.FromSeconds(30);
        private DateTime _lastScannerFailPromptUtc = DateTime.MinValue;

        // 标题栏序列号框"未受理码"状态（V3.0.10）：扫码枪在无 PLC 扫码请求（40001≠1）的空闲期推来的码
        // （常见于 TCP 重连自动重发 LON 读回旧码、读码器自行读码）不是本件上报的 SN——仅显示并加"未受理"
        // 前缀 + 橙棕警示配色（见 OnSerialScanned / ApplyTitleBarStripTheme），避免与正常受理码混淆。
        // 只在 UI 线程读写；OnRoundStarted / 人工补录成功 / 正常受理码 / 协调器重建 / 标题栏重建时复位。
        private bool _serialUnaccepted;
        // V3.0.10：最近一次"空闲期收到的未受理码"文本（只用于「未受理 · xxx」显示与切换语言时重拼前缀；
        // 它绝不是本件 SN，不会进 LatestSerialNumber/S7/MES/报表）。已受理码/人工补录/新一轮开始/标题栏重建时清空。
        private string _lastUnacceptedCode = "";

        // 扫码枪异常弹窗"今日不再提醒"（V2.14.32 增强）：操作员在 ScannerFailForm 勾选后，
        // 记录当天日期，当日后续扫码枪失败一律不弹窗（业务 NG 判定照旧、日志照记），次日自动恢复。
        private DateTime _scannerFailMuteDate = DateTime.MinValue;

        /// <summary>
        /// 显示窗口集合（V1.12.28 起按"窗口编号"索引，不再用数组下标）：
        /// 禁用的窗口（当前型号 ModelWindowPointMap.Enabled=false，V3.0.0 前是全局
        /// DisplayConfig.WindowEnabled）不在矩阵显示、不建控件，
        /// 因此窗口编号与格子位置不再是 1:1 连续——用字典按编号存取，OnInspectionFinished
        /// 拿到窗口编号即可找到对应控件刷新。键=窗口编号（1 起），值=该窗口的显示控件。
        /// </summary>
        private readonly Dictionary<int, CameraDisplayControl> _windowControls = new Dictionary<int, CameraDisplayControl>();

        /// <summary>
        /// 每个窗口"已经显示过"的最大检测序号（V3.0.5）：键=窗口编号，值=最近显示的那一拍的
        /// `WindowData.SeqNo`。用途 = 丢弃**旧拍晚到**的图——图片有两条显示路径（检测完成立即显示、
        /// 归档后补发），补发是后台 Task，可能比下一拍的显示更晚到达；没有守卫就会出现
        /// "旧图盖新图"。协调器重建（切型号/热更）时 `_seqNo` 从 0 重新计数，因此
        /// `SubscribeCoordinatorEvents` 里必须清空本字典（否则新序号永远小于旧值、图全被丢弃）。
        /// </summary>
        private readonly Dictionary<int, int> _windowShownSeq = new Dictionary<int, int>();

        // 窗口双击放大/还原全屏（V1.12.15）：双击任一显示窗口 → 全屏显示，再双击/Esc → 还原。
        private Form _fullScreenForm;                  // 全屏承载窗体（无边框、置顶、覆盖全屏）
        private CameraDisplayControl _fullScreenWindow;// 当前被放大的窗口（从 grid 移入全屏窗体）
        private TableLayoutPanelCellPosition? _fullScreenCell; // 该窗口在 grid 里的原单元格（还原时放回）

        /// <summary>
        /// 序列号显示框的设计宽度（V2.18.44）：窗口变窄时允许临时压缩到 120px 保按钮，
        /// 每次重排前用它恢复设计宽度（避免越排越窄、永远回不去）。
        /// </summary>
        private int _serialBoxDesignWidth;

        /// <summary>
        /// 主窗体"窗口化"尺寸（V2.18.44）：启动时先把自己摆成这个 Bounds，再最大化。
        /// Windows 会把它记作该窗口的还原位置——用户点系统标题栏【还原】就回到这里。
        /// <para>为什么自己留一份：① 启动日志里打印实际还原尺寸，现场排查"点还原没反应"时
        /// 能直接看到它是不是等于工作区；② 回归探针可按同一纯函数（UiLayout.WindowedBounds）
        /// 复算并对比。<b>V2.18.64 起还原位置由主窗体自己保管</b>（无边框 + Bounds 方案，
        /// 不再交给 Windows 的 WindowState 记忆），见 RestoreWindowed。</para>
        /// </summary>
        private Rectangle _windowedBounds = Rectangle.Empty;

        /// <summary>
        /// 无边框主窗体的"全屏（最大化）"状态（V2.18.64）。
        /// <para><b>为什么不用 WindowState.Maximized</b>：窗体已改 FormBorderStyle=None
        /// （原生标题栏整条删掉、改自绘），无边框窗体走系统最大化会盖住任务栏、
        /// 把自绘标题栏顶出屏幕（AGENTS 屏幕适配红线）。本程序的全屏 = <c>Bounds = 工作区</c>，
        /// 由本字段记录当前处于哪一态：计时/绘制最大化钮（单矩形 ↔ 还原双矩形）都读它。</para>
        /// <para>同步时机：<see cref="ToggleMaximize"/> 主动切换、<see cref="SyncMaximizedState"/>
        /// 在 Resize 后按"当前 Bounds 是否等于工作区"兜底校正（用户 Aero Snap/拖动时也不会失真）。</para>
        /// </summary>
        private bool _isMaximized;

        /// <summary>
        /// 主窗体"窗口化圆角"的重建委托（V3.0.0，见 <see cref="UiRound.ApplyWindowCorners"/>）。
        /// <para>为什么存成字段：<c>Bounds = 工作区</c> 触发的 Resize 回调里 <see cref="_isMaximized"/>
        /// 还是旧值（先改 Bounds 再改标志），只靠 Resize 会漏一拍；所以
        /// <see cref="MaximizeToWorkArea"/>/<see cref="RestoreWindowed"/>/
        /// <see cref="SyncMaximizedState"/> 状态改完后要显式调一次（委托内部有缓存，重复零成本）。</para>
        /// </summary>
        private Action _rebuildWindowCorners;

        /// <summary>
        /// 顶部自绘标题栏左侧的图标位图（V2.18.64）。
        /// <para>从 <see cref="AppIcon.Get"/>（进程级 Icon 单例，绝不能 Dispose）按 24×24
        /// 重新取样一份位图交给 KxTitleBar.GlyphImage——32×32 直接缩到 18 会发虚，
        /// 所以自己 new Icon(size).ToBitmap()。本字段归主窗体所有，FormClosing 释放。</para>
        /// </summary>
        private Image _titleIconImage;

        // 统计
        private int _total, _ok, _ng;

        // 授权计时器（V2.17.0 引入；V2.18.4 判定源换成 ECDsa LicenseGate，节奏不变）：
        // Windows.Forms.Timer，1 小时一格，在 UI 线程重算授权状态：
        // 试用到期/未激活/指纹不符 → 置灰【设置】→【系统配置】菜单项并提醒一次；
        // 【V3.0.25 口径反转】不再只是"置灰一个菜单项、检测照跑"——未激活会**停止与现场设备通讯**
        // （汇川 PLC 不监听 502 / 相机不建连 / S7-300 不写 DB1 / 扫码枪不连），产线无法生产。
        // 【设置】按钮与【软件授权】菜单项永不置灰（置灰了就进不去授权=死锁）。
        private System.Windows.Forms.Timer _licenseTimer;

        // 序列号"人工补录"按钮悬停提示（V2.15.0 国际化：切语言时刷新文本，故存为字段）
        private ToolTip _serialTip;

        public MainForm()
        {
            InitializeComponent();   // 先解析设计器里的静态控件（否则后续代码引用会拿到 null）

            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision，
            // 与桌面快捷方式/资源管理器图标同一来源，见 Utils\AppIcon 类注释）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            _config = ConfigStore.Load();

            // V2.15.3 修复"重启语言不保持"：把配置里持久化的语言（language 字段）同步给全局
            // I18n.Language，否则它永远停留在默认"zh-CN"，启动后界面恒中文（关闭前切到英文、
            // 重启又变回中文）。放在这里（Load 后、一切界面文本初始化之前）同步：
            // 后续 BuildServices/InitTitleBarRuntime/ApplyLanguage 里的 I18n.T 全都按配置语言取值；
            // setter 触发的 LanguageChanged 此刻尚无订阅者（SubscribeEvents 在后面），安全。
            I18n.Language = _config.Language;

            // V2.16.2 深色模式：把配置里持久化的主题同步给全局 AppTheme（与上面语言同步同理，
            // 放在一切界面上色之前；setter 触发的 ThemeChanged 此刻尚无订阅者，安全）。
            AppTheme.Theme = _config.Theme;

            // V2.18.64：装配顶部自绘标题栏（图标/软件名/登录·设置图标按钮/系统三钮）。
            // 必须在 AppTheme/I18n 同步之后（要取主题色与文案）、InitTitleBarRuntime 之前
            // （后者负责给两个图标按钮挂 Click 事件）。
            InitAppTitleBar();

            BuildServices();         // PLC/多相机/图像/协调器 就绪（相机灯数量依赖 _cameras）
            InitTitleBarRuntime();   // 按配置补全标题栏：文案/可见性/型号下拉/动态相机灯/紧凑重排
            BuildWindowGrid();       // 窗口矩阵（用设计器的 gridCameraWindows 容器，动态重建行列）
            SubscribeEvents();
            _coordinator.Start();
            ApplyLanguage();   // V2.15.0 国际化：构造末尾统一按配置语言刷新界面文本
            ApplyTheme();      // V2.16.2 深色模式：构造末尾按当前主题全量上色（含动态窗口）

            // V3.0.0：窗口化状态四角圆角（最大化贴边直角）。
            // 放在构造最末：此时标题栏/窗口矩阵/主题全部就绪，Resize 订阅链已由
            // SubscribeEvents 挂好（本方法追加的 Resize 处理器排在 SyncMaximizedState 之后，
            // 兜底路径能读到正确的最大化状态）。状态切换由三个方法显式重建。
            _rebuildWindowCorners = UiRound.ApplyWindowCorners(this, () => _isMaximized);
        }

        /// <summary>组装底层服务（PLC/多相机/图像/协调器）。</summary>
        private void BuildServices()
        {
            _plc = new PlcService(_config.Plc);
            // V2.14.14：把初始型号交给 PLC 服务——从站建站成功后立即写进型号区（40007=序号+
            // 40008~40012=字符串），PLC 不触发扫码也能读到当前型号（见 PlcService.SetCurrentModel）。
            _plc.SetCurrentModel(_config.ProductModel);

            // 多相机：配置列几台就建几个相机服务实例，各自独立连接/触发/存图
            _cameras = new List<KeyenceIV4Camera>();
            var cams = _config.Cameras ?? new List<CameraConfig>();
            // 空配置兜底两台默认相机（V1.9.8：现场相机 IP 已写死，见 CameraConfig.DefaultCameras）。
            // 注意 cams 是 _config.Cameras 的引用，AddRange 修改会直接生效到配置；仅空列表兜底，
            // 不影响"用户在设置里配了几台就用几台"的既有行为。
            if (cams.Count == 0) cams.AddRange(CameraConfig.DefaultCameras());
            foreach (var c in cams)
                _cameras.Add(new KeyenceIV4Camera(c));
            // V2.13.8：把各相机结果寄存器地址注册给 PLC 服务——从站就绪时统一清 0
            // （上电/断电重启后结果寄存器不残留旧值，见 PlcService.ResetResultRegisters）
            _plc.SetCameraResultAddresses(cams);
            LogHelper.Info($"BuildServices：共创建 {_cameras.Count} 台相机：{string.Join(" / ", _cameras.ConvertAll(x => x.IpLabel))}");

            _imageStore = new ImageStore(_config.Image);
            // V2.13.6：为每台相机启动其 FTP 取图目录的 FileSystemWatcher（AddMonitor 幂等去重，
            // 目录不存在自动建）。相机一推图事件就置位协调器里的信号，等图流程立即唤醒（信号加速）。
            // 目录取相机配置 FtpUploadDir，留空回退全局 FtpRootDir（与协调器 FtpDirFor 同规则）；
            // 监听线程只发事件，不做取图/归档（那些在协调器后台 Task 里），不违反"UI 禁 IO"红线。
            for (int ci = 0; ci < cams.Count; ci++)
            {
                string dir = string.IsNullOrWhiteSpace(cams[ci]?.FtpUploadDir)
                    ? _imageStore.DefaultFtpDir
                    : cams[ci].FtpUploadDir.Trim();
                _imageStore.AddMonitor(dir, ci);
            }

            // V2.14.12：启动"存图目录定期清理"后台任务（默认保留 30 天，每天在后台线程清理
            // 过期日期目录；启动后 30 秒跑第一次、之后每 24 小时一次，见 ImageStore.StartPeriodicCleanup）。
            // 热更/关窗时旧 ImageStore Dispose 会自行停掉定时器，这里只对当前新实例启动。
            _imageStore.StartPeriodicCleanup();
            // V2.18.0：S7-300 / MES 中转服务（s7Relay 段配置）——本件 SN 与判定写进 S7-300 的 DB1，
            // 客户 MES 只读 DB1（MES 点表不改）。这是现场"MES 拿数据"的正式通路（也是唯一通路：
            // V2.18.22 起已删除另两条 SN 去向——写汇川 SN 区、直传 MES HTTP）。
            // Enabled=false 时不建连不刷日志。与 PlcService 同级归主窗体所有：
            // 热更/关窗 Dispose（见 FormClosing/ApplyRuntimeConfig），切型号只重建协调器、本服务复用同一实例。
            _s7Relay = new S7RelayService(_config.S7Relay);
            _s7Relay.Start();
            // V2.18.2：本地数据报表服务（report 段配置）——按"件 + 点位"两级把 SN/上下相机结果/
            // 点位明细/图片路径记进本地 SQLite，供现场排查与追溯。**只写本地库、不参与生产流程**
            // （写库走 KxSqliteStore 唯一写线程，业务线程只入队微秒级返回；报表故障只记日志）。
            // 与 PlcService/S7RelayService 同级归主窗体所有：热更/关窗 Dispose，
            // 切型号只重建协调器、本服务复用同一实例（件上下文不因切型号丢）。
            _report = new ReportService(_config.Report);
            _report.Start();
            // 协调器构造尾部参数：S7 中转服务 + 本地报表服务
            // （SN 交付收口见 DeliverSerialNumber，判定中转见 DoCameraShot 的判定即写处）
            // 【V3.0.0】窗口启用状态按型号解析（DisplayConfig.ResolveWindowEnabled），
            // 不再直接传全局 display.windowEnabled（已退役，见字段注释）。
            int windowCount = WindowCount();
            _coordinator = new ProductionCoordinator(_plc, _cameras, cams, _imageStore,
                DisplayConfig.ResolveWindowEnabled(
                    _config.Display.WindowPointMaps, _config.ProductModel, windowCount),
                _config.ProductModel, _config.Display.WindowPointMaps,
                windowCount, _s7Relay, _report);

            // 连接健康监控：后台心跳 + 断连自动重连 + 边沿日志（不影响任何 UI 刷新）
            _monitor = new ConnectionMonitor(_plc, _cameras);

            // 扫码枪（V1.8.1 起支持多台）：每台按各自的 ScanConfig.Mode 选实现——
            // "Tcp"=基恩士 SR 以太网无协议，其余按串口兜底。扫码枪断连自愈由实现类内部完成，
            // 不占 ConnectionMonitor。列表为空则不留任何扫码枪（序列号走手动输入/模拟）。
            _scanners = new List<IScanner>();
            foreach (var sc in _config.Scanners ?? new List<ScanConfig>())
                _scanners.Add(BuildScanner(sc));

            // V1.12.16 两阶段流程：把扫码枪注入协调器，供"扫码到位→触发扫码→等SN"阶段使用
            // （协调器在 BuildServices 里比扫码枪先创建，故用方法注入而非构造参数）。
            _coordinator.AttachScanners(_scanners);
        }

        /// <summary>
        /// 按配置创建一台扫码枪实例。
        /// "Tcp" → ScannerTcpService（基恩士 SR 系列 TCP/IP 无协议，上位机作客户端收条码行）；
        /// 其余 → ScannerService（串口 RS-232）。两者实现同一 IScanner 接口。
        /// </summary>
        private static IScanner BuildScanner(ScanConfig scan)
        {
            // 空安全比较：Mode 为 null/空时一律走串口分支（ScannerService），不按旧配置兜底，
            // 只是防止配置里 mode 被手写成 null 导致 .Trim() 空引用崩溃。
            if (scan.Mode?.Trim().Equals("Tcp", StringComparison.OrdinalIgnoreCase) == true)
            {
                return new ScannerTcpService(scan);
            }
            return new ScannerService(scan);
        }

        /// <summary>
        /// 装配顶部自绘标题栏（V2.18.64）。
        /// <para><b>为什么改成自绘标题栏</b>：用户要求删掉 Windows 原生标题栏
        /// （"原生菜单栏"），改为与软件风格一致的自定义栏——左上角保留软件图标 + 软件名，
        /// 右上角保留最小化/全屏/关闭三钮，并把原来挤在业务条上的【登录】【设置】
        /// 两个文字按钮改成图标按钮放到标题栏右侧。</para>
        /// <para><b>分工</b>：KxTitleBar（库内）负责画渐变底/图标/标题/系统三钮、拖窗、
        /// 双击最大化、DPI 与换肤；本方法只做"装配"——给图标、给配色、把两个图标按钮
        /// 塞进 HostArea、把最大化/还原交给 MainForm（无边框窗口不能用 WindowState 最大化）。</para>
        /// <para>调用时机：构造里（AppTheme/I18n 已同步、ConfigStore 已加载之后、
        /// InitTitleBarRuntime 挂事件之前）。</para>
        /// </summary>
        private void InitAppTitleBar()
        {
            if (_appTitleBar == null) return;

            // ① 左上角图标：从 exe 内嵌主图标（AppIcon 进程级单例，不能 Dispose）
            //    重新取一份 24×24 位图给标题栏用（直接缩 32→18 会发虚）。
            try
            {
                Icon appIcon = Utils.AppIcon.Get();
                if (appIcon != null)
                {
                    using (var sized = new Icon(appIcon, new Size(24, 24)))
                    {
                        _titleIconImage = sized.ToBitmap();
                        _appTitleBar.GlyphImage = _titleIconImage;
                    }
                    // 图片图标自带完整外观，不套"18×18 半透明白胶囊底"。
                    _appTitleBar.ShowGlyphBadge = false;
                    _appTitleBar.LeftInset = 12;
                }
            }
            catch (Exception ex)
            {
                // 图标是"面子"：取不到也不许影响启动（与 AppIcon 的容错口径一致）。
                LogHelper.Warn("标题栏图标加载失败（不影响功能）：" + ex.Message);
            }

            // ② 系统三钮：最大化/还原由主窗体接管（Bounds = 工作区），
            //    三钮当前状态也从 _isMaximized 读（无边框窗体的 WindowState 恒 Normal）。
            _appTitleBar.MaximizeToggle = ToggleMaximizeForTitleBar;
            _appTitleBar.IsMaximizedProvider = () => _isMaximized;

            // ③ 右侧宿主图标按钮：登录（人像+Nod）/ 设置（字体齿轮 E713 + Spin）。
            //    尺寸按 DPI 在 LayoutAppTitleBarHostItems 里算；这里先塞进容器。
            //    V2.18.65：图标占比从库默认 0.5 提到 0.6——用户反馈"太小、不醒目"，
            //    0.5 时 34px 壳里图标只有 17px，线条视觉重量明显不足（现场截图坐实）。
            //    V3.0.2：设置按钮改用库内 KxSettingsButton 预设，这里不再重复赋值。
            //    V3.0.3：库 V1.14.1 把预设改为"Segoe MDL2 Assets E713 字体齿轮 + 32px 壳"
            //    （悬停预转 45°，与 8 齿对称轴吻合），宿主尺寸常量同步库值——
            //    两按钮仍同高，登录按钮宽度由等级文字测量决定。
            //    GlyphRatio 是幂等属性（同值直接返回），OnShown 复调也无副作用。
            btnLogin.GlyphRatio = TitleIconButtonGlyphRatio;
            _appTitleBar.AddHostItem(btnLogin);
            _appTitleBar.AddHostItem(btnAbout);
            LayoutAppTitleBarHostItems();

            // ④ 配色与文案（I18n 在构造里已同步，可直接取）。
            ApplyAppTitleBarTheme();
        }

        // ============================================================
        // 标题栏图标按钮几何（V2.18.65）
        //
        // 【为什么从 28 调到 34】用户实拍反馈"这两个图标太小了、不醒目"：
        //   28px 壳 + GlyphRatio 0.5 → 图标只有 14px、描边约 1.2px，在 44px 高的
        //   标题栏上像两枚"小点"，既不像可点按钮、也不容易看清人像/齿轮语义。
        //   34px 壳 + 0.6 → 图标约 20px、描边约 1.7px（KxIconPaths.StrokeWidthFor
        //   会随尺寸等比换算），视觉重量提升约 45%，与右侧 40 宽的系统三钮比例协调。
        // 【为什么不做成和系统钮一样高】图标按钮是"业务入口"、系统钮是"窗口操作"，
        //   层级不同；等高会和关闭钮抢视线，反而显得杂乱。
        // ============================================================

        /// <summary>标题栏图标按钮的逻辑边长（像素，运行时按 DeviceDpi 再缩放）。</summary>
        /// <remarks>
        /// V3.0.2 起与库内 <c>KxIconButtonCore.SettingsButtonSide</c> 同值：设置按钮
        /// 用的是库预设 <c>KxSettingsButton</c>，本常量继续给登录按钮与 DPI 缩放使用。
        /// V3.0.3 随库 V1.14.1 从 34 改为 32（预设改字体字形后定稿的标题栏档）。
        /// 两者一旦不一致，标题栏里两个圆钮高度就会差一截——改尺寸请两处一起改。
        /// </remarks>
        private const int TitleIconButtonSide = 32;

        /// <summary>图标边长占按钮短边的比例（库默认 0.5 偏小，见上方注释）。</summary>
        /// <remarks>
        /// V3.0.2 起仅登录按钮用它（设置按钮的占比由库预设固定为 0.6，
        /// 与 <c>KxIconButtonCore.SettingsButtonGlyphRatio</c> 同值）；两处要一起改。
        /// </remarks>
        private const float TitleIconButtonGlyphRatio = 0.6f;

        /// <summary>
        /// 标题栏右侧两个图标按钮的尺寸（V2.18.64 引入；V2.18.65 调大到 34；
        /// V3.0.3 随库 V1.14.1 定稿的 32px 标题栏档回调）。
        /// <para>为什么不用设计器尺寸：这两个按钮是运行时加进 <c>KxTitleBar.HostArea</c> 的，
        /// 不参与设计器的 AutoScaleMode.Font 缩放，必须自己按 DeviceDpi 算；
        /// OnShown 与换肤时各调一次（此时窗口句柄已建，DeviceDpi 才是真实值）。</para>
        /// <para>间距也在这里统一设：<c>AddHostItem</c> 默认给每个按钮 4px 左边距，
        /// 32px 的圆挨在一起会显得挤（两个圆几乎相切），改成 10px 的呼吸间距。</para>
        /// </summary>
        private void LayoutAppTitleBarHostItems()
        {
            if (_appTitleBar == null || btnLogin == null || btnAbout == null) return;
            float scale = 1f;
            try { scale = DeviceDpi / 96f; } catch { scale = 1f; }
            if (scale <= 0f) scale = 1f;
            int side = (int)Math.Round(TitleIconButtonSide * scale);

            // 设置按钮恒为正方形；登录按钮（V2.18.66）在已登录时按库的
            // MeasureRoleLayout 算"圆形图标 + 角色等级文字"的总宽——测量与绘制同源，
            // 未登录/无角色文字时它原样返回 side×side，与 V2.18.65 完全一致。
            // ⚠️ 必须显式赋 Size：KxTitleBar.HostArea 是 FlowLayoutPanel，
            // 只按子控件 Width + Margin 累计宽度，不读 PreferredSize/不自适应内容。
            if (btnAbout.Width != side || btnAbout.Height != side)
                btnAbout.Size = new Size(side, side);
            Size loginSize = btnLogin.MeasureRoleLayout(side);
            if (btnLogin.Size != loginSize)
                btnLogin.Size = loginSize;

            // 左边距按加入顺序排：第一个不额外留白（容器本身已离系统钮 8px 且靠右对齐），
            // 第二个隔开 10 逻辑像素。Margin 变化后必须 PerformLayout 重算宿主区宽度/位置。
            int gap = (int)Math.Round(10 * scale);
            btnLogin.Margin = new Padding(0, 0, 0, 0);
            btnAbout.Margin = new Padding(gap, 0, 0, 0);

            _appTitleBar.PerformLayout();

            // 【V3.0.6 保留】HostArea 的宽度/位置刚由 0 变成实际值，强制它**整块**重绘一次。
            // 库 V1.14.5 起 HostArea 恒为 Color.Transparent、按钮垫底也改由库自动完成，
            // 但"控件宽度在构造期为 0、稍后才变成实际值"这件事没变——这类尺寸跳变下
            // Windows 只会让新暴露的窄条失效（实测 Paint 的 clip 曾只有 {32,0,10,32}），
            // 透明背景要用父控件像素补齐，整块重绘能保证一次到位、不留下半块旧像素。
            // Refresh() = Invalidate + Update（同步画）；构造期无句柄时调用无副作用。
            FlowLayoutPanel hostArea = _appTitleBar.HostArea;
            if (hostArea != null) hostArea.Refresh();
        }

        /// <summary>
        /// 标题栏配色（V2.18.64）：跟随 AppTheme 的浅/深主题。
        /// <para><b>V3.0.6 定稿：44px 自绘标题栏画<b>垂直渐变</b></b>——顶部
        /// <see cref="AppTheme.TitleBarGradientTop"/>（浅色纯白 / 深色亮石墨灰）→ 底部
        /// <see cref="AppTheme.TitleBar"/>（= 业务条底色），标题栏底边与业务条同色收尾，
        /// 看不见接缝；业务条(48px)继续用同一个尾色，再往下是 <see cref="AppTheme.Background"/>
        /// 显示区，只差 4 级亮度——整条顶栏像"从白渐渐融进淡蓝背景"。</para>
        /// <para><b>三条不能改回去的红线</b>：</para>
        /// <para>① <b>不画底部分割线</b>（<c>ShowBottomDivider=false</c>）——那条 1px Border 线
        /// 正是用户实拍"顶栏和下面之间有条明晃晃的分割线、太丑"的来源；</para>
        /// <para>② <b>业务条/状态栏不能跟着渐变</b>——上面 8 个 Label 与胶囊下拉/输入框都按
        /// "父容器底色"铺底（纯色），父面板画渐变会让每个控件露出方块。它们只取渐变<b>尾色</b>；</para>
        /// <para>③ <b>HostArea（登录/设置两个圆钮的容器）必须是透明 + 按钮自动垫渐变</b>——
        /// 库 V1.14.5 起这套已在库内闭环：<c>KxTitleBar</c> 实现 <c>IKxBackdropProvider</c>，
        /// <c>KxIconButton</c> 沿父链自动找到它、用同一份 <c>PaintGradientSlice</c> 重画按钮位置的渐变；
        /// <c>HostArea</c> 在库内恒为 <c>Color.Transparent</c>（透明背景向父自绘要像素）。
        /// <b>宿主不再需要设 <c>PadPainter</c>、不再需要手工画切片/拨回透明</b>——那样做只会
        /// 在库升级后变成第二套重复逻辑（V3.0.6 首版曾在宿主手接，现已收回库层）。</para>
        /// </summary>
        private void ApplyAppTitleBarTheme()
        {
            if (_appTitleBar == null) return;
            try
            {
                Color barTop = AppTheme.TitleBarGradientTop;
                Color barBottom = AppTheme.TitleBar;
                _appTitleBar.GradientFrom = barTop;    // 顶部：浅色纯白 / 深色亮石墨
                _appTitleBar.GradientTo = barBottom;   // 底部 = 业务条底色（无缝衔接）
                _appTitleBar.GradientAngle = 90f;      // 90° = 从上到下（0° 是水平，看着像纯色）
                _appTitleBar.TitleColor = AppTheme.TextPrimary;
                // 【V3.0.6 红线】绝不打开：1px 纯色线正是用户实拍"明晃晃的分割线、太丑"的来源。
                // 想让层次更分明请调 TitleBarGradientTop/TitleBar 的色差，不要加回这里。
                _appTitleBar.ShowBottomDivider = false;
                _appTitleBar.SystemButtonForeColor = AppTheme.TextPrimary;
                _appTitleBar.SystemButtonHoverColor = AppTheme.IsDark
                    ? Color.FromArgb(38, 255, 255, 255)
                    : Color.FromArgb(24, 52, 152, 219);      // 品牌蓝 9% 淡底
                _appTitleBar.SystemButtonCloseHoverColor = Color.FromArgb(229, 72, 77);

                // 【V3.0.6 图标按钮垫底：零配置，库内自动完成】
                // KxIconButton.OnPaint 第 1 步必须先把整块矩形铺掉（不然圆壳/图标的抗锯齿
                // 会混进双缓冲位图的未初始化像素 → 端头脏色），库 V1.14.5 起垫底按三级兜底：
                //   ① 宿主显式 PadPainter → ② 沿父链自动找到 IKxBackdropProvider（本标题栏
                //   即实现者，用同一份 PaintGradientSlice 重画按钮位置的渐变）→ ③ 父链纯色。
                // 所以这里**不需要**再设 PadPainter / 算中间色 / 挂透明守卫：那套是库尚未
                // 自动垫底时的手工兜底，现在接反而成了第二套重复逻辑（改渐变只改库一处）。
                // HostArea 在库内恒为 Color.Transparent，按钮矩形里是"同一次渐变绘制"的
                // 同一段，与左右两侧逐像素连续——这就是"两个圆钮背后不再有色差方板"的成因。
                foreach (var btn in new[] { btnLogin, btnAbout })
                {
                    if (btn == null) continue;
                    // V2.18.65："更醒目"的关键一步——常态图标用品牌蓝（正文深灰太"安静"，
                    // 34px 的第一版仍像装饰）；蓝 = 可点操作，且与业务按钮同色系。
                    // 悬停换"浅色主题更深 / 深色主题更亮"的一档，保证两种底色上都看得出状态变化。
                    // 注意：登录按钮在"已登录角色模式"下，库会用 RoleGlyphColor（默认=RoleTextColor）
                    // 画图标本体，本行的 GlyphColor 只决定"未登录"时的图标色（V2.18.66 用户要求
                    // 图标与等级文字同色：开发者=橙 / 管理员=蓝 / 操作员=灰）。
                    btn.GlyphColor = AppTheme.PrimaryBlue;
                    btn.HoverGlyphColor = AppTheme.IsDark
                        ? Color.FromArgb(120, 190, 240)      // 深色栏：提亮（更"发光"）
                        : Color.FromArgb(31, 108, 160);      // 浅色栏：加深（浅蓝底上亮蓝会发灰）
                    btn.Invalidate();
                }

                // 登录按钮右侧的角色等级文字也要跟着换肤（V2.18.66）：
                // 库默认色是 kaleidoscope 自己的 Token，与本工程品牌色不是一套，
                // 这里显式对齐 AppTheme（橙/蓝/灰三档，深浅主题各取可读的一档）。
                ApplyLoginRoleTextColor();

                // 【V3.0.6 红线】业务条的"库内自绘控件 + 普通 Label"必须在这里显式按主题上色。
                // 原因：AppTheme.ApplyOne 对 Kaleidoscope.UI.WinForms 命名空间整体 return（库控件自管外观），
                // 而业务条这批控件在 MainForm.Designer.cs 里写死了浅色值——
                //   lblSerial / cmbModel 底 = Color.White、lblTotal/lblSerial 字 = 52,73,94，
                // 深色主题下就成了"白底框 + 深蓝灰字压在 38,38,40 上"（实测"总数:"几乎看不见）。
                // 所以深色可读性修复必须落在这里，不要指望 ApplyOne。
                ApplyTitleBarStripTheme();

                _appTitleBar.Invalidate();
            }
            catch (Exception ex)
            {
                LogHelper.Warn("标题栏配色刷新失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>
        /// 业务条（<c>pnlTitleBar</c>）按主题上色（V3.0.6 深色可读性修复）。
        ///
        /// <para><b>为什么单独一个方法</b>：业务条里混了四类控件，取色通道各不相同——</para>
        /// <list type="number">
        /// <item>普通 Label（"产品型号:"/"序列号:"/两条分隔线）：<see cref="AppTheme.ApplyOne"/> 会刷，
        ///   但这里再刷一次，保证"首次构造"与"切主题"两条路径色值一致（不依赖遍历顺序）；</item>
        /// <item>库自绘色块标签 <c>KxPillLabel</c>（总数）：ApplyOne 整体跳过库命名空间，
        ///   设计器写死 52,73,94，深色下几乎不可见 → 必须宿主显式设 ForeColor
        ///   （它自绘底取 BackColor=父容器色，所以只换字色即可融合）；</item>
        /// <item>库自绘只读框 <c>KxPillDisplay</c>（序列号框）：**完全不读库色板**、构造默认白底深字，
        ///   必须宿主把底/字/描边一起设成库色板值——与紧挨着的型号下拉同色，避免色差；</item>
        /// <item>库自绘下拉 <c>KxPillComboBox</c>（型号）：底/字由库跟随 <c>KxThemeTokens</c> 自动换肤，
        ///   宿主只把 Accent 对齐品牌蓝（库默认靛青与全站蓝不是一个色）。</item>
        /// </list>
        ///
        /// <para><b>改这里之前先想</b>：业务条新增控件若是库内自绘件，多半也要在这里补一行——
        /// <see cref="AppTheme.ApplyOne"/> 管不到库命名空间，设计器里设的浅色值会原样留到深色主题。</para>
        /// </summary>
        private void ApplyTitleBarStripTheme()
        {
            Color text = AppTheme.TextPrimary;

            // ① 普通 Label：型号前缀 / 序列号前缀 / 两条分隔线。
            if (lblProductPrefix != null) lblProductPrefix.ForeColor = text;
            if (lblSerialTitle != null) lblSerialTitle.ForeColor = text;
            if (lblSep1 != null) lblSep1.ForeColor = text;
            if (lblSep2 != null) lblSep2.ForeColor = text;

            // ② KxPillLabel（自绘胶囊，底色取父容器色）：只换字色。
            //    OK/NG 两个实心色块**不碰**——绿/红底白字是语义色，由 StyleCountBadge 设定。
            if (lblTotal != null) lblTotal.ForeColor = text;

            // ③ KxPillDisplay 只读框：白色底是设计器遗留的浅色值，深色主题必须"深底亮字"。
            //    【V3.0.10 未受理码】空闲期扫码枪推来的码不是本件 SN，用橙棕警示配色区分（深/浅各一套，
            //    可读性均满足正文对比度）；复位后回到库默认输入框配色（KxInputBackground/Fore/Border）。
            if (lblSerial != null)
            {
                if (_serialUnaccepted)
                {
                    lblSerial.BackColor = AppTheme.IsDark ? Color.FromArgb(68, 54, 32) : Color.FromArgb(255, 244, 229);
                    lblSerial.ForeColor = AppTheme.IsDark ? Color.FromArgb(255, 204, 128) : Color.FromArgb(154, 85, 8);
                    lblSerial.BorderColor = Color.FromArgb(240, 173, 78);   // PLC 黄（橙）描边，与警示语气一致
                }
                else
                {
                    lblSerial.BackColor = AppTheme.KxInputBackground;
                    lblSerial.ForeColor = AppTheme.KxInputFore;
                    lblSerial.BorderColor = AppTheme.KxInputBorder;
                }
                lblSerial.Invalidate();   // 自绘控件换色后立即重绘（含切主题/复位纯码时）
            }

            // ④ KxPillComboBox：底/字/描边跟随库色板（库自己换肤），这里只统一强调色。
            if (cmbModel != null)
            {
                cmbModel.Accent = AppTheme.PrimaryBlue;
                cmbModel.Invalidate();
            }
        }

        /// <summary>
        /// KxTitleBar 的"最大化/还原"请求入口（V2.18.64）。
        /// <para>返回 true = 已由主窗体接管（不再走控件的 WindowState 默认逻辑）。
        /// 为什么必须接管：窗体是 FormBorderStyle=None，系统最大化会盖住任务栏、
        /// 把自绘标题栏顶出屏幕；所以"全屏"= <c>Bounds = 当前屏工作区</c>。</para>
        /// </summary>
        private bool ToggleMaximizeForTitleBar(Form form)
        {
            if (form != this) return false;
            ToggleMaximize();
            return true;
        }

        /// <summary>全屏 ↔ 窗口化切换（标题栏最大化钮、标题栏双击共用）。</summary>
        private void ToggleMaximize()
        {
            if (IsDisposed) return;
            if (_isMaximized) RestoreWindowed();
            else MaximizeToWorkArea();
        }

        /// <summary>
        /// 进入"全屏"：记住当前窗口化位置，再把 Bounds 铺满当前屏工作区
        /// （保留任务栏；多屏时铺鼠标所在屏 = UiLayout.WorkingArea 口径）。
        /// </summary>
        private void MaximizeToWorkArea()
        {
            try
            {
                if (!_isMaximized && WindowState == FormWindowState.Normal)
                    _windowedBounds = Bounds;            // 记住还原位置

                Rectangle wa = UiLayout.WorkingArea(this);
                Bounds = wa;
                _isMaximized = true;
                _appTitleBar?.Invalidate();              // 最大化钮换成"还原"双矩形
                _rebuildWindowCorners?.Invoke();         // V3.0.0：最大化贴边直角（去掉圆角）

                LogHelper.Info($"主窗体已最大化（工作区 {wa.Width}×{wa.Height}，" +
                               $"还原尺寸 {_windowedBounds.Width}×{_windowedBounds.Height}）");
            }
            catch (Exception ex)
            {
                LogHelper.Warn("主窗体最大化失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>
        /// 回到窗口化：Bounds 恢复到 <see cref="_windowedBounds"/>（启动/上次最大化前的居中尺寸）。
        /// <para>该尺寸由 <see cref="UiLayout.WindowedBounds"/> 算出——只缩不放、居中、
        /// 明显小于工作区，保证用户点【还原】有可见变化。</para>
        /// </summary>
        private void RestoreWindowed()
        {
            try
            {
                Rectangle target = _windowedBounds;
                if (target.Width <= 0 || target.Height <= 0)
                {
                    // 兜底：从未记录过还原尺寸（极端时序）时按当前工作区现场算。
                    target = UiLayout.WindowedBounds(UiLayout.WorkingArea(this), ClientSize, Size.Empty);
                    _windowedBounds = target;
                }
                Bounds = target;
                _isMaximized = false;
                _appTitleBar?.Invalidate();
                _rebuildWindowCorners?.Invoke();         // V3.0.0：窗口化恢复四角圆角
                LogHelper.Info($"主窗体已还原为窗口化 {target.Width}×{target.Height}");
            }
            catch (Exception ex)
            {
                LogHelper.Warn("主窗体还原失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>
        /// 按"当前 Bounds 是否等于工作区"校正 <see cref="_isMaximized"/>（V2.18.64 兜底）。
        /// <para>Aero Snap、拖动窗口、系统快捷键都可能改变 Bounds 而不经过
        /// <see cref="ToggleMaximize"/>；每次 Resize 后校一次，保证最大化钮画的图标
        /// 与窗口真实状态永远一致。</para>
        /// </summary>
        private void SyncMaximizedState()
        {
            if (IsDisposed || !IsHandleCreated || WindowState != FormWindowState.Normal) return;
            try
            {
                bool maximized = Bounds == UiLayout.WorkingArea(this);
                if (maximized == _isMaximized) return;
                _isMaximized = maximized;
                _appTitleBar?.Invalidate();
                _rebuildWindowCorners?.Invoke();         // V3.0.0：Aero Snap/拖动后圆角跟随态
            }
            catch { /* 屏幕信息读取失败：保持原状态 */ }
        }

        /// <summary>
        /// 标题栏"运行时"初始化（仅构造调用一次）：
        ///   ① 字段/可见性/OK-NG 色块/相机灯 → InitTitleBarFields（可重入，热更时再调）；
        ///   ② 产品型号下拉填充（只一次）；
        ///   ③ 设置按钮事件挂线（只一次）。
        /// 设计器负责"控件长什么样"，此处负责"数据与动态部分"。
        /// </summary>
        private void InitTitleBarRuntime()
        {
            // ① 标题栏字段 + 动态相机灯（构造与"设置保存热更"都会调用，可重入）
            InitTitleBarFields();

            // ② 产品型号下拉（V2.8）：填充预置三型号候选并选中当前型号（期间屏蔽事件）。
            //    热更（ApplyRuntimeConfig）也会调用，重新按新配置候选刷新。
            InitModelCombo();

            // ③ 登录按钮（V2.18.16）：原【系统设置】常驻按钮改为【登录】——系统配置已收进
            //    【设置】下拉。未登录点它弹登录框；已登录点它弹小菜单（切换账号/退出登录/
            //    用户管理[仅开发者]）。会话逻辑见 ShowLoginMenu / PromptLogin / OpenSettings。
            btnLogin.Click += (s, e) => ShowLoginMenu();

            // ③' 设置按钮（V2.17.0 引入为「选项」，V2.18.16 更名「设置」）：
            // 点它弹下拉（系统配置/软件调试[仅开发者]/语言/主题/数据报表/软件授权，见 ShowAboutMenu）。
            // 此前 V2.15.1/V2.16.2 是标题栏两个独立切换按钮，现收进下拉，标题栏更干净。
            btnAbout.Click += (s, e) => ShowAboutMenu();

            // ③''' 结算本件（V2.18.12）：从【选项】下拉移到标题栏常驻——现场测试经常只拍几个点位
            // 就要把结果传给 MES，高频操作藏在菜单里太绕。点击立即按已检测点位结算，
            // 不再弹任何确认/结果对话框（结果只进左下状态栏 + 日志，见 SettleCurrentPiece）。
            btnSettlePiece.Click += (s, e) => SettleCurrentPiece();

            // ③'' 软件授权（V2.17.0 引入；V2.18.4 换 ECDsa LicenseGate 体系）：
            // 初始化产品身份（IRIS 0x4952）+ 后台预热设备指纹（WMI 几百毫秒，不能卡 UI）+
            // 启动一小时定时器。启动阶段不弹窗（开机不打扰操作员），但**通讯闸是 fail-closed**：
            // 判定出来之前设备通讯一律暂缓（宁可晚连几秒，也不给未判定开口子），
            // 判定为无效则**停止与现场设备通讯**（V3.0.25 起，产线无法生产）。
            // 弹窗提醒发生在每小时巡检和用户点【设置】→【软件授权】时。
            LicenseRuntime.Initialize();
            LicenseRuntime.WarmupAsync();
            _licenseTimer = new System.Windows.Forms.Timer(this.components);
            _licenseTimer.Interval = 3600000;
            _licenseTimer.Tick += LicenseTimer_Tick;
            _licenseTimer.Start();

            // ④ 序列号框交互（V2.14.6 恢复弹窗，替代 V1.12.19 框内直录）：lblSerial 只读展示框
            //    （扫码枪收码自动填充，OnSerialScanned 直接覆盖文本），手动补录/改 SN 用点右侧
            //    【人工补录】按钮（btnManualSerial，V2.14.7 起取消双击框弹窗）弹 SerialInputForm
            //    录入对话框，点【确定】（非空才提交）/【取消】关闭。
            //    交互全部在 SetupSerialEditor 里接线一次（构造时仅调用一次，热更不重复订阅）。
            SetupSerialEditor();

            // ⑤ 标题栏圆角/胶囊化（V2.18.13）：四个蓝色按钮 + OK/NG 徽标做胶囊，
            //    型号下拉与序列号框做圆角矩形。**必须在 RelayoutTitleBar 排布完之后**
            //    再套 Region——Region 是按控件尺寸建的，尺寸没定时裁出来是错的。
            //    这里只登记"要做圆角的控件"，实际裁剪在 ApplyTitleBarRound 里做
            //    （OnShown / RelayoutTitleBar 末尾都会调，见 ApplyTitleBarRound 方法注释）。
        }

        /// <summary>
        /// 标题栏圆角/胶囊应用（V2.18.13）。
        /// <para><b>调用时机</b>：必须在 <see cref="RelayoutTitleBar"/> 排布完控件位置之后——
        /// Region 是按控件当前尺寸建的，尺寸没定就裁会得到错误的形状（PoC 实测）。
        /// 构造末尾（OnShown）与窗口 Resize（标题栏重排）各调一次即可。</para>
        /// <para><b>整窗圆角与控件级圆角是两件事</b>：V3.0.0 起"窗口化"状态主窗体四角
        /// 也裁圆弧（<see cref="UiRound.ApplyWindowCorners"/>，最大化时自动取消），
        /// 那是 Form.Region；本方法只管**控件级**（按钮/徽标/输入框）的胶囊化，
        /// 两者互不覆盖——不要在这里再给窗体套 Region。</para>
        /// </summary>
        private void ApplyTitleBarRound()
        {
            try
            {
                UiRound.ApplyTitleBar(
                    pnlTitleBar,
                    new Control[] { btnManualSerial, btnSettlePiece },
                    new Control[] { lblOk, lblNg },
                    cmbModel,
                    lblSerial);
            }
            catch (Exception ex)
            {
                LogHelper.Warn("标题栏圆角应用失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>
        /// 序列号框交互接线（V2.14.6 恢复"弹窗录入"，替代 V1.12.19 的"框内直录"）。
        /// lblSerial（V2.14.7 由 TextBox 换回历史 Label 只读框）平时是**只读展示框**
        /// （白底+单线边框，外观不变）：
        ///   - 扫码枪收码路径不冲突：OnSerialScanned（MainForm）直接覆盖 lblSerial.Text，Label
        ///     不会获得焦点、不可编辑，操作员也不用担心打字内容被扫码枪顶掉；
        ///   - 手动补录：点右侧**【人工补录】按钮**（btnManualSerial，V2.14.6）→
        ///     弹 SerialInputForm（预填当前 SN）→【确定】非空时调 SetManualSerial
        ///     （与扫码枪收码等效：推进"等 SN"阶段）并刷新标题栏；
        ///     【取消】/直接关闭不生效，保留原 SN。
        ///   - V2.14.7：取消 lblSerial **双击弹窗**功能（现场误双击也会弹窗、容易误改 SN），
        ///     只保留按钮入口；同时移除 lblSerial 的 ToolTip 提示，避免鼠标悬停弹字干扰操作。
        /// 为什么恢复弹窗而不是框内直录：直录版 txtSerial（TextBox）本身可编辑，与扫码枪自动收码
        /// "抢"同一个输入框，扫码枪一推码就把人工输入顶掉；弹窗用独立模态对话框接收输入，
        /// 两条通道彻底隔离，且"明确点确定才生效"消除现场对"输入完没有确认按钮"的疑问
        /// （历史 V1.12.17 即为弹窗交互）。
        /// </summary>
        private void SetupSerialEditor()
        {
            // Label 天然只读、不可聚焦，无需再设 ReadOnly（TextBox 时代才需要）。
            btnManualSerial.Click += (s, e) => PromptManualSerial();        // 人工补录按钮：手动录 SN 唯一入口
            _serialTip = _serialTip ?? new ToolTip();
            _serialTip.SetToolTip(btnManualSerial, I18n.T("手动输入/修改当前序列号", "Enter / modify current serial number"));
        }

        /// <summary>点【人工补录】按钮 → 弹手动录入对话框；确定且非空则写协调器并刷新标题栏（V2.14.6 恢复）。</summary>
        private void PromptManualSerial()
        {
            if (IsDisposed || _coordinator == null) return;
            // V3.0.11：人工补录走与扫码枪同一口径的校验——可见 ASCII 1~64 字符 + 不命中任何扫码枪忽略名单
            // （防操作员手误把 ERROR::0%:0 之类错误文本当 SN 提交；旧实现只拦空串）。
            Func<string, string> validate = code =>
            {
                if (!ScanConfig.IsPlausibleSerialText(code))
                    return I18n.T("序列号格式无效：仅允许 1~64 位可见 ASCII 字符（不含空白/中文/控制字符）。",
                                  "Invalid serial: 1-64 visible ASCII characters only (no spaces / non-ASCII).");
                foreach (var sc in _config.Scanners ?? new List<ScanConfig>())
                {
                    if (sc != null && sc.IsIgnoredScanText(code))
                        return I18n.T("该文本命中扫码枪错误文本忽略名单，不能作为序列号。",
                                      "This text matches the scanner ignore list and cannot be used as a serial.");
                }
                return null;
            };
            using (var dlg = new SerialInputForm(_coordinator.LatestSerialNumber, _scanners, validate,
                       () => _coordinator != null && _coordinator.IsWaitingForSerial))
            {
                if (KxFrostDialog.ShowDialog(dlg, this) != DialogResult.OK) return;   // 取消/关闭：不生效，保留原 SN
                string code = dlg.SerialNumber.Trim();
                if (string.IsNullOrEmpty(code)) return;                // 弹窗本身已拦截空输入，双保险
                if (!_coordinator.SetManualSerial(code))
                {
                    // V3.0.11：协调器拒绝（检测中/等待复位阶段不允许改 SN，或文本非法）——明确告知操作员，
                    // 不再像旧实现那样静默丢失输入。
                    MessageBox.Show(this, I18n.T(
                        "当前正在检测或等待复位阶段（或序列号无效），暂不能修改序列号。",
                        "Cannot modify serial while inspection/reset is in progress (or serial is invalid)."),
                        I18n.T("手动输入序列号", "Manual Serial Input"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _serialUnaccepted = false;      // V3.0.10：人工补录是操作员明确动作，恢复纯码 + 默认配色
                _lastUnacceptedCode = "";
                if (lblSerial != null) lblSerial.Text = code;
                ApplyTitleBarStripTheme();
                LogHelper.Info($"手动输入序列号：{code}");
            }
        }

        /// <summary>
        /// 标题栏"字段与动态部分"按配置初始化（构造与"设置保存热更"都会调用，可重入）：
        ///   ① 产品型号前缀文案（ProductModelPrefix）与各信息字段的可见性（ShowXxx 开关）；
        ///   ② 标题栏 OK/NG 计数色块高亮（StyleCountBadge，配色跟随配置）；
        ///   ③ 每台相机一个连接指示灯（_lblCamStatuses，按相机下标对齐）——相机台数运行时才知道，
        ///      所以这类"动态控件"不进设计器，在这里循环生成，Dock.Right 排在 PLC 灯右侧；
        /// 说明：紧凑重排（RelayoutTitleBar）在 OnShown / 热更末尾执行，不在此处。
        /// </summary>
        private void InitTitleBarFields()
        {
            ApplyConfigVisibility();

            // 产品型号前缀文案（V1.1.2 现场业务对应）：前缀文案走配置，开关控制整段显示
            lblProductPrefix.Text = _config.Display.ProductModelPrefix + ":";
            // 序列号：标题"序列号:"在显示框外（lblSerialTitle），框内只放值（lblSerial，Label 只读框、
            // 弹窗录入，V2.14.6；V2.14.7 由 TextBox 换回 Label）；有值显示值，没有则框内留空
            // （不写"待扫码"），标题+框整体由开关控制显隐
            lblSerialTitle.Text = I18n.T("序列号:", "Serial:");
            _serialUnaccepted = false;   // V3.0.10：标题栏字段重建（构造/热更）回初始态——纯码 + 默认配色
            _lastUnacceptedCode = "";
            lblSerial.Text = _coordinator.LatestSerialNumber;

            // ② 标题栏 OK/NG 计数高亮（V1.5.0 现场反馈"彩色数字不够醒目"）：
            // 默认把 OK/NG 做成"实心彩色色块 + 白字"（绿底=OK、红底=NG，配色走 DisplayConfig），
            // 关闭 TitleOkNgHighlight 配置时回退为普通彩色文字。
            if (_config.Display.TitleOkNgHighlight)
            {
                StyleCountBadge(lblOk, _config.Display.OkColor);
                StyleCountBadge(lblNg, _config.Display.NgColor);
            }

            // ③ 动态相机连接指示灯：先 Add 的 Dock.Right 靠左，后 Add 的靠右。
            BuildCameraStatusLights();
        }

        /// <summary>
        /// 按配置开关设置标题栏各字段/按钮的可见性（V1.9.9 从 InitTitleBarFields 抽出复用）。
        /// 为什么抽出来：InitTitleBarFields（热更）与 RelayoutTitleBar（重排）都依赖同一份
        /// "哪些字段该显示"的判定，共用此方法避免两处漂移。
        /// </summary>
        private void ApplyConfigVisibility()
        {
            lblProductPrefix.Visible = _config.Display.ShowProductModel;
            cmbModel.Visible = _config.Display.ShowProductModel; // 型号下拉与"产品型号"标签同开关（V2.8）
            lblSerialTitle.Visible = _config.Display.ShowSerialNumber;
            lblSerial.Visible = _config.Display.ShowSerialNumber;
            btnManualSerial.Visible = _config.Display.ShowSerialNumber;   // 人工补录按钮随序列号区整体显隐（V2.14.6）
            lblTotal.Visible = _config.Display.ShowTotalCount;
            lblOk.Visible = _config.Display.ShowOkCount;
            lblNg.Visible = _config.Display.ShowNgCount;
            // 【V2.18.16】原"系统设置按钮显隐"（ShowSettingsButton）改为控制
            // 【设置】下拉里的"系统配置"菜单项是否出现——常驻按钮已取消，
            // 配置语义不变（现场想藏配置入口，仍可用这个开关）。
            // 实际显隐在 ShowAboutMenu 构建下拉项时判定，这里不再有常驻控件可设。
        }

        /// <summary>
        /// 重建标题栏相机连接状态区（构造与热更都会调用）。按相机台数分两种模式（V1.10.0）：
        ///
        /// 【≤2 台】每台相机一个独立指示灯"● 相机名"，直接显示在标题栏，与 PLC/扫码枪灯一起
        /// 从右往左排成一排（绿=已连接、红=断连）。先移除旧的（热更后相机台数可能变化，
        /// 必须整套重建），再按当前台数正序 Add：Dock.Right 布局是"先 Add 的靠左、后 Add 的靠右"，
        /// 正序循环得到 相机1..相机N 依次排在 PLC 灯右侧。
        /// 【V2.15.15 自适应 + 限长】灯宽不再固定 96px，按"● + 名字"整段文本实测宽度自适应
        /// （名字短灯窄、名字长灯宽）；相机名（只有它能自定义，PLC/扫码枪名固定）限长 10 字符、
        /// 超出截断加 "..."（TruncateIndicatorText），悬停 ToolTip 补全完整名字+IP+连/断状态。
        ///
        /// 【≥3 台】聚拢成单个控件（现场相机多时 96px/台 的灯阵会占满标题栏）：
        ///   - _cmbCamOverview（下拉列表，V2.18.17 起为库内自绘圆角 KxPillComboBox）：
        ///     每项文本 = "●/○ 相机名 IP"（●=已连接、○=断连，形状区分不依赖颜色），
        ///     默认收起只显示一个入口（SelectedIndex=0），点开看每台相机状态。
        ///   - 排序约定（V2.15.16）：有掉线相机时掉线的排在【最前】（连接中的按默认顺序跟后），
        ///     全部连接时按默认顺序排列——这样收起时下拉框显示的即是第一台（有掉线即显示掉线那台）。
        ///   - V2.15.16 起删掉原"● 相机"总状态标签（_lblCamAggregate），只留下拉框一个控件。
        /// 下拉框装进 _pnlCamOverview（Dock.Right）统一垂直居中（ComboBox 直接 Dock.Right
        /// 会被拉满 48px 高、文字偏上，与左侧"● PLC"标签不对齐）；字体与 PLC 标签一致
        /// （微软雅黑 10F Bold）。RelayoutTitleBar 统计右侧 Dock 区时把容器按整体宽度计入。
        /// lblCamPlaceholder 是设计器视觉提示，隐藏后 Dock 空间让给运行时生成的控件。
        /// </summary>
        private void BuildCameraStatusLights()
        {
            if (_lblCamStatuses != null)
                foreach (var lbl in _lblCamStatuses)
                    if (lbl != null) pnlTitleBar.Controls.Remove(lbl);

            if (_cmbCamOverview != null)
            {
                pnlTitleBar.Controls.Remove(_cmbCamOverview);
                _cmbCamOverview.Dispose();
                _cmbCamOverview = null;
            }
            if (_pnlCamOverview != null)
            {
                // 容器里的子控件先移除再释放，避免残留
                _pnlCamOverview.Controls.Clear();
                pnlTitleBar.Controls.Remove(_pnlCamOverview);
                _pnlCamOverview.Dispose();
                _pnlCamOverview = null;
            }
            _camOverviewOrder = null;

            lblCamPlaceholder.Visible = false;

            if (_cameras.Count <= 2)
            {
                // 小台数模式：每台一个独立指示灯（与历史行为一致）。
                // V2.15.15：宽度自适应 + 相机名限长——只有相机名能自定义（PLC/扫码枪名固定），
                // 现场自定义名（尤其英文）可能很长，固定 96px 的灯阵会占满标题栏。现在按
                // "● + 截断后名字"整段文本实测宽度自适应（TextRenderer.MeasureText），
                // 相机名超过 10 字符截断加 "..."（TruncateIndicatorText，名字本身 ≤10）；
                // 悬停 ToolTip 补全完整名字 + IP + 连/断状态，弥补截断丢失的信息。
                _lblCamStatuses = new Label[_cameras.Count];
                var camFont = new Font("Microsoft YaHei", 10F, FontStyle.Bold);
                for (int i = 0; i < _cameras.Count; i++)
                {
                    string name = TruncateIndicatorText(CamDisplayName(i), 10); // 相机名限长 10（只限名字，圆点前缀不算）
                    string text = $"● {name}";
                    var lbl = new Label
                    {
                        Dock = DockStyle.Right,
                        Width = TextRenderer.MeasureText(text, camFont).Width + 8, // 按文本实测宽 + 左右各 4px 留白
                        TextAlign = ContentAlignment.MiddleRight,
                        Text = text,
                        Font = camFont
                    };
                    pnlTitleBar.Controls.Add(lbl);
                    _lblCamStatuses[i] = lbl;
                    // 创建后立即按当前真实连接状态上色（绿=已连、红=未连），没有灰色占位：
                    // _cameras 已由 BuildServices 建好，可直接读 IsConnected 出第一手颜色，
                    // 后续 ConnectionChanged 事件继续刷新，行为不变。
                    UpdateDeviceStatus(lbl, _cameras[i].IsConnected);
                    // 悬停补全：文本截断后名字可能不全，ToolTip 显示完整名+IP+连/断
                    if (_camTip == null) _camTip = new ToolTip();
                    _camTip.SetToolTip(lbl, CamLightTipText(i));
                }
            }
            else
            {
                // 大台数模式：只保留相机下拉列表（V2.15.16 起不再有"● 相机"总状态标签）。
                // 下拉项顺序不在此处固定，由 RefreshCameraAggregateStatus 按当前连接状态排序
                // （掉线相机排最前、连接相机按默认顺序在后），这里只建空下拉框+容器。
                // V2.18.17：原生 ComboBox 的白色方框 + 系统箭头在深蓝标题栏上非常突兀
                //（系统绘制的边框/箭头无法裁圆，实拍确认）→ 改用库内自绘圆角 KxPillComboBox。
                // 状态圆点改由项文本前缀 "●"/"○" 表达（库不支持逐项自绘圆点）。
                var camFont = new Font("微软雅黑", 10F, FontStyle.Bold);
                _cmbCamOverview = new KxPillComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList, // 只能选不能输，防止误改
                    Font = camFont,
                    // 高 28，与标题栏其它胶囊（型号下拉/按钮）统一；库控件是 Panel 外壳，
                    // 没有原生 ComboBox 的"系统钳制高度"行为，**必须显式给高度**，
                    // 否则会取 Panel 默认 100px → 垂直居中后溢出标题栏（上沿被裁、下沿压到内容区）。
                    Height = 28,
                    DropDownCornerRadius = 10                  // 列表圆角与标题栏胶囊观感协调
                };

                // 容器：Dock.Right，宽度=下拉框宽度，其余由 pnlTitleBar 高度决定
                _pnlCamOverview = new Panel
                {
                    Dock = DockStyle.Right,
                    BackColor = pnlTitleBar.BackColor // 与标题栏同色，视觉上"隐形"
                };

                // 垂直居中：标题栏高 48，控件 y = (48 - 控件高)/2
                int barH = pnlTitleBar.ClientSize.Height;
                int cmbY = (barH - _cmbCamOverview.Height) / 2;
                _cmbCamOverview.Location = new Point(4, cmbY);
                _cmbCamOverview.Width = 160; // 临时宽，RefreshCameraAggregateStatus 填充后按最长项重算
                _pnlCamOverview.Width = _cmbCamOverview.Width + 8;
                _pnlCamOverview.Controls.Add(_cmbCamOverview);

                _camTip = _camTip ?? new ToolTip();

                pnlTitleBar.Controls.Add(_pnlCamOverview);

                RefreshCameraAggregateStatus(); // 初始填充（按连接状态排序）+ 悬停明细 + 宽度自适应
            }
        }

        /// <summary>
        /// 指示灯文本限长截断（V2.15.15）：文本总长超过 maxLen 时，保留前 maxLen-3 个字符 + "..."，
        /// 保证最终长度 ≤ maxLen。用于相机名限长（只有相机名能自定义，PLC/扫码枪名固定不截断），
        /// 默认 10 字符、不超过 10；空/空串原样返回（防御配置被手改成 null 名字时崩溃）。
        /// </summary>
        private static string TruncateIndicatorText(string text, int maxLen = 10)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            if (text.Length <= maxLen) return text;
            if (maxLen <= 3) return text.Substring(0, maxLen);
            return text.Substring(0, maxLen - 3) + "...";
        }

        /// <summary>
        /// 第 i 台相机的显示名（V1.12.23）：有配置名称（上相机/下相机/…）用名称，
        /// 无名称回退"相机N"（V2.13.4 起优先 CameraConfig.CameraId 真编号，其次行序 i+1）。
        /// 所有主界面展示相机的文案（相机灯/悬停/下拉）都应走这里，保证"编号"唯一对应。
        /// </summary>
        private string CamDisplayName(int i)
        {
            if (i < 0 || i >= _cameras.Count) return I18n.T("相机", "Cam");
            string name = _cameras[i].DisplayName;
            if (!string.IsNullOrWhiteSpace(name)) return name;
            // 无名称时优先用相机真编号（CameraId>0），没有才退回行序 i+1（与设置页第一列一致）
            int camId = 0;
            var cfgList = _config.Cameras;
            if (cfgList != null && i < cfgList.Count && cfgList[i] != null)
                camId = cfgList[i].CameraId;
            string camWord = I18n.T("相机", "Cam");
            return camId > 0 ? camWord + camId : camWord + (i + 1);
        }

        /// <summary>
        /// 第 i 台相机灯/下拉项的悬停明细文案（V2.15.15 抽出共用）：完整名 + IP + 连/断状态。
        /// 文本截断限长只作用于"灯/下拉项显示的文本"，悬停明细保留完整名（辅助信息不截断）；
        /// 含 I18n 状态文案，切语言后由 ApplyLanguage 重新调用刷新。构建/热更/语言刷新三处共用。
        /// </summary>
        private string CamLightTipText(int i)
        {
            if (i < 0 || i >= _cameras.Count) return "";
            return $"{CamDisplayName(i)} {_cameras[i].IpAddressOnly}：" +
                   (_cameras[i].IsConnected ? I18n.T("已连接", "Connected") : I18n.T("断连", "Disconnected"));
        }

        /// <summary>
        /// 生成下拉列表第 i 台相机的显示文案："上相机  19.87.6.213"（V1.12.22 起带名称）。
        /// 名称来自 CameraConfig.Name（配置缺省为空则退回 "相机N  IP"）。
        /// 【V2.15.15 名字限长】与 ≤2 台独立灯一致：相机名超 10 字符截断加 "..."（IP 保留，
        /// 悬停/明细里仍显示完整名）——长英文名不把下拉框撑得太宽。
        /// 【V2.18.17】连接状态圆点不在本方法里，由 RefreshCameraAggregateStatus 在项文本前
        /// 拼 "● "（已连接）/ "○ "（断连）——KxPillComboBox 是 Panel 外壳，不支持逐项自绘圆点。
        /// </summary>
        private string CamOverviewLabel(int i)
        {
            if (i < 0 || i >= _cameras.Count) return "";
            return $"{TruncateIndicatorText(CamDisplayName(i), 10)}  {_cameras[i].IpAddressOnly}";
        }

        /// <summary>
        /// 刷新相机下拉列表（≥3台模式，后台线程事件触发，BeginInvoke 切回 UI 线程）：
        /// ① 按当前连接状态重排下拉项顺序——掉线相机排最前（掉线内部按默认顺序）、
        ///    连接相机按默认顺序跟后，收起时 SelectedIndex=0 即显示第一台（有掉线则显示掉线那台）；
        /// ② 重建下拉项文本 + 按最长项重算下拉框/容器宽度；
        /// ③ 更新悬停明细（每台相机名 + 连/断），并让下拉框重绘状态圆点。
        /// ≤2台模式时 _cmbCamOverview 为 null，内部直接返回（不影响独立灯模式）。
        /// </summary>
        private void RefreshCameraAggregateStatus()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(RefreshCameraAggregateStatus));
                return;
            }
            if (_cmbCamOverview == null || _pnlCamOverview == null) return;

            // ① 重排：掉线相机优先（OrderBy IsConnected=false 排前、true 排后），
            //    同状态按默认顺序（ThenBy 相机下标）——稳定排序，天然满足需求。
            _camOverviewOrder = Enumerable.Range(0, _cameras.Count)
                .OrderBy(i => _cameras[i].IsConnected)
                .ThenBy(i => i)
                .ToArray();

            // ② 重建下拉项（文本=状态圆点 + 名字 + IP）
            //    V2.18.17：KxPillComboBox 不支持逐项自绘圆点，状态改由字符前缀表达：
            //    "●"=已连接 / "○"=断连（形状区分，不依赖颜色；颜色语义仍由左侧独立灯/悬停明细承担）。
            //    掉线项排最前（见 ①），收起时 SelectedIndex=0 恰好显示掉线那台。
            _cmbCamOverview.Items.Clear();
            for (int i = 0; i < _cameras.Count; i++)
            {
                int camIdx = _camOverviewOrder[i];
                string dot = _cameras[camIdx].IsConnected ? "●" : "○";
                _cmbCamOverview.Items.Add(dot + " " + CamOverviewLabel(camIdx));
            }
            if (_cmbCamOverview.Items.Count > 0) _cmbCamOverview.SelectedIndex = 0;

            // ③ 宽度自适应：按下拉框所有项中最长文本定宽（语言/名字变化后同样重算）。
            //    旧实现只取"最后一项"宽度，排序后最后一项未必最长，统一遍历取最大。
            int maxW = 160;
            foreach (var it in _cmbCamOverview.Items)
                maxW = Math.Max(maxW, TextRenderer.MeasureText((string)it, _cmbCamOverview.Font).Width + 40);
            _cmbCamOverview.Width = maxW;
            _pnlCamOverview.Width = maxW + 8;

            // ④ 悬停明细：列出每台"名字+状态"，方便现场快速定位是哪台断了（只显示 IP，不带端口）
            var lines = _cameras.Select((c, i) => $"{CamDisplayName(i)} {c.IpAddressOnly}：" + (c.IsConnected ? I18n.T("已连接", "Connected") : I18n.T("断连", "Disconnected")));
            if (_camTip != null) _camTip.SetToolTip(_cmbCamOverview, string.Join("\n", lines));
        }

        /// <summary>
        /// 窗体首次显示完成（自动缩放已应用）：先把窗口摆成"窗口化尺寸"（还原目标），
        /// 再进入全屏，最后重排标题栏与窗口矩阵。
        /// <para><b>V2.18.64 改为无边框 + Bounds=工作区（撤销 V2.18.44 的 WindowState 方案）</b>：
        /// 用户要求删掉原生标题栏、改自绘标题栏，窗体变成 <c>FormBorderStyle=None</c>。
        /// 无边框窗体一旦走 <c>WindowState.Maximized</c> 会盖住任务栏、把自绘标题栏顶出屏幕
        /// （AGENTS 屏幕适配红线），所以"全屏"改为 <c>Bounds = 工作区</c>，
        /// 最大化/还原状态由 <see cref="_isMaximized"/> 记录（见 MaximizeToWorkArea/RestoreWindowed）。
        /// 效果与旧版一致：启动即铺满当前屏（保留任务栏），点标题栏【还原】回到居中窗口化尺寸。</para>
        /// </summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            // ① 算并摆好"还原尺寸"（居中、明显小于工作区，保证点【还原】有可见变化）。
            //    工作区取当前窗口所在屏：首次启动用户在哪块屏操作，就全屏在哪块屏。
            Rectangle wa = UiLayout.WorkingArea(this);
            _windowedBounds = UiLayout.WindowedBounds(wa, ClientSize, Size.Empty);
            Bounds = _windowedBounds;

            // ② 启动即全屏（= 现场习惯的"全屏"，但保留任务栏与自绘标题栏）。
            MaximizeToWorkArea();

            // ③ 句柄已建、DPI 已确定：按真实缩放重设两个图标按钮的边长。
            LayoutAppTitleBarHostItems();

            RelayoutTitleBar();

            // V2.14：铺满到真实屏幕后"窗口显示区高度"才正确，用真实高度重算一次矩阵的
            // 铺满/滚动形态（构造期 BuildWindowGrid 用的是设计器默认高度，可能偏小）。
            // 重建只动窗口控件（Dispose 旧的、按新行列新建），不影响已 Start 的协调器
            // （刷新窗口改走 _windowControls 字典，重建后字典照常可用）。
            BuildWindowGrid();

            // V2.18.4：窗口显示后静默同步一次授权状态（不弹窗，新机启动不打扰）。
            // 放 BeginInvoke 队列尾：后台指纹预热通常已完成，Refresh 几乎零耗时；
            // 若预热未完成会同步采集一次指纹（几百毫秒），此时窗口已显示、不阻塞启动。
            BeginInvoke(new Action(RefreshActivationPermissionState));
        }

        /// <summary>
        /// 拦截鼠标命中测试（WM_NCHITTEST），禁止窗口边缘拖拽缩放（V1.11.0，V2.18.44 复核）。
        /// <para><b>两道防线</b>：① <c>FormBorderStyle.FixedSingle</c> 本身不带
        /// <c>WS_THICKFRAME</c>，系统不会提供可拖拽的边框（V2.18.44 实测样式
        /// <c>0x17CB0000</c>，0x40000 位未置位）；② 本方法把系统返回的"调整大小热区"
        /// （左/右/上/下/四角，HTLEFT..HTBOTTOMRIGHT 即 10..17）一律改写为
        /// HTCLIENT（客户区），Windows 不会进入 resize 拖拽流程。第二道防线是
        /// <b>防御性保底</b>：万一将来有人把边框样式改回 Sizable，这条仍然拦得住
        /// （V2.18.44 实测：窗口化状态四条边/四角返回 18=<c>HTBORDER</c>——系统对
        /// "不可调尺寸边框"的标准判定，本身不进入 resize；最大化状态返回 1=<c>HTCLIENT</c>）。
        /// </para>
        /// <para>最小化/最大化/关闭按钮（HTMINBUTTON/HTMAXBUTTON/HTCLOSE）与标题栏拖动
        /// （HTCAPTION）不在 10..17 范围内，不受影响——这是系统标题栏【最大化/还原】能正常
        /// 工作的前提（V2.18.44 打开该按钮时专门核对过）。</para>
        /// <para>另拦 WM_MOUSEWHEEL（V2.14）：光标在窗口矩阵滚动宿主内时把滚轮转发给宿主滚动，
        /// 见下方"为什么"注释。</para>
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            // V2.18.64：把"系统最大化"请求改走本程序的全屏实现（Bounds=工作区）。
            // 【为什么】窗体是 FormBorderStyle=None：若让 DefWindowProc 处理 SC_MAXIMIZE，
            // 窗口会铺满整屏、盖住任务栏并把自绘标题栏顶出屏幕。用户触发该命令的典型途径：
            // ① Win+↑；② 拖到屏幕上沿触发 Aero Snap；③ 第三方工具/脚本发 SC_MAXIMIZE。
            // 统一改走 MaximizeToWorkArea 后，无论从哪条路进来，结果都是"铺满工作区"。
            const int WM_SYSCOMMAND = 0x0112;
            const int SC_MAXIMIZE = 0xF030;
            const int SC_MASK = 0xFFF0;
            if (m.Msg == WM_SYSCOMMAND && (m.WParam.ToInt64() & SC_MASK) == SC_MAXIMIZE)
            {
                if (!_isMaximized) MaximizeToWorkArea();
                return;   // 已自行处理，不再交给系统
            }

            // V2.14 滚动宿主滚轮转发：
            // 【为什么】WinForms 的 WM_MOUSEWHEEL 只发给"聚焦控件"，并沿 聚焦控件→父链 冒泡到某个
            // ScrollableControl。若用户还没点击过任何窗口（焦点停在窗体本身）、或焦点落在标题栏的
            // TextBox/ComboBox 上（它们自己消费滚轮、不冒泡），滚轮就不会到达 pnlWindowScroll——
            // 表现为"鼠标在窗口矩阵上滚轮没反应"。这里用消息自带的鼠标屏幕坐标（lParam）判断光标
            // 是否落在滚动宿主内，命中就把消息原样转发给宿主（其 WndProc 按坐标判定后自行滚动）。
            // 光标在标题栏/状态栏等宿主外时保持默认行为，不干扰其它区域。
            const int WM_MOUSEWHEEL = 0x020A;
            if (m.Msg == WM_MOUSEWHEEL &&
                pnlWindowScroll != null && !pnlWindowScroll.IsDisposed &&
                pnlWindowScroll.VerticalScroll.Visible)
            {
                long lp = m.LParam.ToInt64();
                int sx = (short)(lp & 0xFFFF);          // 低16位 X 屏幕坐标（可能为负，转 short）
                int sy = (short)((lp >> 16) & 0xFFFF);  // 高16位 Y 屏幕坐标
                if (pnlWindowScroll.RectangleToScreen(pnlWindowScroll.ClientRectangle)
                        .Contains(sx, sy))
                {
                    SendMessage(pnlWindowScroll.Handle, m.Msg, m.WParam, m.LParam);
                    return;                             // 已交给宿主滚动，主窗体不再处理
                }
            }

            const int WM_NCHITTEST = 0x0084;
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                int hit = m.Result.ToInt32();
                // 这些命中码 = 窗口边缘/四角的调整大小热区，一律当作客户区处理
                if (hit >= 10 && hit <= 17) // HTLEFT(10) HTRIGHT(11) HTTOP(12) HTTOPLEFT(13)
                {                           // HTTOPRIGHT(14) HTBOTTOM(15) HTBOTTOMLEFT(16) HTBOTTOMRIGHT(17)
                    m.Result = new IntPtr(1); // HTCLIENT：当作点击客户区，不进入缩放
                }
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>发送 WM_* 消息给指定窗口（V2.14 滚动转发用；user32 原生 API）。
        /// 【混淆兼容】显式指定 EntryPoint="SendMessage"，与 C# 方法名解耦——
        /// 代码混淆器会重命名方法名，若不显式写 EntryPoint，P/Invoke 默认按方法名
        /// 找 user32 导出函数就会"找不到入口点"直接抛 DllNotFoundException。</summary>
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// 标题栏响应式重排（V2.18.44 重写；同日按用户反馈改回"按钮跟随信息区"）。
        /// <para><b>为什么重写</b>：开放【最大化/还原】后，窗口化时标题栏不再是 1920+
        /// 全宽。旧逻辑"放不下就 break"会让后半段【结算本件/登录/设置】停在设计坐标，
        /// 与右侧状态灯重叠（现场实拍：登录/设置整个被相机灯盖住）。</para>
        /// <para><b>排布规则</b>：信息字段与三个操作按钮<b>按设计器顺序从左往右连排</b>
        /// ——按钮紧跟在 NG/分隔线之后，最大化时正好落在设计坐标（757/853/949）附近。
        /// 用户明确要求"这三个按钮不要靠右放置，按之前放置的位置来"，<b>不要</b>再改成
        /// 右对齐贴状态灯区。状态灯仍是 Dock.Right 从右往左排，两套布局各管各的。</para>
        /// <para><b>让位顺序</b>（空间不足时，先让的先列）：分隔线 → "产品型号:"文字 →
        /// "序列号:"文字 → 压缩序列号框到 120px → "总数:" → 人工补录按钮 →
        /// 序列号框（极端兜底）。型号下拉、OK/NG 色块与三个操作按钮永不隐藏。</para>
        /// <para><b>灯区左缘必须读实际 Left</b>：Dock.Right 控件的 Width 累加值没有考虑
        /// Padding/Dock 布局顺序，会比真实左缘小——旧版因此把按钮排进灯区（重叠根因）。
        /// 这里先 PerformLayout，再取所有可见 Dock.Right 控件的最小 Left。</para>
        /// <para>每次重排都从 <see cref="ApplyConfigVisibility"/> 的配置基线开始，
        /// 临时隐藏/压缩不会污染配置语义（下一次重排自动恢复）。</para>
        /// </summary>
        private void RelayoutTitleBar()
        {
            const int barHeight = 48;    // 标题栏固定高度（见 Designer 的 pnlTitleBar.Size）
            const int leftPadding = 12;  // 与设计器 Padding(12,0,12,0) 左内边距保持一致
            const int itemGap = 12;      // 相邻控件间距（沿用旧口径：占宽 = 控件宽 + 12）
            const int dockSafety = 6;    // 按钮组右缘与灯区之间留的安全余量（防 1~2px 误差叠上）
            const int minSerialWidth = 120; // 序列号框可压缩到的最小宽度（再窄看不清 SN）

            // ① 从"配置基线"恢复可见性与序列号框宽度（临时隐藏/压缩不累积到下一次）。
            //    ⚠️ 两个分隔线没有配置开关（ApplyConfigVisibility 不管它们），
            //    必须在这里显式恢复——否则窗口化时让位隐藏过一次，之后最大化也永远不回来。
            ApplyConfigVisibility();
            lblSep1.Visible = true;
            lblSep2.Visible = true;
            if (_serialBoxDesignWidth <= 0) _serialBoxDesignWidth = lblSerial.Width;
            lblSerial.Width = _serialBoxDesignWidth;

            // ② 先让 Dock.Right 的灯区完成布局，再取"灯区实际左缘"。
            //    为什么不把 Width 累加：Dock 布局受 Padding/间距/隐藏控件影响，
            //    累加值经常比真实左缘小（旧版就是因此把按钮排进灯区里重叠）。
            pnlTitleBar.PerformLayout();
            int rightDockLeft = pnlTitleBar.ClientSize.Width - 12;
            foreach (Control c in pnlTitleBar.Controls)
                if (c.Dock == DockStyle.Right && c.Visible)
                    rightDockLeft = Math.Min(rightDockLeft, c.Left);

            // ③ 操作按钮组（V2.18.64 起只剩【结算本件】）：永不隐藏，宽度固定。
            //    登录/设置已改成 28×28 图标按钮、移到顶部自绘标题栏（KxTitleBar.HostArea），
            //    不再占业务条宽度——业务条因此多出约 188px 给型号/序列号/计数。
            Control[] actions = { btnSettlePiece };
            int actionWidth = 0;
            foreach (var b in actions) if (b.Visible) actionWidth += b.Width + itemGap;
            if (actionWidth > 0) actionWidth -= itemGap;   // 最后一个按钮后不加间距

            // ④ 信息字段（从左往右）：放不下按优先级隐藏/压缩，给按钮组腾出完整宽度。
            //    宽度口径沿用旧版：AutoSize Label 用 PreferredWidth+18，其余用 Width+12。
            Control[] info =
            {
                lblProductPrefix, cmbModel, lblSerialTitle, lblSerial, btnManualSerial,
                lblSep1, lblTotal, lblOk, lblNg, lblSep2
            };

            // 4.1 信息区可用宽度 = 灯区左缘 - 左内边距 - 按钮组宽 - 安全余量。
            //     注意 InfoItemWidth 已把"每项尾部 12px 间距"算进占宽，
            //     排完后 x 就是下一项的起点，按钮组直接从这里接上即可。
            int infoAvail = rightDockLeft - leftPadding - actionWidth - dockSafety;
            int infoNeed = MeasureInfoWidth(info, itemGap);
            if (infoNeed > infoAvail)
            {
                lblSep1.Visible = false;
                lblSep2.Visible = false;
                infoNeed = MeasureInfoWidth(info, itemGap);
            }
            if (infoNeed > infoAvail)
            {
                lblProductPrefix.Visible = false;   // 型号下拉自带值，前缀文字可省
                infoNeed = MeasureInfoWidth(info, itemGap);
            }
            if (infoNeed > infoAvail)
            {
                lblSerialTitle.Visible = false;     // 框内是 SN，标题文字可省
                infoNeed = MeasureInfoWidth(info, itemGap);
            }
            if (infoNeed > infoAvail && lblSerial.Width > minSerialWidth)
            {
                lblSerial.Width = minSerialWidth;   // 先压缩序列号框，别急着藏
                infoNeed = MeasureInfoWidth(info, itemGap);
            }
            if (infoNeed > infoAvail)
            {
                lblTotal.Visible = false;           // 总数可由 OK/NG 推出
                infoNeed = MeasureInfoWidth(info, itemGap);
            }
            if (infoNeed > infoAvail)
            {
                btnManualSerial.Visible = false;    // 极窄兜底：先让补录入口，保 SN 框
                infoNeed = MeasureInfoWidth(info, itemGap);
            }
            if (infoNeed > infoAvail)
            {
                lblSerial.Visible = false;          // 最极端：SN 框也藏（仍保三个按钮可点）
            }

            // 4.2 从左往右排信息字段（只排仍可见的；任何情况都不越过按钮组预留区）。
            //     理论上 4.1 已让位到排得下；这里再兜一层防御——真排不下就隐藏该项
            //     （绝不能 break 把它留在设计坐标：那会与后面的控件叠在一起）。
            int x = leftPadding;
            foreach (var c in info)
            {
                if (!c.Visible) continue;
                int w = InfoItemWidth(c, itemGap);
                if (x + w > rightDockLeft - actionWidth - dockSafety)
                {
                    c.Visible = false;
                    continue;
                }
                c.Location = new Point(x, (barHeight - c.Height) / 2);
                x += w;
            }

            // ⑤ 按钮组紧接在信息区之后（设计顺序=结算本件/登录/设置），不贴右。
            //    最大化 1920 宽时 x 恰好落在设计坐标 757，与旧版视觉位置一致；
            //    窗口化时若让位过，按钮跟着信息区左移，但绝不越进状态灯区。
            int bx = Math.Max(leftPadding, x);
            if (bx + actionWidth > rightDockLeft)
                bx = Math.Max(leftPadding, rightDockLeft - actionWidth);   // 极端兜底：整体压回灯区左侧
            foreach (var b in actions)
            {
                if (!b.Visible) continue;
                b.Location = new Point(bx, (barHeight - b.Height) / 2);
                bx += b.Width + itemGap;
            }

            // V2.18.13：排布完成后套圆角/胶囊（Region 按控件尺寸建，
            // 必须等位置尺寸定下来再裁，否则形状不对）。
            ApplyTitleBarRound();
        }

        /// <summary>标题栏信息控件占宽（与旧版口径一致）：AutoSize 的 Label 用
        /// PreferredWidth+18，其余用控件自身 Width+12（库内自绘件换过基类，不能按类型判断）。</summary>
        private static int InfoItemWidth(Control c, int gap)
        {
            if (c is Label && c.AutoSize) return ((Label)c).PreferredWidth + gap + 6;
            return c.Width + gap;
        }

        /// <summary>标题栏信息区全部可见控件的总占宽（判断是否需要隐藏/压缩）。</summary>
        private static int MeasureInfoWidth(Control[] items, int gap)
        {
            int total = 0;
            foreach (var c in items)
                if (c.Visible) total += InfoItemWidth(c, gap);
            return total;
        }

        /// <summary>
        /// 把标题栏计数标签做成"实心彩色色块 + 白色加粗字"（现场要求 OK/NG 高亮醒目）。
        /// BackColor 用配置色（绿=OK、红=NG），ForeColor 白色，字号 11F→12F，
        /// 四周留 padding 让色块饱满；AutoSize 保持 true，色块宽度随数字自动伸缩，
        /// RelayoutTitleBar 的 PreferredWidth 布局照常工作、垂直居中公式不变。
        /// 【V1.9.2】客户反馈色块不够醒目，左右 padding 由 6→14、上下 2→3，整体加宽放大；
        /// 【V1.9.3】客户仍嫌不够醒目，左右 padding 再 14→22、上下 3→5，继续加宽放大。
        /// </summary>
        /// <param name="lbl">要样式化的标题栏计数标签（lblOk / lblNg）</param>
        /// <param name="color">色块底色（DisplayConfig.OkColor / NgColor）</param>
        private void StyleCountBadge(Label lbl, Color color)
        {
            lbl.BackColor = color;
            lbl.ForeColor = Color.White;
            lbl.Font = new Font("微软雅黑", 12F, FontStyle.Bold);
            lbl.Padding = new Padding(22, 5, 22, 5);
            lbl.TextAlign = ContentAlignment.MiddleCenter;
        }

        // ────────────── 产品型号下拉（V2.8）──────────────
        /// <summary>
        /// 填充"产品型号"下拉（V2.8，可重入：构造与设置保存热更都会调用）。
        /// 候选 = 配置已有型号（_config.ProductModels），去重、忽略空白、当前配置型号不在候选时
        /// 补进去——保证 appconfig 缺 productModels 字段/为空时标题栏也能正常显示（ApplyDefaults
        /// 在加载时已把空候选播种成现场默认四型号）。
        /// 【V2.18.49 红线】**不再恒并入 DefaultProductModels**：旧实现把预置四型号无条件放在候选
        /// 最前，用户在产品型号配置弹窗删除的型号会一直出现在主界面下拉里（"删不掉"的另一半根因）。
        /// 预置型号只是首次启动/空配置的默认值，不是保留名单。
        /// DropDownStyle=DropDownList 只能从清单选（型号只认候选，不乱输）。
        /// 【防误触】填充/选中期间置 _modelComboInit=true，屏蔽 SelectedIndexChanged，
        /// 只有"用户真实选择"才进入 SwitchModel。
        /// 事件只挂线一次（_modelComboWired 标记，热更重复调用只刷新候选、不重复挂事件）。
        /// </summary>
        private void InitModelCombo()
        {
            _modelComboInit = true;
            try
            {
                cmbModel.Items.Clear();
                var candidates = new List<string>();
                // ① 配置里的型号候选（唯一来源；空配置已由 ConfigStore.ApplyDefaults 播种默认型号）
                foreach (var m in _config.ProductModels ?? new List<string>())
                    if (!string.IsNullOrWhiteSpace(m) && !candidates.Contains(m)) candidates.Add(m);
                // ② 当前配置型号（_config.ProductModel）不在候选时补上，防下拉空白
                string cur = (_config.ProductModel ?? "").Trim();
                if (cur.Length > 0 && !candidates.Contains(cur)) candidates.Add(cur);
                foreach (var m in candidates) cmbModel.Items.Add(m);
                if (cur.Length > 0 && cmbModel.Items.Contains(cur)) cmbModel.SelectedItem = cur;
                else if (cmbModel.Items.Count > 0) cmbModel.SelectedIndex = 0;
            }
            finally
            {
                _modelComboInit = false;
            }

            if (_modelComboWired) return;
            _modelComboWired = true;
            cmbModel.SelectedIndexChanged += (s, e) =>
            {
                if (_modelComboInit) return;                       // 程序内初始化/刷新，非用户操作
                string model = cmbModel.SelectedItem?.ToString();
                if (string.IsNullOrWhiteSpace(model)) return;
                if (model == _config.ProductModel) return;         // 选中的就是当前型号，忽略
                SwitchModel(model);
            };
        }

        /// <summary>
        /// 主界面直接切换产品型号（V2.8，操作员生产日常操作）：
        ///   ① 更新配置 _config.ProductModel 并写盘（重启后保持当前型号；写盘失败只告警不阻断）；
        ///   ② 重建协调器——_productModel 是构造时快照，型号决定"点位→相机程序号"查哪张表
        ///      （ModelStationPrograms）与每次扫码写入 PLC 40007~40011 的型号值，换型号必须重建
        ///      coordinator 才生效。只重建协调器：PLC/相机/扫码枪连接参数与型号无关，全部复用，
        ///      比 ApplyRuntimeConfig 全量重建轻量（设备不断连，流程无缝）。
        ///   ③ 保留当前 SN 状态、重挂协调器事件、启动流程，标题栏提示"型号切换完成"（绿字）。
        /// 说明：PLC 型号区（40007=型号序号+40008~40012=字符串）在从站建站成功时已写当前型号
        /// （V2.14.14，见 PlcService.SetCurrentModel）；这里切换后立即再写一次新型号，PLC 不用等
        /// 下一拍扫码就能读到切完的型号。
        /// </summary>
        private void SwitchModel(string model)
        {
            _config.ProductModel = model;
            // V2.14.14：更新 PLC 服务的当前型号并立即写入型号区（切型号即写）。
            // 背景：PLC 梯形图可能在"请求扫码之前"主动读型号区，若等扫码才写，切换后型号要等一拍
            // 才下发；现切换即写，PLC 马上读到新型号。型号为空（配置异常）时 SetCurrentModel 吞掉。
            _plc?.SetCurrentModel(model);
            _plc?.WriteProductModel(model);

            // ① 写盘持久化（try-catch：写盘失败不阻断切换，配置以内存为准）
            try { ConfigStore.Save(_config); }
            catch (Exception ex) { LogHelper.Warn("型号切换：配置写盘失败 " + ex.Message); }

            // ② 重建协调器（复用既有 PLC/相机/扫码枪/图像服务实例）
            string serial = _coordinator?.LatestSerialNumber ?? "";
            try { _coordinator?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("型号切换：协调器释放异常 " + ex.Message); }

            // 【V3.0.0】窗口启用状态按型号解析（见 DisplayConfig.ResolveWindowEnabled 注释）。
            int windowCount = WindowCount();
            _coordinator = new ProductionCoordinator(_plc, _cameras,
                _config.Cameras ?? new List<CameraConfig>(), _imageStore,
                DisplayConfig.ResolveWindowEnabled(
                    _config.Display.WindowPointMaps, _config.ProductModel, windowCount),
                _config.ProductModel, _config.Display.WindowPointMaps,
                windowCount, _s7Relay, _report);   // V2.18.0/V2.18.2：切型号只重建协调器，_s7Relay/_report 复用同一实例
            _coordinator.AttachScanners(_scanners);
            _coordinator.LatestSerialNumber = serial;
            _serialUnaccepted = false;   // V3.0.10：重建协调器后无"未受理"状态，序列号框恢复纯码 + 默认配色
            _lastUnacceptedCode = "";
            if (lblSerial != null) lblSerial.Text = serial;
            ApplyTitleBarStripTheme();
            SubscribeCoordinatorEvents();
            _coordinator.Start();

            // ③ 窗口矩阵跟随型号重建（V2.12.1）：窗口总数 = 各相机按新型号点位表条目和，
            // 换型号可能增删窗口，必须在标题栏切型号后就地重建矩阵（自适应/非自适应都一样）。
            BuildWindowGrid();

            // ④ 提示 + 日志（成功绿字，遵循现场 OK=绿 习惯）
            // V3.1.1：走统一写入口——授权无效时红字独占状态栏（型号切换提示让位给真实原因）。
            WriteStatusBar(I18n.T("型号切换完成", "Model switched") + ": " + model,
                           Color.FromArgb(46, 158, 107));
            LogHelper.Info($"产品型号切换：{model}（已生效并写盘，PLC 型号区已立即下发）");
        }

        /// <summary>
        /// 显示窗口矩阵：按"当前型号 + 相机点位表"在【设计器容器 gridCameraWindows】里动态重建
        /// （V2.14.18 起窗口总数=布局窗口数 windowCount：自适应=点位和、非自适=行列乘积含空窗口，
        ///  见 DisplayConfig.ResolveLayout。自适应行列形状"优先增加列、最后一行缺失最少"，见注释）。
        /// 设计器只负责"容器长什么样"（Dock=Fill 铺满 pnlWindowScroll 滚动宿主、淡蓝白底），
        /// 具体行列数量与每格的 CameraDisplayControl 全部以这里为准重建，保证改行列/切型号/
        /// 保存配置即生效；行数放不下时滚动宿主自动出滚动条（见 ApplyGridScrollLayout）。
        ///
        /// 【空窗口（V2.14.18）】非自适下 windowCount=行列乘积 > 点位数时，多出的格子照样建
        /// CameraDisplayControl 当作【空窗口】占位（无相机点位、一直空态），显示区被填满；
        /// 空窗口要不要显示点位由"窗口/点位配置"里的映射决定（用户可把点位换到空窗口）。
        /// 协调器只对有映射的窗口 SetImage，空窗口不接图。
        ///
        /// 【V1.12.28 窗口禁用重排】当前型号 ModelWindowPointMap.Enabled=false 的窗口【不创建控件】
        /// （V3.0.0 前读全局 DisplayConfig.WindowEnabled，现统一走 DisplayConfig.ResolveWindowEnabled）：
        /// 从矩阵中"完全移除"该格子，剩余启用窗口按原窗口编号顺序【紧凑排列】（编号保留原值，
        /// 不重新编号），尾部多出的格子留空。窗口编号与格子位置不再一一对应，
        /// 刷新窗口改走 _windowControls[窗口编号] 字典（见 OnInspectionFinished）。
        /// 为什么保留原编号：窗口编号绑定"相机点位表条目"（前上相机后下相机分组）与窗口启用状态、
        /// StationPrograms（点位→相机程序）等配置，重新编号会打乱既有配置，宁可让格子位置空出。
        /// </summary>
        /// <summary>当前配置下主界面要创建的窗口控件总数（V2.14.18；V2.18.32 加额外窗口）：统一走
        /// ResolveLayout.windowCount（自适应=点位数+额外窗口；非自适=max(行列乘积, 点位数+额外窗口)、含空窗口）。
        /// 协调器构造 / 窗口矩阵 / 配置对齐复用同一套计算，禁止各处再单独写一遍 windowCount。</summary>
        private int WindowCount()
        {
            // V2.18.32：窗口总数 = 点位数 + 该型号额外窗口数（WindowPointForm【增加窗口】写入），
            // 与 BuildWindowGrid / 设置页预览 / ConfigStore 对齐共用同一套 ResolveLayout。
            return DisplayConfig.ResolveLayout(
                _config.Cameras, _config.ProductModel,
                _config.Display.AutoFit, _config.Display.Rows, _config.Display.Columns,
                DisplayConfig.ExtraWindowsFor(_config.Display.WindowPointMaps, _config.ProductModel)).windowCount;
        }

        private void BuildWindowGrid()
        {
            // V2.14.18 统一布局；V2.18.32 加额外窗口：窗口总数 = ResolveLayout.windowCount
            // （自适应=点位数+额外窗口、非自适=max(行列乘积, 点位数+额外窗口)含空窗口）；
            // 行列形状：自适应自动算，非自适列用手填、行不足自动补齐（见注释）。
            // 当产品型号在各相机点位表里查不到任何点位时 windowCount≥1，矩阵至少保留一个窗口。
            var layout = DisplayConfig.ResolveLayout(
                _config.Cameras,
                _config.ProductModel,
                _config.Display.AutoFit,
                _config.Display.Rows,
                _config.Display.Columns,
                DisplayConfig.ExtraWindowsFor(_config.Display.WindowPointMaps, _config.ProductModel));
            int rows = layout.rows, cols = layout.cols, total = layout.windowCount;
            int gridCells = rows * cols; // 矩阵总格子数；自适应/非自适都是"补行后的行×列"，
            // 而窗口总数（total）可能少于格子数——V2.18.32 起尾部不满的整行空格不建窗，
            // 尾行剩下的格子留空（非自适下点位不够多出的格子=空窗口，仍建窗占位）。

            // 重置容器：先释放旧窗口（热更时旧窗口 PictureBox 持有图片句柄，必须 Dispose 防泄漏），
            // 再清掉设计器默认的 1×1 行列与可能残留的子控件。
            // 注意：释放必须针对"上一轮"的 _windowControls，所以要在重建之前做。
            // 热更前若有窗口正被全屏放大（挂在全屏窗体上），先移回 grid 一并释放，避免孤儿句柄泄漏。
            RestoreFullScreenWindow();
            var grid = gridCameraWindows;
            foreach (var w in _windowControls.Values)
                try { w?.Dispose(); } catch { }
            _windowControls.Clear();
            grid.Controls.Clear();
            grid.ColumnCount = cols;
            grid.RowCount = rows;
            grid.ColumnStyles.Clear();
            grid.RowStyles.Clear();

            // 所有行列按百分比等分 → 每格尺寸严格一致并铺满主区域，改行列数无需调像素
            for (int c = 0; c < cols; c++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
            for (int r = 0; r < rows; r++)
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));

            // V2.14：铺满 vs 滚动。行少 → grid 占满滚动宿主（窗口尽量大、占满整个显示区域）；
            // V2.14.15：每行最小高度按显示区高度动态算（显示区高/10），行数≤10 恒铺满平分显示区，
            // 只有行数 >10 才由 pnlWindowScroll（AutoScroll）出竖直滚动条（见 ApplyGridScrollLayout）。
            ApplyGridScrollLayout(grid, rows);

            // 逐窗口编号创建：禁用的窗口不建控件（从矩阵移除），启用的按顺序紧凑填格子。
            // 【V3.0.0】启用状态按当前型号从 ModelWindowPointMap.Enabled 解析（全局
            // display.windowEnabled 已退役），与协调器/点位配置窗体共用同一纯函数，口径不漂移。
            var enabled = DisplayConfig.ResolveWindowEnabled(
                _config.Display.WindowPointMaps, _config.ProductModel, total);
            int cellIdx = 0;
            for (int w = 1; w <= total; w++)
            {
                bool on = enabled.Count < w || enabled[w - 1]; // 越界按启用（新窗口默认开）
                if (!on) continue;                             // 禁用窗口：不显示、不占格子
                if (cellIdx >= gridCells) break;               // 格子已填满（理论上不会）
                int r = cellIdx / cols, c = cellIdx % cols;
                cellIdx++;

                var win = new CameraDisplayControl
                {
                    Margin = new Padding(3),
                    Dock = DockStyle.Fill
                };
                win.SetWindowIndex(w); // 显示"窗口编号"（编号=相机点位表条目序号，前上相机后下相机分组）
                // V2.10.4：按配置控制左上角窗口编号显隐（默认显示；关掉画面更干净）
                win.SetWindowIndexVisible(_config.Display.WindowIndexVisible);
                // V2.10.8：按配置控制悬停气泡提示显隐（默认显示；勾掉画面更干净）
                win.SetToolTipVisible(_config.Display.WindowToolTipVisible);
                // V2.10.3：按配置控制右下角 OK/NG 徽标显隐与颜色（默认关；BuildWindowGrid 在
                // 构造与热更都会调用，改配置保存后即时生效）
                win.SetOkNgVisible(_config.Display.WindowOkNgVisible);
                win.SetOkNgColors(_config.Display.OkColor, _config.Display.NgColor);
                win.ApplyTheme(); // V2.16.2：新窗口按当前主题上色（切型号/热更重建时深色不回浅）
                // 双击放大/还原（V1.12.15）：每格订阅双击事件，由 OnWindowDoubleClicked 统一处理。
                win.WindowDoubleClicked += OnWindowDoubleClicked;
                _windowControls[w] = win;
                grid.Controls.Add(win, c, r);
            }
            // Dock 布局按 z-order 自底向上处理，Fill 最后处理才会给 Top/Bottom 让位。
            // 此刻标题栏/底部栏都已存在，把矩阵放在 z-order 最顶（最后布局），
            // 否则 Top 的标题栏会叠加覆盖矩阵第一排（"第一排窗口显示不全"的根源）。
            grid.BringToFront();

            // V2.14：矩阵重建后把滚动宿主滚回顶部。否则切型号/热更重建时若上次滚到过中下部，
            // AutoScrollPosition 会残留 → 用户看到新矩阵"从中间开始"，第一排窗口被滚出视口。
            // 铺满模式（无滚动条）时置 0 无害。先 PerformLayout 让滚动范围随新行列算好再归零。
            if (pnlWindowScroll != null)
            {
                pnlWindowScroll.PerformLayout();
                pnlWindowScroll.AutoScrollPosition = new Point(0, 0);
            }
        }

        /// <summary>
        /// 窗口矩阵"每行最小高度下限"（V2.14 固定 160；V2.14.15 起改为按显示区高度动态算，
        /// 本常量只作下限，见 ApplyGridScrollLayout）：当 行数×每行最小高度 超过滚动宿主可视高度时，
        /// 窗口不再被继续压缩，而是切换成"滚动模式"——每行固定本高度、超出部分由外侧滚动条翻看。
        /// 取 60：极端行数（如手填列太少自动补行）滚动兜底时，画面缩到本下限仍勉强可辨识；
        /// 常规行数（≤10）下由动态阈值保证铺满平分显示区，根本到不了本下限。
        /// </summary>
        private const int MinWindowRowHeight = 60;

        /// <summary>
        /// 切换窗口矩阵的"铺满 / 滚动"两种形态（V2.14；V2.14.15 阈值改动态）：
        ///   - 铺满（grid.Dock=Fill）：行样式百分比等分、矩阵占满整个窗口显示区——1 个窗口即最大
        ///     尺寸占满，2 个即左右平分，4 个即 2×2 等分，符合"不要多余空白"的自适应预期；
        ///   - 滚动（grid.Dock=Top + 定高）：行数×每行最小高度 超过宿主可视高度时，
        ///     矩阵按最小行高定高变长，pnlWindowScroll（AutoScroll=true）自动出右侧竖直滚动条，
        ///     鼠标滚轮 / 滑块翻看，标题栏与状态栏不随滚动。
        /// 【V2.14.15 每行最小高度动态化 = 显示区高/10（下限 MinWindowRowHeight=60）】：
        ///   设置窗体"行数"输入框上限就是 10，而 10 ×（显示区高/10）= 显示区高，故行数 ≤10 时
        ///   矩阵高度恒 ≤ 显示区 → 一律走【铺满】——"设置几行就几行平分显示区高度"，行高 = 显示区高/
        ///   行数，与自适应的铺满效果完全一致（自适应行数通常更少，铺满本来就是它的默认形态）；
        ///   只有行数 >10（如非自适手填列数太少导致自动补行、或极端窗口数）才切【滚动】兜底，
        ///   每行高度 = 显示区高/10，超出部分靠滚动条翻看。
        /// 【为什么改（V2.14.15 现场反馈）】此前每行最小高度固定 160：非自适设 7 行 → 7×160=1120
        ///   超过显示区可视高（约 950~1000）→ 误触发滚动，行高被固定 160、后面几行要滚着看，
        ///   与"设置行数后窗口高度应平分显示区"的预期不符；自适应效果好正是行数少、总是铺满。
        /// 【为什么以像素高度判定而不看行数】窗体 FixedSingle 全屏铺满（高度≈屏幕工作区），
        /// 用"行数×最小行高 > 可视高"能精确做到"放得下就占满、放不下才滚动"，与分辨率无关。
        /// 构造期宿主高度还没跟上（设计器默认值），先保守铺满；OnShown 铺到实际工作区后
        /// 会再调一次 BuildWindowGrid 重算，保证最终形态基于真实屏幕高度。
        /// </summary>
        private void ApplyGridScrollLayout(TableLayoutPanel grid, int rows)
        {
            var host = pnlWindowScroll;
            if (host == null || host.ClientSize.Height <= 0)
            {
                grid.Dock = DockStyle.Fill;   // 宿主尺寸未知（构造期）→ 保守铺满，OnShown 会重算
                return;
            }
            // 矩阵可用高度 = 宿主可视高 − 矩阵内边距（Padding 上下各 6）。用可用高而非原始高，
            // 保证 10 行铺满时不会因 12px 内边距多出而误判成"放不下"去滚动。
            int avail = host.ClientSize.Height - grid.Padding.Vertical;
            // 每行最小高度（滚动阈值）= 显示区高/10（下限 60）：10 行 × 高/10 = 显示区高，
            // 因此用户手填行数（≤10）恒能铺满平分显示区；只有行数 >10 才滚动。
            int minRowHeight = Math.Max(MinWindowRowHeight, avail / 10);
            bool scroll = rows * minRowHeight > avail;                    // 放不下才出滚动条
            if (scroll)
            {
                grid.Dock = DockStyle.Top;      // Top：宽随宿主、高用自定值 → 超出后宿主出竖直滚动条
                grid.Height = rows * minRowHeight + grid.Padding.Vertical;
                grid.AutoScroll = false;        // grid 自身不滚，滚动交给外层宿主
            }
            else
            {
                grid.Dock = DockStyle.Fill;     // 铺满整个显示区，窗口按行百分比等分占满
            }
        }

        /// <summary>
        /// 双击任一显示窗口的入口（V1.12.15，UI 线程）：
        ///   - 当前无全屏窗口 → 把双击的窗口放大到全屏（EnterFullScreenWindow）；
        ///   - 当前已有全屏窗口 → 先还原（移到 grid），若双击的正是全屏窗口则到此为止（还原完成），
        ///     否则继续把新双击的窗口放大（实现"双击放大、再双击还原"与"双击另一窗口切换"）。
        /// 事件来自 CameraDisplayControl.OnDoubleClick，已在 UI 线程，无需回切。
        /// </summary>
        private void OnWindowDoubleClicked(object sender, EventArgs e)
        {
            var w = sender as CameraDisplayControl;
            if (w == null) return;

            var cur = _fullScreenWindow;
            if (cur != null)
            {
                RestoreFullScreenWindow();          // 先把已有全屏窗口移回 grid 原单元格
                if (ReferenceEquals(w, cur)) return; // 双击的正是全屏窗口 → 仅还原即可
            }
            EnterFullScreenWindow(w);               // 否则把（新）双击的窗口放大到全屏
        }

        /// <summary>
        /// 把指定显示窗口放大到全屏（V1.12.15）：
        /// 用一个无边框、置顶、覆盖整屏（含任务栏）的独立 Form 承载该窗口，Dock=Fill 铺满。
        /// 【为什么用独立窗体而非主窗体内覆盖层】直接搬动 Dock 控件到主窗体覆盖层会与
        ///   标题栏/底部栏的 Dock 布局冲突（Fill 抢占剩余空间次序难控）；独立无边框窗体
        ///   布局最简单，且是 TopLevel 顶层窗口天然盖在一切之上。
        /// 【为什么要移动控件实例而非复制图片】检测完成刷新图片走的是 `_windowControls[窗口编号]`
        ///   SetImage（见 OnInspectionFinished），全屏时若复制图片，主流程刷新不生效、画面停住；
        ///   移动同一实例则全屏窗口里的画面照常随检测实时刷新。
        /// 【还原依据】进入全屏前记录该窗口在 grid 里的原单元格（_fullScreenCell），
        ///   还原时按它 Add 回原位，restore 后布局与放大前完全一致。
        /// </summary>
        private void EnterFullScreenWindow(CameraDisplayControl w)
        {
            if (_fullScreenForm != null || w == null) return; // 异常防护：已在全屏则不做
            LogHelper.Info($"窗口{ w.WindowIndex } 进入全屏");

            // 记录原单元格（column,row），还原时用 GetCellPosition 一致的下标 Add 回原位。
            var pos = gridCameraWindows.GetCellPosition(w);
            _fullScreenCell = new TableLayoutPanelCellPosition(pos.Column, pos.Row);

            // 全屏承载窗体：无边框、覆盖当前屏幕整屏（含任务栏）、置顶、不占任务栏。
            _fullScreenForm = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                TopMost = true,
                BackColor = Color.Black
            };
            _fullScreenForm.Bounds = Screen.FromControl(this).Bounds; // 覆盖整屏含任务栏
            _fullScreenForm.KeyPreview = true;
            // Esc 兜底还原：无边框窗体没有关闭按钮，除双击外按 Esc 也能退出全屏。
            _fullScreenForm.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) RestoreFullScreenWindow(); };
            _fullScreenForm.Shown += (s, e) => _fullScreenForm.Focus(); // 聚焦到全屏窗体，保证 Esc 能收到

            // 把窗口从 grid 移入全屏窗体：Dock=Fill 保持，正好铺满整屏。
            _fullScreenWindow = w;
            gridCameraWindows.Controls.Remove(w);
            w.Dock = DockStyle.Fill;
            w.Margin = new Padding(0); // 全屏吞掉 grid 的 3px 间距
            _fullScreenForm.Controls.Add(w);
            _fullScreenForm.Show();
        }

        /// <summary>
        /// 全屏还原（V1.12.15，UI 线程）：把挂在全屏窗体的窗口移回 grid 原单元格并释放全屏窗体。
        /// 幂等：无全屏窗口时直接返回（BuildWindowGrid/FormClosing 可在任意时机安全调用）。
        /// </summary>
        private void RestoreFullScreenWindow()
        {
            var form = _fullScreenForm;
            var w = _fullScreenWindow;
            var cell = _fullScreenCell;
            _fullScreenForm = null;
            _fullScreenWindow = null;
            _fullScreenCell = null;

            // 先关掉全屏窗体（把窗口从它身上摘下来，避免 Dispose 时连带销毁窗口）。
            if (form != null)
            {
                form.Controls.Remove(w);
                form.Close();
                form.Dispose();
            }

            // 把窗口放回 grid 原单元格，恢复 Fill + 间距，形态与放大前一致。
            if (w != null && gridCameraWindows != null && !gridCameraWindows.IsDisposed)
            {
                w.Dock = DockStyle.Fill;
                w.Margin = new Padding(3);
                if (cell != null)
                    gridCameraWindows.Controls.Add(w, cell.Value.Column, cell.Value.Row);
                else
                    gridCameraWindows.Controls.Add(w);
                w.BringToFront();
            }
        }

        /// <summary>
        /// 事件订阅总入口（仅构造调用一次）：
        ///   - 运行时业务事件（检测完成/状态变化/异常/设备连接状态）→ SubscribeRuntimeEvents，
        ///     构造与"设置保存热更"都会调用（旧服务已释放，新服务重新订阅，可重入）；
        ///   - 窗体生命周期事件（FormClosing 释放服务）只挂一次。lambda 内引用的是字段
        ///     （_monitor/_coordinator/_plc/_cameras），热更替换服务后自动指向新实例，无需解绑重挂。
        /// </summary>
        private void SubscribeEvents()
        {
            SubscribeRuntimeEvents();

            // 窗口大小变化时重排标题栏（V1.9.9）：相机灯多时右侧 Dock 区很宽，
            // 窗口缩窄会让左侧字段挤进灯区；Resize 时重新按"当前可用宽度"压缩/恢复字段。
            // V2.18.64：Resize 后顺带校正"是否全屏"（无边框窗体 Aero Snap/拖动都可能
            // 直接改 Bounds 而不经过 ToggleMaximize，此处按 Bounds==工作区 兜底同步）。
            Resize += (s, e) => { RelayoutTitleBar(); SyncMaximizedState(); };

            // V2.15.0 国际化：语言切换 → 主界面全量刷新文本（切语言入口在设置窗体，
            // 事件在 UI 线程触发；保险起见 InvokeRequired 判断回 UI 线程）。
            I18n.LanguageChanged += (s, e) =>
            {
                if (IsDisposed) return;
                if (InvokeRequired) { BeginInvoke(new Action(ApplyLanguage)); return; }
                ApplyLanguage();
            };

            // V2.16.2 深色模式：主题切换 → 主界面全量重刷配色（切主题入口就在标题栏，
            // 事件在 UI 线程触发；保险起见 InvokeRequired 判断回 UI 线程，与语言事件同策略）。
            AppTheme.ThemeChanged += (s, e) =>
            {
                if (IsDisposed) return;
                if (InvokeRequired) { BeginInvoke(new Action(ApplyTheme)); return; }
                ApplyTheme();
            };

            FormClosing += (s, e) =>
            {
                // 若正有窗口全屏放大（挂在独立全屏窗体上），先关掉并移回，防止顶级窗体残留导致
                // 进程退出不了（V1.12.15）。
                RestoreFullScreenWindow();

                // 清理服务。任何一步异常都不能中断关窗，否则程序会卡在关闭流程（进程退出不了）。
                // 关窗顺序：先停心跳/编排，再断设备；各服务 Dispose 均已限时抢锁 + 锁外强断网，
                // 这里再做一层兜底 catch，保证即使个别服务释放出问题，窗口也能正常关闭退出。
                // V2.17.0：授权计时器挂 components 随窗体自动释放，这里只需停（防关窗瞬间再弹框）。
                try { if (_licenseTimer != null) _licenseTimer.Stop(); }
                catch (Exception ex) { LogHelper.Warn("关闭：授权计时器停止异常 " + ex.Message); }
                try { _monitor?.Dispose(); }
                catch (Exception ex) { LogHelper.Warn("关闭：监控器释放异常 " + ex.Message); }
                try { _coordinator?.Dispose(); }
                catch (Exception ex) { LogHelper.Warn("关闭：协调器释放异常 " + ex.Message); }
                try { _plc?.Dispose(); }
                catch (Exception ex) { LogHelper.Warn("关闭：PLC 释放异常 " + ex.Message); }
                // V2.18.0：S7-300 中转服务归主窗体所有，关闭时显式释放（停定时器 + 关连接）
                try { _s7Relay?.Dispose(); }
                catch (Exception ex) { LogHelper.Warn("关闭：S7 中转服务释放异常 " + ex.Message); }
                // V2.18.2：本地数据报表归主窗体所有，关闭时显式释放（先结算未完成件，再排干写队列关库）
                try { _report?.Dispose(); }
                catch (Exception ex) { LogHelper.Warn("关闭：本地报表服务释放异常 " + ex.Message); }
                foreach (var sc in _scanners)
                {
                    try { sc?.Dispose(); }
                    catch (Exception ex) { LogHelper.Warn("关闭：扫码枪释放异常 " + ex.Message); }
                }
                foreach (var cam in _cameras)
                {
                    try { cam?.Dispose(); }
                    catch (Exception ex) { LogHelper.Warn("关闭：相机释放异常 " + ex.Message); }
                }
                // V2.13.6：ImageStore 归主窗体所有，关闭时显式释放（协调器不再代关）。
                try { _imageStore?.Dispose(); }
                catch (Exception ex) { LogHelper.Warn("关闭：图像存储释放异常 " + ex.Message); }
                // V2.18.64：自绘标题栏的图标位图归主窗体所有（AppIcon 的 Icon 是进程单例，不能碰）。
                try { _titleIconImage?.Dispose(); _titleIconImage = null; }
                catch (Exception ex) { LogHelper.Warn("关闭：标题栏图标释放异常 " + ex.Message); }
                LogHelper.Info("程序关闭，服务已释放");
            };
        }

        /// <summary>
        /// 订阅"运行时"业务事件（构造与热更都会调用）：
        /// 检测完成 / 状态变化 / 异常提醒 / PLC与各相机连接状态指示灯 / 扫码条码。
        /// 旧服务实例在热更时已 Dispose，这里只对当前字段引用的新服务订阅，不会叠加。
        /// </summary>
        private void SubscribeRuntimeEvents()
        {
            // 协调器业务事件（检测完成/状态变化/异常）单独订阅；主界面切型号重建协调器时
            // 只需重挂这三个（见 SwitchModel），不重挂 PLC/相机/扫码枪灯事件（会叠加）。
            SubscribeCoordinatorEvents();

            // 扫码枪（V1.8.1 多台）：每台扫到的条码都更新当前产品序列号（进 {SN} 目录与标题栏）
            foreach (var sc in _scanners)
            {
                sc.SerialNumberScanned += OnSerialScanned;
                // V3.0.11：不再直接订阅 sc.ScanFailed 做弹窗——旧逻辑在等码重试阶段（结果还没写 2）
                // 就弹窗并谎报"结果已写 2"，空闲期还会被重连推的 ERROR 误弹。现在改由协调器在
                // 真正写完结果 2 后触发 ScanFailedManualEntry 事件（见 SubscribeCoordinatorEvents）。
                sc.Open(); // 串口打开失败 / TCP 连不上都不影响主流程，后台持续重连
            }
            // 扫码枪连接状态灯（V1.12.6）：订阅每台扫码枪的连接状态变化，聚合刷新标题栏右上角
            // "● 扫码枪"圆点灯颜色（样式与 PLC/相机灯一致：绿=已连接、红=未连接；全部启用的
            // 都已连接才绿，任一未连接即红）。事件在工作线程触发，RefreshScannerStatus 内部
            // Invoke 回 UI 线程。
            foreach (var sc in _scanners)
                sc.ConnectionChanged += (s, c) => RefreshScannerStatus();
            RefreshScannerStatus(); // 初始上色（构造/热更后立即按当前连接状态刷新一次）

            // 连接状态指示灯（V1.10.0 双模式）：
            //   ≤2台：每台一个灯，断连变红、重连回绿（UpdateDeviceStatus）；
            //   ≥3台：每台灯不存在（_lblCamStatuses 为 null），改为刷新"总状态标签+下拉圆点"。
            // PLC 灯（V1.12.11 起三态，见 UpdatePlcStatus）：监听就绪 + 主站连入 + 监听失败 三态区分。
            _plc.ConnectionChanged += (s, c) => UpdatePlcStatus();
            _plc.MasterConnectionChanged += (s, c) => UpdatePlcStatus();
            UpdatePlcStatus(); // 初始按当前状态上色（构造/热更后立即反映真实三态）
            for (int i = 0; i < _cameras.Count; i++)
            {
                int idx = i; // 闭包锁定下标，避免循环变量被所有事件共享
                _cameras[i].ConnectionChanged += (s, c) =>
                {
                    if (_lblCamStatuses != null && idx < _lblCamStatuses.Length && _lblCamStatuses[idx] != null)
                        UpdateDeviceStatus(_lblCamStatuses[idx], c);   // ≤2台：更新对应灯
                    RefreshCameraAggregateStatus();                    // ≥3台：刷新聚合（≤2台时内部直接返回）
                };
            }

            _monitor?.Start();
        }

        /// <summary>
        /// 订阅协调器的"运行时"业务事件（构造热更与主界面切型号 SwitchModel 都会调用）：
        /// 检测完成 / 状态变化 / 异常提醒。旧协调器在重建前已 Dispose，这里只对当前字段引用的
        /// 新实例订阅，不会叠加（注意：只挂协调器事件，不挂 PLC/相机/扫码枪灯事件，
        /// 那些事件的主窗订阅只在构造/热更挂一次，重复重挂会叠加出双倍刷新）。
        /// </summary>
        private void SubscribeCoordinatorEvents()
        {
            // V3.0.5：协调器是新建的，检测序号 _seqNo 从 0 重新计数；
            // 必须同步清空"每窗口已显示序号"，否则新一轮的小序号会被旧协调器的大序号拦住、图全丢。
            // 不放进 OnRoundStarted：新一轮清图时保留旧序号，才能挡住"上一轮图补发晚到"。
            _windowShownSeq.Clear();

            _coordinator.InspectionFinished += OnInspectionFinished;
            _coordinator.DisplayImageAvailable += OnDisplayImageAvailable;   // V2.14.49 图片迟到补发
            _coordinator.RoundStarted += OnRoundStarted;
            _coordinator.StateChanged += OnStateChanged;
            _coordinator.ErrorRaised += msg => LogHelper.Warn("界面收到错误：" + msg);
            // V3.0.11：读码失败重试耗尽且结果 2 真正写入 40004 后 → UI 弹"扫码枪异常/人工补录"提醒窗
            // （旧版订阅扫码枪 ScanFailed 弹窗，时机早于写 2 且空闲期误弹，现已改由协调器统一触发）。
            _coordinator.ScanFailedManualEntry += OnScanFailedManualEntry;
        }

        /// <summary>
        /// 新一轮开始（V2.14.11）：收到 PLC 扫码请求（40001=1），本轮生产启动。
        /// 两个动作，都代表"换新检测件、上一轮数据作废"：
        ///   ① 清空所有窗口的图片显示——新的一轮第一步就是扫码，上一轮的图片已过时；
        ///      提前清掉，等到新一轮相机判定返回后再逐窗口 SetImage 新图，避免新旧两轮画面混在一起。
        ///   ② 徽标重置为 OK（V2.14.47 新增）——与图片清空同一逻辑：上一轮的 NG 红色徽标
        ///      属于旧工件，扫码=新检测件，徽标一并复位为默认绿 OK，等新一轮相机判定返回后
        ///      再随结果变色，避免"旧件的 NG 红框"残留误导操作员以为新件有问题。
        ///   ③ 标题栏计数清零（V2.14.28 新增）——扫码=新的检测件到位，当前工件重新开始统计，
        ///      _total/_ok/_ng 归零，之后每次相机检测完成再重新累加（见 UpdateCountsTitle）。
        /// 事件来自协调整轮询后台线程，统一 BeginInvoke 回 UI 线程再遍历窗口。
        /// </summary>
        private void OnRoundStarted()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(OnRoundStarted));
                return;
            }
            foreach (var w in _windowControls.Values)
            {
                try
                {
                    w?.SetImage(null);          // 图片清空回深灰空态（徽标显隐只随开关，不清）
                    w?.SetOkNgStatus(true);     // 徽标重置为绿 OK（上一轮判定随旧件一起作废）
                }
                catch { }
            }
            _total = 0;   // 扫码=新检测件：总数/OK/NG 全部清零，重新统计当前工件检测点
            _ok = 0;
            _ng = 0;
            RefreshTitle();
            // V3.0.10：新一轮受理（40001=1）= 新一件开始，上一件码 / 空闲期未受理码都不再代表当前件：
            //   清掉"未受理"状态并把序列号框留空，等本件真码到来再显示（扫码枪/人工补录都会填）。
            //   旧实现这里显示 _coordinator.LatestSerialNumber（上一件码），配合读码器空闲吐旧码，
            //   现场看到的就是"新件开始了界面还是旧码、没更新"。
            _serialUnaccepted = false;
            _lastUnacceptedCode = "";
            if (lblSerial != null) lblSerial.Text = "";
            ApplyTitleBarStripTheme();
        }

        /// <summary>
        /// 扫到一条条码：更新当前产品序列号并刷新标题栏（V1.8.0 接入）。
        /// 事件来自扫码枪工作线程，统一 Invoke 回 UI 线程。
        /// 【V3.0.10 区分"本件受理"与"空闲期未受理"】扫到码的瞬间取协调器状态（工作线程即可安全读，
        /// IsWaitingForSerial 底层是 volatile）：处于"本件等码"（步骤0 等 SN，或已写 2 等补录）→ 纯码正常显示；
        /// 其余（空闲/拍照中/已出结果）→ 仅提示并加"未受理"前缀 + 橙棕警示色，日志 Warn 带距上次受理时长。
        /// 为什么不在 UI 线程再判断：BeginInvoke 排队期间通道可能已结束，瞬间快照才是收码那一刻的真相。
        /// 业务判定不受影响：扫码枪码仅在协调器 IsWaitingForSerial 期间由 OnScannerCode 接收（见其注释），
        /// 空闲期读码器自动吐的旧码不会成为本件 SN、也不会传给 S7/MES。
        /// </summary>
        private void OnSerialScanned(object sender, string code)
        {
            if (IsDisposed) return;
            // V3.0.11：受理快照再加一层基本合法性校验（非法文本协调器 OnScannerCode 也会拒收，
            // 这里判未受理只是保持界面与业务一致；收码层已把非法文本转 ScanFailed，正常到不了这里）。
            bool acceptedAtArrival = _coordinator != null && _coordinator.IsWaitingForSerial
                && ScanConfig.IsPlausibleSerialText(code);
            DateTime acceptedUtc = _coordinator != null ? _coordinator.ScanChannelAcceptedUtc : default(DateTime);
            if (InvokeRequired)
            {
                BeginInvoke(new Action<object, string, bool, DateTime>(
                    OnSerialScannedUi), sender, code, acceptedAtArrival, acceptedUtc);
                return;
            }
            OnSerialScannedUi(sender, code, acceptedAtArrival, acceptedUtc);
        }

        /// <summary>OnSerialScanned 的 UI 线程落地（V3.0.10 拆出：把收码瞬间的受理快照带进来）。</summary>
        private void OnSerialScannedUi(object sender, string code, bool acceptedAtArrival, DateTime acceptedUtc)
        {
            if (IsDisposed) return;
            if (acceptedAtArrival)
            {
                // 本件有效码：协调器 OnScannerCode 已在收码瞬间同步写入 LatestSerialNumber（不依赖 UI 线程）。
                // 【V3.0.11 删除这里的 _coordinator.LatestSerialNumber = code 冗余回写】本方法跑在 UI 线程
                // （BeginInvoke 排队后可能晚到）：若等码期极短时间内来两条不同码（重连旧码+真码），
                // UI 晚到把 Latest 改回旧码，就会与已经上报的 SN 不一致（拍照归档/界面串号）。
                // 协调器已同步写且 Step 取快照，UI 只负责刷新显示与日志。
                _serialUnaccepted = false;
                _lastUnacceptedCode = "";
                if (lblSerial != null) lblSerial.Text = code;
                ApplyTitleBarStripTheme();
                LogHelper.Info("当前产品序列号：" + code);
                return;
            }
            // 【V3.0.10】未受理码（空闲期 / 已出结果后读码器推来的码，常见于 TCP 重连自动 LON 读回旧码）：
            // 只显示带"未受理 · "前缀 + 橙棕配色提示并打 Warn；绝不改协调器 LatestSerialNumber（否则
            // 旧码会污染界面/下一件），协调器 OnScannerCode 也已按 IsWaitingForSerial 门控丢弃该码。
            _serialUnaccepted = true;
            _lastUnacceptedCode = code ?? "";
            if (lblSerial != null) lblSerial.Text = UnacceptedSerialPrefix() + _lastUnacceptedCode;
            ApplyTitleBarStripTheme();
            string when = acceptedUtc == default(DateTime)
                ? "尚未受理过 PLC 扫码请求（40001≠1）"
                : $"距上次受理 PLC 扫码请求已 {(int)(DateTime.UtcNow - acceptedUtc).TotalSeconds}s（当前不在等码阶段）";
            LogHelper.Warn($"扫码枪读到 [{code}] 但当前不在等码阶段：{when}；仅提示、未作为本件 SN 上报（空闲/重连推码不会进入本件）");
        }

        /// <summary>
        /// 标题栏序列号框"未受理"前缀（V3.0.10，随语言切换）：空闲期扫码枪推来的码不是本件上报的 SN，
        /// 显示时加此前缀（配色见 ApplyTitleBarStripTheme 的 _serialUnaccepted 分支）。
        /// </summary>
        private static string UnacceptedSerialPrefix()
        {
            return I18n.T("未受理 · ", "unaccepted · ");
        }

        /// <summary>
        /// 扫码枪读码失败的"人工补录"弹窗提醒（V3.0.11 改由协调器事件 ScanFailedManualEntry 触发）。
        /// 【触发时机】协调器等码期间先按 ScanRetryIntervalMs 间隔自动重试 3 次 LON；重试耗尽才把
        /// 40004 写 2 并触发本事件——所以本窗出现时"结果已写 2、PLC 死等人工补录"是事实（旧版直接
        /// 订阅 ScanFailed 事件，第 1 条 ERROR、结果还是 0 时就弹窗并谎报已写 2）。
        /// 【人看的提醒，不参与业务判定】点【人工补录】→ 弹手动录入窗；【稍后处理】→ 仅关闭，
        /// 操作员稍后经主界面【人工补录】按钮补录，协调器把 40004 从 2 覆盖成 1 流程才继续。
        /// 【节流防轰炸】_lastScannerFailPromptUtc 记上次真实弹窗时刻，30 秒内重复只记日志不弹。
        /// 【今日不再提醒】_scannerFailMuteDate 记当天日期，当日后续不弹（业务判定与日志照常，次日恢复）。
        /// 【线程安全】事件来自协调器轮询后台线程，先 BeginInvoke 切回 UI 线程再弹模态窗。
        /// </summary>
        private void OnScanFailedManualEntry(string failText)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(OnScanFailedManualEntry), failText);
                return;
            }
            if (IsDisposed) return;
            // V3.0.11：排队到 UI 线程后再次确认"当前确实在等人工补录"（结果已写 2）——若排队期间
            // 操作员已补录/真码已自动覆盖成 1，或已切下一件，就不再弹过时提醒。
            if (_coordinator == null || !_coordinator.IsWaitingForManualEntry)
            {
                LogHelper.Warn("扫码枪读码失败补录提醒：排队到界面时已不在等补录阶段，跳过弹窗");
                return;
            }
            string text = failText ?? "";

            // 今日已勾选"不再提醒" → 当天后续失败只记日志、不再弹窗（业务判定与日志照常，次日恢复）
            if (_scannerFailMuteDate == DateTime.Today)
            {
                LogHelper.Warn("扫码枪读码失败（今日已设置不再提醒，跳过弹窗，业务照常）：" + text);
                return;
            }

            // 节流：距上次真实弹窗不足 30 秒 → 只记日志、不打扰（防持续失败刷屏）
            if ((DateTime.UtcNow - _lastScannerFailPromptUtc) < ScannerFailPromptThrottle) return;
            _lastScannerFailPromptUtc = DateTime.UtcNow;
            LogHelper.Warn("扫码枪读码失败，结果已写 2，弹窗提醒操作员检查（PLC 死等人工补录）：" + text);

            // 弹提醒窗：点【人工补录】→ 顺手打开手动录入对话框；
            // 读到真码自动关闭的门控只认"协调器当前确实在等码/等补录"（避免空闲推来的旧码误关）。
            using (var dlg = new ScannerFailForm(text, _scanners,
                       () => _coordinator != null && _coordinator.IsWaitingForSerial))
            {
                if (KxFrostDialog.ShowDialog(dlg, this) == DialogResult.OK)
                    PromptManualSerial();
                if (dlg.MuteToday)
                {
                    _scannerFailMuteDate = DateTime.Today;
                    LogHelper.Info("操作员勾选扫码枪异常弹窗【今日不再提醒】——当日后续扫码枪失败不再弹窗（业务判定与日志照常），次日自动恢复");
                }
            }
        }

        /// <summary>
        /// 刷新一个设备连接状态标签（后台线程事件触发，BeginInvoke 切回 UI 线程）。
        /// 颜色约定：绿=已连接，红=未连接（与现场 OK/NG 的绿红习惯一致）。
        /// </summary>
        private void UpdateDeviceStatus(Label lbl, bool connected)
        {
            if (IsDisposed || lbl == null) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<Label, bool>(UpdateDeviceStatus), lbl, connected);
                return;
            }
            lbl.ForeColor = connected ? Color.FromArgb(46, 158, 107) // 绿
                                      : Color.FromArgb(229, 72, 77);  // 红
        }

        /// <summary>
        /// 刷新标题栏"● PLC"连接灯（V1.12.11 起三态，对应从站模式的三种真实状态）：
        ///   红 = 监听失败/未启动（IsConnected=false）：上位机从站 502 都没起来，
        ///        检查端口是否被占用、是否绑定错误、Windows 防火墙是否放行入站；
        ///   黄 = 监听就绪但主站未连入（IsConnected && !HasMasterConnected）：等在等汇川主站来连，
        ///        说明 PLC 侧还没建立 TCP 会话——检查 PLC 主站程序是否运行、连的 IP/端口是否为本机 502；
        ///   绿 = 主站已连入（IsConnected && HasMasterConnected）：PLC 主站已 TCP 连上本机 502，通讯建立。
        /// 颜色与现场 OK/NG 习惯一致：绿=正常、红=故障，新增黄色=中间态（等待主站）。
        /// 同时把状态含义挂到悬停气泡上，现场鼠标放上去即可看到原因与排查方向。
        /// </summary>
        private void UpdatePlcStatus()
        {
            if (IsDisposed || lblPlcStatus == null) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(UpdatePlcStatus));
                return;
            }

            string tipText;
            if (_plc.IsConnected)
            {
                if (_plc.HasMasterConnected)
                {
                    lblPlcStatus.ForeColor = Color.FromArgb(46, 158, 107);   // 绿：主站已连入
                    tipText = $"PLC 主站已连入（{_plc.IpLabel}），通讯正常";
                }
                else
                {
                    lblPlcStatus.ForeColor = Color.FromArgb(240, 173, 78);   // 黄：监听就绪、等待主站
                    tipText = $"从站监听就绪，等待 PLC 主站连入 {_plc.IpLabel}\n检查：PLC 主站程序是否运行、是否指向本机 502 端口";
                }
            }
            else
            {
                lblPlcStatus.ForeColor = Color.FromArgb(229, 72, 77);        // 红：监听失败
                tipText = $"PLC 从站监听未就绪（{_plc.IpLabel}）\n检查：端口占用 / 绑定 IP / 防火墙放行 502";
            }
            _plcTip = _plcTip ?? new ToolTip();
            _plcTip.SetToolTip(lblPlcStatus, tipText);
        }

        /// <summary>
        /// 刷新标题栏右上角"● 扫码枪"状态灯颜色（V1.12.6，颜色显示逻辑与 PLC/相机灯完全一致）：
        ///   文本固定"● 扫码枪"，只切颜色——已连接=绿(46,158,107)、未连接/断开=红(229,72,77)，
        ///   与 UpdateDeviceStatus（PLC/相机灯统一上色）同色值；
        ///   连接失败同样触发变红（V1.12.6 起 ScannerTcpService.TryConnect 失败也触发
        ///   ConnectionChanged(false)，对齐 PLC/相机"连不上就红"，此前扫码枪一直连不上时灯不变化）。
        /// 【多台聚合规则】对齐相机 ≥3 台的聚合语义：**只要有一台"启用"的扫码枪未连接就变红**，
        /// 全部启用扫码枪都已连接才变绿；禁用（Enabled=false）不参与判定；
        /// **没有任何启用的扫码枪时隐藏本灯（V2.15.11 去灰）**——没有枪就没有状态可表示，
        /// 灯直接不显示（Visible=false 不占 Dock 空间），绝不拿灰色冒充"无设备"。
        /// 【数据源】_scanners[i] 与 _config.Scanners[i] 下标一一对应（BuildServices 按配置
        /// 顺序创建实例，绝不跳过），"启用与否"以配置为准——因为 Enabled=false 的实例 Open()
        /// 直接返回 false 不建连，IsOpen 恒 false，若不加过滤会误报红灯。
        /// 【线程】事件来自扫码枪工作线程，统一 BeginInvoke 回 UI 线程。
        /// </summary>
        private void RefreshScannerStatus()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(RefreshScannerStatus));
                return;
            }

            var configs = _config.Scanners ?? new List<ScanConfig>();
            bool connected = true; // 先假设全部已连接
            bool anyEnabled = false;
            for (int i = 0; i < _scanners.Count; i++)
            {
                bool enabled = i < configs.Count && configs[i].Enabled;
                if (!enabled) continue; // 禁用的扫码枪不参与聚合判定
                anyEnabled = true;
                if (!_scanners[i].IsOpen) { connected = false; break; } // 任一启用未连接 → 红
            }
            if (!anyEnabled)
            {
                // 没有启用的扫码枪：隐藏灯（无设备不显示，勿用灰色/其它颜色冒充状态）
                lblScannerStatus.Visible = false;
                return;
            }
            lblScannerStatus.Visible = true;

            lblScannerStatus.ForeColor = connected ? Color.FromArgb(46, 158, 107) // 绿=已连接
                                                    : Color.FromArgb(229, 72, 77);  // 红=未连接
        }

        /// <summary>
        /// 一次检测完成：在界面线程刷新对应窗口图片+OK/NG徽标，并更新统计。
        /// 事件可能从工作线程抛出，统一 Invoke 回界面线程。
        ///
        /// 【V2.13.2 显示提速，两层配合，图片"到窗口"不再滞后】
        ///   ① 协调器（ProductionCoordinator.DoCameraShot）在 FTP 模式 jpeg 一到位就**提前从源文件
        ///      加载内存缩略图**塞进 WindowData.PreviewImage 随事件带过来——显示不等"jpeg+iv4p
        ///      归档复制 + 删 FTP 源"全部完成（iv4p 复制可能因文件在写而 400ms×3 重试，是旧链路最大
        ///      的隐性延迟）；UI 收到直接赋值，不做任何磁盘 IO。
        ///   ② 若 PreviewImage 为 null（非 FTP 取图 / 提前加载失败 / 源文件半截）——回退：后台
        ///      Task 读盘+解码+降采样（LoadThumbnailSafe）完成后把小图带回 UI 赋值。解码/缩放开销
        ///      完全移出界面线程（较旧版"UI 线程全尺寸解码"已不卡界面）。
        ///   计数/标题等轻量更新与图片加载分开投递（图片加载不得拖慢写回 PLC 结果的协调器线程）。
        /// </summary>
        private void OnInspectionFinished(WindowData data, int windowIndex)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                // ① 计数更新立刻回 UI（纯状态刷新，即刻反映到标题栏）
                BeginInvoke(new Action<WindowData>(UpdateCountsTitle), data);

                if (data.PreviewImage != null)
                {
                    // 协调器已提前加载好的内存缩略图：直接转交 UI（无磁盘 IO，最快路径）
                    BeginInvoke(new Action<WindowData, int, Image>(ApplyResultImage), data, windowIndex, data.PreviewImage);
                    return;
                }

                // ② 回退路径：图片读盘/解码/降采样放后台 Task，完成后小图回 UI 赋值。
                //    【V2.14.49 半截文件防丢图】协调器预览图提前加载失败（jpeg 半截）时回退到这里，
                //    但 FTP 源文件归档后立即被删、回退大概率救不回——**真正补救由协调器归档后后台
                //    补发（OnDisplayImageAvailable）负责**：它读完整归档副本、可靠且不阻塞节拍。
                //    这里的 200ms 重试只是"删源前文件恰好写完"的快速路径，救不回也无妨（补发兜底）。
                string path = data.ImagePath;
                Task.Factory.StartNew(() =>
                {
                    Image thumb = (!string.IsNullOrEmpty(path) && File.Exists(path))
                        ? ProductionCoordinator.LoadThumbnailSafe(path)
                        : null;
                    if (thumb == null && !string.IsNullOrEmpty(path))
                    {
                        // 源 jpeg 可能半截/正在写：短等后重试一次。LoadThumbnailSafe 内部对
                        // 文件不存在/占用/解码失败一律容错返回 null，文件已被删则自然拿到 null。
                        System.Threading.Thread.Sleep(200);
                        thumb = ProductionCoordinator.LoadThumbnailSafe(path);
                    }
                    if (IsDisposed)
                    {
                        // 窗体已关：无窗口可显示，立即释放缩略图防 GDI+ 句柄泄漏
                        thumb?.Dispose();
                        return;
                    }
                    if (thumb == null)
                    {
                        // 【V3.0.5 现场根因修复：拿不到图时绝不能投递 null】
                        // ApplyResultImage 收到的 thumb 为 null 时会执行 SetImage(null)（清成深灰空态）。
                        // 本回退 Task 首次解码失败会 Sleep(200) 再试一次，而协调器的"归档后补发"Task
                        // 在归档完成时立刻读【完整归档副本】，通常 50~150ms 就把图显示出来了——
                        // 这个晚到的 null 会把刚显示好的图又清掉，现场表现就是"该窗口没有图"，
                        // 且全程不写任何日志（2026-12-14 17:58 窗口1 无图即此因：预图解半截 → 补发成功
                        // → 200ms 后的回退 null 覆盖）。拿不到图就静默返回：有图保持、没图维持空态，
                        // 由补发路径或下一拍负责显示。
                        return;
                    }
                    try
                    {
                        BeginInvoke(new Action<WindowData, int, Image>(ApplyResultImage), data, windowIndex, thumb);
                    }
                    catch
                    {
                        // 关窗竞态：BeginInvoke 抛异常（句柄已销毁等），原地释放缩略图防泄漏
                        thumb?.Dispose();
                    }
                });
                return;
            }

            // 罕见：直接在 UI 线程调用（测试/harness 直连）：优先用事件带的内存图，否则同步缩略图。
            // V3.0.5：同步缩略图也拿不到（null）时**不清空窗口**——与回退分支同一原则：
            // 没图就不动画面（有补发路径兜底），绝不把已显示的图替换成空态。
            UpdateCountsTitle(data);
            Image img = data.PreviewImage
                ?? (!string.IsNullOrEmpty(data.ImagePath) && File.Exists(data.ImagePath)
                    ? ProductionCoordinator.LoadThumbnailSafe(data.ImagePath)
                    : null);
            if (img != null) ApplyResultImage(data, windowIndex, img);
        }

        /// <summary>
        /// 检测计数+标题栏刷新（V2.13.2 拆出）：只做轻量 UI 状态更新，供检测完成事件
        /// 的 UI 回调使用（图片刷新见 ApplyResultImage，两者独立分工，计数不依赖图片加载结果）。
        /// </summary>
        private void UpdateCountsTitle(WindowData data)
        {
            if (IsDisposed) return;
            _total++;
            if (data.IsOk) _ok++; else _ng++;
            RefreshTitle();
        }

        /// <summary>
        /// 把后台加载好的缩略图赋给对应窗口（V2.13.2 拆出，UI 线程执行）：
        /// 按窗口编号查字典（禁用的窗口不建控件，事件异常路径直接忽略）；
        /// 窗口已消失（禁用/切型号重建）时不落控件、原地 Dispose 缩略图，防句柄泄漏。
        ///
        /// 【V3.0.5 旧拍晚到守卫】同一窗口若已经显示过更大的检测序号（`_windowShownSeq`），
        /// 本拍是迟到的旧图，直接丢弃——补发是后台 Task，可能比下一拍的显示更晚到达，
        /// 没有这道守卫就会"旧图盖新图"。只有真正落到控件时才记录序号（窗口不存在不算显示）。
        /// </summary>
        private void ApplyResultImage(WindowData data, int windowIndex, Image thumb)
        {
            if (IsDisposed) { thumb?.Dispose(); return; }
            if (_windowShownSeq.TryGetValue(windowIndex, out int shownSeq) && data.SeqNo < shownSeq)
            {
                thumb?.Dispose();   // 旧拍晚到：不覆盖新图（缩略图所有权在本方法，必须释放）
                return;
            }
            if (_windowControls.TryGetValue(windowIndex, out var w))
            {
                _windowShownSeq[windowIndex] = data.SeqNo;
                w.SetImage(thumb);
                w.SetOkNgStatus(data.IsOk);
            }
            else
            {
                thumb?.Dispose(); // 窗口已重建：释放刚加载的缩略图，防句柄泄漏
            }
        }

        /// <summary>
        /// 图片"迟到补发"（V2.14.49）：协调器预览图提前加载失败（jpeg 半截）时，归档完成后在后台
        /// 读完整归档副本解码并补发本事件。只更新对应窗口图片与徽标、【不重复计数】——计数已在
        /// OnInspectionFinished 处理过，本事件只补图片。thumb 由协调器后台线程创建、经 BeginInvoke
        /// 转交 UI 线程后赋给窗口（SetImage 内部先 Dispose 旧图再接管新图）；窗口已消失（禁用/切型号
        /// 重建）时原地 Dispose 防句柄泄漏。收到时窗口可能已显示过回退图，覆盖赋值幂等无害。
        /// 【V3.0.5 加 seqNo】与 ApplyResultImage 同一套"旧拍晚到"守卫（见 `_windowShownSeq` 注释），
        /// 避免上一件的补发图盖住下一件同窗口的新图。
        /// </summary>
        private void OnDisplayImageAvailable(int windowIndex, Image thumb, bool isOk, int seqNo)
        {
            if (IsDisposed) { thumb?.Dispose(); return; }
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<int, Image, bool, int>(OnDisplayImageAvailable), windowIndex, thumb, isOk, seqNo); }
                catch { thumb?.Dispose(); }   // 关窗竞态：句柄已销毁，原地释放
                return;
            }
            if (_windowShownSeq.TryGetValue(windowIndex, out int shownSeq) && seqNo < shownSeq)
            {
                thumb?.Dispose();   // 旧拍晚到：不覆盖新图
                return;
            }
            if (_windowControls.TryGetValue(windowIndex, out var w))
            {
                _windowShownSeq[windowIndex] = seqNo;
                w.SetImage(thumb);
                w.SetOkNgStatus(isOk);
            }
            else
            {
                thumb?.Dispose();   // 窗口已重建：释放补发的缩略图，防句柄泄漏
            }
        }

        /// <summary>
        /// 流程状态文本刷新（工作线程抛出，需回 UI 线程）。
        /// 每次流程状态更新都恢复默认深蓝灰色文字——型号切换成功的"绿色提示"只在切换成功
        /// 的瞬间显示，随后流程推进（如"等待PLC主站到位"）会恢复常规颜色。
        /// 【V3.1.1】走 <see cref="WriteStatusBar"/> 统一入口：授权无效时红色告警独占状态栏，
        /// 不会被这里的流程状态文案冲掉（现场要一直看得见"设备连不上"是授权原因）。
        /// </summary>
        private void OnStateChanged(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action<string>(OnStateChanged), text); return; }
            // 恢复默认文字色（V2.16.2 起跟随主题，深色下不再写死深蓝灰）
            WriteStatusBar(I18n.T("状态", "Status") + ": " + text, AppTheme.TextPrimary);
        }
        /// <summary>刷新标题栏统计与产品型号（型号由下拉框自持显示，无需在这里刷）。</summary>
        private void RefreshTitle()
        {
            lblTotal.Text = I18n.T("总数", "Total") + ": " + _total;
            lblOk.Text = "OK: " + _ok;
            lblNg.Text = "NG: " + _ng;
        }

        /// <summary>
        /// 主界面全量语言刷新（V2.15.0 国际化）：切换语言后重设所有静态/动态 UI 文本并重排标题栏。
        /// 调用时机：① 构造末尾（按配置语言初始化）；② I18n.LanguageChanged 事件（切语言实时生效）；
        /// ③ ApplyRuntimeConfig 热更末尾（重建后控件文本复位）。仅 UI 线程调用。
        /// 运行时文本（计数/状态栏）也在这里重取；协调器状态经 CurrentStateUiText 取当前语言文案。
        /// </summary>
        private void ApplyLanguage()
        {
            if (IsDisposed) return;

            // ① 标题栏静态文本（OK/NG/PLC 等专有名词不翻译，保持现场习惯）
            lblProductPrefix.Text = I18n.T(
                string.IsNullOrWhiteSpace(_config.Display.ProductModelPrefix) ? "产品型号" : _config.Display.ProductModelPrefix,
                "Model") + ":";
            lblSerialTitle.Text = I18n.T("序列号:", "Serial:");
            // V3.0.10：未受理码的"未受理"前缀随语言刷新（已受理/正常码保持纯码文本）。
            // 注意用 UI 线程保存的 _lastUnacceptedCode 重拼——未受理码不再写协调器 LatestSerialNumber。
            if (_serialUnaccepted && lblSerial != null)
                lblSerial.Text = UnacceptedSerialPrefix() + _lastUnacceptedCode;
            // 登录按钮（V2.18.16）：文本随会话状态——未登录"登录"，已登录显示账号名（过长截断）。
            // 单独抽方法：切语言、登录成功、退出登录三处都要刷，避免三处各写一遍。
            // 【V2.18.64】图标按钮不再显示文字，改用 ToolTip 文案表达账号与角色；
            // 【V2.18.66】已登录时按钮右侧显示等级文字（开发者/管理员/操作员）且与图标同色；
            // 【V2.18.67】不再画右下角绿点——等级文字已足够表达身份。
            // （方法内部处理，名字仍叫 State 以对齐语义）。
            RefreshLoginButtonState();
            _loginTip = _loginTip ?? new ToolTip();
            _loginTip.SetToolTip(btnLogin, LoginButtonTipText());
            // 设置按钮（V2.17.0 引入为「选项」，V2.18.16 更名「设置」；V2.18.64 改齿轮图标钮）：
            // 下拉含系统配置/软件调试/语言/主题/数据报表/软件授权。下拉项文本每次打开现拼
            // （见 ShowAboutMenu），切语言/切主题都不用同步菜单文字。
            // 图标按钮没有文字，语义全部走悬停提示——写全"里面有什么"，否则操作员不认识齿轮。
            _aboutTip = _aboutTip ?? new ToolTip();
            _aboutTip.SetToolTip(btnAbout, I18n.T(
                "设置：系统配置 / 软件调试（仅开发者） / 语言 / 主题 / 数据报表 / 软件授权",
                "Settings: Config / Debug (dev only) / Language / Theme / Report / Activation"));
            btnManualSerial.Text = I18n.T("人工补录", "Manual");
            // 结算本件按钮（V2.18.12 从选项下拉移出）：文本必须装得下 88px 宽按钮
            // （英文 "Settle piece" 实测约 63px）；悬停提示写明"点击即生效、无确认"。
            btnSettlePiece.Text = I18n.T("结算本件", "Settle piece");
            _settleTip = _settleTip ?? new ToolTip();
            _settleTip.SetToolTip(btnSettlePiece, I18n.T(
                "按已检测点位结算本件并发送 MES（点击即生效，无确认）",
                "Settle the current piece with the points received so far and send to MES (no confirmation)"));
            lblScannerStatus.Text = I18n.T("● 扫码枪", "● Scanner");
            // V2.16.5 品牌更名：中文界面标题"光阑视界"、英文界面"IrisVision"
            // （exe 文件名 IrisVision.exe 与程序集名保持不变，只改显示名）。
            this.Text = I18n.T("光阑视界", "IrisVision");
            // V2.18.64：自绘标题栏的软件名同步（那里不跟 Form.Text 自动取，是固定 Title）。
            if (_appTitleBar != null) _appTitleBar.Title = I18n.T("光阑视界", "IrisVision");
            if (_serialTip != null)
                _serialTip.SetToolTip(btnManualSerial, I18n.T("手动输入/修改当前序列号", "Enter / modify current serial number"));

            // ② 相机灯文本（≤2 台独立灯 / ≥3 台下拉列表）
            if (_lblCamStatuses != null)
                for (int i = 0; i < _lblCamStatuses.Length; i++)
                    if (_lblCamStatuses[i] != null)
                    {
                        // V2.15.15：重设文本同样要限长（此前语言切换/热更用未截断的 CamDisplayName
                        // 覆盖，把创建时的截断名顶回完整名，"截短没生效"的根因）；ToolTip 同语言刷新。
                        _lblCamStatuses[i].Text = $"● {TruncateIndicatorText(CamDisplayName(i), 10)}";
                        _camTip = _camTip ?? new ToolTip();
                        _camTip.SetToolTip(_lblCamStatuses[i], CamLightTipText(i));
                    }

            // ③ 计数与状态栏（运行时文本）
            RefreshTitle();
            RefreshCameraAggregateStatus(); // ≥3台下拉：重建项文本（含语言）+ 排序 + 悬停明细 + 宽度
            if (_coordinator != null)
            {
                string st = _coordinator.CurrentStateUiText;
                if (!string.IsNullOrEmpty(st))
                {
                    // V2.16.2 跟随主题；V3.1.1 走统一写入口（授权无效时红字独占状态栏）。
                    WriteStatusBar(I18n.T("状态", "Status") + ": " + st, AppTheme.TextPrimary);
                }
            }

            // ④ 窗口矩阵各格的悬停提示（双击放大/还原）
            foreach (var w in _windowControls.Values)
                try { w?.ApplyLanguage(); } catch { }

            // ⑤ PLC 灯悬停提示（语言变化后重新生成，见 UpdatePlcStatus）
            UpdatePlcStatus();

            // ⑥ V2.15.1 用户要求：切换语言时标题栏控件位置【保持不变】——
            //    不再调 RelayoutTitleBar()（此前英文文案更长会按 PreferredWidth 重排，
            //    导致系统设置/语言/人工补录等按钮与字段位置移动）。
            //    标题栏排布只在窗体 Resize 时重算（见 Resize 事件挂接处）。
        }

        /// <summary>
        /// 主界面全量主题刷新（V2.16.2 深色模式）：按当前 AppTheme 重刷整窗配色。
        /// 调用时机：① 构造末尾（按配置主题初始化）；② AppTheme.ThemeChanged 事件（点主题按钮实时生效）；
        /// ③ ApplyRuntimeConfig 热更末尾（重建后新控件复位）。仅 UI 线程调用。
        /// 通用上色走 AppTheme.ApplyTo（递归整树，语义色自动保留），本方法只补"层级色"：
        /// 通用规则把 Panel/TableLayoutPanel 一律刷成 Surface（白/深灰），而主界面历史底
        /// （窗体/矩阵/滚动宿主）是 Background（淡蓝 240,245,250）、标题栏/状态栏是 TitleBar，
        /// 浅色下必须恢复这两级，否则矩阵会从淡蓝变成纯白、与历史外观不一致。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);

            // 层级色恢复（浅色像素级对齐历史，通用规则覆盖不到这么细）。
            this.BackColor = AppTheme.Background;
            if (pnlTitleBar != null) pnlTitleBar.BackColor = AppTheme.TitleBar;
            if (pnlStatusBar != null) pnlStatusBar.BackColor = AppTheme.TitleBar;
            if (gridCameraWindows != null) gridCameraWindows.BackColor = AppTheme.Background;
            if (pnlWindowScroll != null) pnlWindowScroll.BackColor = AppTheme.Background;
            // ≥3台相机下拉容器：与标题栏同色保持"隐形"（构造时即此策略，见 BuildCameraStatusLights）。
            if (_pnlCamOverview != null && pnlTitleBar != null)
                _pnlCamOverview.BackColor = pnlTitleBar.BackColor;

            // 状态栏默认文字跟随主题（深蓝灰→浅灰）；绿色的"型号切换完成"提示是语义色、保留。
            if (lblStatus != null
                && lblStatus.ForeColor.ToArgb() == Color.FromArgb(52, 73, 94).ToArgb())
                lblStatus.ForeColor = AppTheme.TextPrimary;

            // 各显示窗口跟随主题（空态卡底/编号标签，图片与徽标不动）。
            foreach (var w in _windowControls.Values)
                try { w?.ApplyTheme(); } catch { }

            // V2.18.13：换肤后重建圆角 Region（Region 按尺寸+形状建，
            // 主题切换不换尺寸，但重刷一遍保证与新配色一致、无遗漏）。
            ApplyTitleBarRound();

            // V2.18.64：自绘标题栏（渐变底/标题墨色/系统三钮墨色）与两个图标按钮一起换肤。
            // 顺序放在最后：AppTheme.ApplyTo 会把控件树刷一遍，这里再按标题栏语义覆盖回去。
            ApplyAppTitleBarTheme();
        }

        /// <summary>
        /// 配置保存后的热生效入口（V1.6.0，免重启）：停掉旧服务层，用新配置全量重建。
        /// 服务连接是惰性的（EnsureConnected 才建连），重建后由后台心跳/到位轮询按新 IP 自动重连，
        /// 等效于"按新配置断开重连"；界面（标题栏字段/相机灯/OK-NG 色块、窗口矩阵）同步按新配置重建。
        ///
        /// 【线程安全】本方法在 UI 线程执行，但只做"停服务/建对象/摆控件"，不发任何网络请求，
        /// 不违反"UI 线程禁网络 IO"铁律；真正的连接动作发生在后台心跳线程。
        /// 各服务 Dispose 均有"限时抢锁 + 锁外强断网"兜底，即使后台连接任务正忙也不会阻塞界面。
        ///
        /// 【为什么全量重建而非局部热更】PLC/相机寄存器、FTP 目录、窗口行列、相机台数等配置
        /// 相互牵连（coordinator 持有相机列表与窗口总数、ImageStore 持有 FTP 监听），局部替换易留
        /// 旧引用；全量重建逻辑简单且不易出错，副作用仅是"保存后设备短暂断连、几秒内自动连回"，
        /// 对现场可接受。
        /// </summary>
        private void ApplyRuntimeConfig()
        {
            // ① 保留下一个流程要用的状态（新 coordinator 实例会重建，这些状态属于主窗体）
            string serial = _coordinator?.LatestSerialNumber ?? "";

            // ② 停旧服务：关窗顺序同 FormClosing，先停心跳/编排，再断设备
            try { _monitor?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("热更：监控器释放异常 " + ex.Message); }
            try { _coordinator?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("热更：协调器释放异常 " + ex.Message); }
            try { _plc?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("热更：PLC 释放异常 " + ex.Message); }
            // V2.18.0：S7 中转服务随热更重建（BuildServices 用新 s7Relay 段配置 new 新实例），旧实例先释放
            try { _s7Relay?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("热更：S7 中转服务释放异常 " + ex.Message); }
            // V2.18.2：本地报表随热更重建（report 段配置可能改了库路径/保留天数），旧实例先结算并关库
            try { _report?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("热更：本地报表服务释放异常 " + ex.Message); }
            foreach (var sc in _scanners)
            { try { sc?.Dispose(); } catch (Exception ex) { LogHelper.Warn("热更：扫码枪释放异常 " + ex.Message); } }
            foreach (var cam in _cameras ?? new List<KeyenceIV4Camera>())
            { try { cam?.Dispose(); } catch (Exception ex) { LogHelper.Warn("热更：相机释放异常 " + ex.Message); } }
            // V2.13.6：ImageStore 归主窗体所有（协调器不再代关），热更重建前必须显式释放旧的，
            // 否则旧 FileSystemWatcher 会一直监听旧目录（句柄泄漏 + 事件发给已废弃的信号）。
            try { _imageStore?.Dispose(); }
            catch (Exception ex) { LogHelper.Warn("热更：图像存储释放异常 " + ex.Message); }

            // ③ 用新配置重建服务层（BuildServices 内部全部读取 _config 的最新值）
            BuildServices();
            _coordinator.LatestSerialNumber = serial;

            // ④ 重建界面与重新订阅：标题栏（相机灯/色块）→ 型号下拉候选刷新 → 窗口矩阵 → 运行时事件 → 启动流程
            InitTitleBarFields();
            InitModelCombo();      // 热更后：按新配置型号/候选刷新标题栏下拉
            BuildWindowGrid();
            SubscribeRuntimeEvents();
            _coordinator.Start();
            RelayoutTitleBar();
            RefreshTitle();
            ApplyLanguage();   // V2.15.0 国际化：热更后按新语言统一刷新界面文本
            ApplyTheme();      // V2.16.2 深色模式：热更重建后新控件按当前主题上色

            LogHelper.Info("配置已保存并热生效（服务层已按新配置重建）");
        }

        /// <summary>
        /// 【设置 ▾】菜单：语言切换（V2.15.1 起独立按钮，V2.17.0 收进菜单，V2.18.16 随按钮更名）。
        /// 点击直接切换中/英文，立即热生效（I18n.Language 触发 LanguageChanged →
        /// ApplyLanguage 全量刷新）并写盘持久化。
        /// </summary>
        private void ToggleLanguage()
        {
            _config.Language = (I18n.Language == "en-US") ? "zh-CN" : "en-US";
            I18n.Language = _config.Language;
            // V2.15.2：写盘失败不弹未处理异常——语言切换已即时生效（内存 + 界面），
            // 落盘只影响"重启后是否保持"，失败仅记日志 + 双语提示，绝不中断操作。
            // （ConfigStore.Save 内部 catch 后 throw，必须在这里兜住。）
            try { ConfigStore.Save(_config); }
            catch (Exception ex)
            {
                LogHelper.Warn("语言切换：配置写盘失败（重启后可能恢复原语言）" + ex.Message);
                MessageBox.Show(
                    I18n.T("界面语言已切换，但配置保存失败，重启后可能恢复原语言。",
                           "Language switched, but saving config failed; it may revert after restart."),
                    I18n.T("提示", "Notice"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// 【设置 ▾】菜单：主题切换（V2.16.2 起独立按钮，V2.17.0 收进菜单，V2.18.16 随按钮更名）。
        /// 点击直接切换深/浅色，立即热生效（AppTheme.Theme 触发 ThemeChanged → ApplyTheme
        /// 全量重刷）并写盘持久化。写盘失败处理与语言切换同策略。
        /// </summary>
        private void ToggleTheme()
        {
            _config.Theme = AppTheme.IsDark ? AppTheme.Light : AppTheme.Dark;
            AppTheme.Theme = _config.Theme;
            try { ConfigStore.Save(_config); }
            catch (Exception ex)
            {
                LogHelper.Warn("主题切换：配置写盘失败（重启后可能恢复原主题）" + ex.Message);
                MessageBox.Show(
                    I18n.T("界面主题已切换，但配置保存失败，重启后可能恢复原主题。",
                           "Theme switched, but saving config failed; it may revert after restart."),
                    I18n.T("提示", "Notice"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// 点【设置】按钮 → 在按钮下方弹出下拉（V2.17.0 引入；V2.17.1 起改真按钮列表；
        /// V2.18.16 更名【设置】并收拢"系统配置"；V2.18.19 按账号权限动态出项）。
        /// <para><b>菜单项（按显示顺序）</b>：系统配置〔权限 ≥ admin〕/ 软件调试〔仅开发者〕/
        /// 语言 / 主题 / 数据报表 / 软件授权。文本每次打开现拼——只显示"目标名"，点一下去哪一目了然
        /// （对照 AgingTestSystem"关于"下拉：文字永远表示下一次去哪）。选项宽恒＝按钮宽（88），
        /// 文本必须短到装得下，加长前先跑 AboutProbe harness 看裁字。</para>
        /// <para><b>【系统配置】的显示规则（V2.18.19，用户明确要求）</b>：
        /// 账号权限 ≥ admin（普通账号 user / 开发者 dev）且会话有效时才出现；操作员/未登录/会话过期
        /// 不出现（请先用标题栏【登录】按钮登录）。旧行为 <c>DisplayConfig.ShowSettingsButton=false</c>
        /// 时整项不出现（现场想藏配置入口）；软件授权不可用时该项显示但置灰
        /// （_menuSettingsEnabled，见 RefreshActivationPermissionState）——
        /// 但【软件授权】入口永不置灰，否则进不去授权=死锁。</para>
        /// <para><b>【软件调试】的显示规则（V2.18.19）</b>：只认角色=开发者（dev），不看登录校验开关
        /// （关闭校验时开发者手动登录 dev 也应有入口）；点击进入开发者模式窗体（原"开发者点系统配置
        /// 直进"的入口独立出来；系统配置项现在对 dev 也一律打开 SettingsForm）。</para>
        /// <para>【V2.18.12】原【结算本件】已移到标题栏常驻；【V2.18.16】原常驻【系统设置】
        /// 收进本菜单并更名【系统配置】，标题栏原位置改为【登录】按钮。</para>
        /// </summary>
        private void ShowAboutMenu()
        {
            if (IsDisposed || btnAbout == null) return;
            string langText = (I18n.Language == "en-US") ? "中文" : "English";
            string themeText = AppTheme.IsDark
                ? I18n.T("浅色", "Light")
                : I18n.T("深色", "Dark");
            string licenseText = I18n.T("软件授权", "Activation");
            string reportText = I18n.T("数据报表", "Report");
            string configText = I18n.T("系统配置", "Configure");
            string debugText = I18n.T("软件调试", "Debug");
            // 菜单项用 DropdownMenuItem 组装（文本/可用性/点击动作一一对应，顺序=显示顺序），
            // 由 Controls\DropdownMenu 统一弹出（V2.18.24：白卡片 + 文字行 + 悬停高亮，
            // 取代旧版"一列蓝色胶囊按钮"——用户实拍反馈那样太丑）。
            var items = new List<DropdownMenuItem>();
            // ① 系统配置（V2.18.16 收进菜单；V2.18.19 起按权限决定是否出现）：
            //    - 未启用登录校验（security.adminEnabled=false）→ 按旧行为直接开放；
            //    - 已启用 → 必须已登录且会话未超时，角色为普通账号或开发者（≥ admin）；
            //    - 授权门禁 _menuSettingsEnabled 为 false（未激活/到期）时显示但置灰。
            bool hasPermissionSection = false;
            if (_config.Display.ShowSettingsButton && HasSystemConfigPermission())
            {
                items.Add(DropdownMenuItem.Action(configText, OpenSettings, _menuSettingsEnabled));
                hasPermissionSection = true;
            }
            // ② 软件调试（V2.18.19）：只认角色=开发者（不看登录校验开关——关闭校验时
            //    开发者手动登录 dev 也应有调试入口）；点击进开发者模式窗体
            //    （账号管理 / 相机扫码枪 PLC 通讯验证 / Siemens S7 测试页）。
            if (HasDeveloperToolsPermission())
            {
                items.Add(DropdownMenuItem.Action(debugText, OpenDeveloperMode));
                hasPermissionSection = true;
            }
            // 权限区与"外观区"之间画分隔线（只有前面真出现过权限项才画，
            // 否则未登录时菜单顶部会凭空多一条线）。
            if (hasPermissionSection) items.Add(DropdownMenuItem.Separator());
            // ③ 语言（点一下切到另一种语言）
            // ④ 主题（点一下切到另一种主题）
            items.Add(DropdownMenuItem.Action(langText, ToggleLanguage));
            items.Add(DropdownMenuItem.Action(themeText, ToggleTheme));
            // ⑤ 数据报表 ⑥ 软件授权（永不置灰，见方法注释）——功能区分组展示
            items.Add(DropdownMenuItem.Separator());
            items.Add(DropdownMenuItem.Action(reportText, OpenReport));
            items.Add(DropdownMenuItem.Action(licenseText, OpenActivation));
            DropdownMenu.Show(btnAbout, items);
        }

        // ────────────── 菜单项权限判定（V2.18.19）──────────────
        // 【为什么独立成 static 纯函数】"哪个账号该看到哪个菜单项"是业务规则，
        // 回归用例（TestRunner）要能直接测边界，不允许把判断散落在 ShowAboutMenu/点击处理两处；
        // 实例方法只负责取"当前会话 + 是否启用登录校验"两个入参。

        /// <summary>
        /// 【系统配置】菜单项可见性纯函数（V2.18.19，public 供回归用例直测）。
        /// <para>规则：未启用登录校验（旧配置 adminEnabled=false）→ 一律开放（历史行为）；
        /// 已启用 → 仅普通账号（Admin，含自定义 user 账号）与开发者（Developer）可见；
        /// 操作员（Operator）/未登录（None）→ 不可见（用户要求"权限 ≥ admin 才出现"）。</para>
        /// <para>改规则只改这里，菜单构建与点击处理都读它，禁止另写一套角色比较。</para>
        /// </summary>
        public static bool CanOpenSystemConfig(LoginRole role, bool securityEnabled)
        {
            if (!securityEnabled) return true;
            return role == LoginRole.Admin || role == LoginRole.Developer;
        }

        /// <summary>
        /// 【软件调试】菜单项可见性纯函数（V2.18.19，public 供回归用例直测）。
        /// <para>规则：只认角色 = 开发者（Developer），**不看登录校验开关**。</para>
        /// <para>为什么不像系统配置那样特判 <paramref name="securityEnabled"/>=false：关闭登录校验时
        /// 进系统配置本来就不需要权限，多给一个"调试窗"入口不降低安全性；而现场调试恰恰常在
        /// 关闭校验的环境做——若这里恒 false，开发者点【登录】登进 dev 后仍看不到入口，等于功能缺失。
        /// 未登录时 role=None 自然不出现，故 <paramref name="securityEnabled"/> 参数保留只为与
        /// <see cref="CanOpenSystemConfig"/> 签名对称、将来若需收紧可直接用。</para>
        /// </summary>
        public static bool CanOpenDeveloperTools(LoginRole role, bool securityEnabled)
        {
            return role == LoginRole.Developer;
        }

        /// <summary>当前会话是否具备【系统配置】菜单项权限（取配置开关 + 有效会话后交给纯函数）。</summary>
        private bool HasSystemConfigPermission()
        {
            bool securityEnabled = _config != null && _config.Security != null && _config.Security.AdminEnabled;
            LoginRole role = HasValidSession() ? _currentRole : LoginRole.None;
            return CanOpenSystemConfig(role, securityEnabled);
        }

        /// <summary>当前会话是否具备【软件调试】菜单项权限（取配置开关 + 有效会话后交给纯函数）。</summary>
        private bool HasDeveloperToolsPermission()
        {
            bool securityEnabled = _config != null && _config.Security != null && _config.Security.AdminEnabled;
            LoginRole role = HasValidSession() ? _currentRole : LoginRole.None;
            return CanOpenDeveloperTools(role, securityEnabled);
        }

        /// <summary>
        /// 左下角状态栏的"授权提示"归属判定（V3.1.1，纯函数，public 供回归用例直测）。
        ///
        /// <para><b>为什么要有这个纯函数</b>：状态栏 <c>lblStatus</c> 是**多方共写**的控件——
        /// 协调器流程状态（<c>OnStateChanged</c>）、一次性提示（<c>ShowStatusMessage</c>）、
        /// 授权告警（<c>RefreshActivationPermissionState</c>）都往里写，谁最后写谁生效。
        /// V3.0.25 起的"未激活→已停止与现场设备通讯"红字是**一次性写入**的：
        /// 写进去之后没有任何人负责擦除，而协调器的 <c>SetState</c> 对相同状态不重复发
        /// （见 ProductionCoordinator.SetState 的"相同状态不重复发"），
        /// 于是未激活期间流程状态被冻结在旧值 → 红字永远留在屏上；
        /// 激活成功后 <c>RefreshActivationPermissionState</c> 的**放行分支什么都不做**
        /// （只写了 <c>_menuSettingsEnabled</c>）→ 红字也不被擦掉，
        /// 现场表现就是"激活成功但左下角红字还在，重启软件才正常"。</para>
        ///
        /// <para><b>规则</b>：授权告警是**状态**不是文案——只要授权无效，它就占住状态栏；
        /// 授权一旦放行，状态栏必须立刻交还给流程状态（协调器下一拍就会写回正常文案）。
        /// 本函数只回答"此刻授权提示该不该占住状态栏"，不碰任何控件。</para>
        ///
        /// <para><b>怎么改</b>：判定口径只许 LicenseRuntime.IsAllowed / Refresh，
        /// 不要在这里自己读 ini 或复刻状态机。</para>
        /// </summary>
        /// <param name="licenseAllowed">授权是否放行（= <c>LicenseRuntime.IsAllowed</c> 同一口径）。</param>
        /// <returns>true = 授权无效，红色告警应继续占住状态栏。</returns>
        public static bool AuthorizationHintOwnsStatusBar(bool licenseAllowed)
        {
            return !licenseAllowed;
        }

        /// <summary>
        /// 标题栏【结算本件】按钮（V2.18.5 首次加入【选项】下拉，V2.18.12 移到标题栏常驻）：
        /// 操作员手动强制结算当前件的 S7/MES 汇总。
        ///
        /// 【什么时候用】整件结算的正常判据是"本件应检点位全部到齐"（S7RelayService 内部判断），
        /// 正常生产会自动结算、无需干预。现场测试常只拍几个点位就要把结果传给 MES，也用它；
        /// 另有异常场景：
        ///   - 相机故障/断线，该点位反复失败（失败点位按 NG 计入，但若请求根本没到就不会有记录）；
        ///   - PLC 梯形图漏发某点位；
        ///   - 产线提前收工，最后一件拍了一半就不再拍。
        ///
        /// 【语义】按"已攒到的点位结果"结算（任一 NG 则整件 NG），缺点位写进日志便于追溯；
        /// 结算后本批定稿，后续再到点位不再计入（要重测请重新扫码，走"同 SN 重做"）。
        ///
        /// 【V2.18.12 起不弹任何对话框】现场测试是高频率操作，原来"确认框 + 结果框"两次弹窗
        /// 太烦；改为点击立即结算，结果（哪件 SN、几个点位、OK/NG）只进左下状态栏 + 日志：
        /// 绿=已结算、红=未启用/异常、常规色=没有可结算的数据 / 本件已因 NG 提前结算（V3.0.18）。
        /// </summary>
        private void SettleCurrentPiece()
        {
            if (_s7Relay == null || _config.S7Relay == null || !_config.S7Relay.Enabled)
            {
                ShowStatusMessage(I18n.T(
                    "S7 中转未启用（s7Relay.enabled=false），没有可结算的数据。",
                    "S7 relay is disabled; there is nothing to settle."),
                    Color.FromArgb(229, 72, 77));
                return;
            }

            bool settled;
            S7RelayService.PieceSettleInfo info = null;
            try
            {
                settled = _s7Relay.ForceSettleCurrentPiece(
                    "操作员从主界面标题栏【结算本件】按钮手动结算", out info);
            }
            catch (Exception ex)
            {
                LogHelper.Warn("S7 中转手动结算异常：" + ex.Message);
                ShowStatusMessage(I18n.T("结算失败：", "Settle failed: ") + ex.Message,
                    Color.FromArgb(229, 72, 77));
                return;
            }

            if (!settled || info == null)
            {
                // V3.0.18：NG 早发（V3.0.17）已把本件提前结算 → ForceSettleCurrentPiece 返回 false 是正常行为
                // （本批已定稿、无需再手动结算，契约不改）。旧文案笼统写"没有可结算数据/已结算过"，
                // 操作员会误以为数据丢了或按钮坏了；这里按 S7 服务的标志给出准确提示。
                if (_s7Relay.IsNgEarlySettled)
                {
                    ShowStatusMessage(I18n.T(
                        "本件已因 NG 提前结算。",
                        "This piece was already settled early due to NG."),
                        AppTheme.TextPrimary);
                    return;
                }
                ShowStatusMessage(I18n.T(
                    "没有可结算的数据（本件还没检测到任何点位，或已经结算过）。",
                    "Nothing to settle (no points received yet, or the piece is already settled)."),
                    AppTheme.TextPrimary);
                return;
            }

            // 【V3.0.16】手动结算成功 = 本轮结束（S7 侧已定稿入队、后续点位不再计入）：
            // 整件检测完成的自动清 0 只在"所有应检点位全部有结果"时发生；现场测试只拍几个点位、
            // PLC 漏发某点位、相机故障提前收工等情况操作员靠【结算本件】收尾时，整件不会凑满——
            // 这里让协调器登记"清 0 扫码结果 40004"，由轮询线程下一拍执行（与整件完成清 0 同一路径，
            // 带件号守卫防误清新件），避免上一件残留的 1 在下一轮 PLC 写 40001=1 的瞬间被读到
            // （误判扫码完成 → 扫码/下相机点位触发时序错位漏触发）。失败不影响结算本身。
            try { _coordinator?.RequestScanResultClearAfterManualSettle(); }
            catch (Exception ex) { LogHelper.Warn("手动结算后登记清零扫码结果失败（不影响结算）：" + ex.Message); }

            // 摘要文本：SN + 已收/应检点位 + 判定（应检清单未知时只报已收数，不显示 5/0）。
            string resultText = info.Result == 1 ? "OK" : (info.Result == 2 ? "NG" : info.Result.ToString());
            string progressZh = info.ExpectedStations > 0
                ? $"{info.DoneStations}/{info.ExpectedStations} 个点位"
                : $"{info.DoneStations} 个点位（应检清单未知）";
            string progressEn = info.ExpectedStations > 0
                ? $"{info.DoneStations}/{info.ExpectedStations} points"
                : $"{info.DoneStations} points (expected list unknown)";
            ShowStatusMessage(I18n.T(
                $"已结算本件 SN=\"{info.Serial}\"（{progressZh}，判定 {resultText}），MES 将在约 200ms 内取到数据。",
                $"Settled SN=\"{info.Serial}\" ({progressEn}, {resultText}); MES reads it within ~200ms."),
                Color.FromArgb(46, 158, 107));
        }

        /// <summary>
        /// 左下状态栏短提示（V2.18.12，【结算本件】等高频操作用，不弹窗）：
        /// 与 OnStateChanged 同样带"状态: "前缀；颜色传语义色（绿=成功、红=失败/异常，
        /// 常规场景传 AppTheme.TextPrimary）。之后的流程状态更新会自然覆盖本提示，
        /// 不需要额外定时器清理；后台线程误调时自动 BeginInvoke 回 UI 线程。
        /// </summary>
        private void ShowStatusMessage(string text, Color color)
        {
            if (IsDisposed || lblStatus == null) return;
            if (lblStatus.InvokeRequired)
            {
                try { lblStatus.BeginInvoke(new Action<string, Color>(ShowStatusMessage), text, color); }
                catch { /* 关窗竞态：句柄已销毁，丢弃本条提示 */ }
                return;
            }
            lblStatus.ForeColor = color;
            lblStatus.Text = I18n.T("状态", "Status") + ": " + text;
        }

        /// <summary>
        /// 左下角状态栏的**唯一写入口**（V3.1.1 新增）。
        ///
        /// <para><b>为什么要有这一层</b>：状态栏 <c>lblStatus</c> 被多方共用——协调器流程状态
        /// （<c>OnStateChanged</c>）、一次性提示（<c>ShowStatusMessage</c>）、授权告警
        /// （<c>ShowAuthorizationBlockedHint</c>）、语言/主题刷新都在往里写，
        /// 谁最后写谁生效。这导致两个现场可见的毛病：
        /// ① 未激活时的红色"已停止与现场设备通讯"提示**会被后来的流程状态文案冲掉**，
        ///    操作员就看不到"设备连不上"的真实原因；
        /// ② 授权放行后，那句红字**没人负责擦除**（协调器的 SetState 对相同状态不重复发，
        ///    未激活期间流程状态被冻结，没有新状态来覆盖它）→ 激活成功后红字赖在左下角不走
        ///    （现场实报：工控机上激活成功红字还在，重启软件才正常）。</para>
        ///
        /// <para><b>这一层怎么解</b>：把"授权提示"从"一次性文案"改成**常驻状态**——
        /// 只要授权无效，它就独占状态栏（现场必须一直看得见设备连不上的原因）；
        /// 授权一旦放行，状态栏立刻交还给流程状态。
        /// 判定只看 <see cref="AuthorizationHintOwnsStatusBar"/>（纯函数，回归用例直测）。</para>
        /// </summary>
        /// <param name="text">要显示的完整文本（已含"状态: "前缀）。</param>
        /// <param name="color">文字颜色（语义色）。</param>
        private void WriteStatusBar(string text, Color color)
        {
            if (IsDisposed || lblStatus == null) return;
            // 授权无效 → 红色告警独占状态栏，压掉其它文案（现场要看得见真实原因）。
            if (AuthorizationHintOwnsStatusBar(_licenseAllowed))
            {
                text = I18n.T("状态", "Status") + ": " + I18n.T(
                    "未激活：已停止与相机 / PLC / 扫码枪通讯，请从【设置】→【软件授权】激活",
                    "Not activated: device communication stopped. Please activate via Settings -> Activation");
                color = AppTheme.ResolveForeColor(Color.Red);
            }
            lblStatus.ForeColor = color;
            lblStatus.Text = text;
        }

        // 【V2.18.24】旧"一列蓝色胶囊按钮"的下拉实现（ShowDropdownPopup /
        // ComputePopupItemSize / PopupItemVPad）已整体删除，改由
        // Controls\DropdownMenu 统一弹出（白卡片 + 文字行 + 悬停高亮 + 分组分隔线）。
        // 【为什么删】用户实拍反馈旧下拉"很丑"：整列实心蓝块噪音大、没有菜单操作暗示、
        // 宽度被钉死成主按钮宽导致文字拥挤。新实现把"菜单长什么样"收敛到控件一处，
        // 尺寸纯函数见 DropdownMenu.ComputeCardSize（回归用例 ㉒ 已同步）。

        /// <summary>
        /// 【设置 ▾】菜单 → 数据报表（V2.18.2；V2.18.16 随按钮更名）：打开本地报表窗口，按件/点位查检测记录。
        /// 报表服务归主窗体所有，可能因 report.enabled=false 未启动——窗口自身会提示"未启用"，
        /// 这里照样允许打开（现场可借此确认库路径与配置状态），不做任何拦截。
        /// 模态打开（与授权窗一致），报表读取在窗口内的后台线程，不卡主界面。
        /// </summary>
        private void OpenReport()
        {
            if (IsDisposed) return;
            using (var form = new ReportForm(_report))
            {
                KxFrostDialog.ShowDialog(form, this);
            }
        }

        /// <summary>
        /// 【设置 ▾】菜单 → 软件授权（V2.17.0 引入；V2.18.4 换 ECDsa；V2.18.16 随按钮更名）。
        /// 激活无需任何权限，人人可开（未激活被置灰的是【系统配置】菜单项，本入口与【设置】按钮永不置灰，
        /// 否则进不去授权=死锁）。激活成功后重算一次状态并即时解灰，不用重启。
        /// </summary>
        private void OpenActivation()
        {
            if (IsDisposed) return;
            bool activated;
            using (var form = new ActivationForm())
            {
                KxFrostDialog.ShowDialog(form, this);
                activated = form.ActivatedSuccessfully;
            }
            if (!activated) return;
            RefreshActivationPermissionState();
        }

        /// <summary>
        /// 重算授权状态并按结果解灰/置灰【设置】→【系统配置】入口（授权状态的唯一落点）。
        /// <para>做什么：调 <see cref="LicenseRuntime.Refresh"/>（库内验签/产品隔离/指纹/
        /// 挑战/到期/回拨水位全链重算），允许生产就解灰，否则置灰。</para>
        /// <para>为什么这么写：只认重算结论、不认弹窗标记——用户打开激活窗看看就关、
        /// 输错码关闭，都不会误解灰；过期后补码或试用换永久，都能即时生效。</para>
        /// <para>怎么改：判定口径只许 LicenseRuntime.IsAllowed / Refresh，不要在这里
        /// 自己读 ini 或复刻状态机（旧 RunHash 判定已随 V2.18.4 整体删除）。</para>
        /// </summary>
        private void RefreshActivationPermissionState()
        {
            try
            {
                if (IsDisposed || Disposing) return;
                bool allowed = LicenseRuntime.Refresh();
                _licenseAllowed = allowed;   // V3.1.1：缓存结论供状态栏高频写入点读取
                _menuSettingsEnabled = allowed;   // V2.18.16：置灰落点从常驻按钮改为"系统配置"菜单项
                // 【V3.0.25】未激活 → 与现场设备的通讯已被停止（相机 / 汇川 PLC / S7-300 / 扫码枪）。
                // 启动后给状态栏留一条明确提示：**不弹窗**（开机时不打扰操作员），
                // 但一定要让现场看得见"设备连不上"是授权原因，而不是设备/网络坏了。
                if (AuthorizationHintOwnsStatusBar(allowed))
                {
                    ShowAuthorizationBlockedHint();
                }
                else
                {
                    // 【V3.1.1 修】授权已放行：把左下角状态栏交还流程状态，红字即刻消失。
                    // 【为什么原来红字擦不掉】红字是"一次性写入"的文案，写进去后没人负责擦除；
                    // 而协调器流程状态在未激活期间被冻结（SetState 对相同状态不重复发），
                    // 没有新状态来覆盖它 → 激活成功后红字赖在屏上（现场实报：工控机上
                    // 激活成功红字还在，重启软件才正常）。这里主动用协调器当前状态写回去。
                    RestoreFlowStateToStatusBar();
                }
            }
            catch { /* 重查永不拖垮主窗 */ }
        }

        /// <summary>
        /// 写入"未激活→已停止与现场设备通讯"的红色状态栏告警（V3.1.1；唯一落点）。
        ///
        /// <para><b>为什么单独成方法</b>：这句话原本在两处各写一份
        /// （启动同步 <c>RefreshActivationPermissionState</c> + 每小时巡检 <c>LicenseTimer_Tick</c>），
        /// 两份文案日后必然漂移（现场曾因口径不一致被误判）。现统一到这一处。</para>
        /// </summary>
        private void ShowAuthorizationBlockedHint()
        {
            // 走统一写入口：未激活时红字独占状态栏（后续任何文案都盖不掉它）。
            WriteStatusBar(
                I18n.T("状态", "Status") + ": " + I18n.T(
                    "未激活：已停止与相机 / PLC / 扫码枪通讯，请从【设置】→【软件授权】激活",
                    "Not activated: device communication stopped. Please activate via Settings -> Activation"),
                AppTheme.ResolveForeColor(Color.Red));
        }

        /// <summary>
        /// 把左下角状态栏还原成协调器的当前流程状态（V3.1.1；授权放行后清掉残留红字用）。
        ///
        /// <para><b>为什么需要它</b>：红字是一次性写入的文案，授权放行时若只"不再写红字"，
        /// 屏上那份红字并不会自己消失（没人擦它）。协调器的 SetState 对相同状态不重复发，
        /// 所以指望"下一拍自然覆盖"在某些时刻不成立（协调器状态冻结在旧值）。
        /// 这里主动用协调器当前状态把状态栏写回去，红字即刻消失。</para>
        ///
        /// <para><b>为什么不用 ShowStatusMessage</b>：它会加上"状态: "前缀，
        /// 而这里要写回的本来就是带前缀的流程状态文案（OnStateChanged 的格式），
        /// 重复加前缀会变成"状态: 状态: …"。</para>
        /// </summary>
        private void RestoreFlowStateToStatusBar()
        {
            if (IsDisposed || lblStatus == null) return;
            string flow = _coordinator != null ? _coordinator.CurrentStateUiText : null;
            if (string.IsNullOrEmpty(flow)) return;   // 协调器还没有任何状态：保持现状，等它自己推
            // 走统一写入口：此刻授权已放行 → 正常流程状态文案，红字即刻被替换掉。
            WriteStatusBar(I18n.T("状态", "Status") + ": " + flow, AppTheme.TextPrimary);
        }

        /// <summary>
        /// 授权巡检（V2.17.0 引入，1 小时一次；V2.18.4 判定源换 ECDsa LicenseGate）。
        /// 先 Refresh 重算全链（验签/产品隔离/指纹/挑战/到期/回拨水位），再按
        /// IsProductionAllowed 置灰或解灰【系统配置】菜单项；不可用时弹窗提醒一次。
        /// 【V3.0.25 授权管控增强：口径反转】未激活时不再只是"置灰一个菜单项、检测照跑"——
        /// 现在会**停止与现场设备（汇川 PLC / 基恩士相机 / S7-300 中转 / 扫码枪）的通讯**，
        /// 未激活期间上位机不向现场发任何报文。现场升级前务必确认设备已激活，
        /// 否则升级后会直接停产（详见 CHANGELOG V3.0.25「现场影响」）。
        /// 【设置】按钮与【软件授权】菜单项**永不置灰**（否则进不去授权窗口 = 死锁）。
        /// Forms.Timer 在 UI 线程触发，可直接操作控件/弹窗，无需 Invoke。
        /// </summary>
        private void LicenseTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (IsDisposed || Disposing) return;
                bool allowed = LicenseRuntime.Refresh();
                _licenseAllowed = allowed;   // V3.1.1：缓存结论供状态栏高频写入点读取
                _menuSettingsEnabled = allowed;   // V2.18.16：落点改为"系统配置"菜单项
                if (allowed) return;

                // 【V3.0.25】未激活 → 现场设备通讯已被停止：状态栏留一条明确提示
                //（操作员第一眼能看出"设备连不上"是授权原因，不是设备坏了）。
                // 文案与启动同步路径共用同一处（V3.1.1：避免两处各写一份、日后漂移）。
                ShowAuthorizationBlockedHint();

                string reason = LicenseRuntime.LastReason;
                string detail = string.IsNullOrEmpty(reason) ? "" : ("\n" + reason);
                MessageBox.Show(
                    I18n.T(
                        "软件授权不可用：**已停止与现场设备（相机 / PLC / 扫码枪）的通讯**，产线无法生产。\n" +
                        "请从主界面【设置】→【软件授权】完成激活，激活后会自动恢复通讯、无需重启软件。\n" +
                        "如需现场支持请联系厂商。" + detail,
                        "Software license unavailable: communication with field devices (camera / PLC / scanner) " +
                        "has been STOPPED, so the line cannot run.\n" +
                        "Please activate via Settings -> Activation; communication resumes automatically, no restart needed.\n" +
                        "Contact the vendor for on-site support." + detail),
                    I18n.T("软件授权", "Software Activation"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { /* 巡检永不拖垮主窗 */ }
        }

        /// <summary>
        /// 打开【设置】→【系统配置】（V2.18.16 从标题栏常驻按钮收进菜单；V2.18.19 权限口径收紧）。
        /// <para><b>会话判定</b>：① <c>SecurityConfig.AdminEnabled=false</c> → 直接开放（旧版行为）；
        /// ② 已有登录会话且未超时 → 按当前角色做权限校验后进配置窗体；
        /// ③ 否则弹 LoginForm 登录。</para>
        /// <para><b>为什么菜单项已按权限出现、这里还要判</b>：菜单弹出后到点击之间可能发生
        /// "会话刚好超时/切换账号"，此处再走一遍登录+角色校验，避免用过期会话绕过权限。</para>
        /// <para><b>界面去向（V2.18.19 用户明确要求）</b>：菜单一点"系统配置"就直接弹
        /// 系统配置窗体 SettingsForm——普通账号（Admin/user）与开发者（Developer）一视同仁，
        /// 不再因 dev 身份跳去开发者模式；操作员（Operator）提示无权限。
        /// 开发者专属的调试入口独立为【设置】→【软件调试】（见 OpenDeveloperMode）。</para>
        /// <para>未激活置灰说明：未激活/试用到期/指纹不符时授权巡检把"系统配置"菜单项置灰
        /// （_menuSettingsEnabled=false）；【设置】入口与【软件授权】永不置灰（否则进不去授权=死锁）。
        /// <b>【V3.0.25 口径反转】</b>未激活时不再只是"置灰一个菜单项" —— 现在会
        /// <b>停止与现场设备（相机 / 汇川 PLC / S7-300 / 扫码枪）的通讯</b>，产线无法生产。</para>
        /// </summary>
        private void OpenSettings()
        {
            // ① 未启用登录校验：直接开放（等同旧版 SecurityConfig.AdminEnabled=false）
            if (_config == null || _config.Security == null || !_config.Security.AdminEnabled)
            {
                OpenSettingsCore(LoginRole.Admin);
                return;
            }

            // ② 已有有效会话：直接按当前角色分流（不再重复弹登录框）
            if (HasValidSession())
            {
                OpenSettingsCore(_currentRole);
                return;
            }

            // ③ 无会话/会话超时：弹登录框（传整个 _config：LoginForm 里还能改密码）
            using (var login = new LoginForm(_config))
            {
                if (KxFrostDialog.ShowDialog(login, this) != DialogResult.OK)
                    return; // 取消/连续失败：不进任何界面
                SetUserSession(login.UserName, login.Role);
                OpenSettingsCore(login.Role);
            }
        }

        /// <summary>
        /// 按角色打开系统配置（OpenSettings 通过会话校验后调用，不再做登录判定）。
        /// <para>Admin（普通账号）/ Developer（开发者）→ SettingsForm（保存后热更）；
        /// 其他（Operator / None）→ 只提示无权限。</para>
        /// <para>V2.18.19：开发者不再从本入口进开发者模式窗体——调试入口独立为
        /// 【设置】→【软件调试】（见 OpenDeveloperMode），保证"点系统配置就是配置弹窗"。</para>
        /// </summary>
        private void OpenSettingsCore(LoginRole role)
        {
            if (IsDisposed) return;

            // 操作员/未登录：不开放配置写权限（操作员仅标识身份；None 是防御兜底）。
            // 判据复用公开纯函数（CanOpenSystemConfig），与菜单项可见性同一套规则。
            if (!CanOpenSystemConfig(role, true))
            {
                MessageBox.Show(I18n.T(
                    "当前账号没有系统配置权限（需要普通账号或开发者账号）。\n如需修改配置，请用相应账号登录。",
                    "The current account has no permission to change the configuration (a user or developer account is required).\nSign in with an appropriate account to modify settings."),
                    I18n.T("权限不足", "Permission denied"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 普通账号 + 开发者统一进系统配置窗体。
            // V2.10.1：把主窗体标题栏型号下拉的"当前选中值"传给设置窗体，作为它的"当前型号"快照。
            // 不传 _config.ProductModel 的原因：标题栏下拉在配置型号为空时会默认选第一个候选，
            // 但 _config.ProductModel 仍是空，设置页直接读配置会得到空型号。
            using (var dlg = new SettingsForm(_config, cmbModel.SelectedItem?.ToString()))
            {
                if (KxFrostDialog.ShowDialog(dlg, this) != DialogResult.OK) return;
                ConfigStore.Save(_config);
                ApplyRuntimeConfig();   // 保存即生效：停旧服务、按新配置重建服务层与界面
                // V2.14.3：保存后静默热更，不再弹"配置已保存并即时生效"提示
                // （现场操作时弹窗打断刷新观察；界面矩阵/标题栏/状态自行刷新即可感知，成败看日志）。
            }
        }

        /// <summary>
        /// 打开【设置】→【软件调试】（V2.18.19，仅开发者账号可见/可进）：
        /// 进入开发者模式窗体 DeveloperModeForm（账号管理 / 相机扫码枪 PLC 通讯验证 /
        /// 西门子 S7 测试页）。
        /// <para><b>红线（沿用 V1.12.0 起约定）</b>：复用主窗体传入的 _plc / _cameras /
        /// _scanners / _imageStore / _s7Relay 实例，绝不新建 TcpClient/串口/连接；
        /// 窗体除账号管理外不产生配置改动，关闭后不触发保存/热更。</para>
        /// <para><b>再校验一次权限</b>：菜单条目创建后到点击之间可能发生会话超时或切换账号，
        /// 这里只认"已登录且角色=Developer"（与 CanOpenDeveloperTools 同一判据，
        /// 禁止另写一套角色比较；该纯函数不看登录校验开关，原因见其注释）。</para>
        /// </summary>
        private void OpenDeveloperMode()
        {
            if (IsDisposed) return;
            bool securityEnabled = _config != null && _config.Security != null && _config.Security.AdminEnabled;
            if (!CanOpenDeveloperTools(HasValidSession() ? _currentRole : LoginRole.None, securityEnabled))
            {
                MessageBox.Show(I18n.T(
                    "软件调试仅开发者（dev）账号可用。\n请用开发者账号登录后再试。",
                    "Debug tools are available to developer (dev) accounts only.\nSign in with a developer account and try again."),
                    I18n.T("权限不足", "Permission denied"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var test = new DeveloperModeForm(_plc, _cameras, _scanners, _config.Scanners,
                _imageStore, _config.Cameras, _coordinator?.LatestSerialNumber ?? "", _config, _s7Relay))
                KxFrostDialog.ShowDialog(test, this);
        }

        // ────────────── 登录会话（V2.18.16 正式用户系统）──────────────

        /// <summary>
        /// 当前会话是否有效：已登录 + 未超时。
        /// <para>超时分钟数取 <see cref="Models.SecurityConfig.SessionTimeoutMinutes"/>：
        /// ≤0 表示本次运行内不过期；默认 30 分钟。超时后点【系统配置】会重新弹登录框，
        /// 但标题栏仍显示上次账号名——那只是"最近登录的人"，不代表还有权限
        /// （刷新文本见 <see cref="RefreshLoginButtonText"/>，会话失效不定时主动清，
        /// 避免用户填一半配置时标题栏突然变回"登录"）。</para>
        /// </summary>
        private bool HasValidSession()
        {
            if (_currentRole == LoginRole.None || string.IsNullOrEmpty(_currentUser)) return false;
            int minutes = _config != null && _config.Security != null
                ? _config.Security.SessionTimeoutMinutes
                : SessionPolicy.DefaultTimeoutMinutes;
            // 时间比较收口到 SessionPolicy（纯函数，回归用例直测边界）：
            // ≤0=不过期、从未登录=过期、时钟回拨=不踢人。
            return !SessionPolicy.IsExpired(_lastAuthUtc, minutes, DateTime.UtcNow);
        }

        /// <summary>记录登录成功（写会话字段 + 刷新标题栏按钮文本/提示）。</summary>
        private void SetUserSession(string user, LoginRole role)
        {
            _currentUser = (user ?? "").Trim();
            _currentRole = role;
            _lastAuthUtc = DateTime.UtcNow;
            RefreshLoginButtonState();
            if (_loginTip != null) _loginTip.SetToolTip(btnLogin, LoginButtonTipText());
        }

        /// <summary>退出登录（点登录按钮下拉的【退出登录】）：清会话字段并刷新按钮文本。</summary>
        private void ClearUserSession()
        {
            _currentUser = "";
            _currentRole = LoginRole.None;
            _lastAuthUtc = DateTime.MinValue;
            RefreshLoginButtonState();
            if (_loginTip != null) _loginTip.SetToolTip(btnLogin, LoginButtonTipText());
            LogHelper.Info("已退出登录");
        }

        /// <summary>
        /// 刷新登录图标按钮的状态（V2.18.16 的 RefreshLoginButtonText；V2.18.64 改图标按钮后更名）。
        /// <para><b>为什么不再显示文字</b>：按钮已改成 28×28 的圆形人像图标（用户要求
        /// "改为 icon 按钮"），没有地方放账号名。状态改用两件事表达：
        /// ① 右侧显示角色等级文字，且<b>图标本体与文字同色</b>（V2.18.66，库 V1.10.0）；
        /// ② 悬停 ToolTip 写全"当前账号 + 角色 + 可切换/退出"
        /// （文案见 <see cref="LoginButtonTipText"/>，三处刷新共用）。</para>
        /// <para><b>V2.18.67 起不再画右下角绿点</b>（用户实拍要求删除）：人像右侧的等级文字
        /// 已经把"已登录 + 什么身份"说清楚了，再挂一个圆点属于重复表达，也与图标本身的
        /// 右下圆弧抢视线。库的 <c>BadgeVisible</c> 能力保留，只是本工程不再打开。</para>
        /// </summary>
        private void RefreshLoginButtonState()
        {
            if (btnLogin == null) return;
            bool signed = !(_currentRole == LoginRole.None || string.IsNullOrEmpty(_currentUser));

            // V2.18.66：已登录时在圆形人像右侧显示"角色等级"文字，并按权限档着色
            // （开发者=橙 / 管理员=蓝 / 操作员=灰，具体色值见 ApplyLoginRoleTextColor）。
            // 未登录 = 关闭该模式；库保证关闭时绘制与 V2.18.65 逐像素一致（只有人像图标）。
            btnLogin.ShowRoleText = signed;
            btnLogin.RoleText = signed ? LoginRoleTextOf(_currentRole) : null;
            btnLogin.RoleTone = LoginRoleToneOf(_currentRole);
            ApplyLoginRoleTextColor();

            // Text 不参与绘制（图标按钮），但保留给无障碍/自动化测试读。
            btnLogin.Text = signed ? _currentUser : I18n.T("登录", "Login");
            btnLogin.AccessibleName = signed
                ? I18n.T("当前账号：", "Signed in as ") + _currentUser
                : I18n.T("登录", "Login");
            btnLogin.Invalidate();

            // 角色文字宽窄随角色/语言变化 → 必须让标题栏重排（HostArea 只按 Width 累计）。
            // 本方法在切语言、登录、退出登录、构造初始化四处都会被调，重排放在这里最省事。
            LayoutAppTitleBarHostItems();
        }

        /// <summary>
        /// 角色等级文字（V2.18.66）：与 RFIDPostPro 同口径，中文/英文随 I18n 切换。
        /// <para>Admin 档在本工程里是"普通账号（含 admin 与自定义账号，可进系统配置）"，
        /// 对操作员展示成"管理员"更直观（与 RFIDPostPro 的 Admin=管理员 对齐）。</para>
        /// </summary>
        private static string LoginRoleTextOf(LoginRole role)
        {
            switch (role)
            {
                case LoginRole.Developer: return I18n.T("开发者", "Developer");
                case LoginRole.Admin: return I18n.T("管理员", "Administrator");
                case LoginRole.Operator: return I18n.T("操作员", "Operator");
                default: return "";
            }
        }

        /// <summary>
        /// 角色等级 → 库语义色档（V2.18.66）：
        /// 开发者=Warn 橙 / 管理员=Info 蓝 / 其余=Muted 灰（与 RFIDPostPro 分级一致）。
        /// </summary>
        private static KxRoleTone LoginRoleToneOf(LoginRole role)
        {
            switch (role)
            {
                case LoginRole.Developer: return KxRoleTone.Warn;
                case LoginRole.Admin: return KxRoleTone.Info;
                default: return KxRoleTone.Muted;
            }
        }

        /// <summary>
        /// 登录按钮角色文字颜色（V2.18.66）：按当前语义档 + 深浅主题取 AppTheme 里可读的一档。
        /// <para><b>为什么不直接用库 Token</b>：kaleidoscope 是靛青/青薄荷主题、本工程是品牌蓝，
        /// 两套色板放同一根标题栏上会出现"两种蓝"。这里显式覆盖，库仍保留"档位→默认色"的兜底
        /// （宿主不设 RoleTextColor 时也能用）。</para>
        /// <para><b>图标同步</b>：库的 <c>RoleGlyphColor</c> 默认跟随 <c>RoleTextColor</c>，
        /// 所以这里只设一次文字色，圆标里的人像图标会一起变色（用户实拍要求
        /// "Icon 的颜色也要同步变化"）；切角色档 / 切深浅主题都会走到本方法。</para>
        /// </summary>
        private void ApplyLoginRoleTextColor()
        {
            if (btnLogin == null) return;
            bool dark = AppTheme.IsDark;
            switch (btnLogin.RoleTone)
            {
                case KxRoleTone.Warn:
                    // 橙：浅色栏用深橙（217,119,6）保证对比度；深色栏提亮到 245,158,11。
                    btnLogin.RoleTextColor = dark
                        ? Color.FromArgb(245, 158, 11)
                        : Color.FromArgb(217, 119, 6);
                    break;
                case KxRoleTone.Info:
                    // 蓝：品牌蓝在深浅两色栏上都够亮，深色栏略提亮一档避免"发闷"。
                    btnLogin.RoleTextColor = dark
                        ? Color.FromArgb(100, 180, 235)
                        : AppTheme.PrimaryBlue;
                    break;
                default:
                    // 灰：用正文次级色（浅=100,100,100 / 深=170,170,170），比纯灰更贴主题。
                    btnLogin.RoleTextColor = AppTheme.TextSecondary;
                    break;
            }
        }

        /// <summary>登录按钮悬停提示：未登录=提示点它登录；已登录=账号+角色+可切换/退出。</summary>
        private string LoginButtonTipText()
        {
            if (_currentRole == LoginRole.None || string.IsNullOrEmpty(_currentUser))
                return I18n.T("点击登录账号", "Click to sign in");
            return I18n.T(
                "当前账号：" + _currentUser + "（" + LoginRoleTextOf(_currentRole) + "）\n点击切换账号或退出登录",
                "Signed in as " + _currentUser + " (" + LoginRoleTextOf(_currentRole) + ")\nClick to switch account or sign out");
        }

        /// <summary>
        /// 点【登录】按钮（V2.18.16）：
        /// <para>未登录/会话超时 → 直接弹登录框；已登录 → 弹小菜单（切换账号 / 用户管理[仅开发者] / 退出登录）。</para>
        /// <para>为什么已登录还要给菜单：现场换班需要换账号，直接点登录框重新登录最自然；
        /// "用户管理"只在开发者登录后出现（普通账号看不到账号维护入口）。</para>
        /// </summary>
        private void ShowLoginMenu()
        {
            if (IsDisposed || btnLogin == null) return;

            // 未登录 / 会话超时：直接登录（不弹菜单——此时"退出登录"没有意义）
            if (!HasValidSession())
            {
                PromptLogin();
                return;
            }

            // 菜单项同样走 Controls\DropdownMenu（V2.18.24）——与【设置 ▾】同一套
            // 白卡片 + 文字行外观；卡片按最长文本自适应，英文也不再需要人为缩写。
            var items = new List<DropdownMenuItem>();
            items.Add(DropdownMenuItem.Action(I18n.T("切换账号", "Switch account"), PromptLogin));
            if (_currentRole == LoginRole.Developer)
                items.Add(DropdownMenuItem.Action(I18n.T("用户管理", "Users"), OpenUserManager));
            items.Add(DropdownMenuItem.Action(I18n.T("退出登录", "Log out"), ClearUserSession));
            DropdownMenu.Show(btnLogin, items);
        }

        /// <summary>
        /// 弹登录框并记录会话（V2.18.16）。登录成功只更新标题栏账号状态 + 状态栏提示，
        /// 不自动打开任何界面——用户点【设置】→【系统配置】时才按角色分流，
        /// 避免"只想换个账号"却被开发者模式窗体糊一脸。
        /// </summary>
        private void PromptLogin()
        {
            if (IsDisposed) return;
            using (var login = new LoginForm(_config))
            {
                if (KxFrostDialog.ShowDialog(login, this) != DialogResult.OK) return;
                SetUserSession(login.UserName, login.Role);
                LogHelper.Info($"主界面登录：{login.UserName}（角色={login.Role}）");
                ShowStatusMessage(I18n.T(
                    "已登录：" + login.UserName,
                    "Signed in: " + login.UserName),
                    Color.FromArgb(46, 158, 107));
            }
        }

        /// <summary>
        /// 打开用户管理窗体（V2.18.16，仅开发者角色可见入口）。
        /// <para>账号表落盘在 Config/Users.ini，与 appconfig.json 分离——加人/改密不会被
        /// "恢复默认配置"冲掉。窗体内部校验"开发者账号"再执行写操作（双保险：入口已限制，
        /// 但窗体会被其它地方复用时也不会越权）。</para>
        /// </summary>
        private void OpenUserManager()
        {
            if (IsDisposed) return;
            if (_currentRole != LoginRole.Developer)
            {
                MessageBox.Show(I18n.T("只有开发者账号可以管理用户。", "Only developer accounts can manage users."),
                    I18n.T("权限不足", "Permission denied"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var form = new UserManagerForm(_currentUser))
            {
                KxFrostDialog.ShowDialog(form, this);
            }
        }
    }
}