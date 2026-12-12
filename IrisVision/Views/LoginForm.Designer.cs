using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// LoginForm 的 Visual Studio 窗体设计器分部文件（自动生成风格，可手动维护）。
    /// 界面由"顶部蓝色横幅 + 两个可切换面板"组成：
    ///   - 横幅 pnlHeader/lblBanner：白色大标题，登录/改密码两种状态下文字不同；
    ///   - 登录面板 pnlLogin：用户名/密码 + 记住密码勾选框 + 链接式"修改密码" + 蓝色主按钮"登录"；
    ///   - 改密码面板 pnlChangePwd：原密码/新密码/确认密码 + 链接式"返回登录" + 蓝色主按钮"保存修改"。
    /// 两个面板同尺寸叠放，靠 Visible + BringToFront 切换（见 LoginForm.cs）。
    /// 整体布局见 LoginForm.cs 类注释的 ASCII 图。
    /// </summary>
    partial class LoginForm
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
            this.components = new System.ComponentModel.Container();
            this.pnlHeader = new System.Windows.Forms.Panel();
            this.lblBanner = new System.Windows.Forms.Label();
            this.pnlLogin = new System.Windows.Forms.Panel();
            this.btnUserDrop = new IrisVision.Controls.InputDropdownArrow();
            this.chkRemember = new System.Windows.Forms.CheckBox();
            this.btnChangePwd = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnLogin = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.txtPwd = new System.Windows.Forms.TextBox();
            this.txtUser = new System.Windows.Forms.TextBox();
            this.lblUser = new System.Windows.Forms.Label();
            this.lblPwd = new System.Windows.Forms.Label();
            this.pnlChangePwd = new System.Windows.Forms.Panel();
            this.lblPwdHint = new System.Windows.Forms.Label();
            this.btnBack = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnSavePwd = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.txtNewPwd2 = new System.Windows.Forms.TextBox();
            this.txtNewPwd = new System.Windows.Forms.TextBox();
            this.txtOldPwd = new System.Windows.Forms.TextBox();
            this.lblNewPwd2 = new System.Windows.Forms.Label();
            this.lblNewPwd = new System.Windows.Forms.Label();
            this.lblOldPwd = new System.Windows.Forms.Label();
            this.pnlHeader.SuspendLayout();
            this.pnlLogin.SuspendLayout();
            this.pnlChangePwd.SuspendLayout();
            this.SuspendLayout();
            // 
            // tipUserDrop
            // 历史账号下拉箭头的悬停提示（V2.18.68）：箭头是无文字控件，必须挂一条说明，
            // 否则用户不知道那个小三角是干什么的（同 CircleAddButton 的可发现性红线）。
            // 文本在 LoginForm.ApplyLanguage 里按语言设置，随窗体 Dispose 一并释放。
            // 
            this.tipUserDrop = new System.Windows.Forms.ToolTip(this.components);
            // 
            // pnlHeader
            // 顶部蓝色横幅：固定高度 48，标题白色粗体居中。登录/改密码共用，
            // 状态切换时只改 lblBanner.Text（见 LoginForm.ShowLoginPanel/ShowChangePwdPanel）。
            // 
            this.pnlHeader.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.pnlHeader.Controls.Add(this.lblBanner);
            this.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlHeader.Location = new System.Drawing.Point(0, 0);
            this.pnlHeader.Name = "pnlHeader";
            this.pnlHeader.Size = new System.Drawing.Size(380, 48);
            this.pnlHeader.TabIndex = 0;
            // 
            // lblBanner
            // 横幅标题文字（白色粗体），Dock=Fill 铺满横幅、文字居中
            // 
            this.lblBanner.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lblBanner.Font = new System.Drawing.Font("Microsoft YaHei", 14F, System.Drawing.FontStyle.Bold);
            this.lblBanner.ForeColor = System.Drawing.Color.White;
            this.lblBanner.Location = new System.Drawing.Point(0, 0);
            this.lblBanner.Name = "lblBanner";
            this.lblBanner.Size = new System.Drawing.Size(380, 48);
            this.lblBanner.TabIndex = 0;
            this.lblBanner.Text = "账号登录";
            this.lblBanner.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // pnlLogin
            // 登录面板：用户名/密码 + 链接"修改密码" + 蓝色"登录"主按钮。
            // Dock=Fill 铺满横幅下方剩余区域；与 pnlChangePwd 叠放，靠 Visible 切换。
            // 
            this.pnlLogin.BackColor = System.Drawing.Color.White;
            this.pnlLogin.Controls.Add(this.btnUserDrop);
            this.pnlLogin.Controls.Add(this.chkRemember);
            this.pnlLogin.Controls.Add(this.btnChangePwd);
            this.pnlLogin.Controls.Add(this.btnLogin);
            this.pnlLogin.Controls.Add(this.txtPwd);
            this.pnlLogin.Controls.Add(this.txtUser);
            this.pnlLogin.Controls.Add(this.lblUser);
            this.pnlLogin.Controls.Add(this.lblPwd);
            this.pnlLogin.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pnlLogin.Location = new System.Drawing.Point(0, 48);
            this.pnlLogin.Name = "pnlLogin";
            this.pnlLogin.Size = new System.Drawing.Size(380, 232);
            this.pnlLogin.TabIndex = 1;
            // 
            // lblUser
            // 用户名标签：与输入框左边缘垂直对齐（框 y=22 高34，标签 y=30 高19 → 视觉居中）
            // 
            this.lblUser.AutoSize = true;
            this.lblUser.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.lblUser.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblUser.Location = new System.Drawing.Point(24, 30);
            this.lblUser.Name = "lblUser";
            this.lblUser.Size = new System.Drawing.Size(61, 19);
            this.lblUser.TabIndex = 0;
            this.lblUser.Text = "用户名:";
            // 
            // txtUser
            // 管理员用户名输入框：宽 240 与密码框对齐，Tab 顺序第一位
            // 【V2.18.49】AutoSize=false + Height=34：单行 TextBox 默认 AutoSize=true 时高度
            // 由字体决定（10pt 雅黑只有 25px），显式关掉才能加高；KxPillInputConverter 的外壳
            // 几何会跟着本框高度自动重算（见 ShellInsetFor），无需手调外壳。
            // 
            this.txtUser.AutoSize = false;
            this.txtUser.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.txtUser.Location = new System.Drawing.Point(112, 22);
            this.txtUser.Name = "txtUser";
            this.txtUser.Size = new System.Drawing.Size(240, 34);
            this.txtUser.TabIndex = 1;
            // 
            // btnUserDrop
            // 历史账号下拉箭头（V2.18.68）：贴在用户名输入框右端圆角内侧，点开列出
            // "登录过的账号"（LoginStore.ReadHistory，最多 10 条），点选即回填账号+密码。
            // 【为什么是独立控件而不是 KxPillComboBox】见 Controls/InputDropdownArrow.cs 类注释
            //   （套壳方案不换控件，保住 txtUser 的事件/焦点/Tab 顺序）。
            // 【几何】设计态 (334,32,14,14) 只是缩放基准——运行时 LoginForm.LayoutUserDropArrow
            //   会按"用户名壳的实际 Bounds"重算（UiLayout.FitDialog 缩放后再定位），
            //   所以这里的位置/尺寸不需要跟 txtUser 精确对齐，改设计器尺寸也不会错位。
            // 【显隐】无登录历史时隐藏（见 RefreshUserDropVisibility）。
            // 【Z 序】Controls.Add 在最前 = 最上层，构造末尾再 BringToFront 兜底。
            // 
            this.btnUserDrop.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(250)))), ((int)(((byte)(250)))), ((int)(((byte)(255)))));
            this.btnUserDrop.Location = new System.Drawing.Point(334, 32);
            this.btnUserDrop.Name = "btnUserDrop";
            this.btnUserDrop.Size = new System.Drawing.Size(14, 14);
            this.btnUserDrop.TabIndex = 8;
            this.btnUserDrop.TabStop = false;
            this.btnUserDrop.Click += new System.EventHandler(this.BtnUserDrop_Click);
            // 
            // lblPwd
            // 
            this.lblPwd.AutoSize = true;
            this.lblPwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.lblPwd.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblPwd.Location = new System.Drawing.Point(24, 76);
            this.lblPwd.Name = "lblPwd";
            this.lblPwd.Size = new System.Drawing.Size(61, 19);
            this.lblPwd.TabIndex = 2;
            this.lblPwd.Text = "密　码:";
            // 
            // txtPwd
            // 密码输入框：圆点显示（UseSystemPasswordChar），回车即登录
            // 
            this.txtPwd.AutoSize = false;
            this.txtPwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.txtPwd.Location = new System.Drawing.Point(112, 68);
            this.txtPwd.Name = "txtPwd";
            this.txtPwd.Size = new System.Drawing.Size(240, 34);
            this.txtPwd.TabIndex = 3;
            this.txtPwd.UseSystemPasswordChar = true;
            // 
            // chkRemember
            // "记住密码"复选框：勾选后下次打开登录框自动回填用户名+密码（DPAPI 加密存本地，
            // 见 SecurityUtil.SaveRememberedLogin(bool isDev,...)）；取消勾选登录成功时删除旧记录
            // （ClearRememberedLogin）。V1.12.21：管理员/开发者各自记住，登录成功互斥清除对方
            // 
            // 【V2.18.50 间距口径（用户反馈"间隔距离有问题"）】输入框由 25 加高到 34 后，
            // 密码框底(102) → 复选框顶 只剩 6px，视觉上贴着密码框；而复选框 → 按钮行
            // 有 13~15px，三段节奏不匀。
            // 设计值取 117 的算法（**按 FitDialog 1.25 倍屏上视觉**，不是设计态几何）：
            //   CheckBox 是 AutoSize + 9.5pt，`Control.Scale` 不缩放字体 → 它的 23px 高
            //   在缩放后仍是 23px（坐标会 ×1.25）。屏上以"密码框壳底 127、按钮顶 186"
            //   为两端，复选框视觉中心 = 146+11.5 = 157.5 ≈ 中点 156.5，上下各约 20px 才均匀。
            //   ⚠️ 若按未缩放的设计态取 114，屏上会偏上 3px（下方留 24、上方仅 18）。
            // 改本行 y 必须同步 btnChangePwd / btnLogin（共享按钮行，中心对齐）。
            // 
            this.chkRemember.AutoSize = true;
            this.chkRemember.Font = new System.Drawing.Font("Microsoft YaHei", 9.5F);
            this.chkRemember.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.chkRemember.Location = new System.Drawing.Point(112, 117);
            this.chkRemember.Name = "chkRemember";
            this.chkRemember.Size = new System.Drawing.Size(100, 23);
            this.chkRemember.TabIndex = 7;
            this.chkRemember.Text = "记住密码";
            // 
            // btnChangePwd
            // 链接式"修改密码"：无底无边框、蓝字，点击切到改密码面板（ShowChangePwdPanel）。
            // 【V2.18.49】Tag=UiRound.LinkButtonTag：UiRound.StyleButtons 会按"链接档"上色
            // （面板同色底 + 0 描边 + 品牌蓝字 + 极淡蓝悬停底），不再被当成次按钮刷成浅灰胶囊
            // （现场反馈"按钮边缘有杂色"就是次按钮的浅灰底 + 1px 灰描边）。
            // 宽度由 ApplyLanguage 按文字实测值收缩（KxPillButton 文字恒居中绘制，TextAlign 无效）。
            // 【V2.18.50】y=151：与 btnLogin（y=149 高38）同一按钮行、中心对齐（见 btnLogin 注释）。
            // 
            this.btnChangePwd.FlatAppearance.BorderSize = 0;
            this.btnChangePwd.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnChangePwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.btnChangePwd.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnChangePwd.Location = new System.Drawing.Point(24, 151);
            this.btnChangePwd.Name = "btnChangePwd";
            this.btnChangePwd.Size = new System.Drawing.Size(100, 34);
            this.btnChangePwd.TabIndex = 5;
            this.btnChangePwd.Tag = IrisVision.Utils.UiRound.LinkButtonTag;
            this.btnChangePwd.Text = "修改密码";
            this.btnChangePwd.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.btnChangePwd.UseVisualStyleBackColor = true;
            this.btnChangePwd.Click += new System.EventHandler(this.ShowChangePwdPanel);
            // 
            // btnLogin
            // 蓝色主按钮"登录"：回车触发（Form.AcceptButton），校验在 LoginForm.BtnLogin_Click
            // 【V2.18.50】y=149：与复选框底(137) 留 12px；与 btnChangePwd（y=151 高34）中心对齐
            // （149+19 = 151+17 = 168）。改 y 时两者必须一起算。
            // 
            this.btnLogin.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnLogin.FlatAppearance.BorderSize = 0;
            this.btnLogin.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnLogin.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnLogin.ForeColor = System.Drawing.Color.White;
            this.btnLogin.Location = new System.Drawing.Point(248, 149);
            this.btnLogin.Name = "btnLogin";
            this.btnLogin.Size = new System.Drawing.Size(104, 38);
            this.btnLogin.TabIndex = 6;
            this.btnLogin.Text = "登 录";
            this.btnLogin.UseVisualStyleBackColor = false;
            this.btnLogin.Click += new System.EventHandler(this.BtnLogin_Click);
            // 
            // pnlChangePwd
            // 修改密码面板：原密码/新密码/确认密码 + 链接"返回登录" + 蓝色"保存修改"主按钮。
            // 与 pnlLogin 叠放同尺寸，靠 Visible 切换；原密码需验证正确才能保存（见 BtnSavePwd_Click）
            // 
            this.pnlChangePwd.BackColor = System.Drawing.Color.White;
            this.pnlChangePwd.Controls.Add(this.lblPwdHint);
            this.pnlChangePwd.Controls.Add(this.btnBack);
            this.pnlChangePwd.Controls.Add(this.btnSavePwd);
            this.pnlChangePwd.Controls.Add(this.txtNewPwd2);
            this.pnlChangePwd.Controls.Add(this.txtNewPwd);
            this.pnlChangePwd.Controls.Add(this.txtOldPwd);
            this.pnlChangePwd.Controls.Add(this.lblNewPwd2);
            this.pnlChangePwd.Controls.Add(this.lblNewPwd);
            this.pnlChangePwd.Controls.Add(this.lblOldPwd);
            this.pnlChangePwd.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pnlChangePwd.Location = new System.Drawing.Point(0, 48);
            this.pnlChangePwd.Name = "pnlChangePwd";
            this.pnlChangePwd.Size = new System.Drawing.Size(380, 232);
            this.pnlChangePwd.TabIndex = 2;
            // 
            // lblOldPwd
            // 【V2.18.50】标签 y = 输入框顶 + 8（34 高框内 19 高标签垂直居中）。
            // 
            this.lblOldPwd.AutoSize = true;
            this.lblOldPwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.lblOldPwd.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblOldPwd.Location = new System.Drawing.Point(24, 22);
            this.lblOldPwd.Name = "lblOldPwd";
            this.lblOldPwd.Size = new System.Drawing.Size(61, 19);
            this.lblOldPwd.TabIndex = 0;
            this.lblOldPwd.Text = "原密码:";
            // 
            // txtOldPwd
            // 原密码（=当前密码），验证正确才允许改；圆点显示
            // 【V2.18.49】AutoSize=false + Height=34（原因见 txtUser 注释）。
            // 【V2.18.50】y=14：三行输入框统一 46px 行距（34 框高 + 12 净距），
            // 与登录面板的行间距口径一致（原来 40px 行距 → 净距仅 6px，太挤）。
            // 
            this.txtOldPwd.AutoSize = false;
            this.txtOldPwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.txtOldPwd.Location = new System.Drawing.Point(112, 14);
            this.txtOldPwd.Name = "txtOldPwd";
            this.txtOldPwd.Size = new System.Drawing.Size(240, 34);
            this.txtOldPwd.TabIndex = 1;
            this.txtOldPwd.UseSystemPasswordChar = true;
            // 
            // lblNewPwd
            // 
            this.lblNewPwd.AutoSize = true;
            this.lblNewPwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.lblNewPwd.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblNewPwd.Location = new System.Drawing.Point(24, 68);
            this.lblNewPwd.Name = "lblNewPwd";
            this.lblNewPwd.Size = new System.Drawing.Size(61, 19);
            this.lblNewPwd.TabIndex = 2;
            this.lblNewPwd.Text = "新密码:";
            // 
            // txtNewPwd
            // 新密码：至少 6 位（界面校验），圆点显示
            // 【V2.18.50】y=60：上一行底 48 + 12（行距 46）。
            // 
            this.txtNewPwd.AutoSize = false;
            this.txtNewPwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.txtNewPwd.Location = new System.Drawing.Point(112, 60);
            this.txtNewPwd.Name = "txtNewPwd";
            this.txtNewPwd.Size = new System.Drawing.Size(240, 34);
            this.txtNewPwd.TabIndex = 3;
            this.txtNewPwd.UseSystemPasswordChar = true;
            // 
            // lblNewPwd2
            // 
            this.lblNewPwd2.AutoSize = true;
            this.lblNewPwd2.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.lblNewPwd2.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblNewPwd2.Location = new System.Drawing.Point(24, 114);
            this.lblNewPwd2.Name = "lblNewPwd2";
            this.lblNewPwd2.Size = new System.Drawing.Size(61, 19);
            this.lblNewPwd2.TabIndex = 4;
            this.lblNewPwd2.Text = "确认密码:";
            // 
            // txtNewPwd2
            // 确认新密码：必须与"新密码"完全一致才保存，防止输错
            // 【V2.18.50】y=106：上一行底 94 + 12（行距 46）。
            // 
            this.txtNewPwd2.AutoSize = false;
            this.txtNewPwd2.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.txtNewPwd2.Location = new System.Drawing.Point(112, 106);
            this.txtNewPwd2.Name = "txtNewPwd2";
            this.txtNewPwd2.Size = new System.Drawing.Size(240, 34);
            this.txtNewPwd2.TabIndex = 5;
            this.txtNewPwd2.UseSystemPasswordChar = true;
            // 
            // btnSavePwd
            // 蓝色主按钮"保存修改"：回车触发（Form.AcceptButton），逻辑在 BtnSavePwd_Click
            // 
            this.btnSavePwd.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnSavePwd.FlatAppearance.BorderSize = 0;
            this.btnSavePwd.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnSavePwd.Font = new System.Drawing.Font("Microsoft YaHei", 10F, System.Drawing.FontStyle.Bold);
            this.btnSavePwd.ForeColor = System.Drawing.Color.White;
            this.btnSavePwd.Location = new System.Drawing.Point(248, 168);
            this.btnSavePwd.Name = "btnSavePwd";
            this.btnSavePwd.Size = new System.Drawing.Size(104, 38);
            this.btnSavePwd.TabIndex = 7;
            this.btnSavePwd.Text = "保存修改";
            this.btnSavePwd.UseVisualStyleBackColor = false;
            this.btnSavePwd.Click += new System.EventHandler(this.BtnSavePwd_Click);
            // 
            // btnBack
            // 链接式"返回登录"：无底无边框、蓝字，点击切回登录面板（ShowLoginPanel）。
            // 【V2.18.49】Tag=UiRound.LinkButtonTag（原因见 btnChangePwd 注释）。
            // 
            this.btnBack.FlatAppearance.BorderSize = 0;
            this.btnBack.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnBack.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.btnBack.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnBack.Location = new System.Drawing.Point(24, 170);
            this.btnBack.Name = "btnBack";
            this.btnBack.Size = new System.Drawing.Size(100, 34);
            this.btnBack.TabIndex = 6;
            this.btnBack.Tag = IrisVision.Utils.UiRound.LinkButtonTag;
            this.btnBack.Text = "返回登录";
            this.btnBack.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.btnBack.UseVisualStyleBackColor = true;
            this.btnBack.Click += new System.EventHandler(this.ShowLoginPanel);
            // 
            // lblPwdHint
            // 改密码提示（灰色小字）：提醒长度与"改完需用新密码登录"
            // 【V2.18.50】y=146：上方"确认密码框"底部 140（间距 6）、下方"按钮行顶"168（间距 5）。
            // ⚠️ 提示是 AutoSize 宽约 200px（左缘 114 → 右缘 ~314），与右下【保存修改】(x=248)
            //    在水平方向重叠；因此**垂直方向必须留出净空隙**，绝不能与按钮行贴边/交叠
            //    （V2.18.49 上一版 y=140 高 17 → 底 157，按钮顶 156，实拍会压住按钮左半）。
            // 
            this.lblPwdHint.AutoSize = true;
            this.lblPwdHint.Font = new System.Drawing.Font("Microsoft YaHei", 9F);
            this.lblPwdHint.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(150)))), ((int)(((byte)(150)))), ((int)(((byte)(150)))));
            this.lblPwdHint.Location = new System.Drawing.Point(114, 146);
            this.lblPwdHint.Name = "lblPwdHint";
            this.lblPwdHint.Size = new System.Drawing.Size(220, 17);
            this.lblPwdHint.TabIndex = 8;
            this.lblPwdHint.Text = "新密码至少 6 位，改后需用新密码登录";
            // 
            // LoginForm
            // 【V1.9.4】窗体高度 280→256：下方空白过多，两个面板内容（按钮行最高点 ~196）
            //   在 208 高的面板里仍有余量，不会裁切；横幅 48 + 面板 208 = 256。
            // 【V2.18.49】输入框由 25 加高到 34 后三行整体下移。
            // 【V2.18.50】两个面板统一"34px 框 + 12px 净距"节奏（用户反馈登录框间距不匀）：
            //   登录面板 密码框底 102 → 复选框 117~140（视觉居中，见 chkRemember 注释）
            //   → 按钮行 149~187，底余 45；
            //   改密码面板 三行 14/60/106（行距 46）→ 提示 146~163 → 按钮行 168~206，底余 26。
            //   两面板内容最低点 206 < 面板可视高 232，不裁切。
            //   改任何一行的 y/高度后，务必按"上一行底 + 间距"逐行重算并复核底部余量。
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 19F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(380, 256);
            this.Controls.Add(this.pnlLogin);
            this.Controls.Add(this.pnlChangePwd);
            this.Controls.Add(this.pnlHeader);
            this.Font = new System.Drawing.Font("Microsoft YaHei", 10F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "LoginForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "账号登录";
            this.pnlHeader.ResumeLayout(false);
            this.pnlLogin.ResumeLayout(false);
            this.pnlLogin.PerformLayout();
            this.pnlChangePwd.ResumeLayout(false);
            this.pnlChangePwd.PerformLayout();
            this.ResumeLayout(false);
        }

        #endregion

        // 设计器声明的字段（命名遵循匈牙利前缀规范：lbl=Label / txt=TextBox / btn=Button / pnl=Panel）
        private Panel pnlHeader;
        private Label lblBanner;
        private Panel pnlLogin;
        private Label lblUser;
        private TextBox txtUser;
        private Label lblPwd;
        private TextBox txtPwd;
        private CheckBox chkRemember;
        private Kaleidoscope.UI.WinForms.KxPillButton btnChangePwd;
        private Kaleidoscope.UI.WinForms.KxPillButton btnLogin;
        private Panel pnlChangePwd;
        private Label lblOldPwd;
        private TextBox txtOldPwd;
        private Label lblNewPwd;
        private TextBox txtNewPwd;
        private Label lblNewPwd2;
        private TextBox txtNewPwd2;
        private Label lblPwdHint;
        private Kaleidoscope.UI.WinForms.KxPillButton btnBack;
        private Kaleidoscope.UI.WinForms.KxPillButton btnSavePwd;

        /// <summary>历史账号下拉箭头（V2.18.68）：叠在用户名输入框壳的右端圆角内侧。</summary>
        private IrisVision.Controls.InputDropdownArrow btnUserDrop;

        /// <summary>下拉箭头的悬停提示（无文字控件的可发现性，见 Designer 里 tipUserDrop 注释）。</summary>
        private ToolTip tipUserDrop;
    }
}
