# =============================================================================
# 发布产物明文扫描（V3.0.22 新增，P1-3）
# =============================================================================
# 干什么：
#   对发布目录里的**混淆产物**做字节级明文扫描，确认：
#   ① 协议/业务敏感标识符已从二进制里消失（类名、协议号、相机指令、默认 IP/端口、
#      授权与完整性相关字面量、协议语义中文串）；
#   ② 顺带统计还剩多少中文串（作为 INFO 报告，供人工判断是否还有可精简的运维文案）。
#
# 为什么要有这个脚本（V3.0.22 加固）：
#   库统一入口 obfuscate-host.ps1 的断言只扫顶层 dll/exe 的 ASCII + UTF-16LE，
#   关键词表由各宿主维护、覆盖有限；本脚本是**宿主自己的第二道闸**：
#   直接对最终发布产物扫描，命中即失败（退出码非 0），防止后续改动把敏感明文带回来。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File IrisVision\tools\Check-ReleasePlaintext.ps1 `
#       -Dir IrisVision\bin\Obfuscated
#
# 退出码：0 = 全部通过；1 = 有敏感明文命中（禁止发布）。
# =============================================================================
[CmdletBinding()]
param(
    # 发布目录（默认 bin\Obfuscated）
    [string]$Dir = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) "bin\Obfuscated"),
    # 只报告、不失败（排查用）
    [switch]$ReportOnly
)

$ErrorActionPreference = 'Stop'

# 被混淆的模块（与 build-obfuscated.ps1 的 $ObfuscatedModules 一致）
$Modules = @(
    "IrisVision.exe",
    "Kaleidoscope.Core.dll",
    "Kaleidoscope.Stores.dll",
    "Kaleidoscope.Security.dll",
    "Kaleidoscope.Hsl.dll"
)

# ① 必须消失的敏感标识符（命中即 FAIL）。
# 注意：这里只放**足够长、不易在二进制里偶然出现**的词；
#       像 "T1"/"RT"/"PW"/"9004" 这种短词会误报，不放进来。
$Sensitive = @(
    # 业务类型名（脱壳后最容易被读到的入口）
    "ProductionCoordinator", "S7RelayService", "ReportService", "ProductionCoordinator",
    "KeyenceIV4Camera", "PointTableForm", "PointWheelForm", "CameraDisplayControl",
    "S7SignalCodec", "HslAuthorization", "KxSqliteStore", "UserStore", "ConfigStore",
    "MainForm", "LoginForm", "SettingsForm", "WindowPointForm", "DeveloperModeForm",
    # 授权/完整性相关
    "LicenseGate", "KxNative", "KX_DEV_LICENSE", "LicenseRuntime", "IntegrityGuard",
    "integrity.dat", "RFIDPOSTPRO-INTEGRITY-V1", "NtQueryInformationProcess",
    "Software\IrisVision\License",
    # 现场默认网络参数（私有部署信息）
    "19.87.6", "19.87.6.213", "19.87.6.212", "9004",
    # 协议语义中文串（协议细节不该以明文留在二进制里）
    "协议号=索引", "0=复位/1=OK/2=NG", "扫码结果寄存器", "产品型号序号寄存器",
    "协议 40007", "协议 40008", "协议 40002", "协议 40001",
    "IV4 约定", "手册原文"
)

function Get-Bytes([string]$Path) {
    return [IO.File]::ReadAllBytes($Path)
}

function Test-Contains([byte[]]$Bytes, [string]$Text) {
    $ascii = [Text.Encoding]::ASCII.GetString($Bytes)
    if ($ascii.Contains($Text)) { return $true }
    foreach ($offset in 0, 1) {
        $remain = $Bytes.Length - $offset
        if ($remain -lt 2) { continue }
        $len = [int][Math]::Floor($remain / 2) * 2
        $chunk = [Text.Encoding]::Unicode.GetString($Bytes, $offset, $len)
        if ($chunk.Contains($Text)) { return $true }
    }
    return $false
}

if (-not (Test-Path -LiteralPath $Dir -PathType Container)) {
    Write-Host ("[plaintext][FAIL] 目录不存在：" + $Dir) -ForegroundColor Red
    exit 1
}

Write-Host ("[plaintext] 扫描发布目录：" + (Resolve-Path -LiteralPath $Dir).Path)
$leaks = New-Object System.Collections.Generic.List[string]
$scanned = 0
foreach ($m in $Modules) {
    $path = Join-Path $Dir $m
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Write-Host ("[plaintext][WARN] 缺少模块（跳过）：" + $m) -ForegroundColor Yellow
        continue
    }
    $scanned++
    $bytes = Get-Bytes $path
    foreach ($word in $Sensitive) {
        if (Test-Contains $bytes $word) {
            $leaks.Add(($m + " ← " + $word))
        }
    }
}

# ② 中文残留统计（INFO，不失败）：剩下的中文串多为 UI 文案与运维说明，
#    由人工判断是否还需要精简（V3.0.22 决策：保留设置界面运维说明，删协议细节）。
Write-Host "[plaintext] 中文残留统计（仅报告，不作为失败条件）："
foreach ($m in $Modules) {
    $path = Join-Path $Dir $m
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    $text = [Text.Encoding]::UTF8.GetString((Get-Bytes $path))
    $runs = [regex]::Matches($text, '[\u4e00-\u9fff]{4,}') | ForEach-Object { $_.Value } | Select-Object -Unique
    $chars = 0
    foreach ($r in $runs) { $chars += $r.Length }
    Write-Host ("  {0}: {1} 段 / {2} 字符" -f $m, $runs.Count, $chars)
    if ($runs.Count -gt 0) {
        $sample = @($runs | Select-Object -First 5)
        foreach ($s in $sample) {
            $short = if ($s.Length -gt 40) { $s.Substring(0, 40) + "…" } else { $s }
            Write-Host ("      · " + $short)
        }
    }
}

if ($leaks.Count -gt 0) {
    Write-Host ("[plaintext][FAIL] 敏感明文命中 " + $leaks.Count + " 处：") -ForegroundColor Red
    foreach ($l in $leaks) { Write-Host ("    " + $l) -ForegroundColor Red }
    if ($ReportOnly) { exit 0 }
    exit 1
}

Write-Host ("[plaintext] PASS：扫描 " + $scanned + " 个混淆模块，敏感明文 0 命中")
exit 0
