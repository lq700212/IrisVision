#if DEBUG
using System;
using System.Text;

namespace IrisVision.Services
{
    /// <summary>
    /// 【仅 Debug 编译】托管侧的型号寄存器打包兜底实现（V3.0.24 新增）。
    ///
    /// 【为什么单独放一个文件、并且整个文件被 #if DEBUG 包住】
    ///   协议语义（型号怎么打进寄存器、每寄存器几个字节、谁在前）属于**协议规则**，
    ///   按 V3.0.22 起的红线，规则只允许写在 native（KxSecurityNative 序号 26
    ///   `KxLicPlcPackModel`）里 —— 托管程序集被脱壳也读不到，改托管代码也改不动语义。
    ///   之前这份规则在 `PlcService.PackAsciiToRegisters` 里还有一份**托管兜底副本**，
    ///   发布版也带着它 → 承诺打折（逆向者读托管 IL 就能看懂型号打包规则）。
    ///   V3.0.24 起：兜底副本只存在于 **Debug 构建**（本文件整体被 #if DEBUG 包住），
    ///   **Release 编译期被完全剔除** → 发布产物里不存在第二份协议规则。
    ///   （本文件在 Release 下编译出**零个类型**，所以 `PlcService` 里的引用点也必须
    ///   一并放在 #if DEBUG 分支内，否则 Release 会编译不过。）
    ///
    /// 【为什么 Debug 还要留】
    ///   开发机上可能还没编译出 `KxSecurityNative.dll`（首次拉代码、或 native 构建失败），
    ///   没有兜底会让开发机完全写不了型号、卡在"PLC 读不到型号"。Debug 是研发自用、
    ///   不上现场，留一份等价实现保证开发链路可用是合理的；**发布版一律没有**。
    ///
    /// 【与 native 是否等价】
    ///   等价，且由回归用例逐字节比对守着（TestRunner ㊷ 组：native 结果 vs 本类结果）。
    ///   口径：每寄存器 2 个 ASCII 字符、**高字节=前一字符、低字节=后一字符**，
    ///   尾部补 0x00，超长截断，非 ASCII 字符替成 '?'(0x3F)。
    /// </summary>
    internal static class PlcModelPackFallback
    {
        /// <summary>
        /// 把字符串按协议打包成寄存器数组（与 native `KxLicPlcPackModel` 同口径）。
        /// </summary>
        /// <param name="text">待写入的字符串（null 安全，按空串处理=全 0）</param>
        /// <param name="regCount">目标寄存器个数（调用方已钳位 1~20）</param>
        /// <returns>长度 = regCount 的寄存器数组；regCount 非法时返回空数组</returns>
        internal static ushort[] Pack(string text, int regCount)
        {
            if (regCount <= 0) return new ushort[0];

            ushort[] regs = new ushort[regCount];
            byte[] bytes = Encoding.ASCII.GetBytes(text ?? "");
            int charCount = Math.Min(bytes.Length, regCount * 2);
            for (int i = 0; i < charCount; i++)
            {
                ushort v = bytes[i];              // 单字节 ASCII，直接放进高字节；低字节留 0x00
                if (i % 2 == 0)
                    regs[i / 2] = (ushort)(v << 8); // 高字节=前一字符
                else
                    regs[i / 2] |= v;                // 低字节=后一字符
            }
            return regs;
        }
    }
}
#endif
