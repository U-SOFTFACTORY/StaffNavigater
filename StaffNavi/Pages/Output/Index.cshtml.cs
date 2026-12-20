using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Output
{
    public class IndexModel(LaborService labor, LaborRepository repo) : PageModel
    {
        public List<string> Months { get; private set; } = [];
        public List<int> Years { get; private set; } = [];
        public List<StaffMember> Staff { get; private set; } = [];
        public List<string> Sites { get; private set; } = [];
        public Dictionary<string, HashSet<string>> Workplaces { get; private set; } = [];
        public List<OperationLog> RecentOutputs { get; private set; } = [];

        /// <summary>出力できるデータがなく、出力画面から戻された場合に true</summary>
        [BindProperty(SupportsGet = true)]
        public bool NoData { get; set; }

        /// <summary>賃金台帳CSVを取り込んでいるか（作成元の初期値に使う）</summary>
        public bool HasSnLedger { get; private set; }

        /// <summary>賃金台帳の期間の開始月（設定の値）と、初期表示の開始年</summary>
        public int LedgerStart { get; private set; } = 1;
        public int LedgerYear { get; private set; }

        public void OnGet()
        {
            Months = labor.GetMonths();
            // 開始月は画面で変えられるので、前年から始まる期間も選べるようにする
            LedgerStart = LedgerPeriod.ResolveStart(null, repo.GetSettings().LedgerStartMonth);
            LedgerYear = LedgerPeriod.DefaultYear(labor.GetYears(LedgerStart), LedgerStart);
            Years = labor.GetYears().SelectMany(y => new[] { y, y - 1 }).Distinct().OrderDescending().ToList();
            Workplaces = labor.GetStaffWorkplaces();
            HasSnLedger = labor.HasSnLedger();
            // 対象者：タイムシートのある人と、賃金台帳のデータがある人（タイムシートを取り込まない運用でも選べるようにする）
            var all = repo.GetStaff();
            var known = all.Select(s => s.EmployeeNo).ToHashSet();
            var ledger = labor.GetSnLedgerMonths();
            var targets = ledger.Keys.Select(k => k.Emp).Concat(Workplaces.Keys).ToHashSet();
            Staff = all.Where(s => targets.Contains(s.EmployeeNo) || (!HasSnLedger && Months.Count == 0))
                .Concat(ledger.Where(x => !known.Contains(x.Key.Emp)).GroupBy(x => x.Key.Emp).Select(g => new StaffMember { EmployeeNo = g.Key, Name = g.First().Value.Name }))
                .OrderBy(s => s.EmployeeNo.PadLeft(8, '0')).ToList();
            Sites = Workplaces.Values.SelectMany(x => x).Distinct().Order().ToList();
            RecentOutputs = repo.GetLogs().Where(l => l.Category == "資料出力").OrderByDescending(l => l.At).Take(8).ToList();
        }

        /// <summary>補正後の勤怠を、スタッフナビゲーターの勤怠データCSVファイル取込形式で出力する（スタッフ×受注ごとに1行）</summary>
        public IActionResult OnGetSnAttendance(string? month, string? site)
        {
            var view = labor.GetMonth(month);
            if (view == null)
            {
                return RedirectToPage();
            }
            var rows = new List<IEnumerable<object?>> { StaffNavigatorFormat.AttendanceCsvHeaders };
            var targets = view.Staff
                .SelectMany(s => s.Sheets.Where(x => string.IsNullOrEmpty(site) || x.Order.Workplace == site).Select(x => (Staff: s, Sheet: x)))
                .ToList();
            rows.AddRange(targets.Select(t => StaffNavigatorFormat.AttendanceCsvRow(view, t.Staff, t.Sheet)));
            var siteLabel = string.IsNullOrEmpty(site) ? "全就業先" : site;
            repo.AddLog(User.Identity?.Name ?? "", "資料出力",
                $"スタッフナビゲーター取込用の勤怠データCSVを出力しました（{Fmt.Month(view.Month)}、{siteLabel}、{targets.Select(t => t.Staff).Distinct().Count()}名・{targets.Count}行、補正{targets.Sum(t => t.Sheet.Summary.CorrectionCount)}件反映）");
            return File(StaffNavigatorFormat.ToShiftJis(CsvText.Write(rows)), "text/csv", $"勤怠データ_{view.Month.Replace("-", "")}_{siteLabel}.csv");
        }

        /// <summary>
        /// 全スタッフの賃金台帳を出力する。CSV：先方の賃金台帳Excel「csv」シートと同じ項目、
        /// Excel：一覧（csv形式）のシート＋スタッフごとの「印刷用」形式のシート
        /// </summary>
        public IActionResult OnGetSnLedger(int? year, int? start, string? site, string? format, string? source, bool limited = false)
        {
            var startMonth = LedgerPeriod.ResolveStart(start, repo.GetSettings().LedgerStartMonth);
            var target = new LedgerPeriod(year is >= 1900 and <= 2200 ? year.Value : LedgerPeriod.DefaultYear(labor.GetYears(startMonth), startMonth), startMonth);
            var workplaces = labor.GetStaffWorkplaces();
            var ledgerSource = LedgerSourceExtensions.Parse(source, labor.HasSnLedger());
            var book = labor.GetLedgerBook(target, source: ledgerSource, limited: limited)
                .Where(x => string.IsNullOrEmpty(site) || workplaces.GetValueOrDefault(x.Key)?.Contains(site) == true)
                .OrderBy(x => x.Key.PadLeft(8, '0'))
                .ToList();
            var all = book.SelectMany(x => x.Value.Where(c => c != null)).Select(c => c!).ToList();
            var rows = new List<IEnumerable<object?>> { StaffNavigatorFormat.LedgerCsvHeaders };
            rows.AddRange(all.Select(c => StaffNavigatorFormat.LedgerCsvRow(c)));
            var siteLabel = string.IsNullOrEmpty(site) ? "全就業先" : site;
            var sourceLabel = ledgerSource.Label() + (limited ? "・" + LimitAdjuster.Label : "");
            var fileBase = $"賃金台帳{(limited ? "_" + LimitAdjuster.Label : "")}_{target.FileLabel}_{siteLabel}";
            if (ExcelExport.ParseFormat(format) == ExportFormat.Excel)
            {
                var staff = labor.LedgerStaff(book.ToDictionary(x => x.Key, x => x.Value)).ToDictionary(s => s.EmployeeNo);
                var settings = repo.GetSettings();
                using var workbook = new ClosedXML.Excel.XLWorkbook();
                ExcelExport.AddTable(workbook, "一覧", rows, $"賃金台帳 {target.ShortLabel}（{siteLabel}・{sourceLabel}）");
                // スタッフごとのシート（印刷用と同じ並び）。人数が多い場合は一覧のみ
                if (book.Count <= 200)
                {
                    foreach (var (emp, columns) in book.Where(x => staff.ContainsKey(x.Key)))
                    {
                        ExcelExport.AddLedgerSheet(workbook, target, staff[emp], columns, settings.CompanyName);
                    }
                }
                repo.AddLog(User.Identity?.Name ?? "", "資料出力", $"賃金台帳をExcelで出力しました（{target.ShortLabel}、{siteLabel}、{book.Count}名、{sourceLabel}）");
                return File(ExcelExport.ToBytes(workbook), ExcelExport.ContentType, fileBase + ".xlsx");
            }
            repo.AddLog(User.Identity?.Name ?? "", "資料出力", $"賃金台帳をCSVで出力しました（{target.ShortLabel}、{siteLabel}、{book.Count}名、{sourceLabel}）");
            return File(StaffNavigatorFormat.ToShiftJis(CsvText.Write(rows)), "text/csv", fileBase + ".csv");
        }
    }
}
