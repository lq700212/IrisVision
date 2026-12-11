// =========================================================================
// ClockDial：时钟表盘选择控件（V2.18.62）
//
// 【为什么需要它】用户实拍两轮反馈：
//   ① "我不只是要日期，我还要有时钟，可以选择具体时间"；
//   ② 首版用两个 NumericUpDown 数字框后："我要的是时钟，你这个太丑了"。
//   故把"时分"从两个系统数字框换成**真正的圆形时钟表盘**（拖动指针选值）。
//
// 【长什么样（V2.18.62 定稿：永远只显示 12 个数字）】
//   ┌──────────────────────────┐
//   │          12              │  ← 小时模式（当前在下午，外环高亮）：
//   │     23        13         │     外环 12~23 显示**数字**（大、深色）
//   │   22    ╭────╮    14     │     内环 0~11 只显示**小圆点**（不显示数字）
//   │   21    │ 14 │    15     │     → 视野里永远只有 12 个数字，一眼看清
//   │   20    ╰────╯    16     │
//   │     19        17         │  ← 分钟模式：单环 + 60 根刻度，每 5 分一个数字
//   │          18              │     （也是 12 个数字）
//   └──────────────────────────┘
//
//   【为什么砍掉"24 个数字同屏"（两轮返工的血泪）】
//   首版外环 12~23 / 内环 0~11 **同时画 24 个数字**，实拍一眼看过去两圈数字
//   挤在一起（相邻只差 15°、半径又小），用户直接说"太丑"；第二版改成 24 个
//   数字单环排开，仍然挤（两位数 10~23 几乎贴在一起）。
//   **根治 = Material 时钟盘的思路：只给"当前那一环"画数字，另一环退化成
//   小圆点占位。** 视野里永远 12 个数字，密度减半，才真的清爽。
//
//   · 表盘底：径向渐变（浅色=白→极淡蓝 / 深色=深蓝灰），一圈柔和边界；
//   · 已选弧：从 12 点顺时针到当前值画一条品牌蓝粗弧（一眼看出"选到哪"）；
//   · 指针：中心 → 当前值的一条细线 + 尖端圆泡（白色数字）；
//   · 刻度：每个数字位置一根短刻度，3 的倍数（或每 5 分）更长。
//
// 【交互】
//   · 在盘上按住拖动 → 指针跟手转，就近取整到刻度；
//   · 单击某个数字 → 直接跳到该值；
//   · ←/→ 或 ↑/↓ → 每次 ±1（可连续按住）；
//   · 只响应"当前模式"（时 or 分），模式由宿主（弹层顶部的 14 : 30）切换。
//
// 【三条实现红线（改之前先读）】
//   ① **半径/角度换算必须唯一**：绘制、命中测试、指针位置都调
//      `ValueToAngle` / `RingForValue`，禁止各处各写一套。
//   ② **拖动时必须 `_animTimer.Stop()`**：动画和鼠标抢角度会让指针"追不上手"，
//      松手后再 `SyncTargetAngle(true)` 平滑吸到整刻度。
//   ③ **小时模式的内外环靠"到圆心距离"判定**（不是角度）：同一角度上内环是
//      0~11、外环是 12~23，只按角度分不出用户点的是哪个。
//
// 【线程】UI 线程构造与使用；动画 Timer 内部自管，Dispose 时停止并释放字体。
// =========================================================================

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Controls
{
    /// <summary>
    /// 时钟表盘选择控件（V2.18.62）：圆形盘面 + 指针 + 品牌蓝已选弧。
    /// <para>两种模式：<see cref="DialMode.Hour"/> 选 0~23 时、<see cref="DialMode.Minute"/> 选 0~59 分。</para>
    /// <para>用法：设 <see cref="Mode"/>/<see cref="Hour"/>/<see cref="Minute"/>，订阅
    /// <see cref="ValueChanged"/> 同步界面；宿主点【确定】时读回这两个值。</para>
    /// </summary>
    public sealed class ClockDial : Control
    {
        /// <summary>表盘模式：选时 / 选分。</summary>
        public enum DialMode
        {
            /// <summary>选小时（0~23，内外双环）。</summary>
            Hour,
            /// <summary>选分钟（0~59，单环 + 60 刻度）。</summary>
            Minute,
        }

        // ── 状态 ──
        private DialMode _mode = DialMode.Hour;
        private int _hour;
        private int _minute;
        private bool _dragging;

        // ── 指针动画（值变化时平滑转到目标角；拖动时直接跟手） ──
        private readonly Timer _animTimer;
        private float _displayAngle;      // 当前显示角度（度，0=12 点，顺时针）
        private float _targetAngle;       // 目标角度
        private int _lastTick;

        // ── 字体（构造时建、Dispose 释放：每帧 new Font 会拖慢动画） ──
        private readonly Font _fontNum;
        private readonly Font _fontNumDim;
        private readonly Font _fontTip;
        private readonly StringFormat _sfCenter;

        // ── 主题调色板（构造时按深浅色定值，见 AppTheme） ──
        private readonly Color _colFaceCenter;   // 表盘底：圆心
        private readonly Color _colFaceEdge;     // 表盘底：边缘
        private readonly Color _colTrack;        // 未选中的轨道环
        private readonly Color _colNumActive;    // 当前环上的数字（醒目）
        private readonly Color _colNumDim;       // 另一个环的数字（弱化）
        private readonly Color _colAccent;       // 已选弧 / 指针 / 圆泡（品牌蓝）

        /// <summary>当前小时（0~23）。赋值会触发重绘与 <see cref="ValueChanged"/>。</summary>
        public int Hour
        {
            get { return _hour; }
            set
            {
                int v = Math.Max(0, Math.Min(23, value));
                if (v == _hour) return;
                _hour = v;
                if (_mode == DialMode.Hour) SyncTargetAngle(true);
                Invalidate();
                RaiseValueChanged();
            }
        }

        /// <summary>当前分钟（0~59）。</summary>
        public int Minute
        {
            get { return _minute; }
            set
            {
                int v = Math.Max(0, Math.Min(59, value));
                if (v == _minute) return;
                _minute = v;
                if (_mode == DialMode.Minute) SyncTargetAngle(true);
                Invalidate();
                RaiseValueChanged();
            }
        }

        /// <summary>
        /// 当前模式（选时 / 选分）。切换时指针平滑转到该模式对应的值。
        /// <para>宿主切换后应重绘（本属性内部已 Invalidate）。</para>
        /// </summary>
        public DialMode Mode
        {
            get { return _mode; }
            set
            {
                if (_mode == value) return;
                _mode = value;
                // 换模式 = 指针指到另一个维度的值，用动画转过去（不闪跳）
                SyncTargetAngle(true);
                Invalidate();
            }
        }

        /// <summary>值变化（拖动 / 点击 / 键盘 / 属性赋值都会触发）。</summary>
        public event EventHandler ValueChanged;

        /// <summary>构造：自绘 + 双缓冲 + 主题调色板 + 16ms 动画定时器。</summary>
        public ClockDial()
        {
            SetStyle(ControlStyles.UserPaint
                     | ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw
                     | ControlStyles.Selectable, true);
            TabStop = true;

            if (AppTheme.IsDark)
            {
                _colFaceCenter = Color.FromArgb(48, 58, 72);
                _colFaceEdge = Color.FromArgb(32, 39, 50);
                _colTrack = Color.FromArgb(58, 70, 86);
                _colNumActive = Color.FromArgb(236, 242, 248);
                _colNumDim = Color.FromArgb(120, 136, 154);
            }
            else
            {
                _colFaceCenter = Color.White;
                _colFaceEdge = Color.FromArgb(238, 245, 252);
                _colTrack = Color.FromArgb(226, 236, 246);
                _colNumActive = Color.FromArgb(38, 56, 76);
                _colNumDim = Color.FromArgb(166, 182, 198);
            }
            _colAccent = AppTheme.PrimaryBlue;

            BackColor = AppTheme.Surface;

            // 数字字号：环上 12 个位置时半径约 90px，9.5pt（≈13px）清晰且不挤；
            // 弱化环用 8.5pt，视觉上自然退到后面。
            _fontNum = new Font("Microsoft YaHei", 9.5f);
            _fontNumDim = new Font("Microsoft YaHei", 8.5f);
            _fontTip = new Font("Microsoft YaHei", 10.5f, FontStyle.Bold);
            _sfCenter = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };

            _animTimer = new Timer { Interval = 16 };
            _animTimer.Tick += OnAnimTick;
            _lastTick = Environment.TickCount;
        }

        // ────────────────────────────────────────────────────────────────
        // 角度换算（纯函数，供回归探针直测）
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 某个值在表盘上的角度（度，0=12 点方向，顺时针）。
        /// <para>小时模式：0~11 与 12~23 共用同一组角度（内外两环），故对 12 取模。</para>
        /// </summary>
        public static float ValueToAngle(int value, DialMode mode)
        {
            if (mode == DialMode.Minute)
                return (Math.Max(0, Math.Min(59, value)) % 60) / 60f * 360f;
            int h = ((value % 24) + 24) % 24;
            return (h % 12) / 12f * 360f;
        }

        /// <summary>
        /// 由"鼠标相对圆心的角度 + 距离"反推选中的值。
        /// <para>【为什么需要距离】同一角度上内外环是两个不同值（顶部=0 和 12），
        /// 只看角度分不出用户点的是内环还是外环。</para>
        /// </summary>
        /// <param name="dx">鼠标 X - 圆心 X</param>
        /// <param name="dy">鼠标 Y - 圆心 Y（屏幕坐标向下为正）</param>
        /// <param name="distance">鼠标到圆心的距离</param>
        /// <param name="ringMid">内外环的分界半径（大于它算外环）</param>
        /// <param name="mode">当前模式</param>
        public static int HitTestValue(float dx, float dy, float distance, float ringMid, DialMode mode)
        {
            // atan2(dx, -dy)：0 = 正上方，顺时针为正（与表盘方向一致）
            double ang = Math.Atan2(dx, -dy);
            if (ang < 0) ang += Math.PI * 2;
            double turn = ang / (Math.PI * 2);     // 0~1 圈

            if (mode == DialMode.Minute)
            {
                int m = (int)Math.Round(turn * 60);
                return m % 60;
            }

            // 小时：一圈 12 个位置；靠外的算 12~23，靠内的算 0~11
            int pos = (int)Math.Round(turn * 12) % 12;
            bool outer = distance > ringMid;
            return outer ? pos + 12 : pos;
        }

        // ────────────────────────────────────────────────────────────────
        // 半径（按控件尺寸算，绘制与命中测试共用同一套，绝不各写一份）
        // ────────────────────────────────────────────────────────────────

        private float Radius { get { return Math.Min(Width, Height) / 2f - 2f; } }

        /// <summary>外环半径（数字/指针所在处）。</summary>
        private float RingOuter { get { return Radius - 13f; } }

        /// <summary>内环半径。</summary>
        private float RingInner { get { return Radius - 31f; } }

        /// <summary>当前值所在环的半径（分钟恒为外环；小时按 0~11/12~23 分内外）。</summary>
        private float RingForValue(int value)
        {
            if (_mode == DialMode.Minute) return RingOuter;
            return (value % 24) < 12 ? RingInner : RingOuter;
        }

        // ────────────────────────────────────────────────────────────────
        // 绘制
        // ────────────────────────────────────────────────────────────────

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 60 || Height < 60) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 先铺宿主底色（自绘控件红线：不依赖父容器透明透传）
            using (var back = new SolidBrush(BackColor))
            {
                g.FillRectangle(back, ClientRectangle);
            }

            float cx = Width / 2f;
            float cy = Height / 2f;
            float r = Radius;
            if (r < 30f) return;

            DrawFace(g, cx, cy, r);
            DrawTracks(g, cx, cy);
            DrawSelectedArc(g, cx, cy);
            DrawNumbers(g, cx, cy);
            DrawHand(g, cx, cy);
        }

        /// <summary>表盘底：径向渐变圆（浅色白→淡蓝，深色深蓝灰），带一圈细边。</summary>
        private void DrawFace(Graphics g, float cx, float cy, float r)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);
                using (var brush = new PathGradientBrush(path))
                {
                    brush.CenterColor = _colFaceCenter;
                    brush.SurroundColors = new[] { _colFaceEdge };
                    g.FillPath(brush, path);
                }
            }
            using (var pen = new Pen(_colTrack, 1f))
            {
                g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
            }
        }

        /// <summary>轨道环：小时模式画内外两条（当前值那条更实），分钟模式只画外环。</summary>
        private void DrawTracks(Graphics g, float cx, float cy)
        {
            if (_mode == DialMode.Minute)
            {
                DrawTrackRing(g, cx, cy, RingOuter, 1f);
                return;
            }

            bool hourOuter = (_hour % 24) >= 12;
            DrawTrackRing(g, cx, cy, RingOuter, hourOuter ? 1f : 0.5f);
            DrawTrackRing(g, cx, cy, RingInner, hourOuter ? 0.5f : 1f);
        }

        /// <summary>画一条轨道环（alpha 用于弱化非当前环）。</summary>
        private void DrawTrackRing(Graphics g, float cx, float cy, float rr, float alpha)
        {
            if (rr <= 8f) return;
            int a = (int)(255 * Math.Max(0f, Math.Min(1f, alpha)));
            using (var pen = new Pen(Color.FromArgb(a, _colTrack), 4f))
            {
                g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2f, rr * 2f);
            }
        }

        /// <summary>已选弧：从 12 点顺时针画到当前值（品牌蓝粗线 + 圆头）。</summary>
        private void DrawSelectedArc(Graphics g, float cx, float cy)
        {
            float sweep = _displayAngle;
            if (sweep <= 0.4f) return;    // 值为 0 时不画（否则会画成一个点）

            float rr = RingForValue(CurrentValue);
            if (rr <= 8f) return;

            using (var pen = new Pen(_colAccent, 5f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                // GDI 角度：0 = 3 点方向、顺时针；表盘 12 点 = -90°
                g.DrawArc(pen, cx - rr, cy - rr, rr * 2f, rr * 2f, -90f, sweep);
            }
        }

        /// <summary>
        /// 画数字（V2.18.62 定稿：**视野里永远只有 12 个数字**）：
        /// <para>小时模式 = 当前那一环（0~11 内 / 12~23 外）显示数字，另一环只画小圆点占位；</para>
        /// <para>分钟模式 = 单环 + 60 根刻度，每 5 分一个数字（也是 12 个）。</para>
        /// <para>当前值位置由指针尖端的圆泡负责显示，这里跳过，避免数字和圆泡叠在一起。</para>
        /// </summary>
        private void DrawNumbers(Graphics g, float cx, float cy)
        {
            int current = CurrentValue;

            if (_mode == DialMode.Minute)
            {
                // 60 根刻度：每 5 分一根长刻度（与数字对齐），其余短刻度
                for (int i = 0; i < 60; i++)
                {
                    float ang = i / 60f * 360f;
                    bool major = i % 5 == 0;
                    float rad = (ang - 90f) * (float)Math.PI / 180f;
                    float cos = (float)Math.Cos(rad);
                    float sin = (float)Math.Sin(rad);
                    float len = major ? 6f : 3f;
                    float r1 = RingOuter + 10f;
                    using (var pen = new Pen(Color.FromArgb(major ? 130 : 65, _colNumDim), major ? 1.5f : 1f))
                    {
                        g.DrawLine(pen,
                            cx + r1 * cos, cy + r1 * sin,
                            cx + (r1 - len) * cos, cy + (r1 - len) * sin);
                    }
                }

                // 每 5 分的数字（12 个）
                for (int i = 0; i < 60; i += 5)
                {
                    if (i == current) continue;      // 圆泡已显示
                    float rad = (i / 60f * 360f - 90f) * (float)Math.PI / 180f;
                    float tx = cx + RingOuter * (float)Math.Cos(rad);
                    float ty = cy + RingOuter * (float)Math.Sin(rad);
                    using (var brush = new SolidBrush(_colNumActive))
                    {
                        g.DrawString(i.ToString(), _fontNum, brush, tx, ty, _sfCenter);
                    }
                }
                return;
            }

            // ── 小时模式：只给"当前那一环"画数字，另一环画小圆点 ──
            bool outerActive = (current % 24) >= 12;
            for (int ring = 0; ring < 2; ring++)
            {
                bool isOuterRing = ring == 0;
                float rr = isOuterRing ? RingOuter : RingInner;
                bool active = isOuterRing == outerActive;

                for (int i = 0; i < 12; i++)
                {
                    float rad = (i / 12f * 360f - 90f) * (float)Math.PI / 180f;
                    float cos = (float)Math.Cos(rad);
                    float sin = (float)Math.Sin(rad);

                    if (!active)
                    {
                        // 非当前环：只画一个小圆点占位（不画数字 → 视野里只有 12 个数字）
                        float dx = cx + rr * cos;
                        float dy = cy + rr * sin;
                        using (var brush = new SolidBrush(Color.FromArgb(140, _colNumDim)))
                        {
                            g.FillEllipse(brush, dx - 2.5f, dy - 2.5f, 5f, 5f);
                        }
                        continue;
                    }

                    // 当前环：刻度 + 数字
                    bool major = i % 3 == 0;
                    float len = major ? 6f : 3f;
                    float r1 = rr + 10f;
                    using (var pen = new Pen(Color.FromArgb(major ? 130 : 65, _colNumDim), major ? 1.5f : 1f))
                    {
                        g.DrawLine(pen,
                            cx + r1 * cos, cy + r1 * sin,
                            cx + (r1 - len) * cos, cy + (r1 - len) * sin);
                    }

                    int value = isOuterRing ? i + 12 : i;
                    if (value == current) continue;      // 圆泡已显示

                    float tx = cx + rr * cos;
                    float ty = cy + rr * sin;
                    using (var brush = new SolidBrush(_colNumActive))
                    {
                        g.DrawString(value.ToString(), _fontNum, brush, tx, ty, _sfCenter);
                    }
                }
            }
        }

        /// <summary>指针：中心 → 当前值的一条细线 + 尖端圆泡（白色数字）+ 中心小圆点。</summary>
        private void DrawHand(Graphics g, float cx, float cy)
        {
            float rr = RingForValue(CurrentValue);
            float ang = _displayAngle;
            float rad = (ang - 90f) * (float)Math.PI / 180f;
            float tx = cx + rr * (float)Math.Cos(rad);
            float ty = cy + rr * (float)Math.Sin(rad);

            using (var pen = new Pen(_colAccent, 2f))
            {
                g.DrawLine(pen, cx, cy, tx, ty);
            }

            // 尖端圆泡：直径 30（能放下两位数 10.5pt 粗体）
            const float bubble = 15f;
            using (var brush = new SolidBrush(_colAccent))
            {
                g.FillEllipse(brush, tx - bubble, ty - bubble, bubble * 2f, bubble * 2f);
            }
            using (var brush = new SolidBrush(Color.White))
            {
                g.DrawString(CurrentValue.ToString(), _fontTip, brush, tx, ty, _sfCenter);
            }

            // 中心小圆点（指针的转轴）
            using (var brush = new SolidBrush(_colAccent))
            {
                g.FillEllipse(brush, cx - 3.5f, cy - 3.5f, 7f, 7f);
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 状态同步 / 动画
        // ────────────────────────────────────────────────────────────────

        /// <summary>当前模式对应的值（时 or 分）。</summary>
        private int CurrentValue
        {
            get { return _mode == DialMode.Hour ? _hour : _minute; }
        }

        /// <summary>把目标角同步到当前值；<paramref name="animate"/> 决定是否平滑过渡。</summary>
        private void SyncTargetAngle(bool animate)
        {
            _targetAngle = ValueToAngle(CurrentValue, _mode);
            if (!animate)
            {
                _displayAngle = _targetAngle;
                return;
            }
            EnsureAnimating();
        }

        /// <summary>确保动画定时器在跑（只在需要过渡时启动，空闲时不占 CPU）。</summary>
        private void EnsureAnimating()
        {
            if (_animTimer.Enabled) return;
            _lastTick = Environment.TickCount;
            _animTimer.Start();
        }

        /// <summary>
        /// 每帧把显示角向目标角靠拢（指数缓动）。
        /// <para>角度差先归一到 [-180,180]，否则从 350° 到 10° 会反着绕一大圈。</para>
        /// </summary>
        private void OnAnimTick(object sender, EventArgs e)
        {
            if (IsDisposed || !Visible)
            {
                _animTimer.Stop();
                return;
            }

            int now = Environment.TickCount;
            float dt = Math.Min(0.1f, (now - _lastTick) / 1000f);
            _lastTick = now;
            if (dt <= 0f) return;

            float diff = _targetAngle - _displayAngle;
            while (diff > 180f) diff -= 360f;
            while (diff < -180f) diff += 360f;

            if (Math.Abs(diff) < 0.3f)
            {
                _displayAngle = _targetAngle;
                _animTimer.Stop();
                Invalidate();
                return;
            }

            _displayAngle += diff * Math.Min(1f, dt * 16f);
            Invalidate();
        }

        private void RaiseValueChanged()
        {
            EventHandler h = ValueChanged;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); }
                catch { /* 宿主回调异常不阻断转盘绘制 */ }
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 鼠标 / 键盘
        // ────────────────────────────────────────────────────────────────

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            _dragging = true;
            Capture = true;
            _animTimer.Stop();      // 拖动时直接跟手，不要动画抢角度
            ApplyPoint(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            ApplyPoint(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_dragging) return;
            _dragging = false;
            Capture = false;
            // 松手后把指针平滑吸到"吸附后的值"上（值本身在 ApplyPoint 里已就近取整）
            SyncTargetAngle(true);
        }

        /// <summary>把鼠标位置换算成值并写回（拖动/单击共用）。</summary>
        private void ApplyPoint(Point p)
        {
            float cx = Width / 2f;
            float cy = Height / 2f;
            float dx = p.X - cx;
            float dy = p.Y - cy;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            float ringMid = (RingOuter + RingInner) / 2f;

            int v = HitTestValue(dx, dy, dist, ringMid, _mode);

            if (_mode == DialMode.Hour)
            {
                if (v == _hour) { _displayAngle = ValueToAngle(v, _mode); Invalidate(); return; }
                _hour = v;
            }
            else
            {
                if (v == _minute) { _displayAngle = ValueToAngle(v, _mode); Invalidate(); return; }
                _minute = v;
            }

            _displayAngle = ValueToAngle(v, _mode);   // 拖动时指针精确跟手
            Invalidate();
            RaiseValueChanged();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            // 方向键默认被 WinForms 当"焦点导航"吃掉，必须声明为输入键才能收到
            switch (keyData & Keys.KeyCode)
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
            int dir = 0;
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Down:
                    dir = -1;
                    break;
                case Keys.Right:
                case Keys.Up:
                    dir = 1;
                    break;
            }
            if (dir == 0) return;

            e.Handled = true;
            if (_mode == DialMode.Hour)
            {
                int v = _hour + dir;
                if (v < 0) v = 23;
                if (v > 23) v = 0;
                Hour = v;
            }
            else
            {
                int v = _minute + dir;
                if (v < 0) v = 59;
                if (v > 59) v = 0;
                Minute = v;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _animTimer.Stop(); _animTimer.Dispose(); } catch { }
                try { _fontNum.Dispose(); } catch { }
                try { _fontNumDim.Dispose(); } catch { }
                try { _fontTip.Dispose(); } catch { }
                try { _sfCenter.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
