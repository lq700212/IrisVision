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
#   6. 代码签名（V3.0.22 新增，参考 RFIDPostPro 的做法）：signtool 给最终二进制裁
#      Authenticode 签名——无正式证书时自动生成**自签开发证书**
#      （%USERPROFILE%\.irisvision\irisvision-dev.pfx，不入库、不进发布包），
#      支持 -CertPfx / -CertPwd / -TimestampUrl / -SkipSign。
#      【顺序红线】签名会改文件字节，必须排在「guard native 就位」之后、
#      「算清单哈希」之前，否则清单哈希与文件对不上（校验恒失败）。
#   7. 重新生成 integrity.dat（V3.0.22 新增）：签名改过字节后原清单哈希失效，
#      故用同一把私钥重算清单（并把 x64\x86\SQLite.Interop.dll 一并纳入保护范围
#      ——此前这两个原生 DLL 不在清单内，可被替换而不被发现），随后 -Verify 复核。
#   8. IL 健康探针（tools\Check-ObfuscatedIl.ps1，对 5 个混淆模块的全部方法强制 JIT，
#      BAD_METHODS=0 才放行）+ 启动冒烟；
#   9. 打包上传用 zip（含 integrity.dat / guard 版 native；不含 Mapping.log / Confuser.log /
#      私钥；打包前再复核 integrity.dat 的签名与 VERSION，打包后做发布包自检）。
#
# 【红线】第 5 步生成 integrity.dat 之后，受保护文件一个字节都不能再改：
#   第 6/7 步的 IL 探针、冒烟、打包都只读它们。若要换受保护文件（如换依赖 dll），
#   必须整体重跑本脚本重新签名，不能只手改目录里的文件。
#
# 产物：
#   - 混淆加固目录：IrisVision\bin\Obfuscated\
#     （5 个混淆产物 + 未混淆依赖 + guard 版 KxSecurityNative.dll + integrity.dat
#      + 已签名二进制；**目录内不放任何日志**——V3.0.22 起混淆日志一律落
#      IrisVision\bin\Internal\，避免整目录误发现场时把改名对照表送出去）
#   - 内部排查目录：IrisVision\bin\Internal\（Mapping.log 改名对照 + Confuser.log）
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
    [string]$ManifestVersion = "",
    # V3.0.22：跳过 Authenticode 代码签名。
    # 【为什么默认要签】发布物一旦被替换/重打包，Windows 侧没有任何信号能区分官方产物与
    #   篡改产物；自签证书虽不建立公信链（仍显示“未知发布者”），但能让「签名被剥离/被
    #   替换」变成一个可被部署方自动检测的事实（Get-AuthenticodeSignature 状态变 UnknownError），
    #   并与 integrity.dat 的哈希校验形成双保险。
    # 【正式证书】拿到 OV/EV 代码签名证书后，用 -CertPfx <pfx> -CertPwd <密码> 即可覆盖自签；
    #   时间戳服务默认不连（离线可构建），需要时用 -TimestampUrl 指定。
    [switch]$SkipSign,
    # V3.0.22：正式代码签名证书（pfx）路径；缺省用自签开发证书（首次自动生成）。
    [string]$CertPfx = "",
    # V3.0.22：证书密码；缺省读环境变量 IRIS_SIGN_PWD，再用证书路径同名 .pwd 文件。
    [string]$CertPwd = "",
    # V3.0.22：RFC3161 时间戳服务地址（缺省不连时间戳，避免离线构建失败）。
    [string]$TimestampUrl = "",
    # V3.0.22：跳过"混淆产物端到端通讯门禁"（第 8.5 步）。
    # 【为什么不默认跳过】IL 探针只能证明"方法没被写坏"，证明不了"逻辑还是对的"——
    #   V2.18.10 的事故形态正是"IL 全合法但协议行为全错"。这步用 mock 全链路真跑一遍
    #   混淆产物（汇川三通道 + 扫码枪 + 双相机 + S7-300/MES + NG 路径），约 60 秒。
    # 【什么时候才该跳过】离线/无 python 的构建机；**正式发布前请务必补跑**。
    [switch]$SkipE2E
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
# V3.0.22：内部排查目录（P0 隔离）——混淆日志（Mapping.log 改名对照 + Confuser.log）
# 一律落这里，**绝不进 bin\Obfuscated**（那个目录会被人整目录拷到现场，
# 一旦带上 Mapping.log 就等于把 3700+ 条改名对照表直接送给逆向者，第一层混淆当场归零）。
$InternalDir   = Join-Path $ScriptDir "bin\Internal"

# ---- signtool 定位（V3.0.22 代码签名用）----
# signtool 随 Windows SDK 装，路径形如
#   C:\Program Files (x86)\Windows Kits\10\bin\<版本>\x64\signtool.exe
# 取版本号最大的一个；找不到就返回空（调用方降级为"不签名"并告警，绝不因此中断出包）。
function Find-Signtool {
    $kitRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (-not (Test-Path $kitRoot)) { return $null }
    $hit = Get-ChildItem -LiteralPath $kitRoot -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | ForEach-Object {
            $p = Join-Path $_.FullName "x64\signtool.exe"
            if (Test-Path -LiteralPath $p) { $p }
        } | Select-Object -First 1
    if ($hit) { return $hit }
    return $null
}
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

