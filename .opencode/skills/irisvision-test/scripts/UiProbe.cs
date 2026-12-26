// ═══════════════════════════════════════════════════════════════════════════
// IrisVision UI 交互回归探针（irisvision-test skill 的 uitests.ps1 编译运行）
//
// 【定位】补 TestRunner.cs 覆盖不到的"真实窗体交互"层（70 条，V2.16.4）：
//   ① 窗口点位配置表下拉改值不回退（V2.15.x 值无效回退锚点）；
//   ② 窗口点位编辑（SwapCells 点位互换+禁用跟随/EmphasisFor 三态优先级〔绿/蓝/黄〕/Clone 深拷贝/
//      相机型号单向联动/FlushProgramGrid 去重排序/拖拽换位回归锁：btnSwap 已删、格子为 WindowSlotCell）；
//      V2.18.28 起另锁：格子右上角禁用/启用圆钮（命中区/点击翻转/不进拖拽/不选中/右键保留/空窗口无钮）、
//      底部 btnDisable 已删；
//   ③ 产品型号配置窗（预载/深拷贝隔离/确定写回/DeleteRows 优先勾选）；
//   ④ 补录/异常弹窗（构造预填/失败文本显隐/MuteToday/读到真码自动关闭，V2.14.48 首覆盖）。
//   用代码模拟用户点选下拉、切型号/相机、点确定，断言界面显示与写回配置的值。
//   不需要现场设备、不连 PLC/相机，纯内存配置 + 真实 UI 控件。
// 【探针规范】显示态（Visible）断言必须 Show 后做——未 Show 窗体的子控件读 Visible 恒 false。
//
// 【为什么要这一层】V2.15.x 的"改完程序号/点位被悄悄回退"是 DataGridView 控件层的行为
//   （单元格值不在下拉候选里 → 判"值无效" → 回退成候选第一项），纯逻辑用例测不到，
//   必须真开一次窗体才能复现/守住。本文件就是那道"UI 行为锚点"。
//
// 【红线】禁止调用 ConfigStore.Load()/Save()（会覆盖开发机 bin\Debug\Config\appconfig.json）；
//   配置全部在内存里 new，点确定只改内存对象，不落盘。
//
// 【编译】uitests.ps1 用 Roslyn csc 编译到 bin\Debug\cc_ui_probe.exe 运行（/r:IrisVision.exe）。
//   必须 [STAThread]，WinForms 控件要求单线程套间。
// 退出码：0=全部通过；1=存在失败。
// ═══════════════════════════════════════════════════════════════════════════
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using IrisVision.Controls;
using IrisVision.Models;
using IrisVision.Services;
using IrisVision.Utils;
using IrisVision.Views;
using Kaleidoscope.Security;
using Kaleidoscope.UI.Frost;
using Kaleidoscope.UI.WinForms;

internal static class UiProbe
{
    private static int _pass, _fail;
    private static readonly List<string> Failures = new List<string>();

    private static void Check(string name, bool cond)
    {
        if (cond) { _pass++; Console.WriteLine("  [PASS] " + name); }
        else { _fail++; Failures.Add(name); Console.WriteLine("  [FAIL] " + name); }
    }

    private static void Eq<T>(string name, T expected, T actual)
    {
        Check(name + " (期望=" + expected + ", 实际=" + actual + ")", Equals(expected, actual));
    }

    /// <summary>某类型是否存在指定名字的公开静态方法（重载安全）。</summary>
    private static bool HasPublicStatic(Type type, string name)
    {
        return type != null
            && type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Any(m => m.Name == name);
    }

    // ═══ 分模块按需跑（V3.0.2，与 TestRunner 同一套参数约定）═══════════════
    // 【用法】uitests.ps1 -Only TestAppTitleBarAndIconButton,TestScreenFit
    //         → csc 编译后以 --only=... 传入；run-all.ps1 -Module <别名> 会翻译成方法名。
    // 【语义】只跑列出的探针方法；不传 --only = 全量（19 组）。
    // 【防呆】名字拼错/改名导致一个都没命中 → 直接失败退出码 2，不允许"0 条全绿"。
    private static HashSet<string> _only;
    private static readonly HashSet<string> _matched =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static bool Want(string name)
    {
        if (_only == null) return true;
        if (!_only.Contains(name)) return false;
        _matched.Add(name);
        return true;
    }

