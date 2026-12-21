using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using IrisVision.Services;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// 本地数据报表窗口（V2.18.2 引入，V2.18.3 改版）：按"件 + 点位"两级查看本地 SQLite 里记录的检测数据。
    ///
    /// ┌──────────────────────────────────────────────────────────────────────────────────┐
    /// │ 菜单栏 titleBar（蓝底，V2.18.3 起替代原生标题栏；可拖动、双击最大化/还原）        │
    /// │  [图标] 本地数据报表                                      —  □  ✕  ← 三按钮      │
    /// │  （V2.18.58 按用户要求删掉原副标题"按件记录 SN…"，菜单栏只留一行标题）           │
    /// ├──────────────────────────────────────────────────────────────────────────────────┤
    /// │  开始[日期▼] 结束[日期▼] SN[输部分即可] [查询] [导出 Excel]                      │
    /// │  ↑ 整行控件一律按各自高度垂直居中（LayoutFilterRow，V2.18.58）                    │
    /// ├──────────────────────────────────────────────────────────────────────────────────┤
    /// │  件级表格 gridPieces：时间 | SN | 型号 | 上相机 | 下相机 | 总结果 | 点位数 | OK | NG | 耗时 │
    /// │  （右侧竖直滚动条；选中某件 → 下方自动加载该件的点位明细）                        │
    /// ├──────────────────────────────────────────────────────────────────────────────────┤
    /// │  点位明细 gridStations：相机 | 点位 | 程序 | 结果 | 耗时 | 图片路径 | 时间        │
    /// │  （右侧上下滚动滑块；图片路径列宽大，便于看清归档路径）                          │
    /// ├──────────────────────────────────────────────────────────────────────────────────┤
    /// │  状态栏：提示（双击明细行打开图片）                                    [关闭]      │
    /// └──────────────────────────────────────────────────────────────────────────────────┘
    ///
    /// 【为什么需要它】客户 MES 只收"SN + 整件总结果"（点表固定），现场判定出异常时
    /// 光看 MES 一条 NG 无法定位是哪个相机、哪个点位、切了哪个程序、图存在哪。本窗口直接查
    /// 本机报表库：件级行回答"这个 SN 最后是什么结论"，选中后下方点位明细回答"哪个点位 NG"，
    /// 双击明细行可直接打开归档图片复盘。
    ///
    /// 【SN 模糊查询（V2.18.40）】用户要求"不用输完整 SN，输入部分也能查"——后端
    /// ReportService.QueryPieces 从 V2.18.2 起就是 `sn LIKE '%关键词%'` 的部分匹配，
    /// 本窗只需把 SN 框文本原样当关键词传下去（DoQuery → QueryPieces，参数名 snKeyword）。
    /// 为避免操作员误以为必须输全码，SN 框用 EM_SETCUEBANNER 显示灰色占位提示
    /// "输入部分 SN 即可查询"（HandleCreated 后设置，切换语言时重设）；SN 框还禁用
    /// 输入法（ImeMode.Disable）——SN 都是半角字母数字，中文全角字符会让 LIKE 匹配落空。
    /// 查询结果为 0 件时状态栏会提醒"检查时间范围、SN 可只输部分"，避免误判功能失效。
    ///
    /// 【无边框 + 自定义菜单栏（V2.18.3）】按用户要求去掉原生标题栏，把原来的蓝色横幅做成窗口
    /// 的菜单栏：左侧图标+标题+副标题，右上角保留"最小化 / 最大化(还原) / 关闭"三个自绘按钮，
    /// 按住菜单栏可拖动窗口、双击切换最大化。最大化用 Bounds=当前屏幕工作区 实现（不用
    /// WindowState.Maximized）——无边框窗体用系统最大化会盖住任务栏，这样永远铺满工作区不越界。
    /// ⚠️ **菜单栏必须打 `UiRound.HeaderTag`（V2.18.18）**：本窗还有一条同为 Dock=Top 的筛选条，
    /// UiRound 补关闭钮时要靠这个标记区分"真标题栏 vs 筛选条"，漏标会把红 ✕ 加到筛选条右侧。
    ///
    /// 【线程】数据库读写由 ReportService 负责（写的唯一线程 + 读短连接）；本窗口的查询/导出
    /// 一律放后台线程（Task.Run），完成后 BeginInvoke 回 UI 填表——严禁在 UI 线程同步查库
    /// （数据量大时会让窗口"假死"，违反项目"UI 线程禁做耗时操作"红线）。
    ///
    /// 【只读】本窗口不改任何配置、不发任何通讯指令；库路径/保留天数/显示上限在 appconfig.json 的
    /// report 段配置（ReportConfig），库路径只在底部状态条展示（V2.18.3 起顶部不再重复显示）。
    /// 显示上限 = report.maxRows（默认 5000，硬顶 50000）：达到上限时状态栏提示"缩小时间范围或按
    /// SN 查询"，导出只导出当前这批并明确告知"仅当前 N 件"，绝不让现场误以为导出了全量。
    /// </summary>
    public class ReportForm : Form
    {
        // ── Win32：无边框窗体拖动（按住菜单栏移动窗口）──
        // 说明：DllImport 必须显式写 EntryPoint（项目混淆红线：方法名被改名后默认按方法名找导出会失败）。
        [DllImport("user32.dll", EntryPoint = "ReleaseCapture")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        // EM_SETCUEBANNER：给 TextBox 设灰色占位提示（V2.18.40，SN 框"输入部分即可"）。
        // 与上面 SendMessage 不同签名（lParam 是字符串），必须另声明一个；EntryPoint 同样显式写。
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessageCue(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private const int WM_NCLBUTTONDOWN = 0xA1;   // 非客户区按下左键（交系统进入拖动循环）
        private const int HTCAPTION = 0x2;           // 命中区域=标题栏
        private const int EM_SETCUEBANNER = 0x1501;  // TextBox 占位提示（wParam=1 表示有焦点时也显示）

        // ── 菜单栏几何常量（V2.18.59）──
        // 【为什么要有这几个常量】菜单栏高度不再写死设计值，而是"内容高 + 上下留白"现算：
        //   标题 12.5pt 粗体的**行高只有 24px**、图标缩放后 25px，而设计高 44 经
        //   `UiLayout.FitDialog` 放大 1.25 倍变成 55px → 蓝条上下各空 15px，
        //   用户实拍"标题栏的 height 太大了"。下面三个值把高度夹在"够放内容、又不空旷"的区间。
        private const int TitleBarPadV = 7;          // 标题/图标上下各留的呼吸空间（当前像素）
        private const int TitleBarMinH = 34;         // 菜单栏高度下限（再矮三按钮点不中）
        private const int TitleBarMaxH = 50;         // 菜单栏高度上限（再高就回到"空旷蓝条"）
        private const int TitleBarPadLeft = 16;      // 左侧起始留白（图标左缘）

        private readonly ReportService _report;

        // ── 自定义菜单栏（V2.18.3，替代原生标题栏）──
        private Panel _titleBar;                    // 蓝底菜单栏（可拖动、双击最大化）
        private PictureBox _picIcon;                // 软件图标（取自 exe 内嵌图标）
        private Label _lblTitle;                    // 主标题
        // 【V2.18.58】副标题 _lblSubtitle 已按用户要求删除（"红框中的文本删掉"）：
        // 菜单栏原来两行（标题 + "按件记录 SN、上下相机结果与每个点位明细…"），
        // 现只留一行标题，菜单栏高度随之从 56 降到 44，把纵向空间让给表格。
        private TitleBarButton _btnMin;             // 最小化
        private TitleBarButton _btnMax;             // 最大化 / 还原（图标随状态切换）
        private TitleBarButton _btnCloseBar;        // 关闭
        private Bitmap _titleIconImage;             // 菜单栏图标位图（归本窗口，Dispose 时释放）
        private bool _isMax;                        // 当前是否处于"最大化（铺满工作区）"
        private Rectangle _restoreBounds;           // 最大化前的位置尺寸（还原用）
        private bool _layingOutTitleBar;            // LayoutTitleBar 防重入（它会改 Height → 触发 Resize）

        // ── 筛选条 ──
        private Panel _filterPanel;                 // 筛选条（边缘条：Dock=Top）
        private Label _lblFrom;                     // "开始" 标签（V2.18.58 由局部变量提升为字段，供 LayoutFilterRow 重排）
        // 【V3.0.1 改用库内 KxDateTimePicker】用户要求"复用我新封装的日期时间选择控件"：
        // 库（kaleidoscope V1.12.0/1.13.0）新增的 KxDateTimePicker 点整框弹「日历 + 双针时钟」
        // 卡片，正是 V2.18.60~62 在宿主编排器里自研的那套能力；改为直接用库控件后，
        // 宿主删掉 DtpClickAnywhere / DateTimePickerPopup / ClockDial 三个类，
        // 走库的跨栈口径（WinForms + WPF 同一套交互与配色），后续维护只在库里一处。
        private Kaleidoscope.UI.WinForms.KxDateTimePicker _dtpFrom;   // 开始时间
        private Label _lblTo;                       // "结束" 标签（同上）
        private Kaleidoscope.UI.WinForms.KxDateTimePicker _dtpTo;     // 结束时间
        private Label _lblSn;                       // "SN" 标签
        private TextBox _txtSn;                     // SN 关键字（模糊匹配）
        private Button _btnQuery;                   // 查询
        private Button _btnExport;                  // 导出 Excel（V2.18.3 由 CSV 改 xlsx）

        // ── 表格 / 状态条 ──
        private SplitContainer _split;              // 上=件级、下=点位明细（Fill）
        private DataGridView _gridPieces;           // 件级表格
        private DataGridView _gridStations;         // 点位明细表格
        private Panel _bottomPanel;                 // 底部状态条（边缘条：Dock=Bottom）
        private Label _lblStatus;                   // 状态提示
        private Button _btnClose;                   // 底部关闭按钮

        /// <summary>当前查询出来的件级行（导出用；与表格同源）。</summary>
        private List<PieceReportRow> _pieces = new List<PieceReportRow>();

        /// <summary>当前选中件的点位明细（导出用）。</summary>
        private List<StationReportRow> _stations = new List<StationReportRow>();

        /// <summary>查询序号：每次新查询 +1，回填时只认最新一次（防慢查询后到覆盖新结果）。</summary>
        private int _querySeq;

        /// <summary>
        /// 上一次查询结果是否"正好顶到显示上限"（rows.Count >= report.maxRows）。
        /// 为什么需要：SQL 只取前 N 条，界面无法知道库里还有多少更早的件——达到上限即按
        /// "可能还有更多"处理，状态栏与导出提示都据此明确告知用户，绝不让人误以为已导出全量。
        /// </summary>
        private bool _lastCapped;

        /// <summary>
        /// 首次显示自动查询是否已发起（V3.0.10）：构造期句柄尚未创建，后台查询若在 ShowDialog 前
        /// 完成，旧回调会因 `!IsHandleCreated` 直接丢弃 → 查询按钮永久灰、表格空白。现改为 Shown 首次触发。
        /// </summary>
        private bool _autoQueried;

        /// <summary>打开报表窗口（MainForm【选项】→ 数据报表…）。</summary>
        public ReportForm(ReportService report)
        {
            _report = report;
            BuildLayout();
            ApplyLanguage();
            ApplyTheme();
            // V2.18.13：弹窗圆角化（本窗已是无边框+自绘标题栏，只需补圆角裁剪）。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：本窗 MinimumSize=900×560 会拦缩放，
            // FitDialog 内部已按缩放比同步缩最小尺寸；大屏最多放大 1.25 倍。
            UiLayout.FitDialog(this);
            // 打开即查最近 24 小时（现场最常看的范围），避免空窗口让人以为"没数据"。
            _dtpFrom.Value = DateTime.Today.AddDays(-1);
            _dtpTo.Value = DateTime.Now;
            // 【V3.0.10 报表查询按钮永久灰修复】自动查询改到 Shown 首次触发（此时窗体句柄已创建）：
            // 旧实现在这里（ShowDialog 之前、句柄未建）就 DoQuery → 后台查询极快完成时回调
            // `if (!IsHandleCreated) return;` 直接丢弃 → 既不填表，也不恢复 _btnQuery.Enabled，
            // 现场表现"打开本地数据报表，查询按钮一直是灰的、点了没反应"。
            // 未启用/库不可用时仍在此即时写提示（DoQuery 早退分支不发后台任务、不碰按钮状态），
            // 让窗口一打开就能看到"未启用"提示（探针也依赖该提示在构造后即存在）。
            if (_report == null || !_report.IsReady)
                DoQuery();
        }

        // ==================================================================
        // 布局（Dock 顺序红线：Fill 容器最先 Add，边缘条后 Add——WinForms 按
        // Controls 集合正序 Dock，先加的边缘条贴外缘、后加的贴内缘）
        // ==================================================================
        private void BuildLayout()
        {
            Text = "本地数据报表";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(900, 560);
            ClientSize = new Size(1080, 680);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = AppTheme.Background;
            // V2.18.3：去掉原生标题栏，改由 titleBar 充当菜单栏；1px Padding + 边框色
            // 构成无边框窗体的视觉外框（Padding 区域透出窗体 BackColor）。
            FormBorderStyle = FormBorderStyle.None;
            Padding = new Padding(1);

            // ── ① Fill 容器：上下分割（先 Add）──
            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 6,
                BackColor = AppTheme.Background
            };
            Controls.Add(_split);

            _gridPieces = MakeGrid();
            _gridPieces.Columns.AddRange(new DataGridViewColumn[]
            {
                TextCol("时间", 150), TextCol("SN", 170), TextCol("型号", 70),
                TextCol("上相机", 70), TextCol("下相机", 70), TextCol("总结果", 70),
                TextCol("点位数", 60), TextCol("OK", 50), TextCol("NG", 50), TextCol("耗时(ms)", 80)
            });
            _gridPieces.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            // 件级表列宽自适应填满，只可能出现竖直滚动条（数据多时右侧上下滑动）
            _gridPieces.ScrollBars = ScrollBars.Vertical;
            _gridPieces.SelectionChanged += (s, e) => OnPieceSelectionChanged();
            _split.Panel1.Controls.Add(_gridPieces);

            _gridStations = MakeGrid();
            _gridStations.Columns.AddRange(new DataGridViewColumn[]
            {
                TextCol("相机", 90), TextCol("点位", 55), TextCol("程序", 55),
                TextCol("结果", 55), TextCol("耗时(ms)", 80), TextCol("图片路径", 430), TextCol("时间", 190)
            });
            // 说明：Fill 模式下不要再给列设 MinimumWidth——DataGridView 会把最小宽度折算成
            // FillWeight 写死（实测：给图片路径列设 220 后，时间列权重被吞到 20，整列显示成
            // "2026..."）。路径列本来就给了 430 的大权重，窄窗口下也够宽。
            _gridStations.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            // 明细表：竖直滚动条（点位多时右侧上下翻看）。列宽走 Fill 全在可视区内，
            // 不需要横向滚动条——路径长时列本身够宽，窗口再窄也只会压缩各列比例。
            _gridStations.ScrollBars = ScrollBars.Vertical;
            _gridStations.CellDoubleClick += (s, e) => OnStationDoubleClick(e.RowIndex);
            _split.Panel2.Controls.Add(_gridStations);

            // ── ② 筛选条（Dock=Top；先 Add 的贴内缘，菜单栏最后 Add 贴最外缘）──
            // 【V2.18.58 垂直居中】下面的 Location 只是"设计期基准"，Shown 之后统一由
            // LayoutFilterRow() 按各控件**实际高度**重算 Top（见该方法注释：
            // 缩放后 Label 17px / 日期框 23px / 胶囊壳 40px / 按钮 35px 高度各不相同，
            // 写死设计 Top 会让中心差 3~7px，肉眼一眼看出没对齐）。
            _filterPanel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = AppTheme.Surface, Padding = new Padding(12, 8, 12, 6) };
            _lblFrom = new Label { AutoSize = true, Text = "开始", Location = new Point(12, 15), ForeColor = AppTheme.TextPrimary };
            // 【V3.0.1】日期时间框 = 库内 KxDateTimePicker（替代宿主 V2.18.60~62 的自研弹层）：
            //   · 点框内任意位置 → 弹「左日历 + 右双针时钟」卡片（库内 KxDateTimePickerPopup），
            //     选择即时写回 Value（无「完成」键），Esc/点外面收起；
            //   · DisplayFormat 与原来自定义格式保持一致（yyyy-MM-dd HH:mm），查询取值不变；
            //   · Width/Height 是**设计期基准**（库默认 190×40 是表单口径，筛选条是工具条更紧凑），
            //     运行期随 UiLayout.FitDialog 一并缩放；LayoutFilterRow 按实际高度垂直居中；
            //   · AccentColor 显式给宿主品牌蓝——库控件默认取 KxThemeTokens.Accent（靛青），
            //     与本项目品牌蓝 (52,152,219) 不同，显式覆盖保持全站按钮/描边同色。
            _dtpFrom = new Kaleidoscope.UI.WinForms.KxDateTimePicker
            {
                DisplayFormat = "yyyy-MM-dd HH:mm",
                Width = 155, Height = 30, Location = new Point(52, 10),
                AccentColor = AppTheme.PrimaryBlue
            };
            _lblTo = new Label { AutoSize = true, Text = "结束", Location = new Point(216, 15), ForeColor = AppTheme.TextPrimary };
            _dtpTo = new Kaleidoscope.UI.WinForms.KxDateTimePicker
            {
                DisplayFormat = "yyyy-MM-dd HH:mm",
                Width = 155, Height = 30, Location = new Point(256, 10),
                AccentColor = AppTheme.PrimaryBlue
            };
            _lblSn = new Label { AutoSize = true, Text = "SN", Location = new Point(420, 15), ForeColor = AppTheme.TextPrimary };
            // V2.18.40：SN 框支持"输部分关键词"模糊查询（后端 LIKE '%kw%'）——
            // 禁用输入法（SN 都是半角字母数字，中文全角会让 LIKE 匹配落空），
            // 灰色占位提示由 ApplySnCueBanner 在句柄创建后设置（当前语言）。
            _txtSn = new TextBox { Width = 200, Location = new Point(446, 11), ImeMode = ImeMode.Disable };
            _txtSn.HandleCreated += (s, e) => ApplySnCueBanner();
            // V2.18.16：自绘按钮不读系统 BackColor，配色走 Accent/ForeColor/BorderColor。
            // 【V2.18.43 关键】BackColor 必须同时设成品牌蓝——它不参与绘制，而是
            // UiRound.StyleButtons 判定"主按钮/次按钮"的**语义标记**（读 BackColor：
            // 命中品牌蓝 → 主按钮蓝底白字；否则一律当次按钮刷成浅灰底深字）。
            // 这里原本只设了 Accent/ForeColor，ApplyDialog 里 StyleButtons 又把它们
            // 覆盖成次按钮灰，报表窗放大 1.25 倍后【查询】【导出 Excel】与筛选条底色
            // 几乎同色，现场看起来像"按钮消失了"（V2.18.43 实拍坐实）。
            _btnQuery = new Kaleidoscope.UI.WinForms.KxPillButton
            {
                Text = "查询", Width = 76, Height = 28, Location = new Point(658, 9),
                BackColor = AppTheme.PrimaryBlue,
                Accent = AppTheme.PrimaryBlue, ForeColor = Color.White
            };
            _btnExport = new Kaleidoscope.UI.WinForms.KxPillButton
            {
                Text = "导出 Excel", Width = 100, Height = 28, Location = new Point(742, 9),
                BackColor = AppTheme.PrimaryBlue,
                Accent = AppTheme.PrimaryBlue, ForeColor = Color.White
            };
            _btnQuery.Click += (s, e) => DoQuery();
            _btnExport.Click += (s, e) => DoExport();
            _txtSn.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoQuery(); } };
            // V2.18.3：顶部不再显示库路径（按用户要求删除，避免与筛选行抢宽度）；
            // 库路径仍在底部状态条查询完成后展示，现场排查"数据写到哪个文件"看底部即可。
            _filterPanel.Controls.AddRange(new Control[]
            {
                _lblFrom, _dtpFrom, _lblTo, _dtpTo, _lblSn, _txtSn, _btnQuery, _btnExport
            });
            Controls.Add(_filterPanel);

            // ── ③ 菜单栏（Dock=Top；V2.18.3 由原蓝色横幅升级：可拖动 + 右上角三按钮）──
            // Dock 顺序：WinForms 按 Controls 集合从后往前布局，最后 Add 的边缘条贴最外缘，
            // 所以菜单栏必须放在筛选条之后 Add，才能显示在窗口最顶部（V2.18.3 布局实测）。
            BuildTitleBar();

            // ── ④ 底部状态条（Dock=Bottom）──
            _bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = AppTheme.Surface, Padding = new Padding(12, 8, 12, 8) };
            _lblStatus = new Label
            {
                AutoSize = true, Location = new Point(12, 14), ForeColor = AppTheme.TextSecondary,
                Text = "提示：选中件级行查看点位明细；双击明细行打开图片。"
            };
            _btnClose = new Kaleidoscope.UI.WinForms.KxPillButton
            {
                Text = "关闭", Width = 88, Height = 28, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Accent = AppTheme.SecondaryButtonBackground,
                ForeColor = AppTheme.TextPrimary,
                BorderColor = AppTheme.Border,
                BorderWidth = 1
            };
            _btnClose.Click += (s, e) => Close();
            _bottomPanel.Controls.Add(_lblStatus);
            _bottomPanel.Controls.Add(_btnClose);
            _bottomPanel.Resize += (s, e) => _btnClose.Location = new Point(_bottomPanel.ClientSize.Width - _btnClose.Width - 12, 8);
            Controls.Add(_bottomPanel);

            AcceptButton = _btnQuery;
            CancelButton = _btnClose;
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null)
            {
                Icon = appIcon;                       // 任务栏 / Alt+Tab 仍显示图标
                _titleIconImage = appIcon.ToBitmap();
                _picIcon.Image = _titleIconImage;
            }
            else
            {
                _picIcon.Visible = false;
            }
            LayoutTitleBar();
            // 【V2.18.58】筛选条整行重排挂在 Shown（此时 UiLayout.FitDialog 已缩放完、
            // 胶囊壳也已按最终尺寸生成，算出来的中心才是最终值）+ 面板 Resize（最大化/还原、
            // 手动拖窗后重新居中）。只写 Top/Left、不碰尺寸，不会与缩放互相触发。
            _filterPanel.Resize += (s, e) => LayoutFilterRow();
            Shown += (s, e) =>
            {
                LayoutBottom(); LayoutTitleBar(); LayoutFilterRow();
                // V3.0.10：句柄已创建后首次自动查询（旧实现在构造期发起，见构造末尾修复说明）
                if (_autoQueried) return;
                _autoQueried = true;
                DoQuery();
            };
        }

        /// <summary>
        /// 构建自定义菜单栏（V2.18.3；V2.18.58 删除副标题，只留一行标题）。
        /// 蓝底 + 图标 + 标题 + 右上角三按钮；菜单栏及标题/图标都挂 MouseDown：
        /// 按住空白处拖动窗口，双击最大化/还原。
        /// <para>【V2.18.58 为什么删副标题】用户实拍要求"红框中的文本删掉"——原第二行
        /// "按件记录 SN、上下相机结果与每个点位明细（数据来自本机 SQLite，不参与生产流程）"
        /// 信息冗余（窗口标题已说明是报表，表格列头也自解释），却白占 12px 高度。
        /// 删掉后菜单栏高度 56 → 44，省下的空间给表格。</para>
        /// <para>【V2.18.59 高度不再写死 44】这里给的 44 只是"设计期基准"，
        /// 运行期由 <see cref="LayoutTitleBar"/> 按"标题字高 / 图标高"重算并夹在
        /// 36~48px。原因：44 经 `UiLayout.FitDialog` 放大 1.25 倍变 55px，而里面
        /// 图标只有 25px、标题墨迹 18px → 蓝条上下各空 15px，用户实拍
        /// "标题栏的 height 太大了"。</para>
        /// </summary>
        private void BuildTitleBar()
        {
            // 高度 44 = 设计期基准（运行期由 LayoutTitleBar 按内容重算，见该方法注释）。
            _titleBar = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = AppTheme.PrimaryBlue };

            _picIcon = new PictureBox
            {
                Size = new Size(20, 20), Location = new Point(16, 12),
                SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent
            };

            // 标题：AutoSize=false + 高度由 LayoutTitleBar 按真实行高现算（V2.18.59）。
            // 【为什么 TextAlign 必须 MiddleLeft】WinForms Label 默认 TopLeft：框被
            // `Control.Scale` 拉高后文字仍贴框顶 → 墨迹中心比蓝条中心偏上 3.5px
            // （用户实拍"没有上下居中对齐"的直接原因）。
            _lblTitle = new Label
            {
                AutoSize = false, Height = 24, Location = new Point(52, 10),
                Font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold),
                ForeColor = Color.White, Text = "本地数据报表",
                AutoEllipsis = true, BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft
            };

            // 三个自绘按钮（46×34，紧贴右上角，与 Windows 标题栏一致的顺序：最小化/最大化/关闭）
            _btnMin = new TitleBarButton { Kind = TitleBarButton.Glyph.Minimize, AccessibleName = "最小化" };
            _btnMax = new TitleBarButton { Kind = TitleBarButton.Glyph.Maximize, AccessibleName = "最大化" };
            _btnCloseBar = new TitleBarButton
            {
                Kind = TitleBarButton.Glyph.Close, AccessibleName = "关闭",
                HoverBackColor = Color.FromArgb(232, 17, 35),
                PressBackColor = Color.FromArgb(190, 10, 25)
            };
            _btnMin.Click += (s, e) => WindowState = FormWindowState.Minimized;
            _btnMax.Click += (s, e) => ToggleMaximize();
            _btnCloseBar.Click += (s, e) => Close();

            _titleBar.Controls.Add(_picIcon);
            _titleBar.Controls.Add(_lblTitle);
            _titleBar.Controls.Add(_btnMin);
            _titleBar.Controls.Add(_btnMax);
            _titleBar.Controls.Add(_btnCloseBar);
            _titleBar.Resize += (s, e) => LayoutTitleBar();

            // 拖动/双击：菜单栏本体 + 标题/图标（按钮各自处理点击，不能挂拖动）
            _titleBar.MouseDown += TitleBar_MouseDown;
            _lblTitle.MouseDown += TitleBar_MouseDown;
            _picIcon.MouseDown += TitleBar_MouseDown;

            // 【V2.18.18 红线】把菜单栏登记为"弹窗自绘标题栏"（UiRound.HeaderTag）。
            // 为什么必须打这个标记：本窗还有一条【同为 Dock=Top】的筛选条（_filterPanel），
            // 而 UiRound.FindDialogHeader 对没有 Tag 的窗体只能按"顶部 Dock + 高度 24~80"猜，
            // 遍历到筛选条就先命中 → 把备用关闭钮（红底 ✕）加到了筛选条右侧，
            // 与菜单栏右上角自带的关闭钮重复（现场实拍坐实）。
            // 打了 Tag 后查找会【优先】认这条真标题栏（见 UiRound.FindDialogHeader ①）。
            _titleBar.Tag = UiRound.HeaderTag;

            Controls.Add(_titleBar);
        }

        /// <summary>
        /// 菜单栏内部排版：**先按内容算菜单栏高度**，再让三按钮满高贴右、标题/图标垂直居中
        /// （窗口缩放/最大化时重算）。
        ///
        /// <para>【V2.18.59 为什么高度要现算】设计高 44 经 `UiLayout.FitDialog` 放大 1.25 倍
        /// 变 55px，而里面真正有内容的只有：标题 12.5pt 粗体（**行高 24px**，缩放后 Label
        /// 框高 30 但墨迹只有 17px）、图标 20×20（缩放后 25）。用户实拍"标题栏的 height
        /// 太大了"——55px 的蓝条里，文字只占中间 17px，上下各空 19px。</para>
        /// <para>做法：<c>高度 = max(标题行高, 图标高) + 上下留白 ×2</c>，再夹到
        /// [<see cref="TitleBarMinH"/>, <see cref="TitleBarMaxH"/>]。只在数值真的变化时才
        /// 赋值（否则 Resize → LayoutTitleBar → 改高度 → Resize 无限递归）。</para>
        ///
        /// <para>【V2.18.59 为什么按钮要满高】原实现把三按钮固定成 46×34 垂直居中，
        /// 55px 高的蓝条里上下各空 10px → 用户实拍"右上角按钮的高亮区域都有很大的间隔"
        /// （悬停时只有中间一小块变亮，上下还是蓝底）。现改为**按钮高度 = 菜单栏高度**、
        /// 宽度按设计比例 46:34 折算，悬停高亮就是整条，与 Windows 标题栏一致。</para>
        ///
        /// <para>【V2.18.59 为什么标题要 MiddleLeft】WinForms `Label` 默认
        /// `TextAlign = TopLeft`：框被 `Control.Scale` 拉高到 30px 后，文字仍贴在框顶
        /// （实测墨迹中心比蓝条中心偏上 3.5px，用户实拍"没有上下居中对齐"）。
        /// 设成 `MiddleLeft` 后文字在框内垂直居中，框再居中于蓝条，两级居中叠加才真的对齐。</para>
        /// </summary>
        private void LayoutTitleBar()
        {
            if (_titleBar == null || _titleBar.IsDisposed) return;
            // 防重入：下面会改 _titleBar.Height，而它订阅了 Resize → LayoutTitleBar。
            if (_layingOutTitleBar) return;
            _layingOutTitleBar = true;
            try
            {
                // ── ① 高度按内容算（标题行高 / 图标高 取大者 + 上下留白）──
                int titleLineH = _lblTitle != null && !_lblTitle.IsDisposed
                    ? MeasureTitleLineHeight() : 0;
                int iconH = _picIcon != null && _picIcon.Visible && !_picIcon.IsDisposed
                    ? _picIcon.Height : 0;
                int contentH = Math.Max(titleLineH, iconH);
                int wantH = Math.Max(TitleBarMinH,
                             Math.Min(TitleBarMaxH, contentH + TitleBarPadV * 2));
                if (_titleBar.Height != wantH) _titleBar.Height = wantH;

                int w = _titleBar.ClientSize.Width;
                int h = _titleBar.ClientSize.Height;

                // ── ② 三按钮：满高贴右（宽度按设计比例 46:34 折算，形状不失真）──
                int bh = h;
                int bw = Math.Max(30, (int)Math.Round(bh * 46f / 34f));
                _btnCloseBar.Bounds = new Rectangle(w - bw, 0, bw, bh);
                _btnMax.Bounds = new Rectangle(w - bw * 2, 0, bw, bh);
                _btnMin.Bounds = new Rectangle(w - bw * 3, 0, bw, bh);

                // ── ③ 图标 + 标题：都在蓝条内垂直居中 ──
                // Top 用"四舍五入"而不是整除：(h-内容高) 常是奇数，整除会丢 0.5px，
                // 叠加到 Label 内部的 0.5px 偏差后实测墨迹偏上 1px（Probe 坐实）。
                if (_picIcon != null && !_picIcon.IsDisposed && _picIcon.Visible)
                {
                    _picIcon.Left = TitleBarPadLeft;
                    _picIcon.Top = Math.Max(0, (int)Math.Round((h - _picIcon.Height) / 2.0));
                }
                if (_lblTitle != null && !_lblTitle.IsDisposed)
                {
                    // 标题左缘紧跟图标右缘（间距取图标宽的一半，约等于设计稿的 12px），
                    // 图标隐藏时退回左侧留白——不再写死 52 这个未缩放的常量。
                    int left = (_picIcon != null && !_picIcon.IsDisposed && _picIcon.Visible)
                        ? _picIcon.Right + Math.Max(6, _picIcon.Width / 2)
                        : TitleBarPadLeft;
                    int textWidth = Math.Max(120, w - left - bw * 3 - 12);
                    _lblTitle.Left = left;
                    _lblTitle.Width = textWidth;
                    // 文字在 Label 框内垂直居中（默认 TopLeft 会让文字贴框顶，见方法注释）
                    _lblTitle.TextAlign = ContentAlignment.MiddleLeft;
                    // Label 框高若比实际行高大得多，会把"两级居中"放大成偏差：
                    // 框高统一压到行高（只改高度、不改字号），保证墨迹严格落在蓝条中线上。
                    int wantLabelH = Math.Max(titleLineH, _lblTitle.Font.Height);
                    if (_lblTitle.Height != wantLabelH) _lblTitle.Height = wantLabelH;
                    _lblTitle.Top = Math.Max(0, (int)Math.Round((h - _lblTitle.Height) / 2.0));
                }
            }
            finally
            {
                _layingOutTitleBar = false;
            }
        }

        /// <summary>
        /// 量标题文本的真实行高（像素）。用 TextRenderer（与 Label 实际绘制同一套
        /// GDI 度量，NoPadding 去掉默认 3px 内边距），**不要用 Font.Height**：
        /// 12.5pt 雅黑粗体 Font.Height=22，而实际行高 24，差 2px 会让居中偏上。
        /// </summary>
        private int MeasureTitleLineHeight()
        {
            try
            {
                string text = string.IsNullOrEmpty(_lblTitle.Text) ? "报表" : _lblTitle.Text;
                Size sz = TextRenderer.MeasureText(text, _lblTitle.Font,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                return Math.Max(1, sz.Height);
            }
            catch
            {
                // 极端情况（字体被释放等）退回 Font.Height，不拦布局
                return Math.Max(1, _lblTitle != null ? _lblTitle.Font.Height : 24);
            }
        }

        /// <summary>
        /// 菜单栏按下：双击切换最大化/还原，单击发 WM_NCLBUTTONDOWN 交系统拖动
        /// （比自己算鼠标位移平滑，且自动处理高 DPI/多屏）。
        /// </summary>
        private void TitleBar_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks == 2) { ToggleMaximize(); return; }
            if (_isMax) return;   // 最大化时不允许拖动（双击可还原）
            try
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            }
            catch (Exception) { /* 极端情况下（句柄已销毁）忽略，不影响窗口使用 */ }
        }

        /// <summary>
        /// 最大化 / 还原。无边框窗体不用 WindowState.Maximized（会盖住任务栏），
        /// 直接用"当前屏幕工作区"当窗口 Bounds：任务栏/多显示器都安全。
        /// </summary>
        private void ToggleMaximize()
        {
            if (_isMax)
            {
                Bounds = _restoreBounds;
                _isMax = false;
            }
            else
            {
                _restoreBounds = Bounds;
                Bounds = Screen.FromControl(this).WorkingArea;
                _isMax = true;
            }
            _btnMax.Kind = _isMax ? TitleBarButton.Glyph.Restore : TitleBarButton.Glyph.Maximize;
            _btnMax.AccessibleName = I18n.T(_isMax ? "还原" : "最大化", _isMax ? "Restore" : "Maximize");
            _btnMax.Invalidate();
            LayoutTitleBar();
        }

        /// <summary>底部「关闭」按钮靠右 + 分割位置按比例（Shown 后再算：构造时尺寸还不是最终值）。</summary>
        private void LayoutBottom()
        {
            _btnClose.Location = new Point(_bottomPanel.ClientSize.Width - _btnClose.Width - 12, 8);
            // 分割位置：件级 55%、明细 45%。窗口最小高度已限 560，这里再钳制一次防越界抛异常。
            try
            {
                int h = _split.Height;
                int want = (int)(h * 0.55);
                int min = _split.Panel1MinSize;
                int max = h - _split.Panel2MinSize;
                if (max > min) _split.SplitterDistance = Math.Max(min, Math.Min(max, want));
            }
            catch (Exception) { /* 布局极端尺寸下忽略：保持默认分割 */ }
        }

        /// <summary>
        /// 筛选条整行排版：**所有控件按各自实际高度垂直居中**（V2.18.58）。
        ///
        /// <para>【为什么必须现算】`UiLayout.FitDialog` 会把本窗放大 1.25 倍，而这一行里
        /// 四类控件的**高度来源完全不同**，缩放后高度差得很远（实测 1.25 倍下）：</para>
        /// <list type="bullet">
        ///   <item>Label（开始/结束/SN）= AutoSize，高度恒等于字高 → 17px，**不随缩放变**；</item>
        ///   <item>KxDateTimePicker = 自绘 Control，高度可设（设计 30 → 1.25 倍 37px）；</item>
        ///   <item>SN 输入框 = 库内 KxPillShell 胶囊壳 → 40px（有 32px 视觉下限，见 V1.8.7）；</item>
        ///   <item>KxPillButton（查询/导出）= 设计 28px × 1.25 → 35px。</item>
        /// </list>
        /// <para>旧实现把每类控件的 Top 都写成设计期常量（标签 15、日期 11、壳 12、按钮 9），
        /// 缩放后各自按不同比例放大 → 垂直中心实测分别为 27 / 25 / 32 / 28，
        /// 最大差 7px（用户实拍："下面红框中的控件，上下居中对齐，这一行都是，现在看着太不整齐了"）。</para>
        ///
        /// <para>【做法】以"筛选条可视区中心"为基准，逐个控件算 `Top = 中心 - 高/2`，
        /// 并把水平位置按"前一个控件右缘 + 固定间距"重新串起来——这样不论系统缩放多少、
        /// 语言切成中/英后标签宽度怎么变，整行始终一条水平线、间距也恒定。</para>
        ///
        /// <para>【为什么水平也要重排】"开始/结束"标签是 AutoSize：英文 "From"/"To" 比中文
        /// "开始"/"结束"宽，固定坐标会让日期框与标签之间的空隙忽大忽小（切换语言后肉眼可见）。</para>
        ///
        /// <para>【幂等】只读控件当前宽高、只写 Top/Left，重复调用结果一致；不碰尺寸，
        /// 因此不会与 `UiLayout.FitDialog` 的缩放互相打架（这是报表窗 V2.18.43 事故的红线：
        /// 布局回调里改尺寸 → 触发 Resize → 再算一次 → 双重放大）。</para>
        /// </summary>
        private void LayoutFilterRow()
        {
            if (_filterPanel == null || _filterPanel.IsDisposed) return;

            // 用 Padding 内的可用区算中心：Padding 上下已留呼吸空间，
            // 以"可用区中心"为基准比用面板中心更准（面板高 58 时两者差 1px）。
            Padding pad = _filterPanel.Padding;
            int availTop = pad.Top;
            int availH = Math.Max(1, _filterPanel.ClientSize.Height - pad.Top - pad.Bottom);
            int centerY = availTop + availH / 2;

            // 垂直居中：每个控件按自己当前高度落位（高度来源见上面注释，各不相同）。
            Action<Control> center = c =>
            {
                if (c == null || c.IsDisposed || !c.Visible) return;
                c.Top = Math.Max(availTop, centerY - c.Height / 2);
            };

            // 水平串联：从左侧 Padding 起，按"标签 → 框 → 间距 → 标签 …"顺序排。
            const int GAP_LABEL = 6;    // 标签与其右侧输入控件之间
            const int GAP_GROUP = 20;   // 组与组之间（日期组 / SN 组 / 按钮组）
            int x = pad.Left;

            // ── 组①：开始 [日期框] ──
            if (_lblFrom != null && !_lblFrom.IsDisposed)
            {
                _lblFrom.Left = x;
                x = _lblFrom.Right + GAP_LABEL;
            }
            if (_dtpFrom != null && !_dtpFrom.IsDisposed)
            {
                _dtpFrom.Left = x;
                x = _dtpFrom.Right + GAP_GROUP;
            }
            // ── 组②：结束 [日期框] ──
            if (_lblTo != null && !_lblTo.IsDisposed)
            {
                _lblTo.Left = x;
                x = _lblTo.Right + GAP_LABEL;
            }
            if (_dtpTo != null && !_dtpTo.IsDisposed)
            {
                _dtpTo.Left = x;
                x = _dtpTo.Right + GAP_GROUP;
            }
            // ── 组③：SN [输入框（胶囊壳 + 内层 TextBox 一起挪）] ──
            if (_lblSn != null && !_lblSn.IsDisposed)
            {
                _lblSn.Left = x;
                x = _lblSn.Right + GAP_LABEL;
            }
            if (_txtSn != null && !_txtSn.IsDisposed)
            {
                // 胶囊壳包在 TextBox 外面，左右各探出 shellExtra/2。
                // 摆位只定 TextBox 左缘（让壳左缘落在 x 上），右缘按"壳右缘"继续串，
                // 否则后续按钮会凭空多出一个壳宽的空隙（实测 42px，其他组只有 20px）。
                int shellExtra = SnShellExtraWidth();
                _txtSn.Left = x + shellExtra / 2;
                x = _txtSn.Left + _txtSn.Width + shellExtra / 2 + GAP_GROUP;
            }
            // ── 组④：查询 / 导出 ──
            if (_btnQuery != null && !_btnQuery.IsDisposed)
            {
                _btnQuery.Left = x;
                x = _btnQuery.Right + 10;
            }
            if (_btnExport != null && !_btnExport.IsDisposed)
            {
                _btnExport.Left = x;
            }

            // 逐个垂直居中（放在水平排完之后：串行只改 Left，不影响高度）。
            center(_lblFrom);
            center(_dtpFrom);
            center(_lblTo);
            center(_dtpTo);
            center(_lblSn);
            center(_txtSn);
            center(_btnQuery);
            center(_btnExport);

            // 最后把 SN 输入框的胶囊壳同步到"包住框、与框同心"（库内唯一实现）。
            // 壳比内层 TextBox 高得多（40 vs 16），所以居中的是**壳**——
            // 把 TextBox 放到中心线上、让壳以它为中心上下各探出一截即可。
            if (_txtSn != null && !_txtSn.IsDisposed)
            {
                Kaleidoscope.UI.WinForms.KxPillInputConverter.SyncShellFor(_txtSn);
                var shell = FindSnShell();
                if (shell != null)
                {
                    // 【V2.18.58 紧凑档】库给输入框壳的视觉下限是 32px（V1.8.7，
                    // 解决"表单弹窗里输入框像一条细线"），1.25 倍缩放后实际到 40px。
                    // 但**筛选条是工具条**、不是表单：同一行里日期框是设计 30px 的紧凑档
                    // （V3.0.1 起是库 KxDateTimePicker，高度可设、随缩放变），SN 壳 40px
                    // 会高出近一倍，即便垂直居中
                    // 也一眼看出"这个框特别胖"（用户："这一行看着太不整齐"）。
                    // 故这里按"与日期框齐平"做紧凑档：壳高取 日期框高+4 与 字高+8 的较大者，
                    // 上下各留 2~4px（胶囊 1px 描边 + 2~3px 呼吸），文字绝不贴边。
                    // ⚠️ 这只压**壳**，不动内层 TextBox（文字大小/事件/输入法全不变）；
                    //   且本窗只在 LayoutFilterRow 里调，库的全局下限对其它窗体照旧生效。
                    int dtpH = (_dtpFrom != null && !_dtpFrom.IsDisposed) ? _dtpFrom.Height : 30;
                    int compactH = Math.Max(_txtSn.Font.Height + 8, dtpH + 4);
                    if (shell.Height > compactH)
                    {
                        // 壳高变小后，左右内缩量也要按新壳高重算（胶囊端头半径 = 壳高/2），
                        // 否则壳宽仍是按 40px 壳高算的"胖壳"宽度，右边会空一大截。
                        // 公式与库内 ShellInsetFor 一致：max(3, 壳高/2 + 2)。
                        int oldInset = Math.Max(3, shell.Height / 2 + 2);
                        int newInset = Math.Max(3, compactH / 2 + 2);
                        shell.Height = compactH;
                        shell.Width = _txtSn.Width + newInset * 2;
                        // 水平也要重摆：左缘让壳包住框（框左缘 - 新内缩）
                        shell.Left = _txtSn.Left - newInset;
                        // 壳收窄后右侧要重新串（上面算 x 时用的是旧宽度），这里重排后两个按钮
                        int rightEdge = shell.Left + shell.Width;
                        if (_btnQuery != null && !_btnQuery.IsDisposed)
                        {
                            _btnQuery.Left = rightEdge + GAP_GROUP;
                            if (_btnExport != null && !_btnExport.IsDisposed)
                                _btnExport.Left = _btnQuery.Right + 10;
                        }
                    }

                    int wantTop = Math.Max(availTop, centerY - shell.Height / 2);
                    if (shell.Top != wantTop) shell.Top = wantTop;
                    int tbTop = shell.Top + (shell.Height - _txtSn.Height) / 2;
                    if (_txtSn.Top != tbTop) _txtSn.Top = tbTop;
                }
            }
        }

        /// <summary>找出 SN 输入框外面的胶囊壳（KxPillInputConverter 生成，类型在库内是 internal）。</summary>
        private Control FindSnShell()
        {
            if (_filterPanel == null || _txtSn == null) return null;
            foreach (Control c in _filterPanel.Controls)
            {
                if (c.GetType().Name != "KxPillShell") continue;
                // 判据走"壳是否包住这个 TextBox"（不依赖库内字段可见性）
                if (c.Left <= _txtSn.Left && c.Right >= _txtSn.Right) return c;
            }
            return null;
        }

        /// <summary>壳比内层 TextBox 左右各多出的总宽度（用于把后续控件串在壳右缘之后）。</summary>
        private int SnShellExtraWidth()
        {
            var shell = FindSnShell();
            if (shell == null) return 0;
            return Math.Max(0, shell.Width - _txtSn.Width);
        }

        /// <summary>统一表格样式工厂（只读、整行选择、斑马纹由主题适配处理）。</summary>
        private static DataGridView MakeGrid()
        {
            return new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BorderStyle = BorderStyle.None,
                BackgroundColor = AppTheme.Surface,
                EnableHeadersVisualStyles = false,
                // 数据多时右侧必须能上下滑动：显式声明滚动条策略（默认也是 Both，
                // 但这里写明防以后有人误设 None；具体每张表再按需覆盖）
                ScrollBars = ScrollBars.Both
            };
        }

        /// <summary>建一个填充宽度的文本列（固定宽度列用 FillWeight 近似）。</summary>
        private static DataGridViewTextBoxColumn TextCol(string header, int weight)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                FillWeight = weight,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
        }

        /// <summary>按当前语言刷新界面文本（V2.15.0 国际化约定：新增界面文本一律双语）。</summary>
        private void ApplyLanguage()
        {
            Text = I18n.T("本地数据报表", "Local Data Report");
            _lblTitle.Text = I18n.T("本地数据报表", "Local Data Report");
            _btnQuery.Text = I18n.T("查询", "Query");
            _btnExport.Text = I18n.T("导出 Excel", "Export Excel");
            _btnClose.Text = I18n.T("关闭", "Close");
            // V3.0.1：库日期时间框的空值占位文案（有值时显示日期，清空/初始为空时才可见）。
            _dtpFrom.PlaceholderText = I18n.T("选择日期时间", "Select date & time");
            _dtpTo.PlaceholderText = I18n.T("选择日期时间", "Select date & time");
            _btnMin.AccessibleName = I18n.T("最小化", "Minimize");
            _btnMax.AccessibleName = I18n.T(_isMax ? "还原" : "最大化", _isMax ? "Restore" : "Maximize");
            _btnCloseBar.AccessibleName = I18n.T("关闭", "Close");
            _lblStatus.Text = I18n.T(
                "提示：选中件级行查看点位明细；双击明细行打开图片。",
                "Tip: select a piece row to see station details; double-click a station row to open its image.");
            _gridPieces.Columns[0].HeaderText = I18n.T("时间", "Time");
            _gridPieces.Columns[1].HeaderText = I18n.T("SN", "SN");
            _gridPieces.Columns[2].HeaderText = I18n.T("型号", "Model");
            _gridPieces.Columns[3].HeaderText = I18n.T("上相机", "Upper");
            _gridPieces.Columns[4].HeaderText = I18n.T("下相机", "Lower");
            _gridPieces.Columns[5].HeaderText = I18n.T("总结果", "Total");
            _gridPieces.Columns[6].HeaderText = I18n.T("点位数", "Stations");
            _gridPieces.Columns[8].HeaderText = "NG";
            _gridPieces.Columns[9].HeaderText = I18n.T("耗时(ms)", "Duration(ms)");
            _gridStations.Columns[0].HeaderText = I18n.T("相机", "Camera");
            _gridStations.Columns[1].HeaderText = I18n.T("点位", "Station");
            _gridStations.Columns[2].HeaderText = I18n.T("程序", "Program");
            _gridStations.Columns[3].HeaderText = I18n.T("结果", "Result");
            _gridStations.Columns[4].HeaderText = I18n.T("耗时(ms)", "Duration(ms)");
            _gridStations.Columns[5].HeaderText = I18n.T("图片路径", "Image path");
            _gridStations.Columns[6].HeaderText = I18n.T("时间", "Time");
            // V2.18.40：SN 占位提示按当前语言重设（句柄未创建时由 HandleCreated 事件补设）
            ApplySnCueBanner();
            // 【V2.18.59】切语言后标题文字变了（"本地数据报表" / "Local Data Report"），
            // 行高与宽度都要重新量 → 重排一次菜单栏（含高度重算）。
            LayoutTitleBar();
        }

        /// <summary>
        /// 给 SN 输入框设灰色占位提示（V2.18.40）：让操作员一眼知道"输入部分 SN 就能查"。
        /// <para>用 Win32 EM_SETCUEBANNER（WinForms TextBox 没有 PlaceholderText 属性，
        /// 那是 .NET Core 3.0+ 才有的；本项目 .NET Framework 4.7.2 只能用这个）。</para>
        /// <para>必须在句柄创建后调用：构造 ApplyLanguage 时窗口通常还没建句柄，
        /// 由 <c>_txtSn.HandleCreated</c> 事件兜底；两处都调、幂等（重复设置无副作用）。</para>
        /// <para>失败（极端系统/权限）静默忽略——占位提示只是提示，绝不影响查询功能。</para>
        /// </summary>
        private void ApplySnCueBanner()
        {
            try
            {
                if (_txtSn == null || !_txtSn.IsHandleCreated) return;
                string cue = I18n.T("输入部分 SN 即可模糊查询", "Partial SN is enough");
                SendMessageCue(_txtSn.Handle, EM_SETCUEBANNER, (IntPtr)1, cue);
            }
            catch (Exception)
            {
                // 占位提示失败不影响查询（功能本身与提示无关）
            }
        }

        /// <summary>按当前主题上色（模态期间主题不变，打开瞬间上色即可，无需订阅 ThemeChanged）。</summary>
        private void ApplyTheme()
        {
            AppTheme.ApplyTo(this);
            // 无边框窗体的 1px 外框：Padding 区域透出窗体 BackColor，用主题边框色画轮廓
            BackColor = AppTheme.Border;
            // 菜单栏是语义色（品牌蓝），递归上色会跳过语义色，这里再兜底设一次
            _titleBar.BackColor = AppTheme.PrimaryBlue;
            _lblTitle.ForeColor = Color.White;
            _btnMin.BackColor = AppTheme.PrimaryBlue;
            _btnMax.BackColor = AppTheme.PrimaryBlue;
            _btnCloseBar.BackColor = AppTheme.PrimaryBlue;
            AppTheme.ApplyGridTheme(_gridPieces);
            AppTheme.ApplyGridTheme(_gridStations);
        }

        // ==================================================================
        // 查询
        // ==================================================================

        /// <summary>
        /// 执行查询：后台线程读库 → BeginInvoke 回 UI 填表。
        /// 起止时间按"到分钟"处理（结束时间取该分钟末尾，避免选了 12:30 漏掉 12:30:15 的记录）。
        /// </summary>
        private void DoQuery()
        {
            if (_report == null || !_report.IsReady)
            {
                _lastCapped = false;
                _lblStatus.Text = I18n.T("本地数据报表未启用或数据库不可用（见 report 配置与 Logs 日志）。",
                    "Report is disabled or the database is unavailable (see report config and logs).");
                _pieces = new List<PieceReportRow>();
                _stations = new List<StationReportRow>();
                FillPieceGrid();
                FillStationGrid();
                return;
            }

            // 【V3.0.1】库控件 Value 是 DateTime?（null = 显示占位文案）。
            // 本窗构造末尾一定赋了初值，这里仍按"可空"兜底：配置/界面被手工清空时
            // 退回默认范围（近 24 小时），绝不让查询因空值崩掉。
            DateTime from = _dtpFrom.Value ?? DateTime.Today.AddDays(-1);
            DateTime to = (_dtpTo.Value ?? DateTime.Now).AddMinutes(1).AddMilliseconds(-1);
            string kw = _txtSn.Text;
            int seq = ++_querySeq;
            int maxRows = _report.MaxRows;   // 显示上限唯一来源（report.maxRows，已归一化）
            _lblStatus.Text = I18n.T("查询中…", "Querying...");
            _btnQuery.Enabled = false;

            // UI 线程禁止同步查库：Task.Run 后台读，完成后回 UI 线程（项目红线）。
            Task.Run(() =>
            {
                List<PieceReportRow> rows;
                try
                {
                    rows = _report.QueryPieces(from, to, kw, maxRows);
                }
                catch (Exception ex)
                {
                    rows = null;
                    LogHelper.Warn("报表查询失败：" + ex.Message);
                }
                // V3.0.10：DoQuery 现在只会在句柄就绪后发起（Shown 首次/用户点查询）；
                // 后台完成时窗口还在就回填（并恢复查询按钮），窗口已销毁才放弃——
                // 绝不因"句柄一时未建"丢掉结果与按钮恢复（旧代码 → 查询按钮永久灰）。
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || seq != _querySeq) return;   // 只认最新一次查询
                        _btnQuery.Enabled = true;
                        if (rows == null)
                        {
                            _lastCapped = false;
                            _lblStatus.Text = I18n.T("查询失败（详见日志）。", "Query failed (see logs).");
                            return;
                        }
                        _pieces = rows;
                        // 达到上限 = 库里可能还有更早的件没显示（SQL 只取前 N 条，无法知道确切总数）。
                        // 不能只按"count == max"就断言还有更多，但必须按"可能还有"提示，宁可多提示一次。
                        _lastCapped = rows.Count >= maxRows;
                        FillPieceGrid();
                        // 有结果自动选中第一行，立刻带出点位明细（少一次点击）
                        if (_gridPieces.Rows.Count > 0)
                            _gridPieces.Rows[0].Selected = true;
                        if (_gridPieces.Rows.Count == 0)
                            FillStationGrid();
                        _lblStatus.Text = rows.Count == 0
                            // V2.18.40：0 件时明确提示"SN 可以只输一部分"——很多现场以为必须输
                            // 完整条码，输半截查不到就误判"报表坏了/不支持模糊查询"。
                            ? string.Format(
                                I18n.T("共 0 件（没有匹配记录：请检查时间范围；SN 支持输入部分关键词模糊查询）；库：{0}",
                                    "0 piece(s) matched (check the time range; partial SN keywords are supported); db: {0}"),
                                _report.DbFilePath)
                            : _lastCapped
                                ? string.Format(
                                    I18n.T("共 {0} 件（已达显示上限，请缩小时间范围或按 SN 查询）；库：{1}",
                                        "Total {0} piece(s) (display limit reached; narrow the time range or search by SN); db: {1}"),
                                    rows.Count, _report.DbFilePath)
                                : string.Format(
                                    I18n.T("共 {0} 件；库：{1}", "Total {0} piece(s); db: {1}"),
                                    rows.Count, _report.DbFilePath);
                    }));
                }
                catch (Exception) { /* 窗口已关闭：忽略 */ }
            });
        }

        /// <summary>把件级列表填进表格（结果列用文字，颜色用语义色：OK 绿 / NG 红）。</summary>
        private void FillPieceGrid()
        {
            _gridPieces.Rows.Clear();
            foreach (var p in _pieces)
            {
                int idx = _gridPieces.Rows.Add(
                    p.StartedAt, p.Sn, p.Model,
                    ResultText(p.UpperResult), ResultText(p.LowerResult), ResultText(p.TotalResult),
                    p.StationCount, p.OkCount, p.NgCount, p.DurationMs);
                ColorizeResultCell(_gridPieces.Rows[idx].Cells[3], p.UpperResult);
                ColorizeResultCell(_gridPieces.Rows[idx].Cells[4], p.LowerResult);
                ColorizeResultCell(_gridPieces.Rows[idx].Cells[5], p.TotalResult);
            }
            if (_pieces.Count == 0) FillStationGrid();
        }

        /// <summary>把点位明细填进表格（选中件变化时调用；结果列同样 OK 绿 / NG 红）。</summary>
        private void FillStationGrid()
        {
            _gridStations.Rows.Clear();
            foreach (var st in _stations)
            {
                int idx = _gridStations.Rows.Add(
                    st.CameraName, st.StationNo,
                    st.ProgramNo >= 0 ? "P" + st.ProgramNo.ToString("D3") : I18n.T("不切换", "No change"),
                    ResultText(st.Result), st.DurationMs,
                    st.ImagePath, st.CreatedAt);
                ColorizeResultCell(_gridStations.Rows[idx].Cells[3], st.Result);
            }
        }

        /// <summary>结果编码 → 显示文字（0=无/未出、1=OK、2=NG，与 PLC/MES 编码一致）。</summary>
        private static string ResultText(int code)
        {
            if (code == 1) return "OK";
            if (code == 2) return "NG";
            return "-";
        }

        /// <summary>结果单元格语义色：1=绿、2=红、其他=默认前景（现场 OK 绿 / NG 红约定，V2.16.2 语义色保留）。</summary>
        private static void ColorizeResultCell(DataGridViewCell cell, int code)
        {
            if (cell == null) return;
            if (code == 1) cell.Style.ForeColor = Color.FromArgb(39, 174, 96);
            else if (code == 2) cell.Style.ForeColor = Color.FromArgb(231, 76, 60);
        }

        /// <summary>选中件级行 → 后台查该件的点位明细 → 回 UI 填表。</summary>
        private void OnPieceSelectionChanged()
        {
            if (_gridPieces.SelectedRows.Count == 0) return;
            int rowIndex = _gridPieces.SelectedRows[0].Index;
            if (rowIndex < 0 || rowIndex >= _pieces.Count) return;
            long pieceId = _pieces[rowIndex].Id;
            int seq = _querySeq;

            Task.Run(() =>
            {
                List<StationReportRow> rows;
                try { rows = _report.QueryStations(pieceId); }
                catch (Exception ex)
                {
                    rows = new List<StationReportRow>();
                    LogHelper.Warn("报表点位明细查询失败：" + ex.Message);
                }
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed || seq != _querySeq) return;   // 期间换了查询：丢弃旧明细
                        // 还要校验"当前选中的仍是这一件"：连点多行时后台查询先后不定，
                        // 慢的那次回来不能把新选中行的明细覆盖掉（现场最容易看错数据的地方）。
                        if (_gridPieces.SelectedRows.Count == 0) return;
                        int now = _gridPieces.SelectedRows[0].Index;
                        if (now < 0 || now >= _pieces.Count || _pieces[now].Id != pieceId) return;
                        _stations = rows ?? new List<StationReportRow>();
                        FillStationGrid();
                    }));
                }
                catch (Exception) { /* 窗口已关闭：忽略 */ }
            });
        }

        // ==================================================================
        // 导出 Excel / 打开图片
        // ==================================================================

        /// <summary>
        /// 导出当前查询结果成 Excel 工作簿（.xlsx，两张表：件级 + 点位明细）。
        /// V2.18.3 按用户要求由 CSV 改为真正的 Excel 文件（带表头加粗/灰底/冻结首行/列宽），
        /// 生成器用零依赖的 <see cref="SimpleXlsxWriter"/>（纯 OOXML + System.IO.Compression）。
        /// 只导出"当前查询条件命中的件"及其明细——所见即所得，避免误导出全库。
        /// </summary>
        private void DoExport()
        {
            if (_pieces == null || _pieces.Count == 0)
            {
                MessageBox.Show(this, I18n.T("当前没有可导出的数据，请先查询。", "No data to export. Please query first."),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (_report == null || !_report.IsReady) return;

            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = I18n.T("Excel 工作簿 (*.xlsx)|*.xlsx", "Excel workbook (*.xlsx)|*.xlsx");
                dlg.FileName = I18n.T("IrisVision检测报表_", "IrisVision_Report_")
                               + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".xlsx";
                dlg.OverwritePrompt = true;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string path = dlg.FileName;
                var pieces = _pieces.ToList();
                _lblStatus.Text = I18n.T("正在导出…", "Exporting...");
                _btnExport.Enabled = false;

                // 后台导出（明细可能上千行，别卡 UI）；完成后提示路径。
                Task.Run(() =>
                {
                    string err = null;
                    try
                    {
                        // 先把"件级行 + 该件全部点位明细"整理成两张表的数据（查询也在后台线程做，
                        // 每件一次短连接；件数上限 = report.maxRows，最坏几万次查询，只在导出时发生，可接受）。
                        var pieceRows = new List<object[]>();
                        var stationRows = new List<object[]>();
                        foreach (var p in pieces)
                        {
                            pieceRows.Add(new object[]
                            {
                                p.StartedAt, p.FinishedAt, p.Sn, p.Model,
                                ResultText(p.UpperResult), ResultText(p.LowerResult), ResultText(p.TotalResult),
                                p.StationCount, p.OkCount, p.NgCount, p.DurationMs
                            });

                            List<StationReportRow> details;
                            try { details = _report.QueryStations(p.Id); }
                            catch (Exception ex)
                            {
                                details = new List<StationReportRow>();
                                LogHelper.Warn("导出：查询点位明细失败（件 " + p.Sn + "）：" + ex.Message);
                            }
                            foreach (var st in details)
                            {
                                stationRows.Add(new object[]
                                {
                                    p.StartedAt, p.Sn, st.CameraName, st.StationNo,
                                    st.ProgramNo >= 0 ? "P" + st.ProgramNo.ToString("D3") : "",
                                    ResultText(st.Result), st.DurationMs, st.ImagePath, st.CreatedAt
                                });
                            }
                        }

                        var sheets = new List<XlsxSheet>
                        {
                            new XlsxSheet
                            {
                                Name = I18n.T("件级", "Pieces"),
                                Headers = new[]
                                {
                                    I18n.T("开始时间", "Started"), I18n.T("完成时间", "Finished"),
                                    "SN", I18n.T("型号", "Model"),
                                    I18n.T("上相机", "Upper"), I18n.T("下相机", "Lower"),
                                    I18n.T("总结果", "Total"), I18n.T("点位数", "Stations"),
                                    "OK", "NG", I18n.T("耗时(ms)", "Duration(ms)")
                                },
                                Rows = pieceRows,
                                ColumnWidths = new[] { 21, 21, 22, 10, 9, 9, 9, 8, 7, 7, 10 }
                            },
                            new XlsxSheet
                            {
                                Name = I18n.T("点位明细", "Stations"),
                                Headers = new[]
                                {
                                    I18n.T("件开始时间", "PieceStarted"), "SN",
                                    I18n.T("相机", "Camera"), I18n.T("点位", "Station"),
                                    I18n.T("程序", "Program"), I18n.T("结果", "Result"),
                                    I18n.T("耗时(ms)", "Duration(ms)"), I18n.T("图片路径", "Image path"),
                                    I18n.T("时间", "Time")
                                },
                                Rows = stationRows,
                                ColumnWidths = new[] { 21, 22, 12, 8, 8, 9, 10, 55, 21 }
                            }
                        };
                        SimpleXlsxWriter.Write(path, sheets);
                    }
                    catch (Exception ex)
                    {
                        err = ex.Message;
                        LogHelper.Warn("报表导出失败：" + ex.Message);
                    }
                    if (IsDisposed || !IsHandleCreated) return;
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (IsDisposed) return;
                            _btnExport.Enabled = true;
                            if (err != null)
                            {
                                _lblStatus.Text = I18n.T("导出失败：", "Export failed: ") + err;
                                MessageBox.Show(this, I18n.T("导出失败：", "Export failed: ") + err,
                                    Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                            else
                            {
                                // 导出"所见即所得"：就是当前表格里的这批件。达到显示上限时必须说清
                                // "仅导出当前 N 件"，否则现场会误以为 Excel 里有全部历史数据。
                                string doneMsg = _lastCapped
                                    ? string.Format(
                                        I18n.T("导出完成（仅当前 {0} 件，已达显示上限）：{1}",
                                            "Export finished (only the current {0} piece(s); display limit reached): {1}"),
                                        pieces.Count, path)
                                    : I18n.T("导出完成：", "Export finished: ") + path;
                                _lblStatus.Text = _lastCapped
                                    ? string.Format(I18n.T("已导出当前 {0} 件（已达显示上限）：{1}",
                                        "Exported current {0} piece(s) (display limit reached): {1}"), pieces.Count, path)
                                    : I18n.T("已导出：", "Exported: ") + path;
                                MessageBox.Show(this, doneMsg, Text,
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }));
                    }
                    catch (Exception) { }
                });
            }
        }

        /// <summary>双击点位明细行：用系统默认程序打开归档图片（文件不存在则提示，绝不抛异常）。</summary>
        private void OnStationDoubleClick(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _stations.Count) return;
            string path = _stations[rowIndex].ImagePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                _lblStatus.Text = I18n.T("该点位没有归档图片（取图失败或已被清理）。", "No archived image for this station.");
                return;
            }
            try
            {
                if (!File.Exists(path))
                {
                    _lblStatus.Text = I18n.T("图片不存在（可能已被存图清理删除）：", "Image not found (may be cleaned up): ") + path;
                    return;
                }
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex)
            {
                _lblStatus.Text = I18n.T("打开图片失败：", "Open image failed: ") + ex.Message;
            }
        }

        /// <summary>释放菜单栏图标位图（Icon 本身是 AppIcon 的进程缓存单例，不能释放）。</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _titleIconImage?.Dispose(); }
                catch (Exception) { }
                _titleIconImage = null;
            }
            base.Dispose(disposing);
        }

        /// <summary>
        /// 菜单栏自绘按钮（V2.18.3）：画"最小化 / 最大化 / 还原 / 关闭"符号，
        /// 悬停变亮、按下更深；关闭按钮悬停变红（与 Windows 标题栏一致的视觉反馈）。
        /// 用 Control 自绘而不是贴字符图标，避免依赖系统字体（工控机字体缺字会显示方块）。
        /// </summary>
        private sealed class TitleBarButton : Button
        {
            public enum Glyph { Minimize, Maximize, Restore, Close }

            /// <summary>当前画的符号（最大化/还原状态切换时由外部改并 Invalidate）。</summary>
            public Glyph Kind { get; set; }

            /// <summary>悬停背景色（关闭按钮用红色，其余用亮一档的蓝）。</summary>
            public Color HoverBackColor { get; set; } = Color.FromArgb(72, 172, 232);

            /// <summary>按下背景色。</summary>
            public Color PressBackColor { get; set; } = Color.FromArgb(40, 132, 190);

            /// <summary>符号颜色（白）。</summary>
            public Color GlyphColor { get; set; } = Color.White;

            private bool _hover;
            private bool _pressed;

            public TitleBarButton()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                         | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                TabStop = false;
                Cursor = Cursors.Hand;
                BackColor = AppTheme.PrimaryBlue;
            }

            protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
                base.OnMouseDown(e);
            }
            protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                Color back = _pressed ? PressBackColor : (_hover ? HoverBackColor : BackColor);
                using (var b = new SolidBrush(back)) g.FillRectangle(b, ClientRectangle);

                int cx = ClientSize.Width / 2;
                int cy = ClientSize.Height / 2;
                using (var pen = new Pen(GlyphColor, 1.5f))
                {
                    switch (Kind)
                    {
                        case Glyph.Minimize:
                            g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                            break;
                        case Glyph.Maximize:
                            g.DrawRectangle(pen, cx - 5, cy - 5, 10, 10);
                            break;
                        case Glyph.Restore:
                            // 两个错开的方框：前框实线、后框只画露出的三条边（Windows 还原图标样子）
                            g.DrawRectangle(pen, cx - 4, cy - 4, 8, 8);
                            g.DrawLine(pen, cx - 2, cy - 4, cx - 2, cy - 7);
                            g.DrawLine(pen, cx - 2, cy - 7, cx + 6, cy - 7);
                            g.DrawLine(pen, cx + 6, cy - 7, cx + 6, cy + 1);
                            break;
                        case Glyph.Close:
                            g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                            g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
                            break;
                    }
                }
            }
        }
    }
}