# ---- 完整性清单首行 header（V3.0.23：按项目隔离）----
# 本项目用自己的 header 与自己的完整性签名私钥，与 RFIDPostPro 等项目完全分开。
# 【为什么要隔离】① 任一项目私钥泄露不会连带击穿其它项目；② 排障时看到本项目名，
#   不会误以为是"另一个项目的包"。
# 【同源保证】这个值同时喂给：库 make-integrity（清单首行）、库 harden-release →
#   build-native（native 期望的 header）、宿主 csproj → 库 Security（托管期望的 header），
#   四处同源，不会出现"清单写新 header、校验方认旧 header"的错配。
$IntegrityHeader = 'IRISVISION-INTEGRITY-V1'
# ---- 签发密钥定位（V3.0.21：独立完整性密钥）----
# integrity.dat 必须由厂商私钥签名（ECDSA P-256），程序内只有公钥验签。
# 【为什么换密钥】库 V2.11.5 起完整性验签密钥与激活码签发密钥**分离**：
#   私钥 = 仓库 tools\IntegrityKey\*.key（DPAPI 保护，.gitignore 忽略，只在厂商电脑）；
#   公钥 = 仓库 tools\IntegrityKey\integrity-pubkey.txt（入库；V3.0.23 起**构建期注入**库：宿主 csproj 把它传给库，编进 Kaleidoscope.Security.dll 与 native）。
# 脚本只把私钥路径传给库加固入口，绝不复制进 bin\Obfuscated，也绝不进发布包。
# 提前定位，缺了立即中止（别等构建完才报错）。
if (-not $KeyFile) {
    $keyDir = Join-Path $RepoRoot "tools\IntegrityKey"
    # V3.0.23：优先用本项目专用私钥 irisvision-integrity.key（防止目录里有多把 key 时选错，
    # 那会导致"签出来的清单与程序内公钥不配对"→ 完整性校验恒失败、软件被判未激活）。
    $preferred = Join-Path $keyDir "irisvision-integrity.key"
    $keyHit = @()
    if (Test-Path -LiteralPath $preferred -PathType Leaf) {
        $keyHit = @(Get-Item -LiteralPath $preferred)
    } else {
        $keyHit = @(Get-ChildItem -LiteralPath $keyDir -Filter "*.key" -File -ErrorAction SilentlyContinue |
            Sort-Object Name | Select-Object -First 1)
    }
    if ($keyHit.Count -lt 1) {
        throw ("找不到完整性签发私钥（{0}\*.key）。请用 -KeyFile <私钥路径> 指定；私钥只在厂商电脑，绝不入库/进发布包。" -f $keyDir)
    }
    $KeyFile = $keyHit[0].FullName
}
if (-not (Test-Path -LiteralPath $KeyFile -PathType Leaf)) {
    throw "指定的签发私钥不存在：$KeyFile"
}
$KeyFileFull = (Resolve-Path -LiteralPath $KeyFile).Path

# 完整性验签公钥（入库）：必须与宿主 csproj 注入的值一致（V3.0.23 起不再硬编码在库里），
# 否则托管完整性校验全失败（Release 直接判未授权）。这里提前比对，避免签完才发现。
$PubKeyFile = Join-Path $RepoRoot "tools\IntegrityKey\integrity-pubkey.txt"
if (-not (Test-Path -LiteralPath $PubKeyFile -PathType Leaf)) {
    throw "找不到完整性公钥：$PubKeyFile（须与宿主 csproj 的 KxIntegrityPubKeyFile 指向同一文件，并入库保管）"
}
$PubKeyB64 = ([IO.File]::ReadAllText($PubKeyFile, [Text.Encoding]::UTF8)).Trim()
# 宿主 csproj 必须从**同一个文件**取公钥（否则两边各用一处值 → 迟早对不上，
# 而对不上的表现是"发布版完整性校验恒失败、软件被判未激活"，现场极难定位）。
$HostProjForPub = Join-Path $RepoRoot "IrisVision\IrisVision.csproj"
if (Test-Path -LiteralPath $HostProjForPub) {
    $projText = [IO.File]::ReadAllText($HostProjForPub, [Text.Encoding]::UTF8)
    $mPubFile = [regex]::Match($projText, '<KxIntegrityPubKeyFile>([^<]+)</KxIntegrityPubKeyFile>')
    if ($mPubFile.Success) {
        $projPubFile = $mPubFile.Groups[1].Value.Replace('$(MSBuildProjectDirectory)', (Join-Path $RepoRoot "IrisVision"))
        if (-not [IO.Path]::GetFullPath($projPubFile).Equals([IO.Path]::GetFullPath($PubKeyFile))) {
            throw ("宿主 csproj 的公钥来源与发布脚本读取的公钥文件不是同一个：`n  csproj: {0}`n  脚本 : {1}`n  必须统一，否则发布版完整性校验恒失败。" -f $projPubFile, $PubKeyFile)
        }
    }
}
if (-not $PubKeyB64) { throw "完整性公钥文件为空：$PubKeyFile" }
# 【V3.0.23 断言改造】库 V2.11.7 起 IntegrityGuard 的 header/公钥改为**构建期注入**
# （宿主 csproj 传 KxIntegrityHeader/KxIntegrityPubKeyB64 → 库 csproj 生成 KxIntegrityConfig.cs
#  → 编进 Kaleidoscope.Security.dll）。所以"公钥字面量出现在库源码里"这条老断言已不适用。
#
# 【为什么库里的 #else 回落值必须保持旧值】库是 10 个宿主共用的子模块：回落分支是
# "**没有注入的宿主**"的路径，它们仍用历史完整性公钥。IrisVision 换成自己的密钥后，
# 若把库的回落值也换成新公钥 → 那些宿主签出的清单验签全失败（会被判未激活）。
# 因此**库回落值保持不变**（零影响其它宿主），本项目走注入路径。
#
# 构建前校验（任一不满足立即中止，否则发布版完整性校验必失败、软件被判未激活）：
#   ① 库源码存在构建期注入分支（库版本对得上）；
#   ② 宿主 csproj 注入的 header == 本脚本期望的 header（两侧不能各写各的）；
#   ③ 宿主 csproj 的公钥来源文件 == 本脚本读的公钥文件（不能一个用文件、一个用硬编码）。
$GuardSrc = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Kaleidoscope\Security\IntegrityGuard.cs"
if (-not (Test-Path -LiteralPath $GuardSrc)) {
    throw ("找不到库完整性校验源码：{0}" -f $GuardSrc)
}
$guardText = [IO.File]::ReadAllText($GuardSrc, [Text.Encoding]::UTF8)
if (-not $guardText.Contains("KX_INTEGRITY_PUBKEY_B64")) {
    throw ("库 IntegrityGuard.cs 未包含编译期注入分支（KX_INTEGRITY_PUBKEY_B64）：{0}。请先升级库到 V2.11.7+ 再发布。" -f $GuardSrc)
}
if (-not $guardText.Contains("KX_INTEGRITY_CONFIG_GENERATED")) {
    throw ("库 IntegrityGuard.cs 未包含构建期注入分支（KX_INTEGRITY_CONFIG_GENERATED）：{0}。请先升级库到 V2.11.7+ 再发布。" -f $GuardSrc)
}
$hostProj = Join-Path $RepoRoot "IrisVision\IrisVision.csproj"
if (-not (Test-Path -LiteralPath $hostProj)) { throw ("找不到宿主工程文件：{0}" -f $hostProj) }
$hostProjText = [IO.File]::ReadAllText($hostProj, [Text.Encoding]::UTF8)
if (-not $hostProjText.Contains('KxIntegrityHeader')) {
    throw ("宿主 csproj 缺少 KxIntegrityHeader 注入（{0}）。没有它，库会回落默认 header，native 与清单首行会错配。" -f $hostProj)
}
if ($hostProjText.Contains("<KxIntegrityHeader>" + $IntegrityHeader + "</KxIntegrityHeader>") -eq $false) {
    throw ("宿主 csproj 的 KxIntegrityHeader 不是 {0}（当前脚本期望值）。请同步宿主 csproj 与发布脚本。" -f $IntegrityHeader)
}
Write-Host ("  完整性隔离配置已核对：header={0}，公钥长度={1}（库托管侧 / native / 清单三处同源）" -f $IntegrityHeader, $PubKeyB64.Length)

