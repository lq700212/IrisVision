# IrisVision 自动化测试 - 总入口
# 依次执行：构建 → 回归用例集 → UI 交互回归 → 进程冒烟；任一层失败立即非零退出。
#
# ── 两种用法（V3.0.2 起支持按需分模块跑，用户诉求"小改动别每次全量"）──────────
# ① 全量（交付前 / 大改动 / 动了通讯协议、混淆相关代码）：
#      powershell -ExecutionPolicy Bypass -File run-all.ps1
# ② 按需（只跑相关组，通常几十秒出结果）：
#      powershell -ExecutionPolicy Bypass -File run-all.ps1 -Module lib-ui
#      powershell -ExecutionPolicy Bypass -File run-all.ps1 -Only TestIconGlyphPaths,TestAppTitleBarAndIconButton
#      powershell -ExecutionPolicy Bypass -File run-all.ps1 -Layers build,tests
#      powershell -ExecutionPolicy Bypass -File run-all.ps1 -List          # 查所有模块别名 / 测试方法
#
# 【按需模式默认不跑冒烟】smoke 要启动真实 exe 两轮（约 20s），只有显式写进 -Layers 才跑。
# 【防呆】-Module / -Only 里出现不存在的名字 → 立即失败退出码 1，绝不出现"0 条用例全绿"。
# 【向后兼容】-SkipBuild / -SkipUi / -SkipSmoke 仍可用（仅在未显式给 -Layers 时生效）。
param(
    [string[]]$Layers = @(),
    [string]$Only = "",
    [string]$Module = "",
    [switch]$List,
    [switch]$SkipBuild,
    [switch]$SkipUi,
    [switch]$SkipSmoke
)
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$runnerCs = Join-Path $PSScriptRoot "TestRunner.cs"
$probeCs  = Join-Path $PSScriptRoot "UiProbe.cs"

