# ============================================================
# IrisVision 代码混淆一键发布脚本（build-obfuscated.ps1）
# ------------------------------------------------------------
# 作用：产出“防反编译”的发布版程序。五步走（V3.0.19 起改走库统一混淆入口）：
#   1. MSBuild 构建 Release 版（混淆输入用）；
#   2. 调库统一入口 ThirdParty\kaleidoscope\Tools\obfuscate-host.ps1
#      （内置 Obfuscar 2.2.50，缺失自动下载/缓存到库 Tools\obfuscar\），
#      按 IrisVision\obfuscar.xml 同批混淆 5 个模块：
#        IrisVision.exe + Kaleidoscope.Core / Stores / Security / Hsl.dll
#      并在库脚本内做断言（敏感明文消失 + JSON 契约命名空间保留）；
#   3. 断言通过后再补齐未混淆的运行依赖：UI 控件库、第三方 dll、
#      授权原生核、SQLite interop、config、hsl.dat；
#   4. IL 健康探针（tools\Check-ObfuscatedIl.ps1，对 exe + 4 个混淆 dll
#      全部方法强制 JIT，BAD_METHODS=0 才放行）+ 启动冒烟；
#   5. 打包成可直接上传/部署的 zip（固定清单，不含 Mapping.log）。
#
# 产物：
#   - 混淆目录：项目\IrisVision\bin\Obfuscated\
#     （含 5 个混淆产物 + 未混淆依赖 + Mapping.log 重命名对照日志，仅内部排查用）
#   - 上传包：  bin\IrisVision_{版本号}_release.zip（可直接上传 GitHub Release）
#
# 用法（本仓库根目录）：
#   & ".\IrisVision\build-obfuscated.ps1"
#   & ".\IrisVision\build-obfuscated.ps1" -VersionTag 3.0.19
#
# 注意事项：
#   - 混淆只改名字/字符串，不改功能；混淆后 exe/dll 无法调试（PDB 会失配），
#     现场排查问题请用未混淆的 Debug 版 + 日志。
#   - 每次发布前请确保 git 工作区干净（脚本只碰 bin/，不入库）。
#   - 本脚本用 AGENTS.md 里约定的 VS 2018 企业版 MSBuild 路径；
#     换机器/版本请改下行 $MsBuild。
#   - 库 Obfuscar 工具缓存位于 ThirdParty\kaleidoscope\Tools\obfuscar\2.2.50
#     （库 gitignore 排除、不入库）；离线机器需提前放好 Obfuscar.Console.exe，
#     否则 obfuscate-host.ps1 会尝试联网下载。
# ============================================================
param(
    # 可选：覆盖发布包版本号（默认取最近 git tag，去掉 v 前缀）。
    # 用途：修复版还没提交/打 tag 时，也能出正确命名的包，
    # 避免与上一版同名覆盖、现场分不清哪个是修复包。
    # 例：& .\IrisVision\build-obfuscated.ps1 -VersionTag 3.0.19
    [string]$VersionTag = ""
)

$ErrorActionPreference = "Stop"

# ---- 路径 ----
$ScriptDir     = Split-Path -Parent $MyInvocation.MyCommand.Path   # ...\IrisVision
$RepoRoot      = Split-Path -Parent $ScriptDir                     # 仓库根
$MsBuild       = "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
$ObfuscateHost = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Tools\obfuscate-host.ps1"
$ObfuscarCfg   = Join-Path $ScriptDir "obfuscar.xml"
$ReleaseDir    = Join-Path $ScriptDir "bin\Release"
$OutDir        = Join-Path $ScriptDir "bin\Obfuscated"
$LibsDir       = Join-Path $ScriptDir "libs"
# V2.18.2：HSL/SQLite 依赖来自 ThirdParty/kaleidoscope 库（submodule，离线 HintPath 引用），
# 混淆产物目录必须补齐这些 dll，否则发布版启动即报“找不到程序集”。
$KxLibsDir     = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Kaleidoscope\libs"

