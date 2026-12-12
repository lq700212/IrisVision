using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using IrisVision.Controls;
using IrisVision.Models;
using IrisVision.Utils;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Views
{
    /// <summary>
    /// 窗口/点位与相机程序配置对话框：它同时管两个映射（V1.12.25 起同页混排）：
    ///   ① 【窗口 ↔ 相机点位】可视化格子矩阵（V2.12.1 起统一模型，V2.13 起支持手动编辑）：
    ///      每个格子=一个显示窗口，默认按"前上相机后下相机、各相机点位表顺序"铺排（点数=
    ///      各相机点位表条目和），格子下方标注"归属相机·点位号"（如上相机·点位3）；
    ///      **V2.13 恢复手动编辑；V2.18.21 起换位改为直接拖拽；V2.18.27 起换点位只走拖拽**：
    ///      鼠标按住点位方块拖到另一窗口即可交换位置（任意两窗口，含跨相机、含空窗口；不同相机点号相同
    ///      但点位不同，靠"归属相机·点位号"二元组区分）/ 恢复默认（重置出厂铺排 + 全部启用）——
    ///      自适应/非自适应都可用，结果存进 DisplayConfig.WindowPointMaps（按型号分表）。
    ///      **两层视觉（V2.18.25 方块两行）**：底层=固定窗口槽位（左上角"窗口 N"徽标永不交换），
    ///      下方=可拖动的点位方块（第 1 行相机名、第 2 行"P001 · 点位1"）——序号不动、只有点位可搬。
    ///   ② 【点位 → 相机程序号】每台相机各自一张表（V1.12.25 新增），**V2.8 起再按产品型号分表**：
    ///      同一台相机的程序库会随产品型号变化（如"上相机"型号 U171-A 用 P000~P012、Z121-A/B/C 用 P013~P031），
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
    /// │ 型号: [cmbModel▾] [点位表…]              [恢复默认] ← V2.18.35 移到这 │
    /// │ ┌──────────────────────────────┐                                   │
    /// │ │ 窗口↔点位矩阵（序号 + 方块两行）                                   │
    /// │ │ ┌──────┬──────┬──────┬──────┐                                    │
    /// │ │ │窗口1 │窗口2 │窗口3 │窗口4 │ ← 左上角序号永不交换（槽位）        │
    /// │ │ │上相机│上相机│上相机│下相机│ ← 第 1 行相机名（仅显示）            │
    /// │ │ │P000·1│P001·2│P002·3│P003·4│ ← 第 2 行程序号·点位（双击整格编辑）  │
    /// │ │ └──────┴──────┴──────┴──────┘  每格右上角有禁用/启用圆钮：点击切换   │
    /// │ └──────────────────────────────┘  （右键同效；空窗口不显示该钮）    │
    /// │ [增加窗口] 数量[1▲▼]      〔HintToast 居中〕        [确定] [取消]  │
    /// └───────────────────────────────────────────────────────────────────┘
    ///
    /// 【V2.18.29 提示体系重做（用户："显示的东西太多了，看着烦"）】
    ///   删除顶部常驻说明标签 lblHint（连同它的悬停 ToolTip、每格 ToolTip 一起删），
    ///   矩阵上移 48px、窗体变矮。提示改为**事件式**：
    ///   - 打开时在按钮行中间浮出一次"拖方块换位 · 双击格子改点位/程序 · 右上圆钮禁用"
    ///     （V2.18.30 起 4.2 秒自动消失；普通确认 3.2 秒；品牌蓝底白字粗体，一眼可见）；
    ///   - 交换 / 禁用切换 / 恢复默认后浮出一条短结果提示（3.2 秒自动消失）；
    ///   - 拖动过程不写任何文字——ghost 跟手 + 目标格蓝色呼吸 + 源格留空已经说明一切。
    ///   提示浮层 <see cref="HintToast"/> 只占底部按钮行中间的空档，不遮矩阵、不占布局。
    ///
    /// 【V2.18.25 融合改造（为什么删掉"相机程序映射"分组框与【编辑点位】）】
    ///   ① 程序号是"这个点位"的属性，不是窗口的属性——格子里本来就写着"上相机·点位3"，
    ///      把程序号放进同一格，用户不用在"格子"和"表格"之间来回对照，也不会出现
    ///      "看着窗口 5 的图、改着表格第 3 行"的错位操作；
    ///   ② 原表格的【新增映射】【删除选中行】语义（该点位不切程序）可以用程序号
    ///      选择框里的"不切换"选项表达，不需要独立行级增删；
    ///      **V2.18.36 修正**：点位行的建立/删除是"点位表"本身的事，不能靠程序号下拉表达——
    ///      见下方【V2.18.36 点位表从零建立】。
    ///   ③ 【编辑点位】已被 V2.18.21 的拖拽完全覆盖：候选点位 = 该型号各相机点位表
    ///      全部点位，而窗口数 ≥ 点位数 → 每个候选必然已被某窗口占用 → 选中必触发互换
    ///      = "把点位拖到那一格松手"，是同一个操作的两套入口，留一个即可；
    ///   ⑤ **交互口径（用户明确要求）**：单击只选中、**双击才编辑**——双击格子弹【窗口 N】弹窗，
    ///      左边选程序号、右边选点位号（V2.18.32 起点位也可在弹窗里改，空窗口双击即可设置点位）；
    ///      拖拽时方块保持原样移动（源格保持原样）。
    ///
    /// 【V2.18.32 增加窗口（用户需求）】
    ///   底部【增加窗口】按钮 + 右侧数量框：点一次给当前型号追加 N 个【空窗口】——
    ///   点位/程序号都为空（Points 尾部 null），双击格子即可在弹窗里选点位和程序号。
    ///   追加数按型号存 DisplayConfig.WindowPointMaps[型号].ExtraWindows，窗口总数 =
    ///   max(行×列, 点位数+额外窗口)（见 DisplayConfig.ResolveLayout），点【确定】才写回配置。
    ///   空窗口的配置方式：双击弹窗选点位（若该点位已被别的窗口占用则两窗口交换），
    ///   或按住别的窗口点位方块拖进来（拖拽换位，见 SwapCells）。
    ///
    /// 【V2.18.36 点位表从零建立（新增型号后的死结）】
    ///   V2.18.25 删掉"相机程序映射"表格后，"给一个从没配过的产品型号建第一个点位"变成死胡同：
    ///   窗口数按点位数算（0 个 → 1 格）、双击弹窗又只能从"已有点位"里选 → 弹"没有可用点位"。
    ///   现在补回建点位能力（**不回到主界面表格**，两个入口都只写编辑副本、点确定才生效）：
    ///   ① 【点位表…】按钮（型号行、型号下拉右侧）：按相机给"起点~终点 + 默认程序号"批量建，
    ///      已有点位保留原程序号，单相机单次上限 200 个；
    ///   ② 【窗口 N】弹窗：相机下拉 + 点位号数字框（1~9999），输入表里没有的号 = 新建点位，
    ///      点位数 +1、窗口自动补齐。
    ///   布局计算与点位候选一律读**编辑副本视图**（BuildEditCameraView）——新点位还没写回
    ///   原配置，直接读 _cameras 会看不见（点数不涨、窗口不增、候选仍为空）。
    ///   ⚠️ SetProgramNo 的 -1（不切换）**不再删点位行**：点位行存在=这台相机负责该点位，
    ///   与拍之前切不切程序无关；V2.18.25 曾用 -1 当"删行"，会让新点位选不切换时凭空消失。
    ///
    /// 【为什么这么做】
    ///   - 窗口总数 = 布局窗口数（DisplayConfig.ResolveLayout.windowCount：自适应=各相机按当前型号
    ///     点位表条目和+额外窗口，上下相机点位号从 1 起会重复；非自适=max(用户行列乘积,
    ///     点位数+额外窗口)，点位不够时多出的格子是【空窗口】，见下方"空窗口"说明）。默认窗口=点位表
    ///     条目顺序铺排；V2.13 起在保持该总数前提下允许手动调整"哪个窗口对应哪台相机的哪个点位"
    ///     （现场调整两路内容、给窗口换点位），自适应/非自适应都可编辑——只影响矩阵行列形状，
    ///     不影响点位编辑。
    ///   - 程序号与点位同页：两者强关联（一次到的件、谁拍、拍时切哪个程序），
    ///     放进同一格一起配，避免到处找。
    ///   【统一模型（V2.12.1）+ 独立映射（V2.13）+ 空窗口（V2.14.18）】窗口总数 = ResolveLayout
    ///     .windowCount（自适应=点位数+额外窗口；非自适=max(行×列, 点位数+额外窗口)、含空窗口）；
    ///     窗口↔点位对应默认=相机点位表顺序铺排（尾部多出的格子=空窗口 null 条目），手动编辑后写
    ///     DisplayConfig.WindowPointMaps（按型号分表，见 DefaultWindowPointMap / ResolveWindowPointMap）。
    ///     主界面切型号、或本窗体型号下拉切型号时，矩阵都会跟随重建（ApplyMatrixForModel）。
    ///   【空窗口（V2.14.18）】非自适下点位不够时，行列乘积多出的格子显示为"空窗口（无点位）"：
    ///     - 主界面照样建这个窗口占位（显示区被填满），只是不接图；协调器不会给空窗口发图；
    ///     - **按住另一个窗口的点位方块拖到空窗口上松手**即可把点位搬进来（空窗口变成该点位的窗口、
    ///       原窗口变空，禁用状态随点位一起迁移）；
    ///     - 【禁用/启用】对空窗口不可用（无"点位坏了停用"语义），
    ///       空窗口不显示右上角圆钮、右键也被拦下；【恢复默认】把空窗口还原为出厂铺排（尾部 null）。
    ///   【禁用窗口/点位（V1.12.28；V2.18.28 换入口）】点格子**右上角的小圆钮**、或**右键点击格子**，
    ///   切换某窗口的启停（两种入口等价；底部【禁用/启用】按钮已按用户要求删除）。
    ///   未禁用时圆钮是红圈禁止符（点它=禁用），已禁用时是绿圈对勾（点它=启用），一眼可分：
    ///   禁用的格子显示灰底"已禁用"；生效后主界面该窗口不显示（矩阵紧凑重排）、PLC 拍照请求写到
    ///   该点位时上位机不触发相机、不显示、不存图、不计数，直接把结果写成 3（跳过）让 PLC 走下一工位。
    /// 所有改动先落在内存编辑副本上，点"确定"才写回 **各型号的窗口启用状态**
    ///   （ModelWindowPointMap.Enabled，V3.0.0 起按型号存）、WindowPointMaps 与各相机
    ///   ModelStationPrograms（同一实例引用，保证设置窗体保存时拿到最新值）；
    ///   WindowStationMap 已退役不再写回（见 DisplayConfig.WindowStationMap 注释）。
    ///   【格子高亮配色（V2.14.21，V2.18.21 扩展拖拽目标蓝）】四种状态四种颜色、互不混淆：
    ///   普通选中=浅黄（_selectedIdx，单击选中的提示高亮，V2.18.28 起不再承担"禁用按钮定位"）；拖拽目标=浅蓝（_dropTarget，
    ///   拖到哪一格、那格就亮蓝并呼吸，松手即交换）；交换完成（拖拽换位）
    ///   后参与互换的两扇窗=绿色（SwapDoneColor）做 1.6s 呼吸脉冲后自动熄灭（_swapFlash +
    ///   _flashTimer）；禁用格子高亮时只加同色粗边框、底色保持灰不换
    ///   （见 RefreshCells/EmphasisFor/WindowSlotCell）。
    /// </summary>
    public partial class WindowPointForm : Form
    {
        /// <summary>
        /// V2.18.29 丝滑拖拽：给窗体加 WS_EX_COMPOSITED（0x02000000），让所有子控件
        /// （尤其跟手移动的拖动幽灵）由系统在离屏合成后一次性呈现——鼠标快速划过时
        /// 不会在旧位置残留半透明影子。这是 WinForms 消除子控件移动拖影的通用手段；
        /// 本窗只有 20~30 个自绘格子、体积很小，合成开销可忽略。
        /// <para>为什么不用 WS_EX_LAYERED：整窗分层会与 UiRound.MakeFormRound 的圆角 Region
        /// 相互干扰（边缘发黑/点击穿透），而本窗需要真实的圆角窗形。</para>
        /// </summary>
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000;   // WS_EX_COMPOSITED
                return cp;
            }
        }

        /// <summary>历史兼容副本（V2.12.1 起 WindowStationMap 已退役）：仅保留对齐长度 +
        /// 作为点位列下拉的兜底候选，确定时【不写回】目标配置（见 OnOk）。</summary>
        private readonly List<int> _map;

        /// <summary>
        /// 窗口↔点位独立映射的编辑副本（V2.13）：外层 Dictionary 的 key=产品型号，
        /// value=该型号下的"窗口→(相机,点位)"映射（长度=该型号窗口总数，Points[i]=窗口 i+1）。
        /// 默认铺排=前上相机后下相机（DisplayConfig.DefaultWindowPointMap）；拖拽换位
        /// 只改这个副本，点确定才写回 WindowPointMaps 目标配置。
        /// </summary>
        private readonly Dictionary<string, List<WindowPointItem>> _windowPointEdits
            = new Dictionary<string, List<WindowPointItem>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>确定时写回的"窗口↔点位映射"目标（DisplayConfig.WindowPointMaps 的引用，V2.13）。</summary>
        private readonly List<ModelWindowPointMap> _windowPointMapsTarget;

        /// <summary>
        /// 各产品型号的"额外窗口数"编辑副本（V2.18.32，按型号存）：key=型号，
        /// value=该型号在"点位数"之外额外增加的窗口数（【增加窗口】按钮累加）。
        /// <para>为什么按型号存：不同型号的点位表条目数/布局不同，额外窗口是"这个型号的显示布局"
        /// 的一部分，切型号各用各的；点【确定】才写回 ModelWindowPointMap.ExtraWindows。</para>
        /// <para>旧配置折算：首次进入某型号时用 <see cref="ResolveExtraFor"/> 把旧版
        /// "非自适行×列多出的空窗口"折算成等值额外窗口数，保证点【增加窗口】能精确 +N。</para>
        /// </summary>
        private readonly Dictionary<string, int> _extraEdits
            = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 【V2.18.32】本次真正点过【增加窗口】的型号集合（大小写不敏感）。
        /// <para>为什么单独记：_extraEdits 里还有 ResolveExtraFor 折算出来的"旧配置行×列空窗口"
        /// 缓存值（只用于让按钮能精确 +N），那不是用户的新意图——点【确定】时**不能**把它写进
        /// 配置（否则用户只是切到某型号看了一眼、什么都没改，配置里也会凭空多出 extraWindows）。
        /// 只有本集合里的型号才在 OnOk 写回 ExtraWindows。</para>
        /// </summary>
        private readonly HashSet<string> _extraTouched
            = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 交换完成后的"闪烁高亮"窗口序号集合（V2.14.21，V2.18.21 起驱动呼吸脉冲）：
        /// 拖拽换位（SwapCells）成功后，参与互换的两扇窗
        /// 加进本集合，用"交换完成绿"高亮并做 1.6s 呼吸脉冲，让用户一眼看到"刚换完的是哪两扇窗"；
        /// 计时结束后自动清空恢复普通底色。与 _selectedIdx（普通选中浅黄）、
        /// _dropTarget（拖拽目标蓝）互相独立，EmphasisFor 按优先级取状态。
        /// </summary>
        private readonly List<int> _swapFlash = new List<int>();

        /// <summary>
        /// 格子动画定时器（V2.18.21 由 V2.14.21 的一次性 1.6s 定时器改造）：
        /// 80ms 一跳，负责 ① 交换完成绿的呼吸脉冲（20 跳 = 1600ms 后自动熄灭）；
        /// ② 拖拽目标格的呼吸边框。**只在有动画进行时运行**（无闪烁、无拖拽目标就 Stop），
        /// 空闲零开销。V2.18.27 起不再驱动"悬停上浮"（用户要求去掉悬停动效）。
        /// </summary>
        private Timer _flashTimer;

        /// <summary>动画定时器跳数（20 跳 ≈ 1600ms，交换完成绿到时熄灭）。</summary>
        private int _flashTicks;

        /// <summary>呼吸相位（弧度，定时器每跳 +0.28 ≈ 1.6s 一个周期；由 sin 转成 0~1 传给格子控件的 Pulse）。</summary>
        private float _pulsePhase;

        // ────────────── 拖拽换位状态（V2.18.21，取代旧"交换位置"按钮两击模式）──────────────
        // 交互：左键按住有点位的格子 → 移动超过系统拖拽阈值 → 进入拖动（点位胶囊变虚线
        // "移动中"、ghost 跟手移动）→ 移到另一格上方（目标格浅蓝呼吸）→ 松手调 SwapCells。
        // 未超过阈值就松手 = 普通单击（选中/取消选中）；点右上角圆钮则直接切换禁用（V2.18.28）。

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

        /// <summary>拖动时跟随鼠标的"点位方块幽灵"（加到窗体顶层，位置随鼠标）。</summary>
        private DragGhostPanel _dragGhost;

        /// <summary>
        /// 拖拽"抓取偏移"（V2.18.23）：ghost 左上角相对鼠标屏幕坐标的差值，进入拖动时
        /// 由 <see cref="AnchorGhostToSource"/> 算一次、整个拖动期间保持不变。
        /// <para>有了它，MoveGhost 就能做到"鼠标移多少、幽灵移多少"——幽灵不再固定贴在
        /// 鼠标右下角，而是从被按住的那颗点位方块的原位浮起，像用手指捏着它拖动。</para>
        private Size _dragGrabOffset;

        /// <summary>格子共用字体（只建一次；WindowSlotCell 按它的字体族再建自用副本）。</summary>
        private Font _cellFont;

        /// <summary>
        /// 操作提示浮层（V2.18.29 取代 lblHint + ToolTip）：只在操作发生的那一刻显示一句短提示，
        /// 2 秒左右自动消失。位置在底部按钮行中间的空档（不遮矩阵、不占布局）。
        /// 平时不可见 = 界面干净；动作后弹出 = 有反馈。
        /// </summary>
        private HintToast _toast;

        /// <summary>提示浮层自动隐藏定时器（每次 ShowHint 重新计时；窗体关闭时释放）。</summary>
        private Timer _toastTimer;

        /// <summary>
        /// 【V2.18.56】型号行圆钮的悬停说明。
        /// <para>为什么又引入 ToolTip（V2.18.29 曾把所有 ToolTip 删光）：那次的诉求是
        /// "页面常驻说明 + 每格 ToolTip 太多、看着烦"；而圆形"+"号**没有任何文字**，
        /// 不解释就成了"不知道是什么的蓝点"。这里只给这一个控件挂一条悬停提示——
        /// 平时不可见、不占布局，只解决"可发现性"，与"页面干净"不冲突。</para>
        /// <para>实例由本类持有、随窗体 Dispose（不是静态，不会根住控件造成泄漏）。</para>
        /// </summary>
        private ToolTip _tip;

        /// <summary>程序号下拉的"不切换"选项文案（V2.15.0 双语）：显示、判断三处共用同一个
        /// 取值，确保英文模式下"No switch"既能显示、字符串比对也匹配。</summary>
        private static string NoSwitch => I18n.T("不切换", "No switch");

        /// <summary>
        /// 【V3.0.0 改为按型号】各产品型号的"窗口是否启用"编辑副本：key=型号，
        /// value=该型号下"第 i+1 号窗口是否启用"（长度=该型号窗口总数）。
        /// <para>为什么按型号存：窗口编号绑定该型号的相机点位表条目顺序，不同型号点位表不同
        /// （U171-A 21 条、Z121-A/C 16 条、Z121-B 15 条），一套全局禁用状态切型号必错位。
        /// 详见 AppConfig.ModelWindowPointMap.Enabled 注释。</para>
        /// <para>初始值来源（<see cref="SeedEnabledFor"/>）：型号表已有 Enabled 用它，否则全部启用。</para>
        /// </summary>
        private readonly Dictionary<string, List<bool>> _enabledEdits
            = new Dictionary<string, List<bool>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 当前矩阵型号的启用编辑副本（= _enabledEdits[_matrixModel] 的引用，切型号时换指向）。
        /// 与 _map 同下标表示"该窗口是否启用"；点【确定】由 OnOk 写回型号表。
        /// </summary>
        private List<bool> _enabled;

        /// <summary>
        /// 本次真正点过"禁用/启用"圆钮的型号集合（V3.0.0，大小写不敏感）。
        /// <para>与 _extraTouched 同一口径：只切到某型号看一眼、什么都没按，
        /// 点【确定】时**不得**往配置里写 enabled 数组（否则浏览即改配置）。</para>
        /// </summary>
        private readonly HashSet<string> _enabledTouched
            = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>相机配置列表（V1.12.25，主配置引用，确定时把各自映射写回）</summary>
        private readonly List<CameraConfig> _cameras;

        /// <summary>每台相机的"点位→程序号"编辑副本（V2.8 起按型号分表，见 BuildProgramGrid）：
        /// 外层下标与 _cameras 对齐；内层 Dictionary 的 key=产品型号名（V2.12.x 起恒为真实型号，
        /// 不再有 ""="默认不区分型号"槽——该功能已移除），value=该型号下的点位→程序号表。</summary>
        private readonly List<Dictionary<string, List<StationProgramItem>>> _programEdits;

        /// <summary>全局产品型号候选列表（构造传入，AppConfig.ProductModels，界面型号下拉候选）。</summary>
        private readonly List<string> _productModels;

        private int _rows;   // 矩阵行数（与主界面一致；切型号会随点位表重算）
        private int _cols;   // 矩阵列数（切型号会随点位表重算）

        /// <summary>是否自适应模式（V2.12.0；V2.14.18 窗口总数两模式不再一致——只自适应=点位数、
        /// 非自适=行列乘积含空窗口，见 ResolveLayout）：自适应时矩阵行列是否按点位自动算。</summary>
        private readonly bool _autoFit;

        /// <summary>当前产品型号（V2.12.0，构建传入：用于初始化矩阵铺排与点位表解析）。</summary>
        private readonly string _productModel;

        /// <summary>
        /// 【V2.18.54】PLC 型号区寄存器个数（`plc.productModelLen`，默认 5）。
        /// <para>只用于"新建型号"时算型号名长度上限（每寄存器 2 个 ASCII 字符），
        /// 与 <see cref="Services.PlcService.WriteProductModel"/> 的打包口径一致——
        /// 超长会被静默截断，界面与 PLC/MES 看到的型号就不一致了，必须提前拦下。</para>
        /// </summary>
        private readonly int _modelNameRegisters;

        /// <summary>当前矩阵正在铺排用的产品型号（V2.12.1）：初始=构建传入当前型号，
        /// 用户在矩阵上方的"型号"下拉切型号时矩阵跟随重建（见 ApplyMatrixForModel）。</summary>
        private string _matrixModel;

        /// <summary>用户手填行列（V2.12.1）：非自适下作为"排列宽度/行数"的形状基准，切型号重建沿用。</summary>
        private readonly int _manualRows;
        private readonly int _manualCols;

        /// <summary>窗口控件总数（V2.14.18；V2.18.32 增加额外窗口）：= DisplayConfig.ResolveLayout.windowCount
        /// （自适应=各相机按当前矩阵型号点位表条目数之和+额外窗口；非自适=max(行列乘积,
        /// 点位数+额外窗口)，点位不够时多出的格子=空窗口，见类头注释；切型号会重算）。
        /// 矩阵格子数 = rows×cols；自适下尾部缺格留空不建格，非自适下补行后尾部可能留空。</summary>
        private int _windowCount;

        /// <summary>
        /// 矩阵格子最小尺寸（V2.18.34，用户实拍"增加窗口后小方块被压扁"的根治口径）。
        /// <para><b>为什么需要</b>：旧版矩阵恒 Dock=Fill 按百分比等分——窗口数一多（如 21 点位 +
        /// 30 额外 = 51 窗 → 7×8），每格只剩约 114×37，两行文字放不下就降级单行、方块被压成
        /// 一条细线，整片矩阵看不清。</para>
        /// <para><b>112×74 怎么来的</b>：格子去掉 Margin(4×2) 后控件约 104×66；
        /// 徽标区 24 + 底部 5 之后可用高约 37，正好容下两行 8pt 文本（needH≈36）；
        /// 宽 104 时方块约 88×36，接近 <see cref="WindowSlotCell"/> 的 PillAspect=2.6 观感。</para>
        /// <para><b>语义</b>：格子不小于这个尺寸；放不下就让 pnlMatrix 出滚动条（见
        /// <see cref="ApplyMatrixScrollLayout"/>），口径与主界面矩阵"铺满/滚动"一致。</para>
        /// </summary>
        private const int MinCellWidth = 112;
        private const int MinCellHeight = 74;

        /// <summary>格子控件矩阵（行×列），Tag 存格子序号（0 起）。V2.18.21 起为双层自绘控件
        /// 「固定序号徽标 + 可拖动点位方块」，V2.18.25 再加一条序号徽标。</summary>
        private WindowSlotCell[,] _cells;

        /// <summary>当前选中的格子序号（-1 = 未选中）；单击高亮提示（V2.18.28 起不再用于禁用按钮定位）。</summary>
        private int _selectedIdx = -1;

        /// <summary>全量型号候选（_productModel ∪ _productModels，型号下拉候选，见 InitModelSelector）。</summary>
        private List<string> _allModels = new List<string>();

        /// <summary>
        /// 【V2.18.54】本次在弹窗里**新建**的产品型号名（按创建顺序）。
        /// <para>为什么要单独记：型号集合的唯一权威是 `plc.modelIndexes`（见 ConfigStore
        /// 的 SyncProductModelsFromIndexes 注释），而本窗只拿到候选列表的副本，无法安全地
        /// 直接改配置。故这里只记录"用户新建了哪些型号"，由调用方（SettingsForm）在
        /// <see cref="DialogResult"/> = OK 时统一写进映射表——点【取消】则整体丢弃，
        /// 与点位表/窗口映射的"副本式编辑"口径完全一致。</para>
        /// </summary>
        private readonly List<string> _newModels = new List<string>();

        /// <summary>
        /// 【V2.18.54】本次新建的产品型号名（只读语义，供调用方在 OK 后写进型号集合）。
        /// 未新建任何型号时为空列表。
        /// </summary>
        public List<string> NewModelNames
        {
            get { return new List<string>(_newModels); }
        }

        /// <summary>初始化型号下拉期间置 true，抑制 SelectedIndexChanged 重入（避免构造期误触发矩阵重建）。</summary>
        private bool _syncing;

        /// <summary>
        /// 型号变更通知回调（V2.12.x，延迟生效）：用户在程序映射区型号下拉里切型号时触发（传新型号名）。
        /// 现在上游（SettingsForm）只在回调里同步设置页"产品型号"下拉（OnSave 写 _cfg.ProductModel），
        /// **不实时切主界面运营型号**——MainForm 的标题栏型号/窗口矩阵/协调器统一等用户点【保存】后
        /// ApplyRuntimeConfig 刷新（避免配置对话框里翻型号时主界面矩阵跟着乱跳）。为 null 时不回调。
        /// </summary>
        private readonly Action<string> _onModelChanged;

