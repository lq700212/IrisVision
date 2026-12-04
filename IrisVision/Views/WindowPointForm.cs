using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using IrisVision.Controls;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Views
{
/// <summary>
    /// 窗口/点位与相机程序配置对话框：它同时管两个映射（V1.12.25 起同页混排）：
    ///   ① 【窗口 ↔ 相机点位】可视化格子矩阵（V2.12.1 起统一模型，V2.13 起支持手动编辑）：
    ///      每个格子=一个显示窗口，默认按"前上相机后下相机、各相机点位表顺序"铺排（点数=
    ///      各相机点位表条目和），格子下方标注"归属相机·点位号"（如上相机·点位3）；
    ///      **V2.13 恢复手动编辑；V2.18.21 起换位改为直接拖拽**：编辑点位（从相机点位表已有点位里选）/
    ///      鼠标按住点位胶囊拖到另一窗口即交换位置（任意两窗口，含跨相机、含空窗口；不同相机点号相同
    ///      但点位不同，靠"归属相机·点位号"二元组区分）/ 恢复默认（重置出厂铺排 + 全部启用）——
    ///      自适应/非自适应都可用，结果存进 DisplayConfig.WindowPointMaps（按型号分表）。
    ///      **两层视觉（V2.18.21）**：底层=固定窗口槽位（左上角"窗口 N"徽标永不交换），
    ///      上层=可拖动的点位胶囊（"上相机·点位3"，左侧≡抓手）——序号不动、只有点位可搬。
    ///   ② 【点位 → 相机程序号】每台相机各自一张表（V1.12.25 新增），**V2.8 起再按产品型号分表**：
    ///      同一台相机的程序库会随产品型号变化（如"上相机"型号 U171 用 P000~P012、Z121 用 P013~P028），
    ///      所以型号下拉【只列真实产品型号】（V2.12.x 起移除"默认（不区分型号）"项），打开时
    ///      相机默认=第一台相机、型号默认=主界面（MainForm）当前型号（不在该相机候选则用其第一个
    ///      选项），选某型号即编辑该相机在该型号下的映射表（ModelStationPrograms）；本窗体里切型号
    ///      只同步设置页"产品型号"下拉（onModelChanged 回调），【不实时切主界面运营型号】——等用户
    ///      点设置页"保存"后 MainForm.ApplyRuntimeConfig 统一刷新标题栏/矩阵/协调器（延迟生效）。
    ///      触发时按"当前产品型号→点位"切到对应程序（见
    ///      ProductionCoordinator.ResolveProgramForStation）。
    ///      **V2.14.x 相机↔型号单向联动**：某相机在某型号下"有点位"=ProgramsFor(型号).Count>0。
    ///      cmbCamera 恒列【所有相机】（不再过滤）；选定相机后，型号下拉**只列该相机有点位的型号**
    ///      （该相机没点位的型号不出现，选择顺序固定为"先选相机 → 再选型号"，单向，避免双向互相
    ///      牵扯导致"选型号把相机跳走"的困惑）；切型号不再反过来过滤相机下拉。
    ///      过滤空集回退全量（防手改配置空表把下拉弄空）。
    ///
    /// ┌───────────────────────────────────────────────────────────────────┐
    /// │ 窗口/点位与相机程序配置                                              │
    /// │ [lblHint 操作说明]                                                   │
    /// │ ┌──────────────────────────────┐                                   │
    /// │ │ 窗口↔点位矩阵（双层格子：固定序号徽标 + 可拖点位胶囊）             │
    /// │ │ ┌──────┬──────┬──────┬──────┐                                    │
    /// │ │ │窗口1 │窗口2 │窗口3 │窗口4 │ ← 左上角序号永不交换（槽位）        │
    /// │ │ │≡上·点1│≡上·点2│≡上·点3│≡下·点1│ ← 胶囊可按住拖到另一格交换      │
    /// │ │ └──────┴──────┴──────┴──────┘                                    │
    /// │ └──────────────────────────────┘                                   │
    /// │ ┌ [grpProgram 相机程序映射]──────────────────────────────────┐ │
    /// │ │ 相机: [cmbCamera▾]  型号: [cmbModel▾]  查"相机+型号"切程序     │ │
    /// │ │ ┌────────────┬──────────────┐                              │ │
    /// │ │ │ 点位(下拉)  │ 相机程序(下拉) │ ← dgvPrograms 下拉选择        │ │
    /// │ │ ├────────────┼──────────────┤      "新增映射"加一行          │ │
    /// │ │ │  3         │   P2         │                              │ │
    /// │ │ └────────────┴──────────────┘                              │ │
    /// │ │ [btnAddProg 新增映射] [btnDelProg 删除选中行] 下区提示:点位从下拉选、  │ │
    /// │ │   程序号=相机程序库(0~127,与窗口数无关)；型号=产品型号(U171…)  │ │
    /// │ └───────────────────────────────────────────────────────────┘ │
    /// │ [btnEditPoint 编辑点位][btnReset 恢复默认][btnDisable 禁用/启用]              │
    /// │                                            [btnOk] [btnCancel]     │
    /// └───────────────────────────────────────────────────────────────────┘
    ///
    /// 【为什么这么做】
    ///   - 窗口总数 = 布局窗口数（DisplayConfig.ResolveLayout.windowCount：自适应=各相机按当前型号
    ///     点位表条目和，上下相机点位号从 1 起会重复；非自适=用户行列乘积、点位不够时多出的格子是
    ///     【空窗口】，见下方"空窗口"说明）。默认窗口=点位表条目顺序铺排；V2.13 起在保持该总数
    ///     前提下允许手动调整"哪个窗口对应哪台相机的哪个点位"（现场调整两路内容、给窗口换点位），
    ///     自适应/非自适应都可编辑——只影响矩阵行列形状，不影响点位编辑。
    ///   - 相机程序映射是"同页混排"新增区：因为点位和相机程序是强关联的（一次到的件、谁拍、
    ///     拍时切哪个程序），放同一对话框里一起配，避免到处找。
    ///   - 相机下拉只影响【哪个相机的表被编辑】，不影响上面的窗口↔点位矩阵。
    ///   【统一模型（V2.12.1）+ 独立映射（V2.13）+ 空窗口（V2.14.18）】窗口总数 = ResolveLayout
    ///     .windowCount（自适应=点位数；非自适=行列乘积、含空窗口）；窗口↔点位对应默认=相机点位表
    ///     顺序铺排（尾部多出的格子=空窗口 null 条目），手动编辑后写 DisplayConfig.WindowPointMaps
    ///     （按型号分表，见 DefaultWindowPointMap / ResolveWindowPointMap）。
    ///     主界面切型号、或本窗体"程序映射区"型号下拉切型号时，矩阵都会跟随重建（ApplyMatrixForModel）。
    ///     存图点位 = 相机点位号（文件名 {点位}），靠存图目录的 {相机} 层按相机隔开（见 ImageStore）。
    ///   【空窗口（V2.14.18）】非自适下点位不够时，行列乘积多出的格子显示为"空窗口（无点位）"：
    ///     - 主界面照样建这个窗口占位（显示区被填满），只是不接图；协调器不会给空窗口发图；
    ///     - **按住另一个窗口的点位胶囊拖到空窗口上松手**即可把点位搬进来（空窗口变成该点位的窗口、
    ///       原窗口变空，禁用状态随点位一起迁移）；
    ///     - 【编辑点位】【禁用/启用】对空窗口不可用（无点位可编辑、无"点位坏了停用"语义），
    ///       选中空窗口时这两个按钮自动置灰；【恢复默认】把空窗口还原为出厂铺排（尾部 null）。
    ///   【禁用窗口/点位（V1.12.28）】右键点击格子、或选中后点"禁用/启用"按钮切换某窗口的启停：
    ///   禁用的格子显示灰底"已禁用"；生效后主界面该窗口不显示（矩阵紧凑重排）、PLC 拍照请求写到
    ///   该点位时上位机不触发相机、不显示、不存图、不计数，直接把结果写成 3（跳过）让 PLC 走下一工位。
/// 所有改动先落在内存编辑副本上，点"确定"才写回 DisplayConfig.WindowEnabled、
    ///   WindowPointMaps 与各相机 ModelStationPrograms（同一实例引用，保证设置窗体保存时拿到最新值）；
    ///   WindowStationMap 已退役不再写回（见 DisplayConfig.WindowStationMap 注释）。
    ///   【格子高亮配色（V2.14.21，V2.18.21 扩展拖拽目标蓝）】四种状态四种颜色、互不混淆：
    ///   普通选中=浅黄（_selectedIdx，禁用/编辑按钮的定位高亮）；拖拽目标=浅蓝（_dropTarget，
    ///   拖到哪一格、那格就亮蓝并呼吸，松手即交换）；交换完成（拖拽换位 / 编辑点位自动互换）
    ///   后参与互换的两扇窗=绿色（SwapDoneColor）做 1.6s 呼吸脉冲后自动熄灭（_swapFlash +
    ///   _flashTimer）；禁用格子高亮时只加同色粗边框、底色保持灰不换
    ///   （见 RefreshCells/EmphasisFor/WindowSlotCell）。
    /// </summary>
    public partial class WindowPointForm : Form
    {
        /// <summary>历史兼容副本（V2.12.1 起 WindowStationMap 已退役）：仅保留对齐长度 +
        /// 作为点位列下拉的兜底候选，确定时【不写回】目标配置（见 OnOk）。</summary>
        private readonly List<int> _map;

        /// <summary>
        /// 窗口↔点位独立映射的编辑副本（V2.13）：外层 Dictionary 的 key=产品型号，
        /// value=该型号下的"窗口→(相机,点位)"映射（长度=该型号窗口总数，Points[i]=窗口 i+1）。
        /// 默认铺排=前上相机后下相机（DisplayConfig.DefaultWindowPointMap）；编辑点位/拖拽换位
        /// 只改这个副本，点确定才写回 WindowPointMaps 目标配置。
        /// </summary>
        private readonly Dictionary<string, List<WindowPointItem>> _windowPointEdits
            = new Dictionary<string, List<WindowPointItem>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>确定时写回的"窗口↔点位映射"目标（DisplayConfig.WindowPointMaps 的引用，V2.13）。</summary>
        private readonly List<ModelWindowPointMap> _windowPointMapsTarget;

        /// <summary>
        /// 交换完成后的"闪烁高亮"窗口序号集合（V2.14.21，V2.18.21 起驱动呼吸脉冲）：
        /// 拖动换位（SwapCells）或编辑点位自动互换（EditSelectedPoint）完成后，参与互换的两扇窗
        /// 加进本集合，用"交换完成绿"高亮并做 1.6s 呼吸脉冲，让用户一眼看到"刚换完的是哪两扇窗"；
        /// 计时结束后自动清空恢复普通底色。与 _selectedIdx（普通选中浅黄）、
        /// _dropTarget（拖拽目标蓝）互相独立，EmphasisFor 按优先级取状态。
        /// </summary>
        private readonly List<int> _swapFlash = new List<int>();

        /// <summary>
        /// 格子动画定时器（V2.18.21 由 V2.14.21 的一次性 1.6s 定时器改造）：
        /// 80ms 一跳，负责 ① 交换完成绿的呼吸脉冲（20 跳 = 1600ms 后自动熄灭）；
        /// ② 拖拽目标格的呼吸边框；③ 让"指针悬停 → 点位胶囊上浮"有连续动画感。
        /// **只在有动画进行时运行**（无闪烁、无拖拽目标就 Stop），空闲零开销。
        /// </summary>
        private Timer _flashTimer;

        /// <summary>动画定时器跳数（20 跳 ≈ 1600ms，交换完成绿到时熄灭）。</summary>
        private int _flashTicks;

        /// <summary>呼吸相位（弧度，定时器每跳 +0.28 ≈ 1.6s 一个周期；由 sin 转成 0~1 传给格子控件的 Pulse）。</summary>
        private float _pulsePhase;

        // ────────────── 拖拽换位状态（V2.18.21，取代旧"交换位置"按钮两击模式）──────────────
        // 交互：左键按住有点位的格子 → 移动超过系统拖拽阈值 → 进入拖动（点位胶囊变虚线
        // "移动中"、ghost 跟手移动）→ 移到另一格上方（目标格浅蓝呼吸）→ 松手调 SwapCells。
        // 未超过阈值就松手 = 普通单击（选中/取消选中），保证"编辑点位/禁用启用"仍有定位目标。

        /// <summary>拖拽源格序号（-1=当前没有按住格子）。</summary>
        private int _dragFrom = -1;

        /// <summary>已按下但还没超过拖拽阈值（此阶段松手按"单击选中"处理）。</summary>
        private bool _dragArmed;

        /// <summary>是否已进入真正的拖动（已创建 ghost、源格显示"移动中"）。</summary>
        private bool _dragging;

        /// <summary>鼠标按下时的屏幕坐标（计算是否超过拖拽阈值）。</summary>
        private Point _dragStartScreen;

        /// <summary>当前拖拽目标格序号（-1=鼠标不在任何格子上）。</summary>
        private int _dropTarget = -1;

        /// <summary>按下 Esc 取消拖动后，抑制紧随其后的那次 MouseUp（否则会被当成单击选中）。</summary>
        private bool _suppressNextClick;

        /// <summary>拖动时跟随鼠标的"点位胶囊幽灵"（加到窗体顶层，位置随鼠标）。</summary>
        private DragGhostPanel _dragGhost;

        /// <summary>
        /// 拖拽"抓取偏移"（V2.18.23）：ghost 左上角相对鼠标屏幕坐标的差值，进入拖动时
        /// 由 <see cref="AnchorGhostToSource"/> 算一次、整个拖动期间保持不变。
        /// <para>有了它，MoveGhost 就能做到"鼠标移多少、幽灵移多少"——幽灵不再固定贴在
        /// 鼠标右下角，而是从被按住的那颗点位胶囊的原位浮起，像用手指捏着胶囊拖动。</para>
        /// </summary>
        private Size _dragGrabOffset;

        /// <summary>格子共用字体（只建一次；WindowSlotCell 按它的字体族再建自用副本）。</summary>
        private Font _cellFont;

        /// <summary>格子悬停提示（"按住胶囊拖到另一格即可换位"）：ToolTip 自带延迟，不刷屏。</summary>
        private ToolTip _cellTip;

        /// <summary>程序号下拉的"不切换"选项文案（V2.15.0 双语）：显示、判断三处共用同一个
        /// 取值，确保英文模式下"No switch"既能显示、FlushProgramGrid 的字符串比对也匹配。</summary>
        private static string NoSwitch => I18n.T("不切换", "No switch");

        /// <summary>编辑副本（V1.12.28 窗口禁用）：与 _map 同下标表示"该窗口是否启用"，确定时整体写回。</summary>
        private readonly List<bool> _enabled;

        /// <summary>确定时写回的启用列表目标（DisplayConfig.WindowEnabled 的引用）</summary>
        private readonly List<bool> _enabledTarget;

        /// <summary>相机配置列表（V1.12.25，主配置引用，确定时把各自映射写回）</summary>
        private readonly List<CameraConfig> _cameras;

        /// <summary>每台相机的"点位→程序号"编辑副本（V2.8 起按型号分表，见 BuildProgramGrid）：
        /// 外层下标与 _cameras 对齐；内层 Dictionary 的 key=产品型号名（V2.12.x 起恒为真实型号，
        /// 不再有 ""="默认不区分型号"槽——该功能已移除），value=该型号下的点位→程序号表。</summary>
        private readonly List<Dictionary<string, List<StationProgramItem>>> _programEdits;

        /// <summary>全局产品型号候选列表（构造传入，AppConfig.ProductModels，界面型号下拉候选）。</summary>
        private readonly List<string> _productModels;

        /// <summary>当前程序映射区正在编辑的型号（V2.12.x 起恒为真实型号，无"默认"项；
        /// 打开时默认=第一台相机的第一个有效型号，见 BuildProgramGrid）。</summary>
        private string _programModel = "";

        private int _rows;   // 矩阵行数（与主界面一致；切型号会随点位表重算）
        private int _cols;   // 矩阵列数（切型号会随点位表重算）

        /// <summary>是否自适应模式（V2.12.0；V2.14.18 窗口总数两模式不再一致——只自适应=点位数、
        /// 非自适=行列乘积含空窗口，见 ResolveLayout）：自适应时矩阵行列是否按点位自动算。</summary>
        private readonly bool _autoFit;

        /// <summary>当前产品型号（V2.12.0，构建传入：用于初始化矩阵铺排与点位表解析）。</summary>
        private readonly string _productModel;

        /// <summary>当前矩阵正在铺排用的产品型号（V2.12.1）：初始=构建传入当前型号，
        /// 用户在"相机程序映射区"型号下拉切型号时矩阵跟随重建（见 ApplyMatrixForModel）。</summary>
        private string _matrixModel;

        /// <summary>用户手填行列（V2.12.1）：非自适下作为"排列宽度/行数"的形状基准，切型号重建沿用。</summary>
        private readonly int _manualRows;
        private readonly int _manualCols;

        /// <summary>窗口控件总数（V2.14.18）：= DisplayConfig.ResolveLayout.windowCount（自适应=各相机
        /// 按当前矩阵型号点位表条目数之和；非自适=行列乘积，点位不够时多出的格子=空窗口，见类头注释；
        /// 切型号会重算）。矩阵格子数 = rows×cols = _windowCount（自适下尾部缺格留空不建格）。</summary>
        private int _windowCount;

        /// <summary>格子控件矩阵（行×列），Tag 存格子序号（0 起）。V2.18.21 起为双层自绘控件
        /// （固定序号徽标 + 可拖动点位胶囊），取代旧的单行文本 Button。</summary>
        private WindowSlotCell[,] _cells;

        /// <summary>当前选中的格子序号（-1 = 未选中）；用于"禁用/启用"定位。</summary>
        private int _selectedIdx = -1;

        /// <summary>当前相机映射区正在编辑哪台相机（cmbCamera 下标，-1=还没选）</summary>
        private int _programCamIdx = -1;

        /// <summary>全量型号候选（_productModel ∪ _productModels，型号候选过滤的原始集合，见 BuildProgramGrid）。</summary>
        private List<string> _allModels = new List<string>();

        /// <summary>全量相机下标列表（1:1 对应 _cameras，cmbCamera 的恒定候选——单向下拉里相机恒列全量）。</summary>
        private List<int> _allCameraIdx = new List<int>();

        /// <summary>cmbCamera 当前位置 → 相机下标 的映射（V2.14.x 单向联动后相机下拉恒列全量、位置=相机下标，
        /// 但保留这张换算表更安全——未来若再加过滤不破坏 SelectedIndex 换算，见 PopulateCameraItems）。</summary>
        private List<int> _cameraPositions = new List<int>();

        /// <summary>ApplySelections 重建下拉期间置 true，抑制 SelectedIndexChanged 重入（避免重建时事件连环触发）。</summary>
        private bool _syncing;

        /// <summary>
        /// 型号变更通知回调（V2.12.x，延迟生效）：用户在程序映射区型号下拉里切型号时触发（传新型号名）。
        /// 现在上游（SettingsForm）只在回调里同步设置页"产品型号"下拉（OnSave 写 _cfg.ProductModel），
        /// **不实时切主界面运营型号**——MainForm 的标题栏型号/窗口矩阵/协调器统一等用户点【保存】后
        /// ApplyRuntimeConfig 刷新（避免配置对话框里翻型号时主界面矩阵跟着乱跳）。为 null 时不回调。
        /// </summary>
        private readonly Action<string> _onModelChanged;

public WindowPointForm(List<int> targetMap, int rows, int cols, List<CameraConfig> cameras,
            List<bool> enabledTarget, List<string> productModels, bool autoFit, string productModel,
            List<ModelWindowPointMap> windowPointMaps, Action<string> onModelChanged = null)
        {
            // 注意：targetMap（WindowStationMap）参数仍接收但 V2.12.1 起不再写回（点位由相机点位表
            // 决定），保留参数仅为兼容调用方签名；本窗体实际落盘的只有 WindowEnabled + 相机点位表
            // + V2.13 的窗口↔点位独立映射（windowPointMaps，见 _windowPointMapsTarget）。
            _cameras = cameras ?? new List<CameraConfig>();
            _productModels = productModels ?? new List<string>();
            _autoFit = autoFit;
            _productModel = productModel ?? "";
            _onModelChanged = onModelChanged;
            _windowPointMapsTarget = windowPointMaps ?? new List<ModelWindowPointMap>();

            // 矩阵当前铺排用的产品型号（V2.12.1）：初始=构建传入的当前运营型号；之后用户在下部
            // "相机程序映射区"型号下拉里切型号时矩阵跟随重建（见 cmbModel.SelectedIndexChanged）。
            _matrixModel = _productModel;
            _manualRows = Math.Max(1, rows);
            _manualCols = Math.Max(1, cols);

            // 统一布局（V2.12.1；V2.14.18 语义更新）：窗口总数 = ResolveLayout.windowCount——
            // 自适应 = 各相机按当前型号点位表条目和、行列自动算（非自适行列不足自动补行）；
            // 非自适 = 手填行×列（放不下点位自动补行，windowCount=rows×cols，点位不够多出空窗口）。
            var layout = DisplayConfig.ResolveLayout(_cameras, _matrixModel, _autoFit, _manualRows, _manualCols);
            _rows = layout.rows;
            _cols = layout.cols;
            _windowCount = layout.windowCount;

            // 复制一份窗口映射作为编辑副本：V2.12.1 起仅作历史兼容保留（点位由相机点位表决定，
            // 运行时/显示/存图均不读取本表，见 DisplayConfig.WindowStationMap 注释），长度照常对齐。
            // 空安全：targetMap 被配置手改成 null 时按空表兜底。
            _map = new List<int>(targetMap ?? new List<int>());
            // 长度兜底：调用方已对齐（ConfigStore.EnsureStationMap），这里再保一层，防止越界。
            // 自适应下 _map 不参与存图（存图点位=全局窗口编号），仅作格子上坐标对齐参考。
            int total = _windowCount;
            while (_map.Count < total) _map.Add(_map.Count + 1);
            if (_map.Count > total) _map.RemoveRange(total, _map.Count - total);

            // 复制一份"窗口是否启用"编辑副本（V1.12.28）：确定时写回 enabledTarget
            _enabledTarget = enabledTarget ?? new List<bool>();
            _enabled = new List<bool>(_enabledTarget);
            while (_enabled.Count < total) _enabled.Add(true);
            if (_enabled.Count > total) _enabled.RemoveRange(total, _enabled.Count - total);

            // V2.13：为当前铺排型号 seed 窗口↔点位编辑副本（默认=前上相机后下相机铺排）。
            // 若目标配置里已有该型号的已编辑映射（长度=该型号窗口总数），载入继续编辑——
            // 保证"上次改过的点位/交换"下次打开还能看到、能再改。
            // 【V2.14.x 修复"取消也生效"】目标配置（WindowPointMaps）里的 Points 是持久化引用，
            // 必须深拷贝一份当编辑副本。若直接引用它，SwapCells/EditSelectedPoint/ResetAll
            // 的改动会立刻污染配置——用户点【取消】点位改动照样生效、后续设置页保存照落盘
            // （WindowEnabled/_programEdits 本来就是副本，唯独这里漏了拷贝）。
                var defMap = DisplayConfig.DefaultWindowPointMap(_cameras, _matrixModel, _windowCount);
            var seed = _windowPointMapsTarget.FirstOrDefault(x => x != null
                && string.Equals(x.ModelName, _matrixModel, StringComparison.OrdinalIgnoreCase));
            if (seed != null && seed.Points != null && seed.Points.Count == defMap.Count)
                _windowPointEdits[_matrixModel] = ClonePoints(seed.Points);
            else
                _windowPointEdits[_matrixModel] = defMap;

            // 每台相机复制一份"点位→程序号"编辑副本（V2.8 起按型号分表；V2.12.x 起不再含
            // ""=默认表槽，界面型号下拉不再提供"默认（不区分型号）"项，StationPrograms 旧默认表
            // 仅作无型号回退、确定时不写回不碰它，防止误清空老数据）：
            //  key=真实型号名，对应 ModelStationPrograms 里同名型号表。改的是副本，点确定才写回原配置。
            _programEdits = new List<Dictionary<string, List<StationProgramItem>>>();
            foreach (var cam in _cameras)
            {
                var dict = new Dictionary<string, List<StationProgramItem>>(StringComparer.OrdinalIgnoreCase);
                // 各型号表（ModelStationPrograms）
                if (cam.ModelStationPrograms != null)
                {
                    foreach (var m in cam.ModelStationPrograms)
                    {
                        if (m == null || string.IsNullOrWhiteSpace(m.ModelName)) continue;
                        if (!dict.ContainsKey(m.ModelName))
                            dict[m.ModelName] = CloneTable(m.Programs);
                    }
                }
                _programEdits.Add(dict);
            }

            InitializeComponent();      // 先解析设计器里的静态控件
            // V2.18.21：控件建好立刻给自动补的 32px 标题栏整体腾位（纯绝对定位窗必须自己腾，
            // 见方法注释）。必须早于一切 ApplyHintHeightForLanguage 调用（其布局基准已按 +32 起算），
            // 否则会"先按腾位后坐标摆好、再被 MakeRoom 二次下移"。
            MakeRoomForAutoHeader();
            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision，
            // 与桌面快捷方式/资源管理器图标同一来源，见 Utils\AppIcon 类注释）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;
            // V2.18.21 格子动画定时器（由 V2.14.21 的"一次性 1600ms 闪烁"改造）：
            // 80ms 一跳，驱动 ① 交换完成绿的呼吸脉冲（20 跳 ≈ 1600ms 后自动熄灭）；
            // ② 拖拽目标格的呼吸边框。只在有动画时 Start，空转零开销。
            // 【为什么用 sin 呼吸而不是简单闪烁】sin 的明暗/粗细连续变化看着更"活"，
            // 不会像频闪那样刺眼；Pulse 只传 0~1 相位，具体画法由 WindowSlotCell 决定。
            _flashTimer = new Timer { Interval = 80 };
            _flashTimer.Tick += (s, e) => OnPulseTick();
            FormClosed += (s, e) =>
            {
                _flashTimer?.Stop();
                _flashTimer?.Dispose();
                _flashTimer = null;
                if (_dragGhost != null)
                {
                    Controls.Remove(_dragGhost);
                    _dragGhost.Dispose();
                    _dragGhost = null;
                }
                _cellTip?.Dispose();
                _cellTip = null;
                // 字体放在 ghost 之后释放：ghost 绘制时引用它，顺序反了会用到已释放对象。
                _cellFont?.Dispose();
                _cellFont = null;
            };
            // 格子统一字体（8pt 粗体：两层结构里序号徽标 7.5pt、点位胶囊 8pt，由控件再派生）；
            // 悬停提示统一一个 ToolTip 实例（避免每个格子建一个 ToolTip 句柄）。
            _cellFont = new Font("Microsoft YaHei", 8F, FontStyle.Bold);
            _cellTip = new ToolTip { InitialDelay = 450, ReshowDelay = 200, AutoPopDelay = 4000 };
            // DataError 兜底：DataGridViewComboBoxCell 单元格值不在下拉候选里时（旧配置里非法点位/
            // 程序号、切型号窗口期 _matrixModel 与 _programModel 不一致等边界），DataGridView 默认会
            // 弹"值无效"异常对话框。ReloadProgramGrid 已把候选补齐/规范化，这里再兜底吞掉漏网的，
            // 保证打开对话框不弹窗；该行数据仍保留，用户编辑该行自然修正。
            dgvPrograms.DataError += (s, e) => e.ThrowException = false;
            // 选中行醒目高亮（V2.15.x）：DataGridViewComboBoxColumn 的 ComboBox 渲染引擎会用自己的
            // 白色背景覆盖 DefaultCellStyle.SelectionBackColor，导致选中行几乎看不出高亮。
            // 用 CellPainting 在所有单元格绘制之前先铺一层蓝色背景，确保选中行整行醒目可见。
            // V2.15.23 修复：移除 e.AdvancedBorderStyle == null 检查，该条件在 ComboBox 编辑状态下
            // 为 null，导致编辑中的单元格无法绘制蓝色高亮背景。
            dgvPrograms.CellPainting += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                if (e.PaintParts == DataGridViewPaintParts.None) return;
                bool isCurrentRow = dgvPrograms.CurrentRow != null && e.RowIndex == dgvPrograms.CurrentRow.Index;
                if (isCurrentRow && e.ColumnIndex >= 0)
                {
                    using (var brush = new SolidBrush(SystemColors.Highlight))
                        e.Graphics.FillRectangle(brush, e.CellBounds);
                    e.Paint(e.ClipBounds, DataGridViewPaintParts.ContentForeground);
                    e.Handled = true;
                }
            };
            // V2.15.x 下拉列禁手输（EditingControlShowing）：把编辑态的下拉框切成 DropDownList，
            // 用户只能从候选里选、不能键盘敲。
            // 【为什么必须加】DataGridViewComboBoxCell 的编辑控件默认是可输入的 ComboBox，
            // 手敲的文本若不在候选里，提交时 DataGridView 判定"值无效"→ 单元格回退成候选第一项
            // （程序号第一项就是"不切换"）。切成 DropDownList 后提交值恒等于候选里的某一项，
            // 从源头上杜绝"改完的值被悄悄回退"（配合下面"候选与值全用字符串"的改动）。
            // 注意：切 DropDownList 会清掉编辑控件的选中项，所以切完要把原来的选中项还原回去，
            // 否则一点开下拉就是空选、看着像"程序号丢了"。
            // V2.15.x 下拉列禁手输（EditingControlShowing）：把编辑态的下拉框切成 DropDownList，
            // 用户只能从候选里选、不能键盘敲。
            // 【为什么必须加】DataGridViewComboBoxCell 的编辑控件默认是可输入的 ComboBox，
            // 手敲的文本若不在候选里，提交时 DataGridView 判定"值无效"→ 单元格回退成候选第一项
            // （程序号第一项就是"不切换"）。切成 DropDownList 后提交值恒等于候选里的某一项，
            // 从源头上杜绝"改完的值被悄悄回退"（配合下面"候选与值全用字符串"的改动）。
            // 注意：切 DropDownList 会清掉编辑控件的选中项，所以切完要把原来的选中项还原回去，
            // 否则一点开下拉就是空选、看着像"程序号丢了"。
            dgvPrograms.EditingControlShowing += (s, e) =>
            {
                var combo = e.Control as ComboBox;
                if (combo == null || combo.DropDownStyle == ComboBoxStyle.DropDownList) return;
                object current = combo.SelectedItem;
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                if (current != null && combo.Items.Contains(current)) combo.SelectedItem = current;
            };
            // V2.15.23：ComboBox 编辑态背景色对齐选中行高亮（系统高亮蓝）。
            // 问题：CellPainting 绘制的蓝色背景会被 ComboBox 编辑控件覆盖（ComboBox 自带白色背景），
            // 导致"点位/程序号"列在编辑中看不到蓝色高亮。解决：CellBeginEdit 时把编辑控件的
            // BackColor/ForeColor 设为系统高亮色，CellEndEdit 恢复默认，确保编辑态整行视觉一致。
            dgvPrograms.CellBeginEdit += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var dgv = s as DataGridView;
                if (dgv == null || dgv.CurrentCell == null) return;
                var combo = dgv.EditingControl as ComboBox;
                if (combo != null)
                {
                    combo.BackColor = SystemColors.Highlight;
                    combo.ForeColor = SystemColors.HighlightText;
                }
            };
            dgvPrograms.CellEndEdit += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var dgv = s as DataGridView;
                if (dgv == null) return;
                // 编辑结束后恢复 ComboBox 背景色
                var combo = dgv.EditingControl as ComboBox;
                if (combo != null)
                {
                    combo.BackColor = SystemColors.Window;
                    combo.ForeColor = SystemColors.ControlText;
                }
                // 强制重绘当前行，确保 CellPainting 绘制的蓝色高亮正确显示
                dgv.InvalidateRow(e.RowIndex);
            };
            BuildMatrix();              // 按 _rows×_cols 动态生成窗口格子按钮
            BuildProgramGrid();         // 初始化相机程序映射区：下拉 + 表格列
            WireEvents();               // 挂按钮/格子交互
            RefreshCells();             // 首次填充"编号 + 相机·点位"文字
            ApplyLanguage();            // V2.15.0 国际化：按当前语言初始化文本
            ApplyTheme();               // V2.16.2 深色模式：打开瞬间按当前主题上色（模态期间主题不变，无需订阅事件）
            // V2.18.13：弹窗圆角化（本窗无自绘横幅标题栏 → 自动补一条蓝色标题栏+关闭钮）。
            // 腾位已在 InitializeComponent 之后完成（MakeRoomForAutoHeader），这里补标题栏即可。
            UiRound.MakeFormRound(this);
            // 首次布局校准：lblHint.Text 与设计器默认值相同 → TextChanged 不触发，
            // 这里显式调一次，保证中文默认布局 + lblHint 的悬停 ToolTip 一定就位。
            ApplyHintHeightForLanguage();
        }

        /// <summary>
        /// V2.18.21：给 <see cref="UiRound.MakeFormRound"/> 自动补的 32px 标题栏整体腾位置。
        /// <para><b>为什么必须自己腾（实测坐实）</b>：本窗是纯绝对定位（顶层控件全是 Dock=None），
        /// 而库的 <c>ShiftTopContentDown</c> 只把"顶边 &lt; 32"的控件下移——结果只有 lblHint
        /// （Y=14→46）被挪，矩阵仍从 64 开始 → lblHint 两行提示的下半行被 pnlMatrix 压住
        /// （截图实拍：第二行完全看不见），且标签与矩阵重叠 24px。</para>
        /// <para><b>做法（与 DirTreeEditForm.MakeRoomForAutoHeader 同口径）</b>：
        /// 客户区高度 += 标题栏高、所有 Dock=None 顶层控件 Top += 标题栏高。
        /// 相对间距完全不变；标题栏 Dock=Top 恰好占掉新增的 32px。
        /// <b>必须在 MakeFormRound 之前调用</b>（否则库还会再挪一次 lblHint）。</para>
        /// </summary>
        private void MakeRoomForAutoHeader()
        {
            const int barHeight = 32;
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + barHeight);
            foreach (Control c in Controls)
            {
                if (c.Dock == DockStyle.None) c.Top += barHeight;
            }
        }

        /// <summary>
        /// 按某产品型号重建窗口矩阵（V2.12.1）：窗口总数/行列随型号点位表变化（U171=上17+下4=21 窗、
        /// Z121=上18+下3=21 窗…，V2.15.21 上相机点位表更新后两型号窗口数一致），切型号必须重建
        /// TableLayoutPanel，否则矩阵跟不上新型号（用户实测的
        /// "切型号后矩阵不刷新"bug 的根治）。步骤：重算布局 → _map/_enabled 重新对齐（保留已有的
        /// 禁用状态，按窗口号前缀截断）→ BuildMatrix 重建格子 → RefillStationColumn（点位列候选
        /// 随矩阵点位更新）→ RefreshCells。
        /// 行列形状：非自适沿用进入对话框时传入手填行列（_manualRows/_manualCols），自适自动算。
        /// </summary>
        private void ApplyMatrixForModel(string model)
        {
            _matrixModel = model ?? "";
            var layout = DisplayConfig.ResolveLayout(_cameras, _matrixModel, _autoFit, _manualRows, _manualCols);
            _rows = layout.rows;
            _cols = layout.cols;
            _windowCount = layout.windowCount;
            while (_map.Count < _windowCount) _map.Add(_map.Count + 1);
            if (_map.Count > _windowCount) _map.RemoveRange(_windowCount, _map.Count - _windowCount);
            while (_enabled.Count < _windowCount) _enabled.Add(true);
            if (_enabled.Count > _windowCount) _enabled.RemoveRange(_windowCount, _enabled.Count - _windowCount);

            // V2.13：切型号后必须为新型号 seed 窗口↔点位编辑副本（长度=新型号窗口总数）。
            // 缺省（首次切到该型号）按默认铺排补，已有该型号编辑表（长度正确）则保留继续编辑，
            // 长度不对（点位表增删）回退默认铺排防越界。
            // 【V2.14.x】载入已编辑映射时同样深拷贝（见构造处注释：直接引用会让"取消"也生效）。
            if (!_windowPointEdits.ContainsKey(_matrixModel))
            {
            var defMap = DisplayConfig.DefaultWindowPointMap(_cameras, _matrixModel, _windowCount);
                var found = _windowPointMapsTarget.FirstOrDefault(x => x != null
                    && string.Equals(x.ModelName, _matrixModel, StringComparison.OrdinalIgnoreCase));
                if (found != null && found.Points != null && found.Points.Count == defMap.Count)
                    _windowPointEdits[_matrixModel] = ClonePoints(found.Points);
                else
                    _windowPointEdits[_matrixModel] = defMap;
            }

            _selectedIdx = -1;
            BuildMatrix();
            RefillStationColumn();
            RefreshCells();
        }

        /// <summary>
        /// 动态生成窗口矩阵：与主界面 TableLayoutPanel 一样按百分比等分。
        /// 每个格子是 <see cref="WindowSlotCell"/>（V2.18.21 双层视觉：固定序号槽位 + 可拖动点位胶囊），
        /// Tag 存序号。只生成 _windowCount 个格子（V2.14.18：非自适 _windowCount=行×列、全生成
        /// （含空窗口占位）；自适应 _windowCount=相机点位和，布局网格 rows×cols 中尾部多出的空格子
        /// 不生成、保持空白）。
        /// <para><b>拖拽换位（V2.18.21）</b>：左键按下有点位的格子 → 移动超过系统拖拽阈值进入拖动
        /// （点位胶囊变虚线"移动中"、ghost 跟随鼠标）→ 移到另一格上方（目标格浅蓝呼吸）→ 松手调
        /// SwapCells 交换。空窗口不能拖出、但可以接（拖进去即占用）。
        /// 未超过阈值就松手 = 普通单击（选中/取消选中），供"编辑点位/禁用启用"定位。</para>
        /// </summary>
        private void BuildMatrix()
        {
            var grid = tblMatrix;
            grid.Controls.Clear();
            grid.ColumnCount = _cols;
            grid.RowCount = _rows;
            grid.ColumnStyles.Clear();
            grid.RowStyles.Clear();
            for (int c = 0; c < _cols; c++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / _cols));
            for (int r = 0; r < _rows; r++)
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / _rows));

            _cells = new WindowSlotCell[_rows, _cols];
            for (int idx = 0; idx < _windowCount; idx++)
            {
                int r = idx / _cols, c = idx % _cols;
                int cur = idx; // 闭包锁定当前序号，避免循环变量被所有事件共享
                var b = new WindowSlotCell
                {
                    Dock = DockStyle.Fill,
                    Margin = new Padding(4),
                    Font = _cellFont,      // 控件内部按字体族再建 7.5/8pt 副本（只释放自己的）
                    Tag = cur
                };
                // 拖拽三事件（手工状态机，不用原生 DragDrop：矩阵内换位不需要跨进程数据交换，
                // 原生 DragDrop 的拖影是系统图标、做不出"点位胶囊幽灵"的视觉）。
                b.MouseDown += (s, e) => OnCellMouseDown(cur, b, e);
                b.MouseMove += (s, e) => OnCellMouseMove(cur, e);
                b.MouseUp += (s, e) => OnCellMouseUp(cur, b, e);
                // 意外丢失鼠标捕获（Alt+Tab、系统弹窗、切窗口）时立即收尾，
                // 否则 ghost 会永远挂在鼠标旁边。主动释放时 _dragging 已先置 false（见 EndDrag）。
                b.MouseCaptureChanged += (s, e) =>
                {
                    if (_dragging && !b.Capture) EndDrag(true);
                };
                _cellTip?.SetToolTip(b, I18n.T(
                    "按住点位胶囊拖到另一个窗口即可换位；单击选中，右键禁用/启用。",
                    "Hold the point pill and drag it onto another window to swap; click to select, right-click to disable/enable."));
                _cells[r, c] = b;
                grid.Controls.Add(b, c, r);
            }
        }

        /// <summary>
        /// 初始化相机程序映射区（V1.12.25；V2.8 加型号维度；V2.12.x 移默认项；V2.14.x 改单向联动）：
        ///   - 相机下拉【恒列所有相机】（不再过滤）；型号下拉【联动候选】＝当前所选相机"有点位"的
        ///     型号（该相机没点位的型号不出现）——选择顺序固定"先选相机 → 再选型号"（单向），
        ///     选型号不再反过去过滤/跳转相机，避免双向互相牵扯；
        ///   - 打开时相机默认=第一台相机、型号默认=主界面当前型号
        ///     （不在该相机候选里则用其第一个有效型号）；切型号经 onModelChanged 回调只同步设置页型号
        ///     （延迟生效，不实时切主界面运营型号）；
        ///   - DataGridView 两列：点位 / 相机程序号（V1.12.26 起下拉选择，不必手输）；
        ///   - 选中某台相机 + 某型号时把该组合的编辑副本灌进表格。
        /// 【下拉可选项·V1.12.26 澄清；V2.14.18 更新】点位列＝相机点位表里的点位号（候选来自
        ///   `ProgramsFor(型号)`，与窗口数无关；窗口矩阵里每个窗口对一个点位或空窗口，映射表长度=窗口数）；
        ///   程序号列＝相机侧程序库（"不切换"+0~127，程序数量和编号
        ///   由相机实际装的程序决定、与窗口数量无关，现场动态选）。
        /// 【型号过滤的边界】若某相机在任何型号下都没有点位（未配任何点位表），候选会回退全量——
        ///   保证下拉永不为空、界面可用。
        /// </summary>
        private void BuildProgramGrid()
        {
            // 全量候选（型号过滤的原始集合）：
            //   相机 = 所有相机（_allCameraIdx，1:1 对应 _cameras，恒作相机下拉候选）；
            //   型号 = 全局产品型号列表（AppConfig.ProductModels）+ 当前运营型号（_productModel，
            //           即主界面标题栏 cmbModel 的选中值，来自 SettingsForm 传入。主界面候选是预置三型号，
            //           与本窗体候选不同源，先把当前型号加进去保证能选中、能编辑到这张表，重复值去重）。
            _allCameraIdx = new List<int>();
            for (int i = 0; i < _cameras.Count; i++) _allCameraIdx.Add(i);
            _allModels = new List<string>();
            if (!string.IsNullOrWhiteSpace(_productModel)) _allModels.Add(_productModel);
            foreach (var m in _productModels)
                if (!string.IsNullOrWhiteSpace(m) && !_allModels.Contains(m)) _allModels.Add(m);

            // 单向联动初始值：相机默认 = 第一台相机（_cameras[0]，现场=上相机）；型号默认 = 优先主界面
            // 当前型号（_productModel，打开时与 MainForm 标题栏 cmbModel 对齐），若该型号不在第一台
            // 相机的有效候选里（该相机没有它的点位），回退到该相机候选的第一个选项。之后切相机时
            // 型号候选随相机过滤（SyncModelForCamera），切型号不再影响相机下拉——单向。
            int initCam = _allCameraIdx.Count > 0 ? _allCameraIdx[0] : -1;
            var initModels = ModelCandidatesFor(initCam);
            string initModel = !string.IsNullOrWhiteSpace(_productModel) && initModels.Contains(_productModel)
                ? _productModel                                     // 主界面当前型号可用 → 对齐主界面
                : (initModels.Count > 0 ? initModels[0] : "");      // 否则该相机第一个有效型号
            string modelSel = SyncModelForCamera(initCam, initModel);
            _programCamIdx = initCam;
            _programModel = modelSel;
            // 填充两个下拉（此时 WireEvents 尚未挂，SelectedIndex 赋值不会触发联动回调，安全）
            PopulateCameraItems(initCam);
            PopulateModelItems(modelSel);

            // 点位下拉候选：以【窗口映射的点位】为准（数量=窗口数；点位默认=窗口编号，改也只是互换或个别调整）。
            // 为什么不再加"所有相机已配点位"当候选（V1.12.26 澄清）：点位数量应能被窗口数量确定，
            // 混入异常点位会让下拉多出不存在的点位号。此处仅兜底追加"已配但窗口里没有"的存量点位
            // （老数据），保证下拉里已配置的行仍能显示/重选，正常情况集合就等于窗口映射点位。
            RefillStationColumn();

            // 程序号下拉候选："不切换"（-1，保持相机当前程序，等价于该点位未配映射）+ 0~127。
            // 注意：程序号数量和具体编号是【相机侧程序库】定的，与窗口数量无关——相机装了几个程序、
            // 编号是多少（可跳过不连续），现场就在这 0~127 全集里动态选，配几行就是几个程序。
            // 0 也是合法程序号（相机 P000），必须能选到；"不切换"解析为 -1。
            // 【V2.15.x 候选一律用字符串，红线】候选里"一个字符串 + 一堆 int"是"改完程序号显示回退成
            // 不切换"的根因：DataGridView 提交下拉编辑时把值转成了字符串"5"，而候选里存的是 int 5，
            // 二者对不上 → DataGridView 判"值无效"→ 单元格回退成候选第一项（第一项恰好是"不切换"）。
            // 候选和单元格值【全部用字符串】后，提交值 = 候选里的同一字符串，永远不会判无效。
            colProgram.Items.Clear();
            colProgram.Items.Add(NoSwitch);
            for (int p = 0; p <= 127; p++) colProgram.Items.Add(NumText(p));

            if (_cameras.Count > 0)
            {
                // 相机候选已按联动填充、_programCamIdx 已同步，此处显式灌入表格（构造时事件未挂，需手动调一次）
                ReloadProgramGrid();
            }
            if (_cameras.Count == 0)
            {
                dgvPrograms.Enabled = false;
                btnAddProg.Enabled = false;
                btnDelProg.Enabled = false;
            }
        }

        /// <summary>
        /// 型号候选列表：= 当前相机（camIdx）"有点位"的型号
        /// （该相机 ProgramsFor(型号).Count>0）。边界：该相机在任何型号下都没点位时回退全量型号。
        /// 【V2.14.x 单向联动】型号候选只由"所选相机"决定；相机候选恒列所有相机（见 PopulateCameraItems），
        /// 不再反过来由型号过滤相机。
        /// </summary>
        private List<string> ModelCandidatesFor(int camIdx)
        {
            var list = new List<string>();
            if (camIdx >= 0 && camIdx < _cameras.Count)
            {
                var cam = _cameras[camIdx];
                foreach (var m in _allModels)
                    if (cam != null && cam.ProgramsFor(m).Count > 0) list.Add(m);
            }
            return list.Count > 0 ? list : new List<string>(_allModels);
        }

        /// <summary>
        /// 单向联动收敛（V2.14.x 起替代 V2.12.x 的双向 SyncDropDowns）：只按"当前相机"过滤并收敛
        /// 【型号】候选。用户选择顺序固定 = 先选相机 → 型号下拉只列该相机有点位的型号。具体：preferModel
        /// （当前选中型号）若还在新相机候选里就原样保留，否则自动落到该相机第一个有效型号（不可能出现
        /// 无效组合，如"上相机+Z121"这种该相机没有点位的型号根本不会出现在候选里）。切型号不再反过去
        /// 过滤/跳转相机下拉——单向，避免双向过滤时"选型号把相机跳走"的困惑。
        /// </summary>
        private string SyncModelForCamera(int camIdx, string preferModel)
        {
            var models = ModelCandidatesFor(camIdx);
            return models.Contains(preferModel) ? preferModel : (models.Count > 0 ? models[0] : "");
        }

        /// <summary>把收敛后的 (相机,型号) 落到两个下拉。_syncing 抑制事件重入（重建下拉期间
        /// 的 SelectedIndex 变化不再触发 SelectedIndexChanged，由调用方统一 ReloadProgramGrid 与
        /// 矩阵/上层同步）。</summary>
        private void ApplySelections(int camIdx, string model)
        {
            _syncing = true;
            try
            {
                _programCamIdx = camIdx;
                _programModel = model;
                PopulateCameraItems(camIdx);
                PopulateModelItems(model);
            }
            finally { _syncing = false; }
        }

        /// <summary>重建相机下拉：恒列【所有相机】（单向联动，相机候选不再被型号过滤），选中
        /// selectedCam（相机下标）。同时维护 _cameraPositions 映射（位置→相机下标），供 SelectedIndexChanged
        /// 换算用——当前恒为全量下标（位置=相机下标），保留映射代码以便未来再过滤时不破坏换算。
        /// 注：cmbModel.SelectedIndexChanged 与 cmbCamera.SelectedIndexChanged 都依赖本方法重建相机下拉。</summary>
        private void PopulateCameraItems(int selectedCam)
        {
            var list = new List<int>(_allCameraIdx);
            _cameraPositions = list;
            cmbCamera.Items.Clear();
            foreach (int ci in list)
            {
                var cam = _cameras[ci];
                // V2.13.4：无名称时优先 CameraId 真编号、其次行序，与设置页第一列一致
                string name = string.IsNullOrWhiteSpace(cam.Name)
                    ? (cam.CameraId > 0 ? I18n.T($"相机{cam.CameraId}", $"Cam{cam.CameraId}") : I18n.T($"相机{ci + 1}", $"Cam{ci + 1}"))
                    : cam.Name;
                cmbCamera.Items.Add($"{name}  {cam.IpAddress}");
            }
            int idx = list.IndexOf(selectedCam);
            if (idx < 0 && list.Count > 0) idx = 0;
            if (idx >= 0) cmbCamera.SelectedIndex = idx;
        }

        /// <summary>按当前相机（_programCamIdx）候选重建型号下拉（只列该相机有点位的型号，单向），
        /// 并选中 selectedModel。型号候选是字符串（型号名本身），SelectedItem 即型号，无需额外位置映射。</summary>
        private void PopulateModelItems(string selectedModel)
        {
            var list = ModelCandidatesFor(_programCamIdx);
            cmbModel.Items.Clear();
            foreach (var m in list) cmbModel.Items.Add(m);
            int idx = list.IndexOf(selectedModel);
            if (idx < 0 && list.Count > 0) idx = 0;
            if (idx >= 0) cmbModel.SelectedIndex = idx;
        }

        /// <summary>重建"点位列"下拉候选（V2.12.1）：点位由【相机点位表】唯一决定，候选 = 当前矩阵型号
        /// （_matrixModel）下各相机点位表里的点位号 ∪ 历史 _map 兜底（老配置），保证下拉里已配行仍能
        /// 重选。构造与 ApplyMatrixForModel（切型号）都会调用——型号变了点位集合跟着变。</summary>
        private void RefillStationColumn()
        {
            var set = new SortedSet<int>();
            foreach (var cam in _cameras)
            {
                if (cam == null) continue;
                foreach (var it in cam.ProgramsFor(_matrixModel))
                    if (it != null && it.StationNo >= 1) set.Add(it.StationNo);
            }
            foreach (var s in _map) if (s >= 1) set.Add(s);   // 历史兼容兜底（V2.12.1 起 _map 已退役）
            // 候选一律字符串（同 BuildProgramGrid 的红线注释：int 候选会让编辑后的值判为无效并回退）
            colStation.Items.Clear();
            foreach (var s in set) colStation.Items.Add(NumText(s));
            // 【V2.15.x 重建候选必须保号】Items 一清空，表格里"不在新候选里"的行会被 DataGridView
            // 判无效并回退成候选第一项（点位列第一项=最小点位号）——切型号时用户配好的点位会被悄悄
            // 改成别的号、点确定还会写进配置。这里把表格现有值补回候选，保证任何值都能原样显示。
            EnsureGridValuesInCandidates();
        }

        /// <summary>int → 下拉候选文本（固定用不变文化，避免某些数字格式被加千分位/本地化）。</summary>
        private static string NumText(int n)
        {
            return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 把表格里现有的单元格值补进对应列的下拉候选（V2.15.x）。
        /// 【为什么需要】DataGridViewComboBoxCell 规定"单元格值必须能在候选里找到"，找不到就判
        /// "值无效"并把单元格回退成候选第一项（详见 BuildProgramGrid 里的红线注释）。而本窗体有两个
        /// 地方会整表重建候选：RefillStationColumn（切型号/建窗体）与列候选补值。重建后表格里那些
        /// "新候选没有"的历史值（老配置留下来的点位、手改 appconfig 的越界程序号）就会被悄悄改掉。
        /// 补一项候选没有任何副作用（下拉多一个可选项而已），却能保住用户配的值不被篡改。
        /// </summary>
        private void EnsureGridValuesInCandidates()
        {
            foreach (DataGridViewRow row in dgvPrograms.Rows)
            {
                if (row == null || row.IsNewRow) continue;
                if (row.Cells.Count > 0) EnsureCandidate(colStation, row.Cells[0].Value);
                if (row.Cells.Count > 1) EnsureCandidate(colProgram, row.Cells[1].Value);
            }
        }

        /// <summary>把某个值补进 col 的候选（已存在则不动；按字符串比较，兼容候选里残留的非字符串项）。</summary>
        private static void EnsureCandidate(DataGridViewComboBoxColumn col, object value)
        {
            if (col == null || value == null) return;
            string text = Convert.ToString(value);
            if (text.Length == 0) return;
            foreach (object item in col.Items)
            {
                if (string.Equals(Convert.ToString(item), text, StringComparison.OrdinalIgnoreCase))
                    return;                       // 候选里已有（只比较文本，避免同文本不同类型重复添加）
            }
            col.Items.Add(text);
        }

        /// <summary>当前"相机+型号"组合的编辑槽位表；型号槽不存在时自动建空表（首次切过去即可编辑）。</summary>
        private List<StationProgramItem> _slot()
        {
            var dict = _programEdits[_programCamIdx];
            if (!dict.TryGetValue(_programModel, out var list))
            {
                list = new List<StationProgramItem>();
                dict[_programModel] = list;   // 记住：点确定时要把这个型号的表写回配置
            }
            return list;
        }

        /// <summary>复制一张"点位→程序号"表（编辑副本用，避免直接改到配置对象）。</summary>
        private static List<StationProgramItem> CloneTable(List<StationProgramItem> src)
        {
            var copy = new List<StationProgramItem>();
            if (src != null)
            {
                foreach (var x in src)
                    if (x != null)
                        copy.Add(new StationProgramItem { StationNo = x.StationNo, ProgramNo = x.ProgramNo });
            }
            return copy;
        }

        /// <summary>
        /// 深拷贝一份"窗口↔(相机,点位)映射"表（V2.14.x 新增，编辑副本用）。
        /// 【为什么必须深拷贝】DisplayConfig.WindowPointMaps（目标配置）里的 Points 是持久化引用，
        /// 交换/编辑/恢复默认直接改它会让【取消】也生效（见构造函数注释）；克隆出一份独立列表后，
        /// 所有编辑只落在这份副本上，点【确定】（OnOk 把副本整体赋回目标）才生效。
        /// 【空窗口（V2.14.18）】null 条目（空窗口）必须【原样保留】——不能丢弃，否则副本长度
        /// 变短、与窗口总数不一致，点确定写回后 ResolveWindowPointMap 因长度不匹配回退默认铺排。
        /// </summary>
        private static List<WindowPointItem> ClonePoints(List<WindowPointItem> src)
        {
            var copy = new List<WindowPointItem>();
            if (src != null)
            {
                foreach (var p in src)
                    copy.Add(p == null ? null
                        : new WindowPointItem { CameraId = p.CameraId, StationNo = p.StationNo });
            }
            return copy;
        }

        /// <summary>重新把当前"相机+型号"组合的编辑副本灌入表格（切换相机/型号/增删行后调用）。
        /// 下拉列填值：点位/程序号都放【文本】（NumText），程序号 -1 或超界用"不切换"文案。
        /// 【DataError 防控】DataGridViewComboBoxCell 的单元格值【必须在下拉候选里】，否则渲染时抛
        /// "值无效"的 ArgumentException（现场实测报错）。防三件事：
        ///   ① 程序号 >127（非法，配置越界）统一按"不切换"显示（V2.15.x：同时补进候选，
        ///      保证这个值显示得出来，用户下次能重新选回合法值）；
        ///   ② 点位列值可能来自"该相机某型号编辑副本"，而候选按矩阵型号（_matrixModel）生成——
        ///      打开时 _matrixModel 与程序映射区型号 _programModel 可能不一致（主界面当前型号不在
        ///      第一台相机候选时），点位超出候选。这里逐行把实际点位/程序号**动态补进下拉候选**，
        ///      保证任何值都能显示（下拉多一项无副作用，重选仍可编辑）；
        ///   ③ 仍有漏网的（用户手改配置/边界值）由 dgvPrograms.DataError 兜底吞掉（见构造）。
        /// 【V2.15.x 单元格值一律字符串】与下拉候选保持同类型（见 BuildProgramGrid 红线注释）：
        /// 值类型与候选类型不一致 = DataGridView 判"值无效" → 单元格回退成候选第一项。所以点位/程序号
        /// 都放 NumText 字符串（程序号"不切换"本来就是字符串），读取侧 FlushProgramGrid 用 Convert
        /// .ToString + TryParse 反解，字符串/数字两种值都能吃。</summary>
        private void ReloadProgramGrid()
        {
            if (_programCamIdx < 0 || _programCamIdx >= _programEdits.Count) return;
            dgvPrograms.Rows.Clear();
            foreach (var item in _slot())
            {
                // 程序号：<0（不切换）或 >127（越界）→ "不切换"；其余 0~127 合法放数字文本。
                string prog = (item.ProgramNo < 0 || item.ProgramNo > 127) ? NoSwitch : NumText(item.ProgramNo);
                string station = NumText(item.StationNo);

                // 候选补齐：复制表里有点位/程序号、但当前候选没有 → 动态加入，保证值恒在候选里
                // （见方法注释②③；EnsureCandidate 内部按文本比较，重复项不会加两遍）。
                if (item.StationNo >= 1) EnsureCandidate(colStation, station);
                EnsureCandidate(colProgram, prog);

                dgvPrograms.Rows.Add(station, prog);
            }
        }

        /// <summary>取下拉单元格的文本（null → 空串）：V2.15.x 起值是字符串，老配置残留的 int 也能吃。</summary>
        private static string CellText(DataGridViewCell cell)
        {
            return cell.Value == null ? "" : Convert.ToString(cell.Value).Trim();
        }

        /// <summary>把表格当前内容回存到正在编辑的"相机+型号"编辑副本（切换相机/型号/确定前调用）。
        /// 下拉列取值：V2.15.x 起点位/程序号都是文本（"3"/"5"/"不切换"），反解统一用 TryParse。
        /// 点位非法→跳过该行（该相机不拍这个点位）；程序号选"不切换"/空/非法→-1（不切换）。</summary>
        private void FlushProgramGrid()
        {
            if (_programCamIdx < 0 || _programCamIdx >= _programEdits.Count) return;
            var list = _slot();
            list.Clear();
            foreach (DataGridViewRow row in dgvPrograms.Rows)
            {
                // 点位列：V2.15.x 起值是数字文本（老配置残留 int 也能吃）；未选（null/空）/非法
                // → 跳过该行（该相机不拍这个点位）
                int station;
                string stText = CellText(row.Cells[0]);
                if (!int.TryParse(stText, out station) || station < 1 || station > 9999)
                    continue;
                // 程序号列：只有 0~127 才是合法程序号，"不切换"/空/非法/越界一律算 -1（不切换）。
                // ⚠️ 不能写成 `else if (int.TryParse(text, out program) && (越界)) program = -1;`——
                // TryParse 失败时会把 out 参数置 0，等于把"非法值"悄悄变成程序号 0（相机 P000），
                // 与"不切换"（保持相机当前程序）语义完全不同，现场会表现为乱切程序。
                int program = -1;
                string progText = CellText(row.Cells[1]);
                if (progText.Length > 0 && !NoSwitch.Equals(progText, StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (int.TryParse(progText, out parsed) && parsed >= 0 && parsed <= 127) program = parsed;
                }
                list.Add(new StationProgramItem { StationNo = station, ProgramNo = program });
            }
            // 去重：同一台相机不允许同点位重复（后者覆盖前者，避免映射表里乱）
            var dedup = new Dictionary<int, int>();
            foreach (var item in list) dedup[item.StationNo] = item.ProgramNo;
            list.Clear();
            foreach (var kv in dedup) list.Add(new StationProgramItem { StationNo = kv.Key, ProgramNo = kv.Value });
            list.Sort((a, b) => a.StationNo.CompareTo(b.StationNo));
        }

        /// <summary>
        /// 挂底部按钮 + 相机映射区事件。窗口↔点位区：
        /// 编辑点位 / 恢复默认 / 确定（换位改为直接拖拽，不再有"交换位置"按钮，V2.18.21）；
        /// 相机映射区：切换相机、新增/删除映射行。
        /// （取消按钮的 DialogResult 已在设计器里设好，无需挂线。）
        /// </summary>
        private void WireEvents()
        {
            // V2.13 恢复窗口↔点位手动编辑（自适应/非自适应均可用）：编辑点位/恢复默认；
            // V2.18.21 换位改为拖拽（见 OnCellMouseDown/Move/Up），删除"交换位置"按钮。
            btnEditPoint.Click += (s, e) => EditSelectedPoint();
            btnReset.Click += (s, e) => ResetAll();
            btnDisable.Click += (s, e) => ToggleSelectedDisabled();
            btnOk.Click += (s, e) => OnOk();
            // V2.15.6：lblHint 提示文案一变化就按语言重算高度（V2.18.21 起中英文统一按实测高度、下限 42px）；
            // 挂这里确保任何文案切换（默认提示/拖拽中/互换完成）都自动生效、不会截断。
            lblHint.TextChanged += (s, e) => ApplyHintHeightForLanguage();
            lblHint.Text = HintDefaultText();

            cmbCamera.SelectedIndexChanged += (s, e) =>
            {
                // 重建下拉期间（_syncing）触发的 SelectedIndex 变化一律忽略，由 ApplySelections
                // 统一刷新表格，避免重建时事件连环触发。
                if (_syncing) return;
                // 切换相机：先把"旧相机+当前型号"的表格内容留存在副本里，再切到新相机的映射。
                // 相机下拉恒列全量相机，位置 = 相机下标（仍经 _cameraPositions 换算，见 PopulateCameraItems）。
                FlushProgramGrid();
                _programCamIdx = (cmbCamera.SelectedIndex >= 0 && cmbCamera.SelectedIndex < _cameraPositions.Count)
                    ? _cameraPositions[cmbCamera.SelectedIndex] : -1;
                // 单向联动：只按所选相机收敛"型号"候选（该相机没点位的型号不出现）；型号不再反过来
                // 过滤相机下拉。切到一台新相机时，若原型号不在它的候选里会自动落到第一个有效型号。
                string oldModel = _programModel;
                string newModel = SyncModelForCamera(_programCamIdx, oldModel);
                ApplySelections(_programCamIdx, newModel);
                ReloadProgramGrid();
                // 型号因切相机被自动换成该相机的第一个有效型号时，矩阵必须跟随新型号重建、并通知上层
                // 同步型号（与 cmbModel.SelectedIndexChanged 里的矩阵重建/上层通知语义一致）。
                if (newModel != oldModel)
                {
                    string matrixModel = string.IsNullOrEmpty(newModel) ? _productModel : newModel;
                    if (matrixModel != _matrixModel)
                        ApplyMatrixForModel(matrixModel);
                    if (!string.IsNullOrWhiteSpace(newModel))
                        _onModelChanged?.Invoke(newModel);
                }
            };
            cmbModel.SelectedIndexChanged += (s, e) =>
            {
                if (_syncing) return;
                // 切换型号：先把"当前相机+旧型号"的表格内容留存在副本里，再切到新型号映射。
                // 候选已按当前相机过滤（只列该相机有点位的型号），SelectedItem 即型号名，无需位置映射。
                // 单向联动：切型号只影响型号自身（矩阵/上层同步），相机下拉不再跟随改变。
                FlushProgramGrid();
                string model = cmbModel.SelectedItem?.ToString() ?? "";
                ApplySelections(_programCamIdx, model);
                ReloadProgramGrid();
                // V2.12.1：型号决定窗口矩阵（总数/行列/相机标注点位都按型号点位表），程序映射区
                // 切型号时矩阵必须跟随重建——否则矩阵还停留在旧型号布局（用户实测 bug）。
                string matrixModel = string.IsNullOrEmpty(model) ? _productModel : model;
                if (matrixModel != _matrixModel)
                    ApplyMatrixForModel(matrixModel);
                // V2.12.x：型号最终落定后通知上层（SettingsForm/MainForm）同步主界面标题栏 cmbModel
                // ——配置对话框里选什么型号，主界面就切过去运营，两个 cmbModel 始终对齐。
                if (!string.IsNullOrWhiteSpace(model))
                    _onModelChanged?.Invoke(model);
            };
            btnAddProg.Click += (s, e) =>
            {
                FlushProgramGrid();                       // 确保已有行先落副本（否则立刻被清）
                int idx = dgvPrograms.Rows.Add(null, null); // 新增一行空映射，两列都是下拉，等用户选点位/程序号
                dgvPrograms.CurrentCell = dgvPrograms.Rows[idx].Cells[0];
                dgvPrograms.BeginEdit(true);
            };
            btnDelProg.Click += (s, e) =>
            {
                if (dgvPrograms.CurrentRow == null)
                {
                    MessageBox.Show(I18n.T("请先单击选中要删除的映射行。", "Click to select the mapping row to delete first."),
                        I18n.T("提示", "Notice"),
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                dgvPrograms.Rows.Remove(dgvPrograms.CurrentRow);
            };
        }

        /// <summary>
        /// 格子单击：选中/取消选中（供"禁用/启用""编辑点位"按钮定位高亮）。
        /// <para><b>V2.18.21 起不再有"交换模式"</b>：换位改为直接按住点位胶囊拖拽
        /// （见 OnCellMouseDown/Move/Up 与 SwapCells）。单击只负责选中，右键仍走禁用/启用。</para>
        /// </summary>
        private void OnCellClick(int idx)
        {
            _selectedIdx = (_selectedIdx == idx) ? -1 : idx;
            RefreshCells();
        }

        /// <summary>常驻提示文案（V2.12.1 统一模型版 + V2.13 恢复编辑 + V2.14.18 空窗口 + V2.15.0 国际化改方法按语言返回；Designer 里的默认 Text 也保持一致）。</summary>
        /// <summary>
        /// V2.15.6：按语言调整 lblHint 高度与下方控件布局（中文保持设计器原样）。
        /// 背景：lblHint 设计器固定 42px（约 2 行），中文提示两行恰好放下；但英文提示文本很长
        /// （默认提示含 10 段、720px 宽下渲染约 14 行、实测需约 230px），42px 下只显示 2 行多被截断。
        /// 做法：英文时用 TextRenderer.MeasureText 按当前文案实测完整高度（WordBreak 自动换行）设给
        /// lblHint.Height，并让 pnlMatrix / grpProgram / 底部按钮行全部下移相同偏移、窗体加高，保证
        /// 各部分互不重叠、文本完整可见。切换语言或提示文案变化时经 lblHint.TextChanged 自动调用
        /// （见 WireEvents）。
        /// 注意：lblHint 是 AutoSize=false 的固定高度 Label，文本变化不会自动撑高，必须显式设 Height。
        /// 【V2.18.21】中英文统一走"实测高度"：不再假定中文恒两行——高 DPI / 长文案下中文同样会溢出，
        /// 统一按实际渲染高度布局（下限 42px），彻底消灭"文字被截断/压到矩阵底下"这一类问题。
        /// </summary>
        private void ApplyHintHeightForLanguage()
        {
            // 设计器原布局常量（中文默认值）：
            // V2.18.21：MakeRoomForAutoHeader 已把全部 Dock=None 控件 +32、客户区 +32
            // （给自动标题栏腾位），故这里的基准 = 设计器值 + 32。
            const int zhHintH = 42;       // lblHint 高度下限（设计器原值）
            const int zhMatrixTop = 96;   // pnlMatrix 顶部（设计器 64 + 32）
            const int zhGrpTop = 400;     // grpProgram 顶部（设计器 368 + 32）
            const int zhBtnTop = 646;     // 底部按钮行 y（设计器 614 + 32）
            const int zhClientH = 696;    // 窗体客户区高度（设计器 664 + 32）
            const int zhDisableW = 100;   // btnDisable 宽度（中文设计器原值）

            // 实测当前文案完整高度（WordBreak 按标签宽度自动换行，与 Label 实际渲染同口径）。
            var size = TextRenderer.MeasureText(lblHint.Text, lblHint.Font,
                new Size(lblHint.Width, int.MaxValue), TextFormatFlags.WordBreak);
            // 下限取原 42px（文案再短也不缩回，避免文字挤成一行时窗体乱跳）。
            int hintH = Math.Max(zhHintH, size.Height + 4);
            int shift = hintH - zhHintH;   // 全部下方控件统一下移偏移
            lblHint.Height = hintH;
            pnlMatrix.Top = zhMatrixTop + shift;
            grpProgram.Top = zhGrpTop + shift;
            btnEditPoint.Top = zhBtnTop + shift;
            btnReset.Top = zhBtnTop + shift;
            btnDisable.Top = zhBtnTop + shift;
            btnOk.Top = zhBtnTop + shift;
            btnCancel.Top = zhBtnTop + shift;
            ClientSize = new Size(ClientSize.Width, zhClientH + shift);

            if (I18n.Language == "en-US")
            {
                // V2.15.9：btnDisable 英文文本 "Disable/Enable" 比中文"禁用/启用"宽，原 100px
                // 放不下会截断/换行——英文界面按文本实测宽度 + 左右 padding 撑开按钮宽度（上限 185，
                // 右缘 535 不越过右侧 btnOk 左缘 540，150% DPI 下文本实测 ≈178px 也能完整放下）；
                // 中文界面保持原 100px。注意必须在 ApplyLanguage 设置完英文文本后调用
                // （见 ApplyLanguage 末尾），否则测到的还是中文"禁用/启用"宽度。
                var dw = TextRenderer.MeasureText(btnDisable.Text, btnDisable.Font).Width + 24;
                btnDisable.Width = Math.Max(zhDisableW, Math.Min(dw, 185));
            }
            else
            {
                btnDisable.Width = zhDisableW;
            }

            // 常驻标签只显示两行核心操作；完整规则挂悬停 ToolTip（V2.18.21）。
            // 语言切换会改 HintDefaultText/HintDetailText，这里统一刷新，避免 ToolTip 停在旧语言。
            _cellTip?.SetToolTip(lblHint, HintDetailText());
        }

        private string HintDefaultText()
        {
            return I18n.T(
            "每格 = 一个显示窗口：左上角【窗口编号】固定不动，中央胶囊是【归属相机·点位号】。\r\n" +
            "【按住胶囊拖到另一格松手】即交换（可跨相机、可拖进空窗口）；单击选中、右键禁用、下方配程序映射。",
            "Each cell = one display window: the top-left badge is the fixed window number; the pill shows camera·point.\r\n" +
            "Hold the pill and drop it on another cell to swap (cross-camera / empty windows OK). Click = select, right-click = disable.");
        }

        /// <summary>
        /// 详细操作说明（V2.18.21）：常驻标签只放两行核心操作（简洁易学），
        /// 完整规则（空窗口 / 编辑点位自动互换 / 恢复默认 / 程序映射）放 lblHint 的悬停 ToolTip。
        /// 后续改交互只改这里，标签保持精简。
        /// </summary>
        private string HintDetailText()
        {
            return I18n.T(
            "每个格子 = 主界面一个显示窗口。左上角是【窗口编号】（固定槽位，永不交换）；中央胶囊是【归属相机·相机点位号】。\r\n" +
            "【按住点位胶囊拖到另一个窗口上松手】即可交换点位：拖到哪一格、哪一格就亮蓝并呼吸，松手即互换（可跨相机）。\r\n" +
            "【空窗口（无点位）】= 非自适下点位不够、行列乘积多出的占位格：把任意点位拖进去即可占用；\r\n" +
            "空窗口不支持【编辑点位】【禁用/启用】（选中时按钮自动置灰）。\r\n" +
            "单击格子 = 选中（供【编辑点位】【禁用/启用】定位）；【编辑点位】从相机点位表候选里换点，\r\n" +
            "选中被其他窗口占用的点位会自动互换；【恢复默认】重置该型号出厂铺排并全部启用；右键格子切换禁用。\r\n" +
            "下方\"相机程序映射\"区照常可配：先选相机，型号下拉跟随该相机可选型号 → 点位 → 相机程序号。",
            "Each cell = one display window. Top-left badge = window number (fixed slot, never swapped); center pill = camera·point.\r\n" +
            "Hold the point pill and drag it onto another window, then release: the target glows blue and the points swap (cross-camera OK).\r\n" +
            "Empty (no point): drag any point into it. Edit Point / Disable-Enable are unavailable for empty windows (buttons grey out).\r\n" +
            "Click a cell to select it; Edit Point picks from the camera point table (auto-swaps if the point belongs to another window);\r\n" +
            "Reset Default restores the factory layout and enables all; right-click a cell to toggle disable.\r\n" +
            "Below: camera → model → point → camera program mapping.");
        }

        /// <summary>
        /// 切换"选中的格子"的启用状态（V1.12.28，"禁用/启用"按钮）。
        /// 无选中时提示用户先选中一个格子。
        /// </summary>
        private void ToggleSelectedDisabled()
        {
            if (_selectedIdx < 0)
            {
                MessageBox.Show(I18n.T("请先单击选中要禁用/启用的窗口格子（格子会高亮）。\r\n也可直接【右键点击】格子切换。",
                    "Click to select the window cell to disable/enable first (the cell will highlight).\r\nYou can also right-click a cell to toggle it."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ToggleWindowDisabled(_selectedIdx);
        }

        /// <summary>翻转某个窗口的启用状态（右键点击格子 / 禁用按钮共用），并刷新显示。
        /// 【空窗口（V2.14.18）】不支持禁用/启用：空窗口没有点位，"点位坏了停用"对它无意义
        /// （按钮已置灰，这里拦右键入口，提示用户把点位拖进这个窗口）。</summary>
        private void ToggleWindowDisabled(int idx)
        {
            if (idx < 0 || idx >= _enabled.Count) return;
            if (IsEmptyWindow(idx + 1))
            {
                MessageBox.Show(I18n.T("该窗口是【空窗口】（未配置点位），不支持禁用/启用。\r\n" +
                    "如需配置该窗口，请按住某个点位的胶囊，把它拖进这个窗口即可。",
                    "This window is empty (no point configured); it cannot be disabled/enabled.\r\n" +
                    "To configure it, drag a point pill into this window."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _enabled[idx] = !_enabled[idx];
            LogHelper.Info($"窗口 {idx + 1} 已{( _enabled[idx] ? "启用" : "禁用")}（点确定后生效）");
            RefreshCells();
        }

        /// <summary>当前铺排型号的窗口↔点位编辑副本（V2.13；构造/切型号时已保证存在）。</summary>
        private List<WindowPointItem> _windowEditMap()
        {
            if (!_windowPointEdits.TryGetValue(_matrixModel, out var map) || map == null)
            {
                map = DisplayConfig.DefaultWindowPointMap(_cameras, _matrixModel, _windowCount);
                _windowPointEdits[_matrixModel] = map;
            }
            return map;
        }

        /// <summary>
        /// 编辑点位（V2.13 恢复；V2.14.x 修复候选恒 1；V2.14.18 支持空窗口）：把当前选中窗口的
        /// (相机,点位) 换成另一个点位。候选 = 当前型号下各相机点位表里【全部】已有点位（数量=点位数，
        /// 不引入相机表外的点）。
        /// 【V2.14.x 修复】旧实现把"已被其他窗口占用的组合"排除出候选——但窗口总数 = 相机点位表
        /// 条目和、默认铺排恰是一一对应，排除后候选恒只剩当前窗口自己的点位，"编辑点位"实际
        /// 换不了点位（现场点按钮弹窗只有一个选项、等于没反应）。改为：候选 = 全部点位；
        /// 若选中的点位恰好被另一窗口占用，自动与该窗口【互换点位】（窗口↔点位映射本就是用
        /// "归属相机+点位号"二元组区分，交换不改变值集合、运行时反查仍唯一），实现"给窗口
        /// 换点位"的真实诉求；选到未占用（理论不发生）或自己当前点位则直接赋值。
        /// 【空窗口（V2.14.18）】非自适下多出的空窗口条目为 null。空窗口**不支持编辑点位**
        /// （无点位可换；用户在 WindowPointForm 里选中空窗口时"编辑点位"按钮置灰），本方法对
        /// 空窗口做防御直接返回。把点位搬进空窗口请直接【拖拽点位胶囊】。
        /// </summary>
        private void EditSelectedPoint()
        {
            if (_selectedIdx < 0)
            {
                MessageBox.Show(I18n.T("请先单击选中要编辑点位的窗口格子（格子会高亮）。",
                    "Click to select the window cell to edit first (the cell will highlight)."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var map = _windowEditMap();
            if (_selectedIdx >= map.Count) return;
            var cur = map[_selectedIdx];
            if (cur == null)
            {
                // 空窗口：没有点位可编辑（界面已把按钮置灰，这里仅防御）
                MessageBox.Show(I18n.T("该窗口是【空窗口】（未配置点位），不能直接编辑点位。\r\n" +
                    "如需把某个点位放到这个窗口，请按住该点位的胶囊，把它拖进这个窗口。",
                    "This window is empty (no point configured); it cannot be edited directly.\r\n" +
                    "To place a point here, drag that point's pill into this window."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 收集候选：全部"相机·点位"（当前型号相机点位表）+ 占用该组合的窗口号（用于自动互换）。
            var options = new List<Tuple<WindowPointItem, string>>();   // 值 + 显示文案
            var owner = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // "相机ID:点位" → 占用窗口号(1起)
            for (int j = 0; j < map.Count; j++)
            {
                if (map[j] == null) continue;
                var it = map[j];
                // 正常情况"相机+点位"只属于一个窗口；异常重复时记最后一个，不影响候选（见下）
                owner[$"{it.CameraId}:{it.StationNo}"] = j + 1;
            }
            int defIdx = 0;   // 弹窗默认选中项 = 当前窗口自己的点位（找不到则第一个）
            for (int ci = 0; ci < _cameras.Count; ci++)
            {
                var cam = _cameras[ci];
                if (cam == null) continue;                 // 空安全
                var table = cam.ProgramsFor(_matrixModel);
                if (table == null) continue;
                string camName = string.IsNullOrWhiteSpace(cam.Name)
                    ? (cam.CameraId > 0 ? I18n.T($"相机{cam.CameraId}", $"Cam{cam.CameraId}") : I18n.T($"相机{ci + 1}", $"Cam{ci + 1}"))
                    : cam.Name;
                // V2.13.4：关联键 = 相机ID（CameraId>0 用真编号，0 回退行序，与 ProductionCoordinator
                // 的 CameraIdFor 兜底规则一致，保证"编辑候选"与"运行时反查"用同一把钥匙）
                int camId = cam.CameraId > 0 ? cam.CameraId : ci + 1;
                foreach (var it in table)
                {
                    if (it == null) continue;
                    if (cur != null && camId == cur.CameraId && it.StationNo == cur.StationNo)
                        defIdx = options.Count;            // 记住"当前窗口自己点位"的位置，弹窗默认选中它
                    string note = "";
                    if (owner.TryGetValue($"{camId}:{it.StationNo}", out int occ) && occ != _selectedIdx + 1)
                        note = I18n.T($"（当前窗口{occ}，选中即互换）", $" (now in window {occ}; picking it auto-swaps)");   // 被别的窗口占着 → 明示会自动交换
                    options.Add(Tuple.Create(
                        new WindowPointItem { CameraId = camId, StationNo = it.StationNo },
                        $"{camName}·{I18n.T($"点位{it.StationNo}", $"Point {it.StationNo}")}{note}"));
                }
            }
            if (options.Count == 0)
            {
                MessageBox.Show(I18n.T("当前型号相机点位表里没有可选的候选点位。",
                    "No candidate points available in this model's camera point table."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 弹选择框：用 ComboBox 列候选（默认选中当前项），确定后交换或写入编辑副本
            int sel = -1;
            using (var f = new Form
            {
                Text = I18n.T("编辑点位 - 窗口" + (_selectedIdx + 1), "Edit Point - Window " + (_selectedIdx + 1)),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(330, 110)
            })
            {
                var lbl = new Label { Text = I18n.T("请为该窗口选择一个相机点位：", "Select a camera point for this window:"), Location = new Point(12, 12), AutoSize = true };
                // V2.18.16：临时弹窗也不留直角——下拉走库内自绘圆角框、按钮走自绘圆角按钮。
                var cmb = new Kaleidoscope.UI.WinForms.KxPillComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Location = new Point(12, 36),
                    Width = 306
                };
                foreach (var o in options) cmb.Items.Add(o.Item2);
                cmb.SelectedIndex = defIdx < options.Count ? defIdx : 0;   // 默认当前点位；不在候选则选第一个
                var ok = new Kaleidoscope.UI.WinForms.KxPillButton
                {
                    Text = I18n.T("确定", "OK"),
                    DialogResult = DialogResult.OK,
                    Location = new Point(236, 70),
                    Width = 82,
                    Height = 26,
                    Accent = AppTheme.PrimaryBlue,
                    ForeColor = Color.White
                };
                var cancel = new Kaleidoscope.UI.WinForms.KxPillButton
                {
                    Text = I18n.T("取消", "Cancel"),
                    DialogResult = DialogResult.Cancel,
                    Location = new Point(148, 70),
                    Width = 82,
                    Height = 26,
                    Accent = AppTheme.SecondaryButtonBackground,
                    ForeColor = AppTheme.TextPrimary,
                    BorderColor = AppTheme.Border,
                    BorderWidth = 1
                };
                f.Controls.Add(lbl); f.Controls.Add(cmb); f.Controls.Add(ok); f.Controls.Add(cancel);
                f.AcceptButton = ok; f.CancelButton = cancel;
                if (f.ShowDialog(this) == DialogResult.OK && cmb.SelectedIndex >= 0)
                    sel = cmb.SelectedIndex;
            }
            if (sel < 0) return;   // 用户取消

            var chosen = options[sel].Item1;
            // 目标组合已被另一窗口占用 → 与该窗口互换点位（值集合不变 → 运行时反查仍唯一）。
            // 判定直接用上面统计的 owner（与弹窗标注"当前窗口N"同源，行为一致）
            int conflict = -1;
            if (owner.TryGetValue($"{chosen.CameraId}:{chosen.StationNo}", out int ownerOcc) && ownerOcc != _selectedIdx + 1)
                conflict = ownerOcc - 1;
            if (conflict >= 0)
            {
                // 互换两个槽位的条目引用（当前窗口非空才会走到这里，但被选点位可能被别的窗口占用，
                // 直接交换引用即可；与 SwapCells 语义一致——交换"窗口↔点位"对应，值集合不变、反查唯一）。
                // 【V2.14.20】与 SwapCells 同步：禁用状态跟随点位迁移，两窗口启用标志一并互换。
                var tmp = map[_selectedIdx];
                map[_selectedIdx] = map[conflict];
                map[conflict] = tmp;
                // 与 SwapCells 同步的防御：_enabled 与 map 同长对齐，这里再兜底防不同步越界。
                if (_selectedIdx < _enabled.Count && conflict < _enabled.Count)
                {
                    bool tmpEn = _enabled[_selectedIdx];
                    _enabled[_selectedIdx] = _enabled[conflict];
                    _enabled[conflict] = tmpEn;
                }
                LogHelper.Info($"窗口 {_selectedIdx + 1} 点位改为「{options[sel].Item2}」，原占用窗口 {conflict + 1} 与本窗口互换（禁用状态随点位迁移，点确定后生效）");
                // V2.14.21：自动互换后同样闪烁提示（与 SwapCells 共用 FlashSwap 高亮"交换完成绿"），
                // 告知用户"窗口 X ↔ 窗口 Y 已互换、换完后的位置是这两扇"。
                FlashSwap(_selectedIdx, conflict, I18n.T("编辑点位完成：窗口 " + (_selectedIdx + 1) + " ↔ 窗口 " +
                    (conflict + 1) + " 已自动互换（绿色=新位置，点【确定】保存生效）。",
                    "Edit point done: window " + (_selectedIdx + 1) + " ↔ window " +
                    (conflict + 1) + " auto-swapped (green = new positions; press OK to save)."));
            }
            else
            {
                map[_selectedIdx] = chosen;
                LogHelper.Info($"窗口 {_selectedIdx + 1} 点位改为「{options[sel].Item2}」（点确定后生效）");
            }
            _selectedIdx = -1;
            RefillStationColumn();   // 点位列候选随点位变化刷新（点位集合可能不变，保证一致性）
            RefreshCells();
        }

        // ────────────────────────────────────────────────────────────────────
        // 拖拽换位状态机（V2.18.21）
        //
        // 【为什么手工做、不用原生 DragDrop】
        //   ① 原生 DragDrop 的拖影是系统生成的图标/位图，做不出"点位胶囊幽灵"的质感；
        //   ② 本场景只是窗口矩阵内换位，不涉及跨进程/跨应用数据交换，原生拖放是杀鸡用牛刀；
        //   ③ 手工 MouseDown/Move/Up + Capture 完全可控，且能精确决定"超过阈值才算拖"，
        //      保住单击选中语义（编辑点位/禁用启用仍需要选中定位）。
        //
        // 【状态机】
        //   按下有点位的格子 → _dragArmed=true（还没拖）
        //   移动超过 SystemInformation.DragSize → BeginDrag：_dragging=true、源格虚线"移动中"、
        //                                            ghost 跟鼠标、动画定时器起
        //   拖动中移动 → HitTestCell 更新 _dropTarget（目标格浅蓝呼吸，源格自己不算目标）
        //   松开 → 有目标：SwapCells(from,to)；无目标：还原。全程只换一次、绝不重复。
        //   未超过阈值松开 → OnCellClick（选中/取消选中）。
        //
        // 【捕获】MouseDown 时把 Capture 设到源格：鼠标移出源格甚至移出窗体，Move/Up 仍回到
        //   源格，不会出现"拖到一半事件丢了、ghost 卡在屏幕上"。
        // ────────────────────────────────────────────────────────────────────

        /// <summary>左键按下：有点位的格子进入"待拖"（空窗口不拖出、只作接收方）；右键翻转禁用。</summary>
        private void OnCellMouseDown(int idx, WindowSlotCell cell, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                ToggleWindowDisabled(idx);
                return;
            }
            if (e.Button != MouseButtons.Left || cell == null) return;

            // 每次按下先复位上一次可能残留的拖拽状态（防御：极端情况下 MouseUp 丢失）
            if (_dragging) EndDrag(false);

            // 空窗口没有点位可拿，不能作为拖拽源；单击选中仍走 MouseUp → OnCellClick。
            bool canDrag = !IsEmptyWindow(idx + 1);
            _dragFrom = canDrag ? idx : -1;
            _dragArmed = canDrag;
            _dragging = false;
            _dropTarget = -1;
            _dragStartScreen = Cursor.Position;
            if (canDrag)
            {
                cell.Capture = true;   // 捕获后 Move/Up 恒回本格（移出窗体也不丢）
            }
        }

        /// <summary>鼠标移动：超过系统拖拽阈值才真正开始拖（防手抖把单击误判成拖拽）。</summary>
        private void OnCellMouseMove(int idx, MouseEventArgs e)
        {
            if (!_dragArmed || _dragFrom != idx) return;

            if (!_dragging)
            {
                Size threshold = SystemInformation.DragSize;
                int dx = Math.Abs(Cursor.Position.X - _dragStartScreen.X);
                int dy = Math.Abs(Cursor.Position.Y - _dragStartScreen.Y);
                if (dx < Math.Max(2, threshold.Width / 2) && dy < Math.Max(2, threshold.Height / 2))
                    return;
                BeginDrag();
            }
            UpdateDropTarget(Cursor.Position);
            MoveGhost(Cursor.Position);
        }

        /// <summary>左键松开：拖动中→按目标格交换；未拖动→普通单击选中。</summary>
        private void OnCellMouseUp(int idx, WindowSlotCell cell, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            // Esc 取消拖动后仍会收到一次 MouseUp（Capture 还在），这里吞掉，避免误触发选中。
            if (_suppressNextClick)
            {
                _suppressNextClick = false;
                if (cell != null && cell.Capture) cell.Capture = false;
                return;
            }

            if (_dragging)
            {
                int from = _dragFrom;
                int to = _dropTarget;
                EndDrag(false);                       // 先清 _dragging，再释放 Capture（见下一条注释）
                // 【为什么先 EndDrag 再放 Capture】Capture=false 会同步触发 MouseCaptureChanged，
                // 若此时 _dragging 仍为 true，那里会被当成"意外丢捕获"再取消一次（重复收尾）。
                if (cell != null && cell.Capture) cell.Capture = false;
                if (to >= 0 && to != from) SwapCells(from, to);
                else RefreshCells();
                return;
            }

            if (cell != null && cell.Capture) cell.Capture = false;
            _dragArmed = false;
            _dragFrom = -1;
            _dropTarget = -1;
            OnCellClick(idx);
        }

        /// <summary>进入拖动：源格画虚线"移动中"、创建跟随鼠标的胶囊幽灵、启动呼吸动画。</summary>
        private void BeginDrag()
        {
            _dragging = true;
            _selectedIdx = -1;          // 拖动期间不保留普通选中，避免黄/蓝/绿混色
            _dropTarget = -1;
            _swapFlash.Clear();         // 上一次交换完成的绿色残留会干扰拖拽目标判断
            _flashTicks = 0;
            _pulsePhase = 0;
            lblHint.Text = I18n.T(
                "正在拖动点位：把胶囊移到目标窗口上松手即可交换（可跨相机，空窗口可放入）。\r\n" +
                "按 Esc 或松手在空白处取消。",
                "Dragging point: release over a target window to swap (cross-camera OK; empty windows accept it).\r\n" +
                "Press Esc or release on blank space to cancel.");

            _dragGhost = new DragGhostPanel
            {
                Font = _cellFont,
                Caption = ResolveWindowSource(_dragFrom + 1)
            };
            Controls.Add(_dragGhost);
            _dragGhost.BringToFront();
            // 【V2.18.23 跟手】幽灵先在"源点位胶囊"原位浮起，并记下鼠标抓取偏移；
            // 之后 MoveGhost 按该偏移平移，绝不把幽灵瞬移到鼠标旁边。
            AnchorGhostToSource(_dragFrom);
            if (_cellTip != null) _cellTip.Active = false;   // 拖动时别弹悬停提示，干扰视线
            EnsurePulseTimer();
            RefreshCells();
        }

        /// <summary>结束拖动：销毁 ghost、清拖拽状态、恢复提示文案（refresh=true 时重绘全部格子）。</summary>
        private void EndDrag(bool refresh)
        {
            int from = _dragFrom;
            // 先关状态再释放鼠标捕获：Capture=false 会同步触发 MouseCaptureChanged，
            // 那里看到 _dragging 已 false 就不会再当成"意外丢捕获"重复收尾。
            _dragging = false;
            _dragArmed = false;
            _dragFrom = -1;
            _dropTarget = -1;
            _flashTicks = 0;
            _pulsePhase = 0;
            if (from >= 0 && _cells != null && _cols > 0)
            {
                int r = from / _cols, c = from % _cols;
                var src = _cells[r, c];
                if (src != null && src.Capture) src.Capture = false;
            }
            if (_dragGhost != null)
            {
                Controls.Remove(_dragGhost);
                _dragGhost.Dispose();
                _dragGhost = null;
            }
            if (_cellTip != null) _cellTip.Active = true;
            _suppressNextClick = false;
            lblHint.Text = HintDefaultText();
            if (refresh) RefreshCells();
        }

        /// <summary>
        /// 幽灵跟随鼠标（V2.18.23 跟手口径）：保持进入拖动时记录的"抓取偏移"不变，
        /// 鼠标屏幕坐标减去该偏移就是幽灵应到的窗体客户区位置——鼠标移多少、幽灵移多少。
        /// <para>V2.18.21 的旧实现把幽灵固定钉在鼠标右下 (14,10)，按住一拖就"瞬移"到
        /// 鼠标旁边，手感像点位被甩出去；现在按"捏住胶囊"处理，见 <see cref="_dragGrabOffset"/>。</para>
        /// </summary>
        private void MoveGhost(Point screen)
        {
            if (_dragGhost == null || _dragGhost.IsDisposed) return;
            Point ghostScreen = new Point(screen.X - _dragGrabOffset.Width,
                                         screen.Y - _dragGrabOffset.Height);
            _dragGhost.Location = PointToClient(ghostScreen);
        }

        /// <summary>
        /// 进入拖动时把幽灵锚定到源格的点位胶囊上，并记录鼠标抓取偏移（V2.18.23）。
        /// <para>【锚定口径】幽灵左上角 = 以源胶囊中心为基准、按幽灵自身尺寸居中。这样
        /// 幽灵正好"盖"在用户按下的那颗胶囊上（略有尺寸差异也同心），视觉上就是
        /// "点位胶囊原地浮起、被鼠标带走"，而不是从别处凭空冒出来。</para>
        /// <para>【兜底】格子尚未绘制过（PointPillBounds 为空）时退到整格中心，
        /// 再退到鼠标位置，确保幽灵一定出现在源格附近，绝不回到"鼠标右下"旧行为。</para>
        /// </summary>
        private void AnchorGhostToSource(int idx)
        {
            if (_dragGhost == null || _dragGhost.IsDisposed) return;

            // ① 优先对齐点位胶囊（用户实际按住的东西）
            Rectangle anchor = GetPillBoundsOnForm(idx);
            if (anchor.Width <= 0 || anchor.Height <= 0)
                anchor = GetCellBoundsOnForm(idx);            // ② 兜底：整格
            if (anchor.Width <= 0 || anchor.Height <= 0)
            {
                // ③ 最后兜底：控件尚未布局（理论上只在探针/极端时序下出现）
                Point mouse = PointToClient(Cursor.Position);
                anchor = new Rectangle(mouse, Size.Empty);
            }

            int x = anchor.X + (anchor.Width - _dragGhost.Width) / 2;
            int y = anchor.Y + (anchor.Height - _dragGhost.Height) / 2;
            _dragGhost.Location = new Point(x, y);

            // 抓取偏移 = 鼠标屏幕坐标 − 幽灵左上角屏幕坐标；之后保持不变 = "捏住哪就从哪拖"
            Point ghostScreen = PointToScreen(_dragGhost.Location);
            Point cursor = Cursor.Position;
            _dragGrabOffset = new Size(cursor.X - ghostScreen.X, cursor.Y - ghostScreen.Y);
        }

        /// <summary>取某格点位胶囊在本窗体客户区里的矩形（格子还没绘制过时返回空矩形）。</summary>
        private Rectangle GetPillBoundsOnForm(int idx)
        {
            WindowSlotCell cell = GetCellAt(idx);
            if (cell == null) return Rectangle.Empty;
            Rectangle pill = cell.PointPillBounds;
            if (pill.Width <= 0 || pill.Height <= 0) return Rectangle.Empty;
            Point origin = PointToClient(cell.PointToScreen(Point.Empty));
            return new Rectangle(origin.X + pill.X, origin.Y + pill.Y, pill.Width, pill.Height);
        }

        /// <summary>取某格整格在本窗体客户区里的矩形（幽灵锚定兜底用）。</summary>
        private Rectangle GetCellBoundsOnForm(int idx)
        {
            WindowSlotCell cell = GetCellAt(idx);
            if (cell == null) return Rectangle.Empty;
            return new Rectangle(PointToClient(cell.PointToScreen(Point.Empty)), cell.Size);
        }

        /// <summary>按 0 起序号取格子（越界/未建矩阵返回 null，所有拖拽辅助方法共用）。</summary>
        private WindowSlotCell GetCellAt(int idx)
        {
            if (_cells == null || _cols <= 0 || idx < 0) return null;
            int r = idx / _cols;
            int c = idx % _cols;
            if (r < 0 || r >= _cells.GetLength(0) || c < 0 || c >= _cells.GetLength(1)) return null;
            return _cells[r, c];
        }

        /// <summary>按屏幕坐标找命中格（0 起序号；空白处/行尾空格返回 -1）。</summary>
        private int HitTestCell(Point screen)
        {
            if (tblMatrix == null || _cells == null) return -1;
            Point p = tblMatrix.PointToClient(screen);
            for (int i = 0; i < _windowCount; i++)
            {
                int r = i / _cols, c = i % _cols;
                var cell = _cells[r, c];
                if (cell == null || !cell.Visible) continue;
                if (cell.Bounds.Contains(p)) return i;
            }
            return -1;
        }

        /// <summary>更新拖拽目标（源格自身不算目标），只在命中变化时重绘，避免鼠标移动刷全矩阵。</summary>
        private void UpdateDropTarget(Point screen)
        {
            int hit = HitTestCell(screen);
            int target = (hit == _dragFrom) ? -1 : hit;
            if (target == _dropTarget) return;
            _dropTarget = target;
            EnsurePulseTimer();
            RefreshCells();
        }

        /// <summary>Esc 取消拖动（拖拽期间键盘仍可用；MouseUp 会再走一次收尾，幂等）。</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && _dragging)
            {
                EndDrag(true);
                _suppressNextClick = true;   // 随后的 MouseUp 别当成单击选中（EndDrag 已把它清成 false）
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// 交换两个窗口的点位（V2.13；V2.13.1 起放开跨相机；V2.14.18 起支持空窗口）：**任意两窗口**
        /// （含跨相机、含空窗口）直接互换它们对应的 (归属相机, 点位号)。
        /// 为什么跨相机允许（V2.13.1 修正）：窗口↔点位映射用"归属相机+点位号"**二元组**区分同名点位
        /// （上相机·点位3 与下相机·点位3 是不同的点位），运行时反查键 = (CameraId, StationNo)，
        /// 两窗口互换只是互换映射值、值集合不变且每个值仍只占一个窗口，所以"相机+点位→窗口"反查
        /// 保持唯一、不会混乱——V2.13 曾误判"跨相机交换会让反查语义混乱"而禁止，经复核该担心不成立。
        /// 拖拽换位【不改变相机和点位的对应关系】（各相机点位表 / 程序映射 ModelStationPrograms 不动），
        /// 只改变【窗口和点位的对应关系】（写回 WindowPointMaps），与"编辑点位"同语义、只是快速互换。
        /// 【空窗口（V2.14.18）】空窗口条目为 null，**可以参与交换**：跟有点位的窗口互换后，
        /// 点位搬进空窗口、原窗口变成空窗口——这是"把点位放到空窗口"的入口（编辑点位不支持空窗口）。
        /// 被禁用的窗口照常参与交换。
        /// 【V2.14.20 禁用跟随点位】：**禁用状态跟着相机点位走、不跟着窗口走**——交换的同时把两窗口的
        /// 禁用标志（_enabled，存储层是"窗口序号→布尔"）也一并互换。语义：禁用=该窗口对应的点位停了
        /// （主界面不显示该窗、PLC 拍到该点位直接跳过），点位搬到哪扇窗、禁用就在哪扇窗上，禁止"互换
        /// 后禁用还留在旧窗口、新窗口却因原点位被禁而继续跑"的错乱。
        /// 【V2.13.4】交换条目以相机ID（CameraId）为关联键，跨相机交换后反查键 (CameraId,StationNo)
        /// 仍唯一（值集合不变）。
        /// </summary>
        private void SwapCells(int a, int b)
        {
            if (a == b) return;
            var map = _windowEditMap();
            if (a < 0 || a >= map.Count || b < 0 || b >= map.Count) return;
            // 日志要记录"换之前"的内容（点击确定前的预览口径），必须在互换前取文本。
            string beforeA = ResolveWindowSource(a + 1);
            string beforeB = ResolveWindowSource(b + 1);
            // 直接互换两个槽位的条目引用（条目可为 null=空窗口；与 EditSelectedPoint 的互换同语义）。
            var tmp = map[a];
            map[a] = map[b];
            map[b] = tmp;
            // 【V2.14.20】禁用状态跟随点位一起走：a↔b 的启用标志同步互换（_enabled.Count 与 map.Count
            // 同长对齐，见构造 / ApplyMatrixForModel；这里再兜底一层防不同步越界）。
            if (a < _enabled.Count && b < _enabled.Count)
            {
                bool tmpEn = _enabled[a];
                _enabled[a] = _enabled[b];
                _enabled[b] = tmpEn;
            }
            LogHelper.Info($"交换窗口 {a + 1} ↔ {b + 1} 的点位（{beforeA} / {beforeB}），禁用状态随点位迁移（点确定后生效）");
            _selectedIdx = -1;
            RefillStationColumn();
            // V2.14.21：交换完成后把参与互换的两扇窗加进 _swapFlash 绿色闪烁高亮 + 更新提示文案，
            // 明确告知用户"换完后的位置就是这两扇窗"；计时结束自动熄灭（见 _flashTimer.Tick）。
            FlashSwap(a, b, I18n.T("交换完成：窗口 " + (a + 1) + " ↔ 窗口 " + (b + 1) +
                " 点位已互换（绿色=新位置，点【确定】保存生效）。",
                "Swap done: window " + (a + 1) + " ↔ window " + (b + 1) +
                " points swapped (green = new positions; press OK to save)."));
            RefreshCells();
        }

        /// <summary>
        /// 交换完成后的"呼吸高亮"提示（V2.14.21 引入，V2.18.21 改为呼吸脉冲）：把参与互换的两扇窗
        /// （a、b，0 起序号）加进 _swapFlash 集合，用"交换完成绿"高亮并做 1.6s 呼吸脉冲，同时更新提示文案。
        /// 拖拽换位（SwapCells）与 EditSelectedPoint（【编辑点位】选中被另一窗口占用的点位时自动互换）
        /// 共用——不管走哪条路换了点，用户都能一眼看到刚换完的是哪两扇窗。
        /// </summary>
        private void FlashSwap(int a, int b, string hint)
        {
            _swapFlash.Clear();
            if (a >= 0) _swapFlash.Add(a);
            if (b >= 0 && b != a) _swapFlash.Add(b);
            _flashTicks = 0;
            _pulsePhase = 0;
            EnsurePulseTimer();
            if (!string.IsNullOrEmpty(hint)) lblHint.Text = hint;
            RefreshCells();   // 立即显示绿色（不等 80ms 后的第一跳）
        }

        /// <summary>确保呼吸动画定时器在跑（空闲时不跑，零开销）。</summary>
        private void EnsurePulseTimer()
        {
            if (_flashTimer != null && !_flashTimer.Enabled) _flashTimer.Start();
        }

        /// <summary>当前呼吸相位 0~1（sin 波形，0=暗、1=亮）。</summary>
        private float CurrentPulse()
        {
            return (float)((Math.Sin(_pulsePhase) + 1.0) / 2.0);
        }

        /// <summary>
        /// 动画定时器每跳（80ms）：推进相位、刷新正在呼吸的格子。
        /// <para>交换完成绿：20 跳（≈1.6s）后自动熄灭并恢复普通底色；
        /// 拖拽目标蓝：只要还在拖动、还有目标就持续呼吸，松手/拖空自动停。</para>
        /// <para>只给"正在动画"的格子 SetPulse（≤3 个），不整矩阵重绘——矩阵有 20~70 格，
        /// 每 80ms 全刷会白耗 CPU。</para>
        /// </summary>
        private void OnPulseTick()
        {
            bool flash = _swapFlash.Count > 0;
            bool drop = _dragging && _dropTarget >= 0;
            if (!flash && !drop)
            {
                _flashTimer?.Stop();
                _pulsePhase = 0;
                _flashTicks = 0;
                return;
            }

            _pulsePhase += 0.28f;                      // 80ms/跳 → 一个呼吸周期约 1.8s
            if (_pulsePhase > (float)(Math.PI * 2)) _pulsePhase -= (float)(Math.PI * 2);

            if (flash)
            {
                _flashTicks++;
                if (_flashTicks >= 20)                 // 20 × 80ms = 1600ms
                {
                    _swapFlash.Clear();
                    _flashTicks = 0;
                    _flashTimer?.Stop();
                    _pulsePhase = 0;
                    RefreshCells();                    // 全部恢复常态
                    return;
                }
            }

            float pulse = CurrentPulse();
            for (int i = 0; i < _windowCount; i++)
            {
                bool anim = _swapFlash.Contains(i) || (drop && _dropTarget == i);
                if (!anim) continue;
                int r = i / _cols, c = i % _cols;
                _cells[r, c]?.SetPulse(pulse);
            }
        }

        /// <summary>
        /// 恢复默认（V2.13 恢复）：把当前型号的窗口↔点位映射重置为"前上相机后下相机"出厂铺排，
        /// 并【全部窗口重新启用】（禁用是独立的开关，恢复默认一并清理，避免"恢复后还灰着"）。
        /// 仅影响当前正在编辑的型号（_matrixModel）；其他型号的编辑不受影响。
        /// </summary>
        private void ResetAll()
        {
            var map = _windowEditMap();
            var def = DisplayConfig.DefaultWindowPointMap(_cameras, _matrixModel, _windowCount);
            map.Clear();
            map.AddRange(def);
            for (int i = 0; i < _enabled.Count; i++) _enabled[i] = true;
            LogHelper.Info($"型号「{_matrixModel}」窗口↔点位已恢复默认铺排并全部启用（点确定后生效）");
            _selectedIdx = -1;
            _swapFlash.Clear();    // V2.14.21：恢复默认不产生"交换"语义，清掉残留的交换完成闪烁
            _flashTicks = 0;
            _pulsePhase = 0;
            _flashTimer?.Stop();
            RefillStationColumn();
            RefreshCells();
        }

        /// <summary>
        /// 刷新所有格子的显示（V2.18.21 双层视觉）：固定序号徽标 + 可拖点位胶囊 / 虚线空槽。
        /// 【窗口编号语言（V2.15.14）】徽标随 I18n.Language 切换：中文"窗口 N"、英文 "Windows N"。
        /// 【高亮优先级】交换完成呼吸绿（_swapFlash）> 拖拽目标浅蓝（_dropTarget）>
        /// 普通选中浅黄（_selectedIdx）> 无；具体色值与绘制由 WindowSlotCell 统一负责
        /// （禁用格保持灰底 + 同色粗边框，不换底色，见控件 ResolveCardBack/ResolveBorder）。
        /// 【空窗口（V2.14.18）】虚线槽 + "空窗口（无点位）"，可直接把点位胶囊拖进来。
        /// </summary>
        private void RefreshCells()
        {
            if (_cells == null) return;
            float pulse = CurrentPulse();
            for (int i = 0; i < _windowCount; i++)
            {
                int r = i / _cols, c = i % _cols;
                var cell = _cells[r, c];
                if (cell == null) continue;
                bool disabled = i >= _enabled.Count || !_enabled[i];
                bool empty = IsEmptyWindow(i + 1);
                WindowSlotMode mode = empty ? WindowSlotMode.Empty
                    : (disabled ? WindowSlotMode.Disabled : WindowSlotMode.Point);
                string badge = I18n.T($"窗口 {i + 1}", $"Windows {i + 1}");
                string full = empty ? "" : ResolveWindowSource(i + 1);
                string shortText = empty ? "" : ResolveWindowSourceShort(i + 1);
                cell.ApplyState(
                    mode,
                    badge,
                    full,
                    shortText,
                    I18n.T("空窗口（无点位）", "Empty (no point)"),
                    EmphasisFor(i),
                    _dragging && _dragFrom == i);
                cell.SetPulse(pulse);
            }
            UpdateActionButtons();
        }

        /// <summary>
        /// 格子强调状态判定（V2.18.21）：交换完成呼吸绿 &gt; 拖拽目标浅蓝 &gt; 普通选中浅黄 &gt; 无。
        /// <para>为什么这样分层：普通选中是"禁用/启用""编辑点位"按钮的定位高亮；拖拽目标用浅蓝、
        /// 与浅黄明显区分，告诉用户"松手就放到这里"；交换完成后两扇窗用绿色（现场 OK=绿 的成功语义）
        /// 呼吸 1.6s，明确告知"换完后的位置就在这两扇"。</para>
        /// </summary>
        private WindowSlotEmphasis EmphasisFor(int i)
        {
            if (_swapFlash.Contains(i)) return WindowSlotEmphasis.SwapDone;
            if (_dragging && _dropTarget == i) return WindowSlotEmphasis.DropTarget;
            if (_selectedIdx == i) return WindowSlotEmphasis.Selected;
            return WindowSlotEmphasis.None;
        }

        /// <summary>
        /// 按当前选中格子类型刷新底部操作按钮可用状态（V2.14.18 空窗口支持）：
        ///   - 空窗口（未配置点位）：没有点位可编辑、也没有"点位坏了停用"的语义，
        ///     【编辑点位】【禁用/启用】置灰不可用；
        ///   - 【恢复默认】始终可用。
        /// 【V2.18.21】换位不再有按钮——直接拖拽，所以这里不再有 btnSwap。
        /// 无选中（_selectedIdx&lt;0）时视为"没有选中空窗口"，按钮全部恢复可用（点了再提示先选中）。
        /// </summary>
        private void UpdateActionButtons()
        {
            bool selEmpty = _selectedIdx >= 0 && IsEmptyWindow(_selectedIdx + 1);
            btnEditPoint.Enabled = !selEmpty;
            btnDisable.Enabled = !selEmpty;
            btnReset.Enabled = true;
        }

        /// <summary>某号窗口（1 起）在当前铺排型号映射里是否"空窗口"（null 条目=未配置点位，
        /// V2.14.18）：非自适下点位不够、行列乘积多出的格子默认就是空窗口；空窗口不参与编辑
        /// 点位/禁用启用，但可作为拖拽目标（把点位拖进来占用）。</summary>
        private bool IsEmptyWindow(int w)
        {
            if (_windowPointEdits.TryGetValue(_matrixModel, out var map) && map != null)
                return w < 1 || w > map.Count || map[w - 1] == null;
            return false;
        }

        /// <summary>
        /// 解析"窗口 w(1 起) → 相机名·点位号"显示文案（V2.12.1 起自适应/非自适应统一；
        /// V2.13 起改从窗口↔点位编辑副本 _windowPointEdits 查，支持手动编辑/交换后的标注；
        /// V2.14.18 空窗口返回"空窗口（无点位）"）。
        /// 默认铺排（未编辑）= 前上相机后下相机，与旧"相机点位表区间"标注等价。
        /// 型号用 _matrixModel（随"程序映射区"型号下拉联动，切型号标注一起刷新）。
        /// 解析失败（编辑副本缺失/越界）兜底显示窗口编号，只影响展示、不影响配置。
        /// </summary>
        private string ResolveWindowSource(int w)
        {
            if (_windowPointEdits.TryGetValue(_matrixModel, out var map)
                && map != null && w >= 1 && w <= map.Count)
            {
                var it = map[w - 1];                 // Points[i] = 窗口 i+1 → (相机ID,点位号)
                if (it == null) return I18n.T("空窗口（无点位）", "Empty (no point)");   // 空窗口（V2.14.18）
                var cam = FindCameraById(it.CameraId);
                if (cam != null)
                {
                    string camName = string.IsNullOrWhiteSpace(cam.Name)
                        ? ((cam.CameraId > 0) ? I18n.T($"相机{cam.CameraId}", $"Cam{cam.CameraId}") : I18n.T($"相机{IndexOfCameraById(it.CameraId) + 1}", $"Cam{IndexOfCameraById(it.CameraId) + 1}"))
                        : cam.Name;
                    return $"{camName}·{I18n.T($"点位{it.StationNo}", $"Point {it.StationNo}")}";
                }
                return I18n.T($"窗口{w}", $"Windows {w}");
            }
            // 兜底（编辑副本缺失）：退回按相机点位表区间定位（旧逻辑）
            var starts = DisplayConfig.AutoFitCameraStarts(_cameras, _matrixModel);
            for (int i = 0; i < _cameras.Count && i < starts.Count; i++)
            {
                if (_cameras[i] == null) continue;   // 空安全：配置被手改成 null 元素时跳过，不崩
                var table = _cameras[i].ProgramsFor(_matrixModel);
                if (table == null || table.Count == 0) continue;
                if (w >= starts[i] && w < starts[i] + table.Count)
                {
                    var it = table[w - starts[i]];
                    string camName = string.IsNullOrWhiteSpace(_cameras[i].Name)
                        ? ((_cameras[i].CameraId > 0) ? I18n.T($"相机{_cameras[i].CameraId}", $"Cam{_cameras[i].CameraId}") : I18n.T($"相机{i + 1}", $"Cam{i + 1}"))
                        : _cameras[i].Name;
                    return $"{camName}·{I18n.T($"点位{(it == null ? w : it.StationNo)}", $"Point {(it == null ? w : it.StationNo)}")}";
                }
            }
            return I18n.T($"窗口{w}", $"Windows {w}");
        }

        /// <summary>
        /// 窗口点位的"短文本"（V2.18.21）：窄格子放不下完整"上相机·点位3"时胶囊自动降级显示。
        /// 中文取相机名首字（"上相机"→"上"）+ "点3"；英文取 "C{相机ID}" + "P3"。
        /// 只用于显示降级，不参与任何配置/反查（反查键恒为 (CameraId, StationNo)）。
        /// </summary>
        private string ResolveWindowSourceShort(int w)
        {
            if (_windowPointEdits.TryGetValue(_matrixModel, out var map)
                && map != null && w >= 1 && w <= map.Count)
            {
                var it = map[w - 1];
                if (it == null) return I18n.T("空", "Empty");
                var cam = FindCameraById(it.CameraId);
                string camName = cam == null || string.IsNullOrWhiteSpace(cam.Name) ? "" : cam.Name.Trim();
                string shortCam;
                if (I18n.Language == "en-US")
                {
                    shortCam = it.CameraId > 0
                        ? "C" + it.CameraId
                        : (camName.Length > 0 ? camName.Substring(0, Math.Min(3, camName.Length)) : "?");
                    return shortCam + "·P" + it.StationNo;
                }
                shortCam = camName.Length > 0
                    ? camName.Substring(0, 1)
                    : (it.CameraId > 0 ? "相" + it.CameraId : "?");
                return shortCam + "·点" + it.StationNo;
            }
            return ResolveWindowSource(w);
        }

        /// <summary>按相机ID在配置列表里找相机；找不到返回 null。兜底规则与 ProductionCoordinator
        /// 的 CameraIdFor 一致（CameraId&gt;0 用真编号，0 回退行序），保证编辑显示与运行时反查同钥匙。</summary>
        private CameraConfig FindCameraById(int cameraId)
        {
            if (cameraId <= 0 || _cameras == null) return null;
            for (int i = 0; i < _cameras.Count; i++)
            {
                if (_cameras[i] != null)
                {
                    int id = _cameras[i].CameraId > 0 ? _cameras[i].CameraId : i + 1;
                    if (id == cameraId) return _cameras[i];
                }
            }
            return null;
        }

        /// <summary>按相机ID反查相机列表下标（0 起）；找不到返回 -1。见 FindCameraById。</summary>
        private int IndexOfCameraById(int cameraId)
        {
            if (cameraId <= 0 || _cameras == null) return -1;
            for (int i = 0; i < _cameras.Count; i++)
            {
                if (_cameras[i] != null)
                {
                    int id = _cameras[i].CameraId > 0 ? _cameras[i].CameraId : i + 1;
                    if (id == cameraId) return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// 确定：把编辑副本整体写回目标（各相机点位→程序号映射，含按型号分表），再关闭。
        /// 写回规则（V2.8；V2.12.x 起不再写默认表）：
        ///   - 所有型号槽位 → CameraConfig.ModelStationPrograms（按型号名合并：已有同名表更新
        ///     Programs，没有的追加；没编辑过的型号表原样保留不丢）；StationPrograms 默认表不碰。
        /// V2.12.1 起【不写回 WindowStationMap】（已退役：点位由相机点位表唯一决定，运行时/显示/
        /// 存图都不读它，写回反而污染历史字段）；窗口禁用状态照常写回。
        /// 两处都是"同实例引用写回"，设置窗体点保存时自动带上最新值。
        /// </summary>
        private void OnOk()
        {
            FlushProgramGrid();                                   // 先把当前表格内容落回编辑副本
            // V1.12.28：把"窗口是否启用"编辑副本整体写回（同实例引用，设置窗体保存时自动落盘）
            _enabledTarget.Clear();
            _enabledTarget.AddRange(_enabled);

            // V2.13：把"窗口↔点位映射"编辑副本整体写回 WindowPointMaps（按型号分表合并）：
            //   每个编辑过的型号 → 同名表更新 Points（长度=该型号窗口总数，构造/切型号时已保证），
            //   没有同名表则追加；没编辑过的型号原样保留不丢。
            if (_windowPointMapsTarget != null)
            {
                foreach (var kv in _windowPointEdits)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;   // 空 key/空表防御
                    var m = _windowPointMapsTarget.FirstOrDefault(x => x != null
                        && string.Equals(x.ModelName, kv.Key, StringComparison.OrdinalIgnoreCase));
                    if (m == null)
                    {
                        m = new ModelWindowPointMap { ModelName = kv.Key, Points = new List<WindowPointItem>() };
                        _windowPointMapsTarget.Add(m);
                    }
                    m.Points = kv.Value;
                }
            }

            // 被删空、本次【不写回】的型号槽（V2.10.1）：逐个收集，结尾弹窗提示用户，
            // 避免"删光映射行却发现没生效、也没提示"。
            var emptySlots = new List<string>();

            for (int i = 0; i < _cameras.Count; i++)
            {
                var cam = _cameras[i];
                var dict = _programEdits[i];
                // V2.12.x 起不再编辑/写回 StationPrograms（默认不区分型号表）：型号下拉已无"默认"项，
                // 该表只作旧配置/无型号时的运行时回退（ProgramsFor 型号没配表才查它），保留原值不动，
                // 防止用户从旧配置升级后一点确定把默认表误清空成空表。
                // 型号表 → ModelStationPrograms：按型号名合并，未编辑的型号表不碰
                var dest = cam.ModelStationPrograms ?? new List<ModelStationPrograms>();
                foreach (var kv in dict)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;          // 空 key 防御（正常不会出现）
                    if (kv.Value == null || kv.Value.Count == 0)
                    {
                        // V2.10.1 空表【沿用该型号既有映射、不写空表】：防止用户删光映射行把配置
                        // 误删掉。但"删了没生效"需要明示，否则现场以为清掉了其实还在按旧表切程序。
                        emptySlots.Add($"相机「{(string.IsNullOrWhiteSpace(cam.Name) ? (cam.CameraId > 0 ? "相机" + cam.CameraId : "相机" + (i + 1)) : cam.Name)}」型号「{kv.Key}」");
                        continue;
                    }
                    var m = dest.FirstOrDefault(x =>
                        string.Equals(x?.ModelName, kv.Key, StringComparison.OrdinalIgnoreCase));
                    if (m == null)
                    {
                        m = new ModelStationPrograms { ModelName = kv.Key, Programs = new List<StationProgramItem>() };
                        dest.Add(m);
                    }
                    m.Programs = kv.Value;
                }
                cam.ModelStationPrograms = dest;
            }

            if (emptySlots.Count > 0)
            {
                MessageBox.Show(
                    I18n.T("以下【相机+型号】的程序映射表已清空，本次【保留该型号原有映射】、不写入空表：\r\n" +
                    string.Join("\r\n", emptySlots) +
                    "\r\n\r\n解释：型号表为空时运行时仍会按该型号既有的 programStationPrograms 配置切程序。" +
                    "如确实要让整张型号表失效，请直接编辑 appconfig.json 的 modelStationPrograms 删掉对应型号节点；" +
                    "只删部分点位则直接在表里删掉那几行即可。",
                    "The following camera+model program mapping tables were emptied; the model's existing mapping is KEPT (no empty table written):\r\n" +
                    string.Join("\r\n", emptySlots) +
                    "\r\n\r\nNote: an empty model table still switches programs using the model's existing modelStationPrograms config at runtime." +
                    "To truly disable a whole model table, edit appconfig.json and remove that model node under modelStationPrograms;" +
                    "to remove only some points, just delete those rows in the table."),
                    I18n.T("映射表为空", "Empty mapping table"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            DialogResult = DialogResult.OK;
        }

        /// <summary>
        /// V2.15.0 国际化：按当前语言刷新全部静态控件文本（Designer 里的中文只是默认值，
        /// 运行时由这里覆盖）。本窗体是模态对话框、打开期间语言不会变，只在构造末尾调用一次。
        /// 程序号下拉的"不切换"文案由 NoSwitch 常量统一（显示/判断三处共用），格子文本由
        /// RefreshCells / ResolveWindowSource 按语言实时渲染，不在这里处理。
        /// </summary>
        private void ApplyLanguage()
        {
            Text = I18n.T("窗口/点位与相机程序配置", "Window/Point & Camera Program Config");
            grpProgram.Text = I18n.T("相机程序映射（点位 → 相机程序号，每台相机各自一张表）",
                "Camera Program Mapping (point → camera program number, one table per camera)");
            lblCamera.Text = I18n.T("相机：", "Camera:");
            lblModel.Text = I18n.T("型号：", "Model:");
            lblProgHint.Text = I18n.T("按“相机+型号”查表切程序；\r\n型号没配表时回退该相机的旧映射表。",
                "Programs are switched by camera+model lookup;\r\nfalls back to the camera's legacy table when the model has no table.");
            btnAddProg.Text = I18n.T("新增映射", "Add Mapping");
            btnDelProg.Text = I18n.T("删除选中行", "Delete Selected Row");
            btnEditPoint.Text = I18n.T("编辑点位", "Edit Point");
            btnReset.Text = I18n.T("恢复默认", "Reset Default");
            btnDisable.Text = I18n.T("禁用/启用", "Disable/Enable");
            btnOk.Text = I18n.T("确定", "OK");
            btnCancel.Text = I18n.T("取消", "Cancel");
            colStation.HeaderText = I18n.T("点位（选择）", "Point (select)");
            colProgram.HeaderText = I18n.T("相机程序号（选择）", "Camera Program No. (select)");
            lblHint.Text = HintDefaultText();
            // V2.15.9：按钮/提示文本设置完后再按语言重算布局与 btnDisable 宽度。不能只依赖
            // lblHint.TextChanged（WireEvents 里首次触发时 btnDisable.Text 还是中文设计值"禁用/启用"，
            // 英文"Disable/Enable"宽度根本没被测量；且 ApplyLanguage 里 lblHint.Text 设为与当前相同
            // 的文本不触发事件）——这里显式调用一次，确保英文按钮宽度按英文文本实测撑开。
            ApplyHintHeightForLanguage();
        }

        /// <summary>
        /// 主题上色（V2.16.2 深色模式）：打开瞬间按当前主题全量上色。
        /// 格子按钮的底色是"三态语义"（禁用灰/空窗浅灰/高亮黄蓝绿，见 RefreshCells），
        /// 通用 ApplyTo 会把它洗成普通按钮底——上色后立即 RefreshCells() 按状态重刷回来，
        /// 语义优先于主题（深色下格子保持浅底语义，保证可读与功能正确）。
        /// 模态期间主题不变，无需订阅 ThemeChanged 事件。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);
            try { RefreshCells(); } catch { }
        }

        /// <summary>
        /// 拖动时跟随鼠标的"点位胶囊幽灵"（V2.18.21）。
        /// <para>为什么不直接复用 WindowSlotCell：幽灵要半透明感、不响应鼠标、尺寸随文字自适应，
        /// 用一个极薄的 Panel 自绘即可（约 40 行），比拼一个通用控件简单。</para>
        /// <para><b>Enabled=false 是红线</b>：幽灵会盖住鼠标下方的目标格（V2.18.23 起幽灵严格跟手、
        /// 中心基本就在指针处）；若它参与命中测试，拖到格子边缘时命中会打到幽灵上，导致目标格闪断。
        /// 禁用后它只画不接收鼠标。</para>
        /// </summary>
        private sealed class DragGhostPanel : Panel
        {
            private string _caption = "";

            /// <summary>胶囊文字（"上相机·点位3"）。赋值时按文字宽度自适应胶囊宽度。</summary>
            public string Caption
            {
                get { return _caption; }
                set
                {
                    _caption = value ?? "";
                    Font f = Font;
                    if (f == null) return;
                    Size sz = TextRenderer.MeasureText(_caption, f, new Size(int.MaxValue, 60),
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                    // 240px 上限：格子约 94px 宽，拖影太宽会盖住两个格子、影响判断目标。
                    Width = Math.Max(84, Math.Min(240, sz.Width + 26));
                    Invalidate();
                }
            }

            public DragGhostPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint
                         | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint, true);
                Size = new Size(150, 28);
                Cursor = Cursors.SizeAll;
                Enabled = false;   // 不参与命中（见类注释红线）
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle rect = new Rectangle(1, 1, Width - 3, Height - 4);

                // 阴影 + 品牌蓝胶囊 + 白字：一眼看出"手里拿着一个点位"
                using (GraphicsPath shadow = UiRound.RoundPath(
                    new Rectangle(rect.X, rect.Y + 2, rect.Width, rect.Height), true))
                using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(60, 10, 30, 60)))
                {
                    g.FillPath(shadowBrush, shadow);
                }
                using (GraphicsPath path = UiRound.RoundPath(rect, true))
                using (SolidBrush brush = new SolidBrush(AppTheme.PrimaryBlue))
                using (Pen pen = new Pen(Color.FromArgb(235, 255, 255, 255), 1.4f))
                {
                    g.FillPath(brush, path);
                    g.DrawPath(pen, path);
                }

                TextRenderer.DrawText(g, Caption ?? "", Font, rect, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPadding);
            }
        }
    }
}