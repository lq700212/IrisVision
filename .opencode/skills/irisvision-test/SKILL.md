# IrisVision 自动化测试（irisvision-test）

IrisVision（WinForms/.NET Framework 4.7.2）项目专属的**构建验证 + 回归测试 + UI 探针 + 冒烟测试**
四合一 skill，另附**混淆产物端到端通讯专项**。把"每次改完代码 / 每次出包前要做的验证"固化成一条命令，不用重复造轮子。

## 何时使用

- 用户要求"冒烟测试""跑一下测试""验证一下改动没破坏功能"时；
- 每次完成代码改动、构建通过之后，作为交付前的标准验证步骤；
- **小改动（改一个按钮/一个纯函数/一份文档）**：用 `-Module <别名>` 或 `-Only <方法名>` 只跑相关组
  （几秒~几十秒），别每次全量（见下方"按需分模块跑"）;
- **交付前 / 大改动 / 动了通讯协议、混淆相关代码**：必须全量 `run-all.ps1`；
- 排查"这次改动是否引入回归"时；
- **出混淆发布包时**：`build-obfuscated.ps1` 之后必须补跑 `run-e2e-obf.ps1`
  （验证混淆与 Release 加固没有破坏 PLC/扫码枪/相机/S7 四条通讯链路，默认 45 条；
  `-S7Live` 60 条验 S7-300/MES 真实链路（需 `pip install python-snap7`）；
  `-NG` 验 NG 判定路径；**`-Diff` 做混淆版 vs Debug 版差分比对——直接回答"混淆有没有混坏"**）。

## 使用方法

总入口（依次执行：构建 → 回归测试用例集 → UI 交互探针 → 进程级冒烟，任一失败即非零退出）：

```powershell
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1"
```

也可单独执行某一层：

```powershell
# 仅构建（Debug）
powershell -File ".opencode\skills\irisvision-test\scripts\build.ps1"
# 仅回归测试用例集（反射驱动，不需要现场设备）
powershell -File ".opencode\skills\irisvision-test\scripts\tests.ps1"
# 仅 UI 交互探针（真实窗体，放屏幕外不打断用户）
powershell -File ".opencode\skills\irisvision-test\scripts\uitests.ps1"
# 仅进程级冒烟（启动 exe → 存活 + 建站日志检查 → 关闭）
powershell -File ".opencode\skills\irisvision-test\scripts\smoke.ps1"
```

总入口支持跳层：`run-all.ps1 -SkipBuild` / `-SkipUi` / `-SkipSmoke`（改文档后只想快验一次时用）；
想精确到"跑哪几层"用 `-Layers build,tests`（**显式给 `-Layers` 时 `-Skip*` 不再叠加生效**）。

### 按需分模块跑（V3.0.2，小改动不必全量）

全量一轮要几分钟（1785 条用例 + 795 条探针 + 两轮真实 exe 冒烟）。改一个按钮、一个纯函数时，
只跑相关组通常 **5~20 秒**出结果：

```powershell
# ① 按模块别名（推荐，不用记方法名；别名 → 组名的映射表就在 run-all.ps1 顶部 $Modules）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1" -Module lib-ui

# ② 按测试方法名（可精确指定；用例组与探针组会自动分流到对应层）
powershell -ExecutionPolicy Bypass -File "...\run-all.ps1" -Only TestIconGlyphPaths,TestAppTitleBarAndIconButton

# ③ 查所有可用名字（模块别名 + 34 个用例组 + 19 个探针组）
powershell -ExecutionPolicy Bypass -File "...\run-all.ps1" -List

# ④ 只跑某几层（改文档/只改纯逻辑时省掉 UI 与冒烟）
powershell -ExecutionPolicy Bypass -File "...\run-all.ps1" -Layers build,tests
```

