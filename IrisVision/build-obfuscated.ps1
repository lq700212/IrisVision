# ============================================================
# IrisVision 代码混淆一键发布脚本（build-obfuscated.ps1）
# ------------------------------------------------------------
# 作用：产出“防反编译 + 防篡改”的发布版程序。七步走（V3.0.19 起改走库统一混淆入口，
# V3.0.20 起接入库 Release 加固入口，V3.0.21 起按库 V2.11.5 增加 ConfuserEx 第二层 +
# 独立完整性密钥 + 清单 VERSION 行）：
#   1. MSBuild 构建 Release 版（两层混淆的共同输入）；
#   2. 第一层（改名 + 字符串）：库统一入口 ThirdParty\kaleidoscope\Tools\obfuscate-host.ps1
#      （Obfuscar 2.2.50，缺失自动下载/缓存到库 Tools\obfuscar），按 IrisVision\obfuscar.xml
#      同批处理 5 个模块：IrisVision.exe + Kaleidoscope.Core / Stores / Security / Hsl.dll，
#      并在库脚本内做断言（敏感明文消失 + JSON 契约命名空间保留）；
#   3. 把未混淆的运行依赖（UI 控件库 / 第三方 dll / 授权原生核 / SQLite interop /
#      config / hsl.dat）补进暂存目录 bin\Obfuscated-obf——ConfuserEx 从 InDir 解析
#      程序集引用，缺依赖会直接 Failed to resolve；
#   4. 第二层（方法体加密）：库入口 ThirdParty\kaleidoscope\Tools\confuse-host.ps1
#      （ConfuserEx 1.6.0：anti tamper + constants + ctrl flow + anti ildasm，**不改名**）。
#      Obfuscar 只改名/字符串 XOR，方法体 IL 仍可反编译；这一层把方法体加密、常量加密、
#      控制流打乱。顺序红线：Obfuscar → 补依赖 → ConfuserEx → guard native → 清单签名；
#   5. 库 Release 加固入口 ThirdParty\kaleidoscope\Tools\harden-release.ps1：
#        - 编译 KX_RELEASE_GUARD 版 KxSecurityNative.dll（反调试 + 启动自校验 + 内嵌
#          独立完整性公钥）覆盖 OutDir 里的 plain 版，并扫描 native 敏感明文；
#        - 对最终定稿的受保护文件生成并签名 integrity.dat（ECDSA P-256 / SHA256），
#          带 VERSION 行（= 入口 exe FileVersion 主.次.构建），脚本内再 -Verify 复核；
#        - 私钥用**独立完整性私钥** tools\IntegrityKey\*.key（与激活码签发私钥分离；
#          库 V2.11.5 托管侧 IntegrityGuard 内置对应公钥）；私钥只在厂商电脑，
#          绝不入库、绝不进 bin\Obfuscated、绝不进 zip；
#   6. IL 健康探针（tools\Check-ObfuscatedIl.ps1，对 5 个混淆模块的全部方法强制 JIT，
#      BAD_METHODS=0 才放行）+ 启动冒烟；
#   7. 打包上传用 zip（含 integrity.dat / guard 版 native；不含 Mapping.log / Confuser.log /
#      私钥；打包前再复核 integrity.dat 的签名与 VERSION）。
#
# 【红线】第 5 步生成 integrity.dat 之后，受保护文件一个字节都不能再改：
#   第 6/7 步的 IL 探针、冒烟、打包都只读它们。若要换受保护文件（如换依赖 dll），
#   必须整体重跑本脚本重新签名，不能只手改目录里的文件。
#
# 产物：
#   - 混淆加固目录：IrisVision\bin\Obfuscated\
#     （5 个混淆产物 + 未混淆依赖 + guard 版 KxSecurityNative.dll + integrity.dat
#      + Mapping.log / Confuser.log，两个日志只供内部排查，不进 zip）
#   - 上传包：bin\IrisVision_{版本号}_release.zip（可直接上传 GitHub Release）
#
# 用法（仓库根目录）：
#   & ".\IrisVision\build-obfuscated.ps1"
#   & ".\IrisVision\build-obfuscated.ps1" -VersionTag 3.0.21
#   & ".\IrisVision\build-obfuscated.ps1" -KeyFile "D:\keys\integrity-signing.key"
#
# 注意事项：
#   - 混淆只改名字/字符串/方法体形态，不改功能；混淆后 exe/dll 无法调试（PDB 失配），
#     现场排查问题请用未混淆的 Debug 版 + 日志。
#   - 每次发布前请确保 git 工作区干净（脚本只碰 bin/，不入库）。
#   - 本脚本用 AGENTS.md 里约定的 VS 企业版 MSBuild 路径；
#     换机器/版本请改下行 $MsBuild。
#   - 库 Obfuscar 工具缓存位于 ThirdParty\kaleidoscope\Tools\obfuscar\2.2.50
#     （库 gitignore 排除、不入库）；离线机器需提前放好 Obfuscar.Console.exe，
#     否则 obfuscate-host.ps1 会尝试联网下载。
#   - ConfuserEx 1.6.0 放在 ThirdParty\kaleidoscope\Tools\ConfuserEx\（库 gitignore 排除、
#     不入库）：需本机放置 Confuser.CLI.exe，缺失时脚本在构建开始前就报错中止。
#   - 第 5 步需要 VS「使用 C++ 的桌面开发」工作负载（编译 guard native）
#     与 dotnet（首次构建 IntegritySigner），并需要厂商完整性私钥；
#     缺私钥时脚本会在构建开始前就报错中止。
# ============================================================
param(
    # 可选：覆盖发布包版本号（默认取最近 git tag，去掉 v 前缀）。
    # 用途：修复版还没提交/打 tag 时，也能出正确命名的包，
    # 避免与上一版同名覆盖、现场分不清哪个是修复包。
    # 例：& .\IrisVision\build-obfuscated.ps1 -VersionTag 3.0.21
    [string]$VersionTag = "",
    # 可选：签发 integrity.dat 用的私钥路径。
    # V3.0.21：默认取仓库 tools\IntegrityKey\*.key（独立完整性私钥，与激活码私钥分离；
    # 库 V2.11.5 托管侧 IntegrityGuard 内置对应公钥）。私钥只在厂商电脑：
    # 脚本只读取它签名，绝不拷进 bin\Obfuscated，也绝不进 zip。
    [string]$KeyFile = "",
    # 可选：覆盖 integrity.dat 的 VERSION 行；默认取最终 exe 的 FileVersion 主.次.构建。
    # 库 V2.11.5 要求清单必须有 VERSION 行，且与入口 exe FileVersion 比对（防旧清单配新文件）。
    [string]$ManifestVersion = ""
)

