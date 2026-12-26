using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Services
{
    /// <summary>
    /// 相机通讯服务：基恩士 IV4-500CA，走 "TCP/IP 无协议通信"（×2 连接）。
    ///
    /// 【对接方式】
    ///   基恩士 IV4 内置以太网支持：EtherNet/IP、PROFINET CC-B、TCP/IP 无协议通信（最多 2 路）。
    ///   上位机作为 TCP 客户端连接相机的 CommandPort，发送 ASCII 控制指令，相机回 ASCII 响应帧。
    ///
    /// 【CR 语义（数据包结束标记，务必理解）】
    ///   基恩士 TCP/IP 无协议通信中，CR（回车符 '\r'，0x0D）是数据包结束标记：
    ///   指令以 CR 结尾发送，相机以 CR（或 CRLF）结尾回帧，双方靠 CR 识别帧边界。
    ///   例：触发指令发 "T1[CR]"，相机回显 "T1[CR]" 作为确认；T2 则回 "RT,xxx[CR]"[判定]。
    ///   程序发指令一律补 "\r"；收帧按 CR/LF 截断（兼容 CR 与 CRLF 两种结尾，见
    ///   SendCommandAndReadLine）。这是 V1.0.1 血泪教训修复的核心：收帧不以 CR 正确切行，
    ///   残留换行符会污染下一次读取导致"隔一次判定失败"。
    ///
    /// 【IV4 指令表（见 docs/IrisVision.md 第四部分，以《IV4 通信、连接指南》为准）】
    ///   T1[CR]              触发拍摄；响应 T1[CR]（回显确认）
    ///   RT[CR]              读取判定结果；响应 RT, 工具结果(标准)[CR]
    ///                       或 RT, 工具结果(详细)[CR]
    ///   T2[CR]              触发＋读取判定结果；响应同 RT
    ///   BR,m[CR]            读取最新图像（V1.7.0，24bit 位图）；m=压缩率(0=无压缩,1=1/2)；
    ///                       响应 BR, nnnnnnnnnn, ddddddd, 图像数据
    ///                       （nnnnnnnnnn=合计触发编号，ddddddd=图像数据的数据长度；V1.9.1 修正）
    ///   PW,nnn[CR]          切换相机程序（V1.12.18）；nnn=程序编号(000~127，3 位补零)；
    ///                       响应 PW[CR]（成功）或 ER,PW,03[CR]/ER,PW,22[CR]（失败）
    ///   PR[CR]              读取当前程序编号；响应 PR,nnn[CR]
    ///   OF,nn[CR]           切换判定结果输出格式（V1.12.18）；nn=00标准/01详细/02标准主控编号/03详细主控编号；
    ///                       响应 OF[CR]（成功）
    ///   工具结果(标准) = 8 位字符，每位一个工具：'0'=OK、'1'=NG、'4'=未进行、'-'=该工具未启用
    ///
    /// 【本服务提供的入口】
    ///   - TriggerAndRead()：发 T2，一次完成"触发+读判定"，返回 OK/NG（主流程用）；
    ///   - SwitchProgram(n)：发 PW,nnn，先切相机程序再触发（V1.12.18，多程序/多点位现场用）；
    ///   - ReadProgramNo()：发 PR，读当前程序编号（V1.12.18，联调确认程序切换是否生效）；
    ///   - SetOutputFormat()：发 OF,nn，设置判定结果输出格式（V1.12.18，按 CameraConfig.OutputFormat）；
    ///   - SendTrigger()：  发 T1，仅触发（场景：判定由其他途径/PLC 侧给）；
    ///   - ReadImage()：    发 BR,m，读最新图像字节（Tcp 取图模式用，见 CameraConfig.ImageSource）；
    ///   判定解析规则配置于 CameraConfig.OkChar，遇到 '4'/'-'/未知一律保守判 NG。
    ///
    /// 【线程】每次动作独立短连接，避免占用相机 2 连接上限；方法自带超时，绝不在 UI 线程调用。
    /// </summary>
    public class KeyenceIV4Camera : IDisposable
    {
        private readonly CameraConfig _cfg;
        private TcpClient _tcp;
        private NetworkStream _stream;

        /// <summary>
        /// 连接管理锁：把"检查/重建/关闭连接"串行化。
        /// 【为什么必须加锁】T2/触发等操作会走后台线程，而 UI 关窗的 Dispose 也可能同时进来；
        /// 若两个线程并发走到 EnsureConnected，一个 Close/重建 _tcp 时另一个会拿到将要被释放
        /// 的旧引用去 EndConnect → 正是此前 `tcp.EndConnect(result)` 抛 NullReferenceException 的根因。
        /// C# lock 可重入，读写在别处再套锁不冲突。
        /// </summary>
        private readonly object _lock = new object();

        /// <summary>已释放标记：Dispose 后任何后台重连动作立即放弃（volatile 跨线程可见）</summary>
        private volatile bool _disposed;

        /// <summary>连接状态变化事件</summary>
        public event EventHandler<bool> ConnectionChanged;

        /// <summary>当前是否已连接</summary>
        public bool IsConnected { get; private set; }

        public KeyenceIV4Camera(CameraConfig cfg) => _cfg = cfg;

        /// <summary>相机名称（上相机/下相机，V1.12.22）：界面/日志显示用，取配置 Name；空则为空串。</summary>
        public string DisplayName => _cfg?.Name ?? "";

        /// <summary>日志/界面区分用标签：IP:端口（多相机时能分清断开的是哪台）</summary>
        public string IpLabel => $"{_cfg.IpAddress}:{_cfg.CommandPort}";

        /// <summary>仅 IP 地址（V1.10.0：标题栏相机下拉列表只显示 IP，不显示端口）</summary>
        public string IpAddressOnly => _cfg.IpAddress;

        private bool _lastFailed; // 上一次连接是否失败（日志降噪）

        /// <summary>
        /// 上次成功切到相机上的程序号缓存（V2.14.19 节拍优化专用）。
        /// -1 = 未知：从未切过，或连接已重建（相机可能因断电/断开恢复默认程序，缓存不可信）。
        /// 值只在 _lock 锁内读写（与连接状态同一把锁），见 SwitchProgram / EnsureConnected。
        /// 【为什么需要它】现场每个点位触发前都切程序（PW,nnn），但相邻点位常是同一程序
        /// （U171-A 上相机 点3/4→P002、点5/6→P004、点14→P011、点15/16→P010），旧实现每次拍照都重发 PW，
        /// 一次 PW 往返 + 相机切换实测 200~390ms（比 T2 判定还久），纯浪费、吃节拍。
        /// 缓存命中（目标 == 缓存）直接跳过重发，一轮 20 点最多省 ~1.5~2s。
        /// 【正确性防线】连接重建（断电/断线/超时重建）必然重置为 -1 → 下一拍必重发 PW，
        /// 绝不让"相机已回默认程序"的点位错拍；DevTest 手动切程序走同一实例也会刷新缓存。
        /// </summary>
        private int _lastProgramNo = -1;

        /// <summary>
        /// 上次 T2 读到的相机合计触发编号（V2.14.38 排查辅助）。用于在 TriggerAndRead 里对照
        /// "两次上位机触发之间相机自己被外部触发了多少次"——正常每次只 +1；若两次之间夹着外部
        /// 第二触发源（现场狂拍/定时连拍/其他程序连相机触发），本次读数会比上次大很多
        /// （跳变 = +N 说明中间有 N-1 次外部触发）。为 0 表示"还没取过/跳过判断"。
        /// 仅 TriggerRead 线程读写，无需加锁。
        /// </summary>
        private long _lastTriggerNo;

        /// <summary>
        /// 触发＋读取判定结果（T2）。
        /// 返回 TriggerReadOutcome：Succeeded=true 表示通讯成功并拿到判定；
        /// IsOk=true 表示判 OK（全部判定位为合格位）。
        /// 【V2.14.40 收敛"防线2 → TriggerAndRead 内部"竞态窗口】
        /// 调用方可传 stillAlive 回调，本方法在 EnsureConnected 之后、发 T2 之前的最后一刻调用它：
        /// 返回 false 表示调用方（协调器）已被 Dispose/换代，本方法立即放弃触发返回 Fail，
        /// 不再把 T2 字节写进 TCP 流。这样把 V2.14.36 防线2（DoCameraShot 发 T2 前检查 _disposed）
        /// 与"实际发 T2"之间的竞态窗口收敛到最小（检查与发送之间只有几行本地代码，无 IO）。
        /// 仍非原子（volatile 读 + 后续 Write），但窗口已小到可忽略；彻底根治需 CancellationToken
        /// （见 DoCameraShot 注释的"修复4"展望，当前未实施）。
        /// </summary>
        /// <param name="stillAlive">发 T2 前最后一刻调用的"协调器是否仍存活"回调；null=不检查（旧行为）</param>
        public TriggerReadOutcome TriggerAndRead(Func<bool> stillAlive = null)
        {
            try
            {
                if (!EnsureConnected())
                    return TriggerReadOutcome.Fail("相机连接失败");

                // 【V2.14.40】发 T2 前最后一刻检查协调器是否已换代：EnsureConnected 可能耗时（重连），
                // 期间协调器可能被 Dispose；若已换代，绝不让 T2 字节进 TCP 流，否则旧 Task 的 T2 会
                // 撞上新协调器对同一请求的 T2（相机被同一请求触发两次）。
                if (stillAlive != null && !stillAlive())
                {
                    LogHelper.Info($"相机[{_cfg.IpAddress}] TriggerAndRead 发 T2 前检测到协调器已换代，放弃触发（收敛竞态窗口）");
                    return TriggerReadOutcome.Fail("协调器已换代，放弃触发");
                }

                // 期望应答前缀：T2/RT 指令的应答固定以 "RT," 开头（判定帧）；"ER" 是本指令错误回执。
                string raw = SendCommandAndReadLine(_cfg.TriggerAndReadCommand, _cfg.ResponseTimeoutMs,
                    new[] { "RT", "ER" });
                var outcome = ParseResult(raw);
                // 【V2.14.38 排查辅助】触发计数跳变检测：上位机每次 T2 相机计数只 +1；
                // 若本次读数相对上次跳变 >1，说明两次上位机触发之间相机被**外部第二触发源**额外
                // 触发了 N-1 次（现场"相机连拍/NG 拍错图/结果错配"根因），记 WARN 供现场直接定位。
                // 只在"本次有有效计数"时判断；首次触发/读取失败不误报。
                if (outcome.Succeeded && outcome.TriggerNo >= 0 && _lastTriggerNo > 0)
                {
                    long jump = outcome.TriggerNo - _lastTriggerNo;
                    if (jump > 1)
                        LogHelper.Warn($"相机[{_cfg.IpAddress}] 检测到触发计数跳变：{_lastTriggerNo}→{outcome.TriggerNo}"
                            + $"（两次上位机T2之间被外部额外触发 {jump - 1} 次，疑似第二触发源/定时连拍，"
                            + "请现场检查相机触发设置与其他连相机程序）");
                    else if (jump < 0)
                        LogHelper.Warn($"相机[{_cfg.IpAddress}] 触发计数回退：{_lastTriggerNo}→{outcome.TriggerNo}"
                            + "（相机可能断电重启/计数复位，下一次触发正常对齐）");
                }
                if (outcome.Succeeded && outcome.TriggerNo >= 0)
                    _lastTriggerNo = outcome.TriggerNo;
                return outcome;
            }
            catch (Exception ex)
            {
                MarkDisconnected();
                LogHelper.Error("T2 触发+读判定异常", ex);
                return TriggerReadOutcome.Fail("异常：" + ex.Message);
            }
        }

        /// <summary>
        /// 切换相机程序（V1.12.18，指令 PW,nnn[CR]）。
        /// 现场"一个相机拍多个点位、每个点位用不同程序（不同视觉工具组）"时，触发前必须先
        /// 把相机切到当前点位对应的程序，否则相机仍在跑上一个程序，判定/取图都对应不上。
        /// nnn = 程序编号（000~127，不足 3 位自动补 0，如程序 9 → "PW,009"）。
        /// 成功响应 "PW[CR]"（相机会回显指令名）；失败响应 "ER,PW,xx[CR]"（xx=错误码）。
        /// 本方法只校验响应前缀是否为 "PW"（大小写不敏感）；"ER,PW" 视为切换失败。
        /// </summary>
        /// <param name="programNo">目标程序编号（0~127，越界自动夹到 0~127）</param>
        /// <returns>true=已切到目标程序；false=通讯失败/相机报错</returns>
        public bool SwitchProgram(int programNo)
        {
            try
            {
                if (!EnsureConnected()) return false;
                // 夹到合法区间：IV4 程序编号 000~127
                programNo = Math.Max(0, Math.Min(127, programNo));

                // 【V2.14.19 节拍优化】目标程序与上次成功切到的一致 → 相机已在该程序，
                // 直接跳过 PW 不重发（省一次 TCP 往返 + 相机切换，实测 200~390ms）。
                // 语义与"发 PW 成功"等价：返回 true = 已确保相机在目标程序。
                // 缓存不可信时（_lastProgramNo==-1，连接刚重建）不命中、照常重发，正确性不受影响。
                lock (_lock)
                {
                    if (_lastProgramNo == programNo)
                    {
                        LogHelper.Info($"相机已在程序 {programNo:D3}，跳过切程序指令（V2.14.19 节拍优化）");
                        return true;
                    }
                }

                string cmd = "PW," + programNo.ToString("D3");
                string raw = SendCommandAndReadLine(cmd, _cfg.ResponseTimeoutMs,
                    new[] { "PW", "ER" });   // PW 指令应答以 "PW" 回显开头，"ER" 为错误回执
                if (raw == null) return false;
                if (raw.StartsWith("ER", StringComparison.OrdinalIgnoreCase))
                {
                    LogHelper.Warn($"相机切程序失败 {_cfg.IpAddress}:{_cfg.CommandPort}：{raw}");
                    return false;
                }
                // 成功响应是回显 "PW"（或带后续）；ER 已在上面拦掉，这里按前缀 PW 判断
                bool ok = raw.StartsWith("PW", StringComparison.OrdinalIgnoreCase);
                if (ok)
                {
                    LogHelper.Info($"相机已切换程序 → {cmd}（响应：{raw}）");
                    lock (_lock)
                    {
                        _lastProgramNo = programNo;   // 记录本次成功切到的程序，供下拍判断是否可跳过
                    }
                }
                else
                {
                    LogHelper.Warn($"相机切程序响应异常 {_cfg.IpAddress}:{_cfg.CommandPort}：{raw}");
                }
                return ok;
            }
            catch (Exception ex)
            {
                MarkDisconnected();
                LogHelper.Error("相机切换程序异常", ex);
                return false;
            }
        }

        /// <summary>
        /// 读取相机当前程序编号（V1.12.18，指令 PR[CR]，响应 "PR,nnn[CR]"）。
        /// 用于联调时确认 PW 切换是否真正生效；主流程不依赖它（切完程序直接触发）。
        /// </summary>
        /// <returns>成功返回程序编号(0~127)；失败返回 -1</returns>
        public int ReadProgramNo()
        {
            try
            {
                if (!EnsureConnected()) return -1;
                string raw = SendCommandAndReadLine("PR", _cfg.ResponseTimeoutMs,
                    new[] { "PR", "ER" });   // PR 指令应答以 "PR," 开头，"ER" 为错误回执
                if (raw == null) return -1;
                // 期望 "PR,009"；非法前缀返回 -1
                if (!raw.StartsWith("PR", StringComparison.OrdinalIgnoreCase)) return -1;
                string noStr = raw.Substring(2).TrimStart(',', ' ', '\t').Trim();
                int no;
                return int.TryParse(noStr, out no) ? no : -1;
            }
            catch (Exception ex)
            {
                MarkDisconnected();
                LogHelper.Error("相机读取程序编号异常", ex);
                return -1;
            }
        }

        /// <summary>
        /// 设置判定结果输出格式（V1.12.18，指令 OF,nn[CR]，响应 "OF[CR]"）。
        /// 程序按 CameraConfig.OutputFormat 发一次 OF 固化格式（对齐《通信指南》）。
        /// nn 固定 2 位：00标准 / 01详细 / 02标准(主控编号) / 03详细(主控编号)。
        /// 设置后连接断开或断电前一直保持；相机断电后需要重新设置（主流程每次触发前会带发）。
        /// 【V2.14.10】无论相机最终输出哪种格式，ParseResult 均已兼容：详细格式直接认第 2 个
        /// 逗号字段的明文 OK/NG，标准格式回退逐位判定，不依赖本设置也能正确解析。
        /// </summary>
        /// <param name="format">2 位格式编号；空/非法则不发送（相机维持当前/默认格式）</param>
        /// <returns>true=发送成功（收到 OF 回显）；false=失败或未发送</returns>
        public bool SetOutputFormat(string format)
        {
            if (string.IsNullOrWhiteSpace(format)) return false;
            string nn = format.Trim();
            if (nn.Length != 2 || !char.IsDigit(nn[0]) || !char.IsDigit(nn[1])) return false;
            try
            {
                if (!EnsureConnected()) return false;
                string raw = SendCommandAndReadLine("OF," + nn, _cfg.ResponseTimeoutMs,
                    new[] { "OF", "ER" });   // OF 指令应答以 "OF" 开头，"ER" 为错误回执
                if (raw == null) return false;
                bool ok = raw.StartsWith("OF", StringComparison.OrdinalIgnoreCase);
                if (ok) LogHelper.Info($"相机已设置判定输出格式 → OF,{nn}");
                else LogHelper.Warn($"相机设置输出格式响应异常 {_cfg.IpAddress}:{_cfg.CommandPort}：{raw}");
                return ok;
            }
            catch (Exception ex)
            {
                MarkDisconnected();
                LogHelper.Error("相机设置输出格式异常", ex);
                return false;
            }
        }

        /// <summary>
        /// 仅触发拍摄（T1）。返回 true 表示已发出并收到相机回显。
        /// 相机对 T1 的回帧就是回显 "T1"（以 CR 结尾的确认帧），收到任意非空响应即视为触发成功；
        /// 回显内容无需解析（不像 T2 要读判定）。用于 ReadResultFromCamera=false 的退化模式
        /// （判定不详，FTP 图到即记 OK）。
        /// 【V2.14.40】与 TriggerAndRead 同步加 stillAlive 回调，发 T1 前最后一刻检查协调器是否已换代，
        /// 收敛退化模式下的竞态窗口（防旧 Task 的 T1 撞上新协调器的 T1，相机被同一请求触发两次）。
        /// </summary>
        /// <param name="stillAlive">发 T1 前最后一刻调用的"协调器是否仍存活"回调；null=不检查（旧行为）</param>
        public bool SendTrigger(Func<bool> stillAlive = null)
        {
            try
            {
                if (!EnsureConnected()) return false;
                // 【V2.14.40】发 T1 前最后一刻检查协调器是否已换代（同 TriggerAndRead）
                if (stillAlive != null && !stillAlive())
                {
                    LogHelper.Info($"相机[{_cfg.IpAddress}] SendTrigger 发 T1 前检测到协调器已换代，放弃触发");
                    return false;
                }
                // 期望应答前缀：T1 触发指令的回显就是指令名本身（如 "T1"），"ER" 为错误回执。
                string raw = SendCommandAndReadLine(_cfg.TriggerCommand, _cfg.TimeoutMs,
                    new[] { _cfg.TriggerCommand.Trim(), "ER" });
                return raw != null;
            }
            catch (Exception ex)
            {
                MarkDisconnected();
                LogHelper.Error("T1 触发异常", ex);
                return false;
            }
        }

        /// <summary>
        /// 发送一行 ASCII 指令（自动补 CR 结尾），并读取一条"以 CR/LF 结尾"的响应行。
        /// 返回去掉行尾符的正文；无响应/超时返回 null。
        ///
        /// 【V1.7.2 修复的两个现场级 bug】
        /// ① CRLF 残留：IV4 响应以 CRLF 结尾（见 docs/IrisVision.md 第四部分 "CR 或 CRLF 结束，程序两者兼容"）。
        ///    旧实现读到 '\r' 就停，把 '\n' 留在流里，下一次动作先读到残留 '\n' 判"无响应"，
        ///    表现为"第一次触发正常、第二次判定失败"交替出现。现在行首遇 CR/LF/NUL 一律跳过
        ///    （同时容忍相机响应前发送的空行），残留行尾不会污染下一次读取。
        /// ② 假活连接复用：读超时/断流（Read 抛异常或返回 0）时，TCP 层的 Connected 属性
        ///    仍可能为 true，旧实现不清理连接 → 下一次 EnsureConnected 复用坏流，永远失败且不重连。
        ///    现在超时/断流一律 MarkDisconnected，下次动作强制重建连接。
        ///
        /// 【V2.14.34 响应错位根治：指令↔应答配对，杜绝"相机 NG 被报 OK"】
        ///   基恩士无协议 TCP 是"一指令一应答"的松散协议，帧里没有任何字段标明它应答的是哪条
        ///   指令；而相机应答是异步的（尤其 T2 要拍照+判定，200ms~数秒），上位机发指令时 TCP
        ///   接收缓冲里可能还躺着上一拍的旧应答。旧实现"发一条就读一行、读到什么算什么"——
        ///   一旦读到滞留旧帧（例如上一条 T2 的 RT,...,OK），就会把本次实判 NG 的响应顶掉、
        ///   误写 PLC=1(OK)（现场实测 2026-08：PW 读回 RT/PW 读回 ER/T2 读回 PW 等串位日志）。
        ///   三层防御：
        ///   ① 发指令前先把输入缓冲里已可读的旧应答全部读掉（排空残留），从空缓冲开始等本条应答；
        ///   ② 读回应答时校验"期望前缀"（expectedPrefixes）：开头匹配（RT/PW/OF/PR/T1/ER）才算
        ///      本条指令的应答；读到不匹配的行（旧残留）则丢弃、继续读，直到读到匹配行或超时——
        ///      "ER" 一律视为合法应答（它是本条指令的错误回执，要交给调用方判失败，不能当残留扔掉）；
        ///   ③ 仍读不到匹配行而超时 → 返回 null + MarkDisconnected，调用方走既有"失败=NG"路径。
        /// </summary>
        private string SendCommandAndReadLine(string command, int readTimeoutMs, string[] expectedPrefixes)
        {
            if (_stream == null)
                throw new InvalidOperationException("网络流未就绪");

            // ① 发指令前先排空输入缓冲里的旧残留帧（上一拍没被取走的应答），
            //    保证下面 Read 拿到的第一条应答就是本条指令的应答。
            //    只读"此刻已可读"的数据（DataAvailable），不等待——正常时没残留、瞬间返回；
            //    绝不能吞掉本条指令的应答，因为本条指令此刻还没发出去。
            // 【V3.0.8 盲区C：排空动作留痕】旧实现排空完全静默——正常生产时 TCP 缓冲里本就该是空的，
            //    一旦这里读到字节，就说明"上一拍的应答没被取走、滞留到了这次指令之前"，是相机侧
            //    应答串位（V2.14.34 那类"NG 被误报 OK"）最直接的物证。故只记"读到多少字节 + 可打印
            //    摘要"，读完立刻继续发送，不改变任何时序（排空本身仍是原来那段 while）。
            int staleTotal = 0;
            var stalePreview = new StringBuilder();
            while (_stream.DataAvailable)
            {
                var stale = new byte[512];
                int n;
                try { n = _stream.Read(stale, 0, stale.Length); }
                catch { break; }
                if (n <= 0) break;
                staleTotal += n;
                // 摘要只保留前 80 个字符，且把 CR/LF 与控制字符转成可见形式（否则日志里看不出行边界）
                for (int k = 0; k < n && stalePreview.Length < 80; k++)
                {
                    char sc = (char)stale[k];
                    stalePreview.Append(sc == '\r' ? '␍' : sc == '\n' ? '␊' : (sc >= 32 && sc < 127 ? sc : '.'));
                }
            }
            if (staleTotal > 0)
            {
                LogHelper.Warn($"发送 {command.Trim()} 前排空相机残留应答 {staleTotal} 字节"
                    + $"（上一拍应答未被取走，属串位迹象）：{stalePreview}"
                    + (staleTotal > 80 ? " …" : ""));
            }

            byte[] sendBuf = Encoding.ASCII.GetBytes(command.Trim() + "\r");
            _stream.Write(sendBuf, 0, sendBuf.Length);
            _stream.Flush();
            LogHelper.Info($"已发送相机指令：{command.Trim()}");

            try { _stream.ReadTimeout = readTimeoutMs; } catch { }

            // ② 读应答行，校验是否本条指令的应答：读到期望前缀的行才返回，
            //    读到其它行视为残留帧丢弃继续读（读不到匹配行最终由 ReadTimeout 抛异常兜底）。
            while (true)
            {
                var sb = new StringBuilder();
                var one = new byte[1];
                while (sb.Length < 1024)
                {
                    int n;
                    try { n = _stream.Read(one, 0, 1); }
                    catch { MarkDisconnected(); break; }       // 超时/断流：连接不可信，标记待重建
                    if (n <= 0) { MarkDisconnected(); break; } // 对端关闭：同上
                    char c = (char)one[0];
                    if (sb.Length == 0 && (c == '\r' || c == '\n' || c == '\0'))
                        continue;                              // 前导空行/上一帧残留行尾：跳过
                    if (c == '\r' || c == '\n' || c == '\0') break;
                    sb.Append(c);
                }
                string line = sb.ToString();
                if (line.Length == 0)
                {
                    MarkDisconnected();
                    return null;                               // 超时/断流没读到任何行
                }

                // 匹配期望前缀（大小写不敏感）；期望前缀为空=不校验（兼容读取任意行）。
                bool match = expectedPrefixes == null || expectedPrefixes.Length == 0;
                if (!match)
                {
                    foreach (var prefix in expectedPrefixes)
                    {
                        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            // 兼容 "RT" 后直接 "xxx"：前缀算法不要求精确到指令名长度，保持简单
                            match = true;
                            break;
                        }
                    }
                }

                LogHelper.Info("相机响应：" + line);
                if (match)
                    return line;                               // 本条指令的应答 → 返回给调用方

                // 读到残留/串位帧（如 T2 指令等到的是上一条指令的 PT/PW 应答）：丢弃、继续读，
                // 等真正的本条应答。这是"NG 被误报 OK"的根治点：不让旧帧顶掉本次判定。
                LogHelper.Warn($"相机响应残留/串位帧已忽略（等待第 {command.Trim()} 条指令的真应答）：{line}");
            }
        }

        /// <summary>
        /// 读取相机最新图像（V1.7.0，Tcp 取图模式）。指令：BR,m[CR]；响应：
        ///   BR,nnnnnnnnnn,ddddddd,&lt;图像数据&gt;
        ///     nnnnnnnnnn = 合计触发编号（10 位十进制；计数模式时固定 999999999）
        ///     dddddddd    = 图像数据的数据长度（决定后续要读的字节数）
        ///     逗号后紧跟的二进制即图像数据（24bit 位图，期望是完整 BMP 文件：BM 头 + 像素）
        ///
        /// 【V1.9.1 修正——两个字段含义此前理解反了，务必注意】
        ///   《IV4 通信、连接指南》原文：
        ///     BR,m[CR]          读取图像数据
        ///     响应 BR,nnnnnnnnnn,ddddddd,图像数据
        ///     nnnnnnnnnn = 合计触发编号（固定长度 0~DWORD_MAX-1；通过计数模式时 = 999999999）
        ///     dddddddd   = 图像数据的数据长度
        ///   V1.9.0 之前的实现把"合计触发编号"误当成图像字节数、把"数据长度"当成属性，
        ///   正好颠倒 → 会用触发编号去读图像（长度校验几乎必失败 / 多读少读），
        ///   已在 ReadImage 里按"触发编号→数据长度"正确顺序重新解析。
        ///   触发编号仅作日志/现场对照透出，不参与读取。
        ///
        /// 【为什么用状态机逐字节解析响应头，而不是按"行"读】
        ///   图像数据是二进制，可能包含任意字节值（含 0x0D/0x0A，恰好会骗过"读到换行就停"的逻辑）；
        ///   必须先精确读完 ASCII 头部（BR,触发编号,长度,），再按长度字段精确读 N 字节，才不丢不截。
        ///
        /// 【连接复用】本方法与 TriggerAndRead 同走 EnsureConnected 的短连接缓存：同一次流程里
        ///   T2（触发+判定）紧接 BR（取图）会用同一条 TCP 连接，避免多占相机 2 路连接上限。
        ///
        /// 【无最新图像时的错误】《IV4 通信、连接指南》说明：在没有最新图像的状态下试图读取
        ///   会出错。此时相机响应不是正常 "BR,..." 帧（可能直接断连/回错误码），
        ///   前缀校验不过即判失败，配合断连标记自动走重连，不会误取错数据。
        ///
        /// 【耗时说明】一张 24bit BMP 通常数百 KB~几 MB，读取是同步的（会占用调用线程），
        ///   因此绝不能在 UI 线程调用；主流程在后台线程串行触发+取图，可接受。
        /// </summary>
        public ReadImageOutcome ReadImage()
        {
            try
            {
                if (!EnsureConnected())
                    return ReadImageOutcome.Fail("相机连接失败");

                // 拼指令：ReadImageCommand 默认 "BR"，ReadImageMode 默认 "1" → "BR,1"，末尾补 CR。
                // 参数 m = 压缩率：0=无压缩，1=1/2（数据量减半、传输更快，默认取 1）。
                string cmd = (_cfg.ReadImageCommand ?? "BR").Trim() + "," + (_cfg.ReadImageMode ?? "1");
                byte[] sendBuf = Encoding.ASCII.GetBytes(cmd + "\r");
                _stream.Write(sendBuf, 0, sendBuf.Length);
                _stream.Flush();
                LogHelper.Info($"已发送相机指令：{cmd}");

                try { _stream.ReadTimeout = _cfg.ResponseTimeoutMs; } catch { }

                // ── 阶段0：响应前缀 "BR,"（容忍前缀前夹带的 CR/LF 空行） ──
                var prefix = new char[3];
                int pos = 0;
                while (pos < 3)
                {
                    int b = _stream.ReadByte();
                    if (b < 0) { MarkDisconnected(); return ReadImageOutcome.Fail("读取响应前缀超时/连接断开（可能相机无最新图像）"); }
                    if (b == '\r' || b == '\n') continue; // 跳过空行（此阶段没有图像数据，不会误吞）
                    prefix[pos++] = (char)b;
                }
                if (prefix[0] != 'B' || prefix[1] != 'R' || prefix[2] != ',')
                    return ReadImageOutcome.Fail($"响应前缀异常：\"{new string(prefix)}\"（期望 BR,，可能无最新图像）");

                // ── 阶段1：合计触发编号 nnnnnnnnnn（数字读到逗号为止，仅透出日志，不用于读取） ──
                long triggerNo = 0;
                int trigDigitCount = 0;
                while (true)
                {
                    int b = _stream.ReadByte();
                    if (b < 0) { MarkDisconnected(); return ReadImageOutcome.Fail("读取合计触发编号超时/连接断开"); }
                    if (b == ',') break;
                    if (b < '0' || b > '9')
                        return ReadImageOutcome.Fail($"合计触发编号含非数字字符：{(char)b}");
                    triggerNo = triggerNo * 10 + (b - '0');
                    trigDigitCount++;
                }
                if (trigDigitCount == 0)
                    return ReadImageOutcome.Fail("合计触发编号为空");

                // ── 阶段2：图像数据的数据长度 ddddddd（数字读到逗号为止） ──
                // 这是真正决定"后面读多少字节"的字段（V1.9.1 修正：此前误用触发编号当长度）。
                long size = 0;
                int digitCount = 0;
                while (true)
                {
                    int b = _stream.ReadByte();
                    if (b < 0) { MarkDisconnected(); return ReadImageOutcome.Fail("读取图像长度字段超时/连接断开"); }
                    if (b == ',') break;
                    if (b < '0' || b > '9')
                        return ReadImageOutcome.Fail($"图像长度字段含非数字字符：{(char)b}");
                    size = size * 10 + (b - '0');
                    digitCount++;
                }
                // 防御：长度必须 >0 且不超过 64MB（IV4 视场图不会超过，防异常响应把内存吃爆）
                if (digitCount == 0 || size <= 0 || size > 64L * 1024 * 1024)
                    return ReadImageOutcome.Fail($"图像长度非法：{size}");

                // ── 阶段3：精确读取 size 字节图像数据 ──
                // 分块读（8KB/块）避免逐字节低效；单次 Read 的最长等待由 ReadTimeout 兜底，
                // 只要相机持续发数据就不会超时；中途断流（n<=0）判失败并记已收字节数便于排查。
                var data = new byte[size];
                int offset = 0;
                var chunk = new byte[8192];
                while (offset < size)
                {
                    int need = (int)Math.Min(chunk.Length, size - offset);
                    int n = _stream.Read(chunk, 0, need);
                    if (n <= 0) { MarkDisconnected(); return ReadImageOutcome.Fail($"图像数据读取不完整（已收 {offset}/{size} 字节）"); }
                    Array.Copy(chunk, 0, data, offset, n);
                    offset += n;
                }

                // BMP 完整性轻校验：完整位图文件应以 'B''M' 开头。
                // 若现场实测发现不以 BM 开头（可能是相机按其他格式/裸像素回传），
                // 需在此按实测格式调整（例如补 BMP 文件头），归档端 SaveImageBytes 才能解码。
                if (size < 2)
                {
                    // 数据不足 2 字节：既没法看文件头，也几乎不可能是有效图，记日志（仍作为成功返回，让归档端判成败）
                    LogHelper.Warn($"相机 BR 返回数据过短：{size}B（期望完整 BMP，可能响应头解析偏移）");
                }
                else
                {
                    if (data[0] != (byte)'B' || data[1] != (byte)'M')
                        LogHelper.Warn($"相机 BR 取回数据不以 BMP 文件头(BM) 开头，可能需按现场格式调整：大小={size}");
                    LogHelper.Info($"相机 BR 取图成功：触发编号={triggerNo} 大小={size}B 首2字节=0x{data[0]:X2}0x{data[1]:X2}");
                }
                return ReadImageOutcome.Ok(size, triggerNo, data);
            }
            catch (Exception ex)
            {
                MarkDisconnected();
                LogHelper.Error("BR 读取图像异常", ex);
                return ReadImageOutcome.Fail("异常：" + ex.Message);
            }
        }

        /// <summary>
        /// 解析 T2/RT 的响应为判定结果。
        /// 基恩士相机响应有【两种实际格式】，必须都要兼容：
        ///  ① 标准格式：`RT,00000000` —— 8 位判定位，每位对应一个工具（'0'=OK）；
        ///  ② 详细格式：`RT,00152,OK,01,OK,0000100` —— 逗号分隔多字段，
        ///     字段里带明文 OK/NG 总判定（第 1 个字段是递增触发计数，绝不能当判定位）。
        ///
        /// 【V2.14.10 修复"相机判定 OK 但上位机/PLC/存图全 NG"血泪】
        /// 现场相机 T2 实测输出详细格式（前 v2.13 只按标准格式解析），旧实现取"第 1 个逗号前字段"
        /// （触发计数）当判定位逐位检查 → 每次触发计数递增、几乎必含非 '0' 位 → 一切皆判 NG，
        /// 导致 PLC 收 2、存图全进 NG 目录、界面 OK 计数恒 0。修复：先识别详细格式（字段数>=2 且
        /// 第 2 字段是明文 OK/NG）直接取结论；识别不到再回退标准格式逐位判定（旧行为不变）。
        ///
        /// 【V2.14.34 判定字段收紧】扫描响应里【所有】明文 OK/NG 字段，任一字段精准文本为 NG 即判 NG
        /// （复合工具判定下"任一工具不良=整体不良"，绝不因只看了第 2 个字段漏掉 NG）；无 NG 且有 OK
        /// 才判 OK。标准格式（纯 0/1 位图、无明文 OK/NG）不受影响，仍走逐位判定。
        ///
        /// 【V1.7.2 修复】
        /// ① 判定内容为空（"RT," / "RT,,..."）时直接判失败——此前空 flags 会因 foreach 不执行
        ///    而误判 OK，若现场相机未配判定工具会把不良直接放行，后果严重；
        /// ② flags 做 Trim：兼容"RT, 00000000"（逗号后带空格）的响应，避免把空格当非合格位误判 NG。
        /// </summary>
        private TriggerReadOutcome ParseResult(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return TriggerReadOutcome.Fail("相机无响应");

            string line = raw.Trim();
            if (line.Length < 3 || !line.Substring(0, 3).Equals("RT,",
                StringComparison.OrdinalIgnoreCase))
                return TriggerReadOutcome.Fail("响应格式异常：" + line);

            string payload = line.Substring(3).Trim();
            string[] fields = payload.Split(',');

            // 【V2.14.38 排查辅助】详细格式第 1 个字段 = 相机合计触发编号（每次实际触发 +1，
            // 含外部第二触发源）。上位机拿"上次之后的跳变量"即可量化外部触发强度（见 TriggerAndRead）。
            // 字段0 若可解析为数字则取值；标准格式/异常字段时为 -1（不参与跳变判断）。
            long triggerNo = -1;
            if (fields.Length > 0)
            {
                long v;
                if (long.TryParse(fields[0].Trim(), out v)) triggerNo = v;
            }

            // 【V2.14.10】详细格式判定：字段数>=2 且第 2 个逗号字段是明文 OK/NG → 直接采用。
            // 现场实测响应：RT,00152,OK,01,OK,0000100（OK）/ RT,00151,NG,01,NG,0000000（NG）。
            //
            // 【V2.14.34 健壮性扩展】不再只认第 2 个字段，而是扫描【所有】明文 OK/NG 字段：
            //   响应里可能同时带多个判定（如 "RT,计数,OK,01,NG,数值" 这类复合工具判定），
            //   任一字段是 NG 即判 NG（复合判定"任一工具不良即整体不良"，绝不放行）；
            //   没有 NG 且至少有明文 OK → 判 OK；完全没有明文 OK/NG → 回退标准格式逐位判定。
            bool anyNg = false, anyOk = false;
            foreach (var fld in fields)
            {
                string t = fld.Trim();
                if (t.Equals("NG", StringComparison.OrdinalIgnoreCase)) anyNg = true;
                else if (t.Equals("OK", StringComparison.OrdinalIgnoreCase)) anyOk = true;
            }
            if (anyNg)
                return TriggerReadOutcome.NgResult("NG", raw, "相机判定 NG（详细格式）", triggerNo);
            if (anyOk)
                return TriggerReadOutcome.OkResult("OK", raw, triggerNo);

            // 标准格式：整段即 8 位判定位（fields[0]，标准响应只有这一位）
            string flags = fields[0].Trim();

            // 无判定内容：通讯成功但没有结论，按失败处理（绝不默认 OK）
            if (flags.Length == 0)
                return TriggerReadOutcome.Fail("判定内容为空：" + line);

            // 逐位判定：全部为合格位才算 OK，任一其他字符（含'1'/'4'/'-'/未知）一律保守 NG
            var badChars = new List<char>();
            char okChar = string.IsNullOrEmpty(_cfg.OkChar) ? '0' : _cfg.OkChar[0];
            bool isOk = true;
            foreach (char c in flags)
            {
                if (c == okChar) continue;
                isOk = false;
                if (!badChars.Contains(c)) badChars.Add(c);
            }

            return isOk
                ? TriggerReadOutcome.OkResult(flags, raw)
                : TriggerReadOutcome.NgResult(flags, raw, "非合格位: " + new string(badChars.ToArray()));
        }

        /// <summary>建立到相机的 TCP 连接。返回 true 表示连接可用。</summary>
        public bool EnsureConnected()
        {
            if (_disposed) return false; // 已释放：后台心跳/重连直接放弃
            // 【V3.0.25 授权管控增强】未激活 → 不与相机通讯。
            // 放在最前面（早于"已连接就 return true"的早退分支）：
            //   ① 未激活时**不新建** TCP 连接（连相机 IP 的报文一个都不发）；
            //   ② 已连接后授权失效时把连接真的断开 —— 否则"授权失效但连接还在"等于管控形同虚设。
            if (!LicenseRuntime.CommsAllowed)
            {
                DisconnectForLicense();
                return false;
            }
            // 整体串行化：杜绝并发 Close/重建 _tcp 时对旧引用 EndConnect 造成空引用
            lock (_lock)
            {
                try
                {
                    if (_tcp != null && _tcp.Connected && _stream != null)
                        return true;

                    _tcp?.Close();
                    _tcp = new TcpClient();
                    _tcp.ReceiveTimeout = _cfg.TimeoutMs;
                    _tcp.SendTimeout = _cfg.TimeoutMs;
                    string err;
                    if (!TryConnect(_tcp, _cfg.IpAddress, _cfg.CommandPort, _cfg.TimeoutMs, out err))
                        throw new Exception(err);
                    // V2.10.5：启用 TCP KeepAlive——补上"拔网线/相机断电"这类静默断连的探测：
                    // 否则相机空闲不拍照时 CheckConnection 的 Poll 测不出（其注释已自认局限），
                    // UI 灯会一直保持"已连接"绿，直到下次触发动作遇读写异常才暴露。
                    // 启用后 TCP 栈判死，心跳 Poll / 下次动作都能立即感知并走 MarkDisconnected→重连。
                    TcpKeepAlive.Configure(_tcp);
                    _stream = _tcp.GetStream();
                    _lastFailed = false;
                    // V2.14.19：连接（重建）成功即重置程序缓存——相机可能因断电/断开恢复默认程序，
                    // 缓存不可信了。置 -1 后下一个点位必然重发 PW 确保程序正确，绝不错拍。
                    _lastProgramNo = -1;
                    SetConnected(true);
                    LogHelper.Info($"相机连接成功 {_cfg.IpAddress}:{_cfg.CommandPort}");
                    return true;
                }
                catch (Exception ex)
                {
                    SetConnected(false);
                    // 清理本次失败的连接，避免残留失效引用（下次 EnsureConnected 完整重建）
                    try { _stream?.Dispose(); } catch { }
                    _stream = null;
                    try { _tcp?.Close(); } catch { }
                    _tcp = null;
                    if (!_lastFailed)
                    {
                        _lastFailed = true;
                        LogHelper.Warn($"相机连接失败 {_cfg.IpAddress}:{_cfg.CommandPort}，原因：{ex.Message}");
                    }
                    return false;
                }
            }
        }

        /// <summary>
        /// 【V3.0.25 新增】因授权无效而断开与相机的通讯（不销毁服务，只断连接）。
        ///
        /// 【为什么必须有"断开"】
        ///   授权可能在运行期间失效（试用到期/指纹变化）。若只拦"新建连接"，
        ///   已建立的 TCP 连接会一直挂着 —— 相机侧仍能收到 T2/PW 等指令，等于管控没生效。
        ///   断开后相机侧也会感知到连接消失（下次触发会失败）。
        ///
        /// 【边沿日志】只在"确实从已连接断开"时记一条 —— 本方法每 2 秒会被心跳调一次，
        ///   无条件打日志会刷屏。
        /// </summary>
        public void DisconnectForLicense()
        {
            lock (_lock)
            {
                bool wasActive = _tcp != null || _stream != null;
                if (!wasActive) return;   // 已断开：不重复清理、不重复打日志
                try { _stream?.Dispose(); } catch { }
                _stream = null;
                try { _tcp?.Close(); } catch { }
                _tcp = null;
                _lastProgramNo = -1;   // 连接断过，程序缓存不可信（下次连上必须重发 PW）
                SetConnected(false);   // 触发连接状态边沿事件 → 标题栏相机灯转红
                LogHelper.Warn($"授权无效：已断开与相机的通讯 {_cfg.IpAddress}:{_cfg.CommandPort}");
            }
        }

        /// <summary>
        /// 带超时的 TCP 连接（无回调式，对齐 AgingTestSystem）：不抛异常，改返回 bool + 原因。
        /// BeginConnect 不注册回调线程，用 AsyncWaitHandle.WaitOne 等待连接结束；
        /// 【根治 NRE 的两个关键】
        /// ① 无回调线程 → 全链路只有主线程接触 TcpClient；
        /// ② EndConnect 前检查 tcp.Client == null：若连接期间被并发清理（Close 会把内部
        ///    socket 置 null），此时绝不能再碰 EndConnect，否则对已释放对象调用会抛
        ///    NullReferenceException（此前 EndConnect 报 NRE 正是这条竞态路径）。
        /// </summary>
        private static bool TryConnect(TcpClient tcp, string ip, int port,
                                       int timeoutMs, out string error)
        {
            error = null;
            try
            {
                IAsyncResult ar = tcp.BeginConnect(ip, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    error = $"连接 {ip}:{port} 超时（{timeoutMs}ms）";
                    return false;
                }
                // 并发清理已把内部 socket 置 null → 定义为"已被释放"，放弃 EndConnect
                if (tcp.Client == null)
                {
                    error = $"连接 {ip}:{port} 已被并发释放，放弃收尾";
                    return false;
                }
                tcp.EndConnect(ar); // 连接失败时这里抛 SocketException，由 catch 收敛
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 心跳检查（供连接监控器周期调用，不打断拍摄流程）：
        /// 纯 socket 级探测，确认 TCP 连接还"活着"。若发现对端已关闭/连接失效，
        /// 立即标记断开并触发 ConnectionChanged，让 UI 状态同步变红、监控器随后自动重连。
        /// 【局限】拔网线等"无声断连"靠 Poll 无法立即感知，真正断连仍以触发时的读写异常为准；
        ///    该检查主要捕获"对端主动关闭连接/FIN"这类可探测断连。
        /// </summary>
        public bool CheckConnection()
        {
            lock (_lock)
            {
                if (_tcp == null || _stream == null) return false;
                try
                {
                    if (!_tcp.Connected) return false;
                    // Poll(0, SelectRead) 有可读数据 + Available==0 → 对端已发 FIN/关闭
                    if (_tcp.Client.Poll(0, SelectMode.SelectRead) && _tcp.Client.Available == 0)
                    {
                        MarkDisconnected();
                        return false;
                    }
                    return true;
                }
                catch
                {
                    MarkDisconnected();
                    return false;
                }
            }
        }

        /// <summary>标记断开并清理连接（幂等；仅在状态变化时触发一次 ConnectionChanged）。
        /// 【必须在锁内】否则与 EnsureConnected 的重建并发时，会在对方 BeginConnect 的
        /// WaitOne 期间把 socket Close，诱发 EndConnect 的 NRE 竞态。</summary>
        private void MarkDisconnected()
        {
            lock (_lock)
            {
                _lastFailed = true; // 已有失败记录，重连期间的失败日志自动静默
                SetConnected(false); // 内部判断状态未变则不重复发事件（边沿检测）
                try { _stream?.Dispose(); } catch { }
                _stream = null;
                try { _tcp?.Close(); } catch { }
                _tcp = null;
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

        public void Dispose()
        {
            _disposed = true; // 先置标志：后台重连下一步立即放弃，不再碰 _tcp/_stream
            // 同 PlcService：限时抢锁。后台 EnsureConnected 重连任务可能正持锁，但
            // UI 关窗线程绝不能无限期等锁；拿不到锁就"锁外强断网"兜底：
            // _tcp.Close() 会让持锁任务的 BeginConnect 立刻结束（WaitOne 返回后
            // TryConnect 内 tcp.Client==null / EndConnect 抛异常均被其 catch 收敛）。
            if (Monitor.TryEnter(_lock, TimeSpan.FromMilliseconds(300)))
            {
                try
                {
                    try { _stream?.Dispose(); } catch { }
                    _stream = null;
                    try { _tcp?.Close(); } catch { }
                    _tcp = null;
                }
                finally
                {
                    Monitor.Exit(_lock);
                }
            }
            else
            {
                LogHelper.Warn("相机 Dispose 未能拿到锁（后台重连任务繁忙），改走锁外强断网");
                try { _tcp?.Close(); } catch { }
                try { _stream?.Dispose(); } catch { }
            }
        }
    }

    /// <summary>
    /// 一次"触发+读判定"的结果载体。
    /// Succeeded=false 表示通讯/指令失败；true 时 IsOk 为判定结论。
    /// </summary>
    public class TriggerReadOutcome
    {
        /// <summary>是否成功取到判定（避免误把失败当 NG 判定）</summary>
        public bool Succeeded { get; private set; }

        /// <summary>判定结论：true=OK，false=NG（或字段异常保守 NG）</summary>
        public bool IsOk { get; private set; }

        /// <summary>8 位标准判定文本（如 "00000000"），供现场对照</summary>
        public string ResultText { get; private set; }

        /// <summary>相机原始响应行</summary>
        public string Raw { get; private set; }

        /// <summary>
        /// 相机合计触发编号（V2.14.38 排查辅助）：即 RT 详细格式响应 `RT,计数,OK,...` 的第 1 个字段，
        /// 相机每次被触发（含外部触发源）都 +1。上位机对比"上次触发后该值跳变多少"即可判定有没有
        /// 第二个触发源在并发拍照（正常 T2 每次只 +1，跳变为 +n 说明中间被外部额外触发了 n-1 次）。
        /// 标准格式/无响应/解析失败时为 -1。
        /// </summary>
        public long TriggerNo { get; private set; }

        /// <summary>失败原因/非合格位说明</summary>
        public string Detail { get; private set; }

        public static TriggerReadOutcome OkResult(string resultText, string raw) =>
            new TriggerReadOutcome { Succeeded = true, IsOk = true, ResultText = resultText, Raw = raw };

        public static TriggerReadOutcome NgResult(string resultText, string raw, string detail) =>
            new TriggerReadOutcome { Succeeded = true, IsOk = false, ResultText = resultText, Raw = raw, Detail = detail };

        public static TriggerReadOutcome OkResult(string resultText, string raw, long triggerNo) =>
            new TriggerReadOutcome { Succeeded = true, IsOk = true, ResultText = resultText, Raw = raw, TriggerNo = triggerNo };

        public static TriggerReadOutcome NgResult(string resultText, string raw, string detail, long triggerNo) =>
            new TriggerReadOutcome { Succeeded = true, IsOk = false, ResultText = resultText, Raw = raw, Detail = detail, TriggerNo = triggerNo };

        public static TriggerReadOutcome Fail(string detail) =>
            new TriggerReadOutcome { Succeeded = false, Detail = detail };
    }

    /// <summary>
    /// 一次"读取图像"的结果载体（V1.7.0，BR 指令）。
    /// Succeeded=false 表示通讯/指令失败；true 时 ImageData 为读回的图像字节。
    /// </summary>
    public class ReadImageOutcome
    {
        /// <summary>是否成功取回图像</summary>
        public bool Succeeded { get; private set; }

        /// <summary>
        /// 图像原始字节。期望是完整 24bit BMP 文件（以 'BM' 开头，可直接 Image.FromStream 解码）；
        /// 若现场实测相机返回的是无文件头的裸像素，需在 ReadImage/SaveImageBytes 侧按实测补头。
        /// </summary>
        public byte[] ImageData { get; private set; }

        /// <summary>响应头第二个字段：图像数据的数据长度 ddddddd（决定读取的字节数）</summary>
        public long DataSize { get; private set; }

        /// <summary>响应头第一个字段：合计触发编号 nnnnnnnnnn（计数模式固定 999999999，仅透出日志对照）</summary>
        public long DataTriggerNo { get; private set; }

        /// <summary>失败原因（通讯失败/响应格式异常/数据不完整等）</summary>
        public string Detail { get; private set; }

        public static ReadImageOutcome Ok(long size, long triggerNo, byte[] data) =>
            new ReadImageOutcome { Succeeded = true, ImageData = data, DataSize = size, DataTriggerNo = triggerNo };

        public static ReadImageOutcome Fail(string detail) =>
            new ReadImageOutcome { Detail = detail };
    }
}