using ClosedXML.Excel;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>出力形式</summary>
    public enum ExportFormat
    {
        Csv,
        Excel,
    }

    /// <summary>Excel（.xlsx）での出力（ClosedXML・MITライセンス）</summary>
    public static class ExcelExport
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        public static ExportFormat ParseFormat(string? text) =>
            string.Equals(text, "excel", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "xlsx", StringComparison.OrdinalIgnoreCase) ? ExportFormat.Excel : ExportFormat.Csv;

        /// <summary>1行目を見出しとする一覧表（CSVと同じ並び）を1シートに出力する</summary>
        public static void AddTable(XLWorkbook book, string sheetName, IReadOnlyList<IEnumerable<object?>> rows, string? title = null)
        {
            var ws = book.Worksheets.Add(SheetName(sheetName));
            var r = 1;
            if (title != null)
            {
                ws.Cell(1, 1).Value = title;
                ws.Cell(1, 1).Style.Font.Bold = true;
                ws.Cell(1, 1).Style.Font.FontSize = 13;
                r = 3;
            }
            var headerRow = r;
            foreach (var row in rows)
            {
                var c = 1;
                foreach (var value in row)
                {
                    SetValue(ws.Cell(r, c++), value);
                }
                r++;
            }
            var header = ws.Range(headerRow, 1, headerRow, Math.Max(1, rows.FirstOrDefault()?.Count() ?? 1));
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
            header.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            ws.SheetView.FreezeRows(headerRow);
            ws.Columns().AdjustToContents(headerRow, Math.Min(r, headerRow + 300), 6, 40);
        }

        /// <summary>
        /// 賃金台帳（先方の賃金台帳Excel「印刷用」と同じ並び：縦に項目、横に1月～12月と合計）
        /// </summary>
        public static void AddLedgerSheet(XLWorkbook book, int year, StaffMember staff, LedgerMonth?[] columns, string companyName)
        {
            var ws = book.Worksheets.Add(SheetName($"{staff.EmployeeNo}_{staff.Name}"));
            ws.Cell(1, 1).Value = $"賃金台帳　{year}年1月～{year}年12月給与";
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 14;
            ws.Cell(2, 1).Value = $"事業所：{companyName}";
            ws.Cell(3, 1).Value = $"スタッフ№ {staff.EmployeeNo}　{staff.Name}　性別 {staff.Gender}　生年月日 {staff.BirthDate:yyyy/MM/dd}　入社日 {staff.HireDate:yyyy/MM/dd}" +
                (staff.RetireDate != null ? $"　退職日 {staff.RetireDate:yyyy/MM/dd}" : "") + $"　ｽﾀｯﾌ区分 {staff.Category}　税区分 {staff.TaxCategory}";
            const int top = 5;
            ws.Cell(top, 1).Value = "項目";
            for (var m = 1; m <= 12; m++)
            {
                ws.Cell(top, 1 + m).Value = $"{m}月";
                var col = columns[m - 1];
                ws.Cell(top + 1, 1 + m).Value = col?.PayDate.ToString("M/d") ?? "";
                ws.Cell(top + 2, 1 + m).Value = col != null ? $"{col.PeriodStart:M/d}～{col.PeriodEnd:M/d}" : "";
            }
            ws.Cell(top, 14).Value = "合計";
            ws.Cell(top + 1, 1).Value = "支給日";
            ws.Cell(top + 2, 1).Value = "対象期間";
            var filled = columns.Where(c => c != null).Select(c => c!).ToList();
            var r = top + 3;
            var previous = 0;
            foreach (var item in StaffNavigatorFormat.LedgerItems)
            {
                ws.Cell(r, 1).Value = item.Label;
                for (var m = 1; m <= 12; m++)
                {
                    var col = columns[m - 1];
                    if (col == null)
                    {
                        continue;
                    }
                    var cell = ws.Cell(r, 1 + m);
                    if (item.Kind is LedgerValueKind.Yen or LedgerValueKind.Count)
                    {
                        cell.Value = item.Value(col);
                        cell.Style.NumberFormat.Format = "#,##0";
                    }
                    else
                    {
                        cell.Value = StaffNavigatorFormat.FormatValue(item, col);
                        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    }
                }
                if (filled.Count > 0)
                {
                    var total = ws.Cell(r, 14);
                    if (item.Kind == LedgerValueKind.Yen)
                    {
                        total.Value = filled.Sum(item.Value);
                        total.Style.NumberFormat.Format = "#,##0";
                    }
                    else
                    {
                        total.Value = StaffNavigatorFormat.Total(item, filled);
                        total.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    }
                    total.Style.Font.Bold = true;
                }
                if (item.Strong)
                {
                    ws.Range(r, 1, r, 14).Style.Font.Bold = true;
                    ws.Range(r, 1, r, 14).Style.Fill.BackgroundColor = XLColor.FromHtml("#F3F4F6");
                }
                if (previous != 0 && item.Group != previous)
                {
                    ws.Range(r, 1, r, 14).Style.Border.TopBorder = XLBorderStyleValues.Thin;
                }
                previous = item.Group;
                r++;
            }
            var table = ws.Range(top, 1, r - 1, 14);
            table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            table.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
            var head = ws.Range(top, 1, top, 14);
            head.Style.Font.Bold = true;
            head.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
            head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Column(1).Width = 20;
            ws.Columns(2, 14).Width = 11;
            ws.SheetView.FreezeRows(top + 2);
            ws.SheetView.FreezeColumns(1);
            ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
            ws.PageSetup.FitToPages(1, 1);
            ws.Cell(r + 1, 1).Value = filled.Any(c => c.IsEstimate)
                ? "※ 本システムで計算した値です（勤務表の補正・賃金の修正を反映）。"
                : "※ スタッフナビゲーターの給与計算書CSVの値です。";
            ws.Cell(r + 1, 1).Style.Font.FontColor = XLColor.Gray;
        }

        public static byte[] ToBytes(XLWorkbook book)
        {
            using var stream = new MemoryStream();
            book.SaveAs(stream);
            return stream.ToArray();
        }

        private static void SetValue(IXLCell cell, object? value)
        {
            switch (value)
            {
                case null:
                    break;
                case long or int or decimal or double:
                    cell.Value = Convert.ToDecimal(value);
                    if (value is long or int && Math.Abs(Convert.ToDecimal(value)) >= 1000)
                    {
                        cell.Style.NumberFormat.Format = "#,##0";
                    }
                    break;
                default:
                    // スタッフ番号などの数字の文字列は、先頭の0が消えないよう文字列のまま入れる
                    cell.Value = Convert.ToString(value) ?? "";
                    break;
            }
        }

        /// <summary>シート名に使えない文字を除き、31文字以内にする</summary>
        private static string SheetName(string name)
        {
            var cleaned = new string(name.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
            return cleaned.Length > 31 ? cleaned[..31] : cleaned;
        }
    }
}
