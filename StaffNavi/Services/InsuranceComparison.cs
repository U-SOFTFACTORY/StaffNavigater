using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>社会保険料の照合の1項目（本システムのマスタで計算した額とスタッフナビゲーターの控除額）</summary>
    public record InsuranceDiff(string Label, long Calculated, long Imported)
    {
        public bool Differs => Calculated != Imported;
        public long Difference => Imported - Calculated;
    }

    /// <summary>月別社会保険料一覧（スタッフナビゲーター）と本システムの計算の照合</summary>
    public static class InsuranceComparison
    {
        /// <param name="master">マスタで計算した賃金台帳（LaborCalculator.Estimate の useImportedInsurance = false）</param>
        public static List<InsuranceDiff> Compare(LedgerMonth master, InsuranceRecord record) =>
        [
            // 月別社会保険料一覧の健康保険は、子ども・子育て支援金を含む（先方回答 2026/12/10）
            new("健康保険", master.HealthInsurance + master.ChildSupport, record.Health),
            new("介護保険", master.CareInsurance, record.Care),
            new("厚生年金", master.Pension + master.PensionFund, record.Pension + record.PensionFund),
            new("雇用保険", master.EmploymentInsurance, record.Employment),
        ];
    }
}
