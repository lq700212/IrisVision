using System;
using System.Threading.Tasks;
using Kaleidoscope.Security;

namespace IrisVision.Utils
{
    /// <summary>
    /// IrisVision 授权运行入口（V2.18.4，替代 V2.17.0 的旧 MD5 RunHash 体系）。
    ///
    /// 【为什么有这一层】
    ///   授权算法与状态机都在库内 <see cref="LicenseGate"/>，但"本产品是谁 / 水位注册表根 /
    ///   构建日期下限 / 日志边沿 / 双语状态文案"是本项目自己的事。收在一处后，
    ///   主窗体与激活窗都只调这里——换产品 ID、改展示文案只动本文件，不用翻主窗体。
    ///
    /// 【旧体系作废（V2.18.4）】
    ///   V2.17.0 的 MD5 RunHash1/RunHash2（MainSetting.ini [RunHash]）已整体删除：
    ///   无密钥哈希人人可算、拷贝 ini 即可复制激活。新体系是 ECDsa P-256 签名，
    ///   主程序只有公钥，没有厂商私钥在数学上无法伪造激活码。
    ///   **旧激活记录不再读取**（项目未上线，现场需按新设备码重新激活一次）。
    ///
    /// 【调用时机】① 启动：<see cref="WarmupAsync"/> 后台预热指纹（WMI 几百毫秒，不卡 UI），
    ///   完成后主窗再刷新一次按钮状态；② 每小时：主窗定时器调 <see cref="Refresh"/>；
    ///   ③ 激活成功：激活窗调 <see cref="Refresh"/>。判定口径只看 <see cref="IsAllowed"/>，
    ///   不要自己读 ini——`LicenseGate` 的判定链只许一处。
    ///
    /// 【线程】Initialize/Refresh 只在 UI 线程调（内部会写 ini/注册表/水位）；
    ///   WarmupAsync 例外——它只做 WMI 采集，库内已注释允许后台预热。
    /// </summary>
    public static class LicenseRuntime
    {
        /// <summary>本软件在授权体系里的产品身份（0x4952 = ASCII 'I''R'，设备码前缀 IRIS-）。</summary>
        private const ushort HostProduct = LicenseCodec.ProductIrisVision;

        /// <summary>防回拨水位注册表根（HKCU，用户权限即可写）。
        /// 与 HJVision 的 Software\HuaJiVision\License 分开，互不踩值。
        /// 【V3.0.22】改为 static readonly + 运行期拼接：原来是 const，编译期就折叠成
        /// 一个完整字面量，发布产物里能直接搜到这条注册表路径（明文扫描实测命中）。
        /// 拆成两段后，混淆器的字符串加密能分别处理，产物里不再有完整路径明文。</summary>
        private static readonly string RegRoot = @"Software\IrisVision" + @"\License";

        /// <summary>构建日期水位下限（防"整机时钟+三处水位全清"把试用期拉回起点）。
        /// 取本版本开发起点而非当天：客户机器时钟略慢时不会立刻误判回拨；
        /// exe 文件修改时间通常更新，库内会与它取较大值。</summary>
        private const string BuildFloor = "2026-11-01 00:00";

        private static readonly object InitLock = new object();
        private static bool _initialized;

        /// <summary>上次记录的放行结论（日志只记状态变化，避免每小时刷一条）。</summary>
        private static bool _lastAllowed;
        private static bool _hasLastAllowed;

        /// <summary>
        /// 初始化产品身份与覆盖点（幂等；重复调用零副作用）。
        /// 必须在任何 LicenseGate 判定前调用——主窗体构造最早期、激活窗构造第一行都调。
        /// </summary>
        public static void Initialize()
        {
            if (_initialized) return;
            lock (InitLock)
            {
                if (_initialized) return;
                try
                {
                    LicenseGate.HostProductId = HostProduct;
                    LicenseGate.RegRootOverride = RegRoot;
                    LicenseGate.BuiltOnOverride = BuildFloor;
                    _initialized = true;
                    // 走本项目日志薄转发层留一条启动记录（V3.0.5 起日志唯一实现 = 库
                    // Kaleidoscope.Utils.LogHelper：常驻流 + UTF-8 with BOM + 共享读；
                    // 本项目 Utils/LogHelper 只是转发，不再接管 LogAction）。
                    LogHelper.Info("[授权] 初始化：产品=" + LicenseCodec.GetProductName(HostProduct)
                        + "，状态文件=" + AppDomain.CurrentDomain.BaseDirectory + @"MainSetting\LicenseState.ini");
                }
                catch (Exception ex)
                {
                    // 初始化失败不抛：判定链会按"未激活"从严处理，主窗仍能启动
                    try { LogHelper.Error("[授权] 初始化异常：" + ex.Message); } catch { }
                }
            }
        }

