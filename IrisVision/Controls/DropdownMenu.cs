// =========================================================================
// DropdownMenu：标题栏下拉菜单（V2.18.24 新增）
//
// 【干什么】给【设置 ▾】/【登录】这类标题栏按钮弹一个**现代菜单卡片**：
//   · 白/深灰卡片 + 1px 描边 + 10px 圆角 + 系统投影；
//   · 每个菜单项是"透明底的一行文字"，左对齐；悬停时该行铺浅蓝圆角高亮、
//     文字转蓝（深色主题转亮蓝）。
//   · 分组之间画 1px 分隔线（左右缩进 16px）；
//   · 支持禁用项（灰字、不响应鼠标）；
//   · 支持 ↑/↓ 移动选中、Enter/Space 执行、Esc 关闭；失焦自动关闭。
//
// 【为什么不用系统 ContextMenuStrip】
//   系统菜单在 WinForms 里是 ToolStrip 渲染，圆角/描边/高亮色都要靠自定义
//   Renderer 硬改，且不同 Windows 版本观感漂移；本项目已有"圆角卡片"
//   视觉语言（库控件族 + UiRound），自绘一张卡片最稳、深浅主题也能逐像素控制。
//
// 【为什么不再用"一列蓝色胶囊按钮"（V2.17.x 旧实现）】
//   旧实现每个菜单项都是实心蓝底白字（KxPillButton），一列 6 个蓝块堆在
//   白卡片上：① 颜色噪音太大，和标题栏主按钮抢视觉；② 全是"实心按钮"，
//   没有"这是菜单、可以移上去再点"的操作暗示；③ 选项宽被钉死=主按钮宽
//   （88px），中文字挤、英文更挤。现代菜单的通用语言是"白卡片 + 文字行 +
//   悬停高亮"，故本类按该语言重写（用户实拍反馈"很丑"）。
//
// 【界面布局】
//   ┌─────────────────────────┐  ← 卡片：圆角 10 + 1px 描边 + 投影
//   │   系统配置               │  ← 悬停行：浅蓝圆角高亮 + 蓝字
//   │   软件调试               │  ← 常态行：透明底 + 主文字色
//   │  ──────────────────     │  ← 分隔线（左右缩进 16px）
//   │   English                │
//   │   深色                   │
//   │  ──────────────────     │
//   │   数据报表               │
//   │   软件授权               │
//   └─────────────────────────┘
//   行高 34px（主按钮 30 略高，菜单更舒展）；卡片最小宽 148px、按最长
//   文本自适应撑开；弹出位置=主按钮下方左对齐，越界自动翻到上方/向左收。
//
// 【怎么改】
//   · 改行高/内边距/最小宽：改本文件顶部常量（ComputeCardSize 会同步）；
//   · 改配色：只改 ResolveHotBack/ResolveHotText，颜色全部取自 AppTheme，
//     深浅主题自动适配，禁止在调用处写死色值；
//   · 新增菜单项：调用方 new DropdownMenuItem（或静态工厂 Action/Separator），
//     不要再自己画按钮/弹 Form。
//
// 【线程】UI 线程构造与调用（WinForms 常规纪律）。
// =========================================================================

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using IrisVision.Utils;

namespace IrisVision.Controls
{
    /// <summary>
    /// 下拉菜单项（V2.18.24）。三种形态：普通可点项 / 禁用项 / 分隔线。
    /// <para>用静态工厂创建，调用处不必关心字段：</para>
    /// <code>
    /// items.Add(DropdownMenuItem.Action("系统配置", () => OpenSettings()));
    /// items.Add(DropdownMenuItem.Separator());
    /// </code>
    /// </summary>
    public sealed class DropdownMenuItem
    {
        /// <summary>菜单文字（分隔线忽略）。</summary>
        public string Text { get; set; }

        /// <summary>点击动作；禁用项/分隔线可为 null。</summary>
        public Action Click { get; set; }

