# IrisVision 自动化测试（irisvision-test）

IrisVision（WinForms/.NET Framework 4.7.2）项目专属的**构建验证 + 回归测试 + UI 探针 + 冒烟测试**
四合一 skill，另附**混淆产物端到端通讯专项**。把"每次改完代码 / 每次出包前要做的验证"固化成一条命令，不用重复造轮子。

## 何时使用

- 用户要求"冒烟测试""跑一下测试""验证一下改动没破坏功能"时；
- 每次完成代码改动、构建通过之后，作为交付前的标准验证步骤；
- 排查"这次改动是否引入回归"时；
- **出混淆发布包时**：`build-obfuscated.ps1` 之后必须补跑 `run-e2e-obf.ps1`
  （验证混淆没有破坏 PLC/扫码枪/相机/S7 四条通讯链路）。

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

总入口支持跳层：`run-all.ps1 -SkipBuild` / `-SkipUi` / `-SkipSmoke`（改文档后只想快验一次时用）。

## 四层测试设计 + 发布前专项（V2.15.x 起 UI 交互独立成层）

| 层 | 脚本 | 验什么 | 依赖 |
| --- | --- | --- | --- |
| 构建 | build.ps1 + check-branding.ps1 | MSBuild Debug 编译零 error，产出 bin/Debug/IrisVision.exe；check-branding 品牌检查（V2.16.5：app.ico 七层齐全 + csproj ApplicationIcon 接线 + exe 产品名 IrisVision/中文说明 + 内嵌图标可提取） | MSBuild |
| 用例集 | tests.ps1 + TestRunner.cs | 纯逻辑回归（**1269 条**）：SN/型号 ASCII 打包、PLC 从站读写往返、配置默认值与新旧 json 兼容、扫码错误文本过滤、窗口布局统一模型、点位→程序号映射、密码哈希与 DPAPI、**S7-300 中转（偏移/按位写/条码 String/新件清零）**、**本地报表与 XLSX 导出**、**软件授权 ECDsa**、**用户系统**、I18n、**屏幕适配 UiLayout**、**KxIconButton 角色文字与动效内核**、**登录框下拉箭头几何 `InputDropdownArrow.ComputeBounds`**、**弹窗窗口策略 `KxDialogWindowPolicy`（任务栏/owner/覆盖矩形/离场哨兵，两栈共享）**、**混淆安全（V2.18.71：点位表窗体真实构造 + 下拉 DataTable 契约 + 源码白名单防回退）** 等 | 无设备（离线可跑；反射调用 private 成员，走真实代码路径；文件链路用临时目录 harness 自删） |
| UI 交互 | uitests.ps1 + UiProbe.cs | 真实窗体行为（**737 条**）：点位矩阵/光环转盘/毛玻璃遮罩（含 V2.18.69 应用区域收窄 `CoverOwner`/`CoverBounds`/`ResolveCoverBounds`、V2.18.70 弹窗不进任务栏与 owner 挂载源码防回退）/圆角控件族/自绘标题栏与图标按钮/屏幕适配 9 弹窗×4 档/报表窗布局/数字框不套壳/表格 Fill 列宽/圆角路径包围盒/登录框历史账号箭头与菜单锚点 等 | 无设备（窗体放屏幕外，不打断用户） |
| 冒烟 | smoke.ps1 | 启动真实 exe → 进程存活 ≥8s → 当日日志含"PLC 从站建站/上电初始化"关键字 → **主窗体自绘标题栏 4 组检查（无 WS_CAPTION/铺满工作区/最大化↔窗口化双向）** → 强制关闭再启动一轮防"二次启动崩" | 无设备（相机/扫码枪连不上只出 WARN，不影响判定） |

### 发布前专项：混淆产物端到端通讯（不进 run-all）

```powershell
# 先出混淆包
& ".\IrisVision\build-obfuscated.ps1"

# 再验混淆产物（mock PLC/扫码枪/双相机 + 报表/归档断言）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1"

# S7 中转故障专项（指向不可达 IP，验指数退避重连不拖累生产）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -S7

# 对照验证 Debug 版 / 保留测试目录排查
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1" -Debug -Keep
```

**为什么必须单列这一层**：前三层验的是 Debug 源码构建，证明不了"混淆后二进制还能说协议"。
V2.18.10 的事故（Obfuscar `HideStrings` 写坏 8 个方法 → S7 心跳全丢、现场"连上即崩"）正是
Debug 全绿、混淆版通讯全废。本层用**真实协议**把上位机围成"现场"：

**第 0 步：混淆产物反射探针（V2.18.71 新增，最快、最独立）**
脚本先编译 `scripts/PointTableProbe.cs`，加载**被测目录真实的 IrisVision.exe**，按**构造签名**
（签名不受混淆影响）定位被改名的点位表窗体并**真实构造**（点位非空才会走 `Rows.Add` 的成员解析），
再反射校验两个下拉列"数据源是 DataTable、成员名指向真实列"的契约。结果写 UTF-8 日志文件
（首行 `PROBE-PASS`/`PROBE-FAIL`），调用方读文件判定；失败**直接阻断发布**，耗时约 0.5 秒。
**它覆盖的是 e2e 全链路碰不到的路径**：V2.18.70 的 `不存在名为 Display 的字段` 就在弹窗里，
opens 都不 open 时 e2e 35 条全 PASS，现场一点按钮就崩——"协议都对，界面一开就炸"必须靠这层拦。

| mock 件 | 模拟什么 | 断言 |
| --- | --- | --- |
| 手写 Modbus TCP 主站（MBAP + FC3/FC6） | 汇川 PLC 主站 | 40001→40004、40002→40005、40003→40006 三通道握手往返与复位 |
| Mock 扫码枪 TCP 服务端 | 基恩士 SR 无协议 | 连上收 LON、每次触发推码；第 2 次起的**每次** LON 都推（真实枪每次触发都重读） |
| 两台 Mock 基恩士相机 | IV4 无协议 | `PW`/`T2`/`OF`/`PR`/`T1` 应答；T2 时把真实 JPEG + iv4p 落 FTP |
| 真实 SQLite + 归档目录 | 本地报表 / 存图 | 件级 1 条（SN/型号/总结果/OK/NG/点位数）+ 点位明细 2 条（图片路径真实存在）+ FTP 源已删 |

默认 35 条断言、`-S7` 38 条；任一条失败非零退出。整轮约 50 秒（前面另有约 0.5 秒的探针）。

**安全设计**：只写被测产物目录下的 `Config/Logs/MainSetting`，测试前把这三个目录**备份到工作目录、
测试后恢复**（现场机器上跑也不会丢授权状态/报表库）；配置模板（`bin\Debug\Config\appconfig.json`）
只读，改造后的副本才写进被测目录。`--no-restore` 仅用于确认干净的测试副本。

**跨版本坑（已修，勿回退）**：mock 服务端的连接处理线程方法**不能叫 `_handle`**——
Python 3.13 的 `threading.Thread.__init__` 里有 `self._handle = _ThreadHandle()`，
会把子类同名方法整个覆盖，子线程启动即 `TypeError: '_thread._ThreadHandle' object is not callable`
（3.14 才改名为 `_os_thread_handle`）。命名用 `_conn_loop`。本机实测：PATH 里 anaconda 3.13.9
排在前面，改名前必崩、改名后 38/38 全绿。

## 测试用例维护约定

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
