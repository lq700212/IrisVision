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
