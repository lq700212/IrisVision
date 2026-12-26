using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using IrisVision.Models;

namespace IrisVision.Utils
{
    /// <summary>
    /// S7 信号类型（开发者模式"西门子 PLC"测试页用，V2.18.6；V2.18.7 布尔改按位；
    /// V2.18.8 Barcord/Result 改为按 MES 点表的真实类型；V2.18.9 Barcord 修正为 S7 String）。
    ///   - Boolean：**1 个位**（4 个布尔共享 DBB4200 的 D4200.0~.3；
    ///     写位只改自己那一位，不会清掉 MES 的位）；
    ///   - Barcode：**S7 String[N]**（默认 N=18，**带 2 字节头**：maxLen + actLen，
    ///     总占 N+2=20 字节；MES 点表 `Barcord String[18]`）；
    ///   - Real   ：**REAL 4 字节大端浮点**（Result，MES 点表 `Result REAL`，
    ///     OK=1.0 / NG=2.0 / 未出=0.0）。
    /// </summary>
    public enum S7SignalKind
    {
        /// <summary>布尔量（PLC_heartbeat / MES_heartbeat / Read_ready / Read_compl，各占一位）</summary>
        Boolean = 0,
        /// <summary>条码（S7 String[N]，带 2 字节头，总占 N+2 字节）</summary>
        Barcode = 1,
        /// <summary>REAL 4 字节大端浮点（如 Result）</summary>
        Real = 2
    }

    /// <summary>
    /// 一条"预置信号"（V2.18.6）：开发者模式西门子测试页表格的一行。
    /// 偏移/位号取自当前 s7Relay 配置（V2.18.8 默认 4200.0~.3 / 条码 4204 / 判定 4224），
    /// 这样测试打的就是现场真实配置地址，而不是另写一套写死的假地址。
    /// </summary>
    public sealed class S7SignalPreset
    {
        /// <summary>信号名（与指南 4.2 表格第一列一致）</summary>
        public string Name { get; set; }
        /// <summary>MES 侧名称（注意官方拼写是 heartbit，不要"纠正"，见指南 4.2.1）</summary>
        public string MesName { get; set; }
        /// <summary>DB1 字节偏移（来自当前配置）</summary>
        public int Offset { get; set; }
        /// <summary>占用字节数（Boolean 恒为 1：只读/写一个字节里的某一位）</summary>
        public int Length { get; set; }
        /// <summary>信号类型</summary>
        public S7SignalKind Kind { get; set; }

        /// <summary>
        /// 位号（V2.18.7）：仅 <see cref="S7SignalKind.Boolean"/> 有效（0~7）；
        /// 非布尔信号为 -1（表示"整段读写，不涉及位"）。
        /// </summary>
        public int Bit { get; set; } = -1;

        public S7SignalPreset() { }

        public S7SignalPreset(string name, string mesName, int offset, int length, S7SignalKind kind, int bit = -1)
        {
            Name = name;
            MesName = mesName;
            Offset = offset;
            Length = length;
            Kind = kind;
            Bit = bit;
        }

        /// <summary>
        /// 地址展示文本（表格"DBB 偏移"列）：
        /// 布尔显示 `4200.1`（字节.位，与 MES 点表 D4200.1 同写法），其它显示 `4204`。
        /// </summary>
        public string AddressText => Kind == S7SignalKind.Boolean && Bit >= 0
            ? Offset + "." + Bit
            : Offset.ToString();