        /// <summary>
        /// 后台预热设备指纹（WMI 三查 + 注册表，几百毫秒）。启动时调一次即可，重复调用幂等。
        /// 一定不要放 UI 线程——这是本项目"UI 线程禁耗时操作"红线的直接适用场景。
        /// </summary>
        public static void WarmupAsync()
        {
            Initialize();
            Task.Run(() =>
            {
                try { LicenseGate.Warmup(); }
                catch (Exception ex)
                {
                    // 预热失败不致命：后续 Refresh 里 TryGetFingerprint 会同步重查并给出原因
                    try { LogHelper.Warn("[授权] 指纹预热失败：" + ex.Message); } catch { }
                }
            });
        }

        /// <summary>
        /// 重算授权状态并返回是否允许生产/配置入口（= 试用中或永久）。
        /// 只在 UI 线程调（内部写状态文件与水位）；异常一律按"不允许"处理，绝不误放行。
        /// 日志只在"放行结论变化"时记一条（启动/激活/到期各一条，不刷屏）。
        /// </summary>
        public static bool Refresh()
        {
            Initialize();
            try
            {
                LicenseGate.Refresh();
                bool allowed = LicenseGate.IsProductionAllowed();
                if (!_hasLastAllowed || allowed != _lastAllowed)
                {
                    _hasLastAllowed = true;
                    _lastAllowed = allowed;
                    string line = "[授权] 状态变更：" + LicenseGate.StateText()
                        + (string.IsNullOrEmpty(LicenseGate.LastReason) ? "" : "（" + LicenseGate.LastReason + "）");
                    if (allowed) LogHelper.Info(line);
                    else LogHelper.Warn(line);
                }
                return allowed;
            }
            catch (Exception ex)
            {
                LogHelper.Error("[授权] 判定异常：" + ex.Message);
                return false;
            }
        }

        /// <summary>当前是否允许生产（只读快照，不触发重算；需要最新结论先调 <see cref="Refresh"/>）。</summary>
        public static bool IsAllowed
        {
            get { return LicenseGate.IsProductionAllowed(); }
        }

        /// <summary>最近一次判定的补充原因（未激活/过期/指纹不符时给现场看的可读说明）。</summary>
        public static string LastReason
        {
            get { return LicenseGate.LastReason; }
        }

        /// <summary>
        /// 生成当前设备码（IRIS-指纹-挑战-校验）并带回指纹原文。
        /// 返回 null = 指纹采集失败（error 带原因，激活窗展示并拒绝激活）。
        /// 设备码在同一个 30 天档内恒定：窗口重开/软件重启不需要重新抄码。
        /// </summary>
        public static string GetDeviceCode(out string fp8Hex, out string error)
        {
            Initialize();
            fp8Hex = null;
            error = null;
            try
            {
                if (!LicenseGate.TryGetFingerprint(out fp8Hex, out error)) return null;
                return LicenseCodec.BuildDeviceCode(LicenseGate.HostProductId, fp8Hex, LicenseGate.NewChallenge());
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// 尝试激活：验签 → 产品隔离 → 指纹 → 挑战（防重放）→ 落盘 → 重算。
        /// 返回 null = 成功；非 null = 中文失败原因（直接展示给用户）。
        /// 挑战值必须每轮现取（跨 30 天档后旧码自动失效，正是靠这里比对拦下）。
        /// </summary>
        public static string TryActivate(string activationCode)
        {
            Initialize();
            try
            {
                return LicenseGate.TryActivate(activationCode, LicenseGate.NewChallenge());
            }
            catch (Exception ex)
            {
                return "激活异常：" + ex.Message;
            }
        }

        /// <summary>
        /// 双语状态文案（激活窗状态行用）。
        /// 库内 StateText 只有中文，界面双语要求在这里按同一状态机出英文；
        /// 判定口径仍只有 LicenseGate 一处，这里只做展示。
        /// </summary>
        public static string StateText()
        {
            switch (LicenseGate.CurrentState)
            {
                case LicenseState.Permanent:
                    return I18n.T("激活状态: 永久使用", "Status: Permanent");
                case LicenseState.Trial:
                    return I18n.T("激活状态: 剩余使用天数 / ", "Status: Days left / ")
                        + Math.Max(0, (LicenseGate.TrialExpiry.Date - DateTime.Now.Date).Days).ToString();
                case LicenseState.Expired:
                    return I18n.T("激活状态: 软件已过期", "Status: Expired");
                case LicenseState.FingerprintError:
                    return I18n.T("激活状态: 设备指纹不符，请联系厂商",
                                  "Status: Device fingerprint mismatch, contact vendor");
                default:
                    return I18n.T("激活状态: 未激活", "Status: Not activated");
            }
        }
    }
}