public WindowPointForm(List<int> targetMap, int rows, int cols, List<CameraConfig> cameras,
            List<string> productModels, bool autoFit, string productModel,
            List<ModelWindowPointMap> windowPointMaps, Action<string> onModelChanged = null,
            int modelNameRegisters = 5)
        {
            // 注意：targetMap（WindowStationMap）参数仍接收但 V2.12.1 起不再写回（点位由相机点位表
            // 决定），保留参数仅为兼容调用方签名；本窗体实际落盘的只有 **按型号的窗口启用状态**
            // （ModelWindowPointMap.Enabled，V3.0.0）+ 相机点位表 + V2.13 的窗口↔点位独立映射
            // （windowPointMaps，见 _windowPointMapsTarget）。
            _cameras = cameras ?? new List<CameraConfig>();
            _productModels = productModels ?? new List<string>();
            _autoFit = autoFit;
            _productModel = productModel ?? "";
            _onModelChanged = onModelChanged;
            // V2.18.54：PLC 型号区寄存器数（新建型号时的名称长度上限依据），钳到 1~20
            // 与 PlcService.WriteProductModel 一致，异常配置也不会算出离谱的上限。
            _modelNameRegisters = Math.Max(1, Math.Min(20, modelNameRegisters));
            _windowPointMapsTarget = windowPointMaps ?? new List<ModelWindowPointMap>();

            // 矩阵当前铺排用的产品型号（V2.12.1）：初始=构建传入的当前运营型号；之后用户在下部
            // "相机程序映射区"型号下拉里切型号时矩阵跟随重建（见 cmbModel.SelectedIndexChanged）。
            _matrixModel = _productModel;
            _manualRows = Math.Max(1, rows);
            _manualCols = Math.Max(1, cols);

            // 统一布局（V2.12.1；V2.14.18 语义更新；V2.18.32 增加额外窗口）：
            // 窗口总数 = ResolveLayout.windowCount——自适应 = 点位数 + 额外窗口、行列自动算；
            // 非自适 = max(手填行×列, 点位数 + 额外窗口)（放不下自动补行；旧配置的行×列空窗口原样保留）。
            // 额外窗口数按型号从 WindowPointMaps 读，首次进入时把旧"行×列空窗口"折算成等值额外窗口。
            var layout = DisplayConfig.ResolveLayout(_cameras, _matrixModel, _autoFit, _manualRows, _manualCols,
                ResolveExtraFor(_matrixModel));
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

            // 复制一份"窗口是否启用"编辑副本（V1.12.28；V3.0.0 改为按型号存）。
            _enabledEdits[_matrixModel] = SeedEnabledFor(_matrixModel, total);
            _enabled = _enabledEdits[_matrixModel];

            // V2.13：为当前铺排型号 seed 窗口↔点位编辑副本（默认=前上相机后下相机铺排）。
            // 若目标配置里已有该型号的已编辑映射（长度=该型号窗口总数），载入继续编辑——
            // 保证"上次改过的点位/交换"下次打开还能看到、能再改。
            // 【V2.14.x 修复"取消也生效"】目标配置（WindowPointMaps）里的 Points 是持久化引用，
            // 必须深拷贝一份当编辑副本。若直接引用它，SwapCells/ResetAll
            // 的改动会立刻污染配置——用户点【取消】点位改动照样生效、后续设置页保存照落盘
            // （_enabledEdits/_programEdits 本来就是副本，唯独这里漏了拷贝）。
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
            // V2.18.29 拖拽丝滑：窗体外层双缓冲。拖动"点位幽灵"（子控件）时会频繁移动位置，
            // 旧位置由 Form 重绘擦除；不开双缓冲时快速拖动会出现"走过的路上残留半张幽灵"的拖影。
            // 只影响窗体自身背景的重绘，格子/幽灵各自已是双缓冲自绘，互不影响。
            DoubleBuffered = true;
            // V2.18.21：控件建好立刻给自动补的 32px 标题栏整体腾位（纯绝对定位窗必须自己腾，
            // 见方法注释）。标题栏腾位与提示标签无关（V2.18.29 已删除 lblHint）。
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
            // V2.18.29 提示浮层：默认隐藏，操作时由 ShowHint 弹出并重新计时。
            // V2.18.30 时长 2.2s → 3.2s：蓝底白字更醒目后，仍要留足"扫一眼看清"的时间
            // （用户反馈"有时候都注意不到，提示就消失了"）。
            _toast = new HintToast();
            _toastTimer = new Timer { Interval = 3200 };
            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                if (_toast != null) _toast.Visible = false;
            };
            Controls.Add(_toast);
            // V2.18.56：圆钮悬停说明（只有这一个控件挂 ToolTip，见 _tip 字段注释）。
            // 建在这里（WireEvents 之前）——WireEvents 里会往里 SetToolTip。
            _tip = new ToolTip();
            FormClosed += (s, e) =>
            {
                _flashTimer?.Stop();
                _flashTimer?.Dispose();
                _flashTimer = null;
                _toastTimer?.Stop();
                _toastTimer?.Dispose();
                _toastTimer = null;
                // ToolTip 内部持有窗口句柄，必须显式 Dispose（不 Dispose 会随进程泄漏一个隐藏窗）。
                _tip?.Dispose();
                _tip = null;
                if (_dragGhost != null)
                {
                    Controls.Remove(_dragGhost);
                    _dragGhost.Dispose();
                    _dragGhost = null;
                }
                // 提示浮层：字体由控件自建副本，Dispose 里释放（见 HintToast）。
                if (_toast != null)
                {
                    Controls.Remove(_toast);
                    _toast.Dispose();
                    _toast = null;
                }
                // 字体放在 ghost 之后释放：ghost 绘制时引用它，顺序反了会用到已释放对象。
                _cellFont?.Dispose();
                _cellFont = null;
            };
            // 三处统一字号（8pt 常规：格子结构、序号徽标 7.5pt、点位方块 8pt，由控件自建副本）
            _cellFont = new Font("Microsoft YaHei", 8F, FontStyle.Bold);
            BuildMatrix();              // 按 _rows×_cols 动态生成窗口格子按钮
            InitModelSelector();        // 初始化"型号"下拉（V2.18.25：取代原相机程序映射区）
            WireEvents();               // 挂按钮/格子交互
            RefreshCells();             // 首次填充"编号 + 程序号 + 相机·点位"文字
            ApplyLanguage();            // V2.15.0 国际化：按当前语言初始化文本
            ApplyTheme();               // V2.16.2 深色模式：打开瞬间按当前主题上色（模态期间主题不变，无需订阅事件）
            // V2.18.13：弹窗圆角化（本窗无自绘横幅标题栏 → 自动补一条蓝色标题栏+关闭钮）。
            // 腾位已在 InitializeComponent 之后完成（MakeRoomForAutoHeader），这里补标题栏即可。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：本窗设计 860×438（含 32px 自绘标题栏），
            // 大屏等比放大、小屏等比缩小；矩阵区 pnlMatrix 自带 AutoScroll +
            // ApplyMatrixScrollLayout（订阅 ClientSizeChanged），Scale 后会自动重算。
            // 必须在 ShowHint 之前调用——Toast 按窗体中心定位，先缩放再算才居中。
            UiLayout.FitDialog(this);
            // V2.18.29 打开时的一次性操作引导：只浮出几秒就消失，之后界面保持零常驻文字。
            // V2.18.30 引导 2.5s → 4.2s：首次打开信息量最大，蓝底白字 + 更长停留，
            // 用户来得及看完"拖方块换位 / 双击改程序 / 圆钮禁用"三条。
            // 放在最后：需要按钮行位置已由 MakeRoomForAutoHeader 定好，Toast 才能对齐空档。
            ShowHint(I18n.T(
                "双击格子编辑 · 拖方块换位",
                "Double-click to edit · drag to swap"),
                4200);
        }

        /// <summary>
        /// V2.18.21：给 <see cref="UiRound.MakeFormRound"/> 自动补的 32px 标题栏整体腾位置。
        /// <para><b>为什么必须自己腾（实测坐实）</b>：本窗是纯绝对定位（顶层控件全是 Dock=None），
        /// 而库的 <c>ShiftTopContentDown</c> 只把"顶边 &lt; 32"的控件下移——旧版只挪了 lblHint、
        /// 矩阵不动，提示标签第二行被 pnlMatrix 压住（截图实拍：第二行完全看不见）。
        /// V2.18.29 删掉 lblHint 后型号行（Y=16）仍 &lt; 32，若不自腾也会被库单独下移、与矩阵错位。</para>
        /// <para><b>做法（与 DirTreeEditForm.MakeRoomForAutoHeader 同口径）</b>：
        /// 客户区高度 += 标题栏高、所有 Dock=None 顶层控件 Top += 标题栏高。
        /// 相对间距完全不变；标题栏 Dock=Top 恰好占掉新增的 32px。
        /// <b>必须在 MakeFormRound 之前调用</b>。</para>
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
        /// 按某产品型号重建窗口矩阵（V2.12.1）：窗口总数/行列随型号点位表变化（U171-A=上17+下4=21 窗、
        /// Z121-A/B/C=上18+下3=21 窗…，V2.15.21 上相机点位表更新后各型号窗口数一致），切型号必须重建
        /// TableLayoutPanel，否则矩阵跟不上新型号（用户实测的
        /// "切型号后矩阵不刷新"bug 的根治）。步骤：重算布局 → _map/_enabled 重新对齐（保留已有的
        /// 禁用状态，按窗口号前缀截断）→ BuildMatrix 重建格子 → RefreshCells（程序号徽标随型号重查）。
        /// 行列形状：非自适沿用进入对话框时传入手填行列（_manualRows/_manualCols），自适自动算。
        /// </summary>
        private void ApplyMatrixForModel(string model)
        {
            _matrixModel = model ?? "";
            // V2.18.32：窗口总数按"点位数 + 该型号额外窗口数"重算（见 ResolveExtraFor / ResolveLayout）。
            // V2.18.36：用编辑副本视图算——用户可能刚在【点位表…】给该型号新建了点位还没保存，
            // 读原配置会把新点位漏掉（窗口数不涨、切回来又变少）。
            var view = BuildEditCameraView();
            var layout = DisplayConfig.ResolveLayout(view, _matrixModel, _autoFit, _manualRows, _manualCols,
                ResolveExtraFor(_matrixModel));
            _rows = layout.rows;
            _cols = layout.cols;
            _windowCount = layout.windowCount;

            // V2.13：切型号后必须为新型号 seed 窗口↔点位编辑副本（长度=新型号窗口总数）。
            // 缺省（首次切到该型号）按默认铺排补，已有该型号编辑表（长度正确）则保留继续编辑，
            // 长度不对（点位表增删）回退默认铺排防越界。
            // 【V2.14.x】载入已编辑映射时同样深拷贝（见构造处注释：直接引用会让"取消"也生效）。
            if (!_windowPointEdits.ContainsKey(_matrixModel))
            {
                var defMap = DisplayConfig.DefaultWindowPointMap(view, _matrixModel, _windowCount);
                var found = _windowPointMapsTarget.FirstOrDefault(x => x != null
                    && string.Equals(x.ModelName, _matrixModel, StringComparison.OrdinalIgnoreCase));
                if (found != null && found.Points != null && found.Points.Count == defMap.Count)
                    _windowPointEdits[_matrixModel] = ClonePoints(found.Points);
                else
                    _windowPointEdits[_matrixModel] = defMap;
            }

            // V3.0.0：切型号时启用列表也要跟着换——已编辑过的型号沿用编辑副本，
            // 首次切到的型号按"型号表 Enabled 非空 → 用它；否则全 true"取初值（无全局兜底）。
            // 必须在 ResizeMapsToWindowCount 之前换指向，否则会去调整上一个型号的列表。
            if (!_enabledEdits.TryGetValue(_matrixModel, out var enabledList) || enabledList == null)
            {
                enabledList = SeedEnabledFor(_matrixModel, _windowCount);
                _enabledEdits[_matrixModel] = enabledList;
            }
            _enabled = enabledList;

            // 历史字段/启用列表/编辑映射统一对齐到新窗口总数（新增的尾部格子=空窗口 null）。
            ResizeMapsToWindowCount();

            _selectedIdx = -1;
            BuildMatrix();
            RefreshCells();
        }

        /// <summary>
        /// 【V3.0.0】取某型号"窗口是否启用"的初始编辑副本（长度=该型号窗口总数）。
        /// <para><b>取值</b>：型号表 Enabled 非空 → 用它；否则全部启用（不凭空写数组）。</para>
        /// <para><b>对齐规则</b>：一律按 total 截断/补 true，保证界面取出 `_enabled[i]` 永不越界。</para>
        /// </summary>
        private List<bool> SeedEnabledFor(string model, int total)
        {
            List<bool> src = null;
            if (_windowPointMapsTarget != null && !string.IsNullOrWhiteSpace(model))
            {
                var table = _windowPointMapsTarget.FirstOrDefault(x => x != null
                    && string.Equals(x.ModelName, model, StringComparison.OrdinalIgnoreCase));
                if (table != null && table.Enabled != null && table.Enabled.Count > 0)
                    src = table.Enabled;
            }

            var list = new List<bool>(Math.Max(0, total));
            for (int i = 0; i < Math.Max(0, total); i++)
                list.Add(src == null || i >= src.Count ? true : src[i]);
            return list;
        }

        /// <summary>
        /// 把 _map / _enabled / 当前型号的窗口↔点位编辑副本对齐到 _windowCount（V2.18.32 抽公共）。
        /// <para>长度不足：_map 按"点位=窗口编号"补、_enabled 补 true、映射尾部补 null（空窗口）；
        /// 长度超出：一律截断。窗口总数变化只来自"切型号 / 增加窗口"，两者都走本方法，
        /// 禁止各自再写一套对齐逻辑。</para>
        /// <para>【V3.0.0】_enabled 是指向 _enabledEdits[当前型号] 的引用（切型号时已换指向），
        /// 本方法只调整该型号自己的列表，绝不跨型号串改。</para>
        /// </summary>
        private void ResizeMapsToWindowCount()
        {
            while (_map.Count < _windowCount) _map.Add(_map.Count + 1);
            if (_map.Count > _windowCount) _map.RemoveRange(_windowCount, _map.Count - _windowCount);

            while (_enabled.Count < _windowCount) _enabled.Add(true);
            if (_enabled.Count > _windowCount) _enabled.RemoveRange(_windowCount, _enabled.Count - _windowCount);

            var map = _windowEditMap();
            while (map.Count < _windowCount) map.Add(null);      // 新增窗口默认=空窗口（无点位）
            if (map.Count > _windowCount) map.RemoveRange(_windowCount, map.Count - _windowCount);
        }

        /// <summary>
        /// 取某产品型号的"额外窗口数"编辑值（V2.18.32）：优先取本次编辑副本；首次进入某型号时
        /// 把旧版"非自适行×列多出的空窗口"折算成等值额外窗口数。
        /// <para>【为什么必须折算】旧版非自适窗口总数=行×列（如 4×7=28 格、点位数 21），
        /// 若 extra 从 0 起算，用户点【增加窗口】要累计超过 7 个才看到变化（因为窗口总数取
        /// max(行×列, 点位数+extra)），会以为按钮坏了。折算后"当前可见窗口数 - 点位数"就是
        /// 额外窗口的起点，点一次 +N 立刻多 N 格。</para>
        /// <para>点【确定】时写回 ModelWindowPointMap.ExtraWindows（见 OnOk），保存后下次打开一致。</para>
        /// </summary>
        private int ResolveExtraFor(string model)
        {
            string key = model ?? "";
            if (_extraEdits.TryGetValue(key, out int cached)) return Math.Max(0, cached);

            int baseCount = Math.Max(1, DisplayConfig.WindowCountFor(_cameras, key));
            var layout = DisplayConfig.ResolveLayout(_cameras, key, _autoFit, _manualRows, _manualCols,
                DisplayConfig.ExtraWindowsFor(_windowPointMapsTarget, key));
            int extra = Math.Max(0, layout.windowCount - baseCount);
            _extraEdits[key] = extra;
            return extra;
        }

        /// <summary>
        /// 【增加窗口】按钮（V2.18.32）：给当前型号追加 count 个空窗口（点位/程序号为空），
        /// 重算布局并重建矩阵；点【确定】才写回配置（ExtraWindows + Points 尾部 null）。
        /// <para>上限 500 个窗口：现场矩阵远小于此，纯防御手滑连点把控件撑爆。</para>
        /// </summary>
        private void AddWindows(int count)
        {
            int n = Math.Max(1, Math.Min(100, count));
            // V2.18.36：点位数也要用编辑副本视图算——刚新建的点位虽然没保存，但它已经占窗口，
            // 用原配置算会让【增加窗口】的"已用数量"偏小、maxExtra 偏大。
            var view = BuildEditCameraView();
            int baseCount = Math.Max(1, DisplayConfig.WindowCountFor(view, _matrixModel));
            int currentExtra = ResolveExtraFor(_matrixModel);
            int maxExtra = Math.Max(0, 500 - baseCount);
            int targetExtra = Math.Min(maxExtra, currentExtra + n);
            if (targetExtra <= currentExtra)
            {
                ShowHint(I18n.T("已达窗口上限（500）", "Window limit reached (500)"));
                return;
            }

            _extraEdits[_matrixModel] = targetExtra;
            _extraTouched.Add(_matrixModel);      // 用户真的加了窗口 → 点【确定】要写回 ExtraWindows
            // 重算行列/窗口总数，并把 _map/_enabled/映射尾部补齐（新增格子=空窗口 null）。
            var layout = DisplayConfig.ResolveLayout(view, _matrixModel, _autoFit, _manualRows, _manualCols,
                targetExtra);
            _rows = layout.rows;
            _cols = layout.cols;
            _windowCount = layout.windowCount;
            ResizeMapsToWindowCount();

            _selectedIdx = -1;
            _swapFlash.Clear();
            _flashTicks = 0;
            _pulsePhase = 0;
            _flashTimer?.Stop();
            BuildMatrix();
            RefreshCells();
            LogHelper.Info($"型号「{_matrixModel}」增加 {n} 个空窗口（当前共 {_windowCount} 个，点确定后生效）");
            ShowHint(I18n.T(
                $"已增加 {n} 个空窗口",
                $"{n} empty window(s) added"));
        }

        /// <summary>
        /// 动态生成窗口矩阵：与主界面 TableLayoutPanel 一样按百分比等分。
        /// 每个格子是 <see cref="WindowSlotCell"/>（V2.18.25 双层视觉：固定序号槽位 + 可拖动点位方块），
        /// Tag 存序号。只生成 _windowCount 个格子（V2.14.18：非自适 _windowCount=行×列、全生成
        /// （含空窗口占位）；自适应 _windowCount=相机点位和，布局网格 rows×cols 中尾部多出的空格子
        /// 不生成、保持空白）。
        /// <para><b>拖拽换位（V2.18.21）</b>：左键按下有点位的格子 → 移动超过系统拖拽阈值进入拖动
        /// （ghost 跟随鼠标、源格保持原样）→ 移到另一格上方（目标格浅蓝呼吸）→ 松手调
        /// SwapCells 交换。空窗口不能拖出、但可以接（拖进去即占用）。
        /// 未超过阈值就松手 = 普通单击（选中/取消选中），供"禁用/启用"定位。</para>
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
                // 原生 DragDrop 的拖影是系统图标、做不出"点位方块幽灵"的视觉）。
                b.MouseDown += (s, e) => OnCellMouseDown(cur, b, e);
                b.MouseMove += (s, e) => OnCellMouseMove(cur, e);
                b.MouseUp += (s, e) => OnCellMouseUp(cur, b, e);
                // V2.18.25：**双击 = 编辑**（单击只选中）；V2.18.27 起只剩第 2 行（程序号·点位号）
                // → 改程序号；落在第 1 行（相机名）不再弹窗（换点位一律拖拽）。
                b.MouseDoubleClick += (s, e) => OnCellMouseDoubleClick(cur, b, e);
                // 意外丢失鼠标捕获（Alt+Tab、系统弹窗、切窗口）时立即收尾，
                // 否则 ghost 会永远挂在鼠标旁边。主动释放时 _dragging 已先置 false（见 EndDrag）。
                b.MouseCaptureChanged += (s, e) =>
                {
                    if (_dragging && !b.Capture) EndDrag(true);
                };
                _cells[r, c] = b;
                grid.Controls.Add(b, c, r);
            }

            // V2.18.34：按"行列 + 容器尺寸"决定铺满还是滚动——窗口数多时保住格子最小可读尺寸，
            // 绝不再把所有方块按百分比压扁（用户实拍"增加窗口后小方块压缩"的根治点）。
            ApplyMatrixScrollLayout();
        }

        /// <summary>
        /// 窗口矩阵"铺满 / 滚动"判定（V2.18.34）。
        /// <para><b>铺满</b>（放得下）：<see cref="tblMatrix"/> Dock=Fill，行列按百分比等分容器，
        /// 与旧版视觉完全一致（如 21 窗 3×7、22 窗 6×4）。</para>
        /// <para><b>滚动</b>（放不下）：Dock=None + 固定尺寸 = max(容器可用宽, 列×<see cref="MinCellWidth"/>)
        /// × max(容器可用高, 行×<see cref="MinCellHeight"/>)，由 pnlMatrix.AutoScroll 出滚动条。
        /// 这样每个格子至少有 112×74，方块能完整显示两行（相机名 + 程序号·点位号）。</para>
        /// <para><b>为什么用 pnlMatrix.Width/Height 而不是 ClientSize</b>：ClientSize 会随滚动条
        /// 出现/消失来回变（纵向滚动条占 17px），用它判断会在临界值附近反复切换；用控件外框尺寸
        /// （FixedSingle 边框减 2）算出的结果稳定、可重复。</para>
        /// </summary>
        private void ApplyMatrixScrollLayout()
        {
            if (tblMatrix == null || pnlMatrix == null || _cols <= 0 || _rows <= 0) return;

            // FixedSingle 边框占 2px；滚动条尺寸取系统值（96DPI 下 17px）
            int boxW = Math.Max(1, pnlMatrix.Width - 2);
            int boxH = Math.Max(1, pnlMatrix.Height - 2);
            int vBar = SystemInformation.VerticalScrollBarWidth;
            int hBar = SystemInformation.HorizontalScrollBarHeight;

            // 先看纵向：行数×最小格高放不下 → 一定出纵向滚动条，宽度要预留它
            bool needV = _rows * MinCellHeight > boxH;
            int contentW = boxW - (needV ? vBar : 0);
            bool needH = _cols * MinCellWidth > contentW;

            if (!needV && !needH)
            {
                // 放得下：老样子铺满（切回 Fill 时 Size 会被 Dock 自动接管，无需手设）
                tblMatrix.Dock = DockStyle.Fill;
                return;
            }

            tblMatrix.Dock = DockStyle.None;
            // 宽度：放得下就铺满可用宽（不出横向滚动条、右侧不留空）；放不下取列×最小宽
            int w = Math.Max(contentW, _cols * MinCellWidth);
            // 高度：需要横向滚动条时预留它的高度，否则铺满可用高；放不下取行×最小高
            int h = Math.Max(boxH - (needH ? hBar : 0), _rows * MinCellHeight);
            tblMatrix.Location = new Point(0, 0);
            tblMatrix.Size = new Size(w, h);
        }

        /// <summary>初始化"型号"下拉（V2.18.25，取代原相机程序映射区）：
        /// 候选 = 全局产品型号 ∪ 当前运营型号，默认选当前矩阵型号。</summary>
        private void InitModelSelector()
        {
            // 候选集合：先放主界面当前运营型号（保证它一定可选、能编辑到），再并入全局型号列表，
            // 重复值去重（主界面候选与本窗体候选不同源，必须先合并再排序，否则当前型号可能不在列表里）。
            _allModels = new List<string>();
            if (!string.IsNullOrWhiteSpace(_productModel)) _allModels.Add(_productModel);
            foreach (var m in _productModels)
                if (!string.IsNullOrWhiteSpace(m) && !_allModels.Contains(m)) _allModels.Add(m);

            // _syncing 抑制 SelectedIndexChanged：构造期事件还没挂（WireEvents 在后面），
            // 但显式加锁更稳——将来若把 InitModelSelector 挪到 WireEvents 之后也不会误触发矩阵重建。
            _syncing = true;
            try
            {
                cmbModel.Items.Clear();
                foreach (var m in _allModels) cmbModel.Items.Add(m);
                int idx = _allModels.IndexOf(_matrixModel);
                if (idx < 0 && _allModels.Count > 0) idx = 0;
                if (idx >= 0) cmbModel.SelectedIndex = idx;
            }
            finally { _syncing = false; }
        }

        /// <summary>
        /// 【V2.18.54】产品型号名校验（纯函数，供"新建型号"弹窗与回归用例共用）。
        /// <para>规则与"产品型号配置…"弹窗同口径，多一条 PLC 传输限制：</para>
        /// <list type="number">
        /// <item>不能为空（空白串视为空）；</item>
        /// <item>不能与已有型号重名（忽略大小写）——否则点位表/PLC 型号序号反查会出现
        ///       "两张同名表、谁生效看顺序"的歧义；</item>
        /// <item>长度 ≤ <paramref name="maxChars"/>（PLC 型号区寄存器数 × 2 个 ASCII 字符），
        ///       超长会被 <see cref="Services.PlcService.WriteProductModel"/> 静默截断，
        ///       界面与 PLC/MES 看到的型号就不一致了；</item>
        /// <item>只允许可见 ASCII（0x20~0x7E）——型号区按 ASCII 打包，中文等字符会被替成 '?'。</item>
        /// </list>
        /// </summary>
        /// <param name="value">待校验的型号名（本方法内部会 Trim）。</param>
        /// <param name="existing">已有型号候选（含本次已新建的），null 视为空集合。</param>
        /// <param name="maxChars">允许的最大字符数（已按 PLC 型号区换算好）。</param>
        /// <returns>null/空串 = 通过；非空串 = 不通过的原因（直接展示给用户）。</returns>
        public static string ValidateNewModelName(string value, IEnumerable<string> existing, int maxChars)
        {
            string name = (value ?? "").Trim();
            if (name.Length == 0)
                return I18n.T("型号名称不能为空。", "Model name cannot be empty.");

            if (existing != null)
            {
                foreach (var m in existing)
                {
                    if (string.Equals((m ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                        return I18n.T($"型号「{name}」已存在，请换一个名称。",
                                      $"Model \"{name}\" already exists. Please use another name.");
                }
            }

            int limit = Math.Max(1, maxChars);
            if (name.Length > limit)
                return I18n.T($"型号名称最多 {limit} 个字符（受 PLC 型号区长度限制），当前 {name.Length} 个。",
                              $"Model name allows at most {limit} characters (limited by the PLC model area); got {name.Length}.");

            foreach (char ch in name)
            {
                if (ch > 0x7E || ch < 0x20)
                    return I18n.T("型号名称只能用英文字母、数字和常见符号（PLC 型号区按 ASCII 传输）。",
                                  "Use ASCII letters, digits and common symbols only (the PLC model area is ASCII).");
            }
            return null;
        }

        /// <summary>
        /// 【V2.18.54】就地新建产品型号（用户需求："这个页面也能新建型号，和产品型号配置页
        /// 新增型号的功能一样"）。
        /// <para><b>为什么放在这里</b>：用户在配窗口点位时才发现"这个型号还没建"，旧流程要
        /// 退出弹窗 → 回设置页 → 开"产品型号配置…" → 新增一行 → 确定 → 再打开本窗，来回四趟。
        /// 现在型号下拉右边直接给一个入口，建完立刻选中它、接着用【点位表…】配点位。</para>
        /// <para><b>写入时机（红线）</b>：这里**只登记到 <see cref="_newModels"/> + 本窗下拉候选**，
        /// 绝不直接改配置——型号集合的唯一权威是 `plc.modelIndexes`，由调用方
        /// （SettingsForm）在本窗返回 OK 时统一写进映射表并同步候选列表。用户点【取消】
        /// 或直接关窗，新建的型号整体丢弃，不生效、不落盘。</para>
        /// <para><b>校验（与"产品型号配置…"弹窗同口径）</b>：
        /// ① 不能为空；② 不能与已有型号重名（忽略大小写，否则 PLC 型号反查/点位表查表
        /// 会出现"两张表撞名、谁生效看顺序"的歧义）；③ 长度受 PLC 型号区限制——
        /// `plc.productModelLen` 个寄存器 × 2 字符/寄存器（默认 5 → 10 字符），超长会被
        /// `PlcService.WriteProductModel` 静默截断，MES/PLC 侧看到的型号与界面不一致，
        /// 故在这里当场拦下；④ 型号名按 ASCII 传输，禁止非 ASCII 字符（会被替成 '?'）。</para>
        /// </summary>
        private void NewModel()
        {
            // 长度上限：按 PLC 型号区寄存器数换算（每寄存器 2 个 ASCII 字符）。
            // 与 PlcService.WriteProductModel 的 PackAsciiToRegisters 同一口径，
            // 但配置在手改后可能异常，这里钳 1~20 寄存器（同 WriteProductModel）。
            int regCount = Math.Max(1, Math.Min(20, _modelNameRegisters));
            int maxChars = regCount * 2;

            using (var dlg = new TextInputForm(
                I18n.T("新建产品型号", "New Product Model"),
                I18n.T("型号名称:", "Model name:"),
                "",
                I18n.T($"最多 {maxChars} 个字符（字母/数字/符号），不能与已有型号重名。",
                       $"Up to {maxChars} characters (letters/digits/symbols); must not duplicate an existing model."),
                value =>
                {
                    // 校验逻辑抽成静态纯函数，供回归用例直测（见 ValidateNewModelName）。
                    return ValidateNewModelName(value, _allModels, maxChars);
                }))
            {
                if (KxFrostDialog.ShowDialog(dlg, this) != DialogResult.OK) return;
                string name = dlg.Value;
                if (string.IsNullOrWhiteSpace(name)) return;

                // ① 登记到本窗"新建型号"清单（OnOk 时由调用方写进型号集合）。
                if (!_newModels.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                    _newModels.Add(name);

                // ② 并入下拉候选（用户建完立刻就能选中它去配点位）。
                if (!_allModels.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                    _allModels.Add(name);

                // ③ 重建下拉并选中新型号：SelectedIndex 会触发 cmbModel.SelectedIndexChanged，
                //    进而 ApplyMatrixForModel（新型号没有点位表 → 窗口数塌成 1 个空窗口），
                //    这正是我们要的"新型号从零开始配"的起点。
                _syncing = true;
                try
                {
                    cmbModel.Items.Clear();
                    foreach (var m in _allModels) cmbModel.Items.Add(m);
                    int idx = _allModels.FindIndex(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) cmbModel.SelectedIndex = idx;
                }
                finally { _syncing = false; }

                // _syncing 抑制了 SelectedIndexChanged，这里显式重建矩阵（等价于用户手动切到该型号）。
                if (!string.Equals(name, _matrixModel, StringComparison.OrdinalIgnoreCase))
                    ApplyMatrixForModel(name);
                _onModelChanged?.Invoke(name);

                LogHelper.Info($"新建产品型号「{name}」（点本窗【确定】后写入配置；当前点位表为空，"
                             + "请用【点位表…】为它建点位）");
                ShowHint(I18n.T($"已新建型号「{name}」，请用【点位表…】为它建点位",
                    $"Model \"{name}\" created. Use [Points…] to add its points."));
            }
        }

        /// <summary>
        /// 查"相机 + 当前型号 + 点位"的程序号；-1 = 未配置（运行时不切程序）。
        /// <para>查表顺序与 ProductionCoordinator.ResolveProgramForStation 一致：型号表命中即定论
        /// （点位不在表里也不回退默认表），型号没配表才回退 StationPrograms。</para>
        /// <para><b>必须先读编辑副本 _programEdits 再读原配置</b>——否则刚改完的值显示不出来。</para>
        /// </summary>
        private int ResolveProgramNo(int cameraId, int stationNo)
        {
            var cam = FindCameraById(cameraId);
            if (cam == null || stationNo < 1) return -1;
            int camIdx = _cameras.IndexOf(cam);

            // ① 优先查编辑副本（本窗所有改动都在这里，见方法注释）
            if (camIdx >= 0 && camIdx < _programEdits.Count && !string.IsNullOrWhiteSpace(_matrixModel))
            {
                var dict = _programEdits[camIdx];
                if (dict.TryGetValue(_matrixModel, out var editTable) && editTable != null)
                    return FindProgramNo(editTable, stationNo);
            }

            // ② 副本里没有该型号表（理论上不会发生）→ 回退原配置，顺序同运行时
            if (!string.IsNullOrWhiteSpace(_matrixModel) && cam.ModelStationPrograms != null)
            {
                foreach (var m in cam.ModelStationPrograms)
                {
                    if (m != null && m.Programs != null
                        && string.Equals(m.ModelName, _matrixModel, StringComparison.OrdinalIgnoreCase))
                        return FindProgramNo(m.Programs, stationNo);
                }
            }
            return FindProgramNo(cam.StationPrograms, stationNo);
        }

        /// <summary>在"点位→程序号"表里查点位：命中且 0~127 返回，否则 -1（不切换）。</summary>
        private static int FindProgramNo(List<StationProgramItem> table, int stationNo)
        {
            if (table == null) return -1;
            foreach (var item in table)
            {
                if (item != null && item.StationNo == stationNo
                    && item.ProgramNo >= 0 && item.ProgramNo <= 127)
                    return item.ProgramNo;
            }
            return -1;
        }

        /// <summary>
        /// 【V2.18.36】取（或建）某相机在当前型号下的点位编辑副本表。
        /// <para><b>为什么从 ProgramsFor 克隆、而不是 new 空表</b>：相机可能没有该型号的
        /// ModelStationPrograms、靠 StationPrograms 默认表兜底（ProgramsFor 的回退逻辑）。
        /// 若直接建空表，点【确定】写回型号表后运行时会优先读型号表 → 原来靠默认表兜底的
        /// 点位全部失效。先把 ProgramsFor 的结果深拷贝进编辑副本，增删都在这份完整表上做，
        /// 写回后运行时行为等价。</para>
        /// <para><b>只读约束</b>：默认表 StationPrograms 永远不碰，写回型号表由 OnOk 统一负责。</para>
        /// </summary>
        private List<StationProgramItem> EnsureProgramTable(int camIdx)
        {
            if (camIdx < 0 || camIdx >= _cameras.Count || camIdx >= _programEdits.Count) return null;
            var dict = _programEdits[camIdx];
            if (!dict.TryGetValue(_matrixModel, out var list) || list == null)
            {
                list = CloneTable(_cameras[camIdx]?.ProgramsFor(_matrixModel));
                dict[_matrixModel] = list;
            }
            return list;
        }

        /// <summary>
        /// 把"某相机 + 当前型号 + 某点位"的程序号写进编辑副本（**V2.18.36 起恒保留点位行**）。
        /// <para>programNo = -1 → 该点位【不切换程序】（运行时保持相机当前程序），但**点位行保留**：
        /// 点位行存在 = "这台相机负责这个点位"，与"拍之前切不切程序"是两件事；0~127 = 切到对应程序。</para>
        /// <para><b>为什么改（V2.18.36）</b>：V2.18.25 删掉相机程序映射表格后，"不切换"曾是删除点位行的
        /// 唯一入口；而新建型号的点位表必须靠本方法建行——用户给新点位选"不切换"时旧实现会把刚建的
        /// 点位删掉（点位凭空消失、窗口映射悬空、点位数缩水）。点位行的增删属于点位表维护，
        /// 不应与程序号选择耦合。</para>
        /// <para>只写型号表：界面按 _matrixModel 查，改动必须落在同一张表才读得回；
        /// 默认表 StationPrograms 仅作运行时回退，界面不编辑。</para>
        /// </summary>
        private void SetProgramNo(int cameraId, int stationNo, int programNo)
        {
            int camIdx = IndexOfCameraById(cameraId);
            if (camIdx < 0 || stationNo < 1) return;
            var list = EnsureProgramTable(camIdx);
            if (list == null) return;

            // 先移除该点位的既有行（配没配过都移除），再按新值加回去——
            // 这样"改成别的程序号"和"改成不切换"走同一条路径，不会留下重复行。
            list.RemoveAll(x => x == null || x.StationNo == stationNo);
            list.Add(new StationProgramItem { StationNo = stationNo, ProgramNo = programNo });
            list.Sort((a, b) => a.StationNo.CompareTo(b.StationNo));
        }

        /// <summary>
        /// 弹【窗口 N】编辑框（双击格子任意位置触发，V2.18.32；V2.18.36 改三列 + 支持新建点位）：
        /// 左选**相机**、中填**点位号**（1~9999，已有/新建都走同一处）、右选**程序号**（【不切换】+0~127）。
        /// <para><b>V2.18.36 为什么改</b>：新增产品型号（如 daf）时相机里没有任何该型号的点位表，
        /// 旧弹窗的点位下拉只能从"已有点位"里选 → 候选为空直接弹死胡同提示；而 V2.18.25 已删掉
        /// "相机程序映射"表格，用户没有任何入口给新型号建第一个点位。改成"相机 + 可输入点位号"后，
        /// 输入一个表里没有的号就是**新建点位**：确定时写进编辑副本、点位数 +1、矩阵自动补齐窗口。</para>
        /// <para>【点位冲突策略（已有点位）】选中的点位已被别的窗口占用时，确定后两个窗口**互换点位**
        /// （与拖拽换位同一语义，禁用状态随点位迁移），保证"相机+点位"到窗口的反查键仍唯一。</para>
        /// <para>【新建点位落位】当前窗口是空窗口 → 新点位放这里；当前窗口已有点位 → 新点位按顺序
        /// 填进第一个空窗口（不替换当前窗口的点位，避免原点位悬空）。窗口数随点位数自动增加。</para>
        /// <para>【程序号归属】程序号是"相机+点位"的属性（存各相机 ModelStationPrograms），
        /// 不是窗口的属性——换窗口不改程序号，换点位才换成新点位已配的程序号。</para>
        /// </summary>
        private void EditWindowPoint(int idx)
        {
            var map = _windowEditMap();
            if (idx < 0 || idx >= map.Count) return;
            var item = map[idx];

            // 相机候选 = 全部相机（V2.18.36：新建点位必须先选相机；已有点位也要能切到别台相机）。
            var camIds = new List<int>();
            for (int i = 0; i < _cameras.Count; i++)
            {
                var cam = _cameras[i];
                if (cam == null) continue;
                camIds.Add(cam.CameraId > 0 ? cam.CameraId : i + 1);
            }
            if (camIds.Count == 0)
            {
                ShowHint(I18n.T("当前没有可用的相机（请先在设置页添加相机）",
                    "No camera available (add one in Settings first)"));
                return;
            }

            // 初始值：本窗口已有点位 → 用它；空窗口 → 第一台相机 + 该相机的下一个可用点位号。
            int initCam = 0;
            int initStationNo;
            if (item != null)
            {
                int ci = camIds.IndexOf(item.CameraId);
                if (ci >= 0) initCam = ci;
                initStationNo = item.StationNo;
            }
            else
            {
                initStationNo = NextStationNo(IndexOfCameraById(camIds[0]));
            }
            if (initStationNo < 1) initStationNo = 1;
            if (initStationNo > 9999) initStationNo = 9999;

            // ── 白色裸表盘弹窗（V2.18.37 光环转盘 → V2.18.38 白色裸表盘）─────────
            // 弹窗只负责"选值"；新建点位/点位交换/禁用状态迁移/程序号写编辑副本等
            // 业务判定全部留在本方法后半段，沿用 V2.18.36 的既有实现。
            var editView = BuildEditCameraView();
            var wheelCameras = new List<PointWheelCamera>();
            for (int i = 0; i < _cameras.Count; i++)
            {
                var cam = _cameras[i];
                if (cam == null) continue;
                int camId = cam.CameraId > 0 ? cam.CameraId : i + 1;
                var wc = new PointWheelCamera
                {
                    Index = i,
                    CameraId = camId,
                    Name = string.IsNullOrWhiteSpace(cam.Name)
                        ? I18n.T($"相机{camId}", $"Cam{camId}")
                        : cam.Name.Trim()
                };
                // 外环候选 = 编辑副本里该型号的点位表（未保存的新建点位也要可见）
                var viewCam = i < editView.Count ? editView[i] : null;
                if (viewCam != null)
                {
                    foreach (var sp in viewCam.ProgramsFor(_matrixModel))
                    {
                        if (sp == null || sp.StationNo < 1) continue;
                        if (!wc.Stations.Contains(sp.StationNo)) wc.Stations.Add(sp.StationNo);
                    }
                }
                wc.Stations.Sort();
                wheelCameras.Add(wc);
            }

            int chosenCamId;
            int chosenStation;
            int chosenProgram;
            using (var f = new PointWheelForm(
                idx + 1,
                _matrixModel,
                wheelCameras,
                camIds[initCam],
                initStationNo,
                ResolveProgramNo,
                (cameraId, stationNo) =>
                {
                    // 动态提示：判定顺序与旧弹窗 syncFromInputs 完全一致
                    if (!HasStationRow(IndexOfCameraById(cameraId), stationNo))
                        return new PointWheelStationInfo(PointWheelStationKind.New, -1, "");
                    int occupied = FindWindowIndexByPoint(cameraId, stationNo, idx);
                    if (occupied >= 0)
                        return new PointWheelStationInfo(PointWheelStationKind.InOtherWindow, occupied, "");
                    if (item == null)
                        return new PointWheelStationInfo(PointWheelStationKind.Unassigned, -1, "");
                    return new PointWheelStationInfo(PointWheelStationKind.Current, -1, FormatPointCandidate(item));
                }, this))
            {
                // 【不要改成 KxFrostDialog.ShowDialog】PointWheelForm 自身继承库
                // KxFrostForm（自身就是毛玻璃遮罩），再套一层会截两次屏、叠两层遮罩。
                // V2.18.69 起把本窗（this）作为宿主传入：遮罩只盖住宿主区域、
                // 取消 TopMost，开弹窗时仍能正常切到其它应用/微信截图。
                if (f.ShowDialog(this) != DialogResult.OK) return;   // 用户取消
                chosenCamId = f.SelectedCameraId;
                chosenStation = f.SelectedStationNo;
                chosenProgram = f.SelectedProgramNo;
            }
            if (chosenCamId <= 0) return;

            var target = new WindowPointItem { CameraId = chosenCamId, StationNo = chosenStation };
            int camIdx = IndexOfCameraById(chosenCamId);
            bool isNewStation = !HasStationRow(camIdx, chosenStation);
            int oldProgram = ResolveProgramNo(chosenCamId, chosenStation);

            // 程序号是"相机+点位"的属性：任何情况下都写进编辑副本（V2.18.36 起 -1=不切换也保留点位行）。
            SetProgramNo(chosenCamId, chosenStation, chosenProgram);

            if (isNewStation)
            {
                // 新建点位：交给统一落位（优先当前空窗口，其余填空窗口），窗口数按点位数自动补齐。
                ApplyPointTableChange(new List<WindowPointItem> { target }, idx);
                LogHelper.Info($"型号「{_matrixModel}」新建点位 {FormatPointCandidate(target)}，程序号{(chosenProgram < 0 ? "不切换" : " P" + chosenProgram.ToString("D3"))}（点确定后生效）");
                ShowHint(I18n.T($"已新建点位 {FormatPointCandidate(target)}（点确定后生效）",
                    $"Point {FormatPointCandidate(target)} created (applies on OK)"));
                return;
            }

            // 已有点位：沿用 V2.18.32 的分配/交换语义。
            bool pointChanged = item == null
                || item.CameraId != target.CameraId || item.StationNo != target.StationNo;

            if (pointChanged)
            {
                // 点位已被别的窗口占用 → 两窗口互换点位（禁用状态随点位迁移，与拖拽换位一致）。
                int occupied = FindWindowIndexByPoint(target.CameraId, target.StationNo, idx);
                map[idx] = new WindowPointItem { CameraId = target.CameraId, StationNo = target.StationNo };
                if (occupied >= 0)
                {
                    map[occupied] = item;             // 本窗口原点位搬过去；null=对方变空窗口
                    if (idx < _enabled.Count && occupied < _enabled.Count)
                    {
                        bool tmp = _enabled[idx];
                        _enabled[idx] = _enabled[occupied];
                        _enabled[occupied] = tmp;
                    }
                    LogHelper.Info($"窗口 {idx + 1} 点位改为 {FormatPointCandidate(target)}（与窗口 {occupied + 1} 交换，禁用状态随点位迁移，点确定后生效）");
                    FlashSwap(idx, occupied);
                }
                else
                {
                    LogHelper.Info($"窗口 {idx + 1} 点位设为 {FormatPointCandidate(target)}（点确定后生效）");
                }
            }

            if (pointChanged || chosenProgram != oldProgram)
            {
                LogHelper.Info(chosenProgram < 0
                    ? $"点位 {FormatPointCandidate(target)}（型号 {_matrixModel}）程序号改为【不切换】（点确定后生效）"
                    : $"点位 {FormatPointCandidate(target)}（型号 {_matrixModel}）程序号改为 P{chosenProgram:D3}（点确定后生效）");
            }
            _selectedIdx = -1;
            RefreshCells();
        }

        /// <summary>
        /// 【点位表…】按钮（V2.18.36 引入；**V2.18.53 改为大表格弹窗**）：维护当前型号的点位表。
        /// <para><b>V2.18.53 为什么重做</b>：旧实现是"每台相机一行：已有点位 / 起点 / 终点 /
        /// 默认程序号"的小窗，用户反馈"乍一眼看完不知道作用是什么"——它只能按区间批量补点位，
        /// 看不到该型号到底有哪些点位、每个点位对应哪个程序号、挂在哪扇窗。
        /// 现在改为 <see cref="PointTableForm"/> 全量表格：一行=一个点位（相机/点位号/程序号/
        /// 所在窗口），可增行、可删行、每格可直接改，改完点【保存】才生效。</para>
        /// <para><b>两层编辑副本（红线）</b>：<see cref="PointTableForm"/> 内部再深拷贝一份，
        /// 用户点它自己的【保存】才把结果交回这里 → 本方法写进 _programEdits（本窗编辑副本）→
        /// 用户点本窗【确定】才由 OnOk 写进相机配置。任一环节取消都不改任何配置，
        /// "没点保存直接退出不生效"由这三层保证。</para>
        /// <para><b>点位增删后的统一收口</b>：无论新增还是删除，一律走
        /// <see cref="ApplyPointTableChange"/> 重算窗口数/清悬空映射/重建矩阵，
        /// 禁止在这里另写一套重排逻辑。</para>
        /// </summary>
        private void OpenPointTableEditor()
        {
            // 收集可用相机（跳过 null；相机 ID 口径与界面/编辑副本一致：>0 用真编号，否则行序）。
            var camIds = new List<int>();
            for (int i = 0; i < _cameras.Count; i++)
            {
                var cam = _cameras[i];
                if (cam == null) continue;
                camIds.Add(cam.CameraId > 0 ? cam.CameraId : i + 1);
            }
            if (camIds.Count == 0)
            {
                ShowHint(I18n.T("当前没有可用的相机（请先在设置页添加相机）",
                    "No camera available (add one in Settings first)"));
                return;
            }

            // ① 汇总各相机在当前型号下的点位表初值（从编辑副本取，未保存的新点位也要看得见）。
            var initial = new Dictionary<int, List<StationProgramItem>>();
            for (int i = 0; i < _cameras.Count; i++)
            {
                var cam = _cameras[i];
                if (cam == null) continue;
                int camId = cam.CameraId > 0 ? cam.CameraId : i + 1;
                if (initial.ContainsKey(camId)) continue;
                initial[camId] = CloneTable(EnsureProgramTable(i));
            }

            // ② 记录改动前的点位集合，用于事后算"新增了哪些"（新增点位要自动落进空窗口）。
            var before = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in initial)
                foreach (var it in kv.Value)
                    if (it != null && it.StationNo > 0) before.Add(kv.Key + ":" + it.StationNo);

            // ③ 打开大表格弹窗（全量点位，可增删改）。
            Dictionary<int, List<StationProgramItem>> result;
            using (var f = new PointTableForm(_matrixModel, _cameras, initial, _windowEditMap()))
            {
                // 普通弹窗一律走全屏毛玻璃遮罩（V2.18.41 口径）；取消/关窗都返回非 OK。
                if (KxFrostDialog.ShowDialog(f, this) != DialogResult.OK || !f.Saved) return;
                result = f.ResultTables;
            }
            if (result == null) return;

            // ④ 把结果整体写回各相机的编辑副本（先清空再加，保证"表格里删掉的行"真的消失）。
            var added = new List<WindowPointItem>();
            int removed = 0;
            var after = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _cameras.Count; i++)
            {
                var cam = _cameras[i];
                if (cam == null) continue;
                int camId = cam.CameraId > 0 ? cam.CameraId : i + 1;
                if (!result.TryGetValue(camId, out var rows) || rows == null) continue;

                var table = EnsureProgramTable(i);
                if (table == null) continue;

                // 该相机原有集合（用于统计删除数）
                var oldKeys = new HashSet<string>(table
                    .Where(x => x != null && x.StationNo > 0)
                    .Select(x => camId + ":" + x.StationNo), StringComparer.Ordinal);

                table.Clear();
                foreach (var it in rows)
                {
                    if (it == null || it.StationNo < 1) continue;
                    table.Add(new StationProgramItem { StationNo = it.StationNo, ProgramNo = it.ProgramNo });
                    string key = camId + ":" + it.StationNo;
                    after.Add(key);
                    if (!before.Contains(key))
                        added.Add(new WindowPointItem { CameraId = camId, StationNo = it.StationNo });
                }
                table.Sort((a, b) => a.StationNo.CompareTo(b.StationNo));

                removed += oldKeys.Count(k => !after.Contains(k));
            }

            // ⑤ 统一收口：窗口数随点位数重算、清悬空/重复映射、新增点位自动落空窗口、重建矩阵。
            //    即使"只有程序号变化"也要走一次——它同时负责刷新格子上的 Pxxx 徽标。
            ApplyPointTableChange(added, -1);

            int totalAfter = after.Count;
            LogHelper.Info($"型号「{_matrixModel}」点位表已更新：共 {totalAfter} 个点位" +
                           (added.Count > 0 ? $"，新增 {added.Count} 个" : "") +
                           (removed > 0 ? $"，删除 {removed} 个" : "") +
                           "（点本窗【确定】后生效）");
            ShowHint(I18n.T($"点位表已更新：共 {totalAfter} 个点位（点【确定】后生效）",
                $"Point table updated: {totalAfter} point(s) (applies on OK)"));
        }

        /// <summary>
        /// 【V2.18.32；V2.18.36 改读编辑副本】当前型号下所有可分配的点位候选：各相机
        /// ProgramsFor(型号) 的条目，按"相机列表顺序（前上后下）+ 点位表顺序"排列并去重。
        /// <para>候选来源与窗口默认铺排（DefaultWindowPointMap）、运行时反查键完全同源，
        /// 禁止另按"窗口数"或"点位号 1..N"自行生成（上下相机点位号会重复）。</para>
        /// <para>**【V2.18.36 关键】必须传编辑副本视图**：新建点位尚未写回原配置，
        /// 读 _cameras 会让"刚建的点位"在候选里消失（新建后立刻又选不到）。</para>
        /// </summary>
        private List<WindowPointItem> BuildPointCandidates()
        {
            return BuildPointCandidates(BuildEditCameraView());
        }

        /// <summary>点位候选的重载：按给定相机列表取（传编辑副本视图时能看见未保存的新点位）。</summary>
        private List<WindowPointItem> BuildPointCandidates(IEnumerable<CameraConfig> cameras)
        {
            var list = new List<WindowPointItem>();
            int ci = 0;
            foreach (var cam in cameras ?? new List<CameraConfig>())
            {
                if (cam == null) { ci++; continue; }      // 空安全：null 元素也累加行序（与默认铺排一致）
                int camId = cam.CameraId > 0 ? cam.CameraId : ci + 1;
                var table = cam.ProgramsFor(_matrixModel);
                if (table != null)
                {
                    foreach (var p in table)
                    {
                        if (p == null || p.StationNo < 1) continue;
                        if (list.Exists(x => x.CameraId == camId && x.StationNo == p.StationNo)) continue;
                        list.Add(new WindowPointItem { CameraId = camId, StationNo = p.StationNo });
                    }
                }
                ci++;
            }
            return list;
        }

        /// <summary>点位候选的显示文案："上相机·点位1"（英文 "Upper·Point 1"）。</summary>
        private string FormatPointCandidate(WindowPointItem p)
        {
            if (p == null) return "";
            var cam = FindCameraById(p.CameraId);
            string camName = cam == null || string.IsNullOrWhiteSpace(cam.Name)
                ? I18n.T($"相机{p.CameraId}", $"Cam{p.CameraId}")
                : cam.Name.Trim();
            return I18n.T($"{camName}·点位{p.StationNo}", $"{camName}·Point {p.StationNo}");
        }

        /// <summary>
        /// 在"窗口↔点位"编辑副本里找某点位当前所在的窗口下标（0 起），跳过 excludeIdx；
        /// 找不到返回 -1。用于双击编辑弹窗的"点位冲突→交换"判定。
        /// </summary>
        private int FindWindowIndexByPoint(int cameraId, int stationNo, int excludeIdx)
        {
            var map = _windowEditMap();
            for (int i = 0; i < map.Count; i++)
            {
                if (i == excludeIdx) continue;
                var it = map[i];
                if (it != null && it.CameraId == cameraId && it.StationNo == stationNo) return i;
            }
            return -1;
        }



        /// <summary>
        /// 挂按钮/格子/型号下拉的事件（V2.18.25 简化：原相机程序映射区的相机下拉、
        /// 新增映射/删除选中行两按钮已随表格删除，这里只留型号下拉 + 底部按钮）。
        /// V2.18.28：底部【禁用/启用】按钮删除（禁用入口移到每格右上角圆钮 + 右键），
        /// 故这里不再挂 btnDisable。
        /// （取消按钮的 DialogResult 已在设计器里设好，无需挂线。）
        /// </summary>
        private void WireEvents()
        {
            // V2.13 恢复窗口↔点位手动编辑（自适应/非自适应均可用）：恢复默认；
            // V2.18.21 换位改为拖拽（见 OnCellMouseDown/Move/Up），删除"交换位置"按钮；
            // V2.18.25 删除【编辑点位】——候选点位必然已被某窗口占用，选中即互换 = 拖到那格松手，
            //           属于同一个操作的两套入口，只保留拖拽。
            btnReset.Click += (s, e) => ResetAll();
            // V2.18.32：增加窗口（用户需求）——点一次给当前型号追加 N 个空窗口，
            // N 取右侧数量框（1~100，默认 1）；点【确定】才写回配置（ExtraWindows + Points 尾部 null）。
            btnAddWindow.Click += (s, e) => AddWindows((int)nudAddCount.Value);
            // V2.18.36：点位表…（型号行中部）——按相机批量建点位，解决"新增型号没有点位表"。
            btnEditPointTable.Click += (s, e) => OpenPointTableEditor();
            // V2.18.56：新建型号圆钮（型号下拉右侧的蓝色 + 号，取代 V2.18.54 的文字按钮）
            // ——就地创建产品型号，建完自动选中它，接着用【点位表…】配点位。
            // 只登记不落盘，点本窗【确定】才由 SettingsForm 写进型号集合。
            btnNewModel.Click += (s, e) => NewModel();
            // 圆钮没有文字，作用靠 ToolTip 说明（悬停即见；不占布局宽度）。
            // ToolTip 实例挂窗体 components 上随窗体 Dispose，不单独泄漏。
            _tip.SetToolTip(btnNewModel, I18n.T(
                "新建产品型号（建完自动选中，可接着用【点位表…】配点位）",
                "Create a product model (auto-selected; then use [Points…] to add its points)"));
            btnOk.Click += (s, e) => OnOk();
            // V2.18.29：常驻说明标签 lblHint 与其 ToolTip 整体删除（用户："显示的东西太多了，看着烦"），
            // 提示改为事件式浮层（见 ShowHint）。这里无需再挂任何"文案变化重算高度"的线。

            // 型号下拉（V2.18.25）：切型号 = 换一整张窗口矩阵（行列/点位归属/程序号全按新型号点位表），
            // 并通知上层同步设置页型号（延迟生效，不实时切主界面运营型号，见 _onModelChanged 注释）。
            cmbModel.SelectedIndexChanged += (s, e) =>
            {
                if (_syncing) return;
                string model = cmbModel.SelectedItem?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(model)) return;
                // 型号决定窗口矩阵：必须重建，否则矩阵还停留在旧型号布局（V2.12.1 用户实测 bug）。
                if (model != _matrixModel) ApplyMatrixForModel(model);
                // 通知上层（SettingsForm）同步"设置页型号"，点保存后主界面才真正切过去运营。
                _onModelChanged?.Invoke(model);
            };

            // V2.18.34：容器尺寸变化（DPI 缩放 / 滚动条出现）时重算"铺满还是滚动"，
            // 保证格子永远不小于最小可读尺寸。重算幂等（用外框尺寸判断、不读 ClientSize），
            // 不会与滚动条出现/消失形成反复切换。
            pnlMatrix.ClientSizeChanged += (s, e) => ApplyMatrixScrollLayout();
        }


        /// <summary>
        /// 格子单击：选中/取消选中（V2.18.28 起底部【禁用/启用】按钮已删，选中只剩"高亮提示"语义）。
        /// <para><b>V2.18.21 起不再有"交换模式"</b>：换位改为直接按住点位方块拖拽
        /// （见 OnCellMouseDown/Move/Up 与 SwapCells）。单击只负责选中，右键/右上角圆钮切换禁用。</para>
        /// </summary>
        private void OnCellClick(int idx)
        {
            _selectedIdx = (_selectedIdx == idx) ? -1 : idx;
            RefreshCells();
        }

        // ────────────────────────────────────────────────────────────────────
        // V2.18.29 提示系统重做
        //   旧实现：顶部常驻 lblHint 两行说明 + lblHint 悬停 ToolTip 九条规则 + 每格同一句 ToolTip
        //   + 拖拽/交换时改写 lblHint 文案 —— 用户反馈"显示的东西太多了，看着烦"。
        //   新实现：零常驻文字，只在动作发生时由 ShowHint 在底部按钮行中间浮出短提示，
        //   2 秒左右自动消失（见 HintToast）；拖动过程完全不写文字。
        // ────────────────────────────────────────────────────────────────────

        /// <summary>翻转某个窗口的启用状态（右键点击格子 / 右上角小圆钮共用，V2.18.28），并刷新显示。
        /// 【空窗口（V2.14.18）】不支持禁用/启用：空窗口没有点位，"点位坏了停用"对它无意义
        /// （右上角不画圆钮，这里同时拦右键入口，提示用户把点位拖进这个窗口）。</summary>
        private void ToggleWindowDisabled(int idx)
        {
            if (idx < 0 || idx >= _enabled.Count) return;
            if (IsEmptyWindow(idx + 1))
            {
                MessageBox.Show(I18n.T("该窗口是【空窗口】（未配置点位），不支持禁用/启用。\r\n" +
                    "如需配置该窗口，请按住某个点位方块，把它拖进这个窗口即可。",
                    "This window is empty (no point configured); it cannot be disabled/enabled.\r\n" +
                    "To configure it, drag a point block into this window."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _enabled[idx] = !_enabled[idx];
            // V3.0.0：记录"该型号真的动过启用状态"，OnOk 只写回这些型号（浏览不写配置）。
            _enabledTouched.Add(_matrixModel);
            LogHelper.Info($"型号「{_matrixModel}」窗口 {idx + 1} 已{( _enabled[idx] ? "启用" : "禁用")}（点确定后生效）");
            // V2.18.29：状态切换给一句浮层确认（圆钮图标本身也变了，文字只做补充，3.2s 消失）。
            ShowHint(_enabled[idx]
                ? I18n.T($"窗口 {idx + 1} 已启用", $"Window {idx + 1} enabled")
                : I18n.T($"窗口 {idx + 1} 已禁用", $"Window {idx + 1} disabled"));
            RefreshCells();
        }

        /// <summary>当前铺排型号的窗口↔点位编辑副本（V2.13；构造/切型号时已保证存在）。</summary>
        private List<WindowPointItem> _windowEditMap()
        {
            if (!_windowPointEdits.TryGetValue(_matrixModel, out var map) || map == null)
            {
                // V2.18.36：用编辑副本视图生成默认铺排——新建点位只在 _programEdits 里，
                // 直接读 _cameras 会把刚建的点位漏掉（默认铺排里没有它、窗口数也对不上）。
                map = DisplayConfig.DefaultWindowPointMap(BuildEditCameraView(), _matrixModel, _windowCount);
                _windowPointEdits[_matrixModel] = map;
            }
            return map;
        }

        /// <summary>
        /// 【V2.18.36】构造"编辑副本视图"的相机列表：ModelStationPrograms 换成 _programEdits 里的
        /// 未保存编辑表，其余字段（CameraId/Name/StationPrograms）原样引用。
        /// <para><b>为什么需要它</b>：用户在【窗口 N】弹窗或【点位表…】里新建点位时，新点位只落在
        /// 编辑副本 _programEdits 里，原相机配置要等点【确定】才写回；而布局计算（ResolveLayout /
        /// DefaultWindowPointMap / BuildPointCandidates）都走 <see cref="CameraConfig.ProgramsFor"/>，
        /// 读的是原配置。若直接传 _cameras，新建点位永远不可见——点位数不涨、窗口数不增、
        /// 点位候选仍为空（现场"新增型号后没有可用点位"的死结正是这个原因）。</para>
        /// <para><b>只读约束</b>：返回的是精简副本，禁止写回配置或保存引用（每次需要时重新构造）。</para>
        /// </summary>
        private List<CameraConfig> BuildEditCameraView()
        {
            var view = new List<CameraConfig>(_cameras.Count);
            for (int i = 0; i < _cameras.Count; i++)
            {
                var src = _cameras[i];
                if (src == null) { view.Add(null); continue; }      // 空安全：手改配置混入 null 时保持行序
                var copy = new CameraConfig
                {
                    CameraId = src.CameraId,
                    Name = src.Name,
                    StationPrograms = src.StationPrograms ?? new List<StationProgramItem>(),
                    ModelStationPrograms = new List<ModelStationPrograms>()
                };
                if (i < _programEdits.Count)
                {
                    // 编辑副本里每个型号一张表（构造时已从原配置克隆），直接搬过来；
                    // 新建型号此时也会出现在字典里，ProgramsFor(型号) 就能查到了。
                    foreach (var kv in _programEdits[i])
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                        copy.ModelStationPrograms.Add(new ModelStationPrograms
                        {
                            ModelName = kv.Key,
                            Programs = kv.Value ?? new List<StationProgramItem>()
                        });
                    }
                }
                else if (src.ModelStationPrograms != null)
                {
                    // 防御：_programEdits 尚未建立（目前构造函数里先算布局、后建副本）时退回原配置。
                    copy.ModelStationPrograms.AddRange(src.ModelStationPrograms);
                }
                view.Add(copy);
            }
            return view;
        }

        /// <summary>
        /// 某相机在当前型号的编辑副本里是否已有点位行（V2.18.36，新建点位的判定入口）。
        /// <para>只看 StationNo 不看 ProgramNo：ProgramNo=-1（不切换）也是有效点位——
        /// "这台相机拍这个点位"与"拍之前切不切程序"是两件事。</para>
        /// </summary>
        private bool HasStationRow(int camIdx, int stationNo)
        {
            if (camIdx < 0 || camIdx >= _cameras.Count || stationNo < 1) return false;
            if (camIdx < _programEdits.Count
                && _programEdits[camIdx].TryGetValue(_matrixModel, out var list) && list != null)
                return list.Exists(x => x != null && x.StationNo == stationNo);
            // 编辑副本没有该型号表（理论上构造时已克隆）→ 回退原配置，与 ResolveProgramNo 同口径。
            var cam = _cameras[camIdx];
            return cam != null && TableHasStation(cam.ProgramsFor(_matrixModel), stationNo);
        }

        /// <summary>点位表里是否存在该点位号（不看程序号，静态纯函数，供 HasStationRow 回退分支用）。</summary>
        private static bool TableHasStation(List<StationProgramItem> table, int stationNo)
        {
            if (table == null) return false;
            foreach (var it in table)
                if (it != null && it.StationNo == stationNo) return true;
            return false;
        }

        /// <summary>
        /// 【V2.18.36】某相机在当前型号下的"下一个可用点位号"：编辑副本里最大点位号 +1（无点位=1）。
        /// 双击空窗口时用它当默认值，用户连续建点位不用每次回忆上一个编号。
        /// </summary>
        private int NextStationNo(int camIdx)
        {
            int max = 0;
            if (camIdx >= 0 && camIdx < _programEdits.Count
                && _programEdits[camIdx].TryGetValue(_matrixModel, out var list) && list != null)
            {
                foreach (var it in list)
                    if (it != null && it.StationNo > max) max = it.StationNo;
            }
            else if (camIdx >= 0 && camIdx < _cameras.Count && _cameras[camIdx] != null)
            {
                foreach (var it in _cameras[camIdx].ProgramsFor(_matrixModel))
                    if (it != null && it.StationNo > max) max = it.StationNo;
            }
            return max + 1;
        }

        /// <summary>
        /// 【V2.18.36】点位表变化后重建矩阵：用编辑副本视图重算窗口数（新建点位立即计入点位数），
        /// 清掉悬空/重复的窗口映射，把新增点位按顺序放进空窗口，再重建格子。
        /// <para><b>落位规则</b>：优先 <paramref name="preferSlot"/>（双击当前空窗口新建 → 放回当前格）；
        /// 其余找第一个空窗口。窗口数由 ResolveLayout 按"点位数 + 额外窗口"算出，新增点位后自适应
        /// 模式必然多出对应空窗口，非自适模式通常本来就有空窗口，所以正常不会"没地方放"。</para>
        /// <para><b>只改编辑副本</b>：新点位仍在 _programEdits 里，点【确定】才由 OnOk 写回相机配置；
        /// 取消则整体丢弃（与原有点位编辑一致）。</para>
        /// <para><b>为什么必须清悬空</b>：点位表删行/换号后，旧映射可能指向不存在的点位；
        /// 留着会让运行时反查落空、窗口显示"幽灵点位"。重复映射同理（同一相机+点位挂两扇窗）。</para>
        /// </summary>
        private void ApplyPointTableChange(List<WindowPointItem> addedPoints, int preferSlot)
        {
            var view = BuildEditCameraView();
            var layout = DisplayConfig.ResolveLayout(view, _matrixModel, _autoFit, _manualRows, _manualCols,
                ResolveExtraFor(_matrixModel));
            _rows = layout.rows;
            _cols = layout.cols;
            _windowCount = layout.windowCount;

            // 历史字段/启用列表/映射统一对齐（新增的尾部格子自动补 null=空窗口）。
            ResizeMapsToWindowCount();
            var map = _windowEditMap();

            // ① 清掉"悬空"（点位已不在新表里）和"重复"（同一相机+点位挂了多个窗口）的映射。
            var all = BuildPointCandidates(view);
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < map.Count; i++)
            {
                var it = map[i];
                if (it == null) continue;
                string key = it.CameraId + ":" + it.StationNo;
                bool exists = all.Exists(p => p.CameraId == it.CameraId && p.StationNo == it.StationNo);
                if (!exists || !used.Add(key)) map[i] = null;
            }

            // ② 新增点位落位：优先当前窗口（仅当它是空窗口），其余依次填第一个空窗口。
            foreach (var p in addedPoints ?? new List<WindowPointItem>())
            {
                if (p == null || p.StationNo < 1) continue;
                string key = p.CameraId + ":" + p.StationNo;
                if (!used.Add(key)) continue;        // 已经挂在某个窗口上，不重复占位
                int slot = -1;
                if (preferSlot >= 0 && preferSlot < map.Count && map[preferSlot] == null) slot = preferSlot;
                if (slot < 0) slot = map.FindIndex(x => x == null);
                if (slot < 0) break;                 // 窗口已满（理论上不会：窗口数随点位数增长）
                map[slot] = new WindowPointItem { CameraId = p.CameraId, StationNo = p.StationNo };
                preferSlot = -1;                     // 只优先一次，后续新点位顺序填空窗
            }

            // ③ 重建矩阵（行列/格子数都变了），并清掉动画状态。
            _selectedIdx = -1;
            _swapFlash.Clear();
            _flashTicks = 0;
            _pulsePhase = 0;
            _flashTimer?.Stop();
            BuildMatrix();
            RefreshCells();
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
        /// 交换/恢复默认直接改它会让【取消】也生效（见构造函数注释）；克隆出一份独立列表后，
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

        // ────────────────────────────────────────────────────────────────────
        // 拖拽换位状态机（V2.18.21）
        //
        // 【为什么手工做、不用原生 DragDrop】
        //   ② 原用 DragDrop 会盖系统生成的图标/位图、做不出"点位方块幽灵"的质感，
        //   ② 本场景只是窗口矩阵内换位，不涉及跨进程/跨应用数据交换，原生拖放是杀鸡用牛刀；
        //   ③ 手工 MouseDown/Move/Up + Capture 完全可控，且能精确决定"超过阈值才算拖"，
        //      保住单击选中语义（单击只高亮提示，V2.18.28 起底部禁用按钮已删）。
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

        /// <summary>
        /// 左键按下：有点位的格子进入"待拖"（空窗口不拖出、只作接收方）；右键翻转禁用。
        /// <para><b>V2.18.25：单击只选中、双击才编辑</b>（用户明确要求）——本方法不弹任何对话框，
        /// 一律进拖拽状态机；编辑入口在 <see cref="OnCellMouseDoubleClick"/>
        /// （V2.18.27 起只剩第 2 行 <see cref="WindowSlotCell.ProgramBadgeBounds"/> → 改程序号；
        /// 第 1 行相机名只作显示、双击不弹窗）。</para>
        /// <para>为什么双击另开方法：拖拽状态机要求 MouseDown 就决定 Capture，单击若也弹模态框，
        /// 用户每次点格子都会被对话框打断（单击选中只是高亮提示，V2.18.28 起底部禁用按钮已删）。</para>
        /// </summary>
        private void OnCellMouseDown(int idx, WindowSlotCell cell, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                ToggleWindowDisabled(idx);
                return;
            }
            if (e.Button != MouseButtons.Left || cell == null) return;

            // V2.18.28：**右上角禁用/启用小圆钮优先命中**——点它只切换启停，不进拖拽状态机，
            // 也不进入"单击选中"（松手时 OnCellMouseUp 同样按按钮区拦一次）。
            // 必须先于下面的拖拽复位/arm：按钮不是"方块"，按住它不应当作拖拽源。
            if (cell.HitDisableButton(e.Location))
            {
                if (_dragging) EndDrag(false);   // 防御：上一次 MouseUp 丢失留下的残影
                _dragArmed = false;
                _dragFrom = -1;
                _dropTarget = -1;
                ToggleWindowDisabled(idx);
                return;
            }

            // V2.18.25：**单击只选中、双击才编辑**（用户明确要求）。
            // 编辑入口在 OnCellMouseDoubleClick，这里不再按命中区直接弹窗。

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

        /// <summary>
        /// 格子双击 = 编辑该窗口的点位与程序号（V2.18.32 用户需求：双击格子弹【窗口 N】，
        /// 左边选程序号、右边选点位号；空窗口也能双击，用来把点位放进新增加的窗口）。
        /// <para>V2.18.27 曾收敛为"只有第 2 行可双击改程序号"；V2.18.32 因弹窗同时编辑点位，
        /// 恢复为整格任意位置双击（右上角禁用圆钮除外——双击它会连切两次启停）。</para>
        /// </summary>
        private void OnCellMouseDoubleClick(int idx, WindowSlotCell cell, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || cell == null) return;
            // 右上角禁用圆钮不参与编辑（双击 = 连点两次启停，等于没变，还会打断弹窗）。
            if (cell.HitDisableButton(e.Location)) return;
            EditWindowPoint(idx);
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

            // V2.18.28：在右上角禁用/启用圆钮上松手不算单击选中（按下时已经切换过状态，
            // 若继续走 OnCellClick 会给格子套一圈黄框，看起来像"点按钮还顺手选中了"）。
            if (cell != null && cell.HitDisableButton(e.Location))
            {
                if (cell.Capture) cell.Capture = false;
                _dragArmed = false;
                _dragFrom = -1;
                _dropTarget = -1;
                return;
            }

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

        /// <summary>进入拖动：创建跟随鼠标的方块幽灵、启动呼吸动画（源格保持原样，V2.18.25）。</summary>
        private void BeginDrag()
        {
            _dragging = true;
            _selectedIdx = -1;          // 拖动期间不保留普通选中，避免黄/蓝/绿混色
            _dropTarget = -1;
            _swapFlash.Clear();         // 上一次交换完成的绿色残留会干扰拖拽目标判断
            _flashTicks = 0;
            _pulsePhase = 0;
            // V2.18.29：拖动过程不再写任何提示文字——幽灵跟手、目标格蓝色呼吸、源格留空
            // 已经说明"正在拖动"，顶部/底部再弹一句只会干扰视线（用户明确要求页面干净）。

            // V2.18.25：幽灵按"源格方块的原样"绘制（相机名 + 程序号·点位号两行），
            // 拖拽时源格方块本身也不改变样式——视觉上就是"把这一块原样拿起来挪走"。
            int from = _dragFrom;
            var srcItem = GetWindowPoint(from + 1);
            _dragGhost = new DragGhostPanel { Font = _cellFont };
            if (srcItem != null)
            {
                var cam = FindCameraById(srcItem.CameraId);
                string camName = cam == null ? "" : cam.Name?.Trim() ?? "";
                if (camName.Length == 0)
                    camName = I18n.T($"相机{srcItem.CameraId}", $"Cam{srcItem.CameraId}");
                int prog = ResolveProgramNo(srcItem.CameraId, srcItem.StationNo);
                _dragGhost.CameraLine = camName;
                _dragGhost.ProgramLine =
                    (prog >= 0 ? "P" + prog.ToString("D3") : I18n.T("未配", "None"))
                    + " · " + I18n.T($"点位{srcItem.StationNo}", $"Point {srcItem.StationNo}");
            }
            _dragGhost.FitToContent(_cellFont);
            // V2.18.33：尺寸直接取源格方块——方块宽高由 ResolvePillLayout 统一算（如 94×36），
            // 内容自适应会得到略大的 96×38，拖起来像"方块被放大了一下"。取原尺寸才是真"原样拿起"。
            Rectangle srcPill = GetPillBoundsOnForm(_dragFrom);
            if (srcPill.Width > 20 && srcPill.Height > 16)
                _dragGhost.Size = new Size(srcPill.Width, srcPill.Height);
            Controls.Add(_dragGhost);
            _dragGhost.BringToFront();
            // 【V2.18.23 跟手】幽灵先在"源点位胶囊"原位浮起，并记下鼠标抓取偏移；
            // 之后 MoveGhost 按该偏移平移，绝不把幽灵瞬移到鼠标旁边。
            AnchorGhostToSource(_dragFrom);
            EnsurePulseTimer();
            RefreshCells();
        }
        /// <summary>结束拖动：销毁 ghost、清拖拽状态（refresh=true 时重绘全部格子）。</summary>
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
            _suppressNextClick = false;
            if (refresh) RefreshCells();
        }

        /// <summary>
        /// 幽灵跟随鼠标（V2.18.23 跟手口径）：保持进入拖动时记录的"抓取偏移"不变，
        /// 鼠标屏幕坐标减去该偏移就是幽灵应到的窗体客户区位置——鼠标移多少、幽灵移多少。
        /// <para>V2.18.21 的旧实现把幽灵固定钉在鼠标右下 (14,10)，按住一拖就"瞬移"到
        /// 鼠标旁边，手感像点位被甩出去；现在按"捏住方块"处理，见 <see cref="_dragGrabOffset"/>。</para>
        /// </summary>
        private void MoveGhost(Point screen)
        {
            if (_dragGhost == null || _dragGhost.IsDisposed) return;
            Point ghostScreen = new Point(screen.X - _dragGrabOffset.Width,
                                         screen.Y - _dragGrabOffset.Height);
            Point target = PointToClient(ghostScreen);
            // V2.18.29：位置没变就不赋值——WinForms 每次 set_Location 都会让旧/新矩形各失效一次，
            // 高频 MouseMove 里重复赋同一个坐标会凭空制造无谓重绘（拖影的常见来源之一）。
            if (_dragGhost.Location == target) return;
            _dragGhost.Location = target;
        }

        /// <summary>
        /// 进入拖动时把幽灵锚定到源格的点位方块上，并记录鼠标抓取偏移（V2.18.23）。
        /// <para>【锚定口径】幽灵左上角 = 以源方块中心为基准、按幽灵自身尺寸居中。这样
        /// 幽灵正好"盖"在用户按下的那颗方块上（略有尺寸差异也同心），视觉上就是
        /// "点位方块原地浮起、被鼠标带走"，而不是从别处凭空冒出来。</para>
        /// <para>【兜底】格子尚未绘制过（PointPillBounds 为空）时退到整格中心，
        /// 再退到鼠标位置，确保幽灵一定出现在源格附近，绝不回到"鼠标右下"旧行为。</para>
        /// </summary>
        private void AnchorGhostToSource(int idx)
        {
            Point mouse = PointToClient(Cursor.Position);

            // ① 优先对齐点位方块（用户实际按住的东西）
            Rectangle anchor = GetPillBoundsOnForm(idx);
            if (anchor.Width <= 0 || anchor.Height <= 0)
                anchor = GetCellBoundsOnForm(idx);            // ② 兜底：整格
            if (anchor.Width <= 0 || anchor.Height <= 0)
            {
                // ③ 最后兜底：控件尚未布局（理论上只在探针/极端时序下出现）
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

        /// <summary>取某格点位方块在本窗体客户区里的矩形（格子还没绘制过时返回空矩形）。</summary>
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
            int old = _dropTarget;
            _dropTarget = target;
            EnsurePulseTimer();
            // V2.18.29 丝滑拖拽：只重绘"旧目标 + 新目标"两格，绝不整矩阵 RefreshCells。
            // 旧实现每次划过一格就全量刷新 20~30 格（每格双行文字 + 徽标 + 圆钮自绘），
            // 鼠标快速横扫时重绘排队 → 幽灵位置更新滞后/旧位置残留（现场反馈的"拖影"）。
            RefreshCellAt(old);
            RefreshCellAt(target);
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
        /// 只改变【窗口和点位的对应关系】（写回 WindowPointMaps），与拖拽换位同语义。
        /// 【空窗口（V2.14.18）】空窗口条目为 null，**可以参与交换**：跟有点位的窗口互换后，
        /// 点位搬进空窗口、原窗口变成空窗口——这是"把点位放到空窗口"的唯一入口。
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
            // 直接互换两个槽位的条目引用（条目可为 null=空窗口）。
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
            // V2.14.21：交换完成后把参与互换的两扇窗加进 _swapFlash 绿色闪烁高亮，
            // 明确告知用户"换完后的位置就是这两扇窗"；计时结束自动熄灭（见 _flashTimer.Tick）。
            // V2.18.29：文案提示改由底部浮层给出一句短确认（3.2s 自动消失），不再常驻顶部。
            FlashSwap(a, b);
            ShowHint(I18n.T(
                $"已交换窗口 {a + 1} ↔ {b + 1}",
                $"Swapped windows {a + 1} ↔ {b + 1}"));
            RefreshCells();
        }

        /// <summary>
        /// 交换完成后的"呼吸高亮"提示（V2.14.21 引入，V2.18.21 改为呼吸脉冲）：把参与互换的两扇窗
        /// （a、b，0 起序号）加进 _swapFlash 集合，用"交换完成绿"高亮并做 1.6s 呼吸脉冲。
        /// 拖拽换位（SwapCells）成功后调用——不管走哪条路换了点，用户都能一眼看到刚换完的是哪两扇窗。
        /// <para>V2.18.29：删掉 hint 参数（原用于改写顶部 lblHint 文案），文字确认改走 ShowHint 浮层。</para>
        /// </summary>
        private void FlashSwap(int a, int b)
        {
            _swapFlash.Clear();
            if (a >= 0) _swapFlash.Add(a);
            if (b >= 0 && b != a) _swapFlash.Add(b);
            _flashTicks = 0;
            _pulsePhase = 0;
            EnsurePulseTimer();
            RefreshCells();   // 立即显示绿色（不等 80ms 后的第一跳）
        }

        /// <summary>确保呼吸动画定时器在跑（空闲时不跑，零开销）。</summary>
        private void EnsurePulseTimer()
        {
            if (_flashTimer != null && !_flashTimer.Enabled) _flashTimer.Start();
        }

        /// <summary>
        /// 事件式操作提示（V2.18.29 取代 lblHint 常驻文案 + ToolTip）：在底部按钮行中间的空档
        /// 浮出一句话，durationMs 后自动隐藏。
        /// <para>【为什么放按钮行中间】矩阵占满上方，任何浮在矩阵上的提示都会挡住格子内容；
        /// 按钮行中间（增加窗口/数量 → 确定 之间）本来就是空白，浮层不遮任何可操作控件。</para>
        /// <para>【V2.18.35 尽量居中】恢复默认移到型号行右侧后，底部左半区只剩【增加窗口】+ 数量
        /// （结束于 x≈236），按钮行中部空档 248~630 的中心 ≈439，与窗体中心 430 基本重合。
        /// 浮层横向定位改为"优先以窗体中心居中、再夹进空档范围"——即使将来左右控件再调整，
        /// 也永远是"先居中、必要时才避让"，不会像旧版那样只能贴着左侧控件往右排、
        /// 视觉重心偏左（用户反馈"下方 toast 要尽量居中"）。</para>
        /// <para>【为什么不占布局】浮层是 Controls.Add 的独立控件，平时 Visible=false，
        /// 只有动作发生时才显示，因此不改变矩阵/按钮任何坐标，也不参与键盘 Tab 顺序。</para>
        /// <para>【文案原则】只写"刚发生了什么 / 此刻该做什么"一句，完整操作规则不再常驻界面
        /// （用户明确要求：页面要干净、提示要灵动）。</para>
        /// <para>【显示时长】V2.18.30 起默认 3.2s（原 2.2s 太短，用户常没注意到就消失了）；
        /// 打开窗体的一次性引导另传 4.2s。</para>
        /// </summary>
        private void ShowHint(string text, int durationMs = 3200)
        {
            if (IsDisposed || _toast == null || string.IsNullOrEmpty(text)) return;
            // 可用空档 = 左侧控件右边 → 确定左边，两端各留 10px 呼吸边距；
            // 文字更长时由控件内部用省略号收尾——提示只求"一眼看懂"，不承载完整手册。
            int left = nudAddCount.Right + 10;
            int right = btnOk.Left - 10;
            int avail = Math.Max(120, right - left);
            _toast.ShowText(text, avail);
            // 【先居中、再避让】首选"窗体客户区横向中心"，再夹到 [空档左, 空档右 - 浮层宽] 之间：
            //   · 浮层比空档窄时 → 恰好落在窗体中心（V2.18.35 用户要求"尽量居中"）；
            //   · 浮层几乎占满空档时 → 夹紧后仍完整落在空档内，绝不压住左右按钮。
            int centered = (ClientSize.Width - _toast.Width) / 2;
            int minLeft = left;
            int maxLeft = Math.Max(minLeft, right - _toast.Width);
            _toast.Left = Math.Max(minLeft, Math.Min(centered, maxLeft));
            _toast.Top = btnOk.Top + (btnOk.Height - _toast.Height) / 2;
            _toast.Visible = true;
            _toast.BringToFront();
            if (_toastTimer != null)
            {
                _toastTimer.Stop();
                _toastTimer.Interval = Math.Max(800, durationMs);
                _toastTimer.Start();
            }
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
            // V3.0.0：恢复默认是明确的用户动作（含"全部重新启用"），该型号启用状态必须写回。
            _enabledTouched.Add(_matrixModel);
            LogHelper.Info($"型号「{_matrixModel}」窗口↔点位已恢复默认铺排并全部启用（点确定后生效）");
            _selectedIdx = -1;
            _swapFlash.Clear();    // V2.14.21：恢复默认不产生"交换"语义，清掉残留的交换完成闪烁
            _flashTicks = 0;
            _pulsePhase = 0;
            _flashTimer?.Stop();
            // V2.18.29：恢复默认给一句浮层确认（动作幅度大、需要明确"已经重置"）。
            ShowHint(I18n.T("已恢复默认铺排", "Default layout restored"));
            RefreshCells();
        }

        /// <summary>
        /// 刷新所有格子的显示（V2.18.21 双层视觉 → V2.18.25 三层）：固定序号徽标 +
        /// 相机程序号徽标 + 可拖点位胶囊 / 虚线空槽。
        /// 【窗口编号语言（V2.15.14）】徽标随 I18n.Language 切换：中文"窗口 N"、英文 "Windows N"。
        /// 【程序号（V2.18.25）】按"该点位的相机 + 当前型号 + 点位号"查表（ResolveProgramNo），
        /// 查不到画灰虚线"未配"——一眼看出哪个点位运行时不会切程序。
        /// 【高亮优先级】交换完成呼吸绿（_swapFlash）> 拖拽目标浅蓝（_dropTarget）>
        /// 普通选中浅黄（_selectedIdx）> 无；具体色值与绘制由 WindowSlotCell 统一负责
        /// （禁用格保持灰底 + 同色粗边框，不换底色，见控件 ResolveCardBack/ResolveBorder）。
        /// 左上角序号徽标 + 下方的点位方块 / 空窗占位。
        /// </summary>
        private void RefreshCells()
        {
            if (_cells == null) return;
            float pulse = CurrentPulse();
            for (int i = 0; i < _windowCount; i++) RefreshOneCell(i, pulse);
        }

        /// <summary>
        /// 只刷新单格（V2.18.29 丝滑拖拽）：鼠标在格子上方快速划过时，目标格每变一次都要重绘。
        /// 每格都是"双行文字 + 序号徽标 + 圆钮"的自绘控件，20~30 格全量刷新会让重绘任务排队，
        /// 幽灵的位置更新被拖后 → 视觉上就是"速度快出现拖影"。这里只刷旧目标 + 新目标两格。
        /// </summary>
        private void RefreshCellAt(int idx)
        {
            if (idx < 0 || _cells == null) return;
            RefreshOneCell(idx, CurrentPulse());
        }

        /// <summary>写入并重绘第 i 格（0 起序号）的内容与强调状态（RefreshCells / RefreshCellAt 共用）。</summary>
        private void RefreshOneCell(int i, float pulse)
        {
            if (_cells == null || i < 0 || i >= _windowCount) return;
            int r = i / _cols, c = i % _cols;
            if (r < 0 || r >= _rows || c < 0 || c >= _cols) return;
            var cell = _cells[r, c];
            if (cell == null) return;
            bool disabled = i >= _enabled.Count || !_enabled[i];
            bool empty = IsEmptyWindow(i + 1);
            WindowSlotMode mode = empty ? WindowSlotMode.Empty
                : (disabled ? WindowSlotMode.Disabled : WindowSlotMode.Point);
            string badge = I18n.T($"窗口 {i + 1}", $"Windows {i + 1}");
            string full = empty ? "" : ResolveWindowSource(i + 1);
            string shortText = empty ? "" : ResolveWindowSourceShort(i + 1);
            // V2.18.25 方块两行定稿：第 1 行相机名、第 2 行"程序号 · 点位号"。
            // 空窗口没有点位，四样都传空（控件走 Empty 分支画虚线槽）。
            string progText = null;
            bool progConfigured = false;
            string camText = "", camShort = "", pointNo = "", pointNoShort = "";
            if (!empty)
            {
                var item = GetWindowPoint(i + 1);
                if (item != null)
                {
                    var cam = FindCameraById(item.CameraId);
                    int camIdx = _cameras.IndexOf(cam);
                    camText = cam == null ? "" : cam.Name?.Trim() ?? "";
                    if (camText.Length == 0)
                        camText = cam == null ? "" : I18n.T($"相机{item.CameraId}", $"Cam{item.CameraId}");
                    // 短名：中文取首字（"上相机"→"上"），英文取 "C{ID}"
                    camShort = I18n.Language == "en-US"
                        ? "C" + item.CameraId
                        : (camText.Length > 0 ? camText.Substring(0, 1) : "");

                    pointNo = I18n.T($"点位{item.StationNo}", $"Point {item.StationNo}");
                    pointNoShort = I18n.Language == "en-US"
                        ? "P" + item.StationNo
                        : "点" + item.StationNo;

                    int prog = ResolveProgramNo(item.CameraId, item.StationNo);
                    progConfigured = prog >= 0;
                    // "P001" 三位对齐（与相机侧 P000~P127 称呼一致，列也不会左右跳）。
                    progText = progConfigured
                        ? "P" + prog.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)
                        : I18n.T("未配", "None");
                }
            }
            cell.ApplyState(
                mode,
                badge,
                full,
                shortText,
                I18n.T("空窗口（无点位）", "Empty (no point)"),
                EmphasisFor(i),
                _dragging && _dragFrom == i,
                progText,
                progConfigured,
                camText,
                camShort,
                pointNo,
                pointNoShort);
            cell.SetPulse(pulse);
        }

        /// <summary>
        /// 格子强调状态判定（V2.18.21）：交换完成呼吸绿 &gt; 拖拽目标浅蓝 &gt; 普通选中浅黄 &gt; 无。
        /// <para>为什么这样分层：普通选中是单击选中的提示高亮（V2.18.28 起底部禁用按钮已删，
        /// 不再承担"定位按钮操作对象"）；拖拽目标用浅蓝、与浅黄明显区分，告诉用户"松手就放到这里"；
        /// 交换完成后两扇窗用绿色（现场 OK=绿 的成功语义）呼吸 1.6s，明确告知"换完后的位置就在这两扇"。</para>
        /// </summary>
        private WindowSlotEmphasis EmphasisFor(int i)
        {
            if (_swapFlash.Contains(i)) return WindowSlotEmphasis.SwapDone;
            if (_dragging && _dropTarget == i) return WindowSlotEmphasis.DropTarget;
            if (_selectedIdx == i) return WindowSlotEmphasis.Selected;
            return WindowSlotEmphasis.None;
        }

        /// <summary>取某号窗口（1 起）在当前型号映射里的点位条目；空窗口/越界返回 null。</summary>
        private WindowPointItem GetWindowPoint(int w)
        {
            if (_windowPointEdits.TryGetValue(_matrixModel, out var map)
                && map != null && w >= 1 && w <= map.Count)
                return map[w - 1];
            return null;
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
        /// 确定：把编辑副本整体写回目标（各相机点位→程序号映射，含按型号分表；窗口启用状态按型号），
        /// 再关闭。
        /// 写回规则（V2.8；V2.12.x 起不再写默认表）：
        ///   - 所有型号槽位 → CameraConfig.ModelStationPrograms（按型号名合并：已有同名表更新
        ///     Programs，没有的追加；没编辑过的型号表原样保留不丢）；StationPrograms 默认表不碰。
        /// V2.12.1 起【不写回 WindowStationMap】（已退役：点位由相机点位表唯一决定，运行时/显示/
        /// 存图都不读它，写回反而污染历史字段）。
        /// 【V3.0.0】窗口启用状态按型号写回 ModelWindowPointMap.Enabled，且**只写本次真正动过的
        /// 型号**（浏览不改配置）。
        /// 两处都是"同实例引用写回"，设置窗体点保存时自动带上最新值。
        /// </summary>
        private void OnOk()
        {
            // 【V3.0.0】窗口启用状态按型号写回 ModelWindowPointMap.Enabled（唯一存储）。
            // 【只写真正动过的型号】_enabledEdits 里还有 SeedEnabledFor 生成的默认值（切过去看过
            // 但没按过圆钮），写进配置等于"只切型号看一眼就改配置"——与 _extraTouched 同一口径。
            if (_windowPointMapsTarget != null)
            {
                foreach (var model in _enabledTouched)
                {
                    if (string.IsNullOrWhiteSpace(model)) continue;
                    if (!_enabledEdits.TryGetValue(model, out var enabled) || enabled == null) continue;
                    var m = _windowPointMapsTarget.FirstOrDefault(x => x != null
                        && string.Equals(x.ModelName, model, StringComparison.OrdinalIgnoreCase));
                    if (m == null)
                    {
                        m = new ModelWindowPointMap { ModelName = model, Points = new List<WindowPointItem>() };
                        _windowPointMapsTarget.Add(m);
                    }
                    m.Enabled = new List<bool>(enabled);
                }
            }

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
                    // V2.18.32：【增加窗口】的额外窗口数按型号写回（点确定才生效）。
                    // 【只写"真正点过增加窗口"的型号】_extraEdits 里还有 ResolveExtraFor 折算的
                    // 旧配置缓存值（为了让按钮精确 +N），那不是用户意图——只切型号看一眼不能改配置。
                    if (_extraTouched.Contains(kv.Key) && _extraEdits.TryGetValue(kv.Key, out int extra))
                        m.ExtraWindows = Math.Max(0, extra);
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
        /// 程序号下拉的"不切换"文案由 NoSwitch 常量统一（显示/判断共用），格子文本由
        /// RefreshCells / ResolveWindowSource 按语言实时渲染，不在这里处理。
        /// 【V2.18.25】删掉程序映射分组框/相机下拉/表格列头后，这里只保留型号标签与底部按钮。
        /// 【V2.18.28】底部【禁用/启用】按钮删除（禁用入口=每格右上角圆钮 + 右键）。
        /// </summary>
        private void ApplyLanguage()
        {
            Text = I18n.T("窗口/点位与相机程序配置", "Window/Point & Camera Program Config");
            lblModel.Text = I18n.T("型号：", "Model:");
            btnReset.Text = I18n.T("恢复默认", "Reset Default");
            // V2.18.56：新建型号由文字按钮改为圆形"+"号（无文字），文案只走 ToolTip +
            // 无障碍名（读屏软件/库的语义识别用 AccessibleName）。这里同步两者，
            // 保证切换语言后悬停说明与无障碍名都跟着变。
            string newModelTip = I18n.T("新建产品型号（建完自动选中，可接着用【点位表…】配点位）",
                                        "Create a product model (auto-selected; then use [Points…] to add its points)");
            btnNewModel.AccessibleName = I18n.T("新建产品型号", "New product model");
            if (_tip != null) _tip.SetToolTip(btnNewModel, newModelTip);
            // V2.18.36：新增按钮（Designer 里的中文只是默认值，这里按当前语言覆盖）。
            btnEditPointTable.Text = I18n.T("点位表…", "Points…");
            btnAddWindow.Text = I18n.T("增加窗口", "Add Window");
            lblAddCount.Text = I18n.T("数量", "Count");
            btnOk.Text = I18n.T("确定", "OK");
            btnCancel.Text = I18n.T("取消", "Cancel");
            // V2.18.29：lblHint 已删除，不再有"按语言重算提示高度/布局"这一步；
            // 其余布局由设计器固定坐标 + MakeRoomForAutoHeader 的 +32 统一决定。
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
            // 提示浮层必须保持透明底（它靠圆角 Region + 自绘铺色；被主题刷成实色后，
            // 圆角以外会露出一个方块，提示浮起时很扎眼）。
            if (_toast != null) _toast.BackColor = Color.Transparent;
            try { RefreshCells(); } catch { }
        }

        /// <summary>
        /// 操作提示浮层（V2.18.29）：一颗圆角小药丸，显示一句操作结果/引导，
        /// 由窗体定时器在几秒后自动隐藏（见 <see cref="ShowHint"/>）。
        /// <para>【V2.18.30 配色醒目化】原"淡蓝底 + 深蓝细字"与白底窗体几乎融为一体，
        /// 用户反馈"不是很醒目、注意不到就消失了"。现改为**品牌蓝实底 + 白色加粗字**
        /// （与标题栏横幅/主按钮同一品牌语言）：浅色/深色主题下都是一眼可见的高亮块，
        /// 不再依赖主题取色（主题切换也不会改变提示的可读性）。</para>
        /// <para>【为什么不用 Label】Label 的圆角只能靠 Region 硬裁（系统绘制 + 字距问题多），
        /// 且文字/底色要跟随深浅主题；这里尺寸随文字测量、自绘圆角 + 1px 描边，与库内胶囊观感一致。</para>
        /// <para>【不接收鼠标】浮层落在按钮行中间的空档，不覆盖按钮；本身不挂任何鼠标事件，
        /// 不会抢走格子的拖拽 Capture。Region 只裁四角，圆角外区域直接露窗体背景，
        /// 因此移动/隐藏时不会留下"白方块"残影。</para>
        /// <para>【字体所有权】只 Dispose 自己 new 的 <see cref="_font"/> 副本（项目红线：
        /// 借用父容器的 Font 引用绝不能 Dispose）。</para>
        /// </summary>
        private sealed class HintToast : Control
        {
            /// <summary>左右内边距：文字不贴边，小药丸看起来更从容。</summary>
            private const int PadX = 12;

            /// <summary>圆角半径（与下拉列表 10px、方块 6px 区分：浮层用 8 的折中值）。</summary>
            private const int Radius = 8;

            /// <summary>自建字体副本（窗体关闭时随控件 Dispose 释放）。</summary>
            private Font _font;

            /// <summary>当前提示文案（为空时控件不显示）。</summary>
            private string _text = "";

            public HintToast()
            {
                // 双缓冲 + 自绘：拖动时窗体频繁重绘，浮层自己不能闪。
                // SupportsTransparentBackColor 必须有：圆角 Region 外的四角要露窗体背景，
                // 否则 set_BackColor(Transparent) 会抛"控件不支持透明的背景色"。
                SetStyle(ControlStyles.AllPaintingInWmPaint
                         | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint
                         | ControlStyles.ResizeRedraw
                         | ControlStyles.SupportsTransparentBackColor, true);
                Visible = false;
                Height = 28;
                // V2.18.30：9pt 常规 → 9.5pt 加粗。白字在蓝底上若保持细体，笔画仍发虚；
                // 加粗后 28px 药丸内完全放得下，短提示一眼就能读到。
                _font = new Font("Microsoft YaHei", 9.5F, FontStyle.Bold);
            }

            /// <summary>
            /// 写入文案并按接口宽度上限自适应（单行、超宽省略）。
            /// <para>高度固定 28px：一行小药丸，9.5pt 粗体垂直居中刚好；不随文案行数变化，
            /// 避免提示出现/消失时按钮行视觉跳动。</para>
            /// </summary>
            public void ShowText(string text, int maxWidth)
            {
                _text = text ?? "";
                if (_font == null) _font = new Font("Microsoft YaHei", 9.5F, FontStyle.Bold);
                Size measured = TextRenderer.MeasureText(_text, _font, new Size(int.MaxValue, 40),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                int want = measured.Width + PadX * 2;
                int w = Math.Min(Math.Max(80, want), Math.Max(80, maxWidth));
                if (Width != w) Width = w;          // 触发 OnResize → 重设圆角 Region
                if (Height != 28) Height = 28;
                UpdateRegion();
                Invalidate();
            }

            /// <summary>Region 与绘制路径同尺寸、同半径（项目红线：差 1px 就会把抗锯齿描边切成锯齿）。</summary>
            private void UpdateRegion()
            {
                if (Width <= 4 || Height <= 4)
                {
                    Region old0 = Region;
                    Region = null;
                    old0?.Dispose();
                    return;
                }
                using (GraphicsPath path = UiRound.RoundPath(
                    new Rectangle(0, 0, Width, Height), false, Radius))
                {
                    Region old = Region;
                    Region = new Region(path);
                    old?.Dispose();
                }
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (Width > 4 && Height > 4) UpdateRegion();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 4 || Height <= 4) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                // 【V2.18.30 醒目化】改用品牌蓝实底 + 纯白字：原来"淡蓝底 + 深蓝字"
                // 与白底窗体对比太低，提示一晃就消失、用户注意不到。品牌蓝与标题栏
                // 横幅/主按钮同色，视觉上明确是"系统在告诉你一件事"；深浅主题同款，
                // 白字在任何背景下都够亮。描边取深一档的蓝，边缘更利落不糊。
                Color back = AppTheme.PrimaryBlue;                 // 品牌蓝（52,152,219）
                Color border = Color.FromArgb(32, 118, 178);       // 深蓝描边
                Color fore = Color.White;

                // 铺底：与 Region 完全同路径同尺寸（Region 已裁掉四角，这里填满可见区域）。
                Rectangle full = new Rectangle(0, 0, Width, Height);
                using (GraphicsPath path = UiRound.RoundPath(full, false, Radius))
                using (SolidBrush brush = new SolidBrush(back))
                {
                    g.FillPath(brush, path);
                }
                // 描边：内缩 1px（1px Pen 画在路径中线会有一半落在 Region 外被切掉）。
                Rectangle strokeRect = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath path = UiRound.RoundPath(strokeRect, false, Radius))
                using (Pen pen = new Pen(border, 1f))
                {
                    g.DrawPath(pen, path);
                }

                if (_font != null && !string.IsNullOrEmpty(_text))
                {
                    TextRenderer.DrawText(g, _text, _font, ClientRectangle, fore,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                        | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                        | TextFormatFlags.NoPadding);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    // 只释放自己 new 的字体副本（项目红线：借用引用绝不能 Dispose）。
                    _font?.Dispose();
                    _font = null;
                    Region old = Region;
                    Region = null;
                    old?.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// 拖拽时跟随鼠标的方块幽灵（V2.18.21 胶囊 → V2.18.25 方块两行）。
        /// <para>【为什么独立画而不复用 WindowSlotCell】幽灵要半透明感、不响应鼠标、尺寸随内容自适应，
        /// 用一个极薄的 Panel 自绘更简单。</para>
        /// <para><b>【V2.18.25 用户要求：原样移动】</b>拖拽时源格方块**不变样式**（不再变虚线"移动中"），
        /// 幽灵也**按方块的正常外观绘制**（浅蓝底 + 相机名 / 程序号·点位两行），
        /// 视觉上就是"把这一块原样拿起来挪走"。</para>
        /// <para><b>Enabled=false 是红线</b>：幽灵会盖住鼠标下方的目标格，若参与命中测试，
        /// 拖到格子边缘时命中会打到幽灵上导致目标格闪断。</para>
        /// </summary>
        private sealed class DragGhostPanel : Panel
        {
            /// <summary>第 1 行：相机名（"上相机"）。</summary>
            public string CameraLine { get; set; } = "";

            /// <summary>第 2 行：程序号 · 点位号（"P001 · 点位1"）。</summary>
            public string ProgramLine { get; set; } = "";

            // ── 绘制缓存（V2.18.29 丝滑拖拽）────────────────────────────────
            // 拖动时 MouseMove 每帧都会重绘幽灵；旧实现每帧 new 出 3 个 GraphicsPath +
            // 2 个 SolidBrush + 1 个 Pen，鼠标快速划过时 GC 频繁、重绘排队，视觉上就是
            // "幽灵跟不上手 / 身后残留旧影子"。幽灵尺寸在拖动期间恒定，缓存一次即可复用。
            private GraphicsPath _shadowPath;
            private GraphicsPath _blockPath;
            private GraphicsPath _strokePath;
            private SolidBrush _shadowBrush;
            private SolidBrush _backBrush;
            private Pen _pen;
            private Size _cacheSize;
            private bool _cacheDark;

            public DragGhostPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint
                         | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint
                         | ControlStyles.ResizeRedraw
                         | ControlStyles.SupportsTransparentBackColor, true);
                // 【V2.18.29 透明背景】Panel 默认用系统色铺满整个矩形，圆角/阴影以外会露出
                // 一块灰白底；拖动时这块"白方块"跟着移动，就是用户看到的拖影主要来源。
                // 透明后四角由父窗体绘制，幽灵看起来是"浮在格子上的卡片"。
                BackColor = Color.Transparent;
                Size = new Size(96, 44);
                Cursor = Cursors.SizeAll;
                Enabled = false;   // 不参与命中（见类注释红线）
            }

            /// <summary>按两行文本自适应幽灵尺寸（与源格方块同宽同高，保证"原样"）。</summary>
            public void FitToContent(Font font)
            {
                if (font == null) return;
                int w1 = Measure(CameraLine, font);
                int w2 = Measure(ProgramLine, font);
                int lineH = font.Height + 1;
                // 左右各 6px 内边距、上下各 4px；上限 200px 防超长文字盖住两格
                Width = Math.Max(80, Math.Min(200, Math.Max(w1, w2) + 12));
                Height = lineH * 2 + 8;
            }

            private static int Measure(string text, Font font)
            {
                if (string.IsNullOrEmpty(text) || font == null) return 0;
                return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, 60),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            }

            /// <summary>尺寸/主题不变就复用缓存的画笔与路径（拖动期间通常零分配）。</summary>
            private void EnsureCache()
            {
                bool dark = AppTheme.IsDark;
                if (_blockPath != null && _cacheSize == Size && _cacheDark == dark) return;
                DisposeCache();
                _cacheSize = Size;
                _cacheDark = dark;

                Rectangle block = new Rectangle(1, 1, Width - 2, Height - 2);
                _shadowPath = UiRound.RoundPath(
                    new Rectangle(block.X + 1, block.Y + 3, block.Width, block.Height), false, 6);
                _blockPath = UiRound.RoundPath(block, false, 6);
                _strokePath = UiRound.RoundPath(block, false, 6);
                _shadowBrush = new SolidBrush(Color.FromArgb(55, 10, 30, 60));
                Color back = dark ? Color.FromArgb(51, 71, 92) : Color.FromArgb(234, 244, 255);
                _backBrush = new SolidBrush(back);
                _pen = new Pen(AppTheme.PrimaryBlue, 1.6f);
            }

            private void DisposeCache()
            {
                _shadowPath?.Dispose(); _shadowPath = null;
                _blockPath?.Dispose(); _blockPath = null;
                _strokePath?.Dispose(); _strokePath = null;
                _shadowBrush?.Dispose(); _shadowBrush = null;
                _backBrush?.Dispose(); _backBrush = null;
                _pen?.Dispose(); _pen = null;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 4 || Height <= 4) return;
                EnsureCache();
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                Rectangle block = new Rectangle(1, 1, Width - 2, Height - 2);
                bool dark = AppTheme.IsDark;

                // 投影：抬起来的层次感（缓存路径 + 画刷，零分配）
                g.FillPath(_shadowBrush, _shadowPath);
                // 底 + 描边：**与源格方块同样的浅蓝配色**（原样移动，不换成品牌蓝胶囊）
                g.FillPath(_backBrush, _blockPath);
                g.DrawPath(_pen, _strokePath);

                Color fore = dark ? Color.FromArgb(217, 236, 255) : Color.FromArgb(30, 78, 121);
                Color subFore = dark ? Color.FromArgb(150, 205, 245) : Color.FromArgb(18, 76, 128);

                Font font = Font;
                if (font == null) return;
                // V2.18.33：与 WindowSlotCell 同口径——两行在方块内上下均分，不再按字体高度硬排。
                int innerTop = block.Y + 3;
                int innerH = Math.Max(2, block.Height - 6);
                int line1H = innerH / 2;
                Rectangle line1 = new Rectangle(block.X + 3, innerTop, block.Width - 6, line1H);
                Rectangle line2 = new Rectangle(block.X + 3, innerTop + line1H,
                    block.Width - 6, innerH - line1H);
                TextRenderer.DrawText(g, CameraLine ?? "", font, line1, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, ProgramLine ?? "", font, line2, subFore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                DisposeCache();   // 尺寸变了路径必须重建
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) DisposeCache();
                base.Dispose(disposing);
            }
        }

    }
}
