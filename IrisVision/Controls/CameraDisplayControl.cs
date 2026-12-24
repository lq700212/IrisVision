using System;
using System.Drawing;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Controls
{
    /// <summary>
    /// 相机显示控件：负责显示一路相机/一个检测点的画面与结果。
    /// ┌────────────────────────────────────┐
    /// │  编号                                 │  ← 左上：窗口编号
    /// │                                        │
    /// │             [ 图像显示区 ]            │  ← 中间：PictureBox，Zoom 居中显示照片
    /// │                                        │
    /// └────────────────────────────────────┘
    /// 说明：
    ///   - 图像区用 PictureBox.SizeMode=Zoom，等比缩放不裁剪；
    ///   - 控件默认浅蓝底（空态），收到图片后自动切图片显示；
    ///   - 本控件不显示存图点位（避免主界面信息冗余）；点位归属由
    ///     ProductionCoordinator 按"窗口→点位"映射计算，只通过设置界面的
    ///     WindowPointForm 查询/比对（见 DisplayConfig.WindowStationMap）。
    ///   - V1.9.5：去掉右下角 OK/NG 徽标（现场嫌占画面），判定状态仍由
    ///     主流程记录（IsOk/SetOkNgStatus 保留接口，只是不再叠加显示在画面上）。
    ///   - V2.10.3：OK/NG 徽标改为【可配置显隐】——由 MainForm 按 DisplayConfig.WindowOkNgVisible
    ///     控制（V2.14.24 起默认开启），勾选后右下角叠加自绘矩形框 OK/NG，颜色随配置 OK/NG 色。
    ///   - V2.14.26：徽标显隐还原为【只随开关走】——只要设置里勾了"窗口徽标"，本窗口
    ///     无论有没有图片/有没有拿到相机判定都显示徽标（未判定时按默认 OK 绿显示，
    ///     拿到判定后随结果变色）；撤销 V2.14.24"拿到相机结果才显示"（_hasResult）逻辑——
    ///     现场反馈空窗口/未接图时徽标也应在，不能因为图还没异步取到就整个藏掉。
    /// </summary>
    public class CameraDisplayControl : UserControl
    {
        /// <summary>图像显示区</summary>
        private PictureBox _pictureBox;

        /// <summary>窗口编号（从 1 开始，辅助现场定位第几路）</summary>
        private readonly Label _windowIndexLabel;

        /// <summary>当前结果：true=OK，false=NG（未判定时默认 OK，徽标显示绿 OK）</summary>
        private bool _isOk = true;

        /// <summary>
        /// 是否开启"窗口徽标"的显示开关（由 MainForm 按 DisplayConfig.WindowOkNgVisible 注入）。
        /// 徽标最终显隐 = 本开关（V2.14.24 前逻辑，V2.14.26 还原）：只要开关开，本窗口
        /// 无论有没有图片/有没有拿到结果都显示徽标，未判定时显示默认绿 OK。
        /// </summary>
        private bool _windowOkNgVisible = false;

        /// <summary>右下角 OK/NG 徽标（V2.10.3，默认隐藏，由"开关"决定显隐）</summary>
        private readonly OkNgBadge _badge;

        /// <summary>窗口编号（1 起）</summary>
        private int _windowIndex;

        /// <summary>悬停提示（V2.10.7）：提示操作员可双击放大/还原该窗口。</summary>
        private readonly ToolTip _toolTip;

        /// <summary>悬停气泡提示文案（V2.10.7，开关关闭后再开启时恢复用；V2.15.0 国际化按当前语言取）。</summary>
        private string DoubleClickTipText =>
            I18n.T("双击放大（全屏查看）；再双击还原", "Double-click to zoom (full screen); double-click again to restore");

        /// <summary>悬停提示当前是否开启（V2.10.8 开关状态；语言切换时按此状态刷新文本）。</summary>
        private bool _toolTipEnabled = true;

        /// <summary>
        /// 构造：创建图像区、编号标签并摆好位置。
        /// 使用 Dock 覆盖思路做简易布局。
        /// </summary>
        public CameraDisplayControl()
        {
            // 整体容器底色：淡蓝（未拍照/空态，与小清新浅色主题一致）
            BackColor = Color.FromArgb(220, 231, 243);
            Size = new Size(240, 180);

            // ① 图像显示区：占满整个控件，Zoom 等比显示图片
            _pictureBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(45, 45, 45), // 深灰底，无图时直观看出"空"
                Padding = new Padding(0)
            };
            // V3.0.12：PictureBox 默认未开双缓冲，每次换图缩放重绘会闪/发卡；Control.DoubleBuffered
            // 是 protected 属性，用反射打开（WinForms 标准做法），让画面切换更平滑、主界面不卡顿。
            try
            {
                var db = typeof(Control).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (db != null) db.SetValue(_pictureBox, true, null);
            }
            catch { }
            Controls.Add(_pictureBox);

            // ② 窗口编号标签：左上角悬浮（浅色主题 → 半透明白底 + 深蓝灰字）
            _windowIndexLabel = new Label
            {
                AutoSize = true,
                ForeColor = Color.FromArgb(52, 73, 94),
                BackColor = Color.FromArgb(255, 255, 255, 200),
                Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold),
                Text = "1",
                Location = new Point(4, 4)
            };
            Controls.Add(_windowIndexLabel);

            // ③ 右下角 OK/NG 徽标（V2.10.3；V2.14.26 起显隐只随开关）：叠加在画面上方、
            //    初始隐藏，由 MainForm 按配置调用 SetOkNgVisible 注入开关，开关开着就显示徽标
            //    （未拿到相机判定时默认绿 OK，SetOkNgStatus 拿到后随结果变色）。
            //    【V2.18.31 父级改为图像区 PictureBox】徽标四角要"透出照片"而不是露出卡片底色，
            //    透明背景子控件只能透出**直接父控件**的内容——挂在 UserControl 上透出的是卡片色
            //    （叠在照片上即"四角直角脏边"，用户实拍反馈），故改挂 _pictureBox；
            //    位置不再用 Anchor（建构造时 PictureBox 尚未完成 Dock 布局，锚边距会算错），
            //    统一由 LayoutBadge() 按图像区实际尺寸贴右下角，并在图像区尺寸变化时重算。
            _badge = new OkNgBadge
            {
                Size = new Size(52, 24),
                Visible = false
            };
            _pictureBox.Controls.Add(_badge);
            _pictureBox.SizeChanged += (s, e) => LayoutBadge();
            LayoutBadge();

            // 控件尺寸变化时，保证编号标签（本控件子级）与 OK/NG 徽标（图像区子级）
            // 始终浮在最上层（不被图像盖住）。
            Resize += (s, e) =>
            {
                _windowIndexLabel.BringToFront();
                _badge.BringToFront();
            };

            // 双击放大/还原（V1.12.15）：
            // ★ 直接订阅"子控件"的 MouseDoubleClick，而非依赖父控件的冒泡（血泪教训）——
            //   初次实现用重写 OnDoubleClick：DoubleClick 事件不支持冒泡，双击落在图像区
            //   （PictureBox 占满整窗）时不触发，导致"双击没反应"；二次改为订阅本 UserControl
            //   的 MouseDoubleClick，实测部分环境冒泡仍不稳定，同样没生效。
            //   图像区 PictureBox 用 Dock=Fill 占满整个窗口，双击无论点在哪必落其上，所以
            //   直接订阅 PictureBox（及其上的编号标签）的 MouseDoubleClick 是必然命中的方式，
            //   完全绕开冒泡的不确定性。
            // 左键双击才触发 WindowDoubleClicked（右键双击不入此）。
            var handler = new MouseEventHandler(HandleDoubleClick);
            _pictureBox.MouseDoubleClick += handler;
            _windowIndexLabel.MouseDoubleClick += handler;
            // V2.18.31：徽标已挂到图像区内部（见 ③），它同样会"吃掉"落点的双击事件，
            // 一并接到同一处理器，保证右下角双击也能放大/还原。
            _badge.MouseDoubleClick += handler;

            // ④ 悬停提示（V2.10.7）：提示操作员"双击放大/还原"。
            //   ★ 挂到"真实命中双击"的同一批子控件上（PictureBox Dock=Fill 占满整窗、
            //   编号标签覆盖左上角），与双击订阅同批，保证鼠标悬停到任意位置都有提示；
            //   不要只挂 UserControl 自身——鼠标实际落在子控件上，单独挂父控件会提示不出来。
            //   显隐由配置 DisplayConfig.WindowToolTipVisible 控制（V2.10.8），构造默认显示。
            _toolTip = new ToolTip();
            ApplyToolTip();
        }

        /// <summary>
        /// 子控件双击统一入口（V1.12.15）：左键双击 → 通知主窗体放大/还原全屏。
        /// </summary>
        private void HandleDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                WindowDoubleClicked?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 把 OK/NG 徽标贴到图像区右下角（V2.18.31）。
        /// <para>【为什么不用 Anchor】徽标在构造函数里创建时，PictureBox 的 Dock=Fill 布局
        /// 尚未最终完成，此时 Anchor 记录的"右边距"是按临时尺寸算的，后续缩放会错位。
        /// 直接按图像区当前客户区尺寸计算，并在 SizeChanged 时重算，任何 DPI/缩放都稳。</para>
        /// <para>图像区过小时钳到 0，徽标不会被推到负坐标（避免部分区域画到控件外露残影）。</para>
        /// </summary>
        private void LayoutBadge()
        {
            if (_badge == null || _pictureBox == null) return;
            int x = Math.Max(0, _pictureBox.ClientSize.Width - _badge.Width - 6);
            int y = Math.Max(0, _pictureBox.ClientSize.Height - _badge.Height - 6);
            _badge.Location = new Point(x, y);
        }

        /// <summary>
        /// 设置窗口编号并显示到左上角。
        /// </summary>
        /// <param name="index">从 1 开始的编号</param>
        public void SetWindowIndex(int index)
        {
            _windowIndex = index;
            _windowIndexLabel.Text = index.ToString();
        }

        /// <summary>
        /// 设置左上角窗口编号标签是否显示（V2.10.4，由主窗体按配置调用）。
        /// 默认显示（true）；配置关掉后隐藏，画面更干净。
        /// </summary>
        /// <param name="visible">true=显示窗口编号，false=隐藏</param>
        public void SetWindowIndexVisible(bool visible)
        {
            _windowIndexLabel.Visible = visible;
        }

        /// <summary>
        /// 设置悬停气泡提示是否显示（V2.10.8，由主窗体按配置调用）。
        /// 默认显示（true）；配置关掉后移除气泡，画面更干净。
        /// </summary>
        /// <param name="visible">true=悬停显示气泡提示，false=关闭提示</param>
        public void SetToolTipVisible(bool visible)
        {
            _toolTipEnabled = visible;
            ApplyToolTip();
        }

        /// <summary>
        /// 语言切换时刷新本窗口文本（V2.15.0 国际化）：目前只有悬停气泡提示，按开关状态重设。
        /// 由 MainForm.ApplyLanguage 遍历所有窗口调用；在 UI 线程执行。
        /// </summary>
        public void ApplyLanguage()
        {
            if (_toolTipEnabled) ApplyToolTip();
        }

        /// <summary>
        /// 主题切换时刷新本窗口配色（V2.16.2 深色模式）：
        /// 空态卡底跟随主题（浅色历史淡蓝、深色深灰），编号标签同步换底/字；
        /// 图像区（PictureBox 深灰）与 OK/NG 徽标（语义色）两主题通用、不动。
        /// 由 MainForm.ApplyTheme/BuildWindowGrid 遍历调用；在 UI 线程执行。
        /// </summary>
        public void ApplyTheme()
        {
            if (IsDisposed) return;
            BackColor = AppTheme.CardBackground;
            if (_windowIndexLabel != null)
            {
                if (AppTheme.IsDark)
                {
                    _windowIndexLabel.BackColor = Color.FromArgb(30, 30, 30, 200);
                    _windowIndexLabel.ForeColor = Color.FromArgb(220, 220, 220);
                }
                else
                {
                    _windowIndexLabel.BackColor = Color.FromArgb(255, 255, 255, 200);
                    _windowIndexLabel.ForeColor = Color.FromArgb(52, 73, 94);
                }
            }
        }

        /// <summary>按开关状态设置/移除悬停气泡（V2.10.8；文本按当前语言取）。</summary>
        private void ApplyToolTip()
        {
            if (_toolTipEnabled)
            {
                // 恢复提示（文本按当前语言）
                _toolTip.SetToolTip(_pictureBox, DoubleClickTipText);
                _toolTip.SetToolTip(_windowIndexLabel, DoubleClickTipText);
            }
            else
            {
                // 移除提示：SetToolTip 传 null 即解除该控件的气泡
                _toolTip.SetToolTip(_pictureBox, null);
                _toolTip.SetToolTip(_windowIndexLabel, null);
            }
        }

        /// <summary>
        /// 设置或清除要显示的照片。
        /// </summary>
        /// <param name="image">照片；传 null 表示清空回到深灰空态</param>
        public void SetImage(Image image)
        {
            if (_pictureBox.Image != null && !ReferenceEquals(_pictureBox.Image, _pictureBox.InitialImage))
                _pictureBox.Image?.Dispose();
            _pictureBox.Image = image;
            _pictureBox.BackColor = Color.FromArgb(45, 45, 45);
        }

        /// <summary>
        /// 设置检测结果（V2.10.3；V2.14.26 还原"开关开即显示徽标"）：
        /// 记录本窗口点位的 OK/NG 判定并同步到徽标颜色；徽标显隐只由开关决定，
        /// 不因"图还没取到/拿没拿到结果"而隐藏。
        /// </summary>
        /// <param name="isOk">true=OK，false=NG</param>
        public void SetOkNgStatus(bool isOk)
        {
            _isOk = isOk;
            _badge.IsOk = isOk;
            UpdateBadgeVisibility();
        }

        /// <summary>当前结果：true=OK，false=NG</summary>
        public bool IsOk => _isOk;

        /// <summary>
        /// 设置右下角 OK/NG 徽标开关（V2.10.3，由主窗体按配置调用）。
        /// 最终显隐 = 本开关（V2.14.26 还原，撤销 V2.14.24 的"&& 已拿到结果"限制）。
        /// </summary>
        public void SetOkNgVisible(bool visible)
        {
            _windowOkNgVisible = visible;
            UpdateBadgeVisibility();
        }

        /// <summary>按"开关"刷新徽标显隐（V2.14.26 还原为只看开关，不再加结果态条件）。</summary>
        private void UpdateBadgeVisibility()
        {
            _badge.Visible = _windowOkNgVisible;
        }

        /// <summary>设置徽标 OK/NG 颜色（V2.10.3，跟随 display.okColorName/ngColorName）。</summary>
        public void SetOkNgColors(Color ok, Color ng)
        {
            _badge.OkColor = ok;
            _badge.NgColor = ng;
        }

        /// <summary>当前窗口编号</summary>
        public int WindowIndex => _windowIndex;

        /// <summary>
        /// 鼠标左键双击事件（V1.12.15：供主窗体放大/还原全屏使用）。
        /// 只在 UI 线程触发；主窗体据此把本窗口放大到全屏、再次双击还原。
        /// </summary>
        public event EventHandler WindowDoubleClicked;

        /// <summary>
        /// 资源释放：释放控件持有的图片句柄，避免句柄泄漏。
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pictureBox?.Image?.Dispose();
                _toolTip?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}