// =========================================================================
// UiLayout：屏幕适配统一入口（V2.18.42 新增）
//
// 【干什么】把"窗体尺寸/位置随屏幕变化"收敛到本文件一处，宿主代码不各写一套：
//   ① ScaleFor      —— 按工作区与设计尺寸算等比缩放比（纯函数，可单测）；
//   ② FitDialog     —— 弹窗按缩放比等比放大/缩小，并在所属屏幕居中；
//   ③ FillWorkingArea —— 主窗体铺满工作区（不盖任务栏）；
//   ④ ClampToScreen —— 兜底：窗体比屏幕还大时压进工作区。
//
// 【为什么用"整窗 Scale"而不是逐控件改 TableLayoutPanel】
//   · 本工程 14 个弹窗的内部控件是按设计尺寸绝对定位的（设计器生成）。
//     逐个改 TableLayoutPanel 要重排上百个控件，且 .opencode/skills/irisvision-test
//     的 391 条 UI 探针大量断言固定坐标/尺寸，重排必然大面积回归，
//     收益却不比整体等比缩放高（用户要的是"比例跟随屏幕"，不是"重画 UI"）。
//   · WinForms 的 Control.Scale(SizeF) 会把**控件位置+尺寸+嵌套容器**
//     按比例一次性缩放（含 Margin/Padding），且保留所有事件/数据绑定，
//     是"整窗等比放大"最稳的手段。
//   · 主窗体窗口矩阵、报表表格本身是 TableLayoutPanel / Dock 布局，
//     它们随容器自适应，不需要也不应该再被 Scale（Scale 只影响固定像素部分）。
//
// 【红线（改前必读，违反必出回归）】
//   ① FitDialog 必须在 UiRound.MakeFormRound **之后**调用：
//      MakeFormRound 会给无标题栏弹窗"无损增高 32px"（去系统边框 + 自绘标题栏），
//      先缩放再增高会让"设计基准"算错，最终弹窗比预期高 32px。
//   ② Scale 前必须清空 MinimumSize/MaximumSize：WinForms 的 SetBoundsCore
//      会按尺寸约束钳位，缩放比例会被悄悄改掉（实测：设了 MinimumSize 的窗体
//      只放大到一半就停住，内部控件却已经按目标比例缩放了 → 内容被裁）。
//   ③ 缩放后圆角 Region 必须按新尺寸重建：MakeFormRound 已订阅 Shown/Resize
//      重建，所以本类只要保证"在它之后调用"就天然安全，**不要**自己再动 Region。
//   ④ 字体不参与 Control.Scale（它只缩放位置/尺寸）→ MaxScale 封顶 1.25，
//      否则会出现"大按钮小字"的视觉失真；MinScale 兜底 0.80（9pt→7.2pt 仍可读）。
//   ⑤ 适配只在构造期做一次 + Shown 兜底一次，**禁止订阅 Resize 反复 Scale**
//      （每次 Resize 都乘一次比例 → 窗体越拖越大，是指数级的）。
//
// 【线程】UI 线程调用（涉及控件布局与屏幕 API）。
// =========================================================================

using System;
using System.Drawing;
using System.Windows.Forms;

namespace IrisVision.Utils
{
    /// <summary>
    /// IrisVision 屏幕适配统一入口（V2.18.42）。
    /// <para>口径：以窗体"设计尺寸"为基准，按所在屏幕工作区等比缩放；
    /// 大屏最多放大 25%，小屏最多缩小 20%，再小就压进工作区交给内部滚动容器兜底。</para>
    /// </summary>
    public static class UiLayout
    {
        /// <summary>
        /// 等比缩放**下限**（0.80 = 最多缩小 20%）。
        /// <para>为什么不让它无限缩小：<c>Control.Scale</c> 不缩放字体，缩太多会变成
        /// "小框大字的反面——大框小字"，而且 9pt 字在 0.7 倍时只剩 6.3pt，现场看不清。
        /// 真遇到比这还小的屏幕，由 <see cref="ClampToScreen(Form)"/> 压进工作区，
        /// 内部 AutoScroll 容器自己出滚动条。</para>
        /// </summary>
        public const float MinScale = 0.80f;

        /// <summary>
        /// 等比缩放**上限**（1.25 = 最多放大 25%）。
        /// <para>为什么封顶：缩放只动控件尺寸、不动字体，放太大就变成"大按钮小字"，
        /// 1920×1080 → 2560×1440 已经能放大到 1.25，再大屏（4K）保持 1.25 也可读。</para>
        /// </summary>
        public const float MaxScale = 1.25f;

