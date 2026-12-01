using System;
using System.Windows.Forms;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// S7-300 / MES 中转配置对话框（V2.18.0）：编辑 AppConfig.S7Relay（JSON 段 `s7Relay`）。
    ///
    /// 【为什么用弹窗而不塞进设置页主界面】
    ///   设置页已经有 PLC 区/显示区/存图区/相机表/扫码枪表，纵向空间排满；
    ///   而 S7 中转要配 6 个字节偏移 + 连接参数 + 两个周期共十几个字段，塞进主界面会挤爆。
    ///   独立弹窗把它们按"连接参数 / 时间参数 / DB1 偏移"三组摆清楚，一屏看完。
    ///
    /// 【编辑模式（编辑副本，确定才写回——与 ModelIndexEditForm/WindowPointForm 同一套纪律）】
    ///   构造时把目标 S7RelayConfig 的字段**逐项拷贝**到 _edits 副本并填进控件；
    ///   【取消】直接关闭、什么都不做（原配置不受影响）；【确定】OnOk 校验后把副本整体赋回
    ///   目标对象的各字段。绝不直接改目标对象，防止"点了取消也生效"。
    ///
    /// 【持久化】本窗体只改内存中的 _cfg.S7Relay；真正写盘在设置窗体点【保存】
    ///   （OnSave → ConfigStore.Save → appconfig.json 的 s7Relay 段），
    ///   保存后 MainForm.ApplyRuntimeConfig 热重建 S7 中转服务，无需重启。
    ///
    /// 【为什么偏移都可配（而不是写死 8400 等）】指南 4.2/8.2 明确说"MES 的 W4200 究竟是
    ///   字索引（→8400）还是字节偏移（→4200）尚未实测"，现场按 8.2 的持续翻转法判定后
    ///   改这里的偏移即可，不用改代码重发版本。默认值按最可能的"字索引"填写。
    /// 本窗体不做任何通讯 IO，只在 UI 主线程使用。
    /// </summary>
    public partial class S7RelayConfigForm : Form
    {
        /// <summary>目标配置对象（调用方 _cfg.S7Relay 引用；确定时逐字段赋回）。</summary>
        private readonly S7RelayConfig _target;

        /// <summary>编辑副本（构造时从目标拷贝，控件只绑副本；取消不影响原配置）。</summary>
        private readonly S7RelayConfig _edits;

        /// <summary>
        /// 创建 S7 中转配置对话框。
        /// </summary>
        /// <param name="target">目标配置（_cfg.S7Relay）。传 null 则从模型默认值开始编辑。</param>
        public S7RelayConfigForm(S7RelayConfig target)
        {
            _target = target ?? new S7RelayConfig();

            // 深拷贝目标配置：控件只动副本，确定才写回（见类注释"编辑模式"）。
            _edits = new S7RelayConfig
            {
                Enabled = _target.Enabled,
                IpAddress = _target.IpAddress ?? "",
                CpuType = _target.CpuType ?? "S7300",
                Rack = _target.Rack,
                Slot = _target.Slot,
                DataBlock = _target.DataBlock,
                TimeoutMs = _target.TimeoutMs,
                WriteIntervalMs = _target.WriteIntervalMs,
                HeartbeatIntervalMs = _target.HeartbeatIntervalMs,
                HeartbeatOffset = _target.HeartbeatOffset,
                MesHeartbeatOffset = _target.MesHeartbeatOffset,
                ReadReadyOffset = _target.ReadReadyOffset,
                ReadCompleteOffset = _target.ReadCompleteOffset,
                BarcodeOffset = _target.BarcodeOffset,
                ResultOffset = _target.ResultOffset,
                BarcodeMaxChars = _target.BarcodeMaxChars,
                ResultMode = _target.ResultMode ?? S7ResultModes.Aggregate,
                AggregateIdleMs = _target.AggregateIdleMs,
                VerboseLog = _target.VerboseLog
            };

            InitializeComponent();
            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision，见 Utils\AppIcon）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            btnOk.Click += (s, e) => OnOk();
            btnCancel.Click += (s, e) => OnCancel();
            LoadFromConfig();
            ApplyLanguage(); // V2.15.0 国际化：按当前语言初始化文本
            ApplyTheme();    // V2.16.2 深色模式：打开瞬间按当前主题上色

            // V2.18.1：切换"结果发送"时联动"超长兜底"的可用性——
            // 该值只在【整件汇总】模式生效（分点位是每个点位立即发，不存在"等凑齐"），
            // 置灰可防现场以为"分点位模式也受这个值控制"而白调。
            cmbResultMode.SelectedIndexChanged += (s, e) => UpdateAggregateIdleEnabled();
            UpdateAggregateIdleEnabled();
        }

        /// <summary>
        /// 按当前"结果发送"选择置灰/启用"超长兜底"（V2.18.1 引入；V2.18.5 该值降级为最后一道自愈）。
        /// 选【分点位】时置灰：该值只在【整件汇总】模式用于"点位永远凑不齐时兜底结算"，分点位用不到。
        /// </summary>
        private void UpdateAggregateIdleEnabled()
        {
            bool aggregate = cmbResultMode.SelectedIndex != 1;
            nudAggregateIdle.Enabled = aggregate;
            lblAggregateIdle.Enabled = aggregate;
        }

        /// <summary>把编辑副本的值填进各控件（数值型先钳到控件区间，防配置越界抛异常）。</summary>
        private void LoadFromConfig()
        {
            chkEnabled.Checked = _edits.Enabled;
            txtIp.Text = _edits.IpAddress;
            SelectCpu(_edits.CpuType);
            nudRack.Value = Clamp(_edits.Rack, nudRack);
            nudSlot.Value = Clamp(_edits.Slot, nudSlot);
            nudDb.Value = Clamp(_edits.DataBlock, nudDb);
            nudTimeout.Value = Clamp(_edits.TimeoutMs, nudTimeout);
            nudWriteInterval.Value = Clamp(_edits.WriteIntervalMs, nudWriteInterval);
            nudHeartbeat.Value = Clamp(_edits.HeartbeatIntervalMs, nudHeartbeat);
            nudBarcodeLen.Value = Clamp(_edits.BarcodeMaxChars, nudBarcodeLen);
            nudHbOffset.Value = Clamp(_edits.HeartbeatOffset, nudHbOffset);
            nudMesHbOffset.Value = Clamp(_edits.MesHeartbeatOffset, nudMesHbOffset);
            nudReadyOffset.Value = Clamp(_edits.ReadReadyOffset, nudReadyOffset);
            nudCompleteOffset.Value = Clamp(_edits.ReadCompleteOffset, nudCompleteOffset);
            nudBarcodeOffset.Value = Clamp(_edits.BarcodeOffset, nudBarcodeOffset);
            nudResultOffset.Value = Clamp(_edits.ResultOffset, nudResultOffset);
            nudAggregateIdle.Value = Clamp(_edits.AggregateIdleMs, nudAggregateIdle);
            chkVerboseLog.Checked = _edits.VerboseLog;
            // 结果发送粒度：0=整件汇总（Aggregate，默认）、1=分点位（PerStation）
            cmbResultMode.SelectedIndex = S7ResultModes.IsAggregate(_edits.ResultMode) ? 0 : 1;
        }

        /// <summary>把整数钳到 NumericUpDown 的 [Minimum, Maximum] 区间（配置被手改越界时防抛异常）。</summary>
        private static decimal Clamp(int value, NumericUpDown nud)
        {
            decimal v = value;
            if (v < nud.Minimum) v = nud.Minimum;
            if (v > nud.Maximum) v = nud.Maximum;
            return v;
        }

        /// <summary>按配置的 CPU 类型名选中下拉项（非法值回落 S7300，与 S7RelayService.MapCpuType 同口径）。</summary>
        private void SelectCpu(string cpu)
        {
            string s = (cpu ?? "").Trim();
            int idx = cmbCpu.Items.IndexOf(s);
            if (idx < 0)
            {
                // 大小写不敏感兜底匹配（json 手写 "s7300" 也能选中）
                for (int i = 0; i < cmbCpu.Items.Count; i++)
                {
                    if (string.Equals(cmbCpu.Items[i]?.ToString(), s, StringComparison.OrdinalIgnoreCase))
                    { idx = i; break; }
                }
            }
            cmbCpu.SelectedIndex = idx >= 0 ? idx : 0;   // 找不到就选第一项 S7300
        }

        /// <summary>
        /// 点【确定】：把控件值收集回副本并做基本校验，合法才写回目标对象。
        /// 校验项（避免把明显错的配置写盘，导致现场连不上还找不到原因）：
        ///   - 启用时 IP 不能为空；
        ///   - 条码最大长度必须 ≤18（S7 String 与 Result 重叠 2 字节，19 位起会覆盖 Result，指南 4.4）。
        /// 偏移合法性交给 NumericUpDown 的区间限制（已限制 ≤8400，防写出 DB1 边界）。
        /// </summary>
        private void OnOk()
        {
            string ip = (txtIp.Text ?? "").Trim();
            if (chkEnabled.Checked && ip.Length == 0)
            {
                MessageBox.Show(I18n.T("启用 S7 中转时，S7 IP 不能为空。", "S7 IP cannot be empty when the relay is enabled."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtIp.Focus();
                return;
            }

            int barcodeLen = (int)nudBarcodeLen.Value;
            if (barcodeLen > 18)
            {
                MessageBox.Show(I18n.T(
                    "条码最大长度不能超过 18 位：S7 String 占 22 字节、与 Result 重叠 2 字节，\r\n" +
                    "19 位起会覆盖 Result（见指南 4.4）。请改成 18 或更小。",
                    "Barcode max length cannot exceed 18: the S7 String occupies 22 bytes and overlaps the last " +
                    "2 bytes of Result, so 19+ characters would overwrite Result. Please use 18 or less."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                nudBarcodeLen.Focus();
                return;
            }

            // 收集回副本
            _edits.Enabled = chkEnabled.Checked;
            _edits.IpAddress = ip;
            _edits.CpuType = cmbCpu.SelectedItem?.ToString() ?? "S7300";
            _edits.Rack = (short)nudRack.Value;
            _edits.Slot = (short)nudSlot.Value;
            _edits.DataBlock = (int)nudDb.Value;
            _edits.TimeoutMs = (int)nudTimeout.Value;
            _edits.WriteIntervalMs = (int)nudWriteInterval.Value;
            _edits.HeartbeatIntervalMs = (int)nudHeartbeat.Value;
            _edits.BarcodeMaxChars = barcodeLen;
            _edits.HeartbeatOffset = (int)nudHbOffset.Value;
            _edits.MesHeartbeatOffset = (int)nudMesHbOffset.Value;
            _edits.ReadReadyOffset = (int)nudReadyOffset.Value;
            _edits.ReadCompleteOffset = (int)nudCompleteOffset.Value;
            _edits.BarcodeOffset = (int)nudBarcodeOffset.Value;
            _edits.ResultOffset = (int)nudResultOffset.Value;
            _edits.ResultMode = cmbResultMode.SelectedIndex == 1 ? S7ResultModes.PerStation : S7ResultModes.Aggregate;
            _edits.AggregateIdleMs = (int)nudAggregateIdle.Value;
            _edits.VerboseLog = chkVerboseLog.Checked;

            // 写回目标对象（整体赋值：目标对象是配置里的同一引用，保存时自然带上）
            _target.Enabled = _edits.Enabled;
            _target.IpAddress = _edits.IpAddress;
            _target.CpuType = _edits.CpuType;
            _target.Rack = _edits.Rack;
            _target.Slot = _edits.Slot;
            _target.DataBlock = _edits.DataBlock;
            _target.TimeoutMs = _edits.TimeoutMs;
            _target.WriteIntervalMs = _edits.WriteIntervalMs;
            _target.HeartbeatIntervalMs = _edits.HeartbeatIntervalMs;
            _target.BarcodeMaxChars = _edits.BarcodeMaxChars;
            _target.HeartbeatOffset = _edits.HeartbeatOffset;
            _target.MesHeartbeatOffset = _edits.MesHeartbeatOffset;
            _target.ReadReadyOffset = _edits.ReadReadyOffset;
            _target.ReadCompleteOffset = _edits.ReadCompleteOffset;
            _target.BarcodeOffset = _edits.BarcodeOffset;
            _target.ResultOffset = _edits.ResultOffset;
            _target.ResultMode = _edits.ResultMode;
            _target.AggregateIdleMs = _edits.AggregateIdleMs;
            _target.VerboseLog = _edits.VerboseLog;

            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>点【取消】：直接关闭，不改目标对象（原配置完全不受影响）。</summary>
        private void OnCancel()
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        /// <summary>
        /// V2.15.0 国际化：按当前语言刷新本窗体静态文本。
        /// 下拉项文案在 Designer 里是中文，这里按语言重建 Items（先记索引再恢复，防清空后选中丢失）。
        /// </summary>
        private void ApplyLanguage()
        {
            this.Text = I18n.T("S7-300 / MES 中转配置", "S7-300 / MES Relay");
            lblBanner.Text = I18n.T("S7-300 / MES 中转配置", "S7-300 / MES Relay");
            chkEnabled.Text = I18n.T("启用 S7-300 中转", "Enable S7 relay");
            lblIp.Text = I18n.T("S7 IP:", "S7 IP:");
            lblCpu.Text = I18n.T("CPU:", "CPU:");
            lblRack.Text = I18n.T("Rack:", "Rack:");
            lblSlot.Text = I18n.T("Slot:", "Slot:");
            lblDb.Text = I18n.T("DB 块号:", "DB No.:");
            lblTimeout.Text = I18n.T("超时(ms):", "Timeout (ms):");
            lblWriteInterval.Text = I18n.T("写入周期(ms):", "Write (ms):");
            lblHeartbeat.Text = I18n.T("心跳周期(ms):", "Heartbeat (ms):");
            lblBarcodeLen.Text = I18n.T("条码最大长度:", "Max barcode:");
            lblOffsetsTitle.Text = I18n.T("DB1 字节偏移（默认按\"字索引\"，待现场实测确认）",
                "DB1 byte offsets (word-index by default; confirm on site)");
            lblHbOffset.Text = I18n.T("PLC心跳:", "PLC hb:");
            lblMesHbOffset.Text = I18n.T("MES心跳:", "MES hb:");
            lblReadyOffset.Text = I18n.T("Read_ready:", "Read_ready:");
            lblCompleteOffset.Text = I18n.T("COMPLETE:", "COMPLETE:");
            lblBarcodeOffset.Text = I18n.T("条码偏移:", "Barcode off:");
            lblResultOffset.Text = I18n.T("判定偏移:", "Result off:");
            lblResultMode.Text = I18n.T("结果发送:", "Result mode:");
            lblAggregateIdle.Text = I18n.T("超长兜底(ms):", "Safety timeout (ms):");
            chkVerboseLog.Text = I18n.T("详细写入日志（排查用）", "Verbose write log");
            // 下拉项文案（索引与 LoadFromConfig/OnOk 的 0=Aggregate、1=PerStation 保持一致）
            int modeIdx = cmbResultMode.SelectedIndex;
            cmbResultMode.Items.Clear();
            cmbResultMode.Items.AddRange(new object[]
            {
                I18n.T("整件汇总（一条）", "Aggregate (one)"),
                I18n.T("分点位（每点位一条）", "Per station")
            });
            cmbResultMode.SelectedIndex = modeIdx >= 0 && modeIdx < cmbResultMode.Items.Count ? modeIdx : 0;
            lblHint.Text = I18n.T(
                "数据口径：SN = 本件扫码值（超 18 位截断）；判定 Result = OK(1) / NG(2)，与汇川结果寄存器编码一致。\r\n" +
                "布尔信号按\"首字节 0x01 + 次字节 0x00\"写（指南 4.2.2），保证 MES 取首字节或取整个 Word 非零都能读到 True。",
                "Data: SN = scanned code (truncated to 18); Result = OK(1) / NG(2), same coding as the Inovance result registers.\r\n" +
                "Boolean flags are written as first byte 0x01 + second byte 0x00 so MES reads True either way.");
            btnOk.Text = I18n.T("确  定", "OK");
            btnCancel.Text = I18n.T("取  消", "Cancel");
        }

        /// <summary>
        /// 主题上色（V2.16.2 深色模式）：打开瞬间按当前主题全量上色。
        /// 模态期间主题不变，无需订阅 ThemeChanged 事件。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);
        }

        /// <summary>
        /// 生成一段可读的配置摘要（日志用，便于现场排查"到底连的是哪个地址/偏移"）。
        /// 例：Enabled=True, 19.87.6.50 rack0/slot2, DB1, 偏移 心跳8400/ready8404/barcode8408/result8428
        /// </summary>
        public static string DescribeConfig(S7RelayConfig c)
        {
            if (c == null) return "(空配置)";
            return $"Enabled={c.Enabled}，{c.IpAddress} rack{c.Rack}/slot{c.Slot}，DB{c.DataBlock}，"
                + $"偏移 心跳{c.HeartbeatOffset}/MES心跳{c.MesHeartbeatOffset}/ready{c.ReadReadyOffset}/"
                + $"complete{c.ReadCompleteOffset}/barcode{c.BarcodeOffset}/result{c.ResultOffset}，"
                + $"周期 写{c.WriteIntervalMs}ms/心跳{c.HeartbeatIntervalMs}ms，条码≤{c.BarcodeMaxChars}字符，"
                + $"结果发送={c.ResultMode}(超长兜底{c.AggregateIdleMs}ms)，详细日志={c.VerboseLog}";
        }
    }
}
