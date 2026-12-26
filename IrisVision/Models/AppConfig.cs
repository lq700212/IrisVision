using System;
using System.Collections.Generic;
using System.Drawing;

namespace IrisVision.Models
{
    /// <summary>
    /// 顶层配置模型：一个 json 文件（Config/appconfig.json）承载全部可配置项。
    /// 将所有参数集中在此，配合 Utils/ConfigStore 读写在启动时加载、设置窗体修改。
    ///
    /// 【为什么合并成一个大模型而非拆成多个小 json】
    ///   现场维护人员只关心"改哪个值"，分成一堆小文件找起来反而费劲；
    ///   一个 appconfig.json + 一个设置窗体，改完即存即生效，最简单直接。
    /// </summary>
    public class AppConfig
    {
        /// <summary>
        /// 相机通讯配置列表（基恩士 IV4 系列，支持多台）。
        /// 【为什么是列表】现场有多台相机，每台的 IP/端口/FTP目录都独立配置；
        /// 一次"到位"信号会对列表中每台都触发一次、各取各的图（见 ProductionCoordinator）。
        /// 注意：存图点位与相机无关，由 DisplayConfig.WindowStationMap（窗口→点位映射）统一管理。
        ///
        /// 【默认值（V1.12.22 现场定稿；V2.13.3 修正 FTP 目录）】现场固定两台相机，
        /// 相机1=上相机=19.87.6.213、相机2=下相机=19.87.6.212，FTP 取图目录为上相机
        /// D:\IV存图\2 / 下相机 D:\IV存图\1（注意：上/下相机的取图目录与安装位置相反配对，
        /// 现场实测相机推图目标如此——上相机推到 \2、下相机推到 \1，见
        /// CameraConfig.DefaultCameras），无配置/空配置时用它兜底这两台。
        /// 设置窗体默认行 / 主窗体空配置兜底与这里保持一致（改现场 IP 只改这一处工厂方法即可）。
        ///
        /// 【为什么初始化器用空列表而不是 DefaultCameras()（V1.9.9 修复 4 台 bug）】
        /// Newtonsoft 反序列化对"属性已有实例的集合"默认是复用该实例并 Add 进 json 元素，
        /// 而不是整值替换。若这里预置 2 台默认，json 里又有 2 台，反序列化就会叠成 4 台
        /// （实测 AppConfig.Cameras.Count == 4）。因此初始化器必须给空列表，默认两台相机
        /// 统一交给 ConfigStore.Load 的"空/缺省兜底"与 MainForm/SettingsForm 的 Count==0 兜底。
        /// </summary>
        public List<CameraConfig> Cameras { get; set; } = new List<CameraConfig>();

        /// <summary>PLC 通讯配置（汇川，Modbus TCP 从站）</summary>
        public PlcConfig Plc { get; set; } = new PlcConfig();

        /// <summary>
        /// 固定产品型号（V2.7 协议）：每次扫码完成，上位机把本值写入 PLC 协议 40007~40011
        /// （最多 10 个 ASCII 字符，多余部分用 0x00 补齐）。现场型号固定不变，改这里即可，
        /// 不用每次从 SN 解析。设置窗体"系统设置"里可改。
        /// 【V2.8 型号切换】型号同时决定"点位→相机程序号"映射查哪张表（见
        ///   CameraConfig.ModelStationPrograms）——切型号时把本值改成对应型号，上位机
        ///   就会按该型号的表切相机程序。保存热更后立即生效（coordinator 重建）。
        /// 【V2.12.3 默认 U171】默认值=预置型号第一个（现场产线首款型号）。窗口总数=各相机
        ///   按当前型号点位表条目和（见 DisplayConfig.WindowCountFor），默认值非空才能保证
        ///   【无配置文件首次启动就有对应该型号点位的窗口数】（此前默认空串导致首启按"空型号"
        ///   查点位表 → 全部回退空默认表 → 窗口数塌成 1，主界面只显示一个窗口）。
        /// 【V2.18.48】型号更名：U171 → U171-A（客户侧只保留 U171-A 这一款），
        ///   现场旧配置里的 "U171" 由 ConfigStore 自动迁移为 "U171-A"。
        /// </summary>
        public string ProductModel { get; set; } = "U171-A";

        /// <summary>
        /// 产品型号候选列表（V2.8）：现场可切换的型号清单，首次启动/空配置时默认预置
        ///   ["U171-A", "Z121-A", "Z121-B", "Z121-C"]（见 DefaultProductModels）。
        /// 用途：
        ///   ① 主界面标题栏"产品型号"下拉（V2.8，唯一当前型号入口）的候选；型号集合的增删统一走
        ///     设置页"产品型号配置…"弹窗（PlcConfig.ModelIndexes），弹窗确定/保存时
        ///      ConfigStore.SyncProductModelsFromIndexes 会把本列表同步为映射表里的型号名
        ///      （V2.18.49 起删除的型号会真正从候选移除，不再复活）；
        ///   ② "窗口/点位配置…"里"点位→相机程序号"映射按型号分表编辑时的型号下拉候选。
        /// 【为什么不写成属性初始化器默认值】与 Cameras 同理（V1.9.9）：Newtonsoft 反序列化对
        ///   已有实例的集合是复用并 Add 进 json 元素而非整值替换，预置默认会把 json 里的型号
        ///   叠加重复。故初始化器给空列表，默认型号统一交给 ConfigStore.Load 的"空/缺省兜底"。
        /// </summary>
        public List<string> ProductModels { get; set; } = new List<string>();

        /// <summary>
        /// 现场默认产品型号候选（V2.8，见 ProductModels）。对应现场相机程序映射：
        ///   U171-A：上相机点位 1~17、下相机点位 1~4；
        ///   Z121-A/B/C（V2.18.48 由旧 Z121 拆分）：上相机点位 1~18、下相机点位 1~3。
        ///   三个 Z121 分支型号的上相机程序号不同（见 DefaultCameras），下相机完全相同。
        /// 【V2.18.49 语义】这是"首次启动/空配置"的默认值，**不是每次都要保留的名单**：
        ///   用户在"产品型号配置…"弹窗删除的型号不得因为本方法存在而复活
        ///   （ConfigStore.EnsureModelIndexes 不再把它并入补号集合）。
        /// 返回全新列表实例，调用方可直接 AddRange/复制，不共享引用。
        /// </summary>
        public static List<string> DefaultProductModels() =>
            new List<string> { "U171-A", "Z121-A", "Z121-B", "Z121-C" };

        /// <summary>主界面显示窗口 / 标题栏配置</summary>
        public DisplayConfig Display { get; set; } = new DisplayConfig();

        /// <summary>图像保存配置</summary>
        public ImageConfig Image { get; set; } = new ImageConfig();

        /// <summary>
        /// 扫码枪配置列表（可选，未启用时使用模拟数据）。
        /// 【为什么是列表】现场可能有多台扫码枪（不同工位/不同门各一把），每台的通讯方式
        /// （串口/TCP）、IP/串口名都独立配置；任何一台扫到的条码都会更新当前产品序列号
        /// （进标题栏与 {SN} 存图目录）。一台也够用——配置里只留一行即可。
        /// </summary>
        public List<ScanConfig> Scanners { get; set; } = new List<ScanConfig>();

        /// <summary>
        /// 管理员登录安全配置（V1.9.0）：控制"系统设置"按钮的使用权限。
        /// 启用后点系统设置必须先登录管理员账号（每次点都校验，不记忆登录状态），
        /// 防止现场操作员随意修改设备/相机/存图等关键配置。
        /// </summary>
        public SecurityConfig Security { get; set; } = new SecurityConfig();

        /// <summary>
        /// 界面语言（V2.15.0 国际化）："zh-CN" 中文 / "en-US" 英文，默认中文。
        /// 设置窗体"显示"区有语言下拉：选中即预览生效（I18n.Language 热更）、保存写盘；
        /// 主界面/对话框文本经 I18n.T 按本值切换，无需重启软件。
        /// 日志（LogHelper）不受本值影响，始终中文（工程师排查用）。
        /// </summary>
        public string Language { get; set; } = "zh-CN";

        /// <summary>
        /// 界面主题（V2.16.2 深色模式）："Light" 浅色 / "Dark" 深色，默认浅色（与历史外观一致）。
        /// 主界面标题栏主题按钮点击即切换并写盘持久化（Utils.AppTheme.Theme 热更），重启后保持；
        /// json 缺字段/手改脏值由 ConfigStore.ApplyDefaults 经 AppTheme.Normalize 回落浅色。
        /// </summary>
        public string Theme { get; set; } = "Light";

        /// <summary>
        /// S7-300 / MES 中转配置（V2.18.0，JSON 段 `s7Relay`，见 S7RelayConfig）。
        /// 现场主控 PLC 是汇川、客户 MES 只支持西门子驱动，故增加一台 S7-300 做协议中转：
        /// 上位机按固定偏移把 SN/判定/心跳写进 S7-300 的 DB1，MES 只读 DB1（点表不改）。
        /// 施工依据见 docs/S7-300_MES中转_上位机二次开发指南.md。
        /// </summary>
        public S7RelayConfig S7Relay { get; set; } = new S7RelayConfig();

        /// <summary>
        /// 本地数据报表配置（V2.18.2，JSON 段 `report`，见 ReportConfig）。
        /// 按"件"记录 SN、型号、上下相机各自结果、总结果、点位数与点位明细（含图片路径），
        /// 存 SQLite（复用 Kaleidoscope 的 KxSqliteStore 写线程），供现场排查/追溯，不影响生产流程。
        /// </summary>
        public ReportConfig Report { get; set; } = new ReportConfig();
    }

    /// <summary>
    /// 相机通讯配置（基恩士 IV4-500CA）。
    /// IV4 支持 "TCP/IP 无协议通信"（最多 2 路连接），本文档按该方式对接：
    ///   - 触发拍摄：上位机往相机的 CommandPort 发 ASCII 指令（T1/T2/RT，判定结果走指令回帧）；
    ///   - 图像回传（V1.7.0 两种来源二选一，见 ImageSource）：
    ///       Ftp：相机作为 FTP 客户端把照片推到 Image.FtpRootDir，上位机监听新文件（默认，成熟）；
    ///       Tcp：上位机发 BR 指令直接从相机读最新图像（24bit 位图），免 FTP 落盘中转。
    /// 具体指令帧格式需以《IV4 系列通信、连接指南》为准，本模型可配帧字符串。
    /// </summary>
    public class CameraConfig
    {
        /// <summary>
        /// 相机编号/相机ID（V2.13.4）：**基恩士相机真正的编号**，与存图目录号一一对应——
        /// 上相机=`D:\IV存图\2`→CameraId=2、下相机=`D:\IV存图\1`→CameraId=1
        /// （V2.13.3 已确认存图地址与安装位置相反配对：上相机推到 \2、下相机推到 \1）。
        /// 设置窗体相机表第一列显示/编辑本值（从"行序序号"升级为"真正编号"，见 SettingsForm）。
        /// 【为什么不能直接用列表行序】PLC 通道地址按"相机列表位置"自动分配（第1台=协议40002=上相机），
        ///   列表顺序一旦为迁就编号而交换，40002 就会从"上相机"变成"下相机"，与 PLC 主站程序冲突。
        ///   故相机真编号独立存本字段，列表顺序保持不变；显示/日志归属用 CameraId（>0），
        ///   CameraId=0（旧配置无此字段）时回退"相机N"（N=列表位置 1 起的行序）兼容。
        /// 纯标识/展示字段，不参与任何通讯逻辑（PLC 通道仍按列表位置、存图点位仍按相机下标）。
        /// </summary>
        public int CameraId { get; set; }

        /// <summary>
        /// 相机名称/位置（V1.12.22，界面与日志显示用）：如"上相机"/"下相机"。
        /// 现场按安装位置称呼（上相机=19.87.6.213、下相机=19.87.6.212，CameraId 分别为 2/1，
        /// 见 DefaultCameras 与 docs/IrisVision.md §2.3/§7），显示在下拉框/状态灯文案里，
        /// 空值则界面只显示"相机N IP"。纯展示字段，不影响任何通讯逻辑。
        /// </summary>
        public string Name { get; set; } = "";

        /// <summary>相机 IP（V1.12.22 现场定稿：相机1=上相机=19.87.6.213，相机2 见 DefaultCameras）</summary>
        public string IpAddress { get; set; } = "19.87.6.213";

        /// <summary>
        /// 该相机的 FTP 上传目录（相机作为 FTP 客户端把照片推到这台，独立监听）。
        /// 为空时回退用全局 ImageConfig.FtpRootDir——多台相机务必各自配不同目录，否则图会混。
        /// </summary>
        public string FtpUploadDir { get; set; } = "";

        /// <summary>控制指令发送端口（基恩士无协议通信常用 8500，按现场实际改）</summary>
        public int CommandPort { get; set; } = 8500;

        /// <summary>
        /// 本相机在 PLC 从站的"拍照请求" DataStore 索引（V2.12.6 起每台相机一路 PLC 通道）。
        /// PLC 触发本相机拍照时写该地址=点位编号（1~255）、读走结果后复位写 0。
        /// 配置=DataStore 索引（PLC 协议号 = 索引 + 40000，填 2 就是协议 40002）。
        /// 【V2.13.4 起显式配置，废除"0=按相机序号自动"】每台相机的通道地址独立存本字段：
        ///   现场上相机=2（协议40002）、下相机=3（协议40003），默认相机已在此预置（见
        ///   DefaultCameras）。0=未配置该相机通道——运行时不轮询此相机（请求恒视为无），
        ///   新增相机必须与 PLC 梯形图协商好寄存器（建议请求 40008 起，避开扫码 1/型号 7~11、
        ///   扫码结果 4、上相机 2/下相机 3）后在此显式填写。列表顺序从此不再决定通道地址。
        /// </summary>
        public int PlcRequestAddress { get; set; }

        /// <summary>
        /// 本相机在 PLC 从站的"拍照结果" DataStore 索引（上位机写：0=复位、1=OK、2=NG、3=点位禁用跳过）。
        /// 【V2.13.4 起显式配置，废除"0=按相机序号自动"】上相机=5（协议40005）、下相机=6（协议40006），
        /// 默认相机已在此预置；0=未配置结果通道（WriteCameraResult 跳过该台不写）。
        /// </summary>
        public int PlcResultAddress { get; set; }

        // ─── IV4 无协议通信指令表（《IV4 通信、连接指南》）───
        // 指令均以 CR(0x0D) 终止；T 系列指令含义见 docs/IrisVision.md 第四部分

        /// <summary>仅触发拍摄指令（T1[CR]），响应回显 T1。用于"只触发、判定另取"场景。</summary>
        public string TriggerCommand { get; set; } = "T1";

        /// <summary>触发＋读取判定结果指令（T2[CR]），响应 RT, 工具结果(标准/详细)[CR]。</summary>
        public string TriggerAndReadCommand { get; set; } = "T2";

        /// <summary>单独读取判定结果指令（RT[CR]），响应同 T2。</summary>
        public string ReadResultCommand { get; set; } = "RT";