        /// <summary>
        /// 工作区四周留白比例（每边 2%）。
        /// <para>为什么留白：① 避免窗体贴死屏幕边缘（圆角/阴影会被切）；
        /// ② 任务栏自动隐藏时工作区会短暂变化，留白能吸收抖动；
        /// ③ 与原"主窗体铺满工作区"的视觉基本一致（主窗体现在改为启动即最大化，
        /// 由系统铺满工作区；弹窗仍按本留白居中，四周能看到桌面）。</para>
        /// </summary>
        public const float ScreenMargin = 0.02f;

        // ==================================================================
        // 屏幕工作区
        // ==================================================================

        /// <summary>
        /// 取窗体应归属的屏幕工作区（已扣除任务栏）。
        /// <para>优先级：<b>Owner 所在屏</b> → 窗体自身所在屏 → 主屏。
        /// 弹窗在构造期还没显示、Owner 也可能还没赋值，此时只能回退主屏；
        /// 显示后 <see cref="FitDialog"/> 的 Shown 兜底会按真实所在屏再校一次。</para>
        /// </summary>
        public static Rectangle WorkingArea(Form form)
        {
            try
            {
                // ① 弹窗跟随 owner：MainForm 在副屏时，弹窗也必须开在副屏，
                //    否则用户点了按钮却要在另一块屏上找窗口。
                Form owner = form != null ? form.Owner : null;
                if (owner != null && !owner.IsDisposed && owner.IsHandleCreated)
                    return Screen.FromControl(owner).WorkingArea;

                // ② 窗体自身已经显示：跟随自身所在屏。
                if (form != null && !form.IsDisposed && form.IsHandleCreated && form.Visible)
                    return Screen.FromControl(form).WorkingArea;
            }
            catch { /* 屏幕 API 失败只影响居中，不拦弹窗 */ }

            // ③ 兜底主屏（构造期最常见的情况）。
            Screen primary = Screen.PrimaryScreen;
            return primary != null
                ? primary.WorkingArea
                : new Rectangle(0, 0, 1024, 768); // 极端兜底（无显示器/远程会话异常）
        }

        // ==================================================================
        // 缩放比
        // ==================================================================

        /// <summary>
        /// 按工作区与设计尺寸算等比缩放比（纯函数，回归用例可直测）。
        /// <para>算法：可用宽高各除设计宽高取<b>较小者</b>（保证两个方向都放得下），
        /// 再夹到 [<see cref="MinScale"/>, <see cref="MaxScale"/>]。</para>
        /// <para>为什么取较小者：只要有一个方向放不下就会溢出屏幕（宁可整体略小，
        /// 也不能横向或纵向被切）。</para>
        /// </summary>
        /// <param name="workArea">屏幕工作区（已扣任务栏）。</param>
        /// <param name="designSize">窗体设计尺寸（客户区，含自绘标题栏）。</param>
        /// <returns>缩放比，恒在 [MinScale, MaxScale] 区间内。</returns>
        public static float ScaleFor(Rectangle workArea, Size designSize)
        {
            if (designSize.Width <= 0 || designSize.Height <= 0) return 1f;
            if (workArea.Width <= 0 || workArea.Height <= 0) return 1f;

            // 可用区 = 工作区去掉四周留白
            float usableW = workArea.Width * (1f - ScreenMargin * 2f);
            float usableH = workArea.Height * (1f - ScreenMargin * 2f);

            // 宽、高两个方向都要放得下 → 取较小比例
            float fit = Math.Min(usableW / designSize.Width, usableH / designSize.Height);
            return ClampScale(fit);
        }

        /// <summary>把任意比例夹进 [MinScale, MaxScale]（对外暴露，便于测试与调用方复用）。</summary>
        public static float ClampScale(float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f) return 1f;
            if (scale < MinScale) return MinScale;
            if (scale > MaxScale) return MaxScale;
            return scale;
        }

        // ==================================================================
        // 弹窗适配
        // ==================================================================

