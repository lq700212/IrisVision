using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// DeveloperModeForm 的 Visual Studio 窗体设计器分部文件（自动生成风格，可手动维护）。
    ///
    /// 布局说明（V2.18.6 起改为 TabControl 分页，日志区固定在窗底、两页共享）：
    ///   ┌ 顶部 TabControl ─────────────────────────────────────────┐
    ///   │ [汇川 PLC / 设备] │ [西门子 PLC（MES 中转）]              │
    ///   ├──────────────────────────────────────────────────────────┤
    ///   │ 页1：grpAccount（账号管理）/ grpCamera / grpScanner / grpPlc │
    ///   │ 页2：grpS7Status / grpS7Signals / grpS7Heartbeat /          │
    ///   │      grpS7Manual / grpS7Help                                │
    ///   └──────────────────────────────────────────────────────────┘
    ///   ┌ grpLog（操作日志，固定在窗底，切页不消失）────────────────┐
    ///   └──────────────────────────────────────────────────────────┘
    /// 详细 ASCII 布局图见 DeveloperModeForm.cs 类注释，本文件负责控件外观与坐标。
    /// 控件命名遵循匈牙利前缀：cmb=ComboBox / lbl=Label / btn=Button / txt=TextBox。
    ///
    /// 【垂直居中对齐约定】PLC 区每行由按钮（高34）、文本框（高25）、标签（高19）混排，
    /// 均按"行中心线"对齐：btn 直接定位在行顶，txt 顶=行顶+4，lbl 顶=行顶+7（差值
    /// (34-25)/2≈4、(34-19)/2≈7），保证一行内各控件上下视觉居中。
    /// 【页1 为什么 AutoScroll】保留原有五区坐标不变（老用户习惯），页高略小于内容总高时
    /// 自然出竖向滚动条，而不是压缩控件/裁掉 PLC 区底部按钮。
    /// </summary>
    partial class DeveloperModeForm
    {
        private System.ComponentModel.IContainer components = null;

        /// <summary>清理正在使用的资源。</summary>
        /// <param name="disposing">为 true 时释放托管资源；为 false 时只释放非托管资源。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows 窗体设计器生成的代码

        /// <summary>设计器支持所需的方法 - 不要修改此方法的内容，使用代码编辑器修改此方法的内容。</summary>
        private void InitializeComponent()
        {
            this.grpAccount = new System.Windows.Forms.GroupBox();
            this.lblAccAccount = new System.Windows.Forms.Label();
            this.lblAccTip = new System.Windows.Forms.Label();
            this.btnChangePwd = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.txtNewPwd2 = new System.Windows.Forms.TextBox();
            this.txtNewPwd = new System.Windows.Forms.TextBox();
            this.lblNewPwd2 = new System.Windows.Forms.Label();
            this.lblNewPwd = new System.Windows.Forms.Label();
            this.dgvAccounts = new System.Windows.Forms.DataGridView();
            this.colAccUser = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colAccRole = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colAccEnabled = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colAccPwd = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.grpCamera = new System.Windows.Forms.GroupBox();
            this.lblCamResult = new System.Windows.Forms.Label();
            this.btnTriggerRead = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnTrigger = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblCamState = new System.Windows.Forms.Label();
            this.cmbCamera = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.btnSwProg2 = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnSwProg1 = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblCurrentProgram = new System.Windows.Forms.Label();
            this.btnReadProgramNo = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.picTestShot = new System.Windows.Forms.PictureBox();
            this.lblTestImagePath = new System.Windows.Forms.Label();
            this.grpScanner = new System.Windows.Forms.GroupBox();
            this.btnScannerTrigger = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnShowScannerFail = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblScannerCode = new System.Windows.Forms.Label();
            this.lblScannerHint = new System.Windows.Forms.Label();
            this.lblScannerState = new System.Windows.Forms.Label();
            this.cmbScanner = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.grpPlc = new System.Windows.Forms.GroupBox();
            this.lblOffsetTip = new System.Windows.Forms.Label();
            this.txtOffset = new System.Windows.Forms.TextBox();
            this.lblOffset = new System.Windows.Forms.Label();
            this.lblReadValTip = new System.Windows.Forms.Label();
            this.txtReadVal = new System.Windows.Forms.TextBox();
            this.btnReadReg = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblReadAddrTip = new System.Windows.Forms.Label();
            this.txtReadAddr = new System.Windows.Forms.TextBox();
            this.lblWriteValTip = new System.Windows.Forms.Label();
            this.txtWriteVal = new System.Windows.Forms.TextBox();
            this.btnWriteReg = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.txtWriteAddr = new System.Windows.Forms.TextBox();
            this.btnResCamReset = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnResCamDown = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnResCamUp = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnResScan2 = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnResScan1 = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnResScan0 = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.txtModel = new System.Windows.Forms.TextBox();
            this.btnWriteModel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblMoveVal = new System.Windows.Forms.Label();
            this.btnReadCamReq = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnReadScanReq = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblPlcState = new System.Windows.Forms.Label();
            this.grpLog = new System.Windows.Forms.GroupBox();
            this.txtLog = new System.Windows.Forms.TextBox();
            // ── V2.18.6 分页容器与"西门子 PLC（MES 中转）"测试页控件 ──
            this.tabMain = new System.Windows.Forms.TabControl();
            this.tabHmi = new System.Windows.Forms.TabPage();
            this.tabS7 = new System.Windows.Forms.TabPage();
            this.grpS7Status = new System.Windows.Forms.GroupBox();
            this.lblS7State = new System.Windows.Forms.Label();
            this.btnS7Connect = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.chkS7Suspend = new System.Windows.Forms.CheckBox();
            this.lblS7Config = new System.Windows.Forms.Label();
            this.grpS7Signals = new System.Windows.Forms.GroupBox();
            this.dgvS7Signals = new System.Windows.Forms.DataGridView();
            this.colS7Name = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7MesName = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7Offset = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7Length = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7Kind = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7Value = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7Input = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colS7ReadBtn = new System.Windows.Forms.DataGridViewButtonColumn();
            this.colS7WriteBtn = new System.Windows.Forms.DataGridViewButtonColumn();
            this.btnS7ReadAll = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblS7SignalsTip = new System.Windows.Forms.Label();
            this.grpS7Heartbeat = new System.Windows.Forms.GroupBox();
            this.btnS7Heartbeat = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblS7HeartbeatState = new System.Windows.Forms.Label();
            this.lblS7HeartbeatTip = new System.Windows.Forms.Label();
            this.grpS7Manual = new System.Windows.Forms.GroupBox();
            this.lblS7ManualOffset = new System.Windows.Forms.Label();
            this.txtS7ManualOffset = new System.Windows.Forms.TextBox();
            this.lblS7ManualHex = new System.Windows.Forms.Label();
            this.txtS7ManualHex = new System.Windows.Forms.TextBox();
            this.btnS7ManualWrite = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnS7ManualRead = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblS7ManualResult = new System.Windows.Forms.Label();
            this.grpS7Help = new System.Windows.Forms.GroupBox();
            this.lblS7Help = new System.Windows.Forms.Label();
            this.grpAccount.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.dgvAccounts)).BeginInit();
            this.grpCamera.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.picTestShot)).BeginInit();
            this.grpScanner.SuspendLayout();
            this.grpPlc.SuspendLayout();
            this.grpLog.SuspendLayout();
            this.tabMain.SuspendLayout();
            this.tabHmi.SuspendLayout();
            this.tabS7.SuspendLayout();
            this.grpS7Status.SuspendLayout();
            this.grpS7Signals.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.dgvS7Signals)).BeginInit();
            this.grpS7Heartbeat.SuspendLayout();
            this.grpS7Manual.SuspendLayout();
            this.grpS7Help.SuspendLayout();
            this.SuspendLayout();
            // 
            // grpAccount
            // 
            this.grpAccount.Controls.Add(this.lblAccAccount);
            this.grpAccount.Controls.Add(this.lblAccTip);
            this.grpAccount.Controls.Add(this.btnChangePwd);
            this.grpAccount.Controls.Add(this.txtNewPwd2);
            this.grpAccount.Controls.Add(this.txtNewPwd);
            this.grpAccount.Controls.Add(this.lblNewPwd2);
            this.grpAccount.Controls.Add(this.lblNewPwd);
            this.grpAccount.Controls.Add(this.dgvAccounts);
            this.grpAccount.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpAccount.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpAccount.Location = new System.Drawing.Point(8, 12);
            this.grpAccount.Name = "grpAccount";
            this.grpAccount.Size = new System.Drawing.Size(768, 228);
            this.grpAccount.TabIndex = 10;
            this.grpAccount.TabStop = false;
            this.grpAccount.Text = "账号管理";
            // 
            // lblAccAccount
            // 
            this.lblAccAccount.AutoSize = true;
            this.lblAccAccount.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.lblAccAccount.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(39)))), ((int)(((byte)(174)))), ((int)(((byte)(96)))));
            this.lblAccAccount.Location = new System.Drawing.Point(110, 196);
            this.lblAccAccount.Name = "lblAccAccount";
            this.lblAccAccount.Size = new System.Drawing.Size(79, 19);
            this.lblAccAccount.TabIndex = 2;
            this.lblAccAccount.Text = "（未选中）";
            // 
            // lblAccTip
            // 
            this.lblAccTip.AutoSize = true;
            this.lblAccTip.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblAccTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblAccTip.Location = new System.Drawing.Point(24, 196);
            this.lblAccTip.Name = "lblAccTip";
            this.lblAccTip.Size = new System.Drawing.Size(68, 20);
            this.lblAccTip.TabIndex = 1;
            this.lblAccTip.Text = "选中账号:";
            // 
            // btnChangePwd
            // 
            this.btnChangePwd.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnChangePwd.FlatAppearance.BorderSize = 0;
            this.btnChangePwd.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnChangePwd.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnChangePwd.ForeColor = System.Drawing.Color.White;
            this.btnChangePwd.Location = new System.Drawing.Point(634, 190);
            this.btnChangePwd.Name = "btnChangePwd";
            this.btnChangePwd.Size = new System.Drawing.Size(118, 32);
            this.btnChangePwd.TabIndex = 7;
            this.btnChangePwd.Text = "修改密码";
            this.btnChangePwd.UseVisualStyleBackColor = false;
            this.btnChangePwd.Click += new System.EventHandler(this.BtnChangePwd_Click);
            // 
            // txtNewPwd2
            // 
            this.txtNewPwd2.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtNewPwd2.Location = new System.Drawing.Point(520, 193);
            this.txtNewPwd2.Name = "txtNewPwd2";
            this.txtNewPwd2.PasswordChar = '●';
            this.txtNewPwd2.Size = new System.Drawing.Size(100, 25);
            this.txtNewPwd2.TabIndex = 6;
            // 
            // txtNewPwd
            // 
            this.txtNewPwd.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtNewPwd.Location = new System.Drawing.Point(315, 193);
            this.txtNewPwd.Name = "txtNewPwd";
            this.txtNewPwd.PasswordChar = '●';
            this.txtNewPwd.Size = new System.Drawing.Size(110, 25);
            this.txtNewPwd.TabIndex = 4;
            // 
            // lblNewPwd2
            // 
            this.lblNewPwd2.AutoSize = true;
            this.lblNewPwd2.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblNewPwd2.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblNewPwd2.Location = new System.Drawing.Point(440, 196);
            this.lblNewPwd2.Name = "lblNewPwd2";
            this.lblNewPwd2.Size = new System.Drawing.Size(68, 20);
            this.lblNewPwd2.TabIndex = 5;
            this.lblNewPwd2.Text = "确认密码:";
            // 
            // lblNewPwd
            // 
            this.lblNewPwd.AutoSize = true;
            this.lblNewPwd.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblNewPwd.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblNewPwd.Location = new System.Drawing.Point(235, 196);
            this.lblNewPwd.Name = "lblNewPwd";
            this.lblNewPwd.Size = new System.Drawing.Size(54, 20);
            this.lblNewPwd.TabIndex = 3;
            this.lblNewPwd.Text = "新密码:";
            // 
            // dgvAccounts
            // 
            this.dgvAccounts.AllowUserToAddRows = false;
            this.dgvAccounts.AllowUserToDeleteRows = false;
            this.dgvAccounts.AllowUserToResizeRows = false;
            this.dgvAccounts.BackgroundColor = System.Drawing.Color.White;
            // 【V2.18.46】列宽自适应（Fill）：账号表是固定 4 列的小表，不需要横向滚动。
            // 【为什么必须改】DataGridView 的**列宽是像素值、不随 Control.Scale 缩放**
            // （WinForms 只缩放控件本身，列宽是纯数据）；本窗 UiLayout.FitDialog 在
            // 1366×768 工控机上会缩到 0.8 倍，表格控件变窄（736→589）而 4 列总宽仍是
            // 720 → 立刻出现横向滚动条，还吃掉一行高度（截图上第二个账号被滚动条切一半）。
            // Fill 档按 FillWeight 比例分配可用宽度，任何缩放档都不会溢出。
            this.dgvAccounts.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.Fill;
            this.dgvAccounts.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.dgvAccounts.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.colAccUser,
            this.colAccRole,
            this.colAccEnabled,
            this.colAccPwd});
            this.dgvAccounts.Location = new System.Drawing.Point(16, 34);
            this.dgvAccounts.MultiSelect = false;
            this.dgvAccounts.Name = "dgvAccounts";
            this.dgvAccounts.ReadOnly = true;
            this.dgvAccounts.RowHeadersVisible = false;
            this.dgvAccounts.RowTemplate.Height = 23;
            this.dgvAccounts.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            // 【V2.18.46】高度 78 → 150：内置三个账号（admin / dev / operator）原本只能
            // 看到 2 行，第三个要靠滚轮翻，操作员会误以为"账号丢了"。加高后一屏可见 5 行，
            // 只加了本组高度、其余分组整体下移 72px（tabHmi.AutoScroll 兜底，不影响小屏）。
            this.dgvAccounts.Size = new System.Drawing.Size(736, 150);
            this.dgvAccounts.TabIndex = 0;
            // 
            // colAccUser
            // 
            this.colAccUser.HeaderText = "账号";
            this.colAccUser.Name = "colAccUser";
            this.colAccUser.ReadOnly = true;
            this.colAccUser.Width = 180;
            this.colAccUser.FillWeight = 32F;
            this.colAccUser.MinimumWidth = 70;
            // 
            // colAccRole
            // 
            this.colAccRole.HeaderText = "角色";
            this.colAccRole.Name = "colAccRole";
            this.colAccRole.ReadOnly = true;
            this.colAccRole.Width = 160;
            this.colAccRole.FillWeight = 24F;
            this.colAccRole.MinimumWidth = 70;
            // 
            // colAccEnabled
            // 
            this.colAccEnabled.HeaderText = "启用";
            this.colAccEnabled.Name = "colAccEnabled";
            this.colAccEnabled.ReadOnly = true;
            this.colAccEnabled.FillWeight = 16F;
            this.colAccEnabled.MinimumWidth = 50;
            // 
            // colAccPwd
            // 
            this.colAccPwd.HeaderText = "密码";
            this.colAccPwd.Name = "colAccPwd";
            this.colAccPwd.ReadOnly = true;
            this.colAccPwd.Width = 280;
            this.colAccPwd.FillWeight = 28F;
            this.colAccPwd.MinimumWidth = 70;
            // 
            // grpCamera
            // 
            this.grpCamera.Controls.Add(this.lblCamResult);
            this.grpCamera.Controls.Add(this.btnTriggerRead);
            this.grpCamera.Controls.Add(this.btnTrigger);
            this.grpCamera.Controls.Add(this.lblCamState);
            this.grpCamera.Controls.Add(this.cmbCamera);
            this.grpCamera.Controls.Add(this.btnSwProg2);
            this.grpCamera.Controls.Add(this.btnSwProg1);
            this.grpCamera.Controls.Add(this.lblCurrentProgram);
            this.grpCamera.Controls.Add(this.btnReadProgramNo);
            this.grpCamera.Controls.Add(this.picTestShot);
            this.grpCamera.Controls.Add(this.lblTestImagePath);
            this.grpCamera.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpCamera.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpCamera.Location = new System.Drawing.Point(8, 242);
            this.grpCamera.Name = "grpCamera";
            this.grpCamera.Size = new System.Drawing.Size(768, 212);
            this.grpCamera.TabIndex = 0;
            this.grpCamera.TabStop = false;
            this.grpCamera.Text = "相机测试";
            // 
            // lblCamResult
            // 
            this.lblCamResult.AutoSize = true;
            this.lblCamResult.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblCamResult.ForeColor = System.Drawing.Color.Gray;
            this.lblCamResult.Location = new System.Drawing.Point(24, 153);
            this.lblCamResult.Name = "lblCamResult";
            this.lblCamResult.Size = new System.Drawing.Size(121, 20);
            this.lblCamResult.TabIndex = 4;
            this.lblCamResult.Text = "（尚未操作相机）";
            // 
            // btnTriggerRead
            // 
            this.btnTriggerRead.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnTriggerRead.FlatAppearance.BorderSize = 0;
            this.btnTriggerRead.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnTriggerRead.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnTriggerRead.ForeColor = System.Drawing.Color.White;
            this.btnTriggerRead.Location = new System.Drawing.Point(186, 68);
            this.btnTriggerRead.Name = "btnTriggerRead";
            this.btnTriggerRead.Size = new System.Drawing.Size(260, 36);
            this.btnTriggerRead.TabIndex = 3;
            this.btnTriggerRead.Text = "触发+判定T2（取图存图）";
            this.btnTriggerRead.UseVisualStyleBackColor = false;
            this.btnTriggerRead.Click += new System.EventHandler(this.BtnTriggerRead_Click);
            // 
            // btnTrigger
            // 
            this.btnTrigger.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnTrigger.FlatAppearance.BorderSize = 0;
            this.btnTrigger.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnTrigger.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnTrigger.ForeColor = System.Drawing.Color.White;
            this.btnTrigger.Location = new System.Drawing.Point(24, 68);
            this.btnTrigger.Name = "btnTrigger";
            this.btnTrigger.Size = new System.Drawing.Size(150, 36);
            this.btnTrigger.TabIndex = 2;
            this.btnTrigger.Text = "仅触发拍照 T1";
            this.btnTrigger.UseVisualStyleBackColor = false;
            this.btnTrigger.Click += new System.EventHandler(this.BtnTrigger_Click);
            // 
            // lblCamState
            // 
            this.lblCamState.AutoSize = true;
            this.lblCamState.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblCamState.ForeColor = System.Drawing.Color.Red;
            this.lblCamState.Location = new System.Drawing.Point(270, 33);
            this.lblCamState.Name = "lblCamState";
            this.lblCamState.Size = new System.Drawing.Size(49, 20);
            this.lblCamState.TabIndex = 1;
            this.lblCamState.Text = "○ 断连";
            // 
            // cmbCamera
            // 
            this.cmbCamera.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbCamera.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.cmbCamera.FormattingEnabled = true;
            this.cmbCamera.Location = new System.Drawing.Point(24, 30);
            this.cmbCamera.Name = "cmbCamera";
            this.cmbCamera.Size = new System.Drawing.Size(220, 27);
            this.cmbCamera.TabIndex = 0;
            // 
            // btnSwProg2
            // 
            this.btnSwProg2.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnSwProg2.FlatAppearance.BorderSize = 0;
            this.btnSwProg2.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnSwProg2.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnSwProg2.ForeColor = System.Drawing.Color.White;
            this.btnSwProg2.Location = new System.Drawing.Point(186, 112);
            this.btnSwProg2.Name = "btnSwProg2";
            this.btnSwProg2.Size = new System.Drawing.Size(150, 34);
            this.btnSwProg2.TabIndex = 8;
            this.btnSwProg2.Text = "切换程序 → P002";
            this.btnSwProg2.UseVisualStyleBackColor = false;
            this.btnSwProg2.Click += new System.EventHandler(this.BtnSwProg2_Click);
            // 
            // btnSwProg1
            // 
            this.btnSwProg1.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnSwProg1.FlatAppearance.BorderSize = 0;
            this.btnSwProg1.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnSwProg1.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnSwProg1.ForeColor = System.Drawing.Color.White;
            this.btnSwProg1.Location = new System.Drawing.Point(24, 112);
            this.btnSwProg1.Name = "btnSwProg1";
            this.btnSwProg1.Size = new System.Drawing.Size(150, 34);
            this.btnSwProg1.TabIndex = 7;
            this.btnSwProg1.Text = "切换程序 → P001";
            this.btnSwProg1.UseVisualStyleBackColor = false;
            this.btnSwProg1.Click += new System.EventHandler(this.BtnSwProg1_Click);
            // 
            // lblCurrentProgram
            // 
            this.lblCurrentProgram.AutoSize = true;
            this.lblCurrentProgram.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.lblCurrentProgram.ForeColor = System.Drawing.Color.Gray;
            this.lblCurrentProgram.Location = new System.Drawing.Point(37, 180);
            this.lblCurrentProgram.Name = "lblCurrentProgram";
            this.lblCurrentProgram.Size = new System.Drawing.Size(86, 19);
            this.lblCurrentProgram.TabIndex = 6;
            this.lblCurrentProgram.Text = "当前程序：?";
            // 
            // btnReadProgramNo
            // 
            this.btnReadProgramNo.FlatAppearance.BorderSize = 0;
            this.btnReadProgramNo.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnReadProgramNo.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnReadProgramNo.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnReadProgramNo.Location = new System.Drawing.Point(350, 112);
            this.btnReadProgramNo.Name = "btnReadProgramNo";
            this.btnReadProgramNo.Size = new System.Drawing.Size(130, 34);
            this.btnReadProgramNo.TabIndex = 5;
            this.btnReadProgramNo.Text = "读当前程序号";
            this.btnReadProgramNo.UseVisualStyleBackColor = true;
            this.btnReadProgramNo.Click += new System.EventHandler(this.BtnReadProgramNo_Click);
            // 
            // picTestShot
            // 
            this.picTestShot.BackColor = System.Drawing.Color.Black;
            this.picTestShot.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.picTestShot.Location = new System.Drawing.Point(592, 36);
            this.picTestShot.Name = "picTestShot";
            this.picTestShot.Size = new System.Drawing.Size(160, 140);
            this.picTestShot.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
            this.picTestShot.TabIndex = 9;
            this.picTestShot.TabStop = false;
            // 
            // lblTestImagePath
            // 
            this.lblTestImagePath.AutoEllipsis = true;
            this.lblTestImagePath.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblTestImagePath.ForeColor = System.Drawing.Color.Gray;
            this.lblTestImagePath.Location = new System.Drawing.Point(592, 180);
            this.lblTestImagePath.Name = "lblTestImagePath";
            this.lblTestImagePath.Size = new System.Drawing.Size(160, 19);
            this.lblTestImagePath.TabIndex = 10;
            this.lblTestImagePath.Text = "（最近未测试存图）";
            // 
            // grpScanner
            // 
            this.grpScanner.Controls.Add(this.btnScannerTrigger);
            this.grpScanner.Controls.Add(this.btnShowScannerFail);
            this.grpScanner.Controls.Add(this.lblScannerCode);
            this.grpScanner.Controls.Add(this.lblScannerHint);
            this.grpScanner.Controls.Add(this.lblScannerState);
            this.grpScanner.Controls.Add(this.cmbScanner);
            this.grpScanner.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpScanner.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpScanner.Location = new System.Drawing.Point(8, 455);
            this.grpScanner.Name = "grpScanner";
            this.grpScanner.Size = new System.Drawing.Size(768, 128);
            this.grpScanner.TabIndex = 2;
            this.grpScanner.TabStop = false;
            this.grpScanner.Text = "扫码枪测试";
            // 
            // btnScannerTrigger
            // 
            this.btnScannerTrigger.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.btnScannerTrigger.Location = new System.Drawing.Point(350, 92);
            this.btnScannerTrigger.Name = "btnScannerTrigger";
            this.btnScannerTrigger.Size = new System.Drawing.Size(180, 27);
            this.btnScannerTrigger.TabIndex = 4;
            this.btnScannerTrigger.Text = "发送触发指令";
            this.btnScannerTrigger.UseVisualStyleBackColor = true;
            // 
            // btnShowScannerFail
            // 
            this.btnShowScannerFail.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.btnShowScannerFail.Location = new System.Drawing.Point(540, 92);
            this.btnShowScannerFail.Name = "btnShowScannerFail";
            this.btnShowScannerFail.Size = new System.Drawing.Size(208, 27);
            this.btnShowScannerFail.TabIndex = 5;
            this.btnShowScannerFail.Text = "显示扫码枪异常弹窗";
            this.btnShowScannerFail.UseVisualStyleBackColor = true;
            // 
            // lblScannerCode
            // 
            this.lblScannerCode.AutoSize = true;
            this.lblScannerCode.Font = new System.Drawing.Font("微软雅黑", 14F, System.Drawing.FontStyle.Bold);
            this.lblScannerCode.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(39)))), ((int)(((byte)(174)))), ((int)(((byte)(96)))));
            this.lblScannerCode.Location = new System.Drawing.Point(356, 44);
            this.lblScannerCode.MaximumSize = new System.Drawing.Size(720, 24);
            this.lblScannerCode.Name = "lblScannerCode";
            this.lblScannerCode.Size = new System.Drawing.Size(164, 24);
            this.lblScannerCode.TabIndex = 2;
            this.lblScannerCode.Text = "（尚未读到条码）";
            // 
            // lblScannerHint
            // 
            this.lblScannerHint.AutoSize = true;
            this.lblScannerHint.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblScannerHint.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(150)))), ((int)(((byte)(150)))), ((int)(((byte)(150)))));
            this.lblScannerHint.Location = new System.Drawing.Point(6, 21);
            this.lblScannerHint.Name = "lblScannerHint";
            this.lblScannerHint.Size = new System.Drawing.Size(296, 17);
            this.lblScannerHint.TabIndex = 3;
            this.lblScannerHint.Text = "把条码放到扫码枪下读，读到会实时显示（共用连接）";
            // 
            // lblScannerState
            // 
            this.lblScannerState.AutoSize = true;
            this.lblScannerState.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblScannerState.ForeColor = System.Drawing.Color.Red;
            this.lblScannerState.Location = new System.Drawing.Point(238, 47);
            this.lblScannerState.Name = "lblScannerState";
            this.lblScannerState.Size = new System.Drawing.Size(49, 20);
            this.lblScannerState.TabIndex = 1;
            this.lblScannerState.Text = "○ 断连";
            // 
            // cmbScanner
            // 
            this.cmbScanner.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbScanner.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.cmbScanner.FormattingEnabled = true;
            this.cmbScanner.Location = new System.Drawing.Point(9, 44);
            this.cmbScanner.Name = "cmbScanner";
            this.cmbScanner.Size = new System.Drawing.Size(220, 27);
            this.cmbScanner.TabIndex = 0;
            // 
            // grpPlc
            // 
            this.grpPlc.Controls.Add(this.lblOffsetTip);
            this.grpPlc.Controls.Add(this.txtOffset);
            this.grpPlc.Controls.Add(this.lblOffset);
            this.grpPlc.Controls.Add(this.lblReadValTip);
            this.grpPlc.Controls.Add(this.txtReadVal);
            this.grpPlc.Controls.Add(this.btnReadReg);
            this.grpPlc.Controls.Add(this.lblReadAddrTip);
            this.grpPlc.Controls.Add(this.txtReadAddr);
            this.grpPlc.Controls.Add(this.lblWriteValTip);
            this.grpPlc.Controls.Add(this.txtWriteVal);
            this.grpPlc.Controls.Add(this.btnWriteReg);
            this.grpPlc.Controls.Add(this.txtWriteAddr);
            this.grpPlc.Controls.Add(this.btnResCamReset);
            this.grpPlc.Controls.Add(this.btnResCamDown);
            this.grpPlc.Controls.Add(this.btnResCamUp);
            this.grpPlc.Controls.Add(this.btnResScan2);
            this.grpPlc.Controls.Add(this.btnResScan1);
            this.grpPlc.Controls.Add(this.btnResScan0);
            this.grpPlc.Controls.Add(this.txtModel);
            this.grpPlc.Controls.Add(this.btnWriteModel);
            this.grpPlc.Controls.Add(this.lblMoveVal);
            this.grpPlc.Controls.Add(this.btnReadCamReq);
            this.grpPlc.Controls.Add(this.btnReadScanReq);
            this.grpPlc.Controls.Add(this.lblPlcState);
            this.grpPlc.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpPlc.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpPlc.Location = new System.Drawing.Point(8, 584);
            this.grpPlc.Name = "grpPlc";
            this.grpPlc.Size = new System.Drawing.Size(768, 320);
            this.grpPlc.TabIndex = 1;
            this.grpPlc.TabStop = false;
            this.grpPlc.Text = "PLC 测试";
            // 
            // lblOffsetTip
            // 
            this.lblOffsetTip.AutoSize = true;
            this.lblOffsetTip.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblOffsetTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(150)))), ((int)(((byte)(150)))), ((int)(((byte)(150)))));
            this.lblOffsetTip.Location = new System.Drawing.Point(238, 82);
            this.lblOffsetTip.Name = "lblOffsetTip";
            this.lblOffsetTip.Size = new System.Drawing.Size(307, 17);
            this.lblOffsetTip.TabIndex = 3;
            this.lblOffsetTip.Text = "实际D地址 = 输入地址 + 偏移量（默认0按D地址读写）";
            // 
            // txtOffset
            // 
            this.txtOffset.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtOffset.Location = new System.Drawing.Point(156, 79);
            this.txtOffset.Name = "txtOffset";
            this.txtOffset.Size = new System.Drawing.Size(70, 25);
            this.txtOffset.TabIndex = 2;
            this.txtOffset.Text = "0";
            // 
            // lblOffset
            // 
            this.lblOffset.AutoSize = true;
            this.lblOffset.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblOffset.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblOffset.Location = new System.Drawing.Point(24, 81);
            this.lblOffset.Name = "lblOffset";
            this.lblOffset.Size = new System.Drawing.Size(82, 20);
            this.lblOffset.TabIndex = 1;
            this.lblOffset.Text = "协议偏移量:";
            // 
            // lblReadValTip
            // 
            this.lblReadValTip.AutoSize = true;
            this.lblReadValTip.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblReadValTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblReadValTip.Location = new System.Drawing.Point(314, 119);
            this.lblReadValTip.Name = "lblReadValTip";
            this.lblReadValTip.Size = new System.Drawing.Size(86, 20);
            this.lblReadValTip.TabIndex = 7;
            this.lblReadValTip.Text = "→ 读到的值:";
            // 
            // txtReadVal
            // 
            this.txtReadVal.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtReadVal.Location = new System.Drawing.Point(408, 116);
            this.txtReadVal.Name = "txtReadVal";
            this.txtReadVal.ReadOnly = true;
            this.txtReadVal.Size = new System.Drawing.Size(80, 25);
            this.txtReadVal.TabIndex = 8;
            this.txtReadVal.Text = "？";
            // 
            // btnReadReg
            // 
            this.btnReadReg.FlatAppearance.BorderSize = 0;
            this.btnReadReg.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnReadReg.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnReadReg.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnReadReg.Location = new System.Drawing.Point(238, 112);
            this.btnReadReg.Name = "btnReadReg";
            this.btnReadReg.Size = new System.Drawing.Size(60, 34);
            this.btnReadReg.TabIndex = 6;
            this.btnReadReg.Text = "读 取";
            this.btnReadReg.UseVisualStyleBackColor = true;
            this.btnReadReg.Click += new System.EventHandler(this.BtnReadReg_Click);
            // 
            // lblReadAddrTip
            // 
            this.lblReadAddrTip.AutoSize = true;
            this.lblReadAddrTip.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblReadAddrTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblReadAddrTip.Location = new System.Drawing.Point(24, 119);
            this.lblReadAddrTip.Name = "lblReadAddrTip";
            this.lblReadAddrTip.Size = new System.Drawing.Size(82, 20);
            this.lblReadAddrTip.TabIndex = 4;
            this.lblReadAddrTip.Text = "读地址测试:";
            // 
            // txtReadAddr
            // 
            this.txtReadAddr.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtReadAddr.Location = new System.Drawing.Point(156, 117);
            this.txtReadAddr.Name = "txtReadAddr";
            this.txtReadAddr.Size = new System.Drawing.Size(70, 25);
            this.txtReadAddr.TabIndex = 5;
            this.txtReadAddr.Text = "2";
            // 
            // lblWriteValTip
            // 
            this.lblWriteValTip.AutoSize = true;
            this.lblWriteValTip.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblWriteValTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblWriteValTip.Location = new System.Drawing.Point(24, 159);
            this.lblWriteValTip.Name = "lblWriteValTip";
            this.lblWriteValTip.Size = new System.Drawing.Size(82, 20);
            this.lblWriteValTip.TabIndex = 7;
            this.lblWriteValTip.Text = "写地址测试:";
            // 
            // txtWriteVal
            // 
            this.txtWriteVal.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtWriteVal.Location = new System.Drawing.Point(238, 156);
            this.txtWriteVal.Name = "txtWriteVal";
            this.txtWriteVal.Size = new System.Drawing.Size(70, 25);
            this.txtWriteVal.TabIndex = 10;
            this.txtWriteVal.Text = "8";
            // 
            // btnWriteReg
            // 
            this.btnWriteReg.FlatAppearance.BorderSize = 0;
            this.btnWriteReg.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnWriteReg.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnWriteReg.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnWriteReg.Location = new System.Drawing.Point(320, 152);
            this.btnWriteReg.Name = "btnWriteReg";
            this.btnWriteReg.Size = new System.Drawing.Size(60, 34);
            this.btnWriteReg.TabIndex = 11;
            this.btnWriteReg.Text = "写 入";
            this.btnWriteReg.UseVisualStyleBackColor = true;
            this.btnWriteReg.Click += new System.EventHandler(this.BtnWriteReg_Click);
            // 
            // txtWriteAddr
            // 
            this.txtWriteAddr.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtWriteAddr.Location = new System.Drawing.Point(156, 156);
            this.txtWriteAddr.Name = "txtWriteAddr";
            this.txtWriteAddr.Size = new System.Drawing.Size(70, 25);
            this.txtWriteAddr.TabIndex = 9;
            this.txtWriteAddr.Text = "5";
            // 
            // btnResCamReset
            // 
            this.btnResCamReset.FlatAppearance.BorderSize = 0;
            this.btnResCamReset.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResCamReset.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnResCamReset.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnResCamReset.Location = new System.Drawing.Point(393, 274);
            this.btnResCamReset.Name = "btnResCamReset";
            this.btnResCamReset.Size = new System.Drawing.Size(115, 34);
            this.btnResCamReset.TabIndex = 22;
            this.btnResCamReset.Text = "相机复位 = 0";
            this.btnResCamReset.UseVisualStyleBackColor = true;
            this.btnResCamReset.Click += new System.EventHandler(this.BtnResCamReset_Click);
            // 
            // btnResCamDown
            // 
            this.btnResCamDown.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnResCamDown.FlatAppearance.BorderSize = 0;
            this.btnResCamDown.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResCamDown.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnResCamDown.ForeColor = System.Drawing.Color.White;
            this.btnResCamDown.Location = new System.Drawing.Point(279, 274);
            this.btnResCamDown.Name = "btnResCamDown";
            this.btnResCamDown.Size = new System.Drawing.Size(115, 34);
            this.btnResCamDown.TabIndex = 21;
            this.btnResCamDown.Text = "相机NG = 2";
            this.btnResCamDown.UseVisualStyleBackColor = false;
            this.btnResCamDown.Click += new System.EventHandler(this.BtnResCamDown_Click);
            // 
            // btnResCamUp
            // 
            this.btnResCamUp.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnResCamUp.FlatAppearance.BorderSize = 0;
            this.btnResCamUp.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResCamUp.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnResCamUp.ForeColor = System.Drawing.Color.White;
            this.btnResCamUp.Location = new System.Drawing.Point(156, 274);
            this.btnResCamUp.Name = "btnResCamUp";
            this.btnResCamUp.Size = new System.Drawing.Size(115, 34);
            this.btnResCamUp.TabIndex = 20;
            this.btnResCamUp.Text = "相机OK = 1";
            this.btnResCamUp.UseVisualStyleBackColor = false;
            this.btnResCamUp.Click += new System.EventHandler(this.BtnResCamUp_Click);
            // 
            // btnResScan2
            // 
            this.btnResScan2.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(192)))), ((int)(((byte)(57)))), ((int)(((byte)(43)))));
            this.btnResScan2.FlatAppearance.BorderSize = 0;
            this.btnResScan2.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResScan2.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnResScan2.ForeColor = System.Drawing.Color.White;
            this.btnResScan2.Location = new System.Drawing.Point(279, 234);
            this.btnResScan2.Name = "btnResScan2";
            this.btnResScan2.Size = new System.Drawing.Size(110, 34);
            this.btnResScan2.TabIndex = 19;
            this.btnResScan2.Text = "扫码NG = 2";
            this.btnResScan2.UseVisualStyleBackColor = false;
            this.btnResScan2.Click += new System.EventHandler(this.BtnResScan2_Click);
            // 
            // btnResScan1
            // 
            this.btnResScan1.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnResScan1.FlatAppearance.BorderSize = 0;
            this.btnResScan1.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResScan1.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnResScan1.ForeColor = System.Drawing.Color.White;
            this.btnResScan1.Location = new System.Drawing.Point(156, 234);
            this.btnResScan1.Name = "btnResScan1";
            this.btnResScan1.Size = new System.Drawing.Size(110, 34);
            this.btnResScan1.TabIndex = 18;
            this.btnResScan1.Text = "扫码OK = 1";
            this.btnResScan1.UseVisualStyleBackColor = false;
            this.btnResScan1.Click += new System.EventHandler(this.BtnResScan1_Click);
            // 
            // btnResScan0
            // 
            this.btnResScan0.FlatAppearance.BorderSize = 0;
            this.btnResScan0.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnResScan0.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnResScan0.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnResScan0.Location = new System.Drawing.Point(398, 234);
            this.btnResScan0.Name = "btnResScan0";
            this.btnResScan0.Size = new System.Drawing.Size(110, 34);
            this.btnResScan0.TabIndex = 17;
            this.btnResScan0.Text = "扫码结果 = 0";
            this.btnResScan0.UseVisualStyleBackColor = true;
            this.btnResScan0.Click += new System.EventHandler(this.BtnResScan0_Click);
            // 
            // txtModel
            // 
            this.txtModel.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtModel.Location = new System.Drawing.Point(156, 199);
            this.txtModel.MaxLength = 10;
            this.txtModel.Name = "txtModel";
            this.txtModel.Size = new System.Drawing.Size(170, 25);
            this.txtModel.TabIndex = 16;
            this.txtModel.Text = "Z121-A";
            // 
            // btnWriteModel
            // 
            this.btnWriteModel.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnWriteModel.FlatAppearance.BorderSize = 0;
            this.btnWriteModel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnWriteModel.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnWriteModel.ForeColor = System.Drawing.Color.White;
            this.btnWriteModel.Location = new System.Drawing.Point(24, 194);
            this.btnWriteModel.Name = "btnWriteModel";
            this.btnWriteModel.Size = new System.Drawing.Size(120, 34);
            this.btnWriteModel.TabIndex = 15;
            this.btnWriteModel.Text = "写产品型号";
            this.btnWriteModel.UseVisualStyleBackColor = false;
            this.btnWriteModel.Click += new System.EventHandler(this.BtnWriteModel_Click);
            // 
            // lblMoveVal
            // 
            this.lblMoveVal.AutoSize = true;
            this.lblMoveVal.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblMoveVal.ForeColor = System.Drawing.Color.Gray;
            this.lblMoveVal.Location = new System.Drawing.Point(516, 282);
            this.lblMoveVal.Name = "lblMoveVal";
            this.lblMoveVal.Size = new System.Drawing.Size(51, 20);
            this.lblMoveVal.TabIndex = 14;
            this.lblMoveVal.Text = "？未读";
            // 
            // btnReadCamReq
            // 
            this.btnReadCamReq.FlatAppearance.BorderSize = 0;
            this.btnReadCamReq.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnReadCamReq.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnReadCamReq.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnReadCamReq.Location = new System.Drawing.Point(24, 274);
            this.btnReadCamReq.Name = "btnReadCamReq";
            this.btnReadCamReq.Size = new System.Drawing.Size(120, 34);
            this.btnReadCamReq.TabIndex = 13;
            this.btnReadCamReq.Text = "读相机请求";
            this.btnReadCamReq.UseVisualStyleBackColor = true;
            this.btnReadCamReq.Click += new System.EventHandler(this.BtnReadCamReq_Click);
            // 
            // btnReadScanReq
            // 
            this.btnReadScanReq.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnReadScanReq.FlatAppearance.BorderSize = 0;
            this.btnReadScanReq.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnReadScanReq.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnReadScanReq.ForeColor = System.Drawing.Color.White;
            this.btnReadScanReq.Location = new System.Drawing.Point(24, 234);
            this.btnReadScanReq.Name = "btnReadScanReq";
            this.btnReadScanReq.Size = new System.Drawing.Size(120, 34);
            this.btnReadScanReq.TabIndex = 12;
            this.btnReadScanReq.Text = "读扫码请求";
            this.btnReadScanReq.UseVisualStyleBackColor = false;
            this.btnReadScanReq.Click += new System.EventHandler(this.BtnReadScanReq_Click);
            // 
            // lblPlcState
            // 
            this.lblPlcState.AutoSize = true;
            this.lblPlcState.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblPlcState.ForeColor = System.Drawing.Color.Red;
            this.lblPlcState.Location = new System.Drawing.Point(24, 41);
            this.lblPlcState.Name = "lblPlcState";
            this.lblPlcState.Size = new System.Drawing.Size(49, 20);
            this.lblPlcState.TabIndex = 0;
            this.lblPlcState.Text = "○ 断连";
            // 
            // grpLog
            // 
            this.grpLog.Controls.Add(this.txtLog);
            this.grpLog.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpLog.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpLog.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.grpLog.Location = new System.Drawing.Point(16, 846);
            this.grpLog.Name = "grpLog";
            this.grpLog.Size = new System.Drawing.Size(788, 144);
            this.grpLog.TabIndex = 2;
            this.grpLog.TabStop = false;
            this.grpLog.Text = "操作日志";
            // 
            // txtLog
            // 
            this.txtLog.BackColor = System.Drawing.Color.White;
            this.txtLog.Font = new System.Drawing.Font("Consolas", 9.5F);
            this.txtLog.Location = new System.Drawing.Point(16, 34);
            this.txtLog.Multiline = true;
            this.txtLog.Name = "txtLog";
            this.txtLog.ReadOnly = true;
            this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtLog.Size = new System.Drawing.Size(756, 100);
            this.txtLog.TabIndex = 0;
            // 
            // tabMain
            // 
            this.tabMain.Controls.Add(this.tabHmi);
            this.tabMain.Controls.Add(this.tabS7);
            // V2.18.42 屏幕适配：TabControl 必须四边锚定，否则窗体变矮时
            // 底部 grpLog（Anchor Bottom）上移会直接盖住页签底部内容；
            // 四锚后 tabMain 高度 = 窗高 - 上下边距，与 grpLog 始终留 8px 间隙。
            this.tabMain.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
                        | System.Windows.Forms.AnchorStyles.Left)
                        | System.Windows.Forms.AnchorStyles.Right)));
            this.tabMain.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.tabMain.Location = new System.Drawing.Point(12, 10);
            this.tabMain.Name = "tabMain";
            this.tabMain.SelectedIndex = 0;
            this.tabMain.Size = new System.Drawing.Size(816, 828);
            this.tabMain.TabIndex = 0;
            // 
            // tabHmi（页1：原有的账号/相机/扫码枪/汇川 PLC 测试，坐标保持原值）
            // 
            this.tabHmi.AutoScroll = true;
            this.tabHmi.Controls.Add(this.grpAccount);
            this.tabHmi.Controls.Add(this.grpCamera);
            this.tabHmi.Controls.Add(this.grpScanner);
            this.tabHmi.Controls.Add(this.grpPlc);
            this.tabHmi.Location = new System.Drawing.Point(4, 30);
            this.tabHmi.Name = "tabHmi";
            this.tabHmi.Padding = new System.Windows.Forms.Padding(3);
            this.tabHmi.Size = new System.Drawing.Size(808, 794);
            this.tabHmi.TabIndex = 0;
            this.tabHmi.Text = "汇川 PLC / 设备";
            this.tabHmi.UseVisualStyleBackColor = true;
            // 
            // tabS7（页2：西门子 S7-300 / MES 中转测试，V2.18.6）
            // 
            // V2.18.42 屏幕适配：页内 5 个分组框是绝对坐标（设计高约 780），
            // 小屏压矮后没有滚动条就看不到底部【任意偏移读写】——补 AutoScroll 兜底
            // （与页1 tabHmi 口径一致：绝对坐标内容 + 容器滚动，不改任何控件坐标）。
            this.tabS7.AutoScroll = true;
            this.tabS7.Controls.Add(this.grpS7Status);
            this.tabS7.Controls.Add(this.grpS7Signals);
            this.tabS7.Controls.Add(this.grpS7Heartbeat);
            this.tabS7.Controls.Add(this.grpS7Manual);
            this.tabS7.Controls.Add(this.grpS7Help);
            this.tabS7.Location = new System.Drawing.Point(4, 30);
            this.tabS7.Name = "tabS7";
            this.tabS7.Padding = new System.Windows.Forms.Padding(3);
            this.tabS7.Size = new System.Drawing.Size(808, 794);
            this.tabS7.TabIndex = 1;
            this.tabS7.Text = "西门子 PLC（MES 中转）";
            this.tabS7.UseVisualStyleBackColor = true;
            // 
            // grpS7Status（连接状态 + 配置摘要 + 暂停开关）
            // 
            this.grpS7Status.Controls.Add(this.lblS7State);
            this.grpS7Status.Controls.Add(this.btnS7Connect);
            this.grpS7Status.Controls.Add(this.chkS7Suspend);
            this.grpS7Status.Controls.Add(this.lblS7Config);
            this.grpS7Status.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpS7Status.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpS7Status.Location = new System.Drawing.Point(8, 10);
            this.grpS7Status.Name = "grpS7Status";
            this.grpS7Status.Size = new System.Drawing.Size(768, 96);
            this.grpS7Status.TabIndex = 0;
            this.grpS7Status.TabStop = false;
            this.grpS7Status.Text = "S7-300 连接（与正式生产共用同一服务实例，不新建连接）";
            // 
            // lblS7State（V2.18.6 修订：放在 GroupBox 标题行右侧，避免与下方按钮重叠）
            // 
            this.lblS7State.AutoSize = true;
            this.lblS7State.Font = new System.Drawing.Font("微软雅黑", 9.5F);
            this.lblS7State.ForeColor = System.Drawing.Color.Red;
            this.lblS7State.Location = new System.Drawing.Point(430, 4);
            this.lblS7State.Name = "lblS7State";
            this.lblS7State.Size = new System.Drawing.Size(49, 19);
            this.lblS7State.TabIndex = 0;
            this.lblS7State.Text = "○ 断连";
            // 
            // btnS7Connect
            // 
            this.btnS7Connect.FlatAppearance.BorderSize = 0;
            this.btnS7Connect.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnS7Connect.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnS7Connect.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnS7Connect.Location = new System.Drawing.Point(16, 28);
            this.btnS7Connect.Name = "btnS7Connect";
            this.btnS7Connect.Size = new System.Drawing.Size(130, 34);
            this.btnS7Connect.TabIndex = 1;
            this.btnS7Connect.Text = "立即连接/重连";
            this.btnS7Connect.UseVisualStyleBackColor = true;
            this.btnS7Connect.Click += new System.EventHandler(this.BtnS7Connect_Click);
            // 
            // chkS7Suspend
            // 
            this.chkS7Suspend.Font = new System.Drawing.Font("微软雅黑", 9.5F);
            this.chkS7Suspend.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.chkS7Suspend.Location = new System.Drawing.Point(170, 33);
            this.chkS7Suspend.Name = "chkS7Suspend";
            this.chkS7Suspend.Size = new System.Drawing.Size(450, 26);
            this.chkS7Suspend.TabIndex = 2;
            this.chkS7Suspend.Text = "暂停后台自动写入（测试期间手发信号不被业务数据覆盖）";
            this.chkS7Suspend.UseVisualStyleBackColor = true;
            this.chkS7Suspend.CheckedChanged += new System.EventHandler(this.ChkS7Suspend_CheckedChanged);
            // 
            // lblS7Config
            // 
            this.lblS7Config.AutoEllipsis = true;
            this.lblS7Config.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblS7Config.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(120)))), ((int)(((byte)(120)))), ((int)(((byte)(120)))));
            this.lblS7Config.Location = new System.Drawing.Point(16, 66);
            this.lblS7Config.Name = "lblS7Config";
            this.lblS7Config.Size = new System.Drawing.Size(736, 20);
            this.lblS7Config.TabIndex = 3;
            this.lblS7Config.Text = "（配置读取中…）";
            // 
            // grpS7Signals（预置信号表：6 个信号 + 任意信号读写）
            // 
            this.grpS7Signals.Controls.Add(this.dgvS7Signals);
            this.grpS7Signals.Controls.Add(this.btnS7ReadAll);
            this.grpS7Signals.Controls.Add(this.lblS7SignalsTip);
            this.grpS7Signals.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpS7Signals.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpS7Signals.Location = new System.Drawing.Point(8, 112);
            this.grpS7Signals.Name = "grpS7Signals";
            this.grpS7Signals.Size = new System.Drawing.Size(768, 296);
            this.grpS7Signals.TabIndex = 1;
            this.grpS7Signals.TabStop = false;
            this.grpS7Signals.Text = "预置信号（指南 4.2 点表；写入值：布尔填 1/0，Result 填 1=OK/2=NG，Barcord 填条码文本）";
            // 
            // dgvS7Signals
            // 
            this.dgvS7Signals.AllowUserToAddRows = false;
            this.dgvS7Signals.AllowUserToDeleteRows = false;
            this.dgvS7Signals.AllowUserToResizeRows = false;
            this.dgvS7Signals.BackgroundColor = System.Drawing.Color.White;
            this.dgvS7Signals.CellBorderStyle = System.Windows.Forms.DataGridViewCellBorderStyle.SingleHorizontal;
            this.dgvS7Signals.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.dgvS7Signals.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.colS7Name,
            this.colS7MesName,
            this.colS7Offset,
            this.colS7Length,
            this.colS7Kind,
            this.colS7Value,
            this.colS7Input,
            this.colS7ReadBtn,
            this.colS7WriteBtn});
            this.dgvS7Signals.GridColor = System.Drawing.Color.FromArgb(((int)(((byte)(200)))), ((int)(((byte)(210)))), ((int)(((byte)(225)))));
            this.dgvS7Signals.Location = new System.Drawing.Point(16, 28);
            this.dgvS7Signals.MultiSelect = false;
            this.dgvS7Signals.Name = "dgvS7Signals";
            this.dgvS7Signals.RowHeadersVisible = false;
            this.dgvS7Signals.RowTemplate.Height = 26;
            this.dgvS7Signals.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this.dgvS7Signals.Size = new System.Drawing.Size(736, 222);
            this.dgvS7Signals.TabIndex = 0;
            this.dgvS7Signals.CellContentClick += new System.Windows.Forms.DataGridViewCellEventHandler(this.DgvS7Signals_CellContentClick);
            // 
            // colS7Name
            // 
            this.colS7Name.HeaderText = "信号";
            this.colS7Name.Name = "colS7Name";
            this.colS7Name.ReadOnly = true;
            this.colS7Name.Width = 110;
            // 
            // colS7MesName
            // 
            this.colS7MesName.HeaderText = "MES 名称";
            this.colS7MesName.Name = "colS7MesName";
            this.colS7MesName.ReadOnly = true;
            this.colS7MesName.Width = 91;
            // 
            // colS7Offset
            // 
            this.colS7Offset.HeaderText = "DBB 偏移";
            this.colS7Offset.Name = "colS7Offset";
            this.colS7Offset.ReadOnly = true;
            this.colS7Offset.Width = 66;
            // 
            // colS7Length
            // 
            this.colS7Length.HeaderText = "长度";
            this.colS7Length.Name = "colS7Length";
            this.colS7Length.ReadOnly = true;
            this.colS7Length.Width = 42;
            // 
            // colS7Kind
            // 
            this.colS7Kind.HeaderText = "类型";
            this.colS7Kind.Name = "colS7Kind";
            this.colS7Kind.ReadOnly = true;
            this.colS7Kind.Width = 76;
            // 
            // colS7Value
            // 
            this.colS7Value.HeaderText = "当前值（读回）";
            this.colS7Value.Name = "colS7Value";
            this.colS7Value.ReadOnly = true;
            this.colS7Value.Width = 165;
            // 
            // colS7Input
            // 
            this.colS7Input.HeaderText = "写入值";
            this.colS7Input.Name = "colS7Input";
            this.colS7Input.Width = 90;
            // 
            // colS7ReadBtn
            // 
            this.colS7ReadBtn.HeaderText = "读取";
            this.colS7ReadBtn.Name = "colS7ReadBtn";
            this.colS7ReadBtn.Text = "读取";
            this.colS7ReadBtn.UseColumnTextForButtonValue = true;
            this.colS7ReadBtn.Width = 46;
            // 
            // colS7WriteBtn
            // 
            this.colS7WriteBtn.HeaderText = "发送";
            this.colS7WriteBtn.Name = "colS7WriteBtn";
            this.colS7WriteBtn.Text = "发送";
            this.colS7WriteBtn.UseColumnTextForButtonValue = true;
            this.colS7WriteBtn.Width = 44;
            // 
            // btnS7ReadAll
            // 
            this.btnS7ReadAll.FlatAppearance.BorderSize = 0;
            this.btnS7ReadAll.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnS7ReadAll.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnS7ReadAll.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnS7ReadAll.Location = new System.Drawing.Point(16, 256);
            this.btnS7ReadAll.Name = "btnS7ReadAll";
            this.btnS7ReadAll.Size = new System.Drawing.Size(130, 30);
            this.btnS7ReadAll.TabIndex = 1;
            this.btnS7ReadAll.Text = "读取全部信号";
            this.btnS7ReadAll.UseVisualStyleBackColor = true;
            this.btnS7ReadAll.Click += new System.EventHandler(this.BtnS7ReadAll_Click);
            // 
            // lblS7SignalsTip
            // 
            this.lblS7SignalsTip.AutoSize = true;
            this.lblS7SignalsTip.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblS7SignalsTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(150)))), ((int)(((byte)(150)))), ((int)(((byte)(150)))));
            this.lblS7SignalsTip.Location = new System.Drawing.Point(156, 263);
            this.lblS7SignalsTip.Name = "lblS7SignalsTip";
            this.lblS7SignalsTip.Size = new System.Drawing.Size(560, 17);
            this.lblS7SignalsTip.TabIndex = 2;
            this.lblS7SignalsTip.Text = "提示：MES_heartbeat / Read_compl 由 MES 侧写，这里只读取观察，避免两边同时写打架";
            // 
            // grpS7Heartbeat（持续翻转法，指南 8.2.3）
            // 
            this.grpS7Heartbeat.Controls.Add(this.btnS7Heartbeat);
            this.grpS7Heartbeat.Controls.Add(this.lblS7HeartbeatState);
            this.grpS7Heartbeat.Controls.Add(this.lblS7HeartbeatTip);
            this.grpS7Heartbeat.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpS7Heartbeat.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpS7Heartbeat.Location = new System.Drawing.Point(8, 414);
            this.grpS7Heartbeat.Name = "grpS7Heartbeat";
            this.grpS7Heartbeat.Size = new System.Drawing.Size(768, 84);
            this.grpS7Heartbeat.TabIndex = 2;
            this.grpS7Heartbeat.TabStop = false;
            this.grpS7Heartbeat.Text = "心跳测试（持续翻转法：每秒翻转 PLC_heartbeat，MES 侧看是否同步变化）";
            // 
            // btnS7Heartbeat
            // 
            this.btnS7Heartbeat.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnS7Heartbeat.FlatAppearance.BorderSize = 0;
            this.btnS7Heartbeat.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnS7Heartbeat.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnS7Heartbeat.ForeColor = System.Drawing.Color.White;
            this.btnS7Heartbeat.Location = new System.Drawing.Point(16, 28);
            this.btnS7Heartbeat.Name = "btnS7Heartbeat";
            this.btnS7Heartbeat.Size = new System.Drawing.Size(220, 34);
            this.btnS7Heartbeat.TabIndex = 0;
            this.btnS7Heartbeat.Text = "开始心跳翻转（1 秒）";
            this.btnS7Heartbeat.UseVisualStyleBackColor = false;
            this.btnS7Heartbeat.Click += new System.EventHandler(this.BtnS7Heartbeat_Click);
            // 
            // lblS7HeartbeatState
            // 
            this.lblS7HeartbeatState.AutoSize = true;
            this.lblS7HeartbeatState.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblS7HeartbeatState.ForeColor = System.Drawing.Color.Gray;
            this.lblS7HeartbeatState.Location = new System.Drawing.Point(252, 36);
            this.lblS7HeartbeatState.Name = "lblS7HeartbeatState";
            this.lblS7HeartbeatState.Size = new System.Drawing.Size(121, 20);
            this.lblS7HeartbeatState.TabIndex = 1;
            this.lblS7HeartbeatState.Text = "当前：未运行（0）";
            // 
            // lblS7HeartbeatTip
            // 
            this.lblS7HeartbeatTip.AutoSize = true;
            this.lblS7HeartbeatTip.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblS7HeartbeatTip.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(150)))), ((int)(((byte)(150)))), ((int)(((byte)(150)))));
            this.lblS7HeartbeatTip.Location = new System.Drawing.Point(252, 60);
            this.lblS7HeartbeatTip.Name = "lblS7HeartbeatTip";
            this.lblS7HeartbeatTip.Size = new System.Drawing.Size(460, 17);
            this.lblS7HeartbeatTip.TabIndex = 2;
            this.lblS7HeartbeatTip.Text = "说明：开始后自动暂停后台写入，停止时清零；MES 点位地址不对时翻转会看不到变化";
            // 
            // grpS7Manual（任意偏移写任意字节：验证地址语义/自定义点）
            // 
            this.grpS7Manual.Controls.Add(this.lblS7ManualOffset);
            this.grpS7Manual.Controls.Add(this.txtS7ManualOffset);
            this.grpS7Manual.Controls.Add(this.lblS7ManualHex);
            this.grpS7Manual.Controls.Add(this.txtS7ManualHex);
            this.grpS7Manual.Controls.Add(this.btnS7ManualWrite);
            this.grpS7Manual.Controls.Add(this.btnS7ManualRead);
            this.grpS7Manual.Controls.Add(this.lblS7ManualResult);
            this.grpS7Manual.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpS7Manual.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpS7Manual.Location = new System.Drawing.Point(8, 504);
            this.grpS7Manual.Name = "grpS7Manual";
            this.grpS7Manual.Size = new System.Drawing.Size(768, 116);
            this.grpS7Manual.TabIndex = 3;
            this.grpS7Manual.TabStop = false;
            this.grpS7Manual.Text = "手动地址（任意 DBB 偏移，字节按十六进制）";
            // 
            // lblS7ManualOffset
            // 
            this.lblS7ManualOffset.AutoSize = true;
            this.lblS7ManualOffset.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblS7ManualOffset.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblS7ManualOffset.Location = new System.Drawing.Point(16, 34);
            this.lblS7ManualOffset.Name = "lblS7ManualOffset";
            this.lblS7ManualOffset.Size = new System.Drawing.Size(40, 20);
            this.lblS7ManualOffset.TabIndex = 0;
            this.lblS7ManualOffset.Text = "偏移:";
            // 
            // txtS7ManualOffset
            // 
            this.txtS7ManualOffset.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtS7ManualOffset.Location = new System.Drawing.Point(62, 31);
            this.txtS7ManualOffset.Name = "txtS7ManualOffset";
            this.txtS7ManualOffset.Size = new System.Drawing.Size(80, 25);
            this.txtS7ManualOffset.TabIndex = 1;
            this.txtS7ManualOffset.Text = "4200";
            // 
            // lblS7ManualHex
            // 
            this.lblS7ManualHex.AutoSize = true;
            this.lblS7ManualHex.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblS7ManualHex.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblS7ManualHex.Location = new System.Drawing.Point(156, 34);
            this.lblS7ManualHex.Name = "lblS7ManualHex";
            this.lblS7ManualHex.Size = new System.Drawing.Size(75, 20);
            this.lblS7ManualHex.TabIndex = 2;
            this.lblS7ManualHex.Text = "字节(hex):";
            // 
            // txtS7ManualHex
            // 
            this.txtS7ManualHex.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.txtS7ManualHex.Location = new System.Drawing.Point(238, 31);
            this.txtS7ManualHex.Name = "txtS7ManualHex";
            this.txtS7ManualHex.Size = new System.Drawing.Size(240, 25);
            this.txtS7ManualHex.TabIndex = 3;
            this.txtS7ManualHex.Text = "01 00";
            // 
            // btnS7ManualWrite
            // 
            this.btnS7ManualWrite.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnS7ManualWrite.FlatAppearance.BorderSize = 0;
            this.btnS7ManualWrite.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnS7ManualWrite.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnS7ManualWrite.ForeColor = System.Drawing.Color.White;
            this.btnS7ManualWrite.Location = new System.Drawing.Point(494, 26);
            this.btnS7ManualWrite.Name = "btnS7ManualWrite";
            this.btnS7ManualWrite.Size = new System.Drawing.Size(84, 34);
            this.btnS7ManualWrite.TabIndex = 4;
            this.btnS7ManualWrite.Text = "写 入";
            this.btnS7ManualWrite.UseVisualStyleBackColor = false;
            this.btnS7ManualWrite.Click += new System.EventHandler(this.BtnS7ManualWrite_Click);
            // 
            // btnS7ManualRead
            // 
            this.btnS7ManualRead.FlatAppearance.BorderSize = 0;
            this.btnS7ManualRead.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnS7ManualRead.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.btnS7ManualRead.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnS7ManualRead.Location = new System.Drawing.Point(586, 26);
            this.btnS7ManualRead.Name = "btnS7ManualRead";
            this.btnS7ManualRead.Size = new System.Drawing.Size(84, 34);
            this.btnS7ManualRead.TabIndex = 5;
            this.btnS7ManualRead.Text = "读 取";
            this.btnS7ManualRead.UseVisualStyleBackColor = true;
            this.btnS7ManualRead.Click += new System.EventHandler(this.BtnS7ManualRead_Click);
            // 
            // lblS7ManualResult
            // 
            this.lblS7ManualResult.AutoEllipsis = true;
            this.lblS7ManualResult.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblS7ManualResult.ForeColor = System.Drawing.Color.Gray;
            this.lblS7ManualResult.Location = new System.Drawing.Point(16, 72);
            this.lblS7ManualResult.Name = "lblS7ManualResult";
            this.lblS7ManualResult.Size = new System.Drawing.Size(736, 32);
            this.lblS7ManualResult.TabIndex = 6;
            this.lblS7ManualResult.Text = "（尚未操作）";
            // 
            // grpS7Help（联调说明：把现场最容易踩的规则写在界面上）
            // 
            this.grpS7Help.Controls.Add(this.lblS7Help);
            this.grpS7Help.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.grpS7Help.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.grpS7Help.Location = new System.Drawing.Point(8, 626);
            this.grpS7Help.Name = "grpS7Help";
            this.grpS7Help.Size = new System.Drawing.Size(768, 130);
            this.grpS7Help.TabIndex = 4;
            this.grpS7Help.TabStop = false;
            this.grpS7Help.Text = "联调要点（现场排查必读）";
            // 
            // lblS7Help
            // 
            this.lblS7Help.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.lblS7Help.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(100)))), ((int)(((byte)(100)))), ((int)(((byte)(100)))));
            this.lblS7Help.Location = new System.Drawing.Point(16, 26);
            this.lblS7Help.Name = "lblS7Help";
            this.lblS7Help.Size = new System.Drawing.Size(736, 96);
            this.lblS7Help.TabIndex = 0;
            this.lblS7Help.Text = "• 4 个布尔共享 DBB4200 的 D4200.0~.3：本页按位写（只改自己那一位），不会覆盖 MES 的位。\r\n• Barcord = BYTE[18] 纯 ASCII @DBB4204~4221：无 S7 String 头，第 1 字节即首字符，不足补 0x00。\r\n• Result = REAL 4 字节大端 @DBB4224~4227：OK=1.0（3F 80 00 00）、NG=2.0（40 00 00 00）、未出=0.0（全 0）。\r\n• 地址已实测为字节偏移（D4200 = DBB4200），不是字索引 8400；Barcord 与 Result 零重叠（4204+18=4222 ≤ 4224）。\r\n• MES_heartbeat / Read_compl 是 MES 写的位，只读取观察；本页写它们只用于验证地址语义，验证完请清零。";
            // 
            // DeveloperModeForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 19F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(840, 1000);
            this.Controls.Add(this.tabMain);
            this.Controls.Add(this.grpLog);
            this.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "DeveloperModeForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "开发者模式";
            this.grpAccount.ResumeLayout(false);
            this.grpAccount.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.dgvAccounts)).EndInit();
            this.grpCamera.ResumeLayout(false);
            this.grpCamera.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.picTestShot)).EndInit();
            this.grpScanner.ResumeLayout(false);
            this.grpScanner.PerformLayout();
            this.grpPlc.ResumeLayout(false);
            this.grpPlc.PerformLayout();
            this.grpLog.ResumeLayout(false);
            this.grpLog.PerformLayout();
            this.tabS7.ResumeLayout(false);
            this.grpS7Status.ResumeLayout(false);
            this.grpS7Status.PerformLayout();
            this.grpS7Signals.ResumeLayout(false);
            this.grpS7Signals.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.dgvS7Signals)).EndInit();
            this.grpS7Heartbeat.ResumeLayout(false);
            this.grpS7Heartbeat.PerformLayout();
            this.grpS7Manual.ResumeLayout(false);
            this.grpS7Manual.PerformLayout();
            this.grpS7Help.ResumeLayout(false);
            this.tabHmi.ResumeLayout(false);
            this.tabMain.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        // 设计器声明的字段（命名遵循匈牙利前缀规范：cmb/lbl/btn/txt）
        private GroupBox grpAccount;
        private DataGridView dgvAccounts;
        private DataGridViewTextBoxColumn colAccUser;
        private DataGridViewTextBoxColumn colAccRole;
        private DataGridViewTextBoxColumn colAccEnabled;
        private DataGridViewTextBoxColumn colAccPwd;
        private Label lblAccTip;
        private Label lblAccAccount;
        private Label lblNewPwd;
        private TextBox txtNewPwd;
        private Label lblNewPwd2;
        private TextBox txtNewPwd2;
        private Kaleidoscope.UI.WinForms.KxPillButton btnChangePwd;
        private GroupBox grpCamera;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbCamera;
        private Label lblCamState;
        private Kaleidoscope.UI.WinForms.KxPillButton btnTrigger;
        private Kaleidoscope.UI.WinForms.KxPillButton btnTriggerRead;
        private Label lblCamResult;
        private Kaleidoscope.UI.WinForms.KxPillButton btnReadProgramNo;
        private Label lblCurrentProgram;
        private Kaleidoscope.UI.WinForms.KxPillButton btnSwProg1;
        private Kaleidoscope.UI.WinForms.KxPillButton btnSwProg2;
        private GroupBox grpScanner;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbScanner;
        private Label lblScannerState;
        private Label lblScannerCode;
        private Kaleidoscope.UI.WinForms.KxPillButton btnScannerTrigger;
        private Kaleidoscope.UI.WinForms.KxPillButton btnShowScannerFail;
        private Label lblScannerHint;
        private GroupBox grpPlc;
        private Label lblPlcState;
        private Label lblOffset;
        private TextBox txtOffset;
        private Label lblOffsetTip;
        private Label lblReadAddrTip;
        private TextBox txtReadAddr;
        private Kaleidoscope.UI.WinForms.KxPillButton btnReadReg;
        private Label lblReadValTip;
        private TextBox txtReadVal;
        private Label lblWriteValTip;
        private TextBox txtWriteAddr;
        private TextBox txtWriteVal;
        private Kaleidoscope.UI.WinForms.KxPillButton btnWriteReg;
        private Kaleidoscope.UI.WinForms.KxPillButton btnReadScanReq;
        private Kaleidoscope.UI.WinForms.KxPillButton btnReadCamReq;
        private Label lblMoveVal;
        private Kaleidoscope.UI.WinForms.KxPillButton btnWriteModel;
        private TextBox txtModel;
        private Kaleidoscope.UI.WinForms.KxPillButton btnResScan0;
        private Kaleidoscope.UI.WinForms.KxPillButton btnResScan1;
        private Kaleidoscope.UI.WinForms.KxPillButton btnResScan2;
        private Kaleidoscope.UI.WinForms.KxPillButton btnResCamUp;
        private Kaleidoscope.UI.WinForms.KxPillButton btnResCamDown;
        private Kaleidoscope.UI.WinForms.KxPillButton btnResCamReset;
        private GroupBox grpLog;
        private TextBox txtLog;
        private PictureBox picTestShot;
        private Label lblTestImagePath;

        // ── V2.18.6 分页 + 西门子 PLC（S7-300 / MES 中转）测试页 ──
        private TabControl tabMain;
        private TabPage tabHmi;
        private TabPage tabS7;
        private GroupBox grpS7Status;
        private Label lblS7State;
        private Kaleidoscope.UI.WinForms.KxPillButton btnS7Connect;
        private CheckBox chkS7Suspend;
        private Label lblS7Config;
        private GroupBox grpS7Signals;
        private DataGridView dgvS7Signals;
        private DataGridViewTextBoxColumn colS7Name;
        private DataGridViewTextBoxColumn colS7MesName;
        private DataGridViewTextBoxColumn colS7Offset;
        private DataGridViewTextBoxColumn colS7Length;
        private DataGridViewTextBoxColumn colS7Kind;
        private DataGridViewTextBoxColumn colS7Value;
        private DataGridViewTextBoxColumn colS7Input;
        private DataGridViewButtonColumn colS7ReadBtn;
        private DataGridViewButtonColumn colS7WriteBtn;
        private Kaleidoscope.UI.WinForms.KxPillButton btnS7ReadAll;
        private Label lblS7SignalsTip;
        private GroupBox grpS7Heartbeat;
        private Kaleidoscope.UI.WinForms.KxPillButton btnS7Heartbeat;
        private Label lblS7HeartbeatState;
        private Label lblS7HeartbeatTip;
        private GroupBox grpS7Manual;
        private Label lblS7ManualOffset;
        private TextBox txtS7ManualOffset;
        private Label lblS7ManualHex;
        private TextBox txtS7ManualHex;
        private Kaleidoscope.UI.WinForms.KxPillButton btnS7ManualWrite;
        private Kaleidoscope.UI.WinForms.KxPillButton btnS7ManualRead;
        private Label lblS7ManualResult;
        private GroupBox grpS7Help;
        private Label lblS7Help;
    }
}