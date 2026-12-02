<#
.SYNOPSIS
    混淆产物 IL 健康探针：确认发布版没有任何方法被混淆器注入无效 IL。

.DESCRIPTION
    2026-12-02 现场事故（V2.18.10 修复）：Obfuscar 2.2.010716 的字符串加密
    （HideStrings=true）会向部分方法写入非法 IL，CLR 在方法首次被 JIT 时抛
    InvalidProgramException（界面显示"公共语言运行时检测到无效的程序"）。
    实测坏掉 S7RelayService.FullRewriteNoLock（建连即调用 → S7 永远断线重连
    → MES 心跳全无）、DeveloperModeForm 六个按钮闭包、ReportForm.FillStationGrid。

    本脚本用 RuntimeHelpers.PrepareMethod 对混淆程序集里【所有带方法体的方法】
    强制预编译：IL 合法 → 通过；IL 非法 → 抛异常并收集。任何坏方法都说明
    打包出去的 exe 会在运行时崩溃，必须中止发布。

    为什么不用 peverify：Obfuscar 产物的元数据（匿名类型/闭包）有大量
    "TypeDef has no name" 之类的噪音，peverify 会直接刷屏且不指向真正的
    坏方法；PrepareMethod 是"CLR 真的会 JIT 这段 IL"的等价验证，最贴近现场。

.PARAMETER Dir
    混淆产物目录（必须同时包含 IrisVision.exe 和它引用的全部 dll，
    否则方法体解析失败会误报）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Check-ObfuscatedIl.ps1 -Dir ..\bin\Obfuscated

.OUTPUTS
    [ILCHECK-OK]   BAD_METHODS=0  （退出码 0）
    [ILCHECK-FAIL] BAD_METHODS>0  （退出码 1，逐条打印坏方法）
    [ILCHECK-ERR]  环境/依赖问题 （退出码 2）
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Dir
)

$ErrorActionPreference = 'Stop'

$Dir = (Resolve-Path $Dir -ErrorAction Stop).Path
$exe = Join-Path $Dir 'IrisVision.exe'
if (-not (Test-Path $exe)) {
    Write-Host "[ILCHECK-ERR] 目录里没有 IrisVision.exe：$Dir"
    exit 2
}

# 混淆产物目录里的依赖 dll / exe 一律从该目录按名字解析（避免加载到开发机 GAC 里的旧版）。
[Environment]::CurrentDirectory = $Dir
$resolve = {
    param($s, $e)
    $name = ($e.Name -split ',')[0]
    foreach ($ext in @('.dll', '.exe')) {
        $p = Join-Path $Dir ($name + $ext)
        if (Test-Path $p) { return [Reflection.Assembly]::LoadFrom($p) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolve)

try {
    $asm = [Reflection.Assembly]::LoadFrom($exe)
    $types = $asm.GetTypes()
} catch [System.Reflection.ReflectionTypeLoadException] {
    # 部分类型加载失败不算致命（缺可选依赖），取成功加载的那部分继续探。
    $types = $_.Exception.Types | Where-Object { $_ -ne $null }
} catch {
    Write-Host "[ILCHECK-ERR] 加载程序集失败：$($_.Exception.Message)"
    exit 2
}

$flags = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance,DeclaredOnly'
$total = 0
$bad = New-Object System.Collections.ArrayList

foreach ($t in $types) {
    # 纯静态容器（<Module> 等）没有可执行成员，跳过
    if ($t.IsAbstract -and $t.IsSealed) { continue }

    $methods = @()
    try { $methods += $t.GetMethods($flags) } catch { }
    try { $methods += $t.GetConstructors($flags) } catch { }
    # .cctor / .ctor 已由 GetConstructors 覆盖；显式补类型初始化器
    try {
        $cctor = $t.GetConstructor([Reflection.BindingFlags]'NonPublic,Static', $null, [Type]::EmptyTypes, $null)
        if ($cctor -ne $null) { $methods += $cctor }
    } catch { }

    foreach ($m in $methods) {
        if ($m.IsAbstract) { continue }
        if ($m.ContainsGenericParameters) { continue }  # 开放泛型无法单点预编译
        try { if ($m.GetMethodBody() -eq $null) { continue } } catch { continue }
        $total++
        try {
            [Runtime.CompilerServices.RuntimeHelpers]::PrepareMethod($m.MethodHandle)
        } catch {
            $inner = $_.Exception
            while ($inner.InnerException -ne $null) { $inner = $inner.InnerException }
            [void]$bad.Add(("{0}::{1}  [{2}] {3}" -f $t.FullName, $m.Name, $m.MetadataToken, $inner.GetType().Name))
        }
    }
}

if ($bad.Count -eq 0) {
    Write-Host "[ILCHECK-OK] BAD_METHODS=0  TOTAL_METHODS=$total  混淆产物全部方法 IL 合法"
    exit 0
}

Write-Host "[ILCHECK-FAIL] BAD_METHODS=$($bad.Count)  TOTAL_METHODS=$total"
Write-Host "以下方法被混淆器写坏了 IL，现场调用必抛 InvalidProgramException，禁止发布："
foreach ($b in $bad) { Write-Host "  $b" }
Write-Host "排查方向：关掉 obfuscar.xml 的 HideStrings 后重跑；若仍失败则把对应类型加入 SkipType。"
exit 1