# V3.0.19：5 个模块同批混淆（4 个库分层 + 宿主 exe）。
# 它们的产物由 obfuscate-host.ps1 直接写到 $OutDir，**不能**再从 Release 目录
# 拷同名 dll 覆盖（否则等于把混淆产物换回未混淆版）。
$ObfuscatedModules = @(
    "IrisVision.exe",
    "Kaleidoscope.Core.dll",
    "Kaleidoscope.Stores.dll",
    "Kaleidoscope.Security.dll",
    "Kaleidoscope.Hsl.dll"
)

# V3.0.19：断言名单（由 obfuscate-host.ps1 对 5 个混淆产物做 ASCII + UTF-16LE 三视图扫描）。
# - 敏感明文（类型/关键字符串）必须消失（HideStrings + 全量改名生效的硬证据）；
# - 必须保留的契约名（SkipNamespace 的配置模型命名空间）必须仍在；
# - 不传 ForbidAscii：P/Invoke 导入名（LoadLibraryExW/GetProcAddress）与程序集名
#   （Kaleidoscope.Security）属于运行时/元数据必需名，会误报；敏感名消失已由
#   VerifyPlaintextGone 覆盖。
$VerifyPlaintextGone = (@(
    "KX_DEV_LICENSE", "KxSecurityNative.dll", "LicenseGate", "KxNative", "HslAuthorization",
    "ProductionCoordinator", "S7RelayService", "ReportService", "UserStore", "ConfigStore",
    "MainForm", "IrisVision_SingleInstance", "CameraDisplayControl", "PointWheelForm",
    "LoginForm", "KxSqliteStore", "LogHelper", "S7SignalCodec", "KeyenceIV4Camera",
    "DeviceDescriptor"
) -join ",")
$RequireAscii = "IrisVision.Models,Kaleidoscope.Models"

# ---- 工具存在性 ----
if (-not (Test-Path $MsBuild))       { throw "找不到 MSBuild：$MsBuild（请检查 AGENTS.md 约定的 VS 路径）" }
if (-not (Test-Path $ObfuscateHost)) { throw "找不到库统一混淆入口：$ObfuscateHost（先执行 git submodule update --init）" }
if (-not (Test-Path $ObfuscarCfg))   { throw "找不到混淆配置：$ObfuscarCfg" }

Write-Host "[1/5] 构建 Release ..." -ForegroundColor Cyan
Push-Location $ScriptDir
try {
    & $MsBuild ".\IrisVision.csproj" /p:Configuration=Release /p:Platform=AnyCPU /t:Build /nologo /v:m /m
    if ($LASTEXITCODE -ne 0) { throw "Release 构建失败（MSBuild 退出码 $LASTEXITCODE）" }
    if (-not (Test-Path (Join-Path $ReleaseDir "IrisVision.exe"))) {
        throw "构建产物缺失：Release\IrisVision.exe"
    }
} finally { Pop-Location }

Write-Host "[2/5] 调用库统一混淆入口（Obfuscar 2.2.50，5 模块同批）..." -ForegroundColor Cyan
# 输出目录清空重建（防混入过期产物）。
# 注意：obfuscate-host.ps1 是库统一入口，内部末尾用 exit 0/1 退出，必须以
# 子进程方式调用（不能直接 & 调用，否则会把本脚本进程一起退出）。
# 断言在补齐第三方依赖之前执行——它扫描 OutPath 顶层全部 dll/exe，若此时已拷入
# 未混淆的 UI 控件库/第三方 dll，里面仍含原类型名会误报。
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
# Obfuscar 2.2.50 把“原名 ↔ 混淆名”重命名对照表写进 LogFile 开头（不再单独
# 产出 Mapping.txt）。指定落混淆目录下 Mapping.log，供内部排查崩溃栈用；
# 打包固定清单不会包含它，绝不外发。
$ObfuscarLog = Join-Path $OutDir "Mapping.log"
& powershell -NoProfile -ExecutionPolicy Bypass -File $ObfuscateHost `
    -Config $ObfuscarCfg `
    -InPath $ReleaseDir `
    -OutPath $OutDir `
    -LogFile $ObfuscarLog `
    -VerifyPlaintextGone $VerifyPlaintextGone `
    -RequireAscii $RequireAscii
