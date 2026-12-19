using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages
{
    public class IndexModel(LaborService labor, LaborRepository repo, WorkTimeService workTime) : PageModel
    {
        public MonthView? Latest { get; private set; }
        public int StaffCount { get; private set; }
        public int SiteCount { get; private set; }
        public int MonthCount { get; private set; }
        public int PayrollCount { get; private set; }
        public int MultiSiteCount { get; private set; }
        public int ActiveCorrectionCount { get; private set; }
        public int RevokedCorrectionCount { get; private set; }
        public List<(StaffMonth Staff, OrderSheet Sheet, DayEntry Day)> Alerts { get; private set; } = [];

        /// <summary>月単位の要確認（最低賃金・社会保険の加入状況）</summary>
        public List<(StaffMonth Staff, string Message)> MonthAlerts { get; private set; } = [];

        /// <summary>労働時間の上限（マスタ管理｜労働時間・36協定）を超えた人数。集計した年度の最初の月</summary>
        public int OverCount { get; private set; }
        public int SevereCount { get; private set; }
        public DateOnly? WorkYearFirst { get; private set; }

        /// <summary>タイムシートがない場合に使う、労働時間のある最新の就業月</summary>
        public DateOnly? LatestWorkMonth { get; private set; }
        public ImportStatus? Conditions { get; private set; }
        public ImportStatus? SnLedger { get; private set; }
        public List<Correction> RecentCorrections { get; private set; } = [];
        public List<ImportBatch> RecentBatches { get; private set; } = [];
        public List<ImportStatus> ImportStatus { get; private set; } = [];

        public void OnGet()
        {
            Latest = labor.GetMonth(null);
            ImportStatus = labor.GetImportStatus();
            StaffCount = Latest?.Staff.Count ?? 0;
            SiteCount = Latest?.Sheets.Select(s => s.Order.Workplace).Distinct().Count() ?? 0;
            MultiSiteCount = Latest?.Staff.Count(s => s.Sheets.Count > 1) ?? 0;
            MonthCount = labor.GetMonths().Count;
            Conditions = ImportStatus.FirstOrDefault(s => s.Kind == ImportKind.Conditions);
            SnLedger = ImportStatus.FirstOrDefault(s => s.Kind == ImportKind.Ledger);
            LoadWorkTime();
            PayrollCount = repo.GetBatches().Where(b => b.Kind == ImportKind.Payroll).Select(b => b.TargetMonth).Distinct().Count();

            var corrections = repo.GetCorrections();
            ActiveCorrectionCount = corrections.Count(c => !c.Revoked);
            RevokedCorrectionCount = corrections.Count(c => c.Revoked);
            RecentCorrections = corrections.OrderByDescending(c => c.CorrectedAt).Take(5).ToList();
            RecentBatches = repo.GetBatches().OrderByDescending(b => b.ImportedAt).Take(5).ToList();

            if (Latest != null)
            {
                Alerts = Latest.Staff
                    .SelectMany(s => s.Sheets.SelectMany(sheet => sheet.Days.Where(d => d.Warnings.Count > 0).Select(d => (s, sheet, d))))
                    .OrderBy(a => a.d.Date)
                    .ToList();
                MonthAlerts = Latest.Staff.SelectMany(s => s.MonthWarnings.Select(m => (s, m))).ToList();
            }
        }

        /// <summary>労働時間の超過人数（労働時間チェックの初期表示と同じ年度）。タイムシートがない場合は、勤務スタッフ数もここから求める</summary>
        private void LoadWorkTime()
        {
            var years = workTime.GetYears();
            if (years.Count == 0)
            {
                return;
            }
            var start = repo.GetSettings().WorkYearStartMonth;
            var year = workTime.DefaultYear(years);
            WorkYearFirst = new DateOnly(year, start, 1);
            var rows = workTime.GetYear(year);
            OverCount = rows.Count(r => r.HasIssue);
            SevereCount = rows.Count(r => r.HasSevere);
            var index = Enumerable.Range(0, 12).LastOrDefault(i => rows.Any(r => r.Months[i] != null), -1);
            if (Latest == null && index >= 0)
            {
                LatestWorkMonth = WorkYearFirst.Value.AddMonths(index);
                StaffCount = rows.Count(r => r.Months[index] != null);
            }
        }
    }
}
