// =========================================================================
// DtpClickAnywhere：让 DateTimePicker「点整块都弹出日期 + 时钟选择卡片」
//
// 【为什么需要它（两轮需求演进）】
//   · 第一轮（V2.18.60）：用户实拍"点击整个控件都弹出日期+时钟选择框"。
//     原生 DateTimePicker（DTM 控件）只有右侧 17px 小箭头能展开，点中间文字
//     只是"选中某一段数字"。当时用 `BeginInvoke + PostMessage` 补发 `F4`
//     （DTM 官方"展开下拉"快捷键）让点文字区也能弹。
//   · 第二轮（V2.18.61）：用户实拍"我不只是要日期，我还要有时钟，可以选择具体时间"。
//     **`F4` 只能弹月历，月历里没有时/分选择**——这是原生控件的硬限制，补发快捷键
//     解决不了。故改为弹出自己画的「日历 + 时钟」卡片（见
//     `Controls/DateTimePickerPopup.cs`）。
//
// 【为什么必须子类化（NativeWindow）而不是只订阅 MouseDown】
//   只订阅 MouseDown 无法阻止原生控件**自己**在箭头区弹月历——那样会出现
//   "点文字区弹我们的卡片（有时间）、点箭头弹原生月历（没时间）"两套面板并存，
//   用户会以为功能坏了。必须拦在消息层：吞掉 `WM_LBUTTONDOWN`，原生就不会
//   进入"展开月历"分支，点击任意位置都只弹同一张卡片。
//
// 【三条实现红线】
//   ① **必须 try/catch 兜底放行**：卡片构造失败（极端字体/句柄问题）时调
//      `base.WndProc(ref m)` 让原生照常弹月历——宁可退回旧行为，也不能让用户
//      "点了没反应、连日期都选不了"。
//   ② **吞掉 WM_LBUTTONDOWN 前先 `Focus()`**：消息被吞后 Windows 不会给控件焦点，
//      不手动聚焦会导致"点完卡片，键盘还停在别的控件上"。
//   ③ **只拦 WM_LBUTTONDOWN，不拦 UP/DBLCLK**：只拦按下就够了（原生展开月历
//      是在按下时决策的）；连 UP 一起吞会让控件收不到完整的点击周期，
//      部分系统上表现为"按下后控件高亮卡住"。
//
// 【线程】UI 线程调用（涉及窗口句柄与消息）。
// =========================================================================

using System;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using IrisVision.Controls;

namespace IrisVision.Utils
{
    /// <summary>
    /// 让 <see cref="DateTimePicker"/> 点整块都弹出「日期 + 时钟」选择卡片（V2.18.60 引入，V2.18.61 升级）。
    /// <para>原生 DateTimePicker 只有右侧 17px 小箭头能展开、且月历里没有时/分；
    /// 本类把点击接到 <see cref="DateTimePickerPopup"/> 的自绘卡片上。</para>
    /// <para>用法：<c>DtpClickAnywhere.Attach(dateTimePicker)</c>（幂等，重复调用不会重复挂接）。</para>
    /// </summary>
    public static class DtpClickAnywhere
    {
        /// <summary>鼠标左键按下（原生在这里决定"是否展开月历"，故在此拦截）。</summary>
        private const int WM_LBUTTONDOWN = 0x0201;

        /// <summary>
        /// 每个 DateTimePicker 的挂接状态（含子类化句柄）。
        /// <para>用 <see cref="ConditionalWeakTable{TKey,TValue}"/>：dtp 被释放后记录自动消失，
        /// 不需要手动清理，也不会拖住控件（比静态字典安全）。</para>
        /// </summary>
        private static readonly ConditionalWeakTable<DateTimePicker, Hook> Hooks
            = new ConditionalWeakTable<DateTimePicker, Hook>();

        /// <summary>单个控件的挂接信息。</summary>
        private sealed class Hook
        {
            /// <summary>子类化对象（拦截 WM_LBUTTONDOWN）。</summary>
            public DtpSubclass Subclass;

            /// <summary>是否已挂接成功（供 <see cref="IsAttached"/> 断言）。</summary>
            public bool Attached;
        }