| 模块别名 | 改这些文件时用 |
| --- | --- |
| `lib-ui` | 库 UI 控件族：圆角/胶囊/图标按钮/标题栏/下拉菜单/主题桥接 |
| `titlebar` | 主窗体自绘标题栏 / 图标按钮 / 屏幕适配 |
| `frost-dialog` | 毛玻璃与弹窗（`KxFrostForm`/`KxFrostDialog`/弹窗窗口策略） |
| `point-config` | 窗口点位/型号/拖拽换位/光环转盘/点位表 |
| `settings` | 设置窗体：配置模型/菜单权限/S7 配置页/数字框套壳 |
| `report` | 数据报表 / Excel 导出 / 日期时间选择 |
| `plc` | PLC 协议：ASCII 打包 / 从站往返 / 协调器 / S7 中转 |
| `scan` | 扫码枪：错误文本过滤 / 串口与 TCP / 补录弹窗 |
| `camera` | 相机指令与判定 / 存图归档与清理 |
| `auth` | 软件授权 / 账号密码 / 登录框 |
| `config` | 配置模型与迁移（`ConfigStore`/`AppConfig`/布局） |
| `theme-i18n` | 深浅色主题 / 中英切换 / 杂项默认值 |

**四条设计口径（改这个 skill 时别破坏）**：

1. **防呆优先于方便**：`-Only`/`-Module` 里出现不存在的名字 → `run-all.ps1` 立即失败退出码 1；
   绕过它直接调 `tests.ps1 -Only` / `uitests.ps1 -Only` 时，`TestRunner`/`UiProbe` 侧还有第二道防线
   （传了 `--only=` 却一个都没命中 → 退出码 2）。**绝不允许"0 条用例 + 全绿"**——那比没跑更危险。
2. **名字来源单一**：`run-all.ps1 -List` 是从 `TestRunner.cs`/`UiProbe.cs` 源码里抓 `Want("方法名")`，
   `$Modules` 里的名字也会逐个校验存在性。所以**新增测试方法必须写 `Want(...)` 那一行**，
   方法改名后模块表腐烂会立刻报错，而不是静默少跑一组。
3. **按需模式默认不含冒烟**：冒烟要启动真实 exe 两轮（约 20 秒），只有显式 `-Layers ...,smoke` 才跑。
   **交付前/大改动/动了通讯协议或混淆相关代码 ⇒ 仍必须全量 `run-all.ps1`**（无参数）。
4. **改了模块表要重跑一遍验证**：`-Module <新别名>` 至少跑一次确认组名都能命中。

**选哪层 / 哪组的判定表**（改完代码自查）：

| 改动位置 | 建议命令 |
| --- | --- |
| 只改 Markdown/注释/文档 | `-Layers build`（或干脆不跑） |
| 库内纯函数（几何/动效数值/布局计算） | `-Module lib-ui` 或 `-Only <对应组>` |
| 宿主某个弹窗的布局/控件 | `-Module <对应别名>`，如 `report`/`settings`/`frost-dialog` |
| PLC/相机/扫码枪协议与状态机 | `-Module plc` / `-Module camera` / `-Module scan`（**交付前再全量**） |
| 配置模型字段/迁移 | `-Module config`（**交付前再全量**） |
| 混淆相关（`obfuscar.xml`/发布脚本/下拉绑定） | **全量 + `run-e2e-obf.ps1`**，不含糊 |

## 四层测试设计 + 发布前专项（V2.15.x 起 UI 交互独立成层）

