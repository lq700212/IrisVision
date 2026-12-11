// =========================================================================
// DateTimePickerPopup：日期 + 时钟 一体选择弹层（V2.18.61 引入，V2.18.62 改时钟表盘）
//
// 【需求演进】
//   · V2.18.60：用户"点击整个控件都弹出日期+时钟选择框" → 让 DateTimePicker
//     点整块也能弹（当时用 F4 补发，只能弹原生月历）。
//   · V2.18.61：用户"我不只是要日期，我还要有时钟，可以选择具体时间" →
//     原生 F4 只弹月历、没有时分，故自绘弹层。
//   · V2.18.62：用户"我要的是时钟，你这个太丑了" → 把 V2.18.61 里那两个
//     系统 NumericUpDown 数字框换成**真正的圆形时钟表盘**（见 Controls/ClockDial）。
//
// 【长什么样】（左日历 + 右时钟，顶部一行大号时分显示）
//   ┌───────────────────────────────────────────────────────────────┐
//   │  2026 年 12 月                          14 : 30              │  ← 时分大字，
//   │  ‹  日 一 二 三 四 五 六  ›              时  分              │     "14"/"30"
//   │  ┌───────────────────────┐   ╭───────────────────╮          │     可点击切换
//   │  │  29 30  1  2  3  4  5 │   │       12          │          │
//   │  │   6  7  8  9 10 11 12 │   │   23 ·    · 13    │          │  ← 时钟表盘
//   │  │  13 14 15 16 17 18 19 │   │ 22 ·  ╭──╮  · 14  │          │    外环 12~23
//   │  │  20 21 22 23 24 25 26 │   │ 21 ·  │14│  · 15  │          │    内环 0~11
//   │  │  27 28 29 30 31  1  2 │   │ 20 ·  ╰──╯  · 16  │          │
//   │  │   3  4  5  6  7  8  9 │   │   19 ·    · 17    │          │
//   │  └───────────────────────┘   │       18          │          │
//   │                              ╰───────────────────╯          │
//   │  ─────────────────────────────────────────────────────────── │
//   │  今天 08:45                                   [取消] [确定]   │
//   └───────────────────────────────────────────────────────────────┘
//
// 【为什么非模态卡片，而不是 ShowDialog】
//   ① 选日期是"顺手改个筛选条件"，不该弹模态窗挡住建表；
//   ② 模态窗要过 `KxFrostDialog` 毛玻璃遮罩（项目红线），为选个时间铺整屏毛玻璃太重；
//   ③ 非模态 + 失焦自动关，是下拉面板的标准交互（与 Controls/DropdownMenu 同款）。
//   故本类完全对齐 `DropdownMenu` 的范式：无边框 + Region 圆角 + 1px 描边 +
//   CS_DROPSHADOW 系统投影 + `Deactivate` 关闭。
//
// 【怎么改】
//   · 改尺寸：只改下方 CardWidth/CardHeight 与各段常量（算式在注释里）；
//   · 改配色：一律取 `AppTheme`，禁止在绘制处写死色值；
//   · 改日格外观：内部类 `DayCell.OnPaint`（选中/悬停/今天/非本月四态）；
//   · 改时钟外观：去 `Controls/ClockDial.cs`，本类只负责摆位置和读写值；
//   · 改交互：`OnOk`（写回 DateTimePicker.Value）/ `OnCancel`（不写回）。
//
// 【红线】
//   ① **不能继承 `KxFrostForm`/走 `KxFrostDialog`**——那是给模态弹窗用的，
//      非模态下拉卡片套毛玻璃会截屏闪屏、且遮罩会盖住整屏（见 AGENTS.md 弹窗口径）。
//   ② **`MinimumSize` 必须显式设 (1,1)**：无边框窗宽度小于 136 会被系统钳位
//      （与 DropdownMenu 同一个坑），位置/尺寸就对不上。
//   ③ **`AutoScaleMode = None`**：尺寸全是物理像素，禁二次缩放。
//   ④ **写回前必须夹到 `dtp.MinDate/MaxDate`**：越界会抛异常。
//   ⑤ **关闭要防重入**：`Deactivate` 里关窗会再次触发 `Deactivate`，用 `_closing` 短路。
//
// 【线程】UI 线程构造与调用。
// =========================================================================

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Controls
{
    /// <summary>
    /// 日期 + 时钟 一体选择弹层（V2.18.61 引入，V2.18.62 改时钟表盘）。
    /// <para>用法：<c>DateTimePickerPopup.Show(dateTimePicker)</c> —— 在控件下方弹出卡片，
    /// 选好点【确定】把值写回 <see cref="DateTimePicker.Value"/>；点外部/Esc 放弃。</para>
    /// <para>本类只负责"弹出 + 写回"，不改变 DateTimePicker 自身的类型/事件/数据绑定。</para>
    /// </summary>
    public static class DateTimePickerPopup
    {
        // ── 卡片尺寸（物理像素）──
        // 左：日历区 7×30=210 宽、表头 22 + 6×26=156 → 178 高；右：时钟盘 186×186
        //   宽 = 14 + 210 + 16 + 186 + 14 = 440
        // 高 = 14 + 顶行 46 + 8 + 主体 186 + 8 + 1(线) + 8 + 底行 32 + 14 = 317
        private const int Pad = 14;
        private const int HeadH = 46;        // 顶部"月份 + 时分大字"行（含 时/分 小标签）
        private const int GapY = 8;
        private const int CalW = 210;        // 日历区宽（7×30）
        private const int CellW = 30;
        private const int CellH = 26;
        private const int WeekH = 22;
        private const int DialSize = 186;    // 时钟盘直径
        private const int BottomH = 32;      // 底部按钮行
        private const int CornerRadius = 12;

        /// <summary>卡片宽度（px）。供回归探针断言。</summary>
        public const int CardWidth = Pad + CalW + 16 + DialSize + Pad;

        /// <summary>卡片高度（px）。</summary>
        public const int CardHeight = Pad + HeadH + GapY + DialSize + GapY + 1 + GapY + BottomH + Pad;

        /// <summary>星期表头（周日在前，与 Windows 系统日历一致）。</summary>
        private static readonly string[] WeekHeaders = { "日", "一", "二", "三", "四", "五", "六" };

        /// <summary>每个 DateTimePicker 当前打开的卡片（弱键表，dtp 释放后自动消失）。</summary>
        private static readonly ConditionalWeakTable<DateTimePicker, PopupForm> OpenCards
            = new ConditionalWeakTable<DateTimePicker, PopupForm>();

        /// <summary>
        /// 在指定日期框下方弹出"日期 + 时钟"选择卡片。
        /// <para>若该日期框的卡片已经开着，本次调用视为"再点一次 = 收起"（与菜单同手感）。</para>
        /// </summary>
        public static void Show(DateTimePicker dtp)
        {
            if (dtp == null || dtp.IsDisposed || !dtp.IsHandleCreated) return;

            PopupForm open;
            if (OpenCards.TryGetValue(dtp, out open) && open != null && !open.IsDisposed)
            {
                try { open.Close(); } catch { }
                return;
            }

            PopupForm form;
            try
            {
                form = new PopupForm(dtp);
            }
            catch (Exception ex)
            {
                // 弹层构造失败绝不能拖累宿主（大不了用户继续用键盘改时分）
                LogHelper.Warn("日期时间选择卡片创建失败：" + ex.Message);
                return;
            }

            try { OpenCards.Remove(dtp); } catch { }
            try { OpenCards.Add(dtp, form); } catch { }
            form.FormClosed += (s, e) => { try { OpenCards.Remove(dtp); } catch { } };

            form.ShowAnchored();
        }

        /// <summary>该日期框的选择卡片当前是否打开（供回归探针断言）。</summary>
        public static bool IsOpenFor(DateTimePicker dtp)
        {
            if (dtp == null) return false;
            PopupForm f;
            if (!OpenCards.TryGetValue(dtp, out f)) return false;
            return f != null && !f.IsDisposed && f.Visible;
        }

        /// <summary>关闭指定日期框的卡片（若开着）。供宿主在窗体关闭前统一收起。</summary>
        public static void CloseFor(DateTimePicker dtp)
        {
            if (dtp == null) return;
            PopupForm f;
            if (!OpenCards.TryGetValue(dtp, out f)) return;
            try { if (f != null && !f.IsDisposed) f.Close(); } catch { }
        }

        /// <summary>把值夹到 DateTimePicker 允许的区间（越界会抛 ArgumentOutOfRangeException）。</summary>
        private static DateTime ClampToPickerRange(DateTimePicker dtp, DateTime v)
        {
            if (v < dtp.MinDate) return dtp.MinDate;
            if (v > dtp.MaxDate) return dtp.MaxDate;
            return v;
        }

        /// <summary>按比例混色（k=0 返回 base，k=1 返回 tint）。</summary>
        private static Color Blend(Color baseColor, Color tint, float k)
        {
            if (k < 0f) k = 0f;
            if (k > 1f) k = 1f;
            return Color.FromArgb(
                baseColor.A,
                (int)(baseColor.R + (tint.R - baseColor.R) * k),
                (int)(baseColor.G + (tint.G - baseColor.G) * k),
                (int)(baseColor.B + (tint.B - baseColor.B) * k));
        }

        // =================================================================
        // 卡片窗体
        // =================================================================
        private sealed class PopupForm : Form
        {
            private readonly DateTimePicker _host;
            private DateTime _viewMonth;
            private DateTime _selectedDate;
            private int _hour;
            private int _minute;

            /// <summary>42 个日格（6 行 × 7 列，固定数量，切月只改内容不重建控件）。</summary>
            private readonly DayCell[] _cells = new DayCell[42];

            private Label _lblMonth;
            private GlyphButton _btnPrev;
            private GlyphButton _btnNext;
            private Label _lblHourBig;
            private Label _lblColon;
            private Label _lblMinuteBig;
            private Label _lblHourTag;
            private Label _lblMinuteTag;
            private Label _lblModeHint;
            private ClockDial _dial;
            private Label _lblFooter;
            private Button _btnNow;
            private Button _btnCancel;
            private Button _btnOk;

            private bool _closing;
            private Font _monthFont;
            private Font _bigFont;
            private Font _hintFont;

            /// <summary>当前正在编辑"时"还是"分"（点顶部大字切换）。</summary>
            private bool _editingHour = true;

            public PopupForm(DateTimePicker host)
            {
                _host = host;

                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                ShowIcon = false;
                MinimizeBox = false;
                MaximizeBox = false;
                ControlBox = false;
                KeyPreview = true;
                AutoScaleMode = AutoScaleMode.None;
                MinimumSize = new Size(1, 1);   // 破系统 136px 最小跟踪宽度（红线②）
                BackColor = AppTheme.Surface;
                Font = host.Font;               // 借用引用：绝不 Dispose 宿主字体
                ClientSize = new Size(CardWidth, CardHeight);

                Region = UiRound.RoundRegion(CardWidth, CardHeight, false, CornerRadius);
                Paint += (s, e) => PaintBorder(e);

                DateTime v = host.Value;
                _selectedDate = v.Date;
                _hour = v.Hour;
                _minute = v.Minute;
                _viewMonth = new DateTime(v.Year, v.Month, 1);

                BuildUi();

                Deactivate += (s, e) => { if (!_closing) CloseSafely(); };
                FormClosed += (s, e) =>
                {
                    if (_monthFont != null) { try { _monthFont.Dispose(); } catch { } _monthFont = null; }
                    if (_bigFont != null) { try { _bigFont.Dispose(); } catch { } _bigFont = null; }
                    if (_hintFont != null) { try { _hintFont.Dispose(); } catch { } _hintFont = null; }
                };

                KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Escape) { e.Handled = true; CloseSafely(); }
                    else if (e.KeyCode == Keys.Enter) { e.Handled = true; ApplyAndClose(); }
                };
            }

            // -------------------------------------------------------------
            // 构建界面
            // -------------------------------------------------------------
            private void BuildUi()
            {
                int calX = Pad;
                int calTop = Pad + HeadH + GapY;

                // ── ① 顶部：月份标题（左）+ 时分大字（右）──
                _monthFont = new Font(Font.FontFamily,
                    Math.Max(9f, Font.SizeInPoints + 0.5f), FontStyle.Bold, GraphicsUnit.Point);
                _lblMonth = new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Bounds = new Rectangle(calX, Pad, CalW, HeadH),
                    BackColor = AppTheme.Surface,
                    ForeColor = AppTheme.TextPrimary,
                    Font = _monthFont,
                };
                Controls.Add(_lblMonth);

                // 时分大字（可点击切换"时/分"）：14 : 30
                int dialX = Pad + CalW + 16;
                _bigFont = new Font(Font.FontFamily, Math.Max(16f, Font.SizeInPoints + 8f),
                    FontStyle.Bold, GraphicsUnit.Point);
                _hintFont = new Font(Font.FontFamily, Math.Max(7.5f, Font.SizeInPoints - 1f),
                    FontStyle.Regular, GraphicsUnit.Point);

                int bigW = 46;
                int colonW = 14;
                int bigTotal = bigW * 2 + colonW;
                int bigLeft = dialX + (DialSize - bigTotal) / 2;

                // 大字高 30（上半），下面 16 给"时/分"小标签 —— 否则用户分不清
                // "00 : 00" 哪个是时哪个是分，也不知道现在拖表盘改的是哪一个。
                const int BigNumH = 30;
                const int BigTagH = 16;

                _lblHourBig = MakeBigLabel(bigLeft, Pad, bigW, BigNumH);
                _lblHourBig.Click += (s, e) => SetEditing(true);
                Controls.Add(_lblHourBig);

                _lblColon = new Label
                {
                    AutoSize = false,
                    Text = ":",
                    TextAlign = ContentAlignment.MiddleCenter,
                    Bounds = new Rectangle(bigLeft + bigW, Pad, colonW, BigNumH),
                    BackColor = AppTheme.Surface,
                    ForeColor = AppTheme.TextSecondary,
                    Font = _bigFont,
                };
                Controls.Add(_lblColon);

                _lblMinuteBig = MakeBigLabel(bigLeft + bigW + colonW, Pad, bigW, BigNumH);
                _lblMinuteBig.Click += (s, e) => SetEditing(false);
                Controls.Add(_lblMinuteBig);

                // "时"/"分"小标签（随编辑态高亮，点击等同点上面的数字）
                _lblHourTag = MakeTagLabel("时", bigLeft, Pad + BigNumH, bigW, BigTagH);
                _lblHourTag.Click += (s, e) => SetEditing(true);
                Controls.Add(_lblHourTag);

                _lblMinuteTag = MakeTagLabel("分", bigLeft + bigW + colonW, Pad + BigNumH, bigW, BigTagH);
                _lblMinuteTag.Click += (s, e) => SetEditing(false);
                Controls.Add(_lblMinuteTag);

                // ── ② 日历：月份导航（‹ 日 一 … 六 ›）──
                // 导航箭头放在月份标题行的左右两端，与标题同一行
                _btnPrev = new GlyphButton(GlyphButton.Glyph.Prev)
                {
                    Bounds = new Rectangle(calX, Pad, 24, HeadH),
                };
                _btnPrev.Click += (s, e) => ShiftMonth(-1);
                Controls.Add(_btnPrev);

                _btnNext = new GlyphButton(GlyphButton.Glyph.Next)
                {
                    Bounds = new Rectangle(calX + CalW - 24, Pad, 24, HeadH),
                };
                _btnNext.Click += (s, e) => ShiftMonth(1);
                Controls.Add(_btnNext);

                // 月份标题给箭头让位（箭头各占 24）
                _lblMonth.Bounds = new Rectangle(calX + 26, Pad, CalW - 52, HeadH);
                _lblMonth.TextAlign = ContentAlignment.MiddleCenter;

                // ── ③ 星期表头 ──
                for (int i = 0; i < 7; i++)
                {
                    var head = new Label
                    {
                        AutoSize = false,
                        Text = WeekHeaders[i],
                        TextAlign = ContentAlignment.MiddleCenter,
                        Bounds = new Rectangle(calX + i * CellW, calTop, CellW, WeekH),
                        BackColor = AppTheme.Surface,
                        ForeColor = (i == 0 || i == 6) ? AppTheme.TextSecondary : AppTheme.TextPrimary,
                        Font = _hintFont,
                    };
                    Controls.Add(head);
                }

                // ── ④ 42 个日格 ──
                int gridTop = calTop + WeekH;
                for (int r = 0; r < 6; r++)
                {
                    for (int c = 0; c < 7; c++)
                    {
                        var cell = new DayCell
                        {
                            Bounds = new Rectangle(calX + c * CellW, gridTop + r * CellH, CellW, CellH),
                        };
                        cell.Click += (s, e) => OnDayClicked(cell);
                        _cells[r * 7 + c] = cell;
                        Controls.Add(cell);
                    }
                }

                // ── ⑤ 时钟表盘（右侧，与日历主体顶部对齐）──
                // 日历主体高 = WeekH + 6×CellH = 178，表盘 186 略高 → 顶部对齐、向下多探 8px
                int dialTop = calTop;
                _dial = new ClockDial
                {
                    Bounds = new Rectangle(dialX, dialTop, DialSize, DialSize),
                    Hour = _hour,
                    Minute = _minute,
                    Mode = ClockDial.DialMode.Hour,
                };
                _dial.ValueChanged += (s, e) => OnDialChanged();
                Controls.Add(_dial);

                // 【V2.18.62 为什么不放"拖动指针选择小时"提示】表盘直径 186 已占满右侧，
                // 再叠一行文字会压住表盘底部数字（"18/6"）。当前维度由顶部大字的高亮色
                // 表达（蓝=正在编辑、灰=未编辑），信息已足够，不再加文字噪音。
                _lblModeHint = null;

                // ── ⑥ 底部：当前值预览 + 【此刻】【取消】【确定】 ──
                int bottomTop = Pad + HeadH + GapY + DialSize + GapY + 1 + GapY;

                // 【V2.18.63 修"此刻按钮显示不全"】按钮组宽度必须先算出来，
                // 底部预览标签的宽度**由按钮组左缘反推**，绝不能写死一个宽值——
                // 写死 200 时它的右缘（14+200=214）正好压住【此刻】的左缘 200，
                // 白色底把按钮左侧 14px 盖掉，看起来像"按钮被裁了一块"（实测坐实）。
                const int BtnGap = 8;
                const int BtnNowW = 62;
                const int BtnMainW = 74;
                int btnGroupW = BtnNowW + BtnGap + BtnMainW + BtnGap + BtnMainW;   // 226
                int btnGroupLeft = CardWidth - Pad - btnGroupW;                     // 200

                _lblFooter = new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleLeft,
                    // 右缘留 8px 空隙给按钮组，绝不重叠
                    Bounds = new Rectangle(Pad, bottomTop,
                        Math.Max(80, btnGroupLeft - Pad - 8), BottomH),
                    BackColor = AppTheme.Surface,
                    ForeColor = AppTheme.TextSecondary,
                    Font = _hintFont,
                };
                Controls.Add(_lblFooter);

                _btnNow = MakeButton("此刻", false,
                    new Rectangle(btnGroupLeft, bottomTop, BtnNowW, BottomH));
                _btnNow.Click += (s, e) => OnNowClicked();
                Controls.Add(_btnNow);

                _btnCancel = MakeButton("取消", false,
                    new Rectangle(btnGroupLeft + BtnNowW + BtnGap, bottomTop, BtnMainW, BottomH));
                _btnCancel.Click += (s, e) => CloseSafely();
                Controls.Add(_btnCancel);

                _btnOk = MakeButton("确定", true,
                    new Rectangle(btnGroupLeft + BtnNowW + BtnGap + BtnMainW + BtnGap,
                        bottomTop, BtnMainW, BottomH));
                _btnOk.Click += (s, e) => ApplyAndClose();
                Controls.Add(_btnOk);

                SetEditing(true);
                RefreshMonthLabel();
                RefreshCells();
                RefreshFooter();
            }

            /// <summary>时分大字标签（可点，切换编辑维度）。</summary>
            private Label MakeBigLabel(int x, int y, int w, int h)
            {
                return new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Bounds = new Rectangle(x, y, w, h),
                    BackColor = AppTheme.Surface,
                    ForeColor = AppTheme.PrimaryBlue,
                    Font = _bigFont,
                    Cursor = Cursors.Hand,
                };
            }

            /// <summary>"时"/"分"小标签（V2.18.62：让用户知道大字哪个是时、哪个是分）。</summary>
            private Label MakeTagLabel(string text, int x, int y, int w, int h)
            {
                return new Label
                {
                    AutoSize = false,
                    Text = text,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Bounds = new Rectangle(x, y, w, h),
                    BackColor = AppTheme.Surface,
                    ForeColor = AppTheme.TextSecondary,
                    Font = _hintFont,
                    Cursor = Cursors.Hand,
                };
            }

            /// <summary>底部按钮（原生 Button + 扁平描边，本卡片是非模态面板、不走 ApplyDialog）。</summary>
            private Button MakeButton(string text, bool primary, Rectangle bounds)
            {
                var btn = new Button
                {
                    Text = text,
                    Bounds = bounds,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = primary ? AppTheme.PrimaryBlue : AppTheme.SecondaryButtonBackground,
                    ForeColor = primary ? Color.White : AppTheme.TextPrimary,
                    Cursor = Cursors.Hand,
                    TabStop = false,
                };
                btn.FlatAppearance.BorderSize = primary ? 0 : 1;
                btn.FlatAppearance.BorderColor = AppTheme.Border;
                return btn;
            }

            // -------------------------------------------------------------
            // 状态刷新
            // -------------------------------------------------------------
            /// <summary>切换"正在编辑时还是分"：大字与小标签高亮当前维度，表盘跟着换模式。</summary>
            private void SetEditing(bool hour)
            {
                _editingHour = hour;
                _lblHourBig.ForeColor = hour ? AppTheme.PrimaryBlue : AppTheme.TextSecondary;
                _lblMinuteBig.ForeColor = hour ? AppTheme.TextSecondary : AppTheme.PrimaryBlue;
                if (_lblHourTag != null)
                    _lblHourTag.ForeColor = hour ? AppTheme.PrimaryBlue : AppTheme.TextSecondary;
                if (_lblMinuteTag != null)
                    _lblMinuteTag.ForeColor = hour ? AppTheme.TextSecondary : AppTheme.PrimaryBlue;
                if (_dial != null) _dial.Mode = hour ? ClockDial.DialMode.Hour : ClockDial.DialMode.Minute;
                if (_lblModeHint != null) _lblModeHint.Text = hour ? "拖动指针选择小时" : "拖动指针选择分钟";
                RefreshBigText();
            }

            /// <summary>刷新顶部大字与底部预览。</summary>
            private void RefreshBigText()
            {
                _lblHourBig.Text = _hour.ToString("00");
                _lblMinuteBig.Text = _minute.ToString("00");
            }

            /// <summary>
            /// 表盘值变化 → 同步内部状态与界面。
            /// <para>【V2.18.62 修正】不能按 `_editingHour` 只同步一个维度：表盘的
            /// <see cref="ClockDial.Hour"/> / <see cref="ClockDial.Minute"/> 是独立属性，
            /// 谁变了都要落回状态（否则"直接改分钟"这类调用会被丢掉，写回时少一半）。
            /// 两个都读、都写，天然幂等。</para>
            /// </summary>
            private void OnDialChanged()
            {
                if (_dial == null) return;
                _hour = _dial.Hour;
                _minute = _dial.Minute;
                RefreshBigText();
                RefreshFooter();
            }

            /// <summary>刷新底部"当前选择：2026-12-11 14:30"预览。</summary>
            private void RefreshFooter()
            {
                if (_lblFooter == null) return;
                // 只保留"日期 + 时分"，年月日间用短横线——底部宽度有限（约 178px），
                // 带"年/月/日"中文会超宽被裁（实测 8pt 下 "2026-12-10  00:00" 刚好放下）。
                _lblFooter.Text = _selectedDate.ToString("yyyy-MM-dd") + "  "
                    + _hour.ToString("00") + ":" + _minute.ToString("00");
            }

            private void ShiftMonth(int delta)
            {
                _viewMonth = _viewMonth.AddMonths(delta);
                RefreshMonthLabel();
                RefreshCells();
            }

            private void RefreshMonthLabel()
            {
                _lblMonth.Text = _viewMonth.Year + " 年 " + _viewMonth.Month + " 月";
            }

            /// <summary>
            /// 重算 42 个日格：从"当月 1 日所在周的周日"起连续 42 天。
            /// <para>跨月首尾也显示（灰色），6 行恒定——卡片高度是常量，行数变化会露空白。</para>
            /// </summary>
            private void RefreshCells()
            {
                int lead = (int)_viewMonth.DayOfWeek;
                DateTime first = _viewMonth.AddDays(-lead);
                DateTime today = DateTime.Today;

                for (int i = 0; i < _cells.Length; i++)
                {
                    DateTime day = first.AddDays(i);
                    DayCell cell = _cells[i];
                    cell.Day = day;
                    cell.InMonth = day.Month == _viewMonth.Month && day.Year == _viewMonth.Year;
                    cell.Selected = day.Date == _selectedDate.Date;
                    cell.IsToday = day.Date == today;
                    cell.Invalidate();
                }
            }

            private void OnDayClicked(DayCell cell)
            {
                if (cell == null) return;
                _selectedDate = cell.Day.Date;
                if (!cell.InMonth)
                {
                    _viewMonth = new DateTime(cell.Day.Year, cell.Day.Month, 1);
                    RefreshMonthLabel();
                }
                RefreshCells();
                RefreshFooter();
            }

            /// <summary>【此刻】：日期 + 时分一起取当前时间。</summary>
            private void OnNowClicked()
            {
                DateTime now = DateTime.Now;
                _selectedDate = now.Date;
                _hour = now.Hour;
                _minute = now.Minute;
                _viewMonth = new DateTime(now.Year, now.Month, 1);
                if (_dial != null)
                {
                    _dial.Hour = _hour;
                    _dial.Minute = _minute;
                }
                RefreshMonthLabel();
                RefreshCells();
                RefreshBigText();
                RefreshFooter();
            }

            /// <summary>【确定】：写回宿主并关闭。</summary>
            private void ApplyAndClose()
            {
                if (_closing) return;
                try
                {
                    DateTime v = new DateTime(_selectedDate.Year, _selectedDate.Month, _selectedDate.Day,
                        _hour, _minute, 0);
                    _host.Value = ClampToPickerRange(_host, v);
                }
                catch (Exception ex)
                {
                    LogHelper.Warn("写回日期时间失败：" + ex.Message);
                }
                CloseSafely();
            }

            private void CloseSafely()
            {
                if (_closing) return;
                _closing = true;
                try { Close(); } catch { }
            }

            // -------------------------------------------------------------
            // 绘制
            // -------------------------------------------------------------
            /// <summary>卡片 1px 描边 + 底部按钮行上方的分隔线。</summary>
            private void PaintBorder(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                using (GraphicsPath path = UiRound.RoundStrokePath(
                    ClientSize.Width, ClientSize.Height, false, CornerRadius))
                using (var pen = new Pen(AppTheme.Border, 1f))
                {
                    g.DrawPath(pen, path);
                }

                int lineY = Pad + HeadH + GapY + DialSize + GapY;
                g.SmoothingMode = SmoothingMode.None;   // 水平线不抗锯齿（否则发虚）
                using (var pen = new Pen(AppTheme.Border, 1f))
                {
                    g.DrawLine(pen, Pad, lineY, ClientSize.Width - Pad - 1, lineY);
                }
            }

            // -------------------------------------------------------------
            // 弹出定位
            // -------------------------------------------------------------
            /// <summary>
            /// 在宿主日期框下方 4px 弹出、左对齐；右边超工作区向左收、下边超出翻到上方
            /// （与 `DropdownMenu.Show` 同一套越界策略）。
            /// </summary>
            public void ShowAnchored()
            {
                Point topLeft = _host.PointToScreen(new Point(0, _host.Height + 4));
                Rectangle wa = Screen.FromControl(_host).WorkingArea;

                if (topLeft.X + Width > wa.Right)
                    topLeft.X = Math.Max(wa.Left, wa.Right - Width);

                if (topLeft.Y + Height > wa.Bottom)
                {
                    Point hostTop = _host.PointToScreen(Point.Empty);
                    topLeft.Y = Math.Max(wa.Top, hostTop.Y - Height - 4);
                }

                Location = topLeft;

                Form owner = _host.FindForm();
                if (owner != null && !owner.IsDisposed) Show(owner);
                else Show();

                try { Activate(); } catch { }
                try { _btnOk.Focus(); } catch { }
            }
        }

        // =================================================================
        // 日格（自绘四态：选中 / 悬停 / 今天 / 非本月）
        // =================================================================
        private sealed class DayCell : Control
        {
            /// <summary>
            /// 本格代表的日期（含跨月首尾）。
            /// <para>【必须用属性而不是 public 字段】`DateTime` 是结构体，作为公共字段时
            /// 访问它的成员（`.Date`/`.Day`）会触发 CS1690 警告并可能引发运行时异常。</para>
            /// </summary>
            public DateTime Day { get; set; }

            /// <summary>是否属于当前显示月份（false = 跨月灰日期）。</summary>
            public bool InMonth { get; set; }

            /// <summary>是否选中（品牌蓝实心）。</summary>
            public bool Selected { get; set; }

            /// <summary>是否今天（品牌蓝描边，不填充）。</summary>
            public bool IsToday { get; set; }

            private bool _hover;

            public DayCell()
            {
                InMonth = true;
                SetStyle(ControlStyles.UserPaint
                          | ControlStyles.AllPaintingInWmPaint
                          | ControlStyles.OptimizedDoubleBuffer
                          | ControlStyles.ResizeRedraw, true);
                // 必须铺实底（不透明）：无边框 Form + Region 裁剪下透明绘制不可靠
                BackColor = AppTheme.Surface;
                Cursor = Cursors.Hand;
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                // 先铺底色（自绘控件红线：不依赖父容器透明透传）
                using (var back = new SolidBrush(BackColor))
                {
                    g.FillRectangle(back, ClientRectangle);
                }

                Rectangle r = Rectangle.Inflate(ClientRectangle, -2, -2);
                if (r.Width > 4 && r.Height > 4)
                {
                    if (Selected)
                    {
                        using (GraphicsPath p = UiRound.RoundPath(r, false, 6))
                        using (var b = new SolidBrush(AppTheme.PrimaryBlue))
                        {
                            g.FillPath(b, p);
                        }
                    }
                    else if (_hover)
                    {
                        using (GraphicsPath p = UiRound.RoundPath(r, false, 6))
                        using (var b = new SolidBrush(Blend(AppTheme.Surface, AppTheme.PrimaryBlue, 0.14f)))
                        {
                            g.FillPath(b, p);
                        }
                    }
                    else if (IsToday)
                    {
                        using (GraphicsPath p = UiRound.RoundStrokePath(r, false, 6))
                        using (var pen = new Pen(AppTheme.PrimaryBlue, 1f))
                        {
                            g.DrawPath(pen, p);
                        }
                    }
                }

                Color fore = Selected
                    ? Color.White
                    : (InMonth ? AppTheme.TextPrimary : AppTheme.TextSecondary);

                TextRenderer.DrawText(g, Day.Day.ToString(), Font, ClientRectangle, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        // =================================================================
        // 月份导航箭头（自绘线段，不用 "‹"/"›" 字符——部分雅黑版本字形偏小/缺失）
        // =================================================================
        private sealed class GlyphButton : Control
        {
            public enum Glyph { Prev, Next }

            private readonly Glyph _glyph;
            private bool _hover;

            public GlyphButton(Glyph glyph)
            {
                _glyph = glyph;
                SetStyle(ControlStyles.UserPaint
                          | ControlStyles.AllPaintingInWmPaint
                          | ControlStyles.OptimizedDoubleBuffer
                          | ControlStyles.ResizeRedraw, true);
                BackColor = AppTheme.Surface;
                Cursor = Cursors.Hand;
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hover = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hover = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                using (var back = new SolidBrush(BackColor))
                {
                    g.FillRectangle(back, ClientRectangle);
                }

                if (_hover)
                {
                    Rectangle hr = Rectangle.Inflate(ClientRectangle, -3, -3);
                    if (hr.Width > 4 && hr.Height > 4)
                    {
                        using (GraphicsPath p = UiRound.RoundPath(hr, false, 6))
                        using (var b = new SolidBrush(Blend(AppTheme.Surface, AppTheme.PrimaryBlue, 0.14f)))
                        {
                            g.FillPath(b, p);
                        }
                    }
                }

                int cx = Width / 2;
                int cy = Height / 2;
                int half = 4;
                int depth = 3;
                Point[] pts = _glyph == Glyph.Prev
                    ? new[]
                      {
                          new Point(cx + depth, cy - half),
                          new Point(cx - depth, cy),
                          new Point(cx + depth, cy + half),
                      }
                    : new[]
                      {
                          new Point(cx - depth, cy - half),
                          new Point(cx + depth, cy),
                          new Point(cx - depth, cy + half),
                      };

                using (var pen = new Pen(AppTheme.TextSecondary, 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, pts);
                }
            }
        }
    }
}
