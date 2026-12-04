<div align="center">

# 光阑视界 IrisVision

**产线双相机视觉检测上位机：汇川 PLC 三拍握手指挥"扫码、几号点位拍"，
它派两台基恩士相机切程序开拍，每张图一个 OK/NG 徽标落进大屏窗口矩阵，
判定立刻写回 PLC 放行，图片按 SN 全量归档。**

![version](https://img.shields.io/badge/version-V2.18.20-blue)
![framework](https://img.shields.io/badge/-.NET%20Framework%204.7.2%20WinForms-5C2D91?logo=dotnet)
![language](https://img.shields.io/badge/language-C%23%207.3-239120?logo=csharp)
![platform](https://img.shields.io/badge/platform-Windows-0078D6?logo=windows)
![tests](https://img.shields.io/badge/tests-1084%20regression%20%2B%20150%20UI-passing)

软件中文名**光阑视界**、英文名 **IrisVision**（V2.16.9 起工程名 / exe 文件名 /
命名空间统一为 IrisVision；此前叫 CommandCenter，项目未上线不兼容旧名）。
Windows 桌面程序，第三方 DLL 随仓库 `libs/` 与 `ThirdParty/kaleidoscope` 子模块拷贝——
**离线可编译，不依赖 NuGet**（首次拉代码先执行 `git submodule update --init`）。

</div>

---

## 你是谁，看哪份手册

| 你是谁 | 看哪份 |
| --- | --- |
| 现场操作员（第一次摸软件） | `docs/光阑视界操作员手册.md`：开机、看图、报警处置、点检禁忌 |
| 客户技术员/工艺工程师 | `docs/光阑视界客户技术手册.md`：换型、点位配置、MES 联调、排障 |
| 我方现场工程师 | `docs/光阑视界内部手册.md`：账号全流程、技术实现篇、交付清单 |

## 界面速览

没开工时主界面是 21 格深灰空窗口（U171 默认自适应铺排 3×7），标题栏型号/序列号/计数/状态灯一排，
底部"等待 PLC 请求"即待机正常。PLC 一发拍照请求，窗口逐格出图、右下角徽标变色：

| 空闲待机（21 格深灰） | 全 OK 件（演示数据） |
| --- | --- |
| ![主界面空闲](docs/images/main_idle.png) | ![主界面全 OK](docs/images/main_ok.png) |
| **混有 NG 件（总数 5、OK 3、NG 2）** | **系统配置（管理员登录后）** |
| ![主界面混 NG](docs/images/main_ng.png) | ![系统配置](docs/images/settings.png) |
| **窗口↔点位 + 点位→程序 配置** | **存图目录结构配置** |
| ![窗口点位配置](docs/images/windowpoint.png) | ![目录结构配置](docs/images/dirtree.png) |
| **管理员登录** | **人工补录序列号** |
| ![登录](docs/images/login.png) | ![补录 SN](docs/images/serialinput.png) |
| **扫码枪异常提醒（可今日静音）** | **开发者模式（通讯验证 + 账号管理）** |
| ![扫码枪异常](docs/images/scannerfail.png) | ![开发者模式](docs/images/devmode.png) |
| **产品型号↔PLC 序号配置** | **本地数据报表（演示数据，可导出 Excel）** |
| ![型号配置](docs/images/modelindex.png) | ![本地数据报表](docs/images/report.png) |

## 快速开始

```powershell
# ① 构建（产物 IrisVision\bin\Debug\IrisVision.exe，启动即用）
& "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe" `
  IrisVision/IrisVision.csproj /p:Configuration=Debug /p:Platform=AnyCPU /t:Build /nologo /v:m /m

# ② 自动化验证（构建 → 1084 条回归用例 → 136 条 UI 交互 → 两轮进程冒烟，一条命令全绿）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1"

# ③ 桌面快捷方式（名"光阑视界 IrisVision"，图标取 exe 内嵌）
powershell -ExecutionPolicy Bypass -File ".\IrisVision\tools\Create-DesktopShortcut.ps1"

# ④ 现场部署版（代码混淆防反编译，一键出 zip）
& ".\IrisVision\build-obfuscated.ps1"
```

- 首次启动自动生成 `Config/appconfig.json` 默认配置（按现场两台相机 + 一台 TCP 扫码枪兜底），无需手工初始化。
- **授权**：设备码形如 `IRIS-XXXXXXXX-XXXXXXXX-XXXX`，报给厂商用
  `ThirdParty/kaleidoscope/Tools/LicenseIssuer`（签发工具，私钥不入库）生成激活码；
  程序内主界面【设置】→【软件授权】粘贴激活码即可。未激活只置灰【系统配置】，**不拦生产**。

## 30 秒看懂一轮生产

```
PLC 写 40001=1（扫码请求）
   ▼  收到请求即清空窗口图 + 标题栏计数清零——扫码=新检测件到位
序列号框跳出条码（没扫到就点【人工补录】手输，或扫码枪异常弹窗提醒）
   ▼  SN 到位，PLC 写 40002/40003=点位号（相机拍照请求）
按"型号 + 点位"查程序表 → 发 PW,nnn 切相机程序 → 发 T2 拍照 + 读 OK/NG
   ▼  判定一出结果立刻写回 PLC（40005/40006=1 OK / 2 NG / 3 点位禁用跳过），PLC 不等取图
并行异步：相机 FTP 推图 → 上位机取最新 jpeg+iv4p → 归档 + 删源 → 窗口矩阵显示
   ▼  等 PLC 复位请求 → 上位机复位结果 → 进入下一件（下一件，图片计数自动清零重来）
```

三拍握手（PLC 主站 ↔ 上位机从站，一进一出对账，防残值误当新结果）：

```
 PLC（主站，汇川）                     上位机（从站，本程序 502 端口）
     │ ① 写请求 ≠ 0                        │
     ├─ 40001 扫码 / 40002/40003 相机 ────→ ├ 读到请求，开工
     │                                      │ 扫码 / 切程序 / 拍照 / 判定
     │ ② 读结果                             │ ④ 复位结果 = 0
     ◀── 40004 扫码 / 40005/40006 相机 ─────┤
     │    （1=OK  2=NG  3=点位禁用跳过）      │
     │ ③ 读到结果后复位请求 = 0              │
     ├──────────────────────────────────→  │ 看到请求清零 → 复位结果 → 下一拍
```

混进 NG 长这样——第 4、5 格红徽标，标题栏 NG: 2，操作员照着红格里那张图处置：

<img width="860" alt="混有 NG：总数 5、OK 3、NG 2（演示数据）" src="docs/images/main_ng.png" />

## 软件架构

工程按"界面 → 业务编排 → 通讯 → 存储"四层划分，层层单向依赖：

```
┌───────────────────────────────────────────────────────────────┐
│ 界面层    Views/ Controls/                                     │
│   MainForm                主窗体：标题栏 + 窗口矩阵 + 事件接线     │
│   SettingsForm            系统配置（管理员）                     │
│   WindowPointForm         窗口↔点位 + 点位→相机程序 可视化配置     │
│   DirTreeEditForm         存图目录结构可视化配置                 │
│   ModelIndexEditForm      型号↔PLC 序号配置                     │
│   LoginForm               账号登录 + 改密码 + 会话保持           │
│   DeveloperModeForm       软件调试：通讯验证 + 账号管理              │
│   UserManagerForm         用户管理（新增/重置/删除账号）          │
│   CameraDisplayControl    单窗口控件：显示图 + OK/NG 徽标          │
├───────────────────────────────────────────────────────────────┤
│ 业务编排  Services/                                             │
│   ProductionCoordinator   生产流程大脑（三通道状态机，核心）        │
│   ConnectionMonitor       后台心跳 + 断线自动重连 + 边沿日志        │
├───────────────────────────────────────────────────────────────┤
│ 通讯    Services/                                               │
│   PlcService              Modbus TCP 从站（请求/结果握手）         │
│   KeyenceIV4Camera        相机 TCP 触发 + 读判定 + FTP 取图         │
│   ScannerTcp/SerialService 扫码枪 TCP/串口，连上发 LON + 收码       │
│   MesService              扫码 SN 后台上传 MES（可选，默认关）       │
│   S7RelayService          S7-300 中转：SN/判定/心跳写 DB1 给 MES 读  │
├───────────────────────────────────────────────────────────────┤
│ 存储    Utils/ Models/                                          │
│   ConfigStore             appconfig.json 读写 + 旧配置自动补齐     │
│   ImageStore              监听 FTP 新图、归档双格式、定期清理过期    │
│   SecurityUtil            密码 SHA-256 哈希 + 记住密码 DPAPI        │
│   LicenseRuntime          软件授权唯一入口（ECDsa 签名 / 设备码）    │
│   ReportService           本地数据报表（SQLite，件级+点位级）        │
│   SimpleXlsxWriter        报表导出 Excel（零依赖 .xlsx 生成）        │
│   AppConfig               全部可配置项模型                        │
└───────────────────────────────────────────────────────────────┘
```

通讯层坚持一条铁律（曾为此冻过整窗界面）：**UI 线程不做网络 IO**——轮询/连接/读写 PLC 与相机
一律后台线程 + 强制超时 + 完成后回 UI 刷新，拨了不可达的 IP 界面也不卡。

## 现场设备对表

生产现场的接线关系（默认值，都可在【设置】→【系统配置】里改）：

```
                         生产现场（19.87.6.x 网段）
   汇川 PLC ──────Modbus TCP──▶ 上位机 [监听 0.0.0.0:502，从站]
                                     ▲   ▲        │
       上位机连相机/枪（主动）──────────┤   │
                                     │   │ 相机拍照后把图 FTP 推到上位机目录
   上相机 19.87.6.213 ◀──TCP 触发────┤   │  ─────────► D:\IV存图\2
   下相机 19.87.6.212 ◀──TCP 触发────┤   │  ─────────► D:\IV存图\1
   扫码枪 19.87.6.100:9004 ◀─TCP─────┘   （上位机监听落盘目录取图，无需装 FTP 服务器）
```

| 设备 | 地址 | 关键点 |
| --- | --- | --- |
| 汇川 PLC（主站） | 由 PLC 主动连上位机 502 | 上位机只监听，不主动连 PLC |
| 上相机（基恩士 IV4） | `19.87.6.213:8500` | 真编号 **cameraId=2**，拍照推图到 `D:\IV存图\2`；PLC 通道 40002/40005 |
| 下相机（基恩士 IV4） | `19.87.6.212:8500` | 真编号 **cameraId=1**，拍照推图到 `D:\IV存图\1`；PLC 通道 40003/40006 |
| 扫码枪（基恩士 SR） | `19.87.6.100:9004` | TCP 无协议，连上后发 `LON` 开始读码；串口枪可选（默认 COM3/115200/1/None） |

⚠️ 上/下相机的 **IP 与 FTP 目录是"安装位置相反配对"**：上相机（装在上面那台）真编号是 2、
推图到 `\2`。IP/编号/目录在 `CameraConfig.DefaultCameras()` 与 `appconfig.json` 的 `cameras` 段
两处唯一维护，改动只动这两处。

## 型号与窗口矩阵

窗口总数、铺排、每台相机"点位→程序号"表全部**按产品型号走**（默认 U171、Z121，可加新型号）：

| 型号 | 上相机点位 | 下相机点位 | 自适应铺排 |
| --- | --- | --- | --- |
| U171（默认型号） | 1~17 | 1~4 | 3×7=21 格（列最多 7、行列和最小优先） |
| Z121 | 1~18 | 1~3 | 3×7=21 格（同上） |

- **切换型号**：主界面标题栏型号下拉直切——写盘 + 窗口矩阵按新型号点位表重排 + 立即下发 PLC
  （40007 序号 + 40008~40012 型号 ASCII），设备连接一路复用不断开；**换型不用重启**。
- **窗口↔点位映射**：默认"前上相机后下相机"铺排；在【窗口/点位配置…】里可**编辑点位 / 交换位置 /
  恢复默认**，结果按型号存 `display.windowPointMaps`；被禁用的点位跟着窗口走（交换时禁用标志一起搬）。
- **存图点位 = 相机点位号**（不是窗口序号）：上下相机点位号各自从 1 起会重复，靠存图目录里的
  `{相机}` 层隔开。

## 可配置项

全部参数集中在 `Config/appconfig.json`（首次启动自动按默认值生成，小驼峰/kebab 命名）：

```
appconfig.json 顶层结构
├── productModel      当前运营型号（默认 "U171"）
├── productModels     全部型号候选（默认 ["U171","Z121"]）
├── language          界面语言（默认 "zh-CN"，可选 "en-US"）
├── theme             界面主题（默认 "Light"，可选 "Dark" 深色）
├── cameras[]         相机表（每台：IP/端口/编号/FTP 目录/PLC 通道/点位程序表）
├── plc{}             从站监听 + 寄存器地址 + 型号→PLC 序号映射
├── display{}         显示矩阵行列/自适应开关/OK NG 颜色与显隐开关
├── image{}           存图根目录/目录层级/保留天数/时间戳开关
├── scanners[]        扫码枪表（TCP 与串口各自独立成行）
├── sn{}              扫码 SN 去向（三选一：Off 默认不写汇川 / Plc / Mes）
├── s7Relay{}         S7-300 / MES 中转（IP/Rack/Slot/DB/6 个偏移/周期）
├── report{}          本地数据报表（是否启用/库路径/保留天数/显示上限）
└── security{}        账号开关 + 会话超时（账号表在 Config\Users.ini）
```

更换现场配置优先走【设置】→【系统配置】界面（保存即热生效，改配置免重启），不手改 json。

### 相机（cameras[]）

`cameras` 是数组，每台相机一条。一台相机 = 一个 FTP 目录，所有点位图混放；拍照由
**PLC 请求点位号 → 按"型号+点位"查程序表 → PW 切程序 → T2 拍照** 完成。上位机取图
**事件路径优先**（相机推图触发文件事件的路径直接用，外源高频推图不会串到别的枪），
配对失败回退扫目录取"修改时间最新"的一对（文件名不保证固定编号），归档后**删除 FTP 源文件**（中转即删）。

| 字段 | 默认（上相机 \| 下相机） | 白话说明 |
| --- | --- | --- |
| `name` | 上相机 \| 下相机 | 显示名，也当 `{相机}` 目录层名 |
| `cameraId` | 2 \| 1 | 相机真编号 = 存图目录号，窗口↔点位反查的关联键 |
| `ipAddress` | 19.87.6.213 \| 19.87.6.212 | TCP 触发 IP |
| `commandPort` | 8500 | 触发指令端口 |
| `ftpUploadDir` | D:\IV存图\2 \| D:\IV存图\1 | 相机 FTP 推图的落盘目录，上位机监听它取图 |
| `plcRequestAddress` | 2 \| 3 | 该相机拍照请求寄存器（协议号 = 值 + 40000，即 40002/40003） |
| `plcResultAddress` | 5 \| 6 | 结果寄存器（协议 40005/40006）；**0 = 未配置通道、不参与轮询** |
| `triggerCommand` | T1 | 仅触发拍照，不读判定 |
| `triggerAndReadCommand` | T2 | 触发 + 读判定（主用） |
| `readResultCommand` | RT | 单独读判定值 |
| `outputFormat` | 空 | `OF,nn` 输出格式，恰好 2 位数字，配错会让该相机触发失败 |
| `imageWaitMs` | 10000 | 发完 T2 后等 FTP 图的最长时间 |
| `timeoutMs` / `responseTimeoutMs` | 3000 / 5000 | 指令收发超时 |
| `stationPrograms` / `modelStationPrograms` | 见下 | 点位→相机程序号映射表 |

**点位→程序号映射（每种产品型号一张表）**：两台相机分工拍各自动点位，且各相机程序库互相独立、
同一台相机在不同型号下映射也不同，所以按 **相机 + 型号** 分表：

```
modelStationPrograms:
  [{ modelName: "U171", programs: [{ stationNo: 1, programNo: 0 }, …] },   ← 上/下相机各一张
   { modelName: "Z121", programs: [{ stationNo: 1, programNo: 13 }, …] }]
```

触发前按本轮点位查表：命中先发 `PW,nnn` 切到该程序再 `T2`（程序号 0~127 合法；
相邻点位同程序会自动跳过重发）；**未命中不切**，保持相机当前程序。配置入口在【窗口/点位配置…】。

### PLC 通讯（plc{}）

上位机是 **Modbus TCP 从站**，监听本机端口等 PLC 主站连入。寄存器表（配置里填 = **DataStore 索引**，
协议号 = 索引 + 40000，如协议 40002 就填 2）：

| 寄存器 | 方向 | 含义 | 取值 |
| --- | --- | --- | --- |
| 40001 | PLC→上位机 | 扫码请求 | 1=请求扫码、0=无 |
| 40002 / 40003 | PLC→上位机 | 上/下相机拍照请求 | 1~255 = 点位号 |
| 40004 | 上位机→PLC | 扫码结果 | 0=复位、1=OK、2=NG（PLC 拿到 2 死等人工补录，补录后上位机改写成 1） |
| 40005 / 40006 | 上位机→PLC | 上/下相机结果 | 1=OK、2=NG、**3=点位禁用跳过** |
| 40007 | 上位机→PLC | 型号序号 | 查 `plc.modelIndexes`，默认 Z121=1、U171=2 |
| 40008~40012 | 上位机→PLC | 型号 ASCII 字符串 | 每寄存器 2 字符、高字节在前、最多 10 字符 |
| 40013~40024 | 上位机→PLC | 扫码 SN 序列号 | ASCII 编码同型号字符串（24 字符）；扫码 OK/人工补录=本件 SN，失败/超时/上电=全 0；PLC 在读到 40004=1 后读取。写不写本区受 `sn.target` 控制（**默认 Plc=写**；Mes 目标时不写，见下节） |

关键字段：`ipAddress`（监听 IP，`0.0.0.0`=所有网卡）、`port`（502）、`unitId`（1，需与 PLC 主站一致）、
`scanRequestAddress`/`scanResultAddress`（默认 1/4）、`productModelIndexAddress`（7）/
`productModelAddress`（8）/`productModelLen`（5）、`modelIndexes`（型号→序号映射）、
`scanSerialNumberAddress`（13）/`scanSerialNumberLen`（12 寄存器 = 24 字符）。

几个重要的行为约定：

- **上电初始化复位**：从站一建站成功，先把 40004~40006 结果寄存器 + SN 区全写 0，防断电重启残留旧值被当新结果。
- **PLC 写请求后必须保持该值**，直到读到对应结果≠0 才清零；"写入请求后立刻清零"（脉冲式请求）会碰运气丢失触发点位。
- **相机结果"判定即写"**：判定一出马上写 40005/40006，**不等** FTP 取图归档；图缺失只影响显示和存图，判定不回退。
- **通道释放闸门**：相机通道等"PLC 已复位请求 **且** 拍照任务完全结束"才释放，防止下一拍并发取图混图。

### SN 去向（sn{}，三选一，V2.18.0 起默认 Off 不写汇川）

扫码 SN 的去向由配置变量三选一（**设置页有入口**：【设置】→【系统配置】→PLC 区行尾"SN 传往"下拉 +
显示窗口行尾"MES 地址"框；也可直接手改 `Config\appconfig.json`，保存/重启生效）：

| 字段 | 默认 | 白话说明 |
| --- | --- | --- |
| `target` | `Off` | `Off`=**既不写汇川 SN 区也不上传 MES**（V2.18.0 起默认：SN 改由 S7-300 中转交给 MES）；`Plc`=写汇川 SN 寄存器区（40013~40024，PLC 读到 40004=1 后读本区即得本件条码）；`Mes`=SN 不写 PLC、后台 HTTP POST 给 MES。非法值自动回落 `Off` |
| `mesUrl` | 空 | MES 接收 SN 的完整 URL（http/https），仅 `Mes` 时生效；留空时 SN 不上传并日志 WARN（每进程一次） |
| `mesTimeoutMs` | 3000 | MES 上传超时。上传走后台线程，**不占用 PLC 握手节拍** |

- **上报内容**：`Plc` 目标下 SN 写 PLC 的 `40013~40024`（ASCII，24 字符，每寄存器 2 字符高字节在前、
  `0x00` 结束；扫码 OK/人工补录写本件 SN，失败/超时整区清 0）；`Mes` 目标下改为 HTTP POST JSON
  `{"sn":"…","model":"…","time":"…"}`（通用占位格式，客户 MES 协议定稿后只需按
  `docs/MES对接说明.md` §5 调整报文，配置不变）；成功/失败只记日志不重试（MES 是对账数据，
  PLC 流程不依赖它）。
- **握手不受影响**：无论 `target` 配什么，40004 结果 1/2 与人工补录流程完全不变。
- **V2.18.0 变更**：用户明确要求"去掉向汇川 PLC 写入 SN 的逻辑"（现场 SN 改由 S7-300 中转给 MES），
  故默认改为 `Off`；**写汇川的代码保留未删**，把 `target` 显式配成 `Plc` 即可恢复。
  无论 `target` 是什么，SN 都会交给 S7 中转服务（见下节）。
- **界面入口（V2.18.0 扩为 3 项）**：系统配置窗体（管理员登录后可进）→ PLC 区行尾"SN 传往"下拉
  （`不写汇川（走 S7 中转）` / `写 PLC 寄存器` / `上传 MES`）、显示窗口行尾"MES 地址"框。
  仅选【上传 MES】时地址框可编辑，其余自动置灰（三者互斥）；点【保存】即写盘并热生效
  （协调器与 MES/S7 服务重建，**无需重启**）。

### S7-300 / MES 协议中转（s7Relay{}，V2.18.0）

现场主控 PLC 是汇川、客户 MES 只提供西门子/三菱驱动，故加一台 S7-300 做**协议中转站**：
`汇川 → 上位机 → S7-300(DB1) → MES`。**S7-300 不参与生产控制**，上位机写它不影响产线运行。
施工依据见 `docs/S7-300_MES中转_上位机二次开发指南.md`。

**配置入口**：【设置】→【系统配置】→ PLC 区【S7 中转配置…】按钮（按钮悬停显示当前配置摘要）。

- **通讯底层（V2.18.2）**：`HslCommunication.Profinet.Siemens.SiemensS7Net`（`SiemensPLCS.S300`），
  连接/读写超时取 `timeoutMs`（默认 3000ms，**真实 TCP 连接超时**，不会像旧库那样卡十几秒）；
  HSL 商业授权文件 `hsl.dat` 放 exe 同目录（不入库，混淆发布脚本自动带上；缺失时 HSL 受限流运行，
  程序仍能启动）。

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `enabled` | true | 是否启用；关掉则完全不建连（现场没 S7 的机器关掉，避免日志刷"连不上"） |
| `ipAddress` | `19.87.6.50` | S7-300 地址（走路由器时填 `192.168.115.218`） |
| `cpuType` | `S7300` | CPU 类型（S7300/S7400/S71200/S71500/S7200） |
| `rack` / `slot` | 0 / **2** | **S7-300 的 CPU 固定在 2 号槽**，填 1 会报 Configuration Error |
| `dataBlock` | 1 | DB 块号，结构必须是 `Array[0..8431] of Byte`（8432 字节） |
| `timeoutMs` | 3000 | 连接与读写超时 |
| `writeIntervalMs` | 200 | 后台写入周期（建议 200~500；业务只更新缓存，写失败不影响生产） |
| `heartbeatIntervalMs` | 1000 | `PLC_heartbit` 翻转周期 |
| `boolByteOffset` | 4200 | **4 个布尔共享的字节偏移（V2.18.7 实测口径：MES 的 `D4200` = `DB1.DBB4200`，不是字索引 8400）** |
| `plcHeartbeatBit` | 0 | PLC_heartbit（MES `D4200.0`），按位写、只改这一位 |
| `mesHeartbeatBit` | 1 | MES_heartbit（MES `D4200.1`）——**只读**，MES 写 |
| `readReadyBit` | 2 | READY（MES `D4200.2`） |
| `readCompleteBit` | 3 | COMPLETE（MES `D4200.3`）——**只读**，MES 写 |
| `barcodeOffset` | 4204 | BARCODE（`D4204`，**S7 `String[18]`**，**2 字节头 + 18 字符 = 20 字节**，占 `DBB4204~4223`） |
| `resultOffset` | 4224 | RESULT（**V2.18.8 客户确认后移到 `D4224`**，REAL 4 字节大端：OK=1.0 / NG=2.0 / 未出=0.0；原 4214 与条码区重叠） |
| `barcodeMaxChars` | 18 | 条码**字符容量** = MES 点表 `String[18]` 的 N（纯 ASCII 一字符一字节）；实际写入 = `2 + N = 20` 字节，`[0]=maxLen(N)`、`[1]=actLen(实际长度)`、`[2..]` 字符不足补 0、超长截断并记 WARN。`barcodeOffset + 2 + barcodeMaxChars` 必须 ≤ `resultOffset`（配置窗有重叠校验） |
| `resultMode` | `Aggregate` | **结果发送粒度（V2.18.1）**：`Aggregate`=整件汇总（所有点位拍完只发一条，任一点位 NG 则整件 NG，**NG 优先**）；`PerStation`=分点位（每个点位立即发一条，同 SN 多条、后写覆盖前写）。非法值归一成 `Aggregate` |
| `aggregateIdleMs` | 300000 | **超长兜底（V2.18.1 引入；V2.18.5 默认 3000→300000=5 分钟）**，仅 `Aggregate` 生效。正常结算靠"应检点位集合全部到齐"，本值只是最后一道自愈（这一件彻底没人管了也保证 MES 能收到）。**不要调小**：现场暂停时 PLC 不发点位，短超时会把"只拍了前几个点位"的结果提前发出去 |
| `verboseLog` | false | **逐信号详细写入日志（V2.18.4）**：勾选后每次心跳/Read_ready/条码/判定写入都记日志（含原始字节，约 1 条/秒）。默认关闭避免刷屏，只在现场排查"MES 收不到 SN/判定"时短时打开 |
| `clearOnNewPiece` | true | **新件清零（V2.18.11，仅 `Aggregate` 生效）**：新件扫码拿到 SN 后，由后台写线程在"待发送队列为空 + MES 未取走上一件（READY=0）+ 本件未结算"的安全窗口，把 DB1 写成**本件 SN + Result=0（未出）**、**不置 READY**——避免新件检测期间现场看到上一件的旧结论误判。本件一结算标志即作废；队列有待发件/MES 未取走时自动跳过。MES 若不按 READY 握手、持续轮询 DB1 数据可关掉 |

- **数据口径（V2.18.9 点表定稿）**：Barcord = 本件扫码 SN，按 **S7 `String[18]`** 写
  （`DBB4204~4223`，**带 2 字节头**：`[0]=maxLen=18`、`[1]=actLen=实际字符数`、`[2..]` ASCII，
  不足补 `0x00`、超 18 位截断）；
  Result = 判定码按 `REAL` 写（`DBB4224~4227`，大端 4 字节浮点）：
  **OK=1.0 → `3F 80 00 00`、NG=2.0 → `40 00 00 00`、未出=0.0 → `00 00 00 00`**
  （语义与汇川结果寄存器 40004/40005/40006 的 1=OK / 2=NG 一致，只是 S7 侧用浮点表示）。
- **结果粒度二选一（V2.18.1，现场按 MES 统计口径选）**：
  - **整件汇总 `Aggregate`（默认）**：一件产品一条记录。协调器逐点位跑，S7 侧按
    **"应检点位集合全部到齐"** 结算（V2.18.5）；**任一点位 NG 则整件 NG**（NG 优先，后续 OK 不会抹掉）。
    MES 良率统计准确，且比逐点位发**减少**了写入与握手轮次。
  - **分点位 `PerStation`**：每个点位判定完立即发一条。⚠️ MES 点表里 Result 只有一个 REAL、
    **没有"点位"维度**，所以 MES 只能看到"最后写进去的那个点位"——中间点位的 NG 会被后续 OK 覆盖。
    需要逐点位留痕必须由 MES 方扩展点表（每点位一个 Result 地址），光靠上位机改不了。
- **整件结算规则（V2.18.5）**：应检点位 = 当前型号窗口↔点位映射里 **"有点位且窗口启用"** 的
  `(相机ID, 点位号)` 集合（空窗口/禁用点位不计）。集合到齐立即结算；重复上报自动去重；
  **下一件开始**时上一批没拍完也按已攒结果结算；**同 SN 重新扫码 = 重做**（上一批作废、重新累计）；
  失败点位（切程序/T2/取图失败）按 NG 计入；已结算后晚到的点位不再改写结论。
  结算结果进待发送队列逐件发（等 MES 回 `COMPLETE` 或 15s 超时才发下一件），新件不会覆盖上一件。
  现场遇"某点位永远不来"、或测试只拍几个点位就要出结果时，点主界面标题栏**【结算本件】按钮**
  （V2.18.12 从下拉菜单移出改常驻；点击立即结算，不弹确认/结果框，结果见左下状态栏与日志）。
- **Boolean 写法（V2.18.7 改按位）**：4 个布尔**共享 `DBB4200` 的 4 个位**（`D4200.0~.3`），
  上位机只写自己那两位（`D4200.0` 心跳、`D4200.2` READY），**绝不整字节覆盖**——否则每次心跳都会
  把 MES 写的 `MES_heartbit`/`COMPLETE` 抹掉。写位走 S7 位地址 `DB1.4200.n`；
  CPU 不支持位写时自动降级为"读 1 字节 → 改位 → 写回"（只告警一次）。
- **地址语义已实测（V2.18.7）**：MES 点表的 `D4200` 就是 `DB1.DBB4200`（**字节偏移**，不是字索引 8400）；
  `D4204` = 条码、`D4224` = 判定（V2.18.8 定址、V2.18.9 条码类型定稿）。旧配置里 ≥8000 的偏移（字索引时代的值）加载时自动拉回 4204/4224；
  `resultOffset` 若落在条码区内（如旧默认 4214）也会自动后移到 4224。
  ✅ Barcord（`String[18]` 占 `4204~4223`，含 2 字节头）与 Result（`4224~4227`）**零重叠**，客户已确认该地址分配。
- **握手**：新数据先落 DB1 → 置 `READY=1` → MES 读完后写 `COMPLETE=1` → 上位机清 `READY`；
  另有 15 秒超时兜底（MES 停机时强制清，防后续件全卡住）。
- **日志可追溯（V2.18.4）**：常态每件至少留三条——`收到本件 SN=…`、`已写 DB1 并置 Read_ready`
  （带 SN/判定/三个偏移地址）、`MES 已回 COMPLETE`（带 SN/判定）；写入失败日志带
  "信号名 + DBB 偏移 + 原始字节"（如 `Result 写入失败（DB1.DBB4224，字节 3F 80 00 00）`），
  拿到日志即可区分地址填错 / 值不对 / 网络不通。逐信号明细由 `verboseLog` 控制。
- **开工提醒**：现场残留的旧值必须清零（MES 正在轮询，会当成真实数据）。
  **V2.18.11 起软件自动做**：新件扫码拿到 SN 后，后台写线程会在安全窗口把 DB1 换成"本件 SN + Result=0（未出）"
  （`clearOnNewPiece`，默认开、仅 `Aggregate`），新件检测期间不会再显示上一件的结论；启动瞬间（尚未扫码）
  若 DB1 仍有上次断电前的旧值，仍建议开工前在开发者模式里手动清一次。
- ⚠️ **旧配置不会自动改方向**：默认值只对"没有 `sn` 段的配置"生效。现场机器若
  `Config\appconfig.json` 里**显式写着 `"target": "Plc"`**（V2.17.3 期间保存过的），
  升级后仍会继续写汇川 SN 区——需在【设置】→【系统配置】→"SN 传往"选【不写汇川（走 S7 中转）】保存，
  或把 `sn.target` 改成 `"Off"`（或删掉整个 `sn` 段）后重启。

### 现场联调：开发者模式【西门子 PLC（MES 中转）】页（V2.18.6 引入 / V2.18.7 改按位）

不用改代码、不用等节拍，**单点发信号**确认 MES 侧能否读到。入口：主界面【登录】登录开发者账号
（默认 `dev`/`dev123`）→ 【设置 ▾】→【软件调试】进开发者模式窗体顶部 Tab 切到【西门子 PLC（MES 中转）】。

| 区域 | 能做什么 |
| --- | --- |
| 连接状态 | 状态灯 + 配置摘要（IP / Rack/Slot / DB / 周期 / 结果模式 / 待发送件数 / 最近错误）；【立即连接/重连】立即试一次（跳过退避） |
| 预置信号 | 指南 4.2 的 6 个信号（PLC_heartbeat / MES_heartbeat / Read_ready / Read_compl / Barcord / Result），每行可【读取】【发送】，或一次【读取全部信号】。**布尔按位写**（只改 `D4200.n` 那一位），发送后自动读回并显示"位值 + 整字节" |
| 心跳测试 | 【开始心跳翻转】每秒翻转 `PLC_heartbeat`（`DB1.DBX4200.0`，持续翻转法，指南 8.2.3）；开始自动暂停后台写入，停止时清零 |
| 手动地址 | 任意 DBB 偏移 + 十六进制字节（`01 00` / `0100` / `0x01,0x02`），默认偏移 **4200**，用于验证地址语义或自定义点 |
| 暂停后台写入 | 勾选后正式写线程不再写心跳/READY/条码/判定，手发信号不会被下一周期覆盖；SN/判定仍进队列不丢件；**关闭窗体自动恢复** |

- **写入值规则**：布尔填 `1`/`0`（**只改自己那一位**，不会动同字节里 MES 的位）；Result 填 `1`=OK、`2`=NG；
  Barcord 填条码文本（按 **S7 `String[18]`** 写：自动带 `maxLen/actLen` 2 字节头，共 20 字节；
  超过 18 字符截断并记 WARN，不会压到 Result）。
- **为什么先暂停后台写入**：正式写线程每 200ms 重写心跳与队列，不暂停的话手发值立刻被覆盖。
- **MES_heartbeat / Read_compl 是 MES 写的点**：测试页只读观察；写它们只用于验证地址语义，验证完请清零。
- 测试页读写走**同一个 `S7RelayService` 实例**（同一连接/同一把锁/同一失败退避链），不新建连接，
  所以看到的现象就是正式生产会发生的现象。

### 本地数据报表（report{}，V2.18.2）

客户 MES 点表固定，只收"SN + 整件总结果"（Result 一个 REAL，没有点位维度）。现场判 NG 时
光看 MES 一条记录无法定位"哪台相机、哪个点位、切了哪个程序、图在哪"。本机 SQLite 按
**件 + 点位** 两级记录，主界面【设置】→【数据报表…】可查、可导出，**纯本地、不参与生产流程**。

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `enabled` | true | 是否启用；关掉则不进库（不建库、不影响生产） |
| `dbPath` | `Config/report.db` | 库文件路径，相对 exe 目录；也可填绝对路径 |
| `keepDays` | 90 | 保留天数，0 = 永不清理；启动 30 秒后首次、之后每天删一次过期记录 |
| `maxRows` | 5000 | 报表窗口单次查询最多显示件数（1~50000，硬顶 50000）；0/负数按 5000、超大钳 50000。**达到上限时状态栏提示缩小时间范围或按 SN 查询，导出只导出当前这批并明确告知"仅当前 N 件"** |

- **件级（`piece_report`）**：开始/结束时间、SN、型号、**上相机结果 / 下相机结果 / 总结果**、
  点位数、OK 数、NG 数、耗时。结果编码与 PLC/MES 一致：0=无、1=OK、2=NG。
- **点位级（`station_report`）**：所在件、SN、相机、点位、程序号、结果、耗时、
  **归档图片路径**、时间。
- **件边界** = 一次 PLC 扫码请求（与 S7 汇总的"整件"同口径）；人工补录 SN 会更新到当前件。
- **性能**：所有写入只入队（微秒级），由 `KxSqliteStore` 唯一写线程批量事务落库（WAL）；
  查询/导出全在后台线程，**报表故障不影响拍照与 PLC 握手**。
- **窗口（V2.18.3 改版）**：无边框 + 自定义蓝色菜单栏（图标/标题/副标题 + 右上角最小化/最大化/关闭，
  可拖动、双击最大化）；按时间范围 + SN 关键字查件级；选中件自动带出点位明细；OK 绿 / NG 红；
  **双击明细行打开归档图片**；**【导出 Excel】生成 `.xlsx` 两张表**（件级 + 点位明细，表头加粗、
  冻结首行、列宽已调），生成器 `Utils/SimpleXlsxWriter.cs` 为零依赖手写 OOXML；数据多时右侧有滚动滑块。
- **部署依赖**：`System.Data.SQLite.dll` + `x64\x86\SQLite.Interop.dll`（exe 目录下两个子目录），
  发布脚本已自动带。
- 报表库文件不入库（`.gitignore` 已排除 `Config/*.db*`）。

### 界面语言与主题（language / theme）

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `language` | `zh-CN` | `zh-CN`=中文 / `en-US`=English。主界面标题栏【设置】下拉菜单切换，**点击即切即存**（热切换免重启）；仅界面文字翻译，日志保持中文 |
| `theme` | `Light` | `Light`=浅色 / `Dark`=深色。同在【设置】下拉菜单，全界面立即换肤免重启；OK 绿/NG 红/PLC 灯等语义色两主题不变 |

### 显示窗口（display{}）

窗口数量默认"**自适应**"铺排（勾选后行列输入框置灰，按当前型号点位表计算；不勾则手填行×列、
自动补行，放不下的多出格 = 空窗口）。自适应规则：列最多 7、取"行列和最小、并列列多者优先"
（21 点位 → 3×7）。U171/Z121 都是 21 点位 → 正好 3×7 占满无空窗。

| 开关字段 | 默认 | 效果 |
| --- | --- | --- |
| `autoFit` | true | 行列是否自动铺排 |
| `rows` / `columns` | 4 / 7 | 非自适应下的手填行列（用时才生效） |
| `okColorName` / `ngColorName` | Green / Red | **OK=绿、NG=红**（现场习惯，可改；配错名回默认色不隐身） |
| `windowOkNgVisible` | true | 窗口右下角 OK/NG 徽标——开着就显示，未判定默认绿 OK、拿到判定按结果变色 |
| `windowIndexVisible` | true | 窗口左上角编号 |
| `windowToolTipVisible` | true | 悬停"双击放大/还原"气泡 |
| `titleOkNgHighlight` | true | 标题栏 OK/NG 计数用实心色块高亮 |
| `showProductModel` / `showSerialNumber` / `showTotalCount` / `showOkCount` / `showNgCount` | true | 标题栏各项显隐 |
| `showSettingsButton` | true | 【设置】下拉里是否显示【系统配置】项（生产现场可关防误改；还要求账号权限 ≥ 普通账号，见用户系统）；**【设置】按钮本身永不隐藏**，否则进不去语言/主题/授权 |

### 图像归档（image{}）

相机拍照 = jpeg + iv4p 两个文件（iv4p 是基恩士私有复盘格式，原样归档）。取到最新一对就归档：
**源文件名 + "_" + 时间戳**（如 `0084.jpeg → 0084_20260814_164022_461.jpeg`，防重复覆盖），
随后删掉 FTP 源文件。

```
E:\Images\                        ← saveRootDir（存图根目录）
└── 2026.08.20\                   ← {年月日}（一个整体目录名，点分隔；不是年/月/日三层）
    └── SN-0001\                  ← {SN}
        ├── 上相机\               ← {相机}（把两台相机隔开，防点位号重复互相覆盖）
        │   └── OK\               ← {OKNG}（按判定分到 OK/NG 两个并列目录）
        │       └── 0084_20260814_164022_461.jpeg  +  同名 .iv4p
        └── 下相机\
            └── NG\
```

- `subDirs`：目录层级列表，**每级只能是一层名字/规则**（`{年月日}`/`{SN}`/`{相机}`/`{OKNG}`）；
  把整条路径粘成一级的老坏配置，加载时自动拆层修复。
- `keepDays`：存图保留天数（默认 30，**0 = 不自动清理**）；后台每天清一次过期目录，只动保存根目录
  过期目录，**绝不动相机 FTP 取图目录**；根目录误配成盘符根（如 `E:\`）时自动放弃防误删整盘。
- `fileTimestampSuffix`：归档文件名是否带时间戳后缀（默认 true）。
- FTP 取图目录由**相机侧配置推图**（基恩士工程师在 IV Navigator 里配），上位机只监听落盘目录，
  **不用装任何 FTP 服务器**；图不到先查相机侧推图配置。

### 扫码枪（scanners[]）

支持多台扫码枪，**TCP**（默认，基恩士 SR TCP/IP 无协议）与**串口**两种，设置页两张表分开配。
任何一台扫到码都更新当前序列号；漏读/没枪时点标题栏【人工补录】手动输入。

| 字段（TCP 行） | 默认 | 说明 |
| --- | --- | --- |
| `enabled` | true | 是否启用 |
| `ipAddress` / `port` | 19.87.6.100 / 9004 | TCP 地址 |
| `triggerCommand` | LON | 连上/重连后自动发一条该指令才开始读码，发时自动补 `\r\n`；留空=不发送（枪设成上电自动读码） |
| `ignoreScanTexts` | ERROR,ERR,NG,NOREAD | 读码失败文本过滤名单：扫码枪读码失败会把错误字符串当"条码"推送，命中名单不当序列号处理，并**自动重发 LON 重试最多 3 次（间隔 1.5s）**；重试耗尽才把扫码结果写 2 通知 PLC（PLC 死等人工补录，补录后覆盖成 1）。瞬时读码失败可自愈。逗号分隔、忽略大小写，`*` 结尾按前缀匹配不误伤同前缀真码。留空=不过滤 |

| 字段（串口行） | 默认 | 说明 |
| --- | --- | --- |
| `portName` / `baudRate` | COM3 / 115200 | 串口号 / 波特率 |
| `stopBits` | "1" | 停止位，存字符串 `"1"`/`"15"`/`"2"` |
| `parity` | None | 校验位，存枚举名 `None/Odd/Even/Mark/Space` |
| `ignoreScanTexts` | ERROR,ERR,NG,NOREAD | 同 TCP 行的过滤名单 |

`mode` 缺省一律按 `"Tcp"`（现场就是 TCP 枪）；`scanners` 段为空时启动自动补一台启用 TCP 枪
（19.87.6.100:9004/LON）——**排查"网络通但程序不连枪"先看 `scanners` 是否为空**。

### 账号与安全（security{} + Config\Users.ini，V2.18.16 正式用户系统）

**账号表独立存放**：`Config\Users.ini`（运行时生成、已 gitignore）是账号的唯一事实来源 ——
`[Accounts] Count=N` + 每账号 `AccountN.Name/Hash/Role`；`appconfig.json` 的 `security` 段只保留
开关与超时。**首次启动自动播种**：把旧配置里的 `adminUser/AdminPasswordHash`、
`devUser/DevPasswordHash` 搬进账号表 —— **现场改过的旧密码升级后照常可登录**，之后改密码只动 `Users.ini`。

| 角色 | 内置账号 | 权限 |
| --- | --- | --- |
| `dev` | `dev` | 开发者：系统配置 + **软件调试**（【设置】下拉，进开发者模式窗体）+ **用户管理**（增删账号 / 重置任意密码） |
| `user` | — | 普通账号：可登录、可进系统配置（自定义账号一律此角色） |
| `operator` | `Operator` | 操作员：只能登录标识身份，不进配置 |

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `adminEnabled` | true | 【设置】→【系统配置】是否需要登录（生产建议开，防误改配置） |
| `sessionTimeoutMinutes` | 30 | 登录会话空闲超时（分钟）；**0 = 本次运行不过期**。会话只存内存，重启必须重新登录 |
| 记住密码 | — | 勾选后用 Windows DPAPI 加密存 `%LOCALAPPDATA%\IrisVision\`（绑定本机用户，拷走无效）；每个账号一个文件，登录任一账号会清掉**另一角色**的记住文件，防跨角色免密残留 |

- **登录入口**：标题栏【登录】按钮。未登录点击弹登录框；已登录显示账号名（超 6 字符截断加 …），
  点击弹小菜单（切换账号 / 用户管理〔仅开发者〕/ 退出登录）。
- **【设置】菜单按权限出项（V2.18.19）**：【系统配置】普通账号/开发者且会话有效时出现（未启用登录校验时
  按旧行为恒开），点击**直接弹系统配置窗体**；【软件调试】**只认开发者角色、不看登录校验开关**——关闭校验时
  以 dev 登录同样出现，点击进开发者模式窗体（PLC/相机/扫码枪/S7 通讯验证）。操作员与未登录看不到这两个入口。
- **密码只存 SHA-256 哈希、不存明文**；登录框内置【修改密码】（验证原密码 → 新密码两次一致且 ≥6 位）。
- **用户管理**（开发者）：账号表格 + 新增 / 重置密码 / 删除；`admin` / `dev` / `Operator` 三个内置账号
  与当前登录账号禁删；自定义账号一律 `user` 角色。
- 初始 starter 密码不写进任何公开文档，由交付人当面给。

### 软件授权（跟机器一号一码，ECDsa 签名）

- **入口**：主界面标题栏【设置】→【软件授权】（人人可开，无需登录）。显示设备 ID/设备码/激活状态
  → 把设备码报给厂商换激活码 → 粘进激活码框点【激活】。
- **设备码**：`IRIS-XXXXXXXX-XXXXXXXX-XXXX`（产品前缀 + CPU 指纹 + 30 天档挑战 + 校验和），
  方案与 AgingTestSystem/HJVision 同源但**产品身份独立**（IrisVision 码不能用于 HJVision，反之亦然）。
- **签发**：厂商侧用 `ThirdParty/kaleidoscope/Tools/LicenseIssuer`（WinForms 小工具，粘贴设备码即生成
  永久/试用码）。签名私钥 `LicenseSignKey.dat` 只存在厂商电脑（DPAPI 保护、已 gitignore），
  **主程序只内置公钥、绝不携带私钥**——没有私钥就数学上无法伪造激活码。
- **语义**：无启动闸、不拦生产。新设备每小时提醒一次，只置灰【设置】→【系统配置】菜单项（PLC 轮询/
  相机/扫码照跑）；激活成功关闭授权窗即自动解灰。授权状态在 `MainSetting\LicenseState.ini`
  跟机器走（git 不入库）。旧版 MD5 `[RunHash]` 授权码已作废。

## 发布（代码混淆，一键出部署包）

现场部署用**混淆版**，防反编译拿到类名/方法名/设备 IP/寄存器号/相机指令：

```powershell
& ".\IrisVision\build-obfuscated.ps1"
```

- 流程：Release 构建 → Obfuscar 混淆 → 补第三方 dll + config → **IL 健康探针（V2.18.10）**
  → 启动保活冒烟 → **自动打包上传 zip**（版本号取最近 git tag）。
- **IL 健康探针（V2.18.10，不可跳过）**：`tools/Check-ObfuscatedIl.ps1` 用
  `RuntimeHelpers.PrepareMethod` 对混淆产物全部方法强制 JIT，确认混淆器没有注入无效 IL；
  任何坏方法立即中止发布。**背景**：Obfuscar 2.2 的 `HideStrings=true` 会写坏部分方法 IL
  （现场表现为 S7 心跳全丢、报"公共语言运行时检测到无效的程序"），因此 `obfuscar.xml` 里
  `HideStrings` 固定为 `false`；只有升级混淆器并通过探针（`BAD_METHODS=0`）后才允许重新开启。
- 产物：上传包 `IrisVision\bin\IrisVision_{版本号}_obfuscated.zip`（内含 exe + 第三方 dll + config +
  Mapping.txt，已排除运行时 Logs）**直接解压部署即可**；混淆目录 `bin\Obfuscated\` 整目录拷现场亦可。
- 混淆只改名，**不改功能**；配置模型 `Models*` 命名空间跳过（字段名 = appconfig.json
  键名），保证现场旧配置可无缝升级。
- 混淆版 PDB 失配无法断点，排查问题请用 Debug 版 + `Logs\` 按天日志。

## 目录结构

```
IrisVision/                    ← 工程根
├── Views/                     界面窗体（MainForm / SettingsForm / LoginForm /
│                              DeveloperModeForm / WindowPointForm / DirTreeEditForm …）
│                              ※ 静态布局在 *.Designer.cs 里可视化维护；动态部分（窗口矩阵、
│                                 状态灯）在业务文件里运行时生成
├── Controls/                  自绘控件（CameraDisplayControl 相机窗 + OK/NG 徽标等）
├── Services/                  通讯与业务编排（ProductionCoordinator / PlcService /
│                              KeyenceIV4Camera / ImageStore / ScannerService(s) /
│                              MesService / S7RelayService / ReportService /
│                              ConnectionMonitor）
├── Models/                    配置模型（AppConfig 全量配置 / WindowData 单轮数据）
├── Utils/                     ConfigStore（JSON 读写）/ SecurityUtil / LicenseRuntime
│                              / LogHelper（按天日志）/ I18n 双语 / AppTheme 深浅主题 / AppIcon
│                              / UiRound（圆角/胶囊统一入口，V2.18.13）
├── libs/                      本地第三方 DLL（NModbus / Newtonsoft.Json），离线可编译
├── Resources/                 app.ico（exe 内嵌图标，7 层多尺寸）+ hsl.dat（HSL 授权，不入库）
├── tools/                     内部工具（Obfuscar 混淆器 / Create-DesktopShortcut.ps1 /
│                              DocShot 拍图 harness）
├── Config/                    运行时配置 appconfig.json（不入库，首次启动自动生成）
└── bin/                       构建产物（不入库）
ThirdParty/                    ← 公共库（git submodule，首次拉代码先 update --init）
└── kaleidoscope/              自用 C# 公共库：**按需分层**（V2.18.13 体积治理）——
    ├── Kaleidoscope.Core/     本工程引用：配置模型 / 日志 / 串口工具（70KB）
    ├── Kaleidoscope.Stores/   本工程引用：SQLite 写线程（本地报表底座，15KB）
    ├── Kaleidoscope.Security/ 本工程引用：软件授权 LicenseCodec/LicenseGate（28KB）
    ├── Kaleidoscope.Hsl/      本工程引用：HSL 商业授权注册（S7-300 中转用，8KB）
    ├── Kaleidoscope.Comms/    本工程**不引**：通讯栈（NModbus/HSL 通讯服务，343KB）
    ├── Kaleidoscope.Cameras/  本工程**不引**：厂商相机 SDK（大恒/海康，38KB）
    ├── Kaleidoscope.UI/       跨平台 UI 控件库总目录（V1.6.0 起按平台分层）
    │   ├── WinForms/          WinForms 圆角控件族（本工程引用，当前 V1.6.2）
    │   └── WPF/               WPF 控件库（本工程不引——BAML 资源只对 WPF 宿主有意义）
    ├── Kaleidoscope/          主库（老宿主仍引它；源码与上面各层**同一份**，不复制）
    └── Tools/LicenseIssuer/   签发工具（私钥不入库）
                                  业务强相关逻辑不进库）
docs/                          文档中心（手册 + 图像，见下）
```

## 文档中心

| 文档 | 用途 |
| --- | --- |
| `docs/IrisVision.md` | **主文档**：用户操作手册、系统总览与设备清单、扫码枪/相机/PLC 通讯详情与寄存器定义、计数结果流转、IP 参数速查、版本演进 |
| `docs/光阑视界操作员手册.md`(+pdf) | **现场操作员版培训手册**：开机、看界面、生产流程、报警处置、点检与禁忌，大白话、每步配图 |
| `docs/光阑视界客户技术手册.md`(+pdf) | **客户技术工艺版**：系统组成、账号权限、换型、点位程序配置、存图、MES 联调自助闭环、排障 |
| `docs/光阑视界内部手册.md`(+pdf) | **内部版**：权限矩阵（含开发者账号）、账号全流程、工艺知识、技术实现篇、交付清单 |
| `docs/上位机PLC通信接口定义文档.md` | PLC 侧对接视角的通讯接口定义 |
| `docs/MES对接说明.md` | **MES 对接指南**：扫码 SN 传 MES 的配置方法、当前报文格式、协议定稿后代码修改位置、调试验证方法 |
| `docs/上位机通讯封装范式.md` | 通讯架构技术总结（连接/心跳/重连/UI 解耦范式，跨项目可复用） |

## 给接手的开发者

代码约定速记：

- 文件一律 **UTF-8**；`Config/*.json`、`Logs/`、`bin/`、`obj/`、授权 `MainSetting\LicenseState.ini` 不入库。
- **改动后必须构建验证**，并跑自动化测试（上方快速开始②）：构建 → 793 条回归 → 129 条 UI 交互
  → 两轮冒烟，任一失败先分清"产品 bug"还是"约定变更"，再改。
- 通讯/握手/映射类改动必须同步 `docs/IrisVision.md` 对应章节，并记 `CHANGELOG.md`；
  新界面文本一律走 `I18n.T("中文","English")` 双语、新界面构造末尾接 `AppTheme` 深浅主题。
- 混淆发布前检查 `obfuscar.xml`：**`Models*` 命名空间必须在豁免列表里**（配置字段名依赖属性名），
  否则现场旧配置读不回；新增 `DllImport` 必须显式写 `EntryPoint`。
