using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using IrisVision.Models;
using IrisVision.Utils;

namespace IrisVision.Views
{
    /// <summary>
    /// 点位表维护弹窗（V2.18.53 重做，取代 V2.18.36 的"起点~终点 + 默认程序号"三行小弹窗）。
    ///
    /// 【为什么重做（用户原话："乍一眼看完不知道作用是什么"）】
    ///   旧弹窗只有"每台相机一行：已有点位 / 起点 / 终点 / 默认程序号"，用户看完只知道
    ///   "能批量补一段区间"，却看不到**这个型号到底有哪些点位、每个点位对应哪个程序号、
    ///   挂在哪个窗口**——而这些才是现场真正要核对的东西。
    ///   新弹窗改成**一张全量表格**：一行 = 一个点位，四列 = 相机 / 点位号 / 程序号 / 所在窗口，
    ///   打开就能一眼看全；行可增可删、每格可直接改，改完点【保存】才生效。
    ///
    /// 【编辑副本（本工程红线，参考 ModelIndexEditForm / WindowPointForm）】
    ///   构造时把调用方给的"相机 → 点位表"**深拷贝**成本窗体私有的 _tables；
    ///   表格只读写这份副本。【取消】直接关闭、一个字节都不回传；【保存】才把结果装进
    ///   <see cref="ResultTables"/> 交给调用方写回编辑副本（再由 WindowPointForm 点【确定】
    ///   写进相机配置）。所以"没点保存直接退出 = 不生效、不落盘"是本类的硬约束。
    ///
    /// 【列与编辑口径】
    ///   · 相机：下拉（候选 = 传入的全部相机，Value 存 CameraId 整数，重名也不会串）；
    ///   · 点位号：整数 1~9999，保存时校验"同一相机下不能重复"；
    ///   · 程序号：下拉（【不切换】=-1 + 0~127），-1 表示"拍前不切程序"但**点位行保留**
    ///     （V2.18.36 定稿语义：点位行=这台相机负责该点位，与切不切程序是两件事）；
    ///   · 所在窗口：**只读**，显示该点位当前挂在第几号窗口（"—"=未分配），
    ///     让用户在删行前就知道"删掉它，窗口 7 会变空"。
    ///
    /// 【增删行】
    ///   · 【新增行】：末尾追加一行（相机=当前选中行的相机或第一台、点位号=该相机下一个可用号、
    ///     程序号=不切换）。**不用 DataGridView 自带"* 新行"**——未提交的新行被删除会抛
    ///     "无法删除未提交的新行"异常（V2.14.29 现场报错），统一由按钮显式加行；
    ///   · 【删除选中】/ Delete 键：删除当前选中行（支持 Ctrl/Shift 多选）。
    ///
    /// 【选中行高亮（V2.15.22 红线）】
    ///   DataGridViewComboBoxColumn 的单元格用 ComboBox 引擎画背景，会忽略
    ///   DefaultCellStyle.SelectionBackColor——只设颜色的话"选中哪一行几乎看不出来"。
    ///   必须用 CellPainting 强制铺一层高亮底色再画内容（见 HookGrid）。
    ///
    /// 【尺寸自适应】
    ///   弹窗高度按行数算（行少时紧凑、行多时长到上限后由表格自己出滚动条），
    ///   避免"只有 4 个点位却撑出 600px 空白"或"40 个点位只看到 5 行"。
    ///
    /// 【混淆红线（V2.18.71 现场事故）】
    ///   两个下拉列的数据源**必须是 <c>DataTable</c>**，<b>绝不能</b>塞
    ///   <c>List&lt;自定义类&gt;</c> 配 <c>DisplayMember = "属性名"</c>：发布版过 Obfuscar 会把
    ///   私有嵌套类的属性名改名，而成员名是**编译期字符串**、不跟着改，DataGridView 按旧名反射
    ///   就会抛 <c>"不存在名为 Display 的字段"</c>（Debug 版永远复现不了）。
    ///   详细原因与正确写法见 <see cref="BindColumns"/> 与 <see cref="CamOption"/> 的注释。
    /// </summary>
    public partial class PointTableForm : Form
    {
        /// <summary>当前维护的产品型号名（只用于标题与日志，点位表按型号由调用方选定）。</summary>
        private readonly string _modelName;

        /// <summary>相机候选（相机ID + 显示名）；顺序=调用方相机列表顺序（前上后下）。</summary>
        private readonly List<CamOption> _cameras = new List<CamOption>();

