using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace IrisVision.Utils
{
    /// <summary>
    /// 配置存取：把 AppConfig 读写到程序目录 Config/appconfig.json。
    ///
    /// 【设计说明】
    ///   1. 首次运行无配置文件时，用模型自带默认值重建并把默认配置落盘，方便现场看着改；
    ///   2. 序列化时忽略值为 null 的字段、使用缩进格式，人工可读；
    ///   3. 保存先写临时文件再改名替换，避免"写到一半断电把配置写坏"导致程序起不来；
    ///   4. 不做旧配置兼容/迁移：项目未上线，配置全部以当前模型为准，字段缺了就用模型默认值。
    ///   唯一例外：V2.12.1 起存图点位统一为【相机点位号】（上下相机各自从 1 起、会重复），
    ///   归档目录必须含 {相机} 层隔开两相机，否则同点位文件互相覆盖（数据丢失）。因此加载/保存
    ///   时自动补上 {相机} 目录层（原有目录层级保持不变，仅末尾追加一级），已含则不重复加。
    /// </summary>
    public static class ConfigStore
    {
        /// <summary>配置文件绝对路径 = 程序目录\Config\appconfig.json</summary>
        public static string ConfigDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Config");
        public static string ConfigFile => Path.Combine(ConfigDir, "appconfig.json");

        /// <summary>
        /// 加载配置。文件不存在则返回模型默认值（补齐默认相机/型号列表等，不自动写盘，
        /// 由首次点保存时写）。文件存在则反序列化后同样走一遍"空段兜底"。
        /// 【V2.12.3 修复窗口塌缩】首次运行无配置文件时此前直接 new AppConfig() 返回，
        /// Cameras 是空列表 → 主界面窗口总数 = 相机点位和 = 0 → 塌成 1 个窗口。
        /// 现在统一走 ApplyDefaults：补默认两台相机 + 默认型号 U171-A（非空型号才能按点位
        /// 表算出对应窗口数，U171-A → 上 17 点 + 下 4 点 = 21 个窗口）。
        /// </summary>
        public static Models.AppConfig Load()
        {
            Models.AppConfig cfg;
            try
            {
                if (File.Exists(ConfigFile))
                {
                    string json = File.ReadAllText(ConfigFile, Encoding.UTF8);
                    cfg = JsonConvert.DeserializeObject<Models.AppConfig>(json) ?? new Models.AppConfig();
                }
                else
                {
                    cfg = new Models.AppConfig();
                }
            }
            catch (Exception ex)
            {
                // 配置损坏时不让程序崩，退回默认值并提示（调用方决定是否弹窗）
                LogHelper.Error("读取配置文件失败，已使用默认配置。原因：" + ex.Message);
                cfg = new Models.AppConfig();
            }
            ApplyDefaults(cfg);
            return cfg;
        }

        /// <summary>
        /// 空段兜底 + 数组对齐（加载与保存共用）：
        ///   - Cameras/ProductModels/Scanners 缺省或为空 → 现场默认值（两台相机、四型号）；
        ///   - Display/Image/Security 为 null → 模型默认实例；
        ///   - WindowStationMap 按窗口总数对齐（历史留档）；窗口启用状态见
        ///     各型号 ModelWindowPointMap.Enabled（V3.0.0）；
        ///   - 归档目录补 {相机} 层。
        /// 反序列化时 Newtonsoft 对"属性已有实例的集合"是复用并 Add 而非整值替换，
        /// 所以模型初始化器里的集合必须给空列表，默认值统一在这里补（V1.9.9）。
        /// </summary>
        private static void ApplyDefaults(Models.AppConfig cfg)
        {
            // 相机列表缺省时用现场默认两台相机（V1.9.8：IP 写死，见 CameraConfig.DefaultCameras）
            // V1.9.9：兜底条件从"仅 null"放宽到"null 或空列表"——因 AppConfig.Cameras
            // 初始化器已改为空列表（避免 Newtonsoft 反序列化时向已存在实例 Add 而叠成 4 台），
            // json 没写相机时必须在此补上默认两台现场相机。
            if (cfg.Cameras == null || cfg.Cameras.Count == 0) cfg.Cameras = Models.CameraConfig.DefaultCameras();
            // V2.18.48：旧型号 "Z121" 拆分为 Z121-A/B/C —— 现场旧配置自动迁移
            // （相机点位表、型号候选/当前型号、PLC 序号、窗口↔点位映射），见方法注释。
            // 必须在 ProductModels 兜底与 EnsureModelIndexes 之前执行：否则旧 Z121 条目会被
            // "反向回流"重新加回候选列表，迁移等于白做。
            MigrateZ121Split(cfg);
            // V2.18.48：旧型号 "U171" 更名为 "U171-A"（客户侧现在只有 U171-A 这一款），
            // 同上必须在 ProductModels 兜底与 EnsureModelIndexes 之前执行。
            MigrateU171Rename(cfg);
            // V2.18.70：Z121-B 上相机"点位 18"程序号修正（P027 → P024，客户 2026-12-12 定稿）。
            // 必须在两个型号迁移之后执行：MigrateZ121Split 会用**新**默认表补 Z121-B（已是 24），
            // 本步只负责把"早已拆好、表里仍带旧值 27"的现场配置就地改掉（只改旧默认值，见方法注释）。
            FixZ121BStation18(cfg);
            // V3.0.0：Z121-A/B/C 上相机"无程序点位"清理（客户 2026-12-12 现场确认不拍照）。
            // 默认表已在 DefaultCameras 里移除；本步把已部署旧配置里的出厂旧值同步删掉，
            // 只命中"型号+点位+旧默认程序号"完全匹配的条目（现场手工改过的不动），幂等。
            RemoveZ121NonShootingStations(cfg);
            // V2.13.8：扫码枪空列表也兜底一台现场默认 TCP 扫码枪（此前只兜底 null、空列表时
            // 主界面/测试窗体【完全没有扫码枪】——表现为"扫码枪状态未连接/测试页找不到选项"，
            // 即使扫码枪网络可达（Test-NetConnection 通）也不会接入）。与 Cameras 空列表兜底
            // 默认相机同一逻辑；默认值对齐现场基恩士 SR 以太网无协议枪（19.87.6.100:9004/LON，
            // 与 SettingsForm TCP 模板行/OnSave 兜底一致）。
            if (cfg.Scanners == null || cfg.Scanners.Count == 0)
                cfg.Scanners = new List<Models.ScanConfig>
                {
                    new Models.ScanConfig
                    {
                        Enabled = true,
                        Mode = "Tcp",
                        IpAddress = "19.87.6.100",
                        Port = 9004,
                        TriggerCommand = "LON"
                    }
                };
            // V3.0.11：扫码枪旧默认忽略名单迁移（ERROR → ERROR*）。现场读码器会推出 ERROR::0%:0，
            // 旧精确项 ERROR 匹配不到；已有 appconfig.json 里保存了旧默认字符串，只改模型默认值不生效。
            MigrateScanIgnoreTexts(cfg);
            // 产品型号候选列表（V2.8）：null/空时用现场默认型号（U171-A/Z121-A/B/C），
            // 保证设置窗体"产品型号"下拉与"窗口/点位配置"的型号下拉有候选可点。
            if (cfg.ProductModels == null || cfg.ProductModels.Count == 0)
                cfg.ProductModels = Models.AppConfig.DefaultProductModels();
            // V2.14.13：型号→PLC 序号映射兜底（默认 Z121-A/B/C=1、U171-A=2），
            // 保证 40007 型号序号寄存器有值可写；同时把候选型号/当前型号里"没配序号"的补一份
            // 默认映射（避免新增型号后 40007 恒写 0 现场排查困难）。补的序号从当前最大序号+1 递增。
            if (cfg.Plc.ModelIndexes == null || cfg.Plc.ModelIndexes.Count == 0)
                cfg.Plc.ModelIndexes = Models.PlcConfig.DefaultModelIndexes();
            EnsureModelIndexes(cfg);
            if (cfg.Display == null) cfg.Display = new Models.DisplayConfig();
            if (cfg.Image == null) cfg.Image = new Models.ImageConfig();
            if (cfg.Security == null) cfg.Security = new Models.SecurityConfig();
            // V2.15.0：界面语言兜底——空串/非法值一律回落中文（json 手改脏也不崩）。
            if (string.IsNullOrWhiteSpace(cfg.Language)) cfg.Language = "zh-CN";
            // V2.16.2：界面主题兜底——非法值一律回落浅色（与历史外观一致，json 手改脏也不崩）。
            cfg.Theme = AppTheme.Normalize(cfg.Theme);
            // V2.18.0：S7-300 中转配置兜底——s7Relay 段缺失 new 出默认实例（现场地址/偏移见
            // docs/S7-300_MES中转_上位机二次开发指南.md）。空 IP 视为"未配置"直接关掉，
            // 防现场误删 IP 后每 200ms 刷一条"连不上"日志；其余字段的非法值（0/负数）在
            // S7RelayService 内做钳制，不在这里改（保持配置原样，便于现场排查）。
            if (cfg.S7Relay == null) cfg.S7Relay = new Models.S7RelayConfig();
            if (string.IsNullOrWhiteSpace(cfg.S7Relay.IpAddress)) cfg.S7Relay.Enabled = false;
            // V2.18.1：结果发送粒度归一（空/非法值回落 Aggregate=整件汇总），防手改 json 写错
            // 导致"一个工件往 MES 发一堆分点位记录"或"永远不结算"。
            cfg.S7Relay.ResultMode = Models.S7ResultModes.Normalize(cfg.S7Relay.ResultMode);
            // 空闲超时兜底值钳制（V2.18.5 语义变更：由"正常结算判据"降级为"超长自愈兜底"）。
            // 旧版默认 3000ms 是"正常结算"用的——新语义下结算主判据是"应检点位集合到齐"，
            // 3 秒空闲若照旧结算，现场暂停（打手动/光栅被挡）超过 3 秒就会把"只拍了前几个点位"
            // 的结果提前发给 MES，且结算后本批定稿、剩余点位再也改不了。故这里把 ≤3000ms 的
            // 旧值/脏值统一提升到新默认 300000ms（5 分钟）——升级即自动修正，不用现场手改 json。
            if (cfg.S7Relay.AggregateIdleMs <= 3000) cfg.S7Relay.AggregateIdleMs = 300000;

            // V2.18.7：S7 地址语义已现场实测——MES 的 D4200 = DB1.DBB4200（字节偏移，不是字索引 8400），
            // 且 4 个布尔是同一字节的 4 个位（D4200.0~.3）。旧配置（V2.18.6 及以前）存的是
            // "每个布尔一个字节偏移 + 8400/8402/8404/8406/8408/8428"，升级后必须自动迁移，否则
            // 现场沿用旧 json 会继续写 8400（MES 读不到），或条码/判定写到 8408/8428（越界语义错）。
            // 迁移判据：条码/判定偏移 ≥8000 基本只可能是旧的"字索引×2"值（DB1 只有 8432 字节，
            // 新语义下现场填的 D 号都在 4000~4300 一带），故统一拉回新默认 4204/4224。
            //
            // V2.18.8：Result 后移到 4224——Barcord 按 MES 点表是 BYTE[18] @4204（占 DBB4204~4221），
            // 旧默认 Result=4214 与它物理重叠（17 位 SN 就会压到 Result）。所以除了 ≥8000 的脏值，
            // "Result 起点落在 Barcord 区内"也必须迁到 4224（旧 json 的 4214 就是这条路径）。
            // V2.18.9：Barcord 修正为 S7 String[18]（带 2 字节头，占 DBB4204~4223），
            // 重叠判定的结束地址随之变成 offset + 2 + 容量；4204+20=4224 与 Result 正好接上。
            if (cfg.S7Relay.BarcodeOffset <= 0 || cfg.S7Relay.BarcodeOffset >= 8000)
                cfg.S7Relay.BarcodeOffset = 4204;
            // 条码字符容量兜底：1~18（MES 点表 String[18]），0/负数/超上限一律回 18
            cfg.S7Relay.BarcodeMaxChars = S7SignalCodec.NormalizeBarcodeChars(cfg.S7Relay.BarcodeMaxChars);
            int barcodeEnd = cfg.S7Relay.BarcodeOffset + S7SignalCodec.BarcodeAreaBytes(cfg.S7Relay.BarcodeMaxChars);
            if (cfg.S7Relay.ResultOffset <= 0 || cfg.S7Relay.ResultOffset >= 8000
                || (cfg.S7Relay.ResultOffset >= cfg.S7Relay.BarcodeOffset
                    && cfg.S7Relay.ResultOffset < barcodeEnd))
                cfg.S7Relay.ResultOffset = 4224;
            // 布尔字节偏移与 4 个位号的脏值兜底（手改 json 写错时防越界/位号冲突把 DB1 改乱）。
            // 位号必须 0~7；重复值这里不强行改（现场可能有特殊约定），由配置窗体的保存校验拦截。
            if (cfg.S7Relay.BoolByteOffset <= 0 || cfg.S7Relay.BoolByteOffset >= 8431)
                cfg.S7Relay.BoolByteOffset = 4200;
            cfg.S7Relay.PlcHeartbeatBit = NormalizeBit(cfg.S7Relay.PlcHeartbeatBit, 0);
            cfg.S7Relay.MesHeartbeatBit = NormalizeBit(cfg.S7Relay.MesHeartbeatBit, 1);
            cfg.S7Relay.ReadReadyBit = NormalizeBit(cfg.S7Relay.ReadReadyBit, 2);
            cfg.S7Relay.ReadCompleteBit = NormalizeBit(cfg.S7Relay.ReadCompleteBit, 3);

            // V2.18.2：本地数据报表配置兜底——report 段缺失 / 手改成 null 时 new 默认实例；
            // 库路径空白回落默认（相对 exe 目录），保留天数负数归 0（0=永不清理）。
            // V2.18.4：显示上限 maxRows 归一化——0/负数回默认 5000、超硬顶钳 50000，
            // 防手改 json 后"查不出数据"或"一次拉几十万行卡死界面"（ReportService 内部再兜一层）。
            // 报表只是排查辅助，配置脏值不能让它把主流程带崩。
            if (cfg.Report == null) cfg.Report = new Models.ReportConfig();
            if (string.IsNullOrWhiteSpace(cfg.Report.DbPath)) cfg.Report.DbPath = "Config/report.db";
            if (cfg.Report.KeepDays < 0) cfg.Report.KeepDays = 0;
            cfg.Report.MaxRows = Services.ReportService.NormalizeMaxRows(cfg.Report.MaxRows);

            // V2.13.4：相机配置升级——补 CameraId（旧配置无此字段=0 → 按行序）与 PLC 通道地址
            // （旧配置 plcRequestAddress=0 曾是"按相机序号自动"，V2.13.4 起改为显式配置，这里把
            // 前两台按现场默认补齐 2/3、5/6，保证旧配置文件升级后相机仍参与轮询，行为不变）
            // V2.13.10：补号改为"全局唯一"——避免自定义相机按行序兜底 i+1 与默认相机的真编号
            // 撞出重复 ID（见方法注释，现场曾出现"自定义相机=1、默认下相机也=1"），
            // 且改号/删相机后旧映射里的孤儿 CameraId 会在 EnsureWindowPointMaps 里被重置默认铺排。
            EnsureCameraIdentity(cfg);
            // V2.13.9：恢复现场默认相机顺序（修复 V2.13.8 排序保存的历史配置，见方法注释）
            EnsureDefaultCameraOrder(cfg);

            // 保证窗口→存图点位映射长度与窗口总数一致（缺的补默认、多的截断）
            EnsureStationMap(cfg);
            // V2.13：保证窗口↔点位独立映射（WindowPointMaps）各型号表长度与窗口总数一致
            // （V3.0.0 起它也是窗口启用状态的唯一存储：ModelWindowPointMap.Enabled）
            EnsureWindowPointMaps(cfg);
            // V2.12.1：归档子目录必须含 {相机} 层（上下相机同号点位靠它隔开），缺则自动补
            // V2.14.13：先做"历史脏配置归一化"（把"完整路径当一层"的 SubDirs 拆成单层、去盘符/去根前缀/
            // 去重），再补 {相机}——顺序不能反：若脏项里已含 {相机}（如 E:\Images\{年月日}\{SN}\{相机}
            // \{OKNG}），EnsureCameraSubDir 会误判"已含"而不补，必须归一化在前、补层在后。
            NormalizeSubDirs(cfg);
            EnsureCameraSubDir(cfg);
        }

        /// <summary>
        /// V2.18.7：把 S7 布尔位号归一化到 0~7（脏值回落 <paramref name="fallback"/>）。
        /// 【为什么需要】4 个布尔共享 DBB4200 的 4 个位，位号写错（负数/8 以上）在 S7 侧是非法地址，
        /// 会每 200ms 刷一条读写失败；这里加载时就修正，现场不用手改 json。
        /// </summary>
        private static int NormalizeBit(int bit, int fallback)
        {
            return (bit < 0 || bit > 7) ? fallback : bit;
        }

        /// <summary>
        /// V3.0.11：把已部署配置里保存的"旧默认扫码忽略名单"升级为含 ERROR* 的新默认值。
        /// 【为什么需要】现场 appconfig.json 里 scanners[].ignoreScanTexts 保存的是旧默认
        /// "ERROR,ERR,NG,NOREAD"；模型默认值改成 "ERROR*,ERR,NG,NOREAD" 只对新建配置生效，
        /// 老配置仍用精确项 ERROR，读码器推出的 "ERROR::0%:0" 会被漏过。
        /// 【只迁移精确旧默认】把名单按分隔符拆成项（Trim + 忽略大小写、忽略顺序）后，与
        /// {ERROR, ERR, NG, NOREAD} 完全一致才替换为新默认；用户加过/删过任意项（自定义名单）
        /// 或留空（刻意关闭过滤）一律不动，避免覆盖现场有意配置。幂等：迁移后不再匹配旧集合。
        /// </summary>
        private static void MigrateScanIgnoreTexts(Models.AppConfig cfg)
        {
            if (cfg?.Scanners == null) return;
            const string newDefault = "ERROR*,ERR,NG,NOREAD";
            var legacy = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ERROR", "ERR", "NG", "NOREAD" };
            foreach (var sc in cfg.Scanners)
            {
                if (sc == null) continue;
                if (!IsLegacyDefaultScanIgnoreList(sc.IgnoreScanTexts, legacy)) continue;
                sc.IgnoreScanTexts = newDefault;
            }
        }

        /// <summary>
        /// 判断 IgnoreScanTexts 是否恰为"旧默认四项集合"（V3.0.11，见 MigrateScanIgnoreTexts）。
        /// 容忍分隔符（, ， ; ； 、）、每项首尾空白、大小写与顺序差异；任何多项/少项/自定义项都返回 false。
        /// </summary>
        private static bool IsLegacyDefaultScanIgnoreList(string value, HashSet<string> legacy)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var raw = value.Split(new[] { ',', '，', ';', '；', '、' }, StringSplitOptions.RemoveEmptyEntries);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in raw)
            {
                string t = (r ?? "").Trim();
                if (t.Length == 0) continue;
                if (!legacy.Contains(t)) return false;   // 出现旧默认以外的项 = 用户自定义，不动
                seen.Add(t);
            }
            return seen.Count == legacy.Count;   // 必须四项齐全（缺项/空名单都不迁移）
        }

        /// <summary>
        /// 【V2.18.48】旧产品型号 "Z121" 拆分为 "Z121-A / Z121-B / Z121-C" 的配置自动迁移。
        ///
        /// 【为什么需要】旧版本三个产品共用一张 "Z121" 的"点位→相机程序号"表；换型方案后
        /// 上相机在点位 7/8 上三个型号不同（A=19/20、B=30/30、C=31/20），必须按型号分表。
        /// 现场机器上已有的 Config\appconfig.json 保存的是旧表（DefaultCameras 只影响
        /// "无配置文件/缺 cameras 段"），不迁移就会出现"升级后选不到新品牌/仍按旧程序拍"。
        ///
        /// 【迁移哪些东西】（全部就地改；迁移完不再含 Z121，第二次调用直接返回，幂等）
        ///   ① 每台相机的 ModelStationPrograms：删掉 Z121 表，按默认相机中同 ID/同名/同序
        ///      相机的预置表补 Z121-A/B/C 三张（已有同名表不覆盖，保留现场手工调整）；
        ///   ② ProductModels 候选列表：原位置把 Z121 换成 Z121-A/B/C（保持下拉顺序）；
        ///   ③ 当前型号 ProductModel：Z121 → Z121-A（A 是基准分支，与旧表点位完全一致）；
        ///   ④ Plc.ModelIndexes：Z121 条目改名为 Z121-A 并沿用原序号，再补 B/C 同序号
        ///      （客户已确认 PLC 不区分三者，三者共用旧 Z121 的序号，PLC 梯形图零改动）；
        ///   ⑤ Display.WindowPointMaps：把旧 Z121 的窗口↔点位映射（含 ExtraWindows）
        ///      深拷贝给 A/B/C —— 三个型号点位号完全相同（1~18 + 1~3），现场手工拖拽过的
        ///      布局、额外窗口必须原样保留，不能重置成默认铺排。
        ///
        /// 【为什么用深拷贝】WindowPointItem 是可变引用类型；若三个型号共享同一批对象，
        /// 编辑 A 的窗口点位会连带改掉 B/C（WindowPointForm 编辑副本的同一红线）。
        /// </summary>
        private static void MigrateZ121Split(Models.AppConfig cfg)
        {
            const string LegacyModel = "Z121";
            string[] splitModels = { "Z121-A", "Z121-B", "Z121-C" };
            bool migrated = false;

            // ① 相机"点位→程序号"表
            var defaultCameras = Models.CameraConfig.DefaultCameras();
            if (cfg.Cameras != null)
            {
                for (int i = 0; i < cfg.Cameras.Count; i++)
                {
                    var cam = cfg.Cameras[i];
                    var table = cam?.ModelStationPrograms;
                    if (table == null) continue;
                    int legacyAt = table.FindIndex(x => x != null
                        && string.Equals((x.ModelName ?? "").Trim(), LegacyModel, StringComparison.OrdinalIgnoreCase));
                    if (legacyAt < 0) continue;

                    table.RemoveAt(legacyAt);
                    var donor = FindDefaultCamera(defaultCameras, cam, i);
                    int insertAt = legacyAt;
                    foreach (var name in splitModels)
                    {
                        // 现场若已手工加了同名表，保留现场版本，不覆盖
                        if (table.Any(x => x != null && string.Equals((x.ModelName ?? "").Trim(), name,
                                StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (donor == null) continue;
                        table.Insert(insertAt++, new Models.ModelStationPrograms
                        {
                            ModelName = name,
                            Programs = CloneStationPrograms(donor.ProgramsFor(name))
                        });
                    }
                    migrated = true;
                }
            }

            // ② 型号候选列表（原位置替换，保持下拉顺序不变）
            var models = cfg.ProductModels;
            if (models != null)
            {
                int at = models.FindIndex(m => string.Equals((m ?? "").Trim(), LegacyModel,
                    StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    models.RemoveAt(at);
                    int insertAt = at;
                    foreach (var name in splitModels)
                    {
                        if (models.Any(m => string.Equals((m ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        models.Insert(insertAt++, name);
                    }
                    migrated = true;
                }
            }

            // ③ 当前型号
            if (string.Equals((cfg.ProductModel ?? "").Trim(), LegacyModel, StringComparison.OrdinalIgnoreCase))
            {
                cfg.ProductModel = "Z121-A";
                migrated = true;
            }

            // ④ PLC 型号序号（空安全：json 手改成 plc: null 时不能在这里崩）
            var indexes = cfg.Plc?.ModelIndexes;
            if (indexes != null)
            {
                int at = indexes.FindIndex(x => x != null && string.Equals((x.ModelName ?? "").Trim(),
                    LegacyModel, StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    int legacyIndexNo = indexes[at].ModelIndex;
                    indexes.RemoveAt(at);
                    int insertAt = at;
                    foreach (var name in splitModels)
                    {
                        if (indexes.Any(x => x != null && string.Equals((x.ModelName ?? "").Trim(), name,
                                StringComparison.OrdinalIgnoreCase)))
                            continue;
                        indexes.Insert(insertAt++, new Models.ModelIndexItem
                        {
                            ModelName = name,
                            ModelIndex = legacyIndexNo
                        });
                    }
                    migrated = true;
                }
            }

            // ⑤ 窗口↔点位映射（按型号分表，深拷贝防 Z121-A/B/C 三个分支型号共享引用）
            var maps = cfg.Display?.WindowPointMaps;
            if (maps != null)
            {
                int at = maps.FindIndex(x => x != null && string.Equals((x.ModelName ?? "").Trim(),
                    LegacyModel, StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    var legacy = maps[at];
                    maps.RemoveAt(at);
                    int insertAt = at;
                    foreach (var name in splitModels)
                    {
                        if (maps.Any(x => x != null && string.Equals((x.ModelName ?? "").Trim(), name,
                                StringComparison.OrdinalIgnoreCase)))
                            continue;
                        maps.Insert(insertAt++, CloneWindowPointMap(legacy, name));
                    }
                    migrated = true;
                }
            }

            if (migrated)
                LogHelper.Info("配置迁移（V2.18.48）：旧型号 Z121 已拆分为 Z121-A/B/C，"
                    + "相机点位表/型号候选/PLC 序号/窗口点位映射均已自动迁移（旧 Z121 映射已删除）。");
        }

        /// <summary>
        /// 【V2.18.48】旧产品型号 "U171" 更名为 "U171-A" 的配置自动迁移。
        ///
        /// 【为什么需要】客户侧现在只有 U171-A 这一款，而旧版本配置里保存的是 "U171"。
        /// 型号名必须和默认相机预置表（DefaultCameras 里的 "U171-A"）对上，否则切型号时
        /// 查不到点位表 → 回退相机默认表（可能为空）→ 窗口数塌缩、触发时不切程序。
        ///
        /// 【迁移哪些东西】（全部就地改；迁移完不再含 U171，第二次调用直接跳过，幂等）
        ///   ① 每台相机的 ModelStationPrograms：删掉 U171 表，按默认相机中同 ID/同名/同序
        ///      相机的预置表补 U171-A（含客户最新定稿：上相机点位 5/6 由 P002 改 P004）；
        ///   ② ProductModels 候选列表：原位置把 U171 换成 U171-A（保持下拉顺序）；
        ///   ③ 当前型号 ProductModel：U171 → U171-A；
        ///   ④ Plc.ModelIndexes：U171 条目改名 U171-A，序号沿用（默认 2 不变）；
        ///   ⑤ Display.WindowPointMaps：U171 表改名 U171-A —— 点位集合未变（上 1~17 + 下 1~4），
        ///      只需改名即可保留现场手工拖拽过的窗口布局。
        /// </summary>
        private static void MigrateU171Rename(Models.AppConfig cfg)
        {
            const string LegacyModel = "U171";
            const string NewModel = "U171-A";
            bool migrated = false;

            // ① 相机"点位→程序号"表（用默认相机的新表替换，点位 5/6 的修正随之生效）
            var defaultCameras = Models.CameraConfig.DefaultCameras();
            if (cfg.Cameras != null)
            {
                for (int i = 0; i < cfg.Cameras.Count; i++)
                {
                    var cam = cfg.Cameras[i];
                    var table = cam?.ModelStationPrograms;
                    if (table == null) continue;
                    int legacyAt = table.FindIndex(x => x != null
                        && string.Equals((x.ModelName ?? "").Trim(), LegacyModel, StringComparison.OrdinalIgnoreCase));
                    if (legacyAt < 0) continue;

                    table.RemoveAt(legacyAt);
                    // 现场若已手工加了 U171-A 表，保留现场版本，不覆盖
                    if (!table.Any(x => x != null && string.Equals((x.ModelName ?? "").Trim(), NewModel,
                            StringComparison.OrdinalIgnoreCase)))
                    {
                        var donor = FindDefaultCamera(defaultCameras, cam, i);
                        if (donor != null)
                            table.Insert(legacyAt, new Models.ModelStationPrograms
                            {
                                ModelName = NewModel,
                                Programs = CloneStationPrograms(donor.ProgramsFor(NewModel))
                            });
                    }
                    migrated = true;
                }
            }

            // ② 型号候选列表（原位置替换，保持下拉顺序不变）
            var models = cfg.ProductModels;
            if (models != null)
            {
                int at = models.FindIndex(m => string.Equals((m ?? "").Trim(), LegacyModel,
                    StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    bool exists = models.Any(m => string.Equals((m ?? "").Trim(), NewModel,
                        StringComparison.OrdinalIgnoreCase));
                    if (exists) models.RemoveAt(at);
                    else models[at] = NewModel;
                    migrated = true;
                }
            }

            // ③ 当前型号
            if (string.Equals((cfg.ProductModel ?? "").Trim(), LegacyModel, StringComparison.OrdinalIgnoreCase))
            {
                cfg.ProductModel = NewModel;
                migrated = true;
            }

            // ④ PLC 型号序号（空安全：json 手改成 plc: null 时不能在这里崩）
            var indexes = cfg.Plc?.ModelIndexes;
            if (indexes != null)
            {
                int at = indexes.FindIndex(x => x != null && string.Equals((x.ModelName ?? "").Trim(),
                    LegacyModel, StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    bool exists = indexes.Any(x => x != null && string.Equals((x.ModelName ?? "").Trim(),
                        NewModel, StringComparison.OrdinalIgnoreCase));
                    if (exists) indexes.RemoveAt(at);
                    else indexes[at].ModelName = NewModel;
                    migrated = true;
                }
            }

            // ⑤ 窗口↔点位映射（点位集合未变，直接改名保留现场布局）
            var maps = cfg.Display?.WindowPointMaps;
            if (maps != null)
            {
                int at = maps.FindIndex(x => x != null && string.Equals((x.ModelName ?? "").Trim(),
                    LegacyModel, StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    bool exists = maps.Any(x => x != null && string.Equals((x.ModelName ?? "").Trim(),
                        NewModel, StringComparison.OrdinalIgnoreCase));
                    if (exists) maps.RemoveAt(at);
                    else maps[at].ModelName = NewModel;
                    migrated = true;
                }
            }

            if (migrated)
                LogHelper.Info("配置迁移（V2.18.48）：旧型号 U171 已更名为 U171-A，"
                    + "相机点位表/型号候选/当前型号/PLC 序号/窗口点位映射均已自动迁移（旧 U171 映射已删除）。");
        }

        /// <summary>
        /// 【V2.18.70】Z121-B 上相机"点位 18 → 程序号"预置值修正：P027 → P024。
        ///
        /// 【为什么需要单独一步】V2.18.48 分发 Z121-A/B/C 预置表时，Z121-B 的点位 18 误写成
        /// P027（客户 2026-12-12 核实真实程序号是 P024，与点位 13~17 同一程序）。只改
        /// <see cref="Models.CameraConfig.DefaultCameras"/> 只能影响"新装/空配置"——现场已有
        /// appconfig.json 里的表是当初按旧默认复制进去的，不改就还是 P027、触发时切错程序
        /// （拍出来的图不是该点位的工位/参数，判定跟着错）。
        ///
        /// 【修正策略：只认旧默认值，绝不覆盖现场自定义】
        ///   - 命中条件 = 型号名 Z121-B（忽略大小写/首尾空格）+ 存在点位 18 + 程序号恰好 = 27；
        ///   - 现场若手工改成别的值（例如相机程序库调整后真实值是 31），说明是人为决策，
        ///     **一律不动**（这是"自动迁移"与"擅自改配置"的分界线）；
        ///   - 下相机 Z121-B 只有点位 1~3、没有点位 18，天然不会命中；
        ///   - 改完值为 24，第二次调用不再命中 → 幂等。
        /// </summary>
        private static void FixZ121BStation18(Models.AppConfig cfg)
        {
            const string Model = "Z121-B";
            const int Station = 18;
            const int OldProgram = 27;   // V2.18.48 误写入预置表/迁移副本的值
            const int NewProgram = 24;   // 客户定稿：与点位 13~17 同程序（P024）
            bool fixedAny = false;

            if (cfg.Cameras != null)
            {
                foreach (var cam in cfg.Cameras)
                {
                    var table = cam?.ModelStationPrograms;
                    if (table == null) continue;
                    foreach (var m in table)
                    {
                        if (m == null) continue;
                        if (!string.Equals((m.ModelName ?? "").Trim(), Model, StringComparison.OrdinalIgnoreCase))
                            continue;
                        var item = m.Programs?.Find(x => x != null && x.StationNo == Station);
                        if (item == null || item.ProgramNo != OldProgram) continue;
                        item.ProgramNo = NewProgram;
                        fixedAny = true;
                    }
                }
            }

            if (fixedAny)
                LogHelper.Info("配置修正（V2.18.70）：Z121-B 点位 18 的相机程序号已由 P027 修正为 P024"
                    + "（客户定稿；现场自定义值不会被动）。");
        }

        /// <summary>
        /// 【V3.0.0】Z121-A/B/C 上相机"无程序点位"清理（客户 2026-12-12 现场确认）。
        ///
        /// 【为什么需要】现场相机程序库里下列点位没有对应程序、不拍照：
        ///   Z121-A/C：12、14、15、16、17；Z121-B：8、12、14、15、16、17。
        /// 默认表（<see cref="Models.CameraConfig.DefaultCameras"/>）已移除这些条目；
        /// 但已部署机器的 Config\appconfig.json 里保存的是旧的完整 18 点位表，
        /// 不迁移的话升级后主界面仍按旧点位建窗/等结果，与现场实际不符。
        ///
        /// 【删除规则：型号 + 点位 + 旧默认程序号 三者完全匹配】
        ///   Z121-A/C：12→P023(23)、14~17→P024(24)；
        ///   Z121-B  ：8→P030(30)、12→P023(23)、14~17→P024(24)。
        /// 【为什么校验程序号】现场可能已手工把这些点位改配了有效程序（说明用户有意保留），
        /// 只删"仍是出厂旧值"的条目——与 FixZ121BStation18 的防御式迁移同一口径。
        /// 下相机 Z121 只有点位 1~3，天然不命中，故无需区分相机身份。
        /// 【幂等】删完第二次调用不再命中；只动 Z121 三个型号，U171-A/旧 Z121 表不碰。
        /// </summary>
        private static void RemoveZ121NonShootingStations(Models.AppConfig cfg)
        {
            if (cfg?.Cameras == null) return;
            bool removedAny = false;
            int removedCount = 0;

            foreach (var cam in cfg.Cameras)
            {
                var table = cam?.ModelStationPrograms;
                if (table == null) continue;
                foreach (var m in table)
                {
                    if (m == null || m.Programs == null) continue;
                    string model = (m.ModelName ?? "").Trim();
                    int before = m.Programs.Count;

                    if (string.Equals(model, "Z121-A", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(model, "Z121-C", StringComparison.OrdinalIgnoreCase))
                    {
                        // 点位 12 → P023；点位 14、15、16、17 → P024（出厂旧值）
                        m.Programs.RemoveAll(x => x != null
                            && ((x.StationNo == 12 && x.ProgramNo == 23)
                                || (x.StationNo >= 14 && x.StationNo <= 17 && x.ProgramNo == 24)));
                    }
                    else if (string.Equals(model, "Z121-B", StringComparison.OrdinalIgnoreCase))
                    {
                        // 点位 8 → P030；点位 12 → P023；点位 14、15、16、17 → P024（出厂旧值）
                        m.Programs.RemoveAll(x => x != null
                            && ((x.StationNo == 8 && x.ProgramNo == 30)
                                || (x.StationNo == 12 && x.ProgramNo == 23)
                                || (x.StationNo >= 14 && x.StationNo <= 17 && x.ProgramNo == 24)));
                    }

                    int removed = before - m.Programs.Count;
                    if (removed > 0) { removedAny = true; removedCount += removed; }
                }
            }

            if (removedAny)
                LogHelper.Info($"配置修正（V3.0.0）：Z121 无程序点位已清理（共移除 {removedCount} 条；"
                    + "Z121-A/C 点位 12/14~17、Z121-B 点位 8/12/14~17；现场自定义程序值不会被动）。");
        }

        /// <summary>
        /// 迁移辅助：在默认相机列表里找"与现场相机对应"的那台（用于取 Z121-A/B/C 的预置表）。
        /// 匹配优先级：CameraId 相同 &gt; 名称相同 &gt; 列表下标相同。找不到返回 null
        /// （该相机不补新表，只删旧 Z121 表——它本来就没有对应的默认映射）。
        /// </summary>
        private static Models.CameraConfig FindDefaultCamera(
            List<Models.CameraConfig> defaults, Models.CameraConfig cam, int index)
        {
            if (defaults == null || defaults.Count == 0 || cam == null) return null;
            if (cam.CameraId > 0)
            {
                foreach (var d in defaults)
                    if (d != null && d.CameraId == cam.CameraId) return d;
            }
            if (!string.IsNullOrWhiteSpace(cam.Name))
            {
                foreach (var d in defaults)
                    if (d != null && string.Equals((d.Name ?? "").Trim(), cam.Name.Trim(),
                            StringComparison.OrdinalIgnoreCase))
                        return d;
            }
            return index >= 0 && index < defaults.Count ? defaults[index] : null;
        }

        /// <summary>迁移辅助：深拷贝一张"点位→程序号"表（防迁移后的配置与默认实例共享列表/条目）。</summary>
        private static List<Models.StationProgramItem> CloneStationPrograms(
            List<Models.StationProgramItem> src)
        {
            var dst = new List<Models.StationProgramItem>();
            if (src == null) return dst;
            foreach (var it in src)
                dst.Add(it == null ? null : new Models.StationProgramItem
                {
                    StationNo = it.StationNo,
                    ProgramNo = it.ProgramNo
                });
            return dst;
        }

        /// <summary>迁移辅助：深拷贝"窗口↔点位映射"表并换成新型号名（Points 条目逐条克隆）。</summary>
        private static Models.ModelWindowPointMap CloneWindowPointMap(
            Models.ModelWindowPointMap src, string newModelName)
        {
            var copy = new Models.ModelWindowPointMap
            {
                ModelName = newModelName,
                ExtraWindows = src.ExtraWindows,
                Points = new List<Models.WindowPointItem>()
            };
            if (src.Points != null)
                foreach (var p in src.Points)
                    copy.Points.Add(p == null ? null : new Models.WindowPointItem
                    {
                        CameraId = p.CameraId,
                        StationNo = p.StationNo
                    });
            return copy;
        }

        /// <summary>
        /// V2.14.13/V2.14.24：把"型号→PLC 序号"映射表与型号候选列表对齐。
        /// <para>
        /// 背景：PLC 40007 传的是型号序号（不是型号字符串），WriteProductModel 按型号名查
        /// <c>PlcConfig.ModelIndexes</c>；若某型号（尤其用户在"产品型号配置…"弹窗新增的型号）没配
        /// 序号，40007 会恒写 0、PLC 分不清型号。故加载/保存时自动把候选型号
        /// （ProductModels ∪ 当前 ProductModel）里缺失的补一条默认映射，序号取"当前最大序号 + 1"
        /// （保证不冲突）。已配置的映射保持用户值，只补缺失项、不覆盖。
        /// </para>
        /// <para>
        /// V2.14.24 反向回流：映射表里用户新增的型号名并回 ProductModels（候选列表），
        /// 保证新增型号在主界面标题栏型号下拉 / 窗口点位配置的型号下拉里可选可用。
        /// </para>
        /// <para>
        /// 【V2.18.49 红线：预置型号不再参与"补号"】旧实现把 <see cref="AppConfig.DefaultProductModels"/>
        /// 也并入补号集合，导致现场在"产品型号配置…"弹窗里删除的型号（如 daf / Z121-A）**保存后被
        /// 自动补回**——用户反复删除、回到弹窗又出现，表现为"型号删除不生效"。
        /// 预置四型号只是"首次启动/空配置"的默认值（见 <see cref="ApplyDefaults"/> 对
        /// ProductModels 为空时的播种），**不是每次强制保留的保留名单**：
        /// 用户删除后，ProductModels/ModelIndexes 里就不该再有它，保存/加载都不许复活。
        /// 因此本方法只补"配置里明确存在"的型号（ProductModels ∪ 当前 ProductModel），
        /// 绝不回头读 DefaultProductModels。
        /// </para>
        /// </summary>
        private static void EnsureModelIndexes(Models.AppConfig cfg)
        {
            var map = cfg.Plc?.ModelIndexes ?? (cfg.Plc.ModelIndexes = new List<Models.ModelIndexItem>());
            // 收集所有候选型号：配置候选 ∪ 当前型号，去重、忽略空。
            // 【V2.18.49】不再并入 DefaultProductModels——那是"首次默认"，不是保留名单，
            // 否则用户在型号配置弹窗删除的型号会被无条件补回（"删不掉"的根因）。
            var allModels = new List<string>();
            foreach (var m in cfg.ProductModels ?? new List<string>())
                if (!string.IsNullOrWhiteSpace(m) && !allModels.Contains(m.Trim())) allModels.Add(m.Trim());
            if (!string.IsNullOrWhiteSpace(cfg.ProductModel) && !allModels.Contains(cfg.ProductModel.Trim()))
                allModels.Add(cfg.ProductModel.Trim());

            // 每个缺失型号补一条：序号 = 当前最大序号 + 1（空表从 1 起）
            int maxIndex = map.Count > 0 ? map.Max(x => x?.ModelIndex ?? 0) : 0;
            foreach (var m in allModels)
            {
                if (map.Any(x => x != null && string.Equals(x.ModelName, m, StringComparison.OrdinalIgnoreCase)))
                    continue;
                map.Add(new Models.ModelIndexItem { ModelName = m, ModelIndex = ++maxIndex });
            }

            // V2.14.24 反向回流：映射表里新增的型号名并入 ProductModels（候选列表），
            // 空安全：cfg.ProductModels 被配置手改成 null 时先建空表，防 NRE。
            var models = cfg.ProductModels ?? (cfg.ProductModels = new List<string>());
            foreach (var item in map)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.ModelName)) continue;
                string name = item.ModelName.Trim();
                if (!models.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                    models.Add(name);
            }
        }

        /// <summary>
        /// 【V2.18.49】型号映射表 → 候选列表同步 + 当前型号有效性修正（纯内存，不改磁盘）。
        /// <para>
        /// 【为什么需要】`PlcConfig.ModelIndexes` 是型号集合的**唯一权威入口**（设置页/弹窗只维护它），
        /// 而 `ProductModels` 是主界面/点位配置型号下拉的候选来源。用户在"产品型号配置…"弹窗里
        /// 删除型号时，弹窗只改映射表；若不同步候选列表，保存/加载时 <see cref="EnsureModelIndexes"/>
        /// 会按 `ProductModels` 把该型号补回映射表——现场表现就是"删除型号不生效、回到弹窗又出现"。
        /// </para>
        /// <para>
        /// 【同步规则】映射表非空时，`ProductModels` 直接重建为映射表里的型号名（保持表格顺序、
        /// 忽略空名、忽略大小写去重）。映射表为空说明配置异常/尚未初始化，此时不动候选列表，
        /// 交由 <see cref="ApplyDefaults"/> 的空表兜底处理（避免把用户候选清空后无型号可选）。
        /// </para>
        /// <para>
        /// 【当前型号】若传入的当前型号仍存在于映射表，原样返回；已被用户删除则回落为映射表第一个
        /// 型号——绝不能返回一个已删除/空型号，否则 SettingsForm 保存时又会把它塞回候选列表、
        /// EnsureModelIndexes 再次补号，删除会再次失效。
        /// </para>
        /// </summary>
        /// <param name="cfg">目标配置（就地修改 ProductModels）。</param>
        /// <param name="currentModel">调用方当前选中的型号（可为 null/空）。</param>
        /// <returns>保证有效的当前型号（映射表为空且入参为空时返回原值/空串）。</returns>
        public static string SyncProductModelsFromIndexes(Models.AppConfig cfg, string currentModel)
        {
            if (cfg == null) return currentModel;

            // ① 从映射表提取型号名（保持表格顺序、去空、忽略大小写去重）。
            var names = new List<string>();
            foreach (var item in cfg.Plc?.ModelIndexes ?? new List<Models.ModelIndexItem>())
            {
                if (item == null || string.IsNullOrWhiteSpace(item.ModelName)) continue;
                string name = item.ModelName.Trim();
                if (!names.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                    names.Add(name);
            }

            // ② 同步候选列表：映射表非空才重建（空表=异常，保留原候选交 ApplyDefaults 兜底）。
            if (names.Count > 0)
                cfg.ProductModels = new List<string>(names);

            // ③ 当前型号必须落在候选里：被删除时回落第一个，绝不让它"复活"。
            string cur = (currentModel ?? "").Trim();
            if (names.Count > 0
                && !names.Any(x => string.Equals(x, cur, StringComparison.OrdinalIgnoreCase)))
                cur = names[0];
            return cur;
        }

        /// <summary>
        /// 【V2.18.54】把一批"新建的产品型号"登记进型号集合（纯内存，不写盘）。
        /// <para><b>为什么要有这个收口</b>：型号集合的唯一权威是 `plc.modelIndexes`
        /// （见 <see cref="SyncProductModelsFromIndexes"/> 注释）。"窗口/点位配置"弹窗里
        /// 新建的型号必须走同一条路落进映射表，否则候选列表（ProductModels）与映射表会漂移，
        /// 出现"新建的型号保存后不见了 / 被 EnsureModelIndexes 补号时错位"。</para>
        /// <para><b>序号规则</b>：新行序号 = 现有最大序号 + 1（空表从 1 起），与
        /// <see cref="EnsureModelIndexes"/> 的补号规则一致；现场可按 MES 点表在
        /// "产品型号配置…"弹窗里改成正确序号。</para>
        /// <para><b>幂等</b>：已存在（忽略大小写）的型号不加行，只跳过；空名忽略。</para>
        /// </summary>
        /// <param name="cfg">目标配置（就地修改 Plc.ModelIndexes）。null 时直接返回空列表。</param>
        /// <param name="models">待登记的型号名（可含 null/空白，内部过滤）。</param>
        /// <returns>本次真正新增的型号名（按入参顺序；已存在的不会出现在这里）。</returns>
        public static List<string> RegisterProductModels(Models.AppConfig cfg, IEnumerable<string> models)
        {
            var added = new List<string>();
            if (cfg == null || models == null) return added;

            // Plc 段可能被手改配置置空，这里兜底建一个（与 EnsureModelIndexes 同口径）。
            if (cfg.Plc == null) cfg.Plc = new Models.PlcConfig();
            var map = cfg.Plc.ModelIndexes
                      ?? (cfg.Plc.ModelIndexes = new List<Models.ModelIndexItem>());

            int maxIndex = 0;
            foreach (var it in map)
                if (it != null && it.ModelIndex > maxIndex) maxIndex = it.ModelIndex;

            foreach (var raw in models)
            {
                string name = (raw ?? "").Trim();
                if (name.Length == 0) continue;
                if (map.Any(x => x != null
                        && string.Equals(x.ModelName, name, StringComparison.OrdinalIgnoreCase)))
                    continue;                       // 已存在：幂等跳过
                map.Add(new Models.ModelIndexItem { ModelName = name, ModelIndex = ++maxIndex });
                added.Add(name);
            }
            return added;
        }

        /// <summary>
        /// 保存配置到 json 文件；目录不存在会自动创建。
        /// </summary>
        public static void Save(Models.AppConfig config)
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                // V2.13.10：保存前先补号对齐（新增相机/手改 json ID=0 时写盘不落 0，且全局唯一，
                // 与加载时 ApplyDefaults→EnsureCameraIdentity 同一套补号规则，保证改号立刻写回、
                // 孤儿映射随即被按下一条 EnsureWindowPointMaps 重置为用新编号的默认铺排）。
                EnsureCameraIdentity(config);
                EnsureStationMap(config);   // 保存前把点位映射对齐到窗口总数，避免写盘出越界/缺项
                EnsureWindowPointMaps(config); // V2.13：窗口↔点位独立映射对齐（缺型号表补默认）
                EnsureCameraSubDir(config); // 保存前保证归档目录含 {相机} 层（见类注释第 4 点）
                EnsureModelIndexes(config); // V2.14.13：型号→PLC 序号映射补齐（新增型号自动配序号）
                string json = JsonConvert.SerializeObject(config, new JsonSerializerSettings
                {
                    Formatting = Formatting.Indented,
                    NullValueHandling = NullValueHandling.Ignore,
                    ContractResolver = new CamelCasePropertyNamesContractResolver() // 小驼峰命名，贴近习惯
                });

                string tmp = ConfigFile + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false)); // 无 BOM UTF-8，避免 x64 下 BOM 干扰
                // 【V1.8.3 修复】优先用 File.Replace 做原子替换（目标存在时），避免"先删旧再移新"
                // 的窗口期：万一 Move 失败（杀毒软件/权限/磁盘瞬时问题）旧文件已被删，配置丢失回退默认。
                // File.Replace 在某些环境（如目标为只读、不同文件系统）会抛异常，这里 fallback 到
                // 原来的"删旧移新"（比彻底失败强），保证极端情况下也能落盘。
                if (File.Exists(ConfigFile))
                {
                    try
                    {
                        File.Replace(tmp, ConfigFile, null);
                    }
                    catch
                    {
                        try { File.Delete(ConfigFile); } catch { }
                        File.Move(tmp, ConfigFile);
                    }
                }
                else
                {
                    File.Move(tmp, ConfigFile);
                }
                LogHelper.Info("配置已保存：" + ConfigFile);
            }
            catch (Exception ex)
            {
                LogHelper.Error("保存配置失败：" + ex.Message);
                throw;
            }
        }

        /// <summary>
        /// 恢复现场默认相机顺序（V2.13.9，修复 V2.13.8 排序保存的历史配置）：
        /// 上相机（defaults[0]，IP 19.87.6.213）与 下相机（defaults[1]，IP 19.87.6.212）若恰好
        /// 位置颠倒（下相机在下标 0、上相机在下标 1），加载时自动换回 [上, 下]。
        /// 【为什么需要】默认铺排（DisplayConfig.DefaultWindowPointMap / AutoFitCameraStarts 的
        ///   "前上相机后下相机"）依赖相机【列表顺序】；V2.13.8 设置页按 CameraId 升序排序并
        ///   按表格行序保存，会把列表写成 [下(1), 上(2)]。本修复（V2.13.9）让设置页保存时恢复
        ///   原始顺序，但【已受影响的存量 json】（V2.13.8 期间保存过的配置）里 cameras 已经是
        ///   [下,上]——仅靠"保存恢复"救不了它们，必须在加载时迁移一次，否则任何重新生成默认铺排
        ///   的路径（恢复默认/点位表长度变化重置）仍会得到"先下后上"的翻转铺排。
        /// 【安全性】只重排"两台默认相机恰好颠倒且各恰出现一次"的情形；自定义相机/单独一台默认
        ///   相机/已正确顺序的列表都不干预。WindowPointMaps/PLC 通道地址/存图目录全以 CameraId 或
        ///   配置对象为键，重排列表顺序无任何副作用（主界面相机灯/开发者模式窗体按下标与配置对齐，
        ///   按新顺序重建即可）。
        /// </summary>
        private static void EnsureDefaultCameraOrder(Models.AppConfig cfg)
        {
            var cams = cfg.Cameras;
            if (cams == null || cams.Count < 2) return;
            var defaults = Models.CameraConfig.DefaultCameras();
            if (defaults == null || defaults.Count < 2 || defaults[0] == null || defaults[1] == null) return;

            int upIdx = -1, downIdx = -1;   // up=上相机(defaults[0])、down=下相机(defaults[1])
            string upIp = (defaults[0].IpAddress ?? "").Trim();
            string downIp = (defaults[1].IpAddress ?? "").Trim();
            for (int i = 0; i < cams.Count; i++)
            {
                if (cams[i] == null) continue;
                string ip = cams[i].IpAddress?.Trim() ?? "";
                if (ip.Equals(upIp, StringComparison.OrdinalIgnoreCase)) upIdx = i;
                else if (ip.Equals(downIp, StringComparison.OrdinalIgnoreCase)) downIdx = i;
            }
            // 两台默认相机都存在、且顺序颠倒（下相机在 0、上相机在 1）→ 换回现场默认
            if (upIdx >= 0 && downIdx >= 0 && downIdx < upIdx)
            {
                var tmp = cams[downIdx];
                cams[downIdx] = cams[upIdx];
                cams[upIdx] = tmp;
                LogHelper.Info("相机配置升级：检测到默认相机顺序颠倒（下相机在前），已恢复现场顺序 [上相机, 下相机]（V2.13.9）");
            }
        }

        /// <summary>
        /// 相机配置升级（V2.13.4）：旧配置文件缺 CameraId / PLC 通道地址（都是 0）时自动补齐，
        /// 保证升级后相机仍参与轮询、点位/通道仍按相机ID定位，行为与旧版一致。
        /// 【为什么需要】V2.13.4 起：
        ///   - 相机身份键 = CameraId（真编号，上=2/下=1），旧 json 没存该字段=0；
        ///   - PLC 通道地址 = 每台相机显式配置（PlcRequestAddress/PlcResultAddress），旧 json 存的
        ///     0 曾是"按相机序号自动"（第1台=2/5、第2台=3/6），若保持 0 会被当成"未配置通道"而不参与轮询。
        /// 【补法】（一律按 IP 匹配默认相机，不依赖列表下标——V2.13.8 起设置页相机表排序展示、
        ///   保存恢复原始顺序，且 json 可能被手改顺序，用下标匹配 defaults[i] 会张冠李戴）
        ///   - CameraId<=0 → 按 IP 匹配现场默认两台相机（DefaultCameras）取真编号（213→2、212→1），
        ///     匹配不上（新增自定义相机）才按行序兜底；
        ///   - PlcRequestAddress/PlcResultAddress<=0 → 按 IP 匹配默认相机取默认通道地址
        ///     （上相机 2/5 协议 40002/40005、下相机 3/6）；匹配不上（第 3 台起自定义相机）保留 0
        ///     （未配置通道，需现场/PLC 协商地址后在设置页填写）。
        /// 【V2.13.10 全局唯一补号】相机 ID 是"窗口↔点位"反查关联键（WindowPointItem.CameraId），
        ///   必须每台唯一。旧版"匹配不上默认相机就按行序 i+1"会与别的相机撞出重复：
        ///   例如列表 [自定义相机(IP 非默认), 默认下相机 212] 都缺 ID 时，自定义相机按行序得 1、
        ///   下相机按 IP 匹配也得 1 → 两台同为 1，运行反查键 (CameraId,StationNo) 冲突、显示错乱。
        ///   现改为【三遍分配】：
        ///   ① 先占：收集已固定的 ID（>0，用户手动配置/旧版本就有的），兜底补号都要避开；
        ///   ② 再给默认相机定编：按 IP 匹配默认的相机优先取【真编号】（213→2、212→1）——
        ///     真编号是现场固定语义（=存图目录号，见 CameraConfig.CameraId 注释），必须优先保住，
        ///     不能被自定义相机先抢走 1/2（否则编号语义翻转、存图目录错乱）；
        ///   ③ 最后给自定义相机兜底：仍未配 ID 的（IP 匹配不上默认）从 1 起取"第一个未被占用
        ///     的正整数"，保证与②及手动配置的 ID 全局唯一，绝不撞默认相机的 1/2。
        /// </summary>
        private static void EnsureCameraIdentity(Models.AppConfig cfg)
        {
            if (cfg.Cameras == null) return;
            var defaults = Models.CameraConfig.DefaultCameras();

            // ——① 收集"已固定的 CameraId"（>0，用户手动配置/旧版本就有的），后续所有兜底补号
            //   都必须避开这些值，否则自定义相机兜底会撞上已有的真编号。
            var taken = new HashSet<int>();
            foreach (var c in cfg.Cameras)
                if (c != null && c.CameraId > 0) taken.Add(c.CameraId);

            // 按 IP 匹配现场默认相机（V2.13.8 起统一走这里，替代"按下标 defaults[i]"）：
            // 列表顺序可能被设置页排序/手改 json 打乱，只有 IP 是相机的稳定身份。
            // 抽成小函数复用于第②遍；本方法无 System.Linq，手写遍历。
            Func<Models.CameraConfig, Models.CameraConfig> matchByIp = cam =>
            {
                if (cam == null) return null;
                string ip = cam.IpAddress?.Trim() ?? "";
                foreach (var d in defaults)
                {
                    if (d != null && (d.IpAddress ?? "").Trim().Equals(ip, StringComparison.OrdinalIgnoreCase))
                        return d;
                }
                return null;
            };

            // ——② 默认相机优先定编：IP 匹配默认、且真编号尚未被占用的相机，直接取真编号。
            //    （若真编号已被用户手动配给别的相机，则该台让位、走第③遍兜底，防重复）
            for (int i = 0; i < cfg.Cameras.Count; i++)
            {
                var cam = cfg.Cameras[i];
                if (cam == null || cam.CameraId > 0) continue;
                var byIp = matchByIp(cam);
                if (byIp != null && byIp.CameraId > 0 && !taken.Contains(byIp.CameraId))
                {
                    cam.CameraId = byIp.CameraId;
                    taken.Add(cam.CameraId);
                }
            }

            // ——③ 自定义/让位相机兜底：仍未配 ID 的从 1 起取"第一个未被占用的正整数"。
            //    （此前版本是"按行序 i+1"，会与默认相机真编号撞出重复 ID，见类注释）
            for (int i = 0; i < cfg.Cameras.Count; i++)
            {
                var cam = cfg.Cameras[i];
                if (cam == null || cam.CameraId > 0) continue;
                int next = 1;
                while (taken.Contains(next)) next++;
                cam.CameraId = next;
                taken.Add(next);
            }

            // ——④ 补 PLC 通道地址：按 IP 匹配默认相机取默认通道地址（匹配不上=新增相机，保持 0=未配置）
            for (int i = 0; i < cfg.Cameras.Count; i++)
            {
                var cam = cfg.Cameras[i];
                if (cam == null) continue;
                var byIp = matchByIp(cam);
                if (byIp != null)
                {
                    if (cam.PlcRequestAddress <= 0 && byIp.PlcRequestAddress > 0)
                        cam.PlcRequestAddress = byIp.PlcRequestAddress;
                    if (cam.PlcResultAddress <= 0 && byIp.PlcResultAddress > 0)
                        cam.PlcResultAddress = byIp.PlcResultAddress;
                }
            }
        }

        /// <summary>
        /// 保证 WindowStationMap（历史兼容字段）与显示窗口总数对齐（V2.12.1 统一；
        /// V2.14.18 窗口总数改按 ResolveLayout.windowCount）：
        /// 窗口总数 = 主界面要创建的窗口控件数（自适应=各相机按当前型号点位表条目数之和；
        /// 非自适=行列乘积、含空窗口）。Rows/Columns 仅决定排列形状、不决定点位数；
        /// WindowStationMap 已退役，只按"点位=窗口编号"补齐对齐留档，不参与任何运行逻辑。
        /// 【V3.0.0】窗口启用状态已改为按型号存（<see cref="Models.ModelWindowPointMap.Enabled"/>，
        /// 读取统一走 <see cref="Models.DisplayConfig.ResolveWindowEnabled"/>），本方法不再处理它；
        /// 各型号表的启用列表长度对齐见 EnsureWindowPointMaps。
        /// 对齐规则：长度不足 → 点位按"点位=窗口编号"补上；长度超出 → 多余截断。
        /// 在加载与保存各调一次，保证运行时取 map[i] 永不越界。
        /// </summary>
        private static void EnsureStationMap(Models.AppConfig cfg)
        {
            // V2.14.18：窗口总数 = 布局窗口数（自适应=点位数；非自适=行列乘积、含空窗口），
            // 与主窗体 BuildWindowGrid / WindowPointForm / 协调器走同一套 ResolveLayout。
            // V2.18.32：额外窗口数按型号取（WindowPointForm【增加窗口】写入 ExtraWindows）；
            // 旧配置没有该字段（0），非自适下由 ResolveLayout 的 max(行×列, 点位数+额外窗口)
            // 原样保留旧的"行×列空窗口"，窗口数不会缩水。
            int extraWindows = Models.DisplayConfig.ExtraWindowsFor(
                cfg.Display.WindowPointMaps, cfg.ProductModel);
            var layout = Models.DisplayConfig.ResolveLayout(
                cfg.Cameras, cfg.ProductModel,
                cfg.Display.AutoFit, cfg.Display.Rows, cfg.Display.Columns, extraWindows);
            int windowCount = layout.windowCount;

            var map = cfg.Display.WindowStationMap ?? new List<int>();
            while (map.Count < windowCount) map.Add(map.Count + 1);
            if (map.Count > windowCount) map.RemoveRange(windowCount, map.Count - windowCount);
            cfg.Display.WindowStationMap = map;
        }

        /// <summary>
        /// 保证"窗口↔点位独立映射"（DisplayConfig.WindowPointMaps，V2.13）与窗口总数对齐。
        /// 【为什么需要】V2.13 起允许手动编辑窗口↔(相机,点位) 的对应（WindowPointForm 的
        ///   编辑点位/拖拽换位/恢复默认）。映射按产品型号分表（ModelWindowPointMap），
        ///   每张表长度必须 = 该型号布局窗口总数 windowCount（ResolveLayout：自适应=点位数；
        ///   非自适=行列乘积、含空窗口），否则运行时 ResolveWindowPointMap 因长度不匹配回退
        ///   默认铺排、用户编辑白改。
        /// 【做法】为每个候选型号（ProductModels ∪ 当前 ProductModel）补一张表：
        ///   - 型号没配表 → 新建默认铺排表（DefaultWindowPointMap，前上相机后下相机 + 尾部空窗口）；
        ///   - 已有表长度 ≠ 窗口总数（相机点位表增删点位/行列改动后没跟着改）→ 整表重置为默认铺排
        ///     （点位由相机点位表唯一决定，数量变了只能回默认，避免"窗口↔点位"错位越界）；
        ///   - 已有表含"孤儿 CameraId"（V2.13.10）：某条目的 CameraId 不再是任何相机的真编号
        ///     （相机被改号）/旧格式遗留（CameraId<=0，V2.13.4 前 windowPointItem 存
        ///     cameraIndex=列表下标，改名 CameraId 后反序列化丢字段）→ 同样重置默认铺排。
        ///     【为什么改号后必须重置】窗口↔点位条目以 CameraId 为关联键（WindowPointItem），
        ///     相机改号（设置页"相机ID"列 / json cameraId）后旧条目的 ID 已成孤儿，若不重置，
        ///     运行时 ResolveWindowPointMap 拿到孤儿表，TryResolveActiveWindow 按 (孤儿ID,点位)
        ///     反查永远找不到窗口 → 该相机全部点位被判跳 3（整台相机罢工）。
        ///     重置以"当前相机列表"重新生成，天然用上新编号，改号即刻生效。
        ///     校验统一走 DisplayConfig.PointMapValidForCameras（与 ResolveWindowPointMap 同一套，
        ///     两端规则绝不漂移；空窗口 null 条目合法跳过）。注意：不能覆盖"长度恰好匹配且 ID
        ///     全有效"的用户自定义表——那是现场手动编辑的结果，保留。
        /// </summary>
        private static void EnsureWindowPointMaps(Models.AppConfig cfg)
        {
            if (cfg.Display == null) cfg.Display = new Models.DisplayConfig();
            var maps = cfg.Display.WindowPointMaps;
            if (maps == null) cfg.Display.WindowPointMaps = maps = new List<Models.ModelWindowPointMap>();

            // 候选型号集合：全局型号候选 ∪ 当前运营型号（保证切到任何型号都有映射表可用）。
            // 本文件无 System.Linq，用 IndexOf 大小写不敏感去重。
            var models = new List<string>();
            if (!string.IsNullOrWhiteSpace(cfg.ProductModel)) models.Add(cfg.ProductModel);
            foreach (var m in cfg.ProductModels ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(m)) continue;
                if (models.FindIndex(x => string.Equals(x, m, StringComparison.OrdinalIgnoreCase)) < 0)
                    models.Add(m);
            }

            // 【V2.18.53 清理孤儿型号表（现场"删掉的型号还能看到"的根因）】
            // 本方法此前只"补"不"删"：用户在"产品型号配置…"里删掉型号后，型号候选列表
            // 与 plc.modelIndexes 都被清掉（SyncProductModelsFromIndexes），但
            // display.windowPointMaps 里那张同名的表**永远留着**——因为循环只遍历
            // "候选型号 ∪ 当前型号"，孤儿表压根不在遍历范围里，谁也删不到它。
            // 现场表现：删了型号，appconfig.json 里仍能搜到它（还带着点位映射），
            // 让人以为"型号没删干净/又复活了"。
            // 这里在补表之前先反向清一遍：型号不在候选集合里的表一律移除。
            // ⚠️ 只在候选集合**非空**时清理——候选为空说明配置异常/尚未初始化
            // （ApplyDefaults 会兜底默认型号），此时清理会把用户的表全删光。
            if (models.Count > 0)
            {
                int removed = maps.RemoveAll(m => m != null
                    && !string.IsNullOrWhiteSpace(m.ModelName)
                    && models.FindIndex(x => string.Equals(x, m.ModelName.Trim(), StringComparison.OrdinalIgnoreCase)) < 0);
                if (removed > 0)
                    LogHelper.Info($"配置清理：移除 {removed} 个已删除型号的窗口↔点位映射表（型号不在候选列表中）");
            }

            foreach (var model in models)
            {
                // 先按型号找已有表（无 Linq 手工查找）；额外窗口数取该表的 ExtraWindows
                // （V2.18.32【增加窗口】写入，缺表/旧配置=0）。
                Models.ModelWindowPointMap found = FindWindowPointMap(maps, model);
                int extraWindows = found == null ? 0 : Math.Max(0, found.ExtraWindows);

                // 每个型号一张默认铺排表。窗口总数 = 该型号 ResolveLayout.windowCount
                // （自适应=点位和+额外窗口；非自适=max(行×列, 点位和+额外窗口)、含空窗口），
                // 见 EnsureStationMap 注释。
                var layout = Models.DisplayConfig.ResolveLayout(
                    cfg.Cameras, model,
                    cfg.Display.AutoFit, cfg.Display.Rows, cfg.Display.Columns, extraWindows);
                var def = Models.DisplayConfig.DefaultWindowPointMap(cfg.Cameras, model, layout.windowCount);
                if (found == null)
                {
                    // 型号没配表：新建默认铺排表（用户在该型号下未编辑过 → 默认=出厂铺排）
                    maps.Add(new Models.ModelWindowPointMap
                    {
                        ModelName = model,
                        Points = def
                    });
                }
                else if (found.Points == null || found.Points.Count != def.Count
                    || !Models.DisplayConfig.PointMapValidForCameras(cfg.Cameras, found.Points))
                {
                    // 表存在但长度与窗口总数不一致（点位表增删点位/行列改动后没跟上）、含孤儿 CameraId
                    // （相机改号后旧 ID 无对应相机）或旧格式条目（V2.13.4 前存 cameraIndex，
                    // 反序列化为 0，PointMapValidForCameras 对 CameraId<=0 一律判无效）：
                    // 点位由相机点位表唯一决定，数量变了/关联键失效只能重置默认，防越界/错位/
                    // 反查全落空；重置默认以当前相机列表生成，也用上改号后的新编号。
                    found.Points = def;
                }
                // 长度恰好匹配且全为有效 ID（当前相机均存在）→ 保留用户手动编辑过的映射，不动

                // 【V3.0.0】该型号的窗口启用列表（用户编辑过才有值）对齐到本型号窗口总数：
                // 长度不足补 true（新增窗口默认启用）、超长截断。为 null/空表示"从未编辑"，
                // 保持缺省（运行时 ResolveWindowEnabled 视为全部启用），不凭空写数组。
                if (found != null && found.Enabled != null && found.Enabled.Count > 0)
                {
                    while (found.Enabled.Count < layout.windowCount) found.Enabled.Add(true);
                    if (found.Enabled.Count > layout.windowCount)
                        found.Enabled.RemoveRange(layout.windowCount, found.Enabled.Count - layout.windowCount);
                }
            }
        }

        /// <summary>
        /// 按型号名在 WindowPointMaps 里找表（大小写不敏感）；找不到返回 null。
        /// 【V2.18.32】EnsureStationMap / EnsureWindowPointMaps 共用，避免两处各写一遍遍历。
        /// </summary>
        private static Models.ModelWindowPointMap FindWindowPointMap(
            List<Models.ModelWindowPointMap> maps, string model)
        {
            if (maps == null || string.IsNullOrWhiteSpace(model)) return null;
            for (int i = 0; i < maps.Count; i++)
            {
                if (maps[i] != null && string.Equals(maps[i].ModelName, model, StringComparison.OrdinalIgnoreCase))
                    return maps[i];
            }
            return null;
        }

        /// <summary>
        /// 【V2.14.13 加固】历史脏配置归一化：把 SubDirs 里"完整路径当一层"的脏项自动修复。
        ///
        /// 背景（血泪教训）：DirTreeEditForm 曾允许把含反斜杠的完整路径模板（如
        /// "E:\Images\{年月日}\{SN}\{相机}\{OKNG}"）作为单独一层粘贴进配置，现场实测归档路径
        /// 变成"一层套一层"的超长嵌套目录（如 2026年08月14日\SN\相机\NG × 4）。本方法在
        /// 加载/保存时对 SubDirs 做一次性清洗：
        ///   1) 每项若含 `\` 或 `/`，按分隔符拆成独立层级（还原"完整路径"为逐层模板）；
        ///   2) 丢弃纯盘符段（"E:"）与等于保存根目录末段的前缀段（如根 E:\Images 的 "Images"，
        ///      避免把根目录名再重复一层）;
        ///   3) 忽略大小写去重，保持原有先后顺序。
        /// 拆完若还有 {相机} 层，EnsureCameraSubDir 会识别到而不再重复补；单层干净配置不受影响。
        /// </summary>
        private static void NormalizeSubDirs(Models.AppConfig cfg)
        {
            if (cfg.Image == null) cfg.Image = new Models.ImageConfig();
            var subs = cfg.Image.SubDirs;
            if (subs == null) cfg.Image.SubDirs = subs = new List<string>();

            // 保存根目录的末段（如 E:\Images → "Images"）：用于丢弃"完整路径里的根目录前缀段"。
            string root = (cfg.Image.SaveRootDir ?? "").Trim();
            string rootLast = string.IsNullOrWhiteSpace(root) ? "" : Path.GetFileName(root.TrimEnd('\\', '/'));

            var cleaned = new List<string>();
            foreach (var raw in subs)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                // 不含路径分隔符的项是正常的单层模板（如 "{年月日}"、"OK"），原样保留
                if (raw.IndexOf('\\') < 0 && raw.IndexOf('/') < 0)
                {
                    string t = raw.Trim();
                    if (t.Length > 0 && !cleaned.Any(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase)))
                        cleaned.Add(t);
                    continue;
                }
                // 含分隔符 → 按正/反斜杠拆成独立层（脏配置的"完整路径"还原为逐层模板）
                var parts = raw.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
                // 绝对路径模板（如 "E:\Images\{...}"）整体剥掉前缀：盘符段（E:）+ 根目录段（Images）。
                // 判据 = 首段是盘符（如 "E:"）——说明这一项把整条绝对路径粘进来了，
                // 盘符和紧随其后的根目录名都是路径前缀，不应成为归档子层（不要求根名与 SaveRootDir
                // 拼写完全一致：现场曾出现根目录 E:\Images 但粘贴成 E:\Image 的拼写错误）。
                int startIdx = 0;
                if (parts.Count >= 2
                    && parts[0].Length == 2 && char.IsLetter(parts[0][0]) && parts[0][1] == ':')
                {
                    startIdx = 2;   // 跳过盘符段 + 根目录段（前缀整体丢弃）
                }
                for (int i = startIdx; i < parts.Count; i++)
                {
                    string seg = parts[i];
                    // 纯盘符段兜底（如只剩 "E:" 这种，防御）；根目录末段同名段也丢（防根名再重复一层）
                    if (seg.Length == 2 && char.IsLetter(seg[0]) && seg[1] == ':') continue;
                    if (rootLast.Length > 0 && string.Equals(seg, rootLast, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!cleaned.Any(x => string.Equals(x, seg, StringComparison.OrdinalIgnoreCase)))
                        cleaned.Add(seg);
                }
            }
            // 全部为空/被清掉时兜底一层（与模型默认一致）
            if (cleaned.Count == 0) cleaned.Add("{年月日}");
            cfg.Image.SubDirs = cleaned;
        }

        /// <summary>
        /// 保证归档目录层级里含 "{相机}" 这一层（V2.12.1）。
        /// 【为什么必须】V2.12.1 起存图点位统一为相机点位号（本相机点位表 StationNo），
        /// 上下相机点位号各自从 1 起、会重复（如上相机 1~20、下相机 1~4）；归档若不分相机目录，
        /// 上相机点位 3 与下相机点位 3 会落进同一目录同名覆盖（数据丢失）。FTP 中转目录天然按相机
        /// 分开（一台相机一个目录），但【归档目录】依赖这一层 {相机}。
        /// 【做法（V2.12.3 对齐现场最终目录顺序）】旧配置（SubDirs 未含 {相机}）在加载/保存时
        /// 自动补一层 {相机}：插到 {OKNG} 之前（目标顺序 = "…/{SN}/{相机}/{OKNG}"；无 {OKNG} 则
        /// 追加末尾），原有层级顺序其余保持不变；已含（忽略大小写）则不重复加。单相机现场可手动删掉这层。
        /// </summary>
        private static void EnsureCameraSubDir(Models.AppConfig cfg)
        {
            if (cfg.Image == null) cfg.Image = new Models.ImageConfig();
            var subs = cfg.Image.SubDirs;
            if (subs == null) cfg.Image.SubDirs = subs = new List<string>();
            foreach (var s in subs)
            {
                if (!string.IsNullOrWhiteSpace(s)
                    && s.IndexOf("{相机}", StringComparison.OrdinalIgnoreCase) >= 0)
                    return;   // 已含 {相机} 层，不重复加
            }
            // 插到 {OKNG} 之前（现场要求 "…/SN/{相机}/OK|NG" 顺序）；目录里没有 {OKNG} 就追加到末尾
            int okIdx = subs.FindIndex(s => !string.IsNullOrWhiteSpace(s)
                && s.IndexOf("{OKNG}", StringComparison.OrdinalIgnoreCase) >= 0);
            if (okIdx >= 0) subs.Insert(okIdx, "{相机}");
            else subs.Add("{相机}");
            LogHelper.Info("配置升级：归档目录已自动补上 {相机} 层（上下相机同号点位隔离），已插到 {OKNG} 之前");
        }
    }
}