if ($LASTEXITCODE -ne 0) { throw "库统一混淆入口失败（退出码 $LASTEXITCODE），详见上方 [obfuscate-host] 输出" }
foreach ($name in $ObfuscatedModules) {
    if (-not (Test-Path (Join-Path $OutDir $name))) {
        throw "混淆产物缺失：bin\Obfuscated\$name"
    }
}

Write-Host "[3/5] 补齐未混淆的运行依赖 ..." -ForegroundColor Cyan
# 以下都是“不参与混淆”的运行依赖，断言通过后原样拷贝：
#   - Kaleidoscope.UI.WinForms.dll：宿主多处按控件类型名/命名空间字符串判断
#     （UiRound 圆角约定、LoginForm 找 KxPillShell、AppTheme 跳过库命名空间），
#     必须保持未混淆。
#   - 第三方 dll / 授权原生核 / SQLite interop / config / hsl.dat：
#     有反射或原生调用，混淆必崩。
Copy-Item (Join-Path $LibsDir "Newtonsoft.Json.dll") $OutDir -Force
Copy-Item (Join-Path $LibsDir "NModbus.dll")         $OutDir -Force
# V2.18.2：S7-300 通讯用 HSL（HslCommunication），S7 中转 + 本地报表依赖
# System.Data.SQLite（+ x64/x86 原生 interop）。
# 注意：这两个 dll 的二进制放在库的 libs\ 下（离线 HintPath 引用）。
foreach ($name in @("HslCommunication.dll", "System.Data.SQLite.dll")) {
    $src = Join-Path $KxLibsDir $name
    if (-not (Test-Path $src)) { throw "缺少库依赖：$src（先执行 git submodule update --init）" }
    Copy-Item $src $OutDir -Force
}
# V2.18.13：WinForms 圆角控件库（Kaleidoscope.UI.WinForms，不参与混淆）。
# ⚠️ 漏拷它会让 IL 健康探针在 JIT 时抛 FileNotFoundException（缺依赖程序集），
#    表现为一堆“依赖缺失 WARN”——那是误报，不是 IL 损坏。
$UiDll = Join-Path $ReleaseDir "Kaleidoscope.UI.WinForms.dll"
if (-not (Test-Path $UiDll)) { throw "缺少 UI 控件库：$UiDll（Release 构建未生成）" }
Copy-Item $UiDll $OutDir -Force
# V3.0.14：授权原生核（kaleidoscope V2.10.10+ 下沉，LicenseGate 是它的 P/Invoke 薄封装）。
# KxNative 只在 exe 同目录（BaseDirectory）按绝对路径加载 KxSecurityNative.dll，
# 漏拷会让发布版全部授权判定按“未激活”锁定。Release 构建已由 IrisVision.csproj 的
# BuildKxSecurityNative/CopyKxSecurityNative 目标产出 x64 版并放到 bin\Release。
$KxNativeDll = Join-Path $ReleaseDir "KxSecurityNative.dll"
if (-not (Test-Path $KxNativeDll)) { throw "缺少授权原生核：$KxNativeDll（Release 构建未产出；先构建 IrisVision Release）" }
Copy-Item $KxNativeDll $OutDir -Force
# SQLite 原生 interop：运行时按进程位数从 exe 目录的 x64/x86 子目录加载，缺了报表库打不开
foreach ($arch in @("x64", "x86")) {
    $srcDir = Join-Path $KxLibsDir $arch
    $dstDir = Join-Path $OutDir $arch
    if (-not (Test-Path (Join-Path $srcDir "SQLite.Interop.dll"))) { throw "缺少 SQLite interop：$srcDir" }
    New-Item -ItemType Directory -Force -Path $dstDir | Out-Null
    Copy-Item (Join-Path $srcDir "SQLite.Interop.dll") $dstDir -Force
}
# HSL 商业授权文件（不入库；构建前放 Resources\hsl.dat）：存在就随包发布，
# 缺失时只告警——未授权版 HSL 受限流运行，程序能起但不适合长时间生产。
$HslDat = Join-Path $ScriptDir "Resources\hsl.dat"
if (Test-Path $HslDat) { Copy-Item $HslDat $OutDir -Force }
else { Write-Host "  [WARN] 未找到 Resources\hsl.dat：发布版 HSL 将按未授权受限流运行" -ForegroundColor Yellow }
if (Test-Path (Join-Path $ReleaseDir "IrisVision.exe.config")) {
    Copy-Item (Join-Path $ReleaseDir "IrisVision.exe.config") $OutDir -Force
}

