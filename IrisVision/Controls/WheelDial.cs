// =========================================================================
// WheelDial：双环"光环转盘"选择控件（V2.18.37 新增；V2.18.38 改白色 + 真惯性；
//            V2.18.40 转盘实底 + 圆外透明 + 背景毛玻璃）
//
// 【干什么】
//   一个自绘的圆形转盘：外环 + 内环各是一组可选值（本工程里外环=点位号、
//   内环=程序号），顶部固定指针，旋转环让目标刻度对准指针即为选中；
//   中心圆实时显示当前组合（大数字 + 相机名/程序号摘要）。
//
//        ┌────────────────────────────────┐
//        │              ▼ 指针             │
//        │        ╭────────────────╮       │
//        │       ╱   外环·点位号    ╲      │
//        │      │   ╭────────────╮  │     │
//        │      │   │ 内环·程序号 │  │     │
//        │      │   │ ┌────────┐ │  │     │
//        │      │   │ │  10    │ │  │     │
//        │      │   │ │ 上相机  │ │  │     │
//        │      │   │ └────────┘ │  │     │
//        │      │   ╰────────────╯  │     │
//        │       ╲                 ╱      │
//        │        ╰────────────────╯       │
//        └────────────────────────────────┘
//
// 【为什么不用 ListBox / ComboBox / NumericUpDown】
//   用户明确要求"不要中规中矩的弹窗，要转盘、要动画、要炫酷"——原生列表控件
//   做不出旋转吸附/发光/脉冲这些效果，也没法把"点位号 + 程序号"两个维度
//   同时摆在一眼能看清的位置。自绘转盘两者都能做到。
//
// 【交互】
//   - 在环上按住拖动  → 环跟随鼠标旋转（松手带**真实惯性**：按角速度自由滑行、
//                        摩擦减速，慢下来后才吸附到最近刻度）
//   - 滚轮            → 旋转鼠标下的环（在外环上滚 = 转点位，在内环上滚 = 转程序）
//   - 单击某个刻度    → 平滑转到该刻度（拖动超过 4px 视为拖动、不触发）
//   - ←/→ 转外环，↑/↓ 转内环（控件需要先获得焦点，窗体里会 Focus）
//
// 【物理模型（V2.18.38 定稿，改手感先读）】
//   松手后的运动分**两段**，不再"一松手就交给弹簧"：
//   ① 惯性段：Angle += v·dt，速度按指数摩擦衰减 v *= exp(-k·dt)（k≈2.3，
//      甩一下约 1~2 圈后降到阈值）。这段里目标刻度**不参与**，所以不会被
//      弹簧"急刹"（旧实现松手瞬间阻尼项 −2ωv 巨大，手感像撞墙）；
//   ② 吸附段：|v| < 35°/s 时结束惯性，取最近刻度当弹簧目标，临界阻尼 ω=16
//      吸到位（约 0.2s），保留最后一点"咔哒"手感。
//   拖动期间实时更新 Index（中心数字跟着变），惯性段同样实时更新。
//
// 【绘制红线（改之前先读）】
//   ① 双缓冲 + AllPaintingInWmPaint：转盘每帧重绘，不能闪；
//   ② 控件套**圆形 Region**（V2.18.40 定稿）：圆内是实底盘面，圆外四角不绘制、
//      透出窗体空白（V2.18.40 起窗体空白是**毛玻璃模糊背景**，见 PointWheelForm）。
//      Region 是 1-bit 硬裁剪，圆边缘会有 1px 台阶，但这是"转盘实底 + 四角透明"
//      不引入透明子控件（60fps 每帧父窗体重绘）的唯一低成本做法；
//      V2.18.38 窗体圆 Region 同样是这个观感，实拍可接受；
//   ③ 字体在构造时创建、Dispose 时释放——每帧 new Font 会拖慢 60fps 动画；
//   ④ 密集环（程序号 129 项）只画主刻度 + 当前项：每项都画会糊成一圈灰饼。
//      由宿主动态设 MajorEvery（每 N 项一根主刻度），当前项永远单独高亮；
//   ⑤ **背景 = 本控件自己铺实底圆盘（V2.18.40，用户明确要求"转盘本身不要透明"）**：
//      `g.Clear(BackColor)` 填满 Region 圆内，再画一圈细边；**不要再接宿主的截屏
//      快照**（V2.18.39 的 Backdrop 已删除）——透明只保留在圆外四角；
//   ⑥ 每帧的 Pen/Brush 按"语义档"复用（当前项/主刻度/暗刻度各一支），
//      不要在每个刻度循环里 new（129 项 × 60fps 会把 GDI+ 压满）；
//   ⑦ **刻度数字常显**（V2.18.38 用户反馈"转起来数字刻度就没了"）：普通环
//      按项数分档画数字（ResolveTextRange：≤24 项→±4、≤40 项→±3、其余→±2），
//      21 项点位环给 9 个数字（覆盖 144°、间隔 18°）；转动过程中数字始终在
//      环上滚动，不许为了省绘制把文字裁掉。
//
// 【动画】
//   - 开场：整盘从 0.86 倍展开到 1.0（EaseOutBack 带一点回弹，像"弹出来"）；
//   - 惯性 + 吸附：见上面【物理模型】；
//   - 光晕：中心一圈品牌蓝光晕缓慢呼吸（1.3 rad/s），让界面"活着"；
//   - 脉冲：中心大数字在选中项变化时放大到 1.16 再回落（弹一下，提示"换值了"）；
//   - 确认：宿主点【确定】时调 PlayConfirmPulse()，一圈光环从中心扩散到边缘。
//
// 【线程】UI 线程构造与使用；动画 Timer 在控件内部自管，Dispose 时停止并释放。
// =========================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Controls
{
    /// <summary>转盘上的一个刻度项（一个可选值）。</summary>
    public sealed class WheelDialItem
    {
        /// <summary>主文字（点位号 "10"、程序号 "8"、不切换 "—"）。</summary>
        public string Text = "";

        /// <summary>业务值（点位号 1~9999 / 程序号 -1~127，-1=不切换）。</summary>
        public int Value;

        /// <summary>次要项（如【不切换】）：绘制时用暗色，不参与强调。</summary>
        public bool Special;
    }

    /// <summary>转盘的一个环（一组候选值 + 旋转/动画状态）。</summary>
    public sealed class WheelDialRing
    {
        /// <summary>环标题（中心圆上方的小字，如"点位"/"程序"）。</summary>
        public string Caption = "";

        /// <summary>候选值列表（顺序即刻度顺序）。</summary>
        public List<WheelDialItem> Items = new List<WheelDialItem>();

        /// <summary>当前选中项索引。</summary>
        public int Index;

        /// <summary>当前旋转角（度）。0 = 当前项正对顶部指针。</summary>
        public float Angle;

        /// <summary>弹簧目标角（度）。</summary>
        public float Target;

        /// <summary>弹簧角速度（度/秒）。</summary>
        public float Velocity;

        /// <summary>环的外半径（px，由控件按尺寸算）。</summary>
        public float OuterRadius;

        /// <summary>环的内半径（px，由控件按尺寸算）。</summary>
        public float InnerRadius;

        /// <summary>环的主题色（选中刻度 / 高亮弧 / 指针）。</summary>
        public Color Accent = Color.FromArgb(91, 192, 255);

        /// <summary>
        /// 每 N 项画一根"主刻度"并带文字（1=每项都画）。
        /// <para>程序号 129 项时设 8：只画 0/8/16…/120 十六根主刻度，
        /// 否则 129 根 1px 线在环上会连成一片灰饼、文字也全糊。</para>
        /// </summary>
        public int MajorEvery = 1;

        /// <summary>是否正在被拖动（拖动期间不跑弹簧，避免和鼠标抢角度）。</summary>
        public bool Dragging;

        /// <summary>
        /// 是否处于"松手惯性滑行"段（V2.18.38）。
        /// <para>true 时环按 <see cref="Velocity"/> 自由旋转、只受摩擦减速；
        /// 速度降到阈值后由控件自动切回弹簧吸附段。拖动/吸附期间均为 false。</para>
        /// </summary>
        public bool Inertia;

        /// <summary>每项占的角度（360 / 项数）。</summary>
        public float Step
        {
            get { return Items.Count <= 0 ? 30f : 360f / Items.Count; }
        }

        /// <summary>当前项（空列表返回 null）。</summary>
        public WheelDialItem Current
        {
            get
            {
                if (Items.Count == 0) return null;
                int i = ((Index % Items.Count) + Items.Count) % Items.Count;
                return Items[i];
            }
        }
    }

    /// <summary>转盘选中项变化的事件参数。</summary>
    public sealed class WheelDialEventArgs : EventArgs
    {
        /// <summary>发生变化的环（外环或内环）。</summary>
        public WheelDialRing Ring { get; private set; }

        public WheelDialEventArgs(WheelDialRing ring)
        {
            Ring = ring;
        }
    }

    /// <summary>
    /// 双环"光环转盘"选择控件（V2.18.37）。交互/绘制/动画口径见文件头注释。
    /// </summary>
    public sealed class WheelDial : Control
    {
        // ── 环 ──
        private readonly WheelDialRing _outer = new WheelDialRing();
        private readonly WheelDialRing _inner = new WheelDialRing();

        // ── 交互状态 ──
        private WheelDialRing _dragRing;
        private float _lastMouseAngle;
        private Point _dragStartPoint;
        private bool _dragMoved;
        private int _lastMoveTick;
        private float _dragVelocity;          // 度/秒（松手时交给弹簧形成惯性）

        // ── 动画状态 ──
        private readonly Timer _animTimer;
        private float _glowPhase;
        private float _openProgress = 1f;     // 构造时=1（不播），宿主 Shown 时 BeginIntro 重置
        private float _pulseScale = 1f;
        private float _confirmPhase = -1f;    // <0 = 未在播确认脉冲

        // ── 字体（构造时建、Dispose 释放：每帧 new Font 会拖慢动画） ──
        private readonly Font _fontTick;
        private readonly Font _fontTickDense;      // 密集环主刻度小一号（129 项程序号用）
        private readonly Font _fontTickCurrent;
        private readonly Font _fontCenterBig;
        private readonly Font _fontCenterBig4;
        private readonly Font _fontCenterSmall;
        private readonly Font _fontCenterTag;

        // 文字对齐格式复用（每帧 new StringFormat 会给 60fps 动画制造无谓的 GC 压力）
        private readonly StringFormat _sfCenter;

        // ── 固定品牌色（V2.18.38 起白色浅色风：外环品牌蓝、内环青绿） ──
        private static readonly Color ColOuterAccent = Color.FromArgb(52, 152, 219);    // 品牌蓝（点位）
        private static readonly Color ColInnerAccent = Color.FromArgb(22, 160, 133);    // 青绿（程序）

        // ── 主题调色板（V2.18.39 引入，V2.18.40 加盘底色）──
        // 表盘底色/刻度/中心文字按深浅主题给两套配色。浅色分支的数值与
        // V2.18.38 白色底**逐项一致**（浅色下观感零变化），深色分支换成
        // 深色盘底 + 浅色刻度（深灰刻度在深底上会完全看不清）。
        // 构造时按 AppTheme.IsDark 一次性定值。
        private readonly Color _colDiscFill;        // 圆盘实底（V2.18.40）
        private readonly Color _colDiscEdge;        // 圆盘外沿细边（V2.18.40）
        private readonly Color _colCenterText;      // 中心大数字
        private readonly Color _colCenterSub;       // 中心副标题（相机 · 程序）
        private readonly Color _colCenterTag;       // 中心上标签（"点位"）
        private readonly Color _colBandOuter;       // 外环环带底（半透明）
        private readonly Color _colBandInner;       // 内环环带底（半透明）
        private readonly int _alphaRingEdgeOuter;   // 外环内外沿细线 alpha
        private readonly int _alphaRingEdgeInner;   // 内环内外沿细线 alpha
        private readonly int _alphaMajor;           // 主刻度线 alpha
        private readonly int _alphaMinorOuter;      // 外环普通刻度 alpha
        private readonly int _alphaMinorInner;      // 内环普通刻度 alpha
        private readonly Color _colTickNear;        // 邻近刻度文字
        private readonly Color _colTickDense;       // 密集环主刻度文字
        private readonly Color _colTickSpecial;     // 【不切换】等特殊项文字
        private readonly Color _colCenterGlass;     // 中心玻璃圆：圆心色
        private readonly Color _colCenterGlassEdge; // 中心玻璃圆：边缘色

        /// <summary>中心大数字下方的副标题（如"上相机 · P008"），由宿主窗体随选择更新。</summary>
        private string _centerSubText = "";
        public string CenterSubText
        {
            get { return _centerSubText; }
            set
            {
                string v = value ?? "";
                if (v == _centerSubText) return;
                _centerSubText = v;
                Invalidate();
            }
        }

        /// <summary>
        /// 中心圆是否处于"手输编辑"态：true 时控件不画中心大数字（宿主在中心
        /// 叠一个 TextBox 让用户直接输入新点位号）。
        /// </summary>
        private bool _centerEditing;
        public bool CenterEditing
        {
            get { return _centerEditing; }
            set
            {
                if (_centerEditing == value) return;
                _centerEditing = value;
                Invalidate();
            }
        }

        /// <summary>
        /// 中心圆的矩形（控件坐标，未含开场缩放）。宿主用它把输入框摆到正中间。
        /// </summary>
        public Rectangle CenterCircleBounds
        {
            get
            {
                float cx = Width / 2f;
                float cy = Height / 2f;
                float r = _inner.InnerRadius - 6f;
                if (r < 10f) r = 10f;
                return Rectangle.Round(new RectangleF(cx - r, cy - r, r * 2f, r * 2f));
            }
        }

        /// <summary>外环（本工程=点位号）。</summary>
        public WheelDialRing OuterRing
        {
            get { return _outer; }
        }

        /// <summary>内环（本工程=程序号）。</summary>
        public WheelDialRing InnerRing
        {
            get { return _inner; }
        }

        /// <summary>选中项变化（拖动 / 滚轮 / 键盘 / 单击刻度都会触发）。</summary>
        public event EventHandler<WheelDialEventArgs> SelectionChanged;

        /// <summary>构造：自绘 + 双缓冲，并启动 60fps 动画定时器。</summary>
        public WheelDial()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            SetStyle(ControlStyles.Selectable, true);

            // 主题调色板（V2.18.39 引入，V2.18.40 加盘底色）：
            // 转盘自己铺实底圆盘（用户要求"转盘本身不要透明"），圆外四角由
            // 圆形 Region 裁掉（透出窗体空白）。浅色分支与 V2.18.38 白色底逐项一致。
            if (AppTheme.IsDark)
            {
                _colDiscFill = Color.FromArgb(32, 40, 52);
                _colDiscEdge = Color.FromArgb(56, 68, 84);
                _colCenterText = Color.FromArgb(240, 244, 247);
                _colCenterSub = Color.FromArgb(170, 188, 204);
                _colCenterTag = Color.FromArgb(148, 166, 184);
                _colBandOuter = Color.FromArgb(34, ColOuterAccent);
                _colBandInner = Color.FromArgb(32, ColInnerAccent);
                _alphaRingEdgeOuter = 96;
                _alphaRingEdgeInner = 88;
                _alphaMajor = 205;
                _alphaMinorOuter = 150;
                _alphaMinorInner = 130;
                _colTickNear = Color.FromArgb(232, 206, 220, 236);
                _colTickDense = Color.FromArgb(196, 176, 196, 214);
                _colTickSpecial = Color.FromArgb(168, 150, 170, 192);
                _colCenterGlass = Color.FromArgb(40, 50, 66);
                _colCenterGlassEdge = Color.FromArgb(30, 38, 52);
            }
            else
            {
                _colDiscFill = Color.White;
                _colDiscEdge = Color.FromArgb(226, 236, 246);
                _colCenterText = Color.FromArgb(31, 45, 61);
                _colCenterSub = Color.FromArgb(118, 135, 155);
                _colCenterTag = Color.FromArgb(142, 158, 176);
                _colBandOuter = Color.FromArgb(20, ColOuterAccent);
                _colBandInner = Color.FromArgb(18, ColInnerAccent);
                _alphaRingEdgeOuter = 58;
                _alphaRingEdgeInner = 52;
                _alphaMajor = 150;
                _alphaMinorOuter = 105;
                _alphaMinorInner = 85;
                _colTickNear = Color.FromArgb(205, 74, 96, 118);
                _colTickDense = Color.FromArgb(170, 88, 108, 130);
                _colTickSpecial = Color.FromArgb(150, 128, 142, 158);
                _colCenterGlass = Color.White;
                _colCenterGlassEdge = Color.FromArgb(235, 244, 251);
            }

            // 盘底色定值后才能设（SetStyle 之后设 BackColor 不会清掉双缓冲样式）
            BackColor = _colDiscFill;

            _outer.Caption = "点位";
            _outer.Accent = ColOuterAccent;
            _inner.Caption = "程序";
            _inner.Accent = ColInnerAccent;

            _fontTick = new Font("Microsoft YaHei", 9f);
            _fontTickDense = new Font("Microsoft YaHei", 7.5f);
            _fontTickCurrent = new Font("Microsoft YaHei", 11f, FontStyle.Bold);
            _fontCenterBig = new Font("Microsoft YaHei", 28f, FontStyle.Bold);
            _fontCenterBig4 = new Font("Microsoft YaHei", 23f, FontStyle.Bold);
            _fontCenterSmall = new Font("Microsoft YaHei", 9f);
            _fontCenterTag = new Font("Microsoft YaHei", 8.5f);

            _sfCenter = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            _animTimer = new Timer();
            _animTimer.Interval = 16;            // ≈60fps
            _animTimer.Tick += OnAnimTick;
            _animTimer.Start();
        }

        // ────────────────────────────────────────────────────────────────────
        // 对外接口
        // ────────────────────────────────────────────────────────────────────

        /// <summary>宿主窗体显示时调用：重置开场展开进度（否则构造到 Show 之间的时间会把动画跑完）。</summary>
        public void BeginIntro()
        {
            _openProgress = 0f;
            Invalidate();
        }

        /// <summary>宿主点【确定】时调用：播一圈从中心扩散到边缘的光环（约 0.35s）。</summary>
        public void PlayConfirmPulse()
        {
            _confirmPhase = 0f;
            Invalidate();
        }

        /// <summary>
        /// 重建外环候选（切换相机时调用），并直接定位到 <paramref name="selectIndex"/>。
        /// <para><b>为什么不带动画</b>：新候选的刻度顺序和旧候选完全不同，保留旧角度
        /// 会指向一个毫无意义的位置；切换相机时"先乱转再归位"比"直接换好"更晕。</para>
        /// </summary>
        public void SetOuterItems(List<WheelDialItem> items, int selectIndex)
        {
            SetRingItems(_outer, items, selectIndex);
        }

        /// <summary>重建内环候选（程序号），并直接定位到 <paramref name="selectIndex"/>。</summary>
        public void SetInnerItems(List<WheelDialItem> items, int selectIndex)
        {
            SetRingItems(_inner, items, selectIndex);
        }

        /// <summary>
        /// 平滑转到某个索引（点击刻度 / 键盘 / 宿主联动都走这里）。
        /// <para>目标角会先归一到"离当前角最近的等价角"，避免从 0 转到 350° 时绕一大圈。</para>
        /// </summary>
        public void SetRingIndex(WheelDialRing ring, int index, bool animate)
        {
            if (ring == null || ring.Items.Count == 0) return;
            index = ((index % ring.Items.Count) + ring.Items.Count) % ring.Items.Count;

            float target = -index * ring.Step;
            target = NormalizeNear(target, ring.Angle);

            bool changed = ring.Index != index;
            ring.Index = index;
            ring.Target = target;
            ring.Velocity = 0;
            ring.Inertia = false;
            if (!animate)
            {
                ring.Angle = target;
            }
            if (changed) RaiseSelectionChanged(ring);
            Invalidate();
        }

        /// <summary>
        /// 宿主转发滚轮事件（窗体级 MouseWheel 用）：按鼠标位置决定转哪个环。
        /// <paramref name="clientPoint"/> 是**本控件**坐标；不在环上时默认转外环。
        /// </summary>
        public void ScrollAt(int delta, Point clientPoint)
        {
            WheelDialRing ring = HitRing(clientPoint) ?? _outer;
            if (ring.Items.Count == 0) return;

            int dir = delta > 0 ? -1 : 1;
            SetRingIndex(ring, ring.Index + dir, true);
        }

        // ────────────────────────────────────────────────────────────────────
        // 数据/尺寸
        // ────────────────────────────────────────────────────────────────────

        private void SetRingItems(WheelDialRing ring, List<WheelDialItem> items, int selectIndex)
        {
            ring.Items = items ?? new List<WheelDialItem>();
            if (ring.Items.Count == 0)
            {
                ring.Index = 0;
                ring.Angle = 0;
                ring.Target = 0;
                ring.Velocity = 0;
                ring.Inertia = false;
                Invalidate();
                return;
            }

            int idx = Math.Max(0, Math.Min(ring.Items.Count - 1, selectIndex));
            ring.Index = idx;
            ring.Angle = -idx * ring.Step;
            ring.Target = ring.Angle;
            ring.Velocity = 0;
            ring.Inertia = false;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyCircleRegion();
            UpdateRadii();
        }

        /// <summary>
        /// 把控件裁成圆（V2.18.40）：圆内是实底盘面，圆外四角不绘制、
        /// 透出窗体空白（截屏假透明）。尺寸变化时重建 Region 并释放旧的。
        /// <para>为什么用 Region 而不是透明子控件：本控件每帧重绘（60fps 动画），
        /// 透明子控件会强制父窗体每帧重绘整块背景；Region 是 1-bit 硬裁剪、
        /// 零额外绘制开销。圆边缘 1px 台阶与窗体自身的圆 Region 同观感。</para>
        /// </summary>
        private void ApplyCircleRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, Width, Height);
                var old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        /// <summary>按控件尺寸算两个环的半径（尺寸变化时重算，比例保持）。</summary>
        private void UpdateRadii()
        {
            float half = Math.Min(Width, Height) / 2f;
            float outerOut = Math.Max(60f, half - 14f);
            float outerIn = outerOut - 32f;
            // 两环之间留 14px 空隙：8px 时内环文字紧贴外环内沿，视觉上和外环刻度
            // 糊成同一圈（V2.18.37 实拍坐实），分开后蓝色/青绿两条带一眼能分。
            float innerOut = outerIn - 14f;
            float innerIn = innerOut - 30f;

            _outer.OuterRadius = outerOut;
            _outer.InnerRadius = outerIn;
            _inner.OuterRadius = innerOut;
            _inner.InnerRadius = innerIn;
        }

        // ────────────────────────────────────────────────────────────────────
        // 动画
        // ────────────────────────────────────────────────────────────────────

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!Visible || IsDisposed) return;

            const float dt = 1f / 60f;
            bool dirty = false;

            // ① 开场展开（0.42s）
            if (_openProgress < 1f)
            {
                _openProgress = Math.Min(1f, _openProgress + dt / 0.42f);
                dirty = true;
            }

            // ② 光晕呼吸（一直跑：让界面看起来"活着"）
            _glowPhase += dt * 1.3f;
            if (_glowPhase > (float)(Math.PI * 2)) _glowPhase -= (float)(Math.PI * 2);
            dirty = true;

            // ③ 惯性滑行 + 弹簧吸附（V2.18.38：松手先自由滑行、摩擦减速，低速才吸附）
            if (StepRing(_outer, dt)) dirty = true;
            if (StepRing(_inner, dt)) dirty = true;

            // ④ 中心数字脉冲回落（选中变化时置 1.16，这里指数收敛回 1.0）
            if (Math.Abs(_pulseScale - 1f) > 0.002f)
            {
                _pulseScale += (1f - _pulseScale) * Math.Min(1f, dt * 9f);
                dirty = true;
            }
            else if (_pulseScale != 1f)
            {
                _pulseScale = 1f;
                dirty = true;
            }

            // ⑤ 确认脉冲（0 → 1，约 0.35s 后结束）
            if (_confirmPhase >= 0f)
            {
                _confirmPhase += dt / 0.35f;
                if (_confirmPhase >= 1f) _confirmPhase = -1f;
                dirty = true;
            }

            if (dirty) Invalidate();
        }

        // ── 物理参数（V2.18.38，改手感先读这里） ──
        /// <summary>惯性段摩擦系数（1/s）：v *= exp(-k·dt)。k=2.3 时甩一下约 1~2 圈后停。</summary>
        private const float InertiaFriction = 2.3f;

        /// <summary>惯性段结束阈值（度/秒）：低于它切到弹簧吸附，避免低速无限滑行。</summary>
        private const float InertiaStopSpeed = 35f;

        /// <summary>松手速度上限（度/秒）：防"甩飞"转十几圈。</summary>
        private const float MaxReleaseSpeed = 1600f;

        /// <summary>
        /// 推进一个环的运动（V2.18.38）：拖动中不推进；惯性段自由滑行 + 指数摩擦；
        /// 速度低于阈值后切到弹簧吸附段。
        /// </summary>
        private bool StepRing(WheelDialRing ring, float dt)
        {
            if (ring.Dragging) return false;

            if (ring.Inertia)
            {
                // 惯性滑行：角度自由累加，速度只受摩擦（**不碰目标刻度**，
                // 避免旧实现"弹簧阻尼瞬间急刹"的撞墙手感）
                ring.Angle += ring.Velocity * dt;
                // 首尾项撞住：环是有限列表（点位 1..N、程序 0..127），惯性甩过头
                // 必须停在边界。若像拖动那样取模循环，中心大数字会从 127 跳回 0、
                // 选中值凭空变化（探针实拍坐实）。
                ClampAngleToEnds(ring);
                ring.Velocity *= (float)Math.Exp(-InertiaFriction * dt);
                UpdateIndexFromAngle(ring);

                if (Math.Abs(ring.Velocity) < InertiaStopSpeed)
                {
                    ring.Inertia = false;
                    SnapRing(ring);              // 取最近刻度做弹簧目标
                }
                return true;
            }

            return StepSpring(ring, dt);
        }

        /// <summary>
        /// 临界阻尼弹簧：返回 true 表示本帧角度有变化（需要重绘）。
        /// <para>公式 v' = -ω²x - 2ωv（x=目标-当前）：ω 越大回弹越快；临界阻尼不会过冲，
        /// 所以中心数字不会因为"视觉上滑过相邻项"而跳值。惯性段结束后速度已经很小，
        /// 这里只负责最后 0.2s 的"咔哒"吸附。</para>
        /// </summary>
        private bool StepSpring(WheelDialRing ring, float dt)
        {
            if (ring.Dragging) return false;

            float diff = ring.Target - ring.Angle;
            if (Math.Abs(diff) < 0.03f && Math.Abs(ring.Velocity) < 0.3f)
            {
                if (ring.Angle == ring.Target) return false;
                ring.Angle = ring.Target;
                ring.Velocity = 0;
                // 收敛后把整圈等价角折回合法区间，为下一次拖动/惯性做准备
                // （视觉等价，不折会让拖动第一帧被 ClampAngleToEnds 硬钳到另一端）
                FoldIntoRange(ring);
                return true;
            }

            const float omega = 16f;
            // 【V2.18.38 符号修正】diff = 目标 − 当前，弹簧力必须指向目标：+ω²·diff。
            // 旧实现写成 −ω²·diff（力朝目标反方向），惯性段把角度甩远后弹簧会
            // 越拉越远/来回震荡——用户"转盘很难自己停下来"的根因（实拍：1.6s 后
            // 仍以 143°/s 振荡）。阻尼项 −2ωv 保持不变（临界阻尼）。
            ring.Velocity += (omega * omega * diff - 2f * omega * ring.Velocity) * dt;
            ring.Angle += ring.Velocity * dt;
            return true;
        }

        /// <summary>EaseOutBack：t=1 时回到 1，中途略微超过（视觉上"弹一下"）。</summary>
        private static float EaseOutBack(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        // ────────────────────────────────────────────────────────────────────
        // 绘制
        // ────────────────────────────────────────────────────────────────────

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 80 || Height < 80) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // 开场有 ScaleTransform，ClearType 在缩放时会发虚，用 AntiAliasGridFit
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            // 背景（V2.18.40）：转盘自己铺实底圆盘——用户明确要求"转盘本身不要透明"，
            // 圆内是实色盘底（浅色白 / 深色深灰蓝），圆外四角已被圆形 Region 裁掉、
            // 透出窗体空白。不再接宿主截屏快照（V2.18.39 的 Backdrop 已删除）。
            g.Clear(BackColor);

            // 圆盘外沿细边（固定，不参与开场缩放）：让盘底与底下窗体有一条柔和分界
            float discR = Math.Min(Width, Height) / 2f - 0.5f;
            if (discR > 4f)
            {
                using (var pen = new Pen(_colDiscEdge, 1f))
                {
                    g.DrawEllipse(pen, Width / 2f - discR, Height / 2f - discR,
                        discR * 2f, discR * 2f);
                }
            }

            float cx = Width / 2f;
            float cy = Height / 2f;

            // 开场：整盘从 0.86 展开到 1.0（EaseOutBack 带一点回弹）
            float scale = 0.86f + 0.14f * EaseOutBack(_openProgress);
            if (scale < 0.01f) return;

            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(-cx, -cy);

            DrawGlow(g, cx, cy);
            DrawRing(g, cx, cy, _inner);
            DrawRing(g, cx, cy, _outer);
            DrawCenter(g, cx, cy);
            DrawPointer(g, cx, cy, _outer);
            DrawConfirmPulse(g, cx, cy);

            g.Restore(state);
        }

        /// <summary>中心一圈品牌蓝光晕（呼吸）。</summary>
        private void DrawGlow(Graphics g, float cx, float cy)
        {
            float r = _outer.OuterRadius * 1.02f;
            if (r <= 1f) return;

            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);
                using (var brush = new PathGradientBrush(path))
                {
                    int alpha = 18 + (int)(10 * (0.5f + 0.5f * Math.Sin(_glowPhase)));
                    brush.CenterColor = Color.FromArgb(alpha, ColOuterAccent);
                    brush.SurroundColors = new Color[] { Color.FromArgb(0, ColOuterAccent) };
                    g.FillPath(brush, path);
                }
            }
        }

        /// <summary>画一个环：环底 + 内外沿 + 刻度 + 文字 + 当前项高亮弧。</summary>
        private void DrawRing(Graphics g, float cx, float cy, WheelDialRing ring)
        {
            if (ring.Items.Count == 0) return;

            bool isInner = ReferenceEquals(ring, _inner);
            float step = ring.Step;
            float rOut = ring.OuterRadius;
            float rIn = ring.InnerRadius;
            if (rOut <= rIn + 4f) return;
            float band = rOut - rIn;
            // 文字半径取环带内侧 38%（不是正中的 50%）：V2.18.38 实拍坐实——
            // 当前项刻度线长（band*0.58）会从外沿一路穿过 rMid 处的数字，把外环
            // 当前点位 "2"、内环当前程序 "1" 盖成一根竖线（看起来像 "I"，数字消失）。
            // 现在刻度只占环带外侧 26%、文字内移，两者分层不打架。
            float rText = rIn + band * 0.38f;

            // ① 环底：半透明填充（FillMode.Alternate 把内圆挖空成环）。
            //    外环偏蓝、内环偏青——两环底色也区分，避免整盘糊成一块灰。
            //    V2.18.39：颜色取主题调色板（浅色=极淡环色 / 深色=略深环色），
            //    叠在截屏背景上仍能看出"环带在哪"。
            Color bandColor = isInner ? _colBandInner : _colBandOuter;
            using (var path = new GraphicsPath(FillMode.Alternate))
            {
                path.AddEllipse(cx - rOut, cy - rOut, rOut * 2f, rOut * 2f);
                path.AddEllipse(cx - rIn, cy - rIn, rIn * 2f, rIn * 2f);
                using (var brush = new SolidBrush(bandColor))
                {
                    g.FillPath(brush, path);
                }
            }

            // ② 内外沿细线（环色暗调）
            using (var pen = new Pen(Color.FromArgb(
                isInner ? _alphaRingEdgeInner : _alphaRingEdgeOuter, ring.Accent), 1f))
            {
                g.DrawEllipse(pen, cx - rOut, cy - rOut, rOut * 2f, rOut * 2f);
                g.DrawEllipse(pen, cx - rIn, cy - rIn, rIn * 2f, rIn * 2f);
            }

            // ③ 刻度 + 文字（V2.18.38：刻度数字常显，转动时也要能看到数字滚动）
            int count = ring.Items.Count;
            bool dense = ring.MajorEvery > 1;
            int textRange = ResolveTextRange(count);
            const float absLimit = 94f;
            // 文字范围：普通环放宽到 ±100°，密集环主刻度也放到 ±100°——
            // 用户反馈"转起来数字刻度就没了"，必须让可见半圈的刻度都带数字。
            float textLimit = dense ? 100f : 104f;

            // 语义档画笔/画刷：每个刻度循环里复用，不逐项 new（129 项 × 60fps 会压满 GDI+）。
            // V2.18.39：文字/刻度色取主题调色板——浅色=深蓝灰（白底可读）、
            // 深色=浅灰蓝（深底可读）；当前项永远用环色实色，两环不会糊成同一圈。
            using (var penCurrent = new Pen(ring.Accent, 2.6f))
            using (var penMajor = new Pen(Color.FromArgb(_alphaMajor, ring.Accent), 1.4f))
            using (var penMinor = new Pen(Color.FromArgb(
                isInner ? _alphaMinorInner : _alphaMinorOuter, ring.Accent), 1f))
            using (var brushCurrent = new SolidBrush(ring.Accent))
            using (var brushNear = new SolidBrush(_colTickNear))
            using (var brushDense = new SolidBrush(_colTickDense))
            using (var brushSpecial = new SolidBrush(_colTickSpecial))
            {
                for (int i = 0; i < count; i++)
                {
                    float norm = NormalizeAngle(i * step + ring.Angle);
                    float absNorm = Math.Abs(norm);
                    if (absNorm > absLimit) continue;      // 下半圈不画：省一半绘制、也形成"景深"

                    bool isCurrent = (i == ring.Index);   // 当前项按索引判（角度归一化后首尾会撞车）
                    bool isMajor = !dense || (i % ring.MajorEvery == 0);

                    // 密集环：非主刻度且非当前项的短刻度直接跳过（画了也是灰饼）
                    if (dense && !isMajor && !isCurrent) continue;

                    float rad = (norm - 90f) * (float)Math.PI / 180f;
                    float cos = (float)Math.Cos(rad);
                    float sin = (float)Math.Sin(rad);

                    bool isSpecial = ring.Items[i].Special;

                    // 刻度线：当前项更长更亮；主刻度中等；普通刻度最短。
                    // 长度都压在环带外侧 26% 以内，保证不侵入 rText 处的数字（见 rText 注释）。
                    float tickOuter = rOut - 2.5f;
                    float tickLen;
                    if (isCurrent) tickLen = band * 0.26f;
                    else if (dense) tickLen = band * 0.20f;
                    else tickLen = band * 0.12f;
                    float tickInner = tickOuter - tickLen;

                    Pen pen = isCurrent ? penCurrent : (dense ? penMajor : penMinor);
                    g.DrawLine(pen,
                        cx + tickOuter * cos, cy + tickOuter * sin,
                        cx + tickInner * cos, cy + tickInner * sin);

                    // 文字：密集环只画主刻度（当前项永远画）；普通环画当前项 + 邻近项。
                    // 密集环要排除"与当前项索引距离 ≤3 项"的文字——129 项时一项只有 2.8°，
                    // 文字宽度约 18px（在 rMid≈125 的环上约 8°），距离近了必叠：
                    // 末项(128)与首项(0) 在环上相邻（截图"0 + —"叠成 I 字坐实），
                    // 当前项为 1 时末项只差 2 项（5.6°）也会叠。用索引距离判断最可靠。
                    bool showText;
                    if (dense)
                    {
                        int idxDelta = Math.Abs(i - ring.Index);
                        if (idxDelta > count / 2) idxDelta = count - idxDelta;
                        showText = isCurrent
                            || (isMajor && absNorm <= textLimit && idxDelta > 3);
                    }
                    else
                        showText = isCurrent || absNorm <= step * (textRange + 0.5f);
                    if (!showText) continue;

                    float tx = cx + rText * cos;
                    float ty = cy + (rText - 1f) * sin;

                    Font font = isCurrent
                        ? _fontTickCurrent
                        : (dense ? _fontTickDense : _fontTick);
                    Brush fore = isCurrent
                        ? brushCurrent
                        : (isSpecial ? brushSpecial : (dense ? brushDense : brushNear));

                    g.DrawString(ring.Items[i].Text, font, fore, tx, ty, _sfCenter);
                }
            }

            // ④ 当前项高亮弧（画在环外沿，像"被指针点亮的一段"）
            float sweep = Math.Min(Math.Max(step, 10f), 34f);
            using (var pen = new Pen(Color.FromArgb(185, ring.Accent), 3.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen,
                    cx - rOut + 1.5f, cy - rOut + 1.5f,
                    (rOut - 1.5f) * 2f, (rOut - 1.5f) * 2f,
                    -90f - sweep * 0.5f, sweep);
            }
        }

        /// <summary>
        /// 普通环"当前项左右各画几个数字"（V2.18.38 抽成纯函数供回归探针直测）。
        /// <para>用户反馈"转起来数字刻度就没了"：范围必须覆盖上半圈可见区。
        /// 20 项的点位环给 4（±4 = 9 个数字，覆盖 144°，间隔 18° 仍清晰）；
        /// 40 项以内给 3（7 个数字）；更密的环才收窄到 2。范围再大（±8）
        /// 在 20 项环上会把 17 个数字挤成一圈、反而糊（首版实拍坐实）。</para>
        /// </summary>
        public static int ResolveTextRange(int itemCount)
        {
            if (itemCount <= 24) return 4;
            if (itemCount <= 40) return 3;
            return 2;
        }

        /// <summary>中心圆：玻璃底 + 双层描边 + 大数字 + 副标题（大数字带脉冲缩放）。</summary>
        private void DrawCenter(Graphics g, float cx, float cy)
        {
            float r = _inner.InnerRadius - 6f;
            if (r <= 10f) return;

            // 中心圆外侧的旋转能量弧（两条 46° 弧对向慢转）：让界面"活着"，
            // 也给中心圆一个呼吸的边界（V2.18.37 视觉增强，转速 ≈ 18°/s 不晃眼）。
            float rr = r + 3f;
            float spin = _glowPhase * 18f;
            using (var pen = new Pen(Color.FromArgb(130, ColInnerAccent), 2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, cx - rr, cy - rr, rr * 2f, rr * 2f, spin, 46f);
                g.DrawArc(pen, cx - rr, cy - rr, rr * 2f, rr * 2f, spin + 180f, 46f);
            }

            // 中心圆底（径向渐变：浅色=纯白玻璃 / 深色=深色玻璃，取主题调色板）
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);
                using (var brush = new PathGradientBrush(path))
                {
                    brush.CenterColor = _colCenterGlass;
                    brush.SurroundColors = new Color[] { _colCenterGlassEdge };
                    g.FillPath(brush, path);
                }
            }

            // 双层描边（外蓝内青，呼应两个环）
            using (var pen = new Pen(Color.FromArgb(80, ColOuterAccent), 1f))
            {
                g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
            }
            using (var pen = new Pen(Color.FromArgb(55, ColInnerAccent), 1f))
            {
                g.DrawEllipse(pen, cx - r + 4f, cy - r + 4f, (r - 4f) * 2f, (r - 4f) * 2f);
            }

            // 中心文字（脉冲缩放只作用于文字，不作用于底盘）
            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(_pulseScale, _pulseScale);
            g.TranslateTransform(-cx, -cy);

            WheelDialItem item = _outer.Current;
            string big = item != null ? item.Text : "--";

            // 上：环标题
            using (var brush = new SolidBrush(_colCenterTag))
            {
                g.DrawString(_outer.Caption, _fontCenterTag, brush, cx, cy - r * 0.52f, _sfCenter);
            }

            // 中：大数字（编辑态时让位给宿主叠的 TextBox）
            if (!_centerEditing)
            {
                Font bigFont = big.Length >= 4 ? _fontCenterBig4 : _fontCenterBig;
                using (var brush = new SolidBrush(_colCenterText))
                {
                    g.DrawString(big, bigFont, brush, cx, cy - 1f, _sfCenter);
                }
            }

            // 下：相机 · 程序
            string sub = _centerSubText ?? "";
            if (sub.Length > 0)
            {
                using (var brush = new SolidBrush(_colCenterSub))
                {
                    g.DrawString(sub, _fontCenterSmall, brush, cx, cy + r * 0.5f, _sfCenter);
                }
            }

            g.Restore(state);
        }

        /// <summary>顶部指针（倒三角 + 光晕），指向当前刻度。</summary>
        private void DrawPointer(Graphics g, float cx, float cy, WheelDialRing ring)
        {
            float r = ring.OuterRadius;
            if (r <= 10f) return;

            float tipY = cy - r + 1f;
            float baseY = tipY - 9f;

            // 光晕（先画，三角盖在上面）
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - 12f, tipY - 15f, 24f, 24f);
                using (var brush = new PathGradientBrush(path))
                {
                    brush.CenterColor = Color.FromArgb(80, ring.Accent);
                    brush.SurroundColors = new Color[] { Color.FromArgb(0, ring.Accent) };
                    g.FillPath(brush, path);
                }
            }

            // 倒三角
            using (var path = new GraphicsPath())
            {
                path.AddPolygon(new PointF[]
                {
                    new PointF(cx - 5.5f, baseY),
                    new PointF(cx + 5.5f, baseY),
                    new PointF(cx, tipY)
                });
                using (var brush = new SolidBrush(ring.Accent))
                {
                    g.FillPath(brush, path);
                }
            }
        }

        /// <summary>确认脉冲：一圈光环从中心扩散到外环边缘并淡出。</summary>
        private void DrawConfirmPulse(Graphics g, float cx, float cy)
        {
            if (_confirmPhase < 0f || _confirmPhase >= 1f) return;

            float maxR = _outer.OuterRadius;
            float rr = maxR * (0.15f + 0.9f * _confirmPhase);
            int alpha = (int)(190 * (1f - _confirmPhase));
            if (alpha <= 0) return;
            float width = 1f + 3.5f * (1f - _confirmPhase);

            using (var pen = new Pen(Color.FromArgb(alpha, ColOuterAccent), width))
            {
                g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2f, rr * 2f);
            }
        }

        // ────────────────────────────────────────────────────────────────────
        // 鼠标 / 键盘交互
        // ────────────────────────────────────────────────────────────────────

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // 先让转盘拿到焦点、再触发 MouseDown 订阅者：宿主可能在订阅者里把焦点
            // 转给"中心手输框"（点中心圆=手输），若 Focus() 放在 base 之后会把
            // 焦点又抢回转盘 → 输入框立刻 LostFocus 退出编辑态（点了没反应）。
            Focus();
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            WheelDialRing ring = HitRing(e.Location);
            if (ring == null)
            {
                // 环带外空白：无交互（V2.18.40 的"空白拖动弹窗"已按用户要求删除）
                return;
            }

            // 开始拖动前折回合法区间：SetRingIndex 走近路可能留下 -360 这类等价角，
            // 不折的话第一帧 ClampAngleToEnds 会把它硬钳到末项（中心数字跳变）
            FoldIntoRange(ring);
            _dragRing = ring;
            ring.Dragging = true;
            ring.Inertia = false;
            ring.Velocity = 0;
            _lastMouseAngle = GetMouseAngle(e.Location);
            _dragStartPoint = e.Location;
            _dragMoved = false;
            _dragVelocity = 0f;
            _lastMoveTick = Environment.TickCount;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragRing == null) return;

            // 超过 4px 才算拖动：小于阈值的松手仍然按"单击刻度"处理
            if (!_dragMoved
                && (Math.Abs(e.X - _dragStartPoint.X) + Math.Abs(e.Y - _dragStartPoint.Y)) > 4)
            {
                _dragMoved = true;
            }

            // 增量式角度（允许连续转多圈；跨越 ±180° 时补偿，避免"绕一圈反向跳"）
            float a = GetMouseAngle(e.Location);
            float delta = a - _lastMouseAngle;
            if (delta > 180f) delta -= 360f;
            if (delta < -180f) delta += 360f;
            _lastMouseAngle = a;

            // 角速度（度/秒）用于松手惯性：事件间隔太短/太长都不采样（防抖动与卡顿尖峰）
            int now = Environment.TickCount;
            int dtMs = now - _lastMoveTick;
            _lastMoveTick = now;
            if (dtMs >= 8 && dtMs <= 120)
            {
                float instant = delta / (dtMs / 1000f);
                _dragVelocity = _dragVelocity * 0.55f + instant * 0.45f;
            }

            _dragRing.Angle += delta;
            ClampAngleToEnds(_dragRing);       // 拖到列表头/尾撞住（V2.18.38）
            _dragRing.Target = _dragRing.Angle;
            UpdateIndexFromAngle(_dragRing);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragRing == null) return;

            WheelDialRing ring = _dragRing;
            _dragRing = null;
            ring.Dragging = false;
            Capture = false;

            if (!_dragMoved)
            {
                // 单击：点中的刻度不是当前项 → 平滑转过去
                int hit = HitTick(ring, e.Location);
                if (hit >= 0 && hit != ring.Index)
                {
                    _dragVelocity = 0f;
                    SetRingIndex(ring, hit, true);
                    return;
                }
            }

            // 惯性（V2.18.38）：松手速度交给"惯性段"——环先按角速度自由滑行、
            // 摩擦减速，速度低于阈值后 StepRing 自动切弹簧吸附到最近刻度。
            float v = _dragVelocity;
            // 拖到位后按住不动超过 120ms 再松手 → 视为零速度（否则会"凭空甩一下"）
            if (Environment.TickCount - _lastMoveTick > 120) v = 0f;
            if (v > MaxReleaseSpeed) v = MaxReleaseSpeed;
            if (v < -MaxReleaseSpeed) v = -MaxReleaseSpeed;
            _dragVelocity = 0f;

            if (Math.Abs(v) < 1f)
            {
                // 没甩起来：直接吸附（不播惯性）
                ring.Velocity = 0f;
                ring.Inertia = false;
                SnapRing(ring);
            }
            else
            {
                ring.Velocity = v;
                ring.Inertia = true;
                ring.Target = ring.Angle;      // 惯性段目标不参与，只做占位
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollAt(e.Delta, e.Location);
        }

        /// <summary>方向键要被控件自己吃掉（否则会被窗体的焦点导航抢走）。</summary>
        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left)
            {
                SetRingIndex(_outer, _outer.Index - 1, true);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Right)
            {
                SetRingIndex(_outer, _outer.Index + 1, true);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up)
            {
                SetRingIndex(_inner, _inner.Index - 1, true);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Down)
            {
                SetRingIndex(_inner, _inner.Index + 1, true);
                e.Handled = true;
            }
        }

        /// <summary>命中哪个环（外环 / 内环 / 都不中）。</summary>
        private WheelDialRing HitRing(Point p)
        {
            float cx = Width / 2f;
            float cy = Height / 2f;
            float dx = p.X - cx;
            float dy = p.Y - cy;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);

            if (dist >= _outer.InnerRadius + 2f && dist <= _outer.OuterRadius + 12f) return _outer;
            if (dist >= _inner.InnerRadius - 8f && dist < _outer.InnerRadius + 2f) return _inner;
            return null;
        }

        /// <summary>鼠标相对圆心的角度（度，-180~180，0=正右方）。</summary>
        private float GetMouseAngle(Point p)
        {
            float cx = Width / 2f;
            float cy = Height / 2f;
            return (float)(Math.Atan2(p.Y - cy, p.X - cx) * 180.0 / Math.PI);
        }

        /// <summary>
        /// 把环角度钳在"首项(0) ~ 末项(-(N-1)·Step)"之间（V2.18.38）。
        /// <para>拖动与惯性共用：拖到列表头/尾再继续用力 = 撞住，速度清零；
        /// 绝不允许角度转出列表范围后靠取模绕回另一头（中心数字会从 127 跳回 0）。</para>
        /// </summary>
        private static void ClampAngleToEnds(WheelDialRing ring)
        {
            if (ring.Items.Count <= 0) return;
            float minAngle = -(ring.Items.Count - 1) * ring.Step;
            if (ring.Angle > 0f)
            {
                ring.Angle = 0f;
                ring.Velocity = 0f;
            }
            else if (ring.Angle < minAngle)
            {
                ring.Angle = minAngle;
                ring.Velocity = 0f;
            }
        }

        /// <summary>拖动过程中实时更新选中索引（中心大数字跟着变）。</summary>
        private void UpdateIndexFromAngle(WheelDialRing ring)
        {
            if (ring.Items.Count == 0) return;
            int idx = (int)Math.Round(-ring.Angle / ring.Step);
            idx = ((idx % ring.Items.Count) + ring.Items.Count) % ring.Items.Count;
            if (idx == ring.Index) return;
            ring.Index = idx;
            RaiseSelectionChanged(ring);
        }

        /// <summary>松手吸附：把环转到最近刻度的整数角。</summary>
        private void SnapRing(WheelDialRing ring)
        {
            if (ring.Items.Count == 0) return;
            int idx = (int)Math.Round(-ring.Angle / ring.Step);
            idx = ((idx % ring.Items.Count) + ring.Items.Count) % ring.Items.Count;

            float target = -idx * ring.Step;
            target = NormalizeNear(target, ring.Angle);

            bool changed = ring.Index != idx;
            ring.Index = idx;
            ring.Target = target;
            if (changed) RaiseSelectionChanged(ring);
            Invalidate();
        }

        /// <summary>鼠标位置对应的刻度索引（单击选中用）；不在环内返回 -1。</summary>
        private int HitTick(WheelDialRing ring, Point p)
        {
            if (ring.Items.Count == 0) return -1;

            float cx = Width / 2f;
            float cy = Height / 2f;
            float dx = p.X - cx;
            float dy = p.Y - cy;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (dist < ring.InnerRadius - 6f || dist > ring.OuterRadius + 6f) return -1;

            double mouseAngle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            // 屏幕角度转"相对顶部"：顶部是 -90°
            float norm = (float)(mouseAngle + 90.0);
            if (norm > 180f) norm -= 360f;
            if (norm < -180f) norm += 360f;

            int idx = (int)Math.Round((norm - ring.Angle) / ring.Step);
            return ((idx % ring.Items.Count) + ring.Items.Count) % ring.Items.Count;
        }

        private void RaiseSelectionChanged(WheelDialRing ring)
        {
            if (ring == _outer) _pulseScale = 1.16f;
            EventHandler<WheelDialEventArgs> h = SelectionChanged;
            if (h == null) return;
            try
            {
                h(this, new WheelDialEventArgs(ring));
            }
            catch
            {
                // 宿主回调异常不阻断转盘动画（与 AppTheme/I18n 的订阅者容错同策略）
            }
        }

        /// <summary>把角度归一化到 (-180, 180]。</summary>
        private static float NormalizeAngle(float angle)
        {
            angle = angle % 360f;
            if (angle > 180f) angle -= 360f;
            if (angle <= -180f) angle += 360f;
            return angle;
        }

        /// <summary>把 target 调到 reference ± 180° 范围内（保证转盘走最短路径）。</summary>
        private static float NormalizeNear(float target, float reference)
        {
            float diff = (target - reference) % 360f;
            if (diff > 180f) diff -= 360f;
            if (diff < -180f) diff += 360f;
            return reference + diff;
        }

        /// <summary>
        /// 把角度/目标折进"合法角度区间 [-(N-1)·Step, 0]"（V2.18.38）。
        /// <para>只在**动画收敛后**与**开始拖动前**调用：`NormalizeNear` 为走近路会给出
        /// -360 这类等价角（视觉上等于 0，但越过末项边界），若不折回，下一次
        /// `ClampAngleToEnds` 会把角度硬钳到末项 → 中心数字从 0 跳成 127（实拍坐实）。
        /// 折回是整圈（±360）操作，视觉完全等价、不会看到跳动；但必须放在
        /// 弹簧收敛之后（动画途中折回会让弹簧目标突然跳 360°、动画抽搐）。</para>
        /// </summary>
        private static void FoldIntoRange(WheelDialRing ring)
        {
            if (ring.Items.Count <= 0) return;
            float minAngle = -(ring.Items.Count - 1) * ring.Step;
            while (ring.Angle > 0.0001f) ring.Angle -= 360f;
            while (ring.Angle < minAngle - 0.0001f) ring.Angle += 360f;
            while (ring.Target > 0.0001f) ring.Target -= 360f;
            while (ring.Target < minAngle - 0.0001f) ring.Target += 360f;
            // N 很小时合法区间可能比一整圈还短（如 N=1 只有 0 一个点）：最终兜底钳位
            if (ring.Angle > 0f) ring.Angle = 0f;
            if (ring.Angle < minAngle) ring.Angle = minAngle;
            if (ring.Target > 0f) ring.Target = 0f;
            if (ring.Target < minAngle) ring.Target = minAngle;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _animTimer.Stop(); _animTimer.Dispose(); } catch { }
                try { _fontTick.Dispose(); } catch { }
                try { _fontTickDense.Dispose(); } catch { }
                try { _fontTickCurrent.Dispose(); } catch { }
                try { _fontCenterBig.Dispose(); } catch { }
                try { _fontCenterBig4.Dispose(); } catch { }
                try { _fontCenterSmall.Dispose(); } catch { }
                try { _fontCenterTag.Dispose(); } catch { }
                try { _sfCenter.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
