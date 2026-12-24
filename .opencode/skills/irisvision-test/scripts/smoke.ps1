# IrisVision 自动化测试 - 进程级冒烟层
# 启动真实 exe，验证：
#   ① 进程存活 >= 8 秒 + 当日日志含"从站建站/上电初始化"关键字；
#   ② 主窗体自绘标题栏可用（V2.18.64）：无系统标题栏（WS_CAPTION 未置位）、
#      启动即铺满工作区（不盖任务栏）、点自绘【最大化】钮能变窗口化、
#      再点能回到工作区（双向可用）；
# 关闭后再启动第二轮，防"首次能跑、二次启动崩"。退出码：0=通过，1=失败。
# 注：现场设备（相机/扫码枪）不在线只产生 WARN 日志，不影响判定。
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

# 主窗体窗口样式/自绘标题栏检测（V2.18.64）。
# 【为什么放进程冒烟】MainForm 构造会启动 PLC/相机/扫码枪服务，不适合在 UiProbe 里
# 直接 new；这里对真实运行的主窗体做地面真相断言，等价于用户看到/点到的东西。
if (-not ("SmokeWin32" -as [type])) {
    Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class SmokeWin32 {
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
  [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
  [DllImport("user32.dll", EntryPoint = "EnumChildWindows")] public static extern bool EnumChildWindows(IntPtr hWnd, EnumProc proc, IntPtr lParam);
  public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
  public struct RECT { public int Left, Top, Right, Bottom; }
  public struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
  public static List<IntPtr> Children(IntPtr parent) {
      var list = new List<IntPtr>();
      EnumChildWindows(parent, delegate(IntPtr h, IntPtr l) { list.Add(h); return true; }, IntPtr.Zero);
      return list;
  }
}
"@
}

# 等主窗口真正显示并完成首屏布局；返回 $true/$false。
# 【V2.18.67 加固·血泪】原先"启动后固定 Sleep 8 秒 → 直接取 MainWindowHandle 判铺满"，
# 在慢机/首次启动 JIT 时 8 秒还不够：实测抓到 win=(0,0)-(0,0)（句柄已建、Bounds 未算）与
# win=(804,332)-(1014,359)（窗口刚创建、主窗体还没铺满）两个中间态，冒烟误报产品 bug。
# 现在改为轮询"窗口已经铺满工作区"（留 2px 容差），最多等 20 秒：
#   · 只等"宽高>200"不够——OnShown 是"先摆窗口化尺寸、再最大化"，中间态 (1400×864)
#     宽高都过 200，会提前放行、接着 ③ 判铺满失败（假红）；
#   · 进程中途退出立刻返回 false（真正的启动崩溃仍能快速失败）；
#   · 超时返回 false，由调用方打印最后矩形，真 bug 不掩盖。
function Wait-MainWindowReady([System.Diagnostics.Process]$proc, [int]$round) {
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline) {
        $proc.Refresh()
        if ($proc.HasExited) {
            Write-Host ("[SMOKE-FAIL] 第 {0} 轮等待窗口期间进程退出 ExitCode={1}" -f $round, $proc.ExitCode)
            return $false
        }
        $h = $proc.MainWindowHandle
        if ($h -ne [IntPtr]::Zero) {
            $wr = New-Object SmokeWin32+RECT
            [SmokeWin32]::GetWindowRect($h, [ref]$wr) | Out-Null
            # 取该窗口所在显示器的工作区（任务栏之外），与 ③ 的判据完全一致
            $mon = [SmokeWin32]::MonitorFromWindow($h, 2) # MONITOR_DEFAULTTONEAREST
            $mi = New-Object SmokeWin32+MONITORINFO
            $mi.cbSize = [System.Runtime.InteropServices.Marshal]::SizeOf($mi)
            [SmokeWin32]::GetMonitorInfo($mon, [ref]$mi) | Out-Null
            $w = $mi.rcWork
            if (([Math]::Abs($wr.Left - $w.Left) -le 2) -and ([Math]::Abs($wr.Top - $w.Top) -le 2) -and
                ([Math]::Abs($wr.Right - $w.Right) -le 2) -and ([Math]::Abs($wr.Bottom - $w.Bottom) -le 2)) {
                return $true
            }
        }
        Start-Sleep -Milliseconds 250
    }
    return $false
}

