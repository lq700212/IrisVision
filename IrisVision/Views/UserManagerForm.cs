using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// 用户管理对话框（V2.18.16 新增，仅开发者角色可打开）。
    ///
    /// 【干什么】维护统一账号表 Config/Users.ini：查看全部账号、新增账号、重置密码、删除账号。
    ///   账号表由 <see cref="UserStore"/> 读写，密码只存 SHA-256 哈希，界面永远看不到明文
    ///   （连"显示密码"都没有——忘了就重置，这是账号系统唯一正确的做法）。
    ///
    /// ┌──────────────────────────────────────────────────────────────┐
    /// │▓ 用户管理（pnlHeader 蓝色横幅，白字居中）▓                      │
    /// ├──────────────────────────────────────────────────────────────┤
    /// │  账号        | 角色        | 类型                             │
    /// │  ────────────────────────────────────────                    │
    /// │  admin       | 普通账号    | 内置（不可删除）                  │
    /// │  dev         | 开发者      | 内置（不可删除）                  │
    /// │  Operator    | 操作员      | 内置（不可删除）                  │
    /// │  zhangsan    | 普通账号    | 自定义                            │
    /// │  （gridAccounts，整行选中；选中一行自动把账号名填进下方输入框）  │
    /// ├──────────────────────────────────────────────────────────────┤
    /// │  账号:[txtUser] 密码:[txtPwd] 确认:[txtPwd2]                  │
    /// │  [新增账号] [重置密码] [删除账号]                              │
    /// │  提示：密码只存 SHA-256 哈希，无法查看；新密码至少 6 位。        │
    /// │                                              [关 闭]          │
    /// └──────────────────────────────────────────────────────────────┘
    ///
    /// 【规则（与 HJVision 账号体系一致，写死在 UserStore 里，本窗只负责提示）】
    ///   · 账号名 1~32 位字母/数字/_-.，忽略大小写唯一；
    ///   · 密码 ≥ <see cref="UserStore.MinPasswordLength"/> 位，只存哈希；
    ///   · 内置三个账号（admin/dev/Operator）不可删除——删掉 dev 就没人能再进用户管理，
    ///     删掉 admin 就没人能进系统配置，现场直接锁死；
    ///   · 新增的自定义账号一律"普通账号"角色（可进系统配置，不能进用户管理）。
    ///
    /// 【线程】纯 UI + 小文件读写（Users.ini 几十行），主线程直接操作；UserStore 内部吞异常，
    ///   失败只返回 false，本窗按 false 弹提示，绝不会因为账号文件损坏把程序带崩。
    /// </summary>
    public class UserManagerForm : Form
    {
        /// <summary>当前登录账号（构造传入）：用于禁止"删掉自己"（会把自己当场锁在外面）。</summary>
        private readonly string _currentUser;

        // ── 控件 ──
        private Panel _pnlHeader;
        private Label _lblBanner;
        private DataGridView _grid;
        private Panel _pnlEdit;
        private Label _lblUser;
        private TextBox _txtUser;
        private Label _lblPwd;
        private TextBox _txtPwd;
        private Label _lblPwd2;
        private TextBox _txtPwd2;
        private Button _btnAdd;
        private Button _btnReset;
        private Button _btnDelete;
        private Label _lblTip;
        private Button _btnClose;

        // 列名常量：ApplyLanguage 与填充共用，避免两处写字符串对不上（拼错就整列找不到）。
        private const string ColUser = "colUser";
        private const string ColRole = "colRole";
        private const string ColKind = "colKind";

        /// <summary>
        /// 创建用户管理对话框。
        /// </summary>
        /// <param name="currentUser">当前登录账号（禁止删除自己；可为空）。</param>
        public UserManagerForm(string currentUser)
        {
            _currentUser = (currentUser ?? "").Trim();
            BuildLayout();
            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision）。
            var appIcon = AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;
            LoadAccounts();
            ApplyLanguage();
            ApplyTheme();
            // V2.18.13：弹窗圆角化——本窗自带蓝色横幅（Tag 已标记），会自动补右上角关闭钮。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：按所在屏工作区等比缩放 + 居中（MakeFormRound 之后调用）。
            UiLayout.FitDialog(this);
        }

        // ==================================================================
        // 布局（纯代码，不依赖 Designer；风格对齐 ModelIndexEditForm/LoginForm）
        // ==================================================================
        private void BuildLayout()
        {
            Text = "用户管理";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(680, 470);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            // ── ① Fill 容器先 Add（WinForms Dock 顺序红线：见 Kaleidoscope AGENTS.md）──
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Font = new Font("Microsoft YaHei UI", 9.5F)
            };
            _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = ColUser,
                HeaderText = "账号",
                FillWeight = 40,
                MinimumWidth = 160
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = ColRole,
                HeaderText = "角色",
                FillWeight = 25,
                MinimumWidth = 110
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = ColKind,
                HeaderText = "类型",
                FillWeight = 35,
                MinimumWidth = 150
            });
            _grid.SelectionChanged += (s, e) => OnGridSelectionChanged();
            Controls.Add(_grid);

            // ── ② 编辑区（Dock=Bottom，后 Add 贴外缘）──
            _pnlEdit = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 150,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8)
            };
            _lblUser = new Label { AutoSize = true, Text = "账号:", Location = new Point(14, 14) };
            _txtUser = new TextBox
            {
                Location = new Point(60, 10),
                Width = 150,
                Font = new Font("Microsoft YaHei UI", 9.5F)
            };
            _lblPwd = new Label { AutoSize = true, Text = "密码:", Location = new Point(226, 14) };
            _txtPwd = new TextBox
            {
                Location = new Point(272, 10),
                Width = 150,
                UseSystemPasswordChar = true,
                Font = new Font("Microsoft YaHei UI", 9.5F)
            };
            _lblPwd2 = new Label { AutoSize = true, Text = "确认:", Location = new Point(438, 14) };
            _txtPwd2 = new TextBox
            {
                Location = new Point(484, 10),
                Width = 150,
                UseSystemPasswordChar = true,
                Font = new Font("Microsoft YaHei UI", 9.5F)
            };
            _btnAdd = new Kaleidoscope.UI.WinForms.KxPillButton { Text = "新增账号", Location = new Point(14, 48), Size = new Size(104, 30) };
            _btnReset = new Kaleidoscope.UI.WinForms.KxPillButton { Text = "重置密码", Location = new Point(128, 48), Size = new Size(104, 30) };
            _btnDelete = new Kaleidoscope.UI.WinForms.KxPillButton { Text = "删除账号", Location = new Point(242, 48), Size = new Size(104, 30) };
            _lblTip = new Label
            {
                AutoSize = false,
                Location = new Point(14, 88),
                Size = new Size(540, 40),
                ForeColor = Color.FromArgb(120, 132, 145),
                Text = "密码只存 SHA-256 哈希，无法查看；忘记密码请用【重置密码】。新密码至少 6 位。"
            };
            _btnClose = new Kaleidoscope.UI.WinForms.KxPillButton { Text = "关 闭", Location = new Point(560, 88), Size = new Size(104, 32) };

            // 主操作（新增/重置）用品牌蓝底白字，删除用红底白字（危险操作一眼可辨），关闭用白底。
            StylePrimary(_btnAdd);
            StylePrimary(_btnReset);
            StyleDanger(_btnDelete);
            StyleSecondary(_btnClose);

            _btnAdd.Click += (s, e) => OnAddUser();
            _btnReset.Click += (s, e) => OnResetPassword();
            _btnDelete.Click += (s, e) => OnDeleteUser();
            _btnClose.Click += (s, e) => Close();

            _pnlEdit.Controls.AddRange(new Control[]
            {
                _lblUser, _txtUser, _lblPwd, _txtPwd, _lblPwd2, _txtPwd2,
                _btnAdd, _btnReset, _btnDelete, _lblTip, _btnClose
            });
            Controls.Add(_pnlEdit);

            // ── ③ 顶部横幅最后 Add（贴最外缘）──
            _pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Color.FromArgb(52, 152, 219),
                // Tag 标记：UiRound.FindDialogHeader 靠它识别"这是标题栏"，
                // 不标记会再补一条标题栏（重复横幅）。见 UiRound.HeaderTag 注释。
                Tag = UiRound.HeaderTag
            };
            _lblBanner = new Label
            {
                Dock = DockStyle.Fill,
                Text = "用户管理",
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei", 14F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter
            };
            _pnlHeader.Controls.Add(_lblBanner);
            Controls.Add(_pnlHeader);

            // 回车=新增、Esc=关闭（账号维护高频，键盘操作顺手）
            AcceptButton = _btnAdd;
            CancelButton = _btnClose;
        }

        /// <summary>主按钮样式：品牌蓝底白字（与登录/设置按钮同一主色）。</summary>
        private static void StylePrimary(Button b)
        {
            b.BackColor = Color.FromArgb(52, 152, 219);   // 语义标记（UiRound.StyleButtons 据此判主按钮）
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
            b.Font = new Font("Microsoft YaHei UI", 9.5F);
            var pill = b as Kaleidoscope.UI.WinForms.KxPillButton;
            if (pill != null) { pill.Accent = b.BackColor; pill.BorderWidth = 0; }
            else { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; }
        }

        /// <summary>危险按钮样式：红底白字（删除账号不可撤销）。</summary>
        private static void StyleDanger(Button b)
        {
            b.BackColor = Color.FromArgb(229, 72, 77);
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
            b.Font = new Font("Microsoft YaHei UI", 9.5F);
            var pill = b as Kaleidoscope.UI.WinForms.KxPillButton;
            if (pill != null) { pill.Accent = b.BackColor; pill.BorderWidth = 0; }
            else { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; }
        }

        /// <summary>次要按钮样式：白底深蓝字 + 描边（关闭/取消）。</summary>
        private static void StyleSecondary(Button b)
        {
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(52, 73, 94);
            b.Cursor = Cursors.Hand;
            b.Font = new Font("Microsoft YaHei UI", 9.5F);
            var pill = b as Kaleidoscope.UI.WinForms.KxPillButton;
            if (pill != null)
            {
                pill.Accent = b.BackColor;
                pill.BorderColor = Color.FromArgb(180, 200, 214);
                pill.BorderWidth = 1;
            }
            else
            {
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = Color.FromArgb(180, 200, 214);
            }
        }

        // ==================================================================
        // 数据与操作
        // ==================================================================

        /// <summary>
        /// 重新载入账号表并填表（新增/重置/删除后都调它，保证界面与文件一致）。
        /// <para>行 Tag 存账号名：表格是只读展示，账号名从 Tag 取（不解析单元格文本，
        /// 避免将来改显示格式时把账号名一起改坏）。</para>
        /// </summary>
        private void LoadAccounts()
        {
            _grid.Rows.Clear();
            List<UserAccount> accounts = UserStore.LoadAccounts();
            foreach (UserAccount a in accounts)
            {
                int idx = _grid.Rows.Add(
                    a.Name,
                    RoleDisplayText(a.Role),
                    UserStore.IsBuiltInUser(a.Name)
                        ? I18n.T("内置（不可删除）", "Built-in (protected)")
                        : I18n.T("自定义", "Custom"));
                _grid.Rows[idx].Tag = a.Name;
            }
            // 选中第一行（没有账号时不选，按钮操作会提示"先选一行"）
            if (_grid.Rows.Count > 0)
                _grid.Rows[0].Selected = true;
        }

        /// <summary>角色内部名 → 界面显示名（dev/operator/user 三档，与 UserRoles 对应）。</summary>
        private string RoleDisplayText(string role)
        {
            if (string.Equals(UserRoles.Normalize(role), UserRoles.Dev, StringComparison.OrdinalIgnoreCase))
                return I18n.T("开发者", "Developer");
            if (string.Equals(UserRoles.Normalize(role), UserRoles.Operator, StringComparison.OrdinalIgnoreCase))
                return I18n.T("操作员", "Operator");
            return I18n.T("普通账号", "User");
        }

        /// <summary>选中行 → 把账号名填进输入框（方便重置密码时少打一遍）。</summary>
        private void OnGridSelectionChanged()
        {
            if (_grid.SelectedRows.Count == 0) return;
            string user = (_grid.SelectedRows[0].Tag as string ?? "").Trim();
            if (user.Length == 0) return;
            _txtUser.Text = user;
        }

        /// <summary>取当前选中的账号名（没有选中回空串）。</summary>
        private string SelectedAccount()
        {
            if (_grid.SelectedRows.Count == 0) return "";
            return (_grid.SelectedRows[0].Tag as string ?? "").Trim();
        }

        /// <summary>新增账号：账号名合法 + 不重名 + 两次密码一致且达标 → 追加普通账号。</summary>
        private void OnAddUser()
        {
            string user = _txtUser.Text.Trim();
            if (!LoginStore.IsValidAccountName(user))
            {
                MessageBox.Show(I18n.T(
                    "账号名不合法：1~32 位，只能包含字母、数字、下划线、减号和点。",
                    "Invalid account name: 1-32 characters, letters, digits, underscore, hyphen and dot only."),
                    I18n.T("新增账号", "Add account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtUser.Focus();
                return;
            }
            if (UserStore.Exists(user))
            {
                MessageBox.Show(I18n.T(
                    "账号已存在，请换一个账号名，或选中该账号用【重置密码】。",
                    "The account already exists. Use another name, or select it and use Reset password."),
                    I18n.T("新增账号", "Add account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtUser.Focus();
                _txtUser.SelectAll();
                return;
            }
            string pwd;
            if (!ValidateNewPassword(out pwd)) return;

            if (!UserStore.AddUser(user, pwd))
            {
                MessageBox.Show(I18n.T(
                    "新增失败（账号表 Config\\Users.ini 无法写入），请检查文件是否被占用或目录权限。",
                    "Failed to add the account (Config\\Users.ini is not writable). Check whether the file is locked or the folder is read-only."),
                    I18n.T("新增账号", "Add account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            LogHelper.Info("新增账号：" + user + "（角色=user）");
            LoadAccounts();
            ClearPasswordBoxes();
            MessageBox.Show(I18n.T("账号已新增：" + user, "Account added: " + user),
                I18n.T("新增账号", "Add account"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>重置密码：选中账号 + 新密码两次一致且达标 → 写回该账号的哈希。</summary>
        private void OnResetPassword()
        {
            string target = SelectedAccount();
            if (target.Length == 0)
            {
                MessageBox.Show(I18n.T("请先在表格里选中一个账号。", "Select an account in the table first."),
                    I18n.T("重置密码", "Reset password"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string pwd;
            if (!ValidateNewPassword(out pwd)) return;

            if (!UserStore.SetPassword(target, pwd))
            {
                MessageBox.Show(I18n.T(
                    "重置失败（账号不存在，或账号表 Config\\Users.ini 无法写入）。",
                    "Reset failed (the account does not exist, or Config\\Users.ini is not writable)."),
                    I18n.T("重置密码", "Reset password"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            LogHelper.Info("重置账号密码：" + target);
            ClearPasswordBoxes();
            MessageBox.Show(I18n.T(
                "账号 " + target + " 的密码已重置。\n若该账号在本机勾过\"记住密码\"，旧密码已失效，请重新登录。",
                "Password reset for " + target + ".\nIf this account had \"remember password\" enabled on this PC, sign in again with the new password."),
                I18n.T("重置密码", "Reset password"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// 删除账号：内置账号与"当前登录账号"拒删，其余二次确认后删除
        /// （同时清掉该账号的记住密码与登录历史，见 UserStore.DeleteUser）。
        /// </summary>
        private void OnDeleteUser()
        {
            string target = SelectedAccount();
            if (target.Length == 0)
            {
                MessageBox.Show(I18n.T("请先在表格里选中一个账号。", "Select an account in the table first."),
                    I18n.T("删除账号", "Delete account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (UserStore.IsBuiltInUser(target))
            {
                MessageBox.Show(I18n.T(
                    "内置账号（admin / dev / Operator）不可删除——它们是配置入口与用户管理的保底账号。",
                    "Built-in accounts (admin / dev / Operator) cannot be deleted."),
                    I18n.T("删除账号", "Delete account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (string.Equals(target, _currentUser, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(I18n.T(
                    "不能删除当前登录的账号（会把自己当场锁在外面）。请先退出登录或换一个账号操作。",
                    "You cannot delete the account you are signed in with."),
                    I18n.T("删除账号", "Delete account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (MessageBox.Show(I18n.T(
                    "确定删除账号 \"" + target + "\" 吗？\n删除后该账号无法登录，记住的密码与登录历史一并清除。",
                    "Delete account \"" + target + "\"?\nIt will no longer be able to sign in; its saved password and login history are removed."),
                    I18n.T("删除账号", "Delete account"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;

            if (!UserStore.DeleteUser(target))
            {
                MessageBox.Show(I18n.T(
                    "删除失败（账号不存在，或账号表 Config\\Users.ini 无法写入）。",
                    "Delete failed (the account does not exist, or Config\\Users.ini is not writable)."),
                    I18n.T("删除账号", "Delete account"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            LogHelper.Info("删除账号：" + target);
            LoadAccounts();
            ClearPasswordBoxes();
        }

        /// <summary>
        /// 校验界面上的新密码：两次一致且 ≥ MinPasswordLength，通过则回传明文给调用方去哈希。
        /// <para>明文只在内存里停留这一瞬间；UserStore.SetPassword/AddUser 内部做 SHA-256，
        /// 本窗体不保存、不日志、不落盘。</para>
        /// </summary>
        private bool ValidateNewPassword(out string password)
        {
            password = _txtPwd.Text ?? "";
            if (password.Length < UserStore.MinPasswordLength)
            {
                MessageBox.Show(I18n.T(
                    "新密码至少 " + UserStore.MinPasswordLength + " 位，请重新输入。",
                    "The new password must be at least " + UserStore.MinPasswordLength + " characters."),
                    I18n.T("密码校验", "Password check"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtPwd.Clear();
                _txtPwd.Focus();
                return false;
            }
            if (password != (_txtPwd2.Text ?? ""))
            {
                MessageBox.Show(I18n.T("两次输入的密码不一致，请重新输入。", "The two passwords do not match."),
                    I18n.T("密码校验", "Password check"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtPwd2.Clear();
                _txtPwd2.Focus();
                return false;
            }
            return true;
        }

        /// <summary>清空密码输入框（操作成功后调，避免明文留在界面上）。</summary>
        private void ClearPasswordBoxes()
        {
            _txtPwd.Clear();
            _txtPwd2.Clear();
        }

        // ==================================================================
        // 语言 / 主题
        // ==================================================================

        /// <summary>
        /// V2.15.0 国际化：按当前语言刷新本窗体全部界面文字。
        /// 在构造函数末尾调用（模态刷新时语言不会变化）。
        /// </summary>
        private void ApplyLanguage()
        {
            Text = I18n.T("用户管理", "User Management");
            _lblBanner.Text = Text;
            _lblUser.Text = I18n.T("账号:", "User:");
            _lblPwd.Text = I18n.T("密码:", "Password:");
            _lblPwd2.Text = I18n.T("确认:", "Confirm:");
            _btnAdd.Text = I18n.T("新增账号", "Add");
            _btnReset.Text = I18n.T("重置密码", "Reset");
            _btnDelete.Text = I18n.T("删除账号", "Delete");
            _btnClose.Text = I18n.T("关 闭", "Close");
            _lblTip.Text = I18n.T(
                "密码只存 SHA-256 哈希，无法查看；忘记密码请用【重置密码】。新密码至少 6 位。",
                "Passwords are stored as SHA-256 hashes and cannot be viewed. Use Reset if forgotten. Minimum 6 characters.");
            if (_grid.Columns[ColUser] != null) _grid.Columns[ColUser].HeaderText = I18n.T("账号", "Account");
            if (_grid.Columns[ColRole] != null) _grid.Columns[ColRole].HeaderText = I18n.T("角色", "Role");
            if (_grid.Columns[ColKind] != null) _grid.Columns[ColKind].HeaderText = I18n.T("类型", "Type");
            // 角色/类型列是填表时本地化好的中文，切语言后要重新填一遍（数据源是账号表，代价极小）
            LoadAccounts();
        }

        /// <summary>主题上色（V2.16.2）：打开瞬间按当前主题全量上色；模态期间主题不变。</summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);
        }
    }
}
