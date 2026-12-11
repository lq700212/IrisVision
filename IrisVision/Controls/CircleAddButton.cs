using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Controls
{
    /// <summary>
    /// 圆形"+"号按钮（V2.18.56）——一个品牌蓝实心圆 + 白色加号，专用于"新增/新建"这类
    /// **语义自明、不需要文字**的操作入口（当前用在 WindowPointForm 型号行的【新建型号】）。
    ///
    /// ┌──────────────────────────────────────────────┐
    /// │  型号：[ U171-A ▾ ]  (＋)  [点位表…]  [恢复默认] │  ← (＋) 就是本控件
    /// └──────────────────────────────────────────────┘
    ///
    /// 【为什么单独做一个自绘控件，而不是用 KxPillButton 写个 "+" 字】
    ///   ① <b>正圆</b>：KxPillButton 的正方形 + Capsule 虽然也是圆，但它按 Button 走
    ///      文字排版（TextRenderer + 垂直居中靠字体度量），"+" 这种单字符在 30px 圆里
    ///      会偏上偏右 1~2px（雅黑的行高里上伸部/下伸部不对称），看着"加号不在圆心"；
    ///   ② <b>线宽可控</b>：加号用两条圆端帽直线自绘，线宽按直径比例算，缩放到
    ///      1.25 倍（UiLayout.FitDialog）时粗细比例不变；字符 "+" 会被 GDI 光栅化得
    ///      忽粗忽细，且 ClearType 会给它挂一圈彩色亚像素边（在纯蓝底上很明显）；
    ///   ③ <b>体积感</b>：圆底走 45° 双色渐变（左上略亮 → 右下略暗），比纯色块更像
    ///      一颗"可按的圆钮"；悬停提亮、按下压暗，反馈干净。
    ///
    /// 【三条绘制红线（与库内自绘控件同一口径，改绘制前先读）】
    ///   ① <b>OnPaint 开头必须先铺父容器底色</b>：抗锯齿绘制圆路径时，边缘那一圈像素是
    ///      "圆色 × 覆盖率 + 底层色 × (1-覆盖率)"；底层若从未被填充，混进去的就是
    ///      双缓冲位图的未初始化内容（暗灰蓝）→ 圆边一圈脏色（AGENTS.md 的"按钮边缘杂色"红线）。
    ///   ② <b>铺底必须 SmoothingMode.None</b>：AA 模式下 FillRectangle 连矩形边界都会
    ///      做半透明混合，会留下 1px 浅色描边。
    ///   ③ <b>Region 与绘制路径同尺寸同半径</b>：Region 是 1-bit 硬裁，差 1px 就把
    ///      抗锯齿圆弧切成锯齿；本控件用 <see cref="KxRoundPath.OuterRegion"/> +
    ///      <see cref="KxRoundPath.InnerPath"/> 同一套参数（正方形 → 正圆）。
    ///
    /// 【键盘可访问性】
    ///   TabStop = false（与库内 KxCloseButton 同口径）：这是"主流程旁边的辅助入口"，
    ///   不该插进 Tab 序列里抢焦点；但保留了 AccessibleName（"新建型号"），读屏软件
    ///   与库的语义识别（如"关闭钮按 AccessibleName 判"）都能认出它。
    ///   鼠标悬停的 ToolTip 由宿主挂（本控件不自己 new ToolTip，避免实例泄漏）。
    ///
    /// 【线程】UI 线程构造与使用（WinForms 常规纪律）。
    /// </summary>
    public class CircleAddButton : Control
    {
        /// <summary>圆底主色（默认品牌蓝 52,152,219；宿主可改成别的品牌色）。</summary>
        private Color _accent = Color.FromArgb(52, 152, 219);

        /// <summary>悬停/按下态（自绘控件要自己维护，Control 没有 Button 的 FlatAppearance）。</summary>
        private bool _hovered;
        private bool _pressed;

        /// <summary>构造：自绘 + 双缓冲 + 无焦点框 + 手型光标。</summary>
        public CircleAddButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                      | ControlStyles.UserPaint
                      | ControlStyles.OptimizedDoubleBuffer
                      | ControlStyles.ResizeRedraw
                      | ControlStyles.SupportsTransparentBackColor, true);
            // 不参与 Tab 序列（见类注释"键盘可访问性"）。
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Cursor = Cursors.Hand;
            // 兜底底色（真正绘制时铺的是**父容器色**，见 OnPaint ①）。
            // 设成品牌蓝而不是 Control 灰：万一某次绘制异常没铺底，也不会在窗体上
            // 露出一块灰色方块（蓝底至少与圆同色，看不出破绽）。
            BackColor = _accent;
            // 圆钮尺寸口径：**比同行的按钮/下拉框略小一圈**（24 vs 30/27）——
            // 圆形实心块的视觉重量远大于同高的长方形按钮，做等高于按钮会"显胖、
            // 抢视线"（用户实拍反馈"这个 + 号按钮太大了吧"）。24 是"一眼能点、
            // 又不喧宾夺主"的折中；1.25 倍缩放下为 30px，仍远大于最小可点尺寸。
            Size = new Size(24, 24);
        }

        /// <summary>圆底主色（默认品牌蓝）。改动立即重绘。</summary>
        public Color Accent
        {
            get { return _accent; }
            set
            {
                if (_accent.ToArgb() == value.ToArgb()) return;
                _accent = value;
                BackColor = value;      // 兜底底色同步（见构造注释）
                Invalidate();
            }
        }

        /// <summary>尺寸变化：重建圆形 Region + 全控件重绘（外部 Control.Scale 后文字/图形被裁的坑）。</summary>
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ApplyCircleRegion();
            // 库内自绘控件的血泪：Region 一变，WinForms 只让"新旧 Region 差集"失效，
            // 外部整体缩放（UiLayout.FitDialog）时失效区可能只覆盖一部分，必须显式全刷。
            Invalidate();
        }

        /// <summary>按当前尺寸把控件裁成圆形（四角外不留"空洞"露底层色）。</summary>
        private void ApplyCircleRegion()
        {
            try
            {
                if (Width <= 1 || Height <= 1) return;
                Region old = null;
                try { old = Region; } catch { }
                // pill=true + 正方形 → 半径 = 短边一半 = 正圆；
                // 万一宿主把它摆成非正方形，也会自然退化成胶囊（不会画歪）。
                Region = KxRoundPath.OuterRegion(Width, Height, true);
                try { if (old != null) old.Dispose(); } catch { }
            }
            catch { /* 裁剪失败只影响四角弧，不拦使用 */ }
        }

        /// <summary>鼠标进入：提亮 + 加一圈内白描边（"可按"的提示）。</summary>
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            Invalidate();
        }

        /// <summary>鼠标离开：回到常态（顺带清按下态，防"拖出去松手"卡在按下色）。</summary>
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            _pressed = false;
            Invalidate();
        }

        /// <summary>按下：压暗一档。</summary>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
        }

        /// <summary>松开：恢复（悬停态由 MouseEnter/Leave 管）。</summary>
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed) { _pressed = false; Invalidate(); }
        }

        /// <summary>
        /// 绘制：① 铺父容器底色（防圆边杂色）→ ② 45° 渐变圆底 → ③ 悬停内白描边 →
        /// ④ 白色圆端帽加号。
        /// </summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;

            // ── ① 先铺父容器底色（红线，见类注释）──────────────────────────
            // 铺"父容器色"而不是 BackColor：圆外四角本来就该透出父色，
            // 铺 BackColor 会让抗锯齿边缘混到自己的蓝色上、圆看起来"糊出去一圈"。
            Color parentBg = KxThemeTokens.ResolveOpaqueBackColor(Parent, BackColor);
            if (parentBg.A == 0) parentBg = BackColor;
            if (parentBg.A > 0)
            {
                SmoothingMode oldMode = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.None;   // 矩形填充不能开 AA（红线 ②）
                using (var bgBrush = new SolidBrush(parentBg))
                {
                    g.FillRectangle(bgBrush, ClientRectangle);
                }
                g.SmoothingMode = oldMode;
            }

            // 取正方形内切圆（控件恒为正方形，非正方形时居中画，不画歪）。
            int size = Math.Min(Width, Height);
            if (size <= 6) return;
            int ox = (Width - size) / 2;
            int oy = (Height - size) / 2;
            Rectangle box = new Rectangle(ox, oy, size, size);

            g.SmoothingMode = SmoothingMode.AntiAlias;

            // ── ② 45° 渐变圆底（常态/悬停/按下三档亮度）────────────────────
            // 亮度偏移：常态 0、悬停 +7%、按下 -10%（按下必须比悬停明显暗，
            // 否则"点下去没反应"；但也不能太黑，否则像禁用）。
            float lum = _pressed ? -0.10f : (_hovered ? 0.07f : 0f);
            Color c1 = Shift(_accent, 0.05f + lum);    // 左上：略亮
            Color c2 = Shift(_accent, -0.05f + lum);   // 右下：略暗
            using (GraphicsPath circle = KxRoundPath.InnerPath(box, true))
            {
                // 渐变矩形外扩 1px：防 GDI 线性渐变两端抗锯齿出淡边（库内同款处理）。
                Rectangle ext = box;
                ext.Inflate(1, 1);
                using (var brush = new LinearGradientBrush(ext, c1, c2, 45f))
                {
                    g.FillPath(brush, circle);
                }
            }

            // ── ③ 悬停时加一圈内白描边（细微的"点亮"提示，不抢视线）─────────
            if (_hovered && !_pressed)
            {
                // 描边画在内缩 1px 的路径上（库内口径：画在中线上会被 Region 硬裁出断口）。
                using (GraphicsPath stroke = KxRoundPath.StrokePath(Width, Height, true, 8, 1))
                using (var pen = new Pen(Color.FromArgb(105, Color.White), 1.3f))
                {
                    g.DrawPath(pen, stroke);
                }
            }

            // ── ④ 白色加号（两条圆端帽直线）────────────────────────────────
            // 臂长按直径比例算：缩放到 1.25 倍时比例不变（不会被拉成"细十字"或"胖十字"）。
            float arm = size * 0.26f;                        // 半长（全长 = 0.52 × 直径）
            // 【线宽固定 2px】小圆上更清晰；缩放到 1.25 倍（30px 圆）时仍是 2px，
            // 比例反而更协调（十字更细更精致）。
            const int penW = 2;
            float cx = Width / 2f;
            float cy = Height / 2f;

            // 【加号必须关抗锯齿画（离屏逐像素实测坐实）】
            // AA 模式下 Pen 的边界像素会被半透明混合：线宽 2px、中心正好落在整数坐标
            // （24px 圆圆心 12.0）时，理论覆盖 [11,13] 两个完整像素，实测却只有
            // 中间一行是纯白、上下各挂一条 50% 浅蓝淡边 → 8 倍放大看是"一根发虚的细线"
            // （实测纯白像素只有 1px 宽，视觉重量远小于 2px）。
            // 关掉 AA 后 GDI 严格按像素填充：[11,13] 就是两行纯白、零淡边。
            // 十字是水平/垂直线，本来就不需要抗锯齿（斜线才需要）。
            SmoothingMode crossOldMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (var pen = new Pen(Color.White, penW))
            {
                // 偶数线宽 + 整数中心 → 覆盖两个完整像素（11、12），严格对称无淡边。
                g.DrawLine(pen, cx - arm, cy, cx + arm, cy);
                g.DrawLine(pen, cx, cy - arm, cx, cy + arm);
            }
            g.SmoothingMode = crossOldMode;
        }

        /// <summary>
        /// 按比例提亮/压暗一个颜色（amount &gt; 0 提亮、&lt; 0 压暗）。
        /// <para>直接对 RGB 三通道加减固定步长（255 × |amount|），比 HSL 换算简单且
        /// 在小幅度（±5%）下视觉差异可忽略——本控件只需要"微微有体积感/按下变暗"。</para>
        /// </summary>
        private static Color Shift(Color c, float amount)
        {
            int delta = (int)Math.Round(255 * Math.Abs(amount));
            if (amount >= 0)
            {
                return Color.FromArgb(c.A,
                    Math.Min(255, c.R + delta),
                    Math.Min(255, c.G + delta),
                    Math.Min(255, c.B + delta));
            }
            return Color.FromArgb(c.A,
                Math.Max(0, c.R - delta),
                Math.Max(0, c.G - delta),
                Math.Max(0, c.B - delta));
        }
    }
}
