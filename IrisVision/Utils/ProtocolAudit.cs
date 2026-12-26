using System;
using System.Threading;
using Kaleidoscope.Security;

namespace IrisVision.Utils
{
    /// <summary>
    /// PLC 协议审计层（V3.0.22 新增）：把「协议语义」与「协议动作留痕」接到 native 协议层。
    ///
    /// 【为什么要有这一层】
    ///   ① 协议语义下沉：协议号换算基准、型号寄存器打包规则、结果码语义（0=复位/1=OK/2=NG/
    ///      3=点位跳过）、三通道握手的不变量判定，全部在 KxSecurityNative.dll（序号 25~30）里。
    ///      托管侧只剩调用点——逆向者即便把托管程序集脱壳，也读不到规则与常量；
    ///      改托管代码也改不动语义（native 每个入口先过完整性 + 自身代码段 + 反调试守卫）。
    ///   ② 动作留痕：每次写 PLC 结果/型号/握手判定，都会让 native 用内部密钥生成一枚
    ///      审计封印（HMAC，绑定机器指纹 + 动作类型 + 动作值）。托管无法伪造这枚封印，
    ///      事后可核验「日志里的结果是不是程序真的写出去的」，日志被改写一眼能看出来。
    ///
    /// 【对现场的影响：无】
    ///   本层是**旁路审计**，只多写一行日志，不改任何握手时序、不改任何写入值、不阻断生产。
    ///   native 内部对完整性校验有 15~60 秒随机窗口缓存，命中缓存时是微秒级开销；
    ///   未命中时约 9 毫秒（一次读盘 + 验签 + 代码段比对），发生在写 PLC 结果这条
    ///   低频路径上（每件一次），不影响节拍。
    ///   native 缺失或守卫失败时，本层一律**降级为不审计**（记 Warn），绝不抛异常、绝不阻断。
    ///
    /// 【审计动作类型（kind）】
    ///   1 = 扫码结果、2 = 相机结果、3 = 握手判定、4 = 型号下发、5 = 人工结算。
    /// </summary>
    public static class ProtocolAudit
    {
        /// <summary>审计动作类型：扫码结果。</summary>
        public const int KindScanResult = 1;
        /// <summary>审计动作类型：相机结果。</summary>
        public const int KindCameraResult = 2;
        /// <summary>审计动作类型：握手判定。</summary>
        public const int KindHandshake = 3;
        /// <summary>审计动作类型：型号下发。</summary>
        public const int KindModelWrite = 4;
        /// <summary>审计动作类型：人工结算。</summary>
        public const int KindManualSettle = 5;

        /// <summary>握手通道号：扫码（对应 40001 扫码请求 / 40004 扫码结果）。</summary>
        public const int ChannelScan = 0;
        /// <summary>握手通道号：相机（对应 40002/40003 拍照请求 / 40005/40006 相机结果）。</summary>
        public const int ChannelCamera = 1;

        /// <summary>native 协议语义层是否可用（false = 只记普通日志，不做封印与规则判定）。</summary>
        public static bool NativeAvailable
        {
            get { return PlcProtocolNative.IsAvailable; }
        }

        /// <summary>
        /// DataStore 索引 → PLC 协议号（协议号 = 基准 + 索引，基准在 native 内）。
        /// 拿不到时返回 0（调用方自行决定是否用）。
        /// </summary>
        public static int ProtocolNo(int index)
        {
            try { return PlcProtocolNative.ProtocolNo(index); }
            catch { return 0; }
        }

        /// <summary>
        /// 型号字符串 → 寄存器数组（每寄存器 2 个 ASCII 字符、高字节在前、尾部补 0）。
        /// 规则在 native 内（KxSecurityNative 序号 26 `KxLicPlcPackModel`），托管只转发。
        /// native 不可用时返回 false（不抛异常）。
        /// 【V3.0.24 托管兜底收口】调用方的处置已分叉：
        ///   • Debug 构建 → 走同口径托管兜底（`PlcModelPackFallback`，Release 下不存在）；
        ///   • **Release（发布版）→ 没有任何托管兜底**，由 `PlcService.WriteProductModel`
        ///     把型号序号与型号区**一起清 0**（fail-safe：宁可让 PLC 读到空型号停线，
        ///     也不按上一个型号继续生产出错的货）。
        /// </summary>
        public static bool TryPackModel(string model, int registerCount, out ushort[] registers)
        {
            registers = null;
            try { return PlcProtocolNative.TryPackModel(model, registerCount, out registers); }
            catch { return false; }
        }