        /// <summary>
        /// 编辑副本：相机ID → 该相机在当前型号下的点位表（构造时深拷贝传入值）。
        /// 表格单元格改动会即时同步到这里（见 Grid_CellValueChanged），保存时再整体输出。
        /// </summary>
        private readonly Dictionary<int, List<StationProgramItem>> _tables
            = new Dictionary<int, List<StationProgramItem>>();

        /// <summary>点位 → 所在窗口号（1 起；0=未分配）。仅用于"所在窗口"只读列展示。</summary>
        private readonly Dictionary<string, int> _windowOf = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>初始化期间置 true，抑制 CellValueChanged 的重复同步（避免建表时反复改副本）。</summary>
        private bool _loading;

        /// <summary>【保存】是否已点过（调用方据此决定要不要写回编辑副本）。</summary>
        public bool Saved { get; private set; }

        /// <summary>
        /// 保存结果：相机ID → 该型号的完整点位表（已去空行、按点位号升序）。
        /// 只有 <see cref="Saved"/>=true 时有效；未保存为 null。
        /// </summary>
        public Dictionary<int, List<StationProgramItem>> ResultTables { get; private set; }

        /// <summary>
        /// 相机候选（内存载体：CameraId + 相机名）。
        /// <para><b>【绝不要把它直接当 DataGridViewComboBoxColumn 的数据源】（V2.18.71 混淆事故血泪）</b>
        /// 发布版要过 Obfuscar 混淆，私有嵌套类的 <c>Id/Name/Display</c> 属性名会被改名
        /// （实测混淆后类名是 <c>a.H</c>、属性成了 <c>a/b/c</c>）；而
        /// <c>DisplayMember = "Display"</c> 是<b>编译期字符串、不会跟着改</b>，
        /// DataGridViewComboBoxCell 于是按旧名反射 → 抛
        /// <c>System.ArgumentException: 不存在名为 Display 的字段。</c>
        /// （V2.18.70 现场实拍：点【点位表…】按钮直接弹"未处理的异常"对话框）。
        /// 所以两个下拉列的数据源统一走 <see cref="BindColumns"/> 里现建的 <c>DataTable</c>——
        /// DataTable 的<b>列名是运行期数据、不经过类型反射</b>，混淆后照样按名匹配，从根上免疫。
        /// 本类只作内存载体（重名时给下拉文案补 ID），属性名被混淆不影响任何功能。</para>
        /// </summary>
        private sealed class CamOption
        {
            public int Id { get; set; }
            public string Name { get; set; }
            /// <summary>下拉里显示的文字：重名时补上 ID，保证用户能区分（"上相机 (2)"）。</summary>
            public string Display { get; set; }
        }

        /// <summary>
        /// 创建点位表弹窗。
        /// </summary>
        /// <param name="modelName">产品型号名（标题显示用）。</param>
        /// <param name="cameras">相机列表（取 CameraId 与 Name；null 元素跳过）。</param>
        /// <param name="initialTables">
        /// 各相机在**当前型号**下的点位表初值（调用方已克隆好的编辑副本视图）。
        /// 本类会再深拷贝一次，绝不修改传入的列表对象。
        /// </param>
        /// <param name="windowMap">
        /// 当前型号的窗口↔点位映射（编辑副本），用于"所在窗口"列显示点位挂在哪扇窗。
        /// 传 null 时该列全部显示"—"。
        /// </param>
        public PointTableForm(
            string modelName,
            List<CameraConfig> cameras,
            Dictionary<int, List<StationProgramItem>> initialTables,
            List<WindowPointItem> windowMap)
        {
            _modelName = modelName ?? "";

            // ① 相机候选：CameraId 优先，0/负数时按行序兜底（与 WindowPointForm 同口径）。
            var camList = cameras ?? new List<CameraConfig>();
            var nameCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < camList.Count; i++)
            {
                var cam = camList[i];
                if (cam == null) continue;
                int id = cam.CameraId > 0 ? cam.CameraId : i + 1;
                if (_cameras.Any(x => x.Id == id)) continue;      // 重复 ID 只取第一台（配置异常兜底）
                string name = string.IsNullOrWhiteSpace(cam.Name)
                    ? I18n.T($"相机{id}", $"Cam{id}")
                    : cam.Name.Trim();
                nameCount.TryGetValue(name, out int n);
                nameCount[name] = n + 1;
                _cameras.Add(new CamOption { Id = id, Name = name, Display = name });
            }
            // 重名相机在下拉里补 ID，避免"两个上相机"分不清（现场手改配置可能出现）。
            foreach (var c in _cameras)
            {
                if (nameCount.TryGetValue(c.Name, out int n) && n > 1)
                    c.Display = $"{c.Name} ({c.Id})";
            }

