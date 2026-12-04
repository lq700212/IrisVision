using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// S7RelayConfigForm 的 Visual Studio 窗体设计器分部文件（自动生成风格，可手动维护/设计器微调）。
    /// 把窗体外观（横幅/输入框/按钮的布局、颜色、字体）全部放进设计器，
    /// 业务逻辑（预载配置、确定写回、取消关闭）在 S7RelayConfigForm.cs 中。
    ///
    /// 【界面布局】（风格对齐 ModelIndexEditForm / LoginForm：顶部蓝色横幅 + 白底 + 蓝色主按钮）
    ///   ┌────────────────────────────────────────────────────────────┐
    ///   │▓ S7-300 / MES 中转配置（pnlHeader 蓝色横幅，白字居中）    ▓│
    ///   ├────────────────────────────────────────────────────────────┤
    ///   │ [√] 启用 S7-300 中转   [ ] 详细写入日志   [√] 新件清零旧值   │
    ///   │ S7 IP:[19.87.6.50] CPU:[S7300▾] Rack:[0] Slot:[2]          │
    ///   │ DB 块号:[1] 超时(ms):[3000] 写入周期(ms):[200]             │
    ///   │ 心跳周期(ms):[1000]  条码最大长度:[18]                     │
    ///   │ ── DB1 地址（已实测 D4200=DBB4200；4 个布尔共享一个字节）──│
    ///   │ 布尔字节偏移:[4200]                                        │
    ///   │ PLC心跳位:[0] MES心跳位:[1] Ready位:[2] COMPLETE位:[3]     │
    ///   │ COMPLETE位:[3] 条码偏移:[4204] 判定偏移:[4224]             │
    ///   │ 结果发送:[整件汇总▾]  超长兜底(ms):[300000]                │
    ///   │ ┌──────────────────────────────────────────────────────┐   │
    ///   │ │说明：Barcord=String[18]（含 2 字节头）、Result=REAL   │   │
    ///   │ └──────────────────────────────────────────────────────┘   │
    ///   │ [btnCancel 取 消]                       [btnOk 确 定]      │
    ///   └────────────────────────────────────────────────────────────┘
    ///   对齐规则（同 ModelIndexEditForm）：确定按钮在右、取消在左，两者分别贴内容区左右边缘。
    /// </summary>
    partial class S7RelayConfigForm
    {
        private System.ComponentModel.IContainer components = null;

        /// <summary>清理正在使用的资源。</summary>
        /// <param name="disposing">为 true 时释放托管资源（含 COM 等）；为 false 时只释放非托管资源。</param>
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
            this.components = new System.ComponentModel.Container();
            this.pnlHeader = new System.Windows.Forms.Panel();
            this.lblBanner = new System.Windows.Forms.Label();
            this.chkEnabled = new System.Windows.Forms.CheckBox();
            this.chkVerboseLog = new System.Windows.Forms.CheckBox();
            this.chkClearOnNewPiece = new System.Windows.Forms.CheckBox();
            this.lblIp = new System.Windows.Forms.Label();
            this.txtIp = new System.Windows.Forms.TextBox();
            this.lblCpu = new System.Windows.Forms.Label();
            this.cmbCpu = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.lblRack = new System.Windows.Forms.Label();
            this.nudRack = new System.Windows.Forms.NumericUpDown();
            this.lblSlot = new System.Windows.Forms.Label();
            this.nudSlot = new System.Windows.Forms.NumericUpDown();
            this.lblDb = new System.Windows.Forms.Label();
            this.nudDb = new System.Windows.Forms.NumericUpDown();
            this.lblTimeout = new System.Windows.Forms.Label();
            this.nudTimeout = new System.Windows.Forms.NumericUpDown();
            this.lblWriteInterval = new System.Windows.Forms.Label();
            this.nudWriteInterval = new System.Windows.Forms.NumericUpDown();
            this.lblHeartbeat = new System.Windows.Forms.Label();
            this.nudHeartbeat = new System.Windows.Forms.NumericUpDown();
            this.lblBarcodeLen = new System.Windows.Forms.Label();
            this.nudBarcodeLen = new System.Windows.Forms.NumericUpDown();
            this.lblOffsetsTitle = new System.Windows.Forms.Label();
            this.lblBoolByteOffset = new System.Windows.Forms.Label();
            this.nudBoolByteOffset = new System.Windows.Forms.NumericUpDown();
            this.lblHbBit = new System.Windows.Forms.Label();
            this.nudHbBit = new System.Windows.Forms.NumericUpDown();
            this.lblMesHbBit = new System.Windows.Forms.Label();
            this.nudMesHbBit = new System.Windows.Forms.NumericUpDown();
            this.lblReadyBit = new System.Windows.Forms.Label();
            this.nudReadyBit = new System.Windows.Forms.NumericUpDown();
            this.lblCompleteBit = new System.Windows.Forms.Label();
            this.nudCompleteBit = new System.Windows.Forms.NumericUpDown();
            this.lblBarcodeOffset = new System.Windows.Forms.Label();
            this.nudBarcodeOffset = new System.Windows.Forms.NumericUpDown();
            this.lblResultOffset = new System.Windows.Forms.Label();
            this.nudResultOffset = new System.Windows.Forms.NumericUpDown();
            this.lblResultMode = new System.Windows.Forms.Label();
            this.cmbResultMode = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.lblAggregateIdle = new System.Windows.Forms.Label();
            this.nudAggregateIdle = new System.Windows.Forms.NumericUpDown();
            this.lblHint = new System.Windows.Forms.Label();
            this.btnOk = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnCancel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.tip = new System.Windows.Forms.ToolTip(this.components);
            ((System.ComponentModel.ISupportInitialize)(this.nudRack)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudSlot)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudDb)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudTimeout)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudWriteInterval)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudHeartbeat)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudBarcodeLen)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudBoolByteOffset)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudHbBit)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudMesHbBit)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudReadyBit)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudCompleteBit)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudBarcodeOffset)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudResultOffset)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudAggregateIdle)).BeginInit();
            this.pnlHeader.SuspendLayout();
            this.SuspendLayout();
            // 
            // pnlHeader
            // 顶部蓝色横幅（对齐 LoginForm/ModelIndexEditForm 同款主蓝）：固定高 52、深蓝底。
            // 
            this.pnlHeader.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.pnlHeader.Controls.Add(this.lblBanner);
            this.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlHeader.Location = new System.Drawing.Point(0, 0);
            this.pnlHeader.Name = "pnlHeader";
            this.pnlHeader.Size = new System.Drawing.Size(760, 52);
            this.pnlHeader.TabIndex = 0;
            // 
            // lblBanner
            // 
            this.lblBanner.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lblBanner.Font = new System.Drawing.Font("Microsoft YaHei", 14F, System.Drawing.FontStyle.Bold);
            this.lblBanner.ForeColor = System.Drawing.Color.White;
            this.lblBanner.Location = new System.Drawing.Point(0, 0);
            this.lblBanner.Name = "lblBanner";
            this.lblBanner.Size = new System.Drawing.Size(760, 52);
            this.lblBanner.TabIndex = 0;
            this.lblBanner.Text = "S7-300 / MES 中转配置";
            this.lblBanner.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // chkEnabled
            // 
            this.chkEnabled.AutoSize = true;
            this.chkEnabled.Location = new System.Drawing.Point(28, 70);
            this.chkEnabled.Name = "chkEnabled";
            this.chkEnabled.Size = new System.Drawing.Size(150, 24);
            this.chkEnabled.TabIndex = 1;
            this.chkEnabled.Text = "启用 S7-300 中转";
            this.tip.SetToolTip(this.chkEnabled, "是否启用 S7-300 / MES 中转。\r\n关闭后完全不建连、不写任何字节（现场没有 S7-300 的机器关掉即可，避免日志刷\"连不上\"）。");
            this.chkEnabled.UseVisualStyleBackColor = true;
            // 
            // chkVerboseLog
            // 
            this.chkVerboseLog.AutoSize = true;
            this.chkVerboseLog.Location = new System.Drawing.Point(200, 70);
            this.chkVerboseLog.Name = "chkVerboseLog";
            this.chkVerboseLog.Size = new System.Drawing.Size(180, 24);
            this.chkVerboseLog.TabIndex = 2;
            this.chkVerboseLog.Text = "详细写入日志（排查用）";
            this.tip.SetToolTip(this.chkVerboseLog, "勾选后逐信号记录写入日志（PLC心跳/Read_ready/条码/判定，含原始字节），用于现场排查 MES 收不到数据。\r\n心跳每秒一条，排查完请取消勾选，避免日志文件过大。");
            this.chkVerboseLog.UseVisualStyleBackColor = true;
            // 
            // chkClearOnNewPiece
            // V2.18.11：新件开始时把 DB1 上残留的上一件旧结论清零（写本件 SN + Result=0，不置 READY）。
            // 
            this.chkClearOnNewPiece.AutoSize = true;
            this.chkClearOnNewPiece.Checked = true;
            this.chkClearOnNewPiece.CheckState = System.Windows.Forms.CheckState.Checked;
            this.chkClearOnNewPiece.Location = new System.Drawing.Point(420, 70);
            this.chkClearOnNewPiece.Name = "chkClearOnNewPiece";
            this.chkClearOnNewPiece.Size = new System.Drawing.Size(180, 24);
            this.chkClearOnNewPiece.TabIndex = 3;
            this.chkClearOnNewPiece.Text = "新件清零 DB1 旧值";
            this.tip.SetToolTip(this.chkClearOnNewPiece,
                "新件扫码开始后，把 DB1 上残留的上一件条码/判定换成\"本件 SN + Result=0（未出）\"，不置 Read_ready。\r\n" +
                "作用：新件检测期间（还没拍完），现场用 OPC/触摸屏看 DB1 不会误以为\"新件已经有结果了\"。\r\n" +
                "安全边界：MES 还没取走上一件（Read_ready=1）或有待发送件时自动跳过，绝不会覆盖未取走的数据。\r\n" +
                "仅\"整件汇总\"模式生效；规范 MES 只在 Read_ready=1 时读，清零对它完全无感。");
            this.chkClearOnNewPiece.UseVisualStyleBackColor = true;
            // 
            // lblIp
            // 
            this.lblIp.AutoSize = true;
            this.lblIp.Location = new System.Drawing.Point(28, 110);
            this.lblIp.Name = "lblIp";
            this.lblIp.Size = new System.Drawing.Size(58, 20);
            this.lblIp.TabIndex = 2;
            this.lblIp.Text = "S7 IP:";
            // 
            // txtIp
            // 
            this.txtIp.Location = new System.Drawing.Point(130, 107);
            this.txtIp.Name = "txtIp";
            this.txtIp.Size = new System.Drawing.Size(130, 25);
            this.txtIp.TabIndex = 3;
            this.tip.SetToolTip(this.txtIp, "S7-300 的 IP（现场默认 19.87.6.50）。\r\n上位机与 S7-300 同网段时直连该地址；若上位机只能走路由器，填路由器 WAN 口（192.168.115.218），Rack/Slot 不变。");
            // 
            // lblCpu
            // 
            this.lblCpu.AutoSize = true;
            this.lblCpu.Location = new System.Drawing.Point(280, 110);
            this.lblCpu.Name = "lblCpu";
            this.lblCpu.Size = new System.Drawing.Size(44, 20);
            this.lblCpu.TabIndex = 4;
            this.lblCpu.Text = "CPU:";
            // 
            // cmbCpu
            // 
            this.cmbCpu.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbCpu.FormattingEnabled = true;
            this.cmbCpu.Items.AddRange(new object[] {
            "S7300",
            "S7400",
            "S71200",
            "S71500",
            "S7200"});
            this.cmbCpu.Location = new System.Drawing.Point(330, 107);
            this.cmbCpu.Name = "cmbCpu";
            this.cmbCpu.Size = new System.Drawing.Size(110, 28);
            this.cmbCpu.TabIndex = 5;
            this.tip.SetToolTip(this.cmbCpu, "CPU 类型（现场 S7-300 固定选 S7300）。");
            // 
            // lblRack
            // 
            this.lblRack.AutoSize = true;
            this.lblRack.Location = new System.Drawing.Point(460, 110);
            this.lblRack.Name = "lblRack";
            this.lblRack.Size = new System.Drawing.Size(44, 20);
            this.lblRack.TabIndex = 6;
            this.lblRack.Text = "Rack:";
            // 
            // nudRack
            // 
            this.nudRack.Location = new System.Drawing.Point(510, 107);
            this.nudRack.Maximum = new decimal(new int[] { 7, 0, 0, 0 });
            this.nudRack.Name = "nudRack";
            this.nudRack.Size = new System.Drawing.Size(60, 25);
            this.nudRack.TabIndex = 7;
            this.tip.SetToolTip(this.nudRack, "机架号（S7-300 固定 0）。");
            // 
            // lblSlot
            // 
            this.lblSlot.AutoSize = true;
            this.lblSlot.Location = new System.Drawing.Point(590, 110);
            this.lblSlot.Name = "lblSlot";
            this.lblSlot.Size = new System.Drawing.Size(40, 20);
            this.lblSlot.TabIndex = 8;
            this.lblSlot.Text = "Slot:";
            // 
            // nudSlot
            // 
            this.nudSlot.Location = new System.Drawing.Point(636, 107);
            this.nudSlot.Maximum = new decimal(new int[] { 31, 0, 0, 0 });
            this.nudSlot.Name = "nudSlot";
            this.nudSlot.Size = new System.Drawing.Size(60, 25);
            this.nudSlot.TabIndex = 9;
            this.tip.SetToolTip(this.nudSlot, "槽号。\r\n⚠️ S7-300 的 CPU 固定在 2 号槽——填 1 会报 Configuration Error（现场已实测：Slot 改 2 后 MES 变 Good）。");
            // 
            // lblDb
            // 
            this.lblDb.AutoSize = true;
            this.lblDb.Location = new System.Drawing.Point(28, 150);
            this.lblDb.Name = "lblDb";
            this.lblDb.Size = new System.Drawing.Size(72, 20);
            this.lblDb.TabIndex = 10;
            this.lblDb.Text = "DB 块号:";
            // 
            // nudDb
            // 
            this.nudDb.Location = new System.Drawing.Point(130, 147);
            this.nudDb.Maximum = new decimal(new int[] { 65535, 0, 0, 0 });
            this.nudDb.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.nudDb.Name = "nudDb";
            this.nudDb.Size = new System.Drawing.Size(80, 25);
            this.nudDb.TabIndex = 11;
            this.tip.SetToolTip(this.nudDb, "数据块号（现场固定 DB1，结构必须是 Array[0..8431] of Byte）。");
            // 
            // lblTimeout
            // 
            this.lblTimeout.AutoSize = true;
            this.lblTimeout.Location = new System.Drawing.Point(230, 150);
            this.lblTimeout.Name = "lblTimeout";
            this.lblTimeout.Size = new System.Drawing.Size(72, 20);
            this.lblTimeout.TabIndex = 12;
            this.lblTimeout.Text = "超时(ms):";
            // 
            // nudTimeout
            // 
            this.nudTimeout.Increment = new decimal(new int[] { 100, 0, 0, 0 });
            this.nudTimeout.Location = new System.Drawing.Point(330, 147);
            this.nudTimeout.Maximum = new decimal(new int[] { 30000, 0, 0, 0 });
            this.nudTimeout.Minimum = new decimal(new int[] { 500, 0, 0, 0 });
            this.nudTimeout.Name = "nudTimeout";
            this.nudTimeout.Size = new System.Drawing.Size(90, 25);
            this.nudTimeout.TabIndex = 13;
            this.tip.SetToolTip(this.nudTimeout, "连接与读写超时（毫秒，指南 6.1 要求 3 秒 = 3000）。");
            // 
            // lblWriteInterval
            // 
            this.lblWriteInterval.AutoSize = true;
            this.lblWriteInterval.Location = new System.Drawing.Point(440, 150);
            this.lblWriteInterval.Name = "lblWriteInterval";
            this.lblWriteInterval.Size = new System.Drawing.Size(92, 20);
            this.lblWriteInterval.TabIndex = 14;
            this.lblWriteInterval.Text = "写入周期(ms):";
            // 
            // nudWriteInterval
            // 
            this.nudWriteInterval.Increment = new decimal(new int[] { 50, 0, 0, 0 });
            this.nudWriteInterval.Location = new System.Drawing.Point(546, 147);
            this.nudWriteInterval.Maximum = new decimal(new int[] { 5000, 0, 0, 0 });
            this.nudWriteInterval.Minimum = new decimal(new int[] { 100, 0, 0, 0 });
            this.nudWriteInterval.Name = "nudWriteInterval";
            this.nudWriteInterval.Size = new System.Drawing.Size(90, 25);
            this.nudWriteInterval.TabIndex = 15;
            this.tip.SetToolTip(this.nudWriteInterval, "后台写 S7 的周期（毫秒，指南 6.2 建议 200~500，默认 200）。\r\n采集与写入解耦：业务只更新缓存，写失败不影响生产。");
            // 
            // lblHeartbeat
            // 
            this.lblHeartbeat.AutoSize = true;
            this.lblHeartbeat.Location = new System.Drawing.Point(28, 190);
            this.lblHeartbeat.Name = "lblHeartbeat";
            this.lblHeartbeat.Size = new System.Drawing.Size(92, 20);
            this.lblHeartbeat.TabIndex = 16;
            this.lblHeartbeat.Text = "心跳周期(ms):";
            // 
            // nudHeartbeat
            // 
            this.nudHeartbeat.Increment = new decimal(new int[] { 100, 0, 0, 0 });
            this.nudHeartbeat.Location = new System.Drawing.Point(130, 187);
            this.nudHeartbeat.Maximum = new decimal(new int[] { 60000, 0, 0, 0 });
            this.nudHeartbeat.Minimum = new decimal(new int[] { 200, 0, 0, 0 });
            this.nudHeartbeat.Name = "nudHeartbeat";
            this.nudHeartbeat.Size = new System.Drawing.Size(90, 25);
            this.nudHeartbeat.TabIndex = 17;
            this.tip.SetToolTip(this.nudHeartbeat, "PLC_heartbeat 翻转周期（毫秒，指南 5.3 建议每 1 秒翻转一次 = 1000）。");
            // 
            // lblBarcodeLen
            // 
            this.lblBarcodeLen.AutoSize = true;
            this.lblBarcodeLen.Location = new System.Drawing.Point(250, 190);
            this.lblBarcodeLen.Name = "lblBarcodeLen";
            this.lblBarcodeLen.Size = new System.Drawing.Size(92, 20);
            this.lblBarcodeLen.TabIndex = 18;
            this.lblBarcodeLen.Text = "条码最大长度:";
            // 
            // nudBarcodeLen
            // 
            this.nudBarcodeLen.Location = new System.Drawing.Point(350, 187);
            this.nudBarcodeLen.Maximum = new decimal(new int[] { 18, 0, 0, 0 });
            this.nudBarcodeLen.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.nudBarcodeLen.Name = "nudBarcodeLen";
            this.nudBarcodeLen.Size = new System.Drawing.Size(70, 25);
            this.nudBarcodeLen.TabIndex = 19;
            this.tip.SetToolTip(this.nudBarcodeLen, "Barcord 写入 DB1 的字节数（默认 18 = MES 点表 BYTE[18]）。\r\n纯 ASCII 一字符一字节、无 S7 String 头：18 就是最多 18 个字符。\r\n上位机按本值定长写（不足补 0，清掉上一件的长尾巴），超长硬截断并记 WARN。");
            // 
            // lblOffsetsTitle
            // 
            this.lblOffsetsTitle.AutoSize = true;
            this.lblOffsetsTitle.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.lblOffsetsTitle.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblOffsetsTitle.Location = new System.Drawing.Point(24, 228);
            this.lblOffsetsTitle.Name = "lblOffsetsTitle";
            this.lblOffsetsTitle.Size = new System.Drawing.Size(330, 20);
            this.lblOffsetsTitle.TabIndex = 20;
            this.lblOffsetsTitle.Text = "DB1 地址（已实测：D4200 = DBB4200，不是字索引 8400）";
            // 
            // lblBoolByteOffset
            // V2.18.7：4 个布尔共享同一个字节（MES 点表 D4200.0~D4200.3）。
            // 
            this.lblBoolByteOffset.AutoSize = true;
            this.lblBoolByteOffset.Location = new System.Drawing.Point(28, 262);
            this.lblBoolByteOffset.Name = "lblBoolByteOffset";
            this.lblBoolByteOffset.Size = new System.Drawing.Size(96, 20);
            this.lblBoolByteOffset.TabIndex = 21;
            this.lblBoolByteOffset.Text = "布尔字节偏移:";
            // 
            // nudBoolByteOffset
            // 
            this.nudBoolByteOffset.Location = new System.Drawing.Point(140, 259);
            this.nudBoolByteOffset.Maximum = new decimal(new int[] { 8431, 0, 0, 0 });
            this.nudBoolByteOffset.Name = "nudBoolByteOffset";
            this.nudBoolByteOffset.Size = new System.Drawing.Size(80, 25);
            this.nudBoolByteOffset.TabIndex = 22;
            this.tip.SetToolTip(this.nudBoolByteOffset, "4 个布尔信号共享的 DB1 字节偏移（默认 4200 = DBB4200）。\r\n【实测依据】写 DBB4200=0x02 → MES 的 MES_heartbit 变 1；0x04 → READY=1；0x08 → COMPLETE=1。\r\n若写 8400 则 MES 完全无反应——D 号就是字节偏移，不是字索引。");
            // 
            // lblHbBit
            // 
            this.lblHbBit.AutoSize = true;
            this.lblHbBit.Location = new System.Drawing.Point(250, 262);
            this.lblHbBit.Name = "lblHbBit";
            this.lblHbBit.Size = new System.Drawing.Size(76, 20);
            this.lblHbBit.TabIndex = 23;
            this.lblHbBit.Text = "PLC心跳位:";
            // 
            // nudHbBit
            // 
            this.nudHbBit.Location = new System.Drawing.Point(340, 259);
            this.nudHbBit.Maximum = new decimal(new int[] { 7, 0, 0, 0 });
            this.nudHbBit.Name = "nudHbBit";
            this.nudHbBit.Size = new System.Drawing.Size(50, 25);
            this.nudHbBit.TabIndex = 24;
            this.tip.SetToolTip(this.nudHbBit, "PLC_heartbeat 在布尔字节中的位号（默认 0 = D4200.0）。\r\n上位机按心跳周期翻转这一位，走 S7 位地址写（DB1.DBX4200.0），\r\n只改本位、不覆盖 MES 写的其它 3 位。");
            // 
            // lblMesHbBit
            // 
            this.lblMesHbBit.AutoSize = true;
            this.lblMesHbBit.Location = new System.Drawing.Point(410, 262);
            this.lblMesHbBit.Name = "lblMesHbBit";
            this.lblMesHbBit.Size = new System.Drawing.Size(76, 20);
            this.lblMesHbBit.TabIndex = 25;
            this.lblMesHbBit.Text = "MES心跳位:";
            // 
            // nudMesHbBit
            // 
            this.nudMesHbBit.Location = new System.Drawing.Point(500, 259);
            this.nudMesHbBit.Maximum = new decimal(new int[] { 7, 0, 0, 0 });
            this.nudMesHbBit.Name = "nudMesHbBit";
            this.nudMesHbBit.Size = new System.Drawing.Size(50, 25);
            this.nudMesHbBit.TabIndex = 26;
            this.tip.SetToolTip(this.nudMesHbBit, "MES_heartbeat 位号（默认 1 = D4200.1）。\r\n【只读】该位由 MES 翻转，上位机只读不写（指南 7.3 注意 1）。");
            // 
            // lblReadyBit
            // 
            this.lblReadyBit.AutoSize = true;
            this.lblReadyBit.Location = new System.Drawing.Point(580, 262);
            this.lblReadyBit.Name = "lblReadyBit";
            this.lblReadyBit.Size = new System.Drawing.Size(86, 20);
            this.lblReadyBit.TabIndex = 27;
            this.lblReadyBit.Text = "Read_ready位:";
            // 
            // nudReadyBit
            // 
            this.nudReadyBit.Location = new System.Drawing.Point(682, 259);
            this.nudReadyBit.Maximum = new decimal(new int[] { 7, 0, 0, 0 });
            this.nudReadyBit.Name = "nudReadyBit";
            this.nudReadyBit.Size = new System.Drawing.Size(50, 25);
            this.nudReadyBit.TabIndex = 28;
            this.tip.SetToolTip(this.nudReadyBit, "Read_ready 位号（默认 2 = D4200.2）。\r\n新数据就绪时置 1；MES 读完后把 COMPLETE 位置 1，上位机见到再清本位。");
            // 
            // lblCompleteBit
            // 
            this.lblCompleteBit.AutoSize = true;
            this.lblCompleteBit.Location = new System.Drawing.Point(28, 300);
            this.lblCompleteBit.Name = "lblCompleteBit";
            this.lblCompleteBit.Size = new System.Drawing.Size(86, 20);
            this.lblCompleteBit.TabIndex = 29;
            this.lblCompleteBit.Text = "COMPLETE位:";
            // 
            // nudCompleteBit
            // 
            this.nudCompleteBit.Location = new System.Drawing.Point(140, 297);
            this.nudCompleteBit.Maximum = new decimal(new int[] { 7, 0, 0, 0 });
            this.nudCompleteBit.Name = "nudCompleteBit";
            this.nudCompleteBit.Size = new System.Drawing.Size(50, 25);
            this.nudCompleteBit.TabIndex = 30;
            this.tip.SetToolTip(this.nudCompleteBit, "Read_compl(COMPLETE) 位号（默认 3 = D4200.3）。\r\n【只读】该位由 MES 写入，上位机读到 1 即清 Read_ready 位。");
            // 
            // lblBarcodeOffset
            // 
            this.lblBarcodeOffset.AutoSize = true;
            this.lblBarcodeOffset.Location = new System.Drawing.Point(230, 300);
            this.lblBarcodeOffset.Name = "lblBarcodeOffset";
            this.lblBarcodeOffset.Size = new System.Drawing.Size(72, 20);
            this.lblBarcodeOffset.TabIndex = 31;
            this.lblBarcodeOffset.Text = "条码偏移:";
            // 
            // nudBarcodeOffset
            // 
            this.nudBarcodeOffset.Location = new System.Drawing.Point(312, 297);
            this.nudBarcodeOffset.Maximum = new decimal(new int[] { 8431, 0, 0, 0 });
            this.nudBarcodeOffset.Name = "nudBarcodeOffset";
            this.nudBarcodeOffset.Size = new System.Drawing.Size(80, 25);
            this.nudBarcodeOffset.TabIndex = 32;
            this.tip.SetToolTip(this.nudBarcodeOffset, "Barcord 起始字节偏移（MES 点表 D4204，默认 4204）。\r\n按 BYTE[18] 纯 ASCII 写：没有 S7 String 头，第 1 字节就是条码首字符，\r\n占 DBB4204~4221（18 字节，不足补 0）。\r\n⚠️ 必须保证「条码偏移 + 条码长度 ≤ 判定偏移」，否则 Result 会覆盖条码尾部。");
            // 
            // lblResultOffset
            // 
            this.lblResultOffset.AutoSize = true;
            this.lblResultOffset.Location = new System.Drawing.Point(412, 300);
            this.lblResultOffset.Name = "lblResultOffset";
            this.lblResultOffset.Size = new System.Drawing.Size(72, 20);
            this.lblResultOffset.TabIndex = 33;
            this.lblResultOffset.Text = "判定偏移:";
            // 
            // nudResultOffset
            // 
            this.nudResultOffset.Location = new System.Drawing.Point(500, 297);
            this.nudResultOffset.Maximum = new decimal(new int[] { 8431, 0, 0, 0 });
            this.nudResultOffset.Name = "nudResultOffset";
            this.nudResultOffset.Size = new System.Drawing.Size(80, 25);
            this.nudResultOffset.TabIndex = 34;
            this.tip.SetToolTip(this.nudResultOffset, "Result 的 REAL 起始字节偏移（MES 新地址 D4224，默认 4224）。\r\n写 4 字节大端 IEEE754：OK=1.0 → {3F 80 00 00}、NG=2.0 → {40 00 00 00}、未出=0.0 → {00 00 00 00}。\r\n【为什么是 4224】原 4214 与 Barcord（4204 起 18 字节到 4221）重叠，客户已确认 Result 后移；\r\nBarcord 保持 4204 不动。");
            // 
            // lblResultMode
            // 结果发送粒度（V2.18.1）：决定"一个工件往 MES 发几条"。
            // 
            this.lblResultMode.AutoSize = true;
            this.lblResultMode.Location = new System.Drawing.Point(28, 342);
            this.lblResultMode.Name = "lblResultMode";
            this.lblResultMode.Size = new System.Drawing.Size(72, 20);
            this.lblResultMode.TabIndex = 35;
            this.lblResultMode.Text = "结果发送:";
            // 
            // cmbResultMode
            // 
            this.cmbResultMode.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbResultMode.FormattingEnabled = true;
            this.cmbResultMode.Items.AddRange(new object[] {
            "整件汇总（一条）",
            "分点位（每点位一条）"});
            this.cmbResultMode.Location = new System.Drawing.Point(140, 339);
            this.cmbResultMode.Name = "cmbResultMode";
            this.cmbResultMode.Size = new System.Drawing.Size(160, 28);
            this.cmbResultMode.TabIndex = 36;
            this.tip.SetToolTip(this.cmbResultMode,
                "一个工件往 MES 发几条判定：\r\n" +
                "【整件汇总（默认）】所有点位拍完后只发一条，任一点位 NG 则整件 NG（NG 优先）。\r\n" +
                "  MES 看到\"一件产品一条记录\"，良率统计准确。\r\n" +
                "【分点位】每个点位判定后立即发一条（同 SN 多条、后写覆盖前写）。\r\n" +
                "  ⚠️ MES 只有一个 Result 地址、没有点位维度——选它时 MES 只能看到最后写入的那个点位，\r\n" +
                "  中间点位的 NG 会被后续 OK 覆盖。需要逐点位留痕必须由 MES 方扩展点表。");
            // 
            // lblAggregateIdle
            // 超长兜底（仅"整件汇总"模式生效；正常结算靠"应检点位集合到齐"，这个值只兜异常）
            // 
            this.lblAggregateIdle.AutoSize = true;
            this.lblAggregateIdle.Location = new System.Drawing.Point(340, 342);
            this.lblAggregateIdle.Name = "lblAggregateIdle";
            this.lblAggregateIdle.Size = new System.Drawing.Size(110, 20);
            this.lblAggregateIdle.TabIndex = 37;
            this.lblAggregateIdle.Text = "超长兜底(ms):";
            // 
            // nudAggregateIdle
            // 
            this.nudAggregateIdle.Increment = new decimal(new int[] { 1000, 0, 0, 0 });
            this.nudAggregateIdle.Location = new System.Drawing.Point(462, 339);
            this.nudAggregateIdle.Maximum = new decimal(new int[] { 3600000, 0, 0, 0 });
            this.nudAggregateIdle.Minimum = new decimal(new int[] { 500, 0, 0, 0 });
            this.nudAggregateIdle.Name = "nudAggregateIdle";
            this.nudAggregateIdle.Size = new System.Drawing.Size(110, 25);
            this.nudAggregateIdle.TabIndex = 38;
            this.tip.SetToolTip(this.nudAggregateIdle,
                "仅\"整件汇总\"模式生效（默认 300000ms = 5 分钟）。\r\n" +
                "这是【最后一道自愈】，正常生产不应触发：\r\n" +
                "整件结算主判据是\"本件应检点位全部到齐\"，正常一件拍完立即发 MES；\r\n" +
                "只有这一件彻底没人管了（相机全坏/产线散场/PLC 永久漏发点位），\r\n" +
                "距最后一个点位超过本值才按已攒结果结算（NG 优先），保证 MES 最终能收到。\r\n" +
                "⚠️ 不要调小：现场暂停（打手动/光栅被挡）时 PLC 不再发点位，\r\n" +
                "调小会导致\"只拍了前几个点位\"的结果被提前发给 MES，且恢复后无法修正。");
            // 
            // lblHint
            // 
            this.lblHint.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.lblHint.Font = new System.Drawing.Font("Microsoft YaHei", 9F);
            this.lblHint.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblHint.Location = new System.Drawing.Point(28, 400);
            this.lblHint.Name = "lblHint";
            this.lblHint.Padding = new System.Windows.Forms.Padding(10, 8, 10, 8);
            this.lblHint.Size = new System.Drawing.Size(710, 68);
            this.lblHint.TabIndex = 39;
            this.lblHint.Text = "数据口径（V2.18.8 定稿）：Barcord = BYTE[18] 纯 ASCII（无 S7 String 头，DBB4204~4221，不足补 0）；Result = REAL 4 字节大端 @DBB4224~4227（OK=1.0 / NG=2.0 / 未出=0.0）。\r\n布尔 4 个共享 DBB4200 的 D4200.0~.3，上位机按位写（DB1.DBX4200.n）——只改自己那一位，不会覆盖 MES 的 MES_heartbeat/COMPLETE。";
            // 
            // btnOk
            // 
            this.btnOk.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnOk.FlatAppearance.BorderSize = 0;
            this.btnOk.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnOk.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnOk.ForeColor = System.Drawing.Color.White;
            this.btnOk.Location = new System.Drawing.Point(634, 486);
            this.btnOk.Name = "btnOk";
            this.btnOk.Size = new System.Drawing.Size(104, 38);
            this.btnOk.TabIndex = 40;
            this.btnOk.Text = "确  定";
            this.btnOk.UseVisualStyleBackColor = false;
            // 
            // btnCancel
            // 
            this.btnCancel.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(236)))), ((int)(((byte)(240)))), ((int)(((byte)(245)))));
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.FlatAppearance.BorderSize = 0;
            this.btnCancel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnCancel.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.btnCancel.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.btnCancel.Location = new System.Drawing.Point(28, 486);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(104, 38);
            this.btnCancel.TabIndex = 41;
            this.btnCancel.Text = "取  消";
            this.btnCancel.UseVisualStyleBackColor = false;
            // 
            // tip
            // 
            this.tip.AutoPopDelay = 10000;
            this.tip.InitialDelay = 400;
            this.tip.ReshowDelay = 100;
            this.tip.ShowAlways = true;
            // 
            // S7RelayConfigForm
            // 
            this.AcceptButton = this.btnOk;
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 19F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.btnCancel;
            this.ClientSize = new System.Drawing.Size(760, 542);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOk);
            this.Controls.Add(this.lblHint);
            this.Controls.Add(this.nudAggregateIdle);
            this.Controls.Add(this.lblAggregateIdle);
            this.Controls.Add(this.cmbResultMode);
            this.Controls.Add(this.lblResultMode);
            this.Controls.Add(this.nudResultOffset);
            this.Controls.Add(this.lblResultOffset);
            this.Controls.Add(this.nudBarcodeOffset);
            this.Controls.Add(this.lblBarcodeOffset);
            this.Controls.Add(this.nudCompleteBit);
            this.Controls.Add(this.lblCompleteBit);
            this.Controls.Add(this.nudReadyBit);
            this.Controls.Add(this.lblReadyBit);
            this.Controls.Add(this.nudMesHbBit);
            this.Controls.Add(this.lblMesHbBit);
            this.Controls.Add(this.nudHbBit);
            this.Controls.Add(this.lblHbBit);
            this.Controls.Add(this.nudBoolByteOffset);
            this.Controls.Add(this.lblBoolByteOffset);
            this.Controls.Add(this.lblOffsetsTitle);
            this.Controls.Add(this.nudBarcodeLen);
            this.Controls.Add(this.lblBarcodeLen);
            this.Controls.Add(this.nudHeartbeat);
            this.Controls.Add(this.lblHeartbeat);
            this.Controls.Add(this.nudWriteInterval);
            this.Controls.Add(this.lblWriteInterval);
            this.Controls.Add(this.nudTimeout);
            this.Controls.Add(this.lblTimeout);
            this.Controls.Add(this.nudDb);
            this.Controls.Add(this.lblDb);
            this.Controls.Add(this.nudSlot);
            this.Controls.Add(this.lblSlot);
            this.Controls.Add(this.nudRack);
            this.Controls.Add(this.lblRack);
            this.Controls.Add(this.cmbCpu);
            this.Controls.Add(this.lblCpu);
            this.Controls.Add(this.txtIp);
            this.Controls.Add(this.lblIp);
            this.Controls.Add(this.chkEnabled);
            this.Controls.Add(this.chkVerboseLog);
            this.Controls.Add(this.chkClearOnNewPiece);
            this.Controls.Add(this.pnlHeader);
            this.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "S7RelayConfigForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "S7-300 / MES 中转配置";
            ((System.ComponentModel.ISupportInitialize)(this.nudRack)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudSlot)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudDb)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudTimeout)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudWriteInterval)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudHeartbeat)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudBarcodeLen)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudBoolByteOffset)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudHbBit)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudMesHbBit)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudReadyBit)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudCompleteBit)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudBarcodeOffset)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudResultOffset)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.nudAggregateIdle)).EndInit();
            this.pnlHeader.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        // 设计器声明的字段（视觉化拖拽所需；命名遵循匈牙利前缀规范）
        private Panel pnlHeader;
        private Label lblBanner;
        private CheckBox chkEnabled;
        private CheckBox chkVerboseLog;
        private CheckBox chkClearOnNewPiece;
        private Label lblIp;
        private TextBox txtIp;
        private Label lblCpu;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbCpu;
        private Label lblRack;
        private NumericUpDown nudRack;
        private Label lblSlot;
        private NumericUpDown nudSlot;
        private Label lblDb;
        private NumericUpDown nudDb;
        private Label lblTimeout;
        private NumericUpDown nudTimeout;
        private Label lblWriteInterval;
        private NumericUpDown nudWriteInterval;
        private Label lblHeartbeat;
        private NumericUpDown nudHeartbeat;
        private Label lblBarcodeLen;
        private NumericUpDown nudBarcodeLen;
        private Label lblOffsetsTitle;
        private Label lblBoolByteOffset;
        private NumericUpDown nudBoolByteOffset;
        private Label lblHbBit;
        private NumericUpDown nudHbBit;
        private Label lblMesHbBit;
        private NumericUpDown nudMesHbBit;
        private Label lblReadyBit;
        private NumericUpDown nudReadyBit;
        private Label lblCompleteBit;
        private NumericUpDown nudCompleteBit;
        private Label lblBarcodeOffset;
        private NumericUpDown nudBarcodeOffset;
        private Label lblResultOffset;
        private NumericUpDown nudResultOffset;
        private Label lblResultMode;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbResultMode;
        private Label lblAggregateIdle;
        private NumericUpDown nudAggregateIdle;
        private Label lblHint;
        private Kaleidoscope.UI.WinForms.KxPillButton btnOk;
        private Kaleidoscope.UI.WinForms.KxPillButton btnCancel;
        private ToolTip tip;
    }
}
