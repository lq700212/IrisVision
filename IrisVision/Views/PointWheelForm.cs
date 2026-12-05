// =========================================================================
// PointWheelForm：窗口点位编辑弹窗（V2.18.37 新增；V2.18.38 改"白色裸表盘"；
//                  V2.18.39 去白底改"截屏假透明"；
//                  V2.18.40 全屏毛玻璃遮罩 + 转盘/按钮实底 + 关闭钮移到右上）
//
// 【干什么】
//   双击 WindowPointForm 的格子后弹出，用来改"这个窗口拍哪台相机的哪个点位、
//   拍之前切到哪个程序号"。业务规则与原弹窗完全一致（相机 / 点位 1~9999 /
//   程序号【不切换】+0~127 / 新建点位 / 点位冲突交换 / 程序号归属点位）。
//
// 【V2.18.40 外观 = 全屏毛玻璃遮罩 + 中央表盘（改布局/背景先读）】
//   窗体不是 560×560 小窗，而是**覆盖整个屏幕的无边框窗口**（Bounds=鼠标所在
//   屏幕、TopMost），整块屏幕都被一层"截屏模糊 + 磨砂色"盖住（模态遮罩感）；
//   表盘与悬浮控件固定在屏幕中央的 560×560 内容区里：
//
//   ╔═══════════════════════════════════════════════════════════════╗
//   ║  全屏窗口（无边框 + TopMost）：背景 = 整屏截屏的毛玻璃模糊版   ║
//   ║  底下界面（设置窗/主界面/任务栏）糊成磨砂玻璃：看得见结构、读不出字 ║
//   ║                                                               ║
//   ║                    ╭──────────────╮    ✕                      ║
//   ║                    │ 上相机  下相机 │  右上关闭钮             ║
//   ║                   ╰──────────────╯                            ║
//   ║                ╭──────────────────╮                           ║
//   ║               ╱   外环·点位号      ╲                          ║
//   ║              │   ╭──────────────╮  │  400×400 双环转盘（实底盘面）
//   ║              │   │   11         │  │  · 拖/滚/点/方向键        ║
//   ║              │   │ 上相机·P009  │  │  · 真惯性 + 摩擦 + 吸附   ║
//   ║              │   ╰──────────────╯  │  · 点中心数字手输         ║
//   ║               ╲                    ╱                          ║
//   ║                ╰──────────────────╯                           ║
//   ║       [手输点位]        提示文字          (✓)                 ║
//   ╚═══════════════════════════════════════════════════════════════╝
//
//   ⚠ 用户明确要求（V2.18.39~V2.18.40 三轮）："不要弹窗框，就一个裸表盘"
//   + "背景不要透明、做成毛玻璃模糊" + "要全屏毛玻璃模糊"——所以：
//   ① 窗体 = **全屏无边框窗口**（不是小窗、没有标题栏/卡片/按钮条）；
//   ② 背景 = **整屏截屏的毛玻璃模糊版**（全屏都被糊掉，不是只有弹窗那块）；
//   ③ 表盘 / 按钮 = 实底盘面（WheelDial 自绘、悬浮控件各自画底），浮在屏幕中央；
//   ④ 内容区固定 560×560 屏幕居中：表盘 (80,80,400,400) + 四角悬浮控件，
//      控件坐标 = ContentPoint(原坐标) = _ox/_oy + 原坐标（_ox/_oy = 居中偏移）。
//
// 【V2.18.40 背景实现（毛玻璃，改背景先读）】
//   ① 构造里 Opacity=0（窗口不可见），Bounds=鼠标所在屏幕，TopMost=true；
//   ② OnShown 里 CaptureBackdrop()：库内 KxFrost 一步完成
//      "整屏截屏 → 缩到 1/2 + 盒式模糊 2 轮（半径 3）+ 叠磨砂色
//      （浅色偏白 α90 / 深色深蓝黑 α100）→ 双三次预放大回全屏尺寸"，
//      产出的全屏缓存图存进 _backdrop；
//   ③ OnPaintBackground 直接 DrawImageUnscaled 贴这张全屏缓存图——每帧零插值
//      开销（表盘 60fps 自绘时父窗体背景可能被频繁重绘，绝不能每帧再放大）；
//   ④ 为什么不用系统毛玻璃 API（DwmEnableBlurBehindWindow /
//      SetWindowCompositionAttribute）：前者 Win8 起退化为无模糊，后者未文档化、
//      Win11 掉帧、对全屏 TopMost 窗口不稳定；截屏 + 自算模糊跨 Win7/10/11
//      稳定、零依赖（通用实现已沉淀到 kaleidoscope 库
//      `Kaleidoscope.UI/WinForms/KxFrost.cs`，别的项目可直接复用）；
//   ⑤ 为什么不用 TransparencyKey：它按像素键控透明，空白处**鼠标点击会穿透**
//      到下层窗口；截屏方案窗口仍是完整矩形，事件/抗锯齿都正常；
//   ⑥ 截图失败（远程桌面/权限）自动退回纯白底，功能不受影响。
//
// 【V2.18.40 拖动已删除（用户实机反馈没生效）】
//   曾尝试"按住转盘空白/按钮/窗体空白拖动整个弹窗"（DragMoveHelper +
//   WM_NCLBUTTONDOWN），实机验证无效，用户要求删掉、弹窗固定不动。
//   **不要再加回拖动相关代码**：全屏遮罩本来就由系统居中铺满，不需要挪位置。
//
// 【业务边界（改之前先读）】
//   ① 本窗**只负责选值**，不写任何配置：确定后由 WindowPointForm.EditWindowPoint
//      继续走原有 SetProgramNo / ApplyPointTableChange / 交换 / 禁用状态迁移逻辑。
//   ② 点位号允许输入候选之外的号（=新建点位），与原 NumericUpDown 行为一致；
//      输入后转盘外环临时追加该项，取消弹窗即随窗体一起丢弃。
//   ③ 程序号候选固定【不切换】+0~127；点位切换时自动带出该点位已配的程序号
//      （查询走 WindowPointForm.ResolveProgramNo，编辑副本优先）。
//   ④ 动态提示（新建 / 未分配 / 在别的窗口将交换 / 本窗口当前点位）由宿主的
//      stationInfoProvider 实时算，本窗不重复实现业务判定。
//
// 【绘制红线】
//   ① **全屏无边框矩形窗口**（Bounds=鼠标所在屏幕、TopMost、不设 Region）——
//      旧版 560×560 圆形裸表盘的圆裁切已按用户要求改成全屏遮罩，别再加回来；
//   ② 背景 = **全屏毛玻璃缓存图**（CaptureBackdrop 预放大到 ClientSize，
//      OnPaintBackground 直接 Unscaled 贴）；**转盘/按钮自身必须实底**——
//      盘底由 WheelDial 画、按钮由各自控件画，不要再让它们透背景；
//   ③ 字体在构造时创建、Dispose 时释放；不逐帧 new；
//   ④ 关闭动画（淡出）期间禁用按钮，避免连点重复设置 DialogResult；
//   ⑤ 悬浮确定按钮是自绘圆形（蓝底 + 白色对勾 + 悬停光晕），关闭钮是自绘
//      实底圆钮 + ✕（V2.18.40 由透明改实底，位置在内容区右上角）；
//      都不用文字字形，避免 U+2713/U+2715 在部分雅黑版本缺字形（同 KxCloseButton 红线）。
//
// 【线程】UI 线程构造与 ShowDialog；不涉及任何 IO。
// =========================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using IrisVision.Controls;
using IrisVision.Utils;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Views
{
    /// <summary>点位在"窗口↔点位"里的占用状态（宿主实时算，弹窗只负责显示）。</summary>
    public enum PointWheelStationKind
    {
        /// <summary>该相机在当前型号下没有这个点位 → 确定后新建。</summary>
        New,
        /// <summary>点位存在但没分配给任何窗口。</summary>
        Unassigned,
        /// <summary>点位已被别的窗口占用 → 确定后两窗口交换。</summary>
        InOtherWindow,
        /// <summary>就是本窗口当前的点位。</summary>
        Current
    }

    /// <summary>点位状态 + 提示所需的附加信息。</summary>
    public sealed class PointWheelStationInfo
    {
        public PointWheelStationKind Kind { get; private set; }

        /// <summary>占用该点位的窗口下标（0 起）；-1=无。</summary>
        public int OtherWindowIndex { get; private set; }

        /// <summary>本窗口当前点位的显示文案（Kind=Current 时用）。</summary>
        public string CurrentText { get; private set; }

        public PointWheelStationInfo(PointWheelStationKind kind, int otherWindowIndex, string currentText)
        {
            Kind = kind;
            OtherWindowIndex = otherWindowIndex;
            CurrentText = currentText ?? "";
        }
    }

    /// <summary>弹窗需要的单台相机数据（只读快照，不引用配置对象）。</summary>
    public sealed class PointWheelCamera
    {
        /// <summary>相机在 WindowPointForm._cameras 里的下标。</summary>
        public int Index;

        /// <summary>相机真编号（CameraId，0=未填由行序兜底）。</summary>
        public int CameraId;

        /// <summary>显示名。</summary>
        public string Name = "";

        /// <summary>该相机在当前型号下已有点位号（升序）。</summary>
        public List<int> Stations = new List<int>();
    }

    /// <summary>
    /// 窗口点位编辑弹窗（V2.18.40：全屏毛玻璃遮罩 + 中央双环表盘）。
    /// </summary>
    public sealed class PointWheelForm : Form
    {
        // ── 布局常量（固定像素；窗体 AutoScaleMode=None，见构造） ──
        // 内容区 560×560 在**整个屏幕**居中（_ox/_oy = 居中偏移，见构造）；
        // 表盘 400×400 居中，四个悬浮控件贴内容区四角。窗体本身是全屏遮罩。
        private const int W = 560;
        private const int H = 560;
        private const int WheelX = 80;
        private const int WheelY = 80;
        private const int WheelSize = 400;
        private const int TabY = 30;
        private const int TabH = 36;
        // V2.18.40：关闭钮从左上角(96,96)移到右上角(428,96)——与右下确定钮、
        // 左下【手输点位】形成"右上关闭 / 右下确定"的常规布局（用户实拍要求）。
        private const int CloseX = W - 96 - CloseSize;   // 428
        private const int CloseY = 96;
        private const int CloseSize = 36;
        private const int OkSize = 56;
        private const int OkX = 412;
        private const int OkY = 412;
        private const int ManualX = 72;
        private const int ManualY = 430;
        private const int ManualW = 96;
        private const int ManualH = 36;
        private const int InfoY = 484;
        private const int InfoH = 46;
        private const int InfoW = 240;

        // ── 内容区在屏幕上的居中偏移（V2.18.40 全屏遮罩）──
        // 构造里按 ClientSize 算好：控件坐标一律 = ContentPoint(原布局常量)。
        // readonly：窗体 Bounds 在构造里定死（无边框、不可缩放、不可拖动）。
        private readonly int _ox;
        private readonly int _oy;

        /// <summary>把内容区坐标（560×560 布局）换算成全屏窗体坐标。</summary>
        private Point ContentPoint(int x, int y)
        {
            return new Point(_ox + x, _oy + y);
        }

        // ── 白色浅色风固定配色（V2.18.38：跟随软件浅色主题，白底深字） ──
        private static readonly Color ColBg = Color.White;
        private static readonly Color ColAccent = Color.FromArgb(52, 152, 219);
        private static readonly Color ColInfoText = Color.FromArgb(74, 96, 118);
        private static readonly Color ColInfoNew = Color.FromArgb(14, 143, 122);      // 青绿 = 新建
        private static readonly Color ColInfoSwap = Color.FromArgb(199, 119, 0);      // 橙 = 将交换
        private static readonly Color ColInfoUnassigned = Color.FromArgb(46, 134, 193); // 蓝 = 未分配
        private static readonly Color ColInfoCurrent = Color.FromArgb(107, 127, 150); // 灰蓝 = 当前

        // ── 数据 ──
        private readonly List<PointWheelCamera> _cameras;
        private readonly Func<int, int, int> _programResolver;
        private readonly Func<int, int, PointWheelStationInfo> _stationInfoProvider;

        private int _cameraIndex;
        private int _stationNo = 1;
        private int _programNo = -1;
        private List<int> _stations = new List<int>();

        private PointWheelStationInfo _info;
        private string _infoText = "";
        private Color _infoAccent = ColInfoUnassigned;

        // ── 控件 ──
        private WheelDial _wheel;
        private readonly List<KxPillButton> _tabs = new List<KxPillButton>();
        private KxPillButton _btnManual;
        private WheelCloseButton _btnClose;   // 自绘透明 ✕（V2.18.39：库 KxCloseButton 会铺白方块）
        private Control _btnCancel;           // 右上 ✕ 的别名（探针/语义用）
        private FloatingOkButton _btnOk;      // 右下悬浮圆形确定
        private TextBox _txtCenter;
        private bool _centerEditing;

        // ── 背景毛玻璃全屏图（V2.18.40）──
        // OnShown 时由库内 KxFrost 一步生成（截屏 → 缩小+模糊+叠磨砂色 →
        // 双三次预放大到 ClientSize）；OnPaintBackground 直接 Unscaled 贴
        //（表盘 60fps 重绘时父窗体背景可能被频繁重绘，不能每帧插值）。
        // 本窗负责释放。
        private Bitmap _backdrop;

        // 观感档位 = 库内 KxFrostOptions 默认值（V2.18.40 真实弹窗四档实拍定档：
        //   整屏截屏 → 缩到 1/2 → 半径 3 的盒式模糊 2 轮 → 叠磨砂色 → 放大回全屏；
        //   2 倍放大 + 2 轮把网格/文字糊开，但保留界面块面轮廓：能看出"底下有窗口、
        //   有行列、有按钮"，读不出文字）。
        // 【定档过程】· 4×5·3 轮 + α150/165 = 整屏纯白/纯黑雾（用户反馈"过于不透明"）；
        //   · 4×5·3 轮 + α90/100 = 几乎没改善（磨砂色与界面底色同色，光降 alpha 没用）；
        //   · 3×4·2 轮 + α110/120 = 能看出轮廓（甜点区）；
        //   · 2×3·2 轮 + α90/100 = **用户选定"更透"档**：结构更清楚、仍读不出文字。
        //   再清（1×1~2 轮 / α<80）就会读到底下文字、干扰转盘读数，别再往下调。
        // 改观感先读库 KxFrost.cs 头注释；这里不另存一套参数，避免宿主与库两处漂移。

        // ── 动画/关闭 ──
        private readonly Timer _fadeTimer;
        private readonly Timer _closeTimer;
        private int _fadeDir;
        private bool _closing;
        private DialogResult _pendingResult = DialogResult.Cancel;

        // ── 字体（构造时建、Dispose 释放） ──
        private readonly Font _fontInfo;
        private readonly Font _fontTab;
        private readonly Font _fontManual;
        private readonly Font _fontCenterEdit;

        // ────────────────────────────────────────────────────────────────────
        // 构造
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 构造弹窗。
        /// </summary>
        /// <param name="windowNo">窗口序号（1 起，仅用于提示语义）。</param>
        /// <param name="modelName">当前型号（提示文案用）。</param>
        /// <param name="cameras">全部相机快照（至少一台）。</param>
        /// <param name="initialCameraId">初始相机真编号。</param>
        /// <param name="initialStationNo">初始点位号（1~9999）。</param>
        /// <param name="programResolver">(cameraId, stationNo) → -1~127 的程序号。</param>
        /// <param name="stationInfoProvider">(cameraId, stationNo) → 点位占用状态。</param>
        public PointWheelForm(
            int windowNo,
            string modelName,
            IList<PointWheelCamera> cameras,
            int initialCameraId,
            int initialStationNo,
            Func<int, int, int> programResolver,
            Func<int, int, PointWheelStationInfo> stationInfoProvider)
        {
            _cameras = new List<PointWheelCamera>();
            if (cameras != null)
            {
                foreach (var c in cameras)
                {
                    if (c == null) continue;
                    if (c.Stations == null) c.Stations = new List<int>();
                    _cameras.Add(c);
                }
            }
            _programResolver = programResolver;
            _stationInfoProvider = stationInfoProvider;

            // 窗体基础属性：**全屏无边框遮罩**（V2.18.40 全屏毛玻璃）+ 不进任务栏 + 双缓冲。
            Text = I18n.T("窗口 " + windowNo + " · " + (modelName ?? ""),
                          "Window " + windowNo + " · " + (modelName ?? ""));
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            KeyPreview = true;
            DoubleBuffered = true;
            // 兜底色：截图失败时 OnPaintBackground 会退回纯白（见该方法）；
            // 正常路径下背景是毛玻璃全屏图（V2.18.40），这个 BackColor 只作兜底与子控件默认色。
            BackColor = ColBg;
            // 固定像素布局：AutoScaleMode=None，避免 125% DPI 下"自绘坐标不缩放、
            // 子控件坐标被缩放"的错位（本窗体所有绘制都用固定像素 + 控件实测尺寸）。
            AutoScaleMode = AutoScaleMode.None;

            // 【V2.18.40 全屏遮罩】覆盖"鼠标所在屏幕"的整个 Bounds：
            // ① 用 Screen.FromPoint(Cursor.Position) 而不是 PrimaryScreen——多显示器时
            //    用户正在哪块屏操作，遮罩就盖哪块（弹窗由该屏上的设置窗体弹出，
            //    鼠标必然在该屏）；
            // ② TopMost：任务栏是置顶窗口，普通全屏窗口盖不住它；模态遮罩必须连
            //    任务栏一起糊掉（关闭窗体即恢复）；
            // ③ 无边框 → Bounds.Size == ClientSize，不会因边框差几个像素。
            var screen = Screen.FromPoint(Cursor.Position);
            StartPosition = FormStartPosition.Manual;
            Bounds = screen.Bounds;
            TopMost = true;

            // 内容区（560×560）在屏幕上居中：所有控件坐标 = _ox/_oy + 原布局常量。
            // 屏幕比内容区小（罕见）时夹到 0，宁可溢出也不出现负坐标。
            _ox = Math.Max(0, (ClientSize.Width - W) / 2);
            _oy = Math.Max(0, (ClientSize.Height - H) / 2);

            Opacity = 0;                         // Shown 时淡入

            _fontInfo = new Font("Microsoft YaHei", 8.8f);
            _fontTab = new Font("Microsoft YaHei", 10f);
            _fontManual = new Font("Microsoft YaHei", 9.5f);
            _fontCenterEdit = new Font("Microsoft YaHei", 20f, FontStyle.Bold);

            BuildControls();
            InitSelection(initialCameraId, initialStationNo);

            _fadeTimer = new Timer();
            _fadeTimer.Interval = 15;
            _fadeTimer.Tick += OnFadeTick;

            _closeTimer = new Timer();
            _closeTimer.Interval = 130;
            _closeTimer.Tick += OnCloseTick;
        }

        // ────────────────────────────────────────────────────────────────────
        // 对外结果
        // ────────────────────────────────────────────────────────────────────

        /// <summary>用户选中的相机真编号。</summary>
        public int SelectedCameraId
        {
            get
            {
                if (_cameraIndex < 0 || _cameraIndex >= _cameras.Count) return 0;
                return _cameras[_cameraIndex].CameraId;
            }
        }

        /// <summary>用户选中的点位号（1~9999）。</summary>
        public int SelectedStationNo
        {
            get { return _stationNo; }
        }

        /// <summary>用户选中的程序号（-1=不切换，0~127=具体程序）。</summary>
        public int SelectedProgramNo
        {
            get { return _programNo; }
        }

        // ────────────────────────────────────────────────────────────────────
        // 控件装配
        // ────────────────────────────────────────────────────────────────────

        private void BuildControls()
        {
            // 右上角悬浮关闭钮（V2.18.40：实底圆钮 + ✕，从左上角移到右上角）：
            // 库内 KxCloseButton 是 Label + OnPaint 铺满整个矩形底色（NormalBackColor），
            // 会露出一块方角白块；Label 在 SupportsTransparentBackColor=false 时
            // 又不能设 Transparent（会抛异常）。自绘版：圆内实底（白/深色）、
            // 圆外四角透出窗体空白，悬停/按下切红色圆底。
            _btnClose = new WheelCloseButton
            {
                GlyphColor = Color.FromArgb(138, 156, 174),
                Location = ContentPoint(CloseX, CloseY),
                Size = new Size(CloseSize, CloseSize),
                AccessibleName = I18n.T("取消", "Cancel")
            };
            _btnClose.Click += (s, e) => CloseWithResult(DialogResult.Cancel);
            Controls.Add(_btnClose);
            _btnCancel = _btnClose;               // 探针/语义别名：右上 ✕ 就是取消

            // 双环转盘（居中，实底盘面由 WheelDial 自己画）
            _wheel = new WheelDial
            {
                Location = ContentPoint(WheelX, WheelY),
                Size = new Size(WheelSize, WheelSize)
            };
            // 程序号 129 项：每 8 项一根主刻度（0/8/…/120），否则会糊成一圈灰饼
            _wheel.InnerRing.MajorEvery = 8;
            _wheel.SelectionChanged += OnWheelSelectionChanged;
            Controls.Add(_wheel);

            // 中心手输框（默认隐藏；点中心大数字或【手输点位】出现）
            _txtCenter = new TextBox
            {
                BorderStyle = BorderStyle.None,
                TextAlign = HorizontalAlignment.Center,
                Font = _fontCenterEdit,
                BackColor = Color.FromArgb(234, 244, 252),
                ForeColor = Color.FromArgb(31, 45, 61),
                MaxLength = 4,
                Visible = false,
                // 单行 TextBox 默认 AutoSize=true，会把宿主给的 160×44 压成"字体高+边框"
                // （实测 36px），中心对齐就偏上 4px——关掉自动高度让 Bounds 精确生效。
                AutoSize = false
            };
            _txtCenter.KeyDown += OnCenterEditKeyDown;
            _txtCenter.LostFocus += (s, e) => { if (_centerEditing) CommitCenterEdit(); };
            Controls.Add(_txtCenter);

            // 相机胶囊 Tab（数量动态，BuildTabs 里建）
            BuildTabs();

            // 右下角悬浮确定按钮（自绘圆形蓝底 + 白色对勾，悬停光晕）
            _btnOk = new FloatingOkButton
            {
                Location = ContentPoint(OkX, OkY),
                Size = new Size(OkSize, OkSize),
                AccessibleName = I18n.T("确定", "OK")
            };
            _btnOk.Click += (s, e) => CloseWithResult(DialogResult.OK);
            Controls.Add(_btnOk);

            // 左下角悬浮【手输点位】（白色底、蓝字描边，不抢表盘视觉）
            _btnManual = new KxPillButton
            {
                Text = I18n.T("手输点位", "Type point"),
                Location = ContentPoint(ManualX, ManualY),
                Size = new Size(ManualW, ManualH),
                Font = _fontManual,
                Accent = ColBg,
                ForeColor = Color.FromArgb(70, 130, 180),
                BorderColor = Color.FromArgb(196, 214, 230),
                BorderWidth = 1,
                AccessibleName = I18n.T("手输点位", "Type point")
            };
            _btnManual.Click += (s, e) => BeginCenterEdit();
            Controls.Add(_btnManual);

            // 点中心圆（数字区域）= 手输：命中测试放在窗体层，转盘自己不知道中心圆
            // 是不是"可编辑"（它只负责画）。这里用 MouseDown 而不是 Click，
            // 因为 Click 会被转盘控件先吃掉（转盘铺满 400×400，中心圆在它内部）。
            _wheel.MouseDown += OnWheelMouseDownForCenterEdit;

            // 【Z-order 红线（V2.18.38 实拍坐实）】WinForms 的 Controls.Add 把新控件
            // 加到 z-order **最底部**——后加的悬浮按钮/手输框会压在 400×400 的转盘
            // 底下（截图上"确定按钮凭空消失"的根因）。所有悬浮控件必须显式置顶。
            _btnClose.BringToFront();
            foreach (var t in _tabs) t.BringToFront();
            _btnManual.BringToFront();
            _btnOk.BringToFront();
            _txtCenter.BringToFront();
        }

        /// <summary>按相机数量建胶囊 Tab（居中、均分宽度、超宽自动压缩）。</summary>
        private void BuildTabs()
        {
            foreach (var t in _tabs)
            {
                Controls.Remove(t);
                t.Dispose();
            }
            _tabs.Clear();

            int n = _cameras.Count;
            if (n <= 0) return;

            const int gap = 10;
            int maxTotal = 300;
            int w = 112;
            if (n * w + (n - 1) * gap > maxTotal)
                w = Math.Max(60, (maxTotal - (n - 1) * gap) / n);
            int total = n * w + (n - 1) * gap;
            int x = _ox + (W - total) / 2;

            for (int i = 0; i < n; i++)
            {
                var b = new KxPillButton
                {
                    Text = _cameras[i].Name,
                    Location = new Point(x + i * (w + gap), _oy + TabY),
                    Size = new Size(w, TabH),
                    Font = _fontTab,
                    PillShape = KxPillShape.Auto,
                    AccessibleName = _cameras[i].Name
                };
                int idx = i;
                b.Click += (s, e) => SwitchCamera(idx);
                Controls.Add(b);
                _tabs.Add(b);
            }
        }

        // ────────────────────────────────────────────────────────────────────
        // 数据装配 / 联动
        // ────────────────────────────────────────────────────────────────────

        private PointWheelCamera CurrentCamera
        {
            get
            {
                if (_cameraIndex < 0 || _cameraIndex >= _cameras.Count) return null;
                return _cameras[_cameraIndex];
            }
        }

        private int CurrentCameraId
        {
            get
            {
                var c = CurrentCamera;
                return c == null ? 0 : c.CameraId;
            }
        }

        /// <summary>初始化：定位初始相机 → 铺外环/内环 → 刷新摘要与提示。</summary>
        private void InitSelection(int initialCameraId, int initialStationNo)
        {
            _cameraIndex = 0;
            for (int i = 0; i < _cameras.Count; i++)
            {
                if (_cameras[i].CameraId == initialCameraId) { _cameraIndex = i; break; }
            }

            int station = initialStationNo;
            if (station < 1) station = 1;
            if (station > 9999) station = 9999;
            _stationNo = station;

            // 内环候选：程序号 0~127 在前、【不切换】放最后。
            // 这样主刻度（每 8 项）正好落在 0/8/16…/120 这些"整数程序号"上；
            // 若把【不切换】放最前，索引整体偏移 1，主刻度会变成 7/15/23…（截图坐实）。
            var inner = new List<WheelDialItem>();
            for (int p = 0; p <= 127; p++)
            {
                inner.Add(new WheelDialItem
                {
                    Text = p.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Value = p
                });
            }
            inner.Add(new WheelDialItem
            {
                // 环上只放一个短横线：129 项的内环里"不切换"三个字太宽、会和邻近
                // 主刻度数字挤在一起（截图坐实）；完整语义在中心副标题里显示。
                Text = "—",
                Value = -1,
                Special = true
            });
            _wheel.SetInnerItems(inner, 0);

            LoadCamera(_cameraIndex, _stationNo);
        }

        /// <summary>切到某台相机：重建外环候选、带出该点位的程序号、刷新 UI。</summary>
        private void LoadCamera(int index, int stationNo)
        {
            if (index < 0 || index >= _cameras.Count) return;
            _cameraIndex = index;
            _stations = new List<int>(_cameras[index].Stations ?? new List<int>());
            if (stationNo >= 1 && !_stations.Contains(stationNo))
            {
                // 初始点位不在候选里 = 即将新建：临时追加，让转盘能显示它
                _stations.Add(stationNo);
                _stations.Sort();
            }
            if (_stations.Count == 0) _stations.Add(stationNo >= 1 ? stationNo : 1);

            int idx = _stations.IndexOf(stationNo);
            if (idx < 0) idx = 0;

            // 外环直接定位（不播动画：换了一批候选，转过去没有意义）
            _wheel.SetOuterItems(BuildOuterItems(), idx);
            _stationNo = _stations[idx];

            int prog = ResolveProgram(CurrentCameraId, _stationNo);
            SetProgram(prog, false);           // 内环直接到位（理由见 SetProgram 注释）

            UpdateTabs();
            UpdateCenterSub();
            UpdateInfo();
        }

        private List<WheelDialItem> BuildOuterItems()
        {
            var list = new List<WheelDialItem>();
            for (int i = 0; i < _stations.Count; i++)
            {
                list.Add(new WheelDialItem
                {
                    Text = _stations[i].ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Value = _stations[i]
                });
            }
            return list;
        }

        private int ResolveProgram(int cameraId, int stationNo)
        {
            if (_programResolver == null) return -1;
            try
            {
                int p = _programResolver(cameraId, stationNo);
                return (p >= 0 && p <= 127) ? p : -1;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// 设置内环程序号（-1=不切换，排在 129 项的最后一位）。
        /// <para>【V2.18.38 必须 animate=false】内环绘制按"角度是否在顶部"判定当前项高亮：
        /// 若外环拖动时给内环播动画，角度还没到位就出现"中心副标题 P000、内环却高亮
        /// 中间某个程序号"的错乱（实拍坐实 87/88）。点位联动/切相机一律直接到位。</para>
        /// </summary>
        private void SetProgram(int programNo, bool animate)
        {
            if (programNo < 0 || programNo > 127) programNo = -1;
            _programNo = programNo;
            // 内环布局 = 程序 0~127（索引 0~127）+【不切换】（索引 128）
            int idx = programNo < 0 ? 128 : programNo;
            _wheel.SetRingIndex(_wheel.InnerRing, idx, animate);
            UpdateCenterSub();
        }

        private void SwitchCamera(int index)
        {
            if (_closing || index == _cameraIndex) return;
            if (_centerEditing) ExitCenterEdit(false);
            // 切相机后点位/程序号通常整体换一批，内环直接到位（理由见 SetProgram）
            LoadCamera(index, _stationNo);
            _wheel.Focus();
        }

        /// <summary>选中某个点位号（不在候选里则追加 = 新建）。</summary>
        private void SelectStation(int stationNo)
        {
            if (stationNo < 1 || stationNo > 9999) return;

            if (!_stations.Contains(stationNo))
            {
                _stations.Add(stationNo);
                _stations.Sort();
                _wheel.SetOuterItems(BuildOuterItems(), _stations.IndexOf(stationNo));
            }
            else
            {
                _wheel.SetRingIndex(_wheel.OuterRing, _stations.IndexOf(stationNo), true);
            }

            _stationNo = stationNo;
            int prog = ResolveProgram(CurrentCameraId, stationNo);
            SetProgram(prog, false);           // 内环直接到位（理由见 SetProgram 注释）
            UpdateCenterSub();
            UpdateInfo();
        }

        // ────────────────────────────────────────────────────────────────────
        // 转盘事件
        // ────────────────────────────────────────────────────────────────────

        private void OnWheelSelectionChanged(object sender, WheelDialEventArgs e)
        {
            if (e == null || e.Ring == null) return;

            if (e.Ring == _wheel.OuterRing)
            {
                var item = _wheel.OuterRing.Current;
                if (item == null) return;
                if (item.Value == _stationNo) return;

                _stationNo = item.Value;
                // 点位变了 → 带出该点位已配的程序号。内环**直接到位**（animate=false）：
                // 拖动外环时它会被连续重置，播动画会让"高亮项"与"中心副标题"错位。
                int prog = ResolveProgram(CurrentCameraId, _stationNo);
                SetProgram(prog, false);
                UpdateCenterSub();
                UpdateInfo();
            }
            else if (e.Ring == _wheel.InnerRing)
            {
                int idx = _wheel.InnerRing.Index;
                _programNo = idx >= 128 ? -1 : idx;
                UpdateCenterSub();
            }
        }

        /// <summary>点转盘中心圆（点位大数字）→ 进入手输态；点环则交给转盘自己处理。</summary>
        private void OnWheelMouseDownForCenterEdit(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _closing) return;
            Rectangle c = _wheel.CenterCircleBounds;
            if (!c.Contains(e.Location)) return;
            BeginCenterEdit();
        }

        // ────────────────────────────────────────────────────────────────────
        // 中心手输
        // ────────────────────────────────────────────────────────────────────

        private void BeginCenterEdit()
        {
            if (_closing) return;
            if (_centerEditing)
            {
                _txtCenter.Focus();
                _txtCenter.SelectAll();
                return;
            }

            _centerEditing = true;
            _wheel.CenterEditing = true;

            Rectangle c = _wheel.CenterCircleBounds;
            const int editW = 160;
            const int editH = 44;
            int x = _wheel.Left + c.X + (c.Width - editW) / 2;
            int y = _wheel.Top + c.Y + (c.Height - editH) / 2;
            _txtCenter.Bounds = new Rectangle(x, y, editW, editH);
            _txtCenter.Text = _stationNo.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _txtCenter.Visible = true;
            _txtCenter.BringToFront();
            _txtCenter.Focus();
            _txtCenter.SelectAll();
        }

        private void CommitCenterEdit()
        {
            if (!_centerEditing) return;

            int v;
            string raw = (_txtCenter.Text ?? "").Trim();
            if (int.TryParse(raw, out v) && v >= 1 && v <= 9999)
            {
                SelectStation(v);
            }
            ExitCenterEdit(true);
        }

        private void CancelCenterEdit()
        {
            if (!_centerEditing) return;
            ExitCenterEdit(true);
        }

        private void ExitCenterEdit(bool focusWheel)
        {
            _centerEditing = false;
            _txtCenter.Visible = false;
            _wheel.CenterEditing = false;
            if (focusWheel) _wheel.Focus();
        }

        private void OnCenterEditKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CommitCenterEdit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CancelCenterEdit();
            }
        }

        // ────────────────────────────────────────────────────────────────────
        // UI 文案
        // ────────────────────────────────────────────────────────────────────

        private void UpdateTabs()
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                bool sel = i == _cameraIndex;
                var b = _tabs[i];
                b.Accent = sel ? ColAccent : ColBg;
                b.ForeColor = sel ? Color.White : Color.FromArgb(96, 118, 140);
                b.BorderColor = sel ? ColAccent : Color.FromArgb(205, 219, 232);
                b.BorderWidth = sel ? 0 : 1;
                b.BoldText = sel;
                b.Invalidate();
            }
        }

        private void UpdateCenterSub()
        {
            var cam = CurrentCamera;
            string camName = cam == null || string.IsNullOrWhiteSpace(cam.Name)
                ? I18n.T("相机", "Cam")
                : cam.Name.Trim();
            string progText = _programNo < 0
                ? I18n.T("不切换", "No switch")
                : "P" + _programNo.ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
            _wheel.CenterSubText = camName + " · " + progText;
        }

        private void UpdateInfo()
        {
            _info = null;
            if (_stationInfoProvider != null)
            {
                try { _info = _stationInfoProvider(CurrentCameraId, _stationNo); }
                catch { _info = null; }
            }
            if (_info == null)
                _info = new PointWheelStationInfo(PointWheelStationKind.Unassigned, -1, "");

            var cam = CurrentCamera;
            string camName = cam == null || string.IsNullOrWhiteSpace(cam.Name)
                ? I18n.T("相机", "Cam")
                : cam.Name.Trim();

            // V2.18.38：裸表盘没有提示卡，文案压到两行内（240px 宽、8.8pt）。
            switch (_info.Kind)
            {
                case PointWheelStationKind.New:
                    _infoAccent = ColInfoNew;
                    _infoText = I18n.T(
                        "新建点位 " + _stationNo + "（点位数 +1，窗口自动补齐）",
                        "Create point " + _stationNo + " (auto-add windows).");
                    break;

                case PointWheelStationKind.InOtherWindow:
                    _infoAccent = ColInfoSwap;
                    _infoText = I18n.T(
                        "点位在【窗口 " + (_info.OtherWindowIndex + 1) + "】，确定后交换（禁用状态随点位迁移）",
                        "Point is in Window " + (_info.OtherWindowIndex + 1)
                        + "; OK swaps (disabled state follows).");
                    break;

                case PointWheelStationKind.Current:
                    _infoAccent = ColInfoCurrent;
                    _infoText = I18n.T(
                        "本窗口当前点位：" + _info.CurrentText,
                        "Current point: " + _info.CurrentText);
                    break;

                default:
                    _infoAccent = ColInfoUnassigned;
                    _infoText = I18n.T(
                        "未分配，确定后放入本窗口",
                        "Unassigned; OK places it here.");
                    break;
            }

            Invalidate(new Rectangle(
                _ox + (InfoW > 0 ? (W - InfoW) / 2 - 6 : 0),
                _oy + InfoY - 4, InfoW + 12, InfoH + 8));
        }

        // ────────────────────────────────────────────────────────────────────
        // 绘制（毛玻璃背景上的表盘 + 底部提示文字；标题栏/摘要/提示卡全部删除）
        // ────────────────────────────────────────────────────────────────────

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 【V2.18.40 全屏毛玻璃】_backdrop 是 CaptureBackdrop 预放大好的
            // **全屏尺寸**缓存图（整屏截屏 → Frost 缩小模糊叠色 → 双三次放大回来）。
            // 直接 Unscaled 贴，每帧零插值开销。
            if (_backdrop != null)
            {
                e.Graphics.DrawImageUnscaled(_backdrop, Point.Empty);
                return;
            }

            // 兜底（截图失败 / 回归探针未 Show）：保持纯白，功能不受影响
            e.Graphics.Clear(Color.White);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            if (string.IsNullOrEmpty(_infoText)) return;

            // 内容区底部悬浮提示（无卡片、无底色）：两行内，语义色文字。
            var rect = new Rectangle(_ox + (W - InfoW) / 2, _oy + InfoY, InfoW, InfoH);
            TextRenderer.DrawText(e.Graphics, _infoText, _fontInfo, rect, _infoAccent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top
                | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        // ────────────────────────────────────────────────────────────────────
        // 键盘 / 动画
        // ────────────────────────────────────────────────────────────────────

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (_centerEditing) { CancelCenterEdit(); return true; }
                CloseWithResult(DialogResult.Cancel);
                return true;
            }
            if (keyData == Keys.Enter)
            {
                if (_centerEditing) { CommitCenterEdit(); return true; }
                CloseWithResult(DialogResult.OK);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // 转盘没聚焦时滚轮会被窗体收到：转发给转盘（按鼠标位置决定转哪个环）
            if (_wheel != null && !_wheel.IsDisposed)
            {
                _wheel.ScrollAt(e.Delta, _wheel.PointToClient(PointToScreen(e.Location)));
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 截屏必须在淡入开始前做：构造里 Opacity=0，此刻全屏窗口完全透明，
            // 屏幕上是弹出前的整个界面（设置窗/主界面/任务栏），截到的就是
            // "遮罩将要盖住的整块屏幕"。
            CaptureBackdrop();
            _wheel.BeginIntro();
            _fadeDir = 1;
            _fadeTimer.Start();
            _wheel.Focus();
        }

        /// <summary>
        /// 截下**整个屏幕**，做成**全屏毛玻璃背景**（V2.18.40）。
        /// <para>通用实现（截屏→缩小→盒式模糊→叠磨砂色→预放大）已沉淀到
        /// kaleidoscope 库 <c>KxFrost</c>（`Kaleidoscope.UI/WinForms/KxFrost.cs`），
        /// 本方法只负责"取哪块屏、缓存到哪个字段"：</para>
        /// <para>流程：KxFrost 截 ClientSize 区域（无边框全屏窗体 = 整块屏幕）→
        /// 缩到 1/2 → 盒式模糊 2 轮（半径 3）→ 叠磨砂色（浅 α90 / 深 α100）→
        /// 双三次预放大回 ClientSize 尺寸。OnPaintBackground 直接 Unscaled 贴，
        /// 观感 = 整块屏幕被糊掉 + 盖了一层磨砂玻璃，表盘清晰浮在中央。</para>
        /// <para>为什么必须此时截：构造里 Opacity=0，窗体显示时全透明，屏幕上
        /// 是底下的设置窗体；截完再淡入，背景不会混进弹窗自己的像素。</para>
        /// <para>为什么不用 TransparencyKey：它按像素键控透明，空白处的鼠标点击会
        /// **穿透到下层窗口**，抗锯齿边缘还会留一圈键色杂边。</para>
        /// <para>失败兜底：TryCreateBackdrop 在远程桌面/锁屏/权限异常时返回 null，
        /// 本窗退回纯白底（见 OnPaintBackground），弹窗功能不受影响。</para>
        /// </summary>
        private void CaptureBackdrop()
        {
            // 观感档位走库默认（KxFrostOptions 默认 = V2.18.40 实拍定档 2×3·2 轮 +
            // 浅色 α90 / 深色 α100）；ForTheme 按当前主题换磨砂色。
            Bitmap old = _backdrop;
            _backdrop = KxFrost.TryCreateBackdrop(this, KxFrostOptions.ForTheme(AppTheme.IsDark));
            if (old != null) old.Dispose();
            Invalidate(true);
        }

        private void OnFadeTick(object sender, EventArgs e)
        {
            if (_fadeDir > 0)
            {
                Opacity += 0.14;
                if (Opacity >= 1.0)
                {
                    Opacity = 1.0;
                    _fadeTimer.Stop();
                }
            }
            else
            {
                Opacity -= 0.16;
                if (Opacity <= 0.0)
                {
                    _fadeTimer.Stop();
                    DialogResult = _pendingResult;
                }
            }
        }

        private void OnCloseTick(object sender, EventArgs e)
        {
            _closeTimer.Stop();
            _fadeDir = -1;
            _fadeTimer.Start();
        }

        /// <summary>
        /// 关闭（带淡出）：确定时先播一圈光环再淡出；取消直接淡出。
        /// <para>动画期间 _closing=true，按钮点击/键盘全部被拦，避免重复设置 DialogResult。</para>
        /// </summary>
        private void CloseWithResult(DialogResult result)
        {
            if (_closing) return;
            _closing = true;
            _pendingResult = result;
            if (_centerEditing) ExitCenterEdit(false);
            if (result == DialogResult.OK) _wheel.PlayConfirmPulse();
            _closeTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { _fadeTimer.Stop(); _fadeTimer.Dispose(); } catch { }
            try { _closeTimer.Stop(); _closeTimer.Dispose(); } catch { }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _fontInfo.Dispose(); } catch { }
                try { _fontTab.Dispose(); } catch { }
                try { _fontManual.Dispose(); } catch { }
                try { _fontCenterEdit.Dispose(); } catch { }
                // 背景毛玻璃全屏图（V2.18.40：KxFrost 预放大到 ClientSize 的缓存）
                try { if (_backdrop != null) { _backdrop.Dispose(); _backdrop = null; } } catch { }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 悬浮圆形关闭钮（V2.18.39 引入，V2.18.40 改实底并移到右上角）：
    /// **圆内实底**（浅色主题白底 / 深色主题深底）+ 细边 + ✕，悬停/按下切红色圆底；
    /// 圆外四角仍是窗体空白（V2.18.40 全屏毛玻璃背景）——用户要求"按钮本身不要透明"。
    /// <para>为什么不用库内 KxCloseButton：它是 Label + OnPaint 铺满整个矩形底色
    /// （NormalBackColor），会露出一块**方角**白块；而 Label 在
    /// SupportsTransparentBackColor=false 时设 Transparent 会抛异常（库内注释已记）。</para>
    /// <para>圆外透明的实现同 FloatingOkButton：SupportsTransparentBackColor +
    /// BackColor=Transparent，圆外背景由 WinForms 调父窗体 OnPaintBackground 绘制
    /// （= 宿主窗体的全屏毛玻璃背景），窗口仍是完整矩形，鼠标事件不会穿透。</para>
    /// </summary>
    internal sealed class WheelCloseButton : Control
    {
        private bool _hover;
        private bool _pressed;

        // 常态实底配色（V2.18.40 按主题定值）：浅色=白底 + 淡蓝灰边，
        // 深色=深灰蓝底 + 稍亮边。悬停/按下不画边（红底已足够醒目）。
        private readonly Color _fillNormal;
        private readonly Color _edgeNormal;

        /// <summary>✕ 常态颜色（浅蓝灰，浅色底/深色横幅上都可读）。</summary>
        public Color GlyphColor { get; set; } = Color.FromArgb(138, 156, 174);

        public WheelCloseButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint
                     | ControlStyles.SupportsTransparentBackColor
                     | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;

            bool dark = AppTheme.IsDark;
            _fillNormal = dark ? Color.FromArgb(44, 54, 68) : Color.White;
            _edgeNormal = dark ? Color.FromArgb(66, 80, 98) : Color.FromArgb(214, 226, 238);

            Cursor = Cursors.Hand;
            TabStop = false;
            AccessibleRole = AccessibleRole.PushButton;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float cx = Width / 2f;
            float cy = Height / 2f;
            float r = Math.Min(Width, Height) / 2f - 1f;

            if (r > 2f)
            {
                // 圆内实底（V2.18.40）：常态白/深色，悬停/按下红；圆外四角透出窗体空白
                Color fill = (_hover || _pressed)
                    ? (_pressed ? Color.FromArgb(196, 12, 28) : Color.FromArgb(232, 17, 35))
                    : _fillNormal;
                using (var brush = new SolidBrush(fill))
                {
                    g.FillEllipse(brush, cx - r, cy - r, r * 2f, r * 2f);
                }

                // 常态一圈细边（让白底圆钮在白色表盘上仍有边界）；红底时不画
                if (!_hover && !_pressed)
                {
                    using (var pen = new Pen(_edgeNormal, 1f))
                    {
                        g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
                    }
                }
            }

            // ✕ 用两条对角线自绘（不用字符：U+2715 在部分雅黑版本无字形，
            // 同库 KxCloseButton 的红线），悬停时转白色以在红底上清晰
            float half = Math.Min(Width, Height) * 0.17f;
            if (half < 4f) half = 4f;
            Color glyph = _hover || _pressed ? Color.White : GlyphColor;
            using (var pen = new Pen(glyph, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx - half, cy - half, cx + half, cy + half);
                g.DrawLine(pen, cx + half, cy - half, cx - half, cy + half);
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            Invalidate();
        }
    }

    /// <summary>
    /// 悬浮圆形确定按钮（V2.18.38）：品牌蓝渐变圆 + 白色对勾，悬停放大发光、
    /// 按下轻微缩小；点击由宿主订阅 Click。
    /// <para>为什么自绘而不是 KxPillButton + "✓" 文字：U+2713 在部分雅黑版本
    /// 无字形（同 KxCloseButton 的 ✕ 红线），自绘两条线最稳。</para>
    /// </summary>
    internal sealed class FloatingOkButton : Control
    {
        private bool _hover;
        private bool _pressed;

        public FloatingOkButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint
                     | ControlStyles.SupportsTransparentBackColor
                     | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float cx = Width / 2f;
            float cy = Height / 2f;
            float scale = _pressed ? 0.94f : (_hover ? 1.05f : 1f);
            float r = Math.Min(Width, Height) / 2f - 5f;
            if (r <= 4f) return;

            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(-cx, -cy);

            // ① 悬停光晕（径向渐变，白色底上是一圈淡蓝）
            if (_hover)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(cx - r - 6f, cy - r - 6f, (r + 6f) * 2f, (r + 6f) * 2f);
                    using (var brush = new PathGradientBrush(path))
                    {
                        brush.CenterColor = Color.FromArgb(90, 52, 152, 219);
                        brush.SurroundColors = new Color[] { Color.FromArgb(0, 52, 152, 219) };
                        g.FillPath(brush, path);
                    }
                }
            }

            // ② 按钮底：左上亮蓝 → 右下深蓝的渐变圆
            var rect = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
            using (var brush = new LinearGradientBrush(rect,
                Color.FromArgb(79, 172, 238), Color.FromArgb(41, 128, 185), 62f))
            {
                g.FillEllipse(brush, rect);
            }

            // ③ 顶部高光（整圆覆盖一层从上到下的白色渐变，顶部略亮、底部透明，
            //    像一块玻璃；不要用复杂 Arc 拼接路径——容易自交画歪）
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(rect);
                using (var brush = new LinearGradientBrush(
                    new RectangleF(cx - r, cy - r, r * 2f, r * 1.1f),
                    Color.FromArgb(58, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                {
                    g.FillPath(brush, path);
                }
            }

            // ④ 1px 深蓝描边（让按钮在白底上边界清晰）
            using (var pen = new Pen(Color.FromArgb(90, 31, 108, 160), 1f))
            {
                g.DrawEllipse(pen, rect);
            }

            // ⑤ 白色对勾（两条线，圆头）
            using (var pen = new Pen(Color.White, 3.4f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 9.5f, cy + 0.5f),
                    new PointF(cx - 3.5f, cy + 6.5f),
                    new PointF(cx + 10.5f, cy - 7.5f)
                });
            }

            g.Restore(state);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }
    }
}