        /// <summary>
        /// 切换相机程序编号（PW 指令，0~127，负值=不切换）。
        /// ⚠️ **V1.12.25 起废弃（点位级映射接管）**：触发切程序不再读本字段，改由
        ///    StationPrograms（点位→程序号映射表）决定——每台相机在表里配了哪些点位、
        ///    就切到对应的程序号；没配的点位一律不切换（保持相机当前程序）。
        ///    本字段仅保留给旧配置兼容（防止老 json 里的 programNo 被反序列化时丢失，无害）。
        /// </summary>
        public int ProgramNo { get; set; } = -1;

        /// <summary>
        /// 本相机的"点位→相机程序号"映射表（V1.12.25，设置页 WindowPointForm 同页编辑）。
        ///
        /// 【为什么用"每相机一张表"】现场是"28 个窗口（点位）对应两台相机"：上相机拍一部分点位、
        /// 下相机拍另一部分（比如上相机管前 14 个点、下相机管后 14 个），不是每台相机都拍全部点位。
        /// 所以点位→程序号必须按相机分表：某相机表里配了哪些点位 == 这台相机负责拍哪些点位；
        /// 且不同相机的同名程序（P000/P001…）是各相机自己的程序库，互相独立，必须各自配置。
        ///
        /// 【V2.8 按型号分表】本字段作为"无型号/默认"的表兜底——运行时优先查本相机
        ///   ModelStationPrograms 里与当前产品型号同名的那张表（见 ProductionCoordinator
        ///   ResolveProgramForStation），没配该型号的表才回退本默认表。历史上本字段是唯一映射源，
        ///   保留它保证旧配置兼容、也让"不管型号"的场景不用每个型号都建表。
        ///
        /// 【触发逻辑】ProductionCoordinator.TriggerOneCamera 在触发前查出"本轮该相机要填的窗口"对应
        /// 的点位号，在本表里查该点位对应的程序号：命中→发 PW 切换后再触发；未命中→不切换
        /// （该点位不归本相机拍，或还没配映射，保持相机当前程序）。不会像旧固定 ProgramNo 那样误切。
        ///
        /// 【JSON 形态】stationPrograms: [ { "stationNo":1, "programNo":0 }, ... ]，小驼峰。
        /// 点位号对应存图点位（DisplayConfig.WindowStationMap 的取值，1~9999）；程序号 0~127 合法（0 也是程序）。
        /// </summary>
        public List<StationProgramItem> StationPrograms { get; set; } = new List<StationProgramItem>();

        /// <summary>
        /// 本相机按【产品型号】分组的"点位→相机程序号"映射表（V2.8，设置页 WindowPointForm 型号下拉编辑）。
        ///
        /// 【为什么按型号分表】现场同一台相机的程序库分型号：U171-A/Z121-A/B/C 等不同产品型号对应的
        ///   相机程序号不同（例：上相机 U171-A 用 P000~P012、Z121-A/B/C 用 P013~P031，点位归属也不同）。
        ///   型号列表来自 AppConfig.ProductModels，切型号后查对应型号的表切程序，型号没配的表就
        ///   回退 StationPrograms 默认表。每张表结构同 StationPrograms（点位→程序号）。
        ///
        /// 【JSON 形态】modelStationPrograms: [
        ///     { "modelName":"U171-A", "programs":[ { "stationNo":1, "programNo":0 }, ... ] }, ... ]。
        /// </summary>
        public List<ModelStationPrograms> ModelStationPrograms { get; set; } = new List<ModelStationPrograms>();

        /// <summary>
        /// 当前产品型号下的"点位→程序号"映射表（V2.12.1，自适应布局/窗口解析共用）：
        ///   ① 优先在 ModelStationPrograms 里找与指定型号同名的那张表（大小写不敏感），命中即返回它；
        ///   ② 型号没配表 / ModelStationPrograms 为空 → 回退默认表 StationPrograms（旧兼容 + 不区分型号）。
        /// 返回的列表可能为空（该相机在当前型号下没有任何点位配置），调用方按空表处理即可。
        /// 【为什么抽出来】自适应窗口布局（窗口总数=点位数+额外窗口数，V2.18.32）、运行时"PLC点位→窗口"解析、
        ///   点位矩阵相机标签展示三处都需要"按型号取某相机的点位表"，收敛成一处查表逻辑避免三处各写。
        /// </summary>
        public List<StationProgramItem> ProgramsFor(string productModel)
        {
            if (!string.IsNullOrWhiteSpace(productModel) && ModelStationPrograms != null)
            {
                foreach (var m in ModelStationPrograms)
                {
                    if (m != null && m.Programs != null
                        && string.Equals(m.ModelName, productModel, StringComparison.OrdinalIgnoreCase))
                        return m.Programs;
                }
            }
            return StationPrograms ?? new List<StationProgramItem>();
        }

        /// <summary>
        /// 判定结果输出格式（OF 指令，V1.12.18）：留空/非法则不发送（相机用默认标准格式）。
        /// 可选值（固定 2 字符）：
        ///   "00" 标准（多主控无效/分类）——T2 响应 "RT,工具结果(标准)[CR]"（默认，8 位判定位）；
        ///   "01" 详细（多主控无效/分类）——T2 响应 "RT,工具结果(详细)[CR]"；
        ///   "02" 标准（主控编号）；
        ///   "03" 详细（主控编号）。
        /// 触发前若配置则先发 "OF,nn[CR]"（响应 "OF[CR]"）再切程序/触发。设置后连接断开或断电前一直保持。
        /// </summary>
        public string OutputFormat { get; set; } = "";

        /// <summary>
        /// 是否让相机直接回传判定结果（T2）。
        /// true(默认)：判定 OK/NG 直接来自 IV4 内部判定，准确；
        /// false：退化为"FTP 图到达即记 OK"的旧逻辑（仅现场未配判定时用）。
        /// </summary>
        public bool ReadResultFromCamera { get; set; } = true;

        /// <summary>
        /// 判定合格字符：标准结果里 8 位中的"合格位"。默认 '0' 表示该工具 OK。
        /// IV4 约定：'0'=OK、'1'=NG；另有 '4'(未进行) / '-'(该工具未启用)。
        /// 遇 '4'/'-'/未知一律保守判 NG，避免漏放不良。
        /// </summary>
        public string OkChar { get; set; } = "0";

        /// <summary>等待一条指令响应（除 Connect 外，如 T2/RT 的拍摄+判定耗时）毫秒数</summary>
        public int ResponseTimeoutMs { get; set; } = 5000;

        /// <summary>单次收发包超时（毫秒），防相机掉线后调用线程卡死</summary>
        public int TimeoutMs { get; set; } = 3000;

        /// <summary>触发后等相机 FTP 新图的最长毫秒数（超时视为取像失败）</summary>
        public int ImageWaitMs { get; set; } = 10000;

        /// <summary>
        /// 取图来源（V1.7.0，现场二选一实测后定，大小写不敏感）：
        ///   "Ftp"（默认）：相机作 FTP 客户端把照片推到上位机目录，上位机监听新图（现方案，成熟稳定）；
        ///   "Tcp"       ：上位机发 BR 指令直接从相机读最新图像（24bit 位图），触发后同步读回，
        ///                  链路更短（不经过 FTP 服务器落盘中转），依赖相机的 TCP/IP 无协议通信；
        /// 其他取值一律按 Ftp 兜底（旧配置无需迁移）。
        /// </summary>
        public string ImageSource { get; set; } = "Ftp";

        /// <summary>
        /// 读取图像数据指令名（仅 ImageSource=="Tcp" 时使用）：IV4 手册原文 "BR,m[CR]"，
        /// BR 读"最新图像"（24bit 位图格式），响应 "BR,nnnnnnnnnn,ddddddd,图像数据"，
        /// 其中 nnnnnnnnnn=合计触发编号（仅透出日志），ddddddd=图像数据的数据长度。
        /// 此字段只存指令名（默认 "BR"），参数 m 见 ReadImageMode，发送时拼成 "BR,m"。
        /// </summary>
        public string ReadImageCommand { get; set; } = "BR";

        /// <summary>
        /// BR 指令的数据格式参数 m（拼成 "BR,m" 发送）。m=压缩率：
        ///   "0"=无压缩（原图，数据量大、传输慢）；
        ///   "1"=1/2 压缩（数据量减半，现场默认，取图更快）。
        /// </summary>
        public string ReadImageMode { get; set; } = "1";

        /// <summary>
        /// 相机 FTP 主动上传目录 = 上位机 ImageConfig.FtpRootDir，
        /// 上位机用 FileSystemWatcher 监听新图。
        /// </summary>
        public bool EnableFtpMonitor { get; set; } = true;

        /// <summary>
        /// 现场默认的两台相机（V1.12.22 定稿：相机1=上相机、相机2=下相机）。
        /// 相机1=上相机=19.87.6.213 → FTP 取图目录 D:\IV存图\2；
        /// 相机2=下相机=19.87.6.212 → FTP 取图目录 D:\IV存图\1。
        /// ⚠️【V2.13.3 目录互换修正】上/下相机的 FTP 取图目录与"安装位置"相反配对（上相机推到
        ///   \2、下相机推到 \1）——这是现场实测相机推图目标（基恩士工程师配置如此）。
        ///   此前版本默认写成"上相机→\1、下相机→\2"，导致：相机触发走 IP 指令【正确】，
        ///   但取图扫 FTP 目录【拿到对面相机的图】——MainForm 窗口显示的图片与触发相机错位。
        ///   本次互换回来；设备推图方向不变，仅是"上位机取图目录"对齐实际推图位置。
        /// 其余参数取模型默认。
        /// 【V2.8 预置型号映射】每台相机按型号预置"点位→程序号"表（ModelStationPrograms，
        ///   现场定稿，见下）：切到对应型号后触发相机前自动切程序。
        ///   上相机：U171-A→点位1~17（V2.18.48 按客户换型方案定稿：点位5/6 由 P002 改 P004，
        ///   其余不变）；Z121-A/B/C→点位1~18（三者的程序号有差异，见下方 Table 实参，
        ///   V2.18.48 按客户换型方案由旧 Z121 拆分；V2.18.70 按客户实拍修正 Z121-B 点位18
        ///   由 P027 改 P024）；
        ///   下相机：U171-A→点位1~4/P000~P003；Z121-A/B/C→点位1~3/P005~P007（三者相同）。
        ///   （V2.15.21 现场更新上相机映射：U171 点位缩到 1~17；V2.18.48 型号更名为 U171-A，
        ///   旧 Z121 拆分为 A/B/C 三个型号，旧表已删除，ConfigStore 会把现场旧配置自动迁移。）
        ///   没列出的型号（如现场自定义型号）运行时查不到型号表，
        ///   回退默认表 StationPrograms（本次未预置 → 不切换程序，保持相机当前程序）。
        /// 【为什么收敛成一个方法】三处需要"默认两台相机"（未配置时 AppConfig.Cameras 的
        ///   初值、主窗体 BuildServices 的空配置兜底、设置窗体空表格默认行/添加行），
        ///   若各自硬编码 IP，改现场 IP 要改好几个地方、极易漏。统一走本方法，
        ///   现场换相机 IP 只改这一处即可。
        /// 【注意】返回的是全新实例列表，调用方可直接 AddRange/遍历，不会与原来的配置共享引用。
        /// </summary>
        public static List<CameraConfig> DefaultCameras()
        {
            return new List<CameraConfig>
            {
                new CameraConfig
                {
                    Name = "上相机",
                    CameraId = 2,   // V2.13.4：基恩士真编号=存图目录号（上相机→D:\IV存图\2）
                    IpAddress = "19.87.6.213",
                    FtpUploadDir = @"D:\IV存图\2",
                    PlcRequestAddress = 2,   // 协议 40002 上相机请求（V2.13.4 起显式配置，不再按列表序自动）
                    PlcResultAddress = 5,    // 协议 40005 上相机结果
                    ModelStationPrograms = new List<ModelStationPrograms>
                    {
                        // V2.18.48：U171 更名为 U171-A（客户侧只保留这一款），并按最新定稿
                        // 修正点位 5/6 的程序号（P002 → P004）；其余 15 个点位与旧表一致。
                        new ModelStationPrograms { ModelName = "U171-A", Programs = Table(
                            (1, 0), (2, 1), (3, 2), (4, 2), (5, 4), (6, 4), (7, 3), (8, 5),
                            (9, 6), (10, 8), (11, 9), (12, 10), (13, 10), (14, 11), (15, 10),
                            (16, 10), (17, 12)) },
                        // V2.18.48 客户换型方案：旧 Z121 拆成 Z121-A/B/C 三个产品型号，
                        // 上相机程序号按型号不同（点位 7/8 有差异），下相机三型号保持完全一致。
                        // 【V3.0.0 点位表精简（客户 2026-12-12 现场确认）】下列点位在相机程序库
                        // 里没有对应程序、现场不拍照，直接从点位表移除（效果等价于窗口禁用，
                        // 且按型号天然隔离——旧全局 windowEnabled 不区分型号会串）：
                        //   Z121-A/C：移除点位 12、14、15、16、17（剩 13 条）；
                        //   Z121-B  ：再额外移除点位 8（7/8 同程序 P030，只留 7），共 12 条。
                        // 移除后窗口总数：A/C=上13+下3=16、B=上12+下3=15（U171-A 21 窗不受影响）。
                        // 已部署旧配置由 ConfigStore.RemoveZ121NonShootingStations 自动迁移。
                        new ModelStationPrograms { ModelName = "Z121-A", Programs = Table(
                            (1, 13), (2, 14), (3, 28), (4, 15), (5, 16), (6, 18), (7, 19), (8, 20),
                            (9, 21), (10, 21), (11, 23), (13, 24), (18, 27)) },
                        // V2.18.70：点位 18 客户 2026-12-12 定稿为 P024（旧预置 P027 写错，
                        // 与点位 13~17 用同一程序）；已部署配置由 ConfigStore.FixZ121BStation18 自动修正。
                        // V3.0.0：点位 8/12/14~17 无程序不拍照，已从表中移除（见上方说明）。
                        new ModelStationPrograms { ModelName = "Z121-B", Programs = Table(
                            (1, 13), (2, 14), (3, 28), (4, 15), (5, 16), (6, 18), (7, 30),
                            (9, 21), (10, 21), (11, 23), (13, 24), (18, 24)) },
                        new ModelStationPrograms { ModelName = "Z121-C", Programs = Table(
                            (1, 13), (2, 14), (3, 28), (4, 15), (5, 16), (6, 18), (7, 31), (8, 20),
                            (9, 21), (10, 21), (11, 23), (13, 24), (18, 27)) }
                    }
                },
                new CameraConfig
                {
                    Name = "下相机",
                    CameraId = 1,   // V2.13.4：基恩士真编号=存图目录号（下相机→D:\IV存图\1）
                    IpAddress = "19.87.6.212",
                    FtpUploadDir = @"D:\IV存图\1",
                    PlcRequestAddress = 3,   // 协议 40003 下相机请求（V2.13.4 起显式配置，不再按列表序自动）
                    PlcResultAddress = 6,    // 协议 40006 下相机结果
                    ModelStationPrograms = new List<ModelStationPrograms>
                    {
                        // V2.18.48：下相机 U171 仅随上相机一起更名为 U171-A，映射不变；
                        // 三个 Z121 分支型号点位/程序号完全一致（客户明确要求保持不变）。
                        new ModelStationPrograms { ModelName = "U171-A", Programs = Table(
                            (1, 0), (2, 1), (3, 2), (4, 3)) },
                        new ModelStationPrograms { ModelName = "Z121-A", Programs = Table(
                            (1, 5), (2, 6), (3, 7)) },
                        new ModelStationPrograms { ModelName = "Z121-B", Programs = Table(
                            (1, 5), (2, 6), (3, 7)) },
                        new ModelStationPrograms { ModelName = "Z121-C", Programs = Table(
                            (1, 5), (2, 6), (3, 7)) }
                    }
                }
            };
        }