| 层 | 脚本 | 验什么 | 依赖 |
| --- | --- | --- | --- |
| 构建 | build.ps1 + check-branding.ps1 | MSBuild Debug 编译零 error，产出 bin/Debug/IrisVision.exe；check-branding 品牌检查（V2.16.5：app.ico 七层齐全 + csproj ApplicationIcon 接线 + exe 产品名 IrisVision/中文说明 + 内嵌图标可提取） | MSBuild |
| 用例集 | tests.ps1 + TestRunner.cs | 纯逻辑回归（**1785 条**）：SN/型号 ASCII 打包、PLC 从站读写往返、配置默认值与新旧 json 兼容、扫码错误文本过滤（V3.0.11：`ERROR*` 默认与旧默认迁移、`IsPlausibleSerialText`、重试间隔状态机、自动 LON 取消与等码恢复补发、`ScanFailedManualEntry` 弹窗时机、锁与门控重排、开拍 SN 快照、UI 不回写 SN 源码锚点）、窗口布局统一模型、点位→程序号映射、密码哈希与 DPAPI、**S7-300 中转（偏移/按位写/条码 String/新件清零；V3.0.17 NG 早发 + 立刻唤醒写线程 + 跳过点位当拍写 3）**、**本地报表与 XLSX 导出**、**软件授权 ECDsa**、**用户系统**、I18n、**屏幕适配 UiLayout**、**KxIconButton 角色文字与动效内核**、**登录框下拉箭头几何 `InputDropdownArrow.ComputeBounds`**、**弹窗窗口策略 `KxDialogWindowPolicy`（任务栏/owner/覆盖矩形/离场哨兵，两栈共享）**、**混淆安全（V2.18.71：点位表窗体真实构造 + 下拉 DataTable 契约 + 源码白名单防回退）**、**齿轮几何单源与 `KxSettingsButton` 预设契约（V3.0.3：描边齿轮九项常量 / path=2 子路径 / 字体字形 E713·`Segoe MDL2 Assets`·16px / 32px 壳 / 悬停 45°）**、**顶栏渐变与深色可读性契约（V3.0.6：`ResolveForeColor` 五档换算与幂等 / `PaintGradientSlice` 方向性 / **自动垫底三级优先级**〔`KxTitleBar` 实现 `IKxBackdropProvider`、`KxBackdrop.FindProvider` 跨 `HostArea` 找到标题栏、`HostArea` 恒透明、不设 `PadPainter` 的离屏 `OnPaint` 圆外像素 = 该位置渐变〕 / `PadPainter` 显式路径仍可覆盖 / `StyleTabControls` 幂等 / 源码防回退：宿主不再出现 `PadPainter =` 接线与透明守卫）**、**件轨迹日志（V3.0.7 打底 + V3.0.8 补盲区，共 46 条：`DescribeCode` 四档 / 真实调 `LogPieceProgress` 验"1/2 不报完成 → 跳过(3) 已收拍数=应检数仍缺点位时告警且不报完成（数个数必误判）→ 凑满才报完成 → 汇总只打一次" / 源码锚点：判据 `expectedNow > 0 && doneNow > 0` + `ContainsKey`、件号快照守卫、空闲心跳 60s + 两处复位、汇总方法体内无任何 PLC 写调用 / V3.0.8 盲区 A 行为 6 条〔反射调 `NotePlcReadHealth` 边沿仅一次 / 60s 补一条 / 恢复一条 / 健康静默〕+ 源码契约 8 条〔读失败带通道 / 心跳带拍数频率 / 排空残留留痕 / `staleTotal > 0` 守门〕）**、**扫码审计/延迟回读/旧码门控/报表按钮（V3.0.10 ㊴ 组 139 条：PlcService 写 40004 审计与延迟回读 / `IsWaitingForSerial` 收码门控与清码时机 / 四条写结果原因与边沿回执 / MainForm 未受理码显示 / ReportForm 自动查询时机源码锚点）** 等 | 无设备（离线可跑；反射调用 private 成员，走真实代码路径；文件链路用临时目录 harness 自删） |
| UI 交互 | uitests.ps1 + UiProbe.cs | 真实窗体行为（**795 条**，V3.0.10 起 `TestReportForm` 含启用态临时库 5 条：查询按钮不再永久灰；V3.0.11 起 `TestSerialDialogs` 含 `acceptSerials=false` 不误关窗口 2 条）：点位矩阵/光环转盘/毛玻璃遮罩（含 V2.18.69 应用区域收窄 `CoverOwner`/`CoverBounds`/`ResolveCoverBounds`、V2.18.70 弹窗不进任务栏与 owner 挂载源码防回退）/圆角控件族/自绘标题栏与图标按钮/屏幕适配 9 弹窗×4 档/报表窗布局/数字框不套壳/表格 Fill 列宽/圆角路径包围盒/登录框历史账号箭头与菜单锚点/库预设 `KxSettingsButton` 与宿主源码防回退（V3.0.2） 等 | 无设备（窗体放屏幕外，不打断用户） |
| 冒烟 | smoke.ps1 | 启动真实 exe → 进程存活 ≥8s → 当日日志含"PLC 从站建站/上电初始化"关键字 → **主窗体自绘标题栏 4 组检查（无 WS_CAPTION/铺满工作区/最大化↔窗口化双向）** → 强制关闭再启动一轮防"二次启动崩" | 无设备（相机/扫码枪连不上只出 WARN，不影响判定） |

