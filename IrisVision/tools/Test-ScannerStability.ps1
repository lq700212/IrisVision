<#
================================================================================
 Test-ScannerStability.ps1
 用途：扫码枪（基恩士 SR 无协议 TCP，默认 19.87.6.100:9004）稳定性独立测试。
       把“TCP 连接层”与“读码/触发层”分开实测：
         一、反复新建 TCP 连接：成功率、建连耗时、是否连上短时间就被踢；
         二、长连接保持：是否断线、断线时刻/原因/在线时长、重连情况；
         三、触发读码（可选）：周期发 LON 并等应答，区分 真码 / 错误文本
             （ERROR、ERROR::0%:0、ER,..、NG、NOREAD）/ 无应答超时，并记延迟。
 环境：Windows PowerShell 5.1（工控机自带，不依赖外部组件）。文件必须 UTF-8 with BOM。
 产出：默认在脚本同目录建 ScannerStability_yyyyMMdd_HHmmss 文件夹，内含：
       scanner_stability.log          时间线事件日志
       scanner_stability.csv          事件/触发明细（Excel 可开）
       scanner_stability.summary.txt  汇总报告与明确结论
 ！！重要：运行前请先关闭上位机 IrisVision 并确认产线已停止！
       读码器 TCP 通常只稳定支持一个客户端，上位机每 3 秒自动重连并重发 LON；
       与上位机同时运行会互相抢连接、互相触发，断线/超时结果不可信。
       脚本启动时会检测本机 IrisVision 进程与已有到读码器的连接，发现风险会要求确认。
 用法示例：
   powershell -ExecutionPolicy Bypass -File .\Test-ScannerStability.ps1
   powershell -ExecutionPolicy Bypass -File .\Test-ScannerStability.ps1 -DurationMinutes 60
   powershell -ExecutionPolicy Bypass -File .\Test-ScannerStability.ps1 -NoTrigger
   powershell -ExecutionPolicy Bypass -File .\Test-ScannerStability.ps1 -DurationMinutes 1 -ProbeCount 3
   powershell -ExecutionPolicy Bypass -File .\Test-ScannerStability.ps1 -Yes   (跳过确认)
 退出码：0=完成并生成报告；1=参数错误/预检取消/异常。
================================================================================
#>
[CmdletBinding()]
param(
    # 读码器 IP（不能叫 -Host，会与 PowerShell 自动变量 $Host 冲突）
    [Alias('Ip','TargetHost','HostName')]
    [string]$ScannerIp = '19.87.6.100',
    # 读码器 TCP 端口（基恩士无协议默认 9004）
    [int]$Port = 9004,
    # 长连接阶段持续时间（分钟，可小数；0.5=30 秒）
    [double]$DurationMinutes = 30,
    # 触发间隔：上一轮触发结束后至少间隔这么多毫秒再发下一轮
    [int]$IntervalMs = 1000,
    # 新建 TCP 连接超时（毫秒），对齐上位机 ConnectTimeoutMs=2000
    [int]$ConnectTimeoutMs = 2000,
    # 发触发指令后等应答超时（毫秒）
    [int]$ResponseTimeoutMs = 3000,
    # 触发指令正文（脚本自动补 \r\n）
    [string]$TriggerCommand = 'LON',
    # 只保持长连接监听、不发触发指令（专测链路稳定性，不评价读码）
    [switch]$NoTrigger,
    # 阶段一反复建连探测次数（0 或 -SkipProbe 跳过）
    [int]$ProbeCount = 10,
    # 阶段一每次建连成功后保持这么久再主动关闭（毫秒）
    [int]$ProbeHoldMs = 800,
    # 阶段一两次尝试之间间隔（毫秒）
    [int]$ProbeSpacingMs = 300,
    # 跳过阶段一反复建连探测
    [switch]$SkipProbe,
    # 长测断线后等待多久再重连（毫秒），对齐上位机 3 秒节流
    [int]$ReconnectDelayMs = 3000,
    # 收到错误文本后再等后续应答（可能先报错、后写真码）的宽限时间（毫秒）
    [int]$ErrorGraceMs = 600,
    # 错误文本判定正则（默认 ERROR*、ERR*、ER,*/ER:*、NG、NOREAD*）
    [string]$ErrorTextPattern = '^(ERROR.*|ERR.*|ER[,:].*|NG|NOREAD.*)$',
    # 输出目录（默认脚本同目录下 ScannerStability_yyyyMMdd_HHmmss）
    [string]$OutDir = '',
    # 跳过风险确认（确认已关闭上位机/已停线时才用）
    [switch]$Yes,
    # 非交互模式：检测到上位机/已有连接风险时直接退出（不等待键盘）
    [switch]$NonInteractive
)

$ErrorActionPreference = 'Stop'
$script:Utf8Bom    = New-Object System.Text.UTF8Encoding($true)
$script:StartUtc   = [DateTime]::UtcNow
$script:LogFile    = $null
$script:CsvFile    = $null
$script:SummaryFile = $null
$script:ReportDone = $false
$script:FatalError = $null

# 长连接状态与行接收缓冲
$script:Tcp        = $null
$script:Stream     = $null
$script:LinkUp     = $false
$script:LinkUpAt   = [DateTime]::MinValue
$script:RxBuf      = ''
$script:PendingLines = New-Object System.Collections.ArrayList
$script:DelimChars = [char[]]@("`r", "`n")
$script:LastRxUtc  = [DateTime]::UtcNow

# ============================================================================
# 统计容器。PowerShell 哈希表用 $script:Stats['键'] 读写最稳，函数内不会踩作用域。
# ============================================================================
$script:Stats = @{
    # 阶段一：反复建连探测
    ProbeTotal = 0; ProbeOk = 0; ProbeFail = 0
    ProbeTimeout = 0; ProbeRefused = 0; ProbeOtherError = 0
    ProbeShortLived = 0
    ProbeLatencies = New-Object System.Collections.ArrayList
    ProbeFailNotes = New-Object System.Collections.ArrayList
    # 阶段二：长连接
    LongEverConnected = $false
    InitialConnectFail = 0
    LostCount = 0
    ReconnectAttempts = 0; ReconnectOk = 0; ReconnectFail = 0
    ReconnectLatencies = New-Object System.Collections.ArrayList
    OnlineTotalMs = 0.0; MaxOnlineMs = 0.0
    # 触发读码统计
    TriggerTotal = 0; TriggerCode = 0; TriggerErrorText = 0
    TriggerTimeout = 0; TriggerDisconnected = 0
    TriggerCodeAfterError = 0
    CodeLatencies = New-Object System.Collections.ArrayList
    ErrorLatencies = New-Object System.Collections.ArrayList
    CodeSamples = New-Object System.Collections.ArrayList
    CodeSampleSet = @{}
    ErrorSamples = @{}
    StaleDataCount = 0; UnsolicitedCount = 0
    # 长测起止
    LongStartUtc = $null; LongEndUtc = $null
}

# ---- 内存中的其它跟踪变量（全部初始化为确定值，避免 StrictMode 类问题） ----
$script:PrecheckRisk = $false
$script:PrecheckNotes = New-Object System.Collections.ArrayList
$script:DisconnectLog = New-Object System.Collections.ArrayList
$script:LongEverConnected = $false
$script:ReconnectPending = $false
$script:NextConnectUtc = [DateTime]::UtcNow
$script:Interrupted = $false

# ============================================================================
# 基础工具函数
# ============================================================================

# 写一行到控制台 + 时间线日志文件（每条追加打开-写入-关闭，写完即释放句柄，运行中也能远程读）。
function Write-Log {
    param([string]$Level, [string]$Message)
    $line = '[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') + '] [' + $Level + '] ' + $Message
    if ($script:LogFile) {
        try { [System.IO.File]::AppendAllText($script:LogFile, $line + "`r`n", $script:Utf8Bom) } catch { }
    }
    $color = 'Gray'
    if ($Level -eq 'WARN') { $color = 'Yellow' }
    elseif ($Level -eq 'ERROR') { $color = 'Red' }
    elseif ($Level -eq 'OK') { $color = 'Green' }
    try { Write-Host $line -ForegroundColor $color } catch { Write-Output $line }
}

# CSV 字段转义：含逗号/双引号/换行时加双引号，内部双引号翻倍。
function ConvertTo-CsvField {
    param([string]$Value)
    if ($null -eq $Value) { return '' }
    if ($Value -match '[",\r\n]') { return '"' + ($Value -replace '"', '""') + '"' }
    return $Value
}