        /// <summary>
        /// 构建一张"点位→程序号"映射表（默认相机预置表用，见 DefaultCameras 与
        /// ModelStationPrograms）。每个参数是 (点位, 程序号) 元组，直接转成 StationProgramItem。
        /// 程序号范围 0~127（0 是合法程序 P000），越界值可在触发时由 SwitchProgram 自动夹取。
        /// </summary>
        private static List<StationProgramItem> Table(params (int station, int program)[] rows)
        {
            var list = new List<StationProgramItem>();
            if (rows != null)
            {
                foreach (var r in rows)
                    list.Add(new StationProgramItem { StationNo = r.station, ProgramNo = r.program });
            }
            return list;
        }
    }

    /// <summary>
    /// 单个"点位→相机程序号"映射条目（V1.12.25，装在 CameraConfig.StationPrograms 列表里）。
    /// 每个条目含义：本相机在 Photograph/拍摄"点位 StationNo"前，先发 PW 把相机切到"程序 ProgramNo"。
    /// - StationNo：存图点位号（1~9999，与 DisplayConfig.WindowStationMap 的取值一致；对应上位机"检测点位"）；
    /// - ProgramNo：相机程序号（0~127 合法，0 也是真实程序——默认配置注意别把 0 当"未设置"）。
    /// 触发时按当前点位查本表，命中→切换，未命中→不切换（该点位不归本相机/还没配映射）。
    /// </summary>
    public class StationProgramItem
    {
        /// <summary>拍照点位号（1~9999，相机局部点位：上下相机各自从 1 起、会重复，
        /// 与"存图 {点位}"同源，存图靠 {相机} 目录层隔离；见 CameraConfig.ProgramsFor 注释）。</summary>
        public int StationNo { get; set; }

        /// <summary>该点位在本相机上对应的相机程序号（0~127，0 合法）</summary>
        public int ProgramNo { get; set; } = -1;
    }

    /// <summary>
    /// 某个【产品型号】下，本相机的"点位→相机程序号"映射表（V2.8，装在
    /// CameraConfig.ModelStationPrograms 列表里，每个型号一张表）。
    /// - ModelName：产品型号名（对应 AppConfig.ProductModels 里的型号，如 "U171-A"；
    ///   运行时与 AppConfig.ProductModel 按名称匹配，大小写不敏感）；
    /// - Programs：与 StationPrograms 相同结构的点位→程序号表（StationProgramItem 列表）。
    /// 触发切程序时按当前型号查本表；型号没配表 → 回退 CameraConfig.StationPrograms 默认表。
    /// </summary>
    public class ModelStationPrograms
    {
        /// <summary>产品型号名（与 AppConfig.ProductModel/ProductModels 对应，如 "U171-A"）</summary>
        public string ModelName { get; set; } = "";

        /// <summary>该型号下本相机的"点位→程序号"映射表（结构同 StationPrograms）</summary>
        public List<StationProgramItem> Programs { get; set; } = new List<StationProgramItem>();
    }

    /// <summary>
    /// 单个"窗口→(相机, 点位)"映射条目（V2.13，装在 ModelWindowPointMap.Points 列表里；
    /// V2.13.4 起关联键由"相机列表下标"升级为"相机ID CameraId"）。
    /// 含义：某个显示窗口对应"相机 CameraId 的点位 StationNo"。
    /// - CameraId：相机 ID（CameraConfig.CameraId，基恩士真编号，现场上=2/下=1）。
    ///   【为什么不用列表下标（V2.13.4 彻底重构）】点位归属是相机的"身份"属性，必须跟相机本身走；
    ///   若存列表下标，一旦相机增删/换序，映射就错位指向别的相机。存 CameraId 则列表顺序彻底自由
    ///   （PLC 通道由每台相机自己的 PlcRequestAddress 决定，不再按列表位置推导）。
    ///   旧配置（V2.13 存的 cameraIndex）反序列化后 CameraId=0，由 ConfigStore 检测后重置默认铺排。
    /// - StationNo：相机点位号（1~9999，本相机点位表里的点位号，上下相机各自从 1 起会重复）。
    /// 运行时 PLC 请求 (相机, 点位) → 反查本表定位唯一窗口（见 ProductionCoordinator
    /// TryResolveActiveWindow）；存图点位=StationNo（文件名 {点位}，靠 {相机} 目录层隔离）。
    /// </summary>
    public class WindowPointItem
    {
        /// <summary>相机 ID（CameraConfig.CameraId，基恩士真编号，上=2/下=1；0=旧配置回退行序）</summary>
        public int CameraId { get; set; }

        /// <summary>相机点位号（1~9999，本相机点位表里的点位号）</summary>
        public int StationNo { get; set; }
    }

    /// <summary>
    /// 某个【产品型号】下，窗口↔点位 的独立映射表（V2.13，装在
    /// DisplayConfig.WindowPointMaps 列表里，每个型号一张表）。
    /// - ModelName：产品型号名（与 AppConfig.ProductModel/ProductModels 对应，如 "U171-A"）；
    /// - Points：窗口→(相机,点位) 映射（长度 = 该型号窗口总数 = 各相机点位表条目和）。
    /// 默认铺排 = "前上相机后下相机、各相机点位表顺序"（DefaultWindowPointMap）；
    /// 手动编辑点位/拖拽换位后此表偏离默认；恢复默认=重置为默认铺排。
    /// </summary>
    public class ModelWindowPointMap
    {
        /// <summary>产品型号名（与 AppConfig.ProductModel/ProductModels 对应，如 "U171-A"）</summary>
        public string ModelName { get; set; } = "";

        /// <summary>
        /// 【V2.18.32】该型号在"相机点位表条目数"之外额外增加的窗口数（默认 0）。
        /// <para>语义：窗口总数 = 点位数 + ExtraWindows（见 DisplayConfig.ResolveLayout），
        /// 多出来的窗口是【空窗口】（Points 尾部 null 条目），可在"窗口/点位配置"里
        /// 点【增加窗口】追加、双击格子设置点位/程序号。</para>
        /// <para>为什么按型号存：不同型号的点位表条目数不同（U171-A=21、Z121-A/B/C=21…），
        /// 额外窗口是"这个型号的显示布局"的一部分，切型号应各用各的，不能共用一个全局值。</para>
        /// <para>旧配置没有本字段（反序列化为 0）：ConfigStore.EnsureWindowPointMaps 会按
        /// "旧非自适窗口数=行×列"自动迁移出等值的 ExtraWindows，保证升级后窗口数不变。</para>
        /// </summary>
        public int ExtraWindows { get; set; }

        /// <summary>窗口→(相机,点位) 映射（长度=该型号窗口总数，Points[i]=窗口 i+1）</summary>
        public List<WindowPointItem> Points { get; set; } = new List<WindowPointItem>();

        /// <summary>
        /// 【V3.0.0 窗口启用列表按型号存】该型号下"第 i+1 号窗口是否启用"。
        /// <para><b>为什么按型号存</b>：窗口编号绑定"该型号的相机点位表条目顺序"，不同型号点位表
        /// 完全不同（U171-A 21 条、Z121-A/C 16 条、Z121-B 15 条），一套全局列表切型号时会被
        /// "按当前型号窗口数截断/补齐"，无法同时服务多个型号——现场表现为"给 A 型号禁用的窗口
        /// 在 B 型号上禁错了点位"。按型号各存一份后互不干扰。</para>
        /// <para><b>长度语义</b>：约定长度 = 该型号窗口总数，读取一律走
        /// <see cref="DisplayConfig.ResolveWindowEnabled"/>——长度不足按 true 补、超长截断；
        /// 为 null/空表示该型号全部启用。保存时 ConfigStore.EnsureWindowPointMaps 会把已存在
        /// 的列表对齐到该型号窗口总数。</para>
        /// <para><b>写回入口</b>：只有 WindowPointForm 点【确定】时写（且只写本次真正动过禁用/启用
        /// 的型号）；主界面建窗、协调器跳过判定、设置页预览只读。</para>
        /// </summary>
        public List<bool> Enabled { get; set; }
    }

    /// <summary>
    /// PLC 通讯配置（V1.12.11 起角色反转：现场汇川 PLC 做 Modbus TCP 主站，上位机做从站）。
    /// 上位机监听本机 Port 端口（标准 502），等汇川主站 TCP 连入并读写上位机的保持寄存器区。
    /// IpAddress = 上位机监听绑定 IP（"0.0.0.0"=监听所有网卡，现场主机多网卡时可绑指定 IP）。
    ///
    /// 【V2.7 协议（docs/IrisVision.md §5.5）】请求-结果-复位三拍式握手：
    ///   PLC只写（上位机读）：40001 扫码请求(0/1)、40002 上相机拍照请求(1~255=点位)、40003 下相机拍照请求；
    ///   PLC只读（上位机写）：40004 扫码结果(0/1/2)、40005 上相机结果、40006 下相机结果、
    ///                        40007 型号序号 + 40008~40012 产品型号(ASCII，每寄存器 2 字符，高字节在前)、
    ///                        40013 起 扫码 SN 序列号(ASCII 编码规则同型号字符串，V2.15.17)。
    ///   流程：PLC 写请求=非0 → 上位机处理完写结果≠0 → PLC 读结果并复位请求=0 →
    ///         上位机看到请求=0 再复位结果=0，进入下一请求。
    ///   【地址说明（V2.12.3 定稿，替换 V2.12.2 的"减 40000 换算"）】配置里的地址字段统一存
    ///   【DataStore 索引】，PLC 侧协议号 = 索引 + 40000（协议 40002 上相机请求 → 索引 2）。
    ///   现场实测：PLC 写协议 40002 → 从站 DataStore[2]（功能测试 txtReadAddr 填 2 即读到），
    ///   配置直接填索引、业务层【零换算】（PlcService 已删除 ProtocolToIndex）。索引就是
    ///   汇川 PLC D 区习惯叫的 "D2/D3/D5" 这类数字，填 2 就是 2，不搞 40000 段的操作。
    /// </summary>
    public class PlcConfig
    {
        /// <summary>上位机从站监听绑定 IP（"0.0.0.0"=所有网卡；多网卡可填 19.87.6.230 绑定指定网卡）</summary>
        public string IpAddress { get; set; } = "0.0.0.0";

        /// <summary>上位机从站监听端口，Modbus TCP 标准 502</summary>
        public int Port { get; set; } = 502;

        /// <summary>上位机从站 UnitId（需与汇川主站通讯指令里的 UnitId 一致，默认 1）</summary>
        public byte UnitId { get; set; } = 1;

        /// <summary>单次读写超时（毫秒，从站模式主要用于日志/容错，不再阻塞主动连接）</summary>
        public int TimeoutMs { get; set; } = 2000;

        // ─── 寄存器地址映射（V2.7 协议，见 docs/IrisVision.md §5.5）───
        // 设计原则：定长请求放前面，结果与变长数据（型号）放后面，地址可向后扩展。

        /// <summary>PLC→上位机：扫码请求（V2.7）。PLC 写 1=请求扫码、0=无请求；上位机读到 1 触发扫码枪。配置=DataStore 索引 1（协议 40001）。</summary>
        public ushort ScanRequestAddress { get; set; } = 1;

        /// <summary>上位机→PLC：扫码结果（V2.7）。0=默认/复位，1=扫码OK，2=扫码NG（超时）。配置=索引 4（协议 40004）。</summary>
        public ushort ScanResultAddress { get; set; } = 4;

        /// <summary>上位机→PLC：产品型号序号地址（V2.14.13，协议 40007）。每次写型号时先把"该型号对应的序号"
        /// 写入本寄存器（型号序号来自 ModelIndexes 映射，见下方字段与 docs/IrisVision.md §5.5）；
        /// PLC 拿 40007 的序号即可快速区分型号（如 Z121-A/B/C=1、U171-A=2），不必解析型号字符串。</summary>
        public ushort ProductModelIndexAddress { get; set; } = 7;

        /// <summary>上位机→PLC：产品型号起始地址（V2.14.13，连续写 ProductModelLen 个寄存器，最多 10 字符）。
        /// 配置=索引 8（协议 40008）——40007 已让给型号序号，型号字符串整体后移一位从 40008 起写。</summary>
        public ushort ProductModelAddress { get; set; } = 8;

        /// <summary>产品型号寄存器数（V2.14.13，每个寄存器 2 字符，默认 5 个=10 字符；型号超 10 字符时
        /// 调大本值即可，40007 序号位不受影响。V2.18.22 起原本紧随其后的 SN 区已删除，型号区之后
        /// 没有其他寄存器占用，扩展无需再顾虑重叠）。</summary>
        public int ProductModelLen { get; set; } = 5;

        /// <summary>
        /// 产品型号 → PLC 型号序号 映射表（V2.14.13，JSON `modelIndexes`）：
        /// 每个产品型号对应一个 PLC 序号（写 40007），现场默认 Z121-A/B/C=1、U171-A=2（见 DefaultModelIndexes）。
        /// 设置窗体 PLC 区"型号→PLC序号"表格里维护（可增删行、改序号），运行时
        /// `PlcService.WriteProductModel` 按型号名（忽略大小写）查本表得序号写 40007；
        /// 型号没配序号时写 0（PLC 端视为未配置）。
        /// 【为什么放在 PlcConfig】序号是"型号在 PLC 通讯里的编码"，只被 PLC 写型号流程使用，
        /// 放 PLC 配置里与 40007 地址语义内聚；设置页 PLC 区同时展示地址与映射，一站式配置。
        /// </summary>
        public List<ModelIndexItem> ModelIndexes { get; set; } = new List<ModelIndexItem>();

