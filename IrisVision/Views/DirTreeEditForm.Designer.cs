using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// DirTreeEditForm 的窗体设计器分部文件（自动生成风格，可手动维护）。
    /// 布局请对照 DirTreeEditForm.cs 类注释里的 ASCII 布局图：
    ///   根目录输入框 + 浏览按钮
    ///   目录层级 ListBox（可增删移）
    ///   层级名字/规则编辑框 + 占位符下拉插入
    ///   文件名规则编辑框 + 存图保留天数输入 + 时间戳后缀勾选（V2.14.12）
    ///   实时预览 Label
    ///   确定/取消按钮
    /// </summary>
    partial class DirTreeEditForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
                components.Dispose();
            base.Dispose(disposing);
        }

        #region Windows 窗体设计器生成的代码

        private void InitializeComponent()
        {
            // components 容器必须先初始化：ToolTip 等组件要挂到它上面统一自动释放
            this.components = new System.ComponentModel.Container();
            this.lblRootDir = new System.Windows.Forms.Label();
            this.txtSaveRootDir = new System.Windows.Forms.TextBox();
            this.btnBrowse = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblLevels = new System.Windows.Forms.Label();
            this.lstLevels = new System.Windows.Forms.ListBox();
            this.lblLevelName = new System.Windows.Forms.Label();
            this.txtLevelName = new System.Windows.Forms.TextBox();
            this.lblPh = new System.Windows.Forms.Label();
            this.cmbPlaceholder = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.btnInsertPh = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnAddLevel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnInsertLevel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnInsertBelow = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnDeleteLevel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnUp = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnDown = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblFileRule = new System.Windows.Forms.Label();
            this.txtFileNameTpl = new System.Windows.Forms.TextBox();
            this.lblKeepDays = new System.Windows.Forms.Label();
            this.nudKeepDays = new System.Windows.Forms.NumericUpDown();
            this.chkTimestampSuffix = new System.Windows.Forms.CheckBox();
            this.gbPreview = new System.Windows.Forms.GroupBox();
            this.tvPreview = new System.Windows.Forms.TreeView();
            this.btnOk = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnCancel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.tip = new System.Windows.Forms.ToolTip(this.components);
            this.gbPreview.SuspendLayout();
            this.SuspendLayout();
            //
            // lblRootDir
            //
            this.lblRootDir.AutoSize = true;
            this.lblRootDir.Location = new System.Drawing.Point(20, 26);
            this.lblRootDir.Name = "lblRootDir";
            this.lblRootDir.Size = new System.Drawing.Size(61, 19);
            this.lblRootDir.TabIndex = 0;
            this.lblRootDir.Text = "根目录:";
            //
            // txtSaveRootDir
            //
            this.txtSaveRootDir.Location = new System.Drawing.Point(90, 23);
            this.txtSaveRootDir.Name = "txtSaveRootDir";
            this.txtSaveRootDir.Size = new System.Drawing.Size(420, 25);
            this.txtSaveRootDir.TabIndex = 1;
            this.txtSaveRootDir.Text = "E:\\Images";
            //
            // btnBrowse
            //
            this.btnBrowse.Location = new System.Drawing.Point(520, 22);
            this.btnBrowse.Name = "btnBrowse";
            this.btnBrowse.Size = new System.Drawing.Size(80, 28);
            this.btnBrowse.TabIndex = 2;
            this.btnBrowse.Text = "浏览...";
            this.btnBrowse.UseVisualStyleBackColor = true;
            //
            // lblLevels
            //
            this.lblLevels.AutoSize = true;
            this.lblLevels.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.lblLevels.Location = new System.Drawing.Point(20, 68);
            this.lblLevels.Name = "lblLevels";
            this.lblLevels.Size = new System.Drawing.Size(166, 19);
            this.lblLevels.TabIndex = 3;
            this.lblLevels.Text = "目录层级（从上到下逐级建目录）:";
            //
            // lstLevels
            //
            this.lstLevels.FormattingEnabled = true;
            this.lstLevels.ItemHeight = 17;
            this.lstLevels.Location = new System.Drawing.Point(20, 95);
            this.lstLevels.Name = "lstLevels";
            this.lstLevels.Size = new System.Drawing.Size(580, 140);
            this.lstLevels.TabIndex = 4;
            //
            // lblLevelName
            //
            this.lblLevelName.AutoSize = true;
            this.lblLevelName.Location = new System.Drawing.Point(20, 258);
            this.lblLevelName.Name = "lblLevelName";
            this.lblLevelName.Size = new System.Drawing.Size(141, 19);
            this.lblLevelName.TabIndex = 5;
            this.lblLevelName.Text = "当前层级名字/规则:";
            //
            // txtLevelName
            // Designer 静态值 = 中文原版式（左缘 160、宽 440）。
            // 英文界面下按"最长标签"动态右移/收窄（左缘 210、宽 390，右缘 600 不变），
            // 见 DirTreeEditForm.cs 的 ApplyLanguage → ApplyLayoutForLanguage()。
            //
            this.txtLevelName.Location = new System.Drawing.Point(160, 255);
            this.txtLevelName.Name = "txtLevelName";
            this.txtLevelName.Size = new System.Drawing.Size(440, 25);
            this.txtLevelName.TabIndex = 6;
            //
            // lblPh
            //
            this.lblPh.AutoSize = true;
            this.lblPh.Location = new System.Drawing.Point(20, 296);
            this.lblPh.Name = "lblPh";
            this.lblPh.Size = new System.Drawing.Size(96, 19);
            this.lblPh.TabIndex = 7;
            this.lblPh.Text = "插入占位符:";
            //
            // cmbPlaceholder
            // Designer 静态值 = 中文原版式（左缘 160，与 txtLevelName 对齐）。
            // 英文界面下跟随 txtLevelName 右移到 210（左缘对齐），见 ApplyLayoutForLanguage()。
            //
            this.cmbPlaceholder.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbPlaceholder.Items.AddRange(new object[] {
                "{年月日}", "{年}", "{月}", "{日}", "{SN}", "{OKNG}", "{点位}", "{相机}", "{时间}"});
            this.cmbPlaceholder.Location = new System.Drawing.Point(160, 293);
            this.cmbPlaceholder.Name = "cmbPlaceholder";
            this.cmbPlaceholder.SelectedIndex = 0;
            this.cmbPlaceholder.Size = new System.Drawing.Size(120, 25);
            this.cmbPlaceholder.TabIndex = 8;
            this.cmbPlaceholder.Text = "{年月日}";
            //
            // btnInsertPh
            // Designer 静态值 = 中文原版式（左缘 290）；英文界面下跟随 cmbPlaceholder 右移到 340。
            //
            this.btnInsertPh.Location = new System.Drawing.Point(290, 292);
            this.btnInsertPh.Name = "btnInsertPh";
            this.btnInsertPh.Size = new System.Drawing.Size(80, 28);
            this.btnInsertPh.TabIndex = 9;
            this.btnInsertPh.Text = "插入";
            this.btnInsertPh.UseVisualStyleBackColor = true;
            //
            // btnAddLevel
            //
            this.btnAddLevel.Location = new System.Drawing.Point(20, 338);
            this.btnAddLevel.Name = "btnAddLevel";
            this.btnAddLevel.Size = new System.Drawing.Size(100, 30);
            this.btnAddLevel.TabIndex = 10;
            this.btnAddLevel.Text = "添加层级";
            this.btnAddLevel.UseVisualStyleBackColor = true;
            //
            // btnInsertLevel
            //
            this.btnInsertLevel.Location = new System.Drawing.Point(130, 338);
            this.btnInsertLevel.Name = "btnInsertLevel";
            this.btnInsertLevel.Size = new System.Drawing.Size(110, 30);
            this.btnInsertLevel.TabIndex = 11;
            this.btnInsertLevel.Text = "插入到上方";
            this.btnInsertLevel.UseVisualStyleBackColor = true;
            //
            // btnInsertBelow
            // 在选中层级的下一级位置插入一级（{SN}）；与"插入到上方"对称，满足"插到某层屁股后面"的诉求
            //
            this.btnInsertBelow.Location = new System.Drawing.Point(250, 338);
            this.btnInsertBelow.Name = "btnInsertBelow";
            this.btnInsertBelow.Size = new System.Drawing.Size(110, 30);
            this.btnInsertBelow.TabIndex = 12;
            this.btnInsertBelow.Text = "插入到下方";
            this.btnInsertBelow.UseVisualStyleBackColor = true;
            //
            // btnDeleteLevel
            //
            this.btnDeleteLevel.Location = new System.Drawing.Point(368, 338);
            this.btnDeleteLevel.Name = "btnDeleteLevel";
            this.btnDeleteLevel.Size = new System.Drawing.Size(100, 30);
            this.btnDeleteLevel.TabIndex = 13;
            this.btnDeleteLevel.Text = "删除选中";
            this.btnDeleteLevel.UseVisualStyleBackColor = true;
            //
            // btnUp
            //
            this.btnUp.Location = new System.Drawing.Point(476, 338);
            this.btnUp.Name = "btnUp";
            this.btnUp.Size = new System.Drawing.Size(50, 30);
            this.btnUp.TabIndex = 14;
            this.btnUp.Text = "↑ 上移";
            this.btnUp.UseVisualStyleBackColor = true;
            //
            // btnDown
            //
            this.btnDown.Location = new System.Drawing.Point(534, 338);
            this.btnDown.Name = "btnDown";
            this.btnDown.Size = new System.Drawing.Size(50, 30);
            this.btnDown.TabIndex = 15;
            this.btnDown.Text = "↓ 下移";
            this.btnDown.UseVisualStyleBackColor = true;
            //
            // lblFileRule
            //
            this.lblFileRule.AutoSize = true;
            this.lblFileRule.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.lblFileRule.Location = new System.Drawing.Point(20, 388);
            this.lblFileRule.Name = "lblFileRule";
            this.lblFileRule.Size = new System.Drawing.Size(96, 19);
            this.lblFileRule.TabIndex = 15;
            this.lblFileRule.Text = "文件名规则:";
            //
            // txtFileNameTpl
            // Designer 静态值 = 中文原版式（左缘 130、宽 470）。
            // 英文界面下按"最长标签"动态右移/收窄（左缘 150、宽 450，右缘 600 不变），
            // 见 DirTreeEditForm.cs 的 ApplyLanguage → ApplyLayoutForLanguage()。
            //
            this.txtFileNameTpl.Location = new System.Drawing.Point(130, 385);
            this.txtFileNameTpl.Name = "txtFileNameTpl";
            this.txtFileNameTpl.Size = new System.Drawing.Size(470, 25);
            this.txtFileNameTpl.TabIndex = 16;
            this.txtFileNameTpl.Text = "{点位}";
            //
            // lblKeepDays
            // 存图保留天数：只保留最近 N 天的存图目录，更早的由后台定期清理删除（0 = 不自动清理）。
            // 与"时间戳后缀"同一行，左对齐 txtFileNameTpl 起点；说明进悬停 ToolTip。
            // Designer 静态值 = 中文原版式（左缘 130）；英文界面下右移到 150（与文件名框左缘对齐），
            // 见 ApplyLayoutForLanguage()。
            //
            this.lblKeepDays.AutoSize = true;
            this.lblKeepDays.Location = new System.Drawing.Point(130, 417);
            this.lblKeepDays.Name = "lblKeepDays";
            this.lblKeepDays.Size = new System.Drawing.Size(116, 19);
            this.lblKeepDays.TabIndex = 17;
            this.lblKeepDays.Text = "存图保留天数:";
            //
            // nudKeepDays
            // Designer 静态值 = 中文原版式（左缘 254）；英文界面下左移到 250（紧贴英文标签右缘），
            // 见 ApplyLayoutForLanguage()。
            //
            this.nudKeepDays.Location = new System.Drawing.Point(254, 414);
            this.nudKeepDays.Maximum = new decimal(new int[] { 3650, 0, 0, 0 });
            this.nudKeepDays.Name = "nudKeepDays";
            this.nudKeepDays.Size = new System.Drawing.Size(70, 25);
            this.nudKeepDays.TabIndex = 18;
            this.nudKeepDays.Value = new decimal(new int[] { 30, 0, 0, 0 });
            //
            // chkTimestampSuffix
            // 存图文件名是否追加时间戳后缀：勾选 = 开启（默认开，防止同点位重复拍照覆盖旧图）。
            // Designer 静态值 = 中文原版式（右缘对齐 txtFileNameTpl 右缘，同列右侧）；
            // 英文界面下改贴 nudKeepDays 右侧（Left = nudKeepDays.Right + 15）整体左移、
            // 窗体右侧留白充足，见 LoadFromConfig 与 ApplyLayoutForLanguage()。
            //
            this.chkTimestampSuffix.AutoSize = true;
            this.chkTimestampSuffix.Checked = true;
            this.chkTimestampSuffix.CheckState = System.Windows.Forms.CheckState.Checked;
            this.chkTimestampSuffix.Location = new System.Drawing.Point(487, 414);
            this.chkTimestampSuffix.Name = "chkTimestampSuffix";
            this.chkTimestampSuffix.Size = new System.Drawing.Size(113, 23);
            this.chkTimestampSuffix.TabIndex = 19;
            this.chkTimestampSuffix.Text = "时间戳后缀";
            this.chkTimestampSuffix.UseVisualStyleBackColor = true;
            //
            // gbPreview
            // 实时目录结构预览：按当前层级规则用示例数据展开成"文件夹树"，
            // 让现场一眼看到将来落盘的完整目录长什么样（OK/NG 两种分支各展示一棵子树）。
            // 占位符说明不再用常驻标签（原 lblNote 已删），改为悬停在输入框/按钮上显示的 ToolTip。
            //
            this.gbPreview.Controls.Add(this.tvPreview);
            this.gbPreview.Location = new System.Drawing.Point(20, 458);
            this.gbPreview.Name = "gbPreview";
            this.gbPreview.Size = new System.Drawing.Size(584, 150);
            this.gbPreview.TabIndex = 18;
            this.gbPreview.TabStop = false;
            this.gbPreview.Text = "实时预览（示例：今天日期 / SN-0001 / 点位1）";
            //
            // tvPreview
            //
            this.tvPreview.HideSelection = false;
            this.tvPreview.Location = new System.Drawing.Point(12, 24);
            this.tvPreview.Name = "tvPreview";
            this.tvPreview.PathSeparator = "\\";
            this.tvPreview.ShowLines = true;
            this.tvPreview.ShowPlusMinus = true;
            this.tvPreview.ShowRootLines = true;
            this.tvPreview.Size = new System.Drawing.Size(560, 112);
            this.tvPreview.TabIndex = 0;
            //
            // btnOk
            //
            this.btnOk.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.btnOk.Location = new System.Drawing.Point(420, 616);
            this.btnOk.Name = "btnOk";
            this.btnOk.Size = new System.Drawing.Size(90, 32);
            this.btnOk.TabIndex = 18;
            this.btnOk.Text = "确定";
            this.btnOk.UseVisualStyleBackColor = true;
            //
            // btnCancel
            //
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.Location = new System.Drawing.Point(520, 616);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(90, 32);
            this.btnCancel.TabIndex = 19;
            this.btnCancel.Text = "取消";
            this.btnCancel.UseVisualStyleBackColor = true;
            //
            // tip（ToolTip 气泡：悬停 0.5 秒出提示、停留 8 秒自动消失）
            // 悬停延迟 InitialDelay=500ms 是 Windows 工具提示的标准参数（行业惯例 0.4~0.7s），
            // ReshowDelay=100ms 表示在别的控件间快速移动时缩短再次弹出等待；
            // AutoPopDelay=8000ms 停留 8 秒自动消失，避免气泡挡住界面；
            // ShowAlways=true 窗体未激活时也显示，鼠标移上来就有。
            // 文本以 "?" 开头会显示帮助图标（Windows 惯例：?=帮助提示）。
            //
            this.tip.InitialDelay = 500;
            this.tip.ReshowDelay = 100;
            this.tip.AutoPopDelay = 8000;
            this.tip.ShowAlways = true;
            //
            // 悬停提示：按钮、标题、输入框都挂上，现场不用点开就知道每个控件干嘛的
            //
            this.tip.SetToolTip(this.txtSaveRootDir,
                "图片保存的根目录（绝对路径）。\r\n点\"浏览...\"可直接选文件夹；\r\n实际子目录按下方\"目录层级\"逐级创建。");
            this.tip.SetToolTip(this.btnBrowse,
                "选择图片保存根目录的文件夹。");
            this.tip.SetToolTip(this.lblLevels,
                "存图目录从根目录起按此列表逐级创建。\r\n每级可以写固定名字（如 OK），也可以是生成规则（如 {年月日}）。\r\n顺序即建目录顺序：从上到下。");
            this.tip.SetToolTip(this.lstLevels,
                "目录层级列表（从上到下逐级建目录）。\r\n双击一项可直接进入编辑；\r\n支持占位符：{年月日}整个日期目录、{SN}序列号、{OKNG}→OK/NG 两个分支目录、{点位}点位号。");
            this.tip.SetToolTip(this.txtLevelName,
                "当前选中层级的名字/规则，直接改文字就同步到左侧列表。\r\n支持占位符：{年月日}整个日期目录、{SN}序列号、{OKNG}→OK/NG 两个分支目录、{点位}点位号。");
            this.tip.SetToolTip(this.cmbPlaceholder,
                "选中的占位符会插入到当前正在编辑的框里（目录层级名或文件名）。\r\n{年月日}→如 2026.08.20  {SN}→序列号  {OKNG}→OK 或 NG 目录  {点位}→存图点位号  {时间}→毫秒时间戳");
            this.tip.SetToolTip(this.btnInsertPh,
                "把下拉框选中的占位符插到当前编辑框的光标位置，\r\n插入后光标自动移到其后。");
            this.tip.SetToolTip(this.btnAddLevel,
                "在列表末尾追加一级目录（默认给 {SN}，现场按需改）。");
            this.tip.SetToolTip(this.btnInsertLevel,
                "在选中层级的上方插入一级（默认 {SN}）；未选中则插到最顶部。");
            this.tip.SetToolTip(this.btnInsertBelow,
                "在选中层级的下方插入一级（默认 {SN}）；未选中则插到末尾。\r\n现场常需要把\"OK/NG\"插到某层后面，用它不用先删再加。");
            this.tip.SetToolTip(this.btnDeleteLevel,
                "删除选中的层级；删空会自动保留至少一级默认，避免存出空结构。");
            this.tip.SetToolTip(this.btnUp,
                "上移选中的层级，调整目录顺序（顺序即建目录顺序）。");
            this.tip.SetToolTip(this.btnDown,
                "下移选中的层级，调整目录顺序（顺序即建目录顺序）。");
            this.tip.SetToolTip(this.txtFileNameTpl,
                "图片文件名规则（默认 {点位}，如 1.png）。\r\n占位符：{点位}点位号、{SN}序列号、{OKNG}→OK 或 NG、{年}/{月}/{日}日期、{时间}毫秒时间戳；\r\n其余文字原样保留。");
            // 存图保留天数：后台每天自动清理一次，只保留最近 N 天的存图目录（0 = 不自动清理）
            this.tip.SetToolTip(this.lblKeepDays,
                "存图目录只保留最近 N 天，更早的由后台定期清理删除（默认 30 天）。\r\n0 = 不自动清理。\r\n清理只动\"保存根目录\"下的过期日期目录，不影响相机 FTP 取图目录。");
            this.tip.SetToolTip(this.nudKeepDays,
                "存图目录只保留最近 N 天，更早的由后台定期清理删除（默认 30 天）。\r\n0 = 不自动清理。\r\n清理只动\"保存根目录\"下的过期日期目录，不影响相机 FTP 取图目录。");
            // 时间戳后缀：勾选后在归档文件名上追加 _yyyyMMdd_HHmmss_fff（防止同点位重复拍照覆盖旧图）
            this.tip.SetToolTip(this.chkTimestampSuffix,
                "勾选后，存图文件名追加时间戳后缀（如 0084_20260814_164022_461.jpeg），\r\n防止同点位重复拍照/重复触发时覆盖旧图（默认开启）。\r\n取消勾选则保持相机源文件名原样（如 0084.jpeg）。");
            // 预览说明同时挂在 GroupBox 上：悬停预览区（含标题）即显示说明
            this.tip.SetToolTip(this.gbPreview,
                "实时预览：按当前规则用示例数据（今天日期 / SN-0001 / 点位1）\r\n渲染出将来落盘的完整目录树，OK 和 NG 各展示一棵。");
            this.tip.SetToolTip(this.tvPreview,
                "实时预览：按当前规则用示例数据（今天日期 / SN-0001 / 点位1）\r\n渲染出将来落盘的完整目录树，OK 和 NG 各展示一棵。");
            //
            // DirTreeEditForm
            //
            this.AcceptButton = this.btnOk;
            this.CancelButton = this.btnCancel;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 17F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(624, 666);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOk);
            this.Controls.Add(this.gbPreview);
            this.Controls.Add(this.chkTimestampSuffix);
            this.Controls.Add(this.nudKeepDays);
            this.Controls.Add(this.lblKeepDays);
            this.Controls.Add(this.txtFileNameTpl);
            this.Controls.Add(this.lblFileRule);
            this.Controls.Add(this.btnDown);
            this.Controls.Add(this.btnUp);
            this.Controls.Add(this.btnDeleteLevel);
            this.Controls.Add(this.btnInsertBelow);
            this.Controls.Add(this.btnInsertLevel);
            this.Controls.Add(this.btnAddLevel);
            this.Controls.Add(this.btnInsertPh);
            this.Controls.Add(this.cmbPlaceholder);
            this.Controls.Add(this.lblPh);
            this.Controls.Add(this.txtLevelName);
            this.Controls.Add(this.lblLevelName);
            this.Controls.Add(this.lstLevels);
            this.Controls.Add(this.lblLevels);
            this.Controls.Add(this.btnBrowse);
            this.Controls.Add(this.txtSaveRootDir);
            this.Controls.Add(this.lblRootDir);
            this.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "DirTreeEditForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "图片存储目录结构配置";
            this.gbPreview.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        // 设计器声明的字段（命名遵循匈牙利前缀规范）
        private Label lblRootDir;
        private TextBox txtSaveRootDir;
        private Kaleidoscope.UI.WinForms.KxPillButton btnBrowse;
        private Label lblLevels;
        private ListBox lstLevels;
        private Label lblLevelName;
        private TextBox txtLevelName;
        private Label lblPh;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbPlaceholder;
        private Kaleidoscope.UI.WinForms.KxPillButton btnInsertPh;
        private Kaleidoscope.UI.WinForms.KxPillButton btnAddLevel;
        private Kaleidoscope.UI.WinForms.KxPillButton btnInsertLevel;
        private Kaleidoscope.UI.WinForms.KxPillButton btnInsertBelow;
        private Kaleidoscope.UI.WinForms.KxPillButton btnDeleteLevel;
        private Kaleidoscope.UI.WinForms.KxPillButton btnUp;
        private Kaleidoscope.UI.WinForms.KxPillButton btnDown;
        private Label lblFileRule;
        private TextBox txtFileNameTpl;
        private Label lblKeepDays;
        private NumericUpDown nudKeepDays;
        private CheckBox chkTimestampSuffix;
        private GroupBox gbPreview;
        private TreeView tvPreview;
        private Kaleidoscope.UI.WinForms.KxPillButton btnOk;
        private Kaleidoscope.UI.WinForms.KxPillButton btnCancel;
        private ToolTip tip;
    }
}
