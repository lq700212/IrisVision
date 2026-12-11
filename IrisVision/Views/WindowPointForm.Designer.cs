using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// WindowPointForm 的窗体设计器分部文件（自动生成风格，可手动维护）。
    /// 布局请对照 WindowPointForm.cs 类注释里的 ASCII 布局图：
    ///   型号选择行（lblModel + cmbModel，V2.18.25 从"程序映射区"上移到矩阵上方，
    ///     用于在矩阵里预览/预配别的产品型号，不改主界面运营型号）
    ///   型号行中部：新建型号圆钮（V2.18.56 由 V2.18.54 的 110×30 文字按钮改为 30×30
    ///     品牌蓝正圆 + 白色加号，紧跟型号下拉——就地创建产品型号，不用绕去设置页的
    ///     "产品型号配置…"弹窗）+ 点位表…（V2.18.36 新增，按相机批量建点位）
    ///   窗口↔点位矩阵（pnlMatrix + tblMatrix，格子是运行时代码生成的 WindowSlotCell，
    ///     不在设计器里；V2.18.21 起可拖拽换位；V2.18.25 起格子里直接显示/编辑相机程序号；
    ///     V2.18.28 起每格右上角自带禁用/启用小按钮）
    ///   型号行右侧：恢复默认（V2.18.35 从底部移上来，给底部 toast 腾出居中空档）
    ///   底部：增加窗口〔+数量〕/ 〔操作提示浮层 HintToast，运行时代码创建，不占设计器布局〕/ 确定 / 取消
    ///
    /// 【V2.18.35 恢复默认移到型号行右侧（用户需求）】
    ///   用户："把恢复默认按钮放在弹窗右上角（型号下拉右边），让下方的 toast 提示能尽量居中。"
    ///   btnReset 从底部按钮行最左（20,360）移到型号行右侧（730,14，右缘与矩阵右缘 840 对齐），
    ///   底部左侧只剩【增加窗口】+ 数量（整体左移 110px），按钮行中部空档 248~630 中心≈439，
    ///   与窗体中心 430 基本重合——HintToast 得以"尽量居中"（见 WindowPointForm.ShowHint）。
    ///
    /// 【V2.18.32 增加窗口（用户需求）】底部按钮行：
    ///   - btnAddWindow【增加窗口】：点一次给当前型号追加 N 个【空窗口】（点位/程序号为空，
    ///     双击格子即可设置）；N 由右侧 nudAddCount 决定（1~100，默认 1）；
    ///   - lblAddCount「数量」+ nudAddCount：一次点击增加几个窗口。
    ///   新增窗口数按型号存 ModelWindowPointMap.ExtraWindows（窗口总数见 DisplayConfig.ResolveLayout）。
    ///
    /// 【V2.18.29 删除顶部说明标签 lblHint】用户明确要求"显示的东西太多了，看着烦"：
    ///   常驻两行说明 + 其悬停 ToolTip + 每格 ToolTip 全部删除，改为"打开时引导 2.5 秒、
    ///   操作后底部浮层提示 2.2 秒"的事件式提示（见 WindowPointForm.ShowHint）。
    ///   矩阵整体上移 48px、客户区高度 454 → 406（自动标题栏 MakeRoomForAutoHeader 另加 32）。
    ///
    /// 【V2.18.25 融合改造】删除了原来独立的"相机程序映射"分组框（相机下拉 + 点位/程序号
    /// 表格 + 新增/删除映射按钮）与【编辑点位】按钮：
    ///   - 程序号改为在格子里的徽标上直接点选（程序是"这个点位"的属性，格子本来就写着
    ///     "上相机·点位3"，两者是同一个东西的两个侧面）；
    ///   - 【编辑点位】被 V2.18.21 的拖拽换位完全覆盖（候选点位必然已被某个窗口占用，
    ///     选中必然触发互换 = 拖到那一格松手），属于冗余入口。
    ///   窗体高度因此从 664 降到 450（客户区，自动标题栏另加 32）。
    ///
    /// 【V2.18.28 删除底部【禁用/启用】按钮】用户明确要求"这个按钮删掉，没有存在的意义了"：
    ///   禁用入口改为**每格右上角的小按钮**（点击即切换，右键菜单照旧），
    ///   底部只剩【恢复默认】【确定】【取消】——选中格子不再需要"再找一个按钮去点"。
    /// </summary>
    partial class WindowPointForm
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
            this.lblModel = new System.Windows.Forms.Label();
            this.cmbModel = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.btnNewModel = new IrisVision.Controls.CircleAddButton();
            this.btnEditPointTable = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.pnlMatrix = new System.Windows.Forms.Panel();
            this.tblMatrix = new System.Windows.Forms.TableLayoutPanel();
            this.btnReset = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnAddWindow = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblAddCount = new System.Windows.Forms.Label();
            this.nudAddCount = new System.Windows.Forms.NumericUpDown();
            this.btnOk = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnCancel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.pnlMatrix.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.nudAddCount)).BeginInit();
            this.SuspendLayout();
            // 
            // lblModel
            // 
            this.lblModel.Location = new System.Drawing.Point(20, 18);
            this.lblModel.Name = "lblModel";
            this.lblModel.Size = new System.Drawing.Size(54, 26);
            this.lblModel.TabIndex = 15;
            this.lblModel.Text = "型号：";
            this.lblModel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // cmbModel
            // 
            this.cmbModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbModel.Location = new System.Drawing.Point(78, 16);
            this.cmbModel.Name = "cmbModel";
            this.cmbModel.Size = new System.Drawing.Size(150, 27);
            this.cmbModel.TabIndex = 16;
            // 
            // btnNewModel（V2.18.56：圆形"+"号按钮，取代 V2.18.54 的 110×30 文字按钮）
            // 
            // 【用户需求】"新建型号的按钮去掉吧，直接在（型号下拉箭头右侧）添加一个圆形的 + 号按钮，
            // 简洁易懂。"
            // 【为什么用正圆 + 号】"新建"在配置类界面里是通用语义，一个蓝色圆加号人人看得懂，
            // 比"新建型号…"四个字省 80px 宽度，让型号行更清爽；悬停有 ToolTip 说明作用。
            // 【位置】紧跟型号下拉右侧：78+150=228，留 10px 间距 → 238；
            // 尺寸 24×24（正方形=正圆），Top=17 与 cmbModel（16..43，中心 29.5）垂直居中
            // （17+12=29 与 29.5 差 0.5px，肉眼无差；比同高按钮小一圈，不抢视线）。
            this.btnNewModel.Location = new System.Drawing.Point(238, 17);
            this.btnNewModel.Name = "btnNewModel";
            this.btnNewModel.Size = new System.Drawing.Size(24, 24);
            this.btnNewModel.TabIndex = 17;
            this.btnNewModel.Accent = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            // 
            // btnEditPointTable（V2.18.36：型号行中部，按相机批量建点位）
            // 
            // V2.18.56：左侧【新建型号】由 110px 文字按钮缩成 24px 圆钮，本按钮随之左移
            // 92px（356 → 264），仍与型号下拉同一行、仍落在【恢复默认】（730）左侧，不与任何控件重叠。
            this.btnEditPointTable.Location = new System.Drawing.Point(272, 14);
            this.btnEditPointTable.Name = "btnEditPointTable";
            this.btnEditPointTable.Size = new System.Drawing.Size(110, 30);
            this.btnEditPointTable.TabIndex = 18;
            this.btnEditPointTable.Text = "点位表…";
            this.btnEditPointTable.UseVisualStyleBackColor = true;
            // 
            // pnlMatrix
            // 
            // V2.18.34：开启 AutoScroll——窗口数多到格子放不下两行时，矩阵改为"格子保底尺寸 +
            // 滚动查看"（见 WindowPointForm.ApplyMatrixScrollLayout），不再把方块压成一条细线。
            this.pnlMatrix.AutoScroll = true;
            this.pnlMatrix.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.pnlMatrix.Controls.Add(this.tblMatrix);
            this.pnlMatrix.Location = new System.Drawing.Point(20, 52);
            this.pnlMatrix.Name = "pnlMatrix";
            // 高度 296 → 300：客户区 298 刚好容下 4 行 × 最小格高 74（22 窗 6×4 仍走铺满、不出滚动条）。
            this.pnlMatrix.Size = new System.Drawing.Size(820, 300);
            this.pnlMatrix.TabIndex = 1;
            // 
            // tblMatrix
            // 
            this.tblMatrix.ColumnCount = 1;
            this.tblMatrix.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 20F));
            this.tblMatrix.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tblMatrix.Location = new System.Drawing.Point(0, 0);
            this.tblMatrix.Name = "tblMatrix";
            this.tblMatrix.RowCount = 1;
            this.tblMatrix.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 20F));
            this.tblMatrix.Size = new System.Drawing.Size(818, 298);
            this.tblMatrix.TabIndex = 0;
            // 
            // btnReset
            // 
            // V2.18.35：从底部按钮行移到型号行右侧（用户要求"放在弹窗右上角红框位置"）。
            // 右缘 730+110=840 与矩阵（20..840）右缘对齐；高度 30、Top=14 与 cmbModel（16..43）垂直居中对齐。
            // 本窗是纯绝对定位、MakeRoomForAutoHeader 会统一 Top+=32，无需在这里预留标题栏高度。
            this.btnReset.Location = new System.Drawing.Point(730, 14);
            this.btnReset.Name = "btnReset";
            this.btnReset.Size = new System.Drawing.Size(110, 30);
            this.btnReset.TabIndex = 4;
            this.btnReset.Text = "恢复默认";
            this.btnReset.UseVisualStyleBackColor = true;
            // 
            // btnAddWindow
            // 
            // V2.18.35：恢复默认移走后整体左移 110px，底部左侧从 20 起排，给中间 toast 留出 248~630 的空档。
            this.btnAddWindow.Location = new System.Drawing.Point(20, 360);
            this.btnAddWindow.Name = "btnAddWindow";
            this.btnAddWindow.Size = new System.Drawing.Size(110, 30);
            this.btnAddWindow.TabIndex = 7;
            this.btnAddWindow.Text = "增加窗口";
            this.btnAddWindow.UseVisualStyleBackColor = true;
            // 
            // lblAddCount
            // 
            this.lblAddCount.Location = new System.Drawing.Point(138, 360);
            this.lblAddCount.Name = "lblAddCount";
            this.lblAddCount.Size = new System.Drawing.Size(40, 30);
            this.lblAddCount.TabIndex = 8;
            this.lblAddCount.Text = "数量";
            this.lblAddCount.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // nudAddCount
            // 
            this.nudAddCount.Location = new System.Drawing.Point(180, 363);
            this.nudAddCount.Maximum = new decimal(new int[] { 100, 0, 0, 0 });
            this.nudAddCount.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.nudAddCount.Name = "nudAddCount";
            this.nudAddCount.Size = new System.Drawing.Size(56, 25);
            this.nudAddCount.TabIndex = 9;
            this.nudAddCount.TextAlign = System.Windows.Forms.HorizontalAlignment.Center;
            this.nudAddCount.Value = new decimal(new int[] { 1, 0, 0, 0 });
            // 
            // btnOk
            // 
            this.btnOk.Location = new System.Drawing.Point(640, 358);
            this.btnOk.Name = "btnOk";
            this.btnOk.Size = new System.Drawing.Size(90, 32);
            this.btnOk.TabIndex = 5;
            this.btnOk.Text = "确定";
            this.btnOk.UseVisualStyleBackColor = true;
            // 
            // btnCancel
            // 
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.Location = new System.Drawing.Point(740, 358);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(90, 32);
            this.btnCancel.TabIndex = 6;
            this.btnCancel.Text = "取消";
            this.btnCancel.UseVisualStyleBackColor = true;
            // 
            // WindowPointForm
            // 
            this.AcceptButton = this.btnOk;
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 19F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.btnCancel;
            this.ClientSize = new System.Drawing.Size(860, 406);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOk);
            this.Controls.Add(this.nudAddCount);
            this.Controls.Add(this.lblAddCount);
            this.Controls.Add(this.btnAddWindow);
            this.Controls.Add(this.btnReset);
            this.Controls.Add(this.pnlMatrix);
            this.Controls.Add(this.cmbModel);
            this.Controls.Add(this.btnNewModel);
            this.Controls.Add(this.btnEditPointTable);
            this.Controls.Add(this.lblModel);
            this.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "WindowPointForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "窗口/点位与相机程序配置";
            this.pnlMatrix.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.nudAddCount)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        // 设计器声明的字段（命名遵循匈牙利前缀规范）
        private Label lblModel;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbModel;
        private IrisVision.Controls.CircleAddButton btnNewModel;
        private Kaleidoscope.UI.WinForms.KxPillButton btnEditPointTable;
        private Panel pnlMatrix;
        private TableLayoutPanel tblMatrix;
        private Kaleidoscope.UI.WinForms.KxPillButton btnReset;
        private Kaleidoscope.UI.WinForms.KxPillButton btnAddWindow;
        private Label lblAddCount;
        private NumericUpDown nudAddCount;
        private Kaleidoscope.UI.WinForms.KxPillButton btnOk;
        private Kaleidoscope.UI.WinForms.KxPillButton btnCancel;
    }
}