        /// <summary>现场默认"产品型号 → PLC 序号"映射（V2.14.13，见 ModelIndexes）：
        /// Z121-A/B/C 同用序号 1、U171-A=2。返回全新列表实例，调用方可直接修改/复制，不共享引用。
        /// <para>【V2.18.48 型号更名/拆分】U171 更名为 U171-A（序号 2 不变）；旧 Z121 拆成三个分支，
        /// 三者在 PLC 侧不做区分（客户已沟通：机器人点位由 PLC 统一控制，是否拍照/切哪个相机程序
        /// 全由上位机按型号决定），故三者映射到同一个序号 1（沿用旧 Z121 的值），现场 PLC 梯形图
        /// 无需任何改动。</para></summary>
        public static List<ModelIndexItem> DefaultModelIndexes() =>
            new List<ModelIndexItem>
            {
                new ModelIndexItem { ModelName = "Z121-A", ModelIndex = 1 },
                new ModelIndexItem { ModelName = "Z121-B", ModelIndex = 1 },
                new ModelIndexItem { ModelName = "Z121-C", ModelIndex = 1 },
                new ModelIndexItem { ModelName = "U171-A", ModelIndex = 2 },
            };
    }

    /// <summary>
    /// 型号→PLC 序号映射项（V2.14.13，JSON 数组元素 `modelIndexes`）：一个产品型号对应一个 PLC 序号。
    /// - ModelName：产品型号名（与 AppConfig.ProductModel/ProductModels 对应，如 "Z121-A"，匹配忽略大小写）；
    /// - ModelIndex：该型号在 PLC 40007 寄存器里的序号（&gt;0 有效，0=未配置/不写序号）。
    /// </summary>
    public class ModelIndexItem
    {
        /// <summary>产品型号名（与 ProductModel/ProductModels 对应，如 "Z121-A"）</summary>
        public string ModelName { get; set; } = "";

        /// <summary>该型号的 PLC 型号序号（写 40007，&gt;0 有效，0=未配置）</summary>
        public int ModelIndex { get; set; }
    }

    /// <summary>
    /// 主界面显示配置：决定显示窗口矩阵、标题栏显示哪些项、OK/NG 颜色。
    /// V2.12.1 起窗口总数由"相机点位表"唯一决定（见 WindowCountFor），Rows/Columns
    /// 只在非自适模式下决定"排列宽度"（列数），行数不够自动补（见 ResolveLayout）。
    /// 【V2.13 窗口↔点位独立映射（WindowPointMaps）】在"窗口总数=各相机点位表条目和"的
    /// 前提下，允许手动调整"每个窗口显示哪个相机的哪个点位"（编辑点位/拖拽换位/恢复默认），
    /// 见 WindowPointMaps 字段注释。
    /// </summary>
    public class DisplayConfig
    {
        /// <summary>显示窗口行数（非自适模式下"期望行数"，放不下时自动补行；自适应下不使用）</summary>
        public int Rows { get; set; } = 4;

        /// <summary>显示窗口列数（非自适模式下决定矩阵宽度；自适应下不使用）</summary>
        public int Columns { get; set; } = 7;

        /// <summary>
        /// 显示窗口矩阵是否"自适应"（V2.12.0）：窗口行列的形状是否按点位自动算。
        /// 【窗口总数】
        ///   - 自适应（AutoFit=true）：= 各相机按当前运营产品型号查到的"点位→程序号"表
        ///     （ModelStationPrograms 对应型号表，型号没配表回退 StationPrograms 默认表）
        ///     点位条目数之和（上相机点位 + 下相机点位）——点位由相机点位表唯一决定，
        ///     上下相机点位号各自从 1 起会重复，窗口只是把点位条目"前上相机后下相机"
        ///     顺序铺排的格子（表里第 i 条点位 = 该相机起始窗口 + i）。
        ///   - 非自适应（AutoFit=false，V2.14.18 改）：= 用户手填的【行 × 列】（含自动补行），
        ///     点位不够时多出的格子是【空窗口】——主界面照样建窗、显示区填满，空窗口默认
        ///     不配置点位，可在"窗口/点位配置"里把点位交换/分配过去（见 DefaultWindowPointMap）。
        /// 【行列形状】
        ///   - 自适应（V2.14 起）：列最多 7，遍历列数取"行列和最小"（尽量接近方形）、
        ///     并列时列多者优先（优先增加列），让最后一行缺失的窗口最少；
        ///     例：1→1×1（单窗占满）、2→1×2、3→1×3、4→2×2、5→2×3、6→2×3、7→2×4、
        ///     22→4×6、28→4×7（铺满）。行多放不下时主窗体自动出竖直滚动条（见
        ///     MainForm.ApplyGridScrollLayout）。
        ///   - 非自适应：列 = 手填 Columns、行 = 手填 Rows（乘积不够放点位时自动补行），
        ///     手填决定排列形状，窗口总数 = max(行列乘积, 点位数 + 额外窗口数)（V2.18.32）；
        ///     主窗体显示时两种模式走同一套
        ///     "按显示区高度动态铺满/滚动"逻辑（V2.14.15：行数≤10 一律铺满平分显示区高度，
        ///     行高=显示区高/行数，与自适应铺满效果一致，见 MainForm.ApplyGridScrollLayout）。
        /// 勾选自适应后，设置在设置窗体的"显示窗口"行、切型号（标题栏/设置页）时自动重算；
        /// 【为什么加】现场 28 个窗口点位由两台相机分工，窗口数与型号点位强相关，手填行列容易
        /// 对不上；让窗口数跟随点位自动铺排，换型号即所见即所得。
        /// 【V2.14.1 默认勾选】默认值由 false 改 true：现场点位表是窗口数的唯一来源，自适应铺排
        /// 与存图点位/窗口映射解耦（V2.13 起点位可手动编辑，与行列形状无关），默认自适应更省心；
        /// 需要固定排列宽度时再取消勾选手填行列。
        /// </summary>
        public bool AutoFit { get; set; } = true;

        /// <summary>
        /// **映射点位数**（V2.12.1）：各相机按"当前产品型号"点位表 ProgramsFor(型号) 条目数之和，
        /// 至少 1（防除 0/空矩阵）。点位由相机点位表唯一决定（上下相机点位号各自从 1 起、会重复），
        /// 窗口默认只是将这些点位条目"前上相机后下相机"顺序铺排。
        /// 【与 ResolveLayout.windowCount 的关系（V2.14.18；V2.18.32 加额外窗口）】windowCount=主界面窗口控件总数：
        /// 自适应下 = 本值 + 该型号额外窗口数；非自适下 = max(行列乘积, 本值 + 额外窗口数)
        /// （可能 &gt; 本值，多出的格子=空窗口）。
        /// 存图点位/切程序/运行时反查仍以本值（点位数）为准，空窗口不参与。
        /// 主窗体矩阵 / WindowPointForm / 协调器 / ConfigStore / 设置页预览统一走本方法与
        /// ResolveLayout，禁止各层再各写一套窗口数计算。
        /// </summary>
        public static int WindowCountFor(IEnumerable<CameraConfig> cameras, string productModel)
        {
            int total = 0;
            foreach (var cam in cameras ?? new List<CameraConfig>())
                if (cam != null)
                    total += cam.ProgramsFor(productModel).Count;
            return Math.Max(1, total);
        }

        /// <summary>
        /// 统一窗口布局计算（V2.12.1；V2.14.18 非自适窗口总数改=行列乘积；V2.18.32 增加额外窗口）：
        /// 返回 (行, 列, 窗口总数)，所有使用窗口矩阵的层共用。**windowCount = 主界面要创建的窗口控件总数**：
        ///   - 自适应（autoFit=true）：窗口总数 = WindowCountFor（点位数） + extraWindows
        ///     （该型号额外增加的窗口数，默认 0），行列按总数自动铺排，尾部缺格留空；
        ///   - 非自适应（autoFit=false）：窗口总数 = **max(行×列, 点位数 + extraWindows)**——
        ///     旧版"行列乘积即窗口总数（点位不够多出的格子=空窗口）"的行为原样保留，
        ///     extraWindows 在此之上继续追加；行列放不下时自动补行。
        ///     **最后一行不满时尾部空格不建窗**（V2.18.32 起，保证【增加窗口】能精确 +N
        ///     而不是 +一整行；旧配置的行×列窗口由上面的 max 保持不缩水）。
        /// 【点位数】恒 = WindowCountFor（相机点位表条目和，≥1）——点位由相机表唯一决定，存图/切程序
        ///   仍以它为准；空窗口（额外窗口/尾部空槽）不参与点位。
        /// 【V2.18.32 额外窗口】extraWindows 来自该型号的 ModelWindowPointMap.ExtraWindows：
        ///   - 默认 0 = 与旧版行为一致（自适应=点位数、非自适=行×列，旧"行列乘积空窗口"
        ///     由下面的 max 语义原样保住，ConfigStore 不做任何迁移）；
        ///   - WindowPointForm 的【增加窗口】按钮把它 +N，多出的窗口是空窗口（Points 尾部 null），
        ///     双击可设置点位/程序号。
        /// 【行列形状】
        ///   - 自适应（V2.14 新规则）：列数遍历 1..min(7,总数)，行 = ceil(总数/列)，
        ///     取"行+列"最小的方案（越接近方形越好），并列时列数多者优先（优先增加列）——
        ///     效果是让缺的格子集中在最后一行且最少，窗口尽量大、占满显示区域；
        ///     例：1→1×1、2→1×2、3→1×3、4→2×2、5→2×3、6→2×3、7→2×4、28→4×7。
        ///   - 非自适应：列 = 手动 columns（≥1，上限 7，与自适应一致）、行 = 手动 rows（≥1），
        ///     总数超过 rows×columns 时自动补行到 ceil(总数/列)；尾部不满的格子不建窗。
        /// </summary>
        public static (int rows, int cols, int windowCount) ResolveLayout(
            IEnumerable<CameraConfig> cameras, string productModel,
            bool autoFit, int manualRows, int manualCols, int extraWindows = 0)
        {
            int baseCount = Math.Max(1, WindowCountFor(cameras, productModel));
            int extra = Math.Max(0, extraWindows);       // 脏值防御：负数按 0
            int extraTotal = baseCount + extra;          // "点位数 + 额外窗口"口径
            if (autoFit)
            {
                int total = extraTotal;
                // V2.14 自适应铺排：遍历所有可用列数，选"行列和最小"者（尽量接近方形）、
                // 并列时列多者优先（优先增加列）。同时满足"窗口尽量放大占满显示区"（行少）与
                // "最后一行缺失最少"（缺格 R*C-N 在方形排布下自然少）。行多为极端场景，
                // 由主窗体 ApplyGridScrollLayout 出滚动条承接，这里只保证形状。
                int bestRows = 1, bestCols = 1, bestSum = int.MaxValue;
                int maxCols = Math.Min(7, Math.Max(1, total));   // 列数最多 7
                for (int cols = 1; cols <= maxCols; cols++)
                {
                    int rows = (total + cols - 1) / cols;        // ceil(total / cols)
                    int sum = rows + cols;
                    if (sum < bestSum || (sum == bestSum && cols > bestCols))
                    { bestSum = sum; bestRows = rows; bestCols = cols; }
                }
                return (bestRows, bestCols, total);
            }
            // 非自适应：列 = 手填 columns（上限 7，V2.14.15 与自适应一致）、行 = 手填 rows（≥1）。
            // 【窗口总数 = max(行×列, 点位数+额外窗口)】——**这是兼容旧配置的关键**：
            //   旧版非自适窗口总数恒=行×列（点位不够多出的格子=空窗口），升级后 extra=0，
            //   若直接返回"点位数+extra"会让旧配置的窗口数缩水（如 4×7=28 格缩成 21 格，
            //   窗口映射/启用列表被截断，现场窗口凭空消失）。取 max 后旧行为分毫不变；
            //   【增加窗口】让"点位数+extra"超过行×列后才真正追加新格子。
            //   行列放不下时自动补行到 ceil(总数/列)；尾部不满的格子不建窗（V2.18.32：
            //   这样【增加窗口】能精确 +N，不会因为补行一次性多出整行空窗口）。
            int cols2 = Math.Max(1, Math.Min(7, manualCols));
            int rows2 = Math.Max(1, manualRows);
            int total2 = Math.Max(rows2 * cols2, extraTotal);
            if (rows2 * (long)cols2 < total2)                // 手填行列放不下 → 自动补行
                rows2 = (int)Math.Ceiling(total2 / (double)cols2);
            return (rows2, cols2, total2);
        }

        /// <summary>
        /// 计算自适应布局（V2.12.0，等价于 ResolveLayout(autoFit:true)）：根据相机列表 + 当前产品型号，
        /// 返回 (行, 列, 窗口总数)。窗口总数 = 各相机 ProgramsFor(型号) 点位表条目数之和（至少 1）
        /// + extraWindows（V2.18.32 额外窗口）。
        /// 主窗体 BuildWindowGrid / 设置窗体预览 / 协调器等处统一调用，保证各层看到的行列一致。
        /// </summary>
        public static (int rows, int cols, int windowCount) AutoFitLayout(
            IEnumerable<CameraConfig> cameras, string productModel, int extraWindows = 0)
        {
            return ResolveLayout(cameras, productModel, true, 1, 1, extraWindows);
        }

        /// <summary>
        /// 【V2.18.32】查某产品型号的"额外窗口数"（ModelWindowPointMap.ExtraWindows，缺表/脏值返回 0）。
        /// <para>窗口总数 = WindowCountFor + 本值（见 ResolveLayout）。主窗体/配置对齐/设置页预览/
        /// 点位配置窗体统一走本方法，禁止各处自己遍历 WindowPointMaps 各写一套。</para>
        /// </summary>
        public static int ExtraWindowsFor(IEnumerable<ModelWindowPointMap> maps, string productModel)
        {
            if (maps == null || string.IsNullOrWhiteSpace(productModel)) return 0;
            foreach (var m in maps)
            {
                if (m != null && string.Equals(m.ModelName, productModel, StringComparison.OrdinalIgnoreCase))
                    return Math.Max(0, m.ExtraWindows);
            }
            return 0;
        }

        /// <summary>
        /// 计算自适应下"每台相机的窗口起始序号"（V2.12.0）：第 i 台相机的点位表条目排在
        /// 窗口区间的起点（前缀和）。用于"前上后下分组"定位某个点位对应哪个窗口编号；
        /// 也供 WindowPointForm 按相机标注每个窗口的归属与点位描述。
        /// 返回列表长度=相机数；元素=该相机点位表首条目的窗口编号（1 起），下一台是其前缀和+1。
        /// </summary>
        public static List<int> AutoFitCameraStarts(IEnumerable<CameraConfig> cameras, string productModel)
        {
            var starts = new List<int>();
            int acc = 1;                                                 // 窗口编号从 1 开始
            foreach (var cam in cameras ?? new List<CameraConfig>())
            {
                starts.Add(acc);
                if (cam != null) acc += cam.ProgramsFor(productModel).Count;
            }
            return starts;
        }

