# ============================================================================
#  IrisVision 混淆产物端到端验证（发布前专项）
# ----------------------------------------------------------------------------
#  作用：用 mock PLC/扫码枪/双相机 + 真实 SQLite 报表/归档，验证**混淆产物**
#        的四条通讯链路没被混淆搞坏（V2.18.10 事故的回归防线）。
#
#  为什么独立于 run-all.ps1：
#        run-all 验的是 Debug 源码构建（用例集/UI 探针/冒烟），每次改代码都要跑；
#        本脚本验的是"混淆后二进制还能不能说协议"，只在**发布前**跑，且需要
#        先执行 build-obfuscated.ps1 产出 bin\Obfuscated。合进 run-all 会让
#        日常验证白白多等 2 分钟。
#
#  用法：
#        # 验证混淆产物（先跑过 build-obfuscated.ps1）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1"
#
#        # 同时跑 S7 中转故障专项（退避重连 + 生产不中断）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -S7
#
#        # S7-300/MES 真实链路专项（mock S7-300 + mock MES，验 DB1 写入与三拍握手）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -S7Live
#
#        # NG 判定路径（下相机返 NG，验结果码 2 / 归档 NG 目录 / S7 Result=2.0）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -NG
#
#        # 差分比对：混淆版 vs Debug 版逐项对照（发布前最硬的一道）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -Diff -S7Live
#
#        # 对照验证 Debug 版（排查是 mock 问题还是混淆问题）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -Debug
#
#        # 失败时保留工作目录（含报文日志、归档、报表库）
#        powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -Keep
#
#  返回码：0=全 PASS；1=有 FAIL；2=前置条件不满足（缺产物/缺模板/缺 python）
# ============================================================================
param(
    [switch]$Debug,   # 改测 bin\Debug（开发期对照）
    [switch]$S7,      # 追加 S7 中转故障专项（指向不可达 IP，验退避重连）
    [switch]$S7Live,  # 追加 S7-300/MES 真实链路专项（mock S7-300 + mock MES，验 DB1 写入与三拍握手）
    [switch]$NG,      # 追加 NG 判定路径（下相机返 NG）
    [switch]$Diff,    # 追加「混淆版 vs Debug」差分比对（同一 mock 环境逐项对照）
    [switch]$Keep,    # 保留测试工作目录
    [string]$App = "" # 显式指定被测目录（优先于 -Debug）
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
# Python 输出中文必须 UTF-8，否则 Windows 控制台按 GBK 解码会乱码/抛异常
$env:PYTHONIOENCODING = "utf-8"

# 仓库根 = scripts → irisvision-test → skills → .opencode → 根（向上四级）
$repo = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$script = Join-Path $PSScriptRoot "e2e-mock.py"

Write-Host "=== IrisVision 端到端验证（mock 全链路）==="
Write-Host "仓库根：$repo"

# ── 前置检查 1：python ──
# 用 $py.Source 显式定位解释器，不用裸 `python`：PATH 里可能同时存在多个
# Python（实测本机 D:\Python\Python314 与 anaconda3\python.exe，且 3.13 与
# 3.14 的 threading.Thread 内部字段不同），显式路径能让"跑的是哪个解释器"
# 一眼可见，避免排查时误判。
$py = Get-Command python -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $py) {
    Write-Host "[FATAL] 未找到 python（PATH 里没有）。本脚本依赖 Python 3（标准库即可，无需第三方包）。"
    exit 2
}
$pyExe = $py.Source
Write-Host "Python：$pyExe"
& $pyExe -c "import sys; print('  ' + sys.version.split()[0] + '  ' + sys.executable)"

# ── 前置检查 2：脚本本体 ──
if (-not (Test-Path $script)) {
    Write-Host "[FATAL] 缺少 e2e-mock.py：$script"
    exit 2
}

# ── 前置检查 3：被测产物与配置模板 ──
$appDir = if ($App) { $App }
          elseif ($Debug) { Join-Path $repo "IrisVision\bin\Debug" }
          else { Join-Path $repo "IrisVision\bin\Obfuscated" }
$exe = Join-Path $appDir "IrisVision.exe"
$template = Join-Path $repo "IrisVision\bin\Debug\Config\appconfig.json"

if (-not (Test-Path $exe)) {
    Write-Host "[FATAL] 找不到被测程序：$exe"
    if (-not $Debug -and -not $App) {
        Write-Host "        先出混淆包：& `"$repo\IrisVision\build-obfuscated.ps1`""
    } else {
        Write-Host "        先构建：powershell -File `"$repo\.opencode\skills\irisvision-test\scripts\build.ps1`""
    }
    exit 2
}
if (-not (Test-Path $template)) {
    Write-Host "[FATAL] 找不到配置模板：$template"
    Write-Host "        先用 Debug 版运行一次，并在【设置】里点一次保存（生成 Config\appconfig.json）"
    exit 2
}

