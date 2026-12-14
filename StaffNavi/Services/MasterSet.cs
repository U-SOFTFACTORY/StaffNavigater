using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>計算に使うマスタ（最低賃金・社会保険料率・エリア設定）。勤務表を組み立てるたびに1回だけ読み込む</summary>
    public class MasterSet(List<MinimumWage> minimumWages, List<InsuranceRates> insuranceRates, Dictionary<string, string>? areaMap = null)
    {
        public List<MinimumWage> MinimumWages { get; } = minimumWages;
        public List<InsuranceRates> InsuranceRates { get; } = insuranceRates.OrderBy(r => r.ApplyFrom).ToList();
        /// <summary>エリア設定（都道府県 → エリア名）</summary>
        public Dictionary<string, string> AreaMap { get; } = areaMap ?? [];

        public static MasterSet Load(LaborRepository repo) => new(repo.GetMinimumWages(), repo.GetInsuranceRates(), repo.GetAreaMap());

        /// <summary>都道府県のエリア名（エリア設定がなければ null）</summary>
        public string? AreaOf(string? prefecture) => AreaFor(AreaMap, prefecture)?.Name;

        /// <summary>
        /// 料率・最低賃金の計算に使う都道府県。エリア設定があればエリアの都道府県
        /// （例：宮崎県 → 鹿児島エリア → 鹿児島県）、なければその都道府県のまま。
        /// </summary>
        public string? CalcPrefecture(string? prefecture) => CalcPrefecture(AreaMap, prefecture);

        public static (string Name, string Prefecture)? AreaFor(Dictionary<string, string> map, string? prefecture) =>
            prefecture != null && map.TryGetValue(prefecture, out var name) && MasterData.Areas.Any(a => a.Name == name)
                ? MasterData.Areas.First(a => a.Name == name)
                : null;

        public static string? CalcPrefecture(Dictionary<string, string> map, string? prefecture) =>
            AreaFor(map, prefecture)?.Prefecture ?? prefecture;

        /// <summary>
        /// 健康保険料率の計算に使う都道府県（最低賃金と同じ「計算に使う都道府県」の設定に従う）。
        ///   ・エリア別：スタッフの支部（スタッフ全データの「保険料率」、なければ設定の既定）をエリア設定で読み替えた都道府県
        ///   ・県別：その月にいちばん長く働いた就業先（SS）の都道府県。就業先が分からなければスタッフの支部（読み替えなし）
        /// Calc＝料率を引く都道府県、Label＝画面・台帳に出す表示
        /// </summary>
        public (string Calc, string Label) HealthPrefecture(LaborSettings settings, StaffMember staff, string? mainWorkplacePrefecture)
        {
            var branch = staff.InsurancePrefecture != "" ? staff.InsurancePrefecture : settings.DefaultInsurancePrefecture;
            if (settings.MinimumWageBasis == MinimumWageBasis.StaffBranch)
            {
                return (CalcPrefecture(branch)!, Label(branch));
            }
            var prefecture = !string.IsNullOrEmpty(mainWorkplacePrefecture) ? mainWorkplacePrefecture : branch;
            return (prefecture, prefecture);
        }

        /// <summary>表示用（例：「宮崎県（鹿児島エリア）」）</summary>
        public string Label(string? prefecture) =>
            AreaOf(prefecture) is { } area && CalcPrefecture(prefecture) != prefecture ? $"{prefecture}（{area}エリア）" : prefecture ?? "";

        /// <summary>
        /// 指定日に適用される最低賃金（発効日がその日以前で最も新しいもの）。
        /// useArea が true のときはエリア設定で選んだ都道府県の金額（スタッフの支部で判定する場合）、false のときはその都道府県の金額
        /// </summary>
        public MinimumWage? MinimumWageFor(string? prefecture, DateOnly date, bool useArea = false)
        {
            var calc = useArea ? CalcPrefecture(prefecture) : prefecture;
            return calc == null ? null : MinimumWages
                .Where(w => w.Prefecture == calc && w.EffectiveDate <= date)
                .MaxBy(w => w.EffectiveDate);
        }

        /// <summary>最低賃金の判定に使う都道府県（設定により、就業先の都道府県のまま、またはスタッフの支部をエリア設定で読み替えたもの）</summary>
        public string? MinimumWagePrefecture(LaborSettings settings, string? workplacePrefecture, StaffMember staff) =>
            settings.MinimumWageBasis == MinimumWageBasis.StaffBranch
                ? CalcPrefecture(staff.InsurancePrefecture != "" ? staff.InsurancePrefecture : settings.DefaultInsurancePrefecture)
                : workplacePrefecture;

        /// <summary>
        /// 子ども・子育て支援金率。支援金は「4月分（5月納付分）」から始まり、健康保険料（3月分から改定）より1か月遅いため、
        /// 支給日の前月の年度の率を使う（翌月徴収：2026年5月支給の給与から控除）
        /// </summary>
        public decimal ChildSupportRateFor(DateOnly payDate) => RatesFor(payDate.AddMonths(-1))?.ChildSupportRate ?? 0;

        /// <summary>指定日（支給日）に適用される社会保険料率</summary>
        public InsuranceRates? RatesFor(DateOnly date) =>
            InsuranceRates.LastOrDefault(r => r.ApplyFrom <= date) ?? InsuranceRates.FirstOrDefault();
    }
}