# ---- [4/5] IL 健康探针（2026-12-02 现场事故防线，不可删除/跳过）----
# 历史事故：旧版 Obfuscar 2.2.010716 的 HideStrings 会向部分方法注入无效 IL，
# 构建期完全正常，只有方法被 JIT 才抛 InvalidProgramException（界面/日志显示
# “公共语言运行时检测到无效的程序”）。当时坏掉 S7RelayService.FullRewriteNoLock
# → 建连即崩 → 断线重连死循环 → MES 心跳全丢。
# V3.0.19 起 HideStrings 在 Obfuscar 2.2.50 下恢复开启（实测 5 模块全量 JIT 通过），
# 探针范围也扩展到 exe + 4 个库分层 dll；用 RuntimeHelpers.PrepareMethod 对全部
# 方法强制预编译，任何坏方法立即阻止打包。
# 注意：必须在“补齐运行依赖之后”执行，探针要能解析到全部被引用的 dll。
Write-Host "`n[4/5] 混淆产物 IL 健康探针 ..." -ForegroundColor Cyan
$IlChecker = Join-Path $ScriptDir "tools\Check-ObfuscatedIl.ps1"
if (-not (Test-Path $IlChecker)) { throw "找不到 IL 检查脚本：$IlChecker" }
& powershell -NoProfile -ExecutionPolicy Bypass -File $IlChecker -Dir $OutDir
if ($LASTEXITCODE -ne 0) {
    throw "混淆产物 IL 检查未通过（退出码 $LASTEXITCODE）：存在被混淆器写坏的方法，禁止发布！详见上方 [ILCHECK-FAIL] 列表"
}

# 冒烟：启动混淆版 exe，6 秒后确认进程还活着（没崩在启动/反序列化阶段）。
# 启动前先清掉可能残留的 IrisVision 进程：主程序有单实例 Mutex，旧进程没退会让
# 新进程启动即退出，被误判为“冒烟失败”。
$stale = @(Get-Process -Name "IrisVision" -ErrorAction SilentlyContinue)
foreach ($old in $stale) {
    Write-Host "  [WARN] 发现残留 IrisVision 进程 PID=$($old.Id)，先结束再冒烟" -ForegroundColor Yellow
    Stop-Process -Id $old.Id -Force -ErrorAction SilentlyContinue
}
if ($stale.Count -gt 0) { Start-Sleep -Milliseconds 500 }
$p = Start-Process -FilePath (Join-Path $OutDir "IrisVision.exe") -WorkingDirectory $OutDir -PassThru
Start-Sleep -Seconds 6
if ($p.HasExited) {
    throw "冒烟失败：混淆版程序启动即退出（ExitCode=$($p.ExitCode)），请检查日志 bin\Obfuscated\Logs\"
}
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