$ErrorActionPreference = "Stop"

# ---- 路径 ----
$ScriptDir     = Split-Path -Parent $MyInvocation.MyCommand.Path   # ...\IrisVision
$RepoRoot      = Split-Path -Parent $ScriptDir                     # 仓库根
$MsBuild       = "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
$ObfuscateHost = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Tools\obfuscate-host.ps1"
# V3.0.21：库 V2.11.4+ 的第二层加固入口（ConfuserEx 1.6.0：anti tamper 方法体加密 +
# constants + ctrl flow + anti ildasm；**不改名**——改名已由 Obfuscar 做过，
# 且反射/BAML/按类型名判断的契约不允许二次改名）
$ConfuseHost   = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Tools\confuse-host.ps1"
$ConfuserExe   = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Tools\ConfuserEx\Confuser.CLI.exe"
# V3.0.20：库 Release 加固入口（guard native + 明文扫描 + 签名 integrity.dat + 复核）
$HardenScript  = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Tools\harden-release.ps1"
# 打包前复核 integrity.dat 用（-Verify 只校验、不改文件）
$MakeIntegrity = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Tools\make-integrity.ps1"
$ObfuscarCfg   = Join-Path $ScriptDir "obfuscar.xml"
$ReleaseDir    = Join-Path $ScriptDir "bin\Release"
$OutDir        = Join-Path $ScriptDir "bin\Obfuscated"
# V3.0.21：Obfuscar 暂存目录（第一层产物 + 未混淆依赖；作为 ConfuserEx 的 InDir）。
# ConfuserEx 要求 OutDir 开始为空，故两层的输入/输出目录必须分开。
$ObsDir        = Join-Path $ScriptDir "bin\Obfuscated-obf"
$LibsDir       = Join-Path $ScriptDir "libs"
# V2.18.2：HSL/SQLite 依赖来自 ThirdParty/kaleidoscope 库（submodule，离线 HintPath 引用），
# 混淆产物目录必须补齐这些 dll，否则发布版启动即报“找不到程序集”。
$KxLibsDir     = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Kaleidoscope\libs"