Write-Host "[1/9] 构建 Release ..." -ForegroundColor Cyan
Push-Location $ScriptDir
try {
    & $MsBuild ".\IrisVision.csproj" /p:Configuration=Release /p:Platform=AnyCPU /t:Build /nologo /v:m /m
    if ($LASTEXITCODE -ne 0) { throw "Release 构建失败（MSBuild 退出码 $LASTEXITCODE）" }
    if (-not (Test-Path (Join-Path $ReleaseDir "IrisVision.exe"))) {
        throw "构建产物缺失：Release\IrisVision.exe"
    }
    # 【V3.0.23 构建后断言】真正固化进程序集的值必须与仓库公钥文件、header 常量一致。
    #   这是整套"按项目隔离"链路的最后一环校验：库 csproj 生成 KxIntegrityConfig.cs →
    #   编进 Kaleidoscope.Security.dll。任一环没生效，发布版完整性校验就会恒失败
    #   （现场表现：软件被判"未激活"，系统配置打不开）。
    $cfgGen = Join-Path $RepoRoot "ThirdParty\kaleidoscope\Kaleidoscope.Security\obj\Release\KxIntegrityConfig.cs"
    if (-not (Test-Path -LiteralPath $cfgGen)) {
        throw ("完整性配置未生成：{0}`n  说明宿主 csproj 的 ProjectReference 没把 KxIntegrityHeader/KxIntegrityPubKeyB64/KxIntegrityInjected 传进库项目。" -f $cfgGen)
    }
    $cfgText = [IO.File]::ReadAllText($cfgGen, [Text.Encoding]::UTF8)
    $mHdr = [regex]::Match($cfgText, 'Header\s*=\s*"([^"]*)"')
    $mPub = [regex]::Match($cfgText, 'PubKeyB64\s*=\s*"([^"]*)"')
    if (-not $mHdr.Success -or -not $mPub.Success) {
        throw ("完整性配置内容异常（无法解析 Header/PubKeyB64）：{0}" -f $cfgGen)
    }
    if ($mHdr.Groups[1].Value -cne $IntegrityHeader) {
        throw ("固化进程序集的 header 与期望不一致：期望 {0}，实际 {1}" -f $IntegrityHeader, $mHdr.Groups[1].Value)
    }
    if ($mPub.Groups[1].Value -cne $PubKeyB64) {
        throw ("固化进程序集的完整性公钥与仓库公钥文件不一致（长度 {0} vs {1}）。`n  发布版会因验签失败被判未激活，禁止继续！" -f $mPub.Groups[1].Value.Length, $PubKeyB64.Length)
    }
    Write-Host ("  完整性隔离配置已固化进程序集：header={0}，公钥长度={1}" -f $mHdr.Groups[1].Value, $mPub.Groups[1].Value.Length)

    # ---- 【V3.0.24 物理级断言】发布版 exe 里不得存在托管协议兜底类型 ----
    # 【为什么要在产物级查】"型号打包规则只在 native"这条承诺，Release 版的物理载体就是
    #   "发出去的包里没有第二份托管规则"。源码断言（TestRunner ㊷ 组 ⑦）只保证"现在没写错"，
    #   这里保证"**发出去的包**里真的没有" —— 两者都要有，缺一就是纸面承诺。
    #   （若有人把兜底挪回 PlcService.cs 或去掉 #if DEBUG，源码断言会红；本断言则保证
    #    就算源码断言被绕过，实际产物也拦得住。）
    # 【怎么查】.NET 元数据里的类型名是 UTF-8 明文，未混淆的 Release 版 exe 里可直接搜到。
    #   同时**反向断言** "PackAsciiToRegisters" 存在 —— 证明扫描本身有效，
    #   防止"扫描逻辑坏了导致永远通过"这种假绿（这是本工程 V3.0.23 踩过的坑类别）。
    $releaseExe = Join-Path $ReleaseDir "IrisVision.exe"
    $latin1 = [Text.Encoding]::GetEncoding(28591)   # ISO-8859-1：逐字节映射，不会因非 ASCII 抛异常
    $releaseText = $latin1.GetString([IO.File]::ReadAllBytes($releaseExe))
    if ($releaseText.Contains("PlcModelPackFallback")) {
        throw ("发布版 exe 里仍存在托管协议兜底类型 PlcModelPackFallback！`n" +
               "  型号打包规则会随包发布（反编译即可读懂），违背「协议规则只在 native」的承诺。`n" +
               "  查 Services\PlcModelPackFallback.cs 的 #if DEBUG 是否被去掉。")
    }
    if (-not $releaseText.Contains("PackAsciiToRegisters")) {
        throw ("发布版 exe 里连 PackAsciiToRegisters 都搜不到 —— 扫描逻辑可能已失效`n" +
               "  （该类型名在未混淆元数据里应为明文）。为避免「扫描恒通过」的假绿，此处必须中止。")
    }
    Write-Host "  物理断言通过：发布版 exe 不含托管协议兜底类型（型号打包规则只在 native）"
} finally { Pop-Location }

