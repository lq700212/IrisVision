using System;
using System.IO;

namespace IrisVision.Utils
{
    /// <summary>
    /// 极简日志：写程序目录 Logs\运行日志_yyyyMMdd.txt，按天一个文件。
    /// 抛异常时把异常对象传入，自动附带动堆栈便于排查。
    /// 采用静态方法 + lock 保证多线程（PLC 轮询/图像监听线程）写文件不打架。
    /// </summary>
    public static class LogHelper
    {
        private static readonly object _lock = new object();
        private static string Dir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");

        /// <summary>
        /// 静态构造：把 Kaleidoscope 库（ThirdParty/kaleidoscope）的日志出口接管到本类。
        ///
        /// 【为什么必须接管（V2.18.2 血泪）】库的默认日志用**常驻 StreamWriter** 打开
        /// `{BaseDirectory}\Logs\运行日志_yyyyMMdd.log`——与本类写的是**同一个文件**。
        /// 常驻流一旦打开（库首次写日志，如 HslAuthorization 授权提示、KxSqliteStore 建库日志），
        /// 它持有写句柄且共享模式不含"允许他人写"，本类的 File.AppendAllText 就会被拒（日志写不进）；
        /// 反过来外部工具/测试脚本读日志也会撞共享冲突（实测：进程冒烟读日志直接 IOException，
        /// 因为库流一直占着文件）。库自带 `LogHelper.LogAction` 桥接设计，宿主接管后它不再落盘，
        /// 全部转发到这里——日志文件恢复"只有本类一个写者"，且库日志也进本项目日志便于现场排查。
        /// 【注意】委托内不能再调用库日志（会递归）；本类 Write 自身吞异常，绝不因日志失败影响业务。
        /// </summary>
        static LogHelper()
        {
            Kaleidoscope.Utils.LogHelper.LogAction = (level, message) => Write(level ?? "INFO", message ?? "");
        }

        /// <summary>写入一条信息日志</summary>
        public static void Info(string message) => Write("INFO", message);

        /// <summary>写入一条警告日志</summary>
        public static void Warn(string message) => Write("WARN", message);

        /// <summary>写入一条错误日志</summary>
        public static void Error(string message) => Write("ERROR", message);

        /// <summary>写入一条错误日志并附带异常堆栈</summary>
        public static void Error(string message, Exception ex) =>
            Write("ERROR", message + "\r\n" + (ex?.ToString() ?? ""));

        private static void Write(string level, string message)
        {
            try
            {
                lock (_lock)
                {
                    Directory.CreateDirectory(Dir);
                    string file = Path.Combine(Dir, $"运行日志_{DateTime.Now:yyyyMMdd}.log");
                    string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
                    File.AppendAllText(file, line + "\r\n");
                }
            }
            catch
            {
                // 日志本身失败不允许影响业务，静默丢弃
            }
        }
    }
}