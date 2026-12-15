using System;

namespace IrisVision.Utils
{
    /// <summary>
    /// 日志薄转发层（V3.0.5 起日志写入集中在库内唯一一处）。
    ///
    /// 【现在的分工】
    ///   ① 真正写文件的实现只有一份 = 库 `Kaleidoscope.Utils.LogHelper`
    ///      （每条"打开-追写-关闭"、写完即释放句柄、UTF-8 with BOM +
    ///       FileShare.ReadWrite|Delete，详见库内该类头注释）。
    ///   ② 本类**不再打开任何文件、不再自己拼时间戳/加锁**，只把四个方法原样转给库。
    ///      保留它是因为全工程 257 处调用点（ProductionCoordinator/MainForm/S7RelayService…）
    ///      用的是 `IrisVision.Utils.LogHelper.Info/Warn/Error`，转发层让调用点零改动。
    ///
    /// 【为什么删掉原来的自建写入（原实现每次 File.AppendAllText）】
    ///   宿主的 `File.AppendAllText` 与库的写入**是同一个文件**：两边各写各的会互相踩
    ///   （V2.18.2 当初就是为了绕开库占用文件，才让宿主"接管"库日志出口）。
    ///   V3.0.5 把库改成"写完即关 + 共享放开 + 带 BOM"，编码与并发问题一起消失，
    ///   于是"接管"这层补丁不再需要——日志只剩一个写者（库），宿主只转发。
    ///   **不要**再把 `Kaleidoscope.Utils.LogHelper.LogAction` 指回本类：那会让库放弃落盘、
    ///   等于又回到"两套实现"的老路。
    ///
    /// 【日志本身失败绝不影响业务】库内 Write 已整体 try/catch 静默丢弃，本类无需再兜。
    /// </summary>
    public static class LogHelper
    {
        /// <summary>写入一条信息日志</summary>
        public static void Info(string message) => Kaleidoscope.Utils.LogHelper.Info(message);

        /// <summary>写入一条警告日志</summary>
        public static void Warn(string message) => Kaleidoscope.Utils.LogHelper.Warn(message);

        /// <summary>写入一条错误日志</summary>
        public static void Error(string message) => Kaleidoscope.Utils.LogHelper.Error(message);

        /// <summary>写入一条错误日志并附带异常堆栈</summary>
        public static void Error(string message, Exception ex) =>
            Kaleidoscope.Utils.LogHelper.Error(message, ex);
    }
}