# V3.0.19：5 个模块同批混淆（4 个库分层 + 宿主 exe）。
# V3.0.21：同一份清单也喂给 ConfuserEx（第二层只做方法体/常量/控制流，不改名）。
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
if (-not (Test-Path $ConfuseHost))   { throw "找不到库 ConfuserEx 入口：$ConfuseHost（请把子模块 kaleidoscope 更新到 V2.11.4+）" }
if (-not (Test-Path $ConfuserExe))   { throw "找不到 ConfuserEx 1.6.0：$ConfuserExe（库 Tools\ConfuserEx 已 gitignore，需本机放置 Confuser.CLI.exe）" }
if (-not (Test-Path $HardenScript))  { throw "找不到库 Release 加固入口：$HardenScript（请确认子模块 kaleidoscope 已更新到含 Tools\harden-release.ps1 的版本）" }
if (-not (Test-Path $MakeIntegrity)) { throw "找不到库完整性清单脚本：$MakeIntegrity（请确认子模块 kaleidoscope 已更新）" }
if (-not (Test-Path $ObfuscarCfg))   { throw "找不到混淆配置：$ObfuscarCfg" }

# ---- 签发密钥定位（V3.0.21：独立完整性密钥）----
# integrity.dat 必须由厂商私钥签名（ECDSA P-256），程序内只有公钥验签。
# 【为什么换密钥】库 V2.11.5 起完整性验签密钥与激活码签发密钥**分离**：
#   私钥 = 仓库 tools\IntegrityKey\*.key（DPAPI 保护，.gitignore 忽略，只在厂商电脑）；
#   公钥 = 仓库 tools\IntegrityKey\integrity-pubkey.txt（入库，须与库 IntegrityGuard.PubKeyB64 同值）。
# 脚本只把私钥路径传给库加固入口，绝不复制进 bin\Obfuscated，也绝不进发布包。
# 提前定位，缺了立即中止（别等构建完才报错）。
if (-not $KeyFile) {
    $keyDir = Join-Path $RepoRoot "tools\IntegrityKey"
    $keyHit = @(Get-ChildItem -LiteralPath $keyDir -Filter "*.key" -File -ErrorAction SilentlyContinue |
        Sort-Object Name | Select-Object -First 1)
    if ($keyHit.Count -lt 1) {
        throw ("找不到完整性签发私钥（{0}\*.key）。请用 -KeyFile <私钥路径> 指定；私钥只在厂商电脑，绝不入库/进发布包。" -f $keyDir)
    }
    $KeyFile = $keyHit[0].FullName
}
if (-not (Test-Path -LiteralPath $KeyFile -PathType Leaf)) {
    throw "指定的签发私钥不存在：$KeyFile"
}
$KeyFileFull = (Resolve-Path -LiteralPath $KeyFile).Path