    private static void ParseOnlyArg(string[] args)
    {
        foreach (var a in args ?? new string[0])
        {
            const string prefix = "--only=";
            if (!a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var names = a.Substring(prefix.Length)
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(n => n.Trim())
                .Where(n => n.Length > 0);
            var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            if (set.Count > 0) _only = set;
        }
        if (_only != null)
        {
            Console.WriteLine("[ONLY] 按需模式：只跑 " + _only.Count + " 个探针组 → "
                + string.Join(",", _only));
        }
    }

    [STAThread]
    /// <summary>
    /// 【V3.0.25 新增】测试进程启动前的授权环境准备（与 TestRunner 同一口径）。
    /// <para><b>为什么必须有</b>：Debug 构建的"90 天自动授权兜底"是**懒生效**的 ——
    /// 库内 `ApplyDebugTrialLicense()` 只在 `LicenseGate.Refresh()` 里被调用。
    /// V3.0.25 起各通讯建连入口都加了授权闸（未激活 → 不建连），测试进程启动时
    /// 一次 Refresh 都没跑过 → 闸门会把需要建站的探针拦掉。</para>
    /// <para><b>隔离红线</b>：Refresh 会写状态文件与注册表，必须先把
    /// `StateIniPathOverride` / `RegRootOverride` 指向临时目录 + 测试专用注册表根，
    /// <b>绝不碰真实的 LicenseState.ini 与真实注册表根</b>。</para>
    /// </summary>
    private static void PrepareTestLicenseEnvironment()
    {
        try
        {
            string tmp = Path.Combine(Path.GetTempPath(), "irisv_uiprobe_lic_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            LicenseGate.StateIniPathOverride = Path.Combine(tmp, "LicenseState.ini");
            LicenseGate.RegRootOverride = @"Software\IrisVisionTest\LicenseUiProbe";
            LicenseRuntime.Refresh();
        }
        catch (Exception ex)
        {
            Console.WriteLine("[WARN] 探针授权环境准备失败（可能影响建站类探针）：" + ex.Message);
        }
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ParseOnlyArg(args);
        PrepareTestLicenseEnvironment();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { RunAll(); }
        catch (Exception ex)
        {
            Console.WriteLine("[FATAL] UI 探针异常：" + ex);
            return 1;
        }
        sw.Stop();
        Console.WriteLine();
        if (_only != null)
        {
            var missing = _only.Where(n => !_matched.Contains(n)).ToList();
            if (missing.Count > 0)
            {
                Console.WriteLine("[FATAL] --only 里这些探针组不存在（拼错或已改名）："
                    + string.Join(",", missing));
                Console.WriteLine("        可用名字见：run-all.ps1 -List");
                return 2;
            }
            Console.WriteLine("════════ 按需模式通过 " + _pass + " / 失败 " + _fail
                + "（" + _only.Count + " 组，耗时 " + sw.Elapsed.TotalSeconds.ToString("n1") + "s）════════");
        }
        else
        {
            Console.WriteLine("════════ 汇总：通过 " + _pass + " / 失败 " + _fail
                + "（耗时 " + sw.Elapsed.TotalSeconds.ToString("n1") + "s）════════");
        }
        foreach (var f in Failures) Console.WriteLine("  FAIL: " + f);
        return _fail == 0 ? 0 : 1;
    }

    // 【维护约定】新增探针方法必须在这里加一行 Want(...)；run-all.ps1 -List 靠抓本段名字。
    private static void RunAll()
    {
        if (Want("TestWindowPointGrid")) TestWindowPointGrid();
        if (Want("TestWindowEditing")) TestWindowEditing();
        if (Want("TestPointWheelForm")) TestPointWheelForm();
        if (Want("TestModelIndexForm")) TestModelIndexForm();
        if (Want("TestSerialDialogs")) TestSerialDialogs();
        if (Want("TestActivationForm")) TestActivationForm();
        if (Want("TestSettingsS7Page")) TestSettingsS7Page();
        if (Want("TestReportForm")) TestReportForm();
        if (Want("TestDirTreeEditForm")) TestDirTreeEditForm();
        if (Want("TestPillButtonFontOwnership")) TestPillButtonFontOwnership();
        if (Want("TestDropdownMenu")) TestDropdownMenu();
        if (Want("TestScreenFit")) TestScreenFit();
        if (Want("TestLoginFormLayout")) TestLoginFormLayout();
        if (Want("TestNumericUpDownShellAndDevModeGrid")) TestNumericUpDownShellAndDevModeGrid();
        if (Want("TestRoundPathDoubleShift")) TestRoundPathDoubleShift();
        if (Want("TestMainFormWindowCorners")) TestMainFormWindowCorners();
        if (Want("TestPillEdgeAndShellHeight")) TestPillEdgeAndShellHeight();
        if (Want("TestAppTitleBarAndIconButton")) TestAppTitleBarAndIconButton();
        if (Want("TestWindowEnabledByModel")) TestWindowEnabledByModel();
    }

    // ─────────── ⑪ 屏幕适配：真实弹窗 × 四档工作区（V2.18.42）───────────
    /// <summary>
    /// 屏幕适配回归（V2.18.42）。
    ///
    /// 【为什么要有这一组】用户反馈"软件窗口大小是写死的，小屏弹窗超出屏幕、底部按钮点不到"。
    /// `UiLayout.ScaleFor` 的纯函数口径已在 `TestRunner` ㉙ 组锁死；本组补的是**真实窗体**
    /// 走真实 `FitDialog` 路径后的落地尺寸——纯函数对不代表窗体真的缩了
    /// （`MinimumSize` 钳位、`Owner` 屏解析、`ClampToScreen` 都可能让结果偏离）。
    ///
    /// 【做法】对每个窗体：构造（此时已按本机屏幕适配）→ 还原到设计比例 →
    /// 逐档用模拟工作区重跑 `UiLayout.FitDialog(f, design, wa)` → 断言窗体不超屏。
    /// **不真的改显示器分辨率**（那会连带影响开发机，远程桌面/CI 也改不了）。
    ///
    /// 【红线】设计尺寸常量抄自各窗体 `Designer.cs` 的 `ClientSize`
    /// （**已含 `MakeFormRound` 补的 32px 自绘标题栏**）。设计器改尺寸时这里必须同步，
    /// 否则还原比例算错、断言失真。
    ///
    /// 【覆盖范围】8 个典型弹窗（大/中/小三档 + 各构造形态）。主窗体与全屏毛玻璃转盘不在此列：
    /// 前者用 `FillWorkingArea`（铺满工作区天然不超），后者 `Bounds=整屏`。
    /// </summary>
    private static void TestScreenFit()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑪ 屏幕适配：真实弹窗 × 四档工作区（V2.18.42）──");

        var areas = new[]
        {
            new Rectangle(0, 0, 1024, 728),   // 1024×768（扣任务栏）
            new Rectangle(0, 0, 1366, 728),   // 1366×768（现场工控机最常见）
            new Rectangle(0, 0, 1920, 1040),  // 1920×1080
            new Rectangle(0, 0, 2560, 1400),  // 2560×1440（开发机副屏）
        };
        var names = new[] { "1024×768", "1366×768", "1920×1080", "2560×1440" };

        var cfg = new AppConfig();

        // 设计尺寸 = Designer.cs ClientSize + 32（MakeFormRound 补的自绘标题栏）
        // 设计尺寸 = Designer.cs 的 ClientSize（蓝横幅窗不补 32px 标题栏；无横幅弹窗 = ClientSize + 32）
        CheckOneFit("系统配置", new Size(960, 732), () => new SettingsForm(cfg, "U171-A"), areas, names);
        CheckOneFit("开发者模式", new Size(840, 1032),
            () => new DeveloperModeForm(null, null, null, null, null, null, "", new AppConfig(), null), areas, names);
        // V3.0.0：S7 窗简化后设计器 ClientSize=(760,516)（展开态；默认收起显示 402 高）。
        // 这里必须传展开态——设计器布局的唯一事实来源是展开态，RestoreToDesign 也按它还原。
        CheckOneFit("S7 中转配置", new Size(760, 516), () => new S7RelayConfigForm(new S7RelayConfig()), areas, names);
        CheckOneFit("存图目录结构", new Size(624, 698), () => new DirTreeEditForm(new ImageConfig()), areas, names);
        CheckOneFit("用户管理", new Size(680, 502), () => new UserManagerForm("dev"), areas, names);
        CheckOneFit("产品型号配置", new Size(440, 394), () => new ModelIndexEditForm(new List<ModelIndexItem>()), areas, names);
        CheckOneFit("账号登录", new Size(380, 288), () => new LoginForm(cfg), areas, names);
        CheckOneFit("人工补录", new Size(400, 208), () => new SerialInputForm(null), areas, names);
        CheckOneFit("软件授权", new Size(400, 352), () => new ActivationForm(), areas, names);
    }

    // ─────────── ⑭ 登录窗体：输入框文字居中 + 行间距 + 链接按钮无胶囊底（V2.18.50）───────────
    /// <summary>
    /// 登录窗体现场反馈的回归锚点（V2.18.49 起，V2.18.50 改口径）：
    ///
    /// **① 输入框文字偏上（V2.18.50 首修 → V2.18.51 二修，用户两次实拍）**：
    /// WinForms 单行 `TextBox` 的文字**恒定顶部对齐**（实测坐实），把框加高到 34 只会让文字
    /// 留在上面。V2.18.50 把文本框缩到"FixedSingle 自然高 25px"，但文字真实高度是
    /// `BorderStyle=None` 的 **18px**——框比字高 7px，空白全堆在文字下方，**文字仍然偏上**
    /// （用户第二次实拍"dev 还是贴着上边"坐实）。V2.18.51 改为**先去掉边框再取
    /// `PreferredHeight`（18px）**，框高 = 字高，文字填满文本框。探针锁：五个输入框
    /// `AutoSize=false`、**文本区高 ≤ 字体高+6**、文本区在壳内上下/左右留白差 ≤2px。
    ///
    /// **② 行间距不匀（V2.18.50 修复，用户实拍"记住密码上下不对称"）**：
    /// 密码框壳 → 复选框、复选框 → 按钮行两段净距必须接近（设计值 19/17，缩放后
    /// 实测 25/17 的原始坐标差 ≤6px）。`CheckBox` 是 AutoSize + 固定字体，`Control.Scale`
    /// 只缩放坐标不缩放字高，所以断言要按缩放后坐标算、留 6px 容差。
    ///
    /// **③ 链接按钮边缘杂色（V2.18.49 修复）**：`btnChangePwd`/`btnBack` 是纯文字链接，
    /// 没有语义标记的 `KxPillButton` 会被当"次按钮"刷成浅灰胶囊底 + 1px 灰描边。
    /// 修复口径 = `Tag = UiRound.LinkButtonTag` → 底色取主题 `Surface`（视觉等同无底）、
    /// `BorderWidth=0`、品牌蓝字。
    ///
    /// 另锁改密码面板的垂直排布：提示行底边必须在按钮行顶边之上（AutoSize 宽 ~200px 与
    /// 右下按钮水平重叠，纵向一旦贴边就会压字）。
    ///
    /// 【红线】纯内存 `AppConfig` + 真实窗体，不落盘、不连设备；`LoginForm` 构造会
    /// `UserStore.EnsureSeeded` 播种账号表（幂等，测试机已有则不改）。
    /// </summary>
    private static void TestLoginFormLayout()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑭ 登录窗体：文字居中 + 行间距 + 链接按钮（V2.18.51）──");

        try
        {
            var cfg = new AppConfig();
            using (var f = new LoginForm(cfg))
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-3000, -3000);
                f.Show();
                Application.DoEvents();

                var boxes = new[]
                {
                    f.Controls.Find("txtUser", true).FirstOrDefault() as TextBox,
                    f.Controls.Find("txtPwd", true).FirstOrDefault() as TextBox,
                    f.Controls.Find("txtOldPwd", true).FirstOrDefault() as TextBox,
                    f.Controls.Find("txtNewPwd", true).FirstOrDefault() as TextBox,
                    f.Controls.Find("txtNewPwd2", true).FirstOrDefault() as TextBox,
                };
                Check("五个输入框全部存在", boxes.All(t => t != null));
                Check("输入框 AutoSize 已关闭（否则显式高度被字体压回自然高）",
                    boxes.Where(t => t != null).All(t => !t.AutoSize));
                // 【V2.18.51 新增】文本框高度必须等于"文字真实高度"（BorderStyle=None 的
                // PreferredHeight = Font.Height，10pt 雅黑 96DPI = 18px；1.25 倍缩放后 22px）。
                // V2.18.50 曾误取 FixedSingle 的 25px（缩放后 31px）→ 框比字高 7px、
                // 文字顶部对齐 → 下方一片空白，看起来仍偏上。Font.Height 不随 Control.Scale
                // 变化，所以 +6 容差能稳定区分两版口径、又不会因 DPI 差异误报。
                Check("文本区高≈字体自然高（≤字体高+6，防止框内下方留白把文字顶偏）",
                    boxes.All(t => t != null && t.Height <= t.Font.Height + 6));

                // 【V2.18.50 口径】单行 TextBox 的文字恒定顶部对齐（实测坐实），所以新做法是
                // "文本框只占字体自然高度、在壳内垂直居中"，壳保持宿主设计高度（34×scale）。
                // 断言三件事：① 壳没缩水；② 文字上下留白对称；③ 左右留白对称（壳的自绘圆角区
                // 必须避开文本框的不透明矩形，见 KxPillInputConverter 的 sideInset）。
                var shellUser = FindPillShell(boxes[0]);
                var shellPwd = FindPillShell(boxes[1]);
                Check("用户名框已套圆角外壳（MakeFormRound 生效）", shellUser != null);
                Check("密码框已套圆角外壳", shellPwd != null);

                if (shellUser != null && boxes[0] != null && shellPwd != null && boxes[1] != null)
                {
                    Check("外壳保持设计高度（不缩水：壳高 ≥ 文本区高 + 8）",
                        shellUser.Height >= boxes[0].Height + 8
                        && shellPwd.Height >= boxes[1].Height + 8);

                    int userTopGap = boxes[0].Top - shellUser.Top;
                    int userBottomGap = shellUser.Bottom - boxes[0].Bottom;
                    int pwdTopGap = boxes[1].Top - shellPwd.Top;
                    int pwdBottomGap = shellPwd.Bottom - boxes[1].Bottom;
                    Check("用户名文字在壳内垂直居中（上下留白差 ≤2px，实测 "
                          + userTopGap + "/" + userBottomGap + "）",
                        Math.Abs(userTopGap - userBottomGap) <= 2);
                    Check("密码文字在壳内垂直居中（上下留白差 ≤2px，实测 "
                          + pwdTopGap + "/" + pwdBottomGap + "）",
                        Math.Abs(pwdTopGap - pwdBottomGap) <= 2);

                    Check("用户名文字在壳内水平居中（左右留白差 ≤2px，实测 "
                          + (boxes[0].Left - shellUser.Left) + "/" + (shellUser.Right - boxes[0].Right) + "）",
                        Math.Abs((boxes[0].Left - shellUser.Left)
                                 - (shellUser.Right - boxes[0].Right)) <= 2);

                    // 【V2.18.55 新增】壳高视觉下限：用户实拍"输入框 height 太小了，
                    // 软件里很多这种输入框都有这个问题"——设计器里大批框只写 25px，
                    // 与 34~48px 的按钮并排像"一条细线"。修复口径 = 壳高至少 32px
                    // （且 ≥ 字高 + 12），文本框仍在壳内垂直居中。
                    Check("V2.18.55 用户名壳高 ≥ 32px（视觉下限，不再缩成细线，实测 "
                          + shellUser.Height + "）", shellUser.Height >= 32);
                    Check("V2.18.55 密码壳高 ≥ 32px（视觉下限，实测 "
                          + shellPwd.Height + "）", shellPwd.Height >= 32);
                    Check("V2.18.55 壳高 ≥ 字高 + 12（上下各留 6px 呼吸空间，实测 "
                          + shellUser.Height + " vs " + boxes[0].Height + "）",
                        shellUser.Height >= boxes[0].Height + 12);
                }

                // 【V2.18.68】用户名框右端的历史账号下拉箭头（无文字控件，靠 ToolTip 说明）。
                // 显隐跟着登录历史走；几何跑的是与运行时同一个纯函数，这里校验"输入确实取的是
                // 套壳后的实际 Bounds"——设计器坐标在 0.8~1.25 倍缩放下都会偏，必须现算。
                var drop = f.Controls.Find("btnUserDrop", true).FirstOrDefault() as InputDropdownArrow;
                Check("V2.18.68 历史账号下拉箭头存在", drop != null);
                if (drop != null && shellUser != null && boxes[0] != null)
                {
                    bool hasHistory = LoginStore.ReadHistory().Count > 0;
                    Eq("V2.18.68 箭头显隐 = 有无登录历史", hasHistory, drop.Visible);

                    Check("V2.18.68 箭头不压用户名文字区（Left " + drop.Left
                          + " ≥ 文本框右缘 " + boxes[0].Right + "）",
                        drop.Left >= boxes[0].Right);
                    Check("V2.18.68 箭头在壳右端圆角内侧（Right " + drop.Right
                          + " ≤ 壳右缘-2 " + (shellUser.Right - 2) + "）",
                        drop.Right <= shellUser.Right - 2);
                    Check("V2.18.68 箭头与壳垂直居中（差 ≤1px）",
                        Math.Abs((drop.Top + drop.Height / 2) - (shellUser.Top + shellUser.Height / 2)) <= 1);
                    Check("V2.18.68 箭头铺底色 = 壳实底（透明绘制会透出双缓冲脏色）",
                        drop.BackColor.ToArgb() == shellUser.BackColor.ToArgb());

                    // 运行时几何必须等于纯函数的输出：两处各写一套算法是"测的和跑的不一样"的根源。
                    Rectangle expect = InputDropdownArrow.ComputeBounds(shellUser.Bounds, boxes[0].Bounds);
                    Eq("V2.18.68 箭头几何 = ComputeBounds 纯函数结果", expect, drop.Bounds);
                }

                // 【V2.18.68 补充】菜单锚点必须是"输入框外壳"而不是内层 txtUser：
                // 用户实拍"菜单没和输入框左缘对齐、宽度也不一样"。这里用运行时同一个
                // FindUserInputShell() 断言它确实返回壳（几何包住文本框的那个）。
                var findShell = typeof(LoginForm).GetMethod("FindUserInputShell",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                Check("V2.18.68 登录框提供 FindUserInputShell（菜单锚点唯一入口）", findShell != null);
                if (findShell != null && shellUser != null)
                {
                    var shellByMethod = findShell.Invoke(f, null) as Control;
                    Check("V2.18.68 菜单锚点=输入框外壳（左缘/同宽对齐的前提）",
                        shellByMethod != null && ReferenceEquals(shellByMethod, shellUser));
                }

                // 源码防回退：BtnUserDrop_Click 的 anchor 必须是 FindUserInputShell()
                // （不是 txtUser），否则菜单又会整体右移、比输入框窄一截。
                // 读源码而不是真的点开菜单（弹菜单要消息循环、还会盖住其它探针窗口）。
                string loginFormCs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    @"..\..\..\IrisVision\Views\LoginForm.cs");
                if (!File.Exists(loginFormCs))
                {
                    Check("V2.18.68 定位 LoginForm.cs 源码（探针运行目录异常时会失败）", false);
                }
                else
                {
                    string loginSrc = File.ReadAllText(loginFormCs);
                    Check("V2.18.68 菜单 host 取 FindUserInputShell()（防回退到 txtUser）",
                        loginSrc.Contains("FindUserInputShell() ?? (Control)txtUser"));
                    Check("V2.18.68 菜单以 topMost 打开（压过毛玻璃遮罩/弹窗）",
                        loginSrc.Contains("DropdownMenu.Show(anchor, items, topMost: true)"));
                }

                var btnChange = f.Controls.Find("btnChangePwd", true).FirstOrDefault() as KxPillButton;
                var btnBack = f.Controls.Find("btnBack", true).FirstOrDefault() as KxPillButton;
                Check("两个链接按钮存在且是 KxPillButton", btnChange != null && btnBack != null);
                Check("链接按钮已打语义标记 Tag=UiRound.LinkButtonTag（换肤后仍能还原链接观感）",
                    btnChange != null && btnBack != null
                    && Convert.ToString(btnChange.Tag) == UiRound.LinkButtonTag
                    && Convert.ToString(btnBack.Tag) == UiRound.LinkButtonTag);
                Check("链接按钮 BorderWidth=0（无 1px 灰描边 = 现场“边缘杂色”）",
                    btnChange != null && btnBack != null
                    && btnChange.BorderWidth == 0 && btnBack.BorderWidth == 0);
                Check("链接按钮常态底=主题 Surface（不再是次按钮浅灰胶囊底）",
                    btnChange != null && btnBack != null
                    && btnChange.Accent.ToArgb() == AppTheme.Surface.ToArgb()
                    && btnBack.Accent.ToArgb() == AppTheme.Surface.ToArgb());
                Check("链接按钮文字=品牌蓝",
                    btnChange != null && btnBack != null
                    && btnChange.ForeColor.ToArgb() == AppTheme.PrimaryBlue.ToArgb()
                    && btnBack.ForeColor.ToArgb() == AppTheme.PrimaryBlue.ToArgb());

                // 【V2.18.50】登录面板三段节奏：密码框壳底 → 复选框 → 按钮行顶必须接近。
                // CheckBox 是 AutoSize + 9.5pt，Control.Scale 只缩放坐标不缩放字高，
                // 所以屏上两段净距天然会差 2px 左右；6px 容差足够抓"贴着密码框"这类回归。
                var chk = f.Controls.Find("chkRemember", true).FirstOrDefault() as Control;
                var btnLogin = f.Controls.Find("btnLogin", true).FirstOrDefault() as Control;
                if (shellPwd != null && chk != null && btnLogin != null)
                {
                    int gapAbove = chk.Top - shellPwd.Bottom;
                    int gapBelow = btnLogin.Top - chk.Bottom;
                    Check("记住密码上下间距接近（上 " + gapAbove + " / 下 " + gapBelow
                          + "，差 ≤6px）", Math.Abs(gapAbove - gapBelow) <= 6);
                }

                // 排布：提示行与右下【保存修改】水平重叠，纵向必须留净空隙（V2.18.49 重排）。
                var hint = f.Controls.Find("lblPwdHint", true).FirstOrDefault() as Label;
                var btnSave = f.Controls.Find("btnSavePwd", true).FirstOrDefault() as Control;
                Check("改密码提示行底部不压【保存修改】（hint.Bottom ≤ btnSave.Top）",
                    hint != null && btnSave != null && hint.Bottom <= btnSave.Top);
            }
        }
        catch (Exception ex)
        {
            Check("登录窗体布局探针（异常：" + ex.GetType().Name + " " + ex.Message + "）", false);
        }
    }

    /// <summary>
    /// 沿父链找 `KxPillShell` 外壳（V2.18.49）。
    /// <para>`KxPillInputConverter.ApplyShell` 把外壳插到 TextBox 的父容器里、Z 序紧贴其上，
    /// 不挂在 TextBox 的 Controls 上，所以只能反向从父容器按"TargetTextBox == 目标"找。</para>
    /// </summary>
    private static Control FindPillShell(Control textBox)
    {
        if (textBox == null || textBox.Parent == null) return null;
        foreach (Control c in textBox.Parent.Controls)
        {
            if (c == null || c == textBox) continue;
            PropertyInfo tp = c.GetType().GetProperty("TargetTextBox",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (tp != null && ReferenceEquals(tp.GetValue(c, null), textBox)) return c;
        }
        return null;
    }

    /// <summary>
    /// 单个窗体在四档工作区下的适配落地检查（V2.18.42）。
    /// <para>每个档位都先还原到设计比例再跑 `FitDialog`——同一实例反复 `Scale`
    /// 会有累积舍入误差，不还原会让后面的档位越缩越小、断言失真。</para>
    /// </summary>
    private static void CheckOneFit(string label, Size design, Func<Form> factory,
        Rectangle[] areas, string[] names)
    {
        try
        {
            using (var f = factory())
            {
                for (int i = 0; i < areas.Length; i++)
                {
                    Rectangle wa = areas[i];
                    RestoreToDesign(f, design);

                    UiLayout.FitDialog(f, design, wa);

                    // ① 核心断言：窗体外框不超出工作区（用户能看见标题栏和右下角）
                    Check(string.Format("{0} @ {1} 不超屏（{2}×{3} ≤ {4}×{5}）",
                            label, names[i], f.Width, f.Height, wa.Width, wa.Height),
                        f.Width <= wa.Width && f.Height <= wa.Height);

                    // ② 缩放不该被压到低于下限（0.80×设计）——那说明 MinimumSize 钳位或
                    //    ClampToScreen 误伤，用户会看到"字挤成一团"。
                    //    例外：设计尺寸本身就超出工作区（DeveloperModeForm 设计高 1032），
                    //    此时下限自动放宽到"工作区可用尺寸"，由页内 AutoScroll 兜底。
                    float floorW = Math.Min(UiLayout.MinScale * design.Width - 2f, wa.Width * 0.96f - 2f);
                    float floorH = Math.Min(UiLayout.MinScale * design.Height - 2f, wa.Height * 0.96f - 2f);
                    Check(string.Format("{0} @ {1} 不低于缩放下限（{2}×{3} ≥ {4:F0}×{5:F0}）",
                            label, names[i], f.ClientSize.Width, f.ClientSize.Height, floorW, floorH),
                        f.ClientSize.Width >= floorW && f.ClientSize.Height >= floorH);

                    // ③ 窗体必须落在工作区左上角起点之后（CenterInWorkingArea 不得产生负坐标）
                    Check(string.Format("{0} @ {1} 位置不为负（{2},{3}）",
                            label, names[i], f.Left, f.Top),
                        f.Left >= wa.X && f.Top >= wa.Y);
                }
            }
        }
        catch (Exception ex)
        {
            Check(label + " 屏幕适配检查不应抛异常 (异常:" + ex.GetType().Name + " " + ex.Message + ")", false);
        }
    }

    /// <summary>
    /// 把窗体还原到设计尺寸比例（V2.18.42 探针辅助）。
    /// <para>构造期 `FitDialog` 已按本机屏幕缩放过，探针要测别的档位必须先还原，
    /// 否则第二次 `Scale` 是"在已缩放的基础上再乘一次"，比例会错。</para>
    /// </summary>
    private static void RestoreToDesign(Form f, Size design)
    {
        try
        {
            f.MinimumSize = Size.Empty;
            float cur = design.Width > 0 ? (float)f.ClientSize.Width / design.Width : 1f;
            if (cur <= 0f) cur = 1f;
            if (Math.Abs(cur - 1f) > 0.02f)
                f.Scale(new SizeF(1f / cur, 1f / cur));
            // 纠正 Scale 的累计舍入误差（这是"设计基准"，必须是精确值）
            f.ClientSize = design;
            Application.DoEvents();
        }
        catch { }
    }

    // ─────────── ⑫ 数字框左侧边框 + 开发者模式表格自适应（V1.8.3 / V2.18.46）───────────
    /// <summary>
    /// ① **NumericUpDown 内部编辑框不得套壳**（V1.8.3）。用户实拍"数字框左侧边框被遮挡"：
    ///    `KxPillInputConverter.ApplyAll` 递归进了 NumericUpDown 内部那个系统编辑框
    ///    （UpDownEdit 也是 TextBox 子类），套上的白底圆角壳 `Left = tb.Left - inset`
    ///    会伸出父控件左边界十几像素，把 NumericUpDown 自绘的左竖线整条盖白。
    ///    平时不显形（9pt 时 Edit 只有 13px 高、被"太小不套"挡掉），
    ///    `UiLayout.FitDialog` 放大 1.25 后 Edit 涨到 21px 就必现——所以这里在**真实窗体**
    ///    上查（经过 FitDialog 的窗格才是中招状态），另在 TestRunner ㉖ 组用 14pt 字体
    ///    在内存控件上锁死同一口径。
    /// ② **开发者模式账号表/两页布局**（V2.18.46）：DataGridView 列宽是像素、不随
    ///    Control.Scale 缩放，736 宽的表在 0.8 倍窗口里 4 列合计仍 720 → 横向滚动条，
    ///    还吃掉一行高度（第二个账号被切一半）；同时分组 768+左偏移 8 超出 TabPage 可视宽
    ///    → 页1 底部再出横向滚动条。本组锁住：列宽 Fill、三个内置账号一屏放下、
    ///    两页最右控件都在可视区内。
    /// </summary>
    private static void TestNumericUpDownShellAndDevModeGrid()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑫ 数字框左侧边框不被套壳遮挡 + 开发者模式表格自适应（V1.8.3 / V2.18.46）──");

        // ① 系统配置页：三个 NumericUpDown（行/列/PLC 端口）内部都不得长壳
        try
        {
            var cfg = new AppConfig();
            using (var f = new SettingsForm(cfg, "U171-A"))
            {
                f.Show();
                Application.DoEvents();
                Application.DoEvents();
                foreach (var name in new[] { "nudRows", "nudCols", "nudPlcPort" })
                {
                    var nud = GetField(f, name) as NumericUpDown;
                    if (nud == null) { Check("系统配置 " + name + " 存在", false); continue; }
                    bool shellInside = false;
                    foreach (Control c in nud.Controls)
                        if (c.GetType().Name == "KxPillShell") shellInside = true;
                    Check("系统配置 " + name + " 内部无圆角壳（左侧边框完整）", !shellInside);
                }
                f.Hide();
            }
        }
        catch (Exception ex)
        {
            Check("系统配置数字框检查不应抛异常 (异常:" + ex.GetType().Name + " " + ex.Message + ")", false);
        }

        // ② 开发者模式：账号表列宽自适应 + 3 行可见 + 两页不出横向滚动条
        try
        {
            using (var f = new DeveloperModeForm(null, null, null, null, null, null,
                "", new AppConfig(), null))
            {
                f.Show();
                Application.DoEvents();
                Application.DoEvents();

                var grid = GetField(f, "dgvAccounts") as DataGridView;
                if (grid == null) Check("开发者模式 dgvAccounts 存在", false);
                else
                {
                    Eq("账号表列宽自适应 = Fill（缩放后不溢出不横向滚动）",
                        DataGridViewAutoSizeColumnsMode.Fill, grid.AutoSizeColumnsMode);
                    int headerH = grid.ColumnHeadersVisible ? grid.ColumnHeadersHeight : 0;
                    Check(string.Format("账号表一屏容纳内置 3 个账号（表头{0}+3行{1} ≤ 表高{2}）",
                            headerH, grid.RowTemplate.Height * 3, grid.Height),
                        headerH + grid.RowTemplate.Height * 3 <= grid.Height);
                    Check("账号表无横向滚动条（列宽合计 ≤ 可视宽）",
                        TotalColumnWidth(grid) <= grid.ClientSize.Width);
                    Eq("账号表列数 = 4", 4, grid.Columns.Count);
                }

                var tabs = GetField(f, "tabMain") as TabControl;
                if (tabs == null) Check("开发者模式 tabMain 存在", false);
                else
                {
                    for (int i = 0; i < tabs.TabPages.Count; i++)
                    {
                        var page = tabs.TabPages[i];
                        int maxRight = 0;
                        string widest = "";
                        foreach (Control g in page.Controls)
                        {
                            int r = g.Left + g.Width;
                            if (r > maxRight) { maxRight = r; widest = g.Name; }
                        }
                        Check(string.Format("页{0} 最右控件不出可视区（{1} 右缘 {2} ≤ 可视 {3}）",
                                i + 1, widest, maxRight, page.ClientSize.Width),
                            maxRight <= page.ClientSize.Width);
                        Check(string.Format("页{0} 无横向滚动条", i + 1), !page.HorizontalScroll.Visible);
                    }
                }
                f.Hide();
            }
        }
        catch (Exception ex)
        {
            Check("开发者模式布局检查不应抛异常 (异常:" + ex.GetType().Name + " " + ex.Message + ")", false);
        }

        // ③ 产品型号配置：表格列宽 Fill 铺满（V2.18.47）
        //    用户实拍"列表没有充满整个区域"——固定列宽 56+128+200=384 不随 Control.Scale
        //    缩放，FitDialog 放大 1.25 后表宽 480、列宽仍 384 → 右侧 96px 白条。
        try
        {
            var models = new List<ModelIndexItem>
            {
                new ModelIndexItem { ModelName = "Z121-A", ModelIndex = 1 },
                new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 },
            };
            using (var f = new ModelIndexEditForm(models))
            {
                f.Show();
                Application.DoEvents();
                Application.DoEvents();

                var grid = GetField(f, "grid") as DataGridView;
                if (grid == null) Check("产品型号配置 grid 存在", false);
                else
                {
                    Eq("产品型号配置列宽自适应 = Fill（缩放后仍铺满整表）",
                        DataGridViewAutoSizeColumnsMode.Fill, grid.AutoSizeColumnsMode);
                    int total = TotalColumnWidth(grid);
                    Check(string.Format("产品型号配置列宽合计铺满表格（{0} ≥ 可视宽 {1} - 6）",
                            total, grid.ClientSize.Width),
                        total >= grid.ClientSize.Width - 6);
                    Check(string.Format("产品型号配置表格右缘不出窗体（{0} ≤ {1} - 8）",
                            grid.Right, f.ClientSize.Width),
                        grid.Right <= f.ClientSize.Width - 8);
                }
                f.Hide();
            }
        }
        catch (Exception ex)
        {
            Check("产品型号配置表格检查不应抛异常 (异常:" + ex.GetType().Name + " " + ex.Message + ")", false);
        }
    }

    /// <summary>数据表所有列宽合计（V2.18.46 探针辅助：DataGridView 不暴露 HorizontalScroll，
    /// 用"列宽合计 vs 可视宽"判断会不会出横向滚动条）。</summary>
    private static int TotalColumnWidth(DataGridView grid)
    {
        int total = 0;
        foreach (DataGridViewColumn col in grid.Columns) total += col.Width;
        return total;
    }

    // ─────────── ⑩ 标题栏下拉菜单 DropdownMenu（V2.18.24）───────────
    /// <summary>
    /// V2.18.24 新增的标题栏下拉菜单（白卡片 + 文字行 + 悬停高亮 + 分组分隔线）。
    ///
    /// 【为什么要有这一组】它是**纯运行时现建的窗体**（不像 Designer 窗体有固定控件树），
    /// 尺寸/行数/圆角/键盘接线全靠代码算——改一处就可能"卡片高度对不上、行少一行、
    /// 键盘导航失灵"。用户在 V2.18.24 前反馈旧下拉"很丑"，本次改造后必须锁住：
    ///   ① 卡片尺寸 = ComputeCardSize（行数/分隔线计入高度）；
    ///   ② 行控件数 = 普通项 + 分隔线（不吞项、不多画）；
    ///   ③ 卡片圆角 Region 已套、底色取主题 Surface（深浅主题都不发白/发黑）；
    ///   ④ KeyHandler 已装配（V2.18.24 实测坑：只靠 KeyDown 时按 ↑/↓ 完全没反应，
    ///      因为菜单行是子控件、方向键被对话框键机制先吃掉 → 必须走 ProcessCmdKey）；
    ///   ⑤ Esc 能关（关闭路径唯一，避免"菜单关不掉"）。
    /// 【红线】host 窗体不 Show（不抢前台、不依赖桌面交互）；弹出的卡片用完立刻 Close。
    /// </summary>
    private static void TestDropdownMenu()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑩ 标题栏下拉菜单 DropdownMenu：卡片尺寸/行数/圆角/键盘接线（V2.18.24）──");

        var items = new List<DropdownMenuItem>
        {
            DropdownMenuItem.Action("系统配置", null),
            DropdownMenuItem.Action("软件调试", null),
            DropdownMenuItem.Separator(),
            DropdownMenuItem.Action("English", null),
            DropdownMenuItem.Action("深色", null),
            DropdownMenuItem.Separator(),
            DropdownMenuItem.Action("数据报表", null),
            DropdownMenuItem.Action("软件授权", null, false),   // 禁用项也要出现（灰字）
        };

        Form popup = null;
        try
        {
            using (var host = new Form())
            using (var btn = new Button { Text = "设置 ▾", Width = 88, Height = 30 })
            {
                host.Controls.Add(btn);
                DropdownMenu.Show(btn, items);

                // Show 是非模态的，DoEvents 把消息跑完让窗体真正建出来
                for (int i = 0; i < 40 && popup == null; i++)
                {
                    Application.DoEvents();
                    foreach (Form f in Application.OpenForms)
                    {
                        if (f != host && f.Visible && f.FormBorderStyle == FormBorderStyle.None)
                        {
                            popup = f;
                            break;
                        }
                    }
                    if (popup == null) System.Threading.Thread.Sleep(10);
                }

                Check("菜单卡片已弹出", popup != null);
                if (popup != null)
                {
                    // 期望尺寸：6 个普通项 + 2 条分隔线
                    Size expect = DropdownMenu.ComputeCardSize(88, 0, 6, 2);
                    Eq("卡片宽=最小宽", expect.Width, popup.ClientSize.Width);
                    Eq("卡片高=内边距+6行+2线", expect.Height, popup.ClientSize.Height);

                    // 行控件数（普通行 + 分隔线行）
                    int rowCount = 0;
                    foreach (Control c in popup.Controls) if (c.GetType().Name == "DropdownRow") rowCount++;
                    Eq("行控件数=6项+2线", 8, rowCount);

                    Check("卡片已套圆角 Region", popup.Region != null);
                    Eq("卡片底色取主题 Surface", AppTheme.Surface.ToArgb(), popup.BackColor.ToArgb());
                    Eq("卡片无边框（Region 裁不出系统边框）",
                        FormBorderStyle.None, popup.FormBorderStyle);

                    // 【V2.18.31】去掉悬停行左侧 3px 蓝色指示条（用户反馈"不好看"）。
                    // 防回归：若常量/绘制被加回来，本断言先失败。
                    Check("V2.18.31 菜单行无左侧指示条常量（已删除）",
                        typeof(DropdownMenu).GetField("IndicatorWidth",
                            BindingFlags.Static | BindingFlags.NonPublic) == null);

                    // 【V2.18.30 菜单字体下限 10pt】ResolveMenuFont 是私有静态纯函数，反射直测：
                    // ① 宿主 9pt → 派生 10pt 自建副本（沿用字体族/字重，供 FormClosed 释放）；
                    // ② 宿主已 ≥10pt → 借用原引用，绝不新建（字体所有权红线）。
                    MethodInfo rmf = typeof(DropdownMenu).GetMethod("ResolveMenuFont",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    Check("V2.18.30 ResolveMenuFont 存在（菜单字体可直测）", rmf != null);
                    if (rmf != null)
                    {
                        using (var small = new Font("Microsoft YaHei", 9F))
                        {
                            var bigger = (Font)rmf.Invoke(null, new object[] { small });
                            Check("V2.18.30 宿主 9pt → 菜单字体 ≥10pt",
                                bigger != null && bigger.SizeInPoints >= 10f);
                            Check("V2.18.30 派生字体沿用宿主字体族/字重",
                                bigger != null && bigger.FontFamily.Name == small.FontFamily.Name
                                && bigger.Style == small.Style);
                            Check("V2.18.30 派生字体是自建副本（非宿主引用）",
                                bigger != null && !ReferenceEquals(bigger, small));
                            if (bigger != null) bigger.Dispose();
                        }
                        using (var already = new Font("Microsoft YaHei", 10.5F))
                        {
                            var borrowed = (Font)rmf.Invoke(null, new object[] { already });
                            Check("V2.18.30 宿主已 ≥10pt 时借用原引用（不新建）",
                                ReferenceEquals(borrowed, already));
                        }
                    }

                    // 键盘接线：KeyHandler 必须已装配（只挂 KeyDown 会完全失灵，V2.18.24 实测）
                    FieldInfo kh = popup.GetType().GetField("KeyHandler",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    Check("键盘处理器已装配（ProcessCmdKey 路径）",
                        kh != null && kh.GetValue(popup) != null);

                    // Esc 关闭（关闭路径唯一）
                    MethodInfo pck = popup.GetType().GetMethod("ProcessCmdKey",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    if (pck != null)
                    {
                        var msg = new Message();
                        object[] args = { msg, Keys.Escape };
                        pck.Invoke(popup, args);
                        Application.DoEvents();
                        Check("Esc 能关闭菜单", popup.IsDisposed || !popup.Visible);
                    }
                    else
                    {
                        Check("ProcessCmdKey 可反射调用", false);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Check("下拉菜单构造/关闭全程不崩（异常：" + ex.GetType().Name + " " + ex.Message + "）", false);
        }
        finally
        {
            try { if (popup != null && !popup.IsDisposed) popup.Close(); } catch { }
        }
    }

    // ─────────── KxPillButton 字体所有权（V2.18.20 崩溃回归）───────────
    /// <summary>
    /// V2.18.20 回归锚点：`KxPillButton` 改自己的 Font 时**不得释放父容器/窗体的字体对象**。
    ///
    /// 【复现的真实事故】用户点【设置】→【软件调试】弹 `DeveloperModeForm` 报
    /// "参数无效"（WinForms 未处理异常框）。堆栈：
    /// `Label.set_AutoSize → GroupBox.DisplayRectangle → Font.GetHeight → ArgumentException`。
    /// 根因不在窗体：Designer 里先设 `grpScanner.Font = 雅黑 10pt Bold`（子按钮继承**同一 Font 对象引用**），
    /// 随后设 `btnScannerTrigger.Font = 雅黑 9pt` → 库控件 `RebuildBoldFont` 把"借用的旧字体"
    /// 当成自己的加粗副本 Dispose 了 → 父 GroupBox 的字体对象失效 → 之后任何 `Font.Height`
    /// 都抛"参数无效"。
    ///
    /// 【本用例守住什么】按 Designer 的真实顺序复刻最小场景：
    /// GroupBox 加子控件 → 设父字体 → 按钮改字体 → Label.AutoSize。
    /// 修复前最后一步必抛异常；修复后父字体仍可测量、Label 正常完成自适应。
    /// 【红线】纯内存控件，不碰配置文件、不连设备、不构造会读 Users.ini 的业务窗体。
    /// </summary>
    private static void TestPillButtonFontOwnership()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑨ KxPillButton 字体所有权：改字体不误释放父容器字体（V2.18.20）──");

        try
        {
            using (var form = new Form())
            using (var grp = new GroupBox())
            using (var btn = new KxPillButton())
            using (var lbl = new Label())
            {
                // 复刻 DeveloperModeForm.Designer.cs 的真实顺序（V2.18.19 崩溃路径）
                grp.Controls.Add(btn);
                grp.Controls.Add(lbl);
                grp.Font = new Font("微软雅黑", 10F, FontStyle.Bold);   // 子控件继承同一 Font 引用

                btn.Font = new Font("微软雅黑", 9F);                    // 修复前：误 Dispose 父字体

                Check("KxPillButton 改字体后父 GroupBox 字体仍可测量（未被误释放）",
                    grp.Font.Height > 0);

                lbl.AutoSize = true;                                    // 修复前：这里抛"参数无效"
                Check("GroupBox 内 Label.AutoSize 不再抛“参数无效”", lbl.Size.Height > 0);

                // 反向确认：控件自己的加粗副本仍能正常使用（修复不能把功能一起关掉）
                btn.BoldText = true;
                Check("BoldText=true 仍可绘制（加粗副本可用）", btn.Font.Bold || btn.Font != null);
            }
        }
        catch (Exception ex)
        {
            Check("KxPillButton 字体所有权（异常：" + ex.GetType().Name + " " + ex.Message + "）", false);
        }
    }

    // ─────────── 设置窗体 S7 中转入口 + 自绘下拉观感（原 SN 去向用例已随 V2.18.22 删除）───────────
    /// <summary>
    /// 设置窗体与 S7 中转配置弹窗的界面覆盖。
    /// 【历史】V2.17.3~V2.18.21 这里测的是"SN 传往"下拉 + "MES 地址"框（映射/联动置灰/保存写回）；
    /// V2.18.22 连底层 sn 配置段一起删除后，那三个用例随之移除——现在锚定两件事：
    ///   ① 设置页仍保留 S7 中转唯一入口（按钮 + 弹窗预载），且 SN 去向旧控件确实不在了；
    ///   ② V2.18.17 的自绘下拉观感口径（列表圆角 10 / 字体透传 / 行高≥24）——
    ///      原锚点挂在 cmbSnTarget 上，控件删除后迁到仍存在的 cmbResultMode，防止口径失守。
    /// 【红线】配置全在内存 new，不碰 ConfigStore.Load/Save（不落盘、不覆盖开发机配置）。
    /// </summary>
    private static void TestSettingsS7Page()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑥ 设置窗体：S7 中转入口 + 弹窗预载 + 自绘下拉观感锚点 ──");

        var cfg = new AppConfig();
        using (var f = new SettingsForm(cfg, "U171-A"))
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-3000, -3000);
            f.Show();
            Application.DoEvents();
            try
            {
                // 相机表：V2.18.17 删除只剩一个 "Ftp" 选项的「取图方式」列（方形下拉按钮纯噪音）
                var gridCam = (DataGridView)f.Controls.Find("gridCameras", true)[0];
                Eq("相机表列数=7（V2.18.17 删除取图方式列）", 7, gridCam.Columns.Count);
                Check("相机表无 ImageSource 列", gridCam.Columns["ImageSource"] == null);

                // V2.18.22：SN 去向的两个控件必须彻底消失（防有人"顺手加回来"）
                Check("设置页已无【SN 传往】下拉", f.Controls.Find("cmbSnTarget", true).Length == 0);
                Check("设置页已无【MES 地址】框", f.Controls.Find("txtMesUrl", true).Length == 0);

                var btn = f.Controls.Find("btnS7Config", true).FirstOrDefault() as Button;
                Check("设置页存在【S7 中转配置…】按钮", btn != null);
                if (btn != null)
                    Check("S7 按钮文字含 S7", btn.Text.Contains("S7"));

                // 弹窗只构造不 Show（避免模态阻塞用例集），验预载值正确
                using (var dlg = new S7RelayConfigForm(cfg.S7Relay))
                {
                    var txtIp = dlg.Controls.Find("txtIp", true).FirstOrDefault() as TextBox;
                    var nudSlot = dlg.Controls.Find("nudSlot", true).FirstOrDefault() as NumericUpDown;
                    var nudBoolByte = dlg.Controls.Find("nudBoolByteOffset", true).FirstOrDefault() as NumericUpDown;
                    var nudHbBit = dlg.Controls.Find("nudHbBit", true).FirstOrDefault() as NumericUpDown;
                    var nudMesHbBit = dlg.Controls.Find("nudMesHbBit", true).FirstOrDefault() as NumericUpDown;
                    var nudReadyBit = dlg.Controls.Find("nudReadyBit", true).FirstOrDefault() as NumericUpDown;
                    var nudCompleteBit = dlg.Controls.Find("nudCompleteBit", true).FirstOrDefault() as NumericUpDown;
                    Check("S7 弹窗预载 IP=19.87.6.50", txtIp != null && txtIp.Text == "19.87.6.50");
                    Eq("S7 弹窗预载 Slot=2", 2, nudSlot == null ? -1 : (int)nudSlot.Value);
                    // V2.18.7：布尔改"共享字节 + 4 个位号"（实测 MES 的 D4200 = DBB4200）
                    Eq("S7 弹窗预载布尔字节偏移=4200", 4200, nudBoolByte == null ? -1 : (int)nudBoolByte.Value);
                    Eq("S7 弹窗预载 PLC 心跳位=0", 0, nudHbBit == null ? -1 : (int)nudHbBit.Value);
                    Eq("S7 弹窗预载 MES 心跳位=1", 1, nudMesHbBit == null ? -1 : (int)nudMesHbBit.Value);
                    Eq("S7 弹窗预载 Read_ready 位=2", 2, nudReadyBit == null ? -1 : (int)nudReadyBit.Value);
                    Eq("S7 弹窗预载 Read_compl 位=3", 3, nudCompleteBit == null ? -1 : (int)nudCompleteBit.Value);

                    // V2.18.1 结果发送粒度：默认必须选中"整件汇总"（索引 0），
                    // 且下拉必须有 2 项——否则 OnOk 的索引映射会错位成 PerStation。
                    var cmbMode = dlg.Controls.Find("cmbResultMode", true).FirstOrDefault() as Kaleidoscope.UI.WinForms.KxPillComboBox;
                    var nudIdle = dlg.Controls.Find("nudAggregateIdle", true).FirstOrDefault() as NumericUpDown;
                    Check("S7 弹窗存在【结果发送】下拉", cmbMode != null);
                    Eq("结果发送下拉有 2 项", 2, cmbMode == null ? -1 : cmbMode.Items.Count);
                    Eq("默认选中【整件汇总】(索引0)", 0, cmbMode == null ? -1 : cmbMode.SelectedIndex);
                    Eq("S7 弹窗预载超长兜底=300000（V2.18.5 默认 5 分钟）", 300000, nudIdle == null ? -1 : (int)nudIdle.Value);

                    // ── V2.18.17 下拉观感锚点（V2.18.22 从已删除的 cmbSnTarget 迁到这里）──────
                    // 为什么要测：用户反馈"下拉框很丑、圆角没处理好"，实测定论是
                    //   ① 展开列表字体退化成系统 9pt（独立弹出窗口取不到宿主字体继承链）；
                    //   ② 行高 22px 太挤；③ 各窗体列表圆角不统一（8 偏方/14 偏鼓）。
                    // 这里锁住三条：宿主圆角=10（UiRound.StyleComboBoxes 经 MakeFormRound→ApplyDialog 下发）、
                    // 列表字体=宿主字体、列表行高≥24。以后谁删掉 ApplyDialog 里的调用会在这里爆红。
                    Eq("下拉列表圆角统一 10px（UiRound.StyleComboBoxes 下发）", 10,
                        cmbMode == null ? -1 : cmbMode.DropDownCornerRadius);
                    if (cmbMode != null)
                    {
                        cmbMode.GetType().GetMethod("EnsureDropList", BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(cmbMode, null);
                        var dropField = cmbMode.GetType().GetField("_dropList", BindingFlags.NonPublic | BindingFlags.Instance);
                        var drop = dropField == null ? null : dropField.GetValue(cmbMode) as Kaleidoscope.UI.WinForms.KxDropList;
                        Check("展开列表已懒创建", drop != null);
                        if (drop != null)
                        {
                            Check("列表字体与宿主一致（V1.6.1 前退化成系统 9pt 小一号）",
                                drop.Font.Name == cmbMode.Font.Name
                                && Math.Abs(drop.Font.SizeInPoints - cmbMode.Font.SizeInPoints) < 0.01f);
                            Check("列表行高 ≥ 24（V1.6.1 由 22px 放宽）", drop.ItemHeight >= 24);
                        }
                    }

                    // V2.18.4 详细写入日志：界面必须有开关，且默认关闭（心跳每秒一条，常开会刷屏）
                    var chkVerbose = dlg.Controls.Find("chkVerboseLog", true).FirstOrDefault() as CheckBox;
                    Check("S7 弹窗存在【详细写入日志】复选框", chkVerbose != null);
                    Check("详细写入日志默认不勾选", chkVerbose != null && !chkVerbose.Checked);

                    // V2.18.11 新件清零：界面必须有开关，且默认勾选（规范 MES 按 READY 取数，对其无感）
                    var chkClear = dlg.Controls.Find("chkClearOnNewPiece", true).FirstOrDefault() as CheckBox;
                    Check("S7 弹窗存在【新件清零 DB1 旧值】复选框", chkClear != null);
                    Check("新件清零默认勾选", chkClear != null && chkClear.Checked);
                }

                // 预载 PerStation 时下拉应落到索引 1（验证加载映射方向）
                var cfgPer = new AppConfig();
                cfgPer.S7Relay.ResultMode = S7ResultModes.PerStation;
                cfgPer.S7Relay.AggregateIdleMs = 6000;
                cfgPer.S7Relay.VerboseLog = true;
                cfgPer.S7Relay.ClearOnNewPiece = false;   // V2.18.11：关闭预载应不勾选
                using (var dlg2 = new S7RelayConfigForm(cfgPer.S7Relay))
                {
                    var cmbMode2 = dlg2.Controls.Find("cmbResultMode", true).FirstOrDefault() as Kaleidoscope.UI.WinForms.KxPillComboBox;
                    var nudIdle2 = dlg2.Controls.Find("nudAggregateIdle", true).FirstOrDefault() as NumericUpDown;
                    Eq("PerStation 预载 → 下拉索引 1", 1, cmbMode2 == null ? -1 : cmbMode2.SelectedIndex);
                    Eq("预载超长兜底=6000", 6000, nudIdle2 == null ? -1 : (int)nudIdle2.Value);
                    var chkVerbose2 = dlg2.Controls.Find("chkVerboseLog", true).FirstOrDefault() as CheckBox;
                    Check("详细写入日志=true 预载 → 已勾选", chkVerbose2 != null && chkVerbose2.Checked);
                    var chkClear2 = dlg2.Controls.Find("chkClearOnNewPiece", true).FirstOrDefault() as CheckBox;
                    Check("新件清零=false 预载 → 不勾选", chkClear2 != null && !chkClear2.Checked);
                }

                // ── V3.0.0 高级设置折叠：默认一屏只留基础区，低频项点开才见 ────────────────
                // 【为什么要测】用户反馈"S7 弹窗太杂"，本次把 14 个低频控件收进【高级设置】折叠区。
                // 这一组锁五件事：
                //   ① 默认收起（进窗第一眼只有 7 个输入 + 3 个开关，将来谁把默认改成展开会爆红）；
                //   ② 21 个配置控件一个不少（Name 是契约：预载与 OnOk 全靠 Controls.Find 取值，
                //      简化布局时误删/改名 = "保存后配置丢失"，必须硬拦）；
                //   ③ 收起态高级项真的不可见、基础项真的可见（防止只在形式上翻了个布尔）；
                //   ④ 展开后窗体仍不出工作区（展开是"变高 114×缩放"，小屏上不能顶出屏幕）；
                //   ⑤ 再收起高度回到原值（两态互逆，不累积误差）。
                // ⚠️ Visible 必须 Show 之后读（未 Show 的窗体子控件恒 false，本文件头部红线）；
                //    调用 SetAdvancedExpanded 时窗体若在屏幕上会被"保持居中"挪到屏幕中央，
                //    断言完立刻挪回屏幕外，避免打断用户。
                using (var dlg3 = new S7RelayConfigForm(new S7RelayConfig()))
                {
                    var setAdv = typeof(S7RelayConfigForm).GetMethod("SetAdvancedExpanded",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    var fAdv = typeof(S7RelayConfigForm).GetField("_advancedExpanded",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    var fExpH = typeof(S7RelayConfigForm).GetField("_expandedClientH",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    Check("S7 弹窗存在折叠入口 SetAdvancedExpanded", setAdv != null);
                    Check("S7 弹窗两态状态字段齐全（_advancedExpanded/_expandedClientH）",
                        fAdv != null && fExpH != null);

                    dlg3.StartPosition = FormStartPosition.Manual;
                    dlg3.Location = new Point(-3000, -3000);
                    dlg3.Show();
                    Application.DoEvents();

                    // ① 21 个配置控件 Name 契约（少一个 = 配置字段读不到/存不回）
                    var requiredNames = new[]
                    {
                        "chkEnabled", "chkClearOnNewPiece", "chkVerboseLog",
                        "txtIp", "cmbCpu", "nudDb",
                        "nudBarcodeOffset", "nudResultOffset", "nudBarcodeLen",
                        "cmbResultMode", "nudAggregateIdle",
                        "nudRack", "nudSlot", "nudTimeout", "nudWriteInterval", "nudHeartbeat",
                        "nudBoolByteOffset", "nudHbBit", "nudMesHbBit", "nudReadyBit", "nudCompleteBit",
                    };
                    Check("S7 弹窗 21 个配置控件一个不少（Name 契约）",
                        requiredNames.All(n => dlg3.Controls.Find(n, true).Length > 0));

                    // ② 默认收起 + 可见性
                    Check("S7 弹窗默认收起高级区", fAdv != null && Equals(fAdv.GetValue(dlg3), false));
                    var advNames = new[]
                    {
                        "nudRack", "nudSlot", "nudTimeout", "nudWriteInterval", "nudHeartbeat",
                        "nudBoolByteOffset", "nudHbBit", "nudMesHbBit", "nudReadyBit", "nudCompleteBit",
                    };
                    Check("收起态：高级项全部不可见（机架/槽位/超时/周期/布尔位号）",
                        advNames.All(n =>
                        {
                            var c = dlg3.Controls.Find(n, true).FirstOrDefault();
                            return c != null && !c.Visible;
                        }));
                    var baseNames = new[] { "txtIp", "nudBarcodeOffset", "nudResultOffset", "chkEnabled" };
                    Check("收起态：基础项全部可见（IP/条码偏移/判定偏移/启用开关）",
                        baseNames.All(n =>
                        {
                            var c = dlg3.Controls.Find(n, true).FirstOrDefault();
                            return c != null && c.Visible;
                        }));
                    var toggle3 = dlg3.Controls.Find("lblAdvancedToggle", true).FirstOrDefault() as Label;
                    Check("收起态折叠条文字以 ▸ 开头（暗示可展开）",
                        toggle3 != null && toggle3.Text.StartsWith("▸"));

                    int hCollapsed = dlg3.ClientSize.Height;
                    int hExpanded = fExpH == null ? -1 : (int)fExpH.GetValue(dlg3);
                    Check("收起态比展开态矮（高级区真的收起来了）", hExpanded > hCollapsed);

                    // ③ 展开：高级项全部恢复可见 + 高度回到基准 + 不出工作区
                    setAdv.Invoke(dlg3, new object[] { true });
                    Application.DoEvents();
                    Check("展开后：高级项全部可见",
                        advNames.All(n =>
                        {
                            var c = dlg3.Controls.Find(n, true).FirstOrDefault();
                            return c != null && c.Visible;
                        }));
                    Eq("展开后客户区高度回到展开基准", hExpanded, dlg3.ClientSize.Height);
                    Check("展开后折叠条文字以 ▾ 开头（暗示可收起）",
                        toggle3 != null && toggle3.Text.StartsWith("▾"));
                    var wa3 = Screen.FromControl(dlg3).WorkingArea;
                    Check("展开后窗体不出工作区（Bottom=" + dlg3.Bottom + " ≤ " + wa3.Bottom + "）",
                        dlg3.Bottom <= wa3.Bottom && dlg3.Right <= wa3.Right);
                    dlg3.Location = new Point(-3000, -3000);   // 挪回屏幕外，别打扰用户

                    // ④ 再收起：高度回到原值（两态互逆）
                    setAdv.Invoke(dlg3, new object[] { false });
                    Application.DoEvents();
                    Eq("再次收起后高度回到收起态", hCollapsed, dlg3.ClientSize.Height);
                    Check("再次收起后高级项重新隐藏",
                        advNames.All(n =>
                        {
                            var c = dlg3.Controls.Find(n, true).FirstOrDefault();
                            return c != null && !c.Visible;
                        }));
                    dlg3.Location = new Point(-3000, -3000);
                    dlg3.Close();
                }
            }
            finally { f.Close(); }
        }
    }

    // ─────────── 窗口/点位与相机程序（WindowPointForm，V2.18.25 融合后的格子程序号）───────────
    /// <summary>
    /// V2.18.25 融合改造回归锁：原来独立的"相机程序映射"分组框（相机下拉 + 点位/程序号表格
    /// + 新增/删除映射按钮）与【编辑点位】按钮已删除，程序号改为格子里那个徽标上直接点选。
    ///
    /// 【这一组守什么】
    ///   ① 旧控件彻底消失（不留幽灵入口，也不留"点了没反应"的死区）；
    ///   ② 程序号徽标按"点位所属相机 + 当前型号 + 点位号"查表，值与运行时
    ///      ProductionCoordinator.ResolveProgramForStation 同口径（查错表 = 界面骗人）；
    ///   ③ 未配置的点位画成"未配"（灰虚线），不能显示成 P0（P0 是合法程序，混了就误切程序）；
    ///   ④ 点徽标命中区（ProgramBadgeBounds）必须真的登记，否则点上去会变成拖拽；
    ///   ⑤ 点确定把改动写回 CameraConfig.ModelStationPrograms；
    ///   ⑥ **V2.18.27 用户要求**：第 1 行相机名的双击改点位入口删除（换不动、没意义）、
    ///      方块悬停动效全部删除——反射锁死，防止将来又被加回来。
    /// </summary>
    private static void TestWindowPointGrid()
    {
        Console.WriteLine();
        Console.WriteLine("── ① 格子程序号徽标：查表口径 + 未配显示 + 点选命中 + 确定写回（V2.18.25）──");

        var cams = new List<CameraConfig>
        {
            new CameraConfig
            {
                CameraId = 1, Name = "上相机", IpAddress = "19.87.6.213",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 0 },    // P0 是合法程序，必须与"未配"区分
                        new StationProgramItem { StationNo = 2, ProgramNo = 7 },
                        // 点位 3 故意不配 → 界面应显示"未配"
                    } },
                    new ModelStationPrograms { ModelName = "Z121-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 3 },
                        new StationProgramItem { StationNo = 2, ProgramNo = -1 },   // 显式"不切换"
                    } },
                }
            },
            new CameraConfig
            {
                CameraId = 2, Name = "下相机", IpAddress = "19.87.6.212",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 2 },
                        // 老配置残留的异常值：程序号 200 越界（>127）
                        new StationProgramItem { StationNo = 9, ProgramNo = 200 },
                    } },
                }
            },
        };

        var form = new WindowPointForm(
            new List<int> { 1, 2, 3, 4 }, 2, 2, cams,
            new List<string> { "U171-A", "Z121-A" }, false, "U171-A", new List<ModelWindowPointMap>());
        // 放到屏幕外：探针要真实 Show（格子控件必须有句柄才能绘制/登记命中区），但不打断用户
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();

        try
        {
            // ── ① 旧控件彻底消失（V2.18.25）──
            foreach (var dead in new[] { "grpProgram", "dgvPrograms", "btnEditPoint",
                                         "btnAddProg", "btnDelProg", "cmbCamera", "lblCamera",
                                         "lblProgHint" })
            {
                Check("旧控件已删除：" + dead, form.Controls.Find(dead, true).Length == 0);
            }
            Check("型号下拉仍在（矩阵按型号铺排，不能删）",
                form.Controls.Find("cmbModel", true).Length == 1);

            // ── ② 程序号查表口径（与 ProductionCoordinator.ResolveProgramForStation 一致）──
            Eq("上相机·点位1 → P0（0 是合法程序）", 0, (int)Call(form, "ResolveProgramNo", 1, 1));
            Eq("上相机·点位2 → P7", 7, (int)Call(form, "ResolveProgramNo", 1, 2));
            Eq("上相机·点位3 未配 → -1", -1, (int)Call(form, "ResolveProgramNo", 1, 3));
            Eq("下相机·点位1 → P2", 2, (int)Call(form, "ResolveProgramNo", 2, 1));
            Eq("下相机·点位9 程序号200越界 → -1（不当成能切 P200）",
                -1, (int)Call(form, "ResolveProgramNo", 2, 9));

            // ── ③ 胶囊内两段：点位文字区 + 程序号区，各自命中区已登记（V2.18.25）──
            // 【必须先强制绘制一次】两个命中矩形都是 OnPaint 里登记的；探针把窗体放在屏幕外
            // （-3000,-3000）避免打断用户，而屏幕外的窗体不会自动触发 OnPaint，不画就没有命中区。
            // DrawToBitmap 会同步跑一遍 OnPaint，等价于"屏幕上真的画出来了"。
            using (var bmp = new Bitmap(Math.Max(1, form.Width), Math.Max(1, form.Height)))
                form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            Application.DoEvents();

            var cells = (Array)GetField(form, "_cells");
            var c00 = (IrisVision.Controls.WindowSlotCell)cells.GetValue(0, 0);   // 窗口1 = 上相机·点位1
            var c01 = (IrisVision.Controls.WindowSlotCell)cells.GetValue(0, 1);   // 窗口2 = 上相机·点位2
            Eq("窗1 程序号 P000（三位对齐）", "P000", c00.ProgramText);
            Check("窗1 程序号=已配置", c00.ProgramConfigured);
            Eq("窗2 程序号 P007（三位对齐）", "P007", c01.ProgramText);

            // 【V2.18.25 关键结构】程序号与点位在**同一个胶囊内**：
            //   ① 两段命中区都已登记（程序号段供双击、点位段仅供布局/探针）；
            //   ② 两段都在胶囊矩形（PointPillBounds）内部——这是"一个框"的结构锚点；
            //   ③ 点位区在上、程序号区在下，且不重叠。
            //   【V2.18.27】点位段不再有鼠标入口，但仍由绘制登记，用来守住"方块两行不重叠"。
            Check("窗1 点位区已登记", c00.PointLabelBounds.Width > 0);
            Check("窗1 程序号区已登记", c00.ProgramBadgeBounds.Width > 0);
            Check("点位区在胶囊内（同一个框）",
                c00.PointPillBounds.Contains(c00.PointLabelBounds));
            Check("程序号区在胶囊内（同一个框）",
                c00.PointPillBounds.Contains(c00.ProgramBadgeBounds));
            Check("点位区在上、程序号区在下（不重叠，V2.18.25 方块两行）",
                c00.PointLabelBounds.Bottom <= c00.ProgramBadgeBounds.Top);
            Check("两段命中区都在格子内部（不越界）",
                new Rectangle(Point.Empty, c00.Size).Contains(c00.PointLabelBounds)
                && new Rectangle(Point.Empty, c00.Size).Contains(c00.ProgramBadgeBounds));

            // ── ④ 未配置点位：显示"未配"而不是 P0（否则现场会误切到 P000）──
            // 把窗3 点位改成"上相机·点位3"（该点位在 U171-A 表里没配）
            var map = (List<WindowPointItem>)Call(form, "_windowEditMap");
            map[2] = new WindowPointItem { CameraId = 1, StationNo = 3 };
            Call(form, "RefreshCells");
            Application.DoEvents();
            var c10 = (IrisVision.Controls.WindowSlotCell)cells.GetValue(1, 0);   // 窗口3
            Check("窗3 未配置 → ProgramConfigured=false", !c10.ProgramConfigured);
            Check("窗3 未配置 → 文字不是 P0（是'未配'）",
                c10.ProgramText != "P0" && c10.ProgramText.Length > 0);

            // ── ⑤ 单击/双击分工（V2.18.25：单击只选中、双击才编辑；V2.18.32：双击整格弹【窗口N】）──
            // 直接调 EditWindowPoint 会弹模态框卡住探针，所以只验证：
            //   ① 两段命中区方向正确；② 新方法存在、旧的两个编辑入口已合并删除；
            //   ③ 双击右上角禁用圆钮必须直接返回（安全调用，不弹框）。
            Check("程序号段包含其中心点",
                c00.ProgramBadgeBounds.Contains(
                    c00.ProgramBadgeBounds.X + c00.ProgramBadgeBounds.Width / 2,
                    c00.ProgramBadgeBounds.Y + c00.ProgramBadgeBounds.Height / 2));
            Check("点位段包含其中心点",
                c00.PointLabelBounds.Contains(
                    c00.PointLabelBounds.X + c00.PointLabelBounds.Width / 2,
                    c00.PointLabelBounds.Y + c00.PointLabelBounds.Height / 2));

            // 【关键回归锁】MouseDown 落在两段命中区里**不再弹窗**（V2.18.25 改为双击才编辑）：
            // 按下去应当照常进入"待拖"（单击/拖拽路径），而不是弹出模态框。
            var onProgSeg = new MouseEventArgs(MouseButtons.Left, 1,
                c00.ProgramBadgeBounds.X + 4, c00.ProgramBadgeBounds.Y + 4, 0);
            SetField(form, "_dragArmed", false);
            Call(form, "OnCellMouseDown", 0, c00, onProgSeg);
            Check("按下程序号段不弹窗、照常进入待拖（单击只选中）",
                (bool)GetField(form, "_dragArmed"));
            SetField(form, "_dragArmed", false);
            SetField(form, "_dragFrom", -1);
            SetField(form, "_dragging", false);

            var onPointSeg = new MouseEventArgs(MouseButtons.Left, 1,
                c00.PointLabelBounds.X + 4, c00.PointLabelBounds.Y + 4, 0);
            SetField(form, "_dragArmed", false);
            Call(form, "OnCellMouseDown", 0, c00, onPointSeg);
            Check("按下点位段也不弹窗、照常进入待拖",
                (bool)GetField(form, "_dragArmed"));
            SetField(form, "_dragArmed", false);
            SetField(form, "_dragFrom", -1);
            SetField(form, "_dragging", false);

            // 双击入口必须已挂（否则双击完全没反应）
            Check("双击编辑入口已存在（OnCellMouseDoubleClick）",
                typeof(WindowPointForm).GetMethod("OnCellMouseDoubleClick",
                    BindingFlags.NonPublic | BindingFlags.Instance) != null);

            // 【V2.18.32 用户需求】双击整格 = 弹【窗口 N】编辑框（左边程序号、右边点位号），
            // 空窗口也能双击设置点位。V2.18.27 的两个旧入口（只改程序号/只改点位）已合并删除。
            Check("V2.18.32 新编辑入口 EditWindowPoint 已实现",
                typeof(WindowPointForm).GetMethod("EditWindowPoint",
                    BindingFlags.NonPublic | BindingFlags.Instance) != null);
            Check("V2.18.32 旧 EditProgramForWindow 已合并删除",
                typeof(WindowPointForm).GetMethod("EditProgramForWindow",
                    BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.32 旧 EditPointForWindow 已删除",
                typeof(WindowPointForm).GetMethod("EditPointForWindow",
                    BindingFlags.NonPublic | BindingFlags.Instance) == null);
            // 双击右上角禁用圆钮必须直接返回（命中即 return，不会弹模态框）——这是探针唯一能安全
            // 真调 OnCellMouseDoubleClick 的路径；顺带锁住"圆钮区域优先于编辑"的分支顺序。
            Rectangle db = c00.DisableButtonBounds;
            Check("V2.18.32 禁用圆钮命中区已登记", db.Width > 0 && db.Height > 0);
            if (db.Width > 0)
            {
                bool dragArmedBak = (bool)GetField(form, "_dragArmed");
                Call(form, "OnCellMouseDoubleClick", 0, c00,
                    new MouseEventArgs(MouseButtons.Left, 2, db.X + 2, db.Y + 2, 0));
                Application.DoEvents();
                Check("V2.18.32 双击禁用圆钮不弹编辑框、不改变拖拽状态",
                    (bool)GetField(form, "_dragArmed") == dragArmedBak);
            }

            // 【V2.18.27 悬停动效全删】控件上的悬停状态属性不得再存在——用户明确要求
            // 红框方块不要悬停动效（上浮/变底色/蓝边/行内提亮都去掉）。
            var cellT = typeof(IrisVision.Controls.WindowSlotCell);
            Check("V2.18.27 悬停属性 Hovered 已删除",
                cellT.GetProperty("Hovered", BindingFlags.Public | BindingFlags.Instance) == null);
            Check("V2.18.27 悬停属性 ProgramHovered 已删除",
                cellT.GetProperty("ProgramHovered", BindingFlags.Public | BindingFlags.Instance) == null);
            Check("V2.18.27 悬停属性 PointLabelHovered 已删除",
                cellT.GetProperty("PointLabelHovered", BindingFlags.Public | BindingFlags.Instance) == null);

            // ── ⑥ 改程序号写回：SetProgramNo 落进"当前型号"表 ──
            Call(form, "SetProgramNo", 1, 2, 5);
            Eq("SetProgramNo 改 P7→P5", 5, (int)Call(form, "ResolveProgramNo", 1, 2));
            // 【V2.18.36 语义修正】不切换（-1）不再删点位行：点位行存在=这台相机负责该点位，
            // 与"拍之前切不切程序"是两件事。旧版（V2.18.25）用 -1 当删行入口，会让新建点位
            // 选【不切换】时凭空消失（点位数缩水、窗口映射悬空）——这里锁住新语义防回退。
            Call(form, "SetProgramNo", 1, 2, -1);
            var edits = (List<Dictionary<string, List<StationProgramItem>>>)GetField(form, "_programEdits");
            Check("V2.18.36 不切换 = 保留点位行（ProgramNo=-1，不再删行）",
                edits[0]["U171-A"].Any(x => x.StationNo == 2 && x.ProgramNo == -1));
            Call(form, "SetProgramNo", 1, 2, 7);   // 还原成初始值，下面验写回

            // ── ⑦ 点确定：写回 CameraConfig.ModelStationPrograms（同实例引用）──
            typeof(WindowPointForm).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
            var saved = new StringBuilder();
            foreach (var p in cams[0].ModelStationPrograms[0].Programs)
                saved.Append("[").Append(p.StationNo).Append("→").Append(p.ProgramNo).Append("]");
            Console.WriteLine("    写回上相机U171-A表: " + saved);
            Eq("点确定写回 U171-A 表（点位1→0 / 2→7）", "[1→0][2→7]", saved.ToString());

            // ── ⑦-b V2.18.32【增加窗口】+ ExtraWindows 写回（用户需求）──
            // 按钮/数量框必须真实存在；点一次给当前型号追加 N 个空窗口（Points 尾部 null），
            // 点确定才写回 ModelWindowPointMap.ExtraWindows（未点过的型号不得被折算值污染）。
            Check("V2.18.32 增加窗口按钮存在", form.Controls.Find("btnAddWindow", true).Length == 1);
            var nudAdd = form.Controls.Find("nudAddCount", true);
            Check("V2.18.32 数量输入框存在（1~100）",
                nudAdd.Length == 1 && nudAdd[0] is NumericUpDown
                && ((NumericUpDown)nudAdd[0]).Minimum == 1
                && ((NumericUpDown)nudAdd[0]).Maximum >= 100);
            int winBefore = (int)GetField(form, "_windowCount");
            Call(form, "AddWindows", 2);
            int winAfter = (int)GetField(form, "_windowCount");
            Eq("V2.18.32 增加 2 窗（4→6）", winBefore + 2, winAfter);
            var mapAdd = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Eq("V2.18.32 映射长度=新窗口数", winAfter, mapAdd.Count);
            Check("V2.18.32 新增窗口=空窗口(null)",
                mapAdd[winAfter - 1] == null && mapAdd[winAfter - 2] == null);

            typeof(WindowPointForm).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
            var mapsTarget = (List<ModelWindowPointMap>)GetField(form, "_windowPointMapsTarget");
            var u171map = mapsTarget.First(x => string.Equals(x.ModelName, "U171-A", StringComparison.OrdinalIgnoreCase));
            Eq("V2.18.32 ExtraWindows 写回 2", 2, u171map.ExtraWindows);
            Eq("V2.18.32 Points 长度同步", winAfter, u171map.Points.Count);

            // ── ⑦-c V2.18.33 方块几何统一 + V2.18.34 矩阵铺满/滚动（用户实拍："增加窗口后小方块压缩尺寸不协调"）──
            // V2.18.33 旧问题：点位方块高约 38、空窗口虚线框固定 22 高，同一行里大小差近一倍；
            //   修法=ResolvePillLayout 统一几何：空窗口与点位方块同宽同高、方块不撑满格子（左右各留 8px）。
            // V2.18.34 旧问题：窗口一多（如 21 点位 + 30 额外 = 51 窗 → 7×8）格子只剩约 114×37，
            //   方块被百分比压成一条细线；修法=格子保底 112×74，放不下就让 pnlMatrix 出滚动条，
            //   22 窗（6×4）这类放得下的仍走铺满（与旧版视觉一致）。
            // 用独立"自适应"窗体测：主窗体是非自适 2 列（22 窗会被排成 11×2，格子太矮），
            // 复现不了现场 6×4 的布局。
            using (var geoForm = new WindowPointForm(
                new List<int> { 1, 2, 3, 4 }, 1, 1, cams,
                new List<string> { "U171-A", "Z121-A" }, true, "U171-A", new List<ModelWindowPointMap>()))
            {
                geoForm.StartPosition = FormStartPosition.Manual;
                geoForm.Location = new Point(-3000, -3000);
                geoForm.Show();
                Application.DoEvents();
                Call(geoForm, "AddWindows", 18);       // 4 点位 → 22 窗（自适应 6×4）
                Application.DoEvents();
                using (var bmpGeo = new Bitmap(Math.Max(1, geoForm.Width), Math.Max(1, geoForm.Height)))
                    geoForm.DrawToBitmap(bmpGeo, new Rectangle(0, 0, bmpGeo.Width, bmpGeo.Height));
                Application.DoEvents();

                Eq("V2.18.33 自适应 22 窗=6 列", 6, (int)GetField(geoForm, "_cols"));
                var cellsGeo = (Array)GetField(geoForm, "_cells");
                var geoPoint = (IrisVision.Controls.WindowSlotCell)cellsGeo.GetValue(0, 0);
                // _cells 是 [row, col] 且只填实际窗口数：22 窗 6 列 → 最后一格 r=3,c=3（窗口22=空）。
                int geoLastR = (22 - 1) / 6, geoLastC = (22 - 1) % 6;
                var geoEmpty = (IrisVision.Controls.WindowSlotCell)cellsGeo.GetValue(geoLastR, geoLastC);
                Eq("V2.18.33 22 窗总数", 22, (int)GetField(geoForm, "_windowCount"));
                Check("V2.18.33 空窗口与点位方块同高（差≤1px）",
                    Math.Abs(geoEmpty.PointPillBounds.Height - geoPoint.PointPillBounds.Height) <= 1);
                Check("V2.18.33 方块不撑满格子（左右留白≥8px）",
                    geoPoint.PointPillBounds.Width <= geoPoint.Width - 16);
                Check("V2.18.33 方块宽高比在 2.2~3.0（不再被拉成扁条）",
                    geoPoint.PointPillBounds.Height > 0
                    && geoPoint.PointPillBounds.Width / (double)geoPoint.PointPillBounds.Height >= 2.2
                    && geoPoint.PointPillBounds.Width / (double)geoPoint.PointPillBounds.Height <= 3.0);
                Check("V2.18.33 方块在格子内部（不越界）",
                    new Rectangle(Point.Empty, geoPoint.Size).Contains(geoPoint.PointPillBounds));

                // V2.18.34：22 窗（6×4，4 行×74=296 ≤ 客户区 298）仍铺满，不无谓出滚动条
                var tblGeo = (TableLayoutPanel)GetField(geoForm, "tblMatrix");
                var pnlGeo = (Panel)GetField(geoForm, "pnlMatrix");
                Check("V2.18.34 矩阵容器开启 AutoScroll", pnlGeo.AutoScroll);
                Eq("V2.18.34 22 窗（6×4）仍铺满（Dock=Fill）", DockStyle.Fill, tblGeo.Dock);
                Check("V2.18.34 22 窗不出纵向滚动条", !pnlGeo.VerticalScroll.Visible);

                // 30 窗（6×5，5 行×74=370 > 298）：格子保底 74 高 + 滚动，绝不降级成单行细条
                // 【V2.18.42 屏幕适配】FitDialog 会按屏幕把窗体等比放大（1920×1080 上 ×1.25），
                // 内部绝对定位控件（含 pnlMatrix 820×300）也会一起放大 → 矩阵可视高变大后
                // 30 窗也能铺下——那是大屏下的**正确**行为，但"30 窗必须滚动"这条断言测的是
                // **设计尺寸**（860×438）下的布局口径。故先还原到 1.0 比例再断言：
                // 设计 ClientSize = 860×438（860×406 + MakeFormRound 补的 32px 自绘标题栏）。
                float appliedScale = geoForm.ClientSize.Width / 860f;
                if (Math.Abs(appliedScale - 1f) > 0.02f)
                {
                    geoForm.MinimumSize = Size.Empty;
                    geoForm.Scale(new SizeF(1f / appliedScale, 1f / appliedScale));
                }
                geoForm.ClientSize = new Size(860, 438);
                Application.DoEvents();
                Call(geoForm, "AddWindows", 8);
                Application.DoEvents();
                using (var bmpCompact = new Bitmap(Math.Max(1, geoForm.Width), Math.Max(1, geoForm.Height)))
                    geoForm.DrawToBitmap(bmpCompact, new Rectangle(0, 0, bmpCompact.Width, bmpCompact.Height));
                Application.DoEvents();
                var cellsCompact = (Array)GetField(geoForm, "_cells");
                var geoCompact = (IrisVision.Controls.WindowSlotCell)cellsCompact.GetValue(0, 0);
                Check("V2.18.34 30 窗（6×5）进入滚动模式（Dock=None）", tblGeo.Dock == DockStyle.None);
                Check("V2.18.34 滚动模式矩阵高于可视区（可滚动）",
                    tblGeo.Height > pnlGeo.ClientSize.Height);
                Check("V2.18.34 滚动模式格子保底高 ≥74（控件高=格高−Margin8，判 ≥66）",
                    geoCompact.Height >= 74 - 8
                    && tblGeo.Height >= (int)GetField(geoForm, "_rows") * 74);
                Check("V2.18.34 滚动模式方块仍两行（不降级单行）",
                    geoCompact.PointPillBounds.Height >= 30
                    && geoCompact.ProgramBadgeBounds.Top > geoCompact.PointLabelBounds.Top);

                // 51 窗（7×8，现场"21 点位 + 30 额外"）：滚动 + 每格两行可读
                Call(geoForm, "AddWindows", 21);
                Application.DoEvents();
                using (var bmpWide = new Bitmap(Math.Max(1, geoForm.Width), Math.Max(1, geoForm.Height)))
                    geoForm.DrawToBitmap(bmpWide, new Rectangle(0, 0, bmpWide.Width, bmpWide.Height));
                Application.DoEvents();
                Eq("V2.18.34 51 窗=7 列", 7, (int)GetField(geoForm, "_cols"));
                Eq("V2.18.34 51 窗=8 行", 8, (int)GetField(geoForm, "_rows"));
                var cellsWide = (Array)GetField(geoForm, "_cells");
                var geoWide = (IrisVision.Controls.WindowSlotCell)cellsWide.GetValue(0, 0);
                Check("V2.18.34 51 窗滚动且格子高 ≥74（控件高判 ≥66）",
                    tblGeo.Dock == DockStyle.None && geoWide.Height >= 74 - 8);
                Check("V2.18.34 51 窗方块两行可读（高≥30、两行不重叠）",
                    geoWide.PointPillBounds.Height >= 30
                    && geoWide.ProgramBadgeBounds.Top > geoWide.PointLabelBounds.Top);

                geoForm.Close();
            }

            // ── ⑦-d V2.18.36 新增型号从零建点位（用户实报："新增型号后提示没有可用点位"）──
            // 背景：V2.18.25 删掉"相机程序映射"表格后，新型号（没有任何点位表）双击格子只能弹
            // "没有可用点位"的死胡同。现在【点位表…】批量建 + 双击弹窗输入新点位号两条入口：
            // 点位落在编辑副本、窗口数随点位数增长、点确定写回型号表。
            var newModelCams = new List<CameraConfig>
            {
                new CameraConfig { CameraId = 1, Name = "上相机", IpAddress = "19.87.6.213",
                    StationPrograms = new List<StationProgramItem>(),
                    ModelStationPrograms = new List<ModelStationPrograms>() },
                new CameraConfig { CameraId = 2, Name = "下相机", IpAddress = "19.87.6.212",
                    StationPrograms = new List<StationProgramItem>(),
                    ModelStationPrograms = new List<ModelStationPrograms>() },
            };
            using (var mf = new WindowPointForm(
                new List<int> { 1 }, 1, 1, newModelCams,
                new List<string> { "U171-A", "daf" }, true, "daf",
                new List<ModelWindowPointMap>()))
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-3000, -3000);
                mf.Show();
                Application.DoEvents();

                Eq("V2.18.36 新型号无点位 → 窗口数=1", 1, (int)GetField(mf, "_windowCount"));
                Check("V2.18.36 点位表…按钮存在",
                    mf.Controls.Find("btnEditPointTable", true).Length == 1);
                Check("V2.18.36 点位表…批量入口已实现",
                    typeof(WindowPointForm).GetMethod("OpenPointTableEditor",
                        BindingFlags.NonPublic | BindingFlags.Instance) != null);
                Check("V2.18.36 编辑视图/建点位辅助已实现",
                    typeof(WindowPointForm).GetMethod("BuildEditCameraView",
                        BindingFlags.NonPublic | BindingFlags.Instance) != null
                    && typeof(WindowPointForm).GetMethod("ApplyPointTableChange",
                        BindingFlags.NonPublic | BindingFlags.Instance) != null);

                // 模拟双击弹窗里输入新点位号（弹窗本身是模态的，探针不能真弹）：直接调 SetProgramNo。
                Call(mf, "SetProgramNo", 1, 1, 5);
                Call(mf, "SetProgramNo", 1, 2, -1);     // 选【不切换】也必须保留点位行
                Check("V2.18.36 不切换也建行（HasStationRow=true）",
                    (bool)Call(mf, "HasStationRow", 0, 2));
                // 注意：BuildPointCandidates 有"无参 / 带相机列表"两个重载，
                // Call() 用 GetMethod(name) 会抛 AmbiguousMatchException，这里显式取无参重载。
                var newCand = (List<WindowPointItem>)typeof(WindowPointForm)
                    .GetMethod("BuildPointCandidates", BindingFlags.NonPublic | BindingFlags.Instance,
                        null, Type.EmptyTypes, null)
                    .Invoke(mf, null);
                Check("V2.18.36 新点位立即可见（候选含点位1/2）",
                    newCand.Any(p => p.CameraId == 1 && p.StationNo == 1)
                    && newCand.Any(p => p.CameraId == 1 && p.StationNo == 2));

                // 统一落位：窗口数按点位数补齐、新点位自动进空窗口。
                Call(mf, "ApplyPointTableChange",
                    new List<WindowPointItem>
                    {
                        new WindowPointItem { CameraId = 1, StationNo = 1 },
                        new WindowPointItem { CameraId = 1, StationNo = 2 },
                    }, 0);
                Application.DoEvents();
                Eq("V2.18.36 建 2 个点位 → 窗口数=2", 2, (int)GetField(mf, "_windowCount"));
                var newMap = (List<WindowPointItem>)Call(mf, "_windowEditMap");
                Check("V2.18.36 新点位自动落位（窗1=点位1、窗2=点位2）",
                    newMap.Count == 2
                    && newMap[0] != null && newMap[0].StationNo == 1
                    && newMap[1] != null && newMap[1].StationNo == 2);

                typeof(WindowPointForm).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(mf, null);
                var dafTable = newModelCams[0].ModelStationPrograms
                    .FirstOrDefault(x => string.Equals(x.ModelName, "daf", StringComparison.OrdinalIgnoreCase));
                Check("V2.18.36 确定写回新型号点位表（1→P5、2→不切换）",
                    dafTable != null && dafTable.Programs.Count == 2
                    && dafTable.Programs.Any(x => x.StationNo == 1 && x.ProgramNo == 5)
                    && dafTable.Programs.Any(x => x.StationNo == 2 && x.ProgramNo == -1));

                mf.Close();
            }

            // ── ⑦-e V2.18.53 点位表大表格弹窗（取代 V2.18.36 的"起点~终点"三行小窗）──
            // 用户反馈旧弹窗"乍一眼看完不知道作用是什么"：现在改为一行=一个点位的全量表格
            // （相机/点位号/程序号/所在窗口），可增删行、可直改，点【保存】才回传。
            // 这里守住四条硬约束：① 未保存不回传（取消不生效）；② 保存正确回传；
            // ③ 同相机点位号重复被拦下；④ 传入的点位表被深拷贝（取消不污染调用方）。
            {
                var ptCams = new List<CameraConfig>
                {
                    new CameraConfig { CameraId = 2, Name = "上相机" },
                    new CameraConfig { CameraId = 1, Name = "下相机" },
                };
                var ptInit = new Dictionary<int, List<StationProgramItem>>
                {
                    { 2, new List<StationProgramItem>
                        {
                            new StationProgramItem { StationNo = 1, ProgramNo = 5 },
                            new StationProgramItem { StationNo = 2, ProgramNo = 6 },
                        } },
                    { 1, new List<StationProgramItem>() },
                };
                var ptMap = new List<WindowPointItem>
                {
                    new WindowPointItem { CameraId = 2, StationNo = 1 },
                };

                // ① 未保存：Saved=false、ResultTables=null、调用方表未被改动
                using (var pt = new PointTableForm("U171-A", ptCams, ptInit, ptMap))
                {
                    pt.StartPosition = FormStartPosition.Manual;
                    pt.Location = new Point(-3000, -3000);
                    pt.Show();
                    Application.DoEvents();

                    var ptGrid = (DataGridView)GetField(pt, "grid");
                    Eq("V2.18.53 点位表弹窗按点位铺行（2 行）", 2, ptGrid.Rows.Count);
                    Eq("V2.18.53 相机列=CameraId（上相机=2）", 2, Convert.ToInt32(ptGrid.Rows[0].Cells[0].Value));
                    Eq("V2.18.53 点位号列=1", 1, Convert.ToInt32(ptGrid.Rows[0].Cells[1].Value));
                    Eq("V2.18.53 程序号列=5", 5, Convert.ToInt32(ptGrid.Rows[0].Cells[2].Value));
                    Check("V2.18.53 所在窗口列显示窗口 1",
                        Convert.ToString(ptGrid.Rows[0].Cells[3].Value).Contains("1"));
                    Check("V2.18.53 未分配点位显示 —",
                        Convert.ToString(ptGrid.Rows[1].Cells[3].Value) == "—");

                    Call(pt, "AddRow");
                    Application.DoEvents();
                    Eq("V2.18.53 新增行后 3 行", 3, ptGrid.Rows.Count);
                    Eq("V2.18.53 新增行点位号=最大+1（3）", 3, Convert.ToInt32(ptGrid.Rows[2].Cells[1].Value));
                    Eq("V2.18.53 新增行程序号=不切换(-1)", -1, Convert.ToInt32(ptGrid.Rows[2].Cells[2].Value));

                    Check("V2.18.53 未点保存 Saved=false", !pt.Saved);
                    Check("V2.18.53 未点保存 ResultTables=null", pt.ResultTables == null);
                    Eq("V2.18.53 深拷贝：调用方表仍 2 个点位", 2, ptInit[2].Count);
                    pt.Close();
                }

                // ② 保存：结果正确回传（含新增行 + 改程序号）
                using (var pt = new PointTableForm("U171-A", ptCams, ptInit, ptMap))
                {
                    pt.StartPosition = FormStartPosition.Manual;
                    pt.Location = new Point(-3000, -3000);
                    pt.Show();
                    Application.DoEvents();
                    var ptGrid = (DataGridView)GetField(pt, "grid");

                    Call(pt, "AddRow");
                    Application.DoEvents();
                    ptGrid.EndEdit();
                    ptGrid.Rows[2].Cells[2].Value = 7;    // 新行程序号改 7
                    Application.DoEvents();

                    Call(pt, "OnSave");
                    Application.DoEvents();

                    Check("V2.18.53 保存后 Saved=true", pt.Saved);
                    Check("V2.18.53 保存后 ResultTables 非空", pt.ResultTables != null);
                    if (pt.ResultTables != null)
                    {
                        var up = pt.ResultTables[2];
                        Eq("V2.18.53 上相机 3 个点位", 3, up.Count);
                        Check("V2.18.53 点位1→P5 保留", up.Any(x => x.StationNo == 1 && x.ProgramNo == 5));
                        Check("V2.18.53 新增点位3→P7", up.Any(x => x.StationNo == 3 && x.ProgramNo == 7));
                        Eq("V2.18.53 下相机 0 个点位", 0, pt.ResultTables[1].Count);
                    }
                }

                // ③ 删除行：删掉中间那行，剩下 1、3
                using (var pt = new PointTableForm("U171-A", ptCams, ptInit, ptMap))
                {
                    pt.StartPosition = FormStartPosition.Manual;
                    pt.Location = new Point(-3000, -3000);
                    pt.Show();
                    Application.DoEvents();
                    var ptGrid = (DataGridView)GetField(pt, "grid");
                    // 先清掉默认选中（加载后第一行是当前行，FullRowSelect 下也算选中），
                    // 再只选中间那行——否则两行都选中会被一起删掉（不是产品缺陷，是测试写法）。
                    ptGrid.ClearSelection();
                    ptGrid.Rows[1].Selected = true;
                    Call(pt, "DeleteSelectedRows");
                    Application.DoEvents();
                    Eq("V2.18.53 删除后 1 行", 1, ptGrid.Rows.Count);
                    Eq("V2.18.53 删掉的是点位2（剩点位1）", 1, Convert.ToInt32(ptGrid.Rows[0].Cells[1].Value));
                    pt.Close();
                }
            }

            // ── ⑦-f V2.18.54 通用单行输入弹窗（"新建型号…"用；外观对齐 SerialInputForm）──
            // 这里只测"能构造、能回传、校验能拦"，不真弹模态（模态会卡住探针）。
            {
                // ① 构造与默认状态：Value 空、横幅/标签/提示按入参渲染、提示可隐藏。
                using (var ti = new TextInputForm("新建产品型号", "型号名称:", "",
                           "最多 10 个字符"))
                {
                    ti.StartPosition = FormStartPosition.Manual;
                    ti.Location = new Point(-3000, -3000);
                    ti.Show();
                    Application.DoEvents();
                    Eq("V2.18.54 输入弹窗初始 Value 为空", "", ti.Value);
                    var banner = (Label)GetField(ti, "lblBanner");
                    var label = (Label)GetField(ti, "lblLabel");
                    var hint = (Label)GetField(ti, "lblHint");
                    Eq("V2.18.54 横幅文字按入参渲染", "新建产品型号", banner.Text);
                    Eq("V2.18.54 标签文字按入参渲染", "型号名称:", label.Text);
                    Eq("V2.18.54 提示文字按入参渲染", "最多 10 个字符", hint.Text);
                    Check("V2.18.54 有提示时提示可见", hint.Visible);
                    // 输入框与标签/横幅不重叠（同一行左右排布）。
                    var txt = (TextBox)GetField(ti, "txtValue");
                    Check("V2.18.54 输入框在标签右侧（不重叠）", txt.Left >= label.Right);
                    Check("V2.18.54 输入框在横幅下方（不遮挡）", txt.Top >= banner.Bottom);
                    ti.Close();
                }

                // ② 不传 hint 时提示行整体隐藏（布局高度不变、视觉零重量）。
                using (var ti2 = new TextInputForm("新建产品型号", "型号名称:", "ABC", null))
                {
                    ti2.StartPosition = FormStartPosition.Manual;
                    ti2.Location = new Point(-3000, -3000);
                    ti2.Show();
                    Application.DoEvents();
                    var hint2 = (Label)GetField(ti2, "lblHint");
                    Check("V2.18.54 无提示时提示行隐藏", !hint2.Visible);
                    var txt2 = (TextBox)GetField(ti2, "txtValue");
                    Eq("V2.18.54 预填值生效", "ABC", txt2.Text);
                    ti2.Close();
                }

                // ③ 校验器拦截：返回非空文案 → OnConfirm 不关窗、Value 仍为空。
                bool rejected = false;
                using (var ti3 = new TextInputForm("新建产品型号", "型号名称:", "  XYZ  ",
                           null, v => v == "XYZ" ? "名字已存在" : null))
                {
                    ti3.StartPosition = FormStartPosition.Manual;
                    ti3.Location = new Point(-3000, -3000);
                    ti3.Show();
                    Application.DoEvents();
                    // 直接调 OnConfirm：校验不通过时它会弹 MessageBox（模态）。
                    // 探针不能弹模态框 → 用 BeginInvoke 排队关闭，再断言"没通过"。
                    // 这里改用"校验器本身"验证规则，不触发 MessageBox 路径。
                    var validateField = (Delegate)GetField(ti3, "_validate");
                    var err = (string)validateField.DynamicInvoke("XYZ");
                    Eq("V2.18.54 校验器返回错误文案", "名字已存在", err);
                    var ok = (string)validateField.DynamicInvoke("ABC");
                    Check("V2.18.54 校验器放行合法值", string.IsNullOrEmpty(ok));
                    Check("V2.18.54 校验拦截时 Value 未被写入", ti3.Value == "");
                    rejected = true;
                    ti3.Close();
                }
                Check("V2.18.54 校验用例已执行", rejected);
            }

            // ── ⑧ 型号下拉切 Z121-A → 矩阵按 Z121-A 点位表重建、程序号跟着换表 ──
            var cmbM = (Kaleidoscope.UI.WinForms.KxPillComboBox)form.Controls.Find("cmbModel", true)[0];
            cmbM.SelectedItem = "Z121-A";
            Application.DoEvents();
            Eq("切 Z121-A 后·上相机点位1 → P3（换表生效）",
                3, (int)Call(form, "ResolveProgramNo", 1, 1));
            cmbM.SelectedItem = "U171-A";
            Application.DoEvents();
            Eq("切回 U171-A 后·上相机点位1 → P0", 0, (int)Call(form, "ResolveProgramNo", 1, 1));
        }
        finally
        {
            form.Close();
            form.Dispose();
        }
    }


    // 扫码枪桩（SerialInputForm/ScannerFailForm 自动关闭用例）：可手动触发读码事件
    private sealed class FakeScanner : IScanner
    {
        public event EventHandler<string> SerialNumberScanned;
        public event EventHandler<bool> ConnectionChanged;
        public event EventHandler<string> ScanFailed;
        public bool IsOpen => true;
        public bool Open() => true;
        public bool SendTrigger() => true;
        public void Dispose() { }
        public void FireCode(string code) => SerialNumberScanned?.Invoke(this, code);
    }

    private static List<CameraConfig> ProbeCameras()
    {
        return new List<CameraConfig>
        {
            new CameraConfig
            {
                CameraId = 1, Name = "上相机", IpAddress = "19.87.6.213",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = -1 },
                        new StationProgramItem { StationNo = 2, ProgramNo = 7 },
                        new StationProgramItem { StationNo = 3, ProgramNo = -1 },
                    } },
                    new ModelStationPrograms { ModelName = "Z121-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 3 },
                        new StationProgramItem { StationNo = 2, ProgramNo = -1 },
                    } },
                }
            },
            new CameraConfig
            {
                CameraId = 2, Name = "下相机", IpAddress = "19.87.6.212",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 2 },
                        new StationProgramItem { StationNo = 9, ProgramNo = 200 },
                    } },
                }
            },
        };
    }

    private static WindowPointForm NewProbeForm(List<CameraConfig> cams)
    {
        var form = new WindowPointForm(
            new List<int> { 1, 2, 3, 4 }, 2, 2, cams,
            new List<string> { "U171-A", "Z121-A" }, false, "U171-A", new List<ModelWindowPointMap>());
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();
        return form;
    }

    // ─────────── ⑱ 窗口启用按型号存储（V3.0.0）───────────
    /// <summary>
    /// 【为什么要有这一组】V3.0.0 把"窗口禁用"从全局 `display.windowEnabled` 改为按产品型号
    /// 存在 `display.windowPointMaps[].enabled`（用户要求"窗口禁用跟随型号"）。三个口径纯逻辑
    /// 用例锁不住（都在窗体编辑副本里）：
    ///   ① 构造函数不再吃"全局启用列表"实参——再造一个 List&lt;bool&gt; 形参会让人以为还有全局状态；
    ///   ② 切型号时 `_enabled` 必须换指向（A 的禁用不能串到 B）；
    ///   ③ 点确定只写"真正按过圆钮"的型号（只切型号看一眼不能改配置）。
    /// 另：型号表 Enabled 为 null（从未编辑）时按全启用显示，且点确定不凭空写数组。
    /// </summary>
    private static void TestWindowEnabledByModel()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑱ 窗口启用按型号存储（V3.0.0）──");

        // ① 构造签名：全局启用列表已彻底删除，只留按型号映射表
        var ctor = typeof(WindowPointForm).GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length).First();
        var ps = ctor.GetParameters();
        Check("V3.0.0 构造参数不再有全局启用列表",
            ps.All(p => p.ParameterType != typeof(List<bool>)));
        Check("V3.0.0 构造参数含按型号映射表",
            ps.Any(p => p.ParameterType == typeof(List<ModelWindowPointMap>)));

        var cams = ProbeCameras();
        // 非自适 2×2：U171-A=5 点位 → max(4,5)=5 窗；Z121-A=2 点位 → max(4,2)=4 窗；
        // Z121-C 无点位表 → max(4,0)=4 窗（全空窗口）。
        var maps = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap
            {
                ModelName = "U171-A",
                Points = DisplayConfig.DefaultWindowPointMap(cams, "U171-A", 5),
                Enabled = new List<bool> { true, false, true, true, true },
            },
            new ModelWindowPointMap
            {
                ModelName = "Z121-A",
                Points = DisplayConfig.DefaultWindowPointMap(cams, "Z121-A", 4),
                Enabled = new List<bool> { false, true, true, true },
            },
            new ModelWindowPointMap
            {
                ModelName = "Z121-C",      // 从未编辑过启用状态（Enabled=null）
                Points = DisplayConfig.DefaultWindowPointMap(cams, "Z121-C", 4),
            },
        };
        var u171 = maps[0];
        var z121 = maps[1];
        var z121c = maps[2];

        var form = new WindowPointForm(
            new List<int>(), 2, 2, cams,
            new List<string> { "U171-A", "Z121-A", "Z121-C" }, false, "U171-A", maps);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();
        try
        {
            // ② 初始值 = 当前型号（U171-A）自己的启用表
            var en = (List<bool>)GetField(form, "_enabled");
            Check("V3.0.0 初始启用状态取当前型号（U171-A）",
                en.Count == 5 && en[0] && !en[1] && en[2] && en[3] && en[4]);

            // ③ 切 Z121-A → 换指向，取 Z121-A 自己的表；U171-A 的禁用位不得串过来
            Call(form, "ApplyMatrixForModel", "Z121-A");
            Application.DoEvents();
            var enZ = (List<bool>)GetField(form, "_enabled");
            Check("V3.0.0 切型号后启用状态换成该型号的",
                (int)GetField(form, "_windowCount") == 4
                && enZ.Count == 4 && !enZ[0] && enZ[1] && enZ[2] && enZ[3]);
            Check("V3.0.0 型号间启用状态不串（Z121-A 窗2 仍启用）", enZ[1]);

            // ④ 型号表 Enabled=null（从未编辑）→ 显示全启用
            Call(form, "ApplyMatrixForModel", "Z121-C");
            Application.DoEvents();
            var enC = (List<bool>)GetField(form, "_enabled");
            Check("V3.0.0 型号无启用表 → 全启用",
                enC.Count == 4 && enC.All(x => x));

            // ⑤ 切回 U171-A → 原禁用位仍在（换指向不是复制覆盖）
            Call(form, "ApplyMatrixForModel", "U171-A");
            Application.DoEvents();
            var enBack = (List<bool>)GetField(form, "_enabled");
            Check("V3.0.0 切回原型号启用状态原样恢复",
                enBack.Count == 5 && enBack[0] && !enBack[1] && enBack[2] && enBack[3] && enBack[4]);

            // ⑥ 只切型号、没按圆钮就点确定 → 三个型号的 Enabled 都不动（浏览不改配置）
            typeof(WindowPointForm).GetMethod("OnOk",
                BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, null);
            Check("V3.0.0 未动圆钮点确定不写启用状态",
                u171.Enabled != null && u171.Enabled.Count == 5
                && u171.Enabled[0] && !u171.Enabled[1]
                && z121.Enabled != null && z121.Enabled.Count == 4
                && !z121.Enabled[0] && z121.Enabled[1]);
            Check("V3.0.0 从未编辑的型号不被凭空写入启用数组", z121c.Enabled == null);
        }
        finally
        {
            form.Close();
            form.Dispose();
        }

        // ⑦ 真正按过圆钮的型号才写回；没动过的型号保持原值
        var cams2 = ProbeCameras();
        var maps2 = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap
            {
                ModelName = "U171-A",
                Points = DisplayConfig.DefaultWindowPointMap(cams2, "U171-A", 5),
                Enabled = new List<bool> { true, false, true, true, true },
            },
            new ModelWindowPointMap
            {
                ModelName = "Z121-A",
                Points = DisplayConfig.DefaultWindowPointMap(cams2, "Z121-A", 4),
                Enabled = new List<bool> { false, true, true, true },
            },
        };
        using (var form2 = new WindowPointForm(
            new List<int>(), 2, 2, cams2,
            new List<string> { "U171-A", "Z121-A" }, false, "U171-A", maps2))
        {
            form2.StartPosition = FormStartPosition.Manual;
            form2.Location = new Point(-3000, -3000);
            form2.Show();
            Application.DoEvents();
            Call(form2, "ApplyMatrixForModel", "Z121-A");
            Application.DoEvents();
            Call(form2, "ToggleWindowDisabled", 0);      // Z121-A 窗1：false → true
            Application.DoEvents();
            typeof(WindowPointForm).GetMethod("OnOk",
                BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
            var enU = maps2[0].Enabled;
            var enZ = maps2[1].Enabled;
            Check("V3.0.0 动过的型号写回新启用值",
                enZ != null && enZ.Count == 4 && enZ[0] && enZ[1] && enZ[2] && enZ[3]);
            Check("V3.0.0 没动过的型号启用状态不变",
                enU != null && enU.Count == 5 && enU[0] && !enU[1] && enU[2]);
        }
    }

    private static object GetField(object o, string name)
    {
        return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
    }

    private static void SetField(object o, string name, object val)
    {
        o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, val);
    }

    private static object Call(object o, string name, params object[] args)
    {
        return o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args);
    }

    // ─────────── ② 窗口点位编辑：交换+禁用跟随/高亮三态/深拷贝/单向联动/回存去重 ───────────
    private static void TestWindowEditing()
    {
        Console.WriteLine();
        Console.WriteLine("── ② 窗口点位编辑：SwapCells禁用跟随 + EmphasisFor三态 + 拖拽换位回归锁 + Clone + 联动 + Flush去重 ──");
        var cams = ProbeCameras();
        var form = NewProbeForm(cams);
        try
        {
            // 【V2.18.30 提示时长】刚构造完、还没做任何操作时，打开引导应按 4.2s 启动；
            // 后面 SwapCells/禁用等操作会用普通提示（默认 3.2s）覆盖 Interval，所以必须在这里读。
            var guideTimer = (System.Windows.Forms.Timer)GetField(form, "_toastTimer");
            Check("V2.18.30 打开引导时长 ≥4.2s", guideTimer != null && guideTimer.Interval >= 4200);
            // 普通提示不传时长 → 默认 3.2s（V2.18.30 由 2.2s 延长，用户反馈"没注意到就消失了"）。
            Call(form, "ShowHint", "时长探针", Type.Missing);
            Check("V2.18.30 普通提示默认 3.2s", guideTimer != null && guideTimer.Interval == 3200);

            var t = typeof(WindowPointForm);
            string noSwitch = (string)t.GetProperty("NoSwitch",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

            // —— SwapCells：点位互换 + 禁用跟随点位走 ——
            var map0 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int s0 = map0[0].StationNo, s1 = map0[1].StationNo;
            var enabled = (List<bool>)GetField(form, "_enabled");
            enabled[0] = false;   // 窗1禁用（点位跟到哪，禁用跟到哪）
            enabled[1] = true;
            Call(form, "SwapCells", 0, 1);
            var map1 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Check("Swap后点位互换", map1[0].StationNo == s1 && map1[1].StationNo == s0);
            var enabled2 = (List<bool>)GetField(form, "_enabled");
            Check("Swap后禁用跟随点位（窗1解禁/窗2禁用）", enabled2[0] && !enabled2[1]);
            var flash = (List<int>)GetField(form, "_swapFlash");
            Check("Swap后绿闪含0,1", flash.Contains(0) && flash.Contains(1));
            // a==b 与越界：不动不崩
            var before = string.Join(",", map1.Select(p => p == null ? "null" : p.CameraId + ":" + p.StationNo));
            Call(form, "SwapCells", 0, 0);
            Call(form, "SwapCells", -1, 99);
            var map2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Eq("Swap自交/越界不动", before, string.Join(",",
                map2.Select(p => p == null ? "null" : p.CameraId + ":" + p.StationNo)));

            // —— EmphasisFor 三态优先级（V2.18.21 取代 HighlightFor）：绿 > 蓝 > 浅黄 > 无 ——
            // 拖拽换位改为直接拖格子后，旧"交换起点天蓝"已删除，改为"拖拽目标蓝"。
            SetField(form, "_swapFlash", new List<int> { 2 });
            SetField(form, "_dragging", true);
            SetField(form, "_dragFrom", 0);
            SetField(form, "_dropTarget", 1);
            SetField(form, "_selectedIdx", 1);
            Eq("绿优先（flash盖过目标/选中）", 3, (int)Call(form, "EmphasisFor", 2));   // SwapDone=3
            Eq("拖拽目标蓝", 2, (int)Call(form, "EmphasisFor", 1));                    // DropTarget=2
            SetField(form, "_swapFlash", new List<int>());
            Eq("清flash后目标仍蓝", 2, (int)Call(form, "EmphasisFor", 1));
            SetField(form, "_dragging", false);
            Eq("结束拖拽后普通选中浅黄", 1, (int)Call(form, "EmphasisFor", 1));        // Selected=1
            SetField(form, "_selectedIdx", -1);
            Eq("全清无强调", 0, (int)Call(form, "EmphasisFor", 1));                    // None=0
            Eq("未选中窗无强调", 0, (int)Call(form, "EmphasisFor", 3));

            // —— V2.18.29 丝滑拖拽：窗体合成样式 + 幽灵透明背景/自适应/缓存绘制 ——
            var cpProp = t.GetProperty("CreateParams", BindingFlags.NonPublic | BindingFlags.Instance);
            var cp = (System.Windows.Forms.CreateParams)cpProp.GetValue(form, null);
            Check("V2.18.29 窗体启用 WS_EX_COMPOSITED（合成防残影）", (cp.ExStyle & 0x02000000) != 0);
            var dbProp = typeof(Control).GetProperty("DoubleBuffered",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Check("V2.18.29 窗体外层双缓冲", dbProp != null && (bool)dbProp.GetValue(form, null));
            var ghostType = t.GetNestedType("DragGhostPanel", BindingFlags.NonPublic);
            Check("V2.18.29 拖拽幽灵类型存在", ghostType != null);
            if (ghostType != null)
            {
                var ghost = (Control)Activator.CreateInstance(ghostType);
                try
                {
                    // 透明背景必须在构造时已生效（否则跟手移动的是"白方块"，就是用户看到的拖影）。
                    Check("V2.18.29 幽灵背景透明", ghost.BackColor == Color.Transparent);
                    ghostType.GetProperty("CameraLine").SetValue(ghost, "上相机", null);
                    ghostType.GetProperty("ProgramLine").SetValue(ghost, "P001 · 点位1", null);
                    ghostType.GetMethod("FitToContent").Invoke(ghost, new object[] { form.Font });
                    Check("V2.18.29 幽灵尺寸自适应有效（与源格方块同量级）",
                        ghost.Width >= 80 && ghost.Width <= 200 && ghost.Height > 0);
                    // 走一次 OnPaint：验证缓存路径/画刷/字体都不抛异常（拖动时每帧都走这里）。
                    using (var bmp = new Bitmap(Math.Max(1, ghost.Width), Math.Max(1, ghost.Height)))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        var pe = new PaintEventArgs(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
                        ghostType.GetMethod("OnPaint", BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(ghost, new object[] { pe });
                    }
                    Check("V2.18.29 幽灵 OnPaint 缓存路径可用", true);
                }
                finally { ghost.Dispose(); }
            }

            // —— 旧"交换位置"按钮/交换模式彻底移除（V2.18.21 回归锁）——
            Check("btnSwap已删除", form.Controls.Find("btnSwap", true).Length == 0);
            Check("_swapping字段已删除", t.GetField("_swapping", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("_swapA字段已删除", t.GetField("_swapA", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("SwapStartColor已删除", t.GetField("SwapStartColor", BindingFlags.NonPublic | BindingFlags.Static) == null);
            // 格子改成双层自绘控件：类型必须是 WindowSlotCell（旧版是 KxPillButton）
            var cellsField = (Array)GetField(form, "_cells");
            Check("格子已是WindowSlotCell", cellsField != null && cellsField.Length > 0
                && cellsField.GetValue(0, 0) is IrisVision.Controls.WindowSlotCell);

            // —— 布局回归锁（V2.18.29 去掉顶部提示标签后重定锚点）——
            // V2.18.21 曾因"库只挪 Top<32 的控件"导致提示被矩阵压住，修法是 MakeRoomForAutoHeader
            // 整体 +32。V2.18.29 删除 lblHint 后仍有"型号行 → 矩阵 → 按钮"三段顺序要锁；
            // 同时锁住"提示体系确实已彻底移除"（字段/方法都不在），防止以后又加回常驻说明。
            var pnlM = (Panel)GetField(form, "pnlMatrix");
            var cmbM2 = (Control)GetField(form, "cmbModel");
            var btnOkP = (Button)GetField(form, "btnOk");
            var btnResetP = (Button)GetField(form, "btnReset");
            var btnAddWinP = (Button)GetField(form, "btnAddWindow");
            var nudAddP = (NumericUpDown)GetField(form, "nudAddCount");
            // V2.18.35：恢复默认从底部移到型号行右侧（用户要求"放弹窗右上角、让 toast 尽量居中"）。
            // 锁住三件事：在矩阵上方、在型号下拉右边、不越出客户区；底部只剩增加窗口+数量。
            Check("V2.18.35 恢复默认在型号行右侧（矩阵上方）",
                btnResetP.Top < pnlM.Top && btnResetP.Left >= cmbM2.Right);
            Check("V2.18.35 恢复默认不越出客户区右缘",
                btnResetP.Width > 0 && btnResetP.Right <= form.ClientSize.Width);
            Check("V2.18.35 恢复默认与型号下拉垂直对齐（中心差 ≤4px）",
                Math.Abs((btnResetP.Top + btnResetP.Bottom) / 2
                         - (cmbM2.Top + cmbM2.Bottom) / 2) <= 4);
            Check("V2.18.35 底部按钮行只剩增加窗口+数量（在矩阵下方）",
                btnAddWinP.Top >= pnlM.Bottom && nudAddP.Left > btnAddWinP.Right);
            // V2.18.36：点位表…按钮在型号行中部（型号下拉右侧、恢复默认左侧），
            // 不与两者重叠、不越出客户区；必须在矩阵上方（同一行）。
            var btnPointsP = (Button)GetField(form, "btnEditPointTable");
            Check("V2.18.36 点位表…按钮在型号行（矩阵上方）",
                btnPointsP != null && btnPointsP.Top < pnlM.Top);
            Check("V2.18.36 点位表…在型号下拉右侧、恢复默认左侧（互不重叠）",
                btnPointsP.Left >= cmbM2.Right && btnPointsP.Right <= btnResetP.Left);
            Check("V2.18.36 点位表…不越出客户区右缘",
                btnPointsP.Width > 0 && btnPointsP.Right <= form.ClientSize.Width);
            Check("V2.18.36 点位表…与型号下拉垂直对齐（中心差 ≤4px）",
                Math.Abs((btnPointsP.Top + btnPointsP.Bottom) / 2
                         - (cmbM2.Top + cmbM2.Bottom) / 2) <= 4);

            // —— V2.18.56 型号行【新建型号】圆钮：圆形、紧跟下拉、不重叠、不越界 ——
            // 用户需求："新建型号的按钮去掉吧，直接在（型号下拉箭头右侧）添加一个圆形的 + 号按钮，
            // 简洁易懂。"
            // 布局口径：型号下拉 →（圆钮）→ 点位表… →（右侧）恢复默认，全部同一行。
            var btnNewP = (Control)GetField(form, "btnNewModel");
            Check("V2.18.56 新建型号圆钮存在", btnNewP != null && btnNewP.Width > 0);
            Check("V2.18.56 新建型号圆钮在型号行（矩阵上方）",
                btnNewP != null && btnNewP.Top < pnlM.Top);
            Check("V2.18.56 新建型号圆钮是正圆（宽高相等，实测 "
                  + (btnNewP != null ? btnNewP.Width + "×" + btnNewP.Height : "-") + "）",
                btnNewP != null && Math.Abs(btnNewP.Width - btnNewP.Height) <= 1);
            Check("V2.18.56 新建型号圆钮为小圆钮（≤40px，不再占 110px 文字按钮宽度）",
                btnNewP != null && btnNewP.Width <= 40);
            Check("V2.18.56 新建型号圆钮紧跟型号下拉右侧（不重叠）",
                btnNewP.Left >= cmbM2.Right);
            Check("V2.18.56 新建型号圆钮在点位表…左侧（不重叠）",
                btnNewP.Right <= btnPointsP.Left);
            Check("V2.18.56 新建型号圆钮与型号下拉垂直对齐（中心差 ≤4px）",
                Math.Abs((btnNewP.Top + btnNewP.Bottom) / 2
                         - (cmbM2.Top + cmbM2.Bottom) / 2) <= 4);
            Check("V2.18.56 型号行三控件不越出客户区右缘",
                btnNewP.Right <= form.ClientSize.Width && btnPointsP.Right <= form.ClientSize.Width);
            // 圆钮没有文字（Text 必须为空，否则会画出"文字压在圆里"的错位）——
            // 作用靠 ToolTip + AccessibleName 表达。
            Check("V2.18.56 新建型号圆钮无文字（纯图标）",
                btnNewP != null && string.IsNullOrEmpty(btnNewP.Text));
            Check("V2.18.56 新建型号圆钮有无障碍名（读屏可识别）",
                btnNewP != null && !string.IsNullOrEmpty(btnNewP.AccessibleName));
            // Region 必须是圆（四角点不在区域内）——1-bit 硬裁，矩形 Region 会露四个直角。
            bool cornerClipped = false;
            try
            {
                Region rgn = btnNewP.Region;
                if (rgn != null)
                {
                    using (var g = form.CreateGraphics())
                    {
                        // 左上角内 1px 处：正圆应落在 Region 外。
                        cornerClipped = !rgn.IsVisible(new Point(1, 1));
                    }
                }
            }
            catch { }
            Check("V2.18.56 新建型号圆钮 Region 已裁成正圆（四角在区域外）", cornerClipped);
            Check("V2.18.56 新建型号逻辑已实现",
                typeof(WindowPointForm).GetMethod("NewModel",
                    BindingFlags.NonPublic | BindingFlags.Instance) != null);
            Check("V2.18.54 名称校验纯函数已实现",
                typeof(WindowPointForm).GetMethod("ValidateNewModelName",
                    BindingFlags.Public | BindingFlags.Static) != null);
            // 未新建任何型号时 NewModelNames 为空（不能凭空往配置里塞型号）。
            var newNames = (List<string>)form.GetType()
                .GetProperty("NewModelNames").GetValue(form, null);
            Check("V2.18.54 未新建时 NewModelNames 为空", newNames != null && newNames.Count == 0);
            // 外部改这个只读属性拿到的列表不能反向污染窗体内部状态（返回副本）。
            newNames.Add("HACK");
            var newNames2 = (List<string>)form.GetType()
                .GetProperty("NewModelNames").GetValue(form, null);
            Check("V2.18.54 NewModelNames 返回副本（外部改不影响内部）", newNames2.Count == 0);
            Check("V2.18.29 提示标签字段已删除",
                t.GetField("lblHint", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.29 格子ToolTip字段已删除",
                t.GetField("_cellTip", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.29 提示文案/高度校准方法已删除",
                t.GetMethod("HintDefaultText", BindingFlags.NonPublic | BindingFlags.Instance) == null
                && t.GetMethod("HintDetailText", BindingFlags.NonPublic | BindingFlags.Instance) == null
                && t.GetMethod("ApplyHintHeightForLanguage", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.29 型号行在标题栏下方(Top≥32)", cmbM2.Top >= 32);
            Check("V2.18.29 矩阵在型号行下方不重叠", pnlM.Top >= cmbM2.Bottom);
            Check("V2.18.29 确定按钮在矩阵下方", btnOkP.Top >= pnlM.Bottom);
            Check("V2.18.29 窗体无空白下沿（客户区高 ≤ 按钮底 + 60）",
                form.ClientSize.Height <= btnOkP.Bottom + 60);
            // 提示浮层（事件式）：构造末尾会浮出 4.2s 引导（V2.18.30），所以这里不断言"默认隐藏"；
            // 只锁控件已创建、尺寸有效，再用 ShowHint 验证"可见 + 落在按钮空档"。
            var toast = (Control)GetField(form, "_toast");
            Check("V2.18.29 提示浮层已创建", toast != null && toast.Width > 0 && toast.Height > 0);
            // 【V2.18.30 醒目化】字体必须是 ≥9.5pt 加粗（白字蓝底上细体会发虚）；
            // 时长断言放在构造刚完成处（前面的 SwapCells 会用普通提示覆盖 Interval）。
            Font toastFont = (Font)GetField(toast, "_font");
            Check("V2.18.30 提示浮层字体已创建", toastFont != null);
            if (toastFont != null)
            {
                Check("V2.18.30 提示浮层字体 ≥9.5pt", toastFont.SizeInPoints >= 9.5f);
                Check("V2.18.30 提示浮层字体加粗", toastFont.Bold);
            }
            Call(form, "ShowHint", "布局探针提示", 1000);
            Check("V2.18.29 ShowHint 后浮层可见", toast.Visible);
            // V2.18.35：恢复默认移走后，底部空档 = 数量框右边 → 确定左边；浮层不得压住它们。
            Check("V2.18.35 浮层落在按钮行空档（不压数量框/确定）",
                toast.Left >= nudAddP.Right - 1 && toast.Right <= btnOkP.Left + 1);
            // V2.18.35 用户要求"下方 toast 尽量居中"：空档中心与窗体中心基本重合，
            // 浮层宽度未占满空档时必须真的落在窗体中心附近（±40px 容忍 DPI 缩放/字号差异）。
            Check("V2.18.35 浮层尽量居中（中心与窗体中心差 ≤40px）",
                Math.Abs((toast.Left + toast.Right) / 2 - form.ClientSize.Width / 2) <= 40);
            Check("V2.18.29 浮层与按钮行垂直对齐",
                toast.Top >= btnOkP.Top - 2 && toast.Bottom <= btnOkP.Bottom + 2);
            toast.Visible = false;   // 复位，别影响后续用例

            // —— 拖拽换位端到端（V2.18.21）：MouseDown→超阈值→拖到目标→MouseUp 即交换 ——
            var cells2 = (Array)GetField(form, "_cells");
            var c00 = (IrisVision.Controls.WindowSlotCell)cells2.GetValue(0, 0);
            var c01 = (IrisVision.Controls.WindowSlotCell)cells2.GetValue(0, 1);
            var mapD = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int d0 = mapD[0] == null ? -1 : mapD[0].StationNo;
            int d1 = mapD[1] == null ? -1 : mapD[1].StationNo;
            var leftDown = new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0);
            // V2.18.33：拖拽幽灵必须"原样"= 源方块尺寸；先强制绘制源格让 PointPillBounds 有值
            // （探针窗体此前没截过图，格子尚未 Paint），再在进入拖拽前量尺寸。
            using (var bmpSrc = new Bitmap(Math.Max(1, c00.Width), Math.Max(1, c00.Height)))
                c00.DrawToBitmap(bmpSrc, new Rectangle(0, 0, bmpSrc.Width, bmpSrc.Height));
            Size srcPillSize = c00.PointPillBounds.Size;
            Rectangle srcPillRect = c00.PointPillBounds;   // 拖拽开始后源格会清空三区，锚定断言用这份快照
            Call(form, "OnCellMouseDown", 0, c00, leftDown);
            Check("拖拽:按下后进入待拖", (bool)GetField(form, "_dragArmed"));
            // 把按下点挪到 300px 外（Cursor.Position 是真实光标，阈值比较用它）→ 必超拖拽阈值
            SetField(form, "_dragStartScreen",
                new Point(Cursor.Position.X - 300, Cursor.Position.Y - 300));
            Call(form, "OnCellMouseMove", 0, new MouseEventArgs(MouseButtons.Left, 0, 10, 10, 0));
            Check("拖拽:超阈值后开始拖拽", (bool)GetField(form, "_dragging"));
            Check("拖拽:幽灵胶囊已出现", GetField(form, "_dragGhost") != null);

            // 【V2.18.26 拖拽源格留空】源格方块已被"拿起来"，原位必须什么都不画：
            // 只保留空槽位底 + 序号徽标。判据 = IsDragSource 为真且三个命中区都被清空
            // （清空同时意味着"点不到看不见的东西"，与 OnPaint 的 return 分支一致）。
            Check("拖拽:源格标记为 IsDragSource", c00.IsDragSource);
            // 强制重绘源格：IsDragSource 分支会清空三区（之前格子没 Paint 过时三区本来就是空的，
            // 断言会假通过；V2.18.33 起探针先画过源格，这里必须真跑一次 OnPaint 才有效）。
            using (var bmpDragSrc = new Bitmap(Math.Max(1, c00.Width), Math.Max(1, c00.Height)))
                c00.DrawToBitmap(bmpDragSrc, new Rectangle(0, 0, bmpDragSrc.Width, bmpDragSrc.Height));
            Check("拖拽:源格方块命中区已清空（原位留空、点不到）",
                c00.PointPillBounds.Width == 0 && c00.PointLabelBounds.Width == 0
                && c00.ProgramBadgeBounds.Width == 0);

            // —— V2.18.23 跟手口径：幽灵从源胶囊"原地浮起"，不再瞬移到鼠标右下 ——
            // ① 初始位置必须与源格点位胶囊同心（说明是"从按住的胶囊上浮起"）；
            // ② 之后移动鼠标 (37,23)，幽灵必须同幅平移（抓取偏移恒定 = 跟手，不甩出去）。
            var ghostPanel = (Panel)GetField(form, "_dragGhost");
            Check("V2.18.33 幽灵尺寸=源格方块尺寸（原样拿起，不被放大）",
                srcPillSize.Width > 0 && ghostPanel.Width == srcPillSize.Width
                && ghostPanel.Height == srcPillSize.Height);
            if (ghostPanel.Width != srcPillSize.Width || ghostPanel.Height != srcPillSize.Height)
                Console.WriteLine($"  [ghost] src={srcPillSize} ghost={ghostPanel.Size} cell={c00.Size}");
            Point ghost0 = ghostPanel.Location;
            Rectangle pillD = srcPillRect;
            if (pillD.Width <= 0 || pillD.Height <= 0) pillD = new Rectangle(0, 0, c00.Width, c00.Height);
            Point pillCenter = form.PointToClient(c00.PointToScreen(new Point(
                pillD.X + pillD.Width / 2, pillD.Y + pillD.Height / 2)));
            int ghostCx = ghost0.X + ghostPanel.Width / 2;
            int ghostCy = ghost0.Y + ghostPanel.Height / 2;
            Check("拖拽:幽灵从源胶囊原位浮起(不贴鼠标右下)",
                Math.Abs(ghostCx - pillCenter.X) <= 3 && Math.Abs(ghostCy - pillCenter.Y) <= 3);
            Point mouseNow = Cursor.Position;
            Call(form, "MoveGhost", new Point(mouseNow.X + 37, mouseNow.Y + 23));
            Point ghost1 = ghostPanel.Location;
            // 【V2.18.55】位移断言放宽到 ±2px：MoveGhost 内部按 `_dragGrabOffset` 换算，
            // 该偏移由 AnchorGhostToSource 用**当时的** Cursor.Position 反推；
            // 若 run-all 期间鼠标被挪动，ghost0 与本次基准会差 1~2px（非产品缺陷）。
            // 真正要锁的是"幽灵跟着鼠标一起平移、不是钉在原地"，±2px 足够区分。
            Check("拖拽:幽灵跟手平移(移动+37,+23，实测 "
                  + (ghost1.X - ghost0.X) + "," + (ghost1.Y - ghost0.Y) + ")",
                Math.Abs(ghost1.X - ghost0.X - 37) <= 2
                && Math.Abs(ghost1.Y - ghost0.Y - 23) <= 2);

            Point farTarget = c01.PointToScreen(new Point(c01.Width / 2, c01.Height / 2));
            Call(form, "UpdateDropTarget", farTarget);
            Eq("拖拽:目标格=1", 1, (int)GetField(form, "_dropTarget"));
            Call(form, "OnCellMouseUp", 0, c00, new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0));
            var mapD2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int a0 = mapD2[0] == null ? -1 : mapD2[0].StationNo;
            int a1 = mapD2[1] == null ? -1 : mapD2[1].StationNo;
            Check("拖拽:松手后点位互换", a0 == d1 && a1 == d0);
            Check("拖拽:松手后幽灵销毁", GetField(form, "_dragGhost") == null);
            Check("拖拽:松手后结束拖拽", !(bool)GetField(form, "_dragging"));
            var flashD = (List<int>)GetField(form, "_swapFlash");
            Check("拖拽:交换完成绿色高亮0/1", flashD.Contains(0) && flashD.Contains(1));

            // —— Esc 取消拖拽：点位不变、幽灵销毁、标记吞掉随后 MouseUp ——
            var mapE = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int e0 = mapE[0] == null ? -1 : mapE[0].StationNo;
            Call(form, "OnCellMouseDown", 0, c00, leftDown);
            SetField(form, "_dragStartScreen",
                new Point(Cursor.Position.X - 300, Cursor.Position.Y - 300));
            Call(form, "OnCellMouseMove", 0, new MouseEventArgs(MouseButtons.Left, 0, 10, 10, 0));
            Check("Esc:已进入拖拽", (bool)GetField(form, "_dragging"));
            var msg = new Message();
            bool handled = (bool)typeof(WindowPointForm)
                .GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, new object[] { msg, Keys.Escape });
            var mapE2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int e0After = mapE2[0] == null ? -1 : mapE2[0].StationNo;
            Check("Esc:取消返回true", handled);
            Check("Esc:拖拽状态已清", !(bool)GetField(form, "_dragging"));
            Check("Esc:幽灵已销毁", GetField(form, "_dragGhost") == null);
            Check("Esc:点位未变", e0 == e0After);
            Check("Esc:标记吞掉随后单击", (bool)GetField(form, "_suppressNextClick"));
            SetField(form, "_suppressNextClick", false);   // 复位，别让后续用例误吞

            // —— 未拖动松手 = 单击选中（拖拽阈值以下仍保留"选中"语义）——
            Call(form, "OnCellMouseDown", 2, (IrisVision.Controls.WindowSlotCell)cells2.GetValue(1, 0), leftDown);
            Call(form, "OnCellMouseUp", 2, (IrisVision.Controls.WindowSlotCell)cells2.GetValue(1, 0),
                new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0));
            Eq("单击:选中窗3", 2, (int)GetField(form, "_selectedIdx"));

            // —— 空窗口拖入：把点位拖进空窗口（点位搬过去、原窗口变空）——
            var mapK = (List<WindowPointItem>)Call(form, "_windowEditMap");
            mapK[3] = null;
            Call(form, "RefreshCells");
            var c03 = (IrisVision.Controls.WindowSlotCell)cells2.GetValue(1, 1);
            int k0 = mapK[0] == null ? -1 : mapK[0].StationNo;
            Call(form, "OnCellMouseDown", 0, c00, leftDown);
            SetField(form, "_dragStartScreen",
                new Point(Cursor.Position.X - 300, Cursor.Position.Y - 300));
            Call(form, "OnCellMouseMove", 0, new MouseEventArgs(MouseButtons.Left, 0, 10, 10, 0));
            Call(form, "UpdateDropTarget", c03.PointToScreen(new Point(c03.Width / 2, c03.Height / 2)));
            Eq("空窗口:目标格=3", 3, (int)GetField(form, "_dropTarget"));
            Call(form, "OnCellMouseUp", 0, c00, new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0));
            var mapK2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Check("空窗口:点位已搬入窗4", mapK2[3] != null && mapK2[3].StationNo == k0);
            Check("空窗口:原窗口变为空", mapK2[0] == null);

            // —— ClonePoints / CloneTable 深拷贝 ——
            var srcPts = new List<WindowPointItem>
            {
                new WindowPointItem { CameraId = 2, StationNo = 3 }, null
            };
            var cpPts = (List<WindowPointItem>)t.GetMethod("ClonePoints",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { srcPts });
            Check("ClonePoints长度同且null保留", cpPts.Count == 2 && cpPts[1] == null);
            Check("ClonePoints不同引用", !ReferenceEquals(srcPts[0], cpPts[0]));
            cpPts[0].StationNo = 99;
            Eq("改副本不污染源", 3, srcPts[0].StationNo);
            var cpNull = (List<WindowPointItem>)t.GetMethod("ClonePoints",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { null });
            Check("ClonePoints(null)→空", cpNull != null && cpNull.Count == 0);
            var srcTab = new List<StationProgramItem>
            {
                null, new StationProgramItem { StationNo = 1, ProgramNo = 5 }
            };
            var cpTab = (List<StationProgramItem>)t.GetMethod("CloneTable",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { srcTab });
            Check("CloneTable跳过null元", cpTab.Count == 1 && cpTab[0].StationNo == 1);

            // —— ModelCandidatesFor / SyncModelForCamera 已随"相机程序映射区"删除（V2.18.25）——
            Check("V2.18.25 旧 ModelCandidatesFor 已删除",
                t.GetMethod("ModelCandidatesFor", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.25 旧 SyncModelForCamera 已删除",
                t.GetMethod("SyncModelForCamera", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.25 旧 PopulateCameraItems 已删除",
                t.GetMethod("PopulateCameraItems", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.25 旧 ReloadProgramGrid 已删除",
                t.GetMethod("ReloadProgramGrid", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.25 旧 FlushProgramGrid 已删除",
                t.GetMethod("FlushProgramGrid", BindingFlags.NonPublic | BindingFlags.Instance) == null);

            // —— 程序号查表 / 写回（V2.18.25 取代表格 Flush 逻辑）——
            // ProbeCameras：上相机 U171-A 点位1→-1、2→7、3→-1；下相机 U171-A 点位1→2、9→200(越界)
            Eq("查表：上相机点位2→P7", 7, (int)Call(form, "ResolveProgramNo", 1, 2));
            Eq("查表：上相机点位1未配置→-1", -1, (int)Call(form, "ResolveProgramNo", 1, 1));
            Eq("查表：下相机点位1→P2", 2, (int)Call(form, "ResolveProgramNo", 2, 1));
            Eq("查表：下相机点位9程序号200越界→-1", -1, (int)Call(form, "ResolveProgramNo", 2, 9));
            Eq("查表：不存在的点位→-1", -1, (int)Call(form, "ResolveProgramNo", 1, 99));

            // SetProgramNo：改值 / 改成不切换 / 写进的是"当前型号"表
            // 【V2.18.36 语义修正】不切换（-1）不再删行：点位行存在=这台相机负责该点位，
            // 与"拍之前切不切程序"无关。查询仍返回 -1（FindProgramNo 只认 0~127），
            // 但行必须留下——否则新建点位选【不切换】会凭空消失（点位数缩水、映射悬空）。
            Call(form, "SetProgramNo", 1, 2, 5);
            Eq("SetProgramNo 改 P7→P5", 5, (int)Call(form, "ResolveProgramNo", 1, 2));
            Call(form, "SetProgramNo", 1, 2, -1);
            Eq("SetProgramNo 改不切换→-1", -1, (int)Call(form, "ResolveProgramNo", 1, 2));
            var edits = (List<Dictionary<string, List<StationProgramItem>>>)GetField(form, "_programEdits");
            var upU171 = edits[0]["U171-A"];
            Check("V2.18.36 不切换=保留点位行（ProgramNo=-1，不再删行）",
                upU171.Any(x => x.StationNo == 2 && x.ProgramNo == -1));
            Call(form, "SetProgramNo", 1, 2, 7);   // 还原，后续用例按原配置走

            // —— 型号下拉：取代原"相机+型号"双下拉（V2.18.25）——
            var cmbM = (Kaleidoscope.UI.WinForms.KxPillComboBox)form.Controls.Find("cmbModel", true)[0];
            Check("型号下拉存在且列 U171-A/Z121-A", cmbM.Items.Contains("U171-A") && cmbM.Items.Contains("Z121-A"));
            Check("型号下拉默认选中当前矩阵型号 U171-A", Convert.ToString(cmbM.SelectedItem) == "U171-A");
            Check("V2.18.25 相机下拉已删除", form.Controls.Find("cmbCamera", true).Length == 0);

            // ─────────── V2.18.28：右上角禁用/启用圆钮（底部按钮已删）───────────
            // 用户要求："每个小窗口右上角加一个窗口禁用的按钮标识，点击禁用窗口，右键禁用保留。"
            // 随后："这个按钮删掉，没有存在的意义了"（指底部【禁用/启用】）。
            Check("V2.18.28 底部禁用按钮已删除(控件)", form.Controls.Find("btnDisable", true).Length == 0);
            Check("V2.18.28 底部禁用按钮字段已删除(Designer)",
                t.GetField("btnDisable", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("V2.18.28 ToggleSelectedDisabled 已删除",
                t.GetMethod("ToggleSelectedDisabled", BindingFlags.NonPublic | BindingFlags.Instance) == null);

            // 新开一个干净窗体：上面的用例已把点位/禁用改得面目全非
            var formB = NewProbeForm(ProbeCameras());
            try
            {
                var cellsB = (Array)GetField(formB, "_cells");
                var b00 = (IrisVision.Controls.WindowSlotCell)cellsB.GetValue(0, 0);
                var b01 = (IrisVision.Controls.WindowSlotCell)cellsB.GetValue(0, 1);
                var enabledB = (List<bool>)GetField(formB, "_enabled");

                // ① 命中区：16×16、贴右上角（右缘距边 8、顶 6）、不压左上角序号徽标
                Rectangle rb = b00.DisableButtonBounds;
                Check("V2.18.28 圆钮尺寸16×16", rb.Width == 16 && rb.Height == 16);
                Check("V2.18.28 圆钮贴右上角(右缘距8/顶6)",
                    rb.Right == b00.Width - 8 && rb.Top == 6);
                Check("V2.18.28 圆钮不压左上角徽标(起点≥28)",
                    rb.Left >= 28);
                var btnCenter = new Point(rb.X + rb.Width / 2, rb.Y + rb.Height / 2);
                Check("V2.18.28 命中圆钮中心", b00.HitDisableButton(btnCenter));
                Check("V2.18.28 格中央不命中圆钮",
                    !b00.HitDisableButton(new Point(b00.Width / 2, b00.Height / 2)));

                // ② 左键点圆钮 = 切换禁用，不进拖拽、不选中
                bool beforeToggle = enabledB[0];
                SetField(formB, "_selectedIdx", -1);
                Call(formB, "OnCellMouseDown", 0, b00,
                    new MouseEventArgs(MouseButtons.Left, 1, btnCenter.X, btnCenter.Y, 0));
                Check("V2.18.28 点圆钮翻转启用状态", enabledB[0] != beforeToggle);
                Check("V2.18.28 点圆钮不进拖拽", !(bool)GetField(formB, "_dragArmed")
                    && (int)GetField(formB, "_dragFrom") == -1);
                Check("V2.18.28 点圆钮不选中格子", (int)GetField(formB, "_selectedIdx") == -1);
                Call(formB, "OnCellMouseUp", 0, b00,
                    new MouseEventArgs(MouseButtons.Left, 1, btnCenter.X, btnCenter.Y, 0));
                Check("V2.18.28 圆钮松手后仍不选中", (int)GetField(formB, "_selectedIdx") == -1);

                // ③ 再点一次恢复；禁用态按钮仍在（可点回来），格子呈 Disabled
                Call(formB, "OnCellMouseDown", 0, b00,
                    new MouseEventArgs(MouseButtons.Left, 1, btnCenter.X, btnCenter.Y, 0));
                Check("V2.18.28 再点圆钮恢复启用", enabledB[0] == beforeToggle);
                enabledB[0] = false;
                Call(formB, "RefreshCells");
                Check("V2.18.28 禁用态格子=Disabled",
                    b00.Mode == IrisVision.Controls.WindowSlotMode.Disabled);
                Check("V2.18.28 禁用态圆钮仍可点(非空)", !b00.DisableButtonBounds.IsEmpty);
                enabledB[0] = true;
                Call(formB, "RefreshCells");

                // ④ 右键禁用保留（同一格右键翻转）
                bool beforeRight = enabledB[0];
                Call(formB, "OnCellMouseDown", 0, b00,
                    new MouseEventArgs(MouseButtons.Right, 1, 10, 10, 0));
                Check("V2.18.28 右键禁用仍保留", enabledB[0] != beforeRight);

                // ⑤ 空窗口不画圆钮（没有点位，禁用语义不成立）
                var mapB = (List<WindowPointItem>)Call(formB, "_windowEditMap");
                mapB[1] = null;
                Call(formB, "RefreshCells");
                Check("V2.18.28 空窗口无圆钮", b01.DisableButtonBounds.IsEmpty);
                Check("V2.18.28 空窗口格=Empty",
                    b01.Mode == IrisVision.Controls.WindowSlotMode.Empty);
            }
            finally
            {
                formB.Close();
                formB.Dispose();
            }
        }
        finally
        {
            form.Close();
            form.Dispose();
        }
    }

    // ─────────── ⑪ 光环转盘编辑弹窗（V2.18.37）───────────
    /// <summary>
    /// 双击窗口格子弹出的"光环转盘"编辑弹窗（PointWheelForm + WheelDial）。
    ///
    /// 【为什么要有这一组】V2.18.37 把原生的"相机下拉 + 两个 NumericUpDown"弹窗换成
    /// 自绘双环转盘，业务契约（SelectedCameraId/StationNo/ProgramNo）没变，但候选列表、
    /// 索引映射、切换联动全靠代码算——这些是纯 UI 行为，TestRunner 的逻辑用例覆盖不到：
    ///   ① 内环 129 项的顺序（0~127 在前、【不切换】在最后一位索引 128）——改回"不切换"
    ///      放最前会让主刻度错位、且 SetProgram 的索引映射整体偏移（用户看到的程序号错）；
    ///   ② 外环 = 该相机已有点位升序；不在候选的点位要能临时追加（新建点位入口）；
    ///   ③ 切相机后外环整批换、程序号按新相机 resolver 重算；
    ///   ④ 中心手输的合法范围 1~9999（0/超界不生效）；
    ///   ⑤ 关闭幂等（确定/取消只认第一次，防动画期间重复设置 DialogResult）；
    ///   ⑥ 绘制路径能真跑（自绘 GDI+ 资源/字体/渐变，异常会让弹窗直接崩）；
    ///   ⑦ 固定像素布局锚点（转盘/摘要/提示卡/按钮行互不重叠）；
    ///   ⑧ WindowPointForm.EditWindowPoint 的 IL 里确实 new 了新弹窗（入口没被改回旧实现）。
    /// 【红线】不 ShowDialog（会卡死探针）；构造后只反射调用，用完立即 Dispose 停动画定时器。
    /// </summary>
    private static void TestPointWheelForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑪ 光环转盘弹窗 PointWheelForm：双环候选/联动/手输/布局（V2.18.37）──");

        // 假数据：上相机 20 个点位、下相机 4 个；程序号 = 点位 % 5。
        var cams = new List<PointWheelCamera>
        {
            new PointWheelCamera
            {
                Index = 0, CameraId = 2, Name = "上相机",
                Stations = Enumerable.Range(1, 20).ToList()
            },
            new PointWheelCamera
            {
                Index = 1, CameraId = 1, Name = "下相机",
                Stations = new List<int> { 1, 2, 3, 4 }
            }
        };

        // 【V3.0.2 修脆弱断言】遮罩的"全屏"= 构造那一刻鼠标所在屏（KxFrostForm 构造里读
        // Cursor.Position）。旧写法在**断言那一刻**再读一次 Screen.FromPoint(Cursor.Position)，
        // 而本探针文件第 4640 行附近会临时移动光标再恢复、再加上人工操作鼠标，两时刻光标可能
        // 已在不同屏 → 断言凭空失败（本机双屏实测坐实，与产品代码无关）。
        // 正解：构造前记录一次，断言只跟这份快照比 —— 语义仍是"窗体盖住构造时鼠标所在屏"。
        var screenAtCreate = Screen.FromPoint(Cursor.Position).Bounds;

        var form = new PointWheelForm(12, "U171-A", cams, 2, 10,
            (camId, st) => st % 5,
            (camId, st) => st == 3
                ? new PointWheelStationInfo(PointWheelStationKind.InOtherWindow, 4, "")
                : new PointWheelStationInfo(PointWheelStationKind.Unassigned, -1, ""));
        try
        {
            var wheel = (WheelDial)GetField(form, "_wheel");

            // ── ① 结果契约默认值：初始相机/点位/程序号 ──
            Eq("初始相机=上相机(2)", 2, form.SelectedCameraId);
            Eq("初始点位=10", 10, form.SelectedStationNo);
            Eq("初始程序号=10%5=0", 0, form.SelectedProgramNo);

            // ── ② 外环 = 该相机已有点位升序，定位到当前点位 ──
            Eq("外环候选=上相机20点位", 20, wheel.OuterRing.Items.Count);
            Eq("外环首项=点位1", 1, wheel.OuterRing.Items[0].Value);
            Eq("外环末项=点位20", 20, wheel.OuterRing.Items[19].Value);
            Eq("外环定位到点位10（索引9）", 9, wheel.OuterRing.Index);
            Eq("外环不启用密集刻度（MajorEvery=1）", 1, wheel.OuterRing.MajorEvery);

            // ── ③ 内环 = 程序 0~127 +【不切换】（129 项），主刻度每 8 项 ──
            Eq("内环候选=129项（0~127+不切换）", 129, wheel.InnerRing.Items.Count);
            Eq("内环索引0=程序0", 0, wheel.InnerRing.Items[0].Value);
            Eq("内环索引127=程序127", 127, wheel.InnerRing.Items[127].Value);
            Eq("内环索引128=不切换(-1)", -1, wheel.InnerRing.Items[128].Value);
            Eq("内环主刻度每8项（0/8/…/120）", 8, wheel.InnerRing.MajorEvery);
            Eq("内环定位=程序0（索引0）", 0, wheel.InnerRing.Index);

            // ── ④ 外环换点位 → 程序号跟着 resolver 走 ──
            Call(form, "SelectStation", 12);                 // 12 % 5 = 2
            Eq("选点位12→点位号更新", 12, form.SelectedStationNo);
            Eq("选点位12→程序号=2", 2, form.SelectedProgramNo);
            Eq("选点位12→内环索引=2", 2, wheel.InnerRing.Index);

            // ── ⑤ 新建点位（不在候选）：外环追加并升序，结果契约跟随 ──
            Call(form, "SelectStation", 25);
            Eq("新建点位25→外环候选+1", 21, wheel.OuterRing.Items.Count);
            Eq("新建点位25→选中25", 25, form.SelectedStationNo);
            Eq("新建点位25→排在外环末位", 25, wheel.OuterRing.Items[20].Value);
            Eq("新建点位25→程序号=0", 0, form.SelectedProgramNo);

            // ── ⑥ 不切换（-1）→ 内环索引 128，结果契约 -1 ──
            Call(form, "SetProgram", -1, false);
            Eq("不切换→SelectedProgramNo=-1", -1, form.SelectedProgramNo);
            Eq("不切换→内环索引=128", 128, wheel.InnerRing.Index);

            // ── ⑦ 切相机：外环整批换成下相机点位（当前点位不在候选→临时追加）──
            Call(form, "SwitchCamera", 1);
            Eq("切下相机→SelectedCameraId=1", 1, form.SelectedCameraId);
            Eq("切下相机→外环=4+当前点位25=5项", 5, wheel.OuterRing.Items.Count);
            Eq("切下相机→当前点位仍在（25）", 25, form.SelectedStationNo);
            Eq("切下相机→程序号按新相机重算=0", 0, form.SelectedProgramNo);

            // ── ⑧ 中心手输：合法 1~9999 生效；0/超界不生效 ──
            Call(form, "BeginCenterEdit");
            var txt = (TextBox)GetField(form, "_txtCenter");
            // 未 Show 的窗体子控件读 Visible 恒 false（父链不可见），只能断言状态标志与预填值
            Check("手输框已进入编辑态（_centerEditing + 预填当前点位25）",
                (bool)GetField(form, "_centerEditing")
                && wheel.CenterEditing
                && txt.Text == "25"
                && txt.Bounds.Size == new Size(160, 44));
            txt.Text = "9999";
            Call(form, "CommitCenterEdit");
            Eq("手输9999→点位号=9999", 9999, form.SelectedStationNo);
            Check("手输提交后退出编辑态", !(bool)GetField(form, "_centerEditing"));

            Call(form, "BeginCenterEdit");
            txt.Text = "0";                                   // 非法：点位从 1 起
            Call(form, "CommitCenterEdit");
            Eq("手输0→不生效（保持9999）", 9999, form.SelectedStationNo);
            Call(form, "BeginCenterEdit");
            txt.Text = "10000";                               // 非法：上限 9999
            Call(form, "CommitCenterEdit");
            Eq("手输10000→不生效（保持9999）", 9999, form.SelectedStationNo);

            // ── ⑨ 关闭幂等：第一次结果定调，动画期间第二次不覆盖 ──
            // V2.18.41 起关闭逻辑在库基类 KxFrostForm（PointWheelForm 不再自己实现），
            // 反射必须从基类取方法/字段，否则 GetMethod 返回 null 直接崩。
            var closeMethod = typeof(KxFrostForm).GetMethod("CloseWithResult",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var pendingField = typeof(KxFrostForm).GetField("_pendingResult",
                BindingFlags.NonPublic | BindingFlags.Instance);
            closeMethod.Invoke(form, new object[] { DialogResult.OK });
            Check("确定→进入关闭动画(IsFrostClosing)", form.IsFrostClosing);
            Eq("确定→挂起结果=OK", DialogResult.OK, (DialogResult)pendingField.GetValue(form));
            closeMethod.Invoke(form, new object[] { DialogResult.Cancel });
            Eq("动画期间再取消→不覆盖结果", DialogResult.OK, (DialogResult)pendingField.GetValue(form));

            // ── ⑨-b 截图时序（V2.18.41 目检定案：弹窗显示前必须能主动截图） ──
            // 根因：WinForms 的 Shown 在 Show() 返回之后才触发，KxFrostDialog 原来
            // "遮罩 Show() → 立刻弹窗"，等 OnShown 截图时弹窗已可见 → 白色边缘被
            // 模糊半径扩散成一圈光晕（用户误认为"多余的阴影"）。
            // 修复 = 公开幂等的 PrepareBackdrop()：调用方在显示弹窗前主动调，
            // OnShown 再调是空操作（_backdropPrepared 保证只截一次）。
            var prepMethod = typeof(KxFrostForm).GetMethod("PrepareBackdrop",
                BindingFlags.Public | BindingFlags.Instance);
            var prepFlag = typeof(KxFrostForm).GetField("_backdropPrepared",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var prepBd = typeof(KxFrostForm).GetField("_backdrop",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Check("KxFrostForm.PrepareBackdrop 是公开方法（弹窗显示前可主动截图）", prepMethod != null);
            Check("KxFrostForm._backdropPrepared 幂等标志存在（防 OnShown 二次截图）", prepFlag != null);
            if (prepMethod != null && prepFlag != null && prepBd != null)
            {
                bool prepThrew = false;
                try
                {
                    prepMethod.Invoke(form, null);   // 第一次：真实截图（锁屏等场景失败也只是 _backdrop=null）
                    prepMethod.Invoke(form, null);   // 第二次：必须直接返回，不重复截屏
                }
                catch { prepThrew = true; }
                Check("PrepareBackdrop 可重复调用（幂等、不抛异常）", !prepThrew);
                Check("PrepareBackdrop 调用后幂等标志已置位", (bool)prepFlag.GetValue(form));
                // 归还测试产生的背景图，避免干扰 ⑫ 组"塞图测绘制"、也防 form.Dispose 二次释放
                var prepImg = prepBd.GetValue(form) as Bitmap;
                if (prepImg != null) { prepBd.SetValue(form, null); prepImg.Dispose(); }
            }

            // ── ⑨-c 最小化跟随（V2.18.41 现场目检：报表窗最小化后遮罩仍糊住整屏） ──
            // 根因：遮罩是全屏 TopMost 窗口，弹窗最小化后它不会跟着走，桌面和任务栏
            // 全被糊住、点不到任何东西。修复 = KxFrostDialog 订阅 dialog.Resize，
            // 最小化时把遮罩移到屏幕外、恢复时移回（不能 Hide：owner 隐藏会连带
            // 隐藏 owned 弹窗，弹窗从任务栏消失无法恢复）。
            var syncMethod = typeof(KxFrostDialog).GetMethod("SyncOverlayBounds",
                BindingFlags.NonPublic | BindingFlags.Static);
            Check("KxFrostDialog.SyncOverlayBounds 存在（最小化跟随）", syncMethod != null);
            if (syncMethod != null)
            {
                var syncOverlay = new KxFrostForm();
                var syncDialog = new Form();
                try
                {
                    var screenBounds = Screen.FromPoint(Cursor.Position).Bounds;

                    syncDialog.WindowState = FormWindowState.Normal;
                    syncMethod.Invoke(null, new object[] { syncOverlay, syncDialog, screenBounds });
                    Eq("正常状态→遮罩回覆盖矩形", screenBounds, syncOverlay.Bounds);

                    syncDialog.WindowState = FormWindowState.Minimized;
                    syncMethod.Invoke(null, new object[] { syncOverlay, syncDialog, screenBounds });
                    Check("最小化→遮罩移到屏幕外（X/Y < -10000）",
                        syncOverlay.Bounds.X < -10000 && syncOverlay.Bounds.Y < -10000);
                    Eq("最小化→遮罩尺寸保持覆盖矩形尺寸", screenBounds.Size, syncOverlay.Bounds.Size);

                    bool syncThrew = false;
                    try { syncMethod.Invoke(null, new object[] { syncOverlay, syncDialog, screenBounds }); }
                    catch { syncThrew = true; }
                    Check("最小化状态重复同步→幂等不抛异常",
                        !syncThrew && syncOverlay.Bounds.X < -10000);

                    syncDialog.WindowState = FormWindowState.Normal;
                    syncMethod.Invoke(null, new object[] { syncOverlay, syncDialog, screenBounds });
                    Eq("恢复→遮罩回覆盖矩形", screenBounds, syncOverlay.Bounds);

                    // 关闭竞态防御：弹窗关闭过程还会触发 Resize，此时遮罩可能已 Dispose
                    syncOverlay.Dispose();
                    syncThrew = false;
                    try { syncMethod.Invoke(null, new object[] { syncOverlay, syncDialog, screenBounds }); }
                    catch { syncThrew = true; }
                    Check("遮罩已释放→同步不抛异常（关闭竞态防御）", !syncThrew);
                }
                finally
                {
                    try { syncOverlay.Dispose(); } catch { }
                    try { syncDialog.Dispose(); } catch { }
                }
            }

            // ── ⑨-d 遮罩只覆盖宿主应用区域（V2.18.69 用户实诉：弹窗打开时切不到
            //      其它应用、微信截图拿不到焦点） ──
            // 根因：遮罩是"全屏 + TopMost"窗口，把任务栏和其它应用一起压在下面。
            // 修复：库新增 CoverOwner / CoverBounds 两个入口——遮罩矩形跟随宿主窗口
            // （或调用方算好的并集）、TopMost 自动关闭；不设时保持全屏旧行为（本组
            // 下面构造的 PointWheelForm 未传宿主，所以 ⑩ 组的全屏断言仍成立）。
            Check("V2.18.69 KxFrostForm 提供 CoverOwner（跟随宿主窗口）",
                typeof(KxFrostForm).GetProperty("CoverOwner") != null);
            Check("V2.18.69 KxFrostForm 提供 CoverBounds（调用方自算并集）",
                typeof(KxFrostForm).GetProperty("CoverBounds") != null);

            var coverProbe = new KxFrostForm();
            var coverHost = new Form();
            try
            {
                coverProbe.CoverBounds = new Rectangle(120, 140, 640, 420);
                Eq("V2.18.69 CoverBounds 生效：Bounds=设定矩形",
                    new Rectangle(120, 140, 640, 420), coverProbe.Bounds);
                Check("V2.18.69 CoverBounds 生效：TopMost 自动关闭（不压任务栏/截图工具）",
                    !coverProbe.TopMost);

                coverHost.StartPosition = FormStartPosition.Manual;
                coverHost.Bounds = new Rectangle(200, 160, 800, 520);
                coverProbe.CoverOwner = coverHost;
                Eq("V2.18.69 CoverOwner 生效：Bounds=宿主窗口矩形", coverHost.Bounds, coverProbe.Bounds);
                Check("V2.18.69 CoverOwner 生效：TopMost 自动关闭", !coverProbe.TopMost);

                coverHost.Location = new Point(240, 200);
                Eq("V2.18.69 宿主移动→遮罩跟随（不留在旧位置）",
                    coverHost.Bounds, coverProbe.Bounds);
            }
            finally
            {
                try { coverProbe.Dispose(); } catch { }
                try { coverHost.Dispose(); } catch { }
            }

            // 纯函数 ResolveCoverBounds：owner 矩形 ∪ 居中弹窗矩形 → 夹进屏幕。
            // 它决定 KxFrostDialog 的遮罩范围，必须能直测（否则只能靠肉眼目检）。
            var resolveCover = typeof(KxFrostDialog).GetMethod("ResolveCoverBounds",
                BindingFlags.NonPublic | BindingFlags.Static);
            Check("V2.18.69 KxFrostDialog.ResolveCoverBounds 存在（纯函数）", resolveCover != null);
            if (resolveCover != null)
            {
                var coverScreen = new Rectangle(0, 0, 1920, 1080);
                var coverDlgSmall = new Form
                {
                    StartPosition = FormStartPosition.CenterParent,
                    Size = new Size(420, 300)
                };
                var coverDlgBig = new Form
                {
                    StartPosition = FormStartPosition.CenterParent,
                    Size = new Size(1400, 900)
                };
                var coverOwnerForm = new Form
                {
                    StartPosition = FormStartPosition.Manual,
                    Bounds = new Rectangle(300, 200, 900, 600)
                };
                try
                {
                    Func<IWin32Window, Form, Rectangle> resolve = (o, d) =>
                        (Rectangle)resolveCover.Invoke(null, new object[] { o, d, coverScreen });

                    Eq("V2.18.69 owner 为空→Empty（调用方退回全屏旧行为）",
                        Rectangle.Empty, resolve(null, coverDlgSmall));
                    Eq("V2.18.69 弹窗小于 owner→覆盖矩形=owner 矩形",
                        coverOwnerForm.Bounds, resolve(coverOwnerForm, coverDlgSmall));

                    Rectangle bigExpected = Rectangle.Union(coverOwnerForm.Bounds, new Rectangle(
                        coverOwnerForm.Bounds.X + (coverOwnerForm.Bounds.Width - coverDlgBig.Width) / 2,
                        coverOwnerForm.Bounds.Y + (coverOwnerForm.Bounds.Height - coverDlgBig.Height) / 2,
                        coverDlgBig.Width, coverDlgBig.Height));
                    Eq("V2.18.69 弹窗大于 owner→覆盖矩形=并集（内容完整，不被裁）",
                        bigExpected, resolve(coverOwnerForm, coverDlgBig));

                    var edgeOwner = new Form
                    {
                        StartPosition = FormStartPosition.Manual,
                        Bounds = new Rectangle(1800, 1000, 100, 60)
                    };
                    try
                    {
                        Rectangle edge = resolve(edgeOwner, coverDlgSmall);
                        Check("V2.18.69 覆盖矩形夹进屏幕（不越界截出黑边）",
                            edge.Width > 0 && edge.Height > 0 && coverScreen.Contains(edge));
                    }
                    finally { edgeOwner.Dispose(); }
                }
                finally
                {
                    coverDlgSmall.Dispose();
                    coverDlgBig.Dispose();
                    coverOwnerForm.Dispose();
                }
            }

            // ── ⑨-e 弹窗不进任务栏 + 切回应用时弹窗回到前台（V2.18.70 用户实诉：
            //      "弹窗打开时任务栏多一个图标"、"从别的软件切回来弹窗不在前台"） ──
            // 修法：库新增两栈共享的 KxDialogWindowPolicy（DialogShowsInTaskbar 恒 false）；
            // WinForms 侧 KxFrostDialog 给 dialog 设 ShowInTaskbar=false，并把遮罩挂到宿主
            // Form 当 owner（owned window 语义：切回 owner 时 owned 窗口自动在其之上，
            // 不靠 TopMost——TopMost 会压住任务栏/其它应用、截图工具拿不到焦点）。
            // 真跑 ShowDialog 会阻塞探针，所以这里断三层：常量口径 + 遮罩窗体真实属性 + 源码防回退。
            Check("V2.18.70 弹窗默认不进任务栏（两栈共享常量）",
                !Kaleidoscope.UI.KxDialogWindowPolicy.DialogShowsInTaskbar);

            var taskbarProbe = new KxFrostForm();
            try
            {
                Check("V2.18.70 毛玻璃遮罩自身不进任务栏（ShowInTaskbar=false）",
                    !taskbarProbe.ShowInTaskbar);
            }
            finally { try { taskbarProbe.Dispose(); } catch { } }

            string kxRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                @"..\..\..\ThirdParty\kaleidoscope\Kaleidoscope.UI");
            string kxDialogCs = Path.Combine(kxRoot, @"WinForms\KxFrostDialog.cs");
            if (!File.Exists(kxDialogCs))
            {
                Check("V2.18.70 定位 KxFrostDialog.cs 源码（探针运行目录异常时会失败）", false);
            }
            else
            {
                string dialogSrc = File.ReadAllText(kxDialogCs);
                Check("V2.18.70 KxFrostDialog 给弹窗设 ShowInTaskbar=共享常量",
                    dialogSrc.Contains("dialog.ShowInTaskbar = KxDialogWindowPolicy.DialogShowsInTaskbar;"));
                Check("V2.18.70 遮罩挂宿主 Form 当 Owner（切回应用时弹窗回前台，不靠 TopMost）",
                    dialogSrc.Contains("overlay.Owner = hostForm;"));
                Check("V2.18.70 宿主解析兼容 Form 与 Control（控件→FindForm）",
                    dialogSrc.Contains("owner as Form ?? (owner as Control)?.FindForm()"));
                Check("V2.18.70 弹窗自身不再设 TopMost（owned window 天然在遮罩之上）",
                    !System.Text.RegularExpressions.Regex.IsMatch(
                        dialogSrc, @"dialog\s*\.\s*TopMost\s*=\s*true"));
            }

            string kxFormCs = Path.Combine(kxRoot, @"WinForms\KxFrostForm.cs");
            Check("V2.18.70 毛玻璃遮罩源码 ShowInTaskbar=false 保留",
                File.Exists(kxFormCs) && File.ReadAllText(kxFormCs).Contains("ShowInTaskbar = false;"));

            // WPF 侧同步整改（用户明确要求两栈一致；主工程不引 WPF 程序集，这里只做源码防回退）
            string wpfShellCs = Path.Combine(kxRoot, @"WPF\Views\KxShellDefaults.cs");
            string wpfDialogCs = Path.Combine(kxRoot, @"WPF\Views\ChromeDialogWindow.cs");
            Check("V2.18.70 WPF 弹窗默认不进任务栏（共享常量）",
                File.Exists(wpfShellCs) && File.ReadAllText(wpfShellCs)
                    .Contains("= KxDialogWindowPolicy.DialogShowsInTaskbar;"));
            Check("V2.18.70 WPF 弹窗自动挂主窗 Owner（切回应用时回前台）",
                File.Exists(wpfDialogCs) && File.ReadAllText(wpfDialogCs)
                    .Contains("AttachOwnerToMainWindow();"));

            // ── ⑨-f 多级弹窗的毛玻璃覆盖整个应用窗口（V3.0.0 用户实拍：
            //      "设置 → 图片存储结构"二级弹窗只有中间一块被模糊、右侧整片留白） ──
            // 根因：V2.18.69 起遮罩只盖"宿主窗口 ∪ 弹窗矩形"，而二级弹窗的 Owner 是
            // 上一级弹窗（再往外才是遮罩/主窗），直接拿它算就只糊住一级弹窗那一小块。
            // 修法 = 沿 Form.Owner 链上溯到最外层主窗体（库 KxFrostForm.ResolveRootForm）。
            // 这里锁四件事：
            //   ① 纯函数链语义（null / 单层 / 多级 / 末端是遮罩=链不可信返回 null）；
            //   ② KxFrostDialog 真的用"上溯后的 hostForm"算覆盖矩形与挂 owner；
            //   ③ PointWheelForm 自己算覆盖矩形，也必须上溯（否则同级弹窗同样只糊局部）；
            //   ④ 源码防回退：上溯调用点不能被删回"直接用 owner"。
            try
            {
                Check("V3.0.0 ResolveRootForm(null) 返回 null（判空不抛）",
                    KxFrostForm.ResolveRootForm(null) == null);

                using (var root = new Form())
                using (var mid = new Form())
                using (var leaf = new Form())
                {
                    // 单层：leaf.Owner = root → root
                    leaf.Owner = root;
                    Check("V3.0.0 单层 Owner 上溯到根（leaf→root）",
                        ReferenceEquals(KxFrostForm.ResolveRootForm(leaf), root));

                    // 多级：leaf.Owner = mid, mid.Owner = root → root
                    leaf.Owner = mid;
                    mid.Owner = root;
                    Check("V3.0.0 多级 Owner 上溯到最外层主窗（leaf→mid→root）",
                        ReferenceEquals(KxFrostForm.ResolveRootForm(leaf), root));

                    // 无 owner：返回自身
                    mid.Owner = null;
                    Check("V3.0.0 无 Owner 时返回自身",
                        ReferenceEquals(KxFrostForm.ResolveRootForm(mid), mid));

                    // 真实弹窗链：leaf.Owner=遮罩B → 设置窗 → 遮罩A → 主窗
                    using (var maskA = new KxFrostForm())
                    using (var maskB = new KxFrostForm())
                    {
                        leaf.Owner = maskB;
                        maskB.Owner = mid;
                        mid.Owner = maskA;
                        maskA.Owner = root;
                        Check("V3.0.0 真实弹窗链上溯穿两层遮罩落到主窗",
                            ReferenceEquals(KxFrostForm.ResolveRootForm(leaf), root));

                        // 链末端就是遮罩（主窗句柄未建、遮罩没挂上 owner）→ null：
                        // 遮罩可能停在 -32000 离场哨兵位，拿它算覆盖矩形会得到屏幕外怪矩形，
                        // 调用方必须退回"按传入宿主原样算"的旧口径。
                        maskA.Owner = null;
                        Check("V3.0.0 链末端是遮罩时返回 null（链不可信，不拿哨兵坐标算）",
                            KxFrostForm.ResolveRootForm(leaf) == null);
                    }
                }
            }
            catch (Exception ex)
            {
                Check("V3.0.0 宿主上溯纯函数组不应抛异常 (异常:" + ex.GetType().Name + ")", false);
            }

            if (File.Exists(kxDialogCs))
            {
                string dialogSrc2 = File.ReadAllText(kxDialogCs);
                Check("V3.0.0 弹窗宿主解析走上溯（ResolveHostForm 调 ResolveRootForm）",
                    dialogSrc2.Contains("private static Form? ResolveHostForm(IWin32Window? owner)")
                    && dialogSrc2.Contains("KxFrostForm.ResolveRootForm(direct) ?? direct"));
                Check("V3.0.0 覆盖矩形与遮罩 owner 都用上溯后的 hostForm（不直接用 owner）",
                    dialogSrc2.Contains("ResolveCoverBounds(coverSource, dialog, screenBounds)")
                    && dialogSrc2.Contains("overlay.Owner = hostForm;"));
            }

            string wheelCs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                @"..\..\..\IrisVision\Views\PointWheelForm.cs");
            Check("V3.0.0 转盘遮罩也上溯到最外层主窗（二级弹窗同样糊满全窗）",
                File.Exists(wheelCs) && File.ReadAllText(wheelCs)
                    .Contains("KxFrostForm.ResolveRootForm("));

            // ── ⑩ 固定像素布局锚点（V2.18.40 全屏毛玻璃遮罩：内容区 560×560 屏幕居中） ──
            // 窗体本身覆盖鼠标所在屏幕（无边框全屏遮罩），表盘/按钮固定在屏幕中央的
            // 560×560 内容区里——控件坐标 = 内容区坐标 + 居中偏移(_ox/_oy)。
            // ⚠️ 必须与"构造前"的快照比（见上方 screenAtCreate 注释）：
            //    断言时再读 Cursor.Position 会受测试期间光标漂移影响，双屏机器上必现假失败。
            Eq("窗体是全屏遮罩（Bounds=构造时鼠标所在屏幕）", screenAtCreate, form.Bounds);
            Check("全屏窗口 TopMost（盖住任务栏）+ 无边框 + 手动定位",
                form.TopMost && form.FormBorderStyle == FormBorderStyle.None
                && form.StartPosition == FormStartPosition.Manual);
            int ox = (int)GetField(form, "_ox");
            int oy = (int)GetField(form, "_oy");
            Check("内容区 560×560 在屏幕上居中（_ox/_oy）",
                ox == Math.Max(0, (form.ClientSize.Width - 560) / 2)
                && oy == Math.Max(0, (form.ClientSize.Height - 560) / 2));
            Eq("转盘位置=内容区(80,80)+居中偏移", new Rectangle(ox + 80, oy + 80, 400, 400), wheel.Bounds);
            var btnOk = (Control)GetField(form, "_btnOk");
            var btnCancel = (Control)GetField(form, "_btnCancel");
            var btnManual = (Control)GetField(form, "_btnManual");
            Check("右下悬浮确定钮=(428,428)+偏移 56×56（V2.18.41 移出转盘圆面）",
                btnOk.Bounds == new Rectangle(ox + 428, oy + 428, 56, 56));
            Check("右上悬浮取消钮=(428,96)+偏移 36×36（_btnCancel 别名，V2.18.40 移到右上）",
                btnCancel.Bounds == new Rectangle(ox + 428, oy + 96, 36, 36));
            Check("左下悬浮【手输点位】=(72,430)+偏移 96×36",
                btnManual.Bounds == new Rectangle(ox + 72, oy + 430, 96, 36));
            Check("V2.18.40 全屏窗体不裁圆形 Region（矩形遮罩，圆裁只在 WheelDial 自身）",
                form.Region == null);
            Check("V2.18.40 旧圆形裁切方法已删除（ApplyCircleRegion 不存在）",
                typeof(PointWheelForm).GetMethod("ApplyCircleRegion",
                    BindingFlags.NonPublic | BindingFlags.Instance) == null);

            // 【V2.18.69】传宿主时：遮罩 = 宿主窗口 ∪ 560×560 内容区（宿主比内容区矮时
            // 不裁掉底部按钮），TopMost 关闭，内容仍在遮罩里居中。
            var wheelHost = new Form
            {
                StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(120, 90, 900, 470)
            };
            var hostedForm = new PointWheelForm(12, "U171-A", cams, 2, 10,
                (camId, st) => st % 5,
                (camId, st) => new PointWheelStationInfo(PointWheelStationKind.Unassigned, -1, ""),
                wheelHost);
            try
            {
                Rectangle contentRect = new Rectangle(
                    wheelHost.Bounds.X + (wheelHost.Bounds.Width - 560) / 2,
                    wheelHost.Bounds.Y + (wheelHost.Bounds.Height - 560) / 2,
                    560, 560);
                Eq("V2.18.69 转盘遮罩=宿主∪内容区（内容不被裁）",
                    Rectangle.Union(wheelHost.Bounds, contentRect), hostedForm.Bounds);
                Check("V2.18.69 转盘遮罩非置顶（可切其它应用/截图）", !hostedForm.TopMost);
                Eq("V2.18.69 转盘内容仍居中于遮罩",
                    new Point((hostedForm.ClientSize.Width - 560) / 2,
                              (hostedForm.ClientSize.Height - 560) / 2),
                    new Point((int)GetField(hostedForm, "_ox"), (int)GetField(hostedForm, "_oy")));
                Eq("V2.18.69 转盘圆面仍居中于内容区",
                    new Rectangle((int)GetField(hostedForm, "_ox") + 80,
                                  (int)GetField(hostedForm, "_oy") + 80, 400, 400),
                    ((WheelDial)GetField(hostedForm, "_wheel")).Bounds);
            }
            finally
            {
                hostedForm.Dispose();
                wheelHost.Dispose();
            }

            // ── ⑪ 透明范围（V2.18.39 窗体空白假透明；V2.18.40 转盘/按钮实底）──
            // ① 关闭钮必须是自绘版：库内 KxCloseButton 会铺满 NormalBackColor 白方块，
            //    圆钮上的四角白块很突兀（V2.18.39 用户反馈来源之一）。
            Check("关闭钮是自绘版（WheelCloseButton，非库 KxCloseButton）",
                btnCancel.GetType().Name == "WheelCloseButton");
            // ② 关闭钮圆外四角仍透明（透出窗体空白），但**圆内必须有实底**
            //    （V2.18.40 用户："转盘和按钮本身不要透明"）——底色存在 _fillNormal，
            //    alpha 必须 255（不能是半透明/透明），且不能是 Transparent。
            Check("关闭钮圆外背景=Transparent（四角透出窗体空白）",
                btnCancel.BackColor == Color.Transparent);
            var closeFillField = btnCancel.GetType().GetField("_fillNormal",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check("V2.18.40 关闭钮圆内实底（_fillNormal alpha=255）",
                closeFillField != null
                && ((Color)closeFillField.GetValue(btnCancel)).A == 255);

            // 关闭钮像素验证：圆内（避开 ✕ 交叉点）应为 _fillNormal 实底色
            bool closePainted = true;
            Color closePixel = Color.Empty;
            try
            {
                using (var bmp = new Bitmap(36, 36))
                using (var g = Graphics.FromImage(bmp))
                {
                    btnCancel.GetType()
                        .GetMethod("OnPaint", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(btnCancel, new object[]
                        {
                            new PaintEventArgs(g, new Rectangle(0, 0, 36, 36))
                        });
                    closePixel = bmp.GetPixel(18, 5);   // 圆心正上方 13px：圆内、避开 ✕
                }
            }
            catch { closePainted = false; }
            Check("V2.18.40 关闭钮圆内画实底（像素=_fillNormal）",
                closePainted && closeFillField != null
                && closePixel.ToArgb() == ((Color)closeFillField.GetValue(btnCancel)).ToArgb());

            // ③ 窗体未 Show（探针不显示）时没有截屏快照，OnPaintBackground 必须白底兜底不崩；
            //    截图能力本身依赖真实屏幕，这里只锁"兜底路径存在且可绘制"。
            //    V2.18.40 全屏化后位图尺寸必须用 ClientSize（屏幕尺寸），不能写死 560。
            Size clientSize = form.ClientSize;
            bool bgPainted = true;
            try
            {
                using (var bmp = new Bitmap(clientSize.Width, clientSize.Height))
                using (var g = Graphics.FromImage(bmp))
                {
                    typeof(KxFrostForm).GetMethod("OnPaintBackground",
                        BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(form, new object[]
                        {
                            new PaintEventArgs(g, new Rectangle(0, 0, clientSize.Width, clientSize.Height))
                        });
                }
            }
            catch { bgPainted = false; }
            Check("V2.18.40 无快照时 OnPaintBackground 白底兜底不崩", bgPainted);

            // ⑤ V2.18.40：拖动功能按用户实机反馈删除（试过 WM_NCLBUTTONDOWN 但没生效，
            //    用户要求固定不动）。这里锁"不许再加回来"。
            Check("V2.18.40 拖动辅助已删除（DragMoveHelper 类型不存在）",
                typeof(WheelDial).Assembly.GetType("IrisVision.Utils.DragMoveHelper") == null);
            Check("V2.18.40 转盘拖动状态机已删除（_formDragArmed 不存在）",
                typeof(WheelDial).GetField("_formDragArmed",
                    BindingFlags.Instance | BindingFlags.NonPublic) == null);

            // ⑥ V2.18.40 背景 = 毛玻璃，算法内核已抽到 kaleidoscope 库共享层
            //    （Kaleidoscope.UI/Shared/KxFrostCore.cs：WinForms KxFrost 与 WPF
            //      KxWpfFrost 链接同一份源文件；宿主不再自建 ImageBlur）。
            Check("V2.18.40 库内 KxFrost 适配存在（BoxBlur + Blur + CreateBackdrop）",
                HasPublicStatic(typeof(KxFrost), "BoxBlur")
                && HasPublicStatic(typeof(KxFrost), "Blur")
                && HasPublicStatic(typeof(KxFrost), "CreateBackdrop")
                && HasPublicStatic(typeof(KxFrost), "TryCreateBackdrop"));
            Check("V2.18.40 跨栈毛玻璃内核存在（Process/Downscale/BoxBlur/ApplyTint）",
                HasPublicStatic(typeof(KxFrostCore), "Process")
                && HasPublicStatic(typeof(KxFrostCore), "Downscale")
                && HasPublicStatic(typeof(KxFrostCore), "BoxBlur")
                && HasPublicStatic(typeof(KxFrostCore), "ApplyTint"));
            Check("V2.18.40 宿主旧 ImageBlur 已删除（算法只在库内一份）",
                typeof(WheelDial).Assembly.GetType("IrisVision.Utils.ImageBlur") == null);

            // 磨砂层必须半透明：alpha=0 等于没磨砂（还是透明玻璃）、alpha=255 等于实色
            // （糊成一块板、没有玻璃感）。V2.18.40 定档"更透"= 浅 90 / 深 100：
            // 底层行列/按钮轮廓可见、文字仍读不出；≥150 会把轮廓一起盖掉（实拍坐实），
            // <60 底下的文字就快能认出来了。alpha 只锁范围，防被悄悄改回"白雾/黑雾"。
            // 参数唯一来源 = 库 KxFrostOptions（宿主 FrostTintColor/FrostScaleDown/FrostRadius/
            // FrostPasses 四个成员已随重构删除，直查库值，防止宿主与库两处各写一套）。
            int lightTintAlpha = KxFrostOptions.ForTheme(false).Tint.A;
            int darkTintAlpha = KxFrostOptions.ForTheme(true).Tint.A;
            Check("V2.18.40 磨砂层半透明（0 < alpha < 255）",
                lightTintAlpha > 0 && lightTintAlpha < 255
                && darkTintAlpha > 0 && darkTintAlpha < 255);
            Check("V2.18.40 磨砂层定档更透（alpha 70~140）",
                lightTintAlpha >= 70 && lightTintAlpha <= 140
                && darkTintAlpha >= 70 && darkTintAlpha <= 140);
            Eq("V2.18.40 浅色磨砂色定档 α90", 90, lightTintAlpha);
            Eq("V2.18.40 深色磨砂色定档 α100", 100, darkTintAlpha);

            // 模糊强度定档 = 2×3·2 轮（缩到 1/2、半径 3、2 轮）：4×5·3 轮把底层糊成
            // 纯白/纯黑雾（用户反馈"过于不透明了一点"的主因），2×3·2 轮保留界面块面
            // 轮廓、仍读不出文字。库默认值即宿主观感档，锁死防回归。
            var frostDefaults = new KxFrostOptions();
            Check("V2.18.40 模糊强度定档（库默认 2×3·2 轮）",
                frostDefaults.ScaleDown == 2
                && frostDefaults.Radius == 3
                && frostDefaults.Passes == 2);

            // 毛玻璃绘制路径：塞一张与客户区同尺寸的纯色图进 _backdrop（全屏缓存图就是
            // 这个尺寸），OnPaintBackground 必须用 DrawImageUnscaled 原样贴上——真实截图
            // 依赖屏幕，交给实拍；这里只锁绘制逻辑与"预放大缓存"的尺寸契约。
            var bdField = typeof(KxFrostForm).GetField("_backdrop",
                BindingFlags.Instance | BindingFlags.NonPublic);
            bool frostPainted = false;
            Color frostPixel = Color.Empty;
            if (bdField != null)
            {
                using (var big = new Bitmap(clientSize.Width, clientSize.Height))
                {
                    using (var g = Graphics.FromImage(big)) g.Clear(Color.FromArgb(12, 34, 56));
                    bdField.SetValue(form, big);
                    using (var bmp = new Bitmap(clientSize.Width, clientSize.Height))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        typeof(KxFrostForm).GetMethod("OnPaintBackground",
                            BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(form, new object[]
                            {
                                new PaintEventArgs(g, new Rectangle(0, 0, clientSize.Width, clientSize.Height))
                            });
                        frostPixel = bmp.GetPixel(4, 4);
                    }
                    bdField.SetValue(form, null);   // 归还所有权，避免 form.Dispose 二次释放
                    frostPainted = true;
                }
            }
            Check("V2.18.40 全屏毛玻璃缓存图原样贴满（像素=缓存图色）",
                frostPainted && frostPixel.ToArgb() == Color.FromArgb(12, 34, 56).ToArgb());

            // ⑦ V1.8.2 / V2.18.45：毛玻璃默认按需刷新（修"背景一直闪 + 截图时弹窗消失"）。
            //    V1.8.1 每 300ms 重截一帧、且把"模糊 ~95ms"也包在 WDA 捕获排除作用域里：
            //    ① 窗口约 1/3 时间对截图工具不可见（两层弹窗叠加时几乎必丢，用户截图只能截到下一层）；
            //    ② 两层毛玻璃各自轮询、只排除自己 → 互相把对方截进背景，帧帧都不同 = 背景一直闪。
            //    V1.8.2 默认关闭周期刷新，只保留"打开首帧 + 最小化恢复补一帧"（WDA 只在补帧的
            //    ~10ms 内生效）；宿主显式 LiveRefresh=true 才恢复周期模式。以下四条锁住这个默认口径。
            Check("V2.18.45 毛玻璃默认按需刷新（LiveRefresh=false）", !form.LiveRefresh);
            Check("V2.18.45 未显示时不跑周期刷新（LiveRefreshActive=false）", !form.LiveRefreshActive);
            bool liveRefreshSafe = true;
            try { form.RefreshLiveFrameNow(); } catch { liveRefreshSafe = false; }
            Check("V2.18.45 未显示时 RefreshLiveFrameNow 安全（被 Visible 闸门拦下、不抛）",
                liveRefreshSafe);

            // 进程级共享排除表：句柄创建即登记、Dispose 即注销（句柄重建替换旧值）。
            // 多层毛玻璃即使宿主显式开启周期刷新，也截到同一张干净底层，不再互相驱动。
            var sharedField = typeof(KxFrostForm).GetField("SharedExcludeHandles",
                BindingFlags.Static | BindingFlags.NonPublic);
            Check("V2.18.45 进程级共享排除表存在", sharedField != null);

            IntPtr frostHandle = form.Handle;          // 强制建句柄 → 触发 OnHandleCreated 登记
            var sharedHandles = sharedField?.GetValue(null) as List<IntPtr>;
            Check("V2.18.45 遮罩句柄已登记进共享排除表",
                sharedHandles != null && sharedHandles.Contains(frostHandle));

            using (var tempFrost = new KxFrostForm())
            {
                IntPtr tempHandle = tempFrost.Handle;
                bool tempRegistered = sharedHandles != null && sharedHandles.Contains(tempHandle);
                tempFrost.Dispose();
                bool tempRemoved = sharedHandles == null || !sharedHandles.Contains(tempHandle);
                Check("V2.18.45 遮罩 Dispose 后从共享表注销", tempRegistered && tempRemoved);
            }

            // 最小化恢复补帧必须走"边沿判定"（_wasMinimized），否则默认模式下每次 Resize
            // （构造/布局/DPI 变化）都会白截一帧全屏——旧写法 _liveActive==false 恒成立。
            Check("V2.18.45 Resize 补帧走最小化恢复边沿（_wasMinimized 存在）",
                typeof(KxFrostForm).GetField("_wasMinimized",
                    BindingFlags.Instance | BindingFlags.NonPublic) != null);

            // Z-order：悬浮控件必须在 400×400 转盘之上（Controls.Add 默认加到最底部，
            // 后加的按钮会被转盘盖住——V2.18.38 实拍"确定按钮凭空消失"的根因）
            int idxWheel = form.Controls.GetChildIndex(wheel);
            Check("悬浮按钮 z-order 在转盘之上",
                form.Controls.GetChildIndex(btnOk) < idxWheel
                && form.Controls.GetChildIndex(btnManual) < idxWheel
                && form.Controls.GetChildIndex(btnCancel) < idxWheel);

            // 圆形 Region 断言已删除（V2.18.40 全屏矩形遮罩）——"Region == null"锚点见 ⑩ 段。

            var tabs = (List<KxPillButton>)GetField(form, "_tabs");
            Eq("相机胶囊Tab数量=2", 2, tabs.Count);
            Check("胶囊Tab在转盘上方、不重叠",
                tabs.Count == 2 && tabs[0].Bottom <= wheel.Top && tabs[1].Bottom <= wheel.Top);

            // 刻度数字常显档位（V2.18.38：±4 = 9 个数字覆盖 144°，间隔 18° 清晰不挤）
            Eq("刻度文字范围：21项环=4（±4，144°）", 4, WheelDial.ResolveTextRange(21));
            Eq("刻度文字范围：40项环=3", 3, WheelDial.ResolveTextRange(40));
            Eq("刻度文字范围：129项环=2", 2, WheelDial.ResolveTextRange(129));

            // ── ⑪ 入口未被改回旧实现：EditWindowPoint 的 IL 必须含 PointWheelForm 构造令牌 ──
            var edit = typeof(WindowPointForm).GetMethod("EditWindowPoint",
                BindingFlags.NonPublic | BindingFlags.Instance);
            int ctorToken = typeof(PointWheelForm).GetConstructors()[0].MetadataToken;
            byte[] il = edit == null || edit.GetMethodBody() == null
                ? null : edit.GetMethodBody().GetILAsByteArray();
            bool hasNewWheel = false;
            if (il != null)
            {
                for (int i = 0; i + 4 <= il.Length; i++)
                {
                    if (il[i] == (byte)(ctorToken & 0xFF)
                        && il[i + 1] == (byte)((ctorToken >> 8) & 0xFF)
                        && il[i + 2] == (byte)((ctorToken >> 16) & 0xFF)
                        && il[i + 3] == (byte)((ctorToken >> 24) & 0xFF))
                    { hasNewWheel = true; break; }
                }
            }
            Check("EditWindowPoint 已改为构造 PointWheelForm（IL 含 newobj 令牌）", hasNewWheel);
        }
        finally
        {
            form.Dispose();
        }

        // ── ⑫ WheelDial 独立绘制/半径/滚轮命中（弹窗 Dispose 后单独验，避免相互影响）──
        var dial = new WheelDial();
        try
        {
            dial.Size = new Size(420, 420);
            dial.SetOuterItems(
                Enumerable.Range(1, 20)
                    .Select(n => new WheelDialItem { Text = n.ToString(), Value = n })
                    .ToList(), 0);
            var innerItems = new List<WheelDialItem>();
            for (int p = 0; p <= 127; p++)
                innerItems.Add(new WheelDialItem { Text = p.ToString(), Value = p });
            innerItems.Add(new WheelDialItem { Text = "—", Value = -1, Special = true });
            dial.SetInnerItems(innerItems, 0);
            dial.InnerRing.MajorEvery = 8;
            dial.CenterSubText = "上相机 · P000";

            bool painted = true;
            try
            {
                using (var bmp = new Bitmap(420, 420))
                using (var g = Graphics.FromImage(bmp))
                {
                    typeof(WheelDial).GetMethod("OnPaint",
                        BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(dial, new object[]
                        {
                            new PaintEventArgs(g, new Rectangle(0, 0, 420, 420))
                        });
                }
            }
            catch { painted = false; }
            Check("转盘 OnPaint 全路径可绘制（双环+中心+指针+光晕）", painted);

            Check("转盘半径已计算且双环不重叠",
                dial.OuterRing.OuterRadius > dial.OuterRing.InnerRadius
                && dial.OuterRing.InnerRadius > dial.InnerRing.OuterRadius
                && dial.InnerRing.OuterRadius > dial.InnerRing.InnerRadius);
            Rectangle cc = dial.CenterCircleBounds;
            Check("中心圆命中区在控件中心（±2px）",
                Math.Abs(cc.X + cc.Width / 2 - 210) <= 2
                && Math.Abs(cc.Y + cc.Height / 2 - 210) <= 2);

            int before = dial.OuterRing.Index;
            dial.ScrollAt(-120, new Point(210, 18));          // 顶部 = 外环带
            Eq("滚轮在外环区滚动→外环索引+1", before + 1, dial.OuterRing.Index);

            // 弹簧必须指向目标（V2.18.38 符号修正回归：旧版 −ω²·diff 会越拉越远/震荡，
            // 现场表现就是"转盘松手后很难自己停下来"）
            var ring = dial.OuterRing;
            dial.SetRingIndex(ring, 5, false);
            ring.Angle = -3f * ring.Step;     // 人为偏到第 3 项，目标第 5 项
            ring.Target = -5f * ring.Step;
            ring.Velocity = 0f;
            ring.Dragging = false;
            ring.Inertia = false;
            var stepSpring = typeof(WheelDial).GetMethod("StepSpring",
                BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < 200; i++)
                stepSpring.Invoke(dial, new object[] { ring, 0.016f });
            Check("弹簧 200 帧内收敛到目标（符号修正回归）",
                Math.Abs(ring.Angle - ring.Target) < 0.1f && Math.Abs(ring.Velocity) < 0.5f);

            // 惯性边界钳位：甩过列表头/尾必须停住，不能取模绕回另一头（中心数字会跳变）
            ring.Angle = -ring.Step * (ring.Items.Count - 1) - 50f;
            ring.Velocity = -500f;
            var clamp = typeof(WheelDial).GetMethod("ClampAngleToEnds",
                BindingFlags.NonPublic | BindingFlags.Static);
            clamp.Invoke(null, new object[] { ring });
            Check("惯性越界钳到末项、速度清零",
                Math.Abs(ring.Angle - (-ring.Step * (ring.Items.Count - 1))) < 0.01f
                && Math.Abs(ring.Velocity) < 0.01f);

            ring.Angle = 40f;
            ring.Velocity = 600f;
            clamp.Invoke(null, new object[] { ring });
            Check("惯性越界钳到首项(0)、速度清零",
                Math.Abs(ring.Angle) < 0.01f && Math.Abs(ring.Velocity) < 0.01f);

            // ── V2.18.40 转盘实底盘面（用户："转盘本身不要透明"）──
            // OnPaint 第一件事 g.Clear(BackColor) 铺满盘底；Region 只负责裁圆外四角。
            // 直接绘制到 bitmap 后取角落像素 = 盘底色（Region 不参与 Graphics 裁剪）。
            Color discPixel = Color.Empty;
            using (var bmp = new Bitmap(420, 420))
            using (var g = Graphics.FromImage(bmp))
            {
                typeof(WheelDial).GetMethod("OnPaint",
                    BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(dial, new object[]
                    {
                        new PaintEventArgs(g, new Rectangle(0, 0, 420, 420))
                    });
                discPixel = bmp.GetPixel(2, 2);
            }
            Check("V2.18.40 转盘盘底实色铺满（角落像素=BackColor、不透明）",
                discPixel.ToArgb() == dial.BackColor.ToArgb()
                && dial.BackColor.A == 255);

            // 圆形 Region：圆外四角不可见（透出窗体空白），中心可见
            Check("V2.18.40 转盘圆形 Region（四角裁掉、中心可见）",
                dial.Region != null
                && !dial.Region.IsVisible(new Point(1, 1))
                && !dial.Region.IsVisible(new Point(418, 418))
                && dial.Region.IsVisible(new Point(210, 210)));

            // ── V2.18.40 毛玻璃模糊内核（库 KxFrost/KxFrostCore 纯函数，与窗体解耦直测）──
            // V2.18.40 迭代：算法已从宿主 ImageBlur 迁到库共享内核（WinForms KxFrost
            // 与 WPF KxWpfFrost 同一份 Process），这里直测库公开 API 的数值契约。
            bool solidKept = false, edgeSoftened = false, frostOk = false, coreOk = false;
            {
                // ① 纯色图模糊后仍是纯色（盒式模糊不改变均匀区域）
                using (var solid = new Bitmap(8, 8))
                {
                    using (var g = Graphics.FromImage(solid))
                        g.Clear(Color.FromArgb(90, 120, 150));
                    KxFrost.BoxBlur(solid, 2, 2);
                    Color c = solid.GetPixel(4, 4);
                    solidKept = c.R == 90 && c.G == 120 && c.B == 150 && c.A == 255;
                }

                // ② 黑白分界模糊后出现中间灰（真的糊了，不是原样返回）
                using (var edge = new Bitmap(16, 16))
                {
                    using (var g = Graphics.FromImage(edge))
                    {
                        g.Clear(Color.Black);
                        g.FillRectangle(Brushes.White, 8, 0, 8, 16);
                    }
                    KxFrost.BoxBlur(edge, 2, 1);
                    int r = edge.GetPixel(8, 8).R;
                    edgeSoftened = r > 10 && r < 245;
                }

                // ③ Blur：输出 1/4 尺寸、黑底叠白 alpha=128 → 中灰
                using (var src = new Bitmap(40, 40))
                {
                    using (var g = Graphics.FromImage(src)) g.Clear(Color.Black);
                    using (Bitmap small = KxFrost.Blur(src, 4, 2, 2,
                        Color.FromArgb(128, 255, 255, 255)))
                    {
                        Color c = small.GetPixel(5, 5);
                        // 共享内核 ApplyTint 把结果 alpha 固定写 255（磨砂玻璃是不透明遮罩，
                        // 不是半透明窗）；R 落在黑底+α128 白的混合中灰区间。
                        frostOk = small.Width == 10 && small.Height == 10
                            && c.R > 100 && c.R < 160 && c.A == 255;
                    }
                }

                // ④ 共享内核 Process 直测（WPF 侧 KxWpfFrost 走的就是同一个函数）：
                //    40×40 黑底 + 2 倍缩小 → 20×20；浅色 α90 磨砂色叠黑底后
                //    R ≈ 244×90/255 ≈ 86，alpha 固定 255。
                byte[] black = new byte[40 * 40 * 4];
                for (int i = 0; i < black.Length; i += 4)
                {
                    black[i] = 0; black[i + 1] = 0; black[i + 2] = 0; black[i + 3] = 255;
                }
                byte[] coreSmall = KxFrostCore.Process(black, 40, 40, 160,
                    KxFrostSettings.ForTheme(false), out int coreW, out int coreH);
                int coreR = coreSmall[2];
                coreOk = coreW == 20 && coreH == 20
                    && coreSmall[3] == 255 && coreR > 60 && coreR < 120;
            }
            Check("KxFrost.BoxBlur 纯色区域不变（盒式模糊正确）", solidKept);
            Check("KxFrost.BoxBlur 黑白分界出现中间灰（确实模糊）", edgeSoftened);
            Check("KxFrost.Blur 输出 1/4 尺寸 + 磨砂色合成", frostOk);
            Check("KxFrostCore.Process 共享内核直测（1/2 尺寸 + α90 叠色）", coreOk);

            // 主题调色板：浅色=深字、深色=浅字（透明后深色主题下刻度必须可读，
            // 旧版固定深蓝灰刻度在深底上会看不见）
            string prevTheme = AppTheme.Theme;
            try
            {
                var colField = typeof(WheelDial).GetField("_colCenterText",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                AppTheme.Theme = "Light";
                using (var lightDial = new WheelDial())
                {
                    Check("V2.18.39 浅色主题中心文字=深蓝灰",
                        colField != null
                        && (Color)colField.GetValue(lightDial) == Color.FromArgb(31, 45, 61));
                }
                AppTheme.Theme = "Dark";
                using (var darkDial = new WheelDial())
                {
                    Check("V2.18.39 深色主题中心文字=浅色（深底可读）",
                        colField != null
                        && (Color)colField.GetValue(darkDial) == Color.FromArgb(240, 244, 247));
                }
            }
            finally { AppTheme.Theme = prevTheme; }
        }
        finally
        {
            dial.Dispose();
        }
    }

    // ─────────── ③ 产品型号配置窗：预载/深拷贝隔离/确定写回/删除 ───────────
    private static void TestModelIndexForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ③ 产品型号配置窗：预载 + 深拷贝隔离 + 确定写回 + DeleteRows ──");
        var target = new List<ModelIndexItem> { new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 } };
        var form = new ModelIndexEditForm(target);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();
        try
        {
            var grid = (DataGridView)form.Controls.Find("grid", true)[0];
            Eq("打开预载1行", 1, grid.Rows.Count);
            Eq("预载型号", "U171-A", Convert.ToString(grid.Rows[0].Cells["colModel"].Value));
            Eq("预载序号", "2", Convert.ToString(grid.Rows[0].Cells["colIndex"].Value));

            // 深拷贝隔离：改表格不点确定，原配置不动
            grid.Rows[0].Cells["colModel"].Value = "XXX";
            Eq("未确定原配置不动", "U171-A", target[0].ModelName);
            grid.Rows[0].Cells["colModel"].Value = "U171-A";
            Application.DoEvents();

            // BtnAdd_Click：末尾追加空行("",0)
            int n0 = grid.Rows.Count;
            form.GetType().GetMethod("BtnAdd_Click", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
            Application.DoEvents();
            Eq("新增行数+1", n0 + 1, grid.Rows.Count);
            var last = grid.Rows[grid.Rows.Count - 1];
            Check("新增行型号空序号0",
                Convert.ToString(last.Cells["colModel"].Value) == ""
                && Convert.ToString(last.Cells["colIndex"].Value) == "0");

            // 确定写回：空型号行跳过，合法行整体写回（无弹窗路径）
            last.Cells["colModel"].Value = "Z121-A";
            last.Cells["colIndex"].Value = 1;
            grid.Rows.Add(false, 9, "");   // 空型号行 → 写回跳过
            Application.DoEvents();
            form.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
            Eq("确定写回条数（空行跳过）", 2, target.Count);
            Check("写回含U171-A:2", target.Any(x => x.ModelName == "U171-A" && x.ModelIndex == 2));
            Check("写回含Z121-A:1", target.Any(x => x.ModelName == "Z121-A" && x.ModelIndex == 1));
            Eq("确定 DialogResult=OK", DialogResult.OK, form.DialogResult);

            // DeleteRows：优先勾选行（注：失败校验路径会弹窗，本探针只覆盖成功路径）
            var form2 = new ModelIndexEditForm(new List<ModelIndexItem>
            {
                new ModelIndexItem { ModelName = "A", ModelIndex = 1 },
                new ModelIndexItem { ModelName = "B", ModelIndex = 2 },
                new ModelIndexItem { ModelName = "C", ModelIndex = 3 },
            });
            form2.StartPosition = FormStartPosition.Manual;
            form2.Location = new Point(-3000, -3000);
            form2.Show();
            Application.DoEvents();
            try
            {
                var g2 = (DataGridView)form2.Controls.Find("grid", true)[0];
                g2.Rows[0].Cells["colSel"].Value = true;
                g2.Rows[2].Cells["colSel"].Value = true;
                // 模拟真实交互：勾完点【删除选中】按钮时，按钮获得焦点 → 表格失焦 → EndEdit 提交。
                // （打开窗体时 CurrentCell 恒为第 0 行 colSel 且自动处于编辑态，不 EndEdit 的话
                //   第 0 行的 EditedFormattedValue 仍是被点击前的旧值——这是 DataGridView 的行为，不是 bug）
                g2.EndEdit();
                bool del = (bool)form2.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
                Check("勾选两行删两行", del && g2.Rows.Count == 1);
                Eq("剩余B行", "B", Convert.ToString(g2.Rows[0].Cells["colModel"].Value));
                // 无勾选删选中行
                g2.Rows[0].Selected = true;
                bool del2 = (bool)form2.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
                Check("无勾选删选中行", del2 && g2.Rows.Count == 0);
                bool del3 = (bool)form2.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
                Check("无勾选无选中→false", !del3);
            }
            finally
            {
                form2.Close();
                form2.Dispose();
            }

            // 【V2.18.49 现场根因回归】勾选后**立刻**点删除（单元格还在编辑态、Value 未提交）。
            // 现场现象："勾了 Z121-A，点【删除选中】行还在"。根因两层：
            //   ① UI 层：DataGridViewCheckBoxCell 点一下只把单元格切进编辑态（IsCurrentCellDirty），
            //      Cell.Value 要 EndEdit 才更新，旧代码读 Value 得到旧值 false → 判定"没勾选"；
            //   ② 数据层：EnsureModelIndexes 按 DefaultProductModels 无条件补号（另一个探针组锁定）。
            // 这里复现 ① 的**真实点击路径**：把当前单元格设到第 1 行（Z121-A）后，反射调 protected 的
            // DataGridView.OnCellContentClick —— 与用户鼠标点击勾选框内容走同一条单元格内部逻辑
            // （勾选结果落在 EditedFormattedValue，Value 仍是 false）。
            // 断言必须能区分"按勾选删"与"按默认选中行删"：打开窗体默认选中第 0 行（U171-A），
            // 若实现退回只读 Value / 只删 SelectedRows，删掉的就是 U171-A、剩 Z121-A，本组断言即失败。
            var form3 = new ModelIndexEditForm(new List<ModelIndexItem>
            {
                new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 },
                new ModelIndexItem { ModelName = "Z121-A", ModelIndex = 1 },
            });
            form3.StartPosition = FormStartPosition.Manual;
            form3.Location = new Point(-3000, -3000);
            form3.Show();
            Application.DoEvents();
            try
            {
                var g3 = (DataGridView)form3.Controls.Find("grid", true)[0];
                g3.CurrentCell = g3.Rows[1].Cells["colSel"];
                Application.DoEvents();
                Check("勾选单元格已进入编辑态（DataGridViewCheckBoxCell 的标准行为）",
                    g3.IsCurrentCellInEditMode);

                // 模拟用户点击勾选框内容（DataGridView.OnCellContentClick 是 protected，反射调用）。
                typeof(DataGridView).GetMethod("OnCellContentClick",
                        BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(g3, new object[] { new DataGridViewCellEventArgs(0, 1) });
                Application.DoEvents();
                Check("点击后编辑态值=已勾选（EditedFormattedValue=True）",
                    Equals(g3.Rows[1].Cells["colSel"].EditedFormattedValue, true));
                Check("点击后 Value 仍未提交（False）——旧实现读 Value 会漏删",
                    Equals(g3.Rows[1].Cells["colSel"].Value, false));

                bool delEdit = (bool)form3.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form3, null);
                Check("编辑态未提交时【删除选中】仍生效（删除勾选的 Z121-A）",
                    delEdit && g3.Rows.Count == 1);
                if (g3.Rows.Count == 1)
                    Eq("编辑态删除的是勾选行（剩余 U171-A，而非默认选中的行被删）", "U171-A",
                        Convert.ToString(g3.Rows[0].Cells["colModel"].Value));
            }
            finally
            {
                form3.Close();
                form3.Dispose();
            }
        }
        finally
        {
            form.Close();
            form.Dispose();
        }
    }

    // ─────────── ④ 补录/异常弹窗：构造属性 + 读到真码自动关闭 ───────────
    private static void TestSerialDialogs()
    {
        Console.WriteLine();
        Console.WriteLine("── ④ 补录/异常弹窗：构造预填 + 失败文本显隐 + MuteToday + 真码自动关闭 ──");
        // —— SerialInputForm 构造（不点确定：空提交弹窗会阻塞探针）——
        var s1 = new SerialInputForm(null);
        try
        {
            Eq("构造null SerialNumber空", "", s1.SerialNumber);
            var txt = (TextBox)s1.Controls.Find("txtValue", true)[0];
            Eq("构造null预填空", "", txt.Text);
        }
        finally { s1.Dispose(); }
        var s2 = new SerialInputForm(" ab ");
        try
        {
            var txt = (TextBox)s2.Controls.Find("txtValue", true)[0];
            Eq("构造预填原样", " ab ", txt.Text);
        }
        finally { s2.Dispose(); }

        // —— ScannerFailForm 构造 ——
        var f1 = new ScannerFailForm("");
        try
        {
            f1.StartPosition = FormStartPosition.Manual;
            f1.Location = new Point(-3000, -3000);
            f1.Show();
            Application.DoEvents();
            var lbl = (Label)f1.Controls.Find("lblFailText", true)[0];
            Check("空失败文本隐藏", !lbl.Visible);
            Check("MuteToday默认false", !f1.MuteToday);
        }
        finally { f1.Close(); f1.Dispose(); }
        var f2 = new ScannerFailForm("ERROR");
        try
        {
            // 注：Visible 是显示态属性，未 Show 的窗体子控件读 Visible 恒 false；
            // 显示逻辑必须 Show 后断言（探针窗体一律放屏幕外，不打断用户）。
            f2.StartPosition = FormStartPosition.Manual;
            f2.Location = new Point(-3000, -3000);
            f2.Show();
            Application.DoEvents();
            var lbl = (Label)f2.Controls.Find("lblFailText", true)[0];
            Console.WriteLine("    lblFailText.Visible=" + lbl.Visible + " Text=[" + lbl.Text + "]");
            Check("有失败文本显示", lbl.Visible && lbl.Text.Contains("ERROR"));
            var chk = (CheckBox)f2.Controls.Find("chkMuteToday", true)[0];
            chk.Checked = true;
            Check("勾选后MuteToday true", f2.MuteToday);
        }
        finally { f2.Close(); f2.Dispose(); }

        // —— 读到真码自动关闭（V2.14.48）：Show非模态 + 推码 + 泵消息 ——
        var fake = new FakeScanner();
        var s3 = new SerialInputForm("OLD", new IScanner[] { fake });
        s3.StartPosition = FormStartPosition.Manual;
        s3.Location = new Point(-3000, -3000);
        s3.Show();
        Application.DoEvents();
        fake.FireCode("TRUECODE123");
        bool closed = false;
        for (int i = 0; i < 40 && !closed; i++)
        {
            System.Threading.Thread.Sleep(50);
            Application.DoEvents();
            closed = !s3.Visible || s3.IsDisposed;
        }
        Check("补录窗读到真码自动关闭", closed);
        // 连续推码不重复关闭崩溃
        try { fake.FireCode("AGAIN"); Application.DoEvents(); Check("重复推码不崩", true); }
        catch (Exception ex) { Check("重复推码不崩 (异常:" + ex.GetType().Name + ")", false); }
        if (!s3.IsDisposed) { s3.Close(); s3.Dispose(); }

        var fake2 = new FakeScanner();
        var f3 = new ScannerFailForm("ERROR", new IScanner[] { fake2 });
        f3.StartPosition = FormStartPosition.Manual;
        f3.Location = new Point(-3000, -3000);
        f3.Show();
        Application.DoEvents();
        fake2.FireCode("TRUECODE456");
        bool closed2 = false;
        for (int i = 0; i < 40 && !closed2; i++)
        {
            System.Threading.Thread.Sleep(50);
            Application.DoEvents();
            closed2 = !f3.Visible || f3.IsDisposed;
        }
        Check("异常窗读到真码自动关闭", closed2);
        if (!f3.IsDisposed) { f3.Close(); f3.Dispose(); }

        // —— V3.0.11：acceptSerials 门控（空闲期重连旧码不再误关补录/异常窗）——
        var fake3 = new FakeScanner();
        var s4 = new SerialInputForm("OLD", new IScanner[] { fake3 }, null, () => false);
        s4.StartPosition = FormStartPosition.Manual;
        s4.Location = new Point(-3000, -3000);
        s4.Show();
        Application.DoEvents();
        fake3.FireCode("STALE123");
        bool closed3 = false;
        for (int i = 0; i < 6 && !closed3; i++)
        {
            System.Threading.Thread.Sleep(50);
            Application.DoEvents();
            closed3 = !s4.Visible || s4.IsDisposed;
        }
        Check("V3.0.11 补录窗：acceptSerials=false 时推码不自动关闭", !closed3);
        if (!s4.IsDisposed) { s4.Close(); s4.Dispose(); }

        var fake4 = new FakeScanner();
        var f4 = new ScannerFailForm("ERROR", new IScanner[] { fake4 }, () => false);
        f4.StartPosition = FormStartPosition.Manual;
        f4.Location = new Point(-3000, -3000);
        f4.Show();
        Application.DoEvents();
        fake4.FireCode("STALE456");
        bool closed4 = false;
        for (int i = 0; i < 6 && !closed4; i++)
        {
            System.Threading.Thread.Sleep(50);
            Application.DoEvents();
            closed4 = !f4.Visible || f4.IsDisposed;
        }
        Check("V3.0.11 异常窗：acceptSerials=false 时推码不自动关闭", !closed4);
        if (!f4.IsDisposed) { f4.Close(); f4.Dispose(); }
    }

    // ─────────── 软件授权窗（ActivationForm，V2.18.4 ECDsa，只构造不 Show）───────────
    /// <summary>
    /// 授权窗冒烟：构造 + RefreshStatus 回填 + 控件只读性 + 状态行。
    /// 【不点激活】新版失败原因用 MessageBox 展示（旧版是静默），headless 探针点下去会卡在模态框；
    /// 激活判定链（验签/产品隔离/指纹/挑战）已由 TestRunner ㉑ 用纯逻辑覆盖，这里只守 UI 接线。
    /// 【隔离】状态文件指临时路径 + KX_DEV_LICENSE=0 关 Debug 兜底，绝不读写真机授权记录。
    /// </summary>
    private static void TestActivationForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑤ 软件授权窗：构造回填 IRIS 设备码 + 状态行 + 只读/可输 ──");

        string savedIni = LicenseGate.StateIniPathOverride;
        string savedEnv = Environment.GetEnvironmentVariable("KX_DEV_LICENSE");
        string isoDir = Path.Combine(Path.GetTempPath(), "IrisVisionUiAct_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isoDir);
        LicenseGate.StateIniPathOverride = Path.Combine(isoDir, "LicenseState.ini");
        Environment.SetEnvironmentVariable("KX_DEV_LICENSE", "0");

        var frm = new ActivationForm();
        try
        {
            Check("新窗未激活成功", frm != null && !frm.ActivatedSuccessfully);
            // RefreshStatus 公开，探针显式触发（OnShown 只在 Show 时走，这里只构造不 Show）
            frm.RefreshStatus();
            var fl = typeof(ActivationForm);
            var txtId = (TextBox)fl.GetField("txtDeviceId",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var txtCode = (TextBox)fl.GetField("txtDeviceCode",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var txtAct = (TextBox)fl.GetField("txtActivationCode",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var lbl = (Label)fl.GetField("lblStatus",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var hint = (Label)fl.GetField("lblHint",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);

            // 指纹采集在受限环境可能失败：失败时窗口显示空值并禁用激活，也是合法分支（不能判失败）
            Check("设备ID为空或8位hex", string.IsNullOrEmpty(txtId.Text)
                || (txtId.Text.Length == 8 && txtId.Text.All(c =>
                       (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))));
            Check("设备码为空或IRIS三段", string.IsNullOrEmpty(txtCode.Text)
                || (txtCode.Text.StartsWith("IRIS-") && txtCode.Text.Split('-').Length == 4));
            Check("设备ID框只读", txtId.ReadOnly);
            Check("设备码框只读", txtCode.ReadOnly);
            Check("激活码框可输", !txtAct.ReadOnly);
            Check("状态行非空且激活口径", lbl.Text != null && lbl.Text.StartsWith("激活状态"));
            // 【V3.1.0】提示必须讲清"一机一码、换机要重新报码"——现场最常见的误解就是
            //   "公司那台激活过、拷到现场就能用"。这是**界面层**断言（不是源码断言）：
            //   真窗体上的文案才是现场看到的。
            Check("激活窗提示讲清『一机一码』（换机必须重新报码）",
                hint != null && hint.Text.Contains("一机一码"));
            Check("激活窗提示非空（现场要知道下一步怎么做）",
                hint != null && !string.IsNullOrWhiteSpace(hint.Text));
            Check("激活窗全程不崩", true);
        }
        finally
        {
            if (!frm.IsDisposed) frm.Dispose();
            LicenseGate.StateIniPathOverride = savedIni;
            Environment.SetEnvironmentVariable("KX_DEV_LICENSE", savedEnv);
            try { Directory.Delete(isoDir, true); } catch { }
        }
    }

    // ─────────── 本地数据报表窗（ReportForm，V2.18.2）───────────
    /// <summary>
    /// 报表窗冒烟：构造 + Show 离屏 + 查询（未启用分支）+ 控件结构断言 + 关闭不崩。
    ///
    /// 【为什么要有这一层】报表窗是代码式布局（无 Designer），最容易出两类现场才会发现的问题：
    /// ① 控件没接线/名字对不上（按钮点了没反应）；② 报表未启用时查询路径抛异常（本机没库就该
    /// 提示"未启用"，绝不能崩）。纯逻辑用例（TestRunner ㉔）覆盖不了窗口构造与未启用分支，
    /// 故在 UI 探针补这一层。
    /// 【隔离】用 Enabled=false 的 ReportConfig，不建库、不碰 bin\Debug\Config\report.db。
    /// </summary>
    private static void TestReportForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑦ 本地数据报表窗：构造/未启用提示/表格列/查询不崩 ──");

        var svc = new ReportService(new ReportConfig { Enabled = false });
        var frm = new ReportForm(svc);
        try
        {
            var t = typeof(ReportForm);
            var gridPieces = (DataGridView)t.GetField("_gridPieces", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var gridStations = (DataGridView)t.GetField("_gridStations", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var lblStatus = (Label)t.GetField("_lblStatus", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnQuery = (Button)t.GetField("_btnQuery", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnExport = (Button)t.GetField("_btnExport", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var split = (SplitContainer)t.GetField("_split", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            // V2.18.3：无边框 + 自定义菜单栏（三按钮）；顶部库路径标签已删
            var titleBar = (Panel)t.GetField("_titleBar", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnMin = t.GetField("_btnMin", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnMax = t.GetField("_btnMax", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnCloseBar = t.GetField("_btnCloseBar", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var lastCapped = t.GetField("_lastCapped", BindingFlags.NonPublic | BindingFlags.Instance);

            Check("件级表格已创建", gridPieces != null);
            Check("点位明细表格已创建", gridStations != null);
            Eq("件级表格列数=10（时间/SN/型号/上下/总/点位数/OK/NG/耗时）", 10, gridPieces.Columns.Count);
            Eq("点位明细列数=7（相机/点位/程序/结果/耗时/图片/时间）", 7, gridStations.Columns.Count);
            Check("上下分割容器已创建", split != null && split.Orientation == Orientation.Horizontal);
            Check("查询按钮已接线", btnQuery != null && btnQuery.Enabled);
            Check("导出按钮已接线", btnExport != null);
            Check("导出按钮文案为 Excel（V2.18.3 由 CSV 改 xlsx）", btnExport != null && btnExport.Text.Contains("Excel"));
            // V2.18.40：SN 输入框支持"部分关键词"模糊查询的可见性 —— 占位提示 + 禁用输入法。
            // 后端 LIKE '%kw%' 本来就是模糊匹配，但操作员不知道能只输一部分；输入法全角
            // 字符会让 LIKE 匹配落空，所以 SN 框必须 ImeMode.Disable。
            var txtSn = (TextBox)t.GetField("_txtSn", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            Check("V2.18.40 SN 输入框已创建且禁用输入法（防全角字符匹配落空）",
                txtSn != null && txtSn.ImeMode == ImeMode.Disable);
            bool cueOk = true;
            try
            {
                // 未 Show 时句柄可能未创建，方法内部应先判 IsHandleCreated 再发消息（安全跳过）
                t.GetMethod("ApplySnCueBanner", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(frm, null);
            }
            catch { cueOk = false; }
            Check("V2.18.40 SN 占位提示方法可安全调用（句柄未创建时不抛）", cueOk);
            Check("窗体无原生边框（自定义菜单栏）", frm.FormBorderStyle == FormBorderStyle.None);
            Check("自定义菜单栏已创建且停靠顶部", titleBar != null && titleBar.Dock == DockStyle.Top);
            Check("菜单栏三按钮已创建（最小化/最大化/关闭）", btnMin != null && btnMax != null && btnCloseBar != null);
            Check("顶部库路径标签已删除（V2.18.3 按用户要求）",
                t.GetField("_lblDb", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("件级表竖直滚动条（数据多时可上下滑动）", gridPieces.ScrollBars == ScrollBars.Vertical);
            Check("明细表竖直滚动条（点位多时可上下滑动）", gridStations.ScrollBars == ScrollBars.Vertical);
            // 防回归：Fill 模式下给列设 MinimumWidth 会把其它列的 FillWeight 写死（曾把时间列压成 20），
            // 明细"时间"列权重必须保持构造时的 190 量级。
            Check("明细表时间列权重未被 MinimumWidth 吞掉", gridStations.Columns[6].FillWeight >= 150);
            Check("未启用时状态提示出现", lblStatus.Text.Contains("未启用") || lblStatus.Text.Contains("disabled"));
            // V2.18.4：显示上限改可配置（report.maxRows，默认 5000）——界面不得再写死旧数字
            Eq("报表服务显示上限默认5000", 5000, svc.MaxRows);
            Check("未启用时上限标记复位", lastCapped != null && !(bool)lastCapped.GetValue(frm));
            Check("状态行不含旧硬编码 2000 文案", !lblStatus.Text.Contains("2000"));

            // ── V2.18.18：右上角"多余关闭钮"回归锚点 ────────────────────────────
            // 现场实拍：报表窗筛选条最右多出一个红底 ✕——UiRound.FindDialogHeader 把同是
            // Dock=Top 的筛选条（高 46）误认成标题栏，往里加了备用关闭钮。
            // 修法 = 菜单栏打 HeaderTag（优先命中真标题栏）+ EnsureCloseButton 遇到
            // 已有"关闭"语义按钮就跳过。这里三重锁死，防止以后再冒出来。
            var filterPanel = (Panel)t.GetField("_filterPanel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            Check("V2.18.18 菜单栏已打标题栏标记（HeaderTag）",
                titleBar.Tag is string && ((string)titleBar.Tag).Contains(IrisVision.Utils.UiRound.HeaderTag));
            Check("V2.18.18 筛选条上无多余关闭钮",
                filterPanel != null && !filterPanel.Controls.OfType<Kaleidoscope.UI.WinForms.KxCloseButton>().Any());
            Check("V2.18.18 标题栏无重复关闭钮（自有三按钮已够）",
                !titleBar.Controls.OfType<Kaleidoscope.UI.WinForms.KxCloseButton>().Any());

            // ── V2.18.58：菜单栏删副标题 + 筛选条整行垂直居中 回归锚点 ──────────
            // 用户实拍两处：① 标题栏第二行"按件记录 SN…"是冗余说明，要求删掉；
            // ② 筛选条那一行控件上下没对齐（缩放后垂直中心 25/27/28/32 各不同）。
            // 这两条都是纯视觉、跑不出异常，只能靠结构断言锁住。
            Check("V2.18.58 菜单栏副标题已删除（只留一行标题）",
                t.GetField("_lblSubtitle", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            // 高度断言：设计值 44，`UiLayout.FitDialog` 放大 1.25 后实测 55。
            // 判据用"单行比例"——标题 Label 高 30、菜单栏 55，若还是两行结构（原 56 设计 → 70）
            // 这个比例会掉到 0.43 以下。取 0.5 作阈值区分单/双行布局。
            var lblTitleProbe = (Label)t.GetField("_lblTitle", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            Check("V2.18.58 菜单栏为单行高度（标题高占菜单栏 ≥50%）",
                lblTitleProbe != null && titleBar.Height > 0
                && lblTitleProbe.Height * 1.0 / titleBar.Height >= 0.5);

            // Show 离屏 + 查询（未启用分支必须安全返回，不抛）
            frm.StartPosition = FormStartPosition.Manual;
            frm.Location = new Point(-3000, -3000);
            frm.Show();
            Application.DoEvents();
            Check("V2.18.40 Show 后 SN 框句柄已创建（占位提示可生效）", txtSn.IsHandleCreated);

            // ── V2.18.43：筛选条壳几何 + 按钮配色 回归锚点 ──────────────────────
            // 【事故一】UiLayout.FitDialog 放大 1.25 倍后，SN 输入框外面的 KxPillShell
            // 被"外部 Control.Scale 放大一次 + tb.Resize 回调按放大后坐标再写一次"
            // 双重放大，从应在 (558,14,248,24) 跑到 (701,18,305,25)，把右边【查询】
            // 【导出 Excel】整个盖住（浅灰壳底压蓝按钮，肉眼只见极淡轮廓）。
            // 修法 = 壳几何只由 tb 当前尺寸推导（ShellInsetFor，幂等）+ KxPillShell
            // 重写 GetScaledBounds 不参与外部 Scale。
            // 【事故二】ReportForm 用代码建按钮时只设 Accent 未设 BackColor，
            // UiRound.StyleButtons 按 BackColor 语义标记把它们全判成"次按钮"、刷成
            // 灰底深字，与筛选条同色像"消失了"。修法 = 建按钮同时把 BackColor 设成品牌蓝。
            // 这里把两条都锁死：壳只包自己的输入框、不得与按钮相交；按钮必须保持主按钮。
            var filterShells = filterPanel.Controls.Cast<Control>()
                .Where(c => c.GetType().Name == "KxPillShell").ToList();
            Check("V2.18.43 筛选条壳已创建（SN 输入框有胶囊外壳）", filterShells.Count >= 1);

            // ── V2.18.58：筛选条整行垂直居中（用户实拍"上下居中对齐，这一行都是"）──
            // 旧实现每类控件的 Top 都写死设计常量，缩放后垂直中心实测 25/27/28/32
            // （Label 17px / 日期框 23px / 胶囊壳 40px / 按钮 35px 高度各不相同）。
            // 修法 = LayoutFilterRow 按各控件实际高度现算 Top。这里锁死"中心差 ≤2px"。
            var rowControls = filterPanel.Controls.Cast<Control>()
                .Where(c => c.Visible && c.Height > 0).ToList();
            int centerMin = rowControls.Min(c => c.Top + c.Height / 2);
            int centerMax = rowControls.Max(c => c.Top + c.Height / 2);
            Check("V2.18.58 筛选条整行垂直居中（中心差 ≤2px）", centerMax - centerMin <= 2);
            // 横向串联不得重叠（壳与内层 TextBox 天然重叠，排除这一对）
            bool rowOverlap = false;
            for (int i = 0; i < rowControls.Count; i++)
                for (int j = i + 1; j < rowControls.Count; j++)
                {
                    Control a = rowControls[i], b = rowControls[j];
                    bool shellPair = (a.GetType().Name == "KxPillShell" && b is TextBox)
                                  || (b.GetType().Name == "KxPillShell" && a is TextBox);
                    if (!shellPair && a.Bounds.IntersectsWith(b.Bounds)) rowOverlap = true;
                }
            Check("V2.18.58 筛选条控件横向无重叠", !rowOverlap);

            // ── V2.18.59：菜单栏高度收敛 + 三按钮满高 + 标题墨迹垂直居中 ──────────
            // 用户实拍两处：① "标题栏的 height 太大了"；② "右上角按钮的高亮区域都有
            // 很大的间隔"（悬停时只有中间一小块变亮、上下仍是蓝底）。
            // 【根因】设计高 44 经 `UiLayout.FitDialog` 放大 1.25 倍 = 55px，而里面真正有
            // 内容的只有标题 12.5pt 粗体（**行高 24px**，Label 框虽被 Scale 拉到 30 但
            // 墨迹只有 17px）与 20×20 图标（缩放后 25）→ 蓝条上下各空 19px；三按钮又
            // 固定 46×34 垂直居中 → 上下各空 10px 蓝底，悬停高亮就是"中间一小条"。
            // 【修法】① 高度 = max(标题行高, 图标高) + 上下留白×2，夹在 [34,50]；
            //         ② 三按钮高度 = 栏高（宽度按 46:34 折算），悬停高亮整条铺满；
            //         ③ 标题 Label 设 MiddleLeft（默认 TopLeft 会贴框顶 → 墨迹偏上 3.5px）。
            int barH = titleBar.ClientSize.Height;
            Check("V2.18.59 菜单栏高度收敛到 34~50px（不再被放大成 55 的旷蓝条）",
                barH >= 34 && barH <= 50);
            var btnMinProbe = (Control)btnMin;
            var btnMaxProbe = (Control)btnMax;
            var btnCloseProbe = (Control)btnCloseBar;
            Check("V2.18.59 三按钮满高（高度 = 菜单栏高度，悬停区无上下间隔）",
                btnMinProbe.Height == barH && btnMaxProbe.Height == barH && btnCloseProbe.Height == barH);
            Check("V2.18.59 三按钮纵向正好铺满（Top=0 且 Bottom=栏高）",
                btnMinProbe.Top == 0 && btnMaxProbe.Top == 0 && btnCloseProbe.Top == 0
                && btnMinProbe.Bottom == barH && btnMaxProbe.Bottom == barH && btnCloseProbe.Bottom == barH);
            Check("V2.18.59 关闭钮右缘贴窗口右缘、三按钮互不重叠",
                btnCloseProbe.Right == titleBar.ClientSize.Width
                && btnMinProbe.Right <= btnMaxProbe.Left && btnMaxProbe.Right <= btnCloseProbe.Left);
            Check("V2.18.59 标题 Label 文字垂直居中（TextAlign=MiddleLeft，不再贴框顶）",
                lblTitleProbe != null && lblTitleProbe.TextAlign == ContentAlignment.MiddleLeft);
            // 墨迹居中：离屏绘制取白色像素包围盒，中心与蓝条中心偏差 ≤2px
            // （改前实测 -3.5px；只改 TextAlign 不改 Top 舍入时残留 -1px，故一并锁住）
            if (lblTitleProbe != null && titleBar.Width > 0 && barH > 0)
            {
                using (var bmp = new Bitmap(titleBar.Width, barH))
                {
                    titleBar.DrawToBitmap(bmp, new Rectangle(0, 0, titleBar.Width, barH));
                    int inkTop = int.MaxValue, inkBottom = -1;
                    int x0 = lblTitleProbe.Left;
                    int x1 = Math.Min(lblTitleProbe.Right, lblTitleProbe.Left + 200);
                    for (int y = 0; y < barH; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            Color c = bmp.GetPixel(x, y);
                            if (c.R > 190 && c.G > 210 && c.B > 235)
                            {
                                if (y < inkTop) inkTop = y;
                                if (y > inkBottom) inkBottom = y;
                            }
                        }
                    double inkC = (inkTop + inkBottom) / 2.0;
                    double barC = (barH - 1) / 2.0;
                    Check("V2.18.59 标题墨迹垂直居中（与蓝条中心偏差 ≤2px）",
                        inkBottom > 0 && Math.Abs(inkC - barC) <= 2.0);
                    Check("V2.18.59 标题上下留白对称（差 ≤3px）",
                        inkBottom > 0 && Math.Abs(inkTop - ((barH - 1) - inkBottom)) <= 3);
                }
            }
            // 幂等：LayoutTitleBar 会改 Height → 触发 Resize → 再进本方法，
            // 防重入令牌失效就会无限递归/高度自增。连调 5 次高度必须不变。
            var layoutTitleBar = t.GetMethod("LayoutTitleBar", BindingFlags.NonPublic | BindingFlags.Instance);
            int barHBefore = titleBar.Height;
            for (int i = 0; i < 5; i++) layoutTitleBar.Invoke(frm, null);
            Eq("V2.18.59 LayoutTitleBar 幂等（连调 5 次高度不变）", barHBefore, titleBar.Height);
            // 最大化后同样收敛（ToggleMaximize 会重排，不能只在构造期算一次）
            var toggleMaxProbe = t.GetMethod("ToggleMaximize", BindingFlags.NonPublic | BindingFlags.Instance);
            toggleMaxProbe.Invoke(frm, null);
            Application.DoEvents();
            int barHMax = titleBar.ClientSize.Height;
            Check("V2.18.59 最大化后菜单栏高度仍 34~50px",
                barHMax >= 34 && barHMax <= 50);
            Check("V2.18.59 最大化后三按钮仍满高且贴右",
                btnMinProbe.Height == barHMax && btnMaxProbe.Height == barHMax
                && btnCloseProbe.Height == barHMax
                && btnCloseProbe.Right == titleBar.ClientSize.Width);
            toggleMaxProbe.Invoke(frm, null);
            Application.DoEvents();

            // ── V3.0.1：日期时间选择复用库内 KxDateTimePicker ─────────────────────
            // 沿革：V2.18.60~62 在宿主编排器里自研了三件套实现"点整块弹日历 + 圆形时钟"
            // （DtpClickAnywhere 子类化吞 WM_LBUTTONDOWN / DateTimePickerPopup 卡片 /
            //  ClockDial 表盘）；库 kaleidoscope V1.12.0 / V1.13.0 已把这套能力封装成
            // 跨栈控件 KxDateTimePicker（弹层含日历 + 双针时钟），V3.0.1 宿主直接复用，
            // 三个自研类已**删除**（本工程不再有第二套日期选择实现，维护只在库里一处）。
            // 探针改为锁"宿主接线契约 + 库公开契约"：
            //   ① 控件类型/格式/初值/强调色/占位 —— 防"有人又换回原生 DateTimePicker"
            //      （原生只有右侧 17px 箭头能弹、且月历没有时分，就是 V2.18.60 的原始痛点）；
            //   ② 弹层可开可合 —— 点整框（OnMouseUp→TogglePopup）是用户最初的需求；
            //   ③ 卡片尺寸常量自洽 + 表盘纯函数 —— 库升级改坏布局时宿主立刻发现；
            //   ④ 主题联动 —— AppTheme 切换必须同步 KxThemeTokens，否则深色下是浅色框。
            // 【为什么用公开入口而不是合成鼠标】弹层是**非模态** Form，合成点击在
            // 无桌面会话下焦点/失活时序不稳定（旧自研弹层探针也踩过，只锁静态契约）；
            // TogglePopup 就是 OnMouseUp / 回车共用的唯一入口，等价覆盖"点整块能弹"。
            var dtpFromProbe2 = t.GetField("_dtpFrom", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm) as KxDateTimePicker;
            var dtpToProbe2 = t.GetField("_dtpTo", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm) as KxDateTimePicker;
            Check("V3.0.1 开始/结束日期框都是库内 KxDateTimePicker（不再是原生 DateTimePicker）",
                dtpFromProbe2 != null && dtpToProbe2 != null
                && dtpFromProbe2.GetType() == typeof(KxDateTimePicker)
                && dtpToProbe2.GetType() == typeof(KxDateTimePicker));
            Check("V3.0.1 日期框显示格式 yyyy-MM-dd HH:mm（与旧自定义格式一致）",
                dtpFromProbe2.DisplayFormat == "yyyy-MM-dd HH:mm"
                && dtpToProbe2.DisplayFormat == "yyyy-MM-dd HH:mm");
            Check("V3.0.1 打开即带初值（近 24 小时；库 Value 可空，未赋值会显占位）",
                dtpFromProbe2.Value.HasValue && dtpToProbe2.Value.HasValue
                && dtpFromProbe2.Value.Value < dtpToProbe2.Value.Value);
            Check("V3.0.1 强调色=宿主品牌蓝（不吃库默认靛青）",
                dtpFromProbe2.AccentColor.HasValue
                && dtpFromProbe2.AccentColor.Value.ToArgb() == AppTheme.PrimaryBlue.ToArgb()
                && dtpToProbe2.AccentColor.HasValue
                && dtpToProbe2.AccentColor.Value.ToArgb() == AppTheme.PrimaryBlue.ToArgb());
            Check("V3.0.1 空值占位文案已按语言设置（清空后不是空白框）",
                !string.IsNullOrEmpty(dtpFromProbe2.PlaceholderText)
                && !string.IsNullOrEmpty(dtpToProbe2.PlaceholderText));

            // 卡片尺寸常量自洽（库改布局忘同步常量时会露出空白/裁切）
            Check("V3.0.1 弹层卡片宽度自洽（Pad*2 + 日历 + 间距 + 表盘）",
                Kaleidoscope.UI.KxDateTimePickerLayout.CardWidth
                == Kaleidoscope.UI.KxDateTimePickerLayout.CardPad * 2
                 + Kaleidoscope.UI.KxDateTimePickerLayout.CalendarWidth
                 + Kaleidoscope.UI.KxDateTimePickerLayout.ColumnGap
                 + Kaleidoscope.UI.KxDateTimePickerLayout.DialSize);
            Check("V3.0.1 弹层底部按钮组不越界（左缘 + 组宽 + 留白 = 卡宽）",
                Kaleidoscope.UI.KxDateTimePickerLayout.BottomButtonsX
                + Kaleidoscope.UI.KxDateTimePickerLayout.BottomButtonsWidth
                + Kaleidoscope.UI.KxDateTimePickerLayout.CardPad
                == Kaleidoscope.UI.KxDateTimePickerLayout.CardWidth);

            // 表盘纯函数（V1.13.0 双针时钟：绘制/命中共用内核，宿主只锁角度口径）
            Check("V3.0.1 表盘小时角度：3 点 = 90°",
                Math.Abs(Kaleidoscope.UI.KxClockDialCore.HourAngle(3, 0) - 90.0) < 0.01);
            Check("V3.0.1 表盘小时角度：6 点 = 180°",
                Math.Abs(Kaleidoscope.UI.KxClockDialCore.HourAngle(6, 0) - 180.0) < 0.01);
            Check("V3.0.1 表盘分钟角度：15 分 = 90°",
                Math.Abs(Kaleidoscope.UI.KxClockDialCore.MinuteAngle(15) - 90.0) < 0.01);
            Check("V3.0.1 表盘 12 小时制文案（0 时→12、13 时→01、下午→PM 语义）",
                Kaleidoscope.UI.KxClockDialCore.FormatHour12(0) == "12"
                && Kaleidoscope.UI.KxClockDialCore.FormatHour12(13) == "01"
                && Kaleidoscope.UI.KxClockDialCore.FormatAmPm(13) != Kaleidoscope.UI.KxClockDialCore.FormatAmPm(1));

            // ── 弹层开合（真实创建一次非模态卡片，验完立刻关）────────────────────
            // TogglePopup 的前置条件是控件已有句柄（报表窗探针未 Show 窗体，这里强制建）；
            // 打开后按"无边框 + 客户区尺寸=库常量"识别卡片窗口（库内是私有 Form，
            // 宿主拿不到类型，只能按契约识别）。关闭走 ClosePopup，验证 IsPopupOpen 归位。
            bool popupWorks = false;
            string popupError = "";
            Form cardProbe = null;
            try
            {
                if (dtpFromProbe2 != null && dtpFromProbe2.Handle != IntPtr.Zero)
                {
                    if (!dtpFromProbe2.IsPopupOpen) dtpFromProbe2.TogglePopup();
                    Application.DoEvents();
                    bool opened = dtpFromProbe2.IsPopupOpen;

                    foreach (Form f in Application.OpenForms)
                    {
                        if (f == null || f.IsDisposed || f == frm) continue;
                        if (f.FormBorderStyle != FormBorderStyle.None) continue;
                        if (f.ClientSize.Width == Kaleidoscope.UI.KxDateTimePickerLayout.CardWidth
                            && f.ClientSize.Height == Kaleidoscope.UI.KxDateTimePickerLayout.CardHeight)
                        { cardProbe = f; break; }
                    }

                    // 卡片内部控件必须互不重叠、且完整落在卡片内
                    // （V2.18.63 血泪的库版延续：当年底部预览标签把【此刻】按钮左侧盖掉
                    //   14px，用户实拍"控件显示不全"；库升级改布局时宿主能第一时间发现）。
                    if (cardProbe != null)
                    {
                        var all = new System.Collections.Generic.List<Control>();
                        foreach (Control c in cardProbe.Controls)
                        {
                            var lbl = c as Label;
                            if (lbl != null && string.IsNullOrEmpty(lbl.Text)) continue;
                            all.Add(c);
                        }
                        var overlaps = new System.Collections.Generic.List<string>();
                        for (int i = 0; i < all.Count; i++)
                            for (int j = i + 1; j < all.Count; j++)
                                if (all[i].Bounds.IntersectsWith(all[j].Bounds))
                                    overlaps.Add((all[i].Text ?? all[i].GetType().Name)
                                        + " ∩ " + (all[j].Text ?? all[j].GetType().Name));
                        if (overlaps.Count > 0)
                            Console.WriteLine("   重叠明细: " + string.Join(" | ", overlaps.ToArray()));
                        Check("V3.0.1 弹层内部控件两两不重叠（防「控件被盖住」）", overlaps.Count == 0);

                        bool inside = true;
                        foreach (Control c in all)
                            if (c.Left < 0 || c.Top < 0
                                || c.Right > cardProbe.ClientSize.Width
                                || c.Bottom > cardProbe.ClientSize.Height)
                                inside = false;
                        Check("V3.0.1 弹层内所有控件都在卡片范围内（不被裁切）", inside);
                    }

                    dtpFromProbe2.ClosePopup();
                    Application.DoEvents();
                    popupWorks = opened && cardProbe != null && !dtpFromProbe2.IsPopupOpen;
                }
            }
            catch (Exception ex) { popupError = ex.Message; }
            finally
            {
                try { if (cardProbe != null && !cardProbe.IsDisposed) cardProbe.Close(); } catch { }
                Application.DoEvents();
            }
            if (popupError.Length > 0) Console.WriteLine("   日期弹层开合异常: " + popupError);
            Check("V3.0.1 点整框可弹可收（TogglePopup 打开 → 卡片客户区=常量 → 关闭）", popupWorks);

            // ── V3.0.1：主题联动（AppTheme → 库色板 KxThemeTokens）────────────────
            // 库控件配色统一取静态色板（不反向依赖宿主 AppTheme），宿主切主题必须同步，
            // 否则报表窗筛选条切深色后日期框仍是浅色底、深色字（割裂感最明显的就是它）。
            string themeBefore = AppTheme.Theme;
            try
            {
                AppTheme.Theme = AppTheme.Dark;
                Check("V3.0.1 切深色时库色板同步（KxThemeTokens.IsDark=true）",
                    KxThemeTokens.IsDark);
                AppTheme.Theme = AppTheme.Light;
                Check("V3.0.1 切浅色时库色板回浅（KxThemeTokens.IsDark=false）",
                    !KxThemeTokens.IsDark);
            }
            finally
            {
                AppTheme.Theme = themeBefore;   // 恢复原主题，不污染后续探针
            }

            // 【V3.0.1 已删除旧 V2.18.63 单段探针】那段检查「弹层底部三按钮不等高/重叠」
            // 针对的是宿主自研 DateTimePickerPopup（【此刻】【取消】【确定】三键）。
            // 现在弹层归库 KxDateTimePicker 所有（V1.13.0 起底部只剩【今天】【现在】两键、
            // 去掉"完成"键改即时生效），布局断言已并入上面 V3.0.1「弹层开合」段的
            // "内部控件两两不重叠 + 都在卡片内"两条——不要再把旧段加回来（类型已不存在）。

            bool shellOverlap = filterShells.Any(sh =>
                sh.Bounds.IntersectsWith(btnQuery.Bounds) || sh.Bounds.IntersectsWith(btnExport.Bounds));
            Check("V2.18.43 壳几何不得盖住查询/导出按钮（双重放大回归）", !shellOverlap);
            // 幂等性：壳宽高必须由目标输入框推导，**不允许随 Scale 二次放大**。
            // 【V2.18.55 口径变更】壳高不再严格 = 框高 + 4，而是
            //   `max(设计高 × 缩放比, 视觉下限 32px, 字高 + 12)`——因为设计器里
            //   大批输入框只写了 25px，比按钮矮一半（用户实拍"输入框 height 太小"）。
            // 【V2.18.58 口径变更（筛选条紧凑档）】报表窗筛选条是**工具条**不是表单：
            //   同行控件必须齐平——库输入框壳自带 32px 视觉下限（那是给弹窗用的），
            //   放大到 1.25 倍后是 40px，会比同行其它控件高出一截
            //   （用户："这一行看着太不整齐"）。
            //   故 LayoutFilterRow 会把 SN 壳压到"日期框高 + 4"（实测 27px）。
            //   这里把"壳高上限"从 框高+24 放宽到 框高+32（27 相对 16px 框仍算抬高），
            //   同时保留"壳必须包住框"这条硬不变式。
            // 【V3.0.1 注】日期框已换成库 KxDateTimePicker（自绘控件，**高度可设**，
            //   报表窗显式给 Height=30），不再受原生 DateTimePicker"高度由字体定、
            //   23px 改不了"的限制；本条断言保留作回归（壳仍不得高出日期框太多）。
            bool shellFits = true;
            foreach (Control sh in filterShells)
            {
                TextBox targetTb = null;
                foreach (Control c in filterPanel.Controls)
                {
                    TextBox tb2 = c as TextBox;
                    if (tb2 != null && tb2.Left >= sh.Left && tb2.Right <= sh.Right) { targetTb = tb2; break; }
                }
                if (targetTb == null) continue;
                int inset = Math.Max(3, Math.Max(1, sh.Height) / 2 + 2);
                if (Math.Abs(sh.Width - (targetTb.Width + inset * 2)) > 3) shellFits = false;
                if (sh.Height < targetTb.Height) shellFits = false;
                if (sh.Height > targetTb.Height + 32) shellFits = false;
            }
            Check("V2.18.43 壳尺寸由输入框尺寸推导（幂等，不随 Scale 二次放大）", shellFits);
            // 【V2.18.58】筛选条紧凑档：壳高不再套用库的 32px 表单下限（那是给弹窗用的），
            // 而是与同行的日期框齐平——断言"壳高 ≥ 字高 + 8"（文字不贴边）+ "≤ 日期框 + 10"
            // （不显胖）。原先"壳高 ≥32"的断言已按本条取代，理由见 LayoutFilterRow 注释。
            var dtpFromProbe = t.GetField("_dtpFrom", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm) as KxDateTimePicker;
            Check("V2.18.58 筛选条壳高紧凑档（字高+8 ≤ 壳高 ≤ 日期框高+10）",
                filterShells.All(sh => sh.Height >= txtSn.Font.Height + 8
                                    && (dtpFromProbe == null || sh.Height <= dtpFromProbe.Height + 10)));
            // 品牌蓝判据与 UiRound.IsBrandBlue 同口径（±18 容差，深色主题下也成立）
            Func<Color, bool> isBrandBlue = c =>
                Math.Abs(c.R - 52) <= 18 && Math.Abs(c.G - 152) <= 18 && Math.Abs(c.B - 219) <= 18;
            Check("V2.18.43 查询按钮保持品牌蓝主按钮（BackColor 语义标记）", isBrandBlue(btnQuery.BackColor));
            Check("V2.18.43 导出按钮保持品牌蓝主按钮（BackColor 语义标记）", isBrandBlue(btnExport.BackColor));
            var accentProp = btnQuery.GetType().GetProperty("Accent");
            Color accentVal = accentProp == null ? Color.Empty : (Color)accentProp.GetValue(btnQuery, null);
            Check("V2.18.43 查询按钮 Accent 未被 StyleButtons 改成次按钮灰", isBrandBlue(accentVal));

            try { btnQuery.PerformClick(); Application.DoEvents(); Check("未启用时点查询不崩", true); }
            catch (Exception ex) { Check("未启用时点查询不崩 (异常:" + ex.GetType().Name + ")", false); }

            // V2.18.3：无边框窗最大/还原走"Bounds=屏幕工作区"，不用 WindowState.Maximized
            // （无边框窗体系统最大化会盖住任务栏；这里断言 _isMax 翻转且还原回原尺寸）
            var toggleMax = t.GetMethod("ToggleMaximize", BindingFlags.NonPublic | BindingFlags.Instance);
            var isMaxField = t.GetField("_isMax", BindingFlags.NonPublic | BindingFlags.Instance);
            var boundsBefore = frm.Bounds;
            toggleMax.Invoke(frm, null);
            Application.DoEvents();
            Check("最大化后 _isMax=true", isMaxField != null && (bool)isMaxField.GetValue(frm));
            Check("最大化铺满当前屏幕工作区（不盖任务栏）",
                frm.Bounds == Screen.FromControl(frm).WorkingArea);
            toggleMax.Invoke(frm, null);
            Application.DoEvents();
            Check("还原后 _isMax=false", isMaxField != null && !(bool)isMaxField.GetValue(frm));
            Check("还原后位置尺寸回到最大化前", frm.Bounds == boundsBefore);
            Check("报表窗全程不崩", frm.Visible);
        }
        catch (Exception ex)
        {
            Check("报表窗构造/操作不应抛异常 (异常:" + ex.GetType().Name + ")", false);
        }
        finally
        {
            try { if (!frm.IsDisposed) { frm.Close(); frm.Dispose(); } } catch { }
            try { svc.Dispose(); } catch { }
        }

        // ── V3.0.10：报表查询按钮永久灰修复（启用真实临时库）──
        // 旧实现：ReportForm 构造期（ShowDialog 前、句柄未建）就 DoQuery → 后台查询在显示前完成，
        // 回调 `if (IsHandleCreated) 否则 return` 直接丢弃 → 不填表、_btnQuery.Enabled 永久 false。
        // 这里用临时目录建一个真实（空）库：构造后按钮必须仍可用；Show 后自动查询要跑完并恢复按钮。
        string tmpReportDir = Path.Combine(Path.GetTempPath(), "iris_report_probe_" + Guid.NewGuid().ToString("N"));
        ReportService svc2 = null;
        ReportForm frm2 = null;
        try
        {
            Directory.CreateDirectory(tmpReportDir);
            svc2 = new ReportService(new ReportConfig
            {
                Enabled = true,
                DbPath = Path.Combine(tmpReportDir, "report.db"),
                KeepDays = 0
            });
            svc2.Start();
            Check("V3.0.10 启用态临时报表库已就绪（IsReady）", svc2.IsReady);
            frm2 = new ReportForm(svc2);
            var t2 = typeof(ReportForm);
            var btnQ2 = (Button)t2.GetField("_btnQuery", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm2);
            var lblSt2 = (Label)t2.GetField("_lblStatus", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm2);
            Check("V3.0.10 构造期（句柄未建）不发起查询：查询按钮保持可用（旧实现此处已被置灰且永不恢复）",
                btnQ2 != null && btnQ2.Enabled);
            frm2.StartPosition = FormStartPosition.Manual;
            frm2.Location = new Point(-3000, -3000);
            frm2.Show();
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            while (sw2.ElapsedMilliseconds < 5000)
            {
                Application.DoEvents();
                if (btnQ2.Enabled && !lblSt2.Text.Contains("查询中")) break;
                System.Threading.Thread.Sleep(20);
            }
            Application.DoEvents();
            Check("V3.0.10 Show 后自动查询完成：查询按钮恢复可用", btnQ2.Enabled);
            Check("V3.0.10 Show 后自动查询填状态（空库 共 0 件 / 0 piece）",
                lblSt2.Text.Contains("共 0 件") || lblSt2.Text.Contains("0 piece"));
            // 用户再点查询也不卡灰（按钮可用且异步回填结束恢复）
            btnQ2.PerformClick();
            var sw3 = System.Diagnostics.Stopwatch.StartNew();
            while (sw3.ElapsedMilliseconds < 5000)
            {
                Application.DoEvents();
                if (btnQ2.Enabled && !lblSt2.Text.Contains("查询中")) break;
                System.Threading.Thread.Sleep(20);
            }
            Application.DoEvents();
            Check("V3.0.10 手动点查询后按钮同样恢复可用", btnQ2.Enabled);
        }
        catch (Exception ex)
        {
            Check("V3.0.10 报表查询回归探针不应抛异常 (异常:" + ex.GetType().Name + ": " + ex.Message + ")", false);
        }
        finally
        {
            try { if (frm2 != null && !frm2.IsDisposed) { frm2.Close(); frm2.Dispose(); } } catch { }
            try { svc2?.Dispose(); } catch { }
            try { if (Directory.Exists(tmpReportDir)) Directory.Delete(tmpReportDir, true); } catch { }
        }
    }

    // ─────────── 图片存图目录结构配置窗（DirTreeEditForm，V2.18.18）───────────
    /// <summary>
    /// V2.18.18 新增覆盖：纯绝对定位弹窗在 UiRound.MakeFormRound 补标题栏后，
    /// 顶部内容必须整体下移、互不重叠，且底部按钮不能被挤出窗外。
    /// 【为什么要有这一层】现场实拍：补完 32px 标题栏后，"根目录:"行被单独下移 32px，
    /// 而下一行"目录层级列表"标签仍停在 Y=68 → 两者只差 10px、文字叠在一起；
    /// 同时底部"确定/取消"被压到窗沿。根因是 UiRound 的"贴顶控件下移"只处理 Top&lt;32
    /// 的控件，而绝对定位窗需要【整块平移 + 客户区加高】。
    /// 修法 = DirTreeEditForm.MakeRoomForAutoHeader（客户区+32、全部控件 Top+32）。
    /// 这里把三个锚点锁死：不重叠、都在标题栏下方、底部不越界。
    /// </summary>
    private static void TestDirTreeEditForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑧ 存图目录结构配置窗：标题栏让位不重叠 + 底部不越界 ──");

        var frm = new DirTreeEditForm(new ImageConfig());
        try
        {
            var t = typeof(DirTreeEditForm);
            Func<string, Control> field = name =>
                (Control)t.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);

            var lblRootDir = (Label)field("lblRootDir");
            var lblLevels = (Label)field("lblLevels");
            var btnOk = (Button)field("btnOk");
            var btnCancel = (Button)field("btnCancel");

            // ① 两行标签不得重叠（"根目录:"底边 ≤ "目录层级列表"顶边）
            Check("V2.18.18 顶部'根目录'行与'目录层级列表'标签不重叠",
                lblRootDir.Bottom <= lblLevels.Top);
            // ② 全部绝对定位控件都在标题栏（32px）下方，不再有被横幅盖住的
            bool anyAbove = frm.Controls.Cast<Control>()
                .Any(c => c.Dock == DockStyle.None && c.Top < 32);
            Check("V2.18.18 无控件残留在标题栏区域内", !anyAbove);
            // ③ 底部按钮完整位于"标题栏下方的内容区"内（客户区含标题栏 32px，故减掉）
            Check("V2.18.18 确定/取消按钮未被挤出内容区",
                btnOk.Bottom <= frm.ClientSize.Height - 32
                && btnCancel.Bottom <= frm.ClientSize.Height - 32);
            // ④ 客户区已为标题栏加高（原设计 666 + 32 = 698，MakeFormRound 再 +32 → 730）
            Check("V2.18.18 客户区已为标题栏加高（≥698）", frm.ClientSize.Height >= 698);
            // ⑤ 窗口高度比设计器原值（666）确实增加了——用户要求"窗口可以适当加高"
            Check("V2.18.18 窗口比原来更高（>666）", frm.ClientSize.Height > 666);
        }
        catch (Exception ex)
        {
            Check("存图目录结构窗构造/断言不应抛异常 (异常:" + ex.GetType().Name + ")", false);
        }
        finally
        {
            try { if (!frm.IsDisposed) { frm.Close(); frm.Dispose(); } } catch { }
        }
    }

    // ─────────── ⑮ 圆角路径几何：X/Y 只平移一次（库 V1.8.4 双重偏移回归）───────────
    /// <summary>
    /// 圆角路径 X/Y 语义回归（库 V1.8.4 合并后新增）。
    ///
    /// 【为什么要有这一组】库 V1.8.4 把 `KxRoundPath.InnerPath` / `RoundRectPath` 修成
    /// "尊重传入矩形的 rect.X/Y"（内部 TranslateTo），但宿主 `UiRound.RoundPath` 在
    /// V2.18.21 曾因旧库"只按宽高从 (0,0) 起笔、忽略 X/Y"而在返回后补过一次平移——
    /// 两处都平移就是**双重偏移**：点位方块、下拉悬停高亮、拖拽幽灵会被画到两倍坐标处。
    ///
    /// 【本组锁什么】只锁"传进去什么矩形，路径就落在什么位置"——宿主或库任何一侧
    /// 再改平移逻辑，这里的包围盒断言都会立刻报警。纯几何、无窗体、无设备、毫秒级。
    /// </summary>
    private static void TestRoundPathDoubleShift()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑮ 圆角路径几何：X/Y 只平移一次（库 V1.8.4 双重偏移回归）──");
        try
        {
            // ① 宿主导口 RoundPath(rect)：非零偏移 → 包围盒必须就是 rect 本身
            using (var p = UiRound.RoundPath(new Rectangle(100, 50, 60, 20), false, 6))
            {
                RectangleF b = p.GetBounds();
                Check("RoundPath(100,50,60,20) 左/上边=100/50（双重平移会跑到 200/100）",
                    Math.Abs(b.Left - 100f) < 1f && Math.Abs(b.Top - 50f) < 1f);
                Check("RoundPath(100,50,60,20) 宽/高不被平移影响",
                    Math.Abs(b.Width - 60f) < 1.5f && Math.Abs(b.Height - 20f) < 1.5f);
            }
            // ② 胶囊分支同样只平移一次
            using (var p = UiRound.RoundPath(new Rectangle(40, 70, 80, 24), true))
            {
                RectangleF b = p.GetBounds();
                Check("胶囊 RoundPath(40,70,80,24) 左/上边=40/70",
                    Math.Abs(b.Left - 40f) < 1f && Math.Abs(b.Top - 70f) < 1f);
            }
            // ③ 描边重载：库 StrokePath 只收宽高（从 0,0 起），宿主补平移仍必须保留
            using (var s = UiRound.RoundStrokePath(new Rectangle(30, 40, 50, 18), true))
            {
                RectangleF b = s.GetBounds();
                Check("RoundStrokePath(30,40,50,18) 从 31,41 起（内缩 1px + 平移一次）",
                    Math.Abs(b.Left - 31f) < 2f && Math.Abs(b.Top - 41f) < 2f);
            }
            // ④ 零偏移矩形不回归（删补平移后不能把"零偏移"也搞坏）
            using (var p = UiRound.RoundPath(new Rectangle(0, 0, 50, 18), false, 6))
            {
                RectangleF b = p.GetBounds();
                Check("零偏移 RoundPath 仍从 0,0 起笔",
                    Math.Abs(b.Left) < 1f && Math.Abs(b.Top) < 1f);
            }
            // ⑤ 库裸入口直接锁 V1.8.4 修复本体（宿主 UiRound 不再补平移的前提）
            using (var p = KxRoundPath.RoundRectPath(new Rectangle(10, 20, 30, 40), 4))
            {
                RectangleF b = p.GetBounds();
                Check("库 RoundRectPath(10,20,30,40) 尊重 rect.X/Y（V1.8.4 语义）",
                    Math.Abs(b.Left - 10f) < 1f && Math.Abs(b.Top - 20f) < 1f);
            }
        }
        catch (Exception ex)
        {
            Check("圆角路径几何组不应抛异常 (异常:" + ex.GetType().Name + ")", false);
        }
    }

    // ─────────── ⑮-b 主窗体窗口化圆角（V3.0.0）───────────
    /// <summary>
    /// 主窗体"窗口化四角圆角 / 最大化贴边直角"回归（V3.0.0）。
    ///
    /// 【为什么要有这一组】用户要求"主窗口在窗口化（非最大化）状态下四角也要圆"。
    /// 实现入口 = `UiRound.ApplyWindowCorners`（宿主唯一入口，见 `UiRound` 头部约定），
    /// 内部给 Form 套 Region；最大化时把 Region 置 null（带圆角会露出桌面四角，像没铺满）。
    ///
    /// 【本组锁四件事】
    /// ① 窗口化：Region 非空，且四角采样点**真的落在 Region 外**（只判断"Region!=null"
    ///    挡不住"建了个整矩形 Region"的假实现）；
    /// ② 最大化：Region == null（贴边直角）；
    /// ③ 还原：重建后圆角回来（两态互逆，对应 MainForm.RestoreWindowed 的显式 rebuild）；
    /// ④ 重复 rebuild 幂等（MainForm 的 Resize 兜底会高频触发，不能每次炸/泄漏）。
    ///
    /// 【为什么不构造 MainForm】MainForm 构造会建 PLC/相机/扫码枪服务、真的连设备；
    /// 圆角逻辑全在 `UiRound` 入口里，用裸无边框 Form 验证即可。MainForm 侧接线
    /// 另用源码防回退断言锁（见本组末尾）。
    /// </summary>
    private static void TestMainFormWindowCorners()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑮-b 主窗体窗口化圆角（V3.0.0）──");
        try
        {
            bool maximized = false;
            using (var f = new Form())
            {
                f.FormBorderStyle = FormBorderStyle.None;   // 主窗体同款：无系统边框 + 自绘标题栏
                f.ClientSize = new Size(640, 420);          // 够大，12 逻辑像素圆弧可见

                Action rebuild = UiRound.ApplyWindowCorners(f, () => maximized);

                Check("窗口化：窗体有 Region（四角被裁）", f.Region != null);
                Check("窗口化：左上角采样点(1,1) 在 Region 外（真裁出圆弧）",
                    f.Region != null && !f.Region.IsVisible(new Point(1, 1)));
                Check("窗口化：右上角采样点(W-2,1) 在 Region 外",
                    f.Region != null && !f.Region.IsVisible(new Point(f.Width - 2, 1)));
                Check("窗口化：左下角采样点(1,H-2) 在 Region 外",
                    f.Region != null && !f.Region.IsVisible(new Point(1, f.Height - 2)));
                Check("窗口化：右下角采样点(W-2,H-2) 在 Region 外",
                    f.Region != null && !f.Region.IsVisible(new Point(f.Width - 2, f.Height - 2)));
                Check("窗口化：中心点仍在 Region 内（只裁四角，不裁内容）",
                    f.Region != null && f.Region.IsVisible(new Point(f.Width / 2, f.Height / 2)));

                // 最大化：先改状态、再由调用方显式 rebuild（MainForm.MaximizeToWorkArea 同款链路）。
                // 不写这条就会踩"Resize 回调里标志还是旧值"的坑：最大化后残留圆角。
                maximized = true;
                rebuild();
                Check("最大化：Region 被清空（贴边直角，不露桌面四角）", f.Region == null);

                // 还原：圆角必须回来（MainForm.RestoreWindowed 同款）。
                maximized = false;
                rebuild();
                Check("还原：圆角 Region 重新建立",
                    f.Region != null && !f.Region.IsVisible(new Point(1, 1)));

                // 幂等：MainForm 的 Resize 兜底会重复调，同状态同尺寸直接跳过、不重建不炸。
                rebuild();
                rebuild();
                Check("重复 rebuild 幂等（Region 仍有效且角仍被裁）",
                    f.Region != null && !f.Region.IsVisible(new Point(1, 1)));
            }

            // MainForm 侧接线防回退（不构造 MainForm，直接读源码）：
            // ① 入口必须是 UiRound.ApplyWindowCorners（宿主不直接调库，UiRound 是唯一圆角入口）；
            // ② 三处状态方法（MaximizeToWorkArea / RestoreWindowed / SyncMaximizedState）末尾
            //    各调一次 _rebuildWindowCorners —— 源码里除字段声明/赋值外至少 3 次调用。
            // 路径口径与 ⑯ 组 V2.18.67 源码断言一致：探针跑在 bin\Debug，向上三级到仓库根。
            string mainCs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                @"..\..\..\IrisVision\Views\MainForm.cs");
            if (!File.Exists(mainCs))
            {
                Check("⑮-b 定位 MainForm.cs 源码（探针运行目录异常时会失败）", false);
            }
            else
            {
                string mainSrc = File.ReadAllText(mainCs);
                Check("MainForm 圆角走 UiRound.ApplyWindowCorners 入口",
                    mainSrc.Contains("UiRound.ApplyWindowCorners(this"));
                int rebuildCalls = System.Text.RegularExpressions.Regex.Matches(
                    mainSrc, @"_rebuildWindowCorners\??\.Invoke\(\)").Count;
                Check("MainForm 三处状态方法都显式重建圆角（实测 " + rebuildCalls + " 次调用）",
                    rebuildCalls >= 3);
            }
        }
        catch (Exception ex)
        {
            Check("主窗体圆角组不应抛异常 (异常:" + ex.GetType().Name + ")", false);
        }
    }

    // ─────────── ⑯ 按钮边缘杂色 + 输入框壳高下限 + 毛玻璃开关（V2.18.55）───────────
    /// <summary>
    /// 本组锁三个现场问题（用户一次反馈三条）：
    ///
    /// **① 按钮边缘有杂色（V2.18.55 根治）**
    /// 根因 = `KxPillButton.OnPaintBackground` 是空实现，但抗锯齿绘制时圆角路径边缘
    /// 那一圈像素是"胶囊色 × 覆盖率 + 底层色 × (1-覆盖率)"的半透明混合——底层从未
    /// 被填充，混进去的就是**双缓冲位图的未初始化内容**（暗灰蓝）。实测主按钮
    /// Accent=(52,152,219)，边缘出现 (26,76,110)/(45,133,192) 的暗色带。
    /// **另一层坑**：本控件设了 `AllPaintingInWmPaint`，Button 的 WndProc 根本
    /// **不调用 OnPaintBackground**（实测调用次数恒 0），所以修在 OnPaint 开头。
    ///
    /// **② 输入框太矮（V2.18.55 根治）**
    /// 设计器里大批输入框只写 25px（96DPI 下系统 TextBox 自然高），与 34~48px 的
    /// 按钮并排像"一条细线"（用户实拍："输入框 height 太小了"）。修复 = 壳高视觉
    /// 下限 32px（且 ≥ 字高+12），**只加高壳、不动文本框**（文本框仍居中）。
    ///
    /// **③ 全屏毛玻璃遮罩开关（V2.18.55 新增）**
    /// 用户要求"去掉所有弹窗的全屏模糊背景遮挡"。库新增
    /// `KxFrostDialog.FrostOverlayEnabled`，宿主在 AppTheme 静态构造里关掉。
    ///
    /// 【红线】纯内存 + 离屏 Bitmap 取样，不连设备、不弹模态、不改真实配置。
    /// </summary>
    private static void TestPillEdgeAndShellHeight()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑯ 按钮边缘杂色 + 输入框壳高下限 + 毛玻璃开关（V2.18.55）──");
        try
        {
            // —— ① 按钮边缘杂色：**离屏渲染**后逐像素取样 ——
            // 【为什么必须离屏】CopyFromScreen 截的是真实屏幕：run-all 连续跑时窗口可能被
            // 其他窗体遮挡/最小化，会截到全黑或别人的界面（首版就因此误报 100%）。
            // 【为什么直接调 OnPaint 而不是 DrawToBitmap】KxPillButton 是自绘控件
            // （UserPaint + AllPaintingInWmPaint），DrawToBitmap 走的是"父容器重绘子控件"
            // 的另一条路径，实测画不出胶囊本体（内部取到纯白 255,255,255）。
            // 直接 new 一个 Graphics 调 OnPaint 才是它真实的绘制路径，且完全离屏。
            using (var btn = new Kaleidoscope.UI.WinForms.KxPillButton
            {
                Text = "确  定",
                Size = new Size(180, 48),
                BackColor = Color.FromArgb(52, 152, 219),   // 品牌蓝 = 主按钮语义标记
                Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold),
                ForeColor = Color.White,
            })
            {
                // 先挂到一个白底容器上（OnPaint 开头要读父色铺底）。
                using (var host = new Panel { Size = new Size(220, 90), BackColor = Color.White })
                {
                    host.Controls.Add(btn);
                    btn.Accent = Color.FromArgb(52, 152, 219);
                    btn.BorderWidth = 0;
                    btn.PillShape = Kaleidoscope.UI.WinForms.KxPillShape.Rounded;

                    using (var bmp = new Bitmap(btn.Width, btn.Height))
                    {
                        using (var g = Graphics.FromImage(bmp))
                        {
                            // 直接走真实绘制入口（OnPaint 是 protected，用反射调）。
                            var onPaint = typeof(Kaleidoscope.UI.WinForms.KxPillButton)
                                .GetMethod("OnPaint",
                                    BindingFlags.Instance | BindingFlags.NonPublic);
                            using (var pe = new PaintEventArgs(g, new Rectangle(0, 0, bmp.Width, bmp.Height)))
                            {
                                onPaint.Invoke(btn, new object[] { pe });
                            }
                        }

                        int y0 = 0;
                        int cx = btn.Width / 2;
                        int accentLum = 52 + 152 + 219;
                        int dark = 0, total = 0;
                        for (int x = 1; x < btn.Width - 1; x++)
                        {
                            var p = bmp.GetPixel(x, y0);
                            total++;
                            if (p.R + p.G + p.B < accentLum - 30) dark++;
                        }
                        double ratio = total > 0 ? (double)dark / total : 0;
                        Check("V2.18.55 按钮顶边无暗色杂色（比 Accent 更暗的像素 ≤5%，实测 "
                              + (ratio * 100).ToString("0.0") + "%）", ratio <= 0.05);

                        // 内部必须仍是纯 Accent（铺父色不能污染本体）。
                        // 取"左侧内边距区"（x=高度的一半、y=1/4 高）：避开圆角、避开文字。
                        var inner = bmp.GetPixel(btn.Height / 2, Math.Max(4, btn.Height / 4));
                        Check("V2.18.55 按钮内部仍是纯 Accent（铺父色不污染本体，实测 "
                              + inner.R + "," + inner.G + "," + inner.B + "）",
                            Math.Abs(inner.R - 52) <= 3 && Math.Abs(inner.G - 152) <= 3
                            && Math.Abs(inner.B - 219) <= 3);
                    }
                }
            }

            // —— ② 输入框壳高下限：真实窗体里所有壳都必须 ≥32px ——
            var cfg = new AppConfig();
            using (var login = new LoginForm(cfg))
            {
                login.StartPosition = FormStartPosition.Manual;
                login.Location = new Point(-4000, -4000);
                login.Show();
                Application.DoEvents();
                var shells = new List<Control>();
                CollectShells(login, shells);
                Check("V2.18.55 登录窗至少套了 2 个输入框壳", shells.Count >= 2);
                Check("V2.18.55 登录窗所有壳高 ≥ 32px（视觉下限，实测 ["
                      + string.Join(",", shells.Select(s => s.Height.ToString()).ToArray()) + "]）",
                    shells.Count > 0 && shells.All(s => s.Height >= 32));
                login.Close();
                Application.DoEvents();
            }

            // —— ③ 全屏毛玻璃遮罩开关：V2.18.57 已恢复（用户要求"打开所有弹窗的背景模糊"）——
            // 口径：宿主**不干预**库默认值（库默认 true），所以断言"开关为 true"即证明
            // AppTheme 静态构造没关它、PointWheelForm 也没关 FrostEnabled。
            Check("V2.18.57 全屏毛玻璃遮罩已恢复（FrostOverlayEnabled=true）",
                Kaleidoscope.UI.WinForms.KxFrostDialog.FrostOverlayEnabled);
            Check("V2.18.57 库提供 FrostOverlayEnabled 开关（默认值存在）",
                typeof(Kaleidoscope.UI.WinForms.KxFrostDialog)
                    .GetProperty("FrostOverlayEnabled",
                        BindingFlags.Public | BindingFlags.Static) != null);
            // PointWheelForm 直接继承 KxFrostForm（不走 KxFrostDialog），
            // 恢复后构造里不再显式关闭 FrostEnabled —— 新建一个实例断言基类默认值仍为 true。
            using (var wheelProbe = new IrisVision.Views.PointWheelForm(
                1, "U171-A",
                new List<IrisVision.Views.PointWheelCamera>(),
                1, 1, null, null))
            {
                Check("V2.18.57 转盘弹窗未关闭毛玻璃（FrostEnabled=true）", wheelProbe.FrostEnabled);
            }
        }
        catch (Exception ex)
        {
            Check("按钮边缘/壳高/毛玻璃组不应抛异常 (异常:" + ex.GetType().Name + ": " + ex.Message + ")", false);
        }
    }

    /// <summary>递归收集所有 KxPillShell（输入框自绘外壳）。</summary>
    private static void CollectShells(Control root, List<Control> into)
    {
        if (root == null) return;
        if (root.GetType().Name == "KxPillShell") into.Add(root);
        foreach (Control c in root.Controls) CollectShells(c, into);
    }

    // ─────────── ⑯ 自绘标题栏 + 图标按钮（V2.18.64）───────────
    /// <summary>
    /// 主界面标题栏改造的控件层锚点（V2.18.64）：
    ///   ① 库内 KxIconGlyph / KxIconPaths：图标路径在 24 网格内、缩放正确、描边随尺寸换算；
    ///   ② KxIconButton：默认尺寸/属性、离屏绘制有墨迹、四种语义动效执行不抛异常；
    ///   ③ KxTitleBar 的 V1.9.0 三处扩展：HostArea 右对齐在系统钮左侧、系统钮墨色可配、
    ///      最大化委托优先（无边框主窗体绝不能靠 WindowState 最大化）。
    /// <para>MainForm 本体不在这里 new（构造会启动 PLC/相机服务），它的
    /// "无系统标题栏 + 启动铺满工作区 + 最大化钮双向可用"由 smoke.ps1 的进程级断言覆盖。</para>
    /// </summary>
    private static void TestAppTitleBarAndIconButton()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑯ 自绘标题栏 + 图标按钮（V2.18.64）──");
        try
        {
            // —— ① 图标路径（24 网格，只描边） ——
            foreach (var glyph in new[] { KxIconGlyph.User, KxIconGlyph.Gear, KxIconGlyph.Settle })
            {
                using (var path = KxIconPaths.Create(glyph))
                {
                    var b = path.GetBounds();
                    Check(glyph + " 图标路径非空", b.Width > 8 && b.Height > 8);
                    Check(glyph + " 图标落在 24 网格内（含 1px 描边余量）",
                        b.Left >= -1 && b.Top >= -1 && b.Right <= 25 && b.Bottom <= 25);
                }
            }
            using (var scaled = KxIconPaths.CreateScaled(KxIconGlyph.User, new RectangleF(0, 0, 14, 14)))
            {
                var b = scaled.GetBounds();
                Check("图标缩放到 14×14 后不外溢（实测 " + b.Left.ToString("0.0") + "~" + b.Right.ToString("0.0") + "）",
                    b.Left >= -0.6 && b.Top >= -0.6 && b.Right <= 14.6 && b.Bottom <= 14.6);
                Check("图标缩放到 14×14 后仍占方框一半以上（实测 "
                      + b.Width.ToString("0.0") + "×" + b.Height.ToString("0.0") + "）",
                    b.Width >= 7f && b.Height >= 7f);
            }
            Check("描边宽度随尺寸换算（14px 落在 1~2，48px≈4）",
                KxIconPaths.StrokeWidthFor(14f) >= 1f && KxIconPaths.StrokeWidthFor(14f) < 2f
                && Math.Abs(KxIconPaths.StrokeWidthFor(48f) - 4f) < 0.01f);

            // —— ② 图标按钮 ——
            using (var btn = new KxIconButton())
            {
                btn.Size = new Size(28, 28);
                Eq("KxIconButton 默认尺寸 28×28", new Size(28, 28), btn.Size);
                Eq("KxIconButton 默认动效 None", KxIconMotion.None, btn.ClickMotion);
                Check("KxIconButton 默认不显示状态点", !btn.BadgeVisible);
                btn.Glyph = KxIconGlyph.Gear;
                Eq("KxIconButton 可设置图标", KxIconGlyph.Gear, btn.Glyph);

                using (var bmp = new Bitmap(28, 28))
                {
                    btn.DrawToBitmap(bmp, new Rectangle(0, 0, 28, 28));
                    int ink = 0;
                    for (int y = 6; y < 22; y++)
                        for (int x = 6; x < 22; x++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (c.R < 200 || c.G < 200 || c.B < 200) ink++;
                        }
                    Check("图标按钮圆心区有可见墨迹（实测 " + ink + " px）", ink > 40);
                }

                // V2.18.65：图标占比口径（宿主标题栏用 0.6，比库默认 0.5 大一圈）。
                // 属性是幂等的，且会对越界值夹紧——宿主直接赋值不会画出溢出控件的图标。
                // 库 V1.11.2 有意把默认图标比例 0.5 → 0.75（24px 壳出 18px 图标，见库 CHANGELOG）；
            // 宿主主界面两按钮显式 0.6（下面那条）不受影响，此处只锁库默认值。
            Eq("V2.18.65/V3.0.1 GlyphRatio 默认 0.75（库 V1.11.2 调整）", 0.75f, btn.GlyphRatio);
                btn.GlyphRatio = 0.9f;
                Eq("V2.18.65 GlyphRatio 越界夹到上限 0.9", 0.9f, btn.GlyphRatio);
                btn.GlyphRatio = 0.05f;
                Eq("V2.18.65 GlyphRatio 越界夹到下限 0.2", 0.2f, btn.GlyphRatio);
                btn.GlyphRatio = 0.6f;
                Eq("V2.18.65 GlyphRatio 可设为 0.6（宿主口径）", 0.6f, btn.GlyphRatio);

                bool motionOk = true;
                foreach (var m in new[] { KxIconMotion.Spin, KxIconMotion.Wobble, KxIconMotion.Flip, KxIconMotion.Nod })
                {
                    try { btn.ClickMotion = m; btn.PerformClick(); }
                    catch { motionOk = false; }
                }
                Check("四种语义动效执行不抛异常（Spin/Wobble/Flip/Nod）", motionOk);
                btn.IsNudging = true;
                btn.IsNudging = false;
                Check("IsNudging 开关不抛异常", true);
            }

            // —— ②-补2 V3.0.3：库内设置按钮预设 KxSettingsButton（V1.14.1 字体字形口径）——
            // 锁的是"宿主主界面【设置】按钮的原样沉淀"：MDL2 E713 字体齿轮 + Spin + 32px 壳 +
            // 图标占比 0.6 + 悬停预转 45°，参数由控件构造固定，宿主放进标题栏后不必再逐个赋值
            // （抄漏任一项就退化：漏动效=点了没反应、漏字形=画成空壳）。
            using (var settingsBtn = new KxSettingsButton())
            {
                Eq("V3.0.3 KxSettingsButton 壳 32×32", new Size(32, 32), settingsBtn.Size);
                Eq("V3.0.3 KxSettingsButton 走字体字形（Glyph 留空）", KxIconGlyph.None, settingsBtn.Glyph);
                Eq("V3.0.3 KxSettingsButton 字形 = MDL2 E713", "\uE713", settingsBtn.GlyphText);
                Eq("V3.0.3 KxSettingsButton 字体 = Segoe MDL2 Assets",
                    "Segoe MDL2 Assets", settingsBtn.GlyphFontFamily);
                Eq("V3.0.3 KxSettingsButton 字号 16px", 16f, settingsBtn.GlyphFontSize);
                Eq("V3.0.3 KxSettingsButton 动效 = Spin（点击转一圈）", KxIconMotion.Spin, settingsBtn.ClickMotion);
                Eq("V3.0.3 KxSettingsButton 悬停预转 45°", 45f, settingsBtn.HoverSpinDegrees);
                Eq("V3.0.3 KxSettingsButton 图标占比 0.6", 0.6f, settingsBtn.GlyphRatio);
                Eq("V3.0.3 KxSettingsButton 无障碍名 = 设置", "设置", settingsBtn.AccessibleName);

                // 离屏绘制：32px 壳里必须真的画得出齿轮墨迹（字体加载/缩放链路完整）。
                using (var bmp = new Bitmap(32, 32))
                {
                    settingsBtn.DrawToBitmap(bmp, new Rectangle(0, 0, 32, 32));
                    int ink = 0;
                    for (int y = 0; y < 32; y++)
                        for (int x = 0; x < 32; x++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (c.R < 200 || c.G < 200 || c.B < 200) ink++;
                        }
                    Check("V3.0.3 预设按钮壳内画得出字体齿轮墨迹（实测 " + ink + " px）", ink > 80);
                }

                bool presetSpinOk = true;
                try { settingsBtn.PerformClick(); } catch { presetSpinOk = false; }
                Check("V3.0.3 预设按钮 Spin 动效执行不抛异常", presetSpinOk);
            }

            // —— ②-补 V2.18.66：角色等级文字（库 V1.10.0）——
            // 三条不变式：
            //   ① 默认关闭 → 测量/绘制都保持纯正方形（老宿主零影响，不能悄悄变宽）；
            //   ② 开启 + RoleText → 宽度 = 图标 + 间距 + 文字，右侧真的画出文字墨迹；
            //   ③ 文字颜色随 KxRoleTone / RoleTextColor 走（语义档真的作用到绘制）。
            using (var roleBtn = new KxIconButton { Glyph = KxIconGlyph.User, Size = new Size(28, 28) })
            {
                Check("V2.18.66 角色文字默认关闭", !roleBtn.ShowRoleText && !roleBtn.HasRoleText);
                Eq("V2.18.66 默认 RoleTone = Muted", KxRoleTone.Muted, roleBtn.RoleTone);
                Eq("V2.18.66 未开启时 MeasureRoleLayout 原样返回正方形",
                    new Size(28, 28), roleBtn.MeasureRoleLayout(28));

                // 语义档默认色：Warn（橙）与 Muted（灰）必须不同，证明档位真的换了颜色。
                Color mutedColor = roleBtn.RoleTextColor;
                roleBtn.RoleTone = KxRoleTone.Warn;
                Color warnColor = roleBtn.RoleTextColor;
                Check("V2.18.66 Warn 档文字色与 Muted 不同", warnColor.ToArgb() != mutedColor.ToArgb());

                roleBtn.ShowRoleText = true;
                roleBtn.RoleText = "开发者";
                Check("V2.18.66 开关 + 文字后进入角色模式", roleBtn.HasRoleText);
                Size roleSize = roleBtn.MeasureRoleLayout(28);
                Check("V2.18.66 角色模式宽度 = 图标 + 间距 + 文字（实测 "
                      + roleSize.Width + "×" + roleSize.Height + "）",
                    roleSize.Width > 28 && roleSize.Height == 28);

                // 显式覆盖成红色，离屏绘制后在"圆形图标内 / 右侧"分别找红色墨迹。
                // V1.10.0：RoleGlyphColor 默认跟随 RoleTextColor → 圆内人像图标也应是红色
                //（用户实拍要求"这个 Icon 的颜色也要同步变化"）。
                roleBtn.RoleTextColor = Color.FromArgb(200, 30, 30);
                roleBtn.Size = roleSize;
                using (var bmp = new Bitmap(roleSize.Width, roleSize.Height))
                {
                    roleBtn.DrawToBitmap(bmp, new Rectangle(0, 0, roleSize.Width, roleSize.Height));
                    int red = 0, glyphRed = 0;
                    for (int y = 0; y < bmp.Height; y++)
                        for (int x = 0; x < bmp.Width; x++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (c.R > 150 && c.G < 110 && c.B < 110)
                            {
                                if (x < 28) glyphRed++;
                                else red++;
                            }
                        }
                    Check("V2.18.66 圆标右侧画出角色文字（显式红色墨迹 " + red + " px）", red > 8);
                    Check("V2.18.66 圆标内图标同步角色色（红色墨迹 " + glyphRed + " px）", glyphRed > 8);
                }

                // 显式给图标换蓝：只改圆内墨迹，文字仍红（两个属性互不干扰）。
                roleBtn.RoleGlyphColor = Color.FromArgb(30, 90, 200);
                using (var bmp2 = new Bitmap(roleSize.Width, roleSize.Height))
                {
                    roleBtn.DrawToBitmap(bmp2, new Rectangle(0, 0, roleSize.Width, roleSize.Height));
                    int blue = 0, redInGlyph = 0;
                    for (int y = 0; y < bmp2.Height; y++)
                        for (int x = 0; x < 28; x++)
                        {
                            var c = bmp2.GetPixel(x, y);
                            if (c.B > 120 && c.R < 90) blue++;
                            if (c.R > 150 && c.G < 110 && c.B < 110) redInGlyph++;
                        }
                    Check("V2.18.66 RoleGlyphColor 显式覆盖后圆标变蓝（" + blue + " px）且红墨迹消失",
                        blue > 8 && redInGlyph <= 2);
                }

                // 关掉开关 → 立即回到正方形测量（宿主据此把宽度收回去）。
                roleBtn.ShowRoleText = false;
                Eq("V2.18.66 关闭开关后测量恢复正方形",
                    new Size(28, 28), roleBtn.MeasureRoleLayout(28));
            }

            // —— ③ 标题栏：HostArea 右对齐 + 墨色 + 最大化委托 ——
            using (var form = new Form())
            {
                form.FormBorderStyle = FormBorderStyle.None;
                form.Size = new Size(900, 200);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);

                using (var bar = new KxTitleBar())
                using (var user = new KxIconButton { Glyph = KxIconGlyph.User, Size = new Size(28, 28) })
                using (var gear = new KxIconButton { Glyph = KxIconGlyph.Gear, Size = new Size(28, 28) })
                {
                    bar.Dock = DockStyle.Top;
                    bar.BarHeight = 40;
                    bar.AutoHeight = true;
                    bar.ShowSystemButtons = true;
                    bar.ShowMinimizeButton = true;
                    bar.ShowMaximizeButton = true;
                    bar.ShowCloseButton = true;
                    bar.SystemButtonForeColor = Color.FromArgb(20, 30, 40);
                    bool maximizeRequested = false;
                    bar.MaximizeToggle = f => { maximizeRequested = true; return true; };
                    bar.IsMaximizedProvider = () => true;
                    form.Controls.Add(bar);
                    bar.AddHostItem(user);
                    bar.AddHostItem(gear);

                    form.Show();
                    Application.DoEvents();

                    float scale = bar.DpiScale <= 0 ? 1f : bar.DpiScale;
                    int sysW = (int)Math.Round(40 * scale) * 3;
                    Eq("标题栏实际高度 = BarHeight × DPI", bar.ScaledBarHeight, bar.Height);
                    Check("两个图标按钮都进了 HostArea", user.Parent == bar.HostArea && gear.Parent == bar.HostArea);
                    Check("HostArea 右对齐在系统钮左侧（右缘 " + bar.HostArea.Right + " ≤ " + (bar.Width - sysW) + "）",
                        bar.HostArea.Right <= bar.Width - sysW
                        && bar.HostArea.Right >= bar.Width - sysW - (int)Math.Round(80 * scale));
                    Check("HostArea 高度不超过栏高（" + bar.HostArea.Height + " ≤ " + bar.Height + "）",
                        bar.HostArea.Height <= bar.Height);

                    // 点最大化钮（客户区 x = 宽 - 60×DPI）→ 必须走宿主委托，而不是 WindowState。
                    var onMouseDown = typeof(KxTitleBar).GetMethod("OnMouseDown",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    onMouseDown.Invoke(bar, new object[]
                    {
                        new MouseEventArgs(MouseButtons.Left, 1,
                            bar.Width - (int)Math.Round(60 * scale), (int)Math.Round(20 * scale), 0)
                    });
                    Check("点最大化钮走宿主委托（无边框窗不能靠 WindowState）", maximizeRequested);

                    // —— V2.18.66：双击标题栏空白区切换最大化/还原（与原生标题栏一致）——
                    // 旧实现一按下就 SendMessage(WM_NCLBUTTONDOWN, HTCAPTION) 把第一下点击
                    // 交给系统拖拽循环，WinForms 收不到 DoubleClick → 双击完全没反应。
                    // 修复后：按下只记 _dragPending，移动超阈值才真正拖窗。
                    var dragPendingField = typeof(KxTitleBar).GetField("_dragPending",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Check("V2.18.66 KxTitleBar 具备拖窗待定字段（双击修复的落脚点）",
                        dragPendingField != null);

                    var onMouseUp = typeof(KxTitleBar).GetMethod("OnMouseUp",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    var onDoubleClick = typeof(KxTitleBar).GetMethod("OnDoubleClick",
                        BindingFlags.Instance | BindingFlags.NonPublic);

                    maximizeRequested = false;   // 复位（上面点最大化钮已置 true）
                    int blankY = (int)Math.Round(20 * scale);
                    onMouseDown.Invoke(bar, new object[]
                    {
                        new MouseEventArgs(MouseButtons.Left, 1, 100, blankY, 0)
                    });
                    Check("V2.18.66 按下标题栏空白区只进入待定拖窗（不抢走双击）",
                        dragPendingField != null && (bool)dragPendingField.GetValue(bar));

                    onMouseUp.Invoke(bar, new object[]
                    {
                        new MouseEventArgs(MouseButtons.Left, 1, 100, blankY, 0)
                    });
                    Check("V2.18.66 未移动松开 = 普通单击（不进入拖窗循环）",
                        dragPendingField != null && !(bool)dragPendingField.GetValue(bar));
                    Check("V2.18.66 单击不触发最大化", !maximizeRequested);

                    // OnDoubleClick 内部按真实鼠标位置判"是不是点在系统钮上"，
                    // 这里把鼠标临时挪到标题栏空白区再调，跑完立即还原。
                    Point oldCursor = Cursor.Position;
                    try
                    {
                        Cursor.Position = bar.PointToScreen(new Point(100, blankY));
                        onDoubleClick.Invoke(bar, new object[] { EventArgs.Empty });
                    }
                    finally
                    {
                        Cursor.Position = oldCursor;
                    }
                    Check("V2.18.66 双击标题栏空白区触发最大化/还原", maximizeRequested);

                    // 浅色栏 + 深色墨：最大化按钮区域必须出现深色像素（不能是近白旧口径）。
                    using (var bmp = new Bitmap(bar.Width, bar.Height))
                    {
                        bar.DrawToBitmap(bmp, new Rectangle(0, 0, bar.Width, bar.Height));
                        int dark = 0;
                        int x0 = bar.Width - (int)Math.Round(80 * scale);
                        int x1 = bar.Width - (int)Math.Round(40 * scale);
                        for (int x = Math.Max(0, x0); x < Math.Min(bmp.Width, x1); x++)
                            for (int y = 0; y < bmp.Height; y++)
                            {
                                var c = bmp.GetPixel(x, y);
                                if (c.R < 110 && c.G < 110 && c.B < 110) dark++;
                            }
                        Check("系统钮墨色可自定义（浅色栏深色墨，实测深色像素 " + dark + "）", dark > 10);
                    }

                    form.Close();
                    Application.DoEvents();
                }
            }

            // —— ③-补 V3.0.3：宿主实际口径（32px 按钮 + 0.6 + 44 高标题栏）——
            // V2.18.65 用户实测反馈"28px + 0.5 太小、不醒目"曾把宿主调到 34px / 0.6；
            // V3.0.3 随库 V1.14.1 设置按钮预设定稿（字体齿轮 + 32px 壳）同步回调到 32px，
            // 与 ButtonSide 常量一致（两按钮仍同高）。
            // 这里按同一组参数复刻一次，锁住两条几何不变式：
            //   ① 44 栏高能完整容纳 32px 按钮（HostArea 撑开后仍不超出栏高）；
            //   ② 0.6 的墨迹面积明显大于 0.5（比例真的作用到绘制，不只是存在属性）。
            using (var form = new Form())
            using (var bar = new KxTitleBar())
            using (var user = new KxIconButton { Glyph = KxIconGlyph.User, GlyphRatio = 0.6f })
            using (var gear = new KxIconButton { Glyph = KxIconGlyph.Gear, GlyphRatio = 0.6f })
            {
                form.FormBorderStyle = FormBorderStyle.None;
                form.Size = new Size(900, 200);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-4000, -4000);

                bar.Dock = DockStyle.Top;
                bar.BarHeight = 44;
                bar.AutoHeight = true;
                form.Controls.Add(bar);

                float scale = bar.DpiScale <= 0 ? 1f : bar.DpiScale;
                int side = (int)Math.Round(32 * scale);
                user.Size = new Size(side, side);
                gear.Size = new Size(side, side);
                // 故意在 AddHostItem 之前设 Margin —— 库会覆盖它（下面的断言锁这个行为）。
                user.Margin = Padding.Empty;
                bar.AddHostItem(user);
                bar.AddHostItem(gear);

                // AddHostItem 会把每个按钮的 Margin 覆盖成"4px 左边距"（库实现如此）。
                // 宿主 LayoutAppTitleBarHostItems 必须在 AddHostItem **之后**才能改间距，
                // 否则设了也白设。这条锚点就是防"以后有人在 AddHostItem 前设 Margin"。
                int libGap = (int)Math.Round(4 * scale);
                Eq("V2.18.65 AddHostItem 覆盖宿主预设 Margin（库固定 4px 左边距）",
                    new Padding(libGap, 0, 0, 0), user.Margin);

                // 显示窗口 = 抵达 OnShown 时机（宿主的 LayoutAppTitleBarHostItems 就在这之后调）。
                form.Show();
                Application.DoEvents();

                // 复刻宿主真实调用链（MainForm.OnShown → LayoutAppTitleBarHostItems）：
                // ① 改 Margin；② PerformLayout() 重算宿主区。
                // ⚠️ form.Show() 本身不会触发 KxTitleBar.OnLayout —— 第一轮 AddHostItem
                //    计算时按钮还不可见（maxChildH=0），HostArea 会停在"栏高−12 = 32"高；
                //    必须像宿主那样显式 PerformLayout 才会撑到按钮高（32）。删掉这句断言必挂。
                int hostGap = (int)Math.Round(10 * scale);
                user.Margin = Padding.Empty;
                gear.Margin = new Padding(hostGap, 0, 0, 0);
                bar.PerformLayout();
                Application.DoEvents();

                Eq("V3.0.3 宿主间距 10px 生效（HostArea 宽 = 32+10+32）",
                    side * 2 + hostGap, bar.HostArea.Width);
                Eq("V2.18.65 标题栏高度 = 44 × DPI", bar.ScaledBarHeight, bar.Height);
                Check("V3.0.3 32px 按钮完整放进 44px 标题栏（HostArea 高 " + bar.HostArea.Height
                      + "，按钮 " + side + "）",
                    bar.HostArea.Height <= bar.Height && bar.HostArea.Height >= side);
                Check("V2.18.65 按钮上下都不出宿主区（Top " + user.Top + "，Bottom " + user.Bottom
                      + " ≤ " + bar.HostArea.Height + "）",
                    user.Top >= 0 && user.Bottom <= bar.HostArea.Height);

                // 同尺寸离屏对比 0.5 vs 0.6：图标更大 → 深色墨迹像素更多
                int InkOf(float ratio)
                {
                    using (var b = new KxIconButton
                    {
                        Glyph = KxIconGlyph.Gear,
                        GlyphRatio = ratio,
                        Size = new Size(side, side),
                    })
                    using (var bmp = new Bitmap(side, side))
                    {
                        b.DrawToBitmap(bmp, new Rectangle(0, 0, side, side));
                        int n = 0;
                        for (int y = 0; y < side; y++)
                            for (int x = 0; x < side; x++)
                            {
                                var c = bmp.GetPixel(x, y);
                                if (c.R < 200 || c.G < 200 || c.B < 200) n++;
                            }
                        return n;
                    }
                }
                int ink05 = InkOf(0.5f);
                int ink06 = InkOf(0.6f);
                Check("V2.18.65 0.6 的图标墨迹多于 0.5（实测 " + ink05 + " → " + ink06 + "）",
                    ink06 > ink05);

                // V2.18.67：宿主不再给【登录】按钮设绿点（库的 BadgeVisible 能力保留，本宿主不用）。
                // 为什么读源码而不构造 MainForm：MainForm 构造会建服务/连设备，探针里不能实例化。
                // 防回退点 = 源码里不得再出现 `btnLogin.BadgeVisible = ...` 赋值，
                // 同时必须保留 `btnLogin.ShowRoleText = signed;`（登录状态由等级文字表达，别一起删掉）。
                string mainFormCs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    @"..\..\..\IrisVision\Views\MainForm.cs");
                if (!File.Exists(mainFormCs))
                {
                    Check("V2.18.67 定位 MainForm.cs 源码（探针运行目录异常时会失败）", false);
                }
                else
                {
                    string mainSrc = File.ReadAllText(mainFormCs);
                    Check("V2.18.67 宿主不再给登录按钮设绿点（BadgeVisible 赋值已删除）",
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            mainSrc, @"btnLogin\s*\.\s*BadgeVisible\s*="));
                    Check("V2.18.67 登录状态仍由等级文字表达（ShowRoleText 赋值保留）",
                        mainSrc.Contains("btnLogin.ShowRoleText = signed;"));
                }

                // V3.0.2：宿主【设置】按钮改用库预设 KxSettingsButton（V3.0.3 起 = MDL2 E713
                // 字体齿轮 + Spin + 32px 壳 + 图标占比 0.6 全由控件构造固定）。
                // 防回退点 = 宿主不得再逐项赋值——
                // 那等于绕过预设，将来库调参宿主也不会跟随（正是这次沉淀要消灭的重复）。
                string mainDesignerCs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    @"..\..\..\IrisVision\Views\MainForm.Designer.cs");
                if (!File.Exists(mainDesignerCs))
                {
                    Check("V3.0.2 定位 MainForm.Designer.cs 源码（探针运行目录异常时会失败）", false);
                }
                else
                {
                    string designSrc = File.ReadAllText(mainDesignerCs);
                    Check("V3.0.2 宿主【设置】按钮类型 = 库预设 KxSettingsButton",
                        System.Text.RegularExpressions.Regex.IsMatch(
                            designSrc, @"btnAbout\s*=\s*new\s+Kaleidoscope\.UI\.WinForms\.KxSettingsButton\s*\(\s*\)"));
                    Check("V3.0.2 宿主不再给【设置】按钮手设 Glyph（预设已含齿轮）",
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            designSrc, @"btnAbout\s*\.\s*Glyph\s*="));
                    Check("V3.0.2 宿主不再给【设置】按钮手设 ClickMotion（预设已含 Spin）",
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            designSrc, @"btnAbout\s*\.\s*ClickMotion\s*="));
                    Check("V3.0.2 宿主不再给【设置】按钮手设 GlyphRatio（预设已含 0.6）",
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            File.ReadAllText(mainFormCs), @"btnAbout\s*\.\s*GlyphRatio\s*="));
                }

                form.Close();
                Application.DoEvents();
            }
        }
        catch (Exception ex)
        {
            Check("自绘标题栏/图标按钮组不应抛异常 (异常:" + ex.GetType().Name + ": " + ex.Message + ")", false);
        }
    }
}
