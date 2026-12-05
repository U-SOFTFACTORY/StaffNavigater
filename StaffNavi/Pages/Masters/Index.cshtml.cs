using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Masters
{
    /// <summary>マスタ（都道府県別の最低賃金・社会保険料率・標準報酬月額）</summary>
    public class IndexModel(LaborRepository repo, LaborService labor) : PageModel
    {
        [BindProperty(SupportsGet = true)]
        public string Tab { get; set; } = "minwage";

        [BindProperty(SupportsGet = true)]
        public int? Year { get; set; }

        public List<int> Years { get; private set; } = [];
        public List<MinimumWage> Wages { get; private set; } = [];
        /// <summary>前年度の最低賃金（引上額の表示用）</summary>
        public Dictionary<string, MinimumWage> PreviousWages { get; private set; } = [];
        public InsuranceRates? Rates { get; private set; }
        public InsuranceRates? PreviousRates { get; private set; }
        /// <summary>受注の就業先がある都道府県（強調表示する）</summary>
        public HashSet<string> UsedPrefectures { get; private set; } = [];
        /// <summary>スタッフの健康保険の都道府県</summary>
        public HashSet<string> InsurancePrefectures { get; private set; } = [];

        /// <summary>計算条件・保険料の照合タブの対象月（計算条件：就業月、照合：支給月）</summary>
        [BindProperty(SupportsGet = true)]
        public string? Month { get; set; }

        public List<string> Months { get; private set; } = [];
        /// <summary>計算条件タブ：就業月の勤務表（受注ごとの計算条件を含む）</summary>
        public MonthView? ConditionView { get; private set; }
        /// <summary>保険料の照合タブ</summary>
        public List<InsuranceCheckRow> InsuranceRows { get; private set; } = [];
        public ImportBatch? InsuranceBatch { get; private set; }

        public void OnGet()
        {
            UsedPrefectures = repo.GetOrders().Select(o => o.Prefecture).OfType<string>().ToHashSet();
            var settings = repo.GetSettings();
            InsurancePrefectures = repo.GetStaff().Select(s => s.InsurancePrefecture != "" ? s.InsurancePrefecture : settings.DefaultInsurancePrefecture).ToHashSet();
            if (Tab == "conditions")
            {
                Months = labor.GetMonths();
                Month = Month != null && Months.Contains(Month) ? Month : Months.FirstOrDefault();
                ConditionView = Month != null ? labor.Build(Month) : null;
                return;
            }
            if (Tab == "check")
            {
                var settings2 = repo.GetSettings();
                Months = repo.GetBatches().Where(b => b.Kind == ImportKind.Insurance && b.TargetMonth != null).Select(b => b.TargetMonth!)
                    .Concat(labor.GetMonths().Select(m => LaborService.PayDateFor(DateOnly.ParseExact(m + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture), settings2).ToString("yyyy-MM")))
                    .Distinct().OrderDescending().ToList();
                var imported = repo.GetBatches().Where(b => b.Kind == ImportKind.Insurance).Select(b => b.TargetMonth).ToHashSet();
                Month = Month != null && Months.Contains(Month) ? Month : Months.FirstOrDefault(m => imported.Contains(m)) ?? Months.FirstOrDefault();
                if (Month != null)
                {
                    InsuranceBatch = labor.GetInsurance(Month).Batch;
                    InsuranceRows = labor.GetInsuranceCheck(Month);
                }
                return;
            }
            if (Tab == "insurance")
            {
                var all = repo.GetInsuranceRates().OrderBy(r => r.FiscalYear).ToList();
                Years = all.Select(r => r.FiscalYear).ToList();
                Year = Year != null && Years.Contains(Year.Value) ? Year : Years.LastOrDefault();
                Rates = all.FirstOrDefault(r => r.FiscalYear == Year);
                PreviousRates = all.LastOrDefault(r => r.FiscalYear < Year);
            }
            else if (Tab != "grades")
            {
                Tab = "minwage";
                var all = repo.GetMinimumWages();
                Years = all.Select(w => w.FiscalYear).Distinct().Order().ToList();
                Year = Year != null && Years.Contains(Year.Value) ? Year : Years.LastOrDefault();
                Wages = MasterData.PrefectureNames.Select(p => all.FirstOrDefault(w => w.Prefecture == p && w.FiscalYear == Year) ?? new MinimumWage { Prefecture = p, FiscalYear = Year ?? 0 }).ToList();
                PreviousWages = all.Where(w => w.FiscalYear == Year - 1).ToDictionary(w => w.Prefecture);
            }
        }

        /// <summary>最低賃金（1年度分）を保存する</summary>
        public IActionResult OnPostSaveWages(int year, Dictionary<string, int> amount, Dictionary<string, string> date)
        {
            var errors = new List<string>();
            var items = new List<MinimumWage>();
            foreach (var pref in MasterData.PrefectureNames)
            {
                var a = amount.GetValueOrDefault(pref);
                if (a is < 500 or > 5000 || !DateOnly.TryParseExact(date.GetValueOrDefault(pref), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                {
                    errors.Add(pref);
                    continue;
                }
                items.Add(new MinimumWage { Prefecture = pref, FiscalYear = year, Amount = a, EffectiveDate = d });
            }
            if (errors.Count > 0)
            {
                TempData["Error"] = $"入力内容を確認してください（{string.Join("、", errors.Take(5))}{(errors.Count > 5 ? " ほか" : "")}）。";
                return RedirectToPage(new { tab = "minwage", year });
            }
            var list = repo.GetMinimumWages();
            list.RemoveAll(w => w.FiscalYear == year);
            list.AddRange(items);
            repo.SaveMinimumWages(list);
            repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"最低賃金（{year}年度）を更新しました");
            TempData["Message"] = $"{year}年度の最低賃金を保存しました。勤務表の要確認・賃金は新しいマスタで再計算されます。";
            return RedirectToPage(new { tab = "minwage", year });
        }

        /// <summary>最新年度をコピーして、次の年度を追加する（改定額は後から入力する）</summary>
        public IActionResult OnPostAddWageYear()
        {
            var list = repo.GetMinimumWages();
            var latest = list.Max(w => w.FiscalYear);
            list.AddRange(list.Where(w => w.FiscalYear == latest).Select(w => new MinimumWage
            {
                Prefecture = w.Prefecture,
                FiscalYear = latest + 1,
                Amount = w.Amount,
                EffectiveDate = new DateOnly(latest + 1, 10, 1),
            }));
            repo.SaveMinimumWages(list);
            repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"最低賃金に{latest + 1}年度を追加しました");
            TempData["Message"] = $"{latest + 1}年度を追加しました（{latest}年度の額をコピーしています）。改定後の額と発効日を入力して保存してください。";
            return RedirectToPage(new { tab = "minwage", year = latest + 1 });
        }

        /// <summary>社会保険料率（1年度分）を保存する。画面では％で入力する</summary>
        public IActionResult OnPostSaveRates(int year, string applyFrom, decimal care, decimal child, decimal pension, decimal employment, decimal employer, Dictionary<string, decimal> health)
        {
            if (!DateOnly.TryParseExact(applyFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
                || pension <= 0 || MasterData.PrefectureNames.Any(p => health.GetValueOrDefault(p) is <= 0 or > 20))
            {
                TempData["Error"] = "入力内容を確認してください（料率は％で入力します）。";
                return RedirectToPage(new { tab = "insurance", year });
            }
            var list = repo.GetInsuranceRates();
            list.RemoveAll(r => r.FiscalYear == year);
            list.Add(new InsuranceRates
            {
                FiscalYear = year,
                ApplyFrom = from,
                CareRate = care / 100,
                ChildSupportRate = child / 100,
                PensionRate = pension / 100,
                EmploymentRate = employment / 100,
                EmploymentEmployerRate = employer / 100,
                HealthRates = MasterData.PrefectureNames.ToDictionary(p => p, p => health[p] / 100),
            });
            repo.SaveInsuranceRates(list);
            repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"社会保険料率（{year}年度）を更新しました");
            TempData["Message"] = $"{year}年度の社会保険料率を保存しました。賃金台帳は新しい料率で再計算されます。";
            return RedirectToPage(new { tab = "insurance", year });
        }

        public IActionResult OnPostAddRateYear()
        {
            var list = repo.GetInsuranceRates();
            var latest = list.MaxBy(r => r.FiscalYear)!;
            var next = latest.FiscalYear + 1;
            list.Add(new InsuranceRates
            {
                FiscalYear = next,
                ApplyFrom = new DateOnly(next, 4, 1),
                CareRate = latest.CareRate,
                ChildSupportRate = latest.ChildSupportRate,
                PensionRate = latest.PensionRate,
                EmploymentRate = latest.EmploymentRate,
                EmploymentEmployerRate = latest.EmploymentEmployerRate,
                HealthRates = new Dictionary<string, decimal>(latest.HealthRates),
            });
            repo.SaveInsuranceRates(list);
            repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"社会保険料率に{next}年度を追加しました");
            TempData["Message"] = $"{next}年度を追加しました（{latest.FiscalYear}年度の料率をコピーしています）。改定後の料率を入力して保存してください。";
            return RedirectToPage(new { tab = "insurance", year = next });
        }

        /// <summary>Excel（最低賃金_都道府県別一覧／社会保険料額算出表の形式）から取り込む</summary>
        public async Task<IActionResult> OnPostImportAsync(string kind, IFormFile? file)
        {
            var tab = kind == "insurance" ? "insurance" : "minwage";
            if (file == null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Excelファイル（.xlsx）を選択してください。";
                return RedirectToPage(new { tab });
            }
            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);
            stream.Position = 0;
            try
            {
                if (tab == "insurance")
                {
                    var (rates, error) = MasterImport.ParseInsuranceRates(stream, file.FileName);
                    if (rates == null)
                    {
                        TempData["Error"] = error;
                        return RedirectToPage(new { tab });
                    }
                    var list = repo.GetInsuranceRates();
                    list.RemoveAll(r => r.FiscalYear == rates.FiscalYear);
                    list.Add(rates);
                    repo.SaveInsuranceRates(list);
                    repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"社会保険料率（{rates.FiscalYear}年度）をExcel「{file.FileName}」から取り込みました");
                    TempData["Message"] = $"「{file.FileName}」から{rates.FiscalYear}年度の社会保険料率（{rates.HealthRates.Count}都道府県）を取り込みました。";
                    return RedirectToPage(new { tab, year = rates.FiscalYear });
                }
                var (items, wageError) = MasterImport.ParseMinimumWages(stream);
                if (items.Count == 0)
                {
                    TempData["Error"] = wageError;
                    return RedirectToPage(new { tab });
                }
                var wages = repo.GetMinimumWages();
                var years = items.Select(i => i.FiscalYear).Distinct().Order().ToList();
                wages.RemoveAll(w => years.Contains(w.FiscalYear));
                wages.AddRange(items);
                repo.SaveMinimumWages(wages);
                repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"最低賃金（{string.Join("・", years)}年度）をExcel「{file.FileName}」から取り込みました");
                TempData["Message"] = $"「{file.FileName}」から{string.Join("・", years)}年度の最低賃金（{items.Count}件）を取り込みました。";
                return RedirectToPage(new { tab, year = years.Last() });
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or ArgumentException)
            {
                TempData["Error"] = "Excelファイルを読み込めませんでした。ファイルの形式を確認してください。";
                return RedirectToPage(new { tab });
            }
        }
    }
}