Write-Host "`n[5/5] 打包上传用 zip ..." -ForegroundColor Cyan
# 打包前清掉冒烟产生的运行时目录（上传包只含程序文件，不含运行时日志/配置/授权状态）
foreach ($runtimeDir in @("Logs", "Config", "MainSetting")) {
    $rp = Join-Path $OutDir $runtimeDir
    if (Test-Path $rp) { Remove-Item $rp -Recurse -Force }
}
# 版本号：优先用 -VersionTag 参数；没传则取最近 git tag（去 v 前缀）；
# 取不到再用日期兜底（如非 git 目录）
if (-not $VersionTag) {
    $VersionTag = (& git -C $RepoRoot describe --tags --abbrev=0 2>$null) -replace '^v', ''
}
if (-not $VersionTag) { $VersionTag = Get-Date -Format 'yyyyMMdd' }
# 纯 ASCII 文件名：防中文文件名跨机器/网盘/上传控件乱码。
# V3.0.0 起包名用 _release.zip（面向客户的发布包），不再叫 _obfuscated.zip。
$ZipPath = Join-Path $ScriptDir "bin\IrisVision_${VersionTag}_release.zip"
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
# 只打固定发布文件（不复用“限定通配”以免把 Logs 等运行时文件混进包）；
# x64/x86 是 SQLite 原生 interop 目录，必须整目录随包。hsl.dat 若存在也要带上，
# 否则现场 HSL 未授权、S7 通讯受限流运行。
# V3.0.0 起【不打映射表】：Obfuscar 2.2.50 的“原名 ↔ 混淆名”对照写在
# 混淆目录的 Mapping.log 里（仅内部排查用），外发会让反编译者少走一大截弯路。
$PackFiles = @(
    (Join-Path $OutDir "IrisVision.exe"),
    (Join-Path $OutDir "IrisVision.exe.config"),
    (Join-Path $OutDir "Newtonsoft.Json.dll"),
    (Join-Path $OutDir "NModbus.dll"),
    (Join-Path $OutDir "HslCommunication.dll"),
    (Join-Path $OutDir "Kaleidoscope.Core.dll"),
    (Join-Path $OutDir "Kaleidoscope.Stores.dll"),
    (Join-Path $OutDir "Kaleidoscope.Security.dll"),
    (Join-Path $OutDir "Kaleidoscope.Hsl.dll"),
    (Join-Path $OutDir "Kaleidoscope.UI.WinForms.dll"),
    (Join-Path $OutDir "KxSecurityNative.dll"),
    (Join-Path $OutDir "System.Data.SQLite.dll"),
    (Join-Path $OutDir "x64"),
    (Join-Path $OutDir "x86")
)
$HslDatOut = Join-Path $OutDir "hsl.dat"
if (Test-Path $HslDatOut) { $PackFiles += $HslDatOut }
foreach ($f in $PackFiles) { if (-not (Test-Path $f)) { throw "打包文件缺失：$f" } }
Compress-Archive -Path $PackFiles -DestinationPath $ZipPath -Force

Write-Host "`n混淆发布完成！`n  - 混淆目录：$OutDir`n  - 上传包：$ZipPath" -ForegroundColor Green
Write-Host "  已混淆（5 个模块，含字符串加密）：IrisVision.exe / Kaleidoscope.Core|Stores|Security|Hsl.dll"
Write-Host "  未混淆（原样随包）：Newtonsoft.Json.dll / NModbus.dll / HslCommunication.dll /"
Write-Host "             System.Data.SQLite.dll / Kaleidoscope.UI.WinForms.dll / KxSecurityNative.dll /"
Write-Host "             x64|x86\SQLite.Interop.dll / IrisVision.exe.config[ / hsl.dat]"
Write-Host "  [体积治理 V2.18.13] 发布包**不再含** GxIAPINET / Mv3dLpNet / MvCameraControl /"
Write-Host "             NModbus.Serial —— 本工程用不到这些厂商 SDK 与 Modbus RTU（省约 3MB）。"
Write-Host "  [V3.0.19] 发布包**不含** Mapping.log（原名↔混淆名对照与混淆日志）：只保留在混淆目录"
Write-Host "           $OutDir 内，供内部排查崩溃栈，是否外发由发布人自行决定。"
Write-Host "  [SECURITY] hsl.dat 是 HSL 商业授权文件：随包发布后请勿再转发给无关方。"
