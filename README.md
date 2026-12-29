<div align="center">

# 光阑视界 IrisVision

**产线双相机视觉检测上位机：汇川 PLC 指挥"扫码、几号点位拍"，
它派两台基恩士相机切程序开拍，每张图一个 OK/NG 徽标落进大屏窗口矩阵，
判定立刻写回 PLC 放行，图片按 SN 全量归档。**

![version](https://img.shields.io/badge/version-V3.1.2-blue)
![framework](https://img.shields.io/badge/-.NET%20Framework%204.7.2%20WinForms-5C2D91?logo=dotnet)
![language](https://img.shields.io/badge/language-C%23%207.3-239120?logo=csharp)
![platform](https://img.shields.io/badge/platform-Windows-0078D6?logo=windows)
![tests](https://img.shields.io/badge/tests-1946%20regression%20%2B%20797%20UI-passing)

Windows 桌面程序，第三方 DLL 随仓库 `libs/` 与 `ThirdParty/kaleidoscope` 子模块拷贝——
**离线可编译，不依赖 NuGet**（首次拉代码先执行 `git submodule update --init`）。

</div>

---

## 你是谁，看哪份手册

| 你是谁 | 看哪份 |
| --- | --- |
| 现场操作员（第一次摸软件） | `docs/光阑视界操作员手册.md`：开机、看图、报警处置、点检禁忌 |
| 客户技术员 / 工艺工程师 | `docs/光阑视界客户技术手册.md`：换型、点位配置、MES 联调、排障 |
| 我方现场工程师 | `docs/光阑视界内部手册.md`：账号全流程、技术实现篇、交付清单 |

## 系统架构

**现场数据流**：汇川 PLC 是节拍指挥（Modbus TCP 主站），上位机做从站 + 状态机；
拍照图走相机 FTP 落盘目录进、不占触发链路；SN / 判定另写 S7-300 给 MES 读，两条链路互不阻塞。

```mermaid
flowchart LR
    subgraph SITE["生产现场"]
        PLC["汇川 PLC<br/>Modbus TCP 主站"]
        CAM["上 / 下相机<br/>基恩士 IV4 ×2"]
        SCAN["扫码枪<br/>基恩士 SR"]
        S7["S7-300<br/>DB1 数据缓冲区"]
    end

    subgraph HOST["上位机 IrisVision（Windows）"]
        MB["PlcService<br/>Modbus 从站 :502"]
        COORD["ProductionCoordinator<br/>三通道状态机"]
        CAMD["KeyenceIV4Camera<br/>PW 切程序 / T2 拍照判定"]
        SCAND["ScannerService<br/>LON 触发收码"]
        IMG["ImageStore<br/>FTP 落盘目录取图归档"]
        S7D["S7RelayService<br/>SN / 判定 / 心跳"]
        UI["主界面<br/>窗口矩阵 + OK/NG 徽标"]
    end

    MES["客户 MES"]

    PLC -->|"40001~40003 请求"| MB
    MB --> COORD
    COORD -->|"40004~40006 结果"| MB
    MB -->|"PLC 读结果"| PLC
    COORD --> SCAND
    SCAND -->|"LON 触发"| SCAN
    SCAN -.->|"推送条码"| SCAND
    COORD --> CAMD
    CAMD --> CAM
    CAM -.->|"FTP 推图 jpeg + iv4p"| IMG
    IMG --> UI
    COORD --> S7D
    S7D --> S7
    S7 -->|"MES 轮询 DB1"| MES
```

**软件分层**：四个包、单向依赖；通讯与文件 IO 全在后台线程，**UI 线程不做网络 IO**。

```mermaid
flowchart TD
    subgraph UI["界面层 Views / Controls"]
        U1["主窗体 · 配置窗体<br/>登录 / 报表 / 开发者模式"]
    end
    subgraph BIZ["业务编排 Services"]
        B1["ProductionCoordinator<br/>三通道状态机"]
        B2["ConnectionMonitor<br/>心跳 + 断线重连"]
    end
    subgraph COMM["通讯层 Services"]
        C1["PlcService · KeyenceIV4Camera<br/>ScannerService · S7RelayService"]
    end
    subgraph STORE["存储与配置 Utils / Models"]
        S1["ConfigStore · ImageStore<br/>ReportService · LicenseRuntime"]
    end
    U1 --> B1
    B1 --- B2
    B1 --> C1
    B2 -.->|"心跳 / 重连"| C1
    B1 --> S1
    C1 -.-> S1
```

## 界面速览

没开工时主界面是 21 格深灰空窗口（U171-A 默认 3×7）。顶部是自绘标题栏：软件图标 + 名称、
【登录】【设置】图标钮、【最小化/全屏/关闭】；拖动空白处移窗、双击空白处切换全屏。
PLC 一发拍照请求，窗口逐格出图、右下角 OK/NG 徽标变色：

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
| **产品型号↔PLC 序号配置** | **本地数据报表（可导出 Excel）** |
| ![型号配置](docs/images/modelindex.png) | ![本地数据报表](docs/images/report.png) |

## 快速开始

```powershell
# ① 构建（产物 IrisVision\bin\Debug\IrisVision.exe + 授权原生核 KxSecurityNative.dll；启动即用）
#    构建前自动调库脚本 Tools/build-native.ps1 编出 x64 KxSecurityNative.dll，首次需要 VS“C++ 的桌面开发”工作负载
& "D:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe" `
  IrisVision/IrisVision.csproj /p:Configuration=Debug /p:Platform=AnyCPU /t:Build /nologo /v:m /m

# ② 自动化验证（构建 → 1785 条回归用例 → 795 条 UI 探针 → 两轮进程冒烟，一条命令全绿）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1"

# ②' 小改动只跑相关组（按模块别名 / 按方法名 / 查清单；几秒到几十秒出结果）
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1" -Module lib-ui
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1" -Only TestIconGlyphPaths,TestScreenFit
powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-all.ps1" -List

# ③ 桌面快捷方式（名"光阑视界 IrisVision"，图标取 exe 内嵌）
powershell -ExecutionPolicy Bypass -File ".\IrisVision\tools\Create-DesktopShortcut.ps1"

# ④ 现场部署版（代码混淆防反编译，一键出 zip）
& ".\IrisVision\build-obfuscated.ps1"
```

- 首次启动自动生成 `Config/appconfig.json` 默认配置（两台相机 + 一台 TCP 扫码枪兜底），无需手工初始化。
- **授权**：设备码形如 `IRIS-XXXXXXXX-XXXXXXXX-XXXX`，报给厂商用
  `ThirdParty/kaleidoscope/Tools/LicenseIssuer`（签发工具，私钥不入库）生成激活码；
  程序内主界面【设置】→【软件授权】粘贴即可。
  **设备码一机一码**（绑本机硬件指纹：MachineGuid + 主板/磁盘/CPU 序列号）——
  每台跑软件的电脑都要各报一次码，换电脑必须重新报，旧码在新机器上直接判"指纹不符"。
  **授权判定纯本地、离线可做**：不联网、不依赖现场设备在线，PLC/相机/扫码枪在不在场都不影响激活。
  授权核自库 V2.10.10 起为原生 `KxSecurityNative.dll`（x64），**必须与 `IrisVision.exe` 同目录部署**
  （构建/发布脚本已自动带上；缺失会按未激活锁定）。

## 30 秒看懂一轮生产

```
PLC 写 40001=1（扫码请求）
   ▼  收到请求即清空窗口图 + 标题栏计数清零——扫码=新检测件到位
序列号框跳出条码（没扫到就点【人工补录】手输，或扫码枪异常弹窗提醒）
   ▼  SN 到位，PLC 写 40002/40003=点位号（相机拍照请求）
按"型号 + 点位"查程序表 → 发 PW,nnn 切相机程序 → 发 T2 拍照 + 读 OK/NG
   ▼  判定一出结果立刻写回 PLC（40005/40006=1 OK / 2 NG / 3 点位禁用跳过），PLC 不等取图
并行异步：相机 FTP 推图 → 上位机取最新 jpeg+iv4p → 归档 + 删源 → 窗口矩阵显示
   ▼  等 PLC 复位请求 → 扫码结果保留（V3.0.9；整件检测完成/一轮做完时清 0，V3.0.16）/ 相机结果立即复位 → 进入下一件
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
     ├──────────────────────────────────→  │ 扫码：保留结果（V3.0.9）；整件检测完成（一轮做完）时清 0（V3.0.16）
     │                                      │ 相机：立即复位（防下一拍读到残留）
```

> **V3.0.9 扫码结果保留（现场事故修复）**：PLC 的动作顺序是"先复位 40001、后读 40004"，
> 旧实现一看到 40001=0 就在 100ms 内把 40004 清 0，PLC 永远读到 0（现场"卡在扫码没拿到结果"）。
> 现在 40004 通道释放时不清 0；相机结果仍立即清 0（同件多次拍照，不清会被下一拍读到上一拍残留，
> V2.14.42 定案）。
>
> **V3.0.16 一轮做完清零扫码结果（PLC 要求，防漏触发）**：V3.0.9 把 40004 的清零点放在"下一件
> 受理 40001=1 时"，但 PLC 写 40001=1 到上位机轮询读到（≤100ms）的窗口里 40004 仍挂着上一件的 1，
> PLC 读到旧 1 就误判"扫码已完成"、提前复位 40001 → 扫码触发与下相机点位触发时序错位（现场漏掉
> 下相机点位 1）。现在**整件检测完成（所有应检点位全部有结果 = 一轮做完）或操作员手动【结算本件】
> 成功**时由轮询线程把 40004 清 0（`FlushScanResultClearAfterPiece`，件号守卫防覆盖新件结果；
> `LogPieceProgress` 返回 true 触发登记 / UI 调 `RequestScanResultClearAfterManualSettle` 登记），
> 下一轮 40001=1 前必为干净 0；下一件受理时 `BeginScanChannel` 仍无条件兜底清 0。
> 手动结算也要清是因为现场测试只拍几个点位 / PLC 漏发点位 / 提前收工时整件不会凑满，那一轮靠
> 【结算本件】收尾，若不清 0 残留 1 的窗口就还在。
>
> **V3.0.10 旧码门控（现场"界面/ MES 还是旧码"排查）**：读码器 TCP 重连后会自动发 `LON`，
> 现场日志多次实锤它会立刻读回**上一件的旧码**。现在协调器只在"本件在等码 / 结果 2 等补录"
> （`IsWaitingForSerial`）期间受理扫码枪的码，并在收码线程先写 `LatestSerialNumber` 再置位
> （消除 UI 异步竞态）；空闲期/已出结果后的推码**只显示"未受理 · 码"（橙棕提示+Warn），不进
> SN/S7/MES**；新件开始（40001=1）序列号框先清空；空闲期读码失败不重发 LON、不弹补录提醒。
> 人工"先手输、后请求"仍保留 2 秒码时间窗。写 40004 现在每笔都有审计日志
> （写前→写入→立即回读 + ~2s 延迟回读确认/异常），一眼分清"没写进去"与"写进去后被改掉"。
>
> **V3.0.11 扫码读码残余风险清理**：
> ① 忽略名单默认 `ERROR` 改 `ERROR*`（现场 `ERROR::0%:0` 旧精确项漏网，等码期会被当真 SN），
> 旧配置里的旧默认名单自动迁移；另加条码基本格式校验（可见 ASCII、无空白、1~64 字符）；
> ② TCP 扫码枪**不再"连上/重连成功就自动发 LON"**（那是重连吐旧码的触发源），改由协调器在每件
> 扫码请求受理时发、等码期间检测到连接恢复边沿再补发；
> ③ 读码失败重试真正按 1.5 秒间隔进行（旧实现间隔常量没生效、连推 ERROR 会瞬间耗尽 3 次），
> 且"人工补录"弹窗改到结果 2 真的写进 40004 之后才弹；
> ④ 修掉几处窄时序/串号竞态：SN 交接加锁 + 收码/清残留顺序重排、UI 不再异步回写 `LatestSerialNumber`、
> 拍照取图归档全程用开拍时的 SN 快照、人工补录做格式/忽略名单校验且检测进行中拒绝修改。
>
> **V3.0.12 相机通道握手解耦 + 出图提速**：旧版相机通道要等拍照 Task 完全收尾（FTP 取图+归档 3~5s）
> 才释放，上相机末点（窗口13）等图期间连下相机首点（窗口14/下相机点位1）的 PLC 请求都读不到
> （主机侧潜在挡门窗口）。现在通道拿到 PLC 复位回执立即释放（不再等取图收尾），同相机下一请求由
> `_imageBusy` 挂起串行（防同相机并发取图混图），**跨相机并行**；挂起期间请求被 PLC 清零会打 Warn
> 明确区分"PLC 没发"与"发了又撤回"；已结算后晚到 NG 被忽略会打 WARN【数据不一致风险】。
> ⚠️ **2026-12-24 现场日志实证**：本次 #5~#8 的 14 号窗口无图/MES 延迟是 **PLC 晚发 40003=1**
> （下相机点位1 总排在最后，晚 30 秒~16 分钟；等待期间主机空闲正常轮询、0 次读失败、点位一到即
> 完成拍照归档），且 PLC 常在无新扫码请求时重跑整套点位；请 PLC 侧修正点位1 下发时机与重复轮拍。
> 同版本：`LoadThumbnailSafe` 换 `HighQualityBilinear + PArgb`（出图约快 2.2 倍），
> `CameraDisplayControl` 开双缓冲，主界面换图更流畅。
>
> **V3.0.13 PLC 主站写入追踪日志**：PLC 主站每次写保持寄存器（FC6/FC16）现场同步记一条值变化
> `PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）`（未登记地址标"未登记地址"；
> 同值重复写不刷屏；上位机自身写入不误报），**不受 100ms 轮询采样限制**——下次现场可一眼区分
> "PLC 根本没写 40003=1" / "写了又毫秒级清 0（窄脉冲被撤回）" / "写错地址"。纯观测不改协议，
> 详见 `docs/IrisVision.md` §5.5.8。
>
> **V3.0.14 升级 kaleidoscope 子模块到 V2.11.2 + 适配原生授权核**：库 V2.10.10 起授权核下沉
> 原生 `KxSecurityNative.dll`（x64，`LicenseGate` 变为 P/Invoke 薄封装，授权判定/验签/指纹/水位都在
> 原生核内）；宿主构建自动编译并拷贝到输出目录，`build-obfuscated.ps1` 随包打包
> （**必须与 `IrisVision.exe` 同目录**，缺失按未激活锁定）；测试适配托管/原生双实现，
> 详见 `CHANGELOG.md`。
>
> **V3.0.15 修复授权窗"无法加载 KxSecurityNative.dll"**：V3.0.14 的 AnyCPU exe 默认
> 32 位优先（`32BITPREFERRED`），加载 x64 原生核失败；现显式 `Prefer32Bit=false` 锁定 64 位进程，
> 测试/冒烟补防回退断言。**V3.0.14 的 release 包已作废，请用 V3.0.15 包。**
>
> **V3.0.16 一轮做完清零扫码结果 40004**：PLC 要求"做完一轮需要清零，否则扫码触发与下相机点位
> 触发时序错位（漏触发）"；整件检测完成或操作员手动【结算本件】成功时轮询线程清 0，释放时仍保留
> （V3.0.9），新件受理兜底清 0，详见 `CHANGELOG.md` V3.0.16。
>
> **V3.0.17 缩短 MES 上传等待**：现场日志显示 2 分钟来自整件检测 ~55s + PLC 件间隔（S7 上传本身
> 1.5~2.5s）。上位机侧压掉三处等待：① **NG 早发**——整件判定任一 NG 即 NG 且不可回退，出现 NG
> 立即结算发 MES，不再等剩余点位（现场首个点位就 NG 的件从 ~55s 缩到 ~2s；OK 件仍等应检集合
> 全部到齐，红线不动）；② **结算/新件清零/手动结算后立刻唤醒写线程**（不等 200ms 写入周期）；
> ③ 禁用/跳过点位(3) 受理当拍写结果（省 100ms/点）。详见 `CHANGELOG.md` V3.0.17。
>
> **V3.0.18 修正三处低风险问题**：① NG 早发已定稿后再点【结算本件】，提示改为准确的
> "本件已因 NG 提前结算。"（`S7RelayService.IsNgEarlySettled`；返回契约与清 40004 时机均不变）；
> ② 跳过(3) 分支日志文案与状态顺序对齐（不再出现"已禁用，跳过拍照"这条从未被看到的状态）、
> 件轨迹汇总 `anyNg` 改单调账本 `_pieceAnyNg`（同拍先 NG 后重发 OK 也不误报 OK(1)）；
> ③ 扫码结果清零登记（件号/归因/pending）改为 `_scanResultClearLock` 内原子登记/消费，消除
> 半新半旧竞态。详见 `CHANGELOG.md` V3.0.18。
>
> **V3.0.19 混淆链换用库统一入口 + 5 模块同批混淆**：发布脚本改调库
> `ThirdParty/kaleidoscope/Tools/obfuscate-host.ps1`（内置 Obfuscar 2.2.50，旧自带
> `tools/Obfuscar` 已删），`IrisVision.exe` 与 `Kaleidoscope.Core/Stores/Security/Hsl.dll`
> 同批混淆（`Models*` 命名空间豁免、`OkNgBadge` 保留全名；UI 控件库/第三方 dll/原生核不混、由脚本
> 断言通过后补拷）；2.2.50 下恢复 `HideStrings=true`（5 模块 4997 方法全量 JIT `BAD_METHODS=0`）；
> 重命名对照表落 `bin/Obfuscated/Mapping.log`、不进 zip。库子模块同步升级到 **V2.11.3**
> （库新增宿主混淆模板 `Tools/obfuscate-host.template.xml` + `obfuscate-host.ps1` 可选 `-ProjectDir`
> 约定模式 + README/使用说明接入文档）。详见 `CHANGELOG.md` V3.0.19。
>
> **V3.0.20 接入库 Release 加固链（guard native + 反调试 + 签名 `integrity.dat`）**：发布脚本扩为
> 六步走，在补依赖后 `[4/6]` 调库 `ThirdParty/kaleidoscope/Tools/harden-release.ps1`——编译
> `KX_RELEASE_GUARD` 版 `KxSecurityNative.dll`（反调试 + 启动自校验）、扫描 native 敏感明文、
> 生成并 ECDSA P-256/SHA256 签名 `integrity.dat`（受保护 13 个文件）；`[6/6]` 打包前再调
> `make-integrity.ps1 -Verify` 复核签名与哈希；发布包固定清单新增 `integrity.dat`（共 15 项 +
> 可选 `hsl.dat`，zip 实际 16 条目）。签发私钥 `LicenseSignKey.dat` 只在厂商电脑（默认探测
> `Tools/LicenseIssuer/bin/Debug`、其次 `bin/Release`，也可用 `-KeyFile` 显式指定；缺失在构建前就中止），
> 绝不进 `bin/Obfuscated` 或发布包。详见 `CHANGELOG.md` V3.0.20。
>
> **V3.0.21 现场日志驱动加固 + 库升级 V2.11.5（两层混淆）**：S7 握手超时 15s → 30s（现场 135 次正常回执
> 最长 12.04s），超时告警带等待期 DBB4200 采样纪要（可区分 MES 没置位 / 置过又被清 / READY 没写成功 / 没采样）；
> 位写降级只认"位地址语法不支持"，网络超时一律走断线重连且重连后复位降级标志；新件开始打醒目横幅
> `**********************************（SN）**************************************`。库子模块升级到 **V2.11.5**
> （托管侧 `IntegrityGuard` 独立验签 + `.text` 全段比对），发布链改**七步**并加 ConfuserEx 1.6.0 第二层
> （anti tamper + constants + ctrl flow，不改名）；`integrity.dat` 改用**独立完整性密钥**（`tools/IntegrityKey/`，
> 与激活码私钥分离）并带 `VERSION` 行。详见 `CHANGELOG.md` V3.0.21。
>
> **V3.1.2 空闲心跳轮询速率修复（现场日志实报）**：
> 分析 `运行日志_20261228.log` 发现空闲心跳里的"约 X.X 次/秒"随空闲时长越除越小
> （60s ≈9.0 → 120s ≈4.5 → … → 0.0 次/秒）——分子是每段 60s 的拍数（报完清零）、
> 分母却用了空闲累计秒数。现分母改按"本段实际间隔"算，速率恒定约 10 次/秒，
> "已连续 Xs"仍为累计空闲时长；`docs/IrisVision.md` 两处"≈1.0 次/秒"笔误一并订正。
> 纯观测日志修复，不改任何生产逻辑。详见 `CHANGELOG.md` V3.1.2。
>
> **V3.1.1 授权提示动态刷新（现场实报修复）**：
> 现场实报"工控机上激活成功后，左下角那条红色『未激活：已停止与相机 / PLC / 扫码枪通讯…』
> 一直挂着，必须关闭软件重开才正常"。
> 根因是左下状态栏被多方共写，而红字是"一次性写入"后没人擦除，
> 协调器的流程状态在未激活期间又被冻结（相同状态不重复发）→ 没有新状态来覆盖它。
> 现把授权提示改成**常驻状态**：未激活时红字独占状态栏（现场始终看得见设备连不上的真实原因），
> 授权放行后状态栏**立刻交还**流程状态，红字即刻消失（**无需重启软件**）。
> 详见 `CHANGELOG.md` V3.1.1。
>
> **V3.1.0 授权口径修订（文档/界面文案修正，不改行为）**：
> 把 V3.0.25 的歧义措辞改对，并补上黑盒实测出的三条事实——
> ① **要激活的是"跑本软件的每一台电脑"，不是现场设备**（PLC/相机/扫码枪没有"激活"这回事）；
> ② 授权**一机一码**（绑本机硬件指纹），**现场设备在不在场、在不在线完全不影响激活**
> （判定纯本地：读本机 ini + 验签 + 比对本机指纹，不联网）；
> ③ **升级掉不掉授权取决于升级方式**：覆盖解压（保留 `MainSetting`）→ 授权延续；
> 整目录替换 / 卸载重装 → 掉授权 → 停产。**现场升级必须用「覆盖解压」**。
> 另：版本水位只增不减，**回滚旧版会被判死**（需清 `MaxVersion` 水位）。
> 详见 `CHANGELOG.md` V3.1.0。
>
> **V3.0.25 授权管控增强（未激活即停止现场通讯）+ 协议规则收口到 native**：
> ① **授权门禁加严**：未激活 / 试用到期 / 指纹不符 / 完整性校验失败 →
> **上位机不与任何现场设备通讯**（汇川 PLC 不再监听 502、基恩士相机不建连、S7-300 不写 DB1、扫码枪不连），
> 产线无法生产。统一放行口 `LicenseRuntime.CommsAllowed`；**【设置】与【软件授权】永不置灰**（防死锁）；
> **激活后自动恢复通讯、无需重启**（实测约 1 秒）。
> **⚠️ 升级前必须确认每一台运行本软件的电脑都已激活，否则升级即停产**（详见 `CHANGELOG.md` V3.0.25「现场影响」）。
> ② **协议规则收口**：型号寄存器的托管兜底副本收进 `Services/PlcModelPackFallback.cs`
> 并整个文件 `#if DEBUG` → Release 产物里**不存在第二份协议规则**；native 不可用时型号区清 0（fail-safe）。
> ③ **已知未做**：S7-300 侧条码（`String[18]`）与大端 REAL 编解码仍在托管（native 只覆盖 PLC 侧六项）。
>
> **V3.0.23 完整性校验按项目隔离（项目专属完整性密钥 + `IRISVISION-INTEGRITY-V1` 清单头）**：
> `integrity.dat` 的签名私钥此前与 RFIDPostPro 等项目**共用同一把**（任一方泄露 → 全部失守），
> 清单首行也共用 `RFIDPOSTPRO-INTEGRITY-V1`（排障易误判）。本版生成**本项目专属**完整性密钥对：
> 私钥 `tools\IntegrityKey\irisvision-integrity.key`（DPAPI 保护、gitignore 排除、只在厂商电脑），
> 公钥 `tools\IntegrityKey\integrity-pubkey.txt`（入库）；清单头改为 `IRISVISION-INTEGRITY-V1`。
> 库侧升级 V2.11.7（完整性参数改为**构建期注入**，托管与 native 同源）；
> 其它宿主零改动零行为变化（不注入时走库的 `#else` 回落分支）。
> ⚠️ **换钥后必须整包替换现场**：旧包的清单是旧私钥签的，"新程序 + 旧清单"会验签失败 →
> 软件被判未激活。详见 `CHANGELOG.md` V3.0.23。
> **V3.0.22 防逆向加固 P0~P3 + 库升级 V2.11.6（发布链九步 + 协议语义下沉 native）**：
> ① **P0 混淆日志隔离**：`Mapping.log`（改名对照表）+ `Confuser.log` 从 `bin/Obfuscated/` 移到
> `bin/Internal/`——此前"整目录拷 `bin/Obfuscated` 给现场"等于把 3700+ 条改名对照送出去；
> 发布脚本打包前断言"发布目录 = 打包清单"，多一个文件即中止。
> ② **P1 代码签名**：发布链第 6 步用 `signtool` 给 11 个顶层二进制加 Authenticode 签名
> （缺省自签开发证书 `%USERPROFILE%\.irisvision\irisvision-dev.pfx`，不入库不进包；
> 正式 OV/EV 证书用 `-CertPfx` 一行切换）；**签名会改文件字节，必须排在"算清单哈希"之前**，
> 故第 7 步用同一把私钥**重算** `integrity.dat`（受保护 13 → 15 个文件，新纳入
> `x64|x86\SQLite.Interop.dll`——此前它们可被替换而不被发现）。
> ③ **P1 宿主明文扫描** `IrisVision/tools/Check-ReleasePlaintext.ps1`：对 5 个混淆产物做
> ASCII + UTF-16LE 双视图扫描，敏感明文命中即失败（已接入发布链第 9 步）。
> ④ **P2 关键路径完整性巡检**：协调器后台线程每 5 分钟节流跑一次 native 全量自检
> （清单验签 + 全部受保护文件哈希 + 原生核代码段比对），**失败只告警、不阻断生产**。
> ⑤ **P2 协议语义下沉 native（库 V2.11.6，导出序号 25~30）**：DataStore 索引 → 协议号换算、
> 型号寄存器打包、结果码语义、握手不变量判定、审计封印**只存在于 native**，
> 托管侧只剩调用点（脱壳也读不到规则与常量）；宿主入口 = `IrisVision/Utils/ProtocolAudit.cs`。
> ⑥ **库 V2.11.6 的公共模型 14 处 `[Description]` 去重复**：把"协议号=索引+40000"
> "协议 40007/40008""T1[CR] 帧格式""IV4 判定位约定"等**协议编号与指令帧**移走
> （库里界面 Label 已有同一份说明，删的是重复份），只留字段用途/取值范围并指向协议文档与相机手册。
> **库是 10 个项目共用的**：本次库改动分"纯新增"（native 新导出/新方法，对其它宿主零行为影响）
> 与"文案去重"（其它宿主零代码适配）两类，逐条写在库 `CHANGELOG.md` V2.11.6 的"跨宿主影响"一节。
> ⑦ **发布链第 8.5 步「混淆产物端到端通讯门禁」**：IL 探针只证明"方法没被写坏"，
> **证明不了"逻辑还是对的"**——V2.18.10 的事故形态正是"IL 全合法但协议行为全错"
> （S7 心跳全丢、连上即崩）。新门禁用 mock 全链路（汇川 Modbus 主站 + 扫码枪 + 双相机 +
> **mock S7-300/MES**）真跑一遍混淆产物，**失败即中止打包**（离线/无 python 可 `-SkipE2E`）。
> ⑧ **S7-300/MES 真实链路测试盲区已补**：此前 e2e 对 S7 中转**只测了故障路径**，
> "真连上 S7-300 后 DB1 里写了什么"从未被验证——而 MES 只读 DB1，写错一个字节 = 现场收不到
> 数据（V2.18.7~V2.18.11 四个版本的现场事故全在这一段）。现用 `python-snap7` 起真实 S7 协议的
> mock S7-300 + mock MES，覆盖条码 `String[18]` / 判定**大端** REAL / 三拍握手 /
> **位隔离**（MES 心跳位不被上位机抹掉）/ 新件清零 / 心跳翻转。
> ⑨ **混淆版 vs Debug 差分比对**（`run-e2e-obf.ps1 -Diff`）：两边在**同一 mock 环境**跑同一流程，
> 逐项比对相机指令序列 / MES 取件 / 归档路径与层级 / 报表内容 / 18 条关键日志锚点；
> **比对前归一化随机量**（SN 时间戳、归档毫秒戳、日志耗时），任一项不一致即阻断发布。
> 实测混淆版与 Debug 版在 8 个维度逐项一致。
> 详见 `CHANGELOG.md` V3.0.22。

## 现场设备对表

| 设备 | 地址 | 关键点 |
| --- | --- | --- |
| 汇川 PLC（主站） | 主动连上位机 502 | 上位机只监听，不主动连 PLC |
| 上相机（基恩士 IV4） | `19.87.6.213:8500` | 真编号 **cameraId=2**，推图到 `D:\IV存图\2`；PLC 通道 40002/40005 |
| 下相机（基恩士 IV4） | `19.87.6.212:8500` | 真编号 **cameraId=1**，推图到 `D:\IV存图\1`；PLC 通道 40003/40006 |
| 扫码枪（基恩士 SR） | `19.87.6.100:9004` | TCP 无协议，连上先发 `LON` 开始读码；串口枪可选（默认 COM3/115200/1/None） |

⚠️ 上/下相机的 **IP 与 FTP 目录是"安装位置相反配对"**：上相机（装在上面）真编号是 2、推图到 `\2`。
IP / 编号 / 目录只在 `CameraConfig.DefaultCameras()` 与 `appconfig.json` 的 `cameras` 段两处维护。

## 型号与窗口矩阵

窗口总数、铺排、每台相机"点位→程序号"表全部按产品型号走；**换型不重启、设备不断连**：

| 型号 | 上相机点位 | 下相机点位 | 自适应铺排 |
| --- | --- | --- | --- |
| U171-A（默认） | 1~17 | 1~4 | 3×7 = 21 格 |
| Z121-A / C | 1~11、13、18（13 点） | 1~3 | 4×4 = 16 格 |
| Z121-B | 1~7、9~11、13、18（12 点） | 1~3 | 3×5 = 15 格 |

- **切换型号**：主界面标题栏型号下拉直切——写盘 + 窗口矩阵按新型号点位表重排 + 立即下发 PLC
  （40007 序号 + 40008~40012 型号 ASCII）。
- **窗口↔点位**：默认"前上相机后下相机"铺排；【窗口/点位配置…】里可拖方块换位、双击格子编辑
  （光环转盘选点位/程序号，手输新点位号=新建）、点右上圆钮禁用/启用；点位映射与**禁用状态都按
  型号各存一份**（`windowPointMaps[].points/enabled`），换型互不影响。
- **点位→程序号**：按"相机 + 型号"分表（`modelStationPrograms`），触发前命中先切程序、同程序自动跳过。
- **存图点位 = 相机点位号**（不是窗口序号），上下相机点位号重复靠存图目录 `{相机}` 层隔开。

## 可配置项

全部参数集中在 `Config/appconfig.json`（首次启动自动生成，小驼峰命名）。
优先走【设置】→【系统配置】界面修改（**保存即热生效，改配置免重启**）：

| 配置段 | 关键默认值 | 用途 |
| --- | --- | --- |
| `productModel` / `productModels` | `U171-A` / 四型号候选 | 当前型号 + 型号清单 |
| `cameras[]` | 上 `19.87.6.213` → `D:\IV存图\2`，下 `19.87.6.212` → `D:\IV存图\1` | 每台相机：IP / 端口 / 编号 / FTP 目录 / PLC 通道 / 点位程序表 |
| `plc{}` | 监听 `0.0.0.0:502`、unitId 1 | 从站监听 + 寄存器地址 + 型号序号映射 |
| `display{}` | 自适应铺排、OK 绿 / NG 红；`windowPointMaps[]` 每个型号含 `points` + `enabled` | 窗口矩阵行列、颜色与各项显隐、按型号的窗口↔点位与禁用状态 |
| `image{}` | `{年月日}/{SN}/{相机}/{OKNG}`、保留 30 天 | 存图根目录、层级、定期清理 |
| `scanners[]` | `19.87.6.100:9004`、触发指令 `LON` | 多台扫码枪，TCP / 串口两种 |
| `s7Relay{}` | DB1、布尔 `DBB4200`、条码 `4204`、判定 `4224` | S7-300 / MES 协议中转（见下） |
| `report{}` | `Config/report.db`、保留 90 天、上限 5000 件 | 本地 SQLite 数据报表（见下） |
| `security{}` | 登录校验开、会话 30 分钟 | 账号表在 `Config\Users.ini`（SHA-256 哈希） |
| `language` / `theme` | `zh-CN` / `Light` | 中英双语、深浅色主题，热切换 |

逐字段说明（全部默认值、取值、边界）见 `docs/IrisVision.md` 第二~七部分。

**四条通讯硬约定**（改握手逻辑前必读）：

- **判定即写**：相机判定一出立即写 PLC 结果（40005/40006），不等 FTP 取图归档；图缺失只影响显示和存图。
- **请求保持**：PLC 写请求后必须保持到读到对应结果≠0 才清零；脉冲式请求（写入立刻清零）会丢点位。
- **上电复位**：从站建站成功先把 40004~40006 清 0，防断电残留旧值被当成新结果。
- **通道释放**：相机通道等"PLC 已复位请求 **且** 拍照任务结束"才释放，防止下一拍并发取图混图。

### S7-300 / MES 协议中转（s7Relay{}）

现场主控 PLC 是汇川、客户 MES 只提供西门子/三菱驱动，故加一台 S7-300 做协议缓冲：
`汇川 → 上位机 → S7-300(DB1) → MES`，**不参与生产控制**。施工依据见
`docs/S7-300_MES中转_上位机二次开发指南.md`。

- **数据口径**：SN 按 `String[18]` 写（`DBB4204~4223`，2 字节头 + 18 字符）；判定按 `REAL`
  大端写（`DBB4224~4227`，OK=1.0 / NG=2.0 / 未出=0.0）；4 个布尔按位共享 `DBB4200`
  （只写 bit0 心跳 / bit2 READY，**绝不整字节覆盖** MES 写的位）。
- **采集与写入解耦**：业务只更新内存缓存（微秒级），后台每 200ms 批量写；失败指数退避重连，
  连上即全量重写 DB1。**绝不在协调器 / UI 线程同步写 S7**。
- **结果粒度** `resultMode`：`Aggregate`（默认，整件一条、任一点位 NG 则整件 NG）或
  `PerStation`（逐点位立即发，后写覆盖前写）。
- **整件结算** = 应检点位集合全部到齐；重复点位去重、失败点位按 NG 计入；
  【结算本件】按钮可手动兜底，待发送队列等 MES 回 `COMPLETE` 或 30 秒超时才发下一件
  （V3.0.21 由 15s 放宽：现场正常回执最长 12.04s；超时告警带等待期 DBB4200 采样纪要）。
- **新件清零** `clearOnNewPiece`（默认开）：新件扫码后在安全窗口把 DB1 写成"本件 SN + Result=0"，
  不置 READY，避免检测期间现场看到上一件旧结论。
- 配置入口：【设置】→【系统配置】→【S7 中转配置…】；地址全部可配，现场改点表不用改代码。
  弹窗按"日常要改 / 开通调试"分层：高频项直接显示，机架/槽位/超时/周期/布尔字节偏移与 4 个位号
  收进【▸ 高级设置】折叠区（默认收起，点一下展开，参数一个不少）。

### 本地数据报表（report{}）

客户 MES 只收"SN + 整件总结果"，判 NG 时无法定位相机 / 点位 / 图。本机 SQLite 按**件 + 点位**
两级记录（`piece_report` / `station_report`），【设置】→【数据报表…】可按时间 + SN 查、双击看
归档图、一键导出 Excel（零依赖手写 OOXML）。所有写入只入队、由后台写线程批量落库（WAL），
**报表故障不影响拍照与 PLC 握手**。**V3.0.10**：首次自动查询移到窗口显示后发起、后台回填不再因
句柄未建被丢弃——修复"打开报表窗查询按钮一直灰、点不动"。

### 扫码枪（scanners[]）

支持多台，TCP（默认，基恩士 SR 无协议）与串口两种。TCP 枪在每件受理 PLC 扫码请求时由上位机发 `LON`
（**V3.0.11 起连接/重连成功不再自动发 `LON`**；等码期间连接恢复会自动补发一次）；
读码失败文本默认名单 `ERROR*,ERR,NG,NOREAD` 不当条码（V3.0.11 旧默认 `ERROR,ERR,NG,NOREAD` 自动迁移），
自动重发 `LON` 重试最多 3 次（**真正按 1.5s 间隔**，V3.0.11 修复间隔未生效），
重试耗尽才写扫码结果 2 通知 PLC（死等人工补录，补录后覆盖成 1）。

> **V3.0.10**：读码失败的重试/弹窗只在"本件等码"期间生效，空闲期读码器无码/重连 ERROR 不再
> 自动重发 LON、不弹"请人工补录"；读码器空闲期/重连后推来的码只显示"未受理 · 码"，不会成为
> 本件 SN。
> **V3.0.11**：`ERROR::0%:0` 这类带后缀状态文本默认被 `ERROR*` 拦截（旧配置自动迁移）；弹窗改到
> 结果 2 真正写入后触发；人工补录同样校验格式/忽略名单，检测进行中不允许改 SN。

### 账号与安全（security{} + Config\Users.ini）

账号表独立存 `Config\Users.ini`（运行期生成、已 gitignore），密码只存 SHA-256 哈希。
首次启动从旧配置自动播种，现场改过的旧密码升级后照常可登录。

| 角色 | 内置账号 | 权限 |
| --- | --- | --- |
| `dev` | `dev` | 系统配置 + 软件调试（开发者模式）+ 用户管理 |
| `user` | — | 普通账号：可登录、可进系统配置 |
| `operator` | `Operator` | 操作员：只能登录标识身份，不进配置 |

登录入口 = 标题栏【登录】图标按钮；【设置】菜单按权限出项（未登录 / 操作员看不到系统配置与
软件调试）。会话默认 30 分钟（0 = 不过期），只存内存、重启需重新登录。初始密码不写进公开
文档，由交付人当面给。

### 软件授权（跟机器一号一码，ECDsa 签名）

- 设备码 `IRIS-XXXXXXXX-XXXXXXXX-XXXX`（产品前缀 + CPU 指纹 + 30 天档挑战 + 校验和），
  报给厂商用 `ThirdParty/kaleidoscope/Tools/LicenseIssuer` 签发激活码；主程序只内置公钥，
  私钥只存在厂商电脑（DPAPI 保护、不入库），**数学上无法伪造**。
- **一机一码**：设备码绑的是**本机硬件指纹**（MachineGuid + 主板/磁盘/CPU 序列号 → SHA256 前 4 字节）。
  每台跑软件的电脑都要**各自报一次码**；把已激活的整个文件夹拷到另一台电脑，
  激活记录里的指纹与新机器对不上 → 直接判「设备指纹不符」并**停止通讯**，不会误放行。
- **判定纯本地、离线可做**：读本机 `MainSetting\LicenseState.ini` + 验签 + 比对本机指纹，
  **不联网、不碰任何现场设备**——PLC / 相机 / 扫码枪在不在场、在线与否都不影响激活。
- 门禁判定在原生核 `KxSecurityNative.dll`（x64，与 exe 同目录）；托管层 `LicenseGate` 只是薄封装，
  原生核里包含验签、指纹、状态机与防回拨水位，反编译托管程序集看不到授权逻辑。
- 入口：【设置】→【软件授权】（人人可开，无需登录）。
  **未激活 = 停止与现场设备通讯**（V3.0.25 起：汇川 PLC 不监听 502、相机不建连、S7-300 不写 DB1、扫码枪不连），
  产线无法生产；激活后**自动恢复通讯、无需重启**（实测约 1 秒）。
  **【设置】按钮与【软件授权】菜单项永不置灰**（否则进不去授权窗口 = 死锁）。

## 发布（代码混淆，一键出部署包）

```powershell
& ".\IrisVision\build-obfuscated.ps1"
```

- 流程（V3.0.22 起**九步**）：Release 构建 → 第一层 `ThirdParty/kaleidoscope/Tools/obfuscate-host.ps1`
  （Obfuscar 2.2.50）同批改名 5 个模块（`IrisVision.exe` + `Kaleidoscope.Core/Stores/Security/Hsl.dll`）
  并断言敏感明文消失 → 未混淆依赖（UI 控件库 / 第三方 dll / config / `KxSecurityNative.dll`）
  补进暂存目录 `bin\Obfuscated-obf` → **第二层 ConfuserEx**
  （`ThirdParty/kaleidoscope/Tools/confuse-host.ps1`：anti tamper 方法体加密 + constants + ctrl flow +
  anti ildasm，**不改名**）→ **库 Release 加固**
  （`harden-release.ps1`：guard 版原生核 + 签名 `integrity.dat`，带 `VERSION` 行）→
  **代码签名**（signtool，V3.0.22 新增）→ **重算 `integrity.dat`**（签名改过字节，必须重算，
  并把 `x64|x86\SQLite.Interop.dll` 纳入保护）→ **IL 健康探针**（5 模块全量 JIT）+ 启动保活冒烟 →
  **明文扫描 + 发布目录白名单 + 发布包自检** → 打包
  `IrisVision\bin\IrisVision_{版本号}_release.zip`（版本号取最近 git tag；`Mapping.log` / `Confuser.log`
  只留在 `bin\Internal\` 内部排查用，**不在** `bin\Obfuscated\` 里、更不进发布包）。
- **发布目录纪律（P0，硬门禁）**：**只发 zip（或 zip 解出来的目录），绝不整目录拷贝 `bin\Obfuscated\`**
  ——发布脚本在打包前会断言"发布目录里除打包清单外没有任何文件"，多一个 `Mapping.log`
  就等于把 3700+ 条改名对照表送出去。混淆日志统一落 `bin\Internal\`。
- **代码签名（V3.0.22 新增，参考 RFIDPostPro 口径）**：第 6 步用 Windows SDK 的 `signtool`
  给最终二进制裁 Authenticode 签名。缺省自动生成**自签开发证书**
  （`%USERPROFILE%\.irisvision\irisvision-dev.pfx`，不入库、不进包）；正式 OV/EV 证书用
  `-CertPfx <pfx> -CertPwd <口令>` 覆盖（口令也可放 `<pfx>.pwd`），需要时间戳加 `-TimestampUrl`，
  完全不签名用 `-SkipSign`。**顺序红线**：`guard native 就位 → 签名 → 算清单哈希`——
  签名会改文件字节，排在清单之后会让完整性校验恒失败（软件被锁成未激活）。
- **两层混淆（V3.0.21 起，库 V2.11.5 工具链）**：Obfuscar 只改名 + 字符串 XOR，方法体 IL 仍可反编译；
  ConfuserEx 1.6.0 补上方法体加密（anti tamper）与常量/控制流混淆，且**不启用 rename**
  （改名已做过；反射/BAML/按类型名判断的契约不允许二次改名）。顺序红线：Obfuscar → 补依赖 →
  ConfuserEx → guard native → 签名 → 清单签名。工具放 `ThirdParty/kaleidoscope/Tools/ConfuserEx/`
  （库 gitignore 排除、不入库；缺失时发布脚本在构建前中止并提示下载）。
  ⚠️ **不要给 ConfuserEx 加 `anti debug` / `anti dump`**：实测与 IL 健康探针冲突
  （探针 JIT 完 exe 再加载 `Kaleidoscope.Core.dll` 时抛 BadImageFormat，发布链中止），
  且有现场误判风险——保持 4 项白名单。
- **Release 加固链（V3.0.20 接入，V3.0.21 升级到库 V2.11.5）**：
  - `harden-release.ps1` 编译 `KX_RELEASE_GUARD` 版 `KxSecurityNative.dll`（反调试 + 启动自校验 +
    内嵌独立完整性公钥，篡改任意受保护文件时启动自校验失败：`[integrity][FAIL]`），并签名
    **15 个受保护文件**（5 个混淆模块 + `Newtonsoft.Json.dll` / `NModbus.dll` / `HslCommunication.dll` /
    `Kaleidoscope.UI.WinForms.dll` / `System.Data.SQLite.dll` / `IrisVision.exe.config` / `hsl.dat` +
    `KxSecurityNative.dll` / `x64\SQLite.Interop.dll` / `x86\SQLite.Interop.dll`）生成 ECDSA P-256/SHA256 清单 `integrity.dat`（含 `VERSION` 行 =
    exe FileVersion 主.次.构建，托管/native 双侧比对防旧清单配新文件）；native 敏感明文扫描在编译期
    全部去明文。
  - **密钥分离与边界**：完整性签发私钥与激活码签发私钥**分离**——私钥放仓库
    `tools/IntegrityKey/*.key`（DPAPI 保护、`KXLSK2:` 前缀；`.gitignore` 排除，只在厂商电脑），
    对应公钥 `integrity-pubkey.txt` 入库且必须与宿主 csproj 注入的值一致（V3.0.23 起**构建期注入**，发布脚本构建前就断言，
    不同值直接中止）；也可用 `-KeyFile <路径>` 显式指定。私钥只传路径给库脚本，绝不复制进
    `bin\Obfuscated\` 或发布 zip。
  - **打包前复核**：`[7/7]` 调 `make-integrity.ps1 -Verify -TargetDir <OutDir> -Header "RFIDPOSTPRO-INTEGRITY-V1"
    -PubKeyB64 <公钥> -Version <版本>` 确认签名有效、15 个文件哈希一致且 VERSION 匹配，任一项不一致直接
    中止打包。发布包固定清单含 `integrity.dat`（不含 `Mapping.log`/`Confuser.log`/PDB/私钥/运行时配置）。
- **配置照库模板改写（库 V2.11.3）**：`IrisVision/obfuscar.xml` 的 4 占位符与模块清单来自库
  `ThirdParty/kaleidoscope/Tools/obfuscate-host.template.xml`（新增宿主模板）；库脚本同时提供
  `-ProjectDir <宿主工程目录>` 约定模式（自动取 `<目录>\obfuscar.xml` / `bin\Release` / `bin\Obfuscated`），
  本工程发布链仍显式传 `-Config`/`-InPath`/`-OutPath` + `-LogFile` 以固定对照表输出位置。
- **保护范围**：主 exe 与 4 个库分层 dll 同批混淆；`Kaleidoscope.UI.WinForms.dll`（宿主按类型名/命名空间过滤）、
  第三方 dll（Newtonsoft.Json / NModbus / HslCommunication / System.Data.SQLite）与原生核
  `KxSecurityNative.dll` 原样保留（但参与 `integrity.dat` 签名）。库版 Obfuscar 2.2.50 缓存于
  `ThirdParty/kaleidoscope/Tools/obfuscar/2.2.50`（库 gitignore 排除、不入库，离线机器需预置）。
- **IL 探针不可跳过**：`tools/Check-ObfuscatedIl.ps1` 对 5 个混淆目标全部方法强制 JIT，任何坏方法
  立即中止发布。`obfuscar.xml` 的 `HideStrings` 在 2.2.50 下已恢复 `true`（V3.0.21 实测两层处理后
  `TOTAL_METHODS=5308`、`BAD_METHODS=0`；旧版 2.2.010716 曾写坏 IL 导致 V2.18.10 现场事故），
  升级混淆器/ConfuserEx 或改配置后仍必须过探针。
- 混淆只改名/加密字符串、不改功能；`IrisVision.Models*` 与 `Kaleidoscope.Models*` 命名空间豁免
  （字段名 = appconfig.json 键名），保证旧配置可升级。
- 混淆版 PDB 失配无法断点，排查用 Debug 版 + `Logs\` 按天日志（V3.0.5 起为 **UTF-8 带 BOM**，
  记事本 / Windows PowerShell 可直接打开；每条日志写完即释放句柄，软件运行期间也能读）。

## 目录结构

```
IrisVision/                    工程根
├── Views/                     界面窗体（主窗体 / 系统配置 / 窗口点位 / 登录 / 报表 / 开发者模式…）
├── Controls/                  自绘控件（相机显示窗 + OK/NG 徽标 / 窗口点位格子 / 标题栏下拉菜单）
├── Services/                  业务编排与通讯（ProductionCoordinator / PlcService / 相机 / 扫码枪 / S7 / 报表）
├── Models/                    配置模型（AppConfig 全量配置）
├── Utils/                     ConfigStore / I18n / AppTheme / UiRound / UiLayout / 授权
├── libs/                      本地第三方 DLL（NModbus / Newtonsoft.Json），离线可编译
├── Resources/                 app.ico（exe 内嵌图标）+ hsl.dat（HSL 授权，不入库）
├── tools/                    IL 检查脚本 / 桌面快捷方式脚本 / DocShot 截图 harness
├── Config/                    运行时配置（不入库，首次启动自动生成）
└── bin/                       构建产物（不入库）
ThirdParty/kaleidoscope/       公共库子模块（按需分层引用；首次拉代码先 update --init）
docs/                          文档中心（见下）
```

## 文档中心

| 文档 | 用途 |
| --- | --- |
| `docs/IrisVision.md` | **主文档**：操作手册、系统总览、扫码枪/相机/PLC 通讯详情与寄存器定义、IP 参数速查、版本演进 |
| `docs/光阑视界操作员手册.md`(+pdf) | 现场操作员版：开机、看界面、生产流程、报警处置、点检与禁忌，大白话、每步配图 |
| `docs/光阑视界客户技术手册.md`(+pdf) | 客户技术工艺版：系统组成、账号权限、换型、点位程序配置、存图、MES 联调、排障 |
| `docs/光阑视界内部手册.md`(+pdf) | 内部版：权限矩阵、账号全流程、工艺知识、技术实现篇、交付清单 |
| `docs/S7-300_MES中转_上位机二次开发指南.md` | S7-300 缓冲区的点表、信号定义与施工步骤 |
| `docs/MES对接说明.md` | MES 侧对接要点 |
| `docs/上位机PLC通信接口定义文档.md` | PLC 侧对接视角的通讯接口定义 |
| `docs/上位机通讯封装范式.md` | 通讯架构技术总结（连接/心跳/重连/UI 解耦，跨项目可复用） |

## 给接手的开发者

- 文件一律 **UTF-8**；`Config/*.json`、`Logs/`、`bin/`、`obj/`、`MainSetting\LicenseState.ini` 不入库。
- **改动后必须构建验证**，并跑 `run-all.ps1`（构建 → 1785 条回归 → 795 条 UI 探针 → 两轮冒烟）；
  小改动可用 `-Module <别名>` / `-Only <方法名>` 只跑相关组（`-List` 查名字），**交付前仍须全量**；
  任一失败先分清"产品 bug"还是"约定变更"，再改。
- 通讯 / 握手 / 映射类改动必须同步 `docs/IrisVision.md` 对应章节与 `CHANGELOG.md`；
  新界面文本走 `I18n.T("中文","English")` 双语、构造末尾接 `AppTheme` 深浅主题。
- 混淆发布前检查 `obfuscar.xml`：**`IrisVision.Models*` 与 `Kaleidoscope.Models*` 命名空间必须在
  SkipNamespace 列表里**（配置字段名依赖属性名）、`OkNgBadge` 必须留在 SkipType；
  新增 `DllImport` 必须显式写 `EntryPoint`。
