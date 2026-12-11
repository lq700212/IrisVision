# IrisVision 自动化测试 - 进程级冒烟层
# 启动真实 exe，验证：
#   ① 进程存活 >= 8 秒 + 当日日志含"从站建站/上电初始化"关键字；
#   ② 主窗体系统标题栏【最大化/还原】已开放（V2.18.44）：WS_MAXIMIZEBOX 置位、
#      启动即最大化、最大化铺满工作区（不盖任务栏）、能还原成明显更小的窗口、能再最大化；
# 关闭后再启动第二轮，防"首次能跑、二次启动崩"。退出码：0=通过，1=失败。
# 注：现场设备（相机/扫码枪）不在线只产生 WARN 日志，不影响判定。
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

# 主窗体窗口样式/最大化状态检测（V2.18.44）。
# 【为什么放进程冒烟】MainForm 构造会启动 PLC/相机/扫码枪服务，不适合在 UiProbe 里
# 直接 new；这里对真实运行的主窗体做地面真相断言，等价于用户看到/点到的东西。
if (-not ("SmokeWin32" -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public class SmokeWin32 {
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
  [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
  [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
  public struct RECT { public int Left, Top, Right, Bottom; }
  public struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
}
"@
}

# 校验主窗体"最大化/还原"按钮开放且行为正确；返回 $true/$false。
# 失败时只打日志、由调用方决定是否中止本轮。
function Test-MainWindowMaximize([System.Diagnostics.Process]$proc, [int]$round) {
    $proc.Refresh()
    $h = $proc.MainWindowHandle
    if ($h -eq [IntPtr]::Zero) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮拿不到主窗口句柄（窗体未显示）" -f $round)
        return $false
    }

    # ① 系统标题栏【最大化】按钮必须可用（WS_MAXIMIZEBOX=0x00010000 置位）。
    #    变灰按钮=这个样式位没置位（旧版 MaximizeBox=false 的历史行为）。
    $style = [SmokeWin32]::GetWindowLong($h, -16)
    if (($style -band 0x00010000) -eq 0) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮主窗体【最大化】按钮仍禁用（WS_MAXIMIZEBOX 未置位，style=0x{1:X8}）" -f $round, $style)
        return $false
    }
    Write-Host "  主窗体【最大化】按钮可用（WS_MAXIMIZEBOX 已置位）"

    # ② 启动即最大化（与旧版"铺满工作区"的现场观感一致）。
    if (-not [SmokeWin32]::IsZoomed($h)) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮主窗体启动后不是最大化状态" -f $round)
        return $false
    }
    Write-Host "  主窗体启动即最大化（IsZoomed=1）"

    # ③ 最大化必须铺满工作区且不盖任务栏：
    #    最大化窗口的 GetWindowRect 会比工作区向外扩最多 8px（隐藏的系统边框），
    #    所以判据是"完整覆盖工作区，且每边外扩 ≤12px"，避免把正常外扩误判成盖任务栏。
    $mon = [SmokeWin32]::MonitorFromWindow($h, 2) # MONITOR_DEFAULTTONEAREST
    $mi = New-Object SmokeWin32+MONITORINFO
    $mi.cbSize = [System.Runtime.InteropServices.Marshal]::SizeOf($mi)
    [SmokeWin32]::GetMonitorInfo($mon, [ref]$mi) | Out-Null
    $work = $mi.rcWork
    $wr = New-Object SmokeWin32+RECT
    [SmokeWin32]::GetWindowRect($h, [ref]$wr) | Out-Null
    $coverOk = ($wr.Left -le $work.Left) -and ($wr.Top -le $work.Top) -and
               ($wr.Right -ge $work.Right) -and ($wr.Bottom -ge $work.Bottom)
    $bleedOk = (($work.Left - $wr.Left) -le 12) -and (($work.Top - $wr.Top) -le 12) -and
               (($wr.Right - $work.Right) -le 12) -and (($wr.Bottom - $work.Bottom) -le 12)
    if (-not ($coverOk -and $bleedOk)) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮最大化未正确铺满工作区：win=({1},{2})-({3},{4}) work=({5},{6})-({7},{8})" -f `
            $round, $wr.Left, $wr.Top, $wr.Right, $wr.Bottom, $work.Left, $work.Top, $work.Right, $work.Bottom)
        return $false
    }
    Write-Host ("  最大化铺满工作区（工作区 {0}×{1}，不盖任务栏）" -f ($work.Right - $work.Left), ($work.Bottom - $work.Top))

    # ④ 点【还原】必须回到明显更小的窗口（V2.18.44 的核心诉求：
    #    旧版 Normal Bounds=工作区，即使放开按钮点还原也没有视觉变化）。
    # 【V2.18.51 加固】固定等 700ms 不够稳：进程刚启动的忙期/系统动画偶发把
    # SC_RESTORE 吞掉（2026-12-11 第二轮冒烟实测一次假红：第一轮通过、第二轮
    # "点还原后仍是最大化"）。改为轮询状态真正切换，最多重发 3 次（约 4.5s）。
    [SmokeWin32]::SendMessage($h, 0x0112, [IntPtr]0xF120, [IntPtr]::Zero) | Out-Null  # WM_SYSCOMMAND / SC_RESTORE
    $restored = $false
    for ($try = 1; $try -le 3; $try++) {
        $deadline = (Get-Date).AddMilliseconds(1500)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 100
            if (-not [SmokeWin32]::IsZoomed($h)) { $restored = $true; break }
        }
        if ($restored) { break }
        [SmokeWin32]::SendMessage($h, 0x0112, [IntPtr]0xF120, [IntPtr]::Zero) | Out-Null
    }
    if (-not $restored) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮点【还原】后仍是最大化状态" -f $round)
        return $false
    }
    $rr = New-Object SmokeWin32+RECT
    [SmokeWin32]::GetWindowRect($h, [ref]$rr) | Out-Null
    $rw = $rr.Right - $rr.Left
    $rh = $rr.Bottom - $rr.Top
    if ($rw -ge ($work.Right - $work.Left) -or $rh -ge ($work.Bottom - $work.Top)) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮还原窗口没有明显变小（还原 {1}×{2}，工作区 {3}×{4}）" -f `
            $round, $rw, $rh, ($work.Right - $work.Left), ($work.Bottom - $work.Top))
        return $false
    }
    if ($rw -lt 600 -or $rh -lt 400) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮还原窗口过小（{1}×{2}），疑似还原尺寸算错" -f $round, $rw, $rh)
        return $false
    }
    Write-Host ("  点【还原】回到窗口化尺寸 {0}×{1}（工作区 {2}×{3}）" -f $rw, $rh, ($work.Right - $work.Left), ($work.Bottom - $work.Top))

    # ⑤ 再点【最大化】必须能回到最大化（按钮是双向的，不是一次性）。
    # 【V2.18.51 加固】同 ④：轮询 + 最多重发 3 次，消除忙期吞消息的偶发假红。
    $maxed = $false
    for ($try = 1; $try -le 3; $try++) {
        [SmokeWin32]::SendMessage($h, 0x0112, [IntPtr]0xF030, [IntPtr]::Zero) | Out-Null  # SC_MAXIMIZE
        $deadline = (Get-Date).AddMilliseconds(1500)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 100
            if ([SmokeWin32]::IsZoomed($h)) { $maxed = $true; break }
        }
        if ($maxed) { break }
    }
    if (-not $maxed) {
        Write-Host ("[SMOKE-FAIL] 第 {0} 轮还原后再点【最大化】失败" -f $round)
        return $false
    }
    Write-Host "  还原后再次最大化成功（按钮双向可用）"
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

    # V2.18.44：主窗体系统标题栏【最大化/还原】必须真的开放且能用
    # （按钮样式位 → 启动最大化 → 铺满工作区 → 还原变小 → 再最大化）。
    if (-not (Test-MainWindowMaximize $p $round)) {
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        return $false
    }

    # 找当日最新日志，检查建站与上电初始化关键字（UTF-8 读取）
    $logFile = Get-ChildItem (Join-Path $binDir "Logs\运行日志_*.log") -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $logFile) { Write-Host "[SMOKE-FAIL] 未找到当日运行日志"; Stop-Process -Id $p.Id -Force; return $false }
    $lines = [IO.File]::ReadAllLines($logFile.FullName, [Text.Encoding]::UTF8)
    $tail = ($lines | Select-Object -Last 40) -join "`n"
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