        /// <summary>类型的中文展示文本（表格"类型"列）。</summary>
        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case S7SignalKind.Boolean: return "Boolean";
                    case S7SignalKind.Barcode: return "String[" + Math.Max(0, Length - S7SignalCodec.BarcodeHeaderBytes) + "]";
                    default: return "REAL";
                }
            }
        }
    }

    /// <summary>
    /// S7 信号编解码纯函数（V2.18.6 引入；V2.18.8 按 MES 点表真实类型重写；
    /// V2.18.9 Barcord 修正为 S7 String）。
    ///
    /// 【为什么单独抽出来】开发者模式要做到"傻瓜式发信号"，窗体里不能各写一套字节组装：
    ///   布尔写错成 Word=1（{0x00,0x01}）会让 MES 永远读到 False（指南 4.2.2 的头号坑）；
    ///   条码少写/多写 S7 String 头，MES 按 `String[18]` 读会整体错位（丢前 2 位或乱码）；
    ///   Result 用 `BitConverter.GetBytes` 会写成小端（MES 按 REAL 读成大数/0）。
    /// 全部收口到这里，窗体只调这些方法；同时它们是纯函数，回归用例可直接覆盖
    /// （见 .opencode/skills/irisvision-test/scripts/TestRunner.cs）。
    ///
    /// 【与正式链路的一致性】布尔位/条码/REAL 的字节规则与 Services/S7RelayService 的
    /// WriteBitNoLock / WriteBarcodeNoLock / WriteResultNoLock 完全一致；区别只是正式链路
    /// 用配置偏移、这里允许传任意偏移（测试页可打手动输入的地址）。
    /// 【V2.18.7】布尔改为"共享字节 + 位号"：位修改一律走 <see cref="BuildBooleanBit"/>，
    /// 绝不整字节覆盖（否则会清掉 MES 写在同一字节里的 heartbeat/COMPLETE 位）。
    /// 【V2.18.9 数据格式定稿（客户 MES 点表按字分配，2026-12-02 修正）】
    ///   - Barcord `String[18] @ D4204`：**标准 S7 String**，2 字节头（maxLen=18、actLen=实际长度）
    ///     + 18 字节 ASCII，总占 **20 字节**（DBB4204~4223）；
    ///   - Result  `REAL @ D4224`：**4 字节大端浮点**，OK=1.0 {3F 80 00 00}、NG=2.0 {40 00 00 00}；
    ///   - 两段地址零重叠（4204+20=4224 ≤ 4224，正好接上）。
    ///   【为什么从 V2.18.8 的 BYTE[18] 改回 String[18]】客户 MES 与其他上位机通讯的实测截图显示
    ///   `BARCODE` 类型为 String 且值完整（`00789A25` 首字符未丢）——若按裸 ASCII 写，
    ///   首字节 '0'=0x30=48 会被当 maxLen，MES 读出来必然丢前 2 位；只有带 S7 String 头才能对上。
    ///   且 4204→4224 正好差 20 字节 = 10 个字（按字分配的精确 String[18] 尺寸）。
    /// </summary>
    public static class S7SignalCodec
    {
        /// <summary>DB1 容量（字节）：指南 4.1 现场固定 Array[0..8431] of Byte。</summary>
        public const int Db1Size = 8432;

        /// <summary>条码最大字符容量（V2.18.9）：MES 点表 `Barcord String[18]` 的 18。
        /// 纯 ASCII 一字符一字节；实际写入字节数 = 18 + <see cref="BarcodeHeaderBytes"/>(2) = 20。</summary>
        public const int MaxBarcodeChars = 18;

        /// <summary>S7 String 头长度（V2.18.9）：第 1 字节 maxLen、第 2 字节 actLen，共 2 字节。</summary>
        public const int BarcodeHeaderBytes = 2;

        /// <summary>REAL 的固定字节数（西门子 REAL = 4 字节 IEEE754 单精度，大端存放）。</summary>
        public const int RealTotalBytes = 4;

        /// <summary>
        /// 构建开发者模式测试页的 6 条预置信号（MES 点表 + 4.2.1 实际点位）。
        /// 偏移/位号全部取自 <paramref name="cfg"/>（当前现场配置），所以设置页改过地址后这里自动跟随。
        /// 【V2.18.7 变更】4 个布尔改为"共享字节 + 各自位号"（默认 4200.0~.3），
        /// 与 MES 点表 D4200.0~D4200.3 一一对应。
        /// 【V2.18.9 变更】Barcord 长度取 `BarcodeMaxChars + 2`（默认 18 字符 + 2 字节头 = 20 字节，
        /// S7 String[18]）；Result 长度固定 4（REAL）。
        /// </summary>
        public static List<S7SignalPreset> BuildPresets(S7RelayConfig cfg)
        {
            var c = cfg ?? new S7RelayConfig();
            int barcodeBytes = BarcodeAreaBytes(c.BarcodeMaxChars);
            return new List<S7SignalPreset>
            {
                new S7SignalPreset("PLC_heartbeat", "PLC_heartbit", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.PlcHeartbeatBit),
                new S7SignalPreset("MES_heartbeat", "MES_heartbit", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.MesHeartbeatBit),
                new S7SignalPreset("Read_ready", "READY", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.ReadReadyBit),
                new S7SignalPreset("Read_compl", "COMPLETE", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.ReadCompleteBit),
                new S7SignalPreset("Barcord", "BARCODE", c.BarcodeOffset, barcodeBytes, S7SignalKind.Barcode),
                new S7SignalPreset("Result", "RESULT", c.ResultOffset, RealTotalBytes, S7SignalKind.Real)
            };
        }

        /// <summary>
        /// 条码字符容量的合法归一（V2.18.9）：1~<see cref="MaxBarcodeChars"/>（18）。
        /// 0/负数/超上限一律拉回 18——防脏配置把 Barcord 写到 Result 区（DB1 被写乱）。
        /// </summary>
        public static int NormalizeBarcodeChars(int value)
        {
            if (value <= 0 || value > MaxBarcodeChars) return MaxBarcodeChars;
            return value;
        }

        /// <summary>
        /// 条码区实际占用字节数（V2.18.9）：S7 String 头 2 字节 + 字符容量。
        /// 默认 18 字符 → 20 字节（DBB4204~4223），Result 从 4224 起正好零重叠。
        /// </summary>
        public static int BarcodeAreaBytes(int charCapacity)
        {
            return BarcodeHeaderBytes + NormalizeBarcodeChars(charCapacity);
        }

        /// <summary>
        /// 按位修改一个字节（V2.18.7，纯函数）：只改 <paramref name="bit"/> 那一位，其余位原样保留。
        /// 【为什么必须按位改】4 个布尔共享 DBB4200：整字节写会连带清掉 MES 写的
        /// MES_heartbeat / COMPLETE 位（旧实现的现场故障根因）。
        /// 位号越界（&lt;0 或 &gt;7）时原样返回，绝不因脏配置把字节改乱。
        /// </summary>
        /// <param name="current">当前字节值（读回来的原始字节）</param>
        /// <param name="bit">位号 0~7（0 是最低位，与 S7 的 D4200.0 一致）</param>
        /// <param name="value">目标电平</param>
        public static byte BuildBooleanBit(byte current, int bit, bool value)
        {
            if (bit < 0 || bit > 7) return current;
            byte mask = (byte)(1 << bit);
            return value ? (byte)(current | mask) : (byte)(current & ~mask);
        }

        /// <summary>解析某一位（V2.18.7）：位号越界或数据为空返回 false（空安全，脏配置不抛异常）。</summary>
        public static bool ParseBooleanBit(byte[] data, int bit)
        {
            if (data == null || data.Length < 1 || bit < 0 || bit > 7) return false;
            return (data[0] & (1 << bit)) != 0;
        }

        /// <summary>
        /// 位读回的可读文本（含原始字节，便于现场对照 MES）："位1=1（True）[0A]"。
        /// 【为什么带原始字节】4 个布尔挤在一个字节里，现场必须能看出"其它位现在是什么"，
        /// 才能判断 MES 的心跳/COMPLETE 有没有被误伤。
        /// </summary>
        public static string DescribeBooleanBit(byte[] data, int bit)
        {
            bool v = ParseBooleanBit(data, bit);
            return "位" + bit + "=" + (v ? "1（True）" : "0（False）") + " [" + FormatHex(data) + "]";
        }

        /// <summary>
        /// 等待 MES COMPLETE 超时后的诊断纪要（V3.0.21，纯函数）：
        /// 把等待期间每拍读到的 DBB4200 原始字节统计成一段短文——采样次数、字节值分布、
        /// 以及 4 个配置位（PLC心跳 / MES心跳 / READY / COMPLETE）各自是恒 0、恒 1 还是变化。
        ///
        /// 【为什么需要】现场 2026-12-25 日志出现 22 次"未收到 MES 的 COMPLETE"超时，但日志里
        /// 只有一句超时告警，无法区分：MES 没置位 / 置过又被清 / READY 没写成功 / 上位机压根没采样。
        /// 纪要能直接给出方向：① MES心跳位在变化而 COMPLETE 恒 0 → MES 在线但没置 COMPLETE；
        /// ② COMPLETE 位出现过 1 却仍超时 → 置位时序/位号需核对；③ READY 位恒 0 → 写 READY 没成功；
        /// ④ 0 次采样 → 写线程没进等待分支（或每次读位即失败）。
        /// 输出示例：`采样纪要：30s 内共采样 148 次；DBB4200 分布 04×74、05×74；位状态
        /// PLC心跳(位0)=变化(74/148 次为1)、MES心跳(位1)=恒0、READY(位2)=恒1、COMPLETE(位3)=恒0`。
        /// </summary>
        /// <param name="histogram">256 项字节值直方图（下标=原始字节，值=出现次数）；null/空=无采样</param>
        /// <param name="timeoutMs">超时阈值毫秒（写进纪要，便于现场算实际平均采样周期）</param>
        /// <param name="plcHeartbeatBit">PLC_heartbeat 位号（配置值，用于标出对应位状态）</param>
        /// <param name="mesHeartbeatBit">MES_heartbeat 位号</param>
        /// <param name="readyBit">Read_ready 位号</param>
        /// <param name="completeBit">COMPLETE 位号</param>
        public static string BuildByteSampleSummary(
            int[] histogram, int timeoutMs,
            int plcHeartbeatBit, int mesHeartbeatBit, int readyBit, int completeBit)
        {
            int len = histogram == null ? 0 : Math.Min(256, histogram.Length);
            int total = 0;
            if (histogram != null)
            {
                for (int i = 0; i < len; i++)
                {
                    if (histogram[i] > 0) total += histogram[i];
                }
            }
            string secs = (Math.Max(0, timeoutMs) / 1000.0).ToString("0.#", CultureInfo.InvariantCulture);
            if (total <= 0)
                return "采样纪要：" + secs + "s 内无有效采样（0 次，写线程可能未进入等待分支或每次读位即失败）";

            // 字节值分布：最多列 8 种（现场正常只有 0x00/0x01/0x04/0x05 四种：心跳翻转 × READY）
            var dist = new StringBuilder();
            int kinds = 0;
            int shown = 0;
            for (int v = 0; v < len; v++)
            {
                if (histogram[v] <= 0) continue;
                kinds++;
                if (shown >= 8) continue;
                if (shown > 0) dist.Append('、');
                dist.Append(v.ToString("X2", CultureInfo.InvariantCulture)).Append('×').Append(histogram[v]);
                shown++;
            }
            if (kinds > shown) dist.Append("…共").Append(kinds).Append("种");

            var sb = new StringBuilder();
            sb.Append("采样纪要：").Append(secs).Append("s 内共采样 ").Append(total)
              .Append(" 次；DBB4200 分布 ").Append(dist)
              .Append("；位状态 ");
            sb.Append(DescribeSampleBit(histogram, len, total, plcHeartbeatBit, "PLC心跳")).Append('、');
            sb.Append(DescribeSampleBit(histogram, len, total, mesHeartbeatBit, "MES心跳")).Append('、');
            sb.Append(DescribeSampleBit(histogram, len, total, readyBit, "READY")).Append('、');
            sb.Append(DescribeSampleBit(histogram, len, total, completeBit, "COMPLETE"));
            return sb.ToString();
        }

        /// <summary>某配置位在采样直方图中的状态文本（V3.0.21，供 BuildByteSampleSummary 用）。</summary>
        private static string DescribeSampleBit(int[] histogram, int len, int total, int bit, string label)
        {
            if (bit < 0 || bit > 7) return label + "=位号非法(" + bit + ")";
            int ones = 0;
            for (int v = 0; v < len; v++)
            {
                if (histogram[v] > 0 && (v & (1 << bit)) != 0) ones += histogram[v];
            }
            if (ones == 0) return label + "(位" + bit + ")=恒0";
            if (ones >= total) return label + "(位" + bit + ")=恒1";
            return label + "(位" + bit + ")=变化(" + ones + "/" + total + " 次为1)";
        }

        /// <summary>
        /// 【历史整字节写法，V2.18.7 起正式链路已弃用】True → {0x01,0x00}、False → {0x00,0x00}。
        /// 旧假设是"每个布尔各占一个 Word"，故按首字节 0x01 写；**现场实测已推翻**（4 个布尔共享
        /// DBB4200 的 bit0~bit3），整字节写会覆盖同字节里 MES 的位，正式链路与测试页统一走
        /// <see cref="BuildBooleanBit"/> / S7RelayService 的位写。保留本方法仅供"整字节观察"场景。
        /// </summary>
        public static byte[] BuildBoolean(bool value)
        {
            return new byte[] { (byte)(value ? 0x01 : 0x00), 0x00 };
        }

        /// <summary>
        /// 布尔读回解释（整字节观察）："首字节非零"即 True。数据不足 1 字节返回 false。
        /// 【V2.18.7】共享字节场景必须用 <see cref="ParseBooleanBit"/> 取具体位，
        /// 本方法会把"只有 MES 位为 1"也读成 True（误判）。
        /// </summary>
        public static bool ParseBoolean(byte[] data)
        {
            return data != null && data.Length > 0 && data[0] != 0;
        }

        /// <summary>布尔读回的可读文本（含原始字节，便于现场对照 MES）："1（True）[01 00]"。</summary>
        public static string DescribeBoolean(byte[] data)
        {
            bool v = ParseBoolean(data);
            return (v ? "1（True）" : "0（False）") + " [" + FormatHex(data) + "]";
        }

        /// <summary>
        /// 构建 Barcord 的定长字节（V2.18.9，MES 点表 `String[18]`）：
        /// **标准 S7 String 格式，带 2 字节头**——
        ///   byte[0] = maxLen（字符容量，默认 18，组态常量）
        ///   byte[1] = actLen（实际字符数，0~18）
        ///   byte[2..2+N-1] = ASCII 字符，不足补 0x00
        /// 总长度 = N + 2（默认 20 字节，占 DBB4204~4223）。
        ///
        /// 【为什么必须有头】客户 MES 按 `String[18]` 读取：它先读 maxLen/actLen 再取字符。
        /// 若按 V2.18.8 的"纯 ASCII 无头"写（首字节就是 '0'=0x30=48），MES 会把 48 当 maxLen、
        /// 从第 3 字节开始读 → 条码丢前 2 位、整体错位（现场 `00789A25` 会变成 `789A25`）。
        ///
        /// 【为什么定长写】必须把整段写满（不足补 0x00），否则上一件的长条码会残留尾巴
        /// （上一件 17 位、本件 12 位 → 后 5 位是旧值）。
        ///
        /// 【截断规则】字符数超过 <paramref name="charCapacity"/> 时硬截断（调用方负责记 WARN）；
        /// 非 ASCII 字符由 Encoding.ASCII 落 '?'，不会越界。
        /// </summary>
        /// <param name="text">条码文本（自动 Trim）</param>
        /// <param name="charCapacity">字符容量（S7 String[N] 的 N），默认 18；非法值归一为 18</param>
        public static byte[] BuildBarcodeBytes(string text, int charCapacity = MaxBarcodeChars)
        {
            int cap = NormalizeBarcodeChars(charCapacity);
            var buf = new byte[BarcodeHeaderBytes + cap];
            buf[0] = (byte)cap;   // maxLen：组态时固定，每次重写一遍防被别处覆盖
            string code = (text ?? "").Trim();
            if (code.Length == 0) return buf;   // actLen 已默认 0
            byte[] ascii = Encoding.ASCII.GetBytes(code);
            int len = Math.Min(ascii.Length, cap);
            buf[1] = (byte)len;   // actLen：实际字符数
            Array.Copy(ascii, 0, buf, BarcodeHeaderBytes, len);
            return buf;
        }

        /// <summary>
        /// 解析 Barcord 字节（V2.18.9）：优先按 S7 String 头解析（maxLen/actLen + ASCII），
        /// 头不合法时回退旧裸 ASCII（V2.18.8 期间可能写进现场的旧数据，按"读到首个 0x00"取）。
        /// 空数据/null 返回空串（空安全）。
        /// </summary>
        public static string ParseBarcodeBytes(byte[] data)
        {
            if (data == null || data.Length == 0) return "";

            // ① 标准 S7 String：首字节容量、第二字节实际长度，都要在合法范围且数据够长
            if (data.Length >= BarcodeHeaderBytes)
            {
                int cap = data[0];
                int len = data[1];
                if (cap >= 1 && cap <= MaxBarcodeChars && len <= cap
                    && BarcodeHeaderBytes + len <= data.Length)
                {
                    return Encoding.ASCII.GetString(data, BarcodeHeaderBytes, len).TrimEnd('\0');
                }
            }

            // ② 兼容旧裸 ASCII（无头）：读到首个 0x00 为止
            int n = 0;
            while (n < data.Length && data[n] != 0) n++;
            if (n == 0) return "";
            return Encoding.ASCII.GetString(data, 0, n).TrimEnd('\0');
        }

        /// <summary>
        /// 构建 Result 的 REAL 字节（V2.18.8）：4 字节 IEEE754 单精度、**大端（高字节在前）**。
        /// OK=1 → {3F 80 00 00}、NG=2 → {40 00 00 00}、未出=0 → {00 00 00 00}。
        /// 【红线】不能直接返回 BitConverter.GetBytes（x86 小端会写成 {00 00 80 3F}，
        /// MES 按 REAL 读出来是大数/0），必须在本方法里统一反转成大端。
        /// </summary>
        public static byte[] BuildReal(int value)
        {
            byte[] buf = BitConverter.GetBytes((float)value);
            if (BitConverter.IsLittleEndian) Array.Reverse(buf);
            return buf;
        }

        /// <summary>
        /// 解析 REAL（V2.18.8）：调用方给 4 字节大端，转回 float。
        /// 数据不足 4 字节返回 0（空安全）；只取前 4 字节。
        /// </summary>
        public static float ParseReal(byte[] data)
        {
            if (data == null || data.Length < RealTotalBytes) return 0f;
            var buf = new byte[RealTotalBytes];
            Array.Copy(data, 0, buf, 0, RealTotalBytes);
            if (BitConverter.IsLittleEndian) Array.Reverse(buf);
            return BitConverter.ToSingle(buf, 0);
        }

        /// <summary>
        /// 十六进制字节串解析（手动地址写入用）：
        /// 支持 "01 00"、"0100"、"0x01,0x02"、分号/制表符/换行分隔；大小写不敏感。
        /// 返回 false 时 error 里是给现场看的中文原因。
        /// </summary>
        public static bool TryParseHexBytes(string text, out byte[] data, out string error)
        {
            data = null;
            error = "";
            string s = (text ?? "").Trim();
            if (s.Length == 0)
            {
                error = "请输入十六进制字节（如 01 00）";
                return false;
            }
            // 去掉常见 0x / 0X 前缀写法（"0x01,0x02" 现场很常见）
            s = s.Replace("0x", "").Replace("0X", "");

            string[] parts = s.Split(new[] { ' ', ',', ';', '\t', '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            var list = new List<byte>();
            foreach (string part in parts)
            {
                if (part.Length == 0) continue;
                if (part.Length % 2 != 0)
                {
                    error = $"「{part}」不是偶数位十六进制（每个字节要两位，如 01）";
                    return false;
                }
                for (int i = 0; i < part.Length; i += 2)
                {
                    string hex = part.Substring(i, 2);
                    byte b;
                    if (!byte.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out b))
                    {
                        error = $"「{hex}」不是合法十六进制字节";
                        return false;
                    }
                    list.Add(b);
                }
            }
            if (list.Count == 0)
            {
                error = "没有解析到任何字节";
                return false;
            }
            data = list.ToArray();
            return true;
        }

        /// <summary>字节数组格式化成 "01 00"（日志/读回展示）。</summary>
        public static string FormatHex(byte[] data)
        {
            if (data == null || data.Length == 0) return "（空）";
            var sb = new StringBuilder(data.Length * 3);
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(data[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 按信号类型解释读回的字节（测试页"当前值"列与读回提示共用，禁止各处各写一套）。
        ///   Boolean → "1（True）[01 00]"（整字节口径，旧行为；按位请用带 preset 的重载）
        ///   Real    → "1（OK）[3F 80 00 00]"（1=OK/2=NG，与汇川结果寄存器同一编码）
        ///   Barcode → "「SN」长度=17（S7 String[18]，共 20 字节）"
        /// </summary>
        public static string Describe(S7SignalKind kind, byte[] data)
        {
            if (data == null || data.Length == 0) return "（未读到）";
            switch (kind)
            {
                case S7SignalKind.Boolean:
                    return DescribeBoolean(data);
                case S7SignalKind.Real:
                    float rf = ParseReal(data);
                    string text;
                    if (Math.Abs(rf - 1f) < 0.0001f) text = "1（OK）";
                    else if (Math.Abs(rf - 2f) < 0.0001f) text = "2（NG）";
                    else text = rf.ToString("0.###", CultureInfo.InvariantCulture);
                    return text + " [" + FormatHex(data) + "]";
                case S7SignalKind.Barcode:
                    string code = ParseBarcodeBytes(data);
                    if (code.Length == 0) return "（空条码）[" + FormatHex(data) + "]";
                    return "「" + code + "」长度=" + code.Length
                        + "（S7 String[" + Math.Max(0, data.Length - BarcodeHeaderBytes) + "]，共 " + data.Length + " 字节）";
                default:
                    return FormatHex(data);
            }
        }

        /// <summary>
        /// 按预置信号解释读回字节（V2.18.7，测试页专用）：布尔按 <see cref="S7SignalPreset.Bit"/>
        /// 解析具体某一位并显示整字节（"位1=1（True）[0A]"），其余类型转交
        /// <see cref="Describe(S7SignalKind, byte[])"/>。preset 为 null 时给占位文案。
        /// </summary>
        public static string Describe(S7SignalPreset preset, byte[] data)
        {
            if (preset == null) return "（未读到）";
            if (data == null || data.Length == 0) return "（未读到）";
            if (preset.Kind == S7SignalKind.Boolean && preset.Bit >= 0)
                return DescribeBooleanBit(data, preset.Bit);
            return Describe(preset.Kind, data);
        }

        /// <summary>把界面输入的布尔文本解析为 bool：1/true/on/是 → true；0/false/off/否/空 → false。</summary>
        public static bool TryParseBoolean(string text, out bool value, out string error)
        {
            value = false;
            error = "";
            string s = (text ?? "").Trim();
            if (s.Length == 0) return true;   // 空 = 写 0（清零习惯）
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)
                || s.Equals("on", StringComparison.OrdinalIgnoreCase) || s == "是")
            {
                value = true;
                return true;
            }
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)
                || s.Equals("off", StringComparison.OrdinalIgnoreCase) || s == "否")
            {
                value = false;
                return true;
            }
            error = "布尔值请输入 1/0（或 true/false）";
            return false;
        }
    }
}
