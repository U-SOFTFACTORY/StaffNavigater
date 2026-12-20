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
        /// 賃金台帳（スタッフナビゲーターの「賃金台帳印刷」と同じ書式。2026/12/18 に先方の要望で、先方Excel「印刷用」の様式から変更した）。
        /// セルの配置は「印刷用」と同じA〜Z列（月は2列ずつ）。ヘッダーに性別・税区分・入社日・住所などを入れ、明朝体・まとまりごとに罫線、A4横1ページに収める。
        /// </summary>
        public static void AddLedgerSheet(XLWorkbook book, LedgerPeriod ledgerPeriod, StaffMember staff, LedgerMonth?[] columns, string companyName, string? sheetName = null)
        {
            const string gothic = "ＭＳ ゴシック";
            const XLBorderStyleValues line = XLBorderStyleValues.Hair;
            var ws = book.Worksheets.Add(SheetName(sheetName ?? $"{staff.EmployeeNo}_{staff.Name}"));
            ws.Style.Font.FontName = "ＭＳ 明朝";
            ws.Style.Font.FontSize = 11;
            ws.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Column(1).Width = 26.66;
            for (var m = 0; m < 12; m++)
            {
                ws.Column(2 + m * 2).Width = 8.41;
                ws.Column(3 + m * 2).Width = 3.66;
            }
            ws.Column(26).Width = 12.16;

            // 1行目：タイトル（中央）、2行目：出力日時
            ws.Row(1).Height = 30;
            var title = ws.Range("A1:Z1").Merge();
            // 上限内補正（試算）の場合は、実績と区別できるように必ず表示する
            var limited = columns.Any(x => x?.IsLimited == true);
            title.Value = limited ? "賃金台帳　" + LimitAdjuster.Label : "賃金台帳";
            title.Style.Font.FontName = gothic;
            title.Style.Font.FontSize = 22;
            title.Style.Font.Bold = true;
            title.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Row(2).Height = 13.5;
            //if (limited)
            //{
            //    ws.Cell("A2").Value = "労働時間の上限に収めた場合の計算値で、実績ではありません。▼ 時間を減らした月";
            //}
            ws.Range("T2:Z2").Merge().Value = Clock.Now.ToString("yy/MM/dd HH:mm");
            ws.Range("T2:Z2").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

            // 3・4行目：スタッフの情報（右のセルにはみ出して表示する）。4行目の下に罫線
            ws.Cell("A3").Value = $"ｽﾀｯﾌNo:{staff.EmployeeNo.PadLeft(8, '0')}";
            ws.Cell("C3").Value = $"性別：{staff.Gender}";
            ws.Cell("F3").Value = $"税区分：{staff.TaxCategory}";
            ws.Cell("H3").Value = $"入社日：{staff.HireDate:yyyy/MM/dd}";
            ws.Cell("L3").Value = $"住所：{(staff.PostalCode != "" ? "〒" + staff.PostalCode : "")} {staff.Address}";
            ws.Cell("A4").Value = $"ｽﾀｯﾌ名：{staff.Name}";
            ws.Cell("C4").Value = $"生年月日：{staff.BirthDate:yyyy/MM/dd}";
            ws.Cell("H4").Value = $"退社日：{staff.RetireDate:yyyy/MM/dd}";
            ws.Cell("L4").Value = $"TEL:{staff.Phone}";
            ws.Range("T4:Z4").Merge().Value = companyName;
            ws.Range("T4:Z4").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            ws.Range("A4:Z4").Style.Border.BottomBorder = line;
            ws.Row(5).Height = 6;

            // 6～8行目：月・支払日・対象期間
            ws.Cell("A6").Value = $"{ledgerPeriod.Label}給与";
            ws.Cell("A7").Value = "支払日";
            ws.Cell("A8").Value = "対象期間";
            for (var m = 1; m <= 12; m++)
            {
                var c = 2 + (m - 1) * 2;
                var col = columns[m - 1];
                //ws.Range(6, c, 6, c + 1).Merge().Value = $"{ledgerPeriod.MonthAt(m - 1)}月{(col?.LimitCutMinutes > 0 ? "▼" : "")}";
                ws.Range(6, c, 6, c + 1).Merge().Value = $"{ledgerPeriod.MonthAt(m - 1)}月{(col?.LimitCutMinutes > 0 ? "" : "")}";
                var pay = ws.Range(7, c, 7, c + 1).Merge();
                var period = ws.Range(8, c, 8, c + 1).Merge();
                if (col != null)
                {
                    pay.Value = col.PayDate.ToDateTime(TimeOnly.MinValue);
                    pay.Style.NumberFormat.Format = "m/d;@";
                    period.Value = $"{col.PeriodStart:M/d}～{col.PeriodEnd:M/d}";
                    period.Style.Alignment.ShrinkToFit = true;
                }
                ws.Range(6, c, 8, c + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
            ws.Cell("Z6").Value = "給与計";
            ws.Cell("Z6").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

            var filled = columns.Where(c => c != null).Select(c => c!).ToList();
            var r = 9;
            var previous = 0;
            foreach (var item in StaffNavigatorFormat.PrintItems(filled))
            {
                if (item.Group != previous)
                {
                    // まとまりの間の空き行（2行・高さ6）。2行目の上に罫線
                    ws.Row(r).Height = 6;
                    ws.Row(r + 1).Height = 6;
                    ws.Range(r + 1, 1, r + 1, 26).Style.Border.TopBorder = line;
                    r += 2;
                }
                previous = item.Group;
                ws.Cell(r, 1).Value = item.Label;
                for (var m = 1; m <= 12; m++)
                {
                    if (columns[m - 1] is { } col)
                    {
                        SetLedgerValue(ws.Cell(r, 2 + (m - 1) * 2), item, item.Value(col), item.Second?.Invoke(col) ?? 0);
                    }
                }
                if (filled.Count > 0)
                {
                    // 扶養家族人数は合計せず、最新の値
                    SetLedgerValue(ws.Cell(r, 26), item, item.Kind == LedgerValueKind.Count ? item.Value(filled[^1]) : filled.Sum(item.Value), filled.Sum(x => item.Second?.Invoke(x) ?? 0));
                }
                r++;
            }
            foreach (var row in Enumerable.Range(3, r - 3).Where(x => ws.Row(x).Height > 6.5))
            {
                ws.Row(row).Height = 13.5;
            }

            ws.SheetView.ZoomScale = 85;
            ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
            // 必ず1ページに収める
            ws.PageSetup.FitToPages(1, 1);
            ws.PageSetup.CenterHorizontally = true;
            ws.PageSetup.Margins.Left = 0.25;
            ws.PageSetup.Margins.Right = 0.25;
            ws.PageSetup.Margins.Top = 0.25;
            ws.PageSetup.Margins.Bottom = 0.25;
            ws.PageSetup.Margins.Header = 0;
            ws.PageSetup.Margins.Footer = 0;
            ws.PageSetup.PrintAreas.Add(1, 1, r - 1, 26);
        }

        /// <summary>賃金台帳のセル（時間は時刻値、金額は桁区切り、特休/休２などは「0/0」の文字）</summary>
        private static void SetLedgerValue(IXLCell cell, LedgerItem item, decimal value, decimal second)
        {
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            switch (item.Kind)
            {
                case LedgerValueKind.Time:
                    cell.Value = (double)value / 1440;
                    cell.Style.NumberFormat.Format = "[h]:mm";
                    break;
                case LedgerValueKind.DayPair:
                    cell.Value = $"{Fmt.Days(value)}/{Fmt.Days(second)}";
                    break;
                case LedgerValueKind.Yen:
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = "#,##0";
                    break;
                default:
                    cell.Value = value;
                    cell.Style.NumberFormat.Format = item.Label == "有給日数" ? "0.0" : "General";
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
