using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using IrisVision.Models;
using IrisVision.Utils;
using NModbus;
using NModbus.Data;
using NModbus.Device;

namespace IrisVision.Services
{
    /// <summary>
    /// PLC 通讯服务（V1.12.11 起改为 Modbus TCP 从站）。
    ///
    /// 【角色反转】现场 PLC（汇川）做 Modbus TCP 主站，上位机做从站——
    ///   上位机监听本机 502 端口，等汇川主站 TCP 连入并读写上位机的保持寄存器区。
    ///   原方案是上位机做主站主动 ReadHoldingRegisters/WriteSingleRegister 读写 PLC，
    ///   现全部改为读写上位机自己的 SlaveDataStore 寄存器区（不发起任何 Modbus 请求）。
    ///
    /// 【Modbus 协议约束】Modbus 是主从问答协议，从站不能主动给主站发消息；
    ///   所有"上位机→PLC"的数据都靠 PLC 主站轮询来读上位机寄存器区。
    ///
    /// 【V2.7 协议（docs/IrisVision.md §5.5）：请求-结果-复位三拍式】
    ///   PLC 只写（上位机读）：40001 扫码请求(0/1)；相机通道【每台相机一路，V2.12.6】：
    ///   上相机 40002(1~255=点位)、下相机 40003（每台相机的请求/结果地址配在相机表
    ///   CameraConfig.PlcRequestAddress/PlcResultAddress，V2.13.4 起全量显式、不再按列表序号自动，
    ///   见 5.2）；
    ///   PLC 只读（上位机写）：40004 扫码结果；相机结果：上相机 40005、下相机 40006；
    ///                         40007 型号序号 + 40008~40012 产品型号(10 字符 ASCII，每寄存器 2 字符，高字节在前)。
    ///   一次完整握手：PLC 写请求≠0 → 上位机处理完写结果≠0 → PLC 读结果(扫码还读型号)并复位请求=0
    ///   → 上位机看到请求回 0 再复位结果=0，进入下一请求。扫码通道与各相机通道互斥串行处理。
    ///   【替代的旧协议（V1.12.11~V1.12.16，已全部删除）】D99 扫码到位/D100 相机到位/D101 开始/
    ///   D102 完成/D103~D108 配方/D110~112 计数——均不再使用；计数改为纯本地功能，
    ///   配方概念已删除（V2.9，配方由 PLC 侧按产品型号切换，上位机只传型号）。
    ///
    /// 【NModbus 3.0.83 API】TCP 从站用 ModbusTcpSlaveNetwork（不是 ModbusTcpSlave，本 fork 无此类），
    ///   构造 new ModbusTcpSlaveNetwork(TcpListener, IModbusFactory, IModbusLogger)；
    ///   从站实例 new ModbusSlave(unitId, SlaveDataStore, handlers)；network.AddSlave(slave) 挂载；
    ///   监听 network.ListenAsync(CancellationToken)（后台线程承载，Cancel 停止）；
    ///   DataStore 用 SlaveDataStore.HoldingRegisters(PointSource&lt;ushort&gt;)，读写走 ReadPoints/WritePoints
    ///   （无索引器，与主站 ReadHoldingRegisters 的 0-based 起始地址一致）。
    ///
    /// 【线程模型】从站监听在后台线程（ListenAsync 是异步 Task，在此 GetAwaiter().GetResult() 阻塞承载，
    ///   Cancel 退出）；DataStore 读写用 _lock 串行化（避免业务轮询与 PLC 写入并发竞态）；
    ///   业务层(ProductionCoordinator)仍用 PositionTimer 每 200ms 轮询请求寄存器，等价于原主动读 PLC。
    ///
    /// 【对外接口】ReadScanRequest/ReadCameraRequest（读 PLC 请求）、
    ///   WriteScanResult/WriteCameraResult/WriteProductModel（写结果/型号）、
    ///   ReadRegister/WriteRegister（功能测试通用读写）。语义：IsConnected/EnsureConnected 表示
    ///   "从站监听是否已就绪"，HasMasterConnected 表示"汇川主站是否已 TCP 连入"。
    /// </summary>
    public class PlcService : IDisposable
    {
        private readonly PlcConfig _cfg;
        private readonly object _lock = new object();

        // V2.14.14：当前产品型号（建站即写/切型号即写用）。
        // 背景：上位机写型号原本只在"收到 PLC 扫码请求→扫码通道推进"时触发，PLC 若不触发扫码
        // 流程就读不到型号区（40007=0、40008~40012=0）。为让 PLC 随时能读到当前型号，改为：
        //   ① 从站建站成功（EnsureConnected）后立即把本字段写入型号区（上电/断线重建/热更重建都覆盖）；
        //   ② MainForm 主界面切型号（SwitchModel）时更新本字段并立即写一次（见 MainForm.SwitchModel）。
        // 型号为空（配置缺/未设置）时建站即写跳过，避免覆盖 PLC 侧既有型号区。
        private string _currentModel = "";

        /// <summary>已释放标记：Dispose 后后台监听/轮询立即放弃</summary>
        private volatile bool _disposed;

        // ──────────────── Modbus TCP 从站资源（NModbus 3.0.83 API）────────────────
        private TcpListener _listener;
        private IModbusTcpSlaveNetwork _network; // 由 factory.CreateSlaveNetwork 创建（自带非 null logger）
        private IModbusSlave _slave;   // 由 factory.CreateSlave 创建（自带默认功能服务），不直接 new（见 EnsureConnected）
        private SlaveDataStore _dataStore;        // 直接持有 DataStore，便于业务层读写
        private CancellationTokenSource _cts;
        private Thread _listenThread;
        private volatile bool _listening;

        /// <summary>连接状态变化事件（UI 订阅刷新指示灯；语义=从站监听是否就绪）</summary>
        public event EventHandler<bool> ConnectionChanged;

        /// <summary>主站连入状态变化事件（V1.12.11 三态灯数据源；语义=汇川主站是否已 TCP 连入本机 502）</summary>
        public event EventHandler<bool> MasterConnectionChanged;

        /// <summary>当前是否已有 PLC 主站 TCP 会话连入（由后台轮询 Masters 维护，见 MasterPollTick）</summary>
        public bool HasMasterConnected { get; private set; }

        /// <summary>轮询"主站是否连入"的后台定时器（1s；从站网络 Masters 列表随主站连接/断开变化）</summary>
        private System.Threading.Timer _masterPollTimer;

        /// <summary>当前是否已就绪（从站监听已启动）。语义等价于原来的"已连上 PLC"。</summary>
        public bool IsConnected { get; private set; }

        public PlcService(PlcConfig cfg) => _cfg = cfg;

        /// <summary>日志/界面区分用标签：监听 IP:端口（多设备时能分清是哪台）</summary>
        public string IpLabel => $"{_cfg.IpAddress}:{_cfg.Port}";

        private bool _lastFailed; // 上一次监听启动是否失败（日志降噪）

        // V2.13.8：各相机"结果寄存器"地址（DataStore 索引）缓存，供上电/从站重建初始化时统一清 0。
        // 地址来自各相机配置 PlcResultAddress（0=未配置跳过），由 MainForm.BuildServices 注册。
        private readonly List<ushort> _cameraResultAddrs = new List<ushort>();