Write-Host "被测程序：$exe"
Write-Host "配置模板：$template（只读，测试配置写被测目录副本）"
Write-Host ""

# ============================================================================
#  第 0 步：混淆产物反射探针（V2.18.71 新增，最快、最独立的一层）
# ----------------------------------------------------------------------------
#  验什么：点位表窗体（PointTableForm）在**被测产物**上能不能构造出来。
#  为什么单独一层：它的故障形态是"点【点位表…】按钮弹未处理异常"，
#    而 e2e 全链路走的是 PLC/相机/报表，**根本不会打开这个弹窗**——V2.18.70 就是
#    这么漏掉的（e2e 全 PASS，现场一点按钮就崩）。
#  怎么做：按构造签名（混淆不改签名）找到被改名的窗体类型并真实构造，
#    再反射校验两个下拉列的 DataTable 契约。耗时 ~0.5s，失败立即中止。
# ============================================================================
$probeCs = Join-Path $PSScriptRoot "PointTableProbe.cs"
$csc = "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe"
if (-not (Test-Path -LiteralPath $csc)) {
    # 回落 .NET Framework 自带 csc（探针只用 C# 5 语法，两版都能编）
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
}
if (-not (Test-Path -LiteralPath $probeCs)) {
    Write-Host "[FATAL] 缺少探针源码：$probeCs"
    exit 2
}
if (-not (Test-Path -LiteralPath $csc)) {
    Write-Host "[FATAL] 找不到 csc.exe（Roslyn 与 .NET Framework 两条都试过了）"
    exit 2
}

$probeDir = Join-Path $env:TEMP ("IrisVision_PointTableProbe_" + $PID)
New-Item -ItemType Directory -Path $probeDir -Force | Out-Null
$probeExe = Join-Path $probeDir "PointTableProbe.exe"
$probeLog = Join-Path $probeDir "probe.log"

Write-Host "--- [0/1] 混淆产物反射探针（点位表窗体可构造性）---"
& $csc /nologo /target:exe /platform:anycpu /codepage:65001 /out:$probeExe `
    /r:System.dll /r:System.Core.dll /r:System.Data.dll `
    /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $probeCs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $probeExe)) {
    Write-Host "[FATAL] 探针编译失败（csc=$csc）"
    Remove-Item $probeDir -Recurse -Force -ErrorAction SilentlyContinue
    exit 2
}

# 探针自己写 UTF-8 日志文件，PowerShell 只读文件判定——不受控制台代码页影响。
# （异常消息是中文，走管道会被按 GBK 解码成乱码，容易误判成"探针自身出错"）
& $probeExe $appDir $probeLog *> $null
$probeExit = $LASTEXITCODE
if (Test-Path -LiteralPath $probeLog) {
    Get-Content -LiteralPath $probeLog -Encoding UTF8 | ForEach-Object { Write-Host ("  " + $_) }
} else {
    Write-Host "  [WARN] 探针未写出日志文件"
}
Remove-Item $probeDir -Recurse -Force -ErrorAction SilentlyContinue

if ($probeExit -ne 0) {
    Write-Host ""
    Write-Host "[PROBE-FAIL] 点位表窗体在被测产物上不可用（退出码 $probeExit）"
    Write-Host "              这是发布阻断项：先看上方堆栈，确认 BindColumns 是否仍用"
    Write-Host "              '自定义类型 + DisplayMember 字符串' 的写法（混淆必炸）。"
    exit 1
}
Write-Host "[PROBE-PASS] 点位表窗体在被测产物上可构造、下拉列契约成立"
Write-Host ""

# ── 组装参数并执行 ──
# 变量名用 $pyArgs 而非 $args：$args 是 PowerShell 自动变量（脚本未绑定参数），
# 赋值会与内置语义纠缠，改用普通变量最稳。
# 模板先复制到临时文件再传给 e2e：-Debug 模式被测目录就是 bin\Debug，e2e 会先把被测目录的
# Config/Logs/MainSetting 隔离走（备份后再读模板）→ 直接传原路径会 FileNotFoundError（实测踩过）。
$templateCopy = Join-Path $env:TEMP ("IrisVision_e2e_template_" + $PID + ".json")
Copy-Item -LiteralPath $template -Destination $templateCopy -Force
$pyArgs = @($script, "--app", $appDir, "--template", $templateCopy)
if ($S7) { $pyArgs += "--s7" }
if ($S7Live) { $pyArgs += "--s7-live" }
if ($NG) { $pyArgs += "--ng" }
if ($Keep) { $pyArgs += "--keep" }

