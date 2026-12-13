using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Settings
{
    /// <summary>設定画面の入力（割増率は％で入力する）</summary>
    public class SettingsInput
    {
        public string CompanyName { get; set; } = "";
        public int PayDayOfMonth { get; set; } = 25;
        public int RoundingUnit { get; set; } = 1;
        public RoundingMode RoundingMode { get; set; }
        public RoundingTarget RoundingTarget { get; set; }
        /// <summary>普通残の割増率（％）</summary>
        public decimal OvertimePercent { get; set; } = 25;
        public decimal Over60Percent { get; set; } = 50;
        public decimal NightPercent { get; set; } = 25;
        public decimal HolidayPercent { get; set; } = 35;
        public string DefaultInsurancePrefecture { get; set; } = "東京都";
        public decimal IncomeTaxPercent { get; set; }
        public decimal IncomeTaxOtsuPercent { get; set; }
        public bool CheckMinimumWage { get; set; }
        public bool CheckSocialInsurance { get; set; }
        public int SocialInsuranceHours { get; set; } = 88;

        public static SettingsInput From(LaborSettings s) => new()
        {
            CompanyName = s.CompanyName,
            PayDayOfMonth = s.PayDayOfMonth,
            RoundingUnit = s.RoundingUnit,
            RoundingMode = s.RoundingMode,
            RoundingTarget = s.RoundingTarget,
            OvertimePercent = (s.OvertimeRate - 1) * 100,
            Over60Percent = (s.Over60Rate - 1) * 100,
            NightPercent = s.NightRate * 100,
            HolidayPercent = (s.HolidayRate - 1) * 100,
            DefaultInsurancePrefecture = s.DefaultInsurancePrefecture,
            IncomeTaxPercent = s.IncomeTaxRate * 100,
            IncomeTaxOtsuPercent = s.IncomeTaxRateOtsu * 100,
            CheckMinimumWage = s.CheckMinimumWage,
            CheckSocialInsurance = s.CheckSocialInsurance,
            SocialInsuranceHours = s.SocialInsuranceHours,
        };

        public void ApplyTo(LaborSettings s)
        {
            s.CompanyName = CompanyName.Trim();
            s.PayDayOfMonth = PayDayOfMonth;
            s.RoundingUnit = RoundingUnit;
            s.RoundingMode = RoundingMode;
            s.RoundingTarget = RoundingTarget;
            s.OvertimeRate = 1 + OvertimePercent / 100;
            s.Over60Rate = 1 + Over60Percent / 100;
            s.NightRate = NightPercent / 100;
            s.HolidayRate = 1 + HolidayPercent / 100;
            s.DefaultInsurancePrefecture = DefaultInsurancePrefecture;
            s.IncomeTaxRate = IncomeTaxPercent / 100;
            s.IncomeTaxRateOtsu = IncomeTaxOtsuPercent / 100;
            s.CheckMinimumWage = CheckMinimumWage;
            s.CheckSocialInsurance = CheckSocialInsurance;
            s.SocialInsuranceHours = SocialInsuranceHours;
        }
    }

    public class IndexModel(LaborRepository repo, DemoSeeder seeder) : PageModel
    {
        public static readonly int[] RoundingUnits = [1, 5, 10, 15, 30, 60];

        [BindProperty]
        public SettingsInput Input { get; set; } = new();
        /// <summary>最低賃金をスタッフの支部で判定する設定か（切替は最低賃金・エリア設定マスタ）</summary>
        public bool MinWageByBranch { get; private set; }
        /// <summary>「デモデータを初期化」を表示するか（本番データでは出さない）</summary>
        public bool CanResetDemo => seeder.CanReset;

        public List<WorkOrder> Orders { get; private set; } = [];
        public MasterSet Masters { get; private set; } = new([], []);

        public void OnGet()
        {
            var settings = repo.GetSettings();
            Input = SettingsInput.From(settings);
            MinWageByBranch = settings.MinimumWageBasis == MinimumWageBasis.StaffBranch;
            Orders = repo.GetOrders();
            Masters = MasterSet.Load(repo);
        }

        public IActionResult OnPostSave()
        {
            if (string.IsNullOrWhiteSpace(Input.CompanyName) || Input.PayDayOfMonth is < 1 or > 31 || !RoundingUnits.Contains(Input.RoundingUnit)
                || Input.OvertimePercent < 25 || Input.Over60Percent < 50 || Input.NightPercent < 25 || Input.HolidayPercent < 35
                || Input.SocialInsuranceHours is < 0 or > 300 || !MasterData.PrefectureNames.Contains(Input.DefaultInsurancePrefecture))
            {
                TempData["Error"] = "入力内容を確認してください（割増率は法定の率（普通残25%・60時間超50%・深夜25%・休出35%）以上で入力します）。";
                return RedirectToPage();
            }
            var settings = repo.GetSettings();
            Input.ApplyTo(settings);
            repo.SaveSettings(settings);
            repo.AddLog(User.Identity?.Name ?? "", "設定", $"計算設定を変更しました（計算単位 {settings.RoundingUnit}分・{RoundingLabel(settings.RoundingMode)}・{TargetLabel(settings.RoundingTarget)}、" +
                $"割増率 普通残{Input.OvertimePercent:0.#}%・60時間超{Input.Over60Percent:0.#}%・深夜{Input.NightPercent:0.#}%・休出{Input.HolidayPercent:0.#}%）");
            TempData["Message"] = "設定を保存しました。勤務表の賃金・賃金台帳は新しい設定で再計算されます。";
            return RedirectToPage();
        }

        public IActionResult OnPostReset()
        {
            if (!seeder.CanReset)
            {
                TempData["Error"] = "本番データのため、初期化はできません。";
                return RedirectToPage();
            }
            seeder.Reset(User.Identity?.Name ?? "");
            TempData["Message"] = "デモデータを初期状態に戻しました。";
            return RedirectToPage();
        }

        public static string RoundingLabel(RoundingMode mode) => mode switch
        {
            RoundingMode.Ceiling => "切り上げ",
            RoundingMode.Round => "四捨五入",
            _ => "切り捨て",
        };

        public static string TargetLabel(RoundingTarget target) => target == RoundingTarget.Day ? "1日ごと" : "1か月の合計";
    }
}