# 完整性验签公钥（入库）：必须与库托管侧 IntegrityGuard.PubKeyB64 同值，
# 否则托管完整性校验全失败（Release 直接判未授权）。这里提前比对，避免签完才发现。
$PubKeyFile = Join-Path $RepoRoot "tools\IntegrityKey\integrity-pubkey.txt"
if (-not (Test-Path -LiteralPath $PubKeyFile -PathType Leaf)) {
    throw "找不到完整性公钥：$PubKeyFile（须与库 IntegrityGuard.PubKeyB64 同值并入库保管）"
}
$PubKeyB64 = ([IO.File]::ReadAllText($PubKeyFile, [Text.Encoding]::UTF8)).Trim()
if (-not $PubKeyB64) { throw "完整性公钥文件为空：$PubKeyFile" }
$GuardSrc = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Kaleidoscope\Security\IntegrityGuard.cs"
if (Test-Path -LiteralPath $GuardSrc) {
    $guardText = [IO.File]::ReadAllText($GuardSrc, [Text.Encoding]::UTF8)
    if (-not $guardText.Contains($PubKeyB64)) {
        throw ("完整性公钥与库 IntegrityGuard.PubKeyB64 不一致：{0}。换钥必须同步库源码并重编库，否则发布版托管完整性校验必失败。" -f $PubKeyFile)
    }
}

Write-Host "[1/7] 构建 Release ..." -ForegroundColor Cyan
Push-Location $ScriptDir
try {
    & $MsBuild ".\IrisVision.csproj" /p:Configuration=Release /p:Platform=AnyCPU /t:Build /nologo /v:m /m
    if ($LASTEXITCODE -ne 0) { throw "Release 构建失败（MSBuild 退出码 $LASTEXITCODE）" }
    if (-not (Test-Path (Join-Path $ReleaseDir "IrisVision.exe"))) {
        throw "构建产物缺失：Release\IrisVision.exe"
    }
} finally { Pop-Location }