### 发布前专项：混淆产物端到端通讯（不进 run-all）

```powershell
# 先出混淆包
& ".\IrisVision\build-obfuscated.ps1"

# 再验混淆产物（mock PLC/扫码枪/双相机 + 报表/归档断言）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1"

# S7 中转故障专项（指向不可达 IP，验指数退避重连不拖累生产）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -S7

# S7-300 / MES 真实链路专项（V3.0.22 新增：mock S7-300 + mock MES，验 DB1 写入与三拍握手）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -S7Live

# NG 判定路径（下相机返 NG，验结果码 2 / 归档落 NG 目录 / S7 Result=2.0）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -NG

# 差分比对：混淆版 vs Debug 版逐项对照（发布前最硬的一道，见下）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -Diff -S7Live

# 对照验证 Debug 版 / 保留测试目录排查
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -Debug -Keep
```

**V3.0.22 新增：S7-300 / MES 真实链路专项（`-S7Live`）——补上最大的测试盲区**

改这一段之前，e2e 对 S7-300 中转**只测了故障路径**（指向不可达 IP → 验退避重连不拖累生产），
也就是说"上位机真连上 S7-300 之后，DB1 里到底写了什么"**从来没有被端到端验证过**。
而这正是现场最关键的一段——MES 只读 DB1，写错一个字节 = 现场永远收不到/收错数据。
V2.18.7（4 个布尔按位写）/ V2.18.8（Result 大端 REAL）/ V2.18.9（条码 S7 String[18] 带 2 字节头）/
V2.18.11（新件清零）连续四个版本都在修这一段，每一条都是**现场事故**，却没有一条有自动化回归。

`-S7Live` 用 **python-snap7**（真实 S7 协议栈）起一台 mock S7-300 + 一台站在 MES 视角的取数器，
与生产流程**同时跑**（有相机/扫码枪才会有件结算，单独起 S7 mock 是空转——首版就踩了这个坑）：

| 断言 | 对应的现场事故 |
| --- | --- |
| 上位机用 HSL 连上 mock S7-300（ISO-TCP 102） | S7 链路整体不可用（V2.18.10 混淆事故的形态） |
| MES 通过 S7 协议真的读到一件（SN + 判定） | MES 收不到数据 |
| 条码区 = S7 String[18]（`[0]`=maxLen=18 / `[1]`=actLen / `[2..]`=ASCII） | V2.18.8 现场截图坐实：裸 ASCII 无头 → MES 读成 `00789A25` 丢前 2 位 |
| 判定区 = 大端 REAL（OK=1.0 → `3F 80 00 00`；NG=2.0 → `40 00 00 00`） | V2.18.8：写反被 MES 读成 0 或超大数 |
| 三拍握手：MES 置 COMPLETE → 上位机清 Read_ready | V2.18.0 设计的握手被破坏 → MES 反复取同一件 / 永远取不到 |
| MES_heartbeat(D4200.1) **没被**上位机抹掉 | V2.18.7 现场事故：整字节覆盖把 MES 写的位一起清 0 |
| 新件清零：DB1 上是"本件 SN + Result=0.0" | V2.18.11：DB1 挂着上一件结论，现场误判"新件已有结果" |
| PLC_heartbeat(D4200.0) 按期翻转 | 心跳停 = 现场判上位机离线 |
| DB1 无越界告警 + 日志无未处理异常 | 地址写错 / 协议异常 |

