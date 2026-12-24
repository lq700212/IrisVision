# IrisVision 自动化测试 - 回归用例集层
# 流程：Roslyn csc 把 TestRunner.cs 编译进 bin\Debug（依赖 dll/Logs 目录天然正确）
#       → 运行 → 汇总 PASS/FAIL → 删除 runner 临时产物。
# 退出码：0=全部通过，1=存在失败或编译失败。
#
# 【按需模式（V3.0.2）】param -Only：逗号分隔的测试方法名（如 TestIconGlyphPaths,TestRoundUi）。
#   不传 = 跑全量；传了 = 只跑这些组（TestRunner 侧 --only 解析，名字拼错会失败退出码 2）。
#   一般不用直接调本脚本，走 run-all.ps1 -Module <别名> / -Only <方法名> 更方便（会自动分层）。
param(
    [string]$Only = ""
)
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

# 仓库根 = 本脚本目录向上四级（scripts -> irisvision-test -> skills -> .opencode -> 仓库根）
$repoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$binDir   = Join-Path $repoRoot "IrisVision\bin\Debug"
$cs       = Join-Path $PSScriptRoot "TestRunner.cs"
$csc      = "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe"
foreach ($f in @($cs, $csc)) { if (-not (Test-Path -LiteralPath $f)) { Write-Host "[TESTS-FAIL] 缺文件：$f"; exit 1 } }
$exe      = Join-Path $binDir "IrisVision.exe"
if (-not (Test-Path -LiteralPath $exe)) { Write-Host "[TESTS-FAIL] 未找到 IrisVision.exe（先跑 build.ps1）"; exit 1 }

Write-Host "=== [2/3] 回归测试用例集 ==="

# ── 编译测试专用「签发/编解码全量实现」程序集（库 V2.10.10+ 起 Base32/payload/验签/签发核
#    已移出 Kaleidoscope.Security.dll，只放在 LicenseCodec.Full.cs / LicenseIssuerCore.cs 里供
#    签发工具源码链接）。测试要同时验证：① native 核（LicenseGate + 精简版 LicenseCodec 转发）；
#    ② 托管全量实现（签发工具同源，算法一致/签发/临时密钥对）；用 extern alias KxFull 隔离同名类。──
$kxFullDll  = Join-Path $binDir "cc_test_kxfull.dll"
$fullCodec  = Join-Path $repoRoot "ThirdParty\kaleidoscope\Kaleidoscope\Security\LicenseCodec.Full.cs"
$fullIssuer = Join-Path $repoRoot "ThirdParty\kaleidoscope\Kaleidoscope\Security\LicenseIssuerCore.cs"
foreach ($f in @($fullCodec, $fullIssuer)) {
    if (-not (Test-Path -LiteralPath $f)) { Write-Host "[TESTS-FAIL] 缺库源码：$f（先执行 git submodule update --init）"; exit 1 }
}
& $csc /nologo /target:library /platform:AnyCPU /codepage:65001 /out:$kxFullDll `
    /r:System.dll /r:System.Core.dll /r:System.Security.dll `
    $fullCodec $fullIssuer
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $kxFullDll)) {
    Write-Host "[TESTS-FAIL] 测试用签发/编解码全量实现编译失败"; exit 1
}

# ── 编译 runner 到 bin\Debug（BaseDirectory=bin\Debug，日志/依赖路径与真实程序一致）──
$runner   = Join-Path $binDir "cc_test_runner.exe"
$runnerPdb = Join-Path $binDir "cc_test_runner.pdb"
& $csc /nologo /target:exe /platform:AnyCPU /codepage:65001 /out:$runner `
    /r:$exe `
    "/r:KxFull=$kxFullDll" `
    /r:"$(Join-Path $binDir 'Newtonsoft.Json.dll')" `
    /r:"$(Join-Path $binDir 'NModbus.dll')" `
    /r:"$(Join-Path $binDir 'Kaleidoscope.Core.dll')" `
    /r:"$(Join-Path $binDir 'Kaleidoscope.Stores.dll')" `
    /r:"$(Join-Path $binDir 'Kaleidoscope.Security.dll')" `
    /r:"$(Join-Path $binDir 'Kaleidoscope.Hsl.dll')" `
    /r:"$(Join-Path $binDir 'Kaleidoscope.UI.WinForms.dll')" `
    /r:"$(Join-Path $binDir 'System.Data.SQLite.dll')" `
    /r:"$(Join-Path $binDir 'HslCommunication.dll')" `
    /r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    $cs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $runner)) {
    Write-Host "[TESTS-FAIL] TestRunner 编译失败"; exit 1
}

# ── 运行（工作目录 bin\Debug；502 被主程序占用时用例自动降级为注入 DataStore 兜底）──
# 按需模式（V3.0.2）：-Only 透传给 runner 的 --only=（TestRunner 侧做过滤与防呆校验）
$runnerArgs = @()
if (-not [string]::IsNullOrWhiteSpace($Only)) {
    Write-Host "[TESTS-ONLY] 只跑指定测试组：$Only"
    $runnerArgs += "--only=$Only"
}
$output = & $runner @runnerArgs 2>&1
$code   = $LASTEXITCODE
$output | ForEach-Object { $_ }    # 透传用例输出

# ── 清理临时产物（无论成败都删，防 bin 里残留非交付物）──
Remove-Item -LiteralPath $runner -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $runnerPdb -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $kxFullDll -Force -ErrorAction SilentlyContinue

if ($code -ne 0) {
    Write-Host "[TESTS-FAIL] 存在失败用例（退出码 $code），逐条 FAIL 见上方"
    exit 1
}
Write-Host "[TESTS-OK] 全部用例通过"
exit 0
