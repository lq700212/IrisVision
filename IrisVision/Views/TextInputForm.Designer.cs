using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// TextInputForm 的窗体设计器分部文件（V2.18.54 新增）。
    /// 外观全在这里（横幅/标签/输入框/提示/按钮），业务逻辑在 TextInputForm.cs。
    ///
    /// 【界面布局】（风格对齐 SerialInputForm：蓝色横幅 + 白面板 + 蓝色主按钮）
    ///   ┌──────────────────────────────────────────┐
    ///   │▓ 蓝色横幅 lblBanner（白字 14pt 加粗）  ▓│
    ///   ├──────────────────────────────────────────┤
    ///   │ 型号名称:  [txtValue 单行输入框]          │
    ///   │ 提示文字（lblHint 灰色小字，可隐藏）      │
    ///   │ [btnCancel 取 消]        [btnOk 确 定]   │
    ///   └──────────────────────────────────────────┘
    ///
    /// 【为什么提示行单独占一条】
    ///   型号名这类输入有业务约束（长度上限、不能重名），提前写在输入框下方比"输了再弹错"
    ///   体验好得多；lblHint 可在调用方不传 hint 时整体隐藏（见 TextInputForm 构造）。
    /// </summary>
    partial class TextInputForm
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
            this.lblLabel = new System.Windows.Forms.Label();
            this.txtValue = new System.Windows.Forms.TextBox();
            this.lblHint = new System.Windows.Forms.Label();
            this.btnOk = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnCancel = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.pnlHeader.SuspendLayout();
            this.SuspendLayout();
            //
            // pnlHeader
            // 顶部蓝色横幅（与 LoginForm/SerialInputForm/PointTableForm 同款主蓝）。
            // Tag 打 HeaderTag：告诉 UiRound "本窗已有自绘横幅标题栏"，补标题栏时跳过，
            // 只补右上角关闭钮（V2.18.18 红线：不打标记会被自动补一条、把横幅顶下去）。
            //
            this.pnlHeader.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.pnlHeader.Controls.Add(this.lblBanner);
            this.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlHeader.Location = new System.Drawing.Point(0, 0);
            this.pnlHeader.Name = "pnlHeader";
            this.pnlHeader.Size = new System.Drawing.Size(460, 52);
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
            this.lblBanner.Size = new System.Drawing.Size(460, 52);
            this.lblBanner.TabIndex = 0;
            this.lblBanner.Text = "输入";
            this.lblBanner.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            //
            // lblLabel
            // 输入框左侧标签（AutoSize 随文本伸缩，与输入框垂直居中由代码/设计器共同保证）。
            //
            this.lblLabel.AutoSize = true;
            this.lblLabel.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.lblLabel.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblLabel.Location = new System.Drawing.Point(28, 76);
            this.lblLabel.Name = "lblLabel";
            this.lblLabel.Size = new System.Drawing.Size(70, 20);
            this.lblLabel.TabIndex = 1;
            this.lblLabel.Text = "名称:";
            //
            // txtValue
            // 单行输入框：FixedSingle 边框、微软雅黑粗体（预填值一眼看清）。
            //
            this.txtValue.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.txtValue.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.txtValue.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.txtValue.Location = new System.Drawing.Point(118, 72);
            this.txtValue.Name = "txtValue";
            this.txtValue.Size = new System.Drawing.Size(310, 27);
            this.txtValue.TabIndex = 2;
            //
            // lblHint
            // 灰色小字提示（业务约束，如"最多 10 个字符，不能与已有型号重名"）。
            // 由 TextInputForm 构造按需隐藏；不显示时不占视觉重量（仍占高度，布局稳定）。
            //
            this.lblHint.Font = new System.Drawing.Font("Microsoft YaHei", 9F);
            this.lblHint.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(120)))), ((int)(((byte)(132)))), ((int)(((byte)(145)))));
            this.lblHint.Location = new System.Drawing.Point(28, 106);
            this.lblHint.Name = "lblHint";
            this.lblHint.Size = new System.Drawing.Size(400, 38);
            this.lblHint.TabIndex = 3;
            this.lblHint.Text = "";
            //
            // btnOk
            // 确定（蓝色主按钮，右下）：真正校验在 Click 事件里（见 TextInputForm.OnConfirm）。
            //
            this.btnOk.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnOk.FlatAppearance.BorderSize = 0;
            this.btnOk.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnOk.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnOk.ForeColor = System.Drawing.Color.White;
            this.btnOk.Location = new System.Drawing.Point(324, 154);
            this.btnOk.Name = "btnOk";
            this.btnOk.Size = new System.Drawing.Size(104, 38);
            this.btnOk.TabIndex = 4;
            this.btnOk.Text = "确  定";
            this.btnOk.UseVisualStyleBackColor = false;
            //
            // btnCancel
            // 取消（白底描边次按钮，左下）：DialogResult=Cancel，Esc 直接触发。
            //
            this.btnCancel.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(236)))), ((int)(((byte)(240)))), ((int)(((byte)(245)))));
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.FlatAppearance.BorderSize = 0;
            this.btnCancel.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnCancel.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.btnCancel.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.btnCancel.Location = new System.Drawing.Point(28, 154);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(104, 38);
            this.btnCancel.TabIndex = 5;
            this.btnCancel.Text = "取  消";
            this.btnCancel.UseVisualStyleBackColor = false;
            //
            // TextInputForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.White;
            this.ClientSize = new System.Drawing.Size(460, 208);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnOk);
            this.Controls.Add(this.lblHint);
            this.Controls.Add(this.txtValue);
            this.Controls.Add(this.lblLabel);
            this.Controls.Add(this.pnlHeader);
            this.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.KeyPreview = true;
            this.Margin = new System.Windows.Forms.Padding(4, 4, 4, 4);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "TextInputForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "输入";
            this.pnlHeader.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private Panel pnlHeader;
        private Label lblBanner;
        private Label lblLabel;
        private TextBox txtValue;
        private Label lblHint;
        private Kaleidoscope.UI.WinForms.KxPillButton btnOk;
        private Kaleidoscope.UI.WinForms.KxPillButton btnCancel;
    }
}
