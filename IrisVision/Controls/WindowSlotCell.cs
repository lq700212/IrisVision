// =========================================================================
// WindowSlotCell：窗口/点位配置矩阵的格子（V2.18.21 引入，V2.18.25 定为"方块两行"）
//
// 【结构】左上角固定【窗口 N】徽标；右上角禁用/启用小按钮（V2.18.28）；下方方块两行：
//   第 1 行 = 相机名（上相机/下相机）      → 仅显示（V2.18.27 起不再有双击改点位）
//   第 2 行 = P001 · 点位1（程序号 · 点位号）→ 双击改程序号
//   点方块外/整格其余部分 = 拖拽换位
//
// 【V2.18.28 右上角禁用/启用小按钮】用户要求"每个小窗口右上角加一个窗口禁用的按钮标识，
//   点击禁用窗口，右键禁用保留"。设计要点：
//   ① 命中区是**纯计算**（DisableButtonBounds / HitDisableButton），不依赖"先绘制一次"
//      —— 布局完成即可点，探针也不会拿到上一帧的旧矩形；
//   ② 空窗口不画按钮（空窗口没有点位，禁用语义无意义，与右键入口的既有拦截一致）；
//   ③ 未禁用 = 红圈禁止符（点它=禁用，破坏性动作）；已禁用 = 绿圈对勾（点它=启用，
//      现场 OK=绿的成功语义），两态一眼可分；
//   ④ 符号全部自绘（圆环/斜线/对勾），**不用 ⊘/✓/✕ 等字符**——部分雅黑版本无字形
//      （V2.18.14 关闭钮踩过 U+2715 的坑）；
//   ⑤ 按钮区域不能和左上角徽标抢宽度：DrawBadge 的最大宽度已扣掉按钮区，长英文
//      "Windows 21" 走 EndEllipsis，绝不叠到按钮上。
//
// 【V2.18.27 用户要求：红框方块去掉悬停动效】相机名这一行双击"换点位"实际换不动
//   （窗口总数 = 点位条目和，候选恒剩自己），双击没反应、悬停却提亮，等于骗用户去点。
//   故：① 第 1 行双击改点位入口删除；② 整个方块的悬停动效全部去掉——不再上浮、
//   不再变底色/蓝边、两行都不再各自提亮。鼠标移上去任何视觉都不变（拖动时靠
//   DropTarget 强调提示，不依赖悬停）。
//
// 【为什么两行】格子约 94×90px，三项挤一行必须缩写（"上·点10 · 8"），现场难读；
//   分行后能完整显示"上相机""P001 · 点位1"。程序号仍与点位同块——它是点位的属性，
//   拖拽时一起走，分成两个框会暗示"程序号属于窗口"。
//
// 【V2.18.33 方块尺寸统一（用户实拍反馈"增加窗口后小方块压缩尺寸不协调"）】
//   旧版两套几何各算各的：点位方块 = "格子宽-12、高两行(约38)"，空窗口虚线框 = "固定 104×22"。
//   增加窗口后格子变矮变宽（22 窗 → 6×4，格子约 112×66），同一行里点位方块 38 高、
//   空窗口虚线框只有 22 高，方块还几乎撑满格子宽（宽高比 3:1）——看起来就是"被压扁"。
//   现在统一走 ResolvePillLayout：点位方块与空窗口虚线框**同宽同高同位**，宽度按 2.6 宽高比
//   反推并居中（不再撑满格子），高度夹在"两行文本所需 ~ 52px"之间；格子太矮放不下两行时
//   自动降级单行（"上相机 · P001 · 点位1"），绝不把两行文字硬压成一团。
//
// 【绘制红线】① 自绘控件必须自己套 Region；② Region 与绘制路径同尺寸同半径；
//   ③ 描边画在内缩 1px 的路径上；④ 圆角卡片要抗锯齿；⑤ 只 Dispose 自己 new 的字体副本
//   （释放父容器字体会让 GroupBox/Label 抛"参数无效"，V2.18.20 事故）。
//
// 【线程】只允许 UI 线程创建/绘制/改属性。
// =========================================================================


