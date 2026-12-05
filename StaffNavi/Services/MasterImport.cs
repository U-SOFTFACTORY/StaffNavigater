using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// マスタのExcel取込。毎年の改定時に、いただいた形式のExcel（最低賃金_都道府県別一覧／社会保険料額算出表）をそのまま取り込めるようにする。
    /// </summary>
    public static partial class MasterImport
    {
        /// <summary>「最低賃金_都道府県別一覧」形式（都道府県の列と、「○○年度」「○○年度 発効年月日」の列）</summary>
        public static (List<MinimumWage> Items, string? Error) ParseMinimumWages(Stream stream)
        {
            using var book = new XLWorkbook(stream);
            foreach (var ws in book.Worksheets)
            {
                var used = ws.RangeUsed();
                if (used == null)
                {
                    continue;
                }
                for (var r = 1; r <= Math.Min(used.LastRow().RowNumber(), 15); r++)
                {
                    var prefCol = Enumerable.Range(1, used.LastColumn().ColumnNumber()).FirstOrDefault(c => Text(ws.Cell(r, c)) == "都道府県");
                    if (prefCol == 0)
                    {
                        continue;
                    }
                    // 見出しの「2026年度(令和8年)」→ 金額、「2026年度 発効年月日」→ 発効日
                    var amountCols = new Dictionary<int, int>();
                    var dateCols = new Dictionary<int, int>();
                    for (var c = 1; c <= used.LastColumn().ColumnNumber(); c++)
                    {
                        var head = Text(ws.Cell(r, c));
                        var m = YearRegex().Match(head);
                        if (!m.Success || head.Contains("引上"))
                        {
                            continue;
                        }
                        var year = int.Parse(m.Groups[1].Value);
                        if (head.Contains("発効"))
                        {
                            dateCols[year] = c;
                        }
                        else
                        {
                            amountCols[year] = c;
                        }
                    }
                    var items = new List<MinimumWage>();
                    for (var row = r + 1; row <= used.LastRow().RowNumber(); row++)
                    {
                        var pref = Text(ws.Cell(row, prefCol));
                        if (!MasterData.PrefectureNames.Contains(pref))
                        {
                            continue;
                        }
                        foreach (var (year, col) in amountCols)
                        {
                            var amount = Number(ws.Cell(row, col));
                            if (amount <= 0 || !dateCols.TryGetValue(year, out var dateCol) || Date(ws.Cell(row, dateCol)) is not { } date)
                            {
                                continue;
                            }
                            items.Add(new MinimumWage { Prefecture = pref, FiscalYear = year, Amount = (int)amount, EffectiveDate = date });
                        }
                    }
                    return items.Count > 0 ? (items, null) : ([], "都道府県別の最低賃金が見つかりませんでした。");
                }
            }
            return ([], "「都道府県」の見出しがあるシートが見つかりませんでした（最低賃金_都道府県別一覧の形式で取り込んでください）。");
        }

        /// <summary>「社会保険料額算出表」形式（「社会保険料率」シート。年度は「２０２６年４月現在」の記載またはファイル名から判断）</summary>
        public static (InsuranceRates? Rates, string? Error) ParseInsuranceRates(Stream stream, string fileName)
        {
            using var book = new XLWorkbook(stream);
            var ws = book.Worksheets.FirstOrDefault(w => w.Name.Contains("社会保険料率"));
            if (ws == null)
            {
                return (null, "「社会保険料率」シートが見つかりませんでした（社会保険料額算出表の形式で取り込んでください）。");
            }
            var used = ws.RangeUsed()!;
            int? year = null;
            var rates = new InsuranceRates();
            for (var r = 1; r <= used.LastRow().RowNumber(); r++)
            {
                for (var c = 1; c <= Math.Min(used.LastColumn().ColumnNumber(), 6); c++)
                {
                    var text = Text(ws.Cell(r, c));
                    if (year == null && YearMonthRegex().Match(text) is { Success: true } ym)
                    {
                        year = int.Parse(ym.Groups[1].Value);
                    }
                    if (MasterData.PrefectureNames.Contains(text))
                    {
                        rates.HealthRates[text] = Number(ws.Cell(r, c + 1)) / 100;
                        continue;
                    }
                    var value = ws.Cell(r, c + 1);
                    switch (text)
                    {
                        case "介護保険": rates.CareRate = Rate(value); break;
                        case "子ども・子育て支援金": rates.ChildSupportRate = Rate(value); break;
                        case "厚生年金保険": rates.PensionRate = Rate(value); break;
                        case var t when t.StartsWith("雇用保険"):
                            rates.EmploymentRate = Rate(value);
                            // 「（労働者　0.5％・事業主　0.85％・合計1.35％）」から事業主負担を読む
                            if (EmployerRegex().Match(Text(ws.Cell(r, c + 2))) is { Success: true } em)
                            {
                                rates.EmploymentEmployerRate = decimal.Parse(em.Groups[1].Value, CultureInfo.InvariantCulture) / 100;
                            }
                            break;
                    }
                }
            }
            year ??= FileYearRegex().Match(fileName) is { Success: true } fy ? int.Parse(fy.Groups[1].Value) : null;
            if (year == null)
            {
                return (null, "年度が判断できませんでした（「○○年4月現在」の記載か、ファイル名に年度（例：2026）を入れてください）。");
            }
            if (rates.HealthRates.Count < 47 || rates.PensionRate == 0)
            {
                return (null, $"保険料率を読み取れませんでした（都道府県 {rates.HealthRates.Count}件）。");
            }
            rates.FiscalYear = year.Value;
            rates.ApplyFrom = new DateOnly(year.Value, 4, 1);
            return (rates, null);
        }

        private static string Text(IXLCell cell) => Normalize(cell.GetFormattedString()).Replace("\n", "").Replace(" ", "").Trim();

        /// <summary>全角の数字・記号を半角にする（例：「２０２６年」→「2026年」）</summary>
        private static string Normalize(string text) => text.Normalize(NormalizationForm.FormKC);

        private static decimal Number(IXLCell cell)
        {
            if (cell.DataType == XLDataType.Number)
            {
                return (decimal)cell.GetDouble();
            }
            var text = Text(cell).Replace(",", "").Replace("円", "").Replace("%", "");
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0;
        }

        /// <summary>率（0.005 のような値、または「0.5%」の文字列）</summary>
        private static decimal Rate(IXLCell cell)
        {
            if (cell.DataType == XLDataType.Number)
            {
                var v = (decimal)cell.GetDouble();
                return v >= 1 ? v / 100 : v;
            }
            var text = Text(cell);
            return decimal.TryParse(text.Replace("%", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? (text.Contains('%') || x >= 1 ? x / 100 : x) : 0;
        }

        private static DateOnly? Date(IXLCell cell)
        {
            if (cell.DataType == XLDataType.DateTime)
            {
                return DateOnly.FromDateTime(cell.GetDateTime());
            }
            return DateOnly.TryParseExact(Text(cell), ["yyyy/MM/dd", "yyyy/M/d", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }

        [GeneratedRegex(@"(20\d{2})年度")]
        private static partial Regex YearRegex();

        [GeneratedRegex(@"(20\d{2})年4月")]
        private static partial Regex YearMonthRegex();

        [GeneratedRegex(@"事業主[^\d]*([\d.]+)")]
        private static partial Regex EmployerRegex();

        [GeneratedRegex(@"(20\d{2})")]
        private static partial Regex FileYearRegex();
    }
}
