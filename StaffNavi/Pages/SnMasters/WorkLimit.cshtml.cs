using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.SnMasters
{
    /// <summary>労働時間・36協定マスタ（総労働時間・36協定・特別条項の、月と年の上限。0＝判定しない）</summary>
    public class WorkLimitModel(LaborRepository repo) : PageModel
    {
        public class LimitInput
        {
            public int MonthlyWorkHours { get; set; }
            public int YearlyWorkHours { get; set; }
            public int OvertimeMonthHours { get; set; }
            public int OvertimeYearHours { get; set; }
            public int SpecialMonthHours { get; set; }
            public int SpecialYearHours { get; set; }
            public int WorkYearStartMonth { get; set; }
            public bool AdjustToSpecial { get; set; }
        }

        [BindProperty]
        public LimitInput Input { get; set; } = new();
        public LaborSettings Settings { get; private set; } = new();

        public void OnGet()
        {
            Settings = repo.GetSettings();
            Input = new LimitInput
            {
                MonthlyWorkHours = Settings.MonthlyWorkHours,
                YearlyWorkHours = Settings.YearlyWorkHours,
                OvertimeMonthHours = Settings.OvertimeMonthHours,
                OvertimeYearHours = Settings.OvertimeYearHours,
                SpecialMonthHours = Settings.SpecialMonthHours,
                SpecialYearHours = Settings.SpecialYearHours,
                WorkYearStartMonth = Settings.WorkYearStartMonth,
                AdjustToSpecial = Settings.AdjustToSpecial,
            };
        }

        public IActionResult OnPost()
        {
            var i = Input;
            bool Month(int v) => v is >= 0 and <= 744;
            bool Year(int v) => v is >= 0 and <= 8784;
            if (!ModelState.IsValid || !Month(i.MonthlyWorkHours) || !Month(i.OvertimeMonthHours) || !Month(i.SpecialMonthHours)
                || !Year(i.YearlyWorkHours) || !Year(i.OvertimeYearHours) || !Year(i.SpecialYearHours) || i.WorkYearStartMonth is < 1 or > 12)
            {
                TempData["Error"] = "時間は0以上の整数で入力してください（月は744時間、年は8,784時間まで）。";
                return RedirectToPage();
            }
            if ((i.SpecialMonthHours > 0 && i.SpecialMonthHours < i.OvertimeMonthHours) || (i.SpecialYearHours > 0 && i.SpecialYearHours < i.OvertimeYearHours))
            {
                TempData["Error"] = "特別条項の時間は、36協定の時間以上で入力してください（特別条項を使わない場合は0）。";
                return RedirectToPage();
            }
            var s = repo.GetSettings();
            s.MonthlyWorkHours = i.MonthlyWorkHours;
            s.YearlyWorkHours = i.YearlyWorkHours;
            s.OvertimeMonthHours = i.OvertimeMonthHours;
            s.OvertimeYearHours = i.OvertimeYearHours;
            s.SpecialMonthHours = i.SpecialMonthHours;
            s.SpecialYearHours = i.SpecialYearHours;
            s.WorkYearStartMonth = i.WorkYearStartMonth;
            s.AdjustToSpecial = i.AdjustToSpecial;
            repo.SaveSettings(s);
            repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"労働時間・36協定の上限を変更しました（総労働時間 月{i.MonthlyWorkHours}・年{i.YearlyWorkHours}、36協定 月{i.OvertimeMonthHours}・年{i.OvertimeYearHours}、" +
                $"特別条項 月{i.SpecialMonthHours}・年{i.SpecialYearHours}、起算月 {i.WorkYearStartMonth}月、上限内補正は{(i.AdjustToSpecial ? "特別条項" : "36協定")}の時間）");
            TempData["Message"] = "労働時間・36協定の上限を保存しました。勤務表の要確認と労働時間チェックに反映されます。";
            return RedirectToPage();
        }
    }
}
