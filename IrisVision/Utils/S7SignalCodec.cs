using System;
using System.Collections.Generic;
using System.Text;
using IrisVision.Models;

namespace IrisVision.Utils
{
    /// <summary>
    /// S7 信号类型（开发者模式"西门子 PLC"测试页用，V2.18.6；V2.18.7 布尔改按位）。
    ///   - Boolean：**1 个位**（V2.18.7 起，4 个布尔共享 DBB4200 的 D4200.0~.3；
    ///     写位只改自己那一位，不会清掉 MES 的位）；
    ///   - Barcode：22 字节 S7 String（头 2 字节 + 字符区），指南 4.3/4.4；
    ///   - Word   ：2 字节大端无符号整数（Result，指南 7.5）。
    /// </summary>
    public enum S7SignalKind
    {
        /// <summary>布尔量（PLC_heartbeat / MES_heartbeat / Read_ready / Read_compl，各占一位）</summary>
        Boolean = 0,
        /// <summary>条码（S7 String，22 字节）</summary>
        Barcode = 1,
        /// <summary>字（大端 Word，如 Result）</summary>
        Word = 2
    }

    /// <summary>
    /// 一条"预置信号"（V2.18.6）：开发者模式西门子测试页表格的一行。
    /// 偏移/位号取自当前 s7Relay 配置（V2.18.7 默认 4200.0~.3 / 条码 4204 / 判定 4214），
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
                    case S7SignalKind.Barcode: return "S7 String";
                    default: return "Word";
                }
            }
        }
    }

    /// <summary>
    /// S7 信号编解码纯函数（V2.18.6）。
    ///
    /// 【为什么单独抽出来】开发者模式要做到"傻瓜式发信号"，窗体里不能各写一套字节组装：
    ///   布尔写错成 Word=1（{0x00,0x01}）会让 MES 永远读到 False（指南 4.2.2 的头号坑）；
    ///   条码不按 S7 String 结构写（缺 2 字节头）MES 读到乱码（指南 4.3）；
    ///   Result 用 BitConverter 会写成小端（指南 7.5 明令禁止）。
    /// 全部收口到这里，窗体只调这些方法；同时它们是纯函数，回归用例可直接覆盖
    /// （见 .opencode/skills/irisvision-test/scripts/TestRunner.cs）。
    ///
    /// 【与正式链路的一致性】布尔位/条码/Word 的字节规则与 Services/S7RelayService 的
    /// WriteBitNoLock / WriteBarcodeNoLock / WriteResultNoLock 完全一致；区别只是正式链路
    /// 用配置偏移、这里允许传任意偏移（测试页可打手动输入的地址）。
    /// 【V2.18.7】布尔改为"共享字节 + 位号"：位修改一律走 <see cref="BuildBooleanBit"/>，
    /// 绝不整字节覆盖（否则会清掉 MES 写在同一字节里的 heartbeat/COMPLETE 位）。
    /// </summary>
    public static class S7SignalCodec
    {
        /// <summary>DB1 容量（字节）：指南 4.1 现场固定 Array[0..8431] of Byte。</summary>
        public const int Db1Size = 8432;

        /// <summary>S7 String 总占用（22 字节：头 2 + 字符区 20）。</summary>
        public const int S7StringTotalBytes = 22;

        /// <summary>S7 String 头里声明的最大长度（MES 点表 S7STRING4204,20）。</summary>
        public const int S7StringDeclaredMax = 20;

        /// <summary>
        /// 构建开发者模式测试页的 6 条预置信号（MES 点表 + 4.2.1 实际点位）。
        /// 偏移/位号全部取自 <paramref name="cfg"/>（当前现场配置），所以设置页改过地址后这里自动跟随。
        /// 【V2.18.7 变更】4 个布尔改为"共享字节 + 各自位号"（默认 4200.0~.3），
        /// 与 MES 点表 D4200.0~D4200.3 一一对应。
        /// </summary>
        public static List<S7SignalPreset> BuildPresets(S7RelayConfig cfg)
        {
            var c = cfg ?? new S7RelayConfig();
            return new List<S7SignalPreset>
            {
                new S7SignalPreset("PLC_heartbeat", "PLC_heartbit", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.PlcHeartbeatBit),
                new S7SignalPreset("MES_heartbeat", "MES_heartbit", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.MesHeartbeatBit),
                new S7SignalPreset("Read_ready", "READY", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.ReadReadyBit),
                new S7SignalPreset("Read_compl", "COMPLETE", c.BoolByteOffset, 1, S7SignalKind.Boolean, c.ReadCompleteBit),
                new S7SignalPreset("Barcord", "BARCODE", c.BarcodeOffset, S7StringTotalBytes, S7SignalKind.Barcode),
                new S7SignalPreset("Result", "RESULT", c.ResultOffset, 2, S7SignalKind.Word)
            };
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
        /// 构建 Word 的 2 字节（大端，高字节在前；指南 7.5 明令禁止 BitConverter.GetBytes）。
        /// 值钳到 0~65535（Word 是 16 位无符号）。
        /// </summary>
        public static byte[] BuildWord(int value)
        {
            int v = value;
            if (v < 0) v = 0;
            if (v > 65535) v = 65535;
            return new byte[] { (byte)((v >> 8) & 0xFF), (byte)(v & 0xFF) };
        }

        /// <summary>解析大端 Word（数据不足 2 字节返回 0；只取前 2 字节）。</summary>
        public static int ParseWord(byte[] data)
        {
            if (data == null || data.Length < 2) return 0;
            return ((data[0] & 0xFF) << 8) | (data[1] & 0xFF);
        }

        /// <summary>
        /// 构建 S7 String（22 字节，指南 4.3/7.4）：
        ///   buf[0]=最大长度（固定 20）、buf[1]=实际长度、buf[2..21]=ASCII。
        /// 字符按 <paramref name="maxChars"/> 硬截断（默认 18：超长会写坏相邻区，且按 S7 String 布局
        /// 即使 18 字符也与 Result（4214~4215）重叠——点表本身的地址冲突，需与 MES 方确认，见指南 4.4）。
        /// 规则与 S7RelayService.WriteBarcodeNoLock 完全一致。
        /// </summary>
        public static byte[] BuildS7String(string text, int maxChars = 18)
        {
            var buf = new byte[S7StringTotalBytes];
            buf[0] = (byte)S7StringDeclaredMax;
            string code = (text ?? "").Trim();
            int limit = Math.Max(1, Math.Min(20, maxChars));
            if (code.Length > limit) code = code.Substring(0, limit);
            buf[1] = (byte)code.Length;                       // 实际长度（字符数）
            if (code.Length > 0)
            {
                // 与正式服务同一编码：Encoding.ASCII（非 ASCII 字符落 '?'，不会越界）
                byte[] ascii = Encoding.ASCII.GetBytes(code);
                Array.Copy(ascii, 0, buf, 2, Math.Min(ascii.Length, S7StringDeclaredMax));
            }
            return buf;
        }

        /// <summary>
        /// 解析 S7 String 的条码文本（读回展示用）。
        /// 越界防御：实际长度超过数据长度时按可用长度截断（DB1 被写脏也不会抛异常）。
        /// </summary>
        public static string ParseS7String(byte[] data, out int actualLength)
        {
            actualLength = 0;
            if (data == null || data.Length < 3) return "";
            int len = data[1];
            int available = data.Length - 2;
            if (len > available) len = available;
            if (len <= 0) return "";
            actualLength = len;
            string text = Encoding.ASCII.GetString(data, 2, len);
            return text.TrimEnd('\0');
        }

        /// <summary>解析 S7 String 的条码文本（不要长度时用）。</summary>
        public static string ParseS7String(byte[] data)
        {
            int ignored;
            return ParseS7String(data, out ignored);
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
        ///   Word    → "1（OK）[00 01]"（1=OK/2=NG，与汇川、S7 Result 同一编码）
        ///   Barcode → "「SN」长度=12 [头 14 0C ...]"（只展示头 2 字节 + 文本，避免表格撑爆）
        /// </summary>
        public static string Describe(S7SignalKind kind, byte[] data)
        {
            if (data == null || data.Length == 0) return "（未读到）";
            switch (kind)
            {
                case S7SignalKind.Boolean:
                    return DescribeBoolean(data);
                case S7SignalKind.Word:
                    int v = ParseWord(data);
                    string text = v == 1 ? "1（OK）" : v == 2 ? "2（NG）" : v + "";
                    return text + " [" + FormatHex(data) + "]";
                case S7SignalKind.Barcode:
                    int len;
                    string code = ParseS7String(data, out len);
                    if (len <= 0) return "（空条码）[" + FormatHex(data) + "]";
                    return "「" + code + "」长度=" + len
                        + " [头 " + data[0].ToString("X2") + " " + data[1].ToString("X2") + "]";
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
