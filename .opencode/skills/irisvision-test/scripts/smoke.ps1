# IrisVision 自动化测试 - 进程级冒烟层
# 启动真实 exe，验证：进程存活 >= 8 秒 + 当日日志含"从站建站/上电初始化"关键字；
# 关闭后再启动第二轮，防"首次能跑、二次启动崩"。退出码：0=通过，1=失败。
# 注：现场设备（相机/扫码枪）不在线只产生 WARN 日志，不影响判定。
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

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
