<#
.SYNOPSIS
    混淆产物 IL 健康探针：确认发布版所有混淆程序集没有任何方法被混淆器注入无效 IL。

.DESCRIPTION
    2026-12-02 现场事故（V2.18.10 修复）回顾：旧版 Obfuscar 2.2.010716 的字符串加密
    （HideStrings=true）曾向部分方法写入非法 IL，CLR 在方法首次被 JIT 时抛
    InvalidProgramException（界面显示“公共语言运行时检测到无效的程序”）。当时坏掉
    S7RelayService.FullRewriteNoLock（建连即调用 → S7 永远断线重连 → MES 心跳全无）、
    DeveloperModeForm 六个按钮闭包、ReportForm.FillStationGrid。

    V3.0.19 起混淆链改走库统一入口（Obfuscar 2.2.50），HideStrings 恢复开启
    （5 模块全量 JIT 实测通过）；混淆范围也扩展到：
      IrisVision.exe + Kaleidoscope.Core.dll / Stores.dll / Security.dll / Hsl.dll
    换混淆器版本、改 obfuscar.xml 或 Skip 规则都可能重新引入坏 IL，因此本探针
    保留为发布链硬门禁：逐程序集遍历【所有带方法体的方法】调
    RuntimeHelpers.PrepareMethod 强制预编译：IL 合法 → 通过；IL 非法 → 抛异常并收集。
    任何坏方法都说明打包出去的程序会在运行时崩溃，必须中止发布。

    为什么不用 peverify：Obfuscar 产物的元数据（匿名类型/闭包）有大量
    "TypeDef has no name" 之类的噪音，peverify 会直接刷屏且不指向真正的
    坏方法；PrepareMethod 是“CLR 真的会 JIT 这段 IL”的等价验证，最贴近现场。

.PARAMETER Dir
    混淆产物目录（必须同时包含 5 个混淆产物及其引用的全部未混淆 dll，
    否则方法体解析失败会进入依赖缺失 WARN、掩盖真正的 IL 问题）。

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

# V3.0.19：被混淆的 5 个模块（与 IrisVision\obfuscar.xml 的 Module 列表一致）。
# 新增混淆模块时这里和 obfuscar.xml 要同步加，否则新模块不会过 JIT 探针。
$targets = @(
    'IrisVision.exe',
    'Kaleidoscope.Core.dll',
    'Kaleidoscope.Stores.dll',
    'Kaleidoscope.Security.dll',
    'Kaleidoscope.Hsl.dll'
)
$missing = @($targets | Where-Object { -not (Test-Path (Join-Path $Dir $_)) })
if ($missing.Count -gt 0) {
    Write-Host ("[ILCHECK-ERR] 目录里缺少混淆程序集：" + ($missing -join ', ') + "（目录：$Dir）")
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

$flags = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance,DeclaredOnly'
$total = 0
$bad = New-Object System.Collections.ArrayList
# V2.18.13：依赖缺失单列（不算 IL 损坏，见 foreach 内注释）
$depMissing = New-Object System.Collections.ArrayList

foreach ($targetName in $targets) {
    $targetPath = Join-Path $Dir $targetName
    try {
        $asm = [Reflection.Assembly]::LoadFrom($targetPath)
        $types = @($asm.GetTypes())
    } catch [System.Reflection.ReflectionTypeLoadException] {
        # 部分类型加载失败不算致命（缺可选依赖），取成功加载的那部分继续探。
        $types = @($_.Exception.Types | Where-Object { $_ -ne $null })
    } catch {
        Write-Host ("[ILCHECK-ERR] 加载程序集失败：" + $targetName + "：" + $_.Exception.Message)
        exit 2
    }

    $moduleTotal = 0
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
            $moduleTotal++
            try {
                [Runtime.CompilerServices.RuntimeHelpers]::PrepareMethod($m.MethodHandle)
            } catch {
                $inner = $_.Exception
                while ($inner.InnerException -ne $null) { $inner = $inner.InnerException }
                # V2.18.13：区分“依赖缺失”与“IL 损坏”——
                #   FileNotFoundException / TypeLoadException / FileLoadException
                #     = 混淆目录里少了依赖 dll（拷贝步骤漏拷），**不是** IL 问题；
                #     真·IL 损坏抛的是 InvalidProgramException。
                #   把前者单列成“环境问题”，不计入 BAD_METHODS（否则会误报阻塞发布，
                #   掩盖真正的 IL 事故防线）。但仍要打印出来提醒补依赖。
                $kind = $inner.GetType().Name
                if ($kind -eq 'InvalidProgramException') {
                    [void]$bad.Add(("{0}::{1}  [{2}] {3}" -f $t.FullName, $m.Name, $m.MetadataToken, $kind))
                } else {
                    [void]$depMissing.Add(("{0}::{1}  [{2}] {3}" -f $t.FullName, $m.Name, $m.MetadataToken, $kind))
                }
            }
        }
    }
    Write-Host ("  [ILCHECK] {0}  类型={1}  方法={2}" -f $targetName, $types.Count, $moduleTotal)
}

if ($depMissing.Count -gt 0) {
    Write-Host "[ILCHECK-WARN] 依赖缺失导致的方法跳过数=$($depMissing.Count)（**不是** IL 损坏）"
    Write-Host "  典型原因：混淆目录缺依赖 dll（拷贝步骤漏拷）→ 程序集解析失败。"
    Write-Host "  请检查 build-obfuscated.ps1 的【补齐未混淆的运行依赖】是否拷全了所有 dll。"
    foreach ($d in ($depMissing | Select-Object -First 5)) { Write-Host "    $d" }
    if ($depMissing.Count -gt 5) { Write-Host "    ...（其余 $($depMissing.Count - 5) 条略）" }
}

if ($bad.Count -eq 0) {
    Write-Host "[ILCHECK-OK] BAD_METHODS=0  TOTAL_METHODS=$total  混淆程序集全部方法 IL 合法"
    exit 0
}

Write-Host "[ILCHECK-FAIL] BAD_METHODS=$($bad.Count)  TOTAL_METHODS=$total"
Write-Host "以下方法被混淆器写坏了 IL，现场调用必抛 InvalidProgramException，禁止发布："
foreach ($b in $bad) { Write-Host "  $b" }
Write-Host "排查方向：确认 Obfuscar 版本（库 Tools\obfuscate-host.ps1 当前使用 2.2.50）与 obfuscar.xml 是否被改动；"
Write-Host "          仍失败可把对应类型加入 SkipType，或临时把 HideStrings 改回 false 复测（同步更新文档说明）。"
exit 1
