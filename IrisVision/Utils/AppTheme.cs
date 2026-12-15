using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Utils
{
    /// <summary>
    /// 界面深色/浅色主题管理器（V2.16.2 新增）。
    ///
    /// 【定位】与 <see cref="I18n"/> 对等的全局外观开关：内存里只存当前是深还是浅，
    /// 切换即触发 <see cref="ThemeChanged"/>，常驻窗体（MainForm）订阅后全量重刷；
    /// 模态对话框（ShowDialog）在打开瞬间调一次 <see cref="ApplyTo"/> 按当前主题上色即可
    /// （模态期间切主题入口在主界面、点不到，所以不需要订阅事件，和 I18n 同理）。
    ///
    /// 【持久化】当前主题同时存进 AppConfig.Theme（"Light"/"Dark"，默认浅色），切换即写盘，
    /// 重启后保持；json 被手改成非法值时 <see cref="Normalize"/> 回落浅色，绝不崩。
    ///
    /// 【语义色保留红线】OK=绿、NG=红、PLC黄/绿/红、主按钮蓝底白字、横幅白字都是"业务语义"，
    /// 换主题绝不能把它们洗成普通文字色——ApplyOne 里凡是命中语义色的一律跳过（只换底板/普通文字）。
    /// 新增语义色时把它的 RGB 加进 IsSemanticColor，否则切主题会误改状态色。
    ///
    /// 【为什么不用系统主题/第三方换肤库】项目离线编译（libs 直引、不走 NuGet），
    /// WinForms 原生对深色支持很弱（Button/ComboBox 下拉仍系统绘制），自写递归上色最直接可靠；
    /// 配色常量收敛在这里一处，改深色 shades 只动本文件。
    /// </summary>
    public static class AppTheme
    {
        /// <summary>浅色主题标识（存盘值，大小写不敏感）。</summary>
        public const string Light = "Light";

        /// <summary>深色主题标识（存盘值，大小写不敏感）。</summary>
        public const string Dark = "Dark";

        private static string _theme = Light;

        /// <summary>
        /// 静态构造：把初始主题同步给库内毛玻璃弹窗（KxFrostDialog）。
        /// <para>库不依赖宿主主题类型，磨砂色必须由宿主换算后传过去；
        /// 这里保证"程序启动到第一次切换主题之间"打开的弹窗也是正确色调。</para>
        /// <para>【V2.18.57 恢复全屏毛玻璃遮罩】V2.18.55 曾按用户要求把
        /// <c>KxFrostDialog.FrostOverlayEnabled</c> 置 false（弹窗直接浮在桌面上）；
        /// 现用户要求"打开所有弹窗的背景模糊"，故**恢复默认 true**——不再显式赋值，
        /// 用库默认值即可（库该属性默认 true，见 KxFrostDialog 注释）。
        /// 各窗体里的 <c>KxFrostDialog.ShowDialog</c> 调用点本来就没改过，
        /// 恢复后自动重新获得"整屏毛玻璃 + 淡入"遮罩，零改动。</para>
        /// <para><b>为什么删掉那行赋值而不是写 <c>= true</c></b>：库的默认值就是 true，
        /// 宿主再写一遍等于"用宿主代码覆盖库默认"，将来库若改默认值（如按系统能力
        /// 自动降级）宿主会把它的判断顶掉。宿主只应表达"我不干预"。</para>
        /// </summary>
        static AppTheme()
        {
            SyncFrostOptions();
            SyncKxThemeTokens();
        }

        /// <summary>
        /// 当前主题（"Light" 浅色 / "Dark" 深色），赋值即切换并触发 ThemeChanged。
        /// 非法值一律回落浅色（配置被手改脏也不崩，旧配置缺字段默认浅色、与历史外观一致）。
        /// 只应在 UI 线程赋值（主界面主题按钮），订阅者同步收到通知。
        /// </summary>
        public static string Theme
        {
            get { return _theme; }
            set
            {
                string normalized = Normalize(value);
                if (normalized == _theme) return;
                _theme = normalized;
                SyncFrostOptions();
                SyncKxThemeTokens();
                EventHandler handler = ThemeChanged;
                if (handler != null)
                {
                    try { handler(null, EventArgs.Empty); }
                    catch { /* 单个订阅者异常不阻断其他订阅者（与 I18n 同策略） */ }
                }
            }
        }

        /// <summary>
        /// 把当前深浅色换算成库内毛玻璃参数，供 `KxFrostDialog.ShowDialog` 默认使用。
        /// <para>改磨砂观感（缩小倍率/模糊半径/磨砂色 alpha）先读库 KxFrost.cs 头注释；
        /// 宿主这里只决定"浅色还是深色"，不另存一套参数，避免两处漂移。</para>
        /// </summary>
        private static void SyncFrostOptions()
        {
            KxFrostDialog.DefaultOptions = KxFrostOptions.ForTheme(IsDark);
        }

        /// <summary>
        /// 把当前深浅色同步给库内色板 `KxThemeTokens`（V3.0.1 新增）。
        ///
        /// <para>【为什么必须同步】库内自绘控件（`KxDateTimePicker`、`KxCalendarGrid`、
        /// `KxClockDial`、`KxPillButton` 等）的配色**不读宿主 AppTheme**，而是统一取库内
        /// 静态色板 `KxThemeTokens`（库要在 WinForms/WPF 两栈独立可用，不能反向依赖宿主）。
        /// 宿主若不同步，切深色主题后这些控件仍是浅色底 + 深色字，与周围深色面板割裂——
        /// 报表窗筛选条里的日期时间框就是首个暴露点（V3.0.1 改用库控件后）。</para>
        ///
        /// <para>【为什么能自动重绘】`SetIsDark` 内部值未变直接 return（幂等、不空转），
        /// 值变则自增版本号并广播 `Changed`；库控件都在句柄创建时订阅、销毁时退订
        /// （库内文件头有"静态事件根住实例=整窗泄漏"的血泪注释，订阅方已按规矩做）。
        /// 宿主这里只负责"告知当前主题"，不持有任何控件引用。</para>
        ///
        /// <para>【时序】必须在 `ThemeChanged` 广播**之前**同步（setter 里先 Sync 再 Invoke）：
        /// 订阅者的 `ApplyTheme()` 会遍历控件上色，那时库控件的底色/文字色应已是新主题。</para>
        /// </summary>
        private static void SyncKxThemeTokens()
        {
            KxThemeTokens.SetIsDark(IsDark);
        }

        /// <summary>当前是否为深色（浅色返回 false）。界面代码按它选分支文本/配色。</summary>
        public static bool IsDark => string.Equals(_theme, Dark, StringComparison.OrdinalIgnoreCase);

        /// <summary>主题切换事件：MainForm 等常驻窗体订阅后全量重刷界面配色。</summary>
        public static event EventHandler ThemeChanged;

        /// <summary>
        /// 把任意输入归一成规范主题值："Dark"（大小写不敏感）→ 深色，其余一切（含 null/空/非法）→ 浅色。
        /// ConfigStore.ApplyDefaults 与本属性 setter 统一走这里，json 手改脏值不会让界面崩。
        /// </summary>
        public static string Normalize(string theme)
        {
            if (string.Equals(theme, Dark, StringComparison.OrdinalIgnoreCase)) return Dark;
            return Light;
        }

        // ────────────── 配色常量 ──────────────
        // 浅色 = 历史外观像素级保留（MainForm.Designer 里的 240,245,250 系），老用户无感；
        // 深色 = VS 深色系（37,37,38 底 + 220 文字），保证文字可读、语义色仍醒目。

        /// <summary>窗体/矩阵主背景（浅色=历史淡蓝 240,245,250；深色=37,37,38）。</summary>
        public static Color Background => IsDark ? Color.FromArgb(37, 37, 38) : Color.FromArgb(240, 245, 250);

        /// <summary>
        /// 主窗体顶栏底端色 = 业务条/状态栏/表格表头底色（V3.0.6 渐变版）。
        /// <para><b>为什么从"纯色顶栏"改成"渐变顶栏"</b>：V3.0.6 第一版把自绘标题栏刷成近白
        /// 247,250,254 纯色并去掉 1px 分割线，用户看后要求"顶栏要有明显渐变、不能是一块死色"。
        /// 于是自绘标题栏改为<b>垂直渐变</b>：顶部 <see cref="TitleBarGradientTop"/> → 底部
        /// 本属性（= 业务条底色），两段在标题栏底边严丝合缝，看不见接缝。</para>
        /// <para><b>为什么业务条/状态栏不一起渐变</b>：业务条上有 8 个 Label（AutoSize、默认继承
        /// 父面板底色）和胶囊下拉/输入框（自绘时按"父容器底色"铺四角）。它们铺的都是<b>纯色</b>，
        /// 一旦父面板画渐变，每个控件都会露出自己的方块底。所以口径是：<b>只有自绘的标题栏渐变，
        /// 业务条/状态栏保持纯色并取渐变尾色</b>——视觉上 44px 渐变 + 48px 同色收尾，仍然连贯。</para>
        /// <para><b>与显示区的衔接</b>：本属性比 <see cref="Background"/> 略深一点点（浅色 4 级、
        /// 深色 1 级），是"很淡的一层"而不是硬边；<b>永远不要</b>给顶栏/业务条之间加回 1px 分割线
        /// （<c>KxTitleBar.ShowBottomDivider</c> 必须保持 false，那是用户明确否掉的方案）。</para>
        /// </summary>
        public static Color TitleBar => IsDark ? Color.FromArgb(38, 38, 40) : Color.FromArgb(236, 242, 249);

        /// <summary>
        /// 自绘标题栏垂直渐变的<b>顶部</b>色（V3.0.6 渐变版；浅色=纯白、深色=偏亮的石墨灰）。
        /// <para>只有 <c>KxTitleBar</c> 这一块用它，业务条/状态栏一律用 <see cref="TitleBar"/>。
        /// 两端的色差（浅色 19 级 / 深色 18 级）就是"渐变感"的来源：太小等于纯色，
        /// 拉太开会在标题栏底边形成新的硬边，改之前先在 1366×768 与 1920×1080 两档目检。</para>
        /// </summary>
        public static Color TitleBarGradientTop => IsDark ? Color.FromArgb(56, 56, 60) : Color.White;

        /// <summary>普通面板/内容面板底（浅色=白；深色=51,51,55）。对话框白面板、设置页内容区走这里。</summary>
        public static Color Surface => IsDark ? Color.FromArgb(51, 51, 55) : Color.White;

        /// <summary>普通文字主色（浅色=历史深蓝灰 52,73,94；深色=220,220,220）。Label/CheckBox 文案走这里。</summary>
        public static Color TextPrimary => IsDark ? Color.FromArgb(220, 220, 220) : Color.FromArgb(52, 73, 94);

        /// <summary>次要文字色（浅色=100,100,100 灰；深色=170,170,170）。提示/小字走这里。</summary>
        public static Color TextSecondary => IsDark ? Color.FromArgb(170, 170, 170) : Color.FromArgb(100, 100, 100);

        /// <summary>输入框底（TextBox/ComboBox/NumericUpDown，浅色=白；深色=62,62,68）。</summary>
        public static Color InputBackground => IsDark ? Color.FromArgb(62, 62, 68) : Color.White;

        /// <summary>输入框文字色（与 TextPrimary 同值，单独命名方便以后分开调）。</summary>
        public static Color InputText => TextPrimary;

        /// <summary>
        /// 库内自绘输入框底（V3.0.6）：取库色板 <c>KxThemeTokens.InputBg</c>，与全站
        /// <c>KxPillComboBox</c>/<c>KxPillInput</c> 同源（浅色 250,250,255 / 深色 10,19,34）。
        /// <para><b>为什么不直接用 <see cref="InputBackground"/></b>：库控件（弹窗里的下拉框、
        /// 输入框）走的是库色板，两者深色值不同（62,62,68 vs 10,19,34）。业务条上并排摆着
        /// <c>KxPillComboBox</c>（库自管色）与 <c>KxPillDisplay</c>（不读色板、只能宿主设色），
        /// 后者若用宿主 InputBackground 就会与前者出现肉眼可见的色差。</para>
        /// <para><b>使用口径</b>：凡"要紧贴着一个库自绘输入框"的宿主控件（如业务条的序列号只读框），
        /// 底色/字色/描边一律取下面三个转发值，不要另起一套。</para>
        /// </summary>
        public static Color KxInputBackground => KxThemeTokens.Get(KxToken.InputBg);

        /// <summary>库色板正文前景（与 <see cref="KxInputBackground"/> 配套；深色=220,220,220）。</summary>
        public static Color KxInputFore => KxThemeTokens.Get(KxToken.Fore);

        /// <summary>库色板输入框描边（与 <see cref="KxInputBackground"/> 配套；深色=68,68,72）。</summary>
        public static Color KxInputBorder => KxThemeTokens.Get(KxToken.InputBorder);

        /// <summary>次按钮底（非主按钮，浅色=历史 236,240,245；深色=62,62,68）。主按钮蓝底两主题共用、不走这里。</summary>
        public static Color SecondaryButtonBackground => IsDark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(236, 240, 245);

        /// <summary>主按钮蓝（品牌色，两主题共用、绝不随主题变）：52,152,219，白字。</summary>
        public static Color PrimaryBlue => Color.FromArgb(52, 152, 219);

        /// <summary>显示窗口空态卡底（CameraDisplayControl，浅色=历史 220,231,243；深色=62,62,66）。</summary>
        public static Color CardBackground => IsDark ? Color.FromArgb(62, 62, 66) : Color.FromArgb(220, 231, 243);

        /// <summary>表格网格线色（浅色=200,210,225；深色=68,68,72）。</summary>
        public static Color Border => IsDark ? Color.FromArgb(68, 68, 72) : Color.FromArgb(200, 210, 225);

        /// <summary>
        /// 是否语义色（命中即保留 hue、不随主题改成普通文字色）：
        /// OK绿 46,158,107 / NG红 229,72,77 / PLC黄 240,173,78 / 主按钮蓝 52,152,219 /
        /// 代码里直接用的 Green/Red/Gray（DeveloperModeForm 状态灯）/ White（蓝底白字）。
        /// 白字保留是关键——横幅/主按钮的白字若被改成深色字会直接看不见。
        /// <para>⚠️ 判定的是"这个颜色有语义、别洗成灰"，<b>不等于</b>"深色主题下原样使用"：
        /// 灰 128,128,128 / 纯红 255,0,0 这类低亮度色在深底上对比度只有 3.1~3.2，看着发暗，
        /// 实际用作文字走 <see cref="ResolveForeColor"/> 抬亮（那是 V3.0.6 可读性优化）。</para>
        /// </summary>
        public static bool IsSemanticColor(Color c)
        {
            if (c.ToArgb() == Color.FromArgb(46, 158, 107).ToArgb()) return true;   // OK绿
            if (c.ToArgb() == Color.FromArgb(229, 72, 77).ToArgb()) return true;    // NG红
            if (c.ToArgb() == Color.FromArgb(240, 173, 78).ToArgb()) return true;   // PLC黄
            if (c.ToArgb() == Color.FromArgb(52, 152, 219).ToArgb()) return true;   // 主按钮蓝
            if (c.ToArgb() == Color.Green.ToArgb()) return true;
            if (c.ToArgb() == Color.Red.ToArgb()) return true;
            if (c.ToArgb() == Color.Gray.ToArgb()) return true;
            if (c.ToArgb() == Color.White.ToArgb()) return true;                    // 蓝底白字
            return false;
        }

        /// <summary>
        /// 把一个"当前前景色"换算成本主题下该用的文字色（V3.0.6 新增，深色可读性优化）。
        ///
        /// <para><b>为什么需要它</b>：旧 <see cref="ApplyOne"/> 只有两条路——语义色<b>原样保留</b>、
        /// 其余一律刷 <see cref="TextPrimary"/>。而工程里大量状态文字直接写的是
        /// <c>Color.Gray</c>（未连接/占位）、<c>Color.Red</c>（无设备/失败）、
        /// OK 绿 / NG 红。这些颜色在浅色白底上没问题，到深色 37~51 的底上对比度只剩
        /// <b>3.1~3.9</b>（WCAG 正文建议 ≥4.5），现场反馈"深色下很多文字不显眼"就是它们。</para>
        ///
        /// <para><b>口径</b>：只动<b>文字色（ForeColor）</b>——实心色块（OK/NG 徽标、状态灯圆点）
        /// 走的是 BackColor，本方法绝不参与，语义块颜色两主题恒定。深色下把低亮度的语义色
        /// 换成<b>同色系但更亮</b>的一档（灰→170、纯红→255,120,120、OK绿→95,205,150、
        /// NG红→255,125,130），黄/蓝/白本来在深底上就够亮，原样保留。</para>
        ///
        /// <para><b>浅色主题零变化</b>：直接返回入参，历史外观像素级不动。</para>
        /// </summary>
        /// <param name="current">控件当前的 ForeColor（可能是语义色，也可能是被刷过的主题色）。</param>
        /// <returns>本主题下应当用于绘制的文字色。</returns>
        public static Color ResolveForeColor(Color current)
        {
            int argb = current.ToArgb();

            // 深色档（下面"抬亮"输出的那一档）。先认它们，保证 **反复调用幂等**：
            // ApplyTheme 可能在"构造时 + 切主题时"跑多次，若第二次把 170 当普通文字刷成
            // TextPrimary(220)，语义灰就丢了；切回浅色还要能还原成 Gray。
            var darkGray = Color.FromArgb(170, 170, 170);
            var darkRed = Color.FromArgb(255, 120, 120);
            var darkGreen = Color.FromArgb(110, 210, 130);
            var darkOk = Color.FromArgb(95, 205, 150);
            var darkNg = Color.FromArgb(255, 125, 130);
            if (argb == darkGray.ToArgb()) return IsDark ? darkGray : Color.Gray;
            if (argb == darkRed.ToArgb()) return IsDark ? darkRed : Color.Red;
            if (argb == darkGreen.ToArgb()) return IsDark ? darkGreen : Color.Green;
            if (argb == darkOk.ToArgb()) return IsDark ? darkOk : Color.FromArgb(46, 158, 107);
            if (argb == darkNg.ToArgb()) return IsDark ? darkNg : Color.FromArgb(229, 72, 77);

            if (!IsSemanticColor(current)) return TextPrimary;
            if (!IsDark) return current;   // 浅色：语义色原样（历史外观不变）

            if (argb == Color.Gray.ToArgb()) return darkGray;                                  // 未连接/占位
            if (argb == Color.Red.ToArgb()) return darkRed;                                     // 纯红状态字
            if (argb == Color.Green.ToArgb()) return darkGreen;                                 // 纯绿状态字
            if (argb == Color.FromArgb(46, 158, 107).ToArgb()) return darkOk;                    // OK 绿
            if (argb == Color.FromArgb(229, 72, 77).ToArgb()) return darkNg;                     // NG 红
            return current;   // 白（蓝底白字）/ 品牌蓝 / PLC 黄：深底上对比度已达标
        }

        /// <summary>
        /// 对一棵控件树全量上色（递归，父先子后）。
        /// 空/已释放控件直接返回；在 UI 线程调用（构造末尾、主题切换事件、热更重建后）。
        /// 图片区（PictureBox）与 OK/NG 自绘徽标（OkNgBadge 在 CameraDisplayControl 内部、不挂树上）跳过。
        /// </summary>
        public static void ApplyTo(Control root)
        {
            if (root == null || root.IsDisposed) return;
            try { ApplyOne(root); }
            catch { /* 单个控件上色失败不阻断整树（极端自定义控件容错） */ }
            Control[] children;
            try { children = new Control[root.Controls.Count]; root.Controls.CopyTo(children, 0); }
            catch { return; }
            foreach (var child in children)
            {
                if (child == null) continue;
                ApplyTo(child);
            }
        }

        // ────────────────────────────────────────────────────────────────
        // 系统控件原生主题（V3.0.6 深色化收尾）
        //
        // 【为什么需要】WinForms 有一批"壳"是**系统绘制**、颜色由视觉样式（VisualStyle）
        // 决定，宿主设 BackColor 根本管不到：滚动条（TextBox/ListBox/TreeView/表格里的）、
        // NumericUpDown 的上下箭头、DataGridView 的滚动条。深色主题下它们仍是惨白的
        // 系统外观，是全站深色化最后一块破绽（设置页实拍坐实）。
        //
        // 【做法】`uxtheme!SetWindowTheme(hwnd, "DarkMode_Explorer", null)` —— 让系统按
        // Explorer 深色视觉样式重画该窗口及其子窗口。实验实测：滚动条 240,240,240 → 23,23,23。
        // 浅色主题传 null 恢复系统默认（可逆、幂等）。
        //
        // 【三条红线】
        // ① **必须句柄创建之后**：ApplyTo 在窗体构造末尾调用时多数控件句柄还没建，
        //    `SetWindowTheme(IntPtr.Zero)` 等于什么都没做。未建句柄就挂一次性
        //    `HandleCreated` 回调补设（用 ConditionalWeakTable 去重，绝不用 Tag——
        //    Tag 是宿主业务字段，抢用会破坏 HeaderTag 等既有约定）。
        // ② **只用 -= += 保证不重复订阅**：换肤会反复调 ApplyTo，直接 += 会挂着 N 个回调。
        // ③ **不要对 TextBox/ComboBox 本体设**：实测会把宿主设好的深底洗回系统色
        //    （只对滚动条类、表格、列表、树、数字框设，缩窄影响面）。
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// uxtheme.dll 的 SetWindowTheme（**EntryPoint 必须显式写**：混淆会改方法名，
        /// 默认按方法名找导出函数会 DllNotFound，见 AGENTS.md 混淆红线）。
        /// </summary>
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowTheme")]
        private static extern int SetWindowThemeNative(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        /// <summary>已挂过"句柄创建后补设原生主题"回调的控件（弱引用表，不阻止回收、不覆盖 Tag）。</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> NativeThemePending
            = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        /// <summary>
        /// 把某个系统壳控件切成当前主题的原生外观（V3.0.6）。
        /// <para>只处理"颜色由系统视觉样式决定、宿主 BackColor 管不到"的那几类；
        /// 其余控件直接忽略，不会误伤自绘控件。</para>
        /// </summary>
        /// <param name="c">待处理控件（ApplyTo 递归到它时调用）。</param>
        public static void ApplyNativeTheme(Control c)
        {
            if (c == null || c.IsDisposed) return;

            // 只认这几类系统壳：滚动条、表格（含其内部滚动条）、两种列表、树、富文本。
            //
            // 【V3.0.6 实测：NumericUpDown 必须排除在外（勿加回来）】
            // 数字框的上下箭头是窗口类 msctls_updown32 的子窗口，看上去"该用同一招"，
            // 但三条路全部走不通，其中一条还会**直接崩掉整个窗体**：
            //  ① 设 UpDownButtons.BackColor —— 完全无效（系统视觉样式重画）；
            //  ② SetWindowTheme(hwnd, "DarkMode_Explorer"/"DarkMode_CFD"/"DarkMode_ItemsView")
            //     —— 三种主题名实测截图 MD5 完全一致，箭头区恒定 240,240,240；
            //  ③ SetWindowTheme(hwnd, "", "")（禁用视觉样式）—— **抛
            //     InvalidOperationException「视觉样式句柄创建操作失败」**，栈顶在
            //     UpDownBase.OnPaint → VisualStyleRenderer.DrawBackground，窗体直接崩。
            // 既然后两条里有一条会炸窗，本方法把数字框整体排除：宁可深色下箭头区是个
            // 白块（纯观感问题），也绝不让设置页/开发者模式点开就崩。
            // 真要处理只能自绘覆盖层（另建控件盖在箭头区上），收益不抵风险，故不做。
            bool needed = c is ScrollBar || c is DataGridView || c is ListBox
                || c is CheckedListBox || c is TreeView || c is RichTextBox;
            if (!needed) return;

            if (c.IsHandleCreated)
            {
                ApplyNativeThemeToHandle(c.Handle);
                // 表格/数字框的滚动条与箭头是**子窗口**，自身句柄设了还要把子句柄一起设，
                // 否则只剩外框变深、滚动条依旧惨白（实验坐实：要遍历 grid.Controls）。
                ApplyNativeThemeToChildren(c);
                return;
            }

            // 句柄还没建：挂一次性回调，等句柄出现的那一刻补设（同一控件只挂一次）。
            object registered;
            if (NativeThemePending.TryGetValue(c, out registered)) return;
            NativeThemePending.Add(c, null);
            EventHandler onCreated = null;
            onCreated = (s, e) =>
            {
                c.HandleCreated -= onCreated;
                if (c.IsDisposed) return;
                try
                {
                    ApplyNativeThemeToHandle(c.Handle);
                    ApplyNativeThemeToChildren(c);
                }
                catch { /* 原生主题失败不影响业务（最差就是保持系统外观） */ }
            };
            c.HandleCreated += onCreated;
        }

        /// <summary>递归把原生主题下发给子窗口（表格滚动条、数字框箭头等）。</summary>
        private static void ApplyNativeThemeToChildren(Control parent)
        {
            Control[] kids;
            try { kids = new Control[parent.Controls.Count]; parent.Controls.CopyTo(kids, 0); }
            catch { return; }
            foreach (Control kid in kids)
            {
                if (kid == null || kid.IsDisposed) continue;
                try
                {
                    if (kid.IsHandleCreated) ApplyNativeThemeToHandle(kid.Handle);
                    ApplyNativeThemeToChildren(kid);
                }
                catch { }
            }
        }

        /// <summary>单句柄下发：深色 = DarkMode_Explorer，浅色 = null（恢复系统默认）。</summary>
        private static void ApplyNativeThemeToHandle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { SetWindowThemeNative(hwnd, IsDark ? "DarkMode_Explorer" : null, null); }
            catch { /* uxtheme 不可用的老系统：静默保持系统外观 */ }
        }

        /// <summary>
        /// 单个控件上色（ApplyTo 的每节点逻辑，抽出方便单测/复用）。
        /// 原则：只动"底板/普通文字/输入框"，语义色（状态/品牌）一律保留。
        /// </summary>
        public static void ApplyOne(Control c)
        {
            if (c == null || c.IsDisposed) return;

            // 图片区不碰（检测画面本身，主题只换框不换图）。
            if (c is PictureBox) return;
            // OkNgBadge 是自绘语义徽标（在 CameraDisplayControl 内部），全名匹配避免引用 Controls 程序集。
            if (c.GetType().FullName == "IrisVision.Controls.OkNgBadge") return;

            // V3.0.6：系统壳（滚动条 / 数字框箭头 / 表格滚动条）的原生主题在此下发。
            // 必须放在下面所有分支的 return 之前——DataGridView/列表走的是"提前 return"，
            // 放后面会被跳过，深色下滚动条仍是惨白（设置页实拍坐实）。
            ApplyNativeTheme(c);

            // V2.18.13：库内圆角控件族自绘外观（KxPillButton / KxPillPanel / KxPillInput /
            // KxPillDisplay / KxPillComboBox / KxCloseButton）**一律不碰**——
            // 它们自己管底色/描边/字色，被通用规则刷一遍会：
            //   ① 把自绘的圆角底刷成主题色（外观走样）；
            //   ② 把关闭钮刷成白色方块（实拍踩过：右上角一块白底）。
            // 用"命名空间前缀"匹配，避免本工程硬依赖 UI 库的程序集类型。
            string ns = c.GetType().Namespace;
            if (ns != null && ns.StartsWith("Kaleidoscope.UI.WinForms", StringComparison.Ordinal))
                return;

            if (c is Form)
            {
                c.BackColor = Background;
                c.ForeColor = TextPrimary;
                return;
            }

            if (c is DataGridView)
            {
                ApplyGridTheme((DataGridView)c);
                return;
            }

            if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel
                || c is SplitContainer || c is TabControl || c is TabPage || c is GroupBox)
            {
                // 品牌蓝横幅（LoginForm/SerialInputForm/ScannerFailForm/ModelIndexEditForm/
                // ActivationForm/S7RelayConfigForm 的 pnlHeader，蓝底白字）是品牌语义、
                // 两主题共用，绝不能洗成灰。
                //
                // 【V2.18.13 修：不能再靠"当前底色是不是品牌蓝"来判】
                // 原判据 `c.BackColor == PrimaryBlue` 有两个致命问题：
                //   ① 换肤**执行过程中**底色可能已被上一次 ApplyOne 改过 → 判据失效，
                //      横幅被刷成 TitleBar/Surface 色（浅蓝甚至白），品牌蓝丢失
                //      （LoginForm 实拍：横幅变浅、"账号登录"标题失去品牌感）；
                //   ② 深色主题下横幅若已是别的色，同样判不出来。
                // 改为**显式 Tag 标记**（UiRound.HeaderTag，弹窗圆角化时打上）优先，
                // 底色判据仅作老窗体兼容回退。
                bool isBrandHeader = (c.Tag as string)?.Contains("IrisDialogHeader") == true;
                if (isBrandHeader || c.BackColor.ToArgb() == PrimaryBlue.ToArgb())
                {
                    c.BackColor = PrimaryBlue;   // 品牌蓝横幅：两主题同值，恒定保留
                    c.ForeColor = Color.White;
                    return;
                }
                // 标题栏/状态栏（Dock=Top/Bottom 且直接挂在 Form 下）用 TitleBar 色，
                // 其余内容面板用 Surface 色——MainForm 标题栏/状态栏自动区分，无需按名字特判。
                bool isBar = (c.Dock == DockStyle.Top || c.Dock == DockStyle.Bottom)
                    && c.Parent is Form;
                c.BackColor = isBar ? TitleBar : Surface;
                c.ForeColor = TextPrimary;
                return;
            }

            if (c is Button)
            {
                var btn = (Button)c;
                // 主按钮（蓝底）两主题共用品牌蓝，只保证白字；次按钮才跟随主题换底/字。
                if (btn.BackColor.ToArgb() == PrimaryBlue.ToArgb())
                {
                    btn.ForeColor = Color.White;
                }
                else
                {
                    btn.BackColor = SecondaryButtonBackground;
                    // V3.0.6：语义色不再原样保留，交给 ResolveForeColor 按主题换算
                    // （深色下灰/纯红等低亮度字会抬亮，浅色原样）。
                    btn.ForeColor = ResolveForeColor(btn.ForeColor);
                }
                return;
            }

            if (c is TextBox || c is MaskedTextBox || c is RichTextBox
                || c is ComboBox || c is NumericUpDown || c is ListBox || c is CheckedListBox
                || c is TreeView)
            {
                c.BackColor = InputBackground;
                c.ForeColor = InputText;
                return;
            }

            if (c is CheckBox || c is RadioButton)
            {
                // 勾选框/单选背景透明跟随父容器，只换文字色（语义色按主题换算，见 ResolveForeColor）。
                c.ForeColor = ResolveForeColor(c.ForeColor);
                return;
            }

            if (c is Label)
            {
                var lbl = (Label)c;
                // 带边框的 Label 是当输入框用的（MainForm lblSerial 只读框）：按输入框配色。
                if (lbl.BorderStyle != BorderStyle.None)
                {
                    lbl.BackColor = InputBackground;
                    lbl.ForeColor = InputText;
                    return;
                }
                // 实心语义色块（标题栏 OK/NG 计数徽标：绿/红底+白字）整体保留。
                if (IsSemanticColor(lbl.BackColor) && lbl.BackColor.ToArgb() != Color.Transparent.ToArgb())
                    return;
                // 普通标签只换文字色，背景保持透明跟随父容器。
                // V3.0.6：语义色走 ResolveForeColor（深色下灰/纯红抬亮，浅色原样）。
                lbl.ForeColor = ResolveForeColor(lbl.ForeColor);
                return;
            }

            // 未知/自定义控件保守处理：只换前景色，背景不动（防误伤自绘控件）。
            try
            {
                c.ForeColor = ResolveForeColor(c.ForeColor);
            }
            catch { }
        }

        /// <summary>
        /// DataGridView 全套深色适配（设置页/点位窗/账号表格共用）。
        /// 选中行保持系统高亮蓝（V2.15.22 CellPainting 强制蓝与它一致，深色下仍可读，故不改选中色）。
        /// </summary>
        public static void ApplyGridTheme(DataGridView grid)
        {
            if (grid == null || grid.IsDisposed) return;
            grid.BackgroundColor = Surface;
            grid.GridColor = Border;
            grid.BorderStyle = BorderStyle.FixedSingle;
            try { grid.EnableHeadersVisualStyles = false; }
            catch { }
            try
            {
                var header = grid.ColumnHeadersDefaultCellStyle;
                header.BackColor = TitleBar;
                header.ForeColor = TextPrimary;
                header.SelectionBackColor = TitleBar;
                header.SelectionForeColor = TextPrimary;
                var rowHeader = grid.RowHeadersDefaultCellStyle;
                rowHeader.BackColor = TitleBar;
                rowHeader.ForeColor = TextPrimary;
                var cell = grid.DefaultCellStyle;
                cell.BackColor = InputBackground;
                cell.ForeColor = InputText;
            }
            catch { /* 样式句柄极端情况容错，不阻断 */ }
        }
    }
}
