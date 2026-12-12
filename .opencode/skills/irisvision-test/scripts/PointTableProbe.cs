// ============================================================================
//  IrisVision 混淆产物反射探针（发布前守门，run-e2e-obf.ps1 调用）
// ----------------------------------------------------------------------------
//  【为什么需要它】V2.18.70 发布包现场报错：
//      System.ArgumentException: 不存在名为 Display 的字段。
//    根因 = 点位表窗体（PointTableForm）的私有嵌套类属性名被 Obfuscar 改名，
//    而 DataGridViewComboBoxColumn.DisplayMember = "Display" 是**编译期字符串、
//    不会跟着改**，DataGridView 内部按旧名反射数据源元素类型的属性 → 抛异常。
//    Debug/Release 未混淆版属性名不变 → 本地怎么点都正常，**只有发布版才炸**。
//    修法 = 下拉数据源改 DataTable（列名是运行期数据，不参与类型成员反射）。
//
//  【本探针做什么】加载**被测目录里真实的 IrisVision.exe**（混淆后类名变成 a.H 之类），
//    按**构造签名**（稳定、不受混淆影响）找到点位表窗体，传入 2 台相机 + 3 个点位
//    真实构造一遍（点位必须非空，否则不会走 grid.Rows.Add → 碰不到那段反射路径，
//    构造成功说明不了问题），再反射检查两个下拉列的数据源契约。
//      · 修复前（V2.18.70 混淆产物）→ 构造抛异常 → PROBE-FAIL（能复现现场事故）
//      · 修复后（V2.18.71 起）→ 构造成功 + 列契约成立 → PROBE-PASS
//
//  【调用方式】PointTableProbe.exe <被测目录> [日志文件路径]
//    · 结果同时写入日志文件（UTF-8 无 BOM）与标准输出；日志首行是 PROBE-PASS/PROBE-FAIL，
//      调用方**读文件**判定，不受控制台代码页影响（中文异常消息不会乱码误判）。
//    · 退出码：0=PASS，1=FAIL（含构造异常），2=用法/产物缺失。
//    · 不执行 Program.Main → 不占单实例 Mutex，可与已安装程序共存。
//    · 只用反射 + Models 命名空间（obfuscar.xml 已 SkipNamespace，类型/属性名稳定）。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;         // DataTable（下拉数据源契约检查）
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

internal static class PointTableProbe
{
    /// <summary>期望的表格行数 = BuildTables 给出的点位总数（改数据构造必须同步这里）。</summary>
    private const int ExpectedRows = 3;

