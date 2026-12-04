// =========================================================================
// UserStore / LoginStore：正式用户系统（V2.18.16 新增，参考 HJVision 账号体系）
//
// 【干什么】
//   ① UserStore —— 统一账号表（账号名 + SHA-256 密码哈希 + 角色），负责播种、
//      校验、增删账号、改密码。账号表落盘在 Config/Users.ini（运行时生成，gitignore）。
//   ② LoginStore —— 登录辅助状态：按账号分文件的“记住密码”（DPAPI 加密）、
//      上次登录账号、账号历史、上次登录时间。落盘在 %LOCALAPPDATA%\IrisVision\。
//
// 【为什么从“配置里两个固定账号”换成统一账号表】
//   旧版（V1.9.0/V1.12.0）只有 admin / dev 两个账号，哈希直接写在 appconfig.json 的
//   SecurityConfig 里，既不能加账号，也不能删账号，现场多人轮班只能共用一个账号，
//   出了误操作无法追溯是谁。参考 HJVision 的做法改成“一张账号表 + 三种角色”：
//     · dev      —— 开发者（最高权限：系统配置 + 软件调试（开发者模式）+ 用户管理）；
//     · user     —— 普通账号（管理员/自定义账号，可进系统配置，不能进用户管理）；
//     · operator —— 操作员（保留角色，只能登录标识身份，不能改配置）。
//   账号表是**独立文件**：改密码/加账号不用碰 appconfig.json，也不会被“恢复默认配置”冲掉。
//
// 【为什么不把密码明文/可逆存】
//   与旧版同一结论：本地单机上位机的风险面是“配置文件被人打开看一眼”，SHA-256 足够；
//   需要“记住密码”自动回填的地方必须可逆，所以只有这条支路用 Windows DPAPI
//   （当前 Windows 用户凭据加密，拷走到别的机器/用户解不开），且按账号分文件。
//
// 【兼容现场旧密码（重要）】
//   第一次创建 Users.ini 时，用 appconfig.json 里现有的 AdminUser/AdminPasswordHash、
//   DevUser/DevPasswordHash 作为种子——现场改过的密码不会因为升级而失效。
//   之后账号表就是唯一事实来源，appconfig.json 里的旧字段只保留给旧配置读取（不再参与登录）。
//
// 【怎么改】
//   · 新增/删除/改密 → UserManagerForm（【设置】→【软件调试】→ 用户管理，或【登录】菜单）；
//   · 登录校验 → LoginForm 调 UserStore.Verify（不要各处自己比哈希）；
//   · 角色判断 → 统一走 UserRoles 常量 + UserAccount.IsDev/IsOperator，禁止散落字符串比较。
//
// 【线程】纯文件/内存操作，UI 线程可调用（文件很小、无网络）；所有公开方法内部吞异常，
//        失败只返回 false/空集合，绝不因为账号系统故障把主流程拖崩。
// =========================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace IrisVision.Utils
{
    /// <summary>
    /// 账号角色常量（V2.18.16）。落盘字符串固定小写，读取时忽略大小写。
    /// <para>为什么收敛成常量：登录窗体、用户管理窗体、主界面权限判断三处都要用，
    /// 各处手写 "dev"/"operator" 字符串早晚拼错（少个字母就变成普通用户）。</para>
    /// </summary>
    public static class UserRoles
    {
        /// <summary>开发者：最高权限（系统配置 + 软件调试（开发者模式）+ 用户管理）。</summary>
        public const string Dev = "dev";

        /// <summary>操作员：保留角色，仅用于登录标识身份（本工程暂不放配置写权限）。</summary>
        public const string Operator = "operator";

        /// <summary>普通账号（管理员/自定义账号）：可进系统配置。</summary>
        public const string User = "user";

        /// <summary>把任意输入归一成合法角色名（空/非法值 → user）。</summary>
        public static string Normalize(string role)
        {
            string r = (role ?? "").Trim();
            if (string.Equals(r, Dev, StringComparison.OrdinalIgnoreCase)) return Dev;
            if (string.Equals(r, Operator, StringComparison.OrdinalIgnoreCase)) return Operator;
            return User;
        }
    }

    /// <summary>
    /// 一行账号（统一账号表的数据行）。
    /// <para>Name=账号名（1~32 位字母/数字/_-.）；Hash=密码 SHA-256；Role 见 <see cref="UserRoles"/>。</para>
    /// </summary>
    public class UserAccount
    {
        /// <summary>账号名（登录时忽略大小写比对）。</summary>
        public string Name = "";

        /// <summary>密码 SHA-256 哈希（64 位 hex 小写；绝不放明文）。</summary>
        public string Hash = "";

        /// <summary>角色（dev / operator / user）。</summary>
        public string Role = UserRoles.User;

        /// <summary>是否开发者角色（最高权限）。</summary>
        public bool IsDev
        {
            get { return string.Equals(UserRoles.Normalize(Role), UserRoles.Dev, StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>是否操作员角色。</summary>
        public bool IsOperator
        {
            get { return string.Equals(UserRoles.Normalize(Role), UserRoles.Operator, StringComparison.OrdinalIgnoreCase); }
        }
    }

    /// <summary>
    /// 统一账号表（V2.18.16）：Config/Users.ini 的读写 + 校验 + 增删改。
    /// <para>文件格式（便于现场用记事本查看，不含任何明文密码）：</para>
    /// <code>
    /// [Accounts]
    /// Count=3
    /// [Account1]
    /// Name=admin
    /// Hash=240be...
    /// Role=user
    /// ...
    /// </code>
    /// <para>所有方法内部吞异常：账号系统故障只让“登录失败”，绝不让主程序崩溃。</para>
    /// </summary>
    public static class UserStore
    {
        /// <summary>内置管理员账号名（首次播种；不可删除，防止现场把配置入口锁死）。</summary>
        public const string AdminUser = "admin";

        /// <summary>内置开发者账号名（首次播种；不可删除——它是用户管理的唯一操作者）。</summary>
        public const string DevUser = "dev";

        /// <summary>内置操作员账号名（首次播种；不可删除——保留角色底座）。</summary>
        public const string OperatorUser = "Operator";

        /// <summary>密码最小长度（改密/加账号统一门槛，登录窗体与用户管理窗体共用）。</summary>
        public const int MinPasswordLength = 6;

        /// <summary>出厂 admin 密码（admin123）的哈希字面量；源码无明文，播种与探针共用。</summary>
        public const string AdminHash0 = "240be518fabd2724ddb6f04eeb1da5967448d7e831c08c8fa822809f74c720a9";

        /// <summary>出厂 dev 密码（dev123）的哈希字面量。</summary>
        public const string DevHash0 = "87274af01876341455b32d805946f272871bb42effa6604dccf28bb027afa82b";

        /// <summary>出厂 Operator 密码（123456，复用 admin 出厂哈希）。</summary>
        public const string OperatorHash0 = "8d969eef6ecad3c29a3a629280e686cf0c3f5d5a86aff3ca12020c923adc6c92";

        /// <summary>账号数上限（手改 ini 写个巨大数不至于卡死）。</summary>
        private const int MaxAccounts = 200;

        private const string SecAccounts = "Accounts";
        private const string KeyCount = "Count";

        /// <summary>
        /// Users.ini 的生产路径：Config/Users.ini（与 appconfig.json 同目录）。
        /// <para>为什么不放程序根目录：Config 目录是现场约定的“可写配置区”，
        /// 且已被 .gitignore 排除，升级覆盖程序文件时不会把账号表冲掉。</para>
        /// </summary>
        public static string UsersIniPath
        {
            get { return Path.Combine(ConfigStore.ConfigDir, "Users.ini"); }
        }

        // ────────────── 读 ──────────────

        /// <summary>读账号表（生产路径）。</summary>
        public static List<UserAccount> LoadAccounts()
        {
            return LoadAccountsFrom(UsersIniPath);
        }

        /// <summary>
        /// 读账号表（路径版，回归探针传临时文件隔离直测）。
        /// <para>坏行（名字非法/空哈希/重名）直接丢弃：宁可少一个账号，也不能让
        /// 手改坏的 ini 把整个登录系统带崩。</para>
        /// </summary>
        public static List<UserAccount> LoadAccountsFrom(string path)
        {
            var list = new List<UserAccount>();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return list;
                var ini = IniLite.Load(path);
                int count = 0;
                try { count = Convert.ToInt32(ini.Get(SecAccounts, KeyCount, "0")); }
                catch { count = 0; }
                if (count < 0) count = 0;
                if (count > MaxAccounts) count = MaxAccounts;

                for (int i = 1; i <= count; i++)
                {
                    string sec = "Account" + i;
                    string name = (ini.Get(sec, "Name", "") ?? "").Trim();
                    string hash = (ini.Get(sec, "Hash", "") ?? "").Trim();
                    string role = (ini.Get(sec, "Role", UserRoles.User) ?? "").Trim();
                    if (name.Length == 0 || !LoginStore.IsValidAccountName(name)) continue;
                    if (hash.Length == 0) continue;   // 没哈希的行登录必败，当坏行丢弃
                    bool dup = false;
                    foreach (var a in list)
                    {
                        if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    }
                    if (dup) continue;
                    list.Add(new UserAccount
                    {
                        Name = name,
                        Hash = hash,
                        Role = UserRoles.Normalize(role),
                    });
                }
            }
            catch { }
            return list;
        }

        /// <summary>整表落盘（内部方法；调用方保证名单已去重、行数不超上限）。</summary>
        private static bool SaveAccounts(string path, List<UserAccount> accounts)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || accounts == null) return false;
                if (accounts.Count > MaxAccounts) accounts = accounts.GetRange(0, MaxAccounts);

                var ini = new IniLite();
                ini.Set(SecAccounts, KeyCount, accounts.Count.ToString());
                for (int i = 0; i < accounts.Count; i++)
                {
                    string sec = "Account" + (i + 1);
                    ini.Set(sec, "Name", accounts[i].Name ?? "");
                    ini.Set(sec, "Hash", accounts[i].Hash ?? "");
                    ini.Set(sec, "Role", UserRoles.Normalize(accounts[i].Role));
                }

                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                ini.Save(path);
                return true;
            }
            catch { return false; }
        }

        // ────────────── 播种 / 迁移 ──────────────

        /// <summary>
        /// 播种账号表（幂等，登录窗体打开时调用）。
        /// <para><b>表为空</b>：写出厂三行（admin/admin123、dev/dev123、Operator/123456）。</para>
        /// <para><b>表非空</b>：只补缺失的内置 dev/Operator 行（老表升级），
        /// admin 删了不复活（与 HJVision 同口径；本项目 admin 属内置不可删，实际不会缺）。</para>
        /// </summary>
        public static void EnsureSeeded()
        {
            try { EnsureSeededIn(UsersIniPath, null); }
            catch { }
        }

        /// <summary>
        /// 播种（带旧配置种子版）：首次创建账号表时，优先沿用 appconfig.json 里
        /// 现场已经改过的 admin/dev 密码哈希——升级不会让现场密码失效。
        /// </summary>
        /// <param name="seed">旧配置（可为 null，null 时用出厂字面量）。</param>
        public static void EnsureSeeded(Models.AppConfig seed)
        {
            try { EnsureSeededIn(UsersIniPath, seed); }
            catch { }
        }

        /// <summary>播种（路径版，回归探针传临时文件隔离直测；语义见 <see cref="EnsureSeeded()"/>）。</summary>
        public static void EnsureSeededIn(string path, Models.AppConfig seed)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                List<UserAccount> cur = LoadAccountsFrom(path);

                string adminName = AdminUser;
                string adminHash = AdminHash0;
                string devName = DevUser;
                string devHash = DevHash0;
                if (seed != null && seed.Security != null)
                {
                    string n = (seed.Security.AdminUser ?? "").Trim();
                    string h = (seed.Security.AdminPasswordHash ?? "").Trim();
                    if (n.Length > 0) adminName = n;
                    if (h.Length > 0) adminHash = h;
                    n = (seed.Security.DevUser ?? "").Trim();
                    h = (seed.Security.DevPasswordHash ?? "").Trim();
                    if (n.Length > 0) devName = n;
                    if (h.Length > 0) devHash = h;
                }

                if (cur.Count == 0)
                {
                    var list = new List<UserAccount>
                    {
                        new UserAccount { Name = adminName, Hash = adminHash, Role = UserRoles.User },
                        new UserAccount { Name = devName, Hash = devHash, Role = UserRoles.Dev },
                        new UserAccount { Name = OperatorUser, Hash = OperatorHash0, Role = UserRoles.Operator },
                    };
                    SaveAccounts(path, list);
                    return;
                }

                // 老表升级：只补缺失的内置 dev / Operator（admin 缺失不补，保持“删了不复活”语义）。
                bool hasDev = false, hasOp = false;
                foreach (var a in cur)
                {
                    if (string.Equals(a.Name, devName, StringComparison.OrdinalIgnoreCase)) hasDev = true;
                    if (string.Equals(a.Name, OperatorUser, StringComparison.OrdinalIgnoreCase)) hasOp = true;
                }
                bool changed = false;
                if (!hasDev) { cur.Add(new UserAccount { Name = devName, Hash = devHash, Role = UserRoles.Dev }); changed = true; }
                if (!hasOp) { cur.Add(new UserAccount { Name = OperatorUser, Hash = OperatorHash0, Role = UserRoles.Operator }); changed = true; }
                if (changed) SaveAccounts(path, cur);
            }
            catch { }
        }

        // ────────────── 查询 / 校验 ──────────────

        /// <summary>全量账号名（用户管理下拉/表格数据源，保持文件顺序）。</summary>
        public static List<string> GetAllAccounts()
        {
            var names = new List<string>();
            try
            {
                foreach (var a in LoadAccounts()) names.Add(a.Name);
            }
            catch { }
            return names;
        }

        /// <summary>账号是否存在（生产路径，忽略大小写）。</summary>
        public static bool Exists(string user)
        {
            return ExistsIn(UsersIniPath, user);
        }

        /// <summary>账号是否存在（路径版）。</summary>
        public static bool ExistsIn(string path, string user)
        {
            try
            {
                string u = (user ?? "").Trim();
                if (u.Length == 0) return false;
                foreach (var a in LoadAccountsFrom(path))
                {
                    if (string.Equals(a.Name, u, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
            catch { return false; }
        }

        /// <summary>查某账号的角色（找不到回空串）。</summary>
        public static string GetRole(string user)
        {
            try
            {
                string u = (user ?? "").Trim();
                foreach (var a in LoadAccounts())
                {
                    if (string.Equals(a.Name, u, StringComparison.OrdinalIgnoreCase)) return a.Role;
                }
            }
            catch { }
            return "";
        }

        /// <summary>内置账号判定（admin/dev/Operator 三个出厂行，任何入口不许删）。</summary>
        public static bool IsBuiltInUser(string user)
        {
            string u = (user ?? "").Trim();
            return string.Equals(u, AdminUser, StringComparison.OrdinalIgnoreCase)
                || string.Equals(u, DevUser, StringComparison.OrdinalIgnoreCase)
                || string.Equals(u, OperatorUser, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 登录校验（登录窗体唯一入口）。
        /// <para>用户名忽略大小写，密码做 SHA-256 后精确比对；空密码永不通过。</para>
        /// </summary>
        /// <returns>
        /// 0=失败；1=普通账号（可进系统配置）；2=开发者（最高权限）；
        /// 3=操作员（只登录标识身份）。
        /// </returns>
        public static int Verify(string user, string password)
        {
            return VerifyIn(UsersIniPath, user, password);
        }

        /// <summary>登录校验（路径版，回归探针隔离直测；语义见 <see cref="Verify"/>）。</summary>
        public static int VerifyIn(string path, string user, string password)
        {
            try
            {
                string u = (user ?? "").Trim();
                string h = SecurityUtil.HashPassword(password ?? "");
                if (u.Length == 0 || h.Length == 0) return 0;
                foreach (var a in LoadAccountsFrom(path))
                {
                    if (!string.Equals(a.Name, u, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(h, a.Hash, StringComparison.OrdinalIgnoreCase)) return 0;
                    if (a.IsDev) return 2;
                    if (a.IsOperator) return 3;
                    return 1;
                }
                return 0;
            }
            catch { return 0; }
        }

        // ────────────── 增删改 ──────────────

        /// <summary>
        /// 改密码（生产路径）：账号必须存在、新密码达 <see cref="MinPasswordLength"/>，通过即落盘生效。
        /// <para>登录窗体的“修改密码”与用户管理的“重置密码”共用这一条路，谁也不许绕过长度校验。</para>
        /// </summary>
        public static bool SetPassword(string user, string newPassword)
        {
            return SetPasswordIn(UsersIniPath, user, newPassword);
        }

        /// <summary>改密码（路径版）。</summary>
        public static bool SetPasswordIn(string path, string user, string newPassword)
        {
            try
            {
                string u = (user ?? "").Trim();
                if (u.Length == 0) return false;
                if (newPassword == null || newPassword.Length < MinPasswordLength) return false;
                var accounts = LoadAccountsFrom(path);
                foreach (var a in accounts)
                {
                    if (!string.Equals(a.Name, u, StringComparison.OrdinalIgnoreCase)) continue;
                    a.Hash = SecurityUtil.HashPassword(newPassword);
                    SaveAccounts(path, accounts);
                    return true;
                }
                return false;
            }
            catch { return false; }
        }

        /// <summary>
        /// 加账号（用户管理）：名字合法 + 不重名 + 密码达最小长度，通过即追加一行普通角色。
        /// <para>自定义账号一律 user 角色；dev/operator 只由出厂播种产生（不开放创建）。</para>
        /// </summary>
        public static bool AddUser(string name, string password)
        {
            return AddUserIn(UsersIniPath, name, password);
        }

        /// <summary>加账号（路径版）。</summary>
        public static bool AddUserIn(string path, string name, string password)
        {
            try
            {
                string n = (name ?? "").Trim();
                if (!LoginStore.IsValidAccountName(n)) return false;
                if (password == null || password.Length < MinPasswordLength) return false;
                var accounts = LoadAccountsFrom(path);
                foreach (var a in accounts)
                {
                    if (string.Equals(a.Name, n, StringComparison.OrdinalIgnoreCase)) return false;
                }
                if (accounts.Count >= MaxAccounts) return false;
                accounts.Add(new UserAccount
                {
                    Name = n,
                    Hash = SecurityUtil.HashPassword(password),
                    Role = UserRoles.User,
                });
                return SaveAccounts(path, accounts);
            }
            catch { return false; }
        }

        /// <summary>
        /// 删账号（用户管理）：内置三账号（admin/dev/Operator）拒删（防把配置入口/用户管理
        /// 唯一操作者删掉，现场就再也进不去了）；其余删除后顺手清该账号的记住密码与登录历史。
        /// </summary>
        public static bool DeleteUser(string user)
        {
            return DeleteUserIn(UsersIniPath, user);
        }

        /// <summary>删账号（路径版，回归探针传临时文件隔离直测；语义见 <see cref="DeleteUser"/>）。</summary>
        public static bool DeleteUserIn(string path, string user)
        {
            try
            {
                string u = (user ?? "").Trim();
                if (string.IsNullOrEmpty(u) || IsBuiltInUser(u)) return false;

                var accounts = LoadAccountsFrom(path);
                int before = accounts.Count;
                accounts.RemoveAll(a => string.Equals(a.Name, u, StringComparison.OrdinalIgnoreCase));
                if (accounts.Count == before) return false;
                if (!SaveAccounts(path, accounts)) return false;

                // 顺手清该账号的记住密码与登录历史（探针用临时账号名时两者都不存在，属无害空操作）。
                try { LoginStore.ClearPassword(u); } catch { }
                try { LoginStore.RemoveFromHistory(u); } catch { }
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 登录辅助状态（V2.18.16）：记住密码 / 上次登录账号 / 账号历史 / 上次登录时间。
    /// <para><b>密码</b>：DPAPI（当前 Windows 用户）加密，按账号每户一文件
    /// （remembered_{账号}.dat）——一个账号记住不会影响另一个账号。</para>
    /// <para><b>元数据</b>：login.json 存 LastUser / History / LastLoginTime，
    /// 放 %LOCALAPPDATA%\IrisVision\，不写程序目录、不进 git。</para>
    /// <para>所有方法吞异常：记住密码是锦上添花，失败不挡登录。</para>
    /// </summary>
    public static class LoginStore
    {
        /// <summary>账号历史最多记几个（下拉太长没法看，超了截尾）。</summary>
        public const int MaxHistory = 10;

        /// <summary>
        /// 账号名合法性：1~32 位，只收字母数字和 _-.，
        /// 分号/空格/路径符一律拒（路径符防文件名穿越）。
        /// </summary>
        public static bool IsValidAccountName(string user)
        {
            try
            {
                string u = (user ?? "").Trim();
                if (u.Length < 1 || u.Length > 32) return false;
                foreach (char c in u)
                {
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                        || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.';
                    if (!ok) return false;
                }
                return true;
            }
            catch { return false; }
        }

        private static string StoreDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "IrisVision");
            }
        }

        private static string MetaFile
        {
            get { return Path.Combine(StoreDir, "login.json"); }
        }

        private static string PasswordFilePath(string user)
        {
            // 调用方已用 IsValidAccountName 把关：只剩字母数字_-.，文件名安全，直接小写拼接。
            return Path.Combine(StoreDir, "remembered_" + (user ?? "").Trim().ToLowerInvariant() + ".dat");
        }

        // ────────────── 记住密码（DPAPI）──────────────

        /// <summary>保存某账号的密码（DPAPI 当前用户加密；写失败静默，不挡登录）。</summary>
        public static void SavePassword(string user, string password)
        {
            try
            {
                string u = (user ?? "").Trim();
                if (!IsValidAccountName(u)) return;
                string plain = u + "\n" + (password ?? "");
                byte[] encrypted = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
                string path = PasswordFilePath(u);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, encrypted);
            }
            catch { /* 记住是锦上添花，失败不挡登录 */ }
        }

        /// <summary>读某账号记住的密码（无文件/解密失败/户名对不上回 false，当没记住处理）。</summary>
        public static bool TryLoadPassword(string user, out string password)
        {
            password = null;
            try
            {
                string u = (user ?? "").Trim();
                if (!IsValidAccountName(u)) return false;
                string path = PasswordFilePath(u);
                if (!File.Exists(path)) return false;
                byte[] plainBytes = ProtectedData.Unprotect(
                    File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                string plain = Encoding.UTF8.GetString(plainBytes);
                int sep = plain.IndexOf('\n');
                if (sep < 0) return false;
                string savedUser = plain.Substring(0, sep);
                if (!string.Equals(savedUser, u, StringComparison.OrdinalIgnoreCase)) return false;
                password = plain.Substring(sep + 1);
                return true;
            }
            catch { return false; }
        }

        /// <summary>删某账号记住的密码（取消勾选/删除账号时调）。</summary>
        public static void ClearPassword(string user)
        {
            try
            {
                string u = (user ?? "").Trim();
                if (!IsValidAccountName(u)) return;
                string path = PasswordFilePath(u);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        // ────────────── 登录元数据（login.json）──────────────

        /// <summary>登录元数据载体（JSON 序列化用；字段用属性以兼容 Newtonsoft）。</summary>
        private class LoginMeta
        {
            public string LastUser { get; set; }
            public List<string> History { get; set; }
            public string LastLoginTime { get; set; }
        }

        private static LoginMeta LoadMeta()
        {
            try
            {
                string path = MetaFile;
                if (!File.Exists(path)) return new LoginMeta { History = new List<string>() };
                string json = File.ReadAllText(path, Encoding.UTF8);
                var meta = JsonConvert.DeserializeObject<LoginMeta>(json);
                if (meta == null) meta = new LoginMeta();
                if (meta.History == null) meta.History = new List<string>();
                return meta;
            }
            catch { return new LoginMeta { History = new List<string>() }; }
        }

        private static void SaveMeta(LoginMeta meta)
        {
            try
            {
                if (meta == null) return;
                Directory.CreateDirectory(StoreDir);
                string json = JsonConvert.SerializeObject(meta, Formatting.Indented);
                File.WriteAllText(MetaFile, json, new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>读最后一次登录账号（读不到回空串）。</summary>
        public static string ReadLastUser()
        {
            return (LoadMeta().LastUser ?? "").Trim();
        }

        /// <summary>写最后一次登录账号（登录成功才调）。</summary>
        public static void WriteLastUser(string user)
        {
            var meta = LoadMeta();
            meta.LastUser = (user ?? "").Trim();
            SaveMeta(meta);
        }

        /// <summary>读账号历史（读不到回空表）。</summary>
        public static List<string> ReadHistory()
        {
            return HistoryFromList(LoadMeta().History);
        }

        /// <summary>
        /// 登录成功后的统一记账：写上次账号 + 历史加一（去重、最多 10 条）+ 上次登录时间。
        /// <para>调用点只此一处（LoginForm 登录成功分支），避免三处各写一遍漏掉某个字段。</para>
        /// </summary>
        public static void RecordLoginSuccess(string user)
        {
            var meta = LoadMeta();
            string u = (user ?? "").Trim();
            meta.LastUser = u;
            meta.History = AddToHistory(meta.History, u);
            meta.LastLoginTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            SaveMeta(meta);
        }

        /// <summary>从历史中移除某账号（删除账号时调，登录下拉不留死账号）。</summary>
        public static void RemoveFromHistory(string user)
        {
            try
            {
                string u = (user ?? "").Trim();
                var meta = LoadMeta();
                int before = meta.History.Count;
                meta.History.RemoveAll(s => string.Equals((s ?? "").Trim(), u, StringComparison.OrdinalIgnoreCase));
                if (meta.History.Count != before) SaveMeta(meta);
            }
            catch { }
        }

        /// <summary>
        /// 历史加一（纯函数，不碰文件，探针直测）：移到队首并去重（忽略大小写），
        /// 超过 <see cref="MaxHistory"/> 截尾；非法账号名丢弃。
        /// </summary>
        public static List<string> AddToHistory(List<string> cur, string user)
        {
            var ret = new List<string>();
            try
            {
                if (cur != null)
                {
                    foreach (string s in cur)
                    {
                        string t = (s ?? "").Trim();
                        if (IsValidAccountName(t) && !ContainsAccount(ret, t)) ret.Add(t);
                    }
                }
                string u = (user ?? "").Trim();
                if (!IsValidAccountName(u)) return ret;
                ret.RemoveAll(s => string.Equals(s, u, StringComparison.OrdinalIgnoreCase));
                ret.Insert(0, u);
                while (ret.Count > MaxHistory) ret.RemoveAt(ret.Count - 1);
                return ret;
            }
            catch { return ret; }
        }

        private static List<string> HistoryFromList(List<string> cur)
        {
            var ret = new List<string>();
            try
            {
                if (cur == null) return ret;
                foreach (string s in cur)
                {
                    string t = (s ?? "").Trim();
                    if (IsValidAccountName(t) && !ContainsAccount(ret, t)) ret.Add(t);
                }
            }
            catch { }
            return ret;
        }

        private static bool ContainsAccount(List<string> list, string user)
        {
            foreach (string s in list)
            {
                if (string.Equals(s, user, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 读上次登录时间徽章文本（登录窗/标题栏提示用）：
        /// 无记录/解析失败回 null；今天="HH:mm"、昨天="昨天 HH:mm"、更早="M-d HH:mm"。
        /// </summary>
        public static string ReadLastLoginBadge()
        {
            try
            {
                string raw = LoadMeta().LastLoginTime;
                if (string.IsNullOrWhiteSpace(raw)) return null;
                DateTime t;
                if (!DateTime.TryParse(raw, out t)) return null;
                if (t.Date == DateTime.Today) return t.ToString("HH:mm");
                if (t.Date == DateTime.Today.AddDays(-1)) return "昨天 " + t.ToString("HH:mm");
                return t.ToString("M-d HH:mm");
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// 登录会话时效纯函数（V2.18.16）。
    /// <para>【为什么单独抽出来】主窗体的"已登录 + 未超时"判定散落在 OpenSettings 与标题栏刷新里，
    /// 时间比较一旦写歪（把 UTC/本地时间混用、把 "0=不过期" 当成立即过期）就会表现成
    /// "刚登录就要求重新登录"或"永远不用再登录"，现场很难复现。抽成纯函数后回归用例可直测边界，
    /// 主窗体只负责传字段、不再自己算时间。</para>
    /// </summary>
    public static class SessionPolicy
    {
        /// <summary>会话默认超时分钟数（配置缺失/非法时的兜底，与 SecurityConfig 默认值一致）。</summary>
        public const int DefaultTimeoutMinutes = 30;

        /// <summary>
        /// 判断会话是否已过期（纯函数，不读配置/不碰文件）。
        /// <para><paramref name="timeoutMinutes"/> ≤ 0 表示"本次运行内不过期"（现场常配 0 免打扰）。</para>
        /// <para>时钟回拨（<paramref name="nowUtc"/> 早于 <paramref name="lastAuthUtc"/>）按"未过期"处理，
        /// 不因系统时间调整把正在配置的人踢出去；真正的重新登录仍可点【退出登录】。</para>
        /// </summary>
        public static bool IsExpired(DateTime lastAuthUtc, int timeoutMinutes, DateTime nowUtc)
        {
            if (timeoutMinutes <= 0) return false;
            if (lastAuthUtc == DateTime.MinValue) return true; // 从未登录
            if (nowUtc < lastAuthUtc) return false;            // 时钟回拨：不主动踢人
            return (nowUtc - lastAuthUtc) > TimeSpan.FromMinutes(timeoutMinutes);
        }
    }

    /// <summary>
    /// 极简 INI 读写（V2.18.16，仅本文件内部使用）。
    /// <para>为什么不用第三方 INI 库：只需“段/键/值 + 整表重写”，40 行足够，
    /// 且项目依赖策略是离线 libs，不为账号表再引入一个 dll。</para>
    /// <para>写盘保留原有段的顺序、UTF-8 无 BOM；读：段名/键名忽略大小写与首尾空白。</para>
    /// </summary>
    internal sealed class IniLite
    {
        private readonly List<string> _sections = new List<string>();
        private readonly Dictionary<string, Dictionary<string, string>> _data =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>读文件（不存在回空表）。</summary>
        public static IniLite Load(string path)
        {
            var ini = new IniLite();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return ini;
                string cur = "";
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = (raw ?? "").Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith(";") || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        cur = line.Substring(1, line.Length - 2).Trim();
                        ini.EnsureSection(cur);
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (key.Length == 0) continue;
                    ini.Set(cur.Length == 0 ? "General" : cur, key, val);
                }
            }
            catch { }
            return ini;
        }

        private Dictionary<string, string> EnsureSection(string section)
        {
            string s = (section ?? "").Trim();
            if (s.Length == 0) s = "General";
            Dictionary<string, string> dict;
            if (!_data.TryGetValue(s, out dict))
            {
                dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _data[s] = dict;
                _sections.Add(s);
            }
            return dict;
        }

        /// <summary>读值（段/键不存在回 defaultValue）。</summary>
        public string Get(string section, string key, string defaultValue)
        {
            try
            {
                Dictionary<string, string> dict;
                if (_data.TryGetValue((section ?? "").Trim(), out dict))
                {
                    string v;
                    if (dict.TryGetValue((key ?? "").Trim(), out v)) return v;
                }
            }
            catch { }
            return defaultValue;
        }

        /// <summary>写值（段不存在自动创建；键已存在则覆盖）。</summary>
        public void Set(string section, string key, string value)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(key)) return;
                EnsureSection(section)[key.Trim()] = value ?? "";
            }
            catch { }
        }

        /// <summary>整表写盘（UTF-8 无 BOM；先写临时文件再覆盖，防断电写坏）。</summary>
        public void Save(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                var sb = new StringBuilder();
                foreach (string s in _sections)
                {
                    Dictionary<string, string> dict;
                    if (!_data.TryGetValue(s, out dict)) continue;
                    sb.Append('[').Append(s).Append(']').Append("\r\n");
                    foreach (var kv in dict)
                    {
                        sb.Append(kv.Key).Append('=').Append(kv.Value ?? "").Append("\r\n");
                    }
                    sb.Append("\r\n");
                }
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { }
        }
    }
}