        /// <summary>
        /// 给 DateTimePicker 挂"点整块弹日期+时钟卡片"。
        /// <para>幂等：同一控件重复调用只挂一次（第二次直接返回）。</para>
        /// <para>失败（控件为 null / 已释放 / 句柄未创建）静默忽略——这只是便利功能，
        /// 绝不影响用户继续用键盘或原生箭头选日期。</para>
        /// </summary>
        public static void Attach(DateTimePicker dtp)
        {
            if (dtp == null || dtp.IsDisposed) return;

            Hook existing;
            if (Hooks.TryGetValue(dtp, out existing) && existing.Attached) return;   // 已挂接，幂等返回

            // 句柄还没创建时先等它创建（构造期调用很常见：设计器/代码 new 完立刻 Attach）
            if (!dtp.IsHandleCreated)
            {
                EventHandler onHandleCreated = null;
                onHandleCreated = (s, e) =>
                {
                    try
                    {
                        dtp.HandleCreated -= onHandleCreated;
                        Attach(dtp);   // 句柄就绪后重试（此时已能子类化）
                    }
                    catch { /* 控件在等待期间被销毁：忽略 */ }
                };
                dtp.HandleCreated += onHandleCreated;
                // 先登记一个"未完成"的占位，避免多次调用重复挂 HandleCreated
                var pending = new Hook { Attached = false };
                try { Hooks.Remove(dtp); } catch { }
                try { Hooks.Add(dtp, pending); } catch { }
                return;
            }

            var hook = new Hook();
            try
            {
                hook.Subclass = new DtpSubclass(dtp);
                hook.Subclass.AssignHandle(dtp.Handle);
                hook.Attached = true;
            }
            catch (Exception ex)
            {
                // 子类化失败不影响原有功能（原生箭头照常可用）
                LogHelper.Warn("日期框点击扩展挂接失败（不影响原生选日期）：" + ex.Message);
                hook.Attached = false;
            }

            try { Hooks.Remove(dtp); } catch { }
            try { Hooks.Add(dtp, hook); } catch { }

            // 控件销毁时释放子类化（不释放会让 NativeWindow 持有已销毁句柄）
            dtp.Disposed += (s, e) =>
            {
                try
                {
                    Hook h;
                    if (Hooks.TryGetValue(dtp, out h) && h != null && h.Subclass != null)
                        h.Subclass.ReleaseHandle();
                }
                catch { }
                try { Hooks.Remove(dtp); } catch { }
                // 卡片若还开着，一并收起（否则会留下一个孤立的无主窗口）
                try { DateTimePickerPopup.CloseFor(dtp); } catch { }
            };
        }

        /// <summary>是否已给该控件挂接过（供回归探针断言，不影响运行逻辑）。</summary>
        public static bool IsAttached(DateTimePicker dtp)
        {
            if (dtp == null) return false;
            Hook h;
            return Hooks.TryGetValue(dtp, out h) && h != null && h.Attached;
        }

        /// <summary>
        /// 子类化窗口过程：吞掉左键按下 → 弹"日期 + 时钟"卡片。
        /// <para>见类头注释"三条实现红线"（失败放行 / 先聚焦 / 只拦 DOWN）。</para>
        /// </summary>
        private sealed class DtpSubclass : NativeWindow
        {
            private readonly DateTimePicker _dtp;

            public DtpSubclass(DateTimePicker dtp)
            {
                _dtp = dtp;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_LBUTTONDOWN && _dtp != null && !_dtp.IsDisposed && _dtp.Enabled)
                {
                    try
                    {
                        // ① 先聚焦：消息被吞后系统不会给控件焦点（红线②）
                        try { _dtp.Focus(); } catch { }

                        // ② 弹自绘卡片（含时/分）。若已开着，Show 内部按"再点一次=收起"处理。
                        DateTimePickerPopup.Show(_dtp);

                        // ③ 吞掉本次按下：原生就不会再展开"没有时间选择的月历"（红线③）
                        return;
                    }
                    catch (Exception ex)
                    {
                        // 红线①：卡片出问题必须放行原生行为，绝不能"点了没反应"
                        LogHelper.Warn("日期时间卡片弹出失败，回退原生月历：" + ex.Message);
                        // 落到下面 base.WndProc，让原生照常展开
                    }
                }

                base.WndProc(ref m);
            }
        }
    }
}
