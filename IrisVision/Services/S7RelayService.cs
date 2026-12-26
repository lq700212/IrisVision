using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using HslCommunication;
using HslCommunication.Profinet.Siemens;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Services
{
    /// <summary>
    /// 点位身份（V2.18.5）：相机 ID + 点位号，整件汇总用它记录"哪些点位已完成"。
    ///
    /// 【为什么需要它】V2.18.1 的 Aggregate 只数"完成了几个点位"，有两个隐患：
    ///   ① PLC 重发同一请求（暂停恢复/握手重试）会重复计数 → 提前凑满、漏算后面的点位；
    ///   ② 漏发一个点位时只能报"差 1 个"，现场无法知道差哪个。
    /// 改成集合后：重复请求自动去重，缺点位能按名字报出来，结算判据也从"数量"变成"集合包含"。
    ///
    /// 【为什么手写 Equals/GetHashCode】HashSet 的判定全靠它们；值类型默认实现虽可用，
    /// 但显式实现能保证字段顺序/装箱行为确定，也便于日志输出。
    /// </summary>
    public struct StationKey : IEquatable<StationKey>
    {
        /// <summary>相机 ID（CameraConfig.CameraId，上=2/下=1；与窗口映射同一口径）</summary>
        public int CameraId;
        /// <summary>相机点位号（CameraConfig 点位表里的 StationNo）</summary>
        public int StationNo;

        public StationKey(int cameraId, int stationNo)
        {
            CameraId = cameraId;
            StationNo = stationNo;
        }

        public bool Equals(StationKey other) => CameraId == other.CameraId && StationNo == other.StationNo;
        public override bool Equals(object obj) => obj is StationKey other && Equals(other);
        public override int GetHashCode() => (CameraId * 397) ^ StationNo;
        public override string ToString() => $"相机{CameraId}/点位{StationNo}";
    }

    /// <summary>
    /// S7-300 / MES 中转服务（V2.18.0）：把本件 SN、判定结果、心跳按固定偏移写进 S7-300 的 DB1，
    /// 客户 MES 只读 DB1 取数据（MES 点表不改，仅连接 Slot 1→2）。
    ///
    /// ┌──────────────────────────────────────────────────────────────────────┐
    /// │  业务线程（协调器）                S7RelayService                 S7-300 │
    /// │  ─────────────────                ────────────────                 ────── │
    /// │  扫码/补录 ──BeginPiece(清单,SN)─►  重置本批应检点位集合               │
    /// │  点位判定   ──SetResult/失败────►  累加已完成点位（去重/NG 优先）       │
    /// │                                    │ 集合补齐/NG 早发/下一件/手动/超长 → 结算│
    /// │                                    ▼                                 │
    /// │                                  待发送队列 _pending（逐件发，不互相覆盖）│
    /// │                                    │                                 │
    /// │                                    └─ 定时写线程（200ms）────────────►│ DB1  │
    /// │                                       ① 心跳翻转（1s，按位写 D4200.0）│      │
    /// │                                       ② Read_ready 握手（D4200.2）   │      │
    /// │                                       ③ Barcode（18 字节纯 ASCII）   │      │
    /// │                                       ④ Result（4 字节大端 REAL）    │      │
    /// │                                       ⑤ 按位读 MES 心跳/COMPLETE     │      │
    /// └──────────────────────────────────────────────────────────────────────┘
    ///
    /// 【架构依据】docs/S7-300_MES中转_上位机二次开发指南.md 第 5~7 章：
    ///   - 采集与写入解耦（6.3）：业务侧只调 SetSerialNumber/SetResult 更新缓存，本服务的后台
    ///     定时线程按 WriteIntervalMs 批量写；写入失败只记日志、下一周期重试，绝不影响生产流程。
    ///   - 单例连接 + 指数退避重连（6.1）：1s→2s→4s→8s，上限 30s；重连成功后全量重写一次 DB1。
    ///   - 按位写布尔（V2.18.7 现场实测后修正）：MES 的 4 个布尔是 **DBB4200 的 4 个位**
    ///     （D4200.0~.3），不是"各占 2 字节"。上位机只写 PLC_heartbeat(D4200.0) 与
    ///     Read_ready(D4200.2)，用 S7 位地址写（DB1.4200.n）——PLC 侧只改这一位，
    ///     MES 的 MES_heartbeat(D4200.1)/COMPLETE(D4200.3) 绝不被覆盖（文档 7.3 注意 1）。
    ///
    /// 【线程与红线】
    ///   - 所有网络 IO（Open/WriteBytes/ReadBytes）都在本服务自己的后台线程里执行，
    ///     【绝不】在 UI 线程或协调器轮询线程上同步调用（UI 禁 IO 红线，见 AGENTS.md）。
    ///   - SetSerialNumber/SetResult 只做字段赋值 + 置位"数据就绪"，微秒级返回，不阻塞调用方。
    ///   - 写失败不抛异常给调用方：本服务是"尽力而为"的数据上报，生产流程不依赖它。
    ///
    /// 【生命周期】归 MainForm 所有（BuildServices 创建、FormClosing/热更 Dispose），
    /// 与 PlcService/ReportService 同级；协调器只持有引用调用，不负责释放。
    /// </summary>
    public class S7RelayService : IDisposable
    {
        private readonly S7RelayConfig _cfg;
        private readonly object _lock = new object();      // 保护 _s7 建连/释放与所有网络 IO（单例连接串行化）
        private readonly object _stateLock = new object(); // 保护业务缓存（_serial/_result）

        private SiemensS7Net _s7;          // HSL 西门子连接实例（惰性创建；断线时置 null 重建）
        /// <summary>
        /// 当前是否已与 S7 建立连接（HSL 没有公开的 IsConnected 属性，用本标志维护）：
        /// ConnectServer 成功置 true，任何读写失败/主动关闭置 false。
        /// volatile：写线程与 UI 线程（状态灯）跨线程读。
        /// </summary>
        private volatile bool _connected;
        private Timer _writeTimer;         // 后台写入定时器（WriteIntervalMs 周期）
        private volatile bool _disposed;
        private int _writing;              // 重入令牌（Interlocked）：上一轮写入未完成则跳过本轮，防堆积

        /// <summary>
        /// 测试期间暂停后台业务写入（V2.18.6，开发者模式"西门子 PLC"测试页专用）。
        ///
        /// 【为什么需要】正式写线程每 HeartbeatIntervalMs 翻转一次 PLC_heartbeat、握手时改
        /// Read_ready，测试页刚手动写进去的值下一轮就被覆盖（现场会误以为"发信号没生效"）。
        /// 打开它后 WriteCycle 只保持连接、不写业务点位，测试页可稳定地逐个信号验证 MES 是否读到。
        ///
        /// 【安全边界】默认 false，只有开发者模式窗体在用户明确勾选后短时置 true，
        /// 窗体关闭一定复位；暂停期间协调器送来的 SN/判定仍进缓存与待发送队列（不丢），
        /// 恢复后下一轮照常发送。volatile：UI 线程写、后台写线程读。
        /// </summary>
        private volatile bool _suspendBackgroundWrite;

        /// <summary>
        /// 是否暂停后台业务写入（见 <see cref="_suspendBackgroundWrite"/>）。
        /// 开发者模式测试页勾选"暂停后台自动写入"时置 true；窗体关闭务必复位为 false。
        /// </summary>
        public bool SuspendBackgroundWrite
        {
            get { return _suspendBackgroundWrite; }
            set
            {
                if (_suspendBackgroundWrite == value) return;
                _suspendBackgroundWrite = value;
                LogHelper.Info(value
                    ? "S7 中转：后台自动写入已暂停（开发者模式测试），DB1 业务点位保持当前值不动"
                    : "S7 中转：后台自动写入已恢复，下一周期按缓存/队列继续写 DB1");
            }
        }

        // ── 业务缓存（只保留最新值，不排队——文档 6.3：缓存只保留最新值，避免延迟累积）──
        private string _serial = "";       // 本件 SN（空串 = 无有效 SN，写空 S7 String）
        private int _result;               // 本件判定：0=未出，1=OK，2=NG

        // ── 整件汇总状态（V2.18.1 引入；V2.18.5 由"数个数"升级为"点位集合"；受 _stateLock 保护）──
        // 说明：Aggregate 模式下"一个工件只往 MES 发一条"，所以必须自己攒各点位的判定，
        // 等整件所有点位都拍完再一次性发最终结论（NG 优先）。各字段含义：
        //   _aggNg            本批是否已出现 NG（一旦为 true 就不再回退——NG 优先，绝不因后续 OK 抹掉）
        //   _expectedStations 本批应检点位清单（协调器按"窗口↔点位映射 + 窗口启用"算出来；
        //                     空集合=点位数未知，只靠下一批到达/超长兜底结算）
        //   _doneStations     本批已完成点位（按 (相机ID,点位号) 去重：PLC 重发同一请求不会重复计数）
        //   _aggLastUtc       最后一个点位结果的到达时刻（超长兜底用）
        //   _resultReady      本批最终判定是否已出（Aggregate 模式下只有它为 true 才允许写 DB1，
        //                     避免"SN 刚到、判定还没出"就把 Result=0 推给 MES）
        //   _pieceSerial      本批 SN（V2.18.5：用于区分"同 SN 重做"与"下一件"，见 BeginPiece）
        private bool _aggNg;
        private readonly HashSet<StationKey> _expectedStations = new HashSet<StationKey>();
        private readonly HashSet<StationKey> _doneStations = new HashSet<StationKey>();
        private DateTime _aggLastUtc = DateTime.MinValue;
        private bool _resultReady;
        // 本批是否由"NG 早发（V3.0.17）"提前结算（V3.0.18，受 _stateLock 保护）。
        // 为什么需要单独记这个：
        //   NG 早发后 _resultReady=true，操作员若再点标题栏【结算本件】，ForceSettleCurrentPiece
        //   按"已结算过"返回 false（这是正确契约，不改）。但界面原来只能笼统提示
        //   "没有可结算的数据（本件还没检测到任何点位，或已经结算过）"——现场会误以为按钮坏了/
        //   数据丢了。本标志让界面能区分"本件已因 NG 提前结算"与其它失败原因，给出准确文案。
        // 【置位时机】只在 SetResultCore 的 ngEarly 分支（非最后点位 NG、先于收齐提前结算）置 true；
        //   complete 收齐结算、PerStation、手动结算、超长兜底结算都**不**置位（它们不是"NG 提前"）。
        // 【复位时机】BeginPiece 重置本批状态时（新件/同 SN 重做）清 false。
        private bool _ngEarlySettled;
        // 本件是否已由协调器 BeginPiece 显式开启（V2.18.1）。
        // 用于区分两种"点位数未知"：
        //   false = 协调器根本没调 BeginPiece（旧调用路径/单元测试直接调 SetResult）→ 立即结算，绝不丢结果；
        //   true  = 协调器调了 BeginPiece（明确表示"这批应检点位就这些"）→ 只按集合补齐/兜底结算。
        private bool _pieceStarted;
        // 本批 SN（V2.18.5）：用于在 BeginPiece 时区分"同 SN 重做"（作废上一批）与"下一件"（结算上一批）。
        // 不能直接复用 _serial：_serial 会被人工补录随时覆盖，而这里要的是"上一批开始时的身份"。
        private string _pieceSerial = "";

        /// <summary>
        /// 新件开始后"DB1 还挂着上一件旧结论、待清零"标志（V2.18.11，受 _stateLock 保护）。
        ///
        /// 【状态机】
        ///   BeginPiece（Aggregate + clearOnNewPiece=true）→ 置 true；
        ///   WriteCycle 在"队列空 + 不在等 MES 取走 + 本件未结算"时执行一次清零 → 清 false；
        ///   任何结算入队（EnqueueSettledLocked）→ 立即清 false（本件已有结论，清零作废）。
        ///
        /// 【为什么需要这个标志而不是 BeginPiece 里直接写】BeginPiece 由协调器在后台轮询线程
        /// 调用，不能在那里做网络 IO（会拖慢 40004 握手节拍，也违反"采集与写入解耦"）；
        /// 真正的写动作交给自己的写线程，标志只表达"欠一次清零"。
        ///
        /// 【为什么结算时要作废】若本件已拍完结算（结果已进待发送队列/已写 DB1），
        /// 清零标志还挂着的话，等队列发完、READY 清掉后会把刚交付的本件数据清成 0——
        /// 那是把 MES 已取走的结论抹掉，绝不允许。结算即作废是硬约束。
        /// </summary>
        private bool _needClear;

        /// <summary>
        /// 手动结算快照（V2.18.12）：<see cref="ForceSettleCurrentPiece(string, out PieceSettleInfo)"/>
        /// 结算成功时带回"结算的是哪一件、收了多少点位、判定是什么"。
        /// 主界面【结算本件】按钮已取消全部确认/结果弹窗（现场高频操作嫌烦），改用它
        /// 在左下状态栏提示"刚刚发去 MES 的内容"，操作员不用打开日志也能核对。
        /// </summary>
        public sealed class PieceSettleInfo
        {
            /// <summary>本件序列号（S7 服务缓存中的在手件 SN）</summary>
            public string Serial = "";
            /// <summary>参与本次汇总的已收点位数量</summary>
            public int DoneStations;
            /// <summary>应检点位数量（当前型号窗口映射中启用的点位；0=未知）</summary>
            public int ExpectedStations;
            /// <summary>整件判定：1=OK / 2=NG（与汇川结果寄存器、S7 Result 同一编码）</summary>
            public int Result;
        }

        /// <summary>
        /// 待发送的整件记录（已结算、但还没写进 DB1）。V2.18.5 引入。
        /// MES 的 DB1 本质是"单槽邮箱"（一个条码 + 一个判定 + Read_ready 握手），同一时刻
        /// 只能有一件在路上；而协调器可能在上一件还没发出去时就开始下一件（换件/重做/兜底结算）。
        /// 若只有一个 _result 槽，"上一批结算"会立刻被新批次重置覆盖 → MES 永远收不到那一件。
        /// </summary>
        private sealed class PendingPiece
        {
            public string Serial = "";
            public int Result;
        }

        /// <summary>
        /// 待发送队列（V2.18.5，受 _stateLock 保护）：已结算的件按发生顺序排队，写线程逐件发送
        /// （等 MES 回 COMPLETE 或 15 秒超时后才发下一件，绝不覆盖 MES 还没取走的数据）。
        /// 深度上限 <see cref="MaxPending"/>：MES 长期不回 COMPLETE 时丢弃最旧的一条并告警，
        /// 防队列无限增长吃内存（正常情况下最多 1~2 条）。
        /// </summary>
        private readonly Queue<PendingPiece> _pending = new Queue<PendingPiece>();

        /// <summary>待发送队列深度上限（超出丢最旧 + 告警）。</summary>
        private const int MaxPending = 4;

        // ── 握手状态（仅写线程读写）──
        private bool _heartbeat;           // PLC_heartbeat 当前电平（每秒翻转）
        private DateTime _lastHeartbeatUtc = DateTime.UtcNow;
        private bool _readReady;           // Read_ready 当前是否已置 1
        private DateTime _readReadySetUtc; // Read_ready 置 1 的时刻（用于超时兜底复位）

        // ── 重连退避 ──
        private int _retrySeconds = 1;     // 下一次重连等待秒数（指数退避 1→2→4→8，上限 30）
        private DateTime _nextConnectUtc = DateTime.UtcNow;  // 最早允许重连的时刻

        /// <summary>
        /// HSL 位地址写（DB1.DBX4200.n）是否不可用（V2.18.7；V3.0.21 修正判定口径）。
        /// 正常情况下位写是首选（PLC 侧只改这一位，不会误清 MES 写在同一字节的位）；
        /// 只有明确的"位地址语法/格式不被支持"类错误才会置 true，之后统一降级为
        /// "读 1 字节 → 改位 → 写回 1 字节"（有极小的读改写竞态，但比整字节覆盖安全）。
        /// 【V3.0.21 血泪】旧实现把任何失败（含一次 S7 网络超时）都当成"位地址不可用"并永久降级，
        /// 2026-12-25 17:44:54 现场断网 3s 就触发了误降级；现在网络/超时类错误一律按断线重连处理，
        /// 不置本标志；重连成功后还会复位本标志，重新尝试原生位写（见 EnsureConnected）。
        /// </summary>
        private volatile bool _bitWriteUnsupported;

        /// <summary>位写降级告警是否已经打过（V3.0.21：重连复位 _bitWriteUnsupported 后不重复刷同一条告警）。</summary>
        private volatile bool _bitWriteFallbackWarned;

        /// <summary>
        /// Read_ready 置 1 后等待 MES 回 COMPLETE 的最长时间（毫秒，默认 30 秒）。
        /// 超时未等到 COMPLETE 就强制清 Read_ready 并告警——防"某件 MES 没取走"导致后续所有件
        /// 的数据都卡在"等待握手"里（现场 MES 停机/断网时的自愈兜底，宁可丢一件的握手也不卡死）。
        /// 【V3.0.21 由 15s 放宽到 30s】依据 2026-12-25 现场日志：155 次上报里 135 次正常回执，
        /// 耗时中位 2.0s、P95 5.3s、最长 12.04s（NG 早发 #66）/11.56s（OK）；15s 只留 ~3s 余量，
        /// 慢件会被误判超时（22 次 15s 超时其中 19 次是 OK）。放宽到 30s 给足余量；MES 真停机时
        /// 最多少等 15s，后续件仍会由本兜底自愈（MES 恢复后下一件起正常）。
        /// </summary>
        private const int ReadReadyTimeoutMs = 30000;

        /// <summary>
        /// 等待 MES COMPLETE 期间的 DBB4200 采样（V3.0.21，超时诊断纪要）。
        /// 【仅写线程访问】WriteCycle 每次读 COMPLETE 时把原始字节计入直方图；置 READY 时清零、
        /// 收到 COMPLETE 或超时后清零。超时告警时用 <see cref="S7SignalCodec.BuildByteSampleSummary"/>
        /// 拼成一句话，能区分"MES 在线但没置 COMPLETE / 置过又被清 / READY 没写成功 / 压根没采样"。
        /// 采样次数由直方图求和得出，不另设计数器（避免两份数据不一致）。
        /// </summary>
        private readonly int[] _completeSampleHist = new int[256];

        /// <summary>连接状态（供主界面状态灯/开发者模式窗体展示）。</summary>
        public bool IsConnected => _connected;

        /// <summary>
        /// 当前生效的 S7 中转配置（V2.18.6，开发者模式"西门子 PLC"测试页读它展示
        /// IP/Rack/Slot/DB/心跳周期与各信号偏移——测试打的必须是现场真实配置地址）。
        /// 返回内部引用（配置对象在服务生命周期内不替换），调用方只读、不得修改。
        /// </summary>
        public S7RelayConfig Config => _cfg;

        /// <summary>
        /// 待发送队列深度（V2.18.5，供状态灯/排查：正常情况下最多 1~2 件）。
        /// 持续 >1 说明 MES 没在取数据（未回 COMPLETE/未订阅），配合 LastError 一起看。
        /// </summary>
        public int PendingCount
        {
            get { lock (_stateLock) return _pending.Count; }
        }

        /// <summary>
        /// 当前本批是否由"NG 早发（V3.0.17）"提前结算（V3.0.18，供主界面【结算本件】区分提示文案）。
        ///
        /// 【为什么需要】NG 早发后本批已定稿（_resultReady=true），操作员再点【结算本件】时
        /// <see cref="ForceSettleCurrentPiece(string, out PieceSettleInfo)"/> 返回 false（契约不变）；
        /// 界面据此属性把提示从笼统的"没有可结算的数据/已经结算过"改成准确的
        /// "本件已因 NG 提前结算"，避免现场误以为按钮失灵或数据丢失。
        /// 【语义】只有 SetResultCore 的 ngEarly 分支置 true，BeginPiece 开始下一批/同 SN 重做时复位；
        /// 未启用、已释放或尚未开始批次时恒为 false（与其它查询属性口径一致）。
        /// </summary>
        public bool IsNgEarlySettled
        {
            get
            {
                if (!_cfg.Enabled || _disposed) return false;
                lock (_stateLock) return _ngEarlySettled;
            }
        }

        /// <summary>最近一次错误信息（供界面展示排查，空串=无错误）。</summary>
        public string LastError { get; private set; } = "";

        /// <summary>用 S7 中转配置创建服务（MainForm.BuildServices 传入 _config.S7Relay）。</summary>
        public S7RelayService(S7RelayConfig cfg)
        {
            _cfg = cfg ?? new S7RelayConfig();
        }

        /// <summary>
        /// 启动后台写入线程（MainForm.BuildServices 建完服务后调用一次）。
        /// 未启用（Enabled=false）时只记一条日志、不建任何线程/连接——现场没有 S7-300 的机器
        /// 关掉即可，不刷"连不上"日志。
        /// </summary>
        public void Start()
        {
            if (!_cfg.Enabled)
            {
                LogHelper.Info("S7-300 中转未启用（s7Relay.enabled=false），SN/判定不写 S7-300");
                return;
            }
            // 周期钳位 100~5000ms（文档建议 200~500ms；手改成 0/负数会让定时器疯狂空转）
            int period = Math.Max(100, Math.Min(5000, _cfg.WriteIntervalMs));
            _writeTimer = new Timer(WriteCycle, null, period, period);
            LogHelper.Info($"S7-300 中转已启动：{_cfg.IpAddress} rack{_cfg.Rack}/slot{_cfg.Slot}，"
                + $"DB{_cfg.DataBlock}，写入周期 {period}ms（SN/判定 → MES 中转），"
                + $"结果发送={S7ResultModes.Normalize(_cfg.ResultMode)}，详细日志={(_cfg.VerboseLog ? "开" : "关")}");
        }

        /// <summary>
        /// 【V3.0.17】业务侧刚产生"要写进 DB1 的新数据"时，立刻把后台写线程的下一次触发提前到 1ms 后，
        /// 不再干等 WriteIntervalMs（默认 200ms）整拍。
        ///
        /// 【为什么需要】现场日志实测：整件 16/16 到齐（S7 结算入队）→ 写 DB1 并置 Read_ready
        /// 要等 34~191ms（赶上 200ms 定时器的那一拍）；新件清零也一样。数据其实早已就绪，
        /// 这段等待纯粹是"等定时器"——唤醒后"到齐→写 DB1"压缩到 ~1ms（加上写线程调度）。
        ///
        /// 【调用点（唯一入口，勿在别处另加）】
        ///   - SetResultCore：Aggregate 收齐 / 从未 BeginPiece 的兜底 / PerStation 入队后；
        ///   - BeginPiece：上一批未拍完结算入队、或新件清零标志置位后；
        ///   - ForceSettleCurrentPiece：手动【结算本件】入队后。
        ///
        /// 【线程安全】Timer.Change 线程安全；WriteCycle 已有 _writing 重入令牌（上一轮没写完则跳过本轮，
        /// 绝不会并发写 S7）；服务未 Start（_writeTimer==null）或已 Dispose（抛 ObjectDisposedException）
        /// 时静默忽略——测试/未启用场景调用无副作用。
        /// 【为什么只提前"下一次"、之后仍按 period】心跳/握手检查仍需周期节奏；结算/清零是事件驱动，
        /// 只把这一拍提前即可，不改变 WriteIntervalMs 语义。
        /// </summary>
        private void WakeWriteNow()
        {
            Timer t = _writeTimer;
            if (t == null) return;
            int period = Math.Max(100, Math.Min(5000, _cfg.WriteIntervalMs));
            try { t.Change(1, period); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>
        /// 更新本件 SN（协调器 DeliverSerialNumber 调用，后台线程）。
        /// 只写缓存并标记"数据待取"，真正的写盘由后台线程按周期完成——微秒级返回，
        /// 绝不影响协调器的 40004 握手节拍。
        /// 传 "" 表示本件无有效 SN（扫码失败/超时），写空 S7 String 防上一件条码残留被 MES 误读。
        ///
        /// 【V2.18.5 注意】整件汇总（Aggregate）模式下本方法只更新"当前批的 SN 缓存"，
        /// **不会立刻把 SN 写进 DB1**——MES 收到的永远是"整件结算后的一条记录（SN + 总判定）"，
        /// 由待发送队列在结算时统一发。逐点位模式（PerStation）仍按原行为立即写。
        /// </summary>
        public void SetSerialNumber(string serial)
        {
            if (!_cfg.Enabled || _disposed) return;
            string s = serial ?? "";
            string old;
            lock (_stateLock)
            {
                old = _serial;
                _serial = s;
            }
            // 日志放锁外：写日志是文件 IO（毫秒级），不能占着缓存锁拖慢协调器的握手节拍。
            // 值变化才记（同一件重复补录同 SN 不刷屏）；空 SN 也记——那是"本件没有条码"的关键证据。
            if (!string.Equals(old, s, StringComparison.Ordinal))
            {
                LogHelper.Info(s.Length == 0
                    ? $"S7 中转：收到空 SN（扫码失败/超时），将写空条码，避免上一件 SN 残留被 MES 误读（DB{_cfg.DataBlock}）"
                    : $"S7 中转：收到本件 SN=\"{s}\"（{s.Length} 字符），待写入 DB{_cfg.DataBlock}.DBB{_cfg.BarcodeOffset}");
            }
        }

        /// <summary>
        /// 更新本件【某个点位】的判定（协调器 DoCameraShot 判定即写时调用，后台线程）。
        /// code 语义与汇川结果寄存器一致：1=OK、2=NG（其它值按 NG 处理，绝不把异常值当 OK）。
        ///
        /// 【V2.18.5 按点位身份去重（重要）】
        ///   - 同一件内重复上报（PLC 重发同一请求、握手重试、暂停恢复后重发）只合并判定
        ///     （NG 优先），**不重复计数**——这正是 V2.18.1"数个数"方案的最大隐患：
        ///     重发 2 次 + 漏发 1 次，个数照样凑满，整件被当成"完整"发出去。
        ///   - 不在本件应检清单里的点位只记 WARN、不计入（型号切换瞬间/配置没更新的脏请求），
        ///     否则计数虚高会让本件提前结算、后面的真实点位被漏算。
        /// 结算判据见 <see cref="IsPieceComplete"/>：已完成集合覆盖应检清单才结算（OK 件）；
        /// 【V3.0.17 NG 早发】一旦本批出现 NG（NG 优先、不可回退），整件判定已确定为 NG(2)，
        /// 立即结算入队发 MES，不再等剩余点位全部拍完（缩短现场等 MES 的时间）。
        /// </summary>
        /// <param name="code">判定：1=OK，其它=NG</param>
        /// <param name="cameraId">点位所属相机 ID（CameraConfig.CameraId）</param>
        /// <param name="stationNo">点位号（CameraConfig 点位表里的 StationNo）</param>
        public void SetResult(int code, int cameraId, int stationNo)
        {
            SetResultCore(code, new StationKey(cameraId, stationNo), true);
        }

        /// <summary>
        /// 旧签名（无点位身份）：仅用于"从未 BeginPiece"的兼容路径与单元测试。
        /// 本件已开启应检清单时会被拒绝（记 WARN）——没有点位身份就无法去重，
        /// 放进来会让汇总永远凑不齐或提前凑满，必须逼调用方传点位。
        /// </summary>
        public void SetResult(int code)
        {
            SetResultCore(code, default(StationKey), false);
        }

        /// <summary>
        /// SetResult / SetStationFailed 的唯一实现（V2.18.5 收口，禁止再各写一套）：
        /// hasKey=false 表示调用方没给点位身份（旧签名），按"兼容/测试"语义处理。
        /// </summary>
        private void SetResultCore(int code, StationKey key, bool hasKey)
        {
            if (!_cfg.Enabled || _disposed) return;
            // 编码归一：1=OK，其它（2/异常值）=NG——与汇川结果寄存器口径一致，绝不把脏值当 OK
            bool isOk = code == 1;
            int normalized = isOk ? 1 : 2;
            string log = null;   // 先在锁内拼好日志文本，锁外再写盘（日志 IO 不占业务锁）
            string warn = null;  // 队列溢出等异常告警，同样锁外写
            bool enqueued = false; // V3.0.17：本次是否刚结算入队（锁外据此唤醒写线程，立刻写 DB1）

            if (!S7ResultModes.IsAggregate(_cfg.ResultMode))
            {
                // PerStation：逐点位立即发（保持 V2.18.0 的原有行为；MES 只能看到最后一条）。
                // V2.18.5 起统一走待发送队列（EnqueueSettledLocked 会先清掉未发出的旧记录，
                // 保持"后写覆盖前写"语义），发送路径与 Aggregate 完全同一条，不再各写一套。
                lock (_stateLock)
                {
                    _result = normalized;
                    _resultReady = true;
                    warn = EnqueueSettledLocked(_serial, normalized);
                    enqueued = true;
                }
                log = $"S7 中转：收到点位判定={ResultText(normalized)}"
                    + $"（ResultMode=PerStation，已入待发送队列，下个写入周期即写 DB{_cfg.DataBlock}.DBD{_cfg.ResultOffset}）";
            }
            else
            {
                // Aggregate：把点位记进"已完成集合"，收齐应检清单才结算
                lock (_stateLock)
                {
                    if (!_pieceStarted)
                    {
                        // 极端兜底：协调器从未调 BeginPiece（旧调用路径/单点位场景）——
                        // 直接把本次当作"整件唯一的一个点位"，立即结算，绝不把结果丢掉。
                        _result = normalized;
                        _resultReady = true;
                        warn = EnqueueSettledLocked(_serial, normalized);
                        enqueued = true;
                        log = $"S7 中转：收到判定={ResultText(normalized)}"
                            + "（从未 BeginPiece，按整件唯一一个点位立即结算）";
                    }
                    else if (_resultReady)
                    {
                        // 【V2.18.5 已结算定稿防御】本批已经结算（集合补齐 / 下一批到达 / 手动强制 /
                        // 超长兜底），结论已定、可能已被 MES 取走，晚到的点位**绝不能再改写**——
                        // 典型来源：PLC 重发已完成的点位、暂停恢复后补发的旧请求、型号切换瞬间的脏请求。
                        // 若放行，轻则重复计数，重则把已经发出去的 OK 改成 NG（MES 数据前后矛盾）。
                        // 【V3.0.12 现场实证（2026-12-24 日志 #7 件）】件缺"下相机点位1"超 5 分钟被超长兜底
                        // 按已收 15 点判 OK 发 MES，39 秒后点位1 才回来且判定 NG→被本分支忽略 → MES 记录 OK、
                        // 实物该点位 NG。结论绝不能改写（MES 可能已取走），但"已发 OK、晚到 NG"必须 WARN
                        // 醒目留证，提醒现场勿提前结算缺点位件、并追查 PLC 晚发/漏发请求。
                        if (normalized == 2 && _result == 1)
                        {
                            warn = $"S7 中转【数据不一致风险】：本批已按 {ResultText(_result)} 结算并可能已发 MES"
                                + $"（SN=\"{_pieceSerial}\"），晚到点位 {key} 判定={ResultText(normalized)} 被忽略"
                                + "——MES 侧结论已是 OK、实物该点位为 NG；请勿在应检点位未到齐时提前结算，"
                                + "并排查 PLC 是否晚发/漏发该点位请求";
                        }
                        else
                        {
                            log = $"S7 中转：收到点位 {key} 判定={ResultText(normalized)}，但本批已结算"
                                + $"（SN=\"{_pieceSerial}\"，判定={ResultText(_result)}"
                                + (_result == 2 ? "，V3.0.17：NG 已提前结算" : "")
                                + "），已忽略——要重测请重新扫码（同 SN 重做会作废上一批并重新累计）";
                        }
                    }
                    else if (!hasKey)
                    {
                        // 有清单却用旧签名：无法判断是哪个点位，宁可拒绝也不能污染计数
                        log = "S7 中转：收到【无点位身份】的判定，已忽略——本件已开启应检清单，"
                            + "请改用 SetResult(code, cameraId, stationNo)（否则无法去重/无法判断缺哪个点位）";
                    }
                    else if (!_expectedStations.Contains(key))
                    {
                        // 不在应检清单：不计入（型号切换瞬间的脏请求/映射里没有的点位）
                        log = $"S7 中转：收到不在应检清单内的点位 {key}，已忽略"
                            + $"（本件应检 {_expectedStations.Count} 个点位）";
                    }
                    else
                    {
                        bool added = _doneStations.Add(key);
                        if (!isOk) _aggNg = true;   // 重复上报也要合并 NG（NG 优先绝不丢失）
                        _aggLastUtc = DateTime.UtcNow;

                        bool complete = added && IsPieceComplete();
                        // 【V3.0.17 NG 早发（缩短 MES 等待的关键优化）】
                        // 现场 2026-12-24 日志：单件 16 个应检点位要拍 ~55 秒，而 S7 只在"全部点位到齐"
                        // 才结算 → 首个点位就 NG 的件也要等 55 秒后才写 DB1（#1/#2 实测 54.6~54.7s）。
                        // 但整件判定规则是"任一 NG 即 NG（NG 优先且不可回退）"——一旦本批已出现 NG，
                        // 最终结论必然是 NG，剩余点位拍出什么都不会改变它。故 NG 一出现就立即结算入队发 MES。
                        // 【与"缺 NG 点判 OK"的数据风险的区别】那只发生在"OK 件提前结算"——本分支只处理
                        // 已出现 NG 的件，结论只会是 NG(2)、与最终一致；OK 件仍必须等应检集合全部到齐
                        // （V2.18.5 红线不动：缺点位时不能把未检出的 NG 误判成 OK）。
                        // 应检清单为空（点位数未知）时不走早发，仍按原兜底逻辑（无法确认这是整件判定）。
                        bool ngEarly = _aggNg && !_resultReady && _expectedStations.Count > 0;

                        if (complete)
                        {
                            // 所有点位都到齐 → 结算整件最终判定（NG 优先），并排进待发送队列
                            _result = _aggNg ? 2 : 1;
                            _resultReady = true;
                            warn = EnqueueSettledLocked(_pieceSerial, _result);
                            enqueued = true;
                            log = $"S7 中转：本件 {_doneStations.Count}/{_expectedStations.Count} 个点位已全部完成，"
                                + $"汇总判定={ResultText(_result)}"
                                + $"（ResultMode=Aggregate，已入待发送队列，接下来写 DB{_cfg.DataBlock}.DBD{_cfg.ResultOffset}）";
                        }
                        else if (ngEarly)
                        {
                            // V3.0.17：NG 出现即结算（整件判定已确定为 NG(2)，不等剩余点位）
                            _result = 2;
                            _resultReady = true;
                            _ngEarlySettled = true;   // V3.0.18：标记"NG 提前结算"（供【结算本件】准确提示）
                            warn = EnqueueSettledLocked(_pieceSerial, _result);
                            enqueued = true;
                            log = $"S7 中转：本件出现 NG → 整件判定已确定为 NG(2)（NG 优先不可回退），"
                                + $"立即结算入队发 MES、不再等剩余点位"
                                + $"（已收 {_doneStations.Count}/{_expectedStations.Count}，缺点位：{MissingStationsText()}；"
                                + $"SN=\"{_pieceSerial}\"，ResultMode=Aggregate，接下来写 DB{_cfg.DataBlock}.DBD{_cfg.ResultOffset}）";
                        }
                        else if (!added)
                        {
                            // 重复点位：只合并判定，不推进计数（V2.18.5 去重核心）
                            log = $"S7 中转：点位 {key} 重复上报（PLC 重发/握手重试），已去重——"
                                + $"仅合并判定={ResultText(normalized)}，本件进度 {_doneStations.Count}/{_expectedStations.Count}";
                        }
                        else
                        {
                            // 未收齐：逐点位留痕 + 明确报出还缺哪些（现场排查的关键信息）
                            log = $"S7 中转：收到点位判定={ResultText(normalized)}（Aggregate 进度 {_doneStations.Count}/{_expectedStations.Count}，"
                                + $"本件已出现 NG={_aggNg}，缺点位：{MissingStationsText()}）";
                        }
                    }
                }
            }

            if (log != null) LogHelper.Info(log);
            if (warn != null) LogHelper.Warn(warn);
            // V3.0.17：结算入队后立刻唤醒写线程（把"整件完成→写 DB1/READY"从最多等一个
            // WriteIntervalMs=200ms 周期压到 ~1ms；现场日志实测原延迟 34~191ms）。
            if (enqueued) WakeWriteNow();
        }

        /// <summary>
        /// 点位"没拍成"时调用（V2.18.5，协调器 DoCameraShot 失败路径专用）：
        /// 切程序失败、T2 触发/读判定失败、拍照异常等，这个点位根本没拿到有效判定。
        ///
        /// 【为什么按 NG 计】现场语义"汇总 = 所有相机点位的总结果"——一个点位没检测成功，
        /// 本件就不能算 OK。若不报，它永远凑不齐（只能等兜底结算），而且整件仍可能被判 OK
        /// （NG 优先只在"真的判出 NG"时生效），等于把一个失败点位藏掉了。
        ///
        /// 【与"判定 NG"的区别】MES 侧编码完全相同（2=NG），这里只是把"没拍成"和"判了但不良"
        /// 在日志上区分开——现场排查时这两件事的处置方式完全不同。
        /// </summary>
        public void SetStationFailed(int cameraId, int stationNo)
        {
            if (!_cfg.Enabled || _disposed) return;
            LogHelper.Warn($"S7 中转：点位 相机{cameraId}/点位{stationNo} 未取得有效判定"
                + "（触发/程序切换/取判定失败），按 NG 计入整件汇总");
            SetResult(2, cameraId, stationNo);
        }

        /// <summary>旧签名兼容（无点位身份）：只有"从未 BeginPiece"时才有意义，见 SetResult(int)。</summary>
        public void SetStationFailed()
        {
            if (!_cfg.Enabled || _disposed) return;
            LogHelper.Warn("S7 中转：点位未取得有效判定（未提供点位身份），按 NG 计入整件汇总");
            SetResultCore(2, default(StationKey), false);
        }

        /// <summary>
        /// 本件是否已收齐应检点位（Aggregate 结算判据，V2.18.5）。
        /// 由于 <see cref="_doneStations"/> 只收 <see cref="_expectedStations"/> 内的点位，
        /// 数量相等即"全部到齐"；清单为空（点位数未知）时永远返回 false，只靠兜底结算。
        /// 【V3.0.17】本判据只管 OK 件的"收齐才结算"；NG 件在首个 NG 出现时即已结算入队
        /// （NG 优先不可回退，见 SetResultCore 的 ngEarly 分支）。
        /// </summary>
        private bool IsPieceComplete()
        {
            return _expectedStations.Count > 0 && _doneStations.Count >= _expectedStations.Count;
        }

        /// <summary>
        /// 本件还缺哪些点位（日志用，最多列 12 个防刷屏）。调用方必须持有 _stateLock。
        /// 现场价值：PLC 漏发/跳点/相机故障时，日志直接写"缺 相机2/点位7、相机1/点位3"，
        /// 不用再靠"差 1 个"去猜。
        /// </summary>
        private string MissingStationsText()
        {
            var missing = new List<string>();
            foreach (var k in _expectedStations)
            {
                if (_doneStations.Contains(k)) continue;
                missing.Add(k.ToString());
                if (missing.Count >= 12) { missing.Add("…"); break; }
            }
            return missing.Count == 0 ? "无" : string.Join("、", missing);
        }

        /// <summary>
        /// 把"已结算的一件"排进待发送队列（V2.18.5，调用方必须持有 _stateLock）。
        ///
        /// 【为什么必须有队列】结算之后协调器可能立刻开始下一件（<see cref="BeginPiece"/> 会
        /// 把 _result/_resultReady 清零复位）。若只有 _result 一个槽，上一件的结算结果就会被
        /// 立刻覆盖，写线程再也拿不到它 → MES 永远收不到那一件（这是 V2.18.4 及以前的隐性丢件）。
        /// 队列让"结算"与"发送"解耦：结算只入队（微秒级），发送由写线程按 MES 握手节奏逐件取。
        ///
        /// 【PerStation 的特殊处理】该模式语义是"每个点位都发一条、后写覆盖前写"，
        /// 所以入队前先清空队列里还没发出去的旧记录（MES 只能看到最后一条，不发反而更符合语义）。
        ///
        /// @returns 需要调用方在锁外记 Warn 的告警文本（队列溢出丢最旧），无告警返回 null
        /// </summary>
        private string EnqueueSettledLocked(string serial, int result)
        {
            // 只有明确判定（1=OK / 2=NG）才值得发给 MES；0/脏值不排（绝不能把"未出"当结论）
            if (result != 1 && result != 2) return null;

            // V2.18.11：本件已有结论 → "新件清零"作废（硬约束，见 _needClear 字段注释）。
            // 若不作废：等本件交付、READY 清掉后，清零会把刚发给 MES 的本件结论抹成 0。
            _needClear = false;

            string warn = null;
            if (!S7ResultModes.IsAggregate(_cfg.ResultMode))
            {
                // PerStation：后写覆盖前写——还没发出去的旧记录直接丢弃
                _pending.Clear();
            }
            if (_pending.Count >= MaxPending)
            {
                // MES 长期不回 COMPLETE / 不取数据：丢最旧的（宁可丢老件，也要保证最新件能发）
                PendingPiece dropped = _pending.Dequeue();
                warn = $"S7 中转：待发送队列已满（{MaxPending} 件），丢弃最旧一件——"
                    + $"SN=\"{dropped.Serial}\"，判定={ResultText(dropped.Result)}；"
                    + "MES 可能长期未回 COMPLETE 或未取走数据，请检查 MES 侧订阅/握手";
            }
            _pending.Enqueue(new PendingPiece { Serial = serial ?? "", Result = result });
            return warn;
        }

        /// <summary>
        /// 从待发送队列里移除指定 SN 的未发送记录（V2.18.5，调用方必须持有 _stateLock）。
        /// 仅用于"同 SN 重做=上一批作废"：若上一批已结算但 MES 还没取走（还在队列里），
        /// 不撤掉的话 MES 会收到"同一 SN 的两条记录"（先旧后新），与"重做以最新一次为准"冲突。
        /// @returns 移除的条数（0=没有同 SN 的待发送记录）
        /// </summary>
        private int RemovePendingBySerialLocked(string serial)
        {
            if (_pending.Count == 0) return 0;
            int removed = 0;
            var keep = new List<PendingPiece>(_pending.Count);
            while (_pending.Count > 0)
            {
                PendingPiece p = _pending.Dequeue();
                if (string.Equals(p.Serial, serial ?? "", StringComparison.Ordinal)) removed++;
                else keep.Add(p);
            }
            foreach (var p in keep) _pending.Enqueue(p);
            return removed;
        }

        /// <summary>
        /// 开启新的一批（V2.18.5 改造；协调器 StepScanChannel 拿到本件 SN 后调用）。
        ///
        /// 【为什么调用时机从"扫码请求到达"改到"SN 到达"】现场有三种"新批次"：
        ///   ① 下一件（SN 不同）→ 上一批若没拍完，按已攒结果结算发出，绝不丢数据；
        ///   ② 重做（同 SN 重新扫码：打手动、光栅后重新扫码、某点位 NG 重拍）→ 上一批作废；
        ///   ③ 扫码失败（SN 为空）→ 无法判断，按"下一件"处理（宁可多结算一条，也不吞数据）。
        /// 要区分 ①② 必须知道新批次的 SN，而 SN 在扫码完成后才拿到，故调用时机后移。
        ///
        /// 【为什么要重置 _resultReady】新件刚开始时判定还没出，置 false 让后台线程【不写】Result
        /// （否则 MES 会看到"新 SN + 上一件旧判定"，或 Result=0 的中间态）。
        /// </summary>
        /// <param name="expectedStations">本件应检点位清单（协调器按"窗口↔点位映射 + 窗口启用"算）。
        /// 传 null/空 = 点位数未知，只靠"下一批到达 / 超长兜底"结算。</param>
        /// <param name="serial">本件 SN（扫码 OK / 人工补录后；空串=无有效 SN）。</param>
        public void BeginPiece(IEnumerable<StationKey> expectedStations, string serial)
        {
            if (!_cfg.Enabled || _disposed) return;
            string s = serial ?? "";
            string log = null;
            string warn = null;
            int expectedCount = 0;
            bool wakeWrite = false;   // V3.0.17：本方法里结算上一批入队 / 置新件清零标志 → 锁外唤醒写线程

            lock (_stateLock)
            {
                bool sameSerial = s.Length > 0
                    && _pieceStarted
                    && string.Equals(s, _pieceSerial, StringComparison.Ordinal);

                // ① 先处理上一批还没结算的数据（V2.18.5：绝不因为新批次开始就把已拍数据吞掉）
                if (_pieceStarted && !_resultReady && _doneStations.Count > 0)
                {
                    if (sameSerial)
                    {
                        // 重做：同 SN 重新扫码（打手动/光栅后重扫/某点位 NG 重拍），上一批作废
                        log = $"S7 中转：同一 SN（{s}）重新扫码=重做——上一批已拍 {_doneStations.Count}/{_expectedStations.Count} 个点位作废，"
                            + "重新从第一个点位开始累计（打手动/光栅恢复后重扫/NG 重拍）";
                    }
                    else
                    {
                        // 下一件开始（或新 SN 无法判断）：上一批按已检测结果结算，保证 MES 一定收到。
                        // 结算结果进待发送队列（不能只放 _result：下面第 ② 步就会把它清零复位）。
                        _result = _aggNg ? 2 : 1;
                        _resultReady = true;
                        warn = EnqueueSettledLocked(_pieceSerial, _result);
                        wakeWrite = true;
                        log = $"S7 中转：下一件开始（新 SN=\"{s}\"），上一批只完成 {_doneStations.Count}/{_expectedStations.Count} 个点位，"
                            + $"按已检测结果结算判定={ResultText(_result)}（缺点位：{MissingStationsText()}）";
                    }
                }
                else if (sameSerial)
                {
                    // 上一批已经结算（集合补齐/手动/兜底）后又要重做：把还没被 MES 取走的旧记录撤掉，
                    // 防 MES 收到"同一 SN 两条记录"（先旧后新），与"重做以最新一次为准"冲突。
                    // 已写进 DB1 且正等 COMPLETE 的那条撤不回来（MES 可能已读），日志说明即可。
                    int removed = RemovePendingBySerialLocked(s);
                    if (removed > 0)
                        log = $"S7 中转：同一 SN（{s}）重新扫码=重做——撤回待发送队列中该 SN 的 {removed} 条未取走记录（上一批作废）";
                }

                // ② 重置本批状态（顺序：先清 resultReady 再动 SN，杜绝"新 SN + 旧判定"的窗口）
                _aggNg = false;
                _expectedStations.Clear();
                if (expectedStations != null)
                {
                    foreach (var k in expectedStations) _expectedStations.Add(k);
                }
                _doneStations.Clear();
                _aggLastUtc = DateTime.UtcNow;
                _result = 0;              // 清上一批判定，防"新 SN + 旧判定"错配
                _resultReady = false;     // 新批判定未出，暂不写 Result
                _ngEarlySettled = false;  // V3.0.18：新批（含同 SN 重做）未发生 NG 早发
                _pieceStarted = true;     // 标记"协调器已显式开启本批"（见字段注释）
                _pieceSerial = s;
                _serial = s;
                expectedCount = _expectedStations.Count;

                // V2.18.11：本件开始后把 DB1 上残留的上一件旧结论清掉（写本件 SN + Result=0，
                // 不置 READY）。仅 Aggregate + 配置开启时置位；真正的写由写线程在
                // "队列空 + 不在等 MES 取走 + 本件未结算"的安全窗口执行（见 _needClear 字段注释）。
                _needClear = _cfg.ClearOnNewPiece && S7ResultModes.IsAggregate(_cfg.ResultMode);
                if (_needClear) wakeWrite = true;   // V3.0.17：新件清零也唤醒（不等一个周期）
            }

            if (log != null) LogHelper.Info(log);
            if (warn != null) LogHelper.Warn(warn);
            // V3.0.21：新件开始醒目横幅（用户要求，如 **********************************（SN）**************************************），
            // 方便现场在长日志里一眼定位每一件的起点（扫码 OK / 人工补录 / 同 SN 重做都会打）。
            LogHelper.Info(FormatNewPieceBanner(s));
            LogHelper.Info($"S7 中转：新批次开始——SN=\"{s}\"，应检 {expectedCount} 个点位"
                + (expectedCount == 0 ? "（点位数未知，只靠下一批到达/超长兜底结算）" : ""));
            if (wakeWrite) WakeWriteNow();   // V3.0.17：上一批入队 / 新件清零 → 立刻写 DB1
        }

        /// <summary>
        /// 操作员手动强制结算本件（V2.18.5）：现场遇到"某点位永远不来"（相机坏、PLC 漏发、
        /// 产线提前收工）时，不想干等超长兜底，点一下就把已攒结果发给 MES。
        ///
        /// 【不会做什么】不改点位集合、不重开批次——结算后本批定稿，后续再到点位不再计入
        /// （要重测请重新扫码，走"同 SN 重做"逻辑重新开始）。
        /// </summary>
        /// <param name="reason">原因（写日志，便于追溯是谁/为什么手动结算的）</param>
        /// <returns>true=已结算；false=没东西可结算 / 已结算过 / 未启用</returns>
        public bool ForceSettleCurrentPiece(string reason)
        {
            PieceSettleInfo info;
            return ForceSettleCurrentPiece(reason, out info);
        }

        /// <summary>
        /// 手动强制结算的历史入口（V2.18.5，保留签名给测试/旧调用方）——转发到带摘要的重载。
        /// </summary>
        /// <param name="reason">原因（写日志）</param>
        /// <param name="info">结算成功时带回本件摘要（SN/已收点位/应检点位/判定）；失败为 null</param>
        /// <returns>true=已结算；false=没东西可结算 / 已结算过 / 未启用</returns>
        public bool ForceSettleCurrentPiece(string reason, out PieceSettleInfo info)
        {
            info = null;
            if (!_cfg.Enabled || _disposed) return false;
            string log = null;
            string warn = null;
            bool settled = false;
            lock (_stateLock)
            {
                if (!_pieceStarted || _resultReady || _doneStations.Count == 0) return false;
                _result = _aggNg ? 2 : 1;
                _resultReady = true;
                settled = true;
                warn = EnqueueSettledLocked(_pieceSerial, _result);
                // V2.18.12：把"结算的是哪一件、收了多少点位、判定什么"带回给界面做状态栏提示
                // （主界面已取消结算弹窗，靠这条摘要让操作员确认发去 MES 的内容）。
                info = new PieceSettleInfo
                {
                    Serial = _pieceSerial ?? "",
                    DoneStations = _doneStations.Count,
                    ExpectedStations = _expectedStations.Count,
                    Result = _result
                };
                log = $"S7 中转：操作员手动强制结算本件——SN=\"{_pieceSerial}\"，"
                    + $"已收 {_doneStations.Count}/{_expectedStations.Count} 个点位，判定={ResultText(_result)}，"
                    + $"缺点位：{MissingStationsText()}；原因：{reason}";
            }
            if (log != null) LogHelper.Warn(log);
            if (warn != null) LogHelper.Warn(warn);
            if (settled) WakeWriteNow();   // V3.0.17：手动结算入队 → 立刻写 DB1
            return settled;
        }

        /// <summary>
        /// 整件超长兜底结算（V2.18.1 引入；V2.18.5 从"空闲 3 秒"改成"超长兜底"，仅 Aggregate 模式）。
        ///
        /// 【为什么不能再用短超时】"暂停"（打手动、光栅被挡）时 PLC 停止发点位请求，从数据上看
        /// 和"本件已经拍完"完全一样。若照 V2.18.1 的 3 秒空闲就结算，暂停超过 3 秒就会把
        /// "只拍了前几个点位"的结果提前发给 MES，恢复后剩余点位再也改不了这个结论。
        ///
        /// 【现在的语义】结算主判据是"应检点位集合全部到齐"（<see cref="IsPieceComplete"/>，OK 件）+
        /// "出现 NG 即结算"（V3.0.17 NG 早发，NG 件），次判据是"下一批开始"（见 <see cref="BeginPiece"/>）。
        /// 本方法只是最后一道自愈：
        /// 这一件彻底没人管了（相机全坏、产线散场、PLC 永久漏发），也保证 MES 最终能收到数据。
        /// 默认超时 5 分钟（配置 aggregateIdleMs），正常生产永远不会触发——它只兜异常。
        /// </summary>
        /// <returns>本轮是否刚刚结算出一件（供调用方记日志）</returns>
        private bool TrySettleAggregateByTimeout()
        {
            if (S7ResultModes.IsAggregate(_cfg.ResultMode) == false) return false;
            int idleMs = Math.Max(500, _cfg.AggregateIdleMs);
            string log = null;
            string warn = null;
            lock (_stateLock)
            {
                if (_resultReady) return false;             // 已经结算过（或 PerStation 已出结果）
                if (_doneStations.Count <= 0) return false; // 一个点位都没拍到，没什么可结算
                if (_aggLastUtc == DateTime.MinValue) return false;
                if ((DateTime.UtcNow - _aggLastUtc).TotalMilliseconds < idleMs) return false;

                _result = _aggNg ? 2 : 1;
                _resultReady = true;
                warn = EnqueueSettledLocked(_pieceSerial, _result);
                log = $"S7 中转：整件超长兜底结算——SN=\"{_pieceSerial}\"，距最后点位已超 {idleMs}ms，"
                    + $"只收 {_doneStations.Count}/{_expectedStations.Count} 个点位，"
                    + $"按已攒结果结算判定={ResultText(_result)}（缺点位：{MissingStationsText()}；"
                    + "正常生产不应出现，请排查 PLC 是否漏发/相机是否连续失败）";
            }
            // 锁外写日志（本方法由后台写线程调用，虽不占业务锁但保持统一纪律）
            if (log != null) LogHelper.Warn(log);
            if (warn != null) LogHelper.Warn(warn);
            return true;
        }

        /// <summary>
        /// 定时写入一轮（后台线程，WriteIntervalMs 周期触发）。
        /// 流程：① 未连接→按退避策略尝试建连（成功后全量重写）；② 心跳翻转；
        /// ③ Read_ready 三拍握手；④ 有数据待取则写 Barcode + Result 并置 Read_ready；
        /// ⑤ 读回 MES_heartbeat / COMPLETE（只读，供握手判断与状态展示）。
        /// 任何一步失败都只记日志并断连标记，下一周期重连重写，绝不影响生产流程。
        /// </summary>
        private void WriteCycle(object state)
        {
            // 重入互斥：上一轮还没写完（网络慢/超时）就跳过本轮，防 Timer 并发重入堆积
            if (_disposed || Interlocked.CompareExchange(ref _writing, 1, 0) != 0) return;
            try
            {
                if (!EnsureConnected()) return;   // 建连失败：本轮什么都不写（退避时间未到也不写）

                // ⓪ 测试暂停（V2.18.6）：开发者模式勾选"暂停后台自动写入"时只保持连接、
                //    不碰任何业务点位（心跳/Read_ready/Barcode/Result 都保持测试页写进去的值），
                //    否则测试页刚发的信号下一轮就被正式写线程覆盖，现场会误判"没发出去"。
                //    暂停期间协调器送来的 SN/判定仍进缓存与队列，恢复后照常发送，不会丢件。
                if (_suspendBackgroundWrite) return;

                // ① 心跳：按 HeartbeatIntervalMs 翻转 PLC_heartbeat 位（文档 5.3 建议每秒一次）。
                //    V2.18.7：4 个布尔共享 DBB4200，必须按位写（只改 D4200.0），
                //    绝不整字节覆盖——否则每秒都会把 MES 写的 MES_heartbeat/COMPLETE 抹掉。
                int hbInterval = Math.Max(200, _cfg.HeartbeatIntervalMs);
                if ((DateTime.UtcNow - _lastHeartbeatUtc).TotalMilliseconds >= hbInterval)
                {
                    _heartbeat = !_heartbeat;
                    _lastHeartbeatUtc = DateTime.UtcNow;
                    WriteBit(_cfg.BoolByteOffset, _cfg.PlcHeartbeatBit, _heartbeat, "PLC_heartbeat");
                }

                // ② Read_ready 握手：MES 读到 COMPLETE=1 表示"已取走本件数据"→ 上位机清 Read_ready。
                //    另加超时兜底（ReadReadyTimeoutMs 未等到 COMPLETE 就强制清），防 MES 停机时卡死后续所有件。
                if (_readReady)
                {
                    // V2.18.7：COMPLETE 是 DBB4200 的某一位（默认 D4200.3），按位读。
                    // V3.0.21：改读原始字节并计入采样直方图（超时纪要依据）；位号非法按未置位处理。
                    byte rawBoolByte = ReadFirstByte(_cfg.BoolByteOffset);
                    RecordCompleteSample(rawBoolByte);
                    int completeBit = _cfg.ReadCompleteBit;
                    bool complete = completeBit >= 0 && completeBit <= 7
                        && (rawBoolByte & (1 << completeBit)) != 0;
                    if (complete)
                    {
                        _readReady = false;
                        WriteBit(_cfg.BoolByteOffset, _cfg.ReadReadyBit, false, "Read_ready");
                        ResetCompleteSamples();
                        LogHelper.Info($"S7 中转：MES 已回 COMPLETE，Read_ready 已清 0（本件握手完成）——"
                            + $"SN=\"{_lastWrittenSerial}\"，判定={ResultText(_lastWrittenResult)}");
                    }
                    else if ((DateTime.UtcNow - _readReadySetUtc).TotalMilliseconds >= ReadReadyTimeoutMs)
                    {
                        // V3.0.21：超时告警带"等待期间 DBB4200 采样纪要"（采样次数/字节分布/四个位状态），
                        // 现场凭它区分 MES 是否在线、COMPLETE 是否出现过 1、READY 是否真置起来、有没有采样。
                        string sampleSummary = S7SignalCodec.BuildByteSampleSummary(
                            _completeSampleHist, ReadReadyTimeoutMs,
                            _cfg.PlcHeartbeatBit, _cfg.MesHeartbeatBit, _cfg.ReadReadyBit, _cfg.ReadCompleteBit);
                        _readReady = false;
                        WriteBit(_cfg.BoolByteOffset, _cfg.ReadReadyBit, false, "Read_ready");
                        ResetCompleteSamples();
                        LogHelper.Warn($"S7 中转：Read_ready 置 1 后 {ReadReadyTimeoutMs}ms 未收到 MES 的 COMPLETE，"
                            + $"已强制清 0（本件 SN=\"{_lastWrittenSerial}\"，判定={ResultText(_lastWrittenResult)}；"
                            + sampleSummary
                            + "；请检查 MES 侧订阅/COMPLETE 位号配置）");
                    }
                }

                // ②.5 整件"超长兜底"结算（V2.18.1 引入；V2.18.5 降级为最后一道自愈）：
                //     正常生产靠"应检点位集合到齐"立即结算，这里只兜"这一件彻底没人管了"
                //     （相机全坏/产线散场/PLC 永久漏发），保证 MES 最终能收到数据。
                TrySettleAggregateByTimeout();

                // ②.6 新件清零（V2.18.11）：把 DB1 上残留的上一件旧条码/判定清掉，
                //     写"本件 SN + Result=0（未出）"，不置 READY——避免新件检测期间
                //     现场/MES 看到上一件的完整结论而误判。安全条件见方法注释。
                TryClearStaleDataForNewPiece();

                // ③ 从待发送队列取最前面一件，写 Barcode + Result，然后置 Read_ready=1 通知 MES 来取。
                //    顺序红线：先把数据落 DB1，再置 Read_ready——MES 见到 READY 时数据必已就绪。
                //    【V2.18.5 为什么改成队列】结算（写 _result）与发送解耦：协调器结算上一批后
                //    会立刻 BeginPiece 开始下一件并清 _result，若直接从 _result 读，上一件永远发不出去。
                PendingPiece piece;
                lock (_stateLock)
                {
                    piece = _pending.Count > 0 ? _pending.Peek() : null;
                }
                // 只有"上一件已被 MES 取走（Read_ready 已清）"才写新件——若上一件 MES 还没取走
                // （_readReady 仍为 true），本轮先不覆盖数据，等下轮（避免 MES 读到
                // "READY 置位但数据已被下一件覆盖"的错配）。
                if (piece != null && !_readReady)
                {
                    WriteBarcode(piece.Serial);
                    WriteResult(piece.Result);
                    _lastWrittenSerial = piece.Serial;
                    _lastWrittenResult = piece.Result;
                    // 数据（条码+判定）已落 DB1 → 立刻出队。
                    // 【为什么不等 Read_ready 写完】若置 Read_ready 时刚好断连抛异常，队列里还留着
                    // 这件的话，重连后 MES 取走本件、下一轮会把同一件再发一遍（MES 重复计数）。
                    // 数据已交付即出队；Read_ready 置位失败由重连后的 FullRewriteNoLock 用
                    // _lastWrittenSerial/_lastWrittenResult 补写并重新置位，不会丢。
                    // 必须确认队首仍是同一实例：PerStation 模式下新点位到达会清空队列重建。
                    lock (_stateLock)
                    {
                        if (_pending.Count > 0 && ReferenceEquals(_pending.Peek(), piece)) _pending.Dequeue();
                    }
                    _readReady = true;
                    _readReadySetUtc = DateTime.UtcNow;
                    ResetCompleteSamples();   // V3.0.21：新一轮等待从 0 开始采样（超时纪要只统计本件等待期）
                    WriteBit(_cfg.BoolByteOffset, _cfg.ReadReadyBit, true, "Read_ready");
                    LogHelper.Info($"S7 中转：已写 DB{_cfg.DataBlock} 并置 Read_ready——SN=\"{piece.Serial}\"（{piece.Serial.Length} 字符）"
                        + $" → DBB{_cfg.BarcodeOffset}（S7 String[{S7SignalCodec.NormalizeBarcodeChars(_cfg.BarcodeMaxChars)}]，共 "
                        + $"{S7SignalCodec.BarcodeAreaBytes(_cfg.BarcodeMaxChars)} 字节含 2 字节头）；判定={ResultText(piece.Result)} → DBD{_cfg.ResultOffset}（REAL）；"
                        + $"Read_ready=1 → D{_cfg.BoolByteOffset}.{_cfg.ReadReadyBit}；等待 MES 取走（队列剩余 {_pending.Count} 件）");
                }

                // ④ 读回 MES_heartbeat（只读，文档 7.3 注意 1：上位机不覆盖 MES 写的点位）。
                //    V2.18.7：按位读（默认 D4200.1），仅用于状态展示/排查；
                //    读失败按断连处理（与写一致）。
                ReadBit(_cfg.BoolByteOffset, _cfg.MesHeartbeatBit, "MES_heartbeat");
            }
            catch (Exception ex)
            {
                // 任何异常（网络断/PLC 停机/地址越界）都按断连处理：断连标记 + 退避重连，不抛给调用方
                LastError = ex.Message;
                LogHelper.Warn($"S7 中转写入失败（将断线重连）：{ex.Message}");
                MarkDisconnected();
            }
            finally
            {
                Interlocked.Exchange(ref _writing, 0);
            }
        }

        // "上次已写进 DB1"的快照（仅写线程读写）：用于重连全量重写与日志追溯。
        private string _lastWrittenSerial;
        private int _lastWrittenResult = -1;

        /// <summary>
        /// 新件清零（V2.18.11，仅 Aggregate + clearOnNewPiece=true，写线程调用）：
        /// 把 DB1 上残留的上一件旧结论换成"本件 SN + Result=0（未出）"，**不置 Read_ready**。
        ///
        /// 【为什么不在 BeginPiece 里直接写】BeginPiece 由协调器在后台轮询线程调用，
        /// 那里做网络 IO 会拖慢 40004 握手节拍、也违反"采集与写入解耦"（文档 6.3）——
        /// BeginPiece 只置 <see cref="_needClear"/> 标志，写动作交给本服务自己的写线程。
        ///
        /// 【安全窗口（四个条件缺一不可，顺序即优先级）】
        ///   ① `_pending.Count > 0`：有已结算未发送的件 → 不清（下一轮就会被那件覆盖，
        ///      现在清只会让现场短暂看到"本件 SN + 0"，反而误导）；保留标志等它发完；
        ///   ② `_readReady`：MES 还没取走上一件 → 不清（绝不能覆盖 MES 还没读的数据）；
        ///      保留标志等 COMPLETE/超时把 READY 清掉；
        ///   ③ `_resultReady`：本件已结算 → 不清（结算入队时标志已作废，这里是双保险）；
        ///   ④ 以上都满足 → 写 Barcode=本件 SN、Result=0.0，READY 保持 0。
        ///
        /// 【幂等与重试】写失败（断线等）抛异常走统一"断连 + 退避重连"链路，标志**保留**，
        /// 重连后下一轮自动重试；清零内容本身就是"SN + 0"，重复写无副作用。
        /// 【SN 竞态】清零期间若又换件/补录（_serial 变了），不清标志——下一轮按最新 SN 再清一次。
        /// </summary>
        private void TryClearStaleDataForNewPiece()
        {
            string serial;
            lock (_stateLock)
            {
                if (!_needClear) return;
                if (_pending.Count > 0) return;   // ① 有已结算未发送件：等它先发
                if (_readReady) return;           // ② MES 未取走上一件：绝不能覆盖
                if (_resultReady) return;         // ③ 本件已结算：清零无意义（双保险）
                serial = _serial ?? "";
            }

            // 网络 IO 必须在 _stateLock 之外：WriteBarcode/WriteResult 内部取 _lock，
            // 而 EnsureConnected/FullRewriteNoLock 的锁顺序是 _lock → _stateLock，
            // 反向嵌套会死锁（与既有"日志 IO 不占业务锁"同一纪律）。
            WriteBarcode(serial);
            WriteResult(0);

            bool cleared;
            lock (_stateLock)
            {
                // 清零期间 SN 又变了（极快换件/人工补录）：保留标志，下一轮按最新 SN 再清一次。
                cleared = string.Equals(_serial ?? "", serial, StringComparison.Ordinal);
                if (cleared) _needClear = false;
            }

            if (cleared)
            {
                LogHelper.Info($"S7 中转：新件已开始，清零 DB{_cfg.DataBlock} 上一件旧结论——"
                    + $"本件 SN=\"{serial}\" → DBB{_cfg.BarcodeOffset}（S7 String[{S7SignalCodec.NormalizeBarcodeChars(_cfg.BarcodeMaxChars)}]），"
                    + $"Result=未出(0) → DBD{_cfg.ResultOffset}（REAL）；Read_ready 保持 0（MES 不会把清零当结果取走）");
            }
            else
            {
                // 清零写入成功，但期间 SN 已变（换件/人工补录）：标志保留，下一轮按最新 SN 重清。
                LogHelper.Info($"S7 中转：新件清零写入完成，但期间 SN 已变化（本次写的是 \"{serial}\"），"
                    + "保留待清零标志，下一轮按最新 SN 重清");
            }
        }

        /// <summary>
        /// 确保 S7 连接可用（后台线程调用）。未连接且退避时间已到 → 尝试建连；
        /// 建连成功立即"全量重写一次 DB1"（文档 6.1：重连后全量重写，避免数据不一致），
        /// 并把退避重置为 1 秒。建连失败按指数退避 1→2→4→8→…→30 秒。
        /// </summary>
        /// <returns>true=已连接可写；false=本轮不可写（未连上/退避中）</returns>
        private bool EnsureConnected()
        {
            lock (_lock)
            {
                if (_disposed) return false;
                // 【V3.0.25 授权管控增强】未激活 → 不与 S7-300 通讯（MES 中转链路）。
                // 放在 "已连接就 return true" 之前：未激活时既不新建连接，
                // 也会把已建立的连接真的关掉（否则授权已失效、DB1 还在被写，等于管控没生效）。
                if (!LicenseRuntime.CommsAllowed)
                {
                    if (_s7 != null || _connected)
                    {
                        ClosePlcNoLock();
                        _connected = false;
                        LogHelper.Warn("授权无效：已断开与 S7-300 的通讯（MES 中转停止写入 DB1）");
                    }
                    return false;
                }
                if (_s7 != null && _connected) return true;

                // 退避未到：本轮直接跳过（不打日志，防刷屏）
                if (DateTime.UtcNow < _nextConnectUtc) return false;

                // 关掉旧的（可能半死连接），准备重建
                ClosePlcNoLock();

                try
                {
                    // HSL 是商业授权库：每次建连前确保授权已注册（幂等快路径，已授权直接返回；
                    // 未授权时按 30s 节流记 Warn，不阻断通讯——受限流运行，由现场补 hsl.dat）
                    Kaleidoscope.Utils.HslAuthorization.EnsureRegistered();

                    int timeout = Math.Max(500, Math.Min(30000, _cfg.TimeoutMs));
                    _s7 = new SiemensS7Net(MapSiemensPlc(_cfg.CpuType), (_cfg.IpAddress ?? "").Trim());
                    // Rack/Slot 是 byte：配置是 short，必须钳位再转（越界会抛 OverflowException）
                    _s7.Rack = (byte)Math.Max(0, Math.Min(7, (int)_cfg.Rack));
                    _s7.Slot = (byte)Math.Max(0, Math.Min(31, (int)_cfg.Slot));
                    // ConnectTimeOut 是 HSL 真正生效的 TCP 建连超时（对比 S7.Net 的 Open() 会卡 21s）
                    _s7.ConnectTimeOut = timeout;
                    _s7.ReceiveTimeOut = timeout;
                    // HSL 12.x 起 DeviceTcpNet 由 CommunicationPipe 统一管理连接、默认即持久连接，
                    // 旧的 SetPersistentConnection() 已标记过时，不再调用。

                    OperateResult connect = _s7.ConnectServer();
                    if (!connect.IsSuccess)
                        throw new Exception(connect.Message);
                    _connected = true;

                    _retrySeconds = 1;                        // 连上即重置退避
                    LastError = "";
                    // V3.0.21：重连成功恢复原生位写尝试（误降级/环境变化可自愈）；
                    // 告警去重标志 _bitWriteFallbackWarned 不复位，防每次重连重复刷日志。
                    _bitWriteUnsupported = false;
                    LogHelper.Info($"S7-300 已连接：{_cfg.IpAddress} rack{_cfg.Rack}/slot{_cfg.Slot}，DB{_cfg.DataBlock}");
                    FullRewriteNoLock();                       // 全量重写一次，保证断线期间丢的状态补齐
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    // 指数退避：1s、2s、4s、8s…上限 30s（文档 6.1）
                    _retrySeconds = Math.Min(_retrySeconds * 2, 30);
                    _nextConnectUtc = DateTime.UtcNow.AddSeconds(_retrySeconds);
                    LogHelper.Warn($"S7-300 连接失败（{_cfg.IpAddress} rack{_cfg.Rack}/slot{_cfg.Slot}）："
                        + $"{ex.Message}；{_retrySeconds}s 后重试（排查：ping 通？TCP 102 通？Slot 是否为 2？）");
                    ClosePlcNoLock();
                    return false;
                }
            }
        }

        /// <summary>
        /// 全量重写 DB1 的关键区（连接/重连成功后调用，文档 6.1"重连后全量重写"）。
        /// 只写上位机拥有的点位（心跳/Read_ready/Barcode/Result），【不碰】MES_heartbeat/COMPLETE
        /// （那是 MES 写的，覆盖会与 MES 打架，见文档 7.3 注意 1）。
        /// 失败只记日志：下一轮 WriteCycle 会走正常写入路径重试。
        /// </summary>
        private void FullRewriteNoLock()
        {
            try
            {
                // 测试暂停期间不写业务点位（V2.18.6）：否则建连瞬间就把测试页刚写的值覆盖掉。
                if (_suspendBackgroundWrite)
                {
                    LogHelper.Info($"S7 中转：连接已建立，但后台自动写入处于暂停状态，跳过全量重写（DB{_cfg.DataBlock} 保持原值）");
                    return;
                }
                // 取"当前该摆在 DB1 里的那一件"（V2.18.5，两处来源）：
                //   - _readReady=true：上一件已写、正等 MES 取走 → 重写它（断线期间 DB1 可能丢了数据）；
                //   - 否则取待发送队列的队首（已结算、还没发出去的那件）。
                // 两者都没有 → 不写 Barcode/Result（保持 DB1 原值，绝不把上一件已发出的数据覆盖成空）。
                string serial = null;
                int result = 0;
                if (_readReady)
                {
                    serial = _lastWrittenSerial;
                    result = _lastWrittenResult;
                }
                else
                {
                    lock (_stateLock)
                    {
                        if (_pending.Count > 0)
                        {
                            PendingPiece p = _pending.Peek();
                            serial = p.Serial;
                            result = p.Result;
                        }
                    }
                }

                WriteBitNoLock(_cfg.BoolByteOffset, _cfg.PlcHeartbeatBit, _heartbeat, "PLC_heartbeat");
                WriteBitNoLock(_cfg.BoolByteOffset, _cfg.ReadReadyBit, _readReady, "Read_ready");
                if (serial != null)
                {
                    WriteBarcodeNoLock(serial);
                    WriteResultNoLock(result);
                    // 全量重写后对齐"上次已写"快照（供日志/握手追溯）
                    _lastWrittenSerial = serial;
                    _lastWrittenResult = result;
                }

                // 重连后的状态快照：现场排查"断线恢复后 DB1 到底被写成了什么"的关键证据
                LogHelper.Info($"S7 中转：连接建立后全量重写 DB{_cfg.DataBlock}——"
                    + $"PLC_heartbeat={BoolText(_heartbeat)}→D{_cfg.BoolByteOffset}.{_cfg.PlcHeartbeatBit}，"
                    + $"Read_ready={BoolText(_readReady)}→D{_cfg.BoolByteOffset}.{_cfg.ReadReadyBit}，"
                    + (serial != null
                        ? $"SN=\"{serial}\"，判定={ResultText(result)}→DBD{_cfg.ResultOffset}（REAL）"
                        : "无待发送件（Barcord/Result 保持 DB1 原值不写）"));
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"S7 中转全量重写失败（下一周期重试）：{ex.Message}");
            }
        }

        /// <summary>
        /// 写某一位（V2.18.7，4 个布尔共享 DBB4200 的 D4200.0~.3）。
        /// 【为什么必须按位写】旧实现每个布尔写 2 字节（{0x01,0x00}），会把同一字节里
        /// MES 写的 MES_heartbeat / COMPLETE 位一起清零——心跳每秒翻转就会抹掉 MES 的状态。
        /// </summary>
        private void WriteBit(int byteOffset, int bit, bool value, string name)
        {
            lock (_lock) { WriteBitNoLock(byteOffset, bit, value, name); }
        }

        /// <summary>写位的内部实现（调用方已持 _lock）。</summary>
        private void WriteBitNoLock(int byteOffset, int bit, bool value, string name)
        {
            if (bit < 0 || bit > 7)
            {
                // 位号脏值（手改 json 写错）：只告警一次，绝不按"位 0"瞎写
                string key = name + "@bit" + bit;
                if (!string.Equals(_lastRangeWarnKey, key, StringComparison.Ordinal))
                {
                    _lastRangeWarnKey = key;
                    LogHelper.Warn($"S7 中转：{name} 位号 {bit} 非法（必须 0~7），本次跳过写入，请检查【S7 中转配置】");
                }
                return;
            }
            if (!CheckRange(byteOffset, 1, name)) return;

            // 首选 S7 位地址写：PLC 侧只改这一位，不触碰同字节的其它位
            if (!_bitWriteUnsupported)
            {
                if (_s7 == null || !_connected)
                    throw new Exception($"{name} 位写入失败（DB{_cfg.DataBlock}.DBB{byteOffset}.{bit}）：S7 未连接");
                OperateResult r = _s7.Write(DbBitAddress(byteOffset, bit), value);
                if (r != null && r.IsSuccess)
                {
                    if (_cfg.VerboseLog)
                        LogHelper.Info($"S7 中转[详细]：{name} 位写 DB{_cfg.DataBlock}.DBX{byteOffset}.{bit}={BoolText(value)}"
                            + "（只改本位，不覆盖 MES 的位）");
                    return;
                }
                string bitErr = r == null ? "无返回结果" : (r.Message ?? "");
                // 【V3.0.21 红线】只有明确的"位地址语法/格式不被支持"才永久降级为读-改-写；
                // 网络超时/断线等错误必须抛出去走 WriteCycle 的统一"断连 + 退避重连"。
                // 绝不能把一次网络抖动误判成"位地址不可用"（2026-12-25 17:44:54 现场事故：
                // 一次 Socket Timeout 触发降级，之后永久走读改写，存在与 MES 并发写同字节的风险）。
                if (IsBitAddressUnsupportedError(bitErr))
                {
                    _bitWriteUnsupported = true;
                    if (!_bitWriteFallbackWarned)
                    {
                        _bitWriteFallbackWarned = true;
                        LogHelper.Warn($"S7 中转：位地址写入不可用（{bitErr}），"
                            + "已降级为\"读 1 字节 → 改位 → 写回\"（功能不变，但请留意同字节并发写；"
                            + "此提示只出现一次）");
                    }
                }
                else
                {
                    throw new Exception($"{name} 位写入失败（DB{_cfg.DataBlock}.DBB{byteOffset}.{bit}）：{bitErr}");
                }
            }

            // 降级路径：读-改-写单字节（保留其它位）
            byte current = ReadByteNoLock(byteOffset, name);
            byte updated = S7SignalCodec.BuildBooleanBit(current, bit, value);
            if (updated == current)
            {
                if (_cfg.VerboseLog)
                    LogHelper.Info($"S7 中转[详细]：{name} 位 {byteOffset}.{bit} 已是 {BoolText(value)}，无需写");
                return;
            }
            WriteBytesNoLock(byteOffset, new[] { updated }, name);
            if (_cfg.VerboseLog)
                LogHelper.Info($"S7 中转[详细]：{name} 位写（读-改-写）DB{_cfg.DataBlock}.DBB{byteOffset}"
                    + $" {current:X2}→{updated:X2}，位{bit}={BoolText(value)}");
        }

        /// <summary>读某一位（V2.18.7）：读 1 字节再取位；位号非法/未连接返回 false。</summary>
        private bool ReadBit(int byteOffset, int bit, string name)
        {
            if (bit < 0 || bit > 7) return false;
            byte b = ReadFirstByte(byteOffset);
            return (b & (1 << bit)) != 0;
        }

        /// <summary>重置 COMPLETE 等待期采样统计（V3.0.21，仅写线程调用）。</summary>
        private void ResetCompleteSamples()
        {
            Array.Clear(_completeSampleHist, 0, _completeSampleHist.Length);
        }

        /// <summary>记录一次 DBB4200 原始字节采样（V3.0.21，仅写线程调用）。</summary>
        private void RecordCompleteSample(byte raw)
        {
            _completeSampleHist[raw]++;
        }

        /// <summary>
        /// 判断 S7 位地址写失败消息是否属于"位地址语法/格式不被支持"（V3.0.21 纯函数）。
        /// 用于区分两种情况：
        ///   - true → HSL 版本/驱动不认识 DB1.4200.2 这种位地址，允许永久降级为读-改-写；
        ///   - false → 网络超时/断线/未知错误，按断线重连处理，绝不降级（重连后恢复位写）。
        /// 【口径】先排除网络/连接类关键词（Timeout/Socket/Pipe/连接/超时/拒绝/重置/网络），
        /// 再匹配地址/语法/格式/不支持类关键词；都不含时保守返回 false（宁可重连一次，也不误关位写）。
        /// </summary>
        public static bool IsBitAddressUnsupportedError(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return false;
            string m = message.ToLowerInvariant();
            // ① 网络/连接/超时类：即使消息里凑巧带"地址"字样也绝不能当"语法不支持"
            string[] netKeys =
            {
                "timeout", "timed out", "socket", "pipetcp", "超时", "连接", "断网", "网络",
                "refused", "reset", "拒绝", "远程主机"
            };
            for (int i = 0; i < netKeys.Length; i++)
            {
                if (m.IndexOf(netKeys[i], StringComparison.Ordinal) >= 0) return false;
            }
            // ② 明确的地址/语法/格式/不支持类关键词
            string[] syntaxKeys =
            {
                "地址格式", "地址输入", "地址无效", "地址不合法", "地址不正确", "地址解析",
                "格式不正确", "格式错误", "语法", "不支持", "未支持", "not support", "unsupported",
                "invalid address", "address format", "address invalid", "parse error",
                "参数错误", "参数不正确", "非法地址"
            };
            for (int i = 0; i < syntaxKeys.Length; i++)
            {
                if (m.IndexOf(syntaxKeys[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>
        /// 新件开始时的醒目分隔横幅（V3.0.21 用户要求）：
        /// `**********************************（SN码）**************************************`。
        /// 空 SN（扫码失败还没补录）显示 `（无 SN）`；纯函数便于回归用例断言格式。
        /// </summary>
        public static string FormatNewPieceBanner(string serial)
        {
            string sn = string.IsNullOrWhiteSpace(serial) ? "无 SN" : serial.Trim();
            return "**********************************（" + sn + "）**************************************";
        }

        /// <summary>读 1 字节的内部实现（调用方已持 _lock；失败抛异常走统一断连链路）。</summary>
        private byte ReadByteNoLock(int offset, string name)
        {
            if (_s7 == null || !_connected)
                throw new Exception($"读取 {name}（DB{_cfg.DataBlock}.DBB{offset}）失败：S7 未连接");
            OperateResult<byte[]> r = _s7.Read(DbAddress(offset), 1);
            if (!r.IsSuccess)
                throw new Exception($"读取 {name}（DB{_cfg.DataBlock}.DBB{offset}）失败：{r.Message}");
            return (r.Content != null && r.Content.Length > 0) ? r.Content[0] : (byte)0;
        }

        /// <summary>
        /// 底层写 DB 字节（调用方已持 _lock）。HSL 的 Write 不抛异常、只返回 OperateResult，
        /// 失败在这里转成异常向上抛，由 WriteCycle 的统一 catch 做"断连标记 + 退避重连"——
        /// 这样上层业务代码（握手/汇总）一行都不用改，和 S7.Net 时代的失败语义完全一致。
        /// </summary>
        private void WriteBytesNoLock(int offset, byte[] buf, string name)
        {
            if (_s7 == null || !_connected)
                throw new Exception($"{name} 写入失败（DB{_cfg.DataBlock}.DBB{offset}）：S7 未连接");
            OperateResult r = _s7.Write(DbAddress(offset), buf);
            if (!r.IsSuccess)
                // 失败消息带上"写到哪、写的什么字节"——现场拿到日志就能判断是地址错、值错还是网络错
                throw new Exception($"{name} 写入失败（DB{_cfg.DataBlock}.DBB{offset}，字节 {BytesPreview(buf)}）：{r.Message}");
        }

        /// <summary>
        /// 把字节偏移翻译成 HSL 的西门子地址字符串（如 DB1 的 4200 → "DB1.DBB4200"）。
        /// 【为什么不写死 DB1】DataBlock 是配置项，换项目/换块号只改配置，代码零改动。
        /// </summary>
        private string DbAddress(int offset)
        {
            return "DB" + _cfg.DataBlock + ".DBB" + offset;
        }

        /// <summary>
        /// 把"字节偏移 + 位号"翻译成 HSL 的西门子位地址（如 DB1 的 4200.1 → "DB1.4200.1"）。
        /// 位地址写是 PLC 侧的原子位操作：只改目标位，不会覆盖同一字节里 MES 写的其它位
        /// （V2.18.7：4 个布尔共享 DBB4200，这是不误伤 MES 心跳/COMPLETE 的关键）。
        /// </summary>
        private string DbBitAddress(int offset, int bit)
        {
            return "DB" + _cfg.DataBlock + "." + offset + "." + bit;
        }

        /// <summary>DB1 容量（字节，文档 4.1：现场固定 Array[0..8431] of Byte = 8432 字节）。</summary>
        private const int Db1Size = 8432;

        /// <summary>最近一次越界告警的"信号名+偏移"（防每 200ms 刷一条同样的越界日志）。</summary>
        private string _lastRangeWarnKey = "";

        /// <summary>
        /// 校验写入区间是否落在 DB1 范围内（防配置错把偏移填到 8432 之外 → S7 报
        /// "Address out of range" 并每 200ms 抛一次异常刷屏）。
        /// 越界只告警一次（同一信号+偏移只报一条）并跳过本次写入，其它信号照常写。
        /// </summary>
        /// <param name="offset">起始字节偏移</param>
        /// <param name="length">要写的字节数</param>
        /// <param name="name">信号名（日志用）</param>
        /// <returns>true=区间合法可写；false=越界已跳过</returns>
        private bool CheckRange(int offset, int length, string name)
        {
            if (offset >= 0 && offset + length <= Db1Size) return true;
            string key = name + "@" + offset;
            if (!string.Equals(_lastRangeWarnKey, key, StringComparison.Ordinal))
            {
                _lastRangeWarnKey = key;
                LogHelper.Warn($"S7 中转：{name} 偏移 {offset}+{length} 字节超出 DB{_cfg.DataBlock} 容量 {Db1Size} 字节，"
                    + "本次跳过（请检查【S7 中转配置】里的字节偏移，指南 4.1：DB1 必须是 Array[0..8431] of Byte）");
            }
            return false;
        }

        /// <summary>
        /// 写 Barcord（V2.18.9：MES 点表 `Barcord String[18]`，**标准 S7 String，带 2 字节头**）。
        /// 从 BarcodeOffset 起连续写 `2 + BarcodeMaxChars`（默认 20）个字节：
        ///   byte0 = maxLen（字符容量，默认 18）
        ///   byte1 = actLen（实际字符数）
        ///   byte2.. = ASCII 字符，不足补 0x00，超长硬截断并记 WARN。
        /// 【为什么必须有头】客户 MES 按 String 读：没有头就会把首字符 '0'(0x30=48) 当 maxLen，
        /// 从第 3 字节开始取字符 → 条码丢前 2 位（`00789A25` 变 `789A25`）。
        /// 【为什么整段写满】不足补 0x00；若按实际长度写，上一件长条码的尾巴会被 MES 读到。
        /// 【地址】4204 起 20 字节占 DBB4204~4223，Result 在 4224，正好零重叠。
        /// </summary>
        private void WriteBarcode(string serial)
        {
            lock (_lock) { WriteBarcodeNoLock(serial); }
        }

        private void WriteBarcodeNoLock(string serial)
        {
            // 字符容量取配置（默认 18）；实际写 2 + 18 = 20 字节，越界校验按总字节算
            int charCapacity = S7SignalCodec.NormalizeBarcodeChars(_cfg.BarcodeMaxChars);
            int totalBytes = S7SignalCodec.BarcodeAreaBytes(charCapacity);
            if (!CheckRange(_cfg.BarcodeOffset, totalBytes, "Barcord")) return;
            string code = (serial ?? "").Trim();
            // 截断到字符容量（默认 18 字符）：纯 ASCII 一字符一字节，超长会压到后面的点
            if (code.Length > charCapacity)
            {
                LogHelper.Warn($"S7 中转：SN 超长已截断（{code.Length} > {charCapacity} 字符），原值={code}；"
                    + "Barcord 按 MES 点表为 String[" + charCapacity + "]（4204 起，含 2 字节头共 "
                    + totalBytes + " 字节），如需完整条码请与 MES 方确认扩大该区容量");
                code = code.Substring(0, charCapacity);
            }
            byte[] buf = S7SignalCodec.BuildBarcodeBytes(code, charCapacity);
            WriteBytesNoLock(_cfg.BarcodeOffset, buf, "Barcord");
            if (_cfg.VerboseLog)
                LogHelper.Info($"S7 中转[详细]：Barcord 写入 DB{_cfg.DataBlock}.DBB{_cfg.BarcodeOffset}"
                    + $"（S7 String[{charCapacity}]，共 {totalBytes} 字节：maxLen={charCapacity}、actLen={code.Length}）"
                    + $"——\"{code}\"");
        }

        /// <summary>
        /// 写 Result（V2.18.8：MES 点表 `Result REAL`，4 字节大端浮点）。
        /// OK=1 → {3F 80 00 00}、NG=2 → {40 00 00 00}、未出=0 → {00 00 00 00}。
        /// 【红线】不能直接把 BitConverter.GetBytes 的结果写出去（x86 是小端，
        /// MES 按 REAL 会读成大数/0），统一走 S7SignalCodec.BuildReal 做"单精度 → 大端"转换。
        /// 负数按 0 写（Result 只有 0/1/2，负数只可能是上游脏值）。
        /// </summary>
        private void WriteResult(int result)
        {
            lock (_lock) { WriteResultNoLock(result); }
        }

        private void WriteResultNoLock(int result)
        {
            if (!CheckRange(_cfg.ResultOffset, S7SignalCodec.RealTotalBytes, "Result")) return;
            int v = result;
            if (v < 0) v = 0;
            byte[] buf = S7SignalCodec.BuildReal(v);
            WriteBytesNoLock(_cfg.ResultOffset, buf, "Result");
            if (_cfg.VerboseLog)
                LogHelper.Info($"S7 中转[详细]：Result 写入 DB{_cfg.DataBlock}.DBD{_cfg.ResultOffset}="
                    + $"{ResultText(v)}（REAL 4 字节 {BytesPreview(buf)}，大端 IEEE754）");
        }

        /// <summary>
        /// 判定码转可读文本（日志用，编码与汇川结果寄存器/S7 Result 一致）：
        /// 0=未出、1=OK、2=NG，其它原样输出（不该出现，出现即说明上游传了脏值）。
        /// </summary>
        private static string ResultText(int v)
        {
            if (v == 1) return "OK(1)";
            if (v == 2) return "NG(2)";
            if (v == 0) return "未出(0)";
            return v + "";
        }

        /// <summary>布尔值转可读文本（日志用）：True(1) / False(0)。</summary>
        private static string BoolText(bool value)
        {
            return value ? "True(1)" : "False(0)";
        }

        /// <summary>
        /// 字节数组预览（日志用）：最多显示前 8 字节的十六进制，超出部分用" …"表示。
        /// 失败日志里带上它，现场能直接看出"当时想写的是什么值"（如 Result=NG 应为 00 02）。
        /// </summary>
        private static string BytesPreview(byte[] buf)
        {
            if (buf == null || buf.Length == 0) return "0 字节";
            var sb = new StringBuilder(buf.Length * 3);
            int n = Math.Min(buf.Length, 8);
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(buf[i].ToString("X2"));
            }
            if (buf.Length > n) sb.Append(" …");
            return sb.ToString();
        }

        /// <summary>
        /// 读某偏移的 1 个字节（只读 MES 写入的点位，文档 7.6）。
        /// 【V2.18.7 变更】MES 的四个布尔在同一个字节的位上，调用方应改用
        /// <see cref="ReadBit"/> 按位判断；本方法保留给"整字节观察/位降级路径"。
        /// 读失败按断连处理（与写一致），返回 0 表示"未读到/为 0"。
        /// </summary>
        private byte ReadFirstByte(int offset)
        {
            lock (_lock)
            {
                if (_s7 == null || !_connected) return 0;
                if (offset < 0 || offset >= Db1Size) return 0;   // 越界不读（防 S7 抛 Address out of range）
                // HSL 读失败不抛异常：转成异常交给 WriteCycle 统一 catch（断连标记 + 退避重连），
                // 与写操作保持同一套失败语义（原 S7.Net 的 ReadBytes 也是抛异常）。
                OperateResult<byte[]> r = _s7.Read(DbAddress(offset), 1);
                if (!r.IsSuccess)
                    throw new Exception($"读取偏移 {offset} 失败：{r.Message}");
                return (r.Content != null && r.Content.Length > 0) ? r.Content[0] : (byte)0;
            }
        }

        /// <summary>
        /// CPU 类型字符串 → HSL 西门子型号枚举（非法值回落 S300，现场固定 S7-300）。
        /// 映射表：S7200→S200、S7300→S300、S7400→S400、S71200→S1200、S71500→S1500；
        /// 兼容现场可能手填的 "S7-300"/"300" 等写法（去掉横线/前缀后再比）。
        /// </summary>
        private static SiemensPLCS MapSiemensPlc(string name)
        {
            string s = (name ?? "").Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
            if (s == "S7200" || s == "S200" || s == "200") return SiemensPLCS.S200;
            if (s == "S7300" || s == "S300" || s == "300") return SiemensPLCS.S300;
            if (s == "S7400" || s == "S400" || s == "400") return SiemensPLCS.S400;
            if (s == "S71200" || s == "S1200" || s == "1200") return SiemensPLCS.S1200;
            if (s == "S71500" || s == "S1500" || s == "1500") return SiemensPLCS.S1500;
            if (s == "S200SMART" || s == "200SMART") return SiemensPLCS.S200Smart;
            return SiemensPLCS.S300;   // 现场固定 S7-300（文档 3.2）
        }

        /// <summary>标记断连（异常路径调用）：关闭连接，交给 EnsureConnected 按退避重连。</summary>
        private void MarkDisconnected()
        {
            lock (_lock) { ClosePlcNoLock(); }
        }

        /// <summary>关闭并释放当前连接（调用方必须已持 _lock）。</summary>
        private void ClosePlcNoLock()
        {
            _connected = false;
            if (_s7 == null) return;
            // ConnectClose 只是关 socket；Dispose 释放内部资源。半死连接两种操作都可能抛，
            // 一律吞掉——下面直接把实例置 null 丢弃，下一次 EnsureConnected 会重新 new。
            try { _s7.ConnectClose(); } catch { }
            try { _s7.Dispose(); } catch { }
            _s7 = null;
        }

        // ────────────── 开发者模式"西门子 PLC"测试接口（V2.18.6）──────────────
        // 【设计原则】测试页绝不 new SiemensS7Net 直连——那样测的是"另一条连接"，
        // 与正式链路（同一实例、同一把锁、同一失败置断连/退避重连语义）不一致，测了也白测。
        // 下面三个方法全部复用服务自己的连接与错误处理，只是把"任意偏移读写"暴露出来。

        /// <summary>
        /// 测试页【立即连接/重连】：复用 EnsureConnected 的建连逻辑（含 HSL 授权、Rack/Slot 钳位、
        /// ConnectTimeOut），并跳过重连退避——用户手动点就应该立刻尝试一次，而不是等退避计时。
        /// </summary>
        /// <param name="error">失败原因（给界面直接展示，空串=成功）</param>
        public bool EnsureConnectedForTest(out string error)
        {
            error = "";
            if (_disposed) { error = "S7 中转服务已释放"; return false; }
            if (!_cfg.Enabled) { error = "S7 中转未启用（s7Relay.enabled=false）"; return false; }
            lock (_lock)
            {
                _nextConnectUtc = DateTime.UtcNow;   // 手动连接跳过指数退避
                if (EnsureConnected()) return true;
                error = string.IsNullOrEmpty(LastError) ? "连接失败（详见日志）" : LastError;
                return false;
            }
        }

        /// <summary>
        /// 测试页读任意偏移的字节（只读操作，不会覆盖 DB1）。
        /// 【失败语义与正式链路一致】HSL 读失败不抛异常、只返回 OperateResult，这里转成
        /// "断连标记 + 退避重连"（与 WriteCycle 的 catch 完全相同），绝不吞掉错误让界面误以为成功。
        /// </summary>
        /// <param name="offset">DB1 起始字节偏移（0 起）</param>
        /// <param name="length">读取字节数（1~1024）</param>
        /// <param name="data">读到的字节（失败时为 null）</param>
        /// <param name="error">失败原因（空串=成功）</param>
        public bool TestRead(int offset, int length, out byte[] data, out string error)
        {
            data = null;
            error = "";
            if (_disposed) { error = "S7 中转服务已释放"; return false; }
            if (!_cfg.Enabled) { error = "S7 中转未启用（s7Relay.enabled=false）"; return false; }
            if (length <= 0 || length > 1024) { error = "读取长度需在 1~1024 字节之间"; return false; }
            if (!CheckRange(offset, length, "测试读取"))
            {
                error = $"偏移 {offset}+{length} 字节超出 DB{_cfg.DataBlock} 容量 {Db1Size} 字节";
                return false;
            }

            lock (_lock)
            {
                if (_s7 == null || !_connected)
                {
                    // 没连接时先按正常流程建连（不重置退避，避免测试页频繁读把退避打穿）
                    if (!EnsureConnected())
                    {
                        error = string.IsNullOrEmpty(LastError) ? "S7 未连接（等待重连）" : LastError;
                        return false;
                    }
                }
                try
                {
                    OperateResult<byte[]> r = _s7.Read(DbAddress(offset), (ushort)length);
                    if (!r.IsSuccess)
                        throw new Exception($"读取 DB{_cfg.DataBlock}.DBB{offset}（{length} 字节）失败：{r.Message}");
                    data = r.Content ?? new byte[0];
                    return true;
                }
                catch (Exception ex)
                {
                    // 与正式写入同一条失败链路：记录 → 断连标记 → 下一周期指数退避重连
                    LastError = ex.Message;
                    LogHelper.Warn($"S7 中转测试读取失败（将断线重连）：{ex.Message}");
                    MarkDisconnected();
                    error = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>
        /// 测试页写任意偏移的字节（字节由 <see cref="Utils.S7SignalCodec"/> 按信号类型组装，
        /// 保证与正式链路同一套布尔/条码/大端规则）。
        /// 【为什么不做信号名/取值解释】这里是"通电试线"层：给什么字节就写什么字节，
        /// 偏移/长度/码值由界面负责校验；这样现场也能用十六进制验证任意自定义点。
        /// 失败同样置断连 + 退避，界面会看到明确的错误文本。
        /// </summary>
        /// <param name="offset">DB1 起始字节偏移（0 起）</param>
        /// <param name="data">要写的字节（不能为空）</param>
        /// <param name="error">失败原因（空串=成功）</param>
        public bool TestWrite(int offset, byte[] data, out string error)
        {
            error = "";
            if (_disposed) { error = "S7 中转服务已释放"; return false; }
            if (!_cfg.Enabled) { error = "S7 中转未启用（s7Relay.enabled=false）"; return false; }
            if (data == null || data.Length == 0) { error = "没有要写入的字节"; return false; }
            // 越界防御：DB1 固定 Array[0..8431]，写出去只会让 S7 报 "Address out of range"
            if (!CheckRange(offset, data.Length, "测试写入"))
            {
                error = $"偏移 {offset}+{data.Length} 字节超出 DB{_cfg.DataBlock} 容量 {Db1Size} 字节";
                return false;
            }

            lock (_lock)
            {
                if (!EnsureConnected())
                {
                    error = string.IsNullOrEmpty(LastError) ? "S7 未连接（等待重连）" : LastError;
                    return false;
                }
                try
                {
                    WriteBytesNoLock(offset, data, "测试写入");
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    LogHelper.Warn($"S7 中转测试写入失败（将断线重连）：{ex.Message}");
                    MarkDisconnected();
                    error = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>
        /// 测试页写"某字节的某一位"（V2.18.7，4 个布尔共享 DBB4200 后新增）。
        ///
        /// 【为什么必须走服务而不是 TestWrite 整字节】整字节写会把同一字节里 MES 写的
        /// MES_heartbeat / COMPLETE 位一起覆盖；测试页发"PLC_heartbeat=1"时若整字节写
        /// `01 00`，现场会看到"发完心跳，MES 的 COMPLETE 也没了"，误判成 MES 问题。
        /// 本方法内部走正式链路同一条 <see cref="WriteBitNoLock"/>（优先 S7 位写；仅"位地址语法不支持"
        /// 才降级读-改-写，网络超时按断线重连处理，V3.0.21 修正）。
        /// </summary>
        /// <param name="offset">DB1 字节偏移（0 起）</param>
        /// <param name="bit">位号 0~7</param>
        /// <param name="value">目标电平</param>
        /// <param name="error">失败原因（空串=成功）</param>
        public bool TestWriteBit(int offset, int bit, bool value, out string error)
        {
            error = "";
            if (_disposed) { error = "S7 中转服务已释放"; return false; }
            if (!_cfg.Enabled) { error = "S7 中转未启用（s7Relay.enabled=false）"; return false; }
            if (bit < 0 || bit > 7) { error = "位号必须在 0~7 之间"; return false; }
            if (!CheckRange(offset, 1, "测试位写入"))
            {
                error = $"偏移 {offset}+1 字节超出 DB{_cfg.DataBlock} 容量 {Db1Size} 字节";
                return false;
            }

            lock (_lock)
            {
                if (!EnsureConnected())
                {
                    error = string.IsNullOrEmpty(LastError) ? "S7 未连接（等待重连）" : LastError;
                    return false;
                }
                try
                {
                    WriteBitNoLock(offset, bit, value, "测试位写入");
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    LogHelper.Warn($"S7 中转测试位写入失败（将断线重连）：{ex.Message}");
                    MarkDisconnected();
                    error = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>
        /// 释放服务（MainForm 关窗/热更时调用）：停定时器、关连接。
        /// 在途写入由 _disposed 标记自然收敛（下一轮直接返回），不再访问已释放对象。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _writeTimer?.Dispose(); } catch { }
            _writeTimer = null;
            lock (_lock) { ClosePlcNoLock(); }
            // 关闭时还没发出去的已结算数据：内存态，只能丢弃——记一条告警便于现场追溯
            // （正常情况 MES 秒回 COMPLETE，队列是空的；有残留说明 MES 侧长期没取数据）。
            int pending;
            lock (_stateLock) pending = _pending.Count;
            if (pending > 0)
                LogHelper.Warn($"S7 中转关闭时仍有 {pending} 件已结算数据未写入 DB1（MES 未取走），已随服务释放丢弃");
        }
    }
}