        /// <summary>
        /// 生成某型号的【默认窗口↔点位映射】（V2.13；V2.14.18 支持空窗口）：按"前上相机后下相机、
        /// 各相机点位表条目顺序"铺排——窗口 1 起，依次取相机 0 点位表第 1、2…条，再取相机 1 点位表
        /// 第 1、2…条。
        /// 【长度】返回列表长度 = windowCount（= ResolveLayout.windowCount，即主界面窗口控件总数）：
        ///   - 前"点位数"（各相机点位表条目和）个元素 = 有效点位条目（WindowPointItem）；
        ///   - 尾部"windowCount − 点位数"个元素 = **null（空窗口）**——【增加窗口】追加的窗口、
        ///     或非自适行列多出的占位格子，默认不配置点位，用户可在点位配置里把点位分配过去。
        /// 【V2.13.4 关联键升级】条目存 CameraId（CameraConfig.CameraId，真编号）；相机 ID 为 0
        /// （旧配置）时用列表行序兜底，保证唯一可反查。
        /// 与 V2.12.1 的"窗口=相机点位表条目"隐式铺排等价——不编辑时默认映射=这个，行为零变化。
        /// </summary>
        public static List<WindowPointItem> DefaultWindowPointMap(
            IEnumerable<CameraConfig> cameras, string productModel, int windowCount)
        {
            var list = new List<WindowPointItem>();
            int ci = 0;                                          // 相机列表下标（仅铺排顺序，非关联键）
            foreach (var cam in cameras ?? new List<CameraConfig>())
            {
                if (cam == null) { ci++; continue; }             // 空安全：跳过被手改成 null 的元素，下标照常累加
                var table = cam.ProgramsFor(productModel);
                if (table != null)
                {
                    int camId = cam.CameraId > 0 ? cam.CameraId : ci + 1;   // 相机ID（0 回退行序）
                    foreach (var it in table)
                    {
                        if (it == null) continue;                // 空安全：点位表里混入 null 条目时跳过
                        list.Add(new WindowPointItem { CameraId = camId, StationNo = it.StationNo });
                    }
                }
                ci++;
            }
            // 补齐到 windowCount 个：多出的格子置 null（空窗口，未配置点位）。
            // 点位表全空时整个映射都是空窗口（无点位就不该有映射），运行时反查自然落空=跳过。
            while (list.Count < windowCount) list.Add(null);
            if (list.Count > windowCount) list.RemoveRange(windowCount, list.Count - windowCount);
            if (list.Count == 0) list.Add(null);                 // 极端防空：windowCount=0 时至少留一条空窗口
            return list;
        }

        /// <summary>
        /// 解析"某型号当前的窗口↔点位映射"（V2.13，主窗体/协调器/点位窗体/设置页统一调用）：
        ///   ① WindowPointMaps 里找到与指定型号同名（大小写不敏感）且长度=windowCount 的表
        ///      → 返回该表（用户手动编辑/交换过的映射，条目可为 null=空窗口）；
        ///   ② 型号没配表 / 表长度不对（相机点位表改动后数量变了）→ 回退默认铺排
        ///      （DefaultWindowPointMap），保证运行时窗口与点位一一对应、永不越界。
        /// 【为什么长度必须校验】窗口总数 = ResolveLayout.windowCount（非自适=行列乘积、含空窗口），
        ///   若映射表长度与它不一致（点位表增删点位后旧的映射没跟着变），反查会越界/找不到窗口，
        ///   必须回退默认。空窗口条目（null）合法、不参与反查。
        /// </summary>
        public static List<WindowPointItem> ResolveWindowPointMap(
            IEnumerable<CameraConfig> cameras, string productModel,
            List<ModelWindowPointMap> maps, int windowCount)
        {
            var def = DefaultWindowPointMap(cameras, productModel, windowCount);
            if (maps == null || string.IsNullOrWhiteSpace(productModel)) return def;
            foreach (var m in maps)
            {
                if (m == null || m.Points == null) continue;
                if (string.Equals(m.ModelName, productModel, StringComparison.OrdinalIgnoreCase))
                {
                    // V2.13.10：长度一致【且】所有条目的 CameraId 都指向真实存在的相机
                    // （空窗口 null 条目跳过不校验），才返回用户手动编辑过的映射；否则回退默认铺排。
                    // 【为什么必须校验 CameraId】改号/删相机后，旧映射里的 CameraId 变成孤儿——
                    // 它 >0 又 ≠ 任何相机的真编号，旧的"CameraId<=0 即旧格式"判定抓不到；
                    // 若运行时用了孤儿表，TryResolveActiveWindow 按 (孤儿ID,点位) 永远反查不到
                    // 窗口 → 该相机全部点位被当作"不归本相机"返回假、结果写 3（整台相机罢工）。
                    // 本校验与 ConfigStore.EnsureWindowPointMaps（加载/保存清理）共用同一套规则，
                    // 双保险保证运行时拿到的映射永不包含孤儿 ID。
                    if (m.Points.Count == def.Count && PointMapValidForCameras(cameras, m.Points))
                        return m.Points;   // 长度与 ID 都合法 → 用用户映射
                    return def;            // 数量变了或含孤儿 ID → 回退默认
                }
            }
            return def;
        }

        /// <summary>
        /// 【V3.0.0】解析"某产品型号当前各窗口是否启用"（主窗体/协调器/点位窗体统一入口）。
        ///
        /// 【唯一存储】窗口禁用状态按产品型号存在 <see cref="ModelWindowPointMap.Enabled"/>，
        /// 凡是要读"窗口 i 是否启用"的地方（主界面建窗、协调器跳过判定、点位配置窗体、
        /// 设置页预览）都必须走本方法，禁止各处再自己遍历 WindowPointMaps——两套口径必然漂移，
        /// 现场表现为"界面禁用了但相机照拍"。
        ///
        /// 【对齐规则】
        ///   - 型号表存在且 Enabled 非空：取前 windowCount 个；不足的补 true（新窗口默认启用）；
        ///   - 型号没配表 / Enabled 为 null/空：返回全 true（等价于"全部启用"）；
        ///   - windowCount ≤ 0：返回空列表（调用方按"越界=启用"处理，不会崩）。
        /// 【为什么不要求长度严格相等】窗口数会因【增加窗口】/点位表增删而变；严格相等会让
        /// "刚禁用的窗口"因为长度差一格而全部失效。前缀保留 + 补 true（超长截断）语义最稳。
        /// </summary>
        /// <param name="maps">DisplayConfig.WindowPointMaps（按型号分表）</param>
        /// <param name="productModel">当前产品型号（大小写不敏感）</param>
        /// <param name="windowCount">该型号窗口总数（DisplayConfig.ResolveLayout.windowCount）</param>
        public static List<bool> ResolveWindowEnabled(
            List<ModelWindowPointMap> maps, string productModel, int windowCount)
        {
            var result = new List<bool>();
            int total = Math.Max(0, windowCount);
            if (total == 0) return result;

            List<bool> source = null;
            if (maps != null && !string.IsNullOrWhiteSpace(productModel))
            {
                foreach (var m in maps)
                {
                    if (m == null) continue;
                    if (string.Equals(m.ModelName, productModel, StringComparison.OrdinalIgnoreCase))
                    {
                        source = m.Enabled;
                        break;
                    }
                }
            }

            if (source == null || source.Count == 0)
            {
                for (int i = 0; i < total; i++) result.Add(true);   // 缺省=全部启用
                return result;
            }
            for (int i = 0; i < total; i++)
                result.Add(i < source.Count ? source[i] : true);     // 不足补 true、超长截断
            return result;
        }

        /// <summary>
        /// 校验"窗口↔点位映射表"所有条目的 CameraId 是否都指向真实存在的相机（V2.13.10 引入）。
        /// 【V2.14.18 空窗口支持】null 条目（空窗口，未配置点位）合法、跳过校验——非自适下
        ///   windowCount &gt; 点位数时默认铺排尾部就是空窗口，映射表允许这些 null 存在。
        /// 【为什么需要】映射条目存 CameraId（相机真编号，见 WindowPointItem）；若某台相机的
        ///   CameraId 被改号（设置页"相机ID"列或手改 json）/相机被删除，旧映射里的 CameraId 就
        ///   变成"孤儿 ID"——它 >0 却又 ≠ 任何相机的真编号，而旧的"CameraId<=0 即旧格式"判定
        ///   抓不到它（旧格式是缺失字段=0，改号后的孤儿是"值仍在但已无对应相机"）。
        /// 【判定】收集当前相机列表的"有效 ID 集合"：CameraId>0 用真编号、0 用行序兜底
        ///   （与 DefaultWindowPointMap / ProductionCoordinator.CameraIdFor 同一套兜底规则，保证
        ///   "编辑候选"、"默认铺排"、"运行时反查"用同一把钥匙）；映射里只要有一个**非空**条目的
        ///   CameraId 不在集合中 → 判为无效（return false），调用方应重置该型号为默认铺排。
        /// 【调用方】ConfigStore.EnsureWindowPointMaps（加载/保存时清理孤儿表）与
        ///   ResolveWindowPointMap（运行时解析防御）统一走本方法，两端规则绝不漂移。
        /// </summary>
        /// <param name="cameras">当前相机列表（可含 null 元素，空安全跳过）</param>
        /// <param name="points">要校验的窗口↔点位映射表（null 视为无效；空窗口 null 条目跳过）</param>
        /// <returns>true=所有非空条目均指向存在的相机；false=含孤儿/空列表</returns>
        public static bool PointMapValidForCameras(
            IEnumerable<CameraConfig> cameras, IEnumerable<WindowPointItem> points)
        {
            if (points == null) return false;
            var ids = new HashSet<int>();          // 当前相机列表的有效 ID 集合（全局唯一判定基准）
            int ci = 0;                            // 行序兜底下标（与 DefaultWindowPointMap 一致）
            foreach (var cam in cameras ?? new List<CameraConfig>())
            {
                if (cam != null) ids.Add(cam.CameraId > 0 ? cam.CameraId : ci + 1);
                ci++;                              // null 元素也累加下标，保行序与铺排一致
            }
            foreach (var p in points)
            {
                if (p == null) continue;           // 空窗口（未配置点位）合法，跳过校验
                if (!ids.Contains(p.CameraId)) return false;
            }
            return true;
        }

        /// <summary>
        /// 窗口逻辑宽（px）。说明：现代码由 MainForm 用 TableLayoutPanel 将主区域等分，
        /// 所有窗口尺寸严格一致并铺满，本字段不参与布局计算，仅作为人工参考。
        /// </summary>
        public int WindowWidth { get; set; } = 220;

        /// <summary>窗口逻辑高（px，同上，仅供人工参考）</summary>
        public int WindowHeight { get; set; } = 160;

        /// <summary>窗口间距（px）</summary>
        public int WindowSpacing { get; set; } = 8;

        /// <summary>
        /// 窗口→存图点位映射（【V2.12.1 已退役】，仅保留作历史字段兼容旧配置，运行时不再读取）。
        ///
        /// V2.12.1 统一模型：点位由【相机点位表】唯一决定（各相机 "点位→程序号" 表里的 StationNo，
        /// 上下相机点位号各自从 1 起、会重复），窗口只是把相机点位条目"前上相机后下相机"顺序铺排的
        /// 格子（窗口编号 = 相机起始窗口 + 表内位置）。因此：
        ///   - 运行时"PLC 点位 → 窗口"解析不再查本表（见 ProductionCoordinator.TryResolveActiveWindow）；
        ///   - WindowPointForm 的格子标注、存图文件名 {点位} 均改用相机点位号 + {相机} 目录隔离，
        ///     不再使用本表的"全局唯一点位"；
        ///   - 本表仅由 ConfigStore.EnsureStationMap 按窗口总数对齐留着（点位=窗口编号），避免旧 json
        ///     带着自定义映射导致加载解析混乱，但不参与任何存图/显示/切程序逻辑。
        /// </summary>
        public List<int> WindowStationMap { get; set; } = new List<int>();

        /// <summary>
        /// 【V2.13】窗口↔点位独立映射（按产品型号分表，JSON `windowPointMaps`）。
        /// 【背景】V2.12.1 统一模型：窗口总数 = 各相机按型号点位表条目和，存图点位=相机点位号
        ///   （上下相机各自从 1 起、会重复，靠 {相机} 目录层隔离）。在此基础上现场仍需要手动
        ///   【调整窗口与点位的对应】——例如"窗口 3 想显示上相机点位 5"、"两个窗口内容互换"、
        ///   "一键恢复出厂铺排"，故引入本独立映射，让窗口↔(相机,点位) 的对应可编辑。
        /// 【结构】每台产品型号一张表（ModelWindowPointMap）：Points 长度 = 该型号窗口总数
        ///   （各相机点位表条目和），Points[i] = 窗口 i+1 对应的（相机列表下标, 相机点位号）。
        /// 【默认值】默认铺排 = "前上相机后下相机、各相机点位表顺序"（见 DefaultWindowPointMap），
        ///   即不编辑时与 V2.12.1 行为完全一致；只有手动编辑/交换后才偏离默认。
        /// 【约束】同一"（相机, 点位）"只能分配给一个窗口（运行时 PLC 请求点位需反查唯一窗口，
        ///   见 ProductionCoordinator.TryResolveActiveWindow），编辑点位时界面做唯一性校验。
        /// 【对齐】ConfigStore.EnsureWindowPointMaps 在加载/保存时：缺型号表补默认铺排、
        ///   长度不对按默认铺排对齐（点位由相机点位表决定，长度必须跟随窗口总数）。
        /// 【运行时】协调器/主窗体/点位窗体统一走 ResolveWindowPointMap 解析（缺表回退默认），
        ///   与 ResolveLayout/WindowCountFor 是同一套"四层共用"的配套。
        /// </summary>
        public List<ModelWindowPointMap> WindowPointMaps { get; set; } = new List<ModelWindowPointMap>();

        /// <summary>标题栏是否显示各字段（复用项目时可整体隐藏）</summary>
        public bool ShowProductModel { get; set; } = true;

        /// <summary>
        /// 标题栏是否显示"系统设置"按钮（V1.8.4）。
        /// 默认 true；生产现场为防止误点改配置，可在 appconfig.json 的 display 节点改 false
        /// 隐藏该按钮（隐藏后配置只读、只能由管理员改 json 恢复）。布局自动紧凑：隐藏的按钮
        /// 不占标题栏位置（RelayoutTitleBar 按 Visible 跳过）。
        /// </summary>
        public bool ShowSettingsButton { get; set; } = true;

        /// <summary>标题栏是否显示扫码序列号</summary>
        public bool ShowSerialNumber { get; set; } = true;

        /// <summary>标题栏是否显示来料总数</summary>
        public bool ShowTotalCount { get; set; } = true;

        /// <summary>标题栏是否显示 OK 数</summary>
        public bool ShowOkCount { get; set; } = true;

        /// <summary>标题栏是否显示 NG 数</summary>
        public bool ShowNgCount { get; set; } = true;

        /// <summary>标题栏左侧固定文案（产品型号说明），如"产品型号"</summary>
        public string ProductModelPrefix { get; set; } = "产品型号";

        /// <summary>OK 徽标颜色名（与 Windows 颜色名一致，如 Green）</summary>
        public string OkColorName { get; set; } = "Green";