        // ──────────────── V3.0.13 PLC 主站写入追踪（排查"PLC 到底有没有写请求"用）────────────────
        // 只读观测：给从站保持寄存器 PointSource<ushort> 的 BeforeWrite 挂事件——实测 NModbus 3.0.83
        // 从站处理主站写请求时走显式接口 IPointSource<ushort>.WritePoints，会同步回调 BeforeWrite
        // （参数 = 起始地址 + 写入值数组）；主站 FC6 单写 / FC16 多写都能抓到，且发生在 NModbus 收到
        // 请求的当下，**不受 ProductionCoordinator 100ms 轮询采样间隔的限制**——即使 PLC 写
        // 40003=1 后毫秒级又写 0（窄脉冲，轮询必错过），两条值变化也会被记录。
        //   · 只记"写入值 != 写前值"的变化：PLC 等结果期间若周期重写同值不刷屏；
        //   · 上位机自身写入（WriteLocal/WriteLocalMulti）走 PointSource 公共方法（本 fork 不触发
        //     事件），且额外包一层 [ThreadStatic] `_localWriteDepth` 守卫，绝不误记成主站写入。
        //   · 日志格式：`PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）`
        //   · 现场排查口径（例：Z121-A 14 号窗口/下相机点位1 晚到或无图）：
        //       有 `D3: 0 → 1` → PLC 确实发过，往下查受理/相机/取图；
        //       只看到 `0 → 1` 紧接 `1 → 0`（间隔远小于轮询）→ PLC 发的是窄脉冲被撤回；
        //       整个等待窗口一条 D3 写入都没有 → PLC 根本没写 40003=1（查 PLC 梯形图条件）；
        //       看到别的地址（如 D4/D2/D99）被写入 → PLC 寄存器映射写错。
        // 处置语义：仅日志观测，不改任何协议/状态机；日志写盘失败由 LogHelper 吞掉，不影响主站应答。

        /// <summary>上位机自身写寄存器的线程内深度守卫（>0 时 OnMasterHoldingWrite 直接跳过，防误记为主站写入）</summary>
        [ThreadStatic] private static int _localWriteDepth;

        /// <summary>相机请求/结果寄存器语义名（V3.0.13：主站写入日志用；SetCameraResultAddresses 登记）</summary>
        private readonly Dictionary<ushort, string> _cameraRegNames = new Dictionary<ushort, string>();

        // ──────────────── V3.0.10 扫码结果（40004）写入审计（排查"PLC 读不到结果/结果被改"用）────────────────
        // 只读观测，不改协议、不改握手时序：每次写 40004 后记"写前→写入→立即回读"，
        // 并在 ~2s 后做一次延迟回读确认（线程池 Timer 一次性回调，绝不阻塞业务线程）。
        // 现场用途：① 立即回读不一致=从站未就绪/越界/未建站；② 延迟回读变了=被谁改写/清零（下一件复位、
        // 上电重建、外部写入），一眼分清"没写进去"与"写进去后被改掉"。

        /// <summary>一次性原因提示：无参 `WriteScanResult(int)` 下次写入时取用（取后即清，见 SetNextScanResultReason）</summary>
        private string _nextScanResultReason;

        /// <summary>延迟回读复查定时器（V3.0.10；一次性回调，每次写结果重新调度）</summary>
        private System.Threading.Timer _scanAuditTimer;

        /// <summary>延迟回读复查延迟毫秒（默认 2000；测试可反射改短，生产不配置）</summary>
        private int _scanResultAuditDelayMs = 2000;

        /// <summary>写入代次（每次写结果/CancelScanAudit 递增；延迟回调按代次一致性作废旧复查）</summary>
        private int _scanAuditGen;

        /// <summary>最近一次写入的期望值（延迟回读比对用，与 _scanAuditGen 同步在 _lock 内更新）</summary>
        private ushort _scanAuditExpected;

        /// <summary>最近一次延迟复查到期时刻（UTC Ticks；long.MaxValue=已取消，防旧排队回调提前误报）</summary>
        private long _scanAuditDueUtcTicks;

        /// <summary>
        /// 设置下一次无参 `WriteScanResult(int)` 的审计原因（V3.0.10）。
        /// 给必须保留字面 `_plc.WriteScanResult(0);` 的调用点（如 BeginScanChannel，㊳ 组源码契约锚点）
        /// 补原因用——写 0 前调本方法，无参重载取出后立即清空（一次性，不串到下一次写）。
        /// </summary>
        public void SetNextScanResultReason(string reason)
        {
            lock (_lock)
                _nextScanResultReason = reason;
        }

        /// <summary>
        /// 读当前扫码结果寄存器（40004，V3.0.10 只读观测）：返回 DataStore 里的实际值。
        /// 未建站/越界/零地址按 ReadLocal 口径返回 0，不抛异常。
        /// 用途：协调器 BeginScanChannel 区分"上一件残留"与"重建后从站残留"，以及现场排查。
        /// </summary>
        public int ReadScanResult()
        {
            if (_cfg == null || _cfg.ScanResultAddress <= 0) return 0;
            lock (_lock)
                return ReadLocal((ushort)_cfg.ScanResultAddress);
        }

        /// <summary>
        /// 注册各相机结果寄存器地址（V2.13.8，MainForm.BuildServices 建好相机后调用）：
        /// 供"上电/从站重建初始化"把上位机自己的相机结果寄存器清零（见 ResetResultRegisters）。
        /// 只收集 PlcResultAddress &gt; 0 的（0=未配置结果通道，跳过该台）。
        /// 热更时 PlcService 整体重建并重新注册（ApplyRuntimeConfig → BuildServices），地址不残留。
        /// </summary>
        public void SetCameraResultAddresses(IEnumerable<CameraConfig> cameras)
        {
            _cameraResultAddrs.Clear();
            _cameraRegNames.Clear();   // V3.0.13：同步刷新主站写入日志的寄存器语义名
            if (cameras == null) return;
            foreach (var cam in cameras)
            {
                if (cam == null) continue;
                if (cam.PlcResultAddress > 0)
                    _cameraResultAddrs.Add((ushort)cam.PlcResultAddress);
                string camName = string.IsNullOrWhiteSpace(cam.Name)
                    ? ("相机" + cam.CameraId) : cam.Name.Trim();
                if (cam.PlcRequestAddress > 0)
                    _cameraRegNames[(ushort)cam.PlcRequestAddress] = $"相机[{camName}] 拍照请求";
                if (cam.PlcResultAddress > 0)
                    _cameraRegNames[(ushort)cam.PlcResultAddress] = $"相机[{camName}] 拍照结果";
            }
        }

