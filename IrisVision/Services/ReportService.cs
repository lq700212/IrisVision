using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Threading;
using IrisVision.Models;
using IrisVision.Utils;
using Kaleidoscope.Stores;

namespace IrisVision.Services
{
    /// <summary>
    /// 本地数据报表服务（V2.18.2）：按"件 + 点位"两级把检测数据记进本地 SQLite，供现场排查与追溯。
    ///
    /// ┌──────────────────────────────────────────────────────────────────────────────┐
    /// │  协调器（扫码/拍照线程）          ReportService                    SQLite      │
    /// │  ─────────────────────          ─────────────                    ──────      │
    /// │  BeginScanChannel ──BeginPiece──► 新建件上下文（内存）                          │
    /// │  扫码 OK/补录    ──SetSerial───► 补齐本件 SN                                  │
    /// │  每个点位判定完  ──AddStation──► 点位明细入队 ────────────────────► station_report │
    /// │  下一件开始/释放 ──FinishPiece─► 件汇总入队 ──────────────────────► piece_report   │
    /// └──────────────────────────────────────────────────────────────────────────────┘
    ///
    /// 【为什么这么设计】
    ///   1. **不阻塞生产**：所有写库动作只 `Enqueue` 到 Kaleidoscope 的 KxSqliteStore 队列
    ///      （唯一写线程 + 批量事务 + WAL），业务线程微秒级返回。磁盘慢/库损坏/被占用都只
    ///      影响报表自身，扫码与 PLC 握手节拍完全不受影响。
    ///   2. **两级结构**：件级回答"这个 SN 最后是 OK 还是 NG、上下相机各自什么结论"，
    ///      点位级回答"哪个点位 NG、当时切了哪个程序、图存在哪"——排查时不用翻日志。
    ///   3. **件边界复用协调器的扫码请求**：一次 PLC 扫码请求 = 一件产品（与 S7 中转 Aggregate
    ///      口径一致），下一件开始时自动结算上一件，不需要额外的"工件离开"信号。
    ///   4. **MES 点表不改**：MES 只收整件总结果（S7 DB1 DBD4224 REAL），上下相机分结论与逐点位明细
    ///      只进本地报表——这正是"客户极大概率要 SN+总结果、我们自己要排查明细"的落地方式。
    ///
    /// 【线程】BeginPiece/SetSerial/AddStation/FinishPiece 由协调器后台线程调用（加锁保护内存上下文）；
    /// 写库在 KxSqliteStore 自己的写线程；Query 系列由 UI 线程调用（读连接是短连接、不经过写队列）。
    ///
    /// 【生命周期】归 MainForm 所有（BuildServices 创建、热更/关窗 Dispose），协调器只持有引用调用。
    /// </summary>
    public class ReportService : IDisposable
    {
        private readonly ReportConfig _cfg;
        private readonly object _lock = new object();     // 保护当前件上下文（多相机 Task 并发调用）

        private KxSqliteStore _store;                     // SQLite 写线程引擎（库封装）
        private Timer _cleanupTimer;                      // 定期清理过期数据（启动 30s 后首次、之后每天）
        private volatile bool _disposed;

        /// <summary>当前件上下文（内存；下一件开始时结算并替换）。null=尚未开始任何件。</summary>
        private PieceContext _piece;

        /// <summary>库结构版本（改表结构时 +1，写进 DbMeta 便于现场排查）。</summary>
        private const int SchemaVersion = 1;

        // ── 建表 SQL（IF NOT EXISTS：旧库升级无损，新增列走 EnsureColumn/迁移）──
        private static readonly string[] CreateTableSqls =
        {
            // 件级：一行 = 一件产品。结果编码与 PLC/MES 一致：0=无/未出，1=OK，2=NG。
            @"CREATE TABLE IF NOT EXISTS piece_report (
                id            INTEGER PRIMARY KEY,
                sn            TEXT    NOT NULL DEFAULT '',
                model         TEXT    NOT NULL DEFAULT '',
                started_at    TEXT    NOT NULL DEFAULT '',
                finished_at   TEXT    NOT NULL DEFAULT '',
                upper_result  INTEGER NOT NULL DEFAULT 0,
                lower_result  INTEGER NOT NULL DEFAULT 0,
                total_result  INTEGER NOT NULL DEFAULT 0,
                station_count INTEGER NOT NULL DEFAULT 0,
                ok_count      INTEGER NOT NULL DEFAULT 0,
                ng_count      INTEGER NOT NULL DEFAULT 0,
                duration_ms   INTEGER NOT NULL DEFAULT 0
            )",
            "CREATE INDEX IF NOT EXISTS idx_piece_started ON piece_report(started_at)",
            "CREATE INDEX IF NOT EXISTS idx_piece_sn ON piece_report(sn)",