**依赖**：`pip install python-snap7`（纯 wheel，无需编译；协议栈自带）。
缺库时脚本给明确提示并以退出码 2 结束，不会跑到一半崩。

**V3.0.22 新增：差分比对（`-Diff`）——直接回答"混淆有没有把功能混坏"**

单跑混淆产物全绿，只能证明"能通过既定断言"；若混淆把某个行为改成了
**另一个同样能通过断言的值**，单跑发现不了。`-Diff` 让 **Debug 版与混淆版在完全相同的
mock 环境下跑同一流程**，然后逐项比对两边的**可观测行为**：

- 相机指令序列与触发次数（PW/T2/OF/PR/T1）
- MES 取到的件（SN + 判定值）
- 归档文件路径与层级（日期/SN/相机/OKNG）
- 报表内容（件级 + 点位级）
- 关键日志行为锚点（18 条：连接/写入/握手/清零/整件完成）

比对时**归一化随机量**（SN 里的秒级时间戳、归档文件名里的毫秒时间戳、日志里的耗时）——
不归一化会把随机量差异误报成行为差异（首版就报了 4 处假差异）。

任一项不一致 → 退出码 1 并打印差异明细 → **发布阻断**。
实测混淆版与 Debug 版在 8 个维度逐项一致。

**`-NG` 路径**：默认只测 OK 判定。`-NG` 让下相机返 NG（`RT,00001,NG,01,NG`），
验证结果寄存器写 2、整件汇总 NG 优先不可回退、归档落 NG 目录、S7 Result=2.0。

**断言条数**：默认 45 条 / `-S7` 50 条 / `-S7Live` 60 条 / `-S7Live -NG` 61 条；
`-Diff` 额外 8 项差分判定。整轮约 25 秒（前面另有约 0.5 秒的探针）。


**为什么必须单列这一层**：前三层验的是 Debug 源码构建，证明不了"混淆后二进制还能说协议"。
V2.18.10 的事故（旧版 Obfuscar 2.2.010716 的 `HideStrings` 写坏 8 个方法 → S7 心跳全丢、现场"连上即崩"）
正是 Debug 全绿、混淆版通讯全废。**V3.0.19 起**发布链改走库统一入口 `obfuscate-host.ps1`
（库 V2.11.3：模板 `Tools/obfuscate-host.template.xml` + 可选 `-ProjectDir` 约定模式；
Obfuscar 2.2.50，`HideStrings=true` 恢复，5 模块同批混淆：`IrisVision.exe` + Core/Stores/Hsl/Security，
已实测 4997 方法全量 JIT `BAD_METHODS=0`），本层仍是最后一道功能防线。**V3.0.20 起**发布链在补依赖后
多一步库 Release 加固；**V3.0.21 起**按库 V2.11.5 改为**七步**并加 ConfuserEx 第二层：
`[2/7]` Obfuscar 2.2.50 改名 → `[3/7]` 未混淆依赖补进暂存目录 `bin\Obfuscated-obf`（ConfuserEx 从 InDir
解析引用）→ `[4/7]` 库 `Tools/confuse-host.ps1`（ConfuserEx 1.6.0：anti tamper 方法体加密 + constants +
ctrl flow，**不改名**）→ `[5/7]` `harden-release.ps1`（`KX_RELEASE_GUARD` 版 `KxSecurityNative.dll` 反调试 +
启动自校验 + ECDSA P-256/SHA256 签名 `integrity.dat`，13 个受保护文件 + `VERSION` 行 = exe FileVersion
主.次.构建）→ `[6/7]` IL 探针 + 冒烟 → `[7/7]` 打包前 `make-integrity.ps1 -Verify` 复核。缺私钥时在
`[1/7]` 构建前就中止（**完整性私钥与激活码私钥分离**：`tools/IntegrityKey/*.key` 只在厂商电脑，
公钥 `integrity-pubkey.txt` 入库且须与库 `IntegrityGuard.PubKeyB64` 同值；可 `-KeyFile` 指定），
发布 zip 为 15 项固定清单 + 可选 `hsl.dat` = 16 条目（含 `integrity.dat`，
不含 `Mapping.log`/`Confuser.log`/PDB/私钥）。**出包后仍须跑本层**（默认与 `-S7` 都要过）。本层用**真实协议**把上位机围成"现场"：

