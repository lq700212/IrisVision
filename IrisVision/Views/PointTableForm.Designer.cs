using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// PointTableForm 的窗体设计器分部文件（V2.18.53 新增）。
    /// 外观全部在这里（横幅/说明行/表格/底部按钮），业务逻辑在 PointTableForm.cs。
    ///
    /// 【界面布局】（风格对齐 ModelIndexEditForm：顶部蓝色横幅 + 白底 + 蓝色主按钮）
    ///   ┌──────────────────────────────────────────────────────────────┐
    ///   │▓ 点位表 - U171-A（pnlHeader 蓝色横幅，白字居中）            ▓│
    ///   ├──────────────────────────────────────────────────────────────┤
    ///   │ 逐行维护点位与程序号；点【保存】才生效，取消不改动。          │
    ///   │ [新增行] [删除选中]                        共 21 个点位      │
    ///   │ ┌────────┬────────┬────────┬──────────┐                      │
    ///   │ │ 相机   │ 点位号 │ 程序号 │ 所在窗口 │                      │
    ///   │ ├────────┼────────┼────────┼──────────┤                      │
    ///   │ │ 上相机 │   1    │ 不切换 │  窗口 1  │ ← 每行=一个点位      │
    ///   │ │ 上相机 │   2    │   P000 │  窗口 2  │   可增删、可直改     │
    ///   │ └────────┴────────┴────────┴──────────┘                      │
    ///   ├──────────────────────────────────────────────────────────────┤
    ///   │ [取消]                                              [保存]   │
    ///   └──────────────────────────────────────────────────────────────┘
    ///
    /// 【Dock 链与添加顺序（WinForms 红线）】
    ///   先 Add pnlGrid(Fill) → pnlFooter(Bottom) → pnlTool(Top) → pnlHeader(Top)。
    ///   WinForms 按 Controls 索引**从大到小**依次扣边，索引最大的 pnlHeader 先扣顶部、
    ///   pnlTool 次之，标题栏永远在最上面；顺序反了会出现"说明行盖住横幅"。
    ///
    /// 【列宽用 Fill（V2.18.47 口径）】
    ///   DataGridView 列宽是固定像素、不随 UiLayout.FitDialog 的 Control.Scale 缩放，
    ///   写死 Width 在大屏放大后会留出白条 —— 一律 FillWeight 分满整表宽。
    /// </summary>
    partial class PointTableForm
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

        /// <summary>设计器支持所需的方法 - 不要修改此方法的内容。</summary>
        private void InitializeComponent()
        {
            this.pnlHeader = new System.Windows.Forms.Panel();
            this.lblBanner = new System.Windows.Forms.Label();
            this.pnlTool = new System.Windows.Forms.Panel();
            this.lblTip = new System.Windows.Forms.Label();
            this.btnAddRow = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnDelRow = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblSummary = new System.Windows.Forms.Label();
            this.pnlGrid = new System.Windows.Forms.Panel();
            this.grid = new System.Windows.Forms.DataGridView();
            this.colCamera = new System.Windows.Forms.DataGridViewComboBoxColumn();
            this.colStation = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colProgram = new System.Windows.Forms.DataGridViewComboBoxColumn();
            this.colWindow = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.pnlFooter = new System.Windows.Forms.Panel();
            this.btnCancel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnSave = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.pnlHeader.SuspendLayout();
            this.pnlTool.SuspendLayout();
            this.pnlGrid.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.grid)).BeginInit();
            this.pnlFooter.SuspendLayout();
            this.SuspendLayout();
            //
            // pnlHeader
            // 顶部蓝色横幅（与 LoginForm/ModelIndexEditForm 同款主蓝）：固定高 52，
            // 一眼看出"这是个配置对话框"。Tag 打 HeaderTag，供 UiRound.FindDialogHeader
            // 识别为"已有自绘标题栏"——否则补标题栏会把这条横幅顶下去（V2.18.18 红线）。
            //
            this.pnlHeader.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.pnlHeader.Controls.Add(this.lblBanner);
            this.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlHeader.Location = new System.Drawing.Point(0, 0);
            this.pnlHeader.Name = "pnlHeader";
            this.pnlHeader.Size = new System.Drawing.Size(980, 52);
            this.pnlHeader.TabIndex = 0;
            this.pnlHeader.Tag = IrisVision.Utils.UiRound.HeaderTag;
            //
            // lblBanner
            //
            this.lblBanner.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lblBanner.Font = new System.Drawing.Font("Microsoft YaHei", 14F, System.Drawing.FontStyle.Bold);
            this.lblBanner.ForeColor = System.Drawing.Color.White;
            this.lblBanner.Location = new System.Drawing.Point(0, 0);
            this.lblBanner.Name = "lblBanner";
            this.lblBanner.Size = new System.Drawing.Size(980, 52);
            this.lblBanner.TabIndex = 0;
            this.lblBanner.Text = "点位表";
            this.lblBanner.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            //
            // pnlTool
            // 工具行（Dock=Top，高 86）：第一行说明、第二行"新增/删除 + 点位计数"。
            //
            this.pnlTool.Controls.Add(this.lblTip);
            this.pnlTool.Controls.Add(this.btnAddRow);
            this.pnlTool.Controls.Add(this.btnDelRow);
            this.pnlTool.Controls.Add(this.lblSummary);
            this.pnlTool.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlTool.Location = new System.Drawing.Point(0, 52);
            this.pnlTool.Name = "pnlTool";
            this.pnlTool.Size = new System.Drawing.Size(980, 86);
            this.pnlTool.TabIndex = 1;
            //
            // lblTip
            //
            this.lblTip.Location = new System.Drawing.Point(20, 10);
            this.lblTip.Name = "lblTip";
            this.lblTip.Size = new System.Drawing.Size(930, 24);
            this.lblTip.TabIndex = 0;
            this.lblTip.Text = "逐行维护点位与程序号；点【保存】才生效，取消不改动。";
            this.lblTip.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // btnAddRow
            // 新增行：在表格末尾追加一行（相机=当前行相机、点位号=该相机下一个可用号、
            // 程序号=不切换）。**不用 DataGridView 自带"* 新行"**——未提交的新行被删除会抛
            // "无法删除未提交的新行"异常（V2.14.29 现场报错），统一由按钮显式加行。
            //
            this.btnAddRow.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnAddRow.FlatAppearance.BorderSize = 0;
            this.btnAddRow.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnAddRow.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnAddRow.ForeColor = System.Drawing.Color.White;
            this.btnAddRow.Location = new System.Drawing.Point(20, 44);
            this.btnAddRow.Name = "btnAddRow";
            this.btnAddRow.Size = new System.Drawing.Size(110, 32);
            this.btnAddRow.TabIndex = 1;
            this.btnAddRow.Text = "新增行";
            this.btnAddRow.UseVisualStyleBackColor = false;
            //
            // btnDelRow
            // 删除选中行（红色=破坏性操作，与新增的蓝色形成"蓝加红删"的直觉）。
            //
            this.btnDelRow.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(245)))), ((int)(((byte)(108)))), ((int)(((byte)(108)))));
            this.btnDelRow.FlatAppearance.BorderSize = 0;
            this.btnDelRow.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnDelRow.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnDelRow.ForeColor = System.Drawing.Color.White;
            this.btnDelRow.Location = new System.Drawing.Point(140, 44);
            this.btnDelRow.Name = "btnDelRow";
            this.btnDelRow.Size = new System.Drawing.Size(110, 32);
            this.btnDelRow.TabIndex = 2;
            this.btnDelRow.Text = "删除选中";
            this.btnDelRow.UseVisualStyleBackColor = false;
            //
            // lblSummary
            // 点位计数（"共 N 个点位 · M 台相机"），增删/改号后实时刷新。
            //
            this.lblSummary.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.lblSummary.Location = new System.Drawing.Point(760, 50);
            this.lblSummary.Name = "lblSummary";
            this.lblSummary.Size = new System.Drawing.Size(200, 24);
            this.lblSummary.TabIndex = 3;
            this.lblSummary.Text = "";
            this.lblSummary.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            // pnlGrid
            // 表格宿主（Dock=Fill + Padding）：给表格四周留白，表格自己 Dock=Fill 铺满。
            //
            this.pnlGrid.Controls.Add(this.grid);
            this.pnlGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pnlGrid.Location = new System.Drawing.Point(0, 138);
            this.pnlGrid.Name = "pnlGrid";
            this.pnlGrid.Padding = new System.Windows.Forms.Padding(20, 4, 20, 10);
            this.pnlGrid.Size = new System.Drawing.Size(980, 410);
            this.pnlGrid.TabIndex = 2;
            //
            // grid
            // 点位表主表格（V2.18.53）：一行 = 一个"相机 + 点位号 + 程序号"。
            //   · AllowUserToAddRows=false：新增行只走【新增行】按钮（见 btnAddRow 注释）；
            //   · EditMode=EditOnEnter：点进单元格即可编辑（与设置页三张表一致）；
            //   · FullRowSelect + MultiSelect：整行选中，Ctrl/Shift 多选后一次删；
            //   · 列宽 Fill：随窗体缩放自动铺满（见类注释）。
            //
            this.grid.AllowUserToAddRows = false;
            this.grid.AllowUserToDeleteRows = true;
            this.grid.AllowUserToResizeRows = false;
            this.grid.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.Fill;
            this.grid.BackgroundColor = System.Drawing.Color.White;
            this.grid.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.grid.ColumnHeadersDefaultCellStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleCenter;
            this.grid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.grid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.colCamera,
            this.colStation,
            this.colProgram,
            this.colWindow});
            this.grid.DefaultCellStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleCenter;
            this.grid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.grid.EditMode = System.Windows.Forms.DataGridViewEditMode.EditOnEnter;
            this.grid.Location = new System.Drawing.Point(20, 4);
            this.grid.MultiSelect = true;
            this.grid.Name = "grid";
            this.grid.RowHeadersVisible = false;
            this.grid.RowTemplate.Height = 28;
            this.grid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this.grid.Size = new System.Drawing.Size(940, 396);
            this.grid.TabIndex = 0;
            //
            // colCamera
            // 相机列：DataGridViewComboBoxColumn，候选在 PointTableForm 构造时绑定
            // （DataSource + DisplayMember/ValueMember，单元格 Value = CameraId 整数）。
            // 用绑定而不是 Items 字符串：相机重名时靠 ID 仍然精确。
            //
            // 【FlatStyle=Flat 红线（V2.18.53）】DataGridViewComboBoxColumn 默认 Standard 模式
            // 由系统 ComboBox 引擎绘制，**忽略 DefaultCellStyle.BackColor**——浅色下表现为
            // "程序号/相机两列是灰底、其他列是白底"的拼色，深色主题下更糟：整列白底、
            // 文字却按深色主题刷成浅色，几乎看不见（实拍坐实）。改 Flat 后走单元格自绘路径，
            // 跟随 AppTheme.ApplyGridTheme 的单元格配色，深浅两套主题都能读。
            //
            this.colCamera.DisplayStyle = System.Windows.Forms.DataGridViewComboBoxDisplayStyle.DropDownButton;
            this.colCamera.FillWeight = 140F;
            this.colCamera.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.colCamera.HeaderText = "相机";
            this.colCamera.MinimumWidth = 90;
            this.colCamera.Name = "colCamera";
            this.colCamera.ValueType = typeof(int);
            //
            // colStation
            // 点位号列：1~9999 的整数（保存时校验）。
            //
            this.colStation.FillWeight = 110F;
            this.colStation.HeaderText = "点位号";
            this.colStation.MinimumWidth = 70;
            this.colStation.Name = "colStation";
            //
            // colProgram
            // 程序号列：候选 =【不切换】+ 0~127（-1 = 不切换，点位行仍保留）。
            // FlatStyle=Flat 的理由同 colCamera（系统 ComboBox 引擎不认单元格配色）。
            //
            this.colProgram.DisplayStyle = System.Windows.Forms.DataGridViewComboBoxDisplayStyle.DropDownButton;
            this.colProgram.FillWeight = 130F;
            this.colProgram.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.colProgram.HeaderText = "程序号";
            this.colProgram.MinimumWidth = 90;
            this.colProgram.Name = "colProgram";
            this.colProgram.ValueType = typeof(int);
            //
            // colWindow
            // "所在窗口"列（只读）：这个点位当前挂在第几号窗口，让用户一眼看到
            // "删掉这行会让哪个窗口变空"。空/未分配显示 "—"。
            //
            this.colWindow.FillWeight = 120F;
            this.colWindow.HeaderText = "所在窗口";
            this.colWindow.MinimumWidth = 80;
            this.colWindow.Name = "colWindow";
            this.colWindow.ReadOnly = true;
            //
            // pnlFooter
            // 底部按钮行（Dock=Bottom，高 72）：取消在左、保存在右（对齐工程弹窗惯例）。
            //
            this.pnlFooter.Controls.Add(this.btnCancel);
            this.pnlFooter.Controls.Add(this.btnSave);
            this.pnlFooter.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlFooter.Location = new System.Drawing.Point(0, 548);
            this.pnlFooter.Name = "pnlFooter";
            this.pnlFooter.Size = new System.Drawing.Size(980, 72);
            this.pnlFooter.TabIndex = 3;
            //
            // btnCancel
            // 取消：直接关闭，表格里的改动整体丢弃（编辑副本都不落）。
            //
            this.btnCancel.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(236)))), ((int)(((byte)(240)))), ((int)(((byte)(245)))));
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.FlatAppearance.BorderSize = 0;
            this.btnCancel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnCancel.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.btnCancel.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.btnCancel.Location = new System.Drawing.Point(20, 18);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(110, 36);
            this.btnCancel.TabIndex = 1;
            this.btnCancel.Text = "取消";
            this.btnCancel.UseVisualStyleBackColor = false;
            //
            // btnSave
            // 保存（蓝色主按钮，锚定右下角）：校验通过才关闭并回传结果。
            //
            this.btnSave.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnSave.FlatAppearance.BorderSize = 0;
            this.btnSave.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnSave.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnSave.ForeColor = System.Drawing.Color.White;
            this.btnSave.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnSave.Location = new System.Drawing.Point(850, 18);
            this.btnSave.Name = "btnSave";
            this.btnSave.Size = new System.Drawing.Size(110, 36);
            this.btnSave.TabIndex = 0;
            this.btnSave.Text = "保存";
            this.btnSave.UseVisualStyleBackColor = false;
            //
            // PointTableForm
            // 窗体：FixedDialog 固定边框（禁拉伸）、相对父窗体居中、白底、KeyPreview。
            // 设计尺寸 980×620 —— 大弹窗，表格能一次看到 20+ 个点位不用滚动。
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 19F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.AcceptButton = this.btnSave;
            this.BackColor = System.Drawing.Color.White;
            this.CancelButton = this.btnCancel;
            this.ClientSize = new System.Drawing.Size(980, 620);
            this.Controls.Add(this.pnlGrid);
            this.Controls.Add(this.pnlFooter);
            this.Controls.Add(this.pnlTool);
            this.Controls.Add(this.pnlHeader);
            this.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.KeyPreview = true;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "PointTableForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "点位表";
            this.pnlHeader.ResumeLayout(false);
            this.pnlTool.ResumeLayout(false);
            this.pnlGrid.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.grid)).EndInit();
            this.pnlFooter.ResumeLayout(false);
            this.ResumeLayout(false);
        }

        #endregion

        private Panel pnlHeader;
        private Label lblBanner;
        private Panel pnlTool;
        private Label lblTip;
        private Kaleidoscope.UI.WinForms.KxPillButton btnAddRow;
        private Kaleidoscope.UI.WinForms.KxPillButton btnDelRow;
        private Label lblSummary;
        private Panel pnlGrid;
        private DataGridView grid;
        private DataGridViewComboBoxColumn colCamera;
        private DataGridViewTextBoxColumn colStation;
        private DataGridViewComboBoxColumn colProgram;
        private DataGridViewTextBoxColumn colWindow;
        private Panel pnlFooter;
        private Kaleidoscope.UI.WinForms.KxPillButton btnCancel;
        private Kaleidoscope.UI.WinForms.KxPillButton btnSave;
    }
}