        /// <summary>
        /// 确保从站监听已启动（语义等价于原来的"确保连上 PLC"）。
        /// 监听已启动返回 true；监听启动失败(端口占用/权限等)返回 false，后台会重试。
        /// ★ 不在 UI 线程做阻塞网络 IO：监听启动是瞬时绑定，ListenAsync 在后台线程承载。
        /// </summary>
        public bool EnsureConnected()
        {
            if (_disposed) return false;
            // 【V3.0.25 授权管控增强】未激活 → 不与汇川 PLC 通讯。
            // 放在最前面（早于 "_listening && _network != null 就 return true" 的早退分支）：
            //   ① 未激活时**不新建**从站监听（根本不听 502 端口，PLC 主站连不上）；
            //   ② 已连接后授权失效（试用到期/指纹变化/每小时巡检翻面）时，把已建立的
            //      从站网络**真的断开** —— 否则"授权已失效但连接还在"等于管控形同虚设。
            if (!LicenseRuntime.CommsAllowed)
            {
                DisconnectForLicense();
                return false;
            }
            lock (_lock)
            {
                if (_listening && _network != null) return true;

                // 先清旧资源
                // ★ V2.14.23 热更断连修复：必须调用 _network.Dispose() 而不能只 Stop listener——
                //   NModbus 3.0.83 的 ModbusTcpSlaveNetwork 实现了 IDisposable，其 Dispose() 会停止
                //   TcpListener 并逐个关闭所有已连入的 PLC 主站 TCP 会话（ModbusMasterTcpConnection）。
                //   旧代码只 _listener.Stop() + _cts.Cancel()：_cts.Cancel 只触发 NModbus 取消回调
                //   Stop 监听器，已 accept 的 master socket 不会被关闭 → PLC 主站认为 TCP 连接还活着、
                //   不会重连新从站 → SettingsForm 保存（ApplyRuntimeConfig→_plc.Dispose→重建）后
                //   黄灯常亮、PLC 发请求上位机收不到。补上 _network.Dispose() 让旧主站 socket 真正
                //   关闭，PLC 立即感知断连并重新连入新从站，黄灯转绿。
                try { _cts?.Cancel(); } catch { }
                try { _network?.Dispose(); } catch { }    // 关旧从站网络（含全部 master 连接 + listener）
                try { _listener?.Stop(); } catch { }      // 双保险：network.Dispose 内部已 Stop listener
                StopMasterPoll();   // 停旧轮询，重建成功后重新启动（防旧 Timer 读半新 _network）
                CancelScanAudit();  // V3.0.10：停旧延迟回读复查，防旧复查落到重建后的新从站上误报
                _cts = null; _listener = null; _network = null; _slave = null; _dataStore = null;

                try
                {
                    // 监听绑定 IP：配置空/0.0.0.0 → 监听所有网卡；否则按配置 IP 绑定指定网卡
                    IPAddress ip = string.IsNullOrWhiteSpace(_cfg.IpAddress) || _cfg.IpAddress == "0.0.0.0"
                        ? IPAddress.Any
                        : IPAddress.Parse(_cfg.IpAddress);
                    _listener = new TcpListener(ip, _cfg.Port);

                    // 建从站数据区 + 从站实例
                    _dataStore = new SlaveDataStore();
                    // V3.0.13：挂主站写入追踪——PLC 主站每次写保持寄存器（FC6/FC16）都会同步回调，
                    // 记录"地址/协议号：写前值 → 写入值（语义名）"，补上"PLC 到底有没有写请求/是否写了
                    // 又立刻清 0"的观测盲区（详见字段区注释）。每次重建都是新 DataStore，旧订阅随旧对象丢弃。
                    _dataStore.HoldingRegisters.BeforeWrite += OnMasterHoldingWrite;
                    // ★ 不能 new ModbusSlave(unitId, dataStore, null) 直接 new：
                    //   NModbus 3.0.83 构造函数第三参 handlers(IEnumerable<IModbusFunctionService>)
                    //   要求非 null，传 null 会抛 ArgumentNullException → 从站监听启动失败、
                    //   界面永远没有 PLC 连接信息（日志表现"值不能为 null。参数名: handlers"）。
                    //   改用 factory.CreateSlave(unitId, dataStore)：工厂内部自动挂载全部默认
                    //   功能服务（03 读保持寄存器/06 写单个/10 写多个/15/16 等），
                    //   等价于旧注释"handlers 传 null 用默认功能码"的本意。
                    var factory = new ModbusFactory();
                    _slave = factory.CreateSlave(_cfg.UnitId, _dataStore);

                    // 建从站网络（一个监听端口可挂多个 UnitId 从站，本现场单从站够用）。
                    // ★ 用 factory.CreateSlaveNetwork(listener) 创建：工厂内部自动带上非 null 的
                    //   IModbusLogger，避免直接 new ModbusTcpSlaveNetwork(listener, factory, null)
                    //   因 logger 为 null 抛 ArgumentNullException（与上方 handlers 同类的坑）。
                    _network = factory.CreateSlaveNetwork(_listener);
                    _network.AddSlave(_slave);

                    // 启动监听（后台线程承载 ListenAsync，Cancel 控制停止）
                    _cts = new CancellationTokenSource();
                    _listening = true;
                    _listenThread = new Thread(ListenLoop)
                    {
                        IsBackground = true,
                        Name = "PlcSlaveListen"
                    };
                    _listenThread.Start();

                    _lastFailed = false;
                    SetConnected(true);
                    StartMasterPoll();   // 启动"主站连入"轮询（界面三态灯的数据源）
                    // V2.13.8：上电/从站重建初始化——把自己的结果寄存器先写 0。
                    // 现场需求：PLC 与上位机断电重启后，结果寄存器不能残留上次的 1/2/3 被误当新结果。
                    // 从站 DataStore 虽是新创建的（默认 0），但为防御"监听重建/异常残留"等场景，
                    // 显式把扫码结果（40004）与各相机结果（40005/40006…）清 0，PLC 主站上电读到
                    // 的一定是复位态。DataStore 已就绪（建站成功），写 0 一定有效。
                    ResetResultRegisters();
                    // V2.14.14：从站建站成功后立即把当前型号写进型号区（40007=序号 +
                    // 40008~40012=字符串）。背景：PLC 若不触发扫码流程,上位机原本只在扫码通道
                    // 推进时才写型号,PLC 读到的型号区恒为 0；现在建站即写,PLC 随时能读到当前型号。
                    // 型号为空时跳过（WriteProductModel("") 会写 0,没必要覆盖）。
                    if (_currentModel.Length > 0)
                        WriteProductModel(_currentModel);
                    LogHelper.Info($"PLC 从站监听已启动 {ip}:{_cfg.Port}（UnitId={_cfg.UnitId}），等待汇川主站连入");
                    return true;
                }
                catch (Exception ex)
                {
                    SetConnected(false);
                    StopMasterPoll();
                    CancelScanAudit();  // V3.0.10：重建失败取消待执行的延迟回读复查
                    try { _cts?.Cancel(); } catch { }
                    try { _network?.Dispose(); } catch { }    // V2.14.23：释放已创建的网络对象，防 master 残留
                    try { _listener?.Stop(); } catch { }
                    _cts = null; _listener = null; _network = null; _slave = null; _dataStore = null;
                    _listening = false;
                    if (!_lastFailed)
                    {
                        _lastFailed = true;
                        LogHelper.Warn($"PLC 从站监听启动失败 {_cfg.IpAddress}:{_cfg.Port}，原因：{ex.Message}");
                    }
                    return false;
                }
            }
        }

