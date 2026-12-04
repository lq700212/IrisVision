using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Controls
{
    /// <summary>
    /// OK/NG 徽标控件：自绘一个矩形框，框线与框内文字同色。
    /// ┌────────┐
    /// │  OK    │  ← OK = 绿色框 + 绿色字（现场习惯：OK 即绿）
    /// │  NG    │  ← NG = 红色框 + 红色字
    /// └────────┘
    /// 说明：
    ///   - 用 TextRenderer(GDI) 自绘文字，清晰且支持后续扩展抗锯齿；
    ///   - 颜色通过 IsOk 属性切换，无需外部传参；
    ///   - 尺寸建议 52x24，可由调用方按需调整。
    /// </summary>
    public class OkNgBadge : Control
    {
        private bool _isOk = true;

        // V2.10.3：颜色可配置（跟随 display.okColorName/ngColorName），默认仍为现场习惯 OK=绿/NG=红。
        private Color _okColor = Color.Green;
        private Color _ngColor = Color.Red;

        /// <summary>true=OK(绿色)，false=NG(红色)</summary>
        public bool IsOk
        {
            get => _isOk;
            set { _isOk = value; Invalidate(); } // 颜色变化后立即重绘
        }

        /// <summary>OK 徽标颜色（默认绿，现场习惯 OK=绿）</summary>
        public Color OkColor
        {
            get => _okColor;
            set { _okColor = value; Invalidate(); }
        }

        /// <summary>NG 徽标颜色（默认红，现场习惯 NG=红）</summary>
        public Color NgColor
        {
            get => _ngColor;
            set { _ngColor = value; Invalidate(); }
        }

        public OkNgBadge()
        {
            // 徽标不参与字体缩放，保持固定逻辑尺寸；值为继承自父窗体的状态即可
            Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold);
            DoubleBuffered = true;
        }

        /// <summary>
        /// 自绘：先画白底圆角 + 彩色圆角框，再居中画彩色文字。
        /// <para>V2.18.16：徽标由直角改为**圆角**，与标题栏 OK/NG 胶囊、各按钮同一视觉口径。
        /// 只画圆角路径、不设 Region——四角外不填充，露出父容器深灰底，天然是圆角；
        /// 描边走 KxRoundPath.StrokePath（内缩 1px），2px 边不会被控件边界裁掉半截。</para>
        /// </summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Color accent = IsOk ? _okColor : _ngColor; // OK=绿，NG=红

            Graphics g = e.Graphics;
            Rectangle rect = ClientRectangle;
            if (rect.Width <= 4 || rect.Height <= 4) return;

            SmoothingMode oldMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                // 白底圆角，避免与相机深灰底混色，突出徽标
                using (GraphicsPath path = KxRoundPath.RoundRectPath(rect, BadgeCornerRadius))
                using (var white = new SolidBrush(Color.White))
                {
                    g.FillPath(white, path);
                }

                // 彩色圆角框（2px，让边框醒目）
                using (GraphicsPath stroke = KxRoundPath.StrokePath(
                    rect.Width, rect.Height, false, BadgeCornerRadius))
                using (var pen = new Pen(accent, 2f))
                {
                    g.DrawPath(pen, stroke);
                }
            }
            finally
            {
                g.SmoothingMode = oldMode;
            }

            // 框内文字：与框同色（OK 绿字 / NG 红字），垂直水平居中
            TextRenderer.DrawText(g,
                IsOk ? "OK" : "NG",
                Font,
                new Rectangle(rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height - 4),
                accent,
                Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        /// <summary>徽标圆角半径（px）。52x24 的小徽标用 6 已足够圆润，再大就成胶囊。</summary>
        private const int BadgeCornerRadius = 6;
    }
}