Write-Host "[2/7] 第一层：库统一混淆入口（Obfuscar 2.2.50，5 模块同批改名）..." -ForegroundColor Cyan
# 两个目录都清空重建（防混入过期产物）：
#   $ObsDir = Obfuscar 产物 + 第 3 步补入的未混淆依赖（作为 ConfuserEx 的 InDir）；
#   $OutDir = ConfuserEx 最终产物（ConfuserEx 要求 OutDir 开始为空）。
# 注意：obfuscate-host.ps1 / confuse-host.ps1 都是库统一入口，内部用 exit 0/1 退出，
# 必须以子进程方式调用（不能直接 & 调用，否则会把本脚本进程一起退出）。
# 断言在补齐第三方依赖之前执行——它扫描 OutPath 顶层全部 dll/exe，若此时已拷入
# 未混淆的 UI 控件库/第三方 dll，里面仍含原类型名会误报。
if (Test-Path $ObsDir) { Remove-Item $ObsDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $ObsDir | Out-Null
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
# Obfuscar 2.2.50 把“原名 ↔ 混淆名”重命名对照表写进 LogFile 开头（不再单独
# 产出 Mapping.txt）。先落暂存目录，ConfuserEx 完成后拷回混淆目录供内部排查崩溃栈；
# 打包固定清单不会包含它，绝不外发。
$ObfuscarLog = Join-Path $ObsDir "Mapping.log"
& powershell -NoProfile -ExecutionPolicy Bypass -File $ObfuscateHost `
    -Config $ObfuscarCfg `
    -InPath $ReleaseDir `
    -OutPath $ObsDir `
    -LogFile $ObfuscarLog `
    -VerifyPlaintextGone $VerifyPlaintextGone `
    -RequireAscii $RequireAscii
if ($LASTEXITCODE -ne 0) { throw "库统一混淆入口失败（退出码 $LASTEXITCODE），详见上方 [obfuscate-host] 输出" }
foreach ($name in $ObfuscatedModules) {
    if (-not (Test-Path (Join-Path $ObsDir $name))) {
        throw "Obfuscar 混淆产物缺失：bin\Obfuscated-obf\$name"
    }
}

Write-Host "[3/7] 把未混淆的运行依赖补进暂存目录（供 ConfuserEx 解析引用）..." -ForegroundColor Cyan
# 以下都是“不参与混淆”的运行依赖，断言通过后原样拷贝：
#   - Kaleidoscope.UI.WinForms.dll：宿主多处按控件类型名/命名空间字符串判断
#     （UiRound 圆角约定、LoginForm 找 KxPillShell、AppTheme 跳过库命名空间），
#     必须保持未混淆。
#   - 第三方 dll / 授权原生核 / SQLite interop / config / hsl.dat：
#     有反射或原生调用，混淆必崩。
# 【为什么要先补进 InDir】ConfuserEx 从 InDir 解析被处理模块的程序集引用，
# 缺 Newtonsoft.Json / NModbus / HslCommunication / UI 库等会直接 Failed to resolve。
Copy-Item (Join-Path $LibsDir "Newtonsoft.Json.dll") $ObsDir -Force
Copy-Item (Join-Path $LibsDir "NModbus.dll")         $ObsDir -Force
# V2.18.2：S7-300 通讯用 HSL（HslCommunication），S7 中转 + 本地报表依赖
# System.Data.SQLite（+ x64/x86 原生 interop）。
# 注意：这两个 dll 的二进制放在库的 libs\ 下（离线 HintPath 引用）。
foreach ($name in @("HslCommunication.dll", "System.Data.SQLite.dll")) {
    $src = Join-Path $KxLibsDir $name
    if (-not (Test-Path $src)) { throw "缺少库依赖：$src（先执行 git submodule update --init）" }
    Copy-Item $src $ObsDir -Force
}
# V2.18.13：WinForms 圆角控件库（Kaleidoscope.UI.WinForms，不参与混淆）。
# ⚠️ 漏拷它会让 IL 健康探针在 JIT 时抛 FileNotFoundException（缺依赖程序集），
#    表现为一堆“依赖缺失 WARN”——那是误报，不是 IL 损坏。
$UiDll = Join-Path $ReleaseDir "Kaleidoscope.UI.WinForms.dll"
if (-not (Test-Path $UiDll)) { throw "缺少 UI 控件库：$UiDll（Release 构建未生成）" }
Copy-Item $UiDll $ObsDir -Force
# V3.0.14：授权原生核（kaleidoscope V2.10.10+ 下沉，LicenseGate 是它的 P/Invoke 薄封装）。
# KxNative 只在 exe 同目录（BaseDirectory）按绝对路径加载 KxSecurityNative.dll，
# 漏拷会让发布版全部授权判定按“未激活”锁定。Release 构建已由 IrisVision.csproj 的
# BuildKxSecurityNative/CopyKxSecurityNative 目标产出 x64 版并放到 bin\Release；
# 第 5 步会再用 KX_RELEASE_GUARD 版覆盖它（那时才能签进 integrity.dat）。
$KxNativeDll = Join-Path $ReleaseDir "KxSecurityNative.dll"
if (-not (Test-Path $KxNativeDll)) { throw "缺少授权原生核：$KxNativeDll（Release 构建未产出；先构建 IrisVision Release）" }
Copy-Item $KxNativeDll $ObsDir -Force
# SQLite 原生 interop：运行时按进程位数从 exe 目录的 x64/x86 子目录加载，缺了报表库打不开
foreach ($arch in @("x64", "x86")) {
    $srcDir = Join-Path $KxLibsDir $arch
    $dstDir = Join-Path $ObsDir $arch
    if (-not (Test-Path (Join-Path $srcDir "SQLite.Interop.dll"))) { throw "缺少 SQLite interop：$srcDir" }
    New-Item -ItemType Directory -Force -Path $dstDir | Out-Null
    Copy-Item (Join-Path $srcDir "SQLite.Interop.dll") $dstDir -Force
}
# HSL 商业授权文件（不入库；构建前放 Resources\hsl.dat）：存在就随包发布，
# 缺失时只告警——未授权版 HSL 受限流运行，程序能起但不适合长时间生产。
$HslDat = Join-Path $ScriptDir "Resources\hsl.dat"
if (Test-Path $HslDat) { Copy-Item $HslDat $ObsDir -Force }
else { Write-Host "  [WARN] 未找到 Resources\hsl.dat：发布版 HSL 将按未授权受限流运行" -ForegroundColor Yellow }
if (Test-Path (Join-Path $ReleaseDir "IrisVision.exe.config")) {
    Copy-Item (Join-Path $ReleaseDir "IrisVision.exe.config") $ObsDir -Force
}

# ---- [4/7] 第二层加固：ConfuserEx（anti tamper + constants + ctrl flow，不改名）----
# 【为什么加这一层】Obfuscar 只改名 + XOR 字符串，方法体 IL 仍可反编译；
# ConfuserEx 1.6.0 的 anti tamper 把方法体加密、constants 加密常量、ctrl flow 打乱控制流，
# 且**不启用 rename**（改名已由 Obfuscar 做过；反射/BAML/按类型名判断的契约不允许二次改名）。
# 【顺序】它改写 IL，必须排在 guard native 与 integrity.dat 签名之前（签名算最终哈希）；
# 【InDir 必须含依赖】confuse-host.ps1 从 InDir 解析程序集引用，第 3 步已补齐；
# 脚本处理完模块后会把其余文件原样带到 OutDir（x64/x86 子目录也整目录复制）。
Write-Host "`n[4/7] 第二层加固：ConfuserEx（anti tamper + constants + ctrl flow，不改名）..." -ForegroundColor Cyan
$ConfuseLog = Join-Path $OutDir "Confuser.log"
$moduleArg = ($ObfuscatedModules -join ",")
& powershell -NoProfile -ExecutionPolicy Bypass -File $ConfuseHost `
    -InDir $ObsDir `
    -OutDir $OutDir `
    -Modules $moduleArg `
    -ConfuserExe $ConfuserExe `
    -LogFile $ConfuseLog
if ($LASTEXITCODE -ne 0) { throw "库 ConfuserEx 入口失败（退出码 $LASTEXITCODE），详见上方 [confuse-host] 输出" }
foreach ($name in $ObfuscatedModules) {
    if (-not (Test-Path (Join-Path $OutDir $name))) { throw "ConfuserEx 产物缺失：bin\Obfuscated\$name" }
}
# 重命名对照表回到混淆目录（仅内部排查；不进 zip）
if (Test-Path $ObfuscarLog) { Copy-Item $ObfuscarLog $OutDir -Force }

# ---- [5/7] 库 Release 加固入口（V3.0.20 引入，V3.0.21 加独立密钥/VERSION，不可删除/跳过）----
# 调库统一入口 harden-release.ps1，按「guard native → 明文扫描 → 签名 → 复核」顺序收口：
#   1) 编译 KX_RELEASE_GUARD 版 KxSecurityNative.dll（反调试 + 启动自校验 + 内嵌完整性公钥）
#      并覆盖 OutDir 里的 plain 版（所以必须在 ConfuserEx 之后执行）；
#   2) 扫描 native 敏感明文，确认编译期去明文生效；
#   3) 对「最终定稿」的受保护文件（5 个混淆模块 + 顶层未混淆运行依赖 [+ hsl.dat]）
#      生成并签名 integrity.dat（ECDSA P-256 / SHA256）；KxSecurityNative.dll 由库脚本
#      自动补入清单（guard 自身必须受保护，防被替换绕过）；
#   4) 脚本内部已调 make-integrity.ps1 -Verify 复核一遍。
# 【红线】本步骤之后受保护文件一个字节都不能再改：IL 探针 / 冒烟 / 打包只读它们。
# 【注意】x64/x86\SQLite.Interop.dll 是子目录文件，本工程的受保护清单只列顶层文件名
#   （两个 interop 仍随 zip 固定清单发布，只是不进签名清单）。
Write-Host "`n[5/7] 库 Release 加固（ReleaseGuard native + 签名 integrity.dat）..." -ForegroundColor Cyan
# 清单 VERSION 行必须等于入口 exe 的 FileVersion 主.次.构建：
# native（KX_INTEGRITY_REQUIRE_VERSION）与托管 IntegrityGuard 都会比对，
# 防“旧清单配新 exe”。ConfuserEx 不改版本资源，故从最终 exe 现读。
if (-not $ManifestVersion) {
    $exeVer = (Get-Item -LiteralPath (Join-Path $OutDir "IrisVision.exe")).VersionInfo
    $ManifestVersion = "$($exeVer.FileMajorPart).$($exeVer.FileMinorPart).$($exeVer.FileBuildPart)"
}
Write-Host "  清单 VERSION 行 = $ManifestVersion（入口 exe FileVersion 主.次.构建）"
$protectedFiles = @(
    "IrisVision.exe",
    "Kaleidoscope.Core.dll",
    "Kaleidoscope.Stores.dll",
    "Kaleidoscope.Security.dll",
    "Kaleidoscope.Hsl.dll",
    "Newtonsoft.Json.dll",
    "NModbus.dll",
    "HslCommunication.dll",
    "Kaleidoscope.UI.WinForms.dll",
    "System.Data.SQLite.dll",
    "IrisVision.exe.config"
)
if (Test-Path (Join-Path $OutDir "hsl.dat")) { $protectedFiles += "hsl.dat" }
$protectedFilesArg = $protectedFiles -join ","
& powershell -NoProfile -ExecutionPolicy Bypass -File $HardenScript `
    -TargetDir $OutDir `
    -Files $protectedFilesArg `
    -KeyFile $KeyFileFull `
    -PubKeyB64 $PubKeyB64 `
    -Version $ManifestVersion `
    -IntegrityPubKeyB64 $PubKeyB64 `
    -RequireIntegrityVersion
if ($LASTEXITCODE -ne 0) {
    throw "库 Release 加固入口失败（退出码 $LASTEXITCODE），详见上方 [harden] 输出"
}
if (-not (Test-Path (Join-Path $OutDir "integrity.dat"))) {
    throw "加固产物缺失：bin\Obfuscated\integrity.dat"
}

# ---- [6/7] IL 健康探针 + 启动冒烟（2026-12-02 现场事故防线，不可删除/跳过）----
# 历史事故：旧版 Obfuscar 2.2.010716 的 HideStrings 会向部分方法注入无效 IL，
# 构建期完全正常，只有方法被 JIT 才抛 InvalidProgramException（界面/日志显示
# “公共语言运行时检测到无效的程序”）。当时坏掉 S7RelayService.FullRewriteNoLock
# → 建连即崩 → 断线重连死循环 → MES 心跳全丢。
# V3.0.19 起 HideStrings 在 Obfuscar 2.2.50 下恢复开启（实测 5 模块全量 JIT 通过），
# V3.0.21 起又叠了 ConfuserEx anti tamper（同样改写方法体），探针必须继续守住：
# 用 RuntimeHelpers.PrepareMethod 对全部方法强制预编译，任何坏方法立即阻止打包。
# 注意：必须在“补齐运行依赖之后”执行，探针要能解析到全部被引用的 dll。
Write-Host "`n[6/7] 混淆产物 IL 健康探针 ..." -ForegroundColor Cyan
$IlChecker = Join-Path $ScriptDir "tools\Check-ObfuscatedIl.ps1"
if (-not (Test-Path $IlChecker)) { throw "找不到 IL 检查脚本：$IlChecker" }
& powershell -NoProfile -ExecutionPolicy Bypass -File $IlChecker -Dir $OutDir
if ($LASTEXITCODE -ne 0) {
    throw "混淆产物 IL 检查未通过（退出码 $LASTEXITCODE）：存在被混淆器写坏的方法，禁止发布！详见上方 [ILCHECK-FAIL] 列表"
}

# 冒烟：启动混淆版 exe，6 秒后确认进程还活着（没崩在启动/反序列化/完整性校验阶段）。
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

Write-Host "`n[7/7] 打包上传用 zip ..." -ForegroundColor Cyan
# 打包前清掉冒烟产生的运行时目录（上传包只含程序文件，不含运行时日志/配置/授权状态）
foreach ($runtimeDir in @("Logs", "Config", "MainSetting")) {
    $rp = Join-Path $OutDir $runtimeDir
    if (Test-Path $rp) { Remove-Item $rp -Recurse -Force }
}
# 打包前再复核一次 integrity.dat（验签 + 受保护文件哈希 + VERSION）：确认受保护文件在
# 探针/冒烟/清理运行时目录之后一个字节都没变；任何不一致立即中止，绝不把坏包发出去。
# 注意：-Verify 只读校验，不修改任何文件，也不会动打包清单。
& powershell -NoProfile -ExecutionPolicy Bypass -File $MakeIntegrity -Verify -TargetDir $OutDir `
    -Header "RFIDPOSTPRO-INTEGRITY-V1" -PubKeyB64 $PubKeyB64 -Version $ManifestVersion
if ($LASTEXITCODE -ne 0) {
    throw "打包前 integrity.dat 复核失败（退出码 $LASTEXITCODE）：受保护文件与签名清单不一致，禁止打包！"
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
# V3.0.21 起 Confuser.log 同样只留在混淆目录，不进 zip。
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
    (Join-Path $OutDir "integrity.dat"),
    (Join-Path $OutDir "System.Data.SQLite.dll"),
    (Join-Path $OutDir "x64"),
    (Join-Path $OutDir "x86")
)
$HslDatOut = Join-Path $OutDir "hsl.dat"
if (Test-Path $HslDatOut) { $PackFiles += $HslDatOut }
foreach ($f in $PackFiles) { if (-not (Test-Path $f)) { throw "打包文件缺失：$f" } }
Compress-Archive -Path $PackFiles -DestinationPath $ZipPath -Force

Write-Host "`n混淆发布完成！`n  - 混淆目录：$OutDir`n  - 上传包：$ZipPath" -ForegroundColor Green
Write-Host "  已混淆（两层：Obfuscar 改名 + ConfuserEx 方法体加密）："
Write-Host "             IrisVision.exe / Kaleidoscope.Core|Stores|Security|Hsl.dll"
Write-Host "  未混淆（原样随包）：Newtonsoft.Json.dll / NModbus.dll / HslCommunication.dll /"
Write-Host "             System.Data.SQLite.dll / Kaleidoscope.UI.WinForms.dll / KxSecurityNative.dll（ReleaseGuard 加固版）/"
Write-Host "             integrity.dat / x64|x86\SQLite.Interop.dll / IrisVision.exe.config[ / hsl.dat]"
Write-Host "  [V3.0.21] 两层混淆：Obfuscar 2.2.50（改名 + 字符串加密）+ ConfuserEx 1.6.0"
Write-Host "            （anti tamper 方法体加密 + constants + ctrl flow + anti ildasm，不改名）；"
Write-Host "            integrity.dat 用独立完整性密钥签发并带 VERSION=$ManifestVersion（ECDSA P-256），"
Write-Host "            受保护文件 $($protectedFiles.Count + 1) 个（含自动补入的 KxSecurityNative.dll）；"
Write-Host "            打包前已用 make-integrity.ps1 -Verify 复核通过；签发私钥未进目录、未进 zip。"
Write-Host "  [体积治理 V2.18.13] 发布包**不再含** GxIAPINET / Mv3dLpNet / MvCameraControl /"
Write-Host "             NModbus.Serial —— 本工程用不到这些厂商 SDK 与 Modbus RTU（省约 3MB）。"
Write-Host "  [V3.0.19] 发布包**不含** Mapping.log（原名↔混淆名对照与混淆日志）：只保留在混淆目录"
Write-Host "           $OutDir 内，供内部排查崩溃栈，是否外发由发布人自行决定。"
Write-Host "  [SECURITY] hsl.dat 是 HSL 商业授权文件：随包发布后请勿再转发给无关方。"