        /// <summary>
        /// 【V3.0.25 新增】因授权无效而断开与汇川 PLC 的通讯（**不销毁服务，只断连接**）。
        ///
        /// 【为什么"断开"不能省】
        ///   授权可能在软件运行期间失效（试用到期、设备指纹变化、完整性校验翻面），
        ///   若只拦"新建连接"，已建立的从站监听会一直挂着 —— PLC 侧照样能读写寄存器、
        ///   上位机照样在写结果，等于"授权已失效但管控没生效"。所以必须把连接真的断掉，
        ///   PLC 主站会感知到断连并重试，但本端已不再监听 → 连不进来。
        ///
        /// 【为什么复用 V2.14.23 那套清理顺序】
        ///   释放网络必须调 _network.Dispose()（NModbus 会停 TcpListener 并逐个关闭已连入的
        ///   master TCP 会话）；只 Stop listener 的话已 accept 的 master socket 会残留，
        ///   PLC 主站会以为连接还活着、不重连新从站。这套顺序在 EnsureConnected 里已踩过坑，
        ///   这里照抄，不要简化。
        /// </summary>
        public void DisconnectForLicense()
        {
            lock (_lock)
            {
                bool wasActive = _listening || _network != null || _listener != null;
                if (!wasActive) return;   // 已经是断开态：不重复清理、不重复打日志（每 2 秒会被调一次）
                try { _cts?.Cancel(); } catch { }
                try { _network?.Dispose(); } catch { }
                try { _listener?.Stop(); } catch { }
                StopMasterPoll();
                CancelScanAudit();   // V3.0.10：停掉待执行的延迟回读复查，防它落到重建后的新从站
                _cts = null; _listener = null; _network = null; _slave = null; _dataStore = null;
                _listening = false;
                SetConnected(false);   // 触发连接状态边沿事件 → 标题栏 PLC 灯转红
                LogHelper.Warn("授权无效：已断开与汇川 PLC 的通讯（从站监听已停止，PLC 主站将无法连入）");
            }
        }

