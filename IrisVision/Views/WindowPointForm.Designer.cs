using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// WindowPointForm 的窗体设计器分部文件（自动生成风格，可手动维护）。
    /// 布局请对照 WindowPointForm.cs 类注释里的 ASCII 布局图：
    ///   顶部说明标签（lblHint，提示文案随操作状态实时切换）
    ///   型号选择行（lblModel + cmbModel，V2.18.25 从"程序映射区"上移到矩阵上方，
    ///     用于在矩阵里预览/预配别的产品型号，不改主界面运营型号）
    ///   窗口↔点位矩阵（pnlMatrix + tblMatrix，格子是运行时代码生成的 WindowSlotCell，
    ///     不在设计器里；V2.18.21 起可拖拽换位；V2.18.25 起格子里直接显示/编辑相机程序号；
    ///     V2.18.28 起每格右上角自带禁用/启用小按钮）
    ///   底部：恢复默认 / 确定 / 取消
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
            this.lblHint = new System.Windows.Forms.Label();
            this.lblModel = new System.Windows.Forms.Label();
            this.cmbModel = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.pnlMatrix = new System.Windows.Forms.Panel();
            this.tblMatrix = new System.Windows.Forms.TableLayoutPanel();
            this.btnReset = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnOk = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnCancel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.pnlMatrix.SuspendLayout();
            this.SuspendLayout();
            // 
            // lblHint
            // 
            this.lblHint.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(100)))), ((int)(((byte)(100)))), ((int)(((byte)(100)))));
            this.lblHint.Location = new System.Drawing.Point(20, 14);
            this.lblHint.Name = "lblHint";
            this.lblHint.Size = new System.Drawing.Size(720, 42);
            this.lblHint.TabIndex = 0;
            this.lblHint.Text = "每格 = 一个窗口：左上角编号固定、右上角圆钮切换禁用；方块第 1 行相机名、第 2 行程序号·点位号。\r\n按住方块拖到另一格即交换；单击选中、双击第 2 行改程序号；右键也可禁用。";
            // 
            // lblModel
            // 
            this.lblModel.Location = new System.Drawing.Point(20, 66);
            this.lblModel.Name = "lblModel";
            this.lblModel.Size = new System.Drawing.Size(54, 26);
            this.lblModel.TabIndex = 15;
            this.lblModel.Text = "型号：";
            this.lblModel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // cmbModel
            // 
            this.cmbModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbModel.Location = new System.Drawing.Point(78, 64);
            this.cmbModel.Name = "cmbModel";
            this.cmbModel.Size = new System.Drawing.Size(150, 27);
            this.cmbModel.TabIndex = 16;
            // 
            // pnlMatrix
            // 
            this.pnlMatrix.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.pnlMatrix.Controls.Add(this.tblMatrix);
            this.pnlMatrix.Location = new System.Drawing.Point(20, 100);
            this.pnlMatrix.Name = "pnlMatrix";
            this.pnlMatrix.Size = new System.Drawing.Size(720, 296);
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
            this.tblMatrix.Size = new System.Drawing.Size(718, 294);
            this.tblMatrix.TabIndex = 0;
            // 
            // btnReset
            // 
            this.btnReset.Location = new System.Drawing.Point(20, 408);
            this.btnReset.Name = "btnReset";
            this.btnReset.Size = new System.Drawing.Size(100, 30);
            this.btnReset.TabIndex = 4;
            this.btnReset.Text = "恢复默认";
            this.btnReset.UseVisualStyleBackColor = true;
            // 
            // btnOk
            // 
            this.btnOk.Location = new System.Drawing.Point(540, 406);
            this.btnOk.Name = "btnOk";
            this.btnOk.Size = new System.Drawing.Size(90, 32);
            this.btnOk.TabIndex = 5;
            this.btnOk.Text = "确定";
            this.btnOk.UseVisualStyleBackColor = true;
            // 
            // btnCancel
            // 
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.Location = new System.Drawing.Point(640, 406);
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
            this.ClientSize = new System.Drawing.Size(760, 454);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOk);
            this.Controls.Add(this.btnReset);
            this.Controls.Add(this.pnlMatrix);
            this.Controls.Add(this.cmbModel);
            this.Controls.Add(this.lblModel);
            this.Controls.Add(this.lblHint);
            this.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "WindowPointForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "窗口/点位与相机程序配置";
            this.pnlMatrix.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        // 设计器声明的字段（命名遵循匈牙利前缀规范）
        private Label lblHint;
        private Label lblModel;
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbModel;
        private Panel pnlMatrix;
        private TableLayoutPanel tblMatrix;
        private Kaleidoscope.UI.WinForms.KxPillButton btnReset;
        private Kaleidoscope.UI.WinForms.KxPillButton btnOk;
        private Kaleidoscope.UI.WinForms.KxPillButton btnCancel;
    }
}