        /// <summary>是否可用（false = 灰字、不响应鼠标）。分隔线恒 false。</summary>
        public bool Enabled { get; set; }

        /// <summary>是否分隔线（画一条 1px 细线，不参与键盘/鼠标选中）。</summary>
        public bool IsSeparator { get; set; }

        /// <summary>普通菜单项工厂。</summary>
        /// <param name="text">显示文字</param>
        /// <param name="click">点击动作</param>
        /// <param name="enabled">是否可用（默认 true；false 显示为灰字且不可点）</param>
        public static DropdownMenuItem Action(string text, Action click, bool enabled = true)
        {
            return new DropdownMenuItem
            {
                Text = text ?? string.Empty,
                Click = click,
                Enabled = enabled,
                IsSeparator = false,
            };
        }

        /// <summary>分隔线工厂（分组用；连续多条只保留视觉效果，不参与选中）。</summary>
        public static DropdownMenuItem Separator()
        {
            return new DropdownMenuItem
            {
                Text = string.Empty,
                Click = null,
                Enabled = false,
                IsSeparator = true,
            };
        }
    }

    /// <summary>
    /// 标题栏下拉菜单（V2.18.24）：一张圆角卡片 + 若干"文字行"。
    /// <para>调用示例：</para>
    /// <code>
    /// var items = new List&lt;DropdownMenuItem&gt;();
    /// items.Add(DropdownMenuItem.Action("数据报表", OpenReport));
    /// items.Add(DropdownMenuItem.Separator());
    /// items.Add(DropdownMenuItem.Action("软件授权", OpenActivation));
    /// DropdownMenu.Show(btnAbout, items);
    /// </code>
    /// </summary>
    public static class DropdownMenu
    {
        // ────────────── 视觉常量（改这里即全菜单统一生效）──────────────

        /// <summary>菜单行高（px）。34 = 主按钮 30 略高，文字上下留白更舒展。</summary>
        public const int RowHeight = 34;

        /// <summary>分隔线占位高度（px）——线本身 1px，上下留白由行高均分。</summary>
        public const int SeparatorHeight = 9;

        /// <summary>卡片四周内边距（px）——行不贴卡片边缘，圆角处不会露直角。</summary>
        public const int CardPadding = 6;

        /// <summary>卡片圆角半径（px）。与项目弹窗/下拉列表的圆角口径一致。</summary>
        public const int CornerRadius = 10;

        /// <summary>卡片最小宽度（px）——比主按钮（88px）宽，菜单文字呼吸感更好。</summary>
        public const int MinCardWidth = 148;

        /// <summary>文字左边距（px）。</summary>
        public const int TextLeftPadding = 16;

        /// <summary>文字右边距（px）。</summary>
        public const int TextRightPadding = 16;

        /// <summary>
        /// 菜单文字最小字号（pt，V2.18.30）。
        /// <para>标题栏按钮字体是 9pt（96 DPI 下仅 12px），菜单直接继承会"小一号、笔画发细"
        /// （用户实拍反馈"字体看不清"）。菜单是"先看清再点"的文字，字号下限提到 10pt
        /// ——与主窗体默认字体同档，比按钮更醒目。</para>
        /// </summary>
        private const float MinMenuFontPointSize = 10f;

        /// <summary>行内高亮圆角半径（px）。比卡片小，看起来像"卡片里的一块高亮"。</summary>
        private const int RowHighlightRadius = 6;

