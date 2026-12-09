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
        /// 賃金台帳（先方の賃金台帳Excel「印刷用」シートと同じセル配置・書式）。
        /// A列＝項目、B・D・F…X列＝1月～12月（月見出し・支給日・対象期間は2列結合）、Z列＝合計。
        /// 罫線なし、項目のまとまりの間に高さ6の空き行を2行入れる（11行目から、速払金が75行目）。A4横・62%。
        /// </summary>
        public static void AddLedgerSheet(XLWorkbook book, int year, StaffMember staff, LedgerMonth?[] columns, string companyName, string? sheetName = null)
        {
            var ws = book.Worksheets.Add(SheetName(sheetName ?? $"{staff.EmployeeNo}_{staff.Name}"));
            ws.Style.Font.FontName = "游ゴシック Light";
            ws.Style.Font.FontSize = 11;
            ws.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Column(1).Width = 27.375;
            for (var m = 0; m < 12; m++)
            {
                ws.Column(2 + m * 2).Width = 9.125;
                ws.Column(3 + m * 2).Width = 4.375;
            }
            ws.Column(26).Width = 12.875;
            ws.RowHeight = 13.5;

            ws.Row(1).Height = 39.75;
            ws.Cell("J1").Value = "賃金台帳";
            ws.Cell("J1").Style.Font.FontName = "游ゴシック";
            ws.Cell("J1").Style.Font.FontSize = 24;
            ws.Row(2).Height = 7.5;
            ws.Cell("A3").Value = $"スタッフ№：{staff.EmployeeNo}";
            ws.Cell("A4").Value = $"スタッフ名：{staff.Name}";
            ws.Range("V4:Z4").Merge().Value = companyName;
            ws.Range("V4:Z4").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            ws.Row(5).Height = 6;

            ws.Cell("A6").Value = $"{year}年1月～{year}年12月給与";
            ws.Cell("A7").Value = "支給日";
            ws.Cell("A8").Value = "対象期間";
            for (var m = 1; m <= 12; m++)
            {
                var c = 2 + (m - 1) * 2;
                var col = columns[m - 1];
                var head = ws.Range(6, c, 6, c + 1).Merge();
                head.Value = col?.IsEstimate == true ? $"{m}月(計算)" : $"{m}月";
                var pay = ws.Range(7, c, 7, c + 1).Merge();
                var period = ws.Range(8, c, 8, c + 1).Merge();
                if (col != null)
                {
                    pay.Value = col.PayDate.ToDateTime(TimeOnly.MinValue);
                    pay.Style.NumberFormat.Format = "m/d;@";
                    period.Value = $"{col.PeriodStart:M/d}～{col.PeriodEnd:M/d}";
                }
                ws.Range(6, c, 8, c + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
            ws.Cell("Z6").Value = "合計";
            ws.Cell("Z6").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var filled = columns.Where(c => c != null).Select(c => c!).ToList();
            var r = 9;
            var previous = 0;
            foreach (var item in StaffNavigatorFormat.ItemsFor(filled))
            {
                if (item.Group != previous)
                {
                    // まとまりの間の空き行（2行・高さ6）
                    ws.Row(r).Height = 6;
                    ws.Row(r + 1).Height = 6;
                    r += 2;
                }
                previous = item.Group;
                ws.Cell(r, 1).Value = item.Label;
                for (var m = 1; m <= 12; m++)
                {
                    var col = columns[m - 1];
                    if (col != null)
                    {
                        SetLedgerValue(ws.Cell(r, 2 + (m - 1) * 2), item, item.Value(col), "#,##0;[Red]-#,##0");
                    }
                }
                if (filled.Count > 0)
                {
                    // 扶養家族人数も「印刷用」と同じく合計する
                    SetLedgerValue(ws.Cell(r, 26), item, filled.Sum(item.Value), "#,##0");
                }
                r++;
            }

            ws.SheetView.ZoomScale = 85;
            ws.ShowGridLines = true;
            ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
            ws.PageSetup.Scale = 62;
            ws.PageSetup.Margins.Left = 0.31496062992125984;
            ws.PageSetup.Margins.Right = 0;
            ws.PageSetup.Margins.Top = 0.35433070866141736;
            ws.PageSetup.Margins.Bottom = 0;
            ws.PageSetup.Margins.Header = 0.31496062992125984;
            ws.PageSetup.Margins.Footer = 0.31496062992125984;
            ws.PageSetup.PrintAreas.Add(1, 1, r - 1, 26);
        }

        /// <summary>賃金台帳のセル（時間は [h]:mm の時刻値、金額は円、日数・人数はそのまま）</summary>
        private static void SetLedgerValue(IXLCell cell, LedgerItem item, decimal value, string yenFormat)
        {
            switch (item.Kind)
            {
                case LedgerValueKind.Time:
                    cell.Value = (double)value / 1440;
                    cell.Style.NumberFormat.Format = "[h]:mm";
                    break;
                case LedgerValueKind.Yen:
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = yenFormat;
                    break;
                default:
                    cell.Value = value;
                    break;
            }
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
