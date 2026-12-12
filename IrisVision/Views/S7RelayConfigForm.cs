using System;
using System.Drawing;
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
    ///
    /// 【V3.0.0 简化：基础区一屏看完，低频项收进【高级设置】折叠区】
    ///   用户反馈"这个弹窗太杂"。信息分层原则：现场日常只改 IP / DB / 两个偏移 / 结果发送；
    ///   机架/槽位/超时/两个周期/布尔位号/条码长度这些**基本固定**的值收进折叠区。
    ///   <para><b>零契约改动</b>：21 个配置字段仍在、控件 Name 全部保留、区间/校验/写回口径
    ///   一字未动——只是把其中 14 项的 <c>Visible</c> 默认置 false、窗体高度随之收起。
    ///   折叠只影响"看不看得见"，绝不影响 <see cref="OnOk"/> 收集值（隐藏控件照样读 Value），
    ///   也不会丢配置（<see cref="LoadFromConfig"/> 照常填全部控件）。</para>
    ///   <para><b>折叠怎么实现</b>：设计器以"展开态"为唯一布局事实来源（VS 设计器能看全量控件），
    ///   构造末尾 <see cref="SetAdvancedExpanded"/>(false) 收起：隐藏高级控件 → 提示行与按钮行
    ///   上移 → 客户区高度减掉同一段 → 重新居中。两态坐标在构造末尾（<c>UiLayout.FitDialog</c>
    ///   缩放完成后）各记一份，因此 0.8~1.25 任何缩放档都能精确落位。</para>
    ///   <para><b>为什么不用 Panel 容器包高级区</b>：本窗是 AutoScaleMode.Font 的绝对定位窗，
    ///   再套一层 Panel 会让"设计器坐标 → 运行时坐标"多一层换算，且 <c>Control.Scale</c>
    ///   对嵌套容器的缩放口径容易和顶层不一致；直接用控件数组翻 Visible 最稳，也最少改动布局。</para>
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
    /// 【地址语义（V2.18.7 现场实测确认）】MES 的 `D4200` 就是 `DB1.DBB4200`（字节偏移），
    ///   不是"字索引 ×2 = 8400"——实测写 DBB4200=0x02 → MES_heartbit=1、0x04 → READY=1、
    ///   0x08 → COMPLETE=1；写 8400 则 MES 完全无反应。
    ///   且 4 个布尔是**同一个字节的 4 个位**（D4200.0~.3），故本窗体提供"布尔字节偏移 + 4 个位号"，
    ///   而不是旧的"每个布尔一个字节偏移"。条码/判定偏移仍可配（MES 点表类型/长度与实际有出入，见 ToolTip）。
    /// 本窗体不做任何通讯 IO，只在 UI 主线程使用。
    /// </summary>
    public partial class S7RelayConfigForm : Form
    {
        /// <summary>目标配置对象（调用方 _cfg.S7Relay 引用；确定时逐字段赋回）。</summary>
        private readonly S7RelayConfig _target;

        /// <summary>编辑副本（构造时从目标拷贝，控件只绑副本；取消不影响原配置）。</summary>
        private readonly S7RelayConfig _edits;

        // ── V3.0.0 高级设置折叠（低频配置项默认收起，一屏只留日常要改的字段）──────────
        /// <summary>高级区控件清单（收/展时统一翻 Visible；构造末尾 InitAdvancedSection 填）。</summary>
        private Control[] _advancedControls;

        /// <summary>当前是否展开（设计器是展开态；构造末尾收成 false）。</summary>
        private bool _advancedExpanded = true;

        /// <summary>
        /// 两态坐标基准是否已记录（构造末尾、FitDialog 缩放完成后才置 true）。
        /// 为 false 时 SetAdvancedExpanded 只记状态不重排——那时窗体还没缩放，重排必错。
        /// </summary>
        private bool _advancedReady;

        // 展开态实测坐标（缩放后；构造末尾记录，两态切换都以此为准，不写死设计常量）
        private int _expandedHintTop, _expandedOkTop, _expandedCancelTop, _expandedClientH;
        // 收起态计算坐标（= 提示行紧跟折叠条 + 按钮同量上移 + 客户区减同一段高度）
        private int _collapsedHintTop, _collapsedOkTop, _collapsedCancelTop, _collapsedClientH;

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
                BoolByteOffset = _target.BoolByteOffset,
                PlcHeartbeatBit = _target.PlcHeartbeatBit,
                MesHeartbeatBit = _target.MesHeartbeatBit,
                ReadReadyBit = _target.ReadReadyBit,
                ReadCompleteBit = _target.ReadCompleteBit,
                BarcodeOffset = _target.BarcodeOffset,
                ResultOffset = _target.ResultOffset,
                BarcodeMaxChars = _target.BarcodeMaxChars,
                ResultMode = _target.ResultMode ?? S7ResultModes.Aggregate,
                AggregateIdleMs = _target.AggregateIdleMs,
                VerboseLog = _target.VerboseLog,
                ClearOnNewPiece = _target.ClearOnNewPiece
            };

            InitializeComponent();
            // V2.16.5 品牌图标：标题栏/任务栏用 exe 内嵌主图标（光阑视界 IrisVision，见 Utils\AppIcon）。
            var appIcon = Utils.AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            btnOk.Click += (s, e) => OnOk();
            btnCancel.Click += (s, e) => OnCancel();
            // V3.0.0：折叠条是 Label 不是 Button——零边框、贴合"标题行"观感（视觉见设计器注释）。
            // 点击切换展开/收起；键盘用户走 Tab 到不了它，故另在提示行 ToolTip 里说明可点。
            lblAdvancedToggle.Click += (s, e) => SetAdvancedExpanded(!_advancedExpanded);
            LoadFromConfig();
            ApplyLanguage(); // V2.15.0 国际化：按当前语言初始化文本
            ApplyTheme();    // V2.16.2 深色模式：打开瞬间按当前主题上色
            // V2.18.13：弹窗圆角化（已有蓝色横幅标题栏，补标题栏会自动跳过）。
            UiRound.MakeFormRound(this);
            // V2.18.42 屏幕适配：按所在屏工作区等比缩放 + 居中（MakeFormRound 之后调用）。
            UiLayout.FitDialog(this);

            // V2.18.1：切换"结果发送"时联动"超长兜底"的可用性——
            // 该值只在【整件汇总】模式生效（分点位是每个点位立即发，不存在"等凑齐"），
            // 置灰可防现场以为"分点位模式也受这个值控制"而白调。
            cmbResultMode.SelectedIndexChanged += (s, e) => UpdateAggregateIdleEnabled();
            UpdateAggregateIdleEnabled();

            // V3.0.0：高级设置默认收起（必须在 FitDialog 之后——两态坐标要按缩放后的实际值记，
            // 这里记完立刻收起，所以默认打开的窗体只有基础区那一屏高）。
            InitAdvancedSection();
            RememberExpandedBaseline();
            SetAdvancedExpanded(false);
        }

        /// <summary>
        /// V3.0.0：把"高级设置"涉及的全部控件登记成一组（收/展时统一翻 Visible）。
        /// <para><b>清单必须永远是"低频项"</b>：机架/槽位/超时/两个周期/布尔字节偏移/4 个位号;
        /// 条码最大长度在基础区（跟着条码偏移一起看），不要收进来。</para>
        /// <para>新增字段时先判断它属于哪一区：日常要改的进基础区，现场基本固定的才进本清单。</para>
        /// </summary>
        private void InitAdvancedSection()
        {
            _advancedControls = new Control[]
            {
                lblRack, nudRack,
                lblSlot, nudSlot,
                lblTimeout, nudTimeout,
                lblWriteInterval, nudWriteInterval,
                lblHeartbeat, nudHeartbeat,
                lblBoolByteOffset, nudBoolByteOffset,
                lblHbBit, nudHbBit,
                lblMesHbBit, nudMesHbBit,
                lblReadyBit, nudReadyBit,
                lblCompleteBit, nudCompleteBit,
            };
        }

        /// <summary>
        /// V3.0.0：记录"展开态"的实际坐标，并算出"收起态"。
        /// <para><b>为什么必须现在记、不能写死设计常量</b>：调用点是 <c>UiLayout.FitDialog</c> 之后，
        /// 窗体与全部控件已被 <c>Control.Scale</c> 按 0.8~1.25 缩放过；设计器的 424/454/516
        /// 只有 1.0 倍时才对得上，写死会在小屏/大屏上错位。</para>
        /// <para><b>收起态怎么算</b>：提示行紧跟折叠条下方（间距固定 10px，不随缩放——
        /// 它只是视觉留白），按钮行与提示行同量上移（保持原有间距），客户区高度减掉同一段，
        /// 于是"底部留白"两态完全一致。</para>
        /// </summary>
        private void RememberExpandedBaseline()
        {
            _expandedHintTop = lblHint.Top;
            _expandedOkTop = btnOk.Top;
            _expandedCancelTop = btnCancel.Top;
            _expandedClientH = ClientSize.Height;

            int hintTop = lblAdvancedToggle.Bottom + 10;
            int delta = _expandedHintTop - hintTop;
            if (delta <= 0 || delta > _expandedClientH / 2)
            {
                // 布局异常（折叠条把提示行压住/增量离谱）→ 不折叠，宁可"杂"也不能把界面切坏。
                _advancedReady = false;
                return;
            }

            _collapsedHintTop = hintTop;
            _collapsedOkTop = _expandedOkTop - delta;
            _collapsedCancelTop = _expandedCancelTop - delta;
            _collapsedClientH = _expandedClientH - delta;
            _advancedReady = true;
        }

        /// <summary>
        /// V3.0.0：展开/收起【高级设置】。两态坐标来自 <see cref="RememberExpandedBaseline"/>，
        /// 只改可见性/坐标/客户区高度，**不改任何配置值，也不影响 OnOk 收集**（隐藏控件照样读 Value）。
        /// <para>切换后若窗体已显示则重新居中：本窗是无边框模态窗、高度变了但系统不会自动重排位置，
        /// 不居中会"往上长/往下缩"看起来像跳动。</para>
        /// </summary>
        /// <param name="expanded">true=展开（显示全部 21 项）；false=收起（只留基础区）。</param>
        private void SetAdvancedExpanded(bool expanded)
        {
            _advancedExpanded = expanded;
            if (!_advancedReady) return;   // 构造期还没缩放完：只记状态，不重排

            if (_advancedControls != null)
            {
                foreach (var c in _advancedControls)
                {
                    if (c != null && !c.IsDisposed) c.Visible = expanded;
                }
            }

            lblHint.Top = expanded ? _expandedHintTop : _collapsedHintTop;
            btnOk.Top = expanded ? _expandedOkTop : _collapsedOkTop;
            btnCancel.Top = expanded ? _expandedCancelTop : _collapsedCancelTop;

            int targetH = expanded ? _expandedClientH : _collapsedClientH;
            if (ClientSize.Height != targetH)
            {
                // 高度变了 MakeDialogRound 订阅的 Resize 会自动重建圆角 Region（不用手动补）。
                ClientSize = new Size(ClientSize.Width, targetH);
            }

            UpdateAdvancedToggleText();

            if (IsHandleCreated && Visible)
            {
                UiLayout.CenterInWorkingArea(this, UiLayout.WorkingArea(this));
            }
        }

        /// <summary>V3.0.0：折叠条文案（▸=收起可展开、▾=展开可收起）随语言与状态刷新。</summary>
        private void UpdateAdvancedToggleText()
        {
            string title = I18n.T("高级设置（机架/槽位 · 超时与周期 · 布尔位号）",
                "Advanced (rack/slot, timeouts, bool bits)");
            lblAdvancedToggle.Text = (_advancedExpanded ? "▾ " : "▸ ") + title;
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
            nudBoolByteOffset.Value = Clamp(_edits.BoolByteOffset, nudBoolByteOffset);
            nudHbBit.Value = Clamp(_edits.PlcHeartbeatBit, nudHbBit);
            nudMesHbBit.Value = Clamp(_edits.MesHeartbeatBit, nudMesHbBit);
            nudReadyBit.Value = Clamp(_edits.ReadReadyBit, nudReadyBit);
            nudCompleteBit.Value = Clamp(_edits.ReadCompleteBit, nudCompleteBit);
            nudBarcodeOffset.Value = Clamp(_edits.BarcodeOffset, nudBarcodeOffset);
            nudResultOffset.Value = Clamp(_edits.ResultOffset, nudResultOffset);
            nudAggregateIdle.Value = Clamp(_edits.AggregateIdleMs, nudAggregateIdle);
            chkVerboseLog.Checked = _edits.VerboseLog;
            chkClearOnNewPiece.Checked = _edits.ClearOnNewPiece;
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
        ///   - 条码字符容量 1~18（MES 点表 Barcord = String[18]，+2 字节头共 20 字节）；
        ///   - **Barcord 区与 Result 区不得重叠**（V2.18.9：条码区 = 2 头 + N 字符，
        ///     否则后写的 Result 会覆盖 SN 尾部，现场表现为"MES 收到的条码缺位/乱码"）；
        ///   - **Result 4 字节不得超出 DB1 容量**（8432 字节）；
        ///   - 4 个布尔位号必须互不相同（V2.18.7：共享同一字节，重复会互相覆盖）。
        /// 其余偏移合法性交给 NumericUpDown 的区间限制（已限制 ≤8431）。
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
            if (barcodeLen < 1 || barcodeLen > S7SignalCodec.MaxBarcodeChars)
            {
                MessageBox.Show(I18n.T(
                    "条码字符容量必须在 1~18 之间：MES 点表 Barcord 是 String[18]（S7 String，含 2 字节头共 20 字节），\r\n" +
                    "超出的字符写不进 DB1，还会压到后面的 Result 区。",
                    "Barcode capacity must be 1-18 characters: the MES tag list defines Barcord as String[18] " +
                    "(S7 String, 2-byte header included, 20 bytes total). Longer values would run into the Result area."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                nudBarcodeLen.Focus();
                return;
            }

            // V2.18.9：Barcord（String[N] @4204，占 2+N 字节）与 Result（REAL @4224）必须零重叠。
            // 写线程先写条码、再写 Result（200ms 一轮），一旦区间重叠，Result 会盖掉条码尾部，
            // MES 看到的 SN 缺几位/乱码，且谁覆盖谁看时序，极难排查——必须在保存前硬拦。
            int barcodeOffset = (int)nudBarcodeOffset.Value;
            int resultOffset = (int)nudResultOffset.Value;
            int barcodeArea = S7SignalCodec.BarcodeAreaBytes(barcodeLen);
            if (barcodeOffset + barcodeArea > resultOffset)
            {
                MessageBox.Show(I18n.T(
                    "Barcord 与 Result 地址重叠：条码区 = DBB" + barcodeOffset + "~" + (barcodeOffset + barcodeArea - 1)
                    + "（String[" + barcodeLen + "] 含 2 字节头，共 " + barcodeArea + " 字节），Result 起点 = DBB" + resultOffset + "（REAL 占 4 字节）。\r\n" +
                    "两者重叠时 Result 会覆盖条码尾部（MES 收到的 SN 缺位/乱码）。\r\n" +
                    "请把判定偏移改到 " + (barcodeOffset + barcodeArea) + " 之后（现场定稿为 4224）。",
                    "Barcord and Result overlap: barcode area = DBB" + barcodeOffset + "~" + (barcodeOffset + barcodeArea - 1)
                    + " (String[" + barcodeLen + "], " + barcodeArea + " bytes incl. 2-byte header), Result starts at DBB" + resultOffset + " (REAL, 4 bytes).\r\n" +
                    "Result would overwrite the tail of the barcode. Move Result to " + (barcodeOffset + barcodeArea) + " or later (field value: 4224)."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                nudResultOffset.Focus();
                return;
            }
            if (resultOffset + S7SignalCodec.RealTotalBytes > S7SignalCodec.Db1Size)
            {
                MessageBox.Show(I18n.T(
                    "Result 的 REAL 占 4 字节，起点 " + resultOffset + " 会写到 DB1 边界之外（DB1 只有 "
                    + S7SignalCodec.Db1Size + " 字节，偏移 0~" + (S7SignalCodec.Db1Size - 1) + "）。\r\n" +
                    "请把判定偏移改小（现场定稿为 4224）。",
                    "Result occupies 4 bytes (REAL); offset " + resultOffset + " exceeds DB1 (" + S7SignalCodec.Db1Size + " bytes). " +
                    "Please use 4224 (field value)."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                nudResultOffset.Focus();
                return;
            }

            // V2.18.7：4 个布尔共享同一个字节，位号必须互不相同——
            // 若两个信号位号相同，上位机写自己的位就会覆盖 MES 的位（或两个信号互相打架），
            // 现象是"MES 心跳/COMPLETE 时有时无"，极难排查，故在这里硬拦。
            var bitOwners = new System.Collections.Generic.Dictionary<int, string>();
            var bitChecks = new[]
            {
                new { Bit = (int)nudHbBit.Value, Name = "PLC_heartbeat" },
                new { Bit = (int)nudMesHbBit.Value, Name = "MES_heartbeat" },
                new { Bit = (int)nudReadyBit.Value, Name = "Read_ready" },
                new { Bit = (int)nudCompleteBit.Value, Name = "Read_compl(COMPLETE)" }
            };
            foreach (var item in bitChecks)
            {
                if (bitOwners.ContainsKey(item.Bit))
                {
                    MessageBox.Show(I18n.T(
                        "4 个布尔信号必须使用不同的位号（0~7），当前 " + bitOwners[item.Bit] + " 与 "
                        + item.Name + " 都填了位 " + item.Bit + "。\r\n"
                        + "位号重复会导致两个信号互相覆盖（MES 心跳/COMPLETE 时有时无），请改成不同位。",
                        "The four boolean signals must use different bit numbers (0-7). "
                        + bitOwners[item.Bit] + " and " + item.Name + " both use bit " + item.Bit
                        + ". Duplicate bits make the signals overwrite each other; please use different bits."),
                        I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                bitOwners[item.Bit] = item.Name;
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
            _edits.BoolByteOffset = (int)nudBoolByteOffset.Value;
            _edits.PlcHeartbeatBit = (int)nudHbBit.Value;
            _edits.MesHeartbeatBit = (int)nudMesHbBit.Value;
            _edits.ReadReadyBit = (int)nudReadyBit.Value;
            _edits.ReadCompleteBit = (int)nudCompleteBit.Value;
            _edits.BarcodeOffset = (int)nudBarcodeOffset.Value;
            _edits.ResultOffset = (int)nudResultOffset.Value;
            _edits.ResultMode = cmbResultMode.SelectedIndex == 1 ? S7ResultModes.PerStation : S7ResultModes.Aggregate;
            _edits.AggregateIdleMs = (int)nudAggregateIdle.Value;
            _edits.VerboseLog = chkVerboseLog.Checked;
            _edits.ClearOnNewPiece = chkClearOnNewPiece.Checked;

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
            _target.BoolByteOffset = _edits.BoolByteOffset;
            _target.PlcHeartbeatBit = _edits.PlcHeartbeatBit;
            _target.MesHeartbeatBit = _edits.MesHeartbeatBit;
            _target.ReadReadyBit = _edits.ReadReadyBit;
            _target.ReadCompleteBit = _edits.ReadCompleteBit;
            _target.BarcodeOffset = _edits.BarcodeOffset;
            _target.ResultOffset = _edits.ResultOffset;
            _target.ResultMode = _edits.ResultMode;
            _target.AggregateIdleMs = _edits.AggregateIdleMs;
            _target.VerboseLog = _edits.VerboseLog;
            _target.ClearOnNewPiece = _edits.ClearOnNewPiece;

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
            // V3.0.0：原 lblOffsetsTitle（"DB1 地址（已实测：D4200 = DBB4200…）"长句）已改为
            // 三个短小组标题（连接/数据地址/判定），技术解读全部收进各自 ToolTip——
            // 界面只留"这是什么"，不摆"当年为什么这么定"。
            lblGroupConn.Text = I18n.T("连接", "Connection");
            lblGroupData.Text = I18n.T("数据地址", "Data addresses");
            lblGroupResult.Text = I18n.T("判定", "Result");
            lblBoolByteOffset.Text = I18n.T("布尔字节偏移:", "Bool byte off:");
            lblHbBit.Text = I18n.T("PLC心跳位:", "PLC hb bit:");
            lblMesHbBit.Text = I18n.T("MES心跳位:", "MES hb bit:");
            lblReadyBit.Text = I18n.T("Read_ready位:", "Ready bit:");
            lblCompleteBit.Text = I18n.T("COMPLETE位:", "Complete bit:");
            lblBarcodeOffset.Text = I18n.T("条码偏移:", "Barcode off:");
            lblResultOffset.Text = I18n.T("判定偏移:", "Result off:");
            lblResultMode.Text = I18n.T("结果发送:", "Result mode:");
            lblAggregateIdle.Text = I18n.T("超长兜底(ms):", "Safety timeout (ms):");
            chkVerboseLog.Text = I18n.T("详细写入日志（排查用）", "Verbose write log");
            chkClearOnNewPiece.Text = I18n.T("新件清零 DB1 旧值", "Clear DB1 on new piece");
            // 下拉项文案（索引与 LoadFromConfig/OnOk 的 0=Aggregate、1=PerStation 保持一致）
            int modeIdx = cmbResultMode.SelectedIndex;
            cmbResultMode.Items.Clear();
            cmbResultMode.Items.AddRange(new object[]
            {
                I18n.T("整件汇总（一条）", "Aggregate (one)"),
                I18n.T("分点位（每点位一条）", "Per station")
            });
            cmbResultMode.SelectedIndex = modeIdx >= 0 && modeIdx < cmbResultMode.Items.Count ? modeIdx : 0;
            // V3.0.0：说明墙压成一行（完整口径在 ToolTip 里）。一行只回答"写什么格式"。
            lblHint.Text = I18n.T(
                "Barcord = String[18] · Result = REAL 4B 大端 · 布尔按位写（不覆盖 MES 位）",
                "Barcord = String[18] · Result = REAL 4B big-endian · booleans written bit-wise");
            UpdateAdvancedToggleText();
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
        /// 例：Enabled=True, 19.87.6.50 rack0/slot2, DB1, 布尔 DBB4200(.0/.1/.2/.3),
        ///     barcode4204(String[18])/result4224(REAL)
        /// </summary>
        public static string DescribeConfig(S7RelayConfig c)
        {
            if (c == null) return "(空配置)";
            int barcodeChars = S7SignalCodec.NormalizeBarcodeChars(c.BarcodeMaxChars);
            return $"Enabled={c.Enabled}，{c.IpAddress} rack{c.Rack}/slot{c.Slot}，DB{c.DataBlock}，"
                + $"布尔 DBB{c.BoolByteOffset}（PLC心跳.{c.PlcHeartbeatBit}/MES心跳.{c.MesHeartbeatBit}/"
                + $"ready.{c.ReadReadyBit}/complete.{c.ReadCompleteBit}），"
                + $"barcode{c.BarcodeOffset}(String[{barcodeChars}])/result{c.ResultOffset}(REAL)，"
                + $"周期 写{c.WriteIntervalMs}ms/心跳{c.HeartbeatIntervalMs}ms，"
                + $"结果发送={c.ResultMode}(超长兜底{c.AggregateIdleMs}ms)，详细日志={c.VerboseLog}，"
                + $"新件清零={c.ClearOnNewPiece}";
        }
    }
}
