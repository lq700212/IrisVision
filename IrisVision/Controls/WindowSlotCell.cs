// =========================================================================
// WindowSlotCell：窗口/点位配置矩阵里的"双层格子"（V2.18.21 新增）
//
// 【干什么】把 WindowPointForm 的每个窗口画成两层：
//   ① 底层 = 固定槽位：圆角卡片 + 左上角【窗口编号】徽标——编号永远不动，
//      明确告诉用户"这是第几号窗口，点位只是放在这个槽里的东西"；
//   ② 上层 = 可拖动的点位胶囊（"上相机·点位3"），左边有≡抓手，鼠标按住
//      整张卡片拖到另一格即交换点位（拖动逻辑在 WindowPointForm，本控件只负责
//      画"长什么样"与悬停/拖动/高亮状态）。
//
// 【为什么不用 KxPillButton】库内胶囊按钮只有一行 Text、且把 BackColor 当状态色，
// 画不出"固定序号 + 浮动点位胶囊"两层结构；而本界面要表达的正是"槽位固定、
// 点位可搬"，用两行文本（旧版 \r\n 拼字符串）会把两层语义糊在一起。
//
// 【视觉约定（简单易学优先）】
//   · 有点位：白卡片 + 左上角蓝徽标"窗口 N" + 中央浅蓝胶囊"上相机·点位3"；
//   · 空窗口：虚线圆角槽 + "拖入点位"灰字（空槽=等着放点位）；
//   · 禁用：整卡灰化、胶囊灰化（仍可拖，禁用状态跟随点位迁移）；
//   · 悬停：卡片提亮 + 边框变品牌蓝 + 胶囊上浮 2px + 阴影加深（"可以拿起来"的暗示）；
//   · 拖动中：源格胶囊变虚线"移动中"，目标格浅蓝底 + 呼吸边框；
//   · 交换完成：绿色底 + 呼吸边框（现场 OK=绿 的成功语义）。
//
// 【绘制红线（AGENTS.md V2.18.15/V2.18.16 实测结论，勿推翻）】
//   ① 自绘控件必须自己套 Region，否则四角外是"空洞"露黑角；
//   ② Region 与绘制路径必须完全一致（同尺寸/同半径），否则 1-bit 硬裁会把
//      抗锯齿描边切成锯齿；
//   ③ 描边画在"内缩 1px 的路径"上，整条描边落在 Region 内侧（UiRound.RoundStrokePath）；
//   ④ 纯色铺底用 SmoothingMode.None 会锐利，但圆角卡片必须抗锯齿——本控件四角
//      由 Region 裁、内部填充用抗锯齿，二者路径一致所以不会出脏边；
//   ⑤ 字体只 Dispose 自己 new 的副本：Control.Font 是父容器字体引用，绝不能释放
//      （V2.18.20 红线：释放父字体后 GroupBox/Label 必抛"参数无效"）。
//
// 【线程】只允许 UI 线程创建/绘制/改属性（WinForms 常规约束）。
// =========================================================================

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Controls
{
    /// <summary>
    /// 格子的"内容类型"（V2.18.21）。
    /// <para>Point=有相机点位（最常见）；Empty=空窗口（非自适下点位不够多出的槽位）；
    /// Disabled=该点位被停用（灰化，但仍可拖到别的窗口——禁用状态跟随点位迁移）。</para>
    /// </summary>
    public enum WindowSlotMode
    {
        /// <summary>有相机点位，可拖动换位。</summary>
        Point = 0,

        /// <summary>空窗口（未配置点位），可作为拖放目标（把点位搬进来），不能拖出。</summary>
        Empty = 1,

        /// <summary>该点位已停用（灰化显示），仍参与拖动（禁用跟随点位走）。</summary>
        Disabled = 2,
    }

    /// <summary>
    /// 格子的强调状态（V2.18.21）。优先级由 WindowPointForm.EmphasisFor 决定：
    /// 交换完成绿 &gt; 拖拽目标蓝 &gt; 普通选中黄 &gt; 无。
    /// </summary>
    public enum WindowSlotEmphasis
    {
        /// <summary>无强调（普通/悬停由控件自己处理）。</summary>
        None = 0,

        /// <summary>普通选中（浅黄）：【编辑点位】【禁用/启用】的定位高亮。</summary>
        Selected = 1,

        /// <summary>拖拽目标（浅蓝）：鼠标正悬停在这一格、松手即与源格交换。</summary>
        DropTarget = 2,

        /// <summary>交换完成（浅绿）：参与互换的两扇窗闪烁 1.6s。</summary>
        SwapDone = 3,
    }

    /// <summary>
    /// 窗口槽位格子（双层视觉 + 悬停/拖动状态绘制）。
    /// <para>本控件不含拖拽状态机——MouseDown/Move/Up 由 WindowPointForm 统一处理，
    /// 因为拖拽需要跨控件命中判断与全局 ghost，放在窗体里只有一份逻辑。</para>
    /// </summary>
    public sealed class WindowSlotCell : Control
    {
        // ────────────── 语义色（唯一事实源，WindowPointForm 的高亮判定复用）──────────────
        // 【为什么放这里】格子的"选中黄/目标蓝/完成绿"是控件视觉的一部分；
        // 窗体只决定"当前是哪一种状态"，具体色值由控件给，避免两边各写一套色值漂移。

        /// <summary>普通选中底色（浅黄）。</summary>
        public static readonly Color SelectedBack = Color.FromArgb(255, 240, 190);

        /// <summary>普通选中强调色（琥珀）。</summary>
        public static readonly Color SelectedAccent = Color.FromArgb(224, 168, 0);

        /// <summary>拖拽目标底色（浅蓝）。</summary>
        public static readonly Color DropBack = Color.FromArgb(214, 236, 255);

        /// <summary>拖拽目标强调色（品牌蓝）。</summary>
        public static readonly Color DropAccent = Color.FromArgb(47, 128, 237);

        /// <summary>交换完成底色（浅绿，现场 OK=绿）。</summary>
        public static readonly Color DoneBack = Color.FromArgb(214, 245, 214);

        /// <summary>交换完成强调色（深绿）。</summary>
        public static readonly Color DoneAccent = Color.FromArgb(46, 158, 62);

        /// <summary>卡片圆角半径（px）：格子约 94×66，8px 足够圆润又不"发鼓"。</summary>
        private const int CardRadius = 8;

        /// <summary>点位胶囊高度（px）。</summary>
        private const int PillHeight = 22;

        /// <summary>胶囊左侧抓手区宽度（px，三条短横）。</summary>
        private const int GripWidth = 13;

        // ────────────── 自建字体（只 Dispose 自己 new 的副本，见头注释红线⑤）──────────────
        private Font _fontBadge;    // 序号徽标：7.5pt Bold（比点位小一号，主次分明）
        private Font _fontPoint;    // 点位胶囊：8pt Bold

        // ────────────── 对外状态（由 WindowPointForm.RefreshCells 每次刷新写入）──────────────

        /// <summary>窗口序号（1 起），仅作 Tag 缺失时的兜底显示。</summary>
        public int WindowNumber { get; set; }

        /// <summary>序号徽标文本（"窗口 3" / "Windows 3"，由窗体按 I18n 算好）。</summary>
        public string BadgeText { get; set; }

        /// <summary>点位完整文本（"上相机·点位3"），胶囊放不下时自动降级到 ShortPointText。</summary>
        public string PointText { get; set; }

        /// <summary>点位短文本（"上·点3" / "U·P3"），窄格子放不下完整文本时的降级显示。</summary>
        public string ShortPointText { get; set; }

        /// <summary>空窗口提示文本（"空窗口（无点位）" / "Empty (no point)"）。</summary>
        public string EmptyText { get; set; }

        /// <summary>内容类型（点位 / 空窗口 / 禁用）。</summary>
        public WindowSlotMode Mode { get; set; }

        /// <summary>强调状态（选中 / 拖拽目标 / 交换完成）。</summary>
        public WindowSlotEmphasis Emphasis { get; set; }

        /// <summary>true=本格是当前拖动的源格（点位胶囊画成虚线"移动中"）。</summary>
        public bool IsDragSource { get; set; }

        /// <summary>呼吸相位 0~1（由窗体动画 Timer 驱动；只对目标格/完成格有意义）。</summary>
        public float Pulse { get; set; }

        /// <summary>鼠标是否悬停在本格（控件自己维护，MouseEnter/Leave 更新）。</summary>
        public bool Hovered { get; private set; }

        /// <summary>
        /// 点位胶囊的当前矩形（控件坐标）：窗体的拖拽命中判断可用来区分"按在胶囊上"，
        /// 也便于将来做"只能从胶囊拖"的收紧策略。
        /// </summary>
        public Rectangle PointPillBounds { get; private set; }

        public WindowSlotCell()
        {
            // 双缓冲 + 自绘：矩阵里 20~30 个格子，每次悬停只重绘自己，不会闪。
            SetStyle(ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw
                     | ControlStyles.Selectable, true);
            // 光标提示"这里可以按"；真正拖动时由窗体统一换成 SizeAll。
            Cursor = Cursors.Hand;
            // 默认空窗口文案兜底（窗体每次刷新都会覆盖，防设计期/测试期空白）
            EmptyText = I18n.T("空窗口（无点位）", "Empty (no point)");
            RebuildFonts();
        }

        // ────────────────────────────────────────────────────────────────────
        // 状态入口
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 一次性写入"内容 + 强调"并重绘（WindowPointForm.RefreshCells 每格调用一次）。
        /// <para>不在这里做 I18n 文本拼接：文案由窗体按当前语言算好传入，控件只管画，
        /// 这样同一份控件将来能被别的配置界面复用。</para>
        /// </summary>
        public void ApplyState(WindowSlotMode mode, string badgeText, string pointText,
            string shortPointText, string emptyText, WindowSlotEmphasis emphasis, bool dragSource)
        {
            Mode = mode;
            BadgeText = badgeText;
            PointText = pointText;
            ShortPointText = shortPointText;
            if (!string.IsNullOrEmpty(emptyText)) EmptyText = emptyText;
            Emphasis = emphasis;
            IsDragSource = dragSource;
            Invalidate();
        }

        /// <summary>更新呼吸相位（只重绘，不改变状态）。</summary>
        public void SetPulse(float pulse)
        {
            if (Math.Abs(Pulse - pulse) < 0.001f) return;
            Pulse = Math.Max(0f, Math.Min(1f, pulse));
            Invalidate();
        }

        // ────────────────────────────────────────────────────────────────────
        // 悬停
        // ────────────────────────────────────────────────────────────────────

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Hovered = false;
            Invalidate();
        }

        // ────────────────────────────────────────────────────────────────────
        // 字体 / Region 生命周期
        // ────────────────────────────────────────────────────────────────────

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            RebuildFonts();
        }

        /// <summary>
        /// 按当前 Font 的字体族重建两个自建字体副本。
        /// <para><b>所有权红线</b>：<see cref="Control.Font"/> 是父容器/设计器给的引用，
        /// 只能读它的 FontFamily、不能 Dispose 它；本方法只释放自己 new 的两个副本。</para>
        /// </summary>
        private void RebuildFonts()
        {
            Font src = Font;
            Font oldBadge = _fontBadge;
            Font oldPoint = _fontPoint;
            if (src != null)
            {
                try
                {
                    _fontBadge = new Font(src.FontFamily, 7.5f, FontStyle.Bold);
                    _fontPoint = new Font(src.FontFamily, 8f, FontStyle.Bold);
                }
                catch
                {
                    // 字体族异常（极端环境缺字体）：退回默认字体，绝不因画格子崩界面。
                    _fontBadge = new Font(FontFamily.GenericSansSerif, 7.5f, FontStyle.Bold);
                    _fontPoint = new Font(FontFamily.GenericSansSerif, 8f, FontStyle.Bold);
                }
            }
            oldBadge?.Dispose();
            oldPoint?.Dispose();
            Invalidate();
        }

        /// <summary>按当前控件尺寸重建圆角 Region（与绘制路径同尺寸/同半径，见头注释红线②）。</summary>
        private void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            Region old = Region;
            Region = UiRound.RoundRegion(Width, Height, false, CardRadius);
            old?.Dispose();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateRegion();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateRegion();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _fontBadge?.Dispose();
                _fontPoint?.Dispose();
                _fontBadge = null;
                _fontPoint = null;
                Region old = Region;
                Region = null;
                old?.Dispose();
            }
            base.Dispose(disposing);
        }

        // ────────────────────────────────────────────────────────────────────
        // 绘制
        // ────────────────────────────────────────────────────────────────────

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 4 || Height <= 4) return;
            Graphics g = e.Graphics;
            // 抗锯齿：圆角卡片/胶囊的弧线必须平滑（Region 已按同一路径裁剪）。
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            bool dark = AppTheme.IsDark;
            Rectangle card = new Rectangle(0, 0, Width, Height);

            // ① 卡片底（含强调/禁用/空窗/悬停分档）
            using (GraphicsPath path = UiRound.RoundPath(card, false, CardRadius))
            using (SolidBrush brush = new SolidBrush(ResolveCardBack(dark)))
            {
                g.FillPath(brush, path);
            }

            // ② 卡片描边（内缩 1px，避免被 Region 裁掉半条线）
            Color border = ResolveBorder(dark);
            float borderWidth = ResolveBorderWidth();
            using (GraphicsPath stroke = UiRound.RoundStrokePath(Width, Height, false, CardRadius, 1))
            using (Pen pen = new Pen(border, borderWidth))
            {
                pen.Alignment = PenAlignment.Center;
                g.DrawPath(pen, stroke);
            }

            // ③ 左上角固定序号徽标（永远不动 = 槽位语义）
            DrawBadge(g, dark);

            // ④ 下半部分：点位胶囊（可拖）或空槽位（等待拖入）
            if (Mode == WindowSlotMode.Empty)
                DrawEmptySlot(g, dark);
            else
                DrawPointPill(g, dark);
        }

        /// <summary>卡片底色：强调 &gt; 禁用 &gt; 空窗 &gt; 悬停 &gt; 普通。</summary>
        private Color ResolveCardBack(bool dark)
        {
            switch (Emphasis)
            {
                case WindowSlotEmphasis.Selected:
                    // 浅黄在深浅主题下都保持亮底 + 深字（与旧版语义色一致，可读性优先）
                    return SelectedBack;
                case WindowSlotEmphasis.DropTarget:
                    return Blend(DropBack, dark ? Color.FromArgb(74, 96, 122) : Color.White, Pulse * 0.22f);
                case WindowSlotEmphasis.SwapDone:
                    return Blend(DoneBack, dark ? Color.FromArgb(74, 110, 82) : Color.White, Pulse * 0.22f);
            }

            if (Mode == WindowSlotMode.Disabled)
                return dark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(228, 229, 232);

            if (Mode == WindowSlotMode.Empty)
                return dark ? Color.FromArgb(50, 50, 56) : Color.FromArgb(247, 248, 250);

            if (Hovered)
                return dark ? Color.FromArgb(72, 72, 80) : Color.FromArgb(238, 247, 255);

            return dark ? Color.FromArgb(60, 60, 66) : Color.White;
        }

        /// <summary>卡片描边色：强调色 &gt; 悬停品牌蓝 &gt; 禁用灰 &gt; 普通浅灰。</summary>
        private Color ResolveBorder(bool dark)
        {
            switch (Emphasis)
            {
                case WindowSlotEmphasis.Selected:
                    return SelectedAccent;
                case WindowSlotEmphasis.DropTarget:
                    return DropAccent;
                case WindowSlotEmphasis.SwapDone:
                    return DoneAccent;
            }

            if (Hovered) return AppTheme.PrimaryBlue;
            if (Mode == WindowSlotMode.Disabled)
                return dark ? Color.FromArgb(84, 84, 92) : Color.FromArgb(206, 207, 211);

            return dark ? Color.FromArgb(82, 82, 92) : Color.FromArgb(214, 220, 228);
        }

        /// <summary>卡片描边宽度：强调 2px，拖拽目标/交换完成带呼吸（最多 3px）。</summary>
        private float ResolveBorderWidth()
        {
            if (Emphasis == WindowSlotEmphasis.None) return 1f;
            if (Emphasis == WindowSlotEmphasis.DropTarget || Emphasis == WindowSlotEmphasis.SwapDone)
                return 2f + Pulse * 1.2f;
            return 2f;
        }

        /// <summary>左上角序号徽标：品牌蓝胶囊 + 白字（禁用时灰化）。</summary>
        private void DrawBadge(Graphics g, bool dark)
        {
            string text = string.IsNullOrEmpty(BadgeText)
                ? I18n.T("窗口 " + WindowNumber, "Windows " + WindowNumber)
                : BadgeText;
            Font font = _fontBadge ?? Font;
            if (font == null) return;

            Size textSize = TextRenderer.MeasureText(text, font,
                new Size(int.MaxValue, 40), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            int w = Math.Min(Width - 12, textSize.Width + 14);
            int h = 16;
            Rectangle rect = new Rectangle(8, 6, w, h);

            Color back = Mode == WindowSlotMode.Disabled
                ? (dark ? Color.FromArgb(96, 96, 102) : Color.FromArgb(158, 160, 165))
                : (dark ? Color.FromArgb(47, 110, 158) : AppTheme.PrimaryBlue);
            Color fore = Color.White;

            using (GraphicsPath path = UiRound.RoundPath(rect, false, 5))
            using (SolidBrush brush = new SolidBrush(back))
            {
                g.FillPath(brush, path);
            }

            // 徽标内文字：左右居中、垂直居中（NoPadding 保证 16px 高度里不偏下）
            TextRenderer.DrawText(g, text, font, rect, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        /// <summary>
        /// 点位胶囊：浅蓝底、左侧≡抓手；悬停上浮 2px + 阴影加深；拖动源画成虚线"移动中"。
        /// </summary>
        private void DrawPointPill(Graphics g, bool dark)
        {
            bool disabled = Mode == WindowSlotMode.Disabled;
            bool lift = Hovered && !IsDragSource;   // 悬停"拿得起来"的暗示

            // 位置：贴卡片底部，悬停上浮 2px
            int pillY = Height - PillHeight - 8 - (lift ? 2 : 0);
            int maxW = Math.Max(24, Width - 12);

            string caption = PickCaption(maxW, disabled);
            Font font = _fontPoint ?? Font;
            if (font == null) return;
            Size textSize = Measure(caption, font);

            int gripW = GripWidth;
            int wantW = textSize.Width + gripW + 12;
            int pillW = Math.Max(24, Math.Min(maxW, wantW));
            int pillX = (Width - pillW) / 2;
            Rectangle pill = new Rectangle(pillX, pillY, pillW, PillHeight);
            PointPillBounds = pill;

            if (IsDragSource)
            {
                // 拖动源：原位留一个虚线空槽 + "移动中"，表达"点位已被拿起"
                using (GraphicsPath path = UiRound.RoundPath(pill, true))
                using (Pen pen = new Pen(Color.FromArgb(150, 180, 210), 1.2f))
                {
                    pen.DashStyle = DashStyle.Dash;
                    pen.DashPattern = new float[] { 3f, 2f };
                    g.DrawPath(pen, path);
                }
                string moving = I18n.T("移动中", "Moving");
                TextRenderer.DrawText(g, moving, font, pill,
                    dark ? Color.FromArgb(150, 170, 190) : Color.FromArgb(150, 165, 180),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                return;
            }

            // 阴影：悬停时更深（浮起感），普通时极淡（只做层次）
            int shadowAlpha = lift ? 42 : 16;
            using (GraphicsPath shadow = UiRound.RoundPath(
                new Rectangle(pill.X, pill.Y + 2, pill.Width, pill.Height), true))
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(shadowAlpha, 20, 52, 86)))
            {
                g.FillPath(brush, shadow);
            }

            // 胶囊底
            Color pillBack;
            Color pillBorder;
            Color pillFore;
            if (disabled)
            {
                pillBack = dark ? Color.FromArgb(74, 74, 80) : Color.FromArgb(227, 228, 231);
                pillBorder = dark ? Color.FromArgb(94, 94, 102) : Color.FromArgb(198, 200, 205);
                pillFore = dark ? Color.FromArgb(170, 170, 176) : Color.FromArgb(140, 142, 148);
            }
            else if (lift)
            {
                pillBack = dark ? Color.FromArgb(58, 86, 116) : Color.FromArgb(228, 243, 255);
                pillBorder = AppTheme.PrimaryBlue;
                pillFore = dark ? Color.FromArgb(226, 242, 255) : Color.FromArgb(24, 78, 121);
            }
            else
            {
                pillBack = dark ? Color.FromArgb(51, 71, 92) : Color.FromArgb(234, 244, 255);
                pillBorder = dark ? Color.FromArgb(79, 124, 163) : Color.FromArgb(183, 215, 242);
                pillFore = dark ? Color.FromArgb(217, 236, 255) : Color.FromArgb(30, 78, 121);
            }

            using (GraphicsPath path = UiRound.RoundPath(pill, true))
            using (SolidBrush brush = new SolidBrush(pillBack))
            {
                g.FillPath(brush, path);
            }
            using (GraphicsPath stroke = UiRound.RoundPath(pill, true))
            using (Pen pen = new Pen(pillBorder, lift ? 1.6f : 1f))
            {
                g.DrawPath(pen, stroke);
            }

            // ≡ 抓手（三条圆角短横）：拖动提示，比文字"拖动"更省空间
            Color gripColor = disabled
                ? (dark ? Color.FromArgb(120, 120, 126) : Color.FromArgb(170, 172, 178))
                : (lift ? AppTheme.PrimaryBlue : (dark ? Color.FromArgb(140, 180, 215) : Color.FromArgb(110, 160, 205)));
            for (int i = 0; i < 3; i++)
            {
                Rectangle bar = new Rectangle(pill.X + 7, pill.Y + 6 + i * 5, 5, 2);
                using (GraphicsPath barPath = UiRound.RoundPath(bar, true))
                using (SolidBrush brush = new SolidBrush(gripColor))
                {
                    g.FillPath(brush, barPath);
                }
            }

            // 胶囊文字（抓手右侧区域，水平居中）
            Rectangle textRect = new Rectangle(pill.X + gripW, pill.Y, pill.Width - gripW - 6, pill.Height);
            TextRenderer.DrawText(g, caption, font, textRect, pillFore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        /// <summary>
        /// 空窗口槽位：虚线圆角框 + "拖入点位"。
        /// <para>悬停/被拖到上方时（DragTarget）虚线变蓝加粗，文字改成"放到这里"，
        /// 明确告诉用户"松手就把点位放进这个槽"。</para>
        /// </summary>
        private void DrawEmptySlot(Graphics g, bool dark)
        {
            int slotY = Height - PillHeight - 8;
            int maxW = Math.Max(30, Width - 12);
            int slotW = Math.Min(maxW, 104);
            Rectangle slot = new Rectangle((Width - slotW) / 2, slotY, slotW, PillHeight);
            PointPillBounds = slot;

            bool active = Emphasis == WindowSlotEmphasis.DropTarget;
            Color line = active
                ? DropAccent
                : (dark ? Color.FromArgb(104, 110, 120) : Color.FromArgb(184, 192, 202));
            float width = active ? 1.6f + Pulse * 0.8f : 1.1f;

            using (GraphicsPath path = UiRound.RoundPath(slot, false, 7))
            using (Pen pen = new Pen(line, width))
            {
                pen.DashStyle = DashStyle.Dash;
                pen.DashPattern = new float[] { 3f, 2f };
                g.DrawPath(pen, path);
            }

            string text = active
                ? I18n.T("放到这里", "Drop here")
                : (string.IsNullOrEmpty(EmptyText) ? I18n.T("空窗口（无点位）", "Empty (no point)") : EmptyText);
            Font font = _fontPoint ?? Font;
            if (font == null) return;
            Color fore = active
                ? DropAccent
                : (dark ? Color.FromArgb(150, 154, 162) : Color.FromArgb(150, 156, 166));
            TextRenderer.DrawText(g, text, font, slot, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        // ────────────────────────────────────────────────────────────────────
        // 小工具
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 选胶囊文案：优先完整文本；放不下退"短文本"；再放不下交给 DrawText 省略号。
        /// <para>【为什么做降级】格子宽度由矩阵等分决定（7 列时约 94px），
        /// "上相机·点位21" 在 8pt 下约 85px，加抓手/内边距就超宽；短文本
        /// "上·点21" 约 50px，保证现场能一眼分清是哪台相机的哪个点位。</para>
        /// </summary>
        private string PickCaption(int maxW, bool disabled)
        {
            string full = string.IsNullOrEmpty(PointText) ? "" : PointText;
            Font font = _fontPoint ?? Font;
            if (font == null) return full;

            int room = maxW - GripWidth - 12;
            if (Measure(full, font).Width <= room) return full;

            string shortText = string.IsNullOrEmpty(ShortPointText) ? full : ShortPointText;
            if (Measure(shortText, font).Width <= room) return shortText;

            return full;
        }

        private static Size Measure(string text, Font font)
        {
            if (string.IsNullOrEmpty(text) || font == null) return Size.Empty;
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, 60),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        /// <summary>把两个颜色按 t（0~1）线性混合，用于呼吸时的轻微明暗变化。</summary>
        private static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }
    }
}