# 写一条事件到 CSV + 日志。LatencyMs / DurationMs 传 -1 表示该列留空。
function Add-Event {
    param(
        [string]$EventName,
        [string]$Result,
        [string]$Detail = '',
        [double]$LatencyMs = -1,
        [double]$DurationMs = -1
    )
    $nowLocal = Get-Date
    $elapsedSec = ([DateTime]::UtcNow - $script:StartUtc).TotalSeconds
    $latText = ''
    if ($LatencyMs -ge 0) { $latText = [string][int][Math]::Round($LatencyMs) }
    $durText = ''
    if ($DurationMs -ge 0) { $durText = [string][int][Math]::Round($DurationMs) }
    $csvLine = (ConvertTo-CsvField ($nowLocal.ToString('yyyy-MM-dd HH:mm:ss.fff'))) + ',' +
               ('{0:F3}' -f $elapsedSec) + ',' +
               (ConvertTo-CsvField $EventName) + ',' +
               (ConvertTo-CsvField $Result) + ',' +
               $latText + ',' + $durText + ',' +
               (ConvertTo-CsvField $Detail)
    if ($script:CsvFile) {
        try { [System.IO.File]::AppendAllText($script:CsvFile, $csvLine + "`r`n", $script:Utf8Bom) } catch { }
    }
    $level = 'INFO'
    if ($EventName -eq 'Connect' -and $Result -eq 'OK') { $level = 'OK' }
    if ($EventName -eq 'Disconnect') { $level = 'WARN' }
    if ($EventName -eq 'Connect' -and $Result -ne 'OK') { $level = 'WARN' }
    if ($EventName -eq 'Reconnect' -and $Result -ne 'OK') { $level = 'WARN' }
    if ($EventName -eq 'Probe' -and $Result -eq 'ShortLived') { $level = 'WARN' }
    $msg = '[' + $EventName + '] ' + $Result
    if ($latText -ne '') { $msg += ' latency=' + $latText + 'ms' }
    if ($durText -ne '') { $msg += ' duration=' + $durText + 'ms' }
    if (-not [string]::IsNullOrEmpty($Detail)) { $msg += ' ' + $Detail }
    Write-Log -Level $level -Message $msg
}

# 是否读码失败文本（默认规则：ERROR*、ERR*、ER,* / ER:*、整行 NG、NOREAD*，不区分大小写）。
function Test-ErrorText {
    param([string]$Line)
    if ([string]::IsNullOrWhiteSpace($Line)) { return $false }
    return ($Line.Trim() -match $ErrorTextPattern)
}

# 配置 TCP KeepAlive（空闲 5 秒开始探测、5 秒间隔），吸收静默断网场景；失败静默忽略。
function Enable-KeepAlive {
    param([System.Net.Sockets.TcpClient]$TcpClient)
    if ($null -eq $TcpClient -or $null -eq $TcpClient.Client) { return }
    try {
        # Windows SIO_KEEPALIVE_VALS：3 个 uint32 = onoff、keepalivetime(ms)、keepaliveinterval(ms)
        $vals = New-Object byte[] 12
        [BitConverter]::GetBytes([uint32]1).CopyTo($vals, 0)
        [BitConverter]::GetBytes([uint32]5000).CopyTo($vals, 4)
        [BitConverter]::GetBytes([uint32]5000).CopyTo($vals, 8)
        [void]$TcpClient.Client.IOControl([System.Net.Sockets.IOControlCode]::KeepAliveValues, $vals, $null)
        $TcpClient.Client.SetSocketOption([System.Net.Sockets.SocketOptionLevel]::Socket,
            [System.Net.Sockets.SocketOptionName]::KeepAlive, $true)
    } catch { }
}

