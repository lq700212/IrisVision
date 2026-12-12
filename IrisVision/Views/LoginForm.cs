using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using IrisVision.Controls;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// 登录角色（V1.12.0 双账号；V2.18.16 起接统一账号表，新增操作员档；V2.18.19 菜单权限口径）：
    /// LoginForm 校验通过后置入 Role 属性，MainForm 据此决定【设置】下拉哪些菜单项出现：
    ///   Admin → 显示【系统配置】（点击进 SettingsForm）；
    ///   Developer → 显示【系统配置】+【软件调试】（后者进 DeveloperModeForm）；
    ///   Operator → 两个入口都不显示（只登录标识身份）。
    /// </summary>
    public enum LoginRole
    {
        /// <summary>未登录/取消（默认值，调用方应忽略）</summary>
        None,

        /// <summary>普通账号（含 admin 与自定义账号）：可进系统配置</summary>
        Admin,

        /// <summary>开发者账号：系统配置 + 软件调试（开发者模式）+ 用户管理（最高权限）</summary>
        Developer,

        /// <summary>操作员账号（V2.18.16）：只登录标识身份，不允许改配置，也不显示调试入口</summary>
        Operator
    }

    /// <summary>
    /// 统一账号登录对话框（V1.9.0 引入；V2.18.16 接入正式用户系统）：
    /// 既是登录入口，也是当前账号改密入口。
    ///
    /// 【V2.18.16 账号体系变更（重要）】旧版只认 appconfig.json 里的 admin/dev 两个固定账号；
    /// 现改为统一账号表 Config/Users.ini（UserStore），支持任意数量账号、三种角色：
    ///   - dev（开发者）→ 系统配置 + 【设置】下拉里的"软件调试"（开发者模式，用户管理/通讯验证）；
    ///   - user（普通账号，含 admin）→ 系统配置；
    ///   - operator（操作员）→ 只登录标识身份，【设置】下拉不出现配置/调试入口。
    /// 首次创建账号表时用旧配置里的 admin/dev 账号与哈希播种（现场改过的密码不会失效）。
    ///
    /// 【界面布局】
    /// ┌────────────────────────────────────────────┐
    /// │          ▓ 账号登录（横幅）▓                 │
    /// ├────────────────────────────────────────────┤
    /// │  用户名:  [txtUser（默认填上次登录账号）    ▼] │  ← ▼=历史账号下拉（V2.18.68）
    /// │  密　码:  [txtPwd               ]          │
    /// │  [x]记住密码                               │
    /// │  [修改密码]                  [登 录]        │
    /// ├────────────────────────────────────────────┤
    /// │          ▓ 修改密码（横幅）▓                │
    /// ├────────────────────────────────────────────┤
    /// │  原密码:  [txtOldPwd            ]          │
    /// │  新密码:  [txtNewPwd            ]          │
    /// │  确认密码:[txtNewPwd2           ]          │
    /// │  提示: 至少 6 位（灰色小字）                │
    /// │  [返回登录]                  [保存修改]      │
    /// └────────────────────────────────────────────┘
    /// 两个面板（pnlLogin / pnlChangePwd）切换显示，横幅文字跟随变化。
    ///
    /// 【交互】
    ///   - 账号框默认填“上次登录账号”（登录成功时记录），首次运行回落到配置里的管理员账号；
    ///   - 【V2.18.68】账号框右端的 ▼ 列出“登录过的所有账号”（LoginStore 历史，最多 10 条、
    ///     最近登录置顶）；点选即回填账号——若该账号有“记住密码”记录，密码一并回填并勾上
    ///     复选框，否则清空密码框、焦点落到密码框等用户输入。无历史时箭头隐藏；
    ///   - 记住密码（chkRemember）：勾选后登录成功把“账号+密码”用 Windows DPAPI 加密存到
    ///     %LOCALAPPDATA%\IrisVision\remembered_{账号}.dat（按账号每户一文件，互不影响）；
    ///     取消勾选则清掉该账号旧记录；
    ///   - 修改密码：任何账号都能改自己的密码（验证原密码 → 新密码两次一致且 ≥6 位）；
    ///   - 密码只存 SHA-256 哈希（SecurityUtil.HashPassword），配置文件里看不到明文。
    /// </summary>
    public partial class LoginForm : Form
    {
        private readonly AppConfig _config; // 持有整个配置：播种账号表 + 旧配置兼容用

        /// <summary>
        /// 登录成功后的角色（V1.12.0；V2.18.16 扩为三档）：调用方 ShowDialog 返回 OK 后据此分流。
        /// 默认 None；BtnLogin_Click 校验通过时按 UserStore.Verify 结果置位。
        /// </summary>
        public LoginRole Role { get; private set; } = LoginRole.None;

        /// <summary>
        /// 登录成功的账号名（V2.18.16）：主界面标题栏显示当前用户、用户管理定位账号都用它。
        /// 未登录时为空串。
        /// </summary>
        public string UserName { get; private set; } = "";

        public LoginForm(AppConfig config)
        {
            _config = config ?? new AppConfig();
            InitializeComponent();
            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision，
            // 与桌面快捷方式/资源管理器图标同一来源，见 Utils\AppIcon 类注释）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;
            ShowLoginPanel(null, EventArgs.Empty); // 默认显示登录面板

            // 账号表播种（V2.18.16，幂等）：首次创建时沿用旧配置里的 admin/dev 账号与哈希，
            // 现场改过的密码升级后仍然有效；之后账号表就是唯一事实来源。
            try { UserStore.EnsureSeeded(_config); } catch { }

            // 默认账号：上次登录账号 > 旧配置管理员账号 > "admin"（配置被手改成空串也不留空框）。
            string defUser = LoginStore.ReadLastUser();
            if (!LoginStore.IsValidAccountName(defUser))
                defUser = (_config.Security.AdminUser ?? "").Trim();
            if (defUser.Length == 0) defUser = UserStore.AdminUser;
            txtUser.Text = defUser;

            // 记住密码回填：只回填该账号自己的记录（按账号分文件，互不串号）。
            string savedPwd;
            if (LoginStore.TryLoadPassword(defUser, out savedPwd))
            {
                txtPwd.Text = savedPwd;
                chkRemember.Checked = true; // 回填了就把勾选框也带上，用户能一眼看出"记住了"
            }

            txtUser.Focus();
            txtUser.SelectAll(); // 选中整个账号文本，用户若想改直接输入即覆盖
            ApplyLanguage();    // V2.15.0 国际化：按当前语言初始化全部文本
            ApplyTheme();       // V2.16.2 深色模式：打开瞬间按当前主题上色（模态期间主题不变，无需订阅事件）
            // V2.18.13：弹窗圆角化（去系统边框 + 窗体圆角 + 内容按钮胶囊化）。
            // 本窗已有蓝色横幅标题栏（pnlHeader），EnsureRoundDialogHeader 会跳过补标题栏。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：登录框在 4K/大屏上原来只有 380px 宽，居中小得可怜；
            // 现在按工作区等比放大（最多 1.25 倍）并居中，小屏则保持原尺寸。
            UiLayout.FitDialog(this);
            // V2.18.68：历史账号下拉箭头。必须在 FitDialog 之后初始化——箭头几何按
            // "缩放后的用户名壳 Bounds"现算，先算会被随后的整窗 Scale 再乘一遍比例。
            InitUserHistoryDropdown();
        }

        /// <summary>ESC 键：改密码面板时先回登录面板；登录面板时直接关闭（同取消）。</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                if (pnlChangePwd.Visible)
                {
                    ShowLoginPanel(null, EventArgs.Empty);
                }
                else
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
                e.Handled = true;
            }
        }

        // ────────────── 历史账号下拉（V2.18.68）──────────────

        /// <summary>
        /// 初始化"历史账号下拉"（V2.18.68）：定位箭头 + 按历史有无决定显隐，
        /// 并订阅布局事件在后续缩放/DPI 变化后重算几何。
        /// <para>【为什么必须在 UiLayout.FitDialog 之后调用】箭头几何按"套壳输入框的最终
        /// Bounds"现算；FitDialog 会整窗 Scale（坐标 ×缩放比例），先算会被再乘一遍。</para>
        /// </summary>
        private void InitUserHistoryDropdown()
        {
            LayoutUserDropArrow();
            RefreshUserDropVisibility();

            // 窗口真正显示前布局可能再微调（FitDialog 居中/夹紧、多屏 DPI 变化）：
            // Shown 时按最终几何再算一遍，避免箭头停在设计态位置。
            Shown += (s, e) =>
            {
                LayoutUserDropArrow();
                RefreshUserDropVisibility();
            };

            // 文本框若被其它逻辑挪动/改宽（未来按语言调整登录框版式、运行时 DPI 变化），
            // 箭头必须跟着壳走，否则会与输入框错位。
            txtUser.LocationChanged += (s, e) => LayoutUserDropArrow();
            txtUser.SizeChanged += (s, e) => LayoutUserDropArrow();
        }

        /// <summary>
        /// 按登录历史有无显示/隐藏箭头：无历史时点开也是空菜单，不如不显示
        /// （首次安装、或清空过 %LOCALAPPDATA%\IrisVision\login.json 的场景）。
        /// </summary>
        private void RefreshUserDropVisibility()
        {
            if (btnUserDrop == null || btnUserDrop.IsDisposed) return;
            bool hasHistory = LoginStore.ReadHistory().Count > 0;
            btnUserDrop.Visible = hasHistory;
            if (hasHistory) LayoutUserDropArrow();
        }

        /// <summary>
        /// 把箭头摆到用户名输入框右端的空隙里（壳右端圆角内侧、文本框右缘之外），
        /// 几何全部走 <see cref="InputDropdownArrow.ComputeBounds"/> 纯函数
        /// （运行时与 TestRunner/UiProbe 共用同一套算法，杜绝"测的和跑的不一样"）。
        /// </summary>
        private void LayoutUserDropArrow()
        {
            if (btnUserDrop == null || btnUserDrop.IsDisposed) return;

            Control shell = FindUserInputShell();
            Rectangle shellBounds = shell != null ? shell.Bounds : txtUser.Bounds;
            btnUserDrop.Bounds = InputDropdownArrow.ComputeBounds(shellBounds, txtUser.Bounds);

            // 底色必须取"壳"的实底：库的深色输入框底（10,19,34）与宿主 AppTheme.InputBackground
            // （62,62,68）不是同一个值，铺错会在壳上留下一块明显色差（箭头铺的是父容器坐标系，
            // 自己透明/铺面板色都会露馅）。
            btnUserDrop.BackColor = shell != null ? shell.BackColor : AppTheme.InputBackground;

            // 壳由 KxPillInputConverter 在套壳时插到文本框"下层"；箭头必须保证在最上层，
            // 否则会被壳或文本框盖住（Controls.Add 后加的在底层，这里显式提上来）。
            btnUserDrop.BringToFront();
        }

        /// <summary>
        /// 找用户名输入框的圆角外壳（库 KxPillInputConverter 的 KxPillShell）。
        /// <para>【为什么按类型名找】库把 KxPillShell 定义为 internal，宿主不能直接引用类型；
        /// 这里按"类型名 + 几何包含关系"双重判定——壳必须完整包住文本框，
        /// 避免以后登录框出现多个输入框时误配到别人的外壳。</para>
        /// <para>找不到时返回 null，调用方回退用 txtUser.Bounds 定位（箭头紧贴文本框右侧，仍可用）。</para>
        /// </summary>
        private Control FindUserInputShell()
        {
            Control best = null;
            foreach (Control c in pnlLogin.Controls)
            {
                if (c == null || c is TextBox) continue;
                if (c.GetType().Name != "KxPillShell") continue;
                // 几何包含：壳必须完整包住文本框（左/上在外、右/下在外）。
                if (c.Left > txtUser.Left || c.Right < txtUser.Right) continue;
                if (c.Top > txtUser.Top || c.Bottom < txtUser.Bottom) continue;
                // 万一命中多个（理论上不会），取面积最大的那个（=真正的外壳）。
                if (best == null || c.Width * c.Height > best.Width * best.Height) best = c;
            }
            return best;
        }

        /// <summary>
        /// 点箭头：列出登录历史（最近登录置顶、最多 <see cref="LoginStore.MaxHistory"/> 条），
        /// 点选即回填账号（见 <see cref="ApplyUserHistoryPick"/>）。
        /// <para>菜单复用主界面标题栏的 <see cref="DropdownMenu"/>（圆角卡片 + 10pt 字体下限 +
        /// 失焦关闭 + 键盘 ↑↓/Enter），视觉语言与【设置 ▾】完全一致。</para>
        /// </summary>
        private void BtnUserDrop_Click(object sender, EventArgs e)
        {
            List<string> history = LoginStore.ReadHistory();
            if (history.Count == 0) return;

            var items = new List<DropdownMenuItem>(history.Count);
            foreach (string user in history)
            {
                string picked = user;   // 闭包捕获：显式复制，避免循环变量引用被后续迭代改写
                items.Add(DropdownMenuItem.Action(user, () => ApplyUserHistoryPick(picked)));
            }
            // host 用输入框的"外壳"（KxPillShell）——壳的 Bounds 就是用户眼里输入框的外框：
            // 菜单左缘与壳左缘对齐、宽度与壳同宽，才是标准"下拉框"观感。
            // 【为什么不用 txtUser】它内缩在壳里 19px（设计态 131 vs 112），拿它当锚点菜单
            // 会整体右移、还比输入框窄一截；不用 14px 箭头则会悬到窗体右外侧。
            // 壳找不到（异常布局）才退回 txtUser。
            // topMost=true：菜单需要压过 KxFrostDialog 的遮罩窗与登录框（见 DropdownMenu
            // 参数注释）；菜单失焦会自动关闭，不妨碍用户切换到其它应用。
            Control anchor = FindUserInputShell() ?? (Control)txtUser;
            DropdownMenu.Show(anchor, items, topMost: true);
        }

        /// <summary>
        /// 选中历史账号：填账号；有"记住密码"记录就同步回填密码并勾上复选框，
        /// 没有则清空密码框让用户直接输入。焦点最后落到密码框（下一步就是输密码/回车）。
        /// <para>【为什么同步回填密码】与"打开登录框时默认回填上次账号+密码"同一套
        /// <see cref="LoginStore.TryLoadPassword"/> 口径——用户点选账号就是想直接登录，
        /// 有记住记录却还要再输一遍密码，等于没记住。</para>
        /// </summary>
        private void ApplyUserHistoryPick(string user)
        {
            if (string.IsNullOrEmpty(user)) return;

            txtUser.Text = user;
            txtUser.SelectionStart = txtUser.TextLength;   // 光标到末尾，用户继续输入是追加语义

            string pwd;
            if (LoginStore.TryLoadPassword(user, out pwd))
            {
                txtPwd.Text = pwd;
                chkRemember.Checked = true;   // 回填即视为"该账号记住了"，与构造里的回填口径一致
            }
            else
            {
                txtPwd.Clear();
                chkRemember.Checked = false;
            }

            txtPwd.Focus();
        }

        // ────────────── 面板切换 ──────────────

        /// <summary>切到登录面板：隐藏改密码面板，回车=登录，焦点给用户名框。</summary>
        private void ShowLoginPanel(object sender, EventArgs e)
        {
            pnlChangePwd.Visible = false;
            pnlLogin.Visible = true;
            pnlLogin.BringToFront();
            lblBanner.Text = I18n.T("账号登录", "Account Login"); // V2.15.0 双语
            AcceptButton = btnLogin;
        }

        /// <summary>切到修改密码面板：隐藏登录面板，回车=保存，焦点给原密码框。
        /// <para>【V2.18.16】统一账号表后不再有"开发者账号不支持改密码"的限制——
        /// 任何账号都能改自己的密码（改的是 Config/Users.ini 里本账号那一行），
        /// 只有"账号不存在"才拦下（否则用户会白输三遍密码才报错）。</para></summary>
        private void ShowChangePwdPanel(object sender, EventArgs e)
        {
            string user = txtUser.Text.Trim();
            if (!UserStore.Exists(user))
            {
                MessageBox.Show(I18n.T(
                    "账号不存在，请先输入正确的账号名。",
                    "The account does not exist. Please enter a valid account name first."),
                    I18n.T("修改密码", "Change Password"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                txtUser.Focus();
                txtUser.SelectAll();
                return;
            }

            pnlLogin.Visible = false;
            pnlChangePwd.Visible = true;
            pnlChangePwd.BringToFront();
            lblBanner.Text = I18n.T("修改密码", "Change Password"); // V2.15.0 双语
            AcceptButton = btnSavePwd;
            txtOldPwd.Clear();
            txtNewPwd.Clear();
            txtNewPwd2.Clear();
            txtOldPwd.Focus();
        }

        // ────────────── 登录 ──────────────

        /// <summary>
        /// 点"登录"（或回车）：账号表校验（<see cref="UserStore.Verify"/>），通过则 DialogResult=OK 关闭。
        /// 用户名大小写不敏感（现场不用纠结 caps 键）；密码做 SHA-256 后精确匹配。
        /// <para>【V2.18.16】旧版在这里直接比对 appconfig.json 的 AdminUser/DevUser 两个哈希；
        /// 现改为统一账号表 Config/Users.ini——账号数量不限、角色三档（dev/user/operator），
        /// 校验逻辑全部收口在 UserStore.Verify，本窗体不再自己比哈希（两处比早晚会不一致）。</para>
        /// <para>校验通过后的动作：① 按角色置 <see cref="Role"/>；② 按勾选决定记住密码
        /// （DPAPI 按账号分文件，见 <see cref="LoginStore"/>）；③ 记账上次账号/历史/时间。</para>
        /// </summary>
        private void BtnLogin_Click(object sender, EventArgs e)
        {
            string user = txtUser.Text.Trim();
            int result = UserStore.Verify(user, txtPwd.Text);

            if (result == 0)
            {
                LogHelper.Warn($"登录失败（用户名={user}）");
                MessageBox.Show(I18n.T("用户名或密码错误，请重新输入。", "Incorrect user name or password. Please try again."),
                    I18n.T("登录失败", "Login Failed"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtPwd.Clear();
                txtPwd.Focus();
                return;
            }

            // 角色映射：2=开发者、3=操作员、其余（1）=普通账号（可进系统配置）
            if (result == 2) Role = LoginRole.Developer;
            else if (result == 3) Role = LoginRole.Operator;
            else Role = LoginRole.Admin;
            UserName = user;

            LogHelper.Info($"登录成功：{user}（角色={Role}）");

            // 记住密码：勾选则 DPAPI 加密存"该账号"的记录；未勾选则清掉该账号的旧记录。
            // 按账号分文件（remembered_{账号}.dat），一个账号记住不影响另一个账号，
            // 也不再有旧版"管理员/开发者互斥清理"那套特殊逻辑——不同账号各记各的，
            // 权限边界由登录后的角色判定保证，不靠"只留一条记住记录"。
            if (chkRemember.Checked)
                LoginStore.SavePassword(user, txtPwd.Text);
            else
                LoginStore.ClearPassword(user);

            // 记账：上次账号 + 账号历史（下拉候选，最多 10 条）+ 上次登录时间（徽章）
            LoginStore.RecordLoginSuccess(user);

            DialogResult = DialogResult.OK;
            Close();
        }

        // ────────────── 修改密码 ──────────────

        /// <summary>
        /// 点"保存修改"（或回车）：先验证原密码（=该账号当前密码），再校验新密码
        /// 两次一致且 ≥<see cref="UserStore.MinPasswordLength"/> 位，通过则写 Config/Users.ini。
        /// <para>【V2.18.16】不再写 appconfig.json：账号表是唯一事实来源。写盘走
        /// <see cref="UserStore.SetPassword"/>（内部 SHA-256 + 整表重写 + 临时文件防断电）。</para>
        /// <para>保存后停留在改密码面板并提示，方便继续改；下次登录用新密码。</para>
        /// </summary>
        private void BtnSavePwd_Click(object sender, EventArgs e)
        {
            string user = txtUser.Text.Trim();

            // ① 原密码校验：走账号表（与登录同一套哈希比对，避免"登录能过、改密说原密码错"）
            if (UserStore.Verify(user, txtOldPwd.Text) == 0)
            {
                MessageBox.Show(I18n.T("原密码不正确，请重新输入。", "The current password is incorrect. Please re-enter it."),
                    I18n.T("修改密码", "Change Password"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtOldPwd.Clear();
                txtOldPwd.Focus();
                return;
            }

            // ② 新密码长度（门槛与用户管理、AddUser 共用同一个常量）
            string newPwd = txtNewPwd.Text;
            if (newPwd.Length < UserStore.MinPasswordLength)
            {
                MessageBox.Show(I18n.T(
                    "新密码至少 " + UserStore.MinPasswordLength + " 位，请重新输入。",
                    "New password must be at least " + UserStore.MinPasswordLength + " characters. Please re-enter it."),
                    I18n.T("修改密码", "Change Password"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtNewPwd.Clear();
                txtNewPwd.Focus();
                return;
            }
            if (newPwd != txtNewPwd2.Text)
            {
                MessageBox.Show(I18n.T("两次输入的新密码不一致，请重新输入。", "The two new passwords do not match. Please re-enter them."),
                    I18n.T("修改密码", "Change Password"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtNewPwd2.Clear();
                txtNewPwd2.Focus();
                return;
            }

            // ③ 落盘（失败只可能来自文件被占用/无写权限，账号表内部吞异常回 false）
            if (!UserStore.SetPassword(user, newPwd))
            {
                MessageBox.Show(I18n.T(
                    "密码保存失败（账号表 Config\\Users.ini 无法写入），请检查文件是否被占用或目录权限。",
                    "Failed to save the password (Config\\Users.ini is not writable). Check whether the file is locked or the folder is read-only."),
                    I18n.T("修改密码", "Change Password"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // ④ 记住密码同步：勾了就更新成新密码（否则下次回填旧密码登录失败），没勾就清掉
            if (chkRemember.Checked)
                LoginStore.SavePassword(user, newPwd);
            else
                LoginStore.ClearPassword(user);

            LogHelper.Info($"账号密码已修改并写盘：{user}");
            MessageBox.Show(I18n.T("密码修改成功，下次登录请使用新密码。", "Password changed. Use the new password next time you log in."),
                I18n.T("修改密码", "Change Password"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            ShowLoginPanel(null, EventArgs.Empty); // 改完切回登录面板，用新密码登录即可
            txtPwd.Clear();
            txtPwd.Focus();
        }

        /// <summary>
        /// V2.15.0 国际化：按当前语言刷新本窗体全部界面文字。
        /// 在构造函数末尾调用（模态对话框打开瞬间按当前语言初始化；模态期间语言不会变化）。
        /// Designer 里的静态中文文本保持原样（方便 VS 设计器维护布局），运行时统一在这里覆盖。
        /// </summary>
        private void ApplyLanguage()
        {
            this.Text = I18n.T("账号登录", "Account Login");
            lblBanner.Text = I18n.T("账号登录", "Account Login"); // 面板切换时会再按语义覆盖（登录/改密码）
            lblUser.Text = I18n.T("用户名:", "User Name:");
            lblPwd.Text = I18n.T("密　码:", "Password:");
            chkRemember.Text = I18n.T("记住密码", "Remember Password");
            btnChangePwd.Text = I18n.T("修改密码", "Change Password");
            btnLogin.Text = I18n.T("登 录", "Log In");
            lblOldPwd.Text = I18n.T("原密码:", "Current Password:");
            lblNewPwd.Text = I18n.T("新密码:", "New Password:");
            lblNewPwd2.Text = I18n.T("确认密码:", "Confirm Password:");
            btnSavePwd.Text = I18n.T("保存修改", "Save");
            btnBack.Text = I18n.T("返回登录", "Back to Login");
            lblPwdHint.Text = I18n.T("新密码至少 6 位，改后需用新密码登录", "New password must be at least 6 characters; use it next login");

            // V2.15.6：改密码面板输入框布局随语言切换——中文标签短（原密码:/新密码:/确认密码:），
            // 用宽输入框（左缘 112、宽 240）；英文标签变长（Current Password: 等最长 133px），
            // 输入框收窄并右移（左缘 170、宽 182）让左侧标题完整显示、互不重叠。
            // Designer 静态值保持中文版式（方便 VS 设计器维护），这里按语言覆盖。
            bool en = I18n.Language == "en-US";
            int pwdLeft = en ? 170 : 112;
            int pwdWidth = en ? 182 : 240;
            txtOldPwd.Location = new System.Drawing.Point(pwdLeft, txtOldPwd.Top);
            txtOldPwd.Width = pwdWidth;
            txtNewPwd.Location = new System.Drawing.Point(pwdLeft, txtNewPwd.Top);
            txtNewPwd.Width = pwdWidth;
            txtNewPwd2.Location = new System.Drawing.Point(pwdLeft, txtNewPwd2.Top);
            txtNewPwd2.Width = pwdWidth;

            // V2.15.6：改密码提示（lblPwdHint）英文文字较长（约 366px），在改密码面板内左右居中；
            // 中文提示较短，保持原左对齐（左缘 114，与输入框文字起点对齐）。
            // 注意：AutoSize 下 Width 已随上一步 lblPwdHint.Text 更新，这里按最终宽度算 Left。
            lblPwdHint.Left = en ? (pnlChangePwd.ClientSize.Width - lblPwdHint.Width) / 2 : 114;

            // V2.18.49：两个链接按钮按文字实测宽度收缩。
            // 【为什么】KxPillButton 的文字固定"水平居中"绘制（PaintDefault 的 TextFormatFlags），
            // 设计器里的 TextAlign=MiddleLeft 对它**无效**——按钮宽 100 时"修改密码"会飘在
            // 24~124 的中间（约 46 起），不像链接、像一枚被挤偏的按钮。宽度贴着文字后，
            // 居中绘制 ≈ 左对齐起点，中文/英文（Change Password / Back to Login）都自然。
            // 高度保持设计器的 34（KxPillButton 是 Button 子类，AutoSize 会连高度一起改，不用）。
            btnChangePwd.Width = TextRenderer.MeasureText(btnChangePwd.Text, btnChangePwd.Font).Width + 6;
            btnBack.Width = TextRenderer.MeasureText(btnBack.Text, btnBack.Font).Width + 6;

            // V2.18.68：历史账号下拉箭头的悬停提示 + 无障碍名（无文字控件的可发现性，
            // 参考 CircleAddButton 红线；两者都要随语言切换，否则切英文后残留中文）。
            string dropTip = I18n.T("登录过的账号", "Recent accounts");
            tipUserDrop.SetToolTip(btnUserDrop, dropTip);
            btnUserDrop.AccessibleName = dropTip;
        }

        /// <summary>
        /// 主题上色（V2.16.2 深色模式）：打开瞬间按当前主题全量上色。
        /// 蓝横幅（pnlHeader 品牌蓝）由 AppTheme 自动保留，不会被洗灰。
        /// 模态期间主题不变，无需订阅 ThemeChanged 事件。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);

            // V2.18.68：历史账号下拉箭头是宿主自定义控件（不在 AppTheme 的控件类型白名单里），
            // 且它的底色要跟"输入框套壳"的实底（库调色板）而不是父面板，故单独刷：
            // 箭头墨色按主题、悬停品牌蓝，几何与底色由 LayoutUserDropArrow 统一处理。
            if (btnUserDrop != null && !btnUserDrop.IsDisposed)
            {
                btnUserDrop.ArrowColor = AppTheme.TextSecondary;
                btnUserDrop.HoverArrowColor = AppTheme.PrimaryBlue;
                LayoutUserDropArrow();
            }
        }
    }
}