Write-Host "[2/9] 第一层：库统一混淆入口（Obfuscar 2.2.50，5 模块同批改名）..." -ForegroundColor Cyan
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
# 产出 Mapping.txt）。V3.0.22 起该日志落**内部目录** bin\Internal\，不再进混淆目录：
# bin\Obfuscated 会被整目录拷到现场，带着改名对照表等于把混淆直接送人。
if (-not (Test-Path $InternalDir)) { New-Item -ItemType Directory -Force -Path $InternalDir | Out-Null }
$ObfuscarLog = Join-Path $InternalDir "Mapping.log"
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

Write-Host "[3/9] 把未混淆的运行依赖补进暂存目录（供 ConfuserEx 解析引用）..." -ForegroundColor Cyan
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

# ---- [4/9] 第二层加固：ConfuserEx（anti tamper + constants + ctrl flow，不改名）----
# 【为什么加这一层】Obfuscar 只改名 + XOR 字符串，方法体 IL 仍可反编译；
# ConfuserEx 1.6.0 的 anti tamper 把方法体加密、constants 加密常量、ctrl flow 打乱控制流，
# 且**不启用 rename**（改名已由 Obfuscar 做过；反射/BAML/按类型名判断的契约不允许二次改名）。
# 【顺序】它改写 IL，必须排在 guard native 与 integrity.dat 签名之前（签名算最终哈希）；
# 【InDir 必须含依赖】confuse-host.ps1 从 InDir 解析程序集引用，第 3 步已补齐；
# 脚本处理完模块后会把其余文件原样带到 OutDir（x64/x86 子目录也整目录复制）。
Write-Host "`n[4/9] 第二层加固：ConfuserEx（anti tamper + constants + ctrl flow，不改名）..." -ForegroundColor Cyan
# V3.0.22：日志同样落内部目录（不进混淆产物目录，P0 隔离）。
$ConfuseLog = Join-Path $InternalDir "Confuser.log"
$moduleArg = ($ObfuscatedModules -join ",")
# V3.0.22 保护项口径：**保持 ConfuserEx 1.6.0 的 4 项白名单不变**（不换二进制、不加新保护）。
# 【为什么没有加 anti debug / anti dump】实测踩坑（V3.0.22）：
#   在 4 项基础上加 "anti debug,anti dump" 后，混淆产物能正常加载，但 IL 健康探针在
#   「先 JIT 完 IrisVision.exe（4532 个方法）→ 再加载 Kaleidoscope.Core.dll」这一步
#   抛 BadImageFormatException（The module was expected to contain an assembly manifest），
#   发布链因此中止。这两项保护会往程序集注入反调试/反 dump 运行期检测，与"IL 探针要
#   逐程序集 JIT"的验证方式互相干扰（探针进程的环境会被判成可疑），且存在现场
#   误判导致软件起不来的风险——**收益不抵风险，本轮明确不做**。
#   如将来要加，必须先在隔离环境做"探针 + 冒烟 + e2e"全套验证，再考虑进发布链。
#   刻意不启用 resources（加密 .resources 会让 WinForms 的 ResourceManager 读不到
#   设计器资源，界面直接崩）与 rename（改名已由 Obfuscar 做过，反射/BAML 契约不允许二次改名）。
$ConfuserProtections = "anti tamper,constants,ctrl flow,anti ildasm"
& powershell -NoProfile -ExecutionPolicy Bypass -File $ConfuseHost `
    -InDir $ObsDir `
    -OutDir $OutDir `
    -Modules $moduleArg `
    -ConfuserExe $ConfuserExe `
    -Protections $ConfuserProtections `
    -LogFile $ConfuseLog