            // ② 深拷贝点位表（取消绝不影响调用方数据）。
            if (initialTables != null)
            {
                foreach (var kv in initialTables)
                {
                    var copy = new List<StationProgramItem>();
                    if (kv.Value != null)
                    {
                        foreach (var it in kv.Value)
                        {
                            if (it == null || it.StationNo < 1) continue;
                            copy.Add(new StationProgramItem { StationNo = it.StationNo, ProgramNo = it.ProgramNo });
                        }
                    }
                    copy.Sort((a, b) => a.StationNo.CompareTo(b.StationNo));
                    _tables[kv.Key] = copy;
                }
            }

            // ③ 窗口归属索引：键 "相机ID:点位号"（与运行时反查键同口径）。
            if (windowMap != null)
            {
                for (int i = 0; i < windowMap.Count; i++)
                {
                    var p = windowMap[i];
                    if (p == null || p.StationNo < 1) continue;
                    string key = p.CameraId + ":" + p.StationNo;
                    if (!_windowOf.ContainsKey(key)) _windowOf[key] = i + 1;   // 重复映射只认第一扇窗
                }
            }

            InitializeComponent();

            // V2.16.5 品牌图标：标题栏/任务栏统一取 exe 内嵌主图标。
            var appIcon = AppIcon.Get();
            if (appIcon != null) this.Icon = appIcon;

            HookGrid();
            BindColumns();
            LoadRows();
            ApplyLanguage();
            ApplyTheme();
            FitHeightToRows();

            // 圆角化 + 屏幕适配（本窗已有蓝色横幅，MakeFormRound 只会补关闭钮）。
            UiRound.MakeFormRound(this);
            UiLayout.FitDialog(this);
            // V2.18.53：FitDialog 的 Control.Scale 不会缩放 DataGridView 的行高，
            // 必须按缩放后的真实行高再收口一次高度，否则表格下方留一片空白（实拍坐实）。
            AdjustHeightToRows();
        }

        // ==================================================================
        // 表格搭建
        // ==================================================================

        /// <summary>
        /// 挂表格事件：值变更同步副本、删除键接管、选中行高亮、双击进编辑、
        /// DataError 兜底（下拉值非法时不让程序抛异常）。
        /// </summary>
        private void HookGrid()
        {
            // 双缓冲：行多时滚动/改值不闪（DataGridView 的 DoubleBuffered 是 protected，
            // 只能反射打开——这是 WinForms 社区的标准做法，失败也不影响功能）。
            try
            {
                typeof(DataGridView).GetProperty("DoubleBuffered",
                    BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(grid, true, null);
            }
            catch { /* 反射失败只影响观感，不拦使用 */ }

            grid.CellValueChanged += Grid_CellValueChanged;
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                // 下拉/文本改完立即提交，避免"改完直接点保存，值还在编辑态没落进单元格"。
                if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.KeyDown += Grid_KeyDown;
            grid.DataError += (s, e) => { e.ThrowException = false; };   // 下拉值非法/越界一律吞掉
            grid.CellPainting += Grid_CellPainting;

            // 双击进编辑（EditOnEnter 已经能点一次进编辑，这里补"双击任意格直接改"的顺手感）。
            grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                if (grid.Columns[e.ColumnIndex].ReadOnly) return;
                grid.BeginEdit(true);
            };

            btnAddRow.Click += (s, e) => AddRow();
            btnDelRow.Click += (s, e) => DeleteSelectedRows();
            btnSave.Click += (s, e) => OnSave();
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
        }

        /// <summary>
        /// 绑定相机列与程序号列的下拉候选。
        /// <para><b>为什么数据源是 DataTable、而不是 List&lt;自定义类&gt;（V2.18.71 混淆事故的根治）</b>：
        /// <c>DisplayMember</c>/<c>ValueMember</c> 只能填字符串，DataGridView 内部会用
        /// <c>PropertyDescriptor</c> <b>按这个名字反射</b>数据源元素类型的属性。
        /// 发布版经过 Obfuscar 混淆后自定义类的属性名全被改名、字符串却不会变，
        /// 运行时必抛"不存在名为 X 的字段"（V2.18.70 现场实拍：点【点位表…】立即弹未处理异常）。
        /// DataTable 的"列名"是<b>运行期数据</b>（由 <c>Columns.Add("Id", …)</c> 现建），
        /// 不参与类型成员反射，混淆对它零影响 → 这类绑定从此免疫。</para>
        /// <para>仍然用 ValueMember 存整数（而不是直接塞显示文本）：
        /// 相机重名、程序号 0 与【不切换】这类场景靠 ID 才不会有歧义。</para>
        /// </summary>
        private void BindColumns()
        {
            // ① 相机列：Id（写进单元格的值）+ Display（下拉里看到的文字）。
            var camTable = new DataTable();
            camTable.Columns.Add("Id", typeof(int));
            camTable.Columns.Add("Display", typeof(string));
            foreach (var cam in _cameras)
                camTable.Rows.Add(cam.Id, cam.Display);
            colCamera.DataSource = camTable;
            colCamera.DisplayMember = "Display";
            colCamera.ValueMember = "Id";
            colCamera.ValueType = typeof(int);

            // ② 程序号列：【不切换】+ 0~127（0 是合法程序号，不是"未设置"）。
            var progTable = new DataTable();
            progTable.Columns.Add("Value", typeof(int));
            progTable.Columns.Add("Text", typeof(string));
            progTable.Rows.Add(-1, I18n.T("不切换", "No switch"));
            for (int p = 0; p <= 127; p++)
                progTable.Rows.Add(p, p.ToString(System.Globalization.CultureInfo.InvariantCulture));
            colProgram.DataSource = progTable;
            colProgram.DisplayMember = "Text";
            colProgram.ValueMember = "Value";
            colProgram.ValueType = typeof(int);
        }

