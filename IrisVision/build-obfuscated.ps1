# ============================================================
# IrisVision 代码混淆一键发布脚本（build-obfuscated.ps1）
# ------------------------------------------------------------
# 作用：产出"防反编译"的发布版程序。五步走：
#   1. MSBuild 构建 Release 版（混淆输入用）；
#   2. 调用 tools\Obfuscar\Obfuscar.Console.exe 按 obfuscar.xml
#      混淆 IrisVision.exe（类/方法/字段全部打乱，
#      Models 配置模型跳过保持 json 兼容）；
#   3. 把运行必需的第三方 dll 与 exe.config 复制进发布目录；
#   4. 【V2.18.10 新增】IL 健康探针：用 RuntimeHelpers.PrepareMethod
#      对全部方法强制 JIT，确认混淆器没有注入无效 IL，再启动冒烟；
#      任何坏方法立即中止发布（2026-12-02 现场事故防线，见
#      tools\Check-ObfuscatedIl.ps1 文件头）；
#   5. 自动打包成"可直接上传/部署"的 zip（纯 ASCII 文件名，
#      排除运行时 Logs 与 Mapping.txt（混淆名对照表仅内部保留，不外发），
#      版本号取最近 git tag。
#
# 产物：
#   - 混淆目录：项目\IrisVision\bin\Obfuscated\
#     （现场部署时整个目录拷过去即可，含 exe + 第三方 dll + config + Mapping.txt）
#   - 上传包：  bin\IrisVision_{版本号}_release.zip
#     （V3.0.0 起更名并剔除 Mapping.txt，可直接上传 GitHub Release 发给客户）
#
# 用法（本仓库根目录）：
#   & ".\IrisVision\build-obfuscated.ps1"
#
# 注意事项：
#   - 混淆只改名字/字符串，不改功能；混淆后 exe 无法调试（PDB 会失配），
#     现场排查问题请用未混淆的 Debug 版 + 日志。
#   - 每次发布前请确保 git 工作区干净（脚本只碰 bin/，不入库）。
#   - 本脚本用 AGENTS.md 里约定的 VS 2018 企业版 MSBuild 路径；
#     换机器/版本请改下行 $MsBuild。
# ============================================================
param(
    # 可选：覆盖发布包版本号（默认取最近 git tag，去掉 v 前缀）。
    # 用途：修复版还没提交/打 tag 时，也能出正确命名的包，
    # 避免与上一版同名覆盖、现场分不清哪个是修复包。
    # 例：& .\IrisVision\build-obfuscated.ps1 -VersionTag 2.18.10
    [string]$VersionTag = ""
)

$ErrorActionPreference = "Stop"

# ---- 路径 ----
$ScriptDir   = Split-Path -Parent $MyInvocation.MyCommand.Path   # ...\IrisVision
$RepoRoot    = Split-Path -Parent $ScriptDir                     # 仓库根
$MsBuild     = "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
$ObfuscarExe = Join-Path $ScriptDir "tools\Obfuscar\Obfuscar.Console.exe"
$ObfuscarCfg = Join-Path $ScriptDir "obfuscar.xml"
$ReleaseDir  = Join-Path $ScriptDir "bin\Release"
$OutDir      = Join-Path $ScriptDir "bin\Obfuscated"
$LibsDir     = Join-Path $ScriptDir "libs"
# V2.18.2：HSL/SQLite 依赖来自 ThirdParty/kaleidoscope 库（submodule，离线 HintPath 引用），
# 混淆产物目录必须补齐这些 dll，否则发布版启动即报"找不到程序集"。
$KxLibsDir   = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Kaleidoscope\libs"

# ---- 工具存在性 ----
if (-not (Test-Path $MsBuild))          { throw "找不到 MSBuild：$MsBuild（请检查 AGENTS.md 约定的 VS 路径）" }
if (-not (Test-Path $ObfuscarExe))      { throw "找不到 Obfuscar：$ObfuscarExe" }
if (-not (Test-Path $ObfuscarCfg))      { throw "找不到混淆配置：$ObfuscarCfg" }

Write-Host "[1/5] 构建 Release ..." -ForegroundColor Cyan
Push-Location $ScriptDir
try {
    & $MsBuild ".\IrisVision.csproj" /p:Configuration=Release /p:Platform=AnyCPU /t:Build /nologo /v:m /m
    if ($LASTEXITCODE -ne 0) { throw "Release 构建失败（MSBuild 退出码 $LASTEXITCODE）" }
    if (-not (Test-Path (Join-Path $ReleaseDir "IrisVision.exe"))) {
        throw "构建产物缺失：Release\IrisVision.exe"
    }
} finally { Pop-Location }