if ($LASTEXITCODE -ne 0) { throw "库 ConfuserEx 入口失败（退出码 $LASTEXITCODE），详见上方 [confuse-host] 输出" }
foreach ($name in $ObfuscatedModules) {
    if (-not (Test-Path (Join-Path $OutDir $name))) { throw "ConfuserEx 产物缺失：bin\Obfuscated\$name" }
}
# V3.0.22：改名对照表**不再拷回混淆目录**——它只留在 bin\Internal\ 供内部排查。
# （此前会拷进 bin\Obfuscated，一旦整目录交付现场等于把 3700+ 条改名对照送出去。）

# ---- [5/9] 库 Release 加固入口（V3.0.20 引入，V3.0.21 加独立密钥/VERSION，不可删除/跳过）----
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
Write-Host "`n[5/9] 库 Release 加固（ReleaseGuard native + 签名 integrity.dat）..." -ForegroundColor Cyan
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
    -Header $IntegrityHeader `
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

# ---- [6/9] 代码签名（V3.0.22 新增；口径参考 RFIDPostPro 的发布链）----
# 【为什么必须放在这一步】Authenticode 签名会往 PE 证书表里写数据 = 改文件字节。
#   正确顺序只有一条：guard native 就位 → 签名 → 再算清单哈希。
#   若把签名放到清单之后，清单里的哈希立刻与文件对不上，native/托管完整性校验恒失败，
#   软件会被锁成"未激活"（现场表现为刚装上就打不开系统配置）。
# 【自签也要做的理由】自签不建立公信链（系统仍显示"未知发布者"），但它让
#   「签名被剥离 / 文件被替换」变成部署方可自动检测的事实
#   （Get-AuthenticodeSignature 状态变成 UnknownError / NotSigned），
#   与 integrity.dat 的哈希校验形成双保险。拿到 OV/EV 证书后用 -CertPfx 覆盖即可。
# 【不签什么】x64\x86\SQLite.Interop.dll 不签（原生 interop 签名无意义），
#   但下一步会把它们纳入 integrity.dat 清单（哈希保护），杜绝"换掉 interop 塞后门"。
Write-Host "`n[6/9] 代码签名（Authenticode / signtool）..." -ForegroundColor Cyan
$signtool = Find-Signtool
if ($SkipSign) {
    Write-Host "  [WARN] 已指定 -SkipSign：本次产物不带 Authenticode 签名（篡改只能靠 integrity.dat 哈希发现）" -ForegroundColor Yellow
} elseif (-not $signtool) {
    Write-Host "  [WARN] 找不到 signtool.exe（Windows SDK 10 bin\x64），本次产物不带签名（可装 SDK 后重跑本步）" -ForegroundColor Yellow
} else {
    # 证书来源优先级：-CertPfx > 环境变量 IRIS_SIGN_PFX > 自签开发证书
    $certPfxPath = $CertPfx
    if (-not $certPfxPath -and $env:IRIS_SIGN_PFX) { $certPfxPath = $env:IRIS_SIGN_PFX }
    $certPwd = $CertPwd
    if (-not $certPwd -and $env:IRIS_SIGN_PWD) { $certPwd = $env:IRIS_SIGN_PWD }
    if (-not $certPfxPath) {
        # 自签开发证书：首次自动生成到 %USERPROFILE%\.irisvision\irisvision-dev.pfx
        # （在用户目录，绝不入库、绝不进发布包；口令与 RFIDPostPro 同款固定值，便于交接）
        $devDir = Join-Path $env:USERPROFILE ".irisvision"
        $certPfxPath = Join-Path $devDir "irisvision-dev.pfx"
        $devPwd = "irisvision-dev"
        if (-not (Test-Path $certPfxPath)) {
            Write-Host "  未找到正式证书，自动生成自签开发证书：$certPfxPath（口令：$devPwd，仅内部过渡用）"
            New-Item -ItemType Directory -Force -Path $devDir | Out-Null
            $devCert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=IrisVision Dev" `
                -CertStoreLocation "Cert:\CurrentUser\My" -KeyExportPolicy Exportable `
                -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 `
                -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3") -NotAfter (Get-Date).AddYears(5)
            Export-PfxCertificate -Cert $devCert -FilePath $certPfxPath `
                -Password (ConvertTo-SecureString -String $devPwd -Force -AsPlainText) | Out-Null
        }
        if (-not $certPwd) { $certPwd = $devPwd }
    } elseif (-not $certPwd) {
        # 正式证书的密码可放在同名 .pwd 文件里（避免把口令写进脚本/命令行历史）
        $pwdFile = "$certPfxPath.pwd"
        if (Test-Path $pwdFile) { $certPwd = (Get-Content -LiteralPath $pwdFile -Encoding UTF8 -Raw).Trim() }
    }
    if (-not (Test-Path -LiteralPath $certPfxPath)) { throw "代码签名证书不存在：$certPfxPath" }
    $signTargets = @(Get-ChildItem -LiteralPath $OutDir -File |
        Where-Object { $_.Extension -in @(".exe", ".dll") } | Sort-Object Name)
    if ($signTargets.Count -lt 1) { throw "发布目录里没有任何可签名的 exe/dll：$OutDir" }
    foreach ($target in $signTargets) {
        $signArgs = @("sign", "/fd", "sha256", "/td", "sha256", "/f", $certPfxPath, "/p", $certPwd)
        if ($TimestampUrl) { $signArgs += @("/tr", $TimestampUrl) }
        $signArgs += $target.FullName
        & $signtool @signArgs | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "签名失败：$($target.Name)（signtool 退出码 $LASTEXITCODE）" }
    }
    Write-Host "  已签名 $($signTargets.Count) 个二进制（cert=$certPfxPath）"
}

# ---- [7/9] 重算 integrity.dat（签名改过字节 → 原清单哈希失效，必须重算）----
# 【为什么必须重算】Authenticode 签名追加了 PE 证书表数据，文件哈希与第 5 步生成的
#   清单不一致；不重算的话 native/托管完整性校验会恒失败（软件被锁死）。
# 【顺带补齐的漏洞】此前清单只列顶层文件名，x64\x86\SQLite.Interop.dll 两个原生 DLL
#   **不在清单内**——被替换也不会被发现。现把它们纳入（make-integrity 与 native
#   V2.11.4 起都支持子目录相对路径）。
Write-Host "`n[7/9] 重算完整性清单（签名后）+ 纳入 SQLite interop ..." -ForegroundColor Cyan
# ⚠️ 必须显式把 native 放进清单：第 5 步 harden-release 会自动补它进它自己那份清单，
#   但本步会用同一把私钥**重新生成**清单覆盖之——不显式带上就会把 native 漏出保护范围
#   （漏了 = 攻击者可直接替换 KxSecurityNative.dll 绕过完整性校验）。
$protectedFiles += "KxSecurityNative.dll"
$protectedFiles += "x64\SQLite.Interop.dll", "x86\SQLite.Interop.dll"
foreach ($rel in @("x64\SQLite.Interop.dll", "x86\SQLite.Interop.dll")) {
    if (-not (Test-Path -LiteralPath (Join-Path $OutDir $rel))) {
        throw "缺少 SQLite interop：$rel（不能进清单，发布包会缺原生库）"
    }
}
& powershell -NoProfile -ExecutionPolicy Bypass -File $MakeIntegrity `
    -TargetDir $OutDir `
    -Files ($protectedFiles -join ",") `
    -KeyFile $KeyFileFull `
    -Header $IntegrityHeader `
    -PubKeyB64 $PubKeyB64 `
    -Version $ManifestVersion
if ($LASTEXITCODE -ne 0) {
    throw ("重算 integrity.dat 失败（退出码 $LASTEXITCODE）：签名后必须用同一把私钥重算清单")
}
& powershell -NoProfile -ExecutionPolicy Bypass -File $MakeIntegrity -Verify -TargetDir $OutDir `
    -Header $IntegrityHeader -PubKeyB64 $PubKeyB64 -Version $ManifestVersion
if ($LASTEXITCODE -ne 0) {
    throw ("重算后的 integrity.dat 复核失败（退出码 $LASTEXITCODE）：受保护文件与签名清单不一致，禁止继续！")
}
Write-Host "  清单已重算并复核通过（受保护文件 $($protectedFiles.Count) 个，含 native 与 2 个 SQLite interop）"

# ---- 跨组件契约断言：native 期望的 header/公钥 == 清单实际首行/公钥 ----
# 【为什么必须断言（V3.0.23 踩坑）】native 侧的清单首行 header 与公钥是**编译期**烧进
# KxSecurityNative.dll 的（Tools\build-native.ps1 生成 kx_integrity_build.h 注入宏），
# 而清单首行是 make-integrity.ps1 写文件时决定的。**两者是两份独立来源**：
#   任一侧没跟上 → native 校验清单首行必失败 → 现场表现"软件被判未激活、系统配置打不开"，
#   而 `make-integrity.ps1 -Verify` 仍显示 PASS（它只验清单自身，不校验 native 期望值）。
#   本次真实踩过：新增的 `-IntegrityHeader` 传递被拼到注释行末尾而失效（PowerShell 语法完全合法，
#   只有行为断言才拦得住）→ guard 版 native 仍认旧 header → 未篡改的包也校验失败。
# 【怎么验】直接读 native 编译期的配置头（macro 就是实际烧进去的值），与清单首行/公钥比对。
$nativeBuildHeader = Join-Path $RepoRoot "ThirdParty\kaleidoscope\native\KxSecurityNative\obj\obj-Release-guard\kx_integrity_build.h"
if (Test-Path -LiteralPath $nativeBuildHeader) {
    $nbText = [IO.File]::ReadAllText($nativeBuildHeader, [Text.Encoding]::UTF8)
    $mNativeHdr = [regex]::Match($nbText, '#define\s+KX_INTEGRITY_HEADER\s+"([^"]*)"')
    $mNativePub = [regex]::Match($nbText, '#define\s+KX_INTEGRITY_PUBKEY_B64\s+"([^"]*)"')
    if (-not $mNativeHdr.Success -or -not $mNativePub.Success) {
        throw ("native 编译期配置头无法解析 header/公钥：{0}。native 可能没带上注入参数。" -f $nativeBuildHeader)
    }
    $manifestFirstLine = (Get-Content (Join-Path $OutDir "integrity.dat") -Encoding UTF8 -TotalCount 1).Trim()
    if ($mNativeHdr.Groups[1].Value -cne $manifestFirstLine) {
        throw ("native 期望的清单 header 与清单实际首行不一致！`n  native 编译期 = {0}`n  清单实际首行 = {1}`n  发布版启动时完整性校验必失败（软件被判未激活）。`n  查 build-native.ps1 的 -IntegrityHeader 是否真的传到了（极易被注释吞掉）。" -f $mNativeHdr.Groups[1].Value, $manifestFirstLine)
    }
    if ($mNativePub.Groups[1].Value -cne $PubKeyB64) {
        throw ("native 期望的完整性公钥与仓库公钥文件不一致（长度 {0} vs {1}）。`n  发布版会因验签失败被判未激活，禁止继续！" -f $mNativePub.Groups[1].Value.Length, $PubKeyB64.Length)
    }
    Write-Host ("  跨组件契约已核对：native 期望 header/公钥 == 清单实际首行/仓库公钥（{0}）" -f $manifestFirstLine)
} else {
    throw ("找不到 native 编译期配置头：{0}（native 必须用 Release-guard 档重编才会生成）。" -f $nativeBuildHeader)
}

# ---- [8/9] IL 健康探针 + 启动冒烟（2026-12-02 现场事故防线，不可删除/跳过）----
# 历史事故：旧版 Obfuscar 2.2.010716 的 HideStrings 会向部分方法注入无效 IL，
# 构建期完全正常，只有方法被 JIT 才抛 InvalidProgramException（界面/日志显示
# “公共语言运行时检测到无效的程序”）。当时坏掉 S7RelayService.FullRewriteNoLock
# → 建连即崩 → 断线重连死循环 → MES 心跳全丢。
# V3.0.19 起 HideStrings 在 Obfuscar 2.2.50 下恢复开启（实测 5 模块全量 JIT 通过），
# V3.0.21 起又叠了 ConfuserEx anti tamper（同样改写方法体），探针必须继续守住：
# 用 RuntimeHelpers.PrepareMethod 对全部方法强制预编译，任何坏方法立即阻止打包。
# 注意：必须在“补齐运行依赖之后”执行，探针要能解析到全部被引用的 dll。
Write-Host "`n[8/9] 混淆产物 IL 健康探针 ..." -ForegroundColor Cyan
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

# ---- [8.5/9] 混淆产物端到端通讯门禁（V3.0.22 新增；可选开启，默认开）----
# 为什么要有这一步：IL 探针只能证明"方法没被写坏"，**证明不了"逻辑还是对的"**。
# V2.18.10 的事故形态是"IL 全合法但协议行为全错"（S7 心跳全丢、连上即崩）。
# 本步用 mock 全链路（汇川 PLC 主站 + 扫码枪 + 双相机 + mock S7-300/MES）
# 真跑一遍混淆产物，逐项断言寄存器值、DB1 字节、归档与报表。
#
# 【为什么默认开、但可关】这步要占约 60 秒，且需要 python；
# 离线/无 python 的机器用 -SkipE2E 跳过（但**发布前强烈建议跑**）。
$e2eScript = Join-Path $RepoRoot ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1"
if ($SkipE2E) {
    Write-Host "`n[8.5/9] 端到端通讯门禁：**已按 -SkipE2E 跳过**（发布前建议补跑）" -ForegroundColor Yellow
} else {
    Write-Host "`n[8.5/9] 混淆产物端到端通讯门禁（mock PLC/扫码枪/相机/S7-MES）..." -ForegroundColor Cyan
    if (-not (Test-Path $e2eScript)) {
        throw "找不到 e2e 脚本：$e2eScript（用 -SkipE2E 可跳过本步，但发布前建议补跑）"
    }
    # -S7Live：验 S7-300/MES 真实链路（DB1 写入 + 三拍握手）；缺 python-snap7 时
    # 该层会自动跳过并提示（不阻断发布——但会在日志里留痕）。
    & powershell -NoProfile -ExecutionPolicy Bypass -File $e2eScript -S7Live -NG
    if ($LASTEXITCODE -ne 0) {
        throw ("端到端通讯门禁未通过（退出码 $LASTEXITCODE）：混淆产物通讯行为异常，禁止打包！" +
               "`n       详情见上方断言输出；对照排查用：run-e2e-obf.ps1 -Debug")
    }
    Write-Host "  [E2E-PASS] 混淆产物通讯链路全绿（汇川三通道 + 扫码枪 + 双相机 + S7-300/MES + NG 路径）" -ForegroundColor Green
}

Write-Host "`n[9/9] 打包上传用 zip ..." -ForegroundColor Cyan
# 打包前清掉冒烟产生的运行时目录（上传包只含程序文件，不含运行时日志/配置/授权状态）
foreach ($runtimeDir in @("Logs", "Config", "MainSetting")) {
    $rp = Join-Path $OutDir $runtimeDir
    if (Test-Path $rp) { Remove-Item $rp -Recurse -Force }
}
# 打包前再复核一次 integrity.dat（验签 + 受保护文件哈希 + VERSION）：确认受保护文件在
# 探针/冒烟/清理运行时目录之后一个字节都没变；任何不一致立即中止，绝不把坏包发出去。
# 注意：-Verify 只读校验，不修改任何文件，也不会动打包清单。
& powershell -NoProfile -ExecutionPolicy Bypass -File $MakeIntegrity -Verify -TargetDir $OutDir `
    -Header $IntegrityHeader -PubKeyB64 $PubKeyB64 -Version $ManifestVersion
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

# ---- 打包前硬门禁（P0）：发布目录里不允许出现白名单外文件 ----
# 【为什么必须有这道门】bin\Obfuscated 会被"整目录拷贝"式交付现场。只要目录里多一个
#   Mapping.log（3700+ 条改名对照）或任何 *.log/*.pdb/*.txt，混淆收益当场归零。
#   这里把"发布目录 = 打包清单"变成硬断言，而不是靠人记住别拷。
$allowedTopNames = @($PackFiles | ForEach-Object { Split-Path -Leaf $_ })
$stray = @(Get-ChildItem -LiteralPath $OutDir -File | Where-Object { $allowedTopNames -notcontains $_.Name })
if ($stray.Count -gt 0) {
    $strayNames = ($stray | ForEach-Object { $_.Name }) -join ", "
    throw ("发布目录出现白名单外文件：$strayNames。混淆日志/改名对照表/调试文件绝不能进发布目录（整目录交付现场等于把混淆成果送出去）。")
}
foreach ($arch in @("x64", "x86")) {
    $extra = @(Get-ChildItem -LiteralPath (Join-Path $OutDir $arch) -File | Where-Object { $_.Name -ne "SQLite.Interop.dll" })
    if ($extra.Count -gt 0) {
        throw ("$arch 目录出现非 interop 文件：" + (($extra | ForEach-Object { $_.Name }) -join ", "))
    }
}

# ---- 打包前明文扫描（V3.0.22 新增，P1-3）：宿主自己的第二道闸 ----
# 库统一入口的断言关键词表由各宿主维护、覆盖有限；这里对**最终发布产物**再扫一遍，
# 命中敏感明文（业务类名 / 协议语义 / 现场默认 IP 端口 / 授权完整性字面量）即失败。
$PlainChecker = Join-Path $ScriptDir "tools\Check-ReleasePlaintext.ps1"
if (-not (Test-Path $PlainChecker)) { throw "找不到明文扫描脚本：$PlainChecker" }
& powershell -NoProfile -ExecutionPolicy Bypass -File $PlainChecker -Dir $OutDir
if ($LASTEXITCODE -ne 0) {
    throw ("发布产物明文扫描未通过（退出码 $LASTEXITCODE）：敏感明文命中，禁止打包！")
}

Compress-Archive -Path $PackFiles -DestinationPath $ZipPath -Force

# ---- 打包后发布包自检（V3.0.22 新增）：条目白名单 / 无日志 / 签名状态 / 清单覆盖 ----
# 【自检什么】① 包内不得有 *.log/*.pdb/*.txt/*.map（改名对照、调试符号、映射表）；
#   ② 包内每个 exe/dll 都必须被 integrity.dat 覆盖（否则可被替换而不被发现）；
#   ③ 统计签名状态（有 SignerCertificate 就算已签；自签证书状态为 UnknownError 属正常）。
Write-Host "  发布包自检（条目 / 日志 / 清单覆盖 / 签名状态）..." -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipObj = [IO.Compression.ZipFile]::OpenRead($ZipPath)
try {
    $entries = @($zipObj.Entries)
    $dirty = @($entries | Where-Object { $_.FullName -match '\.(log|pdb|txt|map)$' })
    if ($dirty.Count -gt 0) {
        throw ("发布包内出现日志/映射/调试文件：" + (($dirty | ForEach-Object { $_.FullName }) -join ", "))
    }
    $manifestSet = @{}
    foreach ($line in (Get-Content -LiteralPath (Join-Path $OutDir "integrity.dat") -Encoding ASCII)) {
        if ($line -match '^[0-9a-fA-F]{64}\s+(.+)$') { $manifestSet[$Matches[1].Trim().Replace('/', '\')] = $true }
    }
    $uncovered = @()
    foreach ($e in $entries) {
        if ($e.FullName -notmatch '\.(exe|dll)$') { continue }
        $rel = $e.FullName.Replace('/', '\')
        if (-not $manifestSet.ContainsKey($rel)) { $uncovered += $rel }
    }
    if ($uncovered.Count -gt 0) {
        throw ("发布包内二进制未被 integrity.dat 覆盖（可被替换而不被发现）：" + ($uncovered -join ", "))
    }
    $signedCount = 0
    $unsignedList = @()
    foreach ($f in (Get-ChildItem -LiteralPath $OutDir -File | Where-Object { $_.Extension -in @(".exe", ".dll") })) {
        $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
        if ($sig -and $sig.SignerCertificate) { $signedCount++ } else { $unsignedList += $f.Name }
    }
    Write-Host "    条目 $($entries.Count) 个；清单覆盖 OK；已签名 $signedCount 个二进制"
    if ($unsignedList.Count -gt 0) {
        Write-Host ("    [WARN] 未签名：" + ($unsignedList -join ", ")) -ForegroundColor Yellow
    }
} finally {
    $zipObj.Dispose()
}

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
Write-Host "  [V3.0.22] 混淆日志（Mapping.log 改名对照 + Confuser.log）已移出发布目录，只保留在"
Write-Host "           bin\Internal\ 供内部排查；**不要整目录拷贝 bin\Obfuscated 给现场**。"
Write-Host "  [V3.0.22] 已加 Authenticode 签名（缺省自签开发证书；正式 OV/EV 证书用 -CertPfx 覆盖）；"
Write-Host "           integrity.dat 在签名之后重算，并把 x64|x86\SQLite.Interop.dll 纳入保护清单。"
Write-Host "  [SECURITY] hsl.dat 是 HSL 商业授权文件：随包发布后请勿再转发给无关方。"
