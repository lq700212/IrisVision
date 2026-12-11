using System;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// 轻量单行文本输入弹窗（V2.18.54 新增）。
    ///
    /// 【为什么单独做一个】
    ///   工程里此前没有通用输入框：手动补录序列号走 <see cref="SerialInputForm"/>（专用），
    ///   型号维护走 <see cref="ModelIndexEditForm"/>（整表弹窗）。而"在窗口/点位配置里顺手新建
    ///   一个产品型号"只需要输入一个名字，为此弹整张型号表太重、又不能让用户跑去设置页。
    ///   故抽出这个通用小窗：外观对齐 SerialInputForm（蓝色横幅 + 白面板 + 蓝主按钮），
    ///   只负责"输入 + 校验 + 回传"，业务校验规则由调用方以委托传入（见 <c>validate</c> 参数）。
    ///
    /// 【为什么不把校验写死在这里】
    ///   不同调用点的规则不同（型号名要查重、不能超过 PLC 型号区长度；以后若用于输入别的东西
    ///   规则又不一样）。窗体只做"非空由校验器决定 + 报错留在窗内"，调用方传一个
    ///   <c>Func&lt;string, string&gt;</c>（返回 null/空 = 通过，返回文案 = 不通过的原因），
    ///   这样新增用途不需要改本类。
    ///
    /// 【布局】
    ///   ┌──────────────────────────────────────────┐
    ///   │▓ 蓝色横幅（banner，白字居中）          ▓│
    ///   ├──────────────────────────────────────────┤
    ///   │ 型号名称: [txtValue 输入框]              │
    ///   │ 提示文字（lblHint，灰色小字，可两行）    │
    ///   │ [btnCancel 取 消]        [btnOk 确 定]   │
    ///   └──────────────────────────────────────────┘
    /// </summary>
    public partial class TextInputForm : Form
    {
        /// <summary>
        /// 用户最终输入的内容（已 Trim）。只有 <see cref="Form.ShowDialog"/> 返回
        /// <see cref="DialogResult.OK"/> 时才有意义——取消/关窗时恒为空串。
        /// </summary>
        public string Value { get; private set; } = "";

        /// <summary>
        /// 业务校验器：入参是用户输入（已 Trim），返回 null/空串表示通过，
        /// 返回非空文案表示不通过（该文案会以 MessageBox 弹给用户，窗体保持打开）。
        /// 传 null 等价于"只要求非空"（本类兜底拦空）。
        /// </summary>
        private readonly Func<string, string> _validate;

        /// <summary>
        /// 创建单行输入弹窗。
        /// </summary>
        /// <param name="banner">横幅与窗体标题文字（如"新建产品型号"）。</param>
        /// <param name="label">输入框左侧的标签文字（如"型号名称:"）。</param>
        /// <param name="initial">输入框预填值（null/空 = 空白）。</param>
        /// <param name="hint">输入框下方的灰色提示（可两行；null/空 = 不显示）。</param>
        /// <param name="validate">
        /// 业务校验器，见 <see cref="_validate"/>。为 null 时只拦"空输入"。
        /// </param>
        public TextInputForm(string banner, string label, string initial, string hint,
            Func<string, string> validate = null)
        {
            InitializeComponent();

            // V2.16.5 品牌图标：标题栏/任务栏统一取 exe 内嵌主图标（设计时返回 null）。
            var appIcon = AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            // 文案全部由调用方决定（本类不写死业务名词，方便复用到其它输入场景）。
            lblBanner.Text = banner ?? "";
            Text = banner ?? "";
            lblLabel.Text = label ?? "";
            lblHint.Text = hint ?? "";
            lblHint.Visible = !string.IsNullOrWhiteSpace(hint);
            _validate = validate;

            // 预填 + 全选 + 聚焦：直接打字即覆盖旧值（与 SerialInputForm 同款手感）。
            txtValue.Text = initial ?? "";
            txtValue.SelectAll();
            txtValue.Focus();

            // 回车=确定 / Esc=取消（Designer 里 btnCancel 已设 DialogResult.Cancel）。
            AcceptButton = btnOk;
            CancelButton = btnCancel;
            btnOk.Click += (s, e) => OnConfirm();

            // 主题/圆角/屏幕适配：顺序与工程其它弹窗一致（先上色，再补标题栏，最后算缩放）。
            ApplyTheme();
            UiRound.MakeFormRound(this);
            UiLayout.FitDialog(this);
        }

        /// <summary>
        /// 【确定】：先过业务校验器，通过才回传并关闭；不通过弹提示、撤销默认 OK 留在窗体。
        /// <para>为什么要显式写 <c>DialogResult = DialogResult.None</c>：WinForms 在
        /// <c>AcceptButton</c> 被点击时会按按钮的 DialogResult 关窗，必须当场改回 None 才能留住。</para>
        /// </summary>
        private void OnConfirm()
        {
            string value = (txtValue.Text ?? "").Trim();

            // 兜底：没有校验器时至少拦住空输入（避免调用方拿到空串还当成功）。
            string error = _validate != null
                ? _validate(value)
                : (value.Length == 0 ? I18n.T("内容不能为空。", "Value cannot be empty.") : null);

            if (!string.IsNullOrEmpty(error))
            {
                MessageBox.Show(this, error, I18n.T("提示", "Notice"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;   // 撤销默认 OK，窗体保持打开
                txtValue.Focus();
                txtValue.SelectAll();
                return;
            }

            Value = value;
            DialogResult = DialogResult.OK;
        }

        /// <summary>
        /// 主题上色（V2.16.2 深色模式）：打开瞬间按当前主题全量上色。
        /// 模态期间主界面点不到主题按钮，无需订阅 ThemeChanged。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);
        }
    }
}