        /// <summary>
        /// 把编辑副本里的点位铺进表格：按"相机列表顺序 + 点位号升序"排，
        /// 让相邻点位挨着显示（与主界面窗口铺排顺序一致，便于对照）。
        /// </summary>
        private void LoadRows()
        {
            _loading = true;
            try
            {
                grid.Rows.Clear();

                // ① 先按相机顺序输出（配置里存在但表为空的相机也保留，用户可点【新增行】补）
                foreach (var cam in _cameras)
                {
                    if (!_tables.TryGetValue(cam.Id, out var list) || list == null) continue;
                    foreach (var it in list.OrderBy(x => x.StationNo))
                        AddGridRow(cam.Id, it.StationNo, it.ProgramNo);
                }

                // ② 兜底：表里出现了"不在相机候选里"的相机ID（配置手改/相机被删）——
                //    把它的点位挂到第一台相机下，避免用户看不到这批点位（保存后即归位）。
                if (_cameras.Count > 0)
                {
                    foreach (var kv in _tables)
                    {
                        if (_cameras.Any(c => c.Id == kv.Key)) continue;
                        if (kv.Value == null) continue;
                        foreach (var it in kv.Value.OrderBy(x => x.StationNo))
                            AddGridRow(_cameras[0].Id, it.StationNo, it.ProgramNo);
                        LogHelper.Warn($"点位表：相机ID={kv.Key} 不在相机列表中，其 {kv.Value.Count} 个点位临时归到【{_cameras[0].Name}】");
                    }
                }
            }
            finally
            {
                _loading = false;
            }
            RefreshSummary();
        }

        /// <summary>追加一行到表格（只画界面，不碰编辑副本）。</summary>
        private void AddGridRow(int cameraId, int stationNo, int programNo)
        {
            int rowIndex = grid.Rows.Add(cameraId, stationNo, programNo, WindowText(cameraId, stationNo));
            var row = grid.Rows[rowIndex];
            row.Tag = null;
            // 新行/改过号的行，"所在窗口"要跟着相机与点位变——在 CellValueChanged 里刷新。
        }

        /// <summary>"所在窗口"列文案：命中显示"窗口 N"，否则"—"（英文 "—" 同符号，无需翻译）。</summary>
        private string WindowText(int cameraId, int stationNo)
        {
            if (cameraId <= 0 || stationNo < 1) return "—";
            return _windowOf.TryGetValue(cameraId + ":" + stationNo, out int win) && win > 0
                ? I18n.T($"窗口 {win}", $"Window {win}")
                : "—";
        }

        // ==================================================================
        // 表格交互
        // ==================================================================

        /// <summary>
        /// 单元格改完：把值同步进编辑副本（相机/点位号/程序号三列）。
        /// <para>相机或点位号一变，"所在窗口"列立刻重算——用户能马上看到
        /// "这个点位现在挂在哪扇窗"。</para>
        /// </summary>
        private void Grid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_loading || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;

            var row = grid.Rows[e.RowIndex];
            int camId = ToInt(ReadCell(row, colCamera.Index), 0);
            int station = ToInt(ReadCell(row, colStation.Index), 0);