# 校验主窗体自绘标题栏的"全屏/还原"行为；返回 $true/$false。
# 失败时只打日志、由调用方决定是否中止本轮。
function Test-MainWindowTitleBar([System.Diagnostics.Process]$proc, [int]$round) {
    if (-not (Wait-MainWindowReady $proc $round)) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮主窗口 20 秒内未显示或未铺满工作区（窗体未显示/启动卡住/最大化失效）" -f $round)
        return $false
    }
    $proc.Refresh()
    $h = $proc.MainWindowHandle
    if ($h -eq [IntPtr]::Zero) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮拿不到主窗口句柄（窗体未显示）" -f $round)
        return $false
    }

    # ① 系统标题栏必须已删（V2.18.64：改用自绘标题栏）。
    #    WS_CAPTION = WS_BORDER(0x00800000) | WS_DLGFRAME(0x00400000)；
    #    有系统标题栏时两位必有值，无边框窗体为 0。
    $style = [SmokeWin32]::GetWindowLong($h, -16)
    if (($style -band 0x00C00000) -ne 0) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮主窗体仍带系统标题栏（WS_CAPTION 置位，style=0x{1:X8}）" -f $round, $style)
        return $false
    }
    Write-Host "  主窗体已无系统标题栏（自绘标题栏生效）"

    # ② 工作区（主窗体所在显示器）
    $mon = [SmokeWin32]::MonitorFromWindow($h, 2) # MONITOR_DEFAULTTONEAREST
    $mi = New-Object SmokeWin32+MONITORINFO
    $mi.cbSize = [System.Runtime.InteropServices.Marshal]::SizeOf($mi)
    [SmokeWin32]::GetMonitorInfo($mon, [ref]$mi) | Out-Null
    $work = $mi.rcWork
    $workW = $work.Right - $work.Left
    $workH = $work.Bottom - $work.Top

    # ③ 启动即铺满工作区（自绘"全屏" = Bounds=工作区；无边框下应精确相等，留 2px 容差）。
    $wr = New-Object SmokeWin32+RECT
    [SmokeWin32]::GetWindowRect($h, [ref]$wr) | Out-Null
    $ok = ([Math]::Abs($wr.Left - $work.Left) -le 2) -and ([Math]::Abs($wr.Top - $work.Top) -le 2) -and
          ([Math]::Abs($wr.Right - $work.Right) -le 2) -and ([Math]::Abs($wr.Bottom - $work.Bottom) -le 2)
    if (-not $ok) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮启动后未铺满工作区：win=({1},{2})-({3},{4}) work=({5},{6})-({7},{8})" -f `
            $round, $wr.Left, $wr.Top, $wr.Right, $wr.Bottom, $work.Left, $work.Top, $work.Right, $work.Bottom)
        return $false
    }
    Write-Host ("  启动即铺满工作区（{0}×{1}，保留任务栏）" -f $workW, $workH)

    # ④ 点自绘【最大化】钮 → 必须变窗口化且明显更小（按钮双向可用的前半程）。
    #    自绘按钮不是独立 HWND，只能把鼠标消息发给标题栏控件句柄（高度 44（V2.18.65 起）的那个子窗口）。
    if (-not (Invoke-TitleBarClick $h ($workW - 60) 20)) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮找不到自绘标题栏句柄（KxTitleBar 未创建？）" -f $round)
        return $false
    }
    $restored = $false
    $rr = New-Object SmokeWin32+RECT
    $deadline = (Get-Date).AddMilliseconds(2000)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 100
        [SmokeWin32]::GetWindowRect($h, [ref]$rr) | Out-Null
        if ((($rr.Right - $rr.Left) -lt ($workW - 20)) -or (($rr.Bottom - $rr.Top) -lt ($workH - 20))) { $restored = $true; break }
    }
    if (-not $restored) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮点自绘【最大化】钮后窗口没有变窗口化" -f $round)
        return $false
    }
    $rrw = $rr.Right - $rr.Left
    $rrh = $rr.Bottom - $rr.Top
    if ($rrw -lt 600 -or $rrh -lt 400) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮窗口化尺寸过小（{1}×{2}），疑似还原尺寸算错" -f $round, $rrw, $rrh)
        return $false
    }
    Write-Host ("  点【最大化】钮回到窗口化 {0}×{1}（工作区 {2}×{3}）" -f $rrw, $rrh, $workW, $workH)

    # ⑤ 再点一次 → 回到铺满工作区（后半程）。
    if (-not (Invoke-TitleBarClick $h ($rrw - 60) 20)) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮窗口化后找不到标题栏句柄" -f $round)
        return $false
    }
    $maxed = $false
    $mr = New-Object SmokeWin32+RECT
    $deadline = (Get-Date).AddMilliseconds(2000)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 100
        [SmokeWin32]::GetWindowRect($h, [ref]$mr) | Out-Null
        if ((($mr.Right - $mr.Left) -ge ($workW - 2)) -and (($mr.Bottom - $mr.Top) -ge ($workH - 2))) { $maxed = $true; break }
    }
    if (-not $maxed) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮再点【最大化】没有回到铺满工作区" -f $round)
        return $false
    }
    Write-Host "  再点【最大化】回到铺满工作区（按钮双向可用）"
    return $true
}

