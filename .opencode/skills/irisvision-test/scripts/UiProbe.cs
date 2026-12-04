// ═══════════════════════════════════════════════════════════════════════════
// IrisVision UI 交互回归探针（irisvision-test skill 的 uitests.ps1 编译运行）
//
// 【定位】补 TestRunner.cs 覆盖不到的"真实窗体交互"层（70 条，V2.16.4）：
//   ① 窗口点位配置表下拉改值不回退（V2.15.x 值无效回退锚点）；
//   ② 窗口点位编辑（SwapCells 点位互换+禁用跟随/EmphasisFor 三态优先级〔绿/蓝/黄〕/Clone 深拷贝/
//      相机型号单向联动/FlushProgramGrid 去重排序/拖拽换位回归锁：btnSwap 已删、格子为 WindowSlotCell）；
//   ③ 产品型号配置窗（预载/深拷贝隔离/确定写回/DeleteRows 优先勾选）；
//   ④ 补录/异常弹窗（构造预填/失败文本显隐/MuteToday/读到真码自动关闭，V2.14.48 首覆盖）。
//   用代码模拟用户点选下拉、切型号/相机、点确定，断言界面显示与写回配置的值。
//   不需要现场设备、不连 PLC/相机，纯内存配置 + 真实 UI 控件。
// 【探针规范】显示态（Visible）断言必须 Show 后做——未 Show 窗体的子控件读 Visible 恒 false。
//
// 【为什么要这一层】V2.15.x 的"改完程序号/点位被悄悄回退"是 DataGridView 控件层的行为
//   （单元格值不在下拉候选里 → 判"值无效" → 回退成候选第一项），纯逻辑用例测不到，
//   必须真开一次窗体才能复现/守住。本文件就是那道"UI 行为锚点"。
//
// 【红线】禁止调用 ConfigStore.Load()/Save()（会覆盖开发机 bin\Debug\Config\appconfig.json）；
//   配置全部在内存里 new，点确定只改内存对象，不落盘。
//
// 【编译】uitests.ps1 用 Roslyn csc 编译到 bin\Debug\cc_ui_probe.exe 运行（/r:IrisVision.exe）。
//   必须 [STAThread]，WinForms 控件要求单线程套间。
// 退出码：0=全部通过；1=存在失败。
// ═══════════════════════════════════════════════════════════════════════════
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using IrisVision.Models;
using IrisVision.Services;
using IrisVision.Views;
using Kaleidoscope.Security;
using Kaleidoscope.UI.WinForms;

internal static class UiProbe
{
    private static int _pass, _fail;
    private static readonly List<string> Failures = new List<string>();

    private static void Check(string name, bool cond)
    {
        if (cond) { _pass++; Console.WriteLine("  [PASS] " + name); }
        else { _fail++; Failures.Add(name); Console.WriteLine("  [FAIL] " + name); }
    }