        /// <summary>
        /// 结果码语义（kind 0..3 → 0=复位 / 1=OK / 2=NG / 3=点位跳过）；越界返回 false。
        /// 规则在 native 内，托管只转发。
        /// </summary>
        public static bool TryResultCode(int kind, out int code)
        {
            code = 0;
            try { return PlcProtocolNative.TryResultCode(kind, out code); }
            catch { return false; }
        }

        /// <summary>
        /// 握手不变量判定（只读）：verdict 0=非法组合、1=结果已写待 PLC 复位、
        /// 2=已复位可释放通道、3=点位跳过。规则在 native 内，托管只转发。
        /// </summary>
        public static bool TryHandshakeVerdict(int channel, int requestValue, int resultValue, out int verdict)
        {
            verdict = 0;
            try { return PlcProtocolNative.TryHandshakeVerdict(channel, requestValue, resultValue, out verdict); }
            catch { return false; }
        }

        /// <summary>生成审计封印（16 字节，同机跨进程稳定，可事后核验日志真伪）。</summary>
        public static bool TrySeal(int kind, int value, out byte[] seal)
        {
            seal = null;
            try { return PlcProtocolNative.TrySeal(kind, value, out seal); }
            catch { return false; }
        }

        /// <summary>校验审计封印：true=一致（篡改过的日志会被判为不一致）。</summary>
        public static bool VerifySeal(int kind, int value, byte[] seal)
        {
            try { return PlcProtocolNative.VerifySeal(kind, value, seal); }
            catch { return false; }
        }

        /// <summary>
        /// 审计一次「写 PLC 结果」：校验结果码语义合法 + 生成审计封印并写日志。
        /// 【绝不抛异常】——审计失败只影响留痕，不影响写入。
        /// </summary>
        /// <param name="kind">动作类型（扫码结果 / 相机结果）</param>
        /// <param name="code">写入的结果码（0=复位 / 1=OK / 2=NG / 3=点位跳过）</param>
        /// <param name="label">日志里的中文动作名（如"扫码结果"）</param>
        public static void AuditResult(int kind, int code, string label)
        {
            try
            {
                // 结果码语义表在 native 内（0=复位 / 1=OK / 2=NG / 3=点位跳过）。
                // 这里只核对"写出去的值是否属于合法集合"，不改变写入值。
                int probe = 0;
                bool codeKnown = PlcProtocolNative.TryResultCode(code, out probe);
                if (!codeKnown)
                {
                    LogHelper.Warn("[协议审计] " + label + " 写了协议外的结果码 " + code + "（native 语义表未覆盖）");
                    return;
                }
                byte[] seal = null;
                if (PlcProtocolNative.TrySeal(kind, code, out seal))
                {
                    LogHelper.Info("[协议审计] " + label + " code=" + code + " 封印=" + PlcProtocolNative.SealToHex(seal));
                }
                else
                {
                    LogHelper.Info("[协议审计] " + label + " code=" + code + "（native 封印不可用，仅留痕）");
                }
            }
            catch (Exception ex)
            {
                LogHelper.Warn("[协议审计] 审计异常（不影响生产）：" + ex.Message);
            }
        }

