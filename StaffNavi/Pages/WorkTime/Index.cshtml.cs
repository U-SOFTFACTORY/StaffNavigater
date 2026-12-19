using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.WorkTime
{
    /// <summary>労働時間チェック（総労働時間・36協定・特別条項の、月と年の上限）</summary>
    public class IndexModel(WorkTimeService workTime, LaborRepository repo) : PageModel
    {
        /// <summary>一度に表示する人数（CSVは全員分）</summary>
        public const int MaxRows = 200;

        [BindProperty(SupportsGet = true)]
        public int? Year { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Q { get; set; }

        /// <summary>over：超過あり（既定）、severe：上限・特別条項の超過のみ、all：全員</summary>
        [BindProperty(SupportsGet = true)]
        public string Filter { get; set; } = "over";

        public LaborSettings Settings { get; private set; } = new();
        public List<int> Years { get; private set; } = [];
        public List<WorkTimeRow> Rows { get; private set; } = [];
        public int StaffCount { get; private set; }
        public int SevereCount { get; private set; }
        public int SpecialCount { get; private set; }
        public DateOnly FirstMonth => new(Year ?? Clock.Now.Year, Settings.WorkYearStartMonth, 1);

        public void OnGet()
        {
            Settings = repo.GetSettings();
            Years = workTime.GetYears();
            if (Years.Count == 0)
            {
                return;
            }
            var current = WorkTimeService.YearOf(DateOnly.FromDateTime(Clock.Now.DateTime), Settings.WorkYearStartMonth);
            Year = Year != null && Years.Contains(Year.Value) ? Year : Years.FirstOrDefault(y => y <= current, Years[0]);
            var all = workTime.GetYear(Year.Value);
            StaffCount = all.Count;
            SevereCount = all.Count(r => r.HasSevere);
            SpecialCount = all.Count(r => r.HasIssue && !r.HasSevere);
            Rows = all
                .Where(r => Filter switch { "all" => true, "severe" => r.HasSevere, _ => r.HasIssue })
                .Where(r => StaffSearch.Matches(r.Staff, Q))
                .ToList();
        }

        public IActionResult OnGetCsv()
        {
            OnGet();
            if (Years.Count == 0)
            {
                return RedirectToPage();
            }
            var rows = new List<IEnumerable<object?>>
            {
                new object?[] { "スタッフ番号", "スタッフ氏名", "就業月", "総労働時間", "時間外労働", "総労働時間（年累計）", "時間外労働（年累計）", "判定" },
            };
            foreach (var r in Rows)
            {
                for (var i = 0; i < 12; i++)
                {
                    if (r.Months[i] is { } m)
                    {
                        rows.Add(new object?[]
                        {
                            r.Staff.EmployeeNo, r.Staff.Name, FirstMonth.AddMonths(i).ToString("yyyy/MM"),
                            StaffNavigatorFormat.Time(m.WorkMinutes), StaffNavigatorFormat.Time(m.OvertimeMinutes),
                            StaffNavigatorFormat.Time(m.YearWorkMinutes), StaffNavigatorFormat.Time(m.YearOvertimeMinutes), string.Join("／", m.Issues.Select(x => x.Text)),
                        });
                    }
                }
                rows.Add(new object?[]
                {
                    r.Staff.EmployeeNo, r.Staff.Name, "年計", StaffNavigatorFormat.Time(r.WorkMinutes), StaffNavigatorFormat.Time(r.OvertimeMinutes), "", "",
                    string.Join("／", r.YearIssues.Select(x => x.Text)),
                });
            }
            repo.AddLog(User.Identity?.Name ?? "", "資料出力", $"労働時間チェックをCSVで出力しました（{FirstMonth:yyyy年M月}から1年、{Rows.Count}名）");
            return File(CsvText.ToExcelBytes(CsvText.Write(rows)), "text/csv", $"労働時間チェック_{FirstMonth:yyyyMM}から1年.csv");
        }
    }
}