# 找到主窗体的自绘标题栏控件句柄（高度 = BarHeight(44)、宽度 = 窗体宽），
# 并在其客户区内模拟一次左键单击。返回 $false = 没找到句柄（调用方按失败处理）。
function Invoke-TitleBarClick([IntPtr]$mainHwnd, [int]$x, [int]$y) {
    $mr = New-Object SmokeWin32+RECT
    [SmokeWin32]::GetWindowRect($mainHwnd, [ref]$mr) | Out-Null
    $wide = $mr.Right - $mr.Left

    $bar = [IntPtr]::Zero
    foreach ($c in [SmokeWin32]::Children($mainHwnd)) {
        $cr = New-Object SmokeWin32+RECT
        [SmokeWin32]::GetWindowRect($c, [ref]$cr) | Out-Null
        if (($cr.Bottom - $cr.Top) -eq 44 -and ($cr.Right - $cr.Left) -eq $wide) { $bar = $c; break }
    }
    if ($bar -eq [IntPtr]::Zero) { return $false }

    $lp = [IntPtr](($y -shl 16) -bor $x)
    [SmokeWin32]::PostMessage($bar, 0x0201, [IntPtr]1, $lp) | Out-Null   # WM_LBUTTONDOWN
    Start-Sleep -Milliseconds 120
    [SmokeWin32]::PostMessage($bar, 0x0202, [IntPtr]0, $lp) | Out-Null   # WM_LBUTTONUP
    return $true
}

# 仓库根 = 本脚本目录向上四级（scripts -> irisvision-test -> skills -> .opencode -> 仓库根）
$repoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$exe = Join-Path $repoRoot "IrisVision\bin\Debug\IrisVision.exe"
if (-not (Test-Path -LiteralPath $exe)) { Write-Host "[SMOKE-FAIL] 未找到 $exe（先跑 build.ps1）"; exit 1 }
$binDir = Split-Path -Parent $exe

