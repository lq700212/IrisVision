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
    [switch]$S7,      # 追加 S7 中转故障专项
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

# ── 组装参数并执行 ──
# 变量名用 $pyArgs 而非 $args：$args 是 PowerShell 自动变量（脚本未绑定参数），
# 赋值会与内置语义纠缠，改用普通变量最稳。
$pyArgs = @($script, "--app", $appDir, "--template", $template)
if ($S7) { $pyArgs += "--s7" }
if ($Keep) { $pyArgs += "--keep" }

& $pyExe @pyArgs
exit $LASTEXITCODE
