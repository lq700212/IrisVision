# 版本改动记录

## V3.1.2（2026-12-29）空闲心跳轮询速率算错：随空闲时长衰减到 0.0 次/秒（现场日志实报修复）

> **来源**：分析现场工控机拷回的 `运行日志_20261228.log`（123,797 行）时发现——
> 同一段空闲里，空闲心跳日志的轮询速率从 60s 的 `约 9.0 次/秒` 一路衰减到
> `4.5 → 3.0 → … → 0.0 次/秒`，明明轮询线程一直正常（每段仍约 540 拍），
> 日志却把"轮询正常"说成"轮询卡死/降频"。

- **根因（1 处算术口径错）**：`ProductionCoordinator.PollNewRequest` 的空闲心跳里，
  - 分子 `polls = _idlePollCount` 是**上一段 60s 的拍数**（报完即清零、下一段重新统计）；
  - 分母却用了 `idleSec = (nowUtc - _idleSinceUtc).TotalSeconds`，即**自空闲起点起的累计秒数**
    （一直累加、从不清零）。
  分子每 60s 清零、分母只增不减 → 速率 = 本段拍数 / 累计秒数，第一分钟正确，之后
  `9.0 → 4.5 → 3.0 → … → 0.0`，空闲越久越接近 0。
- **修法**：分母改用**本段实际间隔秒数** `segmentSec = (nowUtc - _lastIdleLogUtc).TotalSeconds`
  （上次打心跳→本次，约 60s），并且**必须在刷新 `_lastIdleLogUtc = nowUtc` 之前取值**；
  "已连续 Xs 未收到任何 PLC 请求"仍用累计 `idleSec`（那是它该有的语义，不动）。
  速率口径：正常 `PollMs=100ms` 约 600 拍/60s ≈ **10 次/秒**；明显偏低才说明走了
  `SlowPollMs=1000ms` 慢速档或被拖住。
- **影响范围**：只改这一条**纯观测日志**的算术，不动任何 PLC 握手 / 写结果 / 受理判定 /
  相机触发逻辑（源码锚点锁住"方法体无 PLC 写入"的既有红线）。
- **文档口径订正**：`docs/IrisVision.md` 现行判读表与说明里两处"正常 ≈1.0 次/秒"笔误
  一并改为"≈10 次/秒"（600 拍 / 60s；V3.0.8 当时算的本来就是 9.x 次/秒）；`AGENTS.md` 同步。
- **版本号**：3.1.1 → 3.1.2（同号同步 `AssemblyInfo.cs` / README badge /
  `docs/IrisVision.md` §八 / CHANGELOG）。
- **回归新增**（TestRunner ㊲ 组）：
  - 行为 5 条：真实反射调 `PollNewRequest`（未建站 `PlcService` → 读不到数据区 → 走空闲分支），
    模拟连续两个 60s 段（第二段空闲累计已约 240s），断言心跳日志真实产出、
    两段速率都落在 8~12 次/秒、且"已连续"秒数仍累计到约 240s（没被误改成段秒）；
    旧实现第二段只会报 ≈2.4 次/秒，必红。
  - 源码防回退 2 条：速率分母必须是 `polls / Math.Max(1.0, segmentSec)`（不得再出现
    `polls / Math.Max(1.0, idleSec)`）+ `segmentSec` 必须在刷新 `_lastIdleLogUtc` 之前取。

## V3.1.1（2026-12-26）授权提示动态刷新：激活成功后左下角红字必须立刻消失（现场实报修复）

> **来源**：用户现场实报——"**工控机上激活后，主界面左下角的红色提示还存在，
> 关闭软件重新启动后，正常了**"。即：激活成功这一步没让界面跟着变，
> 残留的红色"未激活：已停止与相机 / PLC / 扫码枪通讯…"一直挂在状态栏上。

- **根因（不是"忘了刷新"，是设计缺陷）**：左下角状态栏 `lblStatus` 是**多方共写**的控件——
  协调器流程状态（`OnStateChanged`）、一次性提示（`ShowStatusMessage`）、型号切换绿字、
  授权告警都往里写，谁最后写谁生效。V3.0.25 起的"未激活"红字是**一次性写入**的文案，
  写进去后**没有任何人负责擦除**；而协调器的 `SetState` 对相同状态不重复发
  （`ProductionCoordinator.SetState` 的去重），未激活期间流程状态被冻结，
  没有新状态来覆盖它 → **激活成功后红字赖在屏上**，只有重启软件重新初始化状态栏才恢复。
  同一处设计还带来反向毛病：未激活时的红字**会被后来的流程状态文案冲掉**，
  操作员就看不到"设备连不上"的真实原因。
- **修法（把授权提示从"一次性文案"改成"常驻状态"）**：
  - 状态栏写入收敛到**唯一入口** `MainForm.WriteStatusBar`（流程状态 / 一次性提示 /
    型号切换绿字 / 语言刷新全部走它），杜绝旁路写入；
  - 授权无效时，红色告警**独占**状态栏（现场必须一直看得见设备连不上的真实原因，
    不会被流程状态文案冲掉）；授权一旦放行，状态栏**立刻交还**流程状态，红字即刻消失；
  - 放行分支新增 `RestoreFlowStateToStatusBar`：主动用协调器当前状态把状态栏写回去
    （不能只"不再写红字"——没人擦除它）。
- **性能红线（顺带守住）**：授权结论**缓存**在 `_licenseAllowed` 字段，
  只在三个**低频**判定点刷新（启动同步 / 激活成功后 / 每小时巡检）。
  状态栏写入点含协调器流程状态（100ms 级高频路径），
  在那里问 `LicenseRuntime.IsAllowed` 会走 native 完整性校验 ——
  `LicenseRuntime.CommsAllowed` 的注释明令"绝不能挂到协调器 100ms 轮询路径上"。
- **文案去重**：同一句红字原本在两处各写一份（启动同步 + 每小时巡检），
  现统一到 `ShowAuthorizationBlockedHint`，避免日后两处漂移。
- **版本号**：3.1.0 → 3.1.1（默认只递增小版本；同号同步
  `AssemblyInfo.cs` / README badge / `docs/IrisVision.md` §八 / CHANGELOG）。
- **回归新增** `TestLicenseStatusHint`（㊱-c 组，8 条）：纯函数
  `MainForm.AuthorizationHintOwnsStatusBar` 两个方向直测 + 源码锚点守住
  （唯一写入口 / 放行分支确实清红字 / 未激活提示唯一落点 / 高频路径用缓存不在写状态栏时问 native）。

## V3.1.0（2026-12-26）授权口径修订：一机一码讲清楚 + 升级掉授权的三种真实场景（文档/界面口径修正）

> **来源**：用户问"只要我这边激活了就行了吧，设备在不在线不影响吧"——这句话暴露出
> V3.0.25 的文档措辞有歧义（把"要激活的对象"写成了"现场设备"）。
> 本版**不改任何运行时行为、不改协议、不改授权算法**，只把口径改对，并补上黑盒实测出的、
> V3.0.25 文档里没有的关键事实（升级方式决定掉不掉授权 / 版本回滚会被判死）。

- **口径订正一：要激活的是"跑软件的电脑"，不是"现场设备"**。
  V3.0.25 的「现场影响」原文写"现场每一台**设备**的软件都已完成激活"——"设备"两字
  会被读成 PLC / 相机 / 扫码枪，而现场设备根本没有"激活"这回事。
  现改为：**每一台运行本软件的电脑**都要激活；授权是**一机一码**（绑本机硬件指纹）。
- **口径订正二：设备在不在场、在不在线，完全不影响激活**。
  授权判定是**纯本地**的：读本机 `MainSetting\LicenseState.ini` + 验签 + 比对本机指纹，
  **不联网、不碰任何现场设备**（`ActivationForm` 里没有任何 HttpClient/WebRequest/TcpClient）。
- **界面同步（唯一的行为改动，只是文案）**：激活窗口的提示从
  「把设备码报给厂商换激活码…」改成**「设备码一机一码：每台电脑都不同，换机需重新报码」**——
  现场最常见的误解就是"公司那台激活过、拷到现场就能用"，界面必须把这点说清楚。
- **补上 V3.0.25 文档缺的三条实测事实**（黑盒实测，真实启动 + 真实签发激活码）：
  1. **升级会不会掉授权，取决于升级方式，不取决于版本号**：
     覆盖解压（保留 `MainSetting`）→ 授权延续、通讯自动恢复；
     整目录替换 / 卸载重装（`MainSetting` 丢了）→ 变未激活 → 停产；
     换机器 / 换主板 / 换系统盘 → 指纹变 → 需重新报码。
     **现场部署口径：升级必须用「覆盖解压」**（发布包本身不含 `MainSetting`，覆盖天然安全）。
  2. **版本回滚会被判死**：授权核有版本水位（ini `MaxVersion` + 注册表 `MaxVersion`，只增不减），
     跑过 3.0.25 再回滚 3.0.23 → 3.0.23 判「程序版本回退，已按过期处理」→ 停止通讯 → 停产。
  3. **激活记录被改（模拟指纹变化）→ 判「设备指纹不符」→ 停止通讯**（fail-closed，符合预期）。
- **旧口径残留清理**（V3.0.25 只改了 CHANGELOG，README / docs / mockup / 代码注释里还留着旧说法）：
  - `README.md` 两处「未激活只置灰【系统配置】，**不拦生产**」→ 改为真实语义 + 补"一机一码""判定离线可做"。
  - `docs/IrisVision.md` 四处旧口径（§一 启动说明 / §四 授权小节 / §八 版本记录）+ 一处把
    "登录权限"和"软件授权"混说的句子（明确区分：登录权限 vs 授权门禁）。
  - `docs/ui_design_mockups.html` 三处（「启动无闸」「不拦生产」、FAQ「未激活会影响生产吗？**不会**」→ 改为"会"）。
  - `IrisVision/Views/MainForm.cs` 两处注释（`不阻断启动、不拦生产（PLC/相机/扫码照跑）` /
    `未激活只是把…置灰，生产检测照常`）→ 改为 V3.0.25 真实语义。
  - `IrisVision/Models/AppConfig.cs` 一处用词（「**已授权**时检测流程照跑」→ 「**会话仍有效**时检测流程照跑」，
    避免与"软件授权"混淆——本工程的"授权"专指 License）。
- **版本号**：3.0.25 → 3.1.0（同号同步：`AssemblyInfo.cs` / README badge / docs §八 版本记录 / CHANGELOG）。
  **【版本号说明】** 本次直接发布 **3.1.0**（中间未单独发布 3.0.26）——
  原计划的 3.0.26 提交已撤回，与本版合并为**同一个提交、同一个 tag、同一个 Release**。
- **回归新增** `TestLicenseDocWording`（㊱-b 组，18 条）：界面文案断言（激活窗必须讲"一机一码"）
  + 旧口径扫描（`README.md` / `docs/IrisVision.md` **现行口径部分** / `docs/ui_design_mockups.html`
  不得再出现"不拦生产""无启动闸"等旧说法）+ 正向断言（CHANGELOG 必须写明"覆盖解压""整目录替换""版本回退"）。
  `UiProbe` 的 `TestActivationForm` 另加 2 条**界面层**断言（真窗体上的提示文案必须含"一机一码"）。
  **【为什么 docs 只扫现行口径部分】**`docs/IrisVision.md` 第八部分是**各版本当时的历史事实存档**，
  旧版本条目里出现旧说法是正确的、**不该篡改历史** → 已在该章节头加免责说明，断言范围截到该章之前。
- **验证**：全量回归（用例集 **1931/1931** + UI **797/797** + 两轮冒烟）全绿；
  黑盒实测四场景（真实启动 + 真实签发激活码）全部符合预期，见上方「升级会不会掉授权」表。

## V3.0.25（2026-12-26）授权管控增强（未激活即停止现场通讯）+ 协议规则收口到 native（发布版移除托管兜底）

> 本版含两项独立改动：
> ① **授权管控增强**（用户明确要求）：软件未激活时**不与相机、汇川 PLC、S7-300 中转、扫码枪通讯**；
> ② **协议规则收口**：型号寄存器的托管兜底实现从发布版**物理剔除**，协议规则只在 native。
> ① 是**行为反转**（见下方「现场影响」，升级前必读），② 对现场**零影响**。

### ⚠️ 现场影响（升级前必读）

> **口径先说清（V3.1.0 实测修订，原措辞有歧义）**：
> 要激活的是**跑本软件的每一台电脑**，**不是**现场的 PLC / 相机 / 扫码枪（现场设备没有"激活"这回事）。
> 授权是**一机一码**（绑本机硬件指纹），**设备在不在线完全不影响激活**（判定纯本地、不联网）。
> 详见下方「升级会不会掉授权」。

- **改动前**：未激活只是把【设置】→【系统配置】菜单项置灰，PLC 轮询 / 相机 / 扫码枪**照跑**，
  生产检测完全不受影响（AGENTS.md 原口径写的是「门禁语义不得加严」）。
- **改动后**：未激活 / 试用到期 / 设备指纹不符 / 程序完整性校验失败 →
  **上位机不与任何现场设备通讯**（不建连、不发任何报文），产线无法生产。
  - 汇川 PLC：上位机**不再监听 502 端口**（PLC 主站连不进来）；
  - 基恩士相机：**不建立 TCP 连接**（连 T2/PW 等指令一个都不发）；
  - S7-300 中转：**不写 DB1**（MES 收不到心跳 / 条码 / 判定）；
  - 扫码枪：**不连接**（避免"序列号在跳、计数在涨"却没有拍照，误导操作员以为在生产）。
- **升级前必须确认**：**每一台运行本软件的电脑**都已完成激活。否则升级后会直接停产。
  - **一机一码**：设备码绑的是**本机硬件指纹**（MachineGuid + 主板/磁盘/CPU 序列号 → SHA256 前 4 字节），
    每台电脑的设备码都不同 → 现场有几台电脑跑这个软件，就要报几次码、签几个激活码。
    把已激活的整个文件夹拷到另一台电脑，激活记录里的指纹与新机器对不上 → 判「设备指纹不符」并停止通讯。
  - **现场设备在不在场、在不在线，完全不影响激活**：判定是**纯本地**的
    （读本机 `MainSetting\LicenseState.ini` + 验签 + 比对本机指纹），不联网、不碰任何现场设备。
- **升级会不会掉授权（黑盒实测结论）**：取决于**升级方式**，不是取决于版本号。
  | 升级方式 | 授权记录 | 结果 |
  |---|---|---|
  | **覆盖解压**（保留原目录的 `MainSetting`） | 保留 | ✅ 授权延续，通讯自动恢复（日志「授权有效，恢复与现场设备通讯」） |
  | **整目录替换**（删掉旧目录重解压） | **丢失** | ❌ 变未激活 → 停止通讯 → 停产 |
  | 换机器 / 换主板 / 换系统盘 | 指纹变 | ❌ 判「设备指纹不符」→ 需重新报码签发 |
  | 卸载重装（`MainSetting` 一并删掉） | 丢失 | ❌ 同「整目录替换」 |
  - **现场部署口径：升级必须用「覆盖解压」**，或先备份 `MainSetting\LicenseState.ini` 再覆盖、最后放回原位。
  - 发布包**不含** `MainSetting` 目录（16 条目清单已核对）→ 覆盖解压天然不会动授权记录。
- **恢复方式**：从【设置】→【软件授权】完成激活 → **通讯自动恢复，无需重启软件**
  （实测：判定完成后 1 秒内 `PLC 从站监听已启动 0.0.0.0:502`）。
- **死锁防护**：【设置】按钮与【软件授权】菜单项**永不置灰**（置灰了就进不去授权窗口 = 死锁），
  未激活时照常可打开激活窗口。
- **⚠️ 版本回滚会被判死（V3.1.0 实测发现，升级前必知）**：授权核有**版本水位**
  （ini `[License] MaxVersion` + 注册表 `MaxVersion`，只增不减）——
  跑过 3.0.25 之后再回滚到 3.0.23，3.0.23 会判「检测到程序版本回退（当前 3.0.23，历史最高 3.0.25），
  已按过期处理」→ **停止通讯 → 停产**。
  现场若需回滚，必须先清理该机器的版本水位（删 `MainSetting\LicenseState.ini` 的 `MaxVersion` 行
  + 注册表 `HKCU\Software\IrisVision\License` 的 `MaxVersion` 值），否则回滚版跑不起来。

### 改动一：授权管控增强

- **新增统一放行口** `LicenseRuntime.CommsAllowed`（= 既有 `IsAllowed`，**不另立标准**，
  避免两处判定漂移）+ `CommsBlockReason`（现场可读的阻断原因）+ `LicenseDetermined`
  （区分"启动瞬间还没判定"与"已判定为无效"，两者对现场意义不同，文案分开说）。
- **五道闸**（缺一不可）：
  | 位置 | 作用 | 为什么必须有 |
  |---|---|---|
  | `PlcService.EnsureConnected` | 不建从站监听（502 都不听） | 源头不建连 = 真不通讯 |
  | `KeyenceIV4Camera.EnsureConnected` | 不建相机 TCP 连接 | 同上 |
  | `S7RelayService.EnsureConnected` | 不写 DB1（MES 断链） | 同上 |
  | `ScannerTcpService.Worker` | 不连扫码枪 | 放 Worker 循环里而不是 `Open()`：放 `Open()` 的话激活后线程永不启动、必须重启软件才能恢复 |
  | `ConnectionMonitor.Tick` | **主动断开已连接设备** + 停止心跳/重连 | 授权可能在运行中失效（试用到期/指纹变化），只拦"新建连接"不够 |
- **闸的位置都在 `EnsureConnected` 最前面**（早于"已连接就 return true"的早退分支），
  这样"已连接后授权失效"也会真的断链，而不是留着旧连接继续通讯。
- **断开动作幂等**：各服务新增 `DisconnectForLicense()`，已是断开态就直接返回
  （每 2 秒会被心跳调一次，无条件打日志会刷屏）。
- **自动恢复**：判定完成后由 `ConnectionMonitor` 的节流重连自动接回（≤5s，实测约 1s）。
- **UI 提示**：主界面左下状态栏显示"未激活：已停止与相机 / PLC / 扫码枪通讯…"，
  每小时巡检还会弹窗说明"已停止通讯、激活后自动恢复"；启动时只给状态栏提示、不弹窗（不打扰开机）。
- **口径反转的文案同步**：原「生产检测不受影响」这句**已删除**（它现在是错的），
  并加了回归断言防止旧口径文案回来（`TestLicenseCommsGate`）。

### 改动二：协议规则收口到 native（发布版移除托管兜底）

- **问题**：型号寄存器的打包规则已下沉到 native（`KxSecurityNative` 序号 26
  `KxLicPlcPackModel`），但 `PlcService` 里还留着一份**托管兜底副本**，**发布版也带着它**
  → "协议规则只在 native"这条承诺打折：逆向者读托管 IL 就能看懂型号打包规则。
- **改法**：兜底副本移到新文件 `IrisVision/Services/PlcModelPackFallback.cs`，
  **整个文件被 `#if DEBUG` 包住** → Release 编译期产出**零个类型**，发布产物里根本不存在这份规则
  （物理级收口，不是靠约定）。
- **Release 行为**：native 不可用（发布包缺 `KxSecurityNative.dll` / 被隔离 / 被篡改导致守卫失败）
  时**不写任何托管规则**，由 `WriteProductModel` 把**型号序号与型号区一起清 0**
  ——宁可让 PLC 明确读到"没有型号"停线，也不要按上一个型号继续生产出错的货（fail-safe）。
  （只清型号区、序号仍写真实值会形成"序号指向真实型号、型号字符串却是空的"半截状态，比彻底清 0 更难排查。）
- **Debug 行为**：保留同口径兜底，保证研发机没编译出 native 时仍能写型号、不卡住开发链路。
  两条路径**逐字节一致**，由回归用例持续比对。
- **修掉一条"假对比"**：原用例拿 `PlcService.PackAsciiToRegisters` 当参照，
  但那个方法内部**也走 native** → 等于"native 比 native"，无论托管规则怎么改都会通过，
  **根本没验到等价性**。现改为与**托管兜底本体**（`PlcModelPackFallback.Pack`）逐字节比对。
- **两道防回退断言**：
  - 源码级（`TestLicenseCommsGate` 同组）：`PlcService.cs` 不得再出现 `Encoding.ASCII.GetBytes`；
    兜底文件首行必须 `#if DEBUG`、末行必须 `#endif`；csproj 必须注册该文件。
  - **产物级**（发布链 `build-obfuscated.ps1`）：扫**未混淆** Release 版 exe 的元数据类型名，
    发现 `PlcModelPackFallback` 即中止发布；并**反向断言** `PackAsciiToRegisters` 必须存在
    （证明扫描本身有效，避免"扫描逻辑坏了导致永远通过"的假绿）。

### 验证

- **黑盒实测**（启动真实 exe，`KX_DEV_LICENSE=0` 关掉 Debug 兜底模拟未激活）：
  | 场景 | 502 端口监听 | PLC 从站日志 | 相机 |
  |---|---|---|---|
  | 对照组（Debug 兜底生效） | **1** | 「PLC 从站监听已启动 0.0.0.0:502」 | 正常尝试连接 |
  | 未激活组 | **0** | **无任何启动日志** | **一个报文都没发**（无连接失败日志） |
  - 自动恢复：对照组实测「授权有效，恢复与现场设备通讯」→「PLC 从站监听已启动」在 1 秒内完成。
- **回归**：新增 `TestLicenseCommsGate`（行为 5 条 + 源码锚点 5 条，隔离临时 ini 与测试专用注册表根，
  绝不碰真实授权记录）；`auth` 模块 191/191 + UI 38/38 全绿。
- **产物级**：Release 版 exe 字节扫描确认**不含** `PlcModelPackFallback`、**含** `PackAsciiToRegisters`。
### 发布链配套改动：e2e 门禁的「授权注入」（不改这个门禁，它会自己把自己挡死）

- **问题（必须先理解，否则会以为门禁坏了）**：第 8.5 步的「混淆产物端到端通讯门禁」跑的是
  **Release 混淆产物**，而 Release **没有** Debug 构建的"90 天自动授权兜底"（那是 `#if DEBUG`
  编译进去的）→ 未激活的被测程序会**拒绝一切通讯** → e2e 的三通道握手全部失败。
  换句话说：**授权管控增强（改动一）会把这个门禁自己挡死**。
- **解法（绝不用「测试后门」）**：
  - 新增 `.opencode/skills/irisvision-test/scripts/E2eLicenseTool.cs`：**用厂商的激活码签发私钥
    现场签一个激活码**，写进被测产物的 `MainSetting\LicenseState.ini` → 被测程序读到有效授权
    → 通讯放行 → e2e 才能真正验通讯链路。
  - **绝不在宿主代码里加「测试模式放行」开关/环境变量** —— 那种后门在混淆后的发布版里同样存在，
    等于把管控门禁变成可绕过的假门禁。本方案走的是**与现场完全相同的真实签名判定路径**
    （验签 / 产品隔离 / 指纹 / 挑战全在 native 里跑，实测签出 `state=Permanent`）。
  - python 侧 `e2e-mock.py` 新增 `--license-tool` 参数与 `inject_license()`：
    在**隔离完运行时数据之后、启动被测程序之前**注入（顺序很关键：
    隔离会把 `MainSetting` 整个搬走，注入必须在其之后）。
  - 激活记录写在**被测目录**里 → 测完随 `MainSetting` 一起被还原/删除 → **不污染发布目录**。
  - 工具用 **Debug 版**的 `Kaleidoscope.Security.dll` + 原生核（Release 版要求目录里有
    `integrity.dat`，而工具跑在临时目录里没有 → 激活会被守卫拒绝；Debug 版无清单时跳过，
    但**签名验证逻辑与 Release 同源**，我们要的正是"一份真实签名的激活记录落进 ini"）。
  - 工具必须编成 **x64**（原生授权核只有 x64，32 位进程加载它必失败），
    且运行目录要放 `KxSecurityNative.dll` / `Kaleidoscope.Security.dll` / `Kaleidoscope.Core.dll`
    （原生核只在自己进程的 BaseDirectory 里找）。
- **回归隔离的连带修复（V3.0.25 踩坑，勿回退）**：Debug 的 90 天兜底是**懒生效**的
  （库内 `ApplyDebugTrialLicense()` 只在 `Refresh()` 里被调用，`mDebugTrialApplied` 是**全局 static**）。
  授权类用例（如 ㉑ 组）会临时关掉兜底来验"未激活不放行"，若不恢复，
  **它之后的所有用例都处于「未激活」状态** → 需要真建站的用例（② / ㊶）会假失败
  （实测：`-Module plc` 单跑全绿、全量跑却 FAIL，根因就在这里）。
  现在三处兜底：① `TestRunner`/`UiProbe` 启动时 `PrepareTestLicenseEnvironment()`；
  ② ㉑ 组 finally 里补一次 `Refresh()`；③ 需要真建站的用例开头显式调
  `EnsureCommsAllowedForTests()`。
- **通讯闸的日志必须是三态而不是开关（实测踩坑）**：闸门状态最初只记 bool，
  结果发布包黑盒复测时**未激活却只看到「状态变更: 激活状态: 未激活」**，
  **没看到最该出现的那句「已停止与现场设备通讯」** —— 因为"尚未判定"(false) → "已判定阻断"(false)
  不构成状态变化 → 边沿日志不触发 → **现场最需要的那句话永远不出现**，还得自己推断为什么设备不连。
  现改为三态（0=尚未判定 / 1=放行 / 2=已判定阻断），pending→blocked 被识别为一次变化 → 该日志必出现。
- **两个坑（都在本次实跑中踩过）**：
  ① **PowerShell 语法**：字符串字面量里用全角引号 `“”` 会让 **PS 5.1 的 tokenizer 把它当成引号**
     → 解析器认为字符串提前结束 → 报「表达式或语句中包含意外的标记」，
     且**报错位置指向字符串中段、看不出真正原因**（文件其实有 BOM，不是编码问题）。
     注释行里的 `“”` 无害 → 同一文件里"注释没问题、字符串里出错"极难自查。
     字符串内改用中文直角引号 `「」`；改完 ps1 必须跑
     `[System.Management.Automation.Language.Parser]::ParseFile(...)` 语法检查。
  ② **变量名写错 + catch 吞异常 = 根因离现场极远**：授权注入工具的准备段里把
     `$PSScriptRoot` 写成了 `$scriptDir`（本脚本没有这个变量）→ `Join-Path $null "..."`
     只是返回怪路径、异常又被 `catch` 只打一行 → 表现是「工具没编出来、
     `--license-tool` 没传给 python、被测程序因未激活拒绝一切通讯、e2e 40 秒后
     Modbus 连接超时报 Traceback」——**现场症状（通讯不通）与真实原因（变量名）隔了三层**。
     **教训**：catch 里要打**完整异常**（`$_.Exception.ToString()`）而不是只打 `.Message`；
     准备阶段失败要让 e2e **早失败并给出明确指引**（python 侧注入失败直接 `return 3`，
     不再让它跑成 40 秒超时 + 误导性 Traceback）。

- 本版没有改动任何协议格式、寄存器地址、判定逻辑、界面业务功能。

## V3.0.23（2026-12-26）完整性校验按项目隔离：项目专属完整性密钥 + `IRISVISION-INTEGRITY-V1` 清单头

> **来源**：一次针对 `IrisVision_3.0.22_release.zip` 的防逆向强度实测评估（结论：防逆向约 7.5/10，
> 最大残余风险是运行时内存明文，属 .NET 混淆固有上限）。评估给出的加固建议里，
> 本版落实**建议 2：完整性私钥按项目分离 + 清单头标识改本项目名**。

### 问题（为什么必须改）

`integrity.dat`（受保护文件清单）由**厂商私钥**签名、程序内只放**公钥**验签。改动前：

- 完整性签名私钥**与 RFIDPostPro 等项目共用同一把**（两边公钥同值）；
- 清单首行 header 也共用同一个 `RFIDPOSTPRO-INTEGRITY-V1`。

后果：① **任一项目私钥泄露 → 所有共用项目一起失守**（不是"该项目失守"，是"这一类项目全失守"）；
② 排障时看到别的项目的 header 会误判"这不是我们的包 / 是不是拿错了版本"。

> 注：完整性密钥**早已与激活码签发密钥分离**（V3.0.21 起），本次解决的是
> **完整性密钥在项目之间也分离**，不是重新分离激活码密钥。

### 改动

- **生成 IrisVision 专属完整性密钥对**（ECDSA P-256）：
  - 私钥 = 仓库 `tools\IntegrityKey\irisvision-integrity.key`（DPAPI / `KXLSK2` 保护、
    `.gitignore` 排除 `*.key`、**只在厂商电脑**，绝不入库/绝不进发布包）；
  - 公钥 = 仓库 `tools\IntegrityKey\integrity-pubkey.txt`（96 字符 CNG ECC public blob，
    **公钥不是秘密，入库**供构建期注入与核对）；
  - 生成方式 = 库 `Tools\IntegritySigner keygen <私钥路径>`（标准输出即公钥 Base64）。
  - **旧的共用私钥已移出仓库目录**并备份到 `%USERPROFILE%\.irisvision\`
    （`legacy-shared-integrity-*.key`），避免发布脚本"目录里多把 key 时选错"——
    选错会导致"签出来的清单与程序内公钥不配对"→ 完整性校验恒失败 → 软件被判未激活。
- **库升级 V2.11.7（构建期注入 header 与公钥）**：库侧把完整性校验参数从"源码硬编码"
  改成"**宿主 csproj 构建期注入**"：
  - 宿主 csproj 的 `ProjectReference` 上传 `KxIntegrityHeader` / `KxIntegrityPubKeyB64` /
    `KxIntegrityInjected=true` → 库 csproj 的 `GenerateKxIntegrityConfig` Target 生成
    `obj\Release\KxIntegrityConfig.cs` → 编进 `Kaleidoscope.Security.dll`；
  - native 侧同一组值经 `build-native.ps1 -IntegrityHeader / -IntegrityPubKeyB64`
    编译进 `KxSecurityNative.dll`；
  - **两侧同源**（同一个 header 常量 + 同一个公钥文件），不会出现"托管认 A 公钥、
    native 认 B 公钥"的错配。
  - **库的 `#else` 回落值故意保持不变**（那是"没有注入的其它宿主"的路径）→
    其它 9 个宿主零改动、零行为变化（已实测：不注入时 header 回落 `RFIDPOSTPRO-INTEGRITY-V1`、
    公钥回落历史值，且**产物中不含本项目的公钥**）。
- **清单首行改为 `IRISVISION-INTEGRITY-V1`**：发布链的
  `make-integrity.ps1` / `harden-release.ps1` / `build-native.ps1` 三处同源传入。
- **发布链断言改造**（`build-obfuscated.ps1`）：
  - 构建前 3 条：① 库源码含构建期注入分支；② 宿主 csproj 注入的 header 与脚本期望值一致；
    ③ 宿主 csproj 的公钥来源文件与脚本读取的文件是**同一个**（防止两边各用一处值）；
  - 构建后 2 条：读 `obj\Release\KxIntegrityConfig.cs`，断言**真正固化进程序集**的
    header 与公钥 == 仓库公钥文件（这是整套链路的最后一环校验；
    任一环没生效 → 发布版完整性校验恒失败 → 现场表现为"软件被判未激活、系统配置打不开"）。
- **私钥定位改为优先专用文件名**（`irisvision-integrity.key`），找不到才回退到目录内第一个 `*.key`。

- **发布链新增「跨组件契约」断言（V3.0.23 踩坑后补，防同类错配再溜过去）**：native 侧的清单 header
  与验签公钥是**编译期烧进** `KxSecurityNative.dll` 的（`Tools\build-native.ps1` 生成
  `kx_integrity_build.h` 注入宏），而清单首行由 `make-integrity.ps1` 写文件时决定 ——
  **两者是两份独立来源**，任一侧没跟上就会导致「**未篡改的包也校验失败**」
  （现场表现：软件被判未激活、系统配置打不开），而 `make-integrity.ps1 -Verify` 仍显示 PASS
  （它只验清单自身，**不校验 native 期望值**）。
  现在打包前直接读 native 编译期配置头，与**清单实际首行** + **仓库公钥文件**逐字比对，
  不一致即 `throw` 中止发布。
  ⚠️ 本次真实踩过：新增的 `-IntegrityHeader` 传递在补丁拼接时**被拼到注释行末尾而失效**
  （PowerShell 语法完全合法、构建与发布链全绿，只有行为断言才拦得住）→
  guard 版 native 仍认旧 header → 未篡改的包也 FAIL。教训详见库 `CHANGELOG.md` V2.11.7「踩坑」。

### ⚠️ 现场影响（升级前必读）

- **旧发布包（V3.0.22 及之前）的 `integrity.dat` 是用旧私钥签的**：
  - 旧包自带旧程序 → **自洽，不受影响**（旧程序内嵌旧公钥）；
  - **新程序 + 旧清单**（例如现场只替换了 exe / 只替换了部分文件）→ **验签失败** →
    软件会被判"未激活"、系统配置打不开。
  - → **换钥后必须整包替换**（用完整发布包覆盖安装目录），不能只替换单个文件。
- 本版**没有**改动任何运行时业务逻辑、协议、界面；改动全部集中在构建链与密钥材料。

### 换钥操作手册（以后再换一次照此做）

```powershell
# 1) 生成新密钥对（私钥落在 tools\IntegrityKey\，gitignore 已排除 *.key）
& ".\ThirdParty\kaleidoscope\Tools\IntegritySigner\bin\Release\IntegritySigner.exe" `
    keygen ".\tools\IntegrityKey\irisvision-integrity.key"
# 2) 把上一步打印的公钥 Base64 写进 tools\IntegrityKey\integrity-pubkey.txt（入库）
# 3) 若要改 header：同步改 IrisVision.csproj 的 <KxIntegrityHeader> 与
#    build-obfuscated.ps1 的 $IntegrityHeader（两处必须一致，脚本会断言）
# 4) 整体重跑发布链（签名改字节 → 清单哈希需重算）
& ".\IrisVision\build-obfuscated.ps1" -VersionTag 3.0.23
# 5) 现场整包替换（不能只换 exe，理由见上面"现场影响"）
```

### 验证

- 宿主 Debug/Rebuild 构建零 error、零 warning；全量回归 **用例集 + UI 交互 795/795 + 两轮冒烟全绿**。
- **注入生效验证（反射读回编进 dll 的实际值）**：`IntegrityGuard.Header = IRISVISION-INTEGRITY-V1`、
  `IntegrityGuard.PubKeyB64` = 项目专属公钥（96 字符），且与仓库公钥文件、宿主 csproj 读到值三者一致。
- **零影响验证（模拟"其它宿主"：单独构建库项目、不传注入属性）**：header 回落
  `RFIDPOSTPRO-INTEGRITY-V1`、公钥回落历史值，**产物中不含本项目公钥**。
- **native 侧验证**：增量 stamp digest 含项目专属公钥 → 注入确实进了 native 编译。
- 生成物落 `obj\$(Configuration)\`（已被 `.gitignore` 排除），**不污染源码树**。
## V3.0.22（2026-12-26）防逆向加固 P0~P3：发布链签名与日志隔离 + PLC 协议语义下沉 native + 关键路径完整性巡检

> **来源**：一次针对 V3.0.21 发布包（`IrisVision_3.0.21_release.zip`）的防逆向强度实测评估，结论是
> "静态反编译门槛高、但防篡改偏弱、协议语义仍有明文侧漏、混淆日志存在误发风险"，本版按评估建议
> 逐项加固（P0 流程隔离 / P1 明文与清单 / P2 关键路径校验 + native 下沉 / P3 收尾）。
>
> ### 一、评估结论与本版对应（详见交付说明）
>
> | 评估项 | V3.0.21 现状 | 本版动作 |
> | --- | --- | --- |
> | 混淆日志误发 | `bin\Obfuscated\` 里放着 `Mapping.log`（3726 条改名对照）+ `Confuser.log` | **P0**：日志移出发布目录到 `bin\Internal\`，打包前加白名单硬门禁 |
> | 发布物无签名 | 全部 exe/dll `NotSigned`，重打包无任何系统级信号 | **P1**：发布链加 Authenticode 签名（自签开发证书过渡，参考 RFIDPostPro 口径） |
> | 清单漏保护 | `x64\x86\SQLite.Interop.dll` 不在 `integrity.dat` 内 → 可被替换而不被发现 | **P1**：两个 interop 纳入受保护清单 |
> | 协议语义明文 | 库模型 Description 明文写着协议号换算、结果码表、相机指令帧 | **P1**：删掉**重复的那一份**（库里界面 Label 已有同一说明），Core.dll 中文残留 654 段/3194 字 → 341 段/2332 字 |
> | 关键路径无校验 | 完整性校验只在"启动 + 每小时授权刷新"时被动触发 | **P2**：协调器后台线程 5 分钟节流主动巡检（失败只告警，不阻断生产） |
> | 协议语义在托管 | 寄存器打包、结果码语义、握手不变量全在托管程序集里 | **P2**：下沉 native（序号 25~30），托管只剩调用点 |
> | 混淆器版本 | ConfuserEx 1.6.0（2018 官方最后版），社区 fork 未验证 | **P2**：按保守路线**不换二进制**（仅实测新保护项，见踩坑 1） |
>
> ### 新增
>
> - **发布链 Authenticode 签名（V3.0.22 第 6 步）**：用 Windows SDK 的 `signtool` 给最终二进制裁
>   Authenticode 签名——无正式证书时自动生成**自签开发证书**（`%USERPROFILE%\.irisvision\irisvision-dev.pfx`，
>   不入库、不进包），支持 `-CertPfx` / `-CertPwd` / `-TimestampUrl` / `-SkipSign`。
>   自签不建立公信链（系统仍显示"未知发布者"），但让"签名被剥离/文件被替换"成为部署方可自动检测的事实，
>   与 `integrity.dat` 哈希校验形成双保险。拿到 OV/EV 证书后 `-CertPfx` 一行切换。
> - **发布包自检（打包后）**：条目白名单（不得出现 `*.log/*.pdb/*.txt/*.map`）、包内每个 exe/dll
>   必须被 `integrity.dat` 覆盖、签名状态统计（自签时 `SignerCertificate` 有值即算已签）。
> - **打包前白名单硬门禁**：发布目录出现打包清单之外的文件即中止发布（把"别整目录拷给现场"
>   从口头约定变成脚本断言）。
> - **宿主明文扫描 `IrisVision/tools/Check-ReleasePlaintext.ps1`（P1-3）**：对 5 个混淆产物做
>   ASCII + UTF-16LE 双视图扫描，敏感明文（业务类名 / 协议语义中文串 / 现场默认 IP 端口 /
>   授权与完整性字面量）命中即失败；另附中文残留统计（仅报告，供人工判断是否还要精简运维文案）。
>   已接入发布链（第 9 步，打包前必过）。
> - **PLC 协议语义下沉 native（库 V2.11.6，序号 25~30）**：新增 `KxLicPlcProtocolNo`（DataStore 索引 →
>   PLC 协议号）、`KxLicPlcPackModel`（型号寄存器打包）、`KxLicPlcResultCode`（结果码语义）、
>   `KxLicPlcHandshakeVerdict`（三通道握手不变量判定）、`KxLicPlcSeal` / `KxLicPlcSealVerify`
>   （审计封印与校验）。**规则与常量只存在于 native**，托管程序集被脱壳也读不到；
>   每个入口先过完整性 + 自身代码段 + 反调试守卫，改托管代码改不动协议语义。
>   库侧新增 public 薄封装 `Kaleidoscope.Security.PlcProtocolNative` 与完整性探针
>   `Kaleidoscope.Security.IntegrityProbe`。
> - **宿主协议审计层 `IrisVision/Utils/ProtocolAudit.cs`**：把写 PLC 结果 / 型号下发 / 握手判定
>   接到 native 协议层——校验结果码合法性 + 生成审计封印（HMAC，绑定机器指纹 + 动作 + 值，
>   托管无法伪造，事后可核验日志是否被改写）+ 关键路径完整性巡检。
> - **关键路径采样式完整性巡检（P2-7）**：协调器轮询线程每拍调用 `ProtocolAudit.TickIntegrityProbe()`，
>   内部按 5 分钟节流主动跑一次 native 强制全量自检（`integrity.dat` 验签 + 全部受保护文件哈希 +
>   native 自身 `.text` 段比对 + 反调试检测）。
>   **对现场无影响**：后台线程执行、命中 native 内部 15~60 秒随机缓存时是微秒级、
>   未命中约 9 毫秒且发生在"每件一次"的低频路径上；**失败只记日志，不抛异常、不改握手、不阻断生产**
>   （遵守"门禁不得加严"的项目红线）。
>
> ### 改进
>
> - **混淆日志隔离（P0）**：`Mapping.log`（改名对照表）+ `Confuser.log` 从 `bin\Obfuscated\` 移到
>   `bin\Internal\`。此前只要有人"整目录拷贝 `bin\Obfuscated` 到现场"，3700+ 条改名对照就等于
>   直接送给逆向者，第一层混淆当场归零——现在发布目录里一个日志都不会有。
> - **`integrity.dat` 在签名之后重算（第 7 步）**：签名会改文件字节（PE 证书表），原清单哈希立刻失效，
>   必须用同一把私钥重算并 `-Verify` 复核；顺序红线：`guard native 就位 → 签名 → 算哈希`。
> - **SQLite interop 纳入保护清单**：`x64\x86\SQLite.Interop.dll` 此前不在清单内（可被替换而不被发现），
>   现与 native 一起进清单（受保护文件 13 → 15；清单实测 15 条哈希 + header + VERSION + SIG）。
> - **库模型 Description 去协议细节（仅删重复份，非删信息）**：改
>   `Kaleidoscope/Models/CameraConfig.cs` 与 `PlcConfig.cs` 共 14 处——把"协议号=索引+40000"
>   "协议 40007/40008""0=复位/1=OK/2=NG""T1[CR] / RT 帧格式""IV4 约定 0=OK/1=NG"等
>   **协议编号与指令帧**移走，保留"字段用途 / 取值范围 / 0=未配置"这类与协议无关的说明，
>   并把协议细节指向权威出处（"见协议文档""见相机手册"）。
>   **为什么不是"为 IrisVision 删文案"**：协议编号在库里本来就有第二份（`Demo/MainForm.cs`
>   的地址说明 Label 与 `ConfigEditor` 界面都写着"协议号=索引+40000"），删的是**重复那一份**，
>   界面照旧看得到；协议编号的权威归属是协议文档/相机手册，公共配置模型不是它的位置。
>   **对其它宿主零代码适配**（逐项核查 RFIDPostPro / CureLine / Sinan / YoloDetector /
>   ProductionStatistics / AgingTestSystem / HJVision / AIris）：无任何宿主对这些 Description
>   文本做断言；不涉及 API / 序列化字段名 / 默认值；各宿主界面自己的 Label 不受影响。
>   详见库 `CHANGELOG.md` V2.11.6 的"跨宿主影响"一节。
>
> ### 三、发布前通讯验证补强（V3.0.22 第二轮，用户实测诉求："非常担心混淆把功能混坏"）

> **触发**：加固完成后用户要求"详细测 release 包的每一个功能，尤其是通讯、两个 PLC、MES"。
> **核查结论**：查下来发现一个**此前被忽略的测试盲区**——现有 e2e 对 S7-300/MES 中转
> **只测了故障路径**（指向不可达 IP → 验退避重连不拖累生产），
> 也就是"上位机真连上 S7-300 之后，DB1 里到底写了什么"**从来没被端到端验证过**。
> 而这正是现场最关键的一段：MES 只读 DB1，写错一个字节 = 现场永远收不到/收错数据。
> V2.18.7（4 个布尔按位写）/ V2.18.8（Result 大端 REAL）/ V2.18.9（条码 S7 String[18]）/ 
> V2.18.11（新件清零）连续四个版本都在修这一段，每一条都是**现场事故**，却没有一条有自动化回归。

#### 新增

- **S7-300 / MES 真实链路专项（`run-e2e-obf.ps1 -S7Live`，61 条断言）**：
  用 `python-snap7`（真实 S7 协议栈）起一台 **mock S7-300** + 一台站在 MES 视角的取数器，
  与生产流程**同时跑**（有相机/扫码枪才会有件结算，单独起 S7 mock 是空转——首版踩过这个坑）。
  覆盖：ISO-TCP 建连 / 条码区 = S7 `String[18]`（maxLen=18 + actLen + ASCII）/
  判定区 = **大端** REAL（OK=1.0 → `3F 80 00 00`，NG=2.0 → `40 00 00 00`）/
  三拍握手（MES 置 COMPLETE → 上位机清 Read_ready）/ **位隔离**（MES_heartbeat(D4200.1)
  不被上位机抹掉——V2.18.7 现场事故）/ 心跳翻转 / 新件清零（DB1 = 本件 SN + Result=0.0）/
  DB1 无越界告警。
- **混淆版 vs Debug 差分比对（`run-e2e-obf.ps1 -Diff`，8 项判定）**：
  单跑混淆产物全绿，只能证明"能通过既定断言"；若混淆把行为改成**另一个同样能通过断言的值**，
  单跑发现不了。差分让两边在**同一 mock 环境**跑同一流程，逐项比对相机指令序列/触发次数/
  MES 取件/归档路径与层级/报表内容/18 条关键日志锚点。比对前**归一化随机量**
  （SN 秒级时间戳、归档毫秒时间戳、日志耗时）——不归一化会把随机量差异误报成行为差异
  （首版报了 4 处假差异）。任一项不一致 → 退出码 1 → **发布阻断**。
- **NG 判定路径（`run-e2e-obf.ps1 -NG`）**：下相机返 NG（`RT,00001,NG,01,NG`），
  验证结果寄存器写 2 / 整件汇总 NG 优先不可回退 / 归档落 NG 目录 / S7 Result=2.0。
- **发布链新增第 8.5 步「混淆产物端到端通讯门禁」**：
  IL 探针只能证明"方法没被写坏"，**证明不了"逻辑还是对的"**——V2.18.10 的事故形态正是
  "IL 全合法但协议行为全错"。新门禁用 mock 全链路真跑一遍混淆产物（汇川三通道 + 扫码枪 +
  双相机 + S7-300/MES + NG 路径），**失败即中止打包**。离线/无 python 的机器可用
  `-SkipE2E` 跳过（**正式发布前请务必补跑**）。

#### 实测结果（本次）

| 验证对象 | 结果 |
| --- | --- |
| 混淆产物 `bin\Obfuscated`（OK 路径 + S7-300/MES） | 60/60 通过 |
| 混淆产物 `bin\Obfuscated`（NG 路径 + S7-300/MES） | 61/61 通过 |
| **release zip 解压独立测**（现场真正部署的东西） | 60/60（OK）+ 61/61（NG）通过 |
| Debug 对照组（同 mock 环境） | 61/61 通过 |
| **混淆版 vs Debug 差分**（OK 路径） | 8 项判定全一致 |
| **混淆版 vs Debug 差分**（NG 路径） | 8 项判定全一致 |
| 原有 e2e 回归（默认 / `-S7` 故障专项） | 45/45、50/50 通过（无回归） |
| 完整发布链九步（含新门禁） | 全通，产物 `IrisVision_3.0.22_release.zip` |

#### 修掉的测试脚本缺陷（顺带）

1. **配置模板被隔离逻辑误删**：`isolate_app_state` 会把 `app\Config` 整体搬走，
   而模板默认路径正是 `app\Config\appconfig.json`（用 `--app bin\Debug` 做对照组时
   模板就在被隔离目录里）→ `FileNotFoundError`。改为**隔离之前先拷模板**。
2. **准备阶段异常不恢复产物目录**：隔离之后、进入主 try 之前的任何异常会让
   `Config/Logs/MainSetting` 永久留在备份里（现场配置/报表库"人间蒸发"）。
   改为外层 try/except 兜底恢复。
3. **mock MES 客户端偶发掉线**：snap7 客户端长时间高频读写后可能被服务端断开
   （`S7ConnectionError: Not connected`）——**那是 mock 侧问题不是产品问题**，
   但会让断言假失败。已加"读失败即重连"。
4. **断言值写死**：`ok_count`/OK 目录图数在 OK 模式下应为 2（原写成 1），
   NG 模式才是 1。已按模式分别计算期望值。


>
> 本次改动的库 = `ThirdParty/kaleidoscope`（git submodule），它是 **10 个项目共用**的公共库
> （本机核查：IrisVision / RFIDPostPro / AgingTestSystem / AIris / CureLine / HJVision /
> HJVision-WPF / ProductionStatistics / Sinan / YoloDetector，其中 6 个以子模块方式引用）。
> 库内改动分两类，**风险等级完全不同**：
>
> | 类别 | 具体内容 | 对其它宿主的影响 |
> | --- | --- | --- |
> | **纯新增**（无风险） | native 新增导出序号 25~30（协议语义层）；`KxNative.cs` 新增委托/字段/方法；`Kaleidoscope.Security.csproj` 新增 2 个 `Compile Include` | **零行为影响**：既有 24 个 native 导出的实现**一行未改**（`git diff` 无删除行），新序号追加在末尾不占旧序号；`IsLoaded` / `LoadError` 语义不变；只多两个 public 类，无同名冲突（已核查 AgingTestSystem 等） |
> | **文案修正**（零代码适配） | 公共模型 14 处 `[Description]` 去掉重复的协议编号/指令帧 | 无断言、无 API/序列化/默认值变更；仅设置界面 tooltip 与设备描述导出表少掉重复文案，界面协议说明由宿主自己的 Label 提供 |
>
> **库版本号**：按 AGENTS 红线定为 **V2.11.6**（远程最新为 V2.11.5）。**尚未提交**——
> 按流程须先 `fetch` + rebase 到 `origin/main` 确认远程未推进，再先提交推送子模块、最后提交主仓。
> **其它宿主 pull 到 V2.11.6 后的义务**：若自己的 AGENTS/CHANGELOG 写了"库 Vx.y.z"需同步号；
> 若把**已编译的旧版 `KxSecurityNative.dll`** 提交进仓库且不重编，托管层会判定
> `PlcAvailable=false`——**不影响其任何既有功能**（不调用这组新导出），要用新能力才需跟着重编 native。
> - **注册表路径不再有完整明文**：`LicenseRuntime.RegRoot` 由 `const` 改为 `static readonly` +
>   运行期拼接（`const` 会被编译期折叠成单个字面量，发布产物里能直接搜到
>   `Software\IrisVision\License`——明文扫描实测命中，现已消除）。
> - **协议号换算不再留在托管**：`PlcService` 日志里的"协议 40002"改为调 native 换算
>   （`ProtocolAudit.ProtocolNo`），基准常量随之离开托管程序集。
>
> ### 踩坑（改发布链前必读）
>
> 1. **ConfuserEx 加 `anti debug` / `anti dump` 会与 IL 健康探针冲突**：4 项保护基础上加这两项后，
>    混淆产物本身能正常加载，但探针在"JIT 完 `IrisVision.exe`（4532 个方法）→ 再加载
>    `Kaleidoscope.Core.dll`"这一步抛 `BadImageFormatException`（The module was expected to contain
>    an assembly manifest），发布链中止。两项保护会往程序集注入运行期反调试/反 dump 检测，
>    与"逐程序集强制 JIT"的验证方式互相干扰，且存在现场误判导致软件起不来的风险——
>    **本版明确保持 ConfuserEx 1.6.0 的 4 项白名单不变**（anti tamper / constants / ctrl flow /
>    anti ildasm）；将来要加必须先做"探针 + 冒烟 + e2e"全套隔离验证。
> 2. **签名必须在"guard native 就位"之后、"算清单哈希"之前**：签名改文件字节；
>    若签名排在清单之后，清单哈希与文件对不上，native/托管完整性校验恒失败 → 软件被锁成未激活。
> 3. **重算清单必须显式带上 `KxSecurityNative.dll`**：第 5 步 `harden-release` 会自动把 native 补进
>    它自己那份清单，但第 7 步重算会**覆盖**之——不显式带上就把 native 漏出保护范围
>    （漏了 = 攻击者可直接替换 native 绕过完整性校验）。本版由发布包自检兜底（发现未覆盖即中止）。
> 4. **native 侧型号打包必须按 UTF-8 封送**：托管侧原先用 ANSI 封送（中文系统上是 GBK），
>    native 按 UTF-8 严格解码失败 → 型号寄存器全 0 → PLC 侧读不到型号。
>    现托管改 UTF-8 封送、native 对非法 UTF-8 按 `'?'` 逐字节兜底（宁可内容脏一点也不丢内容）。
> 5. **ConfuserEx `resources` 保护不可用于本工程**：加密 `.resources` 后 WinForms 的
>    `ResourceManager` 读不到设计器资源（界面直接崩），本版明确不启用；`rename` 同样不启用
>    （改名已由 Obfuscar 做过，反射/BAML 契约不允许二次改名）。
>
> ### 验证
>
> - 发布链 9 步全绿：条目 16 个、清单覆盖 OK、11 个二进制已签名、敏感明文 0 命中、
>   `integrity.dat` 15 条（含 native + 2 个 interop）验签复核通过、IL 探针 `BAD_METHODS=0`、
>   两轮冒烟（自绘标题栏最大化/还原、授权核加载、PLC 从站监听、上电初始化）通过。
> - 回归：1805 条用例全绿 + UI 交互层全绿 + 冒烟两轮全绿（44.3s）。
> - 混淆产物中文残留：exe 38 段/279 字符（设置界面运维说明，保留）、Core.dll 341 段/2332 字符
>   （通用配置说明，协议细节已清除）、Stores/Security/Hsl 0 段。

## V3.0.21（2026-12-26）现场日志驱动的握手加固 + 新件醒目横幅 + 库升级 V2.11.5（ConfuserEx 第二层 + 独立完整性密钥 + 清单 VERSION）

> **来源**：① 2026-12-25 现场两日运行日志分析（`C:\Users\Administrator\Desktop\log`，24 日 1605 行、
> 25 日 86032 行）暴露的 S7 握手问题；② 用户要求"更新库、适配最新库，混淆也要适配"。
>
> ### 一、现场日志结论（驱动本节代码改动）
>
> 25 日 155 件上报中 **22 次** `Read_ready 置 1 后 15000ms 未收到 MES 的 COMPLETE`（14.2%），
> 而 155 次都写进了 DB1、135 次正常回执（含 28 次 NG 回执）——证明**与判定是 OK 还是 NG 无关**，
> 是 MES 侧偶发漏回一拍；但上位机侧有三处配合性问题：
>
> 1. **15s 阈值太紧**：正常回执中位 2.03s、P90 4.30s、**P99 11.56s、最长 12.04s**（NG 早发 #66），
>    只剩约 3s 余量，慢件会被误判超时（22 次里 19 次是 OK 件）。
> 2. **位写降级判定过宽**：17:44:54 一次 S7 网络超时（`Socket Exception ... Timeout: 3000`）
>    被当成"位地址语法不支持"→ `_bitWriteUnsupported=true` **永久**降级为"读 1 字节→改位→写回"，
>    之后与 MES 并发写同一字节时存在覆盖 COMPLETE 位的风险。
> 3. **超时无诊断证据**：告警只有一句"未收到 COMPLETE"，无法区分"MES 没置位 / 置过又被清 /
>    READY 没写成功 / 压根没采样"，现场只能猜。
>
> ### 二、S7 握手与日志改动（`Services/S7RelayService.cs`、`Utils/S7SignalCodec.cs`）
>
> 1. **握手超时 15s → 30s**（`ReadReadyTimeoutMs`）：依据现场回执长尾（最长 12.04s），给足余量；
>    MES 真停机时最多少等 15s，后续件仍由同一兜底自愈。
> 2. **超时告警带"等待期 DBB4200 采样纪要"**（新增 `S7SignalCodec.BuildByteSampleSummary` 纯函数 +
>    写线程内 256 项字节直方图 `_completeSampleHist`，置 READY 时清零、回执/超时后清零）：
>    输出形如 `采样纪要：30s 内共采样 148 次；DBB4200 分布 04×74、05×74；位状态 PLC心跳(位0)=变化(74/148 次为1)、
>    MES心跳(位1)=恒0、READY(位2)=恒1、COMPLETE(位3)=恒0` —— 一眼看出是哪一环断的。
> 3. **位写降级口径修正**（新增 `IsBitAddressUnsupportedError` 纯函数）：先排除网络/连接/超时类关键词
>    （timeout/socket/pipe/连接/超时/拒绝/重置…），再匹配"地址格式/语法/不支持"类关键词；
>    **网络类错误一律抛异常走断线重连，不再降级**；重连成功后复位 `_bitWriteUnsupported`
>    （误降级可自愈），降级告警加了 `_bitWriteFallbackWarned` 去重（只提示一次）。
> 4. **新件开始醒目横幅**（用户要求）：`BeginPiece` 打
>    `**********************************（SN码）**************************************`
>    （`FormatNewPieceBanner` 纯函数；空 SN 显示 `（无 SN）`），长日志里一眼定位每件起点。
>
> ### 三、库升级 V2.11.3 → V2.11.5 + 混淆链适配
>
> - 子模块 `ThirdParty/kaleidoscope` 快进 3 个提交（`4c2ee30` → `78f5a35`）：V2.11.3 追记（中文文件名验签）、
>   V2.11.4（协议核心下沉 native + 令牌真消费 + 反调试加固 + `Tools/confuse-host.ps1` 第二层入口）、
>   V2.11.5（托管侧 `Kaleidoscope.Security.IntegrityGuard` 独立验签 + 全导出守卫内联 + `.text` 全段比对）。
> - **发布链六步 → 七步**（`IrisVision/build-obfuscated.ps1`）：
>   `[1/7]` Release 构建 → `[2/7]` Obfuscar 2.2.50 改名（暂存 `bin\Obfuscated-obf`）→
>   `[3/7]` 未混淆依赖补进**暂存目录**（ConfuserEx 从 InDir 解析引用，缺依赖会 Failed to resolve）→
>   `[4/7]` **ConfuserEx 1.6.0 第二层**（`confuse-host.ps1`：anti tamper 方法体加密 + constants +
>   ctrl flow + anti ildasm，**不改名**）→ `[5/7]` guard native + 签名 `integrity.dat`
>   （**VERSION 行 = exe FileVersion 主.次.构建**，库 V2.11.5 托管/native 双侧比对）→
>   `[6/7]` IL 探针（5308 方法）+ 冒烟 → `[7/7]` 打包前 `-Verify` 复核（带 `-PubKeyB64`/`-Version`）。
> - **完整性密钥分离**：新增仓库 `tools/IntegrityKey/`（`integrity-pubkey.txt` 入库、
>   `*.key` 私钥 `.gitignore` 排除）；发布脚本默认取 `tools/IntegrityKey/*.key`，
>   并在构建前**断言公钥与库 `IntegrityGuard.PubKeyB64` 同值**（不同值直接中止，避免签完才发现发布版
>   托管完整性校验必失败）。
> - 库工具 `Tools/ConfuserEx/`（库 gitignore 排除、不入库）由本机放置 ConfuserEx 1.6.0，
>   缺失时发布脚本在构建前中止并给出下载提示。
>
> ### 改动范围
>
> 1. `IrisVision/Services/S7RelayService.cs`：超时 30s、采样纪要、位写降级口径、重连复位降级标志、
>    新件横幅。
> 2. `IrisVision/Utils/S7SignalCodec.cs`：`BuildByteSampleSummary` / `DescribeSampleBit` 纯函数。
> 3. `IrisVision/build-obfuscated.ps1`：七步流程 + 暂存目录 + ConfuserEx + 独立密钥 + VERSION 行。
> 4. `.gitignore`：新增 `tools/IntegrityKey/*.key` 忽略规则。
> 5. `IrisVision/Properties/AssemblyInfo.cs`：`3.0.20.0 → 3.0.21.0`。
> 6. 回归用例（`.opencode/skills/irisvision-test/scripts/TestRunner.cs` ㉓-f 组）：新增源码锚点 +
>    纯函数断言（位写降级口径 4 条、新件横幅 4 条、采样纪要 5 条、超时阈值/采样清零/重连复位锚点）。
> 7. 文档同步：`README.md`、`docs/IrisVision.md`、`AGENTS.md`、`.opencode/skills/irisvision-test/SKILL.md`、
>    `docs/光阑视界内部手册.md`。
>
> ### 验证
>
> - 回归：`run-all.ps1 -Only TestS7Relay -SkipUi -SkipSmoke` **306 条 0 失败**；Debug 构建 0 error。
> - 发布链：`build-obfuscated.ps1 -VersionTag 3.0.21` 全流程 PASS——Obfuscar 5 模块 → ConfuserEx 5 模块
>   （exe 754,176 → 1,116,160 字节，方法体已加密）→ guard native sha256=`55E9809EF5D0…` →
>   `integrity.dat` sha256=`E8A7F6143FB4…`（13 个受保护文件 + `VERSION 3.0.21`）→
>   IL 探针 `BAD_METHODS=0 TOTAL_METHODS=5308`（3 条 `BadImageFormatException` 属 ConfuserEx 原生壳形态，
>   不计坏 IL）→ 冒烟存活 → zip `IrisVision_3.0.21_release.zip` **16 条目**
>   （含 `integrity.dat` / guard native / `hsl.dat`，不含 `Mapping.log`/`Confuser.log`/PDB/私钥）。
> - 混淆产物通讯：`run-e2e-obf.ps1 -S7` **46/46 PASS**（反射探针 + 扫码/上相机/下相机三通道 +
>    报表落库 + 归档 + S7 故障退避 + 优雅退出）。

## V3.0.20（2026-12-25）接入库 Release 加固链（ReleaseGuard native 反调试 + 签名 integrity.dat 完整性校验）

> **来源（2026-12-25 用户要求）**：把库内 `ThirdParty/kaleidoscope/Tools/harden-release.ps1`
> （含 guard native、反调试和 `integrity.dat` 签名链）接入 IrisVision 的混淆发布流程。
>
> ### 问题与修复
>
> 1. **发布包此前只有混淆、没有完整性自保护**
>    - `build-obfuscated.ps1` 只做到 5 模块混淆 + 补依赖 + 打包，原生授权核 `KxSecurityNative.dll`
>      是普通构建产物（无 guard）；受保护文件被替换/篡改时无任何校验。
>    - V3.0.20 起发布链扩为六步走，在补依赖后 `[4/6]` 调库 `harden-release.ps1`：
>      编译 `KX_RELEASE_GUARD` 版 `KxSecurityNative.dll`（反调试 + 启动自校验）、扫描 native 敏感明文
>      （16 项，全部编译期去明文）、生成并 ECDSA P-256 / SHA256 签名 `integrity.dat`、脚本内 `-Verify` 复核。
>    - 库目录没有 `Kaleidoscope.dll`（本宿主是分层引用），库脚本自动跳过"库混淆指纹断言"，不传
>      `-SkipLibraryCheck` 也能正常通过。
> 2. **私钥边界（绝不入库/进包）**
>    - 签发私钥 `LicenseSignKey.dat` 只在厂商电脑；脚本默认探测
>      `ThirdParty/kaleidoscope/Tools/LicenseIssuer/bin/Debug`（其次 `bin/Release`），也支持
>      `-KeyFile <路径>` 显式指定；找不到时在 `[1/6]` 构建之前就 `throw` 中止，旧包不受影响。
>    - 私钥只传路径给库脚本，绝不复制进 `bin\Obfuscated\` 或发布 zip。
> 3. **打包前复核 + 篡改可检测**
>    - `[6/6]` 打包前再调 `make-integrity.ps1 -Verify -TargetDir $OutDir -Header "RFIDPOSTPRO-INTEGRITY-V1"`
>      确认签名有效且受保护文件哈希一致，任一项不一致直接 `throw` 中止打包。
>    - 篡改/删除受保护文件或 `integrity.dat` 时，guard 版原生核启动自校验拒绝运行（`[integrity][FAIL]`）。
>
> ### 改动范围
>
> 1. `IrisVision/build-obfuscated.ps1`：改造为六步流程（构建 → 5 模块混淆 + 断言 → 补未混淆依赖 →
>    库加固 → IL 探针 + 6s 冒烟 → 复核 + 打包）：
>    - `[4/6]` 调 `powershell -NoProfile -ExecutionPolicy Bypass -File ThirdParty\kaleidoscope\Tools\harden-release.ps1`
>      并传 `-InDir`/`-OutDir`/`-Config`/`-KeyFile` 等（不传 `-SkipNative`/`-SkipLibraryCheck`/`-AllowRenamedPublicApi`）；
>    - **受保护清单 13 个**：`IrisVision.exe`、`Kaleidoscope.Core.dll`、`Kaleidoscope.Stores.dll`、
>      `Kaleidoscope.Security.dll`、`Kaleidoscope.Hsl.dll`、`Newtonsoft.Json.dll`、`NModbus.dll`、
>      `HslCommunication.dll`、`Kaleidoscope.UI.WinForms.dll`、`System.Data.SQLite.dll`、
>      `IrisVision.exe.config`、`hsl.dat`，加上库脚本自动补入的 `KxSecurityNative.dll`
>      （`x64/x86\SQLite.Interop.dll` 在子目录，不在平面清单内）；
>    - `$PackFiles` 新增 `integrity.dat`（固定清单 15 项 + 存在时的 `hsl.dat`，zip 共 16 条目），
>      仍不含 `Mapping.log`/PDB/私钥/运行时配置/授权状态/日志；
>    - 新增可选参数 `-KeyFile`；默认自动探测私钥；帮助注释同步六步说明；产物提示打印 V3.0.20 加固摘要。
> 2. 程序集版本 `3.0.19.0 → 3.0.20.0`；库子模块保持 **V2.11.3**（`4c2ee30`，本次不改库代码）。
> 3. 文档同步：`README.md`、`docs/IrisVision.md`、`AGENTS.md`、`.opencode/skills/irisvision-test/SKILL.md`、
>    `docs/光阑视界内部手册.md`。
>
> ### 验证
>
> - `& ".\IrisVision\build-obfuscated.ps1" -VersionTag 3.0.20` 全流程 PASS（退出码 0）：
>   - `[4/6]` 加固：guard 版 `KxSecurityNative.dll` 285,184 字节
>     （sha256=`A96038478E6ACC6C1DC008E2372A70D7C9982DC017A2D89EA8007E1C55636B43`）；
>     `integrity.dat` 1,240 字节（sha256=`B92520DB0C32D00D3823C24AE388D70D787DCB097DCFA45FF91D9D57B49D139B`，
>     13 个受保护文件，签名 + 全部条目哈希复核 PASS）；
>   - `[5/6]` IL 探针 `BAD_METHODS=0 TOTAL_METHODS=4997`（exe 4407 + Core 463 + Stores 80 + Security 28 + Hsl 19）
>     + 6s 启动冒烟存活；
>   - `[6/6]` 打包前 `-Verify` PASS；zip `bin\IrisVision_3.0.20_release.zip` 4,682,269 字节、
>     SHA256=`FD26804E0412D76C8A55F459CF7F89C81EEA8E9C4E16063DC21BB1409BFA637F`，16 条目、
>     无 `Mapping.log`/PDB/私钥；`bin\Obfuscated\IrisVision.exe` FileVersion=3.0.20.0。
> - 私钥缺失路径：`-KeyFile C:\__no_such_key__\LicenseSignKey.dat` 提前抛
>   `指定的签发私钥不存在：…`，zip 哈希与修改时间未变。
> - 篡改检测（副本目录实测）：改 `Kaleidoscope.Core.dll` 一字节 → `[integrity][FAIL] 文件哈希与清单不一致`
>   （退出码 1）；改 `integrity.dat` 一字节 → `[integrity][FAIL] SIG 不是合法 Base64`（退出码 1）；
>   删除受保护文件 → `[integrity][FAIL] 清单文件不存在：Newtonsoft.Json.dll`（退出码 1）；
>   原产物 `-Verify` 仍 PASS（13 个受保护文件哈希一致）。
> - `run-e2e-obf.ps1` 默认 **43/43 PASS**、`-S7` **46/46 PASS**（对最新 `bin\Obfuscated` 产物）。
> - 全量 `run-all.ps1` 通过（退出码 0，39.6s）：构建 + 1785 回归 + 795 UI 探针 + 两轮冒烟。

## V3.0.19（2026-12-25）混淆链换用库统一入口 obfuscate-host.ps1（Obfuscar 2.2.50）+ 5 模块同批混淆

> **来源（2026-12-25 用户要求）**：把混淆发布链从"仅主 exe、自备旧版混淆器"改造为复用库
> 统一入口 `ThirdParty/kaleidoscope/Tools/obfuscate-host.ps1`（内置 Obfuscar 2.2.50），
> 让主 exe 与分层库 dll 一并受保护，同时保留全部发布防线（IL 探针 / 冒烟 / zip / `-VersionTag` / e2e）。
>
> ### 问题与修复
>
> 1. **旧链只保护 IrisVision.exe，分层库 dll 仍是明文**
>    - 旧配置 `obfuscar.xml` 只有一个 `<Module>`（`IrisVision.exe`），发布包里
>      `Kaleidoscope.Core/Stores/Security/Hsl.dll` 原样未混淆，反编译即可看到库内业务与配置模型。
>    - 改走库脚本 `obfuscate-host.ps1` 后同批混淆 **5 个模块**：`Kaleidoscope.Core.dll`
>      （`SkipNamespace Kaleidoscope.Models*`）、`Stores.dll`、`Hsl.dll`、`Security.dll`、
>      `IrisVision.exe`（`SkipNamespace IrisVision.Models*` + `SkipType IrisVision.Controls.OkNgBadge`）。
>    - **明确不混**：`Kaleidoscope.UI.WinForms.dll`（宿主多处按控件类型名/命名空间过滤：
>      `UiRound` 圆角约定、`LoginForm` 找 `KxPillShell`、`AppTheme` 跳过库命名空间）、第三方 dll
>      （Newtonsoft.Json / NModbus / HslCommunication / System.Data.SQLite）与原生核
>      `KxSecurityNative.dll`——这些由脚本在断言通过后原样补拷。
> 2. **旧混淆器 2.2.010716 的 `HideStrings=true` 坏 IL，导致字符串一直明文**
>    - 旧版为规避 V2.18.10 事故（字符串加密向 8 个方法写坏 IL）不得不固定 `HideStrings=false`，
>      IP/相机指令等字符串可被 `strings` 直接搜出。
>    - 换 Obfuscar 2.2.50 后**恢复 `HideStrings=true`**：实测 5 个模块全量 JIT 共 **4997 个方法**
>      编译通过（`BAD_METHODS=0`），V2.18.10 事故只属旧版 2.2.010716。
> 3. **断言先于补拷（库脚本只扫输出目录顶层）**
>    - `obfuscate-host.ps1` 的断言只扫 `OutPath` 顶层 `.dll/.exe`（ASCII + UTF-16LE 三视图），
>      故流程必须是"先混淆到干净目录 → 断言 → 再补拷未混淆依赖/config"；
>    - `-VerifyPlaintextGone` 20 项敏感名（`KX_DEV_LICENSE`、`KxSecurityNative.dll`、`LicenseGate`、
>      `KxNative`、`HslAuthorization`、`ProductionCoordinator`、`S7RelayService`、`ReportService`、
>      `UserStore`、`ConfigStore`、`MainForm`、`IrisVision_SingleInstance`、`CameraDisplayControl`、
>      `PointWheelForm`、`LoginForm`、`KxSqliteStore`、`LogHelper`、`S7SignalCodec`、
>      `KeyenceIV4Camera`、`DeviceDescriptor`）必须消失；`-RequireAscii` 保留 `IrisVision.Models`、
>      `Kaleidoscope.Models` 两个 JSON 契约命名空间。不传 `-ForbidAscii`（P/Invoke 导入名与程序集名
>      属运行时必需，会误报）。
> 4. **Mapping 口径与工具归属**
>    - Obfuscar 2.2.50 不再生成独立 `Mapping.txt`，重命名对照表写在日志开头 →
>      传 `-LogFile $OutDir\Mapping.log`，只留在 `bin\Obfuscated\` 内部排查、**不进发布包**。
>    - 删除旧自带工具 `IrisVision/tools/Obfuscar/Obfuscar.Console.exe`；库版 Obfuscar 2.2.50
>      位于 `ThirdParty/kaleidoscope/Tools/obfuscar/2.2.50`（库 gitignore 排除、不入库；
>      离线机器需预置，否则 `obfuscate-host.ps1` 会尝试联网下载）。
>
> ### 改动范围
>
> 1. `IrisVision/obfuscar.xml`：改为库模板（4 占位符 `%IN_PATH%`/`%OUT_PATH%`/`%LOG_FILE%`/
>    `%FRAMEWORK_PATH%` + 5 个 `<Module>` + 两处 SkipNamespace + SkipType + `HideStrings=true`），
>    文件头详注"不能混淆的范围"。
> 2. `IrisVision/build-obfuscated.ps1`：Release 构建 → 调库 `obfuscate-host.ps1` → 校验 5 个混淆产物
>    存在（不再从 Release 拷同名 dll 覆盖）→ 补拷 UI 控件库/第三方 dll/原生核/interop/config/hsl.dat
>    → IL 探针 + 6s 冒烟 → 清运行时 `Logs/Config/MainSetting` → zip 固定清单 15 项（含可选 hsl.dat，
>    不含映射文件）；保留 `-VersionTag`。
> 3. `IrisVision/tools/Check-ObfuscatedIl.ps1`：扩为对 5 个混淆目标逐程序集全量
>    `RuntimeHelpers.PrepareMethod`（`AssemblyResolve` 从输出目录解析依赖），
>    `BAD_METHODS=0 TOTAL_METHODS=4997` 才放行。
> 4. 删除 `IrisVision/tools/Obfuscar/Obfuscar.Console.exe`。
> 5. 程序集版本 `3.0.18.0 → 3.0.19.0`；`ThirdParty/kaleidoscope` 子模块同步升级 **V2.11.2 → V2.11.3**
>    （库 V2.11.3 新增宿主混淆模板 `Tools/obfuscate-host.template.xml`、`obfuscate-host.ps1` 可选
>    `-ProjectDir <宿主工程目录>` 约定模式〔自动取 `<目录>\obfuscar.xml` / `bin\Release` / `bin\Obfuscated`，
>    显式参数优先〕及 README/使用说明「宿主接入混淆发布链」文档；本工程 `obfuscar.xml` 即照库模板改写，
>    发布链仍显式传三参 + `-LogFile`）。文档同步：`README.md`、`docs/IrisVision.md`、`AGENTS.md`、
>    `docs/光阑视界内部手册.md`、`.opencode/skills/irisvision-test/SKILL.md`。
>
> ### 验证
>
> - Debug 构建 0 error；
> - `& ".\IrisVision\build-obfuscated.ps1" -VersionTag 3.0.19` 全流程 PASS：库断言 PASS、
>   IL 探针 `BAD_METHODS=0 TOTAL_METHODS=4997`（exe 4407 + Core 463 + Stores 80 + Security 28 + Hsl 19）、
>   启动冒烟存活、产物 `bin\Obfuscated\`（5 混淆产物 + 依赖 + `Mapping.log`）、
>   上传包 `bin\IrisVision_3.0.19_release.zip`（15 项、无 Mapping）；
> - `run-e2e-obf.ps1 -S7` 退出码 0、**46/46 PASS**（含第 0 步 `PointTableProbe` `PROBE-PASS`）。

## V3.0.18（2026-12-25）NG 早发后【结算本件】提示准确化 + 跳过(3)日志/状态对齐 + 清零登记与件轨迹账本加锁

> **来源（2026-12-25 只读检查）**：V3.0.17 交付后复查发现三个低风险问题，按用户要求全修
> （问题一仅改提示文案，不恢复旧业务逻辑）。
>
> ### 问题与修复
>
> 1. **NG 提前结算后操作员点【结算本件】提示笼统（只改文案，不改业务）**
>    - 现象：V3.0.17 NG 早发已把本件定稿（`_resultReady=true`），操作员再点【结算本件】时
>      `ForceSettleCurrentPiece` 返回 false，界面提示"没有可结算的数据（本件还没检测到任何点位，
>      或已经结算过）"——操作员会误以为按钮失灵或数据丢失。
>    - 修复：`S7RelayService` 新增受 `_stateLock` 保护的 `_ngEarlySettled` 标志与只读属性
>      `IsNgEarlySettled`（只有 `SetResultCore` 的 `ngEarly` 分支置 true；`complete` 分支优先不置；
>      `BeginPiece` 开始下一批/同 SN 重做时复位；未启用/已释放/未开批次恒 false）。
>      `MainForm.SettleCurrentPiece` 失败分支先判 `IsNgEarlySettled` → 提示
>      "本件已因 NG 提前结算。"（否则走原文案）。
>    - **不做什么**：`ForceSettleCurrentPiece` 返回契约不变（仍返回 false）；失败分支**不登记**
>      清 40004（不恢复"NG 早发后再手动结算触发清 40004"的旧逻辑，下一件 `BeginScanChannel` 兜底清 0）。
> 2. **跳过(3) 分支的日志文案与状态顺序错位 + 件轨迹汇总 anyNg 失真（仅日志/可读性）**
>    - `BeginCameraChannel`：受理日志原文案"清上一拍残留，本拍结果待相机判定后写入"在 skip 分支
>      与紧接着的"上报结果(3)"自相矛盾，现按分支区分（skip："随后当拍写入跳过(3)"）；skip 分支
>      删除背靠背的 `SetState("已禁用，跳过拍照")`（后一条状态立刻覆盖它，现场从未看到），
>      只保留与真实时序一致的"已上报结果(3)，等待 PLC 复位请求"；兜底日志改为
>      "受理当拍已上报结果(3)到 D…"（不再是"step1 兜底补写"）。
>    - `LogPieceProgress`：旧汇总 `anyNg` 是结束前遍历 `_pieceStationResults` 取 `v != 1`——
>      字典按 key 覆盖，同一拍先 NG(2) 后被重发/补记成 OK(1) 时会把"曾经出现过的 NG"抹掉，
>      汇总误报 `整件判定=OK(1)`（与整件判定"任一 NG 即 NG、NG 优先不可回退"矛盾）。
>      现改为受 `_pieceLogLock` 保护的单调账本 `_pieceAnyNg`（记账时 `code != 1` 置 true、不回退，
>      `BeginScanChannel` 锁内复位），汇总直接取锁内快照。方法体仍绝不写任何 PLC（红线不变）。
> 3. **"清零登记"极窄竞态（加锁原子登记/消费）**
>    - 旧写法：生产方先写 `_scanResultClearPieceSeq`/`_scanResultClearCause`、再置 volatile
>      `_scanResultClearPending=true`，消费方读到 pending 后才取 seq/cause——两者之间若另一线程
>      （下一拍整件完成 / UI 手动结算）又登记了一组，消费方会读到"半新半旧"组合（新件号+旧归因等）。
>    - 修复：新增 `_scanResultClearLock`（纯内存、微秒级，PLC 写入仍在锁外的轮询线程）。
>      生产方（`DoCameraShot` finally / `RequestScanResultClearAfterManualSettle`）整组进锁写入；
>      消费方 `FlushScanResultClearAfterPiece` 锁内一次判 pending 并取齐 seq/cause/清 pending；
>      `BeginScanChannel` 作废旧登记也进同一把锁。件号守卫 `if (seq != _pieceSeq) return;` 与
>      锁外 `_plc` 判空、写 0 顺序均不变。
>
> ### 改动范围
>
> 1. `IrisVision/Services/S7RelayService.cs`：`_ngEarlySettled` 字段 + `IsNgEarlySettled` 属性；
>    `SetResultCore` ngEarly 分支置位；`BeginPiece` 复位。
> 2. `IrisVision/Views/MainForm.cs`：`SettleCurrentPiece` 失败分支按 `IsNgEarlySettled` 提示。
> 3. `IrisVision/Services/ProductionCoordinator.cs`：`_scanResultClearLock` 三处生产/消费/作废入锁；
>    `_pieceAnyNg` 单调账本；`BeginCameraChannel` skip 分支文案/状态修正。
> 4. **回归锁**：`TestRunner.cs` 新增 ㉓-e 组（`IsNgEarlySettled` 行为 + 源码锚点）、
>    件轨迹组（同 key 先 NG 后 OK 仍汇总 NG(2) + 账本源码锚点）、㊳ 组（`_scanResultClearLock`
>    字段/三处入锁源码锚点 + MainForm 失败分支提示锚点）、㊵ 组（skip 文案/状态/兜底日志锚点）。
> 5. 程序集版本 `3.0.17.0 → 3.0.18.0`；文档同步：`README.md`、`docs/IrisVision.md`、`AGENTS.md`。
>
> ### 验证
>
> - Debug 构建 0 error；`run-all.ps1` 全量通过（构建 + **1785** 条回归 + 795 条 UI + 两轮冒烟，39.6s；
>   回归 1785 PASS / 0 FAIL）。
> - 按需：`-Module plc` 705 PASS（含 ㉓ / ㉓-e / ㊳ / ㊵ 组）。

## V3.0.17（2026-12-24）缩短 MES 上传等待：NG 早发 + 结算/清零立刻唤醒写线程 + 跳过点位当拍写 3

> **来源（现场反馈）**："MES 数据上传有点慢，要等 2 分钟"（现场日志 `Desktop\log\运行日志_20261224.log`，
> 21:50~22:00，Z121-A 共 3 件）。
>
> **现场日志分析（先定位，再动手）**：
> - **上传段本身不慢**：整件 16/16 到齐 → 写 DB1/READY → MES 回 COMPLETE 实测仅 **1.5~2.5 秒**——
>   #1 21:53:06.964 结算 → 21:53:07.155 写 DB1 并置 READY → 21:53:09.217 MES COMPLETE；
>   #2 21:55:08.395 → 21:55:10.860；#3 21:56:22.282 → 21:56:23.750。S7 中转段没有 2 分钟。
> - **单件检测 ~55 秒**（#1 54.7s、#2 54.6s、#3 56.2s）：16 个应检点位 + 5 个禁用/未配点位
>   （12/14/15/16/17，PLC 仍在逐个请求、上位机回 3 跳过），PLC 请求间隔 ~2.6s/次 占大头
>   （上位机拍照 0.5~1s/点位）。
> - **相邻两条 MES 记录间隔 ~2 分钟**（#1 21:53:09 → #2 21:55:10 = 121.6s）：#1 整件完成后 PLC
>   隔 65 秒才发下一件 40001=1（日志里 `空闲等待 60s … PLC 未发扫码/拍照请求`）。属 PLC/产线节拍。
>
> **结论**：2 分钟 = **整件检测 55s + PLC 件间隔**（或客户 MES 自身刷新周期），不是上位机上传慢。
> **但上位机侧确有可压缩的等待**，本次改三处：
>
> 1. **`Services/S7RelayService.cs` — NG 早发（最关键，NG 件从 ~55s → ~2s 到 MES）**
>    - 旧逻辑：Aggregate 只在"应检点位集合全部到齐"才结算（`IsPieceComplete`）→ 首个点位就 NG 的件
>      也要等 16 个点位全部拍完（#1/#2 实测 54.6~54.7s 才写 DB1 给 MES）。
>    - 新逻辑（V3.0.17）：整件判定是"任一 NG 即 NG（NG 优先、不可回退）"——一旦本批已出现 NG
>      （含 `SetStationFailed` 失败点位按 NG 计入），整件结论已确定是 NG(2)，**立即结算入队发 MES**，
>      不再等剩余点位（`SetResultCore` 新增 `ngEarly = _aggNg && !_resultReady && _expectedStations.Count > 0` 分支）。
>    - **红线不动**：OK 件仍必须等应检集合全部到齐才结算（缺点位时不能把未检出的 NG 误判成 OK，
>      V2.18.5 红线）；应检清单为空/未知不走早发；已结算后晚到点位一律忽略不改写结论；协议/寄存器不变。
>    - 日志：`S7 中转：本件出现 NG → 整件判定已确定为 NG(2)（NG 优先不可回退），立即结算入队发 MES、
>      不再等剩余点位（已收 x/y，缺点位：…）`；已结算后晚到点位的忽略日志注明「V3.0.17：NG 已提前结算」。
> 2. **`Services/S7RelayService.cs` — 结算/入队后立刻唤醒写线程（压掉 0~200ms 整拍等待）**
>    - 新增 `WakeWriteNow()`：`Timer.Change(1, period)` 把后台写线程下一拍提前到 1ms 后
>      （之后仍按 `writeIntervalMs` 周期跑，心跳/握手节奏不变；`_writing` 重入令牌 & null/Disposed 防护）。
>    - 调用点：`SetResultCore`（Aggregate 收齐 / NG 早发 / 从未 BeginPiece 兜底 / PerStation 入队后）、
>      `BeginPiece`（上一批结算入队 / 新件清零标志置位后）、`ForceSettleCurrentPiece`（手动结算入队后）。
>    - 现场日志实测"整件完成→写 DB1/READY"原延迟 34~191ms（等 200ms 定时器整拍）→ 唤醒后 ~1ms 起。
> 3. **`Services/ProductionCoordinator.cs` — 禁用/跳过点位(3) 受理当拍写结果**
>    - `BeginCameraChannel` 的 `skip` 分支：原来设 `ChanResult=3, _chStep=1`，要等下一个 100ms
>      轮询拍才由 `StepCameraChannel` 步骤1 写 3；现在**受理当拍直接 `WriteCameraResult(cfg, 3)`**
>      并进 `_chStep=2` 等复位（与拍照点位"判定即写"同一原则），每个禁用点位省 ~100ms
>      （Z121-A 每件 12/14/15/16/17 五个禁用点合计 ~0.5s/件）。
>
> **顺带发现（需现场/PLC 侧确认，未改代码）**：
> - Z121-A 已从 V3.0.0 默认点位表移除 12/14/15/16/17，但 PLC 仍在逐点请求它们（回 3 后推进）——
>   这些请求占用单件 ~12~14 秒；若 PLC 程序按新型号点位表去掉这 5 个请求，单件节拍可再缩 ~13s。
> - 现场 MES 若对 DB1 的刷新/入库是 60 秒周期（文档 8.2.3：MES 连接验证周期 60s），最坏要等 1~2 个
>   周期才在自家界面显示——日志里 MES 回 COMPLETE 仅 1.5~2.5s，说明 DB1 已被及时读走，后续显示
>   延迟在 MES 侧，上位机无法再快。
> - 现场日志 #2/#3 连续两件 SN 相同（`0789012612233057J`，先 NG 后 OK）——扫码枪读到旧码/未换码，
>   与上传速度无关，但 MES 侧同 SN 两条记录值得留意。
>
> ### 改动范围
>
> 1. `IrisVision/Services/S7RelayService.cs`：`SetResultCore` 加 `enqueued`/`ngEarly`（NG 早发）、
>    `BeginPiece`/`ForceSettleCurrentPiece` 唤醒、新增 `WakeWriteNow()`；注释同步（类头流程图 /
>    `SetResultCore` / `IsPieceComplete` / `TrySettleAggregateByTimeout`）。
> 2. `IrisVision/Services/ProductionCoordinator.cs`：`BeginCameraChannel` skip(3) 当拍写。
> 3. **回归锁**：`TestRunner.cs` ㉓ 组 Aggregate 断言重排（全 OK 走收齐 + 新增 NG 早发断言 6 条）、
>    新增 ㉓-d 组（行为 5 条：注入 5000ms 周期定时器验证新件清零/收齐/NG早发唤醒 + 未结算不唤醒；
>    源码锚点 5 条：`WakeWriteNow`/`Timer.Change(1, period)`/调用点/`ngEarly` 判据）、
>    ㊵ 组 skip(3) 断言同步（`_chStep=2` / 结果寄存器当拍=3）+ 源码锚点 1 条。
> 4. 程序集版本 `3.0.16.0 → 3.0.17.0`；文档同步：`AGENTS.md`（S7 红线 V3.0.17 段）、
>    `docs/IrisVision.md`（§1 结果发送粒度 / §5.5 Aggregate 判据段 / 第八部分 V3.0.17）、
>    `README.md`（版本徽章 / S7 亮点）、`.opencode/skills/irisvision-test/SKILL.md`。
>
> ### 为什么这么改
>
> - 只"查日志说没问题"不解决现场体感——把上位机能压缩的等待全部压掉：NG 件不必等剩余点位
>   （结论已不可变）、到齐即写 DB1（不等 200ms 定时器）、跳过点位当拍回 3。
> - 不碰任何协议/寄存器/握手时序，不影响 PLC 节拍；OK 件、超长兜底、手动结算、同 SN 重做等既有语义不变。
>
> ### 验证
>
> - Debug 构建 0 error；`run-all.ps1` 全量通过（构建 + **1753** 条回归 + 795 条 UI + 两轮冒烟，39.5s；
>   回归 1753 PASS / 0 FAIL）。按需：`-Module plc` 673 PASS（含 ㉓ 组 / ㉓-d 组 / ㊵ 组）、
>   `-Module camera` 132 PASS。

## V3.0.16（2026-12-24）一轮做完（整件检测完成）或手动【结算本件】时清零扫码结果 40004，防 PLC 把上一件残留误当本件结果（漏触发）

> **来源（2026-12-24 现场日志 + PLC 反馈）**：PLC 明确"**做完一轮需要把扫码结果清零**，不然会导致
> 扫码触发的时序和下相机点位触发的时序出现问题（漏触发）"。
> **现场日志证据（件 #5 开始前后）**：
> ```
> 21:02:39.171 PLC 主站写入 D1（协议 40001）：0 → 1（扫码请求）
> 21:02:39.191 扫码结果写入审计：D4（协议 40004）写前=1 → 写入=0 → 立即回读=0（原因=新件开始（上一件曾写 1））
> 21:02:39.192 扫码枪(TCP)触发指令已发送：LON
> 21:02:39.271 PLC 主站写入 D1（协议 40001）：1 → 0（扫码请求）   ← 结果还没写出来（39.299 才写 1）
> 21:02:39.299 扫码结果写入审计：D4（协议 40004）写前=0 → 写入=1
> 21:02:41.970 PLC 主站写入 D3（协议 40003）：0 → 2（相机[下相机] 拍照请求） ← 下相机点位1 漏掉
> ```
> **根因**：V3.0.9 把 40004 清零点放在「下一件 BeginScanChannel 受理 40001=1 时」。但 PLC 写
> 40001=1 的瞬间到上位机轮询读到（≤PollMs=100ms）再清 0 之间，40004 仍挂着上一件的 1——PLC 在
> 这 0~100ms 窗口里读到旧 1 就误判"扫码已完成"、提前复位 40001 并推进状态机 → 扫码触发与下相机
> 点位触发时序错位（本案下相机点位1 被漏掉）。日志里 PLC 在 39.271（结果写入前 28ms）就复位
> 40001 即是该误判的直接证据。

### 改动范围

1. **`Services/ProductionCoordinator.cs` — 整件检测完成（所有应检点位全部有结果 = 一轮做完）时清零 40004**
   - `LogPieceProgress` 由 `void` 改 `bool`：返回 true = **本次调用恰好凑满整件（首次）**；
     "是否完成/是否已打汇总/整件判定" 全部收进 `_pieceLogLock` 锁内一次判定置位（两相机并发
     Task 同时收尾时也只有一个调用方能拿到 true；旧写法在锁外判 `_pieceSummaryLogged` 有竞争）。
     方法体内**仍不写任何 PLC**（纯观测红线，㊲ 组切片断言守住）。
   - `DoCameraShot` finally：`LogPieceProgress(...)` 返回 true 时登记 `_scanResultClearPieceSeq =
     pieceSeqAtStart; _scanResultClearCause = "整件检测完成"; _scanResultClearPending = true;`
     （先记件号/归因再置 volatile 标志）。
   - 新增 `FlushScanResultClearAfterPiece()`（轮询线程调用）：消费待清标志 → 件号不符（已进入
     下一件，BeginScanChannel 已清 0/可能写了新结果）只丢弃标志绝不覆盖新件 → 件号相符才
     `SetNextScanResultReason("整件检测完成清零…")` + `_plc.WriteScanResult(0)` +
     `_scanResultWritten = 0` + `_scanResultWriteUtc = default`，并打件轨迹日志
     `【件轨迹】#N 整件检测完成 → 扫码结果 40004 已清零 0（清掉本件留下的 1）…`。
     **为什么放轮询线程**：40004 的所有写入收口在同一条轮询线程（与 BeginScanChannel /
     StepScanChannel 串行），不引入拍照 Task 与轮询线程抢写 40004 的竞态。
   - `PollNewRequest()` 在磨合期判定之后、认领任何新请求之前调用 `FlushScanResultClearAfterPiece()`
     （先清上一轮残留，再让 PLC 下一轮的 40001=1 进来）。
   - **不变的红线**：`StepScanChannel` 释放分支仍**绝不清 0**（V3.0.9 现场事故：PLC 先复位 40001
     再读 40004，清 0 会抢掉结果）；`BeginScanChannel` 仍**无条件**字面 `_plc.WriteScanResult(0);`
     兜底（上件未完成整件就换新件 / 协调器重建后从站挂旧值），并清掉上一件遗留的待清登记；
     释放日志文案改为 `…扫码结果保留 N 供 PLC 随时读取（整件检测完成时清零 0；下一件受理时也会兜底清 0）`。
   - 为什么整件完成时清 0 安全：此时所有点位早已拍完，PLC 必然已读走并消费了本件的扫码结果
     （不像通道释放时可能还在"复位请求→读结果"之间）。
   - **手动【结算本件】也清 0（整件未凑满就收尾的场合）**：`MainForm.SettleCurrentPiece` 在
     `_s7Relay.ForceSettleCurrentPiece(...)` 返回 settled=true 之后调新增的
     `ProductionCoordinator.RequestScanResultClearAfterManualSettle()`（public，UI 线程登记
     `_scanResultClearPieceSeq = Volatile.Read(ref _pieceSeq)` + `_scanResultClearCause = "手动结算"` +
     pending=true）→ 轮询线程走同一条 `FlushScanResultClearAfterPiece` 清 0（审计原因
     「手动结算清零（清掉本轮残留 N）」、件轨迹日志「手动结算 → 扫码结果 40004 已清零 0」；
     同样带件号守卫，处理前已进入下一件则只丢弃标志、不覆盖新件结果）。为什么不补这刀不够：
     整件检测完成的自动清 0 只在"所有应检点位全部有结果"时发生；现场测试只拍几个点位、PLC 漏发
     某点位、相机故障提前收工等靠【结算本件】收尾的场景整件永远不会凑满，40004 残留 1 的窗口
     就还在（手动结算 = 本轮定稿/结束，后续点位不再计入）。
2. **回归锁**
   - `TestRunner.cs` ㊲ 组：`LogPieceProgress` 返回 false（1/2 拍、跳过(3)、同拍重发）/ true（凑满应检集合）
     4 条返回值断言；两处 `private void LogPieceProgress` 源码切片改 `private bool LogPieceProgress`。
   - ㊳ 组新增 ②-b 行为块 + 源码锚点（共 +33 条 → 50 条）：未完成整件不清 0 / 凑满返回 true 且
     LogPieceProgress 自身不写 40004 / Flush 清 0 + `_scanResultWritten=0` + 写时刻重置 + 审计原因 +
     件轨迹日志 / 幂等 / 件号守卫（新件结果 1 不被覆盖）/ BeginScanChannel 清遗留登记 / 源码：
     Flush 可切出且含写 0+件号守卫、PollNewRequest 调 Flush、DoCameraShot finally 登记件号+归因+标志；
     **手动结算清零行为 9 条**（`RequestScanResultClearAfterManualSettle` 登记件号/标志 → Flush 清 0 +
     状态归 0 + 审计原因「手动结算清零（清掉本轮残留 1）」+ 日志「手动结算 → 扫码结果 40004 已清零 0」/
     件号前进不覆盖新件结果）+ 源码锚点 2 条（Coordinator 有 public
     `RequestScanResultClearAfterManualSettle` / `MainForm.SettleCurrentPiece` 结算成功后调它）。
   - ㊴ 组：释放日志文案断言同步为 V3.0.16 文案。
3. 程序集版本 `3.0.15.0 → 3.0.16.0`；文档同步：`AGENTS.md`（PLC 握手协议红线 V3.0.16 段 / 测试数
   1700 → 1737）、`docs/IrisVision.md`（§5.5 表 + §5.3 时序图说明 + §1 结算本件 + 第八部分 V3.0.16）、
   `README.md`（版本徽章 / 业务流图 / 亮点段）、`.opencode/skills/irisvision-test/SKILL.md`（e2e 口径注）。

### 验证

- Debug 构建 0 error；`run-all.ps1` 全量通过（构建 + 1737 条回归 + 795 条 UI + 两轮冒烟，38.4s；回归 1737 PASS / 0 FAIL）。
- `build-obfuscated.ps1 -VersionTag 3.0.16` 出包（IL 探针 `BAD_METHODS=0`，zip 含 `KxSecurityNative.dll`）；
  `run-e2e-obf.ps1` 对混淆产物 **43/43** 通过：e2e 把 U171-A 缩成 2 个应检点位（两台相机各 1 拍），
  第一件拍完 2 拍即整件检测完成 → 新增/更新断言验证 40004 清 0（`wait_until(40004==0)`、第二件开始前
  为干净 0、日志「整件检测完成 → 扫码结果 40004 已清零 0」、审计原因「整件检测完成清零（一轮做完清 0，清掉上一轮残留 1）」
  且不再出现"上一件曾写 1"兜底分支）；`e2e-mock.py --keep` 顺带把被测 `Logs/Config` 拷到工作目录便于事后排查。

## V3.0.15（2026-12-24）修复授权窗"无法加载 KxSecurityNative.dll"：宿主显式锁定 64 位进程（Prefer32Bit=false）

> **现象（2026-12-24 截图）**：【设置】→【软件授权】激活状态显示"无法读取本机设备指纹"，
> 设备ID/设备码为空，红字"无法加载授权组件 KxSecurityNative.dll（…\bin\Debug\KxSecurityNative.dll）"；
> 日志：`[授权] 初始化：产品=未知产品`、`状态变更：激活状态: 未激活（无法加载授权组件 …）`。
> **根因**：`IrisVision.csproj` 只写了 `<PlatformTarget>AnyCPU</PlatformTarget>`、未显式设
> `<Prefer32Bit>`，MSBuild 对 AnyCPU Exe 默认生成 `32BITPREFERRED`（32 位进程）；而库 V2.10.10+
> 的原生授权核 `KxSecurityNative.dll` 只有 x64 → `LoadLibraryEx` 在 32 位进程加载 x64 DLL 失败。
> V3.0.14 的面测漏网：TestRunner 是 csc 直编（默认 64 位）且原生断言通过，冒烟只查了其他日志关键字。

### 改动范围

1. **`IrisVision/IrisVision.csproj`**：全局 PropertyGroup 显式 `<Prefer32Bit>false</Prefer32Bit>`
   （AnyCPU 在 64 位 Windows 以 64 位运行，Debug/Release 同生效）。构建后 `IrisVision.exe` 的
   CLI COR 标志 `0x00020003`（ILONLY|32BITREQUIRED|32BITPREFERRED）→ `0x00000001`（ILONLY）。
   文件内已写明红线：原生授权核只提供 x64，禁止改回 true。
2. **回归锁（防再犯）**：
   - TestRunner ㉑ 组新增 3 条：宿主 exe 可读且为 IL 程序集、COR 标志无 `32BITPREFERRED`/`32BITREQUIRED`、
     测试进程为 64 位（`Environment.Is64BitProcess`）；新增 `ReadCliCorFlags` 解析 PE CLI Header。
   - `smoke.ps1` 新增"授权核真实加载"检查：启动前记当日日志行数，启动后只取本次启动新增日志——
     不得含"无法加载授权组件"，且必须含 `[授权] 初始化：产品=IrisVision`（防 32 位 exe / 漏拷 DLL 再犯）。
3. 版本 `3.0.14.0 → 3.0.15.0`；文档同步（AGENTS 64 位红线 / docs 第八部分 / README）。
   **⚠️ V3.0.14 的 release zip 因该缺陷作废，请以 V3.0.15 包为准。**

### 验证

- 构建后 COR flags `0x00000001`；启动 Debug 版日志：`[授权] 初始化：产品=IrisVision` →
  `开发构建自动授权生效（Debug）` → `状态变更：激活状态: 剩余使用天数 / 90`（授权窗设备ID/设备码正常）。
- `run-all.ps1` 全量：1700 回归 + 795 UI + 两轮冒烟（2495 PASS / 0 FAIL）。
- `build-obfuscated.ps1 -VersionTag 3.0.15` 出包（Release 构建 → 混淆 → IL 探针 `BAD_METHODS=0` →
  冒烟 → zip 含 `KxSecurityNative.dll`）；复核混淆产物 `IrisVision.exe` COR flags 仍无 32 位优先；
  `run-e2e-obf.ps1` 对混淆产物 40/40。

## V3.0.14（2026-12-24）升级 kaleidoscope 子模块到 V2.11.2 并适配原生授权核（KxSecurityNative.dll）

> **来源**：同步拉取 `ThirdParty/kaleidoscope` 子模块最新代码（V1.14.5 → V2.11.2，2026-12-24）。
> 其中 **V2.10.10 授权核下沉原生 DLL** 是破坏性升级：`LicenseGate` 改为 `KxSecurityNative.dll`
> 的 P/Invoke 薄封装（`KxNative.cs` 按 .def 序号 1..15 加载，只从进程 BaseDirectory 按绝对路径加载）；
> `LicenseCodec` 只保留产品常量 + 前缀/显示名/设备码拼装转发 native，Base32/payload/验签与
> `LicenseIssuerCore` 移出 `Kaleidoscope.Security.dll`（仅签发工具与测试源码链接 `LicenseCodec.Full.cs`）。
> 其余版本（V2.10.11 产品表加 AgingTestSystem、V2.10.12 完整库 Release 自动混淆、V2.11.0~2.11.2
> 库内加固工具链、V2.10.4~2.10.9 WPF 控件/窗口圆角）不影响本宿主 WinForms 业务代码。

### 改动范围

1. **`IrisVision/IrisVision.csproj` — 构建期自动产出并部署授权原生核**
   - 新增 `BuildKxSecurityNative`（`BeforeTargets="BeforeBuild"`）：调用库
     `Tools/build-native.ps1 -Configuration $(Configuration)` 产出对应配置的 x64
     `KxSecurityNative.dll`（plain；首次需 VS“C++ 的桌面开发”工作负载；产物已 gitignore）。
   - 新增 `CopyKxSecurityNative`（`AfterTargets="Build"`）：拷到 `$(TargetDir)`（`bin\Debug`/`bin\Release`）。
   - **红线**：`KxNative` 只在 exe 同目录按绝对路径加载，缺失时所有授权判定按未激活从严锁定
     （`LicenseGate.Refresh` 在 `EnsureNative()` 处早退，Debug 开发兜底也不会生效）。
2. **`IrisVision/build-obfuscated.ps1` — 发布链随包携带原生核**
   - 第 3 步从 `bin\Release` 拷贝 `KxSecurityNative.dll` 进 `bin\Obfuscated`（缺则抛错中止发布）。
   - 第 5 步打包清单加入 `KxSecurityNative.dll`（zip 内与 `IrisVision.exe` 同级）。
3. **测试适配（库移除托管全量 API + 新增原生契约）**
   - `tests.ps1`：编译 TestRunner 前先用 Roslyn csc 把库 `LicenseCodec.Full.cs` +
     `LicenseIssuerCore.cs` 现编成临时 `bin\Debug\cc_test_kxfull.dll`（`/r:KxFull=...` 别名引用，
     跑完与 runner 一起删除）。
   - `TestRunner.cs`：`extern alias KxFull;`（`FullCodec`/`FullIssuer` 别名）；㉑ 组把已移出主库的
     `TryParseDeviceCode`/`DeviceChecksum`/`Base32*`/`EncodeActivationCode`/`TryDecodeActivationCode`/
     `VerifyActivation`/`BuildPayload`/`TryParsePayload`/`DateToDays`/`DaysToDate`/`TypePermanent`/`TypeTrial`
     改走 Full 实现，`LicenseGate` 与精简版 `LicenseCodec`（native 转发）仍走 `Kaleidoscope.Security.dll`。
   - ㉑ 组新增 8 条断言：`AgingTestSystem` 产品表 3 条（0x4154 / AGING / 展示名）、原生设备码与托管
     全量实现逐字一致、`KxSecurityNative.dll` 位于进程目录、原生授权核已加载且指纹可采集（8 位 hex）、
     原生指纹→设备码链路（IRIS- 四段）、未激活时 `CheckFeature(1)` 拒绝。
   - UiProbe ⑤ 组授权探针（`LicenseGate.StateIniPathOverride` 隔离 + ActivationForm）在原生核下
     原样通过，无需改动。
4. **文档同步**：`AGENTS.md`（子模块版本 V2.11.2 + 授权铁律补原生核部署/算法双份同源/测试编译口径
   + 测试数 1697）、`docs/IrisVision.md`（授权部分与第八部分）、`README.md`（版本徽章 / tests 徽章 /
   发布包内容）、程序集版本 `3.0.13.0 → 3.0.14.0`。

### 为什么这么做 / 优化点

- 升级库版本后**不做原生核适配就等于整机授权判定失效**（连 Debug 开发兜底也会因 native 加载失败早退）；
  构建期自动编译 + 拷贝、发布链强制校验随包，避免换机/新环境漏 DLL。
- 授权原生核行为对宿主透明：门禁语义不变（无启动闸/不拦生产/只置灰系统配置菜单），主程序入口
  `LicenseRuntime` 无需修改；`LicenseRuntime`/主窗体/激活窗调用点零改动。
- 库新增的 `LicenseGate.CheckFeature(int)` 多点特性校验本宿主暂未接入（继续使用 `IsProductionAllowed`）；
  库内 `Tools/harden-release.ps1`（guard native + 反调试 + `integrity.dat` 签名链）为可选加固，需厂商私钥，
  本版本未接入；完整库的 Release 自动混淆（V2.10.12）不适用于本宿主分层引用路径，发布链保持既有
  `obfuscar.xml` 仅混淆 `IrisVision.exe`。

### 验证

- Debug 构建 0 error，`bin\Debug\KxSecurityNative.dll` 已就位；`run-all.ps1` 全量通过
  （构建 + 1697 条用例 + 795 条 UI + 两轮冒烟，39.3s；㉑ 授权组 93 条全 PASS）。
- `IrisVision/build-obfuscated.ps1` 全流程通过（Release 构建 → Obfuscar → 补依赖含
  `KxSecurityNative.dll` → IL 探针 BAD_METHODS=0 → 冒烟 → zip），zip 内含 `KxSecurityNative.dll`；
  `run-e2e-obf.ps1` 对混淆产物 40/40 通过。

## V3.0.13（2026-12-24）PLC 主站写入追踪日志（补上"PLC 到底有没有写请求"的最后一层盲区）

> **来源**：复盘 V3.0.12 现场日志（`Desktop\log\运行日志_20261224.log`）时发现——现有件轨迹/读失败
> 日志能证明"上位机每 100ms 轮询时请求是 0、轮询正常（9.1 次/秒）、0 条读失败"，但**看不到 PLC
> 主站到底有没有往从站写 40003=1**：轮询只是 100ms 采样快照，PLC 写 1 后毫秒级又写 0（窄脉冲）
> 会被采样错过；PLC 写到别的地址也毫无痕迹。本次补上**主站写入原始事件**日志，下次现场可一眼区分
> "PLC 从未写" / "写了又立刻清 0" / "写错地址"。

### 改动范围

1. **`Services/PlcService.cs` — 订阅保持寄存器 BeforeWrite，记录主站每次写入的值变化**
   - `EnsureConnected` 建 `SlaveDataStore` 后订阅 `_dataStore.HoldingRegisters.BeforeWrite += OnMasterHoldingWrite`：
     NModbus 3.0.83 从站处理主站 FC6 单写 / FC16 多写都走接口 `IPointSource<ushort>.WritePoints`，
     同步回调 BeforeWrite（起始地址 + 写入值数组）——发生在收到主站请求的当下，**不受 100ms
     轮询采样限制**，窄脉冲两条变化都能抓到。
   - 新增 `OnMasterHoldingWrite`：读一次写前值（同线程重入 PointSource 锁安全），**只记值变化**
     （同值重复写跳过，防 PLC 等结果期间周期重写同值刷屏），Info 格式：
     `PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）`；语义名未命中的地址标
     `（未登记地址）`（PLC 写错地址一眼可见）。读旧值/写日志任何异常都被吞掉，不影响从站写入与应答。
   - `SetCameraResultAddresses` 顺带登记每台相机的请求/结果地址语义名（`相机[名称] 拍照请求/结果`），
     `DescribeRegister` 另按 `PlcConfig` 字段判扫码请求/扫码结果/型号序号/产品型号字符串。
   - 上位机自身写入（`WriteLocal/WriteLocalMulti`）加 `[ThreadStatic] _localWriteDepth` 守卫（且本 fork
     的公共 `PointSource.WritePoints` 不走事件），绝不把上位机写结果误记成主站写入。
   - 纯观测：不改协议、不改握手时序、不写任何寄存器。
   - 现场排查口径（例 Z121-A 下相机点位1 晚到/无图）：有 `D3: 0 → 1` → PLC 发过，往下查受理/相机/取图；
     只看到 `0 → 1` 紧接 `1 → 0`（远小于轮询）→ PLC 窄脉冲被撤回；整个等待窗口无 D3 写入 → PLC 根本
     没写 40003=1（查 PLC 梯形图条件）；看到别的地址被写 → PLC 地址映射写错。

### 测试与回归

- TestRunner 新增 ㊶ 组 `TestPlcMasterWriteTrace`（13 条，归 `plc` 模块）：真起临时空闲端口从站 +
  真实 Modbus 主站连入——FC6 写 D3 0→1 / 1→0 日志带协议号与 `相机[下相机] 拍照请求`；同值重复写
  （1→1）不刷日志；毫秒级窄脉冲（写 1 紧接写 0）两条都抓到；未登记地址 D99 记录并标 `未登记地址`；
  FC16 多寄存器写 D20/D21 逐寄存器记录；D1 标注 `扫码请求`；上位机自身 WriteScanResult/WriteRegister/
  WriteProductModel 不产生"主站写入"日志；从站落值正确（D3=0/D20=7/D21=8）；源码锚点（订阅/线程守卫/
  方法体纯观测）。
- 文档同步：`docs/IrisVision.md` §5.5/第八部分、`AGENTS.md` 件轨迹段、`README.md` 版本徽章；
  程序集版本 `3.0.12.0 → 3.0.13.0`。

## V3.0.12（2026-12-24）相机通道握手与照片管线解耦（治 14 号窗口漏触发 → MES 延迟）+ 主界面出图提速

> **来源（客户现场反馈三连）**：
> ① **MES 上报延迟**："第一箱做完了还没上传给 MES，开始做第二箱才上传上一箱条码"；
> ② **Z121-A 又出现 14 号窗口（下相机点位 1）没触发/无图像**，怀疑 PLC 没发请求；
> ③ **主界面加载/显示存图慢、发卡**。
>
> **根因链（①与②是同一件事）**：Z121-A 的 14 号窗口 = 相机ID 1（下相机）/点位1，
> 在整件应检集合里。S7 `Aggregate` 只在"应检点位全部到齐"时结算；缺它就永远差 1 点 → 不结算
> → 只能等下一件扫码 `BeginPiece` 按已检测结果结算上一批（本日志里 #6/#7 则是操作员手动【结算本件】
> 或 5 分钟超长兜底提前结算）。
>
> **现场日志复盘（`Desktop\log\运行日志_20261224.log`，2026-12-24 14:28~17:57，Z121-A 共 8 件）**：
> - **不是上位机阻塞/漏触发**：所有缺"下相机点位1"的等待窗口里上位机均处于空闲正常轮询
>   （`空闲等待中 … 本段轮询 547 拍，约 9.1 次/秒；上位机轮询正常，PLC 未发扫码/拍照请求`，
>   全程 **0 条** `读不到 PLC 数据区`）；只要 PLC 写出 40003=1，上位机立刻受理（如 #5 17:28:43.289
>   受理 → 0.37s 完成 PW,005+T2 判定 → 归档/显示正常）。全天下相机点位1 的拍照/判定/归档/显示
>   （含半截 jpeg 补发显示）均成功。
> - **是 PLC 晚发下相机点位1（40003=1）**：每件点位顺序固定为 上相机1、下相机2、下相机3、上相机2..18，
>   **下相机点位1 总是最后才来且延迟不定**：#2 晚 3分07s、#3 晚 2分30s、#4 晚 16分21s（后又间隔
>   21分钟再一轮）、#5 晚 33s、#6 晚 4分05s、#7 晚 5分39s、#8 晚 30s。等待期间主机无任何动作。
> - **MES 延迟实证**：#5 16/16 到齐 17:28:43.658 → 17:28:43.870 写 DB1/Read_ready →
>   17:28:44.882 MES COMPLETE（到齐即传约 1.2s）；#8 17:52:14.364 齐 → 17:52:14.427 写 DB1 →
>   17:52:15.665 MES COMPLETE。而 #6 等到 17:33:28 操作员手动结算（15/16）才发；#7 等到 17:50:06
>   5 分钟超长兜底（15/16）才发；#4 16:53:50 超长兜底（15/16）才发。**若既不手动也不到 5 分钟，
>   上一件就一直不上传，直到下一件扫码请求进来才结算上一件**——与客户描述完全一致。
> - **日志新暴露的 PLC 侧节拍问题**：每件结算后 PLC 仍**在没有新 40001 扫码请求的情况下重复下发
>   整套点位**（#4 17:05:14~17:06:08、#5 17:28:48~17:29:44、#6 17:36:04~17:36:57、#8 17:52:18~17:53:14
>   等），这些点位被 S7 以"本批已结算"忽略但仍拍照归档、覆盖窗口图片；其中 #6 17:44:10 下相机点位1
>   都是同一件的额外一轮，随后才开始新件扫码。
> - **提前结算的数据风险（现场 #7 已发生）**：#7 17:50:06 超长兜底按已收 15 点判 **OK** 发 MES，
>   39 秒后 17:50:46 下相机点位1 才回来且判定 **NG** → 因本批已结算被忽略 → **MES 记录 OK、实物 NG**。
>   同类风险也存在于操作员手动结算（#6 若晚到点位为 NG 同样会发 OK）。本次把"已发 OK、晚到 NG"的
>   忽略日志升级为 **WARN【数据不一致风险】** 醒目留证（不改结论，MES 可能已取走）。
>
> **结论**：本次 14 号窗口/ MES 延迟的根因在 **PLC 侧 40003=1（下相机点位1）请求时机/重复轮拍逻辑**
> （请 PLC 工程师核对：为何点位1 不随其它点位下发、前置条件是什么、为何结算后无新扫码仍整套重拍）。
> 下方 V3.0.12 的主机侧"通道握手即释放 + 跨相机并行"仍是正确且保留的鲁棒性改进（消除主机可能
> 挡门的窗口，并新增挂起/撤回留证，便于下次一眼区分"PLC 没发"与"发了又撤回"）；主界面出图提速也保留。

### 改动范围

1. **`Services/ProductionCoordinator.cs` — 握手与照片管线解耦（核心）**
   - 新增私有 `ShotState`（CamIdx/StationNo/WindowIndex/ChanResult/TaskDone/ResultWriteTicks）：
     原协调器级 `_chanResult/_taskDone/_pendStation/_chanResultWriteUtc` 拆进"本拍自己的对象"。
     拍照 Task 只改自己捕获的那一份，通道释放后下一拍用新对象，互不污染。
   - `StepCameraChannel` 释放条件由 `_taskDone && (_resultCleared || _reqAdvancedSeen)` 改为
     **`_resultCleared || _reqAdvancedSeen`**（拿到 PLC 复位回执/观察到位点推进即释放，不再等
     取图/归档/显示收尾）；结果尽早清 0（V2.14.42）与通道释放统一按握手，节拍不再被 FTP 等图拖住。
   - 新增按相机的 `_imageBusy[]`（Interlocked）照片管线忙标志：`BeginCameraChannel` 正常路径置 1、
     `DoCameraShot` finally 最末清 0。`PollNewRequest`：
     * **同相机**上一拍取图未收尾 → 该相机新请求挂起（记 `_blockedReqStation/_blockedReqSinceUtc`），
       防同相机并发取图/删源混图（等价旧 `_taskDone` 闸门）；等待≥1s 受理时打 Info 留痕；
     * **跨相机不阻塞**：当前相机忙时 `continue` 看下一台相机，下相机请求立即可受理；
     * **挂起期间请求被 PLC 清零**（撤回/脉冲）→ 打 **Warn**「…在等待上一拍取图收尾期间被清零…
       未触发…疑似 PLC 侧撤回/超时清请求」——现场一眼区分"PLC 没发"与"发了又撤回"；
     * 扫码请求也等 `AnyImageBusy()` 收尾后受理（防上一件迟到图在 `RoundStarted` 清窗后出现，
       与旧版行为一致）；有挂起请求时不计入空闲心跳。
   - `_seqNo` 改 `Interlocked.Increment`（跨相机并发 Task 不抢号）；`LoadThumbnailSafe` 同步提速
     （见第 3 点，缩短同相机照片管线占用时间）。
   - `BeginCameraChannel` 的 skip(3) 分支同样构造 `ShotState(ChanResult=3, TaskDone=true)`，零 Task。
2. **`Controls/CameraDisplayControl.cs` — 显示双缓冲**
   - 构造期用反射把 `_pictureBox.DoubleBuffered` 置 `true`（WinForms 标准做法；`DoubleBuffered`
     是 protected 属性），换图缩放重绘不闪、主界面更顺。不改任何对外行为/接口。
3. **`Services/ProductionCoordinator.cs` — 缩略图管线提速（V2.13.2 首次换实现）**
   - `LoadThumbnailSafe`：`Image.FromStream(fs, false, false)`（跳过 GDI+ 图像数据校验）+
     `InterpolationMode.HighQualityBilinear` + `CompositingQuality.HighSpeed` +
     `PixelOffsetMode.HighQuality` + 输出 `PixelFormat.Format32bppPArgb`。
   - 本机实测（2592×1944 合成 JPEG → 最大边 1280）：旧 `FromStream + HighQualityBicubic +
     CompositingQuality.HighQuality` 约 **146~154ms/张**；新实现约 **67~70ms/张（约 2.2 倍）**，
     显示观感几乎无差；预乘位图让 PictureBox Zoom 绘制更快、显存更省。同时缩短照片管线占用，
     让同相机下一请求更早受理。
4. **`Services/S7RelayService.cs` — 已结算后晚到 NG 的 WARN 留证（不改判定）**
   - `SetResultCore` 的 `_resultReady`（已结算）分支：原一律 Info「已忽略」；现当 `normalized==2`（NG）
     且本批已结算判定为 `1`（OK）时改打 **WARN【数据不一致风险】**「本批已按 OK(1) 结算并可能已发
     MES…晚到点位…判定=NG(2) 被忽略——MES 侧结论已是 OK、实物该点位为 NG；请勿在应检点位未到齐时
     提前结算，并排查 PLC 是否晚发/漏发该点位请求」。结论仍绝不改写（V2.18.5 红线不变），仅让现场
     在日志/排查中一眼看到此类质量风险。

### 为什么这么改

- 旧"通道释放等 `_taskDone`"的初衷是防**同相机**并发取图/删源混图，却把**跨相机**也一起串行化了；
  上相机末点（window13/点位18）拍完要等 FTP 图 3~5s，这期间 PLC 若已发下相机首点（window14/点位1）
  请求会读不到（主机侧潜在挡门窗口，本次现场日志中该次未触发：主机空闲等待、PLC 晚发）。改为握手
  即释放 + 按相机 `_imageBusy` 串行：同相机防混图不变、跨相机不再互相阻塞，挂起/撤回留证日志
  可在现场直接区分"PLC 没发"与"发了又撤回"。
- MES 延迟不是 S7 发送慢（到齐后 200ms 周期内即写 DB1 置 READY，现场 #5/#8 实测到齐→MES COMPLETE
  约 1.2~1.5s），而是该件长期缺下相机点位1 凑不齐；且超长兜底/手动结算在"缺点位时按已收结果判
  定"存在把缺的 NG 点漏成 OK 的风险——需 PLC 侧修正点位1 请求时机，现场不要随意手动结算缺点位件。
- 出图慢的主要开销在 GDI+ 的 HighQualityBicubic 超采样，显示用缩略图无需为此买单；
  换 HighQualityBilinear + PArgb 实测快 2.2 倍，且不改变缩略图尺寸上限 1280（全屏看缺陷仍清晰）。

### 测试与回归

- TestRunner 新增 ㊵ 组 `TestCameraChannelDecouple`（25 条，归 `plc` / `camera` 模块）：
  * 行为：`TaskDone=false` 收到复位回执即释放通道并清 40005=0（不再等 Task）/ 同相机取图忙请求
    挂起（`_blockedReqStation` 记点位）→ 挂起期间请求被清零打 Warn 留证 / 上相机忙时下相机点位1
    请求照常受理（跨相机并行）/ 忙标志清 0 后同相机请求恢复受理；
  * 源码锚点：StepCameraChannel 释放条件只看握手、PollNewRequest 同相机挂起+跨相机并行+撤回 Warn、
    DoCameraShot finally 清 `_imageBusy`、`_seqNo` 原子自增、LoadThumbnailSafe 三处提速参数、
    CameraDisplayControl 双缓冲；
  * 真实解码：临时 2000×1500 JPEG → 缩略图 1280×960 且 `Format32bppPArgb`。
- 同步更新 ㊲ 组 1 条：`_idleSinceUtc = default(DateTime);` 计数 2→3（新增 PollNewRequest 挂起分支，
  防挂起等待被空闲心跳误报）。
- ㉓ 组 S7 新增 1 条：已结算 OK 后晚到 NG 被忽略时 WARN「数据不一致风险」留证（2026-12-24 现场 #7）。
- 文档同步：`docs/IrisVision.md` §5.3/§5.4/第八部分、`AGENTS.md` 红线段、`README.md` 版本徽章；
  程序集版本 `3.0.11.0 → 3.0.12.0`。

## V3.0.11（2026-12-21）扫码读码残余风险一次性清理（忽略名单/重连触发/重试间隔/弹窗时机/竞态/串号）

> **来源**：对扫码读码链路（`ScannerTcpService` → `ProductionCoordinator` → `MainForm` 显示与补录）
> 做了一次全量审计，并对照 2026-12-21 现场运行日志（`扫码枪(TCP)已连接 → 触发指令已发送：LON →
> 115ms 后收到上一件旧码`；`ERROR::0%:0` 13 条；`ERROR` 触发重试间隔实测 1.01s 等），把发现的残余问题一次性修完。
> **未改任何 PLC/相机协议**（40004 三拍握手、结果保留到下一件清 0、S7/报表链路均不动）。

### 改动范围

1. **`Models/AppConfig.cs` + `Utils/ConfigStore.cs` + `Views/SettingsForm.cs` — 忽略名单与条码校验**
   - 默认 `IgnoreScanTexts` 由 `"ERROR,ERR,NG,NOREAD"` 改为 `"ERROR*,ERR,NG,NOREAD"`：现场读码器
     读码失败会推 `ERROR::0%:0`，旧精确项 `ERROR` 拦不住（等码期会被当成本件真 SN 上报 40004=1/S7/报表/
     存图 `{SN}=ERROR__0_0`）。
   - 新增 `ConfigStore.MigrateScanIgnoreTexts`：把旧配置里保存的旧默认名单（四项、忽略分隔符/空白/大小写/
     顺序）自动迁移为新默认；用户自定义扩展名单或空名单（刻意关闭过滤）不动；幂等。
   - 新增 `ScanConfig.IsPlausibleSerialText`（纯函数）：可见 ASCII、无空白、Trim 后 1~64 字符，首尾空白容忍；
     供收码层 / 协调器 / 人工补录三处共用。
   - `SettingsForm` 忽略文本留空兜底同步新默认。

2. **`Services/ScannerTcpService.cs`（+ `ScannerService.cs` 串口一致性）— 触发时机与收码过滤**
   - **去掉 `TryConnect` 连接/重连成功后的自动 `SendTrigger()`**：现场实锤（15:18:50 已连接→LON→.386
     收到旧码 `01726S2612141090X`；17:35:32 / 17:42:40 同理）重连自动 LON 会立刻读回上一件旧码，空闲期
     污染界面、等码期被当作本件 SN。触发时机改由协调器控制（见第 3 项）；`IScanner` 注释同步。
   - `ReadLoop` 过滤升级：`IsIgnoredScanText(code) || !ScanConfig.IsPlausibleSerialText(code)` 都走
     `ScanFailed`（不当条码/不改序列号/不建目录）；错误文本日志同文本 3s 节流并累计"另有 N 条未记录"。
   - 串口实现同步加 `IsPlausibleSerialText` 校验。

3. **`Services/ProductionCoordinator.cs` — 重连补发、重试状态机、门控与竞态**
   - **取消连接自动 LON 后的补偿**：新增 `_scannerOpenPrev` + `EnsureScannerConnectedRetrigger`，
     仅在本件等码阶段检测"断开→已连接"边沿并补发一次 LON（空闲重连不触发读码器）；
     `BeginScanChannel` 发完触发后 `SnapshotScannerOpenState()` 防重复。
   - **重试间隔真正落地**：旧代码定义了 `ScanRetryIntervalMs=1500` 却从未使用（`_lastScanRetryUtc`
     只赋值不读），`OnScannerFail` 里每条 ERROR 立即发 LON+计数，读码器连推几条就瞬间耗尽 3 次。
     现 `OnScannerFail` 只登记 `_scanFailPending`/`_lastScanFailText`（不直接发 LON、不累加），
     `StepScanChannel` 每满 1.5s 发一次 LON、最多 3 次，再满 1.5s 才置 `_serialErrorSeen` 写 2；
     等补录期间（结果已 2）再来的 ERROR 不再重开重试；真码始终优先。
   - **弹窗时机**：新增事件 `ScanFailedManualEntry`，仅在"读码失败结果 2 真正写进 40004"之后触发；
     新增只读属性 `IsWaitingForManualEntry`（步骤1 且结果 2）。
   - **SN 交接竞态**：新增 `_serialLock` 与独立门控 `_scanAccepting`，`IsWaitingForSerial` 改为
     `_activeCh == ChScan && ((_chStep == 0 && _scanAccepting) || _scanResultWritten == 2)`；
     `BeginScanChannel` 先清残留（扫码枪来源作废/人工 2s 窗）再开门控并发 LON；
     `StepScanChannel` 步骤0 锁内"取快照 + 清标志 + 关门控"一次完成（写结果期间不再收码）；
     补录取码同样锁内完成；`_serialFromScanner` 改 `volatile`；`SetManualSerial` 返回 bool、
     校验格式、只在空闲/等码/等补录允许（检测中拒绝并提示）。
   - **拍照串号防护**：`DoCameraShot` 开头快照 `serialAtShot`，TCP/FTP 两条归档与窗口数据全程使用该快照
     （不再在 Task 内多次读 `LatestSerialNumber`）。
   - 40004 保留到下一件（V3.0.9）、`BeginScanChannel` 无条件清 0 与审计原因、`StepScanChannel`
     四条写结果分支原因与复位边沿回执日志全部保留。

4. **`Views/MainForm.cs` + `Views/ScannerFailForm.cs` + `Views/SerialInputForm.cs`**
   - 弹窗改由协调器事件 `ScanFailedManualEntry` 驱动（`OnScanFailedManualEntry`）：先判
     `IsWaitingForManualEntry`，再走 30s 节流/今日不再提醒；删除对 `sc.ScanFailed += OnScannerFailPrompt`
     的订阅与旧 `OnScannerFailPrompt/Ui`（旧逻辑在重试阶段、结果还是 0 就弹并谎报"结果已写 2"）。
   - 弹窗/补录框新增可选 `acceptSerials` 门控：只有协调器当前真正在等码/等补录时才把收到的码当可自动关闭
     窗口的真码，空闲期重连推来的旧码不再误关窗口。
   - `OnSerialScannedUi` 删除 `_coordinator.LatestSerialNumber = code` 异步回写（UI 线程排队晚到会把
     协调器已写入的新码覆盖成旧码，造成归档/界面与 S7 上报串号）；未受理分支保持只提示。
   - `PromptManualSerial`：`SerialInputForm` 传格式/忽略名单校验器；`SetManualSerial` 返回 false 时弹出提示。
   - 收码受理快照加 `ScanConfig.IsPlausibleSerialText(code)`。

### 验证与回归锚点

- 程序集版本 `3.0.11.0`；文档同步 `README.md` / `docs/IrisVision.md`（第一/三/八部分）/ `AGENTS.md` /
  客户技术手册 / 内部手册。
- 测试：`TestScanFilter` 增加 `ERROR::0%:0`、前缀项、`IsPlausibleSerialText` 断言；`TestConfigModel`
  增加旧默认迁移/自定义不迁移/空值不迁移/幂等断言；`TestCoordPure` 更新 `SetManualSerial` 与
  `OnScannerFail` 只登记 pending 断言；㊴ 组 `TestScanAuditAndDisplay` 4.7 改为轮询间隔重试状态机
  （首拍立即重试、1.5s 内不重发、伪造到期后第 2/3 次、耗尽写 2 后触发事件、等补录期不重开），
  并更新源码锚点（无自动 LON、迁移、门控重排、快照 SN、UI 不再回写等）；`UiProbe.TestSerialDialogs`
  增加 `acceptSerials=false` 不误关窗口 2 条。全量 `run-all.ps1`：TestRunner **1650** 条、UiProbe
  **795** 条、两轮冒烟全部通过；`run-e2e-obf.ps1` 的 mock 扫码枪同步改为"每次收到 LON 都推码"
  （取消自动 LON 后首次 LON 即业务触发，旧 mock 跳过首次导致第二件前超时假失败），混淆包 e2e 40/40 通过。

## V3.0.10（2026-12-21）扫码审计/延迟回读 + 旧码门控（清码时机）+ 未受理码显示 + 报表查询按钮修复

> **来源（现场反馈 2026-12-21，附当日运行日志）**：
> ① "扫码枪扫码后，上位机界面不更新显示（还是旧码），传给 MES 也是旧码"；
> ② "本地数据报表查询功能用不了，按钮一直是灰色的"。
>
> **日志核对结论（2026-12-21 运行日志）**：
> - 当日 6 次扫码 OK（17:09 `01726S2611152132V`、17:45 `01726S2611152024V`、20:01 `01726S2612121068-`、
>   20:08 `01726S2612141051U` 等）与 `S7 中转：新批次开始` / `已写 DB1 并置 Read_ready` 的 SN
>   **一一相同**，**没有发现上位机把 40004 清 0 与 SN 上报串在一起的直接证据**（V3.0.9 的 40004 清零在
>   `BeginScanChannel`，与 SN 展示/上报是两条线）。
> - **旧码的真实来源一（读码器侧，已实锤）**：读码器 TCP 链路当天频繁断开（14:47、15:11~15:18、
>   17:27~17:42、19:11~19:47、19:51~19:58 等多次"连接断开/连接超时→自动重连"），上位机每次重连成功
>   会自动重发 `LON`，**读码器随即读回上一件的旧码**：15:18:02 与 15:18:50 均回 `01726S2612141090X`、
>   17:39:30 与 17:42:40 均回 `01726S2611152024V`、19:47:04 与 19:47:51 均回 `01726S26111520761`、
>   19:58:18 回 `01726S2611132040R`（此时都没有 PLC 扫码请求 40001=1，属空闲期）。空闲期读回
>   `ERROR::0%:0` 14 次（默认 `IgnoreScanTexts="ERROR,ERR,NG,NOREAD"` 是精确/前缀匹配，不含 `ERROR*`，
>   建议现场在设置页"忽略文本"加 `ERROR*` 或改配置）。
> - **旧码的真实来源二（软件清码/收码门控时机缺陷）**：
>   1. `OnScannerCode` 无论是否在等码都置 `_serialReceived=true`；`LatestSerialNumber` 只在 UI 线程的
>      `OnSerialScannedUi` 异步更新（旧代码把 `_serialReceived` 先置位、UI 后写码），**协调器轮询线程
>      可能在 UI 线程写码前就消费到旧的 `LatestSerialNumber`**完成扫码 OK → 把旧码交给 S7/报表/存图
>      （界面稍后才显示新码，或界面被阻塞/卡顿就停在旧码）；
>   2. `BeginScanChannel` 对 `_serialReceived` 用 **2 秒码时间窗**保留，请求前 2s 内读码器自动吐出的
>      旧码会被当成本件提前扫到的码直接消费；空闲期旧码也会改写 `LatestSerialNumber` 与界面（旧代码
>      `OnSerialScannedUi` 先写 `_coordinator.LatestSerialNumber = code` 再判断受理）；
>   3. 空闲期读码器推 ERROR 时 `OnScannerFail` 还会自动重发 LON 重试（反过来又触发读码器吐旧码/错误），
>      `MainForm.OnScannerFailPrompt` 还会弹"结果已写 2，请人工补录"——而 PLC 根本没发扫码请求；
>   4. 新一件开始（40001=1）时界面仍显示上一件的 `LatestSerialNumber`，与空档期旧码叠加，操作员
>      看到的就是"界面还是旧码、没更新"；
>   5. 报表窗口 `ReportForm` 构造末尾（`ShowDialog` 之前、窗体句柄尚未创建）就调用 `DoQuery()`，
>      后台查询极快完成时回调 `if (IsDisposed || !IsHandleCreated) return;` **直接丢弃**——既不填表
>      也不恢复 `_btnQuery.Enabled`，查询按钮从此永久灰、点不动（"本地数据报表用不了"的唯一直接原因）。

### 改动范围

1. **`Services/ProductionCoordinator.cs` — 收码门控 + 清码时机修正（旧码串件根治，协议零改动）**
   - 新增 `public bool IsWaitingForSerial => _activeCh == ChScan && (_chStep == 0 || _scanResultWritten == 2);`
     （正在等本件 SN：步骤0 等码，或结果 2 等人工补录/读码器恢复）；`IsScanChannelActive`（`_activeCh == ChScan`）
     保留作一般通道状态。**只读观测**。
   - `OnScannerCode`（扫码枪读线程）：仅当 `IsWaitingForSerial` 时受理，顺序改为
     **① `LatestSerialNumber = code ?? "";` → ② `_serialFromScanner = true; _serialArrivedUtc = Now;`
     → ③ 最后 `_serialReceived = true;`**（volatile 释放语义，轮询线程看到 true 时 SN 已可见）。
     空闲期 / 已出结果 1 等复位期间读码器推来的码一律忽略（不改 SN、不置位）。
   - `OnScannerFail`：开头 `if (!IsWaitingForSerial) return;`——空闲期读码器无码/重连 ERROR 不再自动重发
     LON 重试、不再累加计数/置失败标志（收码层日志照打）。
   - 新增字段 `_serialFromScanner` 区分 `_serialReceived` 来源（true=扫码枪事件 / false=人工输入）。
     `SetManualSerial` 置 `_serialFromScanner=false`；`BeginScanChannel` **扫码枪来源残留一律作废**
     （`if (_serialFromScanner) { _serialReceived = false; _serialFromScanner = false; }`），
     **人工输入保留 V2.14.9 的 `ScanCodeKeepMs`=2s 码时间窗**（操作员明确"先手输、后请求"仍可用），
     超窗日志改为 `丢弃超过码时间窗(2000ms)的残留手动输入码，重新等待本件扫码/补录`。
   - `StepScanChannel`：四条写结果分支的 SN 改为**每拍只取一次快照** `string sn = LatestSerialNumber ?? "";`
     （`BeginS7Piece(sn)` / `DeliverSerialNumber(sn)` / 日志 / 件轨迹统一用 `sn`，不再多次读公开属性）；
     消费后同步清 `_serialReceived` 与 `_serialFromScanner`。
   - **保留不变的红线**：`BeginScanChannel` 仍无条件字面 `_plc.WriteScanResult(0);`（V3.0.9）；
     `StepScanChannel` 释放分支仍不写 40004；四条写结果时机/值不变（只补原因与快照）。
   - `_serialReceived` / `ScanCodeKeepMs` / `BeginScanChannel` 注释同步修正为 V3.0.10 语义。

2. **`Services/PlcService.cs` — 40004 写入审计 + ~2s 延迟回读（只读观测日志）**
   - `WriteScanResult(int code)` 保留原签名（㊳ 组源码锚点要求业务点保留字面 `_plc.WriteScanResult(0);`），
     原因取自一次性 `SetNextScanResultReason(reason)`（取后即清，不串下一次写）；实际写走带原因重载。
   - `WriteScanResult(int code, string reason)`：在 `_lock` 内一次完成"写前 `prev` → 写入 → 立即回读 `actual`"，
     锁外打审计 Info `扫码结果写入审计：D{addr}（协议 40004）写前=prev → 写入=code → 立即回读=actual（原因=…）`；
     立即回读≠写入值追加 Warn `；立即回读与写入不一致（从站未就绪/越界/未建站）`。
   - 延迟回读：每次写入后经 `ScheduleScanAuditLocked` 用 `System.Threading.Timer` 约 2000ms 后一次性复查
     （`_scanResultAuditDelayMs` 默认 2000，测试可反射缩短）：一致 → Info
     `扫码结果延迟回读确认：写入 X 后约 2000ms 回读仍为 X（40004 未被改写）`；被改写/清 0 → Warn
     `扫码结果延迟回读异常：写入 X 后约 2000ms 回读变为 Y（40004 被改写/清零）`。写入代次
     （`_scanAuditGen`/`_scanAuditDueUtcTicks`）保证连续写入只认最后一次、旧回调自动作废。
   - 新增 `ReadScanResult()`（零地址/未建站返回 0，不抛异常，供协调器区分"上一件残留"与"重建后从站残留"）。
   - `ResetResultRegisters` 改 `WriteScanResult(0, "上电/从站重建")`（语义不变：仍清 0，仅补原因）。
   - 取消接线：`EnsureConnected` 重建前、`ResetConnection`、`Dispose` 锁外强停路径调 `CancelScanAudit()`，
     `Dispose` 释放 Timer（防旧复查落到重建后的新从站误报）。
   - **不改协议、不改写寄存器时机、不阻塞业务线程**（日志拼装与写入均在锁外）。

3. **`Views/MainForm.cs` — 未受理码区分显示 + 新件清空旧码 + 空闲失败不弹补录**
   - `OnSerialScanned`（扫码枪工作线程）：受理快照改用 `_coordinator.IsWaitingForSerial`（与协调器门控
     严格一致）；`ScanChannelAcceptedUtc` 快照保留用于日志"距上次受理多久"。
   - `OnSerialScannedUi`：**已受理分支**才写 `LatestSerialNumber`/显示纯码/`当前产品序列号：{code}`；
     **未受理分支**（空闲 / 已出结果后推码）显示 `未受理 · {code}`（中英前缀 `UnacceptedSerialPrefix()`）
     + 橙棕警示配色（浅色底 255,244,229 / 字 154,85,8；深色底 68,54,32 / 字 255,204,128；描边 240,173,78）
     + Warn `扫码枪读到 [code] 但当前不在等码阶段：…；仅提示、未作为本件 SN 上报（空闲/重连推码不会进入本件）`；
     **不再改协调器 `LatestSerialNumber`**（新增 UI 字段 `_lastUnacceptedCode` 供切语言重拼前缀）。
   - 新一件开始 `OnRoundStarted`（40001=1）：复位 `_serialUnaccepted=false`、`_lastUnacceptedCode=""`、
     **`lblSerial.Text = ""`**（不再显示上一件码），等本件真码/补录再填。
   - `OnScannerFailPrompt` 拆出 `OnScannerFailPromptUi`：工作线程先快照 `IsWaitingForSerial`，
     非等码阶段的读码失败只记 Warn `扫码枪读码失败（当前不在等码阶段，判定为非本件失败，不弹补录提醒）`、不弹窗。
   - 复位点：`PromptManualSerial` / `InitTitleBarFields` / `SwitchModel` / `OnSerialScannedUi` 受理分支 /
     `OnRoundStarted` 均清 `_lastUnacceptedCode`；`ApplyLanguage` 用 `_lastUnacceptedCode` 重拼前缀。

4. **`Views/ReportForm.cs` — 查询按钮永久灰修复（现场"本地数据报表用不了"）**
   - 构造末尾不再无条件 `DoQuery()`：仅当 `_report == null || !_report.IsReady` 时调用（早退分支同步写
     "未启用/不可用"状态，不发后台任务、不碰按钮）；未启用提示仍在窗口构造后即可见。
   - 首次自动查询移到 `Shown`（新增 `_autoQueried` 防重入，`Shown` 时窗体句柄已创建）：
     先做 `LayoutBottom/LayoutTitleBar/LayoutFilterRow`，再 `DoQuery()` 查最近 24 小时。
   - `DoQuery` 后台完成回调移除 `!IsHandleCreated` 早退（改为 `if (IsDisposed) return;`）——
     窗口活着就回填并**一定恢复 `_btnQuery.Enabled = true`**；窗口已销毁才放弃。
   - 未启用分支逻辑、导出、选中明细等其余行为不变。

5. **测试沉淀（回归锁，全部通过）**
   - TestRunner 新增 ㊴ 组 `TestScanAuditAndDisplay`：审计（未建站一致/不一致告警、一次性原因、零地址守卫）、
     延迟回读（一致 Info / 改写 Warn / 连续写入只认最后一次 / CancelScanAudit 置 long.MaxValue+代次递增+
     无日志 / ResetResultRegisters 带原因+清相机结果+0 相机通道）、协调器（空闲期收码/失败忽略、
     IsWaitingForSerial、OnScannerCode 同步写 SN、结果1等复位旧码忽略、读码失败重试耗尽→补录覆盖、
     人工提前输入 2s 窗保留/超窗丢弃、扫码枪残留兜底清、等码超时、三场景清 0 原因、40001=0 边沿回执、
     释放保留）、源码锚点（PlcService / ProductionCoordinator / MainForm / ReportForm）。
   - TestRunner `TestCoordPure` 的 OnScannerFail 重试用例补"模拟等码状态"（通道=0、步骤=0）适配 V3.0.10 门控。
   - UiProbe `TestReportForm` 增 5 条（V3.0.10）：启用态临时库 IsReady、构造期按钮保持可用（旧实现必灰）、
     Show 后自动查询完成按钮恢复、空库状态"共 0 件"、手动再点查询后按钮仍可用。
   - `run-all.ps1` 模块表：`plc`/`scan`/`report` 登记 `TestScanAuditAndDisplay`，描述同步。

### 现场建议（与本次软件改动配套）

- **读码器侧**：当天 TCP 链路反复"已连接→几百毫秒后断开/连接超时"（19:47 前连续约 20 分钟重连失败），
  这是链路/读码器服务层面的问题（与曝光参数导致的 ERROR/NG 属两层）。请检查读码器网线/交换机端口/
  电源/固件/端口 9004 是否被其它程序占用；重连后读回旧码说明读码器侧有上次码缓存，建议同步用随附的
  `IrisVision\tools\Test-ScannerStability.ps1` 实测 TCP 稳定性（运行前先关 IrisVision 并停线）。
- **忽略文本**：在【设置 → 系统配置】扫码枪表"忽略文本"列追加 `ERROR*`（已是前缀通配写法），可让
  `ERROR::0%:0` 这类状态文本走 `ScanFailed` 而不当条码显示（默认名单保持 `ERROR,ERR,NG,NOREAD` 未改，
  升级不覆盖现场已存配置）。
- **40004 语义未变**（V3.0.9）：结果仍保留到下一件 `BeginScanChannel` 才清 0；本次只是每笔写入/延迟回读
  都落审计日志，现场 grep `扫码结果写入审计` / `扫码结果延迟回读异常` 即可一眼分清"没写进去"与
  "写进去后被改掉"。

## V3.0.9（2026-12-15）修复"PLC 读不到扫码结果"：40004 不再被上位机抢清，保留到下一件开始

> **来源（现场事故，2026-12-15）**：产线卡在扫码阶段。PLC 方反馈"不是没复位下相机，
> 是卡在扫码没拿到结果"。现场日志却显示上位机早已写入结果：
>
> ```
> 17:18:21.299 扫码 OK，SN=01726S2612141028Y，40004 写 1
> 17:19:01.821 PLC 把 40001 写 0（40520ms 后才复位=异常长的 40 秒）
>              → 上位机同一轮立即 WriteScanResult(0)，把 40004 抢成 0
> 17:19:01.937 受理下相机点位1（说明 PLC 复位扫码请求后 116ms 就继续了流程）
> ```
>
> **PLC 确认"它不会清扫码结果寄存器"** → 40004 上的 1 变 0 **只可能是上位机自己写的**。
> 根因闭合：**PLC 的动作顺序是"先复位 40001、后读 40004"**，而上位机在读到 40001=0 的
> 同一轮（≤100ms）就把结果清 0 —— PLC 无论什么时候去读，读到的都是 0。
>
> **协议口径澄清**：请求寄存器（40001/40002/40003）由 PLC 写、PLC 清；结果寄存器
> （40004/40005/40006）由上位机写、**上位机清**。"卡在扫码没拿到结果"不是 PLC 没读到写过的值，
> 而是上位机清得比它读得更早。

### 改动范围

1. **`Services/ProductionCoordinator.cs` — 扫码结果保留到下一件（核心修复）**
   - `StepScanChannel` 通道释放分支（看到 40001=0）：**不再 `_plc.WriteScanResult(0)`**，
     `_scanResultWritten` 同步保留 1/2，日志改为
     `PLC 已复位扫码请求，扫码结果保留 1 供 PLC 随时读取（下一件开始时才复位 0）（xxxms 距写结果）`。
     这样 PLC 无论 40ms 还是 40s 后才来读，都能读到本件真实判定。
   - `BeginScanChannel`（受理下一件扫码请求，即 40001=1）：**无条件 `_plc.WriteScanResult(0)`**
     一次，并重置 `_scanResultWritten` / `_scanResultWriteUtc`。
     无条件（而不是"上件写过才清"）是为了覆盖**协调器重建**场景：切型号/热更会 new 一个协调器、
     字段归 0，但从站里的 40004 可能还挂着上一代写的 1/2，只有无条件清才能保证
     "本件结果没出时寄存器就是 0"。
   - 字段 `_scanResultWritten` 注释重写：语义从"本轮写过什么"扩成"40004 上当前挂着什么"，
     并把本次事故的教训写进注释（改这块代码先读）。

2. **文档同步（协议描述要与实现同口径）**
   - `AGENTS.md`（PLC 握手协议段）：三拍流程改为"PLC 复位请求=0 → 上位机**保留**结果 →
     下一件 40001=1 时上位机才复位结果=0"，并补本次事故的现场物证与边界。
   - `docs/IrisVision.md` §5.3 时序图第 ④ 步与节点说明同步。
   - `README.md` 业务流图同步。

3. **测试沉淀（`.opencode/skills/irisvision-test/scripts/TestRunner.cs` ㊳ 组，共 17 条；已并入
   `run-all.ps1 -Module plc`）**
   - **行为 9 条**（注入 `SlaveDataStore` + 反射调私有方法，跑真实状态机）：
     释放分支（40001=0）→ 40004 **仍为 1**、`_scanResultWritten` 同步保留、`_activeCh` 释放为 `ChNone`、
     日志含"扫码结果保留 1 …（下一件开始时才复位 0）"；`BeginScanChannel` **场景 A**（同协调器、
     寄存器挂着 1）→ 40004 归 0、`_scanResultWritten` 归 0、日志带"曾写 1"；**场景 B**
     （模拟协调器重建：字段已归 0、从站仍挂上一代写的 1）→ 40004 仍被**无条件**清 0。
   - **源码锚点 8 条**：`StepScanChannel` 方法体不得执行 `_plc.WriteScanResult(0);`、不得把
     `_scanResultWritten` 置 0；`BeginScanChannel` 必须有无条件 `_plc.WriteScanResult(0);`，且同步重置
     `_scanResultWritten` / `_scanResultWriteUtc`；释放日志保留"扫码结果保留 … 下一件开始时才复位 0"
     文案；`_scanResultWritten` 字段注释仍写明 V3.0.9"保留到下一件"语义；另含"源文件可读 / 两个方法体
     能切出来"两条防假绿锚点（防路径写错或方法改名后断言静默通过）。
   - **发布前专项 `e2e-mock.py` 同步改口径（+5 条断言：默认 35 → 40，`-S7` 43 条全 PASS）**：
     ① 第一件复位 `40001=0` 后断言 **40004 仍为 1**（留 1.5s 抢清窗口，改回旧实现立刻红）；
     ② 第二件受理判据从 `40004==1` 改为 **`scanner.sn_count`（扫码枪被重新触发推码）**——
     V3.0.9 起 40004 挂着上一件的 1，用它做判据会让等待立即满足、脚本随即撤请求，第二件永不落地、
     件级报表 0 条（实测踩过）；请求保持到读到结果，与真实 PLC 行为一致；
     ③ 日志断言补 `扫码结果保留` 与 `先把上一件扫码结果复位 0（上一件曾写 1）`。

4. **程序集版本同步（`Properties/AssemblyInfo.cs`）**
   - `AssemblyVersion` / `AssemblyFileVersion` 由 `3.0.8.0` 同步为 `3.0.9.0`。

### 已知边界（改前必读，勿当作 bug 再"修"回去）

- **下一件 40001=1 → 上位机清 0 的窗口**（≤`PollMs`，默认 100ms）里，40004 仍是上一件的值。
  协议约束：**PLC 必须在写下一件扫码请求之前读走上一件结果**（正常一件一结，天然满足）。
- **断线重连 / 软件重启仍会清 0**：`PlcService.EnsureConnected` 建站成功后会把 40004 与全部相机结果
  复位（V2.13.8 上电初始化，防断电残留被当新结果）。这是安全行为，**保留不改**；
  代价是"断线期间 PLC 等的结果"会丢——但断线本身已破坏握手，PLC 侧应自行复位流程。
- **如果 PLC 反过来依赖"结果=0 才发下一件请求"会死锁**（上位机不再自动清）。
  现场日志已排除该模式：PLC 复位 40001=0 后 116ms 就发了下相机请求，没有等结果变 0。
  若将来换 PLC 出现该模式，条件改回"释放时清 0"即可（见上"恢复方式"）。
- **恢复旧行为的方式**：把 `StepScanChannel` 释放分支的日志行前加回
  `_plc.WriteScanResult(0); _scanResultWritten = 0;`，并删掉 `BeginScanChannel` 的写 0。

### 优化点

- **PLC 侧零改动**：不需要 PLC 改动作顺序、也不需要它迁就上位机的节奏——上位机把结果留在寄存器上，
  谁先读谁后读都读得到。
- **可观测性**：通道释放与下一件清 0 各有一条日志，现场 grep "扫码结果保留" / "先把上一件扫码结果复位 0"
  即可还原结果生命周期。
- **零节拍影响**：每件多一次寄存器写（微秒级）、少一次寄存器写（原释放时那次），净变化为 0。

## V3.0.8（2026-12-15）件轨迹补三个"沉默盲区"（A 读不到 PLC 数据区 / B 轮询降频 / C 相机残留应答，纯日志）

> **来源**：V3.0.7 件轨迹上线后回看现场日志，发现三处**该说话却在沉默**的地方——真出问题时，
> 日志会把人往错误方向带。用户点名要求补 A/B/C 三条（D「NG 不分类」暂不做）。
>
> **定案口径**：仍然**只加日志**——不改受理条件、不改握手时序、不写任何寄存器。
> 三条都用"源码锚点"钉死"只读不写"（见测试沉淀），防止以后顺手变成业务逻辑。

### 改动范围

1. **盲区 A：PLC 数据区读失败留痕（`Services/ProductionCoordinator.cs`）**
   - 旧实现 `if (ok && stationNo > 0)` 不成立就静默跳过。`ok == false` 的唯一来源是
     `PlcService` 的 `_dataStore == null`（从站未建站 / 正在重建 / 刚断线）——这种时候
     日志与"PLC 根本没发请求"一模一样，现场极易把"上位机读不到"误判成"PLC 没发"。
   - 新增 `NotePlcReadHealth(bool allOk, string failDetail)`：只打**边沿**——
     首次失败一条 `Warn`（带通道标识：`扫码请求(40001)` 或 `相机[上相机] 拍照请求 D2`，
     并明写"请不要据此判断 PLC 没发请求"）；失败态持续每 60s 补一条"仍读不到（已持续 Xs，
     上位机持续重试中）"；恢复时补一条 `Info`（带此前持续时长与失败通道），健康态完全静默。
   - 两条受理路径（扫码 / 相机）在"读到请求"前都先 `NotePlcReadHealth(true, null)` 补恢复，
     轮询末尾再按 `readFail == null` 维持/进入失败态。
   - **注意**：未配置请求地址的相机返回 `true + 0`（不算失败），不会误报。

2. **盲区 B：空闲心跳带"本段轮询拍数与频率"**
   - 旧心跳只有"已连续 Xs 未收到任何 PLC 请求"，分不清"轮询活着、PLC 真没发"与
     "轮询走了降频慢速档（PLC 断线时 `SlowPollMs = 1000ms`）/某次回调被拖住"。
   - 现在每段空闲统计 `PollNewRequest` 执行到"无请求"分支的次数，随心跳打出
     `（本段轮询 N 拍，约 X.X 次/秒；…）`，报完清零、下一段重新统计。
     正常 `PollMs = 100ms` → 60s 约 600 拍 / 1.0 次/秒；明显偏少即为异常证据。

3. **盲区 C：相机发送前排空残留应答留痕（`Services/KeyenceIV4Camera.cs`）**
   - V2.14.34 已有"发送前排空缓冲 + 应答前缀校验"，但**排空那段完全静默**——
     正常生产时缓冲本就该是空的，一旦读到字节，就是"上一拍应答没被取走、滞留到这次指令之前"
     的直接物证（"NG 被误报 OK"那类串位问题的第一现场）。
   - 现在读到残留时打一条 `Warn`：`发送 T2 前排空相机残留应答 N 字节（上一拍应答未被取走，
     属串位迹象）：<前 80 字符摘要>`；摘要把 CR/LF 转成 `␍`/`␊`、不可打印转 `.`，
     便于直接在日志里看行边界。**没有残留时零噪音**，排空本身仍是原来那段 `while`，时序未变。

4. **测试沉淀（`.opencode/skills/irisvision-test/scripts/TestRunner.cs`）**
   - ㊲ 组由 21 条扩到 **35 条**（+14）：
     - 盲区 A 行为 6 条（真实反射调 `NotePlcReadHealth`：首次 Warn 文案与通道 / 连续失败不刷屏 /
       拨早节流时刻后 60s 补一条 / 恢复一条 / 恢复只打一次 / 健康态静默）；
     - 源码契约 8 条（`NotePlcReadHealth(true,null)` ≥2 处、读失败留痕带通道、
       边沿方法体不得出现 PLC 写入与通道受理、心跳带"本段轮询…次/秒"、`_idlePollCount = 0` ≥2 处、
       相机源文件可读、`排空相机残留应答` + `串位迹象`、`staleTotal > 0` 守门）。

5. **程序集版本同步（`Properties/AssemblyInfo.cs`）**
   - `AssemblyVersion` / `AssemblyFileVersion` 由 `3.0.7.0` 同步为 `3.0.8.0`。

### 优化点

- **零业务改动、零节拍影响**：A 只在轮询分支末尾记账；B 只做计数；C 只在原有排空循环里顺手累加
  字节数与摘要（读操作本身不变）。三处都不新增任何网络 IO / 等待 / 锁。
- **零噪音设计**：读成功、无残留、健康态一律静默——只有"真出问题"时才有新行。
- **节流**：A 在 100ms 轮询下只打边沿 + 60s 补一条，不会刷爆日志；B 沿用 60s 心跳；
  C 仅在残留真存在时打一条。
- **与 V3.0.7 配合的判读口径**：看到"读不到 PLC 数据区"→ 先查从站（不是 PLC 没发）；
  心跳"次/秒"明显低于 1.0 → 轮询降频/被拖住，此时"没收到请求"不可信；
  出现"排空相机残留应答"→ 相机应答可能串位，需对照当拍判定。

## V3.0.7（2026-12-15）新增【件轨迹】日志族（现场"显示 OK、产品不放行"排查用，纯日志零业务改动）

> **来源**：现场反馈"油箱 21 个点位全部检测完、软件显示 OK，但产品不自动流出"。排查时最大的困难不是
> 没有日志，而是**日志里没有一个"这一件做完了"的明确分界**——每拍一行、汇总散落多处，还依赖 S7 中转
> 是否启用，无法一眼回答"上位机这边到底做完没有、做完了在等谁"。
>
> **定案口径**：只加日志，**不改任何业务逻辑、不改握手时序、不写任何寄存器**（用户明确只授权加日志）。
> 日志统一前缀 `【件轨迹】`，现场 `grep '【件轨迹】'` 就能拿到完整件级时间线。

### 改动范围

1. **件级时间线（`Services/ProductionCoordinator.cs`）**
   - 新件开始（收到扫码请求 `40001=1`）：件号自增、清空账本、按 `ExpectedStations()` 填应检集合，
     打一条"新件开始 #N（应检 X 点位）"。
   - 每拍收尾（`DoCameraShot` 的 `finally`，成功/失败/换代放弃/异常四种路径都会到）：
     打"点位进度 X/Y：相机[上相机] 点位3 → OK(1)"。
   - 应检集合全部到齐：打一条**唯一分界线**——
     "整件检测完成：21/21 应检点位全部有结果，整件判定=OK(1)，SN=…，本件耗时 42.3s
     → 上位机侧检测已全部结束，此后只等待 PLC 发下一拍请求（若产品此时不放行，请查 PLC 侧放行条件）"。
     只打一次（`_pieceSummaryLogged`），同拍重发不重复刷。
   - 扫码通道五处（扫码 OK / 读码失败 / 等码超时 / 人工补录覆盖 / 通道释放）各补一条件轨迹说明。
   - 受理拍照请求时主动清 0 结果寄存器也记一条（排查"0 值窗口"用）。
   - 点位禁用跳过（写 3）单独记一条，**明确不计入应检分母**。
2. **判据红线：整件完成 = 应检集合全部到齐（与 S7 中转 `IsPieceComplete` 同口径）**
   - **绝不用"已收拍数 ≥ 应检数"数个数**：PLC 若多请求一个禁用/未配点位（写 3 跳过），那个 key
     不在应检清单里，数个数会提前打出"整件检测完成"，把现场排查方向整个带偏。
   - 已收拍数 ≥ 应检数但仍缺点位时打 WARN 并列出缺哪几个点位。
   - 加固：应检集合为空（`BeginScanChannel` 还没填）时**不算完成**——旧写法会立刻打出
     "整件检测完成 21/21"。
3. **件号快照守卫（防上一件遗留拍污染新件）**
   - 判定即写后 PLC 就能读走结果并发下一件，而取图/归档（FTP 3~5s）可能拖到下一件开工之后。
     拍照 Task 启动时快照件号，`finally` 里与当前件号比对：不一致 = 上一件遗留拍，
     只打一条"遗留拍收尾"、不记入当前件账本。
4. **空闲心跳（每 60s 一条，`IdleLogIntervalSec`）**
   - 整件汇总之后若只剩这些行，就能证明：① 上位机轮询线程仍活着（时间连续）；② 没在偷偷干别的；
     ③ 已等多久（`已连续 Xs 未收到任何 PLC 请求`）。末尾还会点明"本件 21 点位已全部完成，
     等 PLC 侧放行/发下一件"还是"本件尚未完成，等 PLC 继续发拍照请求"。
   - 起点在 `BeginScanChannel` / `BeginCameraChannel` 复位，短空闲不刷屏。
5. **测试沉淀（`.opencode/skills/irisvision-test`）**
   - `TestRunner.cs` 新增 ㊲ 组 21 条：`DescribeCode` 四档文案、真实调 `LogPieceProgress`
     验"1/2 不报完成 → 跳过(3) 已收 2 拍仍缺点位 → 凑满才报完成 → 汇总只一次"，
     以及 7 条源码防回退锚点（判据不得回到数个数、件号守卫、空闲心跳常量、汇总方法只读不写）。
   - `run-all.ps1` 的 `plc` 模块加入 `TestPieceTraceLog`。
6. **程序集版本同步（`Properties/AssemblyInfo.cs`）**
   - `AssemblyVersion` / `AssemblyFileVersion` 由 `3.0.5.0` 同步为 `3.0.7.0`。V3.0.6、V3.0.7
     两次改版都漏了这两行，导致现场 exe「属性→详细信息」、崩溃栈、任务管理器仍显示 `3.0.5.0`，
     排查时无法区分现场实际部署的是哪一版（本次混淆打包时由 Obfuscar 日志
     `Processing assembly: IrisVision, Version=3.0.5.0` 暴露出来）。

### 优化点

- 日志全部走 `try/catch` 吞异常：记账失败只打一条 WARN，**绝不影响 `_taskDone`/通道释放/握手节拍**。
- 汇总方法 `LogPieceProgress` 切片测试锁定"方法体内不得出现 `WriteCameraResult`/`WriteScanResult`"，
  防止以后有人顺手把它变成业务逻辑。
- 现场判读方式：`Select-String '【件轨迹】' 运行日志_*.log`。
  看到"整件检测完成"之后只有"空闲等待中"，就说明**上位机侧已无未完成动作**，
  产品不放行只能查 PLC 侧放行条件（本次现场即此情形：件3 空转 82 分钟、件8 MES 回 COMPLETE 后仍等 2:46）。

## V3.0.6（2026-12-15）顶栏重做垂直渐变 + 深色全站文字可读性 + 系统壳深色（库 V1.14.5）

> **来源**：① 用户要求主界面顶栏"要有明显的渐变"，且与下方显示区**平滑过渡、不能出现一条硬分割线**；
> ② 深色主题下大量文字看不清（灰字、红字、"今日不再提醒"等），要求**逐个目检所有页面与弹窗**后修改；
> ③ 收尾目检时发现右上角【登录】【设置】两个图标按钮背后各有一块**色差方板**，与渐变顶栏格格不入。
>
> **定案口径**：渐变只做在标题栏一条上（`KxTitleBar` 自绘），业务条/状态栏取渐变**末色纯色**；
> 顶栏与显示区之间**坚决不加分割线**（`ShowBottomDivider=false`），靠"末色 ≈ 显示区底色"实现无缝；
> 深色文字问题**只抬亮 ForeColor**，绝不动实心色块 `BackColor`（OK 绿 / NG 红 / 主按钮蓝的语义不能被改掉）。

### 改动范围

1. **顶栏垂直渐变（`Utils/AppTheme.cs`、`Views/MainForm.cs`）**
   - `AppTheme` 新增 `TitleBarGradientTop`（渐变起点色），`TitleBar` 改为**渐变末色**
     —— 末色即业务条/状态栏底色，保证"标题栏→业务条→显示区"三段连续。
   - 浅色 `#FFFFFF → (236,242,249)`；深色 `(56,56,60) → (38,38,40)`
     （与深色 `Background` 的 `(37,37,38)` 只差 1 级，交界处肉眼看不出边）。
   - `ApplyAppTitleBarTheme` 设 `GradientFrom/GradientTo`、`GradientAngle = 90`、`ShowBottomDivider = false`。
   - **业务条 `pnlTitleBar` / 状态栏 `pnlStatusBar` 不做渐变**：条上的 `KxPillComboBox`、Label
     都是不透明方块，放在渐变上会露出一个个色块边界，反而更脏。
2. **图标按钮与渐变顶栏融合（能力下沉到库 V1.14.5，宿主零配置）**
   - 根因：`KxIconButton.OnPaint` 第 1 步必须先把整块矩形"垫掉"（否则圆边抗锯齿会混入双缓冲位图
     的未初始化像素 → 端头一圈脏色），而旧实现只能取"父容器第一个**不透明纯色**"
     （`KxThemeTokens.ResolveOpaqueBackColor`），在渐变背景上必然与周边不一致。
   - **两条被否决的方案**：① `HostArea.BackColor = Transparent` 只让按钮间隙透出渐变，
     按钮自身覆盖区仍被垫成纯色（实测间隙 `250,252,254` 正确、按钮区仍是尾色方板）；
     ② 给按钮套 `Region` 只能裁形状不能换色，且 1px 抗锯齿变硬边、hover 柔光/涟漪会被裁掉。
   - 定案 = **库内三级垫底优先级**（`KxIconButton.OnPaint`）：
     ① 宿主显式 `PadPainter` → ② 沿父链自动找最近的 `IKxBackdropProvider`
     （`KxTitleBar` 已实现，`PaintBackdropBehind` 用**同一份** `PaintGradientSlice` 重画背景）
     → ③ 父链第一个不透明纯色（旧行为）；任一级抛异常吞掉并继续降级（`padHandled` 串联）。
   - **为什么用接口而不是 `is KxTitleBar`**：任何"自绘渐变/图片"的容器都能实现一次、
     容器内所有控件通吃；宿主侧零代码（`MainForm` 的 `PadPainter` 接线、`HostArea` 透明守卫、
     自绘切片全部删除）。
   - `HostArea` 的"恒 `Color.Transparent` + `Paint` 兜底切片"收进 `KxTitleBar` 自身
     （`EnsureHostArea` / `OnHostAreaPaintBackdrop`），`SyncBackColorToGradientTail`
     只在其被外部改脏时拨回透明，不再污染它。
3. **深色文字可读性（`Utils/AppTheme.cs` 新增 `ResolveForeColor`）**
   - 根因一：`ApplyOne` 对 `Kaleidoscope.UI.WinForms` 命名空间整体 `return`（库控件自管配色），
     而业务条上这些控件的颜色是在 `MainForm.Designer.cs` 里写死的浅色，**从未被主题覆盖过**
     → 新增 `MainForm.ApplyTitleBarStripTheme()` 显式设色（紧邻输入框的取 `AppTheme.KxInput*`，
     普通文字取 `TextPrimary`，`cmbModel` 只设 `Accent`），不去改库控件内部逻辑。
   - 根因二：大量状态文字写死 `Color.Gray(128)`、`Color.Red`、OK 绿、NG 红，
     在深色 `37~51` 底色上对比度只有 **3.1~3.9**（低于 WCAG 正文阈值 4.5）。
   - `ResolveForeColor` 深色抬亮档：灰 128 → `170,170,170`、纯红 → `255,120,120`、
     纯绿 → `110,210,130`、OK 绿 → `95,205,150`、NG 红 → `255,125,130`；白 / 品牌蓝 / PLC 黄原样。
     接入 4 处（次按钮文字 / `CheckBox`+`RadioButton` / `Label` / 未知控件兜底）；
     **只改 `ForeColor`、实心色块 `BackColor` 绝不参与**；深色档值先比后返回，**反复调用幂等**，
     切回浅色原值原样返回。浅色分支**零变化**（原样返回入参）。
4. **系统壳深色（`AppTheme.ApplyNativeTheme` 系列）**
   - `SetWindowTheme(hwnd, "DarkMode_Explorer", null)`（P/Invoke 显式 `EntryPoint`，混淆安全），
     浅色传 `null` 恢复；白名单实测生效：`ScrollBar / DataGridView / ListBox / CheckedListBox /
     TreeView / RichTextBox`（滚动条 `240,240,240 → 23,23,23`）。
   - **`NumericUpDown` 已从白名单移除**：`UpDownButtons.BackColor` 无效、三种主题名截图 MD5 一致、
     `SetWindowTheme(nud,"","")` 会抛 `InvalidOperationException: 视觉样式句柄创建操作失败` 崩窗
     ——白块箭头属于 WinForms 无解项，不处理。`ConditionalWeakTable` 去重避免重复设置。
5. **TabControl 页签自绘（`Utils/UiRound.cs` 新增 `StyleTabControls`）**
   - 系统 `TabControl` 头带在深色下是白条。实测 `Appearance=FlatButtons` 不染头带、
     `SetWindowTheme` 对 TabControl 无效、`TabControl.Paint` 在 OwnerDraw 模式下不触发；
     唯一可行方案 = `DrawMode=OwnerDrawFixed` + 每次 `DrawItem` **只填页签矩形之外的空白带**
     （页签本体仍由系统画，避免自绘丢圆角/焦点框），`ItemSize = (0, Font.Height + 12)`
     ——宽度传 0 让系统按文字量宽，否则文字被裁断（已实拍坐实）。
6. **`Views/MainForm.Designer.cs`**：删掉 `lblSerial.BackColor = White`、`cmbModel.BackColor = White`
   （白底改由主题桥接色接管，否则深色下两块死白）。
7. **库（V1.14.5）**：新增 `KxBackdropProvider.cs`（`IKxBackdropProvider` + `KxBackdrop.FindProvider`
   / `KxBackdrop.ComputeOrigin`），`KxIconButton` 改三级垫底，`KxTitleBar` 实现该接口 +
   `HostArea` 恒透明 + `PaintGradientSlice` 开放；`Kaleidoscope.UI.WinForms` 版本 1.13.1 → 1.13.2。
   详见库 `CHANGELOG.md` V1.14.5。

### 优化点 / 踩过的坑

- **垫底坐标系必须写对**：`Graphics` 是按钮局部坐标（裁剪区只有 `(0,0,w,h)`），
  必须把世界坐标平移回容器坐标才能画对位置。**原点用父链累加 `Left/Top`，不要用 `PointToScreen`**
  ——后者依赖窗口句柄，控件未显示时返回伪值（离屏探针实测恒 `(0,0)`，整组断言误报 FAIL），
  而 WinForms 的 `AutoScroll` 本就靠移动子控件实现，累加在滚动容器里同样正确。
  写反（`+origin` 平移 + 画 `(0,0,w,h)`）一个像素都不画，双缓冲未初始化内容就是
  **纯黑按钮**（实拍坐实，排查花了一轮）。
- **"融合"验证必须逐行取基准**：垂直渐变下每一行的背景色都不同，把多行混成一个众数基准
  会误报差 12 级（本轮实测踩过）；正确做法是"每个采样点各自与该 y 行的众数色比较"。
- **不要靠 `CopyFromScreen` 验证毛玻璃/渐变外的自绘控件**：本工程已有多处"截图假象"教训；
  本次融合验证用**真实屏幕截图 + 同一 y 上五点采样**，逐行 `maxdiff` 判定。
- **对比度判定阈值**：深色组按 WCAG 正文 4.5；蓝横幅白字 **3.15 判合规**
  （大字号粗体标题 WCAG 只要求 ≥3.0，且品牌蓝是用户定的语义色），不改。
- **`DrawToBitmap` 在浅色主题下画不出 TextBox 文字**，且不走 `Region` 裁剪 —— 目检以真实截屏为准。

### 验证

- Debug 构建零 error。
- **运行时复验（深色，坐标算法改成父链累加后重跑）**：从真实屏幕截图自动找两个图标按钮的
  品牌蓝墨迹包围盒（`x 2367..2423`、`y 14..29`）→ 反推 32px 壳矩形 → **按行**取背景基准
  （`y=8/22/36` 分别是 `53,53,56 / 47,47,50 / 41,41,44`）→ 圆外 6 点 `maxdiff = 0`，无纯黑块；
  纵向 `x=500` 渐变跨度 **53** 且单调；顶栏/显示区接缝 `d1=d2=d3=0`。
- 真实屏幕截图（2560×1400）五点采样（`左外侧 | 左按钮内 | 按钮间隙 | 右按钮内 | 右外侧`），
  `y = 8~44` 逐行 **maxdiff = 0**：浅色 `251,253,254 → 236,242,249`、深色 `55,55,59 → 38,38,40`，
  按钮区与标题栏完全连续，无色差方板、无黑块。
- 纵向渐变本体：深色顶栏 `y=4 → 54,54,58`、`y=44 → 38,38,40`（16 级），
  接业务条 `38,38,40`、再接 `37,37,38` 背景，三段无硬边；浅色同样成立。
- 回归：TestRunner ㊱ 组（顶栏渐变与深色可读性契约，含"自动垫底"子组）**39 通过 / 0 失败**；
  其中自动垫底子组断言 `KxTitleBar` 实现 `IKxBackdropProvider`、`KxBackdrop.FindProvider`
  跨 `HostArea` 找到标题栏、`HostArea.BackColor.A == 0`、**不设 `PadPainter`** 的离屏 `OnPaint`
  圆外像素等于该位置渐变且带方向性，并锁死宿主源码不再出现 `PadPainter =` 接线。
- 对比度探针（阈值 4.5）复跑：深色组每窗只剩蓝横幅白字 1 条（3.15，合规）；
  右上角状态灯 黄字 **7.76** / 红字 **6.12**；浅色组剩余均为既有历史外观（按"浅色零变化"口径保留）。
- 真实截图目检 12 个窗体/弹窗（设置 / 开发者模式 / 报表 / 点位表 / 目录树 / 窗口点位 /
  登录 / 授权 / 转盘 / S7 配置 / 补录 / 扫码提醒），除数字框白块箭头（WinForms 无解，已定案）外无残留。

## V3.0.5（2026-12-15）修复"窗口有拍照、有归档却不显示图" + 日志改 UTF-8 BOM（库唯一写入者）

> **来源**：① 用户查 12 月 14 日生产记录（型号 U171-A），发现 **1 号窗口没有图像**，
> 要求查明是软件问题还是上位机没收到 PLC 触发；② 用户反馈桌面上的 `运行日志_*.log`
> 打开是乱码，要求从**写入源头**改成 UTF-8 with BOM。
>
> **结论（有证据）**：窗口 1 = 上相机·点位 1，**PLC 触发与拍照全部正常**——
> 17:58:17.386 收到触发 → 18.002 相机回 `RT,00209,OK,...` → 18.049 归档成功 →
> 18.063 记 WARN"预览图加载失败（jpeg 半截）"。当天 19 次预览失败**全在上相机**、
> "归档副本解码失败"**0 次**，说明补发 Task 每次都解码成功、事件也发出了，
> 但随后被回退分支投递的 `null` 把刚显示的图清掉——**是软件缺陷，不是没触发**。

### 改动范围

1. **窗口不显示图（`Views/MainForm.cs`、`Services/ProductionCoordinator.cs`、`Models/WindowData.cs`）**
   - `DisplayImageAvailable` 事件签名加拍照序号：
     `Action<int, Image, bool>` → `Action<int, Image, bool, int>`（末位 `seqNo`）。
   - **守卫一：`null` 图一律不投递**。`OnInspectionFinished` 的回退分支原来在
     "预览图为空 → 读源文件/归档副本失败" 时仍 `BeginInvoke(ApplyResultImage, …, null)`，
     而 `ApplyResultImage` 无条件 `w.SetImage(thumb)`，等于用空图清窗口；
     现在解码失败直接 `return`，UI 直连分支也改成 `if (img != null) ApplyResultImage(...)`。
   - **守卫二：旧拍晚到的图丢弃**。`MainForm` 新增 `_windowShownSeq`（窗口号 → 已显示最大序号）：
     `ApplyResultImage` / `OnDisplayImageAvailable` 只在 `seqNo` 更大时落控件并记序号；
     小于等于的一律 `thumb?.Dispose()` 丢弃。`SubscribeCoordinatorEvents()` 开头清表。
   - **`_windowShownSeq` 刻意不在 `OnRoundStarted` 清空**——新一轮清图后，上一轮"补发晚到"的
     图仍在路上，必须留着旧序号才能挡住（清空等于放行）。
   - 协调器补发成功时补一条 Info 日志"归档图已补发显示（窗口N）"，让"图有没有补发到"
     以后能在日志里直接看到（旧实现被清掉时全程零日志，这是本次最难排查的地方）。

2. **日志编码与写入策略（库 `Kaleidoscope/Utils/LogHelper.cs` + 宿主 `IrisVision/Utils/LogHelper.cs`）**
   - **推翻 V2.18.2 的"常驻 StreamWriter"**：库改为**每条日志"打开-追写-关闭"**
     （`FileMode.Append` + `UTF8Encoding(true)` 自带 BOM、`FileShare.ReadWrite | FileShare.Delete`），
     写完立即释放句柄；日志按天分文件的规则不变。
   - **宿主 `Utils/LogHelper.cs` 重写为薄转发层**：只保留 `Info/Warn/Error/Error(string,Exception)`
     四个方法直接转给库；删除 `_lock`/`Dir`/`Write`/`LogAction` 接管/`File.AppendAllText`。
     263 处 `LogHelper.Info/Warn/Error` 调用点**一行未改**。
   - 库 `LogAction` 保留为"给其它宿主自定义出口"的通用能力，本工程不再设置。

### 为什么 / 优化点

- **为什么"常驻流"必须推翻**：常驻 `StreamWriter` 一直持有写句柄，软件运行期间记事本、
  PowerShell 的 `File.ReadAllLines`（默认只声明 `FileShare.Read`，不允许别人写）**根本打不开**
  ——现场想在软件运行中看日志就会报"文件被占用"。实测即使当天日志 0 字节、`ReadAllBytes`
  也照样抛 IOException；改成每条写完即关后，运行中读取正常。
- **为什么乱码要加 BOM**：三份现场日志实测是**严格 UTF-8、无 BOM**，文件本身没错；
  是读取端（记事本 / Windows PowerShell 5.1）默认按 ANSI（GBK）解释才显示乱码。
  在写入端加 BOM 是唯一"一次修好所有读取端"的办法（BOM 不影响 C# 读取、
  也不影响 `Get-Content -Encoding UTF8` 或 `ReadAllLines(..., UTF8)`）。
- **为什么单一写入者**：旧架构是"库有默认实现 + 宿主用 `LogAction` 接管"，两条路都能落盘、
  编码各写一套，改一处漏一处。现在写入只发生在库内一处，宿主只转发。
- **为什么用序号**：补发 Task 与回退 Task 是两条独立后台链路，谁先投递没有保证。
  单纯"null 不投递"能修掉本次症状，但挡不住"上一拍的图比这一拍晚到"（会把新图盖成旧图），
  序号守卫是第二道防线。

### 验证

- Debug 构建零 error；真实启动 14 秒后检查当天日志：`SIZE=3266 BOM=True LINES=25`，
  且**运行中** `[IO.File]::ReadAllLines` 成功（无共享冲突）。
- 新增 `TestRunner.TestLogAndDisplaySeq`（22 条断言，已登记进 `run-all.ps1` 的 `report` 模块）：
  真实写入（BOM / 写完立即读回 / 内容命中）+ `LogAction` 自定义出口能力 +
  四份源码锚点（库不再有常驻写手、宿主不再自建写盘、协调器事件带 seqNo、UI 守卫存在）。
- 按需模块 `-Module report` 全 PASS；全量 `run-all.ps1` 四层全绿
  （TestRunner 全 PASS、UI 探针 788 / 0 失败、冒烟两轮 OK）。

## V3.0.3（2026-12-14）【设置】按钮观感对齐 Windows 系统设置（库 V1.14.1 字体齿轮 + 宿主 32px）

> **来源**：用户给了 Windows 系统"设置"齿轮的截图（红框标注），要求标题栏那个"点了会转的齿轮"
> 就是这个样式。上一版（V3.0.2）复用的是库 V1.14.0 的手绘矢量齿轮——放大看仍能看出齿形偏细、
> 与系统图标不是同一张"脸"。本轮先升级子模块到库 V1.14.1 定稿的字体字形，再把宿主尺寸同步 32px。

### 改动范围

1. **库侧（子模块 V1.14.0 → V1.14.1，WinForms 程序集 1.13.0 → 1.13.1、WPF 2.10.0 → 2.10.1）**
   - 设置按钮字形定稿为 **`Segoe MDL2 Assets` U+E713 字体字形**（Windows 设置同款：
     粗环 + 8 枚宽方齿 + 中心轴孔），字号 16；`SettingsGlyphChar` / `SettingsGlyphFontFamily` /
     `SettingsGlyphFontSize` 三份常量进 `Shared/KxIconButtonCore.cs`，两栈同源。
   - `Shared/KxIconButtonCore.cs`：`SettingsButtonSide` 34 → 32、`SettingsButtonGlyphRatio=0.6`
     （只作字体绘制框占比）、新增 `HoverSpinDurationMs=220`；删除只为矢量 `IconSize`
     换算存在的 `SettingsButtonIconSize`。
   - WinForms `KxIconButton` 新增 `GlyphText` / `GlyphFontFamily` / `GlyphFontSize` 字体字形通道
     （`GraphicsPath.AddString` + `FillPath`，与矢量路径共用 `_iconAngle` 旋转通道；
     **不用 `DrawString`**——GDI+ 文本输出在非恒等世界变换下不绘制，旋转时图标会整枚消失）；
     新增 `HoverSpinDegrees` 悬停预转（默认 0 = 关闭）；点击 Spin 从当前实时角起转、
     落点齿位，悬停与点击两条动效交接不跳。
   - 两栈 `KxSettingsButton` 重写为字体字形：32px 壳 + E713/16px + `Spin` + 悬停 45°
     （8 齿一齿距）+ 无障碍名"设置"。
   - `Shared/KxIconGeometry.cs` 恢复为只有描边齿轮 `Gear` 一套口径（齿尖 10.2 / 齿根 7.5 /
     轴孔 2.8 / 8 齿 / 齿顶半角 7° / 齿侧半角 13° / 相位 -90°），只服务线性图标族；
     本轮中途试过的实心齿轮参数与 `BuildSolidGearPath()` 已全部撤除。

2. **宿主侧（本工程）**
   - `MainForm.cs`：`TitleIconButtonSide` 34 → 32（登录/设置两钮继续同高；DPI 缩放、
     品牌蓝配色、ToolTip/无障碍文案原样），相关注释改为 V1.14.1 字体齿轮口径。
   - `MainForm.Designer.cs`：`btnAbout.Size` 34×34 → 32×32，标题栏 44px 的注释同步
     （32px 圆上下各 6px）。
   - `btnAbout` 仍是 `KxSettingsButton` 预设，宿主**没有**手设
     `GlyphText`/`GlyphFontFamily`/`GlyphFontSize`/`HoverSpinDegrees`/`GlyphRatio`。

3. **测试**
   - `TestRunner` ㉚ 组：齿轮几何断言改 V1.14.1 常量表（path = 2 个子路径：
     轴孔整圆 + 闭式轮廓）＋只含 ASCII/无全角标点；设置预设契约改
     32 / 0.6 / E713 / `Segoe MDL2 Assets` / 16px / Spin / 悬停 45° / 无障碍名，
     删除 20.4 与 `Glyph==Gear`。
   - `UiProbe` ⑯ 组：②-补2 锁字体字形五项＋离屏墨迹；③-补 HostArea 宽 = 32+10+32、
     44px 栏内容纳 32px 按钮、按钮上下不出宿主区。
   - 全量 `run-all.ps1` 四层全绿：**1330 用例 + 788 探针 + 两轮冒烟，零失败**。

### 为什么 / 优化点

- **字形与系统一致**：E713 是 Windows 设置图标的字体轮廓，粗环/方齿/轴孔在小尺寸下比手绘
  矢量更"实"；私有区字形必须显式指定 `Segoe MDL2 Assets`，不能靠字体回退（回退不到就是方框）。
- **尺寸回到 32px**：与库预设、宿主旧版图标按钮同档；44px 栏里上下各留 6px，比 34px 更透气，
  也不与右侧最小化/全屏/关闭三钮抢视线。
- **动效连续**：悬停预转 45° = 一枚齿的距离（视觉"齿位不变、只转了一格"）；点击转整圈从当前
  角度起转，不会先跳回 0° 再转；点击期间悬停预转不插队，避免两条动画抢同一个旋转角。
- **一处维护两栈受益**：字形/字号/占比/尺寸全在库内核常量里，其它项目直接用
  `KxSettingsButton` 就是同款；宿主只保留位置、配色与无障碍文案。

### 验证

- 宿主 `IrisVision.csproj` Debug 构建零 error。
- 按需模块：`-Module lib-ui` 214 条、`-Module titlebar` 183 条全 PASS。
- 全量：构建 + **1330 用例 + 788 探针 + 两轮冒烟**全 PASS（约 57.5s）。
- 真实程序启动截图目检：齿轮为粗环 + 8 枚宽方齿 + 中心轴孔、品牌蓝，与 Windows 设置同款；
  与右侧系统钮比例协调（验证用进程已关闭）。

## V3.0.2（2026-12-14）【设置】齿轮按钮沉淀到库（`KxSettingsButton` 双栈 + 齿轮几何单源）

> **来源**：用户："把主界面那个点了齿轮会转的设置按钮放到库里，以后别的项目也能直接用，
> WinForms 和 WPF 都要有，公共的逻辑只写一份。"
> 该按钮此前只活在本工程 `MainForm` 里——`Glyph=Gear` + `ClickMotion=Spin` + 34px 壳 +
> `GlyphRatio=0.6` 四个参数靠手工赋值，别的项目想复用就得再抄一遍（抄漏任一项就退化：
> 漏动效=点了没反应、漏占比=齿轮贴圆边）。本轮把整套预设沉进库，两栈共用同一份数值。

### 改动范围

1. **库侧（子模块 `ThirdParty/kaleidoscope` V1.13.0 → V1.14.0，WinForms 程序集 1.12.0 → 1.13.0、
   WPF 程序集 2.9.0 → 2.10.0）**
   - 新增 `Kaleidoscope.UI/Shared/KxIconGeometry.cs`：24×24 网格图标几何**唯一事实来源**，
     零 UI 框架依赖。齿轮参数 = 外圈 8.4 / 轴孔 3 / 8 齿 8.6→10.9；
     `BuildGearPath()` 按参数生成矢量 path 文本供 WPF `Geometry.Parse` 使用
     （数值格式化必须 `InvariantCulture`——逗号小数点的区域会把 path 解析坏）。
   - `Shared/KxIconButtonCore.cs` 新增预设常量：`SettingsButtonSide=34`、
     `SettingsButtonGlyphRatio=0.6`、`SettingsButtonIconSize=20.4`。
   - 新增 `WinForms/KxSettingsButton.cs`（继承 `KxIconButton`，构造固定齿轮 + Spin + 34px + 0.6 +
     `AccessibleName="设置"`，覆盖 `DefaultSize` 为 34×34）。
   - 新增 `WPF/Views/KxSettingsButton.cs`（同参数；静态构造 `DefaultStyleKeyProperty.OverrideMetadata`；
     齿轮 `Geometry` 静态只读 + `Freeze()` 全类型共享一份）+ `Themes/Generic.xaml` 隐式样式。
   - `WinForms/KxIconGlyph.Gear` 改为读 `KxIconGeometry`（形状逐点零变化），此后改齿轮只改一处。

2. **宿主侧（本工程）**
   - `MainForm.Designer.cs`：`btnAbout` 字段类型 `KxIconButton` → `Kaleidoscope.UI.WinForms.KxSettingsButton`；
     删掉设计器里手设的 `Glyph` / `ClickMotion`，`Size` 由 28×28 改为预设的 34×34。
   - `MainForm.cs`：删掉 `btnAbout.GlyphRatio = TitleIconButtonGlyphRatio;`（预设已含 0.6）；
     `btnLogin` 仍按本类常量设 0.6，DPI 尺寸计算、品牌蓝配色、ToolTip/无障碍文案一律原样保留。
   - 两个标题栏常量补注释说明"V3.0.2 起与库内预设同值，改尺寸要两处一起改"。

3. **测试脚本（按需分模块跑，用户新诉求"小改动别每次全量"）**
   - `TestRunner.cs` / `UiProbe.cs`：`Main` 收 `--only=方法名,...` 参数；`RunAll()` 每行改成
     `if (Want("方法名")) TestXxx();`。**防呆**：传了 `--only` 却一个都没命中 → 退出码 2
     （不允许"0 条用例 + 全绿"的假象）。两者都顺手加了耗时统计。
   - `run-all.ps1`：新增 `-Module <别名>` / `-Only <方法名>` / `-Layers build,tests,...` / `-List`。
     **12 个模块别名**（`lib-ui`/`titlebar`/`frost-dialog`/`point-config`/`settings`/`report`/`plc`/
     `scan`/`camera`/`auth`/`config`/`theme-i18n`）把"改了哪儿"映射成"跑哪些组"；
     `-Only` 的方法名自动按源码分流到用例层/探针层；`-List` 从源码正则抓 `Want("...")` 现列清单，
     模块表里写错/改名的名字**启动即报错**（不让模块表腐烂成静默少跑一层）。
     **按需模式默认不跑冒烟**（要起真实 exe 两轮），只有显式 `-Layers ...,smoke` 才跑。
   - `tests.ps1` / `uitests.ps1`：新增 `-Only` 透传（`--only=`），单独调用也能按需跑。
   - `UiProbe` ⑪ 组修一处**脆弱断言**：原来在断言那一刻才读 `Screen.FromPoint(Cursor.Position)`，
     而测试期间光标会被临时移动（同文件另有移动光标再恢复的用例）、人工也可能动鼠标，双屏机器上
     两时刻光标分处不同屏 → 假失败（本机实测坐实，与产品代码无关）。改为**构造前记录一次屏幕快照**
     再比对，语义仍是"遮罩覆盖构造时鼠标所在屏"。

### 为什么 / 优化点

- **一处实现、三个受益**：库是跨项目共用的（HJVision / RFIDPostPro 等），齿轮预设进库后
  新宿主只需 `new KxSettingsButton()` 再放进标题栏，颜色仍由宿主按主题赋（库不绑宿主主题类型）。
- **形状与参数都不再各写一套**：`Shared/KxIconGeometry.cs` 同时被 WinForms 与 WPF 的 csproj
  `<Compile Link>` 链接，齿轮坐标只有一份；两栈实测几何包围盒均为 `(1.1, 1.1, 21.8, 21.8)`。
- **宿主零观感变化**：四项参数与改造前逐项等价（34 / 0.6 / Gear / Spin），现场看到的就是原来那个按钮。
- **验证成本随改动规模走**：全量一轮几分钟（1320 用例 + 784 探针 + 两轮冒烟），而改一个按钮
  只需 `-Module lib-ui` 几秒出结果；同时用"名字必须命中"和"模块表存在性校验"两道防呆守住
  "按需跑 = 真跑了相关组"，而不是退化成"什么都没跑也全绿"。
- **脆弱断言不留给运气**：`UiProbe` 那条遮罩断言的根因与本次功能无关，但它在双屏机器上必然
  偶发失败——顺手把"两时刻同屏"的隐含前提改成显式快照，回归结果是确定的。

### 验证

- 库双栈四目标构建零 error（WinForms `net472`+`net8.0-windows`、WPF `net472`+`net8.0-windows`）。
- 库侧临时 STA 探针实测：两栈壳 34×34、`ClickMotion=Spin`、图标包围盒一致；WPF `IconSize=20.4`、
  `Icon.IsFrozen=True`。
- 宿主 `run-all.ps1` 四层全绿：**TestRunner 1320 条 + UiProbe 784 条 + 两轮冒烟，零失败**。
- 按需模式实跑验证：`-Only TestIconGlyphPaths`（86 条 / 0.2s）、`-Only TestPointWheelForm`
  （134 条 / 1.0s）、`-Module theme-i18n`（75 条 / 0.4s）均只跑目标组；拼错名字时
  `run-all.ps1` 退出码 1、`tests.ps1 -Only TestTypoName` 退出码 2（两道防呆都实测生效）。
- 新增断言：TestRunner ㉚ 组锁齿轮几何表与 path 形态（8 个齿/ASCII only/InvariantCulture）
  + 预设常量与 `KxSettingsButton` 五项契约；UiProbe ⑯ 组锁预设按钮真实控件（尺寸/图标/动效/占比/
  无障碍名/离屏墨迹/Spin 不抛异常）+ 宿主源码防回退（类型已是库预设、不再手设
  `Glyph`/`ClickMotion`/`GlyphRatio`）。

## V3.0.1（2026-12-14）日期时间选择复用库 KxDateTimePicker（删宿主自研三件套）

> **来源**：用户"更新下库的版本，我新封装了日期时间选择的控件，复用过来"。
> 子模块 `ThirdParty/kaleidoscope` 由 `c0509cd`（V1.10.5）快进到 `4cadf77`（V1.13.0），
> 其中 V1.12.0 / V1.13.0 新增并打磨了跨栈日期时间选择控件 `KxDateTimePicker`
> （点整框弹"日历 + 真实双针时钟表盘"卡片）。本工程 V2.18.60~62 曾自研过同一套能力
> （`Utils/DtpClickAnywhere` + `Controls/DateTimePickerPopup` + `Controls/ClockDial`），
> 本轮**全部删除、改用库控件**——同一能力只留一处实现。

### 改动范围

1. **子模块升级（`ThirdParty/kaleidoscope` V1.10.5 → V1.13.0）**
   - **V1.11.1**：新增 `Kaleidoscope.Reporting`（Excel 多色高亮，依赖 EPPlus）——**本工程不引用**，
     已核对 `bin\Debug` 无 `EPPlus.dll` / `Kaleidoscope.Reporting.dll`（本工程只引 Core / Stores /
     Security / Hsl / UI.WinForms 五层）；同版本 `KxIconButton` 新增 `ShowFocusRing`（默认 true，宿主未用）。
   - **V1.11.2**：`KxIconButtonCore.DefaultGlyphRatio` 0.5 → **0.75**（24px 圆壳里 12px 图标视觉太小）。
     本工程主界面【登录】【设置】两钮 **显式设 0.6**（V2.18.65 观感口径），故宿主观感不变；
     回归断言按库真实默认值同步（见"验证"）。
   - **V1.12.0 / V1.13.0**：新增 `KxDateTimePicker`（WinForms + WPF 双栈，公共层
     `Shared/KxDateTimePickerLayout` / `KxClockDialCore` / `KxCalendarGridCore` 两栈链接同一份源文件）。
     表盘为**真实双针时钟**（一组 1~12 数字 + 60 刻度、时针短分针长、两根直接拖着走、
     转一圈翻上午/下午）、**去掉【完成】键**（选择即生效）、底部【今天】【现在】改圆角自绘按钮。

2. **报表窗两个日期框换成库控件（`IrisVision/Views/ReportForm.cs`）**
   - `_dtpFrom` / `_dtpTo` 由原生 `DateTimePicker` 改为 `Kaleidoscope.UI.WinForms.KxDateTimePicker`：
     点**整框**都弹卡片（日历 + 时钟），不再"只有右侧 17px 小箭头能展开"、也不再"只能选日期、
     时间要另外敲"。
   - 筛选条是紧凑工具条，显式覆盖库默认尺寸：`Width = 155`（库默认 190）、`Height = 30`；
     `DisplayFormat = "yyyy-MM-dd HH:mm"`、`AccentColor = AppTheme.PrimaryBlue`
     （库默认强调色是靛青 #6366F1，与品牌蓝 (52,152,219) 不同，必须显式给）。
   - `KxDateTimePicker.Value` 是 `DateTime?`（未选 = 空、显示占位文案），查询处补空值兜底：
     起始 `?? DateTime.Today.AddDays(-1)`、结束 `?? DateTime.Now` 后再 `AddMinutes(1)`/`AddMilliseconds(-1)`
     （结束时间仍取"该分钟内"的语义，与原实现一致）。
   - `LayoutFilterRow` 整行垂直居中时，日期框高度回退值 23（原生 DTM 的实际高）改为 **30**（库控件按设定高）。
   - `ApplyLanguage` 补两框 `PlaceholderText` 中英双语。

3. **删除宿主自研三件套**（均只在报表窗用过，替换后无残留引用）
   - `IrisVision/Utils/DtpClickAnywhere.cs`（`NativeWindow` 子类化吞 `WM_LBUTTONDOWN`）
   - `IrisVision/Controls/DateTimePickerPopup.cs`（日历 + 时钟卡片）
   - `IrisVision/Controls/ClockDial.cs`（圆形表盘）
   - `IrisVision.csproj` 三条 `<Compile Include>` 同步删除（老式工程必须显式删，否则构建报文件不存在），
     原位置留 V3.0.1 说明注释指向库控件。

4. **主题桥接（`IrisVision/Utils/AppTheme.cs`）**
   - 新增私有 `SyncKxThemeTokens()`，内部只做 `KxThemeTokens.SetIsDark(IsDark)`；
     在**静态构造**与 `Theme` setter 内、`ThemeChanged` 广播**之前**各调一次。
   - 原因：`AppTheme.ApplyTo` 会**跳过 `Kaleidoscope.UI.WinForms` 命名空间**（库控件不被自动上色），
     库控件配色统一取静态色板 `KxThemeTokens`——少这一跳，深色主题下报表窗日期框仍保持"浅底深字"。

### 为什么 / 优化点

- **一套实现**：日期时间选择的能力归库统一维护，本工程只做"给尺寸、给强调色、给占位文案"三件事；
  今后其它宿主（HJVision / RFIDPostPro）吃同一份，改一次三处受益，不会再出现"各修各的 bug"。
- **交互升级**：旧自研表盘是"内外双环 24 数字 + 单针"，当时就因太挤改成"只显示当前环 12 个数字"
  （V2.18.62）；库版是真实双针时钟——只有一组 1~12、两根针同时显示、直接拖，上午/下午靠转一圈表达，
  观感与操作都更贴直觉。
- **少 3 个文件、少一份子类化**：旧实现要给原生 DTM 打 `NativeWindow` 补丁才能让"点文字区"也弹卡片；
  库控件本身就是自绘 `Control`，点哪儿都弹，天然没有"箭头弹原生月历 + 文字区弹新卡片"两套面板并存的坑。
- **主题一致**：日期框现在跟随 `KxThemeTokens`，与其它库控件（胶囊输入框 / 下拉 / 标题栏）同源换肤。

### 验证

- 宿主构建 0 error；`run-all.ps1` 四层全绿：构建 → 回归用例 **1304 条** → UI 探针 **773 条** →
  进程冒烟两轮（`[SMOKE-OK]`）。
- 新增 **㉞ 组 27 条**（TestRunner）：三个自研类已不在程序集 / 库控件契约（`Value` 为 `DateTime?`、
  `TogglePopup`/`ClosePopup`/`IsPopupOpen`、外观五项）/ 弹层布局常量自洽（卡宽卡高公式、按钮组右缘贴齐、
  双列等宽、默认 190×40）/ 表盘纯函数（时针分针角度、12 小时制与上下午文案、键盘步进循环、取模钳位）/
  主题桥接行为（切深/浅色后 `KxThemeTokens.IsDark` 跟随、`SetIsDark` 幂等不递增版本号）/
  源码与 csproj 防回退（字段声明为库类型、两处 `new`、csproj 无旧 Compile、三文件确实不在磁盘）。
- 新增 UiProbe **V3.0.1 段**：两个日期框的真实类型 / 显示格式 / 初值 / 强调色 / 占位文案；
  调 `TogglePopup` 后按 `ClientSize == CardWidth × CardHeight` 认卡片窗口并断言内部控件两两不重叠、
  都在卡片内，`ClosePopup` 收起；深/浅主题切换后库色板同步（`finally` 恢复原主题）。
- 既有断言按库的真实变更同步（**不是为了让测试变绿而改断言**）：
  `KxIconButtonCore.DefaultGlyphRatio` 0.5 → **0.75**（TestRunner ⑯ 组 2 条 + UiProbe ⑯ 组 1 条，
  注释注明依据库 CHANGELOG V1.11.2；宿主两钮显式 0.6 的那条断言原样保留）。

## V3.0.0（2026-12-12）首个正式发布：窗口化圆角 + 弹窗毛玻璃覆盖全窗 + S7 配置窗简化 + Z121 点位精简/窗口禁用按型号

> **版本说明**：按发布要求将版本号由 V2.18.x 提升为 V3.0.0，作为首个正式 Release（tag `v3.0.0`，
> 混淆发布包 `IrisVision_3.0.0_release.zip`）对外发布。
> **本轮不做旧配置兼容**（项目尚未上线，用户要求"改就改干净改彻底"）：`display.windowEnabled`
> 全局字段与其迁移逻辑已彻底删除，窗口禁用改为按产品型号存 `display.windowPointMaps[].enabled`；
> 旧 json 里残留的 `windowEnabled` 键会被 Newtonsoft 直接忽略，不影响启动。
>
> 用户先后提五条：① 主窗口在窗口化（非最大化）状态下四角也要圆角；
> ② "设置 → 图片存储结构"这类二级弹窗打开时，毛玻璃只糊住中间一块、右侧整片留白；
> ③ `S7-300 / MES 中转配置` 弹窗太杂，要求简化；
> ④ Z121 系列点位表里有若干"没有程序号"的点位，要求从点位表里清掉；
> ⑤ 窗口禁用要跟随产品型号，不同型号各存一份。五条都在本轮落地。

### 改动范围

1. **主窗体窗口化圆角（`UiRound` 新增唯一入口）**
   - `UiRound` 新增 `WindowCornerRadius = 12` 与 `ApplyWindowCorners(Form, Func<bool> isMaximized, int radius)`：
     窗口化时按圆角路径建 `Region`（DPI 按物理像素建路径再缩回逻辑坐标），**最大化时把
     `Region` 置 `null`**（贴边直角，带圆角会露出桌面四角、像没铺满）。
   - 返回重建委托：内部缓存 (宽, 高, 是否最大化, 半径)，拖动/重复调用零成本；
     另挂 `Shown` + `Resize` 兜底（DPI 变化、Aero Snap 都能跟随）。
   - `MainForm` 接入 `_rebuildWindowCorners`，在 `MaximizeToWorkArea` / `RestoreWindowed` /
     `SyncMaximizedState` 末尾**各显式调一次**——`Bounds = 工作区` 触发的 Resize 回调里
     "是否最大化"字段还是旧值，只靠 Resize 会漏一拍（最大化残留圆角 / 还原没圆角）。
   - 宿主仍遵守"圆角统一走 `UiRound`、不直接调库"的既有约定。

2. **多级弹窗毛玻璃覆盖整个应用窗口（库 Kx V1.10.5）**
   - 根因：V2.18.69 起遮罩只覆盖"宿主窗口 ∪ 弹窗矩形"，而二级弹窗的 `Owner` 是上一级弹窗
     （更外层才是遮罩），直接拿它算就只糊住一级弹窗那一小块。
   - 库 `KxFrostForm` 新增公共静态 `ResolveRootForm(Form)`：沿 `Form.Owner` 链上溯到最外层
     应用主窗（32 层防环）；**链末端落在 `KxFrostForm` 遮罩上时返回 `null`**——遮罩可能停在
     `-32000` 离场哨兵位，拿它算覆盖矩形会得到屏幕外怪矩形，调用方必须退回"按传入宿主原样算"。
   - `KxFrostDialog` 新增 `ResolveHostForm(IWin32Window)`：先按既有口径解析直接宿主
     （`owner as Form ?? (owner as Control)?.FindForm()`，UiProbe 反射锚点依赖该字符串），
     再上溯；`ResolveScreen` / `ResolveCoverBounds` / `overlay.Owner` 全部改用上溯后的 `hostForm`。
   - `PointWheelForm` 自己算覆盖矩形，同步上溯（否则同级弹窗同样只糊局部）。

3. **S7 中转配置窗简化（纯界面，零契约改动）**
   - 布局重排为**信息分层**：基础区（日常要改）= 3 个开关一行 + 连接（IP/CPU/DB）+ 数据地址
     （条码偏移/判定偏移/条码最大长度）+ 判定（结果发送/超长兜底）；其余 14 个低频项
     （机架/槽位/超时/两个周期/布尔字节偏移/4 个位号）收进【高级设置】折叠区，默认收起。
   - 原"DB1 地址（已实测 D4200=DBB4200…）"长句标题删掉，改为三个短组标题（连接/数据地址/判定），
     原技术解读全部保留在各自 ToolTip 里；底部两行长说明压成一行
     "Barcord = String[18] · Result = REAL 4B 大端 · 布尔按位写"。
   - **零契约改动**：21 个配置字段仍在、控件 `Name` 全部保留、区间/校验/`OnOk` 收集与落盘口径
     一字未动（隐藏控件照样读 `Value`，`LoadFromConfig` 照常填全部控件）——只翻 `Visible`
     与两态坐标/客户区高度。展开态是设计器唯一布局事实来源；两态坐标在
     `UiLayout.FitDialog` 缩放完成后现记，0.8~1.25 任何档位都精确落位。

4. **Z121 系列点位表精简（移除无程序点位）**
   - `CameraConfig.DefaultCameras()`：Z121-A/C 上相机 18 → **13** 条（移除点位 12/14/15/16/17）、
     Z121-B 上相机 18 → **12** 条（再移除点位 8）；下相机 Z121 1~3 不动，**U171-A 完全不动**。
   - `ConfigStore.ApplyDefaults` 新增 `RemoveZ121NonShootingStations`（在 `FixZ121BStation18`
     之后、`EnsureWindowPointMaps` 之前）：按"型号 + 点位号 + 旧默认程序号"三者精确匹配删除，
     现场手工改过程序号的条目一律不动、二次调用幂等——已部署的配置加载时自动精简。
   - 删完由 `EnsureWindowPointMaps` 按新点位数重算窗口总数：Z121-A/C = 13+3=16、Z121-B = 12+3=15
     （再叠加各自 `extraWindows`）；U171-A 仍 21。点位号本身保留原值、不重排，
     存图点位与 PLC 请求点位号都不受影响。

5. **窗口禁用按产品型号存储（唯一存储 = `ModelWindowPointMap.Enabled`）**
   - `AppConfig.ModelWindowPointMap` 新增 `Enabled`（`List<bool>`，与 Points 同长），并新增纯函数
     `DisplayConfig.ResolveWindowEnabled(maps, model, windowCount)`：型号表优先 → 无表/空=全 true，
     不足补 true、超长截断（窗口数会因增加窗口/点位增删变化，严格相等会让刚禁用的窗口整列失效）。
   - **旧全局 `DisplayConfig.WindowEnabled` 与其迁移/对齐逻辑全部删除**（用户明确"项目没上线、
     不用考虑兼容"）：`WindowPointForm` 构造不再收全局启用列表；主窗体建窗、协调器跳过判定、
     设置页预览统一走 `ResolveWindowEnabled`。
   - `WindowPointForm` 改为按型号编辑副本 `_enabledEdits` + `_enabledTouched`：切型号换指向
     （A 的禁用不串到 B），点【确定】只写"真正按过启用圆钮"的型号（只切型号看一眼不改配置，
     与 `_extraTouched` 同一口径）；从未编辑的型号不凭空写 `enabled` 数组。
   - 语义不变：`Enabled=false` 的窗口在主界面**不建控件**（紧凑排列、窗口编号保留不重排），
     协调器对该点位直接写结果 3，空窗口不能禁用。

6. **发布包口径（`build-obfuscated.ps1`）**
   - 产物重命名：`bin\IrisVision_{版本号}_obfuscated.zip` → **`IrisVision_{版本号}_release.zip`**
     （面向客户的正式发布包名，不再暴露"混淆"字样）。
   - **发布包不再包含 `Mapping.txt`**：原名↔混淆名对照表只留在混淆目录 `bin\Obfuscated\` 内部
     排查崩溃栈用，外发会让反编译者少走一大截弯路。混淆目录本身仍保留该文件。

### 为什么

- 主窗体是无边框 + 自绘标题栏（V2.18.64），窗口化时四角直角在浅色桌面上很生硬；
  而最大化必须直角贴边，所以圆角要跟"是否最大化"联动，不能静态裁一次。
- 毛玻璃的用户心智是"弹窗把整个软件压暗、聚焦当前对话框"；只糊一级弹窗那一块，
  页面其它区域照旧清晰，视觉上像"遮罩破了"，且二级弹窗（图片存储结构/点位表/转盘）都是
  高频入口，必须一次修干净。
- S7 弹窗的 21 项里现场日常只会动 5~7 项，其余是"开通调试时定一次、之后基本不动"的参数；
  全部平铺会让操作员每次打开都要重新扫一遍，容易改错偏移。
- Z121 点位表里的 12/14/15/16/17（及 B 的 8）现场不接相机程序（程序号为空/无意义），
  留着会白占窗口，也会让"应检点位集合"永远凑不满（S7 Aggregate 结算卡住）；
  从默认表清掉后窗口数与实际检测点一致。
- 窗口禁用原先是全局一份，换型号后"这个型号停用的点位"会串到别的型号；改为按型号存储后，
  各型号的点位/窗口/禁用状态完全隔离，换型即换整套配置。

### 优化点 / 回归

- UiProbe 新增 **45 条**（737 → **782**）：
  - ⑮-b 主窗体圆角 11 条：窗口化 Region 非空且四角采样点落在 Region 外、中心点仍可见、
    最大化 Region 为 null、还原重建、重复 rebuild 幂等，加大 MainForm 源码防回退
    （走 `UiRound.ApplyWindowCorners` 入口 + 三处状态方法各调一次 rebuild）；
  - ⑨-f 宿主上溯 9 条：`ResolveRootForm` 的 null/单层/多级/无 Owner/穿两层遮罩/末端是遮罩
    六种链语义，加 `KxFrostDialog` 源码断言（`ResolveHostForm` + 覆盖矩形/owner 用上溯结果）、
    `PointWheelForm` 上溯防回退；
  - S7 折叠 14 条：默认收起、21 个控件 Name 契约一个不少、收起态高级项不可见/基础项可见、
    折叠条 ▸/▾ 前缀、两态高度互逆、展开后不出工作区；
  - ⑱ 窗口启用按型号 11 条：构造签名不再有全局启用列表、初始值取当前型号、切型号换指向
    （型号间不串）、无启用表=全启用、切回原样恢复、只切型号不写配置、从未编辑的型号不被
    凭空写入、真正动过圆钮的型号才写回、没动过的型号保持原值。
- 目检：S7 窗两态（1366×768 1.25 倍下单屏 950×645 收起 → 501 客户区高）截图确认无重叠/裁字，
  底部按钮与原版一致（取消左、确定右）。
- TestRunner 新增 **8 条**（1269 → **1277**）：`ResolveWindowEnabled` 五条（型号表命中 / 无表
  全启用 / 不足补 true / 超长截断 / 空列表兜底）+ `EnsureWindowPointMaps` 型号 Enabled 对齐
  三条（补到窗口数并保留禁用位 / 超长截断 / 空不凭空写数组）；另同步 Z121 点位表（A/C 上 13 条、
  B 上 12 条、下相机各 3 条）与迁移组断言、json 断言改为含 `enabled` 且不含 `windowEnabled`。
- `run-all` 三层全绿（构建 → 1277 → 782 → 两轮冒烟）。

## V2.18.72（2026-12-12）文档·README 门户化重写（精简 + 架构图，无功能变化）

> 用户反馈：README 内容冗长、大量版本演进叙事，且缺少架构图。本次只改文档，
> 不动任何代码、配置与运行时行为。

### 改动范围

1. **README 重写（717 行 → 329 行）**
   - 删除逐版本修复叙事（V2.18.x 的历史细节本就记录在 CHANGELOG 与 AGENTS.md），
     README 只描述"当前是什么样"；
   - 可配置项从"逐字段大表"压缩为「配置段总览表 + 四条通讯硬约定」，
     逐字段说明（默认值/取值/边界）指向 `docs/IrisVision.md` 第二~七部分；
   - 修正两处过时测试数字（1084/136、1071/513 → 当前 **1269 条回归 + 737 条 UI 探针**）；
   - 文档中心补齐 `docs/MES对接说明.md`、`docs/S7-300_MES中转_上位机二次开发指南.md`。
2. **新增两张 mermaid 架构图（GitHub 原生渲染）**
   - 现场数据流：汇川 PLC / 两台相机 / 扫码枪 / S7-300 / MES 与上位机的通讯关系与数据走向；
   - 软件分层：界面层 → 业务编排 → 通讯层 → 存储与配置的单向依赖。
3. **保留**：12 张界面截图图墙、快速开始四条命令、30 秒生产流程与三拍握手图、
   设备对表、型号矩阵、发布流程、目录结构、接手开发者约定。

### 为什么

- README 是对外门户，应让第一次见的人 5 秒内知道"这是什么、怎么跑、看哪份手册"；
  版本演进与逐字段细节属于内部文档，放在 README 里会淹没主线；
- 架构图能一眼看清"谁是主站、图从哪条链路进、SN/判定走哪条链路出"，比纯文字分层直观。

## V2.18.71（2026-12-12）修复混淆版点【点位表…】崩溃（下拉成员名反射）

> 现场反馈：发布包（混淆版）在「窗口/点位与相机程序配置」弹窗里点【点位表…】，
> 立刻弹未处理异常：`System.ArgumentException: 不存在名为 Display 的字段。`
> 覆盖在 `System.Windows.Forms.DataGridViewComboBoxCell.InitializeDisplayMemberPropertyDescriptor`
> ——**Debug 版一切正常，只有混淆后的发布版才复现**。

### 改动范围

1. **根因（混淆改属性名，编译期字符串不跟着改）**
   - `PointTableForm` 两个下拉列原先用「`List<自定义类>` + `DisplayMember = "属性名"`」绑定：
     相机列 `List<CamOption>` 配 `"Display"/"Id"`，程序号列 `List<ProgOption>` 配 `"Text"/"Value"`。
     `DisplayMember`/`ValueMember` 只能填字符串，DataGridView 内部会用 `PropertyDescriptor`
     **按这个名字反射数据源元素类型的属性**。
   - 发布版过 Obfuscar 时，私有嵌套类的属性名被改名（实测类名成 `a.H`、属性名成 `a/b/c`），
     而字符串 `"Display"` 是编译期常量不会变 → 反射找不到成员即抛异常。
   - `Obfuscar` 的 `HideStrings=false`（V2.18.10 事故后固定）正是"字符串不变"的保证，
     所以**这个坑不会因混淆配置变化而自愈**。

2. **修法（根治，不依赖混淆器行为）**
   - `PointTableForm.BindColumns()` 两个下拉列的数据源改 **`DataTable`**：
     相机列建 `Id`(int)/`Display`(string) 两列，程序号列建 `Value`(int)/`Text`(string) 两列，
     `DisplayMember`/`ValueMember` 指向**DataTable 的列名**——列名是运行期数据
     （`Columns.Add("Id", …)` 现建），**不参与类型成员反射**，混淆对它零影响。
   - 删除 `ProgOption` 类；`CamOption` 降级为纯内存载体（构造时填 DataTable 用），
     并在类注释与 `BindColumns` 注释里写明"绝不要直接当 DataGridViewComboBoxColumn 的数据源"。
   - 不采用 `[Obfuscation(Exclude=true)]` / `obfuscar.xml` 的 `SkipType`：那依赖混淆器配置，
     将来新代码容易忘；`DataTable` 从根上免疫，且与"Models 命名空间必须跳过"那条红线互不干扰。
   - 已排查同类隐患：主工程 `DataPropertyName` 0 处、`DisplayMember`/`ValueMember` 仅本文件两处、
     无 `PropertyGrid`、`DataSource = List<T>` 仅原两行；其余 `KxPillComboBox` 都塞字符串项。

3. **新增发布前守门：混淆产物反射探针（`scripts/PointTableProbe.cs`）**
   - 加到 `.opencode/skills/irisvision-test/scripts/run-e2e-obf.ps1` 的**第 0 步**：
     编译探针 → 加载被测目录里真实的 `IrisVision.exe` → 按**构造签名**（签名不受混淆影响）
     找到被改名的点位表窗体 → 传入 2 台相机 + 3 个点位**真实构造**一遍 →
     再反射校验两个下拉列"数据源是 DataTable、成员名指向真实列"的契约。
   - 结果写 UTF-8 日志文件（首行 `PROBE-PASS`/`PROBE-FAIL`），调用方读文件判定，
     不受控制台代码页影响（中文异常消息走管道会乱码误判）；失败**阻断发布**，耗时约 0.5s。
   - **为什么必须单独一层**：e2e 全链路走 PLC/相机/报表，**根本不会打开这个弹窗**——
     V2.18.70 就是这么漏掉的（e2e 35 条全 PASS，现场一点按钮就崩）。
     实测对 V2.18.70 混淆产物：探针 `PROBE-FAIL` + 与现场完全一致的堆栈（`a.H` 即点位表窗体）。

4. **回归锁（TestRunner ㉝ 组 15 条 + tests.ps1 加 `/r:System.Data.dll`）**
   - 行为级：真实构造点位表窗体（**点位非空**才会走 `grid.Rows.Add`，空表构造成功说明不了问题）；
   - 契约级：两个下拉列数据源必须是 `DataTable`，`ValueMember` 指向的列必须存在，
     行数=3、相机候选=2、程序号候选=129（【不切换】+ 0~127）；
   - 源码级：白名单（只允许 `PointTableForm.cs` 出现 `DisplayMember`/`ValueMember` 字符串绑定），
     且该文件 `DataSource` 右值只能是 `new DataTable()` 或由它赋过值的变量——
     将来谁改回 `List<自定义类>` 会立刻 FAIL 并提示先读 `BindColumns` 注释。

### 优化点

- 混淆版该弹窗从"点了就崩"恢复可用；下拉值与显示文字语义不变（相机按 CameraId、
  程序号 -1=不切换、0~127 合法）。
- 发布链多了一道**秒级**守门，覆盖"Debug 全绿、混淆才炸"这类最难在开发期发现的问题；
  探针按签名定位、不写死混淆后的类名，混淆策略调整也不失效。
- 已同步 `AGENTS.md` 混淆红线（`DisplayMember`/`ValueMember`/`DataPropertyName` 只许绑
  DataTable 列名或 BCL 类型成员）、`docs/IrisVision.md` 第八部分、`README.md` 版本/用例数。

## V2.18.70（2026-12-12）弹窗不占任务栏 + 切回应用弹窗回前台（两栈共享策略）+ Z121-B 点位 18 程序号修正

> 用户反馈："弹窗打开时任务栏多一个图标"；"从别的软件切回来，弹窗不在前台了"；
> 另指出型号 **Z121-B** 有一处写错——**点位 18 应为相机程序号 P024**（旧预置写成 P027）。

### 改动范围

1. **新增跨栈共享策略 `Kaleidoscope.UI/Shared/KxDialogWindowPolicy.cs`（库 V1.10.4 / WPF V2.7.4）**
   - 零 UI 框架依赖（命名空间 `Kaleidoscope.UI`，不引 `System.Drawing` / `System.Windows` /
     `System.Windows.Forms`；几何用自带的整数结构 `KxRect`），与 `Shared/KxFrostCore.cs`、
     `Shared/KxIconButtonCore.cs` 同一范式；两个库 csproj 用 `<Compile Link>` 链接**同一份源文件**，
     改一处两栈同时生效。
   - `KxStartPosition` 对应物 `KxDialogStartPosition`（`Default`/`Manual`/`CenterScreen`/`CenterOwner`）；
     常量 `DialogShowsInTaskbar = false`（任务栏只留主窗一个图标）、`OffscreenOffset = -32000`
     （最小化离场哨兵，从 WinForms 侧下沉）。
   - `KxRect`：`Right`/`Bottom`/`IsEmpty`/`Empty`、`Union`（**任一为空直接返回另一个**，不把原点
     算进并集）、`Intersect`（不重叠/相邻边返回 `Empty`）、`CenteredIn`。
   - 纯函数四件套：`ResolveDialogBounds`（按定位语义求弹窗最终矩形，宽高 ≤0 钳为 1）、
     `ResolveCoverBounds`（owner ∪ 弹窗 → 夹进屏幕；算不出返回 `Empty` 由调用方退回全屏旧行为）、
     `ResolveOverlayBounds`（最小化移屏幕外、尺寸不变）。

2. **WinForms 侧接入（`KxFrostDialog` / `KxFrostForm`）**
   - `KxFrostDialog.ShowDialog` **两处**都给弹窗设
     `dialog.ShowInTaskbar = KxDialogWindowPolicy.DialogShowsInTaskbar`：正常毛玻璃路径 +
     `FrostOverlayEnabled=false` 的原生早退路径（没有遮罩也要守住口径）。
   - **遮罩挂宿主 Form 当 owner**：`overlay.Owner = hostForm`（`owner as Form ??
     (owner as Control)?.FindForm()`，句柄未建/已释放的宿主跳过）。Win32 owned window 语义：
     主窗被激活（点任务栏图标/Alt+Tab）时 owned 遮罩自动回到主窗上方，遮罩上的模态弹窗又恒在
     遮罩上方——**"切回本软件，弹窗仍在最前面"**；**不靠 TopMost**（会压住任务栏/其它应用、
     截图工具拿不到焦点，V2.18.69 已定的红线）。
   - `KxFrostDialog.ResolveCoverBounds` 与 `SyncOverlayBounds` 的几何公式改为调用共享层纯函数
     （WinForms 侧只留 `Rectangle ↔ KxRect` 转换与 `StartPosition` 枚举映射）；
     `KxFrostForm` 的屏幕外哨兵改引用 `KxDialogWindowPolicy.OffscreenOffset`（数值不变）。

3. **WPF 侧同步整改（`KxShellDefaults` / `ChromeDialogWindow`）**
   - `KxShellDefaults.ShowInTaskbar` 缺省值改为 `KxDialogWindowPolicy.DialogShowsInTaskbar`：
     弹窗不再进任务栏。HJVision 原本就显式设 false（行为零变化），CureLine 从"进任务栏"
     变为"只留主窗"——正是本次要求的口径。
   - 新增 `KxShellDefaults.AttachDialogOwner`（缺省 `true`）；`ChromeDialogWindow` 构造末尾调
     `AttachOwnerToMainWindow()`：仅在 `Owner == null` 时补挂 `Application.Current.MainWindow`
     （宿主显式指定的 owner 优先），主窗就是自己/尚未 Loaded/独立 harness 无 Application 时静默跳过。
   - 主窗 `ChromeBorderlessWindow` 不改（那是主窗，本来就该进任务栏）。

4. **Z121-B 点位 18 程序号修正（`AppConfig.DefaultCameras` + `ConfigStore.FixZ121BStation18`）**
   - 默认预置表：上相机 **Z121-B 点位 18 = P024**（与点位 13~17 同程序）；
     **Z121-A / Z121-C 保持 P027**（客户只指出 B 一处），其余 17 条不动。
   - 已部署配置自动迁移 `FixZ121BStation18`（`ApplyDefaults` 内、`MigrateU171Rename` 之后调用）：
     **只命中"型号 Z121-B + 点位 18 + 程序号恰好 = 旧默认 27"**；现场手工改过的值（例如 31）
     一律不动（自动迁移与擅自改配置的分界线）；下相机 Z121-B 只有点位 1~3、天然不命中；
     改完为 24，二次调用不再命中（幂等）。命中时记 Info 日志说明修正来源。

### 为什么这么改

- **任务栏图标**：弹窗是独立顶层窗口，默认 `ShowInTaskbar=true` 就各自占一个任务栏位；用户点
  任务栏图标时看到一串同名图标，点哪个都可能只露出半个界面。任务栏是"应用级"入口，只该有主窗。
- **切回应用弹窗不回前台**：没有 owner 的弹窗不参与主窗的激活链——主窗被点亮时它留在后面。
  Win32/WPF 的 owned window 语义本来就是干这个的（owned 恒在 owner 之上），比 TopMost 正确：
  TopMost 会连任务栏和其它应用一起压住，微信截图拿不到焦点（V2.18.69 的老问题会复发）。
- **为什么抽共享层**：这两条口径在 WinForms 与 WPF 里是同一套语义，各写一份必然漂移
  （上一版 `ResolveCoverBounds` 就已经是 WinForms 独占）。几何改为纯函数后还能在无桌面会话的
  回归探针里直测，不依赖真跑 `ShowDialog`（模态会阻塞）。
- **Z121-B 点位 18**：程序号决定触发前 `PW,nnn` 切哪个相机程序，写错就是"拍出来的图不是该工位
  的参数、判定跟着错"。预置值错了要同时修**默认表**（新装/恢复默认）与**已落盘配置**（迁移），
  否则现场旧配置永远带着 P027。

### 优化点 / 验证

- 共享层零 UI 依赖、纯静态只读 + 纯函数，任意线程可调用；两栈编译目标（net472 + net8.0-windows）
  都不需要额外包。
- 遮罩覆盖矩形与最小化离场语义逐字保持 V2.18.69 行为，只是公式搬到共享层（回归锚点不变）。
- 新增 TestRunner ㉜ 组 33 条（常量/`KxRect` 四则运算/`ResolveDialogBounds` 四档定位与边界/
  `ResolveCoverBounds` 三分支与夹屏/`ResolveOverlayBounds` 离场）；⑱ 迁移组 5 条
  （27→24、现场自定义 31 不覆盖、A/C 仍 27、二次幂等）；`DefaultCameras` 锚点 3 条（B=24 / A=27 / C=27）。
- 新增 UiProbe ⑨-e 组 9 条：共享常量口径、`KxFrostForm` 实例 `ShowInTaskbar=false`、
  `KxFrostDialog` 源码防回退（设任务栏开关 / `overlay.Owner = hostForm` / owner 解析兼容 Form 与 Control /
  弹窗自身不再设 `TopMost=true`）、WPF 侧源码防回退（`ShowInTaskbar` 取共享常量 / 构造挂 owner）。
- 全量 `run-all.ps1` 全绿：**TestRunner 1254 + UiProbe 737 + 两轮冒烟**，退出码 0。

## V2.18.69（2026-12-12）弹窗毛玻璃遮罩收窄到应用区域 + 登录框历史账号菜单对齐

> 用户反馈："弹窗打开的时候，切不到其它应用，微信截图也拿不到焦点"；
> "用户名右边的下拉菜单没对齐啊，不好看"。

### 改动范围

1. **毛玻璃遮罩只覆盖应用区域（库 V1.10.3）**
   - `KxFrostForm` 新增 `CoverOwner`（跟随宿主 `Form`/`Control` 矩形）与 `CoverBounds`
     （调用方自算矩形，优先级更高；setter 已按所在屏幕夹紧并忽略空矩形）；
     **两者任一设置后遮罩不再全屏、自动 `TopMost=false`**，位置/尺寸改为覆盖该矩形。
     不设时保持"全屏 + TopMost"旧行为（转盘未传宿主时仍是全屏遮罩，既有断言不受影响）。
   - `KxFrostDialog` 新增纯函数 `ResolveCoverBounds(owner, dialog, screenBounds)`：
     `CenterParent` 按 owner 求弹窗最终矩形、`CenterScreen` 按屏幕居中、`Manual` 用设计坐标，
     再取"owner 矩形 ∪ 弹窗矩形"并 `Rectangle.Intersect` 夹进屏幕；算不出（owner 非控件/
     尺寸非法）返回 `Empty` → 退回全屏旧路径。`ShowDialog` 改为先算矩形再显示该范围遮罩，
     并**删除了给弹窗临时 `TopMost=true` 的逻辑**（owned window 天然在遮罩之上）。
   - `PointWheelForm` 构造新增 `Control coverOwner = null`：传入时设
     `CoverBounds = 宿主矩形 ∪ 560×560 内容区`，`WindowPointForm.EditWindowPoint` 传 `this`。
     内容区在遮罩内居中（`_ox/_oy` 计算不变）。
   - **效果**：任务栏、其它程序、微信截图/截图工具完全不受遮罩影响，可以正常切应用、
     截屏取焦点；毛玻璃仍只模糊"本应用窗口 + 弹窗"范围。

2. **登录框历史账号菜单对齐（`LoginForm.BtnUserDrop_Click`）**
   - 菜单锚点由内层 `txtUser` 改为**输入框外壳** `FindUserInputShell() ?? (Control)txtUser`：
     `txtUser` 比套壳窄、左缘偏右十几像素（设计态壳 112→352、文本框 131→333），
     用它弹菜单会右移且比输入框窄一截。改为壳后 **左缘对齐、同宽、框下 4px**。

### 为什么这么改

- V2.18.57 恢复的全屏 `TopMost` 遮罩虽然观感好，但它是**独立顶层窗口**：打开任何弹窗期间
  桌面被整块盖住，Alt+Tab 切到别的程序看不到（被遮罩糊住）、微信/QQ 截图工具也点不到目标窗口，
  现场无法边看弹窗边截图沟通。毛玻璃的本质需求是"遮住本应用背景"，不是"遮住整台电脑"。
- 收窄范围同时治好了"截屏工具截不到弹窗内容"的隐患：遮罩不再置顶，捕获排除只作用于
  它自己的矩形；且不设 `CoverOwner` 的旧路径逐字保留，改动面可控。

### 优化点 / 验证

- 遮罩矩形走纯函数，可在无桌面会话下直测；`CoverBounds` setter 自带屏幕夹紧，
  双屏/负坐标不会把遮罩摆到屏幕外。
- `KxFrostDialog` 不再改宿主弹窗的 `TopMost`，弹窗层级由 owner 关系保证，零副作用。
- 新增 UiProbe ⑨-d 组 16 条：`CoverOwner`/`CoverBounds` 生效且 `TopMost=false`、
  `CoverOwner` 跟随宿主移动、`ResolveCoverBounds` 四类分支（owner 空→Empty / 弹窗小于 owner
  →owner 矩形 / 弹窗大于 owner→并集 / 超出屏幕→夹紧）、`PointWheelForm` 传宿主时
  遮罩=并集且内容居中、`FindUserInputShell` 为菜单锚点、源码防回退断言（host 取壳 + topMost）。
- 全量 `run-all.ps1` 全绿：**TestRunner 1221 + UiProbe 728 + 两轮冒烟**，退出码 0。

## V2.18.68（2026-12-12）登录框用户名输入框内嵌"历史账号下拉"

> 用户要求："用户名输入框右端加一个下拉箭头，点开列出登录过的所有账号，点选就填进去。"

### 改动范围

1. **新增控件 `IrisVision/Controls/InputDropdownArrow.cs`**
   - 输入框内嵌下拉箭头（14px 细三角，AA 填充；悬停/按下转品牌蓝），点一下由宿主弹候选列表。
   - 几何抽成静态纯函数 `ComputeBounds(shellBounds, textBoxBounds)`：
     size = clamp(12~20, 壳高×0.40)、距壳右缘 = max(3, 壳高×0.12)、垂直居中；
     正常时左缘不压文本框，空间不足退到文本框内部右端；左缘越出壳或宽 <6 时返回 `Empty`（宁可不画也不叠字）。
   - **OnPaint 先 `g.Clear(BackColor)` 铺实底**（宿主同步为壳的输入框底色 250,250,255 / 深 10,19,34），
     不透明绘制防箭头贴壳圆角处露双缓冲脏色；`TabStop=false` + `AccessibleRole.ButtonDropDown`，
     `AccessibleName`/ToolTip 由宿主随 `I18n` 同步。
   - 挂在 `pnlLogin` 上与 `KxPillShell` **平级**（壳带圆角 Region，子控件会被裁；库控件内也不宜挂宿主控件），
     `BringToFront()` 保证压在壳与文本框之上。

2. **`LoginForm` 接入历史账号下拉（`LoginForm.cs` + `LoginForm.Designer.cs`）**
   - Designer 新增 `btnUserDrop`（`Visible=false`，随 `Control.Scale` 缩放）与 `components`/`tipUserDrop`。
   - `InitUserHistoryDropdown()`（`FitDialog` 之后调用）：订阅 `Shown` + `txtUser.LocationChanged/SizeChanged`
     重算几何；`FindUserInputShell()` 按类型名 `KxPillShell` + 几何包含在 `pnlLogin.Controls` 里找壳
     （壳类型 `internal`，不能直接引用），找不到退回文本框 Bounds。
   - 数据源 = `LoginStore.ReadHistory()`（登录成功时 `RecordLoginSuccess` 写入，最多 10 条、置顶去重）；
     **无历史账号时箭头隐藏**，不摆一个点了没内容的入口。
   - 点箭头 → `DropdownMenu.Show(<输入框外壳>, items, topMost: true)`（**V2.18.69 修正**：初版误传 `txtUser`，比外壳窄且左缘偏右，菜单没对齐；现统一传 `FindUserInputShell()`）：菜单从外壳左缘正下方 4px 弹出、与外壳同宽；
     点选历史账号 → 回填账号 + `TryLoadPassword` 有记住则填密码并勾选【记住密码】、否则清空密码框，
     焦点交给密码框（少按一次 Tab）。
   - `ApplyLanguage` 同步 ToolTip/AccessibleName（"选择登录过的账号 / Choose a previous account"）；
     `ApplyTheme` 同步箭头墨色（`TextSecondary`）与悬停色（`PrimaryBlue`）并重算几何。

3. **`DropdownMenu.Show` 新增可选 `topMost` 参数（默认 false，既有调用零影响）**
   - 登录框经 `KxFrostDialog` 打开时被临时设 `TopMost=true`，而 owned window **不继承 TopMost**——
     菜单不置顶会藏在登录框/全屏遮罩后面，表现为"点箭头没反应"。登录框显式传 `true`；
     主界面标题栏菜单保持 `false`，避免盖住其它置顶程序。

### 为什么这么改

- 现场账号少但名字长，手输易错、切换账号时尤其麻烦；`LoginStore` 早已把"登录成功过的账号"
  持久化（记住密码只覆盖勾选过的账号），此前只用于回填**上一次**账号，历史列表一直没入口。
- **不换 `KxPillComboBox`**：`txtUser` 已挂宿主事件/焦点/Tab 顺序/回填逻辑，整体换控件会让这些引用
  全部脱钩（C# 禁读事件、无法转接）；"原控件保留 + 叠一个箭头"与既有套壳输入框口径一致，零回归。

### 优化点 / 验证

- 箭头几何按"壳/文本框缩放后的实际 Bounds"现算，0.80~1.25 倍下都不会压字/出壳；设计态输出 (334,32,14,14)。
- 主题、语言切换即时生效；无文字控件有 ToolTip + AccessibleName，可发现性达标。
- TestRunner 新增 ㉛ 组 14 条（设计态/1.25/0.80/空输入/异常布局/超窄壳/壳缺失回退）；
  UiProbe 新增 7 条（存在、显隐=有无历史、不压文字区、右缘在壳内、垂直居中、底色=壳底、运行时几何=纯函数）。
  全量 1221 + 708 条全绿，两轮冒烟通过。

## V2.18.67（2026-12-12）删除【登录】按钮绿点 + 图标动效内核跨栈下沉

> 用户要求："【登录】按钮下面的绿点删掉；WPF 与 WinForms 两份 `KxIconButton` 的重复逻辑
> 抽成一份共用内核，避免两处各改一遍。"

### 改动范围

1. **主界面【登录】不再画右下角绿点**
   - `MainForm.RefreshLoginButtonState()` 删除 `btnLogin.BadgeVisible = signed;`；
     登录状态只由"图标与等级文字同色 + 右侧等级文字 + ToolTip"表达。
   - **库的 `BadgeVisible` 能力保留**（其它宿主仍可用），只是本宿主不再赋值；
     `MainForm.Designer.cs` 两处注释同步改为"已登录=人像与等级文字同色"。

2. **库沉淀：`KxIconButton` 动效内核跨栈下沉（库 V1.10.2 / WPF V2.7.3）**
   - 新增 `ThirdParty/kaleidoscope/Kaleidoscope.UI/Shared/KxIconButtonCore.cs`
     （命名空间 `Kaleidoscope.UI`、零 UI 框架依赖）：动效节拍、缓动函数、Wobble/Nod 关键帧、
     涟漪与光弧参数、角色文字布局算式。
   - WinForms / WPF 两个 csproj 用
     `<Compile Include="..\Shared\KxIconButtonCore.cs" Link="Shared\KxIconButtonCore.cs" />`
     链接同一份源文件（与 `KxFrostCore` 同范式）。
   - WinForms `KxIconButton`：删除本地 `Piecewise`/`EaseOutCubic`/`EaseInOutQuad`，
     常量与动效计算全部改调内核（常量以 `const = KxIconButtonCore.*` 转发）。
   - WPF `KxIconButton`：`PlayRipple`/`PlayArc`/`PlayWobble`/`PlayNod`/`PlayClickMotion`
     与提醒循环间隔全部接入同一内核，新增 `BuildKeyFrames(...)` 把 `KxIconKeyEase`
     映射成 `CubicEase` 或线性。

3. **冒烟脚本时序加固（顺带修掉假红）**
   - `.opencode/skills/irisvision-test/scripts/smoke.ps1`：启动后不再"固定等 8 秒直接判铺满"，
     改为轮询"窗口已铺满工作区"（最多 20 秒）。慢机/首次 JIT 时曾抓到 `win=(0,0)-(0,0)`
     与 `win=(804,332)-(1014,359)` 两个中间态，误报成产品 bug；
     只等"宽高 > 200"也不够（`OnShown` 先摆窗口化尺寸、再最大化）。

### 为什么

- **绿点与等级文字表达重复**：等级文字已经用颜色区分身份，绿点在 34px 圆标上又小又抢视觉，
  用户明确要求删；保留库能力是为了不误伤其它宿主。
- **两栈各自硬编码同一套动效参数**：改一处漏一处（本轮 WPF 侧就散落 `0.5s`/`1.15`/`-360`
  等常量）；共享内核让"数值 + 数学"只有一处事实来源，平台层只负责"怎么画"。
- **不强行合成一个控件**：WinForms 用 GDI+ `Graphics`，WPF 用 `DrawingContext`/`Storyboard`，
  绘制模型根本不同；共享参数与纯函数、分居绘制与动画承载，是两者的最优解。

### 测试沉淀

- `TestRunner` ㉚ 组新增 **46 条**内核断言：常量表（比例/缩放/节拍/时长/关键帧数量/
  Wobble 角度/Nod 位移/缓动取值/Spin 与 Flip/涟漪/光弧/角色布局）、`Piecewise` 越界与坏表防御、
  `ArcIntensity` 先升后降，以及 **WinForms 控件转发与夹紧**（防控件里又写死一份）。
- **发布前专项端到端验证沉淀（`run-e2e-obf.ps1` + `e2e-mock.py`，不进 run-all）**：
  手写 Modbus TCP 主站（MBAP + FC3/FC6，直接对打 NModbus 从站）+ mock 扫码枪（连上收 LON、
  每次触发推码）+ 双 mock 基恩士相机（`PW`/`T2`/`OF`/`PR`/`T1` 应答，T2 时真实 JPEG/iv4p 落 FTP）
  + 真实 SQLite 与归档断言，把"混淆有没有把通讯搞坏"变成一条命令。本轮实测
  **混淆产物 35/35（生产链路）+ 38/38（S7 故障专项）全 PASS**。安全设计：只写被测目录的
  `Config/Logs/MainSetting` 且测试前备份、测试后恢复，模板配置只读。
  踩到并修掉两条兼容/协议坑：Python 3.13 的 `threading.Thread._handle` 会覆盖子类同名方法
  （子线程启动即 `TypeError`，改名 `_conn_loop`）；Modbus FC3 的 byteCount 是字节数不是寄存器数。
- 全量：**TestRunner 1207 条 + UiProbe 701 条 + 两轮冒烟**全绿。

### 兼容性

- 动效数值与接入前逐项等价（WinForms 仍 `600ms / 0.5 / 0.92`，WPF 涟漪仍 `0.5s`、
  光弧仍 `1.15×`、峰值 `0.9`），只是常量搬家；库 API 无破坏性变更。
- 绿点删除只影响本宿主显示，库行为不变。

## V2.18.66（2026-12-12）标题栏【登录】按角色显示等级文字 + 自绘标题栏双击切换全屏

> 用户要求："【登录】图标按钮登录后要像 RFIDPostPro 那样显示账号等级、用颜色区分，
> 这套能力沉淀进库并带开关；另外自绘菜单栏双击要能像原生标题栏一样在全屏/小窗之间切换。"

### 改动范围

1. **【登录】图标按钮登录后显示等级文字（库 V1.10.0 `KxIconButton.ShowRoleText`）**
   - 未登录：纯人像圆形图标（与原样一致，宽度仍是 34px 正方形）。
   - 已登录：左侧人像圆标 + 右侧等级文字"开发者" / "管理员" / "操作员"。
   - **颜色区分**：开发者=橙色（`StatusWarnStrong`）、管理员=品牌蓝（`Accent`）、
     操作员=灰色（`Muted`）。由 `MainForm.LoginRoleToneOf` 映射，配色仍走 `AppTheme`，
     切主题/切语言会自动刷新（`ApplyAppTitleBarTheme` → `ApplyLoginRoleTextColor`）。
   - **图标本体与等级文字同色**（库 `RoleGlyphColor` 默认跟随 `RoleTextColor`）：
     用户实拍要求"Icon 的颜色也要同步变化"——橙色人像 + 橙色"开发者"一眼可辨；
     未登录时图标回到品牌蓝（`GlyphColor`），显式赋 `RoleGlyphColor` 也可保留品牌色。
   - 宽度由 `LayoutAppTitleBarHostItems` 按 `btnLogin.MeasureRoleLayout(side)` 现算
     （`side` 仍按 `DeviceDpi` 缩放），`btnAbout` 恒正方形；切换登录状态后整条宿主区重排。
   - 等级文案随 `I18n` 双语：Developer/Admin/Operator ↔ 开发者/管理员/操作员。

2. **自绘标题栏双击切换全屏/小窗（库 V1.10.0 `KxTitleBar` 修复）**
   - 根因：`OnMouseDown` 按下即进系统非客户区拖拽循环（`WM_NCLBUTTONDOWN`），
     第一下就被系统接管，WinForms 收不到 `DoubleClick`。
   - 改法：按下只登记起点，鼠标移动超过 `SystemInformation.DragSize` 才真正拖窗；
     单击不移动则正常触发 `OnDoubleClick` → `MaximizeToggle` → `MainForm.ToggleMaximizeForTitleBar`。
   - 系统三钮仍按下立即响应；`HostArea` 空白处（两枚图标按钮之间的缝隙）同样支持双击。

3. **库沉淀（`ThirdParty/kaleidoscope` V1.10.0）**
   - `KxIconButton`：`ShowRoleText`/`RoleText`/`RoleTone`/`RoleTextColor`/`RoleGlyphColor`/
     `HasRoleText`/`MeasureRoleLayout`/`MeasureRoleTextWidth` + `KxRoleTone` 枚举。
     开关默认 `false`，关闭时绘制与 V1.9.0 逐像素一致。
   - `KxTitleBar`：待定拖拽状态机（不改变外部 API）。

### 为什么

- **等级文字放库、开关默认关**：`KxIconButton` 已被其它宿主使用，可选增强必须默认不生效，
  否则老界面宽度/像素会跟着变；打开后控件也不自己改尺寸，避免与 `HostArea`
  "按子控件 Width+Margin 累加"的排布规则打架。
- **图标与等级文字同色**（用户实拍要求"这个 Icon 的颜色也要同步变化"）：图标是入口锚点，
  但身份档位需要"一眼可辨"——橙色人像 + 橙色"开发者"、蓝色人像 + 蓝色"管理员"；
  若某些角色确实需要图标保持品牌色，显式赋 `RoleGlyphColor` 即可，两个属性互不干扰。
- **双击必须先等移动阈值**：非客户区拖拽循环一旦进入就吞掉后续消息，这是自绘标题栏
  做"双击最大化"的通用坑；延迟到超过拖拽阈值既保留拖窗手感，又让双击能到达 `OnDoubleClick`。

### 测试沉淀

- `TestRunner` ㉚ 组新增 **11 条**：`KxRoleTone.Muted=0`、新建按钮默认不显示/默认 Muted、
  未开启时测量=正方形、开启后文字宽>0、高=边长、宽=边长+6+文字宽+2（同源常量）、
  **角色模式下图标色默认跟随文字色**、**显式 `RoleGlyphColor` 只覆盖图标、不改文字色**、
  清空文字按关闭、回到正方形。
- `UiProbe` ⑯ 组新增 **15 条**：角色文字 10 条（默认关闭/默认 Muted/未开启测量正方形/
  Warn≠Muted 色/开关+文字进入角色模式/宽度=图标+间距+文字且高=边长/离屏红色墨迹>8px/
  **圆标内图标同步角色色**/**显式 `RoleGlyphColor` 覆盖后圆标变蓝且红墨迹消失**/
  关闭后恢复正方形）+ 标题栏双击 5 条（`_dragPending` 字段存在/按下进待定/
  未移动松开=普通单击且不最大化/`OnDoubleClick` 触发最大化）。
- 全量：**TestRunner 1161 条 + UiProbe 699 条 + 两轮冒烟**全绿。

### 兼容性

- 库内 `KxIconButton` 默认关闭角色模式：其它宿主零像素/零尺寸变化；
  `KxTitleBar` 仅改变"按下后何时开始拖窗"，单击、拖窗、系统三钮行为不变。
- 主界面标题栏宽度变化只发生在已登录时；未登录仍是 34×34 正方形。

## V2.18.65（2026-12-12）标题栏【登录】【设置】图标按钮调大、提高可辨识度

> 用户附截图反馈："这两个图标按钮太小了，稍微调大一点，让它更醒目些。"
> （红框圈的是右上角人像/齿轮两枚图标按钮；截图里它们比旁边的系统三钮明显小一圈、
> 线条也偏细，看着像装饰而不是可点入口。）

### 改动范围

1. **按钮几何：28px → 34px，图标占比 0.5 → 0.6，间距 4px → 10px**
   - `MainForm.LayoutAppTitleBarHostItems` 改用常量 `TitleIconButtonSide = 34`
     （仍按 `DeviceDpi` 现算，运行时控件不吃设计器 AutoScale）；`GlyphRatio`
     在 `InitAppTitleBar` 里设成 `TitleIconButtonGlyphRatio = 0.6f`。
   - 效果：图标本体 14px → **20.4px**（34 × 0.6），描边 1.2px → **1.7px**
     （`KxIconPaths.StrokeWidthFor` 随尺寸等比换算），视觉重量约 +45%。
   - 两个圆挨着会显得挤，`Margin` 从库默认 4px 改为**第二个按钮 10px 左边距**。

2. **配色：常态图标改品牌蓝，悬停分主题加深/提亮**
   - 原常态 `AppTheme.TextPrimary`（深灰）在浅蓝标题栏上太"安静"，34px 第一版
     仍像装饰；改为**品牌蓝 52,152,219**（= 可点操作、与业务按钮同色系）。
   - 悬停：浅色主题加深到 31,108,160（亮蓝在浅底上会发灰）、深色主题提亮到
     120,190,240；同时保留库自带的悬停柔光/描边。
   - `ApplyAppTitleBarTheme` 里同步刷 `HostArea.BackColor = barBg`——宿主换肤后
     库不会自己跟，不同步的话按钮圆外四角与两钮缝隙会露出系统灰。

3. **标题栏 40px → 44px（库默认值），客户区高度 +4**
   - 40px 栏里 34px 按钮上下只剩 3px，圆几乎顶满整条；44px 后上下各 5px，
     与右侧 40px 宽的系统三钮比例更协调（仍刻意不做成等高：业务入口与窗口操作
     是两个层级，等高会和关闭钮抢视线）。
   - `MainForm.Designer`：`BarHeight = 44`、`Size = 1400×44`、
     `ClientSize` 高度 860 → 864（**保持业务区仍是 820px**，内容不缩水）。

### 测试沉淀

- `UiProbe` ⑯ 组新增 V2.18.65 共 **10 条**：
  - `GlyphRatio` 默认 0.5 / 越界夹到上限 0.9 / 夹到下限 0.2 / 可设 0.6（宿主口径）；
  - **`AddHostItem` 会把宿主预设的 `Margin` 覆盖成 4px**（锁库现状：宿主必须在
    `AddHostItem` 之后才能改间距，否则设了白设）；
  - 复刻宿主调用链（改 `Margin` → `PerformLayout`）：**HostArea 宽 = 34+10+34**、
    标题栏高度 = 44×DPI、**34px 按钮完整放进栏内**、按钮上下都不出宿主区；
  - 同尺寸离屏对比 **0.6 的墨迹像素必须多于 0.5**（比例真的作用到绘制，不只是属性存在）。
    ⚠️ 探针必须先 `form.Show()` 再 `PerformLayout`——`Show()` 本身不触发
    `KxTitleBar.OnLayout`，隐藏时按钮 `Visible=false` 会让宿主区停在 32 高（探针首版
    就踩了这个坑，真机因 `OnShown` 复调 `LayoutAppTitleBarHostItems` 不受影响）。
- `smoke.ps1` 找自绘标题栏句柄的判据 40 → **44**（BarHeight 变了，不同步会"找不到句柄"）。
- 全量：**TestRunner 1150 条 + UiProbe 684 条 + 两轮冒烟**全绿。

### 兼容性

- 库内 `KxIconButton` / `KxTitleBar` **零改动**（`GlyphRatio`、`HostArea`、`BarHeight`
  本来就有），弹窗与其它窗体零影响。
- 标题栏高度属主界面私有实现，UiLayout 的"设计尺寸基准取调用瞬间 ClientSize"口径不变。

## V2.18.64（2026-12-12）主界面改无边框自绘标题栏 + 【登录】【设置】改图标按钮

> 用户要求："将软件的原生菜单栏删掉，改为自己定制的菜单栏；右上角三个按钮（最小化/全屏/关闭）
> 保留，左上角图标、软件名也保留；把红框里的 dev/设置两个按钮移到自定义菜单栏上并改成 icon 按钮，
> icon 参考 kaleidoscope 里 WPF 版沉淀的那套（带点击动效），复刻一份到 WinForms；
> 顺便看看有没有共用逻辑，重新沉淀封装，减少代码冗余。"

### 改动范围

1. **原生标题栏删除，改自绘标题栏（`_appTitleBar` = 库内 `KxTitleBar`）**
   - `MainForm.Designer`：`FormBorderStyle=None`、`MaximizeBox=false`（防系统最大化盖任务栏）、
     `ClientSize` 高度 +40（容纳标题栏）；新增 `_appTitleBar`（Dock=Top、BarHeight=40、AutoHeight），
     `SendToBack` 让它排在最上方，业务条 `pnlTitleBar` 自动落在它下面。
   - 左上角：exe 内嵌图标（`AppIcon`，重取 24×24 位图，不 Dispose 进程单例）+ 软件名
     （`I18n.T("光阑视界","IrisVision")`）；右上角：最小化 / 全屏-还原 / 关闭（库自绘）；
     底部 1px 分隔线；拖动空白处移窗、双击空白处切换全屏。
   - 配色跟随 `AppTheme`：浅色=与业务条同色（235,242,250）、深色=45,45,48；系统钮用正文色墨
     （浅色栏上白色墨看不见——库为此新增 `SystemButtonForeColor`）。

2. **全屏/还原改为 `Bounds = 工作区`（无边框窗不能走 `WindowState.Maximized`）**
   - 新增 `_isMaximized` 状态字段 + `MaximizeToWorkArea` / `RestoreWindowed` / `ToggleMaximize` /
     `SyncMaximizedState`；`KxTitleBar.MaximizeToggle`/`IsMaximizedProvider` 由主窗体接管。
   - `OnShown`：先摆 `UiLayout.WindowedBounds`（居中、明显小于工作区）→ 再全屏；
     日志仍打"主窗体已最大化（工作区 …，还原尺寸 …）"（现场排查"点还原没反应"用）。
   - `WndProc` 拦 `SC_MAXIMIZE`（Win+↑ / Aero Snap）：同样改走 `MaximizeToWorkArea`，
     保证任何入口进来都不会盖任务栏、不会把自绘标题栏顶出屏幕。
   - `Resize` 后按"Bounds == 工作区"兜底校正状态（用户拖动/Snap 后最大化钮图标不失真）。

3. **【登录】【设置】从 88×30 文字胶囊改为 28×28 圆形图标按钮**
   - 新增库控件 `KxIconButton` + `KxIconGlyph/KxIconPaths`（V1.9.0，一比一复刻 WPF 版：
     Spin/Wobble/Flip/Nod 四种语义动效 + 涟漪 + 按压回弹 + 悬停柔光/描边）。
   - 登录 = 人像 + `Nod`（轻轻点头）；已登录右下角亮绿点（`BadgeVisible`；**V2.18.67 起绿点已删**，
     登录状态改由等级文字与图标同色表达），
     账号名/角色走 ToolTip（`RefreshLoginButtonText` → `RefreshLoginButtonState`）。
   - 设置 = 齿轮 + `Spin`（转一圈 = 打开设置面板）；点击仍弹原 `DropdownMenu` 圆角卡片。
   - 两个按钮由 `KxTitleBar.AddHostItem` 加入标题栏右对齐区（系统钮左侧），
     尺寸按 `DeviceDpi` 在 `LayoutAppTitleBarHostItems` 里算（运行时控件不参与设计器 AutoScale）。

4. **业务条减负 / 布局收敛**
   - `RelayoutTitleBar` 的"永不隐藏按钮组"从 `{结算本件,登录,设置}` 改为只剩 `{结算本件}`，
     业务条多出约 188px 给型号/序列号/计数（窄屏让位顺序不变）。
   - `ApplyTitleBarRound` 不再给这两个按钮套胶囊（它们是自绘圆形，且不在业务条上）。
   - `ApplyLanguage` 不再设 `btnAbout.Text`（图标无文字），只刷 ToolTip；标题栏 Title 同步。

5. **共用逻辑沉淀（库 V1.9.0）**
   - `KxIconButton`/`KxIconGlyph` 两栈同源（WPF 早有的语义动效，WinForms 补齐）；
   - `KxTitleBar` 加 `HostArea`（宿主控件区）、系统钮墨色三项、最大化策略两项——
     以后任何"无边框主窗体 + 自绘标题栏"的宿主都能直接用，不必再各写一套。

### 测试沉淀

- `TestRunner` ㉚ 组 11 条（图标路径几何：非空/网格内/缩放/描边换算/None 空路径）；
- `UiProbe` ⑯ 组 21 条（图标路径、按钮默认值/离屏墨迹/四种动效、标题栏 HostArea 右对齐/
  系统钮墨色/最大化委托优先）；
- `smoke.ps1` 改为主窗体新口径：`WS_CAPTION` 未置位（无系统标题栏）→ 启动铺满工作区 →
  发消息点自绘最大化钮 → 变窗口化（≥600×400）→ 再点回全屏；
- 全量：**TestRunner 1150 条 + UiProbe 674 条 + 两轮冒烟**全绿。

### 兼容性

- 主窗体原 `FixedSingle + WindowState.Maximized`（V2.18.44）整体撤销；`MaximizeBox=false` 之后
  `Win+↑`/系统最大化不会生效（已由 `WndProc` 接管为铺满工作区）。
- 业务条/UiLayout/其它弹窗零改动；`KxTitleBar` 新属性都有默认值，弹窗标题栏行为不变。

## V2.18.63（2026-12-12）修弹层底部【此刻】按钮被遮挡

> 用户实拍："你优化下，控件显示不全"——截图里【此刻】按钮明显比旁边两个矮一截。

### 根因（实测坐实，不是按钮尺寸问题）

三个按钮的 `Bounds` 高度**完全一致**（都是 32），真正的原因是**另一个控件压在它上面**：

| 控件 | 原 Bounds | 右缘/左缘 |
| --- | --- | --- |
| 底部预览标签 `_lblFooter` | `{X=14, Y=271, W=200}` | 右缘 **214** |
| 【此刻】`_btnNow` | `{X=200, Y=271, W=62}` | 左缘 **200** |

标签的白色底盖住按钮左侧 **14px**，看起来就像"按钮被裁了一块"。探针的"两两相交"检查
直接打印出 `重叠: Button[此刻] ∩ Label[2026-12-10 00:00]`。

### 改动范围

1. **`Controls/DateTimePickerPopup.cs`：底行改为"前一个右缘 + 间距"串联**
   - 先算出按钮组总宽 `62 + 8 + 74 + 8 + 74 = 226`，反推左缘 `CardWidth - Pad - 226 = 200`；
   - 预览标签宽度 = `按钮组左缘 - Pad - 8`（178），**不再写死 200**；
   - 三个按钮位置全部由 `btnGroupLeft` 递推，不再各写一串 `CardWidth - Pad - 62 - 8 - 74 ...`
     这种"算出来对不对全靠手算"的表达式。

2. **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`：新增 V2.18.63 共 5 条锚点**
   - 弹层可正常打开（重叠检查的前提）/ 含三个按钮 / **三按钮互不重叠** / **三按钮等高** /
     **弹层内所有控件两两不重叠** / **所有控件都完整落在卡片范围内（不被裁切）**。
   - 重叠检查会打印具体明细（`A ∩ B`），下次再有"控件显示不全"能一眼定位是谁压了谁。

### 优化点

- **口径沉淀**：同一行的控件必须用"前一个的右缘 + 间距"串联，禁止各写绝对坐标——
  否则改任一控件的宽度/文案，就会在某个分辨率或字体下突然压住邻居。
- 回归探针从"逐个控件断言尺寸"升级为"**全量两两不相交**"，这类遮挡问题以后一律能自动拦住。

## V2.18.62（2026-12-11）日期框弹出「日历 + 时钟表盘」

> 用户两轮实拍反馈：
> ① "我不只是要日期，我还要有时钟，可以选择具体时间"；
> ② 首版改用两个数字框后："我要的是时钟，你这个太丑了"。

### 改动范围

1. **新增 `Controls/ClockDial.cs`：圆形时钟表盘（拖动指针选时/分）**
   - 小时模式：**内外双环**——外环 12~23、内环 0~11，指针所在环显示**数字**，
     另一环只画小圆点占位 → **视野里永远只有 12 个数字**，不挤。
   - 分钟模式：单环 + 60 根刻度，每 5 分一个数字（也是 12 个）。
   - 视觉：径向渐变盘底 + 品牌蓝"已选弧"（12 点顺时针到当前值）+ 指针 +
     尖端圆泡（白色数字）+ 中心转轴点；深浅主题两套配色。
   - 交互：拖动跟手、单击跳值、←/→/↑/↓ 每次 ±1；值变化时指针平滑转到目标角
     （指数缓动，角度差先归一到 [-180,180]，避免从 350° 到 10° 反绕一圈）。
   - **纯函数 `ValueToAngle` / `HitTestValue`** 供回归探针直测，绘制/命中/指针
     三处共用同一套换算，杜绝"指针指的和选中的不一致"。

2. **新增 `Controls/DateTimePickerPopup.cs`：日期 + 时钟一体弹层**
   - 布局：左日历（7×30 日格 + 月份导航）+ 右时钟盘（186×186），顶部一行大号
     `14 : 30`（点数字或下方"时/分"小标签可切换正在编辑的维度，当前维度蓝字高亮）。
   - 底部：当前选择预览 + 【此刻】【取消】【确定】。
   - 非模态圆角卡片（对齐 `DropdownMenu` 范式）：无边框 + Region 圆角 + 1px 描边 +
     `CS_DROPSHADOW` 系统投影 + 失焦自动关；**不走 `KxFrostDialog`**（那是模态弹窗
     专用，为非模态下拉铺整屏毛玻璃会截屏闪屏）。
   - 越界策略与菜单一致：下方弹出、右边超出向左收、下边超出翻到上方。

3. **`Utils/DtpClickAnywhere.cs` 改为子类化拦截（V2.18.60 的 F4 方案已废弃）**
   - **为什么要改**：`F4` 只能弹原生月历，**月历里没有时/分选择**——这是原生控件的
     硬限制，补发快捷键解决不了。
   - 现在用 `NativeWindow` 子类化吞掉 `WM_LBUTTONDOWN`，点击任意位置都弹同一张卡片。
     **只订阅 MouseDown 不行**：那样点箭头仍会弹原生月历，出现"两套面板并存"。
   - 三条红线：① 构造失败必须 `base.WndProc` 放行（宁可退回原生月历，不能"点了没反应"）；
     ② 吞消息前先 `Focus()`（否则键盘焦点留在别处）；③ 只拦 DOWN 不拦 UP（拦 UP 会让
     控件高亮卡住）。

4. **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`：新增 V2.18.61/62 共 17 条锚点**
   - 挂接正确 / 幂等 / 仍是原生控件 / 卡片尺寸自洽（宽高算式）/ 表盘角度换算
     （3 点=90°、6 点=180°、12 与 0 同角度）/ 命中测试（外环 15 时 vs 内环 3 时）/
     点击改值 / 方向键改值。

5. **文档同步**：`docs/IrisVision.md` 报表窗章节更新；`AGENTS.md` 红线第 ⑫ 条重写 +
   新增 `ClockDial.cs` / `DateTimePickerPopup.cs` 导航行；`README.md` 版本徽标。

### 优化点

- **"12 个数字"是这次返工的结论**：首版 24 个数字同屏（双环各 12）、第二版 24 个单环排开，
  实拍都嫌挤；最终按 Material 时钟盘思路"只给当前环画数字、另一环退化成圆点"，密度减半。
- 日历与表盘顶部对齐（不再垂直居中留白），卡片整体 440×317，比首版更紧凑。

## V2.18.60（2026-12-11）日期框整块可点弹出日历

> 用户实拍："点击整个控件都弹出日期+时钟选择框"（原生只有右侧小箭头能弹）。

### 改动范围

1. **新增 `Utils/DtpClickAnywhere.cs`：让 DateTimePicker 整块可点弹日历**
   - **问题**：WinForms `DateTimePicker`（原生 DTM 控件）只有右侧约 17px 的下拉小箭头
     能展开日历/时间面板；点中间文字区只是"选中某一段数字"（年/月/日/时/分），
     现场要瞄准那个小箭头才能选日期。
   - **实现三件事（缺一不可）**：
     ① 订阅 `MouseDown`，判断落点：在右侧按钮区 → **什么都不做**（原生会打开，
        重复发 F4 会"开了立刻关"）；在文本区 → 走 ②；
     ② `BeginInvoke` 延迟 + **`PostMessage`** 发 `F4`（`WM_KEYDOWN/WM_KEYUP VK_F4`）：
        - `F4` 是 DateTimePicker 官方"展开下拉"快捷键（探针实测必开）；
        - **必须 `PostMessage` 而不是 `SendMessage`**——日历是模态窗口，
          `SendMessage` 会把调用线程**阻塞在日历的消息循环里**（探针实测卡死 60s+）；
        - **必须先 `BeginInvoke`**——`MouseDown` 时原生还在处理本次点击，
          同一消息里发 F4 会被吞掉；
     ③ `DropDown` / `CloseUp` 维护 `_calendarOpen` 标志：日历已开着时再点文本区，
        原生行为是关闭；此时若再补发 F4 就是"关掉又打开"，用户会觉得点不动。
   - **按钮区宽度用 `SystemInformation.VerticalScrollBarWidth`**（96 DPI 下 17px），
     不写死——与 DTM 内部按钮实际宽度一致（探针实测 ClientSize.Width=151、按钮起点=134），
     高 DPI 下自动跟随。
   - **幂等**：`ConditionalWeakTable` 记录已挂接的控件，重复 `Attach` 直接返回；
     `Disposed` 时移除，不泄漏。
   - **边界（探针实测坐实，不要为此改代码）**：合成鼠标消息无法让日历"点外部关闭"，
     故离屏探针测不出"日历开着时点文本区"的真实时序；真实鼠标下日历自己的捕获窗口会
     先收到点击并关闭，本类对"已打开"一律跳过，保证真实使用时不出现"关了又开"。

2. **`Views/ReportForm.cs`：两个日期框接入 `DtpClickAnywhere.Attach`**
   - `_dtpFrom` / `_dtpTo` 构造后立即挂接，用户点"开始/结束"任一位置都能弹日历。

3. **`IrisVision.csproj`：注册 `Utils\DtpClickAnywhere.cs`**
   - 老式 csproj 必须显式 `<Compile Include>`，否则 CS0103。

4. **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`：新增 V2.18.60 组 5 条锚点**
   - 两个日期框都已挂接 / `Attach` 幂等（重复调用不抛） / 仍是原生 `DateTimePicker`
     （未被换成自绘控件） / 按钮区宽度取系统度量（不写死 17）。
   - **为什么不模拟点击**：日历是模态窗口，`SendMessage` 合成点击会让探针卡在日历消息
     循环里（实测卡死）；真实点击行为已在开发期用 `PostMessage` 探针逐条验证
     （文本区可弹 / 箭头只开一次 / 关闭后可重开），结论已写进本小节与 AGENTS.md。

5. **文档同步**：`docs/IrisVision.md` 报表窗章节补日期框新交互；`AGENTS.md` 新增
   `Utils/DtpClickAnywhere.cs` 导航行与"DateTimePicker 整块可点"红线；`README.md` 版本徽标。

## V2.18.59（2026-12-11）报表窗菜单栏高度收敛 + 三按钮满高 + 标题垂直居中

> 用户实拍两处：① "没有上下居中对齐"（标题文字在蓝条里偏上）；
> ② "另外标题栏的 height 太大了，右上角按钮的高亮区域都有很大的间隔"。

### 改动范围

1. **`Views/ReportForm.cs`：菜单栏高度由"写死 44"改为"按内容现算"（`LayoutTitleBar`）**
   - **根因**：设计高 44 经 `UiLayout.FitDialog` 放大 1.25 倍 → 55px，而里面真正有内容的只有
     标题 12.5pt 粗体（`TextRenderer` 实测**行高 24px**，Label 框虽被 `Control.Scale` 拉到 30，
     白色墨迹只有 17px）与 20×20 图标（缩放后 25）→ 蓝条上下各空 19px，一眼看就是"旷"。
   - **修法**：`高度 = max(标题行高, 图标高) + TitleBarPadV(7)×2`，再夹到
     `[TitleBarMinH(34), TitleBarMaxH(50)]`；实测 55 → **39px**，省出的 16px 全给表格。
   - **必须用 `TextRenderer.MeasureText(..., NoPadding)` 量行高，不要用 `Font.Height`**：
     12.5pt 雅黑粗体 `Font.Height=22` 而实际行高 24，差 2px 会让后续居中算偏。
   - **防重入**：本方法会改 `_titleBar.Height`，而 `_titleBar.Resize` 订阅了它 → 加
     `_layingOutTitleBar` 令牌（无令牌会 Resize→改高→Resize 自激）；且**只在数值真的变化时才赋值**。
     幂等锚点：连调 5 次高度不变（探针已锁）。

2. **`Views/ReportForm.cs`：右上角三按钮改为"满高"（用户："高亮区域都有很大的间隔"）**
   - **根因**：原固定 46×34 垂直居中，55px 栏高里上下各空 10px → 悬停时只有中间一小条变亮，
     上下仍是蓝底，视觉上像"按钮悬在半空"。
   - **修法**：`按钮高 = 菜单栏高`、`按钮宽 = round(高 × 46/34)`（保持设计形状比、不拉成方块），
     三按钮 `Top=0`、纵向正好铺满、关闭钮右缘贴窗口右缘。悬停/按下高亮随之覆盖整条，
     与 Windows 原生标题栏一致（探针逐像素验证：上下各 1px 都已是 `72,172,232` 高亮色）。

3. **`Views/ReportForm.cs`：标题文字真正垂直居中（用户："没有上下居中对齐"）**
   - **根因**：WinForms `Label` 默认 `TextAlign = TopLeft`——框被 `Control.Scale` 拉高到 30px 后
     文字仍贴框顶，实测墨迹中心比蓝条中心**偏上 3.5px**（原截图红框坐实）。
   - **修法三层叠加**：① `TextAlign = MiddleLeft`（文字在框内居中）；② 框高压到真实行高
     （`max(行高, Font.Height)`，只改高度不改字号）；③ `Top` 用 `Math.Round` 而非整除
     （`(h-内容高)` 常为奇数，整除丢 0.5px，叠加后实测残留 -1px）。
     最终**墨迹中心与蓝条中心偏差 0.0px、上下留白 11/11 完全对称**。
   - 图标左缘改用 `TitleBarPadLeft(16)`、标题左缘改为"图标右缘 + 图标宽/2"，不再写死
     `52` 这种未缩放的常量（图标隐藏时退回 16）。

4. **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`：新增 V2.18.59 组 12 条回归锚点**
   - 高度收敛 34~50 / 三按钮满高 / `Top=0` 且 `Bottom=栏高` / 关闭钮贴右且互不重叠 /
     `TextAlign=MiddleLeft` / **离屏绘制取白色墨迹包围盒断言中心偏差 ≤2px** / 上下留白差 ≤3px /
     `LayoutTitleBar` 幂等（连调 5 次） / 最大化后高度仍收敛 / 最大化后三按钮仍满高贴右。
   - 该组用 `titleBar.DrawToBitmap` 走真实绘制路径取像素，纯视觉问题不靠"读属性"糊过去。

5. **文档同步**：`docs/IrisVision.md` 报表窗章节补 V2.18.59 三条视觉口径；
   本文件新增本小节。

## V2.18.58（2026-12-11）报表窗删副标题 + 筛选条整行垂直居中

> 用户实拍两处：① "上面的红框中的文本删掉"（菜单栏第二行说明）；
> ② "下面红框中的控件，上下居中对齐，这一行都是，现在看着太不整齐了"。

### 改动范围

1. **`Views/ReportForm.cs`：删除菜单栏副标题 `_lblSubtitle`**
   - 原第二行"按件记录 SN、上下相机结果与每个点位明细（数据来自本机 SQLite，不参与生产流程）"
     信息冗余（窗口标题已说明是报表、表格列头也自解释），却白占 12px 高度。
   - 菜单栏高度 **56 → 44**，省下的纵向空间给表格；`LayoutTitleBar` 里副标题的
     定位/宽度同步逻辑一并删除，`ApplyLanguage`/`ApplyTheme` 两处引用也清掉。
   - 顺带把标题、图标、三个窗口按钮的 Top 改成"按菜单栏中心现算"——
     原来写死 `TOP=11`，`UiLayout.FitDialog` 放大 1.25 后三者高度各不同
     （按钮 34→43、标题 24→30、图标 20→25），中心差 5~7px 肉眼可见。

2. **`Views/ReportForm.cs`：新增 `LayoutFilterRow()`，筛选条整行垂直居中**
   - **根因**：这一行四类控件的高度来源完全不同，缩放后高度差很远（1.25 倍实测）：
     Label 17px（AutoSize 恒等于字高、**不随缩放变**）、DateTimePicker 23px
     （高度由字体决定、**设 Height 无效**）、SN 胶囊壳 40px（库 32px 视觉下限 × 缩放）、
     KxPillButton 35px。旧实现把每类 Top 都写成设计常量（15/11/12/9），
     缩放后**垂直中心实测 27 / 25 / 32 / 28，最大差 7px**。
   - **做法**：以"筛选条 Padding 内可用区中心"为基准，逐个控件算
     `Top = 中心 - 自身高/2`；水平方向也改成"前一个控件右缘 + 固定间距"串联
     （原来固定坐标，切英文后 "From"/"To" 比"开始"/"结束"宽，空隙会忽大忽小）。
   - **幂等红线**：只写 Top/Left、**绝不改尺寸**——报表窗 V2.18.43 事故就是
     "布局回调里改尺寸 → 触发 Resize → 再算一次 → 双重放大"，把 SN 壳撑到按钮上面。
   - 挂载点：`_filterPanel.Resize`（最大化/还原、拖窗后重新居中）+ `Shown`（首次）。

3. **`Views/ReportForm.cs`：SN 胶囊壳"紧凑档"**
   - 库给输入框壳的 32px 视觉下限（V1.8.7）是给**表单弹窗**的；报表筛选条是**工具条**，
     同一行日期框只有 23px，壳 40px 会高出近一倍，即便居中也是"这个框特别胖"。
   - 故本窗按"与日期框齐平"压到 `max(字高+8, 日期框高+4)`（实测 27px），
     并同步按新壳高重算内缩量与宽度（胶囊端头半径 = 壳高/2），再重排右侧两个按钮。
   - **只压壳、不动内层 TextBox**（文字大小/事件/输入法/数据绑定全不变）；
     **只在 `LayoutFilterRow` 里调**，库的全局下限对其它窗体照旧生效。

4. **`ThirdParty/kaleidoscope`（库 V1.8.8）：新增 `KxPillInputConverter.SyncShellFor(TextBox)`**
   - 壳的几何平时只在 `TextBox.Resize` 时自动同步——那只覆盖"尺寸变了"，
     **不覆盖"位置变了"**。宿主在布局阶段重新摆放输入框时，TextBox 动了、壳留在原处，
     视觉上就是"胶囊和文字错位"（本次改造遇到的第一个坑）。
   - 新方法就是内部 `SyncShellBounds` 的公开薄封装（"以文本框当前矩形为基准，
     把壳重算成包住它、且与之同心"，幂等），宿主不必自己算缩放比/内缩量/视觉下限。

### 为什么

- 标题栏两行里第二行是纯说明文字，操作员看一次就懂、天天看纯属噪音；
  删掉后窗口整体更清爽，表格可视区也多一行。
- 筛选条不齐是"绝对定位 + 各类控件高度来源不同"的必然结果，**不是某一次的笔误**——
  只要还用固定 Top，换个 DPI/缩放档就会重新歪。改成"按实际高度现算"才是根治。

### 验证

- **垂直中心差 = 0px**（改造前 7px）：浅色/深色两套主题下逐个控件实测
  `Top + Height/2` 全部落在同一条线（30）。
- **横向无重叠**：壳与内层 TextBox 天然重叠除外，其余控件两两不相交。
- **壳高 27px**（日期框 23 + 4），壳宽按新内缩量重算，右侧按钮紧接壳右缘 +20px。
- `irisvision-test` 四层全绿：构建 + 1137 条用例 + UI 探针
  （新增 V2.18.58 组 5 条：副标题已删 / 菜单栏单行比例 / 整行垂直居中 / 壳紧凑档 / 横向无重叠；
  原"壳高 ≥32"断言按紧凑档口径改写）+ 两轮冒烟。

## V2.18.57（2026-12-11）恢复所有弹窗的全屏毛玻璃背景模糊

> 用户要求："打开所有弹窗的背景模糊"
> （V2.18.55 曾按当时的要求把全站毛玻璃遮罩关掉，现在恢复。）

### 改动范围

1. **`Utils/AppTheme.cs` 静态构造：删掉 `KxFrostDialog.FrostOverlayEnabled = false`**
   - 库该属性默认就是 `true`，删掉宿主那行赋值即恢复全站毛玻璃遮罩。
   - **为什么删而不是改成 `= true`**：库默认值本来就是 true，宿主再写一遍等于
     "用宿主代码覆盖库默认"——将来库若按系统能力自动降级（Win7 / Win10 <19041
     不支持捕获排除），宿主会把它的判断顶掉。宿主只应表达"我不干预"。
   - 各窗体里的 `KxFrostDialog.ShowDialog` 调用点**一行都没改过**（V2.18.55 当时
     就是靠这个开关零改动关掉的），所以恢复后自动重新获得遮罩。

2. **`Views/PointWheelForm.cs`：删掉 `FrostEnabled = false`**
   - 该窗体**直接继承 `KxFrostForm`**、不走 `KxFrostDialog` 的全局开关，所以
     V2.18.55 是在构造里单独关的；恢复同样只删那一行，用基类默认 true。
   - 恢复后转盘弹窗打开时会截整屏 → 缩小 → 盒式模糊 → 叠磨砂色 → 放大铺满，
     转盘下方是被雾化但仍可辨认轮廓的产线界面。

### 为什么

- 毛玻璃遮罩的现场价值是"弹窗浮起时背景退到后景"，让操作员视线自然聚焦到弹窗，
  同时仍能辨认背后产线界面的轮廓（V2.18.41~54 一直是这个观感）。
- V2.18.55 关掉它的三条副作用依据（看不见背后界面 / 每次 ~100ms 延迟 /
  远程桌面糊成一片）在本次要求下让位于"要这个视觉效果"，故恢复。

### 验证

- **开关断言**：`FrostOverlayEnabled = True`；`PointWheelForm.FrostEnabled = True`。
- **遮罩真的被创建**：打开 `TextInputForm` 期间 `Application.OpenForms` 比之前多 **2**
  （遮罩窗 `KxFrostDialog+FrostOverlay` + 弹窗自身）——V2.18.55 关闭时只多 1。
- **模糊真的生效（像素级）**：抓遮罩自己绘制的 `_backdrop` 位图（1536×864），
  在铺了 40px 竖条纹的测试底图上实测**相邻像素平均差 2.5**（清晰条纹应 >30），
  即条纹边缘被彻底软化；导出的背景图目视确认"整屏雾化、轮廓可辨"。
  > 注意：**不能用 `CopyFromScreen` 截图验证**——`KxCaptureGuard` 会主动把遮罩
  > 排除出系统捕获（V1.8.2 设计，防"把自己的毛玻璃截进背景"的自反馈雪崩），
  > 所以屏幕上拍不到它，必须读 `_backdrop`。
- `irisvision-test` 四层全绿：构建 + 1137 条用例 + UI 探针
  （V2.18.55 的"已关闭"断言改写为 V2.18.57 的"已恢复"3 条）+ 两轮冒烟。

## V2.18.56（2026-12-11）"新建型号"改成圆形 + 号按钮（简洁、省宽度、更醒目）

> 用户反馈（附截图，红框圈住型号下拉右侧的"新建型号…"文字按钮）：
> "新建型号的按钮去掉吧，直接在红框处添加一个圆形的 + 号按钮，简洁易懂。
> 你好好设计下，设计的好看点，样式不一定按我的来，你好好设计下"

### 改动范围

1. **新增库外自绘控件 `Controls/CircleAddButton.cs`**（品牌蓝正圆 + 白色加号）
   - 为什么不用 `KxPillButton` 写个 `"+"` 字：① 正方形 + Capsule 虽然也是圆，但它按 Button
     走 `TextRenderer` 排版，单字符 `+` 在 30px 圆里会偏上偏右 1~2px（雅黑行高上下伸部
     不对称）；② 字符 `+` 会被 ClearType 挂一圈彩色亚像素边（纯蓝底上很明显）；
     ③ 自绘两条线能按直径算线宽，缩放到 1.25 倍时比例不变。
   - 圆底走 45° 双色渐变（左上略亮 → 右下略暗），比纯色块更像"可按的圆钮"；
     悬停 +7% 亮度 + 一圈内白描边，按下 −10% 亮度。

2. **尺寸定 24×24（不是与同行按钮等高的 30）**
   - **圆形实心块的视觉重量远大于同高的长方形按钮**：首版做成 30×30（与型号下拉/按钮等高），
     用户实拍反馈"这个 + 号按钮太大了吧"。
   - 24 是"一眼能点、又不喧宾夺主"的折中（1.25 倍缩放下 30px，仍远大于最小可点尺寸）。
   - 位置 `(238, 17)`：紧跟型号下拉（78+150=228，留 10px），Top=17 使中心 29 与下拉
     中心 29.5 对齐（差 0.5px 肉眼无差）。

3. **加号绘制两处像素级修正（8 倍 / 12 倍放大逐像素实测坐实）**
   - **线宽固定 2px 且取偶数**：GDI+ 画线时若线宽为奇数、圆心又落在整数坐标（24px 圆的
     圆心 12.0 正是像素边界），线条会跨两个像素各占一半 → 糊一层淡边、视觉偏左上约 0.5px
     （"加号不在圆心"）。取偶数后圆心 12.0 覆盖像素 11、12（中心正好 12.0），严格对称。
   - **画加号必须 `SmoothingMode.None`**：AA 模式下 Pen 边界像素会被半透明混合——线宽 2px、
     中心在整数坐标时理论覆盖两个完整像素，实测却只有**中间一行是纯白**、上下各挂一条
     50% 浅蓝淡边（纯白像素实测只有 1px 宽，视觉上"一根发虚的细线"）。关掉 AA 后 GDI
     严格按像素填充，实测两行纯白、零淡边。十字是水平/垂直线，本就不需要抗锯齿。
   - **实测数据**（离屏直调 `OnPaint`，24×24）：横臂占 y=11/12、竖臂占 x=11/12，
     两者像素范围都是 `[6..18]`，以 12 为中心严格对称；蓝色圆逐行中心恒为 12.0/11.5。

4. **`btnEditPointTable` 随之左移**：356 → 272（左侧按钮从 110px 缩到 24px，腾出 86px）。

5. **可发现性补偿（圆钮没有文字）**
   - 挂一条 ToolTip（"新建产品型号（建完自动选中，可接着用【点位表…】配点位）"）+
     设 `AccessibleName`（读屏软件可识别），两者都随语言切换同步。
   - **与 V2.18.29"删光所有 ToolTip"不冲突**：那次的诉求是"页面常驻说明 + 每格 ToolTip
     太多、看着烦"；这里只给这一个无文字控件挂一条悬停提示，平时不可见、不占布局，
     只解决"不知道那个蓝点是什么"的可发现性问题。
   - `ToolTip` 实例由窗体持有并在 `FormClosed` 显式 `Dispose`（它内部持有窗口句柄）。

### 为什么

- 配置类界面里"新建"是通用语义，一个蓝色圆加号人人看得懂；比"新建型号…"四个字
  省 86px 宽度，型号行更清爽（用户明确要求"简洁易懂"）。
- 顺手把"圆钮 = 实心块显胖"这条视觉经验固化进控件注释，避免以后有人"为了整齐"
  又把它改成与按钮等高的 30px。

### 验证

- 真实屏幕截图（浅/深色主题）+ 8 倍/12 倍放大逐像素测量：正圆、加号严格居中对称、
  圆外透父容器色、圆内部暗色像素 0.0%（无边缘杂色）；
- `irisvision-test` 四层全绿：构建 + 1137 条用例 + UI 探针 601 条
  （V2.18.56 新增 12 条：存在/正圆/尺寸上限/不重叠/垂直对齐/不越界/无文字/无障碍名/
  Region 已裁成正圆/逻辑已实现）；
- 冒烟两轮通过（首轮 `run-all` 出现一次"最大化按钮未置位"——AGENTS.md 记录的已知
  偶发时序问题，单跑 `smoke.ps1` 即通过）。

## V2.18.55（2026-12-11）输入框加高 + 按钮边缘杂色根治 + 去掉弹窗全屏毛玻璃遮挡

> 用户反馈三条（附截图）：
> ① "输入框 height 太小了，软件里很多这种输入框都有这个问题，你直接目检所有的界面吧"；
> ② "按钮的边缘有杂色，同样也是很多这种按钮都有这个问题"；
> ③ "去掉所有弹窗的全屏模糊背景遮挡吧，你看看封装的是否有预留这个显示隐藏的开关，没有建议加上"。

### 改动范围

1. **输入框加高（`KxPillInputConverter`，库 V1.8.7）**
   - **根因一（设计器偏矮）**：设计器里大批单行框只写 25px（96DPI 下系统 TextBox 的自然高），
     与工程里 34~48px 的按钮并排像"一条细线"（实测比例 0.44~0.53）。
   - **根因二（缩放基准取错，真正的主因）**：旧实现用 `tb.Height / BaseTextBoxHeight` 反推
     缩放比，但**单行 TextBox 的高度恒等于字体自然高、完全不随 `Control.Scale` 变化**
     （实测 1.25 倍下宽度 280→350、高度始终 20）→ 缩放比恒等于 1 → 壳永远停在设计高 23px。
     改为用**宽度**反推：`s = tb.Width / BaseTextBoxWidth`。
   - **根因三（文字偏上）**：`Control.Scale` 会把框高从 18 放大到 22（凭空多 4px），
     而单行 TextBox 文字恒定顶部对齐 → 多出的空白全堆在下方 → 文字贴上边。
     修复：居中模式下把框高**钉死在字体自然高**，改高度时同步补 `(旧高-新高)/2` 到 Top，
     保证文字视觉中心不动。
   - **壳高视觉下限 32px**（`KxPillInputConverter.MinShellHeight`，且 ≥ 字高+12）：
     低于下限时**只加高壳、不动文本框**（文本框仍在壳内垂直居中，事件/绑定/焦点/Tab/
     输入法全部原样——套壳方案的红线）。
   - 全站实测：**25 个输入框壳全部 ≥32px**，壳高/按钮高比例从 0.44~0.53 提升到 **0.83~1.00**。

2. **按钮边缘杂色根治（`KxPillButton`，库 V1.8.7）**
   - **根因**：抗锯齿绘制时，圆角路径边缘那一圈像素是"胶囊色 × 覆盖率 + 底层色 × (1-覆盖率)"
     的半透明混合。底层若从未被填充，混进去的就是**双缓冲位图的未初始化内容**（DIB 初值
     不定，实测是暗灰蓝）→ 圆角/端头出现一圈比底色更暗的杂色描边。实测主按钮
     Accent=(52,152,219)，边缘出现 (26,76,110)/(45,133,192) 的暗色带。
   - **修复**：在 `OnPaint` 开头**先铺父容器底色**（`KxThemeTokens.ResolveOpaqueBackColor`），
     再画胶囊本体。铺的是父色而非 BackColor——圆角外本来就该透出父色，铺 BackColor
     会把四角也填上、圆角"鼓出来"。
   - **另一层坑（踩过一次）**：本控件设了 `AllPaintingInWmPaint`，Button 的 WndProc
     **根本不调用 `OnPaintBackground`**（实测调用次数恒为 0）——首版修复写在那里完全不生效。
     `OnPaint` 才是唯一可靠的绘制入口（`KxCloseButton` 也是在同一位置铺底）。
   - 铺底前必须 `SmoothingMode.None`：GDI+ 在 AA 模式下光栅化 `FillRectangle` 会把矩形
     边界也做半透明混合（`KxCloseButton` 实测：左边缘出现 1px 浅色竖线）。
   - 实测：边缘"比 Accent 更暗"的像素从 **45.3% → 0.0%**（只剩正常的浅色 AA 过渡）；
     按钮内部仍是纯 Accent（0 偏差）。

3. **去掉所有弹窗的全屏毛玻璃遮挡（`KxFrostDialog` 库 V1.8.7 + 宿主）**
   - 库新增开关 **`KxFrostDialog.FrostOverlayEnabled`**（默认 true，保持向后兼容）：
     置 false 时 `ShowDialog` 早退为原生 `dialog.ShowDialog(owner)`——不创建遮罩窗、
     不截屏、不淡入，弹窗尺寸/位置/事件零变化。
   - 与既有 `KxFrostForm.FrostEnabled` 的区别：那个是"遮罩窗自己还要不要画模糊图"
     （关了仍是全屏纯色遮罩）；新开关是"**要不要遮罩这层窗**"（关了连遮罩都不创建）。
   - 宿主在 `AppTheme` 静态构造里设 `KxFrostDialog.FrostOverlayEnabled = false`，
     **各窗体里的 `KxFrostDialog.ShowDialog` 调用点一行都不用改**。
   - `PointWheelForm` 是**直接继承 `KxFrostForm`**、不走 KxFrostDialog，故在构造里单独
     设 `FrostEnabled = false`：仍是全屏窗（转盘全屏居中、点空白不穿透），但背景退回
     纯色 + 淡入，不再截整屏模糊。
   - 实测验证：`FrostOverlayEnabled=False`；打开弹窗期间 `OpenForms` 只比之前多 1
     （弹窗自己），**确认无遮罩窗创建**。

4. **数字框字号微调（`UiRound.StyleNumericUpDowns`，V2.18.55 新增）**
   - `NumericUpDown` 的高度是**系统按字体算死的**（设 Height / AutoSize=false 都无效，
     实测设 34 仍是 25；只有字体 10pt→12pt 才变 29），故加高唯一手段是加字号。
   - 折中取 **+0.5pt**（10pt → 10.5pt，高 25 → 26~27）：只求"不再明显偏矮"，
     不破坏与同行标签/输入框的视觉权重（直接跳到 12pt 会让数字比旁边的字还大）。
   - 幂等（Tag 标记防累加），只处理"字号跟随窗体默认"的（宿主显式定制不动）。

### 为什么

- 输入框"矮"和按钮"杂色"是**同一个层面的问题**：都是库内自绘控件在"看起来差不多"的
  外观下藏着的几何/绘制细节缺陷，靠逐个窗体改样式永远改不干净 → 统一在库/统一入口修。
- 输入框的根因尤其隐蔽：不是"没做垂直居中"，而是**缩放基准取错了维度**（单行框高度
  根本不随 Scale 变），导致居中逻辑一直在用错误的壳高算。

### 验证

- 真实屏幕截图逐窗体目检（12 个窗体 × 浅/深色）：输入框高度与文字居中、按钮边缘干净；
- 库内 4 倍放大 + 逐像素取样对照：按钮边缘脏像素 45.3% → 0.0%；
- `irisvision-test` 四层全绿：构建 + **1137 条**用例 + **UiProbe 592 条**
  （新增 6 条：按钮边缘杂色 ≤5% / 按钮内部纯 Accent / 筛选条壳高 ≥32 /
  登录窗壳高 ≥32×2 / 壳高 ≥ 字高+12 / 毛玻璃开关已关 + 库属性存在）；
- 临时目检 harness 与 `bin\Debug\cc_*` 已清理干净。

## V2.18.54（2026-12-11）窗口/点位配置页就地新建产品型号（不必再绕去设置页）

> 用户需求："这个页面我希望你能在用户点击选择已有型号的基础上还能直接创建新的型号，
> 即这个页面也能新建型号，和【产品型号配置】这个页面新增型号的功能一样。"

### 改动范围

1. **`WindowPointForm` 型号行新增【新建型号…】按钮（`btnNewModel`）**
   - 位置：型号下拉右侧（238,14）、【点位表…】左侧，四个控件连排同一行
     （型号下拉 → 新建型号… → 点位表… → 右侧恢复默认），互不重叠、不越界；
   - 点开弹轻量输入框填型号名，建完**自动在下拉里选中它**并重建矩阵
     （新型号没有点位表 → 窗口数塌成 1 个空窗口，正是"从零开始配"的起点），
     接着用【点位表…】建点位即可，全流程不离开本弹窗。
2. **新增 `Views/TextInputForm.cs` + `.Designer.cs`（通用单行输入弹窗）**
   - 工程此前没有通用输入框（补录序列号走 `SerialInputForm`、型号维护走整表弹窗），
     为"输入一个型号名"弹整张型号表太重，故抽这个通用小窗；
   - 外观对齐 `SerialInputForm`（蓝横幅 + 白面板 + 蓝主按钮），回车=确定、Esc=取消；
   - **校验规则由调用方以委托传入**（`Func<string,string>`：返回 null=通过、返回文案=不通过），
     本类只做"非空兜底 + 报错留在窗内"，便于复用到其它输入场景。
3. **`ConfigStore.RegisterProductModels`（新增纯函数）**
   - 把一批新建型号登记进 `plc.modelIndexes`（型号集合的唯一权威），
     序号 = 现有最大 + 1（与 `EnsureModelIndexes` 补号规则一致）；
   - 幂等：同名（忽略大小写）不加行；空名/null 元素忽略；`cfg.Plc` 为 null 时兜底建段。
4. **`SettingsForm` 在弹窗返回 OK 时统一落库（`EnsureNewModelsRegistered`）**
   - 弹窗只记录"用户建了哪些名字"（`WindowPointForm.NewModelNames`，返回副本），
     **点【取消】/直接关窗整体丢弃**——与点位表/窗口映射的"副本式编辑"口径一致；
   - 回到设置页 OK 分支才写映射表，再调 `SyncProductModelsFromIndexes` 同步候选列表
     （两处必须一起动，否则出现"新建的型号保存后不见了"）。
5. **名称校验四条规则（`WindowPointForm.ValidateNewModelName`，纯函数）**
   - 不能为空；不能与已有型号重名（忽略大小写）；
   - 长度 ≤ `plc.productModelLen × 2`（每寄存器 2 个 ASCII 字符，默认 5 → 10 字符）——
     超长会被 `PlcService.WriteProductModel` **静默截断**，界面与 PLC/MES 看到的型号就不一致了；
   - 只允许可见 ASCII（0x20~0x7E）——型号区按 ASCII 打包，中文会被替成 `?`。

### 为什么

- 用户在配窗口点位时才发现"这个型号还没建"，旧流程要退出弹窗 → 回设置页 →
  开"产品型号配置…" → 新增一行 → 确定 → 再打开本窗，来回四趟；
- 型号集合的唯一权威是 `plc.modelIndexes`，新建型号必须走同一条路落库，
  否则候选列表与映射表会漂移（表现为"新建的型号保存后不见了"）。

### 验证

- 真实屏幕截图目检：浅色/深色两套主题下型号行四控件排布正常、输入框文字垂直居中；
- `irisvision-test` 全绿：TestRunner **1137 条**（新增 23 条：`RegisterProductModels`
  登记/序号/幂等/空值/无 Plc 段 共 13 条，`ValidateNewModelName` 空名/重名/超长/非 ASCII/
  边界 共 10 条）、UiProbe **586 条**（新增 12 条：输入弹窗构造/文案/预填/提示隐藏/校验器，
  型号行三控件几何不重叠、`NewModelNames` 副本语义）；
- 临时目检 harness 用完已删，`bin\Debug` 与临时目录无残留。

## V2.18.53（2026-12-11）点位表改大表格弹窗（一眼看清全量点位）+ 清理已删型号的孤儿映射表

> 用户反馈旧【点位表…】弹窗："这个弹窗我觉得并不直观，让用户乍一眼看完不知道作用是什么。
> 我想让你直接优化为一个大弹窗，里面根据内容多少生成对应的行和列的点位相机程序号对应的表格，
> 让用户直接一目了然，然后支持用户在表格里新增行，并能直接修改每行表格中的内容，
> 当然所有修改必须点击保存按钮才会生效，没有点击保存直接退出，不生效不落盘。"

### 改动范围

1. **新增 `Views/PointTableForm.cs` + `.Designer.cs`（大表格弹窗，取代 V2.18.36 的三行小窗）**
   - **一行 = 一个点位**，四列：**相机**（下拉，Value 存 CameraId 整数）/
     **点位号**（1~9999 整数）/ **程序号**（下拉：【不切换】=-1 + 0~127）/
     **所在窗口**（只读，显示该点位挂第几号窗，"—"=未分配）；
   - 打开即全量列出（按"相机列表顺序 + 点位号升序"），**21 个点位一屏看完不用滚**；
   - 【新增行】末尾追加（相机跟随当前行、点位号=该相机最大+1、程序号=不切换）；
     【删除选中】/ Delete 键删行（支持 Ctrl/Shift 多选）；
   - **每格可直接改**（EditOnEnter + 双击进编辑）；
   - **【保存】才生效**：内部再深拷贝一份点位表，未点保存（取消/关窗）时
     `Saved=false`、`ResultTables=null`，调用方拿不到任何数据 → **不生效、不落盘**；
   - 保存校验：点位号必须 1~9999、**同相机点位号不可重复**（重复会让运行时反查落空、
     两扇窗抢同一点位）；整表清空需二次确认（清空后该型号窗口数会塌成 1）。
2. **`WindowPointForm.OpenPointTableEditor` 改为调用新弹窗**
   - 三层编辑副本（红线）：`PointTableForm` 内部副本 → 本窗 `_programEdits` →
     点本窗【确定】才由 `OnOk` 写进相机配置。任一环节取消都不改配置；
   - 增删点位统一走 `ApplyPointTableChange`（重算窗口数 / 清悬空映射 / 新点位自动落空窗 /
     重建矩阵），不另写一套重排逻辑；
   - 删除已无引用的 `CountStations`（旧弹窗专用）。
3. **`ConfigStore.EnsureWindowPointMaps` 补"清理孤儿型号表"（V2.18.53）**
   - 现场问题：在"产品型号配置…"里删掉型号后，`display.windowPointMaps` 里那张同名表
     **永久残留**——该方法此前只"补"不"删"，而循环只遍历"候选型号 ∪ 当前型号"，
     孤儿表压根不在遍历范围，谁也删不到它（表现为"删了型号，配置里还能搜到"）；
   - 现在补表前先反向清一遍：型号不在候选集合里的表一律移除（并记一条 Info 日志）；
   - **边界**：候选集合为空（配置异常/尚未初始化）时**不清理**，避免把用户表全删光。
4. **深色主题适配两处坑（实拍坐实）**
   - `DataGridViewComboBoxColumn` 默认 Standard 模式由系统 ComboBox 引擎绘制、
     **忽略 `DefaultCellStyle.BackColor`** → 深色下整列白底 + 浅色文字几乎看不见；
     改 `FlatStyle=Flat` 后走单元格自绘路径；
   - 即使 Flat，下拉小箭头仍由系统按钮渲染器画（白方块），深色下像白斑 →
     `CellPainting` 里连箭头一起自绘（V 形折线 + 主题色）。
5. **高度自适应（`AdjustHeightToRows`）**
   - `Control.Scale` **不缩放 DataGridView 的行高**（行高是固定像素），
     只按构造期估算定高会在放大 1.25 倍后留一大片空白（实拍：21 行时下方空 170px）；
   - 改为 `FitDialog` **之后**按真实行高重算客户区高并重新居中，上限=工作区 88%
     （超出交给表格内部滚动条，绝不把【保存】挤出屏幕）；空表保底 3 行高度。

### 为什么

- 旧弹窗只有"每台相机一行：已有点位/起点/终点/默认程序号"，用户看完只知道"能批量补区间"，
  看不到**该型号到底有哪些点位、每个点位对应哪个程序号、挂在哪个窗口**——而这些才是现场
  真正要核对的东西；改成全量表格后打开即可核对，不需要再靠"双击格子逐个看"。
- 点位表是"窗口↔点位映射"与"运行时切程序"的共同源头，它的增删必须走统一收口
  （`ApplyPointTableChange`），否则窗口数、悬空映射、格子徽标会各自漂移。

### 验证

- 真实窗体实拍三态（21 点位全表 / 空表新建型号 / 深色主题），浅深两套配色均一致、无留白；
- `irisvision-test` 全绿：TestRunner **1114 条**（新增 3 条孤儿型号表清理断言）、
  UiProbe **574 条**（新增 20 条点位表弹窗断言：铺行/列值/所在窗口/新增行/删除行/
  未保存不回传/保存回传/深拷贝隔离）；
- 临时目检 harness 用完已删，`bin\Debug` 与临时目录无残留。

## V2.18.51（2026-12-11）登录框文字垂直居中真正修复（V2.18.50 取错了"自然高度"）

> 用户第二次实拍："还是没有上下居中对齐，你看看账号密码的输入框"。
> V2.18.50 把文本框缩到"FixedSingle 自然高 25px"并在壳内居中（框与壳上下 10/10），
> 但**文字在文本框内部仍偏上**：单行 TextBox 文字恒定顶部对齐，文字真实高度是
> `BorderStyle=None` 的 **18px**，框比字高 7px → 空白全堆在文字下方。

### 改动范围

1. **库 V1.8.6（`KxPillInputConverter`）**
   - `tb.BorderStyle = BorderStyle.None` 上移到取自然高**之前**，随后
     `naturalTextHeight = tb.PreferredHeight`（实测 10pt 雅黑 = 18px = `Font.Height`）；
   - 居中阈值 `+4` → `+8`：None 自然高 18，普通 25px 单行框（25 < 26）继续走旧几何，
     零回归；
   - `Kaleidoscope.UI.WinForms.csproj` 版本 1.8.5 → 1.8.6（远程 V1.8.4/V1.8.5 已被
     KxRoundPath/KxTitleBar 占用，本修复改号 V1.8.6，两轮合并为一个版本）。
2. **UiProbe ⑭ 组**：新增"文本区高 ≤ 字体高 + 6"断言（1.25 倍缩放后 22 ≤ 24；
   V2.18.50 口径的 31 会被当场抓出），组头注释同步两轮口径。
3. **登录窗体布局**：坐标与 V2.18.50 相同，未再调整。
4. **冒烟脚本加固（`smoke.ps1`）**：主窗体【还原】/【最大化】判定由"发一次
   `SC_RESTORE`/`SC_MAXIMIZE` + 固定等 700ms"改为**轮询窗口状态 + 最多重发 3 次**
   （共约 4.5s）——实测第二轮偶发"点还原后仍是最大化"假红（第一轮同链路通过），
   根因是进程启动忙期/系统动画把系统命令消息吞掉；产品代码无需改动。
5. **合并库 V1.8.4 带来的"双重平移"修复（`Utils/UiRound.RoundPath`）**：库 V1.8.4 起
   `KxRoundPath.InnerPath/RoundRectPath` 已按 `rect.X/Y` 平移路径（内部 TranslateTo），
   而宿主自 V2.18.21 起在 `RoundPath` 返回后又补过一次平移——两处都平移就是**双重偏移**：
   点位方块、下拉悬停高亮、拖拽幽灵会被画到两倍坐标处。本次删除宿主那次补平移
   （直接转发库结果），`TranslatePathTo` 注释改为"只给库入口不收矩形的场景用"；
   `RoundStrokePath(Rectangle,…)` 因库 `StrokePath` 只收宽高、必须继续由宿主补平移。
   `UiProbe` 新增 ⑮ 组 5 条包围盒断言（非零矩形/胶囊/描边/零偏移/库裸入口）锁死。

### 为什么

- `PreferredHeight` 是"刚好装下文字"的高度，比它高的部分全部堆在文字下方；
- FixedSingle 的 25px 含边框与内边距，是"控件自然高"、不是"文字高"，两者混用
  就会让文本区永远多出 7px 空白。

### 验证

- 真实窗体实拍（1.25 倍）：壳 `(141,28,298,42)`、文本框 `(164,38,252,22)`，
  **上下留白 10/10**；截图目检 "dev" 在胶囊正中；
- 壳底 → 复选框 19px、复选框 → 按钮顶 17px（视觉均匀）；
- `irisvision-test run-all` 全绿（构建 + 用例 + UI 交互 + 两轮冒烟）；
- UiProbe 新增 ⑮ 组 5 条（UI 用例总数 548 → 553），圆角路径包围盒断言全 PASS
  （锁死宿主/库双重平移）。

## V2.18.50（2026-12-11）登录窗体输入框文字垂直居中 + "记住密码"上下间距调匀

> 用户实拍两张登录窗体截图：① 用户名框里 "dev" 贴着上边框（框加高到 34px 后文字没跟着居中）；
> ② "记住密码"离上方密码框近、离下方【登录】按钮远，看着"间距不对"。
> 根因是 V2.18.49 "输入框加高"的收尾没做：**WinForms 单行 TextBox 的文字恒定顶部对齐**
> （实验坐实），把框拉高只会让文字留在上面；复选框是 AutoSize（字体不随 `UiLayout.FitDialog`
> 缩放），位置要按缩放后的屏上视觉重新算。

### 改动范围

1. **库侧 V1.8.6（第一轮）：文本框在壳内垂直居中（`KxPillInputConverter`）**
   - `ApplyShell` 不再让 TextBox 撑满壳高，而是只保留**字体自然高度**
     （`tb.PreferredHeight`）；⚠️ 本轮取值口径有误（在 `BorderStyle=None` **之前**取，
     FixedSingle 的 10pt 雅黑 = 25px，比真实字高多 7px），已被 V2.18.51 修正为
     "改 None 之后再取"；位置 `textTop = (壳高 - 文本高) / 2`。
   - `centerText` 判定：`!Multiline && Dock != Fill && 框高 >= 自然高 + 4`
     （阈值 V2.18.51 起改 +8）。
     **多行框必须排除**（开发者模式日志区：`PreferredHeight` 对多行框只返回单行高，
     按它居中会把日志压成一行）；**`Dock=Fill` 的框也排除**（尺寸由容器决定，改了会被布局
     改回去，壳再按"被拉高的框"反推就会撑出面板）。
   - `KxPillShell` 新增三个基准 `BaseTextBoxHeight / BaseHeight / BaseInset`，
     `SyncShellBounds` 按 `s = 文本高 / 自然高` 反推壳高与内缩——`UiLayout.FitDialog`
     反复缩放仍幂等、不双重放大（V1.8.1 口径不变）。
   - 普通单行框（≈25px、未加高）`centerText=false`，几何与旧版逐像素一致（零回归）。
2. **登录窗体重排（`LoginForm.Designer.cs`）**
   - 登录面板：用户名 y=22 / 密码 y=68 / **记住密码 y=117** / 按钮行 y=149（登录）、151（修改密码）。
     屏上（1.25 倍）密码框壳底 → 复选框 19px、复选框 → 按钮顶 17px，差 2px。
   - 改密码面板：三行 14/60/106（行距 46 = 34 框 + 12 净距）、提示 y=146、按钮行 168/170。
   - 两面板内容最低点 206 < 面板可视高 232，底部余量充足，不裁切。
3. **回归锚点改口径（`UiProbe` ⑭ 组）**
   - 删除"框高 ≥32""壳高 = 框高 + 4"（已被新口径推翻）；
   - 新增：壳不缩水（≥ 文本区高 + 8）、文字在壳内上下/左右留白差 ≤2px、
     "记住密码"上下间距差 ≤6px。

### 为什么这么做

- **不能靠内边距让单行 TextBox 文字居中**：文字绘制原点由系统固定，`Padding` /
  `EM_SETRECT` 对单行框无效（实验坐实）。唯一可靠做法 = "框只占自然高度 + 外壳承担设计高度"。
- **壳高不能被文本框带着缩**：V2.18.49 的"壳高 = 框高 + 4"依赖框被显式加高；框改回自然高度
  （25）后壳会跟着缩到 29，视觉上又回到"输入框太矮"的老问题。故壳高固定取宿主设计值
  （34×scale），文本框在壳内居中。

### 验证

- MSBuild Debug 构建通过（`IrisVision -> bin\Debug\IrisVision.exe`）。
- `irisvision-test run-all` 全绿（耗时 48.8s）：构建 + TestRunner（1078 条）+ UI 交互
  （**547** 条，⑭ 组 15 条全 PASS）+ 两轮进程冒烟。
- 真实窗体实拍（1920×1080、FitDialog 1.25 倍）：文字在壳内上下留白 5/6px、左右 24/24px；
  密码框壳底 → 复选框 19px、复选框 → 按钮 17px；链接按钮常态边缘全白（无描边/无底色）。

## V2.18.49（2026-12-11）修"产品型号删除不生效"＋登录窗体输入框加高/链接按钮去杂色

> 现场两个反馈：①【产品型号配置…】勾选 Z121-A 点【删除选中】，弹窗里删了、保存后又出现；
> ② 登录窗体输入框太矮（25px）看着局促，【修改密码】/【返回登录】按钮边缘有一圈发花的灰边。

### 改动范围

1. **型号删除真正生效（`ConfigStore` + `ModelIndexEditForm` + `SettingsForm` + `MainForm`）**
   - **数据层根因**：`ConfigStore.EnsureModelIndexes` 每次加载/保存都会把
     `DefaultProductModels()` 四个预置型号**无条件补回**映射表；`SettingsForm.OnSave` 又把
     `_currentModel` 追加回 `ProductModels`——两层叠加让用户删掉的型号"复活"。
   - **口径定稿**：**`PlcConfig.ModelIndexes` 是型号集合唯一权威**；`ProductModels` 由映射表
     同步重建；`DefaultProductModels()` 只作首次启动/空配置默认值，**不是保留名单**。
   - `EnsureModelIndexes` 移除 `DefaultProductModels()` 补号，只补"配置里明确存在"的型号
     （`ProductModels` ∪ 当前型号）。
   - 新增 `ConfigStore.SyncProductModelsFromIndexes(cfg, currentModel)`：映射表 → `ProductModels`
     重建（保持表格顺序、去空、忽略大小写去重）；当前型号被删时回落映射表第一个；
     映射表为空时不动候选（交 `ApplyDefaults` 空表兜底）。
   - `SettingsForm`：型号配置弹窗确定回调与保存前各调一次 Sync；删除"把 `_currentModel`
     追加进 `ProductModels`"的旧逻辑；WindowPointForm 型号候选不再 `Union` 预置型号。
   - `MainForm.InitModelCombo`：主界面标题栏型号下拉候选只取 `_config.ProductModels` + 当前型号。
   - **UI 层**：`ModelIndexEditForm` 删除判据改读 `ReadCellValue`（编辑态优先
     `EditedFormattedValue`，异常回退 `Value`），新增 `IsCellChecked` 兼容 bool/字符串两种勾选
     形态；`OnOk` 收集值同用 `ReadCellValue`（禁止各处各写一套）。
   - **防呆**：弹窗点确定至少保留一个型号——全删会让 `ApplyDefaults` 的空表兜底把预置型号
     播种回来，又变成"删光后全体复活"。

2. **登录窗体输入框加高（`LoginForm.Designer.cs`）**
   - 五个输入框（用户名/密码/原密码/新密码/确认密码）`AutoSize=false` + 显式 **34px** 高
     （单行 TextBox 默认 `AutoSize=true`，设计器写 34 会被字体压回 25）。
   - 两个面板按加高后的框逐行重排：登录面板 用户名 y=22 / 密码 y=68 / 记住密码 y=108 /
     按钮行 y≈144；改密码面板 原密码 y=18 / 新密码 y=58 / 确认 y=98 / 提示 y=138 /
     按钮行 y≈160；标签 y = 输入框顶 + 7~8 保持垂直居中，底部余量 ≥30px 不裁切。
   - 圆角外壳由 `KxPillInputConverter` 自动跟随（**V2.18.49 当时**为"壳高 = 框高 + 4"；
     V2.18.50 已推翻：框只占字体自然高度、壳保持设计高、文字在壳内垂直居中）。

3. **链接按钮去杂色（`UiRound` + `LoginForm`）**
   - **根因**：`UiRound.StyleButtons` 把没有语义标记的 `KxPillButton` 当"次按钮"刷成浅灰胶囊
     + 1px 灰描边，就是【修改密码】【返回登录】边缘那圈发花色。
   - `UiRound` 新增 `LinkButtonTag` 语义标记 + `StyleOnePillButton` 链接档：常态底取主题
     `Surface`（与父面板同色、视觉等同无底；**必须是实色**——`KxPillButton.OnPaintBackground`
     是空实现，`Color.Transparent` 会露出双缓冲缓冲区的脏色）、`BorderWidth=0`、品牌蓝字、
     极淡蓝悬停/按下底（浅/深主题各一套）。
   - 两个按钮 Designer 里 `Tag = UiRound.LinkButtonTag`；`ApplyLanguage` 按文字实测宽度收缩
     （`KxPillButton` 文字恒**居中**绘制、`TextAlign` 无效，按钮宽 100 时文字会飘在中间）。
   - 为什么用 Tag 语义标记而不是窗体里手设颜色：`StyleButtons` 在构造末尾/换肤/Shown 都会
     幂等重刷，手设颜色会被下一次刷新覆盖。

### 验证

- MSBuild Debug 构建通过（`IrisVision -> bin\Debug\IrisVision.exe`）。
- `irisvision-test run-all` 全绿（构建 + 回归用例 + UI 交互 + 两轮进程冒烟）。
  - TestRunner：更新 `EnsureModelIndexes` 断言（预置型号不再补回），新增
    `SyncProductModelsFromIndexes` 四条（候选同步 / 当前型号保留 / 删除当前型号回落 /
    空表不动候选）。
  - UiProbe ③：补"编辑态勾选后立刻删除"真实点击路径（反射
    `DataGridView.OnCellContentClick`，断言 `EditedFormattedValue=True`、`Value=False` 时
    仍能删除勾选行，并用"勾选非默认选中行"区分"按勾选删"与"按选中行删"）。
  - UiProbe ⑭（新增）：登录窗体 11 条锚点——五框 `AutoSize=false` / 高 ≥32 / 外壳高 =
    框高 + 4 / 链接按钮 Tag、`BorderWidth=0`、`Surface` 底、品牌蓝字 / 提示行不压按钮。

## V2.18.48（2026-12-11）客户换型：U171 更名 U171-A、Z121 拆分为 Z121-A/B/C（含旧配置自动迁移）

> 客户下发改型方案：产品侧 **U171 只保留 U171-A 一款**；**Z121 按上相机程序差异拆成
> Z121-A / Z121-B / Z121-C 三个型号**（下相机三者完全相同）。型号名是"相机点位表 →
> 程序号"与"窗口↔点位映射"的查表键，改名/拆分必须连默认映射、PLC 型号序号、现场旧配置
> 一起处理，否则切型号查不到表 → 窗口数塌缩、触发前不切程序（拍出无意义图）。

### 改动范围

1. **型号体系（`AppConfig`）**
   - `ProductModel` 默认值 `"U171"` → `"U171-A"`；
   - `DefaultProductModels()` 改为 `U171-A / Z121-A / Z121-B / Z121-C`（旧 `U171`/`Z121` 删除）；
   - `DefaultModelIndexes()`：Z121-A/B/C **共用旧 Z121 的序号 1**（客户确认 PLC 不区分三者，
     梯形图零改动）、U171-A 沿用序号 2。
2. **默认相机点位表（`CameraConfig.DefaultCameras`）**
   - 上相机 U171-A（17 条）：**点位 5/6 由 P002 改为 P004**（客户最新定稿），其余 15 条与旧
     U171 表逐项一致（点1→P000、点2→P001、点3/4→P002、点7→P003、点8→P005、点9→P006、
     点10→P008、点11→P009、点12/13/15/16→P010、点14→P011、点17→P012）；
   - 上相机 Z121-A/B/C（各 18 条）：A=旧 Z121 原表（点7→P019、点8→P020）；
     B 仅点7/8 改为 P030/P030；C 仅点7/8 改为 P031/P020；其余 16 条三者相同；
   - 下相机 U171-A 保持 1~4→P000~P003；Z121-A/B/C 均为 1~3→P005~P007（三者相同）。
3. **现场旧配置自动迁移（`ConfigStore.ApplyDefaults`，加载/保存共用，幂等）**
   - `MigrateZ121Split`：删除相机旧 `Z121` 表并按默认相机补 A/B/C 三张；
     型号候选原位置替换、当前型号 `Z121→Z121-A`、PLC 序号改名并补 B/C 同号；
     `WindowPointMaps` 旧 Z121 表（含 `ExtraWindows` 与手工拖拽布局）**深拷贝**给 A/B/C
     （三个型号不共享 `WindowPointItem` 引用，编辑一个不会连带改另外两个）。
   - `MigrateU171Rename`：删除相机旧 `U171` 表并按默认相机补 `U171-A`（自动带入点位 5/6
     新程序号）；型号候选/当前型号/PLC 序号原位改名；`WindowPointMaps` **直接改名**保留现场
     窗口布局（点位集合未变）。
   - 两个迁移均排在 `ProductModels` 兜底与 `EnsureModelIndexes` **之前**（否则旧名会被兜底
     逻辑"反向回流"回候选列表）；现场已手工建同名新表时保留现场版本；自定义型号（如 `daf`）
     的候选/序号不动。
4. **注释/界面文案**：主窗体/设置页/开发者模式/型号配置弹窗中旧型号示例统一为
   `U171-A`/`Z121-A`（含 S7 测试页默认型号框 `Z121-A`），DocShot 培训配图模拟数据同步。
5. **文档同步**：`README.md`、`docs/IrisVision.md`（含第八部分版本记录）、`AGENTS.md` 同步
   新型号体系；操作员手册、客户技术手册、上位机 PLC 通信接口定义文档中的型号表述
   （候选列表、窗口总数、`40007` 序号示例与 ASCII 编码示例）一并更新，两份手册 PDF 重新生成。

### 验证

- MSBuild Debug 构建通过（`IrisVision -> bin\Debug\IrisVision.exe`）。
- `irisvision-test run-all` 全绿：构建 + 回归用例 + UI 交互探针 + 两轮进程冒烟。
  - TestRunner ③ 补"默认候选=四型号 / 序号 Z121-A/B/C=1、U171-A=2"断言；
    ⑥ 补 U171-A 点位 5/6→P004 锚点；⑱ 新增旧配置迁移用例（Z121 拆三型号保留额外窗口
    与手工布局、A/B/C 深拷贝不共享引用、U171 改名带入新程序号、`daf` 不受影响、二次迁移幂等）。
  - UiProbe 型号下拉/程序号/增加窗口等用例按新型号名同步。
- 开发机 `bin\Debug\Config\appconfig.json`（旧 `U171`/`Z121` + 自定义 `daf`）启动后
  自动迁移：候选项为新四型号、`daf` 序号与点位不动、旧型号表/映射无残留。

## V2.18.47（2026-12-06）产品型号配置表格列宽铺满（修"列表没有充满整个区域"）

> 用户实拍"产品型号配置"弹窗：表格三列只占表宽的左 80%，右侧留出一条白带，
> 要求"列表要充满整个区域"。

### 改动范围

- **`ModelIndexEditForm` 表格 `grid` 改 `AutoSizeColumnsMode = Fill`**
  （三列按 `FillWeight` 56 : 128 : 200 分满整表宽，约等于原 56/128/200px 的设计比例）。
  - **根因（与 V2.18.46 开发者模式账号表同一条规律）**：`UiLayout.FitDialog` 用
    `Control.Scale` 等比放大窗体，但 **DataGridView 的列宽是像素值、不随 `Control.Scale` 缩放**。
    设计时三列 56+128+200 = 384 恰好等于表宽 384，放大 1.25 后表宽 480、列宽仍 384
    → 右侧多出 **96px** 白条；缩小到 0.8 时反过来会挤出横向滚动条。
  - **为什么用 Fill 而不是把 Width 一起乘缩放比**：列宽是"内容决定"的量，
    让 DataGridView 自己按可视宽分配最稳（宿主屏幕适配、高 DPI、语言切换都不用再算）；
    开发者模式账号表（V2.18.46）、SettingsForm 三张相机/扫码枪表、报表窗、用户管理窗
    全部已是 Fill，本表是唯一遗漏，改后全工程口径统一。
  - **MinimumWidth 兜底**（44 / 56 / 80，合计 180 < 0.8 倍时的表宽 307）：
    只防表头文字被截，不会在小屏挤出横向滚动条。

### 验证

- 探针实测（2560×1440，FitDialog 1.25）：改前 `colWidthSum=384 / gridClientW=480`
  （右侧空白 96px）；改后 `70+159+248=477 / 480`（仅剩边框 3px），列宽随表宽自动分配。
- `irisvision-test run-all` 全绿：构建 + 回归用例 1078 + UI 交互 **527** + 两轮冒烟；
  UiProbe ⑫ 组新增 3 条锚点（Fill 生效 / 列宽合计铺满 / 表格右缘不出窗体）。
- `docs/images/modelindex.png` 按新界面重拍，目检右侧白条消失、三列宽度协调。

## V2.18.46（2026-12-06）修"数字框左侧边框被遮挡"＋开发者模式账号表/两页布局优化

> 用户实拍：系统配置页"显示窗口行 / 列"两个数字框**左侧边框不见了**（顶/底/右都在，
> 唯独左边），并要求优化；另追加"整体目检一遍，确认所有页面弹窗都修改优化到位"。

### 改动范围

1. **数字框左侧边框（根因在库，库升 V1.8.3）**
   `KxPillInputConverter` 递归把 NumericUpDown 内部系统编辑框 `UpDownEdit`（TextBox 子类）
   也套了圆角壳：壳左缘 = `tb.Left - inset`，伸出父控件边界十几像素，白底把
   NumericUpDown 自绘的左边框整条盖白。未缩放时 Edit 只有 13px 高（<16 被"太小不套"
   拦下）、`UiLayout.FitDialog` 放大 1.25 后涨到 21px 就必现——所以是"某档分辨率才有"。
   库内 `ApplyShell` 加 `parent is UpDownBase || parent is ComboBox` 跳过。
   影响面：本工程全部含 NumericUpDown 的弹窗（系统配置 行/列/PLC端口、存图保留天数、
   窗口点位【数量】、S7 中转配置十余个数字框）一并修复。
2. **开发者模式账号表**
   - 列宽改 `AutoSizeColumnsMode=Fill`：原 180/160/100/280 = 720px 固定像素，
     **DataGridView 列宽不随 `Control.Scale` 缩放**，窗口缩到 0.8 时表格只剩 589px
     → 出横向滚动条、吃掉一行高度（第二个账号被切一半）；
   - 表格高 78 → 150：内置 admin / dev / Operator 三个账号原本一屏只看到 2 行，
     第三个要滚轮翻，现场容易误以为"账号丢了"；组高 156 → 228、组内底部一行下移、
     `grpCamera`/`grpScanner`/`grpPlc` 整体下移 72px（`tabHmi.AutoScroll` 兜底，小屏照旧可滚）。
3. **开发者模式两页横向滚动条**
   分组宽 768 + 左偏移 8 = 776 > TabPage 可视 771（扣竖直滚动条 17）→ 页1 底部多一条
   横向滚动条。窗体 `ClientSize` 820→840、`tabMain` 796→816、`tabHmi`/`tabS7` 788→808，
   给竖直滚动条留出余量（**内部控件一个没动**）。
4. **培训配图文案**
   DocShot 报表截图的状态栏原写死"最多显示 2000 件"，实际配置 `report.maxRows=5000`
   → 改为反射读取 `ReportService.MaxRows`，避免培训文档图与现场界面对不上。

### 验证

- `irisvision-test run-all`：构建 + 回归用例 1078 + UI 交互 524 + 两轮冒烟**全绿**。
- 全量重拍 `docs/images/` 12 张界面图，并补拍 DocShot 未覆盖的 5 个窗体
  （S7 中转配置 / 用户管理 / 软件授权 / 修改密码页 / 光环转盘弹窗）与开发者模式两页，
  逐张目检：无遮挡、无裁切、无横向滚动条。

## V2.18.45（2026-12-06）毛玻璃改"按需刷新"（库 V1.8.2）：修背景一直闪 + 截图时弹窗消失

> **背景（用户原话）**："**这个页面和上一级页面打开后背景一直闪**"，
> 以及"**截图时打开的页面/弹窗会消失，只能截到上一级弹窗**"。
> 两条都是 V2.18.43 接入的"真·实时毛玻璃（库 V1.8.1）"带来的副作用：
> ① 每 300ms 重截一帧，且 V1.8.1 把"模糊 ~95ms"也包在
> `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` 捕获排除作用域内 → 窗口约 **1/3 时间
> 对截图工具不可见**；`WindowPointForm` 遮罩 + `PointWheelForm` 遮罩两层叠加时几乎必丢，
> 用户截图只能截到没有被排除的那一层；
> ② 两层遮罩各自轮询、各自只排除自己 → A 的截图把 B 截进背景、B 的截图又截到 A 的新背景，
> 两层互相驱动、帧帧都不同，肉眼看到的就是"背景一直在闪"。

### 改动范围

- **库 `KxFrostForm.LiveRefresh` 默认值 true → false（V1.8.2 核心）**：
  - 默认走**按需刷新**：打开时 `PrepareBackdrop()` 截一帧静态背景；
    `KxFrostDialog` 最小化→恢复时 `ResumeLiveRefresh()` 补一帧；
    宿主也可显式 `RefreshLiveFrameNow()` 随时补帧。V1.8.1 要解决的
    "最小化去关网页、切回来还是旧背景"场景仍满足。
  - 只有宿主显式 `LiveRefresh = true` 才启动 300ms 周期定时器——**保留能力、不再默认开启**。
  - `LiveRefreshActive` 在默认模式下恒为 false：**这是刻意不跑定时器，不是故障**。
- **捕获排除作用域只包"截屏"（`CaptureLiveFrame` 重构）**：
  V1.8.1 的 `using (KxCaptureGuard.Exclude)` 同时包住采样 + 模糊（~95ms），
  V1.8.2 截完立即恢复 WDA，采样/模糊在作用域外做——窗口对用户截图不可见时间
  从 ~100ms 压到 ~10ms。
- **新增进程级共享排除表（`KxFrostForm.SharedExcludeHandles`）**：
  所有 `KxFrostForm` 遮罩在 `OnHandleCreated` 登记、`OnHandleDestroyed`/`Dispose` 注销；
  `BuildExcludeHandles()` 把"本窗体 + 全部毛玻璃遮罩 + 宿主注册弹窗"一次排除。
  即使将来某宿主显式开启周期刷新，多层毛玻璃也截到同一张干净底层，不会互相驱动。
  **普通弹窗只进本遮罩的实例表（`RegisterExcludedWindow`），不进共享表**——
  内层遮罩的背景本来就该包含外层弹窗的内容。
- **`OnResize` 补帧改"最小化→恢复"边沿判定（新增 `_wasMinimized`）**：
  V1.8.1 的 `_liveActive == false && !_livePausedByHost` 在默认按需模式下恒成立，
  会导致构造/布局/DPI 变化等每次 Resize 都白截一帧全屏；
  改为只认"上一拍最小化、这一拍不是"才补帧，宿主接管时交给 `ResumeLiveRefresh()`。
- **`ResumeLiveRefresh()` 不再要求周期定时器已启动**：恢复瞬间无条件补一帧
  （默认按需模式下"背景跟变"的唯一入口）。
- **库 `KxCaptureGuard` / `KxFrostDialog` 注释与库 `CHANGELOG.md` 同步为 V1.8.2 口径**，
  记录 V1.8.1 的两条副作用（用户截图丢窗口、多层互相驱动）作为默认关闭周期刷新的依据。
- **本工程（宿主）零改动**：`PointWheelForm`/`WindowPointForm` 及全部弹窗沿用原调用，
  只升级子模块库版本即生效；`KxFrostDialog.DefaultOptions` 主题同步逻辑不变。

### 为什么这么改

- **不需要"每时每刻都实时"**：毛玻璃的真实诉求是"弹出来时背景是新的"，
  用户主动改变背景的时机几乎只有"最小化弹窗去关网页/切窗口"——恢复补帧已完全覆盖。
  为了一个极低频场景付出"背景一直闪 + 截图丢窗口"的代价，是明显的负收益。
- **截图可见性优先于背景跟变**：用户拿截图工具截当前弹窗是刚需（发群、贴问题单），
  周期排除会让它随机失败，且现场无法解释。
- **不改宿主而是改库默认值**：口径统一在库层定义（`LiveRefresh` 默认 false），
  避免每个宿主各写一套"要不要实时"的判断；需要实时的宿主一行属性即可恢复。

### 优化点

- 背景不再闪：不再每 300ms 全屏换图，多层毛玻璃静止时零重绘。
- 用户截图恢复正常：默认模式下 WDA 只在恢复补帧的 ~10ms 内生效，不再撞上"弹窗消失"。
- CPU 更省：默认模式没有周期截屏 + 模糊（1920×1080 一帧 ~95ms）。
- 能力未删：需要"背景跟着动"的宿主显式 `LiveRefresh = true` 即可恢复周期模式，
  且有了共享排除表后不会再出现多层互相驱动的老问题。

### 回归

- `UiProbe.cs` 毛玻璃组新增 **7 条**断言（当前 **513/513** 全 PASS）：
  `LiveRefresh` 默认 false → 未显示时 `LiveRefreshActive=false` → 未显示时
  `RefreshLiveFrameNow()` 安全不抛 → 共享排除表存在 → 遮罩句柄创建即登记 →
  `Dispose` 后从共享表注销 → `_wasMinimized` 边沿字段存在。
- 全套验证：**构建 + 回归用例 1071 条 + UI 交互 513 条 + 冒烟两轮全绿**。
- 真机目检：`WindowPointForm` → 双击格子 → `PointWheelForm` 两层叠加，背景静止不闪；
  系统截图工具可正常截到当前弹窗（含转盘与下层弹窗）。

## V2.18.44（2026-12-06）开放主界面【最大化/还原】+ 标题栏响应式重排

> **背景（用户原话）**："**全屏按钮一直有，但是点不动**"——要求系统标题栏的
> 【最大化/还原】真正可用：最大化能铺满屏幕（保留任务栏）、点还原要回到正常窗口，
> 而不是像旧版那样"Normal 状态 Bounds 已经等于工作区，点最大化/还原都没有视觉变化"。
> 开放之后窗口化宽度（1416px）比设计宽度（1400 客户区/1920 全屏）窄，
> 标题栏信息区放不下全部字段——旧逻辑"放不下就 break"把【登录】【设置】整组留在设计坐标，
> 与右侧状态灯区重叠（实拍：登录/设置被相机灯整个盖住）。

### 改动范围

- **系统标题栏【最大化】按钮开放**（`MainForm.Designer.cs`）：
  - `MaximizeBox = false → true`，`WindowState` 保持 `Normal`（启动后由 `OnShown` 设最大化）；
  - 窗体仍为 `FormBorderStyle.FixedSingle`（有系统标题栏 + 边框，最大化由 Windows 铺满工作区、
    保留任务栏，不会像无边框窗体那样盖任务栏）。
- **启动流程改"先摆窗口化尺寸、再最大化"**（`MainForm.OnShown`）：
  - ① `UiLayout.WorkingAreaAtCursor()` 取鼠标所在屏工作区（多屏：在哪块屏操作就全屏在哪块屏）；
  - ② `UiLayout.WindowedBounds(wa, ClientSize, nonClient)` 算出居中的"还原尺寸"并 `Bounds = ...`；
  - ③ 再 `WindowState = FormWindowState.Maximized`——Windows 会把这个窗口化 Bounds
    记作还原位置，点【还原】即回到居中窗口（实测 1920×1080 为 1416×859 @ (252,90)）；
  - ④ 重排标题栏 → 重建窗口矩阵（原有 V2.14 逻辑不变）；
  - 移除主窗体 `OnShown` 中的 `UiLayout.FillWorkingArea(this)`（主窗体改最大化后不再需要）。
- **新增纯函数 `UiLayout.WindowedBounds`**：
  - 口径：整窗尺寸 = 设计客户区 + 非客户区（边框/标题栏），**只缩不放**——大屏上点【还原】
    必须明显小于最大化，否则用户会以为按钮没生效；小屏按工作区 92% 等比缩小并居中；
  - 兜底：设计尺寸 0×0 → 1200×800；`fillRatio` 非 (0,1] → 回退 0.92；最小 320×240，
    最终 `ClampToScreen` 式夹进工作区（多屏负坐标同样成立）。
- **`RelayoutTitleBar` 全量重写为响应式**（`MainForm.cs`）：
  - **按钮组（结算本件 / 登录 / 设置）永不隐藏**，与信息字段**按设计器顺序从左往右连排**
    （按钮紧跟 NG/分隔线之后；最大化 1920 宽时落在旧版坐标 x≈1005，与 V2.18.43 视觉位置一致）。
    交付后用户反馈"这三个按钮不要靠右放置，按之前放置的位置来"——初版曾把按钮组右对齐贴灯区，
    实拍确认太靠右，现已改回跟随信息区，**不要再用右对齐方案**；
  - 宽度判断以状态灯区**实际左缘**为界（先 `pnlTitleBar.PerformLayout()` 再取可见
    `Dock.Right` 控件的最小 `Left`；旧版按 Width 累加会算小、把按钮排进灯区）；
  - 信息字段按优先级让位：两个分隔线 → "产品型号:"前缀 → "序列号:"标题 →
    序列号框压缩到 120px → "总数:" → "人工补录"按钮 → 序列号框（极端兜底）；
  - 每次重排都从 `ApplyConfigVisibility` 的配置基线恢复，**临时隐藏不累积**；
    两个无配置开关的分隔线显式恢复 `Visible = true`（否则让位一次后最大化也不回来）；
  - 新增 `InfoItemWidth` / `MeasureInfoWidth`：AutoSize Label 用 `PreferredWidth+18`、
    其余按控件自身 `Width+12`，**不按控件类型判断**（库内自绘件换过基类，会漏算宽度）；
  - 兜底排布由旧版 `break` 改为隐藏该项——真排不下时绝不把控件留在设计坐标与后面重叠；
  - `_serialBoxDesignWidth` 记录 SN 框设计宽度，防止反复重排"越排越窄"。
- **`WndProc` 注释按实测修订（代码逻辑不变）**：`FixedSingle` 本身不带 `WS_THICKFRAME`
  （实测样式 `0x17CB0000`，0x40000 位未置位），HTLEFT..HTBOTTOMRIGHT 改写为 HTCLIENT
  保留为**第二道防线**（防将来有人改回 Sizable）；V2.18.44 实机实测：窗口化状态四条边/四角
  `WM_NCHITTEST` 返回 **18=HTBORDER**（系统对"不可调尺寸边框"的标准判定，本身不进入 resize），
  最大化状态返回 **1=HTCLIENT**；【最大化/还原】按钮命中码不在 10..17 拦截范围、不受影响。

### 为什么这么改

- **不用"伪最大化 + 自绘按钮"**：那样系统按钮图标不会切换（最大化和还原是两个不同字形），
  用户点一次就发现不对；用真正的 `WindowState.Maximized` 才能让系统按钮图标、
  双击标题栏、`Win+↑` 等行为全部一致。
- **必须先摆窗口化尺寸再最大化**：直接最大化时 Windows 记录的还原位置是"启动位置"，
  实测会回到接近全屏的尺寸——点【还原】几乎没变化。先摆居中窗口再最大化，还原才有意义。
- **标题栏不能"整体缩放"**：自动化布局是 Dock/绝对坐标混排，`Scale` 会同时放大字体与按钮，
  与主窗体的设计比例不符；按"信息字段逐级让位、按钮组永不让"重排，才能保证
  窗口化/最大化/多语言三种状态下都无重叠。
- **主窗体用 Maximized 而不是 `FillWorkingArea`**：`FillWorkingArea` 是给无边框窗体
  （最大化会盖任务栏）的替代品；本窗体有系统边框，Maximized 由系统处理工作区与任务栏，
  更稳、也才能与系统按钮状态天然同步。`FillWorkingArea` 保留给无边框窗体/特殊场景。

### 回归

- `TestRunner.cs` 第 ㉙ 组新增 **9 条** `WindowedBounds` 断言：1080p 还原尺寸 = 1416×859
  居中、2560×1440 **永不放大**、1366×768 按高度缩到 1103×669 且完整落在工作区、
  300×200 极端工作区不返回 0/负尺寸、居中边距差 ≤1px、设计尺寸 0×0 兜底 1200×800、
  `fillRatio` 非法回退 0.92、`fillRatio=1.0` 合法时贴边、常量口径锁死。
- `smoke.ps1` 每轮新增 **5 组进程级地面真相断言**（真实 exe 主窗体）：
  `WS_MAXIMIZEBOX` 已置位（按钮可用）→ 启动即 `IsZoomed=1` → 最大化铺满工作区
  （四边外扩 ≤12px，不盖任务栏）→ `SC_RESTORE` 后确实变小（≥600×400 且小于工作区）→
  `SC_MAXIMIZE` 能再次最大化；日志新增"主窗体已最大化"关键字校验。
- 全套验证：**构建 + 回归用例 1071 条 + UI 交互 506 条 + 冒烟两轮全绿**（合计 1577 条断言）；
  冒烟在副屏 2560×1440 上实测"启动即最大化、还原 1416×859、再最大化"三项均正常。
- **实机 UI Automation 坐标复核**（1920×1080）：最大化时结算本件/登录/设置 =
  x **1005/1105/1205**（旧版位置，与灯区左缘 ≈1625 之间留白 300+px，不再靠右）；
  还原 1416×859 时三按钮跟随信息区左移到 674/774/874（客户区坐标），标题栏无重叠。

## V2.18.43（2026-12-06）毛玻璃改真·实时刷新（库 V1.8.1）+ 缩放后报表窗按钮"消失"修复

> **背景（用户原话）**："**我刚刚想办法将窗口最小化了，然后把背景的网页关掉了，但是我切回弹窗，
> 还是模糊的旧背景，所以这个毛玻璃不是实时毛玻璃吗？需要优化为实时的，即背景变了也能实时更新背景，
> 就像真的有块毛玻璃盖在上面，下面的内容变化了，也能实时看到，而不是现在这样**"。
> V2.18.42 接入的库 `KxFrostForm` 只在弹出瞬间截一张快照（`PrepareBackdrop` 一次性），
> 背景窗口一切换/网页一关，遮罩里永远是旧画面——"毛玻璃"成了"一张磨砂照片"。
> 同时 V2.18.42 的 `UiLayout.FitDialog` 整体 `Control.Scale` 暴露出两个库内缺陷与一个宿主配置疏漏，
> 报表窗放大 1.25 倍后【查询】【导出 Excel】两个主按钮几乎不可见（详见"优化点"）。

### 改动范围

- **库升级 `Kaleidoscope.UI.WinForms` V1.8.0 → V1.8.1**（细节见 `ThirdParty/kaleidoscope/CHANGELOG.md`）：
  - **`KxFrostForm` 改真·实时毛玻璃**：淡入结束后每 **300ms** 在后台线程重新截整屏 →
    `KxFrost.CreateBackdropFromCapture` → `BeginInvoke` 换图；静止画面靠像素采样去重
    （相同直接丢帧，不重算模糊/不重绘）；`_liveBusy` 用 `Interlocked` 防重入。
  - **新增 `KxCaptureGuard`（`WDA_EXCLUDEFROMCAPTURE` + `DwmFlush`）**：截图前把遮罩与已注册弹窗
    **排除出捕获**、截完立刻恢复——只影响截图不影响显示。否则每帧都会把上一帧的毛玻璃截进去，
    越糊越白（自反馈雪崩）。不支持的系统（Win7 / Win10 <19041）**整块降级为一次性快照**。
  - **必须等 `Opacity=1` 才启动实时刷新**：分层窗口淡入期间 `SetWindowDisplayAffinity` 可能不生效，
    截图会把遮罩自己框进去。
  - **最小化暂停 / 恢复立即补帧**：`KxFrostDialog.SyncOverlayBounds` 把遮罩移出屏幕时同步
    `SuspendLiveRefresh()`，移回时 `ResumeLiveRefresh()` + `RefreshLiveFrameNow()`。
  - **`KxFrostDialog` 自动注册弹窗句柄**（`dialog.Shown` → `RegisterExcludedWindow`，`finally` 退订），
    弹窗本身不会被糊进背景。
  - 8 个自绘控件 `OnSizeChanged` 补 `Invalidate()`：只重设 Region 不足以重绘被裁掉的文字。
  - `KxPillInputConverter` 壳几何幂等化（`ShellInsetFor` 只读 tb 高度 + `SyncShellBounds` 统一入口）
    + `KxPillShell.GetScaledBounds` 返回当前 Bounds（**不参与外部 `Control.Scale`**）。
- **`IrisVision/Views/ReportForm.cs` 修复主按钮配色**：代码建【查询】【导出 Excel】时原本只设
  `Accent`/`ForeColor`、没设 `BackColor`；而 `UiRound.StyleButtons` 是按**设计器保留的 `BackColor`**
  判定"主按钮/次按钮"的语义标记——`BackColor` 不是品牌蓝 → 一律刷成浅灰底深字，
  与筛选条同色，放大后几乎看不出是按钮。现补 `BackColor = AppTheme.PrimaryBlue`。

### 优化点

- **静止画面零开销**：采样去重让 300ms 轮询在桌面不动时完全不重算模糊（实测连续 100 帧全命中缓存），
  只在背景真正变化时更新一帧——"实时"不等于"一直烧 CPU"。
- **不闪不糊**：换帧只在后台算完再 `BeginInvoke`，UI 线程只做一次 `DrawImageUnscaled`，
  不会出现半张模糊图/撕裂；截图排除保证遮罩自身永远不进画面。
- **降级清晰**：老系统上"关掉实时刷新、退回快照"，而不是降频——降频会把遮罩自己一层层糊进去，
  越用越白。
- **报表窗按钮回归根因（实测坐实）**：`FitDialog` 1.25 倍时 SN 输入框外壳从应在
  `(558,14,248,24)` 跑成 `(701,18,305,25)`，把右侧两个按钮整个盖住（浅灰壳底压蓝底按钮，
  肉眼只见极淡轮廓/"xel"残字）。根因是壳的 `tb.Resize` 回调读 `sh.Height`（缩放中间态）
  推算内缩量 → "壳被 Scale 放大一次 + 回调按放大后坐标再写一次"双重放大。
  修完后壳稳定在 `(564,14,236,20)`，只包住 SN 框。

### 回归

- `UiProbe.cs` 报表窗测试新增 **6 条暗锚**（V2.18.43）：
  ① 筛选条壳已创建；② 壳不得与【查询】【导出】相交；③ 壳尺寸严格由输入框尺寸推导（幂等）；
  ④⑤ 【查询】【导出】`BackColor` 命中品牌蓝语义；⑥ `Accent` 未被 `StyleButtons` 改成次按钮灰。
- 全套 `run-all.ps1`：构建 + 1062 条回归用例 + 506 条 UI 探针（含新增 6 条）+ 两轮冒烟全部通过
  （1568 PASS / 0 FAIL，单次约 35s）。
- 真实 exe 目检（副屏 2560×1400）：主界面 21 窗铺满工作区；【软件授权】弹窗背景干净无光晕；
  遮罩下启动记事本 → 1.5s 后遮罩背景变为"模糊的记事本"（实时刷新生效）；`WDA_EXCLUDEFROMCAPTURE`
  使遮罩与弹窗不出现在外部截图中（只影响捕获、不影响人眼）；最小化后遮罩离场、任务栏可点；恢复后
  立即补帧为最新桌面。
- 技术验证探针（临时，已清理）：`FrostProbe` 验证"背景蓝 → 遮罩上仍读到蓝 → 背景改绿 1.2s 后读到绿"；
  `FrostProbe2` 验证 `KxFrostDialog` 场景下弹窗未糊进背景。

## V2.18.42（2026-12-06）全站屏幕适配：新增 UiLayout 统一入口，14 个窗体按屏幕工作区等比缩放

> **背景**：用户反馈"**现在的软件没有做屏幕适配，软件的窗口大小是写死的**"，要求"能根据屏幕的
> 大小比例自动调整窗口中各个控件的比例……把所有的页面弹窗都重新编辑做好屏幕适配"。
> 现场工控机分辨率不统一（**1366×768 / 1920×1080 / 2560×1440 都有**），开发机 2560×1440
> 上一切正常，到了 768 屏上弹窗超出屏幕、底部按钮点不到。
> **根因不是某个窗体的 bug，而是设计阶段就把尺寸写死了**（14 个弹窗全是设计器绝对坐标 +
> 固定 `ClientSize`，`AutoScaleMode.Font` 只按 DPI 缩放字体/控件，**跟屏幕分辨率无关**）。

### 改动范围

- **新增 `IrisVision/Utils/UiLayout.cs`——屏幕适配唯一入口（全工程共用，禁止各窗体各写一套）**：
  - `ScaleFor(工作区, 设计尺寸)`：**纯函数**，可用宽高各除设计宽高取**较小者**
    （保证两个方向都放得下），再夹进 `[0.80, 1.25]`；非法入参（0/负数/NaN）返回 1.0 不炸。
  - `WorkingArea(form)`：**Owner 所在屏 → 窗体自身所在屏 → 主屏**，弹窗跟随主窗体走，
    多屏不串屏。
  - `FitDialog(form, designSize?)`：按缩放比 `form.Scale(new SizeF(s,s))` 整窗等比缩放 +
    居中 + 兜底压进工作区；`Shown` 时按真实所在屏再校一次（构造期拿不到 Owner 屏）。
    **设计基准取调用瞬间的 `ClientSize`**（`InitializeComponent` 已完成、`MakeFormRound`
    已补 32px 自绘标题栏），不另存常量（设计器改了常量不会同步，比例会算错）。
  - `FillWorkingArea(form)`：主窗体铺满**所在屏**工作区（已显示按自身屏、未显示按鼠标屏），
    **不用 `WindowState.Maximized`**——无边框窗会盖任务栏、把自绘标题栏顶出屏幕（V1.11.0 血泪）。
  - `ClampToScreen(form, workArea)`：缩到下限仍放不下时把客户区压进工作区，
    **只压不改布局**，具体哪个容器出滚动条由窗体自己的 `Dock`/`AutoScroll` 决定。
- **14 个窗体全部接入（弹窗 `FitDialog` / 主窗体 `FillWorkingArea`）**：
  `MainForm`、`SettingsForm`、`DeveloperModeForm`、`WindowPointForm`、`ReportForm`、
  `LoginForm`、`SerialInputForm`、`ScannerFailForm`、`ActivationForm`、`ModelIndexEditForm`、
  `S7RelayConfigForm`、`DirTreeEditForm`、`UserManagerForm`，共 13 个 + 主窗体。
  **`PointWheelForm` 是例外**：继承库 `KxFrostForm` 的全屏毛玻璃窗（`Bounds=整屏`、
  560×560 内容居中），任何支持的分辨率都放得下，不接 `FitDialog`。
- **调用顺序红线（写进 UiLayout 类注释 + AGENTS.md）**：`FitDialog` **必须在
  `UiRound.MakeFormRound(this)` 之后**——`MakeFormRound` 会给无标题栏弹窗"去系统边框 +
  无损增高 32px"，先缩放再增高会让设计基准算错，最终弹窗比预期高 32px。
- **`MinimumSize` 必须跟着缩放再恢复**：`ReportForm` 设计最小 900×560，小屏上缩出来的
  864×544 若原样恢复 900×560 会被 `SetBoundsCore` 立刻钳回去、又溢出屏幕（实测坐实）。
  `FitDialog`/`ClampToScreen` 都把最小尺寸按缩放比同步，恢复时不低于 1px。
- **`DeveloperModeForm`（设计高 1032）专项处理**：
  - `tabMain` 改**四边锚定**：它原来是绝对定位 796×828，窗体压矮后底部 `grpLog`
    （`Anchor=Bottom`）上移会直接盖住页签底部内容；四锚后 tabMain 高度 = 窗高−上下边距，
    与 grpLog 始终留 8px 间隙。
  - 页 2 `tabS7` 补 `AutoScroll = true`（与页 1 `tabHmi` 口径一致）：页内 5 个分组框是
    绝对坐标（设计高约 780），压矮后没有滚动条就看不到底部【任意偏移读写】。
- **主窗体 `MainForm.OnShown` 收口到 `UiLayout.FillWorkingArea(this)`**：
  原实现 `Bounds = Screen.FromControl(this).WorkingArea` 语义不变，改为统一入口后
  多屏行为一致（已显示跟随自身屏），后续其他项目可直接复用同一套。
- **全局规范沉淀**：`C:\Users\Administrator\.config\opencode\AGENTS.md` 新增
  **"WinForms 屏幕适配规范（跨项目复用，强制）"** 10 节（三层模型 / 统一入口 API /
  调用时机 4 条红线 / 主窗体 / L2 布局要点 / **12 条坑位清单** / 新窗体检查清单 /
  验证方法 / 参考实现）；项目 `AGENTS.md` 的"代码约定"与"关键文件导航"同步指向
  `UiLayout.cs`。

### 优化点

- **不推翻重排 14 个窗体的绝对坐标**：改用 `Control.Scale(SizeF)` 整窗等比缩放——
  WinForms 会一次性缩放"控件位置 + 尺寸 + 嵌套容器 + Margin/Padding"，且**保留所有
  事件/数据绑定**；比逐个改 `TableLayoutPanel` 可靠得多（后者要重排上百个控件，
  且 `.opencode/skills/irisvision-test` 的 392 条 UI 探针大量断言固定坐标，必然大面积回归）。
- **大屏最多放大 1.25 倍**：`Control.Scale` **不缩放字体**，放太大就成"大按钮小字"
  （实测 1920→2560 用 1.25 视觉最自然）；小屏最多缩 0.80（9pt→7.2pt 仍可读），
  再小交给 `ClampToScreen` + 页内 `AutoScroll` 兜底。
- **多屏不串屏**：弹窗优先跟随 Owner 所在屏，主窗体首次启动跟随鼠标所在屏；
  `Shown` 时再按真实所在屏校一次，避免"点了按钮却要在另一块屏上找弹窗"。

### 回归

- 新增 `TestRunner.cs` 第 ㉙ 组 **16 条**纯函数用例（`ScaleFor` 宽高取小 / 0.80~1.25 夹紧 /
  非法入参兜底 / 三常量锁死）。
- `UiProbe.cs` ⑦-c 组补"还原到设计比例再断言"：`FitDialog` 在大屏把窗体放大 1.25 倍后
  矩阵可视高变大，30 窗也能铺下——那是大屏下的**正确**行为，但"30 窗必须滚动"测的是
  设计尺寸（860×438）下的布局口径，故先 `Scale(1/已应用比例)` 还原再断。
- 全套验证：**1454 条 PASS / 0 FAIL**（构建 + 回归用例 + UI 交互 392 条 + 冒烟两轮）。

## V2.18.41（2026-12-06）全站弹窗统一毛玻璃遮罩 + 弹窗类沉淀进库 + 确定钮移出转盘圆面 + 弹窗最小化遮罩离场

> **背景**：V2.18.40 刚把【窗口N】点位弹窗做成全屏毛玻璃，用户实拍后连提三条要求——
> ① "**这个按钮左上角遮挡了转盘，优化下**"（右下角蓝色圆形确定钮）；② "**这个软件所有弹窗
> 弹出来都增加毛玻璃的背景遮挡效果**"；③ "**封装一个弹窗的类，沉淀到库里，这个类直接就集成
> 这个背景模糊的功能，其他项目用这个弹窗类，就直接能有这个效果**"。
> 本轮把"一个弹窗的特效"升级成"库内可复用的弹窗基础设施 + 全站统一接入"。

### 改动范围

- **确定钮移出转盘圆面（遮挡根因已定位）**：`OkX/OkY` 412 → **428**。
  - 根因不是层级/Z 序，而是**透明子控件重绘父背景时不重绘兄弟控件**：按钮方块
    `(412,412,56,56)` 最近角到转盘圆心距离 `√(132²+132²) ≈ 186.7 < 200`（转盘半径），
    方块压进圆面 → 按钮刷新时把父背景（毛玻璃图）涂回来，转盘像素被"擦成方形缺口"。
  - 改到 428 后最近角距圆心约 **209 > 200**，完全在圆外；与右上关闭钮 `(428,96)` 左右对称。
  - **判定口径写进文件头注释**：新增悬浮按钮方块必须满足"矩形最近角到圆心距离 > 转盘半径"。
- **库内新增两个毛玻璃弹窗入口（kaleidoscope V1.8.0）**：
  - `Kaleidoscope.UI/WinForms/KxFrostForm.cs`：全屏毛玻璃**弹窗基类**——构造即全屏无边框 +
    TopMost + 跟随鼠标屏 + `Opacity=0`；截图入口是**公开幂等**的 `PrepareBackdrop()`
    （`OnShown` 自动调，只截一次）→ 回调 `OnFrostReady()` → 淡入；
    `OnPaintBackground` 原样贴缓存图；关闭统一 `CloseWithResult(result)`（130ms 确认窗口期 +
    淡出 + 幂等）；背景图与 Timer 在 `Dispose(bool)` 释放（防"构造后未 Show 就 Dispose"泄漏）；
    淡入先算 `next` 再夹 0~1（`0.98+0.14=1.12` 会抛 `ArgumentException`，已修）。
  - `Kaleidoscope.UI/WinForms/KxFrostDialog.cs`：**存量弹窗一行包装**——
    `KxFrostDialog.ShowDialog(dlg, owner)` 先显示全屏 `KxFrostForm` 遮罩、**在弹窗显示前调
    `PrepareBackdrop()` 截图**，再以它为 owner `dlg.ShowDialog(overlay)`；`CenterParent` 相对
    全屏遮罩 = 屏幕居中，**不改 dialog 的 StartPosition/Location/Size**（保护 `ReportForm`
    这类 `Bounds=WorkingArea` 的全屏窗）；只临时 `dialog.TopMost = true` 并在 `finally` 恢复；
    `DefaultOptions` 静态属性供宿主同步主题。
  - 库程序集版本 WinForms `1.7.0 → 1.8.0`（WPF 线不动）；库 `CHANGELOG.md` 与
    `Kaleidoscope.UI/WinForms/README.md` 已同步。
- **`PointWheelForm` 改继承 `KxFrostForm`（删掉自建的那套）**：
  - 删除字段 `_backdrop/_fadeTimer/_closeTimer/_fadeDir/_closing/_pendingResult`、
    `OnPaintBackground` override、`OnShown`、`CaptureBackdrop`、`OnFadeTick`、`OnCloseTick`、
    子类 `CloseWithResult`（与基类同名同签名会**隐藏**基类实现、关闭幂等失效，必须删）、
    `OnFormClosed`；构造函数不再设 Bounds/TopMost/Opacity/定时器。
  - 只保留两处 override：`FrostOptions`（`AppTheme.IsDark` → 库参数）、
    `OnFrostReady`（启动转盘开场动画 + 焦点）、`OnFrostCloseRequested`（确定时播确认光环、
    手输态退出）；`Dispose` 只管四个自建字体。
  - 文件头注释同步为"背景/淡入/关闭由库基类提供"，并保留遮挡判定红线。
- **全站弹窗接入 `KxFrostDialog`（12 处调用点，弹窗本身零改动）**：
  - `MainForm`：`SerialInputForm`（人工补录）、`ScannerFailForm`（扫码失败提醒）、
    `ReportForm`（数据报表）、`ActivationForm`（软件授权）、`LoginForm`（两处：设置前登录 /
    登录菜单）、`SettingsForm`（系统配置）、`DeveloperModeForm`（软件调试）、
    `UserManagerForm`（用户管理）；
  - `SettingsForm`：`S7RelayConfigForm`、`ModelIndexEditForm`、`DirTreeEditForm`、
    `WindowPointForm`；
  - `DeveloperModeForm`：`UserManagerForm`、`ScannerFailForm`；
  - `WindowPointForm` 内"点位表"临时弹窗。
  - **不接的三类**：`PointWheelForm`（自身已是全屏毛玻璃，再套会截两次屏——已在调用点注释锁死）、
    系统对话框（`OpenFileDialog`/`SaveFileDialog`/`FolderBrowserDialog`，不是 `Form`）、
    主界面相机全屏窗（不是弹窗）。
- **主题同步**：`Utils/AppTheme.cs` 静态构造 + `Theme` setter 调 `SyncFrostOptions()`，
  把 `KxFrostDialog.DefaultOptions` 设为 `KxFrostOptions.ForTheme(IsDark)`——库不依赖宿主
  主题类型，深色主题必须由宿主显式换算，否则遮罩恒为浅色磨砂。

### 为什么这么改

- **遮挡是"兄弟控件不参与父背景重绘"的必然结果**，调 Z 序/加双缓冲都治不了，只能让按钮
  方块不压圆面（几何判定最直接、可回归断言）。
- **全站弹窗统一遮罩**：用户要的是"弹窗一出来，底下界面糊掉、注意力集中"。逐窗体改造
  12 个设计器窗体的继承关系风险高（设计器/布局/事件全动），垫一层 owner 窗口是**零侵入**方案。
- **沉库**：`KxFrost` 只给一张模糊图，每个宿主都要重写"截图→贴图→淡入→关闭动画"；
  沉淀成基类 + 包装助手后，其他项目两行代码就有同样效果，且算法/参数只有一份。

### 目检优化：弹窗边缘光晕（截图必须先于弹窗显示）

> 用户目检提出："**弹窗已经有了毛玻璃背景特效，那么弹窗的边框就不用再添加阴影效果了**"。
> 先排查"系统投影"，结论是**弹窗本身没有阴影，是背景截图把弹窗自己糊进去了**。

- **排查证据链**：
  - 无遮罩对照（`gray_plain`）：弹窗边缘灰 128 → 白 240 **硬切换**，零渐变 → 排除 DWM 系统投影；
  - 有遮罩（`gray_frost`）：边缘外约 **12px 亮色渐变**（169 → 202），恰好等于模糊有效半径
    （`ScaleDown 2 × Radius 3 × Passes 2 ≈ 12px`）→ 白色边缘被模糊向外扩散成光晕；
  - `TopMost` 对照（A 无遮罩+TopMost 无光晕 / B 有遮罩+TopMost 有光晕 / C 有遮罩+非 TopMost
    仍存在）→ 排除置顶因素；
  - 时序探针：`[1] before Show` → `[2] after Show, opacity=0` → `[Shown] fired` →
    `[3] after DoEvents`——**WinForms `Shown` 在 `Show()` 返回之后才触发**，而
    `KxFrostDialog` 是"遮罩 `Show()` → 立刻 `dialog.ShowDialog()`"，等 `OnShown` 截图时
    弹窗已经显示。
- **修复（库内两处）**：
  - `KxFrostForm` 新增**公开幂等**的 `PrepareBackdrop()`（`_backdropPrepared` 防重入，
    成功/失败都只截一次）；`OnShown` 改调它。
  - `KxFrostDialog.ShowDialog` 在 `overlay.Show()` 之后、`dialog.ShowDialog(overlay)` 之前
    显式调 `overlay.PrepareBackdrop()`——截到的是**弹窗出现前的干净界面**。
- **验证**：灰底对照弹窗边缘恢复硬切换（169 → 240 无过渡）；真实桌面背景 `frost_serial`
  底/右边缘干净、`frost_wheel` 不受影响；`run-all.ps1` 全绿（1046 + 381 + 两轮冒烟）。

### 目检优化：弹窗最小化后遮罩不再糊住整屏（V2.18.41 追加）

> 用户实拍反馈："**如果弹窗提供了最小化按钮，点击最小化后，全屏毛玻璃？这个逻辑不对吧**"——
> 报表窗口收进任务栏后，全屏 TopMost 遮罩仍盖住桌面和任务栏（连任务栏图标都点不到）。

- **根因**：`KxFrostDialog` 的遮罩是独立全屏 TopMost 窗口，弹窗最小化只改变弹窗自身状态，
  遮罩不会跟随；而直接 `overlay.Hide()` 又不行——遮罩是弹窗的 owner，Win32 规则
  "owner 隐藏会连带隐藏 owned windows"，弹窗会从任务栏一起消失、无法恢复。
- **修复（库内 `KxFrostDialog`）**：`ShowDialog` 订阅 `dialog.Resize`，最小化时把遮罩
  **移到屏幕外**（`-32000,-32000`，尺寸不变）、恢复时移回原屏幕矩形；`SyncOverlayBounds`
  幂等、带已释放防御；`finally` 先退订再关遮罩。
- **验证**：真实窗口探针三阶段像素采样——显示中主界面 214,217,221（糊）、最小化后
  240,244,248（原色清晰）+ 任务栏 26,40,65 可见、恢复后 214,217,221（糊）；日志
  `overlay Bounds` `(0,0,1920,1080) → (-32000,-32000) → (0,0,1920,1080)`；
  `run-all.ps1` 全绿（1046 + **392** + 两轮冒烟，30.6s）。

### 回归锚点（irisvision-test 已同步）

- `UiProbe` 光环转盘组：`CloseWithResult`/`_pendingResult`/`_backdrop`/`OnPaintBackground`
  的反射目标从 `PointWheelForm` 改为 **`typeof(KxFrostForm)`**（方法在基类）；
  确定钮断言改 `(428,428)`；`Region == null`、`ApplyCircleRegion` 不存在两条保留。
- `UiProbe` 新增**最小化跟随**回归锁（7 条）：`SyncOverlayBounds` 存在、正常状态回屏幕矩形、
  最小化移到屏幕外、尺寸保持、重复同步幂等、恢复回屏幕矩形、遮罩已释放不抛异常。
- `run-all.ps1` 全绿：构建 + 回归用例 + UI 交互 **392 条** + 两轮冒烟（30.6s）。

## V2.18.40（2026-12-05）【窗口N】点位弹窗改全屏毛玻璃遮罩 + 本地报表 SN 模糊查询体验

> **背景**：用户实拍后连提三轮要求——① **转盘和按钮本身不要透明**（只有它们之外该透背景）；
> ② 背景做成"**全屏毛玻璃模糊**"（用户原话："我是要你做成全屏毛玻璃模糊，你不会制作了一个小区域吧"），
> 不是弹窗 560×560 那一小块糊；③ 关闭钮从左上移到右上。此前按"无标题栏没法移动"加的按住拖动
> 实机验证无效，用户要求删除、弹窗固定居中。
> 另新增需求：本地数据报表的 SN 输入框要支持**模糊查询**（输入部分 SN 即可查到）。
> 既有能力（相机切换 / 点位 1~9999 含新建 / 程序号【不切换】+0~127 / 四态提示 /
> 拖动惯性 / 数字常显 / 交换与禁用迁移）全部保留。

### 改动范围

- **`Views/PointWheelForm.cs` 改为全屏毛玻璃遮罩（核心）**：
  - 窗体不再 560×560 圆形：构造设 `FormBorderStyle=None` + `StartPosition=Manual` +
    `Bounds = Screen.FromPoint(Cursor.Position).Bounds`（覆盖鼠标所在屏幕，多屏各糊各屏）+
    `TopMost`；不再写死 `ClientSize`；删除 `ApplyCircleRegion`（全屏矩形遮罩不裁圆）；
  - 原 560×560 内容区**屏幕居中**：新增 `_ox/_oy`（= (ClientSize−560)/2）与 `ContentPoint(x,y)`
    辅助，转盘/相机胶囊/关闭钮/手输钮/确定钮/底部提示文字的坐标统一加偏移；
  - `CaptureBackdrop` 截**整屏** → 库 `KxFrost.CreateBackdrop`（缩小+盒式模糊+叠磨砂色）→
    `HighQualityBicubic` 预放大到 ClientSize 存 `_backdrop`；`OnPaintBackground` 直接
    `DrawImageUnscaled`，每帧零插值开销；
  - 毛玻璃参数唯一来源 = 库 `KxFrostOptions.ForTheme(AppTheme.IsDark)`：**2× 缩图 · 半径 3 · 2 遍**，
    磨砂色浅色 α90 `(90,244,248,252)` / 深色 α100 `(100,20,26,36)`——四组离屏对照定出的第 4 档；
    alpha 168 的白色叠白底会糊成纯白、像白屏，90/100 才是"糊掉但仍看得出底层有东西"的折中。
- **`Controls/WheelDial.cs` 转盘实底盘面（V2.18.39 的后续定稿）**：
  - 删除 `Backdrop` 属性与贴图路径，`OnPaint` 开头 `g.Clear(BackColor)` 铺实底圆盘 +
    `_colDiscEdge` 细边；圆形 `Region` 只裁圆外四角（`ApplyCircleRegion`，`OnResize` 重建释放）；
  - 盘底色 `_colDiscFill`（浅色白 / 深色 `32,40,52`）与边色 `_colDiscEdge` 按主题定值。
- **删除弹窗拖动（用户明确"就固定不动也可以"）**：
  - 删除 `Utils/DragMoveHelper.cs`，`IrisVision.csproj` 同步移除注册；
  - 删除 `WheelDial` 的 `_formDragArmed`/`_formDragStart` 与环外拖动分支；
  - 删除 `PointWheelForm.OnMouseDown` 重写与 5 处 `DragMoveHelper.Attach`。
- **毛玻璃沉进 kaleidoscope 库、WinForms / WPF 共用同一份算法（用户要求"抽出共用逻辑"）**：
  - 新增库内 **`Kaleidoscope.UI/Shared/KxFrostCore.cs`**（零 UI 框架依赖、零 `System.Drawing`，
    只吃 `byte[]` / BGRA32）：`KxFrostSettings` + `KxFrostCore.Process / Downscale / BoxBlur /
    ApplyTint`，多遍盒式模糊逼近高斯、耗时与半径无关 O(n)；两个平台 csproj 用 `<Compile Link>`
    链接**同一份源文件**（不复制，防两套实现漂移）；
  - WinForms 侧 `Kaleidoscope.UI/WinForms/KxFrost.cs` 改为薄适配（截屏 / LockBits / GDI+ 放大），
    保留 `KxFrostOptions` 的 `Color` 友好入口；宿主 `PointWheelForm` 一行
    `KxFrost.TryCreateBackdrop(this, KxFrostOptions.ForTheme(AppTheme.IsDark))`；
  - WPF 侧新增对应物 `Kaleidoscope.UI/WPF/Views/KxWpfFrost.cs`（BitmapSource /
    RenderTargetBitmap、DPI 感知、返回冻结位图），WPF 宿主同样一行调用；
  - 删除宿主 `IrisVision/Utils/ImageBlur.cs`，`IrisVision.csproj` 注册行同步移除；
  - 库版本：WinForms **1.6.2 → 1.7.0**、WPF **2.5.3 → 2.6.0**（两条版本线独立演进）。
- **关闭钮在右上**（V2.18.40 从左上移来）：`CloseX = 428`、`CloseY = 96`，圆内实底 +
  悬停/按下红底白✕（不用库 `KxCloseButton`——它是 Label + 无条件铺白方块）。
- **本地数据报表 SN 模糊查询（新需求）**：
  - 后端 `ReportService.QueryPieces` 自 V2.18.2 起就是 `sn LIKE '%关键词%'` 部分匹配，
    **匹配逻辑不改**（`DoQuery` 原样把 SN 框文本当关键词传下去）；
  - `ReportForm` 把能力做成可见：SN 框加灰色占位提示"输入部分 SN 即可模糊查询"
    （Win32 `EM_SETCUEBANNER`，.NET Framework 4.7.2 的 WinForms TextBox 没有 PlaceholderText）、
    `ImeMode.Disable` 禁输入法（全角字符会让 LIKE 匹配落空）、切换语言时重设占位提示；
  - 查询 0 件时状态栏提示"没有匹配记录：请检查时间范围；SN 支持输入部分关键词模糊查询"，
    避免现场误判"报表坏了 / 不支持模糊查询"。
- **回归用例（irisvision-test）**：
  - `TestRunner` 报表组新增 5 条模糊匹配断言（`UT-000`/`0002`/`-UT-000` 片段命中、小写关键词
    命中大写 SN、无关词不误命中），把 `LIKE '%kw%'` 契约锁死；
  - `UiProbe` 报表窗新增 3 条（SN 框存在且 `ImeMode.Disable`、占位提示方法句柄未创建时安全、
    Show 后句柄已创建）；
  - `UiProbe` 光环转盘组按全屏口径重写：Bounds=鼠标所在屏幕、TopMost/无边框/Manual、
    `_ox/_oy` 居中偏移、控件坐标 = 内容区坐标+偏移、`Region == null`、`ApplyCircleRegion`
    必须不存在、毛玻璃缓存图尺寸=ClientSize 且原样贴满。

### 为什么这么改

- **"全屏毛玻璃"就是要整屏糊**：局部小区域毛玻璃（只有弹窗那块糊）用户明确否掉；整屏遮罩让
  底下的设置界面退成雾面背景、注意力只剩表盘，也避免"糊一半"的割裂感。
- **不用 DWM / `SetWindowCompositionAttribute` / `TransparencyKey`**：`TransparencyKey` 会让空白处
  鼠标点击穿透（滚轮/拖动失灵）+ 抗锯齿边留键色；DWM 模糊在 Win7/远程桌面不可用。截屏 + 自算
  模糊是 .NET Framework 4.7.2 + 任意 Windows 版本都稳定的做法。
- **转盘/按钮必须实底**：内容透明会跟背景混在一起、可读性差（实拍否掉 V2.18.39 的整块假透明）。
- **删除拖动**：实机按住拖动不生效，用户明确"去掉这个拖动的代码吧，就固定不动也可以"——
  弹窗本质是居中的模态选择器，不挪位置反而更稳。
- **SN 模糊查询要"看得见"**：能力本来就有，但现场不知道能输半截，查不到就以为坏了；
  占位提示 + 0 件提示 + 回归用例三件套，把隐性能力变成显性行为。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1046** 条回归用例 + **381** 条 UI 交互探针 + 两轮进程冒烟。
- 库侧构建通过：WinForms（`/p:KaleidoscopeWinFormsTargetFrameworks=net472`）与 WPF
  （`/t:Restore;Build /p:KaleidoscopeUITargetFrameworks=net472`）两工程均零 error。
- UiProbe 直调库 `KxFrost.BoxBlur` / `KxFrost.Blur` / `KxFrostCore.Process` 验证跨栈内核，
  并断言默认参数 2×3·2、浅色 α90、深色 α100、宿主旧 `ImageBlur` 已删除。
- 实拍（浅色/深色两套，`WheelShot` 临时 harness，截整屏）：整屏背景被毛玻璃糊掉（底层色块只剩
  色雾、文字完全不可读），表盘/胶囊/按钮/提示实底清晰、居中于屏幕，转盘圆外四角透出糊过的背景。
- headless 环境无法验证真实截屏（`CopyFromScreen` 依赖真实桌面），毛玻璃由真进程实拍确认。

## V2.18.39（2026-12-05）【窗口N】点位编辑弹窗去白底：截屏假透明，只留表盘与按钮

> **背景**：V2.18.38 的白色裸表盘虽然去掉了弹窗装饰，但整块 560×560 仍是白色圆盘。
> 用户要求"空白的白色区域不要，做成透明的，相当于只显示表盘和按钮"——背景要能透出
> 底下的设置窗体，屏幕上只剩转盘、悬浮按钮和提示文字。既有能力（相机切换 / 点位 1~9999
> 含新建 / 程序号【不切换】+0~127 / 四态提示 / 拖动惯性 / 数字常显 / 交换与禁用迁移）全部保留。

### 改动范围

- **`Views/PointWheelForm.cs` 截屏假透明（核心）**：
  - 构造保持 `Opacity = 0`，`OnShown` 里新增 `CaptureBackdrop()`：用
    `Graphics.CopyFromScreen(PointToScreen(Point.Empty), …)` 截下"本窗将要覆盖的那块屏幕"
    （此刻窗口全透明，屏幕上就是底下的 `WindowPointForm`），存进 `_backdrop`；
  - `OnPaintBackground` 改为直接贴这张快照（`DrawImageUnscaled`），**删掉**
    V2.18.38 的纯白 `Clear` + 最外 1px 淡蓝实边 + 向内 5 圈柔光——透明后那圈线会变成
    "浮在界面上的一个圈"；截图失败（远程桌面/权限）自动回退纯白，功能不受影响；
  - 转盘单独拿自己那块 400×400 的局部快照（`CropBackdrop`）塞进 `WheelDial.Backdrop`，
    环带之间的空白直接显示底下窗体；`Dispose` 统一释放窗体整张快照。
- **`Views/PointWheelForm.cs` 关闭钮换自绘透明版**：
  - 新增 `WheelCloseButton`（`Control` + `SupportsTransparentBackColor`，`BackColor = Transparent`）：
    常态**不画底**、只画 ✕ 两条线（不用字符，防雅黑缺字形），悬停/按下才画红色圆底；
  - 不再用库内 `KxCloseButton`——它是 `Label` + `OnPaint` 无条件铺满 `NormalBackColor`
    白方块，在透明表盘上会露出一块白色；而 `Label` 在 `SupportsTransparentBackColor=false`
    时设 `Transparent` 会抛异常。
- **`Controls/WheelDial.cs` 背景快照 + 主题调色板**：
  - 新增 `Backdrop` 属性：宿主传入"控件区域在屏幕上的静态截图"，`OnPaint` 开头优先贴图
    （替代 `g.Clear(BackColor)`），尺寸不符时回退纯色（宁可白底也不能拉伸糊图）；
    **所有权归控件**（set 新图释放旧图、`Dispose` 释放），宿主不要重复释放；
  - 新增主题调色板（按 `AppTheme.IsDark` 构造时定值）：透明后表盘不再有自己的底，
    深色主题下必须换成浅色刻度 + 深色玻璃中心圆，否则 V2.18.38 的深蓝灰刻度在深底上
    完全看不清（新引入的可用性缺陷）；**浅色分支数值与 V2.18.38 白色底逐项一致**，
    浅色主题观感零变化。
- **回归用例（irisvision-test）**：`UiProbe.cs` ⑪ 组新增 9 条——关闭钮是自绘透明版且
  `BackColor=Transparent`、无快照时 `OnPaintBackground` 白底兜底不崩、`Backdrop` 未 Show
  为 null、接收快照、尺寸不符不崩、旧快照由控件释放、浅/深主题中心文字色两套。

### 为什么这么改

- **不用 `TransparencyKey`**：它按像素键控透明，空白处的鼠标点击会**穿透到下层窗口**
  （拖动/滚轮在空白处失灵），抗锯齿边缘还会留一圈键色杂边。
- **不用 `UpdateLayeredWindow` 真分层**：分层窗口下 `TextBox`/胶囊按钮等子控件渲染异常，
  改动量过大、收益不抵风险。
- **截屏假透明是顶层窗口的最优解**：窗口仍是完整矩形（鼠标事件、抗锯齿全部正常），
  模态期间父窗体不可交互、背景是静态的，截图不会过时；圆形 `Region` 保留，圆内截图
  与圆外真实背景逐像素一致（截图就是从那里截的），圆周处无缝。
- **深色适配必须同版做**：透明后配色不能再假设"白底"，否则深色主题直接不可读——
  这不是可选项，是透明化的必要配套。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **360** 条 UI 交互探针 + 两轮进程冒烟。

## V2.18.38（2026-12-05）【窗口N】点位编辑改为白色裸表盘 + 真实物理惯性 + 刻度数字常显

> **背景**：V2.18.37 的深色科技风弹窗（标题栏/摘要行/提示卡/底部按钮行）被用户否掉——
> 要求"不要弹窗感，就一个裸表盘，转，然后停"，整体改成与软件浅色主题一致的白色，
> 拖动要像真实转盘一样靠惯性自然减速停下，转动过程中数字刻度必须始终可见；
> 确定按钮改成悬浮圆形，点一下即关闭。原业务能力（相机切换 / 点位 1~9999 含新建 /
> 程序号不切换+0~127 / 四态提示 / 交换与禁用迁移）必须全部保留。

### 改动范围

- **`Controls/WheelDial.cs` 物理引擎重写（惯性 + 临界阻尼弹簧）**：
  - 拖动中记录角速度（按最近若干帧位移/时间估算，拖动停顿 >120ms 视为已停手、松手速度归零）；
  - 松手进入**自由惯性**：`Angle += v·dt`、`v *= exp(-2.3·dt)`，速度衰减到 35°/s 以下切
    **临界阻尼弹簧**（ω=16）吸附最近刻度；松手速度上限 1600°/s，防止甩出多圈。
  - **弹簧符号修正（"停不下来"的根因）**：`diff = Target − Angle` 时加速度必须是 `+ω²·diff`；
    旧实现写成 `−ω²·diff`，力朝反方向，越拉越远/来回震荡，永远不收敛。
  - **角度边界**：惯性/拖动段严格钳在 `[-(N-1)·Step, 0]` 并清速度；`SetRingIndex`/`SnapRing`
    仍走 `NormalizeNear` 最近路径（允许 -360 等价角），新增 `FoldIntoRange` 在弹簧收敛后与
    下次拖动前把整圈等价角折回合法区间（视觉等价，防下一帧硬钳跳项）。
- **`Controls/WheelDial.cs` 白色配色 + 数字常显**：
  - 环底改极淡环色（外环蓝 alpha 20、内环青 alpha 18），刻度/文字改深蓝灰分档，
    当前项用环色实色——白底可读、两环仍一眼区分；
  - **刻度数字常显**：普通环按项数分档 `ResolveTextRange`（≤24 项→±4、≤40 项→±3、更密→±2），
    20 项点位环给 9 个数字（间隔 18°、覆盖 144°），不再"转起来就只剩当前项"；
  - **刻度与文字分层（实拍坐实）**：当前项长刻度会从环外沿穿过 rMid 处的数字，把外环当前
    点位"2"、内环当前程序"1"盖成一根竖线（看起来像 "I"）——文字半径内移到环带 38%
    （`rText = rIn + 0.38·band`），刻度只占环带外侧（当前项 26% / 主刻度 20% / 普通 12%）；
  - 密集环主刻度文字按**索引距离 >3** 才显示：129 项时相邻项只差 2.8°，末项与首项在环上
    相邻，角度归一化后文字会叠成 "0 + —"（实拍坐实），必须用索引距离判断。
- **`Views/PointWheelForm.cs` 重做成 560×560 白色裸表盘**：
  - 去掉标题栏/摘要行/四态提示卡/底部按钮行，只剩一个圆形转盘；窗体外层 `OnPaintBackground`
    纯白 + 最外 1px 淡蓝实边 + 向内 5 圈递减柔光（不用大面积 `PathGradientBrush`，否则
    400×400 白方块会显形）；圆形 Region 裁掉四角（圆外透明）；
  - 顶部相机胶囊（选中亮蓝/未选白底描边）、左上小 ✕（Esc 同效）、
    左下【手输点位】、右下**悬浮圆形确定按钮**（点击即 `DialogResult.OK` 关闭，Enter 同效）、
    底部一行四态彩色提示文字（新建/未分配/将交换/当前）；点中心大数字进入手输 1~9999；
  - **内环一律 `animate=false`**（`LoadCamera` 删掉 `animateInner` 参数）：外环换候选/点位时
    内环直接到位，消除"中心副标题写 P000、内环却高亮中间某一项"的错位；
  - **z-order 修复**：`Controls.Add` 是把控件加到最底层，后添加的确定/手输按钮会被 400×400
    转盘盖住——`BuildControls` 末尾统一 `BringToFront()`。
- **回归用例（irisvision-test）**：`UiProbe.cs` 同步断言——窗体 560×560、转盘 (80,80,400,400)、
  悬浮确定按钮位置/圆形 Region/z-order、`ResolveTextRange` 三档（21→4、40→3、129→2）、
  弹簧收敛回归（给一个偏移必须回到 Target）、惯性越界钳位回归（速度再大也不越界）。

### 为什么这么改

- **物理惯性是"真实感"的核心**：旧版松手立即吸附，手感像点按钮；现在自由滑行 + 速度指数
  衰减 + 低速切弹簧吸附，转盘会"自己滑一会儿再轻轻停住"，和真实机械转盘一致。
- **数字必须跟着转**：刻度数字是用户判断"转到几号"的唯一依据，只显示当前项等于把表盘变成
  盲盒；按项数动态给数字范围，既保证上半圈可读、又不至于 20 项时把 17 个数字挤成一圈。
- **白色裸表盘去弹窗感**：用户明确不要标题栏/卡片/按钮行的"对话框"观感——去掉一切装饰后，
  视觉焦点只剩转盘本身；确定按钮悬浮在右下、不占布局，点完即走。
- **业务零改动**：`PointWheelForm` 对外契约（`SelectedCameraId/SelectedStationNo/SelectedProgramNo`）
  与 `WindowPointForm.EditWindowPoint` 调用方式不变，交换/禁用迁移/新建点位逻辑逐字未动。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **351** 条 UI 交互探针 + 两轮进程冒烟。
- 实拍目检：白色裸表盘、圆外四角透明、外环当前点位数字可见（不再被刻度线盖住）、
  内环程序数字常显、惯性拖动 1.85s 自然停在合法角度。

## V2.18.37（2026-12-05）窗口点位编辑弹窗重做：双环"光环转盘"（自绘 + 动效）

> **背景**：用户觉得双击窗口格子弹出的【窗口N】编辑框"太中规中矩"，要求做成灵动、有动画、
> 炫酷的非传统弹窗，并授权自行决定形态。原有业务能力（选相机 / 点位 1~9999 含新建 / 程序号
> 不切换+0~127 / 新建·将交换·未分配·当前四态提示）必须全部保留，确定后的交换/禁用迁移逻辑不变。

### 改动范围

- **新增 `Controls/WheelDial.cs`（双环转盘控件）**：
  - 外环=点位号（亮蓝）、内环=程序号（青绿），中心大数字 + "相机 · Pxxx"副标题；
  - 交互：按住环拖动（松手带惯性）、滚轮（按鼠标所在环决定转哪个）、单击刻度、键盘
    ↑/↓/PgUp/PgDn/Home/End；选中项变化抛 `SelectionChanged`；
  - 动画：开场整盘 0.86→1.0（EaseOutBack 回弹）、临界阻尼弹簧吸附、中心数字缩放脉冲、
    背景光晕呼吸、中心圆外侧两条 46° 能量弧慢转、确定时一圈光环从中心扩散；
  - 密集环（程序 129 项）每 8 项一根主刻度、非主刻度短刻度跳过，避免糊成一圈灰饼；
    **两环文字按环色分档**（旧版共用灰蓝，内外环数字混在一起分不清，实拍坐实后修正）；
  - 固定像素 + 自建字体/画刷复用（60fps 不逐帧 new GDI+ 对象），`Dispose` 停定时器并释放字体。
- **新增 `Views/PointWheelForm.cs`（光环转盘弹窗）**：520×664 无边框深蓝科技风卡片（深浅主题同款视觉），
  自绘标题栏（可拖动、右上角关闭钮）、顶部相机胶囊 Tab（选中亮蓝 / 未选暗底描边）、转盘、
  摘要行（点位 N · 程序 Pxxx）、四态语义提示卡（新建=青绿 / 将交换=橙 / 未分配=蓝 / 当前=灰蓝）、
  底部【手输点位】【取消】【确定】；窗体淡入淡出、确定先播光环再淡出；Esc 取消、Enter 确定；
  `AutoScaleMode=None` 防 DPI 缩放错位；中心手输框 `AutoSize=false`（否则 44px 被压成 36px、中心偏上）。
- **`Views/WindowPointForm.cs`：`EditWindowPoint` 改为构造 `PointWheelForm`**（删除原内联原生弹窗约 160 行）；
  相机快照来自 `BuildEditCameraView()` 编辑副本（新建未保存的点位也能看见），程序号走 `ResolveProgramNo`，
  点位占用状态走 `FindWindowIndexByPoint`；返回后原业务逻辑（新建 / 交换 / 禁用随点位迁移 /
  `SetProgramNo` / `ApplyPointTableChange`）逐字未动。
- **`IrisVision.csproj`**：显式注册两个新文件（老式 csproj 红线）。
- **回归用例（irisvision-test）**：`UiProbe.cs` 新增 ⑪ 组 **46 条**断言——初始相机/点位/程序号契约、
  外环候选=相机点位升序、内环 129 项顺序（0~127 在前、【不切换】在索引 128）、主刻度每 8 项、
  选点位/新建点位/不切换联动、切相机整批换候选、中心手输 1~9999 边界（0/10000 不生效）、
  关闭幂等、固定像素布局锚点（转盘/摘要/提示卡/按钮行不重叠）、`EditWindowPoint` IL 含新弹窗构造令牌、
  `WheelDial` 独立 OnPaint 全路径可绘制/双环半径/中心命中/滚轮换环。

### 为什么这么改

- **保留"环"的空间记忆**：点位/程序都是离散编号，转盘把相邻编号排成相邻刻度，滚一格就是一档，
  比下拉框翻列表更快；双环同屏让"点位 → 程序"的联动一眼可见（外环转、内环跟着跳）。
- **新建点位必须有直达入口**：129 项程序环放不下"手输"，所以点位手输放在中心圆——
  点中心大数字或【手输点位】即进入输入态，1~9999 任意号，不在候选里就临时追加、确定后走新建。
- **动效服务于反馈而非炫技**：吸附/脉冲告诉用户"这一格选中了"，确定扩散告诉用户"已提交"，
  淡入淡出遮住模态切换的硬切；所有动画都是 16ms 定时器 + 双缓冲，不阻塞 UI 线程。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **342** 条 UI 交互探针 + 两轮进程冒烟。
- 实拍截图目检：双环层次清晰、中心数字/副标题/摘要/提示卡可读，按钮行不重叠。

## V2.18.36（2026-12-05）修复新增产品型号无法建点位（"没有可用点位"死胡同）

> **背景**：用户在设置页新增产品型号（如 `daf`）后，打开【窗口/点位与相机程序配置】双击窗口，
> 弹"当前型号没有可用的点位（请先在设置页的相机点位表里配置点位）"——而 V2.18.25 融合改造时
> 已把设置页的"相机程序映射"表格整体删除，用户根本没有地方给新型号建点位，等于进了死胡同。
>
> **根因**：本窗体的点位候选只从各相机 `ProgramsFor(型号)`（型号表 `ModelStationPrograms`，
> 没有型号表才回退默认表 `StationPrograms`）取；新型号两张表都没有 → 候选 0 条 →
> `ResolveLayout` 把窗口数算成 max(1, 0)=1 格 → 双击又只能从"已有点位"里选 → 必然弹提示。

### 改动范围

- **`Views/WindowPointForm.Designer.cs`**：型号行新增【点位表…】按钮 `btnEditPointTable`
  （`KxPillButton`，`(238,14,110,30)`，型号下拉右侧、恢复默认左侧；`TabIndex=17`）。
- **`Views/WindowPointForm.cs`：补回"从零建点位"两条入口**（都只写编辑副本，点【确定】才生效）：
  1. **【点位表…】批量建点位**（`OpenPointTableEditor`）：每台相机一行 = 相机名 / 已有点位数 /
     起点 / 终点 / 默认程序号（【不切换】+ 0~127）；已有点位保留原程序号、只补缺的行；
     单相机单次上限 200 个、终点<起点当场拦下；默认区间 = 1 ~ 该相机已有点位最大值。
  2. **【窗口 N】弹窗改三列**（`EditWindowPoint` 重写）：相机下拉 + 点位号 `NumericUpDown`
     （1~9999，**输入表里没有的号 = 新建点位**）+ 程序号下拉；不再有"候选为空"的死提示，
     改为信息行实时说明"将新建 / 在别的窗口将交换 / 本窗口当前点位"。
- **新增编辑副本视图 `BuildEditCameraView()`**：把 `_programEdits`（未保存的型号表）组装成临时
  `CameraConfig` 列表，供 `ResolveLayout` / `DefaultWindowPointMap` / `BuildPointCandidates` 使用。
  新建点位尚未写回原配置，直接读 `_cameras` 会看不见（点位数不涨、窗口不增、候选仍为空）——
  `ApplyMatrixForModel` / `AddWindows` / `_windowEditMap` 一并改读该视图。
- **新增 `EnsureProgramTable(camIdx)`**：编辑副本没有该型号表时，先 `CloneTable(cam.ProgramsFor(型号))`
  再增删——**不能直接建空表**：相机可能靠默认表 `StationPrograms` 兜底，写回空型号表会让原有
  兜底点位全部失效。
- **`SetProgramNo` 语义修正**：程序号 -1（不切换）**不再删除点位行**。点位行存在 = 这台相机负责
  该点位，与"拍之前切不切程序"是两件事；旧语义会让新建点位选【不切换】时凭空消失。
  查询仍返回 -1（`FindProgramNo` 只认 0~127），但 `HasStationRow` 能看到行存在。
- **新增 `ApplyPointTableChange(addedPoints, preferSlot)`**：点位表变化后统一重组——重算窗口总数
  （新建点位立即计入）、清悬空/重复映射、新点位依次填空窗口（双击当前空窗口新建则优先放回本格）、
  对齐启用列表、重建矩阵。
- **新增 `HasStationRow` / `TableHasStation` / `NextStationNo` / `CountStations`** 辅助方法；
  `ApplyLanguage` 补【点位表…】按钮双语文本（`Points…`）。
- **回归用例（沉淀进 irisvision-test）**——`UiProbe.cs` 新增 12 条 V2.18.36 断言（新型号窗口数=1、
  点位表按钮存在/布局/对齐、不切换保留点位行、新点位即时可见、建 2 点位窗口数=2 且自动落位、
  确定写回新型号表）；旧断言"不切换=删行"按新语义改为"保留 -1 行"（两处）。

### 为什么这么改

- **建点位能力必须回到"点位表"本身**：V2.18.25 把点位行增删寄托在"程序号=不切换"上，
  只能删不能增，新型号永远起不来。现在显式区分"有没有这个点位"（行）与"切不切程序"（值）。
- **不恢复已删除的"相机程序映射"表格**：本次只在点位配置窗内补入口（双击 + 批量），
  用户不用在两处界面之间来回找；V2.18.25 定下的"格子矩阵承载点位编辑"交互保持不变。
- **编辑副本视图是唯一正确读法**：所有布局/候选计算都必须能看见"刚建未保存"的点位，
  否则用户建完立即又看不到，等于没修。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **296** 条 UI 交互探针 + 两轮进程冒烟。

## V2.18.35（2026-12-05）窗口点位配置：【恢复默认】移到弹窗右上角，底部 toast 提示居中

> **背景**：用户反馈"把图中的恢复默认按钮放在弹窗右上角红框位置（型号下拉右边），
> 我的想法是让下方的 toast 提示能尽量居中"。旧版【恢复默认】占着底部按钮行最左 100px，
> 【增加窗口】+ 数量紧随其后，底部留给提示浮层的空档只能从"数量框右边"排到【确定】左边，
> toast 被迫贴着左侧控件往右排，视觉重心明显偏左；右上角型号行右侧则是一整块空白。

### 改动范围

- **`Views/WindowPointForm.Designer.cs`**：
  - `btnReset` 从底部 `(20,360)` 移到型号行右侧 `(730,14)`：右缘 840 与矩阵右缘对齐、
    与 `cmbModel`（16..43）垂直居中；宽 100 → 110（英文 "Reset Default" 实测 99px，需留余量）。
  - 底部左侧整体左移 110px：`btnAddWindow` 130 → 20、`lblAddCount` 248 → 138、`nudAddCount` 290 → 180；
    底部按钮行只剩【增加窗口】+【数量】+【确定】【取消】。
- **`Views/WindowPointForm.cs`：`ShowHint` 定位改"居中优先、夹紧避让"**——
  - 旧实现：空档内居中（`left + (avail - toast.Width)/2`），空档本身偏左 → toast 偏左；
  - 新实现：先取窗体客户区横向中心 `(ClientSize.Width - toast.Width)/2`，再夹进
    `[数量框右边 + 10, 确定左边 - 10]`；浮层比空档窄时恰好落在窗体中心，接近占满空档时
    仍完整落在空档内、绝不压按钮（将来左右控件再调整也不会退回"贴左"）。
  - 类注释 ASCII 布局图、`ShowHint` XML 注释同步（顶部型号行右侧标【恢复默认】、底部只画
    增加窗口/数量/居中 toast/确定/取消）。
- **回归用例（沉淀进 irisvision-test）**——`UiProbe.cs` 布局回归锁新增 6 条 V2.18.35 断言：
  恢复默认在型号行右侧（矩阵上方）且与型号下拉垂直居中（±4px）、不越出客户区右缘、
  底部按钮行只剩增加窗口+数量（在矩阵下方）、浮层不压数量框/确定、浮层中心与窗体中心差 ≤40px；
  旧断言"不压恢复默认/确定"随之更新（恢复默认已不在底部）。
- **冒烟脚本加固（`smoke.ps1`，实跑遇到一次偶发）**——本轮全量回归时冒烟第 1 轮曾出现
  "进程提前退出 ExitCode=0"：前序 UI 探针刚结束、旧进程可能还占着单实例 Mutex
  （`IrisVision_SingleInstance`），新进程被判定重复启动而立即退出。加固两点：① 每轮启动前
  发现残留 `IrisVision` 进程先等其退净（最多 15s，测试机仍残留则强制结束）；
  ② 进程提前退出时打印当日日志尾部 15 行，区分"单实例/配置/启动崩溃"（日志为空=初始化前就退了）。
  重跑冒烟两轮全 PASS，产品代码零改动。

### 为什么这么改

- **按钮放到"功能归属"最近的位置**：恢复默认作用于整张矩阵（与型号下拉同属"整表操作"），
  放在型号行右侧比塞在底部左角更符合阅读顺序，也把底部左半区腾空。
- **toast 居中要用"窗体中心"当基准，而不是"剩下的空档"**：空档是布局的副产品，
  它会随左右控件变化而偏斜；以窗体中心为基准、只把空档当"避让边界"，才是用户要的"尽量居中"。
- **不改窗体尺寸/客户区高度**：型号行本来就有一整行留白，移上去不增高对话框，
  也不会挤压矩阵（矩阵仍从 y=52 起、客户区 406）。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **283** 条 UI 交互探针 + 两轮进程冒烟。
- 离屏截图目检：恢复默认位于型号下拉右侧（垂直对齐、右缘与矩阵对齐），底部 toast 与窗体中心重合。

## V2.18.34（2026-12-05）窗口矩阵加滚动：格子保底 112×74，窗口再多也不压扁方块

> **背景**：V2.18.33 只统一了"点位方块与空窗口虚线框"的相对尺寸，但矩阵仍恒按百分比等分——
> 现场把 21 个点位 + 30 个额外窗口（共 51 窗 → 自适应 7×8）后，每格只剩约 114×37，
> 方块被压成一条细线、文字降级单行仍挤成一团（用户实拍截图反馈"**根本没有解决问题**"）。
> 根因不是方块公式，而是**格子本身没有最小尺寸**：窗口越多，格子越小，任何绘制优化都救不回来。

### 改动范围

- **`Views/WindowPointForm.Designer.cs`**：`pnlMatrix.AutoScroll = true`（滚动宿主）；
  高度 296 → 300（客户区 298 = 4 行 × 最小格高 74，保证 22 窗 6×4 这类常见布局仍铺满、不无谓出滚动条）。
- **`Views/WindowPointForm.cs`：新增 `ApplyMatrixScrollLayout`（铺满 / 滚动判定，BuildMatrix 末尾调用）**——
  - 放得下（行×74 ≤ 可用高 且 列×112 ≤ 可用宽）→ `tblMatrix.Dock = Fill`，按百分比铺满，
    **与旧版视觉完全一致**（21 窗 3×7、22 窗 6×4 不出现滚动条）。
  - 放不下 → `tblMatrix.Dock = None` + 固定尺寸 = max(可用宽, 列×112) × max(可用高, 行×74)，
    由 `pnlMatrix` 出滚动条；每格至少 **112×74**，方块能完整显示两行（相机名 + 程序号·点位号）。
  - 判定用 `pnlMatrix.Width/Height`（外框减边框）而不是 `ClientSize`——后者会随滚动条出现/消失
    来回变 17px，在临界值附近会导致布局反复切换。
  - `WireEvents` 挂 `pnlMatrix.ClientSizeChanged` 重算（DPI 缩放/滚动条变化时保持口径）。
- **`irisvision-test/UiProbe.cs`：⑦-c 断言改写 + 新增 11 条 V2.18.34 断言**——
  22 窗仍铺满（Dock=Fill、无纵向滚动条）、30 窗（6×5）进入滚动模式且格子保底高 ≥74、
  方块仍两行不降级、51 窗（7×8）滚动且两行可读、矩阵容器已开 AutoScroll。

### 为什么这么改

- **先保"看得清"，再谈"一屏塞下"**：格子小到两行文字放不下时，继续压缩只会得到一片不可读的色块；
  给格子设最小尺寸、让矩阵滚动，是主界面窗口矩阵早已验证过的同一套口径（行数多就滚动）。
- **112×74 是"两行可读"的下限**：格子去掉 Margin(4×2) 后控件约 104×66，徽标区 24 + 底部 5 之后
  可用高约 37，正好容下两行 8pt 文本；宽 104 时方块约 88~90×36，接近 2.6 宽高比的观感。
- **放得下必须仍铺满**：22 窗（6×4）是现场常见配置，V2.18.33 的铺满效果已经认可，
  不能因为加了滚动能力就让它无谓多出滚动条（4 行×74=296 ≤ 298，刚好放下）。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **278** 条 UI 交互探针 + 两轮进程冒烟。
- 离屏截图目检：21 窗（3×7）/ 22 窗（6×4）仍铺满；51 窗（7×8）格子 106×66、方块 90×36 两行完整、
  右侧出现纵向滚动条（新增窗口不再压扁整片矩阵）。

## V2.18.33（2026-12-05）窗口点位格子几何统一：方块与空窗口同尺寸、不撑满格子、过矮自动单行

> **背景**：V2.18.32 的【增加窗口】上线后，22 窗（6×4）时格子从约 240×90 缩到约 128×67，
> 用户实拍反馈"**小方块被压缩、尺寸不协调**"——旧版点位方块 = "格子宽-12、高两行(约38)"、
> 空窗口虚线框 = "固定 104×22"，同一行里两者高度差近一倍；方块还几乎撑满格子宽（宽高比 3:1），
> 看起来就是被压扁的横幅。

### 改动范围

- **`Controls/WindowSlotCell.cs`：统一方块几何 `ResolvePillLayout`**——
  - 点位方块与空窗口虚线框**同宽、同高、同位**（旧版各算各的，是"不协调"的直接来源）。
  - 宽度按 **2.6 宽高比**反推并居中（左右各留 8px），不再撑满格子；6 列/3 列铺排下方块尺寸
    几乎一致（约 94×36 / 91×36），视觉不"忽大忽小"。
  - 高度 = 徽标下方可用高度内、夹在"两行文本所需 ~ 52px"之间；**按 4px 档位向下取整**——
    TableLayoutPanel 按百分比分行会让相邻行差 2px（实测格子 65/67），取整后同矩阵所有方块同高。
  - 格子太矮放不下两行（窗口更多、行数更多）→ **自动降级单行**"上 · P000 · 点1"，逐级缩写，
    绝不把两行文字硬压成一团；单行模式仍登记两段命中区，双击整格照常编辑。
- **`Views/WindowPointForm.cs`：拖拽幽灵原样拿起**——幽灵尺寸直接取源格 `PointPillBounds`
  （旧版按内容自适应 96×38，比源方块略大，拖起来像"方块被放大"），两行绘制改为与格子一致的上下均分。
- **回归用例（沉淀进 irisvision-test）**——`UiProbe.cs` 新增 9 条：22 窗自适应 6 列、空窗口与
  点位方块同高（差≤1px）、方块不撑满格子、宽高比 2.2~3.0、方块不越界、30 窗（6×5）单行降级、
  单行模式命中区仍登记、幽灵尺寸=源方块尺寸；并修正"源格清空"断言——此前探针格子从未 Paint 过、
  三区本来就是空，属假通过（现在先真实绘制再拖拽）。

### 为什么这么改

- **尺寸协调的本质是"一套几何"**：点位方块和空窗口框是同一类视觉元素，用户会把它们横向对比；
  两套公式各算各的，只要布局一变（增加窗口）就会露馅。统一入口后，无论 3×7、6×4 还是 6×5，
  同类元素永远同尺寸。
- **不撑满格子**：方块是"点位信息卡"不是"格子底色"，宽度跟着格子走会在宽格子里被拉成扁条；
  按宽高比限宽后，不同铺排下方块本身尺寸稳定，只有格子在变大变小。
- **过矮必须降级而不是硬压**：行数增加时两行文字会重叠/被裁，读不出来比少一行更糟；
  单行紧凑模式保住"程序号 + 点位号"这两个现场核对用的关键信息。
- **幽灵必须与源方块同尺寸**：拖拽是"把这块拿起来"，尺寸跳变会让人觉得"抓错了东西"。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例 + **269** 条 UI 交互探针 + 两轮进程冒烟。
- 离屏截图目检：21 窗（3×7）/ 22 窗（6×4）/ 30 窗（6×5）方块与空窗口框同尺寸、两行文字完整。
- `docs/images/` 培训配图已用 DocShot harness 重拍（13 张全 PASS；`windowpoint.png` 已含新几何与【增加窗口】按钮）。

## V2.18.32（2026-12-05）窗口点位配置：新增【增加窗口】；双击整格弹【窗口N】双下拉（程序号 + 点位号）

> **背景**：用户提出两件事——
> ① "**在恢复默认右侧加一个增加窗口的按钮，可以配置一次点击增加窗口的个数**"（现场新增检测点位/预留工位时，
> 窗口总数只能靠调大行×列来凑，多出来的空窗口与"点位配置"混在一起、无法精确控制）；
> ② "**双击这个格子，弹出两个选项框，一个是程序号，一个是点位号，左边程序号、右边点位号，标题是窗口X**"
> （旧版双击只能改程序号、改点位只能拖拽；新增的空窗口没有任何点位，不拖别的点位进来就永远空着）。
> 两项合并后：**窗口总数 = 该型号点位数 + 额外窗口数**，新增窗口默认空、双击即可同时指定点位与程序号。

### 改动范围

- **`Models/AppConfig.cs`：窗口总数模型扩展（四层共用同一口径）**——
  - `ModelWindowPointMap` 新增 `ExtraWindows`（默认 0）：某型号在"点位表条目和"之外额外增加的窗口数，
    随该型号的窗口↔点位映射一起持久化（json `extraWindows`）。
  - `DisplayConfig.ResolveLayout(..., int extraWindows = 0)`：**窗口总数 = max(旧口径, 点位数 + extraWindows)**——
    自适应 = 点位数 + extra，非自适 = **max(行×列, 点位数 + extra)**；行列放不下时自动补行，
    **尾部不满的整行空格不建窗**（旧版"自动补行多出的整行空窗口"会被裁掉，这是为了【增加窗口】精确 +N
    的有意行为变化；旧配置里"行×列空窗口"仍由 max 语义保住、窗口数不缩水）。
  - `AutoFitLayout` 透传 `extraWindows`；新增 `DisplayConfig.ExtraWindowsFor(maps, productModel)`
    （按型号查额外窗口数，缺表/脏值返回 0，大小写不敏感）。
- **`Views/WindowPointForm.cs` + `.Designer.cs`：增加窗口与双击编辑**——
  - 底部按钮行【恢复默认】右侧新增 **`btnAddWindow`【增加窗口】** + `lblAddCount`（"数量"）+
    `nudAddCount`（1~100，默认 1）；点一次给当前型号追加 N 个**空窗口**（点位/程序号为空，`Points` 尾部补 `null`），
    重算布局并重建矩阵、浮层提示"已增加 N 个空窗口"；单型号上限 500 窗（纯防御手滑连点）。
  - 新增 `_extraEdits`（按型号的额外窗口数编辑副本，大小写不敏感）+ `_extraTouched`（**真正点过
    【增加窗口】的型号集合**）：`ResolveExtraFor` 首次进入某型号时把旧版"非自适行×列多出的空窗口"
    折算成等值额外窗口数（否则按钮要连点超过旧空窗数才看到变化、像坏了）；**点【确定】只写
    `_extraTouched` 里的型号**——只切型号看一眼、什么都没改，不能凭空往配置里写 `extraWindows`。
  - `ResizeMapsToWindowCount()` 抽公共：切型号 / 增加窗口统一把 `_map`/`_enabled`/编辑映射对齐到新窗口总数。
  - **双击整格（右上角禁用圆钮区除外）= 弹【窗口 N】编辑框**（取代 V2.18.27 的"双击第 2 行只改程序号"）：
    左下拉**程序号**（【不切换】+ 0~127）、右下拉**点位号**（当前型号各相机 `ProgramsFor` 的
    `(相机, 点位)` 全集，显示"上相机·点位1"）；换点位时程序号自动联动为该点位已配值，
    下方提示"该点位当前在【窗口 M】，确定后两窗交换点位（禁用状态随点位迁移）"。
    选中的点位已被占用 → 按**交换两窗口点位**处理（与拖拽换位同一语义）；空窗口双击即可分配点位。
  - 弹窗用库内 `KxPillComboBox`（**必须同时给 Width + Height=30**，否则圆角画成扁椭圆）与
    `KxPillButton`，标题 `窗口N` / `Window N`，中文界面/英文界面都走 `I18n.T`。
  - 提示浮层位置随新按钮调整：`nudAddCount.Right + 10` → `btnOk.Left - 10`。
  - 客户区宽 760 → **860**（矩阵 720 → 820、确定/取消右移 100），底部按钮行容纳新控件。
- **`Utils/ConfigStore.cs`：配置对齐按型号带额外窗口数**——`EnsureStationMap` / `EnsureWindowPointMaps`
  算布局时取 `ExtraWindowsFor` / 表内 `ExtraWindows`，与主窗体/设置页/协调器同一套 `ResolveLayout`；
  新增 `FindWindowPointMap` 供两处复用；删除无调用的 `EnsureLegacyExtraWindows`（迁移改在
  `WindowPointForm.ResolveExtraFor` 首次进入时做，点确定才写回）。
- **`Views/MainForm.cs` / `Views/SettingsForm.cs`：调用点透传**——`WindowCount()`、`BuildWindowGrid`、
  设置页 `UpdateAutoFitUi` 预览全部传 `ExtraWindowsFor`，保证"设置页看到几窗、主界面就建几窗"。
- **回归用例（沉淀进 irisvision-test）**——
  - `TestRunner.cs` ⑤ 组新增 13 条：自适应 +4 窗 = 25 且 5×5、`AutoFitLayout` 透传、
    非自适 4×7 旧空窗保留 28、3×7+4 窗 = 25、尾行不满不建窗（2×5 补到 5×5 但只 21 窗）、
    `ExtraWindowsFor` null/命中/负数/缺表、默认铺排额外窗尾部为 null。
  - `UiProbe.cs` ② 组新增 8 条：新按钮/数量框存在、增加 2 窗 4→6、映射长度同步、新增窗口为 null、
    点确定写回 `ExtraWindows=2`、`EditWindowPoint` 已实现、两个旧编辑入口已删除、
    双击禁用圆钮不弹框不改变拖拽状态。

### 为什么这么改

- **"增加窗口"必须能精确 +N**：旧口径窗口总数 = 行×列，改行/列一次动一整行；改成
  "点位数 + 额外窗口数"后，加几个就是几个，且与点位表解耦——新增的空窗口不占用任何点位，
  双击再指定"相机 + 点位 + 程序号"，适合预留工位/试产点位。
- **额外窗口数按型号存**：不同型号点位表不同（U171=21、Z121=21 但归属不同），窗口数需求也不同；
  存进 `ModelWindowPointMap` 与映射同生命周期，切型号自动各用各的。
- **双击双下拉取代"改程序号/拖点位"两套入口**：空窗口没有点位可拖，只能靠编辑；一个弹窗同时看到
  "点位在哪台相机、当前程序号多少"，比"先拖点位、再双击改程序"少两步、也不容易改错对象。
- **点位冲突走交换而不是清空**：与拖拽换位保持同一语义，`(相机, 点位)` 到窗口的反查键始终唯一，
  禁用状态随点位迁移，不会出现两个窗口抢同一点位、也不会让某个点位凭空消失。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1041** 条回归用例（新增 13 条 V2.18.32 断言）+
  **260** 条 UI 交互探针（新增 8 条 V2.18.32 断言）+ 两轮进程冒烟。

## V2.18.31（2026-12-05）开发者模式弹窗秒开（IsOpen 去锁）；菜单悬停蓝条删除；OK/NG 徽标四角脏边修复

> **背景**：用户反馈三处——
> ① 开发者模式窗体"**这个弹窗打开太慢，优化下**"（实测首次打开 913ms，肉眼可见停顿）；
> ② 【设置 ▾】下拉菜单悬停行左侧那根蓝条"**去掉不好看**"；
> ③ 窗口矩阵里的 OK/NG 徽标"**四角还有直角边框/脏边**"（圆角外露出卡片底色，叠在照片上像套了个方框）。
> 三处分别对应"UI 读连接状态被后台重连拖住""多余的装饰元素""透明背景挂错父级"。

### 改动范围

- **`Services/ScannerTcpService.cs`：`IsOpen` 去锁（弹窗慢的根因）**——
  - 旧实现 `lock (_lock)` 后读 `_tcp.Connected`；而后台 Worker 线程是**持着 `_lock` 做
    `TryConnect` 的**（不可达 IP 最长阻塞 `ConnectTimeoutMs`=2s）。开发者模式窗体构造时
    `RefreshStates()` 读一次连接状态就要排队等锁——实测打开 913ms 中有 **867ms** 卡在这个
    getter 上，与窗体自身布局无关。
  - 改为 `public bool IsOpen => _connected;`：直接返回**无锁缓存字段**（该字段本就由
    `SetConnected` 在"连接成功 / 断流"两边沿维护，用于 `ConnectionChanged` 边沿检测），
    语义与"是否已连接"一致，且比 `TcpClient.Connected`（只在最近一次 IO 后才有意义）更可靠；
    `_connected` 加 `volatile` 保证跨线程可见性。改后窗体构造 `RefreshStates()` 仅约 34ms。
  - **性能红线（写进代码注释）**：任何可能阻塞 >1ms 的调用都不许放进 `IsOpen`——
    它是 UI 高频读取的状态属性，不是连接操作入口。
- **`Controls/DropdownMenu.cs`：删除悬停行左侧蓝色指示条**——
  - 删除 `IndicatorWidth/IndicatorHeight/IndicatorLeft` 三个常量与 `OnPaint` 里绘制圆角蓝条的
    整段代码（含 `ResolveHotText` 只留文字色用途），类头注释与 ASCII 布局图同步去掉"▏"标记；
    悬停效果保留"浅蓝圆角高亮底 + 文字转蓝"，不再有多余装饰。
- **`Controls/OkNgBadge.cs` + `Controls/CameraDisplayControl.cs`：徽标四角脏边**——
  - 根因：`Control` 默认不支持透明背景，WinForms 在 `OnPaint` 前先用 `BackColor` 铺满整个
    客户区；徽标此前挂在 `CameraDisplayControl`（UserControl）上，圆角外透出的是**卡片底色**，
    叠在照片上就是"圆角外还有直角方块"。
  - `OkNgBadge` 构造改为 `SetStyle(... | SupportsTransparentBackColor | ResizeRedraw, true)`
    + `BackColor = Color.Transparent`（不再用 `DoubleBuffered = true` 单设）；
  - 徽标父级改挂**显示照片的 `_pictureBox`**（透明背景只能透出**直接父控件**的内容），
    新增 `LayoutBadge()` 按图像区实际客户区尺寸贴右下角（6px 边距、尺寸变化/DPI 缩放重算），
    不再用 `Anchor`（构造时 `Dock=Fill` 布局未完成，锚边距会算错）；
  - 徽标自身也接到 `HandleDoubleClick`（它会"吃掉"落点双击），右下角双击放大/还原不失效。
- **回归用例（沉淀进 irisvision-test）**——
  - `TestRunner.cs` ㉑ 组：黑洞地址（192.0.2.1:9）让后台连接保持阻塞，主线程连读 `IsOpen`
    200 次必须 <500ms（有人改回 `lock` 就会失败）；
  - `TestRunner.cs` 显示控件组：徽标 `Parent == _pictureBox`、`BackColor.A == 0`；
  - `UiProbe.cs` ⑩ 组：`DropdownMenu` 不得再存在 `IndicatorWidth` 常量（防蓝条被加回来）。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1029** 条回归用例 + **250** 条 UI 交互探针
  （新增 4 条 V2.18.31 断言）+ 两轮进程冒烟；
- 真实进程截图像素级目检（临时脚本，未入库）：
  - 菜单悬停行左侧 0..13px 内品牌蓝 `(52,152,219)` 像素 **0 个**，
    y=23 横切只有"白卡片 + 浅蓝高亮底"，蓝条确认消失；
  - 窗口矩阵徽标四角采样全部为图像区深灰 `RGB(45,45,45)`，徽标外圈环带
    白色脏边像素 **0 个**——四角已透出照片/空态底色。

## V2.18.30（2026-12-05）界面可读性：设置菜单字体加大加深；窗口点位提示浮层改品牌蓝高亮

> **背景**：用户实拍反馈两处——
> ① 标题栏【设置 ▾】下拉菜单"**看着总感觉字体看不清，是不是笔画太细了**"；
> ② 窗口点位配置页的操作提示（"拖方块换位 · 双击程序行改程序 · 右上圆钮禁用"）
> "**不是很醒目，有时候用户都注意不到，然后这个提示就消失了**"。
> 前者根因是菜单直接继承标题栏按钮的 9pt 字体（96 DPI 下仅 12px，放在 34px 行高里
> 又小又细），后者是"淡蓝底 + 深蓝细字"与白底窗体几乎融为一体。两处都只改观感、
> 不改交互与布局。

### 改动范围

- **`Controls/DropdownMenu.cs`：菜单字体与文字清晰度**——
  - 新增 `ResolveMenuFont(host.Font)`：宿主字体 ≥10pt 直接沿用（借用引用不释放），
    否则派生"同字体族 + 同字重 + **10pt**"的副本（标题栏按钮 9pt → 菜单 10pt，
    与主窗体默认字体同档）；文本测量、卡片宽度、窗体 `Font` 三处统一用该字体，
    保证"量多宽就显示多宽"；自建副本在卡片 `FormClosed` 时释放（字体所有权红线）。
  - `ContrastFore` 浅底常态字色加深一档（38,50,62 → **28,37,48**），白底上笔画更实。
  - `TextRenderingHint` 由 `AntiAliasGridFit` 改 **`ClearTypeGridFit`**：V2.18.26 起
    行控件已自铺不透明底色，不再有"透明底 + 子像素彩色毛边"的顾虑。
- **`Views/WindowPointForm.cs`：`HintToast` 配色与时长**——
  - 配色改 **品牌蓝实底 `AppTheme.PrimaryBlue` + 纯白加粗字（9.5pt Bold）+ 深蓝描边**，
    浅色/深色主题同款；与标题栏横幅/主按钮同一品牌语言，一眼可见（原"淡蓝底 +
    深蓝细字"实拍几乎看不见）。
  - 显示时长：普通确认 2.2s → **3.2s**，打开窗体引导 2.5s → **4.2s**
    （用户反馈"没注意到就消失了"；文案不变、位置不变，仍在按钮行中间空档）。
- **文档**：`AGENTS.md` 提示系统段补"配色红线"，`DropdownMenu`/`WindowPointForm`
  文件导航行同步字体/配色/时长口径。

### 验证

- `irisvision-test/run-all.ps1` 全绿：构建 + **1026** 条回归用例 + **249** 条 UI 交互探针
  （新增 10 条 V2.18.30 断言：菜单字体下限 10pt/字体族字重/自建副本/借用引用、
  提示浮层字体 ≥9.5pt 加粗、引导 4.2s、普通提示 3.2s）+ 两轮进程冒烟；
- 真实截图目检：菜单 10pt 字在白卡片上清晰可读；提示浮层蓝底白字在按钮行中间
  对比强烈（截图见临时验证，未入库）。

## V2.18.29（2026-12-05）窗口点位配置：删掉常驻文字与 ToolTip、改事件式提示浮层；拖拽丝滑化

> **背景**：用户明确要求"**红框中的文字说明去掉**""**当前页面的 tooltip 也去掉，感觉没有意义**"，
> 并说明"我只是觉得显示的东西太多了，看着烦，现在整个操作都合并，页面也做了简化，如何能更灵动地
> 提示客户有什么操作，你思考下，研究下"；随后又反馈"**鼠标拖动方块时，速度快会出现拖影，优化下，
> 要丝滑流畅**"。旧版顶部一条 42px 常驻两行说明 + 三层 ToolTip（标签 / 格子 / 详情），
> 页面文字多、还把矩阵往下挤。

### 改动范围

- **`Views/WindowPointForm.cs`：提示系统整套换成事件式浮层**——
  - **删除** `lblHint` 常驻标签相关全部代码（含 `WireEvents` 挂线、`ApplyLanguage` 文案与
    `ApplyHintHeightForLanguage()` 调用、`BeginDrag`/`EndDrag` 里的文案改写），
    **删除** `_cellTip` 格子 ToolTip（`BuildMatrix` 里逐格 `SetToolTip`），
    **删除** `HintDefaultText()` / `HintDetailText()` / `ApplyHintHeightForLanguage()` 三个方法；
  - **新增 `ShowHint(string text, int durationMs = 2200)`**：在底部按钮行中间空档
    （`btnReset.Right` → `btnOk.Left`）浮出一句短提示，定时器到点自动隐藏；重复调用重启计时；
  - **新增私有嵌套类 `HintToast : Control`**：自绘圆角药丸（Region 与绘制同路径同半径 8、
    1px 描边画在内缩 1px 路径上、字体内建副本并 Dispose、深浅主题配色、
    `SupportsTransparentBackColor` + 双缓冲），不占布局、不参与命中；
  - **触发点**：构造末尾引导 2.5s（"拖方块换位 · 双击程序行改程序 · 右上圆钮禁用"）；
    `SwapCells` 后"已交换：窗口 X ↔ 窗口 Y"；`ToggleWindowDisabled` 后"窗口 N 已启用/已禁用"；
    `ResetAll` 后"已恢复默认铺排（点【确定】保存生效）"——均 2.2s 自动消失；
    **拖动过程不写任何文字**（方块跟手 + 目标格天蓝呼吸 + 源格留空已足够）。
  - **丝滑拖拽四项**：① 构造里 `DoubleBuffered = true`，并重写 `CreateParams`
    加 `WS_EX_COMPOSITED (0x02000000)` 离屏合成（消除子控件移动残影，不与圆角 Region 冲突）；
    ② `UpdateDropTarget` 改只刷"旧目标格 + 新目标格"两格（新增 `RefreshCellAt`/`RefreshOneCell`，
    旧实现每划过一格就整矩阵 `RefreshCells()`，20~30 个自绘格全量重画 = 拖影主因）；
    ③ `DragGhostPanel` 改透明背景（`SupportsTransparentBackColor` + `BackColor = Transparent`，
    消除跟手移动的"白方块"）并缓存 `GraphicsPath`/`SolidBrush`/`Pen`
    （按尺寸与主题缓存、`OnResize` 重建，拖动期间零分配）；
    ④ `MoveGhost` 位置未变不 `set_Location`（重复赋同一坐标会让旧/新矩形各失效一次）。
  - **主题切换**：`ApplyTheme` 里显式把 `_toast.BackColor` 复位为透明（防被主题刷成实色露方块）。
- **`Views/WindowPointForm.Designer.cs`：删 `lblHint`、整体上移、窗体变矮**——
  删控件字段/创建/属性/`Controls.Add`；型号行/矩阵/按钮整体上移；
  `ClientSize` 高 **454 → 406**；类头注释同步。
- **类头 ASCII 布局图重画**（无 `lblHint` 版），标注 `ShowHint` 浮层位置与拖拽/双击/圆钮入口。
- **`MakeRoomForAutoHeader`**：注释改为"删 lblHint 后型号行 Y=16 仍 <32，库的
  `ShiftTopContentDown` 只挪 Top<32 的控件，若不自腾会与矩阵错位"。
- **测试**：`UiProbe.cs` ② 组布局回归锁按新设计重写——
  `lblHint`/`_cellTip` 字段已删除、`HintDefaultText`/`HintDetailText`/`ApplyHintHeightForLanguage`
  方法已删除、型号行 Top≥32、矩阵在型号行下方、确定按钮在矩阵下方、客户区无空白下沿、
  `_toast` 已创建、`ShowHint` 后可见且落在按钮行空档且不压按钮。

### 为什么这么改

- **页面零常驻文字 = 视觉噪声归零**：拖拽换位、双击程序行、右上角圆钮这三件事已经固化在格子上，
  常驻说明只在头几次有用，之后天天挡视线；"动作发生时浮一句"既提醒到位、又不占任何布局。
- **浮层放按钮行空档**：不遮矩阵、不把窗体撑高，最短路径告知"刚才发生了什么"（换了哪两格、
  哪个窗口被禁用、恢复默认要保存才生效），比顶部标签改写更贴近视线落点。
- **丝滑拖拽的根因是"全量刷新"而不是"画得慢"**：旧 `UpdateDropTarget` 每进入一格就
  `RefreshCells()`，20~30 个自绘格（每格还有圆钮/徽标/两行文字）全部重画，鼠标快速划过时
  重绘排队、旧帧残留 = 拖影；只刷两格后每帧成本从"整矩阵"降到"两格"。
- **幽灵透明白底**：`Panel` 默认用系统色铺满矩形，圆角/阴影以外那块灰白底跟着移动，
  视觉上就是"残影"；透明后四角由父窗绘制，才是真的"浮起来的卡片"。

### 验证

- MSBuild Debug 构建零 error；
- `run-all.ps1` 全流程：回归 **1026** 通过 / UI 探针 **239** 通过 / 两轮冒烟 OK；
- 未改：拖拽换位、双击第 2 行改程序号、右上角圆钮与右键禁用/启用、恢复默认、取消不落盘、
  禁用状态跟随点位迁移、空窗口右键拦下提示。

## V2.18.28（2026-12-05）窗口点位配置：禁用入口搬进格子右上角，删掉底部【禁用/启用】按钮

> **背景**：用户明确要求"**每个小窗口的右上角加一个窗口禁用的按钮标识**，点击禁用窗口，
> 当然鼠标点右键禁用还是保留"；随后又实拍指出底部【禁用/启用】按钮"**删掉，没有存在的意义了**"。
> 旧的"单击选中格子 → 再看底部按钮 → 点按钮"要两步且视线来回跳，按钮本身还占一整行。

### 改动范围

- **`Controls/WindowSlotCell.cs`（本版核心：自绘右上角圆钮）**：
  - 新增 `ToggleButtonSize=16` / `ToggleButtonMargin=8` / `ToggleButtonTop=6` 常量：
    与左上角"窗口 N"徽标同高、同边距，视觉成对。
  - 新增 **`DisableButtonBounds`**（纯计算、不依赖绘制）：`Width - 8 - 16, 6, 16, 16`；
    **空窗口返回 `Rectangle.Empty`**（没有点位，禁用语义不成立）、格子过小（宽 < 56 / 高 < 36）
    也返回空，避免盖住内容。布局完成即可命中，不存在"还没画过所以点不到"的竞态。
  - 新增 **`HitDisableButton(Point)`**：命中判断唯一入口，窗体只调它、不自己算矩形。
  - 新增 **`DrawDisableButton`**：未禁用 = **红圈禁止符**（圆环 + 45° 斜线，点它=禁用，破坏性动作）；
    已禁用 = **绿圈对勾**（点它=启用，现场 OK=绿的成功语义）；深浅主题各一套配色。
    **符号全部用线自绘**，不用 ⊘/✓ 等字符——部分雅黑版本无字形（V2.18.14 关闭钮踩过 U+2715 的坑）。
  - `DrawBadge` 的最大宽度**扣掉按钮区**（`ToggleButtonSize + ToggleButtonMargin + 4`），
    英文长徽标（"Windows 21"）走 EndEllipsis，绝不叠到圆钮上。
  - `OnPaint` 在 ③-b 处绘制圆钮；**拖拽源格方块留空时圆钮仍保留**（它属于槽位、不属于方块）。
- **`Views/WindowPointForm.cs`**：
  - `OnCellMouseDown` **左键第一件事判 `HitDisableButton`**：命中 → 清拖拽状态 →
    `ToggleWindowDisabled(idx)` → 直接返回（点按钮 ≠ 按方块，不进拖拽状态机、不选中格子）。
  - `OnCellMouseUp` 在圆钮区域松手直接 return，避免松手后落成"单击选中套黄框"。
  - **删除 `ToggleSelectedDisabled` / `UpdateActionButtons` 及 `btnDisable.Click` 接线**；
    `ApplyHintHeightForLanguage` 里的 `zhDisableW`/`btnDisable.Top`/英文宽度测量块一并删除。
  - 提示文案统一更新：`lblHint` 常驻两行、`HintDetailText()` 完整说明、格子 ToolTip、
    类头 ASCII 布局图与注释全部改为"点右上角圆钮或右键禁用/启用"。
  - **右键 `ToggleWindowDisabled` 原样保留**（用户明确要求），空窗口照旧被拦下并提示。
- **`Views/WindowPointForm.Designer.cs`**：删除 `btnDisable` 控件（字段声明、创建、属性块、
  `Controls.Add`、`lblHint` 默认文案同步）；底部只剩【恢复默认】一个按钮。
- **`Views/SettingsForm.cs` / `SettingsForm.resx`**：两处说明（自适应提示、窗口/点位配置按钮
  ToolTip）同步为"点格子右上角圆钮（或右键）禁用/启用窗口"；`Models/AppConfig.cs` 注释同步。
- **测试沉淀**：`UiProbe.cs` ② 组补 18 条回归锁——`btnDisable` 控件与字段已删除、
  `ToggleSelectedDisabled` 已删除、圆钮 16×16 且贴右上角（右缘距 8/顶 6）、不压左上角徽标、
  命中中心/不命中格中央、点击翻转启用状态且不进拖拽/不选中、禁用态仍可点回来、
  右键禁用仍生效、空窗口无圆钮且格为 `Empty`。

### 为什么这么改

- **禁用是"这个窗口"的属性，按钮就该长在窗口上**：旧流程要先单击选中、再低头找底部按钮，
  视线在两处来回跳；圆钮直接贴在格子右上角，一次点击到位，且每格都能看到自己当前的状态
  （红圈=在用、绿勾=已停）。
- **红/绿双色 + 符号双重区分**：禁用是破坏性动作、启用是恢复动作，同形同色最容易点错；
  扫一眼颜色就知道点下去会发生什么。
- **右键保留是照顾熟练操作员**：右键不需要精确命中 16px 小钮，鼠标随便在格子哪按都行；
  两种入口共用同一个 `ToggleWindowDisabled`，状态与提示完全一致，不存在两套逻辑。
- **底部按钮删除是去冗余**：V2.18.21 起换位改拖拽后，那个按钮唯一的作用就是"给选中格切换禁用"，
  现在圆钮已覆盖且更直接；保留它只会让用户以为还有别的用途（用户原话"没有存在的意义"）。

### 验证

- MSBuild Debug 构建零 error。
- `run-all.ps1` 全绿：回归 **1026** 通过 / UI 探针 **231** 通过（含本次 18 条新锁）/ 两轮冒烟 OK。
- 未改动：拖拽换位、双击第 2 行改程序号、四态高亮、拖拽源格留空、禁用状态跟随点位迁移。

## V2.18.27（2026-12-05）窗口点位配置：去掉相机名行双击改点位 + 方块悬停动效

> **背景**：用户实拍红框圈出格子里方块第 1 行"上相机"，原话："相机禁止双击弹窗，没有双击动效，
> 去掉，鼠标悬停动效也不要有。这里本来也切换不了，没有意义"。
> 复核坐实：窗口总数 = 相机点位表条目和，第 1 行双击改点位的候选恒剩自己，双击确实换不动。

### 改动范围

- **`Views/WindowPointForm.cs`**：
  - `OnCellMouseDoubleClick` **只保留第 2 行**（`ProgramBadgeBounds` → `EditProgramForWindow`）；
    第 1 行相机名即使双击也直接返回、不弹任何框。
  - **删除 `EditPointForWindow` 与仅它使用的 `CameraDisplayName`**（换点位一律拖拽）。
  - 提示文案统一：窗口 ToolTip、`lblHint` 常驻两行、`HintDetailText()` 完整说明、
    类头 ASCII 布局图与注释全部改为"第 1 行仅显示；双击第 2 行改程序号"。
- **`Controls/WindowSlotCell.cs`**：
  - 删除 `Hovered` / `ProgramHovered` / `PointLabelHovered` 三个公开属性与
    `OnMouseEnter` / `OnMouseLeave` / `OnMouseMove` 三个重写。
  - 方块**不再有悬停动效**：不再上浮 2px、不再变底色/亮蓝边（`ResolveCardBack`/`ResolveBorder`
    去掉悬停档），两行也不再各自铺蓝色提亮层。`PointLabelBounds` 仅保留作布局信息（探针用）。
- **`Views/SettingsForm.cs`**：两处说明（自适应提示、窗口/点位配置按钮 ToolTip）
  同步为"双击第 2 行改程序号；换点位请拖拽"，去掉【编辑点位】旧口径。
- **测试沉淀**：`UiProbe.cs` ① 组补 4 条——`EditPointForWindow` 已删除、
  双击点位段不弹窗且不改拖拽状态、`Hovered`/`ProgramHovered`/`PointLabelHovered` 三属性已删除。

### 为什么这么改

- 双击换点位在这套"窗口数 = 点位条目和、一一对应"的模型下**候选恒剩自己**，
  用户点了没反应、悬停却提亮，等于骗用户去点；而拖拽早已完整覆盖换点位需求。
- 保留的悬停相关视觉只有"拖拽目标格浅蓝 + 呼吸边框"（由 `DropTarget` 状态驱动，与鼠标悬停无关），
  它提示"松手放到这里"，属于拖拽语义、必须保留。

### 验证

- MSBuild Debug 构建零 error。
- `run-all.ps1` 全绿：回归 **1026** 通过 / UI 探针 **213** 通过（含本次 4 条新锁）/ 两轮冒烟 OK。
- 未改动：拖拽换位、右键禁用/启用、单击选中、四态高亮、拖拽源格留空。

## V2.18.26（2026-12-05）修两处现场观感：下拉菜单文字看不清 + 拖拽时源格未留空

> **背景**：用户实拍两处。① 【设置 ▾】下拉菜单在深色主题下**文字发灰、几乎看不清**；
> ② 拖拽点位方块时，**原窗口格子里还留着一份方块**，与"方块已被拿起来跟手移动"不协调。

### 改动范围

- **`Controls/DropdownMenu.cs`（文字可读性，两条一起改）**：
  - **行控件不再用 `Color.Transparent` 铺底**：透明绘制依赖父窗体 `OnPaintBackground` 配合，
    无边框 Form + Region 裁剪时并不总生效；失效就露出系统浅灰白，而文字仍按主题取色
    （深色给 220 浅灰）→ **白底浅灰字**，正是现场看到的样子。
    现在行自己铺 `AppTheme.Surface`（与卡片底色同源），并在 `OnPaint` 里先 `FillRectangle` 铺满。
  - **文字色改为"按实际底色亮度"选**（新增 `ContrastFore(background, muted)`）：
    不再假设"主题状态与卡片底色同步"。亮底给深字（38,50,62）、暗底给亮字（242,244,247），
    禁用项各降一档但仍可读。**任何主题/时序组合下都不会再凑出低对比度**。
- **`Controls/WindowSlotCell.cs`（拖拽源格留空）**：
  - `OnPaint` 在 `IsDragSource` 时**跳过方块绘制**（只留空槽位底 + 左上角序号徽标），
    并把 `PointPillBounds` / `PointLabelBounds` / `ProgramBadgeBounds` 一并清空——
    视觉上"这颗点位正在空中"，也保证点不到看不见的东西。
- **测试沉淀**：`UiProbe.cs` 拖拽组补 2 条——"源格标记 IsDragSource"+
  "源格三个命中区已清空（原位留空、点不到）"。

### 为什么这么改

- 菜单那一处**根因是"底色与文字取色不同源"**：只调深色文字更白，遇到"白卡片"照样白搭；
  按底色亮度算字色才是从根上保证对比度，且以后新增主题也不会再踩。
- 拖拽留空是**空间语义**问题：方块是"被拿起来"的实体，原位再画一份等于"一个点位同时出现在两处"，
  用户无法判断哪个才是真的。留空 + 幽灵跟手 = "东西已经在你手里"。

### 验证

- MSBuild Debug 构建零 error；`run-all.ps1` 全绿（回归全通过 + UI 探针 + 两轮冒烟）。
- 真实屏幕截图（`CopyFromScreen`，走 DWM 合成）实测对比度：深色 **4.43:1**、浅色 **5.00:1**，
  均达 WCAG AA 附近，深色普通项文字为近白（242,244,247）。
- 拖拽态实拍：窗口1 的方块消失、只剩"窗口 1"徽标与空槽位；其余 20 窗正常显示。

## V2.18.25（2026-12-05）窗口点位配置：程序号并进点位方块，删掉整块"相机程序映射"区

> **背景**：用户实拍红框指出 `WindowPointForm` 下方两块内容——"相机程序映射"表格
> （相机下拉 + 点位/程序号两列 + 新增/删除映射按钮）和【编辑点位】按钮——问"能不能删掉、
> 操作融合到上方的窗口格子里"。分析结论：**两者都能融合，且融合后语义更顺**：
>   - **程序号本来就是"点位"的属性，不是窗口的属性**。格子里本来就写着"上相机·点位3"，
>     程序号是同一个东西的另一面，放在一起用户不用在"格子"和"表格"之间来回对照
>     （旧表格最容易出的错就是"看着窗口 5 的图、改着表格第 3 行"）；
>   - **【编辑点位】已被 V2.18.21 的拖拽完全覆盖**：候选点位 = 该型号各相机点位表全部点位，
>     而窗口数 ≥ 点位数 → 每个候选必然已被某窗口占用 → 选中必触发互换 = "把点位拖到那一格
>     松手"，是同一个操作的两套入口。

### 改动范围

- **`Controls/WindowSlotCell.cs`（程序号画进点位方块内部，方块两行）**：
  从"一行点位文字"改为**一个方块、内部两行**，两者始终在同一个圆角框里：
  ```
  ┌──────────────────────────┐
  │ ≡        上相机          │   ← 第 1 行：相机名（双击改点位）
  │      P001 · 点位1        │   ← 第 2 行：程序号 · 点位号（双击改程序号）
  └──────────────────────────┘
  ```
  - 新增 `CameraText` / `CameraShortText` / `PointNumberText` / `ShortPointNumberText` /
    `ProgramText` / `ProgramConfigured` / `PointLabelBounds` / `ProgramBadgeBounds` /
    `ProgramHovered` / `PointLabelHovered` 对外状态；`ApplyState` 加带程序号的 13 参重载
    （旧签名保留，不画程序号 = 旧行为）。
  - 两行各自悬停提亮（第 1 行淡蓝底、第 2 行品牌蓝底白字），明确告诉用户"这两行都能双击、各改各的"。
  - **为什么不做成"胶囊左右两段"**：7 列时格子仅约 94px 宽，相机名 + 程序号 + 点位号三项挤一行
    必然缩写（实测"上·点10 · 8"），现场难读；改两行后每行都能给足字号与留白。
  - **宽度三级择优**（仍要防超长）：“P001 · 点位1” → “P1 · 点1” → “P1·1” → 极端窄格只留点位号。
    **绝不整体丢弃程序号**——那会让用户以为没配程序，而运行时其实正在切程序。
  - **拖拽时方块保持原样**（用户明确要求）：源格不再变虚线"移动中"，只把整体抬起来跟手移动。
- **`Views/WindowPointForm.cs`（删整块程序映射区，约 500 行）**：
  - 删除 `BuildProgramGrid` / `PopulateCameraItems` / `ModelCandidatesFor` /
    `SyncModelForCamera` / `ApplySelections` / `RefillStationColumn` / `NumText` /
    `EnsureGridValuesInCandidates` / `EnsureCandidate` / `_slot` / `ReloadProgramGrid` /
    `CellText` / `FlushProgramGrid` / `EditSelectedPoint` 与全部 DataGridView 事件
    （CellPainting / EditingControlShowing / CellBeginEdit / CellEndEdit / DataError）。
  - 新增 `InitModelSelector()`：只保留**型号下拉**（候选 = 当前运营型号 ∪ 全局型号），
    上移到矩阵正上方——矩阵是按型号点位表铺排的，用户需要"跑 U171 时预配 Z121"。
  - 新增 `ResolveProgramNo(cameraId, stationNo)`：查表口径**逐字对齐**
    `ProductionCoordinator.ResolveProgramForStation`（型号表命中即定论，哪怕该点位不在
    表里也不回退默认表；型号没配表才回退 `StationPrograms`）。**必须先读编辑副本
    `_programEdits` 再读原配置**——否则用户刚改完 P7→P5、界面却还显示 P7（开发期实测踩到）。
  - 新增 `SetProgramNo(cameraId, stationNo, programNo)`：先删该点位既有行再按新值决定
    是否加回；`programNo = -1`（不切换）**等价于从型号表里删掉这一行**，与旧表格
    【删除选中行】语义完全一致。
  - 新增 `EditProgramForWindow(idx)`（**双击第 2 行**）：弹程序号选择框
    （不切换 / 0~127），标题写清"窗口 N / 哪台相机 / 哪个点位 / 哪个型号"四要素防改错。
  - 新增 `EditPointForWindow(idx)`（**双击第 1 行**）：**接管已删除的【编辑点位】能力**——
    候选 = 该型号各相机点位表全部点位，选中被别的窗口占用的点位自动互换
    （与拖拽换位同语义，含禁用状态跟随点位迁移）。
  - **交互改为"单击只选中、双击才编辑"**（用户明确要求）：编辑入口收进
    `OnCellMouseDoubleClick`，`OnCellMouseDown` 只负责进拖拽状态机；
    命中哪一行决定编辑什么（第 2 行 → 程序号、第 1 行 → 点位）。
  - **编辑弹窗里的 `KxPillComboBox` 必须显式设 `Height = 30`**：它是 Panel 外壳，
    只给 Width 时圆角按错误长宽比算、被画成扁椭圆（用户实拍指出"编辑弹窗显示异常"）。
  - `RefreshCells` 按"该点位相机 + 当前型号 + 点位号"算程序号传给格子。
- **`Views/WindowPointForm.Designer.cs`**：删除 `grpProgram` / `lblCamera` / `cmbCamera` /
  `lblProgHint` / `dgvPrograms` / `colStation` / `colProgram` / `btnAddProg` / `btnDelProg` /
  `btnEditPoint` 共 10 个控件；新增 `lblModel` + `cmbModel` 到矩阵上方；
  **客户区高度 664 → 454**（窗体总高 696 → 486，矮了 210px）。
- **测试沉淀**：
  - `TestRunner.cs` ⑩ 组整体重写：原测的 `NumText`/`CellText`/`EnsureCandidate`
    （下拉候选防回退）已随表格删除，改测 `FindProgramNo` 口径（0 合法 / -1 不切换 /
    越界 200 当未配 / null 表）+ 型号表"命中即定论不回退默认表"+ 切型号回退默认表。
  - `UiProbe.cs` ① 组整体重写：旧控件 8 个全部消失、查表口径、程序号值与"未配"显示、
    **两行命中区都在方块内部且上下不重叠（"一个框"结构锚点）**、
    **按下两行都不弹窗只进待拖（单击只选中）**、双击编辑入口已挂、`SetProgramNo` 改值与
    "不切换=删行"、点确定写回、切型号换表。
  - `UiProbe.cs` ② 组：删掉 `ModelCandidatesFor`/`SyncModelForCamera` 联动断言，
    改为"旧方法已删除"回归锁 + 程序号查表/写回断言；布局锚点改为
    "提示 → 型号行 → 矩阵 → 按钮"四段垂直顺序 + "无空白下沿"。
- **文档**：`AGENTS.md` 窗口点位配置与 `WindowSlotCell` 两行、`docs/IrisVision.md`
  第一部分与第八部分、`README.md` 版本 badge 与测试数同步。

### 为什么这么改

- 现代配置界面的原则是"**在对象上改对象**"：程序号属于点位，就该在点位所在的格子上改；
  独立的表格要求用户先在矩阵里找到窗口、再去表格里找对应行，多一次心智映射就多一类错。
- **程序号与点位必须是"一个框"**（用户明确要求）：拖拽时两者本来就一起走，拆成两个框
  会暗示"程序号属于窗口"——换个点位后程序号却变了，用户会困惑。合进一个方块后，
  视觉上就是"这颗点位带着它的程序号"，拖走也是整体搬走。
- **两行优于一行分段**：格子只有约 94px 宽，一行塞三项必须缩写到看不懂；两行能让相机名与
  "程序号·点位号"各自完整可读，且"第 1 行=点位、第 2 行=程序号"的映射关系更直观。
- **单击只选中、双击才编辑**：单击本来就是"选中后按禁用/启用"的定位操作，若单击就弹窗，
  用户每次点格子都会被模态框打断；双击是 Windows 里"编辑这个对象"的通用手势。
- 删掉两个独立入口后，本窗只剩三件事：**拖方块换位 / 双击第 1 行改点位 / 双击第 2 行改程序号**
  （外加右键禁用），操作面从"7 个控件 + 2 个下拉 + 1 张表"收敛到"1 个下拉 + 2 个按钮 + 格子本身"。
- 保留型号下拉是必须的：矩阵形状与点位归属全按型号点位表算，删了就没法在本窗预配别的型号。

### 验证

- MSBuild Debug 构建零 error。
- `run-all.ps1` 全绿：回归用例全部通过、UI 探针 **206** 项、两轮进程冒烟通过。
- 真进程实拍（3×7 共 21 窗，U171）：方块第 1 行"上相机"/"下相机"、第 2 行"P000 · 点位1"……
  "P003 · 点位4"，与 `DefaultCameras()` 的 U171 映射逐条一致。
- 程序号弹窗端到端实测：双击第 2 行 → 弹窗标题"相机程序号 - 窗口1"、候选含"不切换"+0~127、
  下拉恢复为正常胶囊形状（不再是扁椭圆）→ 选 9 → 点确定 → `ResolveProgramNo` 由 0 变 9，链路完整。
- 窗体高度 696 → 486（矮 210px），界面无空白下沿。

## V2.18.24（2026-12-04）标题栏下拉菜单重做：白卡片 + 文字行 + 悬停高亮

> **背景**：用户实拍红框指出主界面【设置 ▾】弹出的下拉"很丑"。旧实现是 V2.17.x 的
> "一列实心蓝色胶囊按钮"（每项 `KxPillButton`、品牌蓝铺底 + 白字、宽恒等于主按钮 88px），
> 六个蓝块堆在白卡片上：颜色噪音大、和标题栏主按钮抢视觉，且没有"这是菜单"的操作暗示，
> 中英文都被 88px 挤得很局促（英文菜单项当年只能人为缩写，如 "Switch account" → "Switch"）。

### 改动范围

- **新增 `Controls/DropdownMenu.cs`（本版核心）**：标题栏下拉菜单专用控件族。
  - `DropdownMenuItem`：菜单项模型 + 静态工厂 `Action(text, click, enabled)` / `Separator()`。
  - `DropdownMenu.Show(host, items)`：在触发按钮下方 4px 左对齐弹出**无边框圆角卡片**
    （10px 圆角 + 1px 描边 + `CS_DROPSHADOW` 系统投影），越界自动翻到上方/向左收。
  - `DropdownMenu.ComputeCardSize(hostWidth, maxTextWidth, itemCount, separatorCount)`
    （`public static` 纯函数，供回归用例直测）：宽 = `max(148, 主按钮宽, 最长文本 + 32)`；
    高 = `6×2 + 行数×34 + 分隔线数×9`；非法输入一律钳到 ≥1（防 0 宽窗被系统撑成 136）。
  - 视觉：**透明底文字行、左对齐**；悬停/键盘选中时该行铺浅蓝圆角高亮（浅色=白混 10% 品牌蓝、
    深色=深灰混 30% 蓝）+ 左侧 3px 蓝色指示条 + 文字转蓝（深色转亮蓝）；禁用项灰字、
    不响应鼠标与 Enter；分组之间 1px 分隔线（左右缩进 16px）。
  - 交互：点项执行前先关菜单；失焦自动关；`ProcessCmdKey` 接管 Esc / ↑ / ↓ / Enter / Space
    （**不用 KeyDown**：菜单行是子控件，方向键会被"对话框键"机制先吃掉，实测 KeyDown 完全失灵）。
  - 弹出后显式 `form.Activate()`：`Show(owner)` 不保证抢焦点，不激活时键盘导航与"点外面收起"都不成立。
- **`Views/MainForm.cs`**：
  - `ShowAboutMenu()` 改为组装 `List<DropdownMenuItem>` 调 `DropdownMenu.Show`，
    并给权限区与外观区/功能区之间加分隔线（`hasPermissionSection` 为真才画，未登录时不会凭空多一条线）。
  - `ShowLoginMenu()` 同步改造，英文项恢复完整文案（"Switch account" / "Users" / "Log out"），
    不再需要为 88px 宽强行缩写。
  - **删除**旧的 `ShowDropdownPopup(...)`、`ComputePopupItemSize(...)`、`PopupItemVPad`（约 170 行），
    原位置留一段说明注释（为什么删、新实现落在哪），避免后人再照旧路径改。
- **`IrisVision.csproj`**：注册 `Controls\DropdownMenu.cs`（老式 csproj 必须显式 Compile Include）。
- **测试沉淀**：`TestRunner.cs` ㉒ 组改为 `DropdownMenu.ComputeCardSize`（最小宽/文本自适应/
  主按钮更宽取按钮宽/行数与分隔线高度/非法钳制/英文 "Switch account" 装得下）；
  `UiProbe.cs` 新增 ⑩ 组（9 条）：卡片已弹出、宽高与纯函数一致、行控件数=项+线、
  已套圆角 Region、底色取主题 Surface、无边框、键盘处理器已装配、Esc 能关。
- **文档**：`AGENTS.md` 关键文件导航新增 `Controls/DropdownMenu.cs`、`docs/IrisVision.md`
  第一部分补菜单操作说明与第八部分版本记录。

### 为什么这么改

- 现代菜单的通用语言是"**白卡片 + 文字行 + 悬停高亮**"，而不是"一叠实心彩色按钮"——
  后者让人误以为是工具栏，且六个高饱和蓝块会把视线从标题栏/画面区拉走。
- 宽度按文本自适应后，中英文都能完整显示，不再需要"为了塞进 88px 而缩写文案"这种隐性妥协
  （这是本版**主动推翻** V2.17.2 "选项宽恒＝按钮宽"的旧口径，理由是那条约定本身造成了裁字/挤字）。
- 键盘导航走 `ProcessCmdKey` + 显式 `Activate()`：菜单要能用 ↑/↓/Enter 操作，也必须能"点外面收起"，
  这两条都依赖窗口真正成为活动窗口，`Show(owner)` 单靠不够（V2.18.24 实测：不激活时按 ↓ 毫无反应）。

### 验证

- MSBuild Debug 构建零 error。
- `run-all.ps1` 全绿：回归用例 1026 项、UI 探针 184 项（新增 9 条）、两轮进程冒烟。
- 真进程实拍：浅色/深色主题下菜单均正确（深灰卡片 + 浅色文字 + 蓝灰高亮 + 左侧蓝条），
  ↓/↑ 键盘高亮移动、Enter 执行、Esc 关闭均实测通过；切换主题后菜单即时跟随。

## V2.18.23（2026-12-04）窗口点位拖拽手感优化：幽灵胶囊从原位浮起、严格跟手

> **背景**：用户反馈"按住点位拖动时，点位框会移到鼠标右侧，希望更跟手——按住拖动不瞬移，
> 在当前位置浮起跟着鼠标移动"。根因是 V2.18.21 的拖拽幽灵固定钉在鼠标右下 `(14,10)`，
> 一进入拖动就"瞬移"到鼠标旁边，视觉上像点位被甩出去。

### 改动范围

- **`Views/WindowPointForm.cs`（拖拽 ghost 定位，核心改动）**：
  - 新增字段 `_dragGrabOffset`（鼠标屏幕坐标 − ghost 左上角屏幕坐标），进入拖动时算一次、全程不变。
  - 新增 `AnchorGhostToSource(idx)`：ghost 初始位置对齐**源格点位胶囊**（以胶囊中心为基准、
    按 ghost 自身尺寸居中；`PointPillBounds` 未就绪时兜底整格、再兜底鼠标位置）。
  - `MoveGhost(screen)` 改为"鼠标屏幕坐标 − `_dragGrabOffset` → 换算客户区"，
    实现**鼠标移多少、幽灵移多少**，不再固定贴鼠标右下。
  - 新增 `GetPillBoundsOnForm` / `GetCellBoundsOnForm` / `GetCellAt` 三个小工具（越界防御，
    后续拖拽辅助逻辑共用）；ghost 仍 `Enabled=false` 不参与命中测试，目标格判定不受遮挡影响。
- **文档**：`AGENTS.md` 拖拽红线 ③ 改口径（禁止固定偏移、锚定源胶囊 + 抓取偏移跟手）；
  `README.md` 拖拽换位段、`docs/IrisVision.md` 第一部分与第八部分版本记录同步。

### 为什么这么改

- 用户按住的视觉目标就是那颗点位胶囊，"从原位浮起"最符合直觉；固定右下偏移会让按住瞬间
  胶囊跳位、鼠标与胶囊失去"捏住"的对应关系，拖到目标格时也容易误判距离。
- 抓取偏移是纯平移换算（不放大、不加速），100% 跟手；且不改变拖拽阈值、命中判定、
  Esc 取消、交换语义等既有逻辑，风险面极小。

### 验证

- MSBuild Debug 构建零 error。
- UiProbe `TestWindowEditing` 拖拽端到端新增两条锚点：
  "幽灵从源胶囊原位浮起（不贴鼠标右下）" + "鼠标移 (37,23) 幽灵同幅平移"；
  全量 `run-all.ps1`（回归 1027 + UI 探针 175 + 两轮冒烟）全绿。

## V2.18.22（2026-12-04）删除「SN 传往」与 MES 直传：SN 只走 S7-300 中转

> **背景**：用户要求删掉【设置】→【系统配置】里的「SN 传往」下拉与「MES 地址」输入框："这两处控件删掉吧，
> 没有保留的意义了，当前这个项目根本也用不上"。追问后明确选择**一起删干净**——不只删界面，连底层
> "SN 传往 PLC / 传 MES"的能力、配置段、服务与寄存器写入代码全部移除，代码里不再保留这套概念。

### 改动范围（删除项）

- **界面（`Views/SettingsForm.cs` / `.Designer.cs`）**：删除 PLC 区行尾「SN 传往」下拉（`cmbSnTarget`）、
  显示窗口行尾「MES 地址」框（`txtMesUrl`）及其标签，共 4 个控件；同步删除加载/保存/双语/ToolTip/
  "仅上传 MES 时可编辑"联动代码；ASCII 布局图去 SN 行。
- **配置模型（`Models/AppConfig.cs`）**：删除顶层 `Sn` 属性、`SnRouteConfig` 类、`SerialNumberTargets`
  常量类，以及 `PlcConfig.ScanSerialNumberAddress` / `ScanSerialNumberLen`（40013 SN 区配置）。
- **服务（`Services/`）**：
  - 删除 `MesService.cs`（HTTP POST `{sn,model,time}` 直传 MES），`IrisVision.csproj` 同步移除 `<Compile>`；
  - `ProductionCoordinator`：删除 `_snRoute` / `_mes` 字段、构造参数与分流逻辑；`DeliverSerialNumber`
    收敛为只做两件事——`S7RelayService.SetSerialNumber`（S7 缓存，后台写 DB1）+ `ReportService.SetSerial`
    （本地报表补 SN），**不再写汇川任何寄存器**；
  - `PlcService`：删除 `_currentSerial` 缓存、`WriteSerialNumber`、建站回写 SN、上电清 SN 区；
    `EnsureConnected` 现在只复位结果寄存器 + 回写当前型号；
  - `MainForm`：删除 `_mes` 字段、`new MesService(...)`、两处构造传参与两处 Dispose。
- **配置加载（`Utils/ConfigStore.cs`）**：删除 `sn` 段兜底逻辑；旧 `appconfig.json` 里残留的 `sn` 段
  由 Newtonsoft 直接忽略（不迁移、不报错、不写汇川）。
- **协议与文档**：汇川寄存器表只到 `40012`，`40013~40024` 的"扫码 SN 序列号区"整段删除；
  SN 唯一去向 = S7-300 的 DB1（`s7Relay` 段）。`docs/MES对接说明.md` 加"已作废（V2.18.22）"横幅，
  仅作历史存档；`docs/上位机PLC通信接口定义文档.md`、`README.md`、`docs/IrisVision.md` 与两份培训手册
  同步改为"SN 只走 S7 中转"口径。

### 为什么这么改

- 现场 MES 只支持西门子驱动，SN 从一开始就得经 S7-300 中转；直传 MES 需要一个**不存在的** MES HTTP
  接口，写汇川 SN 区也与现场 PLC 点表对不上——两条通路都是"备而不用"的历史包袱，
  留着只会让配置页多两个让人误配的控件（V2.17.3 就曾因它们默认值配错导致"SN 哪儿也没去"）。
- 删干净而不是隐藏：隐藏仍要维护配置模型/服务/测试，且旧 `sn` 段会继续误导现场排查；
  彻底删除后"SN 去哪"只有一个答案，排查链路最短。

### 验证与测试沉淀

- MSBuild Debug 构建零 error。
- **回归用例（1027 条）全 PASS**：
  - 删除原 ⑨ / ⑳ 组（SerialNumberTargets 判定、MES 报文）与 ⑰ 组两条 SN 写入用例；
  - ③ 组新增防回退断言：配置 JSON 不含 `sn` 段、`AppConfig` 不再有 `Sn` 属性；
  - ⑰ 组 `DeliverSerialNumber` 改为"只更新 S7 缓存 + 报表，**不写 PLC 任何寄存器**"锚点。
- **UI 探针（173 条）全 PASS**：原 `TestSettingsSnRoute` 替换为 `TestSettingsS7Page`
  （断言设置页已无 `cmbSnTarget`/`txtMesUrl`、S7 中转弹窗参数预载、下拉观感三锚点迁到
  `S7RelayConfigForm.cmbResultMode`）；进程冒烟两轮通过（建站/上电初始化日志关键字）。
- **文档同步**：`AGENTS.md`（PLC 协议段、`PlcConfig` 字段、AppConfig 导航）、`README.md`、
  `docs/IrisVision.md`（§5.5 寄存器表/时序/示例，保留第八部分历史版本记录）、
  `docs/上位机PLC通信接口定义文档.md`、`docs/光阑视界客户技术手册.md`、`docs/光阑视界内部手册.md`。
  第八部分（版本演进）与 `CHANGELOG` 的旧版本记录**保持原样**，作为历史留痕。

## V2.18.21（2026-12-04）窗口点位配置改「拖拽换位」：删交换按钮 + 双层灵动格子 + 提示两行化

> **背景**：用户要求去掉 `WindowPointForm` 底部的【交换位置】按钮——"点两格交换"要多点一次、还要记住
> 先点哪个，现场操作员容易懵；改为**鼠标按住点位胶囊直接拖到目标格松手**，并要求整体观感"有灵动感、
> 有创意、简洁易学"。同时明确一条设计边界：**窗口序号永不交换**（序号是槽位属性），只有点位换格。

### 改动范围（`IrisVision` 宿主；库不变，仍 V1.6.2）

- **新增 `Controls/WindowSlotCell.cs`（双层格子自绘控件）**
  - 底层槽位 = 左上角固定「窗口 N」徽标（永不参与交换）；上层 = 中央可拖点位胶囊
    「相机·点位N」+ ≡ 抓手；空窗口画虚线槽 + 「拖入点位」提示；禁用窗口灰底 + 灰胶囊。
  - 三种模式 `WindowSlotMode{Point,Empty,Disabled}`、四种高亮
    `WindowSlotEmphasis{None,Selected,DropTarget,SwapDone}`，状态统一走 `ApplyState`。
  - 动效：悬停胶囊轻微上浮 + 投影、拖拽目标格呼吸边框、交换完成绿色呼吸脉冲（80ms 一跳 ≈1.6s 熄灭）。
  - 绘制与 Region 用**同一尺寸、同一半径**的圆角路径；只 Dispose 自己 new 的字体副本，绝不碰 `Control.Font`。
- **`Views/WindowPointForm.cs`（核心改写）**
  - 删除 `btnSwap`、`_swapping`、`_swapA` 与"点两格交换"整套逻辑；新增拖拽状态机：
    `MouseDown` 记录起点 → 超 4px 阈值进入拖拽（建顶层 ghost `Panel`、`Capture` 鼠标）→
    `MouseMove` 高亮目标格 → `MouseUp` 落点即 `SwapCells(a,b)`（含禁用状态跟随点位迁移）。
  - 取消路径：Esc、松手在空白处/同一格、空↔空 → 一律不交换，并置 `_suppressNextClick` 吞掉随后单击。
  - 未超阈值松手 = 单击选中（保留【编辑点位】【禁用/启用】定位语义）；右键禁用照旧。
  - `HighlightFor`/`ApplyCellHighlight`/`ApplyCellBorderOnly` 删除，改为 `EmphasisFor` + `RefreshCells`
    （优先级：交换完成绿 > 拖拽目标蓝 > 普通选中黄；禁用格灰底只加粗边框）。
  - `FlashSwap` 由一次性 1600ms 闪烁改为 80ms 呼吸脉冲（`_pulsePhase` 驱动，20 跳后熄灭）。
  - `_cells` 类型 `KxPillButton[,]` → `WindowSlotCell[,]`；`BuildMatrix` 挂鼠标事件、不再订阅 Click。
  - 提示文案两层：`lblHint` 常驻只留两行核心操作；完整 7 条规则移到 `HintDetailText()` 作悬停 ToolTip
    （`ScanFailForm` 同款"先看两行、要细节悬停"思路，降低现场学习成本）。
  - 顺带修既有布局 bug（V2.18.18 引入）：纯绝对定位窗补自动标题栏时，库只把 `Top<32` 的 `lblHint`
    下移、矩阵不动 → 提示第二行被 `pnlMatrix` 压住（截图上完全不可见）。新增
    `MakeRoomForAutoHeader()`（客户区 +32、全部 `Dock=None` 控件 +32，借鉴 `DirTreeEditForm`），
    并在 `InitializeComponent()` 后立即调用；`ApplyHintHeightForLanguage` 的布局基准常量同步 +32，
    且中英文统一走"实测文本高度（下限 42px）"，高 DPI 下也不再截断。
- **`Views/WindowPointForm.Designer.cs`**：删除 `btnSwap` 声明/初始化/`Controls.Add`；底部按钮重排为
  编辑点位(20) / 恢复默认(130) / 禁用启用(240) / 确定(540) / 取消(640)；头注释 ASCII 图与
  `lblHint.Text` 同步为拖拽口径。
- **`Views/SettingsForm.cs`**：设置页所有旧"交换位置"提示文案（自适应提示、点位按钮 ToolTip、
  行列 ToolTip、注释）统一改为"拖拽换位"口径，避免入口文案与配置窗内实际操作不符。
- **`Utils/UiRound.cs`**：新增 `RoundPath(Rectangle)` / `RoundStrokePath(Rectangle)` /
  `RoundRegion(Rectangle)` 三个转发方法，宿主不直连库。
  **实测坑**：库 `KxRoundPath.InnerPath(Rectangle)` 只按宽高从 (0,0) 建路径、**忽略 rect.X/Y**，
  直接拿来裁非零坐标控件会整块偏移（截图：徽标/胶囊画到别处）。库给另一项目复用、不宜改行为 →
  在 `UiRound.RoundPath` 内做平移补偿，新增 `RoundStrokePath(Rectangle,...)` 重载，
  **禁止各调用方自己补偏移**。

### 为什么这么改

- 拖拽 = "所见即所拖"：按住点位、看到 ghost 跟随、目标格亮蓝、松手即换，比"先点按钮、再点两格"少一步、
  且不需要记住起点；单击/右键/编辑点位等既有操作全部保留，老用户零迁移成本。
- 窗口序号是槽位属性（存图目录、PLC 通道、禁用标志都按窗口序号对齐），**只换点位不换序号**才不会
  把"窗口 N"的语义搅乱——因此做成"固定槽位 + 浮动胶囊"两层，视觉上直接表达"什么能动、什么不能动"。
- 交换仍只走 `SwapCells`：禁用状态跟随点位迁移（V2.14.20）等既有语义零改动，不会出现"两条交换路径两套规则"。

### 验证与测试沉淀

- 构建 Debug 零 error；四态截图（默认/选中/拖拽目标/交换完成）与深色主题截图目检通过：
  徽标、胶囊、抓手、空槽虚框、ghost 位置均正常，提示两行完整无遮挡。
- **UiProbe `TestWindowEditing` 扩充**：拖拽端到端（MouseDown→超阈值→拖到目标→MouseUp 即互换）、
  Esc 取消（点位零改动 + 吞单击）、未拖动松手=单击选中、空窗口拖入（点位搬入/原窗变空）、
  以及布局回归锁（提示标签 Top≥32 / 不与矩阵重叠 / PreferredHeight≤Height / 间距≥4 / ToolTip 更详细）
  + 删除锚点（`btnSwap`/`_swapping`/`_swapA` 不存在、`_cells` 元素是 `WindowSlotCell`）。
- 全量 `run-all.ps1`：构建 OK + 回归用例 **1095/1095** + UI 交互回归 **183/183** + 两轮进程冒烟，全部通过。

## V2.18.20（2026-12-04）修复【软件调试】弹窗崩溃：KxPillButton 误释放父容器字体

> **背景**：用户点击【设置】→【软件调试】时弹出 WinForms 未处理异常框（标题「光阑视界」，
> 消息「参数无效」），开发者模式窗体完全打不开。截图与临时探针均复现，异常堆栈：
> `Label.set_AutoSize → GroupBox.DisplayRectangle → Font.GetHeight → ArgumentException: 参数无效`，
> 位置在 `DeveloperModeForm.InitializeComponent()` 的 `lblScannerCode.AutoSize = true`。
> 该入口对应改版前 dev 登录后自动弹出的同一个窗体，属于既有窗体，与 V2.18.19 菜单改动无关。

### 根因（库控件字体所有权 Bug，IrisVision 侧仅被触发）

- `DeveloperModeForm.Designer.cs` 先给 `grpScanner` 设 `微软雅黑 10pt Bold`（子按钮**继承同一个
  Font 对象引用**），随后给 `btnScannerTrigger` 设 `微软雅黑 9pt`。
- 库控件 `KxPillButton.RebuildBoldFont()` 在 Font 本身为粗体时，把**借用的父容器 Font 引用**
  缓存为自己的加粗副本（`_boldFont = Font`）；下一次字体变化时执行 `_boldFont.Dispose()`
  ——**把 GroupBox 的字体对象释放掉了**。
- 之后 `Label.AutoSize` 触发父容器布局，`GroupBox.DisplayRectangle` 需要 `Font.Height`，
  已释放的字体直接抛「参数无效」，窗体构造中断。
- 它是全局性隐患：任何「GroupBox/窗体设粗体字体 + 内部 KxPillButton 再改字体」的窗体都会踩，
  只是 `DeveloperModeForm` 的控件顺序恰好把崩溃点落在 AutoSize 上。

### 改动范围（库 + 宿主测试/文档）

- **`ThirdParty/kaleidoscope`（库 V1.6.1 → V1.6.2）**
  - `Kaleidoscope.UI/WinForms/KxPillButton.cs`：新增 `_boldFontOwned` 所有权标志；
    `RebuildBoldFont` / `Dispose` 只释放**自己 new 的加粗副本**，`Font.Bold == true` 时借用的
    `Font` 引用一律不碰。公开 API 与加粗显示行为不变。
  - `Kaleidoscope.UI/WinForms/README.md`：新增「字体所有权：借用引用绝不 Dispose」铁律小节
    （借用 vs 自建对照表 + 本次事故背景），供所有引用库的宿主（含 HuaJiVision）接入时对照。
  - `CHANGELOG.md`（库内）：新增 V1.6.2 小节；`Kaleidoscope.UI.WinForms.csproj` 版本号同步。
- **`IrisVision`（宿主代码无功能改动）**
  - 无需改窗体代码：引用库新版本即修复（`DeveloperModeForm` 构造已实测通过）。

### 验证与测试沉淀

- 最小探针：GroupBox + KxPillButton + Label.AutoSize 复刻 Designer 顺序，修复前父字体被释放、
  `Font.Height` 抛异常；修复后正常（父字体 18px）。
- 完整窗体探针：`DeveloperModeForm` 构造成功（`ClientSize=820×1032`，含圆角标题栏 32px）。
- **UiProbe 新增 ⑨ 组**：`TestPillButtonFontOwnership` 把上述崩溃路径固化为回归锚点
  （父字体可测量 + Label.AutoSize 不抛异常 + BoldText 仍可用）。
- 库侧独立构建：`Kaleidoscope.UI.WinForms.csproj` 双目标（net472 + net8.0-windows）均通过。
- 全量 `run-all.ps1`：构建 OK + 回归用例 **1095/1095** + UI 交互回归 **153/153**（含新增 ⑨ 组 3 条）
  + 两轮进程冒烟，全部通过（28.3s）。

## V2.18.19（2026-12-04）设置菜单按账号权限出项：【系统配置】直弹配置窗 + 【软件调试】独立入口

> **背景**：用户提出两条菜单交互要求——
> ① 【设置 ▾】→【系统配置】点下去必须**直接弹系统配置窗体**（此前开发者 dev 账号点它会跳去开发者模式窗体，
>    与菜单文字不符）；
> ② 【系统配置】项必须**账号权限 ≥ admin**（普通账号 user / 开发者 dev）才出现；开发者账号还应多出一个
>    **【软件调试】**项，点击进入开发者测试页面（DeveloperModeForm）。
> 另：用户截图显示当前以 admin 账号登录，设置菜单里有系统配置——本次把 dev 的调试入口显式化成独立菜单项，
> 不再靠"点系统配置按身份分流"藏入口。

### 改动范围（`IrisVision`，无库变更）

- **`Views/MainForm.cs`**
  - `ShowAboutMenu` 改为按权限动态出项，显示顺序：**系统配置**〔权限 ≥ admin〕→ **软件调试**〔仅 dev〕→
    语言 → 主题 → 数据报表 → 软件授权。
  - 新增权限判定纯函数 `CanOpenSystemConfig(LoginRole role, bool securityEnabled)` /
    `CanOpenDeveloperTools(...)`（public，供回归用例直测）+ 实例包装
    `HasSystemConfigPermission` / `HasDeveloperToolsPermission`：
    · `security.adminEnabled=false`（未启用登录校验）→ 系统配置按旧行为开放；软件调试只认角色
      （未登录看不到，但开发者手动登录 dev 后照常出现——调试常在校验关闭的环境做）；
    · 已启用 → 必须登录且会话未超时：普通账号/开发者显示系统配置，仅开发者额外显示软件调试；
    · 操作员/未登录/会话过期 → 两个入口都不出现。
  - `OpenSettingsCore`：普通账号与开发者**统一进 `SettingsForm`**（不再跳开发者模式）；
    操作员/None 统一提示"权限不足"。
  - 新增 `OpenDeveloperMode()`：仅开发者可进 `DeveloperModeForm`，复用主窗体 PLC/相机/扫码枪/S7 实例，
    点击前二次校验权限（防"菜单弹出后会话过期/切换账号"绕过）。
  - 同步类头 ASCII 布局图与【设置】按钮悬停提示文案。
- **`Views/LoginForm.cs`**：`LoginRole` 枚举与类头注释同步新权限口径（Admin → 系统配置；
  Developer → 系统配置 + 软件调试；Operator → 两个入口都不显示）。

### 验证与测试沉淀

- `TestRunner` 新增 **㉘ 设置菜单权限** 组（11 条）：未启用登录校验 / 未登录 / 普通账号 / 开发者 / 操作员
  的边界组合（含"关闭校验 + 登录 dev 仍出现软件调试"），防止后续改规则漏改一侧。
- 构建通过；回归用例 **1095/1095**；全量 `run-all.ps1`（UI 探针 + 两轮进程冒烟）全绿。

## V2.18.18（2026-12-04）界面收尾：报表窗多余关闭钮 + 存图目录配置窗顶部重叠

> **背景**：用户发来两张实拍截图——
> ① 本地数据报表窗口【筛选条最右侧】多出一个红底 ✕ 按钮（菜单栏右上角本来已有最小化/最大化/关闭
> 三个按钮，这个纯属多余）；
> ② 图片存储目录结构配置窗口顶部「根目录:」与「目录层级列表」两行文字**叠在一起**，且窗口偏矮、
> 底部按钮贴着窗沿（用户明确说"窗口 height 可以适当增加"）。

### 根因（两处都是 V2.18.13 圆角化的后遗症）

- **报表窗红 ✕**：`UiRound.MakeFormRound` → `EnsureCloseButton` 要给"已有横幅"的弹窗补一个备用
  关闭钮，而它靠 `FindDialogHeader` **猜**哪条面板是标题栏（按"Dock=Top + 高度 24~80"取第一个命中）。
  报表窗有**两条** Dock=Top 的矮面板：菜单栏（56px）与筛选条（46px），筛选条先被 Add、先命中 →
  备用关闭钮被加到了**筛选条右侧**，与菜单栏自带的关闭钮重复。
- **配置窗文字重叠**：`DirTreeEditForm` 是**纯绝对定位**布局（无 Dock 容器）。`EnsureRoundDialogHeader`
  补 32px 标题栏后，只把"顶边 <32px"的控件单独下移 32px——本窗第一行「根目录:」设计在 Y=23~26
  （被下移到 55~58），下一行「目录层级列表」标签在 Y=68 **不在下移范围**，两行间距从 42px
  缩到 10px、文字直接叠住；同时客户区被标题栏吃掉 32px，底部「确定/取消」被压到窗沿。

### 改动范围（`IrisVision`，无库变更）

- **`Utils/UiRound.cs`**：
  - `FindDialogHeader` 返回优先级改为 **Tag > 蓝色横幅 > 高度合适的顶部面板**（原来是"高度面板优先"，
    即谁先 Add 用谁——这正是报表窗认错标题栏的原因）。注：本工程所有弹窗标题栏都是品牌蓝，
    该判据比控件 Add 顺序稳定。
  - `EnsureCloseButton` 幂等判断扩展：除了"已有 `KxCloseButton`"，横幅里**已有"关闭"语义按钮**
    （`AccessibleName` 或 `Text` = 关闭/Close，中英文都认）也直接跳过——宿主自绘标题栏
    （如 ReportForm 的 `TitleBarButton` 是窗体私有类，库层引用不到）不会再被叠第二个 ✕。
    新增私有小工具 `IsCloseLikeControl` 承载这条判据。
- **`Views/ReportForm.cs`**：菜单栏 `_titleBar.Tag = UiRound.HeaderTag`，显式登记为"弹窗自绘标题栏"，
  查找时优先命中它；筛选条上的多余关闭钮随之消失（菜单栏自带三按钮保留）。
- **`Views/DirTreeEditForm.cs`**：新增 `MakeRoomForAutoHeader()`（在 `MakeFormRound` **之前**调用）——
  客户区高度 +32、**全部**绝对定位控件 `Top += 32`（Dock 控件跳过）。控件相对间距一像素不变，
  多出的 32px 正好被标题栏占用；窗口由 624×666 变为 **624×730**，底部按钮完整落在内容区内。
  方法注释写明"以后新增控件照常往下排、无需单独补偿"与"改回 Dock 布局时必须删除本方法"。

### 验证与测试沉淀

- **实拍目检**（真实屏幕截图，非 PrintWindow）：报表窗筛选条右侧已无 ✕；配置窗两行标签间距恢复
  42px、底部按钮完整可见。
- **全量 `run-all.ps1` 通过**：回归用例 1084/1084、UI 交互 **150/150**（新增 8 条锚点）、
  两轮进程冒烟通过。
- **UiProbe 新增锚点**：报表窗 3 条（菜单栏带 `HeaderTag` / 筛选条无 `KxCloseButton` /
  标题栏无重复关闭钮）；存图目录配置窗 5 条（两行标签不重叠 / 无控件残留在标题栏区域 /
  确定取消未被挤出内容区 / 客户区已加高 / 窗口比设计值更高）。
- **`uitests.ps1` 健壮性加固**：原生探针往 stderr 写一行无害警告（如 `libpng warning: iCCP ...`）时，
  `$ErrorActionPreference="Stop"` 会把它包成终止错误、导致"用例全 PASS 却退出码 1"（本轮实跑遇到
  一次）。现改为运行探针期间临时放宽为 `Continue`、只认进程退出码，stderr 内容照常透传。

## V2.18.17（2026-12-04）下拉选择框统一观感（库 V1.6.1：字体跟随 + 行高放宽）

> **背景**：用户反馈「现在的下拉选择框处理得不好，很丑，圆角也没处理好」。实拍目检 + 像素/Region
> 探针定位后确认：**圆角本身一直是生效的**（`GetWindowRgn` 返回 COMPLEXREGION、四角点都在 Region 外；
> 之前 `PrintWindow` 截图四角纯白是打印路径不走 Region 造成的视觉假象），真正的观感问题有三处：
> ① 展开列表**字体退化成系统 9pt**（自绘列表是独立弹出窗口，取不到宿主 Font 继承链）；
> ② 行高 22px 在 10pt 雅黑下太挤；
> ③ 个别下拉**文字被截断**（SN 去向）与「只剩一个选项的方形下拉」（相机表取图方式列）纯属视觉噪音。

### 库升级与修复（`ThirdParty/kaleidoscope`）

- 子模块 `bea46ec → 30312ec`（**V1.6.0**）→ `359a43b`（**V1.6.1** 补丁提交）：`Kaleidoscope.UI` 按平台重构为
  `Kaleidoscope.UI/WinForms/` 与 `WPF/`（程序集名/命名空间不变，宿主只改 csproj 引用路径）；
  `KxPillComboBox` 补占位提示/数据绑定/项数封顶/常用 API/事件，`KxDropList` 补滚动与数据对象显示，
  新增 `KxDropDownRound`（任意 `ToolStripDropDown` 圆角外壳）。
- 工程引用改 `..\ThirdParty\kaleidoscope\Kaleidoscope.UI\WinForms\Kaleidoscope.UI.WinForms.csproj`
  （新路径首次构建需 `/t:Restore`）。
- **库 V1.6.1 修复（本轮）**：
  - `KxDropList` 新增 `Font` 属性（列表文字字体），`KxDropListPanel` 用它绘制行文本。
  - `KxPillComboBox` 三处透传宿主字体：创建列表时 / 每次展开前 / 运行时 `OnFontChanged`；
    列表字体不再退化成系统 9pt。
  - 列表行高由 `max(18, 内层行高+2)` 放宽为 `max(24, 内层行高+4)`（10pt 雅黑 22px → 24px）。

### 宿主改动（`IrisVision`）

- **`Utils/UiRound.StyleComboBoxes`（新增）**：统一把窗体内全部 `KxPillComboBox` 的列表圆角设为
  **10px**（库默认 8 偏"方"、宿主胶囊端头 14 偏"鼓"，10 是两者的折中）；由 `ApplyDialog` 调用，
  10 个圆角弹窗自动生效，幂等可重复调用。
- **`SettingsForm`**：
  - SN 去向下拉宽 190 → **232**，最长项文案「不写汇川（走 S7 中转）」→「不写汇川（S7 中转）」，
    不再出现「不写汇川（走 S7 中转...」截断（中英双语同步）。
  - **删除相机表「取图方式」列**：V1.12.18 起现场只用 FTP 推图，该列只剩一个 "Ftp" 选项，
    表格里挂个方形下拉按钮纯属噪音。配置字段 `ImageSource` 保留（默认 `Ftp`，存量 `Tcp` 原值不动）。
- **`MainForm`（≥3 台相机的标题栏概览）**：原生 `ComboBox`（白色方框 + 系统绘制箭头，裁不圆）换
  **库内自绘 `KxPillComboBox`**，高 28 与标题栏其它胶囊统一；状态圆点改为项文本前缀
  `●`（已连接）/ `○`（断连）（库不支持逐项自绘，形状区分不依赖颜色）；删除
  `CmbCamOverview_DrawItem` / `DrawMode` / `ItemHeight` 旧自绘代码；掉线优先排序、悬停明细、
  宽度自适应逻辑全部保留（宽度仍按 `KxPillComboBox.Font` 实测）。

### 验证

- 探针实测（真实屏幕截图 + Win32 Region 检查）：列表字体 = 微软雅黑 10pt、行高 24、
  四角 `TL/TR/BL/BR` 全部在 Region 外（圆角真生效，角外透出底层标题栏/窗体色）。
- 覆盖窗体：SettingsForm / S7RelayConfigForm / DirTreeEditForm / WindowPointForm +
  模拟标题栏（≥3 台相机下拉）。临时探针用完已删。

## V2.18.16（2026-12-04）标题栏改版（登录 / 设置下拉 / 系统配置）+ 正式用户系统 + 全量按钮圆角

> **背景**：本轮用户提了三件事（附界面截图与明确描述）：
> ① 「系统设置」太占地方，要**改名「系统配置」并收进下拉选择框**；原来的「选项」按钮**改名「设置」**；
> ② 主界面新增**「登录」按钮**，并做一套**正式用户系统**（参考 `E:\Project\HJVision` 的账号体系）；
> ③ **所有按钮和下拉选项框都要圆角**——之前只做了部分窗体，这次要全部做完并**实际截图目检**。

### 改动范围

- **主界面标题栏**（`MainForm.cs` / `MainForm.Designer.cs`）：
  - 常驻按钮从 `[人工补录][系统设置][选项]` 改为 `[人工补录] | [结算本件][登录][设置 ▾]`；
    `btnSettings` 删除，`btnAbout` 文本改「设置 ▾」，新增 `btnLogin`。
  - 【设置】下拉（`ShowAboutMenu` → `ShowDropdownPopup`）：系统配置（受授权/开关控制）/ 语言 / 主题 /
    数据报表 / 软件授权；下拉项全部用库内 `KxPillButton` 自绘，弹出卡片用主题 Surface 底 +
    `KxRoundPath.OuterRegion` 圆角 + 1px 描边 + 6px 内边距。
  - 【系统配置】受 `_menuSettingsEnabled`（授权巡检）控制；**【设置】入口与【软件授权】永不置灰**
    （否则未激活就进不去授权=死锁）。
  - `SettingsForm` 窗体标题同步由「系统设置 / System Settings」改为「系统配置 / System Configuration」
    （Designer 中文与 `ApplyLanguage` 双语两处），注释里指当前功能的"系统设置"一并更正。
- **正式用户系统**（新增 `Utils/UserStore.cs`）：
  - 账号表 `Config/Users.ini`（gitignore）：`[Accounts] Count=N` + 每账号 Name/Hash/Role；
    首次播种沿用 `appconfig.json` 的 `SecurityConfig.AdminUser/AdminPasswordHash`、
    `DevUser/DevPasswordHash`——**现场改过的旧密码不会因升级失效**；之后账号表为唯一事实来源。
  - 三角色收敛到 `UserRoles`：`dev`（开发者：系统配置 + 开发者模式 + 用户管理）、
    `user`（普通账号：可进系统配置）、`operator`（操作员：只能登录标识身份）。
    `UserStore.Verify` 返回 **1/2/3**，登录窗体只认这个返回码，不再各处自己比哈希。
  - 登录改为**会话保持**：默认 30 分钟空闲超时（`security.sessionTimeoutMinutes`，0=本次运行不过期），
    只存内存、重启必须重新登录。时间比较收口到 `SessionPolicy.IsExpired` 纯函数
    （含"从未登录=过期、时钟回拨不踢人"边界）。
  - `LoginStore`：按账号分文件的 DPAPI 记住密码（`remembered_{账号}.dat`）、上次账号/历史/上次登录时间
    （`login.json`，均在 `%LOCALAPPDATA%\IrisVision\`）；登录任一账号会清掉**另一角色**的记住文件，
    防跨角色免密残留。
  - 主界面【登录】：未登录点击直接弹 `LoginForm`；已登录显示账号名（>6 字符截断加 …），
    点击弹小菜单（切换账号 / 用户管理〔仅开发者〕 / 退出登录）。
  - 新增 `Views/UserManagerForm.cs`（开发者模式账号区双击进入）：账号表格 + 新增/重置/删除；
    **admin/dev/Operator 三个内置账号禁删**，当前账号禁删；自定义账号一律 user 角色。
  - `DeveloperModeForm` 账号区改读 `UserStore`：改密走 `UserStore.SetPassword` +
    `LoginStore.ClearPassword`，不再直接改 `SecurityConfig` 哈希。
- **全量按钮圆角（V2.18.16 口径）**：
  - **所有原生 `Button`（设计器 + 代码式创建）一律替换为库内 `KxPillButton`**，
    不再用 `KxPillApplier` 套 Region（V1.3.0 起 `ShouldProcess` 恒 false；
    Region 裁原生控件只能切出"直线+一小段弧"的假圆角，实拍是鼓包）。
  - 11 个 `Views/*.Designer.cs` + `ReportForm`（3 个）+ `UserManagerForm`（4 个）+
    `WindowPointForm` 格子按钮（三态高亮）/编辑弹窗按钮全部换完；
    全局 `new Button` 仅剩 `WindowPointForm` 的数组声明（元素实际是 `KxPillButton`）。
  - 配色语义靠设计器保留的 `BackColor` 当标记：品牌蓝 (52,152,219)→主按钮
    `Accent=PrimaryBlue`+白字；危险红（R>150 且 R−G/R−B>40）→红底白字；
    其余→次按钮 `Accent=SecondaryButtonBackground`+TextPrimary+1px 描边。
    形状按 Auto 档分：高≤44 且长宽比≤2.2→胶囊，否则圆角矩形（半径 8）。
  - `KxPillButton` 库升级 **V1.4.0**：新增 `UseBackColorAsAccent`（常态底色取宿主 `BackColor`，
    供 WindowPointForm 三态高亮复用）、禁用态保留宿主底色/字色、多行文字 `WordBreak`。
  - `OkNgBadge`（相机窗右下角 OK/NG 徽标）由自绘直角矩形改**自绘圆角**（半径 6、白底+彩边+彩字；
    只画圆角路径、不设 Region，四角露父容器深灰底）。
- **测试与工具**：
  - `TestRunner.cs` 新增 ㉗ 组 **127 条**用例（角色归一 / 账号名合法性 / 历史纯函数 / 会话时效 /
    播种 / 校验 / 改密 / 增删 / 旧配置种子 / 坏行容错 / Count 钳制），总用例 **957 → 1084**。
  - `UserStore` 新增路径版 `DeleteUserIn`（临时文件隔离直测）；会话超时抽 `SessionPolicy` 纯函数。
  - `DocShot` 修两处：非空校验阈值放宽（空白窗体约 7 色，真图 ≥25 色；消除偶发误报）；
    跑完 `Environment.Exit` 收尾（设备监控线程导致进程不退）。
  - `docs/images/` 12 张培训配图全部重拍（标题栏 / 登录页 / 圆角按钮均为新版）。

### 为什么这么改

- **账号表独立成文件**：改密码/加账号不用碰 `appconfig.json`，也不会被"恢复默认配置"冲掉；
  升级覆盖程序文件时账号不丢（`Config` 目录已被 gitignore）。
- **登录一次、会话保持**：现场一人一天要进几十次配置，每次输密码会逼操作员把密码写在显示器上，
  反而降低安全性；30 分钟空闲超时 +【退出登录】在安全与效率之间取平衡。
- **按钮必须用库内自绘控件**：原生 Button 的圆角/边框/焦点框都是系统绘制，Region 只能"切角"，
  切出来是假圆角；自绘控件才能画出抗锯齿、描边完整的真圆角。
- **配色靠 `BackColor` 标记而不是逐个手写**：几十个按钮手写配色必错漏；
  保留设计器原有 `BackColor` 作语义标记，`UiRound.StyleButtons` 统一映射三档，
  新增窗体自动继承同一口径。

### 优化点 / 效果

- 标题栏常驻按钮从 4 个压到 3 个（结算 / 登录 / 设置），系统配置、语言、主题、报表、授权
  收进一个下拉，界面更干净。
- 现场旧密码（`appconfig.json` 里改过的 admin/dev）升级后照常可登录；
  新增账号 / 删账号 / 重置密码全在用户管理里完成。
- **真实截图目检**：DocShot 12 张 + 登录 / 补录 / 开发者 / 报表 / 用户管理 / S7 配置 / 授权
  逐张确认，蓝/红/灰三档按钮、输入框、下拉框、窗口徽标全部圆角正常。
- 回归全绿：**1084 条用例** + 136 条 UI 交互 + 两轮进程冒烟。

### 遗留与后续

- `NumericUpDown`（端口 / 保留天数 / S7 偏移）仍是直角（系统自绘边框，需整套自绘数字框，本轮未做）。
- `KxPillInput` 的 Placeholder 在部分场景不显示（库内 TextBox 的 Paint 时机问题）。

## V2.18.15（2026-12-04）圆角口径定稿（Region 与绘制完全一致）+ 关闭钮贴最右 + 下拉框全面圆角 + 徽标真胶囊

> **背景**：用户在**真实运行的软件**里逐页目检后提了 4 个问题（均有实拍图）：
> ① **弹窗的整个关闭按钮要放在最右边**（之前右侧留了 16px 空隙）；
> ② **关闭按钮左侧有一条白色竖线**；
> ③ **下拉选项框（产品型号等）左侧有残缺**，且所有下拉框要统一圆角；
> ④ **胶囊端头有锯齿、不圆润**，要求"丝滑"。
>
> **本次改动**：把圆角口径从"反复试"收敛成**一条铁律**——
> **Region 与绘制路径必须完全一致（同尺寸、同半径、同圆心）**，
> 描边则画在**内缩 1px 的路径**上（保证描边完整不被 1-bit 硬裁）；
> 并把"纯色控件用 Region 裁出的假圆角"改为**库内自绘控件真圆角**。
>
> **初版（本条目上半部分）曾用"Region 外扩 1px / 内缩 3px"等口径**，
> 经真实软件逐页目检发现仍会残缺（顶部一条淡线、端头只剩上半圆），
> 最终由**离屏渲染四组对照**定案为下述"完全一致 + 描边内缩"口径。

### 改动范围（最终定稿）

- **库 `Kaleidoscope.UI.WinForms`（V1.3.0）**：
  - **`KxRoundPath` 口径定稿**（离屏渲染四组对照定案）：
    `OuterRegion`（裁剪区）与 `InnerPath`（绘制路径）**完全一致**；
    新增 `StrokePath`（描边路径 = 内缩 1px）供各控件画描边；
    `RoundRect` 的胶囊分支判定从 `d >= height` 改为"半径 == 短边一半"
    （旧判定在 Region 与绘制尺寸差 1~2px 时会让两者走**不同分支** → 端头错位）。
  - **新增 `KxPillLabel.cs`**：自绘圆角/胶囊色块标签（继承 Label）。
    **为什么必须自绘**：原生 Label 的底色是**系统按矩形画的**，Region 只是把四角
    "切掉"→ 切出来是"直线 + 一小段圆弧"，视觉上是**鼓包**而非圆角（用户实拍：
    OK/NG 徽标端头像被挤过的胶囊）。
  - **`KxPillApplier` 不再裁原生控件**（裁出来是假圆角）→ 宿主改用库内自绘控件。
  - **`KxPillComboBox` 改为「外壳 Panel + 内嵌隐藏 ComboBox」**：外壳自绘圆角底/描边/
    文字/箭头；内嵌原生 ComboBox 缩到 1×1 藏在 (-10,-10)，**只承担数据与事件**
    （Items/SelectedIndex/SelectedItem/SelectedIndexChanged/DropDownWidth 等全部转发）。
    **为什么必须换外壳**：原生 ComboBox 的编辑区/箭头/焦点框全是系统绘制，
    Region 裁不动、UserPaint 也盖不住（实测：系统 WM_PAINT 会覆盖自绘、
    焦点框画在非客户区、控件高度被系统钳制）。
  - **新增 `KxDropList.cs`**：自绘圆角下拉列表（ToolStripDropDown + 全自绘行）。
    **沉淀来源**：HJVision `SubClass/DropDownRound.cs` 的配方通用化。
    **为什么不用系统弹出列表**：它自带直角边框且**绘制时重设自己的 Region**
    （四组方案实测全失败：立刻套/延迟套/摘边框/子类化 WM_PAINT——后者 WM_PAINT 根本不触发）。
  - **`KxPillInputConverter` 套壳修正**：内层 TextBox 左右各内缩"半径+2"，
    不再盖住外壳的端头圆角（实拍：输入框左侧缺一段弧）。
  - **`KxCloseButton`**：抗锯齿光栅化矩形边界的半透明混合 → 关闭钮左侧 1px 白线；
    改用 `SmoothingMode.None` 铺底（矩形本不需要抗锯齿），画完再切回 AA 画 ✕。
- **`IrisVision/Utils/UiRound.cs`**：关闭钮**贴最右**（`bar.Width - 40`），
  顶部右角的圆角由标题栏 Panel 的 `KxTopCornerRegion` **统一裁**
  （关闭钮自己不要裁——1-bit 硬裁会把抗锯齿弧线切成锯齿噪点）。
- **`IrisVision/Views/MainForm.Designer.cs`**：`lblOk`/`lblNg`/`lblTotal` → `KxPillLabel`；
  `btnManualSerial`/`btnSettlePiece`/`btnSettings`/`btnAbout` → `KxPillButton`。
- **`IrisVision/Views/MainForm.cs`**：**标题栏排布的宽度口径修正**——
  旧代码按 `c is Button` / `c is ComboBox` 判断宽度，而库内自绘控件换了基类
  （`KxPillComboBox` 已是 Panel 外壳）→ 宽度漏算 → **后续控件全叠上来**
  （实拍：型号下拉框被"序列号:"标签盖住，看起来像"下拉框消失"）。
  改为**统一按控件自身 Width 算**（AutoSize 的普通 Label 才用 PreferredWidth）。
- **`.opencode/skills/irisvision-test/scripts/TestRunner.cs`**：更新 4 组过期断言
  （Region 口径变化、"原生控件不裁"新口径），新增"Region 与绘制逐像素一致"断言。
- **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`**：下拉框断言改用
  `KxPillComboBox` 类型（该控件已不再继承 `ComboBox`）。

### 为什么这么改

- **Region 是 1-bit 硬裁剪**：它与绘制边界差 1px 就会把抗锯齿描边切成锯齿；
  差 2px 就会让胶囊端头错位（"只剩上半圆"）。离屏渲染四组对照（半径差1/半圆分支/
  完全一致/尺寸内缩）实测：**只有完全一致**的那组端头是完整半圆、无锯齿、无残缺。
- **描边不能画在路径中线上**：1px Pen 会有一半落在 Region 外 → 被切。
  故描边改画在**内缩 1px 的路径**上（`StrokePath`），整条描边都在区内。
  （曾试过"外路径 - 内路径"的环带，但 `AddPath + Alternate` 的掏空**依赖路径绕向**，
  胶囊路径与圆角矩形路径绕向不同 → 环带可能整个为空、描边完全不可见。）
- **纯色控件的圆角必须自绘**：Region 只能"切"，不能"画"。

### 优化点 / 效果

- **真实启动软件 + 逐页目检全部通过**（11 个弹窗 + 主界面，真实屏幕截图）：
  关闭钮贴最右且无白线、胶囊端头圆润无锯齿、徽标是真胶囊（不再是鼓包）、
  下拉框本体与弹出列表都是圆角、输入框端头完整、勾选框保持方框。
- **回归全绿**：**1010 条用例** + 136 条 UI 交互 + 两轮进程冒烟，零失败。

### 遗留与后续

- `NumericUpDown`（端口/保留天数）仍是直角（边框系统绘制，需自绘整套数字框）。
- `KxPillInput` 的 Placeholder 在部分场景不显示（TextBox 的 Paint 时机问题）。
- 主界面其余按钮仍是原生 Button（直角矩形，非圆角）——如需统一圆角，
  按同样方式换成 `KxPillButton` 即可（74 个按钮，改动机械但需逐个核对配色）。

## V2.18.15-初版（2026-12-04）关闭按钮贴最右 + 下拉框全面圆角（外壳化改造）+ 关闭钮白色竖线修复

> **背景**：V2.18.14 之后用户提了三个问题（均有实拍图）：
> ① **弹窗的整个关闭按钮要放在最右边**（之前右侧留了 16px 空隙）；
> ② **关闭按钮左侧有一条白色竖线**；
> ③ **产品型号等下拉选项框左侧有残缺**，且"其他下拉框也要统一圆角"。
>
> **本次改动**：① 关闭钮贴到最右（靠"标题栏 Region 统一裁圆角"解决，不再留空隙）；
> ② 关闭钮左侧白线修复（抗锯齿光栅化矩形边界的半透明混合）；
> ③ **下拉框改"外壳自绘"**（Panel 外壳 + 内嵌隐藏原生 ComboBox），
>    并新增**自绘圆角下拉列表**（KxDropList）——系统弹出列表的圆角在 Win32 层面**不可控**，
>    四组方案实测全部失败（详见库内 KxDropList 类注释）。

### 改动范围

- **库 `Kaleidoscope.UI.WinForms`（V1.3.0）**：
  - **新增 `KxDropList.cs`**：自绘圆角下拉列表（ToolStripDropDown + 自绘 Panel + 全自绘行）。
    **沉淀来源**：HJVision `SubClass/DropDownRound.cs` 的配方（ToolStripDropDown + 圆角 Region
    + 面板内缩 1px 描边）通用化，圆角路径统一走 `KxRoundPath`。
  - **`KxPillComboBox.cs` 改为「外壳 Panel + 内嵌隐藏 ComboBox」**：
    外壳自绘圆角底 + 描边 + 文字 + 箭头；内嵌原生 ComboBox 只承担**数据与事件**
    （Items / SelectedIndex / SelectedItem / SelectedIndexChanged / DropDownWidth 等全部转发）。
    **原因**：原生 ComboBox 的编辑区、下拉箭头、焦点框**全是系统绘制**的，
    Region 裁不动、UserPaint 也盖不住（实测四条硬伤，见库内类注释）。
  - **`KxRoundPath.cs` 定稿"Region 外扩 + 绘制内缩"口径**：
    `OuterRegion`（裁剪区，外扩 1px）与 `InnerPath`（绘制路径，内缩 3px）**同源**，
    保证 1px 描边完整落在裁剪区内侧 → 圆弧平滑、无断口、无深色块。
    新增 `StandardInset=3` / `StandardOutset=1` 两个口径常量。
  - **新增"全胶囊分支"**：`RoundRect` 在 `d >= height` 时改用**左右两个 180° 半圆弧**
    （HJVision 坑 53 的通用修法：四段 90° 弧在 d==高 时轮廓自重叠，FillPath 退化成实心矩形）。
  - **`KxCloseButton.cs`**：① 抗锯齿光栅化矩形边界的半透明混合 → 关闭钮左侧 1px 白线
    （根因：GDI+ 在 SmoothingMode=AntiAlias 下 FillRectangle 会混合边界像素），
    改用 `SmoothingMode.None` 铺底、画完再切回 AA 画 ✕；
    ② `TopRightCornerRadius` 属性（顶部右角自绘圆角，宿主**不要**设——
    实测那样会让抗锯齿弧线被 1-bit 硬裁出锯齿噪点，正确做法是由标题栏 Panel 统一裁）。
  - **`KxPillDisplay` / `KxPillInput` / `KxPillPanel` / `KxPillButton` / `KxPillShell`**：
    统一改用 `KxRoundPath.InnerPath` + `OuterRegion` 同一口径。
- **`IrisVision/Utils/UiRound.cs`**：关闭钮改为**贴最右**（`bar.Width - 40`），
  顶部右角的圆角由标题栏 Panel 的 `KxTopCornerRegion` 统一裁（关闭钮自己不裁）。
- **`.opencode/skills/irisvision-test/scripts/TestRunner.cs`**：新增 3 条断言
  （Region 与绘制路径**逐像素一致**、Region 尺寸口径、关闭钮不自裁），
  修正 2 条过期断言（Region 内缩口径变化）。
- **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`**：下拉框断言改用
  `KxPillComboBox` 类型（该控件已不再继承 `ComboBox`）。

### 为什么这么改

- **关闭钮贴最右 vs 圆角冲突**：关闭钮贴到最右会伸进窗体圆角裁掉的角里 → 露出窗体底色。
  解法不是"留空隙"，而是让**标题栏 Panel 自己套"顶部两角圆"的 Region**，
  它会把连同关闭钮超出圆角的部分一起裁掉 → 关闭钮真正贴最右、且无色块。
- **关闭钮白线**：`FillRectangle` 在抗锯齿模式下会混合边界像素 → 左边缘 1px 半透明。
  矩形本不需要抗锯齿，铺底用 `SmoothingMode.None` 即可（实测像素从 RGB(143,197,235) 变回纯品牌蓝）。
- **下拉框残缺**：ComboBox 的系统绘制会**覆盖**自绘（像素图：rel=0/1 白、rel=2 才有我们的描边），
  且系统焦点框画在非客户区（摘边框还要 `SWP_FRAMECHANGED` 刷新才消失）。
  与其继续与系统绘制搏斗，不如**换外壳模式**（与 `KxPillInput` 同一套路，已验证成熟）。
- **下拉列表圆角**：系统弹出列表是独立系统窗口，四组方案实测全部失败
  （立刻套→被抹 / 延迟套→被抹 / 摘边框→被抹 / 子类化 WM_PAINT→**根本不触发**），
  只有自绘列表能拿到干净圆角。

### 优化点 / 效果

- **11 个弹窗 + 主界面逐页实拍目检全部通过**（真实屏幕截图，TOPMOST 置顶 + CopyFromScreen）：
  关闭钮贴最右 + 白色 ✕ + 悬停整块变红 + 无白线 + 右上角圆角干净；
  所有下拉框（型号/SN 传往/CPU/结果发送/相机/扫码枪/占位符）均为圆角胶囊、描边连续；
  下拉列表为自绘圆角、选中项蓝色高亮、文字灰度渲染清晰。
- **回归全绿**：**1007 条用例**（新增 3 条）+ 136 条 UI 交互 + 两轮进程冒烟，零失败。
- **沉淀**：圆角控件族新增 `KxDropList`（可独立复用于其它 WinForms 项目的圆角下拉列表）。

### 遗留与后续

- `NumericUpDown`（端口/保留天数）仍是直角（边框系统绘制，需自绘整套数字框）。
- `KxPillInput` 的 Placeholder 在部分场景不显示（TextBox 的 Paint 时机问题）。
- `KxPillComboBox` 的内层原生 ComboBox 为隐藏态，**宿主若需读 `InnerComboBox` 的原生属性**
  （如 `SelectedText` 之外的少数成员）需走 `InnerComboBox` 属性。

## V2.18.14（2026-12-04）弹窗右上角关闭按钮（悬停变红）+ 圆角形状自动分档（修勾选框缺角/点位格子成椭圆）

> **背景**：V2.18.13 圆角化之后，现场实拍验收发现四个问题：
> ① **弹窗右上角没有关闭按钮**（无边框弹窗去掉系统标题栏后就没法关了）；
> ② **勾选框被裁成胶囊**——方形的勾选方框被 Region 裁掉四角，左上右下各缺一块；
> ③ **窗口点位格子被裁成椭圆**——92×72 的格子卡片硬裁胶囊，短边两端各切一个大弧；
> ④ **补标题栏后顶部内容被盖住**（WindowPointForm 的说明文字被横幅压掉一半）。
>
> **本次改动**：① 全部弹窗右上角加自绘关闭钮（✕ 两条对角线自绘，**悬停整块变红**）；
> ② 勾选框/单选钮**一律不裁**；③ 圆角形状改**自动分档**（按宽高比 + 高度上限，
> 宽扁条与大块卡片走圆角矩形、只有细长控件走胶囊）；④ 补标题栏时把顶部绝对定位
> 内容整体下移一个标题栏高度。

### 改动范围

- **新增 `ThirdParty/kaleidoscope/Kaleidoscope.UI.WinForms/KxCloseButton.cs`**：
  自绘关闭按钮。**继承 Label 而非 Button/Control**（三次实拍踩坑后的结论）：
  Button 有系统焦点框/边框（自绘横幅上露灰边、焦点框画成白方块）；
  Control 的自绘 OnPaint 在部分 Dock 场景下不被稳定调用。
  ✕ 用**两条对角线自绘**而非 "✕" 字符——U+2715 在部分微软雅黑版本里**没有字形**
  （实拍：右上角只剩一个白方块）。常态底色由 `NormalBackColor` 传入横幅实际色，
  避免"右上角一块颜色略深的方块"。
- **新增 `ThirdParty/kaleidoscope/Kaleidoscope.UI.WinForms/KxTopCornerRegion.cs`**：
  给标题栏套"**顶部两角圆**"的 Region（底边直角）。原因：窗体 Region 圆角会把右上角
  一起裁掉，而标题栏是**子控件**（独立 HWND），画到被裁的角上会露出窗体底色。
- **库 `KxPillApplier`**：① `ShouldProcess` 去掉 CheckBox/RadioButton（方形控件裁不得）；
  ② 排除所有库内自绘件（含 `KxCloseButton`，否则它被裁成胶囊 → 右上角白方块）；
  ③ 新增 `KxPillShape.Auto` 档 + `AutoShapeRatio`(2.2) / `AutoMaxPillHeight`(44)：
  **只有"高度 ≤44px 且长宽比 ≤2.2"的控件走胶囊，其余走圆角矩形**。
- **库 `KxPillShape` 枚举**：新增 `Auto` 档。
- **`IrisVision/Utils/UiRound.cs`**：① 新增 `FindDialogHeader`（横幅识别，**靠 Tag 标记
  不靠底色**——`ApplyTheme` 会把 Panel 刷成 Surface 色，底色判据会失效）；
  ② 新增 `EnsureCloseButton`（给已有横幅的弹窗补关闭钮）；③ 补标题栏时调用
  `KxTopCornerRegion` 并 `ShiftTopContentDown`（顶部绝对定位内容下移）；
  ④ `ApplyDialog` 改用 `Auto` 档；⑤ 关闭钮用 **Dock=None + 绝对定位**（距右 16px
  > 圆角半径 14，避开圆角区；Dock 布局忽略 Margin）。
- **`IrisVision/Utils/AppTheme.cs`**：品牌蓝横幅改用 **Tag 标记**识别（原判据是"当前底色
  是不是品牌蓝"，换肤过程中底色已被改过 → 横幅被刷成浅色，品牌蓝丢失）；
  新增"库内圆角控件族自绘外观一律不碰"的跳过规则。
- **`.opencode/skills/irisvision-test/scripts/TestRunner.cs`**：㉖ 组扩充 **23 条**断言
  （形状自动分档 / CheckBox 不裁 / 关闭钮存在·悬停变红·不被裁）。

### 为什么这么改

- **勾选框是方形，不能裁成胶囊**：Region 裁剪是按"控件尺寸"算圆弧，
  方形勾选框（13×13 的方框）被裁后四角全缺。
- **胶囊的视觉本质是"细长控件"**：92×72 的格子卡片虽然长宽比只有 1.28，
  但它是**大块**不是细长条，硬裁胶囊就是椭圆。所以判据要**两条**：
  高度上限（≤44px）+ 长宽比（≤2.2）。
- **关闭钮必须自己铺底色**：自绘控件若不在 OnPaint 里铺底，WinForms 会用 BackColor
  兜底，而 BackColor 可能被换肤刷成白色 → "白方块浮在蓝横幅上"。
- **关闭钮要绝对定位**：Dock=Right 会把它贴到最右、正好落在窗体圆角裁掉的区域里；
  Dock 布局还忽略 Margin。绝对定位才能精确避开圆角。

### 优化点 / 效果

- **9 个弹窗实拍验收全部达标**：标题栏完整（品牌蓝不被换肤洗掉）+ 右上角白色 ✕ +
  悬停整块变红 + 勾选框方框正常 + 输入框胶囊 + 点位格子圆角矩形卡片。
- **回归全绿**：**1006 条用例**（新增 23 条）+ 136 条 UI 交互 + 两轮进程冒烟，零失败。

### 遗留与后续

- `NumericUpDown`（端口/保留天数）仍是直角（边框系统绘制，WinForms 无"只留内容层"的办法）。
- `KxPillInput` 的 Placeholder 在部分场景不显示（TextBox 的 Paint 时机问题），待后续修。

## V2.18.13（2026-12-04）界面圆角/胶囊化 + 库按需分层（体积治理）

> **背景**：① 用户反馈界面"太锐利不好看"——标题栏的按钮/输入框/计数徽标全是直角矩形，
> 现场观感不现代；② 复核发布包体积时发现**约 3MB 是纯死重量**——`GxIAPINET.dll`(2.9MB)、
> `Mv3dLpNet`、`MvCameraControl`、`NModbus.Serial` 全被打进发布包，而本工程
> **一个厂商相机、一个 Modbus RTU 设备都没用**；它们是被"整个 Kaleidoscope.dll 被引用"连带拖进来的。
>
> **本次改动**：① 界面全面圆角化（按钮/输入框/下拉/计数徽标 → 胶囊，弹窗 → 圆角）；
> ② 库按需拆成五层，宿主只引用真正用到的那几层，用不到的一律不进发布包；
> ③ 圆角控件族沉淀进 `Kaleidoscope.UI.WinForms`（WinForms 侧），供其它 WinForms 项目直接复用。

### 改动范围

- **新增 `ThirdParty/kaleidoscope/Kaleidoscope.UI.WinForms`（V1.1.0）圆角控件族**：
  - `KxRoundPath`——圆角/胶囊路径构建唯一事实源（胶囊半径恒 = 短边一半；
    圆角半径钳到短边/2，超过就是椭圆不是圆角）；
  - `KxPillButton` / `KxPillPanel` / `KxPillDisplay` / `KxPillComboBox`——自绘胶囊控件族
    （按钮 / 色块徽标 / 只读展示框 / 下拉框）；
  - `KxPillInput`——自绘胶囊输入框（外壳自绘 + 内嵌原生 TextBox）；
  - `KxPillApplier`——批量圆角应用器（纯色控件裁 Region；系统边框控件跳过）；
  - `KxPillInputConverter`——运行时给原生 TextBox **套壳**（保持原控件在树上，
    事件/数据绑定/焦点/密码/Tab 顺序全部不变）；
  - `KxRoundForm`——圆角弹窗基类（无边框 + Region 圆角 + 自绘标题栏 + 三系统钮）；
  - `KxThemeTokens` 增补胶囊控件族语义键（按钮三态 / 输入框描边 / 只读底）。
- **新增 `IrisVision/Utils/UiRound.cs`**：本工程圆角口径统一入口
  （`ApplyTitleBar` / `ApplyDialog` / `MakeFormRound` / `EnsureRoundDialogHeader`），
  宿主代码不直接调库，杜绝"各窗体各写一套"。
- **`IrisVision/Views/MainForm.Designer.cs`**：`lblSerial` 由 Label 换成库内 `KxPillDisplay`
  （Label 的 FixedSingle 系统边框裁不圆）；`cmbModel` 换成库内 `KxPillComboBox`
  （ComboBox 的系统箭头裁不圆）。
- **五个弹窗的 ComboBox 换 `KxPillComboBox`**（字段名不变，业务代码零改动）：
  `DeveloperModeForm` / `DirTreeEditForm` / `S7RelayConfigForm` / `SettingsForm` / `WindowPointForm`。
- **十一个弹窗圆角化**：`LoginForm` / `SerialInputForm` / `ScannerFailForm` / `ModelIndexEditForm` /
  `ActivationForm` / `S7RelayConfigForm` / `DirTreeEditForm` / `SettingsForm` / `WindowPointForm` /
  `DeveloperModeForm` / `ReportForm`（构造末尾统一调 `UiRound.MakeFormRound(this)`）。
- **库按需分层（拆库，源码只有一份）**——新增四个工程，全部用
  `<Compile Include="..\Kaleidoscope\...">` **链接**主库目录的同一份 .cs（不是复制）：
  - `Kaleidoscope.Core`（Utils + Threading + Models，70KB）；
  - `Kaleidoscope.Stores`（SQLite 写入底座，15KB）；
  - `Kaleidoscope.Security`（ECDsa 授权，28KB）；
  - `Kaleidoscope.Hsl`（HSL 商业授权注册，8KB）；
  - `Kaleidoscope.Comms`（通讯层，343KB）/ `Kaleidoscope.Cameras`（厂商相机 SDK，38KB）
    —— **IrisVision 不引用**。
  - 原 `Kaleidoscope.csproj` **保留**（老宿主引用它不受影响；两边编译同一份源文件，不会漂移）。
- **`IrisVision/IrisVision.csproj`**：库引用从整个 `Kaleidoscope.dll` 改为按需引
  `Core + Stores + Security + Hsl` 四层；新增 `Kaleidoscope.UI.WinForms` 的 ProjectReference。
- **`IrisVision/build-obfuscated.ps1`**：补齐/打包四层库产物 + `Kaleidoscope.UI.WinForms.dll`；
  包内清单同步更新（不再含厂商相机 SDK 与 Modbus RTU）。
- **`IrisVision/tools/Check-ObfuscatedIl.ps1`**：区分"依赖缺失"（`FileNotFoundException`，
  是拷贝漏了 dll 的**环境问题**，不计入 BAD_METHODS）与"IL 损坏"
  （`InvalidProgramException`，真·事故，必须阻塞发布）——修掉误报阻塞发布的问题。
- **`.opencode/skills/irisvision-test/scripts/`**：`tests.ps1` / `uitests.ps1` 的引用列表
  随拆库更新；`TestRunner.cs` 新增 ㉖ 组（圆角路径 / 应用器 / 输入框套壳 三块）。

### 为什么这么改

- **圆角不是审美偏好，是"信息层级"**：直角矩形让人把每个控件都当成"独立方块"，
  胶囊形把同类的按钮/徽标归成一组，界面读起来更轻。现场用户明确反馈"太锐利不好看"。
- **输入框必须自绘，不能靠 Region 裁**：PoC 实测（2026-12-03）证明
  TextBox 的 FixedSingle 边框、ComboBox 的下拉箭头都是**系统绘制**的，
  Region 只裁控件自身的绘制区域，**裁不动它们**——裁完会留下半截直角的残线，
  比不裁更难看。所以这两类必须换自绘控件。
- **弹窗必须无边框 + 自绘标题栏**：PoC 实测证明给 FixedDialog 弹窗套 Region
  会把**系统标题栏一起裁掉**（标题栏整条消失）。要圆角只能 FormBorderStyle=None
  + 自绘标题栏；无标题栏的弹窗用 `EnsureRoundDialogHeader` 自动补一条。
- **补标题栏必须"无损增高"**：去掉系统边框后窗体高度会缩一个标题栏的高度，
  再插入 32px 标题栏会把客户区压矮，AutoScroll 容器内容溢出，
  圆角 Region 一裁就"内容被切掉一块"（SettingsForm 实拍坐实）。
  故 `EnsureRoundDialogHeader` 先把窗体高度补回去，保证客户区尺寸与改造前一致。
- **大容器不能裁圆角**：`ApplyDialog` 误裁了 `pnlScroll`（铺满弹窗的 Panel），
  裁成胶囊后整窗被一个巨大圆弧切开、内容被切——**布局容器一律不裁**，
  这是 `KxPillApplier.ShouldProcess` 的硬规则。
- **套壳而不是换控件**：换控件会让宿主代码里 `txtUser.TextChanged += ...` 这类
  引用全部脱钩（C# 不允许"读取事件再转发"，CS0079），TextBox 的 DataBindings
  也会失效（用户输入静默丢配置）。套壳方案让**原控件原地保留**，只去掉它的系统边框
  并在下面垫一层自绘外壳——外观圆角了，行为一点没变（已用 10 条断言锁死）。
- **拆库是"用不到就不打包"的正解**：单 dll 内无论怎么裁剪，宿主都得整个引用，
  第三方 dll 也会被连带复制。拆成独立工程后，宿主只引自己用得到的层，
  用不到的第三方 dll **一个字节都不进发布包**。

### 优化点 / 效果

- **发布包 13.5MB → 10.36MB（省约 3.1MB）**：`GxIAPINET`(2.9MB) / `Mv3dLpNet` /
  `MvCameraControl` / `NModbus.Serial` 不再进包（实测确认）。
  仍保留 `HslCommunication.dll`(4.8MB)——它是 S7-300/MES 中转的业务必需（HSL 商业库）。
- **圆角控件族可跨项目复用**：其它 WinForms 项目引 `Kaleidoscope.UI.WinForms` 即可用同一套
  胶囊按钮/输入框/圆角弹窗，视觉口径与 WPF 侧 `KxCapsuleBorder` 对齐。
- **回归全绿**：**983 条用例**（新增 20 条圆角断言）+ 136 条 UI 交互 + 两轮进程冒烟，
  零失败；混淆发布链实测跑通（`ILCHECK-OK BAD_METHODS=0` + 冒烟 + 打包 zip）。

### 遗留与后续

- `NumericUpDown`（端口/保留天数等）仍是直角——其边框同样是系统绘制，
  WinForms 没有"只留内容层"的办法，要彻底圆角需自绘整套数字框（库侧后续可补）。
- `HslCommunication.dll` 4.8MB 是业务必需；如需再瘦身，只能做"按需加载/延迟加载"
  （现场无 S7 中转的机器可不解压），属深度优化，未在本版实施。
- 库内 `Kaleidoscope.Comms` / `Kaleidoscope.Cameras` 两个新工程目前**无宿主消费**
  （IrisVision 不需要）；待其它宿主迁移时验证，等同"有了真实宿主再扩面"的下沉纪律。

## V2.18.12（2026-12-03）【结算本件】改为标题栏常驻按钮，取消全部弹窗（现场高频测试操作）

> **背景**：现场测试经常不会拍完所有点位——只测几个点位就要把结果传给 MES，所以【结算本件】
> 是高频操作。原入口藏在【选项】下拉第 4 项，点一次要"展开菜单→点项→确认框→结果框"四次交互，
> 高频率使用很烦，也容易误点到旁边的菜单项。
>
> **本次改动**：把按钮移到标题栏常驻（【系统设置】左侧），点击**立即结算、零弹窗**，
> 结果（哪件 SN、已收/应检几个点位、OK/NG）显示在左下状态栏并写日志；【选项】菜单相应缩为四项。

### 改动范围

- **`Views/MainForm.Designer.cs`**：新增 `btnSettlePiece`（"结算本件"，88×30 蓝底白字，与
  系统设置/选项同款，设计器位于两者左侧）；设计器头部 ASCII 布局图同步更新，
  `btnSettings/btnAbout` 的设计坐标依次后移避免重叠。
- **`Views/MainForm.cs`**：
  - `InitTitleBarRuntime` 挂 `btnSettlePiece.Click → SettleCurrentPiece`；
  - `RelayoutTitleBar` 排布序列插入按钮（分隔线 → 结算本件 → 系统设置 → 选项），
    隐藏/可见逻辑不变（该按钮恒显示，与 S7 是否启用无关，未启用时点它只在状态栏提示）；
  - `ApplyLanguage` 补按钮中英文本（"结算本件"/"Settle piece"）与悬停提示
    （写明"点击即生效，无确认"）；
  - `ShowAboutMenu` 删除原【结算本件】项，菜单现为 **English / 深色 / 数据报表 / 软件授权** 四项；
  - 原 `ForceSettleS7Piece`（确认框 + 结果框）重写为 `SettleCurrentPiece`：**不弹任何对话框**，
    成功/无数据/S7 未启用/异常全部经新增 `ShowStatusMessage` 写左下状态栏
    （绿=已结算、红=未启用或异常、常规色=没有可结算的数据）并写日志。
- **`Services/S7RelayService.cs`**：新增 `PieceSettleInfo`（SN / 已收点位 / 应检点位 / 判定）与
  重载 `ForceSettleCurrentPiece(string reason, out PieceSettleInfo info)`；原 `bool` 签名保留并转发，
  结算语义、日志、队列行为完全不变。
- **`.opencode/skills/irisvision-test/scripts/TestRunner.cs`**：㉓ 组新增 6 条断言——
  摘要非空、SN 正确、已收=1、应检=3、判定=OK(1)、重复结算返回 false 且无摘要。
  当前 **963 条回归 + 136 条 UI 交互 + 两轮冒烟**全绿。

### 为什么这么改

- **高频入口必须一步可达**：测试"测几个点位就传 MES"是日常动作，藏在二级菜单里每次多两步、
  还容易点错到相邻菜单项（软件授权/数据报表）。
- **弹窗是高频操作的负担**：原来每次结算都要在确认框里点"是"、看完"成功"再点"确定"，
  连续测试多件产品时非常烦；现场操作员明确反馈要精简。
- **不弹窗也必须让人知道发了什么**：结算不可逆（发出去的结论 MES 取走后无法修正），
  所以状态栏摘要给全"SN + 已收/应检点位 + 判定"，信息比原来只有一个"成功"的结果框更完整，
  同时日志仍记录缺点位清单与触发原因，排查不受影响。

### 优化点

- 点击到结算 **0 次弹窗、0 次二次确认**，连续测试节奏不再被打断。
- 状态栏摘要与日志同源（`PieceSettleInfo` 由 S7 服务在结算锁内生成），不会出现"界面说成功、
  实际没入队"的两套口径。
- 菜单从五项缩到四项，选项下拉更短；按钮与系统设置/选项同色同尺寸，标题栏视觉统一。
- 6 条新用例把"摘要字段"和"重复结算无摘要"钉死，后续改结算链路不会悄悄破坏状态栏提示。

## V2.18.11（2026-12-02）S7 中转：新件开始自动清零 DB1 上的上一件旧结论（健壮性改进）

> **背景（先澄清一件事）**：现场反馈"连续两次测试，DB1 里的条码和判定完全一样，怀疑程序没更新"。
> 查日志坐实：**两次扫码的 SN 本身就是同一个**（`0789012610301919K`），两次都完整拍完 21/21 个点位、
> 按 Aggregate 结算为 NG(2) 并真实写入 DB1——**值一样是正常结果，不是程序没刷新**。
> 但这次排查暴露了一个真实隐患：Aggregate 模式下上一件结算后，DB1 会一直挂着"上一件的 SN + 判定"
> （READY 握手只清 READY 位、不清数据区），新件检测期间（还没拍完）现场用 OPC/触摸屏看 DB1，
> 会误以为"新件已经有结果了"——同 SN 连测时尤其容易误判成"值没变 = 程序没工作"。
>
> **本次改进**：新件扫码拿到 SN 后，把 DB1 上的旧结论换成 **"本件 SN + Result=0（未出）"**，
> 让 DB1 始终明确表达"当前件是哪个条码、还没出结果"。

### 改动范围

- **`Models/AppConfig.cs`**：`S7RelayConfig` 新增 `ClearOnNewPiece`（默认 `true`）。旧 json 缺该字段
  反序列化即取默认值，无需 `ApplyDefaults` 迁移。
- **`Services/S7RelayService.cs`**：新增 `_needClear` 标志与 `TryClearStaleDataForNewPiece()`：
  - `BeginPiece`（拿到本件 SN）只**置标志**，不做任何网络 IO（遵守"采集与写入解耦"，不拖慢 40004 握手）；
  - 写线程 `WriteCycle` 每周期在"**待发送队列为空 + `READY=0`（MES 未取走上一件）+ 本件未结算**"的
    安全窗口里，写 **Barcode=本件 SN、Result=0.0**，**不置 READY**（MES 不会把清零当结果取走）；
  - `EnqueueSettledLocked`（本件结算入队）第一行**立即作废标志**——防止交付后把已发结论抹成 0；
  - 写失败（断线等）抛异常走既有"断连 + 指数退避重连"链路，标志保留、重连后自动重试（幂等）；
  - 清零期间 SN 又变（换件/人工补录）保留标志，下一轮按最新 SN 再清一次。
- **`Views/S7RelayConfigForm.cs` / `.Designer.cs`**：新增【新件清零 DB1 旧值】复选框（默认勾选，
  ToolTip 写明作用与安全边界），编辑副本深拷贝 / 载入 / 确定写回 / 中英双语 / 配置摘要全部同步。
- **`.opencode/skills/irisvision-test/scripts/TestRunner.cs`**：新增"㉓-c 新件清零状态机"9 条用例
  （默认值、JSON 键名、序列化往返、旧 json 缺字段默认 true、Aggregate 置位、结算作废、同 SN 重做重新置位、
  关闭开关不置位、PerStation 不置位）。
- **`.opencode/skills/irisvision-test/scripts/UiProbe.cs`**：S7 配置弹窗探针补 3 条断言
  （复选框存在、默认勾选、`ClearOnNewPiece=false` 预载不勾选）。
  当前 **957 条回归 + 136 条 UI 交互 + 两轮冒烟**全绿。

### 为什么这么改

- **只在安全窗口清**：MES 还没取走的上一件数据绝不能覆盖（那会让 MES 漏件），所以"队列有待发件"
  或"READY=1"时一律跳过、保留标志等下一轮；清零只是"显示层语义"，永远不抢正式数据。
- **只置标志不直接写**：`BeginPiece` 在协调器的后台轮询线程里被调用，那里做网络 IO 会拖慢
  40004 结果握手节拍（既有红线：UI/轮询线程禁同步 IO），写动作必须交给 S7 自己的写线程。
- **不置 READY**：清零不是"一条结果"，置 READY 会让 MES 把"SN + 0"当成一件产品取走，
  制造一条无判定记录——这是必须避免的副作用。
- **仅 Aggregate 生效**：PerStation 每点位立即覆盖数据区，本来就不存在"挂着上一件结论"的窗口。
- **默认开启**：规范 MES 只在 READY=1 时读 DB1，清零对它完全无感；只有"MES 不按握手、持续轮询 DB1
  数据"的非规范接法才需要关掉（配置弹窗可关）。

### 优化点

- 现场看 DB1 即可确认"当前件条码"与"尚未出结果"，不用再去翻日志比对 SN；同 SN 连测时也不会再
  因"值一直一样"误判程序未刷新。
- 清零与正式发送共用同一条写线程与同一套失败重连链路，没有新增线程/连接，故障面不扩大。
- 9 条回归用例把状态机钉死（置位/作废/重做/关闭/PerStation），后续改动不会悄悄破坏安全边界。

## V2.18.10（2026-12-02）修复混淆版字符串加密注入无效 IL：现场 S7 心跳全部丢失、开发者模式报"无效的程序"

> **现场事故（V2.18.9 混淆包）**：MES 侧 S7-300 心跳全部丢失；开发者模式【西门子 PLC（MES 中转）】页
> 状态"断开（后台自动重连中）"，所有信号读取失败并提示 **"公共语言运行时检测到无效的程序"**。
> 换未混淆的 Debug 包后一切正常——故障 100% 在混淆产物，与网络/PLC/MES/HSL 授权无关。
>
> **根因**：Obfuscar `2.2.010716`（2016 版）的 **`HideStrings=true`（字符串加密）会向部分方法注入
> 无效 IL**，构建期完全看不出来，运行时方法首次被 JIT 才抛 `InvalidProgramException`。实测坏掉 8 个方法：
> - **`S7RelayService.FullRewriteNoLock`**——建连成功后立即调用（全量重写 DB1），于是每次连上 S7 立刻抛
>   异常 → "失败→断连→指数退避重连"死循环 → **心跳/SN/判定一条都写不出去**（现场"心跳全丢"的直接原因）；
> - **`DeveloperModeForm` 的 6 个按钮闭包**（扫码/连接/读写/读取全部等，现场截图里点哪个报哪个）；
> - `ReportForm.FillStationGrid`（报表点位明细填充）。
>
> **证据链**：用 `RuntimeHelpers.PrepareMethod` 对混淆程序集全部方法强制预编译（等价 CLR 真实 JIT）——
> `HideStrings=true` 的包 `BAD_METHODS=8`，`HideStrings=false` 的同源代码包 `BAD_METHODS=0`；
> **V2.18.8 与 V2.18.9 两个混淆包都有同样 8 个坏方法**（说明是混淆器长期缺陷，不是本版代码引入）；
> 现场换 Debug 包恢复，本地换 Debug/Release 未混淆包同样正常。

### 改动范围

- **`obfuscar.xml`**：`HideStrings` 由 `true` 改为 **`false`**（V2.18.10）；文件头补完整事故说明——
  坏方法清单、探针验证方法、**重新开启的前置条件（升级 Obfuscar 且探针 `BAD_METHODS=0`）**。
  其余开关不动：类型/方法/字段/属性/事件仍全量重命名（`KeepPublicApi=false`），`Models` 命名空间仍跳过。
- **新增 `IrisVision/tools/Check-ObfuscatedIl.ps1`（IL 健康探针）**：加载混淆产物 → 反射遍历全部类型 →
  对每个带方法体的方法调 `RuntimeHelpers.PrepareMethod` 强制 JIT → 收集抛异常的方法。
  退出码：`0`=全部合法(`[ILCHECK-OK]`)、`1`=存在坏方法(`[ILCHECK-FAIL]`，逐条打印类型/方法/token)、
  `2`=环境/依赖问题(`[ILCHECK-ERR]`)。**不用 peverify 的原因**：混淆产物的匿名类型/闭包元数据噪音极大，
  peverify 刷屏且不指向真正坏方法；PrepareMethod 是"CLR 真的会 JIT 这段 IL"的等价验证。
- **`build-obfuscated.ps1`**：新增 **`[4/5]` IL 健康探针步骤**——混淆 + 补齐第三方 dll 之后、启动冒烟之前
  强制执行探针，**退出码非 0 立即 throw 中止发布**（绝不让会在现场崩溃的包流出去）；脚本步骤编号
  3 步 → 5 步重排（1 构建 / 2 混淆 / 3 补依赖 / 4 IL 探针 / 5 打包），文件头注释同步。另新增可选参数
  `-VersionTag <版本号>`：修复版尚未提交/打 tag 时也能出正确命名的包（默认仍取最近 git tag），
  避免与上一版同名覆盖、现场分不清哪个是修复包。

### 为什么这么改

- **字符串加密是"锦上添花"，稳定性是底线**：关掉 `HideStrings` 后类名/方法名仍是乱码，逆向门槛没有本质下降
  （业务逻辑依旧难读），但换来"全部方法 IL 合法、现场不再随机崩"。代价是字符串以明文留在程序集里
  （IP/PLC 指令/日志文案可被 `strings` 搜到）——这是明确接受的取舍。
- **为什么要加探针而不是只改配置**：这类缺陷构建期零报警、冒烟也测不出来（启动路径不经过 S7 建连成功分支），
  只有"逐个方法强制 JIT"能在打包前暴露。加了探针后，将来升级混淆器/改配置若再写坏 IL，发布会被直接拦住。
- **为什么不改用未混淆 Release 长期交付**：现场要求防反编译；本次修复保留全量重命名，仍满足基本防护。

### 优化点

- 事故定位路径固化成脚本（`Check-ObfuscatedIl.ps1`），下次任何"混淆版才复现、Debug 版正常"的怪问题，
  一条命令即可判定是否为坏 IL。
- 探针输出带 `TOTAL_METHODS` 与坏方法 `MetadataToken`，配合 `Mapping.txt` 可快速还原真实方法名
  （本次即由 `A.g::f` → `S7RelayService.FullRewriteNoLock` 锁定根因）。
- 发布脚本步骤编号与注释统一为 5 步，避免"打印 [4/4] 但文件头写四步"的错位。

## V2.18.9（2026-12-02）S7-300 中转 Barcord 修正为 S7 `String[18]`（带 2 字节头，占 20 字节）

> V2.18.8 按"纯 ASCII `BYTE[18]`、无 S7 String 头"写条码，但客户 MES 与其他上位机通讯的实测截图显示
> `BARCODE` 的类型是 **`String`**、值 `00789A25` 完整（首字符未丢）——若真是裸 ASCII，首字节 `'0'`=0x30=48
> 会被 S7 当 `maxLen`，MES 从第 3 字节起读，**开头两位必然丢失**。三条独立证据（MES 截图类型/值、
> `4204 → 4224` 正好差 20 字节 = 10 个字、PLC 工程师确认"MES 地址按字分配"）一致指向
> **`Barcord` = `String[18]` @D4204，占 `DBB4204~4223`（2 字节头 + 18 字符 = 20 字节）**。
> 本版只改写入格式，**地址不动**（4204/4224）、**MES 侧零改动**。

### 改动范围

- **`Utils/S7SignalCodec.cs`（唯一编解码来源）**：
  - `BuildBarcodeBytes(text, charCapacity=18)` 改为标准 S7 String：
    `[0]=maxLen(18)`、`[1]=actLen(实际字符数)`、`[2..]=ASCII`，**总长 = 2 + N = 20 字节**；
  - `ParseBarcodeBytes` 优先按 S7 String 头解析（校验 maxLen/actLen 合法），
    头不合法时回退旧裸 ASCII（兼容 V2.18.8 期间可能写进现场的数据），空/null 空安全返回空串；
  - `MaxBarcodeBytes` → **`MaxBarcodeChars=18`**；`NormalizeBarcodeChars`（原 `NormalizeBarcodeBytes`）；
    新增 `BarcodeHeaderBytes=2` 与 `BarcodeAreaBytes(charCapacity)`（= 2 + 容量，面积计算唯一入口）；
  - `BuildPresets` 条码行长度 18 → **20**；`KindText` 由 `BYTE[18]` 改为 **`String[18]`**；
    `Describe` 改为 `「SN」长度=17（S7 String[18]，共 20 字节）`；类注释记录三条证据与格式对照。
- **`Services/S7RelayService.cs`（正式链路）**：`WriteBarcodeNoLock` 按 `2 + BarcodeMaxChars`（默认 20）字节
  写并做 `CheckRange` 越界校验；截断 WARN 与详细日志改为"String[N] + 2 字节头（maxLen/actLen）"口径；
  "已写 DB1"日志同步改为含头字节数（现场看日志即可判断写的是哪种格式）。
- **`Utils/ConfigStore.cs`**：`BarcodeMaxChars` 归一改走 `NormalizeBarcodeChars`（1~18）；
  条码区结束地址改为 `offset + 2 + 容量`，Result 落在 `[offset, offset+20)` 内仍自动迁到 4224（旧配置无感）。
- **`Views/S7RelayConfigForm.cs`**：条码长度上限文案改"字符容量（String[18]，含 2 字节头共 20 字节）"；
  "条码区与 Result 重叠"校验按 `2 + N` 计算并提示具体字节区间；`DescribeConfig` 摘要改
  `barcode4204(String[18])/result4224(REAL)`；顶部数据口径提示与 ToolTip 全部同步。
- **`Views/DeveloperModeForm.cs`（S7 测试页）**：手发条码改走 `BuildBarcodeBytes(code, charCapacity)`
  （自动带 2 字节头），"当前值"列类型显示 `String[18]`。
- **`Models/AppConfig.cs`（`S7RelayConfig` 注释）**：数据口径、地址定稿依据、`BarcodeMaxChars` 语义全部改
  String[18] 口径（字段与默认值不变：`barcodeOffset=4204`、`barcodeMaxChars=18`、`resultOffset=4224`）。
- **回归用例（`TestRunner` ㉓/㉓-b）**：条码总长 20、`[0]=18`/`[1]=长度`、字符从第 3 字节起、
  17 位现场 SN 完整往返、超长 `actLen` 截断 18、`charCapacity=6` 总长 8、空条码 `12 00 + 18×00`、
  旧裸 ASCII 回退、`BarcodeAreaBytes`、零重叠断言改 `4204+20=4224`、`DescribeConfig`/`Describe` 文案。
- **文档**：`README.md` 可配置项与数据口径、`docs/IrisVision.md` 协议章节与版本记录、
  `docs/S7-300_MES中转_上位机二次开发指南.md`（升 **V1.6**）、`docs/光阑视界内部手册.md`、`AGENTS.md` S7 红线。

### 为什么这么改

- **类型不匹配就是乱码，写法绕不过去**：MES 按点表类型解析，`String` 点位若喂裸 ASCII，
  长度字节取到的是首字符的 ASCII 值（`'0'`=48 > 区容量），MES 侧表现是"条码丢前两位/整体错位"。
  只有按标准 S7 String 写（maxLen/actLen + 字符）才能与客户截图里"值完整"的现象对齐。
- **地址空间不用动**：`String[18]` 恰好 20 字节，`4204+20=4224` 与已定稿的 Result `REAL @4224` 严丝合缝、
  零重叠无空洞；不扩 DB1、不改 MES 点表，风险最小。
- **`BarcodeMaxChars` 仍表示"字符数"**：现场若点表最终明确为 `String[17]`，只需把该值配成 17，
  代码按配置自动算 maxLen 与占用字节，不用改代码。

### 优化点

- 条码区面积收口到 `BarcodeAreaBytes()`，写入校验、配置迁移、重叠校验、UI 提示共用同一算式，
  不会再出现"一处按 18、一处按 20"的错位。
- 解析兼容旧裸 ASCII，升级当天 DB1 里残留的旧格式值不会显示成乱码，便于现场对照排查。
- 日志同时打印"String[N]、含头共 M 字节、maxLen/actLen"，现场用 TIA/OPC 逐字节核对时可直接对上。

## V2.18.8（2026-12-02）S7-300 中转数据格式按 MES 点表定稿：Barcord `BYTE[18]` @4204、Result `REAL` @4224

> 上一版把条码按 S7 String 写 22 字节（`[0]=20`、`[1]=len`、`[2..]=ASCII` @4204）、判定按 Word 2 字节写
> @4214，但 MES 点表实际是 **`BARCODE` = `BYTE[18]` @4204**、**`RESULT` = `REAL` @4214**：
> ① `4204+18=4222` 压到 `4214~4217`，两段**物理重叠**——写周期"先条码后判定"，Result 会把 SN 第 11~14 位
> 覆盖掉（现场 17 位 SN 必现）；② 类型也不匹配——多写的 2 字节 String 头让 MES 读条码整体错位，
> REAL 点位按 Word 读出来是 `1.4E-45` 这类无效极小数。客户 2026-12-02 确认最小改动方案：
> **Barcord 保持 `BYTE[18]` @D4204 不动、Result 后移到 `REAL` @D4224**（MES 只改 RESULT 一行），
> 两段零重叠（4204~4221 / 4224~4227，4222~4223 留空），上位机本版按此整体切换数据类型。

### 改动范围

- **`Models/AppConfig.cs`（`S7RelayConfig`）**：
  - `ResultOffset` 默认 4214 → **4224**；`BarcodeOffset` 保持 4204。
  - `BarcodeMaxChars` 语义明确为"条码 BYTE 区字节数"（默认 18），类/属性注释重写，
    删除"点表类型与重叠待现场确认"的旧说法，改为记录客户确认结论。
- **`Utils/S7SignalCodec.cs`（编解码唯一来源，API 整体替换）**：
  - `S7SignalKind` 由 `Boolean/Barcode/Word` 改为 `Boolean/Barcode/Real`；删 `BuildWord`/`ParseWord`。
  - 删 `BuildS7String`/`ParseS7String`；新增 `BuildBarcodeBytes`/`ParseBarcodeBytes`
    （定长 N 字节纯 ASCII、**无 String 头**、不足补 `0x00`、解析读到首个 `0x00` 为止）。
  - 新增 `BuildReal`/`ParseReal`（IEEE754 单精度**大端**，不用 `BitConverter` 直接写，避免小端反转）。
  - 新增常量 `MaxBarcodeBytes=18` / `RealTotalBytes=4` / `Db1Size=8432` 与 `NormalizeBarcodeBytes`。
  - `BuildPresets`：条码长度 22→**18**、结果长度 2→**4** 且类型 Word→**Real**；
    `Describe` 改为 `1（OK）[3F 80 00 00]`、`「SN」长度=17（18 字节纯 ASCII）` 等新口径。
- **`Services/S7RelayService.cs`（正式写入链路）**：
  - `WriteBarcodeNoLock`：22 字节 S7 String → **18 字节纯 ASCII 定长**（写出前整段清零，短码不会残留旧尾巴）。
  - `WriteResultNoLock`：大端 Word → **REAL 4 字节大端**（OK=1.0 → `3F 80 00 00`、NG=2.0 → `40 00 00 00`、未出=0.0）。
  - `CheckRange` 按新长度（18/4）校验；失败日志/写入日志的 `DBW` 全部改 `DBD`；类头 ASCII 图同步。
- **`Utils/ConfigStore.cs`（旧配置自动迁移）**：`ResultOffset` 非法、或**落在条码区 `[barcode, barcode+len)` 内**
  （旧默认 4214 正中）一律迁到 4224；`BarcodeMaxChars` 经 `NormalizeBarcodeBytes` 归一到 1~18；
  原有"≥8000 脏值拉回 4204"逻辑保留。
- **`Views/S7RelayConfigForm.cs` + `.Designer.cs`**：条码长度上限 20→**18**；
  新增**"条码区与 Result 区不得重叠"**与"Result 4 字节不得超 DB1 边界（8432）"两道硬校验；
  `DescribeConfig` 摘要改为 `barcode4204(BYTE[18] ASCII)/result4224(REAL)`；提示文字/ToolTip/ASCII 布局图全部改新口径。
- **`Views/DeveloperModeForm.cs`（S7 测试页）**：预置表条码行类型 `BYTE[18]`、判定行 `REAL`；
  `TryBuildS7SignalBytes` 改 Real/Byte 分支（Result 仍填 1/2，按 REAL 组装）；"联调要点"文案改
  "18 字节纯 ASCII + REAL 4 字节 + 零重叠"。
- **测试与文档**：`TestRunner` ㉓/㉓-b 组改新口径（默认 4204/4224、旧 4214 自动迁移幂等、
  17 位现场 SN 完整写入、REAL `3F800000`/`40000000`、零重叠断言、`DescribeConfig` 摘要）；
  同步 `README.md`、`docs/IrisVision.md`、`docs/S7-300_MES中转_上位机二次开发指南.md`（升 V1.5）、
  `docs/光阑视界内部手册.md` 与 `AGENTS.md` S7 红线。

### 为什么这么改

- **重叠是物理冲突，不能靠上位机写法绕过**：只要 Result 还在 4214，条码一过 10 个字符就压上去；
  现场 SN 17 位，必然中招。改地址是唯一根治办法，而"只挪 Result"把 MES 的改动压到一行。
- **类型必须与点表一致**：MES 的驱动按点表类型解析，`BYTE[18]` 不接受 String 头、`REAL` 不接受 Word 位模式，
  上位机单方面"能用就行"的写法在 MES 侧就是乱码/无效值。
- **不做格式开关回退**：避免"配置选错导致现场静默发错数据"，统一按定稿类型写；旧配置靠地址迁移自愈。

### 优化点

- 条码定长写满 18 字节顺带清掉上一件的残留尾巴（旧实现短码后可能残留旧字符）。
- REAL 直接按 IEEE754 大端组装，日志里同时给十六进制（`3F 80 00 00`），现场用 OPC/TIA 逐字节对得上。
- 配置弹窗把"重叠/越界"从运行期隐患提前成保存期硬拦截，填错保存不了，不会等到现场才发现。
- 回归用例锁死新口径（含 17 位真实 SN 与 REAL 字节），后续改动若回退会被测试直接拦下。

## V2.18.7（2026-12-01）S7 中转地址按现场实测校正：D4200 = DBB4200，4 个布尔共享字节按位写

> 现场用 OPC 客户端逐字节实测，坐实了 MES 点表的地址语义：**MES 的 `D4200` 就是 `DB1.DBB4200`
> （字节偏移），不是"字索引 ×2 = 8400"**——向 `DBB4200` 写 `02 00` 时 MES 的 `MES_heartbit` 立刻变 1，
> 写 `04 00` → `READY`=1，写 `08 00` → `COMPLETE`=1；而按旧默认写 8400 时 MES 完全无反应。
> 更关键的是：**4 个布尔不是各占一个 Word，而是同一字节的 4 个位**（`D4200.0~.3`）。
> 旧实现"每个布尔各写一个字节"会**每秒把 MES 写的 MES_heartbeat/COMPLETE 抹掉**（现场表现为
> "上位机心跳一跳，MES 的位就没了"），本版把布尔模型整体改为**共享字节 + 各自位号**，写入走 S7 位地址。

### 改动范围

- **`Models/AppConfig.cs`（`S7RelayConfig`，破坏性字段调整）**：
  - 删除 `HeartbeatOffset` / `MesHeartbeatOffset` / `ReadReadyOffset` / `ReadCompleteOffset`（旧的"每信号一个字节偏移"）。
  - 新增 `BoolByteOffset`（默认 **4200**）+ `PlcHeartbeatBit`(**0**) / `MesHeartbeatBit`(**1**) /
    `ReadReadyBit`(**2**) / `ReadCompleteBit`(**3**)——与 MES 点表 `D4200.0~D4200.3` 一一对应。
  - `BarcodeOffset` 默认 8408 → **4204**；`ResultOffset` 默认 8428 → **4214**（均改为字节偏移语义）。
  - 类注释写明实测依据与"Barcord `BYTE[18]` / Result `REAL` 与 4204+18=4222 压到 4214"的点表疑问（待现场确认）。
  - **bit0（PLC_heartbeat）是推断**：实测已锁定 bit1/bit2/bit3（MES_heartbit / READY / COMPLETE），
    bit0 是唯一剩余位且与点表顺序一致；按 10 秒复核法（暂停后台写入 → 写 `DB1.4200.0` → 看 MES
    的 `PLC_heartbit`）确认即可，若不符只改 `plcHeartbeatBit` 配置、不用改代码。
- **`Utils/S7SignalCodec.cs`**：
  - `S7SignalPreset` 新增 `Bit`（布尔位号，非布尔为 -1）与 `AddressText`（表格显示 `4200.1`，与 MES 点表同写法）。
  - `BuildPresets` 改为"4 个布尔共享 `BoolByteOffset` + 各自位号"。
  - 新增 `BuildBooleanBit`（只改一位、其余位原样保留，位号越界原样返回）、`ParseBooleanBit`（空安全）、
    `DescribeBooleanBit`（`位1=1（True）[0A]`，带整字节便于看 MES 的位有没有被误伤）、
    `Describe(S7SignalPreset, byte[])`（测试页"当前值"列统一入口）。
  - `BuildBoolean` / `ParseBoolean` **保留但标注仅供整字节观察场景**，正式链路与测试页不再使用。
- **`Services/S7RelayService.cs`（核心）**：
  - 新增 `WriteBit` / `WriteBitNoLock` / `ReadBit` / `ReadByteNoLock` / `DbBitAddress` / `TestWriteBit`：
    写 `DB1.<offset>.<bit>` 位地址（`DbBitAddress` 生成 `DB1.4200.1` 形式）。
    **位地址写失败时自动降级为"读 1 字节 → 改位 → 写回"**（部分 CPU/固件对 DBX 位写支持不一），
    降级只告警一次（`_bitWriteUnsupported`），不会每 200ms 刷日志。
  - `WriteCycle`：心跳翻转、MES_heartbeat 读取、Read_ready 置位/超时清零、Read_compl 读取**全部改按位**。
  - `FullRewriteNoLock`：重连后全量重写改为"按位恢复 PLC_heartbeat / Read_ready"，**绝不整字节覆盖**。
  - 删除 `WriteBool` / `WriteBoolNoLock`（整字节布尔写，共享字节场景下是错误用法）。
  - 类头 ASCII 图与红线注释同步更新（含"为什么必须按位"的现场故障说明）。
- **`Views/S7RelayConfigForm.cs` + `.Designer.cs`**：偏移区改为"布尔字节偏移 + 4 个位号 + 条码偏移 + 判定偏移"；
  **新增"4 个位号必须互不相同"硬校验**（重复会互相覆盖，现场表现为"写一个信号另一个也变"）；
  摘要/提示文案改为实测口径。
- **`Views/DeveloperModeForm.cs` + `.Designer.cs`（S7 测试页）**：
  - 预置表"写入"：布尔改走 `TestWriteBit`（只改自己那一位），非布尔仍走 `TestWrite`；
    写后读回用 `Describe(preset, data)`，表格直接显示"位N=… + 整字节"。
  - "读取全部"/单行读取：布尔只读 1 字节并按位解析。
  - 心跳翻转三处（开始/停止/每秒 Tick）改 `BoolByteOffset` + `PlcHeartbeatBit`，日志打 `DB1.DBX4200.0`。
  - 手动偏移框默认值 `8400` → **4200**，两处输入校验提示同步；帮助区文案改为实测结论 + 点表重叠提醒。
- **`Views/SettingsForm.cs` + `.Designer.cs`**：`btnS7Config` 悬停提示改为"布尔字节偏移 + 4 个位号"，删掉"字索引未实测"的旧说法。
- **`Utils/ConfigStore.cs`（升级迁移，现场沿用旧 json 必须自动纠正）**：
  - `BarcodeOffset` / `ResultOffset` 为 0、负数或 **≥8000**（旧"字索引×2"值只可能落在这个区间）→ 拉回 4204 / 4214。
  - `BoolByteOffset` 非法（≤0 或 ≥8431）→ 4200；4 个位号经新增 `NormalizeBit` 归一到 0~7（越界回落各自默认）。
  - 位号重复不在加载时强改（现场可能有特殊约定），由配置窗体保存校验拦截。
- **回归用例**：`TestRunner` ㉓ 组改为实测口径（默认值 4200/4204/4214、位号、`BuildBooleanBit` 位运算
  "改一位不动其它位"、旧配置迁移、位号越界兜底、点表重叠事实锚定）；㉓-b 组改为共享字节预置/`AddressText`/按位描述；
  `UiProbe` ⑤ 组改为断言弹窗预载 4200 + 4 个位号。当前 **912 通过 / 0 失败 + 133 UI 交互 + 两轮冒烟**全绿。

### 为什么这么改

- **地址语义错了，功能等于没通**：旧默认按"W4200 字索引 → 8400"写，MES 一个点都读不到；
  现场实测证明 D 号直接就是 DBB 偏移，配置必须落到 4200 一带，且**不需要再做任何换算**。
- **共享字节必须按位写**：4 个信号挤在一个字节里，整字节写等于"我写我的心跳，顺手清掉你的 COMPLETE"。
  现场若继续整字节写，MES 侧会看到心跳/COMPLETE 随机丢失，且极难归因到上位机。
- **降级路径保兼容**：不同 S7-300 CPU/固件对 DBX 位写支持不一致，位写失败自动退化为读-改-写，
  现场不用为了"这台 CPU 不支持位写"改配置或换代码。

### 优化点

- 布尔位写只产生 1 位变化，DB1 里 MES 写的位永远不被触碰，双方可安全并发读写同一字节。
- 旧配置自动迁移（≥8000 拉回新默认），升级不用手改 `appconfig.json`，也不会继续往 8400 写。
- 测试页按位写 + 位级读回，现场可直接看到"我这一位变了、MES 的位还在"，一次操作完成验证。

## V2.18.6（2026-12-01）开发者模式改分页 + 新增"西门子 PLC（MES 中转）"测试页

> 现场联调 S7-300/MES 时，判断"是上位机没写、还是 MES 地址读错"只能靠翻日志猜。
> 本版把开发者模式窗体改成**两个 Tab**：原汇川/相机/扫码枪/账号管理全部保留在【汇川 PLC / 设备】页，
> 新增【西门子 PLC（MES 中转）】页——**预置指南 4.2 全部 6 个信号**（布尔/条码/Word 已按正确字节规则封装），
> 任一点位都能**单点发送 + 立即读回**，配合持续翻转法可直接确认 MES 点位地址对不对；
> 还支持**任意 DBB 偏移写十六进制字节**，验证自定义点/字索引换算。
> 测试页读写**复用主窗体同一个 `S7RelayService` 实例**（同一连接、同一把锁、同一"失败即断连+退避重连"链路），
> **不新写直连**——否则测的是"另一条连接"，与正式链路不一致，测了也白测。

### 改动范围

- **`Utils/S7SignalCodec.cs`（新增，纯逻辑）**：
  - `S7SignalKind`（Boolean / Barcode / Word）、`S7SignalPreset`（信号名、MES 名、偏移、长度、类型）。
  - `BuildPresets(S7RelayConfig)`：按**当前现场配置**生成 6 条预置信号
    （PLC_heartbeat / MES_heartbeat / Read_ready / Read_compl / Barcord / Result），
    偏移全部取自 `s7Relay` 配置——设置页改过偏移测试页自动跟随，绝不写死一套假地址。
  - `BuildBoolean`（True→`{0x01,0x00}`，指南 4.2.2 头号坑）、`BuildS7String`（22 字节 S7 String，
    头 `[20][实际长度]` + ASCII，默认硬截断 18 位防覆盖 Result）、`BuildWord`（大端，禁用 `BitConverter`）。
  - `TryParseHexBytes`（支持 `01 00` / `0100` / `0x01,0x02` / 分号制表换行分隔）、`FormatHex`、
    `Describe`（Boolean/Word/Barcode 读回文案）、`TryParseBoolean`（1/0/true/false/on/off/空）。
  - **这些规则与 `S7RelayService` 的 WriteBoolNoLock / WriteBarcodeNoLock / WriteResultNoLock 完全一致**，
    窗体只调这里，禁止各处各写一套字节操作。
- **`Services/S7RelayService.cs`（新增测试接口，不暴露裸连接）**：
  - `Config`（只读配置，测试页显示"打的是不是正式那台 PLC"）。
  - `SuspendBackgroundWrite`：**暂停后台自动写入**（只保连接，不写心跳/Read_ready/Barcode/Result），
    防止测试手发信号被正式写线程下一周期覆盖；暂停期间 SN/判定**仍进缓存与待发送队列，不丢件**，
    窗体关闭必须复位（`OnFormClosed` 已复位）。
  - `EnsureConnectedForTest(out error)`：复用 `EnsureConnected()`，但**跳过指数退避**（手动点就立刻试一次）。
  - `TestRead(offset,length,out data,out error)` / `TestWrite(offset,data,out error)`：
    全部走同一把 `_lock`、同一 `_s7` 连接；越界先 `CheckRange` 拦截（防 S7 报 Address out of range），
    HSL 的 `OperateResult` **必须转异常**后走既有 catch（记录 → `MarkDisconnected` → 退避重连），
    **绝不吞错让界面误以为成功**。
  - `WriteCycle` / `FullRewriteNoLock` 开头加暂停早退（连接判断之后、写点位之前）。
- **`Views/DeveloperModeForm.cs` + `DeveloperModeForm.Designer.cs`（改版）**：
  - 新增 `tabMain`（`tabHmi` / `tabS7`），原五个 GroupBox 挂到页 1（`AutoScroll`，坐标保持原习惯）；
    `grpLog` **固定在窗体底部、两页共享**（Bottom|Left|Right 锚定），切页不消失；窗体 ClientSize 820×1000。
  - S7 页五个区：`grpS7Status`（**连接状态放 GroupBox 标题行右侧**、下方一行【立即连接/重连】+暂停复选、
    配置摘要一行；避免长状态文本压住按钮）、`grpS7Signals`
    （6 行表格：信号/MES 名称/DBB 偏移/长度/类型/当前值/写入值/读取/发送 + 读取全部；列宽按内容分配，
    **不出现横向滚动条**）、
    `grpS7Heartbeat`（持续翻转法：每秒翻转 PLC_heartbeat，开始自动勾选暂停）、
    `grpS7Manual`（任意偏移 + hex 字节读写）、`grpS7Help`（4.2.2/4.4/7.5/只读点四条现场要点）。
  - **所有 S7 IO 走 `Task.Run` + `SafeInvoke` 回 UI**（UI 线程禁网络 IO 红线）；
    `SetBusy` 覆盖新增按钮，但心跳按钮**不禁用**（运行中要能随时停止）；
    状态灯用 `Forms.Timer` 1 秒轮询 `IsConnected`（只读内存，无 IO）——否则后台自动重连成功后界面还显示"断连"。
  - 心跳翻转用 `System.Threading.Timer` + `Interlocked` 重入令牌（网络慢时跳过本轮，不堆积）；
    写失败自动停止并提示（防刷屏）。
  - 写预置信号后**立即读回一次**，日志与"当前值"列直接显示 MES 应该看到的字节。
- **`Views/MainForm.cs`**：`OpenSettings` 构造 `DeveloperModeForm` 时多传 `_s7Relay`（允许 null：
  S7 未启用时页面只显示配置、读写会提示"服务未创建"）。
- **`IrisVision.csproj`**：显式注册 `Utils\S7SignalCodec.cs`。
- **回归用例**：`TestRunner` 新增 `㉓-b S7 信号编解码`（预置 6 信号偏移跟随配置、Boolean `{01,00}`、
  Word 大端与钳制、S7 String 头/截断/越界防御、hex 多格式解析、Describe、布尔文本）；
  当前 **879 通过 / 0 失败 + 129 UI 交互 + 两轮冒烟**全绿。

### 为什么这么改

- 现场联调最怕"两边各说各话"：MES 说没数据，上位机日志说已写。把**正确的字节规则**做成测试页的
  "单点发送"，现场用一个按钮就能确认"这个地址 MES 到底读不读得到"，不用改代码、不用等节拍。
- **布尔写 `{0x01,0x00}` 而不是 Word=1**（`{0x00,0x01}`）是指南唯一标注"最容易写错"的点：
  MES 若取首字节会**永远读到 False**，现象像网络问题，极难排查。测试页把它固化在 `S7SignalCodec`。
- **必须复用同一个 `S7RelayService` 实例**：另建 `SiemensS7Net` 直连会绕过"失败→断连→退避"链，
  且两条连接同时写 DB1 会互相覆盖，测出的现象与正式生产不一致。
- **必须能暂停后台写入**：正式写线程每 200ms 重写心跳/队列，手发信号下一周期就被覆盖，
  现场会误判"我发了但 MES 没变"。

### 优化点

- 原来开发者模式一屏五区纵向排布，屏小要滚动找 PLC 区；分页后每页职责清楚，
  日志固定底部随时可见，切页不丢日志。
- 6 个信号"打开就能点"（写入值预填 1 / 1 / 测试条码），零输入负担。
- 偏移跟配置走：设置页把默认 8400 改成 8401（字索引/字节偏移实测后），测试页**不用改代码自动跟随**。
- 心跳翻转失败自动停 + 收尾清零，避免测试完把 PLC_heartbeat 停在 1。

## V2.18.5（2026-12-01）S7/MES 整件判定改"应检点位集合"结算 + 待发送队列 + 手动结算

> 本次解决一个现场真问题：**MES 到底什么时候该收到本件的最终判定**。
> V2.18.1 的 Aggregate 是"数已报点位数 + 3 秒空闲就结算"，遇到现场暂停（打手动 / 光栅被挡）
> 会把"只拍了前几个点位"的结果提前发给 MES，而后恢复拍摄的剩余点位再也改不了结论。
> 现在改为**上位机按"应检点位集合是否全部到齐"结算**（上位机本来就知道本件要检哪些点位），
> 3 秒空闲降级为 5 分钟超长自愈；同时补上待发送队列（新件不会冲掉上一件还没发出去的数据）
> 与【选项】→【结算本件】手动兜底入口。

### 改动范围

- **`Services/S7RelayService.cs`（核心）**：
  - 新增 `StationKey`（`CameraId + StationNo`，手写 `Equals/GetHashCode`）与应检点位集合
    `_expectedStations`、已完成集合 `_doneStations`：**集合全部到齐才结算**，重复上报自动去重、
    **任一点位 NG 则整件 NG**（NG 优先，一旦 NG 绝不回退）。
  - `SetResult(code, cameraId, stationNo)`（旧 `SetResult(int)` 签名保留，仅兼容"从未 BeginPiece"路径）：
    清单外点位忽略、重复点位合并为 NG、**已结算后再晚到的点位一律忽略**（不改写已发结论）。
  - 新增 `SetStationFailed(cameraId, stationNo)`：切程序 / T2 / 取图失败的点位按 NG 计入汇总，
    **不再"静默少一个点位"**。
  - `BeginPiece(IEnumerable<StationKey>, string serial)`：新件开始——**SN 不同**则先把上一批按
    已攒结果结算；**同 SN 重新扫码 = 重做**，上一批直接作废、清空累计并**撤掉队列中还没被 MES
    取走的同 SN 旧记录**；`serial=null` 表示"下一批但无 SN"（扫码失败/超时）。
  - **待发送队列 `_pending`（`PendingPiece`）**：所有结算点（集合收齐 / 下一件 / 手动 / 超长兜底 /
    PerStation 每点位）统一 `EnqueueSettledLocked` 入队，写线程只取队首写 DB1、MES 握手取走后
    才出队——彻底解决 V2.18.4 及以前"新件 `BeginPiece` 清 `_result` 把上一件还没发出去的数据
    冲掉"的隐性丢件。深度上限 4 件，溢出丢最旧并告警；PerStation 保持"后写覆盖前写"（入队前清队列）。
  - `ForceSettleCurrentPiece(reason)`：手动强制结算（按已检测点位立即出结果，日志记录缺点位与原因）。
  - 新增 `IsPieceComplete()` / `MissingStationsText()`（日志直接报"相机2/点位7"）、`PendingCount`
    （队列深度，供界面/排查）。
  - `FullRewriteNoLock`（断线重连全量重写）改按"在手件或队首"取数据，两处都没有时不写
    Barcode/Result（保持 DB1 原值）；`Dispose` 时若仍有未发送件记告警便于追溯。
- **`Services/ProductionCoordinator.cs`**：
  - 新增 `ExpectedStations()`：从当前型号窗口↔点位映射取"有点位且窗口启用"的
    `(相机ID, 点位号)` 清单（空窗口/禁用点位不计入），`CountActiveStations()` 改为薄封装
    （本地报表仍用它）。
  - 新增 `BeginS7Piece(serial)`，在扫码 OK / 读码失败 / 超时无码 / 人工补录**四处**调用，
    替代原先 `BeginScanChannel` 里的 `S7RelayService.BeginPiece(点位数)`——新批次必须等拿到 SN
    才能判断"同 SN 重做"还是"下一件"。
  - `DoCameraShot` 的 `SetResult` 改传 `(相机ID, 点位号)`；`finally` 里未写入判定时调
    `SetStationFailed`（仅 `!_disposed`，防旧协调器污染新件）。
- **配置与界面**：
  - `S7RelayConfig.AggregateIdleMs` 默认 **3000 → 300000（5 分钟）**，注释改为"超长自愈兜底"；
    `ConfigStore.ApplyDefaults` 把旧默认 `<=3000` 自动迁移到 300000（升级即修，无需手改配置）。
  - `S7RelayConfigForm`：标签改"超长兜底(ms):"、上限放宽到 3600000、悬停说明明确
    "正常生产不应触发、不要调小"；`DescribeConfig` 文案同步。
  - `MainForm`：【选项】菜单新增第 4 项**【结算本件 / Settle piece】**→`ForceSettleS7Piece()`
    （二次确认、未启用提示、成功提示含 SN/判定、无可结算件提示，双语）。
- **测试沉淀**：
  - `TestRunner` S7 组新增/重写：集合补齐才结算、重复去重、清单外忽略、已结算后晚到不改写、
    同 SN 重做作废并撤回队列记录、新件开始时上一件仍留在待发送队列、失败点位计 NG、
    `ForceSettleCurrentPiece`、空清单不立即结算、PerStation 后写覆盖、默认值 300000 与
    `3000 → 300000` 迁移。
  - `UiProbe` S7 弹窗预载默认值断言同步 300000。当前 **816 回归 + 129 UI** 全绿。

### 为什么这么改

- 现场语义已经确认：**OK/NG 只来自相机检测点位，整件结果就是所有相机点位的汇总**，MES 只有一个
  Result Word、没有点位维度。那么"什么时候可以结算"就只取决于**本件该拍的集合是不是都拍完了**，
  而不是"已经报了 N 个 / 多久没新数据"——后者在暂停、重做、PLC 漏发时必然误判。
- 一件会多次扫码（打手动后重扫、点位 NG 重拍、光栅恢复后重扫），**同 SN 重做**必须作废上一批，
  否则旧批的 NG 会污染重做后的结论；不同 SN 则说明已经是下一件，上一批按已攒结果结算，**绝不丢数据**。
- 结算与发送必须解耦：结算瞬间就把结果放进队列，由写线程按 MES 握手逐件发；否则新件一开始
  `BeginPiece` 重置 `_result`，上一件在 MES 取走之前就被覆盖，MES 永远收不到（V2.18.4 前真实缺陷）。
- `aggregateIdleMs` 从 3 秒上调到 5 分钟，是因为它现在**只兜"这一件彻底没人管了"**（相机全坏 /
  产线散场 / PLC 永久漏发）；正常节奏绝不该靠超时结算，调小只会把暂停误判成"拍完了"。

### 优化点

- 缺点位日志从"还差 1 个"升级为具体点名（如 `缺：相机2/点位7, 相机1/点位3`），现场一眼定位。
- 已结算后的重复/晚到点位直接忽略并记调试日志，MES 侧数据不会前后矛盾。
- 手动结算零 PLC 依赖：某点位永远不来（相机坏 / PLC 漏发 / 提前收工）时操作员可自行收尾。
- 队列深度可通过 `PendingCount` 观察；`Dispose` 时残留未发送件会告警，便于现场追溯"为什么 MES 少数据"。

## V2.18.4（2026-12-01）软件授权换 ECDsa 签名 + 报表显示上限可配置 + S7 传值日志可追溯

> 本次三件事：① 旧 MD5 `RunHash` 授权体系整体退役，改用与 AgingTestSystem/HJVision 同源但
> **产品身份独立**的 ECDsa P-256 签名授权——签发能力沉淀进 kaleidoscope 公共库
> （`LicenseIssuerCore`），主程序只带公钥，**没有私钥数学上无法伪造激活码**，以后各项目不再重写签发逻辑；
> ② 报表单次查询显示上限由写死 2000 改为可配置 `report.maxRows`（默认 5000、硬顶 50000），
> 达到上限时明确提示，并如实告知导出范围；
> ③ 给西门子 S7-300 传值的日志补全到"可追溯"——收到什么、写到哪、MES 有没有取走全有记录，
> 并加可开关的逐信号详细日志，方便现场排查"MES 收不到 SN/判定"。

### 改动范围

- **kaleidoscope 公共库（V2.6.0）**：
  - `Security/LicenseCodec.cs` 增加 `ProductIrisVision=0x4952`（ASCII 'I''R'）、设备码前缀 `IRIS`、
    展示名 IrisVision 与解析分支；payload 布局 / Base32 / ECDsa 验签与既有产品共用同一实现。
  - 新增 `Security/LicenseIssuerCore.cs`：密钥对生成（`GenerateKeyPair` **拒绝覆盖已有私钥**）、
    DPAPI(CurrentUser) 私钥落盘（`KXLSK2:` 前缀，兼容旧明文）、`IssueActivationCode`（永久/试用）、
    `ExportPlainKey/ImportPlainKey/ProtectKeyFile`（换机迁移私钥）。
  - 新增 `Tools/LicenseIssuer/`：WinForms 签发小工具（**源码链接库内两文件、单 exe 零 DLL**）——
    GUI 粘贴设备码实时解析→选永久/试用→生成/复制；CLI `--issue/--generate/--status/--protect/
    --export-key/--import-key`；`AttachConsole` 等 P/Invoke 显式 `EntryPoint`。
  - csproj 注册新文件 + `System.Security` 引用；`.gitignore` 排除 `LicenseSignKey.dat`/`*.plainkey`；
    库 README / AGENTS / CHANGELOG 补授权与签发章节。
- **IrisVision 主程序（授权）**：
  - 新增 `Utils/LicenseRuntime.cs`：包装库内 `LicenseGate/LicenseCodec` 的**唯一入口**——固定宿主产品
    `ProductIrisVision=0x4952`、注册表根 `Software\IrisVision\License`、构建日期；提供
    `Initialize/WarmupAsync/Refresh/IsAllowed/LastReason/GetDeviceCode/TryActivate/StateText`。
  - `Views/ActivationForm.cs` 重写为 ECDsa 流程：设备码/状态/激活码框、错误原因明确提示、双语、主题；
    `ActivationForm.Designer.cs` 布局注释同步。
  - `MainForm` 接线切换：启动 `LicenseRuntime.Initialize` + `OnShown` 静默暖机 + 每小时 `Refresh`；
    未激活只置灰【系统设置】，**【选项】永不置灰**（否则进不去授权=死锁），不阻断生产。
  - 删除 `Services/SoftwareActivation.cs` 与 `tools/auto_activate.bat/.ps1/.py`——旧 `MainSetting.ini
    [RunHash]` 授权码全部作废（项目未上线，不做旧码兼容）。
- **S7-300 传值日志可追溯（`s7Relay.verboseLog`，默认关）**：
  - `Services/S7RelayService.cs` 补全"收到什么 → 写到哪 → MES 有没有取走"全链路日志：
    `SetSerialNumber`/`SetResult` 记录收到的 SN 与逐点位判定（Aggregate 带累计进度与 NG 标记）；
    每件写入 DB1 后记录 SN/判定/三个偏移地址；MES 回 COMPLETE 与 Read_ready 超时都带上本件 SN/判定；
    连接建立后的全量重写也记一条 DB1 状态快照。
  - 写入失败日志带"信号名 + DBB 偏移 + 原始字节"（如 `Result 写入失败（DB1.DBB8428，字节 00 02）`），
    拿到日志即可区分"地址填错 / 值不对 / 网络不通"。
  - 新增 `S7RelayConfig.VerboseLog`（默认 false）+【S7 中转配置】复选框"详细写入日志（排查用）"：
    打开后逐信号记录心跳/Read_ready/条码/判定写入的原始字节（约 1 条/秒，短时开启）；
    默认关闭避免心跳日志淹没业务日志。
  - 日志文本在锁外拼装/写盘（`SetSerialNumber`/`SetResult`），不占业务缓存锁、不影响 PLC 握手节拍。
- **报表显示上限（`report.maxRows`）**：
  - `Models/AppConfig.cs`：`ReportConfig.MaxRows`（默认 `DefaultMaxRows=5000`）+ `MaxRowsLimit=50000`。
  - `Services/ReportService.cs`：新增 `MaxRows` 属性与 `NormalizeMaxRows`（0/负数→5000、超大→50000）；
    `QueryPieces` 的 limit 传 0/负数走配置、显式值仍钳到 1~50000。
  - `Utils/ConfigStore.cs`：`ApplyDefaults` 对 `report.maxRows` 归一化（配置加载 + 服务运行时双保险）。
  - `Views/ReportForm.cs`：查询上限统一取 `_report.MaxRows`；新增 `_lastCapped`——达到上限时状态栏提示
    “已达显示上限，请缩小时间范围或按 SN 查询”，导出完成提示“仅当前 N 件（已达显示上限）”，
    未达上限不显示任何上限文案。
- **测试沉淀**：
  - `TestRunner` ㉑ 组整体重写（产品身份/设备码 8-8-4 往返/payload 布局/Base32/临时密钥对签发验签/
    固定公钥拒绝非厂商私钥/参数越界/门禁隔离）；㉔ 组新增 `maxRows` 契约、归一化、传 0 走配置、
    显式 limit 优先、SN 命中不受影响、ApplyDefaults 脏值回填。
  - `UiProbe` ⑤ 组去掉会弹模态框的错码点击路径，改断言设备指纹/设备码格式、只读性、状态行与未置成功位；
    ⑦ 组新增显示上限默认 5000、未启用上限标记复位、状态行不含旧硬编码 2000。
  - S7 组新增 `verboseLog` 默认关闭、JSON 键名与往返、`DescribeConfig` 含详细日志状态；
    UiProbe ④ 组断言 S7 弹窗有【详细写入日志】复选框、默认不勾选、预载 true 时勾选。
  - `tests.ps1` 补 `/r:System.Security.dll`（DPAPI 依赖），`uitests.ps1` 补 `Kaleidoscope.dll` 引用。
    当前 **793 回归 + 129 UI** 全绿，授权测试全部走临时目录，不碰真实私钥 / 真实 `LicenseState.ini`。

### 为什么这么改

- 旧 MD5 授权码无密钥、可离线复算，防破解能力为零；ECDsa 把私钥留在厂商侧、主程序只内置公钥，
  伪造激活码在数学上不可行。签发核心与算法放进公共库后，AgingTestSystem/HJVision/IrisVision
  共用一套工具，不会各写一套导致“工具发的码程序不认”。
- 报表上限写死 2000 时，现场查一周数据会被静默截断、提示还含糊；改为可配置后可按产量调整，
  同时用硬顶 50000 防止误查整年把界面拖死，超限时明确告知“显示/导出都只是当前这批”。
- S7 现场排查最常见的问题是"MES 说没收到"：旧日志只有成功/失败一句话，无法回看"当时到底写了什么值、
  写到哪个偏移、MES 有没有回 COMPLETE"。补全后拿日志即可对 MES 点表逐项核对，不用再猜。

### 优化点

- 授权失败不再静默：激活窗用 MessageBox 给出具体原因（格式/产品不符/指纹不符/已过期等）。
- 签发工具单 exe、私钥 DPAPI 保护；换机走“导出明文→导入→再保护”，避免私钥明文长期落盘。
- 报表查询/导出仍全在后台线程；上限三处统一（配置归一化、服务属性、窗口文案），界面不再出现魔法数字。
- S7 传值日志常态只记边沿与整件快照（每件一条），心跳逐次写入仅在 `verboseLog=true` 时记录，
  避免每天数万行噪声；失败日志带原始字节，现场一眼区分地址错/值错/网络错。

## V2.18.3（2026-12-01）报表窗口改版：自定义菜单栏 + 导出 Excel

> 按现场使用反馈完善 V2.18.2 的本地数据报表窗口：① 顶部蓝色横幅**直接做成窗口菜单栏**，
> 去掉原生标题栏（蓝底横幅即标题栏，拖动/双击最大化照常）；② 右上角保留**最小化 / 最大化(还原) / 关闭**
> 三个按钮；③ 【导出 CSV】改为 **【导出 Excel】**，生成真正的 `.xlsx`（两张表：件级 + 点位明细，
> 表头加粗灰底、冻结首行、列宽已调，Excel 打开即可用）；④ 删掉顶部那行库路径文本；
> ⑤ 数据多时两张表格右侧都能上下滑动（明细表列宽已调，图片路径列尽量展宽）。

### 改动范围

- **新增 `Utils/SimpleXlsxWriter.cs`（零依赖 XLSX 生成器）**：
  - 纯 `System.IO.Compression.ZipArchive` + 手写最小 OOXML，**不引第三方库**（符合项目"离线 + 拷 dll"依赖策略）。
  - 产物：`[Content_Types].xml` / `_rels/.rels` / `xl/workbook.xml` / `xl/_rels/workbook.xml.rels` /
    `xl/styles.xml` / `xl/worksheets/sheetN.xml`；文本走 `inlineStr`、数值走 `<v>`（导出后可直接求和）。
  - 样式：表头加粗 + 浅蓝灰底（`styles.xml` 两套 cellXfs）；每张表**冻结首行**（几千行明细滚动时表头常驻）。
  - 列宽：调用方可指定，未指定时按表头 + 前 300 行自动估算（中文按 2 字符宽，钳在 8~60）。
  - 健壮性：XML 转义（`& < > " '`）+ 丢弃 XML 1.0 非法控制字符；工作表名清洗（非法字符替换、≤31 字符、
    重名自动加 `(2)`）；空路径/空表抛 `ArgumentException` 由界面提示。
  - 边生成边写入 zip 条目流，几万行导出也不把整份 XML 堆内存。
- **`Views/ReportForm.cs` 改版**：
  - **无边框 + 自定义菜单栏**：`FormBorderStyle.None` + 1px 主题边框；蓝底 `titleBar`（56px）左侧
    软件图标 + 标题 + 副标题，右上角三枚**自绘按钮**（46×34，GDI 画线/方框/叉，不依赖字体，
    工控机缺字体也不会显示方块）；关闭按钮悬停变红。
  - 拖动：菜单栏/标题/副标题/图标 `MouseDown` → `ReleaseCapture()` +
    `SendMessage(WM_NCLBUTTONDOWN, HTCAPTION)` 交系统拖动（`DllImport` 已显式写 `EntryPoint`，混淆安全）。
    双击菜单栏切换最大化/还原（`e.Clicks == 2` 直接处理并 return，不另订阅 `MouseDoubleClick`，防双触发）。
  - **最大化不用 `WindowState.Maximized`**：无边框窗用系统最大化会盖住任务栏；改为记 `_restoreBounds` +
    `Bounds = Screen.FromControl(this).WorkingArea`，铺满当前屏幕工作区、多显示器安全。
  - 【导出 CSV】→ **【导出 Excel】**（宽 100）：`SaveFileDialog` 过滤 `*.xlsx`，后台 `Task.Run` 生成
    **两张工作表**——「件级」（开始/完成时间、SN、型号、上下相机、总结果、点位数、OK/NG、耗时）与
    「点位明细」（件开始时间、SN、相机、点位、程序、结果、耗时、图片路径、时间）；删除原 `Csv()` 辅助方法。
  - 删除顶部库路径标签 `_lblDb`（按用户要求）；库路径仍保留在底部状态条（查询完成提示里），
    现场排查"数据写到哪个文件"不影响。
  - 表格滚动条显式化：件级 `ScrollBars.Vertical`（右侧上下滑块）、明细 `ScrollBars.Both`
    （上下 + 必要时左右，图片路径列最小宽 220，不被压成省略号）。
  - 保留原有能力不变：后台查库（`Task.Run` + `BeginInvoke`）、查询序号防旧结果覆盖、选中件加载明细、
    双击明细行打开归档图、OK 绿 / NG 红、深浅色主题与中英双语。
- **`IrisVision.csproj`**：注册 `Utils\SimpleXlsxWriter.cs`；新增框架引用 `System.IO.Compression`
  （`ZipArchive` 所在程序集，框架自带、无需拷 dll）；`ReportForm.cs` 注释同步 V2.18.3。
- **测试沉淀**：
  - `TestRunner` 新增 ㉕ 组（16 条）：xlsx 文件生成、zip 六类条目、XML 特殊字符转义、数字单元格、
    表头冻结/列宽/表头样式、中文表名保留、非法字符替换、重名加序号、空路径/空表抛异常。
  - `tests.ps1` 编译参数补 `System.IO.Compression.dll` 与 `System.IO.Compression.FileSystem.dll`。
  - `UiProbe` ⑦ 组新增 12 条：无边框、菜单栏与三按钮、库路径标签已删、【导出 Excel】文案、
    件级/明细两张表竖直滚动条、明细时间列权重未被 MinimumWidth 吞掉、`ToggleMaximize`
    反射调用后 `_isMax` 翻转、最大化铺满工作区、还原回原尺寸。当前用例总数 **752 回归 + 125 UI**。

## V2.18.2（2026-12-01）S7 通讯改用 HSL + 引入 kaleidoscope 公共库 + 本地数据报表（SN 关联结果可查）

> 本次两件事：① **西门子 S7-300 通讯底层从 S7.Net 换成 HSL（HslCommunication 12.6）**——
> S7.Net 的 `Open()` 没有连接超时，现场 S7 断网/掉电时后台写线程会卡十几秒，HSL 有真实
> `ConnectTimeOut`，且库内早已集成同一版本；② **新增本地数据报表**——客户 MES 只收
> "SN + 整件总结果"（点表固定 6 点，Result 只有一个 Word），现场判 NG 时无法定位是哪个相机、
> 哪个点位、图在哪。现在本机 SQLite 按"件 + 点位"两级记录，界面可按时间/SN 查、双击看归档图、
> 导出 CSV，**不参与生产流程、不占节拍**。
>
> 同时按"复用优先"把 **kaleidoscope** 以 git submodule 引入 `ThirdParty/`（自己的其它项目也要用），
> 本工程只复用它现成的 `HslAuthorization`（HSL 授权统一加载）与 `KxSqliteStore`
> （SQLite 唯一写线程 + 队列 + WAL + 批量事务），**库内不新增任何业务文件**。

### 改动范围

- **S7 通讯底层替换（`Services/S7RelayService.cs`，业务逻辑零改动）**：
  - `S7.Net` → `HslCommunication.Profinet.Siemens.SiemensS7Net`（`SiemensPLCS.S300`），
    删除 `S7.Net.dll` 引用；HSL 从 `ThirdParty/kaleidoscope/Kaleidoscope/libs/` 引用（离线可编译）。
  - 连接：`ConnectTimeOut/ReceiveTimeOut` 取配置的 `ConnectTimeoutMs`（**真实 TCP 连接超时**，
    不再有 S7.Net `Open()` 卡 21s 的问题）；Rack/Slot 钳到 byte；建连前调
    `Kaleidoscope.Utils.HslAuthorization.EnsureRegistered()`（幂等，授权文件 `hsl.dat` 放 exe 同目录）。
  - **HSL 的读写不抛异常、只返回 `OperateResult`**：新增 `WriteBytesNoLock/ReadFirstByte`
    统一把失败转成 `Exception`，复用原 `WriteCycle` 的 catch → 断连标记 → 指数退避重连链路
    （与 S7.Net 时代失败语义完全一致，上层一行未改）。
  - 地址改为 HSL 语法 `DB{n}.DBB{offset}`（原 `DataType.DataBlock` 参数不复存在）。
  - HSL 无 `IsConnected` 属性：用 `_connected` 标志维护（建连成功置 true，读写失败/关闭置 false）。
  - **业务红线全部保留**：Boolean 首字节 `0x01`、Barcode 22 字节截断 18 位、Result 大端 Word、
    `Read_ready` 三拍握手 15s 兜底、DB1 8432 越界防御、Aggregate NG 优先、`BeginPiece` 新件重置。
  - `ClosePlcNoLock` 改 `ConnectClose()` + `Dispose()`（并置 `_connected=false`），半死连接异常一律吞掉。
- **引入 `ThirdParty/kaleidoscope`（git submodule + `ProjectReference`）**：
  - `.gitmodules` 记录子模块；`IrisVision.csproj` 以 `ProjectReference`
    （`{11111111-2222-3333-4444-555555555555}`）引用 `Kaleidoscope.csproj`；
    `HslCommunication.dll`/`System.Data.SQLite.dll` 直接 HintPath 到库内 `libs/`。
  - **首次拉代码必须 `git submodule update --init`**，否则 HintPath 找不到文件、构建失败。
  - 复用范围仅两处：`Kaleidoscope.Utils.HslAuthorization`（HSL 授权）、
    `Kaleidoscope.Stores.KxSqliteStore`（报表写线程）；**业务强相关逻辑不进库**（用户明确要求）。
- **本地数据报表（新增 `Services/ReportService.cs` + `Views/ReportForm.cs`）**：
  - 新增配置段 `report`（`Models/AppConfig.cs` 的 `ReportConfig`）：
    `enabled`（默认 true）、`dbPath`（默认 `Config/report.db`，相对 exe 目录；可填绝对路径）、
    `keepDays`（默认 90，0=永不清理）。
  - 存储两级表：`piece_report`（SN/型号/开始结束时间/**上相机结果/下相机结果/总结果**/点位数/
    OK 数/NG 数/耗时）+ `station_report`（所在件/SN/相机/点位/程序号/结果/耗时/**归档图片路径**/时间）。
    结果编码与 PLC/MES 一致：0=无、1=OK、2=NG。
  - **协调器接入**（`ProductionCoordinator`）：`BeginPiece`（每轮扫码请求=一件，与 S7 Aggregate
    同一件边界）、`SetSerial`（`DeliverSerialNumber` 收口，人工补录自动更正）、
    `AddStation`（`DoCameraShot` 的 `finally` 必记一条，失败路径也留痕）、`FinishPiece`（下一件/
    关窗/热更自动结算）。所有调用都只入队（微秒级），异常吞掉只记日志——**报表故障不影响生产**。
  - **报表窗口**（【选项】→ 数据报表…）：按时间范围 + SN 关键字查件级；选中件自动加载点位明细；
    结果列 OK 绿/NG 红；**双击明细行打开归档图片**；导出 CSV（UTF-8 BOM，件级+明细宽表）；
    非 UI 线程查库（`Task.Run` + `BeginInvoke`，不卡界面）。
  - 过期清理：启动 30 秒后首次、之后每 24 小时删 `keepDays` 前的记录（后台线程，Solo 独占事务）。
- **修日志文件互相锁死（V2.18.2 血泪）**：`Utils/LogHelper` 静态构造把
  `Kaleidoscope.Utils.LogHelper.LogAction` 接管到本项目日志。**原因**：库默认日志用**常驻
  StreamWriter** 打开 `{BaseDirectory}\Logs\运行日志_yyyyMMdd.log`——与本项目写的是同一个文件，
  库一写日志就长期占住文件，本项目后续写日志被拒（现场表现：日志断更），外部工具读日志也
  IOException（自动化冒烟实测）。接管后库日志不再落盘、统一转发进本项目日志。
- **依赖与发布**：
  - csproj 新增 `hsl.dat` 拷贝（`Resources/hsl.dat` → exe 同目录，缺失时构建跳过、程序受限版运行）、
    `SQLite.Interop.dll` x64/x86 两个目录拷贝（混合模式程序集运行时按位数加载）。
  - `build-obfuscated.ps1` 补齐 `HslCommunication.dll` / `Kaleidoscope.dll` /
    `System.Data.SQLite.dll` / `x64|x86\SQLite.Interop.dll` / `hsl.dat`，删除 `S7.Net.dll`；
    打包 zip 加入以上文件与两个 interop 目录。
  - `.gitignore` 新增 `hsl.dat`（商业授权码不入库）与 `Config/*.db`、`*.db-wal`、`*.db-shm`
    （运行时报表库不入库）。
- **自动化测试沉淀**：TestRunner 新增 ㉔ 组（报表建库/件级汇总 NG 优先/点位明细/异步写入/
  未启用 no-op/时间过滤，临时目录测完自删）；UiProbe 新增 ⑦ 组（报表窗构造、未启用提示、
  表格列数、未启用查询不崩）；tests.ps1 编译引用补三个新 dll。

### 为什么改 S7 底层（S7.Net → HSL）

S7.Net 的 `Plc.Open()` **不提供连接超时参数**，底层 TCP 连不上时按系统默认（可长达 21s）。
本服务是 200ms 周期的后台写线程，一次建连卡住就会拖住整轮写、断线重连节拍变慢；
HSL 的 `ConnectTimeOut` 是真实生效的连接超时（本工程取配置值，默认 3000ms），
且 HSL 已在 kaleidoscope 库中长期使用、授权与封装都是现成的——换成它是"零新增依赖 + 真实超时"。

### 为什么用 SQLite + 库的写线程（不用 CSV/日志）

现场要按 SN、时间查，还要"件 → 点位"关联，CSV 做不到；SQLite 单文件、免安装、断电事务安全。
但**直接在主流程里写库会拖慢拍照/握手节拍**，故复用库的 `KxSqliteStore`：业务线程只 `Enqueue`
（微秒级），唯一写线程批量事务落库（WAL + 连库独立连接），磁盘慢/库损坏只影响报表自身。

### 优化点

- **MES 点表不改也能排查**：MES 仍只收整件总结果（S7 DB1 W4214）；上下相机分结论、逐点位明细、
  图片路径全在本地，客户不扩展点表也不影响追溯。
- **失败点位也留痕**：`AddStation` 在 `finally` 里调用，判定失败/取图失败/换代放弃都记一条 NG，
  报表明细条数 = 实际收到的拍照请求数，不会"少点位还看不出来"。
- **上报节拍零影响**：报表全部异步入队；S7 侧仍是"采集更新内存缓存、后台 200ms 批量写"，
  两条通路都不在网络/磁盘 IO 上阻塞协调器轮询线程。
- **结果口径唯一**：报表判定直接用写 PLC 结果寄存器的同一个 `code` 值，避免"报表说 OK、PLC 判 NG"
  两套口径打架。

## V2.18.1（2026-12-01）S7 结果发送粒度可配（整件汇总 / 分点位）+ 修"新条码带旧判定"缺陷

> 现场提出：一台相机有多个拍照点位（U171 上 20 + 下 4），上位机是"拍一个点位出一个 OK/NG"，
> 而 **MES 点表里 Result 只有一个 Word（W4214），没有"第 N 个点位"的维度**——那"一个工件
> 该往 MES 发几条"就必须由现场按 MES 的统计口径决定，不能写死。故做成配置项
> `s7Relay.resultMode` 二选一，设置页【S7 中转配置…】弹窗里有下拉可直接选。
> 同时修掉 V2.18.0 的一个缺陷：**新件扫码时会把"上一件的旧判定"当成新件结果发给 MES**。

### 改动范围

- **新增配置项 `s7Relay.resultMode`**（`Models/AppConfig.cs` 的 `S7RelayConfig.ResultMode`，
  取值收口在新增的 `S7ResultModes` 类）：
  - `Aggregate`（**默认**）：**整件汇总**——所有点位拍完后只发 **一条**，任一点位 NG 则整件 NG
    （**NG 优先**，后续 OK 绝不抹掉前面的 NG）。MES 看到"一件产品一条记录"，良率统计准确。
  - `PerStation`：**分点位**——每个点位判定后立即发一条（同 SN 多条、后写覆盖前写），
    保持 V2.18.0 的原有行为。
  - 空/非法值由 `S7ResultModes.Normalize` 一律归一成 `Aggregate`（json 手改脏值不会让流程走偏）。
- **新增配置项 `s7Relay.aggregateIdleMs`**（默认 3000，仅 Aggregate 生效）：整件空闲超时兜底。
  PLC 未必每个点位都发请求（点位被禁用、操作员中断、某点位失败后停线），光靠"凑满点位数"
  可能永远等不到；距最后一个点位结果超过本值仍无新点位，就按已攒到的结果结算（NG 优先仍成立），
  **保证 MES 一定能收到本件数据**。小于 500 由 `ApplyDefaults` 钳回 3000。
- **`S7RelayService` 新增 `BeginPiece(int stationCount)`**：协调器每轮扫码请求到达时调用，
  重置整件汇总状态（`_aggNg/_aggShot/_aggTarget/_result`）并置 `_resultReady=false`。
  **这是修缺陷的关键**——详见下方"为什么必须这么做"。
- **`S7RelayService.SetResult` 按 `ResultMode` 分两种语义**：PerStation 立即写 `_result` 并置
  `_resultReady`；Aggregate 只累加统计（`_aggShot+1`、出现 NG 置 `_aggNg`），凑满 `_aggTarget`
  才结算成 1/2。异常值（非 1）一律按 NG 归一，绝不把脏值当 OK。
- **`S7RelayService.WriteCycle` 新增两道保护**：
  ① `resultReady==false` 时**不写 Result**（新件刚开始判定还没出，写出去就是"新条码 + 0/旧判定"脏数据）；
  ② 每轮先跑 `TrySettleAggregateByTimeout()` 做空闲超时兜底结算。
- **`FullRewriteNoLock`（重连后全量重写）同步收紧**：判定未出时不写 Result，
  避免把 DB1 里"上一件已发出去的结果"覆盖成 0 导致 MES 误判。
- **`ProductionCoordinator` 新增 `CountActiveStations()`** 并在 `BeginScanChannel` 里调
  `_s7.BeginPiece(CountActiveStations())`。点位数口径 = 当前型号窗口↔点位映射里
  **"有点位且窗口启用"的条目数**——空窗口/禁用点位不会拍，算进分母会导致永远凑不满、
  本件结果永远发不出去；映射表异常时回退 `DisplayConfig.WindowCountFor`，且至少为 1。
- **`S7RelayConfigForm` 弹窗新增两个控件**：【结果发送】下拉（整件汇总 / 分点位）+
  【整件空闲超时(ms)】数字框（选分点位时自动置灰，防现场以为它也管分点位模式）；
  窗体高度 470→510。编辑副本/取消不影响原配置的纪律不变。
- **`ConfigStore.ApplyDefaults`** 补 `resultMode` 归一与 `aggregateIdleMs` 钳制。

### 为什么必须修"新条码带旧判定"（V2.18.0 缺陷）

V2.18.0 里 `SetSerialNumber` 只更新 `_serial`，**不动 `_result`**。新件扫码时 SN 变了、
`_result` 还是**上一件**的 1/2，后台线程的 `HasPendingChange` 立刻判定"有变化"→ 给 MES 发一条
**"新条码 + 上一件判定"**的错误记录。这个缺陷与点位粒度无关，两种模式都会中招；
V2.18.1 用 `BeginPiece` 在新件开始时清 `_result`、置 `_resultReady=false` 一并根治。

### 优化点

- **NG 优先而非后到覆盖**：Aggregate 模式下 `_aggNg` 一旦为 true 就不再回退，
  "第 1 个点位 NG、后面全 OK"也能正确判整件 NG（V2.18.0 的逐点位覆盖会让前面的 NG 被抹掉）。
- **两条独立的兜底**：凑满点位数 → 立即结算；凑不满 → 空闲超时结算。二者都不依赖 PLC 发满请求，
  MES 不会"一件都收不到"。
- **零额外网络开销**：聚合在内存里做（`_stateLock` 保护的几个字段），
  不增加 S7 写入次数——反而比逐点位发**减少**了写入与握手轮次（一件只写一次）。
- **界面自解释**：下拉 ToolTip 明确写出"选分点位时 MES 只能看到最后写入的那个点位，
  中间点位的 NG 会被后续 OK 覆盖；要逐点位留痕必须 MES 方扩展点表"——避免现场误选后查不出原因。

### 测试（同步沉淀进 irisvision-test）

- `TestRunner.cs` ㉓ 组新增 ⑩~⑮ 共 30 余条：默认值与归一规则、JSON 键名与往返、
  `ApplyDefaults` 归一/钳制、**Aggregate 核心语义**（新件不发→凑满结算→NG 优先→新件清旧判定→
  点位数未知只等超时）、**PerStation 语义**（逐点位立即出结果、异常值归一成 NG）、
  未启用时 `BeginPiece` 不改变状态。
- `UiProbe.cs` ④ 组新增：弹窗存在【结果发送】下拉、有 2 项、默认选中索引 0（整件汇总）、
  预载 `PerStation` 时落到索引 1、空闲超时预载正确。
- 全部验证通过：构建 Debug 零 error → 回归用例全通过 → UI 交互回归全通过 → 两轮冒烟通过。

## V2.18.0（2026-12-01）S7-300 / MES 中转上线 + 去掉向汇川 PLC 写 SN

> 现场主控 PLC 是汇川，客户 MES 只提供西门子（SIDirect / S7）和三菱驱动，**没有汇川驱动**。
> 故增加一台 S7-300 做**协议中转站**：`汇川 → 上位机 → S7-300(DB1) → MES`。
> 施工依据：`docs/S7-300_MES中转_上位机二次开发指南.md`（V1.3，现场已建成 DB1 并验证连接）。
> 同时按用户明确要求**去掉"向汇川 PLC 写入 SN"的逻辑**（SN 改由 S7-300 中转交给 MES）。

### 改动范围

- **新增 S7 中转服务**（`IrisVision/Services/S7RelayService.cs`）：把本件 SN、判定结果、心跳
  按固定偏移写进 S7-300 的 DB1，客户 MES 只读 DB1（MES 点表不改，仅连接 Slot 1→2）。
  - **采集与写入解耦**（指南 6.3）：业务侧只调 `SetSerialNumber`/`SetResult` 更新内存缓存
    （微秒级返回），后台定时线程按 `WriteIntervalMs`（默认 200ms）批量写 S7；
    写失败只记日志、下一周期重试，**绝不影响汇川扫码/相机/握手节拍**（UI/协调器禁 IO 红线）。
  - **单例连接 + 指数退避重连**（指南 6.1）：1s→2s→4s→8s…上限 30s；
    连上即"全量重写一次 DB1"，把断线期间丢的状态补齐。
  - **Boolean 写法（指南 4.2.2 最容易写错的一处）**：统一写"首字节 `0x01` + 次字节 `0x00`"，
    **绝不写 `{0x00,0x01}`（Word=1）**——S7 是大端，Word=1 存成 `{0x00,0x01}`、首字节是 0，
    MES 若取首字节就永远读到 False。`{0x01,0x00}` 是 Word=256（非零）+ 首字节 1，
    "取首字节"与"取整个 Word 非零"两种判定都能过（零成本保险）。
  - **Barcord 按 S7 String 写 22 字节**（指南 4.3/7.4）：`[0]=最大长度(固定 20)`、
    `[1]=实际长度`、`[2..21]=ASCII`；**硬截断到 18 位**（指南 4.4：19 位起会覆盖 Result，
    超长记 WARN 留痕）。
  - **Result 按大端 Word 写 2 字节**（指南 7.5）：OK=1 → `{0x00,0x01}`、NG=2 → `{0x00,0x02}`，
    与本项目汇川结果寄存器 40004/40005/40006 的 1=OK、2=NG 编码完全一致；
    **不用 `BitConverter.GetBytes`**（小端会写反）。
  - **Read_ready 三拍握手**（指南 5.3）：新数据先落 DB1 → 再置 Read_ready=1 → MES 读完后写
    COMPLETE=1 → 上位机读到 COMPLETE 才清 Read_ready；另加 **15 秒超时兜底**
    （MES 停机时强制清，防后续所有件卡在握手里）。
  - **只读不写 MES 拥有的点位**（指南 7.3 注意 1）：`MES_heartbeat`/`COMPLETE` 由 MES 写，
    上位机只读取，绝不覆盖（避免与 MES 打架）。
  - **DB1 越界防御**：所有写入前校验 `offset+len ≤ 8432`（`Array[0..8431]`），越界只告警一次并跳过，
    防配置填错导致每 200ms 抛一次 "Address out of range" 刷屏。
- **新增配置段 `s7Relay`**（`Models/AppConfig.cs` 的 `S7RelayConfig`）：启用开关、S7 IP、
  CPU 类型、Rack/Slot、DB 块号、连接超时、写入周期、心跳周期、条码最大长度，
  以及 **6 个信号的字节偏移全部可配**。
  【为什么偏移都可配】指南 4.2/8.2 明确说"MES 的 `W4200` 究竟是**字索引**（→8400）还是
  **字节偏移**（→4200）**尚未实测**"，默认按最可能的字索引填（8400/8402/8404/8406/8408/8428）；
  现场按 8.2 的"持续翻转法"判定后**改配置即可，不用改代码重发版本**。
- **去掉向汇川 PLC 写 SN（用户明确要求）**：
  - `SnRouteConfig.Target` 默认值 `Plc` → **`Off`**；`SerialNumberTargets.Normalize()` 的
    回落值（空串/null/非法值）同样改为 `Off`，并新增 `SerialNumberTargets.Off` 常量。
  - `DeliverSerialNumber` 按新口径分流：`Off`（默认）**既不写汇川 SN 区、也不上传 MES**
    （汇川 SN 区保持不动）；`Plc`/`Mes` 仍保留、显式配才走——**写 PLC 的代码一行未删**，
    现场日后若又要写汇川，改 `sn.target=Plc` 即可恢复（用户选择"保留代码，只默认不写"）。
  - `DeliverSerialNumber` 内**无条件**调 `_s7.SetSerialNumber(serial)`：S7 中转是"MES 拿 SN"
    的正式通路，与 `sn.target` 解耦（无论 target 是什么都写 S7）。
  - `DoCameraShot` 的"判定即写"处**同步**调 `_s7.SetResult(code)`：与写汇川结果同一处收口，
    避免漏发；两条通路互不影响（S7 慢/断网都不影响汇川握手）。
- **设置页入口**：PLC 区新增【S7 中转配置…】按钮（`btnS7Config`，位置 600,139），
  打开 `S7RelayConfigForm` 弹窗按三组编辑（连接参数 / 时间参数 / DB1 偏移）；
  按钮悬停提示带**当前配置摘要**（一眼核对连的是哪台 S7、偏移是多少）。
  "SN 传往"下拉由 2 项扩到 **3 项**（`不写汇川（走 S7 中转）` / `写 PLC 寄存器` / `上传 MES`），
  索引↔配置值映射统一走 `SnTargetValueToIndex`/`SnTargetIndexToValue`（禁止各写一套）。
- **新增弹窗** `Views/S7RelayConfigForm.cs` + `.Designer.cs`：外观对齐 LoginForm/ModelIndexEditForm
  （蓝横幅 + 白底 + 蓝主按钮）；**编辑副本深拷贝**，取消不影响原配置（同 WindowPointForm 红线）；
  确定前校验"启用时 IP 非空"+"条码长度 ≤18"（后者会覆盖 Result，属硬约束）。
- **生命周期**：`S7RelayService` 归 MainForm 所有（`BuildServices` 创建 + `Start()`，
  `FormClosing`/`ApplyRuntimeConfig` 释放），与 `PlcService`/`MesService` 同级；
  切型号只重建协调器、本服务复用同一实例（`_s7Relay` 随协调器构造传入）。
- **离线依赖**：`libs/S7.Net.dll`（NuGet **S7netplus 0.12.0**，net452 目标、**无外部依赖**，
  与 NModbus/Newtonsoft 同一"拷 dll 进 libs 再引用"策略，离线可编译）；csproj 加 `<Reference>`；
  `packages.config` 同步登记；`build-obfuscated.ps1` 补拷/补打包 `S7.Net.dll`（否则发布版缺依赖）。

### 为什么这么改

- **协议壁垒**：客户 MES 只有西门子/三菱驱动，汇川 PLC 无法直连 MES。加 S7-300 做缓冲区是
  成本最低的方案——**S7-300 不参与生产控制**，上位机写它不会影响汇川设备和产线运行。
- **为什么默认 `Off` 而不是删掉写 PLC 的代码**：用户要求"去掉向汇川 PLC 写入 SN 的逻辑"，
  但现场若日后恢复需求，删代码就要重新开发。改默认值 = 行为上"不写"，代码仍可配置恢复，
  风险最低（用户明确选择"保留代码，只默认不写"）。
- **为什么偏移做成配置项**：指南 8.2 反复强调地址语义"尚未实测、不能拿旧截图当证据"。
  写死偏移一旦实测是字节偏移，就要改代码重发版本到现场；做成配置项后现场改 json/弹窗即可。
- **为什么 Boolean 必须按首字节写**：这是指南里唯一标注"最容易写错"的点——
  写成 Word=1 会让 MES 心跳永远 False，且现象像"网络问题"，排查极耗时。

### 验证

- 构建：MSBuild Debug / Release **零 error**。
- 回归用例：**新增 ㉓ 组 45 条**（配置默认值/JSON 键名/DB1 偏移边界/Boolean 写法/条码截断/
  服务生命周期），⑨⑰ 两组随默认方向翻转为 `Off` 并重写断言。
- UI 交互回归：**新增 5 条**（设置页 S7 按钮存在 + 弹窗预载 IP/Slot/心跳偏移），
  SN 去向下拉由 2 项改 3 项、断言全部对齐。
- `irisvision-test` skill 全绿：构建 + 回归用例 + UI 交互 + 两轮进程冒烟。
- 混淆发布：`build-obfuscated.ps1` 全流程通过（含 S7.Net.dll 打包与启动冒烟）。

### 现场落地须知

- **DB1 必须是 `Array[0..8431] of Byte`（8432 字节）、下界为 0**，否则所有偏移错位（指南 4.1/4.6）。
- **S7-300 的 Slot 必须是 2**（填 1 会报 Configuration Error；现场已实测改 2 后 MES 变 `Good`）。
- **地址语义必须按指南 8.2 实测**：用"持续翻转法"盯 MES 的 `PLC_heartbit` 是否跟着跳；
  若一直 0 而 Timestamp 在走，把 6 个偏移从 8400/8402/… 改成 4200/4201/…（字节偏移）再试。
- **开工第一件事：把现场残留的 8400=111、4200=222 清零**（指南 8.2.6）——MES 正在轮询，
  会把这些值当真实数据。
- **条码长度必须 ≤18 位**：19 位起会覆盖 Result（指南 4.4）；现场条码若固定 19~20 位，
  需与 MES 方协商把 Result 改到 `W4230`，不能靠上位机绕过。
- ⚠️ **旧配置不会自动改方向**：默认值只对"没有 `sn` 段的配置"生效。
  现场机器若 `Config\appconfig.json` 里**显式写着 `"target": "Plc"`**（V2.17.3 期间保存过的），
  升级后**仍会继续写汇川 SN 区**——需二选一：
  ① **界面（推荐）**：登录管理员 →【系统设置】→"SN 传往"选【不写汇川（走 S7 中转）】→【保存】（热生效免重启）；
  ② **改配置**：把 `sn.target` 改成 `"Off"`（或整段删掉走代码默认值）→ 重启上位机。

## V2.17.3（2026-11-14）SN 传给 PLC：默认路由改回 Plc（现场"PLC 读不到扫码信息"根治）

> 现场反馈"PLC 现在需要我把扫码信息传给它，之前好像是没有传"。核查后确认：写 PLC 的代码
> **V2.15.17 就有了**（`40013~40024`），但**默认被开关挡在门外**——`sn.target` 默认 `Mes`，
> 而现场 `sn.mesUrl` 未配置 → `MesService` 首行即 return，**SN 哪儿也没去**（PLC 读该区恒为全 0）。
> 本次把默认方向改回 `Plc`，现场**不做任何配置**即可把 SN 写给 PLC。

### 改动范围

- **默认路由（核心）**：`SnRouteConfig.Target` 默认值 `Mes` → `Plc`；`SerialNumberTargets.Normalize()` 的回落值（空串/null/非法值）`Mes` → `Plc`——即"配置缺失或被手改脏"一律走 PLC，不再走那条实际发不出包的 MES 路（`IrisVision/Models/AppConfig.cs`）。
- **语义保持**：仍是**二选一互斥**（`Plc` 写 40013~40024 不传 MES / `Mes` 传 MES 不写 PLC 区），未改成"双传"（用户明确选择保持二选一，MES 暂不启用）；40004 结果 1/2 握手、人工补录覆盖流程**一行未动**。
- **补日志（现场可自证）**：`PlcService.WriteSerialNumber` 原来**一行日志都没有**，现场无法判断"到底写没写"。现每次写必记一条——写入成功 `SN 已写入 PLC SN 区：xxx（D13 起 12 个寄存器 = 协议 40013~40024，每寄存器 2 字符高字节在前）`、清零场景 `SN 区已清零：本件无有效 SN`、从站未就绪 WARN `PLC 从站未就绪（DataStore 未就绪），SN 未写入 PLC SN 区……`、越界写失败 WARN `SN 写入 PLC SN 区失败（地址越界或 DataStore 异常）`。
- **写成功判定修正**：`WriteLocalMulti` 由 `void` 改为返回 `bool`（原先吞掉越界异常 → 会"谎报已写入"），三个调用点（`WriteProductModel`/`WriteSerialNumber`/`ResetResultRegisters`）不受影响。
- **运行时配置**：`bin\Debug\Config\appconfig.json` 的 `sn.target` 改为 `"Plc"`。

### 设置页入口恢复（同批改动）

- **为什么恢复**：V2.15.20 删界面是因为"客户说改纯配置变量"，但结果是**每台现场机器都得手改 `appconfig.json`**，漏改一台就漏一台（本次现场问题的根因正是默认 Mes + URL 空）。有界面入口后，管理员在系统设置里点两下即可，全场一致。
- **界面**：设置窗体 PLC 区行尾加"SN 传往"下拉（`写 PLC 寄存器` / `上传 MES`，二选一）、显示窗口行尾加"MES 地址"框。
- **交互**：选【写 PLC 寄存器】时 MES 地址框与标签**自动置灰**（二者互斥，防"填了地址以为会发"）；悬停气泡写清两条去向的协议后果与"40004 握手不受影响"。
- **映射收口**：下拉索引 ↔ 配置值统一走 `SettingsForm.SnTargetValueToIndex` / `SnTargetIndexToValue` 两个方法（加载与保存共用，禁止各写一套字符串比较）；脏值兜底落 Plc。
- **生效方式**：点【保存】→ `SettingsForm.OnSave` 回写 `_cfg.Sn` → `ConfigStore.Save` 写盘 → `MainForm.ApplyRuntimeConfig` **重建协调器与 MES 服务** → 热生效，**无需重启软件**。
- **双语**：下拉项与标签纳入 `ApplyLanguage`（改 `Items` 会重置 `SelectedIndex`，刷新时先记索引、改完再恢复——否则切语言会把用户刚选的去向清掉）。
- **权限**：系统设置需管理员登录才可进入，SN 去向属通讯关键配置，权限层级不变。

### 测试

- **回归用例（+2 条，共 614 条）**：`.opencode\skills\irisvision-test\scripts\TestRunner.cs`——⑨ 组断言随默认方向翻转（`Normalize(null/空串/垃圾值/BOTH)` → `Plc`；`SnRouteConfig.Target` 默认 → `Plc`；`ApplyDefaults` 脏值归一 → `Plc`）；⑰ 组**新增两条核心回归**（防默认回落值被改回去）：`默认配置(不填Target)即写PLC SN区`、`默认配置_MES为null不崩(不误走MES)`，原 `null配置兜底Mes（区全0）` 改为 `null配置兜底Plc（写入SN区）`。
- **UI 交互回归（+11 条，共 91 条）**：`.opencode\skills\irisvision-test\scripts\UiProbe.cs` 新增 `⑥ 设置窗体 SN 去向` 组——下拉项数=2、默认 target=Plc→选中第 0 项、选 Plc 时地址框置灰、切 Mes 时解禁、保存写回 `target`/`mesUrl`、`target=Mes` 打开即选中第 1 项且地址回填、脏值兜底落 Plc 且保存后归一。
- **界面实拍**：DocShot harness 重拍 `docs/images/settings.png`（11 张全 PASS，像素校验通过），目检确认"SN 传往"下拉显示完整不截断、MES 地址框在选【写 PLC 寄存器】时正确置灰；其余 4 张重拍仅有运行时抖动（状态灯/示例路径），比对像素后恢复原版，diff 只留真变的那张。

### 为什么这么改

- **根因是"默认方向"而不是"功能缺失"**：`WriteSerialNumber` 一直可用，只是 `sn.target` 默认值
  把调用挡在 `WritesPlc(target)` 之外；而 `Mes` 那条路因 `mesUrl` 空**一个包都发不出去**——
  两个默认值叠加，结果就是"SN 哪儿也没去"。改默认方向即可解决，不需要新增功能。
- **改默认 + 恢复界面，双保险**：光改默认只能覆盖"没配过 sn 段"的机器；现场那些**已经写着
  `"target": "Mes"`** 的旧配置仍需改——有界面入口后，管理员在系统设置里改一次即可，
  不再依赖"谁记得去翻 json"。
- **日志是排查前提**：本次现场问题之所以拖到现在，正是因为写入路径没有日志、无法自证。
  补上后，下一次同类问题看日志一行即可定位。

### 验证

- 构建：MSBuild Debug **零 error**（`IrisVision -> bin\Debug\IrisVision.exe`）。
- 回归用例：**614 条全通过**（原 612 + 新增 2），其中 ⑨/⑰ 两组 SN 路由相关断言逐条核对 PASS。
- UI 交互回归：**91 条全通过**（原 80 + 新增 11，新组"⑥ 设置窗体 SN 去向"全 PASS）。
- 进程级冒烟：**两轮全通过**（进程存活 + "PLC 从站监听已启动" / "上电初始化" 日志命中）。
- 界面实拍：DocShot harness 重拍 `docs/images/settings.png`（11 张全 PASS，像素校验通过），
  目检确认"SN 传往"下拉显示完整不截断、MES 地址框在选【写 PLC 寄存器】时正确置灰。
- 文档同步：`docs/IrisVision.md`（§5.2/§5.5 寄存器表 + 版本演进）、`docs/MES对接说明.md`、
  `docs/上位机PLC通信接口定义文档.md`（给 PLC 工程师：地址/编码/读取方式**均不变**，
  仅上位机默认行为由"默认不写"改为"默认写入"，§2.5 开头已加说明与"读到全 0 时的排查顺序"）、
  `docs/光阑视界客户技术手册.md`、`README.md`、`AGENTS.md`。

### 现场落地须知

- **现场机器有两种改法，任选其一**：
  ① **界面（推荐）**：登录管理员 →【系统设置】→ PLC 区行尾"SN 传往"选【写 PLC 寄存器】
  →【保存】（写盘 + 热生效，无需重启）；
  ② **改配置文件**：现场 exe 同级 `Config\appconfig.json` 的 `sn.target` 手动改为 `"Plc"`
  （或直接删掉整个 `sn` 段，走代码默认值）→ 重启上位机。
  ⚠️ 已存在的旧配置文件里显式写着 `"target": "Mes"` 的机器**不会自动改**——必须走 ① 或 ②。
- **SN 容量 24 字符**：`plc.scanSerialNumberLen` 默认 12 个寄存器 = 24 字符，超长截断并记 WARN，
  需与 PLC 侧读取长度对齐。
- **MES 后续接入**：客户 MES 协议定稿后，在系统设置里把"SN 传往"选【上传 MES】+ 填 MES 地址即可
  （届时 SN 不写 PLC 区，二者互斥；若 PLC 与 MES 都要，需另做"双传"改造）。

## V2.17.2（2026-10-31）README 全文重写（对齐 V2.15.21 后点位现状 + 图片资产重拍）

> 纯文档改动，产品代码零变化；README 是对外门户，按图文标准流程整体重排并修正过时数字。

### 改动范围

- **事实修正**：① 型号点位表过时数字——旧 README/AGENTS 写"U171=24、Z121=29"，
  实为 V2.15.21 现场更新后 **U171=上17+下4=21、Z121=上18+下3=21**（源 `CameraConfig.DefaultCameras()` 预置表），
  自适应铺排 3×7=21 格恰好占满；"4×7=28 格尾 4 空"的旧铺排描述删除。
  ② 回归用例数 137 条（V2.15.18 时点）→ **612 条 + 80 条 UI 交互**（CHANGELOG V2.17.1 验证段口径）。
  ③ 账号默认密码明文（admin123/dev123）撤出对外文档，改"初始密码由交付人当面提供"（安全纪律）。
- **结构重排**：顶部居中头 + 徽章行（版本/框架/语言/平台/测试 5 枚）；新增"界面速览"11 图
  2 列图墙（README 引 `docs/images/…`）；构建/验证/激活/发布四条命令合并进"快速开始"代码块；
  去掉"30 秒看懂"与"业务流详细版"两处重复的一轮生产描述，合并为一节 + 三拍握手时序图。
- **图片资产重拍**：11 张旧截图为 21 点位旧 UI 时代产物（V2.16.6 DocShot 批次），
  用 `IrisVision\tools\DocShot\` harness 重跑换图为当前 UI 口径
  （标题栏已带 V2.17【选项】下拉；harness 像素校验 11 张全 PASS，产品代码零改动）。
- **AGENTS.md 同步**：`U171=24、Z121=29` 错数修正为 21/21（防后续 AI 会话被旧数字带偏）。

### 为什么这么改

README 是第一次见到项目的人的对外门户；过时数字（24/28 格）与代码真值（21 点位）冲突
会让对接方按错的方向配点位；图与代码不符违反"演示截图必须真实链路驱动"纪律；
默认密码不该写进对外文档（该细节留在内部手册与交付流程）。

### 验证

- check_readme.py RESULT: OK（0 NG）；img_inventory.py RESULT: OK（11/11 图引用一致，无死链）。

## V2.17.1（2026-09-18）选项下拉改真按钮列表（对齐 AgingTestSystem 口径）

> V2.17.0 的 ContextMenuStrip 方案（`cmsAbout` + `AboutMenuColors`）上线前推翻：
> 用户要的是"3 个按钮的样式"，与 AgingTestSystem【关于】下拉（无边框窗体＋真 Button
> 列表，选项字体/尺寸与主按钮同源）对齐风格。

### 改动范围

- **下拉实现**：删 `cmsAbout`/`miLanguage`/`miTheme`/`miLicense` + `AboutMenuColors`
  （`ProfessionalColorTable` 染色方案一并删除）；新增 `ShowDropdownPopup`
  （移植 AgingTestSystem `ShowDropdownPopup` 口径：无边框 Form＋TableLayoutPanel＋
  真 Button 列表；选项蓝底白字/字体（微软雅黑9）与【选项】按钮一致；
  `AutoScaleMode.None`＋`MinimumSize(1,1)` 破 136px 最小跟踪宽度；
  点选项/失焦/Esc 关窗，`FormClosed` 解绑＋`Dispose` 防泄漏；
  适配点：本项目原生按钮直接读色，不走 ThemeManager）。
  宽度与那边不同：**选项宽恒＝按钮宽（88，用户要求对齐，harness 实拍验收），
  文本再长也不撑开**——`ComputePopupItemSize` 纯函数（`public static` 供用例直调）
  只留高下限＋非法钳制；三项文本去前缀只留目标名（`English`/`深色`/`软件授权`，
  双语），此前"语言：English"在 88 宽里被挤成两行（harness 实拍抓获）。
  加长文本前先跑 AboutProbe harness 看裁字（见方法注释）。
- **文本策略**：下拉三项每次打开现拼（点一下去哪一目了然），切语言/切主题不再同步
  菜单文字——`RefreshThemeButtonText` 删除（V2.16.3 的"两条路径都要刷"在此终结），
  `ApplyLanguage`/`ApplyTheme` 只管主界面。
- **回归锁**：`TestRunner` 新增㉒分组 11 条（宽恒等/高下限/撑高/非法钳制/真实文本装得下）。
- **授权窗收尾**：hint 去掉"也可双击 tools/auto_activate.bat 一键激活"第二句（只留主流程），
  窗高 348→320（hint 高56→36＋按钮上移20）；`StatusText`＋激活成功状态双语
  （英文界面不再说中文，默认中文既有断言不变）；英文布局"Activation Code:"标签
  加宽＋输入框右让（harness 中英双版实拍无裁字）。

### 验证

- 跑 `irisvision-test` skill 全绿：构建 + 回归 612/612 + UI 交互 80/80 + 两轮进程冒烟。

## V2.17.0（2026-09-18）软件授权激活（与 AgingTestSystem/HJVision 同源，同一套工具/脚本通用）

> 参考 AgingTestSystem 落一套软件授权：算法逐字节一致，同一套《获取激活码》工具零改动通用；
> 主界面标题栏新增【选项】下拉按钮（语言切换/主题切换/软件授权），原来两个独立切换按钮收进菜单。

### 改动范围

- **算法层**：新增 `Services/SoftwareActivation.cs`（与 AgingTestSystem `SoftwareActivation`
  逐字节同源：Encrypt=MD5 前 15 字节 hex；设备ID码=Encrypt(ID+"A")/设备码=Encrypt(ID+"1")
  /30天码=Encrypt(设备码+"30")/永久码=Encrypt(设备码+"ALL")；计数格 0..839、768 分界；
  设备码恒 "1" 照抄不修）。两处 kernel32 P/Invoke 按本项目混淆红线显式写
  `EntryPoint="..."`（行为不变，混淆后不 DllNotFound）；csproj 新增 `System.Management`
  框架引用（WMI 读 CPU 号，离线可编译）。
- **界面**：新增 `Views/ActivationForm`（业务+Designer 双文件，原生 WinForms，外观对齐
  LoginForm：蓝横幅+白面板+蓝主按钮；设备ID/设备码只读+激活码可输+状态行；对不上静默，
  `ActivatedSuccessfully` 供主窗付费即恢复）；主窗标题栏新增【选项】按钮
  （三项：语言/主题/软件授权，文本双语；V2.17.1 起下拉改真按钮列表详见上节）；
  V2.15.1/V2.16.2 的语言/主题独立按钮删除（逻辑原样抽成 `ToggleLanguage()`/`ToggleTheme()`）。
- **主窗授权链路**：`EnsureIniTemplate()` 启动补空模板 + 1 小时 `LicenseTimer`（挂 components
  随窗体释放；启动不立即检查）；新设备/过期弹框 + 置灰【系统设置】按钮（=
  AgingTestSystem 置灰用户权限入口），不阻断启动、不拦生产；【选项】菜单永不置灰
  （否则进不去授权=死锁）；激活窗输对码关闭后重查状态即时解灰，不用重启。
- **一键激活脚本**：新增 `tools/auto_activate.ps1`（UTF-8 with BOM）/`.bat`/`.py` 三件套
  （与 AgingTestSystem 同逻辑，产品名换光阑视界 IrisVision；公式/写盘/回读校验一字不动；
  另补 `NoPause` 双击不闪退：ps1 原声明了该开关但从未使用）；`.gitignore` 加
  `MainSetting.ini` + 备份（运行时授权，跟机器，绝不入库）。
- **回归锁**：`TestRunner` 新增㉑分组 62 条（Encrypt RFC1321 标准向量/公式关系/激活比对/
  计数格/综合判定/文案/付费即恢复/ini 隔离往返）；`UiProbe` 新增⑤分组 10 条（激活窗
  只构造不 Show：回填/只读/错码静默/未成功位）。

### 为什么这么改

- 现场多台工控机需要"跟机器"的轻保护（调试期防程序被随意拷贝走），AgingTestSystem
  的 MD5 授权已跑顺（同一套《获取激活码》工具管两个产品），直接同源落地最省事，
  不自创第二套算法（两套算法=两套工具=每次签发翻车）。
- 语言/主题两个独立按钮 + 新增的授权入口会让标题栏挤 4 个按钮，收进"选项"菜单后
  右侧只剩【系统设置】【选项】，操作员日常只点前者，心智负担更小。
- 无启动闸/不拦生产是铁律：授权只管"配不配改配置"，绝不能因为没激活让产线停下来
  （PLC 轮询/相机/扫码照跑，每小时提醒一次）。

### 验证

- 三路同口径实测一致（本机 CPU=178BFBFF00860F01）：C# `Encrypt` 反射调用 vs
  `auto_activate.py --dry-run` vs `auto_activate.ps1 -DryRun`，设备码/设备ID码/
  30天码/永久码四码一字不差。
- 跑 `irisvision-test` skill 全绿：构建 + 回归 601/601 + UI 交互 80/80 + 两轮进程冒烟。

## V2.16.9（2026-09-17）工程彻底更名 IrisVision（此前 CommandCenter，不兼容旧名）

> 仓库已更名 `IrisVision`（远端 `lq700212/IrisVision.git`），工程侧同步彻底更名：
> 内层工程目录 / csproj / slnx / 命名空间 / exe / 互斥名 / 配置路径 / skill / 主文档文件名
> 统一为 `IrisVision`。项目未上线，旧名无兼容保留。

### 改动范围

- **文件目录**：`CommandCenter/` → `IrisVision/`、`CommandCenter.csproj` → `IrisVision.csproj`、
  `CommandCenter.slnx` → `IrisVision.slnx`、`docs/CommandCenter.md` → `docs/IrisVision.md`、
  `.opencode/skills/commandcenter-test/` → `.opencode/skills/irisvision-test/`（git mv，保持历史）。
- **代码**：`RootNamespace/AssemblyName` → `IrisVision`；全部 `namespace/usings/typeof/SkipNamespace`
  `CommandCenter.*` → `IrisVision.*`；单实例互斥 `IrisVision_SingleInstance`；
  记住密码目录 `%LOCALAPPDATA%\IrisVision\`；`obfuscar.xml` 的 `Module/SkipNamespace` 同步。
- **脚本与测试**：`build-obfuscated.ps1`（构建/混淆/冒烟/打包全链路 exe 与 zip 名）、
  `tools/Create-DesktopShortcut.ps1`（自动查找三路径）、`tools/DocShot/*.cs`、
  skill 下 `build/tests/uitests/smoke/check-branding/run-all.ps1` 与 `TestRunner.cs/UiProbe.cs`
  全部同步新路径与新 exe 名。
- **文档约定更新**：README/AGENTS/docs 主文档删除 V2.16.5“exe/命名空间不变”旧红线，
  改为“统一为 IrisVision”新约定；V2.16.5 历史小节内的旧名已随批量替换统一为新名。

### 为什么这么改

- 仓库名与工程名不一致（仓库 `IrisVision`、工程仍 `CommandCenter`），新人开工先迷路；
  品牌显示名 V2.16.5 已是光阑视界 IrisVision，工程名不跟进则 exe/文档/脚本三处各叫各的。
- 项目未上线、无现场旧部署可兼容，长痛不如短痛，一次改彻底比长期双名并存更省事。

### 验证

- `CommandCenter/commandcenter` 全仓库 grep 零残留（新版本记录本条解释性提及除外）。
- 跑 `irisvision-test` skill 全绿：构建 + 回归用例 + 两轮进程冒烟。

## V2.16.8（2026-09-17）培训配图与真机对版 + RealShot 真进程实拍管线

> 现场反馈配图与真实软件颜色风格有差异：A/B 定位到"harness 弹窗恒为 classic 边框，
> 真机为主题边框"；新建 RealShot 真进程驱动重拍 8 张对话框 + 三 PDF 同步更新。
> 附带一次自动化事故复盘（见"为什么"）。产品代码零改动。

### 改动范围

- **根因（像素级实测）**：客户区像素级一致（登录框同为 380×256、同色），只差 OS 边框：
  harness 全部门窗外框恒小 10×10（classic 3px 边框），真机为主题 8px 边框。
  manifest/视觉样式 API/子系统/config/模态与否逐项对照排除，均不是根因；
  经验结论：harness 直 new 的窗不要深究，直接用真进程拍。
- **新建 `IrisVision/tools/DocShot/RealShot.cs`**：另起真实 exe，用 Win32 消息像用户一样
  开全部门窗（只开窗截图 + 取消，绝不点保存/删除/启动类真动作），8 张一次拍齐；
  登录框 user/pass 按坐标排序一次填对；补录框/登录框预填演示内容再拍。
- **管线分工固化**：静态对话框一律真进程实拍（RealShot）；无硬件演不出的动态态
  （主界面 OK/NG）才走 DocShot harness。`docs/images/` 8 张全换，三 PDF 重转。
- **README 配图说明同步"真进程实拍"**。

### 为什么这么改

- 文档图边框与真机对不上，操作员一眼看出"不是同一个软件"，手册信任度打折。
- **自动化事故复盘**：RealShot V1 用 `SendMessage(BM_CLICK)` 点按钮——SendMessage 是同步的，
  按钮一弹模态框发送线程就卡死，现场每个弹窗都得用户手工关。V2 铁律：
  开窗点击一律 `PostMessage` + WaitTitle，发送线程永不阻塞；配套看门狗（只关非目标小弹窗）、
  FAIL 当场截全屏、单实例预检、全英文日志、finally 验退。V2 重跑 8/8 全绿、干净退出、
  零人工干预。

### 优化点

- A/B 方法固定：真机跑稳同手法抓一张，与 harness 图分区 diff（本轮主界面 mean<10 达标）；
  对话框对版后主界面残留文本光栅噪音正常看不见，不追。

## V2.16.7（2026-09-17）文档清理 + README 图文并茂（一并提交 V2.16.6 三份手册）

> 删过时冗余文档 3 项；README 开头换成"新人 30 秒看懂 + 界面导览"，不了解的人
> 看图即懂是什么。V2.16.6 三份培训手册及配图 harness 上次未单独提交，本次一并入库。
> 产品代码零改动。

### 改动范围

- **删除**：`docs/使用说明/`（6 份旧 docx 手册，被 V2.16.6 三份制替代）/
  `docs/CameraId审查报告.md`（V2.13.11 一次性审查过程稿，结论已落地）/
  `docs/相机响应错位修复方案.md`（V2.14.34 过程稿，结论已并入主文档第四部分
  "应答-指令匹配与残留排空"）。协议类文档（PLC 接口/MES 对接/通讯范式）与
  CHANGELOG 历史记录不动。
- **README 图文并茂**：标题区换本地实拍主图（旧外链图下线）+ 三角色手册入口表 +
  "30 秒看懂一轮生产" + "界面导览"三图（空闲/系统设置/点位配置）；原业务流节
  更名"详细版"与新人导览区分深浅。

### 为什么这么改

- docs 下过程稿与旧 word 手册跟新手册内容重叠，新人分不清看哪份；README 原开头
  全是术语和 ASCII 图，外人看不懂软件是干什么的。

### 优化点

- `check_docs.py` 全绿；现 docs 仅剩主文档 + MES/PLC/范式 + 三份手册 + 配图，
  无过程稿、无重复入口。

## V2.16.6（2026-09-17）培训文档三份制：操作员/客户技术/内部手册 + 实拍配图

> 旧 `docs/上位机操作说明书(.md/_EN.md)` 无图说明书退役，换成带真实截图的三份培训手册
> （操作员版 / 客户技术版 / 内部版，各含同名 PDF）。产品代码零改动。

### 改动范围

- **三份新手册（`docs/光阑视界*.md` + 同名 pdf）**：操作员版（开机/生产流程/报警处置/
  点检禁忌，大白话）/ 客户技术版（换型/点位程序配置/存图/MES 联调自助闭环/排障，
  给方法不给实现）/ 内部版（权限矩阵含开发者账号/账号全流程/工艺 8 条/技术实现篇
  职责边界-关键机制-改动红线/交付清单）。演示数据图注明"演示图片"。
- **实拍 harness（`IrisVision/tools/DocShot/`）**：`DocShot.cs` 独立编译直连真实窗体，
  11 张 PNG（主界面空闲/OK/NG + 8 对话框）一次跑完；主界面完成态走生产路径
  （演示 jpeg 经 `LoadThumbnailSafe` 真实解码 → `OnInspectionFinished` 真实刷图计数）；
  看门狗 + 非空校验（`distinct>=12 && dark>=15`，MetricProbe 实测校准）+
  Logs 备份还原；`check_docs.py` 一键核验 + `md_to_pdf.py`（Edge 无头打印）沉淀同目录。
- **旧文档删除**：`docs/上位机操作说明书.md`/`_EN.md`（被三份制替代，无保留意义；
  协议类文档永删不得，本次未动）；README 文档中心表同步三份新手册。

### 为什么这么改

- 旧说明书无图：按钮名、状态文字、数字无证据，现场对不上号；三份制按读者分层
  （操作员/客户技术/内部），权限与敏感信息各归其位（客户/操作员版无 dev 账号，
  密码只给初始值并要求首登修改）。

### 优化点

- `check_docs.py` 全绿（无截断/无锚点/图片 11 对 11/三 PDF 均 >50KB/无 html 残留/
  对外版禁词干净）；改了界面重跑 DocShot 即换图；产品代码零改动，不跑回归。

## V2.16.5（2026-09-17）品牌更名光阑视界 IrisVision + 全套图标替换

> 软件中文名"光阑视界"、英文名"IrisVision"：exe / 桌面快捷方式 / 任务栏 / 标题栏图标统一替换，
> 窗口标题与程序集显示名同步更名（exe 文件名 `IrisVision.exe`、命名空间、单实例互斥名一律不变）。

### 改动范围

- **图标单一来源（`IrisVision/Resources/`，位置不变、只接线）**：`app.png`（1600px 源图）重制
  `app.ico`（16/24/32/48/64/128/256 共 7 层，小图标独立层、标题栏/任务栏不糊）；csproj 新增
  `<ApplicationIcon>Resources\app.ico</ApplicationIcon>`——exe 文件图标 / 资源管理器 /
  桌面快捷方式 / 任务栏（运行中 + 固定）四处自动取它，无需逐处配图。
- **标题栏图标显式设置（新增 `Utils/AppIcon.cs` + 9 个窗体各 2 行）**：`AppIcon.Get()` 取"自己 exe
  的内嵌主图标"（`Icon.ExtractAssociatedIcon`，进程缓存单例；VS 设计时返回 null 不污染设计器；
  失败返回 null 绝不拖累启动），MainForm/SettingsForm/WindowPointForm/DirTreeEditForm/
  DeveloperModeForm/LoginForm/SerialInputForm/ScannerFailForm/ModelIndexEditForm 在构造里
  `InitializeComponent()` 后赋值（全屏承载窗 `ShowInTaskbar=false` 不需设）。
- **品牌更名（只改显示名）**：`AssemblyTitle/FileDescription`="光阑视界 IrisVision"、
  `AssemblyProduct`="IrisVision"；主窗体标题 `I18n.T("光阑视界", "IrisVision")`
  （中文界面显中文名、英文界面显英文名）；已有部署/脚本/文档里的 exe 引用零改动。
- **桌面快捷方式一键脚本（新增 `IrisVision/tools/Create-DesktopShortcut.ps1`）**：桌面建
  "光阑视界 IrisVision.lnk"（目标按 混淆版→Release→Debug 自动找，可 `-ExePath` 显式指定，
  `IconLocation=exe,0` 取内嵌图标，UTF-8 with BOM）。
- **测试沉淀（`.opencode/skills/irisvision-test/`）**：新增 `scripts/check-branding.ps1`
  （ico 七层齐全 + csproj 接线 + exe 产品名/中文说明 + 内嵌图标可提取），由 `build.ps1`
  在产出 exe 后自动调用，断裂即 BUILD-FAIL；另用一次性 harness 验证真实 `new MainForm()`
  的 `Icon` 非空且标题为光阑视界（[BRAND-PROBE-OK]，脚本已删）。

### 为什么这么改

- 此前 `Resources/app.ico/app.png` 已放好但 csproj 从未引用（缺 `ApplicationIcon`），
  exe/快捷方式/任务栏全是 WinForms 默认图标；4 个 resx 里的 `Icon1` 只是模板占位、
  各窗体从未真正设图标——属于"资源放了、线没接"。
- 任务栏/快捷方式图标天然取 exe 图标，不必逐处配图；标题栏则须每个窗体显式设
  （`AppIcon` 统一收口，避免 9 处各写一套取法；禁止按文件路径读 Resources，
  现场部署目录里没有它）。

### 优化点

- `run-all` 全绿（构建 + 品牌检查 + 回归用例 + 70 条 UI 交互 + 两轮冒烟）；图标编译进 exe 本体，
  现场部署不需多拷资源文件；混淆只改托管元数据、原生图标资源不受影响，混淆版图标同样生效。

## V2.16.4（2026-09-10）全面测试补强：538 + 70 条用例 + 修颜色回退真 bug

> 目标 0BUG，对全仓库做纯逻辑覆盖率审查：两路并行审出约 70 个未覆盖缺口，
> 按"协议/存图/判定 > 配置迁移 > 交互显示"风险排序全部补进自动化 skill。

### 改动范围

- **修复真 bug（`Models/AppConfig.cs` `ColorFromName`）**：`display.okColorName/ngColorName`
  配错（非法名/空串）时，旧判据 `Color.FromName(name).IsEmpty` 拦不住——Framework 下
  `FromName("xxx")` 返回"有名但 ARGB=0"的透明黑（`IsEmpty=false`，`IsNamedColor` 也是 true），
  徽标拿透明色自绘形同隐身。改判 `IsKnownColor || IsSystemColor`（只有颜色表里真有的
  Green/Red 等才采用），配错即回默认绿/红、绝不隐身。回归用例⑳组锚死非法/空/null 三态。
- **修复脏配置写 D0（`Services/PlcService.cs` `WriteScanResult` 加零地址守卫）**：
  协议地址从 D1 起、没有 D0，但 `WriteScanResult` 是全仓库唯一没有 `addr>0` 守卫的写入——
  `scanResultAddress` 被手改成 0 时每次扫码都往 `DataStore[0]` 写 1/2（污染 D0），且真正的
  40004 永远没值（PLC 死等，现象与通讯断开无异）。加与 `WriteCameraResult`/
  `ResetResultRegisters`（该处早已有守卫）同语义的守卫，三处一致；正常配置（=4）行为零变化。
  回归用例⑰组翻转为"D0 不变 + 地址 4 照写"双断言。
- **修复停止位带空格静默配错（`Services/ScannerService.cs` `StopBitsFromString` 加 Trim）**：
  手改 json 把 `stopBits` 写成 `" 2 "`（带空格）时旧实现按"非法值"静默回落 One，与
  `ParityFromName` 的容忍风格不对齐——串口枪帧格式对错位后收码乱码/收不到且零日志，
  极易误判成硬件故障。先 Trim 再匹配；非法值仍回落 One（旧配置兼容）。用例⑲组期望已翻转。
- **测试沉淀（`.opencode/skills/irisvision-test/`，137 → 538 + 70 条）**：
  - `TestRunner.cs` 新增 ⑫~⑳ 组（纯逻辑/服务层，无需设备）：⑫ 相机判定 `ParseResult`
    全分支（详细任一 NG 即 NG/标准逐位/`OkChar` 定制/触发计数）；⑬ 指令校验无设备防御
    （`SetOutputFormat` 形状/`SwitchProgram`/`ReadProgramNo`/`SendTrigger`/`TriggerAndRead`）；
    ⑭ 存图模板与路径（`RenderTemplate` 全占位符/`RenderSubDirsToSegments` 拆段丢盘符去重/
    `Sanitize`/`NormalizeDir`）；⑮ 存图文件链路（`FindLatestPair` 同主名配对/
    `DeleteSourceFile`/归档命名/`SaveImage` 重名 `_2`/清理日期判定与盘根放弃，临时目录 harness）；
    ⑯ 协调器纯函数（`CameraLabel`/`CameraIdFor`/`IndexOfCamera`/`FindProgram`/
    `IsWindowEnabled`/`IsTcpImage`/`FtpDirFor`/`SetManualSerial`/`IsNewerThanTrigger`/
    `TryResolveActiveWindow` 唯一反查/扫码重试计数/动态磨合期）；⑰ SN 分流与 PLC 分支
    （`DeliverSerialNumber` 三态/`ResolveModelIndex`/`len` 钳位/零地址跳过/站号透传；
    另立锚"扫码结果地址配 0 会写 D0"，修需用户确认）；⑱ 配置迁移兜底
    （`DefaultCameras` 现场锚点/补号三遍/顺序修复/映射对齐/型号双向/目录归一/布局边界/
    小驼峰键名）；⑲ 扫码串口 TCP 约定（停止位/校验/`SendTrigger` 三态/默认全字段）；
    ⑳ 杂项（占位符中英互逆/徽标开关/出厂账号/MES 在途上限与空 URL/`AppTheme` 剩余分支/
    `I18n` 事件）。
  - `UiProbe.cs` 新增 ②③④ 组（真实窗体，21 → 70 条）：② 窗口点位编辑（`SwapCells`
    点位互换 + 禁用跟随/`HighlightFor` 三态优先级/`ClonePoints`/`CloneTable` 深拷贝/
    相机型号单向联动/`FlushProgramGrid` 去重排序）；③ 型号配置窗（预载/深拷贝隔离/
    确定写回/`DeleteRows` 优先勾选）；④ 补录/异常弹窗（构造预填/失败文本显隐/
    `MuteToday`/读到真码自动关闭，V2.14.48 首覆盖）。
  - 探针规范：显示态（`Visible`）断言必须 `Show` 后做——未 Show 窗体的子控件读
    `Visible` 恒 false（本次实证，见 ④ 组注释）。
  - 未覆盖但说清楚的：弹窗失败校验路径（空提交/非法序号/重名）点确定会弹模态框，
    无人值守跑会阻塞，只覆盖成功路径并在用例注释注明；`MainForm` 节流/`LoginForm`
    改密规则需重型窗体 harness，暂不进自动化。

### 为什么这么改

- 审查发现"非法颜色名→透明黑"是配错即隐身的真 bug（现场手改配置即中招），必须修；
  其余 6 个 FAIL 全是"断言与实际行为的偏差"（空层 0 段/斜杠只去尾/空日期目录可删/
  `params null` 反射坑），逐个核实源码后修正断言并注释锚定，不盲改产品代码。
- 用例库随代码长大（skill 沉淀铁律）：凡可测纯逻辑全部进 `TestRunner`，控件层行为进
  `UiProbe`，`run-all` 一条命令全绿（构建 + 538 + 70 + 两轮冒烟）才算交付。

### 优化点

- 无业务行为变化（除颜色回退修回正确默认）；`run-all` 耗时仍约 35s（无设备分支全用
  127.0.0.1 闭端口短超时 + 临时目录 harness 自删，不拖节拍、不污染 Logs/配置）。

## V2.16.3（2026-09-06）修复主题按钮文本不跟随翻转

> 现场反馈：MainForm 标题栏主题按钮点了能换肤，但按钮上的字永远不变（"固定为浅色"）。

### 根因

- 主题按钮文本（目标主题名）只在 `ApplyLanguage()` 里设置；点主题按钮走的是
  `AppTheme.ThemeChanged → ApplyTheme()`（只刷配色），根本不经过 `ApplyLanguage`，
  文本自然永远停在旧值。切语言/切主题两条路径都要刷这个按钮，V2.16.2 只接了一条。

### 改动范围

- **`Views/MainForm.cs`**：新增 `RefreshThemeButtonText()`（文本=目标主题名 + 悬停提示，
  与语言按钮同策略）；`ApplyLanguage()` 与 `ApplyTheme()`（末尾）两处都调，绝不漂移。
- 验证：一次性 harness 真实 `new MainForm()`（不 Show，构造即建站与真实一致），反射调
  `ApplyTheme`/`ApplyLanguage` 断言文本双向翻转——浅色→"深色"、深色→"浅色"、
  英文深色→"Light"、构造后=配置主题对应的目标名（附带验出"重启保持"正常），5/5 通过，
  探针已删不进仓库。回归用例是纯逻辑层（够不到 MainForm 私有方法），本次不扩 TestRunner。

### 优化点

- 无行为变化，只补刷文本；`AppTheme.ApplyTo` 不碰按钮文本内容（只保白字），放末尾调安全。

## V2.16.2（2026-09-06）深色/浅色主题切换 —— 全界面跟随，按钮在标题栏语言按钮右侧

> 需求：加深色/浅色两套主题，所有 UI 界面都要支持，切换按钮放在 MainForm 标题栏中英文切换按钮的右边。

### 改动范围

- **新增 `IrisVision/Utils/AppTheme.cs`（主题管理器，与 `I18n` 对等）**：
  `Theme`（"Light"/"Dark"，默认浅色，setter 触发 `ThemeChanged`）+ `Normalize`
  （非法值回落浅色）+ `IsDark` + 配色常量（浅色=历史外观像素级保留，深色=VS 深色系）+
  `ApplyTo/ApplyOne`（递归整树上色）+ `ApplyGridTheme`（表格全套）+
  `IsSemanticColor`（OK绿/NG红/PLC黄/主按钮蓝/Green/Red/Gray/白字命中保留）。
  上色原则：只动底板/普通文字/输入框，语义色一律保留；品牌蓝横幅（对话框 `pnlHeader`）
  自动保留；图片区（PictureBox）与 OK/NG 自绘徽标跳过。
- **配置持久化（`Models/AppConfig.cs` + `Utils/ConfigStore.cs`）**：新增顶层 `Theme`
  （默认 "Light"，小驼峰 `theme` 落盘）；`ApplyDefaults` 经 `AppTheme.Normalize` 兜底
  （旧配置缺字段默认浅色、手改脏值回落浅色）；csproj 补 `Utils\AppTheme.cs` 编译项
  （老式 csproj 新文件必须显式注册，否则 CS0103）。
- **主界面（`Views/MainForm.cs` + `MainForm.Designer.cs`）**：标题栏新增主题按钮
  `btnToggleTheme`（语言按钮右侧最右，蓝底白字 88×30 同款；文本=目标主题名，
  浅色显示"深色/Dark"、深色显示"浅色/Light"，与语言按钮同策略自解释）；
  点击即切即存（`_config.Theme` 翻转 → `AppTheme.Theme` 热刷新 → `ConfigStore.Save`
  写盘，失败只告警不阻断）；`RelayoutTitleBar` 排布序列追加最右；构造同步主题 +
  末尾 `ApplyTheme()`；订阅 `ThemeChanged` 实时重刷；热更/切型号重建后补上色；
  `ApplyTheme()` 恢复矩阵/标题栏层级色（浅色像素级对齐历史）+ 状态栏默认字跟随主题
  （绿提示保留）+ 遍历窗口 `ApplyTheme()`；`OnStateChanged` 默认字色改跟随主题
  （深色下不再写死深蓝灰）；新窗口创建即上色（深色切型号不回浅）。
- **其余全部界面跟随**：`CameraDisplayControl.ApplyTheme()`（空态卡底/编号标签跟随，
  图片与徽标不动）；SettingsForm / DeveloperModeForm / LoginForm / SerialInputForm /
  ScannerFailForm / ModelIndexEditForm / DirTreeEditForm / WindowPointForm
  构造末尾各加 `ApplyTheme()`（模态打开瞬间上色一次，期间点不到主题按钮、无需订阅事件；
  WindowPointForm 上色后 `RefreshCells()` 重刷格子三态语义底）。
- **测试沉淀**：`TestRunner.cs` ③组加 Theme 默认/落盘/兼容/归一断言 + 新增 ⑪ 组
  `TestAppTheme`（归一/语义判定/切换事件/单控件上色/表格，共 31 条）；
  另用一次性 harness 真实拉起 LoginForm 等 4 对话框验证深浅两套不崩、
  蓝横幅保留、面板跟随（8/8 通过，临时探针已删，不进仓库）。

### 为什么这么改

- 夜班/暗光车间浅色刺眼，现场要深色；且"所有界面"必须一致，否则弹窗一弹回到浅色更晃眼。
- 对标语言切换的成熟路径（`I18n` 全局开关 + 常驻窗订阅 + 模态打开即刷 + 配置持久化），
  主题照抄同一套，不发明新机制；浅色像素级保留历史，老用户无感。
- WinForms 原生深色弱 + 项目离线无换肤库，自写递归上色最可靠；语义色保留是红线
  （状态灯/计数徽标/品牌蓝洗掉就看不见），收敛在 `IsSemanticColor` 一处。

### 优化点

- 一键切换、即时生效、重启保持；旧配置零迁移（缺字段默认浅色）。
- run-all 全绿：构建 + 210 回归（含新增主题用例）+ UI 交互 21 + 两轮进程冒烟。

## V2.16.1（2026-09-05）项目内 winforms-ui-debug skill 并入全局版本

### 改动范围

- 删除 `.opencode/skills/winforms-ui-debug/`（Maximized 禁缩放专项、点击双击判定、
  ComboBox 选中高亮已合并进全局技能 `winforms-ui-debug` §六〜§八）；
  `irisvision-test/SKILL.md` 中的分工引用改指全局版本。
- **为什么这么改**：四项目 UI 调试 skill 合并为同一个全局版本，防分叉；IrisVision
  的构建命令与对照窗体已收录进全局 skill 附录 A 项目档案。

### 优化点

- 无代码改动；后续 UI 调试沉淀统一回写全局 skill。
- 附带机制：AGENTS 构建节加"改构建输出同步改全局 skill 附录 A"一行（防表漂移）。

## V2.16.0（2026-09-05）发布脚本自动打包 zip ——"混淆→可上传包"全程一键化

> 需求：出发布版/混淆版时不要再一步步引导 AI，一句话（"发布/打包/出发布版/混淆版/生成可部署软件"）
> 就该直接产出可上传的部署包。

### 改动范围

- **IrisVision/build-obfuscated.ps1**（由三步升级为四步）：
  - 前三步不变：Release 构建 → Obfuscar 混淆 → 补 dll/config + 启动保活冒烟；
  - **新增第 4 步【打包上传 zip】**：版本号取最近 git tag（`git describe --tags`，去 v 前缀，
    非 git 目录取不到就用日期兜底），文件名纯 ASCII
    `bin\IrisVision_{版本号}_obfuscated.zip`（防中文文件名跨机器/网盘/上传控件乱码）；
  - 只打包固定 5 个发布文件（IrisVision.exe / .exe.config / Newtonsoft.Json.dll / NModbus.dll /
    Mapping.txt），**打包前自动删除冒烟产生的 Logs**，运行时日志/数据永不进包；
  - 逐个校验待打包文件存在，缺失即抛错中止，不产出残缺包。
- **AGENTS.md"混淆发布命令"节**：新增触发词约定——用户说"发布/出发布版/混淆版/打包上传/生成可部署
  软件"等，直接跑脚本并把上传包路径报给用户，**禁止再驱动用户一步步教流程**；产物说明补上传包路径。
- **docs/IrisVision.md 第八部分**：V2.14.31 混淆记录下文新增 V2.16.0 记录（结构、版本号来源、
  打包范围、Logs 排除）。

### 为什么这么改

之前混淆脚本只产 `bin\Obfuscated\` 目录，每次都要人工再挑文件打 zip、注意排除 Logs，过程琐碎
还容易把运行时文件混进部署包。把"打包"收进脚本后，一条命令从头到尾出可上传 zip，流程可复现、
不依赖人肉操作。

### 优化点

- 一条命令交付"可直接上传的部署包"，路径固定、命名带版本号、内容干净；
- 版本号与 git tag 自动关联，部署包与 release 版本天然对得上。

## V2.15.24（2026-09-01）扫码失败自动重试（V2.14.30 协议增强）

> 客户现场反馈：扫码枪回 ERROR 后上位机立即写 2（NG），PLC 收到 NG 就停线不动了。
> 实际 ERROR 常为瞬时读码失败（产品未停稳/角度偏/枪激光延迟），可自愈无需停线。

### 根因

V2.14.30 的"首次 ERROR 立即写 2"策略过于激进——扫码枪第一次读码失败就通知 PLC 死等人工补录，
没有给瞬时失败自愈的机会。现场枪回 ERROR 的场景远多于真读码故障，导致频繁停线。

### 改动范围

- **Services/ProductionCoordinator.cs**：
  - 新增常量 `ScanRetryMaxCount = 3`（最大重试次数）、`ScanRetryIntervalMs = 1500`（重试间隔 ms）；
  - 新增字段 `_scanRetryCount`（重试计数器）、`_lastScanRetryUtc`（上次重发时刻）；
  - `BeginScanChannel`：重置重试计数器；
  - `OnScannerFail`：首次失败不再立即设 `_serialErrorSeen = true`，改为重发 LON 触发指令重试，
    重试耗尽才置失败标志；
  - `StepScanChannel` step 0：`_serialErrorSeen` 分支注释更新（重试耗尽才触发，不再"首次 ERROR 立即写 2"）；
- **测试验证**：自动化测试 179 个用例 + 21 个 UI 交互回归 + 两轮冒烟全部通过
- **文档同步**：AGENTS.md、docs/IrisVision.md 扫码枪章节同步更新

## V2.15.23（2026-08-31）ComboBox 编辑态高亮修复 + 颜色对齐

> 用户反馈 WindowPointForm dgvPrograms 选择 ComboBox 值后，选中行高亮消失。

### 根因

DataGridViewComboBoxColumn 的编辑控件（ComboBox）在编辑时会用自己的白色背景覆盖
CellPainting 绘制的蓝色高亮，导致编辑态和选择后高亮消失。

### 改动范围

- **Views/WindowPointForm.cs**：
  - CellPainting 使用 `SystemColors.Highlight` 替代 `Color.FromArgb(0, 120, 215)`，与 SettingsForm 对齐；
  - 新增 `CellBeginEdit` 事件：编辑态设置 ComboBox 背景色为系统高亮色；
  - 新增 `CellEndEdit` 事件：编辑结束后恢复默认背景色 + `InvalidateRow` 强制重绘当前行；
- **测试验证**：自动化测试 179 个用例 + 21 个 UI 交互回归 + 两轮冒烟全部通过

## V2.15.22（2026-08-31）dgvPrograms 选中行高亮增强

> 用户反馈 WindowPointForm dgvPrograms 选中行高亮不够醒目，ComboBox 列的渲染引擎会用自己的
> 白色背景覆盖 DefaultCellStyle.SelectionBackColor，导致选中行几乎看不出高亮。

### 根因

DataGridViewComboBoxColumn 的单元格使用 ComboBox 渲染引擎画背景，会忽略 DefaultCellStyle
的 SelectionBackColor 设置，导致选中行只显示系统默认的非常淡的蓝色，与未选中行几乎无区别。

### 改动范围

- **Views/WindowPointForm.cs**：新增 `CellPainting` 事件处理程序，在所有单元格绘制之前先铺一层
  蓝色背景（`Color.FromArgb(0, 120, 215)`），确保选中行整行醒目可见；
- **Views/WindowPointForm.Designer.cs**：
  - `CellBorderStyle` 改为 `None`（移除单元格边框，让选中行蓝色更连贯）
  - `GridColor` 改为 `ControlDark`（恢复系统默认网格线颜色）
  - `DefaultCellStyle.BackColor` 改为 `SystemColors.Window`（恢复系统默认背景色）
  - `DefaultCellStyle.ForeColor` 改为 `SystemColors.ControlText`（恢复系统默认前景色）
  - `DefaultCellStyle.SelectionBackColor` 改为 `SystemColors.Highlight`（使用系统默认选中色）
  - `DefaultCellStyle.SelectionForeColor` 改为 `SystemColors.HighlightText`（使用系统默认选中字色）
  - 移除 `EnableHeadersVisualStyles = false`（恢复系统默认表头样式）
- **测试验证**：UiProbe 全部 21 个测试通过，选中行高亮醒目可见

## V2.15.21（2026-08-31）窗口/点位配置表防"改完回退"修复 + 行选中整行高亮 + 上相机映射更新 + UI 交互回归层

> 现场反馈（WindowPointForm.dgvPrograms）：① 选中映射行没有高亮，点【删除选中行】不知道删的
> 是哪行；② 改完某行相机程序号再点其它行，被改那行的程序号显示回退成"不切换"；③ 排查同构问题
> ——只改点位同样会回退（回退成点位列候选第一项=最小点位号），且切型号重建候选时已配点位
> 也会被悄悄改号。

### 根因（DataGridViewComboBoxCell 的"值无效→回退"机制）

微软文档明确：**单元格的值必须能在下拉候选（Items）里找到，找不到就判"值无效"并把单元格回退
成候选第一项**。原实现两列候选是"一个字符串 + 一堆 int"的混合类型（程序号列="不切换"字符串 +
0~127 的 int、点位列=纯 int），用户在下拉里选完提交时 DataGridView 把提交值转成了字符串"5"，
与候选里的 int 5 对不上 → 判无效 → 该单元格显示回退成候选第一项。用最小复现程序实测证实
（改程序号 5 → 显示"不切换"；改点位 6 → 显示"1"，且每次编辑都触发 DataError）。

### 改动范围

- **Views/WindowPointForm.cs + Designer**（三件套修复）：
  ① **候选与单元格值全部用字符串**：点位列/程序号列候选经 `NumText(int)`（不变文化）转文本灌入，
  `ReloadProgramGrid` 灌表也放字符串，`FlushProgramGrid` 用 `Convert.ToString`+`TryParse` 反解
  （老配置残留 int 也能吃）——提交值=候选里的同一字符串，从根上消灭"值无效"；
  ② **下拉禁手输**：`EditingControlShowing` 把编辑态下拉切成 `DropDownList`（切完还原原选中项），
  用户只能从候选里选，杜绝手输候选外文本触发回退；
  ③ **重建候选保号**：`RefillStationColumn()`（切型号/建窗体时整表重建点位列候选）末尾调
  `EnsureGridValuesInCandidates()` 把表格现有值按文本补回候选——否则 Items 一清空，"新候选没有"
  的历史值（老配置点位、手改 appconfig 的越界程序号）会被回退成候选第一项并随【确定】写进配置。
  顺带修 `FlushProgramGrid` 一个隐患：原来 `int.TryParse(progText, out program)` 失败时 out 参数
  置 0，非法文本会被悄悄解析成程序号 0（相机 P000），与"不切换"（保持当前程序）语义不同——改为
  只有 0~127 且解析成功才赋值，其余一律 -1。
- **Designer（用户诉求①）**：dgvPrograms 改 `FullRowSelect` + `MultiSelect=false` + 显式选中色
  （蓝底 0,120,215 / 白字），选中行整行高亮，删除选中行不再歧义。
- **测试沉淀（irisvision-test skill 新增 UI 交互回归层，第 3 层）**：
  - `scripts/UiProbe.cs`（新）+ `scripts/uitests.ps1`（新）+ `run-all.ps1` 挂上 `-SkipUi` 开关：
    拉起【真实 WindowPointForm】（放屏幕外）模拟用户操作，断言整行高亮、改程序号/改点位不回退、
    切型号保号、老配置异常值（点位9/程序200）原样显示、点确定写回值、全程 DataError=0，
    共 19 条（纯逻辑用例测不到控件层行为，必须真开窗体；本次映射更新后扩到 21 条，见下）；
  - `scripts/TestRunner.cs` 新增**第⑩组**（11 条）：`NumText`/`CellText`/`EnsureCandidate`
    三个纯函数反射直测（int→文本、null/空/int 兼容、候选按文本去重补值）；
  - `scripts/tests.ps1` 补 `/r:System.Windows.Forms.dll /r:System.Drawing.dll`（第⑩组用到 DataGridView）。
- **文档**：`docs/IrisVision.md` §设置页"相机程序映射"补"候选与值全字符串（防回退红线）"
  段落（机制 + 三件套 + 测试锚点索引）。
- **上相机默认"点位→程序号"映射更新（现场最新定稿）**：`Models/AppConfig.cs` `DefaultCameras()`
  上相机两张型号表整体替换——**U171 由点位 1~20 缩为 1~17**（17 条：1→0、2→1、3~6→2、7→3、
  8→5、9→6、10→8、11→9、12/13/15/16→10、14→11、17→12），**Z121 由点位 1~26 缩为 1~18**
  （18 条：1→13、2→14、3→28、4→15、5→16、6→18、7→19、8→20、9/10→21、11→23、12→19、
  13→24、14→25、15/16→26、17/18→27）；下相机两张表不动。窗口总数联动变化：U171=上17+下4=21 窗、
  Z121=上18+下3=21 窗（原 24/29 窗）——`WindowCountFor`/`ResolveLayout` 自动按点位表重算，
  无代码改动。同步：`bin\Debug\Config\appconfig.json` 上相机两张表（现场已有配置必须一并更新，
  否则运行时读旧表）；`TestRunner.cs` 第⑤⑥组断言（24→21 窗、20→17 条、点位14→11）；
  文档/注释里的旧窗口数与旧映射描述（AGENTS.md、README、docs/IrisVision.md §2.3/§7）。

### 验证

- 全量源码离线编译通过（0 error，含 Program.cs 全部 38 个 .cs）；
- **UiProbe 19/19 全绿**（真实 exe）；TestRunner 159+11 条用例除第④组外全过——第④组 10 条失败
  经最小复现定位为**本次临时验证环境（dotnet SDK10 编译器把无 BOM UTF-8 中文字面量按 GBK 误读）
  的假象**：用真实 MSBuild 产出的 IrisVision.exe 直测 `IsIgnoredScanText` 全部正确（真实
  工具链 = VS MSBuild + tests.ps1 的 `/codepage:65001`，不受影响），产品代码无改动、无需处理。
- **映射更新复验（本次）**：映射探针 40 条逐条核对新表全 PASS；TestRunner **179/179 全绿**
  （第⑤⑥组断言已同步到新映射：U171=21 窗/17 条/点位14→11、Z121=21 窗）；UiProbe 扩到
  **21/21 全绿**（新增"点击第2行后 SelectedRows=第2行整行高亮 + 其它行不高亮"两条行为锚点；
  注：FullRowSelect 下 SelectedCells 只含当前单元格，判整行高亮必须看 SelectedRows——这是
  测试层踩到的判定陷阱，已写进探针注释）。

## V2.15.20（2026-08-30）SN 去向改二选一（默认传 MES）+ 删除设置页 SN 去向选项 + 新增 MES 对接文档

> 需求：① 整理一份 MES 对接文档（对接要点 + 协议定稿后代码改哪里），后续对接用；
> ② 删掉系统设置里 V2.15.19 加的 SN 去向 4 个控件（"SN 传往"下拉、"MES 地址"框），
> SN 去向改回**纯配置变量控制**（appconfig.json 的 `sn` 段），且由三选简化为**二选一**
> （Mes / Plc，去掉"都传"），**默认传 MES**。

### 改动范围

- **配置（Models/AppConfig.cs）**：`SerialNumberTargets` 删 `Both` 常量，二选一
  （`Mes`/`Plc` 互斥）；**默认目标从 `Plc` 改为 `Mes`**——`SnRouteConfig.Target` 默认值、
  `Normalize` 空/非法值回落方向同步改 Mes；`WritesPlc/SendsMes` 改为按二选一显式判定。
  类注释写明配置方式（json 手改 `sn.target`，无界面入口，重启生效）与文档指引。
- **设置页（Views/SettingsForm.cs + Designer）**：删除 V2.15.19 的 4 个控件
  （`lblSnTarget/cmbSnTarget/lblMesUrl/txtMesUrl`）及全部相关逻辑（LoadFromConfig 加载、
  OnSave 回写、`PopulateSnTargetItems()`、ApplyLanguage 双语、悬停提示）；两处 ASCII
  布局图还原并注明"V2.15.20 起删除、SN 去向纯配置变量控制"。
- **注释清理**：ProductionCoordinator（DeliverSerialNumber 三选→二选一叙述、3 处调用点
  "target=Plc/Both"改"target=Plc"、字段注释）、MesService 头部注释与 WARN 文案
  （"请在系统设置里填"→"请在 appconfig.json 的 sn.mesUrl 里配"——界面没这入口了）、
  ConfigStore 兜底注释、MainForm 两处注释。
- **MES 对接文档（docs/MES对接说明.md，新建）**：功能定位与二选一语义、appconfig.json
  配置方法、当前占位报文格式（POST JSON `{sn,model,time}`）、运行行为（异步/尽力而为/
  防堆积/URL 缺失 WARN）、**协议定稿后代码修改位置表**（必改：MesService.BuildPayload/
  SendSerialAsync、SnRouteConfig 加字段；一般不动：DeliverSerialNumber/PLC 协议/设置页）、
  混淆与异步红线、调试验证方法（日志关键字/本地 mock MES/PLC 侧对照）、相关文件索引。
- **测试沉淀（TestRunner.cs 第⑨组）**：断言随语义更新——Normalize 脏值/废弃值
  （"BOTH"）回落 Mes、默认 Target=Mes、二值互斥判定、脏值按 Mes 判定、ApplyDefaults
  归一脏 target→Mes、往返用 target=Plc 验证、新增 `sn.target` JSON 键名断言。

### 为什么这么设计（要点）

- **默认 Mes**：按用户最新口径——客户后续 SN 交给 MES 是主方向，缺省即目标行为；
  要回到 PLC 寄存器流程（现场联调/客户反悔）只需把 `sn.target` 配成 `"Plc"`。
- **删界面选项**：MES 方案未定稿，设置页选项反而让现场操作员面对不该他们做的决策；
  配置变量由开发/调试人员掌控，运维界面保持只有业务参数。
- **去 Both**：两头对照是设计期的验证手段，真要对照可临时手改 json 分两次跑，不值得
  为它保留一条常驻分支（删掉后 WritesPlc/SendsMes 互斥，语义更干净）。

### 文档同步

- 本文件 V2.15.20 小节；README 可配置项改二选一默认 Mes；docs/IrisVision.md
  §5.5 SN 去向规则、第一部分删设置页操作说明、第八部分版本；AGENTS.md SN 去向段更新；
  新增 docs/MES对接说明.md。

## V2.15.19（2026-08-30）SN 去向可配置（PLC 寄存器 / MES 上传 / 都传）

> 需求：客户提出后续 SN 可能改为"上位机直接传 MES、不再写 PLC 寄存器区（40013 起）"，
> 但 MES 对接方案**未最终定稿**。为两头都不堵死：把"SN 到哪去"做成系统设置里可切换的
> 三选路由，两条通路都保留——PLC 通路 = 既有寄存器写入原样不动，MES 通路 = 新增
> HTTP POST 上传服务（通用占位报文，客户协议定稿后只改报文格式，架构不再动）。

### 改动范围

- **配置（Models/AppConfig.cs）**：新增顶层 `sn` 段（`SnRouteConfig`）——`target`
  （`"Plc"` 写 PLC SN 寄存器区，默认、既有现场流程 / `"Mes"` 仅上传 MES / `"Both"`
  都发，MES 方案验证期两头对照）+ `mesUrl`（MES 接收 URL）+ `mesTimeoutMs`（上传超时，
  默认 3000）。判定规则收敛进静态类 `SerialNumberTargets`（Normalize/WritesPlc/SendsMes），
  协调器/设置页/测试三处共用不各写一套；`ConfigStore.ApplyDefaults` 对 sn 段做 null 兜底
  与 target 脏值归一（非法值回落 Plc）。**为什么独立成顶层段**：SN 去向是"扫码数据流到
  哪去"的业务路由，不是 PLC 通讯参数，不塞 PlcConfig。
- **新服务（Services/MesService.cs，新建）**：MES 上传——`SendSerialAsync(sn, model)`
  用 Task.Run 后台 HTTP POST JSON（`{sn, model, time}`，报文组装在静态 `BuildPayload`），
  **绝不阻塞协调器扫码通道**（MES 慢/断网不拖慢 40004 结果写入）；URL 未配置只 WARN 一次；
  在途计数超 10 丢弃防断网堆积；成功 INFO/失败 WARN，不做业务重试（MES 是尽力而为的数据
  上报，PLC 流程不依赖它）。HttpClient 惰性单实例（csproj 加框架自带 `System.Net.Http`
  引用，离线可编译）。**协议适配点**：客户 MES 定稿后只改 BuildPayload/发送方式。
- **分流收口（Services/ProductionCoordinator.cs）**：新增 `DeliverSerialNumber(serial)`
  唯一出口，`StepScanChannel` 四处调用点（扫码 OK 写 SN / 读码失败清 0 / 超时清 0 /
  人工补录写 SN）全部改走它。target=Plc/Both 时 PLC 写入照旧（含传 "" 整区清 0 防旧件
  残留语义），且仍保证"SN 先于结果落地"；target=Mes 时不再写 40013~ SN 区；MES 上传
  只在拿到有效 SN 时发（空 SN 清 0 是 PLC 语义，MES 无"空 SN"上报概念）。**扫码结果
  40004 的 1/2 握手与补录覆盖流程完全不变**。协调器构造尾部新增可选参数
  `snRoute/mes`（null 时按 Plc 兜底，不影响 PLC 流程）；PlcService 零改动。
- **生命周期（Views/MainForm.cs）**：`BuildServices` 创建 `_mes = new MesService(_config.Sn)`
  并传给协调器；切型号只重建协调器、`_mes` 复用同一实例；热更（ApplyRuntimeConfig）与
  关窗（FormClosing）显式 Dispose `_mes`（与 PlcService 同级归主窗体所有）。
- **设置页（Views/SettingsForm.cs + Designer）**：PLC 区行尾新增"SN 传往"下拉
  （`cmbSnTarget`：PLC 寄存器 / MES 上传 / 都传），显示窗口行尾新增"MES 地址"输入框
  （`txtMesUrl`）；加载/保存/双语（I18n.T 含下拉项文案刷新）与悬停提示齐全；两处
  ASCII 布局图同步。保存走既有链路（OnSave 改内存 → OpenSettings 写盘热生效）。
- **测试沉淀（TestRunner.cs，137→168 条）**：新增 ⑨ 组——SerialNumberTargets 三值判定
  与脏值归一、SnRouteConfig 默认值、`sn` 段小驼峰序列化键名/往返（混淆豁免红线锚点）、
  ApplyDefaults 补段与脏 target 归一、BuildPayload 字段与 null 防御、SendSerialAsync
  空 SN/空 URL 不崩不触网。run-all.ps1 全绿（构建 + 168 用例 + 两轮冒烟）。

### 为什么这么设计（要点）

- **默认 `target="Plc"`**：当前现场 PLC 流程是运行事实，配置缺省时行为与 V2.15.18
  完全一致；切 MES/都传只动一个下拉。
- **MES 异步**：SN 传 MES 不参与 PLC 握手，HTTP 再快也不能让它挡在 40004 写结果前面
  （同"判定即写"哲学）；上传失败只记日志——丢的是对账数据，不是控制信号。
- **都传（Both）**：客户未定稿期间，现场可两边同时发做对照验证，确认后切成单目标，
  无需再改代码。

### 文档同步

- 本文件 V2.15.19 小节；README 可配置项补 `sn.target/mesUrl/mesTimeoutMs`；
  docs/IrisVision.md §5.5 补 SN 去向规则、第一部分补设置页操作说明、第八部分版本；
  AGENTS.md PLC 握手协议段落补 SN 去向约定。

## V2.15.18（2026-08-25）自动化测试 skill（irisvision-test）+ 修复扫码过滤前缀通配失效

> 需求：软件要求"绝对稳定"，为此建立可复用的全面验证设施——① 对 V2.15.17 改动做全面冒烟；
> ② 编写面面俱到的回归测试用例（测出 bug 即修）；③ 把冒烟与用例沉淀成脚本、封装为项目专属
> skill `.opencode/skills/irisvision-test/`，后续一键复用；④ 沉淀铁律进 AGENTS.md：
> **以后凡有新测试用例/新冒烟检查项，做完必须同步沉淀进该 skill，不许等提醒**。

### 修复的产品 bug（测试用例测出）

- **`ScanConfig.IsIgnoredScanText` 前缀通配项静默失效（V2.14.30 潜伏）**：名单按英文逗号拆分，
  而注释/文档给的示例 `"ER,*"` 自身含逗号——被拆成 `"ER"` + 孤立 `"*"` 两项后，`"*"` 前缀为空串
  永不命中，现场照文档配置 `"ER,*"` 根本不过滤 `ER,READ,00` 这类状态文本。
  修复（AppConfig.IsIgnoredScanText）：拆分后把孤立的 `"*"` 并回前一项还原完整通配项
  （孤立 `*` 本就无意义、唯一来源就是被拆开的通配项，旧配置零影响）；等价简写 `"ER*"` 同样生效。

### 新增：自动化测试 skill（三层验证一条命令）

```powershell
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1"
```

- **构建层** `build.ps1`：MSBuild Debug 零 error 且产出 exe。
- **用例层** `tests.ps1` + `TestRunner.cs`：137 条回归用例，覆盖 8 组——① SN/型号 ASCII 寄存器打包
  （V2.15.17 协议编码核心，含截断/补 0/空串/非 ASCII）；② PLC 从站读写往返（真实建站 502 → 写 SN/
  型号/结果 → 读回校验 → 上电清零 → Dispose 安全；502 被占自动降级注入 DataStore 兜底）；
  ③ 配置模型默认值/新旧 json 兼容/ApplyDefaults 兜底（含 V2.15.17 新字段旧 json 缺省回落 13/12）；
  ④ 扫码错误文本过滤（精确/大小写/前缀通配修复点/多分隔符）；⑤ 窗口布局统一模型（自适应形状/
  手填钳位补行/默认铺排空窗口/孤儿映射防御）；⑥ 点位→程序号映射（型号表命中/回退默认/-1 边界）；
  ⑦ 密码哈希锚点 + DPAPI 记住密码往返；⑧ I18n 双语切换。TestRunner 经 Roslyn csc 编译到
  `bin\Debug\cc_test_runner.exe` 运行（依赖 dll/Logs 目录天然正确），跑完自动删除 runner；
  **红线：禁止调 `ConfigStore.Load()/Save()`**（会覆盖开发机现有配置），配置测试只走内存序列化往返。
- **冒烟层** `smoke.ps1`：启动真实 exe 两轮（防"首启正常二启崩"），验存活 + 当日日志含
  "PLC 从站监听已启动"/"上电初始化"关键字。
- 任一层失败非零退出并打印"期望=…实际=…"；**禁止盲改断言变绿**——本次 137 条首轮跑出 6 FAIL，
  甄别为"4 条断言错 + 1 个真 bug（上文修复）+ 1 条样本笔误"，真 bug 修代码、其余修断言。

### 过程中踩的坑（已固化成约定，见 AGENTS.md）

- skill 下 `.ps1` 含中文必须存 **UTF-8 with BOM**：Windows PowerShell 5.1 对无 BOM 文件按 GBK
  解析，中文注释直接把语法搅碎（本轮实测：脚本内容被当文本回显）；
- 脚本内仓库根 = `$PSScriptRoot` 向上四级（scripts→irisvision-test→skills→.opencode→根）。

### 文档同步

- `AGENTS.md`：新增"自动化测试 skill"节（用法/三层设计/沉淀铁律/编码红线）+ 关键文件导航表加一行；
- `docs/IrisVision.md` 第八部分版本记录同步本条；
- `README.md` 构建/验证说明补充 skill 入口。

## V2.15.17（2026-08-25）扫码 SN 序列号写进 PLC 寄存器（SN 区 40013~40024）

> 需求：把扫码枪获取到的序列号（SN）传给 PLC——PLC 侧除了型号还要拿到本件产品的 SN。
> 传递方式与"产品名称（型号字符串）"完全同一套设定：ASCII 编码、无独立握手信号，寄存器地址
> 紧跟产品名称占用的区段往后排（型号区默认 40008~40012 → SN 区从 40013 起）。

### 改动范围

- **协议扩展（`PlcConfig` 新增两个可配置项）**：
  - `scanSerialNumberAddress`（DataStore 索引，**默认 13** = 协议 **40013**）：SN 区起始地址，
    紧随型号区 40008~40012 之后向后扩展；
  - `scanSerialNumberLen`（**默认 12** 个寄存器 = **24 字符**）：现场条码加长时调大即可，
    PLC 读取长度需与本值×2 字符对齐。
- **`PlcService`**：
  - 新增公开方法 `WriteSerialNumber(string serial)`：按与 `WriteProductModel` 完全一致的规则
    写 SN ASCII 区（每寄存器 2 字符、高字节在前、不足补 0x00、PLC 以 0x00 作结束符）；空串=
    整区清 0；超容量截断并记 WARN 日志（防"PLC 读到的 SN 缺尾"无从排查）；
  - 抽公共打包方法 `PackAsciiToRegisters`（V2.14.13 型号打包逻辑原样迁入），型号/SN 共用一份
    实现，杜绝两处各写一套漂移；
  - 新增 `_currentSerial` 缓存：每次成功写入（含清零）刷新；**从站建站成功（EnsureConnected）
    即回写缓存 SN**（与 `_currentModel` 建站即写同一套设定）——断线重建后 DataStore 全 0，
    回写保证 PLC 重连后读到的仍是最近一拍的 SN 状态；热更整体重建 PlcService 时缓存归空
    （新实例不回填旧值，写空比回填安全）；
  - `ResetResultRegisters` 上电初始化顺带把 SN 区整区清 0 + 作废缓存（防断电重启残留旧 SN 被
    当成新件误读，与结果寄存器复位同一防御思路；日志文案追加"+ SN 区"）。
- **`ProductionCoordinator.StepScanChannel` 四处写入点（顺序保证 SN 先于结果落地，PLC 读到
  结果≠0 时 SN 必已就绪）**：
  1. 扫码 OK 分支：先 `WriteSerialNumber(LatestSerialNumber)` 再写结果 1；
  2. 读码失败分支（`_serialErrorSeen`）：`WriteSerialNumber("")` 清区后再写结果 2；
  3. 等 SN 超时分支：同上清区再写结果 2；
  4. **人工补录覆盖分支（V2.14.33 死等期）**：先把补录 SN 写进 SN 区、再把结果由 2 覆盖成 1
     （PLC 读到 1 后读到的必是本件补录序列号）；日志同步注明 SN 已上报。

### 为什么这么改

- **编码/握手复用型号的既有设定**（用户明确要求"和产品名称一样的设定"）：PLC 侧无需新增任何
  等待/确认逻辑，读到 40004=1 后照读字符串即可；上位机侧也只在既有扫码推进路径上加一次写，
  不引入新状态机、不影响三拍握手节拍。
- **失败/超时清零而非保留旧值**：SN 是"每件一换"的数据，不清零会让 PLC 在本件无码时误读上一件
  的 SN；清零后"40004=1 且 SN=全 0"不可能同时出现，语义干净。
- **补录也要落 SN**：现场约定产品必须有 SN（死等补录），若只覆盖结果不写 SN，PLC 拿到的 OK 件
  会缺序列号，追溯断链。

### 优化点

- 打包逻辑收敛单实现（`PackAsciiToRegisters`），后续再加变长 ASCII 寄存器区直接复用；
- 截断告警 + 可配置长度，现场条码变化无需改代码；
- 建站即写缓存让"断线重建丢 SN"窗口归零。

### 文档同步

- `docs/IrisVision.md`：§5.2（字段清单/寄存器表/"SN 不进寄存器"旧说明反转为进寄存器）、
  §5.3（死等补录段）、§5.4（通道①流程）、§5.5 全节（总表/速查/布局图/扩展说明/SN 编码说明/
  功能码/时序图/PLC 配置要求/读 SN 示例）、第八部分版本记录；
- `docs/上位机PLC通信接口定义文档.md`（交付 PLC 工程师）：版本头、总表、分类速查、布局示意图、
  新增 §2.5 SN 编码说明、功能码范围、交互时序、异常处理、PLC 侧配置要求、§7.6 读 SN 示例、尾注日期；
- `README.md`：PLC 节寄存器表加 40013~40024 行 + 关键字段补两配置项 + 行为约定补"SN 随扫码结果走"；
- `AGENTS.md`：PLC 握手协议段补 SN 区定义与五处写入时机，PlcConfig 字段清单同步。

## V2.15.16（2026-08-20）主界面相机≥3台模式精简为纯下拉列表 + 掉线相机自动置顶

> 需求：相机数量 ≥3 台时主界面右上角只显示相机下拉列表——把列标签的相机指示灯
> （"● 相机"总状态标签）删掉；相机中途掉线时下拉列表要实时更新、把掉线的相机排在列表
> 最前面（操作员不点开列表，收起时第一项就是掉线相机，一眼可见哪台断了）；若同时多台
> 掉线则按默认排序规则、掉线的整体排在前面；全部连接时按默认顺序排列。

### 改动内容

- **≥3 台模式删掉"● 相机"总状态标签（`MainForm` 移除 `_lblCamAggregate`）**：标题栏右上角
  相机区只保留 `_cmbCamOverview` 下拉列表一个控件（`_pnlCamOverview` 容器宽度同步改为
  只装下拉框、去掉标签宽与 8px 间距偏移），布局更紧凑；悬停明细 ToolTip 从原总标签改挂到
  下拉框上，鼠标悬停下拉框仍能看每台相机"名字+IP+连/断"明细。
- **下拉项排序映射 `_camOverviewOrder`（新增字段）**：下拉项下标 i → 相机下标。列表按
  `OrderBy(IsConnected).ThenBy(下标)` 稳定排序——**掉线(false)整体排最前、连接(true)按默认
  顺序在后**；多台掉线时掉线内部仍按默认顺序，不会乱序。
- **掉线实时置顶（`RefreshCameraAggregateStatus` 重写）**：相机 `ConnectionChanged` 事件
  （掉线/重连边沿触发）→ 主窗体订阅 → `BeginInvoke` 回 UI 线程 → 重排 `_camOverviewOrder` →
  重建下拉项文本 → `SelectedIndex = 0`（收起时下拉框显示的就是第一项，有掉线即显示掉线那台，
  无需点开）→ 按最长项重算下拉框/容器宽度 → 刷新悬停明细。全部连接时自动回到默认顺序。
- **自绘圆点/文案按排序映射取相机（`CmbCamOverview_DrawItem`）**：项下标与相机下标不再相等，
  绘制圆点颜色与文案必须经 `_camOverviewOrder` 换算，否则掉线相机的红点/名字会张冠李戴。
- **宽度自适应改为遍历所有项取最长**：旧实现只量"最后一项"文本宽，排序后最后一项未必最长，
  统一遍历 `Items` 取最大宽度定下拉框/容器宽。
- **清理与语言切换同步**：`BuildCameraStatusLights` 重建时一并释放 `_lblCamAggregate`
  （已删）与 `_camOverviewOrder`；`ApplyLanguage` 删掉总标签刷新分支，≥3 台下拉文本/排序/明细
  统一走 `RefreshCameraAggregateStatus` 重建（含语言切换后"相机N"等文案刷新）。

### 优化点

- 标题栏相机区只留一个下拉框，≥3 台时右上角更干净、不再有红绿总标签占位；
- 掉线相机自动置顶 + 收起即显示第一项，操作员不点开列表即可发现哪台相机掉线；
- 实时性由既有 `ConnectionChanged` 边沿事件链路保证，掉线/重连即时刷新、无需轮询。

## V2.15.15（2026-08-20）主界面相机指示灯自适应宽度 + 相机名限长 10 截断

> 需求：相机少于 3 台时，每台相机一个独立指示灯与 PLC/扫码枪灯一起排在主界面右上角
> （从右往左一排）。相机名是自定义的（现场英文名可能很长），要求：① 灯宽自适应——名字
> 长时灯也不无限变宽、整体排布紧凑；② 每个指示灯的文本限制长度，超出用 "..." 截断，
> 文本长度限制 10、不超过 10。

### 改动内容

- **确认现状**：相机 ≥3 台时本就聚拢成"总标签 + 相机下拉"（`_lblCamAggregate` +
  `_cmbCamOverview`），不一一显示；≤2 台时每台一个独立灯，与 PLC/扫码枪灯 Dock.Right
  从右往左排成一排（历史行为）。
- **灯宽自适应（`MainForm.BuildCameraStatusLights` 的 ≤2 台分支）**：相机灯宽度由固定 96px
  改为按"● + 名字"整段文本实测宽度（`TextRenderer.MeasureText` + 左右 4px 留白）自适应——
  名字短灯窄、名字长灯宽，不再占满固定 96px 让标题栏右侧灯阵变宽。
- **相机名限长 10 截断（新增 `TruncateIndicatorText`）**：只有相机名能自定义（PLC/扫码枪名固定），
  相机名超 10 字符截断为"前 7 字符 + ..."（最终名字 ≤10），灯的圆点前缀"● "不计入限长。
  **≤2 台独立灯与 ≥3 台相机下拉列表（`CamOverviewLabel`，IP 保留）统一限长**——长英文名不把
  下拉框/灯阵撑得太宽；下拉悬停/明细、独立灯 ToolTip 仍显示完整名。
  **修复"截短没生效"（V2.15.15 补）**：`ApplyLanguage`（语言切换/热更）重设 ≤2 台相机灯文本时
  误用未截断的 `CamDisplayName`，把创建时的截断名顶回完整名——已改为同样走 `TruncateIndicatorText`
  截断；并抽取 `CamLightTipText` 共用方法（构建/热更/语言刷新三处共用），切语言时 ≤2 台灯
  ToolTip（含"已连接/断连"文案）同步刷新。
- **悬停补全（同分支）**：文本截断后名字可能不全，给每台相机灯挂 ToolTip 显示
  "完整名字 + IP + 已连接/断连"，弥补截断丢失的信息（≥3 台下拉明细同款文案风格）。
- **文档同步**：`docs/IrisVision.md` 第八部分补 V2.15.15 记录。

### 优化点

- 相机灯宽度自适应 + 名字限长后，标题栏右侧灯区紧凑、不随长名字膨胀，长英文名也不挤占
  左侧字段空间（`RelayoutTitleBar` 的 rightDockWidth 按实测宽统计，排布更精确）；
- 悬停补全完整信息，截断不影响现场看完整相机名/IP/状态；
- 仅动 ≤2 台模式相机灯渲染，≥3 台聚合模式与 PLC/扫码枪灯完全不受影响。

## V2.15.14（2026-08-20）窗口/点位配置窗体格子编号随界面语言切换

> 需求：窗口/点位配置对话框（WindowPointForm）矩阵里每个格子顶部的窗口说明标识
> （"窗口1、窗口2、窗口3…"）在英文界面下也要显示英文（"Windows 1、Windows 2、Windows 3…"），
> 而不是一直硬编码中文。**中英文不混排：英文界面显示英文、中文界面显示中文。**

### 改动内容

- **格子顶部编号随语言切换（`Views/WindowPointForm.cs` `RefreshCells`）**：普通窗口 / 禁用窗口 /
  空窗口三处格子的顶部编号标识统一走 `I18n.T` 渲染——中文界面显示 `窗口 N`、英文界面显示
  `Windows N`（英文用复数 Windows，与主界面/其它窗体保持一致）。后缀（已禁用/空窗口（无点位）/
  相机名·点位号）本就按语言渲染，同步一致。
  - 修复点：此前普通窗口的编号行是硬编码中文 `窗口 {i+1}`（英文界面也不随语言），禁用/空窗口
    英文用的是单数 `Window`，统一修正为按语言 + 复数 `Windows`。
- **解析兜底同步**：`ResolveWindowSource` 两处"解析失败兜底显示窗口编号"的文案恢复 `I18n.T`
  按语言渲染（英文 `Windows N`），与顶部编号一致。
- **提示文字同步**：`HintDefaultText`（中/英）与 `WindowPointForm.Designer.cs` 的 `lblHint`
  默认文案注明"窗口编号随界面语言显示"；类头 ASCII 布局图格子示意标注"编号随语言中/英"。
- **文档同步**：`docs/IrisVision.md` 第八部分补 V2.15.14 记录。

### 优化点

- 语言切换后编号标识同步切换、不混排，中文/英文界面各自完整可读；
- 仅动格子文本渲染，不涉及任何配置/映射/交互逻辑，风险极低。

## V2.15.13（2026-08-20）{年月日} 日期目录改点分隔（2026.08.20）+ 清理快速路径同步

> 需求：存图日期目录由中文格式"2026年08月11日"改为点分隔"2026.08.20"（年.月.日），
> 预览树与最终实际归档路径都要同步。现场按新格式区分每天的照片更直观、排序更清晰。

### 改动内容

- **渲染格式（主链路）**：`ImageStore.RenderTemplate` 的 `{年月日}` 占位符渲染格式由
  `yyyy年MM月dd日` 改为 `yyyy.MM.dd`（如 `2026.08.20`）。该方法是**全链路唯一渲染点**——
  实际归档目录（`ImageStore.SaveImageFilePair`）与预览树（`DirTreeEditForm.RefreshPreview`，
  走同一 `RenderTemplate`）同步生效，无需各层各改。
- **清理快速路径兼容**：`ImageStore.TryParseDirDate` 新增点分隔格式解析
  （`^(\d{4})\.(\d{2})\.(\d{2})$`，如 `2026.08.20`），存图定期清理（`IsDirExpired`）对新格式
  目录仍走 O(1) 快判；**历史格式 "2026年08月11日" 与紧凑 "20260811" 解析保留**——现场已存的
  旧日期目录照常被识别清理，不误删、不失效。
- **界面示例同步**：`DirTreeEditForm` 占位符 ToolTip 的 `{年月日}` 示例改为 `2026.08.20`
  （中/英文，Designer 静态文案 + ApplyLanguage 双语）。
- **文档同步**：`docs/IrisVision.md`（第一部分存图目录结构 + ⑨存图定期清理 + 第八部分 V2.15.13
  记录）、`README.md`（目录树示例）、`docs/上位机操作说明书.md`/`_EN.md`（第七章查图目录示例）、
  `AGENTS.md`（存图定期清理约定）同步点分隔说明。

### 优化点

- 日期目录名"年.月.日"点分隔：跨系统/跨语言更通用（无中文字符），文件管理器按名称排序即按日期排序；
- 只动 `{年月日}` 一个占位符，`{年}`/`{月}`/`{日}` 单独占位符、文件名模板、其它层级不受影响；
- 清理兼容三格式，历史存量目录与新格式并存期间都不误删。

## V2.15.12（2026-08-20）占位符显示同步英文（DirTreeEditForm + SettingsForm 文件名模板框）

> 需求：英文界面下，图片存储目录结构配置窗体（DirTreeEditForm）的占位符下拉（cmbPlaceholder）、
> 目录层级列表（lstLevels）、文件名规则框（txtFileNameTpl），以及系统设置窗体（SettingsForm）的
> 文件名模板框，仍显示中文占位符（{年月日}/{点位}/{相机}…），外国操作员/客户看不懂。本次把
> 这些显示内容同步成英文占位符。

### 改动内容

- **公共工具类 `Utils/PlaceholderLocalizer.cs`（新增）**：`ToDisplay`（中文→英文显示）/
  `ToStorage`（英文→中文存储）两个静态方法，统一供 DirTreeEditForm 与 SettingsForm 使用，
  禁止各层各写一套。英文占位符映射：`{年月日}`→`{Date}`、`{年}`→`{Year}`、`{月}`→`{Month}`、
  `{日}`→`{Day}`、`{点位}`→`{Station}`、`{相机}`→`{Camera}`、`{时间}`→`{Time}`
  （`{SN}`/`{OKNG}` 本就是拉丁字母，不翻译）。
- **核心契约（显示层翻译、存储层还原）**：配置存储与 `ImageStore.RenderTemplate` 渲染
  【始终用中文占位符】——英文界面只是"给人看"时翻译成英文，保存时统一还原成中文写回配置，
  绝不把英文占位符写进 appconfig.json（否则归档路径会变成字面 `{Date}` 目录的脏配置）。
- **DirTreeEditForm**：`LoadFromConfig` 层级列表/文件名框经 `ToDisplay` 载入；`AddLevel`/
  `AddLevelInsert` 默认值 `{年月日}`/`{SN}` 同步翻译（英文界面新增层级即显示 `{Date}`/`{SN}`）；
  `OnOk` 保存前经 `ToStorage` 还原；`cmbPlaceholder` 下拉项按语言重建；`RefreshPreview` 渲染前
  还原中文再交 `RenderTemplate`（预览树显示真实归档目录名，不会出现字面 `{Date}`）；`{相机}`
  示例名随语言（英文界面显示 `Upper Camera`）；英文 ToolTip 占位符写法同步英文。
- **SettingsForm**：`txtFileNameTpl` 载入经 `ToDisplay` 显示英文占位符、保存前 `ToStorage` 还原；
  "配置目录结构…"按钮的目录结构 ToolTip（`RefreshDirPreview`）同步显示英文占位符；英文 ToolTip
  占位符写法同步英文。
- **文档同步**：`docs/IrisVision.md`（第一部分存图目录说明补英文占位符段落 + 第八部分 V2.15.12
  版本记录）。

### 优化点

- 英文界面下目录结构/文件名配置不再出现中文占位符，操作员/客户可读性提升；
- 纯显示层翻译，配置文件与归档目录结构零影响，中英界面切换数据一致、旧配置（中文占位符）无需迁移；
- 占位符翻译收敛到 `PlaceholderLocalizer` 单一实现，两个窗体共用，杜绝"各层各写一套"。

## V2.15.11（2026-08-19）标题栏连接灯彻底去灰（相机/扫码枪/PLC 均无灰色态）

> 需求：主界面右上角连接指示灯不再允许"灰色"状态——启动/未判定也不该灰糊糊地占位，
> 绿=连上、红=断开就是全部语义，灰色相关代码全部删掉，不留旧兼容。

### 改动内容

- **相机灯（≤2 台独立灯）**：`BuildCameraStatusLights` 创建灯时不再写灰色 ForeColor，
  创建后立即按 `_cameras[i].IsConnected` 上色（未连=红 229,72,77、已连=绿 46,158,107），
  连接事件继续刷新。
- **相机灯（≥3 台聚合标签）**：`_lblCamAggregate` 初始灰色 ForeColor 删除；本就创建后立即
  `RefreshCameraAggregateStatus` 上色。
- **扫码枪灯**：`RefreshScannerStatus` 的"没有任何启用扫码枪 → 灰"分支改为**隐藏本灯**
  （`Visible=false`，不占 Dock 空间——`RelayoutTitleBar` 只统计 Visible 的右侧控件；
  有启用枪时恢复显示）。没有枪就没有状态可表示，不拿灰色冒充"无设备"。
- **设计器**：`MainForm.Designer.cs` 中 `lblPlcStatus`/`lblScannerStatus`/`lblCamPlaceholder`
  三处初始灰色 `ForeColor` 行全部删除（PLC 灯构造时即被 `UpdatePlcStatus` 三态上色、扫码枪灯
  构造时被 `RefreshScannerStatus` 聚合上色、占位标签运行时隐藏，灰色初始值纯属死代码）。
- **未动**：PLC 灯三态（红/黄/绿）逻辑与黄色中间态保持原样；`WindowPointForm` 下发灰的绿色
  禁用格子文字是窗口点位语义色，不属于连接灯范围。

### 优化点

- 连接灯颜色语义收敛为两色 + PLC 一个黄中间态：**绿=连上、红=断开、黄=PLC 等待主站**；
  相机/扫码枪灯不再出现"没连也没断"的灰色模糊状态，无启用扫码枪时灯直接消失。
- 全程删除 `Color.FromArgb(150,150,150)` 共 6 处（相机≤2台、聚合标签、扫码枪分支、设计器三灯）。
- **文档同步**：`docs/IrisVision.md`（第一部分标题栏说明 + 第八部分 V2.15.11 版本 + V1.12.6
  历史补注）、`docs/上位机操作说明书.md`/`_EN.md`（第八节新增"颜色速认"说明块）、
  **`docs/使用说明/` 下 4 份 docx**（中文/英文《用户使用说明（操作员手册）》第八节插入"颜色速认/
  Reading the colors"说明；中文/英文《系统设置使用说明》标题栏"连接指示灯"描述改为无灰语义 +
  无启用扫码枪时灯隐藏，**"常见问题排查（现场速查）"节同步插入"颜色速认/Reading the colors"
  说明块**，与操作手册措辞一致）全部同步。
- **文档修复（同日）**：V2.15.11 在 docx 中插入的"颜色速认"说明块经 Word 打开核实发现**嵌进了
   第八节的表格第一格**（COM 插入用 `InsertParagraphAfter`+`Next` 时落点在表格锚段尾、`Next` 误入
   表内），现象为说明文字沾在速查表"现象/Symptom"表头格内。已用 OpenXML（直接改 `document.xml`）
   将 4 份 docx（中/英操作手册 + 中/英设置指南）的说明块移出表格成为**独立正文段落**（保留在
   "常见问题排查/速查"节标题之后、表格之前），表格首格恢复"现象/Symptom"，Word 打开校验
   `InTable=False` 且表格数量不变（操作手册 2 张、设置指南 10 张）。

## V2.15.10（2026-08-18）功能测试窗体更名"开发者模式"+ 新增账号管理区（防错机制）

> 需求一：开发者账号登录进入的窗体（原名"功能测试 DevTestForm"）从名字上体现不出用途，更名为
> "开发者模式"（DeveloperModeForm），文件/类名/引用同步改名。需求二（防错机制）：现场管理员在
> 登录框改密码后可能忘记新密码、把自己锁在系统设置外——开发者用 dev 账号进入开发者模式窗体后，
> 应能看到全部账号并**直接重置任一账号密码**，让管理员恢复正常使用。

### 改动内容

- **窗体更名（V2.15.10）**：`Views/DevTestForm.cs/.Designer.cs/.resx` → `Views/DeveloperModeForm.*`
  （`git mv` 保留历史）；类名 `DevTestForm` → `DeveloperModeForm`、`partial class` 同步；构造签名
  追加 `AppConfig config` 参数（MainForm 传整个 `_config`）；窗体标题/日志文案改
  "开发者模式"/"Developer Mode"。角色分流（Admin→SettingsForm、Developer→DeveloperModeForm）、
  复用主窗体连接不新建、关闭不 Dispose、`csproj` Compile/EmbeddedResource 引用全部同步改名。
  涉及：`Views/DeveloperModeForm.cs`、`Views/MainForm.cs`（`OpenSettings` 分流 + 传 `_config`）、
  `IrisVision.csproj`。
- **账号管理区（防错机制）**：窗体顶部新增 `grpAccount` 账号管理区——`dgvAccounts` 表格
  （账号/角色/启用/密码四列，密码只显示掩码"●●●●●●"或"未设置"，**绝不放明文/哈希**）列出
  `SecurityConfig` 全部账号（admin + dev，行 Tag 存角色键定位哈希字段）；选中行后底部输入新密码
  两次（**≥6 位、两次一致**）点【修改密码】（`BtnChangePwd_Click`）即重置——只落 SHA-256 哈希
  （`SecurityUtil.HashPassword`，与 LoginForm 改密码同一规则）→ `ConfigStore.Save(_config)` 写盘
  → 清双角色"记住密码"记录（旧记录回填会登录失败 + 保持互斥约定）→ 刷新表格并保持选中行。
  **安全红线不变**：不存明文、不显示哈希。**除账号管理外本窗体仍不产生任何配置改动**。
- **布局**：原四个 GroupBox 整体下移 146px（grpCamera 12→158、grpScanner 232→378、grpPlc 368→514、
  grpLog 756→902），窗体 `ClientSize` 800×932→**800×1080**；grpAccount 内 dgvAccounts 736×78、
  底部操作行（选中账号/新密码/确认密码/修改密码按钮）。
- **代码注释/文档**：MainForm/LoginForm/AppConfig/ImageStore/PlcService/ConfigStore 注释里的
  "DevTestForm" 统一改"开发者模式窗体 DeveloperModeForm（原名 DevTestForm）"；README 目录结构、
  AGENTS.md 开发者账号约定（原"④ 开发者密码不支持界面修改"改为"账号管理例外"）、docs 第一部分
  账号表/功能测试节/第八部分版本全部同步。
- **WindowPointForm 移除 lblProgNote 说明标签**：相机程序映射区（grpProgram）底部原本有一行
  灰色说明"点位从下拉选（数量=窗口数）；程序号选'不切换'或相机实际程序号（0~127…）"，操作员
  反馈冗余、占用映射区高度，直接删除（控件声明/布局/`Controls.Add`/字段/国际化 `ApplyLanguage`
  文本五处全清）。删除后 grpProgram 内控件位置不变、运行与保存均无影响；设计器布局注释同步更新。
- **已知问题（2026-08-18 审计发现，待修）**：DeveloperModeForm 日志区 `grpLog` 位置 (16,832)
  + 高 160 → 底边 992，超出窗体 `ClientSize` **800×990**（上一条"布局"里写的 800×1080 是计划值，
  与实际落盘代码不符）约 2px，FixedDialog 不可缩放下日志区底部边框/滚动条底边可能被轻微裁切。
  **纯视觉问题，不影响 PLC/相机/扫码枪任何功能**；随手修法：`ClientSize` 高度改 992+ 或
  `grpLog` 高度/位置微调 2px。仅记录不立即改，避免与后续 UI 调整重复动布局。

### 设计要点

- 账号管理是开发者模式窗体唯一的"配置改动"出口，其它区域仍是"只测不配"——AGENTS.md 约定已同步。
- 改密码不要求验证原密码（防错机制场景下原密码未知），靠开发者账号权限本身保证安全；
  但新密码仍强制 ≥6 位且两次一致，与全局密码策略一致。
- 记住密码记录在改密码后一并清除，避免新密码生效后旧记录自动回填导致登录失败。

## V2.15.8（2026-08-18）窗口点位配置窗体英文提示精简：仅英文界面、中文保持原样

> 需求：WindowPointForm 切英文后顶部 lblHint 操作说明文本过长（默认提示实测 720px 宽渲染约
> 14 行 / 230px 高，V2.15.6 的英文撑高布局虽能完整显示，但整块提示占窗体近三分之一，观感臃肿）。
> **中文界面完全不动**（提示仍为原文案，Designer 42px 两行版式不变），仅精简英文措辞。

### 改动内容

- **`Views/WindowPointForm.cs` `HintDefaultText()`（仅英文参数）**：默认提示从 10 段压缩到 7 段，
  去掉冗余句式与逐条解释，保留全部关键操作信息：格子含义（上=窗口编号/下=相机·点位）、默认
  铺排规则（前上相机后下相机、随型号联动）、空窗口处理（交换位置搬点位、不支持编辑/禁用）、
  编辑点位/交换位置/恢复默认三个操作、右键禁用启用、下方相机程序映射操作顺序；
  **V2.15.9 再压缩到 3 段（实测 720px 宽 140px/约9 行 → 60px/约 4 行）**：英文单词宽是中文几倍，
  同样信息量英文占行数远超中文——保留核心（格子含义/四个操作/空窗口处理/下方程序映射操作顺序），
  把"默认铺排规则、编辑点位自动互换、空窗口不支持编辑"等次要说明移除（中文保持完整原文案不动）；
- **`ToggleSwapMode()`（仅英文参数）**：交换模式提示精简为 3 行（原来含冗长解释）；
- **`SwapCells()` 交换完成提示（仅英文参数）**：开头短句由 "swapped points (the two green windows
  are their new positions...)" 精简为 "swapped (green = new positions...)"。
- **`ApplyHintHeightForLanguage()`（仅英文界面）**：`btnDisable` 英文文本 "Disable/Enable" 比中文
  "禁用/启用"宽，原 100px 放不下会截断/换行——英文分支按 `TextRenderer.MeasureText` 实测文本宽度
  + padding 撑开按钮宽度（下限 100、上限 **185**，右缘 535 不越过右侧 btnOk 左缘 540）；
  中文分支保持原 100px 设计值。**根因修复（V2.15.9 复盘）**：此前只靠 `lblHint.TextChanged` 触发，
  而它在 `WireEvents` 里首次触发时 `btnDisable.Text` 还是中文设计值"禁用/启用"（`ApplyLanguage`
  在其后才执行），英文文本宽度根本没被测量——已改为 `ApplyLanguage` 末尾显式调用
  `ApplyHintHeightForLanguage()` 一次，确保英文按钮宽度按英文文本实测撑开。
- 中英文结构保持一致（默认/交换模式/交换完成都拼接默认提示），只是英文措辞更紧凑；
  英文撑高布局（V2.15.6 `ApplyHintHeightForLanguage`）自动按新文案实测高度排版，无需额外改动。

## V2.15.7（2026-08-18）图片目录配置窗体布局适配英文标题：仅英文界面动态调整、中文保持原版式

> 需求：DirTreeEditForm 切英文后，`Current Level Name/Rule:` / `File Name Rule:` 等英文标签
> 比中文长（实测最长 173px），原输入框左缘离标签太近（标签区不足），标题显示不完整/重叠；
> `Timestamp Suffix` 勾选框原右缘对齐文件名模板框（600px），英文下贴近窗体右侧显局促。
> **中文界面完全不动**（Designer 原版式），仅英文界面动态调整。

### 改动内容

- **`Views/DirTreeEditForm.Designer.cs`（保持中文原版式）**：`txtLevelName`(160/440)、
  `cmbPlaceholder`(160)、`btnInsertPh`(290)、`txtFileNameTpl`(130/470)、`lblKeepDays`(130)、
  `nudKeepDays`(254)、`chkTimestampSuffix`(487，右缘对齐文件名框) 全部恢复原始坐标/宽度，
  中文界面与改版前零差异。
- **`Views/DirTreeEditForm.cs`（新增 `ApplyLayoutForLanguage`，在 `ApplyLanguage` 末尾调用）**：
  仅当 `I18n.Language == "en-US"` 时动态调整（右缘统一保持 600）：
  - `txtLevelName` 左缘 160→**210**、宽 440→**390**：标签区 20~210 完整容纳 `Current Level
    Name/Rule:`（右缘 ≈199，留 11px 间距）；
  - `cmbPlaceholder` 160→**210**（与 `txtLevelName` 左缘对齐）、`btnInsertPh` 290→**340**
    跟随右移（相对间距 10px 不变）；
  - `txtFileNameTpl` 左缘 130→**150**、宽 470→**450**：标签区 20~150 完整容纳粗体
    `File Name Rule:`（右缘 ≈138，留 12px 间距）；
  - `lblKeepDays` 130→**150**（与文件名框左缘对齐）、`nudKeepDays` 254→**250**（紧贴英文
    标签右缘 ≈233）；
  - **`chkTimestampSuffix`（V2.15.7 定稿：英文右缘对齐文件名框）**：英文界面在
    `ApplyLayoutForLanguage` 里显式 `Left = txtFileNameTpl.Right - chkTimestampSuffix.Width`
    —— 英文下文件名框右缘 600，勾选框右缘与它对齐（与中文 LoadFromConfig 的右缘对齐
    同一视觉基准）；中文界面保持原"右缘对齐"版式不动。
  - 中文界面直接 `return`，不做任何坐标改动（LoadFromConfig 里的右缘对齐逻辑恢复原样）。
- 验证：Debug 构建通过 + 冒烟存活。改动仅布局坐标、无行为变化。
- 文档同步：docs 第八部分新增 V2.15.7。

## V2.15.6（2026-08-18）登录窗体改密码面板适配英文标题：密码输入框左缘右移、宽度收窄

> 需求：LoginForm 改密码面板（`pnlChangePwd`，经 `ShowChangePwdPanel` 显示）切英文后，
> `Current Password:`/`New Password:`/`Confirm Password:` 等英文标签变长（最长 133px），
> 原输入框左缘 112 太近（标签区仅 88px），标题显示不完整。

### 改动内容

- **`Views/LoginForm.Designer.cs`（布局坐标）**：三个密码输入框左缘统一 112→**170**、宽度
  240→**182**（右缘 352 不变），标签区 24~170 完整容纳最长英文标签 `Confirm Password:`
  （右缘 157，留 13px 间距）：`txtOldPwd`/`txtNewPwd`/`txtNewPwd2`。
  **（V2.15.6 修订）按语言区分布局**：Designer 静态值恢复中文原版式（左缘 112、宽 240），
  `ApplyLanguage` 末尾按 `I18n.Language` 动态切换——中文界面用原宽版式（标签短、无需让位），
  仅英文界面收窄右移（左缘 170、宽 182）让 `Current Password:` 等英文标题完整显示、不重叠。
  **（V2.15.6 再修订）改密码提示 `lblPwdHint` 英文居中**：英文提示文字较长（约 366px）时
  `Left = (pnlChangePwd.ClientSize.Width - lblPwdHint.Width) / 2` 在面板内左右居中（实测
  center=190=面板中线）；中文提示短，保持原左对齐（左缘 114，与输入框文字起点对齐）。
  `btnSavePwd` 英文文本 `"Save Changes"`→`"Save"`（按钮更紧凑，与主界面按钮单词化风格一致）。
- **`Views/WindowPointForm.cs`（V2.15.6 补充，lblHint 按语言撑高）**：WindowPointForm 顶部
  `lblHint` 设计器固定 42px（约 2 行）——中文提示恰好放下，但**英文提示文本很长**（默认提示
  10 段、720px 宽下渲染约 14 行、实测需约 264px），42px 下只显示 2 行多被截断。修复：
  `lblHint.TextChanged` 挂钩新增 `ApplyHintHeightForLanguage()`——**英文时**用
  `TextRenderer.MeasureText(WordBreak)` 按当前文案实测完整高度设给 `lblHint.Height`
  （实测 264px），`pnlMatrix`/`grpProgram`/底部按钮行全部下移相同偏移、窗体加高
  （664→886px），互不重叠、文本完整可见；**中文时恢复设计器原布局值**（42/64/368/614/664）
  完全不动。任何提示文案变化（默认/交换模式/互换完成）都经 TextChanged 自动重算。
  ⚠️ 英文下窗体整体加高到约 886px，屏幕可用高度不足（如 768px）时可能超出，需现场确认。
- **`Views/SettingsForm.Designer.cs`（V2.15.6 补充，配置目录/窗口点位按钮加宽）**：英文下
  `btnEditDirs`(`Configure Dirs...` 需约 134px)、`btnEditPoints`(`Window/Point Config...`
  需约 181px) 原宽 160/150 放不下文本被截断。加宽：`btnEditDirs` 160→**200**（右侧本行空，
  自由加宽，与 `btnEditPoints` 等宽 200）、`btnEditPoints` 150→**200**（右缘 380，为让位把同行 `chkWindowIndex` 340→**390**、
  `chkWindowToolTip` 515→**555**，各自右缘 537/716 < 窗体 960，且与按钮/彼此留 ≥10px 间距）。
  中文下按钮变宽无副作用。仅布局坐标改动。
- 验证：csc harness 实测——WindowPointForm：zh-CN 下 hint H=42/matrix T=64/grp T=368/btnOk
  T=614/窗体 664 与设计器一致、无重叠；en-US 下 hint H=264/matrix T=286/grp T=590/btnOk
  T=836/窗体 886、无重叠；LoginForm：zh-CN 输入框 L=112/W=240、en-US L=170/W=182，
  两种语言标签均完整显示不重叠；SettingsForm：en-US 下 btnEditDirs W=190(textNeed=134)、
  btnEditPoints W=200(textNeed=181) 均 fits、与 chkWindowIndex/chkWindowToolTip 间距 ≥10px
  不重叠；Debug 构建通过 + 冒烟存活。
- 文档同步：docs 第八部分新增 V2.15.6。

## V2.15.5（2026-08-18）设置窗体布局适配英文标题：第二列控件左缘统一 200、标签区完整显示

> 需求：SettingsForm 切英文后，`Image Root Dir:` / `File Name Template:` 等英文标签变长，
> 原第二列控件左缘 130 离标签太近，AutoSize 标签右缘（最长 166px）会顶到输入框，标题显示不完整。

### 改动内容

- **`Views/SettingsForm.Designer.cs`（布局坐标）**：第二列控件左边缘统一从 130 右移到 **180**
  （标签区 20~180，最长英文标签 `File Name Template:` 146px 右缘 166，留 14px 间距）：
  - `txtPlcIp`(宽 150→110，右缘 290 为 `lblPlcPort` 让位)、`nudRows`、`txtSaveDir`(宽 790→740，
    右缘 920 不变)、`btnEditDirs`、`txtFileNameTpl`(宽 790→740)、`btnEditPoints`、`chkTitleOkNg`
    —— 这 7 个控件左缘全部对齐在 X=180；
  - 同行伴生控件按行内相对间距联动右移，保证英文下不重叠：`lblPlcPort`/`nudPlcPort`/`btnModelConfig`
    (→306/356/456)、`lblCols`/`nudCols`/`chkAutoFit`(→260/340/420)、`chkWindowIndex`/`chkWindowToolTip`
    (→340/515，`Show Window Index` 英文 166px 右缘 506 < 515)、`chkWindowOkNg`(→315，与 `Title
    Highlight` 右缘 305 留 10px)。
  - **每行控件垂直居中对齐（V2.15.5 二次修订）**：`lblPoints`(窗口点位标签) Top 220→221，与
    `btnEditPoints`(H30) 中心精确对齐——此前该行标签中心差按钮 1px。其余各行（PLC/窗口行列/
    图片保存根目录/文件名模板/OK-NG）标签中心与行内最高控件已对齐，仅输入框(H25)与按钮(H26)/
    标签(H20)存在 0.5px 奇偶极限差（亚像素、视觉不可见）。harness 实测：row4/6/7 spread=0、
    row1/2/3/5 spread=0.5px，DPI=96 下全部处于像素级最优。
- 注释同步：`txtSaveDir`/`txtFileNameTpl` 宽度说明更新为 720（左缘 200 给英文标题让位）。
- 验证：csc harness 实测中/英两种语言——7 控件左缘恒为 180、6 个左侧标签右缘均 ≤180（完整显示、
  不重叠）、相邻控件英文下均不重叠；Debug 构建通过 + 冒烟存活。
- 文档同步：docs 第八部分新增 V2.15.5。

## V2.15.4（2026-08-18）功能测试窗体新增"显示扫码枪异常弹窗"按钮：开发者可单独验收 ScannerFailForm 样式

> 需求：Developer 账号进功能测试窗体后，能一键弹"扫码枪异常提醒"对话框（ScannerFailForm），
> 方便联调/验收其外观与交互（对齐 LoginForm 的蓝横幅+白面板+蓝主按钮样式）。

### 改动内容

- **`Views/DevTestForm`（扫码枪测试区）**：`btnScannerTrigger` 右侧新增按钮 `btnShowScannerFail`
  （"显示扫码枪异常弹窗"/"Scanner Error Dialog"，208×27，同一行靠右排布）。
  - 点击 `BtnShowScannerFail_Click` → `new ScannerFailForm("ERROR", _scanners)` → `ShowDialog`：
    传示例失败文本（lblFailText 行可见）+ 主窗体传入的扫码枪列表（打开期间真读到真码会自动
    以"稍后处理"语义关闭，顺带验证 V2.14.48 行为）；返回后把【人工补录】/【稍后处理】选择
    写进操作日志。纯 UI、不做任何通讯，可反复点击。
  - Designer 分部文件同步补控件实例化/`grpScanner.Controls.Add`/属性块/字段声明，类注释 ASCII
    布局图同步更新；`ApplyLanguage` 补按钮双语文本。
  - **`Views/ScannerFailForm`**：`btnManual`（【人工补录】蓝色主按钮）英文文案 `"Manual Input"` →
    `"Manual"`，与主界面 `btnManualSerial` 英文（Manual）保持一致、按钮内更紧凑。
- 文档同步：docs 第八部分新增 V2.15.4。

## V2.15.3（2026-08-18）修复"重启后界面语言不保持"：构造时把配置语言同步给全局 I18n

> 现场反馈：关闭程序前切成英文，重启后界面又变回中文。根因：`MainForm` 构造加载配置后
> **从未把 `appconfig.json` 顶层 `language`（默认 `zh-CN`）同步给全局 `I18n.Language`**，
> 而 `I18n.Language` 静态字段恒为默认中文 → 无论配置里存了什么语言，每次启动界面都按中文渲染。

### 改动内容

- **`Views/MainForm` 构造函数**：`_config = ConfigStore.Load()` 之后、一切界面文本初始化之前，
  `I18n.Language = _config.Language` —— 后续 `BuildServices`/`InitTitleBarRuntime`/`ApplyLanguage`
  里的 `I18n.T` 全部按配置语言取值，重启即恢复到上次设定的语言。
  - 安全性：`I18n.Language` setter 只认 `en-US`、非法值回落中文（配置被手改脏也不崩）；
    setter 触发的 `LanguageChanged` 此刻尚无订阅者（`SubscribeEvents` 在后面），无副作用。

### 为什么这么改

- 语言选择是"用户偏好"，必须跨重启保持（切换即写盘是 V2.15.1 已做的事，缺的只是**启动时读回来**）；
- 放在构造最前同步，避免中间态：若不提前同步，`SetupSerialEditor`/`InitTitleBarFields` 等早期
  `I18n.T` 会先用中文初始化、最后由 `ApplyLanguage` 再刷一遍（结果对、但多一次无效刷新）。

## V2.15.2（2026-08-18）人工补录按钮英文文案缩短为 "Manual" + 语言切换写盘失败兜底

> 两处小修：① 英文界面下【人工补录】按钮 "Manual Entry" 文本宽度（约 84px）逼近按钮宽度
> （88px），绘制时被边缘裁切、视觉上不居中，缩为 "Manual" 后完整居中显示（harness 像素探针
> 验证水平中心偏移 ±0.5px 亚像素级）；② 标题栏语言切换按钮点击时 `ConfigStore.Save` 无
> try/catch，极端磁盘故障（只读/权限/杀软）会弹未处理异常中断操作。

### 改动内容

- **`Views/MainForm.ApplyLanguage`**：`btnManualSerial.Text` 英文文案 `"Manual Entry"` → `"Manual"`；
  中文"人工补录"不变，切换语言时标题栏布局稳定（V2.15.1 不重排）行为不受影响。
- **`Views/MainForm.InitTitleBarRuntime`（btnToggleLanguage 点击）**：`ConfigStore.Save` 包 try/catch
  ——语言切换已即时生效（内存 + 界面），落盘只影响"重启后是否保持"；失败记日志 + 双语弹窗提示
  （"界面语言已切换，但配置保存失败，重启后可能恢复原语言"），不中断操作（对齐 LoginForm 改密码
  写盘兜底模式）。

## V2.15.1（2026-08-18）语言切换按钮移到主界面标题栏：紧挨【系统设置】右侧、外观一致，点击即切即存

> 现场反馈：语言切换入口放在系统设置页太深，操作员切语言不方便；且 V2.15.0 的按钮一度因漏
> `Controls.Add` 不显示。改为主界面常驻按钮，与【系统设置】按钮同风格同排布。

### 改动内容

- **`Views/MainForm`**：标题栏新增语言切换按钮 `btnToggleLanguage`，**排布在【系统设置】按钮右侧**
  （`RelayoutTitleBar` 的 seq 数组末尾 = 最右）；外观与 `btnSettings` 完全一致（蓝底白字、Flat 无边框、
  微软雅黑 9F、88×30），按钮文本 = 目标语言名（中文界面显示 "English"、英文界面显示 "中文"）。
  - **点击即切即存**：`_config.Language` 翻转 → `I18n.Language` 赋值（触发 `LanguageChanged` 全界面
    热刷新，无需重启）→ 立即 `ConfigStore.Save` 写盘（不依赖设置窗体"保存"）。
  - 悬停提示"点击切换界面语言（立即生效并保存）"，语言名不翻译、自解释。
- **`Views/SettingsForm`**：移除语言控件（Designer 定义/属性块/`Controls.Add`/字段/事件挂接/按钮文本
  设置全部删除）；保留 OnSave 里 `_cfg.Language = I18n.Language` 兜底写盘（入口虽移走，保存设置时
  仍落一次语言配置，保证与全局一致）。
- **标题栏布局稳定（V2.15.1 现场反馈）**：切换语言时**标题栏控件位置不再移动**——`ApplyLanguage()`
  末尾删除 `RelayoutTitleBar()` 调用（此前英文文案更长会按 `PreferredWidth` 重排，导致系统设置/语言/
  人工补录等按钮与字段整体挪动）。标题栏排布只在窗体 Resize 时重算（`Resize` 事件挂接处保留）。
- 文档同步：docs 第一部分"界面语言"入口描述更新、第八部分新增 V2.15.1；README `language` 说明更新。

### 为什么这么改

- 语言切换是**高频操作**（现场演示/中英文切换演示），常驻标题栏免去"进设置页"步骤；
- 与系统设置按钮同风格同排布，视觉统一、操作员一眼可寻；
- 点击即写盘，避免"切了语言但忘保存、重启回退"的认知落差。

## V2.15.0（2026-08-18）界面国际化（中/英文）：设置窗体可配语言、选择即时热切换、重启保持

> 需求背景：软件交付对象既有国内现场、也有国外客户，界面文字固定中文无法满足英文使用。
> 本次为全部界面引入中/英文双语支持：**日志记录保持中文**（便于国内远程排查），**界面文字随语言切换**。

### 改动内容

- **`Utils/I18n.cs`（新增）**：轻量国际化核心，无第三方库、纯 C# 实现。
  - `I18n.T(中文, English)`：双参内联翻译，一次调用同时维护两语言，未翻译的新文本天然中文（新功能默认中文、后续补齐英文）；
  - `I18n.Language`：`"zh-CN"`/`"en-US"`，默认中文，非法值回落中文；setter 触发 `LanguageChanged` 事件供主窗体热刷新；
  - 各窗体自行实现 `ApplyLanguage()` 方法刷新自身文本（模态框构造末尾调一次），MainForm 订阅
    `LanguageChanged` 后调自身 `ApplyLanguage()` 全量刷新常驻界面——切语言即时生效、无需重启。
- **`Models/AppConfig.cs` + `Utils/ConfigStore.cs`**：新增顶层配置项 `Language`（默认 `zh-CN`，空值兜底中文），随 appconfig.json 持久化。
- **`Views/SettingsForm`（设置窗体）**：通用区新增【语言切换按钮】`btnToggleLanguage`（自适应勾选右侧，修 bug：此前放的下拉框忘了 `Controls.Add` 上屏导致不显示，改按钮一并修复）。
  - **点击即热切换**：按钮文本=目标语言名（中文界面显示 "English"、英文界面显示 "中文"），点击立即 `I18n.Language` 切换触发全界面刷新（含主窗体），保存才写盘、重启保持；
  - 窗体自身全部静态文本/表格列头/ToolTip 双语（`ApplyLanguage()`），并负责把语言值写回配置。
  - **（V2.15.1 修订）** 语言切换入口已移到主界面标题栏【系统设置】按钮右侧、点击即切即存，本窗体不再提供语言控件。
- **全部界面双语化**（每个窗体构造末尾调 `ApplyLanguage()`，Designer 中文为默认值、运行时按语言覆盖）：
  - `MainForm` 标题栏、窗口矩阵区按钮/状态灯、相机灯、计数、ToolTip、扫码补录/弹窗联动；
  - `ProductionCoordinator` 业务状态文案（`SetState(zh,en)` 双参 + `CurrentStateUiText`）；
  - `CameraDisplayControl` 窗口 ToolTip/徽标说明；
  - `LoginForm`（登录/改密码面板、横幅、校验提示）、`SerialInputForm`、`ScannerFailForm`（弹窗标题栏随语言）、
    `DevTestForm`（功能测试：状态灯/动态结果文本/相机与扫码枪下拉标签）、`ModelIndexEditForm`（型号序号表）、
    `DirTreeEditForm`（存图目录树）、`WindowPointForm`（窗口↔点位矩阵：格子文本、提示横幅、编辑/交换/恢复默认、
    程序映射区、内嵌点位选择框）。
- **约定**：OK/NG、PLC、IP、SN、相机/点位编号等**专有名词与数据不翻译**；日志（LogHelper）保持中文。
  程序号下拉"不切换"选项由 `WindowPointForm.NoSwitch` 常量统一（显示/判断三处共用，英文为 "No switch"）。

### 为什么这么改

- **无外部依赖**：不引资源文件/resx 或第三方 i18n 库，`I18n.T` 内联双参随代码维护，符合项目"libs 离线、少依赖"策略；
- **热切换**：现场调试/演示时切语言即时生效、无需重启，降低切换成本；
- **风险可控**：Designer 静态文本保持中文、运行时覆盖，避免 VS 设计器覆盖翻译；日志恒中文保证远程排查语义不变。

## V2.14.49（2026-08-17）显示链路"半截文件防丢图"：预览图加载失败改为归档后**后台补发**，根治"相机拍了、结果上报了、但某窗口没图"且**不影响节拍**

> 现场现象（2026-08-17）：最新一轮上相机**点位14** 相机触发/判定/归档全正常（日志"点位14 检测
> 完成：OK → …（窗口14）"），但主窗体窗口14 没有显示图片。日志佐证：该拍从"取图命中"到"归档完成"
> 间隔 **429ms**（同轮其它所有点位 103~154ms，唯一异常值）——jpeg/iv4p 写入明显偏慢。

### 根因

1. `DoCameraShot` FTP 分支在取图后**立即**同步 `LoadThumbnailSafe(jpeg)` 加载内存预览图（V2.13.2
   显示提速）；
2. jpeg 由 ImageStore 的 FileSystemWatcher **Created 事件**唤来，而 Created 在"文件创建"瞬间触发、
   相机推图是"先建文件再写入"——事件到达时文件可能**仍半截**，GDI+ 解码必失败 → `PreviewImage=null`；
3. UI 收到 null 走回退路径（`MainForm.OnInspectionFinished`），从 `data.ImagePath` 异步加载——而
   `ImagePath` 填的是 **FTP 源 jpeg 路径**，它归档成功后**立即被 `DeleteSourceFile` 删除**，回退 Task
   要么赶上文件半截、要么赶上文件已被删，最终 `SetImage(null)` → 窗口灰底无图。

### 改动内容

- **`Services/ProductionCoordinator.cs`**：
  - 新增事件 `DisplayImageAvailable(int windowIndex, Image thumb, bool isOk)`——"迟到补发"专用，语义
    只更新窗口图片/徽标、**不重复计数**（计数仍由 InspectionFinished 处理）；
  - DoCameraShot FTP 分支预览加载**只试一次、失败不阻塞**（不做任何同步等待）——显示事件照抛
    （UI 计数/徽标照常、窗口先空图）→ 归档 → **归档成功后**若 preview 为 null 且归档成功，启动
    **后台 Task** 读【完整归档副本】解码并补发：归档发生在"补等 iv4p 之后"，jpeg 此时已写完、
    副本完整可靠，且补发在后台线程、与协调器 `_taskDone`/通道释放/PLC 握手**完全解耦**；
    补发前检查 `_disposed`（协调器换代即放弃，符合 V2.14.36 换代守卫）与是否有订阅者，无则
    原地 Dispose 缩略图防句柄泄漏。
- **`Views/MainForm.cs`**：
  - `SubscribeCoordinatorEvents` 订阅 `DisplayImageAvailable` → `OnDisplayImageAvailable`：
    BeginInvoke 回 UI 线程后按窗口编号更新图片+徽标（与 ApplyResultImage 同语义），窗口已重建则
    原地 Dispose；不调用 `UpdateCountsTitle`（不重复计数）；
  - 回退路径保留 200ms 快速重试（删源前文件恰好写完的即时补救），注释标明真正补救由补发事件兜底。

### 为什么这么改

- **节拍零影响**：补发全部发生在归档完成之后的后台线程，协调器不做任何阻塞等待，`_taskDone` 与
  通道释放时序与旧版完全一致（对比初版"同步重试 1s"方案——那会拖慢通道释放、下一拍受理最多
  延迟 1s，用户否决）；正常情况（文件完整）preview 非 null、补发不触发，开销为零；
- **补救可靠**：补发读的是"补等 iv4p 后才归档的完整副本"，而非会被删除的 FTP 源文件，成功率远高于
  UI 回退路径；只更新图片不重复计数，不破坏检测统计语义；
- **换代安全**：补发前检查 `_disposed` + 订阅者空判，杜绝"旧协调器把图发到已重建窗口矩阵"。

## V2.14.48（2026-08-17）扫码枪异常弹窗 / 手动补录弹窗：打开期间读到真码自动关闭（免人工补录）

> 现场场景：扫码枪读码失败弹出 ScannerFailForm（或操作员点【人工补录】打开 SerialInputForm）后，
> 扫码枪往往紧接着就恢复了、扫到真码——此时人工补录已经不需要（扫码路径会自动把 40004 从 2
> 覆盖成 1），但旧实现弹窗还一直开着，操作员要么手动点掉、要么重复录入，白做一次操作。

### 改动内容

- **`Views/ScannerFailForm.cs`**：构造新增可选参数 `scanners`（`IEnumerable<IScanner>`，null=不监听）。
  窗口打开期间订阅每台扫码枪的 `SerialNumberScanned`：读到真码 → `BeginInvoke` 回 UI 线程以
  "稍后处理"语义（`DialogResult.Cancel`）自动关闭——MainForm 收到非 OK 不会再弹手动录入窗；
  `FormClosed` 成对退订防事件泄漏，`_autoClosed` 标志防扫码枪连续推码重复 Close。
- **`Views/SerialInputForm.cs`**：构造同样新增可选参数 `scanners`。打开期间读到真码 → 以"取消"语义
  自动关闭——真码已由扫码路径处理（MainForm.OnSerialScanned 更新序列号、协调器写结果 1），
  不重复调 `SetManualSerial`，避免与扫码路径重复写入。
- **`Views/MainForm.cs`**：`PromptManualSerial` 与 `OnScannerFailPrompt` 两处创建弹窗时把
  `_scanners`（`List<IScanner>`，扫码枪服务列表）传入，启用自动关闭。

### 为什么这么改

- 弹窗只做"人看的提醒"，读到真码说明业务已自己续上（扫码路径写 1 覆盖 2），弹窗继续挂着没有意义，
  自动关闭省操作员一次点击、且不再让"补录窗口与扫码收码抢输入"；
- 订阅/退订成对维护 + `BeginInvoke` 回 UI 线程（模态 `ShowDialog` 的消息循环会处理该消息），
  事件无泄漏、不碰非 UI 线程；
- 自动关闭一律走"非 OK"，避免误触发人工补录流程，与 V2.14.32/33"弹窗不参与业务判定"约定一致。

## V2.14.47（2026-08-17）新一轮清窗同步重置窗口徽标：扫码时各窗口右下角 OK/NG 徽标一并复位为绿 OK

> 上一轮相机的 NG 判定会以红色 NG 徽标残留在对应窗口右下角；PLC 发来新一轮扫码请求
> （40001=1）表示"换新检测件、上一轮数据作废"，此时只清了窗口图片、徽标却还保留着旧件的
> 红色 NG 结果——本轮判定回来前，操作员看着满屏 NG 红框误以为新件就有问题。

### 改动内容

- **`Views/MainForm.cs`**：`OnRoundStarted`（新一轮清窗，V2.14.11 引入）在遍历 `_windowControls`
  清空图片 `SetImage(null)` 的同时，对每扇窗追加 `SetOkNgStatus(true)`——徽标复位为默认绿 OK；
  与图片清空同一循环、同一事件、同一线程（已 BeginInvoke 回 UI 线程），无新增事件/线程开销。
- **`Controls/CameraDisplayControl.cs`**：无改动。`SetOkNgStatus(true)` 会把 `_isOk` 与 `_badge.IsOk`
  都置 true（绿 OK），正是"重置为 OK"的现成入口；徽标显隐仍只随 `DisplayConfig.WindowOkNgVisible`
  开关（V2.14.26 还原逻辑），重置只改颜色、不影响显隐。

### 为什么这么改

- 图片清空与徽标重置是同一语义——"上一轮数据随旧件作废"，本应同生同死，之前只清了图片；
- 复用 `SetOkNgStatus(true)` 不引入新 API，后续相机判定返回仍走同一入口更新徽标，无路径分叉；
- 徽标重置只发生在"收到扫码请求"这一明确的新一轮起点，不会误清新一轮已判定完成的窗口
  （事件触发时机与图片清空完全一致）。

## V2.14.46（2026-08-17）协议红线补强：请求寄存器必须"保持"、禁止"写入即清零"（纯文档，不改上位机代码）

> 现场日志分析（2026-08-17）坐实了"PLC 读不到上位机 40005"的**第一拍断点**：缺失点位（上相机
> 2,4,6,8,10,12,14,16,19 + 点位18 后 30s 空白）正是"PLC 写 40002 后立刻清零"的脉冲式请求——
> 请求保持 < 上位机轮询周期(100ms)，上位机轮询抓不到 → 该点位完全没有"触发拍照"日志。
> 这是 V2.14.45"读后复位"缺掉的另一半：结果侧"读后复位"做了，请求侧却没保持，
> 握手在第一拍（上位机收不到请求）就断了。

### 改动内容（仅 `docs/IrisVision.md` + `CHANGELOG.md` + `AGENTS.md`）

- **§5.3** 新增"请求寄存器必须保持、禁止写入即清零（V2.14.46 红线）"段（含所有权澄清 + PLC 对照 + 检验方法）；
- **§5.5.6 第 7 条** 改写为"请求保持 + 结果读后复位"两条首要约定；
- **第八部分版本** 加 V2.14.46 条目；
- **AGENTS.md** 握手协议段补 V2.14.46 协议红线。

### 根因与要求（写给 PLC 工程师）

- **根因**：PLC 把请求写成边沿脉冲（写 40002=点位 → 立刻写 0），请求保持 < 上位机轮询周期 100ms →
  上位机轮询绝大多数时刻读到 0 → 无触发日志 → 点位缺失；"有的点位收到、有的缺失" = 轮询相位碰运气；
- **所有权澄清**：请求寄存器 40002/40003 由 PLC 写、PLC 清；上位机只写/清结果寄存器（40005/40006），
  "写入后立刻清零"只可能来自 PLC 梯形图，排查时别往上位机侧安；
- **要求**：PLC 写请求后**必须保持该值**，直到读到对应结果≠0 才清零并推进下一拍——与 V2.14.45
  "复位由读到非0直接触发"合并就是完整协议；禁止"写入请求后立刻清零"。

### 为什么这么改

- 上位机侧已经收不到请求（连触发都没有），之前的 V2.14.41~45 全是"收到请求之后"的兜底，
  治不到这第一拍断点；
- 纯文档，上位机代码零改动（上位机逻辑已正确：它从不清请求寄存器）；
- 这是给 PLC 工程师的**黑白分明**的对照项，避免"请求侧没保持"与"结果侧读后复位"混为一谈。

## V2.14.45（2026-08-16）协议建议：PLC 侧"读后复位"硬不变量（纯文档，不改上位机代码）

> 目的：把"PLC 读不到上位机 40005 结果"的根因从"上位机侧推断修正"升级为"PLC 侧给出明确确认"。
> 分析结论（配合 V2.14.44 保护版）：上位机是 Modbus TCP 从站，协议层面永远不知道"PLC 读过没有"，
> 清结果只能靠"请求==0（真回执）/ 请求推进（推断）"判断；只要 PLC 保证**"写请求=0（复位）只发生
> 在读到结果≠0 之后"**，上位机任何清 0 都必然晚于 PLC 读取 → PLC 无论怎么改扫描/推进时序，本拍
> 1/2/3 都能读到，且 V2.14.42 要治的"残留窗口倒灌"也一并根除（PLC 推进下一拍前必已读走上一拍残留）。

### 改动内容（仅 `docs/IrisVision.md`）

- **§5.3** 新增"PLC 侧读后复位协议要求（V2.14.45 建议）"：硬不变量 + 证明 + 四条 PLC 工程师对照要求；
- **§5.5.6 PLC 侧配置要求** 增加第 7 条"读后复位"首要约定；
- **第八部分版本** 加 V2.14.45 条目。

### 对 PLC 工程师的四条要求（已写入 §5.3）

1. **复位由"读到非 0"直接触发**：`if 结果!=0：记录 → 写请求=0 → 推进`，勿把记录/复位隔开几拍；
2. **"请求=0"建议保持 ≥上位机轮询周期×4（约 400ms）再推进**：防同点位连拍（5→5）时上位机整段
   错过复位"0"、通道滞后一拍（结果不丢、只影响节拍）；
3. **扫码 40004=2（死等补录）是例外，不套读后复位**：V2.14.33 约定读到 2 故意不复位、死等补录到
   读到 1 才复位；"读后复位"只加给相机通道 40005/40006；
4. **相机结果 3=点位禁用跳过也是非 0**：读到 3 同样"记录 + 复位请求"（防"全 3 触发全失效"）。

### 为什么这么改

- 上位机侧 V2.14.41/42/44 系列是把"PLC 不保证读后复位"的现实做兜底；本版把【终极解】明确写给
  PLC 工程师——置位回执由 PLC 自己给出，一劳永逸消除"读不到/读到 0/残留倒灌"三类问题的组合根因；
- 上位机 V2.14.44 保留不动（在新梯形图还没改好前继续兜底，改好后也可留作双保险）。

## V2.14.44（2026-08-16）复位握手"保护版"：点位推进推断与立即清 0 解耦（待周一现场验证）

> 现场补充：V2.14.41+42 已部署后仍复现"PLC 读不到上位机 40005（DevTestForm 读 D5=0）"。审查
> V2.14.42 的"立即清 0"发现一个**自引入的回归风险**：把"点位推进推断"当成"PLC 已读走"的证据、
> 直接触发立即清 0——若 PLC 实际"先推进请求、后读结果"（不同拍），上位机会**抢在 PLC 读之前
> 把本拍 1/2 清成 0**，正好解释"写值了、却读不到"。本版把"清 0"与"推断"解耦（保护版，实验性）。
> 上方 V2.14.43 的排查日志正是为验证本版是否命中根因而设。

### 改动范围（`Services/ProductionCoordinator.cs`）

- **新增 `_reqAdvancedSeen`（点位推进推断标志）**；
- **立即清 0 收紧**：`StepCameraChannel` 步骤2 只有拿到**真复位回执 `_reqResetSeen`**
  （PLC 把请求写 0）才 `WriteCameraResult(0)`；"点位推进推断"拆到 `_reqAdvancedSeen`，
  **只用作通道释放兜底、不再触发立即清 0**；
- **通道释放条件**：`_taskDone && (_resultCleared || _reqAdvancedSeen)`（走推断放行时结果不清 0）；
- **下一拍清残留**：`BeginCameraChannel` 受理新拍时先 `WriteCameraResult(_cameraCfgs[camIdx], 0)`
  清掉上一拍残留（此刻新拍结果未写，清的是旧值，绝不误清新拍判定）；
- 字段/代码均留注释说明"为什么拆、何时可改回"。

### 为什么这么改

- 保留 V2.14.42 的治本点（残留窗口缩到 ~100ms，条件=真读到 PLC 复位）；
- 消除"推断当证据"的抢清路径（现场最可疑的丢值方向）；
- 用"下一拍受理清残留"补上推断放行后可能遗留的残留 window（拦在一拍提交之前）。

### 待周一验证 / 回退开关

- 抓 V2.14.43 日志 `step2 请求值变化` 序列：若漏读现场出现"请求直接跳到新点位（无 0）→
  值被清"则本版命中；若"真看到 0 后仍漏"则另有根因（地址/UnitId/PLC 读法）。
- 若验证结论显示推断清 0 本就不影响读走，可把立即清 0 条件改回
  `_reqResetSeen || _reqAdvancedSeen` 恢复 V2.14.42 原行为（代码注释已写明）。

## V2.14.43（2026-08-16）相机/扫码结果通道排查日志打点（纯日志，不改业务逻辑）

> 现场补充：PLC 侧再次调整轮询时间后又出现"PLC 读不到上位机 40005 结果"（DevTestForm 读 D5=0），
> 已部署 V2.14.41+42 仍复现。为给下一次漏读现场留下可判定的第一手证据，本版只在关键节点加带
> 毫秒时间戳的日志，业务三拍握手逻辑零改动。

### 改动范围（`Services/ProductionCoordinator.cs`，全部为日志打点 + 3 个只读字段）

- **`DoCameraShot` 判定即写处**：`_plc.WriteCameraResult(code)` 后新增**写后读回自校验**——立即
  `ReadRegister(PlcResultAddress)` 读回确认值真落进 DataStore，并记 `_chanResultWriteUtc`；
  日志形如 `判定即写已落 PLC：OK(1)（读回 D5=1，写读一致）`。若出现"写读不一致"，先排除
  "上位机其实没写进去"这一分支；
- **`StepCameraChannel` 步骤1 兜底写**：打印 `step1 兜底补写结果(N)到 D?` + 记 `_chanResultWriteUtc`；
- **`StepCameraChannel` 步骤2（核心探针）**：
  - 「请求值变化探针」：每 100ms 读一次请求寄存器，仅当值变化时打印
    `step2 请求值变化: X（Yms 距写结果）`——直接给出一拍里
    "判定即写 → PLC 复位(请求=0) → 上位机清 0" 三步的实时时间跨度；
  - 「立即清 0」动作前打印 `PLC 已读走本拍结果，立即清结果 D?=0（Yms 距写结果）`；
  - 「通道释放」打印一次（防日志刷屏，均在只发生一次的事件上打点）；
- **`StepScanChannel`**：三处写扫码结果(1/2)与补录覆盖处记 `_scanResultWriteUtc`，复位日志附
  `（Xms 距写结果）`；
- **`BeginCameraChannel`**：受理拍照请求日志改为醒目**流程分隔横幅**
  `***************************流程状态：点位N 触发 相机 拍照（窗口M）*******************************`，
  一个点位一拍一条主流程标题，与下方的判定/复位/清0 细节日志形成"主流程 + 明细"两级层次，
  便于现场按流程节点快速定位（V2.14.43 内微调）；
- `BeginCameraChannel` 新一轮重置 `_lastStepReqVal=-1`（探针随拍归零）。

### 为什么这么改（漏读现场的分叉判定）

日志可直接区分三种情形，据此决定走哪条修复路线：
1. `判定即写`后读回一致、值保持 1/2 直到 `PLC 已读走本拍结果→立即清0` → **上位机无恙，
   PLC 没读到**（查 PLC 读的寄存器号/UnitId/对 40005 的理解）；
2. `距写结果`仅数十 ms 就清 0（早于 PLC 轮询）→ **清 0 抢跑**，再评估握手时序/兜底保底；
3. 请求值状态抖动脉冲（0 与非 0 交替）→ 走"复位双拍确认防抖"。

### 优化点

- 打点全部收敛在"每拍只发生一次/仅值变化"的事件上，100ms 轮询不会刷爆日志；
- 零业务改动，构建 + 冒烟（exe 存活）通过；升级后不影响既有 V2.14.41/42 握手修复。

## V2.14.42（2026-08-16）根治"PLC 轮询时间调小后 NG 收不到"：结果寄存器"尽早清零"

> 现场补充：每个点位都拍了、相机 log 每次都有写入 1/2，但 PLC 收不到 NG（OK 正常）。结合
> V2.14.41 的边沿记忆复位确认，把根因进一步收敛到"结果寄存器残留窗口"。

### 根因（V2.14.41 与 V2.14.42 是同一现场问题的先后两段，缺一不可）

- V2.13.7 判定即写把 1/2 落进结果寄存器后，旧实现要等 `_taskDone`
  （FTP 取图 + 归档 + 显示，现场 3~5s）才 `WriteCameraResult(cfg, 0)` 清 0——
  **结果寄存器在判定后存在 3~5s 的"残留窗口"**。
- PLC 快轮询时下一拍请求来得早（<1s），在这残留窗口内读到上一拍的值、把它当本拍结果消费
  （并复位/推进）；本拍真实判定（尤其 NG：基恩士 NG 判定比 OK 耗时更长、写入更晚）写进寄存器时
  PLC 已推进、再也不会读 → **NG 在 PLC 侧丢失**。OK 判定快、写入早，PLC 首读即拿到，
  表现为"OK 正常、NG 收不到"。
- 慢轮询时下一拍请求来得晚（> taskDone 完成时间），上位机早已清 0，PLC 读到干净 0 → 正常。
  与现场"快轮询丢、慢轮询正常"完全吻合。

### 改动范围

- **`Services/ProductionCoordinator.cs` `StepCameraChannel` 步骤2 + 新增 `_resultCleared`**：
  把"复位结果寄存器=0"的执行时机从"`_taskDone` 之后"拆出来、提前到"**拿到 PLC 已读走本拍结果的
  回执（`_reqResetSeen`=边沿记忆/点位推进）之后立即执行**：
  - 观察到复位 → 立即 `WriteCameraResult(0)` + `_resultCleared=true`（只清一次），
    残留窗口从 3~5s 缩到 ~100ms（观察到复位的下一个轮询周期）；
  - `_taskDone && _resultCleared` 才释放通道（V2.13.7 防同相机并发取图/删源混图红线不回退），
    释放时不再重复写 0；
  - 点位推进兜底不再要求 `_taskDone`（请求变成另一个点位本身就是"PLC 已放弃本拍、进入下一拍"
    的硬证据）；still==0/==本拍点位（同点位连拍）继续等真实复位、不清零（V2.12.5 丢结果红线）；
  - `BeginCameraChannel` 新一轮初始化 `_resultCleared=false`。

### 为什么这么改

- 残留窗口是"PLC 读到旧值 → 本拍 NG 被提前消费"的土壤；把它压缩到上位机一个轮询周期，
  从根上消除快轮询下的读旧值窗口，同时不破坏协议时序——清 0 仍以"PLC 已读走"为前置回执，
  绝不在 PLC 未读走前清 0（V2.12.5 红线不变）。
- `_taskDone` 释放闸门与"尽早清零"解耦：清 0 看回执（快）、释放看取图归档（慢），两者不再互相拖累。

### 优化点

- 纯上位机改动，不改协议、不改 PLC 梯形图；
- 扫码通道天然无长残留（无 taskDone 闸门、即回执即清 0），无需重复修改；
- PLC 工程师配合项（已写进 docs）：NG 判定耗时可能比 OK 长，梯形图应"反复读结果寄存器直到 ≠0"
  而非"只读一次、读到 0 就推进"，否则仍可能错过晚写的 NG。

### 同步

- 构建通过 + 冒烟 exe 存活；CHANGELOG / docs（§5.3/5.4、第八部分）/ AGENTS.md。

---

## V2.14.41（2026-08-16）复位确认改"边沿记忆 + 点位推进"（前期代码段，配合 V2.14.42 根治 NG 丢失）

> 现场节拍优化把 PLC 主站扫描/轮询时间调小后，上位机收不到相机拍照后的 OK/NG；
> 改回旧的较大时间值又恢复正常。定位为上位机相机通道"等 PLC 复位请求"的握手实现缺陷。

### 根因

- 三拍握手中的"**PLC 复位请求=0**"是一个**即逝中间态**：PLC 读到结果≠0 后把请求寄存器写 0（复位），
  随即立刻写下一拍的请求（新点位≠0）。PLC 扫描/轮询周期越短，"请求=0"的保持窗口越窄。
- 上位机 `StepCameraChannel` 步骤2 释放通道的旧判定是"**当前读到请求==0**"（瞬态）+ `_taskDone` 闸门：
  - `_taskDone` 需等拍照 Task 完全结束（判定+取图+归档+显示，FTP 取图现场 3~5s，远超 PLC 复位时间）；
  - 快扫描下上位机等 `_taskDone=true` 才去读请求，此时读到的已是 PLC **提前写入的下一拍请求（≠0）**，
    `reqReset` 恒 false → `_activeCh` 永锁 ≥0（相机ID），通道不释放、结果寄存器永不复位、
    `PollNewRequest` 不再被调用 → **后续所有拍照请求一律不受理 → PLC 永远拿不到 OK/NG**。
- 扫码通道（`StepScanChannel` 等 40001 复位）同构的瞬态 ==0 判定一并加固。

### 改动范围

- **`Services/ProductionCoordinator.cs`**：
  - 新增复位确认边沿标志：`_reqResetSeen`（相机通道）/`_scanReqResetSeen`（扫码通道）；
  - `StepCameraChannel` 步骤2：改为"**边沿记忆 + 点位推进兜底**"——① 观察到一次请求==0 即永久记下
    （PLC 写 0 本身就是"已读走本拍结果"的回执）；② 拍照已完成（`_taskDone`）且请求变成**另一个点位**
    （still>0 且 != 本拍 `_pendStation`）→ PLC 必然已"读结果→复位请求→进入下一拍"，同样放行；
    `still==0` / `still==本拍点位`（同点位连拍）时继续等真实复位，防"把 PLC 没读完的结果清零"（V2.12.5
    丢结果红线不回退）；
  - `StepScanChannel` 步骤1：改为同样的边沿记忆（观察到一次请求==0 即复位结果、释放通道），
    保持 V2.14.33 人工补录覆盖逻辑前置不变；
  - `BeginScanChannel`/`BeginCameraChannel` 新一轮初始化对应标志为 false，通道释放时复位。

### 为什么这么改

- "PLC 写 0 复位请求"与"写入下一拍新请求"都是**客观发生过的读走结果证据**，边沿记忆让其可被长期信任，
  彻底摆脱"恰好在下一次轮询读到时才算"的窄窗口依赖；点位推进兜底则覆盖"复位 0 被新请求压没、
  从未被读到"的更快扫描场景。
- 保留 `_taskDone` 闸门（V2.13.7 防同相机并发取图/删源血泪不回退）；保留"等真实复位"分支防止
  把 PLC 未读走的结果提前清零（V2.12.5 丢数据红线不回退）。

### 优化点

- 不依赖 PLC 侧改协议/改梯形图，纯上位机防御即可恢复小轮询节拍；
- 扫码/相机两通道口径统一，扫码通道同样消除"复位0被下一拍请求压没"的隐患。

### 同步

- `docs/IrisVision.md`：§5.3 三拍握手补"复位确认边沿记忆"说明、§5.4 相机通道步骤2 更新、第八部分版本；
- 构建通过 + 冒烟 exe 存活。

---

## V2.14.40（2026-08-15）修复"上位机多次触发相机拍照"三个根因

> 现场反馈切型号/热更后相机被同一 PLC 请求触发两次（旧 Task 一次 + 新协调器一次），
>   配合 V2.14.38 触发计数跳变日志可直接定位。代码审查确认三条独立根因路径，全部修复。

### 改动范围

- **`Services/ProductionCoordinator.cs` `DoCameraShot` 失败路径收口写 NG**（根因1，V2.14.40 修订）：
  旧实现 try 块多个失败 return 路径（SetOutputFormat/SwitchProgram/TriggerAndRead 失败、
  防线1/2 检测到 _disposed）都不写 PLC 结果寄存器。若此时协调器换代（切型号/热更），旧 step1
  不再被调用，PLC 结果寄存器保持 0 → PLC 按协议等结果≠0 才复位请求 → 永不复位 →
  新协调器磨合期满后读到请求仍保持 → 再发一次 T2 → 相机被同一请求触发两次
  （若旧 Task 的 TriggerAndRead 内部 T2 字节已写进 TCP 流，相机实际拍照两次）。
  修复：不再"入口抢先写 2"（那会让 PLC 在 T2 判定期间读到中间态 NG、把 OK 件误判 NG——早期方案
  已废弃），改为局部标志 `plcResultWritten`：成功路径"判定即写"置 true，`finally` 里检测
  `!plcResultWritten` 补写一次 NG(2) 收口——任何失败/换代路径 PLC 都有结果可读、能复位请求，
  "写脏新协调器结果"的风险由动态磨合期兜住。

- **`Services/ProductionCoordinator.cs` 启动磨合期改为动态值 `_startDrainMs`**（根因3）：
  原 `StartDrainMs=1200ms` 仅覆盖"旧 Task 正常判定即写（几百 ms）+ PLC 复位请求（~百 ms）"，
  但旧 Task 失败路径耗时 = `ResponseTimeoutMs`（默认 5s），远超 1200ms。磨合期满时旧 Task
  还在等 T2 应答（T2 早已发出、相机已拍照），新协调器受理 → 再发一次 T2 → 双重触发。
   改为 `max(1200, 各相机 ResponseTimeoutMs 最大值) + 1000`，确保磨合期 > 旧 Task 最长可能耗时，
   旧 Task 超时收尾后新协调器才受理。配合失败收口 NG，旧 Task 失败时 finally 已写 NG、PLC 已复位
   请求，磨合期满读到"请求已复位"不重复触发。代价：切型号/热更后晚几秒受理请求（停机操作可接受）。

- **`Services/KeyenceIV4Camera.cs` `TriggerAndRead` / `SendTrigger` 加 `stillAlive` 回调**（根因2）：
  V2.14.36 防线2（DoCameraShot 发 T2 前检查 _disposed）与"实际发 T2"之间存在竞态窗口——
  防线2 检查通过后、TriggerAndRead 内部发 T2 前，协调器可能被 Dispose，T2 仍会发出去。
  新增 `Func<bool> stillAlive` 参数（默认 null=旧行为），在 EnsureConnected 之后、发 T2/T1 之前
  最后一刻调用，返回 false 即放弃触发、不把 T2 字节写进 TCP 流。`DoCameraShot` 调用处传
  `() => !_disposed`，把窗口收敛到最小（检查与发送之间只有几行本地代码，无 IO）。
  DevTestForm 手动触发不传该参数（默认 null），旧行为不变。

### 为什么这么改

- 三条根因相互独立，任一单独存在都会导致双重触发，必须同时修复：
  ① 失败路径漏写 PLC 结果 → PLC 不复位请求 → 新协调器重复触发；
  ② 防线2 竞态窗口 → 旧 Task 的 T2 仍会发出 → 新协调器再发一次；
  ③ 磨合期 1200ms < T2 超时 5s → 旧 Task 还在跑、新协调器已受理 → 两个 Task 并发触发。
- 入口兜底 NG 不检查 _disposed 的思路保留，但实现从"入口抢先写 2"改为"失败路径 finally 收口写 NG"：
  入口抢先写会在每次正常拍照先暴露 2 给 PLC（PLC 读到 ≠0 即复位请求，把 OK 件误判 NG），
  而 finally 收口只在"未判定即写"的失败/换代路径补写 NG，正常成功路径 PLC 只读到最终判定值。
- 修复1 修订说明：GLM 早期"入口即落兜底 NG(2)"方案经审查存在"PLC 在 T2 判定期间读到中间态 2、
  把 OK 误判 NG"的回归风险（PLC 主站周期轮询、读到 ≠0 即复位请求），已改为失败路径收口写 NG——
  既保留"失败/换代 PLC 有结果可复位"的收益，又不污染正常成功路径。
- 仍非完全原子（volatile 读 + 后续 Write），但窗口已小到可忽略；彻底根治需 CancellationToken
  （改动量大，当前未实施，见 TriggerAndRead 注释的展望）。

### 优化点

- 配合 V2.14.38 触发计数跳变检测，现场可直接从日志定位双重触发的强度与时机。
- 动态磨合期自适应相机配置：`ResponseTimeoutMs` 调大时磨合期自动跟涨，无需手改常量。
- `stillAlive` 回调设计向后兼容（默认 null），DevTestForm 等不涉及协调器代换的调用点零改动。

---

## V2.14.39（2026-08-15）FTP 取图"同主名成对"修复：杜绝 jpeg 与 iv4p 跨拍错配归档

> 现场日志暴露的错配：同一相机三拍取图，归档的 jpeg 与 iv4p **总数不同名**——
>   触发计数 33 → 取 `00032.jpeg | 00031.iv4p`；触发 34 → `00033.jpeg | 00032.iv4p`；
>   触发 35 → `00034.jpeg | 00033.iv4p`。jpeg 编号 = 触发计数−1、iv4p = 触发计数−2，
>   恒定差、不是随机。基恩士相机每次触发生成的 jpeg 与 iv4p **必然同主名**（同一次触发
>   产生同名文件对），现场这种"差值固定"的配对说明归档的双格式各来自**不同的两次触发**——
>   照片与当前判定错位，iv4p 复盘数据张冠李戴。

> 根因（`ImageStore.FindLatestPair`，兜底取图路径）：
>   旧实现按扩展名分组，"jpeg 组取修改时间最新 + iv4p 组取修改时间最新"、**不要求同名**。
>   相机推图时 jpeg 与 iv4p 先后到达、目录里堆叠多拍文件，各组各自取最新，就把上一拍的
>    jpeg 与再上一拍的 iv4p 硬凑成"一对"（V2.14.37 事件路径 TryResolveArrivedPair 是按同主名
>   配对的，现场日志里从未命中→全程走 FindLatestPair 兜底→错配必现）。

### 改动范围

- **`Services/ImageStore.cs` `FindLatestPair`（兜底取图路径，ProductionCoordinator.WaitForFtpImage
  与 DevTestForm.ResolveLatestFtpPair 共用）**：
  - **同主名成对红线**：取图以 jpeg 为主体（显示/归档主体），**先按写时间选出最新的一张 jpeg**，
    再以"同主名"配 `.iv4p`（`.jpeg/.jpg` 都算 jpeg、`Path.GetFileNameWithoutExtension` 取主名，
    大小写兼容）——jpeg 与 iv4p 必然出自同一次触发，跨扩展名绝不互相配对；
  - **jpeg 先到即返回、绝不等 iv4p**：相机推图 jpeg 先到、iv4p 迟到（或未推/被误删）时，返回
    `iv4p=null` 直接带走 jpeg（记 WARN）——显示/预览/归档 jpeg 不受影响，**避免 MainForm 显示
    因等 iv4p 被拖到超时**（jpeg 不过来，等一百年 iv4p 也白搭；iv4p 缺了只是少一份复盘副本）；
  - 连 jpeg 都没有（只有孤 iv4p/空目录）→ 返回空结果，由调用方走事件路径/提示。

### 为什么这么改

- **jpeg/iv4p 同主名是相机的硬约束**（每次触发推一对同名文件），配对必须认同主名；
  旧实现"各扩展名各取最新"破坏了这个约束，是错配的直接来源。
- 单靠"最新对"的 mtime 判断拦不住跨拍文件（相机推图有延迟、目录堆叠多拍时 mtime 无法唯一锚定
  本次触发），**同主名第一、mtime 优先 jpeg** 才是可靠的配对方式。
- **显示要的是 jpeg、不是 iv4p**：把"成对完整性"放在"jpeg 新旧"之上，会让 jpeg 先到、iv4p 迟到的
  现场画面迟迟不刷新（显示等 iv4p = 本末倒置）。正确顺序是 **jpeg 最新优先、iv4p 只做同主名随附**。

### 优化点

- 对齐了事件路径（TryResolveArrivedPair 按同主名配对）与兜底路径（FindLatestPair jpeg 优先 + 同主名随附），
  两条取图路径口径一致，不再各自为政；
- **显示零等待**：jpeg 一到（事件或兜底路径）立即返回，显示/预览不等 iv4p（iv4p 只为归档副本附带，
  迟到/缺失不影响画面刷新，解决"jpeg 先到却因等 iv4p 而显示卡到超时"的本末倒置）；
- DevTestForm 复用同一 `FindLatestPair`，功能测试页取图同步修正，无重复实现。

## V2.14.38（2026-08-15）相机触发计数跳变检测日志：现场远程排查"外部第二触发源"辅助

> 需求背景：客户反馈"改了扫码后相机疯狂触发/搜不到NG"，怀疑与扫码枪改动强相关。检查确认扫码枪与
> 相机触发完全隔离（端口：相机 8500 / 扫码枪 9004；指令：PW/T2 vs LON；协调器两条独立通道）——
> 前后没有因果。日志证据：相机 RT 触发计数在两次上位机 T2 之间跳变 +10/+84/+76/+159（正常每次
> T2 只 +1），证明存在**外部第二触发源**周期性高频触发相机（疑似相机定时连拍/PLC 硬件触发/其他软件
> 连相机触发），这正是"NG 拍到错图、判定与结果错配"（连锁引发现象）的根因。
>
> 为让现场远程排查有直接的量化证据，本次在相机 T2 应答里**透出触发计数并做跳变检测**——部署后客户
> 一翻日志即可确认"是否有外部触发源、触发多狠"。

### 改动范围

- **`Services/KeyenceIV4Camera.cs`**：
  - `TriggerReadOutcome` 新增 `TriggerNo`（详细格式 `RT,计数,OK,...` 的第 1 字段 = 相机合计触发编号，
    相机每次实际触发 +1，含外部触发源；标准格式/解析失败为 -1）；
  - `ParseResult` 解析第 1 字段填充 `TriggerNo`（仅详细格式可用；不影响判定逻辑）；
  - `TriggerAndRead` 维护每相机 `_lastTriggerNo`，对照本次读数：**跳变 >1** 记 WARN
    "检测到触发计数跳变：X→Y（两次上位机T2之间被外部额外触发 N 次，疑似第二触发源/定时连拍…）"；
    **计数回退**（相机断电重启/计数复位）另记 WARN，正常每次 +1 不刷日志。

### 为什么这么改

- **把"外部触发源"从推断变成可读日志**：此前只能靠人工翻 RT 帧计数做推断；现在程序自动对照
  两次 T2 读数，跳变即告警，数值直接标出"被外部额外触发 N 次"——现场/远程一翻 Logs 就能定位，
  不用再逐条对数。
- **不误报**：只在有有效计数且上次已取到值时判断；首次触发、标准格式、读取失败一概跳过；
  计数回退单独归类（断电复位，不是外部触发），便于区分。

### 优化点

- 对正常生产零干扰：正常每次 +1 不产生任何日志，节拍/握手协议不动；
- 与 V2.14.37（取图事件路径优先）互补：一个定位"外部触发源存在及强度"，一个缓解"照片错配"；
- 兼容所有既有格式：详细/标准格式、旧配置、热更重建均无需迁移。

## V2.14.37（2026-08-15）相机 FTP 取图"事件路径优先"：缓解第二触发源导致的照片错配

> 需求根因（现场排障，与 V2.14.34/35/36 同源问题的另一面）：上相机存在**第二个触发源**（非上位机
> T2，疑似硬件 I/O/PLC 同步/相机定时连拍）高频并发拍照。外源把图高速堆进 FTP 取图目录后，
> `WaitForFtpImage` 原有的"重扫目录取**修改时间最新**的一对"会被**别的枪/早已堆叠的旧图**顶掉——
> 现场实测"窗口14 的 T2 触发 03375 应对应 ≈00374，却取到 00356（≈18 枪前）"；照片与本枪判定错配的
> 直接后果就是**显示/归档的图与 PLC 拿到的结果对不上**（NG 图配 OK 徽标）。取图链路对"本枪拍了什么"
> 的贴合度不足是纯上位机侧可修的环节，故本次收紧取图来源。

### 改动范围

- **`Services/ProductionCoordinator.cs`** FTP 取图改为"**watcher 事件实际路径优先**"：
  - `OnFtpFileArrived` 事件回调新增记忆"事件实际到达的文件路径"（`_ftpArrivedPath[相机下标]`，
    事件可能先到 jpeg 或先到 iv4p，两格式都以"同名文件"为线索配对）；
  - `WaitForFtpImage` 每拍先 `TryResolveArrivedPair`（用事件文件在主名目录里找同名的 jpeg+iv4p，
    并校验 jpeg `IsNewerThanTrigger` 新于本枪触发时刻），**命中即取**，不再只看"目录修改时间最新"；
  - 事件路径为空/配对文件缺失/已被外源覆盖/早于触发时刻 → 才回退原有"重扫目录取最新对"兜底
    （`ImageStore.FindLatestPair`），超时兜底逻辑不变。

### 为什么这么改

- **"修改时间最新 ≠ 本枪刚拍的图"**：外源高频推图时目录最新文件大概率是外源那枪的，
  只有"事件真正报告到达的那个文件"才最贴近"本相机本枪新推的图"——用事件路径配同名 iv4p，
  命中率远高于盲扫目录。
- **mtime 校验必须保留**：防止落到"上一拍残留/外源旧图"（早于本枪触发时刻的事件文件直接放弃）；
  但若外源也在本枪 T2 之后持续推图，事件路径仍可能放开——那是外源问题的固有局限，
  **根治仍需现场停掉第二个触发源**，本处只做上位机侧缓解。
- **兜底完整保留**：事件漏报/路径被覆盖时行为与旧版完全一致（扫目录 + 超时兜底），不失图。

### 优化点

- 显示/归档图与本枪判定的错配概率显著下降（日志新增"命中 watcher 事件实际文件"可见命中了哪条路径）；
- 对外源问题期间，窗口显示、存图目录（OK/NG 归类）都能对齐本枪判定，配合 V2.14.34（判定准确）成对生效；
- 不引入新配置、不改握手协议，冷/热更都兼容。
- 附：追加归档 `docs/相机响应错位修复方案.md` 第九部分——"改了扫码后相机疯狂触发/搜不到NG"因果排查结论
  （代码隔离证据 + 日志触发计数跳变证据 + 现场排查清单），厘清客户误解：相机连拍源于外部第二触发源，
  与扫码枪 V2.14.30~33 改动无原因关系，现场需停掉该触发源复测。

## V2.14.36（2026-08-15）协调器重建换代守卫 + 启动磨合期：杜绝"切型号/热更瞬间相机被连续触发"

> 需求根因（紧接 V2.14.35 的另一条独立路径）：V2.14.35 封的是**单个协调器内** `System.Threading.Timer`
> 回调重入导致同一请求触发两遍；但**协调器重建**（主界面切型号 `SwitchModel` / 配置保存热更
> `ApplyRuntimeConfig` 都会 `Dispose` 旧协调器、瞬时 `new` 并 `Start` 新协调器）会完整丢掉"请求正在
> 处理中"的认领状态。旧协调器在途的相机拍照 Task（`Task.Run(DoCameraShot)`）**没有任何取消机制**，
> `Dispose` 只挡得住轮询入口、挡不住已逃逸的拍照线程；此刻 PLC 请求寄存器往往还是旧值（上一代还没
> 写完结果/PLC 还没复位），新协调器 Start 后 100ms 一读→又对同一个点位 `BeginCameraChannel`→两个
> Task 对同一请求连发 T2（相机重复拍照）+ 两套"判定即写→FTP 取图→归档→删源"并发互删对方源文件
> （窗口错乱）。V2.14.35 重入互斥对这种"两个协调器先后各认领一次"的场景无效。

### 改动范围

- **`Services/ProductionCoordinator.cs`** 新增"换代守卫 + 启动磨合期"：
  - **启动磨合期（防新协调器二次受理）**：新增 `_startUtc`（构造时刻）、`StartDrainMs=1200ms`、`_drained`；
    `PollNewRequest` 入口在磨合期内一律 return 不认领新请求（过点置 `_drained` 永久放行）——给上一代
    在途 Task 留出"写完 PLC 结果 → PLC 主站读走结果并复位请求"的时间窗，磨合期后读到"请求已复位"
    自然不再触发；若请求仍保持（上一代确未处理完）再正常受理，不丢请求。
  - **`DoCameraShot` 三道换代守卫（防旧 Task 继续动作）**：① try 开头检查 `_disposed` → 放弃触发收尾；
    ② 发 T2/T1 前检查 → **绝不把触发指令发出去**（相机不会重复拍）；③ 判定即写之后、取图/归档/删源/
    显示之前检查 → **判定即写保留**（结果照落 PLC，PLC 能复位请求，这是防二次触发的另一半关键），
    但**跳过取图/归档/删源/显示**（旧 Task 再去做会与新 Task 并发取图、互删 FTP 源、把图发到已经
    重建的窗口矩阵上；宁可这半拍无存档图，也不让两代并发捣乱）。

### 为什么这么改

- **"重建即丢认领"是根**：请求在 PLC 寄存器上持续保持（三拍握手期间不清零），只要新协调器比旧 Task
  先读到它就会二次触发；两个层面必须同时堵——新协调器磨合期"晚点受理" + 旧 Task `_disposed` "立即刹车"。
- **守卫 3 保留判定即写而非整体放弃**：切型号时 `_plc` 是复用的（DataStore 不重建），旧 Task 把拍好的
  结果写进去 → PLC 读到结果复位请求 → 新协调器磨合期满后读到 0 不再触发，这半拍"只拍一次、结果无损"；
  若判定即写也被跳过，PLC 就永远等不到结果、磨合期后反而被迫再触发一次。
- **守卫 1/2 放在相机指令之前**：一旦 T2 真的发出去相机就拍了，无法收回，所以要么在 OF/PW 前、要么
  在触发前拦截；两层都拦（OF/PW 也是通讯，最坏情况只浪费一次不触发的指令，绝不浪费照片）。

### 优化点

- 磨合期只影响"新协调器刚建好的前 1.2s"，且 PLC 请求持续保持、晚受理不丢请求，对正常开机/换型无感知；
- 换代瞬间的现场行为收敛为：旧 Task 若还没触发 → 完全不触发（新协调器接手完整拍）；若已触发 → 结果照落
  PLC、图缺失半拍（罕见瞬间、可接受），但**绝不并发双触发、绝不并发取图删源**；
- 日志可观测：三条守卫各留 Info 日志（"协调器已换代（…放弃触发/触发前放弃/跳过取图…）"），现场一翻
  Logs 就能确认是哪条路径生效。

## V2.14.35（2026-08-15）PLC 轮询回调加重入互斥：杜绝"同一 PLC 请求被重复触发相机"

> 需求根因（现场排查）：`PositionTimer_Tick` 用 `System.Threading.Timer` 每 100ms 轮询 PLC 请求，
> 而 `System.Threading.Timer` 不会等回调结束再起下一次——某次回调执行超 100ms（PLC 从站断线重建
> `EnsureConnected` 建站耗时、系统负载高、日志写盘卡顿等）时回调会【并发重入】。重入的回调若同时
> 看到"空闲(`_activeCh==ChNone`) + 同一个 PLC 请求≠0"，会重复调 `BeginCameraChannel` → 开多个
> Task 对同一请求连发 T2 → 相机同点位重复拍照、重复取图/归档/删源（并发删彼此刚归档的图，
> 窗口错乱）——这是上位机侧潜在"连续触发相机"的可修 bug。

### 改动范围

- **`Services/ProductionCoordinator.cs`**：新增 `_polling` 字段（Interlocked 原子"入场令牌"），
  `PositionTimer_Tick` 入口用 `Interlocked.Exchange(ref _polling, 1)` 串行化——拿不到令牌
  （上一个回调还没结束）直接 return 跳过本次，`finally` 里归还令牌。一次只放一个回调进轮询体。

### 为什么这么改

- **定时器重入是 `System.Threading.Timer` 的本性**：回调执行 > period 必然并发重入，轮询体里
  又是"先读空闲、后读请求"两步非原子，两个并发回调必然对同一请求各触发一遍——只能从入口加互斥根治。
- **选"跳过"而非"阻塞等锁"**：PLC 请求在三拍握手期间保持（点位不清零），跳过的这一拍下次还能读到
  同一请求，绝不丢请求——用"丢一拍"换"绝不再重入双触发"；也不占线程池线程陪着卡住的回调等锁。

### 优化点

- 正常运行时回调本身体量 < 几 ms，令牌进出几乎零开销，100ms 周期不受影响；
- 故障时（轮询慢）优先保证"一个请求只被触发一次"，宁可少一拍轮询，也不重复拍照混图；
- 与既有 `_activeCh`/`_taskDone` 的"通道互斥"语义叠加：请求级互斥 + 通道级互斥两道防线。

## V2.14.34（2026-08-15）相机响应错位根治：指令↔应答配对，杜绝"相机 NG 被报 OK"

> 需求根因（日志推演）：基恩士无协议 TCP 是"一指令一应答"的松散协议——应答帧（`PW`/`RT,...`/
> `ER,...`）里**没有任何字段标明它应答的是哪条指令**，只能靠上位机按顺序等。现场实测日志出现大量
> 串位：`18:26:08 发 PW,019 → 读到 RT,02840,NG,...`、`18:26:14 发 T2 → 读到 PW`、
> `18:26:39 发 PW,022 → 读到 RT,02911,OK,...`、`18:26:57 发 PW,024 → 读到 ER,T2,03`。机理：
> T2 判定窗口长（200ms~5s 不定），相机在节拍下回帧晚，上一拍滞留的旧应答（可能正是"OK"帧）被
> `SendCommandAndReadLine`"读到什么算什么"错当成当前指令的应答，最严重能把实判 NG 顶掉、误写
> PLC=1(OK)——"指令乱掉了"。

### 改动范围

- **`Services/KeyenceIV4Camera.cs` `SendCommandAndReadLine` 重构（三层防御，根治错位）**：
  ① **发指令前排空输入缓冲残留**：`while (_stream.DataAvailable)` 把流里已可读的旧应答全部读掉，
  从空缓冲开始等本条应答（只读"此刻已可读"，不等待，正常时瞬间返回，绝不影响节拍）；
  ② **应答配对校验**：新增必填参数 `expectedPrefixes`，读到一行后校验"开头是否命中期望前缀
  （`RT`/`PW`/`OF`/`PR`/`T1`/`ER`），命中才算本条指令应答返回给调用方；读到不匹配的行（残留/串位帧）
  记 Warn 日志后**丢弃、继续读**直到读到匹配行或超时——`ER` 一律视为合法应答（它是本条指令的错误
  回执，要交给调用方判失败，不能当残留扔掉）；③ 仍超时 → 返回 null + `MarkDisconnected`，调用方
  走既有"失败=NG"路径不变。
- **5 个调用点传入对应期望前缀**：`TriggerAndRead`→`RT`/`ER`、`SwitchProgram`→`PW`/`ER`、
  `ReadProgramNo`→`PR`/`ER`、`SetOutputFormat`→`OF`/`ER`、`SendTrigger`→`TriggerCommand`自身/`ER`。
- **`ParseResult` 详细格式判定收紧**：不再只认第 2 个字段，改为**扫描响应里所有明文 OK/NG 字段**，
  任一字段精准文本为 NG 即判 NG（复合工具判定下"任一工具不良=整体不良"，绝不放行）；无 NG 且有
  明文 OK 才判 OK；完全没有明文 OK/NG 才回退标准格式逐位判定（旧行为不变）。

### 为什么这么改

- **"指令乱掉"的根因不在指令序号、在读方不校验**：协议层无应答配对能力是既定事实，唯一能治本的
  就是上位机"发前清残留 + 读后验前缀"，从机制上保证`读到的那行必须是本条指令的应答`，而不是赌
  TCP 缓冲里恰好只剩本条应答。
- **排空在上位机侧即可根治，不动相机**：不需要改相机程序、不用加寄存器号防混淆。现场相机不用升级，
  上位机新版本即自愈。
- **判定收紧防滚雪球误放行**：即使出现极端残留（读到旧帧），扫描全字段的 NG 判定也比"只看第 2 字段"
  更保守——哪怕复合判定里 NG 位在第 5 个字段，也能被抓住，杜绝"实判 NG 被误报 OK"。

### 优化点

- 节拍无损：排空只读"已可读"数据、无等待；前缀校验只在读到非匹配行时多读几行，正常情况下
  `Read` 第一次就到正确应答，与旧实现性能等价。
- 保留旧行为兜底：期望前缀为 null/空数组时退回"读到一行就用一行"（完全兼容未传参的旧调用）；
  标准格式响应（纯 0/1 位图、无明文 OK/NG）不受影响。
- 日志可观测：丢弃残留帧记 Warn（"残留/串位帧已忽略（等待第 X 条指令的真应答）"），现场排查
  错位一眼可见。

> 需求（现场）：产品必须有 SN 号，扫码枪读码失败/超时后**一定存在人工补录环节**。PLC 侧协议定为：
> 上位机只写 1/2，**PLC 拿到 40004=2 会死等补录**（不复位请求、不判 NG），直到上位机把 2 覆盖成 1
> 才走 OK 流程继续。现场实测发现：扫码失败上位机写了 2 后，操作员补录完成**只置了 `_serialReceived`
> 标志、没把结果寄存器 2 改写成 1**——PLC 一直死等 2，流程卡死，这就是"补录完 PLC 拿不到 1"的根因。

### 改动范围

- **`Services/ProductionCoordinator.cs`**：新增 `_scanResultWritten` 字段记录"本轮扫码结果已写入
  PLC 的值（0=未写/已复位，1=OK，2=NG）"，在 `StepScanChannel` 各写结果处同步记账、`BeginScanChannel`
  新一轮置 0。**核心修复（步骤1 补录覆盖）**：PLC 死等 2 期间，若检测到 `_scanResultWritten==2 &&
  _serialReceived`（操作员经 `SetManualSerial` 补录完成），立即 `WriteScanResult(1)` 把 40004 从 2
  覆盖为 1 并消费标志，PLC 读到 1 才复位请求继续；没补录则继续死等（产品必须有 SN，不跳过本件）。
- **`Views/ScannerFailForm.cs` / `Views/MainForm.cs`**：弹窗语义同步——【稍后处理】不再是"本件按 NG 放行、
  等下一拍"，而是"暂不补录、PLC 死等 2"，操作员稍后经主界面【人工补录】按钮补录、协调器覆盖成 1
  流程才继续；【人工补录】路径不变（弹 SerialInputForm → `SetManualSerial`）。
- **注释同步**：`IScanner`/`ScannerService`/`ScannerTcpService`/`AppConfig.ScanConfig.IgnoreScanTexts`/
  `SettingsForm` 里的"立即上报扫码 NG(2)"措辞统一改为"立即把结果写 2 通知 PLC（PLC 死等人工补录）"，
  避免将来维护者误读为"2=最终 NG 放行"。

### 为什么这么改

- **协议配合点收敛到一个**：PLC 只认 1/2；扫码失败/超时上位机照旧写 2（节拍不受影响），PLC 死等
  = 天然的"补录窗口"。上位机只需在死等期间补录覆盖，无需引入第三个结果值，协议改动最小。
- **覆盖只在死等期发生**：`_scanResultWritten==2` 才可能覆盖，正常 OK(1) 路径不会误触发；PLC 死等
  期间结果寄存器就是 2，覆盖不干扰其他状态，语义安全。
- **产品必须有 SN 的业务语义落地**：不再有"超时即 NG 放行"（原 ScanWaitMs 超时写 2 后 PLC 读走即
  下一拍），现在超时/失败写 2 后流程**强制停在扫码**，直到补录完成写出 1——从机制上保证每件都有 SN。

### 优化点

- 补录窗口充分：PLC 死等多久都可以，操作员不用抢着在 PLC 读结果前补录。
- 现场无需改扫码结果的含义/寄存器，只需 PLC 梯形图加"读到 2 死等"一条判断（PLC 侧已做）。

> ## V2.14.32（2026-08-15）扫码枪读码失败弹窗提醒

> 需求（现场）：V2.14.30 加了"读码失败文本过滤 + 快速上报扫码 NG"，操作员从标题栏/日志能感知
> 失败但仍可能没注意——扫码枪持续读码失败时（没连上/激光未开/条码太模糊），希望**弹窗主动提醒**
> "扫码枪异常，请先检查扫码枪或进行人工补录"，避免坏枪状态下一拍接一拍全 NG 才被发现。

### 改动范围

- **新增 `Views/ScannerFailForm.cs` + `ScannerFailForm.Designer.cs`**：扫码枪异常提醒对话框
  （外观对齐 LoginForm：顶部蓝横幅 + 白内容面板 + 蓝主按钮）。文案列出检查要点
  （连接线缆/TCP 是否在线、激光是否正常、条码是否清晰可读），附读到的失败文本（可空）；
  两个按钮：**【人工补录】**（蓝色主按钮，DialogResult.OK，回车可触发）与**【稍后处理】**
  （白色次按钮，DialogResult.Cancel，Esc 可触发）。
- **`Views/MainForm.cs`**：订阅每台扫码枪的 `ScanFailed` 事件（`SubscribeRuntimeEvents` 里与
  `SerialNumberScanned` 并列挂线，热更照常生效）→ 切回 UI 线程弹 `ScannerFailForm`；
  点【人工补录】时顺手经过 `PromptManualSerial()` 打开手动录入对话框，把失败这一件直接接手。
- **弹窗节流（重要）**：扫码枪持续失败会连发 `ScanFailed`，若每次弹窗会打断生产。新增
  `_lastScannerFailPromptUtc` 记录上次真实弹窗时刻，**30 秒内重复失败只进日志、不再弹窗**
  （`ScannerFailPromptThrottle`），给操作员留处理时间又不刷屏。
- **今日不再提醒（V2.14.32 增强，现场反馈）**：`ScannerFailForm` 新增 **☐ 今日不再提醒** 复选框，
  勾选后点任一按钮关闭，MainForm 记录 `_scannerFailMuteDate = DateTime.Today`——**当日后续扫码枪
  失败一律不再弹窗**（跨多个弹窗实例全局生效、次日自动恢复），适合"枪已坏但已安排维修、不想被
  持续弹窗打扰"的现场场景；屏蔽期间业务照跑：扫码 NG 判定照旧、日志照记，只是不弹窗。

### 为什么这么改

- **弹窗与"快速 NG"职责分离**：协调器的 `OnScannerFail`（V2.14.30）只管业务——置失败信号立即
  上报扫码 NG(2)；MainForm 的 `OnScannerFailPrompt` 只管"人看的提醒"，两者各自订阅 `ScanFailed`、
  互不干扰，UI 提醒慢半拍/被节流/被"今日屏蔽"都不影响 PLC 侧判定。
- **"今日不再提醒"只屏蔽 UI、不动业务**：勾选后只是 `OnScannerFailPrompt` 提前返回不弹窗，
  协调器照常快速 NG、日志照常记录失败文本——现场维修期间产线判废照旧、又不被弹窗轰炸。
- **事件在后台线程触发**，一律先 `BeginInvoke` 回 UI 线程再弹模态窗，严守"UI 线程禁 IO、
  后台线程禁碰 UI"红线；模态弹窗只在 UI 线程排队，后台协调器/扫码枪/相机轮询不受阻塞。
- **不漏掉真码**：`ScanFailed` 与 `SerialNumberScanned` 是不同事件，半路弹窗不会吞掉后到的真码。

### 优化点

- 节流 30 秒弹一次，现场扫码枪持续故障时不会弹窗轰炸；日志保留每次失败原始文本便于定位（是哪台枪、
  什么错误串）。
- "今日不再提醒"给维修期操作员留出安静空间，次日自动恢复、无需手动开。

> 需求（安全）：发布版 exe 没做任何混淆，用 dnSpy/ILSpy 打开就能看到全部类名/方法名/IP地址/
> 寄存器号/相机指令，等于把整套业务逻辑和现场参数原样送人，反向破解零门槛。
> 要求：给发布版加代码混淆，让反编译工具只能看到无意义的名字，提高逆向成本。

### 改动范围

- **新增 `IrisVision/tools/Obfuscar/Obfuscar.Console.exe`**：免费开源混淆器本体（离线版，
  直接拷入项目，不依赖 NuGet——与"第三方库拷 libs 离线引用"同一依赖策略）。
- **新增 `IrisVision/obfuscar.xml`** 混淆配置：
  - `KeepPublicApi=false`：公开/私有类型、方法、字段、属性、事件**全部重命名**成 A.a/A.b 类乱码名；
  - `HideStrings=true`：所有字符串字面量加密（运行时解密），反编译看不到设备 IP、PLC 寄存器地址、
    相机指令、密码逻辑等明文；
  - **`SkipNamespace name="IrisVision.Models*"`**：配置模型命名空间**整体跳过**（含全部成员）——
    原因：`ConfigStore.Save` 用小驼峰（CamelCasePropertyNamesContractResolver）把 AppConfig 序列化为
    `appconfig.json`，**属性名 = json 字段名**；若混淆属性名，新程序写出的 json 字段名与现场既有配置
    对不上、旧配置读不回、再保存格式错乱。这是混淆**唯一必须豁免**的业务命名空间（铁律）;
  - 只混淆主程序集 exe，第三方 dll（Newtonsoft.Json/NModbus）不列入不混淆。
- **新增 `IrisVision/build-obfuscated.ps1`** 一键发布脚本（UTF-8 BOM，PowerShell 5.1 中文安全）：
  ① MSBuild Release 构建 → ② 跑 Obfuscar 混淆 → ③ 把第三方 dll + exe.config 拷进发布目录 →
  ④ 启动混淆版 exe 做 6 秒"进程存活"冒烟。产物：`bin\Obfuscated\`（含混淆后
  IrisVision.exe + Newtonsoft.Json.dll + NModbus.dll + IrisVision.exe.config + Mapping.txt）。
  日常 Debug 构建**不受影响**（照旧直接出 bin\Debug）。
- **`Views/MainForm.cs`**（`SendMessage`）：`[DllImport("user32.dll")]` 补显式
  `EntryPoint = "SendMessage"`——P/Invoke 默认按【C# 方法名】找 user32 导出函数，混淆把方法名改成
  乱码后不加显式 EntryPoint 会在调用时直接 DllNotFoundException（标题栏滚动见不到）。

### 为什么这么改

- **选 Obfuscar**：主流开源、.NET Framework 原生支持、命令行零配置部署（单体 exe，拷进 tools 就能用）、
  对 WinForms 兼容性好，符合项目"离线可编译、不依赖 NuGet restore"的硬约束。ConfuserEx 强度更大但
  依赖 NuGet 包/命令行参数多、对新 .NET 版本坑多，本项目离线场景不适用。
- **只混淆发布版、Debug 版留原名**：现场/开发调试靠 Debug 版 + 日志定位问题（混淆版 PDB 失配无法
  正常断点），所以混淆做成独立发布脚本，不进常规构建。
- **豁免 Models 是"双保险"**：appconfig 字段名兼容 + 现场已有 json 不受影响；`HideStrings` 对字符串
  是可逆加密（运行时解密），不解决"机密硬编码"问题——本项目无硬编码机密，安全。

### 验证

- Release 构建通过（两次）；Obfuscar 混淆产物生成成功（类型名 95 个全变 A.a 乱码，`Program` 已被重命名，
  `IrisVision.Models.AppConfig` 及其属性名 `Cameras/Plc/ProductModel/...` 原样保留）。
- 冒烟：混淆版 exe 启动 6 秒存活 + 日志正常（BuildServices 建 2 台相机、扫码头 TCP 连接、PLC 从站建站
  全部走通）。
- **配置兼容性端到端验证**：准备一份含独特 IP `10.1.1.99:8500` 的 `appconfig.json`，分别用未混淆版与
  混淆版启动，两个版本日志都正确读到 `BuildServices 共 1 台相机：10.1.1.99:8500`——证明 json 反序列化、
  字段名兼容性在混淆前后一致，现场旧配置可无缝升级。
- P/Invoke 加固：`SendMessage` 显式 EntryPoint 编译通过，混淆后程序启动/运行正常（冒烟存活即验证
  user32 调用链未断）。

### 文档同步

- `docs/IrisVision.md`：第八部分版本记录新增 V2.14.31；README.md 增混淆章节；
- `AGENTS.md`：构建命令补混淆发布脚本、依赖策略补 tools/Obfuscar、新增"混淆豁免 Models 命名空间"红线；
- `CHANGELOG.md`：本版本（V2.14.31）。

---

## V2.14.30（2026-08-15）扫码枪读码失败文本过滤 + 读码失败快速上报扫码 NG

> 需求（现场）：基恩士 SR 扫码枪在**读码失败/读取超时**时，会按扫码枪自身配置把错误字符串
> （现场实测 `ERROR`、`ER,READ,00` 等）当成一条普通"条码"推给上位机。此前上位机照单全收把
> `ERROR` 当真 SN：标题栏"序列号:"显示 ERROR、`LatestSerialNumber=ERROR`、上报扫码 OK(1) 进入
> 后续相机拍照、存图目录出现 `{SN}=ERROR` 的脏目录——一个坏码污染整个检测件。
> 要求：① 上电真给 ERROR 时**不当序列号用**（不显示、不进流程、不存 ERROR 目录）；
> ② 扫码枪明确报告读码失败后应**立即上报扫码 NG**，不要干等 30s 扫描超时（现场节拍拖死）。

### 改动范围

- **`Models/AppConfig.cs`（`ScanConfig`）**：
  - 新增配置 `IgnoreScanTexts`（默认 `ERROR,ERR,NG,NOREAD`）：读码失败/状态文本过滤名单，
    逗号/中文逗号/分号/顿号分隔、忽略大小写；以 `*` 结尾的项 = 前缀匹配（如 `ER,*` 命中
    `ER,READ,00`），**精确匹配不误伤同前缀真码**（`ERROR123` 是真码照收）。留空 = 不过滤。
  - 新增判断方法 `IsIgnoredScanText(string)`：空白文本同样判为无效（双保险）。
- **`Services/ScannerTcpService.cs`（收码层）**：ReadLoop 切行后先过 `IsIgnoredScanText`——
  命中即**不触发 `SerialNumberScanned`**（序列号框/协调器都收不到、不存 `{SN}=ERROR` 脏目录）、
  记 WARN 日志，改触发新增的 **`ScanFailed` 事件**（扫码枪工作线程）；不命中照旧当真码推。
- **`Services/ScannerService.cs`（串口实现）**：DataReceived 切行后同一套过滤 + `ScanFailed`（串口枪
  同样有 ERROR/NG 状态文本，两实现行为一致）。
- **`Services/ProductionCoordinator.cs`**：
  - `AttachScanners` 成对 hook/unhook `ScanFailed`（复用既有 `_scanHooked` 开关，防热更/关闭悬挂）；
  - 新增 `OnScannerFail`：置"本件读码失败"标志 `_serialErrorSeen` + WARN 日志；
  - `BeginScanChannel` 新一轮开始清 `_serialErrorSeen`（防上一轮残留误判）；
  - `StepScanChannel` 等 SN 分支**先判定真码、再判失败信号**：
    `_serialReceived`（真码）优先 → OK；`else if (_serialErrorSeen)` → **立即上报扫码 NG(2)**
    并清标志（不等 `ScanWaitMs` 30s 超时）；最后才是超时 NG 兜底。三个分支都先写型号再写结果，
    与既有流程一致。
- **`Views/SettingsForm.cs`**：扫码枪 **TCP 表 + 串口表**均新增"忽略文本"列（`IgnoreScanTexts`），
  建列/加载行 `LoadScannerRows`/收集行 `CollectScannersFromGrid` 三处对应补齐；漏填的单元格
  收集时回填默认名单。

### 为什么这么改

- **错误文本当条码是基恩士 SR 无协议模式的固有行为**（无协议=透传任意文本，读码失败也照推），
  无法在扫描头侧关闭，只能上位机收码层识别拦截——过滤名单放在 `.Trim()` 之后做**精确匹配**
  是最安全的：不误伤真实以 ERROR 开头的条码（若真码恰巧叫 ERRORxxx，默认名单不拦它）。
- **不直接删掉错误行而是触发 `ScanFailed`**：单纯丢弃会导致"没扫到码 → 超时 NG"（等 30s）；
  既然扫码枪已明确报告失败，把"失败已知"传给协调器就能**一拍立即 NG**，PLC 那一拍不用空等，
  生产节拍不受坏码影响（真码 `_serialReceived` 优先级更高，避免"先报过失败、后又补扫到真码"
  的场景被误判 NG）。

### 验证

- MSBuild Debug/AnyCPU 构建通过（两次，含设置窗体加列后）。
- 防错推演：TCP 扫码枪推 `ERROR` → 日志"读码失败/状态文本「ERROR」已忽略"、序列号框不更新、
  等 SN 阶段立即上报扫码 NG(2)、无 `{SN}=ERROR` 目录；推 `ERROR123`（真码）→ 照常收；名单配
  `ER,*` → `ER,READ,00` 命中拦截；`IgnoreScanTexts` 留空 → 恢复旧行为不过滤；
  设置窗体留空该列保存 → 自动回填默认名单。

### 文档同步

- `docs/IrisVision.md`：第三部分（3.1 配置示例 / 3.2 过滤说明 / 3.4 校准清单新增校验项）、
  第一部分（3.2 序列号新增"读码失败自动识别"）、第八部分"换场地怎么改"+ 版本记录（V2.14.30）；
- `README.md`：可配置项"扫码枪"两表各补 `ignoreScanTexts` 行；
- `AGENTS.md`：扫码枪通讯约定追加"读码失败文本过滤"红线段；
- `CHANGELOG.md`：本版本（V2.14.30）。

---

## V2.14.29（2026-08-15）产品型号配置弹窗：废除自动"* 新行"（防删行异常）+ Delete 键显式接管

> 需求（现场报错）：ModelIndexEditForm 报"程序发生未处理异常:无法删除未提交的新行"——
> DataGridView 自带"* 新行"编辑到一半（未提交）时被删除会抛 InvalidOperationException；
> 且 Delete 键删除此前只依赖 DataGridView 内建行为（只删 SelectedRows，"选中"列勾选的行会漏），
> 行为隐式不可控。要求：① 不做自动新增行、加显式【新增】按钮（放删除按钮左边），只有点了
> 新增才加行；② Delete 键也要能删"选中"列勾选的行。

### 改动范围

- **`ModelIndexEditForm.Designer.cs`**：
  - `grid.AllowUserToAddRows` true→**false**（关闭"* 新行"，从源头消除"无法删除未提交的新行"异常）；
  - 新增蓝色系按钮 `btnAdd`（"新  增"，宽 108，放在右上方【删除选中】左边，蓝=加、红=删对比）；
  - 三处注释（类头布局图 / grid 说明 / btnDelete 说明）同步更新。
- **`ModelIndexEditForm.cs`**：
  - 新增 `BtnAdd_Click`：追加空行（序号 0、型号名留空）并把光标聚焦到型号名格；
  - 删除逻辑抽成共享方法 `DeleteRows()`：优先删"选中"列勾选的行 → 无勾选回退选中行，
    一律跳过 `IsNewRow`、按索引从后往前删、`Distinct()` 防勾选与选中重叠；
  - 按钮 `BtnDelete_Click` 改调 `DeleteRows()`（返回 false 才弹提示）；
  - **`Grid_KeyDown` 显式接管 Delete 键**（V2.14.29）：与按钮共用 `DeleteRows()`，勾选行按
    Delete 同样全删；`grid.IsCurrentCellInEditMode=true`（正在编辑单元格文本）时放行给编辑控件
    当删字符，不删行；处理完 `e.Handled=true` 阻止内建删除二次执行。

### 为什么这么改

- 自动"* 新行"在"已输入内容但未提交"状态下，`grid.Rows.RemoveAt(新行)` 会抛
  "无法删除未提交的新行"——WinForms 对未提交新行的删除是禁止的。字段删掉它、改为显式按钮
  新增后，加行/删行全由我们代码控制，行为确定性、零异常风险。
- DataGridView 内建 Delete 只删 `SelectedRows`，"选中"列勾选的行不在选中集合内会漏删；
  显式接管后与按钮同一套逻辑，勾选多行按 Delete 也能全部删掉，体验一致且可控。

### 验证

- MSBuild Debug/AnyCPU 构建通过；冒烟启动存活。
- 防错推演：勾选 2 行按 Delete → 两行全删；只在单元格内编辑文本按 Delete → 只删字符不删行；
  点【新增】→ 表格加一行空行；取消关闭 → 新增行丢弃、原配置不变。

### 文档同步

- `docs/IrisVision.md` 第一部分（产品型号配置弹窗：新增按钮 + Delete 键共用删除逻辑）；
- `AGENTS.md` 文件导航表（ModelIndexEditForm 描述更新）；
- `CHANGELOG.md`：本版本（V2.14.29）。

---

## V2.14.28（2026-08-15）新检测件扫码时清零标题栏计数（总数/OK/NG）

> 需求：MainForm 标题栏的"总数 / OK / NG"是统计**当前一个检测件**的检测点数，
> 但此前只在检测完成后累加（`UpdateCountsTitle`），从不清零——随着生产持续，
> 计数会无限累加，失去"当前工件检测点"的意义。扫码=新的检测件到位，必须在
> 新一轮开始时就清零，重新统计当前工件的检测点总数与 OK/NG 点数。

### 改动范围

- `MainForm.OnRoundStarted`（收到 PLC 扫码请求 40001=1、新一轮生产启动时触发）：
  在原有"清空各窗口图片"基础上，新增**计数清零**——`_total/_ok/_ng` 全部归 0 并
  刷新标题栏；之后每台相机检测完成再逐点重新累加（`UpdateCountsTitle` 不变）。

### 为什么这么改

- `RoundStarted` 事件（`ProductionCoordinator.BeginScanChannel`）恰好是"扫码请求到达、
  本轮生产启动"的时点，与"扫码=上新的检测件"语义一致，且事件已按既有约定
  `BeginInvoke` 回 UI 线程（线程安全），在此清零不新增跨线程风险、不阻塞轮询线程。

### 验证

- MSBuild Debug/AnyCPU 构建通过（`IrisVision -> ...\bin\Debug\IrisVision.exe`）。
- 冒烟逻辑：收到 PLC 扫码请求 → 窗口图片被清空、计数归零 → 相机判定返回后	从 0 开始逐点累计。

---

## V2.14.27（2026-08-15）新增 CommonLib 通用设备通讯库（PLC/相机/扫码枪/图片存储抽取封装）

> 需求：把 IrisVision 里四类底层通讯/存储服务（汇川 PLC Modbus TCP 从站、基恩士 IV4 相机、
> 基恩士 SR 扫码枪、图片 FTP 归档与定期清理）抽取成独立类库 `CommonLib/`，目标是——
> **换新客户、做新界面时底层服务一行不改，只写 UI 和业务编排**；且所有通讯必须支持热更
> （与当前项目一致，改配置免重启）。

### 改动范围

- **新增 `CommonLib/` 独立类库**（.NET Framework 4.7.2，LangVersion 7.3，不依赖 NuGet，离线可编译）：
  - `CommonLib.csproj` + `libs/NModbus.dll`（本地引用）；
  - `Models/`：`PlcConfig`、`CameraConfig`（含点位→程序号/型号分表模型 + `DefaultCameras()` 默认相机）、
    `ScanConfig`、`ImageConfig`、`DeviceHubConfig`（四类配置 + 型号的聚合载体，DeviceHub 唯一入参）；
  - `Services/`：`PlcService`、`KeyenceIV4Camera`、`IScanner`/`ScannerService`（串口）/
    `ScannerTcpService`（TCP，连上自动发触发指令）、`ImageStore`（FTP 监听 + 双格式归档 + 定期清理）、
    `ConnectionMonitor`（心跳 + 断连自动重连 + 边沿日志）；
  - `Utils/`：`LogHelper`（可替换出口）、`TcpKeepAlive`。
- **★ `Services/DeviceHub.cs`（设备聚合门面，核心封装）**：把原 MainForm 手写的
  "建服务 + 启动 + 事件聚合 + 热更 + 释放"全链路编排收进库内，新界面只需四个固定方法：
  `new DeviceHub(config)` → `Start()` → `ApplyConfig(newCfg)`（热更）→ `Dispose()`；
  对外只暴露聚合事件（`SerialNumberScanned`/`DeviceConnectionChanged`/`FtpFileArrived`/
  `ServicesRebuilt`）与各服务实例（`Plc`/`Cameras`/`Scanners`/`ImageStore`）。
- **抽取过程中的适配**（原代码只读，不动 IrisVision）：
  - `IScanner` 接口新增 `Name` 属性（串口返回串口名、TCP 返回 IP:端口，供连接指示灯/日志标识）；
  - `CameraConfig` 补 `DefaultCameras()` 静态方法（现场默认两台相机，改现场 IP 只改这一处）；
  - 命名空间统一为 `CommonLib.Models`/`CommonLib.Services`/`CommonLib.Utils`。
- **新增 `CommonLib/README.md`**（接入四步 + 热更说明 + 通用红线）与 **`CommonLib/AGENTS.md`**
  （本库维护约定：分层架构、热更约束、**注释详实是第一红线**、通讯关键点、构建命令）。
- **新增 `CommonLib/使用说明.md`**（完整接入手册：配置逐项说明表、四步接入骨架、业务层
  协调器写法（PLC 三拍 / 相机判定即写 / 扫码枪 / 图片显示）、热更、事件清单与线程模型、
  日志出口、FAQ 排查、红线汇总）。
- **新增 `CommonLib/Demo/` WinForms 测试台**（.NET Framework 4.7.2）：现场界面未完成前，
  用它手动验证全链路——配置区（型号/PLC IP/端口，应用配置热更/保存/加载）、相机
  （T1 仅触发 / T2 触发+判定+取图存图 / 读程序 / 切 P001）、扫码枪（发触发指令 + 收码大字）、
  PLC 读写（读请求/写结果/写型号/任意寄存器读写）、**存图测试（不依赖相机，生成测试图
  验证 ImageStore 归档链路）**、右侧连接状态灯 + 图片预览 + 日志。Demo 严格走 DeviceHub
  四步标准接入、后台线程 IO + SafeInvoke 回 UI，是"标准接入方式的最小界面模板"，
  新界面可直接抄它的 MainForm 接入骨架。`DemoConfig.cs` 用 Newtonsoft.Json 持久化
  `Config/demo.json`（含 CommonLib 全部强类型配置）。

### 为什么这么改

- IrisVision 的设备编排（`BuildServices`/`ApplyRuntimeConfig`/`FormClosing` 释放、扫码枪按
  `Mode` 选实现、每相机 FTP 目录监听、存图定期清理等）全部手写在 `MainForm` 里，新客户接新界面
  就得重新抄一遍、还容易漏掉红线（UI 禁 IO、热更顺序、ImageStore 释放归属等）。DeviceHub 把
  "设备活着"这件事彻底封装，业务项目只写"业务流程 + UI"，底层通讯行为与坑（超时/重连/热更/并发
  混图）全部复用库内已验证实现。
- 所有服务保持惰性连接 + 自动重连 + Dispose 干净（限时抢锁 + 锁外强断网 + NModbus
  `_network?.Dispose()`），天然支持热更。

### 验证

- MSBuild Debug/AnyCPU 构建 CommonLib 通过（`CommonLib -> ...\bin\Debug\CommonLib.dll`）。
- 原 IrisVision 工程未改动，仍按原样构建（两工程独立）。

### 文档同步

- `CommonLib/README.md`：新建（接入范式/热更/红线/配置项），补 Demo 测试台一节。
- `CommonLib/使用说明.md`：新建（完整接入手册，README 的详细版）。
- `CommonLib/AGENTS.md`：新建（库级维护约定，含注释详实红线 + 跨 .NET 版本兼容性评估）。
- `CommonLib/Demo/README.md`：新建（Demo 使用说明/验证清单/配置说明）。
- `IrisVision/AGENTS.md`：关键文件导航表补 `CommonLib/` 说明。
- `CHANGELOG.md`：本版本（V2.14.27）。

## V2.14.26（2026-08-14）窗口徽标显隐还原：只随开关走（保留 V2.14.24 的默认开启）

> 需求：主界面窗口矩阵里，空窗口/还没接到图像的窗口右下角 **OK/NG 徽标也要一直显示**——
> V2.14.24 把徽标显隐改成"拿到相机结果才显示"（`_hasResult` 判定），但现场反馈图是异步 FTP
> 取的（判定先到、图片要几百 ms~2s 才到，甚至可能失败），那段"有判定没图"的时间里徽标被藏掉、
> 空窗口从头到尾没徽标，视觉上像缺了状态指示，反而更不直观。还原为 V2.14.24 之前逻辑：
> **徽标显隐只跟配置开关走**（`WindowOkNgVisible` 默认 true 不开回），无需管有没有图/有没有结果。

### 改动范围

- **`Controls/CameraDisplayControl.cs`**：
  - 删除 `_hasResult` 字段与 `ResetResult()` 方法（V2.14.24 引入的结果态判定全部移除）；
  - `UpdateBadgeVisibility()` 改回 `_badge.Visible = _windowOkNgVisible;`（唯一判定点，只看开关）；
  - `SetOkNgStatus` 仍更新 `_isOk` 并给徽标变色（拿到判定按结果 OK/NG 变色）；
  - 未判定时默认 `_isOk=true` → 徽标显示绿 OK（与 V2.14.23 及更早行为一致）；
  - 类注释同步（V2.14.26 说明）。
- **`Views/MainForm.cs`**：`OnRoundStarted`（新一轮清窗）删掉 `ResetResult()` 调用，只保留
  `SetImage(null)` 清图——徽标由开关常驻、不清（上一轮结果颜色保留到本轮判定回来再更新）。

### 验证

- MSBuild Debug/AnyCPU 构建通过；冒烟 exe 存活。
- 反射验证（焦距到徽标显隐判定点）：新建 CameraDisplayControl → `SetOkNgVisible(true)` →
  私有 `_badge.Visible == true`（无任何结果/图片时徽标也显示，符合"开关开就显示"）。

### 文档同步

- `docs/IrisVision.md`：第一部分窗口徽标开关描述改"只随开关走"；第八部分 V2.14.24 条目补
  ⚠️ V2.14.26 已还原说明。
- `AGENTS.md`：关键文件导航 CameraDisplayControl 行改回"徽标显隐只随开关走"约定。
- `README.md`：可配置项 `windowOkNgVisible` 描述同步。
- `CHANGELOG.md`：本版本（V2.14.26）。

## V2.14.25（2026-08-14）产品型号配置弹窗增强：删除按钮 + 全居中 + 选中勾选列

> 现场反馈 ModelIndexEditForm（"产品型号配置…"弹窗）增删型号不够顺手：原来删行只能按 Delete 键、
> 要删的型号一多就得一行一行删；表格内容默认左对齐不够整齐。本次加"删除选中"按钮（勾选多行批量删 /
> 单选多选行删），并新增最左"选中"勾选列，列头与单元格全部居中。

### 改动范围

- **`Views/ModelIndexEditForm.Designer.cs`**：
  - 新增最左列 `colSel`（DataGridViewCheckBoxColumn，HeaderText="选中"，宽 56）——勾选=标记待删除行；
  - 新增右上角红色系按钮 `btnDelete`（"删除选中"，浅红底白字 Flat，区别于蓝/灰按钮，防误触直观）；
  - 表格内容全居中：`ColumnHeadersDefaultCellStyle.Alignment` / `DefaultCellStyle.Alignment`
    = MiddleCenter；`SelectionMode=FullRowSelect`（整行选中易点选）+ `MultiSelect=true`
    （Ctrl/Shift 多选）—— 表头与单元格横竖都居中；
  - 布局：表格因上方多了删除按钮下移（y 72→104、高 218→186），列宽 56/128/200 正好填满表格宽 384；
  - 窗体布局 ASCII 图同步加选中列与删除按钮。
- **`Views/ModelIndexEditForm.cs`**：
  - `AddRow` 改填三列（选中默认 false、序号、型号名）；
  - 新增 `BtnDelete_Click`：优先删"选中"列勾选的行（多选批量），无勾选时回退删当前选中行（单选/
    Ctrl/Shift 多选），都没有则弹提示；按行索引从后往前删防错乱；只动编辑副本、取消不落盘；
  - `OnOk` 收集改用列名（colIndex/colModel），勾选列不参与写回（纯编辑工具）；
  - 类注释更新（删除交互、全居中说明）。

### 验证

- MSBuild Debug/AnyCPU 构建通过；exe 冒烟存活（pid 33728）。
- "故意破坏输入"推演：checkbox 单元格值为 null 时 `is bool` 判定安全（不算勾选）；
  colSel/colIndex/colModel 列名固定不会被重排错位；删到只剩新行占位时勾选/选中集合为空 → 弹提示不崩。

### 文档同步

- `docs/IrisVision.md`：产品型号映射弹窗描述补"删除按钮/选中列/全居中"。
- `AGENTS.md`：关键文件导航 ModelIndexEditForm 行补一句删除交互说明。
- `README.md`：产品型号一节补"弹窗内可直接勾选批量删除"。

## V2.14.24（2026-08-14）窗口徽标"拿到相机结果才显示" + 设置页删"产品型号"下拉

> 两项界面整理改动：
> ① **窗口徽标**：`windowOkNgVisible` 默认 false→true（设置窗体"窗口徽标"默认开启）。但开启后暴露
> 一个误导问题——窗口刚建/新一轮刚开始时本没有结果，旧逻辑却按上次 `_isOk`（默认 OK）显示徽标，
> 未拍的空窗口也挂着"OK"。本次改徽标显隐 = 配置开关 && **该窗口点位已拿到相机判定**：清窗/空窗口
> 不显示，拿到结果才按 OK/NG 显示对应徽标，上一轮结果随新的一轮一起清掉。
> ② **设置页删"产品型号"下拉**（lblModel+cmbModel）：它与"产品型号配置…"按钮（ModelIndexEditForm
> 弹窗，维护型号↔PLC序号映射表）功能重复——当前型号切换本来就有主界面标题栏下拉（V2.8 操作员日常
> 入口），设置页这份下拉只是第二个可手输入口。删掉后型号集合的增删唯一落在"产品型号配置…"弹窗，
> 由 ConfigStore 把弹窗新增的型号名回流进 `productModels` 候选，主界面标题栏/窗口点位配置即选得到。

### 改动范围

- **`Models/AppConfig.cs`**：`DisplayConfig.WindowOkNgVisible` 默认值 `false`→`true`（注释更新）。
- **`Controls/CameraDisplayControl.cs`**：徽标"拿到结果才显示"——新增 `_hasResult`（该窗口点位是否
  已拿到相机结果）+ `_windowOkNgVisible`（配置开关）两字段；`SetOkNgStatus` 标记有结果、
  `ResetResult()` 复位结果态（新一轮清窗用）、`SetOkNgVisible` 只记开关；显隐统一走
  `UpdateBadgeVisibility()`（= `_hasResult && _windowOkNgVisible`）。
- **`Views/MainForm.cs`**：`OnRoundStarted`（新一轮清窗）补 `ResetResult()`，上一轮徽标随图片一起清掉。
- **`Views/SettingsForm.cs` + `.Designer.cs`**：删除 `lblModel`/`cmbModel`（含候选填充、OnSave 读值、
  WindowPointForm 的 modelLink 同步）；新增 `_currentModel` 字段（打开时标题栏选中值 > 配置
  ProductModel > 预置第一候选）用于自适应铺排计算 / WindowPointForm 初选型号 / OnSave 写回；
  `btnModelConfig` 左移到原 lblModel 位置；ToolTip/布局图同步。
- **`Utils/ConfigStore.cs`**：`EnsureModelIndexes` 末尾反向回流——`ModelIndexes` 里弹窗新增的型号名
  合并进 `ProductModels`（候选列表，去重/忽略空/大小写不敏感），加载与保存都覆盖，保证型号集合闭环。
- 说明：当前型号在设置页保存时不改变（原样写回标题栏选中值），主界面标题栏下拉为唯一切型号入口。

### 验证

- MSBuild Debug/AnyCPU 构建通过；exe 冒烟存活（pid 24540）。
- "故意破坏输入"推演：`ModelIndexes`/`ProductModels` 手写为 null → `EnsureModelIndexes` 均兜底建表，
  不 NRE；`_currentModel` 为空 → 兜底预置第一候选；`cmbModel.SelectedItem` 为 null → SettingsForm
  构造兜底，均安全。

### 文档同步

- `docs/IrisVision.md`：§3.1 切型号入口、§5 PLC 产品型号/型号→序号映射描述、第二部分窗口徽标
  开关描述，第八部分版本记录追加 V2.14.24。
- `docs/上位机PLC通信接口定义文档.md`：§2.4 型号来源描述入口唯一化。
- `AGENTS.md`：PLC 握手协议段"型号入口唯一化 + 型号集合双向对齐"约定、相机/徽标相关说明更新。
- `README.md`：可配置项（WindowOkNgVisible 默认值 + 无结果不显示）与切型号入口描述更新。
- **README 整体重写（同日）**：从"演进史罗列式"改为"通俗读物式"——新增软件架构分层图、
  生产流程时序图、现场网络拓扑图、三拍握手时序图，可配置项按业务分组改表格（字段/默认值/
  白话说明），相机对上/下、窗口矩阵与存图目录各配 ASCII 图示意；版本号刺与历史细节移交
  `docs/IrisVision.md` 与 `CHANGELOG.md`，README 只留操作性结论。

## V2.14.23（2026-08-14）热更/保存后 PLC 收不到请求修复：从站重建必须释放旧 master 连接

> 现场血泪：SettingsForm 点保存后必现 PLC 异常——主界面右上角 PLC 灯变黄后一直卡黄，
> 期间 PLC 发请求上位机全部收不到。根因 = 热更（`ApplyRuntimeConfig` → `_plc.Dispose` →
> `BuildServices` 重建 PlcService）时只 `_listener.Stop()` + `_cts.Cancel()`，**从未调用
> NModbus 从站网络的 `Dispose()`**。NModbus 3.0.83 的 `ModbusTcpSlaveNetwork` 实现了
> `IDisposable`，其 `Dispose()` 会停止 TcpListener 并**逐个关闭所有已连入的 PLC 主站 TCP 会话
> （ModbusMasterTcpConnection）**；而 `_cts.Cancel()` 只触发 NModbus 的取消回调去 Stop 监听器，
> **已 accept 的 master socket 不会被关闭**。于是旧主站 socket 残留、PLC 主站认为 TCP 连接还活着、
> 不重连新从站 → 新从站 Masters 恒为空 → 黄灯（监听就绪、等待主站）卡死；PLC 请求都写进已废弃的
> 旧 socket，新从站从未 accept 到该连接 → 上位机收不到任何请求。

### 改动范围

- **`Services/PlcService.cs` 三处清理点全部补上 `_network?.Dispose()`**（顺序：先 `_cts.Cancel()`
  再 `_network.Dispose()` 最后置空引用；`_listener.Stop()` 保留作双保险）：
  - `EnsureConnected()` 顶部"先清旧资源"（重建/热更前）；
  - `EnsureConnected()` catch 分支（启动失败清理）；
  - `ResetConnection()`（被 `Dispose()` 复用；`Dispose()` 锁外强停分支也同步补上）。
- 修复效果：热更后旧主站 socket 被真正关闭 → PLC 立即感知断连并按既有机制重新连入新从站，
  黄灯转绿、请求恢复正常（与"保存后设备短暂断连、几秒内自动连回"的既有设计一致）。

### 验证

- MSBuild Debug/AnyCPU 构建通过；exe 冒烟存活。
- harness 反射实测（模拟 502 场景）：模拟主站连入旧从站 → `HasMasterConnected=true` →
  `Dispose` 后模拟主站 socket 读回 EOF（**旧 master 连接被服务端关闭 ✓**，修复前为残留）→
  重建新从站后模拟主站重新连入 → `HasMasterConnected=true`（**新从站可接入 ✓**）。

### 文档同步

- `README.md`：无结构变化，跳过。
- `docs/IrisVision.md`：§5 PLC 从站章节补充"热更重建必须 Dispose 旧从站网络"说明，
  第八部分版本记录追加 V2.14.23。
- `AGENTS.md`：PLC 从站段落补充"热更重建旧 master 连接释放"红线。



> 现场血泪：归档路径变成"一层套一层"的超长嵌套目录（实测 `E:\Images\2026年08月14日\SN\相机\NG`
> 重复 4 层），且随配置保存越叠越深。根因 = `ImageStore` 把 `SubDirs` 里"整条完整路径模板"
> （如 `E:\Images\{年月日}\{SN}\{相机}\{OKNG}`，DirTreeEditForm 曾允许手动粘贴）当成一层，
> 渲染后整串带 `\` 的路径被 `Path.Combine` 直接拼接 → 一层套一层；配置里同时混入盘符/根目录
> 前缀段（含拼写错误 `E:\Image\` 少个 s）更把路径搞乱。本次从"加载归一化 → 渲染拆段 → 界面禁止"
> 三层根治，脏配置不手改也能自动修复。

### 改动范围

- **加载/保存自动归一化（`Utils/ConfigStore.cs`，新增 `NormalizeSubDirs`，在 `EnsureCameraSubDir` 之前）**：
  对 `Image.SubDirs` 逐项检查——含 `\` 或 `/` 的项按分隔符拆成独立层；以盘符开头（如 `E:\`）的项
  整体剥掉"盘符 + 根目录段"两个前缀段（不要求根目录名拼写完全一致，现场 `E:\Images` 曾被粘成
  `E:\Image`）；忽略大小写去重、保持原有顺序；全空则兜底 `{年月日}`。已有脏配置只要程序加载一次
  （或设置页点一次保存）即被修成干净的 `{年月日}/{SN}/{相机}/{OKNG}`，无需手改 json。
- **渲染侧拆段兜底（`Services/ImageStore.cs`，`SaveImage` 与 `SaveImageFilePair` 共用新增
  `RenderSubDirsToSegments`）**：每项渲染占位符后按 `\` `/` 拆段、丢空段、丢盘符段、丢与保存根目录
  末段同名的前缀段，非法字符清洗后去重——即使运行时配置仍被改脏，落盘路径也会回到正确结构。
- **界面禁止（`Views/DirTreeEditForm.cs`，`OnOk` 保存前统一拦截）**：任一目录层级含 `\` 或 `/` 即弹窗
  "每级只能是【一层目录】的名字或规则"，中止保存、对话框保持打开。从源头杜绝"完整路径当一层"再产生。
- **顺序依赖**：`ApplyDefaults` 里 `NormalizeSubDirs` 必须在 `EnsureCameraSubDir` 之前——若脏项已含
  `{相机}`（完整路径模板里就有），`EnsureCameraSubDir` 会误判"已含"而不补，必须先把完整路径拆开。

### 验证

- MSBuild Debug/AnyCPU 构建通过；exe 冒烟存活（pid 26376）。
- 反射实测：脏 5 项（含拼错 `E:\Image\`）→ 归一化为 `{年月日}/{SN}/{相机}/{OKNG}`；干净 4 项不变；
  相对完整路径模板 3 项 → 拆成 4 项；旧 3 层（无 `{相机}`）→ 保留待 `EnsureCameraSubDir` 补层。
- 渲染侧实测：脏完整路径模板 → 输出 `2026年08月14日 | SN-001 | 上相机 | OK`（不再嵌套）。

### 文档同步

- `README.md`：无结构变化，跳过。
- `docs/IrisVision.md`：第一部分"存图目录结构"说明补充"每级只能是一层名字、不能粘贴完整路径"，
  第八部分版本记录追加 V2.14.22。
- `AGENTS.md`：`DirTreeEditForm` 相关约定补充"层级禁止含 `\`/`/`"。

## V2.14.21（2026-08-14）窗口/点位配置"格子高亮配色"三态区分：交换起点醒目 + 交换完成闪烁提示

> 现场诉求：在"窗口/点位配置"里点【交换位置】时，**第一次点选的起点窗口没有任何高亮**
> （此前 `RefreshCells` 只认普通选中 `_selectedIdx`，交换模式的 `_swapA` 选中后格子完全不醒目，
> 用户误以为没点中），且**交换完成后不知道换的是哪两扇窗**。本次让"普通选中 / 交换起点选中 /
> 交换完成"三种状态用三种颜色区分，交换完的两扇窗绿色闪烁明确告知"换完后的位置"。

### 改动范围

- **三种高亮颜色（`Views/WindowPointForm.cs`，核心）**：
  - 普通选中 = 浅黄（`SelectedColor`，既有，"禁用/启用""编辑点位"按钮的定位高亮）；
  - 交换起点 = **天蓝**（`SwapStartColor`，V2.14.21 新增）：交换模式下第一次点选的窗口用天蓝底色
    高亮，与浅黄明显区分，用户一眼看清"正在换的起点是哪扇窗"；
  - 交换完成 = **绿色**（`SwapDoneColor`，V2.14.21 新增，现场 OK=绿 的成功语义）：【交换位置】
    （`SwapCells`）与【编辑点位】选中被另一窗口占用的点位时自动互换（`EditSelectedPoint`）完成后，
    参与互换的两扇窗加进 `_swapFlash` 集合闪烁绿色约 1.6s（`_flashTimer` 到时自动熄灭恢复底色），
    底部提示文案同步写明"绿色高亮的两个窗口就是换完后的位置，点【确定】保存生效"。
  - 高亮判定统一入口 `HighlightFor`（优先级：交换完成绿 > 交换起点天蓝 > 普通选中浅黄）+ 渲染
    辅助 `ApplyCellHighlight`（高亮时换高亮底色 + 同色系加深粗边框更醒目，无高亮恢复普通底色）；
    被禁用的格子**保持灰底**、高亮时只加同色粗边框（不能换底色，否则丢失"已禁用"的视觉语义）。
- **边界清理**：
  - `ToggleSwapMode` 进入/退出交换模式时同步清普通选中（`_selectedIdx=-1`）与旧闪烁残留，
    避免普通选中浅黄 + 交换起点天蓝叠加混淆（此前 `_selectedIdx` 未清、普通选中格一直挂着）。
  - `OnCellClick` 第一次点选起点时清掉上一次交换完成的闪烁残留；第二次点击交 `SwapCells` 弹提示。
  - `ResetAll` 恢复默认时同样清闪烁（恢复默认不产生"交换"语义）。
  - `_flashTimer` 用 `FormClosed` 手动 Dispose（Tim er 未放 components 容器，防句柄泄漏）。
- **消除原缺陷**：交换模式下选中起点现在有高亮（此前 `RefreshCells` 不认 `_swapA`，起点无任何反馈）。

### 验证

- MSBuild Debug/AnyCPU 构建通过。
- 行为对照：① 普通选中某格子 → 浅黄；② 点【交换位置】→ 点第一个窗口 → 天蓝高亮 + 提示"已选中
  X号窗口作为交换起点"；③ 点第二个窗口 → 交换完成，两扇窗绿色闪烁约 1.6s 后恢复底色，提示写明
  "绿色高亮的两个窗口就是换完后的位置"；④ 编辑点位触发自动互换同样绿色闪烁；⑤ 被禁用格子被
  高亮时仅加粗边框、底色仍灰。

### 文档同步

- `docs/IrisVision.md`：第一部分新增"格子高亮配色"说明 + 第八部分版本演进新增 V2.14.21。
- `AGENTS.md`：窗口/点位配置约定段已含"禁用跟随点位迁移"，本次高亮配色属 UI 视觉约定、
  已在代码/文档/类头注释中写明（类头注释补充 V2.14.21 高亮配色说明）。

## V2.14.20（2026-08-14）交换位置/编辑点位互换时"禁用状态跟随相机点位迁移"

> 现场诉求：在"窗口/点位配置"里用【交换位置】把两个窗口的点位互换后，原来那个"被禁用的窗口"
> 只是点位搬走了、禁用却还留在旧窗口上——结果旧窗口换来的点位继续照常拍、新窗口里搬过去的
> 点位却没有跟着被禁用。禁用语义 = "该窗口对应的点位停了"（主界面不显示该窗、PLC 拍到该点位
> 直接跳过），点位搬去哪扇窗、禁用就该跟到哪扇窗，而不是留在原窗口。本次把交换时禁用状态
> 一并迁移（禁用跟随点位走、不跟随窗口走）。

### 改动范围

- **窗口↔点位交换（`Views/WindowPointForm.cs`，核心）**：
  - `SwapCells`（【交换位置】按钮，任意两窗口互换，含跨相机/空窗口）：交换两个窗口的点位条目
    引用时，**同步互换两窗口的禁用标志 `_enabled[a]`/`_enabled[b]`**——点位搬到哪扇窗、禁用就
    跟着去哪扇窗。存储层 `WindowEnabled` 仍是"窗口序号→布尔"、与 `WindowPointMaps` 同长对齐，
    交换时成对搬移即等效"禁用跟点位走"。
  - `EditSelectedPoint`（【编辑点位】选到被另一窗口占用的点位时自动互换两窗）：同样在互换点位的
    同时互换两窗禁用标志，与 SwapCells 语义保持一致（同是"窗口↔点位"互换，禁用不该留在原地）。
  - 两处均加了 `_enabled` 下标越界防御（理论上与 map 同长对齐，双保险防手改配置导致不同步越界）。
  - 日志文案同步标注"禁用状态随点位迁移（点确定后生效）"。

### 验证

- MSBuild Debug/AnyCPU 构建通过。
- 行为对照：窗口 A 禁用、窗口 B 正常 →【交换位置】A↔B 后，A 变正常、B 变禁用（禁用跟随 A 的
  点位搬到 B）；【编辑点位】触发自动互换时同样生效。

### 文档同步

- `docs/IrisVision.md`：第八部分版本演进新增 V2.14.20（本节略述交换跟随语义）。
- `AGENTS.md`：窗口/点位配置约定段补"交换/编辑互换时禁用状态跟随点位迁移"语义说明。

## V2.14.19（2026-08-14）拍照节拍优化：PW 同程序号跳过 + PLC 请求轮询 200ms→100ms

> 现场诉求：PLC 控制机器人运动到位后，"触发拍照→拍完照→开始往下一个点位运动"耗时过长，影响节拍。
> 用现场运行日志逐点位实测上位机关键路径 = **PW（切程序）+ T2（判定）+ 写结果**，其中
> **PW 每次拍照都无条件重发**——即使相邻点位是同一程序（U171 上相 点3/4/5/6→P002、点14/15→P010、
> 点18/19→P010）也照样发，一次 PW 往返 + 相机切换实测 **200~390ms（比 T2 判定还久）**，纯浪费。
> 这是上位机侧唯一能压的大头：T2 是相机物理拍摄/判定时间（160~350ms）不可省；OF 现场未配置不在
> 关键路径；判定即写（V2.13.7）已把取图/归档移出关键路径。本轮把 PW 与请求轮询两处能省的都省掉。

### 改动范围

- **相机指令（`Services/KeyenceIV4Camera.cs`，核心）——PW 同程序号跳过**：
  - 新增字段 `_lastProgramNo`（上次成功切到相机上的程序号；-1=未知/不可信），只在与连接状态
    同一把锁 `_lock` 内读写。
  - `EnsureConnected` **连接（重建）成功即重置 `_lastProgramNo = -1`**：相机可能因断电/断线/超时
    重建恢复默认程序，缓存不可信，下一拍必重发 PW 确保程序正确（正确性防线，绝不错拍）。
  - `SwitchProgram` 在夹取程序号后、发指令前判断：目标 == 缓存 → 记 Info 日志并直接返回 true
    （"相机已在该程序"，语义与发 PW 成功等价）；未命中照常发 `PW,nnn`，成功后更新缓存。
    DevTest 功能测试手动切程序走同一实例，成功即刷新缓存，与主流程不冲突。
  - 预期收益：U171 上相一轮 20 点重复切约 7 次（点3~6 连续 4 次 P002 只切 1 次、点14/15、18/19），
    一轮最多省 ~1.5~2s。
- **PLC 请求轮询（`Services/ProductionCoordinator.cs`）——周期 200ms→100ms**：
  - `PollMs` 常量 200→100。从站请求读的是本地 `DataStore`（NModbus 从站内存读，非网络往返），
    缩短轮询周期无网络负载压力，只缩短"PLC 写请求 → 上位机读到触发"的量化延迟
    （平均省 50ms/拍、最多省 100ms/拍）。注释标注可再调但建议不低于 50ms。

### 验证

- MSBuild Debug/AnyCPU 构建通过；启动 exe 冒烟存活（进程 6s 未退出）。
- 日志对照：正常情况下应能看到"相机已在程序 00x，跳过切程序指令（V2.14.19 节拍优化）"的跳过日志。

### 文档同步

- `docs/IrisVision.md`：§4.2 第 5 点（PW 指令）补 V2.14.19 缓存跳过说明；§5.3 触发前指令顺序补
  两处优化；第八部分版本演进新增 V2.14.19。
- `AGENTS.md`：相机段新增"PW 同程序号跳过"约定（含重连重置缓存红线）。

## V2.14.18（2026-08-14）非自适应窗口总数=行列乘积（含"空窗口"），主界面/点位配置全链路支持

> 现场诉求：未勾选"自适应"时，主窗体窗口矩阵应**填满显示区**——手填的行×列应就是窗口总数
> （如 3×7=21、4×7=28），与操作员看到"设置几行几列就像铺满几行几列"一致；此前非自适下窗口
> 总数被统一算成"各相机点位和"（U171=24），导致手填的大矩阵只铺出点位数、右/下残留大块空白。
> 之前"自适应才填满"正好掩盖了这一点。本次把非自适改为 **窗口总数 = 手填行×列**（点位不够多出的
> 格子=**空窗口**，照常建窗占满显示区、只是不接图），并把主界面、协调器、ConfigStore、配置
> 窗体、窗口/点位配置窗体全链路改成按"每个型号各自的窗口总数"工作。

### 改动范围

- **核心模型（`Models/AppConfig.cs`）**：
  - `DisplayConfig.ResolveLayout`：自适应窗口总数 `total`（各相机按当前型号点位表和）恒原地保留
    （`return total`，舍掉 `rows*cols` 换算）；**非自适应 `windowCount = 手填行×列`**（放不下点位
    自动补行后取 `rows*cols`，不再退回点位和）——主界面/协调器/配置/点位窗体拿到的窗口总数两模式
    语义统一按 ResolveLayout 走。
  - **`ResolveWindowPointMap(cameras, windowCount, model, maps)` 新增 `windowCount` 参数**：默认铺排
    （长度=windowCount）前 N（=点位数)张按"前上相机后下相机"填 `WindowPointItem`，**尾部多出的
    条目 = null（空窗口占位）**；`WindowPointMaps` 已存在且长度=windowCount 时原样返回。这是"空窗口"
    唯一来源与唯一口径（协调器反查、点位窗体、ConfigStore 对齐全部共用）。
  - `DisplayConfig.WindowCountFor` 保留（内部一次等价换算，非自适返回值=行×列），旧调用点统一改走
    ResolveLayout。
- **协调器（`Services/ProductionCoordinator.cs`）**：删除 `_windowCount()` 轻量方法，改用构造传入
  `DisplayConfig.ResolveLayout(cameras, model, display).windowCount`；构造与 `Resolve`（热更）头注释
  同步"非自适=行列乘积、含空窗口"。空窗口（映射条目为 null）不参与 PLC 轮询/匹配，天然被跳过。
- **ConfigStore（`Utils/ConfigStore.cs`）**：`EnsureStationMap` / `EnsureWindowPointMaps` 由
  `WindowCountFor` 改走 `ResolveLayout`（带各型号），旧映射长度不符时重建默认铺排，**加载/保存两端
  保证 WindowEnabled/映射长度对齐到行列乘积**（空窗口也在 WindowEnabled 里占位）。
- **主窗体（`Views/MainForm.cs`）**：`BuildWindowGrid` 用 `layout.windowCount` 建窗，空窗口照常创建
  （深灰空态、占满显示区），仅"选中窗格变大图"的 CellDoubleClick 对空窗口跳过；头注释更新
  V2.14.18 窗口总数语义。
- **配置窗体（`Views/SettingsForm.cs`）**：`AutoFitLayout()` 自适应窗口总数说明与提示文案更新
  （非自适=行×列、多出为空窗口）；`AutoFitDisabledHint` 明示"点位不够多出的格子是空窗口，主界面
  照常建窗占满，可在窗口/点位配置里用交换位置分配点位"。
- **窗口/点位配置窗体（`Views/WindowPointForm.cs`，本版本核心交互）**：窗口总数统一取
  `DisplayConfig.ResolveLayout(cameras, model, display).windowCount`（自适应=点位和、非自适=行×列），
  并支持**空窗口（null 条目）**：
  - **交互按钮**上支持：选中空窗口时【编辑点位】【禁用/启用】自动**置灰**（无点位可编辑、无"点位坏
    了停用"语义），仅【交换位置】【恢复默认】可用；
  - **【交换位置】支持空窗口**：可在"空窗口 ↔ 有点位的窗口"间互换点位（把点位搬进空窗口的唯一入口；
    空↔空交换无效果），此处是 V2.14.2"编辑副本深拷贝"扩到 null 条目的天然延续（SwapCells 直接互换
    槽位引用）；
  - **【恢复默认】** 重置为"尾部多出的格子=空窗口（null）"的出厂铺排并全部启用；
  - **防御**：`EditSelectedPoint` / `ToggleWindowDisabled` 遇空窗口弹提示直接返回（界面置灰只是第一道）；
  - `UpdateActionButtons` / `IsEmptyWindow` / `RefreshCells`（空窗口浅灰底+"空窗口（无点位）"标注）/
    `ResolveWindowSource`（空窗口→"空窗口（无点位）"文案）成套实现；类头注释与常驻提示 `LocalHeaderHint`
    更新空窗口用法说明。
- **安全复查（走"删除旧代码自检纪律"）**：非自适改走 `ResolveLayout` 后确认 `DisplayConfig` 恒非空
  （ConfigStore.ApplyDefaults 已兜底）才引用 `display.AutoFit/Rows/Columns`；`DefaultWindowPointMap`
  去掉了 API 变更后多余的内部重算，`ResolveWindowSource` 空窗口分支优先于越界兜底。

### 为什么这么改

- 非自适的行列本来就是"排列宽度/期望行数"，与"窗口总数=点位和"并存时二者互相矛盾——手填大矩阵只铺
  出点位数、残留大片空白，操作员显然期待"设几行几列就铺满几行几列"；改为"行×列即窗口总数"后所见
  **即所得**，填满显示区，且主界面、协调器、点位配置三者窗口数天然一致。
- 空窗口不是"没用的格子"：它让现场在点位不够时仍能**先把显示区铺满**，之后用【交换位置】把点位搬进
  任意位置（点位先后顺序可重排），比"点位不够就列表留空"更直接——这是设置窗体提示明示的用法。
- 各型号点位不同（U171=24、Z121=29…），非自适行×列对每个型号算出的窗口总数、空窗口位置不同，
  全部按型号分表（WindowPointMaps）保存，切型号立即正确。
- 自适应保持行业习惯（点位和=窗口总数、自动铺排缺格少），仍与旧版完全一致，不引入回归。

### 验证

- 构建通过（MSBuild Debug/AnyCPU），冒烟启动 exe 进程存活。
- 逻辑推演：U171（24 点）非自适 3×7=21<24 → 自动补行得 4×7=28，28 窗（4 空窗）填满；4×7=28 恰好
  24 点+4 空窗；5×5=25（25≥24）→ 25 窗（1 空窗）；自适应仍 24 窗不变。WindowEnabled/WindowStationMap
  /WindowPointMaps 在 28/25/24 下均按 ResolveLayout 对齐，空窗口参与交换、不参与编辑/禁用，反查唯一性
  不受影响。

## V2.14.16（2026-08-14）U171 上相机"点位→程序号"对应关系现场定稿

> 现场核对发现型号 U171 上相机的点位与视觉程序对应不对，按实际工艺调整：
> **点位 14/15/18/19 → 程序 10、点位 16 → 程序 11、点位 17 → 程序 12、点位 2/20 → 程序 1**，
> 其余点位维持原样；同时上相机 U171 点位由 1~18 扩至 **1~20**（新增点位 19、20），
> 窗口总数随点位表变化为 **U171=上20+下4=24 窗**。

### 改动范围
- **核心映射（`Models/AppConfig.cs` `DefaultCameras()`）**：重排 U171 上相机 `ModelStationPrograms`
  点位→程序号表，新增点位 19/20（19→P010、20→P001），点位 16→P011、17→P012、18→P010（原分别为
  P010/P011/P012 错位）。
- **注释同步**：`AppConfig.cs` 型号点位范围注释、`ProductionCoordinator.cs`（2 处）、`ConfigStore.cs`
  、`WindowPointForm.cs`（U171=上20+下4=24 窗）点位示例统一为"上相机 1~20"。
- **文档同步**：`docs/IrisVision.md` §2.3 预置映射、字段表 `modelStationPrograms`、版本历史新增
  V2.14.16；项目未上线、无需旧配置迁移。

## V2.14.15（2026-08-14）窗口矩阵铺满/滚动判定统一 + 非自适应列数上限与自适应一致

> 现场反馈：非自适应状态下手填行列后，主窗体各窗口的宽高比例不对——设了行数，窗口高度却
> 没有平分显示区。根因是 `MainForm.ApplyGridScrollLayout` 的滚动阈值"每行最小高度"固定 160px：
> 设 7 行 → 7×160=1120 超过显示区可视高（约 950~1000）→ 误触发滚动模式，行高被固定 160，
> 后面几行要靠滚动条翻看，与"设置几行就几行平分显示区高度"的预期不符；而自适应效果好正是
> 行数少、总是铺满。本次把两种模式的显示逻辑统一为：**行数 ≤10 一律铺满平分显示区**（行高=
> 显示区高/行数），并**列数上限统一 7**。

### 改动范围
- **铺满/滚动阈值动态化（核心修复）**：
  - `Views/MainForm.cs`：`MinWindowRowHeight` 常量由 160 改为 60（仅作下限）；`ApplyGridScrollLayout`
    每行最小高度改为**按显示区高度动态算 = 显示区高/10（下限 60px）**——扣除矩阵内边距后，
    由于设置窗体行数上限 10，`行数(≤10) × 显示区高/10 ≤ 显示区高` 恒成立，故行数 ≤10 一律走
    **铺满**（grid Dock=Fill，行样式百分比等分，行高=显示区高/行数），即"设置几行就几行平分
    显示区高度"，与自适应铺满效果完全一致；只有行数 >10（手填列太少自动补行、极端窗口数）才切
    "滚动模式"（grid Dock=Top + 每行显示区高/10 定高，竖直滚动条翻看）。
- **列数上限统一 7（需求：非自适列数最多也按 7 算）**：
  - `Views/SettingsForm.Designer.cs`：`nudCols.Maximum` 10→7。
  - `Views/SettingsForm.cs`：`UpdateAutoFitUi` 非自适应回填 `nudCols.Value` 先钳
    `Math.Min(7, Columns)`（防配置超限值赋给 nud 越界抛异常）；自适应分支钳位同步改 `Math.Min(7, cols)`。
  - `Models/AppConfig.cs`：`DisplayConfig.ResolveLayout` 非自适应分支列数钳 `Math.Min(7, manualCols)`
    双保险（避免构建时按配置超限值铺出 8+ 列）。

### 为什么这么改
- 自适应/非自适应在"主窗体如何把窗口铺到显示区"上本就该是同一套逻辑（都是"行列百分比等分 +
  按显示区高度判断铺满/滚动"），此前唯一的偏差是滚动阈值写死 160 导致非自适行数稍多就误滚动；
  改为动态阈值后，两者在显示层完全一致，用户手填行数（≤10）即所见即所得地平分显示区。
- 列数两种模式统一上限 7：自适应天然 ≤7，非自适手填也不应突破（列太多窗口变窄条），界面、
  布局计算双端钳位保证一致。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）。
- 逻辑推演：显示区高 1000、行数 7 → 7×100=700 < 可用高 → 铺满，行高≈143（平分显示区）；
  行数 10 → 10×100=1000 ≤ 可用高 → 铺满，行高≈100；行数 11+（补行/极端） → 滚动兜底，每行 100。

## V2.14.14（2026-08-14）PLC 型号写入时机优化 + 产品型号配置弹窗

> ① 上位机写型号区原本只在"收到 PLC 扫码请求→扫码通道推进"时触发，PLC 若不触发扫码流程
> 就读不到型号（40007/40008~40012 全 0）。改为三时机写：每次扫码推进 + **从站建站成功即写** +
> **主界面切型号立即下发**，PLC 随时能读到当前型号。
> ② 设置窗体 PLC 区用"产品型号配置…"按钮弹窗（表格两列：序号/型号名称）取代 V2.14.13 的"型号序号"框。

### 改动范围
- **型号写入时机（需求：PLC 没走扫码触发也能读到型号）**：
  - `Services/PlcService.cs`：新增 `SetCurrentModel(string model)`（缓存当前型号到 `_currentModel`）；
    `EnsureConnected` 从站建站成功后（`ResetResultRegisters()` 之后）若型号非空即调
    `WriteProductModel(_currentModel)` 把型号区写一遍——覆盖软件启动/断线重建/热更重建，
    型号为空则跳过（不覆盖 PLC 侧既有型号区）。
  - `Views/MainForm.cs`：`BuildServices` 建完 `_plc` 即 `SetCurrentModel(_config.ProductModel)`
    （建站即写的数据源）；`SwitchModel` 切型号时 `SetCurrentModel` + `WriteProductModel` 立即
    下发新型号（不再等下一拍扫码），日志文案同步改为"PLC 型号区已立即下发"。
- **产品型号配置弹窗（需求：型号序号不要放在设置窗体单行框里，改成按钮+表格弹窗）**：
  - `Views/ModelIndexEditForm.cs` + `.Designer.cs`（新）：产品型号配置对话框。表格两列——
    **序号**（PLC 40007 对应序号，0~65535）、**型号名称**；前几行默认预载 `plc.modelIndexes`
    已有映射，可增删行/改单元格；【确定】收集表格→校验（型号名非空、不重复、序号合法）→
    整体写回 `_cfg.Plc.ModelIndexes`；【取消】直接关闭、不保存任何修改。**编辑副本深拷贝**：
    构造时深拷贝目标列表，表格只动副本，确定才赋回（取消不污染原配置，同 WindowPointForm 红线）。
    外观对齐 LoginForm/SerialInputForm（蓝色横幅+白面板+蓝主按钮）；确定在右/取消在左、
    两按钮分别贴表格右/左边缘。
  - `Views/SettingsForm.cs` + `.Designer.cs`：删除 `nudModelIndex`/`lblModelIndex` 及
    `SyncModelIndexFromCombo`/`cmbModel.TextChanged` 联动；新增 `btnModelConfig`（"产品型号配置…"，
    位置=旧型号序号处），点击打开 ModelIndexEditForm（传 `_cfg.Plc.ModelIndexes` 引用）；
    OnSave 中删掉原"当前型号序号写回映射"段（映射统一由弹窗维护，ConfigStore.EnsureModelIndexes
    仍兜底补齐候选型号缺失项）。头注释 ASCII 布局图同步。
  - `IrisVision.csproj`：登记 ModelIndexEditForm.cs + Designer 分部文件。
- **DevTestForm**：写产品型号按钮已兼容新格式（40007=序号 + 40008~40012=字符串），无需改动。

### 为什么这么改
- **型号是 PLC 分型控制的关键输入**：原"只有扫码才写"依赖 PLC 先触发扫码，梯形图想在任何时刻
  读型号都读到 0。建站即写 + 切型号即写让型号区**始终反映当前型号**，PLC 可在请求扫码之前读走。
- **表格比单框直观**：型号↔序号是一对多映射（Z121=1/U171=2 还要加新型号），单框只能改当前选中
  型号、加型号/批量调整都不方便；弹窗表格所见即所得，前几行预载已有映射降低误配。
- **弹窗不污染配置**：复制一份编辑、确定才写回，点【取消】绝不生效，符合"取消=什么都不做"。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）。
- 冒烟：exe 启动 5 秒存活（pid 31004）。
- 反射实测 `PlcService.SetCurrentModel("U171")` 后 `EnsureConnected` 建站 → `WriteProductModel`
  被调（型号区写入）；`SwitchModel` 路径经编译验证（写型号前更新 `_currentModel`）。

## V2.14.13（2026-08-14）PLC 型号区升级：型号序号 + 型号字符串

> 产品型号写入从"40007~40011 全存字符串"改为 **`40007`=型号序号 + `40008~40012`=型号 ASCII 字符串**
> （字符串整体后移一位）。PLC 读取型号**优先用 40007 的序号**区分型号（数值比较最快最稳、不受型号名
> 长度影响），字符串作冗余展示/校验；序号与型号名对照表由上位机设置窗体维护。
> ⚠️ **PLC 梯形图需同步调整**：型号读取改为 40007 取序号 + 40008~40012 取字符串（原 40007~40011
> 整体后移一位），扩展预留从 40013 起。

### 改动范围
- `Models/AppConfig.cs`：
  - `PlcConfig` 新增 `ProductModelIndexAddress`（型号序号地址，默认索引 7 = 协议 40007）。
  - `PlcConfig` 新增 `ModelIndexes`（`List<ModelIndexItem>`，JSON `modelIndexes`）：型号→PLC 序号
    映射表，`ModelIndexItem{ModelName,ModelIndex}`，默认 `Z121=1`、`U171=2`（`DefaultModelIndexes()`）。
- `Services/PlcService.cs`：`WriteProductModel` 改为两段写——① 先写 40007=型号序号（`ResolveModelIndex`
  按型号名忽略大小写查 `ModelIndexes`，未配序号写 0）；② 再写 40008~40012=型号 ASCII 字符串。
  两段地址分别受 `ProductModelIndexAddress`/`ProductModelAddress` 配置控制（>0 才写）。
- `Views/SettingsForm.cs` + `.Designer.cs`：PLC 区新增**型号序号**框（`nudModelIndex`，0~65535），
  与"产品型号"下拉联动（切型号自动带出该型号在映射里的序号，可改）；保存时把当前型号序号写回
  `plc.modelIndexes`（更新或新增该型号项；序号=0 表示该型号不写序号）。窗体头部布局图同步更新。
- `Utils/ConfigStore.cs`：加载时 `ModelIndexes` 为空/没有则补 `DefaultModelIndexes()`，并对
  `productModels` 里所有型号补齐序号（新增型号自动配"当前最大序号+1"，`EnsureModelIndexes`）。
- `Views/DevTestForm.cs`：写产品型号按新格式（40007=序号 + 40008~40012=字符串）。

### 为什么这么改
- **现场 PLC 用型号做分型控制**：字符串跨 5 个寄存器、PLC 侧解析麻烦还容易错；给每个型号配一个
  **序号**（40007 一个寄存器数值），PLC 直接比较整数即可分型，可靠且省梯形图。
- **序号映射由上位机维护**：设置窗体"型号序号"与型号下拉联动、新增型号自动补号，现场不用手改 json；
  序号=0 保留"不写序号"语义（可手删 json 映射实现，兼容只写字符串的旧用法）。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）。
- 反射实测 `WriteProductModel("Z121", 1)`：40007=1、40008=0x5A31、40009=0x3231、40010=0x0000
  （'Z121' + '\0'），超 10 字符截断、不足补 0x00 行为与旧版一致。
- 反射实测 `EnsureModelIndexes`：空映射补默认 Z121=1/U171=2；已有映射+新增型号自动配下一序号。
- 冒烟：exe 启动存活。

## V2.14.12（2026-08-14）存图定期清理 + 时间戳后缀开关可视化

> ① 新增"存图定期清理"：存图目录只保留最近 `KeepDays` 天（默认 30，0 = 不自动清理），
> 过期的日期目录由后台任务每天连子目录整棵删除，解决磁盘被历史图片占满。
> ② `DirTreeEditForm` 把 `FileTimestampSuffix` 做成"时间戳后缀"勾选框，并新增"存图保留天数"输入框。

### 改动范围
- **存图定期清理（需求：定期清理磁盘，存图目录下只留 N 天内的目录与文件，后台执行不卡主流程）**：
  - `Services/ImageStore.cs`：新增 `StartPeriodicCleanup()`（`System.Threading.Timer`，启动后 30 秒跑
    第一次、之后每 24 小时一次，回调在线程池线程、不占 UI/协调器线程）+ `RunCleanupOnce()` 清理主流程
    + `IsDirExpired()`/`TryParseDirDate()`/`IsDirTreeOlderThan()` 过期判定，`Dispose()` 停定时器。
    判定双路径：**快速路径**——第一层目录名是标准日期（`{年月日}` 渲染的"2026年08月11日"或紧凑
    "20260811"）时按目录名日期 O(1) 判定，日期早于保留阈值即整棵删除（默认结构第一层就是日期目录）；
    **通用路径**——目录名非日期（现场自定义层级）时递归扫描整棵子树，**所有文件**修改时间都早于阈值
    才删、子树里还有新图则保留（防误删）；单目录失败只记日志跳过、遍历失败一律"不删"保守处理。
    **安全护栏**：存图根目录是盘符根（如 `E:\`）时直接放弃清理并告警，绝不枚举整盘删目录。
  - `Views/MainForm.cs`：`BuildServices` 创建 `_imageStore` 后调 `StartPeriodicCleanup()`；
    热更/关窗时旧 ImageStore `Dispose` 自动停定时器，不残留后台任务。
- **时间戳后缀开关 + 保留天数可视化（需求：DirTreeEditForm 的 txtFileNameTpl 行下加选项框）**：
  - `Views/DirTreeEditForm.cs` + `.Designer.cs`：新增 `chkTimestampSuffix`（文本"时间戳后缀"，
    勾选即开启时间戳拼接，`AutoSize` 运行时按 `txtFileNameTpl` 右缘反向校准对齐）与 `lblKeepDays`/
    `nudKeepDays`（"存图保留天数"，0 = 不自动清理，默认 30）两个控件；预览文件名叶子在勾选时追加
    `_时间戳` 与真实归档命名一致；`OnOk` 写回 `FileTimestampSuffix`/`KeepDays`。窗体高度 628→666，
    实时预览与确定/取消按钮整体下移一行。

### 为什么这么改
- **磁盘空间是现场长期运行的硬约束**：按天分目录、每张图 jpeg+iv4p 双格式，不清理会越攒越多；
  放在后台每天一次、删除大目录耗时不阻塞生产主流程（线程池 + 防重入标志）。
- **日期目录快速路径 vs 通用递归**：默认结构第一层就是日期目录，直接按目录名判定最快且不会误删
  （日期目录里的图都是当天拍的）；现场若自定义了层级结构（顶层是 SN/相机等）则回退递归查最新文件时间，
  两条路径覆盖全部配置形态。
- **盘根护栏**：`SaveRootDir` 一旦被误配成盘符根目录，若清理会枚举整个盘并删掉 30 天前的目录
  ——灾难性误删，必须拦死。
- **开关放 DirTreeEditForm**：时间戳后缀与保留天数都属"图片存储目录结构配置"对话框的自然组成，
  与根目录/层级/文件名同屏，避免散落多个配置入口。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）。
- 反射实测清理：日期目录"2026年05月01日"整棵（含 SN/相机/OK 子目录与文件）被删、30 天内的
  "2026年08月13日"保留；紧凑日期"20260501"被删；非日期顶层目录 `SN-A001`（全旧）删、
  `SN-A002`（含 8-13 新文件）保留；`KeepDays=0` 不清理；根目录设为 `E:\` 时防护生效、
  顶层目录数量不变（16=16）。
- 反射实测窗体：`chkTimestampSuffix` 右缘 600 与 `txtFileNameTpl` 右缘 600 对齐，预览下移到
  458、按钮 616、窗体高 666；`LoadFromConfig` 读 `FileTimestampSuffix=false`/`KeepDays=45` 正确填值，
  `OnOk` 改值后写回 true/60。
- 冒烟：exe 启动 4 秒存活（pid 22080）。


> ① 现场只有 U171/Z121 两个在产型号，删除历史遗留的 U172：上相机原 U172 的
> "点位→程序号"表并入 Z121（点位 1~26/程序 13~28 不变），下相机 Z121 表不动。
> ② 每轮开始（PLC 发扫码请求 40001）时清空主界面各窗口图片，准备显示新一轮结果。
> ③ 归档文件名由"模板渲染名"改为"相机源文件名 + _时间戳"。

### 改动范围
- **U172 型号清理**：
  - `Models/AppConfig.cs`：`DefaultProductModels()` 候选 `["U171","U172","Z121"]` →
    **`["U171","Z121"]`**（U172 移除）；`DefaultCameras()` 上相机 `ModelName="U172"` 的表整体改为
    `"Z121"`（点位 1~26/程序 13~28 原样保留）；同步更新 `ProductModels`/`DefaultCameras()` 注释。
  - **注释/死代码清理**：ConfigStore / MainForm / MainForm.Designer / SettingsForm /
    SettingsForm.Designer / WindowPointForm 中所有"U172 并入/迁移"注释与逻辑全部删除
    （项目未上线，无存量配置需要迁移，迁移方法 `MigrateProductModels` 一并删除）。
- **新一轮清窗（显示逻辑）**：
  - `Services/ProductionCoordinator.cs`：新增 `RoundStarted` 事件，`BeginScanChannel`
    （收到 PLC 扫码请求 40001=1）受理时触发——新的一轮第一个动作就是扫码，上一轮图片已过时。
  - `Views/MainForm.cs`：订阅 `RoundStarted`，`OnRoundStarted` BeginInvoke 回 UI 线程后
    遍历 `_windowControls` 全部 `SetImage(null)` 清空（回到深灰空态）。
- **存图文件名带时间戳（存图逻辑）**：
  - `Services/ImageStore.cs`：`SaveImageFilePair` 文件名主体改用**相机源文件主名**
    （`Path.GetFileNameWithoutExtension(jpegPath)`，如 0084），加 `_时间戳`（`FileTimestampSuffix`
    默认 true）→ `0084_20260814_164022_461.jpeg` + 同名 `.iv4p`；**不再用 `FileNameTemplate` 渲染**。
  - `Models/AppConfig.cs`：`FileNameTemplate`/`FileTimestampSuffix` 注释同步更新（模板仅旧版
    TCP/BR 取图兼容，双格式归档不再读取）。

### 为什么这么改
- **型号冗余**：U172 在产现场不使用，候选只留 U171/Z121 更贴近实际（下拉不再出现没人用的 U172）。
- **不上线无迁移**：项目未上线，不存在带 U172 的存量配置，迁移代码属死代码，直接删除。
- **新一轮清窗**：PLC 每次发扫码请求代表一件新产品开始检测，上一轮的图片必须清掉，
  否则新旧两轮画面混在一起，操作员无法区分当前窗口显示的是哪一件。
- **原文件名_时间戳**：现场要求归档文件一眼能对应回相机里的原图（0084 → 0084_时间戳）；
  时间戳防同点位重复触发时覆盖历史图。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）。
- 反射验证存图：源 `0084.jpeg` → 归档 `0084_20260814_164022_461.jpeg` + 同名 `.iv4p`；
  `FileTimestampSuffix=false` 时保留原文件名 `0099.jpeg`。
- 反射验证默认：`DefaultProductModels()`=`U171, Z121`；上相机 `[U171(18点), Z121(26点)]`、
  下相机 `[U171(4点), Z121(3点)]`。
- 冒烟：exe 启动 4 秒进程存活正常。

## V2.14.10（2026-08-14）修复相机判定全 NG：T2 详细格式总判定未识别，触发计数被误当判定位

> 现场现象：相机明明判定 OK（现场照片有 OK），但上位机标题栏 OK 恒 0、NG=拍照张数、
> 存图全进 NG 目录、PLC 收 40005/40006=2（NG）。全链路一致，指向判定源头。
> 根因（日志定位）：相机 T2 响应实测为**详细格式** `RT,00152,OK,01,OK,0000100`——
> 总判定是明文 `OK/NG`，位于第 **2** 个逗号字段；第 1 个字段是**递增触发计数**（00151→00152→…）。
> `KeyenceIV4Camera.ParseResult` 旧实现只取第 1 个逗号前字段当判定位逐位检查（要求全 '0'），
> 而触发计数必含 1/3/2 等非 '0' 字符 → **一切皆判 NG**，把相机判的 OK 全吞成 NG。

### 改动范围
- **`Services/KeyenceIV4Camera.cs`**（`ParseResult`）：
  - **新增详细格式识别**：响应按逗号切分后，若字段数 >=2 且第 2 个字段是明文 `OK`/`NG`
    （忽略大小写）→ 直接采用该结论（`OkResult`/`NgResult`），不再逐位猜。
  - **标准格式回退保留**：识别不到详细格式（如 `RT,00000000` 8 位判定位）仍走原"逐位全 '0'
    才算 OK"逻辑，行为与旧版一致，兼容两种相机输出。
  - 同步更新类注释与 `SetOutputFormat` 注释，明确"详细格式不依赖 OF 设置也能正确解析"。

### 为什么这么改
- **判定字段选错了位置**：详细格式的总判定在 `fields[1]`，旧代码取 `fields[0]`（触发计数）。
  触发计数每次拍照都变，只要含 '0' 以外的数字（几乎必然）就被保守判 NG——这不是相机判 NG，
  是上位机把"计数"当成了"判定"。
- **双格式兼容，不挑相机输出**：无论现场相机走标准（8 位判定位）还是详细（明文 OK/NG）输出，
  现在都能正确判定；`OF` 输出格式设置是否下发不影响解析正确性。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）。
- 现场复核：对"相机判定 OK"的工件触发一次，日志应见 `判定：OK`、PLC 写结果 1、
  存图进 OK 目录、标题栏 OK+1；对照本文日志中 `RT,00xxx,OK,01,OK,…` 的响应即为 OK。


> 现场现象：扫码枪明明扫到了码（枪那边有读数），上位机仍上报扫码 NG(2)。
> 根因（代码审查定位）：扫码枪 TCP 持续读码、码可能**先于** PLC 扫码请求到达上位机；
> `ProductionCoordinator.BeginScanChannel` 收到扫码请求时无条件 `_serialReceived = false`，
> 把"请求到达前已到手的新码"直接丢掉，随后 30s（`ScanWaitMs`）内没有新码 → 超时报扫码 NG。
> 这不是枪的问题，是上位机收码时序设计的竞态。
> 进一步考虑"不清零"可能引入的串号风险（上一件残留码被下一件消费），
> 最终方案采用**码时间窗**：请求前 ScanCodeKeepMs(2s) 内扫到的码视为本件提前扫到（保留），
> 更早的一律当残留丢弃。

### 改动范围
- **`Services/ProductionCoordinator.cs`**：
  - `BeginScanChannel`：**删除无条件清 `_serialReceived = false`**——请求到达时若已有未消费的码
    （枪先扫到）就保留，下一步轮询直接消费出 OK，不再丢码。
  - **新增码时间窗（`ScanCodeKeepMs`=2000ms）**：收到扫码请求时，若已有码但距其到达时刻超过
    `ScanCodeKeepMs`（即码是请求前 2s 以上扫到的），判定为**上一件残留**（同件重复扫/产品未走开/
    操作员提前输的旧 SN）→ 丢弃并重新等待本件新码；2s 窗口内的码保留消费。
    窗口值权衡：过小会把"枪离到位远、间隔大"的本件码也当残留丢掉（复现 NG）；过大又防不住残留，
    现场若"过枪→PLC 请求"间隔明显大于 2s 应调大。
  - `OnScannerCode`/`SetManualSerial`：收到码/手动输入时同步记录到达时刻 `_serialArrivedUtc`
    （码时间窗判定的时间基准）。
  - `StepScanChannel`（步骤0 OK 分支）：写扫码 OK 后**新增 `_serialReceived = false`**——
    码消费即清，防止上一轮残留 true 被下一轮（不再清零的 BeginScanChannel）当成新 SN 误报 OK。
  - 语义不变处：无码仍走 30s 超时 NG 兜底；手动输入（`SetManualSerial`）置位路径不受影响。

### 为什么这么改
- **保留"已到手但未消费"的码**：扫码枪是持续读码设备，码先到、请求后到是正常现场节奏；
  把清零时机从"请求受理时"移到"码消费后"，既保住提前扫到的码，又杜绝旧码污染下一轮。
- **码时间窗同时防串号**：单纯不清零会把上一件残留码（重复扫/产品停留/旧手动输入）直接消费成
  下一件的 SN，造成串号或误 OK；2s 时间窗把"本件提前扫到"与"上一件残留"区分开，两头兼顾。
- **最小改动、不动协议**：三拍握手（请求-结果-复位）、超时兜底、NG 上报逻辑全都不变。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）+ 冒烟运行正常；扫码 OK/NG、手动输入、超时兜底路径保持。
- 现场复核：日志"扫码枪收到条码：xxx"出现但仍 NG 的场景，修复后应正常出 OK（码先到被保留）；
  若出现"丢弃超过码时间窗"日志，说明现场"过枪→请求"间隔大于 2s，需调大 `ScanCodeKeepMs`。

## V2.14.8（2026-08-14）SerialInputForm 界面改到 Designer 分部文件（可设计器微调）

> 用户要求：SerialInputForm 的控件不要再用代码动态构造，改成 Designer（设计器）分部文件，
> 这样界面可以在 Visual Studio 设计器里直接拖拽微调，不需要改代码逻辑。

### 改动范围
- **`Views/SerialInputForm.Designer.cs`（新增）**：窗体外观全部移入设计器分部文件——横幅
  `pnlHeader`/标题 `lblBanner`/标签 `lblSerialTitle`/输入框 `txtValue`/确定 `btnOk`/取消
  `btnCancel` 的创建与属性（布局/颜色/字体/AcceptButton 逻辑由本类接）声明为分部类字段，
  含标准 `components`/`Dispose`/`InitializeComponent` 结构与 ASCII 布局图；用 VS 打开
  "视图→设计器"即可拖拽微调，保存自动回写。
- **`Views/SerialInputForm.cs`**：类改为 `public partial class SerialInputForm : Form`；
  删除全部手工 `new` 控件代码，只保留业务交互——构造调 `InitializeComponent()` 后
  预填当前 SN + `SelectAll()` + `Focus()`、`AcceptButton/CancelButton` 回车/Esc、
  【确定】空输入拦截（非空才 `DialogResult.OK`）。`SerialNumber` 属性不变。
- **`IrisVision.csproj`**：登记 `SerialInputForm.Designer.cs`（`<DependentUpon>` 挂到
  SerialInputForm.cs）。
- 文档同步：`AGENTS.md` 文件导航改为"外观改到 Designer 分部文件（V2.14.7）"；`CHANGELOG.md`。

### 为什么这么改
- **界面可设计器微调**：用户要自己调 UI（改位置/字号/配色/按钮尺寸），纯代码构造每次都要
  改代码重新编译；Designer 分部文件可直接在 VS 设计器里拖拽、保存即生效，零代码门槛。
- **业务/外观职责分离**：与 MainForm/LoginForm 等项目其它窗体同构，维护一致。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）；弹窗预填全选、回车/Esc、空提交拦截业务逻辑未变。

## V2.14.7（2026-08-14）序列号框换回历史 Label 只读框 + 取消双击弹窗与 ToolTip

> 用户要求（两步）：① 序列号框不再响应双击弹窗、去掉悬停 ToolTip 提示——现场手持扫码枪/测头
> 作业时悬停常误触发气泡、双击框也容易误弹录入窗口打扰节奏，手动补录改由右侧【人工补录】按钮
> （btnManualSerial）作为唯一入口；② 检查 git 历史发现序列号框最早是 **Label（lblSerial）只读
> 显示框**，V1.12.19 为"框内直录"才换成 TextBox（txtSerial），直录功能早已废弃（V2.14.6 恢复
> 弹窗），TextBox 反而带来可聚焦/可编辑等潜在交互噪音——**换回历史 Label 只读框**，外观与行为
> 与早期稳定版本一致。

### 改动范围
- **`Views/MainForm.Designer.cs`**：
  - `txtSerial`（TextBox）→ `lblSerial`（Label）：声明、`new`、`pnlTitleBar.Controls.Add` 全改；
  - 恢复历史 Label 属性（AutoSize=false、BorderStyle=FixedSingle、TextAlign=MiddleLeft、
    白底、FixedSingle 边框、同字号同色、固定 220×24），外观与原 Label 版本一致；
  - 字段声明 `private TextBox txtSerial` → `private Label lblSerial`；ASCII 布局图同步。
- **`Views/MainForm.cs`**：
  - 全部 `txtSerial` 引用改 `lblSerial`（显示、显隐、重排宽度分支、OnSerialScanned 覆盖）；
  - `SetupSerialEditor`：删除 `txtSerial.ReadOnly = true`（Label 天然只读不可聚焦，无需该行）、
    删除双击订阅与 `tip.SetToolTip(txtSerial, …)`；仅保留按钮点击弹窗 + 按钮 ToolTip；
  - `PromptManualSerial`/类注释/`InitTitleBarFields`/`ApplyConfigVisibility`/`RelayoutTitleBar` 同步。
- 文档同步：`docs/IrisVision.md` §3.2 与"第五部分 扫码通道"措辞（Label 只读框、
  仅按钮入口、无气泡提示）；`AGENTS.md` 文件导航描述更新；`CHANGELOG.md`。

### 为什么这么改
- **回归稳定旧版交互**：Label 只读框是项目早期验证过的形态，纯展示、不可聚焦、无输入光标，
  扫码枪收码照样直接覆盖文本；TextBox 是为已废弃的"框内直录"引入的，现在反而是多余的交互面。
- **避免误触发**：取消双击弹窗与框上 ToolTip 后，鼠标在序列号框上任何常规操作都不打扰作业。
- **收敛入口**：手动补录统一走明确的【人工补录】按钮，语义清晰且功能不缺失。

### 验证
- 构建通过（MSBuild Debug/AnyCPU）；扫码收码覆盖 `lblSerial.Text` 与按钮补录路径不受影响
  （仅删除双击/ToolTip 接线、控件类型 TextBox→Label，无逻辑改动）。

## V2.14.6（2026-08-14）序列号手动输入恢复"双击弹窗"（替代框内直录）

> 用户要求：① 目前"序列号框点击直录"（V1.12.19 引入）与扫码枪自动收码共用同一个 TextBox，
> 扫码枪一推码就把人工输入顶掉，且现场对"输入完没有确认按钮、后续怎么走"有疑问；② 恢复到
> V1.12.17 的"双击序列号框 → 弹录入对话框 → 点确定提交"交互。git 全历史检索确认 V1.12.17 的
> `SerialInputForm.cs` 与 `PromptManualSerial` 无快照可还原（该版本引入与 V1.12.19 删除在同一次
> 提交 1ffac9f 内完成，git 不保留中间态），故按 CHANGELOG V1.12.17 记录的逻辑重建。
> ③ 用户进一步要求：在序列号框右侧新增**"人工补录"按钮**（btnManualSerial）作为主入口，
> 总数/OK/NG/系统设置按钮随之右移；按钮风格参考 btnSettings；SerialInputForm 美观化参考
> LoginForm 风格（顶部蓝色横幅 + 白色面板 + 蓝色主按钮）。

### 改动范围
- **`Views/SerialInputForm.cs`（新增，V2.14.6 美化）**：手动输入序列号对话框（纯代码构造，
  无 Designer）。**外观对齐 LoginForm**：顶部蓝色横幅（52,152,219 主蓝 + 白色粗体标题居中）、
  白色窗体/浅灰蓝次按钮、蓝底白字主按钮"确定"。打开即预填当前 SN 并全选（方便直接覆盖修改）、
  **回车=确定 / Esc=取消**；【确定】时输入 trim 后为空 → 弹提示留在窗体（防误清空导致存图目录
  归档错乱），【取消】/关闭不生效保留原 SN；非空确定后经 `SerialNumber` 属性交给调用方。
- **`Views/MainForm.Designer.cs`**：新增 **`btnManualSerial`（"人工补录"，蓝底白字 Flat 无边框，
  尺寸 88×30 与 btnSettings 一致）**，Add 在 txtSerial 之后；字段声明、ASCII 布局图同步。
- **`Views/MainForm.cs`**：
  - `SetupSerialEditor` 接线：`txtSerial.ReadOnly = true`（只读展示——扫码枪收码
    `OnSerialScanned` 仍直接覆盖框内文本，两条通道彻底隔离）+ **双击框**或**点【人工补录】按钮**
    → `PromptManualSerial`；ToolTip 提示两入口；
  - 新增 `PromptManualSerial()`：`ShowDialog` 确定且非空才 `SetManualSerial`（与扫码枪收码
    等效、可推进"等 SN"阶段）+ 同步标题栏显示；删除 `CommitSerialEdit/RestoreSerialDisplay`；
  - `RelayoutTitleBar` 排布数组加入 `btnManualSerial`（位于 txtSerial 与 | 之间，按钮走既有
    Button 分支宽度=Width+12、`(barHeight - c.Height)/2` 垂直居中，同行控件整体右移）；
  - `ApplyConfigVisibility`：btnManualSerial 可见性跟随 txtSerial（ShowSerialNumber 开关）；
  - 类注释、ASCII 布局图同步"只读展示 + 人工补录按钮/双击弹窗"（V2.14.6）。
- **`IrisVision.csproj`**：登记新窗体 `Views\SerialInputForm.cs`。
- 文档同步：`docs/IrisVision.md` §3.2 手动输入改"按钮/双击弹窗"、"第一部分 主界面速览"、
  "第五部分 扫码通道"措辞；`README.md` 序列号说明；`CHANGELOG.md`。

### 为什么这么改
- **避免扫码/手动两通道冲突**：框内直录时 txtSerial 即 TextBox，点击即编辑；扫码枪收码自动写
   `txtSerial.Text`，与操作员手打字互相覆盖。改为只读展示后，扫码自动填充唯一作用于只读框，
   手动输入走独立模态对话框，输入内容在弹出层完成、确认后才写入，杜绝"被打断/被顶掉"。
- **给"输入完怎么生效"一个明确答案**：客户疑问正是"没有确认按钮、后续步骤如何"。弹窗提供显式
  【确定】/【取消】，确定后 SetManualSerial 置 `_serialReceived=true`——若 PLC 已发扫码请求
  （上位机处于"等 SN"阶段）下一拍即上报扫码 OK(1) 并进入后续相机拍照，产线节奏由 PLC 主导不变，
  无需 PLC 触摸屏做任何"跳过扫码"操作。
- **"人工补录"按钮让入口更明显**：双击框对操作员不直观，独立按钮一眼可见、随手可点，
  且避免误双击显示窗口的歧义；计数/系统设置等同行字段右移由 RelayoutTitleBar 统一重排自动完成。
- 空输入拦截保留原 SN：防误清空导致本件图片归档进"无 SN"目录而错乱。

### 验证
- Debug 构建通过（无 error，MSBuild 输出 `IrisVision.exe`）；冒烟启动进程存活、无崩溃；
  SetupSerialEditor 仅构造时订阅一次（InitTitleBarRuntime 只构造调用，热更不重复订阅）。

> 用户要求：程序映射区"相机↔型号"原先是双向过滤（选型号会反过来过滤相机、甚至把相机跳走），体验乱；
> 改为单向——**cmbCamera 先选、恒列所有相机，选定后再由该相机决定 cmbModel 有哪些可选型号**。

### 改动范围
- **`Views/WindowPointForm.cs`**：
  - 删除 `CameraCandidatesFor`（相机候选过滤）与 `SyncDropDowns`（双向收敛），新增
    `SyncModelForCamera`（单向：只按当前相机收敛型号，原型号还在候选里就保留、否则落该相机第一个有效型号）。
  - `PopulateCameraItems` 改为恒列全量相机（不再被型号过滤），`ModelCandidatesFor` 逻辑不变
    （型号候选=当前相机有点位的型号）。
  - `BuildProgramGrid` 初始化/`cmbCamera.SelectedIndexChanged`/`cmbModel.SelectedIndexChanged`
    改为单向流：切相机 → 型号候选跟随该相机（可能自动落到第一个有效型号并同步矩阵/上层）；切型号 →
    只重建矩阵 + 通知上层，**不再反向过滤/跳转相机下拉**。类头注释、HintDefault 提示文案同步。

### 为什么这么改
- 双向过滤时"选型号把相机跳走/相机从下拉消失"让操作员困惑（尤其 Z121 只有下相机点位时，型号一切
  相机就自动跳走）；单向联动后选择顺序清晰固定：先选哪台相机、再看这台相机能配哪些型号，
  不会出现无效组合（上相机+Z121 根本不在型号候选里）。
- 业务语义无变化：仍按"相机+型号→点位→程序号"编辑，矩阵仍随型号重建、切型号仍延迟生效（只同步
  设置页，点保存才热更主界面）。

## V2.14.4（2026-08-14）两处界面微调（按钮宽度 + 复选框间隙）

> 用户要求：① WindowPointForm 的"禁用/启用"按钮宽度调大，让文本显示全；② SettingsForm 的
> "显示窗口编号"与"悬停提示"两个复选框之间间隙稍微调大。

### 改动范围
- **`Views/WindowPointForm.Designer.cs`**：`btnDisable` 宽 70→100，"禁用/启用"文本不再被裁剪，
  与同行"编辑点位/交换位置/恢复默认"（均 100 宽）对齐，右侧距 btnOk 仍有余量。
- **`Views/SettingsForm.Designer.cs`**：`chkWindowToolTip` X 402→414，"显示窗口编号"与"悬停提示"
  间隙 10→22px，视觉上两组开关分开更清晰，不与其他控件重叠。

### 为什么这么改
- 均为纯 UI 视觉对位调整，不涉及业务逻辑与通讯流程；构建验证通过。

> 用户要求：SettingsForm 里配置完显示窗口行列后，MainForm 窗口刷新完不用再弹提示，去掉弹窗。
> 保存→写盘→热更（ApplyRuntimeConfig 重建服务层与窗口矩阵）的流程不变，只是静默完成。

### 改动范围
- **`Views/MainForm.cs`**（OpenSettings）：删除 `MessageBox.Show("配置已保存并即时生效。", …)` 两行。
  热更本身的 `LogHelper.Info("配置已保存并热生效…")`（ApplyRuntimeConfig 内）保留，成败仍可查日志。

### 为什么这么改
- 现场保存后弹窗会打断窗口矩阵/标题栏的刷新观察，且提示信息与界面即时刷新重复；去掉后界面
  自行刷新即可感知，不再需要点掉提示框。

## V2.14.2（2026-08-14）修复 WindowPointForm 两处点位编辑缺陷（取消污染 + 编辑点位候选恒 1）

> 用户要求：仔细检查 WindowPointForm 的交换位置/编辑点位/恢复默认/禁用启用/新增映射/删除选中行。
> 全面审查后确认交换/禁用/新增/删除逻辑正确，发现 2 个缺陷并修复（另 4 项功能核对无 bug）。

### 缺陷①（严重）：点位编辑【取消也生效】——编辑副本直接引用目标配置
- **现象**：在"窗口/点位配置…"里交换位置/编辑点位/恢复默认后点【取消】或直接关窗体，改动照样生效，
  下次设置页点【保存】照常落盘——违背"点确定才写回"约定。
- **根因**：`WindowPointForm` 构造与 `ApplyMatrixForModel`（切型号）seed 编辑副本时
  `_windowPointEdits[_matrixModel] = seed.Points` **直接引用** `DisplayConfig.WindowPointMaps`
  里持久化的 Points 列表对象；而 SettingsForm 传入的正是 `_cfg.Display.WindowPointMaps` 真引用，
  交换/编辑/恢复默认立刻改到目标。对比 `_enabled`（`new List<bool>` 副本）与 `_programEdits`
  （`CloneTable` 副本）都只点确定写回，唯独 WindowPointMaps 漏了拷贝。
- **修复**：新增 `ClonePoints` 深拷贝方法，构造与切型号 seed 时一律拷一份独立编辑副本，
  点【确定】（`OnOk` 整体赋回目标）才生效。

### 缺陷②（功能失效）：编辑点位候选恒为 1 个，换不了点位
- **现象**：点"编辑点位"弹窗只有一个选项（当前窗口自己的点位），无法真正换点。
- **根因**：候选逻辑把"已被其他窗口占用的组合"排除——但窗口总数 = 相机点位表条目和、默认铺排恰是
  一一对应，排除后剩余候选恒 = 1（自己）。"给窗口换点位"诉求落空。
- **修复**：候选改为当前型号相机点位表【全部】点位（被占用项标注"当前窗口N，选中即互换"）；
  选中的点位若被另一窗口占用，自动与该窗口【互换点位】（值集合不变 → 运行时 `(相机ID,点位)`
  反查仍唯一），选自己当前点位则无操作。弹窗默认仍选中当前点位。

### 改动范围
- **`Views/WindowPointForm.cs`**：新增 `ClonePoints`；构造与 `ApplyMatrixForModel` seed 时深拷贝；
  `EditSelectedPoint` 候选与落位逻辑重写（自动互换）；`HintDefault` 提示文案同步；窗体/弹窗尺寸微调。

### 为什么这么改
- 修复"取消也生效"让编辑行为可预期（与 WindowEnabled/程序映射一致：确定才写回）；
- 修复编辑点位让现场"换点位"真实可用，且不破坏"同相机+点位唯一归属"约束。

### 自查
- 构建通过；启动冒烟测试进程存活。
- 逻辑核对：编辑点位选被占用组合 → 与该窗口互换（而非覆盖）；跨相机组合以 CameraId 二元组区分；
  恢复默认仅作用于当前型号编辑副本 + 全部启用；切型号后各型号编辑副本互不影响。

## V2.14.1（2026-08-14）设置窗体"自适应"默认勾选（`autoFit` 默认 true）

> 用户要求：SettingsForm 的自适应选项默认勾选上。点位表是窗口数的唯一来源，且 V2.13 起"窗口↔点位"
> 可手动编辑、与行列形状无关——自适应铺排对现场最省心；需要固定排列宽度时再取消勾选手填行列。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig.AutoFit` 默认值 `false` → `true`。设置窗体 `chkAutoFit`
  （LoadFromConfig 读 `_cfg.Display.AutoFit`）与主窗体 `BuildWindowGrid` 共用同一字段，默认勾选即
  全链路生效；新配置 / JSON 缺失 `autoFit` 字段（`DeserializeObject` 保留属性默认值）均取 true，
  现场已显式配 `autoFit:false` 的配置文件不受影响（保持用户手选）。

### 为什么这么改
- 现场窗口矩阵默认就走"点位驱动自动铺排"，首次部署 / 换型号即所见即所得，不再需要手动勾选。

### 优化点
- 非自适能力保留：取消勾选后行/列输入框恢复可用，且保存逻辑只在不勾选时回写 Rows/Columns
  （勾选时保留手填参考值、不污染配置），默认勾选不覆盖用户已有的手动行列。

## V2.14（2026-08-14）窗口矩阵自适应铺排升级：优先增加列 + 放不下自动滚动

> 用户要求：勾选"自适应（AutoFit）"后，主界面窗口行/列要"刚好占满整个窗口显示区"——
> 1 个窗口占满、2 个平分、4 个 2×2 等分；增加行列**优先增加列**、让缺的窗口集中在最后一行且尽量少；
> 列最多 7；行过多时窗口区要能滚轮下滑并在右侧显示滑块。

### 改动范围
- **`Models/AppConfig.cs`**（`DisplayConfig.ResolveLayout` 自适应分支）：旧的"列=min(7,总数)、点数≤7
  单行铺满"改为**遍历列数 1..min(7,总数)，行=ceil(总数/列)，取"行+列和最小"的方案、并列取列多者**——
  形状尽量接近方形、缺格集中在最后一行且最少。验证表（反射实测）：1→1×1、2→1×2、3→1×3、
  4→2×2、5→2×3、6→2×3、7→2×4、8→2×4、9→3×3、10→2×5、22→4×6、28→4×7。WindowPointForm /
  设置页预览 / 主窗体共用同一方法，自动同步新排布。
- **`Views/MainForm.Designer.cs`**：窗口矩阵外新增滚动宿主 `pnlWindowScroll`（`AutoScroll=true`、
  Dock=Fill、浅蓝底），`gridCameraWindows` 移入其中；标题栏（Top）与状态栏（Bottom）仍挂窗体、不随滚动。
- **`Views/MainForm.cs`**：`BuildWindowGrid` 调 `ApplyGridScrollLayout` 切换两种形态——
  铺满（`grid.Dock=Fill`，行百分比等分，窗口尽量大占满显示区）或滚动（`grid.Dock=Top` + 定高
  = 行数×最小行高 160，超出可视高度时右侧自动出滚动条、滚轮/滑块翻看）；`OnShown` 铺到真实工作区后
  用真实高度重算一次，保证与分辨率无关的"放得下就占满、放不下才滚动"。

### 为什么这么改
- 旧规则下 4~7 个窗口挤在一行（1×4、1×7），窗口被拉成长条、浪费上下空间；新规则让窗口更方正、
  尽量放大，视觉与"占满整块显示区"直觉一致；缺格集中在最后一行且最少，行列不再无谓拉长。
- 行数本身由相机点位表决定、上限 28（现有预置型号最多 28 窗→4×7 刚好铺满），但点位表可自定义增删、
  也可加更多相机，必须给"行过多"留滚动兜底，且滚动判定用真实屏幕高度（窗体 FixedSingle 全屏铺满，
  高度≈工作区），不同分辨率下都能精确做到"放得下占满、放不下滚动"。

### 优化点
- 非自适应（手填行列）也统一获得"放不下自动滚动"能力，且不改变其"手填只当排列宽度、窗口总数=点位和"
  的既有语义——滚动只加能力、不碰语义，原功能零破坏。
- 所有窗口尺寸仍由容器百分比等分自动保持一致（不写死像素布局），滚动模式只是把"每行等高"固定
  为最小行高 160，格子宽高比依旧整齐。

### 自查修复（push 后复检，同版本内一并完成）
- **滚动位置残留**：滚动模式下切型号/热更重建矩阵后，`pnlWindowScroll.AutoScrollPosition` 停留在上次
  位置不回顶部，用户会看到新矩阵"从中间开始"（第一排被滚出视口）。修：`BuildWindowGrid` 尾部先
  `PerformLayout` 再置 `AutoScrollPosition=(0,0)`（反射实测：滚到 73px 后重建，重建后 pos.Y=0）。
- **滚轮焦点盲区**：WinForms 的 `WM_MOUSEWHEEL` 只发给聚焦控件、沿父链冒泡到 ScrollableControl——
  若用户启动后还没点过任何窗口（焦点停在窗体本身）、或焦点落在标题栏 TextBox/ComboBox（自己消费滚轮
  不冒泡），光标在窗口矩阵区滚轮不会滚动宿主（表现为"滚轮没反应"）。修：`MainForm.WndProc` 拦
  `WM_MOUSEWHEEL`，光标（消息 lParam 携带的屏幕坐标）落在 `pnlWindowScroll` 内且出滚动条时，把消息
  原样转发给宿主滚动（`SendMessage`），矩阵区外保持默认行为。反射实测：合成 3 次向下滚轮，
  `VerticalScroll.Value` 0→73、`AutoScrollPosition.Y=-73`，转发生效。

## V2.13.11（2026-08-14）修复 CameraId 审查出的全部风险点：改号迁移/唯一性校验/补号语义

> 依据 `docs/CameraId审查报告.md`（2026-08-14 逐文件静态审查 + C# harness 反射实测）逐条排查并修复。
> 审查发现 3 条需修风险（另 1 条 R4 下标对齐属安全侧、不改）：
> **① R1（高）**：改/互换 CameraId 后 `WindowPointMaps` **不迁移**——映射条目只校验长度与旧格式
>   （`CameraId<=0`），不校验"条目 CameraId 能否在相机列表反查到"；相机在设置页改号（相机ID列）落盘后，
>   旧映射条目仍是孤儿编号。运行时 `ResolveWindowPointMap` 也只查长度不查 ID 有效性 → 拿到孤儿表后
>   `TryResolveActiveWindow` 按 (孤儿ID,点位) **永远反查不到窗口**，该相机全部点位被判跳 3、整台相机罢工；
>   harness 实测：映射保留旧 ID=2（不再匹配任何相机）。
> **② R2（高）**：CameraId **重复无唯一性校验**——两台相机填同号时 `IndexOfCamera` 恒命中第一台，
>   相机路由/存图目录/结果通道张冠李戴。
> **③ R3（中）**：自定义 IP + 无 CameraId 时 `EnsureCameraIdentity` 按行序 `i+1` 补号，会与默认相机
>   真编号（212→1）撞出重复 ID（harness 实测：自定义 19.87.6.200 与默认 212 都补成 1）。

### 改动范围
- **`Models/AppConfig.cs`**（R1 运行时防御）：新增 `DisplayConfig.PointMapValidForCameras`——
  校验映射表所有条目的 CameraId 都指向真实存在的相机（有效 ID 集合=`CameraId>0` 真编号、0 用行序兜底，
  与 `DefaultWindowPointMap`/`ProductionCoordinator.CameraIdFor` 同一把钥匙，两端规则绝不漂移）；
  `ResolveWindowPointMap` 长度匹配【且】所有 ID 有效才返回用户映射，含孤儿则回退默认铺排（用当前
  相机列表生成、天然带新编号）。
- **`Utils/ConfigStore.cs`**：
  - `EnsureWindowPointMaps`：重置条件从"长度不符 || 旧格式(CameraId<=0)"扩展为"长度不符 ||
    **`!PointMapValidForCameras`**"——改号/删相机后的孤儿映射在加载/保存时自动重置该型号默认铺排
    （替换旧的 `ContainsLegacyCameraIndex`，其判定已被新校验完全覆盖：CameraId<=0 同样不在有效集合里）；
  - `EnsureCameraIdentity`：改号升级为**三遍分配保证全局唯一**——①收集已固定 ID；②IP 匹配默认相机的
    **优先取真编号**（213→2、212→1，现场固定语义=存图目录号，不能被自定义相机先抢走 1/2）；③仍缺 ID 的
    自定义相机从 1 起取"第一个未被占用正整数"（替换行序 `i+1`，根除与默认真编号撞号）；
  - `Save`：保存前增调 `EnsureCameraIdentity`（新增相机 ID=0 写盘前也全局唯一补号，与加载同一套规则，
    孤儿映射随即被 `EnsureWindowPointMaps` 重置为新编号默认铺排，改号即写即生效）。
- **`Views/SettingsForm.cs`**（R2）：`OnSave` 最开头加相机ID唯一性校验——两台相机填同号（>0）时弹窗
  提示并**中止本次保存**（`_cfg` 一个字段都不回写，防部分落盘）；0=未填不算重复（由补号兜底）。

### 为什么这么改
- **R1**：相机ID是"窗口↔点位"反查的唯一关联键（`WindowPointItem.CameraId`），其合法性必须由配置层兜底；
  加载/保存清理 + 运行时防御双管齐下，任何入口（设置页改号保存、手改 json、热更）都拿不到孤儿映射，
  改号即时重算默认铺排、现场零维护；
- **R2**：CameraId 重复是纯用户输入错误，静默归 0 会无声改变存图目录号（现场语义强相关），选择"明确提示
  + 中止"，操作员立刻能意识到；
- **R3**：行序 `i+1` 是"假设列表顺序=相机编号"的旧思维，与 V2.13.4 起"编号独立、顺序自由"背道而驰；
  按 IP 优先真编号、其余最小未占用，既保住出厂 1/2 语义又保证全局唯一。

### 优化点（验证）
- C# harness（临时脚本 + `bin\Debug\CameraIdVerify.exe`）反射调用生产私有方法实测，四场景全绿：
  改号后映射重置为新编号（firstUpCamId=3）、自定义+默认 IP 补号唯一且下相机保住 1、三台全缺号也唯一
  （213→2/212→1/自定义→3）、运行时孤儿映射防御回退默认；构建 + 冒烟测试通过。

## V2.13.10（2026-08-14）扫码枪 TCP 连接超时补日志：让"连不上"不再静默

> 现场反馈"扫码枪好像一直在触发、但上位机读不到码"。排查：日志里全程没有一条"扫码枪(TCP)已连接"、
> 也没有"收到条码"——TCP 连接从未成功建立，码自然收不到。但日志里同时**也没有"连接失败"告警**，
> 原因是 `ScannerTcpService.TryConnect` 的**连接超时分支（`WaitOne(2000ms)` 超时）完全静默**——只有
> catch 异常分支才记一条"连接失败"，而现场最常见的"IP 不可达/端口不对"恰恰走超时分支。表现为
> "启动后静默重连、界面红灯，日志一片空白"，无从排查。

### 改动范围
- **`Services/ScannerTcpService.cs`**：`TryConnect` 连接超时分支补 `LogHelper.Warn("扫码枪(TCP)连接超时
  <IP>:<Port>（2000ms，后台持续重连）")`。降噪统一抽为 `LogConnectFailure(kind)`：**30s 节流**
  （距上次失败日志不足 30s 则静默，重连节流是 3s，若不节流会每 3s 刷一条淹没日志）——
  超时与异常两个分支共用；顺带修正原 catch 分支"`if (!_connectedEver)` 实际每次失败都打"、
  与注释"只记一条"不符的问题（该字段已删除）；曾连上过再断线的场景由 `MarkDown` 边沿日志负责。

### 为什么这么改
- 现场排查"Test-NetConnection 通但软件连不上"需要明确证据：超时日志一出，立刻能区分
  "软件没去连（配置为空/未启用）"与"软件连了但超时（IP/端口/枪未在 TCP 服务模式）"两种根因；
- 此前超时静默 + catch 降噪失效，等于"从头到尾没日志"，只能靠猜；
- 30s 节流兼顾"能看见"与"不刷屏"：现场每 30s 至少一条失败线索，日志总量可控。

### 优化点
- 首次连不上 30s 内即可在日志看到 `扫码枪(TCP)连接超时 19.87.6.100:9004（2000ms，后台持续重连）`，
  配合功能测试页状态灯，现场 10 秒内定位是连接问题还是读码问题；
- 实测：不可达 IP 下 8 秒内多次重连只产生一条超时日志（节流生效）。

## V2.13.9（2026-08-14）修复：设置页相机排序导致"默认铺排翻转" + 相机身份补全改按 IP

> 现场排查 CameraId 与点位映射的关联逻辑时发现两处隐患：
> **① P1（真实 bug）**：V2.13.8 设置页相机表按 CameraId 升序排序并**按表格行序保存**，列表从
> `[上相机(2), 下相机(1)]` 变成 `[下相机(1), 上相机(2)]`；而"前上相机后下相机"默认铺排
> （`DefaultWindowPointMap`/`AutoFitCameraStarts`/`EnsureWindowPointMaps`）按相机**列表顺序**解释
> ——任何触发"重新生成默认铺排"的路径（WindowPointForm 点"恢复默认"、相机点位表增删行/新增相机
> 加点位致映射长度变化后 `EnsureWindowPointMaps` 整表重置）都会生成"**先下后上**"的翻转铺排，
> 导致窗口编号语义翻转、`WindowEnabled` 禁用错位（运行时 `(CameraId,StationNo)` 反查仍唯一、检测
> 不坏，但窗口与点位/禁用的对应错）。已用构建产物反射实测确认翻转。
> **② P2（潜在 bug）**：`EnsureCameraIdentity` 补 PLC 通道地址用 `defaults[i]`（**下标**）匹配默认
> 相机；列表顺序被排序/手改 json 打乱后，下相机会被补成上相机的 2/5、上相机被补成 3/6，PLC 请求
> 40002 会误触发对面相机。

### 改动范围
- **`Views/SettingsForm.cs`**：相机表行 Tag 升级为 `CameraRowTag{Config, OriginalIndex}`；
  `CollectCamerasFromGrid` 收集后按 `OriginalIndex` **恢复原始配置顺序**回写 `_cfg.Cameras`
  （新增行 `-1` 排最后、多条新增行稳定保序）；`LoadCameraRows` 排序只影响**展示**；
  `RenumberCameraSeq` 适配新 Tag。
- **`Utils/ConfigStore.cs`**：`EnsureCameraIdentity` 补 `CameraId` 与 PLC 通道地址一律改按
  **IP 匹配 `DefaultCameras()`**（不再按下标 `defaults[i]`），顺序自由后不再张冠李戴。
  新增 **`EnsureDefaultCameraOrder`** 迁移：加载时检测"两台默认相机恰好颠倒（IP 212 在 213 前）"
  的历史配置，自动恢复现场默认顺序 `[上, 下]`（自定义相机不干预）——因为仅靠"保存恢复原始顺序"
  救不了 V2.13.8 期间已落盘成 `[下,上]` 的存量 json，必须加载时迁移一次，否则恢复默认/点位表重置
  仍会得到"先下后上"的翻转铺排。

### 为什么这么改
- **P1**：排序本意是"整理展示顺序"，但默认铺排依赖列表顺序，"保存顺序=排序顺序"等于把
  "展示顺序"污染进"持久化顺序"。改为**保存恒保持原始顺序、排序只影响展示**，两端彻底解耦——
  所有依赖列表顺序的逻辑（默认铺排/恢复默认/点位表重置）回归出厂正确，"前上相机后下相机"不变。
- **P2**：`defaults[i]` 按下标匹配是"假设列表顺序=出厂顺序"，该假设已被排序功能打破；IP 是相机的
  稳定身份（`DefaultCameras` 现场固定 213/212），按 IP 匹配与 CameraId 补法同源、永不张冠李戴。

### 优化点
- 现场正常操作（改设置保存/新增相机/恢复默认/编辑点位）不再可能让窗口↔点位铺排方向翻转；
- 手改 json 相机顺序、跨机拷贝配置也能正确补身份与通道地址；
- 反射实测：表格展示 `[212,213]`（升序）、保存 `[213,212]`（原始）、默认铺排窗口1=上相机点位1 ✓。

## V2.13.8（2026-08-14）扫码枪空配置兜底 + 上电结果寄存器复位 + 设置页相机按 ID 排序

> 现场反馈：工控机 `Test-NetConnection 19.87.6.100 -Port 9004` 能通，但软件里扫码枪状态一直是
> 未连接、功能测试页也找不到扫码枪选项。根因：配置文件 `scanners` 段为空（或缺失）时，
> `ConfigStore.ApplyDefaults` 只对 `null` 兜底、不兜底**空列表**——主窗体因此一台扫码枪实例都不建
> （测试页无选项、状态灯灰），跟网络通不通无关。顺带补上两处现场需求：上电把上位机结果寄存器
> 清零（防断电重启残留旧值被误当新结果）、设置页相机表按 CameraId 升序排列。

### 改动范围
- **`Utils/ConfigStore.cs`**：`ApplyDefaults` 对 `Scanners` 由"仅 null 兜底"改为"**null 或 空列表**
  都兜底一台现场默认 TCP 扫码枪"（`Enabled=true / Mode="Tcp" / 19.87.6.100:9004 / LON`，与
  SettingsForm TCP 模板行、OnSave 兜底完全一致）——与 Cameras 空列表兜底默认相机同一逻辑，杜绝
  "配置没写扫码枪 → 整机没有扫码枪可接"。
- **`Models/AppConfig.cs`**：`ScanConfig.Mode` 默认值由 `"Serial"` 改为 `"Tcp"`。现场基恩士就是
  TCP/IP 无协议；旧配置/新建实例缺 `mode` 字段时，反序列化默认值决定走哪个实现——改前缺字段误走
  串口（连 COM3），改后走 TCP 收码，贴合现场。
- **`Services/PlcService.cs`**：新增"上电/从站重建初始化"`ResetResultRegisters()`——`EnsureConnected`
  每次成功建站后，把扫码结果（`ScanResultAddress`，40004）与全部已注册的相机结果
  （`PlcResultAddress`，40005/40006…）统一写 0；新增 `SetCameraResultAddresses(cameras)` 供
  MainForm 注册各相机结果地址（0=未配置跳过）。覆盖软件启动、断线重建、热更重建三个时机。
- **`Views/MainForm.cs`**：`BuildServices` 建好相机列表后调用 `_plc.SetCameraResultAddresses(cams)`。
- **`Views/SettingsForm.cs`**：`LoadCameraRows` 相机表按 **CameraId 升序**展示/保存（1,2,3,…；
  未填编号的 0 排最后按原序）。排序只动"显示顺序 + 保存顺序"，不改任何相机字段——点位映射
  （WindowPointMaps）、PLC 通道地址、存图 `{相机}` 目录全部以 CameraId 为关联键（V2.13.4/2.13.5
  已彻底解耦），运行时行为零变化。

### 为什么这么改
- **扫码枪"有网却没枪"**：空 `scanners` 配置下主窗体一台扫码枪都不建，`19.87.6.100:9004` 可达也
  无从连起；兜底默认 TCP 枪后，现场重开即接入、日志出现 `扫码枪(TCP)已连接`。
- **上电残留**：PLC 主站断电重启后，上位机结果寄存器若残留上次 1/2/3，会被主站误当本拍新结果；
  上位机从站一就绪主动清 0（PLC 侧由梯形图上电清 0，两侧各复位各的）。
- **相机排序**：现场认知是"相机按编号排"（下相机=1 在前、上相机=2 在后），设置页/主界面统一按
  编号升序更符合现场习惯；身份关联早已脱离列表顺序，排序安全。

### 优化点
- 现场扫码枪接入不再依赖"配置里恰好写对了 `mode`"：缺 `scanners` 段、空数组、缺 `mode` 字段三种
  情形都能落到 TCP 默认枪；
- 上电初始化幂等、覆盖断线重建/热更重建，日志可见 `上电初始化：上位机结果寄存器已全部复位为 0`；
- 相机列表升序让"相机ID"列所见即所得，改编号/对位不再需要人为按顺序排列表。

## V2.13.7（2026-08-14）相机结果"判定即写"：PLC 拿结果不再等 FTP 图到位 + 归档

> 现场反馈"PLC 反馈上位机给出相机的结果慢"。排查链路发现根因：相机 OK/NG 判定在 T2 触发+读判定时
> 就已知（毫秒级），但 `DoCameraShot` 原实现把 `code=isOk?1:2` 与写 PLC 结果放在**取图（FTP 等图
> 0.5~2s）+ 归档 + 删源全部完成之后**——PLC 等结果白白陪跑一轮图传输。本次把"判定→写结果"提前到
> 判定一返回就落 PLC，取图/归档/显示降级为纯异步补充材料。

### 改动范围
- **`Services/ProductionCoordinator.cs`**：
  - `DoCameraShot` 判定（`TriggerAndRead`/退化 `SendTrigger`）成功返回后**立即** `_chanResult = code`
    并 `_plc.WriteCameraResult(cfg, code)`（1=OK/2=NG），随后取图/归档照常异步执行——**图中途没到/
    归档失败不再回退结果**，只记日志 + `ErrorRaised` 警告（结果以相机判定为准，图缺失只影响显示/存图）；
  - 新增 `volatile bool _taskDone` **通道释放闸门**：`BeginCameraChannel` 正常分支置 false、skip 分支置 true；
    `DoCameraShot` 的 `finally` 置 true；`StepCameraChannel` step2 由"PLC 已复位请求"改为
    **"PLC 已复位请求 **且** `_taskDone`"** 才复位结果寄存器并释放通道——判定即写后 PLC 可能很快读走结果并
    复位请求，但上一拍 Task 可能还在归档，此时若释放通道会让下一拍请求开新 Task 导致**同相机并发取图/删源
    （处理即删会互相删掉对方刚归档的图）**，闸门杜绝该竞态；
  - `StepCameraChannel` step1 保留轮询线程"读到 `_chanResult` 再写一次结果"作兜底（幂等：① skip 分支
    3 没有 Task 只能靠这里写；② 兜底 Task 提前写失败的极端情况）。

### 为什么这么改
- **PLC 要的是相机判定结论，不是图**：40005/40006 语义就是 OK/NG；图是上位机自用的显示/归档材料。
  原实现把"材料齐全"当成了"结果"的充分条件，导致 PLC 等结果时长 = 相机推图 + 归档（现场数百 ms~2s）。
- **结果一致性与旧版零差异**：正常链路判定即写值与旧版"取图完再写"完全一致（都是 `isOk?1:2`）；
  唯一差异是极端场景"判定 OK 但图缺失"——旧版会 NG(2)、新版按判定 OK(1) 上报（图缺失有日志/警告兜底），
  这是本次语义的明确取舍。

### 优化点
- PLC 收到相机结果不再等图传输：判定（T2 响应）→ 结果落 PLC 的时延从"数百 ms~2s 图链路"降到"毫秒级"；
- `_taskDone` 闸门保证提速**不引入**同相机并发取图混图/删源竞态，状态机仍然单通道串行；
- 失败路径不变：触发/读判定失败、切程序失败仍在 `finally` 落 `_chanResult=2`（NG），PLC 照常收结果。

## V2.13.6（2026-08-14）FTP 取图信号加速恢复 + ImageStore 所有权修正（修复切型号后监听失效）

> 排查发现 `ImageStore.AddMonitor`/`FtpFileArrived` 长期是**无调用方的死代码**（取图链路早已重构为
> `WaitForFtpImage` 主动轮询），且协调器 `Dispose()` 原本会调用 `_imageStore.Dispose()`——一旦补上
> watcher，`SwitchModel` 只重建协调器、复用同一 ImageStore 时监听会被误关。本次把文档里承诺的
> "事件信号加速 + 轮询兜底"双保险真正落地，并把 ImageStore 所有权明确化。

### 改动范围
- **`Services/ProductionCoordinator.cs`**：
  - 新增长度 `Math.Max(1, _cameraCfgs.Count)` 的 `ManualResetEventSlim[] _ftpArrive` 信号数组 + `_ftpHooked`
    标志，构造时订阅 `_imageStore.FtpFileArrived += OnFtpFileArrived` 并初始化信号；
  - 新增 `OnFtpFileArrived(int cameraIndex)` 回调：按相机下标 `Set()` 对应信号（Watcher 一推图立刻唤醒等图）；
  - `WaitForFtpImage` 等待循环由 `Thread.Sleep(200)` 改为 `_ftpArrive[idx].Wait(200)`（行首 `Reset()`
    清残留信号，事件到来自动醒来重扫目录，消除纯轮询最长 200ms 被动延迟），超时轮询/`FindLatestPair`
    重扫逻辑不变；
  - **`Dispose()` 不再 `Dispose(_imageStore)`**，改为退订 `FtpFileArrived` 事件 + 释放全部信号对象
    （ImageStore 归 MainForm 所有）。
- **`Views/MainForm.cs`**：
  - `BuildServices` 创建 `_imageStore` 后循环每台相机 `_imageStore.AddMonitor(dir, ci)` 启动 FileSystemWatcher
    （目录规则与 `FtpDirFor` 一致：相机 `FtpUploadDir` 非空用它、否则回退全局 `FtpRootDir`）；
  - `ApplyRuntimeConfig` 重建服务前显式 `_imageStore?.Dispose()` 释放旧 watcher（热更不泄漏句柄）；
  - `FormClosing` 关闭流程补 `_imageStore?.Dispose()`（此前由协调器代关，现所有权归一后主窗体负责）。

### 为什么这么改
- **死代码复活**：`AddMonitor`/`FtpFileArrived` 只能配合"等图流程用信号唤醒"才有意义，原实现没有订阅方，
  AGENTS.md 里"事件加速"的描述名存实亡；本次把文档承诺落回真实代号。
- **所有权单点**：ImageStore 带独立 watcher 生命周期，只应被创建它的 MainForm 释放；协调器切型号重建
  （SwitchModel）复用同一 ImageStore，若由协调器 Dispose 会导致切型号后监听全关、信号加速失效。
- **失图兜底不受影响**：信号只做"提前唤醒"，即使事件完全失效，原有 200ms 轮询 + `ImageWaitMs` 超时重扫
  仍能取到图，双保险语义与 V2.13.6 前一致。

### 优化点
- 相机推图 → 等图醒来的时延从"最长 200ms 轮询"降到"事件即至"，生产节拍更稳；
- 修复"热更/切型号后 watcher 泄漏或失效"两个隐患（旧 watcher 句柄释放 + 新协调器重新订阅）；
- 无配置/行为变化，启动日志新增 `相机[N]开始监听 FTP 目录：…` 便于现场核对该相机监听的是否正确目录。

## V2.13.5（2026-08-14）相机ID落实为唯一关联键 + 相机PLC通道地址显式化（废除"按列表位置自动分配"）

> 承接 V2.13.4（cameraId 新增字段）。本次把 cameraId 从"显示用编号"彻底落实为**运行时唯一关联键**，
> 同时把每台相机的 PLC 请求/结果通道地址从"0=按相机列表位置自动推导"改为**显式配置**
> （0=未配置通道、不参与轮询），去掉最后两处"相机身份=列表下标"的隐式约定。

### 改动范围
- **`Models/AppConfig.cs`**：`WindowPointItem` 字段 `cameraIndex`（列表下标）→ **`cameraId`**
  （真编号，与 `CameraConfig.CameraId` 一致）；窗口↔点位映射（`windowPointMaps` JSON）属性名随之
  由 `cameraIndex` 变为 `cameraId`，旧 JSON 不再反序列化成功（由 ConfigStore 检测重置）。
- **`Services/PlcService.cs`**：删除 `CamRequestAddress`/`CamResultAddress` 两处"按列表位置自动推导"
  （含越界保护宏）；`ReadCameraRequest(cam, out stationNo)` / `WriteCameraResult(cam, code)` 签名简化，
  地址一律读相机配置 `PlcRequestAddress`/`PlcResultAddress`，`0`=未配置通道（读按无请求返回、写跳过）。
- **`Services/ProductionCoordinator.cs`**：轮询/触发/结果流转全程以相机 ID 定位——`BeginCameraChannel`
  接收 `cameraId` 而非下标，`_activeCh` 存相机 ID；`IndexOfCamera(id)` 由 ID 反查下标取相机对象与点位表。
- **`Views/WindowPointForm.cs`**：点位编辑候选、占位检测、交换位置均改为以 `CameraId` 为键
  （`CameraId>0` 用真编号、`0` 回退行序，与 Coordinator 的 CameraIdFor 同规则），新增
  `FindCameraById`/`IndexOfCameraById` 供显示反查。
- **`Views/DevTestForm.cs`**：调用新签名 `ReadCameraRequest`/`WriteCameraResult`。
- **`Views/SettingsForm.cs`**：相机表 PLC 请求/结果列语义文案更新为"0=未配置/必填"（不再是"0=自动"）。
- **`Utils/ConfigStore.cs`**：
  - 新增 `EnsureCameraIdentity`：旧配置相机 `cameraId=0` 时按"IP 匹配默认相机真编号"补齐
    （213→2、212→1），匹配不上按行序；`plcRequestAddress/plcResultAddress=0` 且第 1/2 台时按默认
    补齐 2/3、5/6（旧"0=自动"语义固化成显式值），**保证旧配置升级后相机仍参与轮询、行为不变**；
  - `EnsureWindowPointMaps` 增加 `ContainsLegacyCameraIndex` 检测：映射表存在 `CameraId<=0` 条目
    （旧 JSON `cameraIndex` 被新属性名忽略的结果）即视为旧格式、重置该型号默认铺排。

### 为什么这么改
- **相机身份彻底不依赖列表位置**：此前仍有两处按"列表下标"取相机身份——`WindowPointItem.CameraIndex`
  （窗口↔点位映射，V2.13 引入）与 `PlcService` 的通道地址自动推导（V2.12.6 引入）。保留它们意味着
  "新增/删除/排序相机"仍会悄悄改变通道或点位归属，是全项目最后的隐式下标隐患。本次统一收敛到 `CameraId`。
- **通道地址显式同现场可控**：0 的双语义（旧=自动、V2.12.6 起第3台=未配置）容易误配；现在统一
  "0=未配置"，前两台默认值由配置迁移固化成显式写入，现场加相机必须到设置页填地址，杜绝"以为配好了
  实际在自动"的陷阱。

### 优化点
- Coordinator / WindowPointForm / SettingsForm / DevTestForm 各层的相机定位规则收敛为同一套
  `CameraIdFor`（真编号优先、0 回退行序展示），删除全部下标依赖；
- 旧配置文件（V2.13.3 及更早）自动迁移：补相机ID、补通道地址、重置旧格式窗口映射，升级后无感继续生产；
- 窗口↔点位映射 JSON 结构变化有明确自愈路径（长度/旧格式检测→重置默认），不会带病运行。

## V2.13.4（2026-08-14）相机编号升级为独立"相机ID"字段：上相机=2、下相机=1（与存图目录号一致）

> 现场要求：设置窗体相机列表第一列不再是"行序序号"，而是**相机真正的编号**。按存图地址对应——
> 上相机推到 `D:\IV存图\2` → **上相机=相机2**（IP `19.87.6.213`）；下相机推到 `D:\IV存图\1` →
> **下相机=相机1**（IP `19.87.6.212`）。IP 已实测正确、不动。

### 改动范围
- **`Models/AppConfig.cs`**：`CameraConfig` 新增 `cameraId` 字段（基恩士真编号，`0`=未填）；
  `DefaultCameras()` 默认上相机 `CameraId=2`、下相机 `CameraId=1`，注释写明与存图目录号一一对应。
- **`Views/SettingsForm.cs`**：相机表第一列由只读"序号"改为**可编辑"相机ID"**——读/写 `cameraId`
  （`0`/旧配置按行序兜底显示）；增删行后 `RenumberCameraSeq` 只给未填编号行补行序、
  **已配置真编号的行不被覆盖**；"添加相机"新行默认填 0 走行序兜底，避免复制上相机编号 2 造成重复。
- **`Views/MainForm.cs`**：`CamDisplayName` 无名称回退"相机N"优先取 `cameraId`（`>0`）、其次行序。
- **`Views/DevTestForm.cs`**：相机下拉/存图目录名/删除日志的无名称回退同步优先 `cameraId`。
- **`Views/WindowPointForm.cs`**：点位矩阵/相机下拉等 5 处无名称回退同步优先 `cameraId`。
- **`Services/ProductionCoordinator.cs`**：`CameraLabel` 与存图目录名兜底优先 `cameraId`；日志去冗余编号。
- **文档同步**：`docs/IrisVision.md`（§1 设置页相机表说明、§4.4 默认相机说明、§4.5 字段表补
  `cameraId`、§7 配置示例、§8 版本）、`CHANGELOG.md`、`AGENTS.md`（相机 ID 约定）。

### 为什么这么改
- **不能靠交换相机列表顺序实现编号**：PLC 通道地址按"相机列表位置"自动分配（第1台=协议40002=上相机、
  第2台=40003=下相机，`PlcService.CamRequestAddress`）。列表一交换，40002 就从"上相机"变成"下相机"，
  与 PLC 主站程序冲突、三拍握手全错。故编号独立存 `cameraId` 字段，列表顺序/PLC 通道/窗口映射/
  存图点位（点位表按相机下标）**全部不动**，零协议影响。

### 优化点
- 相机真编号与"列表位置"彻底脱钩：现场相机编号调整（如改相机3/4）只改 ID 列，不牵连 PLC 通道与点位表；
- 设置页、主界面、功能测试、点位配置四处的"相机N"回退统一走 cameraId，所见一致；
- 旧配置（无 `cameraId`）自动按行序兜底显示，兼容升级不崩。

## V2.13.3（2026-08-14）修复 FTP 取图目录配对错位：上/下相机窗口显示对面相机的图片

> 现场反馈：**上相机触发的确实是上相机（触发指令走相机 IP，正确），但 MainForm 窗口显示的图片是
> 下相机的**。排查确认根因是**上/下相机的 FTP 取图目录配反了**：现场相机推图目标是"上相机→
> `D:\IV存图\2`、下相机→`D:\IV存图\1`"（**与安装位置相反配对**，上相机推到 `\2`、下相机推到 `\1`），
> 而默认配置 `DefaultCameras()` 写成"上→`\1`、下→`\2`"。触发链路（IP 指令式 T1/T2）正确，但取图按
> `FtpUploadDir` 扫 FTP 目录，扫到的是对面相机的图 → 窗口显示错位。DevTestForm（功能测试）与主窗体
> 共用 `_config.Cameras` 的 `FtpUploadDir`，同样受影响、随之修正。

### 改动范围
- **`Models/AppConfig.cs`**：`DefaultCameras()` 互换两台相机的 `FtpUploadDir`（上相机→`D:\IV存图\2`、
  下相机→`D:\IV存图\1`），注释同步"上/下相机取图目录与安装位置相反配对"及 V2.13.3 修正说明。
- **`Views/SettingsForm.cs`**：默认相机模板行/添加行注释同步新目录（实际取值来自 `DefaultCameras()`，
  自动跟随修正）。
- **文档同步**：`AGENTS.md`、`README.md`、`docs/IrisVision.md`（§1 FTP 说明、§2.3 设备清单、
  §4.4 多相机配置、§4.6 校准清单、§7 配置示例/核对事项、§8 版本）全部把"上→\1/下→\2"更正为
  "上→\2/下→\1"并注明与安装位置相反配对。

### 为什么这么改
- "触发正确、显示错位"只可能出在取图（FTP 目录）这一环——触发与取图用两条不同链路，目录绑反就会
  出现这种"触发对、图错"的现象；互换默认目录即对齐现场实际推图位置。
- 主窗体 `_windowControls[windowIndex]` 显示 / DevTestForm `ResolveLatestFtpPair` 都读相机配置的
  `FtpUploadDir`，配置这就是唯一数据源，一处改、两边同时正确，不引入任何逻辑分支。

### 优化点
- 一次修正根治两处（主窗口显示 + 功能测试取图），无行为副作用；
- 无 PLC 协议/寄存器/相机指令变化，纯相机映射配置修正，风险低。

## V2.13.2（2026-08-14）窗口图片显示提速：显示不等归档（jpeg 一到即预览）+ 解码移出界面线程 + 缩略图

> 现场反馈主窗体窗口图片"显示慢"。拆解拍照→显示整条链路，找到两类问题：
> **① 显示延迟（本次主攻）**：FTP 模式 `WaitForFtpImage` 等到 jpeg 后，旧实现要等
> `SaveImageFilePair` 把 **jpeg + iv4p 两个文件都复制完**才会抛显示事件；iv4p（基恩士复盘私有格式）
> 常比 jpeg 大，且 `CopyWithRetry` 遇到相机仍在写文件会 `Sleep(400)`×3 重试——显示被 iv4p 复制和重试
> 白白拖慢几百 ms 到 1s+，而窗口只需要 jpeg。
> **② UI 卡顿（同步修复）**：`OnInspectionFinished` 在 UI 线程同步"读盘+GDI+ 解码全尺寸原图"
> （基恩士 2592×1944），每窗口每次刷新都掉帧。

### 改动范围
- **`Models/WindowData.cs`**：新增 `PreviewImage`（Image，V2.13.2）——协调器提前加载好的内存缩略图，
  随事件带给 UI；null 时 UI 回退按 ImagePath 后台加载。
- **`Services/ProductionCoordinator.cs`**：
  - 新增 `LoadThumbnailSafe(path, maxDim=1280)` 静态方法——`FileShare.ReadWrite`（同 LoadImageSafe）+
    等比降采样到最大边 1280 的小图（HighQualityBicubic），失败返 null 不抛异常；
  - `DoCameraShot` 的 FTP 分支：`WaitForFtpImage` 拿到 jpeg 后、`SaveImageFilePair` 归档**之前**即
    `preview = LoadThumbnailSafe(jpeg)`（源文件此刻未删、提前读不影响归档；读到半截/失败=null 走 UI
    回退，无副作用）；归档/删 FTP 源逻辑原样不动；`WindowData.PreviewImage = preview`；归档失败
    （hasImage=false）时原地 `preview?.Dispose()` 防句柄泄漏。
- **`Views/MainForm.cs`**：`OnInspectionFinished` 三层处理——`UpdateCountsTitle`（计数/标题轻量更新，
  立即回 UI，不拖慢 PLC 握手）＋ 有 `PreviewImage` 直接转交 UI（最快路径，零磁盘 IO）＋ 无预览图则
  `Task.Factory.StartNew` 后台读盘/解码/降采样后小图回 UI；窗口重建/关窗竞态原地 Dispose 防泄漏。
- **文档同步**：`CHANGELOG.md` / `docs/IrisVision.md`（§8） / `AGENTS.md`（红线补"显示不等归档"）。

### 为什么这么改
- "显示慢"的根子是"显示等归档"：窗口只需要 jpeg，却等 iv4p 复制完才出图。把提前加载的 jpeg 预览图
  随事件带走，显示链变成"jpeg 到位 → 预览"，省掉 iv4p 复制（含 400ms×3 重试）与删源两步；
- 归档语义零破坏：`SaveImageFilePair` + 删 FTP 源顺序原样，只是显示与归档解耦，含完整回退链——
  预览失败降级到"按归档副本后台加载"，可靠不回退到旧慢逻辑。

### 优化点
- 画面到窗口明显提速：FTP 图一到即显示，不再等 iv4p 归档；
- UI 线程零解码/零磁盘 IO（有预览图时）；无预览时后台缩略图提供，界面不卡；
- 内存更省：窗口只持有几百 KB 缩略图（1280 上限，普通窗口超采样锐利、全屏放大仍可看清）。

## V2.13.1（2026-08-14）"交换位置"放开跨相机：任意两窗口（含上/下相机）可互换点位

> V2.13 恢复的"交换位置"曾限制**仅同相机内允许**，理由是担心"上下相机同号点位跨相机交换会让
> '相机+点位→窗口'反查语义混乱"。经复核该担心不成立：窗口↔点位映射用【归属相机+点位号二元组】
> 区分同名点位（上相机·点位3 ≠ 下相机·点位3），运行时反查键 = (CameraIndex, StationNo)，两窗口
> 互换只是互换映射值、值集合不变且每值仍唯一，反查唯一性天然保持。现场实际诉求正是"上相机点位
> 与下相机点位互换位置"（换路内容），本次放开跨相机交换。

### 改动范围
- **`Views/WindowPointForm.cs`**：`SwapCells` 删除"仅同相机内"拒绝分支，任意两窗口直接互换
  （含跨相机）——交换的是"窗口↔(归属相机, 点位)"的对应（写回 WindowPointMaps），**不改各相机
  点位表 / ModelStationPrograms 程序映射**；`ToggleSwapMode`/`OnCellClick` 提示、`HintDefault`、
  类头注释同步去掉"仅同相机内"说法并说明跨相机为何安全（二元组反查、值集合不变）。
- **`Views/SettingsForm.cs` / `Views/SettingsForm.Designer.cs`**："窗口/点位配置…"按钮 ToolTip
  与提示文本的"交换位置同相机内互换两窗口"更新为"任意两窗口互换（含跨相机，改窗口↔点位对应、
  不改相机点位/程序表）"。
- **文档**：`AGENTS.md`（统一模型段"交换仅同相机内"约定修正为跨相机放开）、`README.md`（可配置项
  说明）、`docs/IrisVision.md`（§1 显示段点位交换操作说明、§4.4 存图点位旧描述顺带修正为
  V2.12.1 起的相机点位号模型、§8 版本新增 V2.13.1 条）、`CHANGELOG.md`。

### 为什么这么改
- 现场诉求：不同相机可能对应相同名字/序号的点位（如上相机点位3、下相机点位3），但它们是**不同
  的点位**，需要靠"归属相机·点位号"区分（现状 `WindowPointItem{CameraIndex,StationNo}` 已做到）；
  上相机点位与下相机点位要能互换位置（窗口↔点位的对应关系可调），V2.13 的"仅同相机内"限制与
  此诉求冲突，且其"跨相机交换会混乱反查"的推断经复核是错的。
- 交换位置本就只改"窗口↔点位"对应、不改"相机↔点位"对应——与"编辑点位"同语义。

### 优化点
- 交互与现场一致：跨相机互换不再被拦死，两张表（窗口↔点位、相机点位/程序）职责清晰；
- 关联逻辑零改动自洽：`TryResolveActiveWindow` 反查 / `EditSelectedPoint` 候选排除 /
  `DoCameraShot` 存图（{相机} 目录层）/ `ResolveProgramForStation` 切程序全部基于二元组，
  值集合不变 → 每值唯一 → 反查唯一，无需任何联动修正。

## V2.13（2026-08-14）恢复窗口↔点位手动编辑：编辑点位/交换位置/恢复默认，结果按型号存 WindowPointMaps

> V2.12.1 统一模型把"窗口↔点位"锁死为由相机点位表唯一决定（编辑点位/交换位置/恢复默认全部置灰），
> 现场反馈需要能在保持"窗口总数 = 各相机点位表条目和"的前提下，手动调整"哪个窗口对应哪台相机
> 的哪个点位"（换路内容、给窗口换点位）。本次恢复三件编辑能力，并把编辑结果从"运行时临时逻辑"
> 升级为**按产品型号分表持久化的独立映射 `DisplayConfig.WindowPointMaps`**：
> 默认不编辑时行为与 V2.12.1 完全一致（前上相机后下相机铺排），编辑后运行时按映射反查窗口。

### 改动范围
- **`Models/AppConfig.cs`**：
  - 新增 `WindowPointItem`（`{CameraIndex, StationNo}`，窗口→(相机,点位) 单项）与
    `ModelWindowPointMap`（`{ModelName, Points}`，按产品型号分表）两个模型类；
  - `DisplayConfig` 新增 `WindowPointMaps`（`List<ModelWindowPointMap>`，按型号分表持久化）与
    统一静态方法：`DefaultWindowPointMap(cameras, model)`（前上相机后下相机默认铺排）、
    `ResolveWindowPointMap(cameras, model, maps)`（型号有表且长度一致→用该表，否则回退默认）；
  - `WindowCountFor/ResolveLayout/AutoFitCameraStarts` 保持为各层统一窗口数/行列计算的唯一入口。
- **`Utils/ConfigStore.cs`**：新增 `EnsureWindowPointMaps`，在 `ApplyDefaults`（加载）与 `Save`
  两处调用——为每个候选型号（ProductModels ∪ 当前 ProductModel）补表：缺型号表建默认铺排表、
  已有表长度 ≠ 窗口总数（点位表增删后没跟上）重置默认、长度恰好匹配则保留用户编辑过的映射。
- **`Services/ProductionCoordinator.cs`**：
  - 构造新增 `List<ModelWindowPointMap> windowPointMaps` 参数，经 `ResolveWindowPointMap`
    解析当前型号映射存 `_windowPointMap`；
  - `TryResolveActiveWindow` 改为**优先从 `_windowPointMap` 反查**（遍历找 CameraIndex==camIdx 且
    StationNo==stationNo 的唯一窗口，同一"相机+点位"只对应一个窗口），查不到/窗口禁用仍回 3 跳过；
    映射为 null 的极端情况回退旧"相机点位表条目位置"定位（语义与默认铺排等价）。
- **`Views/MainForm.cs`**：两处 `new ProductionCoordinator(...)`（BuildServices 与 SwitchModel）
  补传 `_config.Display.WindowPointMaps`；新增 `_windowPointMaps` 字段并在 ExtractRuntimeConfig 赋值。
- **`Views/WindowPointForm.cs`（核心）**：
  - 构造新增 `List<ModelWindowPointMap> windowPointMaps` 参数，`_windowPointEdits`（按型号分表的
    编辑副本）随当前铺排型号 seed（目标里有同长度映射则载入继续编辑）；
  - 恢复三按钮：**编辑点位**（选中窗口 → 弹候选下拉，候选 = 当前型号各相机点位表已有点位 −
    已分配给其他窗口的组合，保证"相机+点位"唯一）、**交换位置**（交换模式点两个窗口，仅同相机内
    允许，跨相机提示改用编辑点位）、**恢复默认**（重置该型号默认铺排 + 全部窗口重新启用）；
  - `ResolveWindowSource` 改从编辑副本查"相机名·点位N"标注；`OnCellClick` 支持交换模式两次点击；
  - `OnOk` 把 `_windowPointEdits` 按型号合并写回 `WindowPointMaps` 目标（同实例引用，设置页保存落盘）；
  - 切型号（ApplyMatrixForModel）为新型号 seed 编辑副本；类头 ASCII 图与注释同步 V2.13 语义；
  - **窗体加宽（640→760）**：`lblHint/pnlMatrix/tblMatrix/grpProgram` 内容宽 600→720，矩阵格子
    变宽后"归属相机·点位号"第二行（7 列时格子约 94px）能一行显示完；`dgvPrograms`/`lblProgNote`
    同步加宽，确定/取消贴右缘，`lblProgHint` 文案修正（去掉已移除的"默认"项说法）；
     相机下拉 `cmbCamera` 加宽 140→190（+`DropDownWidth=230`，IP 完整显示），`lblModel/cmbModel/
    lblProgHint` 依次右移避让。
  - **相机↔型号联动过滤（V2.12.x 增强，含本次）**：相机候选=当前型号下"有点位"的相机
    （`ProgramsFor(型号).Count>0`）、型号候选=当前相机"有点位"的型号，二者双向过滤：
    型号切到只有一台相机有点位的型号（如 Z121 只有下相机）时，相机下拉自动默认选中那台、
    且不出现该型号下没有点位的相机；反向：相机先选中时，型号下拉不出现该相机没有点位的型号
    （如上相机不出现 Z121、下相机不出现 U172）。过滤空集回退全量防下拉为空；
    位置→相机下标经 `_cameraPositions` 换算，`_syncing` 抑制双向过滤事件死循环。
  - **初始默认 + 型号延迟生效（含本次）**：打开时 **cmbCamera 默认=第一台相机、cmbModel 默认=
    主界面当前型号**（若该型号不在第一台相机候选里则用其第一个选项）；WindowPointForm 程序映射区
    切型号经回调只同步设置页"产品型号"下拉（OnSave 写 `_cfg.ProductModel`）——**不实时传 MainForm
    切运营型号**：主界面标题栏型号下拉/窗口矩阵/协调器一律等用户点设置页【保存】后由
    `ApplyRuntimeConfig` 统一刷新（延迟生效；避免配置对话框里翻型号时主界面矩阵跟着乱跳。
    V2.12.x 曾实现"切型号即 SwitchModel 实时生效"，现场反馈改为延迟到保存后）。
  - **DataGridView DataError 修复（含本次）**：修复 WindowPointForm 打开报"DataGridViewComboBoxCell
    值无效"——根因：`ReloadProgramGrid` 加载的"相机+型号"编辑副本点位/程序号值可能不在下拉列候选里
    （打开时 `_matrixModel`（按主界面型号）与程序映射区 `_programModel`（第一台相机候选）不一致时
    点位列候选缺该相机的点位；或旧配置里有 >127 的越界程序号）。修复：① 程序号 >127 统一按"不切换"
    显示；② 逐行把实际点位/程序号**动态补进下拉候选**（任何值都能显示、可重选）；③ 挂
    `dgvPrograms.DataError` 吞掉漏网的边界值（`e.ThrowException=false`），打开不再弹异常对话框。
- **`Views/SettingsForm.cs` / `SettingsForm.Designer.cs`**：`WindowPointForm` 构造调用补传
  `_cfg.Display.WindowPointMaps`；`UpdateAutoFitUi` 与三处 ToolTip/提示文案更新——
  "自适应只影响行列形状、不影响点位编辑"，去掉"编辑点位/交换/恢复已锁定"的过时说明。
- **文档**：`docs/IrisVision.md`（§1 点位配置操作说明、§8 版本 V2.13 条目）、`AGENTS.md`
  （窗口矩阵统一模型段更新 V2.13 恢复编辑）、`CHANGELOG.md`。

### 为什么这么改
- V2.12.1 把点位编辑整个锁掉，现场换线/换机型时窗口与点位对应关系无法微调，只能手改 json。
  恢复编辑后，编辑结果要能被"主界面矩阵 / 运行时反查 / 存图点位"一致使用，故单独落成按型号分表
  的 WindowPointMaps，而不是继续复用已退役的 WindowStationMap（语义不同：WindowStationMap 是
  "窗口→整数点位"，无法表达"哪台相机的哪个点位"）。
- 默认（用户不编辑）映射 = DefaultWindowPointMap = 旧逻辑铺排，保证零配置行为不回归；
  长度校验兜底保证点位表增删后映射自动回退默认、不会越界或反查出两个窗口。

### 优化点
- 编辑点位候选限定"相机点位表已有点位"且自动排除已被其他窗口占用的组合，杜绝重复映射；
- 交换仅同相机内允许，规避"上下相机同号点位"跨相机交换导致的反查语义混乱；
- 恢复默认顺带全部启用窗口，避免"恢复铺排后还灰着"的困惑；每次编辑/交换/恢复均有日志。

## V2.12.6（2026-08-13）PLC 相机通道多相机化：每台相机一路请求/结果、地址可配

> 现场规划相机数量会超过 2 台，原握手协议把相机通道**写死为"上/下相机 = 40002/40003 请求 +
> 40005/40006 结果"**，地址不可配、只支持两台。本次把相机通道全部收进相机表：
> 每台相机各占**一路"请求+结果"**，地址可在设置窗体相机表单独指定，默认按相机序号自动分配，
> 上位机按相机表顺序轮询各台请求、结果写回活跃的那台相机通道。

### 改动范围
- **`Models/AppConfig.cs`**：
  - `PlcConfig` 删除 `CamUpRequestAddress/CamDownRequestAddress/CamUpResultAddress/
    CamDownResultAddress` 四个相机地址字段（新结构优先，旧配置余字段在 `ApplyDefaults` 忽略）；
  - `CameraConfig`（`Models/CameraConfig.cs`，首个多相机扩展字段）新增 `PlcRequestAddress`/
    `PlcResultAddress`（int，DataStore 索引，**0=按相机序号自动**，注释附"自动分配=协议号
    40001+n 请求 / 40004+n 结果"）；类头注释与 JSON 序列化含两新字段。
- **`Services/PlcService.cs`**：
  - 新增 `ReadCameraRequest(CameraConfig, int camIdx, out int point)`（读某台相机请求，地址
    0=按相机序自动、事务异常返回 false）与 `WriteCameraResult(CameraConfig, int camIdx, int code)`
    （写回活跃相机通道结果 0/1/2/3）；
  - 删除写死的 `ReadCamUpRequest/WriteCamUpResult` 等方法族（`ReadLocal` 精简）；
  - `ReadCameraRequest` 自动地址按 40001+n（n 从 1 起第1台=40002）；显式地址 0~65535 合法。
- **`Services/ProductionCoordinator.cs`**：
  - `PollNewRequest`/`BeginCameraChannel`/`StepCameraChannel` 全部改为**按相机表循环**：
    `_activeCh = camIdx + 1`（取代 V2.12.5 的 `channel == ChCamUp ? 0 : 1` 换算，**统一
    "通道号 = 相机序号+1"**）；当前相机固定取相机列表第 `camIdx` 台，无相机/该相机通道
    未配置地址时直接回结果 3（跳过）；删除通道常量 `ChCamUp/ChCamDown`；
  - 相机触发 `TriggerOneCamera` 去掉 `channel` 参数、直接按 `camIdx` 的相机配置取
    `programNo` 与点位表；`FinishAll` 等 SN 超时写扫码结果不变。
- **`Views/DevTestForm.cs`**：相机结果按钮改为**一次写全部相机通道**（`WriteCamRes` 遍历相机表
  `WriteCameraResult`），文本改"相机OK1/相机NG2/相机复位0"；`btnReadCamReq` 读全部相机请求；
  默认地址注释、类头 ASCII 图同步多相机语义；通用读写 `txtReadAddr` 默认值 2 改为 2（第1台请求）。
- **`Views/SettingsForm.cs`**：相机表新增"PLC请求索引/PLC结果索引"两列（0=自动/第3台起必填），
  `LoadCameraRows` 填值、`CollectCamerasFromGrid` 读回并校验 0~65535。
- **`Views/SettingsForm.Designer.cs`**：窗体加宽 **740 → 960**（ClientSize/pnlBottom），三张列表
  （相机/TCP扫码枪/串口扫码枪）宽 680→900、存图根目录/文件名模板输入框 570→790、底部保存/取消
  按钮移至右缘（750/850），相机表长列名（FTP目录、PLC请求/结果索引）两行放得下，底部按钮随
  窗体加宽保持贴右。
- **文档**：`docs/IrisVision.md`（§5.1/§5.2/§5.3/§5.4/§5.5 全部相机通道描述、§1 功能测试
  说明、§7 相机配置示例、第八部分 V2.12.6 条目；**修正 §5.5 相机结果取值范围补 3=跳过**）、
  `AGENTS.md`（PLC 握手协议地址约定段更新）、`CHANGELOG.md`。

### 为什么这么改
- V2.12.5 的 `channel == ChCamUp ? 0 : 1` 只修好了两台的错位，但通道语义仍是"写死的第1/第2台"。
  现场相机扩到 3 台、4 台时没有位置放；把通道地址与相机一一配对收进相机表后，加相机=加一行
  配置即多一条通道，业务层按相机序循环零特判。
- 相机结果写回"活跃的那台相机"由 `_activeCh = camIdx + 1` 统一：请求从哪台相机通道读到、
  结果就写回哪台，杜绝跨通道串号（再出现"触发这台上那台"的错位）。

### 优化点
- 支持任意台相机（第3台起在相机表指定地址即可）；相机结果值补 3=点位禁用跳过（与 5.2 一致）；
- 功能测试一次写全部相机通道，多相机联调不用逐台点；设置窗体配 PLC 地址可视化、不用手改 json。

## V2.12.5（2026-08-13）相机触发全回 3 根因修复（通道号↔相机下标错位）+ 三拍复位设计思想成文

> 现场实测：PLC 触发上相机、下相机，上位机都回 **3（点位禁用跳过）**、后续触发全部失效、不再拍照，
> 但点位确认是有效点位。排查 `ProductionCoordinator` 后定位根因：`BeginCameraChannel` 写的是
> `int camIdx = channel;`，直接把三通道状态机的**协议通道号（上相机=1、下相机=2）当相机列表下标
> （0/1）** 用——上相机触发被当成下标 1（下相机）去解析点位，上相机点位在下相机点位表里大多找不到
> → 回 3；下相机触发下标 2 越界 → 恒回 3。现场"怎么都是 3、不拍照"，正是这个错位 + PLC 未复位请求
> 叠加的表现。

### 改动范围
- **`Services/ProductionCoordinator.cs`**：
  - `BeginCameraChannel` 相机下标改为由通道显式换算：`int camIdx = channel == ChCamUp ? 0 : 1;`
    （上相机通道(1)→下标 0、下相机通道(2)→下标 1），并加"曾踩坑"注释说明两套编号；
  - 通道常量 `ChCamUp/ChCamDown` 注释修正为"通道号 ≠ 相机下标"的两套编号说明（原注释写
    "（相机下标 0）"与常量值 1 自相矛盾，正是误导来源）。
- **`docs/IrisVision.md`**：
  - §5.3 末尾新增技术总结"为什么必须是 PLC 复位请求→上位机才复位结果 / 不复位会怎样 / PLC 梯形图
    应对任一结果值（含 3）读到≠0 即复位请求"（三拍复位设计思想成文，供现场与 PLC 工程师对照）；
  - 第八部分版本演进新增 V2.12.5 条目说明根因与修复。
- **`CHANGELOG.md`**：本小节。

### 为什么这么改
- 通道号 1/2 是"协议第几个通道"，相机下标 0/1 是"相机列表第几个"，二者历史上曾假设相等，实际差 1，
  导致所有相机触发都错位/越界。显式三目换算一刀切清，杜绝再混。
- "PLC 读到结果 3 也必须复位请求"是三拍握手对任一结果值的要求（结果寄存器单值共享，必须等 PLC
  "已读走"回执才能清零）；现场梯形图若只对 1/2 复位、遇 3 不动，上位机会永久停在等请求清零，
  后续触发不被受理——这也是本次实测"继续触发触发不了"的叠加剧因，特成文记录。

### 优化点
- 修复后：PLC 触发上相机走相机 0、触发下相机走相机 1，点位按各自型号表解析、正常返回 1/2；
  结果 3 只在"点位确实不归该相机/窗口禁用"时出现，排查口径清晰。

## V2.12.4（2026-08-13）WindowPointForm 型号下拉只列真实型号 + 默认选中与主界面一致

> 用户要求：① 打开"窗口/点位配置…"时，下半区"相机程序映射"的型号下拉**默认选中与主界面
> 标题栏型号一致的值**（此前只在"自适应"下默认选当前型号、非自适应默认落在"默认（不区分型号）"）；
> ② 去掉"默认（不区分型号）"下拉项——型号下拉只列真实产品型号，选哪个型号就编辑哪张
> `ModelStationPrograms` 表，dgvPrograms 显示随型号下拉联动（ReloadProgramGrid 本就按 `_programModel`
> 刷新，删默认项后 `_programModel` 恒为真实型号，联动语义唯一）。

### 改动范围
- **`Views/WindowPointForm.cs`**：
  - 型号下拉候选 = **当前运营型号 ∪ 全局产品型号列表**（主界面标题栏型号 `_productModel` 先加入并去重，
    保证默认能选中、能编辑到这张表），**删除"默认（不区分型号）"项**（`DefaultModelText` 常量移除）；
  - 默认选中 = 构建传入的当前运营型号（`cmbModel.Items.IndexOf(_productModel)`，与主界面标题栏一致；
    型号为空时兜底选首个候选；`Items` 为空时不再盲设 `SelectedIndex=0` 防越界）；
  - `_programModel` 语义改为**恒为真实型号**（原 `""`=默认表分支全删，`SelectedIndexChanged` 同步简化）；
  - `_programEdits` 编辑副本不再建 `""` 默认槽；**`OnOk` 不再写回 `StationPrograms`**（默认表保留原值
    不动，防旧配置升级后一点确定误清空成空表，仍作型号没配表时的运行时回退）；
  - 矩阵重建 `matrixModel` 直接取选中型号（原"选默认回到 `_productModel`"分支随默认项一起删除）。
- **文档**：`docs/IrisVision.md`（§6 窗口点位配置章节）、`AGENTS.md`（WindowPointForm 型号双下拉
  约定改为 V2.12.4 定稿）、`CHANGELOG.md`。

### 为什么这么改
- 现场型号下拉的目的是"编辑哪张型号映射表"，"默认（不区分型号）"项会让非自适应下打开就落在旧
  `StationPrograms` 表，与主界面当前运营型号错位、编辑对象容易搞混；只列真实型号且默认选中当前运营
  型号后，所见即所得（打开即编辑当前型号的表）。
- 默认表 `StationPrograms` 代码仍在运行时回退使用（`ResolveProgramForStation` 型号没配表才查它），
  只是界面不再提供编辑入口，故保留数据、不写空、不清空。

### 优化点
- 打开点位窗体即直接落在当前运营型号的映射表，无需手动切换；编辑对象与主界面标题栏所见一致；
- 型号下拉候选与主界面标题栏下拉各自独立维护，当前型号不在候选里也能选中并新建该型号表。

## V2.12.3（2026-08-13）PLC 地址改干净（配置直接存索引）+ 默认型号修复窗口塌缩

> 三件事：① 按用户要求"改就改干净、不兼容旧逻辑"——PLC 配置字段直接存 **DataStore 索引**，
> 删除"协议号-40000 换算"（V2.12.2 中间方案废弃）；② 修"主界面只显示 1 个窗口"回归（无配置
> 文件首次启动时型号为空串 + 相机列表为空 → 窗口数塌成 1）；③ 存图目录顺序对齐现场确认的
> `{年月日}/{SN}/{相机}/{OKNG}`（{相机} 在 {OKNG} 前）。

### 改动范围
- **PLC 地址零换算（问题②：现场实测 PLC 写协议 40002 → 从站 DataStore[2]，填 2 就是 2）**：
  - **`Models/AppConfig.cs`** `PlcConfig`：`ScanRequestAddress/CamUpRequestAddress/…
    /ProductModelAddress` 默认值全部改为**索引**（1/2/3/4/5/6/7，对应协议 40001~40007）；
    类注释"地址说明"定稿为"配置存 DataStore 索引、PLC 协议号=索引+40000"。
  - **`Services/PlcService.cs`**：删除 **`ProtocolToIndex`**，`ReadLocal/WriteLocal/WriteLocalMulti`
    直接用配置地址（本就是索引），`ReadLocal` 注释更正；侧重结果为"配置即索引、业务层零换算"。
  - 功能测试页默认值保持索引体系：`txtReadAddr=2`（协议 40002 上相机请求）、`txtWriteAddr=5`
    （协议 40005 上相机结果）、`txtWriteVal=8`。
- **窗口塌缩修复（问题①：`Load()` 无配置文件分支直接 `new AppConfig()` 返回，Cameras 空列表 +
  型号空串 → `WindowCountFor`=0 → 兜底 1 窗口）**：
  - **`Models/AppConfig.cs`**：`ProductModel` 默认 **"U171"**（预置型号第一个，非空）。
  - **`Utils/ConfigStore.cs`**：`Load()` 有/无文件统一走新抽的 **`ApplyDefaults`**（空段兜底：
    默认两台相机、默认三型号候选、Display/Image/Security、数组对齐 `EnsureStationMap`、
    `EnsureCameraSubDir`），不再有"无文件就裸返回"的分支。
  - 通用性验证：U171=上18+下4=22 窗、U172=上26=26 窗、Z121=下3=3 窗，切型号均按点位铺窗。
- **存图目录顺序（问题③）**：`ImageConfig.SubDirs` 默认改为 `{年月日}/{SN}/{相机}/{OKNG}`；
  `ConfigStore.EnsureCameraSubDir` 旧配置缺 `{相机}` 时**插到 {OKNG} 之前**（无 {OKNG} 才追加末尾），
  不再一律末尾追加。
- **文档**：`README.md`、`docs/IrisVision.md`（§5.1/§5.2/第六部分存图目录/第八部分版本）、
  `AGENTS.md`（地址约定改为 V2.12.3 定稿 + 默认型号说明）、`CHANGELOG.md`。

### 为什么这么改
- 索引就是汇川 Debug 界面看到的 "D2/D3/D5"：现场/PLC 用协议号（40002），上位机配置存索引（2），
  协议号 = 索引 + 40000，二者只在文档里对照，代码无需任何换算操作，"是什么样就是什么样"。
- 不兼容旧逻辑：项目未上线，删掉 `ProtocolToIndex` 与 <40000 的"兼容"判断，配置语义唯一。
- 窗口数=各相机按型号点位表条目和是唯一来源；默认型号非空 + Load 补默认相机后，
  无配置文件首启即按 U171 铺 22 窗，不再塌成 1 个窗口（此前 `Load()` 无文件分支是回归根因）。

### 优化点
- 地址配置与 PLC 描述一一对应，联调不用心算"减 40000"；
- 首启/热更/换型号窗口数一致，三种型号各显示对应数量窗口，通用；
- 存图目录顺序两处（默认值/自动补层）都对齐现场确认，旧配置自动插到 {OKNG} 前。

## V2.12.1（2026-08-13）显示窗口矩阵统一模型 + 存图按相机分目录

> V2.12.0 引入的自适应与"非自适应手填行列"两套计算并存，行列总会对不上、点位归属容易错；
> 且"自适应下存图点位=全局窗口编号"依赖 windowIndex 间接寻址。本次把显示矩阵统一成一个模型、
> 存图点位统一为相机点位号、按相机目录隔离，四种视图（主窗体/设置页预览/协调器/点位窗体）
> 共用同一套计算，所见即所得。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig` 新增 **`ResolveLayout(cameras, model, autoFit,
  manualRows, manualCols)`** 与 **`WindowCountFor(...)`** 统一计算窗口总数（恒=各相机按型号点位表
  `ProgramsFor(型号)` 条目和，列=min(7,总数)、行=ceil(总数/列)，点数≤7 单行铺满；非自适手填
  行列只当"排列宽度/期望行数"，放不下自动补行）、`AutoFitLayout` 委托给 `ResolveLayout(autoFit:true)`
  保留兼容；`WindowStationMap` 标注退役、按"点位=窗口编号"只做对齐留档；`StationProgramItem.StationNo`
  注释明确=相机点位号；`ImageConfig.SubDirs` 默认加入 **`{相机}`** 层、`FileNameTemplate` 注释加
  `{相机}` 占位符。
- **`Utils/ConfigStore.cs`**：新增 **`EnsureCameraSubDir`**——旧配置 `SubDirs` 缺 `{相机}` 层时
  加载/保存自动补（V2.12.3 起插到 `{OKNG}` 之前，目标顺序 `{年月日}/{SN}/{相机}/{OKNG}`，
  防上下相机同点位重名覆盖，数据丢失级回归）；`EnsureStationMap` 窗口总数
  统一用 `WindowCountFor`。
- **`Services/ImageStore.cs`**：`SaveImageFilePair/SaveImageBytes/RenderTemplate` 增加 **`cameraName`**
  参数与 **`{相机}`** 占位符（渲染成相机名，默认放子目录层）。
- **`Services/ProductionCoordinator.cs`**：删掉 `_display`/`_windowStationMap` 字段与构造参数，
  统一相机表驱动——`TryResolveActiveWindow` 在该相机当前型号点位表中定位窗口（起始窗口+表内位置，
  "前上相机后下相机"分组）、`_windowCount()` 用 `WindowCountFor`；**存图点位统一=相机点位号
  StationNo**、归档传相机名（上下相机同号点位靠 {相机} 目录层隔离，不再用 windowIndex）。
- **`Views/MainForm.cs`**：`BuildWindowGrid` 用 `ResolveLayout` 统一铺排；**型号下拉切换
  （`SwitchModel`）后重建窗口矩阵**（所见即时更新）。
- **`Views/WindowPointForm.cs`**：构造用 `ResolveLayout` 算形状；新增 `ApplyMatrixForModel`
  随"型号"下拉重建矩阵；点位列候选=各相机点位表；**编辑点位/交换位置/恢复默认在两种模式都锁定**
  （按钮禁用+方法内双保险）；`ResolveWindowSource` 按相机表标注"相机名·点位号"；确定时不写回
  WindowStationMap。
- **`Views/SettingsForm.cs`**：`UpdateAutoFitUi` 与 ToolTip 文案统一（点位编辑恒锁定、自适应只影响
  行列置灰）；btnEditPoints 注释更新。
- **`Views/DevTestForm.cs` / `Views/DirTreeEditForm.cs`**：存图调用/参数化示例补相机名。
- **文档**：`README.md`、`docs/IrisVision.md`（第一/第四/第八部分）、`AGENTS.md`、`CHANGELOG.md`。

### 为什么这么改
- 窗口数是"各相机点位之和"，它天然跟着型号走；手填行列本质是"人工重复计算"。统一后无论是否
  勾选自适应，窗口总数/点位归属/存图点位三件事只有一个来源——相机点位表。
- 存图点位改用相机点位号后天然防重名（同一相机自身点位不重复），两台相机靠 `{相机}` 目录层
  隔离，语义直白且不依赖 windowIndex 这张"影子表"。

### 优化点
- 四层（主窗体/设置页预览/协调器/点位窗体）共用 `ResolveLayout`/`WindowCountFor`，不再各写一套；
- 旧配置（无 `{相机}` 层 / 手改行列）加载自动补齐/自动补行，零手动迁移；
- 两种模式下 WM 点位编辑都锁定，从入口杜绝"窗口点位与相机表不一致"的隐形坑。

## V2.12.0（2026-08-13）显示窗口矩阵"自适应"模式：按产品型号+相机点位表自动铺排

> 现场 28 个窗口点位由上下两台相机分工拍摄，窗口总数与型号点位强相关，手填行列容易
> 对不上；且切换型号后点位归属会变，手动矩阵与点位表容易错位。本次新增**自适应模式**：
> 勾选后窗口行列/数量完全由"当前产品型号 + 各相机点位表"自动铺排（前上相机、后下相机），
> 换型号即所见即所得；存图点位改为**全局窗口编号**（自适应下上下相机点位号各自从 1 起会
> 重复，绝不能拿 PLC 点位号当存图点位，否则上下相机同点位重名覆盖——存图按相机天然分开）。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig` 新增 **`AutoFit`**（JSON `autoFit`，默认 `false`）。
  新增静态 **`AutoFitLayout(cameras, productModel)`**（返回 行/列/窗口总数：总数=各相机按型号
  点位表条目和，列=min(7,总数)、行=ceil(总数/列)）、**`AutoFitCameraStarts(...)`**（各相机窗口
  起始序号，前缀和）与 `CameraConfig.ProgramsFor(productModel)`（按型号查点位表、型号没配表
  回退默认表，三处共用）。
- **`Utils/ConfigStore.cs`**：`EnsureStationMap` 自适应下窗口总数按 `AutoFitLayout` 计算。
- **`Services/ProductionCoordinator.cs`**：`TryResolveActiveWindow(camIdx, stationNo, …)` 增加
  自适应分支（在相机表中定位点位位置 → 起始窗口+位置）；`DoCameraShot` 存图点位自适应下用
  **windowIndex**（全局唯一，非自适应用 stationNo 不变）；`_windowCount()` 加自适应分支。
- **`Views/MainForm.cs`**：`BuildWindowGrid` 自适应下按 `AutoFitLayout` 铺排行列与窗口数
  （不再看 Rows/Columns），保存即热更生效。
- **`Views/SettingsForm.cs` / `SettingsForm.Designer.cs`**：显示窗口行新增 **`chkAutoFit 自适应`**
  勾选框（紧跟列框右侧）；勾选后 **行/列输入框自动置灰**并回填自动算出的行列参考值，同时
  弹出气泡 ToolTip 明示"自适应下哪些功能不可用"（行/列手填、窗口/点位里的点位编辑/交换/恢复），
  相关控件的悬停 ToolTip 同步提示；`OnSave` 写入 `AutoFit`。
- **`Views/WindowPointForm.cs`**：构造新增 `autoFit`、`productModel` 参数。自适应下矩阵按
  相机点位表铺排、格子下方显示 **"相机名·点位号"**（如上相机·点位3），**【编辑点位/交换位置/
  恢复默认】锁定置灰**（按钮禁用 + 方法内双保险），仅保留"禁用/启用"与相机程序映射区；
  打开时默认选中当前型号的映射表；确定时不再写回 WindowStationMap（自适应存图走 windowIndex，不依赖它）。
- **文档**：`README.md`、`docs/IrisVision.md`、`AGENTS.md`、`CHANGELOG.md`。

### 为什么这么改
- 窗口数是"两台相机点位之和"——它天然跟着型号走，手填行列本质上是"人工重复计算"，错了
  就导致窗口与点位对不上、切程序错位；自适应让窗口数跟随点位自动铺排。
- 上下相机点位号**各自从 1 编号**（上 1~18、下 1~4），自适应下若拿 PLC 点位号直接存图，
  上下相机会重名覆盖；改用全局窗口编号（前上后下分组）既唯一、又把存图按相机分开。
- 自适应下点位由相机点位表"说了算"，若再允许手改 WindowStationMap 会造成"窗口点位与相机
  表不一致"的隐形坑——所以锁定手动点位编辑并置灰，从入口杜绝误操作。

### 优化点
- 非自适应（默认）行为与旧版完全一致，老配置无回归；
- 自适应信息全程走同一套 `AutoFitLayout`/`AutoFitCameraStarts`/`ProgramsFor`，主窗体/设置页/
  协调器/点位窗体四层看到的行列与点位归属完全一致；
- 切型号（主界面标题栏下拉）后自适应窗口矩阵自动重排，不重启、不手动改 json。

## V2.10.8（2026-08-13）窗口气泡提示显隐可配置（与窗口编号开关同行）

> 承接 V2.10.7（悬停气泡提示）：气泡提示能给新操作员带路，但从画面考虑不是人人
> 都想一直看。本次把气泡提示做成开关，紧挨"显示窗口编号"右边、垂直居中对齐，
> 取消勾选后主界面各窗口不再弹出提示。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig` 新增 **`WindowToolTipVisible`**（JSON
  `windowToolTipVisible`，默认 `true`）。
- **`Controls/CameraDisplayControl.cs`**：提示文案提取为常量
  `DoubleClickTipText`（构造与开关恢复共用，不漂移）；新增 `SetToolTipVisible(bool)`——
  false 时 `SetToolTip(..., null)` 解除气泡、true 时重新挂回（挂到 PictureBox / 编号
  标签这批"真实命中双击"的控件上，与 V2.10.7 一致）。
- **`Views/MainForm.cs`**：`BuildWindowGrid` 创建窗口后调用
  `win.SetToolTipVisible(_config.Display.WindowToolTipVisible)`，构造与热更共用入口，
  保存后即时生效。
- **`Views/SettingsForm.Designer.cs` / `SettingsForm.cs`**：新增 `chkWindowToolTip`
  （"悬停提示"），位于 `chkWindowIndex` 右侧（x=402、y=219，与整行垂直居中对齐）；
  `LoadFromConfig`/`OnSave` 读写，两处 ASCII 布局图与 ToolTip 同步更新。
- **文档**：`README.md`（可配置项-显示）、`docs/IrisVision.md`（第一部分"显示"段 +
  第八部分版本）补充 `windowToolTipVisible`；`CHANGELOG.md` 记录。

### 为什么这么改
- 气泡提示是"给新手的功能介绍"，熟练后它就是干扰；设开关后现场可按喜好取舍，
  不必改 json 或改代码。

### 优化点
- 默认 `true` 等价 V2.10.7 行为，老配置不回归；
- 开关占"窗口点位"行剩余右侧空间，设置页不加高度、不重排布局。

## V2.10.7（2026-08-13）主界面显示窗口悬停提示"双击放大/还原"

> 现场新操作员不知道显示窗口可以双击放大/还原全屏查看，以前只能口口相传。
> 本次给每个显示窗口加**悬停气泡提示**：鼠标放到任意窗口内停留片刻，气泡提示
> "双击放大（全屏查看）；再双击还原"，操作员一看就明白。

### 改动范围
- **`Controls/CameraDisplayControl.cs`**：新增 ToolTip 气泡，`SetToolTip` 挂到
  **真实命中双击的同一批子控件**（`_pictureBox` 占满整窗、`_windowIndexLabel` 覆盖
  左上角）上，与 `MouseDoubleClick` 订阅同批——悬停到任意位置都必有提示，不依赖
  父控件冒泡；`Dispose` 时释放气泡组件。提示文案："双击放大（全屏查看）；再双击还原"。
- **文档**：`docs/IrisVision.md`（第一部分双击说明）+ `CHANGELOG.md` 记录。

### 为什么这么改
- 悬停提示应跟随"真正能触发双击的控件"：双击逻辑只挂在 `PictureBox`/编号标签上，
  气泡也挂同批，保证"鼠标在哪能触发双击、在哪就有提示"完全一致，不误导现场。

### 优化点
- 纯 UI 提示、零配置、零布局改动，不占用设置页，不影响现有双击/全屏流程。

## V2.10.6（2026-08-13）主界面窗口左上角窗口编号显隐可配置

> 现场反馈：每格窗口左上角悬浮的窗口编号（辅助定位第几路）在画面较满时略显碍眼，
> 之前没有开关、只能改代码。本次在"系统设置 → 窗口点位"行的 `btnEditPoints` 右侧
> 新增 **"显示窗口编号"** 复选框（垂直居中与按钮对齐），默认勾选（与历史画面完全一致），
> 取消勾选保存后主界面每格的窗口编号立即隐藏，画面更干净。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig` 新增 **`WindowIndexVisible`**（JSON
  `windowIndexVisible`，默认 `true`），字段注释写明默认显示、取消勾选隐藏。
- **`Controls/CameraDisplayControl.cs`**：新增 `SetWindowIndexVisible(bool)`——单独控制
  左上角 `_windowIndexLabel` 显隐，与既有 `SetWindowIndex`（设编号内容）解耦；编号始终
  由主窗体设置，本方法只决定"显不显示"。
- **`Views/MainForm.cs`**：`BuildWindowGrid` 创建窗口后调用
  `win.SetWindowIndexVisible(_config.Display.WindowIndexVisible)`——构造与热更共用此入口，
  改配置保存后即时生效，无需重启。
- **`Views/SettingsForm.Designer.cs` / `SettingsForm.cs`**：新增 `chkWindowIndex`
  （"显示窗口编号"），置于"窗口/点位配置..."按钮右侧（x=290、y=219，与按钮垂直居中对齐）；
  `LoadFromConfig` 读入、`OnSave` 回写；两处 ASCII 布局图与 ToolTip 同步更新。
- **文档**：`README.md`（可配置项-显示）、`docs/IrisVision.md`（第一部分"显示"段 +
  第八部分版本）补充 `windowIndexVisible` 字段名/默认值/用途；`CHANGELOG.md` 记录。

### 为什么这么改
- 窗口编号是"辅助现场定位第几路"的参考信息，不是业务数据，显隐不该写死；
  做成配置项后，现场演示/截图/画面拥挤时可临时关掉，不用改 json 或改代码。
- 接口沿用 V2.10.3 窗口徽标的"配置 → 构建窗口时应用"模式，风格一致、热更即时生效。

### 优化点
- 默认 `true` 等价旧行为：老配置 json 里没有该字段时按默认显示，行为不回归；
- 复选框占用"窗口点位"行的空闲右侧空间，设置页不增高度、不出滚动条，布局无需重排。

## V2.10.5（2026-08-13）相机 / PLC 主站静默断连检测（KeepAlive 补齐 + 工具复用）

> 承接 V2.10.4（扫码枪 keepalive）：审查相机与 PLC 的连接逻辑发现同源缺口——
> 相机的 2s 心跳 `CheckConnection` 只能测"对端主动关连接/FIN"，**拔网线/相机断电这类
> 静默断连靠 Poll 测不出**（空闲不拍照时 UI 灯保持绿，下次触发遇读写异常才暴露）；
> PLC 从站轮询的 `Masters` 列表由 NModbus 内部维护，**从站不设 keepalive、读循环阻塞
> 等请求**，汇川主站拔网线/断电后死会话不会自动清理，三态灯恒绿，与扫码枪同根问题。
> 本次统一抽出 `TcpKeepAlive.Configure`，给相机连接与 PLC 每个主站会话也补上，
> 与扫码枪共用同一套 5s 探活参数。

### 改动范围
- **`Utils/TcpKeepAlive.cs`（新文件）**：静态工具 `TcpKeepAlive.Configure(TcpClient)`，
  空闲 5s 启动探测、间隔 5s；IOControl 失败静默降级系统默认。原文注释解释"为什么需
  要 keepalive / 为什么不会误判空闲无数据 / 失败处理"。
- **`Services/KeyenceIV4Camera.cs`**：`EnsureConnected` 连接成功后调用
  `TcpKeepAlive.Configure(_tcp)`——空闲期拔网线也能在 ~数十秒内被心跳
  `CheckConnection` 探到并走 `MarkDisconnected` → 3s 自动重连。
- **`Services/PlcService.cs`**：`MasterPollTick` 遍历 `nw.Masters` 给每个已连入的
  主站会话 `TcpKeepAlive.Configure`（幂等）——主站静默掉线后 TCP 栈判死、NModbus
  自动踢掉死会话，下一轮轮询 Masters Count 归零 → 三态灯转红，主站恢复再转绿。
- **`Services/ScannerTcpService.cs`**：V2.10.4 的私有 `ConfigureKeepAlive` 实现
  收敛为调用 `TcpKeepAlive`，行为不变、去掉重复代码。
- **`IrisVision.csproj`**：新增 `Utils\TcpKeepAlive.cs` 编译项。

### 为什么这么改
- 三处 TCP 设备（扫码枪/相机/PLC 主站会话）是同一类"静默断连检测不到"的坑，一条
  keepalive 路径解决三处，工具类集中维护参数与说明，避免三份重复实现漂移不一致。
- PLC 侧不改 NModbus 库本身（第三方 dll 不动），在业务轮询里对会话设置 socket 选项，
  零侵入、纯增量。

### 优化点
- KeepAlive 只探活、不干扰业务数据流：相机/扫码枪长时间不动作、PLC 主站没有请求时
  都不会误判断连；判死约数十秒，比系统默认 2 小时实时得多，又不因局域网抖动误重连。
- UI（`RefreshScannerStatus` / 相机灯 / PLC 三态灯）依赖既有 `IsConnected` 与
  `ConnectionChanged` 事件，无需任何改动即自动获得"断连转红 / 重连转绿"。

## V2.10.4（2026-08-13）扫码枪静默断连检测（TCP KeepAlive 探活）

> 现场风险点：扫码枪走"拔网线/扫码枪断电/交换机断电"这类**静默断连**（网络层不发
> FIN/RST）时，`ScannerTcpService` 的读循环无限阻塞在 `NetworkStream.Read`（设读超时会
> 周期性误判断线，故当初没设），导致断连永远不被察觉——状态灯一直停在"已连接"绿、
> 也不触发自动重连（要等 Windows 默认 2 小时 keepalive 才暴露）。本次给 TCP 连接启用
> **系统级 KeepAlive 短探活**，由 TCP 栈周期探测对端，判死约数十秒，随后阻塞读抛出异常，
> 自然走既有 `MarkDown → 状态变红 → 3s 自动重连 → 重发 LON → 状态回绿`链路。

### 改动范围
- **`Services/ScannerTcpService.cs`**：新增私有静态方法 `ConfigureKeepAlive(TcpClient)`，
  在 `TryConnect` 连接成功后调用——`SetSocketOption(Socket, KeepAlive, true)` +
  `IOControl(IOControlCode.KeepAliveValues, …)` 设置"空闲 5s 开始探测、探测间隔 5s"；
  IOControl 失败时静默降级系统默认（不影响功能）。类头注释与调用处同步说明。

### 为什么这么改
- 断连检测的合理机制就是 KeepAlive：探测只发生在 TCP 栈层面，**不干扰业务数据流**，
  现场长时间不扫码也不会误判；而"无数据即认为断线"等方案会把空闲误判成断连。
- 改动集中在连接建立处一个方法，不触碰读循环/重连线程模型，风险最小。

### 优化点
- 判死活条件沿用系统默认重试次数（约数十秒），比系统默认 2 小时实时得多，又不会因
  局域网轻微抖动误重连。
- UI（`RefreshScannerStatus`/DevTestForm）依赖 `IsOpen` 与 `ConnectionChanged` 事件，
  无需任何改动即自动获得"断连转红/重连回绿"的效果。
- 串口扫码枪（无连接概念、硬件本质无法探活）保持既有行为，属已知设计局限。

## V2.10.3（2026-08-13）主界面窗口右下角 OK/NG 徽标改为可配置显隐

> OK/NG 徽标控件（OkNgBadge）自 V1.9.5 因"现场嫌占画面"从窗口画面上移除了（控件未删、
> 状态仍记录），本次把它"复活"为**可配置开关**：默认仍不显示，现场想要实时看每格 OK/NG
> 就在系统设置里勾选"窗口徽标"。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig` 新增 **`WindowOkNgVisible`**（JSON
  `windowOkNgVisible`，默认 false），控制主界面各显示窗口右下角 OK/NG 徽标显隐。
- **`Controls/OkNgBadge.cs`**：新增 `OkColor`/`NgColor` 可配置色属性（默认仍 绿/红），
  `OnPaint` 改用配置色；与现场"OK=绿、NG=红、矩形框+文字同色"习惯一致且支持配色。
- **`Controls/CameraDisplayControl.cs`**：重新挂上 OK/NG 徽标（右下角、Anchor=Bottom|Right、
  默认隐藏、Resize 时保持浮在图片之上）；`SetOkNgStatus` 同步徽标颜色；
  新增 `SetOkNgVisible(bool)` / `SetOkNgColors(Color,Color)`。
- **`Views/MainForm.cs`**：`BuildWindowGrid` 创建每个窗口时按配置设置徽标显隐与颜色
  （构造与热更都走此方法，保存即生效）。
- **`Views/SettingsForm*.cs`**：OK/NG 显示行新增 **`chkWindowOkNg`（"窗口徽标"）**，
  与"标题栏高亮"同一行、右侧、垂直居中对齐；`LoadFromConfig`/`OnSave` 读写新配置；
  ASCII 布局图与 ToolTip 同步。
- **文档**：`README.md`（可配置项）、`docs/IrisVision.md`（第一部分"显示"段）补充
  `WindowOkNgVisible` 字段名/默认值/用途；`CHANGELOG.md` 记录。

### 为什么这么改
- 徽标功能本身是好的（现场要随时看到每格结果），只是"一直显示"让画面冗余才被去掉；
  做成开关后两头兼顾：默认画面干净，需要时一键开启。

### 优化点
- 沿用既有 OkNgBadge 自绘实现，不新增控件；颜色跟随 `okColorName/ngColorName` 配置，不写死。

## V2.10.2（2026-08-13）WindowPointForm 细修：禁用跟点位 / 下拉候选刷新 / 空表提示 / 标签居中

> 对"窗口/点位与相机程序配置"对话框做一轮细修，全部是累积发现的小问题：
> 交换位置原只交换点位、禁用状态留在原格子（与现场"禁用的是点位"语义不符）；
> 矩阵"编辑点位"输入候选外的点位后，程序映射区点位列永远选不到它（配不上程序）；
> 某型号映射表删空后静默不生效且无提示；右侧说明标签与同排控件不对齐。

### 改动范围
- **`Views/WindowPointForm.cs`**：
  - `SwapCells`：交换点位的同时**交换禁用状态**（禁用随点位走，V2.10.1 语义）；
  - 新增 `RefillStationColumn()`：点位列候选 = 窗口点位 ∪ 各相机已配点位。构造调用一次，
    且 **"编辑点位"成功后也调用**，保证候选外的新点位能选到并配程序；
  - `OnOk`：型号映射表被删空时**保留该型号原有映射不写空表**（防误删），并**弹窗提示**
    哪些"相机+型号"表被清空、解释不生效的后果与手动清空办法；
  - 类头注释、`SwapCells` 注释同步"禁用跟点位"说明。
- **`Views/WindowPointForm.Designer.cs`**：`lblProgHint` 固定高度 + `TextAlign=MiddleLeft`，
  与同行 cmbCamera/cmbModel 垂直居中对齐，说明文字不再贴顶。
- **`Models/AppConfig.cs`**：`WindowStationMap` 注释补 V2.10.1"交换时禁用状态跟点位一起交换"。
- **`docs/IrisVision.md`**：第一部分"显示"段补充窗口禁用/交换/空表提示的 V2.10.1 行为。

### 为什么这么改
- "禁用/启用"现场实际指的是**这个点位别检测**，交换窗口点位后自然希望禁用跟着点位走；
- 下拉候选只在构造时构建是当初的遗漏：点位可运行时编辑，候选必须动态刷新；
- 空表保留原表是安全兜底，但"删了没生效"必须明示，否则现场误以为已清理。

### 优化点
- 三个"说了不改/改了没说/选了没有"的交互死角一次补齐，行为与界面都有提示。

## V2.10.1（2026-08-13）设置窗体"产品型号"下拉与主窗体标题栏型号同步

> 进入系统设置时发现其"产品型号"下拉默认空白，而主窗体标题栏明明显示着型号（如 U171）。
> 根因：主窗体标题栏型号下拉在配置 `ProductModel` 为空时会默认选中第一个候选，但 `_config.ProductModel`
> 仍是空串；设置窗体力求"所见即所得"，直接读配置就显示空白，与标题栏所述不一致。

### 改动范围
- **`Views/SettingsForm.cs`**：构造函数新增可选参数 `titleBarModel`（主窗体标题栏当前选中型号）；
  `LoadFromConfig` 里型号下拉默认值优先级改为 **主窗体选中值 > 配置 `ProductModel` > 首个候选**，
  前两者皆空时兜底第一个候选，保证打开设置页型号始终有值、与标题栏同步。
- **`Views/MainForm.cs`**：`OpenSettings` 打开设置窗体时传入 `cmbModel.SelectedItem?.ToString()`。

### 为什么这么改
- 设置窗体与标题栏才是同一"当前型号"的唯一真源；配置对象只是持久化载体，可能在 UI 首次
  默认选中后仍为空，不能作为默认显示的唯一依据。

### 优化点
- 进入设置窗体型号不再空白；保存不改变任何既有行为（保存仍以 cmbModel 显示值写回配置）。
- **`Views/WindowPointForm.Designer.cs`**：相机程序映射表 `colProgram`（"相机程序号（选择）"）列宽
  加宽到 150、`colStation`（"点位（选择）"）到 100，列标题单行显示不再换行。

## V2.10（2026-08-13）docs 文档合并：四份合一，独立保留通讯封装范式

> docs 下原有多份文档（`使用说明.md` 操作手册 / `通讯接入.md` 通讯对接 /
> `上位机PLC通信接口定义文档.md` 对外协议 / `现场设备IP清单.md` IP 速查），内容高度重叠
> （寄存器表重复出现 3 次、相机/扫码枪 IP 提了 N 遍），维护一处要改多份、容易失同步。
> 本次合并为**一份 `docs/IrisVision.md`**，统一结构、读者指引分章。

### 改动范围
- **`docs/IrisVision.md`（新增，合并版）**：八个部分——
  ① 用户使用说明（操作员手册）② 系统总览与设备清单 ③ 扫码枪对接 ④ 相机对接
  ⑤ PLC 通讯对接与对外协议定义（5.5 保留原"对外交付 PLC"完整协议）⑥ 计数与结果流转
  ⑦ IP 与参数速查 ⑧ 版本演进。合并过程去除跨文档重复（如寄存器表只保留一份完整版）。
- **删除** `docs/使用说明.md`、`docs/通讯接入.md`、`docs/上位机PLC通信接口定义文档.md`、
  `docs/现场设备IP清单.md`（内容全部并入 IrisVision.md）。
- **`docs/上位机通讯封装范式.md`**：**独立保留不合并**——它是跨项目可复用的通讯架构技能
  （连接/心跳/重连/UI 解耦范式，带 frontmatter 被 opencode 当 skill 读取），不属于本项目
  操作/协议文档，并入反而污染通用资产。
- **引用同步**：代码注释（`AppConfig.cs`/`PlcService.cs`/`ProductionCoordinator.cs`/
  `KeyenceIV4Camera.cs` 共 8 处）、`README.md`、`AGENTS.md`（关键文件导航 + 文档同步铁律）、
  `.opencode/skills/winforms-ui-debug/SKILL.md` 全部改为指向 `docs/IrisVision.md` 对应章节。

### 为什么这么改
- 多份文档读者重叠、信息重复，易失同步；合并成一份带目录锚点的综合文档，按读者分章，
  找信息只开一个文件。
- 封装范式属于"换项目做同类通讯"的通用资产，与项目文档性质不同，故独立保留。

### 优化点
- 五份 1129 行 → 一份 594 行 + 独立范式 317 行，冗余信息清除，维护面收敛；
- docs 目录只剩 2 个文档，引用关系明确。

## V2.9（2026-08-13）彻底删除"产品配方"概念（本地配方逻辑全线清理）

> 上位机历史上曾维护"产品配方"（`RecipeConfig` / `RecipeManager` / 标题栏配方下拉 `cmbRecipe` /
> `AppConfig.CurrentRecipe` 等），但现场 PLC 侧只按**产品型号**切换相机程序，配方与型号功能
> 重叠且配方从未真正参与 PLC 下发（V2.7 起 PLC 只读型号 40007~40011）。本次把本地配方逻辑
> **全部删除**，产品切换只留"产品型号"一条主线，消除两套概念并存造成的困惑。

### 改动范围
- **`Models/RecipeConfig.cs`、`Services/RecipeManager.cs`**：整个文件删除（csproj 中对应的
  `Compile Include` 一并移除）。
- **`Models/AppConfig.cs`**：删除顶层 `CurrentRecipe` / `CurrentRecipeIndex` 与配方相关注释；
  `ProductModelPrefix` 注释去掉"可含当前配方名"。
- **`Services/PlcService.cs`**：类头注释的旧协议历史段改为"配方概念已删除（V2.9，配方由 PLC
  侧按产品型号切换，上位机只传型号）"。
- **`IrisVision.csproj`**：删除配方文件引用，MainForm Designer 分部文件注释去掉"配方下拉框"。

### 为什么这么改
- 配方与型号概念重复，且配方不存在 PLC 下发路径，属于历史遗留的冗余功能；
- 保留会让维护者困惑"到底配型号还是配配方"，删除后切换产品的唯一入口就是标题栏型号下拉。

### 优化点
- 配置模型/服务/界面/文档四处配方痕迹一并清除，`appconfig.json` 不再有配方相关字段；
- 删除后构建通过 + 冒烟测试存活（V2.9 验证）。

## V2.8（2026-08-13）点位→相机程序号映射按【产品型号】分表 + 预置现场三型号（U171/U172/Z121）

> 现场相机程序库随产品型号变化：同一台相机在不同型号下用的程序号与点位归属都不同（例：上相机
> 型号 U171 用 P000~P012、型号 U172 用 P013~P028，点位分工也不同），原来"每相机一张表"
> （`stationPrograms`）没法表达"切型号→换一套映射"。本次升级为**按型号分表**：每台相机在
> `modelStationPrograms` 里按型号各建一张表，运行时按当前产品型号查对应型号的表切程序，型号没配表
> 就回退默认表；同时把现场预置的三个型号及其映射写进默认配置，切型号即可切换整套相机程序。

### 改动范围
- **`Models/AppConfig.cs`**：
  - 顶层新增 **`ProductModels`**（`List<string>`，产品型号候选列表，JSON `productModels`），
    默认预置 `["U171","U172","Z121"]`（`DefaultProductModels()`），ConfigStore 加载时兜底；
  - 顶层 `ProductModel` 注释补 V2.8 说明：型号同时决定查哪张程序映射表；
  - `CameraConfig` 新增 **`ModelStationPrograms`**（`List<ModelStationPrograms>`，JSON
    `modelStationPrograms`），每型号一张"点位→程序号"表；旧 `StationPrograms` 保留为
    "默认/不区分型号"表（旧配置兼容 + 型号没配表时兜底）；
  - 新类 **`ModelStationPrograms`**：`{ modelName, programs }`；
  - `DefaultCameras()` 预置现场定稿映射：上相机 U171（P000~P012）/U172（P013~P028）、
    下相机 U171（P000~P003）/Z121（P005~P007）。
- **`Utils/ConfigStore.cs`**：加载时 `ProductModels` 为 null/空 → 兜底默认三型号。
- **`Services/ProductionCoordinator.cs`**：`ResolveProgramForStation` 按当前 `_productModel`
  优先查 `ModelStationPrograms` 同名型号表（大小写不敏感），命中按该表切程序；型号没配表或表里没
  该点位 → 回退 `StationPrograms` 默认表；仍无 → 不切换（保持相机当前程序）。型号切换经设置保存
  热更自动生效（coordinator 重建）。
- **`Views/WindowPointForm.cs` + Designer（V2.8）**："相机程序映射"区新增**型号下拉**
  （`cmbModel`："默认（不区分型号）" + 全局型号候选）；编辑副本 `_programEdits` 升级为
  `[相机]→[型号]` 二维字典；确定时默认槽位写 `StationPrograms`、型号槽位按型号名合并写
  `ModelStationPrograms`（未编辑过的型号表原样保留不丢）。布局图同步更新。
- **`Views/SettingsForm.cs` + Designer（V2.8）**："产品型号"由文本框 `txtModel` 改为**可编辑下拉**
  `cmbModel`（候选=`ProductModels`，可手输新型号，保存时自动加入候选列表）；打开"窗口/点位配置"
  时把 `ProductModels` 传给 WindowPointForm 供型号下拉使用。设置窗体型号候选与主界面一致，均为
  "预置三型号 ∪ 配置已有型号"去重合并，**appconfig 缺 `productModels` 字段/为空时也能直接选到
  U171/U172/Z121**。
- **`Views/MainForm.cs` + Designer（V2.8）**：标题栏新增**产品型号下拉 `cmbModel`**（紧跟
  "产品型号:"标签之后）。候选恒预置三型号
  （`DefaultProductModels` ∪ `_config.ProductModels` 去重，配置缺字段也能直接选）；操作员在标题栏
  下拉即切换当前生产型号（`SwitchModel`）：更新 `_config.ProductModel` + 写盘持久化 + **只重建
  协调器**（PLC/相机/扫码枪连接全部复用，设备不断连；新型号随下次扫码写入 PLC 40007~40011 且
  相机按新型号查 `modelStationPrograms` 切程序），比设置保存的全量重建轻量。
  热更（设置保存）后 `InitModelCombo` 重新填充候选并同步选中项；事件只挂一次不叠加。

### 为什么这么改
- 现场按"产品型号"切换相机程序映射是硬需求（三型号各自一套映射），旧"每相机一张表"无法表达，
  且手工改 json 极易配错；预置默认表后开箱即用、界面下拉可视化修改。
- 型号选"默认"仍可用旧 `stationPrograms`，老配置零迁移；型号没配表的相机/型号不切换程序，
  不会误切错程序。
- 换型号是操作员生产日常操作：主界面标题栏直接下拉切换（预置三型号、不依赖配置文件），
  即时生效并写盘，无需每次进系统设置。

### 验证
- Debug 构建通过（无 error/警告）；冒烟启动存活。空安全自检：`ModelStationPrograms`/
  `StationPrograms`/`ProductModels` 判空全部保留，配置手改成 null 不崩。
- 功能 harness 验证：无配置文件时标题栏/设置窗体型号下拉恒预置 `U171/U172/Z121`；
  `SwitchModel("Z121")` 后协调器 `_productModel` 变为 Z121（重建生效）；下拉事件只挂一次。

## V2.7（2026-08-13）PLC 握手协议升级为 40001~40011"请求-结果-复位"三拍式 + 设置/功能测试界面同步

> 现场 PLC 程序定稿了新寄存器表：把原来占位的 D99~D112（扫码到位/相机到位/开始/完成/配方/计数）
> **整体换成 40001~40011 的"请求-结果-复位"三拍握手**（完整协议见
> `docs/上位机PLC通信接口定义文档.md`）。上位机角色不变（从站监听 502，PLC 做主站），只换寄存器
> 语义与驱动方式：**不再有"到位/开始/完成"这种单向信号，而是 PLC 写请求(≠0)→上位机处理完写
> 结果(≠0)→PLC 读走后复位请求(=0)→上位机看请求清零再复位结果(=0)→进入下一拍**。同时补上
> 上次协议改动遗留的两处界面同步缺口：设置窗体没有产品型号输入框（`ProductModel` 注释写了
> "设置窗体可改"但界面一直没有）、功能测试窗体 PLC 区还是旧协议按钮（导致**编译不过**）。

### 改动范围
- **`Models/AppConfig.cs`**：`PlcConfig` 增加 V2.7 寄存器地址映射（`ScanRequest 40001` /
  `CamUpRequest 40002` / `CamDownRequest 40003` / `ScanResult 40004` / `CamUpResult 40005` /
  `CamDownResult 40006` / `ProductModelAddress 40007` / `ProductModelLen 5`）与顶层 `ProductModel`
  （固定产品型号，每次扫码写入 PLC）；移除旧的 D99/D100~D113 占位字段。
- **`Services/PlcService.cs`**：新增 `ReadScanRequest`/`ReadCamUpRequest`/`ReadCamDownRequest`
  （读 PLC 请求）、`WriteScanResult`/`WriteCamUpResult`/`WriteCamDownResult`（写结果，0/1/2，3=点位
  禁用跳过）、`WriteProductModel`（型号字符串写 40007~40011，每寄存器 2 字符 ASCII、不足补 `0x00`、
  超 10 字符自动截断）；删除旧 `ReadMoveDone`/`ClearMoveDone`/`SetStartSignal`/`SetDone`/`WriteRecipe`
  /`ReportCounts` 等 D 地址方法。
- **`Services/ProductionCoordinator.cs`**：状态机按 V2.7 请求驱动打通通道①（扫码请求→触发扫码枪
  等 SN→写型号+扫码结果→等 PLC 复位请求→复位结果）与通道②③（相机请求→解析点位→触发拍照→
  写相机结果→等复位→复位结果）；点位禁用/无相机时直接写结果 3（跳过）。
- **`Views/SettingsForm.cs` + Designer（本次补）**：PLC 区新增"产品型号"输入框（`txtModel`，
  最多 10 字符），`LoadFromConfig`/`OnSave` 与 `AppConfig.ProductModel` 双向读写，保存后每次扫码
  上位机自动把型号写入 PLC 40007~40011。
- **`Views/DevTestForm.cs` + Designer（本次补）**：PLC 测试区从旧协议按钮（读到位/清到位/触发
  ON/OFF/完成 0/1/2/下发配方）整体换成 V2.7 语义按钮：`读扫码请求`（40001）/`读相机请求`
  （40002+40003）/`写产品型号`（`txtModel` → 40007~40011）/`扫码结果 0/1/2`（40004）/`上相机OK=1`
  /`下相机OK=1`/`相机复位=0`（40005/40006），修复此前调用已删除旧方法导致的编译错误。

### 为什么这么改
- PLC 侧定稿三拍握手后，旧单向信号（到位/开始/完成）语义与地址全部作废，上位机必须跟着换，
  否则现场 PLC 程序一上线就握手失败。型号不再从 SN 解析，改由设置界面固定配置、每次扫码写一次，
  符合"一条产线一个型号固定不变"的现场习惯。
- 界面与通讯必须同步：设置页型号框是 `ProductModel` 配置的入口（此前只写进注释没实现）；
  功能测试页是现场联调的第一工具，不修好连编译都过不去。

### 验证
- Debug 构建通过（含 DevTestForm 编译修复）；字段/控件的空安全保持（`txtModel.Text = _cfg.ProductModel ?? ""`）。
- ⚠️ 未提交项：本仓库当前工作区包含本协议的代码+文档改动，**未 commit/push**，现场部署前需合并。

> 现场反馈：测试界面点"触发+判定T2（取图存图）"后图像显示失败。排查确认与 programNo/切程序
> **无关**（该按钮本就直接 T2、用相机当前程序拍照，从不切程序）。两个真实问题：
> ① **取图时序**：T2 触发成功只代表"相机已拍照"，图推到 FTP 取图目录还有网络/存储延迟，旧逻辑
> 立即扫目录 → 要么取到旧图、要么目录空（"FTP 取图目录里没有 jpeg"）。主流程靠 FileSystemWatcher
> 事件等图到达，测试窗体没有事件机制。② **预览静默失败**：`ShowTestImage` 里 `LoadImageSafe`
> 返回 null 时给 `picTestShot.Image=null`，图像区留白但路径标签仍显示绿色"最近存图"，无任何提示。

### 改动范围
- **`Views/DevTestForm.cs`**：
  - `BtnTriggerRead_Click`：T2 触发成功后**轮询等待**该相机 FTP 取图目录最多 5 秒
    （`FtpWaitAfterTriggerMs`），认"修改时间不早于触发时刻（-1s 容差）"的 jpeg 为本次新图
    （`IsNewerThanTrigger`）；超时后目录有旧图残留则取最新对兜底，无图才报"相机已触发但未推图"。
  - `ShowTestImage`：改为返回 bool，加载失败返回 false，调用方把路径标签改红色并追加日志
    （"存图成功但预览加载失败（文件可能被占用）"），不再静默留白。

### 为什么这么改
- 触发后立即取图是"凭运气"：相机推图延迟现场实测可达数百 ms~数秒，立即扫目录大概率取不到本张。
  轮询等待让"触发→推图→取图→归档→闪图"的链路与主流程"事件等图"语义对齐，联调结果稳定。
- 预览加载失败必须可见：存了图但显示不了会让现场误判"取图存图失败/没拍到"，红字提示可定向排查。

### 验证
- Debug 构建通过；冒烟启动进程存活。取图等待在后台线程轮询（Sleep 不阻塞 UI、不占 UI 线程），
  **注意**：相机 IP 关机时 T2 触发会先报"相机连接失败"，属预期（现场需先开机相机再测）。

## V1.12.26（2026-08-13）点位→相机程序号映射增强：支持任意台相机 + 下拉选择

> 现场反馈/澄清：V1.12.25 的"点位→相机程序号"映射表要**每台相机都有自己的表**，新增相机也要能配；
> 且配置时希望**用下拉选择点位和程序**，而不是手输数字。同时澄清了候选语义：**点位数量=窗口数量**
> （点位默认=窗口编号，滚换/个别调整后集合仍与窗口一致）；**相机程序的数量与编号是相机程序库定的、
> 与窗口数无关**，要在全集里动态选。本次补齐：
> ① 修复"配好映射→在设置页点保存→映射全丢"的隐患（保存时不再 `new` 重建相机对象）；
> ② 新增/未保存的相机也能立刻配它自己的映射表（表格行 Tag 绑定原配置对象）；
> ③ 映射表点位、程序号两列改成**下拉选择**（点位列=窗口点位、程序号列="不切换"+0~127）。

### 改动范围
- **`Views/SettingsForm.cs`**：
  - `LoadCameraRows`：每行把来源 `CameraConfig` 挂到 `Tag` 上（新增行 Tag=null）。
  - 新增 `CollectCamerasFromGrid()`：从表格行收集相机（复用行 Tag 对象→保留 `StationPrograms`，
    新增行新建对象并**回绑 Tag**），`OnSave` 与打开映射页**共用**同一批相机对象，映射不丢。
  - 打开 WindowPointForm 时改传 `CollectCamerasFromGrid()`（含未保存新增行），新相机立即能配表。
- **`Views/WindowPointForm.cs` + Designer**：`colStation`/`colProgram` 由文本列改为 **下拉列**
  （`DataGridViewComboBoxColumn`）。**点位候选以窗口映射点位为准**（数量=窗口数，仅兜底追加
  "已配但窗口里没有"的存量点）；**程序号候选＝"不切换"+0~127**（0 合法，程序数和编号跟相机
  程序库走、与窗口数无关，现场动态选）；`FlushProgramGrid` 读回："不切换"/空/非法→-1（不切换），
  int→原值；`ReloadProgramGrid`：程序号 -1 显示"不切换"。

### 为什么这么改
- 映射表必须**跟相机走**：新增相机是一台新相机、它自己的程序库是空的，理所当然要有自己的空映射表。
- 保存丢映射是 V1.12.25 的隐性缺陷：`OnSave` 用 `new CameraConfig{...}` 重建对象，配好的
  `StationPrograms` 全丢——现场第一反应"配了没用"。Tag 复用对象后修掉。
- 下拉选择避免手输错号（点位敲错、程序号敲成 10 却想发 P10 这种歧义），选项天然限制在合法范围。

### 验证
- Debug 构建通过；冒烟启动进程存活。
- harness 验证（22/22 通过）：保存往返保留每台相机映射（引用同一）；新增行 Tag 绑定、有自己的空表、
  配好映射后再次保存仍在；下拉候选覆盖全部点位/0~127/"不切换"；Reload -1 显示"不切换"、
  Flush 读回"不切换"→-1、int→原值、空点位行跳过、程序未选→-1。

## V1.12.25（2026-08-13）点位→相机程序号映射（设置页同页混排）；功能测试 T2 取图存图后删除 FTP 源图

> 现场"28 个窗口点位对应两台相机"：上相机拍一部分点位、下相机拍另一部分，**不是**每台相机都拍全部
> 点位；而每台相机的程序库各自独立（上相机的 P000 是上相机自己的程序），所以点位→程序号映射必须
> **按相机分表**。本次把固定 `CameraConfig.ProgramNo` 升级为 `StationPrograms`（点位→程序号映射表），
> 并把设置入口与"窗口↔存图点位"矩阵放进**同一个对话框同页编辑**（`WindowPointForm`）：
> 每台相机在表里配了哪些点位 == 这台相机负责拍哪些点位，触发时按本轮点位查表切程序，**未命中不切换**
> （避开不归本相机拍的点位）。同时功能测试页 T2 取图存图成功后，**同步删除对应 FTP 源图**，与主流程
> "中转暂存区处理即删"保持行为一致，避免测试把相机目录越堆越多。

### 改动范围
- **`Models/AppConfig.cs`**：新增 `StationProgramItem`（点位→程序号单条，`StationNo`/`ProgramNo`），
  `CameraConfig.StationPrograms`（每台相机一张映射表，JSON：`stationPrograms:[{stationNo,programNo},…]`）；
  `ProgramNo` 注释改为"V1.12.25 起废弃，由 StationPrograms 接管，仅保留旧配置兼容"。
- **`Services/ProductionCoordinator.cs`**：`TriggerOneCamera` 触发前改查映射表——按"本轮本相机要填的窗口"
  （`_nextWindowIndex + idx`，与 FinishAll 窗口环形分配一致）解析点位号 → `ResolveProgramForStation` 查
  本相机表 → 命中先 `PW` 切程序再触发、**未命中不切**（不再读固定 `ProgramNo`）；
  新增 `ResolveProgramForStation`（表空/为空点位返回 -1；校验 `ProgramNo >= 0` 故 0 是合法程序号）。
- **`Views/WindowPointForm.cs` + Designer**：窗体调大（640×664），下部同页混排新增"相机程序映射"区：
  相机下拉 `cmbCamera` + 点位/程序号可编辑表格 `dgvPrograms` + 新增映射/删除选中行按钮；
  编辑逻辑：切相机先 `FlushProgramGrid` 再 `ReloadProgramGrid`，点位留空=不拍、程序号留空/非法=-1（不切）；
  确定时窗口映射写到 `WindowStationMap`、各相机映射写到各自 `CameraConfig.StationPrograms`。
- **`Views/SettingsForm.cs`**：打开 WindowPointForm 时传入 `_cfg.Cameras`（同引用，点确定写回、点保存落盘）；
  相机表**移除废弃的"程序号"列**（`ProgramNo` 不再读/写，避免现场在旧入口填了却不生效——点位程序号
  必须去"窗口/点位配置…"下区配）。
- **`Views/DevTestForm.cs`**：T2 取图存图（V1.12.24）成功归档后再调 `ImageStore.DeleteSourceFile` 删除
  该相机的 jpeg+iv4p FTP 源图（后台线程执行、方法内吞异常，失败不影响测试结果）。

### 为什么这么改
- 旧固定 ProgramNo 是"一刀切"：一台相机只认一个程序，无法表达"同一台相机在不同点位用不同程序"，
  更无法表达"某点位不归本相机拍"；映射表按相机分组后两个问题一起解决。
- 映射与窗口点位同页编辑：一次到位信号、拍哪个点、切哪个相机程序是强关联配置，放同一个对话框
  一起改最直观，也避免设置页入口越堆越多。
- 测试页删图：功能测试会频繁重复拍照，不删源图会导致相机 FTP 目录越堆越多、且干扰下次"取最新"。

### 验证
- Debug 构建通过；冒烟启动进程存活。
- harness 验证（22/22 通过）：StationPrograms JSON 序列化/反序列化（程序号 0 保留）；
  `ResolveProgramForStation` 命中/未命中/-1/空表/null 各分支；WindowPointForm 同页写回窗口映射与
  两台相机映射（含点位留空跳过、程序号 -1 保留占位且查询不命中、切相机后各自写回）；
  `ImageStore.DeleteSourceFile` 删 jpeg/iv4p、幂等与 null 安全。

> 基恩士相机推图文件名不一定恒为 `0000.jpeg`/`0000.iv4p`（现场实测可能是 `0084.jpeg`/`0084.iv4p`
> 等任意编号）。旧实现虽用 FileSystemWatcher 事件记路径（兼容任意文件名），但收尾归档仍依赖事件
> 路径，**事件漏报/错过就会取不到图**。本次做"放错机制"：收尾时统一**扫相机 FTP 取图目录取修改时间
> 最新的一对 jpeg+iv4p**（`ImageStore.FindLatestPair`），不写死任何文件名；事件路径仅作目录扫描
> 失败时的兜底。同时把"图到齐才算 IsSnapped"的判定从归档必需改为信号加速——**超时兜底时只要
> 目录里有图照样能归档**（此前超时兜底有图也不存）。另在功能测试页把 T2 按钮升级为"触发+判定+
> 取图闪图存图"闭环（点位固定 1，存进主窗体配置的存图目录）。

### 改动范围
- **`Services/ImageStore.cs`**：新增 `FindLatestPair(string dir)`（扫目录按扩展名分组，各取
  `LastWriteTimeUtc` 最新的一对，支持 `.jpeg`/`.jpg` 与 `.iv4p`；目录不存在/无文件返回空结果不抛异常）；
  新增配套结果类 `LatestPairResult`。
- **`Services/ProductionCoordinator.cs`**：
  - `FinishAll` FTP 归档分支重写：优先 `TryResolveFtpSources`（扫目录取最新对），扫描失败回退事件路径；
    `hasImage` 判定不再绑定 `IsSnapped`/事件路径，目录里有图即归档；删除源文件改为删除"实际归档的那对"；
  - 新增 `TryResolveFtpSources` / `FtpDirFor`（目录解析逻辑与 Start 注册监听一致）；
  - `OnFtpFileArrived` / `PendingCamera` 注释同步为"事件只作信号加速，归档重扫目录"。
- **`Views/DevTestForm.cs` + Designer**：T2 按钮（`btnTriggerRead`）升级为"触发+判定T2（取图存图）"——
  触发成功即从该相机 FTP 目录取最新图 → `picTestShot` 闪图 → `SaveImageFilePair`（点位固定 1、判定 OK/NG、
  打开窗体时 SN 快照）存到主窗体配置的存图目录，结果/路径进日志；新增右侧图片预览框 + 存图路径标签；
  构造参数追加 `imageStore`/`cameraConfigs`/`serialSnapshot`（复用主窗体实例，不新建连接）。
- **`Views/MainForm.cs`**：`OpenSettings` 里 DevTestForm 构造传新参数。

### 为什么这么改
- 现场相机命名不可控 + FileSystemWatcher 事件偶发不可靠，双保险（事件加速 + 目录扫描兜底）才能真正
  保证"拍了就有图归档"；删源文件后下一轮取"最新"天然避重。
- 功能测试页此前只验证触发链路，无法验证"取图→闪图→存图"；升级 T2 后用一口气验证完相机→取图→归档，
  现场联调少一个来回。

### 验证
- Debug 构建通过；冒烟启动进程存活。
- harness 验证（8/8 通过）：`0084.jpeg`/`0084.iv4p` 混在 `0003.jpeg` 等旧文件中取到最新对；
  `.jpg` 兼容；目录不存在不抛异常；`SaveImageFilePair` 双格式归档到 `{年月日}/{SN}/{OKNG}/1_*.jpeg|iv4p`、
  不删源文件；仅 jpeg 无 iv4p 也可归档。

## V1.12.23（2026-08-13）相机列表加"序号"列=相机ID；主界面相机显示"有名称显名称、无名称为相机N"

> 为解决主界面"相机1/相机2"与设置表、现场名字（上相机/下相机）对应不直观：设置窗体相机表最前
> 加只读**序号**列（=1 起的列表位置，即相机 ID），主界面相机下拉/相机灯/状态明细统一改为
> **有配置名称（`CameraConfig.Name`）则显示名称（上相机/下相机），无名称才回退"相机N"**。
> 序号就是程序内部数组下标+1，保存仍按列表顺序写回配置，序号列不落盘、只作展示 ID。

### 改动范围
- **`Views/SettingsForm.cs`**：相机表新增首列"序号"（只读、窄列）；加载/添加/删除后
  `RenumberCameraSeq()` 重排（删中间某台后编号自动前移，保持 1 起连续）；ASCII 布局图同步。
- **`Views/MainForm.cs`**：新增 `CamDisplayName(i)` 统一出口（有名称显名称、无名称显"相机N"）；
  相机灯文字、相机下拉 `CamOverviewLabel`、悬停状态明细、标题栏注释全部改走该出口。
- **`Views/DevTestForm.cs`**（V1.12.22 已符合，无改动）：功能测试相机下拉已是此规则。
- 序号列=ID 的依据：`_cameras` 数组下标+1 即设置表序号列，`QuitReason`/`CameraIndex`
  等内部逻辑以数组下标关联，主界面 "相机N" 的 N 就是序号列数值，一处配置多处一致。

### 验证
- Debug 构建通过；序号列在保存循环中按列名读取，不涉及序号列，行为不变。

## V1.12.22（2026-08-13）相机映射定稿：上/下相机 IP 与 FTP 取图目录一一对应

> 基恩士工程师已把两台相机的 FTP 推图目录配置到本机，上位机只需按对应关系监听取图：
> **相机1=上相机=`19.87.6.213`→FTP 取图目录 `D:\IV存图\1`**；
> **相机2=下相机=`19.87.6.212`→`D:\IV存图\2`**。
> 注意此映射与旧默认**相反**（旧：相机1=.212、相机2=.213），本次一并改对。

### 改动范围
- **`Models/AppConfig.cs`**：
  - `CameraConfig` 新增 `Name` 字段（"上相机"/"下相机"，界面/日志展示用，纯展示不影响通讯）；
  - `IpAddress` 模型默认改为 `19.87.6.213`（相机1=上相机）；
  - `DefaultCameras()` 工厂方法改为上述一一对应（含 `FtpUploadDir=D:\IV存图\1/2`）——
    空配置/设置窗体默认行/主窗体兜底/添加相机全部走这里，一处改全场生效。
- **`Services/KeyenceIV4Camera.cs`**：新增 `DisplayName`（取 `CameraConfig.Name`，空为""），
  供下拉框/状态灯显示上/下相机。
- **`Views/SettingsForm.cs`**：相机表格新增"相机名称(上/下)"列（列序：名称/IP/端口/FTP目录/
  取图方式/程序号），加载/保存/添加行全链路带上 Name 与默认 FTP 目录。
- **`Views/MainForm.cs`**：标题栏相机下拉文案改为"上相机  IP"（无名称退回"相机N IP"）。
- **`Views/DevTestForm.cs`**：功能测试相机下拉同样显示上/下相机名称。
- **文档同步**：`AGENTS.md`（相机映射约定）、`README.md`（可配置项）、
  `docs/现场设备IP清单.md`（拓扑/清单/json 对照）、`docs/通讯接入.md`（§2.2a/§2.2b/§2.3/版本记录）、
  `docs/使用说明.md`（§五 FTP 说明/§七排查表）、`CHANGELOG.md`。

### 为什么这么改
- 相机推图目录是"相机侧配好、上位机只管监听"，但目录必须与相机索引一一对应，
  否则一张图的相机归属分不清（`OnFtpFileArrived` 按 `cameraIndex` 配对 pending）。
  把 IP/目录/名称收敛到 `DefaultCameras()` 一个出口，改现场只需动一处。

### 验证
- Debug 构建通过；冒烟启动进程存活。
- 空配置下 `DefaultCameras()` 返回两台：上相机 213→`D:\IV存图\1`、下相机 212→`D:\IV存图\2`；
  设置窗体默认两行、添加相机一行均与此一致。

## V1.12.21（2026-08-13）开发者账号也支持记住密码，双角色记录互斥

> 此前"记住密码"只对管理员生效（开发者登录不回填、也不写文件）。现场反馈：开发者也常在
> 功能测试页往返，每次都要敲密码麻烦。本次让**开发者同样可勾选记住密码**；同时为避免
> "这台机器同时记得 admin 和 dev 两个免密账号、登录框随机回填一个"的跨角色残留，
> 规定**管理员与开发者记住记录互斥**：登录任一角色成功，都会把另一角色的记住文件清掉，
> 机器上只保留"最近一次登录的那个角色"的记忆。

### 改动范围
- **`Utils/SecurityUtil.cs`**：记住密码方法全部加 `bool isDev` 角色参数，按角色分文件：
  - `Save/Load/ClearRememberedLogin(bool isDev, …)`；`isDev=false` → `remembered_login.dat`
    （保留旧文件名，兼容升级前已记住的管理员记录）；`isDev=true` → `remembered_login_dev.dat`。
  - 类注释补充双账号互斥说明（互斥清除由调用方 LoginForm 实现）。
- **`Views/LoginForm.cs`**：
  - 构造回填：先看管理员记住记录（匹配 AdminUser），否则看开发者记录（DevEnabled 且匹配
    DevUser），两侧都不匹配才保留默认 admin —— 开发者记住后打开登录框会回填 dev 账号密码；
  - `BtnLogin_Click`：admin 登录成功 → 勾选存/未勾选清**管理员**文件，并**顺带清开发者文件**；
    dev 登录成功 → 勾选存/未勾选清**开发者**文件，并**顺带清管理员文件**（两处都是先处理
    本角色记录、再删对方记录，保证"本角色记忆"与"对方清除"在同一登录动作内完成）；
  - `BtnSavePwd_Click`（改密码，管理员操作）：同步管理员记住文件的同时也清开发者文件。
  - 类注释与代码注释同步双账号记住逻辑。
- **`Views/LoginForm.Designer.cs`**：`chkRemember` 注释同步（不再写死"仅管理员"）。
- **文档同步**：`AGENTS.md`（记住密码约定）、`README.md`（可配置项与登录说明）、
  `docs/使用说明.md`（§四 记住密码）、`CHANGELOG.md`。

### 为什么这么改
- 开发者遍历功能测试页是高频操作，记住密码可省去重复输入；但若 admin/dev 记忆文件共存，
  登录框回填逻辑必须二选一，容易造成"明明想登 admin 却回填了 dev 密码"的困惑。
  互斥清除让行为可预期：**最近登谁、就记住谁**，与"登录框回填的用户名"永远一致。
- 改密码走的是管理员身份验证，视作管理员操作，同样清开发者记忆（防止改完密码后
  残留开发者免密入口）。

### 验证
- Debug 构建通过；冒烟启动进程存活。
- 用 csc 编译临时 harness 直测 `SecurityUtil` 三个场景：① admin 记住 → admin 文件存在、
  dev 文件不存在；② dev 登录 → admin 文件被清、dev 文件写入且密码可解密回填；③ 取消勾选
  dev → dev 文件被清。全部符合预期。

## V1.12.20（2026-08-13）功能测试窗体新增相机程序切换/读取按钮（联调验证用）

> 基恩士现场配置了多个相机程序（P000/P001/P002…正在调试），下午工程师撤离前要快速验证
> "上位机切程序"链路是否通。在功能测试窗体（开发者）相机区新增三个按钮：
> **读当前程序号（PR）**、**切换程序→P001（PW,001）**、**切换程序→P002（PW,002）**，
> 直接复用 `KeyenceIV4Camera.SwitchProgram/ReadProgramNo`（已存在，V1.12.18 实现）。

### 改动范围
- **`Views/DevTestForm.Designer.cs`**：相机测试区新增一行（读程序号按钮 + 当前程序号标签 +
  两个切程序按钮），grpCamera 加高至 212，下方 grpScanner/grpPlc/grpLog 相应下移 42、
  窗体高度 890→932；文件头注释同步新行布局。
- **`Views/DevTestForm.cs`**：
  - `BtnReadProgramNo_Click`：PR 读当前程序号，显示 `P000/P001/P002…`（读回失败显示红字）；
  - `BtnSwProg1_Click` / `BtnSwProg2_Click` → 统一走 `SwitchCameraProgram(no, display)`：
    后台线程发 PW 切换，成功后**顺带 PR 读回确认**（读回超时不影响主结果，日志提示可再
    手动读）；失败（未连接/相机回 ER）显示红字；
  - `SetBusy` 纳入新按钮禁用（防连点并发）。
- **文档同步**：`docs/使用说明.md`（§六 功能测试相机条目补切程序说明）、`CHANGELOG.md`。

### 为什么这么改
- 前期只需验证"切程序指令发过去相机有响应、程序号真变"，先不触发拍照（要连拍验证就
  先切程序再点 T2）。读回确认比只看 PW 回显更可信（相机侧程序号/主控模式切换可能异步生效）。

### 验证
- Debug 构建通过；冒烟启动进程存活、无崩溃。
- 事件接线与既有 T1/T2 按钮同构（SelectedCamera 取下拉选中相机、Task.Run 后台 + SafeInvoke），
  复用已验证的通讯层方法（SwitchProgram/ReadProgramNo）。

## V1.12.19（2026-08-13）序列号点击直录，不再弹窗

> 上版（V1.12.17）手动输入序列号要"双击标题栏序列号框 → 弹录入对话框"，现场反馈多一步
> 弹窗点击累赘。本次把序列号显示框从只读 Label 升级为**可点击即编辑的 TextBox**（外观不变：
> 白底 + 单线边框 + 同字号），鼠标点击直接出现输入光标，输入后回车/失焦提交、Esc 还原，
> 删掉不再使用的 `SerialInputForm` 弹窗。与扫码枪收码等效（`SetManualSerial` 可推进"等 SN"阶段）。

### 改动范围
- **`Views/MainForm.Designer.cs`**：`lblSerial`（Label）→ `txtSerial`（TextBox）；保留原视觉
  （固定宽度 `AutoSize=false`、`FixedSingle` 单线边框、微软雅黑 11 Bold、深蓝灰字、白底）；
  头部布局图同步换文案。
- **`Views/MainForm.cs`**：
  - 删除 `PromptManualSerial` / `SerialInputForm` 弹窗路径，改为 `SetupSerialEditor` 一次性接线：
    `KeyUp`（Enter 提交 / Esc 还原）+ `Leave`（失焦非空提交）；
  - 新增 `CommitSerialEdit`（trim 非空才 `SetManualSerial`，空输入还原显示防误清空）与
    `RestoreSerialDisplay`（还原为协调器当前 SN）；
  - `RelayoutTitleBar` 排布数组/宽度计算改用 `txtSerial`（TextBox 走"固定宽度"分支，不 cast Label）；
  - `InitTitleBarFields`/`ApplyConfigVisibility`/`OnSerialScanned` 的显示与显隐同步改 `txtSerial`。
- **`Views/SerialInputForm.cs`（删除）**：弹窗不再使用，源码与 csproj `<Compile>` 登记一并移除。
- **文档同步**：`docs/使用说明.md`（§3.2 手动输入改"点击直录 + Enter/失焦/Esc 交互"、主界面速览图），
  `CHANGELOG.md`。

### 为什么这么改
- 现场是流水线节拍环境，弹窗"弹出→输入→点确定→关窗"四步操作在手动补录频繁时非常拖节奏；
  框内直录点一下就能打字，回车即生效，操作员心智负担最低。
- 保留"空输入不提交 / Esc 还原"的兜底：扫码收到的 SN 不应被一次误编辑或空串清掉。

### 验证
- Debug 构建通过（无 error）；冒烟启动进程存活、无崩溃。
- 交互逻辑走查：Enter 非空→`SetManualSerial`；Esc→还原；失焦非空→提交、空→还原；扫码
  `OnSerialScanned` 直接覆盖 `txtSerial.Text`（扫码优先级最高）；`SetupSerialEditor` 仅构造时
  订阅一次（热更不重建该控件，无重复订阅）。

## V1.12.18（2026-08-13）相机单 FTP 目录混图方案 + 点位程序号切换（PW）+ 双文件归档

> 现场新方案：**一台相机 = 一个 FTP 服务器，所有点位拍的图混放在同一目录**（文件名为固定
> `0000.jpeg`+`0000.iv4p`，由基恩士工程师在相机软件里配置推图、上位机零配置）。上位机不再按
> "相机→目录"区分点位，改为：**FTP 目录只当中转暂存区**——监听新图 → 按扩展名配对双文件 →
> 复制归档到正式存图目录 → **删除 FTP 源文件**（处理即删，防同点位重复触发新旧图混淆）。
> 同时**每个点位对应相机的一个程序**：触发前先 `PW` 切程序再 `T2` 触发，多点位靠程序号区分。

### 改动范围
- **`Models/AppConfig.cs`**：
  - `CameraConfig` 新增 **`ProgramNo`**（触发前 PW 切换的相机程序号，默认 `-1`=不切换）与
    **`OutputFormat`**（判定输出格式 `OF` 指令，默认 `"00"` 标准）；
  - `ImageConfig` 新增 **`FileTimestampSuffix`**（存图文件名追加时间戳后缀防同点位重复触发覆盖，
    默认 `true`）；
  - `PlcConfig` 新增 **`PointInfoAddress`**（PLC 到位时携带的点位号寄存器，占位 D113，
    **TODO 待现场 PLC 程序定稿**，定稿后据点位号切程序）。
- **`Services/KeyenceIV4Camera.cs`**：新增 **`SwitchProgram(int)`**（`PW,nnn[CR]`，nnn=程序号
  3 位补零，响应 `PW[CR]` 成功 / `ER,PW,03|22` 失败）、**`ReadProgramNo()`**（`PR[CR]` →
  `PR,nnn[CR]`）、**`SetOutputFormat(string)`**（`OF,nn[CR]`）；类注释指令表同步更新。
- **`Services/ImageStore.cs`**：新增 **`SaveImageFilePair(jpegPath, iv4pPath, stationNo, isOk,
  serial)`**——双格式原样复制归档（jpeg 为显示/归档主体、iv4p 为基恩士私有复盘格式原样保留），
  复用模板渲染/目录层级，按 `FileTimestampSuffix` 追加 `_yyyyMMdd_HHmmss_fff` 时间戳；
  配套 **`CopyWithRetry`**（`FileShare.ReadWrite` + 失败短重试，容忍 FTP 事件先于写完到达）。
- **`Services/ProductionCoordinator.cs`**（核心）：
  - `PendingCamera` 改为双文件快照 `FtpJpegPath`/`FtpIvpPath`（替代原 `FtpPath`）；
  - `OnFtpFileArrived` 按扩展名分派配对，**两个文件都到齐才算 `IsSnapped`**；
  - `FinishAll` 归档改走 `SaveImageFilePair`，成功后 `DeleteFtpSource` 删除 FTP 源目录里的
    `0000.jpeg`+`0000.iv4p` 源文件；
  - `TriggerOneCamera` 触发前先 `SetOutputFormat` + `SwitchProgram`（`ProgramNo>0` 时），
    切失败即中止该相机并记取像失败（防止用错程序拍无意义图）；
  - 删除已无引用的旧 `ArchiveImage` 方法（FtpPath 已不存在，双文件归档由 `SaveImageFilePair` 承担）。
- **`Views/SettingsForm.cs`**：相机表格新增**"程序号"列**（读/写 `ProgramNo`）；
  取图方式下拉**移除 `Tcp` 选项**（现场只保留 Ftp，Tcp/BR 代码留作旧配置兼容）。
- **文档同步**：`docs/通讯接入.md`（§2.2 新增 PW/PR/OF 指令条目、§2.2 FTP 双文件约定与处理即删、
  §2.2b 速查表加 `programNo`/`outputFormat`、§3.2 寄存表加 D113 点位信息占位、§3.3 时序、
  §3.4 点位→程序号联动 TODO、版本表 V1.12.18）、`README.md`、`CHANGELOG.md`。

### 为什么这么改
- 现场方案从"一台相机拍固定点位"升级为"一台相机负责多个点位、图全部混放"：文件名恒定且会
  被相机覆盖，因此**必须"处理即删"**（先归档到正式目录再删源），否则同点位第二次触发的新图
  会被误当旧图重复归档；iv4p 是基恩士复盘格式，现场要留底，故双文件一并原样归档。
- 点位区分靠"程序号"：不同点位在相机里是不同程序（不同视觉工具/参数），触发前 `PW` 切到
  对应程序，保证判定与图像属于正确点位；`OF` 输出格式与 T2 判定解析解耦，现场调试用详细格式、
  程序解析只认标准格式。

### 验证
- Debug 构建通过（无 error）；harness 验证 `SaveImageFilePair`：双格式落盘、iv4p 内容原样、
  时间戳防重名、iv4p 缺失不崩、jpeg 源缺失返回 null（7 项断言全过）；
  冒烟启动进程存活、无崩溃。
- **代码-文档核对（已固化到 docs/通讯接入.md §2.1a，排障必读）**：触发顺序 OF→PW→T2 固定、
  `ProgramNo>=0` 都切换（0 合法、-1 才不切）、`OutputFormat` 必须恰好 2 位数字否则触发直接失败、
  `SwitchProgram` 越界自动夹 0~127、双文件到达顺序不保证但必须齐才算到位、归档成功后才删 FTP 源、
  归档失败不删源文件回退显示、`SaveImageFilePair` 只复制不删除（删除归协调器）。

## V1.12.17（2026-08-13）手动输入序列号 + FTP 取图描述更正 + 文档中心整理

> ① 现场无扫码枪 / 扫码枪没读到码时，操作员此前无法手动录入产品 SN（代码里只留了注释、
> 没有实际入口）；本次实现"双击标题栏序列号框 → 弹框手动录入"。② FTP 取图此前文档误写成
> "上位机须部署 FTP 服务器"，**现场与基恩士工程师确认：FTP 推图由基恩士工程师在相机软件
> （IV Navigator）里全部配置好，上位机零配置、无需安装任何 FTP 服务器（FileZilla 等不用）**。
> ③ 调试近尾声，docs 从 4 篇收敛为 4 篇高质量文档（使用说明 / 通讯接入 / IP清单 / 技术范式）。

### 改动范围
- **`Services/ProductionCoordinator.cs`**：新增 **`SetManualSerial(string code)`**——手动输入 SN
  与扫码枪收码等效：① 更新 `LatestSerialNumber`（标题栏 + 存图 {SN} 目录）；② 置
  `_serialReceived=true`，若正处于"等 SN"阶段（PhaseScanPending）下一轮轮询即推进到等相机阶段；
  其它阶段该标志会在下次扫码到位时被重置，无副作用。
- **`Views/SerialInputForm.cs`（新增）**：手动输入序列号对话框（纯代码构造，无 Designer）。
- **`Views/MainForm.cs`**：序列号框 `lblSerial.MouseDoubleClick` → `PromptManualSerial()` 弹框，
  确定后调 `SetManualSerial` 并刷新标题栏；类注释补手动输入说明。
- **`IrisVision.csproj`**：登记新窗体 `SerialInputForm.cs`。
- **`docs/通讯接入.md`**：① 相机 2.2b 新增"相机联调配置字段速查表"（原 `docs/联调清单.md` 精华）；
  ② 2.2/2.3 FTP 描述更正为"上位机零配置，FTP 由基恩士工程师在相机软件里配置、无需另装 FTP 服务器"。
- **`docs/使用说明.md`（新增）**：用户操作手册（启动/主界面/日常操作/账号/系统设置/功能测试/排查表）；
  手动输入 SN 操作与 FTP 取图说明同步更正。
- **`docs/联调清单.md`（删除）**：前期验证类记录，精华已并入通讯接入.md。
- **`docs/现场设备IP清单.md` / `README.md`**：FTP 描述更正为"上位机零配置、基恩士侧全配置"。
- **`AGENTS.md`**：关键文件导航补齐 docs 四件套；文档同步铁律新增 `docs/使用说明.md`。

### 为什么这么改
- 手动输入 SN：产线节拍下产品未贴码/扫码枪漏读时，操作员需要一条手动补录通道，否则 SN 沿旧值、
  存图目录归档错乱；双击序列号框最直观（与窗口双击放大交互一致）。
- FTP 描述更正：现场与基恩士工程师确认 FTP 推图由相机软件（IV Navigator）全配置、上位机零配置，
  此前"装 FileZilla"的表述误导维护。

### 验证
- Debug 构建通过（无 error）；harness 验证：`SetManualSerial` 置 SN 且 `_serialReceived=true`、
  `SerialInputForm` 确定取到输入值 / 取消返回 null；冒烟启动进程存活、无崩溃。
## V1.12.16（2026-08-12）打通"两阶段"业务流程：先扫码得 SN、再相机拍照 + 寄存地址占位

> 与现场核对完整产线节奏后的流程实现：**机器人带扫码枪到位 → 上位机扫码得 SN → 机器人带相机到位
> → 上位机触发拍照 → 取像保存并显示在对应点位窗口 → 通知 PLC 完成 → PLC 走下一工位**。
> 在保住原有"相机到位→拍照→等图→上报"闭环不变的前提下，把流程串成"先扫码、后拍照"两阶段。
> PLC 通讯寄存地址尚未定稿，全部沿用现代码占位（新增"扫码枪到位信号"用 D99 占位、已代码接入），
> 现场地址定了只改 json 数值即可。

### 改动范围
- **`Models/AppConfig.cs`**（`PlcConfig`）：新增 **`ScanMoveDoneAddress`（PLC→上位机"扫码枪运动到位"
  信号，占位 D99）**，注释标明"占位待定稿、现场定稿后只改此值"。
- **`Services/PlcService.cs`**：新增 **`ReadScanMoveDone()` / `ClearScanMoveDone()`**，读写自己
  DataStore 的扫码到位寄存器（与现有 ReadMoveDone/ClearMoveDone 同风格、同锁，从站模式无外部请求）。
- **`Services/ProductionCoordinator.cs`**（核心，两阶段状态机）：
  - 新增 `AttachScanners(IEnumerable<IScanner>)` 注入扫码枪、`HookScannerEvents/UnhookScannerEvents`
    订阅退订 `SerialNumberScanned`（置"SN 已到"标志，不重复维护文本）、阶段常量与 `_phase` 状态；
  - `PositionTimer_Tick` 改为按 `_phase` 分发 **①等"扫码到位"(D99)→ 复位+SendTrigger 触发扫码 →
    ②等 SN（`_serialReceived` 推进；超时 `ScanWaitMs`=30s 兜底不卡流程）→ ③等"相机到位"(D100)→
    并行触发拍照（原逻辑原样保留）**；无扫码枪时扫码到位即视为通过、直接等相机；
  - `FinishAll` 收尾后 `_phase` 复位回"等扫码到位"、状态文案同步改为"等待 PLC 扫码枪到位信号"；
  - `Dispose` 退订扫码枪事件（防热更/关闭悬挂）。
- **`Views/MainForm.cs`**：`BuildServices` 建完扫码枪后调用 `_coordinator.AttachScanners(_scanners)`。
- **文档同步**：`docs/通讯接入.md`（§3.2 寄存表加扫码到位、§3.3 完整时序、§3.4 实现说明、版本表）、
  `README.md`、`CHANGELOG.md` 更新。

### 为什么这么改
- 现场真实节奏是"扫码枪与相机分两个机构、分两段到位"，不是单一"相机到位"信号；先拿到 SN 再
  拍照，存图目录才能按 SN 归档、判定结果才能与产品一一对应。
- 地址未定稿，故扫码到位用占位 D99 接入、其余沿用占位，只留"明天定地址改 json 数值"一个动作，
  避免地址定了再改代码判断逻辑。

### 验证
- Debug 构建通过（`IrisVision.exe` 正常生成、无 error）；冒烟启动进程存活、无崩溃。

## V1.12.15（2026-08-12）PLC 状态文案对齐从站语义 + 显示窗口双击放大/还原

> 两个现场体验优化：
> ① 从站模式（V1.12.11 起 PLC 做主站）下，主界面左下角状态栏仍显示旧的"等待 PLC 到位信号"，
>    与右上角三态灯（主站已连入/监听就绪/监听失败）语义不一致，改为"等待 PLC 主站到位信号"；
> ② 客户想看某一路相机的画面细节，此前只能看小格窗。新增"鼠标左键双击任一显示窗口 → 全屏放大，
>    再次双击 / 按 Esc → 还原"，放大期间画面仍随检测实时刷新。

### 改动范围
- **`Services/ProductionCoordinator.cs`**：状态文本"等待 PLC 到位信号"→"等待 PLC 主站到位信号"
  （4 处：Start / Resume / 到位异常 / 收尾复位），对齐从站模式下"到位信号由 PLC 主站写入 D100"。
- **`Controls/CameraDisplayControl.cs`**：新增 `WindowDoubleClicked` 事件 + `HandleDoubleClick`，
  **直接订阅图像子控件（PictureBox / 编号 Label）的 `MouseDoubleClick`**（左键双击，UI 线程）。
  【根因修正·两轮血泪】首版重写 `OnDoubleClick`：`Control.DoubleClick` 事件不支持冒泡，双击落在
  占满整窗的 PictureBox 上时不触发 → 没反应；第二版改为订阅本 UserControl 的 `MouseDoubleClick`
  （依赖冒泡），实测部分环境冒泡仍不稳定，依旧没生效。最终改为**直接订阅 PictureBox 的
  MouseDoubleClick**——因为 PictureBox 用 Dock=Fill 占满整窗、双击必落其上，完全不依赖冒泡、
  **必然命中**（harness 对 PictureBox 注入双击确认为全屏）。
- **`Views/MainForm.cs`**：
  - 窗口矩阵每格订阅 `WindowDoubleClicked` → `OnWindowDoubleClicked`；
  - 新增 `EnterFullScreenWindow`/`RestoreFullScreenWindow`：用无边框、置顶、覆盖整屏（含任务栏）
    的独立 Form 承载该窗口（同一控件实例，Dock=Fill 铺满），**移动控件而非复制图片**，保证全屏时
    主流程 `SetImage` 刷新照常生效；进入前记录原单元格（TableLayoutPanelCellPosition），还原时放回原位；
  - 双击另一窗口时先还原当前全屏、再放大新窗口（双击放大/再双击还原 + 直接切换）；
  - Esc 兜底还原（无边框窗体无关闭按钮）；`BuildWindowGrid`/`FormClosing` 幂等收尾全屏窗体
    （防热更/关窗时孤儿顶级窗体残留导致无法退出）；
  - 状态栏注释（"等待PLC主站到位"、双击放大说明）同步。
- **`CHANGELOG.md`**：本小节记录。

### 为什么这么改
- 状态栏文案与三态灯语义一致，现场一看即知"上位机是从站、等 PLC 主站发到位信号"；
- 全屏用独立 TopLevel 窗体 + 移动控件实例：布局最简单（不碰主窗体 Dock 布局），并让全屏画面
  跟随检测实时刷新（复制图片的方案会停住）。

### 验证
- Debug 构建通过，冒烟启动进程存活、无崩溃。

> 现场联调：功能测试页写 D101，汇川主站直接读地址 101 即见，与 NModbus 从站
> `PointSource.ReadPoints/WritePoints(start)` 的 0-based 起始地址天然对齐，**无需任何换算**。
> 关闭 V1.12.13 遗留的"待现场确认"项（D 地址↔协议地址 0/1-based 偏移）。

### 改动范围
- **`docs/通讯接入.md`**：PLC 章节 3.1 补充"地址一一对应、零偏移"的实测结论，
  明确"写 D101 读 101 即见，不要做 +40001/±1 换算"；寄存器表说明同步更新。
- **`CHANGELOG.md`**：本小节记录实测结论。
- 代码无改动：`PlcService.ReadLocal/WriteLocal` 现状（D 地址直接作 start）即正确，
  符合实测结果，无需调整。

### 为什么这么改
- V1.12.13 审查时留了悬念：若汇川把 D100 映射到协议 40100（start=99）则全表错位一位，
  需要统一在 `ReadLocal/WriteLocal` 加偏移。现场实测证明无偏移，结论关闭，不必加任何补偿。

### 现场实测细节
- 上位机从站监听 502，UnitId=1，绑定 0.0.0.0（所有网卡）；
- PLC 主站连入上位机 IP:502 后，读地址 101 读到上位机写入 D101 的值，一一对应。

## V1.12.13（2026-08-12）从站通讯逻辑审查修复：配方/通用读写状态如实化

> 上一版修好"监听起不来"后，全面审查了 PLC 通讯逻辑（含并发安全、DataStore 容量、
> 寄存器偏移）。确认核心无隐患（DataStore 默认覆盖 0~65535、业务 `_lock` + NModbus
> `PointSource._syncRoot` 双层并发保护、配方先写号再置标志位无中间态），但发现三处
> "界面/测试信息失真"问题并修复——从站模式写本地 DataStore 恒成功，导致旧的返回值
> 语义（true=已下发给 PLC）失效，界面会误报成功。

### 改动范围
- **`Services/PlcService.cs`**：
  - `WriteRecipe` 返回真实状态：DataStore 未就绪→false（真没写进去）；写入成功但
    `HasMasterConnected=false`（主站未连入）→false，界面如实提示"已缓存待拉取"；
  - `ReadRegister`/`WriteRegister`：DataStore 未就绪时返回 false（此前恒 true，功能测试
    在从站没起来时也会误报"成功/读到 0"）；
  - `WriteRecipe` 的 RecipeLen 按 1~20 截断（防异常配置分配超大数组+写越界被静默吞）。
- **`Views/MainForm.cs`**：`SwitchRecipe` 失败分支改黄色提示"配方已缓存，PLC 主站未连入
  （连入后自动拉取）"，不再误报红色"下发 PLC 失败"。
- **`Views/DevTestForm.cs`**：配方下发日志文案同步区分"已写入且可拉取 / 已缓存待主站拉取"。

### 为什么这么改
- 从站模式下"写本地寄存器区"永远成功，旧 bool 返回值误导操作员（以为配方已切到 PLC）；
  结合 `HasMasterConnected` 让状态与 PLC 三态灯语义一致（黄=等待主站）。

### 审查确认无问题（不修）
- DataStore 默认容量 0~65535，D100~D112 不会越界；
- 业务 `_lock` 与 NModbus `PointSource._syncRoot` 双层锁：业务侧、PLC 网络线程并发读写安全；
- 从站监听启动/重建/Dispose 清理链完整，有 `_disposed` + 限时抢锁兜底。

### 待现场确认
- **D 地址 ↔ 协议地址 0/1-based 偏移**：当前 `D100→start=100→协议 40101`；若汇川映射为
  `D100→40100`（start=99）全表错位一位，联调首件事验证 D100 写读对齐。
- 联调注意：DevTestForm 与主流程共享同一 PlcService 与同一握手寄存器区（D100~D112），
  测试页操作握手区会与后台 Coordinator 轮询争抢（清 D100 可能吞真实到位信号），
  业务流程运行时不要在测试页操作 D100~D112。

## V1.12.12（2026-08-12）修复从站监听启动失败 + PLC 灯三态显示主站连入状态

> 现场反馈：从站模式（V1.12.11）下界面一直获取不到 PLC 连接信息，PLC 灯恒红。
> 排查定位两处同类 bug：`new ModbusSlave(unitId, dataStore, null)` 与
> `new ModbusTcpSlaveNetwork(listener, factory, null)` 的 `handlers`/`logger` 参数
> 在 NModbus 3.0.83 中要求非 null，传 null 抛 `ArgumentNullException`，导致**从站监听从未
> 启动成功**（日志"PLC 从站监听启动失败 0.0.0.0:502，原因：值不能为 null。参数名: handlers"）。
> 与网络无关（ping PLC 通只代表网络层通）；监听没起来，PLC 主站自然连不进来。
>
> 修复后顺手补齐从站模式的"主站连入"信息：从站不能主动连 PLC，`IsConnected` 只表示监听
> 就绪，无法看出主站是否真的在通讯。利用 NModbus 从站网络的 `Masters`（已连入的 TCP 主站
> 列表）做 1s 轮询，把 PLC 灯升级为三态，界面可直接看出"主站是否已连入"。

### 改动范围
- **`Services/PlcService.cs`**：
  - 修复：`_slave`/`_network` 改用 `factory.CreateSlave(unitId, dataStore)` /
    `factory.CreateSlaveNetwork(listener)` 创建——工厂内部自动挂载默认功能服务（03/06/10/15/16）
    与非 null logger，不再手写 `new ...(…, null)`；
  - 新增：`HasMasterConnected` 属性 + `MasterConnectionChanged` 事件，后台 1s 轮询
    `_network.Masters.Count > 0` 做边沿检测（`MasterPollTick`），监听启动后启用、重建/Dispose 停止。
- **`Views/MainForm.cs`**：PLC 灯改三态（红=监听失败 / 黄=监听就绪等待主站 / 绿=主站已连入），
  悬停 ToolTip 说明当前状态含义与排查方向（端口占用/防火墙/PLC 主站程序与指向）；
  `UpdatePlcStatus` 统一刷新（订阅 ConnectionChanged + MasterConnectionChanged）。
- **`Views/DevTestForm.cs`**：PLC 状态区同步三态文案（主站已连入 / 监听就绪等待主站 / 监听失败），
  订阅 MasterConnectionChanged 实时刷新。

### 为什么这么改
- 直接 new NModbus 从站对象时对"不可空参数传 null"是本库常见坑，改用工厂方法是最简正确姿势；
- 从站模式下"监听就绪"与"主站连入"是两回事，三态灯把两者分开，联调时能一眼定位问题在
  上位机侧（红/黄）还是 PLC 侧（黄且 PLC 不连）。

### 待现场联调确认
- 监听 502 需 Windows 防火墙放行入站；若 PLC 主站连入后灯仍黄，检查 PLC 主站程序与指向
  （应指向本机 IP:502、UnitId=1）。

## V1.12.11（2026-08-12）PLC 通讯角色反转：上位机做 Modbus TCP 从站

> 现场确认：汇川 PLC 做 Modbus TCP 主站，上位机做从站。原方案上位机做主站主动
> ReadHoldingRegisters/WriteSingleRegister 读写 PLC 寄存器，现全部反转为上位机监听本机 502、
> 等主站连入并读写上位机自己的 SlaveDataStore 寄存器区。因 PlcService 保留全部对外方法签名，
> 调用方(Coordinator/MainForm/DevTestForm/ConnectionMonitor)代码零改动，仅语义从"连上 PLC"
> 变为"从站监听已就绪"。配方下发因从站不能主动发消息，改为 D108 标志位握手中转
> （上位机写自己区+PLC 轮询拉取+写 0 回执）。

### 改动范围
- **`Services/PlcService.cs`**（重写）：从 `TcpClient + CreateMaster` 改为 `ModbusTcpSlaveNetwork +
  ModbusSlave + SlaveDataStore` 从站；监听在后台线程承载 `ListenAsync(CancellationToken)`，
  停止靠 `Cancel + listener.Stop()`；DataStore 读写用 `HoldingRegisters.ReadPoints/WritePoints`
  （0-based，与原 ReadHoldingRegisters 一致）。对外方法签名全部保留，底层改读写自己 DataStore。
- **`Models/AppConfig.cs`**：`PlcConfig` IpAddress 语义改为"监听绑定 IP"（默认 0.0.0.0），新增
  `RecipeFlagAddress`=D108 配方握手标志位，寄存器注释更新方向反转。
- **`Services/ProductionCoordinator.cs`/`ConnectionMonitor.cs`**：仅注释更新（角色反转说明），代码零改动。
- **`Views/SettingsForm.Designer.cs`**：PLC IP/端口 ToolTip 文案改为"从站监听绑定 IP/监听端口"。
- **`Views/DevTestForm.cs`**：PLC 操作区注释更新（改为读写上位机自己 DataStore）。
- **`docs/通讯接入.md`/`docs/现场设备IP清单.md`/`README.md`/`AGENTS.md`**：PLC 角色与寄存器约定同步。

### 为什么这么改
- 现场实际架构就是 PLC 主站/上位机从站，原代码按"上位机主站"实现与现场不符；
- 保留对外签名零改动调用方，把架构反转的风险锁在 PlcService 内部，便于回归验证。

### 待现场联调确认
- NModbus DataStore 地址偏移（当前按 0-based 与原主站一致；若 PLC 侧偏移不同，统一在
  `PlcService.ReadLocal/WriteLocal` 调整，业务层无感）。
- 上位机监听 502 需 Windows 防火墙放行入站；若 502 被占用，改 `PlcConfig.Port`。
- 配方"型号→配方号"映射待现场约定后填配置（当前预留占位）。

## V1.12.10（2026-08-12）现场资料更正：汇川 PLC 为主站

> 现场确认：汇川 PLC 在系统中是**主站**角色（此前文档/界面文案按"从站"描述有误）。
> 本次把文档与设置界面提示文案中的 PLC 角色更正为"主站"，并新增 `docs/现场设备IP清单.md`
> （整理现场设备 IP：上位机 19.87.6.230 / PLC 19.87.6.1 / 相机1 19.87.6.212 / 相机2 19.87.6.213 /
> 扫码枪 19.87.6.100:9004 触发指令 LON）。

### 改动范围
- **`docs/现场设备IP清单.md`**（新增）：现场设备 IP 速查文档——网络拓扑图 + 设备清单 +
  扫码枪触发指令细节（以代码为准：`LON\r\n`，十六进制 `4C 4F 4E 0D 0A`，现场验证 OK）+
  appconfig.json 字段对应 + 核对注意事项。
- **`docs/通讯接入.md`**：顶部总览表 PLC 描述"Modbus TCP（从站）"→"Modbus TCP（现场为主站）"。
- **`Views/SettingsForm.Designer.cs`**：PLC IP 输入框悬停提示文案"汇川，Modbus TCP 从站"→"汇川，现场为主站"。

### 为什么这么改
- PLC 主站角色以现场确认为准，文档与界面文案保持一致，避免后续联调/核对时因"从站"表述产生误导。

### 优化点
- 现场设备 IP 信息集中成独立文档，后续核对/交接直接看 `docs/现场设备IP清单.md`。

## V1.12.9（2026-08-12）设置窗体扫码枪默认启用，与代码默认接入的扫码枪一致

> 现场反馈：系统设置页面的扫码枪列表默认模板行"启用"都是未勾选状态，而主程序代码默认实际
> 接入的是现场实测的以太网无协议扫码枪（`19.87.6.100:9004`，触发指令 `LON`，`ScannerTcpService`），
> 两者不一致——现场打开设置看到默认没勾启用，容易误以为要手动加枪/勾选才生效。本次把设置界面
> 的默认行为对齐代码：**TCP 表模板行与"添加一台"默认勾选"启用"，串口表模板行保持不勾选**
> （代码默认不用串口枪，要接入再勾），并在界面上直接体现出来。

### 改动范围
- **`Views/SettingsForm.cs`**：
  - `LoadScannerRows()`：TCP 表默认模板行"启用"由 `false` 改 `true`（串口表保持 `false`），
    并更新方法注释说明"默认启用 = 代码默认接入的那把以太网扫码枪"；
  - `WireButtonEvents()`："添加一台（TCP 扫码枪）"追加的默认行同步改 `true`，新加的枪默认启用；
  - `OnSave()`：两张表都删空时的兜底条目由 `new ScanConfig()`（Mode=Serial、未启用）改为
    TCP 现场默认枪且 `Enabled=true`，与界面模板行展示一致，避免"删空保存再打开"出现界面与配置不符。
- **`README.md`**：扫码枪可配置项说明补充"TCP 表默认行默认勾选启用"。

### 为什么这么改
- 设置界面是现场配枪的入口，默认展示应与程序实际默认行为一致，减少"明明默认就该用、
  界面却没勾选"的认知偏差；
- 只把 TCP（以太网）枪设为默认启用：代码/现场默认接入的就是这把枪（`MainForm.BuildScanner`
  对 `Mode=Tcp` 建 `ScannerTcpService`，连上即发 `LON` 自动收码）；串口枪不是默认设备，不勾选，
  需要时再手动勾。

### 优化点
- 新增 TCP 扫码枪时默认勾选启用，现场"加一把枪直接用"的路径更顺；
- 删空兜底与界面模板对齐，任何路径下界面显示与保存落盘的配置都一致。

## V1.12.8（2026-08-12）设置窗体扫码枪列表拆表 + 默认值 + 滚动条

> 现场反馈系统设置页面的扫码枪列表有 bug：同一张 DataGridView 里第一行选 TCP、第二行选 Serial
> 后表格变得异常——根因是 DataGridView 列可见性是**整列**属性，无法逐行显隐，混用时只能全显
> 所有列导致视觉混乱。本次将扫码枪列表拆为 TCP 表 + 串口表两张独立表格，各行用首列"启用"勾选
> 控制接入，方式由"所在的表"决定，彻底消除列显隐切换问题。同时给两张表各填一行默认值
> （TCP=现场实测 19.87.6.100:9004/LON，串口=COM3/115200/1/None），打开设置即可看到模板行直接改。
> 另外因两张表加上原有内容超出窗体高度，新增右侧竖滚动条，保存/取消按钮固定底部不随滚动。

### 改动范围
- **`Views/SettingsForm.Designer.cs`**（重写设计器）：
  - 删除旧的单个 `gridScanners` / `btnAddScanner` / `btnDelScanner` / `lblScanners`；
  - 新增 `gridScannersTcp`（4 列：启用/IP/端口/触发指令）+ `gridScannersSerial`（5 列：启用/串口名/波特率/停止位/校验位），
    各带独立的"添加一台"/"删除选中"按钮与加粗标题（"扫码枪列表(TCP):" / "扫码枪列表(串口):"）；
  - 新增 `pnlScroll`（Panel, AutoScroll=true, Dock=Fill）包裹所有配置控件——超出可视高度自动出竖滚动条；
  - 新增 `pnlBottom`（Panel, Dock=Bottom, 浅灰背景）固定放"保存"/"取消"按钮，不随内容滚动；
  - 窗体 ClientSize 由 720×790 调整为 740×700，适配滚动布局。
- **`Views/SettingsForm.cs`**（上一 Agent 已改好，本次仅更新注释）：
  - `SetupScannerGridColumns()` 给两张表分别建列；`LoadScannerRows()` 按配置 Mode 分流填表，
    空表各补一行默认值；`OnSave()` 合并两张表为一个 `Scanners` 列表（TCP→Mode="Tcp"，串口→Mode="Serial"）；
  - 类注释 ASCII 布局图同步为两张表 + 滚动条 + 固定底栏。
- **`README.md`**：扫码枪可配置项说明同步为"TCP 表 + 串口表拆分"。
- **`docs/通讯接入.md`**：扫码枪章节同步拆表说明与版本号。

### 为什么这么改
- DataGridView 的列可见性是整列范围的，无法"第一行只显示 TCP 列、第二行只显示串口列"，
  混用状态下全列显示既混乱又容易填错参数。拆成两张表后每张表的列固定、语义清晰，用户不会再混淆；
- 默认值让现场打开设置就能看到一行 TCP 扫码枪模板（IP/端口/触发指令已填好），直接改即可，
  不用从空白行开始逐个填；
- 滚动条解决"两张表 + 原有内容总高超出窗体"的问题，保存/取消固定底部始终可见可点。

### 优化点
- 两张表各自独立的"添加/删除"按钮，操作范围明确不会误删另一协议的行；
- 滚动面板与底部按钮栏分离（Dock=Fill + Dock=Bottom），样式与整体一致、不突兀；
- ToolTip 气泡覆盖新增的 6 个控件（2 标题 + 4 按钮），现场悬停即知用途。

## V1.12.7（2026-08-12）主界面标题改名"上位机控制中心"

> 现场客户对主窗体标题命名有要求。原标题"IrisVision - 相机/PLC 命令中心"改为"上位机控制中心"，
> 更贴合本软件"现场上位机统一控制"的定位。

### 改动范围
- **`Views/MainForm.Designer.cs`**：主窗体标题 `Text` 由 `IrisVision - 相机/PLC 命令中心`
  改为 `上位机控制中心`（任务栏/窗口标题栏显示）。
- **`Views/MainForm.cs`**：类注释"命令中心主窗体。"同步为"控制中心主窗体。"

### 为什么这么改
- 现场要求主界面名称直接叫"上位机控制中心"，不体现具体设备型号，避免与 PLC/相机品牌混淆。

### 优化点
- 纯文案/注释改动，无行为变化；窗口标题与软件定位一致。

## V1.12.6（2026-08-12）主界面标题栏新增扫码枪连接状态灯

> 现场主界面之前只能看 PLC/相机的连接状态，扫码枪连没连接无直观体现（要进功能测试窗体看）。
> 本次在标题栏右上角 PLC 状态灯右侧新增"● 扫码枪"状态灯——**样式与 PLC/相机灯完全一致**
> （圆点+名称，绿=已连接、红=未连接，初始灰色），复用 V1.12.5 给扫码枪加的
> `ConnectionChanged` 事件实时刷新，不用轮询。

### 改动范围
- **`Views/MainForm.Designer.cs`**：标题栏新增 `lblScannerStatus`（Dock.Right，紧跟 `lblPlcStatus`
  之后 Add → 位于 PLC 灯右侧、相机灯左侧），文本固定"● 扫码枪"、96px、初始灰色
  （与 PLC 灯设计器默认一致）；类注释 ASCII 布局图同步（●PLC | ●扫码枪 | ●相机N）。
- **`Services/ScannerTcpService.cs`**：`TryConnect` 连接失败（超时/被拒/异常）也触发
  `SetConnected(false)`——对齐 PLC/相机"连不上就变红"。此前 TCP 扫码枪一直连不上时
  （IP 不可达/端口被调试助手占用）从不触发 `ConnectionChanged`，主界面灯停在初始灰不变，
  颜色显示逻辑与 PLC/相机不一致。边沿检测保证状态没变不重复发事件，无事件风暴。
- **`Views/MainForm.cs`**：
  - `SubscribeRuntimeEvents` 订阅每台扫码枪的 `ConnectionChanged` → `RefreshScannerStatus()`，
    并在订阅末尾做一次初始刷新（构造/热更后立即上色）；
  - 新增 `RefreshScannerStatus()`：只切颜色不改文本，**颜色显示逻辑与 PLC/相机灯完全一致**
    ——绿=已连接、红=未连接（色值与 `UpdateDeviceStatus` 相同），只要有一台"启用"的扫码枪
    未连接即红，全部启用都已连接才绿；禁用（`Enabled=false`）不参与判定；
    **没有任何启用的扫码枪时显示灰色**（同 PLC/相机灯"无设备/未判定"的初始灰，不表示故障）；
    事件工作线程触发，统一 BeginInvoke 回 UI。
- **CHANGELOG/docs 同步**（本节）。

### 为什么这么改
- 扫码枪是"设备主动推码 + 后台自动重连"模型，连接随时可能断开/恢复，主界面需要一个一眼可见、
  实时准确的连接状态位（此前只能靠日志或功能测试窗体判断，现场不便）；
- 聚合规则与相机 ≥3 台的聚拢语义一致（全部连接才绿），多台扫码枪最多时行为可预期；
- **样式与 PLC/相机灯完全统一**：一排"●PLC | ●扫码枪 | ●相机N"圆点灯，操作员不用区分两种
  表达方式（最初做成了"扫码枪：已连接/未连接"文字式，与右侧圆点灯不协调，已按现场反馈统一）。

### 优化点
- 主界面即可确认扫码枪通断，配合 V1.12.5 的断开边沿日志，现场排查"扫码枪没反应"更快。

## V1.12.5（2026-08-12）扫码枪连接状态实时化 + 断线缓存清理

> 现场排查扫码枪"提示断连但调试助手能通"：根因是**基恩士 SR 无协议 TCP 模式下扫码枪只接受
> 一个客户端**——调试助手占用连接时上位机连上即被踢（表现为持续断连），关掉调试助手重启后即通。
> 但排查中还暴露两个代码缺陷：① `IScanner` 没有连接状态事件，功能测试窗体的扫码枪状态灯只
> 打开时刷新一次、永远停"断连"，即使后台已自动连上界面也显示断连，放大了"连不上"的误判；
> ② TCP 扫码枪断线重连时不清半条码缓存，条码读到一半断线会与重连后的新条码拼接成脏数据。
> 本次一并修复，并核对默认扫码枪地址全链路一致为 `19.87.6.100:9004 / LON`。

### 改动范围
- **`Services/ScannerService.cs`（IScanner 接口 + 串口实现）**：
  - 接口新增 `event EventHandler<bool> ConnectionChanged`（对齐 PLC/相机的 `ConnectionChanged`
    语义：边沿触发、工作线程抛、UI 需 Invoke），串口/TCP 两实现统一暴露，上层只依赖接口；
  - 串口实现：`Open()` 成功触发 true、`Dispose()` 触发 false（内部 `SetConnected` 边沿检测，
    状态没变不发事件）。
- **`Services/ScannerTcpService.cs`**：
  - 连接成功（`TryConnect`）触发 `ConnectionChanged(true)`；断流（`MarkDown`）触发 false——
    功能测试窗体状态灯随真实连接实时转绿/转红；
  - `MarkDown` 断线时清空半条码缓存 `_line`（防"读到一半断线→残留半截与新条码拼接"污染）；
  - 断线边沿日志：从"已连接"首次变"断开"打一条 `扫码枪(TCP)连接断开，3s 节流后自动重连`，
    不再静默（对齐 ConnectionMonitor 断连边沿提示约定）；从未连上则不刷（连接失败日志已降噪）。
- **`Views/DevTestForm.cs`**：`WireEvents` 订阅每台扫码枪的 `ConnectionChanged`，连接/断线
  即时 `SafeInvoke` 刷新状态灯（此前只有初始一次 + PLC/相机事件顺带刷新）。

### 为什么这么改
- 扫码枪是"设备主动推码 + 后台自动重连"的模型，连接随时可能断开/恢复（被调试助手占用、
  拔网线、重启设备），没有连接事件，界面永远展示打开瞬间的旧状态，误导排查方向；
- 半条码缓存残留是真实边界 bug：断点恰好落在条码中间时，下一条码会带上前半截脏数据，
  存图目录名/标题栏序列号都会错。

### 优化点
- 功能测试窗体扫码枪状态灯现在是"真状态"，连上即绿、断开即红，与 PLC/相机状态灯行为一致；
- 现场再遇到"断连"可直接看日志区分：`连接失败（后台持续重连）`= 一直连不上（多半端口占用/
  地址不对）；`连接断开，3s 节流后自动重连`= 已连上又被踢（扫码枪单客户端，检查是否被占用）。

## V1.12.4（2026-08-12）沉淀"删除旧代码自检纪律"到 AGENTS.md

> 删除扫码枪旧配置兼容逻辑时，曾误删"防 NRE 的空安全"（`Mode.Trim()` 遇手改 null 会崩），
> 用户提醒后修复。为避免此类问题重复发生，把"删除/重构旧代码前先分清两类、删后逐处校验"的自检纪律
> 固化到 AGENTS.md"代码约定"区，作为强制前置纪律。

### 改动范围
- **`AGENTS.md`**：新增"删除/清理旧代码的自检纪律"条目——
  - 先分清"真·旧配置兼容"（可删）与"防 NRE 的空安全"（不可删）；
  - 删后逐处校验调用路径恒非 null、用 `?.` 空安全写法替代裸链式调用（而非加回旧兜底）；
  - 构建 + 冒烟 + "故意破坏输入"推演三件套，删完自问"有没有谁还依赖这段保护"。

### 为什么这么改
- 删代码是"负改动"，删错比不改更糟：旧配置兼容是死代码，但空安全是活防线，两者删除风险天差地别；
- 靠用户每次提醒代价太高，沉淀成规则后 AI 自动执行、自我校验。

### 优化点
- 后续所有删除/清理类改动自带检查清单，降低引入新 bug 的概率。

## V1.12.3（2026-08-12）清理扫码枪旧配置兼容逻辑

> 项目未上线，不保留任何"旧版本配置"的兼容兜底。本次把扫码枪链路里为旧配置
> （Mode 缺失/为空、scan 单对象）写的冗余判空与"按 Serial 兜底"全部删掉，逻辑只认当前模型。

### 改动范围
- **`Views/SettingsForm.cs`**：扫码枪表格加载行（`LoadScannerRows`）不再对空 Mode 按 "Serial"
  兜底显示，直接填 `s.Mode`；保存（OnSave）不再把空 Mode 兜底为 "Serial"，直接取表格值。
- **`Views/MainForm.cs`**：`BuildScanner` 去掉 `scan != null` 与 `!IsNullOrWhiteSpace(Mode)` 判空，
  直接按 `Mode.Trim()=="Tcp"` 二选一（ConfigStore 已保证 Scanners 元素非 null）。
- **`Views/DevTestForm.cs`**：`ScannerLabel` 去掉 Mode 判空，直接判断是否 Tcp。
- **`Models/AppConfig.cs`**：`ScanConfig.Mode` 注释去掉"其他值按 Serial 兜底"旧话术。

### 为什么这么改
- 项目未上线、配置全部以当前模型为准（ConfigStore 原则），为旧格式写的兜底是死代码，影响可读性；
- 删干净后"方式列"值即真相，界面显隐与实例创建行为单一、可预期。

### 优化点
- 扫码枪相关代码不再有"可能为空按串口"的分支，逻辑更直白；为 V1.12.2 的列显隐功能提供了干净基础。

## V1.12.2（2026-08-12）扫码枪设置：按"方式"自动隐藏无关配置列

> 设置窗体扫码枪表格里，串口参数（串口名/波特率/停止位/校验位）与网络参数
> （IP/端口/触发指令）原本一直全列平铺。现场选择 Tcp 后串口配置项还挂着，
> 显得杂乱且容易误填。改为按"方式"列自动显隐，选 Tcp 只留下网络参数列。

### 改动范围
- **`Views/SettingsForm.cs`**：
  - 新增 `ApplyScannerModeColumns()`：扫描表格所有行的"方式"列值，按约定显隐列组——
    **全 Tcp → 只显示 IP/端口/触发指令，隐藏串口列；全 Serial → 只显示串口列；混用或空表格 → 全列显示**
    （DataGridView 列可见性是整列属性、不是单行，故混用时只能全显，否则某行会看不到自己需要的列）；
  - `SetupScannerGridColumns()` 挂 `CurrentCellDirtyStateChanged`：ComboBox 列值要 CommitEdit
    才会触发 CellValueChanged，故在"单元格变脏"时主动提交并刷新列显隐；
  - `LoadScannerRows()` 填完行后刷新一次；"添加一台/删除选中"后也刷新（新行方式已知、删行后方式组合可能变化）。

### 为什么这么改
- 本项目现场扫码枪就是 Tcp 网口，串口配置列纯属干扰，隐藏后界面只留可用的网络参数，降低误填风险；
- 保留 Serial 全套参数，将来换串口扫码枪切一下"方式"下拉即可，不需要改代码。

### 优化点
- 选择即所见：点"方式"列下拉切到 Tcp，串口列立刻消失，交互直觉；
- 混用/空表格兜底全显，不会出现"某台扫码枪的配置列被藏起来没法填"的情况。

## V1.12.1（2026-08-12）扫码枪触发指令（LON）+ 现场默认地址

> 现场实测基恩士 SR 系列无协议模式：上位机连上 TCP 后**不会自动读码**，需先发一条
> `LON`（打开激光）指令、帧尾补 `\r\n`，扫码枪才进入读码状态。据此完善扫码枪通讯链路，
> 并把默认地址改为现场实测值，方便直接联调。

### 改动范围
- **`Models/AppConfig.cs`（ScanConfig）**：
  - 新增 `TriggerCommand` 配置（默认 `LON`，仅 Tcp 模式用）——连接成功后发送的触发指令，
    发送时自动补 `\r\n` 帧结束符；留空则不发送（对应扫码枪设成"上电自动读码"模式的场景）；
  - 默认 IP/端口由 `192.168.1.110:9005` 改为现场实测 `19.87.6.100:9004`。
- **`Services/ScannerTcpService.cs`**：`TryConnect` 每次连接（含断线重连）成功后自动发送
  `TriggerCommand`；新增公开 `SendTrigger()`（实现 `IScanner.SendTrigger`），供界面手动重发，
  触发指令配置为空时跳过发送。
- **`Services/ScannerService.cs`（IScanner）**：接口新增 `SendTrigger()` 声明；
  串口扫码枪上电即读码、无需触发指令，串口实现为空操作返回 true。
- **`Views/SettingsForm.cs`**：扫码枪表格新增"触发指令"列（`TriggerCommand`），
  默认行/新增行默认值同步为 `Tcp / 19.87.6.100 / 9004 / LON`。
- **`Views/DevTestForm.cs` + `.Designer.cs`**：扫码枪测试区新增
  **"发送触发指令"按钮**（`btnScannerTrigger`）——扫码枪突然不读时点一下手动重发 LON；
  网络写入走后台线程 + SafeInvoke 回 UI，`_busy` 期间禁用（对齐红线）。

### 为什么这么改
- 基恩士 SR 无协议模式下光连上不收码（现场实测），必须先发触发指令才会推条码，
  否则功能测试窗体/主窗体扫码枪区会一直"读不到码"，误以为设备坏了；
- 触发指令做成可配置项，现场若改成其它指令（LOF/LON 组合等）无需改代码。

### 优化点
- 连接/重连自动重发触发指令，扫码枪始终处于可读状态，无需人工干预；
- 功能测试窗体可手动重发，排查"扫码枪突然不读"更直接。

## V1.12.0（2026-08-12）新增开发者账号 + 功能测试窗体（相机/PLC 通讯手动验证）

> PLC 业务逻辑（到位→触发→等图→上报）尚未写完，需要先单独验证"相机↔上位机"
> "PLC↔上位机"两条链路是否通。为此新增开发者账号 dev，登录后进入功能测试窗体，
> 复用主窗体已建好的连接做手动触发/读写，不新建连接、不碰业务配置。

### 改动范围
- **`Models/AppConfig.cs`（SecurityConfig）**：新增开发者账号配置——
  `DevEnabled`（默认 true）、`DevUser`（默认 `dev`）、`DevPasswordHash`
  （默认出厂密码 `dev123` 的 SHA-256 哈希）。与管理员同规则：只存哈希不存明文；
  开发者密码暂不支持登录框内修改（改密码面板仅服务管理员），改哈希需手动算后写配置。
- **`Views/LoginForm.cs`**：
  - 新增 `LoginRole` 枚举（None/Admin/Developer）与 `LoginForm.Role` 属性，
    调用方 ShowDialog 返回 OK 后据此分流；
  - 登录校验支持双账号：先比对管理员，再比对开发者（DevEnabled=false 时开发者不认）；
  - 记住密码只对管理员账号生效（开发者登录不回填、不清除管理员记录）；
  - "修改密码"面板加入开发者账号拦截提示（dev 不支持界面改密码）；
  - 横幅/标题文字由"管理员登录"改为通用的"账号登录"。
- **`Views/DevTestForm.cs` + `DevTestForm.Designer.cs`**（新增）：
  - **相机区**：相机下拉框（列出主窗体全部相机）、连接状态灯、
    `仅触发拍照 T1`（SendTrigger）、`触发+读判定 T2`（TriggerAndRead），结果 OK=绿/NG=红/失败=灰；
  - **扫码枪区（V1.12.0 追加）**：扫码枪下拉框（TCP 显示 IP:端口 / 串口显示 COM口号+波特率）、
    连接状态灯、**最近读到条码大字实时展示** + 操作提示。扫码枪（基恩士 SR 系列 TCP 无协议 /
    串口）为"设备主动推码"模式：主窗体已 Open 并持续监听，测试窗体只订阅
    `SerialNumberScanned` 事件展示条码，**不重复 Open、不新建连接**；
  - **PLC 区（V1.12.0 增强）**：连接状态灯、**协议偏移量配置**（`txtOffset`，默认 0，
    实际读写地址 = 输入地址 + 偏移量，用于协议地址与 D 地址不一致的换算）、
    **读地址测试**（读地址 + 偏移 → 读寄存器值）、**写地址测试**（写地址 + 偏移 + 写值 → 写寄存器）、
    读/清到位信号、触发信号置 1/0、完成信号写 0/1/2、下发配方（WriteRecipe）；
    **PLC 区每行控件按"行中心线"垂直居中对齐**（btn 行顶、txt 行顶+4、lbl 行顶+7，
    见 DevTestForm.Designer.cs 文件头说明）；
  - **日志区**：全部操作带时间戳滚动记录；
  - **连接复用（关键）**：本窗体不新建任何 TcpClient/串口，直接使用 MainForm 传入的
    `_plc`/`_cameras`/`_scanners` 实例（内部 EnsureConnected 惰性建连缓存复用、ConnectionMonitor
    仍由主窗体统一管）；关闭窗体不 Dispose 这些服务（属主窗体，由主窗体统一释放）；
  - **线程（红线）**：所有网络 IO 一律 Task.Run 后台线程 + SafeInvoke 回 UI，
    绝不在 UI 线程同步读写；`_busy` 标志防连点并发读写同一连接。
- **`Services/PlcService.cs`**：新增通用 `ReadRegister(dAddress, out value)` /
  `WriteRegister(dAddress, value)` 公开方法（内部复用既有 SafeRead/SafeWrite 与已建连接），
  及 `IpLabel` 属性（IP:端口标签）。
- **`Views/MainForm.cs`**：`OpenSettings` 登录后按 `login.Role` 分流——
  Admin → 系统设置 SettingsForm（原行为）；Developer → 功能测试 DevTestForm，
  测试窗体关闭不触发保存/热更（测试不产生配置改动）。DevTestForm 构造追加传入
  `_scanners` 与 `_config.Scanners`（扫码枪服务实例 + 配置，测试窗体复用与打标签用）。
- **`IrisVision.csproj`**：注册 DevTestForm 两个文件。

### 为什么这么改
- 联调期用管理员账号登录风险高（进的是改配置窗体，误点保存会改坏现场配置）；
  开发者账号独立成角色，登录即进"只测不配"的功能测试窗体，角色职责清晰、权限隔离；
- 复用主窗体连接避免测试窗体各自建连占满相机 2 连接上限，且与主窗体共享同一连接状态。

### 优化点
- dev/dev123 开箱即用，现场联调零配置；
- 功能测试不产生任何配置写入，测试完直接关窗回到主界面，无需重启。

## V1.11.0（2026-08-12）主窗体默认全屏 + 禁用缩放（保留边框，客户可正常关闭）

> 现场要求程序启动即全屏、不允许缩成小窗，但仍要保留系统边框与关闭按钮
> （否则客户关不了软件）。原 MainForm 是普通可缩放窗（1400x820 居中），可随意拉伸。

### 改动范围
- **`Views/MainForm.Designer.cs`**：
  - `FormBorderStyle` 改为 `FixedSingle`：固定单线边框，**窗口边缘不可拖拽缩放**
    （Sizable 边框才带拖拽句柄），配合 `MaximizeBox=false` 塞死所有缩放入口；
  - `MaximizeBox=false`：中间的"最大化/还原"按钮禁用（变灰不可点）；
  - `MinimizeBox=true`：最小化按钮保留可用；
  - 关闭按钮完整保留，客户可正常退出；
  - `WindowState=Maximized`：启动即铺满屏幕（保留任务栏）。
- **`Views/MainForm.cs`**：
  - `OnShown` 直接调用 `RelayoutTitleBar()` 完成标题栏紧凑重排；
  - **新增 `WndProc` 拦截 `WM_NCHITTEST`（双保险）**：FixedSingle 边框仍挡不住
    Windows 10/11 对"最大化窗口"的系统级边缘拖拽缩放，现将窗口左/右/上/下/四角
    的调整大小热区（HTLEFT..HTBOTTOMRIGHT，命中码 10~17）一律改写为 HTCLIENT
    （客户区），Windows 不再进入缩放拖拽流程；
  - **关键：铺满屏幕改用手动 Bounds=WorkingArea，不再用 WindowState.Maximized**
    ——Maximized 状态会被 Windows 强制切换成"可调整边框"，边缘拖拽缩放照常开放，
    拦截也挡不住；Normal + FixedSingle 的边框才真正固定，无拖拽句柄。
    最小化/关闭按钮（HTMINBUTTON/HTCLOSE）与标题栏拖动（HTCAPTION）不受影响。

### 为什么这么改
- 初版用 `FormBorderStyle.None`（无边框）铺满整屏，但失去关闭按钮，客户无法退出；
- 第二版改 `FixedDialog`（无最小化/最大化按钮），客户要求"最小化也要有"；
- 第三版用 `Sizable` + `MaximizeBox=false`，但 Sizable 边框仍可**拖拽边缘缩放**；
- 第四版改 `FixedSingle` + `Maximized`，但**Maximized 会让 Windows 把边框切换成
  可调整样式**，边缘拖拽依然生效；
- 终版 `FixedSingle` + `Normal` + 手动铺满工作区 + WndProc 拦截：
  **按钮缩放、常规拖拽缩放、最大化窗口边缘拖拽缩放三条通道全部失效**，
  仅保留最小化/关闭按钮，既默认全屏、又不留任何缩小窗口的通道。

### 优化点
- 启动即全屏，任意分辨率自动铺满，窗口矩阵/状态栏等分布局始终完整；
- 固定边框不能拖拽/还原，杜绝"缩成小窗"误操作，同时保留关闭按钮可退出。

## V1.10.0（2026-08-12）相机连接指示灯按台数分模式：≤2台每台一灯，≥3台聚拢成下拉列表

> 现场相机台数增多后，标题栏右侧"每台相机 96px 一个灯"的灯阵会越占越宽，
> 把左侧字段/系统设置按钮越挤越靠左。改为：相机 ≤2 台保持既有"每台一个灯"，
> ≥3 台聚拢成一个"总连接状态标签 + 相机下拉列表"，标题栏宽度占用大幅收敛。

### 改动范围
- **`Views/MainForm.cs`**：
  - `BuildCameraStatusLights` 按 `_cameras.Count` 分两种模式：
    - **≤2 台**：保持原逻辑，每台一个 `● 相机N` 指示灯（绿=连、红=断），零行为变化；
    - **≥3 台**：生成两个 Dock.Right 控件——`_lblCamAggregate` 总状态标签
      （**只有所有相机都连接才显示绿色，任一断连就红色**）+ `_cmbCamOverview`
      下拉列表（`DropDownList` 防误改，`OwnerDrawFixed` 每项自绘"状态圆点+相机名IP"，
      绿=OK、红=断连），可点开逐台查看名字与连接状态。
  - 新增 `RefreshCameraAggregateStatus()`：从相机 `ConnectionChanged` 事件回调中刷新
    总状态标签颜色与悬停明细（ToolTip 列出每台"相机N IP：已连接/断连"），并重绘
    下拉框状态圆点。小台数模式下 `_lblCamAggregate==null` 直接返回，不影响原灯。
- `SubscribeRuntimeEvents` 的相机连接事件：≤2 台走原 `UpdateDeviceStatus` 更新对应灯；
      ≥3 台改走 `RefreshCameraAggregateStatus` 聚合刷新，两模式互不干扰。
- 对齐微调（V1.10.0 追加）：≥3 台模式的总状态标签 + 下拉框装进 `_pnlCamOverview`
  容器（Dock.Right）统一垂直居中——ComboBox 直接 Dock.Right 会被拉满 48px 高、文字偏上，
  与左侧"● PLC"标签（MiddleRight 居中）不对齐；总标签字体改为与 PLC 标签一致的
  "微软雅黑 10F Bold"（此前 Microsoft YaHei 10F Bold，fontname 写法不同易致观感偏差）。
- 移除"空间不足隐藏字段让位"逻辑（V1.10.0 追加）：早期版本放不下时按优先级
  （产品→配方→序列号→计数→分隔线）逐个隐藏低价值字段，**配方下拉框 cmbRecipe
  位列隐藏优先级首位，相机多/窗口窄时会被直接藏掉，现场"配方控件显示不出来"由此而来**。
  V1.10.0 相机区已聚拢成"总标签+下拉框"固定宽容器，右侧不再随台数膨胀，
  无需再隐藏任何字段；RelayoutTitleBar 现改为所有可见字段一律完整排布，
  越过右边界即停止（不隐藏），cmbRecipe 永远显示。
- 相机下拉列表只显示 IP（V1.10.0 追加）：`KeyenceIV4Camera` 新增 `IpAddressOnly`
  属性（仅 IP 不带端口），`CamOverviewLabel` 与悬停明细均改用该属性，标题栏
  相机项显示"相机N  IP"，不再带端口号（`IpLabel` 保留给日志区分用）。
- 右上角相机总标签不显示台数（V1.10.0 追加）：`_lblCamAggregate` 文本由
  "● 相机 N 台" 简化为 "● 相机"，只保留圆点+相机字样（台数在相机数量配置里看）。
- 验证：构建通过 + 冒烟启动存活正常。

### 为什么这么改
- 相机台数 1~2 时逐台灯直观、一眼看到每台状态，保留不动；
- 台数 ≥3 后"每台 96px"的灯阵与左侧字段争抢标题栏宽度，聚拢成"总状态 + 下拉"后
  固定只占约 270px，标题栏在任何相机台数下都稳定，不再越挤越左；
- 总状态"全连才绿、一断即红"与现场 OK/NG 的绿红习惯一致，断连时一眼可判，
  下拉明细 + 悬停列表定位到具体哪台断了。

### 优化点
- 标题栏宽度占用与相机台数解耦：新增相机不再挤占左侧字段，系统设置按钮位置稳定；
- 断连定位更快：悬停总标签即看每台连/断，无需逐个确认。

## V1.9.9（2026-08-12）修复"默认两台相机被反序列化叠加成四台" + 标题栏灯多挤压字段

> V1.9.8 把默认相机收敛为两台后，实测程序启动会创建 **4 台相机**（212、213 各重复一次），
> 连接日志里同一毫秒打出多条相同 IP 的失败。根因不是缓存，是 Newtonsoft 反序列化叠加。
> 同时修复相机灯多时标题栏右侧灯区把"系统设置"按钮等字段压住/盖住的布局问题。

### 改动范围
- **`Models/AppConfig.cs`**：`Cameras` 属性初始化器由 `= CameraConfig.DefaultCameras()`
  （建 2 台）改回 `= new List<CameraConfig>()`。**这是四台 bug 的根因修复**：
  Newtonsoft 反序列化对"属性已有实例的集合"默认是**复用该实例并向其 Add json 元素**
  （不是整体替换），于是初始化器的 2 台 + json 里的 2 台叠成了 4 台（实测
  `AppConfig.Cameras.Count == 4`）。初始化器给空列表后，默认两台相机统一由
  ConfigStore.Load / MainForm / SettingsForm 的"空列表兜底"补齐，行为不变。
- **`Utils/ConfigStore.cs`**：`Load` 对相机的兜底条件从"仅 null"放宽到"null **或空列表**"，
  补 `CameraConfig.DefaultCameras()`——因初始化器已改空列表，json 没写相机时靠这里兜底，
  否则会拿到空列表、一台相机都不触发。
- **`Views/MainForm.cs`**：
  - `RelayoutTitleBar` 感知右侧 Dock 区（PLC 灯 + 每台相机灯）总宽：左侧字段最大 X 限制为
    `标题栏宽 - 右内边距 - 右侧灯区宽`，不再把字段推进灯区被盖住；空间不足时按优先级
    （产品→配方→序列号→计数→分隔线）逐个隐藏低价值字段再重排，**系统设置按钮始终可见**。
  - 把配置可见性判定抽成 `ApplyConfigVisibility()`（InitTitleBarFields 与 RelayoutTitleBar
    共用），重排前先按配置恢复被临时隐藏的字段，避免窗口拉大后字段"消失不回"。
  - 新增 `Resize += RelayoutTitleBar`：窗口缩放时重新压缩/恢复标题栏字段。
- 修复验证：构建 + 冒烟，启动日志 `BuildServices 共创建 2 台相机`，连接失败每台仅 1 条。

### 为什么这么改
- **四台问题**：属性初始化器 + Newtonsoft 复用集合的叠加是隐蔽坑，改"初始化器空列表 +
  加载兜底"是让集合内容只由一处（配置/兜底）决定的干净解；
- **标题栏问题**：左侧绝对坐标与右侧 Dock 两套布局互不知道对方，必须让排布侧显式
  扣除 Dock 区宽度，并允许按优先级让位，否则相机一多按钮就被灯盖住。

### 优化点
- 相机连接失败日志从"同 IP 同毫秒重复多条"恢复到"每台一条"，现场排查干扰大幅减少；
- 标题栏在任意相机台数/窗口宽度下都能保证操作按钮可见，布局不再错乱。

## V1.9.8（2026-08-12）相机 IP 写死为现场两台 + 默认配置内置两台相机

> 现场两台相机 IP 已确定，无需再配置：相机1=19.87.6.212、相机2=19.87.6.213。
> 把"默认两台相机"作为程序出厂配置，无配置文件 / 配置留空 / 设置窗体空表格
> 全部自动带这两台，开箱即用，避免现场忘了填 IP 导致一台不触发。

### 改动范围
- **`Models/AppConfig.cs`**：
  - `CameraConfig.IpAddress` 默认值由 `192.168.1.100` 改为现场相机1 `19.87.6.212`；
  - 新增统一出口 `CameraConfig.DefaultCameras()`：返回现场两台相机（相机1 `19.87.6.212`、
    相机2 `19.87.6.213`，其余参数用模型默认）。**三处需要"默认两台相机"的地方全部收敛到
    这一个方法**——无配置时 `AppConfig.Cameras` 初值、主窗体空配置兜底、设置窗体空表格
    默认行/添加行，现场换相机会只改这一处 IP 即可，不会漏改。
  - `AppConfig.Cameras` 初值改为 `CameraConfig.DefaultCameras()`（此前空列表）。
- **`MainForm.BuildServices`**：空配置兜底由"补一台 `new CameraConfig()`"改为
  "补两台默认相机"——原来空配置只触发一台相机，漏了第二台；现在与出厂默认一致触发两台。
- **`Views/SettingsForm.cs`**：
  - 相机表格空时按默认两台相机填两行（此前只填一行 `192.168.1.100` 示例）；
  - "添加一台"按钮默认 IP 用现场相机1（此前 `192.168.1.1` 占位）；
  - 保存后相机全删光时的兜底改为默认两台（此前兜底一台空 IP 相机）。
- **`Utils/ConfigStore.cs`**：`Load` 对 `cameras` 为 null 的兜底由空列表改为
  `CameraConfig.DefaultCameras()`，保证 json 里显式写空 `cameras: null` 也会用默认两台。
- **`docs/通讯接入.md`**：相机章节写明默认两台 IP 及 `DefaultCameras()` 统一出口，
  校准清单第一条勾选"IP 已定稿"并把网段确认改为 19.87.6.x。
- **`README.md`**：可配置项-相机一节改为"两台相机列表"，记录默认 IP。

### 为什么这么改
- 现场相机 IP 已经确认固定，不再需要现场改 IP；把默认值直接写死能减少一次配置错误的机会；
- "默认两台"在多处使用，收敛成单一工厂方法（`DefaultCameras`）是防止"改一台 IP 漏另一处"
  的关键——此前每处各自硬编码，现场换 IP 极易只改设置窗体、忘了改空配置兜底。

### 优化点
- 开箱即有 2 台相机：首次运行、配置损坏回退、设置表格清空后保存，行为完全一致；
- 改动全部走既有"缺字段用模型默认"约定，存量配置（已配 1 台/多台）不迁移、行为不变。

## V1.9.7（2026-08-12）登录界面改密码提示文字居中

### 改动范围
- `Views/LoginForm.Designer.cs`：改密码面板"新密码至少 6 位…"提示（lblPwdHint）
  纵坐标 140→135，使与上方"确认密码框"底部、下方按钮行顶部间距相等（各 6px），居中显示。

## V1.9.6（2026-08-12）新增相机通讯联调清单文档

> 现场需快速调通基恩士相机通讯，新增一份可直接转发给工程师的联调确认清单。

### 改动范围
- 新增 `docs/联调清单.md`：按"必须确认/建议确认"分级列出相机联调需向现场确认的信息
  （型号/固件、IP、无协议通信端口、T1/T2/RT 指令实测回显、判定工具与字符含义、取图方式），
  并附 `appconfig.json` 相机节点字段对照表与快速联调路径。

## V1.9.5（2026-08-12）主界面窗口去掉右下角 OK/NG 徽标

> 现场反馈：窗口画面上右下角 OK/NG 标签占画面、不美观，去掉。

### 改动范围
- `Controls/CameraDisplayControl.cs`：删除右下角自绘 OK/NG 徽标（OkNgBadge 实例、
  创建/定位/Resize 刷新逻辑）；`SetOkNgStatus`/`IsOk` 接口保留（主流程仍记录判定状态，
  只是不再叠加显示在画面上）。

### 为什么这么改
- 判定结果仍由标题栏 OK/NG 计数色块体现，窗口内重复徽标意义不大且挡画面；
  保留接口便于将来需要时一键恢复。

## V1.9.4（2026-08-12）登录界面高度调小

> 管理员登录界面下方空白区域过大，压缩窗体高度。

### 改动范围
- `LoginForm`：窗体高度 280→256（ClientSize），两个面板（登录/改密码）随 Dock=Fill 自动变矮，
  内容控件（按钮行最高点 ~196）在 208 高面板内仍有余量，不会裁切。

## V1.9.3（2026-08-12）标题栏 OK/NG 色块继续加宽

> V1.9.2 加宽后客户仍嫌不够醒目，再次加大。

### 改动范围
- `MainForm.StyleCountBadge`：色块左右 padding 14→22、上下 3→5，进一步放大；
  AutoSize 与标题栏布局逻辑不变。

## V1.9.2（2026-08-12）标题栏 OK/NG 色块加宽

> 客户反馈标题栏 OK/NG 高亮色块不够醒目，加宽放大。

### 改动范围
- `MainForm.StyleCountBadge`：色块左右 padding 6→14、上下 2→3，整体更宽更高更醒目；
  AutoSize 逻辑不变，宽度仍随计数位数自动伸缩，标题栏布局（RelayoutTitleBar）不受影响。

### 优化点
- 只调色块本体，不动布局公式与配色逻辑，改动面最小。

## V1.9.1（2026-08-12）BR 取图响应字段修正 + 登录界面默认账号

> ① 用户核对《IV4 通信、连接指南》后指出：BR 读图响应里 nnnnnnnnnn 是**合计触发编号**、
> ddddddd 才是**图像数据长度**，V1.9.0 之前的实现正好理解反了（拿触发编号当字节数去读图，
> 几乎必然读错/读崩）。② 登录界面账号框默认填管理员账号，去掉"当前账号"冗余提示。
> ③ 明确 CR（回车符）作为数据包结束标记的通讯语义（T1 回显确认）。

### 改动范围
- **`Services/KeyenceIV4Camera.cs`**（ReadImage）：
  - 响应解析顺序按手册修正：**阶段1=合计触发编号 → 阶段2=图像数据长度 → 阶段3=读 N 字节**；
    此前把触发编号当长度（防御性长度校验几乎必失败）、把长度当属性透出，方向完全颠倒；
  - `ReadImageOutcome.DataAttr` 更名为 `DataTriggerNo`（合计触发编号，仅日志/现场对照）；
  - 无最新图像时报错场景说明：前缀校验不过即判失败并走断连重连，不误取错数据；
  - 指令 m 参数注释明确：0=无压缩、1=1/2 压缩（默认 1）。
- **`Views/LoginForm.cs` / `Designer.cs`**：账号框默认填 `AdminUser`（通常 admin）并全选，
  删除"当前账号: admin"灰色提示控件（无意义，占位又啰嗦），按钮行上移填补空白。
- **`docs/通讯接入.md`**：BR 响应字段含义纠正（触发编号/数据长度）、补 CR 结束标记语义
  与 T1 回显确认说明；AppConfig.cs 注释同步。
- **`Services/ProductionCoordinator.cs`**：TCP 取图成功日志字段名随 DataTriggerNo 更新。

### 为什么这么改
- 字段颠倒属"手册没读细"的硬伤：拿触发编号当长度，长度校验（>0 且 ≤64MB）在相机计数
  较大时直接判非法，较小值时按错误长度读图导致数据错位/截断，Tcp 取图模式会持续失败；
  按手册顺序解析后语义正确，触发编号仅透出、长度精确决定读取字节数。
- 登录账号就一个（admin），默认填上省去每次输入；"当前账号"提示与输入框内容重复，删除。

### 优化点
- ReadImage 各阶段读数字、防御校验、断连标记逻辑保留不动，只纠正字段顺序与命名，
  改动面最小、回归风险低；
- CR 语义写进类头注释与文档，后续维护不再误判"响应到底回不回显、要不要补 \r"。

## V1.9.0（2026-08-12）管理员登录控制系统设置使用权限

> 现场要求：不希望操作员随意进系统设置改配置。V1.8.5 只能"隐藏按钮"，
> 一旦隐藏管理员想改配置也得手改 json。本次增加管理员登录：点"系统设置"必须先
> 登录管理员账号，验证通过才放行；改密码整合进登录对话框（登录界面自带"修改密码"
> 入口，不占系统设置空间），密码以 SHA-256 哈希存配置，不存明文。

### 改动范围
- **`Models/AppConfig.cs`**：新增 `SecurityConfig`（`AppConfig.Security`）：
  - `AdminEnabled`（默认 true）：是否启用登录校验，false 则点系统设置直接打开（旧版行为）；
  - `AdminUser`（默认 `admin`）：管理员用户名，登录时大小写不敏感比对；
  - `AdminPasswordHash`（默认 = `admin123` 的 SHA-256）：密码只存哈希不存明文。
  - 旧配置缺该字段时用模型默认，无需迁移（对齐项目"缺字段用模型默认"约定）。
- **新增 `Utils/SecurityUtil.cs`**：`HashPassword` 计算 SHA-256 hex 小写（用 .NET 自带
  `SHA256`，零第三方依赖），登录比对与改密码共用同一哈希逻辑；另加"记住密码"三方法
  （见下）。
- **新增 `Views/LoginForm.cs`**（+ Designer）：管理员登录对话框，登录 + 改密码两块面板：
  - **登录面板**：用户名/密码 + **记住密码勾选框** + 当前账号提示 + 链接式"修改密码" +
    蓝色主按钮"登录"（回车=登录、ESC=取消关闭），校验通过返回 DialogResult.OK；
  - **修改密码面板**：原密码（须验证正确）+ 新密码 + 确认密码 + 链接式"返回登录" +
    蓝色主按钮"保存修改"（新密码两次一致且 ≥6 位，保存后写盘、下次登录用新密码）；
  - 顶部蓝色横幅标题随面板切换（"管理员登录"/"修改密码"），主按钮与密码框圆点显示。
- **`Views/MainForm.cs`**：`OpenSettings` 在 `Security.AdminEnabled=true` 时先弹 LoginForm
  （传整个 _config，改密码可直接写盘），登录失败/取消直接 return，不进入系统设置——
  **每次点都校验**，无"记住登录状态"可钻空子。
- **`Utils/ConfigStore.cs`**：`Load` 对 `Security` 空段兜底 `new SecurityConfig()`。
- **记住密码（DPAPI 加密，`IrisVision.csproj` 引用 `System.Security`）**：
  - 勾选"记住密码"登录成功后，把"用户名+密码"用 Windows **DPAPI**（`ProtectedData`）
    加密存到 `%LOCALAPPDATA%\IrisVision\remembered_login.dat`（绑定当前 Windows 用户，
    换机器/换用户解不开，拷走文件也无效）；下次打开登录框自动回填，用户仍可看到圆点密码、
    点登录即可；
  - 取消勾选登录成功时删除旧记录；改密码保存后若勾选则把记住文件同步成新密码，
    否则清掉——保证回填的永远是当前生效密码，不会因为改密后回填旧密码而登录失败；
  - 回填前校验记住的用户名与当前 `AdminUser` 一致才生效，换账号不串记录。

### 为什么这么改
- 改密码是"管理员账号维护"，放进系统设置会和设备/相机/存图等业务配置混在一起，
  界面混乱；整合进登录对话框后，账号相关操作（登录、改密码）集中在一处，
  系统设置保持纯业务配置，职责清晰；
- 权限控制目标是"防现场误操作"而非"防敌意破解"：SHA-256 哈希足以防止"配置文件被看一眼
  就拿到密码"，加盐/慢哈希对本地单机上位机没有实际收益，实现保持最直白；
- 每次点都要求登录而非"登录一次长期有效"：现场设置是高风险入口，无记忆状态则权限边界
  最清晰，操作员也不可能因为忘退出留下漏洞。

### 优化点
- 默认启用但带出厂默认 admin/admin123，首次登录后改掉即可，不存在"启用就进不去"的死锁；
- 关闭 `AdminEnabled` 完全等价旧版行为，现场不需要防护时可一键回退；
- 登录界面重设计（蓝色横幅 + 主辅按钮分区），比传统灰框对话框清爽，密码框圆点防窥视；
- 密码一致性/长度在界面层校验，配置层只收哈希，逻辑单点（SecurityUtil）两处复用；
- "记住密码"用系统托管密钥（DPAPI）而非自造密钥/明文，兼顾"自动回填"体验与安全红线。

## V1.8.5（2026-08-12）"系统设置"按钮显隐可配置

> 现场要求：生产运行时不希望操作员随意进系统设置改配置。本次在显示配置里加一个开关，
> 默认显示；`display.showSettingsButton=false` 即可隐藏标题栏"系统设置"按钮，布局自动紧凑。

### 改动范围
- **`Models/AppConfig.cs`**：`DisplayConfig` 新增 `ShowSettingsButton`（默认 `true`）。
  - 旧配置缺该字段时用默认值 true，无需迁移、行为不变（对齐项目"缺字段用模型默认"约定）。
- **`Views/MainForm.cs`**：`InitTitleBarFields` 按配置设置 `btnSettings.Visible`
  （构造与"设置保存热更"都会调用，改 json 后热生效无需重启）。
  - 隐藏时 `RelayoutTitleBar` 已按 `Visible` 跳过不占位，标题栏自动紧凑，无需改布局逻辑。
- **`README.md`**：可配置项"显示"一节补充 `ShowSettingsButton` 说明（字段名、默认值、用途）。
- **`AGENTS.md`**：文档同步升级为铁律（任务完成标准之一，主动核对、不需用户提醒）。

### 为什么这么改
- 隐藏入口是"防现场误操作"的最直接手段；保留 json 开关意味着管理员仍可改回来，
  不锁死灵活度。

### 优化点
- 零接口破坏、零布局改动，纯配置驱动；隐藏后仅入口消失，其余标题栏项不受影响。

## V1.8.4（2026-08-12）设置窗体删除空白行误报修复

> 现场反馈：系统设置里相机/扫码枪列表，点击"末尾空白行"（`AllowUserToAddRows` 附加的 * 占位行，
> 用于直接输入新增）再点"删除选中"，会误弹"请先选中要删除的行"。
> 原因：该"新行"不在 `SelectedRows` 集合里，也无法用 `Rows.Remove` 删除，旧代码对
> "SelectedRows 为空"一律弹提示。本次把两处删除逻辑合并为共用方法，正确处理三种场景。

### 改动范围
- **`Views/SettingsForm.cs`**：
  - 新增共用方法 `DeleteSelectedRows(grid, rowName)`，相机/扫码枪删除按钮统一调用。
    三段式处理：① 删 SelectedRows 里的真实行（整行高亮场景）；② 无整行选中但光标停在
    真实行时按"当前行"删除（点单元格即选中行）；③ 光标停在末尾新行时，临时
    `AllowUserToAddRows=false` 再恢复 true，使空白占位行随之为空重建，等效"删除空白行"，
    不再误报"未选中行"。
  - 两个删除按钮事件改为调用共用方法；真实数据行删光时表格自然只留新行，保存侧对空行有兜底。

### 为什么这么改
- 空白占位行本意是"输入即新增"，不是真实数据，删除它的正确语义就是"放弃该占位行"；
  旧实现把它当作"未选中行"提示，现场会误以为程序判断错误；
- 合并共用方法消除相机/扫码枪两套重复逻辑，将来行为调整只改一处。

### 优化点
- 删除交互更贴合直觉：点击任意单元格即视为选中该行（与 FullRowSelect 视觉一致）；
- 构建通过 + 冒烟测试通过（启动 6s 进程存活）。

## V1.8.3（2026-08-12）通讯层健壮性全面加固（11 项修复）

> 上线前按"逐文件代码审查"排查出 11 项潜在缺陷，本次全部修复：
> 数据安全 1 项（存图重名覆盖丢历史图）、现场稳定 3 项（BR 断连残留/关窗卡 2s/FTP 图读早）、
> 性能 1 项（多相机串行触发改并行）、健壮性 6 项。**不涉及任何寄存器地址/相机指令/配置格式变更**，
> 旧配置可直接沿用，行为完全兼容。

### 改动范围（按文件）
- **`Services/ImageStore.cs`（2 项）**
  - **存图重名防覆盖（高危）**：默认文件名模板 `{点位}` 下，同一 SN/判定目录里同点位二次拍照
    必然重名，原来直接覆盖丢历史图。现自动检测重名追加 `_2/_3…` 序号兜底（模板带 `{时间}` 时基本
    不重名，纯保险、不改任何存图规则）。
  - **FTP 目录监听判重规范化**：比较时去掉尾斜杠并忽略大小写，避免 `D:\x` 与 `D:\x\`/`d:\X`
    被当成两个目录重复监听造成重复取图。
- **`Services/KeyenceIV4Camera.cs`（1 项）**：`ReadImage`(BR) 响应解析各阶段（前缀/长度/属性/图像数据）
  遇对端关闭（ReadByte 返回 -1 / Read 返回 0）时一律 `MarkDisconnected`——此前只判失败不标记，
  坏流残留导致下一次动作复用已关闭连接持续失败（V1.7.2 修过的"假活连接"同款 bug 在 BR 路径漏了）。
- **`Services/ScannerTcpService.cs`（2 项）**
  - **Dispose 改限时抢锁 + 锁外强断网**：此前无超时 `lock`，Worker 持锁做 `TryConnect`（最多 2s）时
    UI 关窗会卡最多 2s；现对齐 PlcService/相机的 300ms 限时抢锁，拿不到锁就锁外 Close socket
    （让持锁线程的 BeginConnect 立刻结束并收敛异常），关窗永不阻塞。
  - **Open 检查 `Enabled`**：未启用的 TCP 扫码枪不再起后台连接线程（对齐串口实现行为）。
- **`Services/ScannerService.cs`（1 项）**：串口收码 `_buffer` 加 512 长度上限（对齐 TCP 版），
  防异常/噪声数据无限增长撑爆内存。
- **`Services/PlcService.cs`（1 项）**：`SafeWrite` 改返回 bool，`ReportCounts` 逐个收集成功与否，
  任一计数写失败记 Warn——此前三连写不校验返回值，任一个失败都静默（现场台账会悄悄少记数）。
- **`Utils/ConfigStore.cs`（1 项）**：保存配置优先 `File.Replace` 原子替换（目标存在时），
  避免"先删旧再移新"窗口期 Move 失败导致配置丢失回退默认；Replace 受限时 fallback 原逻辑。
- **`Services/ProductionCoordinator.cs`（3 项）**
  - **多相机并行触发（性能）**：此前 for 串行每台"触发+取图"同步阻塞（T2+BR 每台最坏累加），
    N 台相机总耗时线性累加，现场节拍快时会漏检到位信号。改为每台相机一个 Task 并行触发、
    `WaitAll` 同步等待，总耗时 ≈ 最慢一台相机的时间；各任务只写自己的快照互不干扰。
  - **FTP 图读早重试**：`Created/Renamed` 事件有时先于文件写完到达，`Image.FromFile` 抛
    "文件被占用"导致图丢失；改为 `FileShare.ReadWrite` 打开 + 复制到内存解码 + 最多 3 次
    短延迟重试（共约 1.2s）。
  - **`PendingCamera.IsSnapped` 加 volatile + `LoadImageSafe` 改 `FileShare.ReadWrite`**：
    消除 FTP 线程写/收尾线程读的极小可见性窗口；显示图在文件仍被写时也能读到。

### 为什么这么改
- 前三项（存图覆盖/BR 断连残留/关窗卡死）分别是"数据丢失、持续假失败、界面卡顿"三类现场最怕的问题，
  且都发生在通讯与归档热路径上，风险最集中；
- 并行触发是明确的节拍收益点：多相机现场单次检测耗时从"逐台累加"降为"最慢一台"，直接降低漏检风险；
- 其余为一致性加固，让服务间行为约定（限时抢锁/断连即清/长度上限）全项目对齐，后人在此基础上扩展不易再踩同类坑。

### 优化点
- 全部修复零配置变更、零接口破坏（`SafeWrite` 返回值被忽略的调用点无需改动），旧配置/旧行为完全兼容；
- 构建通过 + 冒烟测试通过（启动 6s 进程存活，PLC/相机连接失败日志为无真实设备的预期输出）。

## V1.8.2（2026-08-12）现场调试文档补强

> 上线前逐条核查全部通讯链路，发现两处"填地址之外"的关键依赖现场必踩坑，补进
> `docs/通讯接入.md` 校准清单：① FTP 取图模式依赖上位机自行部署 FTP 服务器
> （程序只监听目录、不自带 FTP 服务，没装 FTP 则图永远不到、等图超时记取像失败）；
> ② 扫码枪 TCP 端口 9005 是猜的常见值、且 V1.8.1 起配置是 `scanners` 数组，
> 手改旧 `scan` 段不会生效——两处均在清单里标注"先用调试工具实测/用设置窗体配置"。

### 改动范围
- `docs/通讯接入.md`：相机 2.3 校准清单补 **FTP 服务器依赖**（含部署说明、失败现象）；
  扫码枪 1.4 校准清单补 **端口实测确认** 与 **scanners 数组配置提醒**。
- 无代码改动，纯文档（现场校准逐条可勾）。

### 为什么这么改
- 通讯代码（PLC/相机/扫码枪/存图）此前已逐条模拟验证通过，真正的剩余风险全在
  "设备侧配置 + 上位机环境"这些代码之外的事；把坑写进清单，明天现场照着勾即可。

### 优化点
- 校准清单从"结果导向"改为"先实测再配"（先确认端口/帧格式，再进设置窗体填值），
  把排查顺序理顺，减少现场来回试。

## V1.8.1（2026-08-12）扫码枪支持多台 + 系统设置可视化配置

> 上一版（V1.8.0）扫码枪只有代码级接入、配置只能手改 json。现场反馈：扫码枪可能不止一把
> （不同工位/不同门各一把），且希望像相机一样在设置窗体里直接配。本次：
> ① 配置模型 `ScanConfig` 单对象 → `Scanners` 列表（对齐 `Cameras` 多台风格）；
> ② 设置窗体新增"扫码枪列表"表格（启用勾选 + 串口/TCP 参数列 + 添加/删除）。
> 配置里留一台的用法不变，加行即多台，任何一台扫到的条码都更新当前序列号。

### 改动范围
- **模型 `AppConfig.Scan → Scanners`**：`List<ScanConfig>`，每台一个独立配置
  （启用开关、方式 Serial/Tcp、串口参数、网络参数）。`ConfigStore.Load` 空列表兜底，
  旧 json 里的 `scan` 单对象字段被忽略、加载不报错（模型字段名变了，旧配置该段不迁移）。
- **`MainForm` 多台实例**：`_scanner`（单实例）→ `_scanners`（`List<IScanner>`），
  `BuildServices` 遍历 `_config.Scanners` 逐台 `BuildScanner`；`SubscribeRuntimeEvents`、
  `ApplyRuntimeConfig`、`FormClosing` 全部改为遍历；每台扫到的条码都进 `LatestSerialNumber`
  与标题栏（互不干扰，断连自愈各自独立）。
- **`SettingsForm` 新增"扫码枪列表"**（对齐相机表格风格）：
  - 列：`启用`（勾选） / `方式`（Serial/Tcp 下拉） / `串口名` / `波特率` / `停止位` /
    `校验位` / `IP` / `端口`——串口模式配串口四参数、TCP 模式配 IP/端口；
  - 按钮：`添加一台` / `删除选中`，与相机同交互；保存时逐行回写 `Scanners`，
    空行自动剔除、全空则兜底一条默认（未启用）。
  - 窗体加高到 790，扫码枪表格位于相机表格下方；ASCII 布局图、ToolTip 同步更新。
- **模拟测试**：新增两台假扫码枪并行验证——各自收码不串扰、一台断线另一台不受影响、
  断线那台节流重连恢复收码，48 项断言全过。

### 为什么这么改
- 与相机（`Cameras` 列表 + 设置表格）完全同构：现场会一种就会另一种，维护零学习成本；
- 多台扫码枪是明确的现场需求（不同工位扫码），列表模型是最小且可扩展的表达；
- 断连自愈、收码切行逻辑全部复用 `IScanner` 实现类，多台只多几个实例，无重复代码。

### 优化点
- 设置窗体即可完成扫码枪的全部接入配置（含启用/方式/串口/TCP），不再需要手改 json；
- 一台的旧用法不变：`Scanners` 列表只留一行即等效原单台。

## V1.8.0（2026-08-12）扫码枪接入（基恩士 SR 系列，串口/以太网 TCP 无协议二选一）

> 客户确认扫码枪也是基恩士的。基恩士 SR 系列支持串口 RS-232 与以太网 TCP/IP 无协议两种
> 通讯。本次把现有（从未接线的）串口扫码枪服务真正接入主流程，并新增以太网无协议实现，
> `scan.mode` 配置二选一。

### 改动范围
- **新增 `ScannerTcpService`（基恩士 SR 以太网 TCP/IP 无协议）**：
  - 上位机作 TCP 客户端连扫码枪（`ScanConfig.IpAddress:Port`，基恩士无协议默认端口现场确认），
    扫码枪读到条码主动推送文本行，本服务按行切分（一行=一条码，CR/LF/CRLF 兼容）；
  - 自持后台线程做"连接 + 阻塞读流"：连接 `BeginConnect+WaitOne` 强制超时（2s）、
    断线按 3s 节流**静默自动重连**、收码在专用读线程（绝不碰 UI 线程，对齐项目铁律）；
  - 防御：单条条码最长 512 字符、Dispose 时 Close 打断读线程等待。
- **新增 `IScanner` 统一接口**：串口 `ScannerService` 与 `ScannerTcpService` 同接口，
  主窗体只依赖接口，按 `ScanConfig.Mode` 决定实例化。
- **`ScanConfig` 扩展**：`Mode`（"Serial" 默认 / "Tcp"）、Tcp 的 `IpAddress`/`Port`。
- **`MainForm` 接入（修复"扫码枪未接线"的遗留问题）**：
  - `BuildServices` 创建扫码枪、`SubscribeRuntimeEvents` 订阅扫码事件并启动；
  - 扫到的条码 → `_coordinator.LatestSerialNumber` + 标题栏"序列号:"刷新（Invoke 回 UI 线程）；
  - FormClosing / ApplyRuntimeConfig（热更）中一并释放与重建。
- **`docs/通讯接入.md`**：新增"二、扫码枪"章节（配置示例、Tcp/Serial 说明、现场校准清单）；
- **模拟测试**：新增假基恩士 SR 扫码枪 TCP 服务器，验证连接/收码（CRLF 与 LF）/
  断线自动重连，41 项断言全过。

### 为什么这么改
- 旧代码里有 `ScannerService`（串口）但从未实例化，扫码枪形同虚设——本次真正接通；
- 客户扫码枪是基恩士，以太网无协议是其主流通讯方式（与相机同思路），且不占串口资源，
  现场插网线即用；串口实现保留兜底。

### 优化点
- 扫码枪断连自愈独立在实现类内（3s 节流重连），不占 ConnectionMonitor；
- 扫码数据直达序列号链路：标题栏显示 + 存图 `{SN}` 目录自动生效。

## V1.7.2（2026-08-12）通讯层修复（模拟测试验证通过）

> 去现场前用"假 PLC + 假相机"模拟服务器对通讯层做了全链路实测，
> 揪出几个会在现场导致"对好 IP 也连不通 / 时好时坏 / 误判"的 bug 并修复。

### 改动范围
- **相机 `KeyenceIV4Camera` 三个关键修复**：
  1. **CRLF 残留**：IV4 响应以 CRLF 结尾，旧实现读到 `\r` 就停，把 `\n` 留在流里，
     下一次动作先读到残留 `\n` 判"无响应"——现场表现为"第一次触发正常、第二次判定失败"
     交替出现。现在读响应行前先跳过前导 CR/LF/NUL（同时容忍相机响应前发的空行）。
  2. **假活连接复用**：读超时/断流后 TCP 的 Connected 属性仍可能为 true，旧实现不清理连接，
     下次动作复用坏流、永远失败且不重连。现在超时/断流一律 MarkDisconnected，下次强制重建。
  3. **判定解析**：`RT,`（判定内容为空）此前会因无字符可判而误判 OK，现场若相机未配判定
     会把不良直接放行；现判失败。同时兼容 `RT, 00000000`（逗号后带空格）避免误判 NG。
- **PLC `PlcService`**：读写失败只 SetConnected(false) 不清理连接，同样会造成"假活复用"
  （Modbus 协议已错位还继续用旧 master）。新增 ResetConnection 在失败时清引用强制重建；
  EnsureConnected 快速路径补 `_master != null` 校验。
- **`ProductionCoordinator` 收尾时机（V1.7.0 引入的缺陷）**：Tcp 取图模式的图在触发时就
  同步读回（IsSnapped 已置位），但触发循环结束只判断"全部触发失败"，没有"到图即收尾"检查，
  导致 Tcp 模式要白等满 ImageWaitMs 才上报完成。补上该检查后到图立即收尾。
- **`SetState` 状态去重**：忙时到位轮询每 200ms 抢占失败都会打一条相同日志，会刷爆日志；
  按文本去重后只在状态真正切换时记录。
- **`ImageStore`**：删除未使用的 `JoinDirSegments` 死代码与孤立注释。

### 为什么这么改
- CRLF 残留 + 假活连接是两个"现场连不通"的头号隐患，都源于"读一行"边界与
  连接失效检测不彻底，模拟测试（假相机回 CRLF、假 PLC 回 Modbus）直接复现并验证修复。
- 判定内容为空判失败是质量红线：宁缺毋滥，绝不放行可能的不良。

### 优化点
- 新增模拟测试（`bin\Debug\SimServer.cs` / `CommTest.cs`，不入库）：假汇川 PLC（Modbus TCP
  03/06/16）+ 假基恩士 IV4（T1/T2/RT/BR + CRLF 回帧），覆盖相机类级、PLC 类级、
  Coordinator 全流程（到位→触发→判定→BR 取图→归档→Done 信号）共 36 项断言全过；
- 修复后行为：T2 连续触发稳定、BR 图可正常解码归档、PLC 读写稳定、
  Tcp 模式到图即收尾（不再等满超时）。

## V1.7.1（2026-08-12）标题栏相机灯顺序调整为从左到右 相机1..相机N

> 现场反馈：右上角连接指示灯排序反了——相机1 跑到最右边，不符合"相机1 在相机2 左边、
> 相机3 继续往相机2 右边排"的习惯。

### 改动范围
- **`MainForm.BuildCameraStatusLights`**：相机灯由"倒序 Add"改为"正序 Add"。
  Dock.Right 布局是"先 Add 的靠左、后 Add 的靠右"，正序循环得到 PLC 灯右侧依次排
  相机1、相机2、相机3…（之前倒序循环是相机3..相机2..相机1，相机1 在最右）；
- 同步更新 MainForm.cs 顶部 ASCII 布局图与 MainForm.Designer.cs 说明注释。

### 为什么这么改
- 用户习惯按编号从左到右递增查看相机状态，加新相机（相机3）就自然追加到最右，无需再调整。

### 优化点
- 顺序改动只影响标题栏指示灯，连接状态对应关系（按相机下标）不受影响；
- 设置热更（保存配置）后灯顺序同样按新规则重建。

## V1.7.0（2026-08-11）相机取图双通道：新增 TCP/BR 直读取图

> 需求背景：客户提出除了相机 FTP 推图，是否能用 TCP 直接从基恩士 IV4 读图。
> IV4 手册确认 TCP/IP 无协议通信支持"读取图像数据"指令（`BR,m`，读最新 24bit 位图），
> 响应为 `BR,nnnnnnnnnn,ddddddd,图像数据`。因尚未现场调试哪种方式更稳，本次**两种取图
> 方式并存**，配置可逐台切换，明天现场实测后定。

### 改动范围
- **`CameraConfig` 新增取图来源配置**：
  - `ImageSource`（"Ftp"/"Tcp"，默认 Ftp，大小写不敏感，其他值按 Ftp 兜底）——旧配置零迁移；
  - `ReadImageCommand`（指令名，默认 "BR"）+ `ReadImageMode`（BR 参数 m，默认 "1"）→ 拼成 `BR,1` 发送；
- **`KeyenceIV4Camera` 新增 `ReadImage()`**（V1.7.0 核心）：
  - 发送 `BR,m[CR]`，用**逐字节状态机**解析响应头（前缀 `BR,` → 长度字段 → 属性字段），
    再按长度字段**精确分块读取 N 字节**图像数据——图像数据是二进制可能含 0x0D/0x0A，
    绝不能按"读一行"解析；
  - 对响应做防御校验：长度必须 >0 且 ≤64MB、BMP 头 `BM` 轻校验（不符记日志，等现场实测确认格式）；
  - 与 `TriggerAndRead` 共用 `EnsureConnected` 短连接缓存：同一次流程里 T2（触发+判定）
    紧接 BR（取图）走同一条 TCP 连接，不挤占相机 2 路连接上限；
  - 新增结果载体 `ReadImageOutcome`（成功/字节/大小/属性/失败原因）；
- **`ProductionCoordinator` 接入 Tcp 取图分支**：
  - 触发循环：T2/T1 触发成功后，若该相机 `ImageSource=="Tcp"` 立即同步 `ReadImage()`，
    读回即置 `IsSnapped`（等效 FTP 模式"新图已到"），取图失败该点位按失败处理；
  - `FinishAll` 归档：TCP 模式走 `ImageStore.SaveImageBytes`（内存解码归档，不落 FTP 中转文件），
    FTP 模式保持文件归档；归档失败各自兜底；
  - `Start()`：Tcp 模式相机不注册 FTP 监听（避免历史文件被误当新图）；
  - `PendingCamera` 增加 `ImageBytes`/`ImageSource` 字段；
- **`ImageStore` 新增 `SaveImageBytes()`**：把 BR 读回的字节解码成 Bitmap 后按既有目录/文件名
  模板归档（期望完整 BMP；非标准格式解码失败返回 null 不落盘坏文件，由调用方报错）；
- **`SettingsForm`**：相机表格新增"取图方式"下拉列（Ftp/Tcp），现场保存即切换；
- **`docs/通讯接入.md`**：新增 BR 指令说明、两种取图来源、现场校准清单、版本 V1.7.0。

### 为什么这么改
- 手册确认 BR 可读最新图像后，Tcp 取图能砍掉"FTP 服务器落盘 + FileSystemWatcher 监听"两个中间层，
  链路更短、取帧节奏由上位机掌控；
- 但 BR 读的是"最新图像"，节拍快/有外部触发源时可能与本次触发拍摄串帧，且相机回传的格式
  （是否带 BMP 文件头、属性字段含义）只能现场实测确认——所以两种方式并存、逐台可切，不押宝；
- 状态机解析是必须的：图像数据是二进制，若按文本行读取会被像素里的 0x0D/0x0A 提前截断。

### 优化点
- 取图双通道：Ftp（成熟兜底）与 Tcp（短链路）现场实测二选一，或混合部署；
- BR 解析对长度/前缀/数据完整性做防御，异常一目了然（日志带已收字节数）；
- 配置零迁移：旧配置缺 ImageSource 自动按 Ftp 走，行为与 V1.6.0 完全一致。

## V1.6.0（2026-08-11）系统设置保存后即时生效（免重启）

> 现场反馈：每次在系统设置里改完配置都要"重启程序"才生效，体验差。
> 通讯本来就是后台心跳 + 断连自动重连，改完 IP 只需按新配置走一遍断开重连即可，
> 没必要重启。本次实现"保存即生效"。

### 改动范围
- **`MainForm` 新增热生效入口 `ApplyRuntimeConfig()`**（V1.6.0 核心）：
  - 保存后停掉旧服务层（监控器/协调器/PLC/各相机，Dispose 均有"限时抢锁 + 锁外强断网"兜底，
    即使后台连接任务正忙也不阻塞界面）；
  - 用新配置**全量重建**服务层与界面：PLC、相机服务（按新 IP/端口/指令/超时）、
    ImageStore（按新 FTP 目录/存图目录重建监听）、ProductionCoordinator（按新窗口总数/
    点位映射/相机台数）、ConnectionMonitor，然后重新订阅事件并启动流程；
  - 服务连接是惰性的（EnsureConnected 才建连），重建后由后台心跳/到位轮询按新 IP 自动重连，
    等效"按新配置断开重连"，完全复用既有断连重连机制；
  - `MainForm` 只保留主窗体状态（统计 _total/_ok/_ng、序列号、配方切换版本号），热更时透传给新协调器；
- **可重入重构**（支撑热更，构造与热更共用）：
  - `InitTitleBarRuntime` 拆出 `InitTitleBarFields`（字段/可见性/OK-NG 色块/相机灯，可重入）
    与 `BuildCameraStatusLights`（相机灯整套重建，先移除旧灯）；
  - `SubscribeEvents` 拆出 `SubscribeRuntimeEvents`（业务事件重新订阅，可重入）；
    FormClosing 释放服务的 lambda 引用字段、热更后自动指向新实例，只挂一次；
  - `BuildWindowGrid` 重建前先 Dispose 旧窗口，防止热更时旧窗口 PictureBox 图片句柄泄漏；
- **`SettingsForm`**：保存提示与 ToolTip 文案由"需重启程序生效"改为"保存后即时生效"，
  并说明设备会短暂断连后自动连回。

### 为什么这么改
- 客户痛点：改个 IP/端口就要重启，停产等待体验差；通讯层已有成熟的后台心跳 + 自动重连，
  新配置只需"断连重连"即可接上，重启完全多余；
- 全量重建而非局部热更：PLC/相机寄存器、FTP 目录、窗口行列、相机台数相互牵连，
  局部替换容易留旧引用（coordinator 持相机列表与窗口总数、ImageStore 持 FTP 监听），
  全量重建逻辑简单、不易出错；
- 副作用仅是"保存后设备短暂断连、几秒内自动连回"，心跳静默，现场可接受。

### 优化点
- 系统设置保存即生效，免重启、免停线，现场体验大幅提升；
- 任何配置（IP/端口/寄存器/相机台数/窗口行列/存图目录/颜色/开关）保存后立即落地；
- 服务层重建完全复用既有 Dispose/重连/锁机制，无新增网络 IO，不违反"UI 线程禁网络"铁律。

## V1.5.0（2026-08-11）标题栏 OK/NG 计数色块高亮

> 现场反馈：主界面 OK/NG 只显示一个带颜色的数字不够醒目，客户要求高亮。
> 本次把**标题栏**的 `OK:0` / `NG:0` 计数做成"实心彩色色块 + 白字"高亮；
> 窗口右下角的 OK/NG 徽标经现场确认保持原版样式（白底彩框彩字）不变。

### 改动范围
- **标题栏 OK/NG 计数高亮**：
  - `lblOk` / `lblNg` 由"11F 彩色文字"改为"**实心彩色色块 + 白色加粗字**"
    （OK=OkColor 绿底白字、NG=NgColor 红底白字，字号 11F→12F、加 6px 左右内边距）；
  - `MainForm.StyleCountBadge` 封装样式化逻辑，`InitTitleBarRuntime` 按配置应用；
    色块 AutoSize 保持 true，宽度随数字自动伸缩，`RelayoutTitleBar` 的紧凑重排与垂直居中照常；
  - 新增配置 `DisplayConfig.TitleOkNgHighlight`（默认 true），关闭回退旧版彩色文字。
- **`SettingsForm` 新增"OK/NG显示"配置行**：`OK/NG显示: [√标题栏高亮]`，
  读取/保存挂在 LoadFromConfig/OnSave，新增 ToolTip 说明；相机列表及以下控件整体下移 34px，
  窗体高度 598→632，界面 ASCII 布局图同步更新。
- **窗口右下角徽标保持原版**：`OkNgBadge`/`CameraDisplayControl` 未改动，
  仍为"白底 + 彩色边框 + 彩色文字"（52x24），OK 绿、NG 红，颜色走既有
  `OkColorName`/`NgColorName` 配置。

### 为什么这么改
- 客户担心"带颜色的数字不够醒目"：光靠颜色区分在远处/暗处不直观，**色块底 + 白字**
  对比度最强，标题栏的累计 OK/NG 一眼可辨；
- 标题栏计数是操作员最常看的汇总数据，优先高亮它；窗口单次结果仍用原版徽标，
  现场已习惯，不动。

### 优化点
- 标题栏 OK/NG 一眼可辨，满足客户"高亮显示"诉求；
- 开关可配（`TitleOkNgHighlight`），不需要色块可回退彩色文字；
- 无网络 IO，不违反"UI 线程禁网络"铁律。

## V1.4.0（2026-08-11）序列号显示框 + 主界面去掉点位标识 + 设置页布局空隙修正

> 现场反馈：① 主界面序列号栏不要写死"待扫码"，要一个固定宽度的显示框；
> ② 窗口上不要显示"点位 N"，点位归属只通过设置界面的"窗口/点位配置..."查询比对，
> 且点位默认跟随拍照触发顺序；③ 设置页"配置目录结构..."按钮与下方文件名模板行贴太近，
> 上下空隙要一致；④ 两对按钮间距要拉开、保存/取消靠右并对齐上方控件；
> ⑤ 各处的 "?" 问号标记不好看，全部删除，只保留控件鼠标悬停 ToolTip 提示。

### 改动范围
- **主界面序列号（需求①⑤）**：
  - 删除构造时 `_coordinator.LatestSerialNumber = "待扫码"` 的写死赋值；
  - 序列号拆成两部分：**标题 `lblSerialTitle`（"序列号:"，框外左侧）+ 显示框 `lblSerial`**：
    框固定宽度（`AutoSize=false`、宽 220、单线边框 FixedSingle、`TextAlign=MiddleLeft`），
    框内只放序列号值，没有则留空框（不写"待扫码"）；
  - 标题栏所有控件上下垂直居中：`RelayoutTitleBar` 统一按 `y=(48-控件高度)/2` 计算
    （按钮30/下拉27/显示框24/普通标签19 各自居中，视觉上全部居中对齐）；
  - 设计器初始文本同步改为空串；
- **主界面去掉点位标识（需求②）**：
  - `CameraDisplayControl` 移除右上角"点位 N"标签（`_stationLabel`、`SetStationNo`、`StationNo` 属性），
    控件只保留左上角窗口编号与右下角 OK/NG 徽标；
  - `MainForm.BuildWindowGrid` 移除 `SetStationNo` 调用；
  - 点位逻辑确认无改动：`ProductionCoordinator.ResolveStation` 仍优先取 `WindowStationMap` 映射、
    缺/越界兜底"点位=窗口编号"，即**第一个拍照位=窗口1=点位1**，环行走位；配置调整后按调整后的来；
  - **顺带修复潜在 bug**：`_nextWindowIndex` 初始值从 0 改为 1，避免首个拍照位点位落在 0（窗口0 不存在）
    导致第一次检测的窗口/点位错位；
- **设置页布局（需求③④）**：
  - 文件名模板行（`lblFile`/`txtFileNameTpl`）及其后各行整体下移 12px，
    使"配置目录结构..."按钮下方空隙与上方一致（12px），不再紧贴；
  - 按钮行下移 12px 对齐新布局，窗体高度 586→598；
  - "添加一台"(20) 与 "删除选中"(150) 拉开到 30px；"保存"(490)/"取消"(610) 移到最右侧，
    取消右边缘与上方控件右缘对齐（x=700），保存/取消间隙同为 30px；
- **删除问号标记（需求⑤）**：
  - 删除 `Controls/TipMarker.cs` 文件及 csproj 引用；
  - `SettingsForm` / `DirTreeEditForm` 移除 `TipMarker.AttachAll` 调用、`SettingsForm` 移除
    `TipMarker.Sync` 调用；动态"当前目录结构"提示仍挂在按钮的 ToolTip 上（悬停即可看）；
  - ToolTip 悬停提示本身全部保留（V1.3.1 的交互不变），只是不再显示 "?" 小图标；
- 同步更新 `SettingsForm.cs` / `SettingsForm.Designer.cs` 顶部 ASCII 布局图注释。

### 为什么这么改
- 序列号由扫码枪驱动（`ScannerService` 预留），上位机侧当前不写死默认值，空态就该显示空白；
  固定宽度 + 边框让"显示框"看得见、前后字段位置稳定；
- 点位是"存图归属"概念，现场通过设置界面查询比对即可，窗口上显示"点位 N"属于冗余信息；
- 问号标记现场反馈"不好看"：悬停提示（ToolTip）已足够，多余小图标反而显得杂乱，直接删除；
- 按钮拉开间距 + 保存/取消靠右对齐，视觉更整齐、不再拥挤。

### 优化点
- 主界面更干净：序列号有固定显示框、窗口只剩编号+结果徽标；
- 设置页控件不再挤在一起，两对按钮间距一致、右缘对齐；
- 界面不再有问号小图标，只剩标准的悬停气泡提示，更简洁；
- 首个拍照位点位从 0 修正为 1，与现场"第一个拍照位=点位1"的预期一致。

## V1.3.2（2026-08-11）ToolTip 悬停提示增加"?"问号标识

> 现场反馈：V1.3.1 把说明文字全改成了悬停气泡，但气泡平时不可见，操作员不知道
> "哪个控件悬停有说明"，等于提示没生效。本次给所有带 ToolTip 的控件统一补一个
> 蓝色 "?" 小标记——问号是 Windows 帮助/提示的标准符号，一看就知道"这里悬停有说明"。

### 改动范围
- 新增 `Controls/TipMarker.cs`：静态辅助类，自动遍历窗体里所有已挂 ToolTip 的控件，
  在控件旁边找一个不越界、不与其它控件重叠的空位（依次试 右侧→左侧→上方→下方）
  放一个 16×16 蓝色 "?" 问号标记，悬停问号同样显示对应说明。
- `DirTreeEditForm`：构造末尾调用 `TipMarker.AttachAll(this, tip)`。
- `SettingsForm`：构造末尾调用 `TipMarker.AttachAll(this, tip)`；
  因 "配置目录结构..." 按钮的提示文本是**动态**的（含当前目录结构），
  `RefreshDirPreview` 每次更新后追加 `TipMarker.Sync` 让问号标记同步新文本。
- `DirTreeEditForm` 预览区：`tvPreview` 在 GroupBox 内部四周都放不下问号，
  故预览说明同时挂到外层 `gbPreview`（悬停预览区即显示），问号标记放 GroupBox 右侧。

### 为什么这么改
- 纯 ToolTip 是"悬停才出现"的隐藏信息，无任何常驻线索，对操作员不可发现；
  "?" 是全球通用的帮助符号（系统设置、VS 选项对话框等均用），符合 Windows 惯例，
  在紧凑界面里是最轻量、最不占地方的可视提示。
- 用统一辅助类而不是逐个手工加 Label：以后新增 ToolTip 或新窗体，一行 `AttachAll` 自动覆盖，
  位置自动避让，不会挤坏现有布局。

### 优化点
- 界面不增新常驻文字、不加图片资源，仅一个 16px 问号字符，风格统一、离线可编译；
- 位置算法自动避让（不越界、不与控件重叠），按钮密集排布时也能找到空位。

## V1.3.1（2026-08-11）界面说明改为 ToolTip 气泡提示

> 现场反馈：设置页和目录配置页的灰色说明文字（lblNote / lblDirPreview / lblHelp / lblPointsHelp）
> 常驻界面、占地方又不够优雅。改为行业惯例的悬停气泡：鼠标悬停相关按钮/标题/输入框即出提示。

### 改动范围
- 删除 4 个常驻说明标签，全部改为 `ToolTip` 气泡：
  - `DirTreeEditForm.lblNote`（占位符说明）→ 悬停文件名模板/层级输入框/占位符下拉与插入按钮显示；
  - `SettingsForm.lblHelp`（模板占位符速查）→ 悬停文件名模板输入框显示；
  - `SettingsForm.lblPointsHelp`（点位操作说明）→ 悬停"窗口/点位配置..."按钮显示；
  - `SettingsForm.lblDirPreview`（当前目录结构预览）→ 悬停"配置目录结构..."按钮显示，且内容**动态**：
    每次打开/关闭目录配置对话框都会把最新目录结构刷进该按钮的气泡（`RefreshDirPreview`）。
- 悬停参数按 Windows 工具提示标准：`InitialDelay=500ms`（行业惯例 0.4~0.7s）、`ReshowDelay=100ms`、
  `AutoPopDelay=8000ms`（停留 8 秒自动消失，不挡界面）、`ShowAlways=true`（窗体未激活也显示）。
- 布局顺带优化：`DirTreeEditForm` 预览区上移、窗体高度缩小 60px 更紧凑；
  `SettingsForm` 文件名模板输入框加宽到窗体右缘（与根目录框对齐）。

### 为什么这么改
- 说明文字是"低频查看"信息，常驻界面反而挤占视觉空间、显得凌乱；气泡提示在需要时悬停即出，
  界面更干净，信息又都在手边，是 Windows/Web 桌面软件的通行做法。

### 优化点
- 界面上少 3 行灰字、对话框矮一截，主流程控件更醒目；
- 动态"当前目录结构"不丢失：悬停目录配置按钮即可核对，改完立即刷新。

### 修复（V1.3.1 回归）
- 点击"系统设置"闪退"值不能为 null。参数名:cont"：两个窗体的 `components` 容器字段
  此前从未初始化（null），而 `new ToolTip(this.components)` 的构造函数对 null 容器会抛
  `ArgumentNullException`。修复：在 `InitializeComponent` 开头先 `this.components = new Container();`
  （VS 设计器标准写法），ToolTip 挂到容器上统一自动释放。已验证 SettingsForm / DirTreeEditForm
  均能正常打开。

## V1.3.0（2026-08-11）窗口存图点位可视化配置 + 目录配置交互优化

> 按现场反馈：①目录结构配置页补"插入到下方"；②文件名说明文字自动换行；③存图点位默认=显示窗口编号，
> 并支持可视化自定义与窗口位置互换。

### 改动范围
- **窗口→存图点位映射**（核心）：`DisplayConfig` 新增 `WindowStationMap`（第 i+1 号窗口的存图点位）。
  默认点位=窗口编号，存图文件名 `{点位}` 改用该映射；相机不再配置点位，
  `CameraConfig` 移除旧 `StationNo` 字段（项目未上线，不保留旧配置兼容）。
- **可视化配置对话框**（新窗体 `Views/WindowPointForm`）：格子矩阵与主界面布局一致，每格显示
  "固定编号 + 存图点位"。点格子选中 → "编辑点位"改存图号（例如 1 号窗口存图名改成 2.png）；
  "交换位置"把两个窗口内容互换而编号固定（不管谁被换到第一格，永远是 1 号）；
  "恢复默认"一键回到"点位=窗口编号"。改动先在本地副本上做，点"确定"才写回配置。
- **主界面窗口右上角**新增"点位 N"标注：现场直接看到该窗口的图将来存成"几.png"
  （窗口固定编号仍显示在左上角，二者解耦）。
- **设置窗体**：相机表格去掉"点位号"列（点位统一由窗口映射管理），新增"窗口/点位配置…"入口，布局下移。
- **目录结构配置页**：目录层级操作按钮区新增"插入到下方"（与"插入到上方"对称，插入到选中层级之后）；
  文件名规则下方的占位符说明改为固定宽自动换行，长文本不再右侧显示不全。
- **点位映射对齐**：`ConfigStore` 加载/保存时自动把 `WindowStationMap` 对齐到窗口总数（Rows×Columns），
  缺的补"点位=窗口编号"、多的截断，保证运行时取 map 永不越界。
- **修复**："窗口/点位配置…"打开时行列数误用已保存的 `_cfg.Display.Rows/Columns`，
  用户刚在设置页改完行/列还没保存就打开点位配置，格子矩阵仍是旧窗口数（与主界面不一致）。
  现改为取界面 `nud` 上的最新值，改行列后再配点位所见即所得。

### 为什么这么改
- 现场要求"点位号默认=对应主页显示窗口的编号"，但每个窗口的点位要能自定义、且要可视化操作；
  用户还希望窗口位置能调（编号固定跟随格子）。此前点位藏在相机表格的数字里、与显示窗口无关，
  既不直观也不符合"点位=窗口"的现场直觉。
- 项目未上线：顺手清掉全部旧配置兼容/迁移逻辑（旧 `camera` 单对象、`subDirTemplate`、
  `subDirByDate`/`filePrefix` 旧命名、相机 `StationNo`），配置缺省一律用模型默认值。

### 优化点
- 可视化格子矩阵"所见即所得"：改点位/交换/恢复默认即时刷新文字，选中格与待交换格浅黄高亮；
- 配置模型更干净：无任何迁移分支，`ImageStore` 直接用 `SubDirs` 建目录，缺省兜底明确；
- 对话框"编辑副本 + 确定才写回"，误操作取消不污染配置。

## V1.2.0（2026-08-11）图片存储目录结构可视化配置

> 按现场需求把存图目录从"单行字符串模板"升级为"逐级可视化配置"。

### 改动范围
- **数据模型**：`ImageConfig` 新增 `SubDirs` 目录层级列表（每级一个目录名或生成规则），
  新增 `{年月日}` 占位符（输出"2026年08月11日"这样的【一个】目录名，非年/月/日三级）；
  `FileNameTemplate` 默认改为 `{点位}`（点位号进文件名，不再建目录）。
- **可视化配置对话框**（新窗体 `Views/DirTreeEditForm`）：
  - 逐级列表编辑目录层级，支持添加/插入/删除/上移/下移；
  - 每级名字/规则就地改，占位符下拉框一键插入；
  - 文件名规则单独配置；底部实时预览 OK/NG 两条完整落盘路径；
  - 保存根目录可浏览选择。
- **运行时落盘**：`ImageStore.SaveImage` 改按 `SubDirs` 逐级渲染建目录；列表为空时回退旧字符串模板。
- **配置兼容**：`ConfigStore.Load` 自动把旧 `subDirTemplate` 字符串拆解成 `SubDirs` 列表，升级无需重配。

### 为什么这么改
- 现场要求的最终结构是 `根目录/2026年08月11日/SN号/OK|NG/点位号.png`，目录只有年月日/SN/OK|NG 三级，
  点位号是文件名；旧"年/月/日 三级目录 + 模板字符串"无法直观表达，改可视化逐级编辑后现场直接改界面即可。

### 优化点
- 目录层级"所见即所得"：配置区下方是**实时目录树预览**（TreeView），按示例数据（今天日期/SN-0001/点位1）
  把每一级渲染成文件夹节点、末尾挂文件名，`{OKNG}` 展开成 OK/NG 两个并列子树，一眼看清最终落盘结构；
  文本输入走 300ms 防抖刷新，打字不卡 UI、不每键重建树。
- 兼容旧配置零迁移成本，老模板自动展开成新列表。

## V1.1.0（2026-08-11）相机 + PLC 命令中心正式版

> 本版为从零搭建到当前的完整交付（期间未发布过，所有改动合并为一个版本）。

### 改动范围
- **工程骨架**：.NET Framework 4.7.2 WinForms 分层结构（Views/Controls/Services/Models/Utils），
  第三方库 Newtonsoft.Json、NModbus 拷入 `libs/` 直接引用，离线可编译；`docs/通讯接入.md` 沉淀
  相机/PLC 对接流程与寄存器表。
- **通讯接入**：
  - PLC（汇川）Modbus TCP 保持寄存器读写；相机（基恩士 IV4）TCP 无协议触发 + FTP 推图；
  - 相机真实指令：`T1` 触发、`T2` 触发+回读判定、`RT` 读结果，判定以相机回帧为准（全 0 → OK，
    含非合格位 → NG），`ReadResultFromCamera` 开关可退回"图到即 OK"旧逻辑；
  - **连接自愈 + 心跳**（ConnectionMonitor）：后台心跳 + 断连识别（边沿日志）+ 节流静默自动重连；
    无回调式连接根治 `EndConnect` NRE；Dispose 限时抢锁防关窗卡死。
- **多相机动态配置**：`AppConfig.Camera` → `Cameras` 列表，配置列几台就建几台相机服务与指示灯
  （●PLC ●相机1 ●相机2…），一次到位对每台依次触发，各相机独立点位号/FTP 目录，图到齐整体收尾。
- **存图目录模板化**：`SubDirTemplate`/`FileNameTemplate` 支持 `{年}{月}{日}{SN}{OKNG}{点位}{时间}`
  占位符，默认结构 = 根目录/年/月/日/SN/OK|NG/点位号.png；SettingsForm 里可视化配置。
- **配方**：产品型号 = 配方（前缀 Label + 配方下拉框合一）；切换在后台 `Task.Run` 异步下发 PLC
  （带版本号丢弃过期结果），成功绿色/失败红色状态提示；UI 线程零网络 IO。
- **界面**：MainForm / SettingsForm 控件全部 Designer 化（静态布局进 .Designer.cs，动态部分
  ——相机灯、窗口矩阵内容——运行时代码生成）；标题栏信息字段按 ShowXxx 开关紧凑重排；
  窗口矩阵 TableLayoutPanel 百分比等分（默认 4×7）；OK=绿 / NG=红。
- **配置兼容**：`ConfigStore.Load` 自动把旧 json 单对象 `camera` 迁移为 `cameras[0]`，升级无需重配。

### 为什么这么改
- **通讯编排与界面解耦**：ProductionCoordinator 只发业务事件、MainForm 只订阅刷新，换界面可复用业务；
- **卡顿根治**：轮询/连接/读写全部移出 UI 线程 + BeginConnect 强制超时，对不可达 IP 界面仍即时响应；
- **现场节拍**：判定以相机回帧为准而不是"图到了就当 OK"；一次到位触发多台相机，点位号不再随窗口漂移；
- **可维护**：静态控件可视化拖拽（Designer）、动态数量由配置驱动，字段/窗口/相机台数 JSON 即配即生效。

### 优化点
- UI 线程不做任何网络 IO（红线），连接超时/失败降频重试 + 日志去重；
- 多相机每台独立指示灯、独立存图目录，断连一眼分清是哪台；
- 配方切换秒回 + 防过期覆盖，实测 PLC 不可达（2s 超时）下 UI 仍即时响应；
- 设计器改造后标题栏布局与改造前逐像素一致（产品型号 272 / 下拉框 363 / 序列号 555 / 总数 712 /
  OK 786 / NG 852 / 系统设置 952，PLC 灯 1456 / 相机灯 1552 / 状态栏 274,902）。