        /// <summary>
        /// 审计一次「握手判定」：把请求值/结果值交给 native 判不变量。
        /// verdict 0=非法组合（会记 Warn，便于现场发现状态机被绕过）、1=结果已写待 PLC 复位、
        /// 2=已复位可释放通道、3=点位跳过。
        /// 【绝不抛异常、绝不阻断生产】——非法组合只留日志，不改状态机行为。
        /// </summary>
        public static void AuditHandshake(int channel, int requestValue, int resultValue, string label)
        {
            try
            {
                int verdict = 0;
                if (!PlcProtocolNative.TryHandshakeVerdict(channel, requestValue, resultValue, out verdict))
                {
                    LogHelper.Info("[协议审计] " + label + " native 判定不可用（仅留痕）");
                    return;
                }
                if (verdict == 0)
                {
                    LogHelper.Warn("[协议审计] " + label + " 出现非法握手组合：请求=" + requestValue +
                                  " 结果=" + resultValue + "（无请求却有结果，或结果码越界）");
                    return;
                }
                byte[] seal = null;
                if (PlcProtocolNative.TrySeal(KindHandshake, verdict, out seal))
                {
                    LogHelper.Info("[协议审计] " + label + " verdict=" + verdict +
                                  " 封印=" + PlcProtocolNative.SealToHex(seal));
                }
            }
            catch (Exception ex)
            {
                LogHelper.Warn("[协议审计] 握手审计异常（不影响生产）：" + ex.Message);
            }
        }

        /// <summary>
        /// 审计一次「型号下发」：记录寄存器数与封印（型号字符串本身不进日志，避免泄露型号命名规则）。
        /// </summary>
        public static void AuditModelWrite(int registerCount)
        {
            try
            {
                byte[] seal = null;
                if (PlcProtocolNative.TrySeal(KindModelWrite, registerCount, out seal))
                {
                    LogHelper.Info("[协议审计] 型号下发 寄存器数=" + registerCount +
                                  " 封印=" + PlcProtocolNative.SealToHex(seal));
                }
            }
            catch (Exception ex)
            {
                LogHelper.Warn("[协议审计] 型号审计异常（不影响生产）：" + ex.Message);
            }
        }

        /// <summary>关键路径完整性巡检的最小间隔（毫秒）：5 分钟一次。</summary>
        private const int IntegrityProbeIntervalMs = 5 * 60 * 1000;

        /// <summary>上次巡检时刻（静态，跨线程用 Interlocked 保护）。</summary>
        private static long _lastIntegrityProbeTicks;

        /// <summary>
        /// 关键路径采样式完整性巡检（V3.0.22 新增，P2-7）。
        ///
        /// 【做什么】按 5 分钟节流，主动调一次 native 强制全量自检（integrity.dat 验签 +
        /// 全部受保护文件哈希 + native 自身代码段比对 + 反调试检测）。
        /// 放在协调器轮询线程里按拍调用，内部用时间戳节流，真实开销 = 5 分钟一次约 9 毫秒。
        ///
        /// 【对现场的影响：无】
        ///   · 巡检在后台线程，不在 UI 线程，不影响界面响应；
        ///   · 失败**只记日志**，不抛异常、不改握手、不阻断生产（符合本工程门禁红线）；
        ///   · native 未加载/守卫失败时同样只记日志，不影响任何业务动作。
        ///
        /// 【为什么值得做】授权链上的完整性校验是"按需触发"（启动 + 每小时刷新），
        ///   运行期间被替换的程序集可能要等很久才暴露；这里把它变成"关键路径上的常态巡检"。
        /// </summary>
        /// <returns>true = 本次真的巡检了；false = 本次未到间隔（跳过）。</returns>
        public static bool TickIntegrityProbe()
        {
            try
            {
                long nowTicks = DateTime.UtcNow.Ticks;
                long last = Interlocked.Read(ref _lastIntegrityProbeTicks);
                long minTicks = TimeSpan.FromMilliseconds(IntegrityProbeIntervalMs).Ticks;
                if (last != 0 && nowTicks - last < minTicks) return false;
                if (Interlocked.CompareExchange(ref _lastIntegrityProbeTicks, nowTicks, last) != last)
                    return false; // 其它线程刚巡检过，本次跳过（避免并发重复巡检）

                string reason = "";
                if (!IntegrityProbe.SelfCheck(out reason))
                {
                    LogHelper.Warn("[完整性巡检] 关键路径巡检未通过：" + reason +
                                  "（按门禁口径只告警，不阻断生产）");
                    return true;
                }
                LogHelper.Info("[完整性巡检] 关键路径巡检通过（integrity.dat 验签 + 全部受保护文件哈希 + native 代码段）");
                return true;
            }
            catch (Exception ex)
            {
                LogHelper.Warn("[完整性巡检] 巡检异常（不影响生产）：" + ex.Message);
                return false;
            }
        }
    }
}