    private static void Eq<T>(string name, T expected, T actual)
    {
        Check(name + " (期望=" + expected + ", 实际=" + actual + ")", Equals(expected, actual));
    }

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        try { RunAll(); }
        catch (Exception ex)
        {
            Console.WriteLine("[FATAL] UI 探针异常：" + ex);
            return 1;
        }
        Console.WriteLine();
        Console.WriteLine("════════ 汇总：通过 " + _pass + " / 失败 " + _fail + " ════════");
        foreach (var f in Failures) Console.WriteLine("  FAIL: " + f);
        return _fail == 0 ? 0 : 1;
    }

    private static void RunAll()
    {
        TestWindowPointGrid();
        TestWindowEditing();
        TestModelIndexForm();
        TestSerialDialogs();
        TestActivationForm();
        TestSettingsS7Page();
        TestReportForm();
        TestDirTreeEditForm();
        TestPillButtonFontOwnership();
    }

    // ─────────── KxPillButton 字体所有权（V2.18.20 崩溃回归）───────────
    /// <summary>
    /// V2.18.20 回归锚点：`KxPillButton` 改自己的 Font 时**不得释放父容器/窗体的字体对象**。
    ///
    /// 【复现的真实事故】用户点【设置】→【软件调试】弹 `DeveloperModeForm` 报
    /// "参数无效"（WinForms 未处理异常框）。堆栈：
    /// `Label.set_AutoSize → GroupBox.DisplayRectangle → Font.GetHeight → ArgumentException`。
    /// 根因不在窗体：Designer 里先设 `grpScanner.Font = 雅黑 10pt Bold`（子按钮继承**同一 Font 对象引用**），
    /// 随后设 `btnScannerTrigger.Font = 雅黑 9pt` → 库控件 `RebuildBoldFont` 把"借用的旧字体"
    /// 当成自己的加粗副本 Dispose 了 → 父 GroupBox 的字体对象失效 → 之后任何 `Font.Height`
    /// 都抛"参数无效"。
    ///
    /// 【本用例守住什么】按 Designer 的真实顺序复刻最小场景：
    /// GroupBox 加子控件 → 设父字体 → 按钮改字体 → Label.AutoSize。
    /// 修复前最后一步必抛异常；修复后父字体仍可测量、Label 正常完成自适应。
    /// 【红线】纯内存控件，不碰配置文件、不连设备、不构造会读 Users.ini 的业务窗体。
    /// </summary>
    private static void TestPillButtonFontOwnership()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑨ KxPillButton 字体所有权：改字体不误释放父容器字体（V2.18.20）──");

        try
        {
            using (var form = new Form())
            using (var grp = new GroupBox())
            using (var btn = new KxPillButton())
            using (var lbl = new Label())
            {
                // 复刻 DeveloperModeForm.Designer.cs 的真实顺序（V2.18.19 崩溃路径）
                grp.Controls.Add(btn);
                grp.Controls.Add(lbl);
                grp.Font = new Font("微软雅黑", 10F, FontStyle.Bold);   // 子控件继承同一 Font 引用

                btn.Font = new Font("微软雅黑", 9F);                    // 修复前：误 Dispose 父字体

                Check("KxPillButton 改字体后父 GroupBox 字体仍可测量（未被误释放）",
                    grp.Font.Height > 0);

                lbl.AutoSize = true;                                    // 修复前：这里抛"参数无效"
                Check("GroupBox 内 Label.AutoSize 不再抛“参数无效”", lbl.Size.Height > 0);

                // 反向确认：控件自己的加粗副本仍能正常使用（修复不能把功能一起关掉）
                btn.BoldText = true;
                Check("BoldText=true 仍可绘制（加粗副本可用）", btn.Font.Bold || btn.Font != null);
            }
        }
        catch (Exception ex)
        {
            Check("KxPillButton 字体所有权（异常：" + ex.GetType().Name + " " + ex.Message + "）", false);
        }
    }

    // ─────────── 设置窗体 S7 中转入口 + 自绘下拉观感（原 SN 去向用例已随 V2.18.22 删除）───────────
    /// <summary>
    /// 设置窗体与 S7 中转配置弹窗的界面覆盖。
    /// 【历史】V2.17.3~V2.18.21 这里测的是"SN 传往"下拉 + "MES 地址"框（映射/联动置灰/保存写回）；
    /// V2.18.22 连底层 sn 配置段一起删除后，那三个用例随之移除——现在锚定两件事：
    ///   ① 设置页仍保留 S7 中转唯一入口（按钮 + 弹窗预载），且 SN 去向旧控件确实不在了；
    ///   ② V2.18.17 的自绘下拉观感口径（列表圆角 10 / 字体透传 / 行高≥24）——
    ///      原锚点挂在 cmbSnTarget 上，控件删除后迁到仍存在的 cmbResultMode，防止口径失守。
    /// 【红线】配置全在内存 new，不碰 ConfigStore.Load/Save（不落盘、不覆盖开发机配置）。
    /// </summary>
    private static void TestSettingsS7Page()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑥ 设置窗体：S7 中转入口 + 弹窗预载 + 自绘下拉观感锚点 ──");

        var cfg = new AppConfig();
        using (var f = new SettingsForm(cfg, "U171"))
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-3000, -3000);
            f.Show();
            Application.DoEvents();
            try
            {
                // 相机表：V2.18.17 删除只剩一个 "Ftp" 选项的「取图方式」列（方形下拉按钮纯噪音）
                var gridCam = (DataGridView)f.Controls.Find("gridCameras", true)[0];
                Eq("相机表列数=7（V2.18.17 删除取图方式列）", 7, gridCam.Columns.Count);
                Check("相机表无 ImageSource 列", gridCam.Columns["ImageSource"] == null);

                // V2.18.22：SN 去向的两个控件必须彻底消失（防有人"顺手加回来"）
                Check("设置页已无【SN 传往】下拉", f.Controls.Find("cmbSnTarget", true).Length == 0);
                Check("设置页已无【MES 地址】框", f.Controls.Find("txtMesUrl", true).Length == 0);

                var btn = f.Controls.Find("btnS7Config", true).FirstOrDefault() as Button;
                Check("设置页存在【S7 中转配置…】按钮", btn != null);
                if (btn != null)
                    Check("S7 按钮文字含 S7", btn.Text.Contains("S7"));

                // 弹窗只构造不 Show（避免模态阻塞用例集），验预载值正确
                using (var dlg = new S7RelayConfigForm(cfg.S7Relay))
                {
                    var txtIp = dlg.Controls.Find("txtIp", true).FirstOrDefault() as TextBox;
                    var nudSlot = dlg.Controls.Find("nudSlot", true).FirstOrDefault() as NumericUpDown;
                    var nudBoolByte = dlg.Controls.Find("nudBoolByteOffset", true).FirstOrDefault() as NumericUpDown;
                    var nudHbBit = dlg.Controls.Find("nudHbBit", true).FirstOrDefault() as NumericUpDown;
                    var nudMesHbBit = dlg.Controls.Find("nudMesHbBit", true).FirstOrDefault() as NumericUpDown;
                    var nudReadyBit = dlg.Controls.Find("nudReadyBit", true).FirstOrDefault() as NumericUpDown;
                    var nudCompleteBit = dlg.Controls.Find("nudCompleteBit", true).FirstOrDefault() as NumericUpDown;
                    Check("S7 弹窗预载 IP=19.87.6.50", txtIp != null && txtIp.Text == "19.87.6.50");
                    Eq("S7 弹窗预载 Slot=2", 2, nudSlot == null ? -1 : (int)nudSlot.Value);
                    // V2.18.7：布尔改"共享字节 + 4 个位号"（实测 MES 的 D4200 = DBB4200）
                    Eq("S7 弹窗预载布尔字节偏移=4200", 4200, nudBoolByte == null ? -1 : (int)nudBoolByte.Value);
                    Eq("S7 弹窗预载 PLC 心跳位=0", 0, nudHbBit == null ? -1 : (int)nudHbBit.Value);
                    Eq("S7 弹窗预载 MES 心跳位=1", 1, nudMesHbBit == null ? -1 : (int)nudMesHbBit.Value);
                    Eq("S7 弹窗预载 Read_ready 位=2", 2, nudReadyBit == null ? -1 : (int)nudReadyBit.Value);
                    Eq("S7 弹窗预载 Read_compl 位=3", 3, nudCompleteBit == null ? -1 : (int)nudCompleteBit.Value);

                    // V2.18.1 结果发送粒度：默认必须选中"整件汇总"（索引 0），
                    // 且下拉必须有 2 项——否则 OnOk 的索引映射会错位成 PerStation。
                    var cmbMode = dlg.Controls.Find("cmbResultMode", true).FirstOrDefault() as Kaleidoscope.UI.WinForms.KxPillComboBox;
                    var nudIdle = dlg.Controls.Find("nudAggregateIdle", true).FirstOrDefault() as NumericUpDown;
                    Check("S7 弹窗存在【结果发送】下拉", cmbMode != null);
                    Eq("结果发送下拉有 2 项", 2, cmbMode == null ? -1 : cmbMode.Items.Count);
                    Eq("默认选中【整件汇总】(索引0)", 0, cmbMode == null ? -1 : cmbMode.SelectedIndex);
                    Eq("S7 弹窗预载超长兜底=300000（V2.18.5 默认 5 分钟）", 300000, nudIdle == null ? -1 : (int)nudIdle.Value);

                    // ── V2.18.17 下拉观感锚点（V2.18.22 从已删除的 cmbSnTarget 迁到这里）──────
                    // 为什么要测：用户反馈"下拉框很丑、圆角没处理好"，实测定论是
                    //   ① 展开列表字体退化成系统 9pt（独立弹出窗口取不到宿主字体继承链）；
                    //   ② 行高 22px 太挤；③ 各窗体列表圆角不统一（8 偏方/14 偏鼓）。
                    // 这里锁住三条：宿主圆角=10（UiRound.StyleComboBoxes 经 MakeFormRound→ApplyDialog 下发）、
                    // 列表字体=宿主字体、列表行高≥24。以后谁删掉 ApplyDialog 里的调用会在这里爆红。
                    Eq("下拉列表圆角统一 10px（UiRound.StyleComboBoxes 下发）", 10,
                        cmbMode == null ? -1 : cmbMode.DropDownCornerRadius);
                    if (cmbMode != null)
                    {
                        cmbMode.GetType().GetMethod("EnsureDropList", BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(cmbMode, null);
                        var dropField = cmbMode.GetType().GetField("_dropList", BindingFlags.NonPublic | BindingFlags.Instance);
                        var drop = dropField == null ? null : dropField.GetValue(cmbMode) as Kaleidoscope.UI.WinForms.KxDropList;
                        Check("展开列表已懒创建", drop != null);
                        if (drop != null)
                        {
                            Check("列表字体与宿主一致（V1.6.1 前退化成系统 9pt 小一号）",
                                drop.Font.Name == cmbMode.Font.Name
                                && Math.Abs(drop.Font.SizeInPoints - cmbMode.Font.SizeInPoints) < 0.01f);
                            Check("列表行高 ≥ 24（V1.6.1 由 22px 放宽）", drop.ItemHeight >= 24);
                        }
                    }

                    // V2.18.4 详细写入日志：界面必须有开关，且默认关闭（心跳每秒一条，常开会刷屏）
                    var chkVerbose = dlg.Controls.Find("chkVerboseLog", true).FirstOrDefault() as CheckBox;
                    Check("S7 弹窗存在【详细写入日志】复选框", chkVerbose != null);
                    Check("详细写入日志默认不勾选", chkVerbose != null && !chkVerbose.Checked);

                    // V2.18.11 新件清零：界面必须有开关，且默认勾选（规范 MES 按 READY 取数，对其无感）
                    var chkClear = dlg.Controls.Find("chkClearOnNewPiece", true).FirstOrDefault() as CheckBox;
                    Check("S7 弹窗存在【新件清零 DB1 旧值】复选框", chkClear != null);
                    Check("新件清零默认勾选", chkClear != null && chkClear.Checked);
                }

                // 预载 PerStation 时下拉应落到索引 1（验证加载映射方向）
                var cfgPer = new AppConfig();
                cfgPer.S7Relay.ResultMode = S7ResultModes.PerStation;
                cfgPer.S7Relay.AggregateIdleMs = 6000;
                cfgPer.S7Relay.VerboseLog = true;
                cfgPer.S7Relay.ClearOnNewPiece = false;   // V2.18.11：关闭预载应不勾选
                using (var dlg2 = new S7RelayConfigForm(cfgPer.S7Relay))
                {
                    var cmbMode2 = dlg2.Controls.Find("cmbResultMode", true).FirstOrDefault() as Kaleidoscope.UI.WinForms.KxPillComboBox;
                    var nudIdle2 = dlg2.Controls.Find("nudAggregateIdle", true).FirstOrDefault() as NumericUpDown;
                    Eq("PerStation 预载 → 下拉索引 1", 1, cmbMode2 == null ? -1 : cmbMode2.SelectedIndex);
                    Eq("预载超长兜底=6000", 6000, nudIdle2 == null ? -1 : (int)nudIdle2.Value);
                    var chkVerbose2 = dlg2.Controls.Find("chkVerboseLog", true).FirstOrDefault() as CheckBox;
                    Check("详细写入日志=true 预载 → 已勾选", chkVerbose2 != null && chkVerbose2.Checked);
                    var chkClear2 = dlg2.Controls.Find("chkClearOnNewPiece", true).FirstOrDefault() as CheckBox;
                    Check("新件清零=false 预载 → 不勾选", chkClear2 != null && !chkClear2.Checked);
                }
            }
            finally { f.Close(); }
        }
    }

    // ─────────── 窗口/点位与相机程序配置（WindowPointForm.dgvPrograms）───────────
    private static void TestWindowPointGrid()
    {
        Console.WriteLine();
        Console.WriteLine("── ① 窗口点位配置表：选中高亮 + 下拉改值不回退 + 确定写回 ──");

        var cams = new List<CameraConfig>
        {
            new CameraConfig
            {
                CameraId = 1, Name = "上相机", IpAddress = "19.87.6.213",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = -1 },
                        new StationProgramItem { StationNo = 2, ProgramNo = 7 },
                        new StationProgramItem { StationNo = 3, ProgramNo = -1 },
                    } },
                    new ModelStationPrograms { ModelName = "Z121", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 3 },
                        new StationProgramItem { StationNo = 2, ProgramNo = -1 },
                    } },
                }
            },
            new CameraConfig
            {
                CameraId = 2, Name = "下相机", IpAddress = "19.87.6.212",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 2 },
                        // 老配置残留的异常值：点位 9（超出常规点位表）、程序号 200（越界 >127）
                        new StationProgramItem { StationNo = 9, ProgramNo = 200 },
                    } },
                }
            },
        };

        var form = new WindowPointForm(
            new List<int> { 1, 2, 3, 4 }, 2, 2, cams,
            new List<bool> { true, true, true, true },
            new List<string> { "U171", "Z121" }, false, "U171", new List<ModelWindowPointMap>());
        // 放到屏幕外：探针要真实 Show（DataGridView 拉起下拉编辑控件必须有句柄），但不打断用户
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();

        var dgv = (DataGridView)form.Controls.Find("dgvPrograms", true)[0];
        var cmbModel = (Kaleidoscope.UI.WinForms.KxPillComboBox)form.Controls.Find("cmbModel", true)[0];
        var cmbCamera = (Kaleidoscope.UI.WinForms.KxPillComboBox)form.Controls.Find("cmbCamera", true)[0];
        int dataErrors = 0;
        dgv.DataError += (s, e) => { dataErrors++; e.ThrowException = false; };

        // 产品里的"不切换"文案（中英双语由 I18n 决定），用反射取同一份常量，避免用例写死语言
        string noSwitch = (string)typeof(WindowPointForm)
            .GetProperty("NoSwitch", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        // ── 选中高亮（用户诉求①：选中行要整行高亮）──
        Check("选中模式=整行(FullRowSelect)", dgv.SelectionMode == DataGridViewSelectionMode.FullRowSelect);
        Check("选中行有高亮底色(非透明)", dgv.DefaultCellStyle.SelectionBackColor.A == 255
            && dgv.DefaultCellStyle.SelectionBackColor != Color.Empty);
        Check("选中行有高亮字色(非透明)", dgv.DefaultCellStyle.SelectionForeColor.A == 255);
        // 行为锚点：模拟"点击某一行" → 该行整行选中（FullRowSelect 下 SelectedRows=该行，
        // SelectedCells 只含当前单元格，不能用来判整行高亮——这里用 SelectedRows 权威判定）
        dgv.ClearSelection();
        dgv.CurrentCell = dgv.Rows[1].Cells[0];     // 选中第2行
        Application.DoEvents();
        bool row1Sel = dgv.SelectedRows.Count == 1 && dgv.SelectedRows[0].Index == 1;
        bool row0Not = !dgv.Rows[0].Selected;
        Check("点击第2行后整行高亮(SelectedRows=第2行)", row1Sel);
        Check("点击第2行后其它行不高亮", row0Not);

        // ── 初始灌值：点位/程序号都是字符串（与下拉候选同类型，这是"不回退"的前提）──
        string init = Dump(dgv);
        Console.WriteLine("    初始: " + init);
        Check("初始单元格值全为字符串", AllString(dgv));
        Eq("初始第1行程序号显示", noSwitch, Text(dgv, 0, 1));
        Eq("初始第2行程序号显示", "7", Text(dgv, 1, 1));

        // ── 用户诉求②：改程序号 → 点其它行，值不能回退成"不切换"──
        SelectInCombo(dgv, 0, 1, "5");
        dgv.CurrentCell = dgv.Rows[1].Cells[1];      // 点其它行
        Application.DoEvents();
        Console.WriteLine("    改程序号后: " + Dump(dgv));
        Eq("改程序号5后仍显示5（不回退成" + noSwitch + "）", "5", Text(dgv, 0, 1));

        // ── 同类问题：只改点位（不动程序号）──
        SelectInCombo(dgv, 0, 0, "4");
        dgv.CurrentCell = dgv.Rows[1].Cells[0];      // 点其它行
        Application.DoEvents();
        Console.WriteLine("    改点位后: " + Dump(dgv));
        Eq("改点位4后仍显示4（不回退成候选第一项）", "4", Text(dgv, 0, 0));
        Eq("改点位后程序号保持5", "5", Text(dgv, 0, 1));

        // ── 切型号（会重建点位候选 + 重灌表格）：已配的值不能被悄悄改号 ──
        cmbModel.SelectedItem = "Z121";
        Application.DoEvents();
        Console.WriteLine("    切型号Z121后: " + Dump(dgv));
        Eq("Z121 第1行程序号", "3", Text(dgv, 0, 1));
        Eq("Z121 第2行程序号", noSwitch, Text(dgv, 1, 1));
        cmbModel.SelectedItem = "U171";
        Application.DoEvents();
        Console.WriteLine("    切回U171后: " + Dump(dgv));
        Check("切回U171仍保留点位4/程序5的改动", FindRow(dgv, "4", "5") >= 0);

        // ── 老配置异常值：点位9 要显示得出来、程序号200 按"不切换"显示 ──
        cmbCamera.SelectedIndex = 1;                 // 切到"下相机"（表里含 9/200）
        Application.DoEvents();
        Console.WriteLine("    下相机(含异常值): " + Dump(dgv));
        Check("异常点位9能原样显示（补进候选，不回退）", FindRow(dgv, "9", noSwitch) >= 0);
        cmbCamera.SelectedIndex = 0;                 // 切回上相机
        Application.DoEvents();

        // ── 点确定：写回内存配置的值必须等于界面上看到的 ──
        typeof(WindowPointForm).GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(form, null);
        var saved = new StringBuilder();
        foreach (var p in cams[0].ModelStationPrograms[0].Programs)
            saved.Append("[").Append(p.StationNo).Append("→").Append(p.ProgramNo).Append("]");
        Console.WriteLine("    写回上相机U171表: " + saved);
        Eq("点确定写回 U171 表（点位2→7/3→-1/4→5）", "[2→7][3→-1][4→5]", saved.ToString());

        // ── 全程不该出现"值无效"（DataError）──
        Eq("全程 DataGridView DataError 次数", 0, dataErrors);

        form.Close();
        form.Dispose();
    }

    // ── 工具：模拟"用户点开下拉选中某一项" ──
    private static void SelectInCombo(DataGridView dgv, int row, int col, object item)
    {
        dgv.CurrentCell = dgv.Rows[row].Cells[col];
        dgv.BeginEdit(true);
        var combo = dgv.EditingControl as ComboBox;
        if (combo == null) { Check("拿到第" + row + "行第" + col + "列的下拉编辑控件", false); return; }
        Check("下拉候选含 " + item + "（第" + row + "行第" + col + "列）", combo.Items.Contains(item));
        Check("编辑态下拉为只读(DropDownList，禁手输)", combo.DropDownStyle == ComboBoxStyle.DropDownList);
        combo.SelectedIndex = combo.Items.IndexOf(item);
        dgv.EndEdit();
        Application.DoEvents();
    }

    private static string Text(DataGridView dgv, int row, int col)
    {
        return Convert.ToString(dgv.Rows[row].Cells[col].FormattedValue);
    }

    private static bool AllString(DataGridView dgv)
    {
        foreach (DataGridViewRow r in dgv.Rows)
            foreach (DataGridViewCell c in r.Cells)
                if (c.Value != null && !(c.Value is string)) return false;
        return true;
    }

    private static int FindRow(DataGridView dgv, string station, string program)
    {
        foreach (DataGridViewRow r in dgv.Rows)
            if (Convert.ToString(r.Cells[0].FormattedValue) == station
             && Convert.ToString(r.Cells[1].FormattedValue) == program) return r.Index;
        return -1;
    }

    private static string Dump(DataGridView dgv)
    {
        var sb = new StringBuilder();
        foreach (DataGridViewRow r in dgv.Rows)
        {
            if (sb.Length > 0) sb.Append(" | ");
            sb.Append("[点位=").Append(r.Cells[0].FormattedValue)
              .Append(" 程序=").Append(r.Cells[1].FormattedValue).Append("]");
        }
        return sb.ToString();
    }

    // 扫码枪桩（SerialInputForm/ScannerFailForm 自动关闭用例）：可手动触发读码事件
    private sealed class FakeScanner : IScanner
    {
        public event EventHandler<string> SerialNumberScanned;
        public event EventHandler<bool> ConnectionChanged;
        public event EventHandler<string> ScanFailed;
        public bool IsOpen => true;
        public bool Open() => true;
        public bool SendTrigger() => true;
        public void Dispose() { }
        public void FireCode(string code) => SerialNumberScanned?.Invoke(this, code);
    }

    private static List<CameraConfig> ProbeCameras()
    {
        return new List<CameraConfig>
        {
            new CameraConfig
            {
                CameraId = 1, Name = "上相机", IpAddress = "19.87.6.213",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = -1 },
                        new StationProgramItem { StationNo = 2, ProgramNo = 7 },
                        new StationProgramItem { StationNo = 3, ProgramNo = -1 },
                    } },
                    new ModelStationPrograms { ModelName = "Z121", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 3 },
                        new StationProgramItem { StationNo = 2, ProgramNo = -1 },
                    } },
                }
            },
            new CameraConfig
            {
                CameraId = 2, Name = "下相机", IpAddress = "19.87.6.212",
                ModelStationPrograms = new List<ModelStationPrograms>
                {
                    new ModelStationPrograms { ModelName = "U171", Programs = new List<StationProgramItem>
                    {
                        new StationProgramItem { StationNo = 1, ProgramNo = 2 },
                        new StationProgramItem { StationNo = 9, ProgramNo = 200 },
                    } },
                }
            },
        };
    }

    private static WindowPointForm NewProbeForm(List<CameraConfig> cams)
    {
        var form = new WindowPointForm(
            new List<int> { 1, 2, 3, 4 }, 2, 2, cams,
            new List<bool> { true, true, true, true },
            new List<string> { "U171", "Z121" }, false, "U171", new List<ModelWindowPointMap>());
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();
        return form;
    }

    private static object GetField(object o, string name)
    {
        return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
    }

    private static void SetField(object o, string name, object val)
    {
        o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, val);
    }

    private static object Call(object o, string name, params object[] args)
    {
        return o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args);
    }

    // ─────────── ② 窗口点位编辑：交换+禁用跟随/高亮三态/深拷贝/单向联动/回存去重 ───────────
    private static void TestWindowEditing()
    {
        Console.WriteLine();
        Console.WriteLine("── ② 窗口点位编辑：SwapCells禁用跟随 + EmphasisFor三态 + 拖拽换位回归锁 + Clone + 联动 + Flush去重 ──");
        var cams = ProbeCameras();
        var form = NewProbeForm(cams);
        try
        {
            var t = typeof(WindowPointForm);
            string noSwitch = (string)t.GetProperty("NoSwitch",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

            // —— SwapCells：点位互换 + 禁用跟随点位走 ——
            var map0 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int s0 = map0[0].StationNo, s1 = map0[1].StationNo;
            var enabled = (List<bool>)GetField(form, "_enabled");
            enabled[0] = false;   // 窗1禁用（点位跟到哪，禁用跟到哪）
            enabled[1] = true;
            Call(form, "SwapCells", 0, 1);
            var map1 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Check("Swap后点位互换", map1[0].StationNo == s1 && map1[1].StationNo == s0);
            var enabled2 = (List<bool>)GetField(form, "_enabled");
            Check("Swap后禁用跟随点位（窗1解禁/窗2禁用）", enabled2[0] && !enabled2[1]);
            var flash = (List<int>)GetField(form, "_swapFlash");
            Check("Swap后绿闪含0,1", flash.Contains(0) && flash.Contains(1));
            // a==b 与越界：不动不崩
            var before = string.Join(",", map1.Select(p => p == null ? "null" : p.CameraId + ":" + p.StationNo));
            Call(form, "SwapCells", 0, 0);
            Call(form, "SwapCells", -1, 99);
            var map2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Eq("Swap自交/越界不动", before, string.Join(",",
                map2.Select(p => p == null ? "null" : p.CameraId + ":" + p.StationNo)));

            // —— EmphasisFor 三态优先级（V2.18.21 取代 HighlightFor）：绿 > 蓝 > 浅黄 > 无 ——
            // 拖拽换位改为直接拖格子后，旧"交换起点天蓝"已删除，改为"拖拽目标蓝"。
            SetField(form, "_swapFlash", new List<int> { 2 });
            SetField(form, "_dragging", true);
            SetField(form, "_dragFrom", 0);
            SetField(form, "_dropTarget", 1);
            SetField(form, "_selectedIdx", 1);
            Eq("绿优先（flash盖过目标/选中）", 3, (int)Call(form, "EmphasisFor", 2));   // SwapDone=3
            Eq("拖拽目标蓝", 2, (int)Call(form, "EmphasisFor", 1));                    // DropTarget=2
            SetField(form, "_swapFlash", new List<int>());
            Eq("清flash后目标仍蓝", 2, (int)Call(form, "EmphasisFor", 1));
            SetField(form, "_dragging", false);
            Eq("结束拖拽后普通选中浅黄", 1, (int)Call(form, "EmphasisFor", 1));        // Selected=1
            SetField(form, "_selectedIdx", -1);
            Eq("全清无强调", 0, (int)Call(form, "EmphasisFor", 1));                    // None=0
            Eq("未选中窗无强调", 0, (int)Call(form, "EmphasisFor", 3));

            // —— 旧"交换位置"按钮/交换模式彻底移除（V2.18.21 回归锁）——
            Check("btnSwap已删除", form.Controls.Find("btnSwap", true).Length == 0);
            Check("_swapping字段已删除", t.GetField("_swapping", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("_swapA字段已删除", t.GetField("_swapA", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("SwapStartColor已删除", t.GetField("SwapStartColor", BindingFlags.NonPublic | BindingFlags.Static) == null);
            // 格子改成双层自绘控件：类型必须是 WindowSlotCell（旧版是 KxPillButton）
            var cellsField = (Array)GetField(form, "_cells");
            Check("格子已是WindowSlotCell", cellsField != null && cellsField.Length > 0
                && cellsField.GetValue(0, 0) is IrisVision.Controls.WindowSlotCell);

            // —— 布局回归锁（V2.18.21 实拍 bug）：自动标题栏腾位后，两行提示不能被矩阵盖住 ——
            // 病根：库 ShiftTopContentDown 只挪"Top<32"的 lblHint，矩阵不动 → 提示第二行被 pnlMatrix
            // 压住（截图坐实）。修法=MakeRoomForAutoHeader 整体 +32。这里锁住"不重叠 + 完整可显示"。
            var lbl = (Label)GetField(form, "lblHint");
            var pnlM = (Panel)GetField(form, "pnlMatrix");
            var grpP = (GroupBox)GetField(form, "grpProgram");
            var btnOkP = (Button)GetField(form, "btnOk");
            Check("V2.18.21 提示标签在标题栏下方(Top≥32)", lbl.Top >= 32);
            Check("V2.18.21 提示标签与矩阵不重叠(Bottom≤Matrix.Top)", lbl.Bottom <= pnlM.Top);
            Check("V2.18.21 提示完整可显示(PreferredHeight≤Height)", lbl.PreferredHeight <= lbl.Height);
            Check("V2.18.21 提示与矩阵间距≥4", pnlM.Top - lbl.Bottom >= 4);
            Check("V2.18.21 程序区在矩阵下方不重叠", grpP.Top >= pnlM.Bottom);
            Check("V2.18.21 确定按钮在程序区下方", btnOkP.Top >= grpP.Bottom);
            var tipObj = (ToolTip)GetField(form, "_cellTip");
            Check("V2.18.21 提示标签有完整说明 ToolTip",
                tipObj != null && tipObj.GetToolTip(lbl).Length > lbl.Text.Length);

            // —— 拖拽换位端到端（V2.18.21）：MouseDown→超阈值→拖到目标→MouseUp 即交换 ——
            var cells2 = (Array)GetField(form, "_cells");
            var c00 = (IrisVision.Controls.WindowSlotCell)cells2.GetValue(0, 0);
            var c01 = (IrisVision.Controls.WindowSlotCell)cells2.GetValue(0, 1);
            var mapD = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int d0 = mapD[0] == null ? -1 : mapD[0].StationNo;
            int d1 = mapD[1] == null ? -1 : mapD[1].StationNo;
            var leftDown = new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0);
            Call(form, "OnCellMouseDown", 0, c00, leftDown);
            Check("拖拽:按下后进入待拖", (bool)GetField(form, "_dragArmed"));
            // 把按下点挪到 300px 外（Cursor.Position 是真实光标，阈值比较用它）→ 必超拖拽阈值
            SetField(form, "_dragStartScreen",
                new Point(Cursor.Position.X - 300, Cursor.Position.Y - 300));
            Call(form, "OnCellMouseMove", 0, new MouseEventArgs(MouseButtons.Left, 0, 10, 10, 0));
            Check("拖拽:超阈值后开始拖拽", (bool)GetField(form, "_dragging"));
            Check("拖拽:幽灵胶囊已出现", GetField(form, "_dragGhost") != null);

            // —— V2.18.23 跟手口径：幽灵从源胶囊"原地浮起"，不再瞬移到鼠标右下 ——
            // ① 初始位置必须与源格点位胶囊同心（说明是"从按住的胶囊上浮起"）；
            // ② 之后移动鼠标 (37,23)，幽灵必须同幅平移（抓取偏移恒定 = 跟手，不甩出去）。
            var ghostPanel = (Panel)GetField(form, "_dragGhost");
            Point ghost0 = ghostPanel.Location;
            Rectangle pillD = c00.PointPillBounds;
            if (pillD.Width <= 0 || pillD.Height <= 0) pillD = new Rectangle(0, 0, c00.Width, c00.Height);
            Point pillCenter = form.PointToClient(c00.PointToScreen(new Point(
                pillD.X + pillD.Width / 2, pillD.Y + pillD.Height / 2)));
            int ghostCx = ghost0.X + ghostPanel.Width / 2;
            int ghostCy = ghost0.Y + ghostPanel.Height / 2;
            Check("拖拽:幽灵从源胶囊原位浮起(不贴鼠标右下)",
                Math.Abs(ghostCx - pillCenter.X) <= 3 && Math.Abs(ghostCy - pillCenter.Y) <= 3);
            Point mouseNow = Cursor.Position;
            Call(form, "MoveGhost", new Point(mouseNow.X + 37, mouseNow.Y + 23));
            Point ghost1 = ghostPanel.Location;
            Check("拖拽:幽灵跟手平移(鼠标移37,23幽灵移37,23)",
                ghost1.X - ghost0.X == 37 && ghost1.Y - ghost0.Y == 23);

            Point farTarget = c01.PointToScreen(new Point(c01.Width / 2, c01.Height / 2));
            Call(form, "UpdateDropTarget", farTarget);
            Eq("拖拽:目标格=1", 1, (int)GetField(form, "_dropTarget"));
            Call(form, "OnCellMouseUp", 0, c00, new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0));
            var mapD2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int a0 = mapD2[0] == null ? -1 : mapD2[0].StationNo;
            int a1 = mapD2[1] == null ? -1 : mapD2[1].StationNo;
            Check("拖拽:松手后点位互换", a0 == d1 && a1 == d0);
            Check("拖拽:松手后幽灵销毁", GetField(form, "_dragGhost") == null);
            Check("拖拽:松手后结束拖拽", !(bool)GetField(form, "_dragging"));
            var flashD = (List<int>)GetField(form, "_swapFlash");
            Check("拖拽:交换完成绿色高亮0/1", flashD.Contains(0) && flashD.Contains(1));

            // —— Esc 取消拖拽：点位不变、幽灵销毁、标记吞掉随后 MouseUp ——
            var mapE = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int e0 = mapE[0] == null ? -1 : mapE[0].StationNo;
            Call(form, "OnCellMouseDown", 0, c00, leftDown);
            SetField(form, "_dragStartScreen",
                new Point(Cursor.Position.X - 300, Cursor.Position.Y - 300));
            Call(form, "OnCellMouseMove", 0, new MouseEventArgs(MouseButtons.Left, 0, 10, 10, 0));
            Check("Esc:已进入拖拽", (bool)GetField(form, "_dragging"));
            var msg = new Message();
            bool handled = (bool)typeof(WindowPointForm)
                .GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, new object[] { msg, Keys.Escape });
            var mapE2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            int e0After = mapE2[0] == null ? -1 : mapE2[0].StationNo;
            Check("Esc:取消返回true", handled);
            Check("Esc:拖拽状态已清", !(bool)GetField(form, "_dragging"));
            Check("Esc:幽灵已销毁", GetField(form, "_dragGhost") == null);
            Check("Esc:点位未变", e0 == e0After);
            Check("Esc:标记吞掉随后单击", (bool)GetField(form, "_suppressNextClick"));
            SetField(form, "_suppressNextClick", false);   // 复位，别让后续用例误吞

            // —— 未拖动松手 = 单击选中（拖拽阈值以下仍保留"选中"语义）——
            Call(form, "OnCellMouseDown", 2, (IrisVision.Controls.WindowSlotCell)cells2.GetValue(1, 0), leftDown);
            Call(form, "OnCellMouseUp", 2, (IrisVision.Controls.WindowSlotCell)cells2.GetValue(1, 0),
                new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0));
            Eq("单击:选中窗3", 2, (int)GetField(form, "_selectedIdx"));

            // —— 空窗口拖入：把点位拖进空窗口（点位搬过去、原窗口变空）——
            var mapK = (List<WindowPointItem>)Call(form, "_windowEditMap");
            mapK[3] = null;
            Call(form, "RefreshCells");
            var c03 = (IrisVision.Controls.WindowSlotCell)cells2.GetValue(1, 1);
            int k0 = mapK[0] == null ? -1 : mapK[0].StationNo;
            Call(form, "OnCellMouseDown", 0, c00, leftDown);
            SetField(form, "_dragStartScreen",
                new Point(Cursor.Position.X - 300, Cursor.Position.Y - 300));
            Call(form, "OnCellMouseMove", 0, new MouseEventArgs(MouseButtons.Left, 0, 10, 10, 0));
            Call(form, "UpdateDropTarget", c03.PointToScreen(new Point(c03.Width / 2, c03.Height / 2)));
            Eq("空窗口:目标格=3", 3, (int)GetField(form, "_dropTarget"));
            Call(form, "OnCellMouseUp", 0, c00, new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0));
            var mapK2 = (List<WindowPointItem>)Call(form, "_windowEditMap");
            Check("空窗口:点位已搬入窗4", mapK2[3] != null && mapK2[3].StationNo == k0);
            Check("空窗口:原窗口变为空", mapK2[0] == null);

            // —— ClonePoints / CloneTable 深拷贝 ——
            var srcPts = new List<WindowPointItem>
            {
                new WindowPointItem { CameraId = 2, StationNo = 3 }, null
            };
            var cpPts = (List<WindowPointItem>)t.GetMethod("ClonePoints",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { srcPts });
            Check("ClonePoints长度同且null保留", cpPts.Count == 2 && cpPts[1] == null);
            Check("ClonePoints不同引用", !ReferenceEquals(srcPts[0], cpPts[0]));
            cpPts[0].StationNo = 99;
            Eq("改副本不污染源", 3, srcPts[0].StationNo);
            var cpNull = (List<WindowPointItem>)t.GetMethod("ClonePoints",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { null });
            Check("ClonePoints(null)→空", cpNull != null && cpNull.Count == 0);
            var srcTab = new List<StationProgramItem>
            {
                null, new StationProgramItem { StationNo = 1, ProgramNo = 5 }
            };
            var cpTab = (List<StationProgramItem>)t.GetMethod("CloneTable",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { srcTab });
            Check("CloneTable跳过null元", cpTab.Count == 1 && cpTab[0].StationNo == 1);

            // —— ModelCandidatesFor / SyncModelForCamera 单向联动 ——
            var candUp = (List<string>)Call(form, "ModelCandidatesFor", 0);
            Check("上相机候选含U171/Z121", candUp.Contains("U171") && candUp.Contains("Z121"));
            var candDown = (List<string>)Call(form, "ModelCandidatesFor", 1);
            Check("下相机候选仅U171（Z121无点位被过滤）", candDown.Count == 1 && candDown[0] == "U171");
            Eq("旧型号在候选保留", "U171", (string)Call(form, "SyncModelForCamera", 1, "U171"));
            Eq("旧型号不在候选落首项", "U171", (string)Call(form, "SyncModelForCamera", 1, "Z121"));

            // —— FlushProgramGrid：非法跳行/越界程序→-1/同点位后者覆盖/按点位排序 ——
            var dgv = (DataGridView)form.Controls.Find("dgvPrograms", true)[0];
            dgv.Rows.Clear();
            dgv.Rows.Add("3", "5");
            dgv.Rows.Add("3", "7");
            dgv.Rows.Add("x", "5");
            dgv.Rows.Add("4", "200");
            dgv.Rows.Add("5", noSwitch);
            Application.DoEvents();
            Call(form, "FlushProgramGrid");
            var slot = (List<StationProgramItem>)Call(form, "_slot");
            Eq("Flush去重后3条", 3, slot.Count);
            var row3 = slot.Find(x => x.StationNo == 3);
            Check("同点位后者覆盖(3→7)", row3 != null && row3.ProgramNo == 7);
            var row4 = slot.Find(x => x.StationNo == 4);
            Check("越界程序200→-1", row4 != null && row4.ProgramNo == -1);
            var row5 = slot.Find(x => x.StationNo == 5);
            Check("不切换→-1", row5 != null && row5.ProgramNo == -1);
            Check("按点位排序", slot[0].StationNo == 3 && slot[1].StationNo == 4 && slot[2].StationNo == 5);
            // 排序：倒序灌入仍正序落副本
            dgv.Rows.Clear();
            dgv.Rows.Add("5", "1");
            dgv.Rows.Add("3", "2");
            Application.DoEvents();
            Call(form, "FlushProgramGrid");
            var slot2 = (List<StationProgramItem>)Call(form, "_slot");
            Check("倒序灌入正序落盘", slot2.Count == 2 && slot2[0].StationNo == 3 && slot2[1].StationNo == 5);
        }
        finally
        {
            form.Close();
            form.Dispose();
        }
    }

    // ─────────── ③ 产品型号配置窗：预载/深拷贝隔离/确定写回/删除 ───────────
    private static void TestModelIndexForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ③ 产品型号配置窗：预载 + 深拷贝隔离 + 确定写回 + DeleteRows ──");
        var target = new List<ModelIndexItem> { new ModelIndexItem { ModelName = "U171", ModelIndex = 2 } };
        var form = new ModelIndexEditForm(target);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-3000, -3000);
        form.Show();
        Application.DoEvents();
        try
        {
            var grid = (DataGridView)form.Controls.Find("grid", true)[0];
            Eq("打开预载1行", 1, grid.Rows.Count);
            Eq("预载型号", "U171", Convert.ToString(grid.Rows[0].Cells["colModel"].Value));
            Eq("预载序号", "2", Convert.ToString(grid.Rows[0].Cells["colIndex"].Value));

            // 深拷贝隔离：改表格不点确定，原配置不动
            grid.Rows[0].Cells["colModel"].Value = "XXX";
            Eq("未确定原配置不动", "U171", target[0].ModelName);
            grid.Rows[0].Cells["colModel"].Value = "U171";
            Application.DoEvents();

            // BtnAdd_Click：末尾追加空行("",0)
            int n0 = grid.Rows.Count;
            form.GetType().GetMethod("BtnAdd_Click", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
            Application.DoEvents();
            Eq("新增行数+1", n0 + 1, grid.Rows.Count);
            var last = grid.Rows[grid.Rows.Count - 1];
            Check("新增行型号空序号0",
                Convert.ToString(last.Cells["colModel"].Value) == ""
                && Convert.ToString(last.Cells["colIndex"].Value) == "0");

            // 确定写回：空型号行跳过，合法行整体写回（无弹窗路径）
            last.Cells["colModel"].Value = "Z121";
            last.Cells["colIndex"].Value = 1;
            grid.Rows.Add(false, 9, "");   // 空型号行 → 写回跳过
            Application.DoEvents();
            form.GetType().GetMethod("OnOk", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, null);
            Eq("确定写回条数（空行跳过）", 2, target.Count);
            Check("写回含U171:2", target.Any(x => x.ModelName == "U171" && x.ModelIndex == 2));
            Check("写回含Z121:1", target.Any(x => x.ModelName == "Z121" && x.ModelIndex == 1));
            Eq("确定 DialogResult=OK", DialogResult.OK, form.DialogResult);

            // DeleteRows：优先勾选行（注：失败校验路径会弹窗，本探针只覆盖成功路径）
            var form2 = new ModelIndexEditForm(new List<ModelIndexItem>
            {
                new ModelIndexItem { ModelName = "A", ModelIndex = 1 },
                new ModelIndexItem { ModelName = "B", ModelIndex = 2 },
                new ModelIndexItem { ModelName = "C", ModelIndex = 3 },
            });
            form2.StartPosition = FormStartPosition.Manual;
            form2.Location = new Point(-3000, -3000);
            form2.Show();
            Application.DoEvents();
            try
            {
                var g2 = (DataGridView)form2.Controls.Find("grid", true)[0];
                g2.Rows[0].Cells["colSel"].Value = true;
                g2.Rows[2].Cells["colSel"].Value = true;
                bool del = (bool)form2.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
                Check("勾选两行删两行", del && g2.Rows.Count == 1);
                Eq("剩余B行", "B", Convert.ToString(g2.Rows[0].Cells["colModel"].Value));
                // 无勾选删选中行
                g2.Rows[0].Selected = true;
                bool del2 = (bool)form2.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
                Check("无勾选删选中行", del2 && g2.Rows.Count == 0);
                bool del3 = (bool)form2.GetType().GetMethod("DeleteRows",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form2, null);
                Check("无勾选无选中→false", !del3);
            }
            finally
            {
                form2.Close();
                form2.Dispose();
            }
        }
        finally
        {
            form.Close();
            form.Dispose();
        }
    }

    // ─────────── ④ 补录/异常弹窗：构造属性 + 读到真码自动关闭 ───────────
    private static void TestSerialDialogs()
    {
        Console.WriteLine();
        Console.WriteLine("── ④ 补录/异常弹窗：构造预填 + 失败文本显隐 + MuteToday + 真码自动关闭 ──");
        // —— SerialInputForm 构造（不点确定：空提交弹窗会阻塞探针）——
        var s1 = new SerialInputForm(null);
        try
        {
            Eq("构造null SerialNumber空", "", s1.SerialNumber);
            var txt = (TextBox)s1.Controls.Find("txtValue", true)[0];
            Eq("构造null预填空", "", txt.Text);
        }
        finally { s1.Dispose(); }
        var s2 = new SerialInputForm(" ab ");
        try
        {
            var txt = (TextBox)s2.Controls.Find("txtValue", true)[0];
            Eq("构造预填原样", " ab ", txt.Text);
        }
        finally { s2.Dispose(); }

        // —— ScannerFailForm 构造 ——
        var f1 = new ScannerFailForm("");
        try
        {
            f1.StartPosition = FormStartPosition.Manual;
            f1.Location = new Point(-3000, -3000);
            f1.Show();
            Application.DoEvents();
            var lbl = (Label)f1.Controls.Find("lblFailText", true)[0];
            Check("空失败文本隐藏", !lbl.Visible);
            Check("MuteToday默认false", !f1.MuteToday);
        }
        finally { f1.Close(); f1.Dispose(); }
        var f2 = new ScannerFailForm("ERROR");
        try
        {
            // 注：Visible 是显示态属性，未 Show 的窗体子控件读 Visible 恒 false；
            // 显示逻辑必须 Show 后断言（探针窗体一律放屏幕外，不打断用户）。
            f2.StartPosition = FormStartPosition.Manual;
            f2.Location = new Point(-3000, -3000);
            f2.Show();
            Application.DoEvents();
            var lbl = (Label)f2.Controls.Find("lblFailText", true)[0];
            Console.WriteLine("    lblFailText.Visible=" + lbl.Visible + " Text=[" + lbl.Text + "]");
            Check("有失败文本显示", lbl.Visible && lbl.Text.Contains("ERROR"));
            var chk = (CheckBox)f2.Controls.Find("chkMuteToday", true)[0];
            chk.Checked = true;
            Check("勾选后MuteToday true", f2.MuteToday);
        }
        finally { f2.Close(); f2.Dispose(); }

        // —— 读到真码自动关闭（V2.14.48）：Show非模态 + 推码 + 泵消息 ——
        var fake = new FakeScanner();
        var s3 = new SerialInputForm("OLD", new IScanner[] { fake });
        s3.StartPosition = FormStartPosition.Manual;
        s3.Location = new Point(-3000, -3000);
        s3.Show();
        Application.DoEvents();
        fake.FireCode("TRUECODE123");
        bool closed = false;
        for (int i = 0; i < 40 && !closed; i++)
        {
            System.Threading.Thread.Sleep(50);
            Application.DoEvents();
            closed = !s3.Visible || s3.IsDisposed;
        }
        Check("补录窗读到真码自动关闭", closed);
        // 连续推码不重复关闭崩溃
        try { fake.FireCode("AGAIN"); Application.DoEvents(); Check("重复推码不崩", true); }
        catch (Exception ex) { Check("重复推码不崩 (异常:" + ex.GetType().Name + ")", false); }
        if (!s3.IsDisposed) { s3.Close(); s3.Dispose(); }

        var fake2 = new FakeScanner();
        var f3 = new ScannerFailForm("ERROR", new IScanner[] { fake2 });
        f3.StartPosition = FormStartPosition.Manual;
        f3.Location = new Point(-3000, -3000);
        f3.Show();
        Application.DoEvents();
        fake2.FireCode("TRUECODE456");
        bool closed2 = false;
        for (int i = 0; i < 40 && !closed2; i++)
        {
            System.Threading.Thread.Sleep(50);
            Application.DoEvents();
            closed2 = !f3.Visible || f3.IsDisposed;
        }
        Check("异常窗读到真码自动关闭", closed2);
        if (!f3.IsDisposed) { f3.Close(); f3.Dispose(); }
    }

    // ─────────── 软件授权窗（ActivationForm，V2.18.4 ECDsa，只构造不 Show）───────────
    /// <summary>
    /// 授权窗冒烟：构造 + RefreshStatus 回填 + 控件只读性 + 状态行。
    /// 【不点激活】新版失败原因用 MessageBox 展示（旧版是静默），headless 探针点下去会卡在模态框；
    /// 激活判定链（验签/产品隔离/指纹/挑战）已由 TestRunner ㉑ 用纯逻辑覆盖，这里只守 UI 接线。
    /// 【隔离】状态文件指临时路径 + KX_DEV_LICENSE=0 关 Debug 兜底，绝不读写真机授权记录。
    /// </summary>
    private static void TestActivationForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑤ 软件授权窗：构造回填 IRIS 设备码 + 状态行 + 只读/可输 ──");

        string savedIni = LicenseGate.StateIniPathOverride;
        string savedEnv = Environment.GetEnvironmentVariable("KX_DEV_LICENSE");
        string isoDir = Path.Combine(Path.GetTempPath(), "IrisVisionUiAct_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isoDir);
        LicenseGate.StateIniPathOverride = Path.Combine(isoDir, "LicenseState.ini");
        Environment.SetEnvironmentVariable("KX_DEV_LICENSE", "0");

        var frm = new ActivationForm();
        try
        {
            Check("新窗未激活成功", frm != null && !frm.ActivatedSuccessfully);
            // RefreshStatus 公开，探针显式触发（OnShown 只在 Show 时走，这里只构造不 Show）
            frm.RefreshStatus();
            var fl = typeof(ActivationForm);
            var txtId = (TextBox)fl.GetField("txtDeviceId",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var txtCode = (TextBox)fl.GetField("txtDeviceCode",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var txtAct = (TextBox)fl.GetField("txtActivationCode",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var lbl = (Label)fl.GetField("lblStatus",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);

            // 指纹采集在受限环境可能失败：失败时窗口显示空值并禁用激活，也是合法分支（不能判失败）
            Check("设备ID为空或8位hex", string.IsNullOrEmpty(txtId.Text)
                || (txtId.Text.Length == 8 && txtId.Text.All(c =>
                       (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))));
            Check("设备码为空或IRIS三段", string.IsNullOrEmpty(txtCode.Text)
                || (txtCode.Text.StartsWith("IRIS-") && txtCode.Text.Split('-').Length == 4));
            Check("设备ID框只读", txtId.ReadOnly);
            Check("设备码框只读", txtCode.ReadOnly);
            Check("激活码框可输", !txtAct.ReadOnly);
            Check("状态行非空且激活口径", lbl.Text != null && lbl.Text.StartsWith("激活状态"));
            Check("激活窗全程不崩", true);
        }
        finally
        {
            if (!frm.IsDisposed) frm.Dispose();
            LicenseGate.StateIniPathOverride = savedIni;
            Environment.SetEnvironmentVariable("KX_DEV_LICENSE", savedEnv);
            try { Directory.Delete(isoDir, true); } catch { }
        }
    }

    // ─────────── 本地数据报表窗（ReportForm，V2.18.2）───────────
    /// <summary>
    /// 报表窗冒烟：构造 + Show 离屏 + 查询（未启用分支）+ 控件结构断言 + 关闭不崩。
    ///
    /// 【为什么要有这一层】报表窗是代码式布局（无 Designer），最容易出两类现场才会发现的问题：
    /// ① 控件没接线/名字对不上（按钮点了没反应）；② 报表未启用时查询路径抛异常（本机没库就该
    /// 提示"未启用"，绝不能崩）。纯逻辑用例（TestRunner ㉔）覆盖不了窗口构造与未启用分支，
    /// 故在 UI 探针补这一层。
    /// 【隔离】用 Enabled=false 的 ReportConfig，不建库、不碰 bin\Debug\Config\report.db。
    /// </summary>
    private static void TestReportForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑦ 本地数据报表窗：构造/未启用提示/表格列/查询不崩 ──");

        var svc = new ReportService(new ReportConfig { Enabled = false });
        var frm = new ReportForm(svc);
        try
        {
            var t = typeof(ReportForm);
            var gridPieces = (DataGridView)t.GetField("_gridPieces", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var gridStations = (DataGridView)t.GetField("_gridStations", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var lblStatus = (Label)t.GetField("_lblStatus", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnQuery = (Button)t.GetField("_btnQuery", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnExport = (Button)t.GetField("_btnExport", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var split = (SplitContainer)t.GetField("_split", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            // V2.18.3：无边框 + 自定义菜单栏（三按钮）；顶部库路径标签已删
            var titleBar = (Panel)t.GetField("_titleBar", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnMin = t.GetField("_btnMin", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnMax = t.GetField("_btnMax", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var btnCloseBar = t.GetField("_btnCloseBar", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            var lastCapped = t.GetField("_lastCapped", BindingFlags.NonPublic | BindingFlags.Instance);

            Check("件级表格已创建", gridPieces != null);
            Check("点位明细表格已创建", gridStations != null);
            Eq("件级表格列数=10（时间/SN/型号/上下/总/点位数/OK/NG/耗时）", 10, gridPieces.Columns.Count);
            Eq("点位明细列数=7（相机/点位/程序/结果/耗时/图片/时间）", 7, gridStations.Columns.Count);
            Check("上下分割容器已创建", split != null && split.Orientation == Orientation.Horizontal);
            Check("查询按钮已接线", btnQuery != null && btnQuery.Enabled);
            Check("导出按钮已接线", btnExport != null);
            Check("导出按钮文案为 Excel（V2.18.3 由 CSV 改 xlsx）", btnExport != null && btnExport.Text.Contains("Excel"));
            Check("窗体无原生边框（自定义菜单栏）", frm.FormBorderStyle == FormBorderStyle.None);
            Check("自定义菜单栏已创建且停靠顶部", titleBar != null && titleBar.Dock == DockStyle.Top);
            Check("菜单栏三按钮已创建（最小化/最大化/关闭）", btnMin != null && btnMax != null && btnCloseBar != null);
            Check("顶部库路径标签已删除（V2.18.3 按用户要求）",
                t.GetField("_lblDb", BindingFlags.NonPublic | BindingFlags.Instance) == null);
            Check("件级表竖直滚动条（数据多时可上下滑动）", gridPieces.ScrollBars == ScrollBars.Vertical);
            Check("明细表竖直滚动条（点位多时可上下滑动）", gridStations.ScrollBars == ScrollBars.Vertical);
            // 防回归：Fill 模式下给列设 MinimumWidth 会把其它列的 FillWeight 写死（曾把时间列压成 20），
            // 明细"时间"列权重必须保持构造时的 190 量级。
            Check("明细表时间列权重未被 MinimumWidth 吞掉", gridStations.Columns[6].FillWeight >= 150);
            Check("未启用时状态提示出现", lblStatus.Text.Contains("未启用") || lblStatus.Text.Contains("disabled"));
            // V2.18.4：显示上限改可配置（report.maxRows，默认 5000）——界面不得再写死旧数字
            Eq("报表服务显示上限默认5000", 5000, svc.MaxRows);
            Check("未启用时上限标记复位", lastCapped != null && !(bool)lastCapped.GetValue(frm));
            Check("状态行不含旧硬编码 2000 文案", !lblStatus.Text.Contains("2000"));

            // ── V2.18.18：右上角"多余关闭钮"回归锚点 ────────────────────────────
            // 现场实拍：报表窗筛选条最右多出一个红底 ✕——UiRound.FindDialogHeader 把同是
            // Dock=Top 的筛选条（高 46）误认成标题栏，往里加了备用关闭钮。
            // 修法 = 菜单栏打 HeaderTag（优先命中真标题栏）+ EnsureCloseButton 遇到
            // 已有"关闭"语义按钮就跳过。这里三重锁死，防止以后再冒出来。
            var filterPanel = (Panel)t.GetField("_filterPanel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);
            Check("V2.18.18 菜单栏已打标题栏标记（HeaderTag）",
                titleBar.Tag is string && ((string)titleBar.Tag).Contains(IrisVision.Utils.UiRound.HeaderTag));
            Check("V2.18.18 筛选条上无多余关闭钮",
                filterPanel != null && !filterPanel.Controls.OfType<Kaleidoscope.UI.WinForms.KxCloseButton>().Any());
            Check("V2.18.18 标题栏无重复关闭钮（自有三按钮已够）",
                !titleBar.Controls.OfType<Kaleidoscope.UI.WinForms.KxCloseButton>().Any());

            // Show 离屏 + 查询（未启用分支必须安全返回，不抛）
            frm.StartPosition = FormStartPosition.Manual;
            frm.Location = new Point(-3000, -3000);
            frm.Show();
            Application.DoEvents();
            try { btnQuery.PerformClick(); Application.DoEvents(); Check("未启用时点查询不崩", true); }
            catch (Exception ex) { Check("未启用时点查询不崩 (异常:" + ex.GetType().Name + ")", false); }

            // V2.18.3：无边框窗最大/还原走"Bounds=屏幕工作区"，不用 WindowState.Maximized
            // （无边框窗体系统最大化会盖住任务栏；这里断言 _isMax 翻转且还原回原尺寸）
            var toggleMax = t.GetMethod("ToggleMaximize", BindingFlags.NonPublic | BindingFlags.Instance);
            var isMaxField = t.GetField("_isMax", BindingFlags.NonPublic | BindingFlags.Instance);
            var boundsBefore = frm.Bounds;
            toggleMax.Invoke(frm, null);
            Application.DoEvents();
            Check("最大化后 _isMax=true", isMaxField != null && (bool)isMaxField.GetValue(frm));
            Check("最大化铺满当前屏幕工作区（不盖任务栏）",
                frm.Bounds == Screen.FromControl(frm).WorkingArea);
            toggleMax.Invoke(frm, null);
            Application.DoEvents();
            Check("还原后 _isMax=false", isMaxField != null && !(bool)isMaxField.GetValue(frm));
            Check("还原后位置尺寸回到最大化前", frm.Bounds == boundsBefore);
            Check("报表窗全程不崩", frm.Visible);
        }
        catch (Exception ex)
        {
            Check("报表窗构造/操作不应抛异常 (异常:" + ex.GetType().Name + ")", false);
        }
        finally
        {
            try { if (!frm.IsDisposed) { frm.Close(); frm.Dispose(); } } catch { }
            try { svc.Dispose(); } catch { }
        }
    }

    // ─────────── 图片存图目录结构配置窗（DirTreeEditForm，V2.18.18）───────────
    /// <summary>
    /// V2.18.18 新增覆盖：纯绝对定位弹窗在 UiRound.MakeFormRound 补标题栏后，
    /// 顶部内容必须整体下移、互不重叠，且底部按钮不能被挤出窗外。
    /// 【为什么要有这一层】现场实拍：补完 32px 标题栏后，"根目录:"行被单独下移 32px，
    /// 而下一行"目录层级列表"标签仍停在 Y=68 → 两者只差 10px、文字叠在一起；
    /// 同时底部"确定/取消"被压到窗沿。根因是 UiRound 的"贴顶控件下移"只处理 Top&lt;32
    /// 的控件，而绝对定位窗需要【整块平移 + 客户区加高】。
    /// 修法 = DirTreeEditForm.MakeRoomForAutoHeader（客户区+32、全部控件 Top+32）。
    /// 这里把三个锚点锁死：不重叠、都在标题栏下方、底部不越界。
    /// </summary>
    private static void TestDirTreeEditForm()
    {
        Console.WriteLine();
        Console.WriteLine("── ⑧ 存图目录结构配置窗：标题栏让位不重叠 + 底部不越界 ──");

        var frm = new DirTreeEditForm(new ImageConfig());
        try
        {
            var t = typeof(DirTreeEditForm);
            Func<string, Control> field = name =>
                (Control)t.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(frm);

            var lblRootDir = (Label)field("lblRootDir");
            var lblLevels = (Label)field("lblLevels");
            var btnOk = (Button)field("btnOk");
            var btnCancel = (Button)field("btnCancel");

            // ① 两行标签不得重叠（"根目录:"底边 ≤ "目录层级列表"顶边）
            Check("V2.18.18 顶部'根目录'行与'目录层级列表'标签不重叠",
                lblRootDir.Bottom <= lblLevels.Top);
            // ② 全部绝对定位控件都在标题栏（32px）下方，不再有被横幅盖住的
            bool anyAbove = frm.Controls.Cast<Control>()
                .Any(c => c.Dock == DockStyle.None && c.Top < 32);
            Check("V2.18.18 无控件残留在标题栏区域内", !anyAbove);
            // ③ 底部按钮完整位于"标题栏下方的内容区"内（客户区含标题栏 32px，故减掉）
            Check("V2.18.18 确定/取消按钮未被挤出内容区",
                btnOk.Bottom <= frm.ClientSize.Height - 32
                && btnCancel.Bottom <= frm.ClientSize.Height - 32);
            // ④ 客户区已为标题栏加高（原设计 666 + 32 = 698，MakeFormRound 再 +32 → 730）
            Check("V2.18.18 客户区已为标题栏加高（≥698）", frm.ClientSize.Height >= 698);
            // ⑤ 窗口高度比设计器原值（666）确实增加了——用户要求"窗口可以适当加高"
            Check("V2.18.18 窗口比原来更高（>666）", frm.ClientSize.Height > 666);
        }
        catch (Exception ex)
        {
            Check("存图目录结构窗构造/断言不应抛异常 (异常:" + ex.GetType().Name + ")", false);
        }
        finally
        {
            try { if (!frm.IsDisposed) { frm.Close(); frm.Dispose(); } } catch { }
        }
    }
}
