using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace IrisVision.Controls
{
    /// <summary>
    /// 输入框内嵌"下拉箭头"按钮（V2.18.68 新增，首个使用者 = 登录框的用户名输入框）。
    ///
    /// 【干什么】贴在 <see cref="Kaleidoscope.UI.WinForms.KxPillInputConverter"/> 套壳输入框的
    /// 右端圆角内侧（文本框右缘之外、壳右缘之内），点一下由宿主弹出候选列表
    /// （登录框用它列"登录过的账号"，点选即回填）。
    ///
    /// 【界面位置（相对套壳输入框）】
    /// ┌──────────────────────────────────────────┐  ← 壳（KxPillShell，圆角 34 高）
    /// │  账号文本…                       ▼        │  ← 文本框（内缩 19px）+ 本箭头
    /// └──────────────────────────────────────────┘     箭头距壳右缘 4px、垂直居中
    ///
    /// 【为什么不用库里的 KxPillComboBox 整体替换】
    /// 登录框的 txtUser 已挂了宿主事件/焦点/Tab 顺序/数据回填，整体换控件会让这些引用全部脱钩
    /// （C# 禁读事件、无法转接）；套壳方案只"垫一个外壳"，TextBox 原地保留，本控件再叠一个
    /// 小箭头即可获得同样的下拉观感，改动面最小、零回归风险。
    ///
    /// 【为什么挂在壳的父容器上、而不是塞进壳里】
    /// ① 壳（KxPillShell）带圆角 Region，Region 是 1-bit 硬裁剪，子控件会被四角切成直角/裁掉；
    /// ② 库控件内部不宜挂宿主的业务子控件（换肤/布局都由库接管，行为不可控）。
    /// 所以本控件与壳平级放在 <c>pnlLogin</c> 里，宿主负责 <c>BringToFront()</c> 保证压在最上层。
    ///
    /// 【几何为什么抽成静态纯函数 <see cref="ComputeBounds"/>】
    /// ① 运行时位置必须按"壳/文本框缩放后的实际 Bounds"现算（UiLayout.FitDialog 会整窗 Scale，
    ///    设计器里写死的坐标在 0.8~1.25 倍下都会偏）；
    /// ② 抽成纯函数后 TestRunner / UiProbe 可以直接断言"箭头落在文本框右侧、壳右端圆角内、
    ///    垂直居中"，不需要开窗体，也不会因为"无登录历史时箭头隐藏"导致探针测不到几何。
    ///
    /// 【绘制红线】
    /// ① <b>OnPaint 开头必须铺自己的实底</b>（<see cref="Control.BackColor"/>，由宿主同步成
    ///    "输入框壳的底色"）：箭头贴在壳的圆角区上，透明绘制会透出双缓冲位图的未初始化内容
    ///    （脏灰蓝色，同 AGENTS.md 的"按钮边缘杂色"红线）。注意<b>不能铺父面板色</b>——
    ///    深色主题下库的输入框底（10,19,34）与面板底（51,51,55）不是同一个值，铺错会出现一块色差。
    /// ② 三角形用 AA 填充（斜边需要抗锯齿），但铺底必须用 <see cref="Graphics.Clear"/>（不经过 AA）。
    /// ③ 控件无文字：<b>必须由宿主挂 ToolTip + 设 AccessibleName</b>（可发现性，参考
    ///    <see cref="CircleAddButton"/> 的红线），本控件自己 new ToolTip 会泄漏。
    ///
    /// 【线程】UI 线程构造与使用（WinForms 常规纪律）。
    /// </summary>
    public class InputDropdownArrow : Control
    {
        /// <summary>常态箭头色（默认中灰 100,100,100；宿主按主题刷成 TextSecondary）。</summary>
        private Color _arrowColor = Color.FromArgb(100, 100, 100);

        /// <summary>悬停/按下箭头色（默认品牌蓝，提示"可点"；宿主可覆盖）。</summary>
        private Color _hoverArrowColor = Color.FromArgb(52, 152, 219);

        /// <summary>鼠标是否悬停在本控件上（自绘控件自己维护，用于换箭头的颜色）。</summary>
        private bool _hovered;

        public InputDropdownArrow()
        {
            // 双缓冲 + 自绘 + 尺寸变化重绘：小控件高频悬停切换，闪烁会非常明显。
            SetStyle(ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.UserPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);

            // 与库内 KxCloseButton 同口径：辅助入口不进 Tab 序列（Tab 仍走 账号 → 密码 → 复选框 → 按钮）；
            // 但保留 AccessibleName（宿主按语言设置），读屏/自动化仍能认出它。
            TabStop = false;
            Cursor = Cursors.Hand;

            // 视觉语义：这是"弹出下拉"的按钮，读屏软件据此播报。
            AccessibleRole = AccessibleRole.ButtonDropDown;

            // 设计态底色 = 浅色输入框壳（V1.3.1 库 InputBg 250,250,255 的近白）；
            // 运行时宿主 Layout 会同步成壳的真实底色（深浅主题都一致）。
            BackColor = Color.FromArgb(250, 250, 255);
        }

        /// <summary>常态箭头色（宿主在 ApplyTheme 里按主题设置）。</summary>
        public Color ArrowColor
        {
            get { return _arrowColor; }
            set
            {
                if (_arrowColor.ToArgb() == value.ToArgb()) return;
                _arrowColor = value;
                Invalidate();
            }
        }

        /// <summary>悬停/按下时的箭头色（默认品牌蓝；宿主可按主题覆盖）。</summary>
        public Color HoverArrowColor
        {
            get { return _hoverArrowColor; }
            set
            {
                if (_hoverArrowColor.ToArgb() == value.ToArgb()) return;
                _hoverArrowColor = value;
                Invalidate();
            }
        }

        /// <summary>
        /// 计算箭头在"套壳输入框"里的落点（纯函数，运行时与回归用例共用）。
        /// <para>规则：</para>
        /// <para>① 边长 = 壳高的 40%（设计态 34 → 14px；1.25 倍 42 → 17px），夹在 12~20px；</para>
        /// <para>② 右缘距壳右缘 = 壳高的 12%（设计态 4px），至少 3px——落在壳右端圆角以内；</para>
        /// <para>③ 左缘不得小于文本框右缘——绝不压住文字输入区；</para>
        /// <para>④ 垂直方向与壳中心对齐（上下留白相等）。</para>
        /// <para>壳比箭头还窄、或矩形非法时返回 <see cref="Rectangle.Empty"/>（宿主据此隐藏）。</para>
        /// </summary>
        /// <param name="shellBounds">套壳输入框外壳的 Bounds（父容器坐标系）。传空时回退到文本框矩形。</param>
        /// <param name="textBoxBounds">内层文本框的 Bounds（同一坐标系），用来保证"不压文字区"。</param>
        public static Rectangle ComputeBounds(Rectangle shellBounds, Rectangle textBoxBounds)
        {
            // 壳未取到（套壳失败/布局未完成）时退化为文本框本身：箭头会紧贴文字框右侧，
            // 视觉上仍可用，绝不因为找不到壳就返回空、把入口吞掉。
            if (shellBounds.Width <= 0 || shellBounds.Height <= 0) shellBounds = textBoxBounds;
            if (shellBounds.Width <= 0 || shellBounds.Height <= 0) return Rectangle.Empty;

            // ① 边长随壳高走：设计态 34×0.40=13.6→14；缩放后跟随变大变小，夹在 12~20。
            int size = (int)Math.Round(shellBounds.Height * 0.40);
            if (size < 12) size = 12;
            if (size > 20) size = 20;

            // ② 右侧留白（避开壳右端的圆角弧线）：34×0.12=4.08→4，至少 3px。
            int margin = (int)Math.Round(shellBounds.Height * 0.12);
            if (margin < 3) margin = 3;

            int right = shellBounds.Right - margin;
            int left = right - size;

            // ③ 优先不压文本框：壳内缩量（设计态 19px）天然比箭头宽，正常配置不会触发。
            //    空间不足（套壳失败/异常布局）时退到"文本框内部右端"——宁可压住文本框
            //    右侧的空白内边距（文本左对齐、右端通常无字），也不能吞掉这个入口。
            int minLeft = textBoxBounds.Width > 0 ? textBoxBounds.Right : shellBounds.Left;
            if (left < minLeft)
            {
                right = textBoxBounds.Width > 0 ? textBoxBounds.Right - 2 : shellBounds.Right - 1;
                if (right > shellBounds.Right - 1) right = shellBounds.Right - 1;
                left = right - size;
            }

            // 右缘绝不越出壳（留 1px 防御性余量）。
            if (right > shellBounds.Right - 1) right = shellBounds.Right - 1;

            // 左缘都跑到壳外了（壳窄到连一个箭头都放不下）：宁可不画，
            // 绝不能画到相邻控件上（那是脏图，比没有入口更糟）。
            if (left < shellBounds.Left) return Rectangle.Empty;

            int width = right - left;
            if (width < 6) return Rectangle.Empty;   // 连文本框都窄到放不下：隐藏比画一条缝好
            if (width > size) width = size;          // 左缘被钳到文本框右缘后，宽度保持不超过边长

            // ④ 垂直居中：壳上下留白相等（Top 取整，视觉差 ≤1px）。
            int top = shellBounds.Top + (shellBounds.Height - size) / 2;

            return new Rectangle(left, top, width, size);
        }

        /// <summary>
        /// 绘制：① 铺实底（防圆角区透出脏色）→ ② AA 填充向下三角（悬停时变品牌蓝）。
        /// </summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;

            // ── ① 铺实底（红线，见类注释）────────────────────────────────
            // Graphics.Clear 按客户区整块填充、不经过抗锯齿混合，边缘不会留 1px 半透明描边。
            g.Clear(BackColor);

            int size = Math.Min(Width, Height);
            if (size < 6) return;   // 退化尺寸不画（宿主会隐藏，这里只防御极端布局）

            // ── ② 向下三角：宽约 57% 边长、高约 38% 边长 ─────────────────
            // 三角形质心天然偏上，整体下移 4% 边长让"视觉中心"与控件中心重合。
            float cx = Width / 2f;
            float cy = Height / 2f + size * 0.04f;
            float halfW = size * 0.285f;
            float halfH = size * 0.19f;

            SmoothingMode oldMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = new GraphicsPath())
            {
                path.AddPolygon(new[]
                {
                    new PointF(cx - halfW, cy - halfH),
                    new PointF(cx + halfW, cy - halfH),
                    new PointF(cx, cy + halfH),
                });
                // 悬停 → 品牌蓝（提示可点）；常态 → 灰。禁用态由宿主直接隐藏控件表达
                // （没有候选账号时 Visible=false），不做"灰上加灰"的误导性淡化。
                using (var brush = new SolidBrush(_hovered ? _hoverArrowColor : _arrowColor))
                {
                    g.FillPath(brush, path);
                }
            }
            g.SmoothingMode = oldMode;
        }

        /// <summary>鼠标进入：箭头变品牌蓝（提示可点）。</summary>
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            Invalidate();
        }

        /// <summary>鼠标离开：恢复常态色。</summary>
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            Invalidate();
        }

        /// <summary>Enabled 变化时重绘（颜色随状态切换）。</summary>
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }
    }
}
