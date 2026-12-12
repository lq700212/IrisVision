// =========================================================================
// PointWheelForm：窗口点位编辑弹窗（V2.18.37 新增；V2.18.38 改"白色裸表盘"；
//                  V2.18.39 去白底改"截屏假透明"；
//                  V2.18.40 全屏毛玻璃遮罩 + 转盘/按钮实底 + 关闭钮移到右上；
//                  V2.18.41 继承库 KxFrostForm + 确定钮移出转盘圆面）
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
// 【V2.18.41 背景实现 = 库基类 KxFrostForm（改背景先读库文件）】
//   本类不再自己截屏/画背景/管淡入淡出，全部由库内 `KxFrostForm` 完成：
//   ① 构造基类设 Opacity=0、Bounds=鼠标所在屏幕、TopMost=true；
//   ② OnShown 里基类 CaptureBackdrop()：KxFrost 一步完成
//      "整屏截屏 → 缩到 1/2 + 盒式模糊 2 轮（半径 3）+ 叠磨砂色
//      （浅色偏白 α90 / 深色深蓝黑 α100）→ 双三次预放大回全屏尺寸"；
//   ③ 基类 OnPaintBackground 直接 DrawImageUnscaled 贴缓存图——每帧零插值开销；
//   ④ 本类只 override `FrostOptions`（把宿主 AppTheme.IsDark 转成库参数）
//      与 `OnFrostReady`（启动转盘开场动画），别的都别重复实现；
//   ⑤ 为什么不用系统毛玻璃 API（DwmEnableBlurBehindWindow /
//      SetWindowCompositionAttribute）：前者 Win8 起退化为无模糊，后者未文档化、
//      Win11 掉帧、对全屏 TopMost 窗口不稳定；截屏 + 自算模糊跨 Win7/10/11
//      稳定、零依赖（通用实现已沉淀到 kaleidoscope 库
//      `Kaleidoscope.UI/WinForms/KxFrost.cs` + `KxFrostForm.cs`，别的项目可直接复用）；
//   ⑥ 为什么不用 TransparencyKey：它按像素键控透明，空白处**鼠标点击会穿透**
//      到下层窗口；截屏方案窗口仍是完整矩形，事件/抗锯齿都正常；
//   ⑦ 截图失败（远程桌面/权限）自动退回 BackColor 纯白底，功能不受影响。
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
//   ① **全屏无边框矩形窗口**（由库基类 KxFrostForm 设定：Bounds=鼠标所在屏幕、
//      TopMost、不设 Region）——旧版 560×560 圆形裸表盘的圆裁切已按用户要求
//      改成全屏遮罩，别再加回来；
//   ② 背景 = **基类的全屏毛玻璃缓存图**（子类不要再截屏/画背景/管淡入）；
//      **转盘/按钮自身必须实底**——盘底由 WheelDial 画、按钮由各自控件画，
//      不要再让它们透背景；
//   ③ 字体在构造时创建、Dispose 时释放；不逐帧 new；
//   ④ 关闭动画（淡出）期间禁用按钮（`IsFrostClosing`），避免连点重复设置 DialogResult；
//   ⑤ 悬浮确定按钮是自绘圆形（蓝底 + 白色对勾 + 悬停光晕），关闭钮是自绘
//      实底圆钮 + ✕（V2.18.40 由透明改实底，位置在内容区右上角）；
//      都不用文字字形，避免 U+2713/U+2715 在部分雅黑版本缺字形（同 KxCloseButton 红线）；
//   ⑥ **悬浮按钮方块不得压进转盘圆面**（V2.18.41 实拍）：透明子控件重绘父背景时
//      不会重绘兄弟控件（转盘），按钮方块压到圆面就会把转盘像素"擦成方形缺口"。
//      判定口径 = 按钮矩形最近角到圆心距离 > 转盘半径（当前 209 > 200）。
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
    /// <para>V2.18.41 起继承库内 <see cref="KxFrostForm"/>：全屏遮罩、截屏模糊、
    /// 淡入淡出、关闭幂等全部由基类统一实现，本类只负责"内容区怎么画/怎么排"。
    /// 这样别的项目继承同一个基类就能直接得到毛玻璃弹窗效果。</para>
    /// </summary>
    public sealed class PointWheelForm : KxFrostForm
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
        // 【V2.18.41 按钮遮挡修复】原 (412,412) 的 56×56 方块最近角距转盘圆心
        // sqrt(132²+132²)≈186.7 < 半径 200 → 方块压进圆面 13px，透明子控件重绘
        // 父背景时会把兄弟转盘像素"擦成方形缺口"（实拍：按钮左上角吃掉转盘边）。
        // 移到 (428,428)：最近角距圆心 ≈ 209 > 200，方块完全在圆外；
        // 与右上关闭钮 (428,96) 的 9px 外置间距对称（CloseX=428、CloseY=96）。
        private const int OkX = 428;
        private const int OkY = 428;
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
            Func<int, int, PointWheelStationInfo> stationInfoProvider,
            Control coverOwner = null)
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

            // 窗体基础属性（无边框遮罩 / 不进任务栏 / 双缓冲 /
            // AutoScaleMode=None / Opacity=0）由库基类 KxFrostForm 统一设置，
            // 本类只覆盖"兜底底色"与内容区布局。
            Text = I18n.T("窗口 " + windowNo + " · " + (modelName ?? ""),
                          "Window " + windowNo + " · " + (modelName ?? ""));
            // 兜底色：截图失败时基类 OnPaintBackground 会退回 BackColor（本类=纯白）；
            // 正常路径下背景是基类生成的毛玻璃图。
            BackColor = ColBg;

            // 【V2.18.69 毛玻璃只覆盖本应用】传入宿主（WindowPointForm）后：
            // 覆盖区域 = 宿主窗口矩形 ∪ 本弹窗 560×560 内容区（取并集，避免宿主比
            // 内容区矮时把底部按钮裁掉），TopMost 自动关闭——全屏 TopMost 会挡住
            // 任务栏/其它应用，用户切不出去、微信截图也拿不到焦点。
            // **必须在下面算 _ox/_oy 之前设置**：客户区尺寸变了，居中偏移要按新尺寸算。
            // 未传宿主（回归探针/其它调用）时保持基类默认全屏行为，零回归。
            if (coverOwner != null)
            {
                // 【V3.0.0 宿主上溯到最外层主窗】转盘通常从二级弹窗（窗口/点位配置窗）
                // 里打开，它上面还有设置窗/主窗。只按直接宿主算覆盖矩形，毛玻璃就只糊住
                // 中间一块、四周留白（用户实拍同款问题）。沿 Owner 链上溯到主窗后，
                // 覆盖区域 = 整个应用窗口；链异常（拿不到主窗）时退回直接宿主，保持旧行为。
                Form directOwnerForm = coverOwner.FindForm();
                Form rootOwnerForm = KxFrostForm.ResolveRootForm(directOwnerForm) ?? directOwnerForm;

                Rectangle ownerRect;
                if (rootOwnerForm != null)
                {
                    ownerRect = rootOwnerForm.Bounds;
                }
                else if (coverOwner is Form ownerForm)
                {
                    ownerRect = ownerForm.Bounds;
                }
                else
                {
                    ownerRect = coverOwner.RectangleToScreen(coverOwner.ClientRectangle);
                }

                if (ownerRect.Width > 0 && ownerRect.Height > 0)
                {
                    // 内容区以宿主中心为中心（与之前"屏幕居中"同一相对位置）。
                    Rectangle contentRect = new Rectangle(
                        ownerRect.X + (ownerRect.Width - W) / 2,
                        ownerRect.Y + (ownerRect.Height - H) / 2,
                        W,
                        H);
                    CoverBounds = Rectangle.Union(ownerRect, contentRect);
                }
            }

            // 【V2.18.57 恢复模糊背景】V2.18.55 曾在此设 FrostEnabled = false
            // （用户当时要求"去掉所有弹窗的全屏模糊背景遮挡"），现按用户要求恢复：
            // 不再显式赋值，用基类默认（true）——基类会自动截取遮罩区域 → 缩小 →
            // 盒式模糊 → 叠磨砂色 → 放大铺满，底下的界面被雾化但仍看得出轮廓。
            // V2.18.69 起"截取范围"不再是整屏，而是上面的宿主区域。

            // 内容区（560×560）在遮罩里居中：所有控件坐标 = _ox/_oy + 原布局常量。
            // 遮罩区域比内容区小（如宿主窗口很矮）时夹到 0，宁可溢出也不出现负坐标。
            // （ClientSize 已在 CoverOwner 赋值后按宿主区域重算，这里直接用。）
            _ox = Math.Max(0, (ClientSize.Width - W) / 2);
            _oy = Math.Max(0, (ClientSize.Height - H) / 2);

            _fontInfo = new Font("Microsoft YaHei", 8.8f);
            _fontTab = new Font("Microsoft YaHei", 10f);
            _fontManual = new Font("Microsoft YaHei", 9.5f);
            _fontCenterEdit = new Font("Microsoft YaHei", 20f, FontStyle.Bold);

            BuildControls();
            InitSelection(initialCameraId, initialStationNo);
        }

        /// <summary>
        /// 毛玻璃观感参数：宿主主题（AppTheme）→ 库参数。
        /// <para>库不依赖宿主主题类型，所以由本类把深/浅色磨砂色转过去；
        /// 参数档位仍是库内实拍定档（2× 缩图 + 半径 3 + 2 轮）。</para>
        /// <para>【V2.18.57】模糊背景已恢复（V2.18.55 曾关闭）；**【V2.18.69】起
        /// 模糊范围 = 宿主窗口区域**（不再整屏）——打开时截宿主区域 → 缩小 →
        /// 盒式模糊 → 叠磨砂色 → 放大铺满，转盘下方是被雾化但仍可辨认轮廓的产线界面。</para>
        /// </summary>
        protected override KxFrostOptions FrostOptions =>
            KxFrostOptions.ForTheme(AppTheme.IsDark);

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
            if (IsFrostClosing || index == _cameraIndex) return;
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
            if (e.Button != MouseButtons.Left || IsFrostClosing) return;
            Rectangle c = _wheel.CenterCircleBounds;
            if (!c.Contains(e.Location)) return;
            BeginCenterEdit();
        }

        // ────────────────────────────────────────────────────────────────────
        // 中心手输
        // ────────────────────────────────────────────────────────────────────

        private void BeginCenterEdit()
        {
            if (IsFrostClosing) return;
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
        // 绘制（毛玻璃背景由库基类 KxFrostForm 负责，这里只画表盘外的提示文字）
        // ────────────────────────────────────────────────────────────────────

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

        /// <summary>
        /// 基类完成"整屏截图 → 模糊 → 淡入前"的回调：启动转盘开场动画并给焦点。
        /// <para>V2.18.41 起截图/淡入全在库基类 KxFrostForm，本类不再自己
        /// CaptureBackdrop / 管理淡入定时器（改这里前先读基类头注释）。</para>
        /// </summary>
        protected override void OnFrostReady()
        {
            base.OnFrostReady();
            _wheel.BeginIntro();
            _wheel.Focus();
        }

        /// <summary>
        /// 基类受理关闭请求后的回调：确定时先播一圈光环（确认反馈），
        /// 手输态一并退出；随后基类负责 130ms 确认窗口期 + 淡出 + DialogResult。
        /// </summary>
        protected override void OnFrostCloseRequested(DialogResult result)
        {
            base.OnFrostCloseRequested(result);
            if (_centerEditing) ExitCenterEdit(false);
            if (result == DialogResult.OK) _wheel.PlayConfirmPulse();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _fontInfo.Dispose(); } catch { }
                try { _fontTab.Dispose(); } catch { }
                try { _fontManual.Dispose(); } catch { }
                try { _fontCenterEdit.Dispose(); } catch { }
                // 背景图/淡入定时器由库基类 KxFrostForm.Dispose 释放，本类只管字体。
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
