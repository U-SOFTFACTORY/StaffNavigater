namespace StaffNavi.Models
{
    /// <summary>都道府県別の最低賃金（地域別最低賃金）。年度ごとに発効日から適用する</summary>
    public class MinimumWage
    {
        public string Prefecture { get; set; } = "";
        /// <summary>年度（例：2026＝令和8年度）</summary>
        public int FiscalYear { get; set; }
        /// <summary>時間額（円）</summary>
        public int Amount { get; set; }
        /// <summary>発効年月日（この日以降の勤務に適用）</summary>
        public DateOnly EffectiveDate { get; set; }
    }

    /// <summary>
    /// 社会保険料率（年度ごと）。健康保険・介護保険・子ども子育て支援金・厚生年金は労使合計の率（本人は半分）、
    /// 雇用保険は本人負担の率。健康保険料率は都道府県（協会けんぽの支部）ごとに異なる。
    /// </summary>
    public class InsuranceRates
    {
        public int FiscalYear { get; set; }
        /// <summary>適用開始日（この日以降に支給する給与から適用。通常は4月）</summary>
        public DateOnly ApplyFrom { get; set; }
        /// <summary>介護保険料率（労使合計）</summary>
        public decimal CareRate { get; set; }
        /// <summary>子ども・子育て支援金率（労使合計。2026年度から）</summary>
        public decimal ChildSupportRate { get; set; }
        /// <summary>厚生年金保険料率（労使合計）</summary>
        public decimal PensionRate { get; set; }
        /// <summary>雇用保険料率（本人負担）</summary>
        public decimal EmploymentRate { get; set; }
        /// <summary>雇用保険料率（事業主負担。参考表示）</summary>
        public decimal EmploymentEmployerRate { get; set; }
        /// <summary>都道府県 → 健康保険料率（労使合計）</summary>
        public Dictionary<string, decimal> HealthRates { get; set; } = [];
    }

    /// <summary>賃金の修正項目</summary>
    public enum WageItem
    {
        Basic,
        Overtime,
        Night,
        NightOvertime,
        Holiday,
        PaidLeave,
        Commute,
    }

    public static class WageItemExtensions
    {
        public static readonly WageItem[] All = Enum.GetValues<WageItem>();

        public static string Label(this WageItem item) => item switch
        {
            WageItem.Basic => "基本給（通常賃金）",
            WageItem.Overtime => "残業手当（普通残）",
            WageItem.Night => "深夜手当（深夜）",
            WageItem.NightOvertime => "深夜残業手当（深夜残）",
            WageItem.Holiday => "休日出勤手当（休出）",
            WageItem.PaidLeave => "有給手当",
            _ => "交通費（非課税）",
        };

        /// <summary>賃金台帳の項目名</summary>
        public static string LedgerLabel(this WageItem item) => item switch
        {
            WageItem.Basic => "基本",
            WageItem.Overtime => "普通残",
            WageItem.Night => "深夜",
            WageItem.NightOvertime => "深夜残",
            WageItem.Holiday => "休出",
            WageItem.PaidLeave => "有給手当",
            _ => "交通費非課税",
        };
    }

    /// <summary>
    /// 賃金の修正記録（本システムで計算した賃金を、項目ごとに手で修正したもの）。
    /// 計算結果は変更せず、修正後の金額・理由・修正者・日時を履歴として残す。
    /// </summary>
    public class WageAdjustment
    {
        public string Id { get; set; } = "";
        /// <summary>就業月（yyyy-MM）</summary>
        public string Month { get; set; } = "";
        public string EmployeeNo { get; set; } = "";
        public string StaffName { get; set; } = "";
        public WageItem Item { get; set; }
        /// <summary>修正時点の計算額</summary>
        public long Calculated { get; set; }
        /// <summary>修正前の金額（前回の修正がある場合はその金額）</summary>
        public long Before { get; set; }
        public long After { get; set; }
        public string Reason { get; set; } = "";
        public string? Evidence { get; set; }
        public string AdjustedBy { get; set; } = "";
        public DateTimeOffset AdjustedAt { get; set; }
        public bool Revoked { get; set; }
        public string? RevokedBy { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
    }
}
