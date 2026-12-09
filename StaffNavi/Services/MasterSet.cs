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

        /// <summary>表示用（例：「宮崎県（鹿児島エリア）」）</summary>
        public string Label(string? prefecture) =>
            AreaOf(prefecture) is { } area && CalcPrefecture(prefecture) != prefecture ? $"{prefecture}（{area}エリア）" : prefecture ?? "";

        /// <summary>指定日に適用される最低賃金（発効日がその日以前で最も新しいもの）。エリア設定があればエリアの都道府県の金額</summary>
        public MinimumWage? MinimumWageFor(string? prefecture, DateOnly date)
        {
            var calc = CalcPrefecture(prefecture);
            return calc == null ? null : MinimumWages
                .Where(w => w.Prefecture == calc && w.EffectiveDate <= date)
                .MaxBy(w => w.EffectiveDate);
        }

        /// <summary>指定日（支給日）に適用される社会保険料率</summary>
        public InsuranceRates? RatesFor(DateOnly date) =>
            InsuranceRates.LastOrDefault(r => r.ApplyFrom <= date) ?? InsuranceRates.FirstOrDefault();
    }
}
