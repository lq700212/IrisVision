# AGENTS.md — IrisVision 项目指南

> 本文件是 AI 助手在操作本项目前的**强制前置阅读**。开工前先读本文件，明确角色、约定与红线。
> 优先级：本文档 > 项目已有代码风格 > 通用最佳实践。

## 项目角色

你是本项目（Windows 窗体 C#/.NET Framework 应用）的**资深开发/维护工程师**，负责按用户需求改代码、修 bug、沉淀约定。改动必须**可编译、可运行、风格统一**，并在关键改动后更新 `CHANGELOG.md`。

## 技术栈

- .NET Framework **4.7.2** WinForms（非 .NET Core/.NET 5+，勿引入其语法/API），C# 语言版本 `LangVersion=7.3`
- 通讯：**NModbus 3.0.83**（汇川 PLC Modbus TCP）；相机走基恩士 TCP 无协议通信（自写 TcpClient）
- 序列化：**Newtonsoft.Json**（配置/型号）
- **依赖策略（重要）**：第三方库拷在 `IrisVision/libs/` 目录由 csproj `<Reference HintPath>` 直接引用，**不依赖 NuGet restore**，离线可编译。新增第三方库请同样"拷 dll 进 libs 再引用"。**V2.18.2 起另加 `ThirdParty/kaleidoscope` 私有公共库（git submodule + `ProjectReference`）**：HSL 授权、SQLite 写线程、通讯封装、**软件授权（LicenseCodec/LicenseGate/LicenseIssuerCore）**从它复用，`HslCommunication.dll`/`System.Data.SQLite.dll` 直接 HintPath 到库内 `Kaleidoscope/libs/`。⚠️ **首次拉代码必须 `git submodule update --init`**，否则引用文件缺失、构建失败；**库内不新增业务强相关文件**（用户明确要求：库要给其它项目复用）；签发工具在库内 `Tools/LicenseIssuer/`，**私钥 `LicenseSignKey.dat` 只在厂商电脑、绝不入库**。**V2.18.13 起库按需分层（体积治理）**——**本工程只引四层**：`Kaleidoscope.Core`（配置模型/日志/串口工具）+ `Kaleidoscope.Stores`（SQLite 报表底座）+ `Kaleidoscope.Security`（授权）+ `Kaleidoscope.Hsl`（HSL 商业授权注册，因 S7-300 中转要用）；**不引 `Kaleidoscope.Comms` / `Kaleidoscope.Cameras`**（那两层带 NModbus/HSL 通讯栈与厂商相机 SDK，本工程一个都不用）——**故 `GxIAPINET.dll`(2.9MB) / `Mv3dLpNet` / `MvCameraControl` / `NModbus.Serial` 不进发布包**（实测发布包 13.5MB → 10.36MB）。⚠️ **别把引用改回整个 `Kaleidoscope.csproj`**——那会把用不到的重 dll 全拖回来。源码只有一份：新工程用 `<Compile Include="..\Kaleidoscope\...">` 链接主库目录的同一份 .cs。
- **改库代码前必须先升库版本（V1.14.4 教训，2026-12-15）**：`ThirdParty/kaleidoscope` 是多宿主
  共用的 git 子模块，**远程可能已被别的会话/机器推进**——本次本地按 V1.14.2 写了 LogHelper，
  推送时才发现远程已占用 V1.14.2（agent-index）与 V1.14.3（控件画廊），只能改号 V1.14.4 +
  rebase 解冲突 + 跨仓引用返工。**动手改库内任何源码前必须按顺序做**：
  ① `git -C ThirdParty/kaleidoscope fetch origin` 并先 rebase/pull 到 `origin/main`，
  读库 `CHANGELOG.md` 顶部确认最新已发布版本号（**禁止凭本地记忆或上一条会话的版本号**）；
  ② 在库 CHANGELOG 顶部按"新版本 = 远程最新 + 1 小版本"写好本次小节（标题含日期 + 一句话范围），
  **先定版本号再写代码**；③ 宿主侧所有"库 Vx.y.z"引用（本文件子模块版本、
  `docs/IrisVision.md`、宿主 `CHANGELOG.md` 小节、代码注释）**同号更新**；
  ④ 先提交推送子模块，最后才提交主仓（主仓子模块指针跟随）。
  **禁止"先写代码、版本号随手填"**——撞号后的重编号比写代码本身更贵。
  ⑤ **【V3.0.22 新增】改"共用资产"（公共模型 / 公共文案 / 公共 API）前必须先做跨宿主影响评估**：
     `ThirdParty/kaleidoscope` 是 **10 个项目共用**的公共库（IrisVision / RFIDPostPro /
     AgingTestSystem / AIris / CureLine / HJVision / HJVision-WPF / ProductionStatistics /
     Sinan / YoloDetector，6 个以子模块方式引用）。评估三件事，结论写进库 CHANGELOG 的
     **"跨宿主影响"** 小节（其它项目维护者要看的就是这节）：
     ① **纯新增 vs 改既有**：纯新增（新增导出序号/新方法/新文件，追加在末尾不占旧序号）
        = 零行为影响；改既有逻辑（尤其 native 既有导出、模型序列化字段、默认值）
        = **必须逐条列出影响并给其它宿主适配方案**，改完必须跑全库回归。
     ② **有没有宿主对这些内容做断言/导出/界面消费**：改前先全库 grep（断言、Excel 导出列、
        tooltip、截图基线），有命中就说明改它会波及别的项目。
     ③ **信息是不是本来就有第二份**：公共模型里的协议细节若在界面 Label / 协议文档里已经写过，
        删的是**重复份**（真修复）；若只有这一份，删它就是**制造跨项目损失**，此时应改为
        "移到宿主侧文档"而不是直接删。
     **红线**：不得为了单个宿主的诉求（哪怕是防逆向）去删其它宿主依赖的公共信息；
     公共模型的文案改动必须是"去重复 + 指向权威出处"，不是"删掉"。
- **界面圆角/胶囊（V2.18.13，库控件族 + 本工程统一入口）**：所有圆角相关一律走
  `IrisVision/Utils/UiRound.cs`（**唯一入口，宿主代码不直接调库**，杜绝"各窗体各写一套"），
  控件本体在 `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms`（**V1.6.0 起库按平台重构**：
  旧 `Kaleidoscope.UI.WinForms/` 移入 `Kaleidoscope.UI/WinForms/`，程序集名/命名空间不变，
  引用方只改 csproj 路径；**当前子模块 = V2.11.7**（`Kaleidoscope.UI.WinForms` 1.13.2 未变、
  WPF `Kaleidoscope.UI` 2.11.3，2026-12-25 由 V2.11.2 快进；**V2.10.10 起授权核下沉原生 DLL
  `KxSecurityNative.dll`**〔`LicenseGate`/`LicenseCodec` 变薄封装，见下方“软件授权铁律”〕、
  V2.10.11 产品表新增 AgingTestSystem（`0x4154`/`AGING-`）、V2.10.12 完整库 Release 自动混淆
  〔宿主分层引用不触发，见授权铁律〕、V2.11.0~V2.11.2 库内加固工具链〔`Tools/harden-release.ps1` /
  `Tools/make-integrity.ps1` 等，**V3.0.20 宿主已接入**，见下方"代码混淆"红线〕、**V2.11.3 新增宿主混淆模板 `Tools/obfuscate-host.template.xml`
  + `obfuscate-host.ps1` 可选 `-ProjectDir <宿主工程目录>` 约定模式（自动取 `<目录>\obfuscar.xml` /
  `bin\Release` / `bin\Obfuscated`，显式参数优先）+ README/使用说明接入文档**（V3.0.19 宿主发布链即走它）；
  V2.10.4~V2.10.9 仅 WPF 控件/导航条/窗口圆角变更，
  WinForms 控件零变化；V1.14.4 只改 `Utils/LogHelper.cs`
  写入策略〔每条写完即关 + UTF-8 BOM〕、UI 程序集版本未变；**V1.14.5 新增自动垫底机制
  `IKxBackdropProvider` / `KxBackdrop.FindProvider`（`KxTitleBar` 自带实现）+ 开放渐变切片
  `KxTitleBar.PaintGradientSlice`**〔放在渐变背景上的图标按钮**零配置**就与背景逐像素连续，
  见下方"顶栏渐变"红线〕，
  UI 程序集 1.13.1 → 1.13.2；含跨栈 **`KxDateTimePicker` 日期时间选择控件**——日历 +
  真实双针时钟表盘，点整框弹出、选择即生效，见下方"日期时间选择"红线；
  **V1.14.0 起另含设置按钮预设 `KxSettingsButton`**，V1.14.1 定稿为
  **Segoe MDL2 Assets E713 字体齿轮（16px）+ Spin + 32px 壳 / 图标占比 0.6 + 悬停预转 45°**，
  两栈同参；矢量齿轮几何在 `Shared/KxIconGeometry.cs` 单源（现只服务线性图标族的
  `KxIconGlyph.Gear`）——见下方"图标按钮"红线，跨项目复用；**V1.7.0 起含跨栈毛玻璃
  `KxFrost`（WinForms）/ `KxWpfFrost`（WPF），算法内核在库内 `Kaleidoscope.UI/Shared/KxFrostCore.cs`，
  两平台链接同一份源文件；V1.8.0 起含两个毛玻璃弹窗入口 `KxFrostForm` / `KxFrostDialog`，
  **V1.8.2 起毛玻璃默认"按需刷新"**（`KxCaptureGuard` 捕获排除只在补帧瞬间生效，
  `LiveRefresh=true` 才恢复 300ms 周期模式））。
  **【V2.18.57 恢复毛玻璃；V2.18.69 起遮罩仅覆盖应用区域（当前状态，勿再关闭、勿改回全屏置顶）】**：
  V2.18.55 曾按当时要求关闭，**V2.18.57 按用户要求"打开所有弹窗的背景模糊"恢复**；
  **V2.18.69 按用户实诉"弹窗打开时切不到其它应用、微信截图拿不到焦点"收窄覆盖范围**——
  毛玻璃效果仍开启（`KxFrostDialog.FrostOverlayEnabled` 默认 true 不变），但遮罩窗口
  **不再全屏 + TopMost**，只覆盖"宿主窗口 ∪ 弹窗矩形"（库 `KxFrostForm.CoverBounds` /
  `CoverOwner`，`KxFrostDialog.ResolveCoverBounds` 计算并夹屏），任务栏/其它程序/截图工具
  完全不受影响。**不要改回全屏 TopMost**——那正是本条要修的痛点；也不要为了收窄
  而关掉毛玻璃（两件事互不影响）。
  恢复方式 = **删掉宿主的赋值，用库默认值**（库 `KxFrostDialog.FrostOverlayEnabled`
  默认 `true`；`PointWheelForm` 的 `FrostEnabled` 也回到基类默认 true）——
  **不要写成 `= true`**：库默认就是 true，宿主再写一遍等于覆盖库默认，将来库若按
  系统能力自动降级（Win7 / Win10 <19041 不支持捕获排除）会被宿主顶掉；宿主只表达"不干预"。
  **验证毛玻璃千万别用 `CopyFromScreen` 截图**——`KxCaptureGuard` 会把遮罩主动排除出
  系统捕获（V1.8.2 防自反馈设计），屏幕上根本拍不到它，会误判成"没生效"；
  正解 = 反射读遮罩的 `_backdrop` 位图（那才是它真正绘制的模糊图）并做像素统计
  （V2.18.57 实测：40px 条纹底图上相邻像素平均差 2.5，清晰时应 >30）。
  **另有一条地面真相**：打开 `TextInputForm` 期间 `Application.OpenForms` 比之前多 **2**
  （遮罩窗 `KxFrostDialog+FrostOverlay` + 弹窗自身）；关闭时只多 1。
  回归锚点 = UiProbe ⑯ 组（`FrostOverlayEnabled=true` + 库属性存在 + 转盘 `FrostEnabled=true`）
  + UiProbe ⑨-d 组（V2.18.69：`CoverOwner`/`CoverBounds` 生效且 `TopMost=false`、
  `ResolveCoverBounds` 纯函数并集/夹屏、转盘传宿主时遮罩=并集且内容居中）。
  **【V3.0.0 多级弹窗必须上溯到最外层主窗（用户实拍"设置 → 图片存储结构"只糊中间一块）】**：
  V2.18.69 的"只盖宿主 ∪ 弹窗矩形"方向正确，但**宿主取错层级**——二级弹窗的 `Owner`
  是上一级弹窗（真实链：`主窗 ← 遮罩A ← 设置窗 ← 遮罩B ← 二级弹窗`），直接把 `owner`
  当宿主算覆盖，就只糊住一级弹窗那一小块、右侧整片留白。修法在库层收口（入口唯一，
  新弹窗天然正确）：`KxFrostForm.ResolveRootForm(Form)` 沿 `Form.Owner` 链上溯（32 层防环），
  `KxFrostDialog.ResolveHostForm` 先解析直接宿主再上溯，`ResolveScreen`/`ResolveCoverBounds`/
  `overlay.Owner` 全用上溯结果。**四条红线**：① **绝不要把覆盖矩形改回"直接用 owner"**——
  那就是本条要修的症状；② **`ResolveRootForm` 末端落在 `KxFrostForm` 遮罩上必须返回 null**
  ——遮罩可能停在 `-32000` 离场哨兵位，拿它算会得到屏幕外怪矩形，调用方遇 null 退回
  "按传入宿主原样算"；③ **`KxFrostDialog` 里的字符串
  `owner as Form ?? (owner as Control)?.FindForm()` 不能删/改写**——UiProbe ⑨-e 组按它做源码锚点，
  它同时是"Control → Form"的兼容解析口；④ **自己算覆盖矩形的弹窗（`PointWheelForm`）也要上溯**
  （`coverOwner.FindForm()` → `ResolveRootForm(...) ?? direct` 再取 Bounds），
  否则同级弹窗照样只糊局部。回归锚点 = UiProbe ⑨-f 组（纯函数六种链语义 + 源码双断言 + 转盘上溯）。
  **【V2.18.55 历史记录（当时为何关，供将来决策参考）】**：
  库为此新增开关 `KxFrostDialog.FrostOverlayEnabled`（置 false 时 `ShowDialog`
  早退为原生 `dialog.ShowDialog(owner)`，**不创建遮罩窗、不截屏、不淡入**），
  与既有 `KxFrostForm.FrostEnabled` 的区别：那个是"遮罩窗自己还要不要画模糊图"
  （关了仍是全屏纯色遮罩）；那个开关是"**要不要遮罩这层窗**"。
  **当时的副作用依据**：① 操作员看不见背后的产线界面，想对照得先关弹窗；② 每开一次
  截整屏 + 模糊（~100ms），老机器有可感知延迟；③ 远程桌面/截图工具下"背景不刷新、糊成一片"。
  **【V2.18.41 弹窗毛玻璃口径（结构约束，与开关无关，仍须遵守）】**：
本工程**所有 Form 弹窗**一律用
  `KxFrostDialog.ShowDialog(dlg, owner)` 打开（原 `dlg.ShowDialog(owner)` 一行替换），
  自动获得"覆盖应用区域的毛玻璃 + 淡入"遮罩（V2.18.69 起不再全屏置顶）；
  **新写弹窗若自绘整窗内容则继承 `KxFrostForm`**
  （背景/淡入/关闭动画内置），**绝不再自己截屏/画背景/管淡入**。红线（V2.18.41 起）：
  ① **已继承 `KxFrostForm` 的弹窗不要再套 `KxFrostDialog`**（`PointWheelForm` 就是，会截两次屏叠两层）；
  ② **系统对话框不接**（`OpenFileDialog`/`SaveFileDialog`/`FolderBrowserDialog` 不是 Form）；
  ③ **深色主题必须由宿主同步** `KxFrostDialog.DefaultOptions`（`AppTheme` 静态构造 + `Theme` setter
  已调 `SyncFrostOptions()`；库不依赖宿主主题类型，不设则恒为浅色磨砂）；
  ④ **首帧截图必须先于弹窗显示；后续补帧才靠捕获排除**（V2.18.41 定案；V2.18.43 实时化 →
  V2.18.45 改按需）：WinForms `Shown` 在 `Show()` 返回后才触发，故 `KxFrostDialog` 已在
  `overlay.Show()` 之后主动调 `overlay.PrepareBackdrop()`（公开幂等）；**改这两个类的截图时序前
  先读这条**——等 `OnShown` 再截会把弹窗自己糊进背景，白色边缘被模糊半径扩散成 ~12px 亮色光晕
  （用户会当成"弹窗多余的阴影"）。**V2.18.45 起默认只在"打开首帧 + 最小化恢复 + 宿主显式
  补帧"时截图**，靠 `KxCaptureGuard` 把遮罩/弹窗在**系统捕获层**排除（`WDA_EXCLUDEFROMCAPTURE`），
  **绝不要**改回"截完再把自己贴回去"（DWM 合成与 GDI 截图不同步，必然错位）。
  **周期刷新默认关闭的现场依据（V2.18.45 血泪，勿再默认打开）**：
  V2.18.43 的"每 300ms 实时"被用户实测两条硬伤——① **背景一直闪**：两层毛玻璃
  （`WindowPointForm` 遮罩 + `PointWheelForm` 遮罩）各自轮询、各自只排除自己，A 的截图把 B
  截进背景、B 又截到 A 的新背景，帧帧不同；② **用户截图时弹窗消失**：每帧都要设
  `WDA_EXCLUDEFROMCAPTURE`，V1.8.1 连"模糊 ~95ms"也包在排除作用域内，窗口约 1/3 时间
  对截图工具不可见，两层叠加几乎必丢。V1.8.2 因此默认 `LiveRefresh=false`，
  **`LiveRefreshActive` 默认恒 false 是刻意行为、不是故障**。
  ⑤ **最小化必须让遮罩离场**（V2.18.41 现场目检；V2.18.69 起遮罩默认只覆盖应用区域、
  不再置顶，但"最小化移出屏幕"规则仍须遵守——否则遮罩会悬在桌面上）。`KxFrostDialog` 已订阅 `dialog.Resize`、
  最小化时把遮罩**移到屏幕外**（`-32000,-32000`）、恢复时移回（`SyncOverlayBounds`）。
  **绝不要改成 `overlay.Hide()`**——遮罩是弹窗的 owner，Win32 规则"owner 隐藏会连带隐藏
  owned windows"，弹窗会从任务栏一起消失、用户再也恢复不出来（实测坐实）。
  ⑥ **背景刷新的四条死穴（V2.18.43 实时化 → V2.18.45 改按需；改 `KxFrostForm` 前必读）**：
  ① **默认不跑周期定时器**（`LiveRefresh` 默认 false）——V2.18.43 的 300ms 周期实测导致
  "背景一直闪 + 用户截图时弹窗消失"，只有宿主确需背景持续跟变才显式打开；
  ② **必须等 `Opacity=1` 再启动周期刷新**——分层窗口淡入期间 `SetWindowDisplayAffinity`
  可能不生效，截图会把遮罩自己框进去（`OnFadeTick` 到 1 才 `StartLiveRefresh()`）；
  ③ **截图必须排除遮罩 + 所有弹窗**，否则每帧把上一帧的毛玻璃截进去、越糊越白（自反馈雪崩）：
  用 `KxCaptureGuard.Exclude`（作用域只包 `CopyFromScreen`，**采样/模糊必须在作用域外**）+
  `finally` 恢复；多层遮罩靠**进程级共享排除表**（`SharedExcludeHandles`，`OnHandleCreated`
  登记 / `OnHandleDestroyed`+`Dispose` 注销）一次排除，**普通弹窗只进实例表、不进共享表**
  （内层遮罩背景本就该包含外层弹窗内容）；
  ④ **不支持的系统（Win7 / Win10 <19041）整块关周期刷新**、退回一次性快照，
  **绝不做"降频实时"**（老系统会把遮罩一层层糊进背景）。最小化时遮罩移出屏幕必须同步
  `SuspendLiveRefresh()`、恢复时 `ResumeLiveRefresh()`（默认模式下它负责补那一帧），
  否则会截到桌面空白/黑块。**`OnResize` 补帧必须走"最小化→恢复"边沿（`_wasMinimized`）**：
  旧写法"没在跑就补一帧"在默认模式下恒成立，每次构造/布局/DPI 变化都白截一帧全屏。
  ⑦ **`KxPillInputConverter` 的壳不参与外部 `Control.Scale`**（V2.18.43 血泪）：
  `KxPillShell` 重写了 `GetScaledBounds` 返回当前 Bounds，几何只由目标 TextBox 驱动
  （`ShellInsetFor` 只读 tb 高度 + `SyncShellBounds` 幂等）。**不要为了"让壳跟随缩放"删掉这个
  重写**——外部 Scale 再乘一次就是双重放大，实测报表窗放大 1.25 倍时壳从 `(558,14,248,24)`
  跑到 `(701,18,305,25)`，把右侧【查询】【导出 Excel】两个按钮整个盖住。
  ⑧ **自绘控件 `OnSizeChanged` 必须 `Invalidate()`**（V2.18.43）：只重设 `Region` 的失效区
  不足以重绘"文字被裁掉/挪位"的区域，外部 `Control.Scale` 后文字会被裁一半。
  ⑨ **代码建 `KxPillButton` 必须同时设 `BackColor`（语义标记）+ `Accent`**（V2.18.43）：
  `UiRound.StyleButtons` 按**设计器保留的 `BackColor`** 判主/次按钮，只设 `Accent` 会被刷成
  次按钮灰（报表窗两个主按钮与筛选条同色、几乎不可见）。
  **四个实测坑位（PoC 截图坐实，勿推翻）**：① **Region 裁不动系统绘制的边框**——TextBox 的
  FixedSingle 边框、ComboBox 的下拉箭头都是系统画的，裁完仍是直角（留半截残线比不裁更难看）
  → 这两类必须用库的自绘控件（`KxPillInput` / `KxPillComboBox`）；② **Region 会裁掉系统标题栏**
  ——给 FixedDialog 弹窗套 Region 后标题栏整条消失 → 要圆角的弹窗必须 `FormBorderStyle=None`
  + 自绘标题栏（`KxRoundForm`，无标题栏的用 `UiRound.EnsureRoundDialogHeader` 自动补一条）；
  ③ **自绘控件必须自己套 Region**（四角外是"空洞"，不裁露黑角）；④ **布局容器不裁**
  （大 Panel 裁成胶囊会整窗被大圆弧切开、内容被切）。另：**补标题栏必须"无损增高"**
  （去边框后窗体高度缩一个标题栏高，再插 32px 标题栏会压矮客户区 → AutoScroll 内容溢出被裁）。
  **输入框改造用"套壳"而非"换控件"**（`KxPillInputConverter.ApplyAll`）：原控件原地保留、
  只去掉系统边框并在下面垫自绘外壳 → 事件/数据绑定/焦点/PasswordChar/Tab 顺序**全部不变**
  （C# 禁读事件，CS0079，换控件会让宿主代码引用全部脱钩 + DataBindings 失效丢配置）。
  **【V1.8.3 红线：绝不套"系统复合控件的内部编辑框"】**（用户实拍"这个控件左侧边框被遮挡了"）：
  `ApplyShell` 已加 `if (parent is UpDownBase || parent is ComboBox) return false;`——
  NumericUpDown / DomainUpDown 内部的 `UpDownEdit`（也是 TextBox 子类）会被递归收集，
  套壳后白底圆角壳 `Left = tb.Left - inset` 伸到父控件左边界外十几像素，把 NumericUpDown
  自绘的**左竖线整条盖白**；且未缩放时 Edit 只有 13px 高、被"太小不套(Height<16)"挡掉，
  一旦 `UiLayout.FitDialog` 放大到 1.25（Edit 涨到 21px）就必现——**"只有某档分辨率才丢边框"
  的怪问题先查这条**。回归锚点 = TestRunner ㉖ 组 NumericUpDown 基础组 + UiProbe ⑫ 组。
  **【V1.8.6 口径：文本框只占"去边框后的真实字高"、在壳内垂直居中】**（登录框用户
  **两次**实拍"dev 贴着上边框"）：单行 TextBox 文字**恒定顶部对齐**（实验坐实），把框加高到
  34 只会让文字留在上面，`Padding`/`EM_SETRECT` 对单行框无效。`ApplyShell` **先把
  `BorderStyle` 改成 `None`、再取 `tb.PreferredHeight` 当文本高**（None=18=Font.Height；
  ⚠️ 别在改之前取——FixedSingle 的 25 含边框内边距，比真实字高高 7px，那 7px 会全堆在
  文字下方，**首轮修复就是踩了这个坑**，文字看上去仍然偏上）。位置按 `(框高-文本高)/2`
  居中；**壳高仍取宿主设计值**（34×scale），不能跟着框缩——否则又回到"输入框太矮"。
  `centerText` 只对"非多行 + 非 `Dock=Fill` + 框高 ≥ 自然高+8"生效（普通 25px 单行框
  25<26 走旧几何零回归；多行日志区/被容器拉伸的框必须排除，否则会被压成一行高/撑出面板）。
  壳几何由 `BaseTextBoxHeight/BaseHeight/BaseInset` + `s = 文本高/自然高` 反推（幂等）。
  回归锚点 = UiProbe ⑭ 组（壳不缩水 + 上下/左右留白差 ≤2px + 文本区高 ≤ Font.Height+6）。
  **【V1.8.7 三条修正：输入框"太矮/文字偏上"的最终根治（用户实拍"软件里很多这种输入框
  都有这个问题"）】**：
  ① **缩放基准必须用宽度，不能用高度**——单行 TextBox 的高度**恒等于字体自然高、
     完全不随 `Control.Scale` 变化**（实测 1.25 倍下宽度 280→350、高度始终 20）。旧实现
     `s = tb.Height / BaseTextBoxHeight` 恒等于 1 → 壳永远停在设计高 23px，这才是
     "输入框比按钮矮一半（比例 0.44~0.53）"的**真正主因**。改为 `s = tb.Width / BaseTextBoxWidth`
     （新增字段 `BaseTextBoxWidth`）。**不要再改回按高度算**。
  ② **壳高视觉下限 `MinShellHeight = 32px`**（且 ≥ 字高+12）：设计器里大批框只写 25px，
     低于下限时**只加高壳、不动文本框**（框仍在壳内垂直居中）。全站实测 25 个壳全部
     ≥32px，壳高/按钮高比例提升到 0.83~1.00。⚠️ 这条让"壳高 = 框高 + 4"的旧断言失效，
     UiProbe 已改成三条不变式（宽度吻合 / 壳高 ≥ 框高 / 壳高 ≤ 框高+24）。
  ③ **居中模式下框高必须钉死在字高**：`Control.Scale` 会把框高 18→22（凭空多 4px），
     而单行框文字恒定顶部对齐 → 多出的空白全堆在下方 → 文字贴上边。改高度时同步把
     `(旧高-新高)/2` 补到 Top，保证文字视觉中心不动（`KxPillShell.CenterText` 开关）。
  **【V2.18.14 补充的三条实测坑，勿推翻】**：
  ① **勾选框/单选钮一律不裁**（方形控件裁不得，裁后四角全缺——SettingsForm 实拍）；
  ② **圆角形状按 Auto 档自动分档**（库 `KxPillShape.Auto`）：只有"高 ≤44px 且长宽比 ≤2.2"
  的控件走胶囊，**宽扁长条与大块卡片走圆角矩形**（92×72 的点位格子硬裁胶囊会成椭圆）；
  ③ **弹窗关闭钮四要点**（库 `KxCloseButton`）：继承 **Label**（Button 有焦点框/Control 的
  OnPaint 不稳定）、✕ 用**两条对角线自绘**（U+2715 在部分雅黑版本无字形）、常态底色由
  `NormalBackColor` 传横幅实际色、**Dock=None + 绝对定位**（Dock=Right 会落进圆角裁掉区）。
  另：**补标题栏后顶部绝对定位内容要整体下移**（否则被横幅盖住），**横幅识别靠 Tag 标记
  不靠底色**（`ApplyTheme` 会把 Panel 刷成 Surface 色，底色判据失效）。
  **【V2.18.15 圆角口径定稿（离屏渲染四组对照定案，勿推翻）】**：
  ① **Region 与绘制路径必须完全一致**（同尺寸、同半径、同圆心）——Region 是
     1-bit 硬裁剪，差 1px 就把抗锯齿描边切成锯齿、差 2px 就让胶囊端头错位
     （实拍：序列号框只剩上半圆、长输入框右侧圆弧断开）；
  ② **描边画在"内缩 1px 的路径"上**（库 `KxRoundPath.StrokePath`）——
     1px Pen 画在路径中线会有一半落在 Region 外 → 被切；
  ③ **纯色控件不要用 Region 裁**（裁出来是"直线+一小段弧"的**假圆角**，
     视觉上是"鼓包"，实拍 OK/NG 徽标端头）→ 用库内自绘控件
     （`KxPillLabel` / `KxPillButton`）；
  ④ **自绘铺底色必须 `SmoothingMode.None`**——抗锯齿模式下 `FillRectangle`
     会混合边界像素 → 边缘 1px 浅色竖线（实拍：关闭钮左侧白线）；
     ⑥-补 **【V1.8.7 按钮边缘杂色红线（用户实拍"按钮的边缘有杂色，很多这种按钮都有"）】**：
     根因 = 抗锯齿绘制时圆角路径边缘那一圈像素是"胶囊色 × 覆盖率 + **底层色** × (1-覆盖率)"
     的半透明混合；底层若从未被填充，混进去的就是**双缓冲位图的未初始化内容**
     （DIB 初值不定，实测暗灰蓝）→ 端头一圈暗色带（主按钮 Accent=52,152,219，
     边缘实测 26,76,110 / 45,133,192，脏像素占 45.3%）。
     **修法 = `KxPillButton.OnPaint` 开头先铺父容器底色**
     （`KxThemeTokens.ResolveOpaqueBackColor(Parent, BackColor)`）再画胶囊本体；
     铺父色而非 BackColor——圆角外本来就该透出父色，铺 BackColor 会把四角也填上、
     圆角"鼓出来"。**⚠️ 两条踩过的坑**：① 本控件设了 `AllPaintingInWmPaint`，
     Button 的 WndProc **根本不调用 `OnPaintBackground`**（实测调用次数恒 0）——
     把修复写在那里完全不生效（首版就这么白改了一轮）；② 铺底前必须
     `SmoothingMode.None`，否则 `FillRectangle` 的边界也被 AA 混合。
     实测修复后脏像素 **45.3% → 0.0%**。回归锚点 = UiProbe ⑯ 组（离屏调 OnPaint 取像素）。
  ⑤ **胶囊分支判定按"半径 == 短边一半"**（不是 `d >= height`）——后者在
     Region 与绘制尺寸差 1~2px 时两者走**不同分支** → 形状不同 → 端头错位。
  ⑥ **【V1.8.4 双重平移红线】`UiRound.RoundPath(rect)` 只转发库 `KxRoundPath.InnerPath`，
     宿主不得再补平移**：库 V1.8.4 起 `InnerPath/RoundRectPath` 已按 `rect.X/Y` 内部
     `TranslateTo`；V2.18.21 当年因旧库忽略 X/Y 在宿主补过一次，两处都平移会把点位方块/
     悬停高亮/拖拽幽灵画到两倍坐标处。`TranslatePathTo` 只留给 `RoundStrokePath(Rectangle,…)`
     （库 `StrokePath` 只收宽高、必须宿主补）。回归锚点 = UiProbe ⑮ 组 5 条包围盒断言。
  **【V2.18.15 下拉框口径】**：下拉框统一用库内 `KxPillComboBox`（V1.3.0 起改为
  「Panel 外壳 + 内嵌隐藏 ComboBox」）——原生 ComboBox 的编辑区/箭头/焦点框全是系统
  绘制，Region 裁不动、UserPaint 也盖不住（实测四条硬伤）；**系统弹出列表的圆角做不到**
  （ComboBoxLBox 会重设自己的 Region，四组方案全失败）→ 库内新增 `KxDropList`
  自绘圆角下拉列表。宿主**不要**自己写圆角下拉。
  **【V2.18.17 下拉列表观感口径（V1.6.1 起）】**：
  ① **列表字体由 `KxPillComboBox` 自动透传宿主 `Font`**（创建/每次展开/OnFontChanged 三处）——
     此前不传，独立 `ToolStripDropDown` 窗口取不到宿主字体继承链，退化成系统 9pt，
     与宿主 10pt 下拉框放一起"小一号"（用户反馈"很丑"的直接原因之一）；
  ② **行高 = `max(24, 内层行高 + 4)`**（原 `max(18,+2)` = 22px 太挤）；
  ③ **列表圆角统一 10px**，由 `UiRound.StyleComboBoxes`（`ApplyDialog` 内调用）下发，
     库默认 8 偏方、宿主胶囊端头 14 偏鼓，10 是折中；**不要再逐个窗体手写**。
  ④ **"圆角没生效"先跑 Region 探针再改代码**：`ToolStripDropDown` 的四角靠窗口 Region 裁，
     `GetWindowRgn` 返回 COMPLEXREGION 且四角点 `PtInRegion=false` 就是真生效；
     `PrintWindow` 截图**不走 Region 裁剪**，四角会画成纯白——那是截图假象，
     目检必须用真实屏幕截图（`Graphics.CopyFromScreen`）或像素取角对比底层色。
  ⑤ **只剩一个选项的 DataGridView 下拉列直接删列**（如相机表"取图方式"），配置字段保留、
     不悄悄改存量值——方形下拉按钮挂在表格里纯属视觉噪音。
  ⑥ **代码里 new `KxPillComboBox` 必须同时给 `Width` 和 `Height`**（V2.18.25 实拍）：
     它是 Panel 外壳，只给 Width 时外壳高度沿用默认值，圆角按错误长宽比算 → 弹窗里被画成
     **扁椭圆**（用户反馈"编辑弹窗显示异常"的根因）。宿主手建的下拉统一写 `Height = 30`。
  **【V2.18.18 标题栏/绝对定位弹窗口径（改弹窗布局前必读）】**：
  ① **自带完整自绘标题栏的窗体，必须给该面板打 `Tag = UiRound.HeaderTag`**（如 `ReportForm._titleBar`）。
     `UiRound.FindDialogHeader` 对没标记的窗体只能按"顶部 Dock + 高度 24~80"猜，而对话框里常有多条
     `Dock=Top` 矮面板（标题栏 + 筛选条）——猜错会把"备用关闭钮"加错位置（报表窗实拍：筛选条右侧
     凭空多一个红 ✕）。查找优先级已改为 **Tag > 蓝色横幅 > 高度面板**。
  ② **`EnsureCloseButton` 幂等判据已扩展**：横幅里已有"关闭"语义按钮（`AccessibleName`/`Text` =
     关闭/Close，中英文都认）就不再补——宿主自绘关闭钮是窗体私有类、库层看不到类型，只能按语义认。
     新增标题栏若用自定义按钮，请把 `AccessibleName` 设成"关闭"/"Close"，自动获得这条保护。
  ③ **纯绝对定位弹窗（无 Dock 容器）补标题栏前必须自己腾位置**：`EnsureRoundDialogHeader` 的
     "贴顶控件下移"只处理 `Top < 32` 的控件，若第一行 <32、第二行 ≥32，会被挤得只剩 10px 而重叠
     （DirTreeEditForm 实拍坐实）。做法见 `DirTreeEditForm.MakeRoomForAutoHeader`：**客户区
     `Height += 32` + 全部 `Dock=None` 控件 `Top += 32`**，在 `MakeFormRound` **之前**调用；
     相对间距不变、底部按钮不被挤出窗沿。改回 Dock 布局时务必删除该方法。
     **同一坑第二轮（WindowPointForm，V2.18.21 实拍）**：该窗只有 `lblHint` 是 Top=14（<32）、
     矩阵在 Top=64（≥32）→ 库只挪 `lblHint`、矩阵不动 → 提示第二行被矩阵压住（截图上完全看不见）。
     **两条附加口径**：① 腾位必须在 `InitializeComponent()` 之后**立刻**做，且**早于任何
     `ApplyHintHeightForLanguage` 类布局校准**（校准里的基准常量已按"设计器值 +32"起算，晚挪会二次下移）；
     ② 这类"按语言实测高度再整体下移"的方法里，**基准常量必须全部同步 +32**（`zhMatrixTop`/`zhGrpTop`/
     `zhBtnTop`/`zhClientH`），否则切语言会跳回腾位前的旧位置、又叠回提示上。
  ④ **原生程序（测试探针）写 stderr 不代表失败**：`uitests.ps1` 跑探针期间临时把
     `$ErrorActionPreference` 放宽为 `Continue`，只认进程退出码——否则一行 `libpng` 警告就能让
     "全 PASS 的测试"以退出码 1 收场。
  **【V2.18.15 排布口径】**：按控件类型判断宽度（`c is Button` / `c is ComboBox`）
  在库内控件换基类后会**漏算宽度** → 标题栏后续控件全叠上来（实拍：型号下拉框被
  "序列号:"标签盖住、看起来像"消失"）。**统一按控件自身 `Width` 算**，
  只有 `AutoSize` 的普通 Label 才用 `PreferredWidth`。
- **图标按钮 + 自绘主标题栏（V2.18.64，改主界面顶栏先读）**：库内新增 **`KxIconButton`**
  （圆形图标按钮，对标 WPF `Views/KxIconButton.cs`：悬停柔光/描边、按下整壳缩 0.92 回弹、
  点击涟漪、四种语义动效 `Spin`/`Wobble`/`Flip`/`Nod`、`ShowMotionArc` 光弧、`IsNudging` 提醒循环、
  `BadgeVisible` 状态圆点〔**V2.18.67 起本宿主不再使用**（登录状态只由等级文字+图标同色表达），
  能力保留给其它宿主〕；颜色全可显式覆盖）+ **`KxIconGlyph`/`KxIconPaths`**（24 网格线性图标，
  基准描边 2.0、等比缩放、`StrokeWidthFor` 换算线宽）。**动效数值唯一事实来源 =
  `Kaleidoscope.UI/Shared/KxIconButtonCore.cs`（库 V1.10.2 跨栈下沉：节拍/缓动/Wobble+Nod
  关键帧/涟漪/光弧/角色布局；WinForms 与 WPF 两 csproj `<Compile Link>` 同一份源文件，
  **改数值只改这里、别在控件里写死**）**。主界面【登录】=人像+Nod、
  【设置】=齿轮+Spin，由 `KxTitleBar.AddHostItem` 放进标题栏 `HostArea`（右对齐在系统三钮左侧）。
  **【V3.0.3 红线：设置按钮用库预设 `KxSettingsButton`，别再逐项赋值】**：该预设（库 V1.14.1）
  在构造里固定"**Segoe MDL2 Assets 的 E713 字体齿轮（Windows 系统设置同款）+ `Spin` + 32px 壳 +
  `GlyphRatio=0.6` + 字号 16px + 悬停预转 45°（8 齿一齿距） + `AccessibleName="设置"`**"，
  两栈（WinForms `Kaleidoscope.UI.WinForms.KxSettingsButton` / WPF `Views.KxSettingsButton`）同参，
  取值来自 `Shared/KxIconButtonCore.cs` 的
  `SettingsButtonSide/SettingsButtonGlyphRatio/SettingsGlyphChar/SettingsGlyphFontFamily/SettingsGlyphFontSize`。
  宿主 `btnAbout` 只用预设默认值，**设计器不得再写 `btnAbout.Glyph`/`btnAbout.ClickMotion`、
  代码里不得再写 `btnAbout.GlyphRatio`/`GlyphText`/`GlyphFontFamily`/`GlyphFontSize`**
  （UiProbe ⑯ 组读源码防回退）——抄漏任一项就退化（漏动效=点了没反应、
  漏字体=私有区 E713 回退成方框），改参数请改库、两栈与所有宿主一起受益。
  `btnLogin` 仍是普通 `KxIconButton`（人像 + Nod + 本类常量 0.6），两者尺寸必须同为 32px，
  否则标题栏两个圆钮高度差一截。**设置按钮的齿轮字形不再走矢量几何**——E713 取自字体轮廓
  （`GraphicsPath.AddString` + `FillPath`，与矢量路径共用同一个 `_iconAngle` 旋转通道，
  点击/悬停动效对字形同样生效）；**矢量齿轮 `KxIconGlyph.Gear` 保留给线性图标族**
  （`Shared/KxIconGeometry.cs`：齿尖 10.2 / 齿根 7.5 / 轴孔 2.8 / 8 齿 / 齿顶半角 7° /
  齿侧半角 13° / 相位 -90°，`BuildGearPath()` 文本必须 `InvariantCulture` 格式化——
  逗号小数点的区域会把 WPF path 解析坏）。
  **`KxTitleBar` 同时扩了三处（都带默认值，弹窗零影响）**：`HostArea` 宿主控件区、
  `SystemButtonForeColor`/`SystemButtonHoverColor`/`SystemButtonCloseHoverColor`（浅色栏深色墨）、
  `MaximizeToggle`/`IsMaximizedProvider`（宿主接管"全屏"——无边框主窗体必须用 `Bounds=工作区`，
  由 `MainForm.MaximizeToWorkArea` 实现）。**新增自绘按钮/标题栏一律先看库内这两个类，
  不要在窗体里手写 GDI 圆形按钮或另写一套最大化逻辑。**

- **顶栏渐变 + 深色可读性（V3.0.6，库 V1.14.5；改主界面顶栏/主题/弹窗外观先读）**：
  主界面顶部 = **垂直渐变的一条标题栏**（`_appTitleBar`）+ 纯色业务条（`pnlTitleBar`）+
  纯色状态栏（`pnlStatusBar`）。**九条红线**：
  ① **渐变走库属性、禁止自己画**：`GradientFrom/GradientTo`（`AppTheme.TitleBarGradientTop` →
  `AppTheme.TitleBar`）+ `GradientAngle = 90` + `ShowBottomDivider = false`
  （浅色 `#FFFFFF → (236,242,249)`、深色 `(56,56,60) → (38,38,40)`，深色末色与
  `AppTheme.Background` 的 `(37,37,38)` 只差 1 级）。**绝不在标题栏与显示区之间加分割线/
  渐变遮罩**——无缝靠"末色 ≈ 底色"实现，加线就是本条要修的"硬分割"。
  ② **业务条/状态栏取渐变末色纯色、自身不做渐变**：条上 `KxPillComboBox`、Label 都是不透明方块，
  放渐变上会露出一个个块边界。
  ③ **`HostArea` 恒 `Color.Transparent`，由库自己维护**：`KxTitleBar.EnsureHostArea` 每次重建都
  设透明并挂 `Paint` 兜底（`OnHostAreaPaintBackdrop` 重画切片），`SyncBackColorToGradientTail`
  只在它被外部改脏时拨回透明。**宿主不要再挂透明守卫/自绘切片**（`MainForm.GuardHostAreaTransparent`、
  `OnAppTitleBarHostAreaPaint` 已删）——只有 `Transparent` 能触发 WinForms 向父控件发
  `WM_PRINTCLIENT`（设渐变中段纯色会让 HostArea 宽 0、只剩按钮间隙 10px 有片段，实测坐实）。
  ④ **渐变/图片背景上的 `KxIconButton` 零配置**：垫底走库内三级优先级——① 宿主显式 `PadPainter`
  → ② 沿父链找最近的 `IKxBackdropProvider`（`KxTitleBar` 已实现，用**同一份** `PaintGradientSlice`
  重画背景）→ ③ 父链第一个不透明纯色（旧行为）。**宿主不要再设 `PadPainter`、不要自己算中间色/套
  Region**（`MainForm.BuildTitleBarGradientPadPainter` 已删）；`PadPainter` 保留给"容器背景是图片/
  第三方绘制、库不认识"的宿主。**坐标系红线（改库或写 `PadPainter` 时必读）**：`Graphics` 是按钮
  局部坐标（裁剪区 `(0,0,w,h)`），必须 `TranslateTransform(-origin.X, -origin.Y)` 把世界坐标变成
  容器坐标，再传 `new Rectangle(origin.X, origin.Y, w, h)`；写反（`+origin` + 画 `(0,0,w,h)`）一个
  像素都不画 → 双缓冲未初始化 = **纯黑按钮**（已实拍坐实）。**`origin` 用父链累加 `Left/Top`，
  不要用 `PointToScreen`**——后者依赖窗口句柄，控件未显示时返回伪值（离屏探针实测恒 `(0,0)`），
  而 WinForms 的 `AutoScroll` 本就靠移动子控件实现，累加在滚动容器里同样正确。
  渐变算法唯一来源 = `KxTitleBar.PaintGradientSlice`，**不要在宿主重算渐变参数**（颜色/角度/
  `Inflate(1,1)` 会漂移）。**不要改回"给按钮套 Region"或"靠 BackColor 对齐"**：Region 只裁形状
  不能换色、1px 抗锯齿变硬边、hover 柔光/涟漪被裁掉。
  ⑤ **深色文字抬亮唯一入口 = `AppTheme.ResolveForeColor`**：写死的 `Gray(128)` / 纯红 / 纯绿 /
  OK 绿 / NG 红在深色下统一换算（灰→170、纯红→`255,120,120`、纯绿→`110,210,130`、
  OK 绿→`95,205,150`、NG 红→`255,125,130`；白 / 品牌蓝 / PLC 黄原样）。
  **只改 `ForeColor`、实心色块 `BackColor` 绝不参与**（OK 绿 / NG 红 / 主按钮蓝是语义色）；
  深色档值先比后返回、**反复调用幂等**，浅色分支原样返回（浅色零变化）。
  新增写死颜色的状态文字一律先过它，别在窗体里各写一套 `IsDark ? A : B`。
  ⑥ **`AppTheme.ApplyOne` 会跳过 `Kaleidoscope.UI.WinForms` 命名空间**（库控件自管配色）——
  业务条上这类控件（`KxPillComboBox` 等）的颜色是设计器写死的浅色，**必须由宿主显式上色**
  （`MainForm.ApplyTitleBarStripTheme`）：紧邻输入框的取 `AppTheme.KxInputBackground/KxInputFore/
  KxInputBorder`，普通文字取 `TextPrimary`，`cmbModel` 只设 `Accent`。**不要改库控件内部去读主题。**
  ⑦ **所有 `TabControl` 必须走 `UiRound.StyleTabControls`**（`DrawMode=OwnerDrawFixed` +
  `DrawItem` **只填页签矩形之外的空白带**，页签本体仍系统绘制；`ItemSize=(0, Font.Height+12)`
  ——宽度必须传 0，否则文字被裁断）。实测 `Appearance=FlatButtons` 不染头带、
  `SetWindowTheme` 对 TabControl 无效、OwnerDraw 模式下 `TabControl.Paint` 不触发，**只有这一条路**。
  ⑧ **系统壳深色走 `AppTheme.ApplyNativeTheme`**（`SetWindowTheme(hwnd,"DarkMode_Explorer",null)`，
  浅色传 null 恢复；白名单实测生效：`ScrollBar / DataGridView / ListBox / CheckedListBox /
  TreeView / RichTextBox`，滚动条 `240,240,240 → 23,23,23`）。**`NumericUpDown` 永远不在白名单**：
  `SetWindowTheme(nud,"","")` 会抛 `InvalidOperationException: 视觉样式句柄创建操作失败` **崩窗**，
  数字框白块箭头属 WinForms 无解项（三种主题名截图 MD5 一致、`UpDownButtons.BackColor` 无效）。
  窗体自身 `AutoScroll` 的 NC 滚动条（`SetWindowTheme` 与 DWM `attr20` 都无效）不处理。
  ⑨ **目检口径**：`DrawToBitmap` 在浅色主题下画不出 TextBox 文字、且不走 `Region` 裁剪，
  缩略图更不可靠——**以真实屏幕截图 + 像素采样为准**；融合验证用"同一 y 上五点采样
  （左外侧|左按钮内|间隙|右按钮内|右外侧）逐行 maxdiff"判定。**自动垫底同理必须逐行取基准**：
  垂直渐变下每一行的背景色都不同，把多行混成一个众数基准会误报差 12 级（实测踩过）——
  正确做法是"每个采样点各自与该 y 行的众数色比较"，按钮壳矩形四角（圆外）6 点 maxdiff 应为 0。
  对比度按 WCAG 正文 4.5，蓝横幅白字 3.15 合规（大字号粗体只要求 ≥3.0，且品牌蓝是用户定的语义色）。
  回归锚点 = TestRunner `ResolveForeColor` / `ApplyNativeTheme` 幂等 / TabControl 自绘 /
  自动垫底契约组（`PadPainter` 显式路径 + `KxBackdrop.FindProvider` 自动路径 + `HostArea` 恒透明）
  + UiProbe ⑯ 组。

- **弹窗窗口策略：不进任务栏 + 切回应用回前台（V2.18.70，库 V1.10.4 / WPF V2.7.4；改弹窗显示方式先读）**：
  这两条口径在两栈是同一套语义，**唯一事实来源 = `Kaleidoscope.UI/Shared/KxDialogWindowPolicy.cs`**
  （零 UI 框架依赖、自带整数矩形 `KxRect`，两个库 csproj `<Compile Link>` 链接同一份源文件）：
  `DialogShowsInTaskbar=false`（任务栏只留主窗一个图标）、`OffscreenOffset=-32000`（最小化离场哨兵，
  由 `KxFrostForm` 下沉）、`ResolveDialogBounds`/`ResolveCoverBounds`/`ResolveOverlayBounds` 纯函数。
  **WinForms**：`KxFrostDialog.ShowDialog` 的两条路径（毛玻璃 / `FrostOverlayEnabled=false` 原生早退）
  都给 `dialog.ShowInTaskbar = KxDialogWindowPolicy.DialogShowsInTaskbar`；遮罩 `Owner` 挂宿主 `Form`
  （`owner as Form ?? (owner as Control)?.FindForm()`，句柄未建/已释放跳过）——Win32 owned window 语义
  让遮罩及其上的模态弹窗跟随主窗激活回到前台。**WPF**：`KxShellDefaults.ShowInTaskbar` 缺省取共享常量、
  新增 `AttachDialogOwner`（缺省 true），`ChromeDialogWindow` 构造末尾调 `AttachOwnerToMainWindow()`
  （仅 `Owner == null` 时补挂 `Application.Current.MainWindow`，宿主显式 owner 优先；主窗是自己/
  未 Loaded/无 Application 时静默跳过）；主窗 `ChromeBorderlessWindow` 不改。
  **三条红线**：① **绝不用 `TopMost` 解决"弹窗回前台"**——那会压住任务栏/其它应用、截图工具拿不到
  焦点（V2.18.69 已定口径，V2.18.70 再次坐实）；② **不要在宿主窗体里逐个设 `ShowInTaskbar=false`**——
  入口统一在库层，宿主各写必漏（新增弹窗忘了设就又多一个任务栏图标）；③ **`KxFrostForm` 最小化
  仍必须"移出屏幕"而不是 `Hide()`**（owner 隐藏会连带隐藏弹窗，V2.18.41 血泪，`OffscreenOffset` 数值不变）。
  回归锚点 = TestRunner ㉜ 组（33 条）+ UiProbe ⑨-e 组（9 条）。

- **按钮全量圆角（V2.18.16，必须遵守）**：所有 `Button`（设计器 + 代码式创建）**一律用库内
  `KxPillButton`**，**不要用 `KxPillApplier` 套 Region 裁原生 Button**——Region 只能"切角"，
  切出来是"直线 + 一小段弧"的假圆角（库 V1.3.0 起 `KxPillApplier.ShouldProcess` 已恒 false）。
  配色不逐个手写，靠**设计器保留的 `BackColor` 当语义标记**，由 `Utils/UiRound.StyleButtons`
  统一映射：品牌蓝 (52,152,219) → `Accent=PrimaryBlue` + 白字；危险红（R>150 且 R−G/R−B>40）→
  红底白字；其余 → `Accent=SecondaryButtonBackground` + TextPrimary + 1px `Border` 描边。
  形状按 `KxPillShape.Auto`：高 ≤44 且长宽比 ≤2.2 → 胶囊，否则圆角矩形（半径 8）。
  例外：`WindowPointForm` 格子按钮用 `KxPillButton.UseBackColorAsAccent=true`（常态底色取宿主
  `BackColor`，供三态高亮复用；禁用态保留宿主色）。**新增窗体/按钮**：先在设计器里给
  `BackColor` 标好语义，构造末尾调 `UiRound.ApplyDialog(this)`；代码式按钮设 `Accent` 后
  也走 `ApplyDialog` 或手动 `PillShape`。**纯色控件（Label/徽标）要用 `KxPillLabel` 自绘**，
  不要给 Label 套 Region。**【V2.18.49 链接按钮语义档（纯文字按钮）】**：`btnChangePwd`/`btnBack`
  这类"无底无框、只要文字"的按钮，必须给 `Tag = UiRound.LinkButtonTag`（**不要手设颜色**）——
  `StyleButtons` 会把没标记的 `KxPillButton` 当"次按钮"刷成浅灰胶囊 + 1px 灰描边（现场反馈
  "按钮边缘有杂色"的根因）。链接档上色：常态底取 `AppTheme.Surface`（与父面板同色、视觉等同
  透明；**必须实色**——`KxPillButton.OnPaintBackground` 是空实现，`Color.Transparent` 会露出
  双缓冲缓冲区的脏色）、`BorderWidth=0`、品牌蓝字、极淡蓝悬停/按下底（浅/深主题各一套）。
  `KxPillButton` 文字恒**居中**绘制（`TextAlign` 无效），宽度要按
  `TextRenderer.MeasureText(text, font).Width + 6` 收缩，否则文字会飘在按钮中间像"被挤偏"。
  回归锚点 = UiProbe ⑭ 组（登录窗体）。**【V2.18.20 红线：KxPillButton 字体所有权，库 V1.6.2 已修】**——
  WinForms 控件**继承父容器字体时返回的是同一个 Font 对象引用（不是克隆）**；库控件旧实现
  在 `Font.Bold=true` 时把该引用当自己的加粗副本缓存、字体一变就 Dispose，**等于释放父容器的
  字体对象** → 宿主随后任何 `parent.Font.Height`（`GroupBox.DisplayRectangle` 内部必用）都会抛
  `ArgumentException: 参数无效`，整个窗体构造失败（`DeveloperModeForm` 实拍：GroupBox 设 10pt Bold
  → 内部按钮设 9pt → Label.AutoSize 崩）。**改库控件字体逻辑必须分清"借用引用"与"自建副本"，
  只 Dispose 自己 new 的对象**；回归锚点 = UiProbe ⑨ 组（GroupBox + KxPillButton + Label.AutoSize）。
  **【V2.18.56 圆形图标按钮口径（改 `CircleAddButton` 前必读）】**：`Controls/CircleAddButton.cs`
  是"品牌蓝正圆 + 白色加号"的无文字按钮（当前用于 `WindowPointForm` 型号行【新建型号】）。
  四条实测红线：① **尺寸要比同行按钮小一圈**——圆形实心块的**视觉重量远大于同高的长方形
  按钮**，做成与下拉/按钮等高的 30px 会被用户直接说"太大了"（实拍坐实），最终定 **24×24**
  （1.25 倍缩放下 30px）；② **加号线宽必须取偶数 + `SmoothingMode.None`**——AA 模式下
  Pen 边界像素被半透明混合，2px 线在整数中心上实测**只有 1px 纯白**、上下挂 50% 淡边
  （"发虚的细线"）；关 AA 后严格按像素填充，实测两行纯白、零淡边（十字是水平/垂直线，
  本就不需要抗锯齿）；③ **OnPaint 开头必须铺父容器色**（同 `KxPillButton` 边缘杂色红线，
  否则圆边一圈暗色）；④ **无文字控件必须给 ToolTip + `AccessibleName`**——否则就是个
  "不知道是什么的蓝点"（可发现性），两者都要随 `I18n` 语言切换同步；ToolTip 实例由窗体
  持有并在 `FormClosed` 显式 `Dispose`（内部有窗口句柄）。**这不是推翻 V2.18.29"删光
  所有 ToolTip"**：那次反对的是"页面常驻说明 + 每格 ToolTip 太吵"，无文字控件挂一条
  悬停说明属于可发现性刚需。回归锚点 = UiProbe 型号行 V2.18.56 组 12 条。
- **代码混淆（V2.14.31；V3.0.19 换用库统一入口；V3.0.20 接入库 Release 加固链）**：发布版必须过混淆再部署（防反编译拿类名/方法名/IP/寄存器号/相机指令），**入口 = 库统一脚本 `ThirdParty/kaleidoscope/Tools/obfuscate-host.ps1`（内置 Obfuscar 2.2.50，缓存 `Tools/obfuscar/2.2.50`，库 gitignore 排除、不入库；离线机器需预置；V2.11.3 起支持 `-ProjectDir <宿主工程目录>` 约定模式，本工程显式传三参 + `-LogFile`），配置 `IrisVision/obfuscar.xml`（照库 V2.11.3 模板 `Tools/obfuscate-host.template.xml` 改写模块名：4 占位符 `%IN_PATH%`/`%OUT_PATH%`/`%LOG_FILE%`/`%FRAMEWORK_PATH%`），一键脚本 `IrisVision/build-obfuscated.ps1`（**V3.0.21 起七步**：`[1/7]` Release 构建 → `[2/7]` 调库 `obfuscate-host.ps1` 混淆 5 模块并断言（产物落暂存 `bin/Obfuscated-obf`）→ `[3/7]` 校验 5 个混淆产物 + 把未混淆依赖/config 补进**暂存目录**（ConfuserEx 从 InDir 解析引用，缺依赖必 Failed to resolve）→ `[4/7]` **ConfuserEx 第二层**（库 `Tools/confuse-host.ps1`：anti tamper 方法体加密 + constants + ctrl flow，**不改名**）→ `[5/7]` **库 Release 加固 `harden-release.ps1`**（guard native + 签名 `integrity.dat`，含 `VERSION` 行）→ `[6/7]` **IL 健康探针**（5 模块全量 JIT）+ 6s 冒烟 → `[7/7]` 打包前 `make-integrity.ps1 -Verify` 复核 + **自动打包上传 zip**，版本号取最近 git tag；保留 `-VersionTag`、新增 `-ManifestVersion`；`-KeyFile` 默认取独立完整性私钥），产物混淆目录 `bin/Obfuscated/`（含 `Mapping.log`）+ 上传包 `bin/IrisVision_{版本号}_release.zip`（固定清单 15 项〔含 `integrity.dat`、`x64/x86\SQLite.Interop.dll`〕+ 存在时 `hsl.dat` = **16 条目**、**不含映射文件/PDB/私钥/运行时配置**；旧自带 `IrisVision/tools/Obfuscar/Obfuscar.Console.exe` 已删除）。**V3.0.20 加固链红线（改发布链必读）**：① **`[5/7]` 必须调库 `ThirdParty/kaleidoscope/Tools/harden-release.ps1`**（传 `-TargetDir`/`-Files`/`-KeyFile`/`-PubKeyB64`/`-Version`/`-IntegrityPubKeyB64`/`-RequireIntegrityVersion`，不传 `-SkipNative`/`-SkipLibraryCheck`/`-AllowRenamedPublicApi`）：编译 `KX_RELEASE_GUARD` 版 `KxSecurityNative.dll`（反调试 + 启动自校验）、扫描 native 敏感明文（16 项编译期去明文）、ECDSA P-256/SHA256 签名 `integrity.dat`（**受保护 13 文件** = 5 个混淆模块 + `Newtonsoft.Json.dll`/`NModbus.dll`/`HslCommunication.dll`/`Kaleidoscope.UI.WinForms.dll`/`System.Data.SQLite.dll`/`IrisVision.exe.config` + 存在时 `hsl.dat` + 库脚本自动补入的 `KxSecurityNative.dll`；`x64/x86\SQLite.Interop.dll` 在子目录不在平面清单）；本宿主分层引用无 `Kaleidoscope.dll`，库脚本自动跳过库混淆指纹断言；② **私钥边界**：`LicenseSignKey.dat`（DPAPI 保护、`KXLSK2:` 前缀）只在厂商电脑、**绝不入库/复制进 `bin\Obfuscated\`/进 zip**；脚本默认探测 `Tools/LicenseIssuer/bin/Debug` → `bin/Release`，也支持 `-KeyFile <路径>` 显式指定，找不到在 `[1/6]` 构建前就 `throw`、旧包不受影响；③ **打包前必须 `make-integrity.ps1 -Verify -TargetDir <OutDir> -Header "IRISVISION-INTEGRITY-V1"`**（任一项签名/哈希不一致直接 `throw` 中止打包）；④ **篡改检测**：改任意受保护文件/`integrity.dat` 一字节或删除受保护文件，guard 版原生核启动自校验必须 `[integrity][FAIL]`（退出码 1），排查时不要绕过；⑤ 改加固链/受保护清单/打包清单后必须重跑 `build-obfuscated.ps1` + `run-e2e-obf.ps1`（默认 + `-S7`）+ 全量 `run-all.ps1`。**【V3.0.22 补充：发布链九步 + 四条新红线，发布前必读】** ① **顺序红线**：Authenticode 签名（`signtool`）会改文件字节，必须排在「guard native 就位」之后、「算清单哈希」之前；签名排在清单之后 → 清单哈希与文件对不上 → 完整性校验恒失败 → **软件被锁成未激活**（现场表现是刚装上就打不开系统配置）。第 7 步重算清单时**必须显式带上 `KxSecurityNative.dll`**（第 5 步 `harden-release` 自动补的那条会被重算覆盖，漏了 = 攻击者可直接替换 native 绕过校验），发布包自检会兜底报错。② **日志隔离红线**：`Mapping.log`（改名对照表）/ `Confuser.log` **只允许落 `bin\Internal\`**，绝不允许进 `bin\Obfuscated\`（发布目录）——整目录交付现场 = 把 3700+ 条改名对照送出去；打包前脚本会断言「发布目录 = 打包清单」，多一个文件即中止。③ **ConfuserEx 保护项红线**：保持 1.6.0 的 **4 项白名单**（anti tamper / constants / ctrl flow / anti ildasm），**不要加 `anti debug` / `anti dump`**（实测与 IL 健康探针冲突：探针 JIT 完 exe 再加载 `Kaleidoscope.Core.dll` 抛 `BadImageFormatException`，发布链中止；且有现场误判起不来的风险）；**绝不启用 `resources`**（加密 `.resources` → WinForms `ResourceManager` 读不到设计器资源 → 界面崩）与 `rename`（反射/BAML 契约不允许二次改名）。④ **协议语义下沉红线**：PLC 协议的换算/打包/结果码/握手不变量规则**只允许写在 native**（库 V2.11.6 序号 25~30，`Kaleidoscope.Security.PlcProtocolNative` 薄封装），托管侧只留调用点——**别再把 `40000` 基准常量、型号打包规则、结果码表写回托管**（新写日志/注释需要协议号时调 `ProtocolAudit.ProtocolNo`，需要型号打包调 `ProtocolAudit.TryPackModel`）；宿主侧协议审计统一入口 = `IrisVision/Utils/ProtocolAudit.cs`（写结果/型号/握手审计 + 审计封印 + 5 分钟节流的关键路径完整性巡检），**协议审计本身只告警、绝不阻断生产**（它是旁路；**别与"授权门禁"混为一谈** —— 授权门禁已按 V3.0.25 加严，见「软件授权铁律」一节）。**【V3.0.25 更新：型号打包的托管兜底已收口】** 之前 `PlcService.PackAsciiToRegisters` 里还留着一份托管兜底副本、**发布版也带着它** → 承诺打折。现已移到 `IrisVision/Services/PlcModelPackFallback.cs` 并**整个文件用 `#if DEBUG` 包住** → Release 编译期产出**零个类型**，发布产物里不存在第二份规则（**物理级收口，不是靠约定**）。Release 下 native 不可用（缺 dll/被隔离/被篡改）→ `WriteProductModel` 把**型号序号与型号区一起清 0**（fail-safe：宁可 PLC 读到空型号停线，也不按旧型号生产错货；只清型号区会形成"序号指向真实型号、字符串却是空的"半截状态，比彻底清 0 更难排查）。Debug 保留同口径兜底（研发机没编译 native 时仍能写型号），两条路径**逐字节一致**（回归用例持续比对）。**防回退两道断言**：源码级（`PlcService.cs` 不得再出现 `Encoding.ASCII.GetBytes`；兜底文件首行 `#if DEBUG`/末行 `#endif`；csproj 必须注册）+ **产物级**（发布链 `build-obfuscated.ps1` 扫未混淆 Release 版 exe 的元数据类型名，发现 `PlcModelPackFallback` 即中止发布，并**反向断言** `PackAsciiToRegisters` 必须存在以证明扫描有效）。**【诚实记录尚未下沉的缺口】** native 序号 25~30 只覆盖 **PLC 侧**六项（换算/型号打包/结果码/握手/封印），**S7-300 中转侧的条码（`String[18]` 头 + ASCII）与大端 REAL 编解码仍在托管**（`IrisVision/Utils/S7SignalCodec.cs` 的 `BuildBarcodeBytes`/`BuildReal`/`ParseReal`）——**"协议规则只在 native"这条承诺在 S7 侧尚未兑现**；下沉它要改共享库（新增 native 导出序号 31~34 + `KxNative`/`PlcProtocolNative` 绑定）并做 10 宿主跨宿主影响评估，属独立任务，**尚未做**（不要误以为已经下沉）。
**【V3.0.22 第三轮补充：发布链第 8.5 步「端到端通讯门禁」——用户"担心混淆把功能混坏"的正面回答】** ⑥ **门禁红线**：发布链在 `[8/9]` IL 探针与冒烟之后、打包之前，**新增 `[8.5/9]` 混淆产物端到端通讯门禁**（`run-e2e-obf.ps1 -S7Live -NG`，约 60 秒，**失败即中止打包**）。**为什么 IL 探针不够**：它只证明"方法没被写坏"，**证明不了"逻辑还是对的"**——V2.18.10 的事故形态正是"IL 全合法但协议行为全错"（S7 心跳全丢、连上即崩）。新门禁用 mock 全链路（汇川 Modbus 主站 + 扫码枪 + 双相机 + **mock S7-300/MES**）真跑一遍混淆产物，逐项断言寄存器值、DB1 字节、归档与报表。离线/无 python 机器可用 `-SkipE2E` 跳过，但**正式发布前必须补跑**。⑦ **S7/MES 真实链路测试盲区已补**（V3.0.22 之前 e2e 对 S7 中转**只测了故障路径**，"真连上 S7-300 后 DB1 里写了什么"从未被验证——而 MES 只读 DB1，写错一个字节=现场收不到数据；V2.18.7~V2.18.11 四个版本的现场事故全在这一段，却零自动化回归）。现在用 `python-snap7` 起真实 S7 协议的 mock S7-300 + mock MES 覆盖：条码 `String[18]`、判定**大端** REAL、三拍握手、**位隔离**（MES_heartbeat 不被上位机抹掉）、新件清零。**依赖 `pip install python-snap7`**（纯 wheel，无需编译）。⑧ **差分比对红线**：单跑混淆产物全绿**证明不了**"混淆没改行为"——若混淆把行为改成**另一个同样能通过断言的值**，单跑发现不了。`run-e2e-obf.ps1 -Diff` 让 Debug 与混淆版在**同一 mock 环境**跑同一流程，逐项比对相机指令序列/MES 取件/归档路径/报表内容/18 条日志锚点；**比对前必须归一化随机量**（SN 秒级时间戳、归档毫秒时间戳、日志耗时——不归一化会把随机量差异误报成行为差异，首版就报了 4 处假差异）。任一项不一致 → 退出码 1 → 发布阻断。**混淆范围 = 5 个模块同批混淆**：`IrisVision.exe` + `Kaleidoscope.Core.dll` / `Stores.dll` / `Security.dll` / `Hsl.dll`（库分层一并受保护）；**绝不混**：`Kaleidoscope.UI.WinForms.dll`（宿主 `UiRound`/`LoginForm.FindUserInputShell` 按控件类型名、`AppTheme` 按命名空间过滤，混淆会破坏约定）、第三方 dll（Newtonsoft.Json / NModbus / HslCommunication / System.Data.SQLite）与原生核 `KxSecurityNative.dll`——它们在 **`obfuscate-host.ps1` 断言通过之后**由 `build-obfuscated.ps1` 原样补拷（库脚本断言只扫 OutPath 顶层 `.dll/.exe` 三视图：ASCII + UTF-16LE U0/U1；敏感明文消失由 `-VerifyPlaintextGone` 20 项覆盖，`-RequireAscii` 保留 `IrisVision.Models`/`Kaleidoscope.Models`；不传 `-ForbidAscii`，P/Invoke 导入名与程序集名会误报）。**混淆豁免红线：`IrisVision.Models*` 与 `Kaleidoscope.Models*` 命名空间必须 SkipNamespace 跳过**——小驼峰 JSON 序列化属性名=appconfig.json 字段名，混淆属性名会让现场旧配置读不回、新配置字段错乱；**`IrisVision.Controls.OkNgBadge` 必须 SkipType**（`AppTheme.cs` 按 `FullName` 判断跳过上色）。新增/修改 P/Invoke（`DllImport`）必须显式写 `EntryPoint="..."`（混淆改方法名后默认按方法名找导出函数会 DllNotFound）。混淆版 PDB 失配不能断点，排查用 Debug 版 + 日志。**【V3.0.19 字符串加密恢复】**：Obfuscar 2.2.50 下 `HideStrings=true` 已实证不写坏 IL（5 模块 4997 个方法全量 `RuntimeHelpers.PrepareMethod` 通过、`BAD_METHODS=0`），故 `obfuscar.xml` 恢复字符串加密（IP/相机指令不再明文可搜）。**【V2.18.10 历史事故（仅旧版 2.2.010716）】**：旧版字符串加密曾向 8 个方法写入非法 IL，`S7RelayService.FullRewriteNoLock` 中招导致"连上即崩→断线重连死循环→MES 心跳全丢"，另含 DeveloperModeForm 6 个按钮闭包与 ReportForm.FillStationGrid；**改 `obfuscar.xml`、Skip 规则或升级混淆器后，必须跑 `tools/Check-ObfuscatedIl.ps1`（对 5 个混淆目标逐个全量 JIT）且 `BAD_METHODS=0` 才能发布**（`build-obfuscated.ps1` 已内置拦截，探针非 0 直接中止打包）；**"混淆版才复现、Debug/Release 未混淆版正常"的怪问题，先跑该探针，不要先怀疑网络/设备**。**【V2.18.71 现场事故红线（2026-12-12）：下拉/表格绑定绝不能写自定义类型的成员名字符串】**——`PointTableForm` 用 `List<自定义类>` 配 `DataGridViewComboBoxColumn.DisplayMember = "Display"`，发布版混淆把私有嵌套类属性名改名（类成 `a.H`），而成员名是**编译期字符串不跟着改**，DataGridView 按旧名反射 → 现场点【点位表…】立刻抛 `System.ArgumentException: 不存在名为 Display 的字段。`（Debug/Release 未混淆版永远复现不了）。**修法与后续口径**：这类绑定（`DisplayMember` / `ValueMember` / `DataPropertyName` / `PropertyGrid.SelectedObject` 之外的字符串成员名）**只许指向 `DataTable` 的列名**（运行期数据、不参与类型成员反射）或 **BCL 类型的成员**（`string`/`int` 等，属性名不会被混淆）；**绝不许指向主工程自定义类型（含私有嵌套类）的属性名**。同类隐患写新代码前先全局搜 `DisplayMember`/`ValueMember`/`DataPropertyName`/`DataSource =`。守门：`run-e2e-obf.ps1` **第 0 步**跑混淆产物反射探针 `scripts/PointTableProbe.cs`（按构造签名定位被改名的窗体并真实构造 + 校验 DataTable 契约，`PROBE-FAIL` 直接阻断发布），TestRunner ㉝ 组另有 15 条行为/契约/源码防回退断言。**改动混淆相关逻辑必须同步 `docs/IrisVision.md` 第八部分与 `AGENTS.md` 本节**。

## 铁律（违反即返工）

1. **文件编码 UTF-8**。禁止 `Add-Content`/`Out-File` 默认编码写中文（会成 GBK）。写文件用 write 工具；新增中文文件后自查：`[IO.File]::ReadAllText(path, UTF8).Contains("预期中文")` 要能命中。
2. **不提交运行时数据与机密**：`Config/*.json`（appconfig 等运行时生成）、`Logs/`、`bin/`、`obj/`、授权状态 `MainSetting\LicenseState.ini`、签发私钥 `LicenseSignKey.dat`/`*.plainkey` 一律 gitignore，绝不入库。
3. **改动后必须构建验证**（命令见下），禁止提交编译不过的代码。
4. **不主动 commit/push**，除非用户明确要求；提交前先 `git status` + `git diff` 确认只包含预期改动。
5. **代码注释要详细，让小白能看懂**：关键方法/流程/边界/配置依赖写清"做什么 + 为什么 + 怎么改"，杜绝 `i++ // 自增` 式废话。参考本仓库 `Services/ProductionCoordinator.cs` 与 `Models/AppConfig.cs` 头部注释风格。
6. **版本号默认只递增小版本**（用户未明确要求大版本时，V2.18.4 起强制）：新版本号 = `CHANGELOG.md` 顶部最新小节 +1 小版本（如 V2.18.3 → V2.18.4），**绝不自行跳大版本**（如 V2.19.0）；只有用户明确说"升大版本 / 发 V2.19.0"才跳。改版本时同步 CHANGELOG 小节、README badge/版本说明、`docs/IrisVision.md` 版本记录与代码注释，四处必须同号。

## 代码约定

- **屏幕适配（V2.18.42；V2.18.64 主窗体改无边框自绘标题栏，所有窗体强制）**：沿用全局 `AGENTS.md`
  的"WinForms 屏幕适配规范"三层模型（L1 窗体尺寸 / L2 容器布局 / L3 滚动兜底），本工程唯一入口 =
  `IrisVision/Utils/UiLayout.cs`（`ScaleFor` 纯函数 / `FitDialog` / `WindowedBounds` /
  `FillWorkingArea` / `ClampToScreen`；缩放区间 **0.80~1.25**、工作区四周留白 **2%**）。
  **五条红线**：① **所有弹窗必须在 `UiRound.MakeFormRound(this)` 之后**调
  `UiLayout.FitDialog(this)`（MakeFormRound 会补 32px 自绘标题栏，顺序反了设计基准算错）；
  ② **主窗体（V2.18.64 起 `FormBorderStyle=None` + 自绘 `KxTitleBar`）的"全屏"必须用
  `Bounds = 工作区`，绝不走 `WindowState.Maximized`**——无边框窗走系统最大化会盖住任务栏、
  把自绘标题栏顶出屏幕。`OnShown` 先 `Bounds = UiLayout.WindowedBounds(...)` 摆还原位置、
  再 `MaximizeToWorkArea()`；`MaximizeBox` 必须 `false` 防系统最大化，`WndProc` 同时把
  `SC_MAXIMIZE`（Win+↑ / Aero Snap）改走同一实现；**最大化/还原状态**记在 `_isMaximized`
  （`KxTitleBar.IsMaximizedProvider` 读它画"单矩形/双矩形"），Resize 后按"Bounds == 工作区"
  兜底校正。**禁止改回有边框 + `WindowState` 方案**（V2.18.44~63 的历史口径，已撤销）；
  ③ 新增窗体必须过全局规范的"新窗体检查清单"，
  至少验证 **1366×768** 与 **1920×1080** 两档（1024×768 / 2560×1440 作为兜底验证）；
  ④ 设计高 >900px 的窗体（当前 DeveloperModeForm）内容区必须有 `AutoScroll`，
  否则小屏压小后底部按钮点不到；
  ⑤ **标题栏这类"宽度会变"的布局必须响应式重排**（参考 `MainForm.RelayoutTitleBar`）：
  信息字段与操作按钮组按**设计器顺序从左往右连排**（按钮紧跟 NG/分隔线之后，**不要右对齐贴灯区**
  ——用户明确要求"这三个按钮不要靠右放置，按之前放置的位置来"）；宽度判断以状态灯区**实际左缘**
  为界（先 `PerformLayout` 再取 `Dock.Right` 的最小 `Left`，不要按 Width 累加）；空间不足时
  信息字段按优先级让位、**按钮组（V2.18.64 起只剩【结算本件】）永不隐藏**，每次重排从配置基线恢复。
  **设计尺寸基准**取 `FitDialog` 调用瞬间的 `ClientSize`（含自绘标题栏），**不要另存常量**——
  设计器改了尺寸常量不会同步，缩放比会算错（全局规范坑位 #12）。
  ⑥ **主窗体窗口化圆角（V3.0.0）**：无边框主窗体在窗口化（非最大化）时四角必须是圆角
  （半径 `UiRound.WindowCornerRadius = 12`），最大化时**必须把 `Region` 置 null** 走贴边直角
  ——带圆角最大化会露出桌面四角、像没铺满。唯一入口 = `UiRound.ApplyWindowCorners(Form,
  Func<bool> isMaximized, int radius)`（返回幂等 rebuild 委托，内部缓存 宽/高/是否最大化/半径）。
  **三条实现红线**：① `MainForm` 必须在 `MaximizeToWorkArea` / `RestoreWindowed` /
  `SyncMaximizedState` **末尾各显式调一次 rebuild**——`Bounds = 工作区` 触发的 `Resize`
  回调里 `_isMaximized` 还是旧值，只靠 Resize 会漏一拍（最大化残留圆角 / 还原没圆角）；
  ② 宿主仍遵守"圆角统一走 `UiRound`、不直接调库"的既有约定；③ 圆角 rebuild **不要挂进
  `ApplyTheme` 换肤链路**（换肤与窗口形状无关，挂进去会多出一次无谓重建）。
  回归锚点 = UiProbe ⑮-b 组（窗口化 Region 四角采样点在 Region 外 / 中心可见 / 最大化 Region=null /
  还原重建 / 重复 rebuild 幂等 + MainForm 源码三处调用防回退）。

- **主窗体自绘标题栏（V2.18.64，改主界面顶栏/按钮先读）**：原生 Windows 标题栏已删，
  顶部 = 库内 `KxTitleBar`（`_appTitleBar`，Dock=Top、`BarHeight=44`（V2.18.65）、`AutoHeight`、
  `SendToBack` 排最上）。**四条红线**：
  ① **`MaximizeBox=false` 必须保持**（否则 Win+↑/系统最大化会绕过自绘实现、盖任务栏）；
  ② **【登录】【设置】是 `KxIconButton` 图标按钮**（人像+Nod / 齿轮+Spin，库 V1.9.0），
  由 `KxTitleBar.AddHostItem` 加入 `HostArea`（右对齐在系统三钮左侧），尺寸按 `DeviceDpi` 在
  `LayoutAppTitleBarHostItems` 里算（运行时控件不吃设计器 AutoScale）；**别再改回文字胶囊按钮**
  （业务条被挤爆就是这个原因）。**【V3.0.3 观感口径（V2.18.65"太小、不醒目" → 库 V1.14.1 字体齿轮定稿）】**：
  **32px 壳 + E713 字体齿轮 16px（`GlyphRatio=0.6` 绘制框）+ 常态品牌蓝 `GlyphColor` +
  两钮间距 10px**，配合 `BarHeight=44`（44px 栏里 32px 圆上下各剩 6px）；`GlyphRatio` 是库属性
  （V1.11.2 起默认 0.75、越界夹到 0.2~0.9）。**不要**为了"再大点"把按钮做到与系统三钮等高
  （40px+ 会与关闭钮抢视线、挤掉标题文字），也**不要**改回深灰常态色（浅蓝栏上看着像装饰）；
  齿轮形态由字体轮廓保证（粗环 + 8 枚宽方齿 + 中心轴孔 = Windows 设置同款），
  **不要**为了"更粗"再手调 `GlyphFontSize` 或换回手工矢量（16px 下字体轮廓最稳）。
  ③ **登录状态表达 = 人像右侧等级文字 + ToolTip**（`RefreshLoginButtonState`；
  **V2.18.67 起不再画右下角绿点**——`BadgeVisible` 能力仍留在库内、本宿主不赋值，
  需要状态圆点的其它宿主照旧可用）：**等级文字（V2.18.66）= 库 V1.10.0 `ShowRoleText`**
  （`RoleText`=开发者/管理员/操作员，`RoleTone`=`Warn`/`Info`/`Muted`，
  颜色由 `ApplyLoginRoleTextColor` 按 `AppTheme` 刷，切主题/切语言自动刷新）。
  **仍不要往按钮上写账号名**——等级是身份信息，账号名只在 ToolTip 与登录菜单里；
  宽度必须由 `btnLogin.MeasureRoleLayout(side)` 现算（`LayoutAppTitleBarHostItems` 统一设
  `Size` 后 `PerformLayout`），**绝不能给按钮设死宽度**（切角色/切语言会截字）。
  **图标本体与等级文字同色**（库 `RoleGlyphColor` 默认跟随 `RoleTextColor`）：开发者=橙 /
  管理员=蓝 / 操作员=灰（V2.18.66 用户实拍要求"这个 Icon 的颜色也要同步变化"）；
  未登录时图标回到 `GlyphColor` 品牌蓝。若现场反馈操作员灰档像禁用入口，可给
  `RoleGlyphColor` 显式赋品牌蓝，恢复"图标恒蓝、只有文字变色"；
  ④ **标题栏配色由 `ApplyAppTitleBarTheme` 统一刷**（`GradientFrom/To` 同色=纯色底、
  `TitleColor`、`SystemButtonForeColor` 深色墨、`HostArea` 底色同步），换肤链路
  `ApplyTheme` 末尾必须有这一句——`AppTheme.ApplyTo` 会跳过 `Kaleidoscope.UI.WinForms` 命名空间，
  库控件不会被自动上色。**验证别用 `CopyFromScreen` 猜**：UiProbe ⑯ 组用 `DrawToBitmap` 取像素
  （深色墨/图标墨迹），smoke 用真实点击自绘最大化钮。
  ⑤ **两条库级坑（V2.18.65 探针坐实，改宿主布局必读）**：`AddHostItem` 会把每个控件的
  `Margin` **覆盖成 4px 左边距**——宿主只能在 `AddHostItem` **之后**设间距（`LayoutAppTitleBarHostItems`
  就是这么做的，设完必须 `PerformLayout()`）；且 **`form.Show()` 本身不触发 `KxTitleBar.OnLayout`**，
  隐藏时按钮 `Visible=false` 会让 `LayoutHostArea` 把 HostArea 停在 `栏高−12`（AddHostItem 那一轮
  算不到子控件高度），必须像 `OnShown` 那样**显式 `PerformLayout()`** 才会撑到按钮高并居中
  （探针首版就因少这一句误判"按钮被裁"）。
  ⑥ **双击切换全屏（V2.18.66，库 `KxTitleBar`）**：按下时只登记 `_dragPending` + 起点，
  鼠标移动超过 `SystemInformation.DragSize` 才进系统拖拽循环（`DragHostWindow`）——
  **别改回"按下立即 `WM_NCLBUTTONDOWN`"**（那会吞掉 `DoubleClick`，双击彻底失效）；
  `OnDoubleClick` → `MaximizeToggle` → `MainForm.ToggleMaximizeForTitleBar` 是唯一实现，
  宿主别再挂第二套；系统三钮仍按下立即响应，不受待定拖拽影响。

- 类/方法/属性 PascalCase；私有字段 `_camelCase`；接口前缀 `I`。
- 控件命名匈牙利前缀：`lbl`/`btn`/`txt`/`nud`/`cmb`/`pnl`/`grid`。
- **界面文件头注释必须带 ASCII 布局图**（`Views/*.cs`、`Dialogs/*.cs` 类 XML 注释里，用 `┌─┐│└┘` 画），框内标注控件名与关键交互点，必须与实际布局一致。AI 无法看图，全靠这张文本图。
- **串口/枚举配置值的存储约定**：停止位存字符串 `"1"`/`"15"`/`"2"`；校验位存标准枚举名 `None/Odd/Even/Mark/Space`。读写两端大小写兼容。参考 `Services/ScannerService.StopBitsFromString` / `ParityFromName`。
- **OK/NG 现场习惯（必须）**：**OK = 绿色、NG = 红色**（矩形框 + 文字同色），颜色名可在 `appconfig.json` 的 `display.okColorName/ngColorName` 里配。
- **用户系统与登录（V2.18.16，取代 V1.9.0/V1.12.0 的 admin/dev 双账号）**：账号表独立存 `Config\Users.ini`（`UserStore` 读写，`[Accounts] Count=N` + `AccountN.Name/Hash/Role`；运行时生成、`.gitignore` 已排除），**首次启动从 `SecurityConfig.AdminUser/AdminPasswordHash`、`DevUser/DevPasswordHash` 播种**——现场旧密码升级后照常可登录，之后账号表为唯一事实来源。三角色收口 `UserRoles`：`dev`（系统配置 + 软件调试/开发者模式 + 用户管理）、`user`（系统配置）、`operator`（仅登录标识身份）。**【设置】下拉菜单项按权限出项（V2.18.19，用户明确要求）**：`ShowAboutMenu` 现拼菜单，顺序=**系统配置**〔`CanOpenSystemConfig`：未启用登录校验时恒开〔旧行为〕；启用时仅 `LoginRole.Admin/Developer`〕→ **软件调试**〔`CanOpenDeveloperTools`：只认 `LoginRole.Developer`，不看登录校验开关；点击 `OpenDeveloperMode`〕→ 语言 → 主题 → 数据报表 → 软件授权。**点【系统配置】一律直弹 `SettingsForm`，不得再按角色分流跳开发者模式**（`OpenSettingsCore`）；菜单项弹出后到点击之间可能会话超时/切账号，`OpenSettings`/`OpenDeveloperMode` 都要按当前有效会话**再校验一次**（判据只认这两个 public static 纯函数，禁止另写角色比较；纯函数供 TestRunner ㉘ 直测）。**登录一次、会话保持**：`SecurityConfig.SessionTimeoutMinutes`（默认 30，0=本次运行不过期），会话只存内存、重启必须重新登录；时效判断统一走 `SessionPolicy.IsExpired`（纯函数，含"从未登录=过期、时钟回拨不踢人"边界，`MainForm.HasValidSession` 调用）。**密码只存 SHA-256、不存明文**；登录/改密/重置全走 `UserStore.Verify`/`SetPassword`，**界面禁止自行比对哈希**。记住密码按账号 DPAPI 加密存 `%LOCALAPPDATA%\IrisVision\`（`LoginStore`，`remembered_{账号}.dat` + `login.json`），登录任一账号会清掉**另一角色**的记住文件，防跨角色免密残留。主界面标题栏【登录】图标按钮（V2.18.64 起是 `KxIconButton`，不再显示账号名）：未登录点击弹 `LoginForm`；已登录时右下角亮绿点 + 右侧显示**等级文字**（V2.18.66，开发者=Warn 橙 / 管理员=Info 蓝 / 操作员=Muted 灰；账号名只在 ToolTip 与菜单里），点击弹菜单（切换账号 / 用户管理〔仅开发者〕/ 退出登录）。**【设置】→【系统配置】需登录且账号有权限；【设置】按钮与【软件授权】永不置灰（否则未激活进不去授权=死锁）**。
- **开发者账号 + 开发者模式（V1.12.0，V2.15.10 更名；V2.18.16 账号表独立）**：开发者账号在 `Config\Users.ini`（角色 `dev`，默认 `dev`/`dev123`，旧配置首次启动自动播种）。登录后【设置】下拉按权限出项（V2.18.19）：`dev` → 【系统配置】+【软件调试】（后者进开发者模式 DeveloperModeForm），`user` → 只出【系统配置】，`operator` → 两个入口都不出（仅登录标识身份）。**开发者模式窗体约定（必须遵守）**：① 只做通讯手动验证、不产生任何配置改动（**账号管理区例外，见 ④**）；② **复用主窗体传入的 `_plc`/`_cameras`/`_scanners` 实例、绝不新建 TcpClient/串口/连接**（内部 EnsureConnected 惰性建连缓存复用；扫码枪为设备主动推码，只订阅 `SerialNumberScanned` 事件收码、不重复 Open，可调 `SendTrigger()` 手动重发触发指令），关闭时不 Dispose 这些服务；③ 所有网络 IO 走后台线程 + SafeInvoke 回 UI（红线同 UI 禁 IO）；④ **账号管理（V2.15.10；V2.18.16 改读写 `UserStore`）**：窗体顶部"账号管理"区（grpAccount）表格列全部账号（密码只显示掩码），开发者可对任一账号【重置密码】——校验"新密码≥6位 + 两次一致"→ `UserStore.SetPassword` 只落 SHA-256 哈希 → `LoginStore.ClearPassword` 清该账号记住记录；**双击表格进 `UserManagerForm`**（新增/删除账号）；**除账号管理外本窗体仍不产生任何配置改动**。新增测试入口若需连设备，先找 MainForm 是否已有该服务实例，有了就传引用复用。**T2 取图存图（V1.12.24）**：`btnTriggerRead`（"触发+判定T2（取图存图）"）触发成功后复用主窗体传入的 `_imageStore` 与相机配置（`FtpUploadDir`）扫该相机 FTP 目录取最新 jpeg+iv4p → `picTestShot` 闪图 → `SaveImageFilePair` 存进主窗体配置存图目录（**点位固定 1**、判定 OK/NG、打开窗体时 SN 快照），结果/路径进日志；点 T1 只验证触发链路不取图存图。**【西门子 PLC 测试页（V2.18.6，改前必读）】**窗体已改 `TabControl` 两页：页1【汇川 PLC / 设备】=原五区（账号管理/相机/扫码枪/汇川 PLC，`AutoScroll`，坐标不变），页2【西门子 PLC（MES 中转）】=S7-300 单点发信号；`grpLog` 固定在窗体底部、两页共享（`Bottom|Left|Right`），**切页不得丢日志**。**【V2.18.46 布局口径（改尺寸先读）】**：账号表 `dgvAccounts` 用 **`AutoSizeColumnsMode=Fill`**——DataGridView 的**列宽是固定像素、不随 `Control.Scale` 缩放**，0.8 倍窗口下 4 列合计 720 > 表格 589 会出横向滚动条并吃掉一行高度（第二个账号被切半）；表高 150（三个内置账号 admin/dev/Operator 一屏可见，原 78 只能看 2 行）；窗体宽 840 / `tabMain` 816 / 页签 808 是为竖直滚动条留余量（分组 768+左偏移 8 > 可视 771 会让页1 多一条横向滚动条）。回归锚点 = UiProbe ⑫ 组。S7 页红线：① **复用 MainForm 传入的 `_s7Relay`（`S7RelayService`）实例，绝不 `new SiemensS7Net` 直连**——测试必须是正式链路（同一连接/同一把锁/同一"失败→断连→指数退避"）；② 读写只走 `SuspendBackgroundWrite` / `EnsureConnectedForTest` / `TestRead` / `TestWrite` 四个测试接口，不暴露裸连接；③ **测试手发信号前必须暂停后台自动写入**（否则正式写线程每 200ms 重写心跳/队列把手发值覆盖），心跳翻转开始自动勾选暂停、**关闭窗体 `OnFormClosed` 必须复位 `SuspendBackgroundWrite=false` 并停两个定时器**（暂停期间 SN/判定仍进缓存与队列不丢件）；④ 全部 S7 IO 走 `Task.Run` + `SafeInvoke`（UI 禁 IO），状态灯用 `Forms.Timer` 只读 `IsConnected`（1s，无 IO），心跳翻转用 `System.Threading.Timer` + `Interlocked` 重入令牌（网络慢跳本轮、失败自动停）；⑤ 信号字节组装**只调 `Utils/S7SignalCodec`**（**布尔走 `BuildBooleanBit`/`ParseBooleanBit` 按位**、条码 `BuildBarcodeBytes` 按 S7 `String[N]`（2 字节头+ASCII，默认 20 字节）、Result `BuildReal` 4 字节大端），禁止窗体各写一套；⑥ 预置 6 信号偏移与 4 个位号**取自 `S7RelayConfig`**（跟随现场配置），不得写死 4200/8400 一套；⑦ 写按钮后**自动读回一次**并在日志/表格显示字节，便于现场对照 MES。
- **扫码枪触发指令（V1.12.1，基恩士 SR 无协议）**：Tcp 模式下扫码枪**不是连上就回数据**，上位机须先发一条打开激光/开始读取的指令（`ScanConfig.TriggerCommand`，默认 `LON`）才读码。`ScannerTcpService.TryConnect` **V3.0.11 起连接/重连成功不再自动发送 LON**（避免重连触发送回旧码），触发指令改由协调器统一控制（`BeginScanChannel` 受理时发、等码期连接恢复补发、读码失败重试时发；发送时自动补 `\r\n` 帧结束符），配置留空则不发送。`IScanner.SendTrigger()` 供界面手动重发。串口扫码枪上电即读码、无需触发（串口实现 SendTrigger 为空操作）。**默认 TCP 而非串口（V2.13.8，现场基恩士=TCP/IP）**：`ScanConfig.Mode` 默认值=`"Tcp"`，只要没显式配 `"Serial"`（设置页串口表）一律走 TCP 实现；`ConfigStore.ApplyDefaults` 对 `scanners` 为 null **或空列表**都兜底一台启用 TCP 枪（`19.87.6.100:9004/LON`，与设置页 TCP 模板行一致）——排查"Test-NetConnection 通但程序不连扫码枪/测试页无扫码枪选项"先查这两处。**读码失败文本过滤（V2.14.30，重要）**：基恩士 SR 无协议模式读码失败会把错误字符串（`ERROR`/`ER,READ,00`/`NG`）当条码推送，收码层按 `ScanConfig.IgnoreScanTexts` 名单（**V3.0.11 起默认 `ERROR*,ERR,NG,NOREAD`**——旧精确项 `ERROR` 拦不住 `ERROR::0%:0`；`ConfigStore.MigrateScanIgnoreTexts` 自动迁移旧默认配置，自定义/空名单不动；逗号/中文逗号/分号/顿号分隔，忽略大小写，`*` 结尾=前缀匹配，`IsIgnoredScanText`）+ `ScanConfig.IsPlausibleSerialText`（可见 ASCII、无空白、1~64 字符）过滤：命中即**不触发 `SerialNumberScanned`**（序列号框/协调器都收不到、不存 `{SN}=ERROR` 脏目录），改触发 `IScanner.ScanFailed` 事件 → 协调器 `OnScannerFail` **只登记 `_scanFailPending`（V3.0.11：读码线程不得直接发 LON/累加次数）**，轮询线程 `StepScanChannel` 按 `ScanRetryIntervalMs=1500ms` 真正间隔重发 LON 重试（最多3次；旧实现间隔常量没生效），重试耗尽才置 `_serialErrorSeen` → StepScanChannel 写 2 通知 PLC（**首次 ERROR 不再立即写 2，瞬时读码失败可自愈**；真码 `_serialReceived` 仍优先；事件 hook/unhook 在 AttachScanners 成对维护）。**扫码结果"2=死等补录"协议（V2.14.33，PLC 侧已配合）**：产品必须有 SN，PLC 拿到 40004=2 会**死等人工补录**——不复位请求、不判 NG，直到上位机把 2 覆盖成 1 才走 OK 流程。`StepScanChannel` 步骤1（等 PLC 复位）里检查 `_scanResultWritten==2 && _serialReceived`（操作员补录完成，`SetManualSerial` 置位）→ 立即 `WriteScanResult(1)` 覆盖，否则 PLC 永远等不到 1 流程卡死（V2.14.33 修复前的根因：补录只置标志、没改写结果寄存器）。**弹窗提醒（V2.14.32，UI 职责分离；V3.0.11 改协调器事件驱动）**：协调器在读完结果 2 写成功后触发 `ScanFailedManualEntry` → MainForm `OnScanFailedManualEntry` 切回 UI 线程弹 `ScannerFailForm`（外观对齐 LoginForm：蓝横幅+白面板+【人工补录】蓝主按钮/【稍后处理】白次按钮）；**禁止再订阅 `sc.ScanFailed += OnScannerFailPrompt` 弹窗**（旧逻辑在重试阶段、结果还没写 2 就弹并谎报"结果已写 2"）；【人工补录】返回 OK 顺手调 `PromptManualSerial()` 接手本件；【稍后处理】**不是放行本件**（PLC 死等 2），操作员稍后经主界面【人工补录】按钮补录、协调器覆盖成 1 流程才继续。**弹窗只做"人看的提醒"，绝不参与业务判定（业务判定仍是协调器那套）**；**必须节流**：`_lastScannerFailPromptUtc` 记上次真实弹窗时刻，`ScannerFailPromptThrottle(30s)` 内重复失败只进日志不再弹（持续坏枪防刷屏）。**今日不再提醒（同版本增强）**：弹窗内 `chkMuteToday` 复选框勾选后，MainForm 记 `_scannerFailMuteDate=DateTime.Today`，当日后续失败一律不再弹（跨弹窗实例全局生效、次日自动恢复，业务判定与日志照常）——改弹窗逻辑先想"UI 屏蔽"与"业务判定"两层要分离。**读到真码自动关闭（V2.14.48；V3.0.11 加 acceptSerials 门控）**：`ScannerFailForm` 弹窗与 `SerialInputForm` 补录框构造可选参数 `scanners`（`IEnumerable<IScanner>`）与 `acceptSerials`（`Func<bool>`，MainForm 传协调器 `IsWaitingForSerial` 判断）——打开期间订阅每台枪的 `SerialNumberScanned`，读到真码且门控通过才自动以"非 OK"语义关闭（不触发人工补录流程）；空闲期旧码不误关窗口；**订阅/退订必须成对维护**（`FormClosed` 退订防泄漏）、`_autoClosed` 标志防连续推码重复关闭、事件在工作线程触发须 `BeginInvoke` 回 UI 线程（模态 `ShowDialog` 的消息循环会处理）。设置窗体扫码枪 TCP/串口表均有"忽略文本"列。改动扫码枪通讯必须同步 `docs/IrisVision.md` 的"扫码枪"章节与默认配置。
- **扫码枪收码门控与清码时机（V3.0.10 / V3.0.11，2026-12-21；改 OnScannerCode / BeginScanChannel / StepScanChannel / MainForm 收码显示前必读）**：
  现场读码器 TCP 重连会读回上一件旧码（日志多次实锤），曾造成"界面/MES 还是旧码"。
  现行红线：① 只读状态 `IsWaitingForSerial = _activeCh == ChScan && ((_chStep == 0 && _scanAccepting) || _scanResultWritten == 2)`
  （`_scanAccepting` 为 V3.0.11 新增独立等码门控；`IsWaitingForManualEntry = _activeCh == ChScan && _chStep == 1 && _scanResultWritten == 2`）——
  `OnScannerCode` 与 `OnScannerFail` **只在该状态受理**；空闲期/已出结果 1 等复位期推码一律忽略（不置 `_serialReceived`、
  不改 `LatestSerialNumber`、不自动重发 LON 重试/不置失败）。
  ② `OnScannerCode` 顺序**必须先同步写 `LatestSerialNumber = code`、`_serialFromScanner = true`、`_serialArrivedUtc = Now`，
  最后才置 volatile `_serialReceived = true`**（全部在 `_serialLock` 内并锁内二次确认 `IsWaitingForSerial`；禁止把 SN 写入留在 UI 线程异步做）。
  ③ `_serialFromScanner`（V3.0.11 改 volatile）区分来源：`SetManualSerial` 置 false（人工输入保留 `ScanCodeKeepMs`=2s 码时间窗，日志"残留手动输入码"）；
  `BeginScanChannel` 对扫码枪残留一律清（`if (_serialFromScanner) {...}`）**且先清残留再开 `_scanAccepting` 门控**；
  ㊳ 组要求的字面 `_plc.WriteScanResult(0);`、`_scanResultWritten = 0;`、`_scanResultWriteUtc = default(DateTime);` 必须保留。
  ④ `StepScanChannel` 步骤0 在 `_serialLock` 内"取快照 `sn = LatestSerialNumber ?? ""` + 清 `_serialReceived`/来源 + 置 `_scanAccepting=false`"
  一次完成（取到码即关门控，写结果期间来的码一律拒收）；四条写结果分支 SN 只用该局部快照，禁止多次读 `LatestSerialNumber`。
  ⑤ `MainForm.OnSerialScanned` 用 `IsWaitingForSerial && ScanConfig.IsPlausibleSerialText(code)` 快照；**UI 分支不得再写 `_coordinator.LatestSerialNumber`**
  （V3.0.11 删除该异步回写，防多码串号）；未受理只显示 `未受理 · 码`（橙棕警示色）+ Warn；新件开始 `OnRoundStarted` 清空 `lblSerial` 与 `_lastUnacceptedCode`。
  ⑥ `DoCameraShot` 开头快照 `serialAtShot = LatestSerialNumber` 并全程用于取图/归档/窗口 SN；`SetManualSerial` 返回 bool、限空闲或等码/等补录阶段、校验 `IsPlausibleSerialText`；人工补录弹窗再拦忽略名单。
  ⑦ `PlcService.WriteScanResult` 写入审计（写前→写入→立即回读 + 一次性原因 `SetNextScanResultReason`，无参重载保留给字面量调用点）与 ~2s 延迟回读确认/异常保持
  （Timer 在 `EnsureConnected`/`ResetConnection`/`Dispose` 由 `CancelScanAudit()` 取消；**不改协议、不改写入时机**）。
  ⑧ 现场排查提示：读码器频繁断线重连属链路/读码器侧（可跑 `IrisVision\tools\Test-ScannerStability.ps1` 实测）；`ERROR::0%:0` 已由默认 `ERROR*` 拦截（旧配置自动迁移）。
  回归锚点 = TestRunner ㊴ 组 `TestScanAuditAndDisplay`、④ 组 `TestScanFilter`、`TestConfigModel` 迁移断言；`run-all.ps1 -Module plc` / `scan` 均含相关组。
- **UI 线程禁做网络 IO（V1.0.1 血泪）**：轮询/连接/读写 PLC 与相机一律放后台线程（`System.Threading.Timer`），TCP 连接必须 `BeginConnect + WaitOne` 强制超时。禁止在 UI 线程同步 `TcpClient.Connect` 或 `ReadHoldingRegisters`——对不可达 IP 会冻结整个界面（表现为"点按钮半天才响应"）。
- **连接状态读取属性必须无锁（V2.18.31 血泪）**：`IsOpen` 这类"UI 高频读取的状态属性"**禁止 `lock` 后再读 `TcpClient.Connected`**——后台 Worker 线程是**持着锁做 `TryConnect` 的**（不可达 IP 最长 2s），UI 读一次状态就被排队拖住（开发者模式窗体打开实测 913ms，其中 **867ms** 卡在扫码枪 `IsOpen` 等锁）。统一返回由 `SetConnected` 在连接/断流两边沿维护的 `volatile _connected` 缓存（语义等价且比 `TcpClient.Connected` 更可靠）；**任何可能阻塞 >1ms 的调用都不许进这类属性**。新增设备服务时照此办理。
- **显示链路图片一律后台解码 + 缩略图（V2.13.2 血泪）**：禁止在 UI 线程同步"读盘 + GDI+ 解码 + 向 PictureBox 给全尺寸大图"——基恩士原图可达 2592×1944，每次刷新都卡界面。显示图片必须：① 走 `ProductionCoordinator.LoadThumbnailSafe`（`FileShare.ReadWrite` + 等比降采样到最大边 1280；**V3.0.12 提速：`Image.FromStream(fs,false,false)` + `HighQualityBilinear` + `CompositingQuality.HighSpeed` + `PixelFormat.Format32bppPArgb`，实测 ~150ms→~68ms/张（2.2×），勿改回 `HighQualityBicubic`**；`CameraDisplayControl` 的 PictureBox 反射开 `DoubleBuffered=true`）把解码/缩放放到后台线程（如 `Task.Factory.StartNew`），完成后把小图 `BeginInvoke` 回 UI 赋值；② 计数/标题等轻量更新与图片加载分开投递（图片加载不得拖慢写回 PLC 结果的协调器线程）；③ 窗口被重建/关窗竞态时原地 `Dispose` 新加载的缩略图防句柄泄漏。**显示不等归档（同版本）**：FTP 取图时"jpeg 一到 FTP 目录 → 显示"与"归档复制（含 iv4p）+ 删 FTP 源"解耦——协调器在 `SaveImageFilePair` 之前就用 `LoadThumbnailSafe(jpeg)` 提前加载内存预览图塞进 `WindowData.PreviewImage` 随事件带走，UI 直接赋值；预览失败回退按 `ImagePath`（归档副本）后台加载。别再让显示等 iv4p 复制/重试。相机取图/归档本身仍走既有后台链路，别为显示去改归档逻辑。**半截文件防丢图（V2.14.49 血泪）**：jpeg 由 watcher Created 事件唤来（"先建文件再写入"），事件到达时文件可能**仍半截**，GDI+ 解码必失败——此时 UI 回退也救不回（回退用 `ImagePath`=FTP 源 jpeg 路径，归档成功后立即被删）。**后台补发（不阻塞节拍）**：预览加载只试一次、失败【不】在协调器同步等待（同步 Sleep 会拖慢 `_taskDone`→通道释放→下一拍受理）；改为显示事件照抛（计数/徽标照常）→ 归档 → 归档成功后后台 Task 读【完整归档副本】（补等 iv4p 后才归档，jpeg 已写完）解码补发新事件 `DisplayImageAvailable(windowIndex, thumb, isOk, seqNo)`（只更新窗口图/徽标、不重复计数；换代检查 `_disposed` + 订阅者空判，无则 Dispose 缩略图），UI 侧 `OnDisplayImageAvailable` BeginInvoke 回 UI 更新、窗口重建则 Dispose。让 UI 永远走内存预览图路径、不依赖会被删除的源文件。**【V3.0.5 两条显示守卫（现场"1 号窗口有拍照、有归档，就是不显示图"的根治）】**：① **任何显示路径拿到 `null` 图一律不投递**——`OnInspectionFinished` 回退 Task 解码失败（jpeg 半截/源已被删）时**绝不 `BeginInvoke(ApplyResultImage, …, null)`**，因为 `ApplyResultImage` 会 `w.SetImage(null)` 把补发 Task 刚显示好的图清空（旧实现全程零日志，最难排查）；② **`seqNo` = 该窗口本次拍照的递增序号，UI 侧 `_windowShownSeq` 记"已显示最大序号"，小于等于它的投递一律丢弃并 Dispose**（挡"上一拍补发晚到、覆盖新拍"）；`_windowShownSeq` 只在协调器重建（`SubscribeCoordinatorEvents`）时清空，**绝不要在 `OnRoundStarted` 清**——保留旧序号才能挡住"上一轮补发晚到"。回归锚点 = TestRunner `TestLogAndDisplaySeq`（源码四锚点）。
- **显示窗口矩阵用 TableLayoutPanel 百分比等分**：窗口数量由 `display.rows/columns` 配置，所有窗口尺寸由容器等分自动保持一致，禁止写死像素布局。**V2.14 起矩阵外层包 `pnlWindowScroll`（AutoScroll=true）滚动宿主；V2.14.15 起"铺满/滚动"判定阈值按显示区高度动态算**：`MainForm.ApplyGridScrollLayout` 每行最小高度 = 显示区高/10（下限 60px），因设置窗体行数上限 10，**行数 ≤10 恒走铺满（行高=显示区高/行数，与自适应铺满效果一致，"设置几行就几行平分显示区"）**；仅行数 >10（如手填列太少自动补行、极端窗口数）才切"滚动模式"（grid Dock=Top + 定高，右侧出竖直滚动条、滚轮/滑块翻看，标题栏/状态栏不随滚动）。**列数两种模式统一上限 7**（自适应天然 ≤7；非自适 `SettingsForm.nudCols.Maximum=7`，`DisplayConfig.ResolveLayout` 非自适应分支再钳位 `Math.Min(7,manualCols)` 双保险）。改动主窗体网格必须先过这套"铺满/滚动"判定。
- **显示窗口矩阵统一模型（V2.12.1，取代并合并 V2.12.0"自适应"；V2.14 改自适应铺排规则；V2.14.18 非自适窗口总数=行×列；V2.18.32 加额外窗口）**：
  **窗口总数 = `DisplayConfig.ResolveLayout(cameras, model, autoFit, rows, columns, extraWindows).windowCount`（全链路统一唯一口径，
  主窗体 BuildWindowGrid / 设置页预览 / 协调器 / WindowPointForm / ConfigStore 对齐共用，禁止各层各写一套）**：
  **V2.18.32 定稿口径 = max(旧口径, 点位数 + extraWindows)**——`extraWindows` 按型号存
  `ModelWindowPointMap.ExtraWindows`（【窗口/点位配置…】底部【增加窗口】写入，点确定才生效；
  `DisplayConfig.ExtraWindowsFor(maps, model)` 按型号查、缺表/脏值返回 0）。自适应 = 点位数 + extra；
  **非自适 = max(手填行×列, 点位数 + extra)**（放不下点位自动补行、**尾部不满的整行空格不建窗**，
  保证【增加窗口】精确 +N；旧配置"行×列空窗口"由 max 语义保住、窗口数不缩水）。
  **点位不够多出的格子 = 【空窗口】（映射 null 条目）**——主界面照样建窗占满显示区、只是不接图，
  不是"点数少就留空白"；**【增加窗口】新增的窗口默认就是空窗口**，双击格子即可分配点位/程序号。
  各型号点位不同（V3.0.0 定稿：U171-A=上17+下4=21〔3×7〕、Z121-A/C=上13+下3=16〔4×4〕、
  Z121-B=上12+下3=15〔3×5〕；V3.0.0 从 Z121 默认表移除无程序点位——A/C 去 12/14/15/16/17、B 再去 8），每个型号按自身点数算窗口总数/空窗口位置。
  **自适应自动铺排（V2.14）**=列最多 7，遍历列 1..min(7,总数)、行=ceil(总数/列)，取"行列和最小、并列列多者优先"
  ——效果接近方形、缺格集中在最后一行且最少、窗口尽量放大占满（1→1×1、2→1×2、3→1×3、4→2×2、5→2×3、
  6→2×3、7→2×4、28→4×7），`AutoFitCameraStarts` 返回各相机窗口起始序号
  （"前上相机后下相机"分组），主窗体 BuildWindowGrid / 设置页预览 / 协调器 / WindowPointForm **共用同一套
  计算，禁止各层再各写一套**。**勾选"自适应"只决定行列是否自动算**：`AutoFit=true` 时行/列输入框置灰
  （行列按上述规则自动铺排）；不勾时手填行×列参与计算、**最终窗口总数仍取 max(行×列, 点位数+额外窗口数)**（V2.18.32 起），两模式区别只在
  "行列怎么来"。**空窗口约定（V2.14.18；V2.18.32 扩展）**：默认铺排 = `ResolveWindowPointMap(cameras, windowCount, model, maps)`
  前 N（=点位数）张按"前上相机后下相机"填 `WindowPointItem`、**尾部 null=空窗口**；空窗口可**拖入点位**
  （V2.18.21 起由【交换位置】两击模式改为鼠标拖拽，含空↔空无效果），**V2.18.32 起也可双击空窗口
  在【窗口N】弹窗里直接选点位/程序号**，**空窗口不能禁用**（不显示右上角圆钮、右键也被拦下），按型号的 `ModelWindowPointMap.Enabled`/WindowStationMap/WindowPointMaps 全部按窗口总数
  占位对齐；空窗口不参与协调器 PLC 轮询/点位匹配（null 条目天然跳过）。**存图点位统一 = 相机点位号（StationNo）**（上下相机各自从 1 起会重复，靠
  ImageStore 归档子目录 **`{相机}` 层隔开**——`SubDirs` 默认含 `{相机}`，旧配置加载自动补，绝不拿
   WindowStationMap/windowIndex 当存图点位）；手动点位编辑（拖拽换位/恢复默认）在 WindowPointForm
  里两种模式**都可编辑（V2.13 恢复）**：结果按型号分表存 `DisplayConfig.WindowPointMaps`
   （`WindowPointItem{CameraId,StationNo}`（V2.13.5 起，此前 V2.13 为 `CameraIndex` 列表下标），
   默认=前上相机后下相机铺排、不编辑行为与旧版零差异；
  `ResolveWindowPointMap` 按型号查表、长度≠窗口总数时回退默认；`ConfigStore.EnsureWindowPointMaps`
  加载/保存自动对齐）。**换点位规则（V2.18.32 定稿，两条路）**：① **拖拽**——把方块拖到目标窗口松手即交换
  （V2.18.25 删除【编辑点位】按钮、V2.18.27 删除"双击第 1 行改点位"入口）；② **双击整格（右上圆钮除外）
  弹【窗口N】编辑弹窗**（V2.18.32 双下拉；**V2.18.37 起改为双环"光环转盘"**：顶部胶囊选相机、
  外环转点位、内环转程序号、点中心大数字可手输 1~9999 新点位，见 `Views/PointWheelForm.cs`）；选中已占用点位
  = 两窗口交换点位（禁用状态随点位迁移，与拖拽同语义）。**V2.18.25/V2.18.27 删除的两个旧入口
  （`EditProgramForWindow` 只改程序号 / `EditPointForWindow` 只改点位）已被 `EditWindowPoint` 取代，
  别再加回来**；同"相机+点位"仍只对应一个窗口，`ProductionCoordinator.TryResolveActiveWindow`
  据此反查唯一窗口）；**拖拽换位任意两窗口可互换（含跨相机，V2.13.1 放开；V2.18.21 起入口=按住点位方块拖到目标格松手）**——窗口↔点位映射本来就是
   "归属相机+点位号"二元组（`WindowPointItem{CameraId,StationNo}`），上相机·点位3 与下相机·点位3
  是不同点位，反查键=(相机,点位) 在两窗口互换后仍唯一（值集合不变），故跨相机交换不会让反查混乱；
  交换只改"窗口↔点位"对应（写回 WindowPointMaps），**不改各相机点位表/程序映射 ModelStationPrograms**；
  恢复默认=重置该型号出厂铺排+全部窗口重新启用。
  **禁用状态跟随点位迁移（V2.14.20）**：拖拽换位（SwapCells）时，**禁用标志 `_enabled[a]/_enabled[b]` 必须随点位条目一起互换**——禁用语义="该窗口对应的点位停了"，
  点位搬到哪扇窗、禁用就跟到哪扇窗，绝不能互换后禁用还留在旧窗口（否则旧窗口换来的点位照常拍、
  新窗口搬入的被禁点位却还在跑）。存储层就是当前型号 `ModelWindowPointMap.Enabled`（V3.0.0 起按型号存储、与 Points 同长
  对齐，交换时成对搬移即等效"禁用跟点位走"；交换带下标越界防御。
  **【V3.0.0 窗口禁用按型号存储（改前必读）】**：唯一存储 = `DisplayConfig.WindowPointMaps[].enabled`
  （`ModelWindowPointMap.Enabled`，`List<bool>` 与 Points 同长），读取统一走纯函数
  `DisplayConfig.ResolveWindowEnabled(maps, model, windowCount)`——型号表优先 → 无表/空=全 true，
  **不足补 true、超长截断**（窗口数会因增加窗口/点位增删变化，严格相等会让刚禁用的窗口整列失效）。
  **旧全局 `DisplayConfig.WindowEnabled` 与其迁移/对齐逻辑已彻底删除**（V3.0.0，用户明确"没上线、
  不用兼容"）：`WindowPointForm` 构造不再收全局启用列表、`EnsureWindowPointMaps` 不再对齐它；
  主窗体建窗 / 协调器跳过判定 / 设置页预览全部走 `ResolveWindowEnabled`。
  `WindowPointForm` 用按型号编辑副本 `_enabledEdits` + `_enabledTouched`：切型号换指向（A 的禁用不串到 B），
  点【确定】**只写真正按过启用圆钮的型号**（只切型号看一眼不写配置，与 `_extraTouched` 同一口径），
  从未编辑的型号不凭空写 `enabled` 数组。回归锚点 = TestRunner `ResolveWindowEnabled` 五条 +
  `EnsureWindowPointMaps` 三条、UiProbe ⑱ 组 11 条。
  **格子高亮四态配色（V2.14.21 三态 → V2.18.21 四态，UI 视觉约定）**：WindowPointForm 的格子（`Controls/WindowSlotCell.cs`）有四种高亮状态、互不混淆——
  普通选中=浅黄（`SelectedColor`，单击选中的提示高亮；V2.18.28 起底部禁用按钮已删、不再用于按钮定位）、拖拽中悬停的目标格=天蓝（`DropTargetColor`）、
  交换完成（拖拽换位 SwapCells）后参与互换的两扇窗=绿色（`SwapDoneColor`，现场 OK=绿
  成功语义）以 80ms 呼吸脉冲显示约 1.6s 后熄灭（`_swapFlash` + `_flashTimer`，FormClosed 手动 Dispose 防句柄泄漏）、
  拖拽源格=方块留空（V2.18.26：方块已被拿起来、原位不画）。
  高亮判定统一走 `EmphasisFor`（优先级：交换完成绿 > 拖拽目标天蓝 > 普通选中浅黄），渲染统一走
  `RefreshCells` + `WindowSlotCell.ApplyState`；**被禁用的格子高亮时保持灰底、只加同色粗边框，绝不能换底色**（否则丢失
  "已禁用"视觉语义）。改高亮渲染先读这两处，禁止各分支各写一套。
  **拖拽换位实现红线（V2.18.21，改拖拽先读）**：不用原生 DragDrop，用手工状态机
  （`MouseDown/MouseMove/MouseUp` + `Capture` + 顶层 ghost `Panel`）：① 超 4px 阈值才进入拖拽，
  未超阈值松手 = 单击选中（V2.18.28 起禁用入口是右上角圆钮/右键，单击不再承担按钮定位）；② `EndDrag` **必须先把
  `_dragging=false` 再释放 `Capture`**——`Capture=false` 会同步触发 `MouseCaptureChanged`，
  顺序反了会重复收尾（ghost 二次 Dispose/状态错乱），`MouseUp` 里也是先 `EndDrag` 再释放；
  ③ ghost 是窗体顶层 `Panel`（不参与命中测试），位置用 `PointToClient` 换算、**从源胶囊原位浮起并保持
  "抓取偏移"跟手平移**（V2.18.23，`_dragGrabOffset`：鼠标移多少幽灵移多少，禁止回到"固定钉在鼠标右下/左上"，
  否则一按下就瞬移、手感像点位被甩出去；初始位置对齐源胶囊、中心同心，`AnchorGhostToSource` 统一入口）；
  ④ Esc / 松手在空白处 = 取消（不调用 SwapCells，点位零改动），并置 `_suppressNextClick` 吞掉随后的单击；
  ⑤ 落点必须是不同格且该格不是空↔空（空↔空无效果），交换一律走 `SwapCells`（禁用状态跟随点位迁移的唯一实现）。
  **提示系统 = 事件式浮层（V2.18.29 定稿，取代 V2.18.21 的"常驻标签 + ToolTip"两层）**：用户明确要求
  "红框里的文字说明去掉、页面 ToolTip 也去掉，显示的东西太多了看着烦"。现状红线：
  ① **`lblHint`、`_cellTip`、`HintDefaultText`/`HintDetailText`/`ApplyHintHeightForLanguage` 全部已删除，
  不要加回来**——页面平时零文字，也不占布局高度（客户区 454 → 406）；
  ② 提示改走 `ShowHint(text, durationMs)` 浮层（`HintToast`，自绘圆角药丸，**先以窗体中心居中、再夹进
  底部按钮行空档**——空档 =【数量】框右边 →【确定】左边，绝不压按钮）；**只在动作发生那一刻出现**：打开窗体引导 4.2s（V2.18.32 起文案
  "双击格子编辑 · 拖方块换位"）、增加窗口/交换/禁用/恢复默认后各浮一句结果 3.2s 自动消失；拖动过程**不写任何文字**
  （方块跟手 + 目标格天蓝呼吸 + 源格留空已足够，别再加"正在拖到窗口 N"之类）；
  **【V2.18.35 恢复默认移到型号行右侧（用户："放在弹窗右上角红框位置，让下方 toast 尽量居中"）】**：
  `btnReset` 从底部最左（20,360）移到型号行右侧（730,14，右缘与矩阵右缘 840 对齐、与 `cmbModel` 垂直居中）；
  底部左侧只剩【增加窗口】+【数量】（整体左移 110px，结束于 x≈236），空档 248~630 中心 ≈439 与窗体中心 430
  基本重合——**toast 的 ShowHint 定位已改为"居中优先、夹紧避让"**，不要再改回"贴着左侧控件往右排"
  （那会让提示重心偏左，就是用户这次要修的问题）；
  **配色红线（V2.18.30，用户："toast 换个颜色或设计一个高亮的颜色，现在不醒目、用户注意不到就消失了"）**：
  `HintToast` 固定 **品牌蓝实底 `AppTheme.PrimaryBlue` + 纯白加粗字（9.5pt Bold）+ 深蓝描边**，
  浅色/深色主题同款——**不要再改回"淡蓝底 + 深蓝细字"**（与白底窗体融为一体，实拍坐实几乎看不见）；
  显示时长也由 2.2s 提到 3.2s（引导 4.2s），改时长先想"用户要来得及读完一句话"；
  ③ 空窗口右键的 MessageBox 提示属于业务拦下，**不属于"页面 tooltip"**，保留。
  **丝滑拖拽四项（V2.18.29，用户："鼠标拖动方块时速度快会出现拖影，要丝滑流畅"）**：
  ① 窗体 `DoubleBuffered = true` + `CreateParams` 加 `WS_EX_COMPOSITED (0x02000000)` 离屏合成（防子控件移动残影）；
  ② `UpdateDropTarget` **只刷"旧目标格 + 新目标格"两格**（`RefreshCellAt`/`RefreshOneCell`）——
  旧实现每划过一格就整矩阵 `RefreshCells()` 刷新 20~30 个自绘格，是拖影主因，**别再改回全量刷新**；
  ③ `DragGhostPanel` 透明背景（`SupportsTransparentBackColor` + `BackColor = Transparent`）+ 绘制资源缓存
  （GraphicsPath/Brush/Pen 按尺寸与主题缓存，`OnResize` 重建；每帧 new 一堆 GDI+ 对象会让幽灵跟不上手）；
  ④ `MoveGhost` 位置没变不 `set_Location`（重复赋同一坐标会让旧/新矩形各失效一次，凭空制造重绘）。
- **DataGridView ComboBox 列选中行高亮（V2.15.22 血泪）**：`DataGridViewComboBoxColumn` 的单元格使用
  ComboBox 渲染引擎画背景，会**忽略** `DefaultCellStyle.SelectionBackColor`——设置再醒目的蓝色，
  选中行也只显示系统默认的极淡蓝色，与未选中行几乎无区别。**必须用 `CellPainting` 事件强制覆盖**：
  在选中行的每个单元格绘制前先铺一层蓝色背景（`e.Graphics.FillRectangle(brush, e.CellBounds)`），
  再 `e.Paint(ClipBounds, ContentForeground)` 绘制内容，`e.Handled = true` 阻止默认渲染。
  样式配合：`CellBorderStyle=None`（移除边框让蓝色更连贯）、`GridColor=ControlDark`（恢复系统默认）、
  `DefaultCellStyle` 用 `SystemColors.Highlight/HighlightText`。**禁止只设 `SelectionBackColor` 不加
  `CellPainting`**——那是无效的。改 dgvPrograms 等 ComboBox 列表格的选中样式先读这段。
  **编辑副本深拷贝红线（V2.14.2 血泪；V2.18.32 扩展；V2.18.36 加视图层）**：WindowPointForm 的 `_windowPointEdits` 必须用 `ClonePoints`
  深拷贝 `WindowPointMaps` 里持久化的 Points 列表当编辑副本——**绝不许直接引用目标列表对象**（此前
  引用导致交换/编辑/恢复默认立刻污染 `_cfg`，用户点【取消】也生效、后续保存照落盘）；点【确定】OnOk
  才把副本整体赋回目标，与 `_enabledEdits`（V3.0.0 起启用状态也按型号做编辑副本）/`_programEdits`/`_extraEdits` 的"副本式编辑"一致。
  **额外窗口数（V2.18.32）还有一层**：`_extraEdits` 里存着 `ResolveExtraFor` 折算的旧配置值（只用于让
  按钮精确 +N），**OnOk 只写 `_extraTouched` 里的型号**——只切型号看一眼、什么都没改，绝不能往配置里写
  `extraWindows`（否则用户点取消/只是浏览也会改变窗口总数）。设置页勾选自适应仅置灰行/列输入框并弹 ToolTip
  明示"自适应只影响行列形状、不影响点位编辑"。
  **【V2.18.36 新型号从零建点位（用户实报："新增型号后报没有可用点位"）】**：V2.18.25 删掉"相机程序映射"
  表格后，新型号在每台相机下都没有点位表 → 点位候选 0 条 → `ResolveLayout` 窗口数=max(1,0)=1 →
  双击只能从已有点位里选 → 死胡同。现在补两条入口（**都不往回加表格，全部只写编辑副本**）：
  ① 型号行【点位表…】`btnEditPointTable`（`OpenPointTableEditor`）：**V2.18.53 起改为大表格弹窗
  `Views/PointTableForm.cs`**（旧版是"每台相机一行：起点~终点 + 默认程序号"的三行小窗，用户反馈
  "乍一眼看完不知道作用是什么"）——一行=一个点位、四列【相机/点位号/程序号/所在窗口】，
  打开即全量列出、可【新增行】【删除选中】、每格可直接改，**点它自己的【保存】才回传**；
  回传后本窗写进 `_programEdits`，再点本窗【确定】才落相机配置（三层副本，任一环节取消都不生效）。
  增删一律走 `ApplyPointTableChange` 收口（重算窗口数/清悬空映射/新点位落空窗/重建矩阵）；
  ② 双击【窗口N】弹窗支持输入新点位（`EditWindowPoint`；V2.18.36 为三列原生控件，**V2.18.37 起改为
  光环转盘**：相机胶囊 + 外环点位 + 内环程序 + 中心手输，能力等价），**输入表里没有的点位号 = 新建点位**，
  提示卡实时说明"将新建 / 在别的窗口将交换 / 未分配 / 本窗口当前点位"。
  **【V2.18.54 窗口/点位配置页就地新建产品型号（用户需求："这个页面也能新建型号"）】**：
  型号行新增【新建型号】`btnNewModel`（**V2.18.56 起是 24×24 圆形 + 号按钮**，位置 238,17，
  紧跟型号下拉、在【点位表…】左侧，四个控件连排同一行、互不重叠）→ 弹 `TextInputForm` 填名字 →
  建完**自动在下拉选中它并重建矩阵**
  （新型号无点位表 → 窗口数塌成 1 个空窗口，即"从零配"的起点）→ 接着用【点位表…】建点位，
  **全程不离开本弹窗**。四条实现红线：① **弹窗只登记不落盘**——`WindowPointForm` 仅把新建名字
  记进 `_newModels`（对外 `NewModelNames` **返回副本**），点【取消】/关窗整体丢弃；真正写入由
  `SettingsForm` 在 `DialogResult.OK` 分支调 `ConfigStore.RegisterProductModels`（型号集合唯一权威
  = `plc.modelIndexes`）+ `SyncProductModelsFromIndexes` 同步候选列表，**两处必须一起动**，
  否则"新建的型号保存后不见了"；② **名称校验必须走纯函数** `WindowPointForm.ValidateNewModelName`
  （空/重名忽略大小写/长度 ≤ `plc.productModelLen×2`（每寄存器 2 个 ASCII 字符，默认 10）/
  只允许可见 ASCII）——超长会被 `PlcService.WriteProductModel` **静默截断**、中文会被替成 `?`，
  必须提前拦；③ **不要在本窗直接改配置对象**（会让"取消也生效"，与点位表/窗口映射的副本式编辑口径冲突）；
  ④ `TextInputForm` 是**通用单行输入弹窗**（校验器以 `Func<string,string>` 传入、本类只兜底非空），
  后续其它"输入一个名字/数值"的场景直接复用它，不要每个功能各写一个输入框。
  回归锚点 = TestRunner `RegisterProductModels`/`ValidateNewModelName` 共 23 条 + UiProbe 型号行几何 12 条。
  **【V2.18.53 已删型号的孤儿映射表必须清理（用户实问"这个型号我早删掉了，为什么还能加载出来"）】**：
  `ConfigStore.EnsureWindowPointMaps` 此前只"补"不"删"——用户在"产品型号配置…"删掉型号后，
  `display.windowPointMaps` 里那张同名表永久残留（循环只遍历"候选型号 ∪ 当前型号"，孤儿表不在
  遍历范围，谁也删不到它），现场表现为"删了型号、配置里还能搜到它"。现在补表前先反向清一遍
  （型号不在候选集合的表一律 `RemoveAll` + 记 Info 日志）；**边界**：候选集合为空（配置异常/
  尚未初始化）时**不清理**，否则会把用户表全删光。回归锚点 = TestRunner 该组 3 条断言。
  四条实现红线：① **布局与候选一律读 `BuildEditCameraView()` 编辑副本视图**（`ResolveLayout`/
  `DefaultWindowPointMap`/`BuildPointCandidates`/`ApplyMatrixForModel`/`AddWindows`/`_windowEditMap`），
  新建点位未写回原配置，直接读 `_cameras` 会看不见（点数不涨、窗口不增、候选仍为空）；
  ② **`EnsureProgramTable` 必须从 `ProgramsFor(型号)` 克隆**再增删，不能建空表——相机可能靠默认表
  `StationPrograms` 兜底，写回空型号表会让原有兜底点位全部失效；③ **`SetProgramNo(-1)` 不再删点位行**
  （V2.18.36 推翻 V2.18.25 的"删行"语义）：点位行存在=这台相机负责该点位，与拍前切不切程序是两件事，
  旧语义会让新建点位选【不切换】时凭空消失（`FindProgramNo` 仍只认 0~127，查询返回 -1，但
  `HasStationRow` 能看到行存在）；④ 点位表变化统一走 `ApplyPointTableChange(added, preferSlot)`：
  重算窗口总数 → 用 `BuildPointCandidates(view)` 清悬空/重复映射 → 新点位依次填空窗
  （双击当前空窗新建则优先放回本格）→ `ResizeMapsToWindowCount` → `BuildMatrix` → `RefreshCells`，
  **禁止各入口各写一套重排逻辑**。
   **默认型号（V2.12.3；V2.18.48 更名）**：`AppConfig.ProductModel` 默认 **"U171-A"**（非空），无配置文件首次启动也
   按该型号点位表铺出对应窗口（U171-A=上17+下4=21 窗），不会因型号空串把窗口塌成 1 个（此前 `Load()`
   无文件分支直接 new AppConfig() 连相机列表也是空的，窗口=0→兜底 1 个的回归根因）；`ConfigStore.Load`
   把"空段兜底+数组对齐"抽成 `ApplyDefaults`，有/无配置文件统一走。
- **PLC 握手协议（V2.7 定稿，从站模式）**：现场 PLC(汇川)做主站、上位机做从站监听本机 502；
  **"请求-结果-复位"三拍握手**，寄存器固定 40001~40012（完整协议见 `docs/IrisVision.md` §5.5）：
  请求区（PLC只写）：`40001 扫码请求`(0/1)、`40002 上相机拍照请求`(1~255=点位)、`40003 下相机拍照请求`；
  结果区（PLC只读，上位机写）：`40004 扫码结果`(0/1/2)、`40005 上相机`、`40006 下相机`(0/1/2，相机结果
  另支持 **3=点位禁用跳过**）；型号区：**`40007`=型号序号（V2.14.13，查 `PlcConfig.ModelIndexes`
  映射，默认 Z121-A/B/C=1、U171-A=2）+ `40008~40012`=型号 ASCII 字符串**（每寄存器 2 字符 ASCII、高字节
  在前、不足补 0x00、最多 10 字符；PLC 优先用 40007 序号区分型号）。
  **【V2.18.22 定稿：SN 只走 S7-300 中转，写汇川 SN 区的能力已彻底删除】** 历史上曾有
  `40013` 起（`plc.scanSerialNumberAddress`/`scanSerialNumberLen`）的 SN 序列号区、顶层 `sn` 配置段
  （`SnRouteConfig` + `SerialNumberTargets`）与 `Services/MesService.cs`（HTTP 直传 MES）三选一路由；
  **V2.18.22 按用户明确要求"一起删干净"全部移除**（本项目根本用不上，SN 一律由 `s7Relay` 段的
  S7-300 中转交给 MES）。**`ProductionCoordinator.DeliverSerialNumber` 仍是唯一收口**，现在只做两件事：
  更新 S7 缓存（`S7RelayService.SetSerialNumber`）+ 给本地报表补 SN（`ReportService.SetSerial`），
  **绝不写汇川任何寄存器**；`StepScanChannel` 四处 SN 时机（扫码 OK / 失败·超时 / 人工补录 / 空值）
  全部走它，**40004 结果 1/2 握手与人工补录覆盖流程完全不变**。旧的 `appconfig.json` 里残留的 `sn`
  段会被 Newtonsoft 忽略，无需手改。`S7RelayService`/`ReportService` 归 MainForm 所有（BuildServices
  创建、热更/关窗 Dispose、切型号只重建协调器复用同实例）。
- **S7-300 / MES 协议中转（V2.18.0，配套 `docs/S7-300_MES中转_上位机二次开发指南.md`）**：
  现场主控 PLC 是汇川、客户 MES 只有西门子/三菱驱动，故加一台 S7-300 做**数据缓冲区**：
  `汇川 → 上位机 → S7-300(DB1) → MES`（**S7-300 不参与生产控制**，写它不影响产线运行）。
  `Services/S7RelayService.cs` 把本件 **SN**、**判定（OK=1 / NG=2，与汇川结果寄存器同一编码）**、
  **心跳**按固定偏移写 DB1；配置段 `s7Relay`（`S7RelayConfig`），设置页【S7 中转配置…】按钮
  （`S7RelayConfigForm` 弹窗）可改全部参数。**改这块先读这几条红线**：
  ① **采集与写入解耦**——业务侧只调 `SetSerialNumber`/`SetResult` 更新内存缓存（微秒级返回），
  后台 `Timer` 按 `WriteIntervalMs`（默认 200ms）批量写；写失败只记日志 + 断连标记，下一周期
  指数退避重连（1→2→4→8→上限 30s），连上即全量重写一次 DB1。**绝不在协调器轮询线程/UI 线程
  同步写 S7**（UI 禁 IO 红线）。
  ② **4 个布尔共享 `DBB4200` 的 4 个位，必须按位写（V2.18.7 现场实测定稿，推翻旧"首字节"写法）**：
  `D4200.0`=PLC_heartbeat、`D4200.1`=MES_heartbeat、`D4200.2`=Read_ready、`D4200.3`=Read_compl
  （实测锚点：写 `DBB4200=02 00` → MES 的 `MES_heartbit`=1；`04` → `READY`=1；`08` → `COMPLETE`=1）。
  上位机只写 **bit0 / bit2**，bit1 / bit3 是 MES 写的、只读取观察。**绝不整字节覆盖 4200**——那会把
  MES 刚写的位一起清 0（现场表现为"MES 的位随机丢失"，极难归因）。走 `S7RelayService.WriteBit`
  （地址 `DB1.4200.n`）；HSL 位写失败时自动降级"读 1 字节 → 改位 → 写回"，只告警一次。
  ③ **Barcord 按 S7 `String[18]` 写（V2.18.9 定稿，客户 MES 点表按字分配）**：标准 S7 String 格式
  ——`[0]=maxLen(18)`、`[1]=actLen(实际字符数)`、`[2..]=ASCII 字符`，**总长 2+N=20 字节**、不足补 `0x00`；
  **硬截断 N 字符**——超长记 WARN。占 `DBB4204~4223`，与 Result（`4224~4227`）**零重叠**（4204+20=4224 正好接上）。
  ⚠️ 不要退回 V2.18.8 的"纯 ASCII 无头"写法：MES 按 `String` 读会把首字符 `'0'`(0x30=48) 当 maxLen、
  从第 3 字节取字符，条码**丢前 2 位**（现场 `00789A25` → `789A25`）——客户截图已坐实该类型。
  ④ **Result 按 REAL 写**（4 字节大端 IEEE754：OK=1.0 → `{0x3F,0x80,0x00,0x00}`、NG=2.0 → `{0x40,0x00,0x00,0x00}`），
  **禁用 `BitConverter.GetBytes` 直接写**（小端会写反成 `00 00 80 3F`，MES 按 REAL 读成 0/极小数）。
  统一走 `S7SignalCodec.BuildReal`/`BuildBarcodeBytes`，禁止各处手拼；条码区字节数一律用
  `S7SignalCodec.BarcodeAreaBytes(容量)`（= 2 + N），禁止各处再写 `18`/`20` 硬编码。
  ⑤ **`MES_heartbeat`/`COMPLETE` 只读不写**（指南 7.3 注意 1：那是 MES 写的，覆盖会打架）；
  `Read_ready` 三拍握手 + **30s 超时兜底**（V3.0.21 由 15s 放宽：现场正常回执最长 12.04s，15s 只剩
  约 3s 余量；超时告警带"等待期 DBB4200 采样纪要"，能区分 MES 没置位 / 置过又被清 / READY 没写成功 / 没采样）。
  ⑥ **DB1 越界防御**：写前校验 `offset+len ≤ 8432`（`Array[0..8431]`），越界只告警一次并跳过，
  防配置填错每 200ms 抛 "Address out of range" 刷屏。
  ⑦ **偏移全部可配，且已现场实测（V2.18.7 地址 / V2.18.9 类型）**：MES 的 `D4200` 就是 `DB1.DBB4200`
  （**字节偏移，不是字索引 ×2 = 8400**——旧默认写 8400 时 MES 完全无反应）。默认值 `boolByteOffset=4200`、
  `barcodeOffset=4204`、**`resultOffset=4224`**（V2.18.8 由 4214 后移，原址与条码区重叠）；
  `ConfigStore.ApplyDefaults` 会把旧 json 的 8408/8428（或任何 ≥8000 的值）自动迁回 4204，
  **判定偏移非法或落在条码区 `[4204, 4204+2+18)` 内也一律迁到 4224**，旧配置无需手改；
  `barcodeMaxChars` 经 `NormalizeBarcodeChars` 归一到 1~18。地址仍全部可配，现场若改点表
  只需改配置，**不用改代码**。
  ⑧ **依赖 HSL（V2.18.2，取代 S7.Net）**：`HslCommunication.Profinet.Siemens.SiemensS7Net`
  （`SiemensPLCS.S300`），dll 从 `ThirdParty/kaleidoscope/Kaleidoscope/libs/` 引用（离线、同 NModbus 策略）；
  **连接/读写超时取 `timeoutMs`（HSL `ConnectTimeOut` 真实生效）**；HSL 读写**不抛异常**、只返回
  `OperateResult`——必须经 `WriteBytesNoLock/ReadFirstByte` 转成异常，才能复用"失败→断连→指数退避"链路，
  **禁止直接用返回值不检查**；HSL 无 `IsConnected`，用 `_connected` 标志（建连成功 true、读写失败/关闭 false）。
  建连前调 `Kaleidoscope.Utils.HslAuthorization.EnsureRegistered()`（幂等）；授权文件 `Resources/hsl.dat`
  随 exe 发布（**不入库**，混淆发布脚本已含）；缺失时 HSL 受限流运行（程序能起，不适合长时间生产）。
  **混淆发布脚本必须补拷/补打包 `HslCommunication.dll` / `Kaleidoscope.dll` / `System.Data.SQLite.dll` /
  `x64|x86\SQLite.Interop.dll` / `hsl.dat`**（`build-obfuscated.ps1` 已含），否则发布版缺依赖起不来。
  ⑨ **结果发送粒度可配（V2.18.1，`s7Relay.resultMode`，取值收口 `S7ResultModes`）**：一台相机有
  多个拍照点位（U171-A 上 17 + 下 4，Z121-A/C 上 13、Z121-B 上 12 + 下 3），协调器逐点位出 OK/NG，而 **MES 点表里 Result 只有一个 REAL
  （D4224）、没有"第 N 个点位"的维度**——"一个工件发几条"必须由现场按 MES 统计口径选：
  **`Aggregate`（默认）**=整件汇总，攒到"所有点位拍完"才发**一条**，**任一点位 NG 则整件 NG
  （`_aggNg` 一旦 true 绝不回退，NG 优先）**；**`PerStation`**=每个点位立即发一条（同 SN 多条、
  后写覆盖前写——选它时 MES 只能看到最后写入的那个点位，中间 NG 会被后续 OK 覆盖，
  要逐点位留痕必须 MES 方扩展点表，光靠上位机改不了）。配套 `s7Relay.aggregateIdleMs`
  （**V2.18.5 起默认 300000=5 分钟**，仅 Aggregate 生效）：语义已从"正常结算判据"**降级为最后一道
  自愈兜底**——正常生产永远不应触发，只兜"这一件彻底没人管了"（相机全坏/产线散场/PLC 永久漏发）；
  **不要调小**：现场暂停（打手动/光栅被挡）时 PLC 停止发点位，短超时会把"只拍了前几个点位"的结果
  提前发给 MES 且无法修正（`ConfigStore.ApplyDefaults` 把旧默认 ≤3000 自动迁移到 300000）。结算主判据见 ⑫。
  应检点位口径 = `ProductionCoordinator.ExpectedStations()`（当前型号窗口↔点位映射里
  "有点位且**窗口启用**"的 `(相机ID,点位号)` 集合）——空窗口/禁用点位不会拍，**算进分母会导致永远凑不满**；
  `CountActiveStations()` 只是它的数量薄封装（本地报表用）。
  ⑩ **新件必须重置整件状态（V2.18.1 引入；V2.18.5 调用时机改到"拿到 SN"）**：协调器 `StepScanChannel`
  在扫码 OK / 读码失败 / 超时 / 人工补录**四处**调 `BeginS7Piece(serial)` →
  `S7RelayService.BeginPiece(ExpectedStations(), serial)`，重置 `_aggNg/_expectedStations/_doneStations`
  并**清 `_result` + 置 `_resultReady=false`**。**为什么必须在"拿到 SN"时**：要区分"同 SN 重做"
  （上一批作废，并撤掉待发送队列里同 SN 还没被 MES 取走的记录）与"下一件"（上一批按已攒结果结算入队），
  必须知道新批次的 SN；`BeginScanChannel` 阶段还没有 SN。**为什么必须清 `_resultReady`**：否则新件扫码
  SN 一变，MES 会收到"新条码 + 上一件旧判定"的错误记录（V2.18.0 缺陷）。`WriteCycle` 只从待发送队列取数、
  `FullRewriteNoLock` 按"在手件或队首"取，`_resultReady==false` 时**不写 Result**。
  改这块先读 `BeginPiece`/`SetResultCore`/`EnqueueSettledLocked`/`WriteCycle` 四处，禁止再各写一套判定逻辑。
  ⑪ **传值日志可追溯（V2.18.4）**：`SetSerialNumber`/`SetResult` 入口记"收到什么"（SN 变化才记；
  Aggregate 逐点位记累计进度与 NG 标记），每件写 DB1 后记 SN/判定/三个偏移地址，MES 回 COMPLETE 与
  Read_ready 超时都带上本件 SN/判定形成闭环；写失败异常消息必须带"信号名 + DBB 偏移 + 原始字节"。
  逐信号详细日志由 `s7Relay.verboseLog`（默认 false，S7 配置弹窗【详细写入日志（排查用）】）控制——
  **默认关闭是红线**（心跳每秒一条会淹没业务日志），只在现场排查时短时打开。
  日志文本必须在锁外拼装/写盘（`SetSerialNumber`/`SetResult` 不得持 `_stateLock` 做文件 IO）。
  ⑫ **整件结算判据 = 应检点位集合全部到齐（V2.18.5 定稿，红线）**：`SetResult(code, cameraId, stationNo)`
  把点位记进 `_doneStations`，`IsPieceComplete()` 判断"已完成集合覆盖应检清单"才结算；**绝不能再回到
  "数已报点位个数"**——重发 2 次 + 漏发 1 次个数照样凑满，整件会被当成完整发出去（V2.18.1 隐患）。
  **【V3.0.17 增补：NG 早发 + 立刻唤醒写线程】**（2026-12-24 现场" MES 上传慢/等 2 分钟"排查：日志实测上传段
  1.5~2.5s、单件检测 ~55s、相邻件间隔 ~2 分钟）：① **NG 早发**——整件判定是"任一 NG 即 NG（NG 优先、
  不可回退）"，一旦出现 NG（含 `SetStationFailed` 按 NG 计入）且应检清单已知（`_expectedStations.Count>0`）→
  `SetResultCore` 的 `ngEarly = _aggNg && !_resultReady && _expectedStations.Count > 0` 分支**立即结算 NG(2)
  入队发 MES，不等剩余点位**（OK 件仍必须等 `IsPieceComplete()` 集合全覆盖——红线不变，缺点位判 OK 的风险
  只在 OK 件；应检清单为空不走早发）；② **`WakeWriteNow()`**（`Timer.Change(1, period)`）在 `SetResultCore`
  入队后 / `BeginPiece` 上一批入队或 `_needClear` 置位后 / `ForceSettleCurrentPiece` 结算后调用——把后台写
  线程下一拍提前到 1ms（不再等 `writeIntervalMs`=200ms 整拍，原实测 34~191ms）；③ `ProductionCoordinator.
  BeginCameraChannel` 的 skip(3) 分支**受理当拍直接写 3 并 `_chStep=2`**（不再等下一拍 100ms，省 5×100ms/件）。
  回归锚点 = TestRunner ㉓ Aggregate 断言（全 OK 收齐 + NG 早发）+ ㉓-d（注入 5000ms 计时器验证唤醒）+ ㊵ skip 断言。
  **【V3.0.18 增补：NG 早发结算标志 + 跳过(3)文案/状态对齐 + 两处加锁】**：① `S7RelayService` 新增受
  `_stateLock` 保护的 `_ngEarlySettled` 与只读属性 `IsNgEarlySettled`——**只有 `SetResultCore` 的 `ngEarly`
  分支置 true**（`complete` 分支优先，不置位），`BeginPiece`（下一批/同 SN 重做）复位 false，未启用/已释放恒 false；
  **`ForceSettleCurrentPiece` 返回契约不变**（NG 早发后仍返回 false），主界面 `SettleCurrentPiece` 失败分支
  先判该属性 → 提示"本件已因 NG 提前结算。"（否则走"没有可结算的数据"），**失败分支绝不登记清 40004**
  （不恢复"NG 早发后手动结算触发清 0"旧逻辑；40004 清 0 时机仍是 V3.0.16 口径：整件完成 / 手动结算成功 /
  下一件 BeginScanChannel 兜底）。② `BeginCameraChannel` **skip(3) 分支只留一条与真实时序一致的 SetState**
  （"点位N 已上报结果(3)，等待 PLC 复位请求"，删掉被它立刻覆盖的"已禁用，跳过拍照"）；受理清 0 日志按分支
  区分（skip = "清上一拍残留，随后当拍写入跳过(3)"，非 skip = "…本拍结果待相机判定后写入"）；兜底日志
  "受理当拍已上报结果(3)到 D…"（不再是"step1 兜底补写"）。③ `LogPieceProgress` 的 `anyNg` **不得再遍历
  `_pieceStationResults` 重算**——字典按 key 覆盖会抹掉"先 NG 后重发 OK"的 NG，误报整件 OK(1)；改为受
  `_pieceLogLock` 保护的单调账本 `_pieceAnyNg`（记账时 `code != 1` 置 true、不回退，`BeginScanChannel` 锁内复位），
  汇总直接取同锁快照；方法体仍绝不写任何 PLC（㊲ 组切片断言守门）。④ 扫码结果清零登记三字段
  （`_scanResultClearPieceSeq`/`_scanResultClearCause`/`_scanResultClearPending`）**必须整组在
  `_scanResultClearLock` 内写/读**：生产方 `DoCameraShot` finally 与 `RequestScanResultClearAfterManualSettle`
  整组进锁，消费方 `FlushScanResultClearAfterPiece` 锁内一次判 pending 并取齐 seq/cause/清 pending，
  `BeginScanChannel` 作废旧登记也进同一把锁；锁外只做 `_plc` 判空、件号守卫 `if (seq != _pieceSeq) return;`
  与真正的 PLC 写 0（持锁绝不做 IO）。回归锚点 = ㉓-e 组（`IsNgEarlySettled` 行为/源码）、件轨迹组
  （同 key 先 NG 后 OK 仍汇总 NG(2) + `_pieceAnyNg` 锚点）、㊳ 组（`_scanResultClearLock` 字段 + 三处入锁 +
  MainForm 提示/失败分支不登记清 0）、㊵ 组（skip 文案/状态/兜底日志）。
  配套语义：① 重复点位只合并判定（NG 优先）不重复计数；② 清单外点位忽略并 WARN；③ 已结算后晚到的
  点位一律忽略（不改写已发结论，要重测请重新扫码）；④ 失败点位（切程序/T2/取图失败）走
  `SetStationFailed` 按 NG 计入，不得静默少一个；⑤ **结算与发送解耦**——结算只调 `EnqueueSettledLocked`
  进 `_pending` 队列（微秒级），写线程等 MES 回 COMPLETE 或 30s 超时才发下一件（V3.0.21 由 15s 放宽），**绝不能只写 `_result`
  一个槽**（新件 `BeginPiece` 会清它，上一件在 MES 取走前就被覆盖、MES 永远收不到）；⑥ 队列深度上限
  `MaxPending=4`，溢出丢最旧并告警；PerStation 保持"后写覆盖前写"（入队前清队列）；⑦ 手动兜底
  `ForceSettleCurrentPiece(reason)`（**V2.18.12 起入口 = 主界面标题栏【结算本件】常驻按钮**，
  从【选项】下拉移出；**点击即结算、不弹确认/结果框**，结果只进左下状态栏与日志；带
  `out PieceSettleInfo` 的重载返回 SN/已收/应检/判定供状态栏展示），零 PLC 依赖；`PendingCount` 供观察。
  改动结算/发送链路必须同步 `docs/IrisVision.md` §7.2 与 `CHANGELOG.md`。
  ⑬ **新件清零（V2.18.11，`s7Relay.clearOnNewPiece` 默认 true，仅 Aggregate）**：Aggregate 结算后
  DB1 会一直挂着上一件的 SN+判定（READY 握手只清位不清数据），新件检测期间现场看 DB1 会误以为
  "新件已有结果"（同 SN 连测时还会误判成"程序没刷新"）。约定：① `BeginPiece` **只置 `_needClear`
  标志、绝不做网络 IO**（它跑在协调器后台轮询线程，写动作必须交给写线程，红线同"采集与写入解耦"）；
  ② 写线程在 **"`_pending.Count==0` + `_readReady==false` + `_resultReady==false`"** 的安全窗口才写
  **Barcode=本件 SN、Result=0.0**，**绝不置 READY**（否则 MES 会把"SN+0"当一条无判定结果取走）；
  ③ `EnqueueSettledLocked` 第一行**必须立即作废 `_needClear`**——本件已结算，交付后清零会把结论抹成 0；
  ④ 清零失败保留标志、重连后重试（幂等）；SN 期间变化则按最新 SN 重清；⑤ **锁顺序**：锁内取 SN →
  锁外 `WriteBarcode/WriteResult`（内部取 `_lock`）→ 锁内按 SN 未变清标志，禁止反向嵌套（死锁）；
  ⑥ PerStation 不启用（每点位立即覆盖、无中间态）。改这段先读 `_needClear`/`TryClearStaleDataForNewPiece`
  字段与方法注释；同步 `docs/IrisVision.md` §7.2、README 配置表与回归用例 ㉓-c。
  **三拍流程**：PLC 写请求≠0 → 上位机处理完
  写结果≠0 → PLC 读走并复位请求=0 → 上位机**保留**结果（不清 0）→ **整件检测完成（一轮做完）时轮询线程把结果清 0** → 下一件 40001=1 时上位机再无条件兜底复位=0 → 进入下一拍。**【V3.0.16 红线（2026-12-24，PLC 反馈"做完一轮需要清零，不然扫码触发时序与下相机点位触发时序错位、漏触发"）：40004 清除时机 = 整件检测完成时清零（主）+ BeginScanChannel 无条件兜底清 0；释放分支仍绝不清 0】**先说结论：PLC 侧明确"不会清扫码结果寄存器"，所以 40004 上的 1 变 0 **只能是上位机自己写的**。**V3.0.9 历史教训（为什么通道释放时不清 0）**：现场 PLC 的动作顺序是"**先复位 40001=0、后读 40004**"，旧实现在 `StepScanChannel` 一看到 40001=0 就在同一轮（≤PollMs=100ms）`WriteScanResult(0)` 抢清 → PLC 无论何时去读都是 0（症状"卡在扫码没拿到结果"）。故 `StepScanChannel` 释放分支**不写任何寄存器**、`_scanResultWritten` 保留 1/2。**V3.0.16 新口径（PLC 要求一轮做完清零）**：V3.0.9 把清零点放在下一件 `BeginScanChannel` 受理 40001=1 时，但 PLC 写 40001=1 到上位机轮询读到（≤100ms）之间的窗口里 40004 仍是上一件的 1 → PLC 读到旧 1 误判"扫码已完成"、提前复位 40001 → 扫码触发与下相机点位触发时序错位（现场下相机点位1 漏触发；日志证据：PLC 在结果写入前 28ms 就复位了 40001）。现在：① `LogPieceProgress` 返回 `bool`（true = 本次调用刚好凑满整件/首次；完成判定 + `_pieceSummaryLogged` 置位 + 整件判定全部收进 `_pieceLogLock` 锁内，并发 Task 只有一个 true；方法体内仍**不写任何 PLC**）；② `DoCameraShot` finally 在返回 true 时登记 `_scanResultClearPieceSeq = pieceSeqAtStart; _scanResultClearCause = "整件检测完成"; _scanResultClearPending = true;`（V3.0.18：件号/归因/pending 三字段整组在 `_scanResultClearLock` 内写入，不再靠"先写件号/归因、再置 volatile"的发布顺序）；③ 轮询线程 `PollNewRequest()` 开头（磨合期后、认领新请求前）调 `FlushScanResultClearAfterPiece()`：标志消费即清 → **件号守卫** `if (seq != _pieceSeq) return;`（已进入下一件只丢弃标志，绝不覆盖新件结果）→ 件号相符才 `SetNextScanResultReason("整件检测完成清零…")` + `_plc.WriteScanResult(0)` + `_scanResultWritten = 0` + `_scanResultWriteUtc = default` + 打 `【件轨迹】#N 整件检测完成 → 扫码结果 40004 已清零 0（清掉本件留下的 1）…`；**40004 所有写入收口在轮询线程**（不在拍照 Task 里直接写，防抢写竞态）；③' **操作员手动【结算本件】也清 0**：`MainForm.SettleCurrentPiece` 在 `_s7Relay.ForceSettleCurrentPiece(...)` 返回 settled=true 后调 `_coordinator?.RequestScanResultClearAfterManualSettle()`（UI 线程在 `_scanResultClearLock` 内整组记 `_scanResultClearPieceSeq = Volatile.Read(ref _pieceSeq)` + `_scanResultClearCause = "手动结算"` + pending=true，V3.0.18 原子登记），走同一条 Flush 清 0（审计原因「手动结算清零（清掉本轮残留 N）」、件轨迹日志「手动结算 → 扫码结果 40004 已清零 0」；整件未凑满就收尾：现场测试只拍几个点位/PLC 漏发点位/提前收工；同样带件号守卫）；④ `BeginScanChannel` 仍**无条件**字面 `_plc.WriteScanResult(0);` 兜底（上件未完成整件就换新件 / 协调器重建后从站挂旧 1/2）并在同一把 `_scanResultClearLock` 内清 `_scanResultClearPending = false`（V3.0.18 起作废旧登记也入锁）；释放日志文案 `PLC 已复位扫码请求，扫码结果保留 N 供 PLC 随时读取（整件检测完成时清零 0；下一件受理时也会兜底清 0）`；⑤ 为什么整件完成时清 0 安全：此时所有点位早已拍完，PLC 必然已读走并消费了本件扫码结果（不像通道释放时可能处在"复位请求→读结果"之间）。**三条边界**：① 若上一件未完成整件（PLC 少发点位/换件），清 0 仍靠下一件 `BeginScanChannel` 兜底（≤100ms 残留窗口仍在，但属异常路径）；② 断线重连/软件重启时 `PlcService.EnsureConnected` 的 `ResetResultRegisters` 仍会清 0（V2.13.8 上电初始化，安全行为，**保留不改**）；③ **绝不要改回"通道释放时清 0"**（V3.0.9 事故）——V3.0.16 的清零点只在整件检测完成 + BeginScanChannel 兜底。回归锚点 = TestRunner ㊲ 组（`LogPieceProgress` 返回值 4 条 + 源码切片 `private bool LogPieceProgress`）+ ㊳ 组 **57 条**（释放分支 40004 保留 1 / `_scanResultWritten` 同步保留 / 通道释放 `ChNone` / 日志"扫码结果保留…整件检测完成时清零 0…"；`BeginScanChannel` 场景 A〔同协调器〕与场景 B〔重建后字段归 0、从站仍挂 1〕都无条件清 0；V3.0.16 整件完成清零行为〔未完成不清 / 凑满返回 true 且自身不写 PLC / Flush 清 0 + 状态重置 + 审计原因 + 件轨迹日志 / 幂等 / 件号守卫新件结果不被覆盖 / BeginScanChannel 清遗留登记〕+ **手动结算清零行为**〔`RequestScanResultClearAfterManualSettle` 登记件号/标志 → Flush 清 0 + `_scanResultWritten`/写时刻归 0 + 审计原因「手动结算清零…」+ 日志「手动结算 → 扫码结果 40004 已清零 0」/ 件号前进不覆盖新件结果〕+ 源码锚点〔`StepScanChannel` 方法体不得执行 `_plc.WriteScanResult(0);`、不得把 `_scanResultWritten` 置 0；`BeginScanChannel` 必须无条件写 0 且重置写时刻；`FlushScanResultClearAfterPiece` 可切出且含写 0+件号守卫；`PollNewRequest` 调 Flush；`DoCameraShot` finally 登记件号+归因+标志；Coordinator 有 public `RequestScanResultClearAfterManualSettle`；`MainForm.SettleCurrentPiece` 调它；字段注释与日志文案防回退〕）。**复位确认改"边沿记忆"（V2.14.41 前期段，通道释放被拖住；"NG 收不到"残留窗口治柄见 V2.14.42）**：三拍中的"复位请求=0"是**即逝中间态**——PLC 读到结果≠0 后把请求写 0、随即立刻写下一拍的新请求（≠0），PLC 扫描/轮询周期越短"0"窗口越窄；而上位机相机通道释放又多卡在 `_taskDone`（FTP 取图+归档 3~5s，远晚于 PLC 复位），旧"**当前**读到请求==0"这种瞬态判定必被错过（读到的是 PLC 已提前写入的下一个请求≠0）→ `_activeCh` 永锁相机ID、后续请求一律不受理 → PLC 拿不到 OK/NG。修复：`StepScanChannel` 步骤1/`StepCameraChannel` 步骤2 改"复位边沿记忆"（观察到一次请求==0 即永久记下 `_scanReqResetSeen`/`_reqResetSeen`，PLC 写 0 本身就是"已读走本拍结果"的回执）+ 相机通道加**点位推进兜底**（请求变成另一个点位≠本拍 `_pendStation` → PLC 必然已"读结果→复位→进下一拍"，V2.14.42 起**不再要求 `_taskDone`**）；still==0/==本拍点位（同点位连拍）时继续等真实复位，**绝不提前清零**（V2.12.5 丢结果红线不回退）、`_taskDone` 闸门保留（V2.13.7 防同相机并发取图不回退）。**"结果尽早清零"（V2.14.42，现场"每个点位都拍了、log 每次写了 1/2、但 PLC 收不到 NG（OK 正常）"根治）**：判定即写把 1/2 落进结果寄存器后，旧实现要等 `_taskDone`（FTP 取图+归档 3~5s）才清 0 → 结果寄存器存在 3~5s **残留窗口**，PLC 快轮询时下一拍 <1s 就来读走上一拍残留值、把本拍 NG（基恩士 NG 判定比 OK 更久、写入更晚）提前消费掉 → PLC 侧丢 NG。修复：`StepCameraChannel` 步骤2 拿到"PLC 已读走本拍结果"回执（`_reqResetSeen`）就**立即 `WriteCameraResult(0)`**（新增 `_resultCleared` 只清一次），残留窗口 3~5s 缩到 ~100ms；`_taskDone && _resultCleared` 才释放通道，清 0 与释放解耦、互不拖累。**【V2.14.44 保护版收紧（2026-08-16，现场"PLC 读不到 40005"疑似被"点位推进推断立即清 0"抢清）】**"立即清 0"改为**只认真回执 `_reqResetSeen`**（PLC 把请求写 0 = 真已读走本拍结果）；原"点位推进推断"（still>0 且 != `_pendStation`）拆到新增 `_reqAdvancedSeen`，**只作通道释放兜底、不再触发立即清 0**——防 PLC"先推进请求、后读走结果"（不同拍）时上位机拿推断当回执、抢在 PLC 读之前把本拍 1/2 清成 0（DevTest 读 0 / PLC 读不到）。推断放行时结果寄存器残留的上一拍值，由**下一拍 `BeginCameraChannel` 受理时统一 `WriteCameraResult(cfg, 0)` 清掉**（此刻本拍尚未写结果，清的是上拍残留，绝不误清新拍）。通道释放条件改 `_taskDone && (_resultCleared || _reqAdvancedSeen)`（**V3.0.12 起改为 `_resultCleared || _reqAdvancedSeen`、不再等 `_taskDone`；同相机并发改由 `_imageBusy` 挂起把关，跨相机并行——见上方"相机结果判定即写"段**）。恢复 V2.14.42 原行为=把"立即清 0"条件改回 `_reqResetSeen || _reqAdvancedSeen`（见 StepCameraChannel 步骤2 与 `_reqAdvancedSeen` 字段注释）。改动握手复位判定先读本段与 `docs/IrisVision.md` §5.3/5.4。改动握手复位判定先读本段与 `docs/IrisVision.md` §5.3/5.4。**【V2.14.46 协议红线（2026-08-17，现场日志坐实"PLC 读不到结果"的第一拍断点）】**上位机日志缺失上相机 2,4,6,8,10,12,14,16,19 九个点位 + 点位18 后 30s 空白，用户确认缺失点位 = **PLC 写 40002 后立刻清零（脉冲式请求）**——请求保持 < 上位机轮询周期(100ms)，上位机轮询抓不到 → 无触发日志 → 点位缺失（收不到就没日志，只看日志误以为正常）；"有的点位收到、有的缺失" = 轮询相位碰运气。**所有权澄清：请求寄存器 40002/40003 由 PLC 写、PLC 清；上位机只写/清结果寄存器（40005/40006）**——"写入后立刻清零"只可能来自 PLC 梯形图，别往上位机头上安。**要求（写给 PLC 工程师，与 V2.14.45"读后复位"合并即完整协议）**：PLC 写请求后**必须保持该值**，直到读到对应结果≠0 才清零并推进下一拍；**禁止"写入请求后立刻清零"**。上位机侧无需改（它从不写请求寄存器）。改动握手复位判定先读本段与 docs §5.3/5.5。**新一轮清窗（V2.14.11）**：`ProductionCoordinator.BeginScanChannel`（收到 40001=1 扫码请求、本轮生产启动）触发 `RoundStarted` 事件，MainForm 订阅后清空各窗口图片（`SetImage(null)` 回深灰空态）——新的一轮第一个动作就是扫码，上一轮图片已过时，提前清掉避免与新结果混淆，**同时徽标一并重置为默认绿 OK（V2.14.47——上一轮判定随旧件作废，避免旧件的 NG 红框残留误导）**；**标题栏计数随扫码清零（V2.14.28）**：同一事件里 `_total/_ok/_ng` 归 0 并 `RefreshTitle()`——扫码=新的检测件到位，总数/OK/NG 统计的是**当前一个工件**的检测点，完成一件清一件、不跨件累加；事件在轮询后台线程触发、UI 侧 BeginInvoke 回 UI 线程再遍历 `_windowControls` 清空。**上电/开机初始化复位（V2.13.8）**：PLC 与上位机各把各的结果寄存器先写 0，防断电重启残留旧值（上次 1/2/3）被误当新结果——PLC 侧由梯形图上电清 0；上位机侧 `PlcService.EnsureConnected` 每次成功建站（软件启动/断线重建/热更重建）都自动调 `ResetResultRegisters()` 把扫码结果（`ScanResultAddress`）+ 各相机结果（`PlcResultAddress`，MainForm.BuildServices 经 `SetCameraResultAddresses` 注册，0=未配置跳过）清 0，日志见"上电初始化：上位机结果寄存器已全部复位为 0"。**热更重建必须释放旧从站网络（V2.14.23 血泪，改动重建/释放必须遵守）**：热更重建或 `Dispose` PlcService 时，除 `_cts.Cancel()`/`_listener.Stop()` 外**必须调用 `_network?.Dispose()`**（NModbus 3.0.83 `ModbusTcpSlaveNetwork` 实现了 IDisposable，其 Dispose() 会停止 TcpListener 并逐个关闭所有已连入的 master TCP 会话 `ModbusMasterTcpConnection`；只 Stop listener 已 accept 的 master socket 会残留 → SettingsForm 保存后 PLC 主站认为连接还活着、不重连新从站 → 主界面 PLC 灯卡黄、PLC 发请求上位机收不到，必现）。三处清理点统一补：`EnsureConnected` 重建前/catch 分支、`ResetConnection`（被 Dispose 复用）与 `Dispose` 锁外强停分支。**相机结果"判定即写"（V2.13.7 定稿，重要）**：相机 OK/NG 判定在 T2 触发+读判定返回时就已知，`DoCameraShot` 判定一返回**立即** `WriteCameraResult` 落 PLC 结果（1/2），**不等 FTP 取图+归档**（那会让 PLC 陪跑数百 ms~2s 图传输）——取图/归档/显示降级为纯异步补充，图中途没到/归档失败只记日志+报警、**结果不回退**（以相机判定为准，图缺失只影响显示/存图）；同时通道释放必须等"PLC 已复位请求 **且** `_taskDone`（拍照 Task 完全结束）"（`StepCameraChannel` step2 闸门），否则判定即写让 PLC 提前复位请求、通道过早释放，下一拍请求进来会开新 Task 造成**同相机并发取图/删源混图**——**V3.0.12 修订（现场"上相机末点等图挡住下相机点位1 → 14 号窗口没触发 → 整件缺账 → MES 延迟到下一件才上传"根治）**：通道释放只看握手（`_resultCleared || _reqAdvancedSeen`，不再等 `_taskDone`）；本拍握手状态拆进私有 `ShotState`（Task 只改自己那一拍）；**同相机**取图/归档/显示串行改由 `_imageBusy[camIdx]` 把关（`DoCameraShot` finally 清 0；`PollNewRequest` 遇同相机忙把请求挂起并记 `_blockedReqStation/_blockedReqSinceUtc`，等待≥1s 受理留 Info；挂起期间请求被 PLC 清零打 Warn 留证"疑似 PLC 侧撤回/超时清请求"）；**跨相机不阻塞**（当前相机忙时 `continue` 看下一台）；新件扫码请求也要等 `AnyImageBusy()` 收尾；`_seqNo` 改 `Interlocked.Increment`。回归锚点 = TestRunner ㊵ 组 `TestCameraChannelDecouple`（30 条）+ ㊲ 组空闲起点计数 3。⚠️ **2026-12-24 现场日志实证**：该次 14 号窗口/MES 延迟根因是 **PLC 晚发 40003=1（下相机点位1 总排最后，晚 30s~16min；主机空闲正常轮询、0 读失败、点位一到即正常拍照归档）** 且 PLC 常在无新 40001 扫码请求时重复整套点位；主机解耦是消除潜在挡门窗口+留证，根治在 PLC 侧。`S7RelayService` 对"已结算 OK 后晚到 NG 被忽略"改打 WARN【数据不一致风险】（不改判定），回归锚点 ㉓ 组 +1。改动握手流程必须同步本段与 `docs/IrisVision.md` §5.3/5.4。**地址约定（V2.12.3 定稿）**：配置里统一存** DataStore 索引**（PLC 协议号 = 索引 + 40000，如协议 40002 上相机请求 → 索引 2，就是汇川 D2/D3/D5 这类数字，填 2 就是 2）；现场实测 PLC 写 40002 → 从站 DataStore[2]（曾误以为"零偏移直接用协议号"导致读 DataStore[40002] 永远读不到请求；V2.12.2 曾做"协议号-40000 换算"中间方案，V2.12.3 起按"改就改干净"删掉 `ProtocolToIndex`，业务层【零换算】）；地址全部收进 `PlcConfig`（`ScanRequestAddress/ScanResultAddress/
ProductModelIndexAddress/ProductModelAddress/ProductModelLen/ModelIndexes`）+ 顶层 `ProductModel`
   （**V2.14.24 当前型号入口唯一化：删掉设置页"产品型号"下拉（lblModel+cmbModel，与"产品型号配置…"
   弹窗功能重复）——当前型号只在主界面标题栏型号下拉 `cmbModel`（V2.8，操作员日常切型号用；**V2.18.49
   起候选只取 `ProductModels` ∪ 当前型号，不再恒并入预置四型号**，否则删掉的型号又出现在下拉里）：
   `SwitchModel` 更新 ProductModel + 写盘 + 只重建协调器**
   （PLC/相机/扫码枪复用、设备不断连，**切型号即写型号区（V2.14.14）：`_plc.SetCurrentModel` +
   `WriteProductModel` 立即下发新型号**，按新型号查 `modelStationPrograms` 切程序）；
   **型号集合（增删 + 型号→PLC 序号映射）统一在"产品型号配置…"按钮弹窗（ModelIndexEditForm，
   V2.14.14）里表格维护（两列：序号/型号名称，前几行预载已有映射，确定写回 `plc.modelIndexes`、
   取消关闭不落盘）**——取代 V2.14.13 的"型号序号"框 nudModelIndex。**【V2.18.49 权威口径（删除不生效的根治）】**
   **`plc.modelIndexes` 是型号集合唯一权威**，`ProductModels` 只是它的投影（候选列表）：
   弹窗确定 / `SettingsForm` 保存前都调 `ConfigStore.SyncProductModelsFromIndexes` 从映射表重建候选
   （保持表格顺序、去空、忽略大小写去重；当前型号被删则回落第一个；映射表为空不动候选）；
   `EnsureModelIndexes` 只在"配置里明确存在的型号"缺序号时补一条，**绝不再按 `DefaultProductModels()`
   无条件补回**（那是首次启动/空配置默认值，不是保留名单）；`SettingsForm.OnSave` 也**不再把
   `_currentModel` 追加进 `ProductModels`**。防呆：弹窗点确定至少保留一个型号（全删会让 `ApplyDefaults`
   的空表兜底把预置型号播种回来，又变成"删光后全体复活"）。回归锚点 = TestRunner
   `SyncProductModelsFromIndexes` 四条 + UiProbe ③ 编辑态删除。设置窗体 SettingsForm 用 `_currentModel`
   （= 打开时主界面标题栏选中值 > 配置 ProductModel > 预置第一候选）做自适应铺排计算与 WindowPointForm
   初始型号，WindowPointForm 里切型号经 modelLink 回调更新它、点【保存】才写 `_cfg.ProductModel`。
   **型号写入时机（V2.14.14）**：① 每次扫码 `ProductionCoordinator` 调 `PlcService.WriteProductModel`
   写 40007=型号序号 + 40008~40012=型号字符串；② **从站建站成功（EnsureConnected）即写当前型号**
   （`PlcService.SetCurrentModel` 缓存型号，建站成功自动写，PLC 不触发扫码也读得到）。版本化流程：
`ProductionCoordinator` 是**三通道状态机**（通道①扫码 40001/40004、通道②第1台相机 40002/40005、
   通道③第2台相机 40003/40006），**V2.13.5 起活跃通道=相机 ID**：`_activeCh = cameraId`，
   `PollNewRequest` 按相机表顺序轮询每台相机显式配置的请求通道，读到请求即 `BeginCameraChannel(cameraId,…)`
   （相机 ID → `IndexOfCamera` 反查下标取相机对象与点位表）。曾踩坑：把通道号当下标用（上相机通道=1
   当下标 1）导致"上相机触发误取下相机表、下相机触发越界，有效点位全回 3"（V2.12.5）。**相机通道地址
   （V2.12.6 起）收进相机表 `cameras[].plcRequestAddress/plcResultAddress`**（DataStore 索引，
   **V2.13.5 起 0=未配置通道、不参与轮询，废除"0=按相机序号自动"**：默认上=请求2/结果5、下=请求3/结果6，
   由旧配置迁移自动固化；**新增相机/第3台起必须与 PLC 协商后显式填地址**，未填则不参与 PLC 轮询）。
   相机触发前按窗口映射解析点位 → 按"当前型号→点位"查本相机映射表
  （先 `ModelStationPrograms` 型号表、型号没配表回退 `StationPrograms` 默认表）`PW` 切程序。
扫码枪列表经 `_coordinator.AttachScanners()` 注入（协调器比扫码枪先创建，用方法注入不用构造）。
   **轮询回调必须带重入互斥（V2.14.35）**：`PositionTimer_Tick` 入口用 `Interlocked` 令牌（`_polling`）
   串行化——`System.Threading.Timer` 不等待回调结束，某次回调执行超 100ms（PLC 从站断线重建/负载高/
   日志卡顿）会并发重入，两个并发回调同时看到"空闲(`_activeCh==ChNone`)+ 同一 PLC 请求≠0"会把一个
   请求触发拍两遍（开多个 Task 连发 T2、同点位并发取图/删源混图）；令牌一次只放行一个回调、重入的直接
   跳过（PLC 请求握手期间保持、跳过的拍下次还读得到，用"丢一拍"换"绝不重入双触发"）。改轮询入口
   先读这段；删除该互斥前先想"有没有谁在依赖重入行为"。
   **协调器重建换代守卫 + 启动磨合期（V2.14.36，与 V2.14.35 互补的另一条独立路径；V2.14.40 补三道修复）**：切型号
   `SwitchModel`/热更 `ApplyRuntimeConfig` 会 `Dispose` 旧协调器后瞬时新建 `Start`，旧协调器在途的
   `DoCameraShot` Task **没有取消机制停不掉**，而 PLC 请求在握手期间保持旧值——新协调器读完会对同一
   请求**二次触发相机**（连发 T2 + 两套并发取图/归档/删源互删对方源文件）。修复必须守住三层（改协调器
   重建/相机触发链路先读这一段，禁止只守一层）：① 新建协调器启动磨合期 `_startUtc`/`_startDrainMs`/
   `_drained`：`PollNewRequest` 在构造后 `_startDrainMs` 内一律不认领新请求，给旧 Task 写完 PLC 结果、PLC 读走并
   复位请求留窗口（磨合期后请求仍保持=上一代真没处理完，正常受理不丢请求）；② `DoCameraShot` try 开头
   与发 T2/T1 前检查 `_disposed`：已换代即收尾、**绝不把触发指令发出去**（相机不重复拍）；③ **判定即写照
   落 PLC 保留、但已换代时取图/归档/删源/显示全部跳过**（判定即写保留=PLC 能读完结果复位→磨合期满后不再
   触发——这是防二次触发另一半关键；取图归档跳过=防旧 Task 与新 Task 并发取图、互删 FTP 源、图发到已重建
   窗口矩阵，宁可这半拍无存档图）。换代与重入是【两道互补防线】：V2.14.35 防单协调器内回调重入、
   V2.14.36 防协调器重建丢认领，缺一不可。
   **V2.14.40 补三道修复（仍需同时遵守，缺一仍会双重触发）**：① **`DoCameraShot` 失败路径收口写 NG**——
   旧实现多个失败 return 路径（SetOutputFormat/SwitchProgram/TriggerAndRead 失败、防线1/2 _disposed）都不写
   PLC 结果，换代后旧 step1 不调，PLC 结果保持 0 → PLC 不复位请求 → 新协调器磨合期满读到请求仍保持 → 再发
   T2 → 双重触发。修复：局部标志 `plcResultWritten`——成功路径"判定即写"置 true；`finally` 里检测
   `!plcResultWritten` 补写一次 NG(2) 收口，任何失败/换代路径 PLC 都有结果可读、能复位请求（不检查
   _disposed，换代后 _plc 是 MainForm 复用同一实例仍可写；"写脏新协调器结果"由动态磨合期兜住）。
   ⚠️ 禁止回到"入口抢先写 2"方案：PLC 主站周期轮询结果、读到 ≠0 即复位请求，入口写 2 会让 OK 件在
   T2 判定中就被 PLC 误读成 NG 复位（正常拍一件 NG 一件）。② **磨合期改为动态值 `_startDrainMs = max(1200, 各相机 ResponseTimeoutMs 最大值) + 1000`**——
   原 1200ms < T2 超时 5s，磨合期满时旧 Task 还在等 T2 应答（T2 早已发出），新协调器受理即双重触发。动态值
   确保磨合期 > 旧 Task 最长耗时；③ **`KeyenceIV4Camera.TriggerAndRead`/`SendTrigger` 加 `Func<bool> stillAlive`
   回调**——V2.14.36 防线2 与"实际发 T2"间有竞态窗口（检查通过后、发 T2 前协调器被 Dispose，T2 仍发出）。
   `stillAlive` 在 EnsureConnected 之后、发 T2 前最后一刻调用，返回 false 放弃触发、不写 T2 字节进 TCP 流。
   `DoCameraShot` 调用处传 `() => !_disposed`，窗口收敛到最小。DeveloperModeForm 不传（默认 null=旧行为）。仍非完全
   原子（volatile 读 + 后续 Write），彻底根治需 CancellationToken（改动量大未实施，见 TriggerAndRead 注释）。
   改动 PLC 或相机通讯或握手流程必须同步 `docs/IrisVision.md`。
- **件轨迹日志族（V3.0.7，`ProductionCoordinator.LogPieceProgress`；现场"检测完不放行"的排查入口）**：
  现场出现"点位全拍完、软件显示 OK、产品不自动流出"时，**第一件事不是猜，而是 grep
  `【件轨迹】`**（`Select-String '【件轨迹】' 运行日志_*.log`）拿件级时间线：
  `新件开始 #N` → `点位进度 X/21` → `整件检测完成（含整件判定/SN/耗时）` → 之后的 `空闲等待中`。
  **看到"整件检测完成"之后只剩"空闲等待中"就说明上位机侧已无未完成动作**，产品不放行要查 PLC 侧
  放行条件（是否把结果 0/3 当异常、总结果何时复位、是否还等别的寄存器），别再回头怀疑上位机漏拍/覆盖。
  **四条红线**：① **这族日志只读不写**——`LogPieceProgress` 方法体内**绝不能出现
  `WriteCameraResult`/`WriteScanResult`**（TestRunner ㊲ 组按方法体切片断言），否则纯观测代码会变成业务逻辑，
  改变握手时序；② **整件完成判据 = 应检集合全部到齐**（遍历 `_pieceExpectedKeys` + `ContainsKey`，
  与 S7 中转 `IsPieceComplete` 同口径），**绝不用"已收拍数 ≥ 应检数"数个数**——PLC 多请求一个
  禁用点位（写 3 跳过）会提前凑满、误报"整件完成"；③ **必须有件号快照守卫**
  （`int pieceSeqAtStart = _pieceSeq;` + `if (pieceSeqAtStart == _pieceSeq)`）——判定即写后 PLC
  就能读走结果发下一件，而取图/归档（FTP 3~5s）可能拖到下一件开工之后，不守会把上一件遗留拍记成新件进度；
  ④ **空闲心跳（`IdleLogIntervalSec = 60`）两个受理入口都要复位起点**（`BeginScanChannel` /
  `BeginCameraChannel` 的 `_idleSinceUtc = default(DateTime)`），否则"上位机在正常等 PLC"与
  "上位机轮询已死"无法区分。回归锚点 = TestRunner ㊲ 组 21 条 + `run-all.ps1 -Module plc`。
  **V3.0.8 补三个沉默盲区（A/B/C，仍纯日志）**：① **盲区 A = PLC 数据区读失败完全静默**——
  旧 `if (ok && stationNo > 0)` 不成立就跳过，而 `ok == false` 只来自 `PlcService._dataStore == null`
  （从站未建站/重建/断线），日志与"PLC 没发请求"一模一样；现走 `NotePlcReadHealth(allOk, failDetail)`
  只打边沿（首次 `Warn` 带通道 `扫码请求(40001)` / `相机[名称] 拍照请求 D{n}` + 明写"不要据此判断
  PLC 没发请求"、失败态每 60s 补一条带持续秒数、恢复一条 `Info` 带此前时长，健康态静默），
  **两条受理路径读到请求前都补 `NotePlcReadHealth(true,null)`**，轮询末尾按 `readFail == null` 维持失败态；
  未配请求地址的相机返回 `true + 0` 不算失败（别误报）。② **盲区 B = 心跳不含轮询证据**——
  现打 `本段轮询 N 拍，约 X.X 次/秒`（`_idlePollCount` 计数、报完清零），正常 `PollMs=100ms` 约
  600 拍/60s ≈ **10 次/秒**（V3.1.2 订正笔误），明显偏少 = 走了 `SlowPollMs=1000ms` 慢速档或被拖住，"没请求"不可信。
  **【V3.1.2 修复】速率分母必须是"本段实际间隔"（`segmentSec = (nowUtc - _lastIdleLogUtc).TotalSeconds`，约 60s），
  且在刷新 `_lastIdleLogUtc = nowUtc` 之前取**——旧实现除的是空闲累计 `idleSec`（分子每段清零、分母只增不减），
  导致日志速率 `9.0 → 4.5 → 3.0 → … → 0.0 次/秒` 越除越小（2026-12-28 现场日志实锤）；"已连续 Xs"才该用累计 `idleSec`。
  回归：TestRunner ㊲ 组行为断言真实调 `PollNewRequest` 跑两段（第二段空闲约 240s 速率仍 8~12 次/秒）+ 源码防回退两条。
  ③ **盲区 C = 相机发送前排空残留应答静默**——`KeyenceIV4Camera` 排空循环里累加 `staleTotal` +
  前 80 字符摘要（CR/LF→`␍`/`␊`、不可打印→`.`），**仅在 `staleTotal > 0` 时**打 `Warn`
  "排空相机残留应答 N 字节（…属串位迹象）"，无残留零噪音、排空循环与时序不变。
  **三条都是只读观测**：边沿方法体内不得出现 `WriteCameraResult`/`WriteScanResult`/`Begin*Channel`
  （㊲ 组按方法体切片断言）。回归锚点 = TestRunner ㊲ 组 **53 条**（含 V3.0.8 盲区 A 行为 6 条 +
  源码契约 8 条；V3.0.18 新增 7 条：单调 NG 账本行为 4 + 源码锚点 3；V3.1.2 新增 7 条：
  空闲心跳速率行为 5 + 源码防回退 2）+ `run-all.ps1 -Module plc`。
  **V3.0.13 补最后一层盲区 = PLC 主站写入原始事件**（`PlcService` 订阅 `_dataStore.HoldingRegisters.BeforeWrite`
  += `OnMasterHoldingWrite`）：主站每次写保持寄存器（FC6 单写 / FC16 多写）在 NModbus 从站线程**当场同步回调**，
  不受协调器 100ms 轮询采样限制（PLC 写 1 后毫秒级又写 0 的窄脉冲也能抓到）；只记"值变化"（同值重复写跳过防刷屏），
  格式 `PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）`，未登记语义名的地址标"未登记地址"。
  **排查口径**：日志有 `D3: 0 → 1` → PLC 确实发过（往下查受理/相机/取图）；`0 → 1` 紧接 `1 → 0`（间隔远小于
  轮询）→ PLC 窄脉冲被撤回；整个等待窗口一条 D3 写入都没有 → PLC 根本没写 40003=1（查梯形图条件）；
  看到别的地址被写入 → PLC 寄存器映射写错。上位机自身写入（`WriteLocal/WriteLocalMulti`）由
  `[ThreadStatic] _localWriteDepth` 守卫排除，绝不误记为主站写入；纯观测、不改协议/握手/不写任何寄存器。
  回归锚点 = TestRunner ㊶ 组 `TestPlcMasterWriteTrace`（13 条，真从站+真主站写入 + 窄脉冲 + 写错地址 +
  上位机写入不误报 + 源码锚点）；改事件订阅/过滤逻辑必读 `PlcService.cs` 字段区注释与 `docs/IrisVision.md` §5.5。
- **本地数据报表（V2.18.2，`Services/ReportService.cs` + `Views/ReportForm.cs`，改前必读）**：
  MES 只收"SN + 整件总结果"（点表固定），现场判 NG 无法定位相机/点位/图，故本机 SQLite 记
  **件级 + 点位级**两级数据，界面【设置】→【数据报表…】查/导出。红线：
  ① **件边界 = 一次 PLC 扫码请求**（协调器 `BeginScanChannel` 调 `ReportService.BeginPiece`，
  与 S7 Aggregate 同口径）；`DeliverSerialNumber` 调 `SetSerial`（人工补录自动更正）；
  `DoCameraShot` 的 `finally` 调 `AddStation`（**失败路径也必须留痕**，判定失败/取图失败/换代放弃都记 NG）。
  ② **写库只入队、绝不阻塞生产**：复用 kaleidoscope `KxSqliteStore`（唯一写线程 + 批量事务 + WAL），
  所有 `ReportService` 调用异常一律吞掉只记日志——**报表故障绝不能影响拍照/握手/PLC 结果**。
  ③ **报表归 MainForm 所有**（`BuildServices` 创建、`SwitchModel` 只重建协调器复用同一实例、
  热更/关窗显式 `Dispose`）；协调器 `Dispose` **不结算在产件**（切型号/热更会重建，避免截半），
  结算发生在下一件 `BeginPiece` 与 `ReportService.Dispose`。
  ④ 结果编码与 PLC/MES 一致（0=无、1=OK、2=NG）；件总结果 **任一 NG 即 NG（NG 优先）**。
  ⑤ **UI 线程禁查库**：窗口查询/导出全走 `Task.Run` + `BeginInvoke`，并带"查询序号"防慢查询覆盖新结果。
  ⑥ 部署依赖 SQLite 三件套（`System.Data.SQLite.dll` + `x64/x86\SQLite.Interop.dll`），发布脚本已带；
  库文件默认 `Config/report.db`，`.gitignore` 排除 `Config/*.db*`。
  ⑦ **日志唯一写入者 = 库 `Kaleidoscope.Utils.LogHelper`（V3.0.5）**：宿主 `IrisVision/Utils/LogHelper.cs`
  只是**薄转发层**（`Info/Warn/Error/Error(string,Exception)` 四个方法直接转给库），**不再接管
  `LogAction`、不再自建任何写盘逻辑**。库的写法是**每条日志"打开-追写-关闭"**（`FileMode.Append`
  + `UTF8Encoding(true)` 写 BOM、`FileShare.ReadWrite | FileShare.Delete`），写完立刻释放句柄——
  **不要再改回常驻 StreamWriter**（那会锁住日志文件，软件运行期间记事本/PowerShell 都读不了），
  **也不要为了"文件更小"去掉 BOM**（现场 PowerShell 5.1 / 记事本按 ANSI 解释无 BOM 的 UTF-8，
  中文一律显示成乱码）。库的 `LogAction` 仍保留为"给其它宿主自定义出口"的通用能力，**本工程不设置它**。
  ⑧ **导出 Excel（V2.18.3）**：报表窗口【导出 Excel】用 `Utils/SimpleXlsxWriter.cs`（**零依赖手写
  OOXML + `System.IO.Compression`，禁止为此引 NPOI/ClosedXML**）生成 `.xlsx` 两张表（件级 + 点位明细），
  带表头加粗灰底、冻结首行、列宽；XML 特殊字符/非法控制字符必须过滤（否则 Excel 报"内容有问题"）。
  **窗口为无边框 + 自定义菜单栏**：拖动走 `ReleaseCapture + WM_NCLBUTTONDOWN`（P/Invoke 显式
  `EntryPoint`）；**最大化禁止用 `WindowState.Maximized`**（无边框窗会盖住任务栏），必须
  `Bounds = Screen.FromControl(this).WorkingArea` 并记 `_restoreBounds` 还原。改报表窗口先读这两条。
  ⑨ **显示上限可配置（V2.18.4）**：`report.maxRows`（默认 5000、硬顶 50000）由
  `ReportService.NormalizeMaxRows` 归一化（0/负数→5000、超大→50000，ConfigStore.ApplyDefaults 与
  服务双重兜底），窗口查询与文案统一走 `ReportService.MaxRows`——**禁止界面再写死 2000/5000**；
  结果达到上限时状态栏提示"缩小时间范围或按 SN 查询"，导出仍只导出当前结果并明确告知"仅当前 N 件"。
  ⑩ **工具条整行垂直居中（V2.18.58 红线，改任何绝对定位工具条都要读）**：报表窗筛选条
  （`_filterPanel`）原来给每类控件的 `Top` 写死设计常量（标签 15 / 日期框 11 / 胶囊壳 12 / 按钮 9），
  而这一行**四类控件的高度来源完全不同**：Label 是 AutoSize（高度恒等于字高、**不随 `Control.Scale`
  变**）、DateTimePicker 高度由字体决定（**设 Height 无效**）、SN 输入框壳带 32px 视觉下限（放大后 40px）、
  KxPillButton 按设计高 × 缩放（35px）。1.25 倍缩放后垂直中心实测 **27 / 25 / 32 / 28，最大差 7px**，
  用户实拍"这一行看着太不整齐"。**正解 = `LayoutFilterRow()`**：以筛选条 Padding 内可用区中心为基准，
  逐个控件算 `Top = 中心 - 自身高/2`；水平方向也改成"前一个控件右缘 + 固定间距"串联（标签 AutoSize，
  切英文后 "From"/"To" 比中文宽，固定坐标会让空隙忽大忽小）。**三条红线**：① **只写 Top/Left、
  绝不改尺寸**——布局回调里改尺寸会触发 Resize → 再算一次 → 双重放大（V2.18.43 事故）；② 挂
  `_filterPanel.Resize` + `Shown`（此时 `UiLayout.FitDialog` 已缩放完、胶囊壳已按最终尺寸生成）；
  ③ 宿主挪动过输入框后**必须调库内 `KxPillInputConverter.SyncShellFor(tb)`** 把壳重新同步
  （壳平时只在 `TextBox.Resize` 时跟随，**位置变了不会自己跟**，否则"胶囊和文字错位"）。
  **筛选条是工具条、不是表单**：库的 32px 输入框壳下限是给弹窗用的，这里按"与日期框齐平"
  压到 `max(字高+8, 日期框高+4)`（实测 27px），并同步按新壳高重算内缩量/宽度/右侧按钮位置；
  **只压壳、不动内层 TextBox**，且**只在本窗 `LayoutFilterRow` 里调**（库全局下限对其它窗体照旧生效）。
  ⑪ **菜单栏高度与三按钮（V2.18.59 红线，改无边框窗自绘标题栏都要读）**：`_titleBar` 高度
  **不写死**，由 `LayoutTitleBar` 按 `max(标题真实行高, 图标高) + TitleBarPadV×2` 现算并夹在
  `[34,50]`——设计 44 经 `UiLayout.FitDialog` 放大 1.25 倍会变 55px，而标题墨迹只有 17px、
  图标 25px，蓝条上下各空 19px（用户实拍"标题栏的 height 太大了"），现算后实测 **39px**。
  四条实现红线：① **量行高必须 `TextRenderer.MeasureText(..., NoPadding)`**，`Font.Height`
  是 22 而实际行高 24，差 2px 会让居中算偏；② **本方法会改 `_titleBar.Height`，而
  `_titleBar.Resize` 又订阅了它** → 必须有 `_layingOutTitleBar` 防重入令牌、且只在数值变化时才赋值，
  否则 Resize→改高→Resize 自激（幂等锚点：连调 5 次高度不变）；③ **三按钮高度 = 栏高、宽度按
  46:34 折算**——原来固定 46×34 垂直居中，55px 栏高里上下各空 10px，悬停只有中间一小条变亮
  （用户实拍"高亮区域都有很大的间隔"），满高后逐像素验证上下各 1px 都是高亮色；
  ④ **标题 Label 必须 `TextAlign = MiddleLeft` + 框高压到真实行高 + `Top` 用 `Math.Round`**——
   Label 默认 `TopLeft`，框被 `Control.Scale` 拉高后文字仍贴框顶，实测墨迹中心比蓝条中心偏上 3.5px
  （用户实拍"没有上下居中对齐"）；整除 `(h-高)/2` 会丢 0.5px，叠加后残留 -1px。
  回归锚点 = UiProbe ⑦ 组 V2.18.58 五条（副标题已删 / 菜单栏单行比例 / 整行垂直居中 ≤2px /
  壳紧凑档 / 横向无重叠）+ **V2.18.59 十二条**（高度收敛 / 三按钮满高 / Top=0 且 Bottom=栏高 /
  关闭钮贴右不重叠 / TextAlign=MiddleLeft / **离屏 DrawToBitmap 取墨迹包围盒断言中心偏差 ≤2px** /
  上下留白对称 / LayoutTitleBar 幂等 / 最大化后高度仍收敛 / 最大化后三按钮仍满高贴右）。
  ⑫ **日期时间选择一律用库 `KxDateTimePicker`（V3.0.1 起；宿主自研三件套已删除，别再新建）**：
  用户 2026-12 把"点整框弹日历 + 时钟表盘"封装进库（`Kaleidoscope.UI.WinForms.KxDateTimePicker`，
  库 V1.12.0 新增、V1.13.0 表盘重做为**真实双针时钟**：一组 1~12 数字 + 60 刻度、时针短分针长、
  两根直接拖着走、转一圈翻上午/下午；去掉【完成】键，选择即生效）。本工程 V3.0.1 起
  **只保留库这一处实现**——`Utils/DtpClickAnywhere.cs`（`NativeWindow` 子类化吞 `WM_LBUTTONDOWN`）/
  `Controls/DateTimePickerPopup.cs`（日历卡片）/ `Controls/ClockDial.cs`（圆形表盘）**已全部删除**
  （`IrisVision.csproj` 三条 `<Compile Include>` 同步删），**不要再把任何一套自研日期弹层加回来**
  ——两套并存会各修各的 bug、观感还会漂移，这正是"复用过来"要解决的问题。
  当前唯一使用者 = `Views/ReportForm.cs` 筛选条两个日期框，最小用法：
  ```csharp
  var dtp = new Kaleidoscope.UI.WinForms.KxDateTimePicker {
      Value = DateTime.Now,                       // DateTime?（未选 = 空、显示占位）
      DisplayFormat = "yyyy-MM-dd HH:mm",
      PlaceholderText = I18n.T("选择时间…", "Pick a time…"),
      Width = 155, Height = 30,                   // 筛选条紧凑档（库默认 190×40）
      AccentColor = AppTheme.PrimaryBlue          // 库默认靛青 #6366F1 ≠ 品牌蓝 (52,152,219)
  };
  ```
  **五条口径**：① `Value` 为空时取值处必须兜底（报表窗：起始 `?? DateTime.Today.AddDays(-1)`）；
  ② **尺寸由宿主显式给**——库默认 190×40 是"独立表单"档，塞进工具条要自己压到 155×30，
  并让 `LayoutFilterRow` 按真实高居中；③ **强调色必须显式覆盖**，否则与品牌蓝不一致；
  ④ **主题靠 `AppTheme.SyncKxThemeTokens()` 桥接**（`AppTheme.ApplyTo` 跳过 `Kaleidoscope.UI.WinForms`
  命名空间，不桥接的话深色主题下日期框仍是浅底深字）；⑤ **不要给库控件套 `UiRound`/Region 圆角**
  ——它自绘圆角输入框，套壳反而双重裁剪。
  **验证方式**：`TogglePopup()` 后按 `ClientSize == KxDateTimePickerLayout.CardWidth × CardHeight`
  认卡片窗口（内嵌弹层是库内 private 嵌套类，宿主探针拿不到类型）；**不要合成真实鼠标点弹层**
  （无桌面会话下失焦时序不稳），交互链路走公开方法 + 反射调 `OnMouseDown/Move/Up`。
  回归锚点 = TestRunner ㉞ 组（库契约 / 弹层布局常量自洽 / 表盘纯函数 / 主题桥接行为 /
  源码与 csproj 防回退）+ UiProbe V3.0.1 段（两框类型/格式/初值/强调色 + 真实弹层开合与内部控件不重叠）。
  ⑬ **首次自动查询时机与按钮恢复（V3.0.10 红线，改 ReportForm / DoQuery 前必读）**：**绝不在构造期
  （`ShowDialog` 前、句柄未创建）发起 `DoQuery`**——后台查询极快完成时旧回调 `if (!IsHandleCreated) return;`
  会把结果与 `_btnQuery.Enabled = true` 一起丢掉，按钮永久灰（现场"本地数据报表查询用不了"的直接根因）。
  现行口径：构造末尾仅当 `_report == null || !_report.IsReady` 时调 `DoQuery()`（早退分支同步写"未启用"提示、
  不启 Task、不碰按钮）；首次自动查询在 `Shown` 用 `_autoQueried` 一次性触发；`DoQuery` 后台完成回调只判
  `IsDisposed`（不判 `!IsHandleCreated`），窗口活着必回填并恢复按钮。回归锚点 = UiProbe `TestReportForm`
  V3.0.10 段 5 条（构造后按钮可用 / Show 后自动查询恢复 / 空库共 0 件 / 手动再点仍可用 / IsReady）+
  TestRunner ㊴ 组 ReportForm 源码三条。
- **相机 FTP 双文件归档 + 点位程序号（V1.12.18；V1.12.24 起取图改"扫目录取最新"，V2.14.37 起"事件路径优先"）**：现场方案是"一台相机=一个 FTP 目录、所有点位图混放"——FTP 目录只当**中转暂存区**：基恩士每次拍照生成 jpeg+iv4p 两个文件（**文件名不保证恒为 `0000`（现场实测有 `0084` 等任意编号），上位机不写死文件名**），上位机等图 = `WaitForFtpImage`：**V2.13.6 起事件信号加速 + 轮询兜底双保险**：
   MainForm.BuildServices 为每台相机 `ImageStore.AddMonitor` 启动 FileSystemWatcher，相机一推图触发
   `FtpFileArrived` → **① 记住"事件实际到达的文件路径"（`_ftpArrivedPath[相机下标]`，V2.14.37）
   ② 置位该相机 `ManualResetEventSlim`** → 等图流程立即醒来（消除纯轮询最长 200ms 的被动延迟）；
   事件漏报/失效靠 200ms 轮询 + `ImageWaitMs` 超时重扫兜底，不失图）。**取图（V2.14.37）改为"事件路径
   优先"：`WaitForFtpImage` 先 `TryResolveArrivedPair`（用事件文件主名找同名 jpeg+iv4p 配对 + jpeg
`IsNewerThanTrigger` mtime 校验新于本枪触发时刻）命中即取**——外源高频推图堆叠时照片不再被
    `ImageStore.FindLatestPair(dir)`"按目录修改时间取最新"顶成别的枪/旧图（现场实测取到 ≈18 枪前的图）、
    照片与 PLC 判定配对错乱；**事件路径为空/配对缺失/早于触发时刻才回退扫目录取图
    （V2.14.39 红线：jpeg 优先 + 同主名随附）**：基恩士每次触发生成的 jpeg+iv4p **必然同主名**
    （`0084.jpeg`+`0084.iv4p` 一对），`FindLatestPair` **必须先取写时间最新的一张 jpeg，再按同主名配对
    .iv4p、jpeg 一到立即返回**——两线缺一不可：① 旧版"jpeg 组取最新 + iv4p 组取最新、不要求同名"在目录
    堆叠多拍文件时把**不同两次触发硬凑成一队**（现场实测触发33 归档 `00032.jpeg | 00031.iv4p`，跨拍错配
    +误删配套 iv4p）；② 若先等 iv4p 才返回，jpeg 先到 iv4p 迟到的现场画面会被拖到超时（显示要的是
    jpeg、不是 iv4p）——iv4p 迟到/缺失时返回 iv4p=null + WARN，只少归档复盘副本、不丢图主体。
    改动取图配对逻辑先读这段再动，禁止各层各写一套。
   调 `ImageStore.SaveImageFilePair` 双格式原样归档
   （jpeg 显示/归档主体、iv4p 基恩士私有格式原样复制；**归档文件名（V2.14.11 定稿）= 相机源文件名 +
   "_" + 时间戳**，如 FTP 里的 `0084.jpeg/iv4p` → 归档 `0084_20260814_164022_461.jpeg` + 同名 `.iv4p`，
   **不再用 FileNameTemplate 模板渲染**，模板仅旧版 TCP/BR 取图兼容）后 **`DeleteSourceFile` 删除"实际归档的那对"
   FTP 源文件**（处理即删防同点位重复触发新旧图混淆；**超时兜底时只要目录里有图照样归档**，不再
   "有图不存"）。**存图定期清理（V2.14.12）**：`ImageConfig.KeepDays`（默认 30，0=不自动清理，
   在 DirTreeEditForm"存图保留天数"处可调）控制存图目录保留天数，`MainForm.BuildServices` 建完
   ImageStore 即调 `StartPeriodicCleanup()` 起后台定时器（启动 30 秒后首次、每天一次，线程池线程不卡 UI）；
   `RunCleanupOnce` 只扫 `SaveRootDir` 顶层目录：**快速路径**第一层目录名是标准日期
   （`{年月日}` 渲染的"2026.08.20"（V2.15.12 起点分隔）或"20260811"）按目录名直接判定过期即整棵删；
   **通用路径**目录名非日期时递归查整棵子树**所有文件**都早于阈值才删、还有新图保留（防误删）；
   单目录失败记日志跳过；**存图根目录是盘符根（如 `E:\`）直接放弃清理并告警，绝不删盘根子目录**。
   清理只动保存根目录过期目录、绝不动相机 FTP 取图目录；`Dispose` 停定时器（热更/关窗自动停）。
   改动存图清理逻辑必须同步本段与 docs/IrisVision.md（§4.3 ⑨/第六部分）。**SubDirs 层级禁止"完整路径当一层"（V2.14.22 血泪）**：`ImageConfig.SubDirs`
   每项只能是【一层目录名/规则】（如 `{年月日}`、`{SN}`、`{相机}`、`OK`、`NG`），**绝不允许把整条绝对
   路径模板（如 `E:\Images\{年月日}\{SN}\{相机}\{OKNG}`）粘成一个层级**——否则 `ImageStore` 整串带 `\`
   路径被 `Path.Combine` 直接拼接成"一层套一层"超长嵌套目录（实测 `年月日\SN\相机\NG` 重复 4 层），
   且随配置保存越叠越深；三层防御防线：① `ConfigStore.NormalizeSubDirs`（ApplyDefaults 加载/保存时，
   在 `EnsureCameraSubDir` **之前**）把含 `\`/`/` 的项按分隔符拆层、剥掉"盘符+根目录段"前缀（已现
   `E:\Images` 被粘成 `E:\Image` 少个 s 的拼写错误）、忽略大小写去重，脏配置不手改即自愈；②
   `ImageStore.RenderSubDirsToSegments`（SaveImage/SaveImageFilePair 共用）渲染后同样拆段/丢盘符/丢
   根目录末段重名前缀再拼接，运行时配置被改脏也不出嵌套；③ `DirTreeEditForm.OnOk` 保存前拦截——
   任一层级含 `\` 或 `/` 弹窗"每级只能是一层名字"并中止保存（从源头杜绝。改动 SubDirs 相关逻辑
   必须先读这三处，禁止各层各写一套。⚠️ **ImageStore 归 MainForm 所有，协调器 Dispose【不得】关它**（V2.13.6 修复：
   此前协调器 Dispose 调 `_imageStore.Dispose()`，SwitchModel 只重建协调器、复用同一 ImageStore，
   切型号后监听就被关掉、信号加速失效）；热更（ApplyRuntimeConfig）与关窗（FormClosing）由 MainForm
   显式 Dispose，旧 watcher 不泄漏。**现场相机映射（V1.12.22 定稿；V2.13.3 修正 FTP 目录；V2.13.4 相机编号=独立 cameraId 字段）**：列表第1台=**上相机**=`19.87.6.213`→FTP 取图目录 `D:\IV存图\2`（**真编号 `cameraId`=2**）；列表第2台=**下相机**=`19.87.6.212`→`D:\IV存图\1`（**真编号=1**）——编号=存图目录号（上→\2=相机2、下→\1=相机1）。⚠️ **相机真编号独立存 `CameraConfig.CameraId`，不能靠交换列表顺序实现**（V2.13.5 起 PLC 通道地址
   全部显式配在各相机 `PlcRequestAddress/PlcResultAddress`、与列表位置无关，交换不影响通道；但真编号
   与存图目录号绑定，靠交换列表会让"相机ID=列表行序"的旧兜底显示错乱，仍禁止交换）；修改编号只动
   设置页相机表"相机ID"列或 json `cameraId` 字段。**设置页相机表按 CameraId 升序【展示】/保存（V2.13.8 引入、V2.13.9 修正）**：`LoadCameraRows` 按 CameraId 升序排表格（1,2,3,…、未填编号排最后），但 **`CollectCamerasFromGrid` 保存时按行 Tag（`CameraRowTag.OriginalIndex`）恢复【原始配置顺序】落盘、新增行排最后**——排序只影响"展示顺序"、不影响"持久化顺序"。⚠️ **为什么保存顺序必须保持原始顺序（V2.13.9 血泪）**："前上相机后下相机"默认铺排（`DisplayConfig.DefaultWindowPointMap`/`AutoFitCameraStarts`）依赖相机【列表顺序】；若把排序后的行序（[下,上]）写回 `_cfg.Cameras`，任何触发"重新生成默认铺排"的路径（WindowPointForm 点"恢复默认"、相机点位表增删行/新增相机加点位致映射长度变化、ConfigStore.EnsureWindowPointMaps 重置）都会生成"先下后上"的翻转铺排 → 窗口编号语义翻转、窗口禁用状态错位（当时存全局 `WindowEnabled`，V3.0.0 起改按型号）（运行时 `(CameraId,StationNo)` 反查仍唯一不崩，但窗口与点位/禁用的对应错）。**`EnsureCameraIdentity` 补 CameraId 与 PLC 通道地址一律按 IP 匹配 `DefaultCameras()`（V2.13.9 起不再按下标 `defaults[i]`——列表顺序可能被手改 json/排序打乱，下标会张冠李戴）**；**相机ID全局唯一与孤儿映射校验（V2.13.11）**：相机 ID 是"窗口↔点位"反查的唯一关联键，**① 唯一性**——`EnsureCameraIdentity` 三遍分配（先收集已固定 ID→IP 匹配默认相机优先取真编号 213→2/212→1、不能被自定义相机抢→自定义相机取"第一个未被占用正整数"，替换行序 `i+1`，杜绝与默认真编号撞号），`SettingsForm.OnSave` 最开头拦截"两相机同号"（弹窗中止本次保存，0=未填不算重复），**`Save` 也补调 `EnsureCameraIdentity`**（新增相机 ID=0 写盘前统一补号）；**② 孤儿映射**——`DisplayConfig.PointMapValidForCameras`（有效 ID=`CameraId>0` 真编号、0 行序兜底，与铺排/反查同一把钥匙）全校验映射条目 CameraId 能否在相机列表反查到，`EnsureWindowPointMaps` 重置条件与 `ResolveWindowPointMap` 运行时防御双端共用（加载/保存清理+运行双保险），**改号/删相机后旧映射（旧 ID 变孤儿）自动重置该型号默认铺排、即写即用新编号**，禁止新增第三方手写"只看长度不看 ID"的映射校验（R1：改号后该相机全部点位跳 3 罢工）。⚠️ **存量配置顺序迁移（V2.13.9）**：V2.13.8 期间已保存过（cameras 已落成 `[下,上]`）的 json 光靠"保存恢复原始顺序"救不了，`ConfigStore.EnsureDefaultCameraOrder` 在**加载时**检测"两台默认相机恰好颠倒（IP 212 在 213 前）"自动换回 `[上, 下]`（自定义相机/单台默认/已正确顺序不干预）。相机字段本身仍只以 CameraId 为关联键（点位映射/PLC 通道/存图目录），排序是"整理展示顺序"，不是"改编号"，相机编号仍只能改相机ID列或 json。`CameraConfig.Name/FtpUploadDir` + `DefaultCameras()` 一处改。⚠️ 上/下相机的 **FTP 取图目录与安装位置相反配对**（上相机推到 `\2`、下相机推到 `\1`，现场实测相机推图目标如此）；旧版本曾写成"上→\1、下→\2"导致"触发相机正确、取图拿到对面相机"的错位 bug（V2.13.3 修复），**改相机 IP/目录仍只动 `DefaultCameras()` 与 `appconfig.json` 的 cameras 段**。**V2.8 型号映射预置也在 `DefaultCameras()`（与默认配置一致；**V2.18.48 客户换型定稿**：上相机 U171-A 点位 1~17（3/4→P002、5/6→P004、7→P003、8→P005、9→P006、10→P008、11→P009、12/13/15/16→P010、14→P011、17→P012）；上相机 Z121-A/C 点位 1~11、13、18（13 条）、Z121-B 点位 1~7、9~11、13、18（12 条；**V3.0.0 移除无程序点位**：A/C 去 12/14/15/16/17、B 再去 8，`ConfigStore.RemoveZ121NonShootingStations` 按"型号+点位+旧默认程序号"精确匹配迁移、幂等）（仅点位 7/8 不同：A=19/20、B 无 8（7=30）、C=31/20，其余 10 条相同：1→13、2→14、3→28、4→15、5→16、6→18、9/10→21、11→23、13→24、18→27〔**V2.18.70 定稿：Z121-B 点位 18 = P024**（客户 2026-12-12 指出，与点位 13~17 同程序）；A/C 仍 P027，已部署配置由 `ConfigStore.FixZ121BStation18` 自动迁移——只命中旧默认 27，现场手工改过的值一律不动、幂等〕）；下相机 U171-A=P000~P003、Z121-A/B/C=P005~P007**）；型号候选预置 `ProductModels=["U171-A","Z121-A","Z121-B","Z121-C"]`，改型号映射/加新型号优先走界面（设置页"产品型号"下拉 + WindowPointForm 型号下拉），不手改 json。**点位区分靠程序号（V1.12.25 起按相机分表，V1.12.26 支持任意台相机+下拉选择，V2.8 起按产品型号分表，重要）**：现场是"28 个窗口点位对应两台相机分工拍摄"（不是每台相机拍全部点位），且各相机程序库互相独立，所以点位→程序号映射**必须每相机一张表**，**且同一台相机在不同产品型号下程序号/点位归属不同**（如"上相机"型号 U171-A 用 P000~P012、型号 Z121-A/B/C 用 P013~P031），故再**按型号分表**：`CameraConfig.StationPrograms`（`List<StationProgramItem>`，`{stationNo,programNo}`，JSON `stationPrograms`）作"默认/不区分型号"表 + `ModelStationPrograms`（`[{modelName,programs:[{stationNo,programNo},…]}]`，JSON `modelStationPrograms`）每型号一张；运行时 `ResolveProgramForStation` 先查当前型号同名表（大小写不敏感）、型号没配表回退默认表、仍无该点位就不切换。型号候选走顶层 `ProductModels`（预置 U171-A/Z121-A/B/C，设置页可手输加入）。设置入口与"窗口↔存图点位"矩阵**同页混排在 `WindowPointForm`**（**相机 + 型号双下拉**（V2.12.4 起型号下拉**只列真实产品型号、默认选中与主界面标题栏型号一致**；"默认（不区分型号）"项已移除，`StationPrograms` 默认表仅作型号没配表时的运行时回退、界面不再编辑，只编辑对应型号的 `ModelStationPrograms`）+ **点位/程序号两列下拉选择**（V1.12.26）：**点位列候选=窗口映射点位（数量=窗口数，点位默认=窗口编号、互换/个别调整仍用同一集合）**、**程序号候选="不切换"+0~127（0 合法；程序数量与具体编号由相机程序库决定、与窗口数无关，现场动态选）**；点位不拍直接删行、"不切换"=保持相机当前程序〔V2.18.36 起语义修正：不切换=保留点位行、程序号存 -1，不再用 -1 删行〕）。**新增相机也自动有自己的独立映射表**：SettingsForm 相机表加一行即新相机（`LoadCameraRows` 把来源配置挂行 Tag、`OnSave` 经 `CollectCamerasFromGrid` 复用 Tag 对象保留 `StationPrograms`+`ModelStationPrograms`，映射配好后点保存不会丢；新增行 Tag=null→保存时建空表）。触发切程序在 `ProductionCoordinator.TriggerOneCamera`：先按"本轮该相机要填的窗口"（`_nextWindowIndex + idx`，与 FinishAll 环形窗口分配一致）经 `ResolveStation` 得点位 → `ResolveProgramForStation` 查**本相机当前型号表** → 命中先 `SwitchProgram`（`PW,nnn`，**`ProgramNo >= 0` 才发，0 也是合法程序号，失败即中止该相机**）再 `T2`、**未命中不切换**（不再读固定 `CameraConfig.ProgramNo`——该字段 V1.12.25 起废弃，仅旧配置兼容）。**PW 同程序号跳过（V2.14.19 节拍优化）**：`KeyenceIV4Camera.SwitchProgram` 缓存"上次成功切到的程序号"（`_lastProgramNo`，锁内读写），目标程序与缓存一致直接 `return true`、**不再重发 PW**——现场相邻点位常是同一程序（U171-A 上相机 点3/4→P002、点12/13→P010），一次 PW 往返+相机切换实测 200~390ms（比 T2 还久）纯浪费，跳过即省；⚠️ **连接重建（断电/断线/超时重连）必须在 `EnsureConnected` 连接成功处把缓存重置为 -1**，否则相机恢复默认程序后缓存骗过跳过、会拿默认程序错拍（该点位拍出无意义图）——改 PW 相关逻辑先检查这条防线；DevTest 手动切程序走同一实例会刷新缓存，不冲突。`.SetOutputFormat`（`OF,nn`，配置非空才发、失败即中止）在切程序之前；注意 **`OutputFormat` 必须恰好 2 位数字**（"00"~"03"），配置非法会让该相机触发直接失败（`SetOutputFormat` 校验长度/数字后 false）；`SwitchProgram` 程序号越界会**自动夹到 0~127**（配置 128+ 不报错而是切到 127）。V2.7 起点位来源 = PLC 请求 `40002`/`40003` 里带的点位编号（触发前再按窗口映射确认归属相机，不再有单独的点位寄存器）。存图文件名默认加时间戳后缀（`ImageConfig.FileTimestampSuffix`）。**取图方式仅保留 Ftp**（Tcp/BR 代码留作旧配置兼容、设置窗体不再提供 Tcp 选项）。改动相机通讯/归档流程必须同步 `docs/IrisVision.md` 第四部分与默认配置。
- **相机应答↔指令匹配（V2.14.34 红线，"NG 被误报 OK"根治）**：基恩士无协议帧**不带"应答哪条指令"
  的标识**，只能靠上位机按顺序等；而相机应答是异步的（T2 拍照+判定 200ms~数秒），节拍压紧时上一拍
  滞留的旧应答（可能正是 `RT,...,OK` 帧）会顶着当前指令的真应答。**读相呼应答必须校验"本条指令的
  应答"而非"读到什么用什么"**——`KeyenceIV4Camera.SendCommandAndReadLine` 三层防御（新增/改动相机
  通讯如读应答相关，必须先对齐这三点，禁止各层各写一套）：
  ① **发指令前非阻塞排空 `_stream` 已缓冲旧帧**（`while (_stream.DataAvailable)` 读掉，只读"此刻已可读"
   不等待、节拍无损；排在发送前，流里只可能有旧残留、不可能吞掉本条应答）；
  ② **读到的行校验期望前缀**才返回（各指令：T2/RT→`RT`，PW→`PW`，PR→`PR`，OF→`OF`，T1→指令名，
   `ER` 一律视为合法应答——它是本指令错误回执，必须交给调用方判失败，**不能当残留丢弃**）；读到不
   匹配行（残留/串位帧）记 Warn 丢弃、继续读；5 个调用点（TriggerAndRead/SwitchProgram/
   ReadProgramNo/SetOutputFormat/SendTrigger）已全传前缀，**新增调用点必须带**；期望前缀 null/空=
   退回"读到一行用一行"旧行为（仅供旧代码兼容）。
  ③ 读不到匹配行而超时 → 返回失败 + 断连标记，走既有"失败=NG"路径。
  **`ParseResult` 判定同步红线**：详细格式扫描响应**全部**字段，任一明文 `NG` 即判 NG（复合工具
  判定"任一工具不良=整体不良"，绝不因只认第 2 字段漏 NG）；无 NG 且有明文 OK 才判 OK；完全无明文
OK/NG 才回退标准格式逐位判定。改动相机读应答/判定逻辑必须同步 `docs/IrisVision.md` 第四部分
   "应答-指令匹配与残留排空"段落与默认配置说明。
   **触发计数跳变检测（V2.14.38 排查辅助约定）**：详细格式 `RT,计数,OK,...` 第 1 字段=相机合计
   触发编号（每次实际触发 +1，含外部触发源）。`TriggerReadOutcome.TriggerNo` 透出该值，`TriggerAndRead`
   对照每相机 `_lastTriggerNo`——跳变 >1 记 WARN"检测到触发计数跳变：X→Y（两次T2之间被外部额外触发
   N次）"、计数回退记 WARN（断电重启/复位），正常每次 +1 不刷日志（节拍无感，仅现场远程定位"外部
   第二触发源"用）。改动此检测须同步 docs 第四部分与 CHANGELOG。

- **删除/清理旧代码的自检纪律（必须遵守，2026-08 血泪总结）**：删除"旧配置兼容/冗余判断"这类代码时，先分清两类再动手：
  - **真·旧配置兼容**（可删）：为"旧版本缺字段/旧格式"写的兜底，项目未上线时是死代码；
  - **防 NRE 的空安全**（不可删，否则留坑）：`obj.Prop.Trim()`、`obj.Method()` 这类链式调用，删掉外层判空后，配置被手改成 null/空值时直接崩溃。
  - 删除后**必须逐处校验**：① 被删判空保护的对象在"所有调用路径"是否恒非 null（尤其 json 手改、跨窗体传参、列表元素）；② 用 `?.Trim()...==true` 这类空安全写法替代裸链式调用（语义不变、只防崩溃），**而不是**加回旧兜底逻辑；③ 构建 + 冒烟测试必须跑，另做一次"故意破坏输入"推演（如把配置里字段手写成 null/空串，代码是否还会崩）。改完自问三遍："删掉的这段保护，有没有谁还在依赖它？"

- **WinForms 鼠标事件"命中与冒泡"红线（2026-08 血泪，做"双击/点击生效"先读这条）**：
  判断某控件上"点击/双击有没有反应"，先想清两个问题，否则白改：
  ① **真实命中目标是谁**：鼠标双击落在**最内层的子控件**上（如图像区 PictureBox 用 Dock=Fill 占满整窗，双击必落它），不会"自动落到父 UserControl"；
  ② **事件冒不冒泡**：WinForms 中带 `Mouse` 前缀的（`MouseClick`/`MouseDoubleClick`/`MouseDown`…)**会**沿父链冒泡；不带前缀的（`Click`/`DoubleClick`）**不冒泡**。
  - 要做"整窗口都响应双击"最稳写法：**直接订阅最内层子控件（PictureBox）的 `MouseDoubleClick`**（参考 `CameraDisplayControl.HandleDoubleClick`），因为它在真实命中点、必然触发、不依赖冒泡。别用父控件 `OnDoubleClick` 重写（不冒泡→没反应），也别赌父 `MouseDoubleClick` 冒泡（部分环境不稳定）。
  - **headless / 无桌面交互会话下，合成鼠标事件（`mouse_event`、`SendMessage WM_LBUTTONDBLCLK`）无法触发 WinForms 双击**——WinForms 对双击有内部状态/计时免疫，合成事件被吞，不能用来验证"是否生效"。
  - 要验证"双击→放大→还原"这类 UI 行为，用**进程序 harness 反射调用 `protected OnMouseDoubleClick`** 注入到真实命中控件（PictureBox），再反射读私有字段断言结果（`_fullScreenForm` 是否非空、`_windows[?]` 是否同一），这是本项目经过验证的可靠手段（见临时验证脚本思路）。

- **品牌与图标单一来源（V2.16.5，必须遵守；V2.16.9 起工程彻底更名）**：软件显示名中文"光阑视界"/英文"IrisVision"（主窗体标题 `I18n.T("光阑视界","IrisVision")` + AssemblyTitle/Product）；**工程名 / exe 文件名 `IrisVision.exe` / 命名空间 `IrisVision.*` / 单实例互斥名 `IrisVision_SingleInstance` 统一为 IrisVision**（V2.16.9 由 CommandCenter 彻底更名，项目未上线、不兼容旧名；此前 V2.16.5 曾保留旧 exe/命名空间名，现已作废）。图标唯一来源 `IrisVision/Resources/app.ico`（`app.png` 源图重制 7 层 16~256 多尺寸），经 csproj `<ApplicationIcon>` 打进 exe——exe 文件图标/资源管理器/桌面快捷方式/任务栏（运行中+固定）自动取它；9 个窗体标题栏图标统一走 `Utils/AppIcon.Get()`（取自身 exe 内嵌图标，设计时返回 null，失败返回 null 绝不拖累启动），禁止各窗体各写一套取法、禁止按文件路径读 Resources（现场不部署它）。桌面快捷方式用 `IrisVision/tools/Create-DesktopShortcut.ps1` 一键建"光阑视界 IrisVision.lnk"（`IconLocation=exe,0`）。换图标=重制 app.ico 多尺寸 + 重编 + 重跑快捷方式脚本；品牌/图标改动同步 CHANGELOG + README + docs 主文档第一/八部分 + 操作说明书中英。

- **软件授权铁律（V2.18.4 起 ECDsa 体系，取代旧 MD5；涉及授权/激活/签发必须整段读完）**：
  **唯一事实源在库内（V3.0.14 起适配库 V2.10.10+ 原生授权核）**：
  `ThirdParty/kaleidoscope/Kaleidoscope/Security/LicenseGate.cs`（薄封装：门禁状态机/验签/指纹/
  水位全部在 `native/KxSecurityNative/` 编译出的 x64 `KxSecurityNative.dll`，`KxNative.cs` 按
  .def 序号 1..15 加载）、`LicenseCodec.cs`（产品常量 + `GetDeviceCodePrefix`/`GetProductName`/
  `BuildDeviceCode` 转发 native）、`LicenseCodec.Full.cs`（托管全量算法：payload 布局/Base32/
  验签——**只给签发工具与测试源码链接，不再编进 Security.dll**）、`LicenseIssuerCore.cs`（签发核心，
  同样只在签发工具/测试源码链接）。
  **原生 DLL 部署红线（V3.0.14）**：`KxNative` 只在进程 `BaseDirectory`（exe 同目录）按绝对路径
  加载 `KxSecurityNative.dll`，**缺失 → 所有授权判定按未激活从严锁定（Debug 开发兜底也不会生效）**。
  `IrisVision.csproj` 的 `BuildKxSecurityNative`（BeforeBuild 调库 `Tools/build-native.ps1
  -Configuration $(Configuration)`，需要 VS “C++ 的桌面开发”工作负载）+ `CopyKxSecurityNative`
  （AfterBuild 拷到 `$(TargetDir)`）负责普通构建；`build-obfuscated.ps1` 先把 `bin\Release\KxSecurityNative.dll`
  补进暂存目录 `bin\Obfuscated-obf`（供 ConfuserEx 解析依赖），`[5/7]` 库 `harden-release.ps1` 会把它替换为
  `KX_RELEASE_GUARD` 版（反调试 + 启动自校验 + 内嵌独立完整性公钥，V3.0.20 起）并打进 release zip
  （`integrity.dat` 受保护清单含它）。**新增构建入口/发布脚本必须同步带这份 DLL**。
  **宿主必须 64 位进程（V3.0.15 血泪）**：原生核只有 x64，`IrisVision.csproj` 必须保持
  `<Prefer32Bit>false</Prefer32Bit>`（AnyCPU Exe 不写时 MSBuild 默认生成 `32BITPREFERRED` 32 位
  进程 → `LoadLibraryEx` 加载 x64 DLL 失败 → 授权窗红字"无法加载授权组件 KxSecurityNative.dll"、
  设备ID/设备码为空、Debug 兜底一并失效）。TestRunner ㉑ 组读宿主 exe COR 标志防回退
  （0x1 ILONLY，无 0x2/0x20000）；`smoke.ps1` 按"本次启动新增日志"检查 `[授权] 初始化：产品=IrisVision`
  且无"无法加载授权组件"。**禁止改回 true / 去掉该属性**。
  **库 Release 自动混淆（V2.10.12）只挂在完整 `Kaleidoscope.csproj` 上**；IrisVision 分层引用
  `Kaleidoscope.Security.csproj`（不引完整库），发布链由 `build-obfuscated.ps1` 经库
  `obfuscate-host.ps1` 同批混淆 `Core/Stores/Security/Hsl` 4 个分层 dll + `IrisVision.exe`
  （V3.0.19 起；`Kaleidoscope.UI.WinForms.dll` 与第三方 dll 不混），原生核本身已无托管可读逻辑。
  库 `Tools/harden-release.ps1`（guard native + 反调试 + `integrity.dat` 签名链，需厂商私钥）
  **V3.0.20 已接入发布链；V3.0.21 起按库 V2.11.5 移到 `[5/7]`**：`build-obfuscated.ps1` 调它把原生核换成
  `KX_RELEASE_GUARD` 版并生成签名 `integrity.dat`（13 个受保护文件 + `VERSION` 行 = exe FileVersion
  主.次.构建），`[4/7]` 先过 ConfuserEx 第二层、`[7/7]` 打包前再用 `make-integrity.ps1 -Verify`（带
**完整性私钥三重分离（V3.0.23）**：① 与激活码私钥分离；② **与其它项目分离**（V3.0.23 起本项目用**专属**完整性密钥对，不再与 RFIDPostPro 等项目共用）；③ 私钥/公钥分离（私钥 `tools\IntegrityKey\*.key` DPAPI 保护、gitignore 排除、只在厂商电脑；公钥 `tools\IntegrityKey\integrity-pubkey.txt` 入库）。**header 与公钥改为构建期注入**（库 V2.11.7）：宿主 csproj 的 `ProjectReference` 传 `KxIntegrityHeader`/`KxIntegrityPubKeyB64`/`KxIntegrityInjected=true` → 库 csproj 生成 `KxIntegrityConfig.cs` 编进 `Kaleidoscope.Security.dll`；native 侧同组值经 `build-native.ps1 -IntegrityHeader/-IntegrityPubKeyB64` 编译进 native。**库的 `#else` 回落值故意不变**（那是"未注入的其它宿主"的路径，动了会让它们的清单验签全失败）；
`IntegrityGuard.PubKeyB64` 同值 → **已改为构建期注入，不再硬编码**
  主程序唯一入口 `IrisVision/Utils/LicenseRuntime.cs`（Initialize/WarmupAsync/Refresh/IsAllowed/GetDeviceCode/
  TryActivate/StateText），**禁止在界面或业务层直接拼激活码、算指纹、比日期**；
  库另提供 `LicenseGate.CheckFeature(int featureId)`（1=启动采集 2=周期巡检 3=上报发送 4=导出记录
  5=保存配置 6=诊断探针）多点特性校验，宿主当前只用 `IsProductionAllowed`，需要更细粒度防单点开关时再接。
  **产品身份**：`ProductIrisVision = 0x4952`（ASCII 'I''R'）、设备码前缀 `IRIS`、展示名 IrisVision；
  设备码格式 `IRIS-<指纹8hex>-<挑战8hex>-<校验4hex>`（8-8-4），挑战按"指纹+30天档"确定性派生、档内恒定。
  **算法**：ECDsa P-256 + SHA-256；payload 16 字节（产品 u16、指纹 4、挑战 4、类型 1〔P=永久/T=试用〕、
  天数 1、起始日 u32〔自 2000-01-01 起的天数〕），签名 64 字节，Base32 编码。
  **算法实现双份同源（V3.0.14 起）**：程序侧验签/设备码/native 载荷在
  `native/KxSecurityNative/src/kx_security.cpp`，签发侧在 `LicenseCodec.Full.cs`（`LicenseIssuerCore.IssueActivationCode`
  调用）；**payload 布局或设备码算法改一处必须同步另一处并重编 `KxSecurityNative.dll`**，否则
  "工具发的码程序不认"。
  **私钥边界（防破解的全部承诺）**：私钥 `LicenseSignKey.dat` 只在厂商电脑（默认 DPAPI(CurrentUser) 保护、
  `KXLSK2:` 前缀、库 `.gitignore` 已排除；导出 `*.plainkey` 也排除），**主程序只内置公钥**——没有私钥
  数学上无法伪造合法签名，这是"主程序无私钥"唯一可承诺的防护；不做反调试/反注入（易绕过、误伤售后），
  重打包防护靠宿主混淆发布链。**换钥=所有已发激活码作废**（重决策），`GenerateKeyPair` 拒绝覆盖已有私钥。
  **签发工具**：`ThirdParty/kaleidoscope/Tools/LicenseIssuer/`（WinForms 小工具；源码链接库内两文件、
  单 exe 零 DLL；GPL 无关）。GUI 粘贴设备码即出码；CLI `--issue/--generate/--status/--protect/--export-key/
  --import-key`；`AttachConsole` 等 P/Invoke 已显式 `EntryPoint`（混淆红线）。
  **门禁语义（V3.0.25 已加严 —— 与 V2.18.4~V3.0.24 的旧口径相反，勿按旧口径改回去）**：
  旧口径是"不得加严"（未激活只置灰【设置】→【系统配置】菜单项，PLC 轮询/相机/扫码照跑）。
  **V3.0.25 起按用户明确要求加严**：未激活 / 试用到期 / 指纹不符 / 完整性校验失败 →
  **上位机不与任何现场设备通讯**（汇川 PLC 不再监听 502、基恩士相机不建连、S7-300 不写 DB1、扫码枪不连），
  产线无法生产。**统一放行口 = `LicenseRuntime.CommsAllowed`**（= 既有 `IsAllowed`，不另立标准）；
  现场可读原因 = `LicenseRuntime.CommsBlockReason`；"启动瞬间还没判定"与"已判定为无效"用
  `LicenseRuntime.LicenseDetermined` 区分（文案不同，别混说）。
  **五道闸**（缺一不可）：`PlcService.EnsureConnected` / `KeyenceIV4Camera.EnsureConnected` /
  `S7RelayService.EnsureConnected` / `ScannerTcpService.Worker`（**不能放 `Open()`** ——
  放那里激活后线程永不启动、必须重启软件）/ `ConnectionMonitor.Tick`（**主动断开已连设备** ——
  授权可能在运行中失效，只拦"新建连接"等于管控没生效）。闸一律放在 `EnsureConnected`
  **最前面**（早于"已连接就 return true"的早退分支）。断开走各服务的 `DisconnectForLicense()`
  （**幂等**：已断开直接返回，每 2 秒被心跳调一次，无条件打日志会刷屏）。
  **自动恢复**：判定完成后由 ConnectionMonitor 节流重连接回（≤5s，实测约 1s），**无需重启软件**。
  **死锁防护（不可动）**：【设置】按钮与【软件授权】菜单项**永不置灰**（否则进不去授权=死锁）。
  旧文案「生产检测不受影响」**已删除**（现在是错的），回归用例 `TestLicenseCommsGate` 防回退。
  **【V3.1.0 口径订正 + 三条实测事实，改授权相关文案前必读】**：
  - **要激活的是"跑本软件的每一台电脑"，不是"现场设备"**（PLC/相机/扫码枪没有"激活"这回事）。
    V3.0.25 的文档原写"现场每一台**设备**的软件都已激活"→ 歧义（会被读成现场设备），已改。
  - **一机一码**：设备码绑**本机硬件指纹**（MachineGuid + 主板/磁盘/CPU 序列号 → SHA256 前 4 字节，
    见库 `native/KxSecurityNative/src/kx_security.cpp` 的 `CollectFingerprint`）。
    拷整目录到另一台电脑 → 指纹不符 → 停止通讯（不会误放行，这是设计意图，别当 bug 修）。
  - **设备在不在场 / 在不在线完全不影响激活**：判定是**纯本地**的
    （读本机 `MainSetting\LicenseState.ini` + 验签 + 比对本机指纹），不联网、不碰任何现场设备。
  - **升级掉不掉授权取决于升级方式，不取决于版本号（黑盒实测）**：
    覆盖解压（保留 `MainSetting`）→ 授权延续、通讯自动恢复；
    整目录替换 / 卸载重装 → `MainSetting\LicenseState.ini` 丢失 → 未激活 → 停产。
    **现场部署口径：升级必须用「覆盖解压」**（发布包 16 条目不含 `MainSetting`，覆盖天然安全）。
  - **版本水位只增不减（ini `[License] MaxVersion` + 注册表 `MaxVersion`）**：
    跑过新版本再回滚旧版 → 旧版判「程序版本回退，已按过期处理」→ **停止通讯 → 停产**。
    现场回滚必须先清这两处水位。此机制在**库 native** 里（`EnforceVersionWatermarkLocked`），
    **跨宿主共用** → 要改必须按库的红线走（升库版本 + 跨宿主影响评估）。
  **现场升级告示**：升级前必须确认**每一台运行本软件的电脑**都已激活，否则升级即停产
  （CHANGELOG V3.0.25「现场影响」，口径订正见 V3.1.0）。
  未激活每小时提醒一次（启动时只给状态栏提示、不弹窗，不打扰开机）；激活成功关窗即重查解灰，不用重启。
  **【V3.1.1 状态栏授权提示＝常驻状态，不是"一次性文案"】**：左下角状态栏 `lblStatus` 是**多方共写**
  的控件（协调器流程状态 `OnStateChanged` / 一次性提示 `ShowStatusMessage` / 型号切换绿字 / 授权告警），
  谁最后写谁生效。红字若按"写一次就算数"处理 → 没人擦除它，而协调器 `SetState` 对相同状态不重复发、
  未激活期间流程状态被冻结 → **激活成功后红字赖在屏上**（现场实报：工控机上激活成功仍显示红字，
  重启软件才正常）。铁律：
  ① 状态栏写入**只许走唯一入口** `MainForm.WriteStatusBar`（禁止旁路直接写 `lblStatus.Text`）；
  ② 授权无效时红字**独占**状态栏（现场必须一直看得见"设备连不上"是授权原因，不被流程状态文案冲掉）；
  ③ 授权放行时状态栏**立刻交还**流程状态（`RestoreFlowStateToStatusBar` 主动写回，红字即刻消失）；
  ④ 授权结论**缓存**在 `_licenseAllowed`，只刷新于三个低频点（启动同步/激活成功后/每小时巡检）——
     状态栏写入点含协调器 100ms 级高频路径，在那里问 `LicenseRuntime.IsAllowed` 会走 native 完整性校验，
     违反 `LicenseRuntime.CommsAllowed` 注释里"绝不能挂到协调器 100ms 轮询路径上"的禁令。
  回归锁：`TestLicenseStatusHint`（㊱-c 组，纯函数 `MainForm.AuthorizationHintOwnsStatusBar` + 源码锚点）。
  状态文件 `MainSetting\LicenseState.ini`（gitignore 绝不入库）；
  Debug 构建有 90 天兜底（从 exe 编译时间起算、**重编即续**），仅开发方便（`KX_DEV_LICENSE=0` 可关，测试必须关）。
  `LicenseGate.Refresh()` 在 NotActivated/FingerprintError 分支早退、不写防回拨水位——测试不会污染开发机注册表。
  **旧体系已删除**：`Services/SoftwareActivation.cs`（MD5 RunHash）与 `tools/auto_activate.*` 三件套已删，
  旧 `MainSetting.ini [RunHash]` 授权码全部作废，不要再加回来。
  **回归锁（隔离红线）**：TestRunner ㉑ 组 + ㊱ 组（V3.0.25 新增）+ UiProbe ⑤ 组。测试只用**临时目录现场生成的临时密钥对**
  （`LicenseIssuerCore.KeyFilePath` 覆盖）+ `LicenseGate.StateIniPathOverride` + `RegRootOverride` +
  `KX_DEV_LICENSE=0`；**绝不碰真实私钥、真实 LicenseState.ini、真实注册表根**。
  **V3.0.14 测试编译口径**：`LicenseCodec.Full.cs`/`LicenseIssuerCore.cs` 已不在 `Kaleidoscope.Security.dll`，
  `tests.ps1` 先用 Roslyn csc 把它们现编成临时 `bin\Debug\cc_test_kxfull.dll`，TestRunner 以
  `extern alias KxFull;`（`FullCodec`/`FullIssuer` 别名）引用；`LicenseGate` 与精简版 `LicenseCodec`
  （native 转发）仍来自 `Kaleidoscope.Security.dll`。㉑ 组含原生断言：DLL 位于进程目录、指纹可采集、
  原生设备码与托管全量实现一致、未激活 `CheckFeature(1)` 拒绝、AgingTestSystem 产品表，以及
  V3.0.15 的 64 位防回退 3 条（宿主 exe 为 IL 程序集 / COR 无 32BITPREFERRED+32BITREQUIRED /
  测试进程 64 位）。授权改动必须同步
  `README.md` 授权章节、`docs/IrisVision.md` 授权部分与 `CHANGELOG.md`。

## 关键文件导航

| 文件 | 作用 |
| --- | --- |
| `IrisVision/Views/MainForm.cs` | 主窗体：标题栏 + 窗口矩阵 + 事件接线；**标题栏型号下拉 cmbModel（V2.8，操作员直接切型号，见 SwitchModel/InitModelCombo；配置对话框内切型号只同步设置页型号下拉、不实时切主界面——保存后 ApplyRuntimeConfig 统一刷新，延迟生效）**；序列号框 **lblSerial 只读展示（V2.14.7 由 TextBox 换回历史 Label 框）** + 右侧"人工补录"按钮 btnManualSerial（V2.14.6 恢复 V1.12.17 弹窗交互，替代 V1.12.19 框内直录，见 SetupSerialEditor/PromptManualSerial；**V2.14.7 起取消 txtSerial 双击弹窗与悬停 ToolTip**，手动补录仅靠 btnManualSerial 按钮入口，扫码枪收码 OnSerialScanned 仍直接覆盖只读框文本，两条通道隔离不互抢）；标题栏**【结算本件】常驻按钮 btnSettlePiece（V2.18.12 从【选项】下拉移出，点击即结算、无确认/结果弹窗，结果进左下状态栏 + 日志，见 SettleCurrentPiece/ShowStatusMessage）**；**【设置 ▾】下拉（V2.18.19 按权限出项）**：`ShowAboutMenu` 现拼 = 系统配置〔`CanOpenSystemConfig` 纯函数：未启用登录校验恒开、启用时仅 Admin/Developer〕→ 软件调试〔`CanOpenDeveloperTools`：只认 Developer、不看登录校验开关〕→ 语言 → 主题 → 数据报表 → 软件授权；`OpenSettingsCore` 点系统配置**一律进 SettingsForm 不再按角色分流**，`OpenDeveloperMode` 进 DeveloperModeForm（均二次校验会话，禁止另写角色比较） |
| `IrisVision/Services/ProductionCoordinator.cs` | 生产流程编排（两阶段状态机：扫码到位→扫SN→相机到位→拍到图→上报→循环），业务核心；**V3.0.10：`IsWaitingForSerial` 收码门控（仅等码步骤0/结果2等补录受理扫码枪码）+ `OnScannerCode` 先写 `LatestSerialNumber` 再置位 + `_serialFromScanner` 清码时机 + `StepScanChannel` SN 单拍快照 + 四条写结果原因/边沿回执** |
| `IrisVision/Services/ConnectionMonitor.cs` | 连接健康监控：后台心跳 + 断连自动重连 + 边沿日志（对齐 AgingTestSystem） |
| `IrisVision/Services/PlcService.cs` | 汇川 PLC Modbus TCP 读写（NModbus 3.0.83）；**V3.0.10 加 40004 写入审计（写前→写入→立即回读 + 一次性原因 `SetNextScanResultReason`）与 ~2s 延迟回读确认/异常 + `ReadScanResult`/`CancelScanAudit`（只读观测，不改协议）** |
| `IrisVision/Services/KeyenceIV4Camera.cs` | 基恩士 IV4 TCP 无协议触发 + 读取判定（T1/T2/RT/PW/OF 指令，V1.12.18 加切程序） |
| `IrisVision/Services/ImageStore.cs` | 相机 FTP 推图监听 + 图片归档（SaveImageFilePair 双格式 jpeg+iv4p） |
| `IrisVision/Services/S7RelayService.cs` | **S7-300 / MES 协议中转（V2.18.0，V2.18.7 改按位写，V2.18.11 加新件清零）**：把本件 SN / 判定(OK=1,NG=2) / 心跳写进 S7 的 DB1（**已实测：D4200 = DBB4200 字节偏移；4 个布尔共享 DBB4200 的 bit0~bit3，按位写**），客户 MES 只读 DB1。采集与写入解耦（业务只更缓存、后台 200ms 写）、指数退避重连、条码截断 18 位、Read_ready 三拍握手、**新件开始时在安全窗口清零 DB1 旧结论（`clearOnNewPiece`，写本件 SN + Result=0、不置 READY）**。**改动先读下方"S7-300 / MES 协议中转"十三条红线** |
| `IrisVision/Views/S7RelayConfigForm.cs` | S7 中转配置弹窗（V2.18.0；V2.18.7 改布尔区；V2.18.11 加新件清零；**V3.0.0 分层 + 高级设置折叠**）：编辑 `s7Relay` 段全部参数（IP/CPU/Rack/Slot/DB/超时/两周期/**布尔字节偏移 + 4 个位号**/条码偏移/判定偏移/条码长度/**新件清零开关**）；**位号唯一性硬校验**（重复会互相覆盖，禁止保存）；编辑副本深拷贝、取消不影响原配置。**【V3.0.0 折叠口径】**基础区恒显 = 3 开关 + 连接（IP/CPU/DB）+ 数据地址（条码/判定偏移、条码长度）+ 判定（结果发送/超长兜底）；14 个低频项（Rack/Slot/超时/两周期/布尔字节偏移/4 位号）收进【▸ 高级设置】折叠区**默认收起**。**四条红线**：① **零契约改动**——21 个配置字段、控件 `Name`、区间/校验/`OnOk` 收集与落盘口径一字未动，只翻 `Visible`；② **设计器 = 展开态唯一布局事实来源**，`ClientSize 760×516`、高级区 y=310~403；两态坐标必须在 `UiLayout.FitDialog` **缩放完成后现记**（`RememberExpandedBaseline`），**不得用设计常量**（199 缩放后偏差十几像素）；③ 收起 = `lblHint`/两按钮上移 `delta = 展开态 lblHint.Top − (折叠条.Bottom + 10)`、`ClientSize.Height` 减 delta，展开反向，**不加 Panel、不改控件坐标系**；④ 折叠条 ▸/▾ 前缀不写进设计器文本，由 `UpdateAdvancedToggleText()` 统一刷新（`ApplyLanguage` 与 `SetAdvancedExpanded` 都调），切中英文不能丢三角。回归锚点 = UiProbe S7 折叠组（默认收起 / 21 控件 Name 契约 / 两态互逆 / 不出工作区）+ `CheckOneFit("S7 中转配置", 760×516)` |
| `IrisVision/Services/ReportService.cs` | **本地数据报表（V2.18.2）**：SQLite 两级表 `piece_report`（SN/型号/时间/上相机/下相机/总结果/点位数/OK/NG/耗时）+ `station_report`（相机/点位/程序号/结果/耗时/归档图片路径）；复用 `KxSqliteStore` 唯一写线程（业务只入队）、过期清理定时器、`QueryPieces/QueryStations` 查询。**改动先读下方"本地数据报表"八条红线** |
| `IrisVision/Views/ReportForm.cs` | 本地数据报表窗口（V2.18.2 引入，V2.18.3 改版：无边框 + 自定义蓝色菜单栏〔图标/标题 + 右上角最小化/最大化/关闭，可拖动、双击最大化，最大化用 Bounds=屏幕工作区不盖任务栏〕；**V2.18.58 删副标题、V2.18.59 菜单栏高度按内容现算〔39px〕+ 三按钮满高 + 标题 `TextAlign=MiddleLeft` 真居中**；【导出 Excel】生成 .xlsx 两张表；主界面【设置】→【数据报表…】）：时间+SN 查件级、选中件看点位明细、双击明细打开归档图；查询/导出后台线程，`AppTheme`/`I18n` 双语；**V3.0.10：首次自动查询改 `Shown` 发起（构造期仅未启用/不可用时同步写提示）+ 回调只判 `IsDisposed`，修复"查询按钮一直灰"** |
| `IrisVision/Utils/SimpleXlsxWriter.cs` | **零依赖 XLSX 生成器（V2.18.3）**：`System.IO.Compression.ZipArchive` + 手写最小 OOXML（不引 NPOI/ClosedXML），支持多工作表、表头加粗灰底、冻结首行、自定义/自动列宽、inlineStr 文本 + 数字单元格、XML 转义与非法控制字符过滤、表名清洗/重名加序号；报表窗口导出 Excel 用 |
| `IrisVision/Models/AppConfig.cs` | 全部可配置项模型（相机/PLC/显示/图像/扫码/安全/S7 中转/本地报表）。**V2.18.22 起不再有 `sn`（SN 去向）配置段**——SN 只走 S7-300 中转。**V2.18.32 起 `ModelWindowPointMap.ExtraWindows` + `ResolveLayout(..., extraWindows)` 决定窗口总数（= max(旧口径, 点位数+额外窗口)，尾部不满整行不建窗）；`DisplayConfig.ExtraWindowsFor` 是四层共用的查询入口**。**V2.18.70 起 `DefaultCameras()` 里上相机 **Z121-B 点位 18 = P024**（旧预置 P027 写错，客户 2026-12-12 定稿；A/C 仍 27）**。**V3.0.0 起 `ModelWindowPointMap.Enabled` 存按型号的窗口禁用状态，`DisplayConfig.ResolveWindowEnabled` 是唯一读取入口（型号表优先/无表全 true/不足补 true/超长截断），全局 `DisplayConfig.WindowEnabled` 已删除** |
| `IrisVision/Utils/ConfigStore.cs` | appconfig.json 读写（小驼峰序列化）。**V2.18.70 新增 `FixZ121BStation18`**（`ApplyDefaults` 内、`MigrateU171Rename` 之后）：只命中"型号 Z121-B + 点位 18 + 程序号恰好 27"，改成 24；现场手工改过的值一律不动、二次调用幂等；下相机 Z121-B 只有点位 1~3 天然不命中。**V3.0.0 新增 `RemoveZ121NonShootingStations`**（`ApplyDefaults` 内、`FixZ121BStation18` 之后、`EnsureWindowPointMaps` 之前）：按"型号 + 点位号 + 旧默认程序号"三者精确匹配，从 Z121-A/C 默认点位表删 12/14/15/16/17、Z121-B 再删 8；现场手工改过程序号的条目不动、幂等；`EnsureWindowPointMaps` 随之按新点位数重算窗口数（A/C 16、B 15） |
| `IrisVision/Utils/I18n.cs` | 界面国际化（V2.15.0）：`I18n.T("中文","English")` 双参内联翻译，`I18n.Language`（zh-CN/en-US，默认中文，setter 触发 LanguageChanged 由 MainForm 热刷新）；日志保持中文，OK/NG/PLC/IP/SN 专有名词不翻译。新增界面文本一律用 `I18n.T` 双语。**切换入口在主界面标题栏【设置】齿轮图标按钮的下拉菜单（V2.17.0 起收进菜单，V2.18.16 随按钮更名；V2.18.64 按钮改图标；V2.18.19 起菜单前部按权限插入系统配置/软件调试两项，语言项位置不再固定为第一；此前 V2.15.1 为独立 `btnToggleLanguage`，点击即切即存）** |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxIconButton.cs` | **圆形图标按钮（库 V1.9.0；V1.10.0 加角色/等级文字）**：悬停柔光/描边 + 按下 0.92 回弹 + 点击涟漪 + 四种语义动效（`Spin`/`Wobble`/`Flip`/`Nod`）+ `ShowMotionArc` 光弧 + `IsNudging` 提醒循环 + `BadgeVisible` 状态圆点；颜色（`GlyphColor`/`HoverGlyphColor`/`GlowColor`/`RingColor`/`RippleColor`/`BadgeColor`）全可覆盖。一个 15ms UI Timer 驱动三条通道；`Dispose`/句柄销毁必停表。**V1.10.0 新增"图标 + 角色文字"模式**：`ShowRoleText`（默认 false，关闭时逐像素=V1.9.0）/`RoleText`/`RoleTone`（`KxRoleTone` Muted/Info/Warn）/`RoleTextColor`/**`RoleGlyphColor`（null=跟随 `RoleTextColor`，图标与文字同色）**/`HasRoleText`/`MeasureRoleLayout(side)`/`MeasureRoleTextWidth`——圆壳左对齐、文字画在右侧垂直居中且不随按压缩放，**控件不自改尺寸**（宿主按测量值设 `Size`）。**主界面【登录】（人像+Nod，登录后右侧显示"开发者/管理员/操作员"且图标同色）就是它；【设置】自 V3.0.2 起改用库内预设 `KxSettingsButton`（见下方两行）**。**V1.10.2 起动效参数/关键帧/缓动/涟漪光弧/角色布局全部改调 `Shared/KxIconButtonCore.cs`（见下一行）**。回归锚点 = UiProbe ⑯ 组、TestRunner ㉚ 组 |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/Shared/KxIconButtonCore.cs` | **`KxIconButton` 动效内核（库 V1.10.2，WinForms + WPF 共用一份源文件）**：命名空间 `Kaleidoscope.UI`、零 UI 框架依赖（不引 WinForms/WPF/Drawing），与 `Shared/KxFrostCore.cs` 同范式。内容 = ① 几何/节拍常量（`DefaultGlyphRatio=0.75`、`DefaultPressScale=0.92`、`AnimIntervalMs=15`、`PressReleaseMs=130`、`RippleMs=500`、`DefaultMotionDurationMs=600`、`MinMotionDurationMs=80`、WPF 秒制对应值、`NudgeGapMs`、`ArcDurationFactor=1.15`）；② 缓动 `Clamp01`/`EaseOutCubic`/`EaseInOutQuad`/`Piecewise`；③ `WobbleTimes/WobbleAngles/WobbleEases`、`NodTimes/NodOffsets/NodEases` + `WobbleAngleAt`/`NodOffsetAt`；④ 涟漪 `RippleStartRatio=0.55`/`RippleEndRatio=1`/`RipplePeakAlpha=190`/`RipplePenWidth=1.6` + WPF 基准 `WpfRippleStartScale=0.6`/`WpfRippleEndScale=1.45`/`WpfRipplePeakOpacity=0.7`；⑤ 光弧 `ArcPenWidth=1.8`/`ArcPeakAlpha=230`/`WpfArcPeakOpacity=0.9`/`ArcRiseRatio=0.14`/`ArcInset=1.5`/`ArcTotalDegrees=-360`/`ArcSweepDegrees=90`/`ArcStartAngleDegrees=-90` + `ArcAngleAt`/`ArcIntensity`/`ArcAlphaAt`/`ArcOpacityAt`；⑥ 角色布局 `RoleTextGap=6`/`RoleTextRightPad=2`/`MinRoleSide=12` + `MeasureRoleLayoutWidth`/`RoleShellCenterX`/`RoleTextLeft`。两个 csproj 均 `<Compile Include="..\Shared\KxIconButtonCore.cs" Link="Shared\KxIconButtonCore.cs" />`（**别改成各栈复制一份**） |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxSettingsButton.cs` | **设置按钮预设（库 V1.14.1 定稿，WinForms 侧）**：继承 `KxIconButton`，构造固定"**Segoe MDL2 Assets E713 字体齿轮（16px，Windows 设置同款）+ `Spin` + 32px 壳 + `GlyphRatio=0.6` + 悬停预转 45° + `AccessibleName="设置"`**"，覆盖 `DefaultSize` 为 32×32（设计器里拖控件即画对尺寸）。参数全取 `Shared/KxIconButtonCore.cs` 的 `SettingsButtonSide/SettingsButtonGlyphRatio/SettingsGlyphChar/SettingsGlyphFontFamily/SettingsGlyphFontSize`；WPF 对等物 = `WPF/Views/KxSettingsButton.cs`（同参数 + `Themes/Generic.xaml` 隐式样式）。**宿主只用默认值，不要再手设 `Glyph`/`ClickMotion`/`GlyphRatio`/`GlyphText`/`GlyphFontFamily`/`GlyphFontSize`**（抄漏任一项就退化：动效/字形/尺寸三档）。字形走字体轮廓（`AddString`+`FillPath`）与矢量路径共用 `_iconAngle` 旋转通道。回归锚点 = TestRunner ㉚ 组 + UiProbe ⑯ 组（含宿主源码防回退） |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/Shared/KxIconGeometry.cs` | **24 网格图标几何唯一事实来源（库 V1.14.1 重制轮廓，WinForms + WPF 共用一份源文件）**：命名空间 `Kaleidoscope.UI`、零 UI 框架依赖；常量 `GridSize=24`/`Center=12`/`GearTipRadius=10.2`/`GearRootRadius=7.5`/`GearHubRadius=2.8`/`GearToothCount=8`/`GearTipHalfAngle=7`/`GearFlankHalfAngle=13`/`GearPhaseDegrees=-90`——齿从盘面连体长出（闭式轮廓：齿根弧 → 齿侧线 → 齿顶弧 → 齿侧线），不再"外圈圆 + 8 枚放射短齿"（旧形与太阳图标同构）；+ `BuildGearPath()` 生成矢量 path 文本（**必须 `InvariantCulture` 格式化**，否则逗号小数点的区域会让 WPF 解析失败、图标静默不显示）。**只服务线性图标族 `KxIconGlyph.Gear`**（设置按钮自 V1.14.1 起改用 MDL2 E713 字体字形，不再走本几何）。WinForms 由 `KxIconGlyph.Gear` 读常量建 `GraphicsPath`，WPF 由 `Geometry.Parse` 解析同一份文本。两 csproj `<Compile Link>` 链接同一份，**别各写一套** |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/Shared/KxDialogWindowPolicy.cs` | **弹窗窗口策略跨栈内核（库 V1.10.4 / WPF V2.7.4，WinForms + WPF 共用一份源文件）**：命名空间 `Kaleidoscope.UI`、零 UI 框架依赖（不引 WinForms/WPF/Drawing，几何用自带整数 `KxRect`）。`KxDialogStartPosition`（Default/Manual/CenterScreen/CenterOwner）；常量 `DialogShowsInTaskbar=false`（任务栏只留主窗）、`OffscreenOffset=-32000`（最小化离场哨兵，从 `KxFrostForm` 下沉）；`KxRect`（`Right/Bottom/IsEmpty/Empty`、`Union`〔任一为空直接返回另一个〕、`Intersect`、`CenteredIn`）；纯函数 `ResolveDialogBounds`（宽高 ≤0 钳 1）/`ResolveCoverBounds`（owner∪弹窗 → 夹屏，算不出返回 `Empty` 由调用方退回全屏）/`ResolveOverlayBounds`（最小化移屏幕外、尺寸不变）。两 csproj `<Compile Link>` 链接同一份源文件。回归锚点 = TestRunner ㉜ 组 33 条 + UiProbe ⑨-e 组 |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxIconGlyph.cs` | **24 网格线性图标库（库 V1.9.0）**：`KxIconGlyph`（User/Gear/Settle/Refresh/Check/Close/Minimize/Maximize/Moon/Sun/Search/Menu）+ `KxIconPaths.Create/CreateScaled/StrokeWidthFor`（只描边、基准 2.0 圆头圆角、等比缩放居中、线宽随尺寸换算且最小 1px）。内部缓存 24 网格原始路径、对外返回克隆。 |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxTitleBar.cs` | **通用标题栏控件（库 V1.8.5；V1.9.0 扩三处；V1.10.0 双击修复）**：0° 渐变底 + 图标/主副标题 + 可选系统三钮（最小化/最大化-还原/关闭，自绘 + 悬停）+ 拖窗/双击最大化 + DPI + 换肤。**V1.9.0 新增** `HostArea`/`AddHostItem`（宿主控件区右对齐在系统钮左侧）、`SystemButtonForeColor`/`SystemButtonHoverColor`/`SystemButtonCloseHoverColor`（浅色栏深色墨）、`MaximizeToggle`/`IsMaximizedProvider`（宿主接管最大化，无边框主窗体用）。**V1.10.0 双击修复**：按下只记 `_dragPending` + 起点，移动超过 `SystemInformation.DragSize` 才进系统拖拽循环——旧写法按下即 `WM_NCLBUTTONDOWN` 会吞掉 `DoubleClick`（**别改回去**）。主界面 `_appTitleBar` 即它（Dock=Top、BarHeight=44（V2.18.65））。 |
| `IrisVision/Utils/AppTheme.cs` | 界面深浅色主题（V2.16.2，与 I18n 对等）：`AppTheme.Theme`（Light/Dark，默认浅色，setter 触发 ThemeChanged 由 MainForm.ApplyTheme 热刷新）+ `ApplyTo/ApplyOne` 递归上色 + `ApplyGridTheme` 表格适配 + `IsSemanticColor` 语义色保留（OK绿/NG红/PLC黄/主按钮蓝/白字命中保留，新增语义色先加进它）。**切换入口在【设置】齿轮图标按钮的下拉菜单（V2.17.0 起收进菜单，V2.18.16 随按钮更名；V2.18.64 按钮改图标；V2.18.19 起位置不再固定为第二——前部按权限插入系统配置/软件调试；此前为独立 `btnToggleTheme`，点击即切即存）**；新窗体构造末尾调 `ApplyTheme()`（模态打开瞬间上色，无需订阅事件）；**V3.0.1 起另把当前主题写进库静态色板 `SyncKxThemeTokens()`（内部 `KxThemeTokens.SetIsDark(IsDark)`，静态构造 + `Theme` setter 各调一次、早于 `ThemeChanged` 广播）——`ApplyTo` 会跳过 `Kaleidoscope.UI.WinForms` 命名空间，不桥接的话库控件（如 `KxDateTimePicker`）在深色主题下仍是浅底深字**；老式 csproj 新文件须显式注册 Compile Include，否则 CS0103 |
| `IrisVision/Utils/UiLayout.cs` | **屏幕适配唯一入口（V2.18.42；V2.18.44 加 WindowedBounds；V2.18.64 主窗体无边框，所有窗体强制）**：`WorkingArea`（Owner 屏→自身屏→主屏）、`ScaleFor`（纯函数，宽高取较小者，0.80~1.25）、`FitDialog`（弹窗等比缩放+居中+夹紧，缩放前清空 MinimumSize/MaximumSize）、`WindowedBounds`（**主窗体还原尺寸纯函数**：设计客户区+非客户区、**只缩不放**、居中、工作区 92%、非法入参兜底）、`FillWorkingArea`（**无边框**窗体铺满鼠标所在屏工作区）、`ClampToScreen`（超小屏兜底压进工作区）。**红线：所有弹窗必须在 `UiRound.MakeFormRound` 之后调用**（先补 32px 自绘标题栏再算设计基准）；禁止订阅 Resize 反复 Scale。**V2.18.64 起主窗体是 `FormBorderStyle=None`：全屏 = `Bounds = 工作区`（`UiLayout.WorkingArea`），绝不 `WindowState.Maximized`**。全局规范见 `~/.config/opencode/AGENTS.md` 的"WinForms 屏幕适配规范" |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxDateTimePicker.cs` | **日期时间选择控件（库 V1.12.0 新增、V1.13.0 表盘重做；V3.0.1 起本工程复用）**：自绘 `Control`（**不是原生 `DateTimePicker` 子类**），点**整框**弹无边框卡片（`Region` 圆角 + `CS_DROPSHADOW` + 失焦关闭）= 左日历 + 右**真实双针时钟表盘**（一组 1~12 数字 + 60 刻度，时针短分针长、同时显示、直接拖着走；转一圈翻上午/下午，点「上午/下午」标签平移 12 小时）；`Value` 为 `DateTime?`（未选=空、显示占位），**选择即生效**（无【完成】键，底部只【今天】【现在】）。样式/交互全部封在控件内：`DisplayFormat`/`PlaceholderText`/`MinValue`/`MaxValue`/`AccentColor`/`ForeColor` 可覆盖，默认 190×40。**V3.0.1 起报表窗筛选条两个日期框就是它**（显式 155×30 + 品牌蓝强调色 + 中英占位）；宿主自研三件套（`DtpClickAnywhere`/`DateTimePickerPopup`/`ClockDial`）已删。回归锚点 = TestRunner ㉞ 组 + UiProbe V3.0.1 段 |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/Shared/KxClockDialCore.cs` | **时钟表盘纯函数内核（库 V1.13.0 重写）**：`HourAngle(hour,minute)`/`MinuteAngle(minute)`（度，0=12 点方向顺时针、时针含分钟微移）、`PickHand`（按下选针；两针重合时内圈=时针、外圈=分针）、`HourFromDrag`/`TimeFromMinuteDrag`（累计角度换算、允许跨日越界：25 = 明天 1 点）、`FloorDiv`/`Mod`/`WrapMinute`/`StepValue`/`NormalizeDelta`/`FormatHour12`/`FormatAmPm`；WinForms 与 WPF 两 csproj `<Compile Link>` 同一份源文件，**改角度口径只改这里**（绘制/命中/指针三处共用，杜绝"指针指的不是选中值"） |
| `IrisVision/Utils/SecurityUtil.cs` | SHA-256 哈希 + DPAPI 加解密底层工具（账号体系上层已收口到 `UserStore`/`LoginStore`；本类保留给旧配置播种与兼容调用） |
| `IrisVision/Utils/UserStore.cs` | **用户账号体系（V2.18.16）**：`UserRoles`（dev/user/operator 三常量 + `Normalize`）、`UserAccount`、`UserStore`（账号表 `Config\Users.ini`：`Load/Save/Verify`（返回 1/2/3）/`SetPassword`/`AddUser`/`DeleteUser`/首次从 `SecurityConfig` 播种）、`LoginStore`（按账号 DPAPI 记住密码 + 上次账号/历史）、`SessionPolicy.IsExpired`（会话时效纯函数）、`IniLite`。**路径版 `*In` 仅供回归探针临时目录直测**，生产代码只用无参版。界面禁止自行比对哈希，一律走 `UserStore.Verify` |
| `IrisVision/Views/UserManagerForm.cs` | 用户管理窗体（V2.18.16）：账号表格 + 新增/重置/删除；内置 admin/dev/Operator 与当前账号禁删，自定义账号一律 user 角色；入口=主界面【登录】菜单（仅开发者）或开发者模式账号区双击；`UiRound.MakeFormRound` |
| `IrisVision/Utils/AppIcon.cs` | 软件主图标统一入口（V2.16.5）：取自身 exe 内嵌主图标（ApplicationIcon 打进去的那个），进程缓存单例，9 个窗体标题栏图标共用；设计时 null、失败 null（见类注释） |
| `IrisVision/Utils/LogHelper.cs` | **日志薄转发层（V3.0.5）**：`Info/Warn/Error/Error(string,Exception)` 四个方法直接转给库 `Kaleidoscope.Utils.LogHelper`，**宿主不自建写盘、不接管 `LogAction`**；唯一写盘发生在库内（每条"打开-追写-关闭" + UTF-8 with BOM，写完即释放句柄，软件运行中也可读）。改日志行为只改库，别在宿主加回 `StreamWriter`/`File.AppendAllText` |
| `IrisVision/tools/Create-DesktopShortcut.ps1` | 桌面快捷方式一键创建（V2.16.5）：建"光阑视界 IrisVision.lnk"（目标按 混淆版→Release→Debug 自动找，可 -ExePath 指定，图标取 exe 内嵌；ps1 含中文须 UTF-8 with BOM） |
| `IrisVision/Views/LoginForm.cs` | 账号登录对话框（V2.18.16 改用户系统：三角色 dev/user/operator，登录/改密全走 `UserStore` + `LoginStore`、按角色分流；旧 V1.9.0/V1.12.0 双账号体系已并入 `Users.ini`；**V2.18.68 起用户名输入框内嵌"历史账号下拉"**：`btnUserDrop`（`Controls/InputDropdownArrow`）+ `InitUserHistoryDropdown`/`RefreshUserDropVisibility`/`LayoutUserDropArrow`/`FindUserInputShell`/`ApplyUserHistoryPick`，数据源 `LoginStore.ReadHistory()`、无历史隐藏，点选回填账号 + 有记住密码则填密码并勾选，**菜单锚点必须是输入框外壳 `FindUserInputShell()`（V2.18.69 修"没对齐"：`txtUser` 比壳窄、左缘偏右十几像素，用它会菜单右移且比输入框窄一截），菜单从壳左缘正下方 4px 弹出、与壳同宽**；`DropdownMenu.Show(..., topMost: true)`——模态弹窗的 owned 菜单不置顶可能被遮罩/弹窗压住） |
| `IrisVision/Utils/LicenseRuntime.cs` | **软件授权唯一入口（V2.18.4；V3.0.14 库 V2.10.10+ 后 `LicenseGate` 是 `KxSecurityNative.dll` 薄封装）**：包装库内 `LicenseGate`，固定宿主产品 `ProductIrisVision=0x4952`、注册表根 `Software\IrisVision\License`、构建日期，提供 `Initialize/WarmupAsync/Refresh/IsAllowed/LastReason/GetDeviceCode/TryActivate/StateText`；主窗体/激活窗只调它，禁止各写一套 |
| `IrisVision/Views/ActivationForm.cs` | 软件授权窗（V2.18.4 改 ECDsa：显示设备码/状态/激活码输入，成功置 `ActivatedSuccessfully`；入口=主界面【设置】→【软件授权】，人人可开）。失败原因用 MessageBox 明确提示；**探针只构造不点激活**（防模态卡死） |
| `ThirdParty/kaleidoscope/Tools/LicenseIssuer/` | **激活码签发工具（V2.18.4；V3.0.14 库 V2.10.10+ 起签发源码改为链接 `LicenseCodec.Full.cs` + `LicenseIssuerCore.cs`，不再引主库）**：库内 WinForms 小工具，产品侧生成永久/试用码；私钥 `LicenseSignKey.dat` 只在本目录 `bin/`（DPAPI、gitignore），发布/提交时绝不带上 |
| `IrisVision/Views/DeveloperModeForm.cs` | 开发者模式窗体（V2.15.10 由 DevTestForm 更名；**V2.18.6 改 TabControl 两页：页1【汇川 PLC / 设备】=账号管理（V2.18.16 数据源=`UserStore`，双击进用户管理）/ 相机 T1/T2 / 扫码枪 / 汇川 PLC 寄存器，页2【西门子 PLC（MES 中转）】=S7-300 单点发信号（预置 6 信号读写、心跳持续翻转、任意 DBB 偏移 hex 读写、暂停后台自动写入）；`grpLog` 固定窗底两页共享**，复用主窗体连接，V1.12.0） |
| `IrisVision/Utils/S7SignalCodec.cs` | **S7 信号编解码纯函数（V2.18.6，V2.18.7 加按位，V2.18.8 改按点表真实类型，V2.18.9 条码改 String[18]）**：`BuildPresets`（指南 4.2 六信号，偏移与位号取 `S7RelayConfig`）、**`BuildBooleanBit`/`ParseBooleanBit`/`DescribeBooleanBit`**（共享字节按位，正式路径用）、`BuildBoolean`/`ParseBoolean`（整字节，仅供观察）、**`BuildBarcodeBytes`/`ParseBarcodeBytes`/`NormalizeBarcodeChars`/`BarcodeAreaBytes`**（S7 String：`[0]=maxLen`、`[1]=actLen`、`[2..]=ASCII`，总长 = 2 + N，默认 20 字节；解析兼容旧裸 ASCII；`MaxBarcodeChars=18`、`BarcodeHeaderBytes=2`）、**`BuildReal`/`ParseReal`**（IEEE754 单精度大端，`RealTotalBytes=4`）、`TryParseHexBytes`（`01 00`/`0100`/`0x01,0x02`/分号制表换行）、`FormatHex`、`Describe`/`Describe(preset,data)`、`TryParseBoolean`、`Db1Size=8432`；**与 S7RelayService 正式写入路径同一套规则，窗体与回归用例共用，禁止各处各写一套** |
| `IrisVision/Views/SerialInputForm.cs` | 手动输入序列号对话框（V2.14.6 恢复；V2.14.7 外观改到 Designer 分部文件 SerialInputForm.Designer.cs，可用 VS 设计器拖拽微调 UI，本类只留业务：预填全选/回车确定/Esc取消/空提交拦截；V2.14.48 构造新增可选 `scanners` 参数，打开期间读到真码自动关闭）：外观对齐 LoginForm（顶部蓝色横幅+白面板+蓝主按钮），点标题栏"人工补录"按钮弹出（V2.14.7 起双击序列号框入口已取消） |
| `IrisVision/Views/ScannerFailForm.cs` | 扫码枪异常提醒对话框（V2.14.32）：扫码枪读码失败（推 ERROR 等错误文本）时弹窗，提醒检查扫码枪或【人工补录】接手本件；外观对齐 LoginForm（蓝横幅+白面板+【人工补录】蓝主按钮/【稍后处理】白次按钮），回 OK 由 MainForm 调 PromptManualSerial 接手；【稍后处理】**不是放行本件**（V2.14.33：PLC 死等 2，需稍后补录覆盖成 1）；**☐ 今日不再提醒 复选框（V2.14.32 增强）**：勾选后 MainForm 记 `_scannerFailMuteDate=Today`，当日后续失败不再弹窗（次日自动恢复，业务照常）；**打开期间读到真码自动关闭（V2.14.48）**：构造新增可选 `scanners` 参数，订阅每台枪 `SerialNumberScanned`，读到真码自动以"稍后处理"语义关闭（免人工补录） |
| `IrisVision/Views/ModelIndexEditForm.cs` | 产品型号配置对话框（V2.14.14，按钮入口在设置窗体 PLC 区"产品型号配置…"）：表格维护型号↔PLC序号(40007)映射（V2.14.25 起三列=选中勾选列/序号/型号名称，全居中；右上角【新增】/【删除选中】按钮，勾选多行批量删；**V2.14.29 起新增行必须点【新增】按钮（禁用 DataGridView 自带"* 新行"，防"无法删除未提交的新行"异常）；Delete 键与删除按钮共用同一 DeleteRows 逻辑（优先勾选行、无勾选退选中行），编辑单元格中按 Delete 仅删字符不删行**），前几行预载已有映射、确定才写回 `plc.modelIndexes`（编辑副本深拷贝、取消不影响原配置），由设置窗体【保存】统一写盘；外观对齐 LoginForm 横幅+白面板+蓝主按钮。**【V2.18.47 列宽口径（改表格先读）】**：`grid` 必须保持 **`AutoSizeColumnsMode=Fill`**（三列 `FillWeight` 56:128:200、`MinimumWidth` 44/56/80）——**不要改回固定 `Width`**：DataGridView 列宽是固定像素、不随 `Control.Scale` 缩放，`UiLayout.FitDialog` 放大 1.25 后表宽 480 而列宽合计仍 384 → 右侧留 96px 白条（用户实拍"列表没有充满整个区域"）；本工程其余表格（开发者模式账号表 / 设置页三张表 / 报表窗 / 用户管理）全部已是 Fill，本表曾是唯一遗漏。回归锚点 = UiProbe ⑫ 组（3 条：Fill 生效 / 列宽合计铺满 / 表格右缘不出窗体） |
| `IrisVision/Controls/CameraDisplayControl.cs` | 相机显示窗 + 右下角自绘 OK/NG 徽标（主界面不显示点位标识，点位只走设置界面查询）；左上角窗口编号显隐由配置 `DisplayConfig.WindowIndexVisible` 控制（V2.10.6）。**窗口徽标显隐只随开关走（V2.14.26 还原 V2.14.24 前逻辑）**：`DisplayConfig.WindowOkNgVisible`（默认 true）开着就显示（未判定时默认绿 OK、拿到判定按结果变色），不再受"该窗口是否已拿到相机结果"限制——现场反馈空窗口/未接图时徽标也应在，图异步没取到不能把徽标整个藏掉。**徽标父级与四角（V2.18.31 红线）**：徽标必须挂在**图像区 `_pictureBox`** 里（透明背景只能透出**直接父控件**的内容——挂在 UserControl 上四角露卡片底色，叠照片上就是"直角脏边"），`OkNgBadge` 用 `SupportsTransparentBackColor + BackColor=Transparent`；位置一律走 `LayoutBadge()` 按图像区实际尺寸贴右下角（**不要用 Anchor**：构造时 Dock=Fill 布局未完成，锚边距会算错），图像区 `SizeChanged` 重算；徽标自身也要接 `MouseDoubleClick`（它会吃掉落点双击） |
| `IrisVision/Controls/CircleAddButton.cs` | **圆形"+"号按钮（V2.18.56）**：品牌蓝正圆（45° 双色渐变：左上略亮→右下略暗）+ 白色加号，用于"新建"这类**语义自明、不需要文字**的入口（当前= `WindowPointForm` 型号行【新建型号】）。**四条实测红线**：① **尺寸 24×24，比同行按钮/下拉小一圈**——圆形实心块的视觉重量远大于同高长方形按钮，做成等高 30px 会被直接说"太大了"（用户实拍坐实）；② **加号必须 `SmoothingMode.None` + 偶数线宽**——AA 模式下 Pen 边界被半透明混合，2px 线在整数中心实测只有 1px 纯白、上下挂 50% 淡边（"发虚的细线"），关 AA 后严格按像素填充、两行纯白零淡边（十字是水平/垂直线不需要抗锯齿）；③ **OnPaint 开头必须铺父容器色**（同 `KxPillButton` 边缘杂色红线）；④ **无文字控件必须给 ToolTip + `AccessibleName`**（否则是"不知道是什么的蓝点"），两者随 `I18n` 同步、ToolTip 由窗体持有并在 `FormClosed` Dispose。实测离屏 24×24：横臂 y=11/12、竖臂 x=11/12，范围都是 `[6..18]`，以 12 严格对称；圆逐行中心恒 12.0/11.5 |
| `IrisVision/Controls/InputDropdownArrow.cs` | **输入框内嵌下拉箭头（V2.18.68，首个使用者=登录框用户名框）**：贴在 `KxPillInputConverter` 套壳输入框右端圆角内侧（文本框右缘之外、壳右缘之内）的小箭头，点一下由宿主弹候选列表（登录框列历史账号）。**四条红线**：① **几何唯一来源 = 静态纯函数 `ComputeBounds(shellBounds, textBoxBounds)`**（size=clamp(12~20, 壳高×0.40)、距壳右缘=max(3, 壳高×0.12)、垂直居中；正常不压文字区，空间不足退到文本框内部右端，越界/宽<6 返回 `Empty`）——运行时按缩放后实际 Bounds 现算，TestRunner/UiProbe 直测同一函数，禁止窗体里另写一套；② **`OnPaint` 开头必须 `g.Clear(BackColor)` 铺实底**，且宿主同步的 `BackColor` 必须是**输入框壳的底色**（浅 250,250,255 / 深 10,19,34），**不能铺父面板色**（深色主题两者不同，会出现色差块）；③ **必须与 `KxPillShell` 平级放在父面板 + `BringToFront`**，不能塞进壳里（壳带圆角 Region，子控件会被 1-bit 裁掉；库控件内也不宜挂宿主控件）；④ **无文字控件必须给 ToolTip + `AccessibleName`**（宿主随 `I18n` 同步），`TabStop=false` 不进 Tab 序列但保留读屏语义。壳类型 `internal`，宿主用 `FindUserInputShell`（`GetType().Name == "KxPillShell"` + 几何包含）定位，找不到退回文本框 Bounds |
| `IrisVision/Controls/WindowSlotCell.cs` | **窗口点位格子自绘控件（V2.18.21 双层 → V2.18.25 定稿"序号 + 方块两行" → V2.18.27 去掉方块悬停动效 → V2.18.28 加右上角禁用圆钮）**：左上角是窗口序号固定标签（永不交换）、**右上角是 16×16 自绘禁用/启用圆钮**（`DisableButtonBounds` 纯计算命中区、`HitDisableButton` 唯一命中入口、`DrawDisableButton`：未禁用=红圈禁止符〔点它=禁用〕、已禁用=绿圈对勾〔点它=启用〕，符号全用线画、不用 ⊘/✓ 字符防雅黑缺字形；空窗口或格子过小返回 `Rectangle.Empty`；`DrawBadge` 最大宽度已扣按钮区防压字），下方是一个**方块，内部两行**——第 1 行相机名（`PointLabelBounds`，**仅显示**，V2.18.27）、第 2 行"P001 · 点位1"即程序号+点位号（`ProgramBadgeBounds`，双击入口已上移到窗体层整格，V2.18.32；未配置显示灰字"未配"）。**程序号必须画在方块内部**（用户明确要求）：程序号是点位的属性、拖拽时整体一起走，分成两个框会暗示"程序号属于窗口"。三种模式 `Point/Empty/Disabled`、四种高亮 `None/Selected/DropTarget/SwapDone`（`ApplyState` 唯一入口，**旧签名保留、新重载加程序号**）、80ms 呼吸脉冲 `SetPulse`；**V2.18.27 删除方块全部悬停动效**——无上浮/不变底色/不亮蓝边，两行不再各自提亮，`Hovered`/`ProgramHovered`/`PointLabelHovered` 三属性与 `OnMouseEnter/Leave/Move` 重写均已删除（**别加回来**，用户明确要求红框方块静默）；**拖拽源格必须留空（V2.18.26）**——`OnPaint` 在 `IsDragSource` 时**跳过方块绘制**（只留空槽位底 + 序号徽标）并把三个命中区清空，因为方块已被"拿起来"跟手移动、原位再画一份等于"一个点位同时出现在两处"（圆钮仍保留，它属于槽位不属于方块）；**V2.18.33 方块几何统一（改方块尺寸/布局先读）**——点位方块与空窗口虚线框**唯一几何来源 = `ResolvePillLayout`**，两者**同宽同高同位**（旧版各算各的：点位"格子宽-12、两行高"、空窗口固定 104×22，同一行高度差近一倍，是"小方块被压缩、尺寸不协调"的根因）。四条口径：① 宽度按 **`PillAspect=2.6` 反推并居中**、左右各留 `PillSidePad=8`，**不撑满格子**（宽格子会把方块拉成扁条）；② 高度在徽标下方可用区内垂直居中、夹在"两行文本所需 ~52px"，并按 **4px 档位向下取整**——`TableLayoutPanel` 按百分比分行，相邻行实测差 2px（格子 65/67 → 方块 36/38 忽高忽低），取整后同矩阵所有方块严格同高（取整会低于两行所需时保 needH）；③ 格子过矮（`availH < 两行所需`）**自动降级单行**"上 · P001 · 点1"（`BuildCompactLine` 逐级缩写：完整 → 短名+短点位 → 程序号+点位 → 只留点位），绝不把两行压成一团；单行模式 `PointLabelBounds`/`ProgramBadgeBounds` 都登记整行，**双击整格仍可编辑**（V2.18.34 起矩阵保底格子 112×74，正常窗口数不会触发单行降级，仅容器异常矮/极端 DPI 兜底）；④ 方块底部留 `PillBottomPad=5`；**宽度三级择优**（`P001 · 点位1` → `P1 · 点1` → `P1·1` → 极端窄格只留点位），**绝不整体丢弃程序号**；**Region 与绘制路径同尺寸（`UiRound.RoundPath`/`RoundStrokePath(Rectangle,…)`）、只 Dispose 自建字体副本** |
| `IrisVision/Controls/DropdownMenu.cs` | **标题栏下拉菜单（V2.18.24，取代旧"一列蓝色胶囊按钮"）**：`DropdownMenuItem.Action/Separator` 组装菜单项 → `DropdownMenu.Show(host, items)` 弹出**无边框圆角卡片**（10px 圆角 + 1px 描边 + 系统投影，越界翻上/左收）；菜单项是**透明底左对齐文字行**，悬停/键盘选中铺浅蓝圆角高亮 + 文字转蓝（**V2.18.31 已删除左侧 3px 蓝色指示条，别加回来**），禁用项灰字，分组画 1px 分隔线；键盘走 **`ProcessCmdKey`**（不是 KeyDown——子控件上方向键会被对话框键机制吃掉）+ 弹出后显式 `Activate()`（否则 ↑↓/点外面收起全不成立）；尺寸纯函数 `ComputeCardSize`（宽=`max(148, 按钮宽, 文本+32)`、高=`12+行×34+线×9`）供回归用例直测。**【设置 ▾】与【登录】两个菜单共用本控件**。**【V2.18.26 可读性红线】**：① 行控件**必须自己铺 `AppTheme.Surface` 底色**（`OnPaint` 先 `FillRectangle`），**不要用 `Color.Transparent`**——透明绘制依赖父窗体 `OnPaintBackground` 配合，无边框 Form + Region 裁剪时不总生效，失效就露系统浅灰白，而文字按主题取色 → **白底浅灰字**（现场实拍）；② 文字色一律走 **`ContrastFore(BackColor, muted)` 按实际底色亮度选**（亮底深字 28,37,48 / 暗底亮字 242,244,247），**不要按 `AppTheme.IsDark` 直接取 `TextPrimary`**——那假设了"底色与文字同源"，主题/时序一错位就低对比度。**【V2.18.30 字体可读性红线】菜单文字字号下限 10pt**（`ResolveMenuFont`：宿主按钮 9pt → 派生同族 10pt 副本；宿主已 ≥10pt 则借用引用不释放），测量/显示/窗体 `Font` 三处必须同源；**不得改回直接 `Font = host.Font`**（9pt 在 96 DPI 下仅 12px，菜单"小一号 + 笔画发细"，用户实拍反馈"字体看不清"）；行底色已不透明，`TextRenderingHint` 用 `ClearTypeGridFit`（旧 `AntiAliasGridFit` 是透明底色时代的遗留）。**【V2.18.68 置顶参数】**：`Show(host, items, topMost)` 第三参默认 `false`；**宿主是 `KxFrostDialog` 打开的模态弹窗时显式传 `true`**——owned window 不继承 TopMost，遮罩/弹窗可能压住菜单（表现为"点箭头没反应"）；V2.18.69 起遮罩不再置顶，但菜单失焦自动关闭、置顶不影响切应用，保持 `true` 最稳；主界面标题栏菜单保持 `false`。**【V2.18.69 对齐口径】**：`host` 必须传**与输入框视觉等宽的外壳**（登录框= `FindUserInputShell()`），传内层 `TextBox` 会让菜单右移、变窄（用户实拍"没对齐"） |
| `IrisVision/Views/DirTreeEditForm.cs` | 图片存储目录结构可视化配置（逐级目录 + 文件名规则 + 实时预览 + 时间戳后缀开关 + 存图保留天数，V2.14.12） |
| `IrisVision/Views/WindowPointForm.cs` | **窗口↔存图点位 + 点位↔相机程序号 配置（V2.18.25 融合改造后；V2.18.27 去掉第 1 行双击与方块悬停动效；V2.18.28 禁用入口搬进格子右上角；V2.18.32 增加窗口 + 双击整格双下拉；V2.18.35 恢复默认移到型号行右侧；V2.18.36 点位表…批量建点位 + 双击弹窗三列〔新型号从零建点位〕；V2.18.37 双击弹窗改光环转盘〔`Views/PointWheelForm.cs` + `Controls/WheelDial.cs`〕；V2.18.38 弹窗改白色裸表盘 + 物理惯性 + 刻度数字常显）**：格子矩阵同时承载三件事——拖点位换位（V2.18.21 拖拽）/ **双击整格弹【窗口N】全屏毛玻璃表盘（V2.18.32 引入；V2.18.37 双环：外环点位 / 内环程序 / 中心手输 1~9999；V2.18.40 全屏毛玻璃遮罩、表盘居中）** / **点格子右上角圆钮或右键禁用/启用**（V2.18.28；**底部 `btnDisable`、`ToggleSelectedDisabled`、`UpdateActionButtons` 已全部删除，别再往回加**）；`OnCellMouseDown` **左键第一件事判 `HitDisableButton`**，命中即清拖拽状态→`ToggleWindowDisabled`→返回（不进拖拽状态机、不选中格子），`OnCellMouseUp` 在圆钮区松手直接返回；右键 `ToggleWindowDisabled` 原样保留（空窗口拦下）。结果按型号存 `WindowPointMaps`（含 V3.0.0 起的按型号 `Enabled` 禁用表）+ 各相机 `ModelStationPrograms`；禁用编辑副本 `_enabledEdits`/`_enabledTouched`，只切换型号不写配置、点【确定】只写动过圆钮的型号。**格子=「固定窗口号 + 方块两行」**（`Controls/WindowSlotCell`，V2.18.25 定稿）：方块第 1 行相机名（**仅显示**）、第 2 行程序号·点位号；**单击只选中、双击才编辑**（用户明确要求，V2.18.32 起双击整格弹窗）；手工状态机 MouseDown/Move/Up + Capture + ghost（拖拽时方块原样移动），Esc/空白处取消；`EmphasisFor` 四态高亮、`MakeRoomForAutoHeader` 给自动标题栏腾位。**V2.18.25 删掉的旧实现（别再往回加）**：`grpProgram` 相机程序映射分组框（`cmbCamera` 相机下拉 + `dgvPrograms` 点位/程序号表格 + `btnAddProg`/`btnDelProg`）、`btnEditPoint`【编辑点位】按钮，以及 `BuildProgramGrid`/`PopulateCameraItems`/`ModelCandidatesFor`/`SyncModelForCamera`/`ApplySelections`/`RefillStationColumn`/`NumText`/`EnsureGridValuesInCandidates`/`EnsureCandidate`/`_slot`/`ReloadProgramGrid`/`CellText`/`FlushProgramGrid`/`EditSelectedPoint` 与全部 DataGridView 事件。**替代实现四条红线**：① `InitModelSelector` 只保留**型号下拉**并上移到矩阵上方（矩阵按型号铺排，必须能预配别的型号）；② `ResolveProgramNo` 查表口径逐字对齐 `ProductionCoordinator.ResolveProgramForStation`（型号表命中即定论、点位不在表里也不回退默认表），且**必须先读编辑副本 `_programEdits` 再读原配置**（否则刚改完的值显示不出来）；③ `SetProgramNo(-1)` = **保留点位行、程序号存 -1**（V2.18.36 推翻 V2.18.25 的"删行"语义，理由见上方点位表红线）；④ 编辑入口在 **`OnCellMouseDoubleClick`**（V2.18.32 起整格可双击、右上圆钮区除外 → **`EditWindowPoint`**：V2.18.37 起构造 `PointWheelForm` 光环转盘（相机胶囊 + 外环点位 + 内环程序 + 中心手输），能力与 V2.18.36 三列弹窗等价；旧 `EditProgramForWindow`/`EditPointForWindow` 已合并删除，**别再往回加**），`OnCellMouseDown` 只进拖拽状态机；V2.18.36 另有型号行【点位表…】`btnEditPointTable`（`OpenPointTableEditor`）批量建点位。**【增加窗口】（V2.18.32）**：底部 `btnAddWindow` + `nudAddCount`（1~100）按型号追加空窗口，`_extraEdits` 按型号存编辑副本、`_extraTouched` 只记真正点过的型号（OnOk 只写它们，浏览不改配置）；`ResolveExtraFor` 首次进入时把旧"行×列空窗口"折算成等值额外数；单型号上限 500 窗。**【V2.18.35 恢复默认在右上角】**：`btnReset` 从底部（20,360）移到型号行右侧（730,14，右缘与矩阵右缘对齐、与型号下拉垂直居中），底部左侧整体左移 110px（`btnAddWindow` 20 / `lblAddCount` 138 / `nudAddCount` 180），目的是让底部空档中心与窗体中心重合、`ShowHint` 的 toast 尽量居中——`ShowHint` 定位已改为"**先按窗体中心居中、再夹进 [数量框右边, 确定左边]**"，**不要再改回只按空档居中/贴左控件**。**编辑弹窗里的 `KxPillComboBox` 必须显式设 `Height = 30`**（只给 Width 时圆角按错误长宽比算 → 被画成扁椭圆，实拍坐实）。**V2.18.29 提示系统重做**：删掉顶部常驻说明 `lblHint` 与全部 ToolTip（含每格 ToolTip），改 `ShowHint` 事件式圆角浮层（`HintToast`，**V2.18.30 起品牌蓝底+白粗字、3.2s 自动消失〔打开引导 4.2s〕**，放底部按钮行空档），布局整体上移、**客户区 406**（V2.18.25 曾 454、V2.18.21 前 664）；拖拽同步做丝滑化（窗体外层双缓冲 + `WS_EX_COMPOSITED`、`UpdateDropTarget` 只刷两格、ghost 透明背景 + 绘制资源缓存、位置未变不赋值），**V2.18.33 幽灵原样拿起**——`BeginDrag` 创建幽灵后尺寸直接取源格 `PointPillBounds`（旧版 `FitToContent` 自适应得 96×38、比源方块略大，拖起来像"方块被放大"），幽灵内两行绘制与格子一致上下均分；**V2.18.34 矩阵铺满/滚动**——`pnlMatrix.AutoScroll=true`，`ApplyMatrixScrollLayout`（BuildMatrix 末尾调用）按"行×74 ≤ 可用高 且 列×112 ≤ 可用宽"判定：放得下 `tblMatrix.Dock=Fill` 按百分比铺满（21 窗 3×7、22 窗 6×4 与旧版视觉一致），放不下 `Dock=None` + 固定尺寸 max(可用宽, 列×112) × max(可用高, 行×74) 出滚动条，每格保底 **112×74**（方块两行可读，不再被百分比压成细线）；判定用 `pnlMatrix.Width/Height`（不读 ClientSize，后者随滚动条出现/消失变 17px，临界值会反复切换），`WireEvents` 挂 `ClientSizeChanged` 重算；详见下方"提示系统/丝滑拖拽"红线。 |
| `IrisVision/Controls/WheelDial.cs` | **双环"光环转盘"自绘控件（V2.18.37；V2.18.38 白色配色 + 真实物理惯性 + 数字常显；V2.18.39 主题调色板；V2.18.40 实底盘面 + 圆外透明，弹窗全屏毛玻璃由 PointWheelForm 负责）**：外环=点位号（亮蓝）、内环=程序号（青绿），中心大数字 + 副标题；拖动 / 滚轮（按鼠标所在环）/ 单击刻度 / 方向键。**【V2.18.38 物理引擎红线】**：松手后**自由惯性**（`Angle += v·dt`、`v *= exp(-2.3·dt)`），速度低于 35°/s 切**临界阻尼弹簧**（ω=16）吸附最近刻度；拖动停顿 >120ms 视为已停手、松手速度归零；速度上限 1600°/s。**弹簧符号必须 `+ω²·diff`（`diff = Target − Angle`）**——旧版写成负号，力朝反方向、越拉越远永远停不下来（"很难自己停下来"的根因）。角度在惯性/拖动段严格钳 `[-(N-1)·Step, 0]`；`SetRingIndex`/`SnapRing` 走 `NormalizeNear` 最近路径（可产生 -360 等价角），新增 `FoldIntoRange` 在弹簧收敛后与下次拖动前折回合法区间（视觉等价、防硬钳跳项）。**【数字常显/分层红线】**：普通环按项数分档 `ResolveTextRange`（≤24→±4、≤40→±3、其余→±2），20 项点位环给 9 个数字；**文字半径 `rText = rIn + 0.38·band`、刻度只占环带外侧（当前项 26% / 主刻度 20% / 普通 12%）**——旧版当前项长刻度从外沿穿过 rMid 处数字，把外环当前点位"2"、内环当前程序"1"盖成一根竖线（实拍坐实）；密集环主刻度文字按**索引距离 >3** 才显示（129 项首尾在环上相邻，角度归一化后文字会叠成 "0 + —"）。密集环用 `MajorEvery` 主刻度（程序 129 项每 8 项）、非主刻度跳过防糊成灰饼；**两环文字按环色分档**（共用灰蓝会让内外环数字混在一起，实拍坐实）。**【V2.18.40 实底盘面红线（用户明确要求"转盘本身不要透明"）】**：`OnPaint` 开头 `g.Clear(BackColor)` 铺实底圆盘 + `_colDiscEdge` 细边，**`Backdrop` 属性/贴图路径已删除，别再往回加**（V2.18.39 的截屏快照会把盘面挖空）；圆外四角靠**圆形 `Region`**（`ApplyCircleRegion`，`OnResize` 重建并释放旧 Region）裁掉、透出窗体空白；盘底色 `_colDiscFill`（浅色白 / 深色 `32,40,52`）与边色 `_colDiscEdge` 按 `AppTheme.IsDark` 构造时定值。**【V2.18.40 弹窗全屏化后的分工】**：转盘**不再承担拖窗**（用户明确删除拖动、弹窗固定居中，`DragMoveHelper` 与 `_formDragArmed/_formDragStart` 环外分支均已删，**别再加回来**）——环带按住仍是转环、中心圆点一下仍是手输；全屏遮罩与毛玻璃由 `PointWheelForm` 负责。**【V2.18.39 主题调色板红线】**：配色必须按 `AppTheme.IsDark` 给两套（深色=浅色刻度 + 深色玻璃中心圆，否则深蓝灰刻度在深底上不可读）；浅色分支数值与 V2.18.38 逐项一致。对外 `SetOuterItems/SetInnerItems/SetRingIndex/ScrollAt/BeginIntro/PlayConfirmPulse/CenterEditing/CenterCircleBounds/OuterRing/InnerRing/SelectionChanged`。**改环绘制/动画先读类头注释**：固定像素、每帧不 new GDI+ 对象、自建字体与画刷复用、Dispose 停 16ms 定时器 |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxFrost.cs` | **毛玻璃模糊（V1.7.0 沉库，WinForms / WPF 共用内核）**：WinForms 薄适配——截屏 / LockBits → `Shared/KxFrostCore.cs` 算法内核 → GDI+ `Upscale`；`KxFrostOptions`（ScaleDown/Radius/Passes/Tint，`Color` 友好入口）+ `ForTheme(bool)`（浅色 α90/深色 α100、默认 2× 缩图·半径 3·2 遍）+ `Blur/CreateBackdrop/TryCreateBackdrop/BoxBlur`。WPF 对等物 = `Kaleidoscope.UI/WPF/Views/KxWpfFrost.cs`；内核零 UI 框架依赖、零 `System.Drawing`（纯 BGRA32 字节），两平台 csproj 用 `<Compile Link>` 链接同一份源文件。⚠️ 模糊只在这里实现，**不要在窗体里另写一套**（已删 `Utils/ImageBlur.cs`） |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxFrostForm.cs` | **毛玻璃遮罩弹窗基类（V1.8.0；V1.8.1 实时刷新；V1.8.2 默认按需刷新；V1.10.3 可收窄覆盖范围；V1.10.4 离场哨兵取共享常量）**：构造默认全屏无边框 + `TopMost` + 跟随鼠标屏 + `Opacity=0`；**V1.10.3 起 `CoverOwner`（跟随宿主 Form/Control）与 `CoverBounds`（调用方自算矩形，如"宿主窗口 ∪ 弹窗内容区"）可把覆盖范围收窄到应用区域并自动 `TopMost=false`**（`KxFrostDialog`/`PointWheelForm` 已接入，解决"弹窗遮罩压住任务栏/截图工具"；不设时保持全屏旧行为）；`PrepareBackdrop()`（**公开幂等**，`OnShown` 自动调、只截一次）截覆盖区域 → `KxFrost` 模糊 → 回调 `OnFrostReady()` → 淡入；`OnPaintBackground` 原样贴缓存图；关闭统一 `CloseWithResult(result)`（130ms 确认窗口期 + 淡出 + 幂等）；背景图与 Timer 在 `Dispose(bool)` 释放；`CenterContent(Size)` 算内容区居中偏移；`FrostEnabled`/`FrostFade`/`FrostOptions` 可配。**V1.8.2 按需刷新（默认）**：打开截首帧 → `ResumeLiveRefresh()`（最小化恢复）或宿主 `RefreshLiveFrameNow()` 补帧；**`LiveRefresh` 默认 false、`LiveRefreshActive` 默认恒 false（刻意行为，不是故障）**；显式 `LiveRefresh=true` 才启动 300ms 周期（`KxCaptureGuard` 排除 + 采样去重 + `Interlocked` 防重入）。**V1.8.2 进程级共享排除表**：所有遮罩 `OnHandleCreated` 登记、`OnHandleDestroyed`/`Dispose` 注销，多层毛玻璃截到同一张干净底层。**新弹窗自绘整窗内容时继承它，别再自己截屏/管淡入**（`PointWheelForm` 是范例）；**"弹窗显示前先截图"必须调 `PrepareBackdrop`，等 `OnShown` 会截到弹窗自己（光晕）** |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxCaptureGuard.cs` | **截图捕获排除守卫（V1.8.1；V1.8.2 改按需短暂生效）**：`EnsureSupported()` 检测 `WDA_EXCLUDEFROMCAPTURE`（Win10 2004+）；`Exclude(IntPtr[])` 对一组窗口句柄设 `SetWindowDisplayAffinity(hwnd, 0x11)` + `DwmFlush`，返回 `Scope`（`Dispose` 恢复 `WDA_NONE`）——只影响截图、不影响显示。**作用域只包 `CopyFromScreen`（~10ms），采样/模糊必须在作用域外**——V1.8.1 把模糊 ~95ms 也包进来，300ms 周期下窗口约 1/3 时间对截图工具不可见（"截图时弹窗消失"的根因）。**P/Invoke 已显式 `EntryPoint`（混淆红线）** |
| `ThirdParty/kaleidoscope/Kaleidoscope.UI/WinForms/KxFrostDialog.cs` | **存量弹窗一行包装（V1.8.0；V1.8.1 加句柄注册与最小化跟随；V1.8.2 按需补帧；V1.10.3 遮罩只覆盖应用区域；V1.10.4 弹窗不进任务栏 + 遮罩挂宿主 owner）**：`KxFrostDialog.ShowDialog(dlg, owner)` 先调纯函数 `ResolveCoverBounds(owner, dialog, screenBounds)` 算"owner 窗口矩形 ∪ 弹窗按 `StartPosition` 的最终矩形"并夹进屏幕，再显示该范围的 `KxFrostForm` 遮罩、**在弹窗显示前调 `overlay.PrepareBackdrop()` 截图**、再以它为 owner `dlg.ShowDialog(overlay)`——弹窗本身零改动、`CenterParent` 天然屏幕居中；算不出矩形（owner 不是控件/尺寸非法）时退回全屏遮罩 + `TopMost` 旧行为；**V1.10.3 起不再给 `dlg` 设 `TopMost`**（owned window 天然在遮罩上，置顶会挡任务栏/截图工具）；**订阅 `dialog.Resize`：最小化时把遮罩移到屏幕外（`-32000,-32000`）并 `SuspendLiveRefresh()`、恢复时移回（`SyncOverlayBounds`）+ `ResumeLiveRefresh()`（默认模式下它就是"背景跟变"的唯一入口），绝不 `Hide()`——owner 隐藏会连带隐藏弹窗**；**`dialog.Shown` 注册弹窗句柄、`finally` 退订**（补帧时弹窗自身不糊进背景）；`DefaultOptions` 静态属性供宿主同步主题。**本工程所有 Form 弹窗都走它**；已继承 `KxFrostForm` 的弹窗与系统对话框不接 |
| `IrisVision/Views/PointTableForm.cs` | **点位表维护弹窗·大表格版（V2.18.53，取代 V2.18.36 的"起点~终点 + 默认程序号"三行小窗）**：用户反馈旧弹窗"乍一眼看完不知道作用是什么"，改为**一张全量表格**——**一行 = 一个点位**，四列【相机（下拉，Value 存 CameraId 整数）/ 点位号（1~9999）/ 程序号（下拉：【不切换】=-1 + 0~127）/ 所在窗口（只读，"—"=未分配）】，打开即按"相机顺序 + 点位号升序"全量列出（21 点位一屏看完）。**【V2.18.71 混淆红线：两个下拉列的数据源必须是 `DataTable`】**（相机 `Id`/`Display`、程序号 `Value`/`Text`）——**绝不能**用 `List<自定义类>` + `DisplayMember = "属性名"`：发布版 Obfuscar 会改私有嵌套类属性名、编译期字符串不跟着改，DataGridView 反射必抛"不存在名为 Display 的字段"（V2.18.70 现场事故，Debug 永远复现不了）；`CamOption` 只是内存载体，`ProgOption` 已删。守门 = run-e2e-obf 第 0 步 `PointTableProbe` + TestRunner ㉝ 组。**【保存】才生效（三层副本红线）**：本类构造时再深拷贝一份点位表，未点保存（取消/关窗）时 `Saved=false`、`ResultTables=null`，调用方拿不到数据 → 不生效不落盘；保存后回传 → `WindowPointForm` 写进 `_programEdits` → 点主窗【确定】才落相机配置。**增删行**：【新增行】末尾追加（相机跟随当前行、点位号=该相机最大+1、程序号=不切换；**不用 DataGridView 自带"* 新行"**——未提交新行被删会抛"无法删除未提交的新行"，V2.14.29 现场报错）、【删除选中】/Delete 键（支持 Ctrl/Shift 多选）。**校验**：点位号 1~9999、同相机点位号不可重复（重复会让运行时反查落空、两扇窗抢同一点位）；整表清空需二次确认（清空后该型号窗口数塌成 1）。**深色主题两坑（实拍坐实）**：① `DataGridViewComboBoxColumn` 默认 Standard 模式由系统 ComboBox 引擎绘制、**忽略 `DefaultCellStyle.BackColor`** → 深色下整列白底 + 浅色文字看不见，必须 `FlatStyle=Flat`；② 即使 Flat，下拉小箭头仍由系统按钮渲染器画（白方块）→ `CellPainting` 里连箭头一起自绘。**高度自适应**：`Control.Scale` **不缩放 DataGridView 行高**（固定像素），只按构造期估算定高会在放大 1.25 倍后留大片空白（实拍 21 行时下方空 170px）→ `FitDialog` **之后**由 `AdjustHeightToRows` 按真实行高重算并重新居中，上限=工作区 88%，空表保底 3 行高。**入口 = `WindowPointForm.OpenPointTableEditor`（型号行【点位表…】）**；改交互先读类头注释 |
| `IrisVision/Views/TextInputForm.cs` | **通用单行文本输入弹窗（V2.18.54 新增）**：工程此前没有通用输入框（补录序列号走 `SerialInputForm`、型号维护走整表弹窗），而"输入一个型号名"弹整张型号表太重，故抽此小窗。外观对齐 `SerialInputForm`（蓝横幅 + 白面板 + 蓝主按钮），回车=确定 / Esc=取消，预填 + 全选 + 聚焦。**校验规则由调用方以委托传入**（`Func<string,string>`：返回 null/空=通过、返回文案=不通过并留在窗内），本类只做"非空兜底 + 报错留在窗内"——新增用途不用改本类。对外 `Value`（Trim 后；仅 `DialogResult.OK` 时有意义）。`pnlHeader.Tag = UiRound.HeaderTag`（已有自绘横幅，补标题栏只补关闭钮）。**首个使用者 = `WindowPointForm` 的【新建型号…】**；后续其它"输入一个名字/数值"的场景直接复用它，**不要每个功能各写一个输入框** |
| `IrisVision/Views/PointWheelForm.cs` | **窗口点位编辑弹窗·毛玻璃遮罩版（V2.18.40；V2.18.41 改继承库 KxFrostForm；V2.18.69 遮罩跟随宿主窗口；V2.18.39 截屏假透明；再上一版 V2.18.38 白色圆盘、V2.18.37 深色卡片、V2.18.36 三列原生弹窗）**：**窗体由库基类 `KxFrostForm` 设定**（默认全屏 + TopMost；**V2.18.69 起构造传 `coverOwner` 时设 `CoverBounds = 宿主矩形 ∪ 560×560 内容区`、TopMost 自动关闭**，Bounds/StartPosition/Opacity 仍由基类设）——本类构造**不要再自己设这些属性**；原 560×560 内容区**在遮罩内居中**（`_ox/_oy` + `ContentPoint`，全部控件/提示坐标加偏移）。**背景/淡入/关闭全部由库基类负责（V2.18.41）**：`PrepareBackdrop()`（`OnShown` 自动调）截覆盖区域 → `KxFrost.CreateBackdrop` → 预放大 → `OnPaintBackground` 原样贴 → 淡入；关闭走基类 `CloseWithResult`（130ms 确认期 + 淡出 + 幂等）。**本类只 override 三处**：`FrostOptions`（`KxFrostOptions.ForTheme(AppTheme.IsDark)`，浅色 α90 / 深色 α100——**alpha 不能调太高**，168 会糊成纯白）、`OnFrostReady`（`_wheel.BeginIntro()` + 焦点）、`OnFrostCloseRequested`（确定时 `PlayConfirmPulse`、退出中心手输）。**旧的自建字段/方法已全部删除，别再往回加**：`_backdrop`/`_fadeTimer`/`_closeTimer`/`_fadeDir`/`_closing`/`_pendingResult`、`OnPaintBackground`/`OnShown`/`CaptureBackdrop`/`OnFadeTick`/`OnCloseTick`/子类 `CloseWithResult`（与基类同名会隐藏基类实现、关闭幂等失效）/`OnFormClosed`。**转盘/按钮自身实底**（转盘由 `WheelDial` 铺 `_colDiscFill` 实底盘、关闭钮圆内实底），**不要再画白色 `Clear`/淡蓝实边/柔光**。**不用 `TransparencyKey`**（空白处点击穿透 + 抗锯齿键色杂边）、**不用 `UpdateLayeredWindow`**（分层窗口下子控件渲染异常）、**不用 DWM 模糊**（Win7/远程桌面不可用）。**关闭钮在右上**（`CloseX = 428`、`CloseY = 96`；**不要换回库 `KxCloseButton`**——它是 Label + 无条件铺满 `NormalBackColor` 白方块）。**拖动已全部删除（V2.18.40 末，用户明确"就固定不动也可以"）**：`DragMoveHelper.cs` 已删、`OnMouseDown` 重写与 5 处 `Attach` 已删，弹窗固定居中，**别再加回来**。布局锚点（内容区坐标）：转盘 `(80,80,400,400)`、顶部相机胶囊 `(TabY=30,TabH=36)`、**右上小 ✕ `(428,96,36,36)`**、左下【手输点位】`(72,430,96,36)`、**右下悬浮圆形确定按钮 `(428,428,56,56)`（V2.18.41 从 412 移出转盘圆面；点击即 `DialogResult.OK` 关闭，Enter 同效）**、底部一行四态彩色提示 `(InfoY=484)`。中心手输 1~9999（点中心大数字或【手输点位】进入，Enter 确认 / Esc 取消）、全局 Esc/Enter。**`AutoScaleMode=None` 固定像素；`_txtCenter.AutoSize=false`**（否则 44px 被压成 36px、中心偏上）。**内环一律 `animate=false`**（`LoadCamera` 无 `animateInner` 参数）：外环换候选/点位时内环直接到位，消除"中心副标题写 P000、内环却高亮中间项"的错位。**z-order 红线**：`Controls.Add` 把控件加到最底层，后添加的确定/手输按钮会被 400×400 转盘盖住——`BuildControls` 末尾必须统一 `BringToFront()`。对外 `SelectedCameraId/SelectedStationNo/SelectedProgramNo`；**入口 = `WindowPointForm.EditWindowPoint`（双击格子，V2.18.69 起传 `this` 作遮罩宿主）**，改交互先读类头注释 |
| `docs/IrisVision.md` | **项目文档（V2.10 合并版）**：① 用户使用说明（操作手册）② 系统总览与设备清单 ③ 扫码枪对接 ④ 相机对接 ⑤ PLC 通讯对接与对外协议定义（§5.5）⑥ 计数与结果流转 ⑦ IP/参数速查 ⑧ 版本演进 |
| `docs/上位机通讯封装范式.md` | 通讯架构技术总结（连接/心跳/重连/UI 解耦范式，跨项目可复用，独立保留） |
| `ThirdParty/kaleidoscope/Tools/obfuscate-host.ps1` | 库统一混淆入口（V3.0.19 起宿主改用；内置 Obfuscar 2.2.50：构建产物混淆 → `VerifyPlaintextGone`/`RequireAscii` 字节视图断言 → 日志写 `Mapping.log`；`-ObfuscarExe`/`-ForbidAscii` 等可选参数；**V2.11.3 起支持可选 `-ProjectDir <宿主工程目录>` 约定模式**〔自动取 `<目录>\obfuscar.xml` / `bin\Release` / `bin\Obfuscated`，显式 `-Config`/`-InPath`/`-OutPath` 优先〕；本工程**显式传三参 + `-LogFile`**、不传 `-ObfuscarExe`/`-ForbidAscii`，自动定位库 `Tools\obfuscar\2.2.50`） |
| `ThirdParty/kaleidoscope/Tools/obfuscate-host.template.xml` | 库宿主混淆模板（V2.11.3 新增；4 占位符 + 示例 Module + `Models*` SkipNamespace / 按 `FullName` 判类型的 SkipType / `HideStrings=true` 注释；复制到宿主 `obfuscar.xml` 后只改模块名与跳过规则，`IrisVision/obfuscar.xml` 即照它改写） |
| `IrisVision/obfuscar.xml` | 混淆配置模板（V3.0.19 起照库 V2.11.3 `Tools/obfuscate-host.template.xml` 改写：4 占位符 + **5 个 Module 同批混淆**〔Core/Stores/Hsl/Security + IrisVision.exe〕+ `IrisVision.Models*`/`Kaleidoscope.Models*` SkipNamespace + `OkNgBadge` SkipType + `HideStrings=true`；UI 控件库/第三方 dll/原生核不列入，见技术栈红线） |
| `IrisVision/build-obfuscated.ps1` | 一键混淆发布脚本（**V3.0.21 起七步**：`[1/7]` Release 构建 → `[2/7]` 库 `obfuscate-host.ps1`（Obfuscar 2.2.50）5 模块改名并断言，产物落暂存 `bin/Obfuscated-obf` → `[3/7]` 校验产物 + 把 UI 控件库/第三方 dll/原生核/interop/config 补进**暂存目录**（ConfuserEx 从 InDir 解析引用）→ `[4/7]` **ConfuserEx 第二层**（库 `Tools/confuse-host.ps1`：anti tamper + constants + ctrl flow，不改名）→ `[5/7]` **库 Release 加固 `harden-release.ps1`**（guard 版 `KxSecurityNative.dll` + 签名 `integrity.dat`，13 个受保护文件 + `VERSION` 行 = exe FileVersion 主.次.构建）→ `[6/7]` **IL 探针**（5 程序集全量 JIT）+ 6s 冒烟 → `[7/7]` 打包前 `make-integrity.ps1 -Verify`（带 `-PubKeyB64`/`-Version`）复核 + 自动打包 zip，保留 `-VersionTag`、新增 `-ManifestVersion`、`-KeyFile` 默认取 `tools/IntegrityKey/*.key`），产物 bin/Obfuscated/（含 `Mapping.log` / `Confuser.log`）+ 上传包 bin/IrisVision_{版本号}_release.zip（**固定清单 15 项〔含 `integrity.dat`〕+ 存在时 `hsl.dat` = 16 条目**、不含 `Mapping.log`/`Confuser.log`/PDB/私钥/运行时配置；**V3.0.14 起随包带 `KxSecurityNative.dll` 授权原生核，V3.0.20 起为 `KX_RELEASE_GUARD` 版**） |
| `ThirdParty/kaleidoscope/Tools/harden-release.ps1` / `make-integrity.ps1` / `confuse-host.ps1` | **库 Release 加固工具链（V3.0.20 接入加固、V3.0.21 按库 V2.11.5 加第二层）**：`confuse-host.ps1` 跑 ConfuserEx 1.6.0（anti tamper + constants + ctrl flow + anti ildasm，**不改名**，必须在 Obfuscar 之后、签名之前）；`harden-release.ps1` 五步（编译 `KX_RELEASE_GUARD` 版 `KxSecurityNative.dll`〔反调试 + 启动自校验 + 内嵌独立完整性公钥〕→ native 敏感明文扫描 16 项 → ECDSA P-256/SHA256 签名 `integrity.dat`〔带 `-Version` 生成的 `VERSION` 行〕→ 校验）；复核用 `make-integrity.ps1 -Verify -TargetDir <OutDir> -Header "IRISVISION-INTEGRITY-V1" -PubKeyB64 <公钥> -Version <版本>`。**完整性私钥三重分离（V3.0.23）**：① 与激活码私钥分离；② **与其它项目分离**（本项目用专属完整性密钥对）；③ 私钥/公钥分离（私钥 `tools\IntegrityKey\*.key`，DPAPI、gitignore、只在厂商电脑；公钥 `tools\IntegrityKey\integrity-pubkey.txt` 入库）。**header 与公钥改为构建期注入**（库 V2.11.7：宿主 csproj 传 `KxIntegrityHeader`/`KxIntegrityPubKeyB64`/`KxIntegrityInjected=true` → 库 csproj 生成 `KxIntegrityConfig.cs` 编进 `Kaleidoscope.Security.dll`；native 侧同组值经 `build-native.ps1` 编译进 native；**库的 `#else` 回落值故意不变** → 其它宿主零影响）；任一项被篡改或缺失 guard 原生核/托管 `IntegrityGuard` 校验即失败 |
| `IrisVision/tools/Check-ObfuscatedIl.ps1` | IL 健康探针（V2.18.10 新增；V3.0.19 起对 5 个混淆目标逐程序集全量 `PrepareMethod`，`BAD_METHODS=0` 才放行） |
| `CHANGELOG.md` | 版本改动记录（最新在前） |
| `.opencode/skills/irisvision-test/` | **自动化测试 skill（V2.15.18）**：run-all.ps1 一键"构建→回归用例→UI 探针→冒烟"；TestRunner.cs 用例集、UiProbe.cs 窗体探针；**发布前专项 `run-e2e-obf.ps1` + `e2e-mock.py`（V2.18.67 沉淀）**＝mock PLC/扫码枪/双相机验证混淆产物四条通讯链路，独立于 run-all 不拖慢日常；改动后必跑 run-all，出包后必跑 e2e（见"自动化测试 skill"与"发布前专项"节） |
| `IrisVision/tools/DocShot/` | **培训配图 harness（V2.16.6）**：DocShot.cs 直连真实窗体实拍 `docs/images/`（11 张），改了界面重跑即换图；check_docs.py 一键核验 + md_to_pdf.py 转 PDF；用法见目录内 README |
| `IrisVision/tools/DocShot/RealShot.cs` | **真进程实拍驱动（V2.16.8）**：另起真实 exe 开全部门窗实拍（静态对话框地面真相，管线分工见 DocShot README）；开窗点击只许 PostMessage（SendMessage 点模态框会卡死，V1 事故） |
| `docs/光阑视界操作员手册.md` / `客户技术手册.md` / `内部手册.md`（各+同名pdf） | **培训文档三份制（V2.16.6）**：操作员（大白话）/ 客户技术（给方法不给实现，无 dev 账号）/ 内部（含开发者账号与技术实现篇）；旧 `上位机操作说明书(.md/_EN.md)` 已删 |

## 构建与验证命令

```powershell
& "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe" `
  IrisVision/IrisVision.csproj /p:Configuration=Debug /p:Platform=AnyCPU /t:Build /nologo /v:m /m
```

- 构建成功标准：输出 `IrisVision -> ...\bin\Debug\IrisVision.exe` 且无 error；
  同时构建前自动跑库 `Tools/build-native.ps1`（首次需 VS“C++ 的桌面开发”工作负载）并在输出目录
  留下 `KxSecurityNative.dll`（V3.0.14 授权原生核，缺它授权判定恒为未激活）；exe 必须是 64 位
  （`Prefer32Bit=false`，COR 标志无 `32BITPREFERRED`，否则 32 位进程加载 x64 原生核失败——V3.0.15）。
- ⚠️ **首次拉代码 / 换机器必须先 `git submodule update --init`**（V2.18.2）：工程用 `ProjectReference` 引
  `ThirdParty/kaleidoscope/Kaleidoscope/Kaleidoscope.csproj`，HSL/SQLite 的 dll 也 HintPath 到该库的 `libs\`；
  V3.0.14 起授权层的 `LicenseGate` 还依赖库内 `native/KxSecurityNative`（由 csproj target 调
  `Tools/build-native.ps1` 编译，产物在 `native/KxSecurityNative/bin/<Configuration>/`，已 gitignore）。
  子模块没拉 → 构建报"引用的项目不存在 / 找不到 HslCommunication.dll"，发布脚本会直接抛"先执行 git submodule update --init"。
- 改构建输出（csproj 路径/bin 目录/主 exe 名）时，同步改全局技能 `winforms-ui-debug` 附录 A 的 IrisVision 行（防开工查表拿到旧值）。
- 无单元测试框架；以构建通过 + 冒烟测试为验证手段——**已固化为自动化测试 skill（V2.15.18）**，见下节。

### 自动化测试 skill（irisvision-test，改动后必跑）

```powershell
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1"
```

- **按需分模块跑（V3.0.2，用户明确要求"小改动别每次全量"）**：全量一轮几分钟，改一个按钮/纯函数时
  只跑相关组 **5~20 秒**出结果。**三条命令就够了**（模块别名表在 `run-all.ps1` 顶部 `$Modules`，
  名单靠正则从源码 `Want("方法名")` 抓，`-List` 可查全部）：

  ```powershell
  run-all.ps1 -Module lib-ui                                    # 按模块别名（推荐，不用记方法名）
  run-all.ps1 -Only TestIconGlyphPaths,TestScreenFit             # 按方法名（自动分流到用例层/探针层）
  run-all.ps1 -List                                             # 查别名 + 34 个用例组 + 19 个探针组
  run-all.ps1 -Layers build,tests                                # 只跑某几层
  ```
  12 个别名：`lib-ui`（库 UI 控件族）/`titlebar`（自绘标题栏）/`frost-dialog`（毛玻璃与弹窗）/
  `point-config`（点位/型号/转盘）/`settings`/`report`/`plc`/`scan`/`camera`/`auth`/`config`/`theme-i18n`。
  **四条红线**：① **按需模式默认不含冒烟**（要启动真实 exe 两轮），只有显式 `-Layers ...,smoke` 才跑；
  ② **交付前 / 大改动 / 动了通讯协议或混淆相关代码 ⇒ 必须全量**（无参数，四层全跑）；
  ③ **防呆不允许关**：名字拼错/方法改名时 `run-all.ps1` 退出码 1、`TestRunner`/`UiProbe` 侧再挡一层
  （`--only=` 一个都没命中 → 退出码 2），**绝不产出"0 条用例 + 全绿"的假象**；
  ④ **新增测试方法必须写 `if (Want("名字")) ...` 那一行**（否则按需模式永远选不到），
  并按模块加进 `$Modules`；`-List` 与模块校验都靠这个格式，**别改写成 foreach/数组遍历**。
- **三层验证一条命令跑完**：① 构建（MSBuild Debug 零 error）→ ② 回归用例集（**1737 条**，
  `TestRunner.cs` 经 Roslyn csc 编译到 `bin\Debug` 运行，覆盖 SN/型号 ASCII 打包、PLC 从站读写往返、
  配置默认值与旧 json 兼容、扫码错误文本过滤、窗口布局统一模型、点位→程序号映射、密码哈希/DPAPI、
  **S7-300 中转（配置/偏移/Boolean 写法/条码截断/新件清零状态机）**、**本地数据报表（建库/件级汇总/
  点位明细/异步写入/未启用 no-op/显示上限 maxRows）**、**报表导出 Excel（XLSX zip 结构/转义/多表名）**、
  **软件授权 ECDsa（产品身份/设备码/payload/临时密钥签发验签/门禁隔离）**、**用户系统（角色归一/账号名合法性/会话时效/播种/校验/改密/增删/坏行容错）**、I18n、
  **屏幕适配 `UiLayout.ScaleFor`/`WindowedBounds`**、**`KxIconButton` 角色/等级文字测量口径（V2.18.66）**、
  **`InputDropdownArrow.ComputeBounds` 几何口径（V2.18.68）**、**`KxDialogWindowPolicy` 弹窗窗口策略
  （任务栏/owner 挂载/覆盖矩形/离场哨兵，V2.18.70）**、**混淆安全（下拉绑定必须 DataTable、
  点位表窗体真实构造 + 列契约 + 源码白名单防回退，V2.18.71）**、**日期时间选择复用库控件
  （V3.0.1：三个自研类已不在程序集 / `KxDateTimePicker` 契约与外观五项 / 弹层布局常量自洽 /
  `KxClockDialCore` 表盘纯函数 / `KxThemeTokens` 主题桥接行为 / 源码与 csproj 防回退）**、
  **齿轮几何单源与设置按钮预设（V3.0.3：`KxIconGeometry` 九项常量〔齿尖 10.2/齿根 7.5/轴孔 2.8/
  8 齿/两半角/相位〕/ path = 2 个子路径〔轴孔整圆 + 闭式轮廓〕/
  只含 ASCII / 无全角标点〔必须 `InvariantCulture`〕/ 预设常量 32·0.6·E713·`Segoe MDL2 Assets`·16px /
  `KxSettingsButton` 壳·字体字形·动效·悬停 45°·占比·无障碍名契约）**、
  **日志写入与显示序号（V3.0.5：库 BOM / 写完立即读回 / `LogAction` 能力仍在 /
  宿主不再自建写盘 / 协调器补发事件带 seqNo / 主窗体 null 不投递 + 旧拍序号丢弃）**、
  **顶栏渐变与深色可读性（V3.0.6：`ResolveForeColor` 深浅五档换算与幂等 / 渐变两端色差 ≥12 级
  且业务条与背景 ≤6 / `PaintGradientSlice` 上红下蓝方向性 + null 画布 + 零尺寸不落笔 /
  `PadPainter` 离屏真落笔〔非纯黑〕且异常被吞 / **自动垫底：`KxTitleBar` 实现 `IKxBackdropProvider`、
  `KxBackdrop.FindProvider` 跨 `HostArea` 找到标题栏、`HostArea` 恒透明、离屏 `OnPaint`〔不设
  `PadPainter`〕的圆外像素 = 该位置渐变且带方向性** / `StyleTabControls` 幂等 + 字体增大自动增高 /
  源码防回退：`ShowBottomDivider` 恒 false、宿主不再出现 `PadPainter =`/透明守卫/自绘切片、
  库仍走自动发现、NumericUpDown 不在原生主题白名单）**、
  **件轨迹日志（V3.0.7 打底 + V3.0.8 补盲区 + V3.0.16 返回值 + V3.1.2 空闲心跳速率修复，共 46 条）：`DescribeCode` 四档 / 真实调
  `LogPieceProgress` 验"1/2 不报完成 →
  跳过(3) 已收拍数=应检数仍缺点位时告警且不报完成（数个数必误判）→ 凑满才报完成 →
  汇总只打一次" / **V3.0.16 返回值 4 条（未凑满/跳过(3) 返回 false、凑满返回 true、同拍重发返回 false）**
  / 源码锚点：判据 `expectedNow > 0 && doneNow > 0` + ContainsKey、
  件号快照守卫、空闲心跳 60s + 两处复位、汇总方法体内无任何 PLC 写调用 /
  **V3.0.8 盲区 A 行为 6 条（真实反射调 `NotePlcReadHealth`：首次 Warn 带通道与"别据此判断 PLC 没发"/
  连续失败不刷屏 / 拨早节流时刻后 60s 补一条 / 恢复一条 / 恢复只打一次 / 健康态静默）+
  源码契约 8 条（`NotePlcReadHealth(true,null)` ≥2 处 / 读失败留痕带通道 / 边沿方法体无 PLC 写入与
  通道受理 / 心跳带"本段轮询…次/秒" / `_idlePollCount = 0` ≥2 处 / 相机文件可读 /
  `排空相机残留应答`+`串位迹象` / `staleTotal > 0` 守门）**、
  **V3.1.2 空闲心跳速率行为 5 条（真实反射调 `PollNewRequest` 走空闲分支：产出心跳日志 / 第一段
  60s 速率 8~12 次/秒 / 第二段空闲累计约 240s 时速率仍 8~12 次/秒〔旧实现≈2.4〕/ "已连续"秒数仍
  累计约 240s / 字段齐备）+ 源码防回退 2 条（分母必须是 `polls / Math.Max(1.0, segmentSec)`、
  `segmentSec` 必须在刷新 `_lastIdleLogUtc` 之前取）**、
  **V3.0.9/V3.0.16 扫码结果 40004（㊳ 组 57 条）：V3.0.18 新增 7 条（`_scanResultClearLock` 字段 + 三处入锁源码锚点 + MainForm 失败分支提示/不登记清 0）；行为 37 条——释放分支
  40004 保留 1、`_scanResultWritten` 同步保留、通道释放为 `ChNone`、日志含"扫码结果保留 1 …
  整件检测完成时清零 0；下一件受理时也会兜底清 0"；`BeginScanChannel` 场景 A〔同协调器〕与场景 B
  〔重建后字段归 0、从站仍挂 1〕都把 40004 无条件清 0、`_scanResultWriteUtc` 重置、日志带"曾写 1"；
  **V3.0.16 整件完成清零行为 17 条**（未完成整件不清 0、凑满返回 true 且 LogPieceProgress 自身不写 PLC、
  Flush 清 0 + `_scanResultWritten=0` + 写时刻重置 + 审计原因 + 件轨迹日志、幂等不重复清、
  件号守卫〔新件已写 1 时丢弃上一件清 0 标志不覆盖〕、BeginScanChannel 清遗留待清登记）+
  **V3.0.16 手动结算清零行为 9 条**（`RequestScanResultClearAfterManualSettle` 登记件号/标志为 true →
  Flush 清 0 + `_scanResultWritten`/写时刻归 0 + 审计原因「手动结算清零（清掉本轮残留 1）」+
  日志「手动结算 → 扫码结果 40004 已清零 0」；件号前进不覆盖新件结果 1）+ 源码锚点 20 条
  （`BeginScanChannel` 无条件 `_plc.WriteScanResult(0);` 且同步清状态 / `StepScanChannel` 方法体
  不执行 `_plc.WriteScanResult(0);`、不把 `_scanResultWritten` 置 0 / 释放日志文案 /
  字段注释写明 V3.0.16"整件检测完成时清零 + 绝不在释放时清 0"语义 / `FlushScanResultClearAfterPiece`
  可切出且含写 0 + `_scanResultWritten=0` + 写时刻重置 + 件号守卫 `if (seq != _pieceSeq) return;` /
  `PollNewRequest` 认领新请求前调 Flush / `DoCameraShot` finally 登记件号+归因+标志 /
  Coordinator 有 public `RequestScanResultClearAfterManualSettle` / `MainForm.SettleCurrentPiece`
  在结算成功后调它）**）、
  **V3.0.10 扫码审计/延迟回读/旧码门控/报表按钮（㊴ 组 139 条）：PlcService 未建站写审计（Info + 不一致 Warn /
  一次性原因取后即清 / 零地址守卫）+ 建站延迟回读（一致确认 / 改写 Warn / 连续写入只认最后一次 /
  CancelScanAudit 置 long.MaxValue + 代次递增 + 无日志 / ResetResultRegisters 原因 + 相机结果清 0 + 0 通道）+
  协调器（空闲收码/失败忽略、OnScannerCode 同步写 SN、结果1等复位旧码忽略、重试 4 次耗尽→补录覆盖 2→1、
  人工提前输入 2s 窗保留/超窗丢弃、扫码枪残留兜底清、等码超时、三场景清 0 原因、40001=0 边沿回执、释放保留）+
  源码锚点（PlcService / ProductionCoordinator / MainForm / ReportForm）**）；
  离线可跑不需要现场设备）→ ③ UI 交互回归（**795 条**，真实窗体探针；V2.18.36 起含
  "新型号从零建点位"一组、**V2.18.37 起含"光环转盘弹窗"一组（双环候选/手输边界/布局/绘制）**、
  **V2.18.41 起该组反射锚点改库基类 `KxFrostForm`、并含最小化跟随 7 条断言**、
  **V2.18.42 起含"屏幕适配"一组（9 弹窗 × 4 档工作区 × 3 断言）**、
  **V2.18.43 起含报表窗 6 条暗锚（筛选条壳几何/按钮品牌蓝语义/Accent 未被覆盖）**、
  **V2.18.45 起毛玻璃组另加 7 条（`LiveRefresh` 默认 false / 未显示时 `LiveRefreshActive=false` /
  未显示时 `RefreshLiveFrameNow` 安全 / 共享排除表存在 / 句柄创建即登记 / Dispose 注销 /
  `_wasMinimized` 边沿字段）**、
  **V2.18.46 起含"数字框左框不被套壳盖 + 开发者模式表格自适应"一组（真实 SettingsForm 三个
  NumericUpDown 内部无 `KxPillShell` / 账号表 Fill / 表头+3 行 ≤ 表高 / 列宽合计 ≤ 可视宽 /
  两页最右控件不出可视区 + 无横向滚动条；TestRunner ㉖ 组另有 14pt 字体复现高风险场景一组）**、
  **V2.18.47 起该组另加 3 条产品型号配置表格锚点（`AutoSizeColumnsMode=Fill` / 列宽合计 ≥ 可视宽-6 /
  表格右缘不出窗体；对应"列表要充满整个区域"）**、
  **V2.18.51 起另含 ⑮ 组 5 条圆角路径包围盒断言（锁库 V1.8.4 合并后"宿主+库"双重平移复发）**、
  **V2.18.64 起另含 ⑯ 组 21 条自绘标题栏/图标按钮断言（图标路径、按钮默认值/离屏墨迹/四种动效、
  标题栏 HostArea 右对齐/系统钮墨色/最大化委托优先）；V2.18.65 起该组再加 10 条（GlyphRatio 默认/
  夹紧/0.6、AddHostItem 覆盖宿主预设 Margin、宿主 10px 间距生效〔HostArea 宽=32+10+32（V3.0.3）〕、
  44px 栏内容纳 32px 按钮、按钮上下不出宿主区、0.6 墨迹多于 0.5）；**V2.18.66 起该组再加 15 条
  （角色文字 10 条：默认关闭/默认 Muted/未开启测量正方形/Warn≠Muted 色/开关+文字进入角色模式/
  宽度=图标+间距+文字且高=边长/离屏按角色取色墨迹>8px/**圆标内图标同步角色色**/
  **显式 `RoleGlyphColor` 覆盖后圆标变蓝且红墨迹消失**/关闭后恢复正方形；标题栏双击 5 条：
  `_dragPending` 字段存在/按下进待定/未移动松开=普通单击且不最大化/`OnDoubleClick` 触发最大化）；
  **V2.18.67 起该组再加 2 条宿主防回退锚点（直接读 `MainForm.cs` 源码：不再出现
  `btnLogin.BadgeVisible =` 赋值、仍保留 `btnLogin.ShowRoleText = signed;`；
  不构造 MainForm——那会建服务连设备）**、**V2.18.69 起另含 ⑨-d 组 16 条遮罩收窄断言
  （`CoverOwner`/`CoverBounds` 生效且 `TopMost=false` / 跟随宿主移动 /
  `ResolveCoverBounds` 四类分支 / 转盘遮罩=宿主∪内容区且内容居中 / 登录菜单锚点=外壳 /
  源码防回退：host 取壳 + `topMost: true`）**、**V2.18.70 起另含 ⑨-e 组 9 条弹窗窗口策略断言
  （共享常量 `DialogShowsInTaskbar==false` / `KxFrostForm` 实例 `ShowInTaskbar=false` /
  `KxFrostDialog` 源码四断言〔设任务栏开关 / `overlay.Owner = hostForm` / owner 解析兼容 Form 与 Control /
  弹窗自身不再设 `TopMost=true`〕/ `KxFrostForm` 离场哨兵取共享常量 / WPF 两文件源码防回退）**、
  **V3.0.1 起另含报表窗日期框段：两框真实类型=`KxDateTimePicker`（不再是原生 `DateTimePicker`）/
  显示格式 / 初值 / 强调色=品牌蓝 / 中英占位；调 `TogglePopup` 按 `ClientSize ==
  CardWidth × CardHeight` 认卡片窗口（内嵌弹层是库内 private 嵌套类）并断言内部控件两两不重叠、
  都在卡片内，`ClosePopup` 收起；深/浅主题切换后 `KxThemeTokens.IsDark` 跟随〔`finally` 恢复原主题〕**、
  **V3.0.3 起 ⑯ 组再加 10 条：库预设 `KxSettingsButton` 真实控件（32×32 / 字体字形 E713〔`Glyph` 留空〕/
  `GlyphFontFamily`=Segoe MDL2 Assets / 字号 16 / Spin / 悬停预转 45° / 占比 0.6 /
  `AccessibleName="设置"` / 离屏字体墨迹 / Spin 不抛异常）+ 宿主源码防回退（`MainForm.Designer.cs` 里
  类型已是 `KxSettingsButton`、不再手设 `Glyph`/`ClickMotion`；`MainForm.cs` 不再手设 `GlyphRatio`）**）、
  **V3.0.10 起 `TestReportForm` 另加 5 条启用态临时库断言（IsReady / 构造后按钮保持可用〔旧实现此处已灰〕/
  Show 后自动查询完成恢复按钮 / 空库状态"共 0 件" / 手动再点查询仍恢复可用，`finally` 删临时库）**）
  → ④ 进程冒烟
  （启动真实 exe 两轮：存活 + 建站/上电初始化日志关键字；**V2.18.35 起每轮启动前自动等
  残留 IrisVision 进程退净（最多 15s）**，防 UI 探针刚结束时的单实例 Mutex 竞态误报
  "进程提前退出 ExitCode=0"；提前退出会打印当日日志尾部便于定位；**V2.18.64 起每轮另测
  主窗体自绘标题栏 4 组（`WS_CAPTION` 未置位=无系统标题栏 / 启动铺满工作区不盖任务栏 /
  发鼠标消息点自绘最大化钮后变窗口化(≥600×400) / 再点回铺满工作区）+ 日志"主窗体已最大化"关键字；
  点击走 `Invoke-TitleBarClick`（找高度 44（V2.18.65 起；此前 40）、宽度=窗体宽的
  KxTitleBar 子窗口句柄，发 WM_LBUTTONDOWN/UP，等价真实用户点按钮）**）。
- 任一层失败即非零退出并打印 FAIL 明细（含"期望=…实际=…"）；先甄别是"产品 bug（修代码）"还是
  "既有行为锚点变更（确认约定后同步文档再改断言）"，**禁止为了让测试变绿而盲改断言**。
- ⚠️ TestRunner **禁止调用 `ConfigStore.Load()/Save()`**（无参版固定读写 `bin\Debug\Config\appconfig.json`，
  会覆盖开发机现有配置）；配置类测试只用 JsonConvert 序列化往返 + 反射调 `ApplyDefaults`（纯内存）。
- **沉淀铁律（用户明确要求，不许等提醒）：凡本次任务新增了可测的纯逻辑功能、修了 bug、或做了新的
  冒烟检查项，做完后必须把对应测试用例/冒烟步骤【同步补进本 skill 的脚本】**
  （纯逻辑 → `scripts/TestRunner.cs` 对应分组；进程级检查 → `scripts/smoke.ps1`），让用例库随代码一起长大；
  只改文档/注释而无行为变化的可以不补。**新增测试方法时另做两件事（V3.0.2 起，否则按需模式选不到它）**：
  ① 在 `RunAll()` 写 `if (Want("方法名")) 方法名();`；② 按功能归属加进 `run-all.ps1` 的 `$Modules`。
  改完重跑 run-all 确认全绿才算任务完成。
- **ps1 脚本编码红线**：skill 下 `.ps1` 含中文必须存 **UTF-8 with BOM**（Windows PowerShell 5.1 对
  无 BOM 文件按 GBK 解析，中文注释会破坏语法）；新写 ps1 后自查前三字节 = EF BB BF。
  - ⚠️ **【V3.0.25 新增】字符串字面量里禁止用全角引号 `“”`（PowerShell 5.1 的 tokenizer 会当成引号）**：
    `throw ("...违背“协议规则只在 native”的承诺...")` 会让解析器认为字符串在 `违背` 之前就结束了 →
    报「表达式或语句中包含意外的标记」，而且**报错位置指向字符串中段、看不出真正原因**，
    极易误判成编码问题（文件其实有 BOM）。**注释行里的 `“”` 无害**（注释整行被忽略）→
    于是同一个文件里"注释没问题、字符串里出错"，极难自查。
    **正确写法**：字符串内用中文直角引号 `「」`，或干脆不用引号。
    **改完 ps1 必须跑语法检查**：
    `[System.Management.Automation.Language.Parser]::ParseFile(path,[ref]$null,[ref]$errs)`。
- 脚本内仓库根 = `$PSScriptRoot` 向上**四级**（scripts → irisvision-test → skills → .opencode → 根）。

### 发布前专项：混淆产物端到端通讯（e2e-mock，不进 run-all）

```powershell
& ".\IrisVision\build-obfuscated.ps1"     # 先出混淆包 + IL 探针 + 内置冒烟
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1"        # 验混淆产物
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -S7    # 追加 S7 故障专项
```

- **为什么单独一层**：run-all 的三层验的是 Debug 源码构建，证明不了"混淆后二进制还能说协议"。
  V2.18.10 事故（旧版 `HideStrings` 写坏 8 个方法 → S7 心跳全丢、现场"连上即崩"）正是 Debug 全绿、
  混淆版通讯全废。V3.0.19 起 5 个模块（exe + Core/Stores/Security/Hsl）同批混淆且已恢复
  `HideStrings=true`，本层仍是最后一道功能防线。本脚本用**真实协议**把上位机围成"现场"。
- **mock 组成**：手写 Modbus TCP 主站（MBAP + FC3/FC6，直接对打 NModbus 从站）+ Mock 扫码枪
  （连上收 LON、**第 2 次起的每次 LON 都推码**——真实枪每次触发都重读）+ 两台 Mock 基恩士相机
  （`PW`/`T2`/`OF`/`PR`/`T1` 应答，T2 时把真实 JPEG + iv4p 落 FTP）+ 真实 SQLite 报表与归档断言。
- **断言覆盖**：三通道握手往返与复位、指令序列与触发次数、归档 jpeg/iv4p 双格式且路径含 SN、
  FTP 源已删、件级 1 条（SN/型号/总结果/OK/NG/点位数）+ 点位明细 2 条（图片路径真实存在）、
  日志关键字与无未处理异常、进程优雅退出 ExitCode=0；`-S7` 追加 S7 启动/连接失败退避重连/生产不中断。
  默认 43 条、`-S7` 46 条，整轮约 25 秒。**V3.0.9 起 e2e 断言按新口径**：第一件复位扫码请求后
  断言 40004 **仍为 1**（留 1.5s 抢清窗口，改回旧实现立刻红）；第二件的受理判据必须用
  `scanner.sn_count`（扫码枪被重新触发推码），**不能用 40004==1**——V3.0.9 起它还挂着上一件的 1，
  `wait_until` 会立即满足、脚本随即把 40001 写 0 撤掉请求 → 第二件永不落地（件级报表 0 条，实测踩过）；
  请求保持到读到结果再复位，与真实 PLC 行为一致。
  **V3.0.16 起 e2e 断言改按整件完成清零**：`prepare()` 把 U171-A 缩成 **2 个应检点位**（两台相机各 1 拍），
  第一件拍完 2 拍即整件检测完成 → 断言 `wait_until(40004 == 0)`、"第二件开始前 40004 为干净 0"、
  日志 `整件检测完成 → 扫码结果 40004 已清零 0` 与审计原因 `整件检测完成清零（一轮做完清 0，清掉上一轮残留 1）`，
  并断言**不再**出现"先把上一件扫码结果复位 0（上一件曾写 1）"（整件完成已提前清 0）→ 默认断言 40 → 43 条、
  `-S7` 43 → 46 条；`--keep` 会把被测程序 `Logs/Config` 拷到工作目录 `app_logs`/`app_config` 便于事后排查。
- **安全设计（可在有现场数据的目录跑）**：只写被测产物目录的 `Config/Logs/MainSetting`，
  测试前把这三个目录备份到工作目录、测试后恢复；配置模板 `bin\Debug\Config\appconfig.json` **只读**，
  改造副本才写进被测目录。`-Debug` 可改测源码构建做对照，`-Keep` 保留工作目录排查。
- **两条实现红线（踩过）**：
  ① **mock 连接线程方法不能叫 `_handle`**——Python 3.13 的 `threading.Thread.__init__` 里
  `self._handle = _ThreadHandle()` 会覆盖子类同名方法，子线程启动即
  `TypeError: '_thread._ThreadHandle' object is not callable`（3.14 才改名 `_os_thread_handle`）；
  命名用 `_conn_loop`。本机 `python` 实际解析到 anaconda 3.13.9，改名前必崩。
  ② **Modbus FC3 响应的 byteCount 是字节数不是寄存器数**：`n = body[1] // 2`，当寄存器数用会
  "扫码结果读不到"假失败。另：`run-e2e-obf.ps1` 里给 `$args` 赋值会与 PowerShell 自动变量纠缠，
  用 `$pyArgs` + 显式 `$pyExe`（带版本打印，便于确认跑的是哪个解释器）。

### 混淆发布命令（V2.14.31；V3.0.19 改用库统一入口 obfuscate-host.ps1）

```powershell
& ".\IrisVision\build-obfuscated.ps1"
```

- **一键跑完全流程，无需任何引导**：Release 构建 → 调库 `ThirdParty/kaleidoscope/Tools/obfuscate-host.ps1`
  （Obfuscar 2.2.50 同批混淆 5 个模块 + 字节视图断言）→ 校验 5 个混淆产物存在 → 补 UI 控件库/第三方 dll/
  `KxSecurityNative.dll`/interop/config/`hsl.dat` → **IL 健康探针** → 启动保活冒烟 → 清运行时目录 →
  **自动打包上传 zip**（版本号取最近 git tag）。
- **IL 健康探针（V2.18.10，不可跳过）**：`tools/Check-ObfuscatedIl.ps1` 用
  `RuntimeHelpers.PrepareMethod` 对 5 个混淆目标（exe + Core/Stores/Security/Hsl）全部方法强制 JIT，
  `BAD_METHODS>0` 立即中止发布。背景：旧版 2.2.010716 的 `HideStrings=true` 会写坏部分方法 IL
  （V2.18.10 事故）；**V3.0.19 在 Obfuscar 2.2.50 下已恢复 `HideStrings=true`**（实测 4997 方法
  `BAD_METHODS=0`），改混淆器版本/配置/Skip 规则后必须重过探针。
- **`obfuscar.xml` 是库脚本模板**：4 个占位符由 `obfuscate-host.ps1` 替换；`SkipNamespace` 必须含
  `IrisVision.Models*`/`Kaleidoscope.Models*`，`SkipType` 必须含 `IrisVision.Controls.OkNgBadge`；
  UI 控件库 `Kaleidoscope.UI.WinForms.dll` 不列入 Module。
- **版本号参数**：`-VersionTag 2.18.10` 可显式指定包名版本，用于修复版尚未提交/打 tag 的情况（默认仍取最近 git tag），避免与上一版同名覆盖。
- 产物：上传包 `IrisVision\bin\IrisVision_{版本号}_release.zip`（固定清单 15 项：夹杂混淆的 5 模块 +
  运行依赖 dll + config + 原生核/可选 hsl.dat，**已排除运行时 Logs/Config/MainSetting 与映射文件**）；
  混淆目录 `IrisVision\bin\Obfuscated\`（整个目录拷现场部署亦可，含 `Mapping.log` 重命名对照日志——
  Obfuscar 2.2.50 不再生成独立 `Mapping.txt`，对照表写在日志开头——供内部排查崩溃栈）。
- **触发词**：用户说"发布/出发布版/混淆版/打包上传/生成可部署软件"等，直接跑本命令并把上传包路径报告给用户即可，**禁止再驱动用户一步步教流程**。
- 混淆不改功能；日常 Debug 构建（上面那条）不受影响。混淆版 PDB 失配不能断点，排查用 Debug 版 + 日志。

## 文档同步（铁律：每次任务必须主动完成，不许等用户提醒）

> 文档同步与代码改动同等重要，是任务"完成"的判定标准之一。做完代码改动后**主动逐条核对下表**，
> 全部更新完毕才算任务结束，无需用户提醒"记得更新文档"。遗漏文档同步 = 任务未完成，返工。

- **`CHANGELOG.md`**：顶部新增/更新当前版本小节，写明"改动范围、为什么这么改、优化点"三部分（参考既有 V1.x 小节格式），改动再小也记。
- **`README.md`**：目录结构、核心业务流、构建方式有变化时同步更新；**新增可配置项时必须在"可配置项"一节补充说明**（含字段名、默认值、用途）。
- **`docs/IrisVision.md`**：寄存器地址 / 相机指令 / 通讯流程等通讯类改动，必须同步（对应第四/第五部分）并写明版本号（放第八部分"版本"）。
- **`docs/IrisVision.md` 第一部分**：用户可见的操作变化（按钮/流程/新功能/排查项）同步更新，保持操作员手册与代码一致。
- **`AGENTS.md`**：若本次改动引入了新的项目约定（红线/约定/命令/文件导航变化），同步更新本文件。
- **代码注释**：改动处注释详细到小白能看懂；新文件/新方法写清头部说明；中文保持 UTF-8。
- **提交前自检**：`git status` + `git diff` 确认改动范围与文档同步都完成后再交付；用户不要求 commit 时只留工作区改动即可。