**第 0 步：混淆产物反射探针（V2.18.71 新增，最快、最独立）**
脚本先编译 `scripts/PointTableProbe.cs`，加载**被测目录真实的 IrisVision.exe**，按**构造签名**
（签名不受混淆影响）定位被改名的点位表窗体并**真实构造**（点位非空才会走 `Rows.Add` 的成员解析），
再反射校验两个下拉列"数据源是 DataTable、成员名指向真实列"的契约。结果写 UTF-8 日志文件
（首行 `PROBE-PASS`/`PROBE-FAIL`），调用方读文件判定；失败**直接阻断发布**，耗时约 0.5 秒。
**它覆盖的是 e2e 全链路碰不到的路径**：V2.18.70 的 `不存在名为 Display 的字段` 就在弹窗里，
opens 都不 open 时 e2e 35 条全 PASS，现场一点按钮就崩——"协议都对，界面一开就炸"必须靠这层拦。

| mock 件 | 模拟什么 | 断言 |
| --- | --- | --- |
| 手写 Modbus TCP 主站（MBAP + FC3/FC6） | 汇川 PLC 主站 | 40001→40004、40002→40005、40003→40006 三通道握手往返与复位（**扫码结果通道释放保留，V3.0.9；e2e 把应检缩成 2 点位，拍满 2 拍 = 整件检测完成 → 40004 清 0，V3.0.16**） |
| Mock 扫码枪 TCP 服务端 | 基恩士 SR 无协议 | 连上收 LON、每次触发推码；第 2 次起的**每次** LON 都推（真实枪每次触发都重读） |
| 两台 Mock 基恩士相机 | IV4 无协议 | `PW`/`T2`/`OF`/`PR`/`T1` 应答；T2 时把真实 JPEG + iv4p 落 FTP；**`-NG` 时下相机返 NG** |
| 真实 SQLite + 归档目录 | 本地报表 / 存图 | 件级 1 条（SN/型号/总结果/OK/NG/点位数）+ 点位明细 2 条（图片路径真实存在）+ FTP 源已删 + **OK/NG 分目录正确** |
| **mock S7-300（python-snap7）+ mock MES**（`-S7Live`） | 西门子 S7-300 / MES | ISO-TCP 建连、条码 String[18]、判定大端 REAL、三拍握手、位隔离、心跳翻转、新件清零（详见上节断言表） |

默认 45 条断言（`-S7` 50 条 / `-S7Live` 60 条 / `-S7Live -NG` 61 条）；
任一条失败非零退出。整轮约 25 秒（前面另有约 0.5 秒的探针）。

**V3.0.9 / V3.0.16 口径（改 e2e 扫码断言前必读）**：
- V3.0.9：扫码结果 40004 **不在一复位请求就清 0**——第一件复位 `40001=0` 后要断言 **40004 仍为 1**
  （给旧实现留 1.5s 抢清窗口）；第二件受理信号用 `scanner.sn_count`（扫码枪被重新触发推码），不要
  用 `40004==1`（历史上曾因残留 1 立即满足、脚本撤请求导致第二件永不落地，实测踩过）。
- V3.0.16：整件检测完成（一轮做完，所有应检点位有结果）时上位机把 40004 清 0。e2e 在 `prepare()`
  里把 U171-A 缩成 **2 个应检点位**（两台相机各 1 拍）→ 第一件拍完 2 拍即整件完成 → 断言
  `wait_until(40004 == 0)` 与"第二件开始前 40004 为干净 0"，以及日志
  `整件检测完成 → 扫码结果 40004 已清零 0` / `（原因=整件检测完成清零（一轮做完清 0，清掉上一轮残留 1））`，
  并断言不再走"先把上一件扫码结果复位 0（上一件曾写 1）"兜底分支。
