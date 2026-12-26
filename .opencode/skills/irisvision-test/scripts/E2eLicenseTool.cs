// ─────────────────────────────────────────────────────────────────────────────
// E2eLicenseTool —— 发布链 e2e 门禁的「授权注入」工具（V3.0.25 新增）
//
// 【为什么需要这个工具】
//   V3.0.25 起，未激活的软件**不与任何现场设备通讯**（汇川 PLC 不监听 502、
//   相机不建连、S7-300 不写 DB1、扫码枪不连）。
//   而发布链第 8.5 步的「混淆产物端到端通讯门禁」跑的是 **Release 混淆产物**
//   —— Release 没有 Debug 构建的"90 天自动授权兜底"（那是 `#if DEBUG` 编译进去的），
//   于是被测程序会因"未激活"而**拒绝一切通讯** → e2e 的三通道握手全部失败。
//
//   本工具解决这件事：**用厂商的激活码签发私钥现场签一个激活码，并写进被测产物的
//   LicenseState.ini** → 被测程序读到有效授权 → 通讯放行 → e2e 才能真正验通讯链路。
//
// 【为什么绝不用"测试后门"绕过】
//   绝不在宿主代码里加"测试模式放行"开关/环境变量 —— 那种后门在混淆后的发布版里
//   同样存在，等于把管控门禁变成了可绕过的假门禁。
//   正确做法就是本工具：**用真实签名机制激活**，被测程序走的是与现场完全相同的判定路径。
//
// 【隔离红线】
//   • 状态文件：写到**被测产物目录**（这是它自己的运行目录，e2e 结束后会被还原）；
//   • 注册表：写**测试专用根**（Software\IrisVisionTest\E2E），绝不碰真实
//     HKCU\Software\IrisVision\License（那个根由被测程序自己用，e2e 脚本负责备份还原）。
//
// 【编译（两步，照 tests.ps1 的先例）】
//   ① 先编「签发/编解码全量实现」独立 dll（它们与 Kaleidoscope.Security.dll 里的精简版
//      LicenseCodec **同名**，必须用 extern alias 隔离，否则 CS0430 类型歧义）：
//      csc /target:library /platform:x64 /out:cc_e2e_kxfull.dll
//          /r:System.dll /r:System.Core.dll /r:System.Security.dll
//          <库>\Kaleidoscope\Security\LicenseCodec.Full.cs
//          <库>\Kaleidoscope\Security\LicenseIssuerCore.cs
//   ② 再编 exe：
//      csc /target:exe /platform:x64 /out:E2eLicenseTool.exe
//          /r:System.dll /r:System.Core.dll /r:System.Security.dll
//          /r:KxFull=cc_e2e_kxfull.dll
//          /r:<库>\Kaleidoscope.Security\bin\Release\Kaleidoscope.Security.dll
//          E2eLicenseTool.cs
//   /platform:x64 **必须**：原生授权核 KxSecurityNative.dll 只有 x64，
//   32 位进程加载它必失败（与宿主 exe 的 Prefer32Bit=false 同一原因）。
//   运行目录必须同时放 KxSecurityNative.dll 与 Kaleidoscope.Security.dll
//   （原生核只在自己进程的 BaseDirectory 里找）。
//
// 【用法】
//   E2eLicenseTool.exe <被测产物目录> <签发私钥路径>
//   成功：退出码 0 + 标准输出 "E2E-LICENSE-OK ..."；失败：退出码 1 + 中文原因。
// ─────────────────────────────────────────────────────────────────────────────
extern alias KxFull;

using System;
using System.IO;
using System.Text;
using Kaleidoscope.Security;
using FullCodec = KxFull::Kaleidoscope.Security.LicenseCodec;
using FullIssuer = KxFull::Kaleidoscope.Security.LicenseIssuerCore;

