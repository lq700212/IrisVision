using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IrisVision.Models;
using IrisVision.Services;
using IrisVision.Utils;
using Kaleidoscope.UI.WinForms;

namespace IrisVision.Views
{
    /// <summary>
    /// 开发者模式窗体（原名 DevTestForm，V2.15.10 更名；V1.12.0 起，仅开发者账号 dev 可进）：
    /// PLC/相机/扫码枪通讯链路手动验证工具 + 账号管理（防错机制：现场管理员忘密码时，
    /// 开发者可在此重置任意账号密码，见下方"账号管理"区说明）。
    ///
    /// 【背景】PLC 业务逻辑（到位→触发→等图→上报）还没写完时，需要先单独验证
    /// "相机↔上位机""PLC↔上位机""扫码枪↔上位机"几条链路是否通。此窗体只做
    /// 【手动触发/读写/看收码】，不涉及业务编排，专供现场联调与排障。
    ///
    /// 【界面布局（V2.18.6 起分页，日志固定在窗底、切页不消失）】
    /// ┌────────────────────────────────────────────────────────────────┐
    /// │ ▓ 开发者模式                                                     │
    /// ├────────────────────────────────────────────────────────────────┤
    /// │ [汇川 PLC / 设备] [西门子 PLC（MES 中转）] ← TabControl 切页      │
    /// ├────────────────────────────────────────────────────────────────┤
    /// │ 页1（原有功能，坐标不变）                                        │
    /// │ 【账号管理】[dgvAccounts 表格]：账号 | 角色 | 启用 | 密码(掩码)    │
    /// │   选中账号:[lblAccAccount] 新密码:[txtNewPwd] 确认:[txtNewPwd2]  │
    /// │   [btnChangePwd 修改密码]（重置该账号密码并写盘）                 │
    /// │ 【相机】 相机:[cmbCamera▾] 状态:[lblCamState]  [picTestShot 预览]│
    /// │   [btnTrigger 仅触发T1] [btnTriggerRead 触发+判定T2(取图存图)] │
    /// │   结果:[lblCamResult]（OK=绿 / NG=红 / 失败=灰）              │
    /// │   [btnReadProgramNo 读当前程序号][lblCurrentProgram]          │
    /// │   [btnSwProg1 切换程序→P001] [btnSwProg2 切换程序→P002]       │
    /// │ 【扫码枪】扫码枪:[cmbScanner▾] 状态:[lblScannerState]            │
    /// │   [btnScannerTrigger 发送触发指令][btnShowScannerFail 显示异常弹窗]│
    /// │   最近读到条码:[lblScannerCode 大字]                            │
    /// │ 【PLC】  状态:[lblPlcState]                                      │
    /// │  偏移:[txtOffset]读:[txtReadAddr][btnReadReg]→[txtReadVal]      │
    /// │  写:[txtWriteAddr][txtWriteVal][btnWriteReg]                    │
    /// │  请求:[btnReadScanReq][btnReadCamReq] 值:[lblMoveVal]           │
    /// │  型号:[btnWriteModel][txtModel] 结果:0/1/2 + 相机 0/1/2 按钮    │
    /// ├────────────────────────────────────────────────────────────────┤
    /// │ 页2（V2.18.6 新增：西门子 S7-300 / MES 中转测试）                │
    /// │ 【S7-300 连接】状态:[lblS7State] [btnS7Connect 立即连接/重连]    │
    /// │   ☐[chkS7Suspend 暂停后台自动写入]  配置摘要:[lblS7Config]      │
    /// │ 【预置信号】6 行表格：信号 | MES 名称 | DBB偏移 | 长度 | 类型 |  │
    /// │   当前值(读回) | 写入值 | [读取][发送]；[btnS7ReadAll 读全部]   │
    /// │ 【心跳测试】[btnS7Heartbeat 开始/停止翻转] 状态:[lblS7HeartbeatState]│
    /// │ 【手动地址】偏移:[txtS7ManualOffset] 字节hex:[txtS7ManualHex]   │
    /// │   [btnS7ManualWrite 写][btnS7ManualRead 读] 结果:[lblS7ManualResult]│
    /// │ 【联调要点】布尔位写/条码 BYTE[18]/Result REAL/只读点提醒（文字）│
    /// ├────────────────────────────────────────────────────────────────┤
    /// │【日志】 [txtLog 多行只读滚动]（两页共享）                        │
    /// └────────────────────────────────────────────────────────────────┘
    ///
    /// 【连接复用（关键）】本窗体【不新建任何 TcpClient/连接/串口】，
    /// 直接使用 MainForm 传入的 _plc / _cameras / _scanners / _s7Relay 服务实例：
    ///   - 它们内部 EnsureConnected()/后台重连会缓存、复用主窗体同一连接；
    ///   - 扫码枪为"设备主动推码"模式：主窗体已 Open 并持续监听，此处只订阅
    ///     SerialNumberScanned 事件展示收到的条码，不重复 Open/不新建连接；
    ///   - S7-300（V2.18.6）：测试页的读写全部走 S7RelayService 的 TestRead/TestWrite，
    ///     与正式生产同一连接、同一把锁、同一"失败即断连+退避重连"链路；绝不 new SiemensS7Net；
    ///   - 连接健康监控（ConnectionMonitor）仍由主窗体统一管，本窗体只读写不接管；
    ///   - 关窗体时也不 Dispose 这些服务（它们属于主窗体，由主窗体统一释放）；
    ///     但必须复位测试页的副作用：暂停标记归 false、停心跳翻转定时器。
    ///
    /// 【线程（红线）】所有网络 IO（触发/读写寄存器）一律丢后台线程（Task.Run），
    /// 完成后用 SafeInvoke 回到 UI 线程更新控件，绝不在 UI 线程同步读写。
    /// 扫码枪事件本身在工作线程触发，响应也统一用 SafeInvoke 回 UI。
    ///
    /// 【安全】本窗体只能由开发者账号登录后从【设置】→【软件调试】进入
    ///   （V2.18.19 起独立菜单项，MainForm.OpenDeveloperMode 二次校验角色）。
    ///   本窗体除【账号管理】区外【不产生任何配置改动】（只做通讯验证，联调误操作不
    ///   污染现场配置）；【账号管理】是唯一例外——开发者可用它重置管理员/开发者密码
    ///   （改的是 SecurityConfig 的密码哈希 + ConfigStore.Save 写盘），防"管理员现场
    ///   改了密码后忘记、把自己锁在外面"的兜底通道。
    /// 【账号管理（V2.15.10 防错机制）】现场管理员在登录框"修改密码"面板改过密码后
    ///   忘记新密码时：开发者用 dev 账号登录本页 → 选中对应账号 → 输入新密码两次 →
    ///   点【修改密码】即重置该账号密码并写盘，用户下次登录用新密码即可。
    ///   安全约定（与全局一致）：表格只显示密码掩码（●●●●●●），绝不放明文；
    ///   新密码至少 6 位、两次输入一致；改完清掉该角色的"记住密码"记录（防旧记录回填
    ///   导致登录失败）；密码只存 SHA-256 哈希。账号数据源 = MainForm 传入的 _config.Security。
    /// </summary>
    public partial class DeveloperModeForm : Form
    {
        private readonly PlcService _plc;                    // 主窗体传入的 PLC 服务（复用其连接）
        private readonly List<KeyenceIV4Camera> _cameras;    // 主窗体传入的相机服务列表（复用其连接）
        private readonly List<IScanner> _scanners;           // 主窗体传入的扫码枪服务列表（复用其连接）
        private readonly List<ScanConfig> _scannerConfigs;   // 扫码枪配置列表（表头标签用，与 _scanners 下标对应）
        private readonly ImageStore _imageStore;             // 主窗体传入的图像存储服务（V1.12.24 取图存图测试复用，不新建）
        private readonly List<CameraConfig> _cameraConfigs;  // 相机配置列表（取每台 FTP 取图目录用，与 _cameras 下标对应）
        private readonly string _serialSnapshot;             // 打开测试窗体时的当前产品序列号快照（存图 {SN} 目录用）
        private readonly AppConfig _config;                  // 整个配置引用（V2.15.10 账号管理：改密码改 SecurityConfig 哈希并 ConfigStore.Save 写盘）
        private readonly S7RelayService _s7Relay;            // V2.18.6 主窗体传入的 S7-300 中转服务（测试页复用同一连接，不新建）
        private volatile bool _busy;                         // 防止连点/并发触发（跨线程读）

        // ── S7 测试页状态（V2.18.6）──
        // 心跳翻转用后台定时器（System.Threading.Timer）：S7 写是网络 IO，绝不能放 UI 线程/Forms.Timer。
        // （本文件同时 using System.Threading 与 System.Windows.Forms，两个 Timer 同名，必须写全名。）
        private System.Threading.Timer _s7HeartbeatTimer;    // 心跳翻转定时器（1 秒周期，只在后台写）
        private volatile bool _s7HeartbeatOn;                // 翻转是否运行中（按钮文案/关闭复位用）
        private volatile bool _s7HeartbeatValue;             // 当前翻转电平（true=写 01 00）
        private int _s7HeartbeatWriting;                     // 重入令牌：上一轮写没回来就跳过本轮（网络慢不堆积）
        private System.Windows.Forms.Timer _s7StateTimer;    // 状态灯刷新（1 秒，只读 IsConnected，无 IO）

        // T2 触发后等待相机 FTP 推图的最长等待时间（V1.12.27）：
        // 相机拍完照到把 jpeg/iv4p 推到 FTP 取图目录有网络/存储延迟，触发成功返回时图未必已到。
        // 主流程靠 FileSystemWatcher 事件等图到达（OnFtpFileArrived），测试窗体没有事件机制，
        // 改为"触发后轮询扫描取图目录"，最多等这么久还见不到新图才报失败，防止"触发成功却没图"。
        private const int FtpWaitAfterTriggerMs = 5000;

        /// <summary>本窗体对话框标题（V2.15.0 双语，MessageBox 统一用；V2.15.10 更名"开发者模式"）。</summary>
        private string Title => I18n.T("开发者模式", "Developer Mode");