        /// <summary>
        /// 卡片尺寸纯函数（V2.18.24，供回归用例直测；不创建任何控件）。
        /// <para>宽 = max(最小宽, 主按钮宽, 最长文本宽 + 左右内边距)；
        /// 高 = 上下内边距 + 行数×行高 + 分隔线数×分隔线高。</para>
        /// <para>非法输入（负数/零）一律钳到 ≥1，保证后续布局不会出现 0 宽窗
        /// （0 宽窗体在 WinForms 里会被系统最小跟踪宽度撑成 136，位置就对不齐了）。</para>
        /// </summary>
        /// <param name="hostWidth">触发下拉的主按钮宽度（卡片不窄于它，保持左对齐观感）</param>
        /// <param name="maxTextWidth">所有菜单项文本实测最大宽度</param>
        /// <param name="itemCount">普通项个数（不含分隔线）</param>
        /// <param name="separatorCount">分隔线个数</param>
        /// <returns>卡片尺寸（宽、高，均 ≥1）</returns>
        public static Size ComputeCardSize(int hostWidth, int maxTextWidth, int itemCount, int separatorCount)
        {
            int items = Math.Max(0, itemCount);
            int seps = Math.Max(0, separatorCount);
            int textW = Math.Max(0, maxTextWidth);
            int hostW = Math.Max(0, hostWidth);

            int width = Math.Max(MinCardWidth, hostW);
            width = Math.Max(width, textW + TextLeftPadding + TextRightPadding);

            int height = CardPadding * 2 + items * RowHeight + seps * SeparatorHeight;
            if (items == 0 && seps == 0) height = 0;   // 无内容：调用方不会 Show，纯函数兜底

            return new Size(Math.Max(1, width), Math.Max(1, height));
        }