Write-Host "[2/5] 运行 Obfuscar 混淆 ..." -ForegroundColor Cyan
# 输出目录清空重建（Obfuscar 不会自动清旧文件，防混入过期产物）
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
# 注意：Obfuscar 配置里的 InPath/OutPath 是相对于【当前工作目录】的，
# 脚本必须切到项目目录再执行，配置里的 "bin\Release" 才能对上。
Push-Location $ScriptDir
try {
    & $ObfuscarExe $ObfuscarCfg
    if ($LASTEXITCODE -ne 0) { throw "Obfuscar 混淆失败（退出码 $LASTEXITCODE），详情见上方输出" }
} finally { Pop-Location }
if (-not (Test-Path (Join-Path $OutDir "IrisVision.exe"))) {
    throw "混淆产物缺失：bin\Obfuscated\IrisVision.exe"
}

Write-Host "[3/5] 补齐运行依赖 ..." -ForegroundColor Cyan
# 混淆只处理了 exe，运行还要第三方 dll + 配置文件，一并拷进发布目录
Copy-Item (Join-Path $LibsDir "Newtonsoft.Json.dll") $OutDir -Force
Copy-Item (Join-Path $LibsDir "NModbus.dll")         $OutDir -Force
# V2.18.2：S7-300 通讯改用 HSL（HslCommunication），S7 中转 + 本地报表依赖
# System.Data.SQLite（+ x64/x86 原生 interop）。
# 注意：混淆只处理 IrisVision.exe，这些第三方 dll 原样拷贝（库内部有反射/原生调用，混淆必崩）。
# HSL/SQLite 的二进制放在库的 libs\ 下（离线 HintPath 引用）。
#
# V2.18.13（2026-12-04 体积治理）：库已按需拆层，IrisVision 只引四层——
#   Core(Models+Utils) / Stores(SQLite 底座) / Security(授权) / Hsl(HSL 授权注册)
# ——**不再引 Comms / Cameras**，故 GxIAPINET(2.9MB) / Mv3dLpNet / MvCameraControl
# / NModbus.Serial 等用不到的 dll **不进发布包**（实测省约 3MB）。
# 这四层是 ProjectReference 的构建产物（MSBuild 已把 Release 版拷进 IrisVision\bin\Release），
# 从那里取，不要去 libs\ 找。
foreach ($name in @("HslCommunication.dll", "System.Data.SQLite.dll")) {
    $src = Join-Path $KxLibsDir $name
    if (-not (Test-Path $src)) { throw "缺少库依赖：$src（先执行 git submodule update --init）" }
    Copy-Item $src $OutDir -Force
}
# 库分层产物（Core/Stores/Security/Hsl）—— 从 Release 构建输出取
$KxLayerDlls = @("Kaleidoscope.Core.dll", "Kaleidoscope.Stores.dll", "Kaleidoscope.Security.dll", "Kaleidoscope.Hsl.dll")
foreach ($name in $KxLayerDlls) {
    $src = Join-Path $ReleaseDir $name
    if (-not (Test-Path $src)) { throw "缺少库分层产物：$src（Release 构建未生成 $name）" }
    Copy-Item $src $OutDir -Force
}
# V2.18.13：WinForms 圆角控件库（Kaleidoscope.UI.WinForms）。
# ⚠️ 漏拷它会让 IL 健康探针在 JIT 时抛 FileNotFoundException（缺依赖程序集），
#    表现为"39 个坏方法"——那是误报，不是 IL 损坏（真的坏会是 InvalidProgramException）。
$UiDll = Join-Path $ReleaseDir "Kaleidoscope.UI.WinForms.dll"
if (-not (Test-Path $UiDll)) { throw "缺少 UI 控件库：$UiDll（Release 构建未生成）" }
Copy-Item $UiDll $OutDir -Force
# V3.0.14：授权原生核（kaleidoscope V2.10.10+ 下沉，LicenseGate 是它的 P/Invoke 薄封装）。
# KxNative 只在 exe 同目录（BaseDirectory）按绝对路径加载 KxSecurityNative.dll，
# 漏拷会让发布版全部授权判定按"未激活"锁定。Release 构建已由 IrisVision.csproj 的
# BuildKxSecurityNative/CopyKxSecurityNative 目标产 plain x64 版并放到 bin\Release。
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
# 事故回顾：Obfuscar 2.2 的 HideStrings（字符串加密）会向部分方法注入【无效 IL】，
# 构建期完全正常、反编译也看不出问题，只有运行时方法被 JIT 才抛
# InvalidProgramException（界面/日志显示"公共语言运行时检测到无效的程序"）。
# 当时坏掉的是 S7RelayService.FullRewriteNoLock——建连成功即调用，于是每次连上
# S7 立刻崩、断线重连死循环、MES 心跳一条都写不出去（现场"心跳全部丢失"根因）。
# 探针用 RuntimeHelpers.PrepareMethod 对全部方法强制预编译（等价于 CLR 真的 JIT），
# 任何方法 IL 非法都会被抓出来并阻止打包——绝不让会在现场崩溃的包流出去。
# 注意：必须在"补齐运行依赖之后"执行，探针要能解析到全部被引用的 dll。
Write-Host "`n[4/5] 混淆产物 IL 健康探针 ..." -ForegroundColor Cyan
$IlChecker = Join-Path $ScriptDir "tools\Check-ObfuscatedIl.ps1"
if (-not (Test-Path $IlChecker)) { throw "找不到 IL 检查脚本：$IlChecker" }
& powershell -ExecutionPolicy Bypass -File $IlChecker -Dir $OutDir
if ($LASTEXITCODE -ne 0) {
    throw "混淆产物 IL 检查未通过（退出码 $LASTEXITCODE）：存在被混淆器写坏的方法，禁止发布！详见上方 [ILCHECK-FAIL] 列表"
}

