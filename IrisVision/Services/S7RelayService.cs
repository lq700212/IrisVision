using System;
using System.Text;
using System.Threading;
using HslCommunication;
using HslCommunication.Profinet.Siemens;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Services
{
    /// <summary>
    /// S7-300 / MES 中转服务（V2.18.0）：把本件 SN、判定结果、心跳按固定偏移写进 S7-300 的 DB1，
    /// 客户 MES 只读 DB1 取数据（MES 点表不改，仅连接 Slot 1→2）。
    ///
    /// ┌──────────────────────────────────────────────────────────────────────┐
    /// │  业务线程（协调器）                S7RelayService                 S7-300 │
    /// │  ─────────────────                ────────────────                 ────── │
    /// │  扫码 OK/补录 ──SetSerialNumber──►  _serial（最新值缓存）               │
    /// │  判定完成   ──SetResult─────────►  _result（最新值缓存）               │
    /// │                                    │                                 │
    /// │                                    └─ 定时写线程（200ms）────────────►│ DB1  │
    /// │                                       ① 心跳翻转（1s）                │      │
    /// │                                       ② Read_ready 握手              │      │
    /// │                                       ③ Barcode（22 字节 S7 String） │      │
    /// │                                       ④ Result（2 字节大端 Word）    │      │
    /// │                                       ⑤ 读回 MES_heartbeat / COMPLETE│      │
    /// └──────────────────────────────────────────────────────────────────────┘
    ///
    /// 【架构依据】docs/S7-300_MES中转_上位机二次开发指南.md 第 5~7 章：
    ///   - 采集与写入解耦（6.3）：业务侧只调 SetSerialNumber/SetResult 更新缓存，本服务的后台
    ///     定时线程按 WriteIntervalMs 批量写；写入失败只记日志、下一周期重试，绝不影响生产流程。
    ///   - 单例连接 + 指数退避重连（6.1）：1s→2s→4s→8s，上限 30s；重连成功后全量重写一次 DB1。
    ///   - 批量写布尔（6.2）：PLC_heartbeat 单独写 2 字节（MES_heartbeat/COMPLETE 归 MES 写，
    ///     上位机【不覆盖】——文档 7.3 注意 1）。
    ///
    /// 【线程与红线】
    ///   - 所有网络 IO（Open/WriteBytes/ReadBytes）都在本服务自己的后台线程里执行，
    ///     【绝不】在 UI 线程或协调器轮询线程上同步调用（UI 禁 IO 红线，见 AGENTS.md）。
    ///   - SetSerialNumber/SetResult 只做字段赋值 + 置位"数据就绪"，微秒级返回，不阻塞调用方。
    ///   - 写失败不抛异常给调用方：本服务是"尽力而为"的数据上报，生产流程不依赖它。
    ///
    /// 【生命周期】归 MainForm 所有（BuildServices 创建、FormClosing/热更 Dispose），
    /// 与 PlcService/MesService 同级；协调器只持有引用调用，不负责释放。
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

        // ── 业务缓存（只保留最新值，不排队——文档 6.3：缓存只保留最新值，避免延迟累积）──
        private string _serial = "";       // 本件 SN（空串 = 无有效 SN，写空 S7 String）
        private int _result;               // 本件判定：0=未出，1=OK，2=NG

        // ── 整件汇总状态（V2.18.1，仅 ResultMode=Aggregate 时使用；受 _stateLock 保护）──
        // 说明：Aggregate 模式下"一个工件只往 MES 发一条"，所以必须自己攒各点位的判定，
        // 等整件所有点位都拍完再一次性发最终结论（NG 优先）。各字段含义：
        //   _aggNg        本轮是否已出现 NG（一旦为 true 就不再回退——NG 优先，绝不因后续 OK 抹掉）
        //   _aggShot      本轮已完成的点位数（每报一个点位 +1）
        //   _aggTarget    本轮应拍的总点位数（协调器 BeginPiece 传入，0=未知→只用空闲超时兜底）
        //   _aggLastUtc   最后一个点位结果的到达时刻（空闲超时兜底用）
        //   _resultReady  本件最终判定是否已出（Aggregate 模式下只有它为 true 才允许写 DB1，
        //                 避免"SN 刚到、判定还没出"就把 Result=0 推给 MES）
        private bool _aggNg;
        private int _aggShot;
        private int _aggTarget;
        private DateTime _aggLastUtc = DateTime.MinValue;
        private bool _resultReady;
        // 本件是否已由协调器 BeginPiece 显式开启（V2.18.1）。
        // 用于区分两种"点位数未知"：
        //   false = 协调器根本没调 BeginPiece（旧调用路径/单元测试直接调 SetResult）→ 立即结算，绝不丢结果；
        //   true  = 协调器调了 BeginPiece(0)（明确表示"点位数未知"）→ 只靠空闲超时兜底结算。
        private bool _pieceStarted;

        // ── 握手状态（仅写线程读写）──
        private bool _heartbeat;           // PLC_heartbeat 当前电平（每秒翻转）
        private DateTime _lastHeartbeatUtc = DateTime.UtcNow;
        private bool _readReady;           // Read_ready 当前是否已置 1
        private DateTime _readReadySetUtc; // Read_ready 置 1 的时刻（用于超时兜底复位）

        // ── 重连退避 ──
        private int _retrySeconds = 1;     // 下一次重连等待秒数（指数退避 1→2→4→8，上限 30）
        private DateTime _nextConnectUtc = DateTime.UtcNow;  // 最早允许重连的时刻

        /// <summary>
        /// Read_ready 置 1 后等待 MES 回 COMPLETE 的最长时间（毫秒，默认 15 秒）。
        /// 超时未等到 COMPLETE 就强制清 Read_ready 并告警——防"某件 MES 没取走"导致后续所有件
        /// 的数据都卡在"等待握手"里（现场 MES 停机/断网时的自愈兜底，宁可丢一件的握手也不卡死）。
        /// </summary>
        private const int ReadReadyTimeoutMs = 15000;

        /// <summary>连接状态（供主界面状态灯/开发者模式窗体展示）。</summary>
        public bool IsConnected => _connected;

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
        /// 更新本件 SN（协调器扫码 OK / 人工补录时调用，后台线程）。
        /// 只写缓存并标记"数据待取"，真正的写盘由后台线程按周期完成——微秒级返回，
        /// 绝不影响协调器的 40004 握手节拍。
        /// 传 "" 表示本件无有效 SN（扫码失败/超时），写空 S7 String 防上一件条码残留被 MES 误读。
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
        /// 更新本件判定结果（协调器拍照判定完成时调用，后台线程）。
        /// code 语义与汇川结果寄存器一致：1=OK、2=NG（其它值按 NG 处理，绝不把异常值当 OK）。
        ///
        /// 【V2.18.1 按 ResultMode 分两种语义（见 S7ResultModes）】
        ///   - `PerStation`：本调用就是"这个点位的结果"，立即写进 _result 并置 _resultReady，
        ///     后台线程下一个周期就发出去（同 SN 会有多条记录，后写覆盖前写）。
        ///   - `Aggregate`（默认）：本调用只是"又一个点位拍完了"，只累加统计
        ///     （_aggShot+1、出现过 NG 就置 _aggNg），**不立即发**；等整件所有点位都拍完
        ///     （_aggShot 达到 _aggTarget，或空闲超时兜底）才一次性结算成 1/2 发给 MES。
        ///     NG 优先：只要出现过一次 NG，整件就是 NG，绝不会被后续点位的 OK 抹掉。
        /// </summary>
        public void SetResult(int code)
        {
            if (!_cfg.Enabled || _disposed) return;
            // 编码归一：1=OK，其它（2/异常值）=NG——与汇川结果寄存器口径一致，绝不把脏值当 OK
            bool isOk = code == 1;
            int normalized = isOk ? 1 : 2;
            string log = null;   // 先在锁内拼好日志文本，锁外再写盘（日志 IO 不占业务锁）

            if (!S7ResultModes.IsAggregate(_cfg.ResultMode))
            {
                // PerStation：逐点位立即发（保持 V2.18.0 的原有行为）
                lock (_stateLock)
                {
                    _result = normalized;
                    _resultReady = true;
                }
                log = $"S7 中转：收到点位判定={ResultText(normalized)}"
                    + $"（ResultMode=PerStation，下个写入周期即写 DB{_cfg.DataBlock}.DBW{_cfg.ResultOffset}）";
            }
            else
            {
                // Aggregate：累加本点位判定，够数/超时才结算
                lock (_stateLock)
                {
                    if (!_pieceStarted)
                    {
                        // 极端兜底：协调器从未调 BeginPiece（旧调用路径/单点位场景）——
                        // 直接把本次当作"整件唯一的一个点位"，立即结算，绝不把结果丢掉。
                        _result = normalized;
                        _resultReady = true;
                        log = $"S7 中转：收到判定={ResultText(normalized)}"
                            + "（从未 BeginPiece，按整件唯一一个点位立即结算）";
                    }
                    else
                    {
                        _aggShot++;
                        if (!isOk) _aggNg = true;
                        _aggLastUtc = DateTime.UtcNow;
                        if (_aggTarget > 0 && _aggShot >= _aggTarget)
                        {
                            // 所有点位都拍完了 → 结算整件最终判定（NG 优先）
                            _result = _aggNg ? 2 : 1;
                            _resultReady = true;
                            log = $"S7 中转：本件{_aggShot}个点位已全部完成，汇总判定={ResultText(_result)}"
                                + $"（ResultMode=Aggregate，待写 DB{_cfg.DataBlock}.DBW{_cfg.ResultOffset}）";
                        }
                        else
                        {
                            // 未凑满：逐点位留痕，便于现场核对"这一件到底收到了几个点位、有没有 NG"
                            log = $"S7 中转：收到点位判定={ResultText(normalized)}（Aggregate 累计 {_aggShot}"
                                + (_aggTarget > 0 ? "/" + _aggTarget : "/?") + "，本件已出现 NG={_aggNg}）";
                        }
                    }
                }
            }

            if (log != null) LogHelper.Info(log);
        }

        /// <summary>
        /// 通知"新的一件开始了"（V2.18.1，协调器 BeginScanChannel 收到扫码请求时调用）：
        /// 重置整件汇总状态并清空上一件的判定，避免把上一件的 OK/NG 当成新件的结论发给 MES。
        ///
        /// 【为什么必须有这一步】SetSerialNumber 换 SN 时若不重置 _result，后台线程会立刻
        /// 看到"新 SN + 上一件的旧判定"这个组合（HasPendingChange 判定为有变化）→ 给 MES
        /// 发一条"新条码 + 旧结果"的错误记录。这是 V2.18.0 的缺陷，V2.18.1 一并修掉。
        ///
        /// 【_resultReady 的作用】新件刚开始时判定还没出，置 false 让后台线程【不写】Result
        /// （否则 MES 会看到 Result=0 的中间态）；等整件汇总完成（或 PerStation 首个点位
        /// 判定到达）才置 true 允许写。
        /// </summary>
        /// <param name="stationCount">本件预计要拍的点位数（0/负数=未知，此时只靠空闲超时结算）。
        /// 协调器按"当前型号各相机点位表条目数之和 − 已禁用点位数"传入，用于判断整件是否拍完。</param>
        public void BeginPiece(int stationCount)
        {
            if (!_cfg.Enabled || _disposed) return;
            lock (_stateLock)
            {
                _aggNg = false;
                _aggShot = 0;
                _aggTarget = Math.Max(0, stationCount);
                _aggLastUtc = DateTime.UtcNow;
                _result = 0;              // 清上一件判定，防"新 SN + 旧判定"错配
                _resultReady = false;     // 新件判定未出，暂不写 Result
                _pieceStarted = true;     // 标记"协调器已显式开启本件"（见字段注释）
            }
        }

        /// <summary>
        /// 整件空闲超时兜底（V2.18.1，仅 Aggregate 模式）：距最后一个点位结果超过
        /// AggregateIdleMs 且仍有未结算的判定时，把已攒到的结果结算掉。
        ///
        /// 【为什么需要】协调器逐点位跑，但 PLC 未必每个点位都发请求（点位禁用跳 3、
        /// 操作员中断、某点位失败后 PLC 停线），_aggShot 可能永远达不到 _aggTarget。
        /// 没有这个兜底，本件结果会一直卡着不发，MES 收不到任何数据。
        /// 有兜底时"宁可早发已攒到的结论"（NG 优先仍然成立），也不让数据石沉大海。
        /// </summary>
        /// <returns>本轮是否刚刚结算出一件（供调用方记日志）</returns>
        private bool TrySettleAggregateByTimeout()
        {
            if (S7ResultModes.IsAggregate(_cfg.ResultMode) == false) return false;
            int idleMs = Math.Max(500, _cfg.AggregateIdleMs);
            string log = null;
            lock (_stateLock)
            {
                if (_resultReady) return false;             // 已经结算过（或 PerStation 已出结果）
                if (_aggShot <= 0) return false;            // 一个点位都没拍到，没什么可结算
                if ((DateTime.UtcNow - _aggLastUtc).TotalMilliseconds < idleMs) return false;

                _result = _aggNg ? 2 : 1;
                _resultReady = true;
                log = $"S7 中转：整件空闲超过 {idleMs}ms 未再有新点位（已收 {_aggShot}"
                    + (_aggTarget > 0 ? $"/{_aggTarget}" : "") + " 个），按已攒结果结算判定="
                    + ResultText(_result) + "（ResultMode=Aggregate 超时兜底）";
            }
            // 锁外写日志（本方法由后台写线程调用，虽不占业务锁但保持统一纪律）
            if (log != null) LogHelper.Info(log);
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

                // ① 心跳：按 HeartbeatIntervalMs 翻转 PLC_heartbeat（文档 5.3 建议每秒一次）。
                //    布尔按"首字节 0x01 + 次字节 0x00"写（文档 4.2.2：写 Word=1 会变 {0x00,0x01}，
                //    首字节 0 会让 MES 永远读到 False）。
                int hbInterval = Math.Max(200, _cfg.HeartbeatIntervalMs);
                if ((DateTime.UtcNow - _lastHeartbeatUtc).TotalMilliseconds >= hbInterval)
                {
                    _heartbeat = !_heartbeat;
                    _lastHeartbeatUtc = DateTime.UtcNow;
                    WriteBool(_cfg.HeartbeatOffset, _heartbeat, "PLC_heartbeat");
                }

                // ② Read_ready 握手：MES 读到 COMPLETE=1 表示"已取走本件数据"→ 上位机清 Read_ready。
                //    另加超时兜底（ReadReadyTimeoutMs 未等到 COMPLETE 就强制清），防 MES 停机时卡死后续所有件。
                if (_readReady)
                {
                    bool complete = ReadFirstByte(_cfg.ReadCompleteOffset) != 0;
                    if (complete)
                    {
                        _readReady = false;
                        WriteBool(_cfg.ReadReadyOffset, false, "Read_ready");
                        LogHelper.Info($"S7 中转：MES 已回 COMPLETE，Read_ready 已清 0（本件握手完成）——"
                            + $"SN=\"{_lastWrittenSerial}\"，判定={ResultText(_lastWrittenResult)}");
                    }
                    else if ((DateTime.UtcNow - _readReadySetUtc).TotalMilliseconds >= ReadReadyTimeoutMs)
                    {
                        _readReady = false;
                        WriteBool(_cfg.ReadReadyOffset, false, "Read_ready");
                        LogHelper.Warn($"S7 中转：Read_ready 置 1 后 {ReadReadyTimeoutMs}ms 未收到 MES 的 COMPLETE，"
                            + $"已强制清 0（本件 SN=\"{_lastWrittenSerial}\"，判定={ResultText(_lastWrittenResult)}；"
                            + "请检查 MES 侧订阅/COMPLETE 偏移配置）");
                    }
                }

                // ②.5 整件汇总超时兜底（V2.18.1，仅 Aggregate）：PLC 未必每个点位都发请求，
                //     若久等不到"凑满点位数"就按已攒结果结算，避免本件结果永远发不出去。
                TrySettleAggregateByTimeout();

                // ③ 有数据待取：写 Barcode + Result，然后置 Read_ready=1 通知 MES 来取。
                //    顺序红线：先把数据落 DB1，再置 Read_ready——MES 见到 READY 时数据必已就绪。
                string serial; int result; bool resultReady;
                lock (_stateLock)
                {
                    serial = _serial;
                    result = _result;
                    resultReady = _resultReady;
                }
                // 只有"数据相对上次已写有变化"且"上一件已被 MES 取走（Read_ready 已清）"才写新件——
                // 若上一件 MES 还没取走（_readReady 仍为 true），本轮先不覆盖数据，等下轮
                // （避免 MES 读到"READY 置位但数据已被下一件覆盖"的错配）。
                // 【V2.18.1】Aggregate 模式下必须等"整件判定已出"（resultReady）才发：
                // 新件刚扫码时 SN 变了但判定还没出，此刻发出去就是"新条码 + 上一件旧判定/0"的脏数据。
                bool changed = HasPendingChange(serial, result);
                if (changed && !_readReady && resultReady)
                {
                    WriteBarcode(serial);
                    WriteResult(result);
                    _lastWrittenSerial = serial;
                    _lastWrittenResult = result;
                    _readReady = true;
                    _readReadySetUtc = DateTime.UtcNow;
                    WriteBool(_cfg.ReadReadyOffset, true, "Read_ready");
                    LogHelper.Info($"S7 中转：已写 DB{_cfg.DataBlock} 并置 Read_ready——SN=\"{serial}\"（{serial.Length} 字符）"
                        + $" → DBB{_cfg.BarcodeOffset}；判定={ResultText(result)} → DBW{_cfg.ResultOffset}；"
                        + $"Read_ready=1 → DBB{_cfg.ReadReadyOffset}；等待 MES 取走");
                }

                // ④ 读回 MES_heartbeat（只读，文档 7.3 注意 1：上位机不覆盖 MES 写的点位）。
                //    仅用于状态展示/排查；读失败按断连处理（与写一致）。
                ReadFirstByte(_cfg.MesHeartbeatOffset);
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

        /// <summary>
        /// 本轮是否需要写数据：缓存里的 SN/判定与"上次已写"不同即需要。
        /// 【为什么用"上次已写值"比对而不是一个 pending 布尔】SetSerialNumber/SetResult 是两路
        /// 独立调用（扫码先到、判定后到），若只用布尔标记，后到的判定会把先到的 SN 再写一遍
        /// （无害但多一次网络往返）；用"上次已写值"比对可让两路更新自然合并成一次写入，
        /// 减少请求数（文档 6.2 批量写要求）。
        /// </summary>
        private bool HasPendingChange(string serial, int result)
        {
            return !string.Equals(_lastWrittenSerial, serial, StringComparison.Ordinal)
                   || _lastWrittenResult != result;
        }

        // "上次已写进 DB1"的快照（仅写线程读写）：用于上面 HasPendingChange 的变化检测
        private string _lastWrittenSerial;
        private int _lastWrittenResult = -1;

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
                // 取一份业务缓存快照（_serial/_result 受 _stateLock 保护，写线程必须锁内读，防读到撕裂值）
                string serial;
                bool resultReady;
                int result;
                lock (_stateLock) { serial = _serial; resultReady = _resultReady; result = _result; }

                WriteBoolNoLock(_cfg.HeartbeatOffset, _heartbeat, "PLC_heartbeat");
                WriteBoolNoLock(_cfg.ReadReadyOffset, _readReady, "Read_ready");
                WriteBarcodeNoLock(serial);
                // 【V2.18.1】判定未出（resultReady=false，如刚启动/新件刚开始）时不写 Result：
                // 若强行写 0，会把 DB1 里"上一件已发出去的结果"覆盖成 0，MES 侧可能误判；
                // 保持 DB1 原值、等本件判定真正出来再写，语义更安全。
                if (resultReady) WriteResultNoLock(result);
                // 全量重写后，把"上次已写"快照对齐，避免紧接着的正常周期又重复写一遍
                _lastWrittenSerial = serial;
                _lastWrittenResult = resultReady ? result : _lastWrittenResult;

                // 重连后的状态快照：现场排查"断线恢复后 DB1 到底被写成了什么"的关键证据
                LogHelper.Info($"S7 中转：连接建立后全量重写 DB{_cfg.DataBlock}——"
                    + $"PLC_heartbeat={BoolText(_heartbeat)}→DBB{_cfg.HeartbeatOffset}，"
                    + $"Read_ready={BoolText(_readReady)}→DBB{_cfg.ReadReadyOffset}，"
                    + $"SN=\"{serial}\"，"
                    + (resultReady
                        ? $"判定={ResultText(result)}→DBW{_cfg.ResultOffset}"
                        : "判定未出（保持 DB1 原值不写）"));
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"S7 中转全量重写失败（下一周期重试）：{ex.Message}");
            }
        }

        /// <summary>写布尔信号：True→首字节 0x01 + 次字节 0x00；False→两字节全 0（文档 4.2.2 推荐写法）。</summary>
        private void WriteBool(int offset, bool value, string name)
        {
            lock (_lock) { WriteBoolNoLock(offset, value, name); }
        }

        /// <summary>写布尔的内部实现（调用方已持 _lock，避免重复加锁死锁）。</summary>
        private void WriteBoolNoLock(int offset, bool value, string name)
        {
            if (!CheckRange(offset, 2, name)) return;
            // 首字节 = 0x01/0x00、次字节固定 0：覆盖"MES 取首字节"与"MES 取整个 Word 非零"两种判定。
            // 绝不写成 {0x00,0x01}（Word=1，首字节是 0，MES 取首字节时永远读到 False）。
            var buf = new byte[] { (byte)(value ? 0x01 : 0x00), 0x00 };
            WriteBytesNoLock(offset, buf, name);
            // 详细日志（VerboseLog=true 才记）：心跳每秒翻转，常态全记会淹没业务日志。
            if (_cfg.VerboseLog)
                LogHelper.Info($"S7 中转[详细]：{name} 写入 DB{_cfg.DataBlock}.DBB{offset}={BoolText(value)}"
                    + $"（字节 {BytesPreview(buf)}；首字节判定与 Word 非零判定都成立）");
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
        /// 把字节偏移翻译成 HSL 的西门子地址字符串（如 DB1 的 8400 → "DB1.DBB8400"）。
        /// 【为什么不写死 DB1】DataBlock 是配置项，换项目/换块号只改配置，代码零改动。
        /// </summary>
        private string DbAddress(int offset)
        {
            return "DB" + _cfg.DataBlock + ".DBB" + offset;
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
        /// 写 Barcord（S7 String，22 字节，文档 4.3/7.4）：
        /// 偏移 0=最大长度（固定 20，与 MES 点表 S7STRING4204,20 对齐）、
        /// 偏移 1=实际长度、偏移 2~21=ASCII 字符（不足补 0）。
        /// 【长度硬约束】按 BarcodeMaxChars（默认 18）截断——S7 String 占 22 字节、与 Result
        /// 重叠 2 字节，19 位起会覆盖 Result（文档 4.4），必须在写之前截断。
        /// </summary>
        private void WriteBarcode(string serial)
        {
            lock (_lock) { WriteBarcodeNoLock(serial); }
        }

        private void WriteBarcodeNoLock(string serial)
        {
            if (!CheckRange(_cfg.BarcodeOffset, 22, "Barcord")) return;
            var buf = new byte[22];
            buf[0] = 20;   // 最大长度固定 20（MES 点表 S7STRING4204,20）
            string code = (serial ?? "").Trim();
            // 截断到安全长度（默认 18）：超长会覆盖 Result，必须硬截断并留痕
            int maxChars = Math.Max(1, Math.Min(20, _cfg.BarcodeMaxChars));
            if (code.Length > maxChars)
            {
                LogHelper.Warn($"S7 中转：SN 超长已截断（{code.Length} > {maxChars} 字符），原值={code}；"
                    + "条码 19 位起会覆盖 Result（文档 4.4），如需完整条码请联系 MES 方调整 Result 地址");
                code = code.Substring(0, maxChars);
            }
            buf[1] = (byte)code.Length;   // 实际长度
            if (code.Length > 0)
                Encoding.ASCII.GetBytes(code).CopyTo(buf, 2);
            WriteBytesNoLock(_cfg.BarcodeOffset, buf, "Barcord");
            if (_cfg.VerboseLog)
                LogHelper.Info($"S7 中转[详细]：Barcord 写入 DB{_cfg.DataBlock}.DBB{_cfg.BarcodeOffset}"
                    + $"（22 字节，头[最大长度]={buf[0]}，头[实际长度]={code.Length}）——\"{code}\"");
        }

        /// <summary>
        /// 写 Result（2 字节大端 Word，文档 7.5）：OK=1 → {0x00,0x01}，NG=2 → {0x00,0x02}。
        /// 【红线】不用 BitConverter.GetBytes（小端会写反），手动"高字节在前"组装。
        /// 值钳到 0~65535：负数/超界按 0 写（Word 是 16 位无符号）。
        /// </summary>
        private void WriteResult(int result)
        {
            lock (_lock) { WriteResultNoLock(result); }
        }

        private void WriteResultNoLock(int result)
        {
            if (!CheckRange(_cfg.ResultOffset, 2, "Result")) return;
            int v = result;
            if (v < 0) v = 0;
            if (v > 65535) v = 65535;
            var buf = new byte[2];
            buf[0] = (byte)((v >> 8) & 0xFF);   // 高字节在前（S7 大端）
            buf[1] = (byte)(v & 0xFF);
            WriteBytesNoLock(_cfg.ResultOffset, buf, "Result");
            if (_cfg.VerboseLog)
                LogHelper.Info($"S7 中转[详细]：Result 写入 DB{_cfg.DataBlock}.DBW{_cfg.ResultOffset}="
                    + $"{ResultText(v)}（字节 {BytesPreview(buf)}，大端高字节在前）");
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
        /// 【判定方式】统一按"首字节非零"判断——MES 按字节写是 0x01、按 Word 写首字节同样是 0x01；
        /// 不能用 (buf[0]&lt;&lt;8)|buf[1]==1 判断（MES 写 0x01 进首字节时按 Word 读是 256≠1）。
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
        }
    }
}