            // 点位级：一行 = 一次拍照判定。piece_id 关联件级 id（同一件的明细一起查）。
            @"CREATE TABLE IF NOT EXISTS station_report (
                id           INTEGER PRIMARY KEY AUTOINCREMENT,
                piece_id     INTEGER NOT NULL DEFAULT 0,
                sn           TEXT    NOT NULL DEFAULT '',
                camera_index INTEGER NOT NULL DEFAULT 0,
                camera_name  TEXT    NOT NULL DEFAULT '',
                station_no   INTEGER NOT NULL DEFAULT 0,
                program_no   INTEGER NOT NULL DEFAULT -1,
                result       INTEGER NOT NULL DEFAULT 0,
                duration_ms  INTEGER NOT NULL DEFAULT 0,
                image_path   TEXT    NOT NULL DEFAULT '',
                created_at   TEXT    NOT NULL DEFAULT ''
            )",
            "CREATE INDEX IF NOT EXISTS idx_station_piece ON station_report(piece_id)",
            "CREATE INDEX IF NOT EXISTS idx_station_sn ON station_report(sn)"
        };

        /// <summary>用配置创建服务（MainForm.BuildServices 传入 _config.Report）。</summary>
        public ReportService(ReportConfig cfg)
        {
            _cfg = cfg ?? new ReportConfig();
        }

        /// <summary>库是否就绪（false=未启用/建库失败，写入全部安全 no-op）。</summary>
        public bool IsReady => _store != null && _store.IsReady;

        /// <summary>数据库文件完整路径（界面展示/排查用；未启动时为空）。</summary>
        public string DbFilePath => _store?.DbFilePath ?? "";

        /// <summary>
        /// 报表窗口单次查询的显示上限（来自 <see cref="ReportConfig.MaxRows"/>，已归一化到
        /// 1~<see cref="ReportConfig.MaxRowsLimit"/>）。窗口查询与"是否达到上限"文案共用本属性，
        /// 禁止界面再写死数字（V2.18.4 前硬编码 2000/5000，与配置脱节）。
        /// </summary>
        public int MaxRows => NormalizeMaxRows(_cfg.MaxRows);

        /// <summary>
        /// 把显示上限配置归一化到合法区间（纯函数，便于回归测试）：
        /// 0/负数 → 默认 5000（配置填错不应让报表查不出数据，也不应无限查询）；
        /// 超过硬顶 → 50000（防手改 json 成 100 万把界面拖死）；其余原样。
        /// </summary>
        public static int NormalizeMaxRows(int configured)
        {
            if (configured <= 0) return ReportConfig.DefaultMaxRows;
            return Math.Min(ReportConfig.MaxRowsLimit, configured);
        }

        /// <summary>
        /// 启动报表存储（建目录建库建表 + 起写线程 + 起清理定时器）。
        /// 未启用或建库失败只记日志、不抛异常——报表故障绝不能让生产程序起不来。
        /// </summary>
        public void Start()
        {
            if (_disposed) return;
            if (!_cfg.Enabled)
            {
                LogHelper.Info("本地数据报表未启用（report.enabled=false），不记录检测数据");
                return;
            }

            string dbPath = ResolveDbPath(_cfg.DbPath);
            try
            {
                _store = new KxSqliteStore(dbPath, SchemaVersion, CreateTableSqls);
                // 把库内日志桥接到本程序日志（否则库的启动/失败信息写到它自己的默认出口，现场看不到）
                _store.Log = msg => LogHelper.Info("[报表] " + msg);
                if (!_store.Register())
                {
                    LogHelper.Warn($"本地数据报表启动失败（写库不可用，检测流程不受影响）：{dbPath}");
                    _store = null;
                    return;
                }
                LogHelper.Info($"本地数据报表已启动：{dbPath}（保留 {(_cfg.KeepDays > 0 ? _cfg.KeepDays + " 天" : "永久")}）");

                // 清理定时器：启动 30 秒后首次（避开程序启动高峰），之后每 24 小时一次。
                // 线程池线程执行，绝不占 UI；清理失败只记日志。
                _cleanupTimer = new Timer(CleanupTick, null, 30000, 24 * 60 * 60 * 1000);
            }
            catch (Exception ex)
            {
                LogHelper.Error("本地数据报表初始化异常（检测流程不受影响）", ex);
                _store = null;
            }
        }

        /// <summary>
        /// 开始新的一件（协调器 BeginScanChannel 收到 PLC 扫码请求时调用）。
        /// 会把上一件未结算的记录先结算掉（下一件开始 = 上一件结束，与 S7 Aggregate 的件边界一致）。
        /// </summary>
        /// <param name="model">当前产品型号（写入件记录，便于按型号统计）。</param>
        /// <param name="targetStations">本件预计点位总数（0=未知，仅作记录用）。</param>
        public void BeginPiece(string model, int targetStations)
        {
            if (!IsReady || _disposed) return;
            lock (_lock)
            {
                FinishPieceNoLock();   // 上一件收尾（若存在）
                _piece = new PieceContext
                {
                    Id = DateTime.UtcNow.Ticks,   // 件 id 用 UTC ticks：业务侧生成，不等库自增（异步写拿不到自增值）
                    Sn = "",
                    Model = model ?? "",
                    StartedAt = DateTime.Now,
                    TargetStations = Math.Max(0, targetStations)
                };
            }
        }

        /// <summary>
        /// 补齐当前件的 SN（协调器扫码 OK / 人工补录时调用）。
        /// 必须在点位结果之前调用——点位明细里的 SN 取自这里（否则该件明细 sn 为空）。
        /// </summary>
        public void SetSerial(string sn)
        {
            if (!IsReady || _disposed) return;
            lock (_lock)
            {
                if (_piece == null) return;   // 没有 BeginPiece（旧调用路径/单测）→ 忽略，绝不新建半截件
                _piece.Sn = (sn ?? "").Trim();
            }
        }

        /// <summary>
        /// 记录一个点位的拍照判定（协调器 DoCameraShot 的 finally 里调用，任何路径都会记一条）。
        /// </summary>
        /// <param name="cameraIndex">相机列表下标（0=上相机、1=下相机，与现场"前上后下"铺排一致；
        /// ≥2 的相机只记点位明细、不参与上下相机汇总）。</param>
        /// <param name="cameraName">相机名（配置名，空则协调器已兜底成"相机N"）。</param>
        /// <param name="stationNo">相机点位号（与存图文件名 {点位} 一致）。</param>
        /// <param name="programNo">本点位切到的程序号（-1=未切换）。</param>
        /// <param name="isOk">判定结果（失败路径传 false → 记 NG，反映"这个点位没拍成"）。</param>
        /// <param name="durationMs">本点位从触发到收尾的耗时毫秒（含取图归档）。</param>
        /// <param name="imagePath">归档后的图片路径（无图传 null/空）。</param>
        public void AddStation(int cameraIndex, string cameraName, int stationNo, int programNo,
                               bool isOk, int durationMs, string imagePath)
        {
            if (!IsReady || _disposed) return;
            long pieceId;
            string sn;
            lock (_lock)
            {
                if (_piece == null) return;   // 未 BeginPiece：不记录半截数据（保持"件→点位"结构完整）
                _piece.StationCount++;
                if (isOk) _piece.OkCount++;
                else _piece.NgCount++;
                if (cameraIndex == 0)
                {
                    _piece.UpperCount++;
                    if (!isOk) _piece.UpperNg = true;
                }
                else if (cameraIndex == 1)
                {
                    _piece.LowerCount++;
                    if (!isOk) _piece.LowerNg = true;
                }
                pieceId = _piece.Id;
                sn = _piece.Sn;
            }

            // 闭包捕获值：入队后异步执行，必须在入队前把可变字段读成局部变量（不能捕获 _piece 对象）
            string camName = cameraName ?? "";
            string img = imagePath ?? "";
            string createdAt = FormatTime(DateTime.Now);
            int result = isOk ? 1 : 2;
            int dur = Math.Max(0, durationMs);
            int prog = programNo;

            _store.Enqueue(new KxDbAction
            {
                Name = "点位报表",
                Run = cmd =>
                {
                    cmd.CommandText =
                        "INSERT INTO station_report (piece_id,sn,camera_index,camera_name,station_no," +
                        "program_no,result,duration_ms,image_path,created_at) " +
                        "VALUES (@piece_id,@sn,@camera_index,@camera_name,@station_no,@program_no," +
                        "@result,@duration_ms,@image_path,@created_at)";
                    cmd.Parameters.Clear();
                    cmd.Parameters.AddWithValue("@piece_id", pieceId);
                    cmd.Parameters.AddWithValue("@sn", sn);
                    cmd.Parameters.AddWithValue("@camera_index", cameraIndex);
                    cmd.Parameters.AddWithValue("@camera_name", camName);
                    cmd.Parameters.AddWithValue("@station_no", stationNo);
                    cmd.Parameters.AddWithValue("@program_no", prog);
                    cmd.Parameters.AddWithValue("@result", result);
                    cmd.Parameters.AddWithValue("@duration_ms", dur);
                    cmd.Parameters.AddWithValue("@image_path", img);
                    cmd.Parameters.AddWithValue("@created_at", createdAt);
                    return cmd.ExecuteNonQuery();
                }
            });
        }

        /// <summary>
        /// 结算当前件（协调器 Dispose / 报表服务 Dispose 时兜底调用；正常路径由下一件 BeginPiece 自动触发）。
        /// </summary>
        public void FinishPiece()
        {
            if (!IsReady || _disposed) return;
            lock (_lock) { FinishPieceNoLock(); }
        }

        /// <summary>结算当前件（调用方已持 _lock）。写一条件级记录并入队，然后清空上下文。</summary>
        private void FinishPieceNoLock()
        {
            var p = _piece;
            _piece = null;
            if (p == null || _store == null) return;
            // 一件点位都没拍的（扫码就中断/PLC 复位后无相机请求）不记——避免报表里全是空件干扰查询
            if (p.StationCount <= 0) return;

            int upper = p.UpperCount == 0 ? 0 : (p.UpperNg ? 2 : 1);
            int lower = p.LowerCount == 0 ? 0 : (p.LowerNg ? 2 : 1);
            int total = p.NgCount > 0 ? 2 : (p.OkCount > 0 ? 1 : 0);
            string finishedAt = FormatTime(DateTime.Now);
            int durationMs = (int)Math.Max(0, (DateTime.Now - p.StartedAt).TotalMilliseconds);

            long id = p.Id;
            string sn = p.Sn ?? "";
            string model = p.Model ?? "";
            string startedAt = FormatTime(p.StartedAt);
            int stationCount = p.StationCount;
            int okCount = p.OkCount;
            int ngCount = p.NgCount;

            _store.Enqueue(new KxDbAction
            {
                Name = "件报表",
                Run = cmd =>
                {
                    cmd.CommandText =
                        "INSERT INTO piece_report (id,sn,model,started_at,finished_at,upper_result," +
                        "lower_result,total_result,station_count,ok_count,ng_count,duration_ms) " +
                        "VALUES (@id,@sn,@model,@started_at,@finished_at,@upper_result,@lower_result," +
                        "@total_result,@station_count,@ok_count,@ng_count,@duration_ms)";
                    cmd.Parameters.Clear();
                    cmd.Parameters.AddWithValue("@id", id);
                    cmd.Parameters.AddWithValue("@sn", sn);
                    cmd.Parameters.AddWithValue("@model", model);
                    cmd.Parameters.AddWithValue("@started_at", startedAt);
                    cmd.Parameters.AddWithValue("@finished_at", finishedAt);
                    cmd.Parameters.AddWithValue("@upper_result", upper);
                    cmd.Parameters.AddWithValue("@lower_result", lower);
                    cmd.Parameters.AddWithValue("@total_result", total);
                    cmd.Parameters.AddWithValue("@station_count", stationCount);
                    cmd.Parameters.AddWithValue("@ok_count", okCount);
                    cmd.Parameters.AddWithValue("@ng_count", ngCount);
                    cmd.Parameters.AddWithValue("@duration_ms", durationMs);
                    return cmd.ExecuteNonQuery();
                }
            });
        }

        // ==================================================================
        // 查询（UI 线程调用；读连接是短连接，不走写队列，不会与写线程抢事务）
        // ==================================================================

        /// <summary>
        /// 按条件查询件级记录（报表窗口用）。
        /// </summary>
        /// <param name="from">开始时间（含，本地时间）</param>
        /// <param name="to">结束时间（含，本地时间）</param>
        /// <param name="snKeyword">SN 关键字（模糊匹配，空=不限）</param>
        /// <param name="limit">
        /// 最多返回条数（新的在前）；传 0/负数 = 用配置的 <see cref="MaxRows"/>。
        /// 无论如何都会再钳到 1~<see cref="ReportConfig.MaxRowsLimit"/>，绝不允许一次拉全库。
        /// </param>
        public List<PieceReportRow> QueryPieces(DateTime from, DateTime to, string snKeyword, int limit)
        {
            var list = new List<PieceReportRow>();
            if (!IsReady || _disposed) return list;
            string kw = (snKeyword ?? "").Trim();
            int max = limit <= 0 ? MaxRows : NormalizeMaxRows(limit);
            return _store.ExecReadList(cmd =>
            {
                cmd.CommandText =
                    "SELECT id,sn,model,started_at,finished_at,upper_result,lower_result,total_result," +
                    "station_count,ok_count,ng_count,duration_ms FROM piece_report " +
                    "WHERE started_at >= @from AND started_at <= @to" +
                    (kw.Length > 0 ? " AND sn LIKE @kw" : "") +
                    " ORDER BY started_at DESC LIMIT @limit";
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("@from", FormatTime(from));
                cmd.Parameters.AddWithValue("@to", FormatTime(to));
                if (kw.Length > 0) cmd.Parameters.AddWithValue("@kw", "%" + kw + "%");
                cmd.Parameters.AddWithValue("@limit", max);
                var result = new List<PieceReportRow>();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new PieceReportRow
                        {
                            Id = reader.GetInt64(0),
                            Sn = reader.IsDBNull(1) ? "" : reader.GetString(1),
                            Model = reader.IsDBNull(2) ? "" : reader.GetString(2),
                            StartedAt = reader.IsDBNull(3) ? "" : reader.GetString(3),
                            FinishedAt = reader.IsDBNull(4) ? "" : reader.GetString(4),
                            UpperResult = reader.GetInt32(5),
                            LowerResult = reader.GetInt32(6),
                            TotalResult = reader.GetInt32(7),
                            StationCount = reader.GetInt32(8),
                            OkCount = reader.GetInt32(9),
                            NgCount = reader.GetInt32(10),
                            DurationMs = reader.GetInt32(11)
                        });
                    }
                }
                return result;
            });
        }

        /// <summary>查询某件产品的全部点位明细（报表窗口选中件级行时调用）。</summary>
        public List<StationReportRow> QueryStations(long pieceId)
        {
            var list = new List<StationReportRow>();
            if (!IsReady || _disposed) return list;
            return _store.ExecReadList(cmd =>
            {
                cmd.CommandText =
                    "SELECT id,piece_id,sn,camera_index,camera_name,station_no,program_no,result," +
                    "duration_ms,image_path,created_at FROM station_report " +
                    "WHERE piece_id = @piece_id ORDER BY id ASC";
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("@piece_id", pieceId);
                var result = new List<StationReportRow>();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        result.Add(new StationReportRow
                        {
                            Id = reader.GetInt64(0),
                            PieceId = reader.GetInt64(1),
                            Sn = reader.IsDBNull(2) ? "" : reader.GetString(2),
                            CameraIndex = reader.GetInt32(3),
                            CameraName = reader.IsDBNull(4) ? "" : reader.GetString(4),
                            StationNo = reader.GetInt32(5),
                            ProgramNo = reader.GetInt32(6),
                            Result = reader.GetInt32(7),
                            DurationMs = reader.GetInt32(8),
                            ImagePath = reader.IsDBNull(9) ? "" : reader.GetString(9),
                            CreatedAt = reader.IsDBNull(10) ? "" : reader.GetString(10)
                        });
                    }
                }
                return result;
            });
        }

        // ==================================================================
        // 过期清理
        // ==================================================================

        /// <summary>
        /// 清理定时器回调（线程池线程）：删除早于 KeepDays 的件/点位记录。
        /// KeepDays<=0 表示永不清理，直接跳过。删除走 Solo 独占事务（不拖慢正常写入）。
        /// </summary>
        private void CleanupTick(object state)
        {
            if (_disposed || !IsReady) return;
            int days = _cfg.KeepDays;
            if (days <= 0) return;
            string cutoff = FormatTime(DateTime.Now.AddDays(-days));
            try
            {
                _store.Enqueue(new KxDbAction
                {
                    Name = "报表过期清理",
                    Solo = true,
                    Run = cmd =>
                    {
                        int total = 0;
                        cmd.Parameters.Clear();
                        cmd.CommandText = "DELETE FROM station_report WHERE created_at < @cutoff";
                        cmd.Parameters.AddWithValue("@cutoff", cutoff);
                        total += cmd.ExecuteNonQuery();
                        cmd.Parameters.Clear();
                        cmd.CommandText = "DELETE FROM piece_report WHERE started_at < @cutoff";
                        cmd.Parameters.AddWithValue("@cutoff", cutoff);
                        total += cmd.ExecuteNonQuery();
                        if (total > 0) LogHelper.Info($"本地数据报表：已清理 {cutoff} 之前的记录 {total} 条（保留 {days} 天）");
                        return total;
                    }
                });
            }
            catch (Exception ex)
            {
                LogHelper.Warn("本地数据报表清理失败（不影响记录）：" + ex.Message);
            }
        }

        // ==================================================================
        // 工具
        // ==================================================================

        /// <summary>时间统一格式（字符串比较即时间比较，SQLite 里可直接 WHERE/ORDER BY）。</summary>
        private static string FormatTime(DateTime t)
        {
            return t.ToString("yyyy-MM-dd HH:mm:ss.fff");
        }

        /// <summary>
        /// 解析数据库路径：相对路径挂在 exe 目录下（与 Config/appconfig.json 同级）；
        /// 绝对路径原样使用。空值回落默认 `Config/report.db`。
        /// </summary>
        private static string ResolveDbPath(string path)
        {
            string p = (path ?? "").Trim();
            if (p.Length == 0) p = "Config/report.db";
            return Path.IsPathRooted(p)
                ? p
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, p);
        }

        /// <summary>
        /// 释放服务：先结算未完成的件（尽量不丢数据），再停清理定时器、关写队列（排干后关库）。
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            // FinishPiece 内部有 _disposed 检查，所以要先结算再置位
            try { FinishPiece(); } catch { }
            _disposed = true;
            try { _cleanupTimer?.Dispose(); } catch { }
            _cleanupTimer = null;
            try { _store?.Dispose(); } catch { }
            _store = null;
        }

        /// <summary>当前件的内存上下文（不落盘的一级缓存）。</summary>
        private sealed class PieceContext
        {
            public long Id;
            public string Sn = "";
            public string Model = "";
            public DateTime StartedAt;
            public int TargetStations;

            public int StationCount;
            public int OkCount;
            public int NgCount;

            /// <summary>上相机（列表第 1 台）已拍点位数与是否出现过 NG。</summary>
            public int UpperCount;
            public bool UpperNg;

            /// <summary>下相机（列表第 2 台）已拍点位数与是否出现过 NG。</summary>
            public int LowerCount;
            public bool LowerNg;
        }
    }

    /// <summary>件级报表行（DataGridView 直接绑定属性）。结果编码：0=无，1=OK，2=NG。</summary>
    public class PieceReportRow
    {
        public long Id { get; set; }
        public string Sn { get; set; } = "";
        public string Model { get; set; } = "";
        public string StartedAt { get; set; } = "";
        public string FinishedAt { get; set; } = "";
        public int UpperResult { get; set; }
        public int LowerResult { get; set; }
        public int TotalResult { get; set; }
        public int StationCount { get; set; }
        public int OkCount { get; set; }
        public int NgCount { get; set; }
        public int DurationMs { get; set; }
    }

    /// <summary>点位级报表行。结果编码：1=OK，2=NG。</summary>
    public class StationReportRow
    {
        public long Id { get; set; }
        public long PieceId { get; set; }
        public string Sn { get; set; } = "";
        public int CameraIndex { get; set; }
        public string CameraName { get; set; } = "";
        public int StationNo { get; set; }
        public int ProgramNo { get; set; }
        public int Result { get; set; }
        public int DurationMs { get; set; }
        public string ImagePath { get; set; } = "";
        public string CreatedAt { get; set; } = "";
    }
}