            // 相机/点位变了 → 刷新"所在窗口"只读列（别整表刷新，避免打断用户正在编辑的格）。
            if (e.ColumnIndex == colCamera.Index || e.ColumnIndex == colStation.Index)
            {
                var winCell = row.Cells[colWindow.Index];
                string text = WindowText(camId, station);
                if (!string.Equals(winCell.Value?.ToString(), text, StringComparison.Ordinal))
                    winCell.Value = text;
            }
            RefreshSummary();
        }

        /// <summary>
        /// Delete 键删除选中行（与【删除选中】按钮共用 <see cref="DeleteSelectedRows"/>）。
        /// <para>正在编辑单元格文本时 Delete 是"删字符"，必须放行给编辑控件。</para>
        /// </summary>
        private void Grid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Delete) return;
            if (grid.IsCurrentCellInEditMode) return;
            DeleteSelectedRows();
            e.Handled = true;
        }

        /// <summary>
        /// 单元格自绘（两条职责，V2.18.53）：
        /// <para><b>① 选中行高亮（V2.15.22 红线）</b>：DataGridViewComboBoxColumn 的单元格用
        /// ComboBox 引擎画背景，会忽略 <c>DefaultCellStyle.SelectionBackColor</c>——只设颜色的话
        /// "选中哪一行几乎看不出来"。必须自己铺一层高亮底再画内容。</para>
        /// <para><b>② 下拉列跟随主题</b>：即使把 ComboBox 列设成 <c>FlatStyle=Flat</c>，它的
        /// 下拉小箭头仍由系统按钮渲染器画（浅色白方块 + 黑三角），深色主题下像一块白斑
        /// （实拍坐实）。这里连同箭头一起自绘，深浅两套主题配色才统一。</para>
        /// <para>普通列 + 未选中行直接返回，走 DataGridView 默认绘制（零开销、零回归）。</para>
        /// </summary>
        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;

            bool selected = grid.Rows[e.RowIndex].Selected;
            bool isCombo = grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn;
            if (!selected && !isCombo) return;      // 普通格未选中 → 默认绘制

            Color back = selected ? SystemColors.Highlight : AppTheme.InputBackground;
            Color fore = selected ? SystemColors.HighlightText : AppTheme.InputText;
            var font = e.CellStyle.Font ?? grid.Font;
            Rectangle cell = e.CellBounds;

            // ① 底色（ComboBox 列不会自己铺，必须手动画）
            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, cell);

            // ② 文字：居中、超长省略（与 DefaultCellStyle.Alignment=MiddleCenter 同观感）
            const int arrowWidth = 20;
            Rectangle textRect = isCombo
                ? new Rectangle(cell.X, cell.Y, Math.Max(1, cell.Width - arrowWidth), cell.Height)
                : cell;
            string text = Convert.ToString(e.FormattedValue) ?? "";
            TextRenderer.DrawText(e.Graphics, text, font, textRect, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // ③ 下拉箭头（自绘，跟主题色；系统那个白方块在深色下太刺眼）
            if (isCombo)
            {
                int cx = cell.Right - arrowWidth / 2 - 2;
                int cy = cell.Y + cell.Height / 2;
                Color arrowColor = selected ? SystemColors.HighlightText : AppTheme.TextSecondary;
                var oldMode = e.Graphics.SmoothingMode;
                try
                {
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var pen = new Pen(arrowColor, 1.6f))
                    {
                        e.Graphics.DrawLine(pen, cx - 4, cy - 2, cx, cy + 2);
                        e.Graphics.DrawLine(pen, cx, cy + 2, cx + 4, cy - 2);
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = oldMode;
                }
            }

            // ④ 网格线（手绘替代默认绘制后必须自己补，否则行间没有分隔线）
            using (var pen = new Pen(grid.GridColor))
            {
                e.Graphics.DrawLine(pen, cell.Left, cell.Bottom - 1, cell.Right - 1, cell.Bottom - 1);
                e.Graphics.DrawLine(pen, cell.Right - 1, cell.Top, cell.Right - 1, cell.Bottom - 1);
            }

            // ⑤ 当前单元格虚线焦点框（键盘操作时能看到位置）
            if (grid.CurrentCellAddress.X == e.ColumnIndex && grid.CurrentCellAddress.Y == e.RowIndex)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(cell, -1, -1), fore, back);

            e.Handled = true;
        }

        /// <summary>
        /// 【新增行】末尾追加一行：相机取"当前选中行的相机"（没有就第一台），
        /// 点位号取该相机在当前表里下一个可用号，程序号默认【不切换】。
        /// </summary>
        private void AddRow()
        {
            if (_cameras.Count == 0)
            {
                MessageBox.Show(this,
                    I18n.T("当前没有可用的相机，请先在设置页添加相机。",
                        "No camera available. Please add a camera in Settings first."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 相机：优先跟随当前选中行，其次第一台。
            int camId = _cameras[0].Id;
            int cur = grid.CurrentCell?.RowIndex ?? -1;
            if (cur >= 0 && cur < grid.Rows.Count)
            {
                int rowCam = ToInt(ReadCell(grid.Rows[cur], colCamera.Index), 0);
                if (_cameras.Any(c => c.Id == rowCam)) camId = rowCam;
            }

            int next = NextStationFor(camId);
            int idx = grid.Rows.Add(camId, next, -1, WindowText(camId, next));
            grid.Rows[idx].Tag = null;
            grid.CurrentCell = grid.Rows[idx].Cells[colStation.Index];
            grid.BeginEdit(true);
            RefreshSummary();
        }

        /// <summary>
        /// 该相机"下一个可用点位号"：**同时看编辑副本与表格现有行**（表格里可能有还没提交的新行），
        /// 取最大值 +1；空表从 1 起。
        /// </summary>
        private int NextStationFor(int cameraId)
        {
            int max = 0;
            if (_tables.TryGetValue(cameraId, out var list) && list != null)
            {
                foreach (var it in list)
                    if (it != null && it.StationNo > max) max = it.StationNo;
            }
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (ToInt(ReadCell(row, colCamera.Index), 0) != cameraId) continue;
                int st = ToInt(ReadCell(row, colStation.Index), 0);
                if (st > max) max = st;
            }
            return max + 1;
        }

        /// <summary>删除当前选中的行（支持 Ctrl/Shift 多选）；一行都没选时提示。</summary>
        private void DeleteSelectedRows()
        {
            var rows = grid.SelectedRows.Cast<DataGridViewRow>()
                .Where(r => !r.IsNewRow)
                .Select(r => r.Index)
                .Distinct()
                .OrderByDescending(i => i)
                .ToList();
            if (rows.Count == 0)
            {
                MessageBox.Show(this,
                    I18n.T("请先选中要删除的行（点行号区域或按 Ctrl/Shift 多选）。",
                        "Select the rows to delete first (click a row, or use Ctrl/Shift for several)."),
                    I18n.T("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            foreach (int i in rows) grid.Rows.RemoveAt(i);
            RefreshSummary();
        }

        /// <summary>刷新"共 N 个点位 · M 台相机"摘要（点位号/相机列有效才算）。</summary>
        private void RefreshSummary()
        {
            var byCam = new HashSet<int>();
            int count = 0;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                int camId = ToInt(ReadCell(row, colCamera.Index), 0);
                int st = ToInt(ReadCell(row, colStation.Index), 0);
                if (camId <= 0 || st < 1) continue;
                count++;
                byCam.Add(camId);
            }
            lblSummary.Text = I18n.T($"共 {count} 个点位 · {byCam.Count} 台相机",
                                     $"{count} point(s) · {byCam.Count} camera(s)");
        }

        // ==================================================================
        // 保存
        // ==================================================================

        /// <summary>
        /// 【保存】：收集表格 → 校验 → 装进 <see cref="ResultTables"/> → 关闭。
        /// <para><b>校验规则</b>：① 点位号必须是 1~9999 的整数（空/非数字拦下）；
        /// ② 同一相机下点位号不能重复（重复会让运行时反查落空、两扇窗抢同一个点位）。</para>
        /// <para><b>不做的事</b>：不写任何配置、不碰调用方的列表——回传结果由
        /// WindowPointForm 写进它自己的编辑副本，点主窗【确定】才落到相机配置。</para>
        /// </summary>
        private void OnSave()
        {
            // 先结束正在编辑的单元格，否则刚输入的值还停在编辑控件里读不到。
            grid.EndEdit();

            var result = new Dictionary<int, List<StationProgramItem>>();
            foreach (var cam in _cameras) result[cam.Id] = new List<StationProgramItem>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;

                object camRaw = ReadCell(row, colCamera.Index);
                int camId = ToInt(camRaw, 0);
                if (camId <= 0 || !result.ContainsKey(camId))
                {
                    MessageBox.Show(this,
                        I18n.T("有一行的【相机】没有选择或已失效，请重新选择后再保存。",
                            "A row has no valid camera. Please pick one before saving."),
                        I18n.T("点位表", "Point table"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                object stRaw = ReadCell(row, colStation.Index);
                if (!int.TryParse(Convert.ToString(stRaw)?.Trim(), out int station)
                    || station < 1 || station > 9999)
                {
                    MessageBox.Show(this,
                        I18n.T($"点位号「{stRaw}」无效：必须是 1~9999 的整数。",
                            $"Invalid point number \"{stRaw}\": it must be an integer from 1 to 9999."),
                        I18n.T("点位表", "Point table"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    grid.CurrentCell = row.Cells[colStation.Index];
                    return;
                }

                string key = camId + ":" + station;
                if (!seen.Add(key))
                {
                    var camName = _cameras.FirstOrDefault(c => c.Id == camId)?.Name ?? ("相机" + camId);
                    MessageBox.Show(this,
                        I18n.T($"【{camName}】的点位 {station} 出现了不止一次，请合并成一行。",
                            $"Camera \"{camName}\" has point {station} more than once. Please merge them."),
                        I18n.T("点位表", "Point table"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    grid.CurrentCell = row.Cells[colStation.Index];
                    return;
                }

                int program = ToInt(ReadCell(row, colProgram.Index), -1);
                if (program < -1 || program > 127) program = -1;   // 越界一律按"不切换"兜底

                result[camId].Add(new StationProgramItem { StationNo = station, ProgramNo = program });
            }

            // 排序（按点位号升序）：写回配置后表格/窗口铺排/日志读起来都顺。
            foreach (var list in result.Values) list.Sort((a, b) => a.StationNo.CompareTo(b.StationNo));

            // 整表清空的二次确认：清空后窗口数会塌成 1（ResolveLayout 按点位数算），
            // 属于"后果比想象大"的操作，值得拦一下。
            int total = result.Values.Sum(l => l.Count);
            if (total == 0)
            {
                var confirm = MessageBox.Show(this,
                    I18n.T("所有相机在该型号下都没有点位了。\r\n清空后该型号的窗口数会塌成 1 个，" +
                           "主界面窗口矩阵会随之收缩。\r\n\r\n确定要清空吗？",
                        "No point is left for any camera under this model.\r\n" +
                        "Clearing them collapses this model to a single window and shrinks the main window grid.\r\n\r\nClear anyway?"),
                    I18n.T("确认清空", "Confirm clear"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }

            ResultTables = result;
            Saved = true;
            DialogResult = DialogResult.OK;
            Close();
        }

        // ==================================================================
        // 语言 / 主题 / 尺寸
        // ==================================================================

        /// <summary>按当前语言刷新全部静态文字（模态期间语言不变，构造末尾调一次即可）。</summary>
        private void ApplyLanguage()
        {
            Text = I18n.T("点位表 - " + _modelName, "Point table - " + _modelName);
            lblBanner.Text = I18n.T("点位表 · " + _modelName, "Point table · " + _modelName);
            lblTip.Text = I18n.T(
                "一行一个点位：选相机、填点位号、选程序号（【不切换】=拍前不改程序）。点【保存】才生效。",
                "One row per point: pick the camera, enter the point number, choose the program (\"No switch\" keeps the current one). Changes apply only on Save.");
            colCamera.HeaderText = I18n.T("相机", "Camera");
            colStation.HeaderText = I18n.T("点位号", "Point No.");
            colProgram.HeaderText = I18n.T("程序号", "Program");
            colWindow.HeaderText = I18n.T("所在窗口", "Window");
            btnAddRow.Text = I18n.T("新增行", "Add Row");
            btnDelRow.Text = I18n.T("删除选中", "Delete Selected");
            btnSave.Text = I18n.T("保存", "Save");
            btnCancel.Text = I18n.T("取消", "Cancel");
            RefreshSummary();
        }

        /// <summary>
        /// 主题上色（深色模式）：打开瞬间按当前主题全量上色。
        /// 表格走 AppTheme.ApplyGridTheme（表头/单元格配色），横幅由 Tag 标记保留品牌蓝。
        /// </summary>
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            AppTheme.ApplyTo(this);
        }

        /// <summary>
        /// 按行数决定弹窗高度：行少时紧凑、行多时长到上限（之后由表格自己出滚动条）。
        /// <para><b>这是构造期的估算值</b>：只用于让 <see cref="UiLayout.FitDialog"/> 拿到一个
        /// 合理的"设计基准"去算缩放比。<b>真正的最终高度由 <see cref="AdjustHeightToRows"/>
        /// 在缩放完成后按实际行高重算</b>——因为 <c>Control.Scale</c> 只缩放控件尺寸，
        /// DataGridView 的**行高是固定像素、不随缩放变化**，若只按估算值定高，
        /// 放大 1.25 倍后表格底部会留出大片空白（实拍坐实：21 行时下方空了 170px）。</para>
        /// <para>必须在 InitializeComponent 之后、MakeFormRound/FitDialog 之前调用：
        /// 前者的"无损增高"按当前客户区算、后者按当前尺寸算缩放比。</para>
        /// </summary>
        private void FitHeightToRows()
        {
            const int headerH = 52;
            const int toolH = 86;
            const int footerH = 72;
            const int rowH = 28;
            const int gridHeaderH = 36;
            const int gridPadV = 14;

            int rows = CountDataRows();
            int gridH = gridHeaderH + rows * rowH + gridPadV;
            if (gridH < 160) gridH = 160;
            if (gridH > 640) gridH = 640;

            ClientSize = new Size(ClientSize.Width, headerH + toolH + gridH + footerH);
        }

        /// <summary>
        /// 缩放完成后按**实际行高**精确收口窗体高度（V2.18.53）。
        /// <para><b>为什么必须单独一步</b>：见 <see cref="FitHeightToRows"/> 的注释——
        /// DataGridView 的行高不参与 <c>Control.Scale</c>，只有按当前真实行高重算，
        /// 表格才会"有多少行就占多高"，不多留空白也不压出滚动条。</para>
        /// <para><b>上限</b>：不超过所在屏幕工作区的 88%（留出标题栏/任务栏余量），
        /// 超过则由表格内部滚动条兜底（用户能滚到每一行）。</para>
        /// <para>必须在 <see cref="UiLayout.FitDialog"/> **之后**调用；改完尺寸要重新居中。</para>
        /// </summary>
        private void AdjustHeightToRows()
        {
            if (IsDisposed || grid.IsDisposed) return;
            try
            {
                // 表格需要的高度 = 表头 + 全部行（用真实 RowTemplate/各行高度）+ 2px 边框
                int rowsH = 0;
                foreach (DataGridViewRow r in grid.Rows)
                {
                    if (r.IsNewRow) continue;
                    rowsH += r.Height;
                }
                // 空表/极少行时保底 3 行高度：否则只剩一条表头，用户看不出"这是一张表"，
                // 也找不到"在这里加行"的位置（实拍：空表时表格区只剩 36px 一条）。
                int minRowsH = grid.RowTemplate.Height > 0 ? grid.RowTemplate.Height * 3 : 84;
                if (rowsH < minRowsH) rowsH = minRowsH;

                int need = grid.ColumnHeadersHeight + rowsH + 2;
                int gridAreaH = need + pnlGrid.Padding.Top + pnlGrid.Padding.Bottom;

                // 上限：工作区 88%（再高就交给表格内滚动条，绝不把底部【保存】挤出屏幕）
                Rectangle wa = UiLayout.WorkingArea(this);
                int maxClientH = (int)Math.Floor(wa.Height * 0.88f) - (Height - ClientSize.Height);
                int fixedH = pnlHeader.Height + pnlTool.Height + pnlFooter.Height;
                if (fixedH + gridAreaH > maxClientH)
                    gridAreaH = Math.Max(120, maxClientH - fixedH);

                int target = fixedH + gridAreaH;
                if (target == ClientSize.Height) return;

                Size oldMin = MinimumSize;
                MinimumSize = Size.Empty;
                try { ClientSize = new Size(ClientSize.Width, target); }
                finally { MinimumSize = oldMin; }

                // 改高后位置会偏（原来的居中基于旧高度）→ 重新居中并夹进工作区。
                UiLayout.CenterInWorkingArea(this, wa);
                UiLayout.ClampToScreen(this, wa);
            }
            catch (Exception ex)
            {
                // 收口失败只影响"底部留白多少"，绝不拦弹窗使用。
                LogHelper.Warn("点位表弹窗高度收口失败（不影响功能）：" + ex.Message);
            }
        }

        /// <summary>表格里的有效数据行数（排除 DataGridView 自带的新行占位）。</summary>
        private int CountDataRows()
        {
            int n = 0;
            foreach (DataGridViewRow r in grid.Rows)
                if (!r.IsNewRow) n++;
            return n;
        }

        // ==================================================================
        // 小工具
        // ==================================================================

        /// <summary>
        /// 读单元格"用户当前看到的值"：编辑态优先 EditedFormattedValue，否则 Value。
        /// 与 ModelIndexEditForm.ReadCellValue 同口径（勾选/刚输入没提交的场景都靠它）。
        /// </summary>
        private static object ReadCell(DataGridViewRow row, int columnIndex)
        {
            if (row == null || columnIndex < 0 || columnIndex >= row.Cells.Count) return null;
            var cell = row.Cells[columnIndex];
            if (cell == null) return null;
            try
            {
                return cell.IsInEditMode ? cell.EditedFormattedValue : cell.Value;
            }
            catch
            {
                return cell.Value;
            }
        }

        /// <summary>把单元格值转 int（null/空/非数字返回 fallback）。</summary>
        private static int ToInt(object raw, int fallback)
        {
            if (raw == null || raw == DBNull.Value) return fallback;
            if (raw is int i) return i;
            return int.TryParse(Convert.ToString(raw)?.Trim(), out int v) ? v : fallback;
        }
    }
}