        /// <summary>
        /// 弹窗屏幕适配：按当前客户区为设计基准等比缩放，并居中到所属屏幕。
        /// <para><b>调用时机</b>：窗体构造末尾、<see cref="UiRound.MakeFormRound"/> 之后
        /// （见类注释红线①）。</para>
        /// <para><b>设计基准</b>：不传 <paramref name="designSize"/> 时取调用瞬间的
        /// <c>ClientSize</c>——此时 InitializeComponent 已完成、MakeFormRound 已补过
        /// 32px 标题栏，正是"设计稿最终尺寸"。</para>
        /// <para><b>幂等性</b>：不幂等。调用两次会按第二次的 ClientSize 再算比例
        /// （第二次比例≈1.0，实际不会继续放大），但不要依赖这一点——只调一次。</para>
        /// </summary>
        /// <param name="form">目标弹窗。</param>
        /// <param name="designSize">
        /// 设计尺寸（可选）。传 null = 用当前 ClientSize 当基准。
        /// 显式传值适用于"构造期已经改过尺寸"的场景（如 DeveloperModeForm 压高）。
        /// </param>
        public static void FitDialog(Form form, Size? designSize = null)
        {
            FitDialog(form, designSize, WorkingArea(form));

            // ④ Shown 兜底：构造期只能按主屏算（Owner 未赋值、窗体未显示），
            //    显示后按真实所在屏再校一次。只居中/夹紧、**不再 Scale**
            //    （避免二次缩放叠加），见类注释红线③。
            if (form != null && !form.IsDisposed)
            {
                form.Shown += (s, e) =>
                {
                    try
                    {
                        if (form.IsDisposed) return;
                        Rectangle real = WorkingArea(form);
                        CenterInWorkingArea(form, real);
                        ClampToScreen(form, real);
                    }
                    catch { }
                };
            }
        }