        public DeveloperModeForm(PlcService plc, List<KeyenceIV4Camera> cameras,
            List<IScanner> scanners, List<ScanConfig> scannerConfigs,
            ImageStore imageStore, List<CameraConfig> cameraConfigs, string serialSnapshot,
            AppConfig config, S7RelayService s7Relay)
        {
            _plc = plc;
            _cameras = cameras ?? new List<KeyenceIV4Camera>();
            _scanners = scanners ?? new List<IScanner>();
            _scannerConfigs = scannerConfigs ?? new List<ScanConfig>();
            _imageStore = imageStore;
            _cameraConfigs = cameraConfigs ?? new List<CameraConfig>();
            _serialSnapshot = serialSnapshot ?? "";
            _config = config;
            _s7Relay = s7Relay;   // V2.18.6：允许为 null（S7 未启用/测试环境），测试页会显示"无 S7 服务"
            InitializeComponent();
            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision，
            // 与桌面快捷方式/资源管理器图标同一来源，见 Utils\AppIcon 类注释）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            // 填充相机下拉框：每台一行"相机N IP:端口"（V1.12.22 起带名称：上相机/下相机；
            // V2.13.4 无名称时优先用 CameraId 真编号、其次行序，与设置页第一列一致）
            for (int i = 0; i < _cameras.Count; i++)
            {
                string name = _cameras[i].DisplayName;
                if (string.IsNullOrWhiteSpace(name))
                {
                    int camId = (i >= 0 && i < _cameraConfigs.Count && _cameraConfigs[i] != null)
                        ? _cameraConfigs[i].CameraId : 0;
                    name = (camId > 0 ? I18n.T($"相机{camId}", $"Cam{camId}") : I18n.T($"相机{i + 1}", $"Cam{i + 1}")) + "  " + _cameras[i].IpLabel;
                }
                else
                {
                    name = name + "  " + _cameras[i].IpLabel;
                }
                cmbCamera.Items.Add(name);
            }
            if (cmbCamera.Items.Count > 0) cmbCamera.SelectedIndex = 0;

            // 填充扫码枪下拉框：TCP 显示 IP:端口，串口显示 COM口号+波特率
            for (int i = 0; i < _scanners.Count; i++)
                cmbScanner.Items.Add(ScannerLabel(i));
            if (cmbScanner.Items.Count > 0) cmbScanner.SelectedIndex = 0;

            RefreshStates(); // 初始刷新 PLC/相机/扫码枪连接状态
            WireEvents();    // 订阅连接状态变化事件 + 扫码枪收码事件，实时刷新
            LoadAccounts();  // V2.15.10 账号管理：把统一账号表（Users.ini）的账号填入表格（含掩码密码）
            InitS7TestPage(); // V2.18.6 西门子 PLC 测试页：预置信号表 + 状态灯定时刷新
            // harness/异常路径可能直接 Dispose（不触发 FormClosed），这里兜住定时器与暂停标记
            this.Disposed += (s, e) => CleanupS7Test();
            AppendLog("开发者模式窗体已打开，复用主窗体已有连接。");
            AppendLog($"PLC={_plc?.IpLabel ?? "null"}，相机数={_cameras.Count}，扫码枪数={_scanners.Count}");
            AppendLog(_s7Relay != null
                ? $"S7-300 中转服务已接入测试页：{_s7Relay.Config.IpAddress}，DB{_s7Relay.Config.DataBlock}"
                : "S7-300 中转服务未接入（s7Relay 未启用或未创建），西门子测试页只显示配置、无法读写");
            ApplyLanguage(); // V2.15.0 国际化：按当前语言初始化全部界面文本
            ApplyTheme();    // V2.16.2 深色模式：打开瞬间按当前主题上色（模态期间主题不变，无需订阅事件）
            // V2.18.13：弹窗圆角化（本窗无自绘横幅标题栏 → 自动补一条蓝色标题栏+关闭钮）。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：本窗设计高 1000（两页签 + 底部共享日志），
            // 768 屏必须缩+压；页1/页2 都已 AutoScroll，tabMain 四边锚定，
            // 压矮后 grpLog 不会盖住页签内容（Designer 已同步改）。
            UiLayout.FitDialog(this);
        }

        /// <summary>扫码枪在测试窗体下拉框里的显示名：TCP 显示 IP:端口，串口显示 COM口号+波特率。</summary>
        private string ScannerLabel(int index)
        {
            // 优先用配置信息生成可读标签；取不到就用"扫码枪N+序号"
            if (index < _scannerConfigs.Count && _scannerConfigs[index] != null)
            {
                var sc = _scannerConfigs[index];
                // 空安全比较：Mode 为 null/空时按串口标签显示（与 BuildScanner 行为一致），防配置手改 null 崩溃
                if (sc.Mode?.Trim().Equals("Tcp", StringComparison.OrdinalIgnoreCase) == true)
                    return I18n.T($"扫码枪{index + 1}", $"Scanner{index + 1}") + "  " + sc.IpAddress + ":" + sc.Port;
                return I18n.T($"扫码枪{index + 1}", $"Scanner{index + 1}") + "  " + sc.PortName + "  " + sc.BaudRate;
            }
            return I18n.T($"扫码枪{index + 1}", $"Scanner{index + 1}");
        }

        // ────────────── 事件与通用工具 ──────────────