        /// <summary>
        /// 在触发按钮下方弹出菜单（非模态；点项/失焦/Esc 关闭）。
        /// </summary>
        /// <param name="host">触发菜单的按钮（取字体、宽度与弹出锚点）</param>
        /// <param name="items">菜单项（顺序=显示顺序；可含分隔线）</param>
        /// <param name="topMost">
        /// 是否让菜单窗置顶（默认 false）。<para>宿主显式传 true 的场景 = 宿主本身是
        /// <c>KxFrostDialog</c> 打开的模态弹窗（登录框）：它的 owner 是覆盖本应用区域的
        /// 毛玻璃遮罩窗，普通 owned 菜单可能被遮罩/弹窗压住——表现为"点箭头没反应"。</para>
        /// <para>菜单失焦即自动关闭，置顶不会妨碍用户切到其它应用；普通窗口（主界面
        /// 标题栏）保持 false，避免菜单盖住其它置顶程序。</para>
        /// </param>
        public static void Show(Control host, IList<DropdownMenuItem> items, bool topMost = false)
        {
            if (host == null || items == null) return;

            // ===== 0. 菜单字体（V2.18.30）：宿主按钮 9pt 偏小，菜单文字统一≥10pt =====
            // 【所有权】字号已达标时直接借用 host.Font（绝不 Dispose 宿主引用）；
            // 只有需要放大时才 new 同族同字重副本，卡片关闭时释放（见下方 FormClosed）。
            Font menuFont = ResolveMenuFont(host.Font);
            bool ownsMenuFont = !ReferenceEquals(menuFont, host.Font);

            // ===== 1. 统计有效项并测量文本宽度 =====
            // 空项（null）直接忽略；只有分隔线没有可点项时不弹（空白菜单没意义）。
            int itemCount = 0;
            int separatorCount = 0;
            int maxTextW = 0;
            foreach (DropdownMenuItem it in items)
            {
                if (it == null) continue;
                if (it.IsSeparator)
                {
                    separatorCount++;
                    continue;
                }
                itemCount++;
                // 必须用菜单实际显示字体测量（V2.18.30：改字号后测量与显示同步，
                // 否则文字会被 EndEllipsis 截断或多留一段空白）。
                Size need = TextRenderer.MeasureText(it.Text ?? string.Empty, menuFont,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                if (need.Width > maxTextW) maxTextW = need.Width;
            }
            if (itemCount == 0) return;

            Size card = ComputeCardSize(host.Width, maxTextW, itemCount, separatorCount);

            // ===== 2. 创建无边框圆角卡片窗体 =====
            // 注意：不能用 FormBorderStyle.FixedToolWindow 之类"系统边框"，Region
            // 裁不掉系统边框与标题栏（V2.18.15 实测），必须是 None + 自绘。
            var form = new PopupCardForm
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                ShowIcon = false,
                MinimizeBox = false,
                MaximizeBox = false,
                ControlBox = false,
                KeyPreview = true,                 // Esc/↑/↓/Enter 在窗体层先拿到
                AutoScaleMode = AutoScaleMode.None, // 尺寸全是物理像素，禁二次缩放
                // MinimumSize 破 Windows 最小跟踪宽度（136px）：宽度小于 136 的
                // 无边框窗会被系统钳到 136，位置/宽度就对不上；本菜单最小 148，
                // 但仍显式设一次，防以后把 MinCardWidth 调小踩坑。
                MinimumSize = new Size(1, 1),
                BackColor = AppTheme.Surface,
                // V2.18.30：菜单文字 ≥10pt（见 ResolveMenuFont），测量/显示/行继承同一字体。
                Font = menuFont,
            };
            form.ClientSize = card;
            // 卡片圆角：窗口 Region 负责"形状"，Paint 负责"描边"，两者半径/尺寸同源。
            form.Region = UiRound.RoundRegion(card.Width, card.Height, false, CornerRadius);
            form.Paint += (s, e) => PaintCardBorder(form, e);

            // ===== 3. 逐项创建行控件（透明底 + 自绘文字/高亮）=====
            var rows = new List<DropdownRow>();
            int y = CardPadding;
            foreach (DropdownMenuItem it in items)
            {
                if (it == null) continue;
                if (it.IsSeparator)
                {
                    var sep = new DropdownRow(true)
                    {
                        Bounds = new Rectangle(CardPadding, y,
                            card.Width - CardPadding * 2, SeparatorHeight),
                        BackColor = AppTheme.Surface,
                    };
                    form.Controls.Add(sep);
                    y += SeparatorHeight;
                    continue;
                }

                var row = new DropdownRow(false)
                {
                    Text = it.Text ?? string.Empty,
                    Item = it,                    // 键盘 Enter 执行时取动作
                    Enabled = it.Enabled,
                    Bounds = new Rectangle(CardPadding, y,
                        card.Width - CardPadding * 2, RowHeight),
                    TabStop = false,
                    Cursor = it.Enabled ? Cursors.Hand : Cursors.Default,
                    // 行底色与卡片底色取同一个值（同一时刻的 AppTheme.Surface），
                    // 保证"底 + 文字"永远同源，不会出现白底浅灰字。
                    BackColor = AppTheme.Surface,
                };
                row.Activated += (s, e) => Activate(form, it);
                form.Controls.Add(row);
                rows.Add(row);
                y += RowHeight;
            }

            // 键盘选中：-1=无（打开时不高亮，鼠标移上去才高亮；按 ↑/↓ 出现选中）
            form.SelectedIndex = -1;
            form.SelectedIndexChanged += idx =>
            {
                for (int i = 0; i < rows.Count; i++) rows[i].Selected = (i == idx);
            };
            // 鼠标移入某行时清掉键盘选中，避免"两个高亮"（键盘选中 + 鼠标悬停）
            form.RowHovered += () =>
            {
                if (form.SelectedIndex < 0) return;
                form.SelectedIndex = -1;
                for (int i = 0; i < rows.Count; i++) rows[i].Selected = false;
            };

            // ===== 4. 键盘：Esc 关闭 / ↑↓ 选中 / Enter·Space 执行 =====
            // 【为什么走 ProcessCmdKey 而不是 KeyDown】菜单项是子控件，焦点可能落在
            // 某一行上（Control 的 KeyDown 不向上冒泡到窗体），且 WinForms 的
            // 方向键/Enter 会在消息预处理阶段被对话框键机制先吃掉。ProcessCmdKey
            // 是窗体级的最后一道拦截，键盘导航（↑↓/Enter/Esc）在这里最可靠。
            form.KeyHandler = (keyData) =>
            {
                Keys key = keyData & Keys.KeyCode;
                switch (key)
                {
                    case Keys.Escape:
                        form.Close();
                        return true;
                    case Keys.Down:
                        form.MoveSelection(1, rows);
                        return true;
                    case Keys.Up:
                        form.MoveSelection(-1, rows);
                        return true;
                    case Keys.Enter:
                    case Keys.Space:
                        {
                            int idx = form.SelectedIndex;
                            if (idx < 0 || idx >= rows.Count) return false;
                            // 禁用项不允许键盘执行（与鼠标一致）
                            if (rows[idx].Enabled && rows[idx].Item != null)
                                Activate(form, rows[idx].Item);
                            return true;
                        }
                }
                return false;
            };

            // ===== 5. 失焦关闭 + 关闭释放 =====
            // 【字体所有权】行控件继承窗体字体（借用引用），窗体 Dispose 不会释放 Font；
            // 只有 ownsMenuFont=true（本菜单自建副本）时才在这里手动释放，绝不碰宿主引用。
            form.Deactivate += (s, e) => { try { form.Close(); } catch { } };
            form.FormClosed += (s, e) =>
            {
                try { form.Dispose(); } catch { }
                if (ownsMenuFont) { try { menuFont.Dispose(); } catch { } }
            };

            // ===== 6. 弹出位置：按钮下方 4px 左对齐；越界翻到上方/向左收 =====
            Point topLeft = host.PointToScreen(new Point(0, host.Height + 4));
            Rectangle wa = Screen.FromControl(host).WorkingArea;
            if (topLeft.X + card.Width > wa.Right)
                topLeft.X = Math.Max(wa.Left, wa.Right - card.Width);
            if (topLeft.Y + card.Height > wa.Bottom)
            {
                Point hostTop = host.PointToScreen(new Point(0, 0));
                topLeft.Y = Math.Max(wa.Top, hostTop.Y - card.Height - 4);
            }
            form.Location = topLeft;

            // owner 传主窗体：主窗体最小化时菜单跟着藏、任务栏不单独出现一项。
            // 【TopMost 必须显式设置】登录框由 KxFrostDialog 套毛玻璃遮罩打开，它的
            // owner 是遮罩窗；owned 菜单可能被遮罩/弹窗压住（用户看到"点箭头没反应"）。
            // V2.18.69 起遮罩不再置顶，但菜单置顶仍是最稳做法：失焦即关，不影响切应用。
            if (topMost) form.TopMost = true;
            Form owner = host.FindForm();
            if (owner != null && !owner.IsDisposed) form.Show(owner);
            else form.Show();
            // 【必须显式激活】Show(owner) 之后焦点仍在主窗体上（WinForms 非模态窗
            // 不保证抢焦点），此时按 ↑/↓/Enter 全被主窗体吃掉、菜单毫无反应。
            // 菜单一旦成为活动窗口：① 键盘导航可用；② 用户点别处时菜单失焦自动关闭
            // （Deactivate 已接线，这就是"点外面收起"的正常菜单行为）。
            try { form.Activate(); } catch { }
        }