using System;
using System.Collections.Generic;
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
        /// <summary>无强调（普通）。</summary>
        None = 0,

        /// <summary>普通选中（浅黄）：单击选中的提示高亮（V2.18.28 起底部禁用按钮已删，不再用于按钮定位）。</summary>
        Selected = 1,

        /// <summary>拖拽目标（浅蓝）：鼠标正悬停在这一格、松手即与源格交换。</summary>
        DropTarget = 2,

        /// <summary>交换完成（浅绿）：参与互换的两扇窗闪烁 1.6s。</summary>
        SwapDone = 3,
    }

    /// <summary>
    /// 窗口槽位格子（双层视觉 + 拖拽状态绘制）。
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

        /// <summary>
        /// 方块左右呼吸边距（px，V2.18.33）：方块不再撑满格子宽度——宽格子里居中留白，
        /// 避免 6 列时被拉成"宽扁条"。
        /// </summary>
        private const int PillSidePad = 8;

        /// <summary>方块底边与卡片底边的距离（px，V2.18.33）。</summary>
        private const int PillBottomPad = 5;

        /// <summary>
        /// 方块目标宽高比（V2.18.33）：两行短文本不需要撑成扁条。按 2.6 反推宽度后，
        /// 6 列（格子约 112 宽）方块约 101×39、3 列（格子约 240 宽）约 91×36——
        /// 不同铺排下方块尺寸几乎一致，视觉不会"忽大忽小"。
        /// </summary>
        private const float PillAspect = 2.6f;

        /// <summary>方块与徽标区之间的最小间距（px，V2.18.33）。</summary>
        private const int PillBadgeGap = 2;

        /// <summary>方块左侧抓手区宽度（px，三条短横）。7 列时格子仅约 94px，
        /// 抓手每多 1px 就挤掉两行文字的可读空间。</summary>
        private const int GripWidth = 10;

        /// <summary>右上角禁用/启用小按钮边长（px）。16 = 与左上角序号徽标同高，视觉成对。</summary>
        private const int ToggleButtonSize = 16;

        /// <summary>小按钮距右缘 / 上缘的边距（px），与左上角徽标的 8/6 对称。</summary>
        private const int ToggleButtonMargin = 8;
        private const int ToggleButtonTop = 6;

        // ────────────── 自建字体（只 Dispose 自己 new 的副本，见头注释红线⑤）──────────────
        private Font _fontBadge;    // 序号徽标：7.5pt Bold（比点位小一号，主次分明）
        private Font _fontPoint;    // 点位方块文字：8pt Bold

        // ────────────── 对外状态（由 WindowPointForm.RefreshCells 每次刷新写入）──────────────

        /// <summary>窗口序号（1 起），仅作 Tag 缺失时的兜底显示。</summary>
        public int WindowNumber { get; set; }

        /// <summary>序号徽标文本（"窗口 3" / "Windows 3"，由窗体按 I18n 算好）。</summary>
        public string BadgeText { get; set; }

        /// <summary>点位完整文本（"上相机·点位3"，旧版兼容用），放不下时降级到 ShortPointText。</summary>
        public string PointText { get; set; }

        /// <summary>点位短文本（"上·点3" / "U·P3"），窄格子放不下完整文本时的降级显示。</summary>
        public string ShortPointText { get; set; }

        /// <summary>
        /// 第 1 行相机名（V2.18.25 方块两行定稿）："上相机" / "下相机"——由窗体按配置名算好传入。
        /// <para>为什么单独一行：格子只有约 94px 宽，相机名 + 程序号 + 点位号挤一行必然要缩写；
        /// 相机名独占一行后能完整显示"上相机/下相机"，一眼分清哪台相机。</para>
        /// </summary>
        public string CameraText { get; set; }

        /// <summary>相机短名（"上" / "下"），第 1 行放不下完整名时的降级显示。</summary>
        public string CameraShortText { get; set; }

        /// <summary>第 2 行的点位号文本（"点位1" / "Point 1"），V2.18.25 方块两行定稿。</summary>
        public string PointNumberText { get; set; }

        /// <summary>第 2 行的点位号短文本（"点1" / "P1"），窄格子降级显示。</summary>
        public string ShortPointNumberText { get; set; }

        /// <summary>空窗口提示文本（"空窗口（无点位）" / "Empty (no point)"）。</summary>
        public string EmptyText { get; set; }

        /// <summary>
        /// 程序号徽标文字（V2.18.25）："P2" / "—"（未配置）——由窗体按当前型号算好传入。
        /// <para>为什么由窗体算：程序号来自 <c>CameraConfig.ProgramsFor(型号)</c>，需要
        /// "相机 + 型号 + 点位"三元组才能查，那是业务逻辑，不该塞进绘制控件。</para>
        /// </summary>
        public string ProgramText { get; set; }

        /// <summary>该点位是否已配置相机程序号（V2.18.25）：false 时徽标画成灰虚线"未配置"。</summary>
        public bool ProgramConfigured { get; set; }

        /// <summary>
        /// 程序号标签的当前矩形（控件坐标，V2.18.25）。
        /// <para><b>程序号画在方块内部第 2 行</b>（"P001 · 点位1"）：程序号是点位的属性，
        /// 拖拽时两者一起走；分成两个框会暗示"程序号属于窗口"。</para>
        /// <para>窗体用它做命中判定：点这里 = 改该点位的程序号；
        /// <see cref="Rectangle.Empty"/> 表示本格没画（空窗口）。</para>
        /// </summary>
        public Rectangle ProgramBadgeBounds { get; private set; }

        /// <summary>
        /// 点位文字区域的当前矩形（控件坐标，V2.18.25）。
        /// <para><b>V2.18.27 起仅作布局信息</b>：第 1 行相机名不再有双击入口
        /// （换点位请直接拖拽方块），本矩形仍由绘制过程登记，供探针校验
        /// "两行都在方块内、上下不重叠"，不参与鼠标命中判定。
        /// <see cref="Rectangle.Empty"/> 表示空窗口。</para>
        /// </summary>
        public Rectangle PointLabelBounds { get; private set; }

        /// <summary>内容类型（点位 / 空窗口 / 禁用）。</summary>
        public WindowSlotMode Mode { get; set; }

        /// <summary>强调状态（选中 / 拖拽目标 / 交换完成）。</summary>
        public WindowSlotEmphasis Emphasis { get; set; }

        /// <summary>true=本格是当前拖动的源格（V2.18.25：保持原样绘制，不再变虚线"移动中"）。</summary>
        public bool IsDragSource { get; set; }

        /// <summary>呼吸相位 0~1（由窗体动画 Timer 驱动；只对目标格/完成格有意义）。</summary>
        public float Pulse { get; set; }

        /// <summary>
        /// 点位方块的当前矩形（控件坐标）：窗体的拖拽命中判断用它区分"按在方块上"，
        /// 也便于将来做"只能从方块拖"的收紧策略。
        /// </summary>
        public Rectangle PointPillBounds { get; private set; }

        /// <summary>
        /// 右上角禁用/启用小按钮的矩形（控件坐标，V2.18.28）。
        /// <para><b>纯计算、不依赖绘制</b>：由当前尺寸 + 内容类型直接算，布局完成即可命中，
        /// 不会出现"刚建好还没画、矩形是上一帧/空"的竞态。</para>
        /// <para><see cref="Rectangle.Empty"/> = 本格不画按钮（空窗口没有点位，禁用语义不成立；
        /// 格子过小时也不画，避免盖住内容）。</para>
        /// </summary>
        public Rectangle DisableButtonBounds
        {
            get
            {
                if (Mode == WindowSlotMode.Empty) return Rectangle.Empty;
                if (Width < ToggleButtonSize + 40 || Height < ToggleButtonSize + 20)
                    return Rectangle.Empty;
                return new Rectangle(
                    Width - ToggleButtonMargin - ToggleButtonSize,
                    ToggleButtonTop,
                    ToggleButtonSize,
                    ToggleButtonSize);
            }
        }

        /// <summary>
        /// 判断某个控件坐标点是否落在右上角禁用/启用小按钮上（V2.18.28）。
        /// <para>窗体在 <c>OnCellMouseDown</c> 里先问这一句：命中就切换启用状态并直接返回，
        /// 不再进入拖拽状态机（点按钮 ≠ 按方块）。</para>
        /// </summary>
        public bool HitDisableButton(Point point)
        {
            Rectangle r = DisableButtonBounds;
            return !r.IsEmpty && r.Contains(point);
        }

        public WindowSlotCell()
        {
            // 双缓冲 + 自绘：矩阵里 20~30 个格子，重绘只画自己，不会闪。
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
            // 旧签名（无程序号）→ 程序徽标不画，行为与 V2.18.21 完全一致。
            ApplyState(mode, badgeText, pointText, shortPointText, emptyText, emphasis, dragSource,
                null, false);
        }

        /// <summary>
        /// 带"相机名 + 程序号 + 点位号"的重载（V2.18.25 方块两行定稿）。
        /// <para>方块内两行：第 1 行相机名（<paramref name="cameraText"/>）、
        /// 第 2 行"程序号 · 点位号"（<paramref name="programText"/> + <paramref name="pointNumberText"/>）。
        /// programConfigured=false 表示该点位还没配程序号，第 2 行画灰字"未配"。</para>
        /// </summary>
        public void ApplyState(WindowSlotMode mode, string badgeText, string pointText,
            string shortPointText, string emptyText, WindowSlotEmphasis emphasis, bool dragSource,
            string programText, bool programConfigured,
            string cameraText, string cameraShortText,
            string pointNumberText, string shortPointNumberText)
        {
            Mode = mode;
            BadgeText = badgeText;
            PointText = pointText;
            ShortPointText = shortPointText;
            if (!string.IsNullOrEmpty(emptyText)) EmptyText = emptyText;
            Emphasis = emphasis;
            IsDragSource = dragSource;
            ProgramText = programText;
            ProgramConfigured = programConfigured;
            CameraText = cameraText;
            CameraShortText = cameraShortText;
            PointNumberText = pointNumberText;
            ShortPointNumberText = shortPointNumberText;
            Invalidate();
        }

        /// <summary>
        /// 带"相机程序号"的重载（V2.18.25 中间形态，保留兼容）：
        /// 只给程序号不给相机名时，把 PointText 当相机名用（旧调用方不至于画出空方块）。
        /// </summary>
        public void ApplyState(WindowSlotMode mode, string badgeText, string pointText,
            string shortPointText, string emptyText, WindowSlotEmphasis emphasis, bool dragSource,
            string programText, bool programConfigured)
        {
            // 从 "上相机·点位3" 里切出相机名与点位号，喂给新的方块两行渲染。
            string cam = pointText ?? "";
            string pointNo = "";
            int dot = cam.LastIndexOf('·');
            if (dot >= 0)
            {
                pointNo = cam.Substring(dot + 1).Trim();
                cam = cam.Substring(0, dot).Trim();
            }
            ApplyState(mode, badgeText, pointText, shortPointText, emptyText, emphasis, dragSource,
                programText, programConfigured,
                cam, shortPointText, pointNo, pointNo);
        }

        /// <summary>更新呼吸相位（只重绘，不改变状态）。</summary>
        public void SetPulse(float pulse)
        {
            if (Math.Abs(Pulse - pulse) < 0.001f) return;
            Pulse = Math.Max(0f, Math.Min(1f, pulse));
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
            // 抗锯齿：圆角卡片/方块的弧线必须平滑（Region 已按同一路径裁剪）。
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            bool dark = AppTheme.IsDark;
            Rectangle card = new Rectangle(0, 0, Width, Height);

            // ① 卡片底（强调/禁用/空窗分档）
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

            // ③-b 右上角禁用/启用小按钮（V2.18.28）：空窗口不画（DisableButtonBounds 为空）。
            //     注意它不属于"点位方块"，拖拽源格方块留空时按钮仍保留（槽位的操作入口）。
            DrawDisableButton(g, dark);

            // ④ 下半部分：点位方块（可拖，**程序号画在方块内部第 2 行**）
            //    为什么不做成两个独立块：程序号是点位的属性，拖拽时两者本来就一起走——
            //    分成两个框会暗示"程序号属于窗口"，并让用户在"拖点位"和"改程序"之间
            //    以为是两个不同的东西。画进同一个方块，视觉上就是"这颗点位带着它的程序号"。
            // 【拖拽源格留空】V2.18.25：方块已被"拿起来"跟着鼠标走了，原位再画一份
            // 会出现"一个点位同时出现在两处"的错觉（用户实拍反馈"不协调"）。
            // 这里直接跳过方块绘制，只留空槽位底 + 序号徽标，语义就是"这颗点位正在空中"。
            if (IsDragSource)
            {
                // 命中区一并清空：源格此刻没有可点的方块，避免"点了看不见的东西还弹窗"。
                PointPillBounds = Rectangle.Empty;
                PointLabelBounds = Rectangle.Empty;
                ProgramBadgeBounds = Rectangle.Empty;
                return;
            }
            if (Mode == WindowSlotMode.Empty)
                DrawEmptySlot(g, dark);
            else
                DrawPointPill(g, dark);
        }

        /// <summary>卡片底色：强调 &gt; 禁用 &gt; 空窗 &gt; 普通（V2.18.27 起无悬停档）。</summary>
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

            return dark ? Color.FromArgb(60, 60, 66) : Color.White;
        }

        /// <summary>卡片描边色：强调色 &gt; 禁用灰 &gt; 普通浅灰（V2.18.27 起无悬停蓝边）。</summary>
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

        /// <summary>左上角序号徽标：品牌蓝圆角底 + 白字（禁用时灰化）。</summary>
        private void DrawBadge(Graphics g, bool dark)
        {
            string text = string.IsNullOrEmpty(BadgeText)
                ? I18n.T("窗口 " + WindowNumber, "Windows " + WindowNumber)
                : BadgeText;
            Font font = _fontBadge ?? Font;
            if (font == null) return;

            Size textSize = TextRenderer.MeasureText(text, font,
                new Size(int.MaxValue, 40), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            // 右上角有禁用/启用小按钮（V2.18.28）：徽标最大宽度必须扣掉按钮区，
            // 否则英文长徽标（"Windows 21"）会压到按钮上。放不下时走 EndEllipsis。
            int reservedRight = ToggleButtonSize + ToggleButtonMargin + 4;
            int maxBadgeW = Math.Max(20, Width - 8 - reservedRight);
            int w = Math.Min(maxBadgeW, textSize.Width + 14);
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
        /// 右上角禁用/启用小按钮（V2.18.28）。
        /// <para>未禁用 = 红圈禁止符（⊘ 自绘圆环+斜线，提示"点我禁用"）；已禁用 = 绿圈对勾
        /// （提示"点我启用"，现场 OK=绿的成功语义）。符号全部用线画，不依赖特殊字符字形。</para>
        /// <para>为什么用红/绿两色而不是统一灰色：禁用是破坏性动作、启用是恢复动作，
        /// 两态同形同色会让用户点错；颜色 + 符号双重区分，扫一眼就知道当前是哪种状态。</para>
        /// </summary>
        private void DrawDisableButton(Graphics g, bool dark)
        {
            Rectangle r = DisableButtonBounds;
            if (r.IsEmpty) return;

            bool disabled = Mode == WindowSlotMode.Disabled;
            Color back, border, glyph;
            if (disabled)
            {
                // 已禁用 → 绿色"启用"按钮
                back = dark ? Color.FromArgb(40, 68, 48) : Color.FromArgb(233, 248, 237);
                border = dark ? Color.FromArgb(78, 156, 96) : Color.FromArgb(52, 158, 74);
                glyph = dark ? Color.FromArgb(140, 224, 162) : Color.FromArgb(34, 132, 52);
            }
            else
            {
                // 未禁用 → 红色"禁用"按钮
                back = dark ? Color.FromArgb(74, 44, 46) : Color.FromArgb(255, 240, 240);
                border = dark ? Color.FromArgb(168, 86, 88) : Color.FromArgb(216, 88, 88);
                glyph = dark ? Color.FromArgb(242, 160, 162) : Color.FromArgb(196, 52, 52);
            }

            // 圆形底 + 1px 描边（半径=半边长，胶囊分支）
            using (GraphicsPath path = UiRound.RoundPath(r, true, r.Width / 2))
            using (SolidBrush brush = new SolidBrush(back))
            {
                g.FillPath(brush, path);
            }
            using (GraphicsPath stroke = UiRound.RoundPath(r, true, r.Width / 2))
            using (Pen pen = new Pen(border, 1f))
            {
                g.DrawPath(pen, stroke);
            }

            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using (Pen pen = new Pen(glyph, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (disabled)
                {
                    // 对勾：左下 → 底 → 右上
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - 4.2f, cy + 0.2f),
                        new PointF(cx - 1.2f, cy + 3.2f),
                        new PointF(cx + 4.4f, cy - 3.2f),
                    });
                }
                else
                {
                    // 禁止符：圆环 + 45° 斜线
                    g.DrawEllipse(pen, cx - 4.6f, cy - 4.6f, 9.2f, 9.2f);
                    g.DrawLine(pen, cx - 3.3f, cy + 3.3f, cx + 3.3f, cy - 3.3f);
                }
            }
        }

        /// <summary>
        /// 方块统一几何（V2.18.33）：点位方块与空窗口虚线框共用同一个矩形，视觉才整齐。
        /// <para>【规则】① 左右各留 8px，宽度按宽高比 2.6 反推并居中（宽格子不拉成扁条）；
        /// ② 高度 = 徽标下方可用高度内、夹在"两行文本所需 ~ 52px"之间；
        /// ③ 格子太矮放不下两行 → <paramref name="compact"/>=true，降级单行紧凑显示；
        /// ④ 方块在可用区里垂直居中，底部只留 5px。</para>
        /// </summary>
        private void ResolvePillLayout(out Rectangle pill, out bool compact)
        {
            int maxW = Math.Max(24, Width - PillSidePad * 2);
            Font font = _fontPoint ?? Font;
            int lineH = (font != null ? font.Height : 14) + 1;
            int needH = lineH * 2 + 4;                              // 两行 + 上下各 2px 内边距
            int badgeBottom = ToggleButtonTop + ToggleButtonSize;   // 徽标区底部（6+16=22）
            int availTop = badgeBottom + PillBadgeGap;
            int availH = Height - availTop - PillBottomPad;

            if (availH < needH)
            {
                // 格子太矮（窗口多、行数多）：两行会挤成一团 → 单行紧凑显示。
                compact = true;
                int h = Math.Min(lineH + 6, Math.Max(10, availH));
                int hStep = h - h % 4;                  // 与两行分支同口径：4px 档位防跨行抖动
                if (hStep >= 12) h = hStep;
                pill = new Rectangle((Width - maxW) / 2, Height - h - PillBottomPad, maxW, h);
                return;
            }

            compact = false;
            // 先按"可用高度"和"宽高比"取小者，再夹在 [两行所需, 52] 之间：
            //   - 6×4（格子约 112×66）→ 高约 39、宽约 101，不再撑满 112 宽；
            //   - 3×7（格子约 107×93）→ 高 36、宽 91，与 6×4 视觉尺寸几乎一致；
            //   - 4×3（格子约 202×100）→ 高 52、宽 135，更大但不至于像横幅。
            int targetH = Math.Min(availH, (int)Math.Round(maxW / PillAspect));
            int pillH = Math.Min(Math.Max(needH, Math.Min(targetH, 52)), availH);
            // V2.18.33：高度按 4px 档位向下取整——TableLayoutPanel 按百分比分行，相邻行高会差 2px
            // （实测 22 窗 6×4：格子 128×65 与 128×67，不取整时方块 36/38 忽高忽低）。
            // 取整后同矩阵内所有方块同高；若取整会低于两行所需，则保 needH（格子已很矮，优先文字不被裁）。
            int pillStep = pillH - pillH % 4;
            if (pillStep >= needH) pillH = pillStep;
            int pillW = Math.Min(maxW, (int)Math.Round(pillH * PillAspect));
            int pillY = availTop + Math.Max(0, (availH - pillH) / 2);   // 可用区内垂直居中
            pill = new Rectangle((Width - pillW) / 2, pillY, pillW, pillH);
        }

        /// <summary>
        /// 点位方块（V2.18.25，V2.18.27 去掉悬停动效；V2.18.33 统一几何）：两行——第 1 行相机名
        /// （仅显示）、第 2 行"P001 · 点位1"；点方块外/其余部分拖拽换位。
        /// <para>命中区登记在 PointLabelBounds（仅布局）/ ProgramBadgeBounds（双击程序号区）；
        /// 格子太矮时降级单行，两段都登记整行（双击整格仍可编辑）。</para>
        /// <para><b>V2.18.27</b>：不再有 Hovered 上浮/变色/蓝边，两行也不再各自提亮——
        /// 用户明确要求"红框方块鼠标悬停动效也不要有"（相机名那行双击换点位换不动、没意义）。</para>
        /// </summary>
        private void DrawPointPill(Graphics g, bool dark)
        {
            bool disabled = Mode == WindowSlotMode.Disabled;

            Font font = _fontPoint ?? Font;
            Font smallFont = _fontBadge ?? font;
            if (font == null) return;

            ResolvePillLayout(out Rectangle block, out bool compact);
            PointPillBounds = block;
            PointLabelBounds = Rectangle.Empty;
            ProgramBadgeBounds = Rectangle.Empty;

            // ── 方块底 + 描边（浅蓝底；固定样式，不随鼠标变化）──
            Color back, border, fore, subFore;
            if (disabled)
            {
                back = dark ? Color.FromArgb(74, 74, 80) : Color.FromArgb(227, 228, 231);
                border = dark ? Color.FromArgb(94, 94, 102) : Color.FromArgb(198, 200, 205);
                fore = dark ? Color.FromArgb(170, 170, 176) : Color.FromArgb(140, 142, 148);
                subFore = dark ? Color.FromArgb(150, 150, 156) : Color.FromArgb(150, 152, 158);
            }
            else
            {
                back = dark ? Color.FromArgb(51, 71, 92) : Color.FromArgb(234, 244, 255);
                border = dark ? Color.FromArgb(79, 124, 163) : Color.FromArgb(183, 215, 242);
                fore = dark ? Color.FromArgb(217, 236, 255) : Color.FromArgb(30, 78, 121);
                subFore = dark ? Color.FromArgb(150, 205, 245) : Color.FromArgb(18, 76, 128);
            }

            using (GraphicsPath path = UiRound.RoundPath(block, false, 6))
            using (SolidBrush brush = new SolidBrush(back))
            {
                g.FillPath(brush, path);
            }
            using (GraphicsPath stroke = UiRound.RoundPath(block, false, 6))
            using (Pen pen = new Pen(border, 1f))
            {
                g.DrawPath(pen, stroke);
            }

            if (compact)
            {
                // 单行紧凑（V2.18.33）：格子太矮时把"相机 · 程序号 · 点位号"并成一行，
                // 逐级缩写；双击整格仍可编辑（两段命中区都登记整行）。
                Rectangle line = new Rectangle(block.X + 3, block.Y + 1,
                    Math.Max(1, block.Width - 6), Math.Max(1, block.Height - 2));
                PointLabelBounds = line;
                ProgramBadgeBounds = line;
                string compactText = BuildCompactLine(line.Width, smallFont);
                TextRenderer.DrawText(g, compactText, smallFont ?? font, line, subFore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }

            // ── 两行上下均分（V2.18.33）：不再让第 2 行贴底、第 1 行按字体高度硬排 ──
            int innerTop = block.Y + 3;
            int innerH = Math.Max(2, block.Height - 6);
            int line1H = innerH / 2;
            Rectangle line1 = new Rectangle(block.X + 3, innerTop, block.Width - 6, line1H);
            Rectangle line2 = new Rectangle(block.X + 3, innerTop + line1H,
                block.Width - 6, innerH - line1H);
            PointLabelBounds = line1;
            ProgramBadgeBounds = line2;

            // ── 第 1 行：相机名（仅显示，双击不改点位，见 V2.18.27 说明）──
            string camLine = PickCameraLine(line1.Width, font);
            TextRenderer.DrawText(g, camLine, font, line1, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            // ── 第 2 行：程序号 · 点位（双击整格 = 编辑）──
            string progLine = BuildProgramLine(line2.Width, smallFont);
            TextRenderer.DrawText(g, progLine, smallFont ?? font, line2, subFore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        /// <summary>
        /// 紧凑单行文案（V2.18.33）：格子太矮时的降级显示"上相机 · P001 · 点位1"。
        /// <para>逐级缩写：完整 → 短相机名 + 短点位 → 程序号+点位 → 只留点位。
        /// 程序号优先保留（现场靠它核对相机程序），实在放不下才只显示点位。</para>
        /// </summary>
        private string BuildCompactLine(int maxW, Font font)
        {
            if (font == null) return "";
            string camFull = CameraText ?? "";
            string camShort = string.IsNullOrEmpty(CameraShortText) ? camFull : CameraShortText;
            string prog = ProgramText ?? "";
            string pointFull = PointNumberText ?? "";
            string pointShort = string.IsNullOrEmpty(ShortPointNumberText) ? pointFull : ShortPointNumberText;
            string sep = " · ";

            string[] candidates =
            {
                camFull + sep + prog + sep + pointFull,
                camShort + sep + prog + sep + pointShort,
                NarrowProgramLabel(prog) + sep + pointShort,
                pointShort,
            };
            foreach (var c in candidates)
                if (!string.IsNullOrEmpty(c) && Measure(c, font).Width <= maxW) return c;
            return candidates[0];
        }

        /// <summary>第 1 行文案：完整相机名放不下时退短名（"上相机"→"上"）。</summary>
        private string PickCameraLine(int maxW, Font font)
        {
            string full = string.IsNullOrEmpty(CameraText) ? "" : CameraText;
            if (full.Length == 0 || font == null) return full;
            if (Measure(full, font).Width <= maxW) return full;
            string shortName = string.IsNullOrEmpty(CameraShortText) ? full : CameraShortText;
            if (Measure(shortName, font).Width <= maxW) return shortName;
            return full;
        }

        /// <summary>第 2 行文案："程序号 · 点位号"（如 "P001 · 点位1"）；宽度不够逐级缩写，程序号优先保留。</summary>
        private string BuildProgramLine(int maxW, Font font)
        {
            if (font == null) return "";
            string prog = string.IsNullOrEmpty(ProgramText) ? "" : ProgramText;
            string pointNo = PointNumberText ?? "";
            // 未配置时 ProgramText 是"未配"/"None"（由窗体给），照样参与排版
            string sep = " · ";

            string[] candidates =
            {
                prog + sep + pointNo,                                   // P001 · 点位1
                NarrowProgramLabel(prog) + sep + ShortPointNumberText,   // P1 · 点1
                NarrowProgramLabel(prog) + "·" + PointNumberText,        // P1·1
                ShortPointNumberText,                                    // 点1（极端：程序号挤不下）
            };
            foreach (var c in candidates)
            {
                if (string.IsNullOrEmpty(c)) continue;
                if (Measure(c, font).Width <= maxW) return c;
            }
            return candidates[0];
        }


        /// <summary>
        /// 空窗口槽位：虚线圆角框 + "空窗口（无点位）"。
        /// <para><b>V2.18.33</b>：与点位方块**同宽同高同位**（旧版固定 104×22，比点位方块矮一半，
        /// 增加窗口后同一行里大小不一，用户实拍反馈"不协调"）。</para>
        /// <para>被拖到上方时（DragTarget）虚线变蓝加粗，文字改成"放到这里"，
        /// 明确告诉用户"松手就把点位放进这个槽"。</para>
        /// </summary>
        private void DrawEmptySlot(Graphics g, bool dark)
        {
            ResolvePillLayout(out Rectangle slot, out bool compact);
            PointPillBounds = slot;

            bool active = Emphasis == WindowSlotEmphasis.DropTarget;
            Color line = active
                ? DropAccent
                : (dark ? Color.FromArgb(104, 110, 120) : Color.FromArgb(184, 192, 202));
            float width = active ? 1.6f + Pulse * 0.8f : 1.1f;

            using (GraphicsPath path = UiRound.RoundPath(slot, false, 6))
            using (Pen pen = new Pen(line, width))
            {
                pen.DashStyle = DashStyle.Dash;
                pen.DashPattern = new float[] { 3f, 2f };
                g.DrawPath(pen, path);
            }

            string text = active
                ? I18n.T("放到这里", "Drop here")
                : (string.IsNullOrEmpty(EmptyText) ? I18n.T("空窗口（无点位）", "Empty (no point)") : EmptyText);
            Font font = compact ? (_fontBadge ?? _fontPoint ?? Font) : (_fontPoint ?? Font);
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
        /// 程序号的"最窄形式"（V2.18.25）：去掉 "P" 前缀只留数字（"P12" → "12"），
        /// 未配置时用单个短横 "–"。用于窄格子里保住"程序号可见"（见 DrawPointPill 三级择优）。
        /// </summary>
        private static string NarrowProgramLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return "";
            // 已配置格式固定是 "P" + 数字；未配置是 "未配"/"None" → 统一缩成 "–"
            if (label.Length > 1 && (label[0] == 'P' || label[0] == 'p')) return label.Substring(1);
            return "–";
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
