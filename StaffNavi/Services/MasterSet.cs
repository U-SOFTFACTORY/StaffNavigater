using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>計算に使うマスタ（最低賃金・社会保険料率）。勤務表を組み立てるたびに1回だけ読み込む</summary>
    public class MasterSet(List<MinimumWage> minimumWages, List<InsuranceRates> insuranceRates)
    {
        public List<MinimumWage> MinimumWages { get; } = minimumWages;
        public List<InsuranceRates> InsuranceRates { get; } = insuranceRates.OrderBy(r => r.ApplyFrom).ToList();

        public static MasterSet Load(LaborRepository repo) => new(repo.GetMinimumWages(), repo.GetInsuranceRates());

        /// <summary>指定日に適用される最低賃金（発効日がその日以前で最も新しいもの）</summary>
        public MinimumWage? MinimumWageFor(string? prefecture, DateOnly date) =>
            prefecture == null ? null : MinimumWages
                .Where(w => w.Prefecture == prefecture && w.EffectiveDate <= date)
                .MaxBy(w => w.EffectiveDate);

        /// <summary>指定日（支給日）に適用される社会保険料率</summary>
        public InsuranceRates? RatesFor(DateOnly date) =>
            InsuranceRates.LastOrDefault(r => r.ApplyFrom <= date) ?? InsuranceRates.FirstOrDefault();
    }
}