        /// <summary>点击/回车执行一项：先关菜单再执行业务（与系统菜单行为一致）。</summary>
        private static void Activate(Form form, DropdownMenuItem item)
        {
            try { if (form != null && !form.IsDisposed) form.Close(); } catch { }
            try { if (item != null && item.Click != null) item.Click(); } catch { }
        }

        /// <summary>卡片 1px 描边（画在 Region 内侧，圆弧不会被硬裁出断口）。</summary>
        private static void PaintCardBorder(Form form, PaintEventArgs e)
        {
            if (form == null || form.ClientSize.Width <= 2 || form.ClientSize.Height <= 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = UiRound.RoundStrokePath(
                form.ClientSize.Width, form.ClientSize.Height, false, CornerRadius))
            using (var pen = new Pen(AppTheme.Border, 1f))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        /// <summary>悬停行底色：浅色=白底混 10% 品牌蓝；深色=深灰底混 30% 蓝（更醒目）。</summary>
        private static Color ResolveHotBack()
        {
            return Blend(AppTheme.Surface, AppTheme.PrimaryBlue, AppTheme.IsDark ? 0.30f : 0.10f);
        }

        /// <summary>悬停行文字色：浅色=品牌蓝；深色=亮蓝（深底上纯蓝对比度不够）。</summary>
        private static Color ResolveHotText()
        {
            return AppTheme.IsDark ? Color.FromArgb(120, 190, 245) : AppTheme.PrimaryBlue;
        }

        /// <summary>
        /// 解析菜单实际使用的字体（V2.18.30）：宿主按钮字体 ≥10pt 就直接沿用，
        /// 否则派生"同字体族 + 同字重 + 10pt"的副本。
        /// <para>【为什么要放大】标题栏按钮是 9pt，96 DPI 下只有 12px；菜单行高 34px，
        /// 12px 字放在中间四周留白很多，视觉上"小一号 + 笔画细"。菜单是用户要先看清
        /// 再点的文字，10pt（约 13px，与主窗体默认字体同档）明显更实。</para>
        /// <para>【所有权】返回宿主引用时调用方不能 Dispose；返回副本时由调用方负责释放
        /// （<see cref="Show"/> 用 ReferenceEquals 记录 ownsMenuFont）。</para>
        /// </summary>
        private static Font ResolveMenuFont(Font hostFont)
        {
            if (hostFont == null)
                return new Font("Microsoft YaHei", MinMenuFontPointSize);
            if (hostFont.SizeInPoints >= MinMenuFontPointSize)
                return hostFont;   // 借用引用：调用方不释放
            return new Font(hostFont.FontFamily, MinMenuFontPointSize,
                hostFont.Style, GraphicsUnit.Point);
        }

        /// <summary>
        /// 按底色亮度选一个保证可读的文字色（V2.18.26）。
        /// <para>【为什么按亮度而不按主题】现场出现过"白卡片 + 浅灰字"：卡片底色与文字色
        /// 各自按 AppTheme 取值，一旦取值时刻不同（或主题在菜单打开后被切换），就会凑成
        /// 一对低对比度组合。改成只看**这一行实际铺的底色**，亮底给深字、暗底给亮字，
        /// 任何主题/时序组合下都不会再出现"看不清"。</para>
        /// <para>阈值 0.5 是感知亮度（0.299R+0.587G+0.114B 归一化），中灰附近偏保守。</para>
        /// <para>V2.18.30 文字色加深一档（38,50,62 → 28,37,48）：配合 10pt 字号，
        /// 白底上笔画更实、不再发灰。</para>
        /// </summary>
        /// <param name="background">该行实际铺的底色</param>
        /// <param name="muted">true=次要文字（禁用项），对比度略降但仍可读</param>
        private static Color ContrastFore(Color background, bool muted)
        {
            double lum = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
            bool light = lum >= 0.5;
            if (light)
                return muted ? Color.FromArgb(110, 110, 110) : Color.FromArgb(28, 37, 48);
            return muted ? Color.FromArgb(160, 165, 172) : Color.FromArgb(242, 244, 247);
        }

        /// <summary>按比例把 tint 混进 baseColor（k=0 返回 base，k=1 返回 tint）。</summary>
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

        // ────────────── 内部类 ──────────────

        /// <summary>
        /// 弹出卡片窗体：只多做一个"系统投影"（CS_DROPSHADOW）。
        /// <para>无边框窗默认没有阴影，卡片贴在主界面背景上"发平"；加系统投影后
        /// 有轻微浮起感，与"菜单是浮层"的心智一致。阴影跟随 Region 形状绘制，
        /// 圆角处也是圆的。</para>
        /// </summary>
        private sealed class PopupCardForm : Form
        {
            /// <summary>当前键盘选中行索引（-1=无；行索引按"可见普通项"计，不含分隔线）。</summary>
            private int _selectedIndex = -1;

            /// <summary>键盘选中变更（参数=行索引）。</summary>
            public event Action<int> SelectedIndexChanged;

            /// <summary>鼠标移入任意行（用于清除键盘选中，避免双高亮）。</summary>
            public event Action RowHovered;

            /// <summary>
            /// 窗体级按键处理（由 <see cref="Show"/> 装配；返回 true 表示已消费）。
            /// <para>用 <see cref="ProcessCmdKey"/> 而非 KeyDown：菜单行是子控件，
            /// 方向键/Enter 在子控件上不一定冒泡到窗体，且 Tab/方向键属"对话框键"，
            /// 会在消息预处理阶段先被吃掉——ProcessCmdKey 是窗体级最后一道拦截。</para>
            /// </summary>
            public Func<Keys, bool> KeyHandler;

            /// <summary>键盘命令拦截（Esc/↑/↓/Enter/Space 全部走这里）。</summary>
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                Func<Keys, bool> h = KeyHandler;
                if (h != null)
                {
                    try { if (h(keyData)) return true; }
                    catch { /* 菜单项执行异常不能把按键流程带崩 */ }
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            public int SelectedIndex
            {
                get { return _selectedIndex; }
                set
                {
                    if (_selectedIndex == value) return;
                    _selectedIndex = value;
                    Action<int> h = SelectedIndexChanged;
                    if (h != null) h(value);
                }
            }

            /// <summary>通知窗体"鼠标进了某行"（由 DropdownRow.OnMouseEnter 调）。</summary>
            public void NotifyRowHovered()
            {
                Action h = RowHovered;
                if (h != null) h();
            }

            /// <summary>键盘上下移动选中（跳过禁用项？不跳——禁用项可选中但不可执行，视觉上更连续）。</summary>
            public void MoveSelection(int delta, List<DropdownRow> rows)
            {
                if (rows == null || rows.Count == 0) return;
                int idx = _selectedIndex + delta;
                if (idx < 0) idx = 0;
                if (idx >= rows.Count) idx = rows.Count - 1;
                SelectedIndex = idx;
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ClassStyle |= 0x00020000;   // CS_DROPSHADOW：系统投影
                    return cp;
                }
            }
        }

        /// <summary>
        /// 菜单中的一行（普通项或分隔线）。自绘：透明底（露出卡片底色）+
        /// 悬停/选中的浅蓝圆角高亮 + 左对齐文字。
        /// </summary>
        private sealed class DropdownRow : Control
        {
            /// <summary>本行被点击（仅普通项；由 MenuForm 接业务动作）。</summary>
            public event EventHandler Activated;

            private readonly bool _separator;
            private bool _hovered;
            private bool _selected;

            public DropdownRow(bool separator)
            {
                _separator = separator;
                SetStyle(ControlStyles.UserPaint
                          | ControlStyles.AllPaintingInWmPaint
                          | ControlStyles.OptimizedDoubleBuffer
                          | ControlStyles.ResizeRedraw
                          | ControlStyles.SupportsTransparentBackColor, true);
                // 【V2.18.26 修"文字看不清"】原实现用 Color.Transparent 让卡片底色透上来，
                // 但透明绘制依赖父窗体的 OnPaintBackground 配合——无边框 Form + Region 裁剪
                // 时它并不总是生效，失效就露出系统浅灰白，而文字仍按当前主题取色
                // （深色主题给 220 浅灰）→ 白底浅灰字，几乎看不清。
                // 现在改为：行自己铺卡片底色（与 PopupCardForm.BackColor 同源），
                // 不再依赖透明透传，任何主题下"底色/文字"都出自同一时刻的同一套配色。
                BackColor = AppTheme.Surface;
                TabStop = false;
            }

            /// <summary>对应的菜单项（供键盘执行时取动作；分隔线为 null）。</summary>
            public DropdownMenuItem Item { get; set; }

            /// <summary>键盘选中态（与鼠标悬停共用一套高亮绘制）。</summary>
            public bool Selected
            {
                get { return _selected; }
                set
                {
                    if (_selected == value) return;
                    _selected = value;
                    Invalidate();
                }
            }

            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                Invalidate();
            }

            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                if (_separator) return;
                _hovered = true;
                Invalidate();
                // 通知窗体清掉键盘选中（避免键盘选中 + 鼠标悬停两个高亮同时亮）
                PopupCardForm f = FindForm() as PopupCardForm;
                if (f != null) f.NotifyRowHovered();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (!_hovered) return;
                _hovered = false;
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                // 只认左键、只认"按下和松开都在本行内"（Control 的 Click 机制标准行为；
                // 这里显式触发，保证与键盘 Enter 走同一个 Activate 入口）。
                if (_separator || !Enabled || e.Button != MouseButtons.Left) return;
                if (!ClientRectangle.Contains(e.Location)) return;
                EventHandler h = Activated;
                if (h != null) h(this, EventArgs.Empty);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // 【V2.18.30 改回 ClearType】旧注释"自绘区域用灰度抗锯齿防彩色毛边"的前提
                // 已经不存在：V2.18.26 起行控件先铺**不透明**底色，ClearType 子像素渲染
                // 不会与透明像素混合出彩色毛边。ClearTypeGridFit 让系统按 ClearType 渲染
                // （TextRenderer 走 GDI，最终取系统字体平滑设置），小字号笔画更实。
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                // 【V2.18.26】先自己铺卡片底色（不依赖透明透传，见构造函数注释）。
                // 用 BackColor 而非 AppTheme.Surface：构造函数已按打开时主题赋值，
                // 这里保持一致，避免"底色/文字取到不同时刻主题"的白底浅灰字。
                using (var back = new SolidBrush(BackColor))
                {
                    g.FillRectangle(back, ClientRectangle);
                }

                if (_separator)
                {
                    // 分隔线：左右缩进 16px，1px 居中细线，颜色跟随主题边框色。
                    using (var pen = new Pen(AppTheme.Border, 1f))
                    {
                        int lineY = Height / 2;
                        g.DrawLine(pen, 16, lineY, Math.Max(17, Width - 16), lineY);
                    }
                    return;
                }

                bool hot = Enabled && (_hovered || _selected);

                // 高亮：圆角矩形内缩 2px（不与行边界/卡片圆角相切），浅蓝底。
                Rectangle hb = Rectangle.Inflate(ClientRectangle, -2, -2);
                if (hot && hb.Width > 4 && hb.Height > 4)
                {
                    using (GraphicsPath path = UiRound.RoundPath(hb, false, RowHighlightRadius))
                    using (var brush = new SolidBrush(ResolveHotBack()))
                    {
                        g.FillPath(brush, path);
                    }
                }

                // 【V2.18.26 修"文字看不清"】不再依赖"主题状态与卡片底色同步"这个前提——
                // 现场出现过白卡片配浅灰字（底色取自浅色 Surface、文字却按深色 TextPrimary 取），
                // 根因是两者在不同时刻/不同路径取值。这里改为**按实际底色亮度选字色**：
                // 亮底用深字、暗底用亮字，任何主题组合下都保证可读。
                Color fore = !Enabled
                    ? ContrastFore(BackColor, true)      // 禁用：仍偏灰，但保证能看清
                    : (hot ? ResolveHotText() : ContrastFore(BackColor, false));
                Rectangle textRect = new Rectangle(
                    TextLeftPadding, 0,
                    Math.Max(1, Width - TextLeftPadding - TextRightPadding), Height);
                TextRenderer.DrawText(g, Text ?? string.Empty, Font, textRect, fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPrefix);
            }
        }
    }
}