        /// <summary>
        /// 从站监听后台循环：NModbus 3 的 ListenAsync 返回 Task（内部 accept 主站连接并处理请求），
        /// 在后台线程阻塞等待；Cancel/Dispose 时令其退出。
        /// </summary>
        private void ListenLoop()
        {
            try
            {
                _network.ListenAsync(_cts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { /* 正常停止：Dispose/重建触发 Cancel */ }
            catch (Exception ex)
            {
                if (!_disposed)
                    LogHelper.Warn($"PLC 从站监听异常退出：{ex.Message}");
            }
            finally
            {
                _listening = false;
                SetConnected(false);
            }
        }

        private void SetConnected(bool value)
        {
            if (IsConnected != value)
            {
                IsConnected = value;
                ConnectionChanged?.Invoke(this, value);
            }
        }

        // ════════════════ 主站连入检测（V1.12.11，三态灯数据源）════════════════

        /// <summary>
        /// 轮询"PLC 主站是否已连入"（后台 1s）：从站网络内部维护已连入的 TCP 主站列表（Masters），
        /// 边沿变化时触发 MasterConnectionChanged 事件并记日志，UI 据此点亮三态灯。
        /// 【为什么需要它】从站模式下 IsConnected 只表示"监听已就绪"，主站连没连进来是另一回事；
        ///   没有这个检测，界面永远无法知道"PLC 主站是否真的在通讯"（无法主动 ping/连 PLC）。
        /// 【V2.10.5 KeepAlive】NModbus 从站对主站会话不设 keepalive、读循环阻塞等待请求——
        ///   汇川主站拔网线/断电（静默断连，无 FIN/RST）时死会话不会自动从 Masters 清理，
        ///   三态灯会一直停在"主站已连"绿。这里遍历 Masters 给每个主站会话启用 TCP KeepAlive
        ///   （幂等），TCP 栈判死后会话读写异常、NModbus 会自动踢掉该会话 → 下一次轮询 Masters
        ///   Count 归零 → 三态灯转红，主站恢复连入后再转绿。
        /// </summary>
        private void MasterPollTick(object state)
        {
            if (_disposed) return;
            bool has = false;
            try
            {
                var nw = _network;
                if (nw != null && nw.Masters != null && nw.Masters.Count > 0)
                {
                    has = true;
                    // V2.10.5：给每个已连入的主站会话启用 KeepAlive（幂等，重复调用无害）
                    foreach (var master in nw.Masters)
                        TcpKeepAlive.Configure(master);
                }
            }
            catch { /* 网络对象可能正被重建，下个周期再读 */ }

            if (has != HasMasterConnected)
            {
                HasMasterConnected = has;
                MasterConnectionChanged?.Invoke(this, has);
                LogHelper.Info(has
                    ? $"PLC 主站已连入从站（{IpLabel}），通讯建立"
                    : $"PLC 主站连接已断开（{IpLabel}），等待主站重新连入");
            }
        }

        /// <summary>启动"主站连入"轮询（监听启动成功后调用；1s 周期）。</summary>
        private void StartMasterPoll()
        {
            if (_masterPollTimer == null)
                _masterPollTimer = new System.Threading.Timer(MasterPollTick, null, 0, 1000);
            else
                _masterPollTimer.Change(0, 1000);
        }

        /// <summary>停止"主站连入"轮询（资源重建/Dispose 时调用，防残留后台轮询读已释放对象）。</summary>
        private void StopMasterPoll()
        {
            try { _masterPollTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); } catch { }
        }

        // ════════════════ V2.7 协议业务方法（读写自己 DataStore，方向见类注释）════════════════

        /// <summary>
        /// 读取扫码请求（V2.7，PLC 写协议 40001 = 索引 1）：返回是否 PLC 请求扫码。
        /// 读到 true 表示 PLC 把 40001 置 1、要求上位机触发扫码枪取 SN；
        /// 处理完成并写结果后由 ProductionCoordinator 等 PLC 复位请求回 0。
        /// </summary>
        public bool ReadScanRequest(out bool requested)
        {
            requested = false;
            lock (_lock)
            {
                if (_dataStore?.HoldingRegisters == null) return false;
                requested = ReadLocal(_cfg.ScanRequestAddress) != 0;
                return true;
            }
        }

        /// <summary>写扫码结果（V2.7，上位机写索引 4 = 协议 40004，PLC 来读）：0=默认/复位，1=扫码OK，2=扫码NG。
        /// 【V2.16.4 零地址守卫】ScanResultAddress=0（脏配置/未配置）时跳过不写——协议地址从 D1 起，
        /// 没有 D0，直写会污染 DataStore[0] 且真正的 40004 永远没值（PLC 死等）。与 WriteCameraResult
        /// 的 addr>0 守卫、ResetResultRegisters 的 ScanResultAddress>0 守卫同语义，三处一致。
        /// 【V3.0.10】无参版本保留签名（㊳ 组源码断言要求业务方保留字面 `_plc.WriteScanResult(0);`），
        /// 原因取自 `SetNextScanResultReason` 设的一次性提示，取出即清；实际写走带原因重载。</summary>
        public void WriteScanResult(int code)
        {
            string reason;
            lock (_lock)
            {
                reason = _nextScanResultReason;
                _nextScanResultReason = null;
            }
            WriteScanResult(code, reason);
        }

        /// <summary>
        /// 写扫码结果并记入审计（V3.0.10，不改协议/不改握手时序，只加观测日志）：
        ///   ① 在 `_lock` 内一次完成"写前值 → 写入 → 立即回读"，保证三次取样不被并发写插队；
        ///   ② 锁外打审计 Info：`扫码结果写入审计：D4（协议 40004）写前=X → 写入=Y → 立即回读=Z（原因=…）`；
        ///   ③ 立即回读 ≠ 写入值时追加 Warn（从站未就绪/越界/未建站，说明这次根本没写进去）；
        ///   ④ 重新调度 ~2s 后的一次性延迟回读复查（见 ScheduleScanAuditLocked / ScanAuditTick），
        ///      用于区分"没写进去"与"写进去后被改掉/清零"。
        /// 日志拼装与写盘都在锁外（LogHelper 每条打开-追写-关闭有磁盘开销，绝不持锁写盘）。
        /// </summary>
        /// <param name="code">写入值：0=未扫码/复位，1=OK，2=失败</param>
        /// <param name="reason">本次写入的业务原因（进审计日志；空/null 记"未指定"）</param>
        public void WriteScanResult(int code, string reason)
        {
            if (_cfg == null || _cfg.ScanResultAddress <= 0) return;
            ushort addr = (ushort)_cfg.ScanResultAddress;
            ushort prev;
            ushort actual;
            lock (_lock)
            {
                prev = ReadLocal(addr);
                WriteLocal(addr, (ushort)code);
                actual = ReadLocal(addr);       // 立即回读：验真的落到 DataStore（从站未建站时写无效）
                ScheduleScanAuditLocked((ushort)code);
            }
            string why = string.IsNullOrEmpty(reason) ? "未指定" : reason;
            // V3.0.22：协议号换算下沉 native（基准常量不在托管程序集里）；native 不可用时显示"—"。
            int protoNo = ProtocolAudit.ProtocolNo(addr);
            string audit = $"扫码结果写入审计：D{addr}（协议 {(protoNo > 0 ? protoNo.ToString() : "—")}）写前={prev} → 写入={code} → 立即回读={actual}（原因={why}）";
            LogHelper.Info(audit);
            if (actual != (ushort)code)
                LogHelper.Warn(audit + "；立即回读与写入不一致（从站未就绪/越界/未建站）");
            // V3.0.22：协议审计（结果码语义校验 + native 审计封印）。旁路，不影响写入与节拍。
            ProtocolAudit.AuditResult(ProtocolAudit.KindScanResult, code, "扫码结果");
        }

        /// <summary>
        /// 调度延迟回读复查（V3.0.10；必须在 `_lock` 内调用）：
        /// 每次写 40004 都递增代次并重新 `Change(delay, Infinite)`，旧复查自动作废（代次不一致/到期时刻被推后）；
        /// Timer 首次写时惰性创建（Dispose 时释放）。回调只读一次寄存器并打一条日志，不改任何业务状态。
        /// </summary>
        private void ScheduleScanAuditLocked(ushort expected)
        {
            int delay = Math.Max(1, _scanResultAuditDelayMs);
            _scanAuditExpected = expected;
            Interlocked.Increment(ref _scanAuditGen);
            Interlocked.Exchange(ref _scanAuditDueUtcTicks,
                DateTime.UtcNow.Ticks + (long)delay * TimeSpan.TicksPerMillisecond);
            try
            {
                if (_scanAuditTimer == null)
                    _scanAuditTimer = new System.Threading.Timer(ScanAuditTick, null, delay, System.Threading.Timeout.Infinite);
                else
                    _scanAuditTimer.Change(delay, System.Threading.Timeout.Infinite);
            }
            catch { /* 定时器异常不影响主流程写入 */ }
        }

        /// <summary>
        /// 延迟回读复查回调（V3.0.10，线程池线程）：约 2s 后回读 40004 并与本次写入值比对。
        /// 三重守卫：① 已释放/已取消返回；② 到期时刻未到（旧调度排队回调提前到）返回；
        /// ③ 锁内读值前后代次一致才落日志（期间又有新写入/重建/取消，本次复查作废）。
        /// 结果：一致 → Info"扫码结果延迟回读确认"；被改掉 → Warn"扫码结果延迟回读异常"。
        /// </summary>
        private void ScanAuditTick(object state)
        {
            if (_disposed) return;
            string msg = null;
            bool warn = false;
            int delay = Math.Max(1, _scanResultAuditDelayMs);
            lock (_lock)
            {
                if (_disposed) return;
                if (_cfg == null || _cfg.ScanResultAddress <= 0) return;
                long due = Interlocked.Read(ref _scanAuditDueUtcTicks);
                if (due == long.MaxValue || DateTime.UtcNow.Ticks < due) return;  // 已取消或旧调度提前到
                if (_dataStore?.HoldingRegisters == null) return;
                int gen = _scanAuditGen;
                ushort expected = _scanAuditExpected;
                ushort cur = ReadLocal((ushort)_cfg.ScanResultAddress);
                if (gen != _scanAuditGen) return;  // 读值期间又被重调度/取消：作废
                if (cur == expected)
                    msg = $"扫码结果延迟回读确认：写入 {expected} 后约 {delay}ms 回读仍为 {cur}（40004 未被改写）";
                else
                {
                    warn = true;
                    msg = $"扫码结果延迟回读异常：写入 {expected} 后约 {delay}ms 回读变为 {cur}（40004 被改写/清零）";
                }
            }
            if (msg != null)
            {
                if (warn) LogHelper.Warn(msg); else LogHelper.Info(msg);
            }
        }

        /// <summary>
        /// 取消待执行的延迟回读复查（V3.0.10；无锁安全，可在 Dispose 锁外强停路径调用）：
        /// 递增代次 + 到期时刻置最大值 + Timer 停表——从站重建/释放后旧复查绝不落到新从站上误报。
        /// </summary>
        public void CancelScanAudit()
        {
            Interlocked.Increment(ref _scanAuditGen);
            Interlocked.Exchange(ref _scanAuditDueUtcTicks, long.MaxValue);
            try { _scanAuditTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); } catch { }
        }

        /// <summary>读某台相机的拍照请求（V2.12.6 起每台相机一路通道）：返回点位编号（1~255），0=无请求。
        /// 【V2.13.4 起地址全部显式】请求地址 = 相机配置 PlcRequestAddress（不再按列表序号自动推导）：
        ///   0=未配置该相机通道 → 按"无请求"返回、不误判（新增相机不填地址就不参与轮询）。
        /// 处理完成并写结果后由 ProductionCoordinator 等 PLC 复位请求回 0。</summary>
        /// <param name="cam">相机配置（携带 PLC 请求地址；null 安全）</param>
        public bool ReadCameraRequest(CameraConfig cam, out int stationNo)
        {
            stationNo = 0;
            ushort addr = (ushort)(cam?.PlcRequestAddress > 0 ? cam.PlcRequestAddress : 0);
            if (addr == 0) return true;   // 未配置通道：视为无请求，不占资源不误报
            lock (_lock)
            {
                if (_dataStore?.HoldingRegisters == null) return false;
                stationNo = ReadLocal(addr);
                return true;
            }
        }