function Invoke-SmokeRound([int]$round) {
    Write-Host ("--- 冒烟第 {0} 轮 ---" -f $round)
    # 【V2.18.35 加固】启动前等残留实例退净：前序 UI 探针/上一轮冒烟刚结束的几百毫秒内，
    # 旧进程可能还占着单实例 Mutex（"IrisVision_SingleInstance"），新进程会弹"程序已在运行"
    # 或被判定重复启动而提前退出（表现为"进程提前退出 ExitCode=0"，2026-12-05 实跑遇到一次）。
    # 测试机上不该有真实生产实例在跑，等退净仍存在就强制结束（仅测试脚本行为，不影响产品代码）。
    $left = @(Get-Process -Name IrisVision -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) {
        Write-Host ("  [WAIT] 发现残留 IrisVision 进程 {0} 个，等待退出（最多 15s）" -f $left.Count)
        $deadline = (Get-Date).AddSeconds(15)
        while ((Get-Date) -lt $deadline -and @(Get-Process -Name IrisVision -ErrorAction SilentlyContinue).Count -gt 0) {
            Start-Sleep -Milliseconds 300
        }
        $left = @(Get-Process -Name IrisVision -ErrorAction SilentlyContinue)
        if ($left.Count -gt 0) {
            foreach ($q in $left) { try { $q.Kill() } catch { } }
            Start-Sleep -Seconds 1
            Write-Host "  [WAIT] 残留进程已强制结束（测试环境）"
        }
    }
    # V3.0.15：记录本次启动前的当日日志行数——启动后只核对"本次启动新增的日志"，
    # 避免读到同一文件里历史启动留下的旧行（如旧版 32 位 exe 的"无法加载授权组件"）。
    $preLog = Get-ChildItem (Join-Path $binDir "Logs\运行日志_*.log") -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $preLogPath = if ($preLog) { $preLog.FullName } else { "" }
    $preLogLines = if ($preLog) { ([IO.File]::ReadAllLines($preLog.FullName, [Text.Encoding]::UTF8)).Count } else { 0 }
    # 工作目录设为 bin\Debug：程序按相对路径读写 Config/Logs
    $p = Start-Process -FilePath $exe -WorkingDirectory $binDir -PassThru
    Start-Sleep -Seconds 8   # 给足建站/协调器磨合期时间
    if ($p.HasExited) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮进程提前退出 ExitCode={1}" -f $round, $p.ExitCode)
        # 提前退出时把当日日志尾部打出来，帮助区分"单实例/配置/启动崩溃"（日志为空=初始化前就退了）
        $logNow = Get-ChildItem (Join-Path $binDir "Logs\运行日志_*.log") -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($logNow) {
            Write-Host ("  最近日志尾部（{0}）：" -f $logNow.Name)
            [IO.File]::ReadAllLines($logNow.FullName, [Text.Encoding]::UTF8) |
                Select-Object -Last 15 | ForEach-Object { Write-Host ("    " + $_) }
        }
        return $false
    }
    Write-Host ("  进程存活 (PID={0})" -f $p.Id)

    # V2.18.64：主窗体自绘标题栏的【最大化/还原】必须真的能用
    # （无系统标题栏 → 启动铺满工作区 → 点最大化钮变窗口化 → 再点回工作区）。
    if (-not (Test-MainWindowTitleBar $p $round)) {
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        return $false
    }

    # 找当日最新日志，检查建站与上电初始化关键字（UTF-8 读取）
    $logFile = Get-ChildItem (Join-Path $binDir "Logs\运行日志_*.log") -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $logFile) { Write-Host "[SMOKE-FAIL] 未找到当日运行日志"; Stop-Process -Id $p.Id -Force; return $false }
    $lines = [IO.File]::ReadAllLines($logFile.FullName, [Text.Encoding]::UTF8)
    $tail = ($lines | Select-Object -Last 40) -join "`n"
    # V3.0.15：授权原生核必须真正加载成功（防 32 位 exe / 漏拷 KxSecurityNative.dll 回归）。
    # 只取本次启动新增的日志行判断，避免误读历史启动留下的旧失败记录。
    if ($logFile.FullName -eq $preLogPath -and $lines.Length -ge $preLogLines) {
        $newLines = @($lines | Select-Object -Skip $preLogLines)
    } else {
        $newLines = @($lines)
    }
    $newText = ($newLines -join "`n")
    if ($newText.Contains("无法加载授权组件")) {
        Write-Host "[SMOKE-FAIL] 授权原生核未加载（本次启动日志出现'无法加载授权组件'）：检查 KxSecurityNative.dll 是否在 exe 同目录、以及 exe 是否 64 位进程（Prefer32Bit=false）"
        Stop-Process -Id $p.Id -Force
        return $false
    }
    if ($newText.Contains("[授权] 初始化：产品=IrisVision")) {
        Write-Host "  日志命中: 授权原生核已加载（[授权] 初始化：产品=IrisVision）"
    }
    else {
        Write-Host "[SMOKE-FAIL] 本次启动日志缺少'[授权] 初始化：产品=IrisVision'（授权原生核可能未加载成功）"
        Stop-Process -Id $p.Id -Force
        return $false
    }
    foreach ($kw in @("PLC 从站监听已启动", "上电初始化")) {
        if ($tail.Contains($kw)) { Write-Host ("  日志命中: " + $kw) }
        else { Write-Host ("[SMOKE-FAIL] 最新日志缺少关键字: " + $kw); Stop-Process -Id $p.Id -Force; return $false }
    }

    # V2.18.44：确认启动走的是"先摆窗口化尺寸、再最大化"的新逻辑
    # （日志里有还原尺寸，现场排查"点还原没反应"时也能直接看到它是不是等于工作区）。
    if (-not $tail.Contains("主窗体已最大化")) {
        Write-Host "[SMOKE-FAIL] 最新日志缺少'主窗体已最大化'（检查 MainForm.OnShown 是否被改回 FillWorkingArea）"
        Stop-Process -Id $p.Id -Force
        return $false
    }
    Write-Host "  日志命中: 主窗体已最大化"

    # V2.18.0：S7-300 中转服务启动后必须留下"已启动/未启用"痕迹（二者之一即可）——
    # 防"服务被漏接线/漏 Start()"这类静默失效（现场表现为 MES 永远读不到 SN 却无任何报错）。
    if ($tail.Contains("S7-300 中转已启动") -or $tail.Contains("S7-300 中转未启用")) {
        Write-Host "  日志命中: S7-300 中转已启动/未启用"
    }
    else {
        Write-Host "[SMOKE-FAIL] 最新日志缺少 S7 中转启动痕迹（检查 MainForm.BuildServices 是否漏调 _s7Relay.Start()）"
        Stop-Process -Id $p.Id -Force
        return $false
    }

    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2   # 留时间释放端口/文件句柄
    Write-Host ("[SMOKE-ROUND{0}-OK]" -f $round)
    return $true
}

Write-Host "=== [3/3] 进程级冒烟 ==="
if (-not (Invoke-SmokeRound 1)) { exit 1 }
if (-not (Invoke-SmokeRound 2)) { exit 1 }
Write-Host "[SMOKE-OK] 两轮冒烟全部通过"
exit 0