# 冒烟：启动混淆版 exe，5 秒后确认进程还活着（没崩在启动/反序列化阶段）
$p = Start-Process -FilePath (Join-Path $OutDir "IrisVision.exe") -WorkingDirectory $OutDir -PassThru
Start-Sleep -Seconds 6
if ($p.HasExited) {
    throw "冒烟失败：混淆版程序启动即退出（ExitCode=$($p.ExitCode)），请检查日志 bin\Obfuscated\Logs\"
}
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue

Write-Host "`n[5/5] 打包上传用 zip ..." -ForegroundColor Cyan
# 打包前清掉冒烟产生的运行时 Logs（上传包只含程序文件，不含运行时日志/数据）
$SmokeLogs = Join-Path $OutDir "Logs"
if (Test-Path $SmokeLogs) { Remove-Item $SmokeLogs -Recurse -Force }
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
# 只打固定发布文件（不复用"限定通配"以免把 Logs 等运行时文件混进包）；
# x64/x86 是 SQLite 原生 interop 目录，必须整目录随包。hsl.dat 若存在也要带上，
# 否则现场 HSL 未授权、S7 通讯受限流运行。
# V3.0.0 起【不打 Mapping.txt】（混淆原名↔新名对照表只留混淆目录内部排查用，
# 外发会让反编译者少走一大截弯路）。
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
Write-Host "  上传包内含：IrisVision.exe（已混淆）/ Newtonsoft.Json.dll / NModbus.dll /"
Write-Host "             HslCommunication.dll / System.Data.SQLite.dll /"
Write-Host "             Kaleidoscope.Core|Stores|Security|Hsl.dll（库按需分层）/"
Write-Host "             Kaleidoscope.UI.WinForms.dll（圆角控件库）/ KxSecurityNative.dll（授权原生核）/"
Write-Host "             x64|x86\SQLite.Interop.dll / IrisVision.exe.config[ / hsl.dat]"
Write-Host "  [体积治理 V2.18.13] 发布包**不再含** GxIAPINET / Mv3dLpNet / MvCameraControl /"
Write-Host "             NModbus.Serial —— 本工程用不到这些厂商 SDK 与 Modbus RTU（省约 3MB）。"
Write-Host "  [V3.0.0] 发布包**不含** Mapping.txt（原名↔混淆名对照表）：只保留在混淆目录"
Write-Host "           $OutDir 内，供内部排查崩溃栈，是否外发由发布人自行决定。"
Write-Host "  [SECURITY] hsl.dat 是 HSL 商业授权文件：随包发布后请勿再转发给无关方。"