        /// <summary>写某台相机的拍照结果（V2.12.6 起每台相机一路通道）：0=默认/复位，1=OK，2=NG，
        /// 3=点位禁用跳过。结果地址 = 相机配置 PlcResultAddress（不再按列表序号自动推导）；
        /// 0=未配置结果通道 → 跳过该台（不写、也不报错）。
        /// 【V3.0.22】写完顺手做一次协议审计（结果码语义校验 + native 审计封印），旁路不影响生产。</summary>
        public void WriteCameraResult(CameraConfig cam, int code)
        {
            ushort addr = (ushort)(cam?.PlcResultAddress > 0 ? cam.PlcResultAddress : 0);
            if (addr > 0) WriteLocalSafe(addr, (ushort)code);
            ProtocolAudit.AuditResult(ProtocolAudit.KindCameraResult, code, "相机结果");
        }

        /// <summary>
        /// 设置当前产品型号（V2.14.14）：更新内部 `_currentModel`。
        /// 【调用时机】MainForm 组装服务时传入初始型号（BuildServices），主界面切型号（SwitchModel）
        /// 时更新并立即写型号区。从站建站成功（EnsureConnected）时也会用本字段把当前型号写进型号区，
        /// 让 PLC 在不触发扫码流程的情况下也能读到当前型号（见 EnsureConnected 内建站即写逻辑）。
        /// </summary>
        /// <param name="model">当前产品型号（如 "U171-A"），为空则建站即写跳过（不覆盖 PLC 侧型号区）</param>
        public void SetCurrentModel(string model)
        {
            _currentModel = model ?? "";
        }

        /// <summary>
        /// 写产品型号（V2.14.13 协议升级）：
        ///   ① 型号序号 → `ProductModelIndexAddress`（默认索引 7 = 协议 40007）：按型号名查
        ///      `_cfg.ModelIndexes` 映射表得序号（默认 Z121-A/B/C=1、U171-A=2），型号没配序号写 0；
        ///   ② 型号 ASCII 字符串 → `ProductModelAddress` 起（默认索引 8 = 协议 40008，连续
        ///      ProductModelLen 个寄存器），编码规则见 `PackAsciiToRegisters`（V2.15.17 抽公共）。
        /// 型号为空时序号与型号区都写 0（PLC 读到空型号），不崩。
        ///
        /// 【V3.0.24 改动：native 打包失败时序号与型号区一起清 0】
        ///   打包规则只在 native；native 不可用（发布包缺 dll / 被隔离 / 被篡改 → 守卫失败）
        ///   时，Release 版没有托管兜底，只能"不写型号"。此时**必须把序号也清 0**：
        ///   若只清型号区、序号仍写真实值，PLC 侧会看到"序号=2（U171-A）但型号字符串是空的"
        ///   这种半截状态 —— 现场按序号查到的型号与实际读到的名字对不上，比彻底清 0 更难排查，
        ///   而且 PLC 可能仍按序号选型继续跑。清 0 = 明确"上位机没给型号"，让 PLC 侧能拒绝生产。
        /// </summary>
        /// <param name="model">产品型号（如 "Z121-A"），超长自动截断</param>
        /// <returns>true=已写入；false=从站未就绪，或 native 协议层不可用（型号区已清 0）</returns>
        public bool WriteProductModel(string model)
        {
            lock (_lock)
            {
                if (_dataStore?.HoldingRegisters == null) return false;

                // ② 型号 ASCII（协议 40008 起）：寄存器数钳位 1~20 防异常配置，打包走公共方法
                int len = Math.Max(1, Math.Min(20, _cfg.ProductModelLen));
                ushort[] regs;
                bool packed = TryPackAsciiToRegisters(model, len, out regs);
                if (!packed)
                {
                    // native 不可用：型号区写全 0（= 明确"未配置"），且下面的序号也一并清 0。
                    regs = new ushort[len];
                }

                // ① 型号序号（协议 40007）：查"型号→序号"映射，命中写序号、未命中写 0
                int modelIndex = ResolveModelIndex(model);
                if (!packed) modelIndex = 0;   // 打包失败 → 序号一起清 0（避免半截状态）
                if (_cfg.ProductModelIndexAddress > 0)
                    WriteLocal(_cfg.ProductModelIndexAddress, (ushort)modelIndex);

                WriteLocalMulti(_cfg.ProductModelAddress, regs);
                // V3.0.22：型号下发留痕（native 审计封印；型号字符串本身不进日志）
                ProtocolAudit.AuditModelWrite(len);
                return packed;
            }
        }

        /// <summary>
        /// 把字符串按协议打包成寄存器数组（V2.15.17 自 WriteProductModel 抽出；V2.18.22 删除 SN 写入后
        /// 仅型号使用）：每寄存器存 2 个 ASCII 字符——高字节=前一字符、低字节=后一字符；
        /// 不足 regCount×2 个字符的尾部补 0x00（PLC 以 0x00 作字符串结束符）；超长的截断丢弃并返回。
        /// 非 ASCII 字符会被 Encoding.ASCII 替成 '?'（0x3F），条码/型号正常全为 ASCII 不受影响。
        ///
        /// 【V3.0.22 协议下沉】打包**规则**已下沉到 native（KxSecurityNative 序号 26
        /// `KxLicPlcPackModel`）：协议细节不再留在托管程序集里，脱壳也读不到，
        /// 改托管代码也改不动打包规则。
        ///
        /// 【V3.0.24 托管兜底收口（本次改动）】之前 native 不可用时还有一份**托管兜底副本**
        /// （发布版也带着它）→ "协议规则只在 native"这条承诺打折：逆向者读托管 IL 就能看懂
        /// 型号打包规则。现在：
        ///   • **Release（发布版）**：**没有任何托管兜底** —— 本方法在 native 不可用时返回全 0，
        ///     由调用方（WriteProductModel）把型号序号与型号区**一起清 0**。
        ///     编译期就剔除，发布产物里根本不存在这份规则（物理级收口，不是靠约定）。
        ///   • **Debug（开发版）**：保留同口径兜底（见 `PlcModelPackFallback`，该文件整体
        ///     被 `#if DEBUG` 包住，Release 编译产出零个类型），保证开发机没编译出
        ///     `KxSecurityNative.dll` 时仍能写型号、不卡住开发链路。
        ///   两条路径的口径**逐字节一致**，由回归用例（TestRunner ㊷ 组）持续比对守着。
        ///
        /// 【native 不可用 = 部署事故，按 fail-safe 处理】
        ///   典型成因：发布包缺 `KxSecurityNative.dll`、被安全软件隔离、或被篡改导致守卫失败。
        ///   此时**宁可让 PLC 明确读到"没有型号"（停线）**，也不要按上一个型号继续生产出错的货
        ///   —— 所以是"清 0"而不是"保持旧值"。
        /// </summary>
        /// <param name="text">待写入的字符串（null 安全，按空串处理=全 0）</param>
        /// <param name="regCount">目标寄存器个数（调用方已钳位）</param>
        /// <returns>寄存器数组；native 不可用且为 Release 构建时返回全 0（= 明确"未配置"）</returns>
        private static ushort[] PackAsciiToRegisters(string text, int regCount)
        {
            ushort[] regs;
            if (TryPackAsciiToRegisters(text, regCount, out regs)) return regs;
            return new ushort[Math.Max(0, regCount)];
        }

