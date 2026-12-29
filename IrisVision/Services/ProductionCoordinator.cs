using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Services
{
    /// <summary>
    /// 生产流程协调器：把 PLC 请求（扫码/上相机/下相机）、扫码得 SN、相机触发取图、结果上报串成循环。
    ///
///     【V2.7 协议（docs/IrisVision.md §5.5）：请求-结果-复位三拍式握手】
    /// 现场 PLC(汇川)做 Modbus TCP 主站、上位机做从站。PLC 分阶段发请求，上位机逐通道处理：
    ///   ┌─ 通道① 扫码（40001 请求 → 40004 结果 + 40007~40011 型号）─────────────┐
    ///   │ PLC 写 40001=1 → 上位机触发扫码枪/等手动 SN → 写型号 + 写结果(1=OK/2=NG) │
    ///   │ → PLC 读到结果后写 40001=0 → 上位机看到 40001 归 0 → 写 40004=0 复位     │
    ///   │ 【V2.14.33 人工补录覆盖】产品必须有 SN：扫码失败/超时上位机写 2，PLC      │
    ///   │  拿到 2 会死等补录（不复位请求、不判 NG），操作员补录完成上位机把 2      │
    ///   │  覆盖成 1，PLC 读到 1 才复位请求继续（见 StepScanChannel 步骤1）。      │
    ///   └───────────────────────────────────────────────────────────────────────┘
    ///   ┌─ 相机通道（V2.12.6 起【每台相机一路】，见相机表 PlcRequestAddress/PlcResultAddress）─┐
    ///   │ 第1台 40002 请求→40005 结果；第2台 40003→40006；第3台起 40008…/40012…（显式配置后）│
    ///   │ PLC 写请求=点位 → 上位机触发该相机拍点位→归档→显示→写结果(1/2/3)      │
    ///   │ → PLC 读到结果写请求=0 → 上位机看到归 0 → 写结果=0 复位（三拍同扫码）  │
    ///   └───────────────────────────────────────────────────────────────────────┘
    ///   结果值：0=默认/复位，1=OK，2=NG，3=点位禁用跳过（V1.12.28：禁用点位不拍照、
    ///   不显示、不计数，直接回 3 让 PLC 走下一工位）。
    ///     所有通道互斥串行（一次只处理一个，_activeCh），符合 PLC 串行时序；
    ///     请求只有被"认领"的通道处理，其余通道的请求在活动通道完成前不抢占。
    ///     【V3.0.12 相机通道释放只看握手、不再等拍照 Task 收尾】判定即写 → PLC 读走结果复位
    ///     请求 → 通道立即释放；上一拍的取图/归档/显示仍在后台继续（Task 只改自己那一拍的
    ///     ShotState），【跨相机】下一请求立即受理（消除"上相机末点等图期间挡住下相机点位1
    ///     请求"的主机侧潜在窗口；2026-12-24 现场日志显示该次为主机空闲、PLC 晚发 40003=1）；
    ///     【同相机】下一请求由 _imageBusy 挂起等上一拍照片管线收尾（防同相机并发取图/删源混图，
    ///     与旧 _taskDone 闸门等价但不互相阻塞）。
    ///     【V2.14.41 复位确认"边沿记忆"】三拍握手中"PLC 复位请求=0"是即逝中间态（PLC 读到
    ///     结果后写 0、随即写下一拍新请求）。PLC 轮询周期缩短时"0"窗口可能小于上位机轮询周期，
    ///     用"当前读到==0"判定会永久错过 → 通道锁死、后续请求不受理（现场"PLC 轮询改快拿不到
    ///     相机 OK/NG"）。故通道释放改为：观察到一次"请求==0"即记下（_reqResetSeen/_scanReqResetSeen
    ///     边沿记忆），相机通道另加"请求推进到另一点位=PLC 必已复位"兜底；详见 StepScanChannel
    ///     步骤1 / StepCameraChannel 步骤2。
    ///
    ///     【相机通道 ↔ 相机（V2.13.4 定稿，取代 V2.12.6 的"通道号=下标+1"）】：每个相机通道的
    ///     PLC 请求/结果地址显式配在该相机自己的配置里（PlcRequestAddress/PlcResultAddress，不再按
    ///     列表序号自动推导），_activeCh 直接存相机 ID（CameraId，上=2/下=1）；无相机ID的旧配置
    ///     回退"列表位置+1"保证唯一。曾把"协议通道号 1/2"当相机下标用导致错位/越界（V2.12.5 已修、
    ///     V2.12.6 根治、V2.13.4 再彻底改为相机ID，列表顺序从此与 PLC 通道无关）。
    ///
    /// 【点位与窗口】PLC 请求里带点位编号，该点位是【相机局部点位号】
    ///   （相机各自从 1 起、会重复），上位机按"该相机 ID + 这台相机的点位表"定位窗口
    ///   （见 TryResolveActiveWindow，窗口=相机点位表条目，前上相机后下相机分组）；
    ///   该窗口被禁用（当前型号 ModelWindowPointMap.Enabled=false，V3.0.0 前为全局
    ///   WindowEnabled）时视为"该点位跳过"，直接写结果 3。
    ///   存图点位 = 相机点位号（文件名 {点位}），按相机的 {相机} 目录层隔离（见 ImageStore）。
    ///
    /// 【线程】请求轮询在后台线程（PositionTimer），相机触发/取图/归档在 Task 后台线程。
    ///   V2.13.7 起相机结果"判定即写"：Task 里判定（T2）一返回就立即 WriteCameraResult 落 PLC 结果
    ///   寄存器，不再等取图/归档；取图/归档/显示成为纯异步补充材料（图缺失只影响显示/存图，
    ///   不回退结果）。Task 把结果写到本拍自己的 ShotState（V3.0.12 拆出），轮询线程兜底再写
    ///   一次（幂等）；通道释放只看握手回执（见 StepCameraChannel），同相机下一请求由 _imageBusy
    ///   串行把关（见 PollNewRequest）。界面刷新走事件
    ///   （InspectionFinished 由订阅方 Invoke 回 UI 线程）。本类不接触任何控件，纯业务编排。
    /// </summary>
    public class ProductionCoordinator : IDisposable
    {
        private readonly PlcService _plc;
        private readonly List<KeyenceIV4Camera> _cameras;   // 每台相机一个服务实例
        private readonly List<CameraConfig> _cameraCfgs;    // 对应的相机配置（程序映射/FTP目录等）
        private readonly ImageStore _imageStore;
        private readonly List<bool> _windowEnabled;         // 窗口→是否启用（V1.12.28；
                                                            //  V3.0.0 起由 MainForm 传入"当前型号"的
                                                            //  DisplayConfig.ResolveWindowEnabled 结果，
                                                            //  不再直接引用全局 display.windowEnabled）
        private readonly string _productModel;              // 固定产品型号（V2.7，每次扫码写入 PLC）
        /// <summary>S7-300 / MES 中转服务（V2.18.0）：本件 SN 与判定写进 S7-300 的 DB1，MES 只读 DB1。
        /// 归 MainForm 所有（BuildServices 创建/释放），协调器只调用不 Dispose。可为 null（未启用/未传时
        /// 等于没有 S7 中转通路，不影响汇川 PLC 的扫码/相机流程）。</summary>
        private readonly S7RelayService _s7;
        /// <summary>本地数据报表服务（V2.18.2）：按"件 + 点位"两级记录 SN/上下相机结果/点位明细/图片路径。
        /// 归 MainForm 所有（BuildServices 创建/释放），协调器只调用不 Dispose。可为 null（报表未启用/
        /// 未传时等于不记录）——报表故障绝不影响扫码/拍照/PLC 握手节拍（写入只入队，见 ReportService）。</summary>
        private readonly ReportService _report;
        /// <summary>窗口↔点位独立映射（V2.13，当前型号解析结果）：Points[i] = 窗口 i+1 对应的
        /// (相机ID CameraId, 点位号)。PLC 请求点位据此反查唯一窗口（见 TryResolveActiveWindow）。</summary>
        private readonly List<WindowPointItem> _windowPointMap;

        private readonly System.Threading.Timer _positionTimer;  // 请求轮询（后台线程）
        private volatile bool _running;   // 总开关
        private volatile bool _disposed;  // 已释放标记
        /// <summary>
        /// 本协调器实例的创建时刻（UTC，V2.14.36）。用于"启动磨合期"：
        /// 切型号/热更重建协调器时，上一代协调器在途的相机拍照 Task 可能还没收尾
        /// （T2 正在读判定 / 刚判定即写），而 PLC 的请求寄存器还是旧值。新协调器若
        /// 立即受理，会对同一个点位再触发一次相机（连续触发根因之一）。磨合期内在
        /// 不认领新请求，给旧 Task 留出"写完 PLC 结果 → PLC 读走并复位请求"的时间窗。
        /// 仅轮询线程读写。
        /// </summary>
        private readonly DateTime _startUtc;
        /// <summary>启动磨合期时长（毫秒，V2.14.36 起；V2.14.40 改为动态值）：新协调器建好后
        /// _startDrainMs 内不认领 PLC 请求，防止重建瞬间对上一代在途请求二次触发相机。见 _startUtc 注释。
        /// 【V2.14.40 动态化】原固定 1200ms 仅覆盖"旧 Task 正常判定即写（几百 ms）+ PLC 复位请求
        /// （~百 ms）"，但旧 Task 失败路径（T2 超时/读判定异常）耗时 = ResponseTimeoutMs（默认 5s），
        /// 远超 1200ms。磨合期满时旧 Task 还在等 T2 应答（T2 早已发出、相机已拍照），新协调器受理
        /// → 再发一次 T2 → 相机被同一请求触发两次。改为 max(1200, 各相机 ResponseTimeoutMs 最大值 + 1000)，
        /// 确保磨合期 &gt; 旧 Task 最长可能耗时，旧 Task 超时收尾后新协调器才受理。配合 DoCameraShot
        /// 入口兜底 NG（见 DoCameraShot 注释），旧 Task 失败时入口已写 NG、PLC 已复位请求，新协调器
        /// 磨合期满读到"请求已复位"不重复触发。代价：切型号/热更后晚几秒受理请求（停机操作可接受）。</summary>
        private readonly int _startDrainMs;
        /// <summary>磨合期结束标记（V2.14.36）：磨合期内 PollNewRequest 直接返回、
        /// 只记一次日志（防 100ms 一次把日志刷爆），过点后置 true 永久放行。</summary>
        private volatile bool _drained;
        /// <summary>
        /// 轮询回调重入互斥（V2.14.35，防"同一 PLC 请求被重复触发相机"）：
        /// 1=上一个回调仍在执行。System.Threading.Timer 不会等回调结束再起下一次——
        /// 一旦某次回调执行超过轮询周期 PollMs(100ms)（PLC 从站断线重建 EnsureConnected
        /// 建站耗时、系统负载高、日志写盘卡顿等），Timer 会【并发重入】下一个回调。
        /// 重入的回调若同时看到"空闲(_activeCh==ChNone) + 同一个 PLC 请求≠0"，会重复
        /// 调 BeginCameraChannel → 开多个 Task 对同一请求连发 T2 → 相机同点位重复拍照、
        /// 重复取图/归档/删源（并发删彼此刚归档的图，窗口错乱）。本标志用 Interlocked
        /// 原子"入场令牌"把回调串行化：一次只放一个进轮询体，重入的直接返回跳过。
        /// 【为何选"跳过"而非"阻塞等锁"】PLC 请求在三拍握手期间是保持的（点位不清零），
        /// 跳过的这一拍下次还能读到同一请求，绝不丢请求——用"丢一拍"换"绝不复用重入
        /// 双触发"，比 lock 排队（占着线程池线程陪着卡住的回调）更稳。仅在回调内读写。
        /// </summary>
        private int _polling;
        private int _seqNo;               // 全局检测序号（V3.0.12 起跨相机并发 Task 共用，用 Interlocked 自增）

        // ── V2.7 三通道状态机 ──
        // 所有通道状态字段只在"轮询线程"修改；相机拍照 Task 只改【自己那一拍的 ShotState】
        // （V3.0.12 从协调器级字段拆出，见下），轮询线程读它，因此 _chStep/_activeCh 无需加锁。
        private const int ChNone = -1;    // 无活动通道（空闲，等新请求）
        private const int ChScan = 0;     // 通道① 扫码（40001/40004）
        // ★ 相机通道（V2.13.4 起 _activeCh 直接存【相机ID CameraId】，上=2/下=1；见类头注释）。
        //   曾存"相机下标+1"（V2.12.6），点位反查再按 camIdx-1 换算——列表顺序绑定通道；
        //   V2.13.4 彻底改为相机ID：PLC 地址由相机配置显式给出，列表顺序自由。
        private volatile int _activeCh = ChNone; // 当前活动通道（ChScan=扫码、>0=相机ID）
        private volatile int _chStep;     // 通道内步骤：见各通道推进逻辑

        /// <summary>
        /// 单拍相机握手的私有状态（V3.0.12）：把原来协调器级的 _chanResult/_taskDone/_pendStation/
        /// _chanResultWriteUtc 收进这一拍自己的对象。拍照 Task 只改自己捕获的那一份、通道推进只读
        /// _shot 指向的当前那一份——这样通道可以在 PLC 复位请求后【立即释放】去受理下一拍，
        /// 而上一拍还在后台取图/归档的 Task 只收尾它自己的 ShotState，不会污染下一拍。
        /// </summary>
        private sealed class ShotState
        {
            public int CamIdx;
            public int StationNo;
            public int WindowIndex;
            public volatile int ChanResult = -1;  // -1=未出，1=OK，2=NG，3=跳过（Task 写/轮询线程读）
            public volatile bool TaskDone;        // 本拍拍照+取图+归档+显示全部收尾（仅日志/诊断用）
            public long ResultWriteTicks;         // 最近一次写结果（判定即写/step1 兜底）的 UTC Ticks（Interlocked）
        }

        // 当前相机通道正在握手的那一拍（轮询线程读写；通道释放后置 null，旧 Task 仍持有自己的对象）。
        private volatile ShotState _shot;
        // V3.0.12：每台相机"照片管线（取图/归档/显示）是否仍在后台收尾"（0=空闲 1=忙，按相机列表下标）：
        //   背景：判定即写后 PLC 会立刻读走结果、复位请求并发下一拍；旧实现通道释放要等 _taskDone
        //   （FTP 取图 3~5s），把【下一台相机】的请求也一起挡在门外——上相机点位18 拍完等图期间
        //   PLC 发来的下相机点位1 请求会长时间不被受理（主机侧潜在挡门窗口；2026-12-24 现场日志
        //   显示该次主机空闲等待、PLC 晚发 40003=1，此处仍保留解耦以防主机侧再次挡门）。
        //   现在通道按握手（复位回执）立即释放，跨相机并行；只有【同一台相机】的下一请求要等它上一拍
        //   取图收尾（同相机并发取图/删源会混图），由 PollNewRequest 按本数组挂起等待。
        //   用 int + Interlocked（volatile 不支持数组元素）。
        private int[] _imageBusy = new int[0];
        // 挂起请求记账（仅轮询线程读写）：某相机请求已到达但因该相机上一拍取图未收尾而暂时不能受理。
        // 记录首次见到的点位与时刻：清退后受理时按等待时长留痕；若等待期间被 PLC 清零（撤回/脉冲请求），
        // 打 Warn 留证据——现场"点位没触发"时据此区分"PLC 没发请求"与"发了又撤回"。
        private int[] _blockedReqStation = new int[0];
        private DateTime[] _blockedReqSinceUtc = new DateTime[0];
        // V2.14.41："PLC 已复位请求"的边沿确认标志（仅轮询线程读写）。
        // 背景：三拍握手中的"复位请求=0"是一个【即逝中间态】——PLC 读到结果≠0 后把请求写 0、
        // 随即立刻写下一拍的新请求（≠0）。PLC 扫描周期（轮询时间）越短，"请求=0"保持窗口越窄，
        // 而上位机按 PollMs(100ms) 轮询、旧版通道释放又多卡在 _taskDone（FTP 取图 3~5s），
        // 旧逻辑"当前读到请求==0"这种瞬态判定必被错过（读到的已是 PLC 写入的下一个请求≠0）→
        // 通道永不复位、后续请求一律不受理 → PLC 拿不到 OK/NG（现场：PLC 轮询改小就丢结果、
        // 改回大值正常）。修复：一旦观察到请求==0 就【永久记下】此标志（PLC 写 0 本身就是"已读走
        // 本拍结果"的回执），并配"点位推进兜底"（请求变成另一个点位=PLC 必已复位过）。
        // 扫码/相机两通道各一个（见 StepScanChannel/StepCameraChannel 步骤1/2）。
        private bool _scanReqResetSeen;    // 扫码通道（40001）复位确认
        private bool _reqResetSeen;        // 相机通道（40002/40003…）复位确认
        // V2.14.42：本拍相机结果寄存器"已提前清零"标志（仅轮询线程读写）。
        // 背景：V2.13.7 判定即写把 1/2 落进结果寄存器后，通道要等 _taskDone（FTP 取图+归档 3~5s）
        // 才 WriteCameraResult(0)，中间存在 3~5s 的"残留窗口"——PLC 快轮询时下一拍请求来得早，
        // 会读到上一拍残留值把它当本拍结果消费，本拍真实的 NG 写入后 PLC 已推进、再也读不到
        // （现场："OK 正常、NG 收不到"、log 有写但 PLC 读不到）。修复：观察到"PLC 已读走本拍结果"
        // （_reqResetSeen，复位回执）就【立即】清 0，把残留窗口缩到 ~100ms。
        // V3.0.12：清 0 与通道释放都以握手为准（不再等 _taskDone）；同相机取图串行改由 _imageBusy 把关。
        private bool _resultCleared;       // 相机通道：本拍结果已提前清零
        // V2.14.44 保护版新增："点位推进推断已观察到"标志（仅轮询线程读写）。
        // 背景：V2.14.41 的复位确认有两条置真来源——① 真看到请求==0（PLC 写 0 本身就是"已读走本拍
        // 结果"的硬回执）；② 请求推进到别的点位（still>0 且 != 本拍点位，推断 PLC 已读走并进入
        // 下一拍）。V2.14.42 让"②推断"也触发【立即清 0】——本意是防结果寄存器残留窗口，但推断≠证据：
        // 若现场 PLC 的"推进请求"与"读走结果"不同拍（先推进、后读），上位机会抢在 PLC 读之前把本拍
        // 1/2 清成 0 → PLC 读不到值（DevTest 读 0）。本版把"清 0"与"推断"解耦：立即清 0 只认①真回执，
        // ②推断只用作通道释放兜底（防"PLC 从不产生 0 中间态"导致通道卡死），残留值由下一拍
        // BeginCameraChannel 受理时统一清 0。
        // 【改回旧行为】现场日志若证明"低位推进推断"只是白清、不影响读走，可把 StepCameraChannel 步骤2
        // 的立即清 0 条件改回 _reqResetSeen || _reqAdvancedSeen（恢复 V2.14.42 原功能），并删掉本注释。
        private bool _reqAdvancedSeen;     // 相机通道：已观察到"请求推进到其它点位"（推断）

        // 相机通道 step2 上一次读到的请求值（仅值变化时打印一条，防 100ms 轮询把日志刷爆）。
        private volatile int _lastStepReqVal = -1;
        // 扫码通道最近一次写扫码结果（1/2）的时刻，复位日志里附"距写结果时长"用。
        private DateTime _scanResultWriteUtc;

        // ── 扫码通道 ──
        private readonly List<IScanner> _scanners = new List<IScanner>();
        // V3.0.11：保护"收码/消费/清残留"三方对 SN 状态字段的交接（短临界区，绝不在锁内做 IO/写日志）。
        //   OnScannerCode（扫码枪读线程）/ SetManualSerial（UI 线程）写 SN 状态；
        //   StepScanChannel 消费 / BeginScanChannel 清残留（轮询线程）读并清。
        // 旧实现无锁：Step 取完快照到把 _serialReceived 清 false 之间若又到一条码（门控仍开），
        // 新码会被置 true 随后又被清掉（丢码且 Latest 与已上报 SN 不一致）。
        private readonly object _serialLock = new object();
        // V3.0.11：步骤0"正在等码"的独立门控开关（Begin 清完残留发 LON 前才开；Step 取到码即关）。
        private volatile bool _scanAccepting;
        private volatile bool _serialReceived;  // 是否已收到本件有效 SN（扫码枪事件/手动输入置位）。
        //   V2.14.9 语义调整："已收到但尚未消费本轮"的码。扫码枪持续读码时码可能先于
        //   PLC 扫码请求到达，务必保留到本轮消费（BeginScanChannel 不再无条件清零）；
        //   消费后（StepScanChannel 写扫码 OK）即清，防残留污染下一轮。
        //   V2.14.9 加"码时间窗"：收到码时记录到达时刻 _serialArrivedUtc，BeginScanChannel 判断
        //   该码是否在"请求到达前 ScanCodeKeepMs 内"扫到——是→本件提前扫到，保留直接消费；
        //   否→上一件残留（重复扫/产品未离开/旧手动输入），丢弃重新等新码，杜绝串号/误 OK。
        //   【V3.0.10 清码时机修正】以上"请求前 2s 内保留"只对人工输入（SetManualSerial）生效；
        //   扫码枪来源的码只在"本件正在等码"（IsWaitingForSerial）期间才被 OnScannerCode 接收，
        //   BeginScanChannel 对扫码枪残留一律作废（现场读码器 TCP 重连自动 LON 会吐旧码，曾被当本件 SN 上报）。
        private volatile bool _serialFromScanner;        // V3.0.10（V3.0.11 改 volatile）：_serialReceived 的来源（true=扫码枪事件，false=人工输入）。
                                                //   只用来区分"是否在本件请求前收到的旧码"：扫码枪来源进
                                                //   BeginScanChannel 必清，人工来源走 2s 码时间窗保留。
                                                //   扫码枪读线程写、轮询线程读，值与 _serialReceived 同步更新。
        private DateTime _serialArrivedUtc;     // 最近一次收到码/手动输入的时刻（码时间窗判断用；
                                                //   扫码枪工作线程写、轮询线程读，毫秒级偏差可接受）
        // V2.14.30：扫码枪"读码失败"标志（协调器感知 ScanFailed 事件）。
        // 基恩士扫码枪读码失败会把错误文本（如 ERROR）当条码推上来，收码层已按 IgnoreScanTexts
        // 过滤（不当 SN），这里再记一个"本件扫码失败"信号，让 StepScanChannel 在等 SN 阶段
        // 见到它就**立即把结果写 2 通知 PLC（PLC 死等人工补录，V2.14.33）**——否则过滤后协调器
        // 只干等 ScanWaitMs 超时才报，PLC 那一拍会干等 30s（现场节拍拖死）。真码（_serialReceived）
        // 优先于失败信号。
        private volatile bool _serialErrorSeen;
        // V3.0.11：读码失败改为"轮询线程按间隔推进重试"（旧实现把 ScanRetryIntervalMs 定义为常量
        // 却从未使用，读码器连推几条 ERROR 会在几十毫秒内把 3 次重试耗尽）：
        //   OnScannerFail（读码线程）只登记 _scanFailPending + 最近失败文本；
        //   StepScanChannel（轮询线程）每隔 ScanRetryIntervalMs 发一次 LON 重试，最多 ScanRetryMaxCount 次，
        //   再到期才置 _serialErrorSeen 写 2。真码（_serialReceived）始终优先，读到真码即清 pending。
        private volatile bool _scanFailPending; // 有未决的读码失败等待（重试/耗尽）
        private volatile string _lastScanFailText = ""; // 最近一条读码失败文本（日志/弹窗展示用）
        // V3.0.11：每台扫码枪上一次的连接状态（轮询线程在等码期间检测"断开→已连接"边沿补发 LON；
        // 配合 ScannerTcpService 取消"连上就自动 LON"，空闲重连不再触发读码器吐旧码）。
        private bool[] _scannerOpenPrev = new bool[0];
        // V2.15.24：扫码失败重试状态——首次 ERROR 不再立即写 2，自动重发 LON 重试，
        // 重试耗尽（_scanRetryCount >= ScanRetryMaxCount）才置 _serialErrorSeen = true。
        private int _scanRetryCount;            // 本轮已重试次数（BeginScanChannel 重置）
        private DateTime _lastScanRetryUtc;     // 上次重发 LON 的时刻（间隔控制，V3.0.11 起真正参与判断）
        private bool _scanHooked;               // 是否已订阅扫码枪事件（防重复订阅）
        private DateTime _scanArriveUtc;        // 扫码请求受理时刻（判断 SN 等待超时）
        private long _scanAcceptedUtcTicks;     // V3.0.10：最近一次受理 40001=1 的 UTC Ticks（Interlocked 读写，供 UI 展示"空闲期收码距上次受理多久"）
        // 本件扫码结果已写入 PLC 40004 的值（0=未写/已清零，1=OK，2=NG）。两种用途：
        //   ① 「人工补录覆盖」判断（V2.14.33）：扫码失败/超时写了 2 后，PLC 死等补录
        //      （不复位请求、不判 NG），操作员补录完成（_serialReceived 置位）时把 2 覆盖为 1，
        //      PLC 读到 1 才继续 OK 流程；
        //   ② 记录"40004 上当前挂着哪个值"（V3.0.9 起通道释放时保留结果；V3.0.16 起整件检测
        //      完成时清零——下一轮扫码请求到来前 40004 必为 0）。
        // 【V3.0.16 语义（改前必读）】40004 的归零点只有三处，**绝不在扫码通道释放时清 0**：
        //   ① 整件检测完成（一轮做完：所有应检点位全部有结果）→ 拍照 Task 通过 LogPieceProgress
        //      的返回值登记，轮询线程下一拍在 FlushScanResultClearAfterPiece 里把 40004 清 0、
        //      本字段归 0。现场要求：不在一轮做完后清零的话，上一件留下的 1 会一直挂在 40004 上，
        //      下一轮 PLC 写 40001=1 的瞬间（上位机 100ms 轮询还没轮到清 0）就读到旧 1，误判
        //      "扫码已完成"并提前复位 40001 → 扫码触发与下相机点位触发时序错位（现场漏触发）。
        //   ② 操作员手动【结算本件】成功（整件未凑满就结束一轮：现场测试只拍几个点位 / PLC 漏发
        //      某点位 / 提前收工）→ UI 调 RequestScanResultClearAfterManualSettle 登记，走同一条
        //      FlushScanResultClearAfterPiece 清 0（审计原因与日志写"手动结算清零"）。
        //   ③ 新件受理 BeginScanChannel（收到 40001=1）→ 无条件清 0（兜底：上一件未完成整件/未手动
        //      结算就换了新件 / 协调器重建（切型号/热更）后从站里还挂着上一代写的 1/2）。
        //   为什么释放时不清（V3.0.9 历史教训）：现场 PLC 是"先复位 40001、后读 40004"，旧逻辑在
        //   StepScanChannel 看到 40001=0 的同一刻就 WriteScanResult(0)，上位机 100ms 内就把 1/2
        //   抢成 0，PLC 永远读到 0（症状："卡在扫码没拿到结果"）；整件检测完成/手动结算时所有已拍
        //   点位早已消费了本件扫码结果，此时清 0 无任何风险。
        //   仅轮询线程读写，无需加锁。
        private volatile int _scanResultWritten;
        // ── V3.0.16 整件检测完成 → 清 0 扫码结果 40004（跨线程交接）──
        // 拍照 Task 线程在 finally 里调 LogPieceProgress；整件刚凑满（返回 true）时登记
        // 「本件已完成、请把 40004 清 0」，由轮询线程下一拍 FlushScanResultClearAfterPiece 统一写入
        // ——40004 的所有写入都收口在轮询线程（与 BeginScanChannel/StepScanChannel 同线程），
        // 不引入 Task 线程与轮询线程抢写 40004 的竞态。
        // 为什么还要记件号：登记后到轮询线程处理前，PLC 可能已经发来下一件 40001=1（BeginScanChannel
        // 会 _pieceSeq++ 并清 0/可能已写入新结果）；件号对不上就只丢弃标志，绝不覆盖新件的扫码结果。
        private volatile bool _scanResultClearPending;
        private int _scanResultClearPieceSeq;
        // V3.0.16：清 0 归因——"整件检测完成"（自动，所有应检点位有结果）或"手动结算"（操作员点【结算本件】，
        // 由 UI 调用 RequestScanResultClearAfterManualSettle 登记）。决定审计原因与件轨迹日志文案。
        // 【V3.0.18 起】写方（拍照 Task / UI 线程）与读方（轮询线程）都必须整组在 _scanResultClearLock
        // 内完成"件号/归因/pending 三字段"的写入/读取（见下方锁字段注释）；旧写法"先设件号与归因、
        // 再置 volatile pending=true"依赖发布顺序，仍有半新半旧竞态，不得改回。
        private volatile string _scanResultClearCause;
        private const string ScanClearCausePieceDone = "整件检测完成";
        private const string ScanClearCauseManualSettle = "手动结算";
        // V3.0.18：清零登记（_scanResultClearPieceSeq + _scanResultClearCause + _scanResultClearPending）
        // 三字段的原子交接锁。为什么需要：三个字段是"一组"快照，旧写法靠"先写件号/归因、再置 volatile
        // pending=true"的发布顺序，但读方存在极窄竞态——轮询线程刚读到 pending=true、尚未取齐 seq/cause，
        // 拍照 Task 或 UI 线程恰好又登记了一组（例如下一拍/手动结算），就会读到"半新半旧"的组合
        // （新件号 + 旧归因等），导致审计原因/件轨迹日志写错甚至误判归因。现在生产方（DoCameraShot finally /
        // RequestScanResultClearAfterManualSettle）与消费方（FlushScanResultClearAfterPiece 取快照并清 pending、
        // BeginScanChannel 作废旧登记）全部在这把锁内完成"整组写入 / 整组读取"，不再依赖发布顺序。
        // 锁只保护这三个字段的交接（纯内存、微秒级），真正的 PLC 写入仍只在轮询线程且锁外执行。
        private readonly object _scanResultClearLock = new object();

        // ── 件轨迹日志（V3.0.7，纯日志，不参与任何业务判定/握手）──
        // 【为什么加这一族】现场"油箱 21 个点位全 OK、软件显示 OK，但产品不自动放行"，
        //   排查时必须能一眼回答三个问题：① 本件是第几件、SN 是什么；② 上位机这边收到几拍、
        //   每拍结果如何、整件什么时候算完；③ 算完之后上位机还在做什么（真实答案是"什么都没做，
        //   一直在等 PLC 发请求"）。旧日志这些信息散落在多行、还依赖 S7 中转是否启用，无法直接引用。
        // 【实现红线】只新增 LogHelper 输出与两个记账字段，**不改任何写 PLC 结果/清结果/通道释放
        //   的时序**；记账失败一律 try/catch 吞掉，绝不影响生产节拍（与本地报表同口径）。
        // 【怎么用】现场日志里 grep `【件轨迹】` 即可拿到完整件级时间线：
        //   新件开始 → 各拍进度 X/21 → 整件检测完成（含整件判定与耗时）→ 之后的空闲等待。
        private int _pieceSeq;                  // 本次运行期的件序号（1 起自增，仅日志用）
        private DateTime _pieceStartedUtc;      // 本件开始时刻（整件耗时统计）
        // 本件已完成点位记账：key=相机ID/点位号（跨相机不重号，见 StationKey），value=结果码(1/2/3)。
        //   同一拍被 PLC 重发时按 key 覆盖，不会重复计数；点位禁用跳过(3)也记，保证分母对得上。
        //   轮询线程（BeginScanChannel 清空）与拍照 Task（finally 写入）都会碰它，故用专用锁。
        private readonly Dictionary<string, int> _pieceStationResults = new Dictionary<string, int>();
        // 本件"应检点位清单"（key 同 _pieceStationResults）。为什么要有它：
        //   汇总判据必须是"应检集合全部到齐"，**不能数个数**——S7 中转 V2.18.5 已因此改过一次
        //   （重发 2 次 + 漏发 1 次，个数照样凑满，整件被当成完整发出）。这里的值只用于打日志，
        //   但判据同样按集合算：若 PLC 请求了一个禁用/未配点位（跳过写 3），它不在清单里，
        //   就不能让它把进度顶满、提前打出"整件检测完成"。
        private readonly HashSet<string> _pieceExpectedKeys = new HashSet<string>();
        private readonly object _pieceLogLock = new object();
        // 【V3.0.7 空闲心跳】现场"检测完不放行"时，日志会在整件汇总之后完全静默——无法区分
        //   "上位机在正常等 PLC 发下一拍"与"上位机轮询线程已死/卡住"。故空闲期每 60s 打一条
        //   "仍空闲"日志（含已连续空闲秒数）。只在轮询线程读写，无需加锁：
        //   _idleSinceUtc 在收到任何请求（BeginScanChannel/BeginCameraChannel）时清为 default，
        //   空闲时第一次进入即记起点，之后每满 60s 打一条。
        private DateTime _idleSinceUtc;
        // 上一次打空闲心跳的时刻（V3.1.2 起也用于算"本段实际间隔"：心跳速率的分母）。
        // 它只在本方法内被圈定（起点 / 每次满 60s 打日志时），别拿它当"空闲起点"用（那是 _idleSinceUtc）。
        private DateTime _lastIdleLogUtc;
        private const int IdleLogIntervalSec = 60;   // 空闲心跳间隔（秒）；改小会刷屏，改大则失去"活着"证据密度
        private bool _pieceSummaryLogged;       // 整件汇总已打（防每拍结束重复打，BeginScanChannel 复位）
        // V3.0.18：本件是否出现过"非 OK"（任意一次 LogPieceProgress 的 code != 1，含失败点位的 NG(2)）。
        //   旧口径 = 汇总时遍历"应检集合"取值判非 OK；新口径 = 记账时遇到非 OK 即置位（判据相同，
        //   只是不再依赖字典最终值，避免被后到的 OK 覆盖）。正常情况下 LogPieceProgress 只对映射内
        //   点位调用，两者等价；型号中途切换导致的清单外点位会保守地记为 NG（仅影响这条日志）。
        //   受 _pieceLogLock 保护，BeginScanChannel 在锁内复位。
        // 【为什么不能汇总时再遍历 _pieceStationResults 重算】字典按 key 覆盖：同一拍若先记了 NG(2)、
        //   又被重发/补记成 OK(1)，结束时字典里只剩最后一次的值，旧循环会把曾经出现过的 NG 抹掉
        //   （整件判定误报 OK(1)），与"任一 NG 即 NG、NG 优先不可回退"的整件判定口径矛盾。
        //   本标志一旦置 true 不再回退，汇总直接取它，保证日志与实际判定一致。只用于日志，不改业务。
        private bool _pieceAnyNg;

        // ── V3.0.8 件轨迹补盲区 A/B/C（纯日志，不参与任何业务判定/握手）──
        // 【盲区A：PLC 数据区读失败静默】旧 PollNewRequest 里 `if (ok && stationNo > 0)` 不成立就跳过，
        //   而 ok==false（PlcService 的 DataStore 为 null = PLC 从站未建站/正在重建/刚断线）时一行
        //   日志都没有：现场看日志像"PLC 没发请求"，与"上位机读不到"无法区分。下面三个字段只用于
        //   "进入失败态 / 恢复 / 失败态每 60s 补一条"的边沿日志（轮询 100ms，不能每拍都打）。
        private DateTime _plcReadFailSinceUtc;   // default=当前读取正常；非 default=首次读到失败的 UTC 时刻
        private DateTime _lastPlcReadFailLogUtc; // 失败态下"仍在失败"的重打节流
        private string _plcReadFailWhat;          // 首次失败的是哪个通道（扫码/相机名+地址）
        // 【盲区B：空闲心跳不含轮询证据】只打"未收到任何请求"分不清"轮询活着但真没请求"与
        //   "轮询走的是降频慢速档（PLC 断线时 SlowPollMs=1000ms）/被拖慢"。本段空闲期内
        //   PollNewRequest 实际执行到"无请求"分支的次数（= 轮询拍数），随心跳一起打出后清零：
        //   60s 正常约 600 拍（PollMs=100ms，≈10 次/秒），明显偏少说明线程被卡过或走了慢速档。
        //   【V3.1.2 口径】它是"每一段"的拍数（打日志即清零），算速率时只能除以"本段间隔"
        //   （_lastIdleLogUtc 到本次，约 60s），不能除以空闲累计秒数（那会越除越小到 0.0）。
        private long _idlePollCount;

        // ── FTP 取图信号加速（V2.13.6 恢复事件驱动）──
        // ImageStore 为每台相机 FTP 目录挂 FileSystemWatcher（MainForm.BuildServices 里 AddMonitor 启动），
        // 新图到达触发 FtpFileArrived → 本类置位该相机的信号 → WaitForFtpImage 立即醒来重扫目录
        // （消除了纯轮询最长 200ms 的被动延迟）；事件漏报/失效时 200ms 超时轮询照常兜底，两者互补。
        // 每拍（WaitForFtpImage）开始前 Reset 一次，保证"本次触发后的新图事件"才唤醒本拍。
        private ManualResetEventSlim[] _ftpArrive = new ManualResetEventSlim[0];
        private string[] _ftpArrivedPath = new string[0];  // V2.14.37②：本相机 watcher 事件报告的"实际文件路径"
        //   （按相机列表下标对齐 _ftpArrive）。外源高频推图堆叠时，"取目录修改时间最新"会被
        //   别的枪/旧图顶掉，故取图优先用"事件真正到达的那个文件"，事件路径再靠 mtime 校验兜底。
        private bool _ftpHooked;                // 是否已订阅 FtpFileArrived（防重复订阅）

        /// <summary>扫码等待 SN 的超时（毫秒）：扫码请求到位后产品迟迟没被扫到（没贴码/扫码枪没读到），
        /// 超时写结果 2（扫码 NG）上报 PLC，避免流程卡死。</summary>
        private const int ScanWaitMs = 30000;

        /// <summary>扫码码时间窗（毫秒，V2.14.9；V3.0.10 起仅用于人工输入）：PLC 扫码请求到达前，该窗口内
        /// 人工输入（SetManualSerial）的码视为"本件提前录入"予以保留；窗口之外更早的码丢弃防止串号。
        /// 【V3.0.10 为什么不再对扫码枪码生效】现场读码器 TCP 重连会自动发 LON 读回上一件的旧码
        /// （日志多次实锤），若还按 2s 窗保留，请求前一瞬吐出的旧码会被当成本件 SN 上界面/报 MES；
        /// 扫码枪码改为只在 IsWaitingForSerial 期间由 OnScannerCode 接收（请求后触发 LON 新读到的码才认）。
        /// 取值权衡：过小会把"先手输、后请求"的本件码当残留丢掉；过大又防不住手输残留。</summary>
        private const int ScanCodeKeepMs = 2000;

        /// <summary>扫码失败最大重试次数（V2.15.24）：首次 ERROR 后自动重发 LON 重试，
        /// 间隔 ScanRetryIntervalMs，直到收到真码或重试耗尽才写 2。3 次重试 × 1.5s = 4.5s 自愈窗口，
        /// 远小于 ScanWaitMs(30s)，不拖节拍。现场扫码枪瞬时读码失败（产品未停稳/角度偏）可自愈。</summary>
        private const int ScanRetryMaxCount = 3;

        /// <summary>扫码失败重试间隔（毫秒，V2.15.24）：两次 LON 重发之间的最小间隔。
        /// 过短会让扫码枪来不及完成一轮读码周期（基恩士 SR 读码周期约 0.5~1s），过长则自愈窗口窄。</summary>
        private const int ScanRetryIntervalMs = 1500;

        /// <summary>到位轮询周期（毫秒）：连上 PLC 时用。
        /// 【V2.14.19 节拍优化】200→100：PLC 从站请求写进 DataStore 后，上位机最多要等一个轮询周期
        /// 才读到。这是"机器人到位→触发拍照"链路的固定量化延迟（平均半个周期），缩到 100ms 平均省
        /// 50ms/拍、最多省 100ms/拍，且轮询体是本地内存读（NModbus 从站，非网络往返），负载无压力。
        /// 如现场仍需更紧节拍可再调小，但不建议 <50（量化延迟收益递减、占用 CPU 增加）。</summary>
        private const int PollMs = 100;

        /// <summary>连接失败后的重试用期（毫秒）：放慢节奏，避免高频无效尝试刷爆日志</summary>
        private const int SlowPollMs = 1000;

        /// <summary>检测完成事件：携带一次结果（含图片路径、OK/NG、序号、点位号）。每张图各抛一次。</summary>
        public event Action<WindowData, int> InspectionFinished;

        /// <summary>
        /// 新一轮开始事件（V2.14.11）：收到 PLC 扫码请求（40001=1）时触发，表示"本轮生产已启动、
        /// 第一个动作就是扫码"。UI 借此清空上一轮残留的窗口图片，准备显示新一轮结果。
        /// 在轮询后台线程触发；订阅方（MainForm）需自行 Invoke 回 UI 线程再操作控件。
        /// </summary>
        public event Action RoundStarted;

        /// <summary>检测流程异常提醒（参数为提示文本）</summary>
        public event Action<string> ErrorRaised;

        /// <summary>
        /// 图片"迟到补发"事件（V2.14.49 后台等图，不阻塞节拍）：预览图提前加载失败（jpeg 半截）时，
        /// 协调器先抛 InspectionFinished（UI 计数/徽标照常），归档完成后在后台线程读【完整归档副本】
        /// 解码，成功再补发本事件——只更新对应窗口图片与徽标，不重复计数（计数已在 InspectionFinished
        /// 处理）。参数：(windowIndex 窗口编号, thumb 内存缩略图, isOk 判定结果, seqNo 本拍检测序号)。
        /// thumb 所有权转交接收方（接收方负责 Dispose）。
        /// 【V3.0.5 加 seqNo】接收方用它做"新旧拍"守卫：同一窗口如果已经显示过更大序号的新图，
        /// 迟到的旧图必须丢弃，不能覆盖新拍画面（见 MainForm.ApplyResultImage 的说明）。
        /// </summary>
        public event Action<int, Image, bool, int> DisplayImageAvailable;

        /// <summary>流程状态文本（空闲/扫码/拍照中），UI 可显示</summary>
        public event Action<string> StateChanged;

        /// <summary>
        /// 读码失败重试耗尽、且扫码结果 2 已写进 40004 之后触发（V3.0.11，参数=最近一条读码失败文本）。
        /// 【为什么新增它】旧版 MainForm 直接订阅扫码枪 ScanFailed 弹 ScannerFailForm，且只看
        /// "是否在等码（IsWaitingForSerial）"——在等码重试阶段（结果还是 0）就弹窗并写"结果已写 2"，
        /// 与事实不符；空闲期还会被重连推的 ERROR 误弹。现在弹窗改由本事件驱动：只有协调器
        /// 真正写完结果 2 才触发（轮询线程触发，UI 需 BeginInvoke）。纯 UI 提醒，不参与业务判定。
        /// </summary>
        public event Action<string> ScanFailedManualEntry;

        /// <summary>一条产品被扫码进来的序列号透传（若扫码枪关闭则 UI 手动输入）</summary>
        public string LatestSerialNumber { get; set; } = "";

        /// <summary>
        /// 当前是否处于扫码通道（`_activeCh == ChScan`，V3.0.10）。注意：通道在"已出结果、等 PLC 复位"
        /// 步骤（`_chStep == 1`）里仍是 ChScan；若要判断"收到的码是不是本件有效码"，
        /// 请用 <see cref="IsWaitingForSerial"/>（UI 收码受理快照与协调器收码门控都用它）。
        /// `_activeCh` 由轮询线程写、volatile 保证可见。
        /// </summary>
        public bool IsScanChannelActive => _activeCh == ChScan;

        /// <summary>
        /// 当前是否正在等待本件有效 SN（V3.0.10，读码器码的受理门控）：
        ///   ① 步骤 0：已收到 PLC 扫码请求（40001=1）、正在等 SN；
        ///   ② 步骤 1 且已写结果 2：扫码失败/超时等人工补录期间，读码器若恢复吐出真码仍可拿来覆盖 2→1。
        /// 其余时段（空闲、相机拍照中、步骤1 已写结果 1）读码器推来的码一律不是本件 SN——
        /// 现场读码器 TCP 重连会自动发 LON 读回旧码/缓存重发，绝不能串进本件（会污染界面与 MES）。
        /// 三个字段都是 volatile，跨线程读安全；只读观测，不改变任何握手动作。
        /// </summary>
        public bool IsWaitingForSerial =>
            _activeCh == ChScan && ((_chStep == 0 && _scanAccepting) || _scanResultWritten == 2);

        /// <summary>
        /// 当前是否处于"结果已写 2、等待人工补录/读码恢复覆盖成 1"阶段（V3.0.11，只读观测）。
        /// UI 弹窗/自动关闭判断用它（比 IsWaitingForSerial 严格：排除步骤0 等码重试阶段）。
        /// </summary>
        public bool IsWaitingForManualEntry =>
            _activeCh == ChScan && _chStep == 1 && _scanResultWritten == 2;

        /// <summary>
        /// 最近一次受理 PLC 扫码请求（40001=1）的 UTC 时刻（V3.0.10；从未受理返回 default）。
        /// 仅供 UI/排查日志说明"空闲期收到码时距上次受理多久"；用 Interlocked 存 Ticks，跨线程读不撕裂。
        /// </summary>
        public DateTime ScanChannelAcceptedUtc
        {
            get
            {
                long ticks = Interlocked.Read(ref _scanAcceptedUtcTicks);
                return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : default(DateTime);
            }
        }

        /// <summary>
        /// 手动输入/更新当前产品序列号（V1.12.17，UI 线程调用）。
        /// 与扫码枪收码等效：置 _serialReceived=true，处于"扫码等 SN"通道时下一拍即完成扫码。
        /// 【V2.14.9】同步记录到达时刻 _serialArrivedUtc，纳入码时间窗判定（否则手动输入的码
        /// 会被当成"旧残留"在 BeginScanChannel 丢弃）。
        /// 【V3.0.11】返回 bool + 参数校验 + 阶段限制：
        ///   - 文本必须通过 ScanConfig.IsPlausibleSerialText（可见 ASCII、无空白、≤64 字符），
        ///     空/非法文本拒绝并记 Warn（旧实现允许 null/空串把 Latest 清空、置 _serialReceived）；
        ///   - 只在"空闲（可提前输入，保留 2s 码时间窗）"或"本件等码/等补录"阶段允许；相机拍照中 /
        ///     已出结果等复位阶段拒绝，避免改写 LatestSerialNumber 让在途 DoCameraShot 的归档/显示串号；
        ///   - 与 OnScannerCode / StepScanChannel 的消费共用 _serialLock，避免交接瞬间丢码。
        /// </summary>
        public bool SetManualSerial(string code)
        {
            if (!ScanConfig.IsPlausibleSerialText(code))
            {
                LogHelper.Warn("手动输入的序列号无效（空白/非法字符/超长），已忽略");
                return false;
            }
            if (_activeCh != ChNone && !IsWaitingForSerial)
            {
                LogHelper.Warn("当前正处于检测/等待复位阶段，暂不接受人工修改序列号（避免在途图片串号）：" + code);
                return false;
            }
            lock (_serialLock)
            {
                LatestSerialNumber = code ?? "";
                _serialFromScanner = false;   // V3.0.10：人工来源（BeginScanChannel 只作废扫码枪残留，保留人工码的 2s 时间窗）
                _serialArrivedUtc = DateTime.UtcNow;
                _serialReceived = true;       // 必须最后写（volatile 释放语义）
            }
            LogHelper.Info("手动输入序列号：" + LatestSerialNumber);
            return true;
        }

        public ProductionCoordinator(PlcService plc,
                                     List<KeyenceIV4Camera> cameras,
                                     List<CameraConfig> cameraCfgs,
                                     ImageStore imageStore,
                                     List<bool> windowEnabled,
                                     string productModel,
                                     List<ModelWindowPointMap> windowPointMaps,
                                     int windowCount,
                                     S7RelayService s7 = null,
                                     ReportService report = null)
        {
            _plc = plc;
            _cameras = cameras ?? new List<KeyenceIV4Camera>();
            _cameraCfgs = cameraCfgs ?? new List<CameraConfig>();
            _imageStore = imageStore;
            _windowEnabled = windowEnabled;
            _productModel = productModel ?? "";
            // V2.18.0：S7-300 中转服务（SN/判定写 DB1 给 MES 读）。可空——未启用时传 null，
            // 协调器只是少了 S7 那条上报通路，汇川扫码/相机/握手流程完全不受影响。
            _s7 = s7;
            // V2.18.2：本地数据报表（按件+点位记 SQLite）。可空——报表未启用时协调器照常生产。
            _report = report;
            // V2.13：窗口↔点位独立映射（按型号分表）。解析当前型号的映射（缺表/长度不对回退
            // 默认铺排），PLC 请求点位据此反查唯一窗口（见 TryResolveActiveWindow）。
            // V2.14.18：映射表长度 = 布局窗口总数 windowCount（非自适=行列乘积、含空窗口），
            // 空窗口（null 条目）合法、不参与反查。
            _windowPointMap = Models.DisplayConfig.ResolveWindowPointMap(
                _cameraCfgs, _productModel, windowPointMaps, windowCount);

            // V2.13.6：为每台相机准备一个"FTP 新图到达"信号（数组至少 1 个防越界），
            // 订阅 ImageStore 的新图事件——相机推图到目录的瞬间即可唤醒等图流程，不必等下一个轮询周期。
            int n = Math.Max(1, _cameraCfgs.Count);
            _ftpArrive = new ManualResetEventSlim[n];
            _ftpArrivedPath = new string[n];   // V2.14.37②：形态与 _ftpArrive 对齐，记录"事件实际到达的文件"
            for (int i = 0; i < n; i++) _ftpArrive[i] = new ManualResetEventSlim(false);
            // V3.0.12：照片管线忙标志 / 挂起请求记账（按相机列表下标对齐，至少 1 个防越界）
            _imageBusy = new int[n];
            _blockedReqStation = new int[n];
            _blockedReqSinceUtc = new DateTime[n];
            if (!_ftpHooked && _imageStore != null)
            {
                _imageStore.FtpFileArrived += OnFtpFileArrived;
                _ftpHooked = true;
            }

            // 请求轮询：后台线程 200ms 一问 PLC。
            // ★ 必须用 System.Threading.Timer：此前用 Forms.Timer 在 UI 线程同步读 PLC，
            //   不可达 IP 时把界面整个卡住（点"系统设置"半天没反应就是这原因）。
            // V2.14.36：记录本实例创建时刻，供"启动磨合期"判定（见 _startUtc/_drained）。
            _startUtc = DateTime.UtcNow;
            // V2.14.40：动态磨合期 = max(1200, 各相机 ResponseTimeoutMs 最大值 + 1000)。
            // 取值依据：旧 Task 失败路径耗时 = ResponseTimeoutMs（T2 读判定超时），磨合期必须 > 它，
            // 确保旧 Task 超时收尾后新协调器才受理。无相机时退回原 1200ms 默认值。
            int maxResp = 1200;
            foreach (var c in _cameraCfgs)
            {
                if (c != null && c.ResponseTimeoutMs > maxResp)
                    maxResp = c.ResponseTimeoutMs;
            }
            _startDrainMs = maxResp + 1000;
            _positionTimer = new System.Threading.Timer(
                PositionTimer_Tick, null,
                System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        }

        /// <summary>
        /// ImageStore 的 FTP 新图事件回调（V2.13.6 恢复信号加速）。运行在 FileSystemWatcher 监听线程，
        /// 只做两件非阻塞的事：① 记住"事件实际到达的文件路径"（V2.14.37②，取图优先用它，见
        /// TryResolveArrivedPair——避免外源高频推图堆叠时"按目录修改时间取最新"取到别的枪/旧图）；
        /// ② 置位对应相机信号。真正的取图/归档仍在等图的 Task 线程里做。
        /// <paramref name="cameraIndex"/> = 相机列表下标（AddMonitor 注册时相机的下标），与 _ftpArrive 对齐。
        /// </summary>
        private void OnFtpFileArrived(int cameraIndex, string path)
        {
            if (cameraIndex >= 0 && cameraIndex < _ftpArrive.Length)
            {
                // 事件路径可能是 jpeg 或 iv4p（每枪两文件分别到达），都记下来；
                // WaitForFtpImage 会用它找"同一文件名"的另一格式配对（见 TryResolveArrivedPair）。
                if (cameraIndex < _ftpArrivedPath.Length)
                    _ftpArrivedPath[cameraIndex] = path;
                _ftpArrive[cameraIndex].Set();
            }
        }

        /// <summary>开始运行：订阅扫码枪事件 + 启动 PLC 请求轮询。</summary>
        public void Start()
        {
            _running = true;
            HookScannerEvents();
            SafeChange(_positionTimer, 0, PollMs); // 立即首轮，之后每 100ms（V2.14.19 由 200ms 缩短）
            SetState("等待 PLC 请求", "Waiting for PLC request");
        }

        /// <summary>
        /// 注入扫码枪列表（V1.12.16，MainForm 在 BuildServices 里创建完扫码枪后调用）。
        /// 只在 Start 前调用一次；热更时新协调器会注入新列表、旧协调器 Dispose 已退订旧事件。
        /// </summary>
        public void AttachScanners(IEnumerable<IScanner> scanners)
        {
            UnhookScannerEvents();
            _scanners.Clear();
            if (scanners != null)
                _scanners.AddRange(scanners);
            // V3.0.11：记录每台扫码枪当前连接状态（供等码期间检测"连接恢复边沿"补发 LON；
            // 初值取接入瞬间状态，避免把"早已连接"误判为刚恢复而多发一次 LON）。
            SnapshotScannerOpenState();
        }

        /// <summary>
        /// 把每台扫码枪当前 IsOpen 快照进 _scannerOpenPrev（V3.0.11，只由轮询线程/调用前主线程调用）。
        /// 用于"等码期间连接恢复边沿"检测：BeginScanChannel 已发过 LON 时也同步一次，防重复触发。
        /// </summary>
        private void SnapshotScannerOpenState()
        {
            if (_scannerOpenPrev.Length < _scanners.Count)
                Array.Resize(ref _scannerOpenPrev, _scanners.Count);
            for (int i = 0; i < _scanners.Count; i++)
            {
                bool open = false;
                try { open = _scanners[i] != null && _scanners[i].IsOpen; }
                catch { open = false; }
                _scannerOpenPrev[i] = open;
            }
        }

        /// <summary>
        /// 等码期间检测每台扫码枪"断开→已连接"边沿并补发一次触发指令（V3.0.11）。
        /// 背景：ScannerTcpService 已取消"连上就自动发 LON"（避免空闲重连吐旧码），但若 PLC
        /// 请求到达时枪正好断着、等码中途重连成功，不补发 LON 会白等 30s 超时。
        /// 只在 StepScanChannel 步骤0（正在等码）由轮询线程调用；空闲期不会走到这里，
        /// 所以空闲期重连不会触发读码器、不会吐旧码。
        /// </summary>
        private void EnsureScannerConnectedRetrigger()
        {
            if (_scanners.Count == 0) return;
            if (_scannerOpenPrev.Length < _scanners.Count)
                Array.Resize(ref _scannerOpenPrev, _scanners.Count);
            for (int i = 0; i < _scanners.Count; i++)
            {
                var sc = _scanners[i];
                if (sc == null) { _scannerOpenPrev[i] = false; continue; }
                bool open = false;
                try { open = sc.IsOpen; } catch { }
                bool wasOpen = _scannerOpenPrev[i];
                _scannerOpenPrev[i] = open;
                if (open && !wasOpen)
                {
                    LogHelper.Info("等码期间检测到扫码枪连接恢复，补发触发指令（LON）");
                    try { sc.SendTrigger(); }
                    catch (Exception ex) { LogHelper.Warn("扫码枪连接恢复补发触发异常：" + ex.Message); }
                }
            }
        }

        /// <summary>订阅每台扫码枪的 SerialNumberScanned：只记"SN 已到"标志（最新值由 UI 订阅方维护）。
        /// 【V2.14.30】同时订阅 ScanFailed（扫码枪读码失败信号）→ 置 _serialErrorSeen，扫码通道快速 NG。</summary>
        private void HookScannerEvents()
        {
            if (_scanHooked) return;
            _scanHooked = true;
            foreach (var sc in _scanners)
            {
                sc.SerialNumberScanned += OnScannerCode;
                sc.ScanFailed += OnScannerFail;
            }
        }

        /// <summary>退订扫码枪事件（Dispose 或换列表时调用），防热更/关闭时事件叠加或悬挂。</summary>
        private void UnhookScannerEvents()
        {
            if (!_scanHooked) return;
            _scanHooked = false;
            foreach (var sc in _scanners)
            {
                sc.SerialNumberScanned -= OnScannerCode;
                sc.ScanFailed -= OnScannerFail;
            }
        }

        /// <summary>扫码枪读码事件（工作线程）：置"本次 SN 已到"标志，扫码通道据此推进。
        /// 【V2.14.9】同步记录码到达时刻 _serialArrivedUtc——BeginScanChannel 靠它判断该码
        /// 是否在"请求前 ScanCodeKeepMs 窗口内"（本件提前扫到）还是"更早的残留"（丢弃防串号）。
        /// 【V3.0.10 门控与同步写码】只在"本件正在等码"（IsWaitingForSerial）时受理：
        ///   ① 空闲期/已出结果后读码器推来的码（TCP 重连自动 LON 读回旧码、缓存重发）一律忽略，
        ///      不再置 _serialReceived，更不改 LatestSerialNumber/界面（现场"界面显示旧码"根因之一）；
        ///   ② 受理时先同步写 LatestSerialNumber，最后再置 volatile 的 _serialReceived=true——
        ///      旧实现 LatestSerialNumber 要等 UI 线程异步 OnSerialScannedUi 才改，轮询线程可能抢先
        ///      读到旧值完成"扫码 OK"，把旧码上报给 S7/MES（竞态串号）。
        /// </summary>
        private void OnScannerCode(object sender, string code)
        {
            if (!IsWaitingForSerial) return;
            // V3.0.11：内容兜底校验（收码层 ScannerTcpService 已做同样校验并转 ScanFailed；
            // 这里防其它 IScanner 实现/直接调用绕过）。错误文本 ERROR::0%:0 由忽略名单在收码层拦截。
            if (!ScanConfig.IsPlausibleSerialText(code))
            {
                LogHelper.Warn("收到不像有效条码的扫码文本，已拒收：" + (code ?? ""));
                return;
            }
            lock (_serialLock)
            {
                // V3.0.11：锁内二次确认——等码期间可能已被 StepScanChannel 取走并关闭接收
                // （_scanAccepting=false）或已写出结果，不能把迟到的码再塞回状态里。
                if (!IsWaitingForSerial) return;
                LatestSerialNumber = code ?? "";
                _serialFromScanner = true;
                _serialArrivedUtc = DateTime.UtcNow;
                _serialReceived = true;   // 必须最后写（volatile 释放语义：轮询线程看到 true 时上面字段已可见）
            }
        }

        /// <summary>
        /// 扫码枪"读码失败"信号（V2.14.30，V2.15.24 增加重试，ScanFailed 事件，扫码枪工作线程触发）：
        /// 收码层已按 IgnoreScanTexts 把错误文本（ERROR 等）过滤掉不当 SN。
        /// 【V2.15.24 重试策略】首次失败不再立即置 _serialErrorSeen（不立即写 2），
        /// 而是自动重发 LON 触发指令重试（间隔 ScanRetryIntervalMs，最多 ScanRetryMaxCount 次），
        /// 瞬时读码失败（产品未停稳/角度偏/枪激光延迟）可自愈。重试耗尽才置 _serialErrorSeen = true，
        /// StepScanChannel 见到后写 2 → PLC 死等人工补录。
        /// 【真码优先】_serialReceived（真码）始终优先于失败信号——重试期间扫到真码，
        /// StepScanChannel 直接走 OK 分支，重试自然终止。
        /// 【不清标志】BeginScanChannel 新一轮开始才清；StepScanChannel 报 2 消费后也清，
        /// 防止残留失败信号误判下一轮。
        /// </summary>
        private void OnScannerFail(object sender, string text)
        {
            // V3.0.10：只在"本件正在等码"时处理读码失败（重发 LON 重试 / 置失败标志）。
            // 空闲期读码器无码/重连状态推来的 ERROR 不是本件扫码结果——直接忽略。
            if (!IsWaitingForSerial) return;
            // V3.0.11：已写结果 2 等补录、或已判定耗尽待写 2 时，后续错误文本不再重开重试
            // （防补录期间读码器持续 ERROR 反复开 pending / 刷日志；真码仍由 OnScannerCode 受理覆盖 2→1）。
            if (_scanResultWritten == 2 || _serialErrorSeen) return;
            // V3.0.11：读码线程只登记"有读码失败待处理"，不在这里直接发 LON / 累加次数：
            // 真正的"按 ScanRetryIntervalMs 间隔重试 3 次、耗尽置 _serialErrorSeen"交给轮询线程
            // StepScanChannel 推进（旧实现把间隔常量定义了却从未使用，读码器连推几条 ERROR 会瞬间
            // 耗尽重试并把弹窗提前到还没写 2 的时候）。
            _scanFailPending = true;
            _lastScanFailText = text ?? "";
        }

        /// <summary>暂停流程（界面手动暂停时调用，停在空闲）。</summary>
        public void Pause()
        {
            _running = false;
            SafeChange(_positionTimer, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            SetState("已暂停", "Paused");
        }

        /// <summary>恢复流程。</summary>
        public void Resume()
        {
            if (!_running)
            {
                _running = true;
                SafeChange(_positionTimer, 0, PollMs);
                SetState("等待 PLC 请求", "Waiting for PLC request");
            }
        }

        /// <summary>
        /// 请求轮询（后台线程）：空闲时轮询三个请求通道，非空闲时推进当前通道。
        /// PLC 从站未就绪时降频到 SlowPollMs 重试，就绪自动恢复 PollMs。
        /// </summary>
        private void PositionTimer_Tick(object state)
        {
            if (!_running || _disposed) return;

            // 重入互斥（V2.14.35，见 _polling 字段注释）：Interlocked.Exchange 原子的
            // "拿令牌"——只有拿到 0（上一位已用、本次换回 1）的线程才继续进轮询体；
            // 拿不到（已是 1，说明上一个回调还没跑完）本次直接返回，等下一下个周期。
            // 不在这保护：两个并发回调都会读到老旧的 _activeCh==ChNone 与同一个 PLC 请求，
            // 把一个请求触发拍两遍。令牌在 finally 里归还，回调异常/主动 return 都能释放。
            if (Interlocked.Exchange(ref _polling, 1) != 0)
                return;
            try
            {
                if (!_plc.EnsureConnected())
                {
                    SafeChange(_positionTimer, SlowPollMs, SlowPollMs);
                    return;
                }
                SafeChange(_positionTimer, PollMs, PollMs);

                try
                {
                    if (_activeCh == ChNone)
                        PollNewRequest();        // 空闲：看有没有新请求
                    else if (_activeCh == ChScan)
                        StepScanChannel();       // 扫码通道推进
                    else
                        StepCameraChannel();     // 上/下相机通道推进
                }
                catch (Exception ex)
                {
                    LogHelper.Error("PLC 请求轮询异常", ex);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _polling, 0); // 归还令牌，下一拍可正常进入
            }
        }

        /// <summary>空闲轮询：先看扫码请求，再按相机列表顺序轮询每台相机自己的通道请求（V2.12.6 每相机一路）。</summary>
        private void PollNewRequest()
        {
            // 【V2.14.36 启动磨合期：防"协调器重建瞬间同一 PLC 请求被二次触发相机"】
            // 切型号（SwitchModel）/配置热更（ApplyRuntimeConfig）都会 Dispose 旧协调器、瞬时
            // 新建协调器并 Start。旧协调器在途的相机拍照 Task 没有取消机制可直接拿走，Dispose
            // 只是把新任务挡在门外；此刻 PLC 请求寄存器往往还是旧值（上一代在处理、还没复位）。
            // 若新协调器启动后立即受理，会对同一个点位再开 Task 再发 T2 → 相机连续触发 + 两个
            // Task 并发取图/归档/删源混图。磨合期内 PollNewRequest 一律返回不认领请求，等旧 Task
            // 写完 PLC 结果（判定即写照常、见 DoCameraShot）、PLC 主站读走并复位请求后再受理；
            // 若磨合期后请求仍保持，说明前一代确实没处理完，此刻受理是安全且不丢请求的。
            // 【V2.14.40】磨合期改为动态值 _startDrainMs（> ResponseTimeoutMs），覆盖旧 Task 失败
            // 路径（T2 超时）的最长耗时；配合 DoCameraShot 入口兜底 NG，旧 Task 失败时入口已写 NG、
            // PLC 已复位请求，磨合期满读到"请求已复位"不重复触发。
            if (!_drained)
            {
                if ((DateTime.UtcNow - _startUtc).TotalMilliseconds < _startDrainMs)
                    return;                                            // 磨合期内：只放行已有通道推进，不认领新请求
                _drained = true;
                LogHelper.Info($"协调器启动磨合期({_startDrainMs}ms)结束，开始受理 PLC 请求");
            }

            // 【V3.0.16】整件检测完成后把扫码结果 40004 清 0：放在轮询线程最前面、认领任何新请求
            // 之前执行（与 40004 的其它写入同线程，且先清掉上一轮残留再让 PLC 的下一轮请求进来）。
            FlushScanResultClearAfterPiece();

            // 【V3.0.22 / P2-7】关键路径采样式完整性巡检：5 分钟节流一次，失败只记日志、
            // 不改任何受理条件、不阻断生产（门禁红线）。放在这里是因为轮询线程是"一直在跑"的
            // 后台线程，巡检不影响 UI 线程与相机节拍。
            ProtocolAudit.TickIntegrityProbe();

            bool ok;
            // 【V3.0.8 盲区A】本拍 PLC 数据区读取失败详情（null=全部读成功）。只说"读不到"，
            // 不改任何受理条件——原来怎么判请求、怎么受理，下面一行都没动。
            string readFail = null;
            // 通道① 扫码请求（40001）
            // 【V3.0.12】若某相机上一拍照片管线还在后台取图/归档，新件扫码请求也等它收尾再受理
            // （与旧版"通道未释放不认领新请求"一致）：防上一件的迟到图在 RoundStarted 清窗后才显示。
            bool pendingBlocked = false;   // 有请求已到达、但对应相机上一拍取图未收尾（挂起等待）
            ok = _plc.ReadScanRequest(out bool scanReq);
            if (!ok) readFail = "扫码请求(40001)";
            if (ok && scanReq)
            {
                if (AnyImageBusy())
                {
                    pendingBlocked = true;
                }
                else
                {
                    NotePlcReadHealth(true, null);   // 读得到 = 若之前在失败态，这里补"已恢复"
                    BeginScanChannel();
                    return;
                }
            }
            // 各相机通道（V2.12.6 每相机一路；V2.13.4 起地址全部显式配在相机表，未配置则恒无请求）。
            // 一次只认领第一张可受理的相机请求（通道互斥）；列表顺序仅决定轮询先后，不再决定通道地址。
            // 【V3.0.12】"可受理"多一条：该相机上一拍的照片管线（取图/归档/显示）必须已收尾——
            // 同相机并发取图/删源会混图；而【别的相机】上一拍还在取图【不挡】本相机（跨相机并行，
            // 消除上相机末点等图期间把下相机首点请求挡在门外的主机侧潜在窗口——2026-12-24 现场日志
            // 实证那次是主机空闲、PLC 晚发 40003=1）。
            // 扫码请求在挂起等待时（pendingBlocked 已置位）不再看相机请求，避免优先级倒挂。
            if (!pendingBlocked)
            {
                for (int i = 0; i < _cameraCfgs.Count; i++)
                {
                if (_cameraCfgs[i] == null) continue;   // 空安全：配置被手改成 null 元素时跳过
                ok = _plc.ReadCameraRequest(_cameraCfgs[i], out int stationNo);
                if (!ok)
                {
                    // 未配置请求地址的相机会返回 true+0（不算失败，见 PlcService.ReadCameraRequest），
                    // 能走到这里的一定是 DataStore 未就绪，值得留痕。
                    if (readFail == null)
                        readFail = $"相机[{CameraLabel(i)}] 拍照请求 D{_cameraCfgs[i].PlcRequestAddress}";
                    continue;
                }
                if (stationNo > 0)
                {
                    if (IsImageBusy(i))
                    {
                        // 同相机上一拍还在后台取图/归档：先挂起（继续看其它相机，跨相机不受限）。
                        if (_blockedReqStation[i] != stationNo)
                        {
                            _blockedReqStation[i] = stationNo;
                            _blockedReqSinceUtc[i] = DateTime.UtcNow;
                        }
                        pendingBlocked = true;
                        continue;
                    }
                    if (_blockedReqStation[i] == stationNo)
                    {
                        // 之前挂起的同一点位等到了取图收尾：等待明显时留一条痕（节拍观察用）
                        double waitedMs = (DateTime.UtcNow - _blockedReqSinceUtc[i]).TotalMilliseconds;
                        if (waitedMs >= 1000)
                            LogHelper.Info($"相机[{CameraLabel(i)}] 点位{stationNo} 请求等待上一拍取图收尾 {waitedMs:F0}ms 后受理"
                                + "（同相机照片管线串行防混图；跨相机不受此限）");
                        _blockedReqStation[i] = 0;
                    }
                    NotePlcReadHealth(true, null);
                    BeginCameraChannel(CameraIdFor(_cameraCfgs[i], i), stationNo);
                    return;
                }
                // 【V3.0.12 留证】挂起等待期间请求被清零（未触发）——说明 PLC 侧撤回了请求/超时清掉，
                // 或写了个脉冲式瞬时值；这是在日志里区分"PLC 没发请求"与"发了又撤回"的关键证据。
                if (_blockedReqStation[i] > 0)
                {
                    LogHelper.Warn($"相机[{CameraLabel(i)}] 点位{_blockedReqStation[i]} 的请求（D{_cameraCfgs[i].PlcRequestAddress}）"
                        + $"在等待上一拍取图收尾期间被清零（已等 {(DateTime.UtcNow - _blockedReqSinceUtc[i]).TotalMilliseconds:F0}ms，未触发）"
                        + "——疑似 PLC 侧撤回/超时清请求（协议要求请求保持到读到结果）；该点位本次未拍照");
                    _blockedReqStation[i] = 0;
                }
                }
            }
            // 全部读成功才代表"健康"；任一路读失败即进入/维持失败态（边沿日志，见方法注释）
            NotePlcReadHealth(readFail == null, readFail);

            if (pendingBlocked)
            {
                // 有请求在挂起等待上一拍取图收尾：不是空闲，不打空闲心跳/不重置空闲起点
                _idleSinceUtc = default(DateTime);
                return;
            }

            // 【V3.0.7 件轨迹·空闲心跳】走到这里 = 本次轮询没有任何 PLC 请求，上位机处于空闲等待。
            // 排查价值（现场"整件 OK 却不放行"）：整件汇总日志之后若只剩这些行，就能证明
            // ① 上位机进程/轮询线程仍然活着（每 60s 一条，时间连续）；
            // ② 上位机没有在偷偷干别的事，真的只是等 PLC；
            // ③ 已等多久（idleSec）——不用逐行数时间戳。
            // 纯日志：不改变任何握手/写结果时序，也不参与超时判定（超过 60s 只是"继续等"）。
            var nowUtc = DateTime.UtcNow;
            if (_idleSinceUtc == default(DateTime))
            {
                _idleSinceUtc = nowUtc;
                _lastIdleLogUtc = nowUtc;   // 起点这拍不打，满一个间隔才打（避免每拍之间的短空闲刷屏）
                _idlePollCount = 0;         // V3.0.8 盲区B：新一轮空闲统计起点
            }
            else
            {
                _idlePollCount++;           // V3.0.8 盲区B：本拍确实执行到了"无请求"分支
                if ((nowUtc - _lastIdleLogUtc).TotalSeconds >= IdleLogIntervalSec)
                {
                    // 【V3.1.2 修复】速率的分母必须是"本段实际间隔秒数"（上次打心跳→本次，约 60s），
                    // 不能用下面的 idleSec（自空闲起点起的累计秒数）：分子 _idlePollCount 每段报完清零，
                    // 分母若一直累计不清零，速率会随空闲时长越除越小（60s≈9.0 → 120s≈4.5 → … → 0.0 次/秒），
                    // 把"轮询正常"误报成"轮询卡死/降频"，这条诊断信息就废了。
                    double segmentSec = (nowUtc - _lastIdleLogUtc).TotalSeconds;
                    _lastIdleLogUtc = nowUtc;
                    double idleSec = (nowUtc - _idleSinceUtc).TotalSeconds;
                    long polls = _idlePollCount;
                    _idlePollCount = 0;     // 本条报的是"上一段"的轮询次数，报完重新统计
                    // 理论轮询次数 = segmentSec / PollMs。正常（PollMs=100ms）应接近 10 次/秒；
                    // 明显偏低说明轮询被降频（PLC 断线时 PositionTimer 会切 SlowPollMs=1000ms）或某次回调执行超时被跳过。
                    LogHelper.Info($"【件轨迹】#{_pieceSeq} 空闲等待中：已连续 {idleSec:F0}s 未收到任何 PLC 请求"
                        + $"（本段轮询 {polls} 拍，约 {polls / Math.Max(1.0, segmentSec):F1} 次/秒；"
                        + "上位机轮询正常，PLC 未发扫码/拍照请求）"
                        + (_pieceSummaryLogged
                            ? $"，本件 {_pieceExpectedKeys.Count} 点位已全部完成，等 PLC 侧放行/发下一件"
                            : "，本件尚未完成，等 PLC 继续发拍照请求"));
                }
            }
        }

        /// <summary>
        /// 【V3.0.16】操作员在标题栏【结算本件】手动结算成功后调用：登记"把扫码结果 40004 清 0"，
        /// 由轮询线程下一拍在 FlushScanResultClearAfterPiece 里执行（与整件检测完成清 0 同一通道）。
        ///
        /// 【为什么手动结算也要清】整件检测完成的自动清 0 只在"所有应检点位全部有结果"时发生；
        /// 现场测试只拍几个点位、PLC 漏发某点位、相机故障提前收工等场景下操作员会点【结算本件】——
        /// 这一轮工作到此结束（S7 侧已结算入队、后续点位不再计入），40004 若不随之清零就会残留在
        /// 下一轮 PLC 写 40001=1 的瞬间被读到（误判扫码完成 → 扫码/下相机点位触发时序错位漏触发）。
        ///
        /// 【线程】UI 线程调用（点按钮）；只登记字段（整组写入在 _scanResultClearLock 内原子完成），
        /// 真正的 40004 写入仍在轮询线程 FlushScanResultClearAfterPiece 里执行（40004 写入单线程收口）。
        /// 【件号守卫】记当前 _pieceSeq（Volatile.Read 读轮询线程写的件号）；若随后已进入下一件，
        /// 轮询线程会只丢弃标志、不覆盖新件扫码结果。
        /// 【V3.0.18 原子登记】件号/归因/pending 三字段必须整组进锁写入，消费方也在同一把锁内
        /// 整组取快照并清 pending——杜绝"刚读到 pending=true 又冒出另一组登记"的半新半旧竞态。
        /// </summary>
        public void RequestScanResultClearAfterManualSettle()
        {
            lock (_scanResultClearLock)
            {
                _scanResultClearPieceSeq = Volatile.Read(ref _pieceSeq);
                _scanResultClearCause = ScanClearCauseManualSettle;
                _scanResultClearPending = true;
            }
        }

        /// <summary>
        /// 【V3.0.16】整件检测完成（或手动结算）后把扫码结果 40004 清零（由轮询线程在 PollNewRequest 开头调用）。
        ///
        /// 【为什么必须清】PLC 侧要求"做完一轮要把扫码结果清零"：不清的话上一件的 1 会一直挂在
        /// 40004 上，下一轮 PLC 写 40001=1 的瞬间（上位机 100ms 轮询还没轮到清 0）就读到旧 1，
        /// 误判"扫码已完成"并提前复位 40001 → 扫码触发与下相机点位触发时序错位（现场表现为漏触发）。
        /// 在"整件检测完成"（所有应检点位全部有结果）或"操作员手动结算本件"时清 0，下一轮
        /// 40001=1 到来前 40004 必为干净的 0，PLC 能正确等到本件扫码结果再往下走。
        ///
        /// 【为什么不在通道释放时清】现场 PLC 是"先复位 40001、后读 40004"，通道释放时清 0 会把
        /// 还没被 PLC 读走的结果抢掉（V3.0.9 现场事故"卡在扫码没拿到结果"）。整件检测完成 / 手动结算时
        /// 所有已拍点位早已消费了扫码结果，此时清 0 无任何风险。
        ///
        /// 【线程】只由轮询线程调用（40004 的写入全部收口在轮询线程）。
        /// 【件号守卫】登记标志的件号与当前 _pieceSeq 不一致 = 已经进入下一件（BeginScanChannel
        ///   已无条件清 0、且可能写了新件扫码结果）→ 只丢弃标志，绝不覆盖新件结果。
        /// 【幂等】标志消费即清；没有待清登记时什么都不做（轮询每拍调用零开销）。
        /// 【V3.0.18 原子消费】在 _scanResultClearLock 内一次性判 pending 并取齐 seq/cause/清 pending
        ///   （与生产方整组写入互斥），锁外再做 _plc 判空、件号守卫与真正的写 0，避免持锁做任何 IO。
        /// </summary>
        private void FlushScanResultClearAfterPiece()
        {
            int seq;
            string cause;
            lock (_scanResultClearLock)
            {
                if (!_scanResultClearPending) return;
                seq = _scanResultClearPieceSeq;
                cause = _scanResultClearCause;
                _scanResultClearPending = false;        // 只处理一次（无论下面是否真清）
            }
            if (_plc == null) return;
            if (seq != _pieceSeq) return;               // 已进入下一件：不能覆盖新件的扫码结果

            bool manualSettle = cause == ScanClearCauseManualSettle;
            int had = _scanResultWritten;
            _plc.SetNextScanResultReason(manualSettle
                ? (had != 0 ? $"手动结算清零（清掉本轮残留 {had}）" : "手动结算清零")
                : (had != 0
                    ? $"整件检测完成清零（一轮做完清 0，清掉上一轮残留 {had}）"
                    : "整件检测完成清零（一轮做完清 0）"));
            _plc.WriteScanResult(0);
            _scanResultWritten = 0;                     // 40004 已归 0，本字段同步归 0（下一件受理会重新写）
            _scanResultWriteUtc = default(DateTime);    // 写结果时刻同步清（下一件从头记）
            LogHelper.Info($"【件轨迹】#{seq} {(manualSettle ? ScanClearCauseManualSettle : ScanClearCausePieceDone)} → 扫码结果 40004 已清零 0"
                + (had != 0 ? $"（清掉本件留下的 {had}）" : "（本件未写结果/已为 0）")
                + (manualSettle
                    ? "：手动结算后本轮结束，下一轮扫码请求前 40004 为干净的 0（V3.0.16）"
                    : "：下一轮扫码请求前 40004 为干净的 0，避免 PLC 把上一件残留误当本件结果（V3.0.16）"));
        }

        /// <summary>
        /// 【V3.0.8 盲区A，纯日志】记录"本拍 PLC 数据区读取是否成功"的状态边沿。
        ///
        /// 【为什么需要】旧实现里 `if (ok &amp;&amp; stationNo &gt; 0)` 不成立就静默跳过：PLC 从站还没建站
        /// （PlcService 的 `_dataStore` 为 null，典型场景 = 上位机刚启动尚未建站、PLC 主站断线重连中、
        /// 热更后从站重建）时读请求返回 false，日志里一行都不留，现场看起来与"PLC 根本没发请求"
        /// 完全一样，极易把"上位机读不到"误判成"PLC 没发"或反过来把责任推错边。
        ///
        /// 【不刷屏】轮询周期 PollMs=100ms，失败态下每拍都打会瞬间刷爆日志，故只打两个边沿
        /// （进入失败态一条 Warn / 恢复一条 Info），失败态持续期间每满 IdleLogIntervalSec 再补一条
        /// "仍读不到"（带已持续秒数，证明上位机一直在重试而不是放弃）。
        /// 【线程】只由轮询线程调用，字段无需加锁。
        /// </summary>
        private void NotePlcReadHealth(bool allOk, string failDetail)
        {
            var now = DateTime.UtcNow;
            if (allOk)
            {
                if (_plcReadFailSinceUtc != default(DateTime))
                {
                    LogHelper.Info($"【件轨迹】#{_pieceSeq} PLC 数据区读取已恢复"
                        + $"（此前 {(now - _plcReadFailSinceUtc).TotalSeconds:F1}s 读不到 {_plcReadFailWhat}）");
                    _plcReadFailSinceUtc = default(DateTime);
                    _plcReadFailWhat = null;
                }
                return;
            }

            if (_plcReadFailSinceUtc == default(DateTime))
            {
                _plcReadFailSinceUtc = now;
                _lastPlcReadFailLogUtc = now;
                _plcReadFailWhat = failDetail;
                LogHelper.Warn($"【件轨迹】#{_pieceSeq} 读不到 PLC 数据区：{failDetail}"
                    + "（从站未建站/正在重建，典型于启动初期或 PLC 断线）。此期间 PLC 发来的请求上位机"
                    + "看不到，请不要据此判断 PLC 没发请求；恢复后会补一条『已恢复』");
            }
            else if ((now - _lastPlcReadFailLogUtc).TotalSeconds >= IdleLogIntervalSec)
            {
                _lastPlcReadFailLogUtc = now;
                LogHelper.Warn($"【件轨迹】#{_pieceSeq} 仍读不到 PLC 数据区：{_plcReadFailWhat}"
                    + $"（已持续 {(now - _plcReadFailSinceUtc).TotalSeconds:F0}s，上位机持续重试中）");
            }
        }

        // ════════════════ 通道① 扫码 ════════════════

        /// <summary>受理扫码请求：触发扫码枪，进入"等 SN"步骤。
        /// 【V2.14.9 时序修复 + 码时间窗】
        ///   ① 不再无条件清 _serialReceived——现场节奏可能是"枪先扫到码、PLC 后发请求"
        ///      （枪持续读码，产品在枪前晃一下就出了码，随后 PLC 请求才到位）。若在这里无条件
        ///      清零，会把这颗"已经到手的码"丢掉，之后 30s 等不到新码 → 误报扫码 NG(2)。
        ///   ② 但也不能照单全收：上一件消费后可能残留旧码（同件重复扫/产品未走开/操作员提前
        ///      输的旧 SN），直接保留会造成串号或误 OK。故引入**码时间窗**——只保留"请求到达前
        ///      ScanCodeKeepMs(2s) 内"扫到的码（视为本件提前扫到，下一步轮询立即消费出 OK）；
        ///      窗口之外更早的码一律丢弃，重新等本件新码。
        ///   ③ 真正的清零改到"码已消费后"（StepScanChannel OK 分支写结果 1 时），消费即清。
        /// 【V3.0.10 清码时机修正】现场读码器 TCP 重连后会自动发 LON 并读回旧码，旧语义的
        ///   "请求前 2s 内的码都算本件"会把空闲期旧码当本件 SN（上界面、上报 S7/MES）。现在：
        ///   - 扫码枪来源的码只在 IsWaitingForSerial（本件等码/等补录）期间由 OnScannerCode 接收，
        ///     BeginScanChannel 对扫码枪残留一律作废；
        ///   - 人工输入（SetManualSerial）保留"请求前 ScanCodeKeepMs 内提前输入"的老能力。</summary>
        private void BeginScanChannel()
        {
            _scanAccepting = false;   // V3.0.11：先进"关门控"状态，清残留期间不允许收码
            // 【V3.0.11 门控顺序修正】先把残留清理完，再打开等码门控（_scanAccepting=true）：
            // 旧顺序先设 _activeCh/_chStep（IsWaitingForSerial 立即变 true）再清残留，中间约几毫秒
            // （读审计/写 0/写日志）里推来的码会被门控放进来、随即又被清掉（丢码白等 30s）。
            // 现在清理期间门控仍关着，清完发 LON 前一刻才开门。
            bool dropOldManual = false;
            lock (_serialLock)
            {
                // ① 扫码枪来源残留一律作废（空闲期旧码根本进不来，这里兜底边角情况）。
                if (_serialFromScanner)
                {
                    _serialReceived = false;
                    _serialFromScanner = false;
                }
                // ② 人工输入保留 V2.14.9 的 2s 码时间窗（操作员明确动作，"先手输、后请求"仍可用）。
                if (_serialReceived &&
                    (DateTime.UtcNow - _serialArrivedUtc).TotalMilliseconds > ScanCodeKeepMs)
                {
                    _serialReceived = false;
                    dropOldManual = true;
                }
            }
            if (dropOldManual)
                LogHelper.Warn($"丢弃超过码时间窗({ScanCodeKeepMs}ms)的残留手动输入码，重新等待本件扫码/补录");

            Interlocked.Exchange(ref _scanAcceptedUtcTicks, DateTime.UtcNow.Ticks);   // V3.0.10：记受理时刻（UI 区分"本件码/空闲期码"用）
            _idleSinceUtc = default(DateTime);   // V3.0.7：收到请求 = 空闲结束（空闲心跳起点复位）
            _scanArriveUtc = DateTime.UtcNow;   // 超时基准：本轮扫码请求到达时刻（30s 判 NG 用）
            _serialErrorSeen = false;       // V2.14.30：新一轮开始清"读码失败"标志，防上一轮残留误判
            _scanFailPending = false;       // V3.0.11：清"读码失败待重试"状态
            _lastScanFailText = "";
            // 【V3.0.16：这里的无条件清 0 是"兜底"，主清零时机在整件检测完成时】
            // 正常一轮（所有应检点位全部拍完）结束时，FlushScanResultClearAfterPiece 已经把 40004
            // 清 0，下一件 40001=1 到来时从站里是干净的 0（现场要求：一轮做完必须清零，否则上一件
            // 残留的 1 会在 PLC 写 40001=1 的瞬间被读到 → 误判扫码完成 → 扫码触发/下相机点位触发
            // 时序错位漏触发）。
            // 这里仍无条件清 0：兜住"上一件未完成整件就换了新件"或协调器重建（切型号/热更）后从站里
            // 还挂着上一代协调器写的 1/2（字段归 0 但寄存器有值）的情况，保证本件结果没出时寄存器就是 0。
            // ⚠️ 已知边界（正常一轮不发生）：PLC 写 40001=1 到上位机轮询读到之间（≤PollMs，默认 100ms），
            //    若上一件没走到"整件检测完成"，40004 仍可能是上一件的值——一定要清零就在整件结束时清。
            int prevScanResult = _scanResultWritten;
            // V3.0.10 审计原因：区分"上一件残留"与"协调器重建后从站里还挂着上一代的 1/2"，
            // 写 0 的审计日志里一眼看出这次清 0 是在清谁（只读观测，下面的无条件写 0 语义不变）。
            int plcRawScanResult = _plc.ReadScanResult();
            _plc.SetNextScanResultReason(prevScanResult != 0
                ? $"新件开始（上一件曾写 {prevScanResult}）"
                : (plcRawScanResult != 0
                    ? $"协调器重建后清残留（从站原有 {plcRawScanResult}）"
                    : "新件开始（上一件未写结果/已为 0）"));
            // 无条件清一次：协调器重建（切型号/热更）后字段会归 0，但从站的 40004 可能还挂着
            // 上一代协调器写的 1/2，只有无条件清才能保证"本件结果还没出时寄存器就是 0"。
            _plc.WriteScanResult(0);
            if (prevScanResult != 0)
                LogHelper.Info($"新件开始：先把上一件扫码结果复位 0（上一件曾写 {prevScanResult}）");
            else if (plcRawScanResult != 0)
                LogHelper.Info($"新件开始：协调器重建后清掉从站残留的扫码结果 {plcRawScanResult}（40004 复位 0）");
            _scanResultWritten = 0;         // 本件扫码结果尚未写入（上一件的值已在上方随寄存器一起复位）
            _scanResultWriteUtc = default(DateTime);   // V3.0.9：本件写结果时刻从头记，避免沿用上一件的时刻
            // V3.0.16：新件已开始，上一件遗留的"整件完成清零"登记作废；
            // V3.0.18：与生产/消费方同一把 _scanResultClearLock 内清，防并发登记被这里半路抹掉。
            lock (_scanResultClearLock) _scanResultClearPending = false;
            _scanReqResetSeen = false;      // V2.14.41：新一轮开始时"PLC 已复位请求"尚未观察（边沿确认）
            Interlocked.Exchange(ref _scanRetryCount, 0);  // V2.15.24：重试计数器归零（Interlocked 保证跨线程可见性）
            _lastScanRetryUtc = DateTime.MinValue;  // V2.15.24：首次失败立即重试，无需等待间隔

            // 【V3.0.7 件轨迹】新件起点：PLC 一次扫码请求 = 一件产品（与 S7 Aggregate/本地报表同口径）。
            // 这里清空本件点位记账并自增件号；纯日志，不影响下面任何握手动作的执行顺序。
            _pieceSeq++;
            _pieceStartedUtc = DateTime.UtcNow;
            _pieceSummaryLogged = false;
            int pieceExpected;
            lock (_pieceLogLock)
            {
                _pieceStationResults.Clear();
                _pieceExpectedKeys.Clear();
                _pieceAnyNg = false;   // V3.0.18：新件重置"本件出现过非 OK"单调账本
                // 应检清单与 S7 中转结算判据同源（ExpectedStations：有点位且窗口启用的去重集合）。
                foreach (var key in ExpectedStations())
                    _pieceExpectedKeys.Add(key.ToString());
                pieceExpected = _pieceExpectedKeys.Count;
                if (pieceExpected <= 0) pieceExpected = CountActiveStations(); // 极端兜底，口径同 CountActiveStations
            }
            LogHelper.Info($"【件轨迹】#{_pieceSeq} 新件开始（PLC 扫码请求 40001=1）："
                + $"型号={_productModel}，应检 {pieceExpected} 点位"
                + "；本行之后直到「整件检测完成」都是本件的检测过程");

            // V2.14.11：新一轮开始，通知 UI 清空上一轮各窗口图片（新的一轮第一个动作就是扫码，
            // 上一轮的图片已过时，提前清掉避免与新结果混淆）。事件在轮询线程触发，
            // UI 侧 BeginInvoke 回 UI 线程再遍历窗口 SetImage(null)。
            RoundStarted?.Invoke();

            // 【V2.18.5 S7 中转：新批次延后到"拿到 SN"时开启】见 StepScanChannel 的 BeginS7Piece。
            // 为什么不在这一步调 WriteCycle 的 BeginPiece：现场有三种新批次——① 下一件（SN 不同）；
            // ② 同 SN 重做（打手动后重扫/某点位 NG 重拍，PLC 从第一个点位重新拍）；③ 扫码失败（SN 空）。
            // 只有知道本件 SN 才能区分 ① 与 ②（① 要把上一批按已检测结果结算，② 要直接作废上一批），
            // 而 SN 在扫码完成后才拿到。S7 的批次状态留给 StepScanChannel 的 BeginS7Piece。

            // 【V2.18.2 本地报表：新件开始】与 S7 中转同口径——一次 PLC 扫码请求 = 一件产品，
            // BeginPiece 内部先把上一件未结算记录结算掉（不依赖"工件离开"信号）。
            // 只更新内存、写库在报表自己的线程（微秒级返回）；异常吞掉，绝不影响扫码/握手节拍。
            try { _report?.BeginPiece(_productModel, CountActiveStations()); }
            catch (Exception ex) { LogHelper.Warn("本地报表开始新件失败（不影响生产流程）：" + ex.Message); }

            // 【V3.0.11 开等码门控 + 发触发】清理与准备都完成了，这一刻才打开"本件等码"门控：
            // 先设 _chStep=0（此刻 _activeCh 仍为空闲 → IsWaitingForSerial 仍 false），再切 _activeCh，
            // 最后置 _scanAccepting=true；紧接着发触发指令，门控打开到发 LON 的窗口只有微秒级。
            _chStep = 0;                    // 步骤0：等 SN
            _activeCh = ChScan;
            _scanAccepting = true;
            if (_scanners.Count > 0)
            {
                // 有扫码枪：发触发指令开始读码（TCP 场景重发 LON 开激光；串口为空操作），
                // 下一步轮询等 SerialNumberScanned 事件置 _serialReceived。
                foreach (var sc in _scanners)
                {
                    try { sc.SendTrigger(); }
                    catch (Exception ex) { LogHelper.Warn("扫码枪触发异常：" + ex.Message); }
                }
                // V3.0.11：记录发完触发的连接状态快照，等码期间只对"之后恢复连接"的边沿补发 LON，
                // 避免刚发过 LON 的状态被误判成连接恢复边沿而重复触发。
                SnapshotScannerOpenState();
                SetState("PLC 请求扫码：等待 SN", "PLC scan request: waiting for SN");
            }
            else
            {
                // 无扫码枪：SN 走手动输入（SetManualSerial），等待期间不报超时误伤
                SetState("PLC 请求扫码：等待手动输入 SN", "PLC scan request: waiting for manual SN input");
            }
            LogHelper.Info($"收到 PLC 扫码请求（40001=1）：件 #{_pieceSeq}，受理时刻 {_scanArriveUtc.ToLocalTime():HH:mm:ss.fff}");
        }

        /// <summary>
        /// 扫码 SN 交付（V2.15.19 引入三分流，V2.18.22 收敛为单一通路）：
        /// 本协调器内所有"把 SN 交给外部"的动作【唯一收口】，现在只做两件事：
        ///   ① 交 S7-300 中转（MES 拿 SN 的正式通路，见 S7RelayService）；
        ///   ② 交本地数据报表补充本件 SN（V2.18.2）。
        /// 【历史与删除缘由】V2.15.19~V2.18.21 曾按 sn.target 三选一路由（写汇川 40013 区 / 上传 MES /
        /// 都不做）。现场 SN 实际只走 S7-300 中转，另两条路从未启用；V2.18.22 按用户要求（"当前项目
        /// 根本用不上"）彻底删除：MesService、SnRouteConfig、SerialNumberTargets、写汇川 SN 的
        /// PlcService.WriteSerialNumber 及配置项 plc.scanSerialNumberAddress/Len 全部移除。
        /// 若将来现场又要求汇川 PLC 直接读 SN，需按 docs/IrisVision.md §5.5 的协议重新实现写入。
        /// 【时序红线】S7 中转只是更新内存缓存（微秒级），绝不阻塞扫码通道；调用点在 WriteScanResult(1)
        /// 之前完成，保证"MES 先拿到 SN、再拿到扫码结果"的先后关系不受影响。
        /// 【结果握手不受影响】扫码结果 40004 的 1/2 写入与人工补录覆盖流程完全不变。
        /// </summary>
        /// <param name="serial">本件 SN；传 "" 表示"本件无有效 SN"——S7 写空 String 防上一件条码残留被 MES 误读。</param>
        private void DeliverSerialNumber(string serial)
        {
            // S7-300 中转（V2.18.0）：更新缓存，后台线程按周期写 DB1 → MES 读。
            // 这是"MES 拿到 SN"的正式通路（现场唯一通路），空 SN 也照传（写空 String 清残留）。
            try { _s7?.SetSerialNumber(serial); }
            catch (Exception ex) { LogHelper.Warn("S7 中转更新 SN 失败（不影响汇川流程）：" + ex.Message); }

            // 【V2.18.2 本地报表：补齐本件 SN】只在拿到有效 SN 时补（传 "" 是"本件无有效码"的清区语义，
            // 不该把流程中已记下的 SN 抹掉）；人工补录覆盖成 1 也走本收口，报表 SN 自动跟着更正。
            if (!string.IsNullOrEmpty(serial))
            {
                try { _report?.SetSerial(serial); }
                catch (Exception ex) { LogHelper.Warn("本地报表记录 SN 失败（不影响生产流程）：" + ex.Message); }
            }
        }

        /// <summary>扫码通道推进：等 SN → 写型号+结果 → 等 PLC 复位请求 → **保留结果**（V3.0.9 起通道释放不清 0；V3.0.16 起整件检测完成时清零，见 FlushScanResultClearAfterPiece）。</summary>
        private void StepScanChannel()
        {
            if (_chStep == 0)
            {
                // V3.0.11：等码期间检测扫码枪"断开→已连接"边沿并补发 LON（见 EnsureScannerConnectedRetrigger）。
                EnsureScannerConnectedRetrigger();

                // 【V3.0.11 取码即关等码门控】取本拍 SN 快照 + 清 _serialReceived/来源 + 置 _scanAccepting=false
                // 在同一把 _serialLock 里完成：此后 OnScannerCode 锁内二次确认会拒收，写结果期间不会再进码；
                // 也消除了旧实现"取完快照到清标志之间又到一条码被吞/串号"的竞态。
                bool hasSn = false;
                string sn = "";
                lock (_serialLock)
                {
                    if (_serialReceived)
                    {
                        sn = LatestSerialNumber ?? "";
                        _serialReceived = false;      // V2.14.9：码已消费即清零，防止残留 true 污染下一轮
                        _serialFromScanner = false;   // V3.0.10：来源标记同步清
                        _scanAccepting = false;       // V3.0.11：取到码即关等码门控
                        hasSn = true;
                    }
                }
                if (hasSn)
                {
                    // V3.0.10：本拍 SN 只取一次快照，后续上报 S7 / 本地报表 / 日志全部用同一个局部变量，
                    // 避免中途被别的线程改写 LatestSerialNumber 造成"日志/界面新码、上报旧码"的串号。
                    _scanFailPending = false;     // V3.0.11：真码优先，清掉待重试的读码失败
                    _scanRetryCount = 0;
                    _plc.WriteProductModel(_productModel);
                    // V2.18.22：SN 只交给 S7-300 中转（MES 从 DB1 读），汇川 PLC 不再有 SN 区。
                    // DeliverSerialNumber 内部只更新 S7 缓存 + 本地报表，微秒级不阻塞扫码通道。
                    // 【V2.18.5 顺序红线】先 BeginS7Piece（重置本批 _resultReady/_result）再
                    // DeliverSerialNumber（改 _serial）——反过来的话，后台写线程可能在两者之间
                    // 读到"新 SN + 上一批旧判定（_resultReady 仍为 true）"，把错配数据发给 MES。
                    BeginS7Piece(sn);
                    DeliverSerialNumber(sn);
                    _plc.WriteScanResult(1, "扫码OK");   // 扫码 OK（V3.0.10 带原因进审计日志）
                    _scanResultWriteUtc = DateTime.UtcNow;   // V2.14.43：记扫码结果写时刻（排查日志）
                    _scanResultWritten = 1;       // V2.14.33：记录本轮已写入的结果值（供补录覆盖判断）
                    // V3.0.22 协议审计：结果已写、PLC 仍持请求 → 判定"待复位"（旁路，不改节拍）
                    ProtocolAudit.AuditHandshake(ProtocolAudit.ChannelScan, 1, 1, "扫码握手（结果已写）");
                    _chStep = 1;
                    SetState("扫码完成，等待 PLC 复位请求", "Scan complete, waiting for PLC reset");
                    LogHelper.Info($"扫码 OK：SN={sn}，已上报型号[{_productModel}]、SN 与结果(1)");
                    // 【V3.0.7 件轨迹】扫码结果落点（四条扫码分支各一条，便于件级时间线 grep）
                    LogHelper.Info($"【件轨迹】#{_pieceSeq} 扫码 OK：SN={sn}，扫码结果已写 1（等待 PLC 读走）");
                }
                else if (_serialErrorSeen)
                {
                    // 【V2.14.30/V2.15.24】扫码枪读码失败 → 重试耗尽报 2
                    // 轮询线程已按 ScanRetryIntervalMs 间隔重发 LON 重试（ScanRetryMaxCount 次），
                    // 仍无真码才置 _serialErrorSeen=true——这里把结果写 2 通知 PLC
                    // （V2.14.33：PLC 拿到 2 会死等人工补录，直到上位机补录后覆盖成 1）。
                    // 不会空等 30s。清标志防残留误判下一轮。
                    _scanFailPending = false;
                    _scanAccepting = false;
                    _plc.WriteProductModel(_productModel);
                    // V2.15.19：DeliverSerialNumber("") 分流——target=Plc 时 PLC SN 区整区清 0
                    // （防旧件残留被 PLC 误读，V2.15.17 既有语义）；MES 侧无"空 SN"上报概念，不发送。
                    // V2.18.5：BeginS7Piece("") 让 S7 中转按"下一批（无 SN）"结算上一批并重置；
                    // 后续人工补录拿到 SN 时会再 BeginPiece 一次（此时上一批已无未结算数据，无副作用）。
                    BeginS7Piece("");
                    DeliverSerialNumber("");      // 本件无有效 SN
                    _plc.WriteScanResult(2, "扫码失败（读码失败）");      // 扫码结果=2（通知 PLC：扫码失败，等待人工补录）
                    _scanResultWriteUtc = DateTime.UtcNow;   // V2.14.43：记扫码结果写时刻（排查日志）
                    _scanResultWritten = 2;       // V2.14.33：记录本轮已写入的结果值（供补录覆盖判断）
                    _serialErrorSeen = false;     // 已消费，清理失败标志
                    _serialFromScanner = false;   // V3.0.10：无有效 SN，来源标记同步清
                    _chStep = 1;
                    LogHelper.Warn("扫码枪读码失败，结果已写 2 通知 PLC（PLC 死等人工补录）");
                    // 【V3.0.7 件轨迹】无 SN 分支也要留痕——现场若「21 点位全 OK 却不放行」，
                    // 一种可能是本件根本没拿到 SN（PLC 死等补录），必须先能看出这条。
                    LogHelper.Warn($"【件轨迹】#{_pieceSeq} 扫码失败（读码失败）：扫码结果已写 2，"
                        + "本件 SN 为空，PLC 会死等人工补录（拍点位前先卡在这一步）");
                    ErrorRaised?.Invoke("扫码枪读码失败：未取得序列号，请人工补录");
                    SetState("扫码失败，等待人工补录", "Scan failed, waiting for manual entry");
                    // 【V3.0.11】结果 2 真正写进 40004 之后再通知 UI 弹"扫码枪异常/人工补录"窗：
                    // 旧版由扫码枪 ScanFailed 事件驱动，在等码重试阶段（结果还是 0）就弹窗并谎报
                    // "结果已写 2"；现在只在写 2 完成后触发，文案与实际一致。异常吞掉不影响生产。
                    string failText = _lastScanFailText ?? "";
                    try { ScanFailedManualEntry?.Invoke(failText); }
                    catch (Exception ex) { LogHelper.Warn("扫码失败补录提醒事件订阅者异常：" + ex.Message); }
                }
                else if (_scanFailPending)
                {
                    // 【V3.0.11 读码失败重试状态机】轮询线程按 ScanRetryIntervalMs 间隔推进：
                    //   首次失败立即重发 LON（BeginScanChannel 把 _lastScanRetryUtc 重置为 MinValue）；
                    //   之后每满 1.5s 再重发一次，最多 ScanRetryMaxCount(3) 次；再满 1.5s 才置
                    //   _serialErrorSeen=true，下一拍写 2。期间真码到达优先（上面的 hasSn 分支）。
                    //   旧实现（OnScannerFail 里直接累加/发 LON）没有真正使用间隔常量，读码器连推
                    //   几条 ERROR 会在几十毫秒内把重试耗尽，瞬时失败来不及自愈。
                    DateTime nowRetry = DateTime.UtcNow;
                    string txt = _lastScanFailText ?? "";
                    if ((nowRetry - _lastScanRetryUtc).TotalMilliseconds >= ScanRetryIntervalMs)
                    {
                        if (_scanRetryCount < ScanRetryMaxCount)
                        {
                            _scanRetryCount++;
                            _lastScanRetryUtc = nowRetry;
                            LogHelper.Warn($"扫码枪读码失败（第 {_scanRetryCount}/{ScanRetryMaxCount} 次重试，已重发 LON）：{txt}");
                            foreach (var sc in _scanners)
                            {
                                try { sc.SendTrigger(); }
                                catch (Exception ex) { LogHelper.Warn("扫码枪重试触发异常：" + ex.Message); }
                            }
                        }
                        else
                        {
                            _scanFailPending = false;
                            _serialErrorSeen = true;
                            LogHelper.Warn($"扫码枪读码失败（已重试 {ScanRetryMaxCount} 次仍失败）：{txt}");
                        }
                    }
                }
                else if ((DateTime.UtcNow - _scanArriveUtc).TotalMilliseconds >= ScanWaitMs)
                {
                    _scanFailPending = false;
                    _scanAccepting = false;
                    _plc.WriteProductModel(_productModel);
                    // V2.15.19：DeliverSerialNumber("") 分流——target=Plc 时 PLC SN 区整区清 0
                    // （防旧件残留被 PLC 误读，V2.15.17 既有语义）；MES 侧无"空 SN"上报概念，不发送。
                    // V2.18.5：同上——按"下一批（无 SN）"结算上一批并重置。
                    BeginS7Piece("");
                    DeliverSerialNumber("");      // 超时无码
                    _plc.WriteScanResult(2, "扫码失败（等码超时）");      // 扫码结果=2（通知 PLC：超时无码，等待人工补录）
                    _scanResultWriteUtc = DateTime.UtcNow;   // V2.14.43：记扫码结果写时刻（排查日志）
                    _scanResultWritten = 2;       // V2.14.33：记录本轮已写入的结果值（供补录覆盖判断）
                    _serialFromScanner = false;   // V3.0.10：超时无有效 SN，来源标记同步清
                    _chStep = 1;
                    LogHelper.Warn($"扫码等待 SN 超时（{ScanWaitMs}ms），结果已写 2 通知 PLC（等待人工补录）");
                    // 【V3.0.7 件轨迹】同上：超时丢码路径也必须出现在件级时间线里。
                    LogHelper.Warn($"【件轨迹】#{_pieceSeq} 扫码超时（等码 {ScanWaitMs}ms）：扫码结果已写 2，"
                        + "本件 SN 为空，PLC 会死等人工补录");
                    ErrorRaised?.Invoke("扫码等待 SN 超时：未取得序列号，请人工补录");
                    SetState("扫码超时，等待人工补录", "Scan timeout, waiting for manual entry");
                }
                return;
            }

            // 步骤1：等 PLC 把请求 40001 复位为 0（说明已读走结果/型号）→ **保留结果 40004**（V3.0.9，
            // 不再清 0——现场 PLC 是"先复位请求、后读结果"，清 0 会把结果抢掉；V3.0.16 起改由
            // 整件检测完成时清零（FlushScanResultClearAfterPiece），下一件 BeginScanChannel 仍无条件
            // 兜底清 0）。
            // 【V2.14.33 人工补录覆盖（协议配合点）】PLC 侧协议：上位机只写 1/2，PLC 拿到 2
            // 会"死等补录"——不复位请求、不判 NG，直到上位机把 40004 覆盖成 1 才走 OK 流程。
            // 因此这里必须先检查：本轮结果写了 2（扫码失败/超时）且操作员已补录（SetManualSerial
            // 置 _serialReceived）→ 立即把 40004 从 2 覆盖成 1，PLC 读到 1 才复位请求继续。
            // ⚠️ 此前缺这段覆盖：补录只置标志，结果寄存器仍是 2，PLC 永远等不到 1 → 流程卡死
            // （现场实测"补录完 PLC 收不到 1"）。覆盖只发生在 PLC 死等期间，语义安全。
            if (_scanResultWritten == 2 && _serialReceived)
            {
                // V2.15.17：补录的 SN 先落 SN 区再覆盖结果——PLC 读到 1 后读 40013 起拿到的
                // 必须是本件补录的序列号（与扫码 OK 分支同一顺序保证）。
                // V2.15.19：改走 DeliverSerialNumber 分流——target=Plc 照写本区后覆盖结果 1，
                // target=Mes 不写本区、补录 SN 改走 MES 上传（后台异步）。
                // V2.18.5：补录=拿到本件真实 SN，重新开启 S7 批次（扫码失败时那次是空 SN 批次，
                // 还没拍任何点位，故不会结算/丢数据），让 MES 侧拿到正确条码。
                // V3.0.11：取快照 + 清标志在 _serialLock 内一次完成（防收码线程刚写入的新码被误清）。
                string sn = "";
                lock (_serialLock)
                {
                    sn = LatestSerialNumber ?? "";   // 本拍 SN 一次快照，全程同一值
                    _serialReceived = false;          // 补录的码已消费，防残留污染下一轮
                    _serialFromScanner = false;       // V3.0.10：来源标记同步清
                    _scanAccepting = false;
                }
                BeginS7Piece(sn);
                DeliverSerialNumber(sn);
                _plc.WriteScanResult(1, "人工补录 2→1");          // 覆盖：2(NG) → 1(OK)（V3.0.10 带原因进审计日志）
                _scanResultWriteUtc = DateTime.UtcNow;   // V2.14.43：记扫码结果写时刻（排查日志，补录覆盖也算一次写）
                _scanResultWritten = 1;
                SetState("扫码 OK（人工补录），等待 PLC 复位请求", "Scan OK (manual entry), waiting for PLC reset");
                LogHelper.Info($"人工补录完成：SN={sn} 已写入 PLC，扫码结果已由 2 覆盖为 1");
                // 【V3.0.7 件轨迹】补录是"卡住的件被救活"的关键节点，件级时间线必须有。
                LogHelper.Info($"【件轨迹】#{_pieceSeq} 人工补录接管：SN={sn}，"
                    + "扫码结果已由 2 覆盖为 1（本件流程继续）");
            }
            // 【V2.14.41 复位确认改"边沿记忆"】PLC 扫描加快后，"请求=0"可能只保持极短窗口、
            // 上位机 100ms 轮询可能错过（读到的是 PLC 已写入的下一拍请求=1）。"PLC 把请求写 0"
            // 这个动作本身就是"已读走本拍结果"的回执：一旦观察到过 0 就永久记下，之后无论请求被
            // PLC 改成 1 与否都在这里执行"复位结果+释放通道"（下一拍请求由 PollNewRequest 受理）。
            bool scanOk = _plc.ReadScanRequest(out bool still);
            if (scanOk && !still)
            {
                if (!_scanReqResetSeen)
                {
                    // V3.0.10：首次观察到 PLC 复位请求边沿（40001=0）留一条明确回执日志（含件号/结果/距写结果毫秒），
                    // 现场排查"PLC 读不到结果"时不用再从多行日志里推断握手走到哪一步。
                    LogHelper.Info($"【件轨迹】#{_pieceSeq} 观察到 PLC 复位扫码请求边沿（40001=0）："
                        + $"本件结果={_scanResultWritten}，"
                        + (_scanResultWriteUtc == default(DateTime)
                            ? "尚未写结果"
                            : $"距写结果 {(int)(DateTime.UtcNow - _scanResultWriteUtc).TotalMilliseconds}ms"));
                }
                _scanReqResetSeen = true;         // 观察到一次"请求复位为 0"即视为已复位（边沿记忆）
            }
            if (_scanReqResetSeen)
            {
                // 【V3.0.9 不在这里清 40004；V3.0.16 起改在整件检测完成时清零】
                // 旧实现（V3.0.9 之前）这里立刻 `_plc.WriteScanResult(0)`，而现场 PLC 的动作顺序是
                // "先复位 40001、后读 40004"——上位机 100ms 内就把 1/2 抢成 0，PLC 永远读到 0，
                // 现场表现为"复位了扫码请求、却说卡在扫码没拿到结果"。
                // 现在结果保留在寄存器上，PLC 任何时候来读都能读到该件的真实判定；
                // 整件检测完成（所有应检点位全部有结果）时由轮询线程 FlushScanResultClearAfterPiece
                // 清 0，下一轮扫码请求前 40004 必为 0；`_scanResultWritten` 这里同样保留（别置 0），
                // 下一件 BeginScanChannel 又会无条件兜底清 0。
                int kept = _scanResultWritten;
                _activeCh = ChNone;
                _scanReqResetSeen = false;        // V2.14.41：通道释放，下一轮 BeginScanChannel 重新初始化
                SetState("等待 PLC 请求", "Waiting for PLC request");
                LogHelper.Info("PLC 已复位扫码请求，扫码结果保留 "
                    + (kept == 0 ? "0（本件未出结果）" : kept + " 供 PLC 随时读取")
                    + "（整件检测完成时清零 0；下一件受理时也会兜底清 0）"
                    + (_scanResultWriteUtc == default(DateTime)
                        ? "（结果未写）"
                        : $"（{(int)(DateTime.UtcNow - _scanResultWriteUtc).TotalMilliseconds}ms 距写结果）"));
                // 【V3.0.7 件轨迹】扫码通道交出控制权 = 本件"开始拍点位"的起点；
                // 之后若长时间没有第一拍，就能定位到是 PLC 没发相机请求（而不是扫码卡住）。
                LogHelper.Info($"【件轨迹】#{_pieceSeq} 扫码通道已完成并释放：SN={LatestSerialNumber}，"
                    + "此后等待 PLC 发相机拍照请求（40002 上 / 40003 下）");
            }
        }

        // ════════════════ 相机通道 拍照（V2.12.6 起每台相机一路通道）════════════════

        /// <summary>
        /// 受理某台相机的拍照请求：解析点位→窗口，判断是否跳过（无相机/点位禁用）；
        /// 正常则启动后台 Task 触发拍照，轮询线程在 Task 出结果后写 PLC。
        /// </summary>
        /// <param name="cameraId">相机 ID（CameraConfig.CameraId，上=2/下=1；见 CameraIdFor）</param>
        /// <param name="stationNo">PLC 请求里的点位编号（1~255）</param>
        private void BeginCameraChannel(int cameraId, int stationNo)
        {
            _idleSinceUtc = default(DateTime);   // V3.0.7：收到请求 = 空闲结束（空闲心跳起点复位）

            // 按相机ID反查该相机在列表里的位置（取配置/服务实例）；找不到=该ID未配置相机 → 跳过
            int camIdx = IndexOfCamera(cameraId);
            if (camIdx < 0)
            {
                _activeCh = ChNone;
                LogHelper.Warn($"收到相机ID={cameraId} 的拍照请求，但配置里没有该相机，忽略");
                return;
            }

            // 跳过判定：请求点位无对应启用窗口（禁用/未配）或该相机不存在
            bool skip = !TryResolveActiveWindow(cameraId, stationNo, out int windowIndex);

            _activeCh = cameraId;   // 相机通道标识 = 相机ID（V2.13.4，见类头注释）
            _reqResetSeen = false;  // V2.14.41：新一轮开始时"PLC 已复位请求"尚未观察（边沿确认，见 StepCameraChannel 步骤2）
            _resultCleared = false; // V2.14.42：新一轮开始时"本拍结果已提前清零"尚未发生（见 StepCameraChannel 步骤2）
            _reqAdvancedSeen = false; // V2.14.44：新一轮开始时"点位推进推断"尚未观察到（见 StepCameraChannel 步骤2）
            _lastStepReqVal = -1;   // V2.14.43：排查日志探针复位（每拍从"值未记录"起，见 StepCameraChannel 步骤2）

            // V2.14.44 保护版：上一拍若走"点位推进推断"放行释放、结果寄存器未清 0，可能残留上一拍 1/2；
            // 新拍受理时先把本相机结果寄存器清 0——此刻本拍结果尚未写入，清的是上一拍残留，
            // 绝不会误清新拍判定（PLC 即使这一拍就过来读结果，读到干净 0 也是合理等待）。
            _plc.WriteCameraResult(_cameraCfgs[camIdx], 0);

            string camLabel = CameraLabel(camIdx);
            // 【V3.0.7 件轨迹】把"受理即清 0"这个动作记下来（旧日志此处完全静默）。
            // 排查价值：现场若怀疑"PLC 把结果寄存器读到 0 当成异常/NG"，这里就是 0 值的来源之一
            //（清的是上一拍残留，本拍结果要等相机判定后才写）。纯日志，不改写值时序。
            // 【V3.0.18 文案修正】跳过(3)分支当拍随后就会写入 3（V3.0.17），这里若仍写"本拍结果待相机
            // 判定后写入"会与紧接着的"上报结果(3)"互相矛盾，故按分支区分清晰说明。
            LogHelper.Info($"【件轨迹】#{_pieceSeq} 受理点位{stationNo}（{camLabel}）"
                + $"前先清结果 D{_cameraCfgs[camIdx].PlcResultAddress}=0（清上一拍残留，"
                + (skip ? "随后当拍写入跳过(3)" : "本拍结果待相机判定后写入") + "）");

            if (skip)
            {
                // 点位禁用/无相机：不拍照、不显示、不计数，直接写结果 3（跳过）告诉 PLC 走下一工位。
                // 【V3.0.17 当拍即写】旧实现只设 ChanResult=3 + _chStep=1，要等下一个 100ms 轮询拍
                // 才由 StepCameraChannel 步骤1 把 3 写进 PLC——每个禁用点位白等一拍（现场 Z121-A 每件
                // 仍有 12/14/15/16/17 五个禁用点位被 PLC 逐个请求，合计多等 ~0.5s/件）。
                // 现在受理当拍直接写 3 并进步骤2 等复位（与拍照点位的"判定即写"同一原则）。
                var skipShot = new ShotState
                {
                    CamIdx = camIdx,
                    StationNo = stationNo,
                    WindowIndex = windowIndex,
                    ChanResult = -1,          // 已在受理当拍写完，步骤1 不再重复写
                    TaskDone = true
                };
                _shot = skipShot;
                _plc.WriteCameraResult(_cameraCfgs[camIdx], 3);
                Interlocked.Exchange(ref skipShot.ResultWriteTicks, DateTime.UtcNow.Ticks);
                _chStep = 2;
                LogHelper.Info($"点位{stationNo} 已禁用或无相机，上报跳过(3)（{camLabel}）");
                // 【V3.0.7 件轨迹】跳过不进应检账本（否则会把分母顶满、提前打"整件完成"）。
                // 现场若看到这条，说明 PLC 发了一个本型号不拍的请求，属"多发请求"而非"漏拍"。
                LogHelper.Info($"【件轨迹】#{_pieceSeq} 点位{stationNo}（{camLabel}）跳过：窗口禁用/未配，"
                    + "上报 3，不计入本件应检分母");
                // V3.0.18：旧版先 SetState("已禁用，跳过拍照") 再立刻 SetState("已上报结果(3)…")，
                // 两条状态背靠背赋值，前一条实际从未被看到；且 V3.0.17 起已改为受理当拍直接写 3，
                // 这里只保留与真实时序一致的那一条状态。
                SetState($"点位{stationNo} 已上报结果(3)，等待 PLC 复位请求", $"Point {stationNo} result(3) sent, waiting for PLC reset");
                LogHelper.Info($"相机[{camLabel}] 点位{stationNo} 受理当拍已上报结果(3)到 D{_cameraCfgs[camIdx].PlcResultAddress}");
                return;
            }

            var shot = new ShotState
            {
                CamIdx = camIdx,
                StationNo = stationNo,
                WindowIndex = windowIndex
            };
            _shot = shot;
            _chStep = 1;    // 步骤1：拍照进行中（判定即写，Task 里判定一出就落结果，不等图归档）
            // V3.0.12：置该相机"照片管线忙"——本拍 Task 完全收尾（取图/归档/显示）后在 finally 清 0；
            // 在这期间同相机的新请求由 PollNewRequest 挂起等待（防同相机并发取图混图），其它相机不受限。
            if (camIdx >= 0 && camIdx < _imageBusy.Length)
                Interlocked.Exchange(ref _imageBusy[camIdx], 1);
            SetState($"点位{stationNo} 触发 {camLabel} 拍照", $"Point {stationNo}: {camLabel} shooting");
            LogHelper.Info($"***************************流程状态：点位{stationNo} 触发 {camLabel} 拍照（窗口{windowIndex}）*******************************");

            // 触发+取图+归档+显示 全部在后台线程；握手结果只回写本拍自己的 ShotState
            System.Threading.Tasks.Task.Run(() => DoCameraShot(shot, camIdx, stationNo, windowIndex));
        }

        /// <summary>某台相机（按列表下标）的上一拍照片管线是否仍在后台收尾（V3.0.12）。</summary>
        private bool IsImageBusy(int camIdx)
        {
            return _imageBusy != null && camIdx >= 0 && camIdx < _imageBusy.Length
                && Volatile.Read(ref _imageBusy[camIdx]) != 0;
        }

        /// <summary>是否有任意相机的上一拍照片管线仍在后台收尾（V3.0.12，新件扫码请求的受理门）。</summary>
        private bool AnyImageBusy()
        {
            if (_imageBusy == null) return false;
            for (int i = 0; i < _imageBusy.Length; i++)
            {
                if (Volatile.Read(ref _imageBusy[i]) != 0) return true;
            }
            return false;
        }

        /// <summary>「距写结果 Xms」日志文案（V3.0.12：从 ShotState 的 Interlocked 写时刻算）。</summary>
        private static string SinceWriteText(ShotState shot)
        {
            long ticks = shot != null ? Interlocked.Read(ref shot.ResultWriteTicks) : 0;
            if (ticks <= 0) return "结果未写";
            var wrote = new DateTime(ticks, DateTimeKind.Utc);
            return $"{(int)Math.Max(0, (DateTime.UtcNow - wrote).TotalMilliseconds)}ms(距写结果)";
        }

        /// <summary>相机显示名（日志/状态用）：有名称显名称、无名称优先 CameraId 真编号、
        /// 其次"相机N"（V2.13.4）；index 越界兜底"相机N"。</summary>
        private string CameraLabel(int camIdx)
        {
            if (camIdx >= 0 && camIdx < _cameraCfgs.Count && _cameraCfgs[camIdx] != null)
            {
                var cfg = _cameraCfgs[camIdx];
                if (!string.IsNullOrWhiteSpace(cfg.Name)) return cfg.Name.Trim();
                if (cfg.CameraId > 0) return $"相机{cfg.CameraId}";
            }
            return $"相机{camIdx + 1}";
        }

        /// <summary>取某台相机的"身份ID"（V2.13.4 统一）：有 CameraId（>0）用真编号，
        /// 否则回退"列表位置+1"（旧配置/新相机未填编号时保证唯一可反查）。所有按相机定位
        /// 的键（_activeCh、窗口映射反查、编辑点位候选）都必须走这里，保证两端一致。</summary>
        private int CameraIdFor(CameraConfig cfg, int camIdx)
        {
            if (cfg != null && cfg.CameraId > 0) return cfg.CameraId;
            return camIdx + 1;
        }

        /// <summary>按相机ID反查相机在列表里的下标（0 起）；找不到返回 -1。
        /// 【V2.13.4】相机ID是身份键，列表顺序自由；PLC 请求/窗口映射都按相机ID定位相机，
        /// 只有"取配置/服务实例"才需要这个下标。</summary>
        private int IndexOfCamera(int cameraId)
        {
            if (cameraId <= 0 || _cameraCfgs == null) return -1;
            for (int i = 0; i < _cameraCfgs.Count; i++)
            {
                if (_cameraCfgs[i] != null && CameraIdFor(_cameraCfgs[i], i) == cameraId)
                    return i;
            }
            return -1;
        }

        /// <summary>相机通道推进：拍照完成出结果 → 写 PLC 结果 → 等 PLC 复位请求 → 复位结果。
        /// 三拍对结果 1/2/3 一视同仁（PLC 读到 3 也必须复位请求，否则通道永不释放，见 §5.3）。
        /// 【V2.13.4】_activeCh 存相机ID，先反查该相机在列表的位置（取配置/服务实例）。
        /// 【V3.0.12 通道释放只看握手，不再等拍照 Task 完全收尾】：
        ///   判定即写后 PLC 读走结果 → 复位请求 → 发下一拍；旧实现通道释放还要求 `_taskDone`
        ///   （FTP 取图+归档 3~5s，最坏 ImageWaitMs=10s），这期间连【另一台相机】的请求都读不到。
        ///   现场上相机末点拍完等图时，PLC 发来的下相机点位1（14 号窗口）请求会被挡在门外（潜在窗口，
        ///   若 PLC 等待超时/撤回就丢失；2026-12-24 现场日志实证该次为主机空闲、PLC 晚发 40003=1）。
        ///   且该点位缺账会让整件凑不齐 → MES 要等下一件开始/手动/5分钟兜底才结算上一件。
        ///   现在：拿到"PLC 已读走本拍结果"的回执（_resultCleared）或观察到点位推进（_reqAdvancedSeen）
        ///   就释放通道，下一拍（含跨相机）立即可受理；同相机并发取图/删源的防线改由 _imageBusy
        ///   （PollNewRequest 同相机挂起）承担——与旧行为在"同相机串行"上等价，但不再互相阻塞。
        /// </summary>
        private void StepCameraChannel()
        {
            int camIdx = IndexOfCamera(_activeCh);   // 相机ID → 相机列表下标（_activeCh=相机ID）
            var cfg = (camIdx >= 0 && camIdx < _cameraCfgs.Count) ? _cameraCfgs[camIdx] : null;
            ShotState shot = _shot;
            if (cfg == null || shot == null)
            {
                // 相机ID对不上任何配置（配置被改/相机被删）或握手状态缺失：复位通道，避免卡死
                int badCh = _activeCh;
                _activeCh = ChNone;
                _chStep = 0;
                _shot = null;
                _reqResetSeen = false;
                _resultCleared = false;
                _reqAdvancedSeen = false;
                LogHelper.Warn($"相机ID={badCh} 找不到配置/握手状态，相机通道已复位");
                return;
            }
            int pendStation = shot.StationNo;

            if (_chStep == 1)
            {
                // 步骤1：判定已出结果（1=OK / 2=NG）→ 写本相机通道的结果寄存器。
                // 【V2.13.7 判定即写】Task 里判定（T2）一返回就 WriteCameraResult 立即落 PLC，
                // 不等取图/归档（图是异步补的）。这里由轮询线程兜底再写一次（幂等，值不变）：
                // 万一 Task 提前写失败，这里补上；写完后进 step2 等 PLC 复位请求。
                // 【V3.0.17】skip(3) 分支已在 BeginCameraChannel 受理当拍直接写完并置 _chStep=2，
                // 不再经过这里（省掉每禁用点位 100ms 的一拍等待）。
                int code = shot.ChanResult;
                if (code >= 0)
                {
                    shot.ChanResult = -1;
                    _plc.WriteCameraResult(cfg, code);
                    Interlocked.Exchange(ref shot.ResultWriteTicks, DateTime.UtcNow.Ticks);   // V2.14.43：记写结果时刻（排查日志）
                    // V3.0.22 协议审计：结果已写、PLC 仍持请求 → 判定"待复位"（旁路，不改节拍）
                    ProtocolAudit.AuditHandshake(ProtocolAudit.ChannelCamera, 1, code, "相机握手（结果已写）");
                    _chStep = 2;
                    SetState($"点位{pendStation} 已上报结果({code})，等待 PLC 复位请求", $"Point {pendStation} result({code}) sent, waiting for PLC reset");
                    LogHelper.Info($"相机[{CameraLabel(camIdx)}] 点位{pendStation} step1 兜底补写结果({code})到 D{cfg.PlcResultAddress}");
                }
                return;
            }

            // 步骤2：等 PLC 把请求寄存器复位为 0 → 复位结果寄存器，通道完成。
            // 【V2.14.41 复位确认改"边沿记忆 + 点位推进"，根治"PLC 轮询改快后拿不到结果"】
            //   根因：三拍握手的"复位请求=0"是【即逝中间态】——PLC 读到结果≠0 后写 0 复位请求、
            //   随即立刻写下一拍的新请求（新点位≠0）。PLC 扫描周期（轮询时间）越短，"0"保持窗口
            //   越窄；旧判定"当前读到请求==0"在按 PollMs(100ms) 轮询时几乎必被错过（下一拍已写入）。
            //   修复：
            //    ① 边沿记忆 _reqResetSeen：一旦观察到请求==0 就永久记下——"PLC 把请求写 0"本身就是
            //       "已读走本拍结果"的回执，观察过一次即长期可信，不再要求"当前值恰好为 0"；
            //    ② 点位推进兜底：请求变成【另一个点位】（still > 0 且 != 本拍点位）→ PLC 必然已：
            //       读过本拍结果 → 复位请求=0 → 进入下一拍并写入新请求，期间复位【确实发生过】→
            //       同样视为已复位；still==0 或 still==本拍点位（同点位连拍）时继续等真实复位——PLC
            //       可能还没读走本拍结果，此时绝不清零，防"把 PLC 没读的结果清掉"（V2.12.5 丢结果红线）。
            // 【V2.14.42 结果尽早清零，根治"OK 正常、NG 收不到"（残留窗口）】
            //   旧实现要等 _taskDone（FTP 取图+归档 3~5s）才清 0 —— 结果寄存器存在 3~5s 残留窗口，
            //   PLC 快轮询时下一拍请求来得早（<1s），读到上一拍残留值把它当本拍结果消费，本拍真实
            //   判定（尤其 NG）写进来时 PLC 已推进、再也不会读。修复：拿到复位回执（_reqResetSeen）
            //   就【立即】写 0、_resultCleared=true，残留窗口缩到 ~100ms；结果只清一次。
            // ── V2.14.43 排查日志：请求值变化探针 ──
            // step2 每 100ms 轮询一次读请求寄存器，仅当"值变化"时打一条（含"距写结果 Xms"），
            // 用来看清三步"判定即写 → 请求复位(0) → 清结果"的实际时间跨度。
            bool resetOkV = _plc.ReadCameraRequest(cfg, out int still);
            if (resetOkV && still != _lastStepReqVal)
            {
                _lastStepReqVal = still;
                LogHelper.Info($"相机[{CameraLabel(camIdx)}] 点位{pendStation} step2 请求值变化: {still}（{SinceWriteText(shot)}）");
            }
            // 【V2.14.44 保护版·复位确认拆两档】
            //  ① _reqResetSeen（真回执）：PLC 把请求写成 0 = 已读走本拍结果的硬证据 → 允许立即清 0；
            //  ② _reqAdvancedSeen（推断）：请求推进到别的点位 = 大概率已读走 → 只用作通道释放兜底，
            //     不参与立即清 0（防"PLC 先推进、后读走"却被误判断、抢在 PLC 读之前把 1/2 清掉）。
            if (!_reqResetSeen && resetOkV && still == 0)
            {
                _reqResetSeen = true;   // ① 真复位回执：PLC 已把请求复位为 0（边沿记忆，永久可信）
            }
            if (!_reqAdvancedSeen && resetOkV && still > 0 && still != pendStation)
            {
                _reqAdvancedSeen = true; // ② 请求已推进到另一点位：推断 PLC 已读走本拍结果并进入下一拍
            }
            // 【V2.14.44 保护版·立即清 0 收紧】只认"真回执 _reqResetSeen"才立即清 0（V2.14.42 优化保留）；
            // "推断 _reqAdvancedSeen"不再触发清 0——宁可让值多留一阵，也绝不在 PLC 读走之前抢清。
            if (_reqResetSeen && !_resultCleared)
            {
                LogHelper.Info($"相机[{CameraLabel(camIdx)}] 点位{pendStation} PLC 已读走本拍结果，立即清结果 D{cfg.PlcResultAddress}=0（{SinceWriteText(shot)}）");
                _plc.WriteCameraResult(cfg, 0);   // V2.14.42：本拍结果已被 PLC 读走 → 立即清 0 杜绝残留误读
                _resultCleared = true;
            }
            // 通道释放（V3.0.12）：握手完成（结果已清 0 或 观察到位点推进）即释放，不再等 _taskDone。
            // 走"推断"放行时结果寄存器残留由下一拍 BeginCameraChannel 清 0；本拍照片管线仍在后台
            // 收尾无妨——同相机下一请求会被 _imageBusy 挂起，直到本拍 Task finally 清 0 才受理。
            if (_resultCleared || _reqAdvancedSeen)
            {
                LogHelper.Info($"相机[{CameraLabel(camIdx)}] 点位{pendStation} 通道释放（复位完成），等待 PLC 请求"
                    + (shot.TaskDone
                        ? ""
                        : "（本拍取图/归档仍在后台收尾：同相机下一请求待其完成才受理，其它相机可立即受理）"));
                _activeCh = ChNone;
                _chStep = 0;
                _shot = null;
                _reqResetSeen = false;      // 通道释放：下一轮 BeginCameraChannel 重新初始化各标志
                _resultCleared = false;
                _reqAdvancedSeen = false;   // V2.14.44：随通道一起复位
                SetState("等待 PLC 请求", "Waiting for PLC request");
            }
        }

        /// <summary>
        /// 单相机单点位拍照全流程（后台 Task 内执行）：
        /// 切程序(如配置) → 触发+读判定 → 取图(轮询 FTP 扫目录 / TCP BR) → 归档 → 显示 → 回结果。
        /// 任何失败都收敛为结果 2（NG），绝不抛异常（防止结果永远不落）。
        /// V3.0.12：新增 shot 参数 = 本拍自己的握手状态（Task 只改它，通道释放后下一拍会用新对象）。
        /// </summary>
        private void DoCameraShot(ShotState shot, int camIdx, int stationNo, int windowIndex)
        {
            var cfg = _cameraCfgs[camIdx];
            var cam = _cameras[camIdx];
            int code = 2;                 // 默认 NG，成功路径改 1
            // 【V3.0.7 件轨迹】本拍属于哪一件的快照。为什么需要：
            //   判定即写之后 PLC 就能读走结果并发下一拍，取图/归档（FTP 3~5s）可能拖到"下一件
            //   扫码请求已经来了"还没收尾——那时 _pieceSeq 已被新件自增，finally 若直接记进账本，
            //   会把上一件的遗留拍记成新件的进度（件号与分母都被污染）。故在 Task 启动时快照，
            //   finally 里与当前件号比对：不一致=上一件遗留，只打一条说明、不记入当前件账本。
            int pieceSeqAtStart = _pieceSeq;
            // 【V3.0.11 开拍 SN 快照】本拍取图/归档/窗口显示全部用这一个局部快照，不再在 Task 里多次读
            // LatestSerialNumber：FTP 取图+归档要 3~5s，期间若人工补录/其它路径改了 LatestSerialNumber，
            // 同一件的图片目录、窗口卡片 SN 会与 S7/报表不一致（虽然 SetManualSerial 已限制检测中拒绝，
            // 这里再加一道结构性保证，避免未来新增调用点把串号风险带回来）。
            string serialAtShot = LatestSerialNumber ?? "";
            // 【V2.14.40 失败收口写 NG 标志】本 Task 是否已把"真实/最终判定"写进 PLC 结果寄存器。
            // 判定即写（成功路径）执行后置 true；finally 里检查它——若为 false 说明本拍走了失败
            // return 路径（OF/PW/T2 失败、换代放弃、异常），由 finally 统一补写一次 NG(2) 收口，
            // 保证 PLC 在任何失败路径下都能读到 ≠0 结果并复位请求（防"结果保持 0 → PLC 不复位 →
            // 新协调器对同一请求重复触发"）。
            bool plcResultWritten = false;
            string archived = null;
            string resultText = "";
            // 显示用内存缩略图（V2.13.2 显示提速）：FTP 模式下 jpeg 一到位就提前从源文件加载，
            // 随显示事件带给 UI——显示不再等"jpeg+iv4p 归档复制 + 删源"全部完成。null=未加载/失败。
            Image preview = null;
            // 存图点位号（V2.12.1 定稿）：统一用【相机点位号】stationNo 进文件名 {点位}——
            // 点位由相机点位表唯一决定，上下相机点位号各自从 1 起会重复（如上相机 1~20、下相机 1~4），
            // 同名文件靠 ImageStore 的目录 {相机} 层按相机隔开（见 ImageStore 类注释），不再用全局窗口编号。
            // windowIndex 仅用于"显示窗口定位 / 窗口是否启用（跳过）"判定。
            int storeStation = stationNo;
            // 【V2.18.2 本地报表】本拍程序号与耗时提到方法级：finally 记点位明细要用。
            // programNo：-1=未切换（OF/PW 失败或映射未命中），报表里能看出"这拍没切成功"。
            int programNo = -1;
            var shotSw = Stopwatch.StartNew();
            // 相机名（存图目录 {相机} 层 / 日志归属用；配置名空时优先 CameraId 真编号、其次"相机N"）
            string camName = string.IsNullOrWhiteSpace(cfg.Name)
                ? (cfg.CameraId > 0 ? $"相机{cfg.CameraId}" : $"相机{camIdx + 1}")
                : cfg.Name.Trim();
            try
            {
                // 【V2.14.40 失败收口写 NG 的设计说明（入口不再抢先写 2）】
                // 早期方案在 try 入口先 `WriteCameraResult(cfg, 2)` 兜底：本意是想覆盖所有失败 return
                // 路径（OF/PW/T2 失败、换代放弃），但这是【严重错误】——PL C 是主站、周期轮询结果
                // 寄存器、读到 ≠0 即视为本拍处理完成并复位请求（docs §5.3 ⑦）。每次正常拍照在入口
                // 就写 2，相机 T2 判定（几百 ms~数秒）进行中 PLC 就可能读到这个"中间态 2"，把 OK 件
                // 误判 NG、复位请求进入下一工位，身后判定的覆盖写 PLC 早不看了。正常拍一件 NG 一件。
                //
                // 正确做法：不在入口写，而在【失败 return 路径统一收口写 NG】。本方法所有正常成功
                // 路径都会走到"判定即写"（_plc.WriteCameraResult(cfg, isOk?1:2)，见下方），写完置
                // plcResultWritten=true；异常/失败/换代放弃路径 return 前不经判定即写，finally 检测
                // plcResultWritten=false 补写一次 NG(2) 收口。效果：
                //   ① 正常成功：PLC 只在判定完成后读到 1/2 最终值，绝无中间态；② 任何失败路径
                //      （含换代 _disposed）PLC 都能读到 NG 复位请求，不会"结果保持 0 → 永不复位 →
                //      新协调器对同一请求重复触发"（这正是 V2.14.40 要修的根因）；③ finally 收口
                //      不检查 _disposed（换代后 _plc 是 MainForm 复用的同一实例、仍可写），旧 Task
                //      失败时 PLC 才有结果可读；"写脏新协调器结果"的风险由 _startDrainMs 动态磨合期
                //      兜住（新协调器不会在旧 Task 完成前认领同一请求寄存器）。
                if (_disposed)
                {
                    LogHelper.Info($"协调器已换代（在途 Task 放弃触发，结果将由 finally 收口写 NG）：相机[{camName}] 点位{stationNo}");
                    return;
                }
                // ① 触发前的输出格式 + 程序切换（V1.12.18/V1.12.25）：
                //    OutputFormat 非空才发（OF,nn），失败即中止；程序号由"点位→程序号"映射表决定，
                //    命中才切（PW,nnn），未命中保持相机当前程序。程序没切对就触发会对应错点位，宁可不拍。
                if (!string.IsNullOrWhiteSpace(cfg.OutputFormat)
                    && !cam.SetOutputFormat(cfg.OutputFormat))
                {
                    code = 2;
                    LogHelper.Warn($"相机[{camName}] 点位{stationNo} 设置判定输出格式失败（OF,{cfg.OutputFormat.Trim()}）");
                    ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} 设置输出格式失败");
                    return;
                }
                programNo = ResolveProgramForStation(cfg, stationNo);
                if (programNo >= 0 && !cam.SwitchProgram(programNo))
                {
                    code = 2;
                    LogHelper.Warn($"相机[{camName}] 点位{stationNo} 切换程序失败（PW,{programNo:D3}）");
                    ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} 切换程序失败");
                    return;
                }

                // ② 触发 + 读判定
                // 【V2.14.36 换代守卫 2 号】发出 T2/T1 前的最后一道闸：若协调器已换代
                // （切型号/热更），即使前面 OF/PW 已执行，也绝不让这颗 T2 发出去——
                // 一旦发出相机就真的拍了，新协调器对同一请求的 T2 会造成重复拍照。
                // 【V2.14.40 收敛竞态窗口】本检查与下方 cam.TriggerAndRead/SendTrigger 内部的
                // stillAlive 检查互补：这里是"早检查"（OF/PW 之后、TriggerAndRead 调用前），
                // stillAlive 是"晚检查"（EnsureConnected 之后、T2 字节进 TCP 流之前最后一刻）。
                // 两道检查之间仍有微小窗口（volatile 读非原子），但窗口已小到可忽略；彻底根治
                // 需 CancellationToken（改动量大，当前未实施，见 TriggerAndRead 注释）。
                if (_disposed)
                {
                    LogHelper.Info($"协调器已换代（触发前放弃）：相机[{camName}] 点位{stationNo}");
                    return;
                }
                bool triggerOk;
                bool isOk;
                if (cfg.ReadResultFromCamera)
                {
                    // V2.14.40：传 stillAlive 回调，TriggerAndRead 在 EnsureConnected 之后、发 T2 之前
                    // 最后一刻再检查一次 _disposed，收敛"早检查通过 → 协调器被 Dispose → T2 发出"的窗口
                    var outcome = cam.TriggerAndRead(() => !_disposed);
                    triggerOk = outcome.Succeeded;
                    isOk = outcome.IsOk;
                    resultText = outcome.ResultText ?? "";
                    if (!triggerOk)
                    {
                        LogHelper.Warn($"相机[{camName}] 点位{stationNo} 触发/读判定失败：{outcome.Detail}");
                        ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} 触发/读判定失败");
                        return;
                    }
                    LogHelper.Info($"相机[{camName}] 点位{stationNo} 判定：{(isOk ? "OK" : "NG")} 结果={resultText}");
                    if (!isOk)
                        ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} 判定 NG，结果={resultText}");
                }
                else
                {
                    // 退化模式：只 T1 触发，判定不详，图到即记 OK（现场临时用）
                    // V2.14.40：同样传 stillAlive 回调，收敛 T1 路径的竞态窗口
                    triggerOk = cam.SendTrigger(() => !_disposed);
                    isOk = true;
                    if (!triggerOk)
                    {
                        LogHelper.Warn($"相机[{camName}] 点位{stationNo} 触发失败");
                        ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} 触发失败");
                        return;
                    }
                }

                // ⭐【V2.13.7 判定即写】判定（T2 的 RT 响应 / 退化 T1）此刻已返回，PLC 要的就是这个
                // OK/NG 结论——立即落 PLC 结果并回传状态机，不再等"取图→归档→删源"（那可能 0.5~2s）。
                //  ・code 提前按判定定死（原来在取图后才 code=isOk?1:2），后续取图/归档失败【不回退】
                //    结果：图中途没到只影响窗口显示/存图，PLC 仍按相机判定收结果（图缺失有日志+警告）。
                //  ・_plc.WriteCameraResult 内部有锁，与轮询线程 step1 的兜底写同名幂等、安全并发。
                //  ・通道释放不依赖这次写（见 StepCameraChannel 的 _resultCleared 闸门），不会并发混图
                //    （V3.0.12 起同相机并发由 _imageBusy 串行把关，见 PollNewRequest）。
                code = isOk ? 1 : 2;
                shot.ChanResult = code;
                _plc.WriteCameraResult(cfg, code);
                Interlocked.Exchange(ref shot.ResultWriteTicks, DateTime.UtcNow.Ticks);   // V2.14.43：记写结果时刻（排查日志）
                // 【V2.18.0 S7-300 中转】把本件判定（OK=1 / NG=2，与汇川结果寄存器同一编码）
                // 交给 S7 中转服务：它只在内存里记最新值，后台线程按周期写 S7-300 的 DB1 → MES 读。
                // 与上面写汇川 PLC 是两条互不影响的通路（S7 慢/断网都不影响汇川握手节拍）。
                // 放在判定即写之后：这是"本件结论已定"的唯一时刻，与写汇川结果同一处收口，避免漏发。
                // 【V2.18.5】必须带"相机ID + 点位号"：Aggregate 模式靠它去重（PLC 重发同一请求
                // 不会重复计数）并按名字报缺点位，只传 code 会被拒绝（见 S7RelayService.SetResult）。
                try { _s7?.SetResult(code, CameraIdFor(cfg, camIdx), stationNo); }
                catch (Exception ex) { LogHelper.Warn("S7 中转更新判定失败（不影响汇川流程）：" + ex.Message); }
                // 【V2.14.40 失败收口】判定即写成功 = 真实结果已落 PLC，finally 不再补写兜底 NG。
                plcResultWritten = true;
                // V2.14.43 排查日志：写后立即【读回自校验】——确认值真的落进 DataStore 结果寄存器。
                // 若读回≠写入值（地址越界/DataStore 异常），PLC 必然读不到，先把这条排除掉。
                ushort echoVal = 0;
                bool echoOk = cfg.PlcResultAddress > 0
                    && _plc.ReadRegister((ushort)cfg.PlcResultAddress, out echoVal);
                LogHelper.Info($"相机[{camName}] 点位{stationNo} 判定即写已落 PLC：{(isOk ? "OK(1)" : "NG(2)")}"
                    + (echoOk
                        ? $"（读回 D{cfg.PlcResultAddress}={echoVal}，写读{(code == echoVal ? "一致" : "不一致")}）"
                        : $"（读回校验失败 D{cfg.PlcResultAddress}）"));

                // ③ 取图 + 归档（Ftp：轮询取图目录拿最新对；Tcp：BR 同步读回）——纯异步补充材料，
                //  只影响窗口显示与存图，不参与 PLC 结果（结果已在②末尾写掉）
                // 【V2.14.36 换代守卫 3 号】判定即写【保留】——刚把结论落 PLC 了，PLC 能读到结果
                // 并复位请求，新协调器磨合期满后读到"请求已复位"就不会重复触发（这是防二次触发的
                // 另一半关键）。但本协调器已换代，之后"取图/归档/删源/显示"全部跳过：这些动作
                // 归新一代协调器管，旧 Task 去做反而会与新 Task 并发取图、互相删 FTP 源文件、把
                // 图发到已重建的窗口矩阵上。宁可这半拍无存档图，也不让两代并发捣乱。
                if (_disposed)
                {
                    LogHelper.Info($"协调器已换代（跳过取图/归档/显示，结果已落 PLC）：相机[{camName}] 点位{stationNo}"
                        + $"　判定={(isOk ? "OK" : "NG")}");
                    return;
                }
                bool hasImage = false;
                if (IsTcpImage(cfg))
                {
                    var img = cam.ReadImage();
                    if (img.Succeeded && img.ImageData != null)
                    {
                        archived = _imageStore.SaveImageBytes(img.ImageData, storeStation, isOk, serialAtShot, camName);
                        hasImage = archived != null;
                        if (!hasImage)
                            LogHelper.Warn($"相机[{camName}] 点位{stationNo} 图像归档失败（TCP 取图）");
                    }
                    else
                    {
                        LogHelper.Warn($"相机[{camName}] 点位{stationNo} TCP 取图失败：" + img.Detail);
                        ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} TCP 取图失败");
                    }
                }
                else
                {
                    // FTP：触发时刻记下，轮询扫该相机取图目录找"本次新图"（修改时间不早于触发时刻），
                    // 与功能测试窗体一致避免刚触发就扫到旧图；超时兜底取最新一对。
                    DateTime triggerUtc = DateTime.UtcNow;
                    string iv4p;
                    string jpeg = WaitForFtpImage(cfg, triggerUtc, out iv4p, out int jpegWaitMs);
                    if (string.IsNullOrEmpty(jpeg))
                    {
                        LogHelper.Warn($"相机[{camName}] 点位{stationNo} FTP 取图目录未找到新图");
                        ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} FTP 取图目录未找到新图");
                        return;
                    }
                    // 【V2.13.2 显示提速 + V2.14.39 显示不等归档】jpeg 一到位立刻加载内存缩略图并
                    // 【立即抛显示事件】（不等 iv4p、不等归档复制）——UI 毫秒级出图，现场画面不被
                    // iv4p 迟到的等待拖住（显示要的是 jpeg、不是 iv4p）。
                    // 【V2.14.49 半截文件防丢图（后台补发，不阻塞节拍）】jpeg 由 ImageStore 的
                    // FileSystemWatcher Created 事件唤来，而 Created 在"文件创建"瞬间触发、相机推图
                    // 是"先建文件再写入"——事件到达时文件可能仍半截，GDI+ 解码失败（preview=null）。
                    // 此时【不在这里阻塞等待】——同步 Sleep 会拖慢照片管线收尾（同相机下一请求要等它）
                    // 受理，影响节拍。改为：显示事件照抛（UI 计数/徽标不受影响，窗口先空图）→ 归档 →
                    // 归档成功后由后台 Task 读【完整归档副本】解码并补发（见 archived 之后的补发段）：
                    // 归档发生在"补等 iv4p 之后"，jpeg 此时已写完，副本完整可靠；补发在后台线程、
                    // 与协调器节拍完全解耦。正常情况（文件完整）preview 非 null，不走补发。
                    preview = ProductionCoordinator.LoadThumbnailSafe(jpeg);
                    int ftpSeq = Interlocked.Increment(ref _seqNo);   // V3.0.12：跨相机并发 Task 用原子自增
                    var ftpData = new WindowData
                    {
                        SeqNo = ftpSeq,
                        IsOk = isOk,
                        ImagePath = jpeg,            // 回退显示用源 jpeg 路径（归档前源尚在）
                        PreviewImage = preview,
                        CapturedAt = DateTime.Now,
                        SerialNumber = serialAtShot,
                        ResultText = resultText,
                        StationNo = stationNo
                    };
                    InspectionFinished?.Invoke(ftpData, windowIndex);
                    // 归档（显示之后做，尽力成对）：补等 iv4p 同主名文件（相机推图通常 jpeg 先到、
                    // iv4p 紧随其后几十~几百 ms），攒齐才 SaveImageFilePair 双格式一起归档——
                    // 显示已出图不受影响，只保证归档副本成对、不丢 iv4p 复盘文件。
                    // 【窗口=剩余预算】现场相机触发后 3~5s 图才推到 FTP 目录，等 jpeg 已耗时不短；
                    // 补等窗口用"整体预算（ImageWaitMs，默认10s）的剩余部分"，保证 jpeg+iv4p 合计
                    // 不超预算，iv4p 与 jpeg 享有同等等待配额，不被固定 1.5s 短窗砍掉。
                    if (string.IsNullOrEmpty(iv4p))
                    {
                        int ivpWaitMs = Math.Max(2000, cfg.ImageWaitMs) - jpegWaitMs;
                        iv4p = WaitForPairIvp(camIdx, jpeg, ivpWaitMs);
                    }
                    archived = _imageStore.SaveImageFilePair(jpeg, iv4p, storeStation, isOk, serialAtShot, camName);
                    if (archived != null)
                    {
                        // 归档成功 → 删除 FTP 源文件（"处理即删"，防同点位新旧图混淆）；删失败不阻断。
                        // 注意：preview 已提前发给 UI（内存副本），删源不影响显示。
                        ImageStore.DeleteSourceFile(jpeg, $"相机[{camName}] 点位{stationNo}");
                        ImageStore.DeleteSourceFile(iv4p, $"相机[{camName}] 点位{stationNo}");
                    }
                    else
                    {
                        LogHelper.Warn($"相机[{camName}] 点位{stationNo} 图像归档失败（FTP 取图，显示已出图）");
                    }
                    LogHelper.Info($"点位{stationNo} 检测完成：{(isOk ? "OK" : "NG")} → {archived}（窗口{windowIndex}）");
                    // 【V2.14.49 后台补发：预览图加载失败（jpeg 半截）时，归档成功后后台读完整归档副本
                    // 解码并补发给 UI】不阻塞协调器 Task——照片管线/握手/节拍全部照常（V3.0.12 起通道
                    // 释放不依赖 Task 收尾）；只在该窗口"首次预览解码失败"这一异常时刻触发（正常 preview 非 null 跳过）。
                    // 读的是归档副本（补等 iv4p 之后才归档，jpeg 已写完、完整），比回退读"会被删除的
                    // FTP 源文件"可靠得多。
                    if (preview == null && archived != null && !_disposed)
                    {
                        LogHelper.Warn($"相机[{camName}] 点位{stationNo} 预览图加载失败（jpeg 半截），归档后后台补发显示");
                        var lateHandler = DisplayImageAvailable;
                        int lateWin = windowIndex;
                        bool lateOk = isOk;
                        string latePath = archived;
                        int lateSeq = ftpData.SeqNo;   // V3.0.5：本拍序号，UI 侧据此丢弃"旧拍晚到"的图
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            Image lateThumb = ProductionCoordinator.LoadThumbnailSafe(latePath);
                            if (lateThumb == null)
                            {
                                LogHelper.Warn($"相机[{camName}] 点位{stationNo} 归档副本解码失败，该窗口将无图");
                                return;
                            }
                            if (_disposed || lateHandler == null)
                            {
                                lateThumb.Dispose();   // 协调器已换代 / 无订阅者：不显示，立即释放防句柄泄漏
                                return;
                            }
                            try
                            {
                                lateHandler(lateWin, lateThumb, lateOk, lateSeq);
                                // V3.0.5：补发成功留痕。此前成功不写日志，现场出现"某窗口无图"时
                                // 无法区分"没补发"与"补发了但被 UI 覆盖"（这次排查就是卡在这里）。
                                LogHelper.Info($"相机[{camName}] 点位{stationNo} 归档图已补发显示（窗口{windowIndex}）");
                            }
                            catch { lateThumb.Dispose(); }   // 接收方异常（关窗等）：释放防句柄泄漏
                        });
                    }
                    return; // FTP 分支已"显示先行"并就地收尾，不再走下方 TCP 的 hasImage/显示段
                }
                if (!hasImage)
                {
                    preview?.Dispose(); // TCP 归档失败：提前加载的预览图没被显示事件带走，立即释放防句柄泄漏
                    // 无图 → 结果已在"判定即写"阶段落 PLC（1/2），这里直接返回不改变结果：
                    // code 保持判定值（isOk?1:2），finally 落 ShotState 与已写值一致（幂等）。
                    return;
                }

                // ④ 显示 + 计数（抛给 UI 线程刷新对应窗口）——TCP 分支（内存写图，取样/归档/显示
                // 一气呵成极快）在归档完成后统一走到这里；FTP 分支已在上面"显示先行、归档后做"
                // 提前显示并 return，不走本段。
                int tcpSeq = Interlocked.Increment(ref _seqNo);   // V3.0.12：跨相机并发 Task 用原子自增
                var data = new WindowData
                {
                    SeqNo = tcpSeq,
                    IsOk = isOk,
                    ImagePath = archived,
                    PreviewImage = preview,
                    CapturedAt = DateTime.Now,
                    SerialNumber = serialAtShot,
                    ResultText = resultText,
                    StationNo = stationNo
                };
                InspectionFinished?.Invoke(data, windowIndex);
                LogHelper.Info($"点位{stationNo} 检测完成：{(isOk ? "OK" : "NG")} → {archived}（窗口{windowIndex}）");
            }
            catch (Exception ex)
            {
                LogHelper.Error($"相机[{camName}] 点位{stationNo} 拍照异常", ex);
                ErrorRaised?.Invoke($"相机[{camName}] 点位{stationNo} 拍照异常：" + ex.Message);
            }
            finally
            {
                // 【V2.14.40 失败收口写 NG】正常成功路径判定即写已置 plcResultWritten=true，这里跳过；
                // 任何失败路径（OF/PW/T2 失败、异常、换代 _disposed 放弃、取图失败 return）都没有走到
                // 判定即写，plcResultWritten 仍为 false → 补写一次 NG(2) 收口，保证 PLC 在每个失败
                // 路径下都能读到 ≠0 结果并复位请求（防"结果保持 0 → PLC 永不复位 → 新协调器对同一
                // 请求重复触发"）。
                // 注意：这里【不检查 _disposed】——换代后 _plc 是 MainForm 复用的同一实例、仍可写，
                // 旧 Task 失败时 PLC 必须有结果可读，这正是 V2.14.40 要修的根因场景。
                // "写脏新协调器结果"的风险由 _startDrainMs 动态磨合期兜住（新协调器不会在旧 Task
                // 完成前认领同一请求寄存器）。写失败（如 _plc 也已 Dispose）只记 Error 不阻断。
                if (!plcResultWritten)
                {
                    // 【V3.0.7 件轨迹】补写成功也要有日志（旧代码只在写失败时记 Error，
                    // 成功的补写完全静默——排查"1 被 2 覆盖"时这是唯一能看到的痕迹）。
                    try
                    {
                        _plc.WriteCameraResult(cfg, 2);
                        LogHelper.Warn($"【件轨迹】#{pieceSeqAtStart} 相机[{camName}] 点位{stationNo} 本拍未走判定即写，"
                            + $"失败收口：补写 NG(2) 到 D{cfg.PlcResultAddress}");
                    }
                    catch (Exception ex) { LogHelper.Error($"相机[{camName}] 点位{stationNo} finally 兜底写 NG 失败", ex); }

                    // 【V2.18.5 S7 中转：失败点位按 NG 计入整件汇总】
                    // 现场语义"整件结果 = 所有相机点位的总结果"——一个点位没拍成就不能算 OK。
                    // 不报的话它永远凑不齐（只能等兜底结算），而且整件仍可能被判 OK（NG 优先只在
                    // "真的判出 NG"时生效），等于把失败点位藏掉。SetStationFailed 与"判定 NG"在
                    // MES 侧编码相同（2），但日志会区分"没拍成"和"判了不良"。
                    // ⚠️【必须检查 _disposed】与上面汇川兜底写不同：汇川那条不检查 _disposed 是为了
                    // 让 PLC 有结果可读、能复位请求；而 S7 这条是"往本件汇总里记账"——协调器换代后
                    // 新件可能已经 BeginPiece，旧件失败点位刚好也在新件应检清单里时，会把新件这个
                    // 还没拍的点位提前标成 NG → 新件整件误判 NG。换代就放弃记账（新协调器会重新拍）。
                    if (!_disposed)
                    {
                        try { _s7?.SetStationFailed(CameraIdFor(cfg, camIdx), stationNo); }
                        catch (Exception ex) { LogHelper.Warn("S7 中转记录失败点位失败（不影响汇川流程）：" + ex.Message); }
                    }
                }
                shot.ChanResult = code; // 兜底：与判定即写阶段已写出的 PLC 结果一致（幂等）；失败路径靠这里落 NG
                shot.TaskDone = true;   // V3.0.12：本拍拍照+取图+归档+显示全部收尾（诊断/日志用）

                // 【V2.18.2 本地报表：点位明细】任何路径（成功/失败/换代放弃/异常）都记一条，
                // 保证"报表明细条数 = 实际收到的拍照请求数"，排查时能看出"这个点位根本没拍成"。
                // 判定直接用 code（1=OK、其他按 NG），与写 PLC 的结果寄存器完全一致，不会两处口径打架。
                // 只入队（微秒级），写库在报表线程；异常吞掉绝不影响通道握手/释放。
                try
                {
                    _report?.AddStation(camIdx, camName, stationNo, programNo,
                        code == 1, (int)shotSw.ElapsedMilliseconds, archived);
                }
                catch (Exception ex)
                {
                    LogHelper.Warn($"本地报表记录点位失败（不影响生产流程）：相机[{camName}] 点位{stationNo} {ex.Message}");
                }

                // 【V3.0.7 件轨迹】本拍结果记进本件账本并打进度（纯日志，不参与任何判定）。
                // 为什么放在 finally 最末：成功/失败/换代放弃/异常四种路径都会到这里，
                // 保证"进度分母 = 应检点位数"能真的被凑满（失败点位也按 NG 记，不藏点）。
                // 必须在 shot.TaskDone 之后：本段只读 code/camName，不改任何握手状态。
                // 【件号守卫】本拍启动时的件号与"现在的件号"不一致 = 上一件的遗留拍（判定即写后
                //   PLC 就能读走结果发下一件，取图/归档可能拖到下一件开始之后）；这种只打说明、
                //   不记入当前件账本，否则会把旧拍算成新件进度、甚至提前打出"整件完成"。
                try
                {
                    if (pieceSeqAtStart == _pieceSeq)
                    {
                        bool pieceJustCompleted = LogPieceProgress(pieceSeqAtStart, camIdx, camName, stationNo, code);
                        if (pieceJustCompleted)
                        {
                            // V3.0.16：一轮做完（整件检测完成）→ 登记"把扫码结果 40004 清 0"，
                            // 由轮询线程下一拍在 FlushScanResultClearAfterPiece 里执行（40004 的所有
                            // 写入都收口在轮询线程，避免 Task 线程与轮询线程抢写）。
                            // V3.0.18：件号/归因/pending 整组在 _scanResultClearLock 内写入（原子登记，
                            // 消费方也在同锁内整组取快照），消除"读到 pending 后又冒出另一组登记"的竞态。
                            lock (_scanResultClearLock)
                            {
                                _scanResultClearPieceSeq = pieceSeqAtStart;
                                _scanResultClearCause = ScanClearCausePieceDone;
                                _scanResultClearPending = true;
                            }
                        }
                    }
                    else
                    {
                        LogHelper.Info($"【件轨迹】#{pieceSeqAtStart} 遗留拍收尾：相机[{camName}] 点位{stationNo}"
                            + $" → {DescribeCode(code)}（本拍属于上一件，当前已是 #{_pieceSeq}，不记入当前件进度）");
                    }
                }
                catch (Exception ex)
                {
                    LogHelper.Warn("件轨迹记账失败（不影响生产流程）：" + ex.Message);
                }

                // V3.0.12：本相机照片管线（取图/归档/显示）收尾完成 → 清忙标志；
                // 同相机下一请求由 PollNewRequest 挂起等待本标志，清 0 后下一拍轮询即可受理。
                try
                {
                    if (camIdx >= 0 && camIdx < _imageBusy.Length)
                        Interlocked.Exchange(ref _imageBusy[camIdx], 0);
                }
                catch { }
            }
        }

        /// <summary>
        /// 件轨迹记账 + 进度日志（V3.0.7，只记账+日志，绝不写 PLC）：把本拍结果写进
        /// <see cref="_pieceStationResults"/>，打一条"进度 X/N"，凑满应检集合时再打一条"整件检测完成"。
        ///
        /// 【为什么单独抽方法】finally 里既要区分"本件拍"与"上一件遗留拍"，又要让异常不影响
        /// 生产（外层 try/catch）；抽出来后 finally 只留一个 if/else，可读性好、也不容易在
        /// 以后改动时把"记账"和"握手收尾"混在一起。
        /// 【判据红线】整件完成 = **应检集合全部到齐**（与 S7 中转 IsPieceComplete 同口径），
        /// 绝不用"已收拍数 ≥ 应检数"数个数——PLC 若多发一个禁用点位（跳过写 3），数个数会提前凑满。
        /// 【线程】由拍照 Task 线程调用；内部只碰 _pieceLogLock 保护的两个集合、_pieceAnyNg 账本与只读字段。
        /// 【V3.0.16 返回值】返回 true = **本次调用刚好凑满整件（首次）**——调用方据此登记
        /// "整件检测完成 → 清 0 扫码结果 40004"（见 DoCameraShot finally / FlushScanResultClearAfterPiece）。
        /// 本方法体内仍然**绝不写任何 PLC 寄存器**（纯观测红线，㊲ 组源码切片断言守门）：
        /// 标志的登记由调用方做、真正的 40004 写入由轮询线程做。
        /// </summary>
        private bool LogPieceProgress(int pieceSeq, int camIdx, string camName, int stationNo, int code)
        {
            var cfg = (camIdx >= 0 && camIdx < _cameraCfgs.Count) ? _cameraCfgs[camIdx] : null;
            string statKey = new StationKey(cfg != null ? CameraIdFor(cfg, camIdx) : camIdx + 1, stationNo).ToString();
            int doneNow, expectedNow;
            string missing = null;      // 汇总前若还缺点位，把名字列出来（便于现场一眼看出漏哪拍）
            bool complete;
            bool justCompleted = false; // V3.0.16：本次调用刚凑满整件（首次）→ 返回给调用方登记清 0
            bool anyNg;
            lock (_pieceLogLock)
            {
                _pieceStationResults[statKey] = code;   // 同拍重发按 key 覆盖，不会重复计数
                // V3.0.18：非 OK 单调记入账本——字典按 key 覆盖会抹掉"曾经的 NG"（如先 NG 后重发 OK），
                // 汇总再遍历字典重算会误报 OK(1)；本标志只增不减，与整件判定"任一 NG 即 NG"一致。
                if (code != 1) _pieceAnyNg = true;
                doneNow = _pieceStationResults.Count;
                expectedNow = _pieceExpectedKeys.Count;
                if (expectedNow <= 0) expectedNow = CountActiveStations();  // 极端兜底
                // 【V3.0.7 加固】应检集合为空（BeginScanChannel 没来得及填）时**不算完成**：
                //   旧写法只判 expectedNow>0，此时空集合遍历不产生缺失 → 会立刻打出
                //   "整件检测完成 21/21"，把现场判断彻底带偏。补上"至少要收到过一拍"。
                complete = expectedNow > 0 && doneNow > 0;
                if (complete)
                {
                    foreach (var expectKey in _pieceExpectedKeys)
                    {
                        if (_pieceStationResults.ContainsKey(expectKey)) continue;
                        complete = false;
                        missing = missing == null ? expectKey : missing + "、" + expectKey;
                    }
                }
                // 整件凑满（首次）：判定/置位/定 NG 都在锁内一次完成——两相机并发 Task 同时收尾时
                // 只有一个调用方能拿到 justCompleted=true（旧写法在锁外判 _pieceSummaryLogged 有竞争）。
                if (complete && !_pieceSummaryLogged)
                {
                    _pieceSummaryLogged = true;
                    justCompleted = true;
                }
                anyNg = _pieceAnyNg;   // V3.0.18：直接取单调账本快照（同锁内读取，与记账原子一致）
            }
            LogHelper.Info($"【件轨迹】#{pieceSeq} 点位进度 {Math.Min(doneNow, expectedNow)}/{expectedNow}："
                + $"相机[{camName}] 点位{stationNo} → {DescribeCode(code)}");

            // 【为什么不数个数】收到拍数已达应检数、但仍有应检点位没落地（多出来的是
            // 禁用/未配点位的"跳过(3)"），此时必须明确告警，否则现场会以为"拍完了"。
            if (!complete && missing != null && doneNow >= expectedNow)
            {
                LogHelper.Warn($"【件轨迹】#{pieceSeq} 已收 {doneNow} 拍（应检 {expectedNow}）但仍缺点位："
                    + $"{missing} → 本件尚未完成，可能 PLC 请求了禁用/未配点位（写 3 跳过）");
            }

            // 整件凑满：打一条"上位机侧到此全部完成"的汇总。只打一次（_pieceSummaryLogged）。
            // 这条是现场"检测完不放行"时最关键的分界线——它的时间戳之后，上位机再无任何
            // 主动动作，产品不放行只可能是 PLC 侧还在等别的东西。
            if (justCompleted)
            {
                double secs = _pieceStartedUtc == default(DateTime)
                    ? 0
                    : (DateTime.UtcNow - _pieceStartedUtc).TotalSeconds;
                LogHelper.Info($"【件轨迹】#{pieceSeq} 整件检测完成：{expectedNow}/{expectedNow} 应检点位全部有结果，"
                    + $"整件判定={(anyNg ? "NG(2)" : "OK(1)")}，SN={LatestSerialNumber}，"
                    + $"本件耗时 {secs:F1}s"
                    + " → 上位机侧检测已全部结束，此后只等待 PLC 发下一拍请求"
                    + "（若产品此时不放行，请查 PLC 侧放行条件，上位机已无未完成动作）");
            }
            return justCompleted;
        }

        /// <summary>结果码 → 日志文字（件轨迹/进度日志统一口径，避免各处写法不一致）。</summary>
        private static string DescribeCode(int code)
        {
            switch (code)
            {
                case 1: return "OK(1)";
                case 2: return "NG(2)";
                case 3: return "跳过(3)";
                default: return "结果(" + code + ")";
            }
        }

        /// <summary>
        /// FTP 模式等图：触发后等该相机取图目录出现"修改时间不早于触发时刻"的 jpeg（视为本次新图），
        /// 或等待超时；超时仍取最新一对兜底（有旧图残留也照常归档）。
        ///
        /// 【V2.13.6 信号加速】相机推图到 FTP 有延迟，纯轮询每隔 200ms 才扫一次目录，最坏多等一拍。
        /// 现在 ImageStore 的 FileSystemWatcher 一发现新文件就会 Set 本相机的 _ftpArrive 信号，
        /// 下面用 Wait(200) 等待"信号或超时"——图一到立即醒来重扫马上拿到，事件漏报再靠 200ms 兜底轮询。
        /// 每拍开始先 Reset：把上一拍残留的信号清掉，保证"本次触发之后的新图事件"才唤醒本拍。
        ///
        /// 【V2.14.37② 事件路径优先】外源高频推图时（现场第二触发源问题），按目录"修改时间最新"
        /// 取到的 jpeg 常常是别的枪/早已堆叠的旧图——事件已把"实际到达的那个文件"记在 _ftpArrivedPath，
        /// 这里每拍优先 TryResolveArrivedPair（用事件文件配对 jpeg+iv4p 并校验 mtime），命中即用，
        /// 减少照片与当前判定错配；事件路径失效（被覆盖/配对文件缺失/文件读不到）则照旧扫目录兜底。
        /// 注意：外源若在本枪 T2 之后持续推图，事件路径的 mtime 校验仍可能放开——那是外源问题的
        /// 固有局限（根因仍需现场停掉第二触发源），本处只做"尽量贴合本枪"的缓解。
        /// </summary>
        /// <returns>jpeg 完整路径（无则空字符串），iv4p 通过 out 返回（可为 null），
        /// elapsedMs 为 out：实际等图耗时（供调用方用整体预算给 iv4p 补等窗口）</returns>
        private string WaitForFtpImage(CameraConfig cfg, DateTime triggerUtc, out string iv4p, out int elapsedMs)
        {
            iv4p = null;
            elapsedMs = 0;
            int waitMs = Math.Max(2000, cfg.ImageWaitMs); // 至少 2s，防配置过小立刻判失败
            int camIdx = _cameraCfgs.IndexOf(cfg);        // 相机在下标 → 对应信号/事件路径
            bool hasSignal = camIdx >= 0 && camIdx < _ftpArrive.Length;
            if (hasSignal) _ftpArrive[camIdx].Reset();    // 清掉上一拍残留信号
            var stopwatch = Stopwatch.StartNew();
            var pair = new ImageStore.LatestPairResult();
            while (stopwatch.ElapsedMilliseconds < waitMs)
            {
                // ① 优先（V2.14.37②）：watcher 事件实际到达的文件（配对 + mtime 校验，命中即取）
                var ev = TryResolveArrivedPair(camIdx, triggerUtc);
                if (!string.IsNullOrEmpty(ev.JpegPath))
                {
                    pair = ev;
                    break;
                }
                // ② 兜底：扫目录取"mtime 新于触发时刻"的最新对（旧行为，事件漏报/被覆盖时不失图）
                var c = _imageStore.FindLatestPair(FtpDirFor(cfg));
                if (!string.IsNullOrEmpty(c.JpegPath) && IsNewerThanTrigger(c.JpegPath, triggerUtc))
                {
                    pair = c;
                    break;
                }
                // 等"该相机 FTP 有新文件"信号，最多 200ms：事件到立即重扫（加速），
                // 无事件则 200ms 后照常轮询（兜底，事件漏报不失图）。
                if (hasSignal)
                    _ftpArrive[camIdx].Wait(200);
                else
                    Thread.Sleep(200);
            }
            if (string.IsNullOrEmpty(pair.JpegPath))
            {
                // 超时兜底：先试事件路径，再回退"取最新一对"（有旧图残留也照常归档，防失图）
                var ev = TryResolveArrivedPair(camIdx, triggerUtc);
                pair = !string.IsNullOrEmpty(ev.JpegPath)
                    ? ev
                    : _imageStore.FindLatestPair(FtpDirFor(cfg));
            }
            elapsedMs = (int)stopwatch.ElapsedMilliseconds; // V2.14.39：等 jpeg 实际耗时 → iv4p 补等窗口用剩余预算
            iv4p = pair.IvpPath;
            return pair.JpegPath;
        }

        /// <summary>
        /// 用"watcher 事件实际到达的文件"解析出应取的一对（V2.14.37②）。
        /// 事件到达的可能是 jpeg 或 iv4p（每枪两文件分别触发事件）：无论哪个，先按"同文件名主名"
        /// 找到对应的 jpeg + iv4p，再校验 jpeg 修改时间新于本枪触发时刻，两者齐备才返回。
        /// 事件路径为空/文件不存在/配对缺失/已早于触发时刻 → 返回空结果（调用方回退扫目录）。
        /// </summary>
        /// <param name="camIdx">相机列表下标（-1/越界视为无事件路径）</param>
        /// <param name="triggerUtc">本枪触发时刻（UTC，判断文件是否本次触发之后新推）</param>
        private ImageStore.LatestPairResult TryResolveArrivedPair(int camIdx, DateTime triggerUtc)
        {
            var r = new ImageStore.LatestPairResult();
            if (camIdx < 0 || camIdx >= _ftpArrivedPath.Length) return r;
            string arrived = _ftpArrivedPath[camIdx];
            if (string.IsNullOrWhiteSpace(arrived)) return r;
            try
            {
                string dir = Path.GetDirectoryName(arrived);
                string stem = Path.GetFileNameWithoutExtension(arrived);
                string ext = Path.GetExtension(arrived);
                string jpeg = null;
                string iv4p = null;
                if (ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase))
                {
                    // 事件主体就是 jpeg：直接用它，另找同名 iv4p 配对
                    jpeg = arrived;
                    string cand = Path.Combine(dir, stem + ".iv4p");
                    if (File.Exists(cand)) iv4p = cand;
                }
                else if (ext.Equals(".iv4p", StringComparison.OrdinalIgnoreCase))
                {
                    // 事件到的是 iv4p：按同名找 jpeg（.jpeg/.jpg 都试）
                    iv4p = arrived;
                    foreach (var cand in new[] { Path.Combine(dir, stem + ".jpeg"),
                                                 Path.Combine(dir, stem + ".jpg") })
                    {
                        if (File.Exists(cand)) { jpeg = cand; break; }
                    }
                }
                // 必须"jpeg 存在"且"mtime 新于本枪触发时刻"才算命中（事件可能是上一拍残留/外源旧图）
                if (string.IsNullOrEmpty(jpeg) || !File.Exists(jpeg)) return r;
                if (!IsNewerThanTrigger(jpeg, triggerUtc)) return r;
                r.JpegPath = jpeg;
                r.IvpPath = iv4p;
                LogHelper.Info($"相机取图：命中 watcher 事件实际文件 → {jpeg}"
                    + (iv4p != null ? " | " + iv4p : "（无 iv4p）"));
                return r;
            }
            catch (Exception ex)
            {
                LogHelper.Warn($"解析 watcher 事件文件失败：{arrived} → {ex.Message}");
                return r;
            }
        }

        /// <summary>
        /// 归档前"补等 iv4p"（V2.14.39 两全方案：显示不等归档、归档尽力成对）。
        /// 相机推图 jpeg 通常先到、iv4p 紧随其后（几十~几百 ms）；显示要在 jpeg 到手时立即出图，
        /// 但不能因此牺牲归档成对。本方法在已拿到 jpeg 的前提下，等【同主名】的 .iv4p 在给定短窗内
        /// 出现（jpeg 同主名唯一，找到即必然同一触发，无需再验 mtime）——攒齐才允许 SaveImageFilePair
        /// 成对归档。实在等不到（极端：iv4p 未推/被误删）返回 null，调用方退而只归档 jpeg。
        /// 【注意窗口取值】现场实测相机触发后 3~5s 图才推到 FTP 目录：等 jpeg 已耗时不短，
        /// 若补等窗口只给固定 1.5s，jpeg 与 iv4p 到达间隔稍长就会被砍掉 iv4p——窗口应由调用方
        /// 用"整体等待预算（ImageWaitMs）+ 短窗富余"减去已耗时间来算（见 DoCameraShot）。
        /// </summary>
        /// <param name="camIdx">相机列表下标（信号索引，-1/越界退化轮询）</param>
        /// <param name="jpegPath">已拿到的 jpeg 源路径（空则直接返回 null）</param>
        /// <param name="waitMs">补等窗口（毫秒）：等 jpeg 后的剩余预算，保证 jpeg+iv4p 合计不超预算</param>
        /// <returns>同主名 iv4p 完整路径；等不到返回 null</returns>
        private string WaitForPairIvp(int camIdx, string jpegPath, int waitMs)
        {
            if (string.IsNullOrWhiteSpace(jpegPath)) return null;
            string stem = Path.GetFileNameWithoutExtension(jpegPath);
            string cand = Path.Combine(Path.GetDirectoryName(jpegPath), stem + ".iv4p");
            if (File.Exists(cand)) return cand; // 已齐（jpeg 到达时 iv4p 同批就到了）
            if (waitMs < 200) waitMs = 200; // 至少 200ms：iv4p 可能就差一拍，别立刻放弃
            var stopwatch = Stopwatch.StartNew();
            bool hasSignal = camIdx >= 0 && camIdx < _ftpArrive.Length;
            while (stopwatch.ElapsedMilliseconds < waitMs)
            {
                if (File.Exists(cand)) return cand;
                // 等"该相机 FTP 有新文件"信号：iv4p 到达立即醒来重查（事件漏报靠 200ms 轮询兜底）
                if (hasSignal) _ftpArrive[camIdx].Wait(200);
                else Thread.Sleep(200);
            }
            return File.Exists(cand) ? cand : null;
        }

        /// <summary>
        /// 判断文件是否是"本次触发之后新推的图"：修改时间（UTC）不早于触发时刻即视为新图。
        /// 文件读取失败视为"不是新图"（防把正在写入/被占用打不开的半成品图当成新图）。容差 1 秒。</summary>
        private static bool IsNewerThanTrigger(string path, DateTime triggerUtc)
        {
            try
            {
                return File.GetLastWriteTimeUtc(path) >= triggerUtc.AddSeconds(-1);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>某相机的 FTP 取图目录：优先相机配置 FtpUploadDir，为空回退全局兜底目录。</summary>
        private string FtpDirFor(CameraConfig cfg)
        {
            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.FtpUploadDir))
                return cfg.FtpUploadDir;
            return _imageStore.DefaultFtpDir;
        }

        /// <summary>判断相机是否走 TCP/BR 直读取图（V1.7.0）：配置 ImageSource=="Tcp"（大小写不敏感）。
        /// 其余取值（含空/null/其他文字）一律按 Ftp 兜底，旧配置无需迁移。</summary>
        private static bool IsTcpImage(CameraConfig cfg) =>
            cfg != null
            && !string.IsNullOrWhiteSpace(cfg.ImageSource)
            && cfg.ImageSource.Trim().Equals("Tcp", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 把"某台相机拍到某个点位"解析成显示窗口编号（V2.12.1 起统一相机表驱动；V2.13 起支持
        /// 手动编辑的"窗口↔(相机,点位)"独立映射，见 DisplayConfig.WindowPointMaps；V2.13.4 起关联键
        /// = 相机ID CameraId，不再用列表下标）。
        ///
        /// 点位由相机点位表唯一决定：上下相机点位号各自从 1 起会重复（如上相机 1~20、下相机 1~4）。
        /// 定位方式（V2.13 起）：
        ///   - 默认（未手动编辑）：按"前上相机后下相机"分组，窗口 = 相机点位表条目位置
        ///     （= DisplayConfig.DefaultWindowPointMap 的铺排，与旧逻辑等价）；
        ///   - 手动编辑/交换过（WindowPointForm）：查该型号的 WindowPointMaps 表，
        ///     找"相机=本相机ID且点位=请求点位"的唯一窗口（同一"相机+点位"只分配给一个窗口）。
        /// 【空窗口（V2.14.18）】映射表长度 = 布局窗口总数（非自适=行列乘积），多余格子的条目为
        ///   null（空窗口，未配置点位）——遍历时 `it != null` 已跳过，空窗口不会被反查到，
        ///   即"空窗口不归任何相机所属点位的显示位"，其点位是用户后续手动分配过去的。
        /// 找不到窗口：
        ///   - 该点位不归本相机拍（另一台相机的点位）→ 返回 false，调用方按"跳过"处理（写结果 3）；
        /// 该窗口被禁用（当前型号 ModelWindowPointMap.Enabled=false）→ 返回 false（同样是跳过，不拍照不计数）。
        /// </summary>
        private bool TryResolveActiveWindow(int cameraId, int stationNo, out int windowIndex)
        {
            windowIndex = -1;
            // V2.13 独立映射反查：遍历当前型号的窗口→(相机,点位)表，找"相机ID=cameraId 且点位=stationNo"
            // 的窗口编号（下标+1）。默认铺排就是"前上相机后下相机"分组，行为与旧版一致。
            if (_windowPointMap != null)
            {
                for (int i = 0; i < _windowPointMap.Count; i++)
                {
                    var it = _windowPointMap[i];
                    if (it != null && it.CameraId == cameraId && it.StationNo == stationNo)
                    {
                        windowIndex = i + 1;
                        return IsWindowEnabled(windowIndex);
                    }
                }
                return false;   // 映射里没有该"相机+点位" → 不归本相机拍/未分配窗口 → 跳过
            }

            // 兜底（_windowPointMap 为 null 的极端情况）：退回按相机点位表条目位置定位
            int camIdx = IndexOfCamera(cameraId);
            if (camIdx < 0 || camIdx >= _cameraCfgs.Count) return false;
            var table = _cameraCfgs[camIdx].ProgramsFor(_productModel);
            if (table == null) return false;
            int pos = -1;
            for (int i = 0; i < table.Count; i++)
            {
                if (table[i] != null && table[i].StationNo == stationNo) { pos = i; break; }
            }
            if (pos < 0) return false;          // 该相机点位表里没有此点位 → 不归本相机拍
            var starts = DisplayConfig.AutoFitCameraStarts(_cameraCfgs, _productModel);
            if (camIdx >= starts.Count) return false;
            windowIndex = starts[camIdx] + pos; // 起始窗口 + 表内位置（表第 1 条=该相机起始窗口）
            return IsWindowEnabled(windowIndex);
        }

        /// <summary>某号窗口是否启用（V1.12.28）：配置缺省/越界一律视为启用（新窗口默认开）。
        /// 【V3.0.0】_windowEnabled 由 MainForm 按当前型号解析
        /// （DisplayConfig.ResolveWindowEnabled），每型号各一份，切型号重建协调器即换表。</summary>
        private bool IsWindowEnabled(int w)
        {
            if (_windowEnabled == null) return true;
            if (w < 1 || w > _windowEnabled.Count) return true;
            return _windowEnabled[w - 1];
        }

        /// <summary>
        /// 计算"本件应检点位清单"（V2.18.5，供 S7 中转 Aggregate 模式判断整件是否拍完）。
        ///
        /// 【口径】= 当前型号的窗口↔点位映射里"有点位且窗口启用"的 (相机ID, 点位号) 集合——
        /// 与协调器实际会去拍的点位完全一致（空窗口/禁用点位不拍，不能算进清单，
        /// 否则集合永远凑不齐、整件判定永远不结算，MES 一件都收不到）。
        ///   - 映射表为空（极端兜底）→ 退回各相机点位表条目（DisplayConfig.WindowCountFor 同源）；
        ///   - 同一 (相机ID,点位号) 只保留一次（映射被手改重复时也不影响判定）。
        ///
        /// 【为什么从"数个数"升级为"清单"】V2.18.1 只算个数：PLC 重发同一点位会重复计数，
        /// "重发 2 次 + 漏发 1 次"照样凑满，整件被当成完整发出；而且漏点位时只能报"差 1 个"。
        /// 有了清单就能按名字去重、按名字报缺点位，结算判据也变成"集合包含"（见 S7RelayService）。
        /// </summary>
        private List<StationKey> ExpectedStations()
        {
            var list = new List<StationKey>();
            if (_windowPointMap != null && _windowPointMap.Count > 0)
            {
                for (int i = 0; i < _windowPointMap.Count; i++)
                {
                    // 空窗口（null 条目）= 没有点位，不拍；窗口被禁用 = 也不拍
                    var it = _windowPointMap[i];
                    if (it == null || !IsWindowEnabled(i + 1)) continue;
                    var key = new StationKey(it.CameraId, it.StationNo);
                    if (!list.Contains(key)) list.Add(key);
                }
            }
            if (list.Count == 0)
            {
                // 兜底：映射表异常时按各相机点位表条目算（与 WindowCountFor 同源，保证不为空）
                for (int i = 0; i < _cameraCfgs.Count; i++)
                {
                    var cfg = _cameraCfgs[i];
                    if (cfg == null) continue;
                    int camId = CameraIdFor(cfg, i);
                    var table = cfg.ProgramsFor(_productModel);
                    if (table == null) continue;
                    foreach (var item in table)
                    {
                        if (item == null) continue;
                        var key = new StationKey(camId, item.StationNo);
                        if (!list.Contains(key)) list.Add(key);
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// 本件"实际会去拍的点位数"（V2.18.1 引入，V2.18.5 改为 <see cref="ExpectedStations"/> 的薄封装）。
        /// 保留此方法是因为本地报表（ReportService.BeginPiece）与旧调用点仍按"数量"记账；
        /// S7 中转已改用点位清单（按名字去重/报缺点位），两者口径同源、不会打架。
        /// 结果至少为 1（防 0 导致报表分母异常）。
        /// </summary>
        private int CountActiveStations()
        {
            int n = ExpectedStations().Count;
            if (n <= 0)
            {
                // 兜底：映射表异常时按相机点位表条目和算（至少 1，见 WindowCountFor）
                n = Models.DisplayConfig.WindowCountFor(_cameraCfgs, _productModel);
            }
            return Math.Max(1, n);
        }

        /// <summary>
        /// 通知 S7 中转"本件正式开始"（V2.18.5）：传本件应检点位清单 + SN，由它区分
        /// "下一件"（结算上一批）与"同 SN 重做"（作废上一批）。
        ///
        /// 【为什么调用时机是"SN 确定之后"而不是"扫码请求到达"】
        /// 现场有三种新批次：① 下一件（SN 不同）；② 同 SN 重做（打手动后重扫 / 某点位 NG 重拍）；
        /// ③ 扫码失败（SN 为空）。只有知道 SN 才能区分 ① 与 ②，而 SN 在扫码完成后才拿到。
        /// 【异常一律吞掉】S7 是中转的"尽力而为"通道，它出问题绝不能影响汇川握手流程。
        /// </summary>
        /// <param name="serial">本件 SN（空串=无有效 SN）</param>
        private void BeginS7Piece(string serial)
        {
            try { _s7?.BeginPiece(ExpectedStations(), serial); }
            catch (Exception ex) { LogHelper.Warn("S7 中转开启新批次失败（不影响汇川流程）：" + ex.Message); }
        }

        /// <summary>
        /// 查某相机"点位→程序号"映射表（V1.12.25；V2.8 起按产品型号分表）：
        ///   ① 优先在 ModelStationPrograms 里找"与当前产品型号同名"的那张表，命中就在该表查点位；
        ///   ② 型号没配表 / 型号表里没该点位 → 回退默认表 StationPrograms（旧兼容 + 不区分型号场景）；
        ///   ③ 都未命中返回 -1（=不切换程序，保持相机当前程序，不发 PW）。
        /// 表里配了哪些点位就是这台相机负责拍哪些点位；没配的点位一律不切换。
        /// </summary>
        private int ResolveProgramForStation(CameraConfig cfg, int stationNo)
        {
            if (cfg == null) return -1;

            // ① 按当前产品型号查型号表（V2.8）：型号名大小写不敏感匹配
            if (!string.IsNullOrWhiteSpace(_productModel) && cfg.ModelStationPrograms != null)
            {
                foreach (var m in cfg.ModelStationPrograms)
                {
                    if (m != null && m.Programs != null
                        && string.Equals(m.ModelName, _productModel, StringComparison.OrdinalIgnoreCase))
                    {
                        return FindProgram(m.Programs, stationNo);
                    }
                }
            }

            // ② 回退默认表（无型号/型号没配表/型号表里没有该点位 → 用 StationPrograms）
            if (cfg.StationPrograms == null) return -1;
            return FindProgram(cfg.StationPrograms, stationNo);
        }

        /// <summary>在"点位→程序号"表里查点位：命中且程序号 &gt;=0 返回程序号，否则 -1（不切换）。</summary>
        private static int FindProgram(List<StationProgramItem> table, int stationNo)
        {
            if (table == null) return -1;
            foreach (var item in table)
            {
                if (item != null && item.StationNo == stationNo && item.ProgramNo >= 0)
                    return item.ProgramNo;
            }
            return -1;
        }

        /// <summary>
        /// 取最近一张图的内存副本（UI 显示用），避免 GDI+ 锁定文件。
        /// FileShare.ReadWrite：归档失败回退用 FTP 源文件显示时，文件可能仍在被写/被占用，
        /// Read 共享读不到会返回 null 导致窗口空白。
        /// </summary>
        public static Image LoadImageSafe(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var ms = new MemoryStream())
                {
                    fs.CopyTo(ms);
                    ms.Position = 0;
                    return Image.FromStream(ms);
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 加载图片并降采样为"显示用缩略图"（V2.13.2，性能优化）：
        /// 基恩士相机原图很大（常见 2592×1944，甚至更大），若直接把全尺寸原图交给
        /// PictureBox 显示，每次"读盘 + GDI+ 解码 + Zoom 等比绘制"都在 UI 线程做，
        /// 会明显卡顿/拖慢画面刷新。本方法把图片先等比缩到最大边不超过 maxDim 的小图
        /// （显示窗口通常只有几百像素宽，超过 1280 纯属无用开销；该尺寸在"双击全屏
        /// 放大"查看缺陷时仍基本清晰），解码/绘制成本从"大图"降到"小图"，内存也省。
        /// 与 LoadImageSafe 一样用 FileShare.ReadWrite 打开，文件被占用也能读。
        /// 【上限可调】maxDim 默认 1280：足够普通窗口锐利显示 + 全屏可看清；若现场
        ///   全屏需更大细节可调大（代价是解码/绘制更慢，与本节思想相反，慎用）。
        /// 【V3.0.12 速度优化（现场"主界面出图慢/卡"）】实测 2592×1944 JPEG→1280 缩略图：
        ///   旧实现 `Image.FromStream(fs)` + `HighQualityBicubic` + `CompositingQuality.HighQuality`
        ///   约 150ms/张（GDI+ 的 HighQualityBicubic 会做超采样，是主要开销）；现改为
        ///   ① `Image.FromStream(fs, false, false)` 跳过图像数据校验（安全场景为自家相机图）；
        ///   ② `HighQualityBilinear` + `HighSpeed`（缩小一倍以上时观感与双三次几乎无差，实测 ~68ms，
        ///      快 2.2 倍）；③ 目标位图用 `Format32bppPArgb`（PictureBox 绘制预乘位图更快）。
        ///   一并把显示链路的感知延迟降下来，同时缩短照片管线占用时间（同相机下一请求更早受理）。
        /// 失败返回 null（不抛异常），由调用方静默降级（窗口保持空态/上一张图）。
        /// </summary>
        /// <param name="path">图片完整路径（jpeg/jpg/png 等 GDI+ 可解码格式）</param>
        /// <param name="maxDim">缩略图最大边像素数（默认 1280）</param>
        /// <returns>等比例缩小的新 Bitmap（调用方负责 Dispose）；异常时返回 null</returns>
        public static Image LoadThumbnailSafe(string path, int maxDim = 1280)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var src = Image.FromStream(fs, false, false))
                {
                    // 等比计算目标尺寸：任意一边超过 maxDim 才缩小，否则按原尺寸拷贝一份；
                    // 拷贝的目的是让返回位图的存活不再依赖已 Dispose 的源流（src 生命周期只在方法内）。
                    int w = src.Width, h = src.Height;
                    if (w > maxDim || h > maxDim)
                    {
                        double ratio = Math.Min((double)maxDim / w, (double)maxDim / h);
                        w = Math.Max(1, (int)(w * ratio));
                        h = Math.Max(1, (int)(h * ratio));
                    }
                    // V3.0.12：预乘 Alpha 格式（不透明 JPEG 同样适用），PictureBox Zoom 缩放绘制更快
                    var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        // V3.0.12：实测 HighQualityBicubic 约 150ms/张，HighQualityBilinear 约 68ms/张；
                        // 缩到 1280 的显示图肉眼几乎无差，优先保证出图速度（现场看缺陷也够清晰）。
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.CompositingQuality = CompositingQuality.HighSpeed;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(src, 0, 0, w, h);
                    }
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>timer.Change 的安全包装：关窗 Dispose（UI 线程）与后台回调并发时，
        /// Change 可能撞到已 Dispose 的 Timer 抛 ObjectDisposedException，一律安静忽略。</summary>
        private static void SafeChange(System.Threading.Timer timer, int dueTime, int period)
        {
            try { timer.Change(dueTime, period); }
            catch (ObjectDisposedException) { }
            catch (Exception) { }
        }

        private readonly object _stateLock = new object();
        private string _lastState = "";
        private string _lastStateEn = "";

        /// <summary>
        /// 当前流程状态的"界面显示文本"（V2.15.0 国际化）：按当前语言返回 zh/en 对应文案，
        /// 供 MainForm 切语言时刷新状态栏（SetState 相同状态不重复发，切语言后靠本属性重取）。
        /// </summary>
        public string CurrentStateUiText
        {
            get { lock (_stateLock) return I18n.T(_lastState, _lastStateEn); }
        }

        /// <summary>
        /// 发流程状态（日志 + 事件）。
        /// 【V2.15.0 国际化】日志（LogHelper）始终写中文（工程师排查用，不受语言切换影响）；
        /// StateChanged 事件（UI 状态栏显示）按当前语言抛 zh/en 对应文案。
        /// 相同的状态不重复发（防日志刷爆）；切语言后状态栏刷新走 CurrentStateUiText。
        /// </summary>
        private void SetState(string zh, string en)
        {
            lock (_stateLock)
            {
                if (_lastState == zh) return;
                _lastState = zh;
                _lastStateEn = en;
                LogHelper.Info("流程状态：" + zh);
            }
            StateChanged?.Invoke(I18n.T(zh, en));
        }

        public void Dispose()
        {
            _disposed = true;
            _running = false;
            UnhookScannerEvents();
            // V2.13.6：退订 FTP 新图事件、释放信号量。注意【不 Dispose _imageStore】——
            // ImageStore 归 MainForm 主窗体所有（SwitchModel/热更时被多代协调器复用），
            // 之前协调器 Dispose 顺手关掉它会导致切型号后相机 FTP 监听失效（图照拍但事件加速丢失）。
            if (_ftpHooked && _imageStore != null)
            {
                _imageStore.FtpFileArrived -= OnFtpFileArrived;
                _ftpHooked = false;
            }
            foreach (var s in _ftpArrive)
            {
                try { s.Dispose(); } catch { }
            }
            _ftpArrive = new ManualResetEventSlim[0];
            _positionTimer?.Dispose();
        }
    }
}
