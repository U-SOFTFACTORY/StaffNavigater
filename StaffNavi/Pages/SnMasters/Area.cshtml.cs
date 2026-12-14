using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.SnMasters
{
    /// <summary>
    /// エリア設定マスタ（2026/12/09 打合せの要望）。
    /// ディーラウンドは社会保険・最低賃金を県別ではなく支部（9エリア）で管理しているため、
    /// 都道府県ごとに「どのエリアの料率・金額で計算するか」を設定する（例：宮崎県 → 鹿児島エリア）。
    /// ここで設定すると健康保険の料率に適用される。地域別最低賃金は、設定で「スタッフの支部で判定」を選んだときだけ適用される。
    /// </summary>
    public class AreaModel(LaborRepository repo) : PageModel
    {
        public Dictionary<string, string> Map { get; private set; } = [];
        /// <summary>最低賃金をスタッフの支部（エリア）で判定する設定か</summary>
        public bool MinWageByBranch { get; private set; }
        public MasterSet Masters { get; private set; } = new([], []);
        public InsuranceRates? Rates { get; private set; }
        /// <summary>受注の就業先がある都道府県</summary>
        public HashSet<string> WorkPrefectures { get; private set; } = [];
        /// <summary>スタッフの健康保険の都道府県</summary>
        public HashSet<string> InsurancePrefectures { get; private set; } = [];

        public void OnGet()
        {
            Masters = MasterSet.Load(repo);
            Map = Masters.AreaMap;
            Rates = Masters.RatesFor(DateOnly.FromDateTime(Clock.Now.DateTime));
            WorkPrefectures = repo.GetOrders().Select(o => o.Prefecture).OfType<string>().ToHashSet();
            var settings = repo.GetSettings();
            MinWageByBranch = settings.MinimumWageBasis == MinimumWageBasis.StaffBranch;
            InsurancePrefectures = repo.GetStaff().Select(s => s.InsurancePrefecture != "" ? s.InsurancePrefecture : settings.DefaultInsurancePrefecture).ToHashSet();
        }

        /// <summary>計算に使う都道府県（県別／エリア別）を切り替える（各マスタ画面上部の切替から呼ばれ、元の画面に戻る）</summary>
        public IActionResult OnPostMinWageBasis(MinimumWageBasis basis, string? returnUrl)
        {
            if (Enum.IsDefined(basis))
            {
                var settings = repo.GetSettings();
                settings.MinimumWageBasis = basis;
                repo.SaveSettings(settings);
                var label = basis == MinimumWageBasis.StaffBranch ? "エリア別（スタッフごとの支部）" : "県別（就業先（SS）の都道府県）";
                repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"計算に使う都道府県（最低賃金・健康保険料率）を「{label}」に変更しました");
                TempData["Message"] = $"計算に使う都道府県を「{label}」に変更しました。最低賃金の判定と健康保険料率の計算に反映されます。";
            }
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
        }

        /// <summary>エリア設定を保存する（空欄＝都道府県のまま計算）</summary>
        public IActionResult OnPost(Dictionary<string, string> area)
        {
            var names = MasterData.Areas.Select(a => a.Name).ToHashSet();
            var map = MasterData.PrefectureNames
                .Select(p => (Pref: p, Area: area.GetValueOrDefault(p) ?? ""))
                .Where(x => names.Contains(x.Area))
                // 自分の都道府県のエリア（例：東京都 → 東京）は設定しなくても同じなので保存しない
                .Where(x => MasterData.Areas.First(a => a.Name == x.Area).Prefecture != x.Pref)
                .ToDictionary(x => x.Pref, x => x.Area);
            repo.SaveAreaMap(map);
            repo.AddLog(User.Identity?.Name ?? "", "マスタ", $"エリア設定を更新しました（{map.Count}件）");
            TempData["Message"] = "エリア設定を保存しました。健康保険料率の計算（最低賃金をスタッフの支部で判定する設定のときは最低賃金も）に反映されます。";
            return RedirectToPage();
        }
    }
}
