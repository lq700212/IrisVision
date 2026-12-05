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
            // 【V2.18.31 修"四角残留直角脏边"】Control 默认不支持透明背景：
            // OnPaint 里虽然只画圆角路径，但 WinForms 在 OnPaint 之前会先用 BackColor
            // 铺满**整个客户端矩形**，四角就是四块实色。此前徽标挂在 CameraDisplayControl
            // 上，露出的是卡片底色（淡蓝/深灰），叠在照片上看起来像"圆角外还有直角边框"。
            // 开启 SupportsTransparentBackColor + BackColor=Transparent 后，圆角外区域
            // 交给父控件重绘（现父级为显示照片的 PictureBox，会把照片原样画出来），
            // 白底+彩框之外与照片无缝相接。
            SetStyle(ControlStyles.UserPaint
                      | ControlStyles.AllPaintingInWmPaint
                      | ControlStyles.OptimizedDoubleBuffer
                      | ControlStyles.SupportsTransparentBackColor
                      | ControlStyles.ResizeRedraw, true);
            // 徽标不参与字体缩放，保持固定逻辑尺寸
            Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold);
            BackColor = Color.Transparent;
        }

        /// <summary>
        /// 自绘：先画白底圆角 + 彩色圆角框，再居中画彩色文字。
        /// <para>V2.18.16：徽标由直角改为**圆角**，与标题栏 OK/NG 胶囊、各按钮同一视觉口径。
        /// 只画圆角路径、不设 Region——四角外不填充；配合构造函数的透明背景，
        /// 四角透出父级照片（V2.18.31 修正：此前父级是卡片容器，四角会露卡片底色）。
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