        /// <summary>
        /// 订阅 PLC/相机的连接状态变化事件（状态灯跟随主窗体连接情况实时变色），
        /// 及扫码枪的收码事件（Scope：测试窗体收到码就显示到界面与日志）。
        /// </summary>
        private void WireEvents()
        {
            if (_plc != null)
            {
                _plc.ConnectionChanged += (s, v) => SafeInvoke(() => RefreshStates());
                // V1.12.11：从站模式下还要看"主站是否真的连入"，订阅主站连入事件实时刷新状态
                _plc.MasterConnectionChanged += (s, v) => SafeInvoke(() => RefreshStates());
            }
            foreach (var cam in _cameras)
                cam.ConnectionChanged += (s, v) => SafeInvoke(() => RefreshStates());

            // 扫码枪"设备主动推码"：订阅收码事件实时展示（主窗体业务订阅不受影响，各自独立）
            foreach (var sc in _scanners)
                sc.SerialNumberScanned += OnScannerCode;

            // 扫码枪连接状态（V1.12.5）：IScanner 新增 ConnectionChanged，状态灯随真实
            // 连接实时变色。此前扫码枪没有连接事件，状态灯只在打开窗体时刷新一次、永远
            // 停"断连"——即使后台已自动连上（如调试助手占用端口、关掉后自动连回），界面
            // 也一直显示断连，给用户"连不上"的错觉。订阅后连上转绿、断开转红即时可见。
            foreach (var sc in _scanners)
                sc.ConnectionChanged += (s, v) => SafeInvoke(() => RefreshStates());

            // 发送触发指令按钮：基恩士 SR 连上后需发 LON 才读码；扫码枪突然不读时可手动重发
            btnScannerTrigger.Click += BtnScannerTrigger_Click;
            // V2.15.4 测试入口：弹"扫码枪异常提醒"对话框看样式/交互（纯 UI，不碰通讯）
            btnShowScannerFail.Click += BtnShowScannerFail_Click;
            // V2.15.10 账号管理：选中表格行 → 底部"选中账号"标签实时跟随显示
            dgvAccounts.SelectionChanged += (s, e) => UpdateSelectedAccountLabel();
            // V2.18.16：双击账号行打开用户管理窗（新增/删除/重置密码的完整入口）
            dgvAccounts.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) OpenUserManager(); };
        }

        // ────────────── 账号管理（V2.15.10 引入；V2.18.16 接入统一账号表 UserStore）──────────────

        /// <summary>
        /// 把统一账号表（Config/Users.ini，见 <see cref="UserStore"/>）里的全部账号填入账号管理表格。
        /// <para><b>V2.18.16 变更</b>：数据源从 appconfig.json 的 SecurityConfig（只有 admin/dev 两行）
        /// 改为统一账号表——用户管理窗体里新增的账号、改过的密码这里都能看到，两处界面共用同一份数据。</para>
        /// <para>密码列只显示掩码"●●●●●●"（空哈希显示"未设置"），【绝不放明文/哈希】——
        /// 项目红线"配置不存明文、界面不显示明文"。行 Tag 存<b>账号名</b>（重置密码直接取用，
        /// 不再区分 admin/dev 两个硬编码键）。</para>
        /// </summary>
        private void LoadAccounts()
        {
            dgvAccounts.Rows.Clear();
            // 幂等播种：账号表还没建（用户直接从开发者模式进来）时补出出厂三行。
            try { UserStore.EnsureSeeded(_config); } catch { }
            List<UserAccount> accounts = UserStore.LoadAccounts();
            if (accounts.Count == 0)
            {
                lblAccAccount.Text = I18n.T("（账号表为空）", "(no accounts)");
                return;
            }
            foreach (UserAccount a in accounts)
            {
                string role = a.IsDev
                    ? I18n.T("开发者", "Developer")
                    : (a.IsOperator ? I18n.T("操作员", "Operator") : I18n.T("普通账号", "User"));
                int idx = dgvAccounts.Rows.Add(
                    string.IsNullOrWhiteSpace(a.Name) ? "?" : a.Name,
                    role,
                    UserStore.IsBuiltInUser(a.Name)
                        ? I18n.T("内置", "Built-in")
                        : I18n.T("自定义", "Custom"),
                    string.IsNullOrEmpty(a.Hash) ? I18n.T("未设置", "Not set") : "●●●●●●");
                dgvAccounts.Rows[idx].Tag = a.Name;   // V2.18.16：Tag 存账号名，重置密码据此定位
            }
            lblAccAccount.Text = I18n.T("（未选中）", "(not selected)");
        }

        /// <summary>表格选中行变化时，把"选中账号"标签刷新成当前选中账号（无选中显示占位）。</summary>
        private void UpdateSelectedAccountLabel()
        {
            if (dgvAccounts.SelectedRows.Count > 0
                && dgvAccounts.SelectedRows[0].Cells["colAccUser"].Value != null)
                lblAccAccount.Text = dgvAccounts.SelectedRows[0].Cells["colAccUser"].Value.ToString();
            else
                lblAccAccount.Text = I18n.T("（未选中）", "(not selected)");
        }

        /// <summary>
        /// 打开用户管理窗体（V2.18.16）：账号表的完整维护入口（新增/删除/重置密码）。
        /// <para>入口：账号表格双击任意行。主界面【登录】→【用户管理…】走的是同一个窗体，
        /// 两个入口共用一份 Config/Users.ini，改完都即时生效、不用重启。</para>
        /// </summary>
        private void OpenUserManager()
        {
            using (var form = new UserManagerForm(""))
                KxFrostDialog.ShowDialog(form, this);
            LoadAccounts();   // 回来刷新表格（可能新增/删除/改密了）
        }

        /// <summary>
        /// 重置选中账号的密码（V2.15.10 引入的防错机制；V2.18.16 改为写统一账号表）。
        /// 场景：现场管理员在登录框"修改密码"面板改过密码后忘记新密码、把自己锁在外面，
        /// 开发者用 dev 账号进本页帮他重设——校验"新密码≥6位 + 两次一致"后走
        /// <see cref="UserStore.SetPassword"/>（内部 SHA-256 + 整表重写）落盘，下次登录用新密码。
        /// <para>与全局安全约定一致：只存哈希、不存明文；改完清掉该账号"记住密码"记录
        /// （旧记录里是旧密码，留着会导致下次自动回填失败）。</para>
        /// </summary>
        private void BtnChangePwd_Click(object sender, EventArgs e)
        {
            if (dgvAccounts.SelectedRows.Count == 0)
            {
                MessageBox.Show(I18n.T("请先在表格中选中要修改密码的账号。", "Select an account in the table first."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string user = (dgvAccounts.SelectedRows[0].Tag as string ?? "").Trim();
            if (user.Length == 0)
            {
                MessageBox.Show(I18n.T("该行没有账号信息，请重新选择。", "This row has no account information; select again."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string newPwd = txtNewPwd.Text ?? "";
            if (newPwd.Length < UserStore.MinPasswordLength)
            {
                MessageBox.Show(I18n.T("新密码至少 " + UserStore.MinPasswordLength + " 位，请重新输入。",
                    "New password must be at least " + UserStore.MinPasswordLength + " characters."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtNewPwd.Clear();
                txtNewPwd.Focus();
                return;
            }
            if (newPwd != (txtNewPwd2.Text ?? ""))
            {
                MessageBox.Show(I18n.T("两次输入的新密码不一致，请重新输入。", "The two new passwords do not match."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtNewPwd2.Clear();
                txtNewPwd2.Focus();
                return;
            }

            if (!UserStore.SetPassword(user, newPwd))
            {
                MessageBox.Show(I18n.T(
                    "密码修改失败（账号不存在，或账号表 Config\\Users.ini 无法写入）。",
                    "Failed to change the password (the account does not exist, or Config\\Users.ini is not writable)."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 清掉该账号"记住密码"旧记录（里面是旧密码，留着下次回填必失败）
            try { LoginStore.ClearPassword(user); } catch { }

            LogHelper.Info($"开发者模式：账号「{user}」密码已修改并写盘（Users.ini）");
            txtNewPwd.Clear();
            txtNewPwd2.Clear();
            LoadAccounts();                    // 刷新表格
            foreach (DataGridViewRow r in dgvAccounts.Rows)
            {
                if (string.Equals(r.Tag as string, user, StringComparison.OrdinalIgnoreCase))
                {
                    r.Selected = true;         // 保持选中刚改的行
                    break;
                }
            }
            MessageBox.Show(I18n.T($"账号「{user}」密码修改成功，下次登录请使用新密码。",
                $"Password for \"{user}\" changed. Use the new password next login."),
                Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>扫码枪收到条码（工作线程触发）：把内容显示到界面大字区与日志。</summary>
        private void OnScannerCode(object sender, string code)
        {
            SafeInvoke(() =>
            {
                lblScannerCode.Text = code ?? "";
                AppendLog($"扫码枪读到条码：{code}");
            });
        }

        /// <summary>
        /// 显示"扫码枪异常提醒"对话框（V2.15.4 开发者测试入口）：点击直接弹 ScannerFailForm，
        /// 供联调/验收其外观与交互。传示例失败文本（可直观看到 lblFailText 失败文本行）与主窗体
        /// 传入的扫码枪列表（打开期间若真读到一条真码，本窗会自动以"稍后处理"语义关闭，
        /// 顺带验证 V2.14.48 行为）。本方法只 new + ShowDialog，不触发扫码枪、不做任何通讯，
        /// 可反复点击；返回后把用户选择写进操作日志。
        /// </summary>
        private void BtnShowScannerFail_Click(object sender, EventArgs e)
        {
            using (var dlg = new ScannerFailForm("ERROR", _scanners))
            {
                if (KxFrostDialog.ShowDialog(dlg, this) == DialogResult.OK)
                    AppendLog(I18n.T("扫码枪异常弹窗：【人工补录】", "Scanner error dialog: [Manual Input]"));
                else
                    AppendLog(I18n.T("扫码枪异常弹窗：【稍后处理】/自动关闭", "Scanner error dialog: [Later] / auto closed"));
            }
        }

        /// <summary>
        /// 发送触发指令（V1.12.0）：基恩士 SR 无协议模式下，连接成功后上位机需发一条
        /// 触发指令（默认 LON）扫码枪才进入读码状态。连接成功时已自动发送过（见
        /// ScannerTcpService.TryConnect），此按钮用于扫码枪停止读码时手动重发一次。
        /// 网络写入走后台线程（红线），完成后 SafeInvoke 回 UI 刷新状态。
        /// </summary>
        private void BtnScannerTrigger_Click(object sender, EventArgs e)
        {
            var scanner = SelectedScanner();
            if (scanner == null)
            {
                MessageBox.Show(I18n.T("请先在列表选择一台扫码枪。", "Please select a scanner from the list first."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            AppendLog("→ 发送扫码枪触发指令 …");
            Task.Run(() =>
            {
                bool ok = scanner.SendTrigger();
                SafeInvoke(() =>
                {
                    AppendLog(ok ? "← 触发指令已发送" : "← 触发指令发送失败（未连接或通讯异常）");
                    FinishOp();
                });
            });
        }

        /// <summary>跨线程安全更新 UI：若当前在 UI 线程直接执行，否则丢给 UI 线程队列。</summary>
        private void SafeInvoke(Action action)
        {
            if (IsDisposed || Disposing) return; // 窗体已关：放弃
            if (InvokeRequired)
            {
                try { BeginInvoke(action); }
                catch (InvalidOperationException) { } // 句柄已销毁时的竞态，忽略
            }
            else action();
        }

        /// <summary>
        /// 把一段文本追加到日志框（带时间戳），任何线程可调（内部 SafeInvoke 回到 UI 线程）。
        /// </summary>
        private void AppendLog(string text)
        {
            SafeInvoke(() =>
            {
                string line = $"[{DateTime.Now:HH:mm:ss}] {text}";
                txtLog.AppendText(line + Environment.NewLine);
                // 始终滚到底部：最新日志可见
                txtLog.SelectionStart = txtLog.TextLength;
                txtLog.ScrollToCaret();
            });
        }

        /// <summary>
        /// 忙碌开关：_busy=true 时禁止再触发新操作（防连点并发读写同一连接）；
        /// 传入 false 才恢复。所有后台操作结束后必须调用 SetBusy(false)。
        /// </summary>
        private void SetBusy(bool busy)
        {
            if (_busy == busy) return;
            _busy = busy;
            // 忙碌期间把"会发起网络操作"的按钮全部禁用，操作完成恢复
            btnTrigger.Enabled = !busy;
            btnTriggerRead.Enabled = !busy;
            btnReadProgramNo.Enabled = !busy;
            btnSwProg1.Enabled = !busy;
            btnSwProg2.Enabled = !busy;
            btnReadScanReq.Enabled = !busy;
            btnReadCamReq.Enabled = !busy;
            btnWriteModel.Enabled = !busy;
            btnResScan0.Enabled = !busy;
            btnResScan1.Enabled = !busy;
            btnResScan2.Enabled = !busy;
            btnResCamUp.Enabled = !busy;
            btnResCamDown.Enabled = !busy;
            btnResCamReset.Enabled = !busy;
            btnReadReg.Enabled = !busy;
            btnWriteReg.Enabled = !busy;
            btnScannerTrigger.Enabled = !busy;
            // V2.18.6 西门子测试页：心跳按钮不禁用（运行中要能随时停止），其余读写按钮跟忙碌走
            btnS7Connect.Enabled = !busy;
            btnS7ReadAll.Enabled = !busy;
            btnS7ManualWrite.Enabled = !busy;
            btnS7ManualRead.Enabled = !busy;
        }

        /// <summary>刷新 PLC/相机/扫码枪连接状态标签（绿=已连接/已打开，红=断连）。
        /// PLC 为从站模式（V1.12.11），显示三态：主站已连入(绿) / 监听就绪等待主站(橙) / 监听失败(红)。</summary>
        private void RefreshStates()
        {
            if (_plc != null)
            {
                lblPlcState.Text = _plc.HasMasterConnected ? I18n.T("● 主站已连入", "● Master connected")
                    : _plc.IsConnected ? I18n.T("● 监听就绪（等待主站）", "● Listening (waiting master)")
                    : I18n.T("○ 监听失败", "○ Listen failed");
                lblPlcState.ForeColor = _plc.HasMasterConnected ? Color.Green
                    : _plc.IsConnected ? Color.Orange
                    : Color.Red;
            }
            else
            {
                lblPlcState.Text = I18n.T("无 PLC 服务", "No PLC service");
                lblPlcState.ForeColor = Color.Gray;
            }

            var cam = SelectedCamera();
            lblCamState.Text = cam != null
                ? (cam.IsConnected ? I18n.T("● 已连接", "● Connected") : I18n.T("○ 断连", "○ Disconnected"))
                : I18n.T("无相机", "No camera");
            lblCamState.ForeColor = cam != null && cam.IsConnected ? Color.Green : Color.Red;

            var scanner = SelectedScanner();
            lblScannerState.Text = scanner != null
                ? (scanner.IsOpen ? I18n.T("● 已连接", "● Connected") : I18n.T("○ 断连", "○ Disconnected"))
                : I18n.T("无扫码枪", "No scanner");
            lblScannerState.ForeColor = scanner != null && scanner.IsOpen ? Color.Green : Color.Red;

            RefreshS7State();   // V2.18.6：S7 状态灯/配置摘要（纯内存读，无 IO）
        }

        /// <summary>当前下拉框选中的相机实例；无选中/列表为空返回 null。</summary>
        private KeyenceIV4Camera SelectedCamera()
        {
            int idx = cmbCamera.SelectedIndex;
            if (idx < 0 || idx >= _cameras.Count) return null;
            return _cameras[idx];
        }

        /// <summary>当前下拉框选中的扫码枪实例；无选中/列表为空返回 null。</summary>
        private IScanner SelectedScanner()
        {
            int idx = cmbScanner.SelectedIndex;
            if (idx < 0 || idx >= _scanners.Count) return null;
            return _scanners[idx];
        }

        /// <summary>把操作结果写入日志并刷新连接状态（后台线程回调 UI 时统一收尾）。</summary>
        private void FinishOp()
        {
            RefreshStates();
            SetBusy(false);
        }

        // ────────────── 西门子 PLC 测试页（V2.18.6，S7-300 / MES 中转）──────────────

        /// <summary>
        /// 初始化西门子 PLC 测试页：填预置信号表、刷新状态、启动 1 秒状态灯刷新。
        ///
        /// 【为什么状态灯用 Forms.Timer】它只读 S7RelayService.IsConnected（内存 bool），
        /// 不产生任何网络 IO，放 UI 线程完全安全；真正的 S7 读写全部走后台线程 + SafeInvoke。
        /// 【为什么状态灯需要轮询】S7RelayService 的后台写线程会在断线后自动退避重连，
        /// 但服务没有对外连接事件；不轮询的话，重连成功界面上仍显示"断连"，误导现场。
        /// </summary>
        private void InitS7TestPage()
        {
            BuildS7PresetRows();
            RefreshS7State();

            _s7StateTimer = new System.Windows.Forms.Timer();
            _s7StateTimer.Interval = 1000;   // 1 秒：状态灯够实时，开销可忽略
            _s7StateTimer.Tick += (s, e) => RefreshS7State();
            _s7StateTimer.Start();
        }

        /// <summary>
        /// 填充预置信号表（6 行，偏移全部取自当前 s7Relay 配置，指南 4.2）。
        /// 行 Tag 存 <see cref="S7SignalPreset"/>，读写按钮据此拿到 偏移/长度/类型。
        /// 写入值默认：布尔=1、Result=1（OK）、Barcord=测试条码——打开就能点【发送】。
        /// </summary>
        private void BuildS7PresetRows()
        {
            dgvS7Signals.Rows.Clear();
            S7RelayConfig cfg = CurrentS7Config();
            foreach (S7SignalPreset p in S7SignalCodec.BuildPresets(cfg))
            {
                // V2.18.7：布尔信号显示"字节.位"（如 4200.1，与 MES 点表 D4200.1 同写法），
                // 长度列显示"1 位"——避免现场以为它占 2 个字节又去按字节写。
                string addr = p.AddressText;
                string len = p.Kind == S7SignalKind.Boolean
                    ? I18n.T("1 位", "1 bit")
                    : p.Length.ToString();
                int index = dgvS7Signals.Rows.Add(
                    p.Name, p.MesName, addr, len,
                    p.KindText, I18n.T("（未读取）", "(not read)"), DefaultS7Input(p), null, null);
                dgvS7Signals.Rows[index].Tag = p;
            }
        }

        /// <summary>当前应使用的 S7 配置：优先服务实例内部配置（现场真实生效值），否则窗体配置，最后默认值。</summary>
        private S7RelayConfig CurrentS7Config()
        {
            if (_s7Relay != null) return _s7Relay.Config;
            if (_config != null && _config.S7Relay != null) return _config.S7Relay;
            return new S7RelayConfig();
        }

        /// <summary>预置信号的默认"写入值"：布尔 1、Result 1(OK)、Barcord 12 位测试码。</summary>
        private static string DefaultS7Input(S7SignalPreset p)
        {
            switch (p.Kind)
            {
                case S7SignalKind.Boolean: return "1";
                case S7SignalKind.Real: return "1";
                case S7SignalKind.Barcode: return "TEST12345678";
                default: return "1";
            }
        }

        /// <summary>取某行对应的预置信号（行 Tag）；非法行/空 Tag 返回 null。</summary>
        private S7SignalPreset S7PresetOfRow(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= dgvS7Signals.Rows.Count) return null;
            return dgvS7Signals.Rows[rowIndex].Tag as S7SignalPreset;
        }

        /// <summary>
        /// 刷新 S7 状态灯 + 配置摘要（UI 线程，只读内存状态，无 IO）。
        /// 配置摘要打出 IP/CPU/Rack/Slot/DB/写入周期/结果模式/队列/最近错误，
        /// 让现场一眼确认"测试打的是不是正式配置的那台 PLC"。
        /// </summary>
        private void RefreshS7State()
        {
            if (lblS7State == null || lblS7State.IsDisposed) return;

            if (_s7Relay == null)
            {
                lblS7State.Text = I18n.T("○ 无 S7 服务", "○ No S7 service");
                lblS7State.ForeColor = Color.Gray;
                lblS7Config.Text = I18n.T(
                    "配置：S7 中转服务未创建（s7Relay.enabled=false 或尚未启动），本页只能查看、不能读写",
                    "Config: S7 relay service not created (s7Relay.enabled=false or not started)");
                return;
            }

            lblS7State.Text = _s7Relay.IsConnected
                ? I18n.T("● 已连接", "● Connected")
                : I18n.T("○ 断连（后台自动重连中）", "○ Disconnected (auto-reconnecting)");
            lblS7State.ForeColor = _s7Relay.IsConnected ? Color.Green : Color.Red;

            S7RelayConfig cfg = _s7Relay.Config;
            string mode = S7ResultModes.Normalize(cfg.ResultMode);
            string text = I18n.T(
                $"配置：{cfg.IpAddress}  Rack/Slot={cfg.Rack}/{cfg.Slot}  DB{cfg.DataBlock}  写入周期={cfg.WriteIntervalMs}ms  心跳={cfg.HeartbeatIntervalMs}ms  结果模式={mode}  待发送={_s7Relay.PendingCount} 件",
                $"Config: {cfg.IpAddress}  Rack/Slot={cfg.Rack}/{cfg.Slot}  DB{cfg.DataBlock}  cycle={cfg.WriteIntervalMs}ms  heartbeat={cfg.HeartbeatIntervalMs}ms  result={mode}  pending={_s7Relay.PendingCount}");
            if (!string.IsNullOrEmpty(_s7Relay.LastError))
                text += I18n.T($"  最近错误：{_s7Relay.LastError}", $"  Last error: {_s7Relay.LastError}");
            if (_s7Relay.SuspendBackgroundWrite)
                text += I18n.T("  【已暂停后台写入】", "  [Background write paused]");
            lblS7Config.Text = text;
        }

        /// <summary>【立即连接/重连】：走服务同一建连链路（跳过退避），后台执行。</summary>
        private void BtnS7Connect_Click(object sender, EventArgs e)
        {
            if (_s7Relay == null)
            {
                MessageBox.Show(this, I18n.T("S7 中转服务未创建，无法连接。", "S7 relay service is not available."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_busy) return;
            SetBusy(true);
            Task.Run(() =>
            {
                string error;
                bool ok = _s7Relay.EnsureConnectedForTest(out error);
                SafeInvoke(() =>
                {
                    AppendLog(ok
                        ? $"S7 手动连接成功：{_s7Relay.Config.IpAddress} DB{_s7Relay.Config.DataBlock}"
                        : $"S7 手动连接失败：{error}");
                    if (!ok)
                        MessageBox.Show(this, error, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    FinishOp();
                });
            });
        }

        /// <summary>
        /// 暂停/恢复后台自动写入（测试期间防止正式写线程覆盖手发信号）。
        /// 暂停只影响"写业务点位"，协调器送来的 SN/判定照常进缓存与队列，恢复后补发，不丢件。
        /// </summary>
        private void ChkS7Suspend_CheckedChanged(object sender, EventArgs e)
        {
            if (_s7Relay == null) return;
            _s7Relay.SuspendBackgroundWrite = chkS7Suspend.Checked;
            AppendLog(chkS7Suspend.Checked
                ? "S7 测试：已暂停后台自动写入，DB1 业务点位保持当前值（手发信号不会被覆盖）。"
                : "S7 测试：已恢复后台自动写入，下一周期按缓存/待发送队列继续写 DB1。");
            RefreshS7State();
        }

        /// <summary>预置信号表的【读取】【发送】按钮列点击分发。</summary>
        private void DgvS7Signals_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            // 结束编辑态，保证拿到用户在"写入值"单元格里刚输入的内容（否则 Value 仍是旧值）
            dgvS7Signals.EndEdit();
            S7SignalPreset preset = S7PresetOfRow(e.RowIndex);
            if (preset == null) return;

            if (e.ColumnIndex == colS7ReadBtn.Index) { ReadS7PresetRow(e.RowIndex, preset); return; }
            if (e.ColumnIndex == colS7WriteBtn.Index) { WriteS7PresetRow(e.RowIndex, preset); return; }
        }

        /// <summary>【读取全部信号】：一个后台任务逐行读，读完一次性回 UI 更新（IO 绝不进 UI 线程）。</summary>
        private void BtnS7ReadAll_Click(object sender, EventArgs e)
        {
            if (_s7Relay == null)
            {
                MessageBox.Show(this, I18n.T("S7 中转服务未创建，无法读取。", "S7 relay service is not available."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_busy) return;

            var presets = new List<S7SignalPreset>();
            for (int i = 0; i < dgvS7Signals.Rows.Count; i++)
            {
                S7SignalPreset p = S7PresetOfRow(i);
                if (p != null) presets.Add(p);
            }
            SetBusy(true);
            Task.Run(() =>
            {
                var texts = new List<string>();
                foreach (S7SignalPreset p in presets)
                {
                    byte[] data; string error;
                    // V2.18.7：布尔按 preset.Bit 解析（Describe(preset, data)），
                    // 显示"位1=1（True）[0A]"，现场能同时看到整字节的其它位；
                    // 布尔只需读 1 字节，其它类型仍按各自长度读。
                    int len = p.Kind == S7SignalKind.Boolean ? 1 : p.Length;
                    texts.Add(_s7Relay.TestRead(p.Offset, len, out data, out error)
                        ? S7SignalCodec.Describe(p, data)
                        : I18n.T($"读取失败：{error}", $"Read failed: {error}"));
                }
                SafeInvoke(() =>
                {
                    for (int i = 0; i < texts.Count && i < dgvS7Signals.Rows.Count; i++)
                        dgvS7Signals.Rows[i].Cells[colS7Value.Index].Value = texts[i];
                    AppendLog($"S7 读取全部信号完成（{texts.Count} 项，DB{CurrentS7Config().DataBlock}）。");
                    FinishOp();
                });
            });
        }

        /// <summary>读一个预置信号：TestRead → 按类型解释 → 回填"当前值"列。</summary>
        private void ReadS7PresetRow(int rowIndex, S7SignalPreset preset)
        {
            if (_busy) return;
            SetBusy(true);
            Task.Run(() =>
            {
                byte[] data; string error;
                int len = preset.Kind == S7SignalKind.Boolean ? 1 : preset.Length;
                string text = _s7Relay.TestRead(preset.Offset, len, out data, out error)
                    ? S7SignalCodec.Describe(preset, data)
                    : I18n.T($"读取失败：{error}", $"Read failed: {error}");
                SafeInvoke(() =>
                {
                    dgvS7Signals.Rows[rowIndex].Cells[colS7Value.Index].Value = text;
                    AppendLog($"S7 读取 {preset.Name}（{preset.AddressText}，{preset.KindText}）：{text}");
                    FinishOp();
                });
            });
        }

        /// <summary>
        /// 写一个预置信号：按类型组装（S7SignalCodec，与正式链路同一套规则）→ 写入 → 读回一次 → 日志 + 表格更新。
        ///
        /// 【V2.18.7 关键】布尔不再走 TestWrite 整字节写，而是走 <see cref="S7RelayService.TestWriteBit"/>：
        /// 4 个布尔共享 DBB4200，整字节写会把 MES 的 MES_heartbeat/COMPLETE 位一起覆盖，
        /// 现场会误判"发完 PLC 心跳，MES 的 COMPLETE 也没了"。位写只改自己那一位。
        /// 写后读回很关键：现场能直接看到"MES 应该看到的字节"（含整字节的其它位）。
        /// </summary>
        private void WriteS7PresetRow(int rowIndex, S7SignalPreset preset)
        {
            if (_busy) return;
            string input = Convert.ToString(dgvS7Signals.Rows[rowIndex].Cells[colS7Input.Index].Value) ?? "";
            bool isBool = preset.Kind == S7SignalKind.Boolean;
            byte[] bytes = null;
            bool boolValue = false;
            string buildError;
            if (isBool)
            {
                // 布尔：只解析电平，字节组装交给服务端位写（读-改-写或 DBX 位写）
                if (!S7SignalCodec.TryParseBoolean(input, out boolValue, out buildError))
                {
                    MessageBox.Show(this, buildError, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            else if (!TryBuildS7SignalBytes(preset, input, out bytes, out buildError))
            {
                MessageBox.Show(this, buildError, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            Task.Run(() =>
            {
                string writeError;
                bool ok = isBool
                    ? _s7Relay.TestWriteBit(preset.Offset, preset.Bit, boolValue, out writeError)
                    : _s7Relay.TestWrite(preset.Offset, bytes, out writeError);
                string readText = "";
                if (ok)
                {
                    byte[] data; string readError;
                    int len = isBool ? 1 : preset.Length;
                    readText = _s7Relay.TestRead(preset.Offset, len, out data, out readError)
                        ? S7SignalCodec.Describe(preset, data)
                        : I18n.T($"（读回失败：{readError}）", $"(read-back failed: {readError})");
                }
                SafeInvoke(() =>
                {
                    if (ok)
                    {
                        if (readText.Length > 0)
                            dgvS7Signals.Rows[rowIndex].Cells[colS7Value.Index].Value = readText;
                        string written = isBool
                            ? (boolValue ? "1" : "0")
                            : S7SignalCodec.FormatHex(bytes);
                        AppendLog($"S7 写入 {preset.Name} → {preset.AddressText}：{written}；"
                            + $"读回 {readText}（MES 名称 {preset.MesName}）");
                    }
                    else
                    {
                        AppendLog($"S7 写入 {preset.Name} 失败：{writeError}");
                        MessageBox.Show(this, writeError, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    FinishOp();
                });
            });
        }

        /// <summary>
        /// 把界面"写入值"按信号类型组装成要写进 DB1 的字节（V2.18.8 按 MES 点表真实类型）：
        ///   Real    → 数字 → REAL 4 字节大端（OK=1.0 / NG=2.0）
        ///   Barcode → BYTE[N] 纯 ASCII（默认 18 字节，无 S7 String 头，按配置长度定长）
        /// 【V2.18.7】Boolean 不在这里组装：4 个布尔共享同一字节，必须走
        /// <see cref="S7RelayService.TestWriteBit"/> 按位写（整字节写会覆盖 MES 的位），
        /// 调用方 <see cref="WriteS7PresetRow"/> 已提前分流，这里保留防御性错误提示。
        /// 组装规则全部来自 S7SignalCodec，窗体里不再各写一套字节操作。
        /// </summary>
        private bool TryBuildS7SignalBytes(S7SignalPreset preset, string input, out byte[] bytes, out string error)
        {
            bytes = null;
            error = "";
            switch (preset.Kind)
            {
                case S7SignalKind.Boolean:
                    error = I18n.T("布尔信号必须按位写（TestWriteBit），不能整字节写。",
                        "Boolean signals must be written bit-wise (TestWriteBit).");
                    return false;

                case S7SignalKind.Real:
                    int value;
                    if (!int.TryParse((input ?? "").Trim(), out value))
                    {
                        error = I18n.T("Result 请填数字：1=OK、2=NG、0=未出", "Result must be a number: 1=OK, 2=NG, 0=none");
                        return false;
                    }
                    bytes = S7SignalCodec.BuildReal(value);
                    return true;

                case S7SignalKind.Barcode:
                    string code = (input ?? "").Trim();
                    if (code.Length == 0)
                    {
                        error = I18n.T("条码不能为空（要清空请手动按地址写全 0 字节）", "Barcode cannot be empty");
                        return false;
                    }
                    // S7 String 定长写：与正式链路同一规则（2 字节头 + 不足补 0、超长截断）
                    int charCapacity = S7SignalCodec.NormalizeBarcodeChars(CurrentS7Config().BarcodeMaxChars);
                    bytes = S7SignalCodec.BuildBarcodeBytes(code, charCapacity);
                    return true;

                default:
                    error = I18n.T("未知信号类型", "Unknown signal type");
                    return false;
            }
        }

        /// <summary>
        /// 【心跳测试】开始/停止持续翻转 PLC_heartbeat（指南 8.2.3 持续翻转法）。
        /// 开始前自动勾选"暂停后台自动写入"，否则正式写线程也在翻转同一偏移，两边打架看不出效果。
        /// </summary>
        private void BtnS7Heartbeat_Click(object sender, EventArgs e)
        {
            if (_s7Relay == null)
            {
                MessageBox.Show(this, I18n.T("S7 中转服务未创建，无法做心跳测试。", "S7 relay service is not available."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_s7HeartbeatOn) { StopS7Heartbeat(true); return; }
            StartS7Heartbeat();
        }

        private void StartS7Heartbeat()
        {
            if (_s7Relay == null) return;
            // 与正式写线程抢同一偏移没有意义：测试翻转期间必须暂停后台业务写入
            if (!chkS7Suspend.Checked) chkS7Suspend.Checked = true;

            S7RelayConfig cfg = _s7Relay.Config;
            _s7HeartbeatOn = true;
            _s7HeartbeatValue = false;
            _s7HeartbeatTimer = new System.Threading.Timer(S7HeartbeatTick, null, 0, 1000);

            btnS7Heartbeat.Text = I18n.T("停止心跳翻转", "Stop heartbeat toggle");
            lblS7HeartbeatState.Text = I18n.T("当前：运行中（0）", "Current: running (0)");
            AppendLog($"S7 心跳翻转已开始：每秒翻转 DB{cfg.DataBlock}.DBX{cfg.BoolByteOffset}.{cfg.PlcHeartbeatBit}"
                + "（只改这一位，不动 MES 的位），请让 MES 侧观察该点是否同步变化（持续翻转法，指南 8.2.3）。");
        }

        /// <summary>停止心跳翻转；writeZero=true 时在后台把该位清 0（方便现场收尾）。</summary>
        private void StopS7Heartbeat(bool writeZero)
        {
            _s7HeartbeatOn = false;
            try { _s7HeartbeatTimer?.Dispose(); } catch { }
            _s7HeartbeatTimer = null;

            btnS7Heartbeat.Text = I18n.T("开始心跳翻转（1 秒）", "Start heartbeat toggle (1s)");
            lblS7HeartbeatState.Text = I18n.T("当前：已停止（0）", "Current: stopped (0)");
            AppendLog("S7 心跳翻转已停止。");

            if (!writeZero || _s7Relay == null) return;
            S7RelayConfig cfg = _s7Relay.Config;
            Task.Run(() =>
            {
                string error;
                bool ok = _s7Relay.TestWriteBit(cfg.BoolByteOffset, cfg.PlcHeartbeatBit, false, out error);
                SafeInvoke(() => AppendLog(ok
                    ? $"S7 心跳翻转收尾：DB{cfg.DataBlock}.DBX{cfg.BoolByteOffset}.{cfg.PlcHeartbeatBit} 已清 0。"
                    : $"S7 心跳翻转收尾失败（不影响其它测试）：{error}"));
            });
        }

        /// <summary>心跳翻转定时器回调（后台线程）：翻转电平 → 写 PLC_heartbeat；失败自动停止防刷屏。</summary>
        private void S7HeartbeatTick(object state)
        {
            if (!_s7HeartbeatOn || _s7Relay == null) return;
            // 重入互斥：网络慢时上一轮还没回来就跳过本轮，绝不堆积写请求
            if (Interlocked.CompareExchange(ref _s7HeartbeatWriting, 1, 0) != 0) return;
            try
            {
                bool value = !_s7HeartbeatValue;
                _s7HeartbeatValue = value;
                string error;
                bool ok = _s7Relay.TestWriteBit(_s7Relay.Config.BoolByteOffset,
                    _s7Relay.Config.PlcHeartbeatBit, value, out error);
                if (!ok)
                {
                    SafeInvoke(() =>
                    {
                        StopS7Heartbeat(false);
                        lblS7HeartbeatState.Text = I18n.T("当前：已停止（写入失败）", "Current: stopped (write failed)");
                        AppendLog($"S7 心跳翻转写入失败，已自动停止：{error}");
                    });
                    return;
                }
                SafeInvoke(() => lblS7HeartbeatState.Text = value
                    ? I18n.T("当前：运行中（1）", "Current: running (1)")
                    : I18n.T("当前：运行中（0）", "Current: running (0)"));
            }
            finally
            {
                Interlocked.Exchange(ref _s7HeartbeatWriting, 0);
            }
        }

        /// <summary>手动写任意偏移：偏移 + 十六进制字节 → TestWrite（越界由服务统一拦截）。</summary>
        private void BtnS7ManualWrite_Click(object sender, EventArgs e)
        {
            if (_s7Relay == null)
            {
                MessageBox.Show(this, I18n.T("S7 中转服务未创建，无法写入。", "S7 relay service is not available."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_busy) return;

            int offset;
            if (!int.TryParse((txtS7ManualOffset.Text ?? "").Trim(), out offset) || offset < 0)
            {
                MessageBox.Show(this, I18n.T("偏移必须是不小于 0 的整数（十进制，如 4200）。", "Offset must be an integer >= 0."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            byte[] bytes; string parseError;
            if (!S7SignalCodec.TryParseHexBytes(txtS7ManualHex.Text, out bytes, out parseError))
            {
                MessageBox.Show(this, parseError, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            Task.Run(() =>
            {
                string writeError;
                bool ok = _s7Relay.TestWrite(offset, bytes, out writeError);
                string readText = "";
                if (ok)
                {
                    byte[] data; string readError;
                    readText = _s7Relay.TestRead(offset, bytes.Length, out data, out readError)
                        ? S7SignalCodec.FormatHex(data)
                        : I18n.T($"读回失败：{readError}", $"read-back failed: {readError}");
                }
                SafeInvoke(() =>
                {
                    lblS7ManualResult.Text = ok
                        ? I18n.T($"写入成功：DBB{offset} = {S7SignalCodec.FormatHex(bytes)}；读回 {readText}",
                                 $"Write OK: DBB{offset} = {S7SignalCodec.FormatHex(bytes)}; read-back {readText}")
                        : I18n.T($"写入失败：{writeError}", $"Write failed: {writeError}");
                    AppendLog("S7 手动写 —— " + lblS7ManualResult.Text);
                    FinishRunAndWarning(ok ? null : writeError);
                });
            });
        }

        /// <summary>手动读任意偏移：长度取"字节(hex)"的字节数（空/非法时读 2 字节）。</summary>
        private void BtnS7ManualRead_Click(object sender, EventArgs e)
        {
            if (_s7Relay == null)
            {
                MessageBox.Show(this, I18n.T("S7 中转服务未创建，无法读取。", "S7 relay service is not available."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_busy) return;

            int offset;
            if (!int.TryParse((txtS7ManualOffset.Text ?? "").Trim(), out offset) || offset < 0)
            {
                MessageBox.Show(this, I18n.T("偏移必须是不小于 0 的整数（十进制，如 4200）。", "Offset must be an integer >= 0."),
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            byte[] probe; string ignoredError;
            int length = S7SignalCodec.TryParseHexBytes(txtS7ManualHex.Text, out probe, out ignoredError)
                ? probe.Length : 2;

            SetBusy(true);
            Task.Run(() =>
            {
                byte[] data; string readError;
                bool ok = _s7Relay.TestRead(offset, length, out data, out readError);
                SafeInvoke(() =>
                {
                    lblS7ManualResult.Text = ok
                        ? I18n.T($"读取 DBB{offset}（{length} 字节）：{S7SignalCodec.FormatHex(data)}",
                                 $"Read DBB{offset} ({length} bytes): {S7SignalCodec.FormatHex(data)}")
                        : I18n.T($"读取失败：{readError}", $"Read failed: {readError}");
                    AppendLog("S7 手动读 —— " + lblS7ManualResult.Text);
                    FinishRunAndWarning(ok ? null : readError);
                });
            });
        }

        /// <summary>后台操作收尾：可选弹错误框 + 刷新状态 + 解除忙碌（都在 UI 线程）。</summary>
        private void FinishRunAndWarning(string warning)
        {
            if (!string.IsNullOrEmpty(warning))
                MessageBox.Show(this, warning, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            FinishOp();
        }

        /// <summary>
        /// 窗体关闭/释放：复位测试页副作用——停两个定时器、恢复后台自动写入。
        /// 【红线】_s7Relay 属于主窗体，本窗体只复位自己的"测试开关"，绝不 Dispose 服务。
        /// 幂等：OnFormClosed 与 Disposed（harness 直接 Dispose 不会触发 FormClosed）都会调用。
        /// </summary>
        private void CleanupS7Test()
        {
            _s7HeartbeatOn = false;
            try { _s7HeartbeatTimer?.Dispose(); } catch { }
            _s7HeartbeatTimer = null;
            try { _s7StateTimer?.Dispose(); } catch { }
            _s7StateTimer = null;
            if (_s7Relay != null)
            {
                try { _s7Relay.SuspendBackgroundWrite = false; } catch { }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            CleanupS7Test();
            base.OnFormClosed(e);
        }

        // ────────────── 相机操作（全部后台线程） ──────────────

        /// <summary>仅触发拍照（T1）：相机收到指令拍一张，不做判定读取。返回是否收到相机回显。</summary>
        private void BtnTrigger_Click(object sender, EventArgs e)
        {
            var cam = SelectedCamera();
            if (cam == null) { MessageBox.Show(I18n.T("请先在相机列表选择一台相机。", "Please select a camera from the camera list first."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            SetBusy(true);
            AppendLog($"→ 相机 {cam.IpLabel} 触发拍照（T1）…");
            Task.Run(() =>
            {
                bool ok = cam.SendTrigger();
                SafeInvoke(() =>
                {
                    lblCamResult.Text = ok ? I18n.T("T1 触发成功：已收到相机回显", "T1 triggered: camera echoed OK")
                        : I18n.T("T1 触发失败：无回显", "T1 trigger failed: no echo");
                    lblCamResult.ForeColor = ok ? Color.Green : Color.Gray;
                    AppendLog(ok ? "← T1 触发成功" : "← T1 触发失败（相机未回显）");
                    FinishOp();
                });
            });
        }

        /// <summary>
        /// 触发＋读判定（T2）+ 取图存图（V1.12.24）：相机拍照并回传判定结果后，
        /// 上位机再去该相机的 FTP 取图目录拿【修改时间最新】的 jpeg（+iv4p 如有），
        /// 在界面右侧 picTestShot 闪图，并按主窗体相同的归档规则保存到
        /// ImageConfig.SaveRootDir 下（点位固定用 1——测试场景未指定点位）。
        /// 【V1.12.27 时序修复】T2 触发成功后不能立即扫目录：相机推图到 FTP 有延迟，
        /// 立即扫可能取到旧图或空目录。现在触发后轮询等待最多 5 秒，认"修改时间不早
        /// 于触发时刻"的新图，超时才报失败。
        /// 复用主窗体传入的 _imageStore 实例与相机连接，不新建任何连接、不改配置。
        /// 所有网络/文件 IO 在后台线程执行，完成后 SafeInvoke 回 UI 更新。
        /// </summary>
        private void BtnTriggerRead_Click(object sender, EventArgs e)
        {
            var cam = SelectedCamera();
            if (cam == null) { MessageBox.Show(I18n.T("请先在相机列表选择一台相机。", "Please select a camera from the camera list first."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            int camIndex = cmbCamera.SelectedIndex; // 取图目录按相机下标对应配置

            SetBusy(true);
            AppendLog($"→ 相机 {cam.IpLabel} 触发+读判定（T2）…");
            Task.Run(() =>
            {
                var r = cam.TriggerAndRead();
                // 触发成功 → 去该相机 FTP 取图目录拿最新图并归档（点位固定 1，测试用）
                string jpeg = null, iv4p = null, archived = null;
                string fetchError = null;
                if (r.Succeeded)
                {
                    // V1.12.27 时序修复：T2 触发成功只代表"相机已拍照并回判定"，图推到 FTP
                    // 取图目录还有延迟（网络/存储），立即扫目录可能扫不到本次新图。
                    // 主流程靠 FileSystemWatcher 事件等图到达，测试窗体没有事件机制，
                    // 改为"记录触发时刻 → 轮询扫目录"：直到出现"修改时间不早于触发时刻"
                    // 的 jpeg（视为本次新图）或等待超时；超时后仍有旧图残留则取最新对兜底。
                    DateTime triggerUtc = DateTime.UtcNow;
                    var stopwatch = Stopwatch.StartNew();
                    var pair = new ImageStore.LatestPairResult();
                    while (stopwatch.ElapsedMilliseconds < FtpWaitAfterTriggerMs)
                    {
                        var candidate = ResolveLatestFtpPair(camIndex);
                        // 找到本次触发后的新图 → 直接收下（jpeg 的时间戳晚于触发时刻）
                        if (!string.IsNullOrEmpty(candidate.JpegPath)
                            && IsNewerThanTrigger(candidate.JpegPath, triggerUtc))
                        {
                            pair = candidate;
                            break;
                        }
                        // 还没等到新图：等 200ms 再扫（等相机 FTP 上传完成；后台线程不阻塞 UI）
                        Thread.Sleep(200);
                    }
                    // 兜底：等待超时仍未见"新图"，但目录里可能有旧图残留——取最新一对，
                    // 由下方按实际结果提示（有图会照常归档，无图则报"没推到图"）。
                    if (string.IsNullOrEmpty(pair.JpegPath))
                        pair = ResolveLatestFtpPair(camIndex);

                    jpeg = pair.JpegPath;
                    iv4p = pair.IvpPath;
                    if (string.IsNullOrEmpty(jpeg))
                        fetchError = I18n.T(
                            "FTP 取图目录里没有 jpeg 图片（相机已触发但未推图，请检查相机 FTP 配置/网络）",
                            "No jpeg found in the FTP image dir (camera triggered but did not upload; check camera FTP config/network)");
                    else if (_imageStore != null)
                    {
                        // V2.12.1：存图文件名 {点位}=1，目录按相机名 {相机} 层隔离（与主流程同规则），
                        // 相机名取配置 Name，空则优先 CameraId 真编号、其次"相机N"（V2.13.4）。
                        string camName = (camIndex >= 0 && camIndex < _cameraConfigs.Count
                            && !string.IsNullOrWhiteSpace(_cameraConfigs[camIndex].Name))
                            ? _cameraConfigs[camIndex].Name.Trim()
                            : ((camIndex >= 0 && camIndex < _cameraConfigs.Count
                                && _cameraConfigs[camIndex].CameraId > 0)
                                ? I18n.T($"相机{_cameraConfigs[camIndex].CameraId}", $"Cam{_cameraConfigs[camIndex].CameraId}")
                                : I18n.T($"相机{camIndex + 1}", $"Cam{camIndex + 1}"));
                        archived = _imageStore.SaveImageFilePair(jpeg, iv4p, 1, r.IsOk, _serialSnapshot, camName);
                        if (archived != null)
                        {
                        // V1.12.25：归档成功后才删 FTP 源图（删早了会把图弄丢），与主流程"处理即删"一致。
                        // 删除在后台线程执行（UI 禁 IO），方法内部吞异常，删除失败不影响本次测试。
                        ImageStore.DeleteSourceFile(jpeg, $"功能测试 {camName}");
                        ImageStore.DeleteSourceFile(iv4p, $"功能测试 {camName}");
                        }
                    }
                    else
                        fetchError = I18n.T("未提供主窗体 ImageStore（无法存图）", "No ImageStore provided (cannot save image)");
                }
                SafeInvoke(() =>
                {
                    if (r.Succeeded)
                    {
                        lblCamResult.Text = r.IsOk
                            ? I18n.T($"T2 判定：OK（{r.ResultText}）", $"T2 result: OK ({r.ResultText})")
                            : I18n.T($"T2 判定：NG（{r.ResultText}）", $"T2 result: NG ({r.ResultText})");
                        lblCamResult.ForeColor = r.IsOk ? Color.Green : Color.Red;
                        AppendLog($"← T2 判定 {(r.IsOk ? "OK" : "NG")}：{r.ResultText}"
                            + (string.IsNullOrEmpty(r.Detail) ? "" : "　" + r.Detail));
                        if (archived != null)
                        {
                            // 闪图 + 显示存档路径（主窗体保存目录下，点位 1）
                            bool shown = ShowTestImage(archived);
                            lblTestImagePath.Text = shown
                                ? I18n.T("最近存图：" + archived, "Last saved: " + archived)
                                : I18n.T("存图成功但预览加载失败：" + archived, "Saved but preview failed: " + archived);
                            lblTestImagePath.ForeColor = shown ? Color.FromArgb(46, 158, 107) : Color.Red;
                            AppendLog($"→ 已取图并存档（点位1）：{archived}"
                                + (string.IsNullOrEmpty(iv4p) ? "（无 iv4p）" : "")
                                + "，已删除 FTP 源图"
                                + (shown ? "" : "（预览图加载失败，文件可能被占用）"));
                        }
                        else
                        {
                            lblTestImagePath.Text = I18n.T("取图失败：" + (fetchError ?? "未知原因"), "Fetch failed: " + (fetchError ?? "unknown"));
                            lblTestImagePath.ForeColor = Color.Red;
                            AppendLog("← 取图失败：" + (fetchError ?? "（无图可存）"));
                        }
                    }
                    else
                    {
                        lblCamResult.Text = I18n.T("T2 失败：" + r.Detail, "T2 failed: " + r.Detail);
                        lblCamResult.ForeColor = Color.Gray;
                        AppendLog("← T2 失败：" + r.Detail);
                    }
                    FinishOp();
                });
            });
        }

        /// <summary>
        /// 取该相机 FTP 取图目录里"修改时间最新"的一对文件（V1.12.24）。
        /// 目录优先用相机配置 FtpUploadDir，为空回退全局 Image.FtpRootDir；
        /// 找不到则返回空结果（调用方自行提示）。
        /// </summary>
        private ImageStore.LatestPairResult ResolveLatestFtpPair(int cameraIndex)
        {
            if (_imageStore == null) return new ImageStore.LatestPairResult();
            if (_cameraConfigs == null || cameraIndex < 0 || cameraIndex >= _cameraConfigs.Count)
                return new ImageStore.LatestPairResult();
            string dir = _cameraConfigs[cameraIndex].FtpUploadDir;
            if (string.IsNullOrWhiteSpace(dir)) dir = _imageStore.DefaultFtpDir;
            return _imageStore.FindLatestPair(dir);
        }

        /// <summary>在右侧预览框显示一张图片（闪图）。返回是否显示成功；
        /// 图片加载失败（文件被占用/损坏）时返回 false，调用方据此提示，不再静默留白。</summary>
        private bool ShowTestImage(string path)
        {
            var img = ProductionCoordinator.LoadImageSafe(path);
            var old = picTestShot.Image;
            picTestShot.Image = null;
            old?.Dispose();
            picTestShot.Image = img;
            return img != null;
        }

        /// <summary>
        /// 判断文件是否是"本次 T2 触发之后新推的图"（V1.12.27）：
        /// 修改时间（UTC）不早于触发时刻即视为新图。文件读取失败视为"不是新图"（保守，
        /// 防把正在写入/被占用打不开的半成品图当成新图）。容差 1 秒防相机/上位机时钟微差。
        /// </summary>
        private static bool IsNewerThanTrigger(string path, DateTime triggerUtc)
        {
            try
            {
                return File.GetLastWriteTimeUtc(path) >= triggerUtc.AddSeconds(-1);
            }
            catch
            {
                return false;
            }
        }

        // ────────────── 相机程序切换（V1.12.19，基恩士侧仍在调试，供前期验证）──────────────
        // 背景：现场"一台相机拍多个点位"，每个点位对应相机里一个程序（P000/P001/P002…）。
        //   这几个按钮直接复用 KeyenceIV4Camera.SwitchProgram（PW,nnn）做切换验证；
        //   "读当前程序号"按钮复用 ReadProgramNo（PR 指令）读回当前程序号，用来确认
        //   切换是否真正生效（相机侧程序号以 P 开头三位，如 P001 → 程序号 1）。
        // 注：按钮只验证"切换程序"链路，不触发拍照；要连拍一起验证先切程序再点 T2。

        /// <summary>读当前程序号（PR）：显示 P000/P001/P002…，用于确认 PW 切换是否生效。</summary>
        private void BtnReadProgramNo_Click(object sender, EventArgs e)
        {
            var cam = SelectedCamera();
            if (cam == null) { MessageBox.Show(I18n.T("请先在相机列表选择一台相机。", "Please select a camera from the camera list first."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            SetBusy(true);
            AppendLog($"→ 相机 {cam.IpLabel} 读取当前程序号（PR）…");
            Task.Run(() =>
            {
                int no = cam.ReadProgramNo();
                SafeInvoke(() =>
                {
                    if (no >= 0)
                    {
                        lblCurrentProgram.Text = I18n.T("当前程序：", "Current program: ") + $"P{no:D3}";   // P000/P001/P002…
                        lblCurrentProgram.ForeColor = Color.Green;
                        lblCamResult.Text = I18n.T($"当前程序号 P{no:D3}（读回成功）", $"Current program P{no:D3} (read back OK)");
                        lblCamResult.ForeColor = Color.Green;
                        AppendLog($"← 当前程序号 P{no:D3}");
                    }
                    else
                    {
                        lblCurrentProgram.Text = I18n.T("当前程序：读取失败", "Current program: read failed");
                        lblCurrentProgram.ForeColor = Color.Red;
                        lblCamResult.Text = I18n.T("PR 读取失败（未连接/无响应）", "PR read failed (not connected / no response)");
                        lblCamResult.ForeColor = Color.Gray;
                        AppendLog("← 读取当前程序号失败（未连接或通讯异常）");
                    }
                    FinishOp();
                });
            });
        }

        /// <summary>切换到相机程序 P001（发 PW,001）。成功则顺带读回确认。</summary>
        private void BtnSwProg1_Click(object sender, EventArgs e)
        {
            SwitchCameraProgram(1, "P001");
        }

        /// <summary>切换到相机程序 P002（发 PW,002）。成功则顺带读回确认。</summary>
        private void BtnSwProg2_Click(object sender, EventArgs e)
        {
            SwitchCameraProgram(2, "P002");
        }

        /// <summary>通用"切相机程序"：发 PW,nnn 并读回当前程序号做确认（V1.12.19）。
        /// 后台线程执行，完成后 SafeInvoke 回 UI 显示结果。</summary>
        /// <param name="programNo">目标程序号（0~127，越界自动夹取）</param>
        /// <param name="display">界面显示名（如 "P001"），仅用于日志/结果文案</param>
        private void SwitchCameraProgram(int programNo, string display)
        {
            var cam = SelectedCamera();
            if (cam == null) { MessageBox.Show(I18n.T("请先在相机列表选择一台相机。", "Please select a camera from the camera list first."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            SetBusy(true);
            AppendLog($"→ 相机 {cam.IpLabel} 切换程序 → {display}（PW,{programNo:D3}）…");
            Task.Run(() =>
            {
                bool ok = cam.SwitchProgram(programNo);
                if (ok)
                {
                    // 切成功再读回确认（基恩士侧可能还需几毫秒，直接读；失败不阻断主结果）
                    int no = cam.ReadProgramNo();
                    SafeInvoke(() =>
                    {
                        lblCurrentProgram.Text = no >= 0 ? I18n.T("当前程序：", "Current program: ") + $"P{no:D3}" : I18n.T("当前程序：P???", "Current program: P???");
                        lblCurrentProgram.ForeColor = ok ? Color.Green : Color.Red;
                        lblCamResult.Text = ok
                            ? I18n.T($"已切到 {display}（PW,{programNo:D3} 成功）", $"Switched to {display} (PW,{programNo:D3} OK)")
                            : I18n.T($"切换 {display} 失败", $"Switch {display} failed");
                        lblCamResult.ForeColor = ok ? Color.Green : Color.Red;
                        AppendLog($"← 切换 {display} 成功" + (no >= 0 ? $"，读回当前程序 P{no:D3}" : "（读回超时，可点'读当前程序号'确认）"));
                        FinishOp();
                    });
                }
                else
                {
                    SafeInvoke(() =>
                    {
                        lblCurrentProgram.Text = I18n.T("当前程序：切换失败", "Current program: switch failed");
                        lblCurrentProgram.ForeColor = Color.Red;
                        lblCamResult.Text = I18n.T($"切换 {display} 失败（PW 无响应/相机报错）", $"Switch {display} failed (PW no response / camera error)");
                        lblCamResult.ForeColor = Color.Red;
                        AppendLog($"← 切换 {display} 失败（未连接或相机返回 ER）");
                        FinishOp();
                    });
                }
            });
        }

        // ────────────── PLC 操作（全部后台线程；V1.12.11 起从站模式，V2.7 三拍握手）────────────────
        // 【角色反转】PLC(汇川)做主站、上位机做从站。下列 _plc 调用底层已改为读写上位机自己
        //   DataStore 寄存器区（不连远端 PLC）：读请求（协议 40001~40003=索引 1~3）=读 PLC 写入
        //   自己区的值；写结果/型号（协议 40004~40011=索引 4~11）=写自己区供 PLC 主站来读。
        //   功能测试这里验证"从站数据存储读写正常 + PLC 主站能读到/写入"（三拍握手：请求→结果→复位）。

        /// <summary>读扫码请求（V2.7，读 40001）：显示 PLC 主站是否请求扫码（1=请求，0=无）。</summary>
        private void BtnReadScanReq_Click(object sender, EventArgs e)
        {
            if (!EnsurePlc()) return;
            SetBusy(true);
            AppendLog("→ 读扫码请求（40001）…");
            Task.Run(() =>
            {
                bool ok = _plc.ReadScanRequest(out bool requested);
                SafeInvoke(() =>
                {
                    lblMoveVal.Text = ok ? (requested ? I18n.T("扫码请求=1", "Scan request=1") : I18n.T("扫码请求=0", "Scan request=0")) : I18n.T("读取失败", "Read failed");
                    lblMoveVal.ForeColor = ok ? (requested ? Color.Green : Color.Gray) : Color.Red;
                    AppendLog(ok ? $"← 扫码请求 = {(requested ? 1 : 0)}" : "← 读扫码请求失败");
                    FinishOp();
                });
            });
        }

        /// <summary>读相机请求（V2.12.6 起每台相机一路通道）：遍历相机表读各相机请求寄存器，显示各自点位（0=无请求）。</summary>
        private void BtnReadCamReq_Click(object sender, EventArgs e)
        {
            if (!EnsurePlc()) return;
            if (_cameraConfigs.Count == 0)
            {
                MessageBox.Show(I18n.T("当前没有相机配置，无法读取相机请求。", "No camera configuration, cannot read camera requests."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetBusy(true);
            int n = _cameraConfigs.Count;
            AppendLog($"→ 读相机请求（{n} 台相机）…");
            Task.Run(() =>
            {
                var labels = new List<string>();
                bool anyOk = false;
                bool allOk = true;
                for (int i = 0; i < n; i++)
                {
                    bool ok = _plc.ReadCameraRequest(_cameraConfigs[i], out int station);
                    if (ok) anyOk = true; else allOk = false;
                    string name = string.IsNullOrWhiteSpace(_cameraConfigs[i]?.Name)
                        ? ((_cameraConfigs[i] != null && _cameraConfigs[i].CameraId > 0)
                            ? I18n.T($"相机{_cameraConfigs[i].CameraId}", $"Cam{_cameraConfigs[i].CameraId}")
                            : I18n.T($"相机{i + 1}", $"Cam{i + 1}"))
                        : _cameraConfigs[i].Name.Trim();
                    labels.Add($"{name}={station}");
                }
                string joined = string.Join("  ", labels);
                bool anyActive = false;
                foreach (var s in labels)
                    if (!s.EndsWith("=0")) { anyActive = true; break; }
                SafeInvoke(() =>
                {
                    if (allOk)
                    {
                        lblMoveVal.Text = joined;
                        lblMoveVal.ForeColor = anyActive ? Color.Green : Color.Gray;
                    }
                    else
                    {
                        lblMoveVal.Text = I18n.T("读取失败", "Read failed");
                        lblMoveVal.ForeColor = Color.Red;
                    }
                    AppendLog(allOk && anyOk ? $"← 相机请求：{joined}" : "← 读相机请求失败");
                    FinishOp();
                });
            });
        }

        /// <summary>写产品型号（V2.14.13，写 40007=型号序号 + 40008~40012=型号 ASCII）：把 txtModel
        /// 内容（≤10 字符）写入型号区供 PLC 主站读取；序号按 plc.modelIndexes 映射自动带出（默认
        /// Z121-A/B/C=1、U171-A=2，型号没配序号写 0）。</summary>
        private void BtnWriteModel_Click(object sender, EventArgs e)
        {
            if (!EnsurePlc()) return;
            SetBusy(true);
            string model = txtModel.Text.Trim();
            AppendLog($"→ 写产品型号 [{model}]（40007=序号 + 40008~40012=型号 ASCII）…");
            Task.Run(() =>
            {
                bool ok = _plc.WriteProductModel(model);
                SafeInvoke(() =>
                {
                    AppendLog(ok ? "← 型号与序号已写入" : "← 型号写入失败（从站未就绪）");
                    FinishOp();
                });
            });
        }

        /// <summary>写扫码结果（V2.7，写 40004）：0=复位 / 1=OK / 2=NG。三个按钮共用 WriteScanRes。</summary>
        private void BtnResScan0_Click(object sender, EventArgs e) => WriteScanRes(0);
        private void BtnResScan1_Click(object sender, EventArgs e) => WriteScanRes(1);
        private void BtnResScan2_Click(object sender, EventArgs e) => WriteScanRes(2);

        /// <summary>写扫码结果公共流程。</summary>
        private void WriteScanRes(int code)
        {
            if (!EnsurePlc()) return;
            SetBusy(true);
            AppendLog($"→ 写扫码结果 = {code}（40004）…");
            Task.Run(() =>
            {
                _plc.WriteScanResult(code);
                SafeInvoke(() =>
                {
                    AppendLog($"← 已写扫码结果 {code}（{(code == 0 ? "复位" : code == 1 ? "OK" : "NG")}）");
                    FinishOp();
                });
            });
        }

        /// <summary>写相机结果 = 1（OK，V2.12.6 起写所有相机通道的结果寄存器）。</summary>
        private void BtnResCamUp_Click(object sender, EventArgs e) => WriteCamRes(1);

        /// <summary>写相机结果 = 2（NG）。</summary>
        private void BtnResCamDown_Click(object sender, EventArgs e) => WriteCamRes(2);

        /// <summary>相机结果复位 = 0（所有相机通道）。</summary>
        private void BtnResCamReset_Click(object sender, EventArgs e) => WriteCamRes(0);

        /// <summary>写相机结果公共流程（V2.12.6 起多相机）：遍历相机表，每台相机写各自结果通道。
        /// code：0=复位 / 1=OK / 2=NG。地址来自相机配置 PlcResultAddress（V2.13.4 起显式配置，
        /// 0=未配置则跳过该台）。</summary>
        private void WriteCamRes(int code)
        {
            if (!EnsurePlc()) return;
            if (_cameraConfigs.Count == 0)
            {
                MessageBox.Show(I18n.T("当前没有相机配置，无法写相机结果。", "No camera configuration, cannot write camera results."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetBusy(true);
            int n = _cameraConfigs.Count;
            AppendLog($"→ 写相机结果 = {code}（{n} 台相机）…");
            Task.Run(() =>
            {
                for (int i = 0; i < n; i++)
                    _plc.WriteCameraResult(_cameraConfigs[i], code);
                SafeInvoke(() =>
                {
                    AppendLog($"← 已写相机结果 {code}（{(code == 0 ? "复位" : code == 1 ? "OK" : "NG")}，全部 {n} 台）");
                    FinishOp();
                });
            });
        }

        /// <summary>
        /// 解析协议偏移量（txtOffset）：返回 0~65535 的合法值；非法输入弹提示并返回 false。
        /// 实际读写地址 = 界面输入地址 + 偏移量（用于某些协议地址与 D 地址不一致的换算）。
        /// </summary>
        private bool TryParseOffset(out int offset)
        {
            offset = 0;
            string text = txtOffset.Text.Trim();
            if (string.IsNullOrEmpty(text)) return true; // 空=0，允许
            if (!int.TryParse(text, out offset) || offset < 0 || offset > 65535)
            {
                MessageBox.Show(I18n.T("协议偏移量需为 0~65535 的整数。", "Offset must be an integer 0~65535."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        /// <summary>
        /// 把界面输入地址（D 地址）+ 协议偏移量换算为实际读写地址。
        /// 地址越界（>65535）弹提示返回 false。
        /// </summary>
        private bool TryResolveAddress(string input, out ushort actualAddress)
        {
            actualAddress = 0;
            int offset;
            if (!TryParseOffset(out offset)) return false;

            int addr;
            if (!int.TryParse(input.Trim(), out addr) || addr < 0)
            {
                MessageBox.Show(I18n.T("D 地址需为 0~65535 的整数。", "D address must be an integer 0~65535."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            long combined = (long)addr + offset; // 用 long 防 int 溢出
            if (combined < 0 || combined > 65535)
            {
                MessageBox.Show(I18n.T($"实际地址（{addr} + {offset}）超出 0~65535 范围。", $"Actual address ({addr} + {offset}) is out of range 0~65535."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            actualAddress = (ushort)combined;
            return true;
        }

        /// <summary>通用读任意 D 地址寄存器（读地址 + 协议偏移量 → 实际地址，ReadRegister）。</summary>
        private void BtnReadReg_Click(object sender, EventArgs e)
        {
            if (!EnsurePlc()) return;
            ushort actual;
            if (!TryResolveAddress(txtReadAddr.Text, out actual)) return;

            SetBusy(true);
            AppendLog($"→ 读 D{txtReadAddr.Text.Trim()}（+偏移={txtOffset.Text.Trim()}=实际D{actual}）…");
            Task.Run(() =>
            {
                ushort value;
                bool ok = _plc.ReadRegister(actual, out value);
                SafeInvoke(() =>
                {
                    txtReadVal.Text = ok ? value.ToString() : I18n.T("通讯失败", "Comm failed");
                    AppendLog(ok ? $"← D{actual} = {value}" : $"← 读 D{actual} 失败");
                    FinishOp();
                });
            });
        }

        /// <summary>通用写任意 D 地址寄存器（写地址 + 协议偏移量 → 实际地址，WriteRegister）。</summary>
        private void BtnWriteReg_Click(object sender, EventArgs e)
        {
            if (!EnsurePlc()) return;
            ushort actual;
            if (!TryResolveAddress(txtWriteAddr.Text, out actual)) return;
            ushort value;
            if (!ushort.TryParse(txtWriteVal.Text.Trim(), out value))
            {
                MessageBox.Show(I18n.T("写值需为 0~65535 的整数。", "Write value must be an integer 0~65535."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            AppendLog($"→ 写 D{txtWriteAddr.Text.Trim()}（+偏移={txtOffset.Text.Trim()}=实际D{actual}）= {value} …");
            Task.Run(() =>
            {
                bool ok = _plc.WriteRegister(actual, value);
                SafeInvoke(() =>
                {
                    AppendLog(ok ? $"← 已写 D{actual} = {value}" : $"← 写 D{actual} 失败");
                    FinishOp();
                });
            });
        }

        /// <summary>PLC 服务存在性检查：为 null 时提示并返回 false。</summary>
        private bool EnsurePlc()
        {
            if (_plc == null)
            {
                MessageBox.Show(I18n.T("未提供 PLC 服务实例。", "No PLC service instance available."), Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        /// <summary>
        /// V2.15.0 国际化：按当前语言刷新本窗体全部静态界面文字。
        /// 在构造函数末尾调用（模态对话框打开瞬间按当前语言初始化；模态期间语言不会变化）。
        /// 状态标签/结果标签由运行时方法（RefreshStates/各按钮回调）随时覆盖，这里只管初始文案。
        /// 日志框（txtLog）内容保持中文（日志保留中文约定，供工程师排查）。
        /// </summary>
        private void ApplyLanguage()
        {
            this.Text = I18n.T("开发者模式", "Developer Mode");
            // ───── V2.18.6 分页标题 ─────
            tabHmi.Text = I18n.T("汇川 PLC / 设备", "Inovance PLC / Devices");
            tabS7.Text = I18n.T("西门子 PLC（MES 中转）", "Siemens PLC (MES Relay)");
            // ───── 账号管理区（V2.15.10；V2.18.16 数据源改统一账号表 Users.ini）─────
            grpAccount.Text = I18n.T("账号管理", "Account Management");
            lblAccTip.Text = I18n.T("选中账号:", "Selected account:");
            lblAccAccount.Text = I18n.T("（未选中）", "(not selected)");
            lblNewPwd.Text = I18n.T("新密码:", "New password:");
            lblNewPwd2.Text = I18n.T("确认密码:", "Confirm:");
            btnChangePwd.Text = I18n.T("修改密码", "Change Password");
            colAccUser.HeaderText = I18n.T("账号", "Account");
            colAccRole.HeaderText = I18n.T("角色", "Role");
            colAccEnabled.HeaderText = I18n.T("类型", "Type");
            colAccPwd.HeaderText = I18n.T("密码", "Password");
            grpCamera.Text = I18n.T("相机测试", "Camera Test");
            btnTrigger.Text = I18n.T("仅触发拍照 T1", "Trigger T1");
            btnTriggerRead.Text = I18n.T("触发+判定T2（取图存图）", "Trigger+Result T2");
            lblCamResult.Text = I18n.T("（尚未操作相机）", "(Not operated yet)");
            btnReadProgramNo.Text = I18n.T("读当前程序号", "Read Program No.");
            lblCurrentProgram.Text = I18n.T("当前程序：?", "Current program: ?");
            btnSwProg1.Text = I18n.T("切换程序 → P001", "Switch → P001");
            btnSwProg2.Text = I18n.T("切换程序 → P002", "Switch → P002");
            lblTestImagePath.Text = I18n.T("（最近未测试存图）", "(No test image yet)");
            grpScanner.Text = I18n.T("扫码枪测试", "Scanner Test");
            lblScannerCode.Text = I18n.T("（尚未读到条码）", "(No code received yet)");
            lblScannerHint.Text = I18n.T(
                "把条码放到扫码枪下读，读到会实时显示（共用连接）",
                "Place a code under the scanner; it shows here in real time (shared connection)");
            btnScannerTrigger.Text = I18n.T("发送触发指令", "Send Trigger");
            btnShowScannerFail.Text = I18n.T("显示扫码枪异常弹窗", "Scanner Error Dialog");
            grpPlc.Text = I18n.T("PLC 测试", "PLC Test");
            lblOffset.Text = I18n.T("协议偏移量:", "Offset:");
            lblOffsetTip.Text = I18n.T(
                "实际D地址 = 输入地址 + 偏移量（默认0按D地址读写）",
                "Actual D address = input + offset (0 = read/write by D address)");
            lblReadAddrTip.Text = I18n.T("读地址测试:", "Read addr test:");
            btnReadReg.Text = I18n.T("读 取", "Read");
            lblReadValTip.Text = I18n.T("→ 读到的值:", "→ Value:");
            lblWriteValTip.Text = I18n.T("写地址测试:", "Write addr test:");
            btnWriteReg.Text = I18n.T("写 入", "Write");
            btnReadScanReq.Text = I18n.T("读扫码请求", "Read Scan Req");
            btnReadCamReq.Text = I18n.T("读相机请求", "Read Cam Req");
            btnWriteModel.Text = I18n.T("写产品型号", "Write Model");
            btnResScan0.Text = I18n.T("扫码结果 = 0", "Scan Res = 0");
            btnResScan1.Text = I18n.T("扫码OK = 1", "Scan OK = 1");
            btnResScan2.Text = I18n.T("扫码NG = 2", "Scan NG = 2");
            btnResCamUp.Text = I18n.T("相机OK = 1", "Cam OK = 1");
            btnResCamDown.Text = I18n.T("相机NG = 2", "Cam NG = 2");
            btnResCamReset.Text = I18n.T("相机复位 = 0", "Cam Reset = 0");
            grpLog.Text = I18n.T("操作日志", "Operation Log");

            // ───── V2.18.6 西门子 PLC 测试页 ─────
            grpS7Status.Text = I18n.T(
                "S7-300 连接（与正式生产共用同一服务实例，不新建连接）",
                "S7-300 Connection (shared with production, no new connection)");
            btnS7Connect.Text = I18n.T("立即连接/重连", "Connect / Reconnect");
            chkS7Suspend.Text = I18n.T(
                "暂停后台自动写入（测试期间手发信号不被业务数据覆盖）",
                "Pause background writes (keep test signals from being overwritten)");
            grpS7Signals.Text = I18n.T(
                "预置信号（指南 4.2 点表；写入值：布尔填 1/0，Result 填 1=OK/2=NG，Barcord 填条码文本）",
                "Preset signals (guide 4.2; value: bool 1/0, Result 1=OK/2=NG, Barcord text)");
            colS7Name.HeaderText = I18n.T("信号", "Signal");
            colS7MesName.HeaderText = I18n.T("MES 名称", "MES name");
            colS7Offset.HeaderText = I18n.T("DBB 偏移", "DBB offset");
            colS7Length.HeaderText = I18n.T("长度", "Len");
            colS7Kind.HeaderText = I18n.T("类型", "Type");
            colS7Value.HeaderText = I18n.T("当前值（读回）", "Value (read back)");
            colS7Input.HeaderText = I18n.T("写入值", "Write value");
            colS7ReadBtn.HeaderText = I18n.T("读取", "Read");
            colS7ReadBtn.Text = I18n.T("读取", "Read");
            colS7WriteBtn.HeaderText = I18n.T("发送", "Send");
            colS7WriteBtn.Text = I18n.T("发送", "Send");
            btnS7ReadAll.Text = I18n.T("读取全部信号", "Read All");
            lblS7SignalsTip.Text = I18n.T(
                "提示：MES_heartbeat / Read_compl 由 MES 侧写，这里只读取观察，避免两边同时写打架",
                "Note: MES_heartbeat / Read_compl are written by MES; read them here to avoid write conflicts");
            grpS7Heartbeat.Text = I18n.T(
                "心跳测试（持续翻转法：每秒翻转 PLC_heartbeat，MES 侧看是否同步变化）",
                "Heartbeat test (toggle PLC_heartbeat every second; watch it change on MES)");
            btnS7Heartbeat.Text = _s7HeartbeatOn
                ? I18n.T("停止心跳翻转", "Stop heartbeat toggle")
                : I18n.T("开始心跳翻转（1 秒）", "Start heartbeat toggle (1s)");
            lblS7HeartbeatState.Text = _s7HeartbeatOn
                ? I18n.T("当前：运行中", "Current: running")
                : I18n.T("当前：未运行（0）", "Current: stopped (0)");
            lblS7HeartbeatTip.Text = I18n.T(
                "说明：开始后自动暂停后台写入，停止时清零；MES 点位地址不对时翻转会看不到变化",
                "Note: background writes pause automatically; value is cleared on stop; no change means wrong MES address");
            grpS7Manual.Text = I18n.T("手动地址（任意 DBB 偏移，字节按十六进制）", "Manual address (any DBB offset, hex bytes)");
            lblS7ManualOffset.Text = I18n.T("偏移:", "Offset:");
            lblS7ManualHex.Text = I18n.T("字节(hex):", "Bytes (hex):");
            btnS7ManualWrite.Text = I18n.T("写 入", "Write");
            btnS7ManualRead.Text = I18n.T("读 取", "Read");
            lblS7ManualResult.Text = I18n.T("（尚未操作）", "(Not operated yet)");
            grpS7Help.Text = I18n.T("联调要点（现场排查必读）", "Field notes");
            lblS7Help.Text = I18n.T(
                "• 4 个布尔共享 DBB4200 的 D4200.0~.3：本页按位写（只改自己那一位），不会覆盖 MES 的位。\r\n"
                + "• Barcord = BYTE[18] 纯 ASCII @DBB4204~4221（无 S7 String 头，第 1 字节即首字符，不足补 0）。\r\n"
                + "• Result = REAL 4 字节大端 @DBB4224~4227：OK=1.0（3F 80 00 00）、NG=2.0（40 00 00 00）、未出=0.0（全 0）。\r\n"
                + "• 地址已实测为字节偏移（D4200 = DBB4200），不是字索引 8400；Barcord 与 Result 零重叠（4204+18=4222 ≤ 4224）。\r\n"
                + "• MES_heartbeat / Read_compl 是 MES 写的位，只读取观察；本页写它们只用于验证地址语义，验证完请清零。",
                "• The four booleans share DBB4200 (D4200.0~.3); this page writes single bits and never overwrites MES bits.\r\n"
                + "• Barcord = BYTE[18] plain ASCII at DBB4204~4221 (no S7 String header; first byte is the first character, zero-padded).\r\n"
                + "• Result = REAL 4-byte big-endian at DBB4224~4227: OK=1.0 (3F 80 00 00), NG=2.0 (40 00 00 00), none=0.0 (all zero).\r\n"
                + "• Addressing is byte offset (D4200 = DBB4200), not word index 8400; Barcord and Result do not overlap (4204+18=4222 <= 4224).\r\n"
                + "• MES_heartbeat / Read_compl are written by MES; only read them unless verifying address semantics, then clear.");
            RefreshStates(); // 状态标签按当前语言刷新（初始文案也随语言走）
        }

        /// <summary>
        /// 主题上色（V2.16.2 深色模式）：打开瞬间按当前主题全量上色。
        /// 状态标签的绿/红/灰是通讯状态语义色，由 AppTheme 自动保留，不会被洗掉。
        /// 模态期间主题不变，无需订阅 ThemeChanged 事件。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);
        }
    }
}