        /// <summary>NG 徽标颜色名（如 Red）</summary>
        public string NgColorName { get; set; } = "Red";

        /// <summary>
        /// 标题栏 OK/NG 计数是否用"实心彩色色块 + 白字"高亮显示。
        /// 现场反馈"只显示带颜色数字不够醒目"，默认开：OK 用 OkColor 绿底白字、NG 用 NgColor 红底白字；
        /// false 回退为普通彩色文字（旧版样式）。
        /// </summary>
        public bool TitleOkNgHighlight { get; set; } = true;

        /// <summary>
        /// 主界面各显示窗口【右下角 OK/NG 徽标】是否显示（V2.10.3；V2.14.24 默认开启）。
        /// 徽标为自绘矩形框 + 框内文字（OK 绿、NG 红，颜色随 OkColorName/NgColorName），
        /// 叠加在每格相机画面上方。V1.9.5 曾因"现场嫌占画面"整块移除，
        /// 现把显隐改为可配置：默认 true（现场要醒目的 OK/NG 指示），
        /// 不想要时在系统设置里勾掉"窗口徽标"即可。
        /// 【V2.14.24 无结果不显示】徽标是否显示由【窗口是否已拿到相机 OK/NG 结果】决定——
        /// 新的一轮清窗后 / 空窗口未接图时默认隐藏，只有该窗口点位拿到相机判定结果（SetOkNgStatus）
        /// 才显示对应徽标（见 CameraDisplayControl.UpdateBadgeVisibility）。
        /// </summary>
        public bool WindowOkNgVisible { get; set; } = true;

        /// <summary>
        /// 主界面各显示窗口【左上角窗口编号】是否显示（V2.10.4）。
        /// 默认 true（现状：每格左上角悬浮半透明白底 + 深蓝灰字的编号，辅助现场定位第几路）。
        /// 现场嫌编号碍眼时可在系统设置"窗口点位"行勾掉"显示窗口编号"，保存后即时生效。
        /// </summary>
        public bool WindowIndexVisible { get; set; } = true;

        /// <summary>
        /// 主界面各显示窗口【悬停气泡提示】是否显示（V2.10.8）。
        /// 默认 true：鼠标放到任一显示窗口内停留片刻，气泡提示"双击放大（全屏查看）；再双击还原"，
        /// 方便新手操作员发现双击功能。现场觉得气泡挡画面时可在系统设置里勾掉
        /// "窗口点位"行的"悬停提示"，保存后即时生效。
        /// </summary>
        public bool WindowToolTipVisible { get; set; } = true;

        /// <summary>按配置反解出 OK/NG 实际画刷色，配置非法时回退默认</summary>
        public Color OkColor => ColorFromName(OkColorName, Color.Green);
        public Color NgColor => ColorFromName(NgColorName, Color.Red);