# 延迟列表 → 一行文字（最小/平均/最大/P95）
function Get-LatencyText {
    param($List)
    if ($null -eq $List -or $List.Count -eq 0) { return '无样本' }
    $n = $List.Count
    $arr = New-Object 'double[]' $n
    for ($i = 0; $i -lt $n; $i++) { $arr[$i] = [double]$List[$i] }
    [Array]::Sort($arr)
    $sum = 0.0
    foreach ($v in $arr) { $sum += $v }
    $avg = $sum / $n
    $p95Idx = [int][Math]::Ceiling($n * 0.95) - 1
    if ($p95Idx -lt 0) { $p95Idx = 0 }
    if ($p95Idx -ge $n) { $p95Idx = $n - 1 }
    return ('{0} 个样本：最小 {1:F0}ms / 平均 {2:F0}ms / 最大 {3:F0}ms / P95 {4:F0}ms' -f `
        $n, $arr[0], $avg, $arr[$n - 1], $arr[$p95Idx])
}

# ============================================================================
# TCP 连接与读流函数
# ============================================================================

# 新建一次 TCP 连接（带超时）。成功返回 Ok=$true 与 Tcp；失败 Tcp=$null 并给出分类原因。
function Connect-Scanner {
    param([int]$TimeoutMs)
    $tcp = New-Object System.Net.Sockets.TcpClient
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $iar = $tcp.BeginConnect($ScannerIp, $Port, $null, $null)
        $done = $iar.AsyncWaitHandle.WaitOne($TimeoutMs)
        if (-not $done) {
            $sw.Stop()
            try { $tcp.Close() } catch { }
            return [pscustomobject]@{ Ok=$false; Result='Timeout'; Tcp=$null; ElapsedMs=$sw.ElapsedMilliseconds
                Error=('连接超时（' + $TimeoutMs + 'ms 内未建立，可能不可达/读码器无响应/被占满）') }
        }
        try {
            $tcp.EndConnect($iar)
        } catch {
            $sw.Stop()
            $sockEx = $null
            if ($_.Exception -is [System.Net.Sockets.SocketException]) { $sockEx = $_.Exception }
            elseif ($_.Exception.InnerException -is [System.Net.Sockets.SocketException]) { $sockEx = $_.Exception.InnerException }
            $code = ''
            if ($null -ne $sockEx) { $code = [string]$sockEx.SocketErrorCode }
            try { $tcp.Close() } catch { }
            if ($code -eq 'ConnectionRefused') {
                return [pscustomobject]@{ Ok=$false; Result='Refused'; Tcp=$null; ElapsedMs=$sw.ElapsedMilliseconds
                    Error='连接被拒绝（读码器端口未监听或连接数被占满）' }
            }
            if ($code -eq 'TimedOut') {
                return [pscustomobject]@{ Ok=$false; Result='Timeout'; Tcp=$null; ElapsedMs=$sw.ElapsedMilliseconds
                    Error='连接超时（Socket TimedOut）' }
            }
            return [pscustomobject]@{ Ok=$false; Result='Error'; Tcp=$null; ElapsedMs=$sw.ElapsedMilliseconds
                Error=($_.Exception.Message + ' [' + $code + ']') }
        }
        $sw.Stop()
        try { $tcp.NoDelay = $true } catch { }
        Enable-KeepAlive -TcpClient $tcp
        return [pscustomobject]@{ Ok=$true; Result='OK'; Tcp=$tcp; ElapsedMs=$sw.ElapsedMilliseconds; Error='' }
    } catch {
        $sw.Stop()
        try { $tcp.Close() } catch { }
        return [pscustomobject]@{ Ok=$false; Result='Error'; Tcp=$null; ElapsedMs=$sw.ElapsedMilliseconds; Error=$_.Exception.Message }
    }
}

# 非阻塞读尽当前已到达的数据，按 CR/LF 切成完整行放入 $script:PendingLines。
# 返回 Closed=$true 表示连接已断开（对端 FIN/RST 或 Socket 异常）。
# 关键：.NET 的 Socket.Poll(0, SelectRead) 在“有数据可读”和“对端已关闭”时都返回 true，
#       所以不能只看 Poll，必须紧跟一次 Read：Read 返回 0 才是真的断开。
function Read-AvailableLines {
    param([System.Net.Sockets.TcpClient]$TcpClient)
    $res = [pscustomobject]@{ Closed=$false; Error=$null }
    if ($null -eq $TcpClient) { $res.Closed = $true; $res.Error = '连接对象为空'; return $res }
    if ($null -eq $script:Stream) {
        try { $script:Stream = $TcpClient.GetStream() } catch { $res.Closed = $true; $res.Error = $_.Exception.Message; return $res }
    }
    $guard = 0
    while ($guard -lt 64) {
        $guard++
        $sock = $null
        try { $sock = $TcpClient.Client } catch { $res.Closed = $true; $res.Error = $_.Exception.Message; return $res }
        if ($null -eq $sock) { $res.Closed = $true; $res.Error = 'Socket 为空'; return $res }
        try { $readable = $sock.Poll(0, [System.Net.Sockets.SelectMode]::SelectRead) }
        catch { $res.Closed = $true; $res.Error = $_.Exception.Message; return $res }
        if (-not $readable) { break }
        $avail = 0
        try { $avail = $sock.Available } catch { $res.Closed = $true; $res.Error = $_.Exception.Message; return $res }
        $toRead = 4096
        if ($avail -gt 0 -and $avail -lt 4096) { $toRead = $avail }
        $buf = New-Object byte[] $toRead
        $n = 0
        try { $n = $script:Stream.Read($buf, 0, $toRead) }
        catch { $res.Closed = $true; $res.Error = $_.Exception.Message; return $res }
        if ($n -le 0) { $res.Closed = $true; $res.Error = '对端关闭连接（Read 返回 0）'; return $res }
        $script:LastRxUtc = [DateTime]::UtcNow
        $text = [System.Text.Encoding]::ASCII.GetString($buf, 0, $n)
        $script:RxBuf += $text
        # 拆分完整行（\r、\n、\r\n 都兼容，空行丢弃）
        while ($true) {
            $idx = $script:RxBuf.IndexOfAny($script:DelimChars)
            if ($idx -lt 0) { break }
            $line = $script:RxBuf.Substring(0, $idx).Trim()
            $script:RxBuf = $script:RxBuf.Substring($idx + 1)
            if ($line.Length -gt 0) { [void]$script:PendingLines.Add($line) }
        }
        # 异常保护：长时间只收字节不收换行，防缓冲无限涨
        if ($script:RxBuf.Length -gt 4096) {
            $longLine = $script:RxBuf.Trim()
            $script:RxBuf = ''
            if ($longLine.Length -gt 0) { [void]$script:PendingLines.Add($longLine) }
        }
    }
    return $res
}

# 阻塞式等一行（内部 20ms 轮询，同时监测断线）。
# 返回 Line（$null=超时无行）、Closed、TimedOut、Error。
# -FlushPartial：超时时若缓冲里有未换行的剩余文本，也当作一行返回（TimedOut 仍为 true）。
function Read-OneLine {
    param(
        [System.Net.Sockets.TcpClient]$TcpClient,
        [int]$WaitMs,
        [switch]$FlushPartial
    )
    if ($WaitMs -lt 0) { $WaitMs = 0 }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $r = Read-AvailableLines -TcpClient $TcpClient
        if ($script:PendingLines.Count -gt 0) {
            $line = [string]$script:PendingLines[0]
            $script:PendingLines.RemoveAt(0)
            return [pscustomobject]@{ Line=$line; Closed=$false; TimedOut=$false; Error=$null }
        }
        if ($r.Closed) {
            return [pscustomobject]@{ Line=$null; Closed=$true; TimedOut=$false; Error=$r.Error }
        }
        if ($sw.ElapsedMilliseconds -ge $WaitMs) {
            if ($FlushPartial -and $script:RxBuf.Trim().Length -gt 0) {
                $line = $script:RxBuf.Trim()
                $script:RxBuf = ''
                return [pscustomobject]@{ Line=$line; Closed=$false; TimedOut=$true; Error=$null }
            }
            return [pscustomobject]@{ Line=$null; Closed=$false; TimedOut=$true; Error=$null }
        }
        $remain = $WaitMs - $sw.ElapsedMilliseconds
        $sleep = [int][Math]::Min(20, [Math]::Max(1, $remain))
        Start-Sleep -Milliseconds $sleep
    }
}

# ============================================================================
# 触发读码一轮 + 断线处理
# ============================================================================

# 执行一轮：排空残留 -> 发触发（默认 LON + CRLF）-> 等应答并分类。
# 返回 Result：Code（收到条码）/ ErrorText（只收到 ERROR 等错误文本）/
#              Timeout（连接在线但超时无应答）/ Disconnected（读写期间连接断开）
function Invoke-TriggerRound {
    param([System.Net.Sockets.TcpClient]$TcpClient)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    # 1) 发送前先排空已到达的残留数据（上一轮迟到应答/读码器主动推的旧码），不当作本轮应答
    $drain = Read-AvailableLines -TcpClient $TcpClient
    if ($drain.Closed) {
        return [pscustomobject]@{ Result='Disconnected'; Sent=$false; Lines=@(); LatencyMs=-1; ElapsedMs=[int]$sw.ElapsedMilliseconds
            Detail=('发送前检测到连接断开：' + $drain.Error); CodeLine=$null; DisconnectError=$drain.Error }
    }
    if ($script:PendingLines.Count -gt 0 -or $script:RxBuf.Trim().Length -gt 0) {
        $stale = New-Object System.Collections.ArrayList
        while ($script:PendingLines.Count -gt 0) {
            [void]$stale.Add([string]$script:PendingLines[0])
            $script:PendingLines.RemoveAt(0)
        }
        if ($script:RxBuf.Trim().Length -gt 0) { [void]$stale.Add($script:RxBuf.Trim()); $script:RxBuf = '' }
        foreach ($s in $stale) {
            $script:Stats['StaleDataCount']++
            Add-Event -EventName 'StaleData' -Result 'Ignored' -Detail $s
        }
    }

    # 2) 发送触发指令（自动补 \r\n，对齐 ScannerTcpService 的发送方式）
    try {
        $payload = $TriggerCommand + "`r`n"
        $bytes = [System.Text.Encoding]::ASCII.GetBytes($payload)
        $script:Stream.Write($bytes, 0, $bytes.Length)
        $script:Stream.Flush()
    } catch {
        $msg = $_.Exception.Message
        return [pscustomobject]@{ Result='Disconnected'; Sent=$false; Lines=@(); LatencyMs=-1; ElapsedMs=[int]$sw.ElapsedMilliseconds
            Detail=('发送触发指令失败：' + $msg); CodeLine=$null; DisconnectError=$msg }
    }

    # 3) 等应答：第一行最多等 ResponseTimeoutMs；若先收到错误文本，只在 ErrorGraceMs 内继续等
    #    后续行（现场可能先推 ERROR 再读出真码）；收到真码立刻结束本轮。
    $rxLines = New-Object System.Collections.ArrayList
    $result = $null
    $codeLine = $null
    $firstLatency = -1
    $resultLatency = -1
    $hadErrorLine = $false
    $stopReading = $false
    while (-not $stopReading) {
        $waitMs = 0
        if ($rxLines.Count -eq 0) {
            $waitMs = $ResponseTimeoutMs
        } else {
            $remain = ($firstLatency + $ErrorGraceMs) - [int]$sw.ElapsedMilliseconds
            if ($remain -le 0) { break }
            $waitMs = [int]$remain
        }
        $one = Read-OneLine -TcpClient $TcpClient -WaitMs $waitMs -FlushPartial
        if ($one.Closed) {
            $msg = $one.Error
            $detail = '读取应答期间连接断开：' + $msg
            if ($rxLines.Count -gt 0) { $detail += '；已收到：' + (($rxLines.ToArray()) -join ' | ') }
            return [pscustomobject]@{ Result='Disconnected'; Sent=$true; Lines=@($rxLines.ToArray()); LatencyMs=$firstLatency
                ElapsedMs=[int]$sw.ElapsedMilliseconds; Detail=$detail; CodeLine=$codeLine; DisconnectError=$msg }
        }
        if ($null -eq $one.Line) { break }
        $line = ([string]$one.Line).Trim()
        if ($line.Length -eq 0) { continue }
        $lat = [int]$sw.ElapsedMilliseconds
        [void]$rxLines.Add($line)
        if ($firstLatency -lt 0) { $firstLatency = $lat }
        if (Test-ErrorText -Line $line) {
            $hadErrorLine = $true
            continue
        }
        # 非错误文本即认为是条码：立即结束本轮
        $result = 'Code'
        $codeLine = $line
        $resultLatency = $lat
        $stopReading = $true
        break
    }

    if (-not $result) {
        if ($rxLines.Count -eq 0) { $result = 'Timeout'; $resultLatency = -1 }
        elseif ($hadErrorLine) { $result = 'ErrorText'; $resultLatency = $firstLatency }
        else { $result = 'Code'; $resultLatency = $firstLatency; $codeLine = [string]$rxLines[0] }
    }
    $detail = ''
    if ($rxLines.Count -gt 0) {
        $detail = ($rxLines.ToArray() -join ' | ')
        if ($detail.Length -gt 200) { $detail = $detail.Substring(0, 200) + '...' }
    }
    if ($result -eq 'Timeout') { $detail = ('{0}ms 内无任何应答（连接仍在线）' -f $ResponseTimeoutMs) }
    return [pscustomobject]@{
        Sent=$true; Result=$result; Lines=@($rxLines.ToArray()); LatencyMs=$resultLatency
        ElapsedMs=[int]$sw.ElapsedMilliseconds; Detail=$detail; CodeLine=$codeLine; DisconnectError=''
    }
}

# 长测连接意外断开时的统一收口：累计在线时长、记断线明细、关 socket、安排重连。
# 注意：测试正常结束主动关连接不走这里（不走 LostCount）。
function Handle-Disconnect {
    param([string]$Reason)
    if ([string]::IsNullOrWhiteSpace($Reason)) { $Reason = '连接断开（原因未明）' }
    $now = [DateTime]::UtcNow
    if ($script:LinkUp) {
        $onlineMs = ($now - $script:LinkUpAt).TotalMilliseconds
        if ($onlineMs -lt 0) { $onlineMs = 0 }
        $script:Stats['OnlineTotalMs'] += $onlineMs
        if ($onlineMs -gt $script:Stats['MaxOnlineMs']) { $script:Stats['MaxOnlineMs'] = $onlineMs }
        $script:Stats['LostCount']++
        $onlineSec = [Math]::Round($onlineMs / 1000.0, 1)
        [void]$script:DisconnectLog.Add([pscustomobject]@{
            Time = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
            OnlineSec = $onlineSec
            Reason = $Reason
        })
        Add-Event -EventName 'Disconnect' -Result 'Lost' -Detail $Reason -DurationMs $onlineMs
        $script:LinkUp = $false
        $script:LinkUpAt = [DateTime]::MinValue
        try { if ($script:Stream) { $script:Stream.Close() } } catch { }
        try { if ($script:Tcp) { $script:Tcp.Close() } } catch { }
        $script:Stream = $null
        $script:Tcp = $null
        $script:RxBuf = ''
        $script:PendingLines.Clear()
        $script:ReconnectPending = $true
        $script:NextConnectUtc = [DateTime]::UtcNow.AddMilliseconds([Math]::Max(200, $ReconnectDelayMs))
    } else {
        # 重复调用/不在线：只清理，不重复计数
        try { if ($script:Stream) { $script:Stream.Close() } } catch { }
        try { if ($script:Tcp) { $script:Tcp.Close() } } catch { }
        $script:Stream = $null
        $script:Tcp = $null
        $script:RxBuf = ''
        $script:PendingLines.Clear()
    }
}

# ============================================================================
# 预检（检测上位机/已有连接，防止抢读码器连接）与参数校验
# ============================================================================
function Invoke-Precheck {
    $risk = $false
    $notes = New-Object System.Collections.ArrayList
    # 1) 本机上位机进程
    try {
        $procs = @(Get-Process -Name 'IrisVision' -ErrorAction SilentlyContinue)
        if ($procs.Count -gt 0) {
            $risk = $true
            $ids = (@($procs | ForEach-Object { $_.Id }) -join ',')
            [void]$notes.Add('检测到本机上位机 IrisVision 正在运行（PID=' + $ids + '）')
        }
    } catch { }
    # 2) 是否已有到读码器的 TCP 连接（如上位机已连上）
    try {
        $conns = @(Get-NetTCPConnection -RemoteAddress $ScannerIp -RemotePort $Port -State Established -ErrorAction Stop)
        if ($conns.Count -gt 0) {
            $risk = $true
            $owners = @()
            $pids = @($conns | ForEach-Object { $_.OwningProcess } | Sort-Object -Unique)
            foreach ($procId in $pids) {
                $name = 'PID ' + $procId
                try {
                    $p = Get-Process -Id $procId -ErrorAction Stop
                    $name = $p.ProcessName + '(' + $procId + ')'
                } catch { }
                $owners += $name
            }
            [void]$notes.Add('检测到已有到读码器 ' + $ScannerIp + ':' + $Port + ' 的 TCP 连接（占用：' + ($owners -join '、') + '）')
        }
    } catch { }
    $script:PrecheckRisk = $risk
    $script:PrecheckNotes = $notes

    Write-Host ''
    Write-Host '================ 扫码枪连接稳定性测试 ================' -ForegroundColor Cyan
    Write-Host ('测试对象: ' + $ScannerIp + ':' + $Port + '    计划时长: ' + $DurationMinutes + ' 分钟    触发: ' + $(if ($NoTrigger) { '关闭（-NoTrigger）' } else { $TriggerCommand + ' / 间隔 ' + $IntervalMs + 'ms' }))
    Write-Host '提醒: 测试期间本脚本会独占读码器 TCP 连接；请先关闭上位机 IrisVision、停止产线（PLC 不在扫码触发）。'
    Write-Host '提醒: 默认周期发 LON 触发读码——请确保读码器视野内有测试条码；无码/读码失败会返回 ERROR 等文本（读码层结果，不代表 TCP 断线）。仅测连接可用 -NoTrigger。'
    if ($risk) {
        foreach ($n in $notes) { Write-Host ('[警告] ' + $n) -ForegroundColor Yellow }
        Write-Host '[警告] 上位机每 3 秒会自动重连读码器并重发 LON，与本脚本同时运行会互相抢连接、互相触发。' -ForegroundColor Yellow
    } else {
        Write-Host '[预检] 未检测到本机上位机进程，也未检测到已有到读码器的 TCP 连接。' -ForegroundColor Green
    }
    if (-not $risk) { return $true }
    if ($Yes) {
        Write-Host '[提醒] 已指定 -Yes：存在上述风险仍继续运行，报告会注明该风险，结果可能受抢连接干扰。' -ForegroundColor Yellow
        return $true
    }
    if ($NonInteractive -or [Console]::IsInputRedirected) {
        Write-Host '[中止] 检测到与上位机/已有连接的冲突风险，且当前为非交互模式未指定 -Yes，退出。' -ForegroundColor Red
        Write-Host '       请先关闭上位机 IrisVision 后重跑；确需并发测试再显式加 -Yes。' -ForegroundColor Red
        return $false
    }
    $ans = Read-Host '确认已关闭上位机并停止产线，继续测试请输入 Y 回车（其它输入或直接回车退出）'
    if ($ans -match '^[Yy]') { return $true }
    Write-Host '[中止] 用户取消，未开始测试。' -ForegroundColor Yellow
    return $false
}

# 参数合法性校验；发现问题直接打印并 exit 1（发生在任何文件创建之前）
function Assert-Parameters {
    if ([string]::IsNullOrWhiteSpace($ScannerIp)) { Write-Host '[参数错误] -ScannerIp 不能为空'; exit 1 }
    if ($Port -lt 1 -or $Port -gt 65535) { Write-Host '[参数错误] -Port 必须在 1~65535'; exit 1 }
    if ($DurationMinutes -le 0) { Write-Host '[参数错误] -DurationMinutes 必须大于 0'; exit 1 }
    if ($IntervalMs -lt 50) { Write-Host '[参数错误] -IntervalMs 不能小于 50'; exit 1 }
    if ($ConnectTimeoutMs -lt 100) { Write-Host '[参数错误] -ConnectTimeoutMs 不能小于 100'; exit 1 }
    if ($ResponseTimeoutMs -lt 100) { Write-Host '[参数错误] -ResponseTimeoutMs 不能小于 100'; exit 1 }
    if ($SkipProbe -eq $false -and $ProbeCount -lt 0) { Write-Host '[参数错误] -ProbeCount 不能为负数'; exit 1 }
    if ($ProbeHoldMs -lt 0) { Write-Host '[参数错误] -ProbeHoldMs 不能为负数'; exit 1 }
    if ($ProbeSpacingMs -lt 0) { Write-Host '[参数错误] -ProbeSpacingMs 不能为负数'; exit 1 }
    if ($ReconnectDelayMs -lt 100) { Write-Host '[参数错误] -ReconnectDelayMs 不能小于 100'; exit 1 }
    if ($ErrorGraceMs -lt 0) { Write-Host '[参数错误] -ErrorGraceMs 不能为负数'; exit 1 }
    if (-not $NoTrigger -and [string]::IsNullOrWhiteSpace($TriggerCommand)) { Write-Host '[参数错误] -TriggerCommand 不能为空（不发触发请用 -NoTrigger）'; exit 1 }
    try { [void][System.Text.RegularExpressions.Regex]::IsMatch('x', $ErrorTextPattern) }
    catch { Write-Host ('[参数错误] -ErrorTextPattern 不是合法正则：' + $_.Exception.Message); exit 1 }
}

# ============================================================================
# 汇总报告（Write-StabilityReport）
# ============================================================================
function Write-StabilityReport {
    if ($script:ReportDone) { return }
    $script:ReportDone = $true
    $s = $script:Stats
    $S = $script:Stats
    $endLocal = Get-Date
    $totalSec = ([DateTime]::UtcNow - $script:StartUtc).TotalSeconds
    if ($totalSec -lt 0) { $totalSec = 0 }
    $longRan = ($null -ne $s['LongStartUtc'])
    $lines = @()
    $lines += '============================================================'
    $lines += ' 扫码枪连接稳定性测试报告（Test-ScannerStability）'
    $lines += '============================================================'
    $lines += ('测试对象      : ' + $ScannerIp + ':' + $Port)
    $lines += ('开始 / 结束   : ' + $script:StartLocalText + ' / ' + $endLocal.ToString('yyyy-MM-dd HH:mm:ss') + ('（实际 {0:F1} 分钟）' -f ($totalSec / 60.0)))
    if ($script:Interrupted) { $lines += '运行状态      : 测试被提前中断（Ctrl+C 或异常），以下为已收集数据的统计' }
    if ($script:FatalError) { $lines += ('异常信息      : ' + $script:FatalError) }
    $preLine = '未检测到上位机 IrisVision 进程，也未检测到已有到读码器的 TCP 连接'
    if ($script:PrecheckRisk) {
        $forceText = '已确认后继续'
        if ($Yes) { $forceText = '已用 -Yes 强制继续，结果可能受抢连接干扰' }
        $preLine = '存在风险：' + ($script:PrecheckNotes -join '；') + '（' + $forceText + '）'
    }
    $lines += ('预检结果      : ' + $preLine)
    $triggerDesc = '未开启（-NoTrigger，仅监测连接层，不发触发）'
    if (-not $NoTrigger) {
        $triggerDesc = '指令 ' + $TriggerCommand + '，每轮结束后间隔 ' + $IntervalMs + 'ms；应答超时 ' + $ResponseTimeoutMs + 'ms；错误文本宽限 ' + $ErrorGraceMs + 'ms'
    }
    $lines += ('触发设置      : ' + $triggerDesc)
    $lines += ('超时/重连设置 : 建连 ' + $ConnectTimeoutMs + 'ms；断线后 ' + $ReconnectDelayMs + 'ms 重连；TCP KeepAlive 已启用')
    $lines += ('输出目录      : ' + $script:OutDir)
    $lines += '------------------------------------------------------------'
    $lines += '一、TCP 连接层'
    $probePerformed = ($false -eq $SkipProbe) -and ($ProbeCount -gt 0) -and ($s['ProbeTotal'] -gt 0)
    if ($probePerformed) {
        $probeRate = $s['ProbeOk'] * 100.0 / $s['ProbeTotal']
        $lines += ('  1) 反复建连探测: 共 ' + $s['ProbeTotal'] + ' 次，成功 ' + $s['ProbeOk'] + ('（{0:F1}%）' -f $probeRate) + '，失败 ' + $s['ProbeFail'] + '（超时 ' + $s['ProbeTimeout'] + ' / 被拒绝 ' + $s['ProbeRefused'] + ' / 其它错误 ' + $s['ProbeOtherError'] + '）')
        $lines += ('     建连耗时: ' + (Get-LatencyText -List $s['ProbeLatencies']))
        $lines += ('     建连后短时间即被对端断开（保持窗口 ' + $ProbeHoldMs + 'ms 内）: ' + $s['ProbeShortLived'] + ' 次')
        if ($s['ProbeFailNotes'].Count -gt 0) {
            $lines += '     失败明细（最多列前 8 条，其余见 CSV）:'
            $show = [Math]::Min(8, $s['ProbeFailNotes'].Count)
            for ($i = 0; $i -lt $show; $i++) { $lines += ('       - ' + $s['ProbeFailNotes'][$i]) }
            if ($s['ProbeFailNotes'].Count -gt $show) { $lines += ('       ... 其余 ' + ($s['ProbeFailNotes'].Count - $show) + ' 条见 CSV') }
        }
    } else {
        $lines += '  1) 反复建连探测: 已跳过'
    }
    $longSec = 0.0
    if ($longRan) {
        $longEnd = $s['LongEndUtc']
        if ($null -eq $longEnd) { $longEnd = [DateTime]::UtcNow }
        $longSec = ($longEnd - $s['LongStartUtc']).TotalSeconds
        if ($longSec -lt 0) { $longSec = 0 }
        $onlineSec = $s['OnlineTotalMs'] / 1000.0
        $onlineRate = 0.0
        if ($longSec -gt 0) { $onlineRate = $onlineSec * 100.0 / $longSec; if ($onlineRate -gt 100) { $onlineRate = 100 } }
        $lines += ('  2) 长连接保持: 长测历时 ' + ('{0:F1}s' -f $longSec) + '；在线合计 ' + ('{0:F1}s' -f $onlineSec) + ('（占 {0:F1}%）' -f $onlineRate) + '；意外断线 ' + $s['LostCount'] + ' 次；最长连续在线 ' + ('{0:F1}s' -f ($s['MaxOnlineMs'] / 1000.0)))
        $firstText = '长测首次连接成功'
        if (-not $s['LongEverConnected']) { $firstText = '长测阶段始终未能建立连接' }
        elseif ($s['InitialConnectFail'] -gt 0) { $firstText = '长测首次建连前失败 ' + $s['InitialConnectFail'] + ' 次后连上' }
        $lines += ('     连接建立: ' + $firstText + '；重连尝试 ' + $s['ReconnectAttempts'] + ' 次，成功 ' + $s['ReconnectOk'] + ' 次，失败 ' + $s['ReconnectFail'] + ' 次')
        if ($s['ReconnectLatencies'].Count -gt 0) { $lines += ('     重连耗时: ' + (Get-LatencyText -List $s['ReconnectLatencies'])) }
        if ($script:DisconnectLog.Count -gt 0) {
            $lines += '     断线明细（最多列前 10 条，其余见 CSV 的 Disconnect 事件）:'
            $showD = [Math]::Min(10, $script:DisconnectLog.Count)
            for ($i = 0; $i -lt $showD; $i++) {
                $d = $script:DisconnectLog[$i]
                $lines += ('       - ' + $d.Time + '（在线 ' + ('{0:F1}' -f $d.OnlineSec) + 's 后断开）: ' + $d.Reason)
            }
            if ($script:DisconnectLog.Count -gt $showD) { $lines += ('       ... 其余 ' + ($script:DisconnectLog.Count - $showD) + ' 次见 CSV') }
        }
    } else {
        $lines += '  2) 长连接保持: 未执行（测试在探测阶段或之前结束）'
    }
    $connIssues = @()
    if ($probePerformed -and $s['ProbeFail'] -gt 0) { $connIssues += ('反复建连失败 ' + $s['ProbeFail'] + ' 次') }
    if ($probePerformed -and $s['ProbeShortLived'] -gt 0) { $connIssues += ('建连后短时间被对端断开 ' + $s['ProbeShortLived'] + ' 次') }
    if ($s['LostCount'] -gt 0) { $connIssues += ('长测期间意外断线 ' + $s['LostCount'] + ' 次') }
    if ($longRan -and -not $s['LongEverConnected']) { $connIssues += '长测阶段始终未能建立连接' }
    elseif ($longRan -and $s['InitialConnectFail'] -gt 0) { $connIssues += ('长测开始阶段建连失败 ' + $s['InitialConnectFail'] + ' 次') }
    $connStable = $false
    if ($connIssues.Count -eq 0 -and ($longRan -or $probePerformed)) {
        $connStable = $true
        $connVerdict = '稳定：未发现建连失败、短命断开或长测断线。'
    } elseif ($connIssues.Count -gt 0) {
        $connVerdict = '不稳定/存在异常：' + ($connIssues -join '；') + '。'
    } else {
        $connVerdict = '无有效连接层样本。'
    }
    $lines += ('  连接层结论: ' + $connVerdict)
    $lines += '------------------------------------------------------------'
    $lines += '二、读码/触发层'
    $readStable = $false
    if ($NoTrigger) {
        $lines += '  本次使用 -NoTrigger，未发送触发指令，不评价读码层。'
        $lines += '  读码层结论: 未评价（仅测连接层）。'
    } elseif ($s['TriggerTotal'] -eq 0) {
        $lines += '  长测期间未完成任何触发（可能始终未能连接），无法评价读码层。'
        $lines += '  读码层结论: 无样本。'
    } else {
        $tt = $s['TriggerTotal']
        $tc = $s['TriggerCode']; $te = $s['TriggerErrorText']; $to = $s['TriggerTimeout']; $td = $s['TriggerDisconnected']
        $codeRate = $tc * 100.0 / $tt
        $lines += ('  触发总次数 ' + $tt + '：真码 ' + $tc + ('（{0:F1}%）' -f $codeRate) + '；错误文本 ' + $te + ('（{0:F1}%）' -f ($te * 100.0 / $tt)) + '；无应答超时 ' + $to + ('（{0:F1}%）' -f ($to * 100.0 / $tt)) + '；触发中连接断开 ' + $td + ('（{0:F1}%）' -f ($td * 100.0 / $tt)) + '（真码中另有 ' + $s['TriggerCodeAfterError'] + ' 次同时先报了错误文本，不重复计入错误文本）')
        $lines += ('  其中：先收到错误文本、后收到真码（同一轮内）: ' + $s['TriggerCodeAfterError'] + ' 次')
        $lines += ('  真码响应延迟: ' + (Get-LatencyText -List $s['CodeLatencies']))
        $lines += ('  错误文本响应延迟: ' + (Get-LatencyText -List $s['ErrorLatencies']))
        if ($s['ErrorSamples'].Count -gt 0) {
            $errParts = @($s['ErrorSamples'].GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 8 | ForEach-Object { $k = [string]$_.Key; if ($k.Length -gt 60) { $k = $k.Substring(0, 60) + '...' }; $k + ' x' + $_.Value })
            $lines += ('  错误文本样本（按出现次数）: ' + ($errParts -join '；'))
        }
        if ($s['CodeSamples'].Count -gt 0) {
            $codeShow = @($s['CodeSamples'] | Select-Object -First 10)
            $lines += ('  真码样本（最多 10 个）: ' + ($codeShow -join '，'))
        }
        if ($s['StaleDataCount'] -gt 0 -or $s['UnsolicitedCount'] -gt 0) {
            $lines += ('  非请求/残留数据（未计入触发结果）: 触发前排空 StaleData ' + $s['StaleDataCount'] + ' 条；空闲期主动推入 Unsolicited ' + $s['UnsolicitedCount'] + ' 条')
        }
        $lines += '  说明: 触发中连接断开已归连接层；无应答超时指连接仍在线但等待期内没有任何应答。'
        $readIssues = @()
        if ($te -gt 0) { $readIssues += ('收到错误文本 ' + $te + ' 次（读码器明确回报读码失败）') }
        if ($to -gt 0) { $readIssues += ('在线但无应答超时 ' + $to + ' 次') }
        if ($td -gt 0) { $readIssues += ('触发读取过程中连接断开 ' + $td + ' 次（属连接层）') }
        if ($tc -eq $tt) {
            $readStable = $true
            $readVerdict = '稳定：所有 ' + $tt + ' 次触发都读到了条码。'
        } else {
            $readVerdict = '存在异常：真码成功率 ' + ('{0:F1}%' -f $codeRate) + '（' + $tc + '/' + $tt + '）；' + ($readIssues -join '；') + '。'
        }
        $lines += ('  读码层结论: ' + $readVerdict)
        # 两层交叉判读提示（只提示方向，不代替根因分析）
        if ($te -gt 0 -and $connStable) {
            $lines += '  交叉判读: TCP 连接层稳定但出现读码错误文本 -> 更像读码参数（曝光/对焦/光源）或码质量/位置问题，不是 TCP 连接不稳定。'
        }
        if ($te -gt 0 -and -not $connStable) {
            $lines += '  交叉判读: 读码错误与连接层异常同时存在 -> 两类问题都有，连接层（网络/供电/读码器服务）与读码参数需分别排查。'
        }
        if ($to -gt 0 -and $connStable -and $te -eq 0 -and $td -eq 0) {
            $lines += '  交叉判读: 连接在线但触发后完全无应答 -> 检查触发指令（' + $TriggerCommand + '）是否为读码器识别的触发命令、读码器触发/应答模式设置。'
        }
    }
    $lines += '------------------------------------------------------------'
    $lines += '三、判读说明'
    $lines += '  - TCP 连接层反映“网络 / 读码器 TCP 服务 / 连接保持”是否稳定：建连超时、连接被拒、'
    $lines += '    保持期断线、重连失败属这一类，与曝光参数等读码设置无关。'
    $lines += '  - 读码/触发层反映“触发后是否读到码”：返回 ERROR / ERROR::0%:0 等错误文本或在线无应答，'
    $lines += '    通常与曝光/对焦/光源/码质量/读码参数（传感器内部设置）有关，不一定代表 TCP 断线。'
    $lines += '  - 两层相互独立。若 TCP 稳定但错误文本多 -> 先查读码参数与码质量；若 TCP 频繁断线 ->'
    $lines += '    先查读码器供电/网线/交换机/读码器 TCP 服务，这两条线不要混为一谈。'
    $lines += '  - 未加 -NoTrigger 时请确保读码器视野内有测试条码：无码/读码失败返回 ERROR 等文本属读码层结果，不代表 TCP 断线。'
    $lines += '  - 触发模式下若网线被拔/读码器断电，TCP 半开连接通常要等系统重传超时（约十几到几十秒）才会报断线，此前可能先表现为连续“无应答超时”。'
    $lines += '  - 单次客户端实测只能看当前时段；偶发/低频问题请延长 -DurationMinutes 或多次运行对比。'
    $lines += ('  - 建议把整个输出目录打包回传：' + $script:OutDir)
    $lines += '============================================================'
    $reportText = ($lines -join "`r`n")
    if ($script:SummaryFile) {
        try { [System.IO.File]::WriteAllText($script:SummaryFile, $reportText + "`r`n", $script:Utf8Bom) }
        catch { Write-Host ('[警告] 写汇总文件失败：' + $_.Exception.Message) -ForegroundColor Yellow }
    }
    Write-Host ''
    Write-Host $reportText
    if ($script:SummaryFile) { Write-Host ('[报告已保存] ' + $script:SummaryFile) -ForegroundColor Green }
    Write-Host ('[输出目录] ' + $script:OutDir + '（含 .log / .csv / .summary.txt）') -ForegroundColor Cyan
}

# ============================================================================
# 阶段一：反复建连探测
# ============================================================================
# 目的：在"每次都是全新连接"的条件下测建连成功率/耗时，以及读码器是否
#       接受连接后短时间就把客户端踢掉（短命连接）。探测用的连接是局部变量，
#       不触碰长测的 $script:Tcp/$script:Stream；结束后主动关闭，不让读码器积压。
function Invoke-ConnectionProbe {
    if ($SkipProbe -or $ProbeCount -le 0) {
        Write-Log -Level 'INFO' -Message '阶段一：已跳过反复建连探测（-SkipProbe 或 -ProbeCount 0）'
        return
    }
    Write-Log -Level 'INFO' -Message ('阶段一：开始反复建连探测，共 ' + $ProbeCount + ' 次（每次建连成功后保持 ' + $ProbeHoldMs + 'ms 再主动关闭，两次间隔 ' + $ProbeSpacingMs + 'ms，建连超时 ' + $ConnectTimeoutMs + 'ms）')
    $s = $script:Stats
    for ($i = 1; $i -le $ProbeCount; $i++) {
        $res = Connect-Scanner -TimeoutMs $ConnectTimeoutMs
        $s['ProbeTotal']++
        if (-not $res.Ok) {
            $s['ProbeFail']++
            if ($res.Result -eq 'Timeout') { $s['ProbeTimeout']++ }
            elseif ($res.Result -eq 'Refused') { $s['ProbeRefused']++ }
            else { $s['ProbeOtherError']++ }
            $note = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' 第 ' + $i + ' 次：' + $res.Result + ' - ' + $res.Error
            [void]$s['ProbeFailNotes'].Add($note)
            Add-Event -EventName 'Probe' -Result $res.Result -LatencyMs $res.ElapsedMs -Detail ('第 ' + $i + '/' + $ProbeCount + ' 次：' + $res.Error)
        } else {
            $s['ProbeOk']++
            [void]$s['ProbeLatencies'].Add([double]$res.ElapsedMs)
            $tcp = $res.Tcp
            $stream = $null
            $shortLived = $false
            $errText = ''
            $kickMs = 0
            $holdData = New-Object System.Text.StringBuilder
            try {
                $stream = $tcp.GetStream()
                $holdSw = [System.Diagnostics.Stopwatch]::StartNew()
                while ($holdSw.ElapsedMilliseconds -lt $ProbeHoldMs) {
                    $closed = $false
                    $poll = $false
                    try { $poll = $tcp.Client.Poll(0, [System.Net.Sockets.SelectMode]::SelectRead) }
                    catch { $poll = $true; $errText = $_.Exception.Message }
                    if ($poll) {
                        try {
                            $avail = $tcp.Client.Available
                            $toRead = 1024
                            if ($avail -gt 0 -and $avail -lt 1024) { $toRead = $avail }
                            $buf = New-Object byte[] $toRead
                            $n = $stream.Read($buf, 0, $toRead)
                            if ($n -le 0) { $closed = $true; $errText = '对端关闭连接（Read 返回 0）' }
                            else { [void]$holdData.Append([System.Text.Encoding]::ASCII.GetString($buf, 0, $n)) }
                        } catch { $closed = $true; $errText = $_.Exception.Message }
                    }
                    if ($closed) { $shortLived = $true; $kickMs = [int]$holdSw.ElapsedMilliseconds; break }
                    Start-Sleep -Milliseconds 25
                }
                if ($holdData.Length -gt 0) {
                    $hd = $holdData.ToString().Trim()
                    if ($hd.Length -gt 80) { $hd = $hd.Substring(0, 80) + '...' }
                    Add-Event -EventName 'ProbeData' -Result 'Ignored' -Detail ('第 ' + $i + ' 次保持期内收到数据（未当作应答）: ' + $hd)
                }
                if ($shortLived) {
                    $s['ProbeShortLived']++
                    Add-Event -EventName 'Probe' -Result 'ShortLived' -LatencyMs $res.ElapsedMs -DurationMs $kickMs -Detail ('第 ' + $i + '/' + $ProbeCount + ' 次：建连成功后 ' + $kickMs + 'ms 被对端断开（' + $errText + '）')
                } else {
                    Add-Event -EventName 'Probe' -Result 'OK' -LatencyMs $res.ElapsedMs -Detail ('第 ' + $i + '/' + $ProbeCount + ' 次：建连成功并保持 ' + $ProbeHoldMs + 'ms 正常')
                }
            } catch {
                Add-Event -EventName 'Probe' -Result 'OK' -LatencyMs $res.ElapsedMs -Detail ('第 ' + $i + '/' + $ProbeCount + ' 次：建连成功（保持检测出现异常：' + $_.Exception.Message + '）')
            } finally {
                try { if ($null -ne $stream) { $stream.Close() } } catch { }
                try { $tcp.Close() } catch { }
            }
        }
        if ($i -lt $ProbeCount -and $ProbeSpacingMs -gt 0) { Start-Sleep -Milliseconds $ProbeSpacingMs }
    }
    Write-Log -Level 'INFO' -Message ('阶段一完成：成功 ' + $s['ProbeOk'] + ' 次 / 失败 ' + $s['ProbeFail'] + ' 次 / 短命连接 ' + $s['ProbeShortLived'] + ' 次')
}

# ============================================================================
# 阶段二：长连接稳定性测试
# ============================================================================
# 逻辑：保持一个长连接；默认按 IntervalMs 周期发 TriggerCommand 并等应答；
#       连接意外断开即计入断线明细，延时 ReconnectDelayMs 后自动重连；
#       空闲期/触发前收到的非请求数据只记录、不计入触发结果。
function Invoke-LongRun {
    $s = $script:Stats
    $s['LongStartUtc'] = [DateTime]::UtcNow
    $deadline = [DateTime]::UtcNow.AddMinutes($DurationMinutes)
    $script:NextConnectUtc = [DateTime]::UtcNow
    $script:ReconnectPending = $false
    $script:LinkUp = $false
    $nextTriggerUtc = [DateTime]::UtcNow
    $modeText = '周期触发 ' + $TriggerCommand + '（间隔 ' + $IntervalMs + 'ms，应答超时 ' + $ResponseTimeoutMs + 'ms）'
    if ($NoTrigger) { $modeText = '不触发（-NoTrigger，仅保持连接并监听）' }
    Write-Log -Level 'INFO' -Message ('阶段二：开始长连接测试，时长 ' + $DurationMinutes + ' 分钟（预计至 ' + (Get-Date).AddMinutes($DurationMinutes).ToString('HH:mm:ss') + '）；模式：' + $modeText)

    while ([DateTime]::UtcNow -lt $deadline) {
        # ---------- 未在线：建连 / 等待重连时刻 ----------
        if (-not $script:LinkUp) {
            if ([DateTime]::UtcNow -lt $script:NextConnectUtc) {
                $waitMs = [int][Math]::Min(100, [Math]::Max(1, ($script:NextConnectUtc - [DateTime]::UtcNow).TotalMilliseconds))
                Start-Sleep -Milliseconds $waitMs
                continue
            }
            # 曾连上过（即使 ReconnectPending 异常丢失）之后的连接都按“重连”统计
            $isReconnect = ($script:ReconnectPending -or $s['LongEverConnected'])
            if ($isReconnect) { $s['ReconnectAttempts']++ }
            $res = Connect-Scanner -TimeoutMs $ConnectTimeoutMs
            if (-not $res.Ok) {
                $evName = 'Connect'
                if ($isReconnect) { $s['ReconnectFail']++; $evName = 'Reconnect' }
                else { $s['InitialConnectFail']++ }
                Add-Event -EventName $evName -Result $res.Result -LatencyMs $res.ElapsedMs -Detail ('阶段二建连失败：' + $res.Error)
                $script:NextConnectUtc = [DateTime]::UtcNow.AddMilliseconds([Math]::Max(100, $ReconnectDelayMs))
                continue
            }
            $script:Tcp = $res.Tcp
            try {
                $script:Stream = $script:Tcp.GetStream()
            } catch {
                $streamErr = $_.Exception.Message
                try { $script:Tcp.Close() } catch { }
                $script:Tcp = $null
                $script:Stream = $null
                if ($isReconnect) { $s['ReconnectFail']++ } else { $s['InitialConnectFail']++ }
                Add-Event -EventName 'Connect' -Result 'Error' -LatencyMs $res.ElapsedMs -Detail ('建连后取流失败：' + $streamErr)
                $script:NextConnectUtc = [DateTime]::UtcNow.AddMilliseconds([Math]::Max(100, $ReconnectDelayMs))
                continue
            }
            $script:LinkUp = $true
            $script:LinkUpAt = [DateTime]::UtcNow
            $script:RxBuf = ''
            $script:PendingLines.Clear()
            $s['LongEverConnected'] = $true
            $script:ReconnectPending = $false
            if ($isReconnect) {
                $s['ReconnectOk']++
                [void]$s['ReconnectLatencies'].Add([double]$res.ElapsedMs)
                $detail = '重连成功，恢复长连接'
                if ($NoTrigger) { $detail += '（不发送触发）' } else { $detail += ('，随后按间隔 ' + $IntervalMs + 'ms 周期触发 ' + $TriggerCommand) }
                Add-Event -EventName 'Reconnect' -Result 'OK' -LatencyMs $res.ElapsedMs -Detail $detail
            } else {
                $detail = '首次连接成功，开始保持长连接'
                if ($s['InitialConnectFail'] -gt 0) { $detail = '首次建连在失败 ' + $s['InitialConnectFail'] + ' 次后成功，开始保持长连接' }
                Add-Event -EventName 'Connect' -Result 'OK' -LatencyMs $res.ElapsedMs -Detail $detail
            }
            $nextTriggerUtc = [DateTime]::UtcNow
            continue
        }

        # ---------- 在线：先非阻塞读当前已到达的数据 + 检查是否被断开 ----------
        $r = Read-AvailableLines -TcpClient $script:Tcp
        if ($r.Closed) {
            Handle-Disconnect -Reason ('空闲读取时检测到断开：' + $r.Error)
            continue
        }
        if ($script:PendingLines.Count -gt 0) {
            while ($script:PendingLines.Count -gt 0) {
                $line = [string]$script:PendingLines[0]
                $script:PendingLines.RemoveAt(0)
                $s['UnsolicitedCount']++
                $short = $line
                if ($short.Length -gt 120) { $short = $short.Substring(0, 120) + '...' }
                Add-Event -EventName 'Unsolicited' -Result 'Ignored' -Detail ('空闲期收到非请求数据（不当作触发结果）: ' + $short)
            }
        }
        $now = [DateTime]::UtcNow
        if ($now -ge $deadline) { break }

        # ---------- -NoTrigger：仅保持连接并监听 ----------
        if ($NoTrigger) {
            $sleepMs = 50
            $remain = ($deadline - $now).TotalMilliseconds
            if ($remain -lt $sleepMs) { $sleepMs = [int][Math]::Max(1, $remain) }
            Start-Sleep -Milliseconds $sleepMs
            continue
        }

        # ---------- 到触发时刻：执行一轮触发读码 ----------
        if ($now -ge $nextTriggerUtc) {
            $tr = Invoke-TriggerRound -TcpClient $script:Tcp
            if ($tr.Result -eq 'Disconnected') {
                if ($tr.Sent) {
                    # 触发指令已发出后断线：归连接层，同时计入触发总数里的“触发中连接断开”
                    $s['TriggerTotal']++
                    $s['TriggerDisconnected']++
                    Add-Event -EventName 'Trigger' -Result 'Disconnected' -LatencyMs $tr.LatencyMs -DurationMs $tr.ElapsedMs -Detail $tr.Detail
                    Handle-Disconnect -Reason ('触发读取期间连接断开：' + $tr.DisconnectError)
                } else {
                    # 发送前/发送时即发现连接已断：属于连接层，不算一次触发
                    Add-Event -EventName 'LinkLostBeforeTrigger' -Result 'Lost' -Detail $tr.Detail
                    Handle-Disconnect -Reason ('发送触发前连接已断开：' + $tr.DisconnectError)
                }
                $nextTriggerUtc = [DateTime]::UtcNow.AddMilliseconds([Math]::Max(50, $IntervalMs))
                continue
            }
            $s['TriggerTotal']++
            if ($tr.Result -eq 'Code') {
                $s['TriggerCode']++
                [void]$s['CodeLatencies'].Add([double]$tr.LatencyMs)
                $errInRound = 0
                for ($li = 0; $li -lt $tr.Lines.Count; $li++) {
                    $ln = [string]$tr.Lines[$li]
                    if ($li -eq ($tr.Lines.Count - 1) -and $ln -eq $tr.CodeLine) { continue }
                    if (Test-ErrorText -Line $ln) {
                        $errInRound++
                        if ($s['ErrorSamples'].ContainsKey($ln)) { $s['ErrorSamples'][$ln]++ } else { $s['ErrorSamples'][$ln] = 1 }
                    }
                }
                if ($errInRound -gt 0) { $s['TriggerCodeAfterError']++ }
                if (-not $s['CodeSampleSet'].ContainsKey($tr.CodeLine)) {
                    $s['CodeSampleSet'][$tr.CodeLine] = 1
                    if ($s['CodeSamples'].Count -lt 20) { [void]$s['CodeSamples'].Add($tr.CodeLine) }
                }
                Add-Event -EventName 'Trigger' -Result 'Code' -LatencyMs $tr.LatencyMs -DurationMs $tr.ElapsedMs -Detail $tr.Detail
            } elseif ($tr.Result -eq 'ErrorText') {
                $s['TriggerErrorText']++
                [void]$s['ErrorLatencies'].Add([double]$tr.LatencyMs)
                for ($li = 0; $li -lt $tr.Lines.Count; $li++) {
                    $ln = [string]$tr.Lines[$li]
                    if (Test-ErrorText -Line $ln) {
                        if ($s['ErrorSamples'].ContainsKey($ln)) { $s['ErrorSamples'][$ln]++ } else { $s['ErrorSamples'][$ln] = 1 }
                    }
                }
                Add-Event -EventName 'Trigger' -Result 'ErrorText' -LatencyMs $tr.LatencyMs -DurationMs $tr.ElapsedMs -Detail $tr.Detail
            } elseif ($tr.Result -eq 'Timeout') {
                $s['TriggerTimeout']++
                Add-Event -EventName 'Trigger' -Result 'Timeout' -DurationMs $tr.ElapsedMs -Detail $tr.Detail
            } else {
                Add-Event -EventName 'Trigger' -Result ([string]$tr.Result) -DurationMs $tr.ElapsedMs -Detail $tr.Detail
            }
            $nextTriggerUtc = [DateTime]::UtcNow.AddMilliseconds([Math]::Max(50, $IntervalMs))
            continue
        }

        # ---------- 等待下一轮触发：小睡（循环顶部每 100ms 会检查断线/空闲数据） ----------
        $waitMs = [int][Math]::Min(100, [Math]::Max(1, ($nextTriggerUtc - $now).TotalMilliseconds))
        Start-Sleep -Milliseconds $waitMs
    }

    # ---------- 长测正常结束：结算末段在线时长，主动关闭连接（不算断线） ----------
    $s['LongEndUtc'] = [DateTime]::UtcNow
    if ($script:LinkUp) {
        $onlineMs = ([DateTime]::UtcNow - $script:LinkUpAt).TotalMilliseconds
        if ($onlineMs -lt 0) { $onlineMs = 0 }
        $s['OnlineTotalMs'] += $onlineMs
        if ($onlineMs -gt $s['MaxOnlineMs']) { $s['MaxOnlineMs'] = $onlineMs }
    }
    $script:LinkUp = $false
    $script:LinkUpAt = [DateTime]::MinValue
    try { if ($null -ne $script:Stream) { $script:Stream.Close() } } catch { }
    try { if ($null -ne $script:Tcp) { $script:Tcp.Close() } } catch { }
    $script:Stream = $null
    $script:Tcp = $null
    $script:RxBuf = ''
    $script:PendingLines.Clear()
    $longSec = ($s['LongEndUtc'] - $s['LongStartUtc']).TotalSeconds
    Write-Log -Level 'INFO' -Message ('阶段二结束：长测历时 ' + [Math]::Round($longSec, 1) + 's，在线合计 ' + [Math]::Round(($s['OnlineTotalMs'] / 1000.0), 1) + 's，意外断线 ' + $s['LostCount'] + ' 次')
}

# ============================================================================
# 主流程
# ============================================================================
$script:StartLocalText = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
Assert-Parameters

try { $Host.UI.RawUI.WindowTitle = '扫码枪连接稳定性测试中...' } catch { }

$proceed = Invoke-Precheck
if (-not $proceed) { exit 1 }

# 输出目录：默认在脚本同目录下建 ScannerStability_yyyyMMdd_HHmmss
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path -Path $PSScriptRoot -ChildPath ('ScannerStability_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
}
try {
    if (-not (Test-Path -LiteralPath $OutDir)) { [void](New-Item -ItemType Directory -Path $OutDir -Force) }
    $OutDir = (Resolve-Path -LiteralPath $OutDir).Path
} catch {
    Write-Host ('[错误] 无法创建输出目录 ' + $OutDir + '：' + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
$script:OutDir      = $OutDir
$script:LogFile     = Join-Path $OutDir 'scanner_stability.log'
$script:CsvFile     = Join-Path $OutDir 'scanner_stability.csv'
$script:SummaryFile = Join-Path $OutDir 'scanner_stability.summary.txt'

# 初始化文件：每次运行全新写入（同一 OutDir 重跑会覆盖旧结果，日志里会注明）
$bannerLines = @(
    '============================================================',
    ' Test-ScannerStability.ps1 扫码枪连接稳定性测试日志',
    '============================================================',
    ('开始时间   : ' + $script:StartLocalText),
    ('测试对象   : ' + $ScannerIp + ':' + $Port),
    ('计划时长   : ' + $DurationMinutes + ' 分钟'),
    ('阶段一探测 : ' + $(if ($SkipProbe -or $ProbeCount -le 0) { '跳过' } else { $ProbeCount.ToString() + ' 次（保持 ' + $ProbeHoldMs + 'ms，间隔 ' + $ProbeSpacingMs + 'ms）' })),
    ('触发设置   : ' + $(if ($NoTrigger) { '关闭（-NoTrigger，仅监测连接层）' } else { '指令 ' + $TriggerCommand + '，间隔 ' + $IntervalMs + 'ms，应答超时 ' + $ResponseTimeoutMs + 'ms，错误宽限 ' + $ErrorGraceMs + 'ms' })),
    ('超时设置   : 建连超时 ' + $ConnectTimeoutMs + 'ms，断线重连延时 ' + $ReconnectDelayMs + 'ms'),
    ('错误文本规则: ' + $ErrorTextPattern),
    ('预检       : ' + $(if ($script:PrecheckRisk) { '存在风险 - ' + ($script:PrecheckNotes -join '；') + $(if ($Yes) { '（-Yes 强制继续）' } else { '（用户确认继续）' }) } else { '未检测到上位机进程/已有连接' })),
    '提示       : 触发模式下请确保读码器视野内有测试码；无码时返回 ERROR 属正常，只反映读码层而非连接层。',
    '------------------------------------------------------------'
)
try {
    [System.IO.File]::WriteAllText($script:LogFile, (($bannerLines -join "`r`n") + "`r`n"), $script:Utf8Bom)
    [System.IO.File]::WriteAllText($script:CsvFile, "Time,ElapsedSeconds,Event,Result,LatencyMs,DurationMs,Detail`r`n", $script:Utf8Bom)
    if (Test-Path -LiteralPath $script:SummaryFile) { Remove-Item -LiteralPath $script:SummaryFile -Force -ErrorAction SilentlyContinue }
} catch {
    Write-Host ('[错误] 无法写入输出文件（目录 ' + $OutDir + '）：' + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
Write-Host ('[输出目录] ' + $OutDir) -ForegroundColor Cyan
Write-Host ''

$runSucceeded = $false
try {
    Invoke-ConnectionProbe
    Invoke-LongRun
    $runSucceeded = $true
} catch [System.Management.Automation.PipelineStoppedException] {
    # 控制台按 Ctrl+C：管道被停止，仍需在 finally 中落盘已收集的数据
    $script:Interrupted = $true
} catch {
    $script:Interrupted = $true
    $script:FatalError = $_.Exception.Message
    try { Write-Log -Level 'ERROR' -Message ('运行时未处理异常：' + $script:FatalError) } catch { }
} finally {
    if ($null -ne $script:Stats['LongStartUtc'] -and $null -eq $script:Stats['LongEndUtc']) {
        $script:Stats['LongEndUtc'] = [DateTime]::UtcNow
        $script:Interrupted = $true
    }
    if ($script:LinkUp) {
        $onlineMs = ([DateTime]::UtcNow - $script:LinkUpAt).TotalMilliseconds
        if ($onlineMs -lt 0) { $onlineMs = 0 }
        $script:Stats['OnlineTotalMs'] += $onlineMs
        if ($onlineMs -gt $script:Stats['MaxOnlineMs']) { $script:Stats['MaxOnlineMs'] = $onlineMs }
        $script:LinkUp = $false
    }
    try { if ($null -ne $script:Stream) { $script:Stream.Close() } } catch { }
    try { if ($null -ne $script:Tcp) { $script:Tcp.Close() } } catch { }
    $script:Stream = $null
    $script:Tcp = $null
    # 写报告：文件先落盘，再打印控制台；Ctrl+C 时控制台输出可能中断，但文件已生成
    try { Write-StabilityReport } catch { }
    if ($runSucceeded) { exit 0 } else { exit 1 }
}

# ==== 文件结束 ====