- `--keep` 会把被测程序的 `Logs/Config` 拷到工作目录 `app_logs`/`app_config`（清理前拷出），事后可查。

**安全设计**：只写被测产物目录下的 `Config/Logs/MainSetting`，测试前把这三个目录**备份到工作目录、
测试后恢复**（现场机器上跑也不会丢授权状态/报表库）；配置模板（`bin\Debug\Config\appconfig.json`）
只读，改造后的副本才写进被测目录。`--no-restore` 仅用于确认干净的测试副本。

**跨版本坑（已修，勿回退）**：mock 服务端的连接处理线程方法**不能叫 `_handle`**——
Python 3.13 的 `threading.Thread.__init__` 里有 `self._handle = _ThreadHandle()`，
会把子类同名方法整个覆盖，子线程启动即 `TypeError: '_thread._ThreadHandle' object is not callable`
（3.14 才改名为 `_os_thread_handle`）。命名用 `_conn_loop`。本机实测：PATH 里 anaconda 3.13.9
排在前面，改名前必崩、改名后 38/38 全绿。

## 测试用例维护约定

- **新增测试方法必须同时做两件事**（V3.0.2 起，否则按需模式永远选不到它）：
  ① 在 `TestRunner.RunAll()`（或 `UiProbe.RunAll()`）里写一行 `if (Want("TestMethodName")) TestMethodName();`；
  ② 若它属于某个功能模块，把名字加进 `run-all.ps1` 的 `$Modules` 对应别名（`Runner`/`Ui` 数组）。
  **格式别改**——`-List` 与本脚本的模块校验都靠正则抓 `Want("名字")`。
- 新增**纯逻辑**功能（协议打包/配置兜底/过滤规则/布局计算等）→ 在 `scripts/TestRunner.cs` 对应分组里补用例；
- 新增**通讯协议行为**（PLC 寄存器/相机指令/扫码枪时序/S7 位）→ 在 `scripts/e2e-mock.py` 里补对应
  mock 组件与断言（发布前专项就是"协议级回归"）；只改 UI 断言优先级的话不必动它；
- 新增**下拉/表格绑定**（`DisplayMember`/`ValueMember`/`DataPropertyName`）→ 数据源必须是 `DataTable`
  或 BCL 类型，**不许**用主工程自定义类型的属性名（混淆会改名 → 发布版才炸，V2.18.71 事故）；
  ㉝ 组会扫源码白名单，发布前探针还会对混淆产物真实构造一次；
- TestRunner 用 Roslyn csc（VS18 自带）编译到 `bin\Debug\cc_test_runner.exe` 后运行——BaseDirectory=bin\Debug，
  依赖 dll 与 Logs 目录天然正确；**运行完由 tests.ps1 自动删除 runner**；
- ⚠️ TestRunner **禁止调用 `ConfigStore.Load()/Save()`**（无参版本固定读写 bin\Debug\Config\appconfig.json，
  会覆盖开发机现有配置）；配置类测试只用 JsonConvert 序列化往返 + 反射调 `ApplyDefaults`（纯内存）；
- ⚠️ DPAPI 往返测试使用 isDev=true 的开发者记住文件（%LOCALAPPDATA%\IrisVision），测完自动 Clear；
- UI 视觉类问题不要往这里塞——那类调试走全局技能 `winforms-ui-debug`（harness 截图/像素扫描）。

## 断言失败怎么处理

tests.ps1 输出每个用例的 `[PASS]/[FAIL]` 与末尾汇总；FAIL 的名字带"期望=…实际=…"。
定位顺序：先看是本次改动直接相关（修代码）还是既有行为锚点（确认是否约定变更，需同步文档后再改断言）。