        /// <summary>
        /// 【V3.0.24】按协议把字符串打包成寄存器数组，并**明确告知是否打包成功**。
        /// 规则只在 native（KxSecurityNative 序号 26 `KxLicPlcPackModel`）；
        /// Debug 构建另有同口径的托管兜底（`PlcModelPackFallback`，Release 下不存在）。
        /// </summary>
        /// <param name="text">待写入的字符串（null 安全，按空串处理=全 0）</param>
        /// <param name="regCount">目标寄存器个数（调用方已钳位 1~20）</param>
        /// <param name="registers">打包结果；失败时为 null（由调用方决定写什么）</param>
        /// <returns>true=打包成功；false=native 不可用（Release 下调用方须按"未配置"处理）</returns>
        private static bool TryPackAsciiToRegisters(string text, int regCount, out ushort[] registers)
        {
            registers = null;
            if (ProtocolAudit.TryPackModel(text, regCount, out registers)) return true;

#if DEBUG
            // Debug 开发兜底：native 没就绪时（本地还没编译出 KxSecurityNative.dll 等）
            // 用同口径的托管实现顶上，保证研发自用版本不会卡在"PLC 读不到型号"。
            // 【这段代码在 Release 编译期被完全剔除 —— 发布产物里不存在第二份协议规则。】
            LogHelper.Warn("[协议] native 型号打包不可用，Debug 构建走托管兜底");
            registers = PlcModelPackFallback.Pack(text, regCount);
            return true;
#else
            // Release 发布版：**不写任何托管协议规则**。此处只报最严重级别的错，
            // 具体"写什么"由调用方决定（本工程选择：型号序号与型号区一起清 0）。
            LogHelper.Error("[协议] native 型号打包不可用（发布版无托管兜底，型号规则只在 native）：" +
                            "请检查发布包内 KxSecurityNative.dll 是否齐全/被改/被安全软件隔离。" +
                            "本次不写型号，PLC 侧会读到空型号（宁停线也不按旧型号生产错货）。");
            registers = null;
            return false;
#endif
        }

        /// <summary>
        /// 按型号名查"型号→PLC 序号"映射（V2.14.13）：在 `_cfg.ModelIndexes` 里忽略大小写匹配
        /// 型号名，命中返回该型号序号（&gt;0）；型号为空/没配序号返回 0（PLC 端视为未配置）。
        /// </summary>
        private int ResolveModelIndex(string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return 0;
            var item = _cfg?.ModelIndexes?.FirstOrDefault(m =>
                m != null && string.Equals(m.ModelName, model.Trim(), StringComparison.OrdinalIgnoreCase));
            return item != null && item.ModelIndex > 0 ? item.ModelIndex : 0;
        }

        // ──────────────── 通用 D 地址读写（开发者模式窗体 DeveloperModeForm 用）────────────────
        // 从站模式下"读/写 PLC 任意寄存器"改为读写上位机自己 DataStore 寄存器区，
        // 验证从站数据存储读写正常（PLC 主站随后会读到这些值）。

        /// <summary>通用读：读取指定 D 地址的单个保持寄存器（自己 DataStore）。
        /// 从站未就绪（DataStore 为 null）返回 false，避免功能测试误报"读到 0"为成功（V1.12.13）。</summary>
        public bool ReadRegister(ushort dAddress, out ushort value)
        {
            lock (_lock)
            {
                if (_dataStore?.HoldingRegisters == null) { value = 0; return false; }
                value = ReadLocal(dAddress);
                return true;
            }
        }

        /// <summary>通用写：写入指定 D 地址的单个保持寄存器（自己 DataStore）。
        /// 从站未就绪（DataStore 为 null）返回 false，避免功能测试误报写入成功（V1.12.13）。</summary>
        public bool WriteRegister(ushort dAddress, ushort value)
        {
            lock (_lock)
            {
                if (_dataStore?.HoldingRegisters == null) return false;
                WriteLocal(dAddress, value);
                return true;
            }
        }

        // ════════════════ 本地 DataStore 读写（核心：不发起 Modbus 请求）════════════════

        /// <summary>
        /// 读自己 DataStore 的保持寄存器（单个）。
        /// ★ 地址说明（V2.12.3 定稿，替换 V2.12.2 的"减 40000 换算"）：
        ///   PLC(汇川) 主站按【协议号】写/读（40001 扫码请求、40002 上相机请求、40003 下相机请求…），
        ///   NModbus 从站 DataStore 的 ReadPoints(start) 的 start 是【DataStore 索引】，
        ///   现场实测 PLC 写协议 40002 → DataStore[2]（功能测试页 txtReadAddr 填 2 即读到）。
        ///   所以【配置里的地址字段直接存索引】（协议号 = 索引 + 40000），这里拿到地址就是索引，
        ///   直接用、不做任何换算（协议号 → 索引 的 40000 段操作已删除，填 2 就是 2）。
        /// </summary>
        private ushort ReadLocal(ushort address)
        {
            var regs = _dataStore?.HoldingRegisters;
            if (regs == null) return 0;
            try
            {
                ushort[] arr = regs.ReadPoints(address, 1);
                return (arr != null && arr.Length > 0) ? arr[0] : (ushort)0;
            }
            catch
            {
                // 越界/未就绪：返回 0，不崩（PLC 可能尚未连入、DataStore 未就绪）
                return 0;
            }
        }

        private void WriteLocal(ushort address, ushort value)
        {
            var regs = _dataStore?.HoldingRegisters;
            if (regs == null) return;
            // V3.0.13：标上位机自身写入（即使改走接口路径触发 BeforeWrite，也不误记成主站写入）
            _localWriteDepth++;
            try
            {
                regs.WritePoints(address, new ushort[] { value });
            }
            catch
            {
                // 越界：吞掉，不崩（保持与 ReadLocal 一致的容错策略）
            }
            finally { _localWriteDepth--; }
        }

        private bool WriteLocalMulti(ushort address, ushort[] values)
        {
            var regs = _dataStore?.HoldingRegisters;
            if (regs == null) return false;
            _localWriteDepth++;
            try
            {
                regs.WritePoints(address, values);
                return true;
            }
            catch
            {
                // 越界：吞掉，不崩（返回 false 让调用方决定要不要记日志）
                return false;
            }
            finally { _localWriteDepth--; }
        }