        private static Color ColorFromName(string name, Color fallback)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name)) return fallback;
                var c = Color.FromName(name.Trim());
                // 【V2.16.3 修复"配错颜色名徽标隐身"】Color.FromName 对未知名的返回不是 Empty：
                // .NET Framework 下 FromName("xxx") 返回"有名但 ARGB=0"的透明黑（IsEmpty=false，
                // IsNamedColor=true），旧判据 IsEmpty/IsNamedColor 都拦不住，徽标拿透明色自绘看似消失。
                // 改判 IsKnownColor/IsSystemColor：只有系统/已知颜色表里真有的才采用（如 Green/Red），
                // 其余一律回退 fallback（绿/红），配错即回默认、绝不隐身。
                return (c.IsKnownColor || c.IsSystemColor) ? c : fallback;
            }
            catch { return fallback; }
        }
    }

    /// <summary>
    /// 图像保存配置：存图目录按【逐级目录列表】归档，文件名按【模板】生成。
    /// 默认结构（V2.12.1 起按相机分目录，上下相机同号点位互不干扰）：
    ///   根目录 / 年月日(2026.08.20) / SN号 / OK|NG / 相机 / 点位号文件
    /// 可视化配置入口在设置窗体的"配置目录结构…"，把每级目录名或生成规则编辑成列表。
    /// 注：年月日是【一个】目录名（V2.15.12 起点分隔 "2026.08.20"），不是年/月/日三级目录。
    /// </summary>
    public class ImageConfig
    {
        /// <summary>图像保存根目录（不在则自动创建）</summary>
        public string SaveRootDir { get; set; } = @"E:\Images";

        /// <summary>
        /// 目录层级列表（可视化配置的主数据）：每个元素是一级目录名或生成规则，
        /// 按顺序逐级建目录。支持占位符（见下方占位符说明），固定文字原样保留。
        /// 默认（V2.12.3 按现场最终确认的顺序定稿，{相机} 在 {OKNG} 前）：
        ///   ["{年月日}","{SN}","{相机}","{OKNG}"] → 根/2026.08.20/SN-0001/上相机/OK/1.jpeg
        /// 说明：
        ///   {年月日} 是一个整体目录名，V2.15.12 起展开成点分隔 "2026.08.20"（不是年/月/日三级）；
        ///   {相机}   V2.12.1 新增：展开成相机名（如"上相机"/"下相机"）。**存图点位用的是相机
        ///     点位号，上下相机同号会重复，必须靠 {相机} 这一层目录把两家隔开**，否则文件互相覆盖。
        ///     建议保留；若现场确不需要按相机分目录（只有一台相机），可在"配置目录结构…"里删掉这层。
        ///   {OKNG}   按本次判定展开成 OK 或 NG 两个并列目录之一，满足现场分开放习惯；
        ///   点位号进文件名（见 FileNameTemplate），不作为目录层级。
        /// </summary>
        public List<string> SubDirs { get; set; } = new List<string> { "{年月日}", "{SN}", "{相机}", "{OKNG}" };

        /// <summary>
        /// 文件名模板（不含扩展名，jpeg/iv4p 双格式统一按此命名）。支持的占位符（其余文字原样保留）：
        ///   {点位}   相机点位号（本相机点位表 StationNo；上下相机各自从 1 起，靠目录里的 {相机} 层区分）
        ///   {相机}   相机名（如"上相机"/"下相机"，也可放文件名里，默认放目录层）
        ///   {时间}   精确到毫秒的时间戳 yyyyMMdd_HHmmss_fff（多张同点位防重名用）
        ///   {SN}     序列号（若文件名也要带 SN 可加）
        ///   例：默认 "{点位}" → 1.png
        /// ⚠️ V2.14.11：**双格式归档（SaveImageFilePair）已不再使用本模板**——现场定稿
        ///   归档文件名 = 相机源文件名 + "_" + 时间戳（如 0084_20260814_102030_123.jpeg），
        ///   本字段仅旧版 TCP/BR 取图（SaveImage/SaveImageBytes）仍按模板命名，属历史兼容。
        /// </summary>
        public string FileNameTemplate { get; set; } = "{点位}";

        /// <summary>
        /// 存图文件名是否追加时间戳后缀（V1.12.18）。
        /// true(默认)：双格式归档（SaveImageFilePair）最终文件名 =
        ///   相机源文件名 + "_" + 时间戳(yyyyMMdd_HHmmss_fff)（V2.14.11 起源文件名不再套模板）；
        ///   旧版 SaveImage 则是 模板渲染结果 + "_" + 时间戳。
        ///   防止"同点位重复拍照/重复触发"时覆盖旧图——现场同点位可能被多次触发，
        ///   每张图都要保留（旧版仅靠 _2/_3 递增兜底，命名不清）。
        /// false：保持原名（模板带 {时间} 时基本不重名，此开关仅作保险）。
        /// </summary>
        public bool FileTimestampSuffix { get; set; } = true;

        /// <summary>保留天数，0 表示不自动清理</summary>
        public int KeepDays { get; set; } = 30;

        /// <summary>相机 FTP 上传目录兜底（各相机未单独配 FtpUploadDir 时用它；多台务必分开配）</summary>
        public string FtpRootDir { get; set; } = @"D:\IrisVision\Images\ftp";
    }

    /// <summary>
    /// 扫码枪配置（V1.8.0 起支持两种通讯方式，见 Mode；未启用则序列号走手动输入/模拟）。
    /// </summary>
    public class ScanConfig
    {
        /// <summary>
        /// 是否启用扫码枪。
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>
        /// 通讯方式（大小写不敏感）：
        ///   "Tcp"   ：基恩士 SR 系列扫码枪以太网 TCP/IP 无协议通讯（默认，现场实测）——上位机作
        ///              TCP 客户端连扫码枪，扫码枪读到条码后主动推送文本行，本程序按行切分；
        ///   "Serial"：串口 RS-232 扫码枪（扫完发一行条码+CR/LF，需在设置页显式选串口表配置）。
        /// 【V2.13.8 默认值由 "Serial" 改为 "Tcp"】现场扫码枪就是 TCP/IP 协议；旧配置/新建的
        ///   ScanConfig 缺 mode 字段时，反序列化用本默认值决定走哪个实现——改前缺字段会误走串口
        ///   （连 COM3，表现为"网络可达却连不上"），改后缺字段走 TCP 收码，贴合现场。
        /// </summary>
        public string Mode { get; set; } = "Tcp";

        /// <summary>串口名，如 COM3（仅 Mode=Serial 使用）</summary>
        public string PortName { get; set; } = "COM3";

        /// <summary>波特率，扫码枪常见 115200 / 9600（仅 Mode=Serial 使用）</summary>
        public int BaudRate { get; set; } = 115200;

        /// <summary>停止位字符串，遵循项目约定："1"/"15"/"2"（仅 Mode=Serial 使用）</summary>
        public string StopBits { get; set; } = "1";

        /// <summary>校验位，标准枚举名 None/Odd/Even/Mark/Space（仅 Mode=Serial 使用）</summary>
        public string Parity { get; set; } = "None";

        /// <summary>扫码枪 IP（仅 Mode=Tcp 使用）。基恩士 SR 系列无协议通讯的默认监听端口请查
        /// 《SR 系列通信指南》，常见 9005 左右，现场按扫码枪设置改。</summary>
        public string IpAddress { get; set; } = "19.87.6.100";

        /// <summary>扫码枪 TCP 端口（仅 Mode=Tcp 使用，基恩士 SR 无协议默认端口，现场确认）</summary>
        public int Port { get; set; } = 9004;

        /// <summary>
        /// TCP 模式连接成功后的"触发/启动读码"指令（V1.12.0 现场实测，仅 Mode=Tcp 使用）。
        /// 基恩士 SR 系列无协议通讯：上位机连接后要先发打开激光/开始读取的指令，扫码枪才会
        /// 开始读码并推送条码；本现场实测指令为 "LON"（Laser ON），帧尾补 CRLF。
        /// 发送时自动在该指令后补 "\r\n" 帧结束符（读码端大小写不敏感，见 ScannerTcpService.SendTriggerCommand）。
        /// 留空则不发送（对应扫码枪设为"上电自动连续读码"模式的场景）。
        /// </summary>
        public string TriggerCommand { get; set; } = "LON";

        /// <summary>
        /// 扫码枪"读码失败/状态错误"文本过滤名单（V2.14.30，逗号分隔，大小写不敏感）：
        /// 基恩士 SR 无协议模式在读取超时/读取失败时，会按扫码枪自身配置把错误字符串
        /// （现场常见 "ERROR"、"ER,READ,00"、"NG" 等）当成一条普通"条码"推给上位机。
        /// 若不拦，上位机就会把这个 ERROR 当真 SN：标题栏显示 ERROR、LatestSerialNumber=ERROR、
        /// 还上报扫码 OK(1) 进入后续相机拍照、存图目录出现 `{SN}=ERROR` 的脏目录——一个坏码
        /// 污染整个检测件。
        ///
        /// 【命中规则】每条扫码文本收码后 trim，命中任一名单项即丢弃（不触发 SerialNumberScanned、
        /// 不进协调器 LatestSerialNumber），并触发 IScanner.ScanFailed 事件让协调器**立即把扫码结果
        /// 写 2 通知 PLC**（V2.14.30/33：PLC 拿到 2 会死等人工补录、上位机补录后覆盖成 1，
        /// 不必等 ScanWaitMs 超时，PLC 那一拍不用干等）：
        ///   - 默认模式：忽略大小写**精确相等**（如名单项 "ERROR"，只匹配文本 "ERROR"，不会误伤
        ///     以 ERROR 开头的真实条码如 "ERROR123"）；
        ///   - 以 "*" 结尾的项 = **前缀匹配**（如 "ER,*" 可命中 "ER,READ,00"），用于扫码枪输出
        ///     带编号/可变后缀的状态文本这种难以穷举的情况。
        /// 【V3.0.11 默认名单把 ERROR 改为前缀项 ERROR*】现场读码器读码失败时除精确 "ERROR" 外
        /// 还会推出 "ERROR::0%:0" 这类带后缀的状态文本（2026-12-21 日志 13 次）；旧的精确项
        /// 匹配不到它，等码期会被当成本件真 SN 上报（写 40004=1、进 S7/MES、报表与存图目录）。
        /// 真实条码是 01726S… 这种编号，不会以 ERROR 开头，前缀匹配不会误伤；已有配置的旧默认
        /// 值由 ConfigStore.MigrateScanIgnoreTexts 自动迁移（用户自定义名单不动）。
        /// 留空 = 不过滤（保持旧行为）。手动输入（人工补录）不走扫码枪，但仍受
        /// IsPlausibleSerialText / 设置页忽略名单校验约束（见 MainForm.PromptManualSerial）。
        /// </summary>
        public string IgnoreScanTexts { get; set; } = "ERROR*,ERR,NG,NOREAD";

        /// <summary>
        /// 判断一条扫码文本是否命中"错误文本过滤名单"（V2.14.30）。
        /// 命中 = 这是扫码枪读码失败/状态输出、不是真实条码：收码层应丢弃该条并触发
        /// <see cref="ScanFailed"/>。空白文本同样视为无效（前面的行切分只抛非空行，双保险）。
        /// 【V2.15.18 修复】前缀通配项自身可含逗号（如 "ER,*"）——名单按英文逗号拆分时会把
        /// "ER,*" 拆成 "ER"+"*"，孤立的 "*" 项（空前缀）本就无意义、其唯一来源就是这种被拆开的
        /// 通配项，故拆分后把孤立 "*" 并回前一项还原成完整通配项（此前该写法静默失效，
        /// 现场照注释示例配置根本不生效）。等价简写：不带逗号的 "ER*" 也按前缀匹配。
        /// </summary>
        public bool IsIgnoredScanText(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return true;   // 空白不可能是有效条码
            string c = code.Trim();
            var rawTags = (IgnoreScanTexts ?? "").Split(new[] { ',', '，', ';', '；', '、' }, StringSplitOptions.RemoveEmptyEntries);
            // 拆分后修复被逗号拆散的前缀通配项：孤立 "*"（Trim 后恰为 "*"）并回前项 → "X"+"*"="X,*"；
            // 其余空/无效项跳过。旧配置（不含 ",*" 写法）不受任何影响。
            var tags = new List<string>();
            foreach (var raw in rawTags)
            {
                string t = raw.Trim();
                if (t == "*")
                {
                    if (tags.Count > 0 && !tags[tags.Count - 1].EndsWith("*"))
                        tags[tags.Count - 1] += "*";   // 并回前项，还原 "X,*"
                    // 没有前项可并的孤立 "*" 无意义，丢弃
                }
                else if (t.Length > 0)
                {
                    tags.Add(t);
                }
            }
            foreach (var tag in tags)
            {
                if (tag.EndsWith("*"))
                {
                    // 前缀匹配项（如 "ER,*"/"ER*" 命中 "ER,READ,00"）：取 * 前的部分做开头匹配。
                    string prefix = tag.Substring(0, tag.Length - 1).Trim();
                    if (prefix.Length > 0 && c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                else if (string.Equals(c, tag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;   // 精确匹配（忽略大小写），不误伤同前缀的真实条码
                }
            }
            return false;
        }

        /// <summary>
        /// 序列号文本的基本合法性校验（V3.0.11）。
        /// 【为什么需要】读码器/串口可能推出乱码、超长文本或含空格的文本；这些文本即使不在
        /// IgnoreScanTexts 名单里，也不可能是真实产品序列号。若不拦，会进 LatestSerialNumber、
        /// S7 条码区和存图目录名（{SN}）。本函数是纯函数，收码层、协调器、人工补录三处共用同一口径：
        ///   - null/空白 → 非法；
        ///   - Trim 后长度 1~64 → 超长视为乱码；
        ///   - 每个字符必须是可见 ASCII（0x21~0x7E，不含空格）→ 与 S7 String ASCII 约定一致，
        ///     同时拒绝控制字符/中文乱码。真实条码（如 01726S2612141090X、含 "-" 的条码）都满足。
        /// 注意：本函数**不**对照 IgnoreScanTexts 名单（如 ERROR::0%:0 是合法可见 ASCII，需由
        /// ScanConfig.IsIgnoredScanText 拦截）；两处配合使用，顺序是先名单再本函数。
        /// 首尾空白允许（人工输入窗口会 Trim），中间空白不允许。
        /// </summary>
        public static bool IsPlausibleSerialText(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return false;
            string c = code.Trim();
            if (c.Length < 1 || c.Length > 64) return false;
            for (int i = 0; i < c.Length; i++)
            {
                char ch = c[i];
                if (ch < 0x21 || ch > 0x7E) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 管理员登录安全配置（V1.9.0）。
    ///
    /// 【作用】控制系统设置的使用权限：只有登录管理员账号才能打开"系统设置"窗体
    /// （主界面 MainForm.OpenSettings 每次点击都弹 LoginForm 校验，校验通过才放行）。
    ///
    /// 【安全存储】密码不存明文，只存 SHA-256 哈希（Utils.SecurityUtil.HashPassword）。
    ///   登录时把用户输入做同样哈希再比对，配置里即使被看到也无法反推出明文密码。
    ///
    /// 【默认账号】出厂默认 admin / admin123，管理员首次登录后在登录对话框的
    ///   "修改密码"面板改掉（验证原密码 → 新密码两次一致且 ≥6 位 → 保存即时生效）。
    ///
    /// 【为什么每次点都要求登录】现场"系统设置"是高风险入口（改 IP/寄存器/存图/点位），
    ///   若登录一次长期有效，操作员容易忘记退出、旁人不费劲就能改配置；
    ///   每次点都校验，权限控制最严格、无记忆状态可钻空子。
    /// </summary>
    public class SecurityConfig
    {
        /// <summary>
        /// 是否启用管理员登录校验。true=点"系统设置"需先登录；false=直接打开（等同于旧版行为，
        /// 现场不需要防护时可关）。默认 true（需求即"只有登录管理员才能用系统设置"）。
        /// </summary>
        public bool AdminEnabled { get; set; } = true;

        /// <summary>管理员用户名（默认 "admin"，登录时大小写不敏感比对）</summary>
        public string AdminUser { get; set; } = "admin";

        /// <summary>
        /// 管理员密码的 SHA-256 哈希（hex 小写）。默认值是 "admin123" 的哈希，
        /// 即出厂默认密码 admin123（见 SecurityUtil.HashPassword 注释）。
        /// 配置里绝不存明文；改密码在登录对话框的"修改密码"面板操作，此处只落哈希。
        /// </summary>
        public string AdminPasswordHash { get; set; }
            = "240be518fabd2724ddb6f04eeb1da5967448d7e831c08c8fa822809f74c720a9";

        // ─────────────────── 开发者账号（V1.12.0，功能测试登录）───────────────────
        //
        // 【为什么加这个账号】PLC 业务逻辑未写完时，需要单独验证"相机↔上位机""PLC↔上位机"
        //   的通讯链路。若用管理员账号登录会进系统设置（改配置风险高），也不符合角色职责。
        //   开发者账号登录后进的是【开发者模式窗体 DeveloperModeForm（原名 DevTestForm）】——
        //   只做通讯触发/读写验证（V2.15.10 起另有"账号管理"区可重置账号密码），
        //   复用主窗体已建好的连接（不重复建连），不碰业务配置。
        //
        // 【安全说明】与管理员密码同一套规则：只存 SHA-256 哈希、不存明文。
        //   开发者密码暂不支持在界面上修改（改密码面板仅服务管理员），
        //   如需变更请用 SecurityUtil.HashPassword 算好哈希后改本字段/配置文件。
        //   开发者登录默认不参与"记住密码"（回填逻辑只认管理员账号）。

        /// <summary>是否启用开发者账号登录（false 则开发者账号无法通过登录校验）</summary>
        public bool DevEnabled { get; set; } = true;

        /// <summary>开发者用户名（默认 "dev"，登录时大小写不敏感比对）</summary>
        public string DevUser { get; set; } = "dev";

        /// <summary>
        /// 开发者密码的 SHA-256 哈希（hex 小写）。默认值是 "dev123" 的哈希，
        /// 即出厂默认开发者密码 dev123。改密码请参考类注释说明，此处只落哈希。
        /// </summary>
        public string DevPasswordHash { get; set; }
            = "87274af01876341455b32d805946f272871bb42effa6604dccf28bb027afa82b";

        // ─────────────────── 登录会话（V2.18.16 正式用户系统）───────────────────
        //
        // 【为什么加这个】V2.18.16 起登录改为"登录一次、会话保持"（见 MainForm.OpenSettings），
        //   需要定义"多久算过期"。0=本次运行内不过期（适合单人值守的测试机）；
        //   默认 30 分钟——现场多人轮班，换人后旧会话自然失效，不用每次都手动退出。
        //
        // 【注意】会话只存内存（重启软件必须重新登录），本配置只控制"空闲多久失效"，
        //   不是"记住登录"。密码记住仍走 DPAPI（LoginStore，按账号分文件）。

        /// <summary>
        /// 登录会话空闲超时（分钟）。默认 30；≤0 = 本次运行内不过期。
        /// 超时后点【设置】→【系统配置】会重新弹登录框；**会话仍有效时**检测流程照跑。
        /// 【V3.0.25 区分】会话超时 ≠ 未激活：会话超时只影响配置入口的登录校验；
        /// 而"未激活"会**停止与现场设备的通讯**（相机 / 汇川 PLC / S7-300 / 扫码枪），
        /// 那是软件授权问题，与本项无关、也靠本项配置解决不了。
        /// 【V3.1.0 用词】这里原写"已授权时"，容易与"软件授权（License）"混淆
        /// （本工程的"授权"专指 License）。会话这一层统一叫"登录会话"。
        /// </summary>
        public int SessionTimeoutMinutes { get; set; } = 30;
    }

    /// <summary>
    /// S7 中转的"结果发送粒度"取值（V2.18.1，配置 `s7Relay.resultMode`）。
    ///
    /// 【为什么需要这个开关】一台相机有多个拍照点位（U171-A 上相机 17 个 + 下相机 4 个），
    /// 协调器是"PLC 请求一个点位 → 拍一次 → 出一个 OK/NG"逐点位跑的。而 MES 点表里
    /// Result 只有一个 REAL（D4224），没有"第 N 个点位"的维度。于是"一个工件该往 MES 发几条"
    /// 就有两种合理口径，现场按 MES 的统计要求二选一：
    ///
    ///   - Aggregate（汇总，**默认**）：整件所有点位拍完后只发 **一条**，
    ///     任一点位 NG 则整件 NG（NG 优先）。MES 拿到的是"一件产品一条记录"，良率统计准确。
    ///   - PerStation（分点位）：每个点位判定完立即发一条（点位 1 → 一条、点位 2 → 一条…）。
    ///     适合 MES 只关心"每个检测点各自的结论"、且能接受同 SN 多条记录的场合。
    ///
    /// 【PerStation 的固有限制（选它之前先想清楚）】MES 只有一个 Result 地址、没有点位维度，
    /// 所以 MES 只能看到"最后写进去的那个点位的结果"——中间点位的 NG 会被后续 OK 覆盖掉。
    /// 若 MES 需要"逐点位结果"，必须由 MES 方扩展点表（每点位一个 Result 地址）才能实现，
    /// 光靠上位机改不了。
    /// </summary>
    public static class S7ResultModes
    {
        /// <summary>整件汇总：所有点位拍完后只发一条最终判定（NG 优先）。V2.18.1 起默认。</summary>
        public const string Aggregate = "Aggregate";

        /// <summary>分点位：每个点位判定后立即发一条（同 SN 可能有多条，后写覆盖前写）。</summary>
        public const string PerStation = "PerStation";

        /// <summary>
        /// 把任意输入归一成规范值：空/null/非法值一律回落 Aggregate（默认整件汇总）。
        /// 大小写不敏感（json 手写 "aggregate" 也能识别），脏值不会让流程崩溃。
        /// </summary>
        public static string Normalize(string mode)
        {
            if (string.Equals(mode, PerStation, StringComparison.OrdinalIgnoreCase)) return PerStation;
            return Aggregate;   // 空/非法值归一到 Aggregate（默认）
        }

        /// <summary>该模式是否为"整件汇总"（只有 Aggregate 才等所有点位拍完再发）。</summary>
        public static bool IsAggregate(string mode) => string.Equals(Normalize(mode), Aggregate, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// S7-300 / MES 中转配置（V2.18.0，JSON 段 `s7Relay`）。
    ///
    /// 【为什么需要】现场主控 PLC 是汇川，客户 MES 只提供西门子（SIDirect / S7）和三菱驱动，
    /// 没有汇川驱动。故加一台 S7-300 做协议中转：上位机按固定偏移把数据写进 S7-300 的 DB1，
    /// MES 只读 DB1（MES 点表不改，仅连接 Slot 由 1 改 2）。S7-300 不参与生产控制，只做数据缓冲区，
    /// 上位机写入不会影响汇川设备和产线运行。
    /// 完整施工依据与联调步骤见 docs/S7-300_MES中转_上位机二次开发指南.md。
    ///
    /// 【数据口径（V2.18.9 定稿，取代 V2.18.8 的 BYTE[18]）】
    ///   - Barcode：本件扫码 SN（扫码枪读码 / 人工补录），按 MES 点表的 **`String[18]`**
    ///     写入——**标准 S7 String，带 2 字节头**（byte0=maxLen=18、byte1=actLen=实际字符数），
    ///     后接 18 字节 ASCII，总占 **20 字节**（DBB4204~4223），不足补 `0x00`、
    ///     超长硬截断并记 WARN；起点仍为 `D4204`；
    ///   - Result：本件判定码，按 MES 点表的 **`REAL`（大端 4 字节浮点）** 写入，
    ///     **OK=1.0 → `3F 80 00 00`、NG=2.0 → `40 00 00 00`、未出=0.0 → `00 00 00 00`**
    ///     （语义与汇川结果寄存器 40004/40005/40006 的 1=OK、2=NG 一致，只是 S7 侧用浮点表示）；
    ///   - PLC_heartbeat：上位机每秒翻转一次（0↔1），表示与汇川通讯正常；
    ///   - Read_ready：新数据（SN/判定）就绪时置 1，MES 读完后由 MES 写 COMPLETE=1，
    ///     上位机见到 COMPLETE 再清 Read_ready（三拍握手，见 Services/S7RelayService）。
    ///
    /// 【地址语义已现场实测（V2.18.7，2026-12-01）】MES 的 `D4200` **就是 `DB1.DBB4200`（字节偏移）**，
    /// 不是"字索引 ×2 = 8400"——实测证据：向 DBB4200 写 `02 00`，MES 侧 `MES_heartbit` 立刻变 1；
    /// 写 `04 00` → `READY`=1；写 `08 00` → `COMPLETE`=1。若按 8400 写则 MES 完全无反应。
    ///
    /// 【四个布尔信号共享同一个字节（V2.18.7 关键变更）】MES 点表是 `D4200.0~D4200.3`：
    ///   D4200.0=PLC_heartbeat、D4200.1=MES_heartbeat、D4200.2=Read_ready、D4200.3=Read_compl。
    /// 也就是说它们不是"各占 2 字节"，而是**同一个字节的 4 个位**。旧实现（V2.18.6 及以前）
    /// 按"每个布尔独立偏移 + 写 {0x01,0x00} 两字节"写，会把同一字节里的其它 3 位一并清零——
    /// 心跳每秒翻转就会把 MES 的 MES_heartbeat/COMPLETE 抹掉。故改为【共享字节偏移 + 各自位号】，
    /// 写入走 S7 位地址（DB1.DBX4200.n），只改自己那一位。
    ///
    /// 【Barcord / Result 地址已定稿（V2.18.9，客户 MES 点表按字分配）】
    /// 客户 MES 与其他上位机的实测截图显示 `BARCODE` 类型为 `String`、值完整（首字符未丢），
    /// 且 4204 → 4224 正好差 20 字节 = 10 个字——正是 `String[18]`（2 字节头 + 18 字符）的精确尺寸：
    ///   - Barcord：`String[18]` 仍在 `D4204`（`DBB4204~4223`，含 maxLen/actLen 头）；
    ///   - Result ：`REAL` 在 `D4224`（`DBB4224~4227`）；
    ///   - 两段零重叠（4204+20=4224，正好接上），`DBB4228` 起留空。
    /// 上位机必须按点表类型写（S7 String / REAL），否则 MES 读出来丢前 2 位、乱码或大数——
    /// 见 <see cref="BarcodeOffset"/> / <see cref="ResultOffset"/> / <see cref="BarcodeMaxChars"/> 的注释。
    /// </summary>
    public class S7RelayConfig
    {
        /// <summary>是否启用 S7-300 中转（V2.18.0，默认 true）。
        /// 关闭时完全不建连、不写任何字节（现场没有 S7-300 的机器可关掉，避免日志刷"连不上"）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>S7-300 的 IP（文档 3.1，默认 19.87.6.50）。
        /// 上位机与 S7-300 同网段时直连该地址；若上位机只能走路由器，填路由器 WAN 口
        /// （192.168.115.218），Rack/Slot 不变。</summary>
        public string IpAddress { get; set; } = "19.87.6.50";

        /// <summary>CPU 类型（文档 3.2，S7-300 固定 CpuType.S7300）。
        /// 存储为字符串，由 S7RelayService 映射成 S7.Net.CpuType 枚举（非法值回落 S7300）。</summary>
        public string CpuType { get; set; } = "S7300";

        /// <summary>机架号（文档 3.2，S7-300 固定 0）</summary>
        public short Rack { get; set; }

        /// <summary>槽号（文档 3.2，S7-300 CPU 固定在 2 号槽——填 1 会报 Configuration Error）</summary>
        public short Slot { get; set; } = 2;

        /// <summary>数据块号（文档 4.1，现场固定 DB1）</summary>
        public int DataBlock { get; set; } = 1;

        /// <summary>连接/读写超时毫秒（文档 6.1 要求 3 秒）</summary>
        public int TimeoutMs { get; set; } = 3000;

        /// <summary>写入周期毫秒（文档 6.2 建议 200~500ms，默认 200）。
        /// 采集与写入解耦：业务侧只更新缓存里的最新值，本服务按该周期批量写 S7，写失败不影响业务。</summary>
        public int WriteIntervalMs { get; set; } = 200;

        /// <summary>PLC_heartbeat 翻转周期毫秒（文档 5.3 建议每 1 秒翻转一次，默认 1000）</summary>
        public int HeartbeatIntervalMs { get; set; } = 1000;

        // ─── DB1 地址（V2.18.7：4 个布尔共享一个字节 + 各自位号；Barcord/Result 独立偏移）───
        // 【为什么改成"共享字节 + 位号"】MES 点表是 D4200.0~D4200.3，四个布尔在同一个字节的
        // 4 个位上。旧模型"每个布尔各占 2 字节、写 {0x01,0x00}"会把同字节其它位一起清零
        // （心跳每秒翻转 → 把 MES_heartbeat/COMPLETE 抹掉），必须按位写。

        /// <summary>4 个布尔信号共享的字节偏移（V2.18.7，默认 4200 = DBB4200）。
        /// 【实测依据】MES 的 D4200 就是 DB1.DBB4200（字节偏移），不是字索引 8400：
        /// 写 DBB4200=0x02 → MES_heartbit=1；0x04 → READY=1；0x08 → COMPLETE=1。</summary>
        public int BoolByteOffset { get; set; } = 4200;

        /// <summary>PLC_heartbeat 在 <see cref="BoolByteOffset"/> 字节中的位号（默认 0 = D4200.0）。
        /// 上位机按 HeartbeatIntervalMs 翻转这一位（S7 位写只改本位，不动 MES 的位）。</summary>
        public int PlcHeartbeatBit { get; set; } = 0;

        /// <summary>MES_heartbeat 位号（默认 1 = D4200.1）。
        /// 【只读不写】该位由 MES 翻转，上位机只读（指南 7.3 注意 1：不要覆盖 MES 的点）。</summary>
        public int MesHeartbeatBit { get; set; } = 1;

        /// <summary>Read_ready 位号（默认 2 = D4200.2）。
        /// 新数据就绪时置 1；MES 读完后把 COMPLETE 位置 1，上位机见到再清本位。</summary>
        public int ReadReadyBit { get; set; } = 2;

        /// <summary>Read_compl(COMPLETE) 位号（默认 3 = D4200.3）。
        /// 【只读不写】该位由 MES 写入，上位机读它判断"MES 已取走本件数据"，读到 1 即清 Read_ready。</summary>
        public int ReadCompleteBit { get; set; } = 3;

        /// <summary>Barcord 起始字节偏移（V2.18.9 定稿默认 4204 = MES 点表 D4204）。
        /// 按 MES 点表的 **`String[18]`（标准 S7 String）** 写入：
        /// **带 2 字节头**（maxLen=18、actLen=实际字符数），后接 18 字节 ASCII，
        /// 总占 **20 字节**（DBB4204~4223），不足补 0x00；Result 从 4224 起正好接上。</summary>
        public int BarcodeOffset { get; set; } = 4204;

        /// <summary>Result 的 REAL 字节偏移（V2.18.8 定稿默认 4224 = MES 点表新地址 D4224）。
        /// 按 MES 点表的 **`REAL`（4 字节大端浮点）** 写入：OK=1.0 → {3F 80 00 00}、
        /// NG=2.0 → {40 00 00 00}、未出=0.0 → {00 00 00 00}。
        /// **为什么是 4224**：原 4214~4217 与 Barcord（String[18] 占 4204~4223）重叠，
        /// 客户已确认把 Result 后移到 4224（4 字节对齐），Barcord 保持 4204 不动。
        /// ⚠️ 不要用 BitConverter.GetBytes（x86 小端会写反），本服务内部按"大端高字节在前"组装。</summary>
        public int ResultOffset { get; set; } = 4224;

        /// <summary>条码的字符容量 N（V2.18.9，默认 18 = MES 点表 `String[18]` 的 N）。
        /// 纯 ASCII 一字符一字节；**实际写入 = 2 字节 S7 String 头 + N 字节字符**（默认共 20 字节）。
        /// 第 1 字节恒写 N（maxLen），第 2 字节写实际字符数（actLen）。
        /// 上位机写 Barcord 时按本值定长写（不足补 0x00，保证上一件的长尾巴被清掉），
        /// 超过则硬截断并记 WARN。改大时必须同时确认 `BarcodeOffset + 2 + BarcodeMaxChars`
        /// 不超过 <see cref="ResultOffset"/>（配置窗体有重叠校验）。</summary>
        public int BarcodeMaxChars { get; set; } = 18;

        /// <summary>
        /// 结果发送粒度（V2.18.1，取值见 <see cref="S7ResultModes"/>，默认 Aggregate）。
        ///
        /// 【为什么要有这个开关】一台相机有多个拍照点位（U171-A 上 17 + 下 4），协调器逐点位出
        /// OK/NG；而 MES 点表里 Result 只有一个 Word、没有"点位"维度，"一个工件发几条"必须
        /// 由现场按 MES 统计口径决定：
        ///   - `Aggregate`（**默认**）=整件所有点位拍完后只发 **一条**，任一点位 NG 则整件 NG
        ///     （NG 优先）。MES 看到"一件产品一条记录"，良率统计准确。
        ///   - `PerStation`=每个点位判定后立即发一条（同 SN 多条、后写覆盖前写）。
        ///     注意 MES 只有一个 Result 地址，选它时 MES 只能看到"最后写入的那个点位"的结果，
        ///     中间点位的 NG 会被后续 OK 覆盖——除非 MES 方扩展点表，否则无法逐点位留痕。
        ///
        /// 非法/空值由 <see cref="S7ResultModes.Normalize"/> 归一到 Aggregate。
        /// </summary>
        public string ResultMode { get; set; } = S7ResultModes.Aggregate;

        /// <summary>
        /// 整件"超长兜底"毫秒（V2.18.1 引入，默认 3000；V2.18.5 改为默认 300000=5 分钟，
        /// 仅 ResultMode=Aggregate 生效）。
        ///
        /// 【V2.18.5 语义变更（重要）】结算主判据已改为"应检点位集合全部到齐"（正常生产立即结算），
        /// 本值降级为【最后一道自愈】：这一件彻底没人管了（相机全坏、产线散场、PLC 永久漏发某点位）
        /// 也保证 MES 最终能收到数据。**正常生产永远不应触发它**。
        ///
        /// 【为什么不能再用 3 秒】现场"暂停"（打手动、光栅被挡）时 PLC 停止发点位请求，从数据上
        /// 和"本件已经拍完"完全一样。若 3 秒空闲就结算，暂停超过 3 秒就会把"只拍了前几个点位"的
        /// 结果提前发给 MES；结算后本批定稿，恢复后剩余点位再也改不了这个结论（MES 可能已取走）。
        ///
        /// 【取值建议】默认 300000ms（5 分钟）——远超现场任何正常点位间隔与短暂暂停；
        /// 若现场暂停可能更久（午休/换班不重启产线），可再调大。调到 500 以下会被服务钳到 500。
        /// </summary>
        public int AggregateIdleMs { get; set; } = 300000;

        /// <summary>
        /// 详细写入日志（V2.18.4，默认 false）：给西门子 S7-300 传值时是否逐信号记日志。
        ///
        /// 【为什么要有这个开关】现场排查"MES 收不到 SN/判定"时，需要看清每个信号
        /// （PLC_heartbeat / Read_ready / Barcord / Result）在什么时刻、写了什么值、写到哪个偏移；
        /// 但 PLC_heartbeat 每秒翻转一次，若常开会让日志文件每天多出数万行、淹没正常业务日志。
        /// 故默认关闭——常态只记"收到 SN/判定 + 每件写入 DB1 的快照 + 握手完成 + 失败"，
        /// 已足够追溯一件产品是否传出去；需要逐信号追踪时在【S7 中转配置】里临时勾上。
        ///
        /// 打开后额外记录：每次心跳翻转、每次 Read_ready 写、每次条码/判定写入的原始字节
        /// （约 1 条/秒，可短时开启；排查完记得关回去）。
        /// </summary>
        public bool VerboseLog { get; set; }

        /// <summary>
        /// 新件开始时是否清零 DB1 上的旧条码/判定（V2.18.11 引入，默认 true，仅 Aggregate 生效）。
        ///
        /// 【解决什么问题】Aggregate 模式下，上一件结算后 DB1 会一直保留"上一件的 SN + 判定"
        /// （READY 握手只清 READY 位，不清数据）。新件开始后、拍完之前，DB1 上仍是上一件的
        /// 完整结论——现场用 OPC/触摸屏看 DB1 时，会误以为"新件已经有结果了"，甚至误以为
        /// "新件结果和上一件一样"（两次测试同 SN 时尤其容易混淆）。
        ///
        /// 【清零做什么】BeginPiece（拿到本件 SN）后，写线程在"没有待发送件、不在等 MES 取走"
        /// 的安全窗口里，把 **本件 SN** 写进 Barcord 区、**Result 写 0.0（未出）**，且
        /// **不置 Read_ready**——MES 不会把清零动作当成一条结果取走；DB1 明确显示
        /// "当前件是哪个条码、还没出结果"。
        ///
        /// 【安全边界（缺一不可，代码里是硬条件）】
        ///   - 队列里有已结算未发送的件 → 不清（马上就会被那件覆盖，清了反而误导）；
        ///   - Read_ready=1（MES 还没取走上一件）→ 不清（绝不能覆盖 MES 还没读的数据）；
        ///   - 本件已结算（_resultReady=true）→ 不清（结算入队时标志已作废）；
        ///   - 清零失败（断线等）→ 标志保留，重连后自动重试，幂等安全。
        ///
        /// 【什么时候关掉】MES 侧若把 DB1 数据当"历史值"持续轮询（不按 READY 握手），
        /// 清零会让它看到一条"SN + 0"的中间记录；确认 MES 只按 READY 取数后再开。
        /// 现场默认 true——规范 MES 只在 READY=1 时读，清零对它完全无感。
        /// </summary>
        public bool ClearOnNewPiece { get; set; } = true;
    }

    /// <summary>
    /// 本地数据报表配置（V2.18.2，JSON 段 `report`）。
    ///
    /// 【干什么】把每一件产品的检测数据按"件 + 点位"两级记进本地 SQLite：
    ///   - 件级（piece_report）：SN、型号、开始/结束时间、上相机结果、下相机结果、总结果、
    ///     点位数、OK 数、NG 数、耗时；
    ///   - 点位级（station_report）：所属件、SN、相机、点位号、程序号、判定、耗时、图片路径。
    /// 用途是现场排查（"这个 SN 为什么判 NG？哪个点位出问题？图在哪？"）与出货追溯，
    /// **不参与生产流程**——报表写入失败/停用只记日志，绝不阻断扫码/拍照/PLC 握手。
    ///
    /// 【为什么用 SQLite 而不是 CSV】现场按 SN/日期查询、按件关联点位明细，CSV 做不到；
    /// 且 SQLite 是单文件、免安装、断电事务安全，适合工控机长期无人值守。
    /// 存储引擎复用 Kaleidoscope 库的 KxSqliteStore（唯一写线程 + 队列 + WAL + 批量提交），
    /// 业务线程只入队（微秒级返回），磁盘 IO 不占生产节拍。
    ///
    /// 【与 S7 中转的关系】S7 中转给 MES 的是【整件一条总结果】（MES 点表只有一个 Result Word）；
    /// 本地报表额外记录上相机/下相机各自结论与每个点位明细——MES 点表不改也能排查。
    /// </summary>
    public class ReportConfig
    {
        /// <summary>
        /// 是否启用本地数据报表（默认 true）。false 时不建库、不起写线程、不记录任何数据；
        /// 现场不需要追溯的机器可关掉（省磁盘/内存）。
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 数据库文件路径（默认 `Config/report.db`，相对 exe 所在目录；也可填绝对路径如
        /// `D:\IrisVisionData\report.db`）。目录不存在时自动创建。
        /// 建议放在数据盘、不要放在网络盘（SQLite 对网络共享支持差，容易锁库）。
        /// </summary>
        public string DbPath { get; set; } = "Config/report.db";

        /// <summary>
        /// 数据保留天数（默认 90，0=永不自动清理）。
        /// 现场每件一行 + 每点位一行，按 21 点位/件、每天 1000 件估算约 2 万行/天，
        /// 90 天约 180 万行（约 300~500MB）；磁盘紧张或有追溯周期要求时改这里。
        /// 清理只删本地报表记录，绝不动存图目录（存图保留天数见 image.keepDays）。
        /// </summary>
        public int KeepDays { get; set; } = 90;

        /// <summary>
        /// 报表窗口单次查询最多显示的件数（默认 <see cref="DefaultMaxRows"/>）。
        /// 【干什么】报表查询按时间倒序取前 N 件，防止误选一年时间范围时把几十万行一次拉进
        /// DataGridView——那会让界面卡死几十秒甚至内存爆掉。真正需要翻更早数据时，用 SN 查询
        /// 或缩小时间范围，不要靠调大这个值。
        /// 【范围】1 ~ <see cref="MaxRowsLimit"/>（硬顶 50000）。配置手改成 0/负数按默认 5000 处理，
        /// 超过 50000 钳到 50000（由 ConfigStore.ApplyDefaults 与 ReportService 双重兜底）。
        /// 【超限表现】结果正好达到上限时，状态栏提示"已达显示上限，请缩小时间范围或按 SN 查询"，
        /// 导出仍是"当前结果"（即这 N 件），并在导出完成提示里写明，绝不悄悄导出全库。
        /// </summary>
        public int MaxRows { get; set; } = DefaultMaxRows;

        /// <summary>报表显示上限的默认值（5000 件；现场约 5 天产量，足够日常排查）。</summary>
        public const int DefaultMaxRows = 5000;

        /// <summary>报表显示上限的硬顶（50000 件；再大会显著拖慢查询与表格渲染）。</summary>
        public const int MaxRowsLimit = 50000;
    }
}