        /// <summary>
        /// 弹窗屏幕适配（**显式指定工作区**版本）。
        /// <para>用于回归测试与特殊场景：调用方可传入模拟工作区（如 1366×768）验证
        /// 各弹窗在目标分辨率下的实际尺寸，不必真的改显示器分辨率。</para>
        /// <para>生产代码请用 <see cref="FitDialog(Form, Size?)"/>，它会自动解析所属屏幕。</para>
        /// </summary>
        /// <param name="form">目标弹窗。</param>
        /// <param name="designSize">设计尺寸（null = 当前 ClientSize）。</param>
        /// <param name="workArea">目标工作区（已扣任务栏）。</param>
        public static void FitDialog(Form form, Size? designSize, Rectangle workArea)
        {
            if (form == null || form.IsDisposed) return;
            try
            {
                Size design = designSize ?? form.ClientSize;
                if (design.Width <= 0 || design.Height <= 0) return;

                Rectangle wa = workArea;
                float scale = ScaleFor(wa, design);

                // ① 等比缩放（先解除尺寸约束，见类注释红线②）
                if (Math.Abs(scale - 1f) > 0.005f)
                {
                    Size oldMin = form.MinimumSize;
                    Size oldMax = form.MaximumSize;
                    form.MinimumSize = Size.Empty;
                    form.MaximumSize = Size.Empty;
                    try
                    {
                        form.Scale(new SizeF(scale, scale));
                    }
                    finally
                    {
                        // 【V2.18.42 关键】最小尺寸必须**跟着缩放**再恢复：
                        // 若原样恢复 900×560，小屏上缩出来的 864×544 会被
                        // SetBoundsCore 立刻钳回 900×560 → 又溢出屏幕（ReportForm 实测）。
                        if (!oldMin.IsEmpty)
                        {
                            form.MinimumSize = new Size(
                                Math.Max(1, (int)Math.Round(oldMin.Width * scale)),
                                Math.Max(1, (int)Math.Round(oldMin.Height * scale)));
                        }
                        form.MaximumSize = oldMax;
                    }
                }

                // ② 居中到所属屏幕
                CenterInWorkingArea(form, wa);

                // ③ 兜底：缩到下限仍超出工作区 → 压进工作区
                //    （内部有 AutoScroll 的容器会自己出滚动条，见各窗体约定）
                ClampToScreen(form, wa);
            }
            catch (Exception ex)
            {
                // 适配失败绝不能拦弹窗使用——退回原始尺寸即可。
                LogHelper.Warn("弹窗屏幕适配失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>把窗体居中到指定工作区（超出时贴左上角，不产生负坐标）。</summary>
        public static void CenterInWorkingArea(Form form, Rectangle workArea)
        {
            if (form == null || form.IsDisposed) return;
            try
            {
                form.StartPosition = FormStartPosition.Manual;
                int x = workArea.X + (workArea.Width - form.Width) / 2;
                int y = workArea.Y + (workArea.Height - form.Height) / 2;
                form.Location = new Point(
                    Math.Max(workArea.X, x),
                    Math.Max(workArea.Y, y));
            }
            catch { }
        }

        // ==================================================================
        // 兜底：压进工作区
        // ==================================================================

        /// <summary>按窗体所属屏幕把窗体压进工作区（等于 <see cref="ClampToScreen(Form, Rectangle)"/> 的便捷重载）。</summary>
        public static void ClampToScreen(Form form)
        {
            ClampToScreen(form, WorkingArea(form));
        }

        /// <summary>
        /// 窗体比工作区还大时，把客户区压进工作区（四周保留 <see cref="ScreenMargin"/>）。
        /// <para><b>为什么不直接拒绝/报错</b>：现场工控机可能是 1024×768，
        /// 而 DeveloperModeForm 设计高 1000——压到 700 多虽然挤，但配上页内
        /// AutoScroll 至少所有按钮都点得到，比"底部按钮在屏幕外点不到"强得多。</para>
        /// <para><b>只压不改布局</b>：本方法只调整窗体客户区，具体哪个容器出滚动条
        /// 由各窗体自己的 Dock/AutoScroll 决定（见各窗体的屏幕适配注释）。</para>
        /// </summary>
        public static void ClampToScreen(Form form, Rectangle workArea)
        {
            if (form == null || form.IsDisposed) return;
            try
            {
                if (workArea.Width <= 0 || workArea.Height <= 0) return;

                int maxW = (int)Math.Floor(workArea.Width * (1f - ScreenMargin * 2f));
                int maxH = (int)Math.Floor(workArea.Height * (1f - ScreenMargin * 2f));
                if (maxW < 64) maxW = 64;
                if (maxH < 64) maxH = 64;

                // 当前非客户区尺寸（无边框窗体为 0；有边框窗体 = 标题栏+边框）
                int ncW = Math.Max(0, form.Width - form.ClientSize.Width);
                int ncH = Math.Max(0, form.Height - form.ClientSize.Height);

                int targetClientW = Math.Min(form.ClientSize.Width, maxW - ncW);
                int targetClientH = Math.Min(form.ClientSize.Height, maxH - ncH);

                // 客户区不能被压成 0 或负数
                if (targetClientW < 1) targetClientW = 1;
                if (targetClientH < 1) targetClientH = 1;

                if (targetClientW != form.ClientSize.Width || targetClientH != form.ClientSize.Height)
                {
                    // 压小时 MinimumSize 同样会拦路（SetBoundsCore 钳位）→ 临时放开，
                    // 恢复时把最小尺寸压到"不超过目标客户区"，否则一恢复又弹回大尺寸。
                    Size oldMin = form.MinimumSize;
                    if (!oldMin.IsEmpty) form.MinimumSize = Size.Empty;
                    try
                    {
                        form.ClientSize = new Size(targetClientW, targetClientH);
                    }
                    finally
                    {
                        if (!oldMin.IsEmpty)
                        {
                            form.MinimumSize = new Size(
                                Math.Min(oldMin.Width, Math.Max(1, targetClientW)),
                                Math.Min(oldMin.Height, Math.Max(1, targetClientH)));
                        }
                    }

                    // 压小后可能已经超出工作区右下角 → 重新贴到左上角（保证标题栏可见）
                    if (form.Right > workArea.Right || form.Bottom > workArea.Bottom)
                    {
                        form.Location = new Point(
                            Math.Max(workArea.X, Math.Min(form.Left, workArea.Right - form.Width)),
                            Math.Max(workArea.Y, Math.Min(form.Top, workArea.Bottom - form.Height)));
                    }
                }
            }
            catch { }
        }

        // ==================================================================
        // 主窗体：窗口化 / 铺满工作区
        // ==================================================================

        /// <summary>
        /// 主窗体"窗口化"尺寸（最大化前的还原尺寸），居中于工作区。
        /// <para><b>干什么</b>：主窗体启动即最大化（系统标题栏"最大化/还原"按钮可用，
        /// 见 MainForm.OnShown），用户点还原时必须有一个"窗口大小"可回。
        /// 本方法按设计客户区算：放得下 = 原设计尺寸（<b>永不放大</b>）；
        /// 放不下 = 等比缩小；四周按 <paramref name="fillRatio"/> 留出桌面，
        /// 结果在工作区居中。</para>
        /// <para><b>为什么"永不放大"</b>：还原尺寸一旦接近工作区，点还原就和最大化
        /// 没有视觉差别，用户会以为按钮没反应（V2.18.44 定案）。</para>
        /// <para><b>纯函数</b>：不读屏幕、不依赖窗体实例，回归用例可直测。</para>
        /// </summary>
        /// <param name="workArea">所在屏幕工作区（已扣任务栏）。</param>
        /// <param name="designClient">设计客户区（AutoScale 之后的 ClientSize）。</param>
        /// <param name="nonClient">非客户区尺寸（系统边框+标题栏，
        /// 取 <c>Width - ClientSize.Width</c> / <c>Height - ClientSize.Height</c>）。</param>
        /// <param name="fillRatio">还原窗口最多占工作区的比例（默认 0.92，四周留桌面）。</param>
        /// <returns>窗口化后的整窗 Bounds（含边框，已居中）。</returns>
        public static Rectangle WindowedBounds(Rectangle workArea, Size designClient, Size nonClient, float fillRatio = 0.92f)
        {
            // 参数异常时退回一个安全的默认窗口，绝不返回 0 尺寸（0 宽窗口用户拉不回来）。
            if (designClient.Width <= 0 || designClient.Height <= 0)
                designClient = new Size(1200, 800);
            if (fillRatio < 0.5f || fillRatio > 1f) fillRatio = 0.92f;
            if (workArea.Width <= 0 || workArea.Height <= 0)
                workArea = new Rectangle(0, 0, 1024, 768);

            // 整窗尺寸 = 客户区 + 系统边框；边框为负（异常）时按 0 处理。
            int fullW = designClient.Width + Math.Max(0, nonClient.Width);
            int fullH = designClient.Height + Math.Max(0, nonClient.Height);

            // 最多允许占工作区 fillRatio；只缩不放（fit ≤ 1）。
            int maxW = Math.Max(1, (int)Math.Floor(workArea.Width * fillRatio));
            int maxH = Math.Max(1, (int)Math.Floor(workArea.Height * fillRatio));
            float fit = Math.Min(1f, Math.Min(maxW / (float)fullW, maxH / (float)fullH));

            // 最小可操作尺寸兜底（再小标题栏按钮会挤在一起），但不得超出工作区。
            int w = Math.Max(320, (int)Math.Round(fullW * fit));
            int h = Math.Max(240, (int)Math.Round(fullH * fit));
            if (w > workArea.Width) w = workArea.Width;
            if (h > workArea.Height) h = workArea.Height;

            // 居中；工作区比窗口还小时贴左上（不产生负坐标）。
            int x = workArea.X + Math.Max(0, (workArea.Width - w) / 2);
            int y = workArea.Y + Math.Max(0, (workArea.Height - h) / 2);
            return new Rectangle(x, y, w, h);
        }

        /// <summary>
        /// 把窗体铺满"所在屏幕"的工作区（不盖任务栏）。
        /// <para><b>V2.18.44 起 IrisVision 主窗体已改用"启动即最大化"</b>
        /// （<c>WindowState.Maximized</c>，见 MainForm.OnShown；主窗体是
        /// <c>FormBorderStyle.FixedSingle</c>，有系统标题栏与边框，最大化由 Windows
        /// 铺满工作区、不会盖任务栏），本方法保留给<b>无边框</b>窗体/特殊场景使用。</para>
        /// <para><b>无边框窗体为什么必须用本方法而不是 Maximized</b>：无边框窗体最大化时
        /// 没有系统标题栏补偿，会盖住任务栏、把自绘标题栏顶出屏幕（V1.11.0 血泪）。</para>
        /// <para>多屏时跟随窗体当前所在屏（未显示时回退鼠标所在屏）。</para>
        /// </summary>
        public static void FillWorkingArea(Form form)
        {
            if (form == null || form.IsDisposed) return;
            try
            {
                // 窗体已经显示 → 跟随它当前所在屏（MainForm.OnShown 场景：
                // 用户把窗口拖到副屏后重铺，应该还在副屏）；
                // 窗体还没显示 → 跟随鼠标所在屏（首次启动，用户在哪块屏操作就开在哪）。
                Rectangle wa = (form.IsHandleCreated && form.Visible)
                    ? Screen.FromControl(form).WorkingArea
                    : WorkingAreaAtCursor();
                form.StartPosition = FormStartPosition.Manual;
                form.Bounds = wa;
            }
            catch (Exception ex)
            {
                LogHelper.Warn("主窗体铺满工作区失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>鼠标所在屏幕的工作区（多屏时主窗体应在用户当前操作的屏）。</summary>
        public static Rectangle WorkingAreaAtCursor()
        {
            try
            {
                return Screen.FromPoint(Cursor.Position).WorkingArea;
            }
            catch
            {
                return WorkingArea(null);
            }
        }
    }
}