    private static string _probeDir;
    private static readonly StringBuilder _log = new StringBuilder();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("usage: PointTableProbe.exe <app-dir> [log-file]");
            return 2;
        }

        _probeDir = Path.GetFullPath(args[0]);
        string logPath = args.Length > 1 ? args[1] : null;
        string exePath = Path.Combine(_probeDir, "IrisVision.exe");

        int code;
        try
        {
            code = Run(exePath);
        }
        catch (Exception ex)
        {
            Write("PROBE-FAIL");
            Write("探针自身异常：");
            Write(ex.ToString());
            code = 1;
        }

        if (!string.IsNullOrEmpty(logPath))
        {
            try
            {
                // UTF-8 无 BOM：调用方用 Get-Content -Encoding UTF8 读取
                File.WriteAllText(logPath, _log.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Console.WriteLine("写出日志文件失败：" + ex.Message);
                if (code == 0) code = 1;
            }
        }

        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        Console.Write(_log.ToString());
        return code;
    }

    private static void Write(string line)
    {
        _log.AppendLine(line);
    }

    private static int Run(string exePath)
    {
        if (!File.Exists(exePath))
        {
            Write("PROBE-FAIL");
            Write("找不到被测程序：" + exePath);
            return 2;
        }

        AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Assembly asm = Assembly.LoadFrom(exePath);
        Write("被测程序：" + exePath);
        Write("程序集：" + asm.FullName);

        // Models 命名空间在 obfuscar.xml 里被 SkipNamespace 跳过 → 这些名字稳定可用。
        Type camType = asm.GetType("IrisVision.Models.CameraConfig", true);
        Type spType = asm.GetType("IrisVision.Models.StationProgramItem", true);
        Type wpType = asm.GetType("IrisVision.Models.WindowPointItem", true);

        ConstructorInfo ctor = FindPointTableCtor(asm, camType, spType, wpType);
        if (ctor == null)
        {
            Write("PROBE-FAIL");
            Write("程序集里找不到点位表窗体构造（Form + string + List<CameraConfig> + "
                + "Dictionary<int,List<StationProgramItem>> + List<WindowPointItem>）");
            return 1;
        }
        Write("被测类型（混淆后名）：" + ctor.DeclaringType.FullName);

        object cams = BuildCameras(camType);
        object tables = BuildTables(spType);
        object wps = BuildWindowMap(wpType);

        Stopwatch sw = Stopwatch.StartNew();
        object form;
        try
        {
            form = ctor.Invoke(new object[] { "Z121-A", cams, tables, wps });
        }
        catch (TargetInvocationException tie)
        {
            Exception inner = tie.InnerException ?? tie;
            Write("PROBE-FAIL");
            Write("构造点位表窗体抛异常（" + sw.ElapsedMilliseconds + " ms）：");
            Write(inner.ToString());
            return 1;
        }
        sw.Stop();
        Write("窗体构造成功（" + sw.ElapsedMilliseconds + " ms）——"
            + "显示成员/值成员的解析在混淆产物上成立");

        // 再验列契约（不依赖被混淆的私有字段名，递归找控件树）：
        //   · 两个 ComboBox 列的数据源必须是 DataTable；
        //   · DisplayMember/ValueMember 指向的列必须真实存在；
        //   · 表格行数必须 = 我们给的 3 个点位（证明 Rows.Add 走过成员解析路径）。
        int code = 0;
        try
        {
            var grid = FindFirstGrid(form as Control);
            if (grid == null)
            {
                Write("PROBE-FAIL");
                Write("点位表窗体里找不到 DataGridView");
                code = 1;
            }
            else
            {
                var combos = new List<DataGridViewComboBoxColumn>();
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    var cb = col as DataGridViewComboBoxColumn;
                    if (cb != null) combos.Add(cb);
                }
                Write("下拉列数量：" + combos.Count + "（期望 2）");
                Write("表格行数：" + grid.Rows.Count + "（期望 " + ExpectedRows + "）");

                bool ok = combos.Count == 2 && grid.Rows.Count == ExpectedRows;
                for (int i = 0; i < combos.Count; i++)
                {
                    var cb = combos[i];
                    var table = cb.DataSource as DataTable;
                    bool tableOk = table != null;
                    bool displayOk = tableOk
                        && table.Columns.Contains(cb.DisplayMember ?? string.Empty);
                    bool valueOk = tableOk
                        && table.Columns.Contains(cb.ValueMember ?? string.Empty);
                    if (!tableOk || !displayOk || !valueOk) ok = false;
                    Write("  列[" + i + "] " + cb.Name
                        + "：数据源=" + (table == null ? cb.DataSource ?? "(null)" : "DataTable")
                        + "，DisplayMember=" + cb.DisplayMember + (displayOk ? " ✔" : " ✘")
                        + "，ValueMember=" + (cb.ValueMember ?? "(null)") + (valueOk ? " ✔" : " ✘")
                        + "，候选数=" + (table == null ? -1 : table.Rows.Count));
                }

                Write(ok ? "PROBE-PASS" : "PROBE-FAIL");
                if (ok)
                {
                    Write("结论：混淆产物上点位表窗体可构造、下拉列契约成立（V2.18.70 的"
                        + "“不存在名为 Display 的字段”不再复现）");
                }
                else
                {
                    Write("结论：下拉列契约不成立，请检查 BindColumns 是否仍用自定义类型当数据源");
                    code = 1;
                }
            }
        }
        finally
        {
            var f = form as Form;
            if (f != null) { try { f.Dispose(); } catch { } }
        }
        return code;
    }

    /// <summary>依赖 dll 与 exe 同目录，加载失败时从被测目录解析。</summary>
    private static Assembly OnResolve(object sender, ResolveEventArgs e)
    {
        try
        {
            string name = new AssemblyName(e.Name).Name + ".dll";
            string p = Path.Combine(_probeDir, name);
            if (File.Exists(p)) return Assembly.LoadFrom(p);
        }
        catch { }
        return null;
    }

    /// <summary>递归找控件树里第一个 DataGridView。</summary>
    private static DataGridView FindFirstGrid(Control root)
    {
        if (root == null) return null;
        var self = root as DataGridView;
        if (self != null) return self;
        foreach (Control child in root.Controls)
        {
            DataGridView found = FindFirstGrid(child);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>
    /// 按构造签名锁定点位表窗体（混淆后类名不可用，签名却是稳定的）：
    /// (string, List&lt;CameraConfig&gt;, Dictionary&lt;int, List&lt;StationProgramItem&gt;&gt;, List&lt;WindowPointItem&gt;)。
    /// </summary>
    private static ConstructorInfo FindPointTableCtor(Assembly asm, Type camType, Type spType, Type wpType)
    {
        Type camList = typeof(List<>).MakeGenericType(camType);
        Type spList = typeof(List<>).MakeGenericType(spType);
        Type dict = typeof(Dictionary<,>).MakeGenericType(typeof(int), spList);
        Type wpList = typeof(List<>).MakeGenericType(wpType);

        foreach (Type t in asm.GetTypes())
        {
            if (t.IsAbstract || !typeof(Form).IsAssignableFrom(t)) continue;
            foreach (ConstructorInfo c in t.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                ParameterInfo[] ps = c.GetParameters();
                if (ps.Length != 4) continue;
                if (ps[0].ParameterType != typeof(string)) continue;
                if (ps[1].ParameterType != camList) continue;
                if (ps[2].ParameterType != dict) continue;
                if (ps[3].ParameterType != wpList) continue;
                return c;
            }
        }
        return null;
    }

    private static object BuildCameras(Type camType)
    {
        Type listType = typeof(List<>).MakeGenericType(camType);
        IList list = (IList)Activator.CreateInstance(listType);
        int[] ids = new int[] { 2, 1 };
        string[] names = new string[] { "上相机", "下相机" };
        for (int i = 0; i < ids.Length; i++)
        {
            object cam = Activator.CreateInstance(camType);
            camType.GetProperty("CameraId").SetValue(cam, ids[i], null);
            camType.GetProperty("Name").SetValue(cam, names[i], null);
            list.Add(cam);
        }
        return list;
    }

    /// <summary>
    /// 每台相机若干点位 —— 必须非空，才会走到 grid.Rows.Add 触发成员反射。
    /// 点位总数决定表格行数：相机2 两个 + 相机1 一个 = <b>3 行</b>（与下方断言一致，改这里必须同步改断言）。
    /// </summary>
    private static object BuildTables(Type spType)
    {
        Type spList = typeof(List<>).MakeGenericType(spType);
        Type dict = typeof(Dictionary<,>).MakeGenericType(typeof(int), spList);
        IDictionary tables = (IDictionary)Activator.CreateInstance(dict);

        // 相机 2：点位 1、2
        IList list2 = (IList)Activator.CreateInstance(spList);
        for (int st = 1; st <= 2; st++)
        {
            object it = Activator.CreateInstance(spType);
            spType.GetProperty("StationNo").SetValue(it, st, null);
            spType.GetProperty("ProgramNo").SetValue(it, 13, null);
            list2.Add(it);
        }
        tables[2] = list2;

        // 相机 1：点位 1
        IList list1 = (IList)Activator.CreateInstance(spList);
        object only = Activator.CreateInstance(spType);
        spType.GetProperty("StationNo").SetValue(only, 1, null);
        spType.GetProperty("ProgramNo").SetValue(only, 5, null);
        list1.Add(only);
        tables[1] = list1;

        return tables;
    }

    private static object BuildWindowMap(Type wpType)
    {
        Type wpList = typeof(List<>).MakeGenericType(wpType);
        IList list = (IList)Activator.CreateInstance(wpList);
        int[] ids = new int[] { 2, 2, 1 };
        int[] sts = new int[] { 1, 2, 1 };
        for (int i = 0; i < ids.Length; i++)
        {
            object p = Activator.CreateInstance(wpType);
            wpType.GetProperty("CameraId").SetValue(p, ids[i], null);
            wpType.GetProperty("StationNo").SetValue(p, sts[i], null);
            list.Add(p);
        }
        return list;
    }
}