        /// <summary>
        /// PLC 主站写保持寄存器回调（V3.0.13，只读观测；运行在 NModbus 从站处理线程，同步于收到写请求时）。
        /// 由 `_dataStore.HoldingRegisters.BeforeWrite` 触发（FC6 单写 / FC16 多写都会回调），参数给起始地址
        /// 与写入值数组。这里读一次"写前值"（同线程重入 PointSource 锁安全），只对"写入值 != 写前值"的
        /// 寄存器打一条 Info：`PLC 主站写入 D3（协议 40003）: 0 → 1（相机[下相机] 拍照请求）`。
        /// 过滤同值重复写（PLC 周期保持重写同值不刷屏）；上位机自身写入由 `_localWriteDepth` 排除。
        /// 读写前值/打日志任何异常都被吞掉，绝不影响从站正常写入与应答。
        /// </summary>
        private void OnMasterHoldingWrite(object sender, PointEventArgs<ushort> e)
        {
            if (_localWriteDepth > 0 || _disposed) return;
            var pts = e?.Points;
            if (pts == null || pts.Length == 0) return;

            ushort start = e.StartAddress;
            ushort[] before = null;
            try
            {
                var regs = _dataStore?.HoldingRegisters;
                if (regs != null) before = regs.ReadPoints(start, (ushort)pts.Length);
            }
            catch { /* 读不到写前值按 0 记，绝不影响主站写入 */ }

            for (int i = 0; i < pts.Length; i++)
            {
                int addrInt = start + i;
                if (addrInt < 0 || addrInt > ushort.MaxValue) continue;
                ushort addr = (ushort)addrInt;
                ushort oldVal = (before != null && i < before.Length) ? before[i] : (ushort)0;
                ushort newVal = pts[i];
                if (oldVal == newVal) continue;   // 同值重复写不记（防 PLC 周期重写刷屏）

                string name = DescribeRegister(addr);
                string tag = string.IsNullOrEmpty(name) ? "未登记地址" : name;
                try
                {
                    // V3.0.22：协议号换算下沉 native（基准常量不在托管程序集里）
                    int protoNo = ProtocolAudit.ProtocolNo(addr);
                    LogHelper.Info($"PLC 主站写入 D{addr}（协议 {(protoNo > 0 ? protoNo.ToString() : "—")}）: {oldVal} → {newVal}（{tag}）");
                }
                catch { /* 日志异常不影响从站应答 */ }
            }
        }

        /// <summary>
        /// 寄存器语义名（V3.0.13 主站写入日志用）：协议请求/结果/型号区按配置字段判，相机请求/结果按
        /// SetCameraResultAddresses 登记的名称；都不命中返回 null（日志标"未登记地址"——写错地址一眼可见）。
        /// </summary>
        private string DescribeRegister(ushort addr)
        {
            if (_cfg != null)
            {
                if (_cfg.ScanRequestAddress > 0 && addr == _cfg.ScanRequestAddress) return "扫码请求";
                if (_cfg.ScanResultAddress > 0 && addr == _cfg.ScanResultAddress) return "扫码结果";
                if (_cfg.ProductModelIndexAddress > 0 && addr == _cfg.ProductModelIndexAddress) return "型号序号";
                if (_cfg.ProductModelAddress > 0)
                {
                    int len = Math.Max(1, Math.Min(20, _cfg.ProductModelLen));
                    if (addr >= _cfg.ProductModelAddress && addr < _cfg.ProductModelAddress + len)
                        return "产品型号字符串";
                }
            }
            string name;
            if (_cameraRegNames.TryGetValue(addr, out name)) return name;
            return null;
        }

        /// <summary>带日志的本地写（业务关键寄存器写入失败时记一条，便于发现 DataStore 未就绪）。</summary>
        private void WriteLocalSafe(ushort address, ushort value)
        {
            try
            {
                lock (_lock)
                    WriteLocal(address, value);
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"写本地寄存器 D{address} 失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 上电/从站重建初始化：把自己（上位机）的结果寄存器全部先写 0（V2.13.8）。
        /// 【背景】现场要求"PLC 与上位机都把自己的结果寄存器先写 0，防止断电重启后残留旧值
        ///   （上次的 1/2/3）被误当成新结果"。PLC 侧由 PLC 梯形图上电清 0；上位机侧就是本方法：
        ///   从站监听一就绪，把扫码结果（ScanResultAddress，协议 40004）与各相机结果
        ///   （PlcResultAddress，协议 40005/40006…）清 0，PLC 主站连入后读到的一定是复位态。
        /// 【调用时机】EnsureConnected 每次成功重建从站后调用（覆盖软件启动、断线重建、热更重建）；
        ///   正常监听期间不重复调用（幂等写 0，无害）。DataStore 未就绪时 WriteLocalSafe 静默忽略。
        /// </summary>
        private void ResetResultRegisters()
        {
            if (_cfg != null && _cfg.ScanResultAddress > 0)
                WriteScanResult(0, "上电/从站重建");
            foreach (var addr in _cameraResultAddrs)
                WriteLocalSafe(addr, 0);
            LogHelper.Info("上电初始化：上位机结果寄存器已全部复位为 0（扫码结果 + " +
                _cameraResultAddrs.Count + " 个相机通道；原因=上电/从站重建）");
        }

        /// <summary>
        /// 清掉从站监听资源，强制下次 EnsureConnected 完整重建。
        /// 【必须在 lock 内调用】
        /// ★ V2.14.23 热更断连修复：必须调用 _network.Dispose() 而不能只 Stop listener——
        ///   NModbus 3.0.83 的 ModbusTcpSlaveNetwork.Dispose() 会关闭所有已连入的 PLC 主站 TCP 会话
        ///   （ModbusMasterTcpConnection）。旧代码只 _listener.Stop() + _cts.Cancel()，已 accept 的
        ///   master socket 不会被关闭，PLC 主站误以为连接仍活着、不重连新从站 → 热更后黄灯常亮、
        ///   请求收不到（详见 EnsureConnected 顶部注释）。这里 Dispose 掉旧网络，PLC 立即断连重连。
        /// </summary>
        private void ResetConnection()
        {
            _listening = false;
            try { _cts?.Cancel(); } catch { }
            try { _network?.Dispose(); } catch { }    // 关旧从站网络（含全部 master 连接 + listener）
            try { _listener?.Stop(); } catch { }      // 双保险：network.Dispose 内部已 Stop listener
            StopMasterPoll();
            CancelScanAudit();                        // V3.0.10：同步取消延迟回读复查
            _cts = null; _listener = null; _network = null; _slave = null; _dataStore = null;
        }

        public void Dispose()
        {
            _disposed = true;
            // 限时抢锁：后台监听线程可能正阻塞在 ListenAsync 上，Cancel 会让其退出
            if (Monitor.TryEnter(_lock, TimeSpan.FromMilliseconds(300)))
            {
                try
                {
                    ResetConnection();
                }
                finally
                {
                    Monitor.Exit(_lock);
                }
            }
            else
            {
                LogHelper.Warn("PLC Dispose 未能拿到锁（后台监听繁忙），改走锁外强停");
                try { _cts?.Cancel(); } catch { }
                try { _network?.Dispose(); } catch { }    // V2.14.23：锁外同样要关旧网络（含 master 连接）
                try { _listener?.Stop(); } catch { }
                StopMasterPoll();
                CancelScanAudit();  // V3.0.10：锁外强停路径也要取消延迟回读复查
            }
            try { _masterPollTimer?.Dispose(); } catch { }
            try { _scanAuditTimer?.Dispose(); } catch { }
        }
    }
}