internal static class E2eLicenseTool
{
    private const ushort ProductIrisVision = 0x4952;   // ASCII 'I''R'
    private const string TestRegRoot = @"Software\IrisVisionTest\E2E";

    private static int Main(string[] args)
    {
        try
        {
            // 输出用 UTF-8（调用方是 python，text=True 会按 locale 解码；不设编码中文会乱码）
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
            if (args.Length < 2)
            {
                Console.Error.WriteLine("用法：E2eLicenseTool.exe <被测产物目录> <签发私钥路径>");
                return 1;
            }
            string appDir = Path.GetFullPath(args[0]);
            string keyPath = Path.GetFullPath(args[1]);

            if (!Directory.Exists(appDir)) { Console.Error.WriteLine("被测目录不存在：" + appDir); return 1; }
            if (!File.Exists(keyPath)) { Console.Error.WriteLine("签发私钥不存在：" + keyPath); return 1; }

            // 签发器要读私钥（DPAPI 保护，KXLSK2 前缀）
            FullIssuer.KeyFilePath = keyPath;
            if (!FullIssuer.HasPrivateKey())
            {
                Console.Error.WriteLine("签发私钥不可用（HasPrivateKey=false）：" + keyPath);
                return 1;
            }

            // 授权状态文件写到被测产物自己的运行目录；注册表用测试专用根（不碰真实根）
            string stateIni = Path.Combine(appDir, "MainSetting", "LicenseState.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(stateIni));
            LicenseGate.StateIniPathOverride = stateIni;
            LicenseGate.RegRootOverride = TestRegRoot;
            LicenseGate.HostProductId = ProductIrisVision;

            // 先 Refresh 一次：让库把状态文件/注册表根的覆盖点真正下发到 native
            // （库内 SyncConfig 按覆盖值重新 Init native，不 Refresh 的话 native 仍用旧路径）。
            LicenseGate.Refresh();

            // 取本机指纹 + 挑战（挑战由指纹与 30 天档确定性派生 → 签发与激活用同一个值）
            string fp8, err;
            if (!LicenseGate.TryGetFingerprint(out fp8, out err))
            {
                Console.Error.WriteLine("取设备指纹失败：" + err);
                return 1;
            }
            string challenge = LicenseGate.NewChallenge();
            string deviceCode = FullCodec.BuildDeviceCode(ProductIrisVision, fp8, challenge);

            // 签一个永久激活码（试用品也行，这里用永久：e2e 不该因为"天数到期"而失败）
            string activationCode = FullIssuer.IssueActivationCode(deviceCode, true, 0);

            // 激活：native 会把授权记录写进上面的 LicenseState.ini
            string actErr = LicenseGate.TryActivate(activationCode, challenge);
            if (!string.IsNullOrEmpty(actErr))
            {
                Console.Error.WriteLine("激活失败：" + actErr);
                return 1;
            }

            // 复核：激活记录必须真的落进 ini。
            // 【为什么不验 IsProductionAllowed】本工具用**Debug 版**库程序集（见下方说明），
            //   Debug 构建带"90 天自动授权兜底"（#if DEBUG）→ IsProductionAllowed 恒为 true，
            //   验它没有意义。真正要确认的是"**签名验证通过、且激活记录已落盘**"——
            //   被测程序（Release 版、无兜底）正是靠这份 ini 里的记录才放行。
            string content = File.Exists(stateIni) ? File.ReadAllText(stateIni, Encoding.UTF8) : "";
            if (content.IndexOf("LicenseCode", StringComparison.OrdinalIgnoreCase) < 0)
            {
                Console.Error.WriteLine("激活记录未写入 " + stateIni + "（激活可能被守卫拒绝）");
                return 1;
            }

            Console.WriteLine("E2E-LICENSE-OK device=" + deviceCode
                + " stateFile=" + stateIni
                + " state=" + LicenseGate.CurrentState);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("授权注入异常：" + ex.GetType().Name + " → " + ex.Message);
            return 1;
        }
    }
}