# ── 测试方法名全集：从 TestRunner/UiProbe 源码的 if (Want("Xxx")) 里抓 ──
# 好处：新增/改名测试方法时 -List 与自动分流自动同步，不用在本脚本再维护一份名单。
function Get-TestNames([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $text = [IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $hits = [regex]::Matches($text, 'Want\("(\w+)"\)')
    $list = New-Object 'System.Collections.Generic.List[string]'
    foreach ($m in $hits) {
        $n = $m.Groups[1].Value
        if (-not $list.Contains($n)) { $list.Add($n) }
    }
    return $list.ToArray()
}
$runnerAll = @(Get-TestNames $runnerCs)
$probeAll  = @(Get-TestNames $probeCs)

# ── 模块别名表：把"改了哪儿"映射成"跑哪些组" ──
# 维护约定：① 只写真实存在的方法名（脚本会校验，写错/改名直接失败，不会静默少跑）；
#          ② 覆盖范围按"改这块代码最可能碰坏什么"来定，宁可多带一组，别漏；
#          ③ 新增模块就在下面加一段，Desc 一句话说清"改哪些文件时用它"。
$Modules = [ordered]@{
    'lib-ui' = @{
        Desc   = '库 UI 控件族：圆角/胶囊/图标按钮/标题栏/下拉菜单/主题桥接'
        Runner = @('TestRoundUi', 'TestIconGlyphPaths', 'TestInputDropArrow', 'TestDialogWindowPolicy', 'TestAppTheme', 'TestTopBarThemeContracts')
        Ui     = @('TestPillButtonFontOwnership', 'TestRoundPathDoubleShift', 'TestPillEdgeAndShellHeight', 'TestAppTitleBarAndIconButton', 'TestMainFormWindowCorners', 'TestDropdownMenu', 'TestScreenFit')
    }
    'titlebar' = @{
        Desc   = '主窗体自绘标题栏 / 图标按钮 / 屏幕适配'
        Runner = @('TestIconGlyphPaths', 'TestUiLayout', 'TestTopBarThemeContracts')
        Ui     = @('TestAppTitleBarAndIconButton', 'TestMainFormWindowCorners', 'TestScreenFit')
    }
    'frost-dialog' = @{
        Desc   = '毛玻璃与弹窗（KxFrostForm/KxFrostDialog/弹窗窗口策略）'
        Runner = @('TestDialogWindowPolicy', 'TestUiLayout')
        Ui     = @('TestPointWheelForm', 'TestLoginFormLayout', 'TestSerialDialogs', 'TestActivationForm', 'TestDropdownMenu', 'TestScreenFit')
    }
    'point-config' = @{
        Desc   = '窗口点位/型号/拖拽换位/光环转盘/点位表'
        Runner = @('TestWindowLayout', 'TestStationProgramMap', 'TestConfigMigrate', 'TestWindowPointGridCells', 'TestObfuscationSafety')
        Ui     = @('TestWindowPointGrid', 'TestWindowEditing', 'TestPointWheelForm', 'TestModelIndexForm', 'TestWindowEnabledByModel', 'TestScreenFit')
    }
    'settings' = @{
        Desc   = '设置窗体：配置模型/菜单权限/S7 配置页/数字框套壳'
        Runner = @('TestConfigModel', 'TestConfigMigrate', 'TestMenuPermission', 'TestAppTheme', 'TestRoundUi', 'TestUiLayout', 'TestS7Relay')
        Ui     = @('TestSettingsS7Page', 'TestNumericUpDownShellAndDevModeGrid', 'TestScreenFit')
    }
    'report' = @{
        Desc   = '数据报表 / Excel 导出 / 日期时间选择 / 日志编码与补发序号'
        Runner = @('TestReportService', 'TestXlsxExport', 'TestDateTimePickerReuse', 'TestLogAndDisplaySeq', 'TestScanAuditAndDisplay')
        Ui     = @('TestReportForm', 'TestScreenFit')
    }
    'plc' = @{
        Desc   = 'PLC 协议：ASCII 打包 / 从站往返 / 协调器 / S7 中转 / 扫码审计与旧码门控 / 主站写入追踪 / 协议语义下沉 native'
        Runner = @('TestAsciiPacking', 'TestPlcSlaveRoundTrip', 'TestCoordPure', 'TestCoordDeliver', 'TestS7Relay', 'TestPieceTraceLog', 'TestScanResultHold', 'TestScanAuditAndDisplay', 'TestCameraChannelDecouple', 'TestPlcMasterWriteTrace', 'TestProtocolAudit')
        Ui     = @()
    }
    'scan' = @{
        Desc   = '扫码枪：错误文本过滤 / 串口与 TCP / 补录弹窗 / 未受理码显示'
        Runner = @('TestScanFilter', 'TestScanSerial', 'TestScanAuditAndDisplay')
        Ui     = @('TestSerialDialogs')
    }
    'camera' = @{
        Desc   = '相机指令与判定 / 存图归档与清理 / 相机通道握手解耦与出图提速'
        Runner = @('TestCameraParseResult', 'TestCameraCmdValidate', 'TestImageTemplate', 'TestImageFiles', 'TestImageCleanup', 'TestCameraChannelDecouple')
        Ui     = @()
    }
    'auth' = @{
        Desc   = '软件授权 / 账号密码 / 登录框'
        Runner = @('TestSecurity', 'TestSoftActivation', 'TestUserSystem', 'TestLicenseCommsGate', 'TestLicenseDocWording', 'TestLicenseStatusHint')
        Ui     = @('TestActivationForm', 'TestLoginFormLayout')
    }
    'config' = @{
        Desc   = '配置模型与迁移（ConfigStore/AppConfig/布局）'
        Runner = @('TestConfigModel', 'TestConfigMigrate', 'TestWindowLayout', 'TestStationProgramMap')
        Ui     = @('TestWindowPointGrid', 'TestScreenFit')
    }
    'theme-i18n' = @{
        Desc   = '深浅色主题 / 中英切换 / 杂项默认值'
        Runner = @('TestAppTheme', 'TestTopBarThemeContracts', 'TestI18n', 'TestMisc2')
        Ui     = @()
    }
}

# ═══ -List：列出模块别名与全部测试方法（AI/人都靠它查名字）═══
if ($List) {
    Write-Host "-- 模块别名：run-all.ps1 -Module <别名> --"
    foreach ($key in $Modules.Keys) {
        $m = $Modules[$key]
        Write-Host ("  {0,-13} {1}" -f $key, $m.Desc)
        Write-Host ("               用例: " + (@($m.Runner) -join ', '))
        if (@($m.Ui).Count -gt 0) { Write-Host ("               探针: " + (@($m.Ui) -join ', ')) }
    }
    Write-Host ""
    Write-Host ("-- TestRunner 用例组（-Only 可直接写方法名，共 {0} 组）--" -f $runnerAll.Count)
    foreach ($n in $runnerAll) { Write-Host ("  " + $n) }
    Write-Host ""
    Write-Host ("-- UiProbe 探针组（共 {0} 组）--" -f $probeAll.Count)
    foreach ($n in $probeAll) { Write-Host ("  " + $n) }
    exit 0
}

# ── 解析选择集（-Module 别名 + -Only 方法名，自动分流到用例层/探针层）──
$selRunner = New-Object 'System.Collections.Generic.List[string]'
$selUi     = New-Object 'System.Collections.Generic.List[string]'
$onlyMode  = $false

if (-not [string]::IsNullOrWhiteSpace($Module)) {
    if (-not $Modules.Contains($Module)) {
        Write-Host ("[FAIL] 未知模块别名：{0}；可用：{1}" -f $Module, ($Modules.Keys -join ', '))
        exit 1
    }
    $m = $Modules[$Module]
    foreach ($n in @($m.Runner)) { if (-not $selRunner.Contains($n)) { $selRunner.Add($n) } }
    foreach ($n in @($m.Ui))     { if (-not $selUi.Contains($n)) { $selUi.Add($n) } }
    $onlyMode = $true
}

if (-not [string]::IsNullOrWhiteSpace($Only)) {
    $onlyMode = $true
    foreach ($raw in $Only.Split(',')) {
        $n = $raw.Trim()
        if ($n.Length -eq 0) { continue }
        if ($runnerAll -contains $n) {
            if (-not $selRunner.Contains($n)) { $selRunner.Add($n) }
        }
        elseif ($probeAll -contains $n) {
            if (-not $selUi.Contains($n)) { $selUi.Add($n) }
        }
        else {
            Write-Host ("[FAIL] 未知测试方法：{0}（用 -List 查可用名字）" -f $n)
            exit 1
        }
    }
}

# 防"模块表腐烂"：方法改名后立刻暴露，而不是静默少跑一组
foreach ($n in $selRunner) {
    if ($runnerAll -notcontains $n) {
        Write-Host ("[FAIL] 模块表里的用例方法不存在：{0}（TestRunner.cs 已改名？）" -f $n); exit 1
    }
}
foreach ($n in $selUi) {
    if ($probeAll -notcontains $n) {
        Write-Host ("[FAIL] 模块表里的探针方法不存在：{0}（UiProbe.cs 已改名？）" -f $n); exit 1
    }
}

# ── 层的取舍 ──
# 全量模式：默认四层（build/tests/ui/smoke）；-Skip* 只在未显式 -Layers 时生效。
# 按需模式：默认 build + 有选中组的层，不含 smoke；显式 -Layers 优先。
$chosenLayers = @($Layers | Where-Object { $_ })
if ($chosenLayers.Count -eq 0) {
    if ($onlyMode) {
        $chosenLayers = @('build')
        if ($selRunner.Count -gt 0) { $chosenLayers += 'tests' }
        if ($selUi.Count -gt 0)     { $chosenLayers += 'ui' }
    }
    else {
        $chosenLayers = @('build', 'tests', 'ui', 'smoke')
    }
    if ($SkipBuild) { $chosenLayers = @($chosenLayers | Where-Object { $_ -ne 'build' }) }
    if ($SkipUi)    { $chosenLayers = @($chosenLayers | Where-Object { $_ -ne 'ui' }) }
    if ($SkipSmoke) { $chosenLayers = @($chosenLayers | Where-Object { $_ -ne 'smoke' }) }
}
$validLayers = @('build', 'tests', 'ui', 'smoke')
foreach ($l in $chosenLayers) {
    if ($validLayers -notcontains $l) {
        Write-Host ("[FAIL] 未知层：{0}；可用：{1}" -f $l, ($validLayers -join ', '))
        exit 1
    }
}
$Layers = @($chosenLayers | Select-Object -Unique)

$sw = [Diagnostics.Stopwatch]::StartNew()
$failed = $false

if ($onlyMode) {
    Write-Host ("[按需] 层：" + ($Layers -join ',') + "；用例组 " + $selRunner.Count + " 个、探针组 " + $selUi.Count + " 个")
    if ($selRunner.Count -gt 0) { Write-Host ("       用例：" + ($selRunner -join ', ')) }
    if ($selUi.Count -gt 0)     { Write-Host ("       探针：" + ($selUi -join ', ')) }
}

if ($Layers -contains 'build') {
    & (Join-Path $PSScriptRoot "build.ps1")
    if ($LASTEXITCODE -ne 0) { Write-Host "`n>>> 构建层失败，终止（不跑后续层）"; exit 1 }
}

if ($Layers -contains 'tests') {
    if ($onlyMode -and $selRunner.Count -eq 0) {
        Write-Host ">>> 用例层：本轮没有选中的用例组，跳过"
    }
    else {
        $p = @{}
        if ($onlyMode) { $p['Only'] = ($selRunner -join ',') }
        & (Join-Path $PSScriptRoot "tests.ps1") @p
        if ($LASTEXITCODE -ne 0) { Write-Host "`n>>> 回归用例层失败"; $failed = $true }
    }
}

if ($Layers -contains 'ui' -and -not $failed) {
    if ($onlyMode -and $selUi.Count -eq 0) {
        Write-Host ">>> UI 交互回归层：本轮没有选中的探针组，跳过"
    }
    else {
        $p = @{}
        if ($onlyMode) { $p['Only'] = ($selUi -join ',') }
        & (Join-Path $PSScriptRoot "uitests.ps1") @p
        if ($LASTEXITCODE -ne 0) { Write-Host "`n>>> UI 交互回归层失败"; $failed = $true }
    }
}
elseif ($failed) { Write-Host ">>> 前序层已失败，跳过 UI 交互回归层" }

if ($Layers -contains 'smoke' -and -not $failed) {
    & (Join-Path $PSScriptRoot "smoke.ps1")
    if ($LASTEXITCODE -ne 0) { Write-Host "`n>>> 冒烟层失败"; $failed = $true }
}
elseif ($failed) { Write-Host ">>> 前序层已失败，跳过冒烟层" }

$sw.Stop()
Write-Host ""
if ($failed) {
    Write-Host ("════ 验证未通过（层：{0}），耗时 {1:n1}s ════" -f ($Layers -join ','), $sw.Elapsed.TotalSeconds)
    exit 1
}
# 【输出口径】结尾这句话按"实际跑了哪些层"来说，不能写死"构建+用例+UI+冒烟"——
# 用 -Layers build 只跑了构建时，说"全部验证通过（含冒烟）"会让人误以为四层都验过了。
$layerText = ($Layers -join ' + ')
if ($onlyMode) {
    Write-Host ("════ 按需验证通过（层：{0}），耗时 {1:n1}s ════" -f $layerText, $sw.Elapsed.TotalSeconds)
}
elseif (@($Layers).Count -eq 4) {
    Write-Host ("════ 全部验证通过（构建 + 用例 + UI 交互 + 冒烟），耗时 {0:n1}s ════" -f $sw.Elapsed.TotalSeconds)
}
else {
    Write-Host ("════ 所选层验证通过（{0}），耗时 {1:n1}s ════" -f $layerText, $sw.Elapsed.TotalSeconds)
    Write-Host "     提示：本轮未跑全部四层；交付前请无参数全量跑一次。"
}
exit 0
