using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Ledger
{
    public class IndexModel(LaborService labor, LaborRepository repo) : PageModel
    {
        [BindProperty(SupportsGet = true)]
        public int? Year { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Emp { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Site { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Q { get; set; }

        /// <summary>作成元（calc：本システムの計算、payroll：給与計算書CSV、ledger：賃金台帳CSV。未指定は賃金台帳CSVがあればそれ）</summary>
        [BindProperty(SupportsGet = true)]
        public string? Source { get; set; }

        /// <summary>期間の開始月（支給月）。未指定は設定の「賃金台帳の開始月」</summary>
        [BindProperty(SupportsGet = true)]
        public int? Start { get; set; }

        public LedgerPeriod Period { get; private set; }

        /// <summary>上限内補正（試算）で表示するか（false は実績、null は未選択。未選択の間は賃金台帳を表示・出力しない）</summary>
        [BindProperty(SupportsGet = true)]
        public bool? Limited { get; set; }

        public LaborSettings Settings { get; private set; } = new();

        public LedgerSource LedgerSource { get; private set; }

        public bool HasSnLedger { get; private set; }

        public List<int> Years { get; private set; } = [];
        public List<string> Sites { get; private set; } = [];
        public List<StaffMember> StaffList { get; private set; } = [];
        public StaffMember? Current { get; private set; }
        public Dictionary<string, HashSet<string>> Workplaces { get; private set; } = [];

        /// <summary>支給月（期間の開始月から12か月）ごとの賃金台帳</summary>
        public LedgerMonth?[] Columns { get; private set; } = new LedgerMonth?[12];

        /// <summary>賃金台帳CSVの取込状況（何月支給分まで取り込んであるか）</summary>
        public ImportStatus? SnLedgerStatus { get; private set; }

        public void OnGet()
        {
            Settings = repo.GetSettings();
            HasSnLedger = labor.HasSnLedger();
            SnLedgerStatus = HasSnLedger ? labor.GetImportStatus().FirstOrDefault(s => s.Kind == ImportKind.Ledger) : null;
            LedgerSource = LedgerSourceExtensions.Parse(Source, HasSnLedger);
            Source = LedgerSource.Key();
            Start = LedgerPeriod.ResolveStart(Start, Settings.LedgerStartMonth);
            Years = labor.GetYears(Start.Value);
            if (Years.Count == 0)
            {
                return;
            }
            Year = Year != null && Years.Contains(Year.Value) ? Year : LedgerPeriod.DefaultYear(Years, Start.Value);
            Period = new LedgerPeriod(Year.Value, Start.Value);
            Workplaces = labor.GetStaffWorkplaces();
            Sites = Workplaces.Values.SelectMany(x => x).Distinct().Order().ToList();
            var book = labor.GetLedgerBook(Period, source: LedgerSource);
            // 賃金台帳はその期間に支給のあったスタッフが対象
            StaffList = labor.LedgerStaff(book)
                .Where(s => string.IsNullOrEmpty(Site) || Workplaces.GetValueOrDefault(s.EmployeeNo)?.Contains(Site) == true)
                .Where(s => StaffSearch.Matches(s, Q))
                .OrderBy(s => s.EmployeeNo.PadLeft(8, '0'))
                .ToList();
            Current = StaffList.FirstOrDefault(s => s.EmployeeNo == Emp) ?? StaffList.FirstOrDefault();
            Emp = Current?.EmployeeNo;
            if (Current != null && Limited != null)
            {
                Columns = Limited == true
                    ? labor.GetLedgerBook(Period, Current.EmployeeNo, LedgerSource, limited: true).GetValueOrDefault(Current.EmployeeNo) ?? Columns
                    : book[Current.EmployeeNo];
            }
        }

        /// <summary>
        /// 賃金台帳を出力する。CSV：先方の賃金台帳Excel「csv」シートと同じ項目、Excel：「印刷用」と同じ並びのシート＋csv形式のシート
        /// </summary>
        public IActionResult OnGetCsv(string? format)
        {
            OnGet();
            if (Current == null || Limited == null)
            {
                return RedirectToPage(new { Year, Start, Source, Site, Q, Emp });
            }
            var filled = Columns.Where(c => c != null).Select(c => c!).ToList();
            var rows = new List<IEnumerable<object?>> { StaffNavigatorFormat.LedgerCsvHeaders };
            rows.AddRange(filled.Select(c => StaffNavigatorFormat.LedgerCsvRow(c)));
            var sourceLabel = LedgerSource.Label() + (Limited == true ? "・" + LimitAdjuster.Label : "");
            var fileBase = $"賃金台帳{(Limited == true ? "_" + LimitAdjuster.Label : "")}_{Period.FileLabel}_{Current.EmployeeNo}";
            if (ExcelExport.ParseFormat(format) == ExportFormat.Excel)
            {
                using var book = new ClosedXML.Excel.XLWorkbook();
                // 先方の賃金台帳Excelと同じく「csv」シート（賃金台帳CSVと同じ項目）と「印刷用」シート
                ExcelExport.AddTable(book, "csv", rows);
                ExcelExport.AddLedgerSheet(book, Period, Current, Columns, Settings.CompanyName, "印刷用");
                book.Worksheet("印刷用").SetTabActive();
                repo.AddLog(User.Identity?.Name ?? "", "資料出力", $"賃金台帳をExcelで出力しました（{Period.ShortLabel}、{Current.Name}、{sourceLabel}）");
                return File(ExcelExport.ToBytes(book), ExcelExport.ContentType, fileBase + ".xlsx");
            }
            repo.AddLog(User.Identity?.Name ?? "", "資料出力", $"賃金台帳をCSVで出力しました（{Period.ShortLabel}、{Current.Name}、{sourceLabel}）");
            return File(StaffNavigatorFormat.ToShiftJis(CsvText.Write(rows)), "text/csv", fileBase + ".csv");
        }
    }
}
