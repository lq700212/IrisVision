using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace IrisVision.Utils
{
    /// <summary>
    /// 一张工作表（供 <see cref="SimpleXlsxWriter"/> 导出用）。
    ///
    /// 【为什么不用 NPOI / ClosedXML】本项目的依赖策略是"第三方库拷 dll 进 libs 离线引用"，
    /// NPOI 需要好几 MB 且带依赖链，而报表导出只需要"表头 + 数据行 + 列宽 + 冻结首行"这几件事，
    /// 手写最小 OOXML 完全够用，还能保持零新增 dll、离线可编译（工程内已有 System.IO.Compression）。
    /// </summary>
    public sealed class XlsxSheet
    {
        /// <summary>工作表名（Excel 限制：≤31 字符，不能含 \ / ? * [ ] :；超长/非法字符由写入器自动清洗）。</summary>
        public string Name { get; set; }

        /// <summary>表头文本（可为 null=无表头；有表头时自动加粗、灰底并冻结首行）。</summary>
        public IList<string> Headers { get; set; }

        /// <summary>
        /// 数据行：每个 object[] 是一行，元素按列序；string 写文本、数值类型写数字单元格、
        /// null 或空串跳过该格（Excel 按 r 属性定位，跳格不影响列对齐）。
        /// </summary>
        public IList<object[]> Rows { get; set; }

        /// <summary>列宽（字符宽，1 起；null/长度不符时按表头与内容前 300 行自动估算）。</summary>
        public int[] ColumnWidths { get; set; }
    }

    /// <summary>
    /// 极简 XLSX（Excel 2007+ 工作簿）生成器：纯 System.IO.Compression + 手写 OOXML，零第三方依赖。
    ///
    /// 【产物结构（最小可用工作簿）】
    ///   [Content_Types].xml                      ← 包内类型声明（必须有、且应是 zip 第一项）
    ///   _rels/.rels                              ← 指向 xl/workbook.xml
    ///   xl/workbook.xml                          ← 工作表清单（名称 + r:id）
    ///   xl/_rels/workbook.xml.rels                ← 工作表/样式的关系映射
    ///   xl/styles.xml                            ← 两套单元格样式：0=正文、1=表头（加粗+灰底）
    ///   xl/worksheets/sheetN.xml                 ← 每张表的数据
    ///
    /// 【为什么这样写】文本用 inlineStr（不建 sharedStrings 表），数字用 &lt;v&gt;，避免共享字符串
    /// 池的索引维护；XML 边生成边写入 zip 条目流（StreamWriter 直接写 entry.Open()），
    /// 几万行导出也不会把整份 XML 堆在内存里。
    ///
    /// 【编码】zip 内 XML 一律 UTF-8 无 BOM（OOXML 标准写法，带 BOM 虽能开但不规范）。
    /// 字符串做了 XML 转义与非法控制字符过滤——SN/路径里出现 &amp; &lt; 等字符不会把文件写坏。
    /// </summary>
    public static class SimpleXlsxWriter
    {
        /// <summary>表头样式索引（对应 styles.xml 的 cellXfs[1]）。</summary>
        private const int StyleHeader = 1;

        /// <summary>
        /// 写出工作簿。异常（路径非法、文件被 Excel 占用、磁盘满）直接抛出，由调用方提示用户。
        /// </summary>
        /// <param name="path">目标 .xlsx 完整路径（目录不存在会自动创建）。</param>
        /// <param name="sheets">工作表列表（至少一张）。</param>
        public static void Write(string path, IList<XlsxSheet> sheets)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("导出路径为空。", "path");
            if (sheets == null || sheets.Count == 0) throw new ArgumentException("没有可导出的工作表。", "sheets");

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // 先统一清洗工作表名（Excel 对名字有硬限制，重名会直接报"发现不可读取的内容"）
            var usedNames = new List<string>();
            var sheetNames = new List<string>();
            for (int i = 0; i < sheets.Count; i++)
                sheetNames.Add(MakeSheetName(sheets[i] == null ? null : sheets[i].Name, i, usedNames));

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                WriteText(zip, "[Content_Types].xml", BuildContentTypes(sheets.Count));
                WriteText(zip, "_rels/.rels", BuildRootRels());
                WriteText(zip, "xl/workbook.xml", BuildWorkbook(sheetNames));
                WriteText(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRels(sheets.Count));
                WriteText(zip, "xl/styles.xml", BuildStyles());

                for (int i = 0; i < sheets.Count; i++)
                    WriteSheet(zip, sheets[i], "xl/worksheets/sheet" + (i + 1) + ".xml");
            }
        }

        // ==================================================================
        // 工作簿骨架 XML
        // ==================================================================

        private static string BuildContentTypes(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            for (int i = 1; i <= sheetCount; i++)
                sb.Append("<Override PartName=\"/xl/worksheets/sheet" + i + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string BuildRootRels()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                   "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                   "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                   "</Relationships>";
        }

        private static string BuildWorkbook(List<string> sheetNames)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" ");
            sb.Append("xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.Append("<sheets>");
            for (int i = 0; i < sheetNames.Count; i++)
            {
                sb.Append("<sheet name=\"");
                sb.Append(EscapeXml(sheetNames[i]));
                sb.Append("\" sheetId=\"");
                sb.Append(i + 1);
                sb.Append("\" r:id=\"rId");
                sb.Append(i + 1);
                sb.Append("\"/>");
            }
            sb.Append("</sheets></workbook>");
            return sb.ToString();
        }

        private static string BuildWorkbookRels(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= sheetCount; i++)
            {
                sb.Append("<Relationship Id=\"rId" + i + "\" ");
                sb.Append("Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" ");
                sb.Append("Target=\"worksheets/sheet" + i + ".xml\"/>");
            }
            // 样式表的 rId 紧接工作表之后，保证不与 sheet 的 rId 冲突
            int styleId = sheetCount + 1;
            sb.Append("<Relationship Id=\"rId" + styleId + "\" ");
            sb.Append("Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" ");
            sb.Append("Target=\"styles.xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        /// <summary>
        /// 两套单元格格式：0=正文（默认字体）、1=表头（加粗 + 浅蓝灰底）。
        /// 不写 border/对齐，保持文件最小；字体名用"宋体"（Windows 中文环境必有）。
        /// </summary>
        private static string BuildStyles()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                   "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                   "<fonts count=\"2\">" +
                   "<font><sz val=\"11\"/><name val=\"宋体\"/></font>" +
                   "<font><b/><sz val=\"11\"/><name val=\"宋体\"/></font>" +
                   "</fonts>" +
                   "<fills count=\"3\">" +
                   "<fill><patternFill patternType=\"none\"/></fill>" +
                   "<fill><patternFill patternType=\"gray125\"/></fill>" +
                   "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDCE6F1\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
                   "</fills>" +
                   "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                   "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                   "<cellXfs count=\"2\">" +
                   "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                   "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" +
                   "</cellXfs>" +
                   "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
                   "</styleSheet>";
        }

        // ==================================================================
        // 工作表内容
        // ==================================================================

        private static void WriteSheet(ZipArchive zip, XlsxSheet sheet, string entryName)
        {
            var headers = sheet == null ? null : sheet.Headers;
            var rows = sheet == null ? null : sheet.Rows;
            bool hasHeader = headers != null && headers.Count > 0;

            int colCount = hasHeader ? headers.Count : MaxColumns(rows);
            if (colCount <= 0) colCount = 1;

            // 列字母预计算（A..Z, AA..），避免每个单元格重复算
            var colNames = new string[colCount + 1];
            for (int i = 1; i <= colCount; i++) colNames[i] = ColumnName(i);

            int[] widths = EstimateWidths(sheet, colCount);

            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
            {
                sw.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
                sw.Write("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
                if (hasHeader)
                {
                    // 冻结首行：向下滚动时表头始终可见（现场几千行明细时很关键）
                    sw.Write("<sheetViews><sheetView workbookViewId=\"0\">");
                    sw.Write("<pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/>");
                    sw.Write("</sheetView></sheetViews>");
                }
                sw.Write("<cols>");
                for (int i = 1; i <= colCount; i++)
                {
                    sw.Write("<col min=\"" + i + "\" max=\"" + i + "\" width=\"" + widths[i - 1] + "\" customWidth=\"1\"/>");
                }
                sw.Write("</cols><sheetData>");

                int rowNo = 0;
                if (hasHeader)
                {
                    rowNo = 1;
                    WriteRow(sw, rowNo, colNames, StyleHeader, headers, headers.Count);
                }
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        rowNo++;
                        WriteRow(sw, rowNo, colNames, 0, rows[i], colCount);
                    }
                }

                sw.Write("</sheetData></worksheet>");
            }
        }

        /// <summary>
        /// 写一行：文本走 inlineStr、数值走 &lt;v&gt;、null/空串跳过；
        /// 字符串统一 XML 转义，数值统一 InvariantCulture（防中文系统的逗号小数点写坏 XML）。
        /// </summary>
        private static void WriteRow(StreamWriter sw, int rowNo, string[] colNames, int style, IEnumerable values, int colCount)
        {
            sw.Write("<row r=\"");
            sw.Write(rowNo.ToString(CultureInfo.InvariantCulture));
            sw.Write("\">");

            if (values != null)
            {
                int i = 0;
                foreach (object v in values)
                {
                    if (i >= colCount) break;
                    int col = i;   // 先记下列号：跳过的单元格也要占位（Excel 按 r 属性定位）
                    i++;
                    if (v == null) continue;

                    string num;
                    bool isNumber = TryFormatNumber(v, out num);
                    string text = isNumber ? null : ToText(v);
                    if (!isNumber && string.IsNullOrEmpty(text)) continue;

                    sw.Write("<c r=\"");
                    sw.Write(colNames[col + 1]);
                    sw.Write(rowNo.ToString(CultureInfo.InvariantCulture));
                    sw.Write("\"");
                    if (style > 0) sw.Write(" s=\"" + style + "\"");

                    if (isNumber)
                    {
                        sw.Write("><v>");
                        sw.Write(num);
                        sw.Write("</v></c>");
                    }
                    else
                    {
                        sw.Write(" t=\"inlineStr\"><is><t xml:space=\"preserve\">");
                        sw.Write(EscapeXml(text));
                        sw.Write("</t></is></c>");
                    }
                }
            }
            sw.Write("</row>");
        }

        private static void WriteText(ZipArchive zip, string entryName, string text)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                sw.Write(text);
        }

        // ==================================================================
        // 值/列宽/名称工具
        // ==================================================================

        /// <summary>数值类型 → XML 数字文本（NaN/Infinity 视为非数字，走文本分支避免 Excel 报错）。</summary>
        private static bool TryFormatNumber(object v, out string text)
        {
            text = null;
            if (v == null) return false;
            switch (Type.GetTypeCode(v.GetType()))
            {
                case TypeCode.Int16: text = ((short)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.Int32: text = ((int)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.Int64: text = ((long)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.Byte: text = ((byte)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.SByte: text = ((sbyte)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.UInt16: text = ((ushort)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.UInt32: text = ((uint)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.UInt64: text = ((ulong)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.Decimal: text = ((decimal)v).ToString(CultureInfo.InvariantCulture); return true;
                case TypeCode.Double:
                {
                    double d = (double)v;
                    if (double.IsNaN(d) || double.IsInfinity(d)) return false;
                    text = d.ToString("R", CultureInfo.InvariantCulture);
                    return true;
                }
                case TypeCode.Single:
                {
                    float f = (float)v;
                    if (float.IsNaN(f) || float.IsInfinity(f)) return false;
                    text = f.ToString("R", CultureInfo.InvariantCulture);
                    return true;
                }
                default: return false;
            }
        }

        private static string ToText(object v)
        {
            if (v == null) return "";
            var s = v as string;
            if (s != null) return s;
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        }

        /// <summary>列号 → Excel 列字母（1→A、26→Z、27→AA）。</summary>
        private static string ColumnName(int index)
        {
            var sb = new StringBuilder(3);
            while (index > 0)
            {
                int m = (index - 1) % 26;
                sb.Insert(0, (char)('A' + m));
                index = (index - 1) / 26;
            }
            return sb.ToString();
        }

        private static int MaxColumns(IList<object[]> rows)
        {
            int max = 0;
            if (rows == null) return max;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r != null && r.Length > max) max = r.Length;
            }
            return max;
        }

        /// <summary>
        /// 列宽：调用方指定优先；否则按表头 + 前 300 行估算（中文按 2 字符宽），
        /// 钳在 8~60 之间——太窄看不清、太宽把窗口撑爆。
        /// </summary>
        private static int[] EstimateWidths(XlsxSheet sheet, int colCount)
        {
            if (sheet != null && sheet.ColumnWidths != null && sheet.ColumnWidths.Length == colCount)
            {
                var given = new int[colCount];
                for (int i = 0; i < colCount; i++)
                    given[i] = Math.Max(8, Math.Min(60, sheet.ColumnWidths[i]));
                return given;
            }

            var max = new int[colCount];
            if (sheet != null && sheet.Headers != null)
            {
                for (int i = 0; i < Math.Min(colCount, sheet.Headers.Count); i++)
                    max[i] = DisplayWidth(sheet.Headers[i]);
            }

            if (sheet != null && sheet.Rows != null)
            {
                int scan = Math.Min(sheet.Rows.Count, 300);
                for (int r = 0; r < scan; r++)
                {
                    var row = sheet.Rows[r];
                    if (row == null) continue;
                    for (int i = 0; i < Math.Min(colCount, row.Length); i++)
                        max[i] = Math.Max(max[i], DisplayWidth(ToText(row[i])));
                }
            }

            var widths = new int[colCount];
            for (int i = 0; i < colCount; i++)
                widths[i] = Math.Max(8, Math.Min(60, max[i] + 2));
            return widths;
        }

        /// <summary>显示宽度估算（中文/全角算 2，超长截断防 200 字符的图片路径把列撑到上限）。</summary>
        private static int DisplayWidth(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int w = 0;
            foreach (char c in s)
            {
                w += c > 0x7F ? 2 : 1;
                if (w >= 120) return 120;
            }
            return w;
        }

        /// <summary>清洗工作表名：去非法字符、限 31 字符、重名自动加序号（Excel 强制要求）。</summary>
        private static string MakeSheetName(string raw, int index, List<string> used)
        {
            string name = (raw ?? "").Trim();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                bool bad = c == '\\' || c == '/' || c == '?' || c == '*' || c == '[' || c == ']' || c == ':';
                sb.Append(bad ? '_' : c);
            }
            name = sb.ToString().Trim();
            if (name.Length == 0) name = "Sheet" + (index + 1);
            if (name.Length > 31) name = name.Substring(0, 31);

            string baseName = name;
            int n = 2;
            while (used.Exists(u => string.Equals(u, name, StringComparison.OrdinalIgnoreCase)))
            {
                string suffix = "(" + n + ")";
                name = baseName.Length + suffix.Length > 31
                    ? baseName.Substring(0, 31 - suffix.Length) + suffix
                    : baseName + suffix;
                n++;
            }
            used.Add(name);
            return name;
        }

        /// <summary>XML 文本转义 + 丢弃 XML 1.0 非法控制字符（否则 Excel 打开会报"内容有问题"）。</summary>
        private static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&apos;"); break;
                    default:
                        if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') break;
                        sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
