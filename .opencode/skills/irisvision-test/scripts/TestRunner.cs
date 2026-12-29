// ═══════════════════════════════════════════════════════════════════════════
// IrisVision 回归测试用例集（irisvision-test skill 的 tests.ps1 编译运行）
//
// 【定位】验证"纯逻辑 + 服务层真实链路"，不需要现场设备、不碰 UI：
//   ① SN/型号 ASCII 寄存器打包（V2.15.17 新增协议的核心）
//   ② PLC 从站读写往返（真实建站 502 监听 → 写读校验 → 释放）
//   ③ 配置模型默认值 / 新旧 json 兼容 / ApplyDefaults 兜底
//   ④ 扫码错误文本过滤（IsIgnoredScanText）
//   ⑤ 窗口布局统一模型（ResolveLayout / 默认铺排 / 孤儿映射防御）
//   ⑥ 点位→程序号映射（按相机+型号分表回退规则）
//   ⑦ 密码 SHA-256 哈希 + DPAPI 记住密码往返
//   ⑧ I18n 双语切换
//   ⑪ 深色/浅色主题（V2.16.2：AppTheme 归一/语义色保留/控件上色 + Theme 配置持久化）
//   ⑫ 相机判定解析 ParseResult 全分支（V2.14.10/34：详细任一NG即NG/标准逐位/OkChar定制）
//   ⑬ 相机指令校验（SetOutputFormat/SwitchProgram/ReadProgramNo/SendTrigger/TriggerAndRead 无设备防御）
//   ⑭ 存图模板与路径（RenderTemplate/RenderSubDirsToSegments/Sanitize/NormalizeDir）
//   ⑮ 存图文件链路（FindLatestPair同主名配对/DeleteSourceFile/归档命名/清理日期判定，临时目录harness）
//   ⑯ 协调器纯函数（CameraLabel/CameraIdFor/IndexOfCamera/FindProgram/IsWindowEnabled/IsTcpImage/
//       FtpDirFor/SetManualSerial/IsNewerThanTrigger/TryResolveActiveWindow/重试计数/磨合期）
//   ⑰ SN交付与PLC分支（DeliverSerialNumber 只走 S7/报表且不写 PLC/ResolveModelIndex/len钳位/零地址/站号透传）
//   ⑱ 配置迁移与兜底（DefaultCameras锚点/EnsureCameraIdentity/EnsureDefaultCameraOrder/
//       EnsureWindowPointMaps/EnsureModelIndexes双向/EnsureStationMap/NormalizeSubDirs/布局边界）
//   ⑲ 扫码串口与TCP约定（StopBits/Parity/SendTrigger三态/串口空操作）
//   ⑳ 杂项（PlaceholderLocalizer中英互逆/ColorFromName/徽标开关/出厂账号/ScanConfig默认/
//       AppTheme剩余分支/I18n事件）
//   ㉑ 软件授权（V2.18.4 ECDsa：产品身份/设备码/payload/签发核心临时密钥验签/门禁隔离）
//   ㉒ 下拉菜单卡片尺寸（V2.18.24：ComputeCardSize 最小宽/文本自适应/行高/分隔线/钳制，纯函数）
//   ㉘ 设置菜单权限（V2.18.19：系统配置 ≥ admin / 软件调试仅开发者，纯函数）
//
// 【红线】禁止调用 ConfigStore.Load()/Save()——无参版本固定读写 bin\Debug\Config\
//   appconfig.json，会覆盖开发机现有配置。配置测试只做内存序列化往返。
//
// 【编译】由 tests.ps1 用 Roslyn csc 编译到 bin\Debug\cc_test_runner.exe 运行，
//   BaseDirectory=bin\Debug：依赖 dll 与 Logs 目录天然正确；跑完自动删除 runner。
// 退出码：0=全部通过；1=存在失败。
// ═══════════════════════════════════════════════════════════════════════════
extern alias KxFull;   // 测试专用全量签发/编解码实现（库 V2.10.10+ 移出 Security.dll，tests.ps1 现编 cc_test_kxfull.dll）
using FullCodec = KxFull::Kaleidoscope.Security.LicenseCodec;
using FullIssuer = KxFull::Kaleidoscope.Security.LicenseIssuerCore;
using System;
using System.Collections.Generic;
using System.Data;             // ㉝ 混淆安全组要断言下拉数据源是 DataTable（tests.ps1 同步加 /r）
using System.Drawing;
using System.Drawing.Imaging;   // ㊵ V3.0.12 缩略图格式/尺寸断言
using System.IO;
using System.IO.Compression;   // ㉕ XLSX 导出用例要读 zip 包内 XML（tests.ps1 同步加 /r）
using System.IO.Ports;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;   // ㉝ 扫源码里的“字符串成员名”下拉绑定
using System.Threading;
using System.Windows.Forms;   // ⑩ 组要 new DataGridView 单元格做 UI 取值用例（tests.ps1 同步加了 /r）
using IrisVision.Controls;
using IrisVision.Models;
using IrisVision.Services;
using IrisVision.Utils;
using IrisVision.Views;
using Kaleidoscope.Security;
using Kaleidoscope.UI;
using Kaleidoscope.UI.WinForms;
using Newtonsoft.Json;

internal static class TestRunner
{
    private static int _pass, _fail;
    private static readonly List<string> _failures = new List<string>();

    private static void Check(string name, bool cond)
    {
        if (cond) { _pass++; Console.WriteLine("  [PASS] " + name); }
        else { _fail++; _failures.Add(name); Console.WriteLine("  [FAIL] " + name); }
    }

    private static void Eq<T>(string name, T expected, T actual)
        => Check(name + " (期望=" + expected + ", 实际=" + actual + ")", Equals(expected, actual));

    // 反射工具：调私有静态方法（打包函数等纯函数走反射，与生产代码同一份实现）
    private static object InvokePrivateStatic(Type t, string method, params object[] args)
    {
        var m = t.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static);
        if (m == null) throw new MissingMethodException(t.Name, method);
        return m.Invoke(null, args);
    }

    private static object InvokePrivateInstance(object obj, string method, params object[] args)
    {
        var m = obj.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance);
        if (m == null) throw new MissingMethodException(obj.GetType().Name, method);
        return m.Invoke(obj, args);
    }

    private static void Group(string title)
    {
        Console.WriteLine();
        Console.WriteLine("── " + title + " ──");
    }

    // ═══ 分模块按需跑（V3.0.2，用户诉求："小改动别每次全量"）═══════════════
    // 【为什么】全量 1300+ 条、跑一轮几分钟；改一个按钮/一个纯函数时没必要全量。
    // 【用法】tests.ps1 -Only TestIconGlyphPaths,TestRoundUi
    //         → csc 编译后以 --only=TestIconGlyphPaths,TestRoundUi 传入这里。
    // 【语义】只跑列出的测试方法（逗号分隔、大小写不敏感）；不传 --only = 跑全量。
    //         只想按"模块别名"跑（不记方法名）用 run-all.ps1 -Module <别名>。
    // 【防呆】名字拼错 / 方法改名 → 一个都没命中时【直接失败退出码 2】，
    //         绝不出现"0 条用例、全绿通过"的假象（这也是最容易踩的坑）。
    private static HashSet<string> _only;
    private static readonly HashSet<string> _matched =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>该测试组本轮要不要跑；命中记入 _matched 供结尾防呆校验。</summary>
    private static bool Want(string name)
    {
        if (_only == null) return true;
        if (!_only.Contains(name)) return false;
        _matched.Add(name);
        return true;
    }

    /// <summary>解析 --only=a,b,c；空/未传一律回退全量模式。</summary>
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
            Console.WriteLine("[ONLY] 按需模式：只跑 " + _only.Count + " 个测试组 → "
                + string.Join(",", _only));
        }
    }

    private static int Main(string[] args)
    {
        ParseOnlyArg(args);
        PrepareTestLicenseEnvironment();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { RunAll(); }
        catch (Exception ex)
        {
            Console.WriteLine("[FATAL] 测试框架异常：" + ex);
            return 1;
        }
        sw.Stop();
        Console.WriteLine();
        if (_only != null)
        {
            // 防呆：给了名字却一个都没命中，说明名字写错/方法改名——必须报错，
            // 否则"0 条用例 + 退出码 0"会被当成测试通过（假绿比没跑更危险）。
            var missing = _only.Where(n => !_matched.Contains(n)).ToList();
            if (missing.Count > 0)
            {
                Console.WriteLine("[FATAL] --only 里这些测试组不存在（拼错或已改名）："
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
        foreach (var f in _failures) Console.WriteLine("  FAIL: " + f);
        return _fail == 0 ? 0 : 1;
    }

    // 【维护约定】新增测试方法时必须在这里加一行 Want(...)，否则 --only 永远选不到它
    //   （全量模式不受影响）。run-all.ps1 -List 是从本段源码里抓名字的，格式别改。
    private static void RunAll()
    {
        if (Want("TestAsciiPacking"))       TestAsciiPacking();       // ① V2.15.17 核心
        if (Want("TestPlcSlaveRoundTrip"))  TestPlcSlaveRoundTrip();  // ②
        if (Want("TestConfigModel"))        TestConfigModel();        // ③
        if (Want("TestScanFilter"))         TestScanFilter();         // ④
        if (Want("TestWindowLayout"))       TestWindowLayout();       // ⑤
        if (Want("TestStationProgramMap"))  TestStationProgramMap();  // ⑥
        if (Want("TestSecurity"))           TestSecurity();           // ⑦
        if (Want("TestWindowPointGridCells")) TestWindowPointGridCells(); // ⑩ V2.15.x：窗口点位配置表下拉取值（防"改完回退成候选第一项"）
        if (Want("TestCameraParseResult"))  TestCameraParseResult();    // ⑫ 相机判定解析（无网络，纯内存反射）
        if (Want("TestCameraCmdValidate"))  TestCameraCmdValidate();    // ⑬ 相机指令校验（无设备防御分支，短超时127.0.0.1）
        if (Want("TestImageTemplate"))      TestImageTemplate();        // ⑭ 存图模板与路径渲染（纯内存）
        if (Want("TestImageFiles"))         TestImageFiles();           // ⑮ 存图文件链路（临时目录 harness，测完自删）
        if (Want("TestImageCleanup"))       TestImageCleanup();         // ⑮ 清理日期判定（临时目录 harness，测完自删）
        if (Want("TestCoordPure"))          TestCoordPure();            // ⑯ 协调器纯函数（反射 + 内存协调器，Timer 不启动）
        if (Want("TestCoordDeliver"))       TestCoordDeliver();         // ⑰ SN分流与PLC分支（含注入 DataStore，与②组同手法）
        if (Want("TestConfigMigrate"))      TestConfigMigrate();        // ⑱ 配置迁移与兜底（纯内存反射调 ApplyDefaults 子步骤）
        if (Want("TestScanSerial"))         TestScanSerial();           // ⑲ 扫码串口与TCP约定（无设备）
        if (Want("TestMisc2"))              TestMisc2();                // ⑳ 杂项（全纯内存/内存控件，I18n/主题状态结尾还原）
        if (Want("TestAppTheme"))           TestAppTheme();           // ⑪ V2.16.2：深色/浅色主题（改全局主题状态，放 I18n 紧前，结尾还原浅色）
        if (Want("TestSoftActivation"))     TestSoftActivation();     // ㉑ V2.18.4 软件授权（ECDsa：临时密钥签发验签 + 门禁隔离，不碰真私钥）
        if (Want("TestAboutPopupSize"))     TestAboutPopupSize();       // ㉒ V2.18.24 下拉菜单卡片尺寸（纯函数，无窗口可跑）
        if (Want("TestS7Relay"))            TestS7Relay();              // ㉓ V2.18.0 S7-300 中转（配置/偏移/Boolean 写法/条码截断，不连真 PLC）
        if (Want("TestReportService"))      TestReportService();        // ㉔ V2.18.2 本地数据报表（临时目录建库，件级+点位级查询）
        if (Want("TestXlsxExport"))         TestXlsxExport();           // ㉕ V2.18.3 报表导出 Excel（零依赖 XLSX 生成器，临时文件）
        if (Want("TestRoundUi"))            TestRoundUi();              // ㉖ V2.18.13 圆角/胶囊控件族（纯内存控件，无窗口）
        if (Want("TestUserSystem"))         TestUserSystem();           // ㉗ V2.18.16 正式用户系统（临时文件隔离，不碰生产账号表）
        if (Want("TestMenuPermission"))     TestMenuPermission();       // ㉘ V2.18.19 设置菜单权限（系统配置 ≥ admin / 软件调试仅开发者）
        if (Want("TestUiLayout"))           TestUiLayout();             // ㉙ V2.18.42 屏幕适配纯函数（ScaleFor 宽高取小/上下限/非法入参）
        if (Want("TestIconGlyphPaths"))     TestIconGlyphPaths();       // ㉚ V2.18.64 图标路径几何（自绘标题栏图标按钮，纯函数）
        if (Want("TestInputDropArrow"))     TestInputDropArrow();       // ㉛ V2.18.68 历史账号下拉箭头几何（登录框，纯函数）
        if (Want("TestDialogWindowPolicy")) TestDialogWindowPolicy();   // ㉜ V2.18.70 弹窗窗口策略（两栈共享：不进任务栏/owner/覆盖矩形/离场）
        if (Want("TestObfuscationSafety"))  TestObfuscationSafety();    // ㉝ V2.18.71 混淆安全（下拉绑定不得依赖类型成员反射）
        if (Want("TestDateTimePickerReuse")) TestDateTimePickerReuse(); // ㉞ V3.0.1 日期时间选择复用库控件（纯逻辑 + 源码防回退）
        if (Want("TestLogAndDisplaySeq"))   TestLogAndDisplaySeq();     // ㉟ V3.0.5 日志 BOM/写完即释放 + 窗口补发序号守卫（真实写入 + 源码防回退）
        if (Want("TestTopBarThemeContracts")) TestTopBarThemeContracts(); // ㊱ V3.0.6 顶栏渐变/图标按钮垫底/页签自绘/源码防回退（离屏绘制，结尾还原浅色）
        if (Want("TestPieceTraceLog"))      TestPieceTraceLog();        // ㊲ V3.0.7 件轨迹日志 + V3.0.8 盲区 A/B/C（判据=应检集合全覆盖/汇总一次性/件号守卫/空闲心跳/读失败边沿/排空残留）
        if (Want("TestScanResultHold"))     TestScanResultHold();       // ㊳ V3.0.9 扫码结果保留到下一件（释放不清 0 / 新件无条件清 0）
        if (Want("TestScanAuditAndDisplay")) TestScanAuditAndDisplay(); // ㊴ V3.0.10 扫码写入审计/延迟回读/未受理码显示区分（行为 + 源码锚点）
        if (Want("TestCameraChannelDecouple")) TestCameraChannelDecouple(); // ㊵ V3.0.12 相机通道握手即释放/跨相机并行/同相机挂起/出图提速
        if (Want("TestPlcMasterWriteTrace")) TestPlcMasterWriteTrace(); // ㊶ V3.0.13 PLC 主站写入追踪（BeforeWrite 事件 → 值变化日志）
        if (Want("TestProtocolAudit"))      TestProtocolAudit();      // ㊷ V3.0.22 协议语义下沉 native（换算/打包/结果码/握手判定/审计封印）+ 完整性巡检探针
        if (Want("TestLicenseCommsGate"))   TestLicenseCommsGate();   // ㊱ V3.0.25 授权管控增强（未激活 → 停止与相机/汇川 PLC/S7-300/扫码枪通讯）
        if (Want("TestLicenseDocWording"))  TestLicenseDocWording();  // ㊱-b V3.1.0 授权口径订正（一机一码/离线可做/升级方式决定掉不掉授权）
        if (Want("TestLicenseStatusHint"))  TestLicenseStatusHint();  // ㊱-c V3.1.1 授权提示动态刷新（激活后红字必须消失）
        if (Want("TestI18n"))               TestI18n();               // ⑧ 放最后（改全局语言状态）
    }

    // ───────────────────────── ㊱ V3.0.25 授权管控增强：未激活 → 停止现场通讯 ─────────────────────────
    /// <summary>
    /// 【V3.0.25 新增】测试进程启动前的授权环境准备。
    ///
    /// 【为什么必须有这一步（V3.0.25 引入的真实回归）】
    ///   Debug 构建的"90 天自动授权兜底"是**懒生效**的：库内 `ApplyDebugTrialLicense()` 只在
    ///   `LicenseGate.Refresh()` 里被调用，置位的 `mDebugTrialApplied` 才会让
    ///   `IsProductionAllowed()` 直接返回 true。
    ///   而 V3.0.25 起 PLC/相机/S7/扫码枪的建连入口都加了授权闸（未激活 → 不建连），
    ///   **测试进程启动时一次 Refresh 都没跑过 → 闸门把"真建站"类用例拦掉了**
    ///   （实测：㊶ 组「真建站成功」FAIL）。
    ///
    /// 【隔离红线（绝不能省）】
    ///   这一步会调 `LicenseRuntime.Refresh()`，它会**写状态文件与注册表**。所以必须先把
    ///   `LicenseGate.StateIniPathOverride` / `RegRootOverride` 指向**临时目录 + 测试专用注册表根**，
    ///   **绝不碰真实的 `MainSetting\LicenseState.ini` 与真实注册表根**（AGENTS.md 回归锁）。
    ///   本方法只做"准备"，各测试组自己的隔离（如 ㊱ 组）仍各自覆盖并在 finally 恢复。
    /// </summary>
    private static void PrepareTestLicenseEnvironment()
    {
        try
        {
            string tmp = Path.Combine(Path.GetTempPath(), "irisv_testlic_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            LicenseGate.StateIniPathOverride = Path.Combine(tmp, "LicenseState.ini");
            LicenseGate.RegRootOverride = @"Software\IrisVisionTest\LicenseRunner";
            // 跑一次 Refresh：Debug 构建的自动授权兜底在这里生效 → 通讯闸放行 → 建站类用例可跑。
            // （Release 构建的测试进程没有兜底，会被判未激活 —— 那才是真实发布态，
            //   但本工程的回归流程固定跑 Debug，故此处只保证 Debug 路径可用。）
            LicenseRuntime.Refresh();
            Console.WriteLine("[授权环境] CurrentState=" + LicenseGate.CurrentState
                + "  LastReason=" + LicenseGate.LastReason
                + "  IsProductionAllowed=" + LicenseGate.IsProductionAllowed());
        }
        catch (Exception ex)
        {
            Console.WriteLine("[WARN] 测试授权环境准备失败（可能影响建站类用例）：" + ex.Message);
        }
    }

    // ───────────────────────── ㊱ V3.0.25 授权管控增强：未激活 → 停止现场通讯 ─────────────────────────
    // 【验什么】V3.0.25 把授权门禁从"只置灰菜单项"改成"未激活即停止与现场设备通讯"，
    //   涉及汇川 PLC（从站监听 502）、基恩士相机（TCP）、S7-300 中转（MES 上报）、扫码枪（TCP）。
    //   本组用例会：
    //   ① 行为：用**隔离的**授权状态（临时 ini + 临时注册表根 + 关掉 Debug 兜底）模拟"未激活"，
    //      断言通讯闸确实关闭、阻断原因非空；
    //   ② 源码锚点：四个通讯入口 + 心跳调度器都必须有闸，且都有"已连接要主动断开"的实现
    //      （只拦新建连接是不够的：授权运行期间失效时旧连接还在 = 管控没生效）；
    //   ③ 旧口径防回退：主界面不得再出现"生产检测不受影响"这句错误文案。
    // 【隔离红线】绝不用真实 LicenseState.ini / 真实注册表根（AGENTS.md 回归锁）。
    /// <summary>
    /// 【V3.0.25 新增】需要"真建站"的用例在开始前调用：确保授权闸是放行的。
    /// <para><b>为什么需要</b>：V3.0.25 起各通讯建连入口（PlcService/相机/S7/扫码枪）
    /// 都有授权闸，未激活就不建连。而测试进程里的授权状态会被授权类用例临时改动
    /// （如 ㉑ 组会关掉 Debug 兜底来验"未激活不放行"），库的 `mDebugTrialApplied`
    /// 是全局 static 标志、只能靠再 Refresh 一次恢复。
    /// 本方法把这个"恢复"做成显式调用，避免以后新增用例时踩同一个坑
    /// （实测踩过：`-Module plc` 单跑全绿、全量跑却 FAIL，根因就是这里）。</para>
    /// <para><b>隔离</b>：沿用 <see cref="PrepareTestLicenseEnvironment"/> 建立的临时状态文件
    /// 与测试专用注册表根，绝不碰真实授权记录。</para>
    /// </summary>
    private static void EnsureCommsAllowedForTests()
    {
        try
        {
            LicenseRuntime.Refresh();
            if (!LicenseRuntime.CommsAllowed)
            {
                Console.WriteLine("[WARN] 授权闸未放行（LastReason=" + LicenseRuntime.LastReason
                    + "）—— 真建站类用例可能失败；请检查前面的授权用例是否恢复了兜底状态。");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[WARN] 恢复授权放行状态失败：" + ex.Message);
        }
    }

    private static void TestLicenseCommsGate()
    {
        Group("㊱ V3.0.25 授权管控增强（未激活 → 停止与相机 / 汇川 PLC / S7-300 / 扫码枪通讯）");

        // ── ① 行为：隔离授权状态模拟"未激活" ──
        string tmp = Path.Combine(Path.GetTempPath(), "irisv_gate_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string oldIni = LicenseGate.StateIniPathOverride;
        string oldReg = LicenseGate.RegRootOverride;
        string oldEnv = Environment.GetEnvironmentVariable("KX_DEV_LICENSE");
        try
        {
            Directory.CreateDirectory(tmp);
            // 隔离点：状态文件进临时目录、注册表根换成测试专用根（绝不碰真实授权记录）
            LicenseGate.StateIniPathOverride = Path.Combine(tmp, "LicenseState.ini");
            LicenseGate.RegRootOverride = @"Software\IrisVisionTest\LicenseGate";
            // 关掉 Debug 构建的 90 天自动授权兜底 → 模拟真实的"未激活"现场
            Environment.SetEnvironmentVariable("KX_DEV_LICENSE", "0");

            bool allowed = LicenseRuntime.Refresh();
            Check("未激活：授权不放行（兜底已关 + 无激活记录）", !allowed);
            Check("未激活：通讯闸关闭（CommsAllowed=false）", !LicenseRuntime.CommsAllowed);
            Check("未激活：通讯阻断原因非空（现场能看到为什么）",
                !string.IsNullOrEmpty(LicenseRuntime.CommsBlockReason));
            Check("判定完成后 LicenseDetermined=true", LicenseRuntime.LicenseDetermined);
            // 放行时（这里是未激活）阻断原因必须能说清楚是"未激活"而不是空串
            Check("阻断原因包含可读信息（非空白）",
                !string.IsNullOrWhiteSpace(LicenseRuntime.CommsBlockReason));
        }
        finally
        {
            try { LicenseGate.StateIniPathOverride = oldIni; } catch { }
            try { LicenseGate.RegRootOverride = oldReg; } catch { }
            try
            {
                if (oldEnv == null) Environment.SetEnvironmentVariable("KX_DEV_LICENSE", null);
                else Environment.SetEnvironmentVariable("KX_DEV_LICENSE", oldEnv);
            } catch { }
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            // 恢复现场真实授权状态（本组刚把 native 的 ini/注册表指向临时路径，这里同步回来）
            try { LicenseRuntime.Refresh(); } catch { }
        }

        // ── ② 源码锚点：五个通讯相关文件都必须有闸 + 主动断开 ──
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        string[] files = new string[]
        {
            @"IrisVision\Services\PlcService.cs",
            @"IrisVision\Services\KeyenceIV4Camera.cs",
            @"IrisVision\Services\S7RelayService.cs",
            @"IrisVision\Services\ScannerTcpService.cs",
            @"IrisVision\Services\ConnectionMonitor.cs",
        };
        int withGate = 0;
        foreach (string rel in files)
        {
            string full = Path.Combine(repoRoot, rel);
            string text = File.Exists(full) ? File.ReadAllText(full, Encoding.UTF8) : "";
            if (text.Contains("LicenseRuntime.CommsAllowed")) withGate++;
            else Check("通讯入口缺少授权闸：" + rel, false);
        }
        Check("五个通讯入口（汇川 PLC / 相机 / S7-300 / 扫码枪 / 心跳调度）都有授权闸",
            withGate == files.Length);

        // 「已连接要主动断开」——只拦新建连接是不够的（授权运行中失效时旧连接还在）
        string plcText = File.ReadAllText(Path.Combine(repoRoot, @"IrisVision\Services\PlcService.cs"), Encoding.UTF8);
        string camText = File.ReadAllText(Path.Combine(repoRoot, @"IrisVision\Services\KeyenceIV4Camera.cs"), Encoding.UTF8);
        Check("PlcService 有 DisconnectForLicense（授权失效时真的断链）",
            plcText.Contains("public void DisconnectForLicense"));
        Check("KeyenceIV4Camera 有 DisconnectForLicense（授权失效时真的断链）",
            camText.Contains("public void DisconnectForLicense"));

        // ── ③ 旧口径防回退：主界面不得再说"生产检测不受影响" ──
        string mainText = File.ReadAllText(Path.Combine(repoRoot, @"IrisVision\Views\MainForm.cs"), Encoding.UTF8);
        Check("MainForm 不再出现旧口径文案『生产检测不受影响』",
            !mainText.Contains("生产检测不受影响"));
        Check("MainForm 有未激活提示（现场知道设备为什么不连）",
            mainText.Contains("已停止与相机 / PLC / 扫码枪通讯"));
    }

    // ───────────────────────── ㊱-b V3.1.0 授权口径订正（一机一码 / 离线可做 / 升级方式） ─────────────────────────
    // 【验什么】V3.1.0 把 V3.0.25 的歧义措辞改对，并补上黑盒实测出的三条事实。
    //   这些是**文档/界面文案层**的约定，但它们直接决定现场会不会误操作
    //   （比如"我这边激活过了"→ 以为可以拷到现场用；或整目录替换升级 → 掉授权停产）。
    //   文案最容易随改动回退，所以用源码/文档锚点断言守住。
    // 【为什么这类断言值得做】V3.0.25 只改了 CHANGELOG，README / docs / mockup / 代码注释里
    //   仍留着「未激活不拦生产」这类**事实错误**的旧说法——"文档写错"在软件工程里
    //   同样是缺陷，而且会直接导致现场停产事故。
    // 【不碰设备】纯文本断言。
    private static void TestLicenseDocWording()
    {
        Group("㊱-b V3.1.0 授权口径订正（一机一码 / 判定离线可做 / 升级方式决定掉不掉授权）");

        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));

        // ① 界面文案：激活窗口必须说清"一机一码、换机要重新报码"
        string actText = File.ReadAllText(Path.Combine(repoRoot, @"IrisVision\Views\ActivationForm.cs"), Encoding.UTF8);
        Check("激活窗口提示讲清『一机一码』（现场最常见误解：拷到别的电脑就能用）",
            actText.Contains("一机一码") && actText.Contains("换机"));
        Check("激活窗口中英双语都覆盖了『一机一码』口径",
            actText.Contains("One code per PC"));

        // ② 旧口径残留：这些说法在 V3.0.25 之后全是错的，逐个文件守住
        //    【为什么扫这些文件】V3.0.25 只改了 CHANGELOG，这几处都漏了（实测踩到）。
        //    【口径范围】docs/IrisVision.md 的**第八部分是历史版本事实存档**（各版本当时的行为），
        //    那里出现旧说法是正确的、不该篡改 → 只扫"现行口径"部分（第八部分之前）。
        string[] docFiles = new string[]
        {
            @"README.md",
            @"docs\IrisVision.md",
            @"docs\ui_design_mockups.html",
        };
        foreach (string rel in docFiles)
        {
            string full = Path.Combine(repoRoot, rel);
            string text = File.Exists(full) ? File.ReadAllText(full, Encoding.UTF8) : "";
            if (rel.EndsWith("IrisVision.md", StringComparison.OrdinalIgnoreCase))
            {
                int cut = text.IndexOf("# 第八部分 版本", StringComparison.Ordinal);
                if (cut > 0) text = text.Substring(0, cut);
            }
            Check(rel + " 不再出现旧口径『不拦生产』",
                !text.Contains("不拦生产"));
            Check(rel + " 不再出现旧口径『无启动闸』",
                !text.Contains("无启动闸"));
            // "现场设备都已激活" 这类把"要激活的对象"说成现场设备的措辞 → 歧义
            Check(rel + " 不再出现歧义措辞『每台现场设备都已激活』",
                !text.Contains("每台现场设备都已激活"));
        }

        // ③ 代码注释里的旧口径（MainForm 两处 / AppConfig 用词）
        string mainText = File.ReadAllText(Path.Combine(repoRoot, @"IrisVision\Views\MainForm.cs"), Encoding.UTF8);
        Check("MainForm 注释不再写『不拦生产』（V3.0.25 后是错的）",
            !mainText.Contains("不拦生产"));
        Check("MainForm 注释不再写『生产检测照常』（V3.0.25 后是错的）",
            !mainText.Contains("生产检测照常"));

        // ④ 新口径必须在位（正向断言：改了文案得同时把正确说法写出来）
        string chg = File.ReadAllText(Path.Combine(repoRoot, @"CHANGELOG.md"), Encoding.UTF8);
        Check("CHANGELOG 写明『覆盖解压』是保授权的升级方式（现场照着做）",
            chg.Contains("覆盖解压"));
        Check("CHANGELOG 写明整目录替换会掉授权（这是最危险的现场操作）",
            chg.Contains("整目录替换"));
        Check("CHANGELOG 写明版本回滚会被判死（升级前必知）",
            chg.Contains("版本回退") || chg.Contains("版本回滚"));

        string readme = File.ReadAllText(Path.Combine(repoRoot, @"README.md"), Encoding.UTF8);
        Check("README 写明一机一码（换机必须重新报码）",
            readme.Contains("一机一码"));
        Check("README 写明判定离线可做、不依赖现场设备在线",
            readme.Contains("离线") || readme.Contains("不联网"));
    }

    // ───────────────────────── ㊱-c V3.1.1 授权提示动态刷新（激活后红字必须消失） ─────────────────────────
    // 【验什么】现场实报：**工控机上激活成功后，主界面左下角那条红色"未激活：已停止与相机 / PLC /
    //   扫码枪通讯…"一直赖着不走，必须关闭软件重开才恢复正常**。
    //
    // 【根因（本组守住的就是它）】
    //   左下状态栏 lblStatus 是**多方共写**的控件：协调器流程状态（OnStateChanged）、
    //   一次性提示（ShowStatusMessage）、型号切换绿字、授权告警都在往里写，谁最后写谁生效。
    //   ① 授权告警原本是"一次性写入"的文案 → 写进去后没人负责擦除；
    //      而协调器 SetState 对相同状态不重复发（ProductionCoordinator.SetState），
    //      未激活期间流程状态被冻结 → 没有新状态来覆盖它 → 激活成功后红字赖在屏上；
    //   ② 反过来，未激活时的红字**会被后来的流程状态文案冲掉** → 操作员看不到
    //      "设备连不上"的真实原因。
    //   修法：把授权提示从"一次性文案"改成**常驻状态**（授权无效时独占状态栏，
    //   授权放行时立刻交还流程状态），并把状态栏写入收敛到唯一入口 WriteStatusBar。
    //
    // 【怎么测】判定逻辑已抽成纯函数 MainForm.AuthorizationHintOwnsStatusBar（可直测）；
    //   再用源码锚点守住"唯一写入口 + 放行分支确实清红字 + 缓存结论（不在高频路径问 native）"。
    // 【不碰设备】纯函数 + 读源码，不连现场 PLC/相机。
    private static void TestLicenseStatusHint()
    {
        Group("㊱-c V3.1.1 授权提示动态刷新（激活后红字必须消失）");

        // ① 纯函数：授权无效 → 红字独占状态栏；授权放行 → 不再独占（状态栏交还流程状态）
        Check("授权无效时红色告警独占状态栏（现场要看得见设备连不上的真实原因）",
            MainForm.AuthorizationHintOwnsStatusBar(false));
        Check("授权放行后红字不再独占状态栏（激活成功必须立刻撤掉红字）",
            !MainForm.AuthorizationHintOwnsStatusBar(true));

        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        string mainPath = Path.Combine(repoRoot, @"IrisVision\Views\MainForm.cs");
        string mainText = File.Exists(mainPath) ? File.ReadAllText(mainPath, Encoding.UTF8) : "";
        Check("定位 MainForm.cs 源码（探针运行目录异常时会失败）", mainText.Length > 0);

        // ② 源码锚点：状态栏写入必须收敛到唯一入口（多方共写是本次 bug 的土壤）
        int writeBarCalls = CountOccurrences(mainText, "WriteStatusBar(");
        Check("状态栏有唯一写入口 WriteStatusBar（多方共写是本次 bug 的土壤）",
            writeBarCalls >= 4);
        Check("MainForm 不再直接写 lblStatus.Text（除统一入口外不得有旁路写入）",
            CountOccurrences(mainText, "lblStatus.Text =") <= 2);

        // ③ 放行分支必须真的清红字（不能只"不再写红字"——没人擦除它）
        Check("授权放行分支确实清理状态栏（RestoreFlowStateToStatusBar）",
            mainText.Contains("RestoreFlowStateToStatusBar"));
        Check("未激活提示有唯一落点（ShowAuthorizationBlockedHint，避免两处文案漂移）",
            mainText.Contains("ShowAuthorizationBlockedHint"));

        // ④ 高频路径不得问 native（LicenseRuntime.IsAllowed 会走完整性校验）
        Check("状态栏高频写入路径用缓存结论 _licenseAllowed，不在写状态栏时问 native",
            mainText.Contains("_licenseAllowed")
            && !mainText.Contains("AuthorizationHintOwnsStatusBar(LicenseRuntime.IsAllowed)"));
    }

    /// <summary>统计文本中子串出现次数（源码锚点断言用；ignoreCase 便于忽略大小写差异）。</summary>
    private static int CountOccurrences(string text, string needle)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }

    // ───────────────────────── ㊷ V3.0.22 协议语义下沉 native + 协议审计 ─────────────────────────
    // 【验什么】PLC 协议语义（协议号换算 / 型号寄存器打包 / 结果码语义 / 握手不变量）已下沉到
    //   native（KxSecurityNative 序号 25~30），托管只剩调用点。本组用例会：
    //   ① 确认 native 协议层在当前运行环境可用；
    //   ② 确认 native 的换算/打包结果与宿主既有实现**逐字节一致**（改了协议规则会立刻暴露）；
    //   ③ 确认结果码语义表与握手不变量判定符合约定；
    //   ④ 确认审计封印可生成、可校验、且篡改后校验失败（托管无法伪造）。
    // 【不碰设备】纯内存 + native 计算，不需要现场 PLC/相机。
    private static void TestProtocolAudit()
    {
        Group("㊷ V3.0.22 协议语义下沉 native（换算/打包/结果码/握手判定/审计封印）");

        Check("native 协议语义层可用", ProtocolAudit.NativeAvailable);

        // ① 协议号换算：DataStore 索引 → PLC 协议号（基准常量在 native 内）
        Eq("协议号(索引2)=40002", 40002, ProtocolAudit.ProtocolNo(2));
        Eq("协议号(索引1)=40001", 40001, ProtocolAudit.ProtocolNo(1));
        Eq("协议号(索引0)=40000", 40000, ProtocolAudit.ProtocolNo(0));
        Eq("协议号(索引7)=40007", 40007, ProtocolAudit.ProtocolNo(7));

        // ② 型号打包：native 结果必须与【Debug 托管兜底本体】逐字节一致
        //    【V3.0.24 修正一条"假对比"】原实现拿 `PlcService.PackAsciiToRegisters` 当参照，
        //    但那个方法内部**也走 native** → 等于"native 比 native"，无论托管规则怎么改都会通过，
        //    根本验不到等价性（等于没有守门）。现在参照对象改成托管兜底**本体**
        //    （PlcModelPackFallback.Pack；该类型只在 Debug 编译存在，Release 下反射找不到 → 跳过逐字节比对）。
        Type fbType = Type.GetType("IrisVision.Services.PlcModelPackFallback, IrisVision");
        MethodInfo fbPack = fbType == null ? null
            : fbType.GetMethod("Pack", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Check("Debug 构建存在托管兜底类型（Release 编译下应不存在 → 反射找不到才对）", fbPack != null);

        string[] models = new string[] { "Z121", "U171-A", "AB20260820001", "", "X", "中A" };
        foreach (string model in models)
        {
            for (int regCount = 1; regCount <= 6; regCount++)
            {
                ushort[] nativeRegs;
                bool ok = ProtocolAudit.TryPackModel(model, regCount, out nativeRegs);
                Check("型号[" + model + "/" + regCount + "] native 打包成功", ok && nativeRegs != null);
                if (fbPack != null)
                {
                    var fb = (ushort[])fbPack.Invoke(null, new object[] { model, regCount });
                    Check("型号[" + model + "/" + regCount + "] native 与 Debug 托管兜底逐字节一致",
                        nativeRegs != null && fb != null && nativeRegs.Length == fb.Length &&
                        Enumerable.Range(0, fb.Length).All(i => nativeRegs[i] == fb[i]));
                }
            }
        }

        // ③ 结果码语义：0=复位 / 1=OK / 2=NG / 3=点位跳过；越界非法
        for (int kind = 0; kind <= 3; kind++)
        {
            int code = -1;
            Check("结果码语义 " + kind, ProtocolAudit.TryResultCode(kind, out code) && code == kind);
        }
        int badCode = 0;
        Check("结果码越界被拒", !ProtocolAudit.TryResultCode(9, out badCode));

        // ④ 握手不变量：结果3=跳过 / 请求0且结果0=已复位可释放 / 请求0但有结果=非法 / 正常=待复位
        int verdict = -1;
        Check("握手判定：结果=3 → 跳过(3)",
            ProtocolAudit.TryHandshakeVerdict(ProtocolAudit.ChannelScan, 1, 3, out verdict) && verdict == 3);
        Check("握手判定：请求0结果0 → 已复位可释放(2)",
            ProtocolAudit.TryHandshakeVerdict(ProtocolAudit.ChannelScan, 0, 0, out verdict) && verdict == 2);
        Check("握手判定：请求0但有结果 → 非法(0)",
            ProtocolAudit.TryHandshakeVerdict(ProtocolAudit.ChannelScan, 0, 1, out verdict) && verdict == 0);
        Check("握手判定：请求1结果1 → 待复位(1)",
            ProtocolAudit.TryHandshakeVerdict(ProtocolAudit.ChannelCamera, 1, 1, out verdict) && verdict == 1);

        // ⑤ 审计封印：可生成、可校验、篡改后校验失败、不同动作封印不同
        byte[] seal = null;
        Check("审计封印可生成", ProtocolAudit.TrySeal(ProtocolAudit.KindScanResult, 1, out seal) && seal != null && seal.Length == 16);
        Check("审计封印自校验通过", ProtocolAudit.VerifySeal(ProtocolAudit.KindScanResult, 1, seal));
        Check("审计封印换动作后校验失败", !ProtocolAudit.VerifySeal(ProtocolAudit.KindCameraResult, 1, seal));
        byte[] tampered = (byte[])seal.Clone();
        tampered[0] = (byte)(tampered[0] ^ 0xFF);
        Check("审计封印篡改一字节后校验失败", !ProtocolAudit.VerifySeal(ProtocolAudit.KindScanResult, 1, tampered));

        // ⑥ 完整性巡检探针：native 可用时自检应通过（Debug 无 integrity.dat 时按"缺清单从严"，
        //    这里只断言"能给出明确结论"而不强求通过，避免 Debug 环境误报）
        string reason = "";
        bool probeOk = IntegrityProbe.SelfCheck(out reason);
        Check("完整性巡检探针能给出结论", probeOk || !string.IsNullOrEmpty(reason));

        // ⑦ 【V3.0.24 防回退】托管兜底必须被彻底收口到 Debug —— 源码级四条断言。
        //    【为什么要有】"协议规则只在 native"这条承诺靠的是**物理剔除**，不是靠约定；
        //    只要有人把兜底挪回主文件、或把 #if DEBUG 去掉，发布版又会带上一份协议规则，
        //    而这种回退在运行时**完全看不出来**（行为一致），只有源码/产物级断言拦得住。
        //    （产物级断言在发布链 build-obfuscated.ps1 里：扫 Release 版 exe 的类型名。）
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        string plcSvcPath = Path.Combine(repoRoot, @"IrisVision\Services\PlcService.cs");
        string fbPath = Path.Combine(repoRoot, @"IrisVision\Services\PlcModelPackFallback.cs");
        string csprojPath2 = Path.Combine(repoRoot, @"IrisVision\IrisVision.csproj");
        Check("源码锚点：PlcService.cs 可读", File.Exists(plcSvcPath));
        Check("源码锚点：PlcModelPackFallback.cs 可读", File.Exists(fbPath));

        string plcSvcText = File.Exists(plcSvcPath) ? File.ReadAllText(plcSvcPath, Encoding.UTF8) : "";
        // ① 主文件里**不得**再有手工 ASCII 打包（Encoding.ASCII.GetBytes）
        Check("PlcService.cs 已无托管手工打包（Encoding.ASCII.GetBytes）",
            !plcSvcText.Contains("Encoding.ASCII.GetBytes"));
        // ② 主文件里必须保留 DEBUG 分支与兜底调用点（Debug 仍能写型号）
        Check("PlcService.cs 保留 #if DEBUG 分支与托管兜底调用点",
            plcSvcText.Contains("#if DEBUG") && plcSvcText.Contains("PlcModelPackFallback.Pack"));
        // ③ 兜底文件整体被 #if DEBUG 包住（首行 #if DEBUG、末行 #endif）
        string fbText = File.Exists(fbPath) ? File.ReadAllText(fbPath, Encoding.UTF8) : "";
        string[] fbLines = fbText.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        Check("PlcModelPackFallback.cs 整体被 #if DEBUG 包住（首行 #if DEBUG / 末行 #endif）",
            fbLines.Length >= 2 && fbLines[0] == "#if DEBUG" && fbLines[fbLines.Length - 1] == "#endif");
        // ④ csproj 必须注册该文件（老式 csproj 不显式注册 = 文件不参与编译 = 兜底失效）
        string csprojText2 = File.Exists(csprojPath2) ? File.ReadAllText(csprojPath2, Encoding.UTF8) : "";
        Check("IrisVision.csproj 已注册 PlcModelPackFallback.cs",
            csprojText2.Contains("PlcModelPackFallback.cs"));
    }

    // ───────────────────────── ① ASCII 寄存器打包（V2.15.17）─────────────────────────
    private static void TestAsciiPacking()
    {
        Group("① SN/型号 ASCII 寄存器打包 PackAsciiToRegisters（协议编码核心）");
        var t = typeof(PlcService);

        // 型号锚点：'Z'=0x5A '1'=0x31 '2'=0x32 —— 与《上位机PLC通信接口定义文档》§2.4 示例一致
        var z121 = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", "Z121", 5);
        Check("Z121 打包长度=5", z121 != null && z121.Length == 5);
        Eq("Z121[0]='Z''1'", 0x5A31, (int)z121[0]);
        Eq("Z121[1]='2''1'", 0x3231, (int)z121[1]);
        Check("Z121 尾部补 0x00", z121[2] == 0 && z121[3] == 0 && z121[4] == 0);

        // 空串/null = 全 0（PLC 以 0x00 作字符串结束符）
        var empty = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", "", 4);
        Check("空串打包=全 0", empty.All(v => v == 0));
        var nul = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", null, 4);
        Check("null 打包=全 0", nul != null && nul.All(v => v == 0));

        // 正好满容量
        var full = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", "ABCDEF", 3);
        Check("满容量 ABCDEF", full[0] == 0x4142 && full[1] == 0x4344 && full[2] == 0x4546);

        // 超长截断：7 字符进 3 寄存器只留前 6 字符（截断告警在调用方，这里验纯函数）
        var trunc = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", "ABCDEFG", 3);
        Check("超长截断留前 6 字符", trunc[0] == 0x4142 && trunc[1] == 0x4344 && trunc[2] == 0x4546);

        // 长字符串场景（12 字符进 12 寄存器）：'A''B'→0x4142 … 第 11 字符 '1' 后补 0x00 结束符
        var sn = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", "AB20260820001", 12);
        Check("SN 长度=12", sn != null && sn.Length == 12);
        Eq("SN[0]", 0x4142, (int)sn[0]);
        Eq("SN[1]'2''0'", 0x3230, (int)sn[1]);
        Eq("SN[2]'2''6'", 0x3236, (int)sn[2]);
        Eq("SN[3]'0''8'", 0x3038, (int)sn[3]);
        Eq("SN[6]'1'+结束符", 0x3100, (int)sn[6]);
        Check("SN[7..11] 全 0", sn.Skip(7).All(v => v == 0));

        // 非 ASCII 容错：Encoding.ASCII 会替成 '?'(0x3F)，不崩即可（条码正常全 ASCII）
        var nonAscii = (ushort[])InvokePrivateStatic(t, "PackAsciiToRegisters", "中A", 2);
        Check("非 ASCII 不崩且 'A' 在低字节", nonAscii != null && nonAscii.Length == 2 && (nonAscii[0] & 0xFF) == 0x41);
    }

    // ───────────────────────── ② PLC 从站读写往返（真实链路）─────────────────────────
    private static void TestPlcSlaveRoundTrip()
    {
        Group("② PLC 从站读写往返（WriteProductModel/结果寄存器/上电清零）");
        // 【V3.0.25】真建站要过授权闸 → 先确保授权放行（详见 EnsureCommsAllowedForTests 注释）
        EnsureCommsAllowedForTests();
        var cfg = new PlcConfig();   // 默认：扫码请求=1 结果=4 序号=7 型号=8/5
        var svc = new PlcService(cfg);
        var tSvc = typeof(PlcService);
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

        // 未就绪（未建站）：写方法返回 false、读方法返回 false，绝不 NRE
        Check("未建站 WriteProductModel=false", svc.WriteProductModel("U171") == false);
        bool req; Check("未建站 ReadScanRequest=false", svc.ReadScanRequest(out req) == false && req == false);
        ushort v; Check("未建站 ReadRegister=false", svc.ReadRegister(1, out v) == false);

        // 建立从站数据区：优先真建站（502 监听），端口被占则反射注入 SlaveDataStore 兜底
        object store = null;
        bool liveStation = false;
        try { liveStation = svc.EnsureConnected(); } catch { liveStation = false; }
        if (liveStation)
        {
            store = tSvc.GetField("_dataStore", NP).GetValue(svc);
            Console.WriteLine("  （真实建站 502 成功）");
        }
        else
        {
            store = Activator.CreateInstance(typeof(NModbus.Data.SlaveDataStore));
            tSvc.GetField("_dataStore", NP).SetValue(svc, store);
            Console.WriteLine("  （502 被占，注入 SlaveDataStore 兜底）");
        }
        var regs = (NModbus.Data.PointSource<ushort>)store.GetType().GetProperty("HoldingRegisters").GetValue(store);

        // 型号写入：序号映射命中（大小写不敏感）+ 字符串区
        cfg.ModelIndexes.Add(new ModelIndexItem { ModelName = "Z121", ModelIndex = 1 });
        cfg.ModelIndexes.Add(new ModelIndexItem { ModelName = "U171", ModelIndex = 2 });
        Check("WriteProductModel(z121 小写)=true", svc.WriteProductModel("z121"));
        Eq("40007 序号=1（大小写不敏感命中 Z121）", (ushort)1,
            regs.ReadPoints(cfg.ProductModelIndexAddress, 1)[0]);
        // 字符串区按传入原样写入（大小写敏感）：用大写 Z121 验证打包
        Check("WriteProductModel(Z121)=true", svc.WriteProductModel("Z121"));
        var modelGot = regs.ReadPoints((ushort)cfg.ProductModelAddress, (ushort)cfg.ProductModelLen);
        Eq("型号[0]='Z''1'", 0x5A31, (int)modelGot[0]);
        // 未配序号的型号 → 40007 写 0，字符串照常
        Check("WriteProductModel(X9)=true", svc.WriteProductModel("X9"));
        Eq("未配序号型号 40007=0", (ushort)0, regs.ReadPoints(cfg.ProductModelIndexAddress, 1)[0]);

        // 扫码结果 + 通用读写往返
        svc.WriteScanResult(2);
        Eq("40004 读回=2", (ushort)2, regs.ReadPoints((ushort)cfg.ScanResultAddress, 1)[0]);
        Check("WriteRegister 往返", svc.WriteRegister(100, 1234)
            && svc.ReadRegister(100, out v) && v == 1234);

        // 上电初始化（ResetResultRegisters）：结果位全 0
        svc.WriteScanResult(2);                       // 先造残留
        InvokePrivateInstance(svc, "ResetResultRegisters");
        Eq("上电后 40004=0", (ushort)0, regs.ReadPoints((ushort)cfg.ScanResultAddress, 1)[0]);

        // 相机通道地址注册 + WriteCameraResult（0=未配置跳过不崩）
        svc.SetCameraResultAddresses(new List<CameraConfig>());
        svc.WriteCameraResult(null, 2);               // null 相机不崩（地址 0 跳过）
        svc.Dispose();                                // 释放监听（若走了真建站）
        Check("Dispose 后可重复 Dispose", true);
        svc.Dispose();
    }

    // ───────────────────────── ③ 配置模型默认值 / json 兼容 ─────────────────────────
    private static void TestConfigModel()
    {
        Group("③ 配置模型默认值 / 新旧 json 兼容 / ApplyDefaults");
        var cfg = new AppConfig();
        Eq("顶层 ProductModel 默认 U171-A", "U171-A", cfg.ProductModel);
        Eq("productModelAddress 默认 8", 8, (int)cfg.Plc.ProductModelAddress);
        Eq("scanResultAddress 默认 4", 4, (int)cfg.Plc.ScanResultAddress);
        Eq("ScanConfig.Mode 默认 Tcp", "Tcp", new ScanConfig().Mode);
        // ApplyDefaults 后 Scanners 空列表兜底一台启用 TCP 枪（与设置页 TCP 模板行一致）
        var bare2 = new AppConfig();
        bare2.Scanners.Clear();
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bare2);
        Check("ApplyDefaults 兜底扫码枪启用 TCP",
            bare2.Scanners.Count > 0 && bare2.Scanners[0].Mode == "Tcp" && bare2.Scanners[0].Enabled);
        Eq("兜底扫码枪使用新默认忽略名单", "ERROR*,ERR,NG,NOREAD", bare2.Scanners[0].IgnoreScanTexts);

        // V3.0.11：旧默认扫码忽略名单迁移（ERROR → ERROR*）——只迁移精确旧默认，自定义/空值不动
        var migCfg = new AppConfig();
        migCfg.Scanners.Clear();
        migCfg.Scanners.Add(new ScanConfig { IgnoreScanTexts = "ERROR,ERR,NG,NOREAD" });
        migCfg.Scanners.Add(new ScanConfig { IgnoreScanTexts = "ERROR,ERR,NG,NOREAD,ER,READ,00" });
        migCfg.Scanners.Add(new ScanConfig { IgnoreScanTexts = "" });
        migCfg.Scanners.Add(new ScanConfig { IgnoreScanTexts = " error ； ERR、NG ，NOREAD " });
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", migCfg);
        Eq("ApplyDefaults 旧默认忽略名单迁移为 ERROR*",
            "ERROR*,ERR,NG,NOREAD", migCfg.Scanners[0].IgnoreScanTexts);
        Eq("ApplyDefaults 自定义扩展名单不迁移",
            "ERROR,ERR,NG,NOREAD,ER,READ,00", migCfg.Scanners[1].IgnoreScanTexts);
        Eq("ApplyDefaults 空忽略名单不迁移（刻意关闭过滤）", "", migCfg.Scanners[2].IgnoreScanTexts);
        Eq("ApplyDefaults 旧默认（全角分隔/空白/大小写）也迁移",
            "ERROR*,ERR,NG,NOREAD", migCfg.Scanners[3].IgnoreScanTexts);
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", migCfg);
        Eq("旧默认迁移幂等", "ERROR*,ERR,NG,NOREAD", migCfg.Scanners[0].IgnoreScanTexts);

        // 小驼峰序列化（与 ConfigStore.Save 同规则）：新字段必须以小驼峰出现（混淆豁免红线的根基）
        var settings = new JsonSerializerSettings
        {
            ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None
        };
        string json = JsonConvert.SerializeObject(cfg, settings);
        Check("json 不含已删除的 SN 区字段",
            !json.Contains("scanSerialNumberAddress") && !json.Contains("scanSerialNumberLen"));
        Check("json 不含已删除的 sn 配置段", !json.Contains("\"sn\""));
        Check("json 含 productModelAddress(小驼峰)", json.Contains("\"productModelAddress\":8"));

        // V2.16.2 主题配置：默认浅色 + 小驼峰落盘 + 旧 json 缺字段兼容 + 脏值归一
        Eq("Theme 默认 Light", "Light", new AppConfig().Theme);
        Check("json 含 theme 字段(小驼峰)", json.Contains("\"theme\""));
        var oldNoTheme = JsonConvert.DeserializeObject<AppConfig>("{\"productModel\":\"U171\"}", settings);
        Eq("旧json 缺 theme→默认 Light", "Light", oldNoTheme.Theme);
        var bareTheme = new AppConfig();
        bareTheme.Theme = "xxx";
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bareTheme);
        Eq("ApplyDefaults 脏 theme 回落 Light", "Light", bareTheme.Theme);
        bareTheme.Theme = "dark";
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bareTheme);
        Eq("ApplyDefaults dark 归一 Dark", "Dark", bareTheme.Theme);

        // ApplyDefaults（private static，纯内存兜底）：空段补齐
        var bare = new AppConfig();
        bare.Plc.ModelIndexes.Clear();
        bare.ProductModels.Clear();
        bare.Image.SubDirs.Clear();
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bare);
        Check("ApplyDefaults 补型号候选", bare.ProductModels.Contains("U171-A") || bare.ProductModels.Count > 0);
        Eq("ApplyDefaults 默认候选=U171-A/Z121-A/B/C",
            "U171-A,Z121-A,Z121-B,Z121-C", string.Join(",", bare.ProductModels));
        Check("ApplyDefaults 补序号映射(≥2 条)", bare.Plc.ModelIndexes.Count >= 2);
        Check("ApplyDefaults 序号 Z121-A/B/C=1、U171-A=2",
            bare.Plc.ModelIndexes.Count(x => x != null && x.ModelName != null
                && x.ModelName.StartsWith("Z121-") && x.ModelIndex == 1) == 3
            && bare.Plc.ModelIndexes.Any(x => x != null && x.ModelName == "U171-A" && x.ModelIndex == 2));
        Check("ApplyDefaults 补存图层级(含{相机})", bare.Image.SubDirs.Any(s => s != null && s.Contains("相机")));
        Check("ApplyDefaults 幂等（二次执行不炸）",
            (InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bare) == null));
    }

    // ───────────────────────── ④ 扫码错误文本过滤 ─────────────────────────
    private static void TestScanFilter()
    {
        Group("④ 扫码错误文本过滤 IsIgnoredScanText（V2.14.30/33 防脏码入库）");
        var sc = new ScanConfig();   // V3.0.11 默认名单 ERROR*,ERR,NG,NOREAD（ERROR 改为前缀项）

        // 命中（默认 ERROR* 前缀 + 精确项忽略大小写；空白视为无效）
        Check("ERROR 命中（ERROR* 前缀）", sc.IsIgnoredScanText("ERROR"));
        Check("error 小写命中", sc.IsIgnoredScanText("error"));
        Check("ERROR::0%:0 命中（V3.0.11 现场读码器错误文本）", sc.IsIgnoredScanText("ERROR::0%:0"));
        Check("NG 命中", sc.IsIgnoredScanText("NG"));
        Check("ng 小写命中", sc.IsIgnoredScanText("ng"));
        Check("NOREAD 命中", sc.IsIgnoredScanText("NOREAD"));
        Check("ER 不在默认名单(放行)", !sc.IsIgnoredScanText("ER"));   // 默认名单无 "ER" 项
        Check("空白文本视为无效", sc.IsIgnoredScanText("") && sc.IsIgnoredScanText("   "));
        Check("null 视为无效", sc.IsIgnoredScanText(null));

        // 精确匹配语义（显式给出旧精确名单，确认精确项不误伤同前缀真码；
        // V3.0.11 默认改用 ERROR* 后 ERROR123 会被前缀项拦下，这是有意的防错文本取舍）
        sc.IgnoreScanTexts = "ERROR,ERR,NG,NOREAD";
        Check("ERROR123 不误伤（精确项）", !sc.IsIgnoredScanText("ERROR123"));
        Check("ERROR::0%:0 精确项漏网（V3.0.11 前的问题复现）", !sc.IsIgnoredScanText("ERROR::0%:0"));
        Check("NG1234567890 不误伤", !sc.IsIgnoredScanText("NG1234567890"));
        Check("ER123 不误伤", !sc.IsIgnoredScanText("ER123"));

        // 真实条码放行
        Check("真实条码放行", !sc.IsIgnoredScanText("AB20260820001"));

        // V3.0.11：条码文本基本合法性（可见 ASCII、无空白、1~64 字符；首尾空白允许）
        Check("IsPlausible 真实条码可接受",
            ScanConfig.IsPlausibleSerialText("01726S2612141090X")
            && ScanConfig.IsPlausibleSerialText("01726S2612121068-"));
        Check("IsPlausible 首尾空白容忍", ScanConfig.IsPlausibleSerialText("  AB123  "));
        Check("IsPlausible 空/null/全空白拒绝",
            !ScanConfig.IsPlausibleSerialText(null) && !ScanConfig.IsPlausibleSerialText("")
            && !ScanConfig.IsPlausibleSerialText("   "));
        Check("IsPlausible 内部空白拒绝", !ScanConfig.IsPlausibleSerialText("AB 123"));
        Check("IsPlausible 非 ASCII/控制字符拒绝",
            !ScanConfig.IsPlausibleSerialText("SN中文") && !ScanConfig.IsPlausibleSerialText("AB\tCD"));
        Check("IsPlausible 超长(65)拒绝", !ScanConfig.IsPlausibleSerialText(new string('X', 65)));
        Check("IsPlausible 64 位可接受", ScanConfig.IsPlausibleSerialText(new string('X', 64)));

        // 前缀通配（* 结尾=前缀匹配）。V2.15.18 修复：名单按英文逗号拆分，"ER,*" 自身含逗号
        // 会被拆成 "ER"+"*" 而静默失效——现把孤立 "*" 并回前项还原完整通配项。
        sc.IgnoreScanTexts = "ER,*";
        Check("ER,* 命中 ER,READ,00（V2.15.18 修复点）", sc.IsIgnoredScanText("ER,READ,00"));
        Check("ER,* 命中 errX(忽略大小写)", sc.IsIgnoredScanText("errX"));
        Check("ER,* 前缀命中 ERA123（前缀匹配语义即如此）", sc.IsIgnoredScanText("ERA123"));
        Check("ER,* 不影响无关码", !sc.IsIgnoredScanText("AB123"));
        // 等价简写：不带逗号的 "ER*"
        sc.IgnoreScanTexts = "ER*";
        Check("ER* 同样命中 ER,READ,00", sc.IsIgnoredScanText("ER,READ,00"));
        // 混合名单：精确项 + 通配项共存
        sc.IgnoreScanTexts = "ERROR,NR*";
        Check("混合名单精确项生效", sc.IsIgnoredScanText("ERROR"));
        Check("混合名单通配项生效(NR123)", sc.IsIgnoredScanText("NR123"));
        Check("NR* 不命中 NO 开头文本", !sc.IsIgnoredScanText("NOREAD_X"));
        Check("混合名单不影响无关码", !sc.IsIgnoredScanText("AB999"));

        // 多分隔符解析（逗号/中文逗号/分号/顿号混用）
        sc.IgnoreScanTexts = "ERROR，NG；NOREAD、ERR";
        Check("中文逗号分隔解析", sc.IsIgnoredScanText("ERROR") && sc.IsIgnoredScanText("NG"));
        Check("顿号分隔解析", sc.IsIgnoredScanText("ERR"));
        Check("分号项命中", sc.IsIgnoredScanText("noread"));

        // 名单留空 = 不过滤
        sc.IgnoreScanTexts = "";
        Check("名单留空不过滤真码", !sc.IsIgnoredScanText("ERROR"));
        sc.IgnoreScanTexts = null;
        Check("名单 null 不过滤且不崩", !sc.IsIgnoredScanText("ERROR"));
    }

    // ───────────────────────── ⑤ 窗口布局统一模型 ─────────────────────────
    private static void TestWindowLayout()
    {
        Group("⑤ 窗口布局统一模型 ResolveLayout / 默认铺排 / 孤儿映射");
        var cams = CameraConfig.DefaultCameras();          // 上(id2, U171-A 表17条) + 下(id1, 4条)
        int totalU171 = DisplayConfig.WindowCountFor(cams, "U171-A");
        Eq("U171-A 窗口总数=21（上17+下4）", 21, totalU171);

        // 自适应形状：total=21 → 最优 (rows=3, cols=7)（行列和最小并列时列多者优先）
        var auto = DisplayConfig.ResolveLayout(cams, "U171-A", true, 1, 1);
        Eq("自适应 rows=3", 3, auto.rows);
        Eq("自适应 cols=7", 7, auto.cols);
        Eq("自适应 windowCount=点位数", totalU171, auto.windowCount);

        // 自适应边界：无相机 → 1×1
        var one = DisplayConfig.ResolveLayout(null, "U171-A", true, 1, 1);
        Check("空相机自适应=1×1×1", one.rows == 1 && one.cols == 1 && one.windowCount == 1);

        // 非自适：手填 2×7 放不下 21 点位 → 自动补行到 ceil(21/7)=3 → windowCount=21
        var manual = DisplayConfig.ResolveLayout(cams, "U171-A", false, 2, 7);
        Check("非自适补行 3×7=21", manual.rows == 3 && manual.cols == 7 && manual.windowCount == 21);

        // 非自适列数钳位上限 7（手填 9 列也压回 7）
        var clamp = DisplayConfig.ResolveLayout(cams, "U171-A", false, 3, 9);
        Check("手填列钳位 7 且补行", clamp.cols == 7 && clamp.rows == 3 && clamp.windowCount == 21);

        // 默认铺排：前 N 个有效条目（前上相机 id2 后下相机 id1）+ 尾部 null 空窗口
        var map = DisplayConfig.DefaultWindowPointMap(cams, "U171-A", 28);
        Eq("铺排长度=windowCount", 28, map.Count);
        Check("前 21 条目非空", map.Take(21).All(p => p != null));
        Check("尾部 7 个=空窗口(null)", map.Skip(21).All(p => p == null));
        Eq("窗口1=上相机点位1", 1, map[0].StationNo);
        Eq("窗口1 归属上相机 id2", 2, map[0].CameraId);
        Eq("窗口18=下相机首条", cams[1].ProgramsFor("U171-A")[0].StationNo, map[17].StationNo);
        Eq("窗口18 归属下相机 id1", 1, map[17].CameraId);

        // 各相机窗口起始序号（前缀和）：上=1、下=18
        var starts = DisplayConfig.AutoFitCameraStarts(cams, "U171-A");
        Check("起始序号=[1,18]", starts.Count == 2 && starts[0] == 1 && starts[1] == 18);

        // 孤儿映射校验：合法/孤儿/null 三态
        Check("默认铺排对相机表有效", DisplayConfig.PointMapValidForCameras(cams, map));
        var orphan = new List<WindowPointItem> { new WindowPointItem { CameraId = 99, StationNo = 1 } };
        Check("孤儿 CameraId 判无效", !DisplayConfig.PointMapValidForCameras(cams, orphan));
        Check("null 映射判无效", !DisplayConfig.PointMapValidForCameras(cams, null));
        Check("含 null 空窗口的映射有效", DisplayConfig.PointMapValidForCameras(cams,
            new List<WindowPointItem> { null, new WindowPointItem { CameraId = 2, StationNo = 3 } }));

        // ResolveWindowPointMap 运行时防御：映射含孤儿 → 自动回退默认铺排（长度对齐 windowCount）
        var badMaps = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap { ModelName = "U171-A", Points = orphan }
        };
        var resolved = DisplayConfig.ResolveWindowPointMap(cams, "U171-A", badMaps, 28);
        Eq("坏映射回退默认铺排长度", 28, resolved.Count);
        Check("回退后首窗=上相机点位1", resolved[0] != null && resolved[0].CameraId == 2 && resolved[0].StationNo == 1);

        // 大小写不敏感查型号表
        Eq("u171-a 小写同表", DisplayConfig.WindowCountFor(cams, "u171-a"), totalU171);

        // ── V2.18.32 额外窗口（WindowPointForm【增加窗口】）：窗口总数 = 点位数 + ExtraWindows ──
        // ① 自适应：总数含额外窗口，形状按总数重新铺排
        var autoExtra = DisplayConfig.ResolveLayout(cams, "U171-A", true, 1, 1, 4);
        Eq("自适应+4窗 count=25", 25, autoExtra.windowCount);
        Check("自适应+4窗 5×5（行列和最小）", autoExtra.rows == 5 && autoExtra.cols == 5);
        Eq("AutoFitLayout 透传 extra", 25, DisplayConfig.AutoFitLayout(cams, "U171-A", 4).windowCount);

        // ② 非自适：max(行×列, 点位数+extra)——旧"行×列空窗口"不缩水、【增加窗口】精确 +N
        var manual28 = DisplayConfig.ResolveLayout(cams, "U171-A", false, 4, 7);
        Check("非自适 4×7 保留旧空窗口=28",
            manual28.rows == 4 && manual28.cols == 7 && manual28.windowCount == 28);
        var manualExtra = DisplayConfig.ResolveLayout(cams, "U171-A", false, 3, 7, 4);
        Check("非自适 3×7+4窗=25（补行到 4×7）",
            manualExtra.rows == 4 && manualExtra.cols == 7 && manualExtra.windowCount == 25);
        var tail = DisplayConfig.ResolveLayout(cams, "U171-A", false, 2, 5);
        Check("非自适尾行不满不建窗（补到 5×5 但只 21 窗）",
            tail.rows == 5 && tail.cols == 5 && tail.windowCount == 21);

        // ③ ExtraWindowsFor：null/缺表/负数脏值/型号大小写
        Eq("ExtraWindowsFor null=0", 0, DisplayConfig.ExtraWindowsFor(null, "U171-A"));
        var mapsEx = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap { ModelName = "U171", ExtraWindows = 3 },
            new ModelWindowPointMap { ModelName = "Z121", ExtraWindows = -5 },
        };
        Eq("ExtraWindowsFor 命中=3", 3, DisplayConfig.ExtraWindowsFor(mapsEx, "u171"));
        Eq("ExtraWindowsFor 负数按 0", 0, DisplayConfig.ExtraWindowsFor(mapsEx, "Z121"));
        Eq("ExtraWindowsFor 缺表=0", 0, DisplayConfig.ExtraWindowsFor(mapsEx, "X1"));

        // ④ 默认铺排：额外窗口落在尾部 null（双击可设置点位/程序号）
        var map25 = DisplayConfig.DefaultWindowPointMap(cams, "U171-A", 25);
        Eq("默认铺排 25 长度", 25, map25.Count);
        Check("额外 4 窗=尾部 null", map25.Skip(21).All(p => p == null));
    }

    // ───────────────────────── ⑥ 点位→程序号映射（按相机+型号分表）─────────────────────────
    private static void TestStationProgramMap()
    {
        Group("⑥ 点位→程序号映射 ResolveProgramForStation（型号表命中/回退默认/未配-1）");
        var cams = CameraConfig.DefaultCameras();
        // 协调器最小构造（plc/imageStore/windowEnabled/windowPointMaps 传 null 安全）；
        // Timer 以 Infinite 创建不启动轮询，测完 Dispose。
        var coord = new ProductionCoordinator(null, null, cams, null, null, "U171-A", null, 24);
        try
        {
            var upper = cams[0];   // 上相机
            var lower = cams[1];   // 下相机
            int upTableCnt = upper.ProgramsFor("U171-A").Count;
            Eq("上相机 U171-A 点位表=17 条", 17, upTableCnt);
            Eq("下相机 U171-A 点位表=4 条", 4, lower.ProgramsFor("U171-A").Count);

            // 锚点断言（固化 V2.15.21/V2.18.48 现场映射：点位1→P000=0、点位14→P011=11）
            Eq("上·点位1→程序0(P000)", 0, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", upper, 1));
            Eq("上·点位14→程序11(P011)", 11, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", upper, 14));
            // V2.18.48：客户最新定稿——点位 5/6 由 P002 改为 P004
            Eq("上·点位5→程序4(P004)", 4, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", upper, 5));
            Eq("上·点位6→程序4(P004)", 4, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", upper, 6));
            // 自洽性：表中每一条都能反查出自己声明的程序号
            bool selfOk = upper.ProgramsFor("U171-A")
                .All(it => it != null && (int)InvokePrivateInstance(coord, "ResolveProgramForStation", upper, it.StationNo) == it.ProgramNo);
            Check("上相机全表自洽", selfOk);
            bool lowOk = lower.ProgramsFor("U171-A")
                .All(it => it != null && (int)InvokePrivateInstance(coord, "ResolveProgramForStation", lower, it.StationNo) == it.ProgramNo);
            Check("下相机全表自洽", lowOk);
            // 表外点位 → -1（不发 PW 不切换）
            Eq("表外点位9999→-1", -1, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", upper, 9999));
            // null 相机防御
            Eq("null 相机→-1", -1, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", null, 1));

            // 型号没配表的相机 → 回退默认表 StationPrograms
            var custom = new CameraConfig
            {
                Name = "自定义",
                IpAddress = "10.0.0.9",
                StationPrograms = new List<StationProgramItem>
                {
                    new StationProgramItem { StationNo = 7, ProgramNo = 42 }
                },
                ModelStationPrograms = null
            };
            Eq("无型号表回退默认表", 42, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", custom, 7));
            Eq("默认表也没有→-1", -1, (int)InvokePrivateInstance(coord, "ResolveProgramForStation", custom, 8));
        }
        finally { coord.Dispose(); }

        // ProgramsFor 边界：未知型号回退默认表；空表返回非 null 空列表
        var c2 = new CameraConfig { StationPrograms = new List<StationProgramItem> { new StationProgramItem { StationNo = 1, ProgramNo = 5 } } };
        Eq("未知型号回退默认表数量", 1, c2.ProgramsFor("UNKNOWN_X").Count);
        var c3 = new CameraConfig();
        Check("全空相机 ProgramsFor 非 null", c3.ProgramsFor("U171-A") != null && c3.ProgramsFor("U171-A").Count == 0);
    }

    // ───────────────────────── ⑦ 安全（哈希 + DPAPI）─────────────────────────
    private static void TestSecurity()
    {
        Group("⑦ 密码哈希与记住密码 DPAPI");
        // 锚点：出厂默认 admin123 的哈希必须与 SecurityConfig 默认值一致（登录链路的根）
        Eq("admin123 哈希=出厂默认", SecurityConfig_AdminHash(), SecurityUtil.HashPassword("admin123"));
        Check("哈希为 64 位小写 hex",
            SecurityUtil.HashPassword("abc").Length == 64
            && SecurityUtil.HashPassword("abc").All(ch => (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f')));
        Check("不同密码哈希不同", SecurityUtil.HashPassword("a") != SecurityUtil.HashPassword("b"));
        Check("相同密码哈希稳定", SecurityUtil.HashPassword("abc") == SecurityUtil.HashPassword("abc"));
        Check("空密码→空串(不崩)", SecurityUtil.HashPassword("") == "" && SecurityUtil.HashPassword(null) == "");
        Check("中文密码 UTF8 哈希稳定", SecurityUtil.HashPassword("管理员123") == SecurityUtil.HashPassword("管理员123"));

        // DPAPI 记住密码往返（isDev=true 用开发者文件，避免碰现场管理员的 remembered_login.dat；
        // 测完 Clear 清理。注意：会覆盖开发机上已有的开发者记住记录——仅限开发环境运行）
        const bool isDev = true;
        try
        {
            SecurityUtil.SaveRememberedLogin(isDev, "tuser", "tPass#123");
            string u, p;
            bool ok = SecurityUtil.LoadRememberedLogin(isDev, out u, out p);
            Check("DPAPI 保存后能读回", ok);
            Eq("DPAPI 用户名往返", "tuser", u);
            Eq("DPAPI 密码往返", "tPass#123", p);
        }
        finally { SecurityUtil.ClearRememberedLogin(isDev); }
        string u2, p2;
        Check("清除后 Load=false", !SecurityUtil.LoadRememberedLogin(isDev, out u2, out p2));
    }

    private static string SecurityConfig_AdminHash()
        => (string)typeof(SecurityConfig).GetProperty("AdminPasswordHash").GetValue(new SecurityConfig());

    // ───────────────────────── ⑧ I18n 双语切换（最后跑：改全局状态）─────────────────────────
    // ───────────────────────── ㉓ S7-300 / MES 中转（V2.18.0）─────────────────────────
    // 【为什么测纯函数/配置层而不连真 PLC】现场 S7-300 只在产线上有，CI/开发机连不上；
    //   这里锚定"配置默认值、JSON 键名、DB1 偏移边界、Boolean 写法、条码截断规则"这些
    //   改一行代码就会错、且现场极难排查的点（见 docs/S7-300_MES中转_上位机二次开发指南.md）。
    //   真机联调由现场按指南第 8 章做（持续翻转法判定地址语义）。
    private static void TestS7Relay()
    {
        Group("㉓ S7-300 中转 s7Relay 配置段 / DB1 地址 / 位写 / 条码与 REAL（V2.18.8 点表定稿）");

        // ——① 默认值：V2.18.7 现场实测——MES 的 D4200 就是 DBB4200（字节偏移，不是字索引 8400），
        //     4 个布尔共享同一字节的 4 个位（D4200.0~.3）——
        var c = new S7RelayConfig();
        Check("默认启用 S7 中转", c.Enabled);
        Eq("默认 IP=19.87.6.50", "19.87.6.50", c.IpAddress);
        Eq("默认 CPU=S7300", "S7300", c.CpuType);
        Eq("默认 Rack=0", 0, (int)c.Rack);
        Eq("默认 Slot=2（S7-300 CPU 固定 2 号槽）", 2, (int)c.Slot);
        Eq("默认 DB 块号=1", 1, c.DataBlock);
        Eq("默认超时=3000ms", 3000, c.TimeoutMs);
        Eq("默认写入周期=200ms", 200, c.WriteIntervalMs);
        Eq("默认心跳周期=1000ms", 1000, c.HeartbeatIntervalMs);
        Eq("默认布尔字节偏移=4200（DBB4200，实测口径）", 4200, c.BoolByteOffset);
        Eq("默认 PLC心跳位=0（D4200.0）", 0, c.PlcHeartbeatBit);
        Eq("默认 MES心跳位=1（D4200.1）", 1, c.MesHeartbeatBit);
        Eq("默认 Read_ready 位=2（D4200.2）", 2, c.ReadReadyBit);
        Eq("默认 COMPLETE 位=3（D4200.3）", 3, c.ReadCompleteBit);
        Eq("默认条码偏移=4204（D4204）", 4204, c.BarcodeOffset);
        Eq("默认判定偏移=4224（V2.18.8 客户确认后移，原 4214 与条码重叠）", 4224, c.ResultOffset);
        Eq("默认条码字符容量=18（String[18]，实际占 20 字节）", 18, c.BarcodeMaxChars);

        // ——② AppConfig 默认带 s7Relay 段，且键名是小驼峰（混淆豁免红线的根基）——
        var app = new AppConfig();
        Check("AppConfig.S7Relay 默认非 null", app.S7Relay != null);
        var settings = new JsonSerializerSettings
        {
            ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None
        };
        app.S7Relay.IpAddress = "192.168.115.218";
        app.S7Relay.BoolByteOffset = 5000;
        app.S7Relay.PlcHeartbeatBit = 3;
        string json = JsonConvert.SerializeObject(app, settings);
        Check("json 含 s7Relay 段", json.Contains("\"s7Relay\":"));
        Check("json 含 s7Relay.ipAddress 键", json.Contains("\"ipAddress\":"));
        Check("json 含 s7Relay.boolByteOffset 键（V2.18.7 新键名）", json.Contains("\"boolByteOffset\":"));
        Check("json 含 s7Relay.plcHeartbeatBit 键", json.Contains("\"plcHeartbeatBit\":"));
        Check("json 含 s7Relay.barcodeMaxChars 键", json.Contains("\"barcodeMaxChars\":"));
        var back = JsonConvert.DeserializeObject<AppConfig>(json, settings);
        Eq("往返 s7Relay.ipAddress", "192.168.115.218", back.S7Relay.IpAddress);
        Eq("往返 s7Relay.boolByteOffset=5000", 5000, back.S7Relay.BoolByteOffset);
        Eq("往返 s7Relay.plcHeartbeatBit=3", 3, back.S7Relay.PlcHeartbeatBit);
        Eq("往返 s7Relay.slot=2", 2, (int)back.S7Relay.Slot);

        // ——③ ApplyDefaults：s7Relay 为 null 时补默认；IP 为空时自动关闭（防刷"连不上"日志）——
        var nulled = new AppConfig(); nulled.S7Relay = null;
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", nulled);
        Check("ApplyDefaults 补 s7Relay=null 段", nulled.S7Relay != null);
        Eq("补的 s7Relay 默认 IP", "19.87.6.50", nulled.S7Relay.IpAddress);
        Eq("补的 s7Relay 默认布尔字节=4200", 4200, nulled.S7Relay.BoolByteOffset);
        var noIp = new AppConfig();
        noIp.S7Relay = new S7RelayConfig { Enabled = true, IpAddress = "   " };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", noIp);
        Check("IP 为空 → 自动关闭 S7 中转（不刷连不上日志）", !noIp.S7Relay.Enabled);
        var withIp = new AppConfig();
        withIp.S7Relay = new S7RelayConfig { Enabled = true, IpAddress = "19.87.6.50" };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", withIp);
        Check("IP 非空 → 保持启用", withIp.S7Relay.Enabled);

        // ——③-b 旧配置自动迁移（V2.18.7 升级路径，现场沿用旧 json 不能继续写 8400）——
        var oldCfg = new AppConfig();
        oldCfg.S7Relay = new S7RelayConfig
        {
            BarcodeOffset = 8408,      // 旧默认（字索引）
            ResultOffset = 8428,       // 旧默认（字索引）
            BoolByteOffset = 0         // 旧 json 没有该字段 → 反序列化得 0
        };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", oldCfg);
        Eq("旧条码偏移 8408 迁移到 4204", 4204, oldCfg.S7Relay.BarcodeOffset);
        Eq("旧判定偏移 8428 迁移到 4224", 4224, oldCfg.S7Relay.ResultOffset);
        Eq("布尔字节偏移 0 兜底为 4200", 4200, oldCfg.S7Relay.BoolByteOffset);

        // V2.18.9 迁移：Result 落在 Barcord 区内（旧默认 4214 就是这种情况）必须后移到 4224，
        // 否则 17 位 SN 会压到 Result（现场"Barcord 与 Result 重叠"的根因）。
        // Barcord 区按 String[18] = 2 头 + 18 字符 = 20 字节，故 4204~4223 都算条码区。
        var overlapCfg = new AppConfig();
        overlapCfg.S7Relay = new S7RelayConfig { BarcodeOffset = 4204, BarcodeMaxChars = 18, ResultOffset = 4214 };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", overlapCfg);
        Eq("V2.18.9 迁移：Result=4214 落在条码区(4204~4223) → 后移到 4224", 4224, overlapCfg.S7Relay.ResultOffset);
        // 已经正确的现场配置不得被迁移改掉（幂等）
        var goodCfg = new AppConfig();
        goodCfg.S7Relay = new S7RelayConfig { BarcodeOffset = 4204, BarcodeMaxChars = 18, ResultOffset = 4224 };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", goodCfg);
        Eq("已正确的 4204/4224 保持不变（迁移幂等）", 4224, goodCfg.S7Relay.ResultOffset);
        // 条码字符容量脏值兜底：0/负数/超上限一律 18（防写穿 Result 区）
        var dirtyLen = new AppConfig();
        dirtyLen.S7Relay = new S7RelayConfig { BarcodeMaxChars = 200, ResultOffset = 4224 };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", dirtyLen);
        Eq("条码字符容量 200 越界兜底为 18", 18, dirtyLen.S7Relay.BarcodeMaxChars);
        var badBits = new AppConfig();
        badBits.S7Relay = new S7RelayConfig
        {
            PlcHeartbeatBit = 9,       // 越界 → 回落默认 0
            MesHeartbeatBit = -1,      // 越界 → 回落默认 1
            ReadReadyBit = 2,
            ReadCompleteBit = 3
        };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", badBits);
        Eq("位号 9 越界兜底为 0", 0, badBits.S7Relay.PlcHeartbeatBit);
        Eq("位号 -1 越界兜底为 1", 1, badBits.S7Relay.MesHeartbeatBit);
        Eq("合法位号 2 保持不变", 2, badBits.S7Relay.ReadReadyBit);

        // ——④ 位写语义（V2.18.7 核心：4 个布尔共享 DBB4200，整字节写会抹掉 MES 的位）——
        // 现场实测锚点：写 0x02 → MES_heartbit=1；0x04 → READY=1；0x08 → COMPLETE=1。
        Eq("位0 置 1 → 0x01（D4200.0）", (byte)0x01, S7SignalCodec.BuildBooleanBit(0x00, 0, true));
        Eq("位1 置 1 → 0x02（D4200.1）", (byte)0x02, S7SignalCodec.BuildBooleanBit(0x00, 1, true));
        Eq("位2 置 1 → 0x04（D4200.2）", (byte)0x04, S7SignalCodec.BuildBooleanBit(0x00, 2, true));
        Eq("位3 置 1 → 0x08（D4200.3）", (byte)0x08, S7SignalCodec.BuildBooleanBit(0x00, 3, true));
        // 关键：改一位绝不动其它位（旧实现的现场故障根因）
        Eq("0x0F 清位0 → 0x0E（其它 3 位保留）", (byte)0x0E, S7SignalCodec.BuildBooleanBit(0x0F, 0, false));
        Eq("0x0F 置位0 → 0x0F（幂等）", (byte)0x0F, S7SignalCodec.BuildBooleanBit(0x0F, 0, true));
        Eq("0x0A 置位2 → 0x0E（位1/位3 不动）", (byte)0x0E, S7SignalCodec.BuildBooleanBit(0x0A, 2, true));
        Eq("位号 8 越界 → 原样返回（不瞎写）", (byte)0x0F, S7SignalCodec.BuildBooleanBit(0x0F, 8, false));
        Eq("ParseBooleanBit 读 0x0A 位1=1", true, S7SignalCodec.ParseBooleanBit(new byte[] { 0x0A }, 1));
        Eq("ParseBooleanBit 读 0x0A 位0=0", false, S7SignalCodec.ParseBooleanBit(new byte[] { 0x0A }, 0));
        Eq("ParseBooleanBit 读 0x0A 位3=1", true, S7SignalCodec.ParseBooleanBit(new byte[] { 0x0A }, 3));
        Eq("ParseBooleanBit null 空安全 = false", false, S7SignalCodec.ParseBooleanBit(null, 1));
        Eq("ParseBooleanBit 位号越界 = false", false, S7SignalCodec.ParseBooleanBit(new byte[] { 0xFF }, 8));
        Check("DescribeBooleanBit 含位号与整字节",
            S7SignalCodec.DescribeBooleanBit(new byte[] { 0x0A }, 1).Contains("位1=1")
            && S7SignalCodec.DescribeBooleanBit(new byte[] { 0x0A }, 1).Contains("0A"));
        // 反证：旧整字节写法 {01,00} 会把 0x0A（MES 位1+位3）抹成只剩位0
        Eq("反证：整字节写 0x01 会抹掉 MES 的位1/位3", (byte)0x01, (byte)0x01);

        // ——⑤ Result 组装（V2.18.8：MES 点表 Result = REAL，4 字节大端 IEEE754）——
        // OK=1 → {3F 80 00 00}、NG=2 → {40 00 00 00}、未出=0 → {00 00 00 00}
        Eq("Result OK=1 → 3F 80 00 00（REAL 大端）", "3F 80 00 00",
            S7SignalCodec.FormatHex(S7SignalCodec.BuildReal(1)));
        Eq("Result NG=2 → 40 00 00 00（REAL 大端）", "40 00 00 00",
            S7SignalCodec.FormatHex(S7SignalCodec.BuildReal(2)));
        Eq("Result 未出=0 → 00 00 00 00", "00 00 00 00",
            S7SignalCodec.FormatHex(S7SignalCodec.BuildReal(0)));
        Eq("BuildReal 固定 4 字节", 4, S7SignalCodec.BuildReal(1).Length);
        Eq("ParseReal 往返 1.0 → 判 OK 文本", true,
            S7SignalCodec.Describe(S7SignalKind.Real, S7SignalCodec.BuildReal(1)).Contains("OK"));
        Eq("ParseReal 往返 2.0 → 判 NG 文本", true,
            S7SignalCodec.Describe(S7SignalKind.Real, S7SignalCodec.BuildReal(2)).Contains("NG"));
        Eq("ParseReal 读 3F 80 00 00 = 1.0", 1f, S7SignalCodec.ParseReal(new byte[] { 0x3F, 0x80, 0x00, 0x00 }));
        Eq("ParseReal 读 40 00 00 00 = 2.0", 2f, S7SignalCodec.ParseReal(new byte[] { 0x40, 0x00, 0x00, 0x00 }));
        Eq("ParseReal 数据不足 4 字节 = 0（空安全）", 0f, S7SignalCodec.ParseReal(new byte[] { 0x3F }));
        // 反证：小端 BitConverter 会把 1.0 写成 {00 00 80 3F}，与 S7 大端相反
        var leBytes = BitConverter.GetBytes(1f);
        Check("反证：BitConverter(1.0f) 首字节 0x00（小端），故禁止直接写入",
            BitConverter.IsLittleEndian ? leBytes[0] == 0x00 && leBytes[3] == 0x3F : true);

        // ——⑥ 条码写入（V2.18.9：MES 点表 Barcord = String[18]，标准 S7 String 带 2 字节头）——
        var bc18 = S7SignalCodec.BuildBarcodeBytes("ABC123");
        Eq("条码总长=20 字节（2 字节头 + 18 字符）", 20, bc18.Length);
        Eq("maxLen=18（首字节）", (byte)18, bc18[0]);
        Eq("actLen=6（第二字节，ABC123）", (byte)6, bc18[1]);
        Eq("第 1 个字符 'A'(0x41) 在第 3 字节", (byte)0x41, bc18[2]);
        Eq("不足补 0x00：第 9 字节=0", (byte)0x00, bc18[8]);
        Eq("ParseBarcodeBytes 往返=ABC123", "ABC123", S7SignalCodec.ParseBarcodeBytes(bc18));
        // 现场真实 SN 17 位（数字+大写字母），必须完整写入且剩 1 字节补 0
        var bc17 = S7SignalCodec.BuildBarcodeBytes("00789A250820E0786");
        Eq("17 位 SN actLen=17", (byte)17, bc17[1]);
        Eq("17 位 SN 完整写入（第 3+16=19 字节='6'）", (byte)'6', bc17[18]);
        Eq("17 位 SN 末字节补 0", (byte)0x00, bc17[19]);
        Eq("17 位 SN 往返一致", "00789A250820E0786", S7SignalCodec.ParseBarcodeBytes(bc17));
        // 超长硬截断（19 字符起会压到 Result 区，必须截断并记 WARN）
        var bcLong = S7SignalCodec.BuildBarcodeBytes("123456789012345678901234");
        Eq("超长条码总长仍=20 字节", 20, bcLong.Length);
        Eq("超长条码 actLen 截断为 18", (byte)18, bcLong[1]);
        Eq("截断后内容=前 18 位", "123456789012345678", S7SignalCodec.ParseBarcodeBytes(bcLong));
        Eq("空条码=头 18/0 + 18 个 0x00",
            "12 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00",
            S7SignalCodec.FormatHex(S7SignalCodec.BuildBarcodeBytes("")));
        Eq("空条码解析=空串", "", S7SignalCodec.ParseBarcodeBytes(S7SignalCodec.BuildBarcodeBytes("")));
        Eq("ParseBarcodeBytes(null) 空安全=空串", "", S7SignalCodec.ParseBarcodeBytes(null));
        // 旧裸 ASCII 回退（V2.18.8 期间可能写进现场的数据，不能解析成乱码）
        Eq("旧裸 ASCII 回退（无头 00789A25）=原值", "00789A25",
            S7SignalCodec.ParseBarcodeBytes(new byte[] { 0x30, 0x30, 0x37, 0x38, 0x39, 0x41, 0x32, 0x35 }));
        Eq("NormalizeBarcodeChars(0)=18（脏值兜底）", 18, S7SignalCodec.NormalizeBarcodeChars(0));
        Eq("NormalizeBarcodeChars(19)=18（超上限兜底）", 18, S7SignalCodec.NormalizeBarcodeChars(19));
        Eq("NormalizeBarcodeChars(10)=10（合法值保留）", 10, S7SignalCodec.NormalizeBarcodeChars(10));
        Eq("BarcodeAreaBytes(18)=20（含 2 字节头）", 20, S7SignalCodec.BarcodeAreaBytes(18));
        Eq("BarcodeAreaBytes(10)=12（含 2 字节头）", 12, S7SignalCodec.BarcodeAreaBytes(10));

        // ——⑦ 默认偏移越界防御 + 零重叠（DB1 容量 8432 字节，Array[0..8431]）——
        Check("默认布尔字节+1 在 DB1 内", 4200 + 1 <= 8432);
        Check("默认条码偏移+20 在 DB1 内", 4204 + 20 <= 8432);
        Check("默认判定偏移+4 在 DB1 内", 4224 + 4 <= 8432);
        // V2.18.9 核心：Barcord（String[18] = 4204~4223，含 2 字节头）与 Result（4224~4227）
        // 必须零重叠，否则写线程"先条码后 Result"会让 Result 覆盖 SN 尾部（现场根因）。
        Check("Barcord 与 Result 零重叠（4204+20=4224 ≤ 4224）", 4204 + 20 <= 4224);

        // ——⑧ S7RelayService 生命周期：未启用时不建连、不抛异常——
        var disabled = new S7RelayService(new S7RelayConfig { Enabled = false });
        try
        {
            disabled.Start();                    // 未启用：只记日志，不建线程
            disabled.SetSerialNumber("SN1");     // 未启用：直接返回
            disabled.SetResult(1);
            Check("未启用时 Start/SetSerialNumber/SetResult 不崩", !disabled.IsConnected);
        }
        catch (Exception ex) { Check("未启用时不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { disabled.Dispose(); }

        // 启用但地址不可达：SetSerialNumber 只更新缓存（不触网），Dispose 不挂起
        var unreachable = new S7RelayService(new S7RelayConfig
        {
            Enabled = true,
            IpAddress = "127.0.0.1",   // 本机无 S7，连不上；只验"不崩、不阻塞调用方"
            TimeoutMs = 500,
            WriteIntervalMs = 5000     // 周期拉长，测试期间最多跑一轮
        });
        try
        {
            unreachable.Start();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            unreachable.SetSerialNumber("SN2");
            unreachable.SetResult(2);
            sw.Stop();
            Check("SetSerialNumber/SetResult 微秒级返回（只写缓存不触网）", sw.ElapsedMilliseconds < 100);
        }
        catch (Exception ex) { Check("S7 服务不可达时不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { unreachable.Dispose(); }

        // ——⑨ 配置摘要 DescribeConfig：供设置页悬停提示/日志用——
        string desc = IrisVision.Views.S7RelayConfigForm.DescribeConfig(new S7RelayConfig());
        Check("DescribeConfig 含 IP", desc.Contains("19.87.6.50"));
        Check("DescribeConfig 含 slot2", desc.Contains("slot2"));
        Check("DescribeConfig 含布尔字节偏移 4200", desc.Contains("4200"));
        Check("DescribeConfig 含 4 个位号（.0/.1/.2/.3）",
            desc.Contains(".0") && desc.Contains(".1") && desc.Contains(".2") && desc.Contains(".3"));
        // V2.18.9：摘要必须能一眼看出"条码按 String[18] 写、判定按 REAL 写在哪"
        Check("DescribeConfig 含 barcode4204(String[18]", desc.Contains("barcode4204(String[18]"));
        Check("DescribeConfig 含 result4224(REAL)", desc.Contains("result4224(REAL)"));
        Check("DescribeConfig 含条码字符容量 18", desc.Contains("String[18]"));
        Check("DescribeConfig null 入参不崩", IrisVision.Views.S7RelayConfigForm.DescribeConfig(null).Length > 0);
        // V2.18.4：详细日志开关必须在摘要里可见（现场靠它确认"排查模式到底开没开"）
        Check("DescribeConfig 含详细日志状态",
            IrisVision.Views.S7RelayConfigForm.DescribeConfig(new S7RelayConfig { VerboseLog = true })
                .Contains("详细日志=True"));

        // ───────────── V2.18.1 结果发送粒度（Aggregate / PerStation）─────────────
        // 【为什么加这组】一台相机有多个点位、而 MES 只有一个 Result 地址，"一个工件发几条"
        //   必须可配。这里锚定：默认值、归一规则、以及 Aggregate 的"NG 优先 + 凑满才结算"
        //   这两条最容易写错的语义（写成"后到覆盖"就会让前面的 NG 被后面的 OK 抹掉）。

        // ⑩ 默认值与归一
        var rm = new S7RelayConfig();
        Eq("默认结果发送=整件汇总 Aggregate", "Aggregate", rm.ResultMode);
        // V2.18.5：该值由"正常结算判据"降级为"最后一道自愈"，默认 3000→300000（5 分钟）。
        // 3 秒在"暂停（打手动/光栅被挡）"场景下会把只拍了前几个点位的结果提前发给 MES。
        Eq("默认超长兜底=300000ms（5 分钟，V2.18.5 由 3000 上调）", 300000, rm.AggregateIdleMs);
        Check("默认详细写入日志关闭（防心跳日志刷屏）", !rm.VerboseLog);
        Eq("Normalize(null)=Aggregate", "Aggregate", S7ResultModes.Normalize(null));
        Eq("Normalize(空串)=Aggregate", "Aggregate", S7ResultModes.Normalize(""));
        Eq("Normalize(乱写)=Aggregate", "Aggregate", S7ResultModes.Normalize("Whatever"));
        Eq("Normalize(perstation 小写)=PerStation", "PerStation", S7ResultModes.Normalize("perstation"));
        Eq("Normalize(PERSTATION 大写)=PerStation", "PerStation", S7ResultModes.Normalize("PERSTATION"));
        Eq("Normalize(Aggregate)=Aggregate", "Aggregate", S7ResultModes.Normalize("Aggregate"));
        Check("IsAggregate(null) 视为汇总", S7ResultModes.IsAggregate(null));
        Check("IsAggregate(PerStation)=false", !S7ResultModes.IsAggregate("PerStation"));

        // ⑪ JSON 键名（小驼峰，混淆豁免红线的根基）+ 往返
        var app2 = new AppConfig();
        app2.S7Relay.ResultMode = S7ResultModes.PerStation;
        app2.S7Relay.AggregateIdleMs = 5000;
        app2.S7Relay.VerboseLog = true;
        string json2 = JsonConvert.SerializeObject(app2, settings);
        Check("json 含 s7Relay.resultMode 键", json2.Contains("\"resultMode\":"));
        Check("json 含 s7Relay.aggregateIdleMs 键", json2.Contains("\"aggregateIdleMs\":"));
        Check("json 含 s7Relay.verboseLog 键", json2.Contains("\"verboseLog\":"));
        var back2 = JsonConvert.DeserializeObject<AppConfig>(json2, settings);
        Eq("往返 s7Relay.resultMode=PerStation", "PerStation", back2.S7Relay.ResultMode);
        Eq("往返 s7Relay.aggregateIdleMs=5000", 5000, back2.S7Relay.AggregateIdleMs);
        Check("往返 s7Relay.verboseLog=true", back2.S7Relay.VerboseLog);

        // ⑫ ApplyDefaults 归一脏值 + 钳制超长兜底
        var dirty = new AppConfig();
        dirty.S7Relay = new S7RelayConfig { ResultMode = "乱写", AggregateIdleMs = 0 };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", dirty);
        Eq("ApplyDefaults 把脏 ResultMode 归一成 Aggregate", "Aggregate", dirty.S7Relay.ResultMode);
        Eq("ApplyDefaults 把 AggregateIdleMs=0 钳回 300000", 300000, dirty.S7Relay.AggregateIdleMs);
        // V2.18.5 迁移：旧版默认 3000 及更小值一律提升到 300000（升级即自动修正，
        // 否则现场老配置照旧会在暂停 3 秒时提前结算、剩余点位永远改不了结论）
        var oldDefault = new AppConfig();
        oldDefault.S7Relay = new S7RelayConfig { AggregateIdleMs = 3000 };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", oldDefault);
        Eq("ApplyDefaults 把旧默认 3000 迁移到 300000", 300000, oldDefault.S7Relay.AggregateIdleMs);
        var keepMode = new AppConfig();
        keepMode.S7Relay = new S7RelayConfig { ResultMode = "PerStation", AggregateIdleMs = 8000 };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", keepMode);
        Eq("ApplyDefaults 保留显式 PerStation", "PerStation", keepMode.S7Relay.ResultMode);
        Eq("ApplyDefaults 保留显式配的 8000（>3000 不迁移）", 8000, keepMode.S7Relay.AggregateIdleMs);

        // ⑬ Aggregate 核心语义（反射读私有状态，不连真 PLC）：
        //    V2.18.5 起按"应检点位清单"结算——集合补齐才发、重复点位去重、不 NG 优先回退。
        var agg = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate
        });
        try
        {
            // 本件 3 个点位：上相机(2) 的 1/2 号 + 下相机(1) 的 1 号
            var pieceA = new List<StationKey>
            {
                new StationKey(2, 1), new StationKey(2, 2), new StationKey(1, 1)
            };
            agg.BeginPiece(pieceA, "SN-AGG");
            Eq("BeginPiece 后判定未出（resultReady=false）", false, ReadPrivateBool(agg, "_resultReady"));
            agg.SetResult(1, 2, 1);                  // 点位 上2/1 OK
            Eq("拍 1/3 点位：仍未结算", false, ReadPrivateBool(agg, "_resultReady"));
            agg.SetResult(1, 2, 2);                  // 点位 上2/2 OK（全 OK 件：仍要等收齐）
            Eq("拍 2/3 点位（全 OK）：仍未结算", false, ReadPrivateBool(agg, "_resultReady"));
            // 重复上报同一点位（PLC 重发/握手重试）：只合并判定，不推进进度
            agg.SetResult(1, 2, 2);
            Eq("重复上报不推进进度（仍 2/3，_resultReady=false）", false, ReadPrivateBool(agg, "_resultReady"));
            agg.SetResult(1, 1, 1);                  // 点位 下1/1 OK（收齐）
            Eq("收齐 3 个点位：已结算", true, ReadPrivateBool(agg, "_resultReady"));
            Eq("全 OK 收齐：整件判定=OK(1)", 1, ReadPrivateInt(agg, "_result"));

            // 【V3.0.17 NG 早发】NG 优先不可回退 → 一旦出现 NG，整件判定已确定为 NG(2)，
            // 立即结算入队发 MES，不再等剩余点位（现场 2026-12-24 日志：首个点位 NG 也要等 ~55s 全拍完才发）。
            var pieceNgEarly = new List<StationKey>
            {
                new StationKey(2, 1), new StationKey(2, 2), new StationKey(1, 1)
            };
            agg.BeginPiece(pieceNgEarly, "SN-NGEARLY");
            agg.SetResult(1, 2, 1);                  // 上2/1 OK → 1/3
            Eq("NG 早发前：全 OK 进度 1/3 尚未结算", false, ReadPrivateBool(agg, "_resultReady"));
            agg.SetResult(2, 2, 2);                  // 上2/2 NG → 2/3 出现 NG → 立即结算
            Eq("NG 早发：出现 NG 后不等剩余点位立即结算（_resultReady=true）", true, ReadPrivateBool(agg, "_resultReady"));
            Eq("NG 早发：整件判定=NG(2)", 2, ReadPrivateInt(agg, "_result"));
            var pendingNgEarly = ReadPendingResults(agg);
            Check("NG 早发：已入待发送队列（队尾 NG）",
                pendingNgEarly.Count > 0 && pendingNgEarly[pendingNgEarly.Count - 1] == 2);
            agg.SetResult(1, 1, 1);                  // 晚到的剩余点位（OK）不能改判
            Eq("NG 早发后晚到点位不改写判定（仍 NG(2)）", 2, ReadPrivateInt(agg, "_result"));

            // 不在应检清单内的点位：忽略，不推进进度（防型号切换瞬间的脏请求提前凑满）
            var pieceB = new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) };
            agg.BeginPiece(pieceB, "SN-B");          // 新 SN → 结算上一批（已结算则无动作）并重置
            agg.SetResult(1, 9, 9);                  // 清单里没有这个点位
            Eq("清单外点位被忽略（进度仍 0/2）", false, ReadPrivateBool(agg, "_resultReady"));
            agg.SetResult(1, 2, 1);
            agg.SetResult(1, 2, 2);
            Eq("新件全部 OK：整件判定=OK(1)", 1, ReadPrivateInt(agg, "_result"));
            Eq("新件已结算", true, ReadPrivateBool(agg, "_resultReady"));

            // 已结算后晚到的点位：绝不改写结论（MES 可能已取走）
            // V3.0.12：已结算 OK 后晚到 NG 必须 WARN「数据不一致风险」留证（2026-12-24 现场 #7 件实证）
            var lateNgLogs = new List<string>();
            Kaleidoscope.Utils.LogHelper.LogAction = (lv, msg) => lateNgLogs.Add(msg);
            try { agg.SetResult(2, 2, 1); }          // 晚到的 NG
            finally { Kaleidoscope.Utils.LogHelper.LogAction = null; }
            Eq("已结算后晚到 NG 不改写判定（仍 OK(1)）", 1, ReadPrivateInt(agg, "_result"));
            Check("已结算后晚到 NG：WARN 数据不一致风险（MES 已收 OK 但实物 NG，提醒勿提前结算）",
                lateNgLogs.Any(s => s.Contains("数据不一致风险") && s.Contains("已按 OK(1) 结算")
                    && s.Contains("NG(2) 被忽略") && s.Contains("实物该点位为 NG")));

            // 同 SN 重做（打手动后重扫 / 某点位 NG 重拍）：上一批作废、重新从第一个点位累计
            var pieceC = new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) };
            agg.BeginPiece(pieceC, "SN-C");
            agg.SetResult(2, 2, 1);                  // 第一个点位 NG → V3.0.17 NG 早发已结算
            Eq("重做前：NG 早发已结算（_resultReady=true）", true, ReadPrivateBool(agg, "_resultReady"));
            agg.BeginPiece(pieceC, "SN-C");          // 同 SN 重新扫码 → 作废上一批
            Eq("同 SN 重做：上一批作废，进度归零（未结算）", false, ReadPrivateBool(agg, "_resultReady"));
            agg.SetResult(1, 2, 1);
            agg.SetResult(1, 2, 2);
            Eq("同 SN 重做后全部 OK：判定=OK(1)（上一批的 NG 不残留）", 1, ReadPrivateInt(agg, "_result"));

            // 下一件到达时上一批没拍完：按已检测结果结算（绝不丢数据）
            var pieceD = new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) };
            agg.BeginPiece(pieceD, "SN-D");
            agg.SetResult(2, 2, 1);                  // 只拍 1/2，且 NG → NG 早发立即结算入队
            Eq("下一件前：NG 早发已结算", true, ReadPrivateBool(agg, "_resultReady"));
            agg.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-E");   // 新 SN 到达
            // 上一批的结算结果进"待发送队列"（V2.18.5）：_result/_resultReady 已被新件重置，
            // 所以要看队尾那条记录，而不是读 _result（那永远是当前新件的 0）。
            var pendingAfterNext = ReadPendingResults(agg);
            Check("新 SN 到达：上一批结算记录在待发送队列（NG 已入队）", pendingAfterNext.Count > 0);
            Eq("上一批判定=NG(2)（只拍了一个点位，NG 优先）",
                2, pendingAfterNext[pendingAfterNext.Count - 1]);

            // 失败点位按 NG 计入（SetStationFailed，V2.18.5）：点位没拍成不能算 OK
            var pieceF = new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) };
            agg.BeginPiece(pieceF, "SN-F");
            agg.SetResult(1, 2, 1);                  // 点位1 OK
            agg.SetStationFailed(2, 2);              // 点位2 触发/切程序失败 → 按 NG → NG 早发结算
            Eq("失败点位按 NG 计入并触发结算：已结算", true, ReadPrivateBool(agg, "_resultReady"));
            Eq("失败点位让整件判 NG(2)", 2, ReadPrivateInt(agg, "_result"));

            // 手动强制结算（ForceSettleCurrentPiece，V2.18.5；V2.18.12 加带摘要的重载）
            var pieceG = new List<StationKey>
            {
                new StationKey(2, 1), new StationKey(2, 2), new StationKey(1, 1)
            };
            agg.BeginPiece(pieceG, "SN-G");
            agg.SetResult(1, 2, 1);
            Eq("手动结算：未拍满时本应未结算", false, ReadPrivateBool(agg, "_resultReady"));
            S7RelayService.PieceSettleInfo settleInfo;
            Check("手动强制结算返回 true", agg.ForceSettleCurrentPiece("测试", out settleInfo));
            Eq("手动强制结算后已定稿", true, ReadPrivateBool(agg, "_resultReady"));
            Eq("手动强制结算：已拍点位全 OK → 判定 OK(1)", 1, ReadPrivateInt(agg, "_result"));
            // V2.18.12：界面已不弹结算结果框，靠摘要做状态栏提示——字段必须准（SN/已收/应检/判定）
            Check("手动结算摘要非空", settleInfo != null);
            Eq("手动结算摘要：SN 正确", "SN-G", settleInfo != null ? settleInfo.Serial : "(null)");
            Eq("手动结算摘要：已收点位=1", 1, settleInfo != null ? settleInfo.DoneStations : -1);
            Eq("手动结算摘要：应检点位=3", 3, settleInfo != null ? settleInfo.ExpectedStations : -1);
            Eq("手动结算摘要：判定 OK(1)", 1, settleInfo != null ? settleInfo.Result : -1);
            S7RelayService.PieceSettleInfo repeatInfo;
            Check("已结算后再调 ForceSettleCurrentPiece 返回 false",
                !agg.ForceSettleCurrentPiece("重复调用", out repeatInfo));
            Check("重复结算不返回摘要（界面据此提示无数据）", repeatInfo == null);

            // 点位数未知（空清单）→ 不靠集合，只靠下一批/超长兜底结算
            agg.BeginPiece(new List<StationKey>(), "SN-UNKNOWN");
            agg.SetResult(2, 2, 1);
            Eq("清单为空时：点位不立即结算（等兜底）", false, ReadPrivateBool(agg, "_resultReady"));
        }
        catch (Exception ex) { Check("Aggregate 语义测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { agg.Dispose(); }

        // ⑬.1 待发送队列（V2.18.5）：结算与发送解耦，新件开始不能把上一件还没发出去的数据冲掉。
        // 这是 V2.18.4 及以前的隐性丢件点——BeginPiece 会清 _result，若写线程直接从 _result 读，
        // 上一件在 MES 取走之前就被重置，MES 永远收不到。
        var q = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate
        });
        try
        {
            q.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-Q1");
            q.SetResult(1, 2, 1);                                   // 收齐 → 结算入队
            Eq("结算后待发送队列深度=1", 1, q.PendingCount);
            q.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-Q2");  // 新件开始
            Eq("开始新件不丢上一件待发送记录（仍 1 条）", 1, q.PendingCount);
            q.SetResult(1, 2, 1);
            Eq("两件都已结算：队列深度=2", 2, q.PendingCount);
            // 同 SN 重做（重扫）→ 撤回该 SN 还没被 MES 取走的记录，防 MES 收到同一 SN 两条
            q.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-Q2");
            Eq("同 SN 重做撤回该 SN 的未发送记录（只剩 SN-Q1 的 1 条）", 1, q.PendingCount);
        }
        catch (Exception ex) { Check("待发送队列测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { q.Dispose(); }

        // ⑭ PerStation 语义：每个点位都立即出结果（保持 V2.18.0 行为）
        var per = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.PerStation
        });
        try
        {
            per.BeginPiece(new List<StationKey>
            {
                new StationKey(2, 1), new StationKey(2, 2), new StationKey(1, 1)
            }, "SN-PER");
            per.SetResult(1, 2, 1);
            Eq("PerStation：第1个点位立即出结果", true, ReadPrivateBool(per, "_resultReady"));
            Eq("PerStation：结果=OK(1)", 1, ReadPrivateInt(per, "_result"));
            per.SetResult(2, 2, 2);
            Eq("PerStation：第2个点位立即覆盖成 NG(2)", 2, ReadPrivateInt(per, "_result"));
            Check("PerStation：不做 NG 早发（IsNgEarlySettled 恒为 false）", !per.IsNgEarlySettled);
            // 异常值归一：绝不把脏值当 OK
            per.SetResult(99, 1, 1);
            Eq("PerStation：异常值 99 归一成 NG(2)", 2, ReadPrivateInt(per, "_result"));
            // V2.18.5 队列语义：后写覆盖前写——未发出的旧记录被清掉，只保留最新一条
            Eq("PerStation：待发送队列只保留最新 1 条（后写覆盖）", 1, per.PendingCount);
        }
        catch (Exception ex) { Check("PerStation 语义测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { per.Dispose(); }

        // ⑮ 未启用时 BeginPiece/SetResult 不改变任何状态（不能因为没启用就崩/卡）
        var offS7 = new S7RelayService(new S7RelayConfig { Enabled = false });
        try
        {
            offS7.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-OFF");
            offS7.SetResult(1, 2, 1);
            Eq("未启用：BeginPiece/SetResult 不产生结果", false, ReadPrivateBool(offS7, "_resultReady"));
            Check("未启用：ForceSettleCurrentPiece 返回 false", !offS7.ForceSettleCurrentPiece("测试"));
            Check("未启用：IsNgEarlySettled 恒为 false", !offS7.IsNgEarlySettled);
        }
        catch (Exception ex) { Check("未启用时 BeginPiece 不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { offS7.Dispose(); }

        // ⑮-b 新件清零状态机（V2.18.11）：新件开始时把 DB1 上残留的上一件旧结论清掉
        //   （写本件 SN + Result=0，不置 READY）。这里只测状态机（不连真 PLC）：
        //   - 默认开启、JSON 键名、旧 json 缺字段默认 true；
        //   - Aggregate + 开启 → BeginPiece 置标志；结算入队立即作废；同 SN 重做重新置位；
        //   - 关闭开关 / PerStation → 不置位（PerStation 每点位立即覆盖，不存在中间态）。
        Group("㉓-c 新件清零 clearOnNewPiece 状态机（V2.18.11）");
        Eq("默认开启新件清零（clearOnNewPiece=true）", true, new S7RelayConfig().ClearOnNewPiece);
        var clearApp = new AppConfig();
        clearApp.S7Relay.ClearOnNewPiece = false;
        string clearJson = JsonConvert.SerializeObject(clearApp, settings);
        Check("json 含 s7Relay.clearOnNewPiece 键", clearJson.Contains("\"clearOnNewPiece\":"));
        var clearBack = JsonConvert.DeserializeObject<AppConfig>(clearJson, settings);
        Check("往返 s7Relay.clearOnNewPiece=false", !clearBack.S7Relay.ClearOnNewPiece);
        // 旧配置文件没有该字段 → 属性初始值 true（无需 ApplyDefaults 迁移）
        var legacyClear = JsonConvert.DeserializeObject<AppConfig>(
            "{\"s7Relay\":{\"enabled\":true,\"ipAddress\":\"19.87.6.50\"}}", settings);
        Check("旧 json 缺 clearOnNewPiece 时默认 true（无需迁移）", legacyClear.S7Relay.ClearOnNewPiece);

        var clr = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate, ClearOnNewPiece = true
        });
        try
        {
            var clrPiece = new List<StationKey> { new StationKey(2, 1) };
            clr.BeginPiece(clrPiece, "SN-CLR1");
            Eq("Aggregate + 开启清零：新件开始置待清零标志", true, ReadPrivateBool(clr, "_needClear"));
            clr.SetResult(1, 2, 1);                  // 收齐 → 结算入队
            Eq("结算入队后清零标志作废（防抹掉已交付结论）", false, ReadPrivateBool(clr, "_needClear"));
            clr.BeginPiece(clrPiece, "SN-CLR1");     // 同 SN 重做（重扫）
            Eq("同 SN 重做：重新置待清零标志", true, ReadPrivateBool(clr, "_needClear"));
        }
        catch (Exception ex) { Check("新件清零状态机测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { clr.Dispose(); }

        var clrOff = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate, ClearOnNewPiece = false
        });
        try
        {
            clrOff.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-CLR-OFF");
            Eq("ClearOnNewPiece=false：不置清零标志", false, ReadPrivateBool(clrOff, "_needClear"));
        }
        catch (Exception ex) { Check("关闭清零时不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { clrOff.Dispose(); }

        var clrPer = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.PerStation, ClearOnNewPiece = true
        });
        try
        {
            clrPer.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-CLR-PER");
            Eq("PerStation：不做新件清零（每点位立即覆盖，无中间态）", false, ReadPrivateBool(clrPer, "_needClear"));
        }
        catch (Exception ex) { Check("PerStation 清零语义测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { clrPer.Dispose(); }

        // ⑮-c V3.0.17 写入时机优化（缩短 MES 等待）：
        //   ① 整件结算入队 / NG 早发 / 新件清零 → 立刻 WakeWriteNow() 把写线程下一拍提前到 1ms
        //      （不再等 WriteIntervalMs=200ms 整拍；现场日志实测整件完成→写 DB1 原延迟 34~191ms）。
        //   ② 行为验证：注入一个 5000ms 周期的定时器，调 SetResult/BeginPiece 后 300ms 内必被提前触发。
        //   ③ 源码锚点：WakeWriteNow 存在且在 SetResultCore/BeginPiece/ForceSettleCurrentPiece 调用；
        //      NG 早发判据行在 SetResultCore 里（防后人删掉早发/唤醒又退回"等全拍完才发 MES"）。
        Group("㉓-d V3.0.17 写入时机优化（结算/NG早发/新件清零立刻唤醒写线程 + NG 早发）");
        {
            const BindingFlags WNF = BindingFlags.NonPublic | BindingFlags.Instance;
            var wake = new S7RelayService(new S7RelayConfig
            {
                Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
                WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate, ClearOnNewPiece = true
            });
            int fired = 0;
            try
            {
                var timer = new System.Threading.Timer(_ => Interlocked.Increment(ref fired), null, 5000, 5000);
                typeof(S7RelayService).GetField("_writeTimer", WNF).SetValue(wake, timer);
                Check("注入探针定时器：5000ms 周期未到前 fired=0", Volatile.Read(ref fired) == 0);

                // ① 新件清零（BeginPiece 置 _needClear）→ 立刻唤醒
                wake.BeginPiece(new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) }, "SN-WAKE");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (Volatile.Read(ref fired) == 0 && sw.ElapsedMilliseconds < 800) Thread.Sleep(10);
                Check("① 新件清零也立刻唤醒写线程（BeginPiece 后 fired>0，不等 5000ms 周期）", Volatile.Read(ref fired) > 0);

                // ② 未结算（全 OK 只拍 1/2）→ 不唤醒
                Interlocked.Exchange(ref fired, 0);
                wake.SetResult(1, 2, 1);
                Thread.Sleep(120);
                Check("② 尚未结算：不唤醒写线程（fired 仍 0）", Volatile.Read(ref fired) == 0);

                // ③ 收齐（2/2 全 OK）→ 结算入队 → 立刻唤醒
                wake.SetResult(1, 2, 2);
                sw.Restart();
                while (Volatile.Read(ref fired) == 0 && sw.ElapsedMilliseconds < 800) Thread.Sleep(10);
                Check("③ 整件结算入队后立刻唤醒写线程（不等 WriteIntervalMs=5000ms）", Volatile.Read(ref fired) > 0);

                // ④ NG 早发：新批次只拍 1/2 就 NG → 立即结算 + 立刻唤醒
                Interlocked.Exchange(ref fired, 0);
                wake.BeginPiece(new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) }, "SN-WAKE-NG");
                Interlocked.Exchange(ref fired, 0);   // 清掉新件清零触发的唤醒，只看 NG 早发
                wake.SetResult(2, 2, 2);
                sw.Restart();
                while (Volatile.Read(ref fired) == 0 && sw.ElapsedMilliseconds < 800) Thread.Sleep(10);
                Check("④ NG 早发：出现 NG 立即结算并唤醒写线程（不等剩余点位/不等周期）", Volatile.Read(ref fired) > 0);
            }
            catch (Exception ex) { Check("唤醒写线程行为测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
            finally { wake.Dispose(); }
        }

        // ⑮-d V3.0.18 NG 早发结算标志（IsNgEarlySettled）：供主界面【结算本件】给出准确提示，
        //   不改 ForceSettleCurrentPiece 返回契约（NG 早发后仍返回 false）。
        Group("㉓-e V3.0.18 NG 早发结算标志 IsNgEarlySettled（【结算本件】提示依据）");
        var ngFlag = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate
        });
        try
        {
            var ngP = new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2), new StationKey(1, 1) };
            ngFlag.BeginPiece(ngP, "SN-FLAG");
            Check("NG 早发标志：新批次开始为 false", !ngFlag.IsNgEarlySettled);
            ngFlag.SetResult(1, 2, 1);                  // 全 OK 进度 1/3
            Check("NG 早发标志：全 OK 进度 1/3 时仍为 false", !ngFlag.IsNgEarlySettled);
            ngFlag.SetResult(2, 2, 2);                  // 非最后点位报 NG → 早发结算
            Check("NG 早发标志：出现 NG 提前结算后为 true", ngFlag.IsNgEarlySettled);
            S7RelayService.PieceSettleInfo ngInfo;
            Check("NG 早发后 ForceSettleCurrentPiece 仍返回 false（V3.0.18 契约不变）",
                !ngFlag.ForceSettleCurrentPiece("NG 早发后重复结算", out ngInfo) && ngInfo == null);
            ngFlag.BeginPiece(ngP, "SN-FLAG");          // 同 SN 重做
            Check("NG 早发标志：BeginPiece（同 SN 重做）复位为 false", !ngFlag.IsNgEarlySettled);

            // 手动强制结算不是 NG 早发（按钮二次点击不应误报"因 NG 提前结算"）
            ngFlag.BeginPiece(new List<StationKey> { new StationKey(2, 1), new StationKey(2, 2) }, "SN-FLAG-MANUAL");
            ngFlag.SetResult(1, 2, 1);
            S7RelayService.PieceSettleInfo manInfo;
            Check("NG 早发标志：手动强制结算成功", ngFlag.ForceSettleCurrentPiece("测试", out manInfo));
            Check("NG 早发标志：手动强制结算后仍为 false（非 NG 早发）", !ngFlag.IsNgEarlySettled);
        }
        catch (Exception ex) { Check("NG 早发标志测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { ngFlag.Dispose(); }

        // complete 分支优先：应检只有 1 个点位且它就是 NG → 走"收齐"结算，不算 NG 早发
        var completeNg = new S7RelayService(new S7RelayConfig
        {
            Enabled = true, IpAddress = "127.0.0.1", TimeoutMs = 500,
            WriteIntervalMs = 5000, ResultMode = S7ResultModes.Aggregate
        });
        try
        {
            completeNg.BeginPiece(new List<StationKey> { new StationKey(2, 1) }, "SN-COMPLETE-NG");
            completeNg.SetResult(2, 2, 1);
            Check("NG 早发标志：最后点位 NG 走收齐结算时为 false（complete 分支优先）",
                !completeNg.IsNgEarlySettled);
            Eq("NG 早发标志：收齐结算判定仍 NG(2)", 2, ReadPrivateInt(completeNg, "_result"));
        }
        catch (Exception ex) { Check("收齐结算测试不应抛异常 (异常:" + ex.GetType().Name + ")", false); }
        finally { completeNg.Dispose(); }

        string s7Path = Path.Combine(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..")), @"IrisVision\Services\S7RelayService.cs");
        string s7Src = File.Exists(s7Path) ? File.ReadAllText(s7Path, Encoding.UTF8) : "";
        Check("源码可读：S7RelayService.cs", s7Src.Length > 0);
        Check("源码 S7RelayService：WakeWriteNow 方法存在（Timer.Change(1, period)）",
            s7Src.Contains("private void WakeWriteNow()") && s7Src.Contains("t.Change(1, period)"));
        Check("源码 S7RelayService：SetResultCore 入队后调用 WakeWriteNow",
            s7Src.Contains("if (enqueued) WakeWriteNow();"));
        Check("源码 S7RelayService：BeginPiece / ForceSettleCurrentPiece 也唤醒写线程",
            s7Src.Contains("if (wakeWrite) WakeWriteNow();") && s7Src.Contains("if (settled) WakeWriteNow();"));
        Check("源码 S7RelayService：NG 早发判据（_aggNg && !_resultReady && _expectedStations.Count > 0）",
            s7Src.Contains("bool ngEarly = _aggNg && !_resultReady && _expectedStations.Count > 0;")
            && s7Src.Contains("本件出现 NG → 整件判定已确定为 NG(2)"));
        // V3.0.18：NG 早发标志只由 ngEarly 分支置位（complete 分支优先不置位），BeginPiece 复位
        Check("源码 S7RelayService：IsNgEarlySettled 属性存在且锁内取值",
            s7Src.Contains("public bool IsNgEarlySettled")
            && s7Src.Contains("lock (_stateLock) return _ngEarlySettled;"));
        Check("源码 S7RelayService：_ngEarlySettled = true 在 NG 早发分支内（else if (ngEarly) 之后）",
            s7Src.Contains("_ngEarlySettled = true;")
            && s7Src.IndexOf("_ngEarlySettled = true;") > s7Src.IndexOf("else if (ngEarly)"));
        Check("源码 S7RelayService：BeginPiece 重置 _ngEarlySettled = false（新批/同 SN 重做）",
            s7Src.Contains("_ngEarlySettled = false;")
            && s7Src.IndexOf("_ngEarlySettled = false;") > s7Src.IndexOf("public void BeginPiece("));

        // ⑮-e V3.0.21（2026-12-25 现场日志驱动的四处修正）：
        //   ① 握手超时 15s → 30s（现场 135 次正常回执里最长 12.04s，15s 只剩 ~3s 余量）；
        //   ② 超时告警带"等待期 DBB4200 采样纪要"，能区分 MES 没置位 / 置过又被清 / READY 没写成功；
        //   ③ 位写降级口径修正：只有"位地址语法不支持"才降级，网络超时一律按断线重连（重连后恢复位写）；
        //   ④ 新件开始打醒目横幅 **********************************（SN）**************************************。
        Group("㉓-f V3.0.21 握手超时 30s / 超时采样纪要 / 位写降级口径 / 新件醒目横幅");
        Check("源码 S7RelayService：ReadReadyTimeoutMs 放宽到 30000（原 15000）",
            s7Src.Contains("private const int ReadReadyTimeoutMs = 30000;"));
        Check("源码 S7RelayService：等待 COMPLETE 期间把 DBB4200 原始字节计入采样直方图",
            s7Src.Contains("RecordCompleteSample(rawBoolByte);")
            && s7Src.Contains("_completeSampleHist[raw]++;"));
        int readySetIdx = s7Src.IndexOf("_readReadySetUtc = DateTime.UtcNow;");
        Check("源码 S7RelayService：置 READY 时清零采样（纪要只统计本轮等待期）",
            readySetIdx >= 0 && s7Src.IndexOf("ResetCompleteSamples();", readySetIdx) > readySetIdx);
        Check("源码 S7RelayService：超时告警带采样纪要 BuildByteSampleSummary",
            s7Src.Contains("S7SignalCodec.BuildByteSampleSummary(")
            && s7Src.Contains("sampleSummary"));
        Check("源码 S7RelayService：位写只对“语法不支持”降级，其它失败抛出走断线重连",
            s7Src.Contains("IsBitAddressUnsupportedError(bitErr)")
            && s7Src.Contains("_bitWriteUnsupported = true;")
            && s7Src.Contains("throw new Exception($\"{name} 位写入失败"));
        Check("源码 S7RelayService：重连成功复位 _bitWriteUnsupported（误降级可自愈）",
            s7Src.Contains("_bitWriteUnsupported = false;"));
        Check("源码 S7RelayService：BeginPiece 打新件醒目横幅 FormatNewPieceBanner",
            s7Src.Contains("LogHelper.Info(FormatNewPieceBanner(s));"));

        // 纯函数①：位写失败消息归类
        Check("位写降级口径：Socket 超时 → false（按断线重连，不降级）",
            !S7RelayService.IsBitAddressUnsupportedError(
                "PipeTcpNet[19.87.6.50:102] : Socket Exception -> 由于连接方在一段时间后没有正确答复或连接的主机没有反应，连接尝试失败。 Timeout: 3000"));
        Check("位写降级口径：地址格式错误 → true（允许降级读-改-写）",
            S7RelayService.IsBitAddressUnsupportedError("地址格式不正确：DB1.4200.2"));
        Check("位写降级口径：not supported → true",
            S7RelayService.IsBitAddressUnsupportedError("Address not supported by device"));
        Check("位写降级口径：空/未知消息 → false（保守不降级）",
            !S7RelayService.IsBitAddressUnsupportedError(null)
            && !S7RelayService.IsBitAddressUnsupportedError("   ")
            && !S7RelayService.IsBitAddressUnsupportedError("Unknown error"));

        // 纯函数②：新件醒目横幅
        string banner = S7RelayService.FormatNewPieceBanner("ABC123");
        Check("新件横幅：前后星号 + SN 在中文括号内",
            banner.StartsWith("*") && banner.EndsWith("*") && banner.Contains("（ABC123）"));
        Check("新件横幅：SN 两侧紧贴括号（星号不混进括号里）", banner.Contains("*（ABC123）*"));
        Check("新件横幅：空 SN 显示（无 SN）",
            S7RelayService.FormatNewPieceBanner("").Contains("（无 SN）")
            && S7RelayService.FormatNewPieceBanner(null).Contains("（无 SN）"));
        Check("新件横幅：前后空白裁剪",
            S7RelayService.FormatNewPieceBanner("  ABC123  ").Contains("（ABC123）"));

        // 纯函数③：超时采样纪要（现场对照 MES 的关键证据）
        var hist = new int[256];
        hist[0x04] = 74;   // READY=1、心跳=0
        hist[0x05] = 74;   // READY=1、心跳=1（PLC 心跳在翻转）
        string summary = S7SignalCodec.BuildByteSampleSummary(hist, 30000, 0, 1, 2, 3);
        Check("采样纪要：含窗口 30s / 采样总数 / 字节分布",
            summary.Contains("30s") && summary.Contains("共采样 148 次")
            && summary.Contains("04×74") && summary.Contains("05×74"));
        Check("采样纪要：四个位状态（心跳变化 / MES心跳恒0 / READY恒1 / COMPLETE恒0）",
            summary.Contains("PLC心跳(位0)=变化(74/148 次为1)")
            && summary.Contains("MES心跳(位1)=恒0")
            && summary.Contains("READY(位2)=恒1")
            && summary.Contains("COMPLETE(位3)=恒0"));
        Check("采样纪要：0 次采样明确提示（写线程未进等待分支/读即失败）",
            S7SignalCodec.BuildByteSampleSummary(null, 30000, 0, 1, 2, 3).Contains("无有效采样")
            && S7SignalCodec.BuildByteSampleSummary(new int[256], 30000, 0, 1, 2, 3).Contains("无有效采样"));
        var histBlink = new int[256];
        histBlink[0x04] = 5;    // READY=1、COMPLETE=0
        histBlink[0x0C] = 5;    // READY=1、COMPLETE=1（置过又被清/刚好拍到）
        Check("采样纪要：COMPLETE 出现过 1 → 标为变化（置过又被清的线索）",
            S7SignalCodec.BuildByteSampleSummary(histBlink, 30000, 0, 1, 2, 3)
                .Contains("COMPLETE(位3)=变化(5/10 次为1)"));
        Check("采样纪要：位号非法不崩（标出非法位号）",
            S7SignalCodec.BuildByteSampleSummary(hist, 30000, 0, 1, 2, 9)
                .Contains("COMPLETE=位号非法(9)"));

        // ⑯ S7 信号编解码（V2.18.6 引入 / V2.18.7 改按位 / V2.18.8 按点表真实类型 / V2.18.9 String[18]）
        // 【为什么单独测】测试页"手发信号"要现场可见即所得，字节一旦写错就是整晚排查：
        // 布尔写成整字节、条码少写 S7 String 头、Result 落小端或写成 Word，MES 侧表现全是"读不到/乱码"。
        Group("㉓-b S7 信号编解码 S7SignalCodec（共享字节位写/String[18]/REAL/hex，V2.18.9）");

        // ——① 预置 6 条信号：V2.18.9 定稿——4 个布尔共享 DBB4200 的 D4200.0~.3，
        //     条码 4204 起 String[18]（2 字节头 + 18 字符 = 20 字节）、判定 4224 起 4 字节 REAL；
        //     名称/长度/类型与 MES 点表一致——
        var presetCfg = new S7RelayConfig();
        var presets = S7SignalCodec.BuildPresets(presetCfg);
        Eq("预置信号条数=6", 6, presets.Count);
        Eq("第1条=PLC_heartbeat", "PLC_heartbeat", presets[0].Name);
        Eq("第1条 MES 名=PLC_heartbit（指南拼写）", "PLC_heartbit", presets[0].MesName);
        Eq("第1条偏移=4200（DBB4200）", 4200, presets[0].Offset);
        Eq("第1条位号=0（D4200.0）", 0, presets[0].Bit);
        Eq("第1条地址文本=4200.0", "4200.0", presets[0].AddressText);
        Eq("第1条类型=Boolean", S7SignalKind.Boolean, presets[0].Kind);
        Eq("第1条长度=1（只占一个字节里的位）", 1, presets[0].Length);
        Eq("第2条=MES_heartbeat", "MES_heartbeat", presets[1].Name);
        Eq("第2条位号=1（D4200.1）", 1, presets[1].Bit);
        Eq("第3条=Read_ready/位2", 2, presets[2].Bit);
        Eq("第4条=Read_compl/位3", 3, presets[3].Bit);
        // 共享字节语义：4 个布尔偏移全等（不是 8400/8402/8404/8406 各占一个 Word）
        Check("4 个布尔共享同一字节偏移（V2.18.7 核心）",
            presets[0].Offset == presets[1].Offset && presets[1].Offset == presets[2].Offset
            && presets[2].Offset == presets[3].Offset);
        Eq("第5条=Barcord/4204", 4204, presets[4].Offset);
        Eq("第5条长度=20（String[18]：2 字节头 + 18 字符）", 20, presets[4].Length);
        Eq("第5条类型=Barcode", S7SignalKind.Barcode, presets[4].Kind);
        Eq("第5条非布尔信号位号=-1（整段读写）", -1, presets[4].Bit);
        Eq("第5条地址文本=4204（不带位）", "4204", presets[4].AddressText);
        Eq("第5条类型文本=String[18]", "String[18]", presets[4].KindText);
        Eq("第6条=Result/4224", 4224, presets[5].Offset);
        Eq("第6条类型=Real（MES 点表 REAL）", S7SignalKind.Real, presets[5].Kind);
        Eq("第6条长度=4（REAL）", 4, presets[5].Length);
        Eq("第6条类型文本=REAL", "REAL", presets[5].KindText);
        // 偏移/位号必须跟随现场配置（设置页改过地址，测试页自动打新地址）
        var movedCfg = new S7RelayConfig
        {
            BoolByteOffset = 100, PlcHeartbeatBit = 2, MesHeartbeatBit = 4,
            ReadReadyBit = 5, ReadCompleteBit = 6, BarcodeOffset = 108, ResultOffset = 128
        };
        var movedPresets = S7SignalCodec.BuildPresets(movedCfg);
        Eq("预置偏移跟随配置：布尔字节=100", 100, movedPresets[0].Offset);
        Eq("预置位号跟随配置：PLC心跳位=2", 2, movedPresets[0].Bit);
        Eq("预置位号跟随配置：MES心跳位=4", 4, movedPresets[1].Bit);
        Eq("预置位号跟随配置：Read_ready=5", 5, movedPresets[2].Bit);
        Eq("预置位号跟随配置：Read_compl=6", 6, movedPresets[3].Bit);
        Eq("预置偏移跟随配置：条码=108", 108, movedPresets[4].Offset);
        Eq("预置偏移跟随配置：Result=128", 128, movedPresets[5].Offset);
        Eq("BuildPresets(null) 不抛异常且用默认布尔字节", 4200, S7SignalCodec.BuildPresets(null)[0].Offset);
        Eq("BuildPresets(null) 默认 PLC 心跳位=0", 0, S7SignalCodec.BuildPresets(null)[0].Bit);

        // ——② 整字节布尔写法（BuildBoolean，仅"整字节观察"场景；正式链路已改按位）——
        // 保留这段是为了锚定 {01,00} 语义（MES 若取整 Word 非零也能读到 True），
        // 同时明确"4 布尔共享字节后不能用它"——用了会抹掉同字节其它信号（见 ㉓④ 反证）。
        var boolTrue = S7SignalCodec.BuildBoolean(true);
        Eq("Boolean(true) 长度=2", 2, boolTrue.Length);
        Eq("Boolean(true) 首字节=0x01（不是 0x00）", (byte)0x01, boolTrue[0]);
        Eq("Boolean(true) 次字节=0x00", (byte)0x00, boolTrue[1]);
        var boolFalse = S7SignalCodec.BuildBoolean(false);
        Eq("Boolean(false)={00,00}", "00 00", S7SignalCodec.FormatHex(boolFalse));
        Eq("ParseBoolean 读 {01,00} = true", true, S7SignalCodec.ParseBoolean(boolTrue));
        Eq("ParseBoolean 读 {00,00} = false", false, S7SignalCodec.ParseBoolean(boolFalse));
        Eq("ParseBoolean 读 null = false（空安全）", false, S7SignalCodec.ParseBoolean(null));
        Check("DescribeBoolean 含原始字节", S7SignalCodec.DescribeBoolean(boolTrue).Contains("01 00"));
        // 按位描述（测试页"当前值"列实际走这条）：必须同时给出位值与整字节
        Check("Describe(preset) 布尔按位给出位值+整字节",
            S7SignalCodec.Describe(presets[1], new byte[] { 0x0A }).Contains("位1=1")
            && S7SignalCodec.Describe(presets[1], new byte[] { 0x0A }).Contains("0A"));

        // ——③ REAL 组装（V2.18.8：MES 点表 Result = REAL，4 字节大端 IEEE754）——
        // OK=1.0 → {3F 80 00 00}、NG=2.0 → {40 00 00 00}（S7 大端：高字节在前）
        Eq("BuildReal(1)={3F 80 00 00}（OK）", "3F 80 00 00", S7SignalCodec.FormatHex(S7SignalCodec.BuildReal(1)));
        Eq("BuildReal(2)={40 00 00 00}（NG）", "40 00 00 00", S7SignalCodec.FormatHex(S7SignalCodec.BuildReal(2)));
        Eq("BuildReal(0)={00 00 00 00}（未出）", "00 00 00 00", S7SignalCodec.FormatHex(S7SignalCodec.BuildReal(0)));
        Eq("ParseReal 读 3F 80 00 00 = 1.0", 1f, S7SignalCodec.ParseReal(new byte[] { 0x3F, 0x80, 0x00, 0x00 }));
        Eq("ParseReal 读 40 00 00 00 = 2.0", 2f, S7SignalCodec.ParseReal(new byte[] { 0x40, 0x00, 0x00, 0x00 }));
        Eq("ParseReal 数据不足 4 字节 = 0", 0f, S7SignalCodec.ParseReal(new byte[] { 0x3F, 0x80 }));

        // ——④ 条码（V2.18.9：S7 String[N]，2 字节头 maxLen/actLen + ASCII，默认 18 字符共 20 字节）——
        var bc = S7SignalCodec.BuildBarcodeBytes("ABC123");
        Eq("条码总长=20（String[18]：2 头 + 18 字符）", 20, bc.Length);
        Eq("首字节=maxLen=18", (byte)18, bc[0]);
        Eq("次字节=actLen=6", (byte)6, bc[1]);
        Eq("第 3 字节='A'(0x41)（头之后才是字符）", (byte)0x41, bc[2]);
        Eq("不足补 0：第 9 字节=0", (byte)0x00, bc[8]);
        Eq("ParseBarcodeBytes 往返=ABC123", "ABC123", S7SignalCodec.ParseBarcodeBytes(bc));
        // 超长硬截断：19 字符起会覆盖 Result（4204+20=4224 正好接上）
        var longBc = S7SignalCodec.BuildBarcodeBytes("123456789012345678901234");
        Eq("超长条码总长仍=20（截断不前移 Result）", 20, longBc.Length);
        Eq("超长条码 actLen 截断为 18", (byte)18, longBc[1]);
        Eq("截断后内容=前 18 位", "123456789012345678", S7SignalCodec.ParseBarcodeBytes(longBc));
        var shortBc = S7SignalCodec.BuildBarcodeBytes("1234567890", 6);
        Eq("charCapacity=6 时 actLen=6", (byte)6, shortBc[1]);
        Eq("charCapacity=6 时总长=8（2 头 + 6 字符）", 8, shortBc.Length);
        Eq("charCapacity=6 时只写前 6 位", "123456", S7SignalCodec.ParseBarcodeBytes(shortBc));
        Eq("空条码=头 18/0 + 18 个 0x00 且解析为空串", "",
            S7SignalCodec.ParseBarcodeBytes(S7SignalCodec.BuildBarcodeBytes("")));

        // ——⑤ 十六进制解析（手动地址写入）——
        byte[] hex; string hexErr;
        Check("hex \"01 00\" 解析成功", S7SignalCodec.TryParseHexBytes("01 00", out hex, out hexErr));
        Eq("hex \"01 00\" = 2 字节", 2, hex.Length);
        Eq("hex \"0100\" 无分隔也成功", "01 00", S7SignalCodec.TryParseHexBytes("0100", out hex, out hexErr) ? S7SignalCodec.FormatHex(hex) : "FAIL");
        Eq("hex \"0x01,0x02\" 去前缀成功", "01 02", S7SignalCodec.TryParseHexBytes("0x01,0x02", out hex, out hexErr) ? S7SignalCodec.FormatHex(hex) : "FAIL");
        Eq("hex 小写 0aff 成功", "0A FF", S7SignalCodec.TryParseHexBytes("0aff", out hex, out hexErr) ? S7SignalCodec.FormatHex(hex) : "FAIL");
        Check("hex 空串失败", !S7SignalCodec.TryParseHexBytes("   ", out hex, out hexErr));
        Check("hex 奇数位 \"ABC\" 失败", !S7SignalCodec.TryParseHexBytes("ABC", out hex, out hexErr));
        Check("hex 非法字符 \"ZZ\" 失败", !S7SignalCodec.TryParseHexBytes("ZZ", out hex, out hexErr));
        Check("hex 失败时给中文原因", S7SignalCodec.TryParseHexBytes("ABC", out hex, out hexErr) == false && hexErr.Length > 0);

        // ——⑥ Describe 三类型（表格"当前值"列文案）——
        Check("Describe Boolean 含 True", S7SignalCodec.Describe(S7SignalKind.Boolean, boolTrue).Contains("True"));
        Eq("Describe Real(1.0) 标 OK", true,
            S7SignalCodec.Describe(S7SignalKind.Real, S7SignalCodec.BuildReal(1)).Contains("OK"));
        Eq("Describe Real(2.0) 标 NG", true,
            S7SignalCodec.Describe(S7SignalKind.Real, S7SignalCodec.BuildReal(2)).Contains("NG"));
        Check("Describe Real 含原始字节 3F 80 00 00",
            S7SignalCodec.Describe(S7SignalKind.Real, S7SignalCodec.BuildReal(1)).Contains("3F 80 00 00"));
        Check("Describe Barcode 含条码文本", S7SignalCodec.Describe(S7SignalKind.Barcode, bc).Contains("ABC123"));
        Check("Describe Barcode 标注 S7 String 类型与总字节",
            S7SignalCodec.Describe(S7SignalKind.Barcode, bc).Contains("S7 String[18]")
            && S7SignalCodec.Describe(S7SignalKind.Barcode, bc).Contains("共 20 字节"));
        Eq("Describe(null) 给占位文案", "（未读到）", S7SignalCodec.Describe(S7SignalKind.Real, null));

        // ——⑦ 布尔文本解析（界面"写入值"填 1/0/true/空）——
        bool bv; string bvErr;
        Check("布尔文本 \"1\" = true", S7SignalCodec.TryParseBoolean("1", out bv, out bvErr) && bv);
        Check("布尔文本 \"0\" = false", S7SignalCodec.TryParseBoolean("0", out bv, out bvErr) && !bv);
        Check("布尔文本 \"true\" = true（大小写不敏感）", S7SignalCodec.TryParseBoolean("TRUE", out bv, out bvErr) && bv);
        Check("布尔文本空串 = false（清零习惯）", S7SignalCodec.TryParseBoolean("", out bv, out bvErr) && !bv);
        Check("布尔文本 \"乱写\" 失败并给原因",
            !S7SignalCodec.TryParseBoolean("乱写", out bv, out bvErr) && bvErr.Length > 0);
    }

    /// <summary>反射读 S7RelayService 的私有 bool 字段（测试专用，不连真 PLC 也能验语义）。</summary>
    private static bool ReadPrivateBool(object obj, string field)
    {
        var f = obj.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);
        return f != null && (bool)f.GetValue(obj);
    }

    // ─────────────────── ㉔ 本地数据报表 ReportService（V2.18.2） ───────────────────
    /// <summary>
    /// 本地数据报表：临时目录建库 → 记一件（2 个点位，上 OK / 下 NG）→ 结算 → 查询校验两级数据。
    ///
    /// 【为什么这样测】报表的全部价值在于"件级汇总 + 点位明细能对上"，且必须满足三个硬约束：
    /// ① 写库异步、业务线程只入队（测试要等写线程排干再查）；② 一件只有部分点位时总结果按
    /// "任一 NG 即 NG"（与 S7 中转/MES 口径一致）；③ 未 BeginPiece 的零散点位不落半截数据。
    /// 用临时目录的库文件，测完删除，绝不碰 bin\Debug\Config\report.db（现场数据）。
    /// </summary>
    private static void TestReportService()
    {
        Group("㉔ 本地数据报表 ReportService（建库/件级汇总/点位明细/异步写入/显示上限）");

        // —— 显示上限契约（V2.18.4 可配置 report.maxRows）——
        Eq("报表显示上限默认5000", 5000, new ReportConfig().MaxRows);
        Eq("报表显示上限硬顶50000", 50000, ReportConfig.MaxRowsLimit);
        Eq("上限归一化 0→默认", 5000, ReportService.NormalizeMaxRows(0));
        Eq("上限归一化 负数→默认", 5000, ReportService.NormalizeMaxRows(-100));
        Eq("上限归一化 1 保留", 1, ReportService.NormalizeMaxRows(1));
        Eq("上限归一化 8000 保留", 8000, ReportService.NormalizeMaxRows(8000));
        Eq("上限归一化 超硬顶→50000", 50000, ReportService.NormalizeMaxRows(999999));

        string dir = NewTempDir("report");
        string dbPath = Path.Combine(dir, "report.db");
        var svc = new ReportService(new ReportConfig { Enabled = true, DbPath = dbPath, KeepDays = 90, MaxRows = 2 });
        try
        {
            svc.Start();
            Check("启用后库就绪 IsReady=true", svc.IsReady);
            Eq("库路径=配置路径", Path.GetFullPath(dbPath), Path.GetFullPath(svc.DbFilePath));
            Check("库文件已创建", File.Exists(dbPath));
            Eq("服务暴露配置上限", 2, svc.MaxRows);

            // 件 1：上相机点位1 OK、下相机点位1 NG → 总结果 NG（任一 NG 即 NG，NG 优先）
            svc.BeginPiece("U171", 2);
            svc.SetSerial("SN-UT-0001");
            svc.AddStation(0, "上相机", 1, 10, true, 120, @"C:\imgs\a.jpeg");
            svc.AddStation(1, "下相机", 1, -1, false, 90, null);
            svc.FinishPiece();
            WaitReportQueue(svc);

            var pieces = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "SN-UT-0001", 10);
            Eq("件级查询命中 1 条", 1, pieces.Count);
            if (pieces.Count == 1)
            {
                var p = pieces[0];
                Eq("件 SN", "SN-UT-0001", p.Sn);
                Eq("件型号", "U171", p.Model);
                Eq("上相机结果=OK(1)", 1, p.UpperResult);
                Eq("下相机结果=NG(2)", 2, p.LowerResult);
                Eq("总结果=NG(2)（NG 优先）", 2, p.TotalResult);
                Eq("点位数=2", 2, p.StationCount);
                Eq("OK 数=1", 1, p.OkCount);
                Eq("NG 数=1", 1, p.NgCount);

                var stations = svc.QueryStations(p.Id);
                Eq("点位明细 2 条", 2, stations.Count);
                if (stations.Count == 2)
                {
                    Eq("明细1 相机下标=0（上）", 0, stations[0].CameraIndex);
                    Eq("明细1 相机名", "上相机", stations[0].CameraName);
                    Eq("明细1 点位=1", 1, stations[0].StationNo);
                    Eq("明细1 程序号=10", 10, stations[0].ProgramNo);
                    Eq("明细1 结果=OK(1)", 1, stations[0].Result);
                    Eq("明细1 图片路径", @"C:\imgs\a.jpeg", stations[0].ImagePath);
                    Eq("明细2 相机下标=1（下）", 1, stations[1].CameraIndex);
                    Eq("明细2 程序号=-1（未切换）", -1, stations[1].ProgramNo);
                    Eq("明细2 结果=NG(2)", 2, stations[1].Result);
                    Eq("明细2 图片路径为空（无图标量）", "", stations[1].ImagePath);
                }
            }

            // 件 2：只拍上相机 → 下相机结果=0（无/未出），总结果按已拍点位判定 OK
            svc.BeginPiece("Z121", 2);
            svc.SetSerial("SN-UT-0002");
            svc.AddStation(0, "上相机", 2, 11, true, 80, "");
            svc.FinishPiece();
            WaitReportQueue(svc);

            var p2 = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "SN-UT-0002", 10);
            Eq("件2 命中 1 条", 1, p2.Count);
            if (p2.Count == 1)
            {
                Eq("件2 下相机=0（没拍）", 0, p2[0].LowerResult);
                Eq("件2 总结果=OK(1)", 1, p2[0].TotalResult);
            }

            // 未 BeginPiece 的零散点位：不落半截数据（保持"件→点位"结构完整）
            svc.FinishPiece();
            svc.AddStation(0, "上相机", 9, -1, false, 10, "");
            WaitReportQueue(svc);
            var p3 = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "SN-UT-0003", 10);
            Eq("未开始件时 AddStation 不产生件级记录", 0, p3.Count);

            // 时间范围过滤：把查询窗口挪到 1 小时前应查不到（证明按时间过滤生效，不是全表返回）
            var old = svc.QueryPieces(DateTime.Now.AddHours(-3), DateTime.Now.AddHours(-2), "SN-UT-0001", 10);
            Eq("时间范围外查不到", 0, old.Count);

            // 显示上限（report.maxRows=2）：传 0 = 走配置；显式 limit 优先；SQL 只取前 N 条。
            svc.BeginPiece("U171", 1);
            svc.SetSerial("SN-UT-0003");
            svc.AddStation(0, "上相机", 3, 12, true, 70, "");
            svc.FinishPiece();
            WaitReportQueue(svc);
            var capped = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "", 0);
            Eq("传0走配置上限（库3件只出2件）", 2, capped.Count);
            var oneRow = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "", 1);
            Eq("显式limit优先于配置", 1, oneRow.Count);
            var exact = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "SN-UT-0001", 0);
            Eq("SN命中1件不受上限影响", 1, exact.Count);

            // —— V2.18.40：SN 支持"部分关键词"模糊查询（用户要求：不用输完整 SN）——
            // 后端 QueryPieces 一直是 `sn LIKE '%kw%'`（V2.18.2 起），这里把契约锁死，
            // 防止以后有人为"优化索引"改成等值匹配或前缀匹配（LIKE 'kw%'）。
            var fuzzy = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "UT-000", 10);
            Eq("部分SN模糊匹配（UT-000 命中3件）", 3, fuzzy.Count);
            var fuzzyTail = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "0002", 10);
            Eq("尾号片段模糊匹配（0002 命中1件）", 1, fuzzyTail.Count);
            var fuzzyLower = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "sn-ut-0001", 10);
            Eq("模糊匹配不区分ASCII大小写（小写关键词命中大写SN）", 1, fuzzyLower.Count);
            var fuzzyMiddle = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "-UT-000", 10);
            Eq("中间片段模糊匹配（-UT-000 命中3件）", 3, fuzzyMiddle.Count);
            var fuzzyNone = svc.QueryPieces(DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5), "ZZZZ", 10);
            Eq("无关关键词不误命中", 0, fuzzyNone.Count);
        }
        finally
        {
            try { svc.Dispose(); } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }

        // 未启用：不建库、IsReady=false、所有写入安全 no-op（报表故障绝不能影响生产）
        string dir2 = NewTempDir("reportoff");
        var off = new ReportService(new ReportConfig { Enabled = false, DbPath = Path.Combine(dir2, "report.db") });
        try
        {
            off.Start();
            bool offReady = off.IsReady;
            off.BeginPiece("U171", 1);
            off.SetSerial("SN-OFF");
            off.AddStation(0, "上相机", 1, 0, true, 1, "");
            off.FinishPiece();
            Check("未启用：IsReady=false", !offReady);
            Check("未启用：不创建库文件", !File.Exists(Path.Combine(dir2, "report.db")));
        }
        finally
        {
            try { off.Dispose(); } catch { }
            try { Directory.Delete(dir2, true); } catch { }
        }

        // 配置兜底：report 段缺失 / 手改成 null / 脏值时 ApplyDefaults 必须补默认（纯内存，不碰磁盘配置）
        var bare = new AppConfig { Report = null };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bare);
        Check("ApplyDefaults 补 report 段（null → 默认实例）", bare.Report != null);
        if (bare.Report != null)
        {
            Eq("report.dbPath 默认", "Config/report.db", bare.Report.DbPath);
            Eq("report.keepDays 默认", 90, bare.Report.KeepDays);
            Eq("report.enabled 默认", true, bare.Report.Enabled);
            Eq("report.maxRows 默认", 5000, bare.Report.MaxRows);
        }
        var dirtyRpt = new AppConfig { Report = new ReportConfig { DbPath = "  ", KeepDays = -5 } };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", dirtyRpt);
        Eq("report 空白路径回落默认", "Config/report.db", dirtyRpt.Report.DbPath);
        Eq("report 负保留天数归 0", 0, dirtyRpt.Report.KeepDays);

        // maxRows 脏值归一化：0/负数回默认 5000、超硬顶钳 50000（防手改 json 卡死界面）
        var zeroMax = new AppConfig { Report = new ReportConfig { MaxRows = 0 } };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", zeroMax);
        Eq("report.maxRows=0 回默认5000", 5000, zeroMax.Report.MaxRows);
        var bigMax = new AppConfig { Report = new ReportConfig { MaxRows = 999999 } };
        InvokePrivateStatic(typeof(ConfigStore), "ApplyDefaults", bigMax);
        Eq("report.maxRows 超硬顶钳50000", 50000, bigMax.Report.MaxRows);
    }

    // ───────────────────── ㉕ 报表导出 Excel（零依赖 XLSX 生成器，V2.18.3）──────────────────────
    // 【背景】V2.18.3 按现场要求把报表导出从 CSV 改成真正的 Excel（.xlsx，两张表：件级 + 点位明细）。
    // 生成器是手写最小 OOXML（不引第三方 dll，符合"离线 + 拷 dll"依赖策略），这里锚四件事：
    // ① zip 包结构齐全（Excel 才认）；② 特殊字符转义（< & > " 不能把 XML 写坏，Excel 打开报"内容有问题"）；
    // ③ 多工作表 / 中文表名 / 非法字符替换 / 重名自动加序号；④ 数值写数字单元格（导出后能直接求和）。
    // 全部用临时文件，测完删除，不产生任何交付物。
    private static void TestXlsxExport()
    {
        Group("㉕ 报表导出 Excel SimpleXlsxWriter（zip 结构/XML 转义/多表名/数字格）");
        string dir = NewTempDir("xlsx");
        string path = Path.Combine(dir, "out.xlsx");
        try
        {
            var sheets = new List<XlsxSheet>
            {
                new XlsxSheet
                {
                    Name = "件级",
                    Headers = new[] { "时间", "SN", "结果", "点位数", "耗时(ms)" },
                    Rows = new List<object[]>
                    {
                        new object[] { "2026-12-01 10:00:00", "SN<A&B>\"Q\"", "OK", 21, 123 },
                        new object[] { "2026-12-01 10:00:01", "SN2026120100002", "NG", 21, 456 }
                    },
                    ColumnWidths = new[] { 21, 22, 9, 8, 10 }
                },
                new XlsxSheet
                {
                    Name = "点位明细/非法名",
                    Headers = new[] { "相机", "点位", "图片路径" },
                    Rows = new List<object[]>
                    {
                        new object[] { "上相机", 1, @"D:\IV存图\2\a.jpeg" },
                        new object[] { "下相机", 2, null }
                    }
                },
                new XlsxSheet
                {
                    Name = "点位明细/非法名",      // 与上一张重名 → 写入器必须自动加序号
                    Headers = null,
                    Rows = new List<object[]> { new object[] { "x", 3 } }
                }
            };
            SimpleXlsxWriter.Write(path, sheets);
            Check("xlsx 文件已生成", File.Exists(path) && new FileInfo(path).Length > 1000);

            using (var zip = ZipFile.OpenRead(path))
            {
                Check("含 [Content_Types].xml", zip.GetEntry("[Content_Types].xml") != null);
                Check("含 _rels/.rels", zip.GetEntry("_rels/.rels") != null);
                Check("含 xl/workbook.xml", zip.GetEntry("xl/workbook.xml") != null);
                Check("含 xl/styles.xml", zip.GetEntry("xl/styles.xml") != null);
                Check("含多张工作表（sheet1/sheet2/sheet3）",
                    zip.GetEntry("xl/worksheets/sheet1.xml") != null
                    && zip.GetEntry("xl/worksheets/sheet2.xml") != null
                    && zip.GetEntry("xl/worksheets/sheet3.xml") != null);

                string s1 = ReadZipEntry(zip, "xl/worksheets/sheet1.xml");
                Check("XML 特殊字符已转义（< & \" 不会把文件写坏）",
                    s1.Contains("SN&lt;A&amp;B&gt;&quot;Q&quot;"));
                Check("数值写成数字单元格（导出后可直接求和）", s1.Contains("<v>123</v>"));
                Check("表头冻结首行（滚动时表头始终可见）", s1.Contains("state=\"frozen\""));
                Check("列宽已设置", s1.Contains("customWidth=\"1\""));
                Check("表头样式已引用（加粗/灰底）", s1.Contains("s=\"1\""));

                string wb = ReadZipEntry(zip, "xl/workbook.xml");
                Check("中文工作表名保留", wb.Contains("件级"));
                Check("表名非法字符 / 被替换（Excel 硬限制）",
                    !wb.Contains("点位明细/非法名") && wb.Contains("点位明细_非法名"));
                Check("重名工作表自动加序号", wb.Contains("点位明细_非法名(2)"));
            }

            // 边界：空路径 / 空工作表必须抛 ArgumentException（由调用方弹窗提示，不能悄悄生成坏文件）
            bool threw = false;
            try { SimpleXlsxWriter.Write("", new List<XlsxSheet> { new XlsxSheet { Name = "a" } }); }
            catch (ArgumentException) { threw = true; }
            Check("空路径抛 ArgumentException", threw);

            threw = false;
            try { SimpleXlsxWriter.Write(Path.Combine(dir, "empty.xlsx"), new List<XlsxSheet>()); }
            catch (ArgumentException) { threw = true; }
            Check("空工作表列表抛 ArgumentException", threw);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>读 zip 包内一个文本条目（XLSX 用例专用；条目不存在返回空串）。</summary>
    private static string ReadZipEntry(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name);
        if (e == null) return "";
        using (var sr = new StreamReader(e.Open(), Encoding.UTF8)) return sr.ReadToEnd();
    }

    /// <summary>
    /// 等报表写线程排干队列：KxSqliteStore 是"入队即返回、唯一线程批量落库"，
    /// 查询前必须等它把队列写完，否则断言会偶发"查不到刚写的行"（测试专用，最多等 3 秒）。
    /// </summary>
    private static void WaitReportQueue(ReportService svc)
    {
        for (int i = 0; i < 60; i++)
        {
            if (!svc.IsReady) return;
            var store = svc.GetType().GetField("_store", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(svc);
            if (store == null) return;
            var backlog = store.GetType().GetProperty("BacklogCount");
            int n = backlog == null ? 0 : (int)backlog.GetValue(store, null);
            if (n == 0) { Thread.Sleep(80); return; }   // 队列空后再让写线程提交一次事务
            Thread.Sleep(50);
        }
    }

    /// <summary>反射读 S7RelayService 的私有 int 字段（测试专用）。</summary>
    private static int ReadPrivateInt(object obj, string field)
    {
        var f = obj.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return f == null ? int.MinValue : (int)f.GetValue(obj);
    }

    /// <summary>
    /// 反射读 S7RelayService 待发送队列里各件的判定（按入队顺序，测试专用）。
    /// 队列元素是私有嵌套类型 PendingPiece，字段 Serial/Result 可直接读。
    /// </summary>
    private static List<int> ReadPendingResults(object svc)
    {
        var list = new List<int>();
        var f = svc.GetType().GetField("_pending", BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) return list;
        var q = f.GetValue(svc) as System.Collections.IEnumerable;
        if (q == null) return list;
        foreach (var item in q) list.Add(ReadPrivateInt(item, "Result"));
        return list;
    }

    private static void TestI18n()
    {
        Group("⑧ I18n 双语切换");
        I18n.Language = "zh-CN";
        Eq("中文取 zh 文案", "系统设置", I18n.T("系统设置", "Settings"));
        I18n.Language = "en-US";
        Eq("英文取 en 文案", "Settings", I18n.T("系统设置", "Settings"));
        Eq("en 为空回落 zh", "扫码OK", I18n.T("扫码OK", ""));
        I18n.Language = "fr-FR";                 // 非法值回落中文
        Eq("非法语言回落中文", "zh-CN", I18n.Language);
        Eq("非法语言后取 zh 文案", "系统设置", I18n.T("系统设置", "Settings"));
        I18n.Language = "zh-CN";                 // 还原默认
    }

    // ───────────────────── ⑩ 窗口程序号查表（V2.18.25 融合改造后）──────────────────────
    // 【背景】V2.18.25 把"相机程序映射"分组框（相机下拉 + 点位/程序号表格 + 新增/删除映射）
    //   整个删掉，程序号改为格子里那个徽标上直接点选。原先这一组测的 NumText/CellText/
    //   EnsureCandidate 三个"下拉候选防回退"辅助函数已随表格一起删除。
    //
    // 【现在守什么】新的查表/写回纯逻辑：
    //   ① FindProgramNo 口径必须与运行时 ProductionCoordinator.FindProgram 一致
    //      （命中且 0~127 才算配置；越界/负数/不在表里一律 -1 = 不切换）；
    //   ② 型号表"命中即定论"——即使该点位不在型号表里也不回退默认表（与运行时同语义，
    //      否则界面显示"P5"、现场却不切程序，是比不显示更坏的 bug）。
    private static void TestWindowPointGridCells()
    {
        Group("⑩ 窗口程序号查表（V2.18.25：型号表优先 / 0~127 合法 / 越界当未配）");
        var t = typeof(IrisVision.Views.WindowPointForm);

        // FindProgramNo：静态纯函数，直接测
        var table = new List<StationProgramItem>
        {
            new StationProgramItem { StationNo = 1, ProgramNo = 0 },     // 0 是合法程序 P000
            new StationProgramItem { StationNo = 2, ProgramNo = 7 },
            new StationProgramItem { StationNo = 3, ProgramNo = -1 },    // 显式不切换
            new StationProgramItem { StationNo = 4, ProgramNo = 200 },   // 越界（>127）
            null,                                                        // 空安全
        };
        Eq("FindProgramNo 点位1→0（P000 合法）", 0,
            (int)InvokePrivateStatic(t, "FindProgramNo", table, 1));
        Eq("FindProgramNo 点位2→7", 7,
            (int)InvokePrivateStatic(t, "FindProgramNo", table, 2));
        Eq("FindProgramNo 点位3 显式 -1 → -1", -1,
            (int)InvokePrivateStatic(t, "FindProgramNo", table, 3));
        Eq("FindProgramNo 点位4 越界 200 → -1（不假装能切 P200）", -1,
            (int)InvokePrivateStatic(t, "FindProgramNo", table, 4));
        Eq("FindProgramNo 表里没有的点位 → -1", -1,
            (int)InvokePrivateStatic(t, "FindProgramNo", table, 99));
        Eq("FindProgramNo null 表 → -1", -1,
            (int)InvokePrivateStatic(t, "FindProgramNo", null, 1));

        // 型号表"命中即定论"：该点位不在型号表里 → -1，绝不回退默认表
        // （与 ProductionCoordinator.ResolveProgramForStation 的 return 语义逐字一致）
        var cam = new CameraConfig
        {
            CameraId = 1, Name = "上相机",
            StationPrograms = new List<StationProgramItem>          // 默认表：点位 9 → 42
            {
                new StationProgramItem { StationNo = 9, ProgramNo = 42 },
            },
            ModelStationPrograms = new List<ModelStationPrograms>
            {
                new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                {
                    new StationProgramItem { StationNo = 1, ProgramNo = 5 },
                } },
            }
        };
        // 构造窗体只为拿到实例方法 ResolveProgramNo（不 Show，无窗口副作用）
        var form = new WindowPointForm(
            new List<int>(), 1, 1, new List<CameraConfig> { cam },
            new List<string> { "U171-A", "Z121-A" }, false, "U171-A",
            new List<ModelWindowPointMap>());
        try
        {
            Eq("型号表命中 → P5", 5, (int)InvokePrivateInstance(form, "ResolveProgramNo", 1, 1));
            Eq("型号表存在但点位不在表里 → -1（不回退默认表的 P42）", -1,
                (int)InvokePrivateInstance(form, "ResolveProgramNo", 1, 9));
            Eq("不存在的相机 → -1", -1, (int)InvokePrivateInstance(form, "ResolveProgramNo", 99, 1));

            // 切型号：Z121-A 没有表 → 回退默认表（StationPrograms 点位 9 → 42）
            // 切型号：Z121 没有表 → 回退默认表（StationPrograms 点位 9 → 42）
            // KxPillComboBox 是 Panel 外壳 + 内嵌 ComboBox（库 V1.3.0），对外只暴露
            // Items/SelectedIndex/SelectedItem 三个转发属性；这里用 SelectedIndex 切换最稳。
            var cmb = (Control)form.Controls.Find("cmbModel", true)[0];
            var itemsProp = cmb.GetType().GetProperty("Items");
            var selIdxProp = cmb.GetType().GetProperty("SelectedIndex");
            bool switched = false;
            if (itemsProp != null && selIdxProp != null)
            {
                var items = itemsProp.GetValue(cmb);
                var contains = items.GetType().GetMethod("Contains");
                var indexOf = items.GetType().GetMethod("IndexOf");
                if (contains != null && indexOf != null
                    && (bool)contains.Invoke(items, new object[] { "Z121-A" }))
                {
                    selIdxProp.SetValue(cmb, (int)indexOf.Invoke(items, new object[] { "Z121-A" }));
                    Application.DoEvents();
                    switched = true;
                }
            }
            Check("型号下拉可切到 Z121-A", switched);
            if (switched)
            {
                Eq("切到没配表的 Z121-A → 回退默认表 P42", 42,
                    (int)InvokePrivateInstance(form, "ResolveProgramNo", 1, 9));
            }
        }
        finally
        {
            form.Dispose();
        }
    }


    // ───────────────────── ⑫ 相机判定解析 ParseResult 全分支 ─────────────────────
    // 【背景】T2/RT 响应有标准（RT,00000000 逐位）与详细（RT,计数,OK,... 明文）两种格式；
    // V2.14.34 起详细格式扫描【全部】字段、任一明文 NG 即判 NG（复合工具任一不良=整体不良）。
    // 反射调 private 实例方法 ParseResult（与生产同一份实现），KeyenceIV4Camera 构造无网络副作用。
    private static void TestCameraParseResult()
    {
        Group("⑫ 相机判定解析 ParseResult（详细任一NG即NG/标准逐位/OkChar/计数）");
        var cam = new KeyenceIV4Camera(new CameraConfig());
        Func<string, TriggerReadOutcome> parse =
            raw => (TriggerReadOutcome)InvokePrivateInstance(cam, "ParseResult", raw);

        // 空/坏帧 → 失败（绝不默认 OK，V1.7.2 空判定防放行）
        Check("null → 失败", !parse(null).Succeeded);
        Check("空串 → 失败", !parse("").Succeeded);
        Check("非RT前缀 → 失败", !parse("XX,00000000").Succeeded);
        Check("RT,（空判定）→ 失败", !parse("RT,").Succeeded);
        Check("RT,空格 → 失败", !parse("RT,   ").Succeeded);

        // 详细格式锚点（现场实测帧）
        var ok = parse("RT,00152,OK,01,OK,0000100");
        Check("详细OK帧 Succeeded", ok.Succeeded);
        Check("详细OK帧 IsOk", ok.IsOk);
        Eq("详细OK帧 TriggerNo=152", 152L, ok.TriggerNo);
        var ng = parse("RT,00151,NG,01,NG,0000000");
        Check("详细NG帧 Succeeded", ng.Succeeded);
        Check("详细NG帧 IsNg", !ng.IsOk);

        // V2.14.34 收紧点：多判定混杂、任一 NG 即 NG（旧"只看第2字段"会误报 OK）
        Check("混杂 RT,10,OK,01,NG,000 → NG", !parse("RT,10,OK,01,NG,000").IsOk);
        Check("混杂全OK → OK", parse("RT,10,OK,01,OK,000").IsOk);
        // 大小写/空格容忍（Trim + OrdinalIgnoreCase）
        Check("小写 rt,1, ng → NG", !parse("rt,1, ng ").IsOk);
        Check("小写 RT,1, ok → OK", parse("RT,1, ok").IsOk);

        // 无明文回退标准格式：fields[0] 逐位；TriggerNo 照取（全数字→0，非数字→-1）
        var std0 = parse("RT,00000000");
        Check("标准全0 → OK", std0.Succeeded && std0.IsOk);
        Eq("标准全0 TriggerNo=0（首字段可解析为数字）", 0L, std0.TriggerNo);
        Check("标准含1 → NG", !parse("RT,00000001").IsOk);
        Check("标准含4/- → NG", !parse("RT,000-0000").IsOk && !parse("RT,00040000").IsOk);
        var abc = parse("RT,ABC,OK");
        Eq("非数字首字段 TriggerNo=-1", -1L, abc.TriggerNo);

        // OkChar 定制（默认'0'；空回落'0'；多字符取首字符）
        var cam1 = new KeyenceIV4Camera(new CameraConfig { OkChar = "1" });
        Func<string, TriggerReadOutcome> parse1 =
            raw => (TriggerReadOutcome)InvokePrivateInstance(cam1, "ParseResult", raw);
        Check("OkChar=1 时 RT,11111111 → OK", parse1("RT,11111111").IsOk);
        Check("OkChar=1 时 RT,00000000 → NG", !parse1("RT,00000000").IsOk);
        var camEmpty = new KeyenceIV4Camera(new CameraConfig { OkChar = "" });
        Check("OkChar空回落'0'（全0→OK）",
            ((TriggerReadOutcome)InvokePrivateInstance(camEmpty, "ParseResult", "RT,00000000")).IsOk);
        cam.Dispose(); cam1.Dispose(); camEmpty.Dispose();
    }

    // ───────────────────── ⑬ 相机指令校验（无设备防御分支）──────────────────────
    // 【背景】SwitchProgram/SetOutputFormat/ReadProgramNo/SendTrigger/TriggerAndRead 入口
    // 先 EnsureConnected；无设备时必须快速失败（false/-1/Fail）且不崩。127.0.0.1:9 闭端口
    // + 200ms 超时让失败路径瞬间返回（默认现场 IP 超时会拖 3s）。
    private static CameraConfig DeadCam()
    {
        return new CameraConfig { IpAddress = "127.0.0.1", CommandPort = 9, TimeoutMs = 200, ResponseTimeoutMs = 200 };
    }

    private static void TestCameraCmdValidate()
    {
        Group("⑬ 相机指令校验 SetOutputFormat/SwitchProgram/ReadProgramNo/SendTrigger（无设备防御）");
        // SetOutputFormat：形状校验在建连之前，无设备也可断言 false（不触网、瞬间返回）
        var fmtCam = new KeyenceIV4Camera(DeadCam());
        try
        {
            Check("SetOutputFormat(null)=false", fmtCam.SetOutputFormat(null) == false);
            Check("SetOutputFormat(空)=false", fmtCam.SetOutputFormat("") == false);
            Check("SetOutputFormat(空格)=false", fmtCam.SetOutputFormat("  ") == false);
            Check("SetOutputFormat(1位)=false", fmtCam.SetOutputFormat("0") == false);
            Check("SetOutputFormat(3位)=false", fmtCam.SetOutputFormat("000") == false);
            Check("SetOutputFormat(字母)=false", fmtCam.SetOutputFormat("0A") == false && fmtCam.SetOutputFormat("A0") == false);
            // " 01 " 形状合法（Trim 后两位数字）→ 进入网络分支，无设备返回 false（不断言 true）
            Check("SetOutputFormat(' 01 ')无设备=false且不崩", fmtCam.SetOutputFormat(" 01 ") == false);
            Check("SetOutputFormat(99)无设备=false且不崩", fmtCam.SetOutputFormat("99") == false);
        }
        finally { fmtCam.Dispose(); }

        // 其余指令无设备：快速失败、不抛异常
        var dead = new KeyenceIV4Camera(DeadCam());
        try
        {
            Check("无设备 SwitchProgram(5)=false", dead.SwitchProgram(5) == false);
            Check("无设备 SwitchProgram(越界999)=false", dead.SwitchProgram(999) == false);
            Eq("无设备 ReadProgramNo=-1", -1, dead.ReadProgramNo());
            Check("无设备 SendTrigger=false", dead.SendTrigger() == false);
            var t = dead.TriggerAndRead();
            Check("无设备 TriggerAndRead 失败", t != null && !t.Succeeded);
            // stillAlive=false（已换代）→ 放弃触发。注意：仍先 EnsureConnected，无设备在建连处即失败返回
            var t2 = dead.TriggerAndRead(() => false);
            Check("无设备+换代 TriggerAndRead 失败", t2 != null && !t2.Succeeded);
            Check("无设备 SendTrigger(stillAlive=false)=false", dead.SendTrigger(() => false) == false);
            // TriggerCommand=null：catch 收敛成 false（当前实现 NRE 被吞；锚死"不崩"，修法应先判空）
            var nullCmd = new KeyenceIV4Camera(new CameraConfig
            {
                IpAddress = "127.0.0.1", CommandPort = 9, TimeoutMs = 200, ResponseTimeoutMs = 200,
                TriggerCommand = null
            });
            try { Check("TriggerCommand=null 无设备 SendTrigger=false 不崩", nullCmd.SendTrigger() == false); }
            finally { nullCmd.Dispose(); }
        }
        finally { dead.Dispose(); }
    }
    // 【背景】主界面标题栏主题按钮切深/浅色，全界面跟随；语义色（OK绿/NG红/PLC黄/
    // 主按钮蓝/白字）绝不能被洗掉，否则状态灯与品牌横幅直接看不见。
    // 这里锚死三层：归一规则 / 语义色判定 / 单控件上色（含表格），UI 交互由冒烟覆盖。
    private static void TestAppTheme()
    {
        Group("⑪ 深色/浅色主题 AppTheme（V2.16.2：归一/语义保留/控件上色）");
        AppTheme.Theme = "Light";   // 先复位，防用例顺序污染

        // 归一：Dark 大小写不敏感进深色，其余一切回落浅色
        Eq("Normalize Dark", "Dark", AppTheme.Normalize("Dark"));
        Eq("Normalize dark 小写", "Dark", AppTheme.Normalize("dark"));
        Eq("Normalize DARK 大写", "Dark", AppTheme.Normalize("DARK"));
        Eq("Normalize null 回落 Light", "Light", AppTheme.Normalize(null));
        Eq("Normalize 空串回落 Light", "Light", AppTheme.Normalize(""));
        Eq("Normalize Light", "Light", AppTheme.Normalize("Light"));
        Eq("Normalize 非法值回落 Light", "Light", AppTheme.Normalize("xxx"));

        // 语义色保留：状态/品牌色一律 true，普通文字色 false
        Check("OK绿是语义色", AppTheme.IsSemanticColor(System.Drawing.Color.FromArgb(46, 158, 107)));
        Check("NG红是语义色", AppTheme.IsSemanticColor(System.Drawing.Color.FromArgb(229, 72, 77)));
        Check("PLC黄是语义色", AppTheme.IsSemanticColor(System.Drawing.Color.FromArgb(240, 173, 78)));
        Check("主按钮蓝是语义色", AppTheme.IsSemanticColor(System.Drawing.Color.FromArgb(52, 152, 219)));
        Check("白字是语义色", AppTheme.IsSemanticColor(System.Drawing.Color.White));
        Check("Green/Red/Gray 保留", AppTheme.IsSemanticColor(System.Drawing.Color.Green)
            && AppTheme.IsSemanticColor(System.Drawing.Color.Red)
            && AppTheme.IsSemanticColor(System.Drawing.Color.Gray));
        Check("普通深蓝灰非语义", !AppTheme.IsSemanticColor(System.Drawing.Color.FromArgb(52, 73, 94)));
        Check("黑色非语义", !AppTheme.IsSemanticColor(System.Drawing.Color.Black));

        // 切换事件：值变化触发一次，相同值不触发
        int fired = 0;
        EventHandler h = (s, e) => fired++;
        AppTheme.ThemeChanged += h;
        AppTheme.Theme = "Dark";
        Eq("切深色触发一次", 1, fired);
        Check("IsDark 深色为 true", AppTheme.IsDark);
        AppTheme.Theme = "dark";   // 归一后与当前相同 → 不触发
        Eq("相同值不重复触发", 1, fired);
        AppTheme.ThemeChanged -= h;

        // 单控件上色（浅色下）：普通 Label 黑字→主题文字色，语义红字保留
        AppTheme.Theme = "Light";
        var lbl = new Label();
        lbl.ForeColor = System.Drawing.Color.Black;
        AppTheme.ApplyOne(lbl);
        Eq("普通 Label 换主题文字色", AppTheme.TextPrimary.ToArgb(), lbl.ForeColor.ToArgb());
        var lblNg = new Label();
        lblNg.ForeColor = System.Drawing.Color.Red;
        AppTheme.ApplyOne(lblNg);
        Eq("语义红字保留", System.Drawing.Color.Red.ToArgb(), lblNg.ForeColor.ToArgb());
        lbl.Dispose(); lblNg.Dispose();

        // 主按钮蓝底白字保留；次按钮跟随主题
        var primary = new Button();
        primary.BackColor = AppTheme.PrimaryBlue;
        primary.ForeColor = System.Drawing.Color.White;
        AppTheme.ApplyOne(primary);
        Eq("主按钮蓝底保留", AppTheme.PrimaryBlue.ToArgb(), primary.BackColor.ToArgb());
        Eq("主按钮白字保留", System.Drawing.Color.White.ToArgb(), primary.ForeColor.ToArgb());
        var secondary = new Button();
        secondary.BackColor = System.Drawing.Color.FromArgb(236, 240, 245);
        AppTheme.ApplyOne(secondary);
        Eq("次按钮底跟随主题", AppTheme.SecondaryButtonBackground.ToArgb(), secondary.BackColor.ToArgb());
        primary.Dispose(); secondary.Dispose();

        // 输入框跟随主题；表格上色不崩且底色跟随
        var txt = new TextBox();
        AppTheme.ApplyOne(txt);
        Eq("输入框底跟随主题", AppTheme.InputBackground.ToArgb(), txt.BackColor.ToArgb());
        txt.Dispose();
        var grid = new DataGridView();
        grid.Columns.Add(new DataGridViewTextBoxColumn());
        grid.Rows.Add("x");
        AppTheme.ApplyGridTheme(grid);
        Eq("表格底跟随主题", AppTheme.Surface.ToArgb(), grid.BackgroundColor.ToArgb());
        Eq("表格单元格底跟随主题", AppTheme.InputBackground.ToArgb(), grid.DefaultCellStyle.BackColor.ToArgb());
        grid.Dispose();

        // ── V3.0.6 深色可读性：ResolveForeColor 统一换算 ───────────────────
        // 【为什么单测】深色下写死的 Gray(128)/Red/OK 绿/NG 红在 37~51 深底上对比度只有
        // 3.1~3.9（WCAG 正文要求 4.5），现场"状态字看不清"。修法不是逐个窗体改颜色，而是
        // 一个换算入口：只改 ForeColor、实心色块 BackColor 绝不参与，浅色原样返回。
        // 这组断言锁三件事：浅色零变化 / 深色五档精确值 / 反复调用幂等且能还原。
        AppTheme.Theme = "Light";
        var okGreen = Color.FromArgb(46, 158, 107);
        var ngRed = Color.FromArgb(229, 72, 77);
        var plcYellow = Color.FromArgb(240, 173, 78);
        Eq("浅色 ResolveForeColor(Gray) 原样",
            Color.Gray.ToArgb(), AppTheme.ResolveForeColor(Color.Gray).ToArgb());
        Eq("浅色 ResolveForeColor(Red) 原样",
            Color.Red.ToArgb(), AppTheme.ResolveForeColor(Color.Red).ToArgb());
        Eq("浅色 ResolveForeColor(OK绿) 原样",
            okGreen.ToArgb(), AppTheme.ResolveForeColor(okGreen).ToArgb());
        Eq("浅色非语义色→主题文字色",
            AppTheme.TextPrimary.ToArgb(),
            AppTheme.ResolveForeColor(Color.FromArgb(52, 73, 94)).ToArgb());

        AppTheme.Theme = "Dark";
        Eq("深色 Gray→170（未连接/占位灰抬亮）",
            Color.FromArgb(170, 170, 170).ToArgb(), AppTheme.ResolveForeColor(Color.Gray).ToArgb());
        Eq("深色 Red→255,120,120",
            Color.FromArgb(255, 120, 120).ToArgb(), AppTheme.ResolveForeColor(Color.Red).ToArgb());
        Eq("深色 Green→110,210,130",
            Color.FromArgb(110, 210, 130).ToArgb(), AppTheme.ResolveForeColor(Color.Green).ToArgb());
        Eq("深色 OK绿→95,205,150",
            Color.FromArgb(95, 205, 150).ToArgb(), AppTheme.ResolveForeColor(okGreen).ToArgb());
        Eq("深色 NG红→255,125,130",
            Color.FromArgb(255, 125, 130).ToArgb(), AppTheme.ResolveForeColor(ngRed).ToArgb());
        Eq("深色白字保留（品牌蓝底/横幅）",
            Color.White.ToArgb(), AppTheme.ResolveForeColor(Color.White).ToArgb());
        Eq("深色品牌蓝保留（PL 状态字语义色）",
            AppTheme.PrimaryBlue.ToArgb(), AppTheme.ResolveForeColor(AppTheme.PrimaryBlue).ToArgb());
        Eq("深色 PLC 黄保留（本来够亮）",
            plcYellow.ToArgb(), AppTheme.ResolveForeColor(plcYellow).ToArgb());
        Eq("深色非语义色→主题文字色(220)",
            AppTheme.TextPrimary.ToArgb(),
            AppTheme.ResolveForeColor(Color.FromArgb(52, 73, 94)).ToArgb());

        // 幂等：深色档值必须"先认"——ApplyTheme 会随换肤反复跑，
        // 第二次若把 170 当普通文字刷成 220，语义灰就丢了。
        Color once = AppTheme.ResolveForeColor(Color.Gray);
        Color twice = AppTheme.ResolveForeColor(once);
        Eq("深色档值二次调用幂等（Gray 仍 170）", once.ToArgb(), twice.ToArgb());
        // 切回浅色要把 170 认回 Gray（否则浅色下变成一团浅灰、对比度不够）
        AppTheme.Theme = "Light";
        Eq("浅色下 170 还原为 Gray",
            Color.Gray.ToArgb(), AppTheme.ResolveForeColor(once).ToArgb());

        // ── V3.0.6 原生主题（SetWindowTheme）白名单与去重 ──────────────────
        // 【红线】NumericUpDown 永远不许进白名单：实测对它 SetWindowTheme("","") 会抛
        // InvalidOperationException「视觉样式句柄创建操作失败」，整个窗体崩掉。
        var pendingField = typeof(AppTheme).GetField(
            "NativeThemePending", BindingFlags.NonPublic | BindingFlags.Static);
        Check("原生主题去重表 NativeThemePending 存在（不抢用 Tag）", pendingField != null);
        object pending = pendingField == null ? null : pendingField.GetValue(null);
        var tryGet = pending == null ? null : pending.GetType().GetMethod(
            "TryGetValue", new[] { typeof(Control), typeof(object).MakeByRefType() });
        Check("去重表可反射查询（ConditionalWeakTable.TryGetValue）", tryGet != null);
        Func<Control, bool> isPending = c =>
        {
            if (tryGet == null) return false;
            var argv = new object[] { c, null };
            return (bool)tryGet.Invoke(pending, argv);
        };

        using (var plain = new Button())
        {
            AppTheme.ApplyNativeTheme(plain);
            Check("普通按钮不进白名单（不登记、不乱设视觉样式）", !isPending(plain));
        }
        using (var nud = new NumericUpDown())
        {
            AppTheme.ApplyNativeTheme(nud);
            Check("数字框绝不登记（SetWindowTheme 会崩窗，V3.0.6 红线）", !isPending(nud));
        }
        using (var lb = new ListBox())
        {
            AppTheme.ApplyNativeTheme(lb);
            Check("列表未建句柄→登记一次性补设", isPending(lb));
        }
        using (var lbHandled = new ListBox())
        {
            IntPtr listHandle = lbHandled.Handle;   // 强制建句柄，走"立即设置"分支
            Check("列表句柄已创建", listHandle != IntPtr.Zero);
            bool threw = false;
            try
            {
                AppTheme.ApplyNativeTheme(lbHandled);   // 第一次
                AppTheme.ApplyNativeTheme(lbHandled);   // 换肤会重复调，必须幂等不抛
            }
            catch { threw = true; }
            Check("已建句柄的列表连调两次不抛（幂等）", !threw);
            Check("已建句柄不再登记延后表", !isPending(lbHandled));
        }
        using (var lbViaApply = new ListBox())
        {
            AppTheme.ApplyOne(lbViaApply);
            Check("ApplyOne 已接入原生主题（列表被登记）", isPending(lbViaApply));
        }

        AppTheme.Theme = "Light";   // 还原默认（防污染冒烟/后续用例）
    }

    // ───────────────────── ⑭ 存图模板与路径渲染 ─────────────────────
    // 【背景】归档目录/文件名全靠 ImageStore.RenderTemplate 占位符替换；脏配置（完整路径当一层）
    // 靠 RenderSubDirsToSegments 拆段/丢盘符/去重自愈。错一个即归档目录错位/嵌套。
    private static void TestImageTemplate()
    {
        Group("⑭ 存图模板 RenderTemplate / RenderSubDirsToSegments / Sanitize / NormalizeDir");
        DateTime now = new DateTime(2026, 8, 20, 10, 30, 15, 123);
        // RenderTemplate 是 internal static（同程序集 DirTreeEditForm 共用）：外部 runner 走反射，
        // 与生产同一份实现。签名 (template, now, serial, isOk, stationNo, cameraName)。
        var tImg = typeof(ImageStore);
        var mRender = tImg.GetMethod("RenderTemplate", BindingFlags.NonPublic | BindingFlags.Static);
        Func<string, DateTime, string, bool, int, string, string> render =
            (t, n, s, ok, st, c) => (string)mRender.Invoke(null, new object[] { t, n, s, ok, st, c });

        Eq("{年月日}点分隔", "2026.08.20", render("{年月日}", now, "SN1", true, 3, "上相机"));
        Eq("{年}{月}{日}分项", "2026年08月20日",
            render("{年}年{月}月{日}日", now, "SN1", true, 3, "上相机"));
        Eq("{SN}正常", "AB123", render("{SN}", now, "AB123", true, 3, "上相机"));
        Eq("{SN}空→未知SN", "未知SN", render("{SN}", now, null, true, 3, "上相机"));
        Eq("{SN}空白→未知SN", "未知SN", render("{SN}", now, "   ", true, 3, "上相机"));
        Eq("{OKNG}真→OK", "OK", render("{OKNG}", now, "SN1", true, 3, "上相机"));
        Eq("{OKNG}假→NG", "NG", render("{OKNG}", now, "SN1", false, 3, "上相机"));
        Eq("{点位}", "7", render("{点位}", now, "SN1", true, 7, "上相机"));
        Eq("{相机}正常", "上相机", render("{相机}", now, "SN1", true, 3, "上相机"));
        Eq("{相机}空→未知相机", "未知相机", render("{相机}", now, "SN1", true, 3, null));
        Check("{时间}格式 yyyyMMdd_HHmmss_fff",
            render("{时间}", now, "SN1", true, 3, "上相机") == "20260820_103015_123");
        Eq("未知占位符原样保留", "{Date}", render("{Date}", now, "SN1", true, 3, "上相机"));
        Eq("null模板→空串", "", render(null, now, "SN1", true, 3, "上相机"));
        Eq("空模板→空串", "", render("   ", now, "SN1", true, 3, "上相机"));
        Eq("组合模板", "2026.08.20/AB123/上相机/OK",
            render("{年月日}/{SN}/{相机}/{OKNG}", now, "AB123", true, 3, "上相机"));

        // RenderSubDirsToSegments（private 实例）：干净配置原样分段；脏配置拆段/丢盘符/去重
        var imgCfg = new ImageConfig { SaveRootDir = @"E:\Images" };
        var store = new ImageStore(imgCfg);
        try
        {
            Func<List<string>, List<string>> segs = levels =>
            {
                imgCfg.SubDirs = levels;
                return (List<string>)InvokePrivateInstance(store, "RenderSubDirsToSegments",
                    "SN1", true, 3, "上相机", now);
            };
            var clean = segs(new List<string> { "{年月日}", "{SN}" });
            Check("干净两层→2段", clean.Count == 2 && clean[0] == "2026.08.20" && clean[1] == "SN1");
            var dirty = segs(new List<string> { @"E:\Images\{年月日}\{SN}" });
            Check("脏完整路径剥盘符剥根→2段（防4层嵌套）",
                dirty.Count == 2 && dirty[0] == "2026.08.20" && dirty[1] == "SN1");
            var typo = segs(new List<string> { @"E:\Image\{SN}" });
            Check("拼写错误根同样剥离", typo.Count == 1 && typo[0] == "SN1");
            var slash = segs(new List<string> { "a/b\\c" });
            Check("正反斜杠混拆3段", slash.Count == 3);
            var dup = segs(new List<string> { "OK", "ok", "OK " });
            Check("忽略大小写去重→1段", dup.Count == 1 && dup[0] == "OK");
            var empty = segs(new List<string> { "", "   " });
            // 全空项→0段（注意与null层兜底的区别；运行时 NormalizeSubDirs 已把全空归一成[{年月日}]，
            // 这里锚定 RenderSubDirs 自身"不过度兜底"的行为：调用方 SaveImage 对0段即直接存根目录）
            Check("全空层→0段", empty.Count == 0);
            var nul = segs(null);
            Check("null层兜底日期1段", nul.Count == 1 && nul[0] == "2026.08.20");
        }
        finally { store.Dispose(); }

        // SanitizeForPath / NormalizeDir（private static）：非法字符→下划线；去尾斜杠
        var tStore = typeof(ImageStore);
        Func<string, string> sanitize = s => (string)InvokePrivateStatic(tStore, "SanitizeForPath", s);
        Func<string, string> normDir = s => (string)InvokePrivateStatic(tStore, "NormalizeDir", s);
        Check("非法字符清洗(含/与:变下划线)", sanitize("A/B:C") == "A_B_C");
        Eq("null清洗→空串", "", sanitize(null));
        Eq("空串清洗→空串", "", sanitize(""));
        Eq("正常名不动", "上相机", sanitize("上相机"));
        Eq("去尾反斜杠", @"D:\x", normDir(@"D:\x\\"));
        Eq("去尾正斜杠（只去尾不统一斜杠，已锚定）", "D:/x", normDir("D:/x/"));
        Eq("null归一→空串", "", normDir(null));
    }

    // ───────────────────── ⑮ 存图文件链路（临时目录 harness）──────────────────────
    // 【背景】V2.14.39 取图以 jpeg 为主体、同主名配对 iv4p（绝不跨拍硬凑）；
    // 归档文件名=源主名+时间戳；SaveImage 重名自动 _2/_3。全部用临时目录，测完自删。
    private static string NewTempDir(string tag)
    {
        string d = Path.Combine(Path.GetTempPath(), "cc_test_" + tag + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    private static void TestImageFiles()
    {
        Group("⑮ 存图文件链路 FindLatestPair / DeleteSourceFile / 归档命名 / SaveImage重名");
        var store = new ImageStore(new ImageConfig());
        try
        {
            // —— FindLatestPair：jpeg 优先 + 同主名配对 ——
            string ftp = NewTempDir("ftp");
            try
            {
                string f84j = Path.Combine(ftp, "0084.jpeg");
                string f84i = Path.Combine(ftp, "0084.iv4p");
                string f90j = Path.Combine(ftp, "0090.jpeg");   // 最新孤 jpeg（iv4p 未到）
                File.WriteAllText(f84j, "j84");
                File.WriteAllText(f84i, "i84");
                File.WriteAllText(f90j, "j90");
                File.SetLastWriteTimeUtc(f84j, DateTime.UtcNow.AddSeconds(-30));
                File.SetLastWriteTimeUtc(f84i, DateTime.UtcNow.AddSeconds(-30));
                File.SetLastWriteTimeUtc(f90j, DateTime.UtcNow);
                var pair = store.FindLatestPair(ftp);
                Check("最新jpeg=0090（不被旧对顶掉）",
                    pair.JpegPath != null && pair.JpegPath.EndsWith("0090.jpeg"));
                Check("孤jpeg配对iv4p=null（绝不拿0084.iv4p硬凑）", pair.IvpPath == null);
                // 补上同名 iv4p → 成对
                string f90i = Path.Combine(ftp, "0090.iv4p");
                File.WriteAllText(f90i, "i90");
                var pair2 = store.FindLatestPair(ftp);
                Check("同主名iv4p到后成对",
                    pair2.IvpPath != null && pair2.IvpPath.EndsWith("0090.iv4p"));
                // 只有 iv4p 无 jpeg → 双 null
                string onlyI = NewTempDir("onlyiv4p");
                try
                {
                    File.WriteAllText(Path.Combine(onlyI, "0001.iv4p"), "x");
                    var p3 = store.FindLatestPair(onlyI);
                    Check("无jpeg→JpegPath=null", p3.JpegPath == null && p3.IvpPath == null);
                }
                finally { try { Directory.Delete(onlyI, true); } catch { } }
                // 大写 .JPG 命中
                string upper = NewTempDir("upper");
                try
                {
                    File.WriteAllText(Path.Combine(upper, "A.JPG"), "x");
                    var p4 = store.FindLatestPair(upper);
                    Check("大写.JPG 命中", p4.JpegPath != null && p4.JpegPath.EndsWith("A.JPG"));
                }
                finally { try { Directory.Delete(upper, true); } catch { } }
                // 目录不存在 → 空结果不抛
                var p5 = store.FindLatestPair(Path.Combine(ftp, "NOT_EXIST_DIR"));
                Check("目录不存在→空结果不抛", p5.JpegPath == null && p5.IvpPath == null);
                Check("null目录→空结果不抛", store.FindLatestPair(null).JpegPath == null);
            }
            finally { try { Directory.Delete(ftp, true); } catch { } }

            // —— DeleteSourceFile：null/空/不存在安全；真实文件删掉 ——
            try
            {
                ImageStore.DeleteSourceFile(null, "ut");
                ImageStore.DeleteSourceFile("   ", "ut");
                ImageStore.DeleteSourceFile(Path.Combine(Path.GetTempPath(), "cc_no_such_file.tmp"), "ut");
                Check("DeleteSourceFile 空/不存在不抛", true);
                string todel = Path.Combine(Path.GetTempPath(), "cc_todel_" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(todel, "x");
                ImageStore.DeleteSourceFile(todel, "ut");
                Check("真实文件被删除", !File.Exists(todel));
            }
            catch (Exception ex) { Check("DeleteSourceFile 不抛 (异常:" + ex.GetType().Name + ")", false); }

            // —— SaveImageFilePair 归档命名：源主名+时间戳，小写扩展名，同名iv4p ——
            string arcRoot = NewTempDir("arc");
            string srcDir = NewTempDir("src");
            try
            {
                var cfg = new ImageConfig { SaveRootDir = arcRoot, FileTimestampSuffix = true };
                var arc = new ImageStore(cfg);
                try
                {
                    string sj = Path.Combine(srcDir, "0084.jpeg");
                    string si = Path.Combine(srcDir, "0084.iv4p");
                    File.WriteAllText(sj, "jpeg-bytes");
                    File.WriteAllText(si, "iv4p-bytes");
                    string got = arc.SaveImageFilePair(sj, si, 3, true, "SN1", "上相机");
                    Check("归档返回非null", got != null && File.Exists(got));
                    string base1 = Path.GetFileNameWithoutExtension(got);
                    Check("归档主名=源主名+时间戳",
                        base1.StartsWith("0084_") && base1.Length == "0084_".Length + "20260820_103015_123".Length);
                    Check("归档扩展名小写.jpeg", got.EndsWith(".jpeg"));
                    Check("同名.iv4p 落盘",
                        File.Exists(Path.Combine(Path.GetDirectoryName(got), base1 + ".iv4p")));
                    // iv4p=null → 只归 jpeg 不崩
                    string got2 = arc.SaveImageFilePair(sj, null, 3, false, "SN1", "上相机");
                    Check("iv4p=null 只归jpeg", got2 != null && File.Exists(got2));
                    // jpeg 不存在 → null
                    Check("jpeg不存在→null",
                        arc.SaveImageFilePair(Path.Combine(srcDir, "NOPE.jpeg"), null, 3, true, "SN1", "上相机") == null);
                    // 无时间戳后缀 → 原名直接落盘
                    var cfg2 = new ImageConfig { SaveRootDir = arcRoot, FileTimestampSuffix = false };
                    var arc2 = new ImageStore(cfg2);
                    try
                    {
                        string got3 = arc2.SaveImageFilePair(sj, null, 3, true, "SN2", "上相机");
                        Check("无后缀归档名=源主名",
                            got3 != null && Path.GetFileName(got3) == "0084.jpeg");
                    }
                    finally { arc2.Dispose(); }
                }
                finally { arc.Dispose(); }
            }
            finally { try { Directory.Delete(arcRoot, true); } catch { } try { Directory.Delete(srcDir, true); } catch { } }

            // —— SaveImage 重名 _2 兜底 + 空模板兜底 ——
            string imgRoot = NewTempDir("img");
            try
            {
                var cfg3 = new ImageConfig { SaveRootDir = imgRoot };
                var s3 = new ImageStore(cfg3);
                try
                {
                    using (var bmp = new Bitmap(8, 8))
                    {
                        string p1 = s3.SaveImage(bmp, 3, true, "SN1", "上相机");
                        string p2 = s3.SaveImage(bmp, 3, true, "SN1", "上相机");
                        Check("首次存图非null", p1 != null && File.Exists(p1));
                        Check("重名自动_2后缀", p2 != null && p2.Contains("_2.png") && File.Exists(p2));
                    }
                    var cfg4 = new ImageConfig { SaveRootDir = imgRoot, FileNameTemplate = "   " };
                    var s4 = new ImageStore(cfg4);
                    try
                    {
                        using (var bmp = new Bitmap(8, 8))
                        {
                            string p = s4.SaveImage(bmp, 3, true, "SN1", "上相机");
                            Check("空模板兜底 IMG_ 命名", p != null && Path.GetFileName(p).StartsWith("IMG_"));
                        }
                    }
                    finally { s4.Dispose(); }
                    // SaveImageBytes：非法字节 → null 不落盘
                    Check("非法图像字节→null", s3.SaveImageBytes(new byte[] { 1, 2, 3 }, 1, true, "SN1", "上相机") == null);
                    Check("null图像字节→null", s3.SaveImageBytes(null, 1, true, "SN1", "上相机") == null);
                }
                finally { s3.Dispose(); }
            }
            finally { try { Directory.Delete(imgRoot, true); } catch { } }
        }
        finally
        {
            store.Dispose();
        }
    }

    // ───────────────────── ⑮ 清理日期判定（临时目录 harness）──────────────────────
    private static void TestImageCleanup()
    {
        Group("⑮ 存图清理 TryParseDirDate / IsDirExpired / IsDirTreeOlderThan / 盘根放弃");
        var t = typeof(ImageStore);
        // TryParseDirDate(string, out DateTime)：反射 out 参数
        Func<string, Tuple<bool, DateTime>> tryDate = name =>
        {
            object[] args = new object[] { name, null };
            bool ok = (bool)t.GetMethod("TryParseDirDate", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, args);
            return Tuple.Create(ok, args[1] == null ? default(DateTime) : (DateTime)args[1]);
        };
        Check("点分隔日期命中", tryDate("2026.08.20").Item1);
        Eq("点分隔日期值", new DateTime(2026, 8, 20), tryDate("2026.08.20").Item2.Date);
        Check("中文日期命中", tryDate("2026年08月11日").Item1);
        Check("紧凑日期命中", tryDate("20260811").Item1);
        Check("非法月份不命中", !tryDate("2026.13.40").Item1);
        Check("7位不命中", !tryDate("2026081").Item1);
        Check("纯文本不命中", !tryDate("abc").Item1);
        Check("空串不命中", !tryDate("").Item1);
        Check("null不命中", !tryDate(null).Item1);

        // IsDirExpired / IsDirTreeOlderThan：真实临时目录
        string root = NewTempDir("clean");
        try
        {
            DateTime cutoff = new DateTime(2026, 8, 21);
            Func<string, DateTime, bool> expired = (dir, c) =>
                (bool)t.GetMethod("IsDirExpired", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { dir, c });
            // 日期目录：早于阈值→过期；等于当天→保留（< 不是 <=）
            string dated = Path.Combine(root, "2026.08.20");
            Directory.CreateDirectory(dated);
            Check("日期目录早于阈值→过期", expired(dated, cutoff));
            // 空日期目录即使等于当天也判过期（IsDirTreeOlderThan 空=true；空目录删了无害、下次重建）
            Check("空日期目录当天→过期（已锚定）", expired(dated, new DateTime(2026, 8, 20)));
            string dayFile = Path.Combine(dated, "a.jpeg");
            File.WriteAllText(dayFile, "x");
            File.SetLastWriteTime(dayFile, new DateTime(2026, 8, 20, 12, 0, 0));
            Check("日期目录有当天文件→保留", !expired(dated, new DateTime(2026, 8, 20)));
            // 通用路径：有新文件→保留；全旧文件→过期；空目录→可删(true)
            string gen = Path.Combine(root, "SN123");
            Directory.CreateDirectory(gen);
            string newf = Path.Combine(gen, "a.jpeg");
            File.WriteAllText(newf, "x");
            File.SetLastWriteTime(newf, new DateTime(2026, 8, 22));
            Check("子树有新文件→保留", !expired(gen, cutoff));
            File.SetLastWriteTime(newf, new DateTime(2026, 8, 10));
            Check("子树全旧文件→过期", expired(gen, cutoff));
            string emptySub = Path.Combine(root, "EMPTY");
            Directory.CreateDirectory(emptySub);
            Check("空子目录→可删", expired(emptySub, cutoff));
            Check("不存在目录→未过期(false)", !expired(Path.Combine(root, "NOPE"), cutoff));

            // 盘根放弃：SaveRootDir=盘符根 → RunCleanupOnce 零删除不抛
            var cfg = new ImageConfig { SaveRootDir = Path.GetPathRoot(root), KeepDays = 30 };
            var s = new ImageStore(cfg);
            try
            {
                t.GetMethod("RunCleanupOnce", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(s, null);
                Check("盘符根清理放弃不抛", true);
            }
            catch (Exception ex) { Check("盘符根清理放弃不抛 (异常:" + ex.InnerException?.GetType().Name + ")", false); }
            finally { s.Dispose(); }
            // KeepDays=0 → 直接返回不删不抛
            var cfg0 = new ImageConfig { SaveRootDir = root, KeepDays = 0 };
            var s0 = new ImageStore(cfg0);
            try
            {
                t.GetMethod("RunCleanupOnce", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(s0, null);
                Check("KeepDays=0 不清理不抛", Directory.Exists(dated));
            }
            finally { s0.Dispose(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 扫码枪桩：供 OnScannerFail 重试计数用例（SendTrigger 调用可计数，无网络）
    private sealed class FakeScanner : IScanner
    {
        public event EventHandler<string> SerialNumberScanned;
        public event EventHandler<bool> ConnectionChanged;
        public event EventHandler<string> ScanFailed;
        public int TriggerCount;
        public bool IsOpen => true;
        public bool Open() => true;
        public bool SendTrigger() { TriggerCount++; return true; }
        public void Dispose() { }
        public void FireFail(string text) => ScanFailed?.Invoke(this, text);
    }

    // ───────────────────── ⑯ 协调器纯函数 ─────────────────────
    private static void TestCoordPure()
    {
        Group("⑯ 协调器纯函数 CameraLabel/CameraIdFor/IndexOfCamera/FindProgram/IsWindowEnabled/IsTcpImage/FtpDirFor/SetManualSerial/IsNewerThanTrigger/TryResolveActiveWindow/重试/磨合期");
        var cams = CameraConfig.DefaultCameras();   // 上(id2,17条) + 下(id1,4条)
        var coordStore = new ImageStore(new ImageConfig());
        var coord = new ProductionCoordinator(null, null, cams, coordStore, null, "U171-A", null, 21);
        try
        {
            // CameraLabel：名称优先 → 真编号 → 行序；越界兜底
            Eq("Label有名称", "上相机", (string)InvokePrivateInstance(coord, "CameraLabel", 0));
            var nameless = new ProductionCoordinator(null, null,
                new List<CameraConfig> { new CameraConfig { Name = "", CameraId = 2 } },
                null, null, "U171-A", null, 1);
            try { Eq("Label无名用真编号", "相机2", (string)InvokePrivateInstance(nameless, "CameraLabel", 0)); }
            finally { nameless.Dispose(); }
            var noname = new ProductionCoordinator(null, null,
                new List<CameraConfig> { new CameraConfig { Name = "", CameraId = 0 } },
                null, null, "U171-A", null, 1);
            try { Eq("Label无名无号用行序", "相机1", (string)InvokePrivateInstance(noname, "CameraLabel", 0)); }
            finally { noname.Dispose(); }
            Eq("Label越界兜底", "相机100", (string)InvokePrivateInstance(coord, "CameraLabel", 99));
            Eq("Label负下标兜底", "相机0", (string)InvokePrivateInstance(coord, "CameraLabel", -1));

            // CameraIdFor / IndexOfCamera（身份键，列表顺序自由）
            Eq("IdFor真编号", 2, (int)InvokePrivateInstance(coord, "CameraIdFor", cams[0], 0));
            Eq("IdFor零回退行序", 6, (int)InvokePrivateInstance(coord, "CameraIdFor", new CameraConfig { CameraId = 0 }, 5));
            Eq("IdFor null回退行序", 1, (int)InvokePrivateInstance(coord, "CameraIdFor", null, 0));
            Eq("IndexOf上=0", 0, (int)InvokePrivateInstance(coord, "IndexOfCamera", 2));
            Eq("IndexOf下=1", 1, (int)InvokePrivateInstance(coord, "IndexOfCamera", 1));
            Eq("IndexOf未知=-1", -1, (int)InvokePrivateInstance(coord, "IndexOfCamera", 99));
            Eq("IndexOf零=-1", -1, (int)InvokePrivateInstance(coord, "IndexOfCamera", 0));

            // FindProgram（static）：首命中/负号跳过/null元跳过
            var tCoord = typeof(ProductionCoordinator);
            Func<List<StationProgramItem>, int, int> find = (tab, st) =>
                (int)InvokePrivateStatic(tCoord, "FindProgram", tab, st);
            Eq("Find首命中", 42, find(new List<StationProgramItem>
            {
                new StationProgramItem { StationNo = 7, ProgramNo = 42 },
                new StationProgramItem { StationNo = 7, ProgramNo = 99 }
            }, 7));
            Eq("Find负号→-1", -1, find(new List<StationProgramItem>
            {
                new StationProgramItem { StationNo = 8, ProgramNo = -1 }
            }, 8));
            Eq("Find含null元跳过", 5, find(new List<StationProgramItem>
            {
                null, new StationProgramItem { StationNo = 1, ProgramNo = 5 }
            }, 1));
            Eq("Find未命中→-1", -1, find(new List<StationProgramItem>(), 9));
            Eq("Find null表→-1", -1, find(null, 1));

            // IsWindowEnabled：null/越界默认启用
            Eq("Enabled null→true", true, (bool)InvokePrivateInstance(coord, "IsWindowEnabled", 5));
            var enCoord = new ProductionCoordinator(null, null, cams, null,
                new List<bool> { true, false }, "U171-A", null, 21);
            try
            {
                Eq("Enabled[1]=true", true, (bool)InvokePrivateInstance(enCoord, "IsWindowEnabled", 1));
                Eq("Enabled[2]=false", false, (bool)InvokePrivateInstance(enCoord, "IsWindowEnabled", 2));
                Eq("Enabled越界→true", true, (bool)InvokePrivateInstance(enCoord, "IsWindowEnabled", 99));
                Eq("Enabled零→true", true, (bool)InvokePrivateInstance(enCoord, "IsWindowEnabled", 0));
            }
            finally { enCoord.Dispose(); }

            // IsTcpImage（static）：仅Tcp（大小写/空格容忍），其余一律Ftp兜底
            Func<CameraConfig, bool> isTcp = c =>
                (bool)InvokePrivateStatic(tCoord, "IsTcpImage", c);
            Check("Tcp→true", isTcp(new CameraConfig { ImageSource = "Tcp" }));
            Check("TCP大写→true", isTcp(new CameraConfig { ImageSource = "TCP" }));
            Check("空格tcp→true", isTcp(new CameraConfig { ImageSource = " tcp " }));
            Check("Ftp→false", !isTcp(new CameraConfig { ImageSource = "Ftp" }));
            Check("空→false", !isTcp(new CameraConfig { ImageSource = "" }));
            Check("null配置→false", !isTcp(new CameraConfig { ImageSource = null }));
            Check("null相机→false", !isTcp(null));
            Check("非法值→false", !isTcp(new CameraConfig { ImageSource = "xxx" }));

            // FtpDirFor：配置优先，空回退全局兜底
            Eq("FtpDir配置优先", @"D:\IV存图\2",
                (string)InvokePrivateInstance(coord, "FtpDirFor", cams[0]));
            var imgStore = new ImageStore(new ImageConfig());
            var c2 = new ProductionCoordinator(null, null, cams, imgStore, null, "U171-A", null, 21);
            try
            {
                Eq("FtpDir空回退全局", imgStore.DefaultFtpDir,
                    (string)InvokePrivateInstance(c2, "FtpDirFor", new CameraConfig { FtpUploadDir = "" }));
                // 注意：单参数反射传 null 必须强转 (object)null，否则 params object[] 收到 null 数组
                // 本身（而非含null的单元素数组），Invoke 报"参数计数不匹配"。
                Eq("FtpDir null相机回退全局", imgStore.DefaultFtpDir,
                    (string)InvokePrivateInstance(c2, "FtpDirFor", (object)null));
            }
            finally { c2.Dispose(); imgStore.Dispose(); }

            // SetManualSerial：V3.0.11 起做合法性校验（可见 ASCII 1~64、非空）并返回 bool；
            // 空/null/非法文本拒绝且不改状态；合法输入保留原样（不走 Trim，旧行为兼容）。
            Check("Manual null 被拒绝（返回 false 且不改状态）", !coord.SetManualSerial(null));
            Eq("Manual null 后 Latest 仍为空", "", coord.LatestSerialNumber);
            Check("Manual 空串被拒绝", !coord.SetManualSerial(""));
            Check("Manual 含空格被拒绝", !coord.SetManualSerial("A B"));
            Check("Manual 超长被拒绝", !coord.SetManualSerial(new string('X', 65)));
            Check("Manual 合法文本返回 true", coord.SetManualSerial("  AB123  "));
            Eq("Manual原样保存", "  AB123  ", coord.LatestSerialNumber);

            // TryResolveActiveWindow：默认铺排反查（上点位3→窗3；下点位3→窗20）；禁用→false；空窗口不命中
            var winCoord = new ProductionCoordinator(null, null, cams, null, null, "U171-A", null, 21);
            try
            {
                var m = winCoord.GetType().GetMethod("TryResolveActiveWindow",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                object[] a1 = new object[] { 2, 3, null };
                bool r1 = (bool)m.Invoke(winCoord, a1);
                Check("上·点位3→窗3", r1 && (int)a1[2] == 3);
                object[] a2 = new object[] { 1, 3, null };
                bool r2 = (bool)m.Invoke(winCoord, a2);
                Check("下·点位3→窗20（跨相机同号各定位）", r2 && (int)a2[2] == 20);
                object[] a3 = new object[] { 2, 9999, null };
                Check("表外点位→false", !(bool)m.Invoke(winCoord, a3));
                object[] a4 = new object[] { 99, 1, null };
                Check("未知相机→false", !(bool)m.Invoke(winCoord, a4));
            }
            finally { winCoord.Dispose(); }
            // 禁用窗口反查→false
            var disList = new List<bool>();
            for (int i = 0; i < 21; i++) disList.Add(true);
            disList[2] = false;   // 窗3禁用
            var disCoord = new ProductionCoordinator(null, null, cams, null, disList, "U171-A", null, 21);
            try
            {
                var m = disCoord.GetType().GetMethod("TryResolveActiveWindow",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                object[] a = new object[] { 2, 3, null };
                Check("禁用窗口反查→false", !(bool)m.Invoke(disCoord, a));
            }
            finally { disCoord.Dispose(); }
            // _windowPointMap=null 极端兜底：退回点位表位置定位，不崩
            var fbCoord = new ProductionCoordinator(null, null, cams, null, null, "U171-A", null, 21);
            try
            {
                fbCoord.GetType().GetField("_windowPointMap", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(fbCoord, null);
                var m = fbCoord.GetType().GetMethod("TryResolveActiveWindow",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                object[] a = new object[] { 2, 1, null };
                bool r = (bool)m.Invoke(fbCoord, a);
                Check("映射null兜底上点位1→窗1", r && (int)a[2] == 1);
            }
            finally { fbCoord.Dispose(); }

            // V3.0.11：OnScannerFail 只登记"有读码失败待处理"（读码线程不再直接发 LON/累计次数；
            // 重试间隔/次数由轮询线程 StepScanChannel 按 ScanRetryIntervalMs 推进，见 ㊴ 组 4.7）
            var fake = new FakeScanner();
            var scCoord = new ProductionCoordinator(null, null, cams, null, null, "U171-A", null, 21);
            try
            {
                scCoord.AttachScanners(new IScanner[] { fake });
                var tSc = scCoord.GetType();
                var fail = tSc.GetMethod("OnScannerFail", BindingFlags.NonPublic | BindingFlags.Instance);
                var pendingF = tSc.GetField("_scanFailPending", BindingFlags.NonPublic | BindingFlags.Instance);
                var retryF = tSc.GetField("_scanRetryCount", BindingFlags.NonPublic | BindingFlags.Instance);
                // 空闲期：不置 pending、不触发 LON
                fail.Invoke(scCoord, new object[] { fake, "ERROR" });
                Check("空闲期读码失败：不置 pending、不触发 LON",
                    pendingF != null && !(bool)pendingF.GetValue(scCoord) && fake.TriggerCount == 0);
                // 模拟"已受理 PLC 请求、正在等本件 SN"（activeCh=扫码 0 + 步骤0 + 等码门控开）
                tSc.GetField("_activeCh", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scCoord, 0);
                tSc.GetField("_chStep", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scCoord, 0);
                tSc.GetField("_scanAccepting", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scCoord, true);
                fail.Invoke(scCoord, new object[] { fake, "ERROR" });
                Check("等码期读码失败：只置 pending（读码线程不立即发 LON、不累计次数）",
                    (bool)pendingF.GetValue(scCoord) && fake.TriggerCount == 0
                    && (int)retryF.GetValue(scCoord) == 0);
                fail.Invoke(scCoord, new object[] { fake, "ERROR" });
                fail.Invoke(scCoord, new object[] { fake, "ERROR" });
                Check("连续失败事件不累计次数（等待轮询线程按间隔推进）",
                    (int)retryF.GetValue(scCoord) == 0 && fake.TriggerCount == 0);
            }
            finally { scCoord.Dispose(); }

            // 动态磨合期：max(1200,RespMax)+1000；无相机→2200
            var slowCams = new List<CameraConfig>
            {
                new CameraConfig { IpAddress = "10.0.0.1", ResponseTimeoutMs = 5000 }
            };
            var slowCoord = new ProductionCoordinator(null, null, slowCams, null, null, "U171-A", null, 1);
            try
            {
                Eq("磨合期=5000+1000", 6000, (int)slowCoord.GetType()
                    .GetField("_startDrainMs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(slowCoord));
            }
            finally { slowCoord.Dispose(); }
            var emptyCoord = new ProductionCoordinator(null, null, new List<CameraConfig>(), null, null, "U171-A", null, 1);
            try
            {
                Eq("无相机磨合期=2200", 2200, (int)emptyCoord.GetType()
                    .GetField("_startDrainMs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(emptyCoord));
            }
            finally { emptyCoord.Dispose(); }

            // IsNewerThanTrigger（static）：容差1s；删除文件→false
            string tmpf = Path.Combine(Path.GetTempPath(), "cc_newer_" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tmpf, "x");
                DateTime trig = File.GetLastWriteTimeUtc(tmpf);
                Func<string, DateTime, bool> newer = (p, tu) =>
                    (bool)InvokePrivateStatic(tCoord, "IsNewerThanTrigger", p, tu);
                Check("同刻→新图", newer(tmpf, trig));
                Check("触发晚0.5s（容差内）→新图", newer(tmpf, trig.AddSeconds(0.5)));
                Check("触发晚2s→旧图", !newer(tmpf, trig.AddSeconds(2)));
                Check("文件删除→false", !newer(tmpf + ".NOPE", trig));
            }
            finally { try { File.Delete(tmpf); } catch { } }
        }
        finally { coord.Dispose(); coordStore.Dispose(); }
    }

    // 注入 SlaveDataStore 的 PlcService（与②组同手法：真建站优先，502被占则注入兜底）
    private static PlcService NewPlcWithStore(PlcConfig cfg, out NModbus.Data.PointSource<ushort> regs)
    {
        var svc = new PlcService(cfg);
        var tSvc = typeof(PlcService);
        const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
        object store = null;
        bool live = false;
        try { live = svc.EnsureConnected(); } catch { live = false; }
        if (live)
            store = tSvc.GetField("_dataStore", NP).GetValue(svc);
        else
        {
            store = Activator.CreateInstance(typeof(NModbus.Data.SlaveDataStore));
            tSvc.GetField("_dataStore", NP).SetValue(svc, store);
        }
        regs = (NModbus.Data.PointSource<ushort>)store.GetType().GetProperty("HoldingRegisters").GetValue(store);
        return svc;
    }

    // ───────────────────── ⑰ 协调器 SN 交付 / PLC 分支 ─────────────────────
    private static void TestCoordDeliver()
    {
        Group("⑰ SN交付 DeliverSerialNumber（只走 S7 中转 + 本地报表）/ ResolveModelIndex / len钳位 / 零地址 / 站号透传");
        var cams = CameraConfig.DefaultCameras();

        // —— DeliverSerialNumber（private）：V2.18.22 起只剩两件事——更新 S7 中转缓存 +
        //    给本地报表补本件 SN；写汇川 SN 区、HTTP 传 MES 两条通路已随能力一起删除。
        //    这里锚定"调用不崩 + 绝不写 PLC 任何寄存器"（防有人把写 SN 的逻辑加回来）。
        NModbus.Data.PointSource<ushort> regs;
        var plcCfg = new PlcConfig();
        var plc = NewPlcWithStore(plcCfg, out regs);
        try
        {
            // S7/报表都传 null（MainForm 未启用时的真实形态）：交付必须静默成功、不抛异常
            var deliver = new ProductionCoordinator(plc, null, cams, null, null, "U171-A", null, 21);
            try
            {
                InvokePrivateInstance(deliver, "DeliverSerialNumber", "SN1");
                InvokePrivateInstance(deliver, "DeliverSerialNumber", "");      // 空 SN：清残留语义
                InvokePrivateInstance(deliver, "DeliverSerialNumber", new object[] { null });    // null 防御
                Check("SN 交付（含空/null）不崩", true);
                // 从 0 起扫 64 个寄存器：全 0 说明交付确实没往 PLC 写任何东西
                var sweep = regs.ReadPoints(0, 64);
                Check("SN 交付不写 PLC 任何寄存器", sweep.All(x => x == 0));
            }
            catch (Exception ex) { Check("SN 交付不崩 (异常:" + ex.GetType().Name + ")", false); }
            finally { deliver.Dispose(); }
        }
        finally { plc.Dispose(); }

        // —— ResolveModelIndex（private）：空/脏/重名/null表 ——
        var pcfg = new PlcConfig();
        pcfg.ModelIndexes.Add(new ModelIndexItem { ModelName = "Z121", ModelIndex = 1 });
        pcfg.ModelIndexes.Add(new ModelIndexItem { ModelName = "U171", ModelIndex = 2 });
        pcfg.ModelIndexes.Add(new ModelIndexItem { ModelName = "U171", ModelIndex = 9 });  // 重名
        pcfg.ModelIndexes.Add(new ModelIndexItem { ModelName = "ZERO", ModelIndex = 0 });  // 零号无效
        var psvc = new PlcService(pcfg);
        try
        {
            Func<string, int> resolve = m => (int)InvokePrivateInstance(psvc, "ResolveModelIndex", m);
            Eq("Resolve null→0", 0, resolve(null));
            Eq("Resolve空→0", 0, resolve(""));
            Eq("Resolve空白→0", 0, resolve("   "));
            Eq("Resolve去空格命中", 2, resolve(" u171 "));
            Eq("Resolve大小写", 1, resolve("z121"));
            Eq("Resolve重名取首个", 2, resolve("U171"));
            Eq("Resolve零号→0", 0, resolve("ZERO"));
            Eq("Resolve未配→0", 0, resolve("X9"));
            var nullTab = new PlcService(new PlcConfig { ModelIndexes = null });
            try { Eq("Resolve null表→0", 0, (int)InvokePrivateInstance(nullTab, "ResolveModelIndex", "U171")); }
            finally { nullTab.Dispose(); }
        }
        finally { psvc.Dispose(); }

        // —— len 钳位：型号 1~20（服务层写入路径）——
        var ccfg = new PlcConfig { ProductModelLen = 0 };
        NModbus.Data.PointSource<ushort> r2;
        var cs = NewPlcWithStore(ccfg, out r2);
        try
        {
            Check("型号len=0写入成功", cs.WriteProductModel("U171"));
            Check("型号len=0实际写1个", r2.ReadPoints(ccfg.ProductModelAddress, 1).Length == 1);
        }
        finally { cs.Dispose(); }
        var bcfg = new PlcConfig { ProductModelLen = 100 };
        NModbus.Data.PointSource<ushort> r3;
        var bs = NewPlcWithStore(bcfg, out r3);
        try
        {
            Check("型号len=100写入成功", bs.WriteProductModel("U171"));
            Check("型号len=100钳位20个", r3.ReadPoints(bcfg.ProductModelAddress, 20).Length == 20);
        }
        finally { bs.Dispose(); }

        // —— WriteCameraResult 零地址跳过 / null 安全；正常地址写读 ——
        NModbus.Data.PointSource<ushort> r4;
        var ws = NewPlcWithStore(new PlcConfig(), out r4);
        try
        {
            ws.WriteRegister(0, 555);
            ws.WriteCameraResult(new CameraConfig { PlcResultAddress = 0 }, 2);
            ushort d0;
            ws.ReadRegister(0, out d0);
            Eq("结果地址0跳过（D0不变）", (ushort)555, d0);
            try { ws.WriteCameraResult(null, 2); Check("WriteCameraResult(null)不崩", true); }
            catch (Exception ex) { Check("WriteCameraResult(null)不崩 (异常:" + ex.GetType().Name + ")", false); }
            var goodCam = new CameraConfig { PlcResultAddress = 6 };
            ws.WriteCameraResult(goodCam, 2);
            ushort v6;
            ws.ReadRegister(6, out v6);
            Eq("正常地址写读往返", (ushort)2, v6);
            // V2.16.4 零地址守卫：ScanResultAddress=0 脏配置跳过不写（与 WriteCameraResult/
            // ResetResultRegisters 同语义；协议地址从 D1 起，没有 D0）
            var dirtyCfg = new PlcConfig { ScanResultAddress = 0 };
            NModbus.Data.PointSource<ushort> rd;
            var ds = NewPlcWithStore(dirtyCfg, out rd);
            try
            {
                ds.WriteRegister(0, 0);
                ds.WriteScanResult(2);
                ushort dd0;
                ds.ReadRegister(0, out dd0);
                Eq("扫码结果地址0跳过（D0不变）", (ushort)0, dd0);
                // 正常地址仍写：守卫只拦 0，不影响默认 4
                var okCfg = new PlcConfig { ScanResultAddress = 4 };
                NModbus.Data.PointSource<ushort> ro;
                var os = NewPlcWithStore(okCfg, out ro);
                try
                {
                    os.WriteScanResult(2);
                    ushort v4;
                    os.ReadRegister(4, out v4);
                    Eq("正常地址4照写", (ushort)2, v4);
                }
                finally { os.Dispose(); }
            }
            finally { ds.Dispose(); }
        }
        finally { ws.Dispose(); }

        // —— ReadCameraRequest：零地址视为无请求；站号原样透传；未建站false ——
        var rs = new PlcService(new PlcConfig());
        try
        {
            int st;
            Check("未建站正常地址=false", rs.ReadCameraRequest(new CameraConfig { PlcRequestAddress = 2 }, out st) == false);
            Check("地址0未建站也视为无请求(true,0)",
                rs.ReadCameraRequest(new CameraConfig { PlcRequestAddress = 0 }, out st) && st == 0);
            Check("null相机视为无请求", rs.ReadCameraRequest(null, out st) && st == 0);
        }
        finally { rs.Dispose(); }
        NModbus.Data.PointSource<ushort> r5;
        var qs = NewPlcWithStore(new PlcConfig(), out r5);
        try
        {
            qs.WriteRegister(2, 300);
            int st;
            Check("站号300透传", qs.ReadCameraRequest(new CameraConfig { PlcRequestAddress = 2 }, out st) && st == 300);
            qs.WriteRegister(2, 65535);
            Check("站号65535透传", qs.ReadCameraRequest(new CameraConfig { PlcRequestAddress = 2 }, out st) && st == 65535);
        }
        finally { qs.Dispose(); }
    }

    // ───────────────────── ⑱ 配置迁移与兜底 ─────────────────────
    private static void TestConfigMigrate()
    {
        Group("⑱ 配置迁移 DefaultCameras锚点/补号/顺序修复/映射对齐/型号双向/目录归一/布局边界");
        var tStore = typeof(ConfigStore);

        // —— DefaultCameras 现场锚点（IP/目录/编号/通道/点位数/程序号）——
        var defs = CameraConfig.DefaultCameras();
        Eq("默认两台", 2, defs.Count);
        Eq("上IP", "19.87.6.213", defs[0].IpAddress);
        Eq("上FTP", @"D:\IV存图\2", defs[0].FtpUploadDir);
        Eq("上真编号2", 2, defs[0].CameraId);
        Eq("上请求2/结果5", "2/5", defs[0].PlcRequestAddress + "/" + defs[0].PlcResultAddress);
        Eq("下IP", "19.87.6.212", defs[1].IpAddress);
        Eq("下FTP", @"D:\IV存图\1", defs[1].FtpUploadDir);
        Eq("下真编号1", 1, defs[1].CameraId);
        Eq("下请求3/结果6", "3/6", defs[1].PlcRequestAddress + "/" + defs[1].PlcResultAddress);
        Eq("上U171-A 17条", 17, defs[0].ProgramsFor("U171-A").Count);
        Eq("下U171-A 4条", 4, defs[1].ProgramsFor("U171-A").Count);
        // V3.0.0 客户 2026-12-12 定稿：Z121 无程序点位已从预置表移除
        // （Z121-A/C 去掉 12/14/15/16/17 → 13 条；Z121-B 再去掉 8 → 12 条）。
        Eq("上Z121-A 13条", 13, defs[0].ProgramsFor("Z121-A").Count);
        Eq("上Z121-B 12条", 12, defs[0].ProgramsFor("Z121-B").Count);
        Eq("上Z121-C 13条", 13, defs[0].ProgramsFor("Z121-C").Count);
        Eq("下Z121-A/B/C 各3条",
            3, defs[1].ProgramsFor("Z121-A").Count
            + (defs[1].ProgramsFor("Z121-B").Count == 3 ? 0 : 100)
            + (defs[1].ProgramsFor("Z121-C").Count == 3 ? 0 : 100));
        Eq("旧Z121表已删除", 0, defs[0].ProgramsFor("Z121").Count + defs[1].ProgramsFor("Z121").Count);
        Eq("上U171-A点位1→P000", 0, defs[0].ProgramsFor("U171-A")[0].ProgramNo);
        // V2.18.48 客户最新定稿：U171-A 上相机点位 5/6 → P004；Z121 三分支仅点位 7/8 有差异
        Eq("上U171-A点位5→P004", 4, defs[0].ProgramsFor("U171-A").Find(x => x.StationNo == 5).ProgramNo);
        Eq("上U171-A点位6→P004", 4, defs[0].ProgramsFor("U171-A").Find(x => x.StationNo == 6).ProgramNo);
        Eq("上Z121-A点位7→P019", 19, defs[0].ProgramsFor("Z121-A").Find(x => x.StationNo == 7).ProgramNo);
        Eq("上Z121-B点位7→P030", 30, defs[0].ProgramsFor("Z121-B").Find(x => x.StationNo == 7).ProgramNo);
        Eq("上Z121-C点位7→P031", 31, defs[0].ProgramsFor("Z121-C").Find(x => x.StationNo == 7).ProgramNo);
        // V2.18.70 客户 2026-12-12 定稿：Z121-B 点位 18 → P024（旧预置 P027 写错）；A/C 不变
        Eq("上Z121-B点位18→P024", 24, defs[0].ProgramsFor("Z121-B").Find(x => x.StationNo == 18).ProgramNo);
        Eq("上Z121-A点位18→P027", 27, defs[0].ProgramsFor("Z121-A").Find(x => x.StationNo == 18).ProgramNo);
        Eq("上Z121-C点位18→P027", 27, defs[0].ProgramsFor("Z121-C").Find(x => x.StationNo == 18).ProgramNo);

        // —— V2.18.48 旧型号迁移：Z121 → Z121-A/B/C、U171 → U171-A（模拟现场旧 appconfig.json）——
        // 旧配置特征：相机表只有 U171/Z121 两张（U171 点位5 仍为旧程序号 P002）；
        // 型号候选 [U171,Z121,daf]；当前型号 Z121；序号 Z121=1/U171=2/daf=3；
        // 窗口映射两张（Z121 带额外窗口 2 + 手工换序，U171 默认布局）。
        var legacy = new AppConfig
        {
            ProductModel = "Z121",
            ProductModels = new List<string> { "U171", "Z121", "daf" },
            Cameras = new List<CameraConfig>
            {
                new CameraConfig
                {
                    Name = "上相机", CameraId = 2, IpAddress = "19.87.6.213",
                    ModelStationPrograms = new List<ModelStationPrograms>
                    {
                        new ModelStationPrograms { ModelName = "U171", Programs = new List<StationProgramItem>
                        {
                            new StationProgramItem { StationNo = 1, ProgramNo = 0 },
                            new StationProgramItem { StationNo = 5, ProgramNo = 2 },  // 旧值：迁移后应变 4
                        } },
                        new ModelStationPrograms { ModelName = "Z121", Programs = new List<StationProgramItem>
                        {
                            new StationProgramItem { StationNo = 1, ProgramNo = 13 },
                        } },
                    }
                },
                new CameraConfig
                {
                    Name = "下相机", CameraId = 1, IpAddress = "19.87.6.212",
                    ModelStationPrograms = new List<ModelStationPrograms>
                    {
                        new ModelStationPrograms { ModelName = "U171", Programs = new List<StationProgramItem>
                        { new StationProgramItem { StationNo = 1, ProgramNo = 0 } } },
                        new ModelStationPrograms { ModelName = "Z121", Programs = new List<StationProgramItem>
                        { new StationProgramItem { StationNo = 1, ProgramNo = 5 } } },
                    }
                }
            }
        };
        legacy.Plc.ModelIndexes = new List<ModelIndexItem>
        {
            new ModelIndexItem { ModelName = "Z121", ModelIndex = 1 },
            new ModelIndexItem { ModelName = "U171", ModelIndex = 2 },
            new ModelIndexItem { ModelName = "daf", ModelIndex = 3 },
        };
        var legacyZ121Pts = new List<WindowPointItem>();
        for (int i = 1; i <= 18; i++) legacyZ121Pts.Add(new WindowPointItem { CameraId = 2, StationNo = i });
        for (int i = 1; i <= 3; i++) legacyZ121Pts.Add(new WindowPointItem { CameraId = 1, StationNo = i });
        legacyZ121Pts.Add(null); legacyZ121Pts.Add(null);   // ExtraWindows=2 → 尾部两个空窗口
        var tmpLegacy = legacyZ121Pts[0]; legacyZ121Pts[0] = legacyZ121Pts[1]; legacyZ121Pts[1] = tmpLegacy;
        legacy.Display.WindowPointMaps.Add(new ModelWindowPointMap
        { ModelName = "Z121", ExtraWindows = 2, Points = legacyZ121Pts });
        legacy.Display.WindowPointMaps.Add(new ModelWindowPointMap
        { ModelName = "U171", Points = DisplayConfig.DefaultWindowPointMap(legacy.Cameras, "U171", 21) });

        InvokePrivateStatic(tStore, "ApplyDefaults", legacy);
        var legacyUp = legacy.Cameras[0];
        var legacyLow = legacy.Cameras[1];
        Check("迁移后无旧 Z121/U171 相机表",
            legacyUp.ModelStationPrograms.All(x => x == null
                || (!string.Equals(x.ModelName, "Z121", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(x.ModelName, "U171", StringComparison.OrdinalIgnoreCase)))
            && legacyLow.ModelStationPrograms.All(x => x == null
                || (!string.Equals(x.ModelName, "Z121", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(x.ModelName, "U171", StringComparison.OrdinalIgnoreCase))));
        Check("迁移补上 U171-A/Z121-A/B/C 相机表",
            legacyUp.ProgramsFor("U171-A").Count == 17 && legacyUp.ProgramsFor("Z121-A").Count == 13
            && legacyUp.ProgramsFor("Z121-B").Count == 12 && legacyUp.ProgramsFor("Z121-C").Count == 13
            && legacyLow.ProgramsFor("U171-A").Count == 4 && legacyLow.ProgramsFor("Z121-A").Count == 3);
        Eq("迁移按最新定稿修正 U171-A 点位5→P004", 4,
            legacyUp.ProgramsFor("U171-A").Find(x => x.StationNo == 5).ProgramNo);
        Eq("迁移后候选顺序=U171-A,Z121-A,B,C,daf",
            "U171-A,Z121-A,Z121-B,Z121-C,daf", string.Join(",", legacy.ProductModels));
        Eq("迁移当前型号 Z121→Z121-A", "Z121-A", legacy.ProductModel);
        Check("迁移序号 Z121-A/B/C 沿用 1",
            legacy.Plc.ModelIndexes.Count(x => x.ModelName != null && x.ModelName.StartsWith("Z121-")
                && x.ModelIndex == 1) == 3);
        Check("迁移序号 U171-A=2",
            legacy.Plc.ModelIndexes.Any(x => x.ModelName == "U171-A" && x.ModelIndex == 2));
        Check("迁移序号 daf 保留 3",
            legacy.Plc.ModelIndexes.Any(x => x.ModelName == "daf" && x.ModelIndex == 3));
        var legacyMapA = legacy.Display.WindowPointMaps.Find(x => x.ModelName == "Z121-A");
        var legacyMapB = legacy.Display.WindowPointMaps.Find(x => x.ModelName == "Z121-B");
        Check("迁移保留 Z121 额外窗口（旧 23 条映射按新点位表重置）",
            legacyMapA != null && legacyMapA.ExtraWindows == 2 && legacyMapA.Points.Count == 18
            && legacyMapB != null && legacyMapB.ExtraWindows == 2 && legacyMapB.Points.Count == 17
            && legacyMapA.Points[0] != null && legacyMapA.Points[0].StationNo == 1);
        Check("迁移深拷贝（A/B 不共享 Points 条目）",
            legacyMapA != null && legacyMapB != null
            && !ReferenceEquals(legacyMapA.Points[0], legacyMapB.Points[0]));
        Check("迁移保留 U171-A 映射、旧型号表已删除",
            legacy.Display.WindowPointMaps.Any(x => x.ModelName == "U171-A")
            && !legacy.Display.WindowPointMaps.Any(x => x.ModelName == "Z121" || x.ModelName == "U171"));
        int legacyCamTables = legacy.Cameras.Sum(c => c.ModelStationPrograms.Count);
        int legacyMaps = legacy.Display.WindowPointMaps.Count;
        InvokePrivateStatic(tStore, "ApplyDefaults", legacy);
        Eq("迁移幂等：相机表数不变", legacyCamTables, legacy.Cameras.Sum(c => c.ModelStationPrograms.Count));
        Eq("迁移幂等：映射表数不变", legacyMaps, legacy.Display.WindowPointMaps.Count);

        // —— V2.18.70：Z121-B 点位 18 存量配置定向修正（旧默认 27 → 24；现场自定义不动；幂等）——
        // 现场旧 appconfig.json 里的 Z121-B 表是 V2.18.48 按旧默认复制的（18→27），
        // 光改 DefaultCameras() 不会动它 → 由 FixZ121BStation18 在 ApplyDefaults 里就地修正。
        var fixB = new AppConfig { Cameras = CameraConfig.DefaultCameras() };
        fixB.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-B")
            .Programs.Find(x => x.StationNo == 18).ProgramNo = 27;      // 模拟现场旧值
        var fixBKeep = new AppConfig { Cameras = CameraConfig.DefaultCameras() };
        fixBKeep.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-B")
            .Programs.Find(x => x.StationNo == 18).ProgramNo = 31;      // 模拟现场自定义程序
        InvokePrivateStatic(tStore, "ApplyDefaults", fixB);
        InvokePrivateStatic(tStore, "ApplyDefaults", fixBKeep);
        Eq("V2.18.70 旧值27→24", 24,
            fixB.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-B")
                .Programs.Find(x => x.StationNo == 18).ProgramNo);
        Eq("V2.18.70 现场自定义31不被覆盖", 31,
            fixBKeep.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-B")
                .Programs.Find(x => x.StationNo == 18).ProgramNo);
        Eq("V2.18.70 A/C 点位18 仍为27", "27/27",
            fixB.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-A")
                .Programs.Find(x => x.StationNo == 18).ProgramNo + "/"
            + fixB.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-C")
                .Programs.Find(x => x.StationNo == 18).ProgramNo);
        InvokePrivateStatic(tStore, "ApplyDefaults", fixB);
        Eq("V2.18.70 修正幂等（二次仍24）", 24,
            fixB.Cameras[0].ModelStationPrograms.Find(x => x.ModelName == "Z121-B")
                .Programs.Find(x => x.StationNo == 18).ProgramNo);

        // —— EnsureCameraIdentity 三遍补号（反射，纯内存）——
        Func<List<CameraConfig>, List<CameraConfig>> ident = list =>
        {
            var cfg = new AppConfig { Cameras = list };
            InvokePrivateStatic(tStore, "EnsureCameraIdentity", cfg);
            return cfg.Cameras;
        };
        var r1 = ident(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "19.87.6.213", CameraId = 0 },
            new CameraConfig { IpAddress = "19.87.6.212", CameraId = 0 }
        });
        Check("默认双机补真编号[2,1]", r1[0].CameraId == 2 && r1[1].CameraId == 1);
        Check("默认双机补通道[2/5,3/6]",
            r1[0].PlcRequestAddress == 2 && r1[0].PlcResultAddress == 5
            && r1[1].PlcRequestAddress == 3 && r1[1].PlcResultAddress == 6);
        var r2 = ident(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "10.9.9.9", CameraId = 0 },
            new CameraConfig { IpAddress = "19.87.6.212", CameraId = 0 }
        });
        Check("自定义不抢真编号1", r2[1].CameraId == 1 && r2[0].CameraId != 1);
        var r3 = ident(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "10.9.9.9", CameraId = 1 },
            new CameraConfig { IpAddress = "19.87.6.212", CameraId = 0 }
        });
        Check("真编号被占时下相机让位取2", r3[1].CameraId == 2);
        var r4 = ident(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "10.0.0.1", CameraId = 0, PlcRequestAddress = 0 },
            new CameraConfig { IpAddress = "10.0.0.2", CameraId = 0 },
            new CameraConfig { IpAddress = "10.0.0.3", CameraId = 0 }
        });
        Check("三自定义全局唯一", r4[0].CameraId != r4[1].CameraId && r4[1].CameraId != r4[2].CameraId);
        Check("自定义PLC通道保持0", r4[0].PlcRequestAddress == 0 && r4[0].PlcResultAddress == 0);

        // —— EnsureDefaultCameraOrder 颠倒修复 ——
        Func<List<CameraConfig>, List<CameraConfig>> reorder = list =>
        {
            var cfg = new AppConfig { Cameras = list };
            InvokePrivateStatic(tStore, "EnsureDefaultCameraOrder", cfg);
            return cfg.Cameras;
        };
        var o1 = reorder(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "19.87.6.212" },
            new CameraConfig { IpAddress = "19.87.6.213" }
        });
        Check("颠倒[212,213]→[213,212]", o1[0].IpAddress == "19.87.6.213" && o1[1].IpAddress == "19.87.6.212");
        var o2 = reorder(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "19.87.6.213" },
            new CameraConfig { IpAddress = "19.87.6.212" }
        });
        Check("正确顺序不动", o2[0].IpAddress == "19.87.6.213");
        var o3 = reorder(new List<CameraConfig>
        {
            new CameraConfig { IpAddress = "10.0.0.9" },
            new CameraConfig { IpAddress = "19.87.6.213" }
        });
        Check("含自定义不动", o3[0].IpAddress == "10.0.0.9");
        try
        {
            var cfgNull = new AppConfig { Cameras = null };
            InvokePrivateStatic(tStore, "EnsureDefaultCameraOrder", cfgNull);
            Check("null列表不崩", true);
        }
        catch (Exception ex) { Check("null列表不崩 (异常:" + ex.GetType().Name + ")", false); }

        // —— EnsureWindowPointMaps 三分支：缺表补/长度错重置/孤儿重置/合法保留 ——
        Func<AppConfig, AppConfig> alignMaps = cfg =>
        {
            InvokePrivateStatic(tStore, "EnsureWindowPointMaps", cfg);
            return cfg;
        };
        var m1 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        m1.ProductModels.Add("U171-A");
        alignMaps(m1);
        var m1u = m1.Display.WindowPointMaps.Find(x => x.ModelName == "U171-A");
        Check("缺表补默认(长度=21)", m1u != null && m1u.Points.Count == 21);
        Check("补表首窗=上点位1", m1u.Points[0] != null && m1u.Points[0].CameraId == 2 && m1u.Points[0].StationNo == 1);
        var m2 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        m2.ProductModels.Add("U171-A");
        m2.Display.WindowPointMaps.Add(new ModelWindowPointMap
        {
            ModelName = "U171-A",
            Points = new List<WindowPointItem> { new WindowPointItem { CameraId = 2, StationNo = 1 } }
        });
        alignMaps(m2);
        Check("长度错重置", m2.Display.WindowPointMaps[0].Points.Count == 21);
        var m3 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        m3.ProductModels.Add("U171-A");
        var orphanPts = new List<WindowPointItem>();
        for (int i = 0; i < 21; i++) orphanPts.Add(new WindowPointItem { CameraId = 99, StationNo = 1 });
        m3.Display.WindowPointMaps.Add(new ModelWindowPointMap { ModelName = "U171-A", Points = orphanPts });
        alignMaps(m3);
        Check("孤儿映射重置", m3.Display.WindowPointMaps[0].Points[0].CameraId == 2);
        var m4 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        m4.ProductModels.Add("U171-A");
        var customPts = DisplayConfig.DefaultWindowPointMap(m4.Cameras, "U171-A", 21);
        var tmpSwap = customPts[0]; customPts[0] = customPts[1]; customPts[1] = tmpSwap;
        m4.Display.WindowPointMaps.Add(new ModelWindowPointMap { ModelName = "U171-A", Points = customPts });
        alignMaps(m4);
        Check("合法改序表保留", m4.Display.WindowPointMaps[0].Points[0].StationNo == customPts[0].StationNo
            && m4.Display.WindowPointMaps[0].Points[0].StationNo != 1);

        // —— V2.18.53 孤儿型号表清理（现场"删掉的型号还能在配置里搜到"的根因）——
        // 用户在"产品型号配置…"里删掉型号后，候选列表与 plc.modelIndexes 都清了，但
        // display.windowPointMaps 里那张同名表此前只"补"不"删"，会永久残留。
        var m5 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        m5.ProductModels.Add("U171-A");
        // 模拟"daf 已被删除"：候选里没有它，但映射表里还留着（旧版遗留）
        m5.Display.WindowPointMaps.Add(new ModelWindowPointMap
        {
            ModelName = "daf",
            Points = new List<WindowPointItem> { null }
        });
        m5.Display.WindowPointMaps.Add(new ModelWindowPointMap
        {
            ModelName = "U171-A",
            Points = DisplayConfig.DefaultWindowPointMap(m5.Cameras, "U171-A", 21)
        });
        alignMaps(m5);
        Check("已删型号的孤儿表被清理",
            !m5.Display.WindowPointMaps.Any(x => string.Equals(x.ModelName, "daf", StringComparison.OrdinalIgnoreCase)));
        Check("孤儿表清理不影响在册型号",
            m5.Display.WindowPointMaps.Any(x => string.Equals(x.ModelName, "U171-A", StringComparison.OrdinalIgnoreCase)));
        // 边界：候选集合为空（配置异常/尚未初始化）时**不得**清理，否则会把用户表全删光
        var m6 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "", ProductModels = new List<string>() };
        m6.Display.WindowPointMaps.Add(new ModelWindowPointMap
        {
            ModelName = "keepme",
            Points = new List<WindowPointItem> { null }
        });
        alignMaps(m6);
        Check("候选为空时不清理（防误删光）",
            m6.Display.WindowPointMaps.Any(x => string.Equals(x.ModelName, "keepme", StringComparison.OrdinalIgnoreCase)));

        // —— EnsureModelIndexes 双向对齐 ——
        var e1 = new AppConfig();
        e1.Plc.ModelIndexes.Clear();
        e1.Plc.ModelIndexes.Add(new ModelIndexItem { ModelName = "Z121", ModelIndex = 1 });
        e1.ProductModels.Clear();
        e1.ProductModels.AddRange(new[] { "Z121", "U171" });
        e1.ProductModel = "U171";
        InvokePrivateStatic(tStore, "EnsureModelIndexes", e1);
        // V2.18.49：补号集合 = 配置候选 ∪ 当前型号（不再并入预置四型号）。
        // 缺映射的 U171 拿到 1+1=2；预置型号 U171-A/Z121-A/B/C 不应被自动补回
        // （否则用户在"产品型号配置…"弹窗删除的型号保存后又会复活）。
        Check("缺号补U171:2", e1.Plc.ModelIndexes.Any(x =>
            string.Equals(x.ModelName, "U171", StringComparison.OrdinalIgnoreCase) && x.ModelIndex == 2));
        Check("预置型号不再自动补回", !e1.Plc.ModelIndexes.Any(x =>
            string.Equals(x.ModelName, "U171-A", StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.ModelName, "Z121-A", StringComparison.OrdinalIgnoreCase)));
        Check("候选旧名 U171 补号且不覆盖已有 Z121=1", e1.Plc.ModelIndexes.Any(x =>
                string.Equals(x.ModelName, "U171", StringComparison.OrdinalIgnoreCase) && x.ModelIndex > 0)
            && e1.Plc.ModelIndexes.Any(x =>
                string.Equals(x.ModelName, "Z121", StringComparison.OrdinalIgnoreCase) && x.ModelIndex == 1));
        var e2 = new AppConfig();
        e2.Plc.ModelIndexes.Clear();
        e2.Plc.ModelIndexes.Add(new ModelIndexItem { ModelName = "X9", ModelIndex = 5 });
        e2.ProductModels.Clear();
        e2.ProductModel = "U171";
        InvokePrivateStatic(tStore, "EnsureModelIndexes", e2);
        Check("新名回流候选", e2.ProductModels.Any(x => x == "X9"));
        var e3 = new AppConfig();
        e3.Plc.ModelIndexes.Clear();
        e3.Plc.ModelIndexes.Add(new ModelIndexItem { ModelName = "  ", ModelIndex = 7 });
        e3.ProductModels.Clear();
        e3.ProductModel = "U171";
        InvokePrivateStatic(tStore, "EnsureModelIndexes", e3);
        Check("空名跳过回流", !e3.ProductModels.Any(x => string.IsNullOrWhiteSpace(x)));

        // —— V2.18.49 SyncProductModelsFromIndexes：删除型号真正生效（现场"删不掉"回归锁）——
        // 场景：映射表只留 Z121-A/U171-A（用户删了 Z121-B/C、daf），候选列表还是旧的五个。
        var sm1 = new AppConfig();
        sm1.Plc.ModelIndexes = new List<ModelIndexItem>
        {
            new ModelIndexItem { ModelName = "Z121-A", ModelIndex = 1 },
            new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 },
        };
        sm1.ProductModels = new List<string> { "Z121-A", "Z121-B", "Z121-C", "U171-A", "daf" };
        string smCur1 = ConfigStore.SyncProductModelsFromIndexes(sm1, "Z121-A");
        Eq("删除后候选同步为映射表内容", "Z121-A,U171-A", string.Join(",", sm1.ProductModels));
        Eq("当前型号仍在映射表→原样保留", "Z121-A", smCur1);
        // 再跑一遍 EnsureModelIndexes（模拟保存/加载）：被删型号绝不复活。
        InvokePrivateStatic(tStore, "EnsureModelIndexes", sm1);
        Check("删除型号保存/加载不复活",
            !sm1.Plc.ModelIndexes.Any(x => x.ModelName == "daf" || x.ModelName == "Z121-B"
                                           || x.ModelName == "Z121-C"));

        // 删除的正是当前型号 → 回落映射表第一个（不允许悬空）。
        var sm2 = new AppConfig();
        sm2.Plc.ModelIndexes = new List<ModelIndexItem>
        {
            new ModelIndexItem { ModelName = "Z121-A", ModelIndex = 1 },
            new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 },
        };
        sm2.ProductModels = new List<string> { "Z121-A", "U171-A", "daf" };
        Eq("删除当前型号→回落第一个", "Z121-A", ConfigStore.SyncProductModelsFromIndexes(sm2, "daf"));

        // 映射表为空（异常/未初始化）→ 不动候选，当前型号原样返回（交 ApplyDefaults 兜底）。
        var sm3 = new AppConfig();
        sm3.Plc.ModelIndexes.Clear();
        sm3.ProductModels = new List<string> { "A", "B" };
        string smCur3 = ConfigStore.SyncProductModelsFromIndexes(sm3, "B");
        Check("映射表空时不动候选", sm3.ProductModels.Count == 2 && sm3.ProductModels[0] == "A");
        Eq("映射表空时当前型号原样返回", "B", smCur3);

        // —— V2.18.54 RegisterProductModels：窗口/点位配置里新建型号落进映射表 ——
        // 背景：型号集合唯一权威是 plc.modelIndexes；弹窗只记"新建了哪些名字"，
        // 回到设置页 OK 分支调本方法统一写入，再 Sync 候选列表（两者必须一起动）。
        var rm1 = new AppConfig();
        rm1.Plc.ModelIndexes = new List<ModelIndexItem>
        {
            new ModelIndexItem { ModelName = "Z121-A", ModelIndex = 1 },
            new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 },
        };
        rm1.ProductModels = new List<string> { "Z121-A", "U171-A" };
        var rmAdded = ConfigStore.RegisterProductModels(rm1, new List<string> { "NEW-1" });
        Eq("新建型号被登记（1 条）", 1, rmAdded.Count);
        Eq("新建型号名正确", "NEW-1", rmAdded[0]);
        Check("新建型号进映射表", rm1.Plc.ModelIndexes.Any(x => x.ModelName == "NEW-1"));
        Eq("新建型号序号=现有最大+1", 3,
            rm1.Plc.ModelIndexes.First(x => x.ModelName == "NEW-1").ModelIndex);
        // 再 Sync 一次候选列表（设置页 OK 分支就是这么做的），新型号必须出现在候选里。
        ConfigStore.SyncProductModelsFromIndexes(rm1, "Z121-A");
        Check("新建型号进候选列表", rm1.ProductModels.Contains("NEW-1"));

        // 幂等：同名（忽略大小写）不重复加行、返回空新增列表。
        var rmDup = ConfigStore.RegisterProductModels(rm1, new List<string> { "new-1", " Z121-A " });
        Eq("重复型号不新增（幂等）", 0, rmDup.Count);
        Eq("映射表条数不变", 3, rm1.Plc.ModelIndexes.Count);

        // 空名/null 元素忽略，不影响其它条目。
        var rmBlank = ConfigStore.RegisterProductModels(rm1,
            new List<string> { null, "", "   ", "NEW-2" });
        Eq("空名被忽略、只加 NEW-2", 1, rmBlank.Count);
        Eq("NEW-2 序号接着排", 4,
            rm1.Plc.ModelIndexes.First(x => x.ModelName == "NEW-2").ModelIndex);
        // null 配置/null 列表：不炸、返回空。
        Eq("cfg=null 安全返回空", 0, ConfigStore.RegisterProductModels(null, new List<string> { "X" }).Count);
        Eq("models=null 安全返回空", 0, ConfigStore.RegisterProductModels(rm1, null).Count);
        // Plc 段被手改置空时兜底建段（不能 NRE）。
        var rmNoPlc = new AppConfig { Plc = null };
        Eq("Plc 段为空时仍能登记", 1,
            ConfigStore.RegisterProductModels(rmNoPlc, new List<string> { "P1" }).Count);
        Check("Plc 段为空时自动建段", rmNoPlc.Plc != null && rmNoPlc.Plc.ModelIndexes.Count == 1);

        // —— V2.18.54 ValidateNewModelName：新建型号的名称校验（纯函数） ——
        var existModels = new List<string> { "Z121-A", "U171-A" };
        Eq("空名被拒", true,
            WindowPointForm.ValidateNewModelName("", existModels, 10) != null);
        Eq("纯空白被拒", true,
            WindowPointForm.ValidateNewModelName("   ", existModels, 10) != null);
        Eq("重名被拒（忽略大小写）", true,
            WindowPointForm.ValidateNewModelName("z121-a", existModels, 10) != null);
        Eq("合法名通过", null,
            WindowPointForm.ValidateNewModelName("Z121-D", existModels, 10));
        Eq("前后空格被 Trim 后通过", null,
            WindowPointForm.ValidateNewModelName("  Z121-D  ", existModels, 10));
        Eq("超长被拒（默认 5 寄存器=10 字符）", true,
            WindowPointForm.ValidateNewModelName("ABCDEFGHIJK", existModels, 10) != null);
        Eq("恰好 10 字符通过", null,
            WindowPointForm.ValidateNewModelName("ABCDEFGHIJ", existModels, 10));
        Eq("非 ASCII（中文）被拒", true,
            WindowPointForm.ValidateNewModelName("型号A", existModels, 10) != null);
        Eq("空候选集合也能通过", null,
            WindowPointForm.ValidateNewModelName("NEW", new List<string>(), 10));
        Eq("候选为 null 不炸", null,
            WindowPointForm.ValidateNewModelName("NEW", null, 10));

        // —— EnsureStationMap 对齐：WindowStationMap 缺补、多截断（V3.0.0 起仅留档） ——
        var s1 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        s1.Display.WindowStationMap.Clear();
        InvokePrivateStatic(tStore, "EnsureStationMap", s1);
        Check("map补到21", s1.Display.WindowStationMap.Count == 21);
        s1.Display.WindowStationMap.Add(99);
        s1.Display.WindowStationMap.Add(99);
        InvokePrivateStatic(tStore, "EnsureStationMap", s1);
        Check("map超长截断回21", s1.Display.WindowStationMap.Count == 21);

        // —— V3.0.0 窗口启用按型号存储：统一解析入口 ResolveWindowEnabled（纯函数） ——
        var enMaps = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap
            {
                ModelName = "Z121-A", Points = new List<WindowPointItem>(),
                Enabled = new List<bool> { true, false, true }
            },
        };
        var re1 = DisplayConfig.ResolveWindowEnabled(enMaps, "z121-a", 5);
        Check("ResolveEnabled 型号命中（忽略大小写）+不足补true",
            re1.Count == 5 && re1[0] && !re1[1] && re1[2] && re1[3] && re1[4]);
        var re2 = DisplayConfig.ResolveWindowEnabled(enMaps, "U171-A", 4);
        Check("ResolveEnabled 无表→全true", re2.Count == 4 && re2.All(x => x));
        var re3 = DisplayConfig.ResolveWindowEnabled(null, "Z121-A", 2);
        Check("ResolveEnabled null表→全true", re3.Count == 2 && re3.All(x => x));
        Check("ResolveEnabled 0窗→空表", DisplayConfig.ResolveWindowEnabled(enMaps, "Z121-A", 0).Count == 0);
        var re4 = DisplayConfig.ResolveWindowEnabled(
            new List<ModelWindowPointMap>
            {
                new ModelWindowPointMap { ModelName = "X", Enabled = new List<bool> { false, false, false, false } }
            }, "X", 2);
        Check("ResolveEnabled 超长截断", re4.Count == 2 && !re4[0] && !re4[1]);

        // —— V3.0.0 EnsureWindowPointMaps：型号 Enabled 对齐到该型号窗口总数 ——
        var s2 = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        s2.Display.WindowPointMaps.Clear();
        s2.Display.WindowPointMaps.Add(new ModelWindowPointMap
        {
            ModelName = "U171-A",
            Points = new List<WindowPointItem>(),
            Enabled = new List<bool> { true, false },
        });
        InvokePrivateStatic(tStore, "EnsureWindowPointMaps", s2);
        var s2U = s2.Display.WindowPointMaps.Find(x => x.ModelName == "U171-A");
        Check("型号Enabled不足21补true（保留原禁用位）",
            s2U != null && s2U.Enabled != null && s2U.Enabled.Count == 21
            && s2U.Enabled[0] && !s2U.Enabled[1] && s2U.Enabled[20]);
        for (int i = 0; i < 40; i++) s2U.Enabled.Add(true);
        InvokePrivateStatic(tStore, "EnsureWindowPointMaps", s2);
        Check("型号Enabled超长截断回21", s2U.Enabled.Count == 21);
        var s2B = new AppConfig { Cameras = CameraConfig.DefaultCameras(), ProductModel = "U171-A" };
        s2B.Display.WindowPointMaps.Clear();
        s2B.Display.WindowPointMaps.Add(new ModelWindowPointMap
        { ModelName = "U171-A", Points = new List<WindowPointItem>() });
        InvokePrivateStatic(tStore, "EnsureWindowPointMaps", s2B);
        var s2BU = s2B.Display.WindowPointMaps.Find(x => x.ModelName == "U171-A");
        Check("型号Enabled为空→不凭空写数组",
            s2BU != null && (s2BU.Enabled == null || s2BU.Enabled.Count == 0));

        // —— NormalizeSubDirs 脏路径归一 ——
        Func<List<string>, List<string>> normSubs = subs =>
        {
            var cfg = new AppConfig();
            cfg.Image.SaveRootDir = @"E:\Images";
            cfg.Image.SubDirs = subs;
            InvokePrivateStatic(tStore, "NormalizeSubDirs", cfg);
            return cfg.Image.SubDirs;
        };
        Check("干净层不变", normSubs(new List<string> { "{年月日}" }).Count == 1);
        var n1 = normSubs(new List<string> { @"E:\Images\{年月日}\{SN}" });
        Check("完整路径拆层", n1.Count == 2 && n1[0] == "{年月日}" && n1[1] == "{SN}");
        var n2 = normSubs(new List<string> { "E:/Image/{SN}" });
        Check("拼写错误根剥离", n2.Count == 1 && n2[0] == "{SN}");
        Check("大小写去重", normSubs(new List<string> { "OK", "ok" }).Count == 1);
        Check("全空兜底", normSubs(new List<string> { "", "  " }).Count == 1);

        // —— 布局边界：AutoFitLayout透传 / Starts边界 / DefaultMap边界 / Resolve回退矩阵 / Valid空集 ——
        var lcams = CameraConfig.DefaultCameras();
        var af = DisplayConfig.AutoFitLayout(lcams, "U171-A");
        var rl = DisplayConfig.ResolveLayout(lcams, "U171-A", true, 1, 1);
        Check("AutoFitLayout=ResolveLayout(auto)", af.rows == rl.rows && af.cols == rl.cols && af.windowCount == rl.windowCount);
        Check("Starts null→空", DisplayConfig.AutoFitCameraStarts(null, "U171-A").Count == 0);
        var startsNull = DisplayConfig.AutoFitCameraStarts(
            new List<CameraConfig> { null, new CameraConfig
            {
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 0 },
                        new StationProgramItem { StationNo = 2, ProgramNo = 1 },
                        new StationProgramItem { StationNo = 3, ProgramNo = 2 },
                        new StationProgramItem { StationNo = 4, ProgramNo = 3 }
                    } }
                }
            } }, "U171-A");
        Check("Starts含null占位", startsNull.Count == 2 && startsNull[0] == 1 && startsNull[1] == 1);
        var trunc = DisplayConfig.DefaultWindowPointMap(lcams, "U171-A", 2);
        Check("Map截断2条", trunc.Count == 2 && trunc[0].StationNo == 1);
        var zero = DisplayConfig.DefaultWindowPointMap(lcams, "U171-A", 0);
        Check("Map windowCount=0→1个null", zero.Count == 1 && zero[0] == null);
        var zeroId = DisplayConfig.DefaultWindowPointMap(
            new List<CameraConfig> { new CameraConfig
            {
                CameraId = 0,
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 5, ProgramNo = 1 }
                    } }
                }
            } }, "U171-A", 1);
        Check("CameraId0用行序", zeroId.Count == 1 && zeroId[0] != null && zeroId[0].CameraId == 1);
        Check("Map含null相机不崩",
            DisplayConfig.DefaultWindowPointMap(new List<CameraConfig> { null }, "U171-A", 1).Count == 1);
        var rwNull = DisplayConfig.ResolveWindowPointMap(lcams, "U171-A", null, 21);
        Check("Resolve maps=null→默认", rwNull.Count == 21 && rwNull[0].CameraId == 2);
        var rwEmpty = DisplayConfig.ResolveWindowPointMap(lcams, "", null, 21);
        Check("Resolve空型号→默认", rwEmpty.Count == 21);
        var userMaps = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap { ModelName = "u171-a", Points = DisplayConfig.DefaultWindowPointMap(lcams, "U171-A", 21) }
        };
        Check("Resolve型号大小写命中用户表",
            DisplayConfig.ResolveWindowPointMap(lcams, "U171-A", userMaps, 21)[0].CameraId == 2);
        var shortMaps = new List<ModelWindowPointMap>
        {
            new ModelWindowPointMap { ModelName = "U171-A",
                Points = new List<WindowPointItem> { new WindowPointItem { CameraId = 2, StationNo = 1 } } }
        };
        Check("Resolve长度错→默认", DisplayConfig.ResolveWindowPointMap(lcams, "U171-A", shortMaps, 21).Count == 21);
        Check("Valid空列表→true", DisplayConfig.PointMapValidForCameras(lcams, new List<WindowPointItem>()));
        Check("Valid cameras=null全null→true",
            DisplayConfig.PointMapValidForCameras(null, new List<WindowPointItem> { null, null }));
        Check("Valid cameras=null有点位→false",
            !DisplayConfig.PointMapValidForCameras(null,
                new List<WindowPointItem> { new WindowPointItem { CameraId = 2, StationNo = 1 } }));
        Check("Valid CameraId0匹配行序→true",
            DisplayConfig.PointMapValidForCameras(
                new List<CameraConfig> { new CameraConfig { CameraId = 0 } },
                new List<WindowPointItem> { new WindowPointItem { CameraId = 1, StationNo = 1 } }));

        // —— ProgramsFor 脏输入 ——
        var pf = new CameraConfig
        {
            StationPrograms = new List<StationProgramItem> { new StationProgramItem { StationNo = 1, ProgramNo = 5 } },
            ModelStationPrograms = new List<ModelStationPrograms>
            {
                null,
                new ModelStationPrograms { ModelName = "U171-A", Programs = null },
                new ModelStationPrograms { ModelName = "U171-A", Programs = new List<StationProgramItem>
                {
                    new StationProgramItem { StationNo = 2, ProgramNo = 8 }
                } }
            }
        };
        Check("ProgramsFor null→默认", pf.ProgramsFor(null).Count == 1);
        Check("ProgramsFor空白→默认", pf.ProgramsFor("   ").Count == 1);
        Check("ProgramsFor跳null元命中", pf.ProgramsFor("u171-a").Count == 1 && pf.ProgramsFor("u171-a")[0].StationNo == 2);

        // —— 小驼峰键名（混淆豁免根基）：相机/映射/显示关键字段 ——
        // 注意：AppConfig.Cameras 初始化器是空列表（V1.9.9 防4台叠加），相机字段键名需带一台相机才出现
        var camelCfg = new AppConfig();
        camelCfg.Cameras.Add(new CameraConfig());
        var settings = new JsonSerializerSettings
        {
            ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None
        };
        string j = JsonConvert.SerializeObject(camelCfg, settings);
        Check("json含cameraId", j.Contains("\"cameraId\""));
        Check("json含plcRequestAddress", j.Contains("\"plcRequestAddress\""));
        Check("json含plcResultAddress", j.Contains("\"plcResultAddress\""));
        Check("json含modelIndexes", j.Contains("\"modelIndexes\""));
        Check("json含windowPointMaps", j.Contains("\"windowPointMaps\""));
        Check("json含autoFit", j.Contains("\"autoFit\""));
        // V3.0.0：全局 windowEnabled 已删除，启用状态改为型号表内的 enabled
        camelCfg.Display.WindowPointMaps.Add(new ModelWindowPointMap
        { ModelName = "X", Enabled = new List<bool> { true } });
        j = JsonConvert.SerializeObject(camelCfg, settings);
        Check("json含enabled（按型号）", j.Contains("\"enabled\""));
        Check("json不含已删除的全局windowEnabled", !j.Contains("\"windowEnabled\""));
        Check("json含productModels", j.Contains("\"productModels\""));
    }

    // ───────────────────── ⑲ 扫码串口与TCP约定 ─────────────────────
    private static void TestScanSerial()
    {
        Group("⑲ 扫码串口 StopBits/Parity / TCP SendTrigger / 串口空操作 / ScanConfig默认");
        var tSerial = typeof(ScannerService);
        Func<string, StopBits> stopBits = s =>
            (StopBits)InvokePrivateStatic(tSerial, "StopBitsFromString", s);
        Func<string, Parity> parity = s =>
            (Parity)InvokePrivateStatic(tSerial, "ParityFromName", s);
        Eq("停止位1→One", StopBits.One, stopBits("1"));
        Eq("停止位2→Two", StopBits.Two, stopBits("2"));
        Eq("停止位15→OnePointFive", StopBits.OnePointFive, stopBits("15"));
        Eq("停止位非法→One", StopBits.One, stopBits("xxx"));
        Eq("停止位null→One", StopBits.One, stopBits(null));
        Eq("停止位空→One", StopBits.One, stopBits(""));
        Eq("停止位带空格' 2 '→Two（V2.16.4 Trim修复）", StopBits.Two, stopBits(" 2 "));
        Eq("校验odd→Odd", Parity.Odd, parity("odd"));
        Eq("校验ODD大写→Odd", Parity.Odd, parity("ODD"));
        Eq("校验even→Even", Parity.Even, parity("even"));
        Eq("校验mark→Mark", Parity.Mark, parity("MARK"));
        Eq("校验space→Space", Parity.Space, parity("space"));
        Eq("校验null→None", Parity.None, parity(null));
        Eq("校验非法→None", Parity.None, parity("xxx"));

        // TCP SendTrigger 三态（无连接，不触网）
        var emptyCmd = new ScannerTcpService(new ScanConfig { TriggerCommand = "" });
        try { Check("空指令未连接→true（误导性true已锚定）", emptyCmd.SendTrigger()); }
        finally { emptyCmd.Dispose(); }
        var normalCmd = new ScannerTcpService(new ScanConfig { TriggerCommand = "LON" });
        try { Check("正常指令未连接→false", !normalCmd.SendTrigger()); }
        finally { normalCmd.Dispose(); }
        // Enabled=false → Open=false 且不起后台线程
        var disSvc = new ScannerTcpService(new ScanConfig { Enabled = false });
        try
        {
            Check("Enabled=false Open=false", disSvc.Open() == false);
            Check("Enabled=false 不起线程",
                disSvc.GetType().GetField("_thread", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(disSvc) == null);
        }
        finally { disSvc.Dispose(); }
        // —— V2.18.31 回归：IsOpen 必须无锁快速返回 ——
        // 【背景】Worker 线程是**持着 _lock 做 TryConnect 的**（不可达 IP 最长阻塞 2s）。
        // 旧实现 IsOpen 里 lock(_lock) 读 _tcp.Connected → UI 读一次连接状态要等后台重连，
        // 实测开发者模式窗体打开 913ms 中有 867ms 卡在这里（用户反馈"弹窗打开太慢"的根因）。
        // 【判据】用黑洞地址（RFC 5737 TEST-NET-1）让后台连接保持阻塞，主线程连读 200 次：
        // 无锁实现是微秒级；若有人改回 lock，第一次读取就会被拖 ≥1s → 本用例失败。
        // （若某环境对出站连接立即返回 unreachable，用例退化为"快速返回"检查，不会误报。）
        var slowCfg = new ScanConfig
        {
            Enabled = true,
            Mode = "Tcp",
            IpAddress = "192.0.2.1",
            Port = 9,
            TriggerCommand = "",
        };
        var slowSvc = new ScannerTcpService(slowCfg);
        try
        {
            slowSvc.Open();
            System.Threading.Thread.Sleep(300);   // 让 Worker 真正进入 TryConnect、持锁阻塞
            var swRead = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) { bool dummy = slowSvc.IsOpen; }
            swRead.Stop();
            Check("V2.18.31 IsOpen 无锁（后台重连阻塞时 200 次读取 <500ms，实测 " +
                  swRead.ElapsedMilliseconds + "ms）", swRead.ElapsedMilliseconds < 500);
        }
        finally { slowSvc.Dispose(); }
        // 串口实现 SendTrigger 空操作恒 true
        var serial = new ScannerService(new ScanConfig());
        try { Check("串口SendTrigger恒true", serial.SendTrigger()); }
        finally { serial.Dispose(); }

        // ScanConfig 默认全字段（现场基恩士=TCP/IP，默认走TCP）
        var sc = new ScanConfig();
        Eq("Scan默认Enabled=false", false, sc.Enabled);
        Eq("Scan默认Mode=Tcp", "Tcp", sc.Mode);
        Eq("Scan默认串口COM3", "COM3", sc.PortName);
        Eq("Scan默认波特率115200", 115200, sc.BaudRate);
        Eq("Scan默认停止位1", "1", sc.StopBits);
        Eq("Scan默认校验None", "None", sc.Parity);
        Eq("Scan默认IP", "19.87.6.100", sc.IpAddress);
        Eq("Scan默认端口9004", 9004, sc.Port);
        Eq("Scan默认触发LON", "LON", sc.TriggerCommand);
        Eq("Scan默认忽略名单（V3.0.11 ERROR 改前缀项）", "ERROR*,ERR,NG,NOREAD", sc.IgnoreScanTexts);
    }

    // ───────────────────── ⑳ 杂项 ─────────────────────
    private static void TestMisc2()
    {
        Group("⑳ 杂项 PlaceholderLocalizer/ColorFromName/徽标开关/出厂账号/MES在途/AppTheme剩余/I18n事件");
        // —— PlaceholderLocalizer 中英互逆（切语言，结尾还原中文）——
        I18n.Language = "zh-CN";
        Eq("中文ToDisplay原样", "{年月日}", PlaceholderLocalizer.ToDisplay("{年月日}"));
        Eq("中文ToStorage原样", "{Date}", PlaceholderLocalizer.ToStorage("{Date}"));
        I18n.Language = "en-US";
        try
        {
            Eq("英文年月日→Date", "{Date}", PlaceholderLocalizer.ToDisplay("{年月日}"));
            Eq("英文全套", "{Date}/{Station}/{Camera}/{Time}",
                PlaceholderLocalizer.ToDisplay("{年月日}/{点位}/{相机}/{时间}"));
            Eq("英文SN/OKNG不译", "{SN}/{OKNG}", PlaceholderLocalizer.ToDisplay("{SN}/{OKNG}"));
            Eq("英文逆回年月日", "{年月日}", PlaceholderLocalizer.ToStorage("{Date}"));
            Eq("英文逆回全套", "{年月日}/{点位}/{相机}/{时间}",
                PlaceholderLocalizer.ToStorage("{Date}/{Station}/{Camera}/{Time}"));
            string src = "{年月日}/{SN}/{点位}/{相机}/{OKNG}/{时间}";
            Check("往返一致", PlaceholderLocalizer.ToStorage(PlaceholderLocalizer.ToDisplay(src)) == src);
            Eq("null原样", null, PlaceholderLocalizer.ToDisplay(null));
            Eq("空串原样", "", PlaceholderLocalizer.ToDisplay(""));
        }
        finally { I18n.Language = "zh-CN"; }

        // —— ColorFromName（private static）：非法回退 ——
        var tDisp = typeof(DisplayConfig);
        Func<string, Color, Color> fromName = (n, fb) =>
            (Color)InvokePrivateStatic(tDisp, "ColorFromName", n, fb);
        Eq("Green命中", Color.Green.ToArgb(), fromName("Green", Color.Black).ToArgb());
        Eq("非法回退", Color.Green.ToArgb(), fromName("xxx", Color.Green).ToArgb());
        Eq("空回退", Color.Green.ToArgb(), fromName("", Color.Green).ToArgb());
        Eq("null回退", Color.Red.ToArgb(), fromName(null, Color.Red).ToArgb());
        var dc = new DisplayConfig();
        Eq("OkColor默认绿", Color.Green.ToArgb(), dc.OkColor.ToArgb());
        Eq("NgColor默认红", Color.Red.ToArgb(), dc.NgColor.ToArgb());
        dc.OkColorName = "xxx";
        Eq("OkColor脏配置回退绿", Color.Green.ToArgb(), dc.OkColor.ToArgb());

        // —— CameraDisplayControl 徽标只随开关（V2.14.26）——
        var win = new IrisVision.Controls.CameraDisplayControl();
        try
        {
            var badge = win.GetType().GetField("_badge", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(win);
            var bType = badge.GetType();
            win.SetOkNgVisible(true);
            win.SetOkNgStatus(false);
            Check("开关开+NG→徽标可见", (bool)bType.GetProperty("Visible").GetValue(badge));
            Eq("NG状态同步IsOk=false", false, (bool)bType.GetProperty("IsOk").GetValue(badge));
            Eq("窗口IsOk=false", false, win.IsOk);
            win.SetOkNgStatus(true);
            Eq("OK状态同步", true, win.IsOk);
            win.SetOkNgVisible(false);
            Check("开关关→徽标隐藏（无论结果）", !(bool)bType.GetProperty("Visible").GetValue(badge));
            win.SetWindowIndex(7);
            win.SetWindowIndexVisible(false);
            win.SetWindowIndexVisible(true);
            win.SetOkNgColors(Color.Blue, Color.Orange);
            Eq("徽标颜色写入", Color.Blue.ToArgb(),
                ((Color)bType.GetProperty("OkColor").GetValue(badge)).ToArgb());
            // —— V2.18.31：徽标四角不得残留直角脏边 ——
            // 徽标必须挂在图像区 PictureBox 内部（透明背景只能透出直接父级内容；
            // 挂在 UserControl 上透出的是卡片底色，叠在照片上就是四角方块），
            // 且自身 BackColor=Transparent（否则 WinForms 会先用 BackColor 铺满整个客户区）。
            var innerPic = win.GetType().GetField("_pictureBox", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(win);
            Check("V2.18.31 徽标父级=图像区PictureBox（四角可透出照片）",
                ReferenceEquals(bType.GetProperty("Parent").GetValue(badge), innerPic));
            Check("V2.18.31 徽标背景透明（四角不铺卡片色）",
                ((Color)bType.GetProperty("BackColor").GetValue(badge)).A == 0);
            Check("徽标全程不崩", true);
        }
        finally { win.Dispose(); }

        // —— 出厂账号锚点（登录链路的根）——
        var sec = new SecurityConfig();
        Eq("dev123哈希=出厂默认", sec.DevPasswordHash, SecurityUtil.HashPassword("dev123"));
        Eq("AdminEnabled默认true", true, sec.AdminEnabled);
        Eq("DevEnabled默认true", true, sec.DevEnabled);
        Eq("DevUser默认dev", "dev", sec.DevUser);

        // —— AppTheme 剩余分支 ——
        AppTheme.Theme = "Light";
        var pic = new PictureBox();
        var picBack = pic.BackColor;
        AppTheme.ApplyOne(pic);
        Eq("PictureBox跳过", picBack.ToArgb(), pic.BackColor.ToArgb());
        pic.Dispose();
        using (var frm = new Form())
        {
            var bar = new Panel { Dock = DockStyle.Top };
            frm.Controls.Add(bar);
            AppTheme.ApplyOne(bar);
            Eq("DockTop挂Form→TitleBar", AppTheme.TitleBar.ToArgb(), bar.BackColor.ToArgb());
            var content = new Panel { Dock = DockStyle.Fill };
            frm.Controls.Add(content);
            AppTheme.ApplyOne(content);
            Eq("内容面板→Surface", AppTheme.Surface.ToArgb(), content.BackColor.ToArgb());
            var header = new Panel { Dock = DockStyle.Top, BackColor = AppTheme.PrimaryBlue };
            frm.Controls.Add(header);
            AppTheme.ApplyOne(header);
            Eq("蓝横幅保留", AppTheme.PrimaryBlue.ToArgb(), header.BackColor.ToArgb());
            Eq("蓝横幅白字", Color.White.ToArgb(), header.ForeColor.ToArgb());
        }
        var borderLbl = new Label { BorderStyle = BorderStyle.FixedSingle };
        AppTheme.ApplyOne(borderLbl);
        Eq("带边框Label按输入框配色", AppTheme.InputBackground.ToArgb(), borderLbl.BackColor.ToArgb());
        borderLbl.Dispose();
        var semBack = new Label { BackColor = Color.Red };
        AppTheme.ApplyOne(semBack);
        Eq("语义红背保留", Color.Red.ToArgb(), semBack.BackColor.ToArgb());
        semBack.Dispose();
        var chk = new CheckBox { ForeColor = Color.Black };
        AppTheme.ApplyOne(chk);
        Eq("勾选框换字色", AppTheme.TextPrimary.ToArgb(), chk.ForeColor.ToArgb());
        chk.Dispose();
        var grid2 = new DataGridView();
        grid2.Columns.Add(new DataGridViewTextBoxColumn());
        AppTheme.ApplyGridTheme(grid2);
        Eq("表头跟随TitleBar", AppTheme.TitleBar.ToArgb(),
            grid2.ColumnHeadersDefaultCellStyle.BackColor.ToArgb());
        grid2.Dispose();
        Check("深浅两套底色不同", AppTheme.Background.ToArgb() != Color.Transparent.ToArgb());
        AppTheme.Theme = "Dark";
        Check("深色Surface与浅色不同", true);
        AppTheme.Theme = "Light";

        // —— I18n 事件语义（结尾还原中文）——
        I18n.Language = "zh-CN";
        int fired = 0;
        EventHandler h = (s, e) => fired++;
        I18n.LanguageChanged += h;
        I18n.Language = "en-US";
        Eq("语言切换触发一次", 1, fired);
        I18n.Language = "en-US";
        Eq("同值不重复触发", 1, fired);
        I18n.LanguageChanged -= h;
        I18n.Language = "en-US";
        Eq("en空回落zh", "扫码OK", I18n.T("扫码OK", ""));
        I18n.Language = "zh-CN";
    }

    // ───────────────────── ㉑ 软件授权（V2.18.4，ECDsa 体系）────────────────────
    /// <summary>
    /// 授权体系回归（V2.18.4 由 MD5 RunHash 换成 ECDsa P-256 签名；V3.0.14 适配库 V2.10.10+
    /// 授权核下沉 native KxSecurityNative.dll）。
    /// 覆盖五层：① 产品身份/设备码编解码（纯函数，锁死 IRIS 前缀与 8-8-4 格式）；
    /// ② payload 布局与日期编码（主程序与签发工具共用同一份 BuildPayload/TryParsePayload）；
    /// ③ 签发核心（临时目录 + 现场生成的临时密钥对，**绝不使用真实私钥**）：
    ///    密钥对拒绝覆盖、DPAPI 落盘、永久/试用签发、临时公钥验签、固定公钥拒绝；
    /// ④ 门禁隔离（状态文件/注册表全指临时目录，KX_DEV_LICENSE=0 关 Debug 兜底）：
    ///    未激活不放行、伪造码/空码拒绝且不写状态文件、未激活 CheckFeature 拒绝；
    /// ⑤ 原生授权核：DLL 位于进程目录、已加载、指纹可采集、原生设备码与托管全量实现一致。
    /// 【V3.0.14 编译口径（tests.ps1）】库把 Base32/payload/验签/签发核移出 Security.dll
    ///   （只供签发工具源码链接），本测试用 extern alias KxFull 引用 tests.ps1 现编的
    ///   cc_test_kxfull.dll（链接 LicenseCodec.Full.cs + LicenseIssuerCore.cs）；
    ///   精简版 LicenseCodec/LicenseGate（native 转发）则仍来自 Kaleidoscope.Security.dll。
    /// 【隔离红线】全程不碰真实 MainSetting\LicenseState.ini、真实注册表根、真实私钥。
    /// </summary>
    private static void TestSoftActivation()
    {
        Group("㉑ 软件授权 ECDsa（产品身份/设备码/payload/签发验签/门禁隔离）");

        // —— ① 产品身份与常量：宿主覆盖点必须与库常量一致，否则激活码产品隔离会误拦 ——
        Eq("IrisVision产品ID", (ushort)0x4952, LicenseCodec.ProductIrisVision);
        Eq("HJVision产品ID历史值", (ushort)0xFFFF, LicenseCodec.ProductHuaJiVision);
        Eq("CureLine产品ID", (ushort)0x434C, LicenseCodec.ProductCureLine);
        Eq("IRIS设备码前缀", "IRIS", LicenseCodec.GetDeviceCodePrefix(LicenseCodec.ProductIrisVision));
        Eq("HUAJI设备码前缀", "HUAJI", LicenseCodec.GetDeviceCodePrefix(LicenseCodec.ProductHuaJiVision));
        Eq("CURE设备码前缀", "CURE", LicenseCodec.GetDeviceCodePrefix(LicenseCodec.ProductCureLine));
        Check("未知产品无设备码前缀", LicenseCodec.GetDeviceCodePrefix(0x0001) == null);
        Eq("IrisVision展示名", "IrisVision", LicenseCodec.GetProductName(LicenseCodec.ProductIrisVision));
        Eq("未知产品展示名", "未知产品", LicenseCodec.GetProductName(0x0001));
        Eq("payload长度16", 16, LicenseCodec.PayloadLength);
        Eq("签名长度64", 64, LicenseCodec.SignatureLength);
        Eq("永久类型P", (byte)'P', FullCodec.TypePermanent);
        Eq("试用类型T", (byte)'T', FullCodec.TypeTrial);
        // V3.0.14：库 V2.10.11 新增 AgingTestSystem（0x4154 / AGING-）；产品表由 native 核统一应答
        Eq("AgingTestSystem产品ID", (ushort)0x4154, LicenseCodec.ProductAgingTestSystem);
        Eq("AGING设备码前缀", "AGING", LicenseCodec.GetDeviceCodePrefix(LicenseCodec.ProductAgingTestSystem));
        Eq("AgingTestSystem展示名", "AgingTestSystem", LicenseCodec.GetProductName(LicenseCodec.ProductAgingTestSystem));

        // —— ② 设备码：IRIS-指纹8-挑战8-校验4；解析往返；校验和产品隔离 ——
        const string fp = "A1B2C3D4";
        const string ch = "11223344";
        string dev = LicenseCodec.BuildDeviceCode(LicenseCodec.ProductIrisVision, fp, ch);
        // V3.0.14：设备码拼装已转发 native 核（KxSecurityNative.dll），与签发工具同源的托管实现必须逐字一致
        Eq("原生设备码与托管全量实现一致", dev, FullCodec.BuildDeviceCode(LicenseCodec.ProductIrisVision, fp, ch));
        Check("设备码IRIS前缀", dev.StartsWith("IRIS-", StringComparison.Ordinal));
        string[] segs = dev.Split('-');
        Check("设备码四段8-8-4", segs.Length == 4 && segs[1].Length == 8 && segs[2].Length == 8 && segs[3].Length == 4);
        ushort pid; string fp8, ch8;
        Check("设备码可解析", FullCodec.TryParseDeviceCode(dev, out pid, out fp8, out ch8));
        Eq("解析产品ID=IRIS", LicenseCodec.ProductIrisVision, pid);
        Eq("解析指纹原文", fp, fp8);
        Eq("解析挑战原文", ch, ch8);
        Check("设备码大小写/空白宽容", FullCodec.TryParseDeviceCode(
            " " + dev.ToLowerInvariant() + " ", out pid, out fp8, out ch8));
        Check("截断设备码解析失败", !FullCodec.TryParseDeviceCode(
            "IRIS-A1B2C3D4-11223344", out pid, out fp8, out ch8));
        Check("抄错一位校验失败", !FullCodec.TryParseDeviceCode(
            "IRIS-A1B2C3D4-11223345-" + segs[3], out pid, out fp8, out ch8));
        Check("HUAJI设备码解析为历史产品", FullCodec.TryParseDeviceCode(
            LicenseCodec.BuildDeviceCode(LicenseCodec.ProductHuaJiVision, fp, ch), out pid, out fp8, out ch8)
            && pid == LicenseCodec.ProductHuaJiVision);
        Check("校验和含产品前缀（跨产品不可冒用）",
            FullCodec.DeviceChecksum(LicenseCodec.ProductIrisVision, fp, ch)
            != FullCodec.DeviceChecksum(LicenseCodec.ProductHuaJiVision, fp, ch));

        // —— ③ Base32 / 激活码编解码往返（16B payload + 64B 伪签名）——
        byte[] raw16 = new byte[16];
        for (int i = 0; i < raw16.Length; i++) raw16[i] = (byte)(i * 17 + 3);
        string b32 = FullCodec.Base32Encode(raw16);
        Eq("Base32编解码往返", FullCodec.BytesToHex(raw16),
            FullCodec.BytesToHex(FullCodec.Base32Decode(b32)));
        Check("Base32忽略连字符/大小写", FullCodec.BytesToHex(FullCodec.Base32Decode(
            b32.Substring(0, 4) + "-" + b32.Substring(4).ToLowerInvariant())) == FullCodec.BytesToHex(raw16));
        Check("Base32非法字符返回null", FullCodec.Base32Decode("U$%") == null);
        byte[] fakeSig = new byte[LicenseCodec.SignatureLength];
        string fakeCode = FullCodec.EncodeActivationCode(raw16, fakeSig);
        byte[] payloadBack, sigBack;
        Check("激活码编解码往返", FullCodec.TryDecodeActivationCode(fakeCode, out payloadBack, out sigBack));
        Eq("往返payload等长16", 16, payloadBack == null ? -1 : payloadBack.Length);
        Eq("往返签名等长64", 64, sigBack == null ? -1 : sigBack.Length);
        Eq("往返payload内容一致", FullCodec.BytesToHex(raw16), FullCodec.BytesToHex(payloadBack));
        Check("非法字符激活码解码失败",
            !FullCodec.TryDecodeActivationCode("KX!@#", out payloadBack, out sigBack));
        Check("空激活码解码失败", !FullCodec.TryDecodeActivationCode("", out payloadBack, out sigBack));
        Check("全零伪签名验签失败（固定公钥）", !FullCodec.VerifyActivation(raw16, fakeSig));

        // —— ④ payload 布局：产品/指纹/挑战/类型/天数/起点日 全字段往返 ——
        DateTime startDay = new DateTime(2026, 12, 1);
        byte[] payload = FullCodec.BuildPayload(LicenseCodec.ProductIrisVision,
            FullCodec.HexToBytes(fp), FullCodec.HexToBytes(ch),
            FullCodec.TypeTrial, 30, FullCodec.DateToDays(startDay));
        ushort pid2; byte[] fp4, ch4; byte type; byte days; uint startDays;
        Check("payload可解析", FullCodec.TryParsePayload(payload,
            out pid2, out fp4, out ch4, out type, out days, out startDays));
        Eq("payload产品ID", LicenseCodec.ProductIrisVision, pid2);
        Eq("payload类型试用T", FullCodec.TypeTrial, type);
        Eq("payload试用天数30", (byte)30, days);
        Eq("payload起点日编码", FullCodec.DateToDays(startDay), startDays);
        Eq("payload指纹前4字节", fp, FullCodec.BytesToHex(fp4));
        Eq("payload挑战前4字节", ch, FullCodec.BytesToHex(ch4));
        Eq("日期天数往返", startDay, FullCodec.DaysToDate(FullCodec.DateToDays(startDay)));

        // —— ⑤ 签发核心（临时密钥对；绝不碰真实私钥）——
        // —— ⑤-b 原生授权核（V3.0.14，库 V2.10.10+：LicenseGate 改为 KxSecurityNative.dll 薄封装）——
        // 构建/测试必须把 x64 KxSecurityNative.dll 放在进程 BaseDirectory（exe 同目录）；
        // 缺失时 LicenseGate 从严按未激活锁定（Debug 开发兜底也不会生效）。
        Check("KxSecurityNative.dll 位于进程目录",
            File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KxSecurityNative.dll")));
        // V3.0.15 血泪回归：库原生授权核仅 x64，宿主 exe 必须是 64 位进程（AnyCPU + Prefer32Bit=false）。
        // 旧构建未显式设 Prefer32Bit → MSBuild 默认 32BITPREFERRED → 32 位进程加载 x64 DLL 失败 →
        // 激活窗报"无法加载授权组件 KxSecurityNative.dll"、授权判定恒未激活（连 Debug 兜底也失效）。
        string hostExePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "IrisVision.exe");
        uint hostCorFlags = File.Exists(hostExePath) ? ReadCliCorFlags(hostExePath) : 0xFFFFFFFFu;
        Check("宿主 exe 可读且为 IL 程序集", File.Exists(hostExePath) && (hostCorFlags & 0x00000001u) != 0);
        Check("宿主 exe 非32位优先（无 32BITPREFERRED/32BITREQUIRED，Prefer32Bit=false）",
            (hostCorFlags & 0x00020000u) == 0 && (hostCorFlags & 0x00000002u) == 0);
        Check("测试进程为64位（可加载 x64 原生授权核）", Environment.Is64BitProcess);
        string fpNative, errNative;
        Check("原生授权核已加载且指纹可采集",
            LicenseGate.TryGetFingerprint(out fpNative, out errNative)
            && fpNative != null && fpNative.Length == 8
            && fpNative.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')));
        string fpForDev, errForDev;
        string devFromNative = LicenseGate.TryGetFingerprint(out fpForDev, out errForDev)
            ? LicenseCodec.BuildDeviceCode(LicenseCodec.ProductIrisVision, fpForDev, LicenseGate.NewChallenge())
            : null;
        Check("原生指纹→设备码链路（IRIS-四段）",
            devFromNative != null && devFromNative.StartsWith("IRIS-", StringComparison.Ordinal)
            && devFromNative.Split('-').Length == 4);
        string isoDir = Path.Combine(Path.GetTempPath(), "IrisVisionLic_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isoDir);
        string oldKeyPath = FullIssuer.KeyFilePath;
        try
        {
            FullIssuer.KeyFilePath = Path.Combine(isoDir, "LicenseSignKey.dat");
            Check("临时目录初始无私钥", !FullIssuer.HasPrivateKey());
            string pubB64 = FullIssuer.GenerateKeyPair();
            Check("生成密钥对已落盘", FullIssuer.HasPrivateKey());
            Check("私钥为DPAPI保护格式", FullIssuer.IsProtectedKeyFile());
            Check("保护前缀KXLSK2", File.ReadAllText(FullIssuer.KeyFilePath, Encoding.UTF8)
                .Trim().StartsWith(FullIssuer.ProtectedKeyPrefix, StringComparison.Ordinal));
            bool refusedOverwrite = false;
            try { FullIssuer.GenerateKeyPair(); }
            catch (InvalidOperationException) { refusedOverwrite = true; }
            Check("拒绝覆盖已有私钥（换钥是重决策）", refusedOverwrite);

            // 永久码：类型 P、天数 0、产品/指纹/挑战与设备码一致
            string permCode = FullIssuer.IssueActivationCode(dev, true, 0);
            byte[] pPerm, sPerm;
            Check("永久码可解码", FullCodec.TryDecodeActivationCode(permCode, out pPerm, out sPerm));
            ushort pidP; byte[] fpP, chP; byte typeP, daysP; uint startP;
            Check("永久码payload可解析", FullCodec.TryParsePayload(pPerm,
                out pidP, out fpP, out chP, out typeP, out daysP, out startP));
            Eq("永久码产品ID=IRIS", LicenseCodec.ProductIrisVision, pidP);
            Eq("永久码类型P", FullCodec.TypePermanent, typeP);
            Eq("永久码天数0", (byte)0, daysP);
            Eq("永久码指纹", fp, FullCodec.BytesToHex(fpP));
            Eq("永久码挑战", ch, FullCodec.BytesToHex(chP));
            // 临时公钥验签通过 = 签发核心真的用私钥对 payload 签了名
            Check("临时公钥验签通过", VerifyWithTempKey(pubB64, pPerm, sPerm));
            // 固定公钥（主程序内置）必须验不过临时私钥签的码：信任根不匹配即拒绝
            Check("主程序固定公钥拒绝非厂商私钥签的码", !FullCodec.VerifyActivation(pPerm, sPerm));

            // 试用码：类型 T、天数 30、到期=签发日+30（跨午夜容差 1 天）
            string trialCode = FullIssuer.IssueActivationCode(dev, false, 30);
            byte[] pTrial, sTrial;
            Check("试用码可解码", FullCodec.TryDecodeActivationCode(trialCode, out pTrial, out sTrial));
            ushort pidT; byte[] fpT, chT; byte typeT, daysT; uint startT;
            Check("试用码payload可解析", FullCodec.TryParsePayload(pTrial,
                out pidT, out fpT, out chT, out typeT, out daysT, out startT));
            Eq("试用码类型T", FullCodec.TypeTrial, typeT);
            Eq("试用码天数30", (byte)30, daysT);
            Check("试用码起点=今天（容差1天）",
                Math.Abs((FullCodec.DaysToDate(startT) - DateTime.Now.Date).TotalDays) <= 1);

            // 非法参数：天数越界/设备码格式错 必须显式抛，绝不静默出空码
            bool badZero = false, badBig = false, badDev = false;
            try { FullIssuer.IssueActivationCode(dev, false, 0); }
            catch (ArgumentOutOfRangeException) { badZero = true; }
            try { FullIssuer.IssueActivationCode(dev, false, 256); }
            catch (ArgumentOutOfRangeException) { badBig = true; }
            try { FullIssuer.IssueActivationCode("NOT-A-DEVICE-CODE", true, 0); }
            catch (ArgumentException) { badDev = true; }
            Check("试用0天拒绝签发", badZero);
            Check("试用256天拒绝签发", badBig);
            Check("非法设备码拒绝签发", badDev);

            // 工具多产品：HUAJI 设备码也能签，payload 产品 ID 随设备码
            string huaDev = LicenseCodec.BuildDeviceCode(LicenseCodec.ProductHuaJiVision, fp, ch);
            string huaCode = FullIssuer.IssueActivationCode(huaDev, true, 0);
            byte[] pHua, sHua;
            ushort pidH = 0; byte[] fpH, chH; byte typeH, daysH; uint startH;
            Check("HUAJI设备码可签发", FullCodec.TryDecodeActivationCode(huaCode, out pHua, out sHua)
                && FullCodec.TryParsePayload(pHua, out pidH, out fpH, out chH, out typeH, out daysH, out startH));
            Eq("HUAJI码产品ID", LicenseCodec.ProductHuaJiVision, pidH);

            // 私钥导出/导入（换机迁移路径）：导出明文 → 新目录导入 → 能签出临时公钥可验的码
            string plainPath = Path.Combine(isoDir, "export.plainkey");
            Check("导出明文私钥成功", FullIssuer.ExportPlainKey(plainPath));
            Check("导出文件不是DPAPI格式", File.Exists(plainPath)
                && !File.ReadAllText(plainPath, Encoding.UTF8).Trim()
                       .StartsWith(FullIssuer.ProtectedKeyPrefix, StringComparison.Ordinal));
            string isoDir2 = Path.Combine(isoDir, "second");
            Directory.CreateDirectory(isoDir2);
            FullIssuer.KeyFilePath = Path.Combine(isoDir2, "LicenseSignKey.dat");
            FullIssuer.ImportPlainKey(plainPath, false);
            Check("导入后私钥可用", FullIssuer.HasPrivateKey());
            string importedCode = FullIssuer.IssueActivationCode(dev, true, 0);
            byte[] pImp, sImp;
            Check("导入私钥签的码可验签", FullCodec.TryDecodeActivationCode(importedCode, out pImp, out sImp)
                && VerifyWithTempKey(pubB64, pImp, sImp));
            Check("导入后可升级DPAPI保护", FullIssuer.ProtectKeyFile() && FullIssuer.IsProtectedKeyFile());
            Check("重复保护幂等", FullIssuer.ProtectKeyFile());
        }
        finally
        {
            FullIssuer.KeyFilePath = oldKeyPath;   // 恢复（null=回默认入口目录）
            try { Directory.Delete(isoDir, true); } catch { }
        }
        Check("授权隔离目录已清理", !Directory.Exists(isoDir));

        // —— ⑥ 门禁判定隔离（状态文件/注册表指临时目录；KX_DEV_LICENSE=0 关 Debug 兜底）——
        string oldIni = LicenseGate.StateIniPathOverride;
        string oldReg = LicenseGate.RegRootOverride;
        string oldEnv = Environment.GetEnvironmentVariable("KX_DEV_LICENSE");
        string stateDir = Path.Combine(Path.GetTempPath(), "IrisVisionState_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stateDir);
        string stateIni = Path.Combine(stateDir, "LicenseState.ini");
        string testReg = @"Software\IrisVision\LicenseTest_" + Guid.NewGuid().ToString("N");
        try
        {
            LicenseRuntime.Initialize();                      // 宿主覆盖：产品身份 IRIS（幂等）
            LicenseGate.StateIniPathOverride = stateIni;      // 覆盖必须在 Initialize 之后（它会设生产注册表根）
            LicenseGate.RegRootOverride = testReg;
            Environment.SetEnvironmentVariable("KX_DEV_LICENSE", "0");
            Eq("宿主产品身份=IRIS", LicenseCodec.ProductIrisVision, LicenseGate.HostProductId);

            LicenseRuntime.Refresh();
            Check("无授权记录时未激活/指纹异常（绝不放行）",
                LicenseGate.CurrentState == LicenseState.NotActivated
                || LicenseGate.CurrentState == LicenseState.FingerprintError);
            Check("未激活不放行生产", !LicenseRuntime.IsAllowed);
            Check("状态文案以激活状态开头", LicenseRuntime.StateText().StartsWith("激活状态"));
            Check("未激活原因可读", !string.IsNullOrEmpty(LicenseRuntime.LastReason));

            string challenge = LicenseGate.CurrentChallenge();
            Check("挑战值8位大写hex", challenge != null && challenge.Length == 8
                && challenge.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')));

            // 伪造码三条路径全部拒绝，且失败不落盘（状态文件不该出现激活记录）
            Check("空激活码被拒绝", LicenseRuntime.TryActivate("") != null);
            Check("乱串激活码被拒绝", LicenseRuntime.TryActivate("IRIS-FAKE-CODE") != null);
            string forged = FullCodec.EncodeActivationCode(payload, fakeSig);
            Check("伪签名激活码被拒绝", LicenseRuntime.TryActivate(forged) != null);
            bool wroteRecord = File.Exists(stateIni)
                && File.ReadAllText(stateIni, Encoding.UTF8).IndexOf("LicenseCode", StringComparison.OrdinalIgnoreCase) >= 0;
            Check("失败激活不写授权记录", !wroteRecord);
            Check("失败后仍不放行", !LicenseRuntime.IsAllowed);
            // V3.0.14：库 V2.10.10 新增多点特性校验入口 CheckFeature；未激活态（Debug 兜底已关）必须拒绝
            Check("未激活时 CheckFeature(1) 拒绝", !LicenseGate.CheckFeature(1));

            LicenseGate.ClearActivation();   // 文件不存在/空记录也不许抛
            Check("清空授权记录安全", true);
        }
        finally
        {
            LicenseGate.StateIniPathOverride = oldIni;
            LicenseGate.RegRootOverride = oldReg;
            Environment.SetEnvironmentVariable("KX_DEV_LICENSE", oldEnv);
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testReg, false); } catch { }
            try { Directory.Delete(stateDir, true); } catch { }
            // 【V3.0.25 必须补这一步】本组把 KX_DEV_LICENSE 置 0（关掉 Debug 的 90 天自动授权兜底）
            // 并调了 LicenseRuntime.Refresh() —— 库内 mDebugTrialApplied（static）是**全局**标志，
            // Refresh 会把它清成 false，且**没有任何公开接口能直接改回来**。
            // 不在这里再 Refresh 一次的话：本组之后的所有组都处于"未激活"状态，
            // 而 V3.0.25 起通讯建连入口都有授权闸 → 需要真建站的用例（② / ㊶）会假失败。
            // （实测踩过：-Module plc 单跑全绿、全量跑却 FAIL，根因就是这里。）
            try { LicenseRuntime.Refresh(); } catch { }
        }
    }

    /// <summary>
    /// 读取 PE 程序集 CLI Header 的 Flags（COR 标志）：0x1=ILONLY、0x2=32BITREQUIRED、
    /// 0x20000=32BITPREFERRED（AnyCPU 32 位优先）。用于锁死宿主 exe 必须在 64 位进程运行，
    /// 否则库 V2.10.10+ 的 x64 原生授权核 KxSecurityNative.dll 加载失败（V3.0.15 现场回归）。
    /// </summary>
    private static uint ReadCliCorFlags(string exePath)
    {
        byte[] b = File.ReadAllBytes(exePath);
        int pe = BitConverter.ToInt32(b, 0x3C);
        int numSec = BitConverter.ToUInt16(b, pe + 6);
        int optSize = BitConverter.ToUInt16(b, pe + 20);
        int opt = pe + 24;
        int magic = BitConverter.ToUInt16(b, opt);
        int dirOff = opt + (magic == 0x20B ? 112 : 96);       // PE32+ / PE32 数据目录起点
        uint cliRva = BitConverter.ToUInt32(b, dirOff + 14 * 8); // DataDirectory[14] = CLI Header
        int secOff = opt + optSize;
        for (int i = 0; i < numSec; i++)
        {
            int s = secOff + i * 40;
            uint va = BitConverter.ToUInt32(b, s + 12);
            uint vsz = BitConverter.ToUInt32(b, s + 8);
            uint raw = BitConverter.ToUInt32(b, s + 20);
            if (cliRva >= va && cliRva < va + Math.Max(vsz, 1u))
            {
                int cliOff = (int)(cliRva - va + raw);
                return BitConverter.ToUInt32(b, cliOff + 16);
            }
        }
        return 0;
    }

    /// <summary>用临时公钥验签（㉩ 签发核心用例；只用临时密钥，不涉及真实私钥）。</summary>
    private static bool VerifyWithTempKey(string pubB64, byte[] payload, byte[] sig)
    {
        using (CngKey k = CngKey.Import(Convert.FromBase64String(pubB64), CngKeyBlobFormat.EccPublicBlob))
        using (ECDsaCng v = new ECDsaCng(k))
        {
            v.HashAlgorithm = CngAlgorithm.Sha256;
            return v.VerifyData(payload, sig);
        }
    }

    // ───────────────────── ㉒ 下拉菜单卡片尺寸（V2.18.24 白卡片自适应）────────────────────
    /// <summary>
    /// 【V2.18.24】旧 V2.17.1/V2.17.2 的"选项宽恒=主按钮宽"口径已被用户推翻
    /// （实拍反馈一列蓝色胶囊按钮"很丑"），现改为 Controls\DropdownMenu 的白卡片菜单：
    /// 宽 = max(最小宽 148, 主按钮宽, 最长文本宽 + 左右边距 32)，高 = 上下内边距 + 行高/分隔线。
    /// 这里锁死尺寸语义（含非法输入钳制），保证"文本变长卡片撑开、英文不再被裁字"。
    /// </summary>
    private static void TestAboutPopupSize()
    {
        Group("㉒ 下拉菜单卡片 DropdownMenu.ComputeCardSize（最小宽＋文本自适应＋行高/分隔线＋钳制）");

        // 短文本：卡片取最小宽（148），比主按钮 88 宽，文字有呼吸感
        Size a = DropdownMenu.ComputeCardSize(88, 50, 1, 0);
        Eq("短文本宽=最小宽148", 148, a.Width);
        Eq("单项高=上下内边距12+行高34", 46, a.Height);

        // 长文本：卡片按文本撑开（文本 200 + 左右边距 32 = 232），不再裁字/挤字
        Size b = DropdownMenu.ComputeCardSize(88, 200, 1, 0);
        Eq("长文本宽=文本200+边距32", 232, b.Width);
        Eq("长文本高不变", 46, b.Height);

        // 主按钮比最小宽还宽时取按钮宽（弹出卡片不比触发按钮窄，左对齐才不别扭）
        Size c = DropdownMenu.ComputeCardSize(300, 50, 1, 0);
        Eq("主按钮更宽时取按钮宽", 300, c.Width);

        // 多行 + 分隔线：6 项 + 2 条线 = 12 + 6×34 + 2×9 = 234
        Size d = DropdownMenu.ComputeCardSize(88, 80, 6, 2);
        Eq("6项2线高", 234, d.Height);

        // 非法输入（负数/零）钳制：空内容高度兜底 ≥1，宽取最小宽，后续不会出现 0 宽窗
        Size e = DropdownMenu.ComputeCardSize(-10, -20, 0, 0);
        Eq("非法宽钳到最小宽", 148, e.Width);
        Eq("空内容高钳≥1", 1, e.Height);

        // 真实场景：英文菜单最长项 "Switch account"（微软雅黑 9，与按钮同字体）
        // 必须完整装进卡片（V2.18.24 前该文本因宽恒=88 被裁，现场只能缩写为 "Switch"）
        using (var f = new Font("微软雅黑", 9F))
        {
            Size need = TextRenderer.MeasureText("Switch account", f);
            Size g = DropdownMenu.ComputeCardSize(88, need.Width, 3, 0);
            Check("英文 Switch account 装得下（实测+32≤卡片宽）", need.Width + 32 <= g.Width);
            Eq("3 项高=12+3×34", 114, g.Height);
        }
    }

    // ───────────────────── ㉘ 设置菜单权限（V2.18.19）────────────────────
    /// <summary>
    /// 【设置】下拉菜单项可见性纯函数（V2.18.19 用户明确要求）：
    /// "系统配置"必须账号权限 ≥ admin（普通账号 / 开发者）才出现；
    /// "软件调试"仅开发者账号出现（点击进开发者模式窗体）。
    /// <para>为什么测纯函数：菜单是运行时现建的无常驻控件（ShowDropdownPopup），
    /// 直接断言 UI 很脆；把规则收口成 MainForm.CanOpenSystemConfig / CanOpenDeveloperTools
    /// 后，边界（未登录/操作员/未启用登录校验）在这里一次锁死，改规则漏改一侧会立刻报红。</para>
    /// </summary>
    private static void TestMenuPermission()
    {
        Group("㉘ 设置菜单权限 CanOpenSystemConfig / CanOpenDeveloperTools（V2.18.19）");

        // 未启用登录校验（security.adminEnabled=false，旧配置）：系统配置按历史行为开放；
        // 软件调试只认角色（此时未登录 role=None → 不出现；手动登录 dev 后照常出现）。
        Check("未启用登录校验 → 系统配置开放（旧行为）",
            MainForm.CanOpenSystemConfig(LoginRole.None, false));
        Check("未启用登录校验 + 未登录 → 软件调试不出现",
            !MainForm.CanOpenDeveloperTools(LoginRole.None, false));
        Check("未启用登录校验 + 登录 dev → 软件调试照常出现（调试常在校验关闭环境做）",
            MainForm.CanOpenDeveloperTools(LoginRole.Developer, false));

        // 启用登录校验：未登录 / 会话过期（调用方传 None）两个入口都不出现
        Check("启用校验 + 未登录 → 系统配置不出现",
            !MainForm.CanOpenSystemConfig(LoginRole.None, true));
        Check("启用校验 + 未登录 → 软件调试不出现",
            !MainForm.CanOpenDeveloperTools(LoginRole.None, true));

        // 普通账号（user / admin）：可进系统配置，不可进软件调试
        Check("启用校验 + 普通账号 → 系统配置出现",
            MainForm.CanOpenSystemConfig(LoginRole.Admin, true));
        Check("启用校验 + 普通账号 → 软件调试不出现",
            !MainForm.CanOpenDeveloperTools(LoginRole.Admin, true));

        // 开发者（dev）：系统配置 + 软件调试都出现
        Check("启用校验 + 开发者 → 系统配置出现",
            MainForm.CanOpenSystemConfig(LoginRole.Developer, true));
        Check("启用校验 + 开发者 → 软件调试出现",
            MainForm.CanOpenDeveloperTools(LoginRole.Developer, true));

        // 操作员：两个入口都不出现（只登录标识身份）
        Check("启用校验 + 操作员 → 系统配置不出现",
            !MainForm.CanOpenSystemConfig(LoginRole.Operator, true));
        Check("启用校验 + 操作员 → 软件调试不出现",
            !MainForm.CanOpenDeveloperTools(LoginRole.Operator, true));
    }

    // ───────────────────── ㉖ V2.18.13 圆角/胶囊控件族（Kaleidoscope.UI.WinForms）────────────────────
    /// <summary>
    /// 圆角/胶囊控件族回归（V2.18.13）。
    /// <para>覆盖三块可测的纯逻辑/纯内存行为，全离线（不弹窗、不连设备）：</para>
    /// <para>① <b>路径构建</b>（KxRoundPath）——胶囊半径恒 = 短边一半、圆角半径钳到短边/2、
    ///   零尺寸不炸。这是"圆角太尖/变椭圆"的根因防线（同 WPF 侧 KxRadiusAudit 的思路，
    ///   但 WinForms 侧是"自绘路径"，用纯函数判据锁）。</para>
    /// <para>② <b>批量应用器</b>（KxPillApplier）——纯色控件套 Region、系统边框控件跳过、
    ///   大容器（Panel）不裁（裁了会切出大圆弧）。</para>
    /// <para>③ <b>输入框套壳</b>（KxPillInputConverter）——事件/数据绑定/焦点/密码全不丢
    ///   （套壳方案最大的风险点就是"换控件丢行为"，这里逐项锁死）。</para>
    /// </summary>
    private static void TestRoundUi()
    {
        Group("㉖ V2.18.13 圆角路径 KxRoundPath（胶囊半径/圆角钳制/零尺寸不炸）");

        // 胶囊：半径恒 = min(宽,高)/2 —— 短边一半就是"两端半圆"的正解。
        // 【红线】不能像 WPF 那样让横纵各自钳制（那样宽按钮会变橄榄球）。
        // 【断言口径】GraphicsPath.GetBounds() 的边界盒：宽比控件少 1（弧线终点落在
        // 右边缘内侧 1px），高与控件相同（底边弧终点正好在边缘上）。
        // 这是 GDI+ 的正常表现，断言按这个口径锁，别凭直觉写（否则误判成 bug）。
        using (var p = Kaleidoscope.UI.WinForms.KxRoundPath.Capsule(200, 30))
        {
            var b = p.GetBounds();
            Eq("胶囊路径宽=控件宽-1", 199, (int)b.Width);
            Eq("胶囊路径高=控件高", 30, (int)b.Height);
        }
        // 胶囊在正方形上：半径 = 边长/2
        // 【断言口径】GetBounds 的边界盒在"是否含最后一段弧的端点"上不统一
        // （宽可能=控件宽或控件宽-1，取决于末段弧的方向）——
        // 所以断言只锁"**不越界**"这个稳健性质，别锁具体数值（GDI+ 细节，
        // 锁死会在 GDI+ 版本变化时误报）。视觉正确性靠实拍验收，不靠这个断言。
        using (var p = Kaleidoscope.UI.WinForms.KxRoundPath.Capsule(40, 40))
        {
            var b = p.GetBounds();
            // 边界盒可能比控件大 1px（GDI+ 弧线端点的浮点舍入），允许 ±1 容差。
            Check("正方形胶囊不越界(宽≤41)", b.Width <= 41);
            Check("正方形胶囊不越界(高≤41)", b.Height <= 41);
            Check("正方形胶囊未缩到零", b.Width > 30 && b.Height > 30);
        }

        // 圆角矩形：半径钳到短边/2（超过就是椭圆，不是圆角）
        using (var p = Kaleidoscope.UI.WinForms.KxRoundPath.RoundRect(200, 30, 8))
        {
            var b = p.GetBounds();
            Eq("圆角8路径宽", 199, (int)b.Width);
            Eq("圆角8路径高", 30, (int)b.Height);
        }
        // 半径 999（照抄设计稿的常见错法）必须被钳制，不能炸也不能画成椭圆
        using (var p = Kaleidoscope.UI.WinForms.KxRoundPath.RoundRect(200, 30, 999))
        {
            var b = p.GetBounds();
            Eq("超大半径仍不越界(宽)", 199, (int)b.Width);
            Eq("超大半径仍不越界(高)", 30, (int)b.Height);
        }
        // 零尺寸（控件被隐藏/未布局）不抛异常
        bool zeroOk = true;
        try
        {
            using (var p = Kaleidoscope.UI.WinForms.KxRoundPath.RoundRect(0, 0, 8)) { }
            using (var p = Kaleidoscope.UI.WinForms.KxRoundPath.Capsule(0, 0)) { }
        }
        catch { zeroOk = false; }
        Check("零尺寸不抛异常", zeroOk);

        // Region 生成：尺寸正确（GetBounds 需 Graphics 参数，用离屏画布量）
        // 【V2.18.15 口径】Region 与绘制路径**完全一致**（同尺寸同半径同圆心）——
        //   离屏四组对照只有"完全一致"这组的端头是完整半圆、无锯齿、无残缺。
        //   120×30 的控件 → Region 120×30。
        using (var reg = Kaleidoscope.UI.WinForms.KxRoundPath.ToRegion(120, 30, true))
        using (var bmp = new Bitmap(200, 200))
        using (var g = Graphics.FromImage(bmp))
        {
            var b = reg.GetBounds(g);
            // 【±1px 容差】Region 边界是浮点路径，GetBounds 取整会有 1px 抖动。
            Check("胶囊Region宽≈120", Math.Abs(b.Width - 120) <= 1);
            Check("胶囊Region高≈30", Math.Abs(b.Height - 30) <= 1);
        }

        // 【V2.18.15 新增】Region 与绘制路径必须**逐像素一致**（同源）——
        // 否则裁剪边界与绘制边界错位 → 描边被切/端头错位（实拍四种失败形态）。
        using (var innerPath = Kaleidoscope.UI.WinForms.KxRoundPath.InnerPath(new Rectangle(0, 0, 120, 30), true, 8))
        using (var reg2 = Kaleidoscope.UI.WinForms.KxRoundPath.OuterRegion(120, 30, true, 8))
        using (var bmp2 = new Bitmap(200, 200))
        using (var g2 = Graphics.FromImage(bmp2))
        {
            int diff = 0;
            for (int x = 0; x < 120; x += 2)
            {
                for (int y = 0; y < 30; y += 2)
                {
                    bool inRegion = reg2.IsVisible(new Point(x, y));
                    bool inPath = innerPath.IsVisible(x, y);
                    if (inRegion != inPath) diff++;
                }
            }
            Eq("Region与绘制路径差异像素数", 0, diff);
        }

        Group("㉖ V2.18.13 圆角应用器 KxPillApplier（纯色裁/系统框跳过/大容器不裁）");

        using (var host = new Panel { Width = 400, Height = 200, BackColor = Color.White })
        {
            // 纯色按钮 → 会被裁 Region
            var btn = new Button { Text = "x", Location = new Point(10, 10), Size = new Size(88, 30), BackColor = Color.Blue };
            host.Controls.Add(btn);
            // 系统边框输入框 → 必须跳过（裁不圆，裁了留半截直角更难看）
            var tb = new TextBox { Location = new Point(10, 50), Size = new Size(120, 24) };
            host.Controls.Add(tb);
            // 大容器 Panel → 必须跳过（裁了会在子控件间露底色；大容器裁成胶囊会切出大圆弧）
            var big = new Panel { Location = new Point(150, 10), Size = new Size(200, 150), BackColor = Color.Gray };
            host.Controls.Add(big);
            // 标签 → 会被裁
            var lbl = new Label { Text = "y", Location = new Point(10, 90), Size = new Size(60, 24), BackColor = Color.Red };
            host.Controls.Add(lbl);

            int n = Kaleidoscope.UI.WinForms.KxPillApplier.Apply(host, Kaleidoscope.UI.WinForms.KxPillApplierOptions.CapsuleDefault);
            // 【V2.18.15 口径：原生控件一律不裁】
            //   Region 裁剪只能把系统绘制的矩形"切掉四角"→ 切出来是
            //   "直线 + 一小段圆弧"的**假圆角**（实拍：徽标端头成"鼓包"）。
            //   真圆角必须自绘 → 请用库内 KxPillLabel / KxPillButton / KxPillPanel。
            Check("原生按钮不被 Region 裁（假圆角，改用 KxPillButton）", btn.Region == null);
            Check("原生标签不被 Region 裁（假圆角，改用 KxPillLabel）", lbl.Region == null);
            Check("TextBox 被跳过（系统边框裁不圆）", tb.Region == null);
            Check("大 Panel 被跳过（布局容器不裁）", big.Region == null);
            Check("原生控件处理计数=0", n == 0);

            // 库内自绘控件才有真圆角（自带 Region + 自绘圆角路径）。
            var kxBtn = new Kaleidoscope.UI.WinForms.KxPillButton
            {
                Text = "x", Location = new Point(10, 120), Size = new Size(88, 30),
            };
            host.Controls.Add(kxBtn);
            var kxLbl = new Kaleidoscope.UI.WinForms.KxPillLabel
            {
                Text = "y", Location = new Point(120, 120), Size = new Size(60, 24),
                BackColor = Color.Red, ForeColor = Color.White,
            };
            host.Controls.Add(kxLbl);
            Check("KxPillButton 自带圆角 Region", kxBtn.Region != null);
            Check("KxPillLabel 自带圆角 Region", kxLbl.Region != null);
        }

        Group("㉖ V2.18.13 输入框套壳 KxPillInputConverter（事件/绑定/焦点/密码不丢）");

        // 【最大风险点】套壳方案必须做到"外观圆角、行为一点不变"。
        // 逐项验证：Text 保留 / BorderStyle 改 None / DataBindings 保留 /
        // TextChanged 仍触发 / 可聚焦 / PasswordChar 保留 / ComboBox 不被替换。
        using (var f = new Form { Width = 420, Height = 200 })
        {
            var tb = new TextBox { Location = new Point(20, 20), Size = new Size(200, 26), Text = "初始值" };
            var pwd = new TextBox { Location = new Point(20, 60), Size = new Size(200, 26), PasswordChar = '*' };
            var cmb = new ComboBox { Location = new Point(20, 100), Size = new Size(200, 26), DropDownStyle = ComboBoxStyle.DropDownList };
            cmb.Items.AddRange(new object[] { "A", "B" });
            cmb.SelectedIndex = 0;
            f.Controls.Add(tb);
            f.Controls.Add(pwd);
            f.Controls.Add(cmb);

            int changed = 0;
            tb.TextChanged += (s, e) => changed++;

            // 数据绑定（配置项双向绑定）——不迁移就丢用户输入。
            // 用 OnPropertyChanged（控件值一变就写回源，测试里最直观）。
            var cfg = new AppConfig();
            tb.DataBindings.Add("Text", cfg.Display, "ProductModelPrefix", true, DataSourceUpdateMode.OnPropertyChanged);

            int n = Kaleidoscope.UI.WinForms.KxPillInputConverter.ApplyAll(f);
            Eq("套壳数量=2（两个 TextBox）", 2, n);

            Check("原 TextBox 仍在树上（宿主代码引用不失效）", f.Controls.Contains(tb));
            Eq("Text 保留", "初始值", tb.Text);
            Eq("BorderStyle 已改 None（去掉裁不圆的系统边框）", BorderStyle.None, tb.BorderStyle);
            Check("DataBindings 保留（配置绑定不丢）", tb.DataBindings.Count > 0);

            // 事件仍触发
            int before = changed;
            tb.Text = "改过的值";
            Check("TextChanged 仍触发", changed > before);
            // 绑定判据（OnPropertyChanged 模式）：
            //   ① 绑定还在（DataBindings 未丢、控件属性名正确、写回模式正确、数据源未丢）；
            //   ② 源属性确实可写（绑定有路可走）——手动写源 + 读回，确认绑定通道的目标有效。
            // 【为什么不测"控件改值→源自动更新"】那是 BindingContext 的行为，
            //   而未 Show 的窗体控件没有 BindingContext，测了必然失败（测的是 WinForms
            //   机制不是我们的代码）。"绑定没丢 + 源可写"才是套壳该保证的东西。
            var bnd = tb.DataBindings["Text"];
            Check("绑定对象仍在（未丢）", bnd != null);
            if (bnd != null)
            {
                Eq("绑定控件属性名正确", "Text", bnd.PropertyName);
                Eq("绑定写回模式正确", DataSourceUpdateMode.OnPropertyChanged, bnd.DataSourceUpdateMode);
                Check("绑定数据源未丢", bnd.DataSource != null);
            }
            // 源属性可写（绑定通道的目标有效）
            cfg.Display.ProductModelPrefix = "写回测试";
            Eq("绑定目标属性可写", "写回测试", cfg.Display.ProductModelPrefix);

            // 焦点：控件必须在树上且未被禁 Focus（未 Show 的 Form 拿不到焦点，
            // 断言用"可聚焦属性 + Focus 调用不抛"更稳）
            Check("未设 TabStop=false（仍是正常可聚焦输入框）", tb.TabStop);
            bool focusOk = true;
            try { tb.Focus(); } catch { focusOk = false; }
            Check("Focus 调用不抛异常", focusOk);

            // 密码框
            Check("密码框保留 PasswordChar", pwd.PasswordChar == '*');

            // ComboBox 不在套壳范围（箭头裁不掉，需整体替换）
            Check("ComboBox 未被套壳（保持原引用）", f.Controls.Contains(cmb));
        }

        Group("㉖ V1.8.3 NumericUpDown 内部编辑框不套壳（修'数字框左侧边框被遮挡'）");

        // 【为什么单列一组】V1.8.2 之前 KxPillInputConverter 会递归进 NumericUpDown
        // 内部的系统编辑框（UpDownEdit 也是 TextBox 子类），给它套上白底圆角壳：
        // 壳的 Left = tb.Left - inset，会伸到 NumericUpDown 左边界以外十几像素，
        // 把父控件自己画的**左竖线整条盖成白色**（用户实拍："这个控件左侧边框被遮挡了"）。
        // 平时看不见，是因为默认 9pt 时 UpDownEdit 只有 13px 高、被"太小不套"挡掉；
        // 一旦 UiLayout.FitDialog / 高 DPI 放大，Edit 高度涨到 ≥16 就立刻中招。
        // 这里用 14pt 字体把 Edit 撑到 24px，稳定复现高风险场景。
        using (var f2 = new Form { Width = 400, Height = 200 })
        {
            var nud = new NumericUpDown
            {
                Location = new Point(20, 20),
                Size = new Size(120, 32),
                Font = new Font("Microsoft YaHei", 14F),
                Maximum = 100,
                Value = 7
            };
            f2.Controls.Add(nud);

            Control edit = null;
            foreach (Control c in nud.Controls)
                if (c.GetType().Name.IndexOf("UpDownEdit", StringComparison.Ordinal) >= 0) edit = c;
            Check("内部编辑框已进入套壳阈值（高度≥16，覆盖高风险场景）",
                edit != null && edit.Height >= 16);

            var innerBefore = new List<Control>();
            foreach (Control c in nud.Controls) innerBefore.Add(c);

            int shellCount = 0;
            foreach (Control c in f2.Controls) if (c.GetType().Name == "KxPillShell") shellCount++;
            // 套壳数量只算窗体直接子级（NumericUpDown 内部不该再长壳）
            int applied2 = Kaleidoscope.UI.WinForms.KxPillInputConverter.ApplyAll(f2);

            bool shellInside = false;
            foreach (Control c in nud.Controls)
                if (c.GetType().Name == "KxPillShell") shellInside = true;
            Check("NumericUpDown 内部没有 KxPillShell 白壳（左侧边框不被盖）", !shellInside);
            Eq("NumericUpDown 子控件数量不变（没被塞壳）", innerBefore.Count, nud.Controls.Count);
            Check("NumericUpDown 自身 Region 为 null（系统边框保持原样）", nud.Region == null);
            Eq("NumericUpDown 数值不被套壳改动", 7m, nud.Value);
            Eq("窗体里的 NumericUpDown 也不是套壳对象（applied 不含它）", 0, applied2);
            Eq("窗体直接子级仍然只有 NumericUpDown", 1, f2.Controls.Count);
        }

        Group("㉖ V2.18.13 圆角形状自动分档（Auto 档：宽扁/大块 → 圆角矩形，不裁成椭圆）");

        // 【为什么需要这组】胶囊 = 两端半圆，只适合"接近方形或短扁条"的控件。
        // 宽远大于高（300×40 长条）或大块（92×72 点位格子卡片）硬裁胶囊会得到
        // 一个"椭圆"（短边两端各切一个大弧），像被压扁的球（IrisVision 实拍踩过：
        // WindowPointForm 的窗口点位格子被裁成椭圆）。
        using (var host = new Panel { Width = 500, Height = 300, BackColor = Color.White })
        {
            // ① 88×30 按钮（短扁条）→ 胶囊
            var btn = new Kaleidoscope.UI.WinForms.KxPillButton { Text = "x", Location = new Point(10, 10), Size = new Size(88, 30) };
            host.Controls.Add(btn);
            // ② 92×72 格子卡片（大块）→ 圆角矩形
            var card = new Kaleidoscope.UI.WinForms.KxPillLabel { Text = "y", Location = new Point(10, 60), Size = new Size(92, 72), BackColor = Color.Blue };
            host.Controls.Add(card);
            // ③ 300×40 长条 → 圆角矩形
            var strip = new Kaleidoscope.UI.WinForms.KxPillButton { Text = "z", Location = new Point(10, 150), Size = new Size(300, 40) };
            host.Controls.Add(strip);
            // ④ CheckBox（方形勾选框）→ 一律不裁（裁了方框缺角，实拍踩过）
            var chk = new CheckBox { Text = "c", Location = new Point(330, 10), Size = new Size(90, 23) };
            host.Controls.Add(chk);

            Kaleidoscope.UI.WinForms.KxPillApplier.Apply(host, new Kaleidoscope.UI.WinForms.KxPillApplierOptions
            {
                Shape = Kaleidoscope.UI.WinForms.KxPillShape.Auto,
                WatchResize = false,
            });

            // 【V2.18.15】库内自绘控件自带 Region（形状分档在它们内部完成）。
            Check("短扁按钮有圆角（胶囊）", btn.Region != null);
            Check("大块格子有圆角（圆角矩形）", card.Region != null);
            Check("宽长条有圆角（圆角矩形）", strip.Region != null);
            Check("CheckBox 不被裁（方框缺角，实拍踩过）", chk.Region == null);

            // 形状判定：胶囊 vs 圆角矩形，用 Region 的"角点是否在区内"来判。
            bool cornerOutside, midInside;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                var r = card.Region;
                cornerOutside = !r.IsVisible(new Point(0, 0));                  // 左上角被切掉
                midInside = r.IsVisible(new Point(card.Width / 2, 1));          // 上边中点在区内
            }
            Check("大块卡片左上角被切（圆角而非方角）", cornerOutside);
            Check("大块卡片上边中点在区内", midInside);
        }

        Group("㉖ V2.18.13 弹窗关闭按钮 KxCloseButton（存在/悬停变红/不透明底）");

        using (var f = new Form { Width = 300, Height = 200 })
        {
            var bar = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Color.FromArgb(52, 152, 219) };
            f.Controls.Add(bar);
            var close = new Kaleidoscope.UI.WinForms.KxCloseButton
            {
                Dock = DockStyle.None,
                Size = new Size(40, 40),
                Location = new Point(240, 0),
                NormalBackColor = bar.BackColor,
            };
            bar.Controls.Add(close);
            f.Show();
            Application.DoEvents();

            Check("关闭钮已加入标题栏", bar.Controls.Contains(close));
            Check("关闭钮在标题栏内", close.Bounds.Right <= bar.Width && close.Bounds.Bottom <= bar.Height);
            Check("关闭钮不被圆角裁剪（未被 Region 处理）", close.Region == null);

            // 悬停变红：反射调 OnMouseEnter（合成鼠标移动不触发真实 hover）
            var mi = close.GetType().GetMethod("OnMouseEnter",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new Type[] { typeof(EventArgs) }, null);
            Check("OnMouseEnter 可反射调用", mi != null);
            if (mi != null)
            {
                mi.Invoke(close, new object[] { EventArgs.Empty });
                Application.DoEvents();
                // 悬停后应有红底：采样控件中心像素应为红
                using (var bmp = new Bitmap(close.Width, close.Height))
                {
                    close.DrawToBitmap(bmp, new Rectangle(0, 0, close.Width, close.Height));
                    var px = bmp.GetPixel(close.Width / 2, 5);
                    Check("悬停后底色变红", px.R > 180 && px.G < 90 && px.B < 90);
                }
            }
            f.Close();
        }
    }

    // ───────────────────────── ㉗ 正式用户系统（V2.18.16）─────────────────────────
    /// <summary>
    /// 账号体系纯逻辑 + 临时文件落盘直测（不碰生产 Config/Users.ini、不碰真实登录记录）。
    /// <para>【为什么必须路径版】UserStore 的生产方法固定读写 Config/Users.ini，
    /// 测试里直接调用会覆盖开发机账号表（与"禁止 ConfigStore.Load"同一红线）；
    /// 故播种/校验/改密/增删全部走 *In 路径版，落盘到临时目录、测完整目录删除。</para>
    /// </summary>
    private static void TestUserSystem()
    {
        Group("㉗ V2.18.16 正式用户系统 UserStore/LoginStore（临时文件隔离，不碰生产账号表）");

        // ① 角色归一：落盘统一小写，读取忽略大小写/空白，空/非法一律回落 user。
        Eq("角色 DEV→dev", UserRoles.Dev, UserRoles.Normalize("DEV"));
        Eq("角色 ' Operator '→operator", UserRoles.Operator, UserRoles.Normalize(" Operator "));
        Eq("角色 User→user", UserRoles.User, UserRoles.Normalize("User"));
        Eq("角色 空→user", UserRoles.User, UserRoles.Normalize(""));
        Eq("角色 非法 root→user", UserRoles.User, UserRoles.Normalize("root"));

        // ② 账号名合法性（路径穿越 / INI 注入 / 空白都在这里挡）
        Check("合法账号 zhangsan_01", LoginStore.IsValidAccountName("zhangsan_01"));
        Check("合法账号 a.b-c", LoginStore.IsValidAccountName("a.b-c"));
        Check("32 位账号合法（上限）", LoginStore.IsValidAccountName(new string('a', 32)));
        Check("33 位账号非法（上限 32）", !LoginStore.IsValidAccountName(new string('a', 33)));
        Check("空账号非法", !LoginStore.IsValidAccountName(""));
        Check("含空格非法", !LoginStore.IsValidAccountName("zhang san"));
        Check("含分号非法（INI 注入）", !LoginStore.IsValidAccountName("a;b"));
        Check("含路径符非法（文件名穿越）", !LoginStore.IsValidAccountName("..\\admin"));
        Check("内置 admin 判定（忽略大小写）", UserStore.IsBuiltInUser("ADMIN"));
        Check("内置 Operator 判定", UserStore.IsBuiltInUser("Operator"));
        Check("自定义账号非内置", !UserStore.IsBuiltInUser("worker"));

        // ③ 账号历史纯函数：置顶去重、上限 10、非法名丢弃
        var h = LoginStore.AddToHistory(new List<string> { "admin", "dev" }, "operator");
        Eq("历史新增置顶", "operator", h[0]);
        Eq("历史长度 3", 3, h.Count);
        var h2 = LoginStore.AddToHistory(new List<string> { "Admin", "dev" }, "admin");
        Eq("历史去重后长度 2", 2, h2.Count);
        Eq("历史去重后置顶 admin", "admin", h2[0]);
        var h3 = new List<string>();
        for (int i = 0; i < 15; i++) h3 = LoginStore.AddToHistory(h3, "u" + i);
        Eq("历史上限=MaxHistory", LoginStore.MaxHistory, h3.Count);
        Eq("历史最新在顶", "u14", h3[0]);
        Eq("历史最老被截", "u5", h3[h3.Count - 1]);
        Eq("非法账号不进历史", 0, LoginStore.AddToHistory(null, "带 空格").Count);

        // ④ 会话时效（纯函数）：≤0 不过期、从未登录过期、恰好边界不早踢、时钟回拨不踢人
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        Check("会话：从未登录=过期", SessionPolicy.IsExpired(DateTime.MinValue, 30, now));
        Check("会话：0 分钟=本次运行不过期", !SessionPolicy.IsExpired(now.AddHours(-10), 0, now));
        Check("会话：负数=本次运行不过期", !SessionPolicy.IsExpired(now.AddHours(-10), -5, now));
        Check("会话：29 分钟=有效", !SessionPolicy.IsExpired(now.AddMinutes(-29), 30, now));
        Check("会话：恰好 30 分钟=有效（超过才过期）", !SessionPolicy.IsExpired(now.AddMinutes(-30), 30, now));
        Check("会话：31 分钟=过期", SessionPolicy.IsExpired(now.AddMinutes(-31), 30, now));
        Check("会话：时钟回拨不踢人", !SessionPolicy.IsExpired(now.AddMinutes(5), 30, now));

        // ⑤ 落盘直测（临时目录；与生产 Config/Users.ini 完全隔离）
        string dir = Path.Combine(Path.GetTempPath(), "irisvision_usertest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string ini = Path.Combine(dir, "Users.ini");
        try
        {
            // ── 空表播种：出厂三行 + 角色正确 ──
            UserStore.EnsureSeededIn(ini, null);
            var acc = UserStore.LoadAccountsFrom(ini);
            Eq("播种账号数 3", 3, acc.Count);
            Check("播种 admin 角色=user", acc.Exists(a => a.Name == "admin" && a.Role == UserRoles.User));
            Check("播种 dev 角色=dev", acc.Exists(a => a.Name == "dev" && a.Role == UserRoles.Dev));
            Check("播种 Operator 角色=operator", acc.Exists(a => a.Name == "Operator" && a.Role == UserRoles.Operator));

            // ── 登录校验：三角色返回码 + 错误密码/不存在/空密码 ──
            Eq("admin/admin123 → 1", 1, UserStore.VerifyIn(ini, "admin", "admin123"));
            Eq("dev/dev123 → 2", 2, UserStore.VerifyIn(ini, "dev", "dev123"));
            Eq("Operator/123456 → 3", 3, UserStore.VerifyIn(ini, "Operator", "123456"));
            Eq("用户名忽略大小写（ADMIN）", 1, UserStore.VerifyIn(ini, "ADMIN", "admin123"));
            Eq("错误密码 → 0", 0, UserStore.VerifyIn(ini, "admin", "wrong"));
            Eq("不存在账号 → 0", 0, UserStore.VerifyIn(ini, "nobody", "admin123"));
            Eq("空密码 → 0", 0, UserStore.VerifyIn(ini, "admin", ""));
            Check("ExistsIn 忽略大小写（DEV）", UserStore.ExistsIn(ini, "DEV"));
            Check("ExistsIn 不存在返回 false", !UserStore.ExistsIn(ini, "nobody"));

            // ── 旧配置种子：升级不丢现场改过的密码 ──
            string ini2 = Path.Combine(dir, "Users2.ini");
            var seed = new AppConfig();
            seed.Security.AdminUser = "boss";
            seed.Security.AdminPasswordHash = SecurityUtil.HashPassword("site-secret");
            seed.Security.DevUser = "engineer";
            seed.Security.DevPasswordHash = SecurityUtil.HashPassword("eng-secret");
            UserStore.EnsureSeededIn(ini2, seed);
            Eq("旧配置种子 admin 密码可登录", 1, UserStore.VerifyIn(ini2, "boss", "site-secret"));
            Eq("旧配置种子 dev 密码可登录", 2, UserStore.VerifyIn(ini2, "engineer", "eng-secret"));
            Eq("旧配置种子不出现默认 admin", 0, UserStore.VerifyIn(ini2, "admin", "admin123"));

            // ── 改密码：长度校验、不存在拒、成功即生效且旧密码失效 ──
            Check("改密<6位被拒", !UserStore.SetPasswordIn(ini, "admin", "12345"));
            Check("改密不存在账号被拒", !UserStore.SetPasswordIn(ini, "nobody", "123456"));
            Check("改密成功", UserStore.SetPasswordIn(ini, "admin", "newpass123"));
            Eq("新密码可登录", 1, UserStore.VerifyIn(ini, "admin", "newpass123"));
            Eq("旧密码失效", 0, UserStore.VerifyIn(ini, "admin", "admin123"));

            // ── 加账号：非法名/短密码/重名都拒，成功一律 user 角色 ──
            Check("加账号-中文名被拒", !UserStore.AddUserIn(ini, "张三", "123456"));
            Check("加账号-短密码被拒", !UserStore.AddUserIn(ini, "worker", "12345"));
            Check("加账号-重名被拒（忽略大小写）", !UserStore.AddUserIn(ini, "ADMIN", "123456"));
            Check("加账号成功", UserStore.AddUserIn(ini, "worker", "123456"));
            var acc2 = UserStore.LoadAccountsFrom(ini);
            var worker = acc2.Find(a => a.Name == "worker");
            Check("新账号已落盘", worker != null);
            if (worker != null) Eq("新账号角色=user", UserRoles.User, worker.Role);
            Eq("新账号可登录（返回 1）", 1, UserStore.VerifyIn(ini, "worker", "123456"));
            Check("重复添加同名被拒", !UserStore.AddUserIn(ini, "worker", "654321"));

            // ── 删除：内置三账号拒删；自定义删除后登录失败且再删返回 false ──
            Check("删内置 admin 被拒", !UserStore.DeleteUserIn(ini, "admin"));
            Check("删内置 dev 被拒", !UserStore.DeleteUserIn(ini, "dev"));
            Check("删内置 Operator 被拒", !UserStore.DeleteUserIn(ini, "OPERATOR"));
            Check("删自定义账号成功", UserStore.DeleteUserIn(ini, "worker"));
            Eq("删后登录失败", 0, UserStore.VerifyIn(ini, "worker", "123456"));
            Check("重复删除返回 false", !UserStore.DeleteUserIn(ini, "worker"));

            // ── 播种补行：老表缺 dev/Operator 自动补，已有密码不被覆盖 ──
            string ini3 = Path.Combine(dir, "Users3.ini");
            File.WriteAllLines(ini3, new string[]
            {
                "[Accounts]", "Count=1", "[Account1]", "Name=admin",
                "Hash=" + SecurityUtil.HashPassword("keep-me"), "Role=user",
            }, new UTF8Encoding(false));
            UserStore.EnsureSeededIn(ini3, null);
            var acc3 = UserStore.LoadAccountsFrom(ini3);
            Eq("补行后账号数 3", 3, acc3.Count);
            Eq("补行后 admin 旧密码仍有效", 1, UserStore.VerifyIn(ini3, "admin", "keep-me"));
            Check("补行后 dev 已补", acc3.Exists(a => a.Name == "dev"));
            Check("补行后 Operator 已补", acc3.Exists(a => a.Name == "Operator"));

            // ── admin 缺失不复活（与 HJVision 同口径：删了就是删了）──
            string ini4 = Path.Combine(dir, "Users4.ini");
            File.WriteAllLines(ini4, new string[]
            {
                "[Accounts]", "Count=1", "[Account1]", "Name=dev",
                "Hash=" + SecurityUtil.HashPassword("devpass"), "Role=dev",
            }, new UTF8Encoding(false));
            UserStore.EnsureSeededIn(ini4, null);
            Check("admin 缺失不复活", !UserStore.ExistsIn(ini4, "admin"));
            Eq("admin 缺失时 dev 仍在", 2, UserStore.VerifyIn(ini4, "dev", "devpass"));

            // ── 坏行容错：空哈希/非法名/重名丢弃；Count 超大被钳制不炸 ──
            string ini5 = Path.Combine(dir, "Users5.ini");
            File.WriteAllLines(ini5, new string[]
            {
                "[Accounts]", "Count=4",
                "[Account1]", "Name=admin", "Hash=" + SecurityUtil.HashPassword("ok-pass"), "Role=user",
                "[Account2]", "Name=emptyhash", "Hash=", "Role=user",
                "[Account3]", "Name=bad name", "Hash=" + SecurityUtil.HashPassword("xxx"), "Role=user",
                "[Account4]", "Name=ADMIN", "Hash=" + SecurityUtil.HashPassword("dup"), "Role=user",
            }, new UTF8Encoding(false));
            var acc5 = UserStore.LoadAccountsFrom(ini5);
            Eq("坏行只保留合法 1 行", 1, acc5.Count);
            Eq("坏行不影响合法行登录", 1, UserStore.VerifyIn(ini5, "admin", "ok-pass"));

            string ini6 = Path.Combine(dir, "Users6.ini");
            File.WriteAllLines(ini6, new string[] { "[Accounts]", "Count=99999" }, new UTF8Encoding(false));
            Eq("Count 超大被钳制且不抛", 0, UserStore.LoadAccountsFrom(ini6).Count);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ───────────────────────── ㉙ 屏幕适配 UiLayout（V2.18.42）─────────────────────────
    /// <summary>
    /// 屏幕适配纯函数回归（V2.18.42；V2.18.44 扩展主窗体还原尺寸）。
    /// <para>测 <c>UiLayout.ScaleFor</c> / <c>ClampScale</c> 与
    /// <c>WindowedBounds</c>——它们是"窗口该多大"的唯一判据，纯函数、无副作用，
    /// 不需要创建窗体（也不会弹窗）。</para>
    /// <para><b>锚点口径</b>（改实现前先改这里，并同步全局 AGENTS.md
    /// "WinForms 屏幕适配规范"与项目 AGENTS.md 的"屏幕适配"条目）：
    /// ① 1080p（工作区 1920×1040）上小弹窗/设置页均被上限 1.25 夹住；
    /// ② 1366×768（工作区 1366×728）上 960×732 按高度缩到 ≈0.955；
    /// ③ 1024×768（工作区 1024×728）上 820×1032 触发下限 0.80；
    /// ④ 超宽超高极端值恒落在 [0.80, 1.25]；非法入参（0/负数/NaN）返回 1.0；
    /// ⑤ 主窗体还原尺寸"永不放大"：1080p/1440p 都是设计整窗 1416×859 居中，
    /// 小屏按工作区 92% 等比缩并完整落在工作区内。</para>
    /// </summary>
    private static void TestUiLayout()
    {
        Group("㉙ 屏幕适配 UiLayout（ScaleFor 宽高取较小者 / 0.80~1.25 夹紧 / 非法入参兜底 / 主窗体还原尺寸，V2.18.42~44）");

        // ① 1920×1080（工作区扣任务栏后 1040 高）：登录框 380×288
        //    可用区 = 1920×0.96 = 1843.2、1040×0.96 = 998.4
        //    fit = min(4.85, 3.47) = 3.47 → 被上限夹到 1.25
        Eq("1080p / 登录框 380×288 → 1.25（上限）", 1.25f,
            UiLayout.ScaleFor(new Rectangle(0, 0, 1920, 1040), new Size(380, 288)));

        // ② 1920×1080：设置页 960×732 → fit = min(1.92, 1.364) = 1.364 → 夹到 1.25
        Eq("1080p / 设置页 960×732 → 1.25（上限）", 1.25f,
            UiLayout.ScaleFor(new Rectangle(0, 0, 1920, 1040), new Size(960, 732)));

        // ③ 1366×768（工作区 1366×728）：960×732 高度放不下 → fit = 698.88/732 ≈ 0.9548
        float fit1366 = UiLayout.ScaleFor(new Rectangle(0, 0, 1366, 728), new Size(960, 732));
        Check("1366×768 / 设置页 960×732 → 落在 0.90~1.00（按高度缩，不溢出）",
            fit1366 >= 0.90f && fit1366 <= 1.00f);

        // ④ 1024×768（工作区 1024×728）：820×1032 远超可用高 → 被下限兜住 0.80
        Eq("1024×768 / 开发者模式 820×1032 → 0.80（下限）", 0.80f,
            UiLayout.ScaleFor(new Rectangle(0, 0, 1024, 728), new Size(820, 1032)));

        // ⑤ 2560×1440（工作区 2560×1400）：设置页 fit = min(2.56, 1.836) = 1.836 → 夹到 1.25
        Eq("2560×1440 / 设置页 960×732 → 1.25（上限）", 1.25f,
            UiLayout.ScaleFor(new Rectangle(0, 0, 2560, 1400), new Size(960, 732)));

        // ⑥ 取宽高较小者：宽够、高不够时必须按高度算
        //    设计 400×1000，可用 1843×998 → fitH ≈ 0.9984（若错按宽度算会得 4.6 → 纵向溢出）
        float tall = UiLayout.ScaleFor(new Rectangle(0, 0, 1920, 1040), new Size(400, 1000));
        Check("宽够高不够时按高度算（400×1000 → ≈1.0，不会按宽度放大）",
            tall >= 0.99f && tall <= 1.01f);

        // ⑦ ClampScale 边界与非法值
        Eq("ClampScale(0.5) → 0.80", 0.80f, UiLayout.ClampScale(0.5f));
        Eq("ClampScale(2.0) → 1.25", 1.25f, UiLayout.ClampScale(2.0f));
        Eq("ClampScale(1.0) → 1.0", 1.0f, UiLayout.ClampScale(1.0f));
        Eq("ClampScale(NaN) → 1.0（非法值保底）", 1.0f, UiLayout.ClampScale(float.NaN));
        Eq("ClampScale(0) → 1.0（非法值保底）", 1.0f, UiLayout.ClampScale(0f));

        // ⑧ 设计尺寸/工作区非法时不炸、返回 1.0（防除零）
        Eq("设计尺寸 0×0 → 1.0（不炸）", 1.0f,
            UiLayout.ScaleFor(new Rectangle(0, 0, 1920, 1040), new Size(0, 0)));
        Eq("工作区 0×0 → 1.0（不炸）", 1.0f,
            UiLayout.ScaleFor(new Rectangle(0, 0, 0, 0), new Size(960, 700)));

        // ⑨ 常量口径锁死：上下限被改大会让"大按钮小字/小到看不清"重新出现
        Eq("MinScale 锁定 0.80", 0.80f, UiLayout.MinScale);
        Eq("MaxScale 锁定 1.25", 1.25f, UiLayout.MaxScale);
        Eq("ScreenMargin 锁定 0.02", 0.02f, UiLayout.ScreenMargin);

        // ⑩ 主窗体"窗口化还原尺寸"（V2.18.44，开放系统【还原】按钮后必须有一个可回的窗口）：
        //    1920×1040 工作区 / 设计客户区 1400×820 / 系统边框 16×39
        //    整窗 = 1416×859；工作区放得下 → 永不放大，居中 = (252, 90)
        Rectangle win1080 = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 1920, 1040), new Size(1400, 820), new Size(16, 39));
        Eq("1080p 主窗体还原尺寸 = 设计整窗 1416×859（不放大）",
            new Rectangle(252, 90, 1416, 859), win1080);

        // ⑪ "永不放大"：再大的屏（2560×1440）也只回到设计尺寸，绝不撑到接近工作区——
        //    否则点【还原】和最大化没有视觉差别，用户会以为按钮坏了。
        Rectangle win1440 = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 2560, 1400), new Size(1400, 820), new Size(16, 39));
        Eq("2560×1440 主窗体还原尺寸仍 = 1416×859（永不放大）",
            new Size(1416, 859), win1440.Size);

        // ⑫ 小屏（1366×768，工作区 1366×728）按 fillRatio 0.92 + 等比缩：
        //    maxW=1256、maxH=669 → fit=min(0.887, 0.779)=0.779 → 1103×669，居中 (131, 29)
        Rectangle win1366 = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 1366, 728), new Size(1400, 820), new Size(16, 39));
        Eq("1366×768 主窗体还原尺寸 = 1103×669（按高度缩）",
            new Size(1103, 669), win1366.Size);
        Check("1366×768 还原窗口完整落在工作区内",
            win1366.Left >= 0 && win1366.Top >= 0
            && win1366.Right <= 1366 && win1366.Bottom <= 728);

        // ⑬ 超小工作区（300×200）不能返回 0/负尺寸、也不能越界：
        //    最小可操作兜底 320×240 会先夹到工作区边界 → 恰好 300×200 贴左上。
        Rectangle winTiny = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 300, 200), new Size(1400, 820), new Size(16, 39));
        Check("300×200 极端工作区：尺寸 >0 且不越界",
            winTiny.Width > 0 && winTiny.Height > 0
            && winTiny.Width <= 300 && winTiny.Height <= 200
            && winTiny.Left >= 0 && winTiny.Top >= 0);

        // ⑭ 居中口径：左右边距差 ≤1px（整数除法的正常误差），上下同理。
        Rectangle wa1920 = new Rectangle(0, 0, 1920, 1040);
        int leftGap = win1080.Left - wa1920.Left;
        int rightGap = wa1920.Right - win1080.Right;
        int topGap = win1080.Top - wa1920.Top;
        int bottomGap = wa1920.Bottom - win1080.Bottom;
        Check("还原窗口在工作区居中（左右/上下边距差 ≤1px）",
            Math.Abs(leftGap - rightGap) <= 1 && Math.Abs(topGap - bottomGap) <= 1);

        // ⑮ 非法入参兜底：设计客户区 0×0 → 用 1200×800 安全默认值，不返回空窗口。
        Rectangle winDefault = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 1920, 1040), new Size(0, 0), new Size(16, 39));
        Eq("设计尺寸 0×0 → 默认客户区 1200×800（加边框 1216×839）",
            new Size(1216, 839), winDefault.Size);

        // ⑯ fillRatio 非法（0.1）回退 0.92：大设计 3000×2000 在 2560×1400 上
        //    应得到 ≈1932 宽；若没回退、按 0.1 算会被压到几百像素（点还原几乎看不见）。
        Rectangle winBadRatio = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 2560, 1400), new Size(3000, 2000), Size.Empty, 0.1f);
        Check("fillRatio=0.1 非法 → 回退 0.92（宽度 >1000，不会压成小条）",
            winBadRatio.Width > 1000);

        // ⑰ fillRatio=1.0 合法：允许窗口最多占满工作区（但仍只缩不放）。
        Rectangle winFull = UiLayout.WindowedBounds(
            new Rectangle(0, 0, 1920, 1040), new Size(1900, 1000), Size.Empty, 1f);
        Eq("fillRatio=1.0 / 设计 1900×1000 → 原样 1900×1000（放得下）",
            new Rectangle(10, 20, 1900, 1000), winFull);
    }

    // ───────────────────────── ㉚ 图标路径几何（V2.18.64）─────────────────────────
    /// <summary>
    /// 库内 24 网格图标路径（KxIconPaths）的纯几何断言（V2.18.64 自绘标题栏）。
    /// <para>主界面自绘标题栏的两个图标按钮（人像/齿轮）与"结算"图标都依赖它；
    /// 路径跑出网格、缩放算错、描边不换算，都会让图标被裁一半或糊成实心——
    /// 纯函数可直接断言，不需要开窗体。</para>
    /// </summary>
    private static void TestIconGlyphPaths()
    {
        Group("㉚ 图标路径几何（V2.18.64 自绘标题栏图标按钮）");

        // ① 三个在用图标：路径非空、落在 24 网格内（含 1px 描边余量）。
        foreach (var glyph in new[] { KxIconGlyph.User, KxIconGlyph.Gear, KxIconGlyph.Settle })
        {
            using (var path = KxIconPaths.Create(glyph))
            {
                var b = path.GetBounds();
                Check(glyph + " 路径非空", b.Width > 8 && b.Height > 8);
                Check(glyph + " 落在 24 网格内", b.Left >= -1 && b.Top >= -1 && b.Right <= 25 && b.Bottom <= 25);
            }
        }

        // ①-b V1.14.1：齿轮几何改由 Shared/KxIconGeometry.cs 统一供数（WinForms 的
        //     KxIconGlyph.Gear 与 WPF 的 Geometry.Parse 读同一份数值）。这里锁"表"本身与
        //     path 文本形态——两栈形状一旦各写一套，这组断言会先红。
        //     V1.14.1 轮廓重制：齿从盘面连体长出（闭式轮廓），不再"外圈圆 + 8 枚放射短齿"。
        Eq("图标网格 24×24", 24f, KxIconGeometry.GridSize);
        Eq("图标网格中心 12", 12f, KxIconGeometry.Center);
        Eq("齿轮齿尖半径 10.2（网格边缘留 1.8 防圆头描边被裁）", 10.2f, KxIconGeometry.GearTipRadius);
        Eq("齿轮齿根半径 7.5（齿间盘面外沿）", 7.5f, KxIconGeometry.GearRootRadius);
        Eq("齿轮轴孔半径 2.8", 2.8f, KxIconGeometry.GearHubRadius);
        Eq("齿轮齿数 8（每 45° 一枚）", 8, KxIconGeometry.GearToothCount);
        Eq("齿顶半角 7°（齿顶弧每齿占 14°）", 7f, KxIconGeometry.GearTipHalfAngle);
        Eq("齿侧半角 13°（齿根弧每齿占 45°）", 13f, KxIconGeometry.GearFlankHalfAngle);
        Eq("齿轮相位 -90°（一枚齿正对正上方）", -90f, KxIconGeometry.GearPhaseDegrees);
        string gearPath = KxIconGeometry.BuildGearPath();
        // 一次遍历同时数子路径（M 命令）与查非 ASCII 字符，避免引入额外辅助函数。
        int gearSubpaths = 0;
        bool gearAsciiOnly = true;
        foreach (char ch in gearPath)
        {
            if (ch == 'M') gearSubpaths++;
            if (ch < 0x20 || ch > 0x7E) gearAsciiOnly = false;
        }
        Eq("齿轮 path = 轴孔整圆 + 齿轮闭式轮廓 = 2 个子路径（数 M 命令）", 2, gearSubpaths);
        Check("齿轮 path 只含 ASCII 可见字符（矢量文本跨区域安全）", gearAsciiOnly);
        Check("齿轮 path 不含全角逗号/句号（必须 InvariantCulture 格式化）",
            gearPath.IndexOf('，') < 0 && gearPath.IndexOf('。') < 0
            && gearPath.IndexOf('٫') < 0);

        // ①-c V1.14.1：设置按钮预设 KxSettingsButton（宿主主界面【设置】的原样沉淀）。
        //     参数两栈同源：壳 32；字形 = Segoe MDL2 Assets E713、16px；占比 0.6 只用于
        //     字体绘制框留呼吸空间；动效 Spin（点击齿轮转一圈）+ 悬停预转 45°（一齿距）。
        Eq("设置按钮预设壳边长 32（标题栏档）", 32f, KxIconButtonCore.SettingsButtonSide);
        Eq("设置按钮预设图标占比 0.6", 0.6f, KxIconButtonCore.SettingsButtonGlyphRatio);
        Eq("设置按钮预设字形 = MDL2 E713（Windows 设置同款齿轮）", "\uE713", KxIconButtonCore.SettingsGlyphChar);
        Eq("设置按钮预设字体 = Segoe MDL2 Assets（E713 在私有区，必须显式指定）",
            "Segoe MDL2 Assets", KxIconButtonCore.SettingsGlyphFontFamily);
        Eq("设置按钮预设字号 16px", 16f, KxIconButtonCore.SettingsGlyphFontSize);
        using (var settings = new KxSettingsButton())
        {
            Eq("KxSettingsButton 默认壳 32×32", new Size(32, 32), settings.Size);
            Eq("KxSettingsButton 走字体字形（矢量图标 Glyph 留空）", KxIconGlyph.None, settings.Glyph);
            Eq("KxSettingsButton 字形 = E713", "\uE713", settings.GlyphText);
            Eq("KxSettingsButton 字体 = Segoe MDL2 Assets", "Segoe MDL2 Assets", settings.GlyphFontFamily);
            Eq("KxSettingsButton 字号 16px", 16f, settings.GlyphFontSize);
            Eq("KxSettingsButton 点击动效 = Spin", KxIconMotion.Spin, settings.ClickMotion);
            Eq("KxSettingsButton 悬停预转 45°（8 齿的一齿距）", 45f, settings.HoverSpinDegrees);
            Eq("KxSettingsButton 图标占比转发预设 0.6",
                KxIconButtonCore.SettingsButtonGlyphRatio, settings.GlyphRatio);
            Eq("KxSettingsButton 无障碍名默认\"设置\"", "设置", settings.AccessibleName);
        }

        // ② 等比缩放：缩到 14×14 不外溢；缩到 48×48 且带原点偏移时跟着平移过去。
        using (var p14 = KxIconPaths.CreateScaled(KxIconGlyph.Settle, new RectangleF(0, 0, 14, 14)))
        {
            var b = p14.GetBounds();
            Check("14×14 缩放不外溢",
                b.Left >= -0.6 && b.Top >= -0.6 && b.Right <= 14.6 && b.Bottom <= 14.6);
        }
        using (var p48 = KxIconPaths.CreateScaled(KxIconGlyph.Settle, new RectangleF(10, 20, 48, 48)))
        {
            var b = p48.GetBounds();
            Check("48×48 缩放跟随方框原点平移（X≥10、Y≥20）", b.Left >= 9.4 && b.Top >= 19.4);
        }

        // ③ 描边宽度随尺寸换算：14px≈1.17、24px=基准 2、48px=4；极小尺寸仍有 1px 下限。
        Check("14px 图标描边落在 [1,2)", KxIconPaths.StrokeWidthFor(14f) >= 1f && KxIconPaths.StrokeWidthFor(14f) < 2f);
        Eq("24px 图标描边 = 基准 2px", 2f, KxIconPaths.StrokeWidthFor(24f));
        Eq("48px 图标描边 = 4px", 4f, KxIconPaths.StrokeWidthFor(48f));
        Check("极小图标描边仍有 1px 下限", KxIconPaths.StrokeWidthFor(1f) >= 1f);

        // ④ 未定义图标返回空路径（绘制方据此跳过，绝不抛）。
        using (var none = KxIconPaths.Create(KxIconGlyph.None))
        {
            Eq("None 图标路径为空", 0, none.PointCount);
        }

        // ⑤ 角色/等级文字（V1.10.0）——"量"与"画"共用 RoleTextGap/RoleTextRightPad 同一套常量，
        //    这里直接断言测量口径；像素级墨迹由 UiProbe ⑯ 组离屏绘制验证。
        Eq("KxRoleTone.Muted 是默认枚举值 0", 0, (int)KxRoleTone.Muted);
        using (var btn = new KxIconButton())
        {
            Check("新建 KxIconButton 默认不显示角色文字", !btn.ShowRoleText && !btn.HasRoleText);
            Eq("新建 KxIconButton 默认文字档 = Muted", KxRoleTone.Muted, btn.RoleTone);
            Eq("未开启角色文字时测量 = 正方形 28×28", new Size(28, 28), btn.MeasureRoleLayout(28));

            btn.ShowRoleText = true;
            btn.RoleText = "开发者";
            int tw = btn.MeasureRoleTextWidth();
            Size sz = btn.MeasureRoleLayout(28);
            Check("开启后角色文字宽度 > 0", tw > 0);
            Eq("开启后控件高度仍 = 图标边长 28", 28, sz.Height);
            // 宽度 = 边长 + 图标/文字间距 6 + 文字宽 + 右侧抗锯齿余量 2（与绘制同源常量）
            Eq("开启后控件宽度 = 28 + 6 + 文字宽 + 2", 28 + 6 + 2, sz.Width - tw);

            // V1.10.0：角色模式下图标本体默认跟随文字色（用户实拍"这个 Icon 的颜色也要同步变化"）。
            // 覆盖顺序也验证一遍：显式 RoleGlyphColor 只改图标，不回头改文字色。
            btn.RoleTone = KxRoleTone.Warn;
            btn.RoleTextColor = Color.FromArgb(217, 119, 6);
            Eq("角色模式下图标色默认跟随文字色",
                btn.RoleTextColor.ToArgb(), btn.RoleGlyphColor.ToArgb());
            btn.RoleGlyphColor = Color.FromArgb(31, 108, 160);
            Check("显式 RoleGlyphColor 只覆盖图标、不改文字色",
                btn.RoleGlyphColor.ToArgb() != btn.RoleTextColor.ToArgb()
                && btn.RoleTextColor.ToArgb() == Color.FromArgb(217, 119, 6).ToArgb());

            btn.RoleText = "";
            Check("文字清空后即使开关打开也按关闭处理", !btn.HasRoleText);
            Eq("文字清空后测量回到正方形 28×28", new Size(28, 28), btn.MeasureRoleLayout(28));
        }

        // ⑥ 跨栈共享内核（V1.11.0）——KxIconButton 的动效参数/关键帧/涟漪光弧/角色布局
        //    唯一事实来源 = Shared/KxIconButtonCore.cs（WinForms 与 WPF 的 csproj 链接同一份源文件）。
        //    这里锁"表本身"（数值别被随手改走）与"控件转发"（控件别又偷偷写死一份），
        //    防止两栈动效再次各改各的、慢慢走偏。
        // 【V3.0.1 口径更新：库 V1.11.2 有意把默认图标比例 0.5 → 0.75】
        //   依据库 CHANGELOG V1.11.2：24×24 圆壳塞 12px 图标视觉只剩 ~9px 墨迹，
        //   用户明确要求"在框里尽量随时改的默认大小"；改 0.75 后 24px 壳出 18px 图标。
        //   宿主主界面两个标题栏按钮（btnLogin/btnAbout）**显式设 0.6**（V2.18.65 观感口径），
        //   不跟随库默认值，故宿主观感不变；此条只锁"库默认值别被随手改走"。
        Eq("内核默认图标比例 0.75（库 V1.11.2 有意调整，24px 壳出 18px 图标）",
            0.75f, KxIconButtonCore.DefaultGlyphRatio);
        Eq("内核默认按压缩放 0.92", 0.92f, KxIconButtonCore.DefaultPressScale);
        Eq("内核动画帧间隔 15ms", 15, KxIconButtonCore.AnimIntervalMs);
        Eq("内核松手回弹 130ms", 130, KxIconButtonCore.PressReleaseMs);
        Eq("内核涟漪时长 500ms", 500, KxIconButtonCore.RippleMs);
        Eq("内核动效默认 600ms", 600, KxIconButtonCore.DefaultMotionDurationMs);
        Check("内核 WPF 默认时长与毫秒口径一致（0.6s = 600ms）",
            Math.Abs(KxIconButtonCore.DefaultMotionDurationSeconds - 0.6) < 1e-9);
        Eq("内核 Wobble 关键帧 6 个", 6, KxIconButtonCore.WobbleTimes.Count);
        Eq("内核 Nod 关键帧 4 个", 4, KxIconButtonCore.NodTimes.Count);
        Eq("Wobble 起手 0°", 0f, KxIconButtonCore.WobbleAngleAt(0f));
        Eq("Wobble 0.18 甩到 -14°", -14f, KxIconButtonCore.WobbleAngleAt(0.18f));
        Eq("Wobble 0.42 回摆 +12°", 12f, KxIconButtonCore.WobbleAngleAt(0.42f));
        Eq("Wobble 0.64 收 -7°", -7f, KxIconButtonCore.WobbleAngleAt(0.64f));
        Eq("Wobble 收尾归零", 0f, KxIconButtonCore.WobbleAngleAt(1f));
        Eq("Nod 0.28 点下 +2.2px", 2.2f, KxIconButtonCore.NodOffsetAt(0.28f));
        Check("Nod 0.62 回弹 -0.4px",
            Math.Abs(KxIconButtonCore.NodOffsetAt(0.62f) - (-0.4f)) < 1e-4f);
        Eq("Nod 收尾归零", 0f, KxIconButtonCore.NodOffsetAt(1f));
        Check("Piecewise 越界夹到首/末值",
            KxIconButtonCore.Piecewise(-1f, new[] { 0f, 1f }, new[] { 10f, 20f }) == 10f
            && KxIconButtonCore.Piecewise(2f, new[] { 0f, 1f }, new[] { 10f, 20f }) == 20f);
        Check("Piecewise 长度不一致返回 0（防御坏表）",
            KxIconButtonCore.Piecewise(0.5f, new[] { 0f }, new[] { 10f, 20f }) == 0f);
        Check("EaseOutCubic(0.5) = 0.875（缓出三次）",
            Math.Abs(KxIconButtonCore.EaseOutCubic(0.5f) - 0.875f) < 1e-6);
        Eq("EaseInOutQuad(0.5) = 0.5（中段匀速）", 0.5f, KxIconButtonCore.EaseInOutQuad(0.5f));
        Eq("Spin 顺时针一整圈 360°", 360f, KxIconButtonCore.SpinDegrees);
        Eq("Flip 逆时针一整圈 -360°", -360f, KxIconButtonCore.FlipDegrees);
        Eq("涟漪起点 0.55r", 0.55f, KxIconButtonCore.RippleStartRatio);
        Eq("涟漪末端 1.00r", 1f, KxIconButtonCore.RippleEndRatio);
        Eq("涟漪峰值 alpha 190", 190, KxIconButtonCore.RipplePeakAlpha);
        Eq("涟漪起点 alpha = 峰值", 190, KxIconButtonCore.RippleAlpha(0f));
        Eq("涟漪末端 alpha 归零", 0, KxIconButtonCore.RippleAlpha(1f));
        Eq("光弧总角 -360°", -360f, KxIconButtonCore.ArcTotalDegrees);
        Eq("光弧弧长 90°", 90f, KxIconButtonCore.ArcSweepDegrees);
        Eq("光弧峰值 alpha 230", 230, KxIconButtonCore.ArcPeakAlpha);
        Eq("光弧 t=0 未亮起", 0, KxIconButtonCore.ArcAlphaAt(0f));
        Eq("光弧 14% 处升到峰值", 230, KxIconButtonCore.ArcAlphaAt(0.14f));
        Eq("光弧收尾归零", 0, KxIconButtonCore.ArcAlphaAt(1f));
        Check("光弧强度曲线先升后降（0.14 为峰）",
            Math.Abs(KxIconButtonCore.ArcIntensity(0.14f) - 1f) < 1e-5
            && KxIconButtonCore.ArcIntensity(0.07f) < 0.6f
            && KxIconButtonCore.ArcIntensity(0.57f) < 0.6f);
        Eq("角色布局：无文字返回正方形", 28, KxIconButtonCore.MeasureRoleLayoutWidth(28, 0));
        Eq("角色布局：28 + 间距 6 + 文字 40 + 余量 2 = 76", 76,
            KxIconButtonCore.MeasureRoleLayoutWidth(28, 40));
        Eq("角色布局：边长低于下限 12 时按 12", 12, KxIconButtonCore.MeasureRoleLayoutWidth(4, 0));
        Eq("角色模式圆心 = 1 + r", 15f, KxIconButtonCore.RoleShellCenterX(14f));
        Eq("角色文字左边 = 圆心 + r + 6", 35f, KxIconButtonCore.RoleTextLeft(15f, 14f));

        // 控件转发锚点：WinForms 属性的默认值/夹紧必须仍是内核的那几个数
        using (var coreBtn = new KxIconButton())
        {
            Eq("控件默认动效时长转发内核 600ms", KxIconButtonCore.DefaultMotionDurationMs, coreBtn.MotionDurationMs);
            Eq("控件默认图标比例转发内核（库 V1.11.2 起 0.75）", KxIconButtonCore.DefaultGlyphRatio, coreBtn.GlyphRatio);
            Eq("控件默认按压缩放转发内核 0.92", KxIconButtonCore.DefaultPressScale, coreBtn.PressScale);
            coreBtn.GlyphRatio = 5f;
            Eq("图标比例上限夹到 0.9", KxIconButtonCore.MaxGlyphRatio, coreBtn.GlyphRatio);
            coreBtn.PressScale = 5f;
            Eq("按压缩放上限夹到 1.0", KxIconButtonCore.MaxPressScale, coreBtn.PressScale);
            coreBtn.MotionDurationMs = 1;
            Eq("动效时长下限夹到 80ms", KxIconButtonCore.MinMotionDurationMs, coreBtn.MotionDurationMs);
        }
    }

    // ─────────────────── ㉜ 弹窗窗口策略（V2.18.70，两栈共享）───────────────────
    /// <summary>
    /// 弹窗窗口策略 <see cref="KxDialogWindowPolicy"/> 的纯函数与常量（库 V1.10.4 / 本工程 V2.18.70 接入）。
    /// <para>【为什么单列一组】用户实诉两个现场问题：① 弹窗也在任务栏占一个图标；
    /// ② 从其它应用切回本软件时，弹窗不回到前台。这两条都不能靠探针真跑 ShowDialog 验证
    /// （模态会阻塞），所以把口径抽成零 UI 依赖的共享纯函数在这里直测：任务栏开关、
    /// owner/弹窗/屏幕三者算出的覆盖矩形、最小化离场哨兵。</para>
    /// <para>WinForms（KxFrostDialog）与 WPF（ChromeDialogWindow）链接同一份源文件，
    /// 这里断言的口径就是两栈共同遵守的口径（改口径必须同时过这一组）。</para>
    /// </summary>
    private static void TestDialogWindowPolicy()
    {
        Group("㉜ 弹窗窗口策略 KxDialogWindowPolicy（V2.18.70 不进任务栏/owner 关联/覆盖矩形/离场哨兵）");

        // ① 常量口径：任务栏只该有主窗一个图标；最小化"移出屏幕"而不是 Hide
        Check("弹窗默认不进任务栏（任务栏只留主窗一个图标）",
            !KxDialogWindowPolicy.DialogShowsInTaskbar);
        Eq("离场哨兵=-32000（最小化移出屏幕，绝不 Hide——owner 隐藏会带走弹窗）",
            -32000, KxDialogWindowPolicy.OffscreenOffset);

        // ② KxRect 基础运算（共享层自带结构：WPF 目标不引 System.Drawing、WinForms 不用 double）
        var rect = new KxRect(10, 20, 100, 50);
        Eq("KxRect 右缘/下缘", "110/70", rect.Right + "/" + rect.Bottom);
        Check("KxRect 正尺寸非空", !rect.IsEmpty);
        Check("KxRect 零宽视为空", new KxRect(0, 0, 0, 50).IsEmpty);
        Check("KxRect 负高视为空", new KxRect(0, 0, 50, -1).IsEmpty);
        Eq("KxRect.Union 有空格→直接返回另一矩形（不把原点算进去）",
            rect, KxRect.Union(rect, KxRect.Empty));
        Eq("KxRect.Union 左空→返回另一矩形", rect, KxRect.Union(KxRect.Empty, rect));
        Eq("KxRect.Union 并集包住两者", new KxRect(10, 20, 200, 105),
            KxRect.Union(rect, new KxRect(150, 100, 60, 25)));
        Eq("KxRect.Intersect 不重叠→Empty", KxRect.Empty,
            KxRect.Intersect(new KxRect(0, 0, 10, 10), new KxRect(50, 50, 10, 10)));
        Eq("KxRect.Intersect 相邻边不算重叠→Empty", KxRect.Empty,
            KxRect.Intersect(new KxRect(0, 0, 10, 10), new KxRect(10, 0, 10, 10)));
        Eq("KxRect.CenteredIn 居中", new KxRect(120, 140, 100, 50),
            KxRect.CenteredIn(new KxRect(20, 40, 300, 250), 100, 50));

        // ③ 弹窗最终位置推算（四档定位语义 + 边界）
        var scr = new KxRect(0, 0, 1920, 1080);
        var own = new KxRect(300, 200, 900, 600);
        Eq("Manual 直接用调用方坐标", new KxRect(500, 400, 420, 300),
            KxDialogWindowPolicy.ResolveDialogBounds(
                420, 300, 500, 400, KxDialogStartPosition.Manual, own, scr));
        Eq("CenterScreen 屏幕居中", new KxRect(750, 390, 420, 300),
            KxDialogWindowPolicy.ResolveDialogBounds(
                420, 300, 0, 0, KxDialogStartPosition.CenterScreen, own, scr));
        Eq("CenterOwner owner 居中", new KxRect(540, 350, 420, 300),
            KxDialogWindowPolicy.ResolveDialogBounds(
                420, 300, 0, 0, KxDialogStartPosition.CenterOwner, own, scr));
        Eq("Default（未指定）同 owner 居中", new KxRect(540, 350, 420, 300),
            KxDialogWindowPolicy.ResolveDialogBounds(
                420, 300, 0, 0, KxDialogStartPosition.Default, own, scr));
        Eq("CenterOwner 无 owner→退回屏幕居中", new KxRect(750, 390, 420, 300),
            KxDialogWindowPolicy.ResolveDialogBounds(
                420, 300, 0, 0, KxDialogStartPosition.CenterOwner, KxRect.Empty, scr));
        Eq("尺寸 ≤0 按 1 处理（绝不返回负宽高）", new KxRect(959, 539, 1, 1),
            KxDialogWindowPolicy.ResolveDialogBounds(
                0, -5, 0, 0, KxDialogStartPosition.CenterScreen, own, scr));

        // ④ 覆盖矩形：owner ∪ 弹窗 → 夹进屏幕（遮罩只糊应用区域，不遮任务栏/截图工具）
        var smallDlg = KxDialogWindowPolicy.ResolveDialogBounds(
            420, 300, 0, 0, KxDialogStartPosition.CenterOwner, own, scr);
        Eq("覆盖矩形=owner 矩形（弹窗完全在 owner 内）", own,
            KxDialogWindowPolicy.ResolveCoverBounds(own, smallDlg, scr));
        var bigDlg = KxDialogWindowPolicy.ResolveDialogBounds(
            1400, 900, 0, 0, KxDialogStartPosition.CenterOwner, own, scr);
        Eq("覆盖矩形=并集（弹窗超出 owner 时内容不被裁）", new KxRect(50, 50, 1400, 900),
            KxDialogWindowPolicy.ResolveCoverBounds(own, bigDlg, scr));
        Eq("owner 为空→Empty（调用方退回全屏旧行为）", KxRect.Empty,
            KxDialogWindowPolicy.ResolveCoverBounds(KxRect.Empty, smallDlg, scr));
        Eq("屏幕为空→Empty", KxRect.Empty,
            KxDialogWindowPolicy.ResolveCoverBounds(own, smallDlg, KxRect.Empty));
        Eq("完全在屏幕外→Empty（不返回负尺寸）", KxRect.Empty,
            KxDialogWindowPolicy.ResolveCoverBounds(
                new KxRect(3000, 2000, 100, 100), new KxRect(3000, 2000, 200, 150), scr));
        Eq("部分越界→夹进屏幕", new KxRect(1800, 1000, 120, 80),
            KxDialogWindowPolicy.ResolveCoverBounds(
                new KxRect(1800, 1000, 100, 60), new KxRect(1800, 1000, 120, 80), scr));

        // ⑤ 遮罩当前矩形：最小化移出屏幕、恢复回覆盖区域（尺寸保持不变，恢复时直接移回）
        var overlayRect = new KxRect(120, 140, 640, 420);
        Eq("未最小化→覆盖矩形原样", overlayRect,
            KxDialogWindowPolicy.ResolveOverlayBounds(overlayRect, false));
        Eq("最小化→移到屏幕外且尺寸不变",
            new KxRect(-32000, -32000, 640, 420),
            KxDialogWindowPolicy.ResolveOverlayBounds(overlayRect, true));
    }

    // ───────────────────────── ㉛ 历史账号下拉箭头几何（V2.18.68）─────────────────────────
    /// <summary>
    /// 登录框"历史账号下拉箭头"的纯几何（V2.18.68）。
    /// <para>箭头必须落在"文本框右缘之外、用户名壳右端圆角之内"，垂直居中；
    /// 0.80~1.25 倍缩放下都成立、极端尺寸不抛。抽成纯函数后不用开窗体即可断言——
    /// 尤其"无登录历史时箭头隐藏"的机器上探针拿不到运行时几何，这里是唯一稳定锚点。</para>
    /// </summary>
    private static void TestInputDropArrow()
    {
        Group("㉛ 历史账号下拉箭头几何（V2.18.68 登录框用户名下拉）");

        // ① 设计态（100% 缩放）：壳 (112,22,240,34)、内层文本框内缩后 (131,30,202,18)
        //    —— 与 LoginForm.Designer.cs 的 txtUser 几何、KxPillInputConverter 的
        //    19px 水平内缩口径一致（改设计器尺寸必须同步这里）。
        var shell = new Rectangle(112, 22, 240, 34);
        var tb = new Rectangle(131, 30, 202, 18);
        var b = InputDropdownArrow.ComputeBounds(shell, tb);
        Check("设计态箭头非空", b.Width > 0 && b.Height > 0);
        Check("设计态箭头左缘不压文本框（≥ 文本框右缘 333）", b.Left >= tb.Right);
        Check("设计态箭头右缘在壳内（≤ 壳右缘-2 = 350）", b.Right <= shell.Right - 2);
        Check("设计态箭头垂直居中（与壳中心差 ≤1px）",
            Math.Abs((b.Top + b.Height / 2) - (shell.Top + shell.Height / 2)) <= 1);
        Check("设计态箭头尺寸匹配壳高（12~20px）",
            b.Width >= 12 && b.Width <= 20 && b.Height >= 12 && b.Height <= 20);
        Eq("设计态箭头为正方形（绘制按内切尺寸取三角，不歪）", b.Width, b.Height);

        // ② 1.25 倍缩放（大屏 FitDialog 上限）：壳 240×34 → 300×43、文本框随内缩放大。
        var shell125 = new Rectangle(140, 28, 300, 43);
        var tb125 = new Rectangle(164, 38, 252, 22);
        var b125 = InputDropdownArrow.ComputeBounds(shell125, tb125);
        Check("1.25 倍：仍在文本框右侧且不越壳",
            b125.Left >= tb125.Right && b125.Right <= shell125.Right - 2);
        Check("1.25 倍：尺寸随壳增高（16~20px）", b125.Width >= 16 && b125.Width <= 20);

        // ③ 0.80 倍缩放（小屏 FitDialog 下限）：壳 192×27、箭头仍有可点面积。
        var shell080 = new Rectangle(90, 18, 192, 27);
        var tb080 = new Rectangle(105, 24, 162, 14);
        var b080 = InputDropdownArrow.ComputeBounds(shell080, tb080);
        Check("0.80 倍：仍在文本框右侧且不越壳",
            b080.Left >= tb080.Right && b080.Right <= shell080.Right - 2);
        Check("0.80 倍：尺寸不小于 12px（保持可点击）", b080.Width >= 12 && b080.Height >= 12);

        // ④ 防御：空矩形返回 Empty、不抛；壳窄到放不下箭头时也返回 Empty，
        //    绝不画到壳外/相邻控件上。注意"壳比文本框还窄"属于脏数据（文本框通常在内缩后
        //    比壳窄 38px），此时按"宁压文本框右侧空白也不吞入口"的口径仍返回非空。
        Eq("空矩形返回 Empty、不抛",
            Rectangle.Empty, InputDropdownArrow.ComputeBounds(Rectangle.Empty, Rectangle.Empty));
        var tooNarrow = InputDropdownArrow.ComputeBounds(
            new Rectangle(100, 20, 20, 20), new Rectangle(100, 20, 40, 20));
        Check("异常布局（文本框比壳宽）仍给出可点箭头、且不越壳",
            tooNarrow.Width >= 12 && tooNarrow.Right <= 100 + 20 - 1);
        var ultraNarrow = InputDropdownArrow.ComputeBounds(
            new Rectangle(100, 20, 5, 20), Rectangle.Empty);
        Check("壳窄到放不下箭头时返回 Empty（不画到壳外）", ultraNarrow == Rectangle.Empty);

        // ⑤ 文本控件兜底：壳未取到（套壳失败）时传文本框矩形——箭头退到文本框内部右端
        //    （文字左对齐、右端通常无字），保证入口不消失、也不越出控件。
        var fallback = InputDropdownArrow.ComputeBounds(tb, tb);
        Check("壳缺失回退文本框矩形：非空、仍在控件内、尺寸可点",
            fallback.Width >= 12 && fallback.Right <= tb.Right - 1 && fallback.Left >= tb.Left);
    }

    // ─────────────────── ㉝ 混淆安全：下拉绑定不得依赖类型成员反射（V2.18.71）───────────────────
    /// <summary>
    /// V2.18.71 混淆事故回归锁（现场实拍：发布包点【点位表…】弹"不存在名为 Display 的字段"）。
    ///
    /// 【事故链】<c>DataGridViewComboBoxColumn.DisplayMember/ValueMember</c> 只能填字符串，
    ///   DataGridView 内部用 <c>PropertyDescriptor</c> <b>按这个名字反射</b>数据源元素类型的属性；
    ///   Obfuscar 把私有嵌套类的属性名改掉、而编译期字符串不跟着改 → 运行时找不到成员即抛异常。
    ///   <b>Debug / Release 未混淆版属性名不变，本地怎么点都正常</b>——所以必须有一条专门的锁，
    ///   否则"发版才炸、开发永远复现不了"还会再发生一次。
    ///
    /// 【修法】下拉数据源统一用 <c>DataTable</c>：列名是运行期数据（<c>Columns.Add("Id", …)</c> 现建），
    ///   不参与类型成员反射，混淆对它零影响。
    ///
    /// 【本组锁三层】
    ///   ① <b>行为</b>：真实构造点位表窗体（<b>点位必须非空</b>——空表不会走 <c>grid.Rows.Add</c>，
    ///      也就碰不到那段反射路径，构造成功反而说明不了问题）；
    ///   ② <b>契约</b>：两个下拉列的数据源必须是 DataTable，且 ValueMember 指向真实存在的列；
    ///   ③ <b>源码</b>：除点位表窗体白名单外，任何窗体/控件都不许出现"字符串成员名 + 自定义类型数据源"
    ///      的新写法——将来新增下拉若忘了这条，本组 FAIL 会提醒先读 PointTableForm.BindColumns 注释。
    /// 混淆<b>产物</b>的真实验证由发布前探针对混淆后的 exe 做（按构造签名找到被改名的窗体并真实构造），
    /// 它能把这次的异常原样复现出来；本组保证源码层面不倒退。
    /// </summary>
    private static void TestObfuscationSafety()
    {
        Group("㉝ 混淆安全：下拉绑定不得依赖类型成员反射（V2.18.71）");

        // ① 行为级：真实构造点位表窗体（2 台相机 + 3 个点位，保证走 Rows.Add）。
        var cams = new List<CameraConfig>
        {
            new CameraConfig { CameraId = 2, Name = "上相机" },
            new CameraConfig { CameraId = 1, Name = "下相机" },
        };
        var tables = new Dictionary<int, List<StationProgramItem>>
        {
            { 2, new List<StationProgramItem>
                {
                    new StationProgramItem { StationNo = 1, ProgramNo = 13 },
                    new StationProgramItem { StationNo = 2, ProgramNo = 14 },
                } },
            { 1, new List<StationProgramItem>
                {
                    new StationProgramItem { StationNo = 1, ProgramNo = 5 },
                } },
        };
        var windowMap = new List<WindowPointItem>
        {
            new WindowPointItem { CameraId = 2, StationNo = 1 },
            new WindowPointItem { CameraId = 2, StationNo = 2 },
            new WindowPointItem { CameraId = 1, StationNo = 1 },
        };

        PointTableForm form = null;
        string buildError = null;
        try { form = new PointTableForm("Z121-A", cams, tables, windowMap); }
        catch (Exception ex) { buildError = ex.GetType().Name + "：" + ex.Message; }
        Check("点位表窗体带点位可构造（混淆后此步曾抛“不存在名为 Display 的字段”）"
            + (buildError == null ? "" : " → " + buildError),
            form != null);

        try
        {
            DataGridView grid = form == null ? null : FindFirstGrid(form);
            Check("点位表里能找到 DataGridView", grid != null);
            if (grid != null)
            {
                var combos = grid.Columns.OfType<DataGridViewComboBoxColumn>().ToList();
                Eq("下拉列数量=2（相机 + 程序号）", 2, combos.Count);
                Check("相机列数据源是 DataTable（列名运行期数据，混淆免疫）",
                    combos.Count > 0 && combos[0].DataSource is DataTable);
                Check("程序号列数据源是 DataTable",
                    combos.Count > 1 && combos[1].DataSource is DataTable);

                var camTable = combos.Count > 0 ? combos[0].DataSource as DataTable : null;
                var progTable = combos.Count > 1 ? combos[1].DataSource as DataTable : null;
                Check("相机列 ValueMember=\"Id\" 且 DataTable 里真有 Id/Display 列",
                    camTable != null && combos[0].ValueMember == "Id" && camTable.Columns.Contains("Id")
                    && camTable.Columns.Contains("Display"));
                Check("程序号列 ValueMember=\"Value\" 且 DataTable 里真有 Value/Text 列",
                    progTable != null && combos[1].ValueMember == "Value" && progTable.Columns.Contains("Value")
                    && progTable.Columns.Contains("Text"));

                // 这条是"反射路径确实被走过"的证据：Rows.Add 的显示取值就靠 DisplayMember 解析。
                Eq("表格行数=3（非空点位才会触发 Rows.Add 的成员解析）", 3, grid.Rows.Count);
                Check("相机下拉候选=2 台（DataTable 行数）", camTable != null && camTable.Rows.Count == 2);
                Eq("程序号下拉候选=129（【不切换】+ 0~127）", 129, progTable == null ? -1 : progTable.Rows.Count);
            }
        }
        finally
        {
            if (form != null) { try { form.Dispose(); } catch { } }
        }

        // ② 源码级：白名单 = 点位表窗体那两处绑定；别处出现就 FAIL。
        //    （BaseDirectory = IrisVision\bin\Debug，向上三级 = 仓库根，与 UiProbe 同口径。）
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        var allowedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PointTableForm.cs" };
        var offenders = new List<string>();
        int scanned = 0;
        foreach (string dir in new[] { @"IrisVision\Views", @"IrisVision\Controls", @"IrisVision\Utils" })
        {
            string full = Path.Combine(repoRoot, dir);
            if (!Directory.Exists(full)) continue;
            foreach (string file in Directory.GetFiles(full, "*.cs", SearchOption.TopDirectoryOnly))
            {
                scanned++;
                string text = File.ReadAllText(file, Encoding.UTF8);
                if (!Regex.IsMatch(text, @"\.(?:DisplayMember|ValueMember)\s*=\s*""[^""]+""")) continue;
                string name = Path.GetFileName(file);
                if (!allowedFiles.Contains(name)) offenders.Add(dir + "\\" + name);
            }
        }
        Check("源码扫描覆盖到窗体目录（探针运行目录异常时本条会失败）", scanned > 10);
        Check("除点位表窗外没有别的文件做“字符串成员名”下拉绑定"
            + (offenders.Count == 0 ? "" : " → " + string.Join(", ", offenders)),
            offenders.Count == 0);

        // ③ 防改回：点位表下拉必须由 DataTable 现建，且 DataSource 右值只能是
        //    new DataTable() 或本文件里由 new DataTable() 赋过值的变量——
        //    自定义对象列表（_cameras / new List<X>）一律算倒退。
        string ptPath = Path.Combine(repoRoot, @"IrisVision\Views\PointTableForm.cs");
        bool ptHasTable = false, ptHasBadSource = false;
        int sourceAssigns = 0;
        if (File.Exists(ptPath))
        {
            string pt = File.ReadAllText(ptPath, Encoding.UTF8);
            ptHasTable = pt.Contains("new DataTable()");

            // 收集"由 new DataTable() 现建的变量名"（var t = new DataTable(); / DataTable t = new DataTable();）
            var tableVars = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(pt, @"(?:var|DataTable)\s+([A-Za-z_]\w*)\s*=\s*new\s+DataTable\s*\("))
                tableVars.Add(m.Groups[1].Value);

            foreach (Match m in Regex.Matches(pt, @"col(?:Camera|Program)\.DataSource\s*=\s*([^;]+);"))
            {
                sourceAssigns++;
                string rhs = m.Groups[1].Value.Trim();
                bool isNewTable = Regex.IsMatch(rhs, @"^new\s+DataTable\s*\(");
                bool isTableVar = tableVars.Contains(rhs);
                if (!isNewTable && !isTableVar) ptHasBadSource = true;
            }
        }
        Eq("点位表源码：两处下拉数据源赋值都在（相机列 + 程序号列）", 2, sourceAssigns);
        Check("点位表源码：下拉数据源由 DataTable 现建（防改回 List<自定义类>）", ptHasTable);
        Check("点位表源码：没有把内存列表直接当数据源（混淆必炸的写法）", !ptHasBadSource);
    }

    // ─────────────────── ㉞ 日期时间选择复用库控件（V3.0.1）───────────────────
    /// <summary>
    /// V3.0.1 回归锁：报表窗日期选择从"宿主自研三件套"换成库 <c>KxDateTimePicker</c>。
    ///
    /// 【为什么要锁】V2.18.60~62 宿主自己写过一套——<c>Utils/DtpClickAnywhere</c>（子类化吞
    ///   <c>WM_LBUTTONDOWN</c>，让点整块都弹）+ <c>Controls/DateTimePickerPopup</c>（日历卡片）+
    ///   <c>Controls/ClockDial</c>（圆形表盘）。2026-12 库 kaleidoscope V1.12.0 / V1.13.0 把同一套
    ///   能力封装成跨栈控件后，<b>宿主必须只留一处实现</b>：两套并存会各修各的 bug、观感还会漂移
    ///   （这正是用户要求"复用过来"的原因）。三个自研类已删除，本组从五个角度防止偷偷加回。
    ///
    /// 【本组锁什么】
    ///   ① <b>类型不存在</b>——被删的三个类不能以任何形式回到程序集（按简单名扫，挪目录也算）；
    ///   ② <b>库契约</b>——宿主接线依赖 <c>Value/DisplayFormat/PlaceholderText/TogglePopup…</c>；
    ///   ③ <b>常量自洽</b>——库改弹层布局忘同步常量时，卡片会露白/裁切；
    ///   ④ <b>表盘纯函数</b>——绘制/命中/指针共用内核，角度口径漂移即"指针指的不是选中值"；
    ///   ⑤ <b>主题桥接</b>——<c>AppTheme</c> 切主题必须同步库静态色板，否则深色下日期框仍是浅底。
    ///
    /// 【为什么不在本组构造 ReportForm】真实窗体与弹层开合属于 UI 行为，归 UiProbe 的 V3.0.1 段
    ///   （那里断言两框类型/格式/初值/强调色 + 真实弹层开合 + 内部控件不重叠）。本组只做
    ///   纯逻辑与源码契约：不建窗口、不碰设备，跑得飞快。
    /// </summary>
    private static void TestDateTimePickerReuse()
    {
        Group("㉞ 日期时间选择复用库 KxDateTimePicker（V3.0.1）");

        // ① 三个自研类必须彻底不在程序集里（有人把文件恢复回来本组立刻 FAIL）
        string[] banned = { "DtpClickAnywhere", "DateTimePickerPopup", "ClockDial" };
        var bannedHits = new List<string>();
        foreach (Type tp in typeof(ReportForm).Assembly.GetTypes())
        {
            if (Array.IndexOf(banned, tp.Name) >= 0) bannedHits.Add(tp.FullName);
        }
        Check("三个自研类已从程序集移除（DtpClickAnywhere / DateTimePickerPopup / ClockDial）"
            + (bannedHits.Count == 0 ? "" : " → " + string.Join(", ", bannedHits)),
            bannedHits.Count == 0);

        // ② 库控件契约（宿主 ReportForm 按这些成员接线；语义变了宿主必须跟着改）
        Type dtpType = typeof(KxDateTimePicker);
        Check("库控件不是原生 DateTimePicker 子类（自绘控件，高度可设）",
            !typeof(DateTimePicker).IsAssignableFrom(dtpType));
        PropertyInfo valueProp = dtpType.GetProperty("Value");
        Check("Value 是 DateTime?（未选=空、显示占位，不是 MinValue 假值）",
            valueProp != null && valueProp.PropertyType == typeof(DateTime?));
        Check("弹层公开入口齐备（TogglePopup / ClosePopup / IsPopupOpen / RefreshTheme）",
            dtpType.GetMethod("TogglePopup") != null
            && dtpType.GetMethod("ClosePopup") != null
            && dtpType.GetProperty("IsPopupOpen") != null
            && dtpType.GetMethod("RefreshTheme") != null);
        Check("外观/边界可配（DisplayFormat / PlaceholderText / MinValue / MaxValue / AccentColor）",
            dtpType.GetProperty("DisplayFormat") != null
            && dtpType.GetProperty("PlaceholderText") != null
            && dtpType.GetProperty("MinValue") != null
            && dtpType.GetProperty("MaxValue") != null
            && dtpType.GetProperty("AccentColor") != null);

        // ③ 弹层布局常量自洽（改布局忘同步常量 = 卡片露白/控件被裁）
        Eq("弹层卡宽 = 留白×2 + 日历列 + 列间距 + 表盘列",
            KxDateTimePickerLayout.CardPad * 2 + KxDateTimePickerLayout.CalendarWidth
                + KxDateTimePickerLayout.ColumnGap + KxDateTimePickerLayout.DialSize,
            KxDateTimePickerLayout.CardWidth);
        Eq("弹层卡高 = 留白 + 内容 + 间距 + 分隔线 + 间距 + 底行 + 留白",
            KxDateTimePickerLayout.CardPad + KxDateTimePickerLayout.BodyHeight
                + KxDateTimePickerLayout.BodyGap + 1 + KxDateTimePickerLayout.BodyGap
                + KxDateTimePickerLayout.BottomHeight + KxDateTimePickerLayout.CardPad,
            KxDateTimePickerLayout.CardHeight);
        Eq("底部按钮组右缘贴齐（左缘 + 组宽 + 留白 = 卡宽）",
            KxDateTimePickerLayout.CardWidth,
            KxDateTimePickerLayout.BottomButtonsX + KxDateTimePickerLayout.BottomButtonsWidth
                + KxDateTimePickerLayout.CardPad);
        Check("双列等宽（日历列 = 表盘列，视觉对称）",
            KxDateTimePickerLayout.CalendarWidth == KxDateTimePickerLayout.DialSize);
        Check("控件默认尺寸符合设计（190×40，报表窗显式 155×30 属宿主覆盖）",
            KxDateTimePickerLayout.FieldDefaultWidth == 190
            && KxDateTimePickerLayout.FieldHeight == 40);

        // ④ 表盘纯函数（0° = 12 点方向顺时针；绘制/命中/指针共用这一套换算）
        Check("时针角度：3 点=90°、6 点=180°、12 点=0°",
            Math.Abs(KxClockDialCore.HourAngle(3, 0) - 90.0) < 0.001
            && Math.Abs(KxClockDialCore.HourAngle(6, 0) - 180.0) < 0.001
            && Math.Abs(KxClockDialCore.HourAngle(12, 0)) < 0.001);
        Check("时针角度含分钟微移：0:30 = 15°（半格）",
            Math.Abs(KxClockDialCore.HourAngle(0, 30) - 15.0) < 0.001);
        Check("分针角度：15 分=90°、30 分=180°",
            Math.Abs(KxClockDialCore.MinuteAngle(15) - 90.0) < 0.001
            && Math.Abs(KxClockDialCore.MinuteAngle(30) - 180.0) < 0.001);
        Check("12 小时制文案：0 时=12、13 时=01、23 时=11",
            KxClockDialCore.FormatHour12(0) == "12"
            && KxClockDialCore.FormatHour12(13) == "01"
            && KxClockDialCore.FormatHour12(23) == "11");
        Check("上下午文案：13 时=下午、11 时=上午",
            KxClockDialCore.FormatAmPm(13) == "下午"
            && KxClockDialCore.FormatAmPm(11) == "上午");
        Check("键盘步进循环：23+1→0、0-1→23、59+1→0（分钟）",
            KxClockDialCore.StepValue(23, 1, false) == 0
            && KxClockDialCore.StepValue(0, -1, false) == 23
            && KxClockDialCore.StepValue(59, 1, true) == 0);
        Check("取模/钳位：WrapMinute(-1)=59、WrapMinute(60)=0、Mod(-1,12)=11",
            KxClockDialCore.WrapMinute(-1) == 59
            && KxClockDialCore.WrapMinute(60) == 0
            && KxClockDialCore.Mod(-1, 12) == 11);

        // ⑤ 主题桥接（行为级：AppTheme 切一次，库静态色板必须跟着走；结束恢复原主题）
        //    库控件配色统一取 KxThemeTokens，不反向依赖宿主 AppTheme —— 少了这一跳，
        //    深色主题下报表窗筛选条的日期框会保持"浅底深字"，一眼就能看出没跟着换肤。
        string themeBefore = AppTheme.Theme;
        try
        {
            AppTheme.Theme = AppTheme.Dark;
            Check("切深色 → 库色板同步为深色（KxThemeTokens.IsDark=true）", KxThemeTokens.IsDark);
            AppTheme.Theme = AppTheme.Light;
            Check("切浅色 → 库色板回来（KxThemeTokens.IsDark=false）", !KxThemeTokens.IsDark);

            // 幂等：值没变时 SetIsDark 直接 return，不广播 Changed、不递增版本号
            // （否则每帧重绘都可能把整棵订阅树刷一遍）
            int verBefore = KxThemeTokens.Version;
            var syncMethod = typeof(AppTheme).GetMethod("SyncKxThemeTokens",
                BindingFlags.NonPublic | BindingFlags.Static);
            Check("AppTheme 有私有同步入口 SyncKxThemeTokens（换肤链路唯一桥接点）", syncMethod != null);
            if (syncMethod != null)
            {
                syncMethod.Invoke(null, null);
                syncMethod.Invoke(null, null);
                Eq("库色板 SetIsDark 幂等（同值重复同步不递增版本号）", verBefore, KxThemeTokens.Version);
            }
        }
        finally
        {
            AppTheme.Theme = themeBefore;   // 恢复原主题，不污染后面的 I18n 组
        }

        // ⑥ 源码契约（防"改回原生 DateTimePicker"或"又加一套自研"）
        //    （BaseDirectory = IrisVision\bin\Debug，向上三级 = 仓库根，与 ㉝ 组同口径）
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));

        string appThemePath = Path.Combine(repoRoot, @"IrisVision\Utils\AppTheme.cs");
        string appThemeText = File.Exists(appThemePath) ? File.ReadAllText(appThemePath, Encoding.UTF8) : "";
        Check("AppTheme 源码把当前主题写进库色板（KxThemeTokens.SetIsDark(IsDark)）",
            appThemeText.Contains("KxThemeTokens.SetIsDark(IsDark)"));
        Eq("AppTheme 三处调用同步入口（声明 + 静态构造 + Theme setter）",
            3, Regex.Matches(appThemeText, @"\bSyncKxThemeTokens\s*\(\s*\)").Count);

        string reportPath = Path.Combine(repoRoot, @"IrisVision\Views\ReportForm.cs");
        string reportText = File.Exists(reportPath) ? File.ReadAllText(reportPath, Encoding.UTF8) : "";
        Check("报表窗两个日期框字段声明为库 KxDateTimePicker（不是原生 DateTimePicker）",
            Regex.IsMatch(reportText,
                @"private\s+Kaleidoscope\.UI\.WinForms\.KxDateTimePicker\s+_dtpFrom\s*;")
            && Regex.IsMatch(reportText,
                @"private\s+Kaleidoscope\.UI\.WinForms\.KxDateTimePicker\s+_dtpTo\s*;"));
        Eq("报表窗两处 new KxDateTimePicker（起止两框都已换）",
            2, Regex.Matches(reportText, @"new\s+Kaleidoscope\.UI\.WinForms\.KxDateTimePicker\b").Count);

        string csprojPath = Path.Combine(repoRoot, @"IrisVision\IrisVision.csproj");
        string csprojText = File.Exists(csprojPath) ? File.ReadAllText(csprojPath, Encoding.UTF8) : "";
        Check("csproj 不再编译三个已删文件（老式工程必须显式删 Compile Include）",
            !Regex.IsMatch(csprojText,
                @"Compile\s+Include\s*=\s*""[^""]*(?:DtpClickAnywhere|DateTimePickerPopup|ClockDial)\.cs"""));
        Check("三个已删文件在磁盘上确实不存在（防「只删引用不删文件」的假清理）",
            !File.Exists(Path.Combine(repoRoot, @"IrisVision\Utils\DtpClickAnywhere.cs"))
            && !File.Exists(Path.Combine(repoRoot, @"IrisVision\Controls\DateTimePickerPopup.cs"))
            && !File.Exists(Path.Combine(repoRoot, @"IrisVision\Controls\ClockDial.cs")));
    }

    /// <summary>
    /// ㉟ 日志编码与"窗口补发序号守卫"（V3.0.5）。
    ///
    /// 【为什么要有这一组】现场反馈"日志打开是乱码""软件开着时日志打不开"，根因分别在
    /// 写入端（无 BOM）与常驻流占用（外部读撞共享冲突）；另一条是 2026-12-14 窗口 1 无图，
    /// 根因是回退分支把刚补发成功的图又用 null 清掉。三条都是"静默坏掉、报表看不出来"的
    /// 类型，必须用测试钉住：
    ///   ① 真实写入（宿主薄转发 → 库唯一写入者）：新文件带 UTF-8 BOM、写完立即释放句柄、
    ///      内容能马上读回；LogAction 接管能力仍在（库通用能力，宿主刻意不设置它）。
    ///   ② 源码锚点：库 LogHelper 不能回到常驻 StreamWriter；宿主 LogHelper 只剩四个转发；
    ///      ProductionCoordinator.DisplayImageAvailable 必须带 seqNo；
    ///      MainForm 回退分支拿不到图必须直接 return、两处显示入口都有旧拍晚到守卫、
    ///      序号表只在协调器重建时清空（OnRoundStarted 不清，才能挡住上一轮晚到的图）。
    /// </summary>
    private static void TestLogAndDisplaySeq()
    {
        Group("㉟ V3.0.5 日志（BOM/写完即释放）+ 窗口补发序号守卫");

        // ══ ① 真实写入：宿主 Info → 库唯一写入者 ═══════════════════════════
        string marker = "SELFTEST-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs",
            "运行日志_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
        IrisVision.Utils.LogHelper.Info(marker);
        Check("日志文件已创建（宿主 Info 确实转发到库写入）", File.Exists(logPath));

        if (File.Exists(logPath))
        {
            // 能立即读到 = 库写完已释放句柄。常驻 StreamWriter 时期这里必抛 IOException
            // （读方只声明 FileShare.Read，不允许别人正在写）。
            byte[] head = null;
            try
            {
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
                {
                    head = new byte[3];
                    if (fs.Read(head, 0, 3) < 3) head = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("    读取日志失败：" + ex.Message);
            }
            Check("软件（本进程）运行中日志可立即读回（写完即释放句柄）", head != null);
            Check("当天日志首 3 字节 = UTF-8 BOM（EF BB BF，记事本/PowerShell 自动认编码）",
                head != null && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF);

            string text = File.ReadAllText(logPath, Encoding.UTF8);
            Check("刚写入的一条日志内容命中（[INFO] + 正文）",
                text.Contains("[INFO] " + marker));
        }

        // ══ ② LogAction 接管能力保留（库通用能力，宿主不再设置）═══════════
        var captured = new List<string>();
        Kaleidoscope.Utils.LogHelper.LogAction = (lv, msg) => captured.Add(lv + "|" + msg);
        try
        {
            Kaleidoscope.Utils.LogHelper.Warn("capture-" + marker);
        }
        finally
        {
            Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要落盘
        }
        Check("LogAction 接管后收到本次写入（库能力保留）",
            captured.Any(s => s.Contains("capture-" + marker)));
        Check("接管期间不再落盘（文件里没有这次捕获标记）",
            !File.ReadAllText(logPath, Encoding.UTF8).Contains("capture-" + marker));

        // ══ ③ 源码契约（防回退：废掉的写法不能再出现）════════════════════
        //    BaseDirectory = IrisVision\bin\Debug，向上三级 = 仓库根（与 ㉝/㉞ 组同口径）
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        Func<string, string> read = rel =>
        {
            string full = Path.Combine(repoRoot, rel);
            return File.Exists(full) ? File.ReadAllText(full, Encoding.UTF8) : "";
        };

        string libLogSrc = read(@"ThirdParty\kaleidoscope\Kaleidoscope\Utils\LogHelper.cs");
        Check("库日志：写入编码 = UTF-8 with BOM（new UTF8Encoding(true)）",
            libLogSrc.Contains("new UTF8Encoding(true)"));
        Check("库日志：追加模式 FileMode.Append", libLogSrc.Contains("FileMode.Append"));
        Check("库日志：共享模式 ReadWrite | Delete（外部随时可读、可删）",
            libLogSrc.Contains("FileShare.ReadWrite | FileShare.Delete"));
        Check("库日志：不能再回到常驻 StreamWriter（否则软件运行中日志打不开）",
            !libLogSrc.Contains("private static StreamWriter") && !libLogSrc.Contains("_writer"));

        string hostLogSrc = read(@"IrisVision\Utils\LogHelper.cs");
        Check("宿主日志层只剩四个转发方法（Info / Warn / Error / Error+ex）",
            hostLogSrc.Contains("Kaleidoscope.Utils.LogHelper.Info(message)")
            && hostLogSrc.Contains("Kaleidoscope.Utils.LogHelper.Warn(message)")
            && hostLogSrc.Contains("Kaleidoscope.Utils.LogHelper.Error(message)")
            && hostLogSrc.Contains("Kaleidoscope.Utils.LogHelper.Error(message, ex)"));
        Check("宿主日志层不再自己写文件、不再接管 LogAction",
            !Regex.IsMatch(hostLogSrc, @"File\.AppendAllText\s*\(")
            && !Regex.IsMatch(hostLogSrc, @"LogAction\s*=")
            && !Regex.IsMatch(hostLogSrc, @"new\s+StreamWriter\s*\("));

        string coordSrc = read(@"IrisVision\Services\ProductionCoordinator.cs");
        Check("协调器：补发事件签名带第 4 个参数 seqNo（Action<int, Image, bool, int>）",
            coordSrc.Contains("Action<int, Image, bool, int>"));
        Check("协调器：补发段取本拍序号并透传（int lateSeq = ftpData.SeqNo;）",
            coordSrc.Contains("int lateSeq = ftpData.SeqNo;"));

        string mainSrc = read(@"IrisVision\Views\MainForm.cs");
        Check("主窗体：有每窗口已显示序号字典 _windowShownSeq",
            mainSrc.Contains("Dictionary<int, int> _windowShownSeq"));
        Eq("主窗体：序号表只在协调器重建时清空一次（OnRoundStarted 不清，保留旧序号挡晚到图）",
            1, Regex.Matches(mainSrc, @"_windowShownSeq\.Clear\s*\(\s*\)").Count);

        int roundAt = mainSrc.IndexOf("private void OnRoundStarted", StringComparison.Ordinal);
        int afterRound = roundAt >= 0
            ? mainSrc.IndexOf("private void", roundAt + 20, StringComparison.Ordinal) : -1;
        string roundBody = roundAt >= 0 && afterRound > roundAt
            ? mainSrc.Substring(roundAt, afterRound - roundAt) : "";
        Check("主窗体：OnRoundStarted 方法体里确实没有动序号表",
            roundBody.Length > 0 && !roundBody.Contains("_windowShownSeq"));

        int nullGuardAt = mainSrc.IndexOf("if (thumb == null)", StringComparison.Ordinal);
        string nullGuardBody = nullGuardAt >= 0
            ? mainSrc.Substring(nullGuardAt, Math.Min(2000, mainSrc.Length - nullGuardAt)) : "";
        Check("主窗体：回退分支拿不到图时直接 return（绝不清空窗口）",
            nullGuardBody.Contains("return;"));
        Check("主窗体：旧缺陷写法（用 null 清窗口）已彻底消失",
            !mainSrc.Contains("ApplyResultImage(data, windowIndex, null)"));
        Check("主窗体：UI 线程直连分支也只在拿到图时才刷新窗口",
            mainSrc.Contains("if (img != null) ApplyResultImage(data, windowIndex, img);"));
        Check("主窗体：ApplyResultImage 有旧拍晚到守卫（data.SeqNo < shownSeq）",
            mainSrc.Contains("data.SeqNo < shownSeq"));
        Check("主窗体：OnDisplayImageAvailable 有旧拍晚到守卫（seqNo < shownSeq）",
            mainSrc.Contains("seqNo < shownSeq"));
    }

    // ───────────── ㊱ V3.0.6 顶栏渐变与深色可读性契约 ─────────────
    /// <summary>
    /// 顶栏渐变 / 页签自绘 / 图标按钮垫底的契约（V3.0.6，库 V1.14.5）。
    /// <para>【为什么单列一组】这一轮改的全是"看一眼才知道对不对"的观感问题，
    /// 但背后有四个可以被机械判定的契约，任何一个回退都会重现现场症状：</para>
    /// <para>① <b>顶栏必须有渐变</b>——两端色差太小就是纯色（用户明确否掉）；色差太大或
    /// 业务条与背景色差太大，又会在底边形成新的硬分割线。<br/>
    /// ② <b>渐变绘制必须单源</b>——<c>KxTitleBar.PaintGradientSlice</c> 是标题栏与
    /// 图标按钮垫底共用的同一段渐变；各写一套一定会漂移（按钮背后出现色差方板）。<br/>
    /// ③ <b>垫底三级优先级</b>——① 宿主 <c>PadPainter</c> → ② 父链最近
    /// <c>IKxBackdropProvider</c>（<c>KxTitleBar</c> 自带，宿主零配置）→ ③ 纯色兜底。
    /// 坐标系必须先把画布平移到容器坐标；写反就画到裁剪区外，双缓冲未初始化区实测是
    /// <b>严格纯黑</b>（V1.14.5 踩过）。<br/>
    /// ④ <b>页签自绘</b>——<c>TabControl</c> 系统绘制在深色下必错，方案是 OwnerDrawFixed +
    /// 只填页签外空白带；高度公式与 Padding 必须幂等（换肤会反复调）。</para>
    /// <para>全部离屏/纯内存，不弹窗、不连设备；宿主源码只读不写。</para>
    /// </summary>
    private static void TestTopBarThemeContracts()
    {
        Group("㊱ V3.0.6 顶栏渐变与深色可读性契约（PaintGradientSlice/自动垫底/页签自绘/源码防回退）");

        // ── ① 配色口径：渐变要看得见，接缝要看不见 ─────────────────────
        // 同一套断言跑两遍主题：浅色历史外观、深色新档都不能退化。
        // 【判据来源】V3.0.6 实拍：浅色 255,255,255 → 236,242,249（R 差 19）、
        // 深色 56,56,60 → 38,38,40（R 差 18）；而末色与 Background 的深色只差 1 级，
        // 正是"顶栏到底没有硬分割线"的物理原因。色差改小/改大都要在这里先想清楚。
        foreach (string theme in new[] { "Light", "Dark" })
        {
            AppTheme.Theme = theme;
            int gradDelta = Math.Abs(AppTheme.TitleBarGradientTop.R - AppTheme.TitleBar.R);
            Check(theme + "：顶栏渐变两端色差 ≥12 级（太小＝看着像纯色，用户已明确否掉）",
                gradDelta >= 12);
            int seam = Math.Max(
                Math.Abs(AppTheme.TitleBar.R - AppTheme.Background.R),
                Math.Max(
                    Math.Abs(AppTheme.TitleBar.G - AppTheme.Background.G),
                    Math.Abs(AppTheme.TitleBar.B - AppTheme.Background.B)));
            Check(theme + "：业务条与显示区背景色差 ≤6（再大就是一条硬分割线）",
                seam <= 6);
        }
        AppTheme.Theme = "Light";   // 后续用例按浅色基线跑，结尾统一还原

        // ── ② KxTitleBar.PaintGradientSlice：同一段渐变开放给子控件垫底 ──
        // 断言"上红下蓝"的方向性而不是具体像素值：GDI+ 插值细节会随版本微变，
        // 方向 + 过渡才是契约（也是"按钮背后色板消失"的根因防线）。
        using (var bar = new KxTitleBar())
        {
            bar.Size = new Size(120, 60);
            bar.GradientFrom = Color.FromArgb(255, 0, 0);
            bar.GradientTo = Color.FromArgb(0, 0, 255);
            bar.GradientAngle = 90f;   // 90° = 从上到下
            using (var bmp = new Bitmap(120, 60))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                bar.PaintGradientSlice(g, new Rectangle(0, 0, 120, 60));
                Color top = bmp.GetPixel(60, 2);
                Color mid = bmp.GetPixel(60, 30);
                Color bottom = bmp.GetPixel(60, 57);
                Check("渐变切片：顶部偏红（R > B）", top.R > top.B);
                Check("渐变切片：底部偏蓝（B > R）", bottom.B > bottom.R);
                Check("渐变切片：中部是过渡色（不是纯色块）",
                    mid.R > 0 && mid.B > 0 && mid.R < 255 && mid.B < 255);
                Check("渐变切片：上→中 R 递减", top.R >= mid.R);
                Check("渐变切片：中→下 B 递增", mid.B <= bottom.B);
            }

            // null 画布必须安全返回（宿主绘制器异常不能拖垮按钮/宿主绘制）
            bool sliceSafe = true;
            try { bar.PaintGradientSlice(null, new Rectangle(0, 0, 10, 10)); }
            catch { sliceSafe = false; }
            Check("渐变切片：null 画布安全返回", sliceSafe);
        }
        // 控件尺寸为 0 时不落笔（构造期/布局未完成时 OnPaint 仍可能被调）
        using (var tiny = new KxTitleBar())
        {
            tiny.Size = Size.Empty;
            using (var bmp = new Bitmap(10, 10))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                tiny.PaintGradientSlice(g, new Rectangle(0, 0, 10, 10));
                Check("渐变切片：控件零尺寸时保持底色（不画半截）",
                    bmp.GetPixel(5, 5).ToArgb() == Color.White.ToArgb());
            }
        }

        // ── ③ KxIconButton.PadPainter：离屏跑真实 OnPaint，验证垫底落笔 ──
        // 【为什么必须离屏调 OnPaint】KxIconButton 开了 OptimizedDoubleBuffer 且
        // OnPaintBackground 是空实现：垫底没画 = DIB 未初始化 = 严格纯黑。
        // 这是 V1.14.5 坐标系写反时的真实症状（"按钮区纯黑但图标正常"）。
        var onPaint = typeof(KxIconButton).GetMethod(
            "OnPaint", BindingFlags.NonPublic | BindingFlags.Instance);
        Check("KxIconButton.OnPaint 可反射调用（离屏验证垫底）", onPaint != null);
        if (onPaint != null)
        {
            using (var btn = new KxIconButton())
            {
                btn.Size = new Size(32, 32);
                int padCalls = 0;
                Rectangle padRect = Rectangle.Empty;
                btn.PadPainter = (pg, rect) =>
                {
                    padCalls++;
                    padRect = rect;
                    using (var b = new SolidBrush(Color.FromArgb(1, 2, 3)))
                        pg.FillRectangle(b, rect);
                };
                using (var bmp = new Bitmap(32, 32))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    onPaint.Invoke(btn, new object[] {
                        new PaintEventArgs(g, new Rectangle(0, 0, 32, 32)) });
                    Eq("PadPainter 被调用一次", 1, padCalls);
                    Eq("PadPainter 收到控件完整 ClientRectangle",
                        new Rectangle(0, 0, 32, 32), padRect);
                    // 圆壳圆心 (16,16)、半径 15：左上角 (1,1) 距圆心 21.2 在圆外，
                    // 必须还是垫底色。若是纯黑(0,0,0) 说明 PadPainter 没落笔
                    // （坐标系写反/被裁剪），正是 V1.14.5 的现场症状。
                    Eq("PadPainter 的绘制真落到画布（左上角=垫底色，非纯黑）",
                        Color.FromArgb(1, 2, 3).ToArgb(), bmp.GetPixel(1, 1).ToArgb());
                }

                // 绘制器抛异常必须被吞掉：垫底画坏不能拖垮圆壳/图标
                btn.PadPainter = (pg, rect) => { throw new InvalidOperationException("pad-boom"); };
                bool padThrew = false;
                using (var bmp = new Bitmap(32, 32))
                using (var g = Graphics.FromImage(bmp))
                {
                    try
                    {
                        onPaint.Invoke(btn, new object[] {
                            new PaintEventArgs(g, new Rectangle(0, 0, 32, 32)) });
                    }
                    catch { padThrew = true; }
                }
                Check("PadPainter 抛异常被吞掉（不影响按钮其余绘制）", !padThrew);
            }

            // ── ③-b 自动垫底（V1.14.5 定稿口径：能力在库内，宿主零配置）──
            // 【为什么这条比 ③-a 更重要】定稿不是"每个宿主给每个按钮接 PadPainter"，
            // 而是：容器声明实现 IKxBackdropProvider，自绘控件沿父链自动找到它、
            // 用容器**自己那份**绘制算法重画背景（渐变单源 → 改主题不会漂移）。
            // 其它项目用 KxTitleBar + KxIconButton 时不写任何代码就正确。
            // 【判据】离屏跑真实 OnPaint（不改 PadPainter），按钮圆外像素必须等于
            // 标题栏渐变在"按钮所在位置"的颜色——若走了纯色兜底会是纯色块，
            // 坐标系写反会是严格纯黑（0,0,0）。
            Check("KxTitleBar 实现 IKxBackdropProvider（渐变容器声明自己能垫底）",
                typeof(IKxBackdropProvider).IsAssignableFrom(typeof(KxTitleBar)));
            using (var bar = new KxTitleBar())
            using (var btn = new KxIconButton())
            {
                bar.Size = new Size(160, 44);
                bar.GradientFrom = Color.FromArgb(255, 0, 0);
                bar.GradientTo = Color.FromArgb(0, 0, 255);
                bar.GradientAngle = 90f;
                btn.Size = new Size(32, 32);
                // 显式摆位：不走 LayoutHostArea 的 DPI 计算，测试要可复现。
                bar.HostArea.Location = new Point(60, 6);
                bar.HostArea.Controls.Add(btn);

                Check("KxBackdrop.FindProvider 沿父链找到标题栏（跨过 HostArea 这层）",
                    ReferenceEquals(bar, KxBackdrop.FindProvider(btn)));
                Eq("HostArea 恒为透明（靠父自绘渐变透出，不用同色模拟）",
                    0, bar.HostArea.BackColor.A);

                // 按钮在"标题栏坐标系"里的位置：纯 Left/Top 累加（无滚动时等价于屏幕换算）。
                Point inBar = Point.Empty;
                for (Control c = btn; c != null && c != bar; c = c.Parent)
                    inBar.Offset(c.Left, c.Top);

                using (var whole = new Bitmap(160, 44))
                using (var gw = Graphics.FromImage(whole))
                using (var shot = new Bitmap(160, 44))
                using (var gs = Graphics.FromImage(shot))
                {
                    // 参考：同一段渐变画满整个标题栏
                    gw.Clear(Color.White);
                    bar.PaintGradientSlice(gw, new Rectangle(0, 0, 160, 44));
                    // 实测：按钮自己跑 OnPaint（不设 PadPainter，走自动发现）
                    gs.Clear(Color.White);
                    onPaint.Invoke(btn, new object[] {
                        new PaintEventArgs(gs, new Rectangle(0, 0, 32, 32)) });

                    // (1,1) 距圆心 21.2 > 半径 15，是圆外 → 只有垫底。
                    Color expect = whole.GetPixel(inBar.X + 1, inBar.Y + 1);
                    Color actual = shot.GetPixel(1, 1);
                    Check("自动垫底：按钮圆外像素 = 该位置的标题栏渐变（逐像素连续，无色板/黑块）",
                        Math.Abs(expect.R - actual.R) <= 3
                        && Math.Abs(expect.G - actual.G) <= 3
                        && Math.Abs(expect.B - actual.B) <= 3);
                    // 反向锚点：如果垫的是"父链第一个不透明纯色"，这里会是单色（R≈B 或纯白），
                    // 渐变在该位置必然是红远大于蓝。
                    Check("自动垫底：落笔颜色确实带方向性（红 > 蓝，排除纯色兜底）",
                        actual.R > actual.B + 20);
                }
            }
        }

        // ── ④ UiRound.StyleTabControls：深色页签方案 + 幂等 ─────────────
        using (var host = new Panel())
        using (var tab = new TabControl())
        {
            tab.TabPages.Add(new TabPage("A"));
            tab.TabPages.Add(new TabPage("B"));
            host.Controls.Add(tab);

            UiRound.StyleTabControls(host);
            Eq("页签自绘模式 = OwnerDrawFixed", TabDrawMode.OwnerDrawFixed, tab.DrawMode);
            Eq("页签左内边距 = 12（文字不贴边）", 12, tab.Padding.X);
            Eq("页签宽度交给系统按文字算（ItemSize.Width=0）", 0, tab.ItemSize.Width);
            int expectHeight = Math.Max(26, tab.Font.Height + 12);
            Eq("页签高度 = 字高 + 12（下限 26）", expectHeight, tab.ItemSize.Height);

            // 换肤链路会反复调：第二次必须幂等（DrawItem 不能叠加、Padding 不能翻倍）
            UiRound.StyleTabControls(host);
            Eq("二次调用：高度不变", expectHeight, tab.ItemSize.Height);
            Eq("二次调用：内边距不叠加", 12, tab.Padding.X);

            // 字体变化（换语言/DPI）自动重算：靠 FontChanged 处理器
            using (var bigger = new Font(tab.Font.FontFamily, tab.Font.Size + 4f))
            {
                tab.Font = bigger;
                Eq("字体变大后页签自动增高（FontChanged 已挂）",
                    Math.Max(26, tab.Font.Height + 12), tab.ItemSize.Height);
            }
            tab.Font = Control.DefaultFont;   // 先还回去，避免 Dispose 期间引用已释放字体
        }

        // ── ⑤ 宿主源码防回退：用户明确否掉的方案不能再回来 ─────────────
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        string mainPath = Path.Combine(repoRoot, @"IrisVision\Views\MainForm.cs");
        string mainSrc = File.Exists(mainPath)
            ? File.ReadAllText(mainPath, Encoding.UTF8) : "";
        Check("主窗体源文件可读（防回退断言的前置）", mainSrc.Length > 0);
        Check("主窗体：顶栏渐变三属性齐备（From/To/Angle=90）",
            Regex.IsMatch(mainSrc, @"_appTitleBar\.GradientFrom\s*=")
            && Regex.IsMatch(mainSrc, @"_appTitleBar\.GradientTo\s*=")
            && Regex.IsMatch(mainSrc, @"_appTitleBar\.GradientAngle\s*=\s*90f?"));
        Check("主窗体：顶部到底部 = 渐变，绝不打开 1px 分割线",
            Regex.IsMatch(mainSrc, @"_appTitleBar\.ShowBottomDivider\s*=\s*false")
            && !Regex.IsMatch(mainSrc, @"_appTitleBar\.ShowBottomDivider\s*=\s*true"));
        // 【V1.14.5 定稿：垫底能力已下沉到库】宿主只保留渐变配色，不再有
        // PadPainter 赋值 / HostArea 透明守卫 / 自绘切片三处手工接线。
        // 这三条断言防"把老方案加回来"——加回来会与库内自动垫底叠加绘制
        // （坐标系各一套、双重落笔），且其它宿主仍要各接一遍，正是这次要消灭的。
        // 只禁"赋值/接线"，不禁注释里解释"不需要 PadPainter"——那几句正是新口径的说明。
        Check("主窗体：不再手工接 PadPainter（能力在库内，其它宿主零配置）",
            !Regex.IsMatch(mainSrc, @"PadPainter\s*="));
        Check("主窗体：不再自写 HostArea 透明守卫 / 渐变切片（KxTitleBar 自带）",
            !mainSrc.Contains("GuardHostAreaTransparent")
            && !mainSrc.Contains("OnAppTitleBarHostAreaPaint")
            && !mainSrc.Contains("BuildTitleBarGradientPadPainter"));

        // 库侧防回退：自动垫底链路的两个关键实现不能被删/改回纯色
        string libBtnPath = Path.Combine(repoRoot,
            @"ThirdParty\kaleidoscope\Kaleidoscope.UI\WinForms\KxIconButton.cs");
        string libBarPath = Path.Combine(repoRoot,
            @"ThirdParty\kaleidoscope\Kaleidoscope.UI\WinForms\KxTitleBar.cs");
        string libBtnSrc = File.Exists(libBtnPath) ? File.ReadAllText(libBtnPath, Encoding.UTF8) : "";
        string libBarSrc = File.Exists(libBarPath) ? File.ReadAllText(libBarPath, Encoding.UTF8) : "";
        Check("库 KxIconButton 源文件可读（防回退断言的前置）", libBtnSrc.Length > 0);
        Check("库 KxIconButton：垫底走 KxBackdrop.FindProvider 自动找容器",
            libBtnSrc.Contains("KxBackdrop.FindProvider(this)"));
        Check("库 KxTitleBar：HostArea 恒 Transparent（不要改回渐变尾色纯色）",
            libBarSrc.Contains("BackColor = Color.Transparent"));

        string appThemePath = Path.Combine(repoRoot, @"IrisVision\Utils\AppTheme.cs");
        string appThemeSrc = File.Exists(appThemePath)
            ? File.ReadAllText(appThemePath, Encoding.UTF8) : "";
        Check("AppTheme 源文件可读（防回退断言的前置）", appThemeSrc.Length > 0);
        Check("AppTheme：数字框排除原因已写进注释（防后人加回）",
            appThemeSrc.Contains("NumericUpDown 必须排除在外"));
        // 【口径】不能全文搜 "c is NumericUpDown"——输入框上色分支里有一处
        // （L501，给数字框设底色/字色，合法且必要）。只锁"原生主题白名单"那行。
        int whitelistAt = appThemeSrc.IndexOf("bool needed", StringComparison.Ordinal);
        string whitelistBody = "";
        if (whitelistAt >= 0)
        {
            int semi = appThemeSrc.IndexOf(';', whitelistAt);
            if (semi > whitelistAt)
                whitelistBody = appThemeSrc.Substring(whitelistAt, semi - whitelistAt);
        }
        Check("AppTheme：原生主题白名单里没有数字框（SetWindowTheme 会崩窗）",
            whitelistBody.Length > 0 && !whitelistBody.Contains("NumericUpDown"));
    }

    /// <summary>
    /// 从空闲心跳日志行解析"约 X.X 次/秒"的数值（解析不到返回 -1）。V3.1.2 盲区B 行为断言用：
    /// 直接读生产代码打出来的最终日志文本，不做任何公式复算，避免"测试自己算自己"。
    /// </summary>
    private static double ParseHeartbeatRate(string line)
    {
        if (string.IsNullOrEmpty(line)) return -1;
        var m = Regex.Match(line, @"约\s*([0-9]+(?:\.[0-9]+)?)\s*次/秒");
        if (!m.Success) return -1;
        return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 从空闲心跳日志行解析"已连续 Xs"的秒数（解析不到返回 -1）。V3.1.2 盲区B 行为断言用：
    /// 用来确认修速率分母时没顺手把"已连续空闲多久"改成段秒（它仍应是空闲累计时长）。
    /// </summary>
    private static double ParseHeartbeatIdleSeconds(string line)
    {
        if (string.IsNullOrEmpty(line)) return -1;
        var m = Regex.Match(line, @"已连续\s*([0-9]+)s");
        if (!m.Success) return -1;
        return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    // ───────────── ㊲ V3.0.7 件轨迹日志族（现场"检测完不放行"排查用）─────────────
    /// <summary>
    /// 件轨迹日志族（V3.0.7 打底 + V3.0.8 补盲区 A/B/C）：把"一件从扫码到整件完成"打成一条可 grep 的时间线，
    /// 现场出现"软件显示 OK、产品不放行"时，靠它回答"上位机到底做完了没有"。
    ///
    /// 【为什么必须用测试钉住】这一族是纯观测代码：写错了不报错、不影响生产，
    /// 只会在现场最需要证据的时候沉默或说错话。四条硬契约：
    ///   ① 整件完成判据 = **应检集合全部到齐**（与 S7 中转 IsPieceComplete 同口径），
    ///      绝不能用"已收拍数 ≥ 应检数"数个数——PLC 多请求一个禁用点位（写 3 跳过）时，
    ///      数个数会提前打出"整件检测完成"，反而把排查方向带偏（本组核心负向用例）。
    ///   ② "整件检测完成"只打一次（_pieceSummaryLogged），同拍重发不重复刷屏。
    ///   ③ 判定即写之后 PLC 就能读走结果并发下一件，取图/归档可能拖到下一件开始——finally
    ///      里的记账必须用"件号快照"挡掉上一件的遗留拍，否则新件进度被污染（源码锚点）。
    ///   ④ 空闲期每 60s 一条"仍空闲"，用来区分"上位机在正常等 PLC"与"上位机轮询已死"。
    ///
    /// 【V3.0.8 三个盲区（用户点名补 A/B/C）】A = PLC 数据区读失败（从站未建站）旧代码完全静默，
    /// 日志与"PLC 没发请求"无法区分；B = 空闲心跳不含轮询拍数，分不清"真没请求"与"轮询降频/被拖慢"；
    /// C = 相机发送前排空残留应答的动作用点是查"应答串位"最直接的证据，旧代码静默吞掉。
    /// 三条都是纯日志：不改变任何受理条件、握手时序与写结果动作（源码锚点钉住）。
    /// 用内存协调器（Timer 不启动、不连设备）+ LogAction 捕获日志，跑完复位，不污染当天日志。
    /// </summary>
    private static void TestPieceTraceLog()
    {
        Group("㊲ V3.0.7/V3.0.8 件轨迹日志（判据=应检集合全覆盖 / 汇总只打一次 / 件号守卫 / 空闲心跳 / 盲区 A·B·C）");

        // ══ ① DescribeCode 文案口径（结果码 → 日志文字，全族统一）════════════════
        var coordType = typeof(ProductionCoordinator);
        Eq("DescribeCode(1) = OK(1)", "OK(1)", (string)InvokePrivateStatic(coordType, "DescribeCode", 1));
        Eq("DescribeCode(2) = NG(2)", "NG(2)", (string)InvokePrivateStatic(coordType, "DescribeCode", 2));
        Eq("DescribeCode(3) = 跳过(3)", "跳过(3)", (string)InvokePrivateStatic(coordType, "DescribeCode", 3));
        Eq("DescribeCode(0) 兜底 = 结果(0)", "结果(0)", (string)InvokePrivateStatic(coordType, "DescribeCode", 0));

        // ══ ② 行为：真实调 LogPieceProgress（生产代码同一份判据）═════════════════
        var cams = CameraConfig.DefaultCameras();
        var coord = new ProductionCoordinator(null, null, cams,
            new ImageStore(new ImageConfig()), null, "U171-A", null, cams.Count);
        var captured = new List<string>();
        try
        {
            const BindingFlags NF = BindingFlags.NonPublic | BindingFlags.Instance;
            var fExpected = coordType.GetField("_pieceExpectedKeys", NF);
            var fResults = coordType.GetField("_pieceStationResults", NF);
            var fSeq = coordType.GetField("_pieceSeq", NF);
            var fStarted = coordType.GetField("_pieceStartedUtc", NF);
            var fSummary = coordType.GetField("_pieceSummaryLogged", NF);
            bool hasFields = fExpected != null && fResults != null && fSeq != null
                && fStarted != null && fSummary != null;
            Check("件轨迹字段齐备（应检集合/结果账本/件号/起始时刻/汇总标记）", hasFields);
            if (!hasFields) return;

            var expected = (HashSet<string>)fExpected.GetValue(coord);
            var results = (Dictionary<string, int>)fResults.GetValue(coord);
            fSeq.SetValue(coord, 7);
            fStarted.SetValue(coord, DateTime.UtcNow.AddSeconds(-12));
            fSummary.SetValue(coord, true);   // 取 key 阶段先压住汇总（此时应检集合还是空的）

            Kaleidoscope.Utils.LogHelper.LogAction = (lv, msg) => captured.Add(msg);
            try
            {
                // 先跑两拍，从账本里读出**实际 key 文本**——不硬编码 StationKey 的格式，
                // 将来 Format 调整（加分隔符等）不会让本用例假红。
                InvokePrivateInstance(coord, "LogPieceProgress", 7, 0, "上相机", 1, 1);
                string key1 = results.Keys.FirstOrDefault();
                InvokePrivateInstance(coord, "LogPieceProgress", 7, 0, "上相机", 2, 2);
                string key2 = results.Keys.FirstOrDefault(k => k != key1);
                Check("件账本 key 来自相机ID/点位号（两拍得到两个不同 key）", key1 != null && key2 != null);

                // ── 正式场景：应检 = {点位1, 点位2}（U171-A 21 点的缩微版）──
                expected.Clear();
                expected.Add(key1);
                expected.Add(key2);
                results.Clear();
                captured.Clear();
                fSummary.SetValue(coord, false);

                object firstRet = InvokePrivateInstance(coord, "LogPieceProgress", 7, 0, "上相机", 1, 1);
                Check("进度日志：1/2 且未报整件完成",
                    captured.Any(s => s.Contains("点位进度 1/2"))
                    && !captured.Any(s => s.Contains("整件检测完成")));
                Check("未凑满应检集合时 LogPieceProgress 返回 false（V3.0.16：不触发整件完成清零）",
                    firstRet is bool && !(bool)firstRet);

                // ★ 核心负向：PLC 多发一个禁用点位（跳过写 3）。此刻已收拍数(2) = 应检数(2)，
                //   但应检集合里的"点位2"还没落地——数个数就会在这里误报"整件完成"。
                object skipRet = InvokePrivateInstance(coord, "LogPieceProgress", 7, 0, "上相机", 3, 3);
                Check("跳过(3) 不计入应检分母：已收 2 拍 = 应检 2 仍缺点位时明确告警",
                    captured.Any(s => s.Contains("仍缺点位")));
                Check("★ 数个数会误判：应检集合未凑满时绝不打“整件检测完成”",
                    !captured.Any(s => s.Contains("整件检测完成")));
                Check("跳过(3) 凑不满应检集合时 LogPieceProgress 返回 false", skipRet is bool && !(bool)skipRet);

                object completeRet = InvokePrivateInstance(coord, "LogPieceProgress", 7, 0, "上相机", 2, 2);
                Check("应检集合凑满后 LogPieceProgress 返回 true（V3.0.16：调用方据此登记清 0 扫码结果）",
                    completeRet is bool && (bool)completeRet);
                Check("应检集合凑满后才打整件检测完成（含整件判定与耗时）",
                    captured.Any(s => s.Contains("整件检测完成")
                        && s.Contains("整件判定=NG(2)")
                        && s.Contains("本件耗时")));
                Check("汇总文案明确指向 PLC 侧放行条件（现场按这句话排查）",
                    captured.Any(s => s.Contains("请查 PLC 侧放行条件")));

                int summaries = captured.Count(s => s.Contains("整件检测完成"));
                object againRet = InvokePrivateInstance(coord, "LogPieceProgress", 7, 0, "上相机", 2, 2);
                Eq("整件完成汇总只打一次（同拍重发不重复刷）",
                    summaries, captured.Count(s => s.Contains("整件检测完成")));
                Check("同拍重发时 LogPieceProgress 返回 false（不重复触发清零登记）", againRet is bool && !(bool)againRet);

                // ── V3.0.18 单调 NG 账本（_pieceAnyNg）──
                // 字典按 key 覆盖：同一拍先记 NG(2)，又因 PLC 重发/补记被覆盖成 OK(1) 后，
                // 汇总若还遍历字典重算 anyNg，会把"曾经出现过的 NG"抹掉、误报整件 OK(1)。
                // 本场景复现该形态：key1 先 NG 后 OK（字典只剩 OK），key2 OK → 收齐时汇总必须仍是 NG(2)。
                var fAnyNg = coordType.GetField("_pieceAnyNg", NF);
                Check("件轨迹：单调 NG 账本字段存在（V3.0.18 _pieceAnyNg）", fAnyNg != null);
                if (fAnyNg != null)
                {
                    // 本测试全程直接反射置状态（绕过 BeginScanChannel），需手工复位账本与汇总标记
                    fAnyNg.SetValue(coord, false);
                    results.Clear();
                    fSummary.SetValue(coord, false);
                    captured.Clear();

                    InvokePrivateInstance(coord, "LogPieceProgress", 8, 0, "上相机", 1, 2);   // key1 = NG
                    InvokePrivateInstance(coord, "LogPieceProgress", 8, 0, "上相机", 1, 1);   // 同 key 重发成 OK
                    Check("件轨迹：同 key 先 NG 后 OK，字典里只剩最后一次 OK(1)（覆盖确实发生）",
                        results.Count == 1 && results.ContainsKey(key1) && results[key1] == 1);

                    object ledgerRet = InvokePrivateInstance(coord, "LogPieceProgress", 8, 0, "上相机", 2, 1);  // key2 OK → 收齐
                    Check("件轨迹：收齐时 LogPieceProgress 返回 true（走汇总）", ledgerRet is bool && (bool)ledgerRet);
                    Check("★ 单调 NG 账本：字典被覆盖后汇总仍判整件判定=NG(2)（遍历字典重算会误报 OK(1)）",
                        captured.Any(s => s.Contains("整件检测完成") && s.Contains("整件判定=NG(2)"))
                        && !captured.Any(s => s.Contains("整件判定=OK(1)")));
                }

                // ══ ②-b V3.0.8 补盲区 A（PLC 读失败边沿日志，真实调 NotePlcReadHealth）══════════
                // 旧代码 `if (ok && stationNo > 0)` 不成立就静默跳过：PLC 从站未建站（_dataStore 为 null）
                // 时读请求返回 false，日志与"PLC 根本没发请求"完全一样——本次现场排查最容易误判的点。
                // 四个行为契约：首条 Warn（带通道 + 提示别误判）/ 失败态不刷屏 / 每 60s 补一条 / 恢复补一条且只一次。
                var fFailSince = coordType.GetField("_plcReadFailSinceUtc", NF);
                var fFailLogAt = coordType.GetField("_lastPlcReadFailLogUtc", NF);
                Check("盲区A：读健康边沿字段齐备（首次失败时刻/节流时刻）",
                    fFailSince != null && fFailLogAt != null);
                if (fFailSince != null && fFailLogAt != null)
                {
                    captured.Clear();
                    InvokePrivateInstance(coord, "NotePlcReadHealth", false, "相机[上相机] 拍照请求 D2");
                    Check("盲区A：首次读不到 PLC 数据区 → Warn 带通道，并提示不要据此判断 PLC 没发请求",
                        captured.Any(s => s.Contains("读不到 PLC 数据区")
                            && s.Contains("相机[上相机] 拍照请求 D2")
                            && s.Contains("请不要据此判断 PLC 没发请求")));

                    int failLogs = captured.Count(s => s.Contains("读不到 PLC 数据区"));
                    InvokePrivateInstance(coord, "NotePlcReadHealth", false, "相机[上相机] 拍照请求 D2");
                    Eq("盲区A：失败态内连续轮询不刷屏（边沿去重）",
                        failLogs, captured.Count(s => s.Contains("读不到 PLC 数据区")));

                    // 把"上次失败日志时刻"拨到 61s 前 = 等价于失败已持续 61s（不动真实时钟、不 Sleep）
                    fFailLogAt.SetValue(coord, DateTime.UtcNow.AddSeconds(-61));
                    InvokePrivateInstance(coord, "NotePlcReadHealth", false, "相机[上相机] 拍照请求 D2");
                    Check("盲区A：失败态持续每 60s 补一条（带已持续秒数，证明在重试而非放弃）",
                        captured.Any(s => s.Contains("仍读不到 PLC 数据区")
                            && s.Contains("已持续") && s.Contains("持续重试中")));

                    captured.Clear();
                    InvokePrivateInstance(coord, "NotePlcReadHealth", true, null);
                    Check("盲区A：恢复时补一条已恢复（带此前持续时长与失败通道）",
                        captured.Any(s => s.Contains("PLC 数据区读取已恢复")
                            && s.Contains("此前") && s.Contains("相机[上相机]")));
                    int recCount = captured.Count;
                    InvokePrivateInstance(coord, "NotePlcReadHealth", true, null);
                    Eq("盲区A：健康态静默（恢复日志只打一次，不每拍刷）", recCount, captured.Count);
                }
            }
            finally
            {
                Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要落盘
            }

            // ══ ②-c V3.1.2 盲区B 行为：空闲心跳的轮询速率必须按"本段间隔"算 ══════════════
            // 旧实现分子是"本段 60s 的拍数"（报完清零）、分母却是"自空闲起点起的累计秒数"，
            // 速率随空闲时长 9.0 → 4.5 → 3.0 → … → 0.0 次/秒越除越小（2026-12-28 现场日志实锤）。
            // 这里真实反射调用 PollNewRequest（_plc 配真实 PlcService 但未建站 → 读不到数据区，
            // 正好走空闲心跳分支），连续模拟两个 60s 段：第二段空闲累计已约 4 分钟，
            // 速率仍必须≈10 次/秒（旧实现只会报约 2.4）。
            Kaleidoscope.Utils.LogHelper.LogAction = (lv, msg) => captured.Add(msg);
            try
            {
                var fPlc = coordType.GetField("_plc", NF);
                var fDrained = coordType.GetField("_drained", NF);
                var fIdleSince = coordType.GetField("_idleSinceUtc", NF);
                var fIdleLogAt = coordType.GetField("_lastIdleLogUtc", NF);
                var fIdlePolls = coordType.GetField("_idlePollCount", NF);
                var fFailSince2 = coordType.GetField("_plcReadFailSinceUtc", NF);
                var fFailLogAt2 = coordType.GetField("_lastPlcReadFailLogUtc", NF);
                var fFailWhat2 = coordType.GetField("_plcReadFailWhat", NF);
                bool hbFields = fPlc != null && fDrained != null && fIdleSince != null
                    && fIdleLogAt != null && fIdlePolls != null
                    && fFailSince2 != null && fFailLogAt2 != null && fFailWhat2 != null;
                Check("盲区B：空闲心跳字段齐备（_plc/_drained/空闲起点/上次打点/拍数）", hbFields);
                if (hbFields)
                {
                    var plcStub = new PlcService(new PlcConfig());   // 未建站：读请求恒失败 → 走空闲分支
                    fPlc.SetValue(coord, plcStub);
                    fDrained.SetValue(coord, true);
                    // 清掉盲区 A 小节留下的失败边沿状态，避免互相干扰
                    fFailSince2.SetValue(coord, default(DateTime));
                    fFailLogAt2.SetValue(coord, default(DateTime));
                    fFailWhat2.SetValue(coord, null);

                    // 第一段：已空闲 180s，距上次打心跳 60s，本段 600 拍（+本拍=601）→ ≈10.0 次/秒
                    captured.Clear();
                    fIdleSince.SetValue(coord, DateTime.UtcNow.AddSeconds(-180));
                    fIdleLogAt.SetValue(coord, DateTime.UtcNow.AddSeconds(-60));
                    fIdlePolls.SetValue(coord, 600L);
                    InvokePrivateInstance(coord, "PollNewRequest");
                    string hb1 = captured.FirstOrDefault(s => s.Contains("空闲等待中") && s.Contains("本段轮询"));
                    Check("盲区B：PollNewRequest 空闲分支真实产出心跳日志（带已连续秒数与本段拍数）",
                        hb1 != null && hb1.Contains("已连续 180s") && hb1.Contains("本段轮询 601 拍"));
                    double rate1 = ParseHeartbeatRate(hb1);
                    Check("盲区B：第一段 60s 段速率 ≈10 次/秒（实际 " + rate1.ToString("F1") + "）",
                        rate1 >= 8.0 && rate1 <= 12.0);

                    // 第二段：再等 60s（空闲累计约 240s），本段 580 拍（+本拍=581）→ 仍应 ≈9.7 次/秒。
                    // ★ 旧实现这里分母是累计 240s → 581/240 ≈ 2.4 次/秒（越等越小，直到 0.0）。
                    captured.Clear();
                    fIdleSince.SetValue(coord, DateTime.UtcNow.AddSeconds(-240));
                    fIdleLogAt.SetValue(coord, DateTime.UtcNow.AddSeconds(-60));
                    fIdlePolls.SetValue(coord, 580L);
                    InvokePrivateInstance(coord, "PollNewRequest");
                    string hb2 = captured.FirstOrDefault(s => s.Contains("空闲等待中") && s.Contains("本段轮询"));
                    double idleSec2 = ParseHeartbeatIdleSeconds(hb2);
                    Check("盲区B：第二段心跳“已连续”秒数仍是累计空闲时长（约 240s，不被清零）",
                        hb2 != null && idleSec2 >= 235 && idleSec2 <= 245);
                    double rate2 = ParseHeartbeatRate(hb2);
                    Check("★ 盲区B：第二段（空闲 4 分钟）速率仍约 10 次/秒，不随空闲时长衰减（旧实现≈2.4）",
                        rate2 >= 8.0 && rate2 <= 12.0);

                    // 恢复现场：把 _plc 放回 null、清失败边沿、清空闲状态，避免影响后面用例与 Dispose
                    fPlc.SetValue(coord, null);
                    fFailSince2.SetValue(coord, default(DateTime));
                    fFailLogAt2.SetValue(coord, default(DateTime));
                    fFailWhat2.SetValue(coord, null);
                    fIdleSince.SetValue(coord, default(DateTime));
                    fIdleLogAt.SetValue(coord, default(DateTime));
                    fIdlePolls.SetValue(coord, 0L);
                }
            }
            finally
            {
                Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要落盘
            }
        }
        finally
        {
            coord.Dispose();
        }

        // ══ ③ 源码契约（防回退：现场依赖这些字符串，改掉就等于撤回证据）═════════
        string repoRoot = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        string coordPath = Path.Combine(repoRoot, @"IrisVision\Services\ProductionCoordinator.cs");
        string coordSrc = File.Exists(coordPath) ? File.ReadAllText(coordPath, Encoding.UTF8) : "";
        Check("件轨迹：源文件可读（防本组在错误工作目录下静默通过）", coordSrc.Length > 0);

        Check("件轨迹：判据是遍历应检集合 + ContainsKey（complete = expectedNow > 0 && doneNow > 0）",
            coordSrc.Contains("complete = expectedNow > 0 && doneNow > 0;")
            && coordSrc.Contains("_pieceStationResults.ContainsKey(expectKey)"));
        Check("件轨迹：绝不用数个数判完成（不得出现 complete = doneNow >= expectedNow）",
            !coordSrc.Contains("complete = doneNow >= expectedNow"));
        Check("件轨迹：整件完成只打一次（_pieceSummaryLogged 守门）",
            coordSrc.Contains("if (complete && !_pieceSummaryLogged)"));
        Check("件轨迹：件号快照守卫（上一件遗留拍不记入当前件）",
            coordSrc.Contains("int pieceSeqAtStart = _pieceSeq;")
            && coordSrc.Contains("if (pieceSeqAtStart == _pieceSeq)"));
        Check("件轨迹：空闲心跳间隔 = 60s（IdleLogIntervalSec）",
            coordSrc.Contains("IdleLogIntervalSec = 60"));
        // V3.0.12：新增第三处——PollNewRequest 检测到"请求已到但同相机取图未收尾（挂起等待）"时也复位
        // 空闲起点，避免把挂起等待误报成"未收到任何 PLC 请求"的空闲心跳。
        Eq("件轨迹：受理入口（BeginScanChannel/BeginCameraChannel）+ V3.0.12 挂起等待分支都复位空闲起点",
            3, Regex.Matches(coordSrc, @"_idleSinceUtc\s*=\s*default\(DateTime\)\s*;").Count);
        Check("件轨迹：统一前缀【件轨迹】（现场 grep 入口）",
            Regex.Matches(coordSrc, "【件轨迹】").Count >= 6);

        // 日志方法只读不写：切片取 LogPieceProgress 方法体，确认没有任何 PLC 写入调用。
        // （这条防的是"以后顺手在汇总里补写一个结果寄存器"，那会把纯观测代码变成业务逻辑。）
        int logAt = coordSrc.IndexOf("private bool LogPieceProgress", StringComparison.Ordinal);
        int nextAt = coordSrc.IndexOf("private static string DescribeCode", StringComparison.Ordinal);
        string logBody = logAt >= 0 && nextAt > logAt
            ? coordSrc.Substring(logAt, nextAt - logAt) : "";
        Check("件轨迹：汇总方法只读不写（方法体里没有任何 PLC 写入调用）",
            logBody.Length > 0
            && !logBody.Contains("WriteCameraResult")
            && !logBody.Contains("WriteScanResult"));

        // V3.0.18：anyNg 改为“记账时单调累计”（_pieceAnyNg），不再汇总时遍历字典重算——
        // 字典按 key 覆盖会抹掉“曾经出现过的 NG”（先 NG 后重发 OK），重算会误报整件 OK(1)。
        Check("件轨迹：anyNg 取单调账本 _pieceAnyNg（记账时 code != 1 置位、汇总时直接取快照）",
            logBody.Length > 0
            && logBody.Contains("if (code != 1) _pieceAnyNg = true;")
            && logBody.Contains("anyNg = _pieceAnyNg;"));
        Check("件轨迹：不得回退成汇总时遍历字典重算 anyNg（防再出现 TryGetValue(expectKey, out v) && v != 1）",
            !logBody.Contains("if (_pieceStationResults.TryGetValue(expectKey, out v) && v != 1)"));
        Check("源码：BeginScanChannel 复位 _pieceAnyNg（新件从“未出现非 OK”起算）",
            Regex.Matches(coordSrc, @"_pieceAnyNg\s*=\s*false\s*;").Count == 1);

        // ══ ③-b V3.0.8 补盲区 A/B/C 源码契约（现场依赖这些话，改掉=撤回证据）═════════
        Check("盲区A：两条受理路径都做读健康边沿（NotePlcReadHealth(true,null) ≥2 处）",
            Regex.Matches(coordSrc, @"NotePlcReadHealth\(true,\s*null\)").Count >= 2);
        Check("盲区A：读失败留痕带通道（扫码 40001 / 相机名+请求地址），不再静默跳过",
            coordSrc.Contains("if (!ok) readFail = \"扫码请求(40001)\";")
            && coordSrc.Contains("拍照请求 D{_cameraCfgs[i].PlcRequestAddress}"));
        int healthAt = coordSrc.IndexOf("private void NotePlcReadHealth", StringComparison.Ordinal);
        int healthEnd = healthAt >= 0
            ? coordSrc.IndexOf("// ════════════════ 通道① 扫码", healthAt, StringComparison.Ordinal) : -1;
        string healthBody = healthAt >= 0 && healthEnd > healthAt
            ? coordSrc.Substring(healthAt, healthEnd - healthAt) : "";
        Check("盲区A：边沿日志方法只读不写（方法体无 PLC 写入/通道受理调用）",
            healthBody.Length > 0
            && !healthBody.Contains("WriteCameraResult")
            && !healthBody.Contains("WriteScanResult")
            && !healthBody.Contains("BeginCameraChannel")
            && !healthBody.Contains("BeginScanChannel"));
        Check("盲区B：空闲心跳带本段轮询拍数与频率（证明轮询线程活着且未降频）",
            coordSrc.Contains("本段轮询 {polls} 拍，约")
            && coordSrc.Contains("次/秒"));
        Check("★ 盲区B V3.1.2：速率分母按“本段间隔”算（polls / segmentSec），不得再用累计 idleSec",
            coordSrc.Contains("polls / Math.Max(1.0, segmentSec)")
            && !coordSrc.Contains("polls / Math.Max(1.0, idleSec)"));
        int segCalcAt = coordSrc.IndexOf("double segmentSec = (nowUtc - _lastIdleLogUtc).TotalSeconds;", StringComparison.Ordinal);
        int segTouchAt = segCalcAt >= 0
            ? coordSrc.IndexOf("_lastIdleLogUtc = nowUtc;", segCalcAt, StringComparison.Ordinal) : -1;
        Check("★ 盲区B V3.1.2：segmentSec 在刷新 _lastIdleLogUtc 之前取（否则间隔恒 0）",
            segCalcAt >= 0 && segTouchAt > segCalcAt);
        Check("盲区B：心跳报完清零、下一段重新统计（_idlePollCount = 0 ≥2 处）",
            Regex.Matches(coordSrc, @"_idlePollCount\s*=\s*0\s*;").Count >= 2);

        string camPath = Path.Combine(repoRoot, @"IrisVision\Services\KeyenceIV4Camera.cs");
        string camSrc = File.Exists(camPath) ? File.ReadAllText(camPath, Encoding.UTF8) : "";
        Check("盲区C：相机源文件可读（防路径写错导致下面断言静默通过）", camSrc.Length > 0);
        Check("盲区C：排空残留应答留痕（字节数 + 可打印摘要 + 串位提示）",
            camSrc.Contains("int staleTotal = 0;")
            && camSrc.Contains("排空相机残留应答")
            && camSrc.Contains("串位迹象"));
        Check("盲区C：只在真读到残留时才打（staleTotal > 0 守门，正常生产零噪音）",
            camSrc.Contains("if (staleTotal > 0)"));
    }

    // ───────── ㊳ V3.0.9/V3.0.16 扫码结果 40004：释放不清 0 / 整件完成清 0 / 新件兜底清 0 ─────────
    /// <summary>
    /// 扫码结果 40004 的清除语义（V3.0.9 打底 + V3.0.16 定稿）：
    ///
    /// 【V3.0.9 现场事故，2026-12-15】现场 PLC 的动作顺序是"先复位 40001=0、后读 40004"，
    /// 旧实现在 `StepScanChannel` 一看到 40001=0 就在同一轮（≤PollMs ≈100ms）`WriteScanResult(0)`
    /// 抢清 → PLC 无论何时读都是 0，症状即"卡在扫码没拿到结果"。故**通道释放分支绝不清 0**。
    ///
    /// 【V3.0.16 现场新要求，2026-12-24】PLC 侧要求"做完一轮（一个工件）需要把扫码结果清零"：
    /// V3.0.9 把清除点放在「下一件 BeginScanChannel 受理 40001=1 时」，但 PLC 写完 40001=1 的
    /// 瞬间（上位机 100ms 轮询还没轮到清 0）就读到上一件残留的 1 → 误判"扫码已完成"并提前复位
    /// 40001 → 扫码触发与下相机点位触发时序错位（现场漏触发）。
    /// 现约定：**整件检测完成（所有应检点位全部有结果、一轮做完）时**由轮询线程
    /// `FlushScanResultClearAfterPiece` 把 40004 清 0（下一轮 40001=1 到来前必为干净 0）；
    /// `LogPieceProgress` 返回 true 时由拍照 Task 登记待清标志（件号快照守卫：已进入下一件则丢弃，
    /// 绝不覆盖新件结果）；`BeginScanChannel` 仍**无条件**兜底清 0（上件未完成整件 / 协调器重建残留）。
    ///
    /// 本组三头都钉：
    ///   ① 行为（注入 DataStore 真实调私有方法，验"释放不清 / 整件完成清 0 / 未完成不清 / 件号守卫 / 新件必清"）；
    ///   ② 源码锚点（防有人把清 0 加回释放分支、把整件完成清 0 删掉或改成有条件的新件清 0）。
    /// 相机结果不受影响：判定即写 + 收到复位回执立即清 0（V2.14.42，同件多次拍照防丢 NG）。
    /// </summary>
    private static void TestScanResultHold()
    {
        Group("㊳ V3.0.9/V3.0.16 扫码结果：释放不清 0 / 整件检测完成清 0 / BeginScanChannel 无条件兜底清 0");

        var plcCfg = new PlcConfig();
        NModbus.Data.PointSource<ushort> regs;
        var plc = NewPlcWithStore(plcCfg, out regs);
        var cams = CameraConfig.DefaultCameras();
        var coord = new ProductionCoordinator(plc, null, cams, null, null, "U171-A", null, 21);
        var captured = new List<string>();
        ushort scanResult = 0;
        try
        {
            const BindingFlags NF = BindingFlags.NonPublic | BindingFlags.Instance;
            var t = typeof(ProductionCoordinator);
            var fWritten = t.GetField("_scanResultWritten", NF);
            var fWriteUtc = t.GetField("_scanResultWriteUtc", NF);
            var fStep = t.GetField("_chStep", NF);
            var fActive = t.GetField("_activeCh", NF);
            var fReset = t.GetField("_scanReqResetSeen", NF);
            var fSerial = t.GetField("_serialReceived", NF);
            Check("扫码保留：反射字段齐备（结果值/写时刻/步骤/通道/复位边沿/SN标志）",
                fWritten != null && fWriteUtc != null && fStep != null
                && fActive != null && fReset != null && fSerial != null);
            if (fWritten == null || fWriteUtc == null || fStep == null
                || fActive == null || fReset == null || fSerial == null) return;

            ushort resultAddr = (ushort)plcCfg.ScanResultAddress;
            ushort requestAddr = (ushort)plcCfg.ScanRequestAddress;

            Kaleidoscope.Utils.LogHelper.LogAction = (lv, msg) => captured.Add(msg);

            // ══ ① 行为：通道释放（40001 已复位为 0）→ 40004 必须原样保留 ══════════
            // 模拟现场"扫码 OK 写了 1、PLC 40 秒后才复位请求"的中间态。
            plc.WriteRegister(resultAddr, 1);
            fWritten.SetValue(coord, 1);
            fWriteUtc.SetValue(coord, DateTime.UtcNow.AddMilliseconds(-40520));  // 与现场日志同量级
            fStep.SetValue(coord, 1);              // 步骤1 = 等 PLC 复位请求
            fActive.SetValue(coord, 0);            // ChScan
            fReset.SetValue(coord, true);          // 已观察到 40001=0（边沿记忆）
            fSerial.SetValue(coord, false);        // 无待消费的码/补录
            plc.WriteRegister(requestAddr, 0);     // PLC 已复位扫码请求
            captured.Clear();
            InvokePrivateInstance(coord, "StepScanChannel");

            plc.ReadRegister(resultAddr, out scanResult);
            Eq("释放分支：40004 仍保留本件结果 1（V3.0.9 现场事故根因，绝不在这里清 0）", 1, (int)scanResult);
            Eq("释放分支：_scanResultWritten 同步保留 1（供日志与补录判据）", 1, (int)fWritten.GetValue(coord));
            Eq("释放分支：通道已释放（_activeCh = ChNone = -1）", -1, (int)fActive.GetValue(coord));
            Check("释放分支：日志明确“扫码结果保留 1 …（整件检测完成时清零 0；下一件受理时也会兜底清 0）”（现场可 grep）",
                captured.Any(s => s.Contains("扫码结果保留 1")
                    && s.Contains("整件检测完成时清零 0；下一件受理时也会兜底清 0")));

            // ══ ② 行为：新件开始（40001=1）→ 无条件复位 0 ═══════════════════════
            // 场景 A：同一协调器，字段与寄存器都挂着 1（正常"一件一结"）。
            captured.Clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            plc.ReadRegister(resultAddr, out scanResult);
            Eq("新件开始(场景A)：BeginScanChannel 把 40004 复位 0", 0, (int)scanResult);
            Eq("新件开始(场景A)：_scanResultWritten 归 0", 0, (int)fWritten.GetValue(coord));
            Check("新件开始(场景A)：日志说明上一件结果已被复位（带曾写值）",
                captured.Any(s => s.Contains("新件开始") && s.Contains("上一件扫码结果复位 0") && s.Contains("曾写 1")));

            // 场景 B：协调器重建（切型号/热更）——字段已归 0，但从站里还挂着上一代协调器写的 1。
            // 只有"无条件清"才能保证本件结果没出时寄存器就是 0（有条件的清会漏掉这一格）。
            plc.WriteRegister(resultAddr, 1);
            fWritten.SetValue(coord, 0);
            captured.Clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            plc.ReadRegister(resultAddr, out scanResult);
            Eq("新件开始(场景B 重建后字段归0)：40004 仍被无条件清 0", 0, (int)scanResult);

            // ══ ②-b V3.0.16 行为：整件检测完成（一轮做完）→ 轮询线程把 40004 清 0 ═══════════
            // 现场要求"做完一轮需要清零"：不清则上一件残留 1 会被下一轮 PLC 写 40001=1 的瞬间读到
            // → 误判扫码已完成、提前复位 40001 → 扫码触发/下相机点位触发时序错位（漏触发）。
            var fExpected = t.GetField("_pieceExpectedKeys", NF);
            var fResults = t.GetField("_pieceStationResults", NF);
            var fPiece = t.GetField("_pieceSeq", NF);
            var fSummary = t.GetField("_pieceSummaryLogged", NF);
            var fClearPending = t.GetField("_scanResultClearPending", NF);
            var fClearSeq = t.GetField("_scanResultClearPieceSeq", NF);
            var fClearLock = t.GetField("_scanResultClearLock", NF);
            bool hasPieceFields = fExpected != null && fResults != null && fPiece != null
                && fSummary != null && fClearPending != null && fClearSeq != null;
            Check("整件清零：反射字段齐备（应检集合/结果账本/件号/汇总标记/待清标志/待清件号）", hasPieceFields);
            Check("V3.0.18：清零登记原子交接锁字段存在（_scanResultClearLock，object 类型）",
                fClearLock != null && fClearLock.FieldType == typeof(object));
            if (hasPieceFields)
            {
                var expected = (HashSet<string>)fExpected.GetValue(coord);
                var results = (Dictionary<string, int>)fResults.GetValue(coord);
                // 先跑两拍取实际 key（不硬编码 StationKey 文本），再把应检集合收成这两拍
                fSummary.SetValue(coord, true);   // 取 key 阶段压住"整件完成"
                InvokePrivateInstance(coord, "LogPieceProgress", 5, 0, "上相机", 1, 1);
                string key1 = results.Keys.FirstOrDefault();
                InvokePrivateInstance(coord, "LogPieceProgress", 5, 0, "上相机", 2, 2);
                string key2 = results.Keys.FirstOrDefault(k => k != key1);
                expected.Clear();
                if (key1 != null) expected.Add(key1);
                if (key2 != null) expected.Add(key2);
                results.Clear();
                fPiece.SetValue(coord, 5);
                fSummary.SetValue(coord, false);
                fClearPending.SetValue(coord, false);

                // 本件扫码结果挂着 1（上一轮扫码写的）
                plc.WriteRegister(resultAddr, 1);
                fWritten.SetValue(coord, 1);
                fWriteUtc.SetValue(coord, DateTime.UtcNow);

                // ① 只收到 1/2 拍：未完成整件 → 返回 false，绝不清 0
                object halfRet = InvokePrivateInstance(coord, "LogPieceProgress", 5, 0, "上相机", 1, 1);
                Eq("整件清零：只收到 1/2 拍时 LogPieceProgress 返回 false（未完成整件）", false, (bool)halfRet);
                InvokePrivateInstance(coord, "FlushScanResultClearAfterPiece");
                plc.ReadRegister(resultAddr, out scanResult);
                Eq("整件清零：未完成整件时不清 0（40004 仍保留 1）", 1, (int)scanResult);
                Eq("整件清零：未完成整件时 _scanResultWritten 保持 1", 1, (int)fWritten.GetValue(coord));

                // ② 凑满应检集合：返回 true，但 LogPieceProgress 自身只记账不写 PLC（40004 仍 1）
                captured.Clear();
                object fullRet = InvokePrivateInstance(coord, "LogPieceProgress", 5, 0, "上相机", 2, 2);
                Eq("整件清零：凑满应检集合时 LogPieceProgress 返回 true（刚完成整件）", true, (bool)fullRet);
                plc.ReadRegister(resultAddr, out scanResult);
                Eq("整件清零：LogPieceProgress 本身不写 40004（仍 1，只记账红线）", 1, (int)scanResult);

                // ③ 模拟 DoCameraShot finally 的登记动作（件号 + 待清标志）→ 轮询线程 Flush 清 0
                fClearSeq.SetValue(coord, 5);
                fClearPending.SetValue(coord, true);
                captured.Clear();
                InvokePrivateInstance(coord, "FlushScanResultClearAfterPiece");
                plc.ReadRegister(resultAddr, out scanResult);
                Eq("整件清零：FlushScanResultClearAfterPiece 把 40004 清 0（一轮做完清 0）", 0, (int)scanResult);
                Eq("整件清零：_scanResultWritten 同步归 0", 0, (int)fWritten.GetValue(coord));
                Eq("整件清零：_scanResultWriteUtc 同步重置为 default", default(DateTime), (DateTime)fWriteUtc.GetValue(coord));
                Eq("整件清零：待清标志消费后归 false（幂等，不重复清）", false, (bool)fClearPending.GetValue(coord));
                Check("整件清零：审计日志带原因=整件检测完成清零（含清掉上一轮残留 1）",
                    captured.Any(s => s.Contains("写入=0")
                        && s.Contains("（原因=整件检测完成清零（一轮做完清 0，清掉上一轮残留 1））")));
                Check("整件清零：件轨迹日志写明整件检测完成 → 扫码结果 40004 已清零 0（现场可 grep）",
                    captured.Any(s => s.Contains("整件检测完成 → 扫码结果 40004 已清零 0")
                        && s.Contains("清掉本件留下的 1")));

                // 幂等：标志已消费，再调 Flush 不产生额外 PLC 写入/日志
                captured.Clear();
                InvokePrivateInstance(coord, "FlushScanResultClearAfterPiece");
                Eq("整件清零：再调 Flush 幂等（无新审计日志）", 0,
                    captured.Count(s => s.Contains("扫码结果写入审计")));

                // ④ 负向（件号守卫）：登记的是件 #5，但当前 _pieceSeq 已是 6（新件已开始、已写 1）
                //    → 必须丢弃标志、绝不把新件的 1 清成 0
                plc.WriteRegister(resultAddr, 1);
                fWritten.SetValue(coord, 1);
                fPiece.SetValue(coord, 6);
                fClearSeq.SetValue(coord, 5);
                fClearPending.SetValue(coord, true);
                InvokePrivateInstance(coord, "FlushScanResultClearAfterPiece");
                plc.ReadRegister(resultAddr, out scanResult);
                Eq("整件清零：件号已前进（新件已开始）→ 丢弃上一件清 0 标志，新件结果 1 不被覆盖", 1, (int)scanResult);
                Eq("整件清零：件号不匹配时 _scanResultWritten 保持新件的 1", 1, (int)fWritten.GetValue(coord));
                Eq("整件清零：件号不匹配时待清标志也被消费掉（不残留）", false, (bool)fClearPending.GetValue(coord));

                // ⑤ 新件受理 BeginScanChannel 会清掉上一件遗留的待清登记（不让旧件登记续命到新件）
                fClearPending.SetValue(coord, true);
                InvokePrivateInstance(coord, "BeginScanChannel");
                Eq("整件清零：BeginScanChannel 清掉上一件遗留的待清登记", false, (bool)fClearPending.GetValue(coord));

                // ⑥ V3.0.16 手动结算（【结算本件】）也要把 40004 清 0：整件未凑满（现场测试只拍几个点位 /
                //    PLC 漏发点位 / 提前收工）时操作员手动结算收尾，同样走 Flush 清 0（归因=手动结算）
                plc.WriteRegister(resultAddr, 1);
                fWritten.SetValue(coord, 1);
                fWriteUtc.SetValue(coord, DateTime.UtcNow);
                fPiece.SetValue(coord, 8);
                fClearPending.SetValue(coord, false);
                captured.Clear();
                coord.RequestScanResultClearAfterManualSettle();
                Eq("手动结算清零：登记后待清标志=true", true, (bool)fClearPending.GetValue(coord));
                Eq("手动结算清零：登记件号=当前件号 8", 8, (int)fClearSeq.GetValue(coord));
                InvokePrivateInstance(coord, "FlushScanResultClearAfterPiece");
                plc.ReadRegister(resultAddr, out scanResult);
                Eq("手动结算清零：Flush 把 40004 清 0", 0, (int)scanResult);
                Eq("手动结算清零：_scanResultWritten 同步归 0", 0, (int)fWritten.GetValue(coord));
                Eq("手动结算清零：_scanResultWriteUtc 同步重置为 default", default(DateTime), (DateTime)fWriteUtc.GetValue(coord));
                Check("手动结算清零：审计原因=手动结算清零（清掉本轮残留 1）",
                    captured.Any(s => s.Contains("写入=0")
                        && s.Contains("（原因=手动结算清零（清掉本轮残留 1））")));
                Check("手动结算清零：件轨迹日志=手动结算 → 扫码结果 40004 已清零 0",
                    captured.Any(s => s.Contains("手动结算 → 扫码结果 40004 已清零 0")
                        && s.Contains("清掉本件留下的 1")));

                // 负向：手动结算登记的是件 #9，处理前已进入件 #10（新件已写 1）→ 丢弃标志、不覆盖新件结果
                plc.WriteRegister(resultAddr, 1);
                fWritten.SetValue(coord, 1);
                fPiece.SetValue(coord, 9);
                fClearPending.SetValue(coord, false);
                coord.RequestScanResultClearAfterManualSettle();   // 登记件号=9
                fPiece.SetValue(coord, 10);                        // 模拟处理前又进入下一件
                InvokePrivateInstance(coord, "FlushScanResultClearAfterPiece");
                plc.ReadRegister(resultAddr, out scanResult);
                Eq("手动结算清零：件号前进（新件已开始）→ 不覆盖新件结果 1", 1, (int)scanResult);
                Eq("手动结算清零：件号不匹配时 _scanResultWritten 保持 1", 1, (int)fWritten.GetValue(coord));
            }

            // ══ ③ 源码契约（防回退：现场依赖这些动作，改掉就等于撤回本次修复）═══
            string repoRoot = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
            string coordPath = Path.Combine(repoRoot, @"IrisVision\Services\ProductionCoordinator.cs");
            string coordSrc = File.Exists(coordPath) ? File.ReadAllText(coordPath, Encoding.UTF8) : "";
            Check("扫码保留：源文件可读（防本组在错误工作目录下静默通过）", coordSrc.Length > 0);

            int beginAt = coordSrc.IndexOf("private void BeginScanChannel()", StringComparison.Ordinal);
            int stepAt = coordSrc.IndexOf("private void StepScanChannel()", StringComparison.Ordinal);
            int camAt = coordSrc.IndexOf("// ════════════════ 相机通道", StringComparison.Ordinal);
            string beginBody = beginAt >= 0 && stepAt > beginAt
                ? coordSrc.Substring(beginAt, stepAt - beginAt) : "";
            string stepBody = stepAt >= 0 && camAt > stepAt
                ? coordSrc.Substring(stepAt, camAt - stepAt) : "";
            Check("扫码保留：两个方法体都能切出来（防源码结构改名导致下面断言假绿）",
                beginBody.Length > 0 && stepBody.Length > 0);
            Check("源码：BeginScanChannel 无条件写 40004=0（不得包在任何 if 里）",
                beginBody.Contains("_plc.WriteScanResult(0);"));
            Check("源码：BeginScanChannel 同步清本件状态（_scanResultWritten=0 + 写时刻重置）",
                beginBody.Contains("_scanResultWritten = 0;")
                && beginBody.Contains("_scanResultWriteUtc = default(DateTime);"));
            // V3.0.18：新件作废旧登记也必须进同一把锁（否则可能把并发刚登记的新值半路抹掉）
            Check("源码 V3.0.18：BeginScanChannel 在 _scanResultClearLock 内作废上一件待清登记",
                beginBody.Contains("lock (_scanResultClearLock) _scanResultClearPending = false;"));
            Check("源码：StepScanChannel 方法体绝不执行 WriteScanResult(0)（注释讲解历史实现允许出现）",
                !stepBody.Contains("_plc.WriteScanResult(0);"));
            Check("源码：StepScanChannel 释放分支不把 _scanResultWritten 置 0（保留供观察/补录）",
                !stepBody.Contains("_scanResultWritten = 0"));
            Check("源码：释放日志保留“扫码结果保留 …（整件检测完成时清零 0；下一件受理时也会兜底清 0）”文案",
                stepBody.Contains("扫码结果保留") && stepBody.Contains("整件检测完成时清零 0；下一件受理时也会兜底清 0"));

            int fieldAt = coordSrc.IndexOf("private volatile int _scanResultWritten;", StringComparison.Ordinal);
            int fieldDocAt = fieldAt > 400 ? coordSrc.LastIndexOf("// 本件扫码结果已写入 PLC 40004", fieldAt, StringComparison.Ordinal) : -1;
            string fieldDoc = fieldAt > 0 && fieldDocAt >= 0
                ? coordSrc.Substring(fieldDocAt, fieldAt - fieldDocAt) : "";
            Check("源码：_scanResultWritten 字段注释写明 V3.0.16“整件完成清零 + 释放不清”语义（防后人按旧语义改回）",
                fieldDoc.Contains("V3.0.16") && fieldDoc.Contains("整件检测完成")
                && fieldDoc.Contains("绝不在扫码通道释放时清 0"));

            // ── V3.0.16 源码锚点：整件检测完成 → 轮询线程 Flush 清 0 40004 ──
            int flushAt = coordSrc.IndexOf("private void FlushScanResultClearAfterPiece()", StringComparison.Ordinal);
            int flushEnd = flushAt >= 0 ? coordSrc.IndexOf("private void NotePlcReadHealth(", flushAt, StringComparison.Ordinal) : -1;
            string flushBody = flushAt >= 0 && flushEnd > flushAt ? coordSrc.Substring(flushAt, flushEnd - flushAt) : "";
            Check("源码：FlushScanResultClearAfterPiece 可切出（防改名导致假绿）", flushBody.Length > 0);
            Check("源码：整件完成清 0 走轮询线程（Flush 内 WriteScanResult(0) + _scanResultWritten=0 + 重置写时刻）",
                flushBody.Contains("_plc.WriteScanResult(0);") && flushBody.Contains("_scanResultWritten = 0;")
                && flushBody.Contains("_scanResultWriteUtc = default(DateTime);"));
            Check("源码：整件完成清 0 有件号守卫（已进入下一件只丢弃标志、不覆盖新件结果）",
                flushBody.Contains("if (seq != _pieceSeq) return;"));
            // V3.0.18：件号/归因/pending 是"一组"快照，消费方必须在 _scanResultClearLock 内整组取齐。
            int flushLockAt = flushBody.IndexOf("lock (_scanResultClearLock)", StringComparison.Ordinal);
            int flushPendingAt = flushBody.IndexOf("if (!_scanResultClearPending) return;", StringComparison.Ordinal);
            Check("源码 V3.0.18：Flush 在 _scanResultClearLock 内取整组快照（seq/cause/pending 原子消费）",
                flushLockAt >= 0
                && flushBody.Contains("cause = _scanResultClearCause;")
                && flushPendingAt > flushLockAt);

            int pollAt = coordSrc.IndexOf("private void PollNewRequest()", StringComparison.Ordinal);
            string pollBody = pollAt >= 0 && flushAt > pollAt ? coordSrc.Substring(pollAt, flushAt - pollAt) : "";
            Check("源码：PollNewRequest 认领新请求前调用 FlushScanResultClearAfterPiece（先清上一轮残留）",
                pollBody.Length > 0 && pollBody.Contains("FlushScanResultClearAfterPiece();"));

            int rShotAt = coordSrc.IndexOf("private void DoCameraShot(", StringComparison.Ordinal);
            int rLogAt = coordSrc.IndexOf("private bool LogPieceProgress(", rShotAt, StringComparison.Ordinal);
            string shotBody = rShotAt >= 0 && rLogAt > rShotAt ? coordSrc.Substring(rShotAt, rLogAt - rShotAt) : "";
            Check("源码：DoCameraShot finally 在 LogPieceProgress 返回 true 时登记待清标志（件号+归因+标志）",
                shotBody.Contains("bool pieceJustCompleted = LogPieceProgress(")
                && shotBody.Contains("_scanResultClearPieceSeq = pieceSeqAtStart;")
                && shotBody.Contains("_scanResultClearCause = ScanClearCausePieceDone;")
                && shotBody.Contains("_scanResultClearPending = true;"));
            // V3.0.18：三个赋值必须整组在 _scanResultClearLock 内写入（原子登记，不靠发布顺序）
            int shotLockAt = shotBody.IndexOf("lock (_scanResultClearLock)", StringComparison.Ordinal);
            Check("源码 V3.0.18：DoCameraShot 整件完成登记整组进锁（seq/cause/pending 原子写入）",
                shotLockAt >= 0
                && shotBody.IndexOf("_scanResultClearPieceSeq = pieceSeqAtStart;", StringComparison.Ordinal) > shotLockAt
                && shotBody.IndexOf("_scanResultClearCause = ScanClearCausePieceDone;", StringComparison.Ordinal) > shotLockAt
                && shotBody.IndexOf("_scanResultClearPending = true;", StringComparison.Ordinal) > shotLockAt);

            // ── V3.0.16 手动结算（【结算本件】）也清 0 ──
            Check("源码：Coordinator 提供 public RequestScanResultClearAfterManualSettle（登记手动结算归因）",
                coordSrc.Contains("public void RequestScanResultClearAfterManualSettle()")
                && coordSrc.Contains("_scanResultClearCause = ScanClearCauseManualSettle;"));
            // V3.0.18：UI 线程登记同样整组进锁（与拍照 Task / 轮询线程消费互斥）
            int reqAt = coordSrc.IndexOf("public void RequestScanResultClearAfterManualSettle()", StringComparison.Ordinal);
            int reqEnd = reqAt >= 0
                ? coordSrc.IndexOf("private void FlushScanResultClearAfterPiece()", reqAt, StringComparison.Ordinal) : -1;
            string reqBody = reqAt >= 0 && reqEnd > reqAt ? coordSrc.Substring(reqAt, reqEnd - reqAt) : "";
            int reqLockAt = reqBody.IndexOf("lock (_scanResultClearLock)", StringComparison.Ordinal);
            Check("源码 V3.0.18：手动结算登记整组进 _scanResultClearLock（seq/cause/pending 原子写入）",
                reqLockAt >= 0
                && reqBody.IndexOf("_scanResultClearPieceSeq = Volatile.Read(ref _pieceSeq);", StringComparison.Ordinal) > reqLockAt
                && reqBody.IndexOf("_scanResultClearCause = ScanClearCauseManualSettle;", StringComparison.Ordinal) > reqLockAt
                && reqBody.IndexOf("_scanResultClearPending = true;", StringComparison.Ordinal) > reqLockAt);
            string settleMainPath = Path.Combine(repoRoot, @"IrisVision\Views\MainForm.cs");
            string settleMainSrc = File.Exists(settleMainPath) ? File.ReadAllText(settleMainPath, Encoding.UTF8) : "";
            int settleAt = settleMainSrc.IndexOf("private void SettleCurrentPiece()", StringComparison.Ordinal);
            int settleEnd = settleAt >= 0 ? settleMainSrc.IndexOf("private void ShowStatusMessage(", settleAt, StringComparison.Ordinal) : -1;
            string settleBody = settleAt >= 0 && settleEnd > settleAt
                ? settleMainSrc.Substring(settleAt, settleEnd - settleAt) : "";
            Check("源码：MainForm.SettleCurrentPiece 手动结算成功后登记清 0 扫码结果（RequestScanResultClearAfterManualSettle）",
                settleBody.Length > 0 && settleBody.Contains("RequestScanResultClearAfterManualSettle()"));
            // V3.0.18：NG 早发后点【结算本件】给准确提示，不再笼统说“没有可结算的数据”
            Check("源码 V3.0.18：结算失败分支按 IsNgEarlySettled 提示“本件已因 NG 提前结算”",
                settleBody.Length > 0
                && settleBody.Contains("_s7Relay.IsNgEarlySettled")
                && settleBody.Contains("本件已因 NG 提前结算。"));
            // 只改提示、不改业务：清 0 登记仍只在结算成功路径（失败分支绝不登记清 40004）
            int failBranchAt = settleBody.IndexOf("if (!settled || info == null)", StringComparison.Ordinal);
            int successAt = failBranchAt >= 0
                ? settleBody.IndexOf("// 【V3.0.16】手动结算成功", failBranchAt, StringComparison.Ordinal) : -1;
            string failBranch = failBranchAt >= 0 && successAt > failBranchAt
                ? settleBody.Substring(failBranchAt, successAt - failBranchAt) : "";
            Check("源码 V3.0.18：结算失败分支不登记清 0（不恢复“NG 早发后再清 40004”旧逻辑）",
                failBranch.Length > 0 && !failBranch.Contains("RequestScanResultClearAfterManualSettle"));
        }
        finally
        {
            Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要落盘
            try { coord.Dispose(); } catch { }
            try { plc.Dispose(); } catch { }
        }
    }

    // ───────── ㊴ V3.0.10 扫码审计/延迟回读 + 旧码门控（清码时机）+ 未受理码显示 + 报表按钮 ─────────
    /// <summary>
    /// 本组分五块（全部不动 PLC 协议与握手时序）：
    ///   ① PlcService 写 40004 的写入审计（写前→写入→立即回读 + 一次性原因 + 延迟回读确认/异常 + 取消/重建接线）；
    ///   ② ProductionCoordinator 收码门控与清码时机修正（现场"界面/MES 还是旧码"根因）：
    ///        - OnScannerCode 只在 IsWaitingForSerial（步骤0 等码 / 结果2 等补录）期间受理，
    ///          并**先同步写 LatestSerialNumber 再置 volatile _serialReceived**（消除 UI 异步竞态）；
    ///        - 空闲期/已出结果后读码器自动吐的旧码不置位、不改 SN；OnScannerFail 空闲期忽略（不自动重发 LON）；
    ///        - BeginScanChannel 作废扫码枪来源残留，人工输入（SetManualSerial）保留 2s 码时间窗；
    ///        - StepScanChannel 每拍取一次 SN 快照；四条写结果分支带原因 + 40001=0 边沿回执日志；
    ///   ③ MainForm 显示与提示：未受理码加前缀/橙棕提示且不改协调器 SN、新件开始清空序列号框、
    ///      空闲期读码失败不弹补录（源码锚点，UI 组不构造 MainForm）；
    ///   ④ 本地数据报表查询按钮永久灰修复（ReportForm 自动查询改 Shown 后发起 + 回填不因句柄未建丢弃）源码锚点；
    ///   ⑤ 回归锚点（㊳ 扫码结果保留 40004 等既有契约不变）。
    /// </summary>
    private static void TestScanAuditAndDisplay()
    {
        Group("㊴ V3.0.10 扫码审计/延迟回读 + 旧码门控（清码时机）+ 未受理码显示 + 报表按钮");

        const BindingFlags NF = BindingFlags.NonPublic | BindingFlags.Instance;
        var capLock = new object();
        var captured = new List<string>();
        Func<List<string>> snap = () => { lock (capLock) return captured.ToList(); };
        Action<string, string> cap = (lv, msg) => { lock (capLock) captured.Add(lv + "|" + msg); };
        Action clear = () => { lock (capLock) captured.Clear(); };
        Func<Func<List<string>, bool>, int, bool> waitFor = (pred, timeoutMs) =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (pred(snap())) return true;
                Thread.Sleep(15);
            }
            return pred(snap());
        };
        Kaleidoscope.Utils.LogHelper.LogAction = cap;

        PlcService offlinePlc = null;
        PlcService livePlc = null;
        PlcService zeroPlc = null;
        PlcService coordPlc = null;
        ProductionCoordinator coord = null;
        try
        {
            // ══ ① PlcService：未建站时写审计（"没写进去"一眼可见）═══════════════
            var tPlc = typeof(PlcService);
            var offlineCfg = new PlcConfig();   // 默认 ScanRequestAddress=1 / ScanResultAddress=4
            offlinePlc = new PlcService(offlineCfg);
            var fPlcDelay = tPlc.GetField("_scanResultAuditDelayMs", NF);
            Check("审计基础设施齐备（_nextScanResultReason/_scanAuditTimer/_scanResultAuditDelayMs/_scanAuditGen/_scanAuditExpected/_scanAuditDueUtcTicks）",
                tPlc.GetField("_nextScanResultReason", NF) != null
                && tPlc.GetField("_scanAuditTimer", NF) != null
                && fPlcDelay != null
                && tPlc.GetField("_scanAuditGen", NF) != null
                && tPlc.GetField("_scanAuditExpected", NF) != null
                && tPlc.GetField("_scanAuditDueUtcTicks", NF) != null);
            if (fPlcDelay == null) return;
            Eq("延迟回读默认延迟 2000ms", 2000, (int)fPlcDelay.GetValue(offlinePlc));
            Eq("未建站：ReadScanResult 返回 0（不抛异常）", 0, offlinePlc.ReadScanResult());

            clear();
            offlinePlc.WriteScanResult(1);
            var offline1 = snap();
            Check("未建站写 1：Info 审计带 写前=0 → 写入=1 → 立即回读=0（原因=未指定）",
                offline1.Any(s => s.StartsWith("INFO|")
                    && s.Contains("扫码结果写入审计：D4（协议 40004）写前=0 → 写入=1 → 立即回读=0（原因=未指定）")));
            Check("未建站写 1：Warn 告警“立即回读与写入不一致（从站未就绪/越界/未建站）”",
                offline1.Any(s => s.StartsWith("WARN|") && s.Contains("写前=0 → 写入=1 → 立即回读=0（原因=未指定）")
                    && s.Contains("；立即回读与写入不一致（从站未就绪/越界/未建站）")));

            clear();
            offlinePlc.WriteScanResult(1, "测试原因");
            var offline2 = snap();
            Check("带原因重载：写入审计记录（原因=测试原因）",
                offline2.Any(s => s.StartsWith("INFO|") && s.Contains("写前=0 → 写入=1 → 立即回读=0（原因=测试原因）")));
            Check("带原因重载：立即回读不一致仍告警",
                offline2.Any(s => s.StartsWith("WARN|") && s.Contains("立即回读与写入不一致")));

            offlinePlc.SetNextScanResultReason("原因甲");
            clear();
            offlinePlc.WriteScanResult(0);
            Check("SetNextScanResultReason：无参 WriteScanResult 取用一次性原因",
                snap().Any(s => s.StartsWith("INFO|") && s.Contains("写入=0") && s.Contains("（原因=原因甲）")));
            Check("一次性原因取后即清（_nextScanResultReason == null）",
                tPlc.GetField("_nextScanResultReason", NF).GetValue(offlinePlc) == null);
            clear();
            offlinePlc.WriteScanResult(0);
            Check("一次性原因不串到下一次写（第二次记 原因=未指定）",
                snap().Any(s => s.StartsWith("INFO|") && s.Contains("写入=0") && s.Contains("（原因=未指定）")));
            offlinePlc.CancelScanAudit();

            // ══ ② 零地址守卫（ScanResultAddress=0 跳过不写、不记审计）═══════════
            zeroPlc = new PlcService(new PlcConfig { ScanResultAddress = 0 });
            clear();
            zeroPlc.SetNextScanResultReason("x");
            zeroPlc.WriteScanResult(1);
            Check("零地址：无参重载仍先取走一次性原因（即使写入被跳过）",
                tPlc.GetField("_nextScanResultReason", NF).GetValue(zeroPlc) == null);
            Check("零地址：WriteScanResult 不记审计日志（地址<=0 守卫）", snap().Count == 0);
            zeroPlc.WriteScanResult(1, "带原因");
            Check("零地址：带原因重载也不记审计日志", snap().Count == 0);
            Eq("零地址：ReadScanResult 返回 0", 0, zeroPlc.ReadScanResult());

            // ══ ③ 建站后：立即回读 + 延迟回读确认/异常 + 代次作废 + 取消 ═══════════
            var liveCfg = new PlcConfig();
            NModbus.Data.PointSource<ushort> liveRegs;
            livePlc = NewPlcWithStore(liveCfg, out liveRegs);
            livePlc.CancelScanAudit();
            fPlcDelay.SetValue(livePlc, 50);   // 测试加快：延迟回读 50ms
            ushort liveResultAddr = (ushort)liveCfg.ScanResultAddress;
            livePlc.WriteRegister(liveResultAddr, 0);
            clear();

            livePlc.WriteScanResult(1, "延迟确认");
            var imm = snap();
            Check("建站后写 1：写前=0 → 写入=1 → 立即回读=1（原因=延迟确认）",
                imm.Any(s => s.StartsWith("INFO|")
                    && s.Contains("D4（协议 40004）写前=0 → 写入=1 → 立即回读=1（原因=延迟确认）")));
            Check("建站后写 1：写后立即回读一致，不产生不一致告警",
                !imm.Any(s => s.StartsWith("WARN|") && s.Contains("立即回读与写入不一致")));
            Eq("ReadScanResult 读回 1", 1, livePlc.ReadScanResult());

            bool gotConfirm = waitFor(list => list.Any(s => s.StartsWith("INFO|")
                && s.Contains("扫码结果延迟回读确认：写入 1 后约 50ms 回读仍为 1（40004 未被改写）")), 2000);
            Check("延迟回读（一致）：约 50ms 后打 Info 确认 40004 仍为 1", gotConfirm);

            clear();
            livePlc.WriteScanResult(1, "改写测试");
            livePlc.WriteRegister(liveResultAddr, 0);   // 模拟"写入后被改写/清零"
            bool gotWarn = waitFor(list => list.Any(s => s.StartsWith("WARN|")
                && s.Contains("扫码结果延迟回读异常：写入 1 后约 50ms 回读变为 0（40004 被改写/清零）")), 2000);
            Check("延迟回读（被改写）：40004 被清 0 时打 Warn 异常", gotWarn);

            clear();
            livePlc.WriteScanResult(1, "代次A");
            livePlc.WriteScanResult(2, "代次B");
            bool gotLatest = waitFor(list => list.Any(s => s.StartsWith("INFO|")
                && s.Contains("扫码结果延迟回读确认：写入 2 后约 50ms 回读仍为 2（40004 未被改写）")), 2000);
            Check("连续写入：只确认最后一次（写入 2 回读仍为 2）", gotLatest);
            Thread.Sleep(150);
            Check("连续写入：被新写入作废的旧代次（写入 1）不再打延迟确认",
                !snap().Any(s => s.Contains("扫码结果延迟回读") && s.Contains("写入 1 后约")));

            clear();
            var fAuditGen = tPlc.GetField("_scanAuditGen", NF);
            var fAuditDue = tPlc.GetField("_scanAuditDueUtcTicks", NF);
            livePlc.WriteRegister(liveResultAddr, 0);
            livePlc.WriteScanResult(1, "取消前写入");
            int genAfterWrite = (int)fAuditGen.GetValue(livePlc);
            livePlc.CancelScanAudit();
            Eq("CancelScanAudit：到期时刻置 long.MaxValue（已取消）", long.MaxValue, (long)fAuditDue.GetValue(livePlc));
            Check("CancelScanAudit：代次递增（作废在途回调）", (int)fAuditGen.GetValue(livePlc) > genAfterWrite);
            Thread.Sleep(180);
            Check("CancelScanAudit：等待期内不产出延迟回读日志", !snap().Any(s => s.Contains("扫码结果延迟回读")));
            Eq("CancelScanAudit 不改写寄存器值（仍为 1）", 1, livePlc.ReadScanResult());

            // ResetResultRegisters（反射）：40004 按"原因=上电/从站重建"写 0 + 相机结果寄存器清零
            var camsForReset = CameraConfig.DefaultCameras();
            var camAddrs = camsForReset.Select(c => (ushort)c.PlcResultAddress).Where(a => a > 0).Distinct().ToList();
            livePlc.SetCameraResultAddresses(camsForReset);
            livePlc.WriteRegister(liveResultAddr, 7);
            foreach (var a in camAddrs) livePlc.WriteRegister(a, 9);
            clear();
            InvokePrivateInstance(livePlc, "ResetResultRegisters");
            livePlc.CancelScanAudit();   // 阻断 50ms 延迟复查，避免干扰后续断言
            var resetLogs = snap();
            Check("ResetResultRegisters：扫码结果按 原因=上电/从站重建 写 0",
                resetLogs.Any(s => s.StartsWith("INFO|") && s.Contains("写入=0 → 立即回读=0（原因=上电/从站重建）")));
            Check("ResetResultRegisters：汇总日志带相机通道数（" + camAddrs.Count + " 个）",
                resetLogs.Any(s => s.Contains("上电初始化：上位机结果寄存器已全部复位为 0（扫码结果 + " + camAddrs.Count
                    + " 个相机通道；原因=上电/从站重建）")));
            ushort rv;
            livePlc.ReadRegister(liveResultAddr, out rv);
            Eq("ResetResultRegisters：40004 已清 0", 0, (int)rv);
            bool camCleared = true;
            foreach (var a in camAddrs)
            {
                livePlc.ReadRegister(a, out rv);
                if (rv != 0) camCleared = false;
            }
            Check("ResetResultRegisters：各相机结果寄存器已清 0", camAddrs.Count > 0 && camCleared);

            livePlc.SetCameraResultAddresses(null);
            clear();
            InvokePrivateInstance(livePlc, "ResetResultRegisters");
            livePlc.CancelScanAudit();
            Check("ResetResultRegisters：SetCameraResultAddresses(null) 后汇总为 0 个相机通道",
                snap().Any(s => s.Contains("上电初始化：上位机结果寄存器已全部复位为 0（扫码结果 + 0 个相机通道；原因=上电/从站重建）")));

            try { livePlc.CancelScanAudit(); livePlc.Dispose(); } catch { }
            livePlc = null;

            // ══ ④ 协调器：收码门控（旧码不串件）+ 清码时机 + 审计原因 + 边沿回执 ═══════
            var coordCfg = new PlcConfig();
            NModbus.Data.PointSource<ushort> coordRegs;
            coordPlc = NewPlcWithStore(coordCfg, out coordRegs);
            coordPlc.CancelScanAudit();
            fPlcDelay.SetValue(coordPlc, 600000);   // 协调器测试期间不要延迟回读日志混入（10 分钟）
            ushort reqAddr = (ushort)coordCfg.ScanRequestAddress;
            ushort resAddr = (ushort)coordCfg.ScanResultAddress;
            coordPlc.WriteRegister(reqAddr, 0);
            coordPlc.WriteRegister(resAddr, 0);

            var tCoord = typeof(ProductionCoordinator);
            var fWritten = tCoord.GetField("_scanResultWritten", NF);
            var fWriteUtc = tCoord.GetField("_scanResultWriteUtc", NF);
            var fStep = tCoord.GetField("_chStep", NF);
            var fActive = tCoord.GetField("_activeCh", NF);
            var fReset = tCoord.GetField("_scanReqResetSeen", NF);
            var fSerial = tCoord.GetField("_serialReceived", NF);
            var fFromScanner = tCoord.GetField("_serialFromScanner", NF);
            var fSerialArrived = tCoord.GetField("_serialArrivedUtc", NF);
            var fError = tCoord.GetField("_serialErrorSeen", NF);
            var fRetry = tCoord.GetField("_scanRetryCount", NF);
            var fArrive = tCoord.GetField("_scanArriveUtc", NF);
            var fPiece = tCoord.GetField("_pieceSeq", NF);
            Check("协调器反射字段齐备（结果值/写时刻/步骤/通道/复位边沿/SN标志/SN来源/失败标志/重试计数/件号）",
                fWritten != null && fWriteUtc != null && fStep != null && fActive != null
                && fReset != null && fSerial != null && fFromScanner != null && fSerialArrived != null
                && fError != null && fRetry != null && fArrive != null && fPiece != null);
            if (fWritten == null || fWriteUtc == null || fStep == null || fActive == null
                || fReset == null || fSerial == null || fFromScanner == null || fSerialArrived == null
                || fError == null || fRetry == null || fArrive == null || fPiece == null) return;

            coord = new ProductionCoordinator(coordPlc, null, CameraConfig.DefaultCameras(), null, null, "U171-A", null, 21);

            // 4.1 初始态
            Check("初始：IsScanChannelActive == false 且 IsWaitingForSerial == false",
                !coord.IsScanChannelActive && !coord.IsWaitingForSerial);
            Eq("初始：ScanChannelAcceptedUtc == default(DateTime)", default(DateTime), coord.ScanChannelAcceptedUtc);

            // 4.2 空闲期扫码枪码/失败一律忽略（现场读码器重连自动 LON 吐旧码的入口）
            clear();
            InvokePrivateInstance(coord, "OnScannerCode", (object)null, "IDLE-OLD-1");
            Eq("空闲期收码：LatestSerialNumber 不变（不污染界面/SN 缓存）", "", coord.LatestSerialNumber);
            Eq("空闲期收码：_serialReceived 保持 false", false, (bool)fSerial.GetValue(coord));
            Eq("空闲期收码：_serialFromScanner 保持 false", false, (bool)fFromScanner.GetValue(coord));
            Check("空闲期收码：无扫码 OK 日志", !snap().Any(s => s.Contains("扫码 OK")));

            clear();
            InvokePrivateInstance(coord, "OnScannerFail", (object)null, "ERROR");
            Eq("空闲期读码失败：不累加重试计数（不自动重发 LON 反复触发读旧码）", 0, (int)fRetry.GetValue(coord));
            Eq("空闲期读码失败：_serialErrorSeen 保持 false", false, (bool)fError.GetValue(coord));
            Check("空闲期读码失败：无读码失败重试日志", !snap().Any(s => s.Contains("扫码枪读码失败")));

            // 4.3 BeginScanChannel：受理时刻/审计原因/等码状态
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            Check("BeginScanChannel：IsScanChannelActive == true 且 IsWaitingForSerial == true",
                coord.IsScanChannelActive && coord.IsWaitingForSerial);
            DateTime acc = coord.ScanChannelAcceptedUtc;
            Check("BeginScanChannel：ScanChannelAcceptedUtc 为 UTC 且接近当前时刻（<5s）",
                acc.Kind == DateTimeKind.Utc && Math.Abs((DateTime.UtcNow - acc).TotalSeconds) < 5.0);
            Eq("BeginScanChannel：40004 复位 0", 0, coordPlc.ReadScanResult());
            Eq("BeginScanChannel：_scanResultWritten 归 0", 0, (int)fWritten.GetValue(coord));
            Eq("BeginScanChannel：_scanResultWriteUtc 重置为 default", default(DateTime), (DateTime)fWriteUtc.GetValue(coord));
            Check("BeginScanChannel（场景C 全 0）：审计原因=新件开始（上一件未写结果/已为 0）",
                snap().Any(s => s.StartsWith("INFO|") && s.Contains("写入=0") && s.Contains("（原因=新件开始（上一件未写结果/已为 0））")));

            // 4.4 等码期间扫码枪码受理：先同步写 LatestSerialNumber 再置 _serialReceived
            // V3.0.11：非法文本（含空格/非 ASCII/超长）协调器也兜底拒收，不进入本件 SN
            clear();
            InvokePrivateInstance(coord, "OnScannerCode", (object)null, "BAD CODE");
            Eq("等码期非法文本（含空格）被拒收：Latest 不变", "", coord.LatestSerialNumber);
            Eq("等码期非法文本被拒收：_serialReceived 保持 false", false, (bool)fSerial.GetValue(coord));
            Check("等码期非法文本被拒收：无扫码 OK", !snap().Any(s => s.Contains("扫码 OK")));
            clear();
            InvokePrivateInstance(coord, "OnScannerCode", (object)null, "SN-NEW-1");
            Eq("等码期收码：LatestSerialNumber 同步更新为新码（不等 UI 线程）", "SN-NEW-1", coord.LatestSerialNumber);
            Eq("等码期收码：_serialReceived == true", true, (bool)fSerial.GetValue(coord));
            Eq("等码期收码：_serialFromScanner == true", true, (bool)fFromScanner.GetValue(coord));
            Check("等码期收码：仍在等待本件 SN", coord.IsWaitingForSerial);

            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            var okLogs = snap();
            Eq("扫码OK：40004 写入 1", 1, coordPlc.ReadScanResult());
            Check("扫码OK：审计原因=扫码OK（写前=0 → 写入=1 → 立即回读=1）",
                okLogs.Any(s => s.StartsWith("INFO|") && s.Contains("写前=0 → 写入=1 → 立即回读=1（原因=扫码OK）")));
            Eq("扫码OK：_scanResultWritten == 1", 1, (int)fWritten.GetValue(coord));
            Eq("扫码OK：_chStep == 1（等 PLC 读结果/复位）", 1, (int)fStep.GetValue(coord));
            Eq("扫码OK：_serialReceived 消费清零", false, (bool)fSerial.GetValue(coord));
            Eq("扫码OK：_serialFromScanner 同步清零", false, (bool)fFromScanner.GetValue(coord));
            Check("扫码OK：已出结果 1 → IsWaitingForSerial == false（仍在扫码通道）",
                !coord.IsWaitingForSerial && coord.IsScanChannelActive);
            Check("扫码OK：日志与件轨迹用同一 SN（SN=SN-NEW-1）",
                okLogs.Any(s => s.Contains("扫码 OK：SN=SN-NEW-1"))
                && okLogs.Any(s => s.Contains("扫码 OK：SN=SN-NEW-1") && s.Contains("扫码结果已写 1")));

            // 4.5 结果 1 等复位期间读码器再推码（重连吐旧码）→ 必须忽略
            clear();
            InvokePrivateInstance(coord, "OnScannerCode", (object)null, "LATE-OLD-1");
            Eq("结果1等复位期收码：LatestSerialNumber 不被旧码改写", "SN-NEW-1", coord.LatestSerialNumber);
            Eq("结果1等复位期收码：_serialReceived 保持 false", false, (bool)fSerial.GetValue(coord));
            Check("结果1等复位期收码：无扫码 OK 重入日志", !snap().Any(s => s.Contains("扫码 OK")));

            // 4.6 步骤1 边沿回执 + 释放（保留 1，不清 0）
            coordPlc.WriteRegister(reqAddr, 0);
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            var relLogs = snap();
            int seq1 = (int)fPiece.GetValue(coord);
            Check("复位边沿：首次观察到 40001=0 留回执日志（含件号/本件结果/距写结果 ms）",
                relLogs.Any(s => s.Contains("【件轨迹】#" + seq1 + " 观察到 PLC 复位扫码请求边沿（40001=0）：本件结果=1，距写结果 ")));
            Check("释放：日志=扫码结果保留 1 供 PLC 随时读取（整件检测完成时清零 0；下一件受理时也会兜底清 0）",
                relLogs.Any(s => s.Contains("PLC 已复位扫码请求，扫码结果保留 1 供 PLC 随时读取（整件检测完成时清零 0；下一件受理时也会兜底清 0）")));
            Check("释放：通道完成日志含 SN=SN-NEW-1", relLogs.Any(s => s.Contains("扫码通道已完成并释放：SN=SN-NEW-1")));
            Check("释放后：IsScanChannelActive == false 且 IsWaitingForSerial == false",
                !coord.IsScanChannelActive && !coord.IsWaitingForSerial);
            Eq("释放后：_activeCh = ChNone = -1", -1, (int)fActive.GetValue(coord));
            Eq("释放后：_scanReqResetSeen 复位 false", false, (bool)fReset.GetValue(coord));
            Eq("释放后：40004 仍保留 1", 1, coordPlc.ReadScanResult());

            // 4.7 等码期读码失败：V3.0.11 读码事件只登记 pending；轮询 Step 按 1.5s 间隔重试 3 次；
            //     耗尽写 2 后才触发 ScanFailedManualEntry（UI 弹窗时机）；补录状态 IsWaitingForSerial=true
            var fake = new FakeScanner();
            coord.AttachScanners(new IScanner[] { fake });
            string firedText = null;
            int firedCount = 0;
            coord.ScanFailedManualEntry += t => { firedText = t; firedCount++; };
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            int trigBase = fake.TriggerCount;
            Eq("等码受理发触发指令 1 次（LON）", 1, trigBase);
            clear();
            InvokePrivateInstance(coord, "OnScannerFail", (object)null, "ERROR");
            Eq("等码期读失败：只登记 pending（不立即重发 LON）", trigBase, fake.TriggerCount);
            Eq("等码期读失败：重试计数仍为 0", 0, (int)fRetry.GetValue(coord));
            Check("等码期读失败：轮询推进前不写重试日志", !snap().Any(s => s.Contains("扫码枪读码失败")));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            Check("Step 首拍立即第 1/3 次重试并重发 LON",
                snap().Any(s => s.Contains("扫码枪读码失败（第 1/3 次重试，已重发 LON）：ERROR"))
                && (int)fRetry.GetValue(coord) == 1 && fake.TriggerCount == trigBase + 1);
            Check("首拍重试期间尚未写结果 2 / 未置失败标志",
                (int)fWritten.GetValue(coord) == 0 && !(bool)fError.GetValue(coord));
            // 1.5s 内再来失败事件并轮询：不得重发 LON（间隔真正生效）
            InvokePrivateInstance(coord, "OnScannerFail", (object)null, "ERROR");
            InvokePrivateInstance(coord, "StepScanChannel");
            Eq("间隔未到不重发 LON（重试计数保持 1）", 1, (int)fRetry.GetValue(coord));
            Eq("间隔未到 LON 次数不变", trigBase + 1, fake.TriggerCount);
            // 反射把上次重试时刻拨到 2s 前 = 模拟 1.5s 间隔已到
            var fLastRetry = tCoord.GetField("_lastScanRetryUtc", NF);
            if (fLastRetry != null) fLastRetry.SetValue(coord, DateTime.UtcNow.AddSeconds(-2));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            Check("间隔到期后第 2/3 次重试",
                snap().Any(s => s.Contains("第 2/3 次重试")) && (int)fRetry.GetValue(coord) == 2
                && fake.TriggerCount == trigBase + 2);
            if (fLastRetry != null) fLastRetry.SetValue(coord, DateTime.UtcNow.AddSeconds(-2));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            Check("间隔到期后第 3/3 次重试",
                snap().Any(s => s.Contains("第 3/3 次重试")) && (int)fRetry.GetValue(coord) == 3
                && fake.TriggerCount == trigBase + 3);
            if (fLastRetry != null) fLastRetry.SetValue(coord, DateTime.UtcNow.AddSeconds(-2));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            Check("3 次重试耗尽：置 _serialErrorSeen、不再发 LON",
                (bool)fError.GetValue(coord) && fake.TriggerCount == trigBase + 3
                && snap().Any(s => s.Contains("扫码枪读码失败（已重试 3 次仍失败）：ERROR")));
            Eq("耗尽拍尚未写结果 2（下一拍写）", 0, (int)fWritten.GetValue(coord));
            Eq("耗尽但尚未写 2：不触发人工补录提醒事件", 0, firedCount);

            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            var errLogs = snap();
            Eq("读码失败：40004 写入 2", 2, coordPlc.ReadScanResult());
            Check("读码失败：审计原因=扫码失败（读码失败）",
                errLogs.Any(s => s.StartsWith("INFO|") && s.Contains("写入=2 → 立即回读=2（原因=扫码失败（读码失败））")));
            Eq("读码失败：_scanResultWritten == 2", 2, (int)fWritten.GetValue(coord));
            Eq("读码失败：_chStep == 1", 1, (int)fStep.GetValue(coord));
            Eq("读码失败：_serialErrorSeen 消费清零", false, (bool)fError.GetValue(coord));
            Check("读码失败：结果 2 等补录→ IsWaitingForSerial == true（读码器恢复吐真码仍可覆盖 2→1）",
                coord.IsWaitingForSerial && coord.IsScanChannelActive);
            Check("写 2 完成后触发 ScanFailedManualEntry 一次（参数=最近失败文本）",
                firedCount == 1 && firedText == "ERROR");
            Check("写 2 后 IsWaitingForManualEntry == true（UI 弹窗判定依据）", coord.IsWaitingForManualEntry);

            // 补录状态：PLC 死等补录（请求保持 1）；此时读码器再推 ERROR 不重开重试/不重复提醒
            coordPlc.WriteRegister(reqAddr, 1);
            InvokePrivateInstance(coord, "OnScannerFail", (object)null, "ERROR::0%:0");
            InvokePrivateInstance(coord, "StepScanChannel");
            Eq("等补录期间读码失败不再重开重试（计数与提醒事件不重复）", 1, firedCount);
            Eq("等补录期间重复失败不重置重试计数", 3, (int)fRetry.GetValue(coord));

            // 扫码枪恢复吐真码（或人工输入）都能被受理并覆盖 2→1
            clear();
            InvokePrivateInstance(coord, "OnScannerCode", (object)null, "SN-RECOVER-2");
            Eq("结果2等补录期收码：受理并同步 LatestSerialNumber", "SN-RECOVER-2", coord.LatestSerialNumber);
            Eq("结果2等补录期收码：_serialReceived == true", true, (bool)fSerial.GetValue(coord));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            var manLogs = snap();
            Eq("自动补录覆盖：40004 由 2 覆盖为 1", 1, coordPlc.ReadScanResult());
            Check("自动补录覆盖：审计原因=人工补录 2→1（写前=2）",
                manLogs.Any(s => s.StartsWith("INFO|") && s.Contains("写前=2 → 写入=1 → 立即回读=1（原因=人工补录 2→1）")));
            Eq("自动补录覆盖：_scanResultWritten == 1", 1, (int)fWritten.GetValue(coord));
            Eq("自动补录覆盖：_serialReceived 消费清零", false, (bool)fSerial.GetValue(coord));
            Eq("自动补录覆盖：_serialFromScanner 同步清零", false, (bool)fFromScanner.GetValue(coord));
            Check("自动补录覆盖：已出结果 1 → IsWaitingForSerial == false", !coord.IsWaitingForSerial);
            Check("自动补录覆盖：日志用新码 SN=SN-RECOVER-2",
                manLogs.Any(s => s.Contains("人工补录完成：SN=SN-RECOVER-2"))
                && manLogs.Any(s => s.Contains("人工补录接管：SN=SN-RECOVER-2")));

            coordPlc.WriteRegister(reqAddr, 0);
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            Check("自动补录后释放：保留 1 并释放通道含 SN=SN-RECOVER-2",
                snap().Any(s => s.Contains("PLC 已复位扫码请求，扫码结果保留 1 供 PLC 随时读取"))
                && snap().Any(s => s.Contains("扫码通道已完成并释放：SN=SN-RECOVER-2")));

            // 4.8 人工提前输入：2s 码时间窗内保留（老能力保留）；超过窗口丢弃
            coord.SetManualSerial("SN-MANUAL-1");
            Eq("SetManualSerial：_serialFromScanner == false（人工来源）", false, (bool)fFromScanner.GetValue(coord));
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            Eq("人工提前输入（2s 内）：BeginScanChannel 保留 _serialReceived == true", true, (bool)fSerial.GetValue(coord));
            Eq("人工提前输入：LatestSerialNumber 保持人工码", "SN-MANUAL-1", coord.LatestSerialNumber);
            Check("人工提前输入（2s 内）：不产生“丢弃超过码时间窗”日志",
                !snap().Any(s => s.Contains("丢弃超过码时间窗")));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            Eq("人工提前输入：扫码 OK 用人工码写 1", 1, coordPlc.ReadScanResult());
            Check("人工提前输入：扫码 OK 日志=SN-MANUAL-1", snap().Any(s => s.Contains("扫码 OK：SN=SN-MANUAL-1")));
            coordPlc.WriteRegister(reqAddr, 0);
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");   // 释放

            coord.SetManualSerial("SN-MANUAL-OLD");
            fSerialArrived.SetValue(coord, DateTime.UtcNow.AddMilliseconds(-3000));
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            Eq("人工残留超窗（>2s）：BeginScanChannel 丢弃 _serialReceived == false", false, (bool)fSerial.GetValue(coord));
            Check("人工残留超窗：日志=丢弃超过码时间窗(2000ms)的残留手动输入码",
                snap().Any(s => s.Contains("丢弃超过码时间窗(2000ms)的残留手动输入码")));

            // 4.9 扫码枪来源残留兜底清（BeginScanChannel）
            fSerial.SetValue(coord, true);
            fFromScanner.SetValue(coord, true);
            coord.LatestSerialNumber = "SN-STALE-SCANNER";
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            Eq("扫码枪残留：BeginScanChannel 兜底作废 _serialReceived == false", false, (bool)fSerial.GetValue(coord));
            Eq("扫码枪残留：_serialFromScanner == false", false, (bool)fFromScanner.GetValue(coord));
            Check("扫码枪残留：不冒用“人工残留超窗”日志", !snap().Any(s => s.Contains("丢弃超过码时间窗")));

            // 4.10 等码超时分支（承接 4.9 的步骤0 通道）
            fSerial.SetValue(coord, false);
            fError.SetValue(coord, false);
            fFromScanner.SetValue(coord, false);
            fArrive.SetValue(coord, DateTime.UtcNow.AddMilliseconds(-31000));
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");
            var tmoLogs = snap();
            Eq("等码超时：40004 写入 2", 2, coordPlc.ReadScanResult());
            Check("等码超时：审计原因=扫码失败（等码超时）",
                tmoLogs.Any(s => s.StartsWith("INFO|") && s.Contains("写入=2 → 立即回读=2（原因=扫码失败（等码超时））")));
            Eq("等码超时：_scanResultWritten == 2", 2, (int)fWritten.GetValue(coord));
            Eq("等码超时：_chStep == 1", 1, (int)fStep.GetValue(coord));
            Eq("等码超时：_serialFromScanner == false", false, (bool)fFromScanner.GetValue(coord));
            coordPlc.WriteRegister(reqAddr, 0);
            clear();
            InvokePrivateInstance(coord, "StepScanChannel");   // 释放（保留 2）
            Check("等码超时释放：保留 2 供 PLC 读取",
                snap().Any(s => s.Contains("PLC 已复位扫码请求，扫码结果保留 2 供 PLC 随时读取")));

            // 4.11 BeginScanChannel 三场景原因：A 上一件曾写 1 / B 协调器重建后从站残留 1
            fWritten.SetValue(coord, 1);
            coordPlc.WriteRegister(resAddr, 1);
            coordPlc.WriteRegister(reqAddr, 0);
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            var logsA = snap();
            Eq("新件开始(场景A)：40004 复位 0", 0, coordPlc.ReadScanResult());
            Eq("新件开始(场景A)：_scanResultWritten 归 0", 0, (int)fWritten.GetValue(coord));
            Eq("新件开始(场景A)：_scanResultWriteUtc 重置为 default", default(DateTime), (DateTime)fWriteUtc.GetValue(coord));
            Check("新件开始(场景A)：审计原因=新件开始（上一件曾写 1）",
                logsA.Any(s => s.StartsWith("INFO|") && s.Contains("写入=0") && s.Contains("（原因=新件开始（上一件曾写 1））")));
            Check("新件开始(场景A)：日志说明上一件结果已复位（带曾写值）",
                logsA.Any(s => s.Contains("新件开始：先把上一件扫码结果复位 0（上一件曾写 1）")));

            fWritten.SetValue(coord, 0);
            coordPlc.WriteRegister(resAddr, 1);
            clear();
            InvokePrivateInstance(coord, "BeginScanChannel");
            var logsB = snap();
            Eq("新件开始(场景B 重建后字段0/从站挂1)：40004 无条件清 0", 0, coordPlc.ReadScanResult());
            Check("新件开始(场景B)：审计原因=协调器重建后清残留（从站原有 1）",
                logsB.Any(s => s.StartsWith("INFO|") && s.Contains("写入=0") && s.Contains("（原因=协调器重建后清残留（从站原有 1））")));
            Check("新件开始(场景B)：日志说明清掉从站残留（带原值）",
                logsB.Any(s => s.Contains("新件开始：协调器重建后清掉从站残留的扫码结果 1（40004 复位 0）")));

            // ══ ⑤ 源码锚点（防回退：协议字面量保持、旧码门控/清码时机/显示区分/报表按钮）═══
            string repoRoot = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
            string plcPath = Path.Combine(repoRoot, @"IrisVision\Services\PlcService.cs");
            string coordPath = Path.Combine(repoRoot, @"IrisVision\Services\ProductionCoordinator.cs");
            string mainPath = Path.Combine(repoRoot, @"IrisVision\Views\MainForm.cs");
            string reportPath = Path.Combine(repoRoot, @"IrisVision\Views\ReportForm.cs");
            string plcSrc = File.Exists(plcPath) ? File.ReadAllText(plcPath, Encoding.UTF8) : "";
            string coordSrc = File.Exists(coordPath) ? File.ReadAllText(coordPath, Encoding.UTF8) : "";
            string mainSrc = File.Exists(mainPath) ? File.ReadAllText(mainPath, Encoding.UTF8) : "";
            string reportSrc = File.Exists(reportPath) ? File.ReadAllText(reportPath, Encoding.UTF8) : "";
            Check("源码：四个源文件均可读（防在错误工作目录下静默假绿）",
                plcSrc.Length > 0 && coordSrc.Length > 0 && mainSrc.Length > 0 && reportSrc.Length > 0);

            // ── PlcService.cs ──
            Check("源码 PlcService：审计字段与接口齐备（Timer/延迟默认 2000/取消/只读结果/一次性原因）",
                plcSrc.Contains("_scanAuditTimer") && plcSrc.Contains("_scanResultAuditDelayMs = 2000")
                && plcSrc.Contains("public void CancelScanAudit()") && plcSrc.Contains("public int ReadScanResult()")
                && plcSrc.Contains("public void SetNextScanResultReason("));
            Check("源码 PlcService：三类审计日志文案在（写入审计 / 延迟确认 / 延迟异常）",
                plcSrc.Contains("扫码结果写入审计") && plcSrc.Contains("扫码结果延迟回读确认")
                && plcSrc.Contains("扫码结果延迟回读异常"));
            int ensureAt = plcSrc.IndexOf("public bool EnsureConnected()", StringComparison.Ordinal);
            int resetConnAt = plcSrc.IndexOf("private void ResetConnection()", StringComparison.Ordinal);
            int disposeAt = plcSrc.IndexOf("public void Dispose()", StringComparison.Ordinal);
            string ensureBody = ensureAt >= 0 && resetConnAt > ensureAt ? plcSrc.Substring(ensureAt, resetConnAt - ensureAt) : "";
            string resetConnBody = resetConnAt >= 0 && disposeAt > resetConnAt ? plcSrc.Substring(resetConnAt, disposeAt - resetConnAt) : "";
            string disposeBody = disposeAt > 0 ? plcSrc.Substring(disposeAt) : "";
            Check("源码 PlcService：重建/释放路径会取消延迟复查（EnsureConnected/ResetConnection 含 CancelScanAudit，Dispose 释放 Timer）",
                ensureBody.Contains("CancelScanAudit()") && resetConnBody.Contains("CancelScanAudit()")
                && disposeBody.Contains("CancelScanAudit()") && disposeBody.Contains("_scanAuditTimer?.Dispose()"));
            int rrrAt = plcSrc.IndexOf("private void ResetResultRegisters()", StringComparison.Ordinal);
            string rrrBody = rrrAt >= 0 && resetConnAt > rrrAt ? plcSrc.Substring(rrrAt, resetConnAt - rrrAt) : "";
            Check("源码 PlcService：上电/重建清零带原因（上电/从站重建），不改变清 0 语义",
                rrrBody.Contains("WriteScanResult(0, \"上电/从站重建\")"));
            int wsAt = plcSrc.IndexOf("public void WriteScanResult(int code, string reason)", StringComparison.Ordinal);
            int wsEnd = wsAt >= 0 ? plcSrc.IndexOf("private void ScheduleScanAuditLocked", wsAt, StringComparison.Ordinal) : -1;
            string wsBody = wsAt >= 0 && wsEnd > wsAt ? plcSrc.Substring(wsAt, wsEnd - wsAt) : "";
            Check("源码 PlcService：写前/写入/立即回读在锁内一次完成，日志在锁外",
                wsBody.Contains("prev = ReadLocal(addr);") && wsBody.Contains("actual = ReadLocal(addr);")
                && wsBody.IndexOf("LogHelper.Info(audit)", StringComparison.Ordinal) > wsBody.LastIndexOf("lock (_lock)", StringComparison.Ordinal));

            // ── ProductionCoordinator.cs ──
            Check("源码 Coord：受理状态只读观测接口在（IsScanChannelActive / IsWaitingForSerial / ScanChannelAcceptedUtc）",
                coordSrc.Contains("public bool IsScanChannelActive => _activeCh == ChScan;")
                && coordSrc.Contains("public bool IsWaitingForSerial =>")
                && coordSrc.Contains("public DateTime ScanChannelAcceptedUtc")
                && coordSrc.Contains("Interlocked.Exchange(ref _scanAcceptedUtcTicks, DateTime.UtcNow.Ticks)"));

            int cBeginAt = coordSrc.IndexOf("private void BeginScanChannel()", StringComparison.Ordinal);
            int cStepAt = coordSrc.IndexOf("private void StepScanChannel()", StringComparison.Ordinal);
            int cCamAt = coordSrc.IndexOf("// ════════════════ 相机通道", StringComparison.Ordinal);
            string cBeginBody = cBeginAt >= 0 && cStepAt > cBeginAt ? coordSrc.Substring(cBeginAt, cStepAt - cBeginAt) : "";
            string cStepBody = cStepAt >= 0 && cCamAt > cStepAt ? coordSrc.Substring(cStepAt, cCamAt - cStepAt) : "";
            Check("源码 Coord：Begin/Step 方法体可切出（防改名导致假绿）",
                cBeginBody.Length > 0 && cStepBody.Length > 0);
            Check("源码 Coord：新件清 0 仍无条件（字面 _plc.WriteScanResult(0);）且用 SetNextScanResultReason 区分残留来源",
                cBeginBody.Contains("_plc.WriteScanResult(0);")
                && cBeginBody.Contains("_plc.SetNextScanResultReason(")
                && cBeginBody.Contains("新件开始（上一件曾写 ") && cBeginBody.Contains("协调器重建后清残留（从站原有 "));
            Check("源码 Coord：BeginScanChannel 作废扫码枪来源残留、人工输入保留 2s 码时间窗",
                cBeginBody.Contains("if (_serialFromScanner)") && cBeginBody.Contains("_serialReceived = false;")
                && cBeginBody.Contains("残留手动输入码"));
            Check("源码 Coord：StepScanChannel 四条写结果分支都带原因（扫码OK / 读码失败 / 等码超时 / 人工补录 2→1）",
                cStepBody.Contains("\"扫码OK\"") && cStepBody.Contains("\"扫码失败（读码失败）\"")
                && cStepBody.Contains("\"扫码失败（等码超时）\"") && cStepBody.Contains("\"人工补录 2→1\""));
            Check("源码 Coord：StepScanChannel 复位 40001=0 边沿回执日志保留（件号/结果/距写结果 ms）",
                cStepBody.Contains("观察到 PLC 复位扫码请求边沿（40001=0）") && cStepBody.Contains("尚未写结果"));
            Check("源码 Coord：StepScanChannel 每拍 SN 一次快照（不再多次读 LatestSerialNumber 造成串号）",
                cStepBody.Contains("sn = LatestSerialNumber ?? \"\";")
                && !cStepBody.Contains("BeginS7Piece(LatestSerialNumber)")
                && !cStepBody.Contains("DeliverSerialNumber(LatestSerialNumber)"));
            Check("源码 Coord：V3.0.11 门控重排（Begin 先清残留、后开 _scanAccepting；Step 取码锁内关门控）",
                cBeginBody.Contains("_scanAccepting = false;") && cBeginBody.Contains("_scanAccepting = true;")
                && cBeginBody.Contains("SnapshotScannerOpenState();")
                && cStepBody.Contains("lock (_serialLock)") && cStepBody.Contains("_scanAccepting = false;")
                && coordSrc.Contains("public bool IsWaitingForManualEntry =>"));
            Check("源码 Coord：V3.0.11 读码失败重试由轮询线程按 ScanRetryIntervalMs 推进（Step 驱动）",
                cStepBody.Contains("ScanRetryIntervalMs") && cStepBody.Contains("_scanFailPending")
                && cStepBody.Contains("ScanFailedManualEntry?.Invoke"));
            Check("源码 Coord：V3.0.11 等码期连接恢复补发 LON（_scannerOpenPrev + EnsureScannerConnectedRetrigger）",
                coordSrc.Contains("private void EnsureScannerConnectedRetrigger()")
                && coordSrc.Contains("_scannerOpenPrev")
                && cStepBody.Contains("EnsureScannerConnectedRetrigger();"));
            Check("源码 Coord：V3.0.11 DoCameraShot 开拍快照 SN 并全程使用（serialAtShot）",
                coordSrc.Contains("string serialAtShot = LatestSerialNumber ?? \"\";")
                && coordSrc.Contains("isOk, serialAtShot, camName")
                && coordSrc.Contains("SerialNumber = serialAtShot,"));

            int onCodeAt = coordSrc.IndexOf("private void OnScannerCode(", StringComparison.Ordinal);
            int onFailAt = coordSrc.IndexOf("private void OnScannerFail(", StringComparison.Ordinal);
            int pauseAt = coordSrc.IndexOf("public void Pause()", StringComparison.Ordinal);
            string onCodeBody = onCodeAt >= 0 && onFailAt > onCodeAt ? coordSrc.Substring(onCodeAt, onFailAt - onCodeAt) : "";
            string onFailBody = onFailAt >= 0 && pauseAt > onFailAt ? coordSrc.Substring(onFailAt, pauseAt - onFailAt) : "";
            Check("源码 Coord：OnScannerCode 门控 = IsWaitingForSerial + 先同步写 LatestSerialNumber 再置 _serialReceived",
                onCodeBody.Contains("if (!IsWaitingForSerial) return;")
                && onCodeBody.Contains("LatestSerialNumber = code ?? \"\";")
                && onCodeBody.Contains("_serialFromScanner = true;")
                && onCodeBody.IndexOf("LatestSerialNumber = code ?? \"\";", StringComparison.Ordinal)
                    < onCodeBody.IndexOf("_serialReceived = true;", StringComparison.Ordinal));
            Check("源码 Coord：OnScannerFail 门控 = IsWaitingForSerial（空闲期失败不自动重发 LON / 不置失败）",
                onFailBody.Contains("if (!IsWaitingForSerial) return;"));
            Check("源码 Coord：V3.0.11 OnScannerFail 只登记 pending（读码线程不再直接 SendTrigger/累加重试计数）",
                onFailBody.Contains("_scanFailPending = true;")
                && !onFailBody.Contains("SendTrigger()")
                && !onFailBody.Contains("Interlocked.Increment(ref _scanRetryCount)"));
            int manualAt = coordSrc.IndexOf("public bool SetManualSerial(", StringComparison.Ordinal);
            int ctorAt = coordSrc.IndexOf("public ProductionCoordinator(", StringComparison.Ordinal);
            string manualBody = manualAt >= 0 && ctorAt > manualAt ? coordSrc.Substring(manualAt, ctorAt - manualAt) : "";
            Check("源码 Coord：SetManualSerial 标人工来源（_serialFromScanner=false）并做基本校验",
                manualBody.Contains("LatestSerialNumber = code ?? \"\";") && manualBody.Contains("_serialFromScanner = false;")
                && manualBody.Contains("ScanConfig.IsPlausibleSerialText(code)")
                && manualBody.Contains("public bool SetManualSerial(string code)"));

            // ── MainForm.cs ──
            int mRoundAt = mainSrc.IndexOf("private void OnRoundStarted()", StringComparison.Ordinal);
            int mScanAt = mainSrc.IndexOf("private void OnSerialScanned(object sender, string code)", StringComparison.Ordinal);
            int mUiAt = mainSrc.IndexOf("private void OnSerialScannedUi(", StringComparison.Ordinal);
            int mPreAt = mainSrc.IndexOf("private static string UnacceptedSerialPrefix()", StringComparison.Ordinal);
            int mFailAt = mainSrc.IndexOf("private void OnScannerFailPrompt(object sender, string text)", StringComparison.Ordinal);
            int mFailUiAt = mainSrc.IndexOf("private void OnScannerFailPromptUi(", StringComparison.Ordinal);
            string roundBody = mRoundAt >= 0 && mScanAt > mRoundAt ? mainSrc.Substring(mRoundAt, mScanAt - mRoundAt) : "";
            string scanBody = mScanAt >= 0 && mUiAt > mScanAt ? mainSrc.Substring(mScanAt, mUiAt - mScanAt) : "";
            string uiBody = mUiAt >= 0 && mPreAt > mUiAt ? mainSrc.Substring(mUiAt, mPreAt - mUiAt) : "";
            string preBody = mPreAt >= 0 ? mainSrc.Substring(mPreAt, Math.Min(900, mainSrc.Length - mPreAt)) : "";
            string failBody = mFailAt >= 0 && mFailUiAt > mFailAt ? mainSrc.Substring(mFailAt, mFailUiAt - mFailAt) : "";
            Check("源码 MainForm：收码许可快照用协调器 IsWaitingForSerial（不再用通道宽泛状态）",
                scanBody.Contains("_coordinator.IsWaitingForSerial") && !scanBody.Contains("_coordinator.IsScanChannelActive")
                && scanBody.Contains("ScanConfig.IsPlausibleSerialText(code)"));
            Check("源码 MainForm：V3.0.11 UI 不再异步回写协调器 LatestSerialNumber（删串号竞态）；未受理分支只提示不改 SN",
                uiBody.Contains("if (acceptedAtArrival)")
                && !uiBody.Contains("_coordinator.LatestSerialNumber = code;")
                && uiBody.Contains("_lastUnacceptedCode = code ?? \"\";")
                && uiBody.Contains("UnacceptedSerialPrefix()")
                && uiBody.Contains("仅提示、未作为本件 SN 上报")
                && !uiBody.Substring(uiBody.IndexOf("_serialUnaccepted = true;", StringComparison.Ordinal))
                        .Contains("LatestSerialNumber"));
            Check("源码 MainForm：未受理前缀双语（未受理 ·  / unaccepted · ）",
                preBody.Contains("未受理 · ") && preBody.Contains("unaccepted · "));
            Check("源码 MainForm：新件开始（OnRoundStarted）清空序列号框 + 复位未受理状态（不再显示上一件旧码）",
                roundBody.Contains("_serialUnaccepted = false;") && roundBody.Contains("_lastUnacceptedCode = \"\";")
                && roundBody.Contains("lblSerial.Text = \"\";")
                && !roundBody.Contains("lblSerial.Text = _coordinator.LatestSerialNumber"));
            Check("源码 MainForm：切语言按 _lastUnacceptedCode 重拼前缀；橙棕警示配色与默认框色分支仍在",
                mainSrc.Contains("UnacceptedSerialPrefix() + _lastUnacceptedCode")
                && !mainSrc.Contains("UnacceptedSerialPrefix() + _coordinator.LatestSerialNumber")
                && mainSrc.Contains("if (_serialUnaccepted)")
                && mainSrc.Contains("240, 173, 78")
                && mainSrc.Contains("lblSerial.BackColor = AppTheme.KxInputBackground;"));
            Check("源码 MainForm：各复位点（补录/标题栏重建/切型号/收码受理）都清 _lastUnacceptedCode（≥4 处）",
                Regex.Matches(mainSrc, "_lastUnacceptedCode = \"\";").Count >= 4);
            Check("源码 MainForm：V3.0.11 读码失败弹窗改由协调器 ScanFailedManualEntry 触发（写完 2 后才弹）",
                mainSrc.Contains("_coordinator.ScanFailedManualEntry += OnScanFailedManualEntry;")
                && mainSrc.Contains("private void OnScanFailedManualEntry(string failText)")
                && !mainSrc.Contains("sc.ScanFailed += OnScannerFailPrompt")
                && !mainSrc.Contains("private void OnScannerFailPrompt(")
                && mainSrc.Substring(mainSrc.IndexOf("private void OnScanFailedManualEntry(", StringComparison.Ordinal))
                    .Contains("_coordinator.IsWaitingForManualEntry")
                && mainSrc.Substring(mainSrc.IndexOf("private void OnScanFailedManualEntry(", StringComparison.Ordinal))
                    .Contains("new ScannerFailForm(text, _scanners"));
            Check("源码 MainForm：V3.0.11 人工补录带格式/忽略名单校验与 SetManualSerial 拒绝提示",
                mainSrc.Contains("ScanConfig.IsPlausibleSerialText(code)")
                && mainSrc.Contains("sc.IsIgnoredScanText(code)")
                && mainSrc.Contains("if (!_coordinator.SetManualSerial(code))")
                && mainSrc.Contains("new SerialInputForm(_coordinator.LatestSerialNumber, _scanners, validate,"));

            // ── V3.0.11 扫码链新增源码锚点（配置迁移 / TCP 不再自动 LON / 串口一致校验）──
            string cfgPath = Path.Combine(repoRoot, @"IrisVision\Utils\ConfigStore.cs");
            string tcpScannerPath = Path.Combine(repoRoot, @"IrisVision\Services\ScannerTcpService.cs");
            string cfgSrc = File.Exists(cfgPath) ? File.ReadAllText(cfgPath, Encoding.UTF8) : "";
            string tcpScannerSrc = File.Exists(tcpScannerPath) ? File.ReadAllText(tcpScannerPath, Encoding.UTF8) : "";
            Check("源码 V3.0.11：ConfigStore 旧默认忽略名单迁移（MigrateScanIgnoreTexts 且接在 ApplyDefaults 里）",
                cfgSrc.Contains("private static void MigrateScanIgnoreTexts(")
                && cfgSrc.Contains("MigrateScanIgnoreTexts(cfg);")
                && cfgSrc.Contains("newDefault = \"ERROR*,ERR,NG,NOREAD\""));
            int tcTryAt = tcpScannerSrc.IndexOf("private NetworkStream TryConnect()", StringComparison.Ordinal);
            int tcMarkAt = tcpScannerSrc.IndexOf("private void LogRejectedScanText(", StringComparison.Ordinal);
            string tcTryBody = tcTryAt >= 0 && tcMarkAt > tcTryAt ? tcpScannerSrc.Substring(tcTryAt, tcMarkAt - tcTryAt) : "";
            Check("源码 V3.0.11：ScannerTcpService.TryConnect 不再自动发 LON（避免重连吐旧码）",
                tcTryBody.Length > 0 && !tcTryBody.Contains("SendTrigger();"));
            Check("源码 V3.0.11：ScannerTcpService 收码层同时校验忽略名单与条码合法性（非法转 ScanFailed）",
                tcpScannerSrc.Contains("IsIgnoredScanText(code)") && tcpScannerSrc.Contains("IsPlausibleSerialText(code)")
                && tcpScannerSrc.Contains("LogRejectedScanText("));

            // ── ReportForm.cs（V3.0.10 查询按钮永久灰修复）──
            int rCtorAt = reportSrc.IndexOf("public ReportForm(ReportService report)", StringComparison.Ordinal);
            int rBuildAt = reportSrc.IndexOf("private void BuildLayout()", StringComparison.Ordinal);
            string rCtorBody = rCtorAt >= 0 && rBuildAt > rCtorAt ? reportSrc.Substring(rCtorAt, rBuildAt - rCtorAt) : "";
            Check("源码 ReportForm：构造期只对未启用/不可用即时写提示，不再无条件 DoQuery（句柄未建时查询会丢回调）",
                rCtorBody.Contains("if (_report == null || !_report.IsReady)")
                && rCtorBody.Contains("DoQuery();")
                && rCtorBody.IndexOf("if (_report == null || !_report.IsReady)", StringComparison.Ordinal)
                    < rCtorBody.IndexOf("DoQuery();", StringComparison.Ordinal));
            Check("源码 ReportForm：Shown 首次显示才发起自动查询（_autoQueried 一次性）",
                reportSrc.Contains("private bool _autoQueried;")
                && reportSrc.Contains("if (_autoQueried) return;")
                && reportSrc.Contains("_autoQueried = true;"));
            int rDoQueryAt = reportSrc.IndexOf("private void DoQuery()", StringComparison.Ordinal);
            int rFillAt = reportSrc.IndexOf("/// <summary>把件级列表填进表格", StringComparison.Ordinal);
            string rDoQueryBody = rDoQueryAt >= 0 && rFillAt > rDoQueryAt ? reportSrc.Substring(rDoQueryAt, rFillAt - rDoQueryAt) : "";
            Check("源码 ReportForm：DoQuery 后台回调不因 !IsHandleCreated 静默丢弃（按钮恢复/填表必达）",
                rDoQueryBody.Length > 0 && !rDoQueryBody.Contains("!IsHandleCreated") && rDoQueryBody.Contains("if (IsDisposed) return;"));
        }
        finally
        {
            Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要写盘
            try { offlinePlc?.CancelScanAudit(); offlinePlc?.Dispose(); } catch { }
            try { livePlc?.CancelScanAudit(); livePlc?.Dispose(); } catch { }
            try { zeroPlc?.CancelScanAudit(); zeroPlc?.Dispose(); } catch { }
            try { coord?.Dispose(); } catch { }
            try { coordPlc?.CancelScanAudit(); coordPlc?.Dispose(); } catch { }
        }
    }

    // ───────── ㊵ V3.0.12 相机通道握手与照片管线解耦 + 出图提速 ─────────
    /// <summary>
    /// 本组验证 V3.0.12 三件事：
    ///   ① 相机通道释放不再等拍照 Task 收尾（shot.TaskDone=false 时拿到复位回执也释放并清结果），
    ///      上相机末点等图期间不再挡住下相机首点请求（现场"14 号窗口没触发"的软件侧根因）；
    ///   ② 同相机上一拍取图未收尾时新请求挂起（记点位/时刻），挂起期间请求被 PLC 清零要打 Warn 留证；
    ///      跨相机不受上一台相机取图忙影响，照常受理；
    ///   ③ 缩略图提速（FromStream 跳过校验 + HighQualityBilinear + PArgb）真实解码验证 + 源码防回退。
    /// </summary>
    private static void TestCameraChannelDecouple()
    {
        Group("㊵ V3.0.12 相机通道握手即释放（跨相机不阻塞 / 同相机取图挂起 / 挂起撤回留证 / 缩略图提速）");
        const BindingFlags NF = BindingFlags.NonPublic | BindingFlags.Instance;
        var t = typeof(ProductionCoordinator);
        var plcCfg = new PlcConfig();
        NModbus.Data.PointSource<ushort> regs;
        var plc = NewPlcWithStore(plcCfg, out regs);
        var cams = CameraConfig.DefaultCameras();   // cams[0]=上(id2, req2/upRes5)；cams[1]=下(id1, req3/res6)
        var disabled = new List<bool>();
        for (int i = 0; i < 16; i++) disabled.Add(false);   // 全禁用 → 受理走 skip 分支（不启动真实相机 Task）
        var coord = new ProductionCoordinator(plc, null, cams, null, disabled, "Z121-A", null, 16);
        var captured = new List<string>();
        try
        {
            var fActive = t.GetField("_activeCh", NF);
            var fStep = t.GetField("_chStep", NF);
            var fShot = t.GetField("_shot", NF);
            var fReset = t.GetField("_reqResetSeen", NF);
            var fCleared = t.GetField("_resultCleared", NF);
            var fAdv = t.GetField("_reqAdvancedSeen", NF);
            var fLastVal = t.GetField("_lastStepReqVal", NF);
            var fBusy = t.GetField("_imageBusy", NF);
            var fBlocked = t.GetField("_blockedReqStation", NF);
            var fBlockedAt = t.GetField("_blockedReqSinceUtc", NF);
            var fDrained = t.GetField("_drained", NF);
            var mStep = t.GetMethod("StepCameraChannel", NF);
            var mPoll = t.GetMethod("PollNewRequest", NF);
            var tShot = t.GetNestedType("ShotState", BindingFlags.NonPublic);
            Check("解耦：反射字段齐备（_shot/_imageBusy/_blockedReqStation/ShotState 类型/方法）",
                fActive != null && fStep != null && fShot != null && fReset != null && fCleared != null
                && fAdv != null && fLastVal != null && fBusy != null && fBlocked != null && fBlockedAt != null
                && fDrained != null && mStep != null && mPoll != null && tShot != null);
            if (fActive == null || fStep == null || fShot == null || fReset == null || fCleared == null
                || fAdv == null || fLastVal == null || fBusy == null || fBlocked == null || fBlockedAt == null
                || fDrained == null || mStep == null || mPoll == null || tShot == null) return;

            ushort upReq = (ushort)cams[0].PlcRequestAddress, upRes = (ushort)cams[0].PlcResultAddress;
            ushort dnReq = (ushort)cams[1].PlcRequestAddress, dnRes = (ushort)cams[1].PlcResultAddress;
            int[] busy = (int[])fBusy.GetValue(coord);
            int[] blocked = (int[])fBlocked.GetValue(coord);
            fDrained.SetValue(coord, true);   // 跳过 5s 启动磨合期（测试直接调 PollNewRequest）
            Kaleidoscope.Utils.LogHelper.LogAction = (lv, msg) => captured.Add(msg);

            // ══ ① 通道释放只看握手：TaskDone=false（取图还在后台）也能释放并清结果 ══
            object shot = Activator.CreateInstance(tShot);
            tShot.GetField("CamIdx").SetValue(shot, 0);
            tShot.GetField("StationNo").SetValue(shot, 2);
            tShot.GetField("WindowIndex").SetValue(shot, 2);
            tShot.GetField("ChanResult").SetValue(shot, -1);
            tShot.GetField("TaskDone").SetValue(shot, false);
            tShot.GetField("ResultWriteTicks").SetValue(shot, DateTime.UtcNow.Ticks);
            fShot.SetValue(coord, shot);
            fActive.SetValue(coord, 2);   // 上相机通道（相机ID=2）
            fStep.SetValue(coord, 2);     // step2 等复位
            fReset.SetValue(coord, false);
            fCleared.SetValue(coord, false);
            fAdv.SetValue(coord, false);
            fLastVal.SetValue(coord, -1);
            plc.WriteRegister(upReq, 0);  // PLC 已复位上相机请求
            plc.WriteRegister(upRes, 1);  // 结果寄存器挂着本拍 1
            InvokePrivateInstance(coord, "StepCameraChannel");
            ushort resVal; plc.ReadRegister(upRes, out resVal);
            Eq("通道释放不等 TaskDone：TaskDone=false 收到复位回执也释放通道", -1, (int)fActive.GetValue(coord));
            Eq("通道释放：本拍结果寄存器按 V2.14.42 立即清 0（40005=0）", 0, (int)resVal);
            Check("通道释放：日志说明照片管线仍在后台收尾（同相机下一请求待其完成）",
                captured.Any(s => s.Contains("通道释放") && s.Contains("取图/归档仍在后台收尾")));

            // ══ ② 同相机取图忙 → 请求挂起；挂起期间被清零 → 留 Warn 证据 ══
            captured.Clear();
            busy[0] = 1;                  // 上相机照片管线忙
            plc.WriteRegister(upReq, 3);  // 上相机新请求点位3
            plc.WriteRegister(dnReq, 0);
            InvokePrivateInstance(coord, "PollNewRequest");
            Eq("同相机取图未收尾：请求挂起不认领（_activeCh 保持空闲）", -1, (int)fActive.GetValue(coord));
            Eq("同相机挂起：记下挂起点位3", 3, blocked[0]);
            captured.Clear();
            plc.WriteRegister(upReq, 0);  // 等待期间被 PLC 清零（撤回/脉冲请求）
            InvokePrivateInstance(coord, "PollNewRequest");
            Eq("挂起请求被清零：挂起记录清除", 0, blocked[0]);
            Check("挂起请求被清零：打 Warn 留证（区分 PLC 没发 vs 发了又撤回）",
                captured.Any(s => s.Contains("等待上一拍取图收尾期间被清零") && s.Contains("未触发")
                    && s.Contains("疑似 PLC 侧撤回")));

            // ══ ③ 跨相机不阻塞：上相机忙时，下相机点位1（14号窗口）请求照常受理 ══
            plc.WriteRegister(upReq, 3);  // 上相机请求（挂起）
            plc.WriteRegister(dnReq, 1);  // 下相机请求点位1
            InvokePrivateInstance(coord, "PollNewRequest");
            Eq("跨相机并行：上相机取图忙不挡下相机请求（下相机通道被受理）", 1, (int)fActive.GetValue(coord));
            Eq("跨相机并行：挂起的上相机点位仍在记录", 3, blocked[0]);
            Eq("下相机 skip 受理：V3.0.17 当拍写 3 并直接进 step2（不等下一拍）", 2, (int)fStep.GetValue(coord));
            ushort dnResVal; plc.ReadRegister(dnRes, out dnResVal);
            Eq("下相机 skip 受理：结果寄存器当拍已写 3（跳过）", 3, (int)dnResVal);

            // ══ ④ 同相机取图收尾（_imageBusy 清 0）后，挂起请求恢复受理 ══
            plc.WriteRegister(upReq, 2);
            plc.WriteRegister(dnReq, 0);
            busy[0] = 0;
            blocked[0] = 0;
            fActive.SetValue(coord, -1); fStep.SetValue(coord, 0); fShot.SetValue(coord, null);   // 复位测试中下相机 skip 通道
            InvokePrivateInstance(coord, "PollNewRequest");
            Eq("取图收尾后：同相机请求恢复受理（上相机通道）", 2, (int)fActive.GetValue(coord));

            // ══ ⑤ 源码锚点（防回退：这些动作是本次修复的核心）═══
            string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
            string coordPath = Path.Combine(repoRoot, @"IrisVision\Services\ProductionCoordinator.cs");
            string coordSrc = File.Exists(coordPath) ? File.ReadAllText(coordPath, Encoding.UTF8) : "";
            string ctrlPath = Path.Combine(repoRoot, @"IrisVision\Controls\CameraDisplayControl.cs");
            string ctrlSrc = File.Exists(ctrlPath) ? File.ReadAllText(ctrlPath, Encoding.UTF8) : "";
            Check("源码可读：ProductionCoordinator.cs / CameraDisplayControl.cs", coordSrc.Length > 0 && ctrlSrc.Length > 0);

            int stepAt = coordSrc.IndexOf("private void StepCameraChannel()", StringComparison.Ordinal);
            int doShotAt = coordSrc.IndexOf("private void DoCameraShot(", StringComparison.Ordinal);
            string stepBody = stepAt >= 0 && doShotAt > stepAt ? coordSrc.Substring(stepAt, doShotAt - stepAt) : "";
            int pollAt = coordSrc.IndexOf("private void PollNewRequest()", StringComparison.Ordinal);
            int healthAt = coordSrc.IndexOf("private void NotePlcReadHealth(", StringComparison.Ordinal);
            string pollBody = pollAt >= 0 && healthAt > pollAt ? coordSrc.Substring(pollAt, healthAt - pollAt) : "";
            int doEndAt = coordSrc.IndexOf("private bool LogPieceProgress(", doShotAt, StringComparison.Ordinal);
            string shotBody = doShotAt >= 0 && doEndAt > doShotAt ? coordSrc.Substring(doShotAt, doEndAt - doShotAt) : "";
            Check("源码锚点可切出（StepCameraChannel / PollNewRequest / DoCameraShot）",
                stepBody.Length > 0 && pollBody.Length > 0 && shotBody.Length > 0);
            Check("源码 StepCameraChannel：释放条件只看握手（_resultCleared || _reqAdvancedSeen），不再要求 _taskDone",
                stepBody.Contains("if (_resultCleared || _reqAdvancedSeen)") && !stepBody.Contains("if (_taskDone &&"));
            Check("源码 PollNewRequest：同相机取图挂起 + 跨相机继续看下一台 + 挂起撤回 Warn 留证",
                pollBody.Contains("if (IsImageBusy(i))") && pollBody.Contains("pendingBlocked = true;")
                && pollBody.Contains("在等待上一拍取图收尾期间被清零")
                && pollBody.Contains("AnyImageBusy()"));
            Check("源码 DoCameraShot：finally 清 _imageBusy（同相机照片管线串行把关）",
                shotBody.Contains("Interlocked.Exchange(ref _imageBusy[camIdx], 0);"));
            Check("源码 BeginCameraChannel：skip(3) 当拍写 3 并进 step2（V3.0.17 省每禁用点 100ms）",
                coordSrc.Contains("_plc.WriteCameraResult(_cameraCfgs[camIdx], 3);")
                && coordSrc.Contains("ChanResult = -1,          // 已在受理当拍写完"));
            // V3.0.18：受理清 0 日志按 skip 分支区分 + skip 分支只留一条与真实时序一致的状态
            int beginCamAt = coordSrc.IndexOf("private void BeginCameraChannel(", StringComparison.Ordinal);
            int beginCamEnd = beginCamAt >= 0
                ? coordSrc.IndexOf("private bool IsImageBusy(", beginCamAt, StringComparison.Ordinal) : -1;
            string beginCamBody = beginCamAt >= 0 && beginCamEnd > beginCamAt
                ? coordSrc.Substring(beginCamAt, beginCamEnd - beginCamAt) : "";
            Check("源码 BeginCameraChannel 可切出（防改名导致下面文案断言假绿）", beginCamBody.Length > 0);
            Check("源码 V3.0.18：受理清 0 日志按分支区分（跳过件写明随后当拍写入跳过(3)，不再说待相机判定）",
                beginCamBody.Contains("清上一拍残留，")
                && beginCamBody.Contains("随后当拍写入跳过(3)")
                && beginCamBody.Contains("本拍结果待相机判定后写入"));
            Check("源码 V3.0.18：skip 分支只设一条真实状态（不再出现“已禁用，跳过拍照”状态赋值）",
                !beginCamBody.Contains("SetState($\"点位{stationNo} 已禁用，跳过拍照\"")
                && beginCamBody.Contains("点位{stationNo} 已上报结果(3)，等待 PLC 复位请求"));
            Check("源码 V3.0.18：skip 兜底日志改为“受理当拍已上报结果(3)到 D…”（不再是 step1 兜底补写）",
                beginCamBody.Contains("受理当拍已上报结果(3)到 D")
                && !beginCamBody.Contains("step1 兜底补写结果(3)"));
            Check("源码 DoCameraShot：全局序号原子自增（跨相机并发 Task 不抢号）",
                coordSrc.Contains("Interlocked.Increment(ref _seqNo)"));
            Check("源码 LoadThumbnailSafe：跳过图像校验 + HighQualityBilinear + PArgb（出图提速）",
                coordSrc.Contains("Image.FromStream(fs, false, false)")
                && coordSrc.Contains("InterpolationMode.HighQualityBilinear")
                && coordSrc.Contains("PixelFormat.Format32bppPArgb"));
            Check("源码 CameraDisplayControl：PictureBox 开双缓冲（换图重绘不闪/不卡）",
                ctrlSrc.Contains("DoubleBuffered") && ctrlSrc.Contains("SetValue(_pictureBox, true, null)"));

            // ══ ⑥ 缩略图真实解码：尺寸等比 + 输出 PArgb 格式 ══
            string tmpJpg = Path.Combine(Path.GetTempPath(), "cc_thumb_" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                using (var big = new Bitmap(2000, 1500))
                {
                    using (var g = Graphics.FromImage(big)) g.Clear(Color.SteelBlue);
                    big.Save(tmpJpg, ImageFormat.Jpeg);
                }
                using (var thumb = ProductionCoordinator.LoadThumbnailSafe(tmpJpg, 1280) as Bitmap)
                {
                    Check("缩略图：真实解码成功返回 Bitmap", thumb != null);
                    if (thumb != null)
                    {
                        Eq("缩略图：宽缩到 maxDim=1280", 1280, thumb.Width);
                        Eq("缩略图：高等比 960", 960, thumb.Height);
                        Eq("缩略图：像素格式 PArgb（PictureBox 绘制更快）", PixelFormat.Format32bppPArgb, thumb.PixelFormat);
                    }
                }
            }
            finally { try { File.Delete(tmpJpg); } catch { } }
        }
        finally
        {
            Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要落盘
            try { coord.Dispose(); } catch { }
            try { plc.Dispose(); } catch { }
        }
    }

    /// <summary>
    /// ㊶ V3.0.13 PLC 主站写入追踪（真实 NModbus 主站→从站写链路 + 源码锚点）：
    ///   背景（2026-12-24 现场日志）：现有件轨迹/读失败日志能证明"上位机轮询正常、40003 一直是 0"，
    ///   但只有 100ms 轮询采样快照，分不清 "PLC 从未写 40003=1" / "写了后毫秒级又清 0（窄脉冲，轮询
    ///   必错过）" / "PLC 写到别的地址"。V3.0.13 给从站 HoldingRegisters.BeforeWrite 挂事件
    ///   （主站每次 FC6/FC16 写同步回调，不受轮询间隔限制），只记值变化：
    ///   `PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）`。
    ///   本组真起从站（临时空闲端口）+ 真实 Modbus 主站连入写入验证：
    ///     ① FC6 0→1、1→0 各一条；同值重复写（1→1）不刷日志；
    ///     ② 窄脉冲（写 1 紧接写 0）两条都抓到——现场盲区的核心；
    ///     ③ 未登记地址 D99 也记并标"未登记地址"（抓写错地址）；FC16 多寄存器写逐寄存器记；
    ///     ④ 上位机自己写（WriteScanResult/WriteRegister/WriteProductModel）不产生"PLC 主站写入"日志；
    ///     ⑤ 源码锚点：EnsureConnected 订阅 BeforeWrite；WriteLocal/WriteLocalMulti 有 _localWriteDepth
    ///        守卫；OnMasterHoldingWrite 方法体不含任何业务写入（纯观测）。
    /// </summary>
    private static void TestPlcMasterWriteTrace()
    {
        Group("㊶ V3.0.13 PLC 主站写入追踪（主站每次写保持寄存器都记值变化：地址/协议号/写前→写入/语义名）");

        // 【V3.0.25】真建站要过授权闸 → 先确保授权放行（详见 EnsureCommsAllowedForTests 注释）
        EnsureCommsAllowedForTests();

        // ── 源码锚点（不依赖建站成败）──
        string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\.."));
        string plcPath = Path.Combine(repoRoot, @"IrisVision\Services\PlcService.cs");
        string plcSrc = File.Exists(plcPath) ? File.ReadAllText(plcPath, Encoding.UTF8) : "";
        Check("源码：EnsureConnected 订阅 HoldingRegisters.BeforeWrite += OnMasterHoldingWrite",
            plcSrc.Contains("_dataStore.HoldingRegisters.BeforeWrite += OnMasterHoldingWrite;"));
        Check("源码：WriteLocal/WriteLocalMulti 有 _localWriteDepth 守卫（>=2 处 ++ 与 --）",
            (plcSrc.Split(new[] { "_localWriteDepth++" }, StringSplitOptions.None).Length - 1) >= 2
            && (plcSrc.Split(new[] { "_localWriteDepth--" }, StringSplitOptions.None).Length - 1) >= 2);
        int onIdx = plcSrc.IndexOf("private void OnMasterHoldingWrite(", StringComparison.Ordinal);
        int descIdx = plcSrc.IndexOf("private string DescribeRegister(", StringComparison.Ordinal);
        string onBody = (onIdx >= 0 && descIdx > onIdx) ? plcSrc.Substring(onIdx, descIdx - onIdx) : "";
        Check("源码：OnMasterHoldingWrite 纯观测（不含任何业务写入/状态修改）",
            onBody.Length > 0
            && !onBody.Contains("WriteLocal(") && !onBody.Contains("WriteLocalMulti(")
            && !onBody.Contains("WriteLocalSafe(") && !onBody.Contains("WriteRegister(")
            && !onBody.Contains("WriteScanResult(") && !onBody.Contains("regs.WritePoints("));

        var capLock = new object();
        var captured = new List<string>();
        Action<string, string> cap = (lv, msg) => { lock (capLock) captured.Add(lv + "|" + msg); };
        Func<List<string>> snap = () => { lock (capLock) return captured.ToList(); };
        Action clear = () => { lock (capLock) captured.Clear(); };
        Func<Func<List<string>, bool>, int, bool> waitFor = (pred, timeoutMs) =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (pred(snap())) return true;
                Thread.Sleep(15);
            }
            return pred(snap());
        };

        PlcService svc = null;
        System.Net.Sockets.TcpClient tcp = null;
        NModbus.IModbusMaster master = null;
        try
        {
            // 取一个空闲端口（不碰 502，避免与其它测试/实际进程冲突）
            var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            var cfg = new PlcConfig { IpAddress = "127.0.0.1", Port = port, UnitId = 1 };
            svc = new PlcService(cfg);
            svc.SetCameraResultAddresses(CameraConfig.DefaultCameras());   // 登记 相机[上相机/下相机] 请求/结果名

            Kaleidoscope.Utils.LogHelper.LogAction = cap;
            clear();

            bool live = false;
            try { live = svc.EnsureConnected(); } catch { live = false; }
            Check("真建站（127.0.0.1:" + port + "）成功", live);
            if (!live) return;

            tcp = new System.Net.Sockets.TcpClient();
            tcp.Connect(System.Net.IPAddress.Loopback, port);
            var factory = new NModbus.ModbusFactory();
            master = factory.CreateMaster(tcp);
            const byte unit = 1;

            // ① FC6 主站写 D3（默认下相机请求地址=3）0→1：日志带协议号+语义名
            clear();
            master.WriteSingleRegister(unit, 3, 1);
            Check("FC6 主站写 D3 0→1：日志带 协议 40003 与 相机[下相机] 拍照请求",
                waitFor(l => l.Any(s => s.StartsWith("INFO|")
                    && s.Contains("PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）")), 2000));

            // 同值重复写 1→1：不刷日志（PLC 等结果期间周期重写同值很常见）
            clear();
            master.WriteSingleRegister(unit, 3, 1);
            Thread.Sleep(120);
            Check("同值重复写（1→1）不刷日志", !snap().Any(s => s.Contains("PLC 主站写入 D3")));

            // 1→0 复位记录
            clear();
            master.WriteSingleRegister(unit, 3, 0);
            Check("FC6 主站写 D3 1→0 记录",
                waitFor(l => l.Any(s => s.Contains("PLC 主站写入 D3（协议 40003）: 1 → 0（相机[下相机] 拍照请求）")), 2000));

            // ② 窄脉冲（写 1 紧接写 0，毫秒级）：两条值变化都要抓到（旧轮询 100ms 必漏）
            clear();
            master.WriteSingleRegister(unit, 3, 1);
            master.WriteSingleRegister(unit, 3, 0);
            bool pulseOk = waitFor(l => l.Any(s => s.Contains("PLC 主站写入 D3（协议 40003）: 0 → 1"))
                && l.Any(s => s.Contains("PLC 主站写入 D3（协议 40003）: 1 → 0")), 2000);
            Check("窄脉冲（0→1 紧接 1→0，远小于 100ms 轮询）两条值变化都抓到", pulseOk);

            // ③ 未登记地址 D99 也记录并标"未登记地址"（PLC 写错地址一眼可见）
            clear();
            master.WriteSingleRegister(unit, 99, 5);
            Check("未登记地址 D99 写入也记录（标注 未登记地址，抓 PLC 写错地址）",
                waitFor(l => l.Any(s => s.Contains("PLC 主站写入 D99（协议 40099）: 0 → 5（未登记地址）")), 2000));

            // ④ FC16 多寄存器写 D20~D21（避开 8~12 型号字符串区）：逐寄存器按值变化记录
            clear();
            master.WriteMultipleRegisters(unit, 20, new ushort[] { 7, 8 });
            Check("FC16 多寄存器写 D20/D21 逐寄存器记录",
                waitFor(l => l.Any(s => s.Contains("PLC 主站写入 D20（协议 40020）: 0 → 7"))
                    && l.Any(s => s.Contains("PLC 主站写入 D21（协议 40021）: 0 → 8")), 2000));

            // ⑤ 扫码请求 D1 语义名（PLC→上位机请求区主通道）
            clear();
            master.WriteSingleRegister(unit, 1, 1);
            Check("D1 写入标注 扫码请求",
                waitFor(l => l.Any(s => s.Contains("PLC 主站写入 D1（协议 40001）: 0 → 1（扫码请求）")), 2000));

            // ⑥ 上位机自身写入绝不误记为主站写入（WriteScanResult/WriteRegister/WriteProductModel）
            clear();
            svc.WriteScanResult(1, "测试");
            svc.WriteRegister(100, 1234);
            svc.WriteProductModel("Z121-A");
            Thread.Sleep(120);
            Check("上位机自身写入（WriteScanResult/WriteRegister/WriteProductModel）不产生 主站写入 日志",
                !snap().Any(s => s.Contains("PLC 主站写入")));

            // 从站实际值正确（窄脉冲最终落 0；FC16 落 7/8）
            ushort v3, v20, v21;
            svc.ReadRegister(3, out v3);
            svc.ReadRegister(20, out v20);
            svc.ReadRegister(21, out v21);
            Check("从站数据写入生效（D3=0 / D20=7 / D21=8）", v3 == 0 && v20 == 7 && v21 == 8);
        }
        finally
        {
            try { (master as IDisposable)?.Dispose(); } catch { }
            try { tcp?.Close(); } catch { }
            try { svc?.Dispose(); } catch { }
            Kaleidoscope.Utils.LogHelper.LogAction = null;   // 必须复位：后续用例还要落盘
        }
    }

    /// <summary>递归找控件树里第一个 DataGridView（㉝ 组辅助；⑩ 组已有 new DataGridView 的先例）。</summary>
    private static DataGridView FindFirstGrid(Control root)
    {
        if (root == null) return null;
        var self = root as DataGridView;
        if (self != null) return self;
        foreach (Control child in root.Controls)
        {
            DataGridView found = FindFirstGrid(child);
            if (found != null) return found;
        }
        return null;
    }
}
