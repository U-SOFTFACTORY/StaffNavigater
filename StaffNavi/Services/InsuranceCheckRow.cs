using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>社会保険料の照合の状態（並び順）</summary>
    public enum InsuranceCheckStatus
    {
        /// <summary>金額が違う</summary>
        Differs,
        /// <summary>本システムでは保険料がかかるが、月別社会保険料一覧にない</summary>
        Missing,
        /// <summary>月別社会保険料一覧にあるが、その月のタイムシートがない</summary>
        NoTimesheet,
        /// <summary>一致</summary>
        Match,
    }

    /// <summary>社会保険料の照合（スタッフ1名分）</summary>
    public record InsuranceCheckRow(StaffMember Staff, InsuranceRecord? Record, LedgerMonth? Master, List<InsuranceDiff> Diffs)
    {
        public InsuranceCheckStatus Status =>
            Master == null ? InsuranceCheckStatus.NoTimesheet :
            Record == null ? InsuranceCheckStatus.Missing :
            Diffs.Any(d => d.Differs) ? InsuranceCheckStatus.Differs : InsuranceCheckStatus.Match;
    }
}
