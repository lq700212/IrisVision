using System;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// 软件授权窗（V2.18.4 换 ECDsa 体系；V2.17.0 的旧 MD5 版已整体删除）。
    ///
    /// 【流程】打开 → 显示设备指纹 / 设备码（IRIS-…）/ 当前状态 → 客户把设备码报给厂商
    /// （厂商用 kaleidoscope 的 Tools/LicenseIssuer 签发）→ 客户粘贴激活码点【激活】：
    /// 验签 + 产品隔离 + 指纹比对 + 30 天档挑战比对 全过 → 写 MainSetting\LicenseState.ini → 即时生效。
    ///
    /// 【与旧版的区别（为什么换）】旧版是无密钥 MD5 哈希 + ini 递增计数：拿到设备 ID 人人可算激活码，
    /// 拷贝 ini 即可复制授权，改系统时钟可复活过期试用。新版是 ECDsa P-256 签名——
    /// 主程序只有公钥，没有厂商私钥在数学上无法伪造；设备码 = 四因子指纹 + 30 天档挑战，
    /// 试用到期日写死在签名 payload 里，ini 只读也挡不住到期。
    ///
    /// 【界面布局】见 ActivationForm.Designer.cs 头部 ASCII 图。
    /// 【harness】无参构造、不依赖主窗体；RefreshStatus 公开，自动化可显式触发；
    /// 全程吞异常保界面必开（授权窗打不开 = 现场无法自救）。
    /// </summary>
    public partial class ActivationForm : Form
    {
        /// <summary>
        /// 本次打开是否激活成功过（主窗据此决定要不要重查状态解灰）。
        /// 只在真正写盘成功（TryActivate 返回 null）时置 true；打开看看/输错码不触发重查。
        /// </summary>
        public bool ActivatedSuccessfully { get; private set; }

        public ActivationForm()
        {
            InitializeComponent();

            // 标题栏图标：与其它窗体同一来源（取 exe 内嵌主图标）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            // 关闭按钮只关窗（DialogResult 不设 OK，主窗靠 ActivatedSuccessfully 判断）。
            btnClose.Click += (s, e) => Close();

            // 双语 + 主题（短命模态窗：构造时按当前语言/主题设一次即可）。
            ApplyLanguage();
            ApplyTheme();
            // V2.18.13：弹窗圆角化（已有蓝色横幅标题栏，补标题栏会自动跳过）。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：按所在屏工作区等比缩放 + 居中（必须在 MakeFormRound 之后，
            // 因为 MakeFormRound 会给无标题栏弹窗补 32px 自绘标题栏，先缩放基准会算错）。
            UiLayout.FitDialog(this);
        }

        /// <summary>打开时回填三件套（设备指纹/设备码/激活状态）。</summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RefreshStatus();
        }

        /// <summary>双语文本（新增界面文本一律 I18n.T 双语；打开时语言已定，构造设一次）。</summary>
        private void ApplyLanguage()
        {
            if (IsDisposed) return;
            this.Text = I18n.T("软件授权", "Software Activation");
            lblBanner.Text = I18n.T("软件授权", "Software Activation");
            lblDeviceId.Text = I18n.T("设备ID:", "Device ID:");
            lblDeviceCode.Text = I18n.T("设备码:", "Device Code:");
            lblActCode.Text = I18n.T("激活码:", "Activation Code:");
            lblHint.Text = I18n.T(
                // 【V3.1.0】文案改为讲清"一机一码"——现场最常见的误解是"我在公司激活过、
                // 拷到现场就能用"，但设备码绑的是**本机硬件指纹**（MachineGuid + 主板/磁盘/CPU 序列号），
                // 换一台电脑指纹就不同、旧码直接判"指纹不符" → 必须重新报码。
                // 所以这里必须明说"每台电脑都不同、换机要重新报码"。
                "设备码一机一码：每台电脑都不同，换机需重新报码。30 天内有效。",
                "One code per PC: each machine has its own device code; re-submit it when replacing the PC. Valid for 30 days.");
            btnActivate.Text = I18n.T("激活", "Activate");
            btnClose.Text = I18n.T("关闭", "Close");
            // 英文标签长（"Activation Code:" 约 95px，中文标签位宽 61 装不下），
            // 英文时标签加宽、输入框右让；中文恢复设计值（与旧版同一布局补偿）。
            bool isEn = I18n.Language == "en-US";
            lblActCode.Width = isEn ? 104 : 61;
            txtActivationCode.Left = isEn ? 136 : 112;
            txtActivationCode.Width = isEn ? 236 : 260;
        }

        /// <summary>主题跟随（模态打开瞬间上色，与其它弹窗同策略）。</summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            try { AppTheme.ApplyTo(this); } catch { }
        }

        /// <summary>
        /// 回填并显示状态（OnShown 与自动化探针共用；全程吞异常保界面必开）。
        /// 指纹采集在库内有缓存：启动期已 Warmup 的话这里几乎零耗时；
        /// 未预热时同步查一次 WMI（本窗是人工操作场景，可以接受）。
        /// </summary>
        public void RefreshStatus()
        {
            try
            {
                LicenseRuntime.Initialize();

                string fp8, error;
                string deviceCode = LicenseRuntime.GetDeviceCode(out fp8, out error);
                txtDeviceId.Text = fp8 ?? "";
                txtDeviceCode.Text = deviceCode ?? "";

                if (deviceCode == null)
                {
                    // 指纹采集失败时无法生成可签发的设备码：禁用激活并明说原因
                    lblStatus.Text = I18n.T("激活状态: 无法读取本机设备指纹",
                                            "Status: Cannot read device fingerprint");
                    btnActivate.Enabled = false;
                    lblHint.Text = string.IsNullOrEmpty(error)
                        ? I18n.T("请以管理员身份运行，或联系厂商。", "Run as administrator or contact the vendor.")
                        : error;
                    return;
                }

                btnActivate.Enabled = true;
                LicenseRuntime.Refresh();
                lblStatus.Text = LicenseRuntime.StateText();
            }
            catch
            {
                // 原因：授权窗自身异常不能拦住"打开窗口自救"这条路
            }
        }

        /// <summary>
        /// 激活：验签 / 产品隔离 / 指纹 / 防重放挑战全部在库内判定，
        /// 这里只负责把失败原因原样展示——不另写一套判定（判定口径只许 LicenseGate 一处）。
        /// </summary>
        private void BtnActivate_Click(object sender, EventArgs e)
        {
            try
            {
                string code = (txtActivationCode.Text ?? "").Trim();
                if (code.Length == 0)
                {
                    MessageBox.Show(this,
                        I18n.T("请先粘贴厂商提供的激活码。", "Paste the activation code from the vendor first."),
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                string error = LicenseRuntime.TryActivate(code);
                if (error != null)
                {
                    // 失败原因来自库内（格式/签名/产品/指纹/挑战），逐条可读，直接展示
                    MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    RefreshStatus();
                    return;
                }

                ActivatedSuccessfully = true;
                txtActivationCode.Clear();
                lblStatus.Text = LicenseRuntime.StateText();
                MessageBox.Show(this,
                    I18n.T("激活成功，感谢使用！", "Activation succeeded. Thank you!"),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
