using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Views
{
    /// <summary>
    /// MainForm 的 Visual Studio 窗体设计器分部文件（自动生成风格，可手动维护）。
    /// 把"静态、固定数量"的控件（标题栏信息字段、产品型号下拉、登录按钮、
    /// PLC 状态灯、底部状态栏、窗口矩阵容器）放进设计器，便于可视化拖拽排布；
    /// 运行时才确定的"动态控件"（每台相机一个状态灯、窗口矩阵里的 CameraDisplayControl）
    /// 仍在 MainForm.cs 中生成，不放进这里。
    /// 【重要】整体顺序请参考 MainForm.cs 类注释里的 ASCII 布局图。
    ///   ┌──────────────────────────────────────────────────────────────┐
    ///   │ _appTitleBar（V2.18.64，Dock=Top，库内 KxTitleBar，44px）      │
    ///   │   [图标] 光阑视界            [登录▣][设置⚙]   ─  □  ✕        │
    ///   ├──────────────────────────────────────────────────────────────┤
    ///   │ pnlTitleBar（Dock=Top，48px，业务条）                          │
    ///   │ 产品型号:[cmbModel▾] 序列号:[lblSerialTitle][lblSerial·只读框]    │
    ///   │   [btnManualSerial人工补录] | 总数:[lblTotal] OK:[lblOk]      │
    ///   │   NG:[lblNg] | [btnSettlePiece结算本件]                          │
    ///   │   （btnLogin/btnAbout 已移出本行、改自绘标题栏的图标按钮；        │
    ///   │    btnAbout 下拉内容不变：系统配置/软件调试/语言/主题/数据报表/授权）│
    ///   │    V2.18.24 换 Controls\DropdownMenu 圆角卡片菜单，见该类头注释）  │
    ///   │          ●[lblPlcStatus] ●[lblScannerStatus] ●[相机灯]        │
    ///   ├──────────────────────────────────────────────────────────────┤
    ///   │  pnlWindowScroll（AutoScroll=true，行多超高时出竖直滚动条）       │
    ///   │            └─ gridCameraWindows（TableLayoutPanel 等分）        │
    ///   ├──────────────────────────────────────────────────────────────┤
    ///   │ lblStatus（状态文本，左下角）                                      │
    ///   └──────────────────────────────────────────────────────────────┘
    /// 说明：
    ///   - 标题栏面板 pnlTitleBar：Dock=Top，FixedHeight=48；内部字段用绝对坐标，
    ///     运行时由 MainForm.InitTitleBarRuntime/RelayoutTitleBar 按"显示开关"紧凑重排。
    ///   - 产品型号（cmbModel，V2.8 可选下拉）：候选恒预置 U171-A/Z121-A/Z121-B/Z121-C（配置候选去重合并），
    ///     操作员在标题栏直接下拉切换当前生产型号，切换即生效（重建协调器按新型号查相机映射表 +
    ///     写盘持久化），与系统配置窗体 PLC 区"产品型号"是同一个值。
    ///   - lblProductPrefix 的文案与各信息字段的 Visible 由 Display 配置控制（运行时设置）。
    ///   - 连接状态灯：PLC 灯在 Designer 中先 Add（Dock.Right 先加的靠左），扫码枪状态灯
    ///     紧跟其后（第 2 位，位于 PLC 右侧），相机动灯随后由 MainForm.cs 正序循环 Add（靠右）
    ///     ——相机1..相机N 依次排在扫码枪灯右侧（V1.7.1 起：相机1 在相机2 左边，相机3 继续往右）。
    ///   - gridCameraWindows 只做容器，行列数量、百分比分格、窗口填充全部由
    ///     MainForm.BuildWindowGrid 运行时重建，保证改 Rows/Columns 配置即可生效。
    /// </summary>
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;

        /// <summary>清理正在使用的资源。</summary>
        /// <param name="disposing">为 true 时释放托管资源（含 COM 等）；为 false 时只释放非托管资源。</param>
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
            // 组件容器（ToolTip 等挂这里，随窗体自动释放）。
            this.components = new System.ComponentModel.Container();
            this.pnlTitleBar = new System.Windows.Forms.Panel();
            this.lblPlcStatus = new System.Windows.Forms.Label();
            this.lblScannerStatus = new System.Windows.Forms.Label();
            this.lblCamPlaceholder = new System.Windows.Forms.Label();
            this.btnLogin = new Kaleidoscope.UI.WinForms.KxIconButton();
            this.btnAbout = new Kaleidoscope.UI.WinForms.KxIconButton();
            this._appTitleBar = new Kaleidoscope.UI.WinForms.KxTitleBar();
            this.btnSettlePiece = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.btnManualSerial = new Kaleidoscope.UI.WinForms.KxPillButton();
            this.lblSep2 = new System.Windows.Forms.Label();
            this.lblNg = new Kaleidoscope.UI.WinForms.KxPillLabel();
            this.lblOk = new Kaleidoscope.UI.WinForms.KxPillLabel();
            this.lblTotal = new Kaleidoscope.UI.WinForms.KxPillLabel();
            this.lblSep1 = new System.Windows.Forms.Label();
            this.lblSerial = new Kaleidoscope.UI.WinForms.KxPillDisplay();
            this.lblSerialTitle = new System.Windows.Forms.Label();
            this.cmbModel = new Kaleidoscope.UI.WinForms.KxPillComboBox();
            this.lblProductPrefix = new System.Windows.Forms.Label();
            this.pnlStatusBar = new System.Windows.Forms.Panel();
            this.lblStatus = new System.Windows.Forms.Label();
            this.gridCameraWindows = new System.Windows.Forms.TableLayoutPanel();
            this.pnlWindowScroll = new System.Windows.Forms.Panel();
            this.pnlTitleBar.SuspendLayout();
            this.pnlStatusBar.SuspendLayout();
            this.pnlWindowScroll.SuspendLayout();
            this.SuspendLayout();
            // 
            // pnlTitleBar
            // 
            this.pnlTitleBar.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(235)))), ((int)(((byte)(242)))), ((int)(((byte)(250)))));
            this.pnlTitleBar.Controls.Add(this.lblPlcStatus);
            // 扫码枪状态灯（V1.12.6）：紧跟 PLC 灯 Add（Dock.Right 先 Add 靠左）→ 位于 PLC 右侧、
            // 相机灯左侧；运行时相机灯最后 Add 排最右。未连接红色/已连接绿色由
            // MainForm.RefreshScannerStatus 订阅每台扫码枪的 ConnectionChanged 聚合刷新。
            this.pnlTitleBar.Controls.Add(this.lblScannerStatus);
            // 相机灯占位（灰色提示）：真实相机灯是运行时代码按相机台数动态生成的，
            // 设计器里看不到，所以用这个占位 Label 提醒"这里是相机灯区域"；
            // 运行时 InitTitleBarRuntime 生成真灯后会把占位隐藏（隐藏控件不占 Dock 空间）。
            this.pnlTitleBar.Controls.Add(this.lblCamPlaceholder);
            // 【V2.18.64】btnLogin / btnAbout 不再放在业务条上——它们已改为图标按钮，
            // 运行时由 MainForm.InitAppTitleBar() 加进顶部自绘标题栏的 HostArea
            // （系统三钮左侧），见该方法注释。设计器里不 Add 是为了不让它们
            // 出现在业务条坐标里（否则运行时会先闪一下再被搬走）。
            this.pnlTitleBar.Controls.Add(this.btnSettlePiece);
            this.pnlTitleBar.Controls.Add(this.lblSep2);
            this.pnlTitleBar.Controls.Add(this.lblNg);
            this.pnlTitleBar.Controls.Add(this.lblOk);
            this.pnlTitleBar.Controls.Add(this.lblTotal);
            this.pnlTitleBar.Controls.Add(this.lblSep1);
            this.pnlTitleBar.Controls.Add(this.lblSerialTitle);
            this.pnlTitleBar.Controls.Add(this.lblSerial);
            this.pnlTitleBar.Controls.Add(this.btnManualSerial);
            this.pnlTitleBar.Controls.Add(this.cmbModel);
            this.pnlTitleBar.Controls.Add(this.lblProductPrefix);
            this.pnlTitleBar.Dock = System.Windows.Forms.DockStyle.Top;
            this.pnlTitleBar.Location = new System.Drawing.Point(0, 0);
            this.pnlTitleBar.Name = "pnlTitleBar";
            this.pnlTitleBar.Padding = new System.Windows.Forms.Padding(12, 0, 12, 0);
            this.pnlTitleBar.Size = new System.Drawing.Size(1400, 48);
            this.pnlTitleBar.TabIndex = 0;
            // 
            // lblPlcStatus
            // PLC 连接状态灯（V1.12.11 起三态）：绿=主站已连入、黄=监听就绪等待主站、红=监听失败，
            // 颜色由 MainForm.UpdatePlcStatus 在构造时立即上色（设计器不设灰色，避免任何"灰占位"）。
            this.lblPlcStatus.Dock = System.Windows.Forms.DockStyle.Right;
            this.lblPlcStatus.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.lblPlcStatus.Location = new System.Drawing.Point(1292, 0);
            this.lblPlcStatus.Name = "lblPlcStatus";
            this.lblPlcStatus.Size = new System.Drawing.Size(96, 48);
            this.lblPlcStatus.TabIndex = 10;
            this.lblPlcStatus.Text = "● PLC";
            this.lblPlcStatus.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // lblScannerStatus
            // 
            // 扫码枪连接状态灯（V1.12.6）：样式与 PLC/相机灯完全一致——"● 扫码枪"圆点灯，
            // 位于标题栏右上 PLC 灯右侧。Dock.Right 布局"先 Add 的靠左"：本控件在 Controls.Add
            // 顺序里紧跟 lblPlcStatus（第 2 位），运行时相机灯最后 Add 排最右，故顺序为
            // ●PLC | ●扫码枪 | ●相机N。颜色由 MainForm.RefreshScannerStatus 聚合刷新（绿=全部
            // 启用已连接、红=任一未连接；V2.15.11 起无任何启用扫码枪时隐藏本灯，设计器不设灰色）。
            this.lblScannerStatus.Dock = System.Windows.Forms.DockStyle.Right;
            this.lblScannerStatus.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.lblScannerStatus.Location = new System.Drawing.Point(1292, 0);
            this.lblScannerStatus.Name = "lblScannerStatus";
            this.lblScannerStatus.Size = new System.Drawing.Size(96, 48);
            this.lblScannerStatus.TabIndex = 14;
            this.lblScannerStatus.Text = "● 扫码枪";
            this.lblScannerStatus.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // lblCamPlaceholder
            // 相机连接状态灯的"设计器占位"（Dock=Right、96px）：仅用于在 VS 设计器里提示这块区域，
            // 运行时被隐藏，不参与实际布局。
            //
            this.lblCamPlaceholder.Dock = System.Windows.Forms.DockStyle.Right;
            this.lblCamPlaceholder.Font = new System.Drawing.Font("微软雅黑", 10F, System.Drawing.FontStyle.Bold);
            this.lblCamPlaceholder.Location = new System.Drawing.Point(1392, 0);
            this.lblCamPlaceholder.Name = "lblCamPlaceholder";
            this.lblCamPlaceholder.Size = new System.Drawing.Size(96, 48);
            this.lblCamPlaceholder.TabIndex = 13;
            this.lblCamPlaceholder.Text = "● 相机（运行时生成）";
            this.lblCamPlaceholder.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            // 
            // btnLogin
            // 登录/账号图标按钮（V2.18.64 由 88×30 文字胶囊改为 28×28 圆形图标按钮）：
            // 图标=人像（KxIconGlyph.User），点击动效=Nod（轻轻点头，账号类入口的克制动效，
            // 与 WPF 版 KxIconButton 同语义）。位置由 KxTitleBar.HostArea 摆在
            // 顶部标题栏【设置】左侧、系统三钮之前（见 MainForm.InitAppTitleBar）。
            // 未登录=纯人像；已登录=人像与右侧等级文字同色（橙/蓝/灰），账号名与角色走 ToolTip。
            // V2.18.67 起不再画右下角绿色小圆点（BadgeVisible 能力留在库里、本宿主不用）。
            this.btnLogin.BackColor = System.Drawing.Color.Transparent;
            this.btnLogin.Glyph = Kaleidoscope.UI.WinForms.KxIconGlyph.User;
            this.btnLogin.ClickMotion = Kaleidoscope.UI.WinForms.KxIconMotion.Nod;
            this.btnLogin.Location = new System.Drawing.Point(0, 0);
            this.btnLogin.Name = "btnLogin";
            this.btnLogin.Size = new System.Drawing.Size(28, 28);
            this.btnLogin.TabIndex = 9;
            this.btnLogin.Text = "登录";
            // 
            // btnAbout
            // 设置图标按钮（V2.18.64 由 88×30 文字胶囊改为 28×28 圆形图标按钮）：
            // 图标=齿轮（KxIconGlyph.Gear），点击动效=Spin（转一圈 = "打开设置面板"，
            // 与 WPF 版 KxIconButton 同语义）。点击弹 Controls\DropdownMenu 圆角卡片：
            // 系统配置 / 软件调试（仅开发者）/ 语言 / 主题 / 数据报表 / 软件授权。
            this.btnAbout.BackColor = System.Drawing.Color.Transparent;
            this.btnAbout.Glyph = Kaleidoscope.UI.WinForms.KxIconGlyph.Gear;
            this.btnAbout.ClickMotion = Kaleidoscope.UI.WinForms.KxIconMotion.Spin;
            this.btnAbout.Location = new System.Drawing.Point(0, 0);
            this.btnAbout.Name = "btnAbout";
            this.btnAbout.Size = new System.Drawing.Size(28, 28);
            this.btnAbout.TabIndex = 10;
            this.btnAbout.Text = "设置";
            // 
            // btnSettlePiece
            // 结算本件按钮（V2.18.12）：从【选项】下拉移到标题栏常驻——现场测试常只拍几个点位
            // 就要把结果传给 MES，这是高频操作，藏在菜单里太绕。点击立即按已检测点位结算，
            // 不弹确认/结果对话框（结果只进左下状态栏 + 日志，见 MainForm.SettleCurrentPiece）。
            // 蓝底白字 88×30 与登录/设置按钮同款；运行期位置由 RelayoutTitleBar 重排（顺序：
            // 分隔线 → 结算本件 → 登录 → 设置）。
            // 
            this.btnSettlePiece.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnSettlePiece.FlatAppearance.BorderSize = 0;
            this.btnSettlePiece.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnSettlePiece.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.btnSettlePiece.ForeColor = System.Drawing.Color.White;
            this.btnSettlePiece.Location = new System.Drawing.Point(757, 9);
            this.btnSettlePiece.Name = "btnSettlePiece";
            this.btnSettlePiece.Size = new System.Drawing.Size(88, 30);
            this.btnSettlePiece.TabIndex = 26;
            this.btnSettlePiece.Text = "结算本件";
            this.btnSettlePiece.UseVisualStyleBackColor = false;
            // 
            // lblSep2
            // 
            this.lblSep2.AutoSize = true;
            this.lblSep2.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblSep2.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblSep2.Location = new System.Drawing.Point(722, 12);
            this.lblSep2.Name = "lblSep2";
            this.lblSep2.Size = new System.Drawing.Size(14, 19);
            this.lblSep2.TabIndex = 8;
            this.lblSep2.Text = "|";
            // 
            // lblNg
            // 
            this.lblNg.AutoSize = true;
            this.lblNg.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblNg.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(229)))), ((int)(((byte)(72)))), ((int)(((byte)(77)))));
            this.lblNg.Location = new System.Drawing.Point(650, 12);
            this.lblNg.Name = "lblNg";
            this.lblNg.Size = new System.Drawing.Size(50, 19);
            this.lblNg.TabIndex = 7;
            this.lblNg.Text = "NG: 0";
            // 
            // lblOk
            // 
            this.lblOk.AutoSize = true;
            this.lblOk.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblOk.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(46)))), ((int)(((byte)(158)))), ((int)(((byte)(107)))));
            this.lblOk.Location = new System.Drawing.Point(576, 12);
            this.lblOk.Name = "lblOk";
            this.lblOk.Size = new System.Drawing.Size(48, 19);
            this.lblOk.TabIndex = 6;
            this.lblOk.Text = "OK: 0";
            // 
            // lblTotal
            // 
            this.lblTotal.AutoSize = true;
            this.lblTotal.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblTotal.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblTotal.Location = new System.Drawing.Point(490, 12);
            this.lblTotal.Name = "lblTotal";
            this.lblTotal.Size = new System.Drawing.Size(56, 19);
            this.lblTotal.TabIndex = 5;
            this.lblTotal.Text = "总数: 0";
            // 
            // lblSep1
            // 
            this.lblSep1.AutoSize = true;
            this.lblSep1.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblSep1.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblSep1.Location = new System.Drawing.Point(455, 12);
            this.lblSep1.Name = "lblSep1";
            this.lblSep1.Size = new System.Drawing.Size(14, 19);
            this.lblSep1.TabIndex = 4;
            this.lblSep1.Text = "|";
            // 
            // lblSerialTitle
            // 序列号标题：独立于显示框，作为"序列号:"框的标题文字显示在框外（左侧）。
            // 与其它信息标签同字号同色，垂直居中位置由 RelayoutTitleBar 统一计算。
            //
            this.lblSerialTitle.AutoSize = true;
            this.lblSerialTitle.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblSerialTitle.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblSerialTitle.Location = new System.Drawing.Point(252, 12);
            this.lblSerialTitle.Name = "lblSerialTitle";
            this.lblSerialTitle.Size = new System.Drawing.Size(61, 19);
            this.lblSerialTitle.TabIndex = 24;
            this.lblSerialTitle.Text = "序列号:";
            //
            // lblSerial
            // 序列号显示框（V2.18.13 由 Label 换成库内自绘只读展示框 KxPillDisplay）。
            // 【为什么必须换】Label 的 FixedSingle 边框是**系统绘制**的，Region 裁不动——
            // 实测（2026-12-03 PoC + IrisVision 改造实拍）裁完边框线仍是直角，
            // 与"胶囊按钮"观感不统一。要圆角必须自绘外壳（库控件）。
            // 【为什么用只读展示框而不是输入框】SN 框是只读的（V2.14.7 起由 TextBox 换回
            // Label 形态，不可编辑不可聚焦）；扫码枪收码（OnSerialScanned）自动覆盖文本，
            // 手动补录用右侧【人工补录】按钮弹 SerialInputForm 录入。
            // KxPillDisplay = 自绘圆角外壳 + 单行文字 + 不可编辑/不可聚焦/不进 Tab 序列，
            // 与原 Label 的交互语义完全一致（交互接线见 MainForm.SetupSerialEditor）。
            //
            this.lblSerial.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblSerial.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblSerial.Location = new System.Drawing.Point(341, 12);
            this.lblSerial.Name = "lblSerial";
            this.lblSerial.Size = new System.Drawing.Size(220, 26);
            this.lblSerial.TabIndex = 3;
            this.lblSerial.Text = "";
            this.lblSerial.BackColor = System.Drawing.Color.White;
            this.lblSerial.DisplayTextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.lblSerial.PillShape = Kaleidoscope.UI.WinForms.KxPillShape.Capsule;
            // 
            // btnManualSerial
            // 人工补录按钮（V2.14.6）：位于序列号框右侧，点击弹 SerialInputForm 手动录入/修改
            // 序列号（V2.14.7 起为手动录 SN 的唯一入口，双击序列号框已取消）。
            // 风格参考 btnLogin（蓝底白字、Flat 无边框），
            // 高度 30 与登录按钮一致，RelayoutTitleBar 里与同行控件垂直居中排布。
            // 交互接线见 MainForm.SetupSerialEditor（构造时一次）。
            //
            this.btnManualSerial.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(152)))), ((int)(((byte)(219)))));
            this.btnManualSerial.FlatAppearance.BorderSize = 0;
            this.btnManualSerial.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnManualSerial.Font = new System.Drawing.Font("微软雅黑", 9F);
            this.btnManualSerial.ForeColor = System.Drawing.Color.White;
            this.btnManualSerial.Location = new System.Drawing.Point(471, 9);
            this.btnManualSerial.Name = "btnManualSerial";
            this.btnManualSerial.Size = new System.Drawing.Size(88, 30);
            this.btnManualSerial.TabIndex = 25;
            this.btnManualSerial.Text = "人工补录";
            this.btnManualSerial.UseVisualStyleBackColor = false;
            // 
            // lblProductPrefix
            // 
            this.lblProductPrefix.AutoSize = true;
            this.lblProductPrefix.Font = new System.Drawing.Font("微软雅黑", 11F, System.Drawing.FontStyle.Bold);
            this.lblProductPrefix.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblProductPrefix.Location = new System.Drawing.Point(12, 12);
            this.lblProductPrefix.Name = "lblProductPrefix";
            this.lblProductPrefix.Size = new System.Drawing.Size(73, 19);
            this.lblProductPrefix.TabIndex = 1;
            this.lblProductPrefix.Text = "产品型号:";
            // 
            // cmbModel
            // 
            // 产品型号下拉（V2.8）：操作员在标题栏直接选当前生产型号，切换即生效（重建协调器
            // 按新型号查相机映射表切程序 + 写盘持久化）。候选初始在 InitModelCombo 运行时填充，
            // 来源 = 配置 ProductModels（唯一权威是"产品型号配置…"弹窗维护的映射表；
            // V2.18.49 起不再恒并入预置型号，删除的型号不会残留），
            // DropDownList 只能从清单选。
            // 运行坐标由 RelayoutTitleBar 按标题栏整行重排，这里只是设计器初始参照。
            this.cmbModel.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbModel.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.cmbModel.Location = new System.Drawing.Point(136, 10);
            this.cmbModel.Name = "cmbModel";
            this.cmbModel.Size = new System.Drawing.Size(110, 28);
            this.cmbModel.TabIndex = 24;
            this.cmbModel.BackColor = System.Drawing.Color.White;
            // 
            // pnlStatusBar
            // 
            this.pnlStatusBar.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(235)))), ((int)(((byte)(242)))), ((int)(((byte)(250)))));
            this.pnlStatusBar.Controls.Add(this.lblStatus);
            this.pnlStatusBar.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.pnlStatusBar.Location = new System.Drawing.Point(0, 766);
            this.pnlStatusBar.Name = "pnlStatusBar";
            this.pnlStatusBar.Size = new System.Drawing.Size(1400, 54);
            this.pnlStatusBar.TabIndex = 11;
            // 
            // lblStatus
            // 
            this.lblStatus.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.lblStatus.AutoSize = true;
            this.lblStatus.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.lblStatus.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(52)))), ((int)(((byte)(73)))), ((int)(((byte)(94)))));
            this.lblStatus.Location = new System.Drawing.Point(14, 15);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(88, 20);
            this.lblStatus.TabIndex = 0;
            this.lblStatus.Text = "正在初始化...";
            // 
            // gridCameraWindows
            // 
            this.gridCameraWindows.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(240)))), ((int)(((byte)(245)))), ((int)(((byte)(250)))));
            this.gridCameraWindows.ColumnCount = 1;
            this.gridCameraWindows.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 20F));
            this.gridCameraWindows.Dock = System.Windows.Forms.DockStyle.Fill;
            this.gridCameraWindows.Location = new System.Drawing.Point(0, 48);
            this.gridCameraWindows.Name = "gridCameraWindows";
            this.gridCameraWindows.Padding = new System.Windows.Forms.Padding(6);
            this.gridCameraWindows.RowCount = 1;
            this.gridCameraWindows.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 20F));
            this.gridCameraWindows.Size = new System.Drawing.Size(1400, 718);
            this.gridCameraWindows.TabIndex = 12;
            // 
            // pnlWindowScroll
            // 
            // 窗口矩阵的滚动宿主（V2.14）：包裹 gridCameraWindows。
            // AutoScroll=true：行数多、矩阵超高放不下时，由本面板自动出竖直滚动条（右侧滑块），
            // 滚轮/滑块翻看；标题栏（Top）与状态栏（Bottom）挂在窗体上、不在本面板内，不随滚动。
            // "铺满 / 滚动"两种形态由 MainForm.BuildWindowGrid → ApplyGridScrollLayout 运行切换：
            //   铺满 = grid.Dock=Fill（行少，窗口尽量大占满本区域）；滚动 = grid.Dock=Top + 定高。
            // 底色与 grid 同浅蓝，滚动露出空隙时视觉连续。
            this.pnlWindowScroll.AutoScroll = true;
            this.pnlWindowScroll.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(240)))), ((int)(((byte)(245)))), ((int)(((byte)(250)))));
            this.pnlWindowScroll.Controls.Add(this.gridCameraWindows);
            this.pnlWindowScroll.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pnlWindowScroll.Location = new System.Drawing.Point(0, 48);
            this.pnlWindowScroll.Name = "pnlWindowScroll";
            this.pnlWindowScroll.Size = new System.Drawing.Size(1400, 718);
            this.pnlWindowScroll.TabIndex = 13;
            // 
            // MainForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 19F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(240)))), ((int)(((byte)(245)))), ((int)(((byte)(250)))));
            // 客户区高度 = 业务区 820 + 顶部自绘标题栏高度（无边框窗客户区 = 整个窗口）：
            // V2.18.64 标题栏 40 → ClientSize 860；V2.18.65 标题栏 40 → 44（库默认值），
            // 给放大到 34px 的【登录】【设置】图标按钮留出上下各 5px 呼吸空间
            // （40 高时只剩 3px，圆几乎顶满整条）→ ClientSize 864，业务区仍是 820px。
            this.ClientSize = new System.Drawing.Size(1400, 864);
            this.Controls.Add(this._appTitleBar);
            this.Controls.Add(this.pnlWindowScroll);
            this.Controls.Add(this.pnlStatusBar);
            this.Controls.Add(this.pnlTitleBar);
            this.Font = new System.Drawing.Font("微软雅黑", 10F);
            this.Name = "MainForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            // V2.18.64 无边框 + 全自绘标题栏（用户要求"删掉原生菜单栏，改为自己定制的菜单栏"）：
            //   - FormBorderStyle=None：系统标题栏/边框整条去掉，左上角图标+软件名、右上角
            //     最小化/全屏/关闭三钮全部由 _appTitleBar（库内 KxTitleBar）自绘；
            //   - MaximizeBox=false：**必须关**——无边框窗体一旦走系统最大化
            //     （WindowState.Maximized / Win+Up / Aero Snap），会盖住任务栏、把自绘标题栏
            //     顶出屏幕（AGENTS 屏幕适配红线）。本程序的"全屏/还原"由 MainForm 自己
            //     用 Bounds=工作区 接管（ToggleMaximize），按钮画在自己标题栏上；
            //   - MinimizeBox=true：最小化仍走 WindowState.Minimized（无边框下正常，任务栏可见）；
            //   - 边缘拖拽缩放依旧由 MainForm.WndProc 拦掉（无边框本来也没有热区，双保险）。
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.WindowState = System.Windows.Forms.FormWindowState.Normal;
            // V2.16.5 品牌更名：设计器初始标题（运行时 ApplyLanguage 按语言重设为"光阑视界"/"IrisVision"）。
            this.Text = "光阑视界";
            // 
            // _appTitleBar（V2.18.64 顶部自绘标题栏）
            // 布局： [图标] 光阑视界            [登录icon][设置icon]  ─  □  ✕
            // 只在构造时设"Dock/高度/系统三钮"这些静态项；图标图、标题文案、配色、
            // 宿主两个图标按钮、最大化策略全部由 MainForm.InitAppTitleBar() 运行时装配
            // （那里能拿到 AppTheme / I18n / AppIcon 与窗体自己的状态字段）。
            this._appTitleBar.AutoHeight = true;
            this._appTitleBar.BarHeight = 44;   // V2.18.65：库默认值，容纳 34px 图标按钮
            this._appTitleBar.Dock = System.Windows.Forms.DockStyle.Top;
            this._appTitleBar.Name = "appTitleBar";
            this._appTitleBar.ShowSystemButtons = true;
            this._appTitleBar.ShowMinimizeButton = true;
            this._appTitleBar.ShowMaximizeButton = true;
            this._appTitleBar.ShowCloseButton = true;
            this._appTitleBar.Size = new System.Drawing.Size(1400, 44);
            this._appTitleBar.TabIndex = 0;
            this._appTitleBar.Title = "光阑视界";
            // SendToBack：Dock 布局按 z-order 从后往前处理，index 最小的最后扣边 = 排在最上方；
            // 这样业务条 pnlTitleBar 会稳稳落在自绘标题栏下面（与 KxDialogChrome 同口径）。
            this._appTitleBar.SendToBack();
            this.pnlTitleBar.ResumeLayout(false);
            this.pnlTitleBar.PerformLayout();
            this.pnlStatusBar.ResumeLayout(false);
            this.pnlStatusBar.PerformLayout();
            this.pnlWindowScroll.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        // 以下为设计器声明的字段（可视化拖拽所需）。命名遵循匈牙利前缀规范：
        // pnl=Panel / lbl=Label / cmb=ComboBox / btn=Button / grid=TableLayoutPanel。
        private Panel pnlTitleBar;
        private Label lblProductPrefix;
        /// <summary>产品型号下拉（V2.18.13：库内自绘 KxPillComboBox，圆角外壳 + 自绘箭头；
        /// 原生 ComboBox 的系统边框与箭头裁不圆，故换成自绘控件）。</summary>
        private Kaleidoscope.UI.WinForms.KxPillComboBox cmbModel;
        private Label lblSerialTitle;
        /// <summary>序列号只读展示框（V2.18.13：库内自绘 KxPillDisplay，圆角外壳；
        /// 原为 Label，其 FixedSingle 系统边框裁不圆，故换成自绘控件）。</summary>
        private Kaleidoscope.UI.WinForms.KxPillDisplay lblSerial;
        private Kaleidoscope.UI.WinForms.KxPillButton btnManualSerial;   // 人工补录按钮（V2.14.6）：序列号框右侧，点击弹 SerialInputForm
        private Label lblSep1;
        private Label lblTotal;
        private Label lblOk;
        private Label lblNg;
        private Label lblSep2;
        private Kaleidoscope.UI.WinForms.KxIconButton btnLogin;   // 登录/账号图标按钮（V2.18.64：88×30 文字胶囊 → 28×28 圆形图标）；未登录=人像，已登录=人像与等级文字同色（V2.18.67 起无右下绿点）
        private Kaleidoscope.UI.WinForms.KxIconButton btnAbout;   // 设置图标按钮（V2.18.64：88×30 文字胶囊 → 28×28 圆形图标）；齿轮 + Spin 动效，点击弹下拉
        private Kaleidoscope.UI.WinForms.KxTitleBar _appTitleBar;  // 顶部自绘标题栏（V2.18.64）：图标+软件名+两个图标按钮+系统三钮
        private Kaleidoscope.UI.WinForms.KxPillButton btnSettlePiece;   // 结算本件按钮（V2.18.12）：从选项下拉移出常驻，高频测试用
        private Label lblPlcStatus;
        private Label lblScannerStatus;
        private Label lblCamPlaceholder;
        private Panel pnlStatusBar;
        private Label lblStatus;
        private Panel pnlWindowScroll;   // 窗口矩阵滚动宿主（V2.14，AutoScroll=true，行多出滚动条）
        private TableLayoutPanel gridCameraWindows;
    }
}