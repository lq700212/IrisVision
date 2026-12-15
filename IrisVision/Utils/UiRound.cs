// =========================================================================
// UiRound：IrisVision 圆角/胶囊外观统一入口（V2.18.13 新增）
//
// 【干什么】把"界面圆角化"收敛到本文件一处，宿主代码不直接调库的 KxPillApplier：
//   ① ApplyTitleBar：主界面标题栏红框控件（按钮/下拉/序列号框/OK-NG 徽标）胶囊化；
//   ② ApplyDialog(Form)：弹窗圆角 + 内容区控件胶囊化；
//   ③ RefreshAfterTheme：换肤后重刷（圆角 Region 需按新尺寸重建）；
//   ④ ApplyWindowCorners(Form)：主窗体"窗口化圆角"（V3.0.0，最大化自动贴边直角）。
//
// 【为什么要有这层封装（不直接用库）】
//   · 库控件族是"通用件"，本工程的圆角口径（哪些控件胶囊、哪些圆角、
//     半径多少）是**现场视觉约定**，属工程层知识——各窗体自己写一遍必然漂移；
//   · 弹窗圆角要求 FormBorderStyle=None + 自绘标题栏（PoC 实测：
//     FixedDialog 套 Region 会把系统标题栏裁掉），这是**工程级改造决策**，
//     不是库能替宿主决定的；
//   · 换肤重刷时圆角要重建（Region 是按尺寸建的），需要一个统一触发点。
//
// 【实测结论（2026-12-03，PoC 截图坐实，勿推翻）】
//   ① 原生 Button/Label + Region 裁剪 = **完美胶囊**（系统把整块矩形铺满，
//      裁完四角是父底色、无黑角残影）——**这是主力方案**；
//   ② 自绘控件（库内 KxPillButton/KxPillPanel/KxPillInput）必须**自带
//      Region 裁剪**，否则四角外是"空洞"，会露出底层色块（黑角）；
//   ③ TextBox 的 FixedSingle 边框、ComboBox 的下拉箭头是**系统绘制**的，
//      Region 裁不动 → 这两类必须换成库的自绘控件（KxPillInput）；
//   ④ FixedDialog 弹窗套 Region 会**裁掉系统标题栏** → 弹窗圆角必须
//      FormBorderStyle=None + 自绘标题栏。
//
// 【线程】UI 线程调用（Region 是 GDI 句柄）。
// =========================================================================

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Utils
{    /// <summary>
    /// IrisVision 界面圆角/胶囊统一入口（V2.18.13）。
    /// <para>口径来源：库 Kaleidoscope.UI.WinForms V1.1.0 圆角控件族 +
    /// 本工程 2026-12-03 的 PoC 实测结论（见类注释"实测结论"）。</para>
    /// </summary>
    public static class UiRound
    {
        /// <summary>
        /// 弹窗自绘标题栏的**识别标记**（V2.18.13）。
        /// <para><b>为什么用 Tag 而不是"看底色是不是蓝色"</b>：弹窗的
        /// <c>ApplyTheme()</c> 会调 <c>AppTheme.ApplyTo(this)</c> 递归上色，
        /// 它会把所有 Panel 刷成 Surface 色（白/深灰）——<b>蓝色横幅会被刷掉</b>
        /// （LoginForm 实拍：找横幅靠底色判断，结果 ApplyTheme 先把底色改了，
        /// 导致关闭钮压根没被加上去，右上角空白）。
        /// 所以"哪些 Panel 是标题栏"必须用<b>显式标记</b>，不能靠外观推断。</para>
        /// </summary>
        public const string HeaderTag = "IrisDialogHeader";

        /// <summary>
        /// 链接式按钮的**语义标记**（V2.18.49）。
        /// <para><b>用途</b>：登录窗的"修改密码 / 返回登录"这类入口在视觉上是<b>纯文字链接</b>
        /// （无胶囊底、无 1px 描边），但控件本体仍是 <see cref="KxPillButton"/> 以保留
        /// Tab 焦点、回车触发与手型光标。把它的 <c>Tag</c> 设成本常量，
        /// <see cref="StyleButtons"/> 就会按"链接档"上色，而不是当成次按钮刷成浅灰胶囊+灰边。</para>
        /// <para><b>为什么不能只在窗体里设一次颜色</b>：<see cref="StyleButtons"/> 在构造末尾、
        /// 窗体 Shown、换肤后都会重刷（幂等），窗体里手设的 Accent/BorderWidth 会被覆盖回次按钮；
        /// 语义必须通过 Tag 持久化，才能每次重刷都还原成链接观感。
        /// （现场实拍：不设标记时"修改密码"按钮是一枚浅灰胶囊 + 灰描边，边缘发花像杂色。）</para>
        /// </summary>
        public const string LinkButtonTag = "IrisLinkButton";

        // ────────────── 拖动窗体用的 Win32（无边框窗体没有系统标题栏）──────────────
        // 【混淆兼容】显式写 EntryPoint：混淆器会重命名本类的方法名，
        // P/Invoke 默认按方法名找导出函数会"找不到入口点"直接抛 DllNotFoundException。
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x02;

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "ReleaseCapture")]
        private static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessage")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>圆角矩形半径（px）——用于"不是胶囊、但要有圆角"的场合。</summary>
        public const int CornerRadius = 8;

        /// <summary>弹窗圆角半径（px）——与库 KxRoundForm 缺省一致。</summary>
        public const int DialogCornerRadius = 14;

        /// <summary>
        /// 主窗体"窗口化"状态的四角圆角半径（px，V3.0.0）。
        /// <para>比弹窗（14）小 2px：主窗体铺满感更强，12 已能明显看出弧线又不像
        /// "圆角卡片"，与 44px 高的自绘标题栏（栏内圆角按钮 34px）比例协调。</para>
        /// </summary>
        public const int WindowCornerRadius = 12;

        /// <summary>
        /// 主界面标题栏胶囊化（V2.18.13）。
        /// <para>处理范围（对应用户需求截图里的红框）：
        /// ① 四个蓝色按钮（人工补录 / 结算本件 / 系统设置 / 选项）→ 胶囊；
        /// ② 产品型号下拉（ComboBox）→ 圆角矩形（系统箭头裁不圆，只能裁外形）；
        /// ③ 序列号显示框（Label + FixedSingle 边框）→ 圆角矩形；
        /// ④ OK / NG 计数徽标 → 胶囊（现场 OK=绿、NG=红，色块更醒目）。</para>
        /// </summary>
        /// <param name="titleBar">标题栏容器（通常是 pnlTitleBar）。</param>
        /// <param name="buttons">要胶囊化的按钮集合。</param>
        /// <param name="badges">要胶囊化的色块标签（OK/NG 计数）。</param>
        /// <param name="combo">要圆角化的下拉框（系统箭头裁不圆，只裁外形）。</param>
        /// <param name="serialBox">要圆角化的序列号显示框（Label 形态）。</param>
        public static void ApplyTitleBar(Control titleBar,
                                         Control[] buttons,
                                         Control[] badges,
                                         Control combo,
                                         Control serialBox)
        {
            if (titleBar == null) return;

            // ① 按钮 → 胶囊（原生 Button + Region，系统铺满矩形，裁完无黑角）。
            if (buttons != null)
            {
                foreach (var b in buttons)
                {
                    if (b == null) continue;
                    KxPillApplier.ApplyToControl(b, KxPillApplierOptions.CapsuleDefault);
                }
            }

            // ② OK/NG 徽标 → 胶囊（纯色 Label，裁完四角是标题栏底色）。
            if (badges != null)
            {
                foreach (var lbl in badges)
                {
                    if (lbl == null) continue;
                    KxPillApplier.ApplyToControl(lbl, KxPillApplierOptions.CapsuleDefault);
                }
            }

            // ③ 下拉框 → 圆角矩形（不是胶囊：胶囊的半圆端头会显得太"鼓"）。
            //    ⚠️ 主界面的 cmbModel 已是库内自绘 KxPillComboBox（自绘外壳+自绘箭头，
            //    圆角自带），不能再套 Region（会把它自绘的抗锯齿边缘硬裁掉）。
            //    这里只处理"仍是原生 ComboBox"的下拉框——那些只能裁外形，
            //    箭头仍是直角（WinForms 固有限制，PoC 实测）。
            if (combo != null && !(combo is Kaleidoscope.UI.WinForms.KxPillComboBox))
            {
                KxPillApplier.ApplyToControl(combo, KxPillApplierOptions.RoundedDefault);
            }

            // ④ 序列号框 → 圆角矩形（若是库内自绘 KxPillDisplay 则自带圆角，不重复裁）。
            if (serialBox != null && !(serialBox is Kaleidoscope.UI.WinForms.KxPillDisplay))
            {
                KxPillApplier.ApplyToControl(serialBox, KxPillApplierOptions.RoundedDefault);
            }
        }

        /// <summary>
        /// 弹窗内容区控件胶囊化（V2.18.13）。
        /// <para>对窗体内所有 Button（主/次按钮）套胶囊；Label 色块套胶囊；
        /// Panel/GroupBox 不裁（它们是布局容器，裁了会在子控件间露出底色，
        /// 大容器裁成胶囊还会把窗体切出一个大圆弧——SettingsForm 实拍踩过）。</para>
        /// <para><b>输入框</b>：原生 TextBox 的系统边框裁不圆（PoC 实测），
        /// 故走"套壳"方案——给 TextBox 套一个自绘圆角外壳、把它的系统边框去掉。
        /// 原控件原地保留，<b>事件/绑定/焦点行为一点不变</b>。</para>
        /// </summary>
        /// <param name="form">弹窗窗体（其控件树会被遍历）。</param>
        public static void ApplyDialog(Form form)
        {
            if (form == null || form.IsDisposed) return;
            KxPillApplier.Apply(form, new KxPillApplierOptions
            {
                // 【Auto 档】按宽高比自动分档：接近方形/短扁条的（按钮、徽标）→ 胶囊；
                // 宽远大于高的（点位格子卡片、长条）→ 圆角矩形。
                // 硬裁胶囊会把宽扁控件裁成"椭圆"（WindowPointForm 实拍踩过）。
                Shape = KxPillShape.Auto,
                WatchResize = true,
                // 系统绘制边框的输入控件一律跳过（裁不圆，裁了更难看）。
                SkipSystemBorderedInputs = true,
            });
            // 输入框套壳（TextBox 的系统边框裁不掉，改用自绘外壳）。
            KxPillInputConverter.ApplyAll(form, KxPillShape.Capsule);
            // 自绘按钮按语义上色 + 定形状（V2.18.16）。
            // 【为什么不靠 AppTheme.ApplyOne 上色】主题应用器会**跳过**库内圆角控件
            // （见 AppTheme.ApplyOne 的命名空间前缀判断），KxPillButton 的底色走
            // Accent 属性、文字色走 ForeColor，必须由本方法按设计器保留的原始
            // BackColor 语义重新映射，否则次按钮会全部变成"品牌蓝底"。
            StyleButtons(form);
            // 下拉框统一样式（V2.18.17）：列表圆角/行高与宿主胶囊对齐。
            StyleComboBoxes(form);
            // 数字框字号微调（V2.18.55）：NumericUpDown 的高度**由字体决定**
            // （设 Height 无效，实测设 34 仍是 25），而设计器里它们普遍是 25px，
            // 与加高后的输入框（32~42px）和按钮并排明显偏小。
            StyleNumericUpDowns(form);
            // 页签自绘（V3.0.6）：TabControl 页签头是**系统绘制**，深色主题下是
            // 一整排惨白页签 + 浅灰头带（开发者模式窗体实拍），必须自己画。
            // 放在最后：此时控件树已成型（页签文本/字体都能读到）。
            StyleTabControls(form);
        }

        /// <summary>
        /// 统一微调窗体内 <see cref="NumericUpDown"/> 的字号，使其视觉高度与输入框协调
        /// （V2.18.55）。
        /// <para><b>为什么只能调字号</b>：`NumericUpDown` 的高度是**系统按字体算死的**，
        /// 设 `Height` / `AutoSize=false` 都无效（实测：设 34 实际仍是 25；只有把字体
        /// 从 10pt 提到 12pt 才变成 29）。所以加高数字框的唯一手段是加字号。</para>
        /// <para><b>为什么不直接跳到 12pt</b>：字号一大，数字视觉上会比同行的标签/输入框
        /// 更粗更大（"数字框里的字比旁边的字还大"同样难看）。折中取 **+0.5pt**
        /// （10pt → 10.5pt，高 25 → 26~27），只求"不再明显偏矮"，不破坏同级视觉权重。</para>
        /// <para>幂等：可重复调用（按 Tag 记录已处理，不会每次 +0.5 累加）。
        /// 只处理**未被宿主显式改过字号**的（默认跟随窗体 Font），尊重定制。</para>
        /// </summary>
        /// <param name="root">根控件（窗体或面板，会递归处理全部子控件）。</param>
        public static void StyleNumericUpDowns(Control root)
        {
            if (root == null || root.IsDisposed) return;
            foreach (Control c in WalkControls(root))
            {
                var nud = c as NumericUpDown;
                if (nud == null || nud.IsDisposed) continue;
                // 幂等标记：已调过就不再叠加（Tag 用专用字符串，不碰业务 Tag 的对象语义）。
                if (string.Equals(nud.Tag as string, NumericTunedTag, StringComparison.Ordinal)) continue;
                // 只处理"字号跟随窗体默认"的（宿主显式设过就不动）。
                if (root.Font != null && nud.Font != null
                    && Math.Abs(nud.Font.SizeInPoints - root.Font.SizeInPoints) > 0.05f)
                {
                    continue;
                }
                try
                {
                    var baseFont = nud.Font ?? root.Font;
                    if (baseFont == null) continue;
                    // +0.5pt 是"略高一点、视觉权重不变"的折中（见方法注释）。
                    var tuned = new Font(baseFont.FontFamily,
                        baseFont.SizeInPoints + 0.5f, baseFont.Style);
                    nud.Font = tuned;
                    nud.Tag = NumericTunedTag;
                }
                catch { /* 字体创建失败只影响观感，不拦界面 */ }
            }
        }

        /// <summary>数字框"已微调字号"的幂等标记（写在 Tag 上，V2.18.55）。</summary>
        private const string NumericTunedTag = "IrisNudTuned";

        /// <summary>
        /// 统一设置窗体内自绘下拉框（<see cref="Kaleidoscope.UI.WinForms.KxPillComboBox"/>）
        /// 的展开列表样式（V2.18.17）。
        /// <para><b>为什么需要</b>：库默认 <c>DropDownCornerRadius=8</c>、行高 = 内层行高+2，
        /// 而本工程下拉框宿主高 28px（胶囊端头半径 14）——8px 圆角的列表放在 14px 端头的
        /// 下拉框下面会显得"发方、小一号"，现场反馈"圆角没处理好"就是这个观感。</para>
        /// <para><b>口径</b>：列表圆角 10px（介于库默认 8 与胶囊 14 之间，既有圆润感
        /// 又不至于像对话框）；列表行高交给库（V1.6.1 起 = max(24, 内层行高+4)），
        /// 字体由 KxPillComboBox 自动透传宿主 Font，这里不再重复设置。</para>
        /// <para>幂等：可重复调用；只影响展开列表，不改宿主胶囊形状。</para>
        /// </summary>
        /// <param name="root">根控件（窗体或面板，会递归处理全部子控件）。</param>
        public static void StyleComboBoxes(Control root)
        {
            if (root == null || root.IsDisposed) return;
            foreach (Control c in WalkControls(root))
            {
                var combo = c as Kaleidoscope.UI.WinForms.KxPillComboBox;
                if (combo == null) continue;
                // 列表圆角与宿主胶囊端头（高 28 → 半径 14）协调，但保留"列表是矩形卡片"的语义。
                combo.DropDownCornerRadius = 10;
            }
        }

        /// <summary>
        /// 统一给窗体内的自绘胶囊按钮（<see cref="Kaleidoscope.UI.WinForms.KxPillButton"/>）
        /// 按语义上色 + 定形状（V2.18.16）。
        /// <para><b>为什么需要这个方法</b>：V2.18.16 起全工程按钮从原生 Button 换成
        /// 库内自绘 KxPillButton——原生 Button 的底色/字色由 AppTheme.ApplyOne 统一刷，
        /// 而 AppTheme 会跳过库内控件（避免把自绘外观刷坏），所以 KxPillButton 的
        /// <c>Accent</c>（底）与 <c>ForeColor</c>（字）必须由这里按语义显式设定，
        /// 否则所有次按钮都会沿用 KxPillButton 的默认品牌蓝底，主次不分。</para>
        /// <para><b>语义判定依据 = 设计器保留的 BackColor</b>：设计器里主按钮统一写
        /// (52,152,219) 品牌蓝、危险按钮写红（如删除/写 NG），其余为次按钮。
        /// KxPillButton 虽然不读 BackColor 绘制，但该属性值仍原样保留，正好当
        /// "语义标记"用——不改设计器配色语义，换控件后样式自动还原。</para>
        /// <para><b>形状口径</b>：与 <see cref="KxPillApplierOptions"/> 的 Auto 档一致——
        /// 高 ≤44px 且长宽比 ≤2.2 用胶囊（88×30 的标题栏按钮），否则用圆角矩形 8px
        /// （宽扁长条硬裁胶囊会成椭圆，实拍踩过）。</para>
        /// <para><b>调用时机</b>：构造末尾（控件树建好）与 Shown（布局最终尺寸确定）各一次；
        /// 换肤后由 <see cref="RefreshAfterTheme"/> 再刷一次。方法幂等，可重复调用。</para>
        /// </summary>
        /// <param name="root">根控件（窗体或面板，会递归处理全部子控件）。</param>
        public static void StyleButtons(Control root)
        {
            if (root == null || root.IsDisposed) return;
            foreach (Control c in WalkControls(root))
            {
                var b = c as Kaleidoscope.UI.WinForms.KxPillButton;
                if (b == null) continue;
                StyleOnePillButton(b);
            }
        }

        /// <summary>单个胶囊按钮的语义上色 + 形状分档（StyleButtons 的每控件逻辑）。</summary>
        private static void StyleOnePillButton(Kaleidoscope.UI.WinForms.KxPillButton b)
        {
            if (b == null || b.IsDisposed) return;

            // ① 语义判定：读设计器保留的 BackColor（KxPillButton 不拿它绘制，
            //    只当"这是主按钮/危险按钮"的标记；主题切换也不会改它）。
            //    ⚠️ 状态色块模式（UseBackColorAsAccent=true，如 WindowPointForm 的
            //    点位格子）**跳过配色**——它的底色就是业务状态色，不能被刷成次按钮灰。
            Color raw = b.BackColor;
            if (string.Equals(b.Tag as string, LinkButtonTag, StringComparison.Ordinal))
            {
                // 链接式按钮（V2.18.49）：无胶囊底、无描边、品牌蓝字。
                // 常态底取 AppTheme.Surface（= 父面板被 ApplyTo 刷成的底色），
                // 视觉上等同"透明"，但**必须是实色**——KxPillButton.OnPaintBackground
                // 是空实现（背景全由 OnPaint 画），给 Color.Transparent 会让圆角内的
                // 未填充区域露出双缓冲缓冲区的初始内容（实测为黑/脏色）。
                // 悬停/按下给极淡蓝，作为纯文字链接的点击反馈。
                b.Accent = AppTheme.Surface;
                b.ForeColor = AppTheme.PrimaryBlue;
                b.BorderColor = Color.Transparent;
                b.BorderWidth = 0;
                b.HoverBackColor = AppTheme.IsDark
                    ? Color.FromArgb(42, 56, 72)
                    : Color.FromArgb(232, 242, 252);
                b.PressedBackColor = AppTheme.IsDark
                    ? Color.FromArgb(52, 68, 86)
                    : Color.FromArgb(214, 232, 247);
            }
            else if (b.UseBackColorAsAccent)
            {
                // 只定形状（颜色由宿主 RefreshCells 按状态设置）。
            }
            else if (IsBrandBlue(raw))
            {
                // 主按钮：品牌蓝底 + 白字。
                b.Accent = AppTheme.PrimaryBlue;
                b.ForeColor = Color.White;
                b.BorderWidth = 0;
                b.HoverBackColor = null;   // 交给 KxPillButton 自动提亮
                b.PressedBackColor = null;
            }
            else if (IsDangerRed(raw))
            {
                // 危险按钮（删除/写 NG 等）：保留原红色 + 白字。
                b.Accent = raw;
                b.ForeColor = Color.White;
                b.BorderWidth = 0;
                b.HoverBackColor = null;
                b.PressedBackColor = null;
            }
            else
            {
                // 次按钮：主题浅灰底 + 深字 + 1px 描边（对白底/深色底都能分辨）。
                b.Accent = AppTheme.SecondaryButtonBackground;
                b.ForeColor = AppTheme.TextPrimary;
                b.BorderColor = AppTheme.Border;
                b.BorderWidth = 1;
                // 悬停态压暗 6%（SecondaryButtonBackground 本身很浅，自动提亮几乎看不出）。
                b.HoverBackColor = ControlPaint.Dark(AppTheme.SecondaryButtonBackground, 0.06f);
                b.PressedBackColor = ControlPaint.Dark(AppTheme.SecondaryButtonBackground, 0.12f);
            }

            // ② 形状分档（口径同 KxPillApplier.Auto）：高 ≤44 且长宽比 ≤2.2 → 胶囊；
            //    宽扁长条 → 圆角矩形 8px（硬裁胶囊会成椭圆）。
            //    注意：构造期尺寸可能还是 0，跳过让 Shown 那次再定档。
            if (b.Width <= 1 || b.Height <= 1) return;
            int longSide = Math.Max(b.Width, b.Height);
            int shortSide = Math.Min(b.Width, b.Height);
            bool capsule = b.Height <= 44
                           && shortSide > 0
                           && (double)longSide / shortSide <= 2.2;
            b.PillShape = capsule
                ? Kaleidoscope.UI.WinForms.KxPillShape.Capsule
                : Kaleidoscope.UI.WinForms.KxPillShape.Rounded;
            if (!capsule) b.PillRadius = 8;
        }

        /// <summary>
        /// 是否品牌蓝（设计器里主按钮的标记色，容差 18 吸收手工微调）。
        /// </summary>
        private static bool IsBrandBlue(Color c)
        {
            return Math.Abs(c.R - 52) <= 18
                   && Math.Abs(c.G - 152) <= 18
                   && Math.Abs(c.B - 219) <= 18;
        }

        /// <summary>
        /// 是否危险红（删除/写 NG 等按钮的标记色）：红通道显著高于绿/蓝。
        /// </summary>
        private static bool IsDangerRed(Color c)
        {
            return c.R > 150 && c.R - c.G > 40 && c.R - c.B > 40;
        }

        // ==================================================================
        // TabControl 页签自绘（V3.0.6 深色主题收尾）
        // ==================================================================

        /// <summary>
        /// 把窗体内所有 <see cref="TabControl"/> 的页签改成<b>跟随主题自绘</b>（V3.0.6）。
        ///
        /// <para><b>为什么必须自绘</b>：WinForms 的 TabControl 页签头由<b>系统</b>绘制，
        /// 深色主题下就是一整排惨白页签 + 浅灰空白带（开发者模式窗体实拍坐实），
        /// 是全站最扎眼的"深色没做全"。三条试过的死路：① <c>Appearance=FlatButtons</c>
        /// 不染头带色；② 给 TabControl 自身 <c>SetWindowTheme("DarkMode_Explorer")</c>
        /// 对页签无效；③ <c>TabControl.Paint</c> 在 OwnerDraw 模式下<b>根本不触发</b>
        /// （实测填完空白带仍是系统色 240,240,240）。唯一可行的是
        /// <c>DrawMode=OwnerDrawFixed</c> + 自己把页签与头带全部画掉。</para>
        ///
        /// <para><b>头带的画法（关键，改之前先读）</b>：系统先铺自身底色、再逐个触发
        /// <c>DrawItem</c>，而 <c>DrawItem</c> 的 Graphics <b>不被裁剪</b>到 <c>e.Bounds</c>
        /// （实验坐实）。所以每次 <c>DrawItem</c> 里都可以顺手把<b>页签矩形之外</b>的
        /// 空白带一并涂成主题底色：① 第一行页签左侧空白；② 最后一行页签右侧剩余；
        /// ③ 页签行下方到 <c>DisplayRectangle.Top</c> 之间。三块<b>都不与任何页签矩形重叠</b>，
        /// 因此与系统触发 DrawItem 的顺序无关（若改成"整条全填"就必须赌它按索引升序，
        /// 顺序一乱后画的空白会把已画好的页签整块盖掉——实验 I/J 两组对照坐实）。</para>
        ///
        /// <para><b>尺寸</b>：<c>ItemSize = new Size(0, Font.Height + 12)</c>。
        /// 宽度给 0 = 系统按文字自动算（实测 106/163px）；高度必须显式给，
        /// 否则 <c>e.Bounds</c> 只有 ~20px，10pt 中文会被裁掉半截（实测踩过）。
        /// 字体变化时由 <c>FontChanged</c> 重算一次，<c>UiLayout.FitDialog</c> 缩放后也正确。</para>
        ///
        /// <para><b>配色</b>：选中页签 = <see cref="AppTheme.Surface"/>（与页面正文同色、
        /// 底边不画线，视觉上"页签与内容连成一片"）；未选中 = 正文暗一档；
        /// 头带空白 = <see cref="AppTheme.Background"/>；边框 = <see cref="AppTheme.Border"/>。
        /// 浅色主题同样自绘，保持"白页签 + 淡蓝头带"的历史观感。</para>
        ///
        /// <para><b>幂等</b>：可重复调用（换肤会重跑）。事件用 <c>-=</c> 再 <c>+=</c>
        /// 保证只订阅一次，不会随换肤次数叠加多个绘制处理器。</para>
        /// </summary>
        /// <param name="root">根控件（窗体或面板，会递归查找全部 TabControl）。</param>
        public static void StyleTabControls(Control root)
        {
            foreach (Control c in WalkControls(root))
            {
                TabControl tab = c as TabControl;
                if (tab == null || tab.IsDisposed) continue;

                // 自绘模式只在没设过时改一次（宿主若故意用 Normal 就不碰？——这里统一接管，
                // 因为系统绘制在深色主题下必错，没有"保留原样"的合理场景）。
                if (tab.DrawMode != TabDrawMode.OwnerDrawFixed)
                    tab.DrawMode = TabDrawMode.OwnerDrawFixed;

                // 页签内边距：ItemSize.Width=0 时系统按文字全宽算页签宽度，不给 Pad
                // 文字会紧贴边框（实验实测"汇川 PLC / 设备"页签宽 106px、文字约 104px）。
                // Padding.X=12 让系统在左右各留 6px；Y 保持系统默认值即可。
                if (tab.Padding.X != 12)
                    tab.Padding = new Point(12, tab.Padding.Y);

                tab.DrawItem -= TabControl_DrawItem;
                tab.DrawItem += TabControl_DrawItem;
                tab.FontChanged -= TabControl_FontChanged;
                tab.FontChanged += TabControl_FontChanged;

                ApplyTabItemSize(tab);
            }
        }

        /// <summary>
        /// 按当前字体重算页签高度（<see cref="StyleTabControls"/> 的内部细节）。
        /// 高度 = 字体行高 + 12（上下各 6px 呼吸），宽度 0 = 系统按文字自动算。
        /// </summary>
        private static void ApplyTabItemSize(TabControl tab)
        {
            if (tab == null || tab.IsDisposed) return;
            int height = Math.Max(26, tab.Font.Height + 12);
            if (tab.ItemSize.Height != height)
                tab.ItemSize = new Size(0, height);
        }

        /// <summary>字体变化（换语言/DPI 变化）后重算页签高度。</summary>
        private static void TabControl_FontChanged(object sender, EventArgs e)
        {
            ApplyTabItemSize(sender as TabControl);
        }

        /// <summary>
        /// TabControl 的页签绘制（<see cref="StyleTabControls"/> 挂上的唯一处理器）。
        /// 绘制顺序：① 页签之外的空白带 → ② 页签底色 → ③ 边框 → ④ 文字。
        /// </summary>
        private static void TabControl_DrawItem(object sender, DrawItemEventArgs e)
        {
            TabControl tab = sender as TabControl;
            if (tab == null || tab.IsDisposed) return;
            if (e.Index < 0 || e.Index >= tab.TabCount) return;

            Graphics g = e.Graphics;
            bool dark = AppTheme.IsDark;

            // ── 配色 ──
            // 头带空白：用窗体主背景，与 TabPage 正文（Surface）形成一层"槽"的层次感。
            Color bandColor = AppTheme.Background;
            // 选中页签：与正文同色（底边不画线 = 连成一片）。
            Color selectedBack = AppTheme.Surface;
            // 未选中页签：正文暗一档（深色 26,26,28 / 浅色 226,233,240）。
            Color idleBack = dark ? Color.FromArgb(26, 26, 28) : Color.FromArgb(226, 233, 240);
            Color borderColor = AppTheme.Border;
            Color selectedFore = AppTheme.TextPrimary;
            Color idleFore = AppTheme.TextSecondary;

            Rectangle bounds = e.Bounds;
            bool selected = e.Index == tab.SelectedIndex;
            int stripHeight = tab.DisplayRectangle.Top;

            // ── ① 头带空白（只涂页签矩形之外，与绘制顺序无关）──
            // 系统的头带空白带恒为主题色 240,240,240，深色下是一整条惨白横杠，必须盖掉。
            if (stripHeight > 0)
            {
                Rectangle firstRect = tab.GetTabRect(0);
                Rectangle lastRect = tab.GetTabRect(tab.TabCount - 1);
                using (var band = new SolidBrush(bandColor))
                {
                    // 第一行页签左侧空白（垂直范围严格夹在该行内，多行页签不会盖到下一行）
                    if (firstRect.Left > 0)
                        g.FillRectangle(band, 0, firstRect.Top,
                            firstRect.Left, Math.Max(1, firstRect.Height));
                    // 最后一行页签右侧剩余空白
                    if (lastRect.Right < tab.Width)
                        g.FillRectangle(band, lastRect.Right, lastRect.Top,
                            tab.Width - lastRect.Right, Math.Max(1, lastRect.Height));
                    // 页签行下方到内容区之间（含页签行底边的系统残留线）
                    if (lastRect.Bottom < stripHeight)
                        g.FillRectangle(band, 0, lastRect.Bottom,
                            tab.Width, stripHeight - lastRect.Bottom);
                }
            }

            // ── ② 页签底色 ──
            using (var back = new SolidBrush(selected ? selectedBack : idleBack))
                g.FillRectangle(back, bounds);

            // ── ③ 边框：选中页签不画底边（与正文连通），未选中画全框 ──
            using (var pen = new Pen(borderColor))
            {
                g.DrawLine(pen, bounds.Left, bounds.Top, bounds.Right - 1, bounds.Top);
                g.DrawLine(pen, bounds.Left, bounds.Top, bounds.Left, bounds.Bottom - 1);
                g.DrawLine(pen, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom - 1);
                if (!selected)
                    g.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
            }

            // ── ④ 文字：垂直居中、水平居中、真超长才省略 ──
            // 用 TextRenderer 而不是 Graphics.DrawString：中文在 GDI（TextRenderer）
            // 下的字形与系统原生控件一致，DrawString 会偏细偏淡（全站其它自绘同此约定）。
            // 【不要额外扣左右内边距】ItemSize.Width=0 时系统是按文字全宽算的（实测
            // "汇川 PLC / 设备" 只有 106px），再扣 16px 就被 EndEllipsis 截成
            // "汇川 PLC / ..."（实拍踩过）；系统本身已留够边距。
            TextRenderer.DrawText(g, tab.TabPages[e.Index].Text, tab.Font, bounds,
                selected ? selectedFore : idleFore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis);
        }

        /// <summary>深度优先遍历控件树（含根自身之外的子控件）。</summary>
        private static System.Collections.Generic.IEnumerable<Control> WalkControls(Control root)
        {
            if (root == null) yield break;
            var stack = new System.Collections.Generic.Stack<Control>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                Control c = stack.Pop();
                if (c == null) continue;
                yield return c;
                Control[] children;
                try
                {
                    children = new Control[c.Controls.Count];
                    c.Controls.CopyTo(children, 0);
                }
                catch { continue; }
                for (int i = children.Length - 1; i >= 0; i--)
                {
                    if (children[i] != null) stack.Push(children[i]);
                }
            }
        }

        /// <summary>
        /// 换肤后重刷圆角（V2.18.13）。
        /// <para>Region 是按控件尺寸建的，尺寸/主题变化后要重建，
        /// 否则会出现"拉大后圆角没了"或"换了主题后形状不一致"。</para>
        /// </summary>
        /// <param name="root">根控件（窗体或面板）。</param>
        public static void RefreshAfterTheme(Control root)
        {
            if (root == null || root.IsDisposed) return;
            KxPillApplier.Apply(root, new KxPillApplierOptions
            {
                Shape = KxPillShape.Capsule,
                WatchResize = true,
                SkipSystemBorderedInputs = true,
            });
            // 自绘按钮的颜色不随 AppTheme 递归换肤（AppTheme 跳过库内控件），
            // 换肤后必须在这里按新主题重刷底/字/描边（V2.18.16）。
            StyleButtons(root);
            // 页签自绘的配色是**运行时读 AppTheme**，换肤后只需让 TabControl 重画一次
            // （StyleTabControls 幂等：重复调用不会叠加事件，只会 Invalidate）。
            StyleTabControls(root);
        }

        // ────────────────────────────────────────────────────────────────────
        // 自绘路径转发（V2.18.21）
        //
        // 【为什么加这层】AGENTS.md 约定"宿主代码不直接调库的圆角控件族"——圆角
        // 形状口径（半径/胶囊判定/描边内缩）是工程级视觉约定，必须只有一处事实源。
        // 新建的宿主自绘控件（WindowSlotCell 窗口槽位卡片）需要自己画圆角矩形与
        // 胶囊，因此在这里转发三个纯函数：宿主控件调 UiRound，UiRound 调库。
        // 【调用方注意】返回的 GraphicsPath / Region 都是 GDI+ 句柄，调用方
        // using/Dispose，不能长期缓存（控件尺寸变化后要重建）。
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 圆角矩形 / 胶囊的绘制路径（V2.18.21）。
        /// <para>与 <see cref="RoundRegion"/> 用同一套尺寸/半径，保证"裁剪边界 ==
        /// 绘制边界"（V2.18.15 红线，差 1px 圆角就会被 1-bit Region 切成锯齿）。</para>
        /// <para><b>【X/Y 语义：库 V1.8.4 起由库负责平移，宿主禁止再补】</b>
        /// 库 <c>KxRoundPath.InnerPath(Rectangle)</c> 自 **V1.8.4** 起会按 rect.X/Y 平移路径
        /// （内部 <c>TranslateTo</c>）；V2.18.21 当时库还"只按宽高从 (0,0) 起笔、忽略 X/Y"，
        /// 宿主曾在返回后补过一次 <see cref="TranslatePathTo"/>。**合并库 V1.8.4 后必须删掉
        /// 那次补平移**——两处都平移 = 双重偏移：点位方块/高亮条/抓手短横会被画到两倍坐标处
        /// （实拍表现为"方块跑到格子右下、高亮条压到下一行"）。改库的 InnerPath 平移逻辑前
        /// 先读本条，别让宿主与库各管一半。</para>
        /// </summary>
        /// <param name="rect">绘制矩形（可带 X/Y 偏移，库内已平移，调用方无需处理）。</param>
        /// <param name="pill">true=胶囊（半径=短边一半）；false=圆角矩形（取 radius）。</param>
        /// <param name="radius">圆角半径（px），仅 pill=false 时生效。</param>
        public static GraphicsPath RoundPath(Rectangle rect, bool pill, int radius = 8)
        {
            // 直接转发：V1.8.4 起库已按 rect.X/Y 平移，这里不能再补（否则双重偏移）。
            return KxRoundPath.InnerPath(rect, pill, radius);
        }

        /// <summary>
        /// 内缩描边路径（V2.18.21）：描边画在内缩 1px 的路径上，整条描边都落在
        /// Region 内侧，不会被硬裁出断口（见库 KxRoundPath 头注释实测记录）。
        /// <para>按宽高从 (0,0) 建路径，用于"控件自身边框"（卡片/胶囊本体通常就是整个控件）。
        /// 若要给带偏移的矩形描边，请用接收 <see cref="Rectangle"/> 的重载。</para>
        /// </summary>
        public static GraphicsPath RoundStrokePath(int width, int height, bool pill,
            int radius = 8, int inset = 1)
        {
            return KxRoundPath.StrokePath(width, height, pill, radius, inset);
        }

        /// <summary>
        /// 内缩描边路径（带偏移重载，V2.18.21）：语义同上，但支持 rect.X/Y 非零的矩形
        /// （库内 StrokePath 只收宽高、从 (0,0) 起，这里补平移）。
        /// </summary>
        public static GraphicsPath RoundStrokePath(Rectangle rect, bool pill,
            int radius = 8, int inset = 1)
        {
            GraphicsPath path = KxRoundPath.StrokePath(rect.Width, rect.Height, pill, radius, inset);
            TranslatePathTo(path, rect);
            return path;
        }

        /// <summary>
        /// 把"从 (0,0) 构建的路径"平移到 rect.X / rect.Y（偏移为 0 时原样返回）。
        /// <para><b>只给"库入口本身不收矩形"的场景用</b>：目前仅
        /// <see cref="RoundStrokePath(Rectangle,bool,int,int)"/>（库 <c>StrokePath</c>
        /// 只收宽高、从 (0,0) 起笔）。<see cref="RoundPath(Rectangle,bool,int)"/> **不要**
        /// 再用它——库 V1.8.4 起 <c>InnerPath</c> 自己会平移，重复平移就是双重偏移。</para>
        /// </summary>
        private static void TranslatePathTo(GraphicsPath path, Rectangle rect)
        {
            if (path == null || (rect.X == 0 && rect.Y == 0)) return;
            using (Matrix m = new Matrix())
            {
                m.Translate(rect.X, rect.Y);
                path.Transform(m);
            }
        }

        /// <summary>
        /// 圆角 / 胶囊 Region（自绘控件裁剪区，V2.18.21）。调用方负责 Dispose 旧 Region。
        /// </summary>
        public static Region RoundRegion(int width, int height, bool pill, int radius = 8)
        {
            return KxRoundPath.OuterRegion(width, height, pill, radius);
        }

        /// <summary>
        /// 弹窗圆角化（V2.18.13）：把窗体边框改为 None 并套圆角 Region。
        /// <para><b>注意</b>：改 FormBorderStyle=None 会<b>连系统标题栏一起去掉</b>，
        /// 所以必须在去掉边框的同时补一个自绘标题栏，否则弹窗没有标题、
        /// 也没有关闭按钮——这是本工程各弹窗统一弹出的"标题栏面板"职责。
        /// 本方法只负责"圆角 + 去掉系统边框"，标题栏由调用方补。</para>
        /// <para><b>关键：Region 必须按"最终尺寸"建</b>。构造时 form.Width/Height
        /// 可能还是设计器值（Show 时 WinForms 才按 ClientSize + 边框算最终尺寸），
        /// 早建 Region 会导致"圆角裁剪位置对不上"，实测表现为窗体内容被切掉一块
        /// （SettingsForm 实拍坐实）。所以这里在 <see cref="Form.Shown"/> 时
        /// 用最终尺寸重建一次，并在 Resize 时跟随。</para>
        /// </summary>
        /// <param name="form">目标窗体。</param>
        /// <param name="radius">圆角半径（px）。</param>
        public static void MakeDialogRound(Form form, int radius = DialogCornerRadius)
        {
            if (form == null || form.IsDisposed) return;
            try
            {
                form.FormBorderStyle = FormBorderStyle.None;

                // 按最终尺寸重建 Region 的动作（可重复调用，幂等）。
                Action rebuild = () =>
                {
                    var f2 = form;
                    if (f2 == null || f2.IsDisposed) return;
                    try
                    {
                        using (var path = KxRoundPath.RoundRect(f2.Width, f2.Height, radius))
                        {
                            Region old = null;
                            try { old = f2.Region; } catch { }
                            f2.Region = new Region(path);
                            try { if (old != null) old.Dispose(); } catch { }
                        }
                    }
                    catch { }
                };

                rebuild();
                // Shown：尺寸最终确定后再建一次（这是"内容被切"的关键修复点）。
                form.Shown += (s, e) => rebuild();
                // Resize：拖动/缩放后跟随。
                form.Resize += (s, e) => rebuild();
            }
            catch { /* 圆角失败只影响四角弧，不拦弹窗使用 */ }
        }

        /// <summary>
        /// 主窗体"窗口化圆角"（V3.0.0）：窗口化时四角裁圆弧，**最大化时贴边直角**。
        /// <para><b>为什么主窗体要单独一个入口，不复用 <see cref="MakeDialogRound"/></b>：
        /// ① 弹窗是"永远窗口化"的，套一次 Region 就行；主窗体有"窗口化 ↔ 铺满工作区"
        /// 两态，圆形只在窗口化时有意义——最大化还带圆角会露出桌面四角（像没铺满）；</para>
        /// <para>② 弹窗圆角在 Shown 后尺寸就固定了；主窗体随时可能被用户还原/最大化/
        /// Aero Snap，圆角必须跟着状态与尺寸**重建**，且要能 Dispose 旧 Region。</para>
        /// <para><b>调用方必须显式在状态切换后重建</b>：<c>Bounds = 工作区</c> 触发的
        /// Resize 回调里"是否最大化"字段还是旧值（先改 Bounds 再改标志），只靠 Resize
        /// 会漏一拍 → 最大化后残留圆角 / 还原后没有圆角。故本方法返回重建委托，
        /// 调用方在 MaximizeToWorkArea / RestoreWindowed / SyncMaximizedState 末尾各调一次
        /// （内部有尺寸+状态缓存，重复调用零成本）。</para>
        /// <para><b>DPI 处理</b>：Region 用逻辑像素，路径按物理像素建再 Matrix.Scale(1/dpi)
        /// 换回（与库 KxRoundForm.ApplyRoundRegion 同一套写法）——1.25 倍缩放下圆角
        /// 才不会显得偏小。</para>
        /// </summary>
        /// <param name="form">目标窗体（无边框窗体效果最佳；有系统边框时 Region 会和平滑边缘打架）。</param>
        /// <param name="isMaximized">"当前是否最大化"判定回调；返回 true 时不裁角。</param>
        /// <param name="radius">圆角半径（逻辑像素）。</param>
        /// <returns>重建委托（幂等；状态/尺寸没变时直接返回）。</returns>
        public static Action ApplyWindowCorners(Form form, Func<bool> isMaximized,
            int radius = WindowCornerRadius)
        {
            if (form == null || form.IsDisposed) return () => { };

            // 缓存上次应用的 (宽, 高, 是否最大化, 半径)：拖动改尺寸时 Resize 频率很高，
            // 每次都重建 GraphicsPath + SetWindowRgn 会让拖动发涩；值没变直接跳过。
            int lastW = -1, lastH = -1, lastRad = -1;
            bool lastMax = false, applied = false;

            Action rebuild = () =>
            {
                if (form.IsDisposed) return;
                try
                {
                    bool maximized = false;
                    try { maximized = isMaximized != null && isMaximized(); } catch { }

                    int w = form.Width;
                    int h = form.Height;
                    if (w <= 0 || h <= 0) return;

                    // DPI：DeviceDpi 在句柄创建后才是真实值；构造期（96）算出的圆角
                    // 会在 Shown/Resize 的重建里被修正（调用方已挂这两条事件）。
                    float dpi = 1f;
                    try
                    {
                        int d = form.DeviceDpi;
                        if (d > 0) dpi = d / 96f;
                    }
                    catch { }
                    if (dpi <= 0f) dpi = 1f;

                    int rad = Math.Max(2, (int)Math.Round(radius * dpi));
                    if (applied && lastW == w && lastH == h && lastMax == maximized && lastRad == rad)
                        return;
                    applied = true;
                    lastW = w; lastH = h; lastMax = maximized; lastRad = rad;

                    Region old = null;
                    try { old = form.Region; } catch { }

                    if (maximized)
                    {
                        // 最大化 = 铺满工作区，四角必须贴边：Region=null 交回系统整矩形裁剪。
                        form.Region = null;
                    }
                    else
                    {
                        using (GraphicsPath path = KxRoundPath.RoundRect(
                                   (int)Math.Ceiling(w * dpi), (int)Math.Ceiling(h * dpi), rad))
                        {
                            using (Matrix m = new Matrix())
                            {
                                m.Scale(1f / dpi, 1f / dpi);   // 物理像素路径 → 逻辑坐标 Region
                                path.Transform(m);
                            }
                            form.Region = new Region(path);
                        }
                    }

                    try { if (old != null) old.Dispose(); } catch { }
                }
                catch { /* 圆角失败只影响四角外观，不拦窗口使用 */ }
            };

            rebuild();
            // Shown：尺寸/DPI 最终确定（构造期 DeviceDpi 可能还是 96）；
            // Resize：拖动窗口、Aero Snap、最大化/还原（状态字段由调用方在 Resize
            // 处理链里先同步，再调本委托；缓存保证同尺寸不重复建）。
            form.Shown += (s, e) => rebuild();
            form.Resize += (s, e) => rebuild();
            return rebuild;
        }

        /// <summary>
        /// 给"没有自绘标题栏"的弹窗补一条自绘标题栏（V2.18.13 圆角化的前提）。
        /// <para><b>为什么必须有</b>：WinForms 的 FixedDialog/Sizable 弹窗用的是
        /// **系统标题栏**（画在非客户区），套 Region 裁圆角会把系统标题栏
        /// **一起裁掉**（PoC 实测坐实：标题栏整条消失）。所以要圆角的弹窗
        /// 必须：FormBorderStyle=None + 自绘标题栏（含关闭按钮）。</para>
        /// <para><b>关键：必须同步把窗体增高</b>（本方法的"无损增高"）。
        /// 去掉系统边框后，窗体高度会从"客户区+系统标题栏+边框"缩到"客户区"，
        /// 此时再插入 32px 标题栏（Dock=Top）会把**客户区压矮 32px**——
        /// 里面的 AutoScroll 容器（内容按原高度设计）就会溢出，
        /// 圆角 Region 一裁，表现为"窗体内容被切掉一块"（SettingsForm 实拍坐实）。
        /// 所以本方法在加标题栏前先把窗体 <b>Height 加上标题栏高度</b>，
        /// 保证客户区高度与改造前一致，内容一像素都不动。</para>
        /// <para>标题栏内容：左标题（取窗体 Text）+ 右上角关闭钮（悬停变红）+ 可拖动窗体。</para>
        /// <para><b>已有 pnlHeader 的弹窗不要调本方法</b>（LoginForm 等）——
        /// 它们本来就有横幅标题栏，只需调 <see cref="MakeDialogRound"/>。</para>
        /// </summary>
        /// <param name="form">目标窗体（会被改成 FormBorderStyle=None 并按需增高）。</param>
        /// <param name="title">标题文字；null = 取 form.Text。</param>
        /// <param name="barHeight">标题栏高（px，默认 32，与工程既有横幅接近）。</param>
        /// <returns>
        /// 标题栏面板：
        /// · **null** = 本窗**已有**自绘横幅（本次没新建，跳过补标题栏）；
        /// · **非 null** = 本次新建的标题栏（已自带关闭钮）。
        /// 失败返回 null（调用方按"没有横幅"处理即可）。
        /// </returns>
        public static Panel EnsureRoundDialogHeader(Form form, string title = null, int barHeight = 32)
        {
            if (form == null || form.IsDisposed) return null;
            try
            {
                // 已有自绘标题栏就不重复加。
                // 【识别方式】优先看 Tag 标记（可靠）；回退看"蓝色横幅"（老代码兼容），
                // 但**不能只靠底色**——ApplyTheme 会把横幅底色刷成 Surface 色。
                if (FindDialogHeader(form) != null) return null;

                string text = string.IsNullOrEmpty(title) ? form.Text : title;

                // 【无损增高】去系统边框前先记住客户区尺寸：
                // 改造前窗体高度 = 客户区 + 系统标题栏 + 边框；
                // 去掉边框后若不补高度，插入 32px 标题栏会把客户区压矮 32px，
                // AutoScroll 容器内容溢出 → 圆角 Region 一裁就"内容被切掉一块"
                // （SettingsForm 实拍坐实过这个坑）。
                // 口径：客户区高度保持不变，窗体总高 = 客户区高 + 标题栏高。
                int originalClientH = form.ClientSize.Height;
                int originalClientW = form.ClientSize.Width;

                form.FormBorderStyle = FormBorderStyle.None;
                // 去边框后把客户区恢复到原尺寸（WinForms 可能已按 ClientSize 重算过）。
                form.ClientSize = new Size(originalClientW, originalClientH);
                // 窗体整体增高一个标题栏的高度（补偿去掉的系统标题栏+边框）。
                form.Height = originalClientH + barHeight;

                var bar = new Panel
                {
                    Dock = DockStyle.Top,
                    Height = barHeight,
                    BackColor = Color.FromArgb(52, 152, 219),
                };

                var lbl = new Label
                {
                    Text = text,
                    Dock = DockStyle.Fill,
                    ForeColor = Color.White,
                    Font = new Font("微软雅黑", 10F, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(12, 0, 40, 0),
                };

                var btnClose = new Kaleidoscope.UI.WinForms.KxCloseButton
                {
                    // 常态底色 = 横幅的实际底色（不传则用默认品牌蓝，可能与横幅有色差 →
                    // 右上角出现一块颜色略深的方块，实拍坐过）。
                    NormalBackColor = bar.BackColor,
                    // 【整个关闭按钮贴在最右边（V2.18.15 用户要求）】
                    // 【为什么以前要留 16px 边距】旧做法是"距右 16px"，因为窗体
                    // 右上角被圆角裁掉了，关闭钮贴到最右会伸进裁掉的角里 →
                    // 露出窗体底色（实拍踩过：右上角一块颜色不对的方块）。
                    // 【现在的解法】标题栏 Panel 自己套"顶部两角圆"Region
                    // （KxTopCornerRegion，上面已调），它会把**连同关闭钮**
                    // 超出圆角的那部分一起裁掉 → 关闭钮能真正贴到最右，
                    // 且圆角之外是"空洞"（透出窗体已裁好的角），没有色块。
                    // ⚠️ **关闭钮自己不要再套圆角 Region**——实测那样会让
                    // 抗锯齿弧线被 1-bit 硬裁出锯齿噪点（对比实验 V1 vs V2 坐实：
                    // V2=靠标题栏裁=弧线平滑无杂点，V1=钮自裁=右上角一列灰点）。
                    // 【为什么用 Dock=None + 绝对定位，而不是 Dock=Right】
                    // Dock=Right 会把关闭钮贴到最右、正好落在**窗体圆角**裁掉的那一块里；
                    // Dock 布局还忽略 Margin（实测内缩 16px 无效）。
                    // 绝对定位可精确控制：距右 0px（真正贴最右）。
                    Dock = DockStyle.None,
                    Size = new Size(40, barHeight),
                    Location = new Point(Math.Max(0, bar.Width - 40), 0),
                    Anchor = AnchorStyles.Top | AnchorStyles.Right,
                };
                btnClose.Click += (s, e) => { try { form.Close(); } catch { } };

                bar.Controls.Add(lbl);
                bar.Controls.Add(btnClose);
                // 【Z 序红线】关闭钮必须索引**最小**（最上层）。
                // 实测：Label(Dock=Fill) 索引 0、关闭钮索引 1 时，
                // Fill 的 Label 铺满整条横幅，把关闭钮**盖住**（画面上只有一条蓝带，
                // 关闭钮完全看不见——实拍坐实）。把关闭钮挪到索引 0 即置顶。
                bar.Controls.SetChildIndex(btnClose, 0);

                // 标题栏空白处拖动窗体（无边框窗体没有系统标题栏，必须自己实现）。
                bar.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    if (e.X > bar.Width - 40) return;   // 关闭钮区域不触发拖动
                    try
                    {
                        ReleaseCapture();
                        SendMessage(form.Handle, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
                    }
                    catch { }
                };

                // 【标题栏自己也要圆角】窗体 Region 圆角会把**右上角**一起裁掉，
                // 而标题栏是**子控件**（独立 HWND），它画到被裁掉的角上时会
                // 露出窗体底色（淡蓝白）→ 右上角出现一块颜色不对的方块
                // （实拍踩过：白方块 + 白 ✕ 盖住关闭钮）。
                // 解法：给标题栏单独套一个"**顶部两角圆**"的 Region——
                // 顶部两角与窗体圆角同半径，底边保持直角（与内容区无缝相接）。
                Kaleidoscope.UI.WinForms.KxTopCornerRegion.Apply(bar, 14);

                // 【Dock 布局插入顺序红线】WinForms 按 Controls 集合**索引从大到小**依次扣减边：
                // 索引大的先处理（先扣边）。所以"后加的"控件反而先扣边——
                // 标题栏要占顶部，必须让 pnlScroll(Dock=Fill) 与 pnlBottom(Dock=Bottom)
                // **先**处理（它们索引更小），标题栏**后**处理（索引最大）。
                // 正确做法：把标题栏 Add 到 Controls 末尾（索引最大），
                // 且**不要**再 BringToFront（那会把索引提到 0，反而让它最后处理、
                // 顶部不被扣掉，内容被切——SettingsForm 实拍坐实过这个坑）。
                form.Controls.Add(bar);
                // 标记为"这是弹窗标题栏"（供后续识别与补关闭钮用）。
                bar.Tag = HeaderTag;

                // 【内容整体下移一个标题栏高度】——补标题栏把顶部 32px 占了，
                // 原本顶部就有绝对定位内容的窗（WindowPointForm 的 lblHint 在 Y=14）
                // 会被标题栏**盖住**（文字被切一半，实拍坐实）。
                // 这里把"顶部区域（y < 标题栏高）的绝对定位控件"整体下移，
                // 保证它们落到标题栏下方、不被遮挡。
                ShiftTopContentDown(form, barHeight);

                return bar;
            }
            catch
            {
                return null;
            }
        }
        /// <summary>
        /// 补标题栏后，把"原本贴在窗体顶部"的绝对定位控件整体下移一个标题栏高度。
        /// <para><b>为什么需要</b>：补的标题栏是 Dock=Top，会占掉顶部 32px。
        /// 而不少弹窗的顶部内容是**绝对定位**的（WindowPointForm 的 lblHint 在
        /// Y=14），补完标题栏后它就落在标题栏**底下** → 被盖住、文字被切一半
        /// （实拍坐实）。</para>
        /// <para><b>处理范围</b>：只挪"Dock=None 且顶边在标题栏高度以内"的控件；
        /// Dock=Fill/Top/Bottom 的容器自己会参与 Dock 布局，不用管。</para>
        /// </summary>
        /// <param name="form">目标窗体。</param>
        /// <param name="barHeight">标题栏高度（px）。</param>
        private static void ShiftTopContentDown(Form form, int barHeight)
        {
            if (form == null || form.IsDisposed || barHeight <= 0) return;
            try
            {
                foreach (Control c in form.Controls)
                {
                    if (c.Dock != DockStyle.None) continue;      // Dock 容器自己会布局
                    if (c.Top >= barHeight) continue;            // 本来就不在顶部区域
                    c.Top += barHeight;                          // 下移，避开标题栏
                }
            }
            catch { /* 下移失败只是内容被标题栏压住一点，不拦弹窗使用 */ }
        }

        /// <summary>
        /// 找出弹窗的自绘标题栏（顶部 Dock 的横幅面板）。
        /// <para><b>识别优先级</b>：① Tag 标记（<see cref="HeaderTag"/>，最可靠）；
        /// ② 顶部 Dock + 高度合适（24~80px）的面板；
        /// ③ 蓝色横幅（仅作补充）。</para>
        /// <para><b>为什么不能只靠底色</b>：<c>ApplyTheme()</c> 会调
        /// <c>AppTheme.ApplyTo(this)</c> 递归上色，把所有 Panel 刷成 Surface 色
        /// （白/深灰）——蓝色横幅会被刷掉，靠底色判断就找不到横幅了
        /// （LoginForm 实拍踩过：结果关闭钮压根没被加上去）。</para>
        /// <para><b>为什么判据②也要</b>：TabControl 之类的容器也可能是顶部 Dock，
        /// 但高度远大于 80px（对话框标题栏只有 32~56px），按高度即可区分。</para>
        /// </summary>
        /// <param name="form">弹窗窗体。</param>
        /// <returns>标题栏面板；找不到返回 null。</returns>
        public static Panel FindDialogHeader(Form form)
        {
            if (form == null || form.IsDisposed) return null;
            try
            {
                Panel fallback = null;
                Panel byHeight = null;
                foreach (Control c in form.Controls)
                {
                    var p = c as Panel;
                    if (p == null) continue;
                    if (p.Dock != DockStyle.Top) continue;
                    if (p.Height < 24 || p.Height > 80) continue;
                    // ① Tag 标记（首选）
                    if (p.Tag is string tag && tag.Contains(HeaderTag)) return p;
                    // ② 顶部 Dock + 高度合适
                    if (byHeight == null) byHeight = p;
                    // ③ 蓝色横幅（补充）
                    if (fallback == null
                        && p.BackColor.ToArgb() == Color.FromArgb(52, 152, 219).ToArgb())
                        fallback = p;
                }
                // 【优先级】Tag > 蓝色横幅 > 高度合适的顶部面板。
                // 为什么蓝色要排在"高度"前面（V2.18.18 修正）：对话框里可能有多条 Dock=Top
                // 的矮面板（标题栏 56px + 筛选条 46px），只按高度取"第一个找到的"会把筛选条
                // 误认成标题栏（ReportForm 实拍：红 ✕ 被加到筛选条上）。蓝色横幅是本工程
                // 标题栏的稳定外观特征，比"谁先被 Add"可靠；两者都没有时再退回高度判据。
                return fallback ?? byHeight;
            }
            catch { return null; }
        }

        /// <summary>
        /// 给弹窗的**已有横幅标题栏**补一个右上角关闭按钮（V2.18.13）。
        /// <para><b>为什么单独一个方法</b>：本工程 6 个弹窗（LoginForm / SerialInputForm /
        /// ScannerFailForm / ModelIndexEditForm / ActivationForm / S7RelayConfigForm）
        /// 自带蓝色横幅标题栏（pnlHeader），它们**不**走
        /// <see cref="EnsureRoundDialogHeader"/>（那方法只给没横幅的弹窗补一条），
        /// 所以关闭按钮要单独往已有横幅上加。</para>
        /// <para><b>样式</b>：自绘 <c>KxCloseButton</c>（✕ 字符，默认透明底），
        /// **鼠标悬停时整块变红**（Windows 惯例，一眼可知"这扇窗要关掉"）。
        /// 不用原生 Button：它的系统边框裁不掉，在自绘横幅上会露一圈系统灰边。</para>
        /// <para><b>幂等</b>：横幅里已有 KxCloseButton 则跳过（重复调用不叠加）。</para>
        /// </summary>
        /// <param name="form">弹窗窗体（点关闭钮时 Close 它）。</param>
        /// <param name="header">横幅面板（pnlHeader）。</param>
        public static void EnsureCloseButton(Form form, Panel header)
        {
            if (form == null || header == null) return;
            try
            {
                // 【幂等】以下任一情况都跳过，绝不在同一条标题栏上叠第二个关闭钮：
                //  ① 已有库内自绘关闭钮 KxCloseButton（本方法上次加过）；
                //  ② 横幅里已经自带"关闭"语义的按钮——典型：ReportForm 的自绘菜单栏
                //     右下角三按钮（最小化/最大化/关闭，AccessibleName/Text = 关闭/Close）。
                //     2026-12-04 现场实拍：该校验缺失时报表窗筛选条上多出一个红 ✕。
                //     判据用 AccessibleName/Text（不依赖具体控件类型，TitleBarButton 是窗体私有类，
                //     库层看不到）；中英文都认，避免切语言后判据失效。
                foreach (Control c in header.Controls)
                {
                    if (c is Kaleidoscope.UI.WinForms.KxCloseButton) return;
                    if (IsCloseLikeControl(c)) return;
                }

                // 标记横幅（供 FindDialogHeader / ApplyTheme 识别——不能靠底色猜：
                // ApplyTheme 会把 Panel 刷成 Surface 色，底色判据会失效）。
                header.Tag = (header.Tag as string ?? string.Empty) + "|" + HeaderTag;

                // 【标题栏自己也要圆角】窗体 Region 圆角会把右上角裁掉，
                // 标题栏是子控件（独立 HWND）画到那儿会露出窗体底色 →
                // 右上角一块颜色不对的方块（实拍坐实）。
                // 给标题栏单独套"顶部两角圆"，与窗体圆角对齐。
                Kaleidoscope.UI.WinForms.KxTopCornerRegion.Apply(header, 14);

                var btnClose = new Kaleidoscope.UI.WinForms.KxCloseButton
                {
                    // 常态底色 = 横幅的实际底色（不传则用默认品牌蓝，可能与横幅有色差 →
                    // 右上角出现一块颜色略深的方块，实拍坐过）。
                    NormalBackColor = header.BackColor,
                    // 【整个关闭按钮贴在最右边（V2.18.15 用户要求）】
                    // 标题栏 Panel 自己套"顶部两角圆"Region（下面已调），
                    // 会把连同关闭钮超出圆角的部分一起裁掉 → 真正贴最右且无色块。
                    // ⚠️ 关闭钮自己不要再套圆角 Region（会出锯齿噪点，实测坐实）。
                    // 【为什么用 Dock=None + 绝对定位，而不是 Dock=Right】
                    // Dock=Right 会把关闭钮贴到最右、正好落在**窗体圆角**裁掉的那一块里
                    // → 右上角出现一块颜色不对的方块（实拍坐过：白方块 + 白 ✕）。
                    // Dock 布局还忽略 Margin（实测内缩 16px 无效）。
                    // 绝对定位可精确控制：距右 0px（真正贴最右）。
                    Dock = DockStyle.None,
                    Size = new Size(40, header.Height),
                    Location = new Point(Math.Max(0, header.Width - 40), 0),
                    Anchor = AnchorStyles.Top | AnchorStyles.Right,
                };
                btnClose.Click += (s, e) => { try { form.Close(); } catch { } };

                // 【Dock 顺序红线 · 必须遵守】WinForms 按 Controls 集合**索引从大到小**
                // 依次扣减边：索引大的**先**处理（先扣边）。
                //   · Dock=Right/Fill 的先后：Dock=Fill 必须**索引最小**（最后处理、填剩余区），
                //     关闭钮（Dock=Right）必须**索引更大**（先扣掉右边 40px）。
                //   · 标题 Label 是 Dock=Fill → 它必须索引最小。
                // 原实现"先 Add 关闭钮"会让标题 Label 变成索引更大者 → Fill 抢先把
                // 整个区域占满，关闭钮被**盖住看不见**（实拍踩过：右上角空白）。
                // 正确做法：把关闭钮 Add 到最后（索引最大），并把它 SetChildIndex 到
                // 标题 Label 之后，确保 Fill 标签索引最小。
                Control titleLabel = null;
                foreach (Control c in header.Controls)
                {
                    if (c is Label lbl && lbl.Dock == DockStyle.Fill) { titleLabel = lbl; break; }
                }
                if (titleLabel != null)
                {
                    // 标题 Label 让出右侧 40px 给关闭钮（否则文字会压在钮下面）。
                    titleLabel.Padding = new Padding(titleLabel.Padding.Left, titleLabel.Padding.Top,
                        40, titleLabel.Padding.Bottom);
                    // 标题 Label 必须索引最小（Fill 最后处理、填剩余区）。
                    header.Controls.SetChildIndex(titleLabel, 0);
                }
                header.Controls.Add(btnClose);
                // 【Z 序红线】关闭钮必须索引**最小**（最上层）——否则被
                // Dock=Fill 的标题 Label 盖住（实拍坐过：看不见）。
                header.Controls.SetChildIndex(btnClose, 0);
            }
            catch (Exception ex)
            {
                LogHelper.Warn("弹窗关闭按钮添加失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>
        /// 判断控件是否是"关闭"语义的按钮（供 <see cref="EnsureCloseButton"/> 幂等判断用）。
        /// <para><b>为什么按可访问性名字/文本判、而不看类型</b>：宿主可能自带完整自绘标题栏，
        /// 其关闭钮是各窗体自己的私有类型（如 ReportForm.TitleBarButton），库层引用不到；
        /// 但这类按钮都会把 <c>AccessibleName</c> 或 <c>Text</c> 设为"关闭"/"Close"。
        /// 中英文都认，切换语言后判据依然有效。</para>
        /// </summary>
        private static bool IsCloseLikeControl(Control c)
        {
            if (c == null) return false;
            return string.Equals(c.AccessibleName, "关闭", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.AccessibleName, "Close", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Text, "关闭", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Text, "Close", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 弹窗圆角化总入口（V2.18.13）——各弹窗构造末尾统一调这一个方法。
        /// <para>做四件事：
        /// ① <b>补标题栏</b>：没有自绘横幅标题栏的弹窗补一条（蓝色 + 关闭钮 + 可拖动）；
        ///    已有横幅的（LoginForm 等）跳过；
        /// ② <b>给已有横幅加关闭钮</b>：悬停变红的自绘 ✕；
        /// ③ <b>圆角裁剪</b>：FormBorderStyle=None + Region 圆角；
        /// ④ <b>内容胶囊化</b>：窗内按钮/色块标签套圆角（按宽高比自动分档）。</para>
        /// <para><b>调用时机</b>：弹窗构造函数末尾（InitializeComponent 之后）——
        /// 控件树建完才知道有哪些控件可裁。</para>
        /// <para><b>为什么圆角要等 Shown 再最终确定</b>：Region 是按窗体尺寸建的，
        /// 构造时尺寸可能还没定（Show 时才按 ClientSize 算最终值），早建会裁错位置
        /// （实测 SettingsForm 内容被切掉一块）。故本方法挂 Shown 回调做最终重建。</para>
        /// </summary>
        /// <param name="form">目标弹窗。</param>
        /// <param name="title">标题文字；null = 取 form.Text。</param>
        public static void MakeFormRound(Form form, string title = null)
        {
            if (form == null || form.IsDisposed) return;
            try
            {
                // ① 标题栏（已有则跳过）
                Panel header = EnsureRoundDialogHeader(form, title);
                // ② 已有横幅的弹窗：补关闭钮（补出来的那条已自带关闭钮，跳过）
                if (header == null)
                {
                    var existing = FindDialogHeader(form);
                    if (existing != null) EnsureCloseButton(form, existing);
                }
                // ③ 窗体圆角（内部会在 Shown 时按最终尺寸重建）
                MakeDialogRound(form);
                // ④ 内容圆角化
                ApplyDialog(form);

                // Shown 时再刷一次内容圆角（此时布局完成，控件尺寸最终确定，
                // 裁出来的形状才准；构造期控件尺寸可能还是 0 或默认值）。
                form.Shown += (s, e) =>
                {
                    try { ApplyDialog(form); }
                    catch { }
                };
            }
            catch (Exception ex)
            {
                LogHelper.Warn("弹窗圆角化失败（不影响功能）：" + ex.Message);
            }
        }
    }
}