# ── 【V3.0.25 新增】授权注入工具（e2e 专用）────────────────────────────────────────
# 【为什么必须有这一步】V3.0.25 起，未激活的软件**不与任何现场设备通讯**
#   （汇川 PLC 不监听 502、相机不建连、S7-300 不写 DB1、扫码枪不连）。
#   而 e2e 跑的是 **Release 混淆产物** —— Release 没有 Debug 构建的"90 天自动授权兜底"
#   （那是 #if DEBUG 编译进去的），于是被测程序会因"未激活"拒绝一切通讯 → e2e 三通道全挂。
# 【怎么解决】用**厂商的激活码签发私钥**现场签一个激活码、写进被测目录的 LicenseState.ini
#   → 被测程序读到有效授权 → 通讯放行 → e2e 才能真正验通讯链路。
#   **绝不用"测试后门"**（宿主里的测试放行开关/环境变量在混淆后的发布版里同样存在，
#   等于把管控门禁变成可绕过的假门禁）。这里走的是与现场完全相同的真实签名判定路径。
# 【工具的运行时依赖】原生授权核 KxSecurityNative.dll 只在**进程 BaseDirectory** 找，
#   且只有 x64（32 位进程加载必失败）→ 工具编成 x64、且把 native 与未混淆的
#   Kaleidoscope.Security.dll 拷到工具同一目录。
$licenseTool = ""
$licenseToolDir = Join-Path $env:TEMP ("IrisVision_e2e_lic_" + $PID)
try {
    # ★ 用 $PSScriptRoot（本脚本的脚本目录变量名）而不是 $scriptDir ——
    #   写错变量名不会立刻报错：Join-Path $null "..." 只是返回怪路径，
    #   异常又被 catch 吞掉 → 表现是「工具没编出来、--license-tool 没传给 python、
    #   被测程序因未激活拒绝一切通讯」，根因离现场很远（本次真实踩过）。
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..\..")).Path
    $cscPath = "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe"
    $fullCodec = Join-Path $repoRoot "ThirdParty\kaleidoscope\Kaleidoscope\Security\LicenseCodec.Full.cs"
    $fullIssuer = Join-Path $repoRoot "ThirdParty\kaleidoscope\Kaleidoscope\Security\LicenseIssuerCore.cs"
    # ★ 用 **Debug 版** 的库程序集与原生核，不是 Release：
    #   Release 版的 IntegrityGuard 要求目录里有 integrity.dat（缺清单 → 拒绝激活），
    #   而本工具运行在临时目录里、没有清单 → 激活必被守卫拒绝。
    #   Debug 版（#if DEBUG）无清单时跳过校验，且**签名验证逻辑与 Release 完全同源**
    #   （验签 / 产品隔离 / 指纹 / 挑战都在 native 里，Debug 版一样跑）——
    #   我们要的就是"一份真实签名的激活记录落进被测目录的 ini"，由被测程序（Release）去放行。
    $secDll = Join-Path $repoRoot "ThirdParty\kaleidoscope\Kaleidoscope.Security\bin\Debug\Kaleidoscope.Security.dll"
    $nativeDll = Join-Path $repoRoot "ThirdParty\kaleidoscope\native\KxSecurityNative\bin\Debug\KxSecurityNative.dll"
    # Kaleidoscope.Security 依赖 Kaleidoscope.Core（日志层等）→ 工具目录要一并放，否则 FileNotFoundException
    $coreDll = Join-Path $repoRoot "ThirdParty\kaleidoscope\Kaleidoscope.Core\bin\Debug\Kaleidoscope.Core.dll"
    if ((Test-Path -LiteralPath $cscPath) -and (Test-Path -LiteralPath $fullCodec) -and
        (Test-Path -LiteralPath $fullIssuer) -and (Test-Path -LiteralPath $secDll) -and
        (Test-Path -LiteralPath $nativeDll) -and (Test-Path -LiteralPath $coreDll)) {
        New-Item -ItemType Directory -Path $licenseToolDir -Force | Out-Null
        $licenseTool = Join-Path $licenseToolDir "E2eLicenseTool.exe"
        # 两步编译（照 tests.ps1 的先例）：
        #   ① 先把「签发/编解码全量实现」编成独立 dll（LicenseCodec.Full.cs + LicenseIssuerCore.cs）——
        #      它们与 Kaleidoscope.Security.dll 里的精简版 LicenseCodec **同名**，
        #      必须用 extern alias（KxFull）隔离，否则 CS0430 类型歧义。
        #   ② 再编 exe，/r:KxFull=<那个 dll>。
        # /platform:x64 必须：原生授权核只有 x64，32 位进程加载它必失败
        # （与宿主 exe 的 Prefer32Bit=false 同一原因）。
        $kxFullDll = Join-Path $licenseToolDir "cc_e2e_kxfull.dll"
        & $cscPath /nologo /target:library /platform:x64 /codepage:65001 "/out:$kxFullDll" `
            /r:System.dll /r:System.Core.dll /r:System.Security.dll `
            $fullCodec $fullIssuer 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $kxFullDll)) {
            Write-Host "[授权注入] 全量实现 dll 编译失败 → 无法现场签发激活码"
            $licenseTool = ""
        }
        else {
            & $cscPath /nologo /target:exe /platform:x64 /codepage:65001 "/out:$licenseTool" `
                /r:System.dll /r:System.Core.dll /r:System.Security.dll `
                "/r:KxFull=$kxFullDll" "/r:$secDll" `
                (Join-Path $PSScriptRoot "E2eLicenseTool.cs") 2>&1 | Out-Null
        }
        if ($licenseTool -ne "" -and $LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $licenseTool)) {
            Copy-Item -LiteralPath $secDll -Destination (Join-Path $licenseToolDir "Kaleidoscope.Security.dll") -Force
            Copy-Item -LiteralPath $nativeDll -Destination (Join-Path $licenseToolDir "KxSecurityNative.dll") -Force
            Copy-Item -LiteralPath $coreDll -Destination (Join-Path $licenseToolDir "Kaleidoscope.Core.dll") -Force
            $pyArgs += @("--license-tool", $licenseTool)
            Write-Host "[授权注入] 工具就绪（现场签发激活码 → 写被测目录 LicenseState.ini）"
        }
        else {
            Write-Host "[授权注入] 工具编译失败 → e2e 会因未激活拒绝通讯而失败（V3.0.25 起）"
        }
    }
    else {
        Write-Host "[授权注入] 依赖缺失（csc/库源码/Security.dll/native）→ 无法现场签发激活码"
    }
}
catch {
    Write-Host ("[授权注入] 准备失败（这会导致 e2e 因未激活拒绝通讯而失败）：" + $_.Exception.ToString())
}

# ── 前置检查 4：S7Live 需要 python-snap7（S7 协议模拟器）──
if ($S7Live) {
    & $pyExe -c "import snap7" 2>$null
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "[FATAL] -S7Live 需要 python-snap7（S7-300 协议模拟器）：pip install python-snap7"
        Remove-Item -LiteralPath $templateCopy -Force -ErrorAction SilentlyContinue
        exit 2
    }
    Write-Host "python-snap7：已安装（S7-300 mock 可用）"
}

& $pyExe @pyArgs
$e2eExit = $LASTEXITCODE
Remove-Item -LiteralPath $templateCopy -Force -ErrorAction SilentlyContinue
# 清理授权注入工具的临时目录（里面是现编的 exe/dll + 厂商私钥的引用，不留残余）
if ($licenseToolDir -ne "") { Remove-Item -LiteralPath $licenseToolDir -Recurse -Force -ErrorAction SilentlyContinue }
if ($e2eExit -ne 0) {
    exit $e2eExit
}

# ── 差分比对（-Diff）：混淆版 vs Debug 版逐项对照 ──
# 为什么要这一层：单跑混淆产物全绿，只能证明"能通过既定断言"；
# 若混淆把某个行为改成了**另一个同样能通过断言的值**，单跑发现不了。
# 差分让两边在**同一 mock 环境**跑同一流程，逐项比对可观测行为
# （相机指令序列/触发次数/MES 取件/归档路径/报表内容/关键日志锚点）。
if ($Diff) {
    Write-Host ""
    Write-Host "=== 差分比对：混淆版 vs Debug 版 ==="
    $diffScript = Join-Path $PSScriptRoot "e2e-diff.py"
    if (-not (Test-Path $diffScript)) {
        Write-Host "[FATAL] 缺少 e2e-diff.py：$diffScript"
        exit 2
    }
    $diffArgs = @($diffScript)
    if ($S7Live) { $diffArgs += "--s7-live" }
    if ($NG) { $diffArgs += "--ng" }
    if ($Keep) { $diffArgs += "--keep" }
    & $pyExe @diffArgs
    $diffExit = $LASTEXITCODE
    if ($diffExit -ne 0) {
        Write-Host ""
        Write-Host "[DIFF-FAIL] 混淆版行为与 Debug 版不一致 —— 这是发布阻断项"
        exit 1
    }
}
exit 0
