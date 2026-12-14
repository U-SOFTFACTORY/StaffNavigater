using System.Text.Json.Serialization;

namespace StaffNavi.Models
{
    /// <summary>時間の端数処理（計算単位と処理方法）</summary>
    public record TimeRounding(int Unit, RoundingMode Mode)
    {
        public static readonly TimeRounding None = new(1, RoundingMode.Floor);

        public string Label => Unit <= 1 ? "1分単位" : $"{Unit}分単位・{Mode.Label()}";
    }

    /// <summary>
    /// スタッフナビゲーターの「入力結果一覧CSV」（給与管理｜入力結果一覧CSV出力、マニュアルP619～624）の1行。
    /// 受注引当（スタッフ×受注）ごとの、給与計算に使われた単価・時間の端数処理などの計算条件。
    /// 本システムはこの条件で賃金を計算する（スタッフナビゲーターと同じ条件になり、設定を二重に持たない）。
    /// </summary>
    public class PayCondition
    {
        public int LineNo { get; set; }
        /// <summary>締日（給与締日）</summary>
        public DateOnly CloseDate { get; set; }
        public string EmployeeNo { get; set; } = "";
        public string StaffName { get; set; } = "";
        public string OrderNo { get; set; } = "";
        public string OrderName { get; set; } = "";

        /// <summary>単価（円／時間）。スタッフナビゲーターでは基本単価×時間外単価の掛率で求めた金額（割増後の単価）</summary>
        public decimal? Basic { get; set; }
        public decimal? Overtime { get; set; }
        public decimal? Night { get; set; }
        public decimal? NightOvertime { get; set; }
        public decimal? Holiday { get; set; }
        /// <summary>単価－有給手当（時）</summary>
        public decimal? PaidLeaveHourly { get; set; }
        /// <summary>割増基礎単価</summary>
        public decimal? PremiumBase { get; set; }
        /// <summary>月60時間を超えた時間外に上乗せする単価（円／時間）</summary>
        public decimal? Over60 { get; set; }

        /// <summary>時間の端数処理（基本・深夜）。「合計時間端数設定（基本）」、なければ「単位時間端数」</summary>
        public TimeRounding? BasicRounding { get; set; }
        /// <summary>時間の端数処理（普通残・深夜残・休出）。「合計時間端数設定（残業）」、なければ「単位時間端数（残業）」</summary>
        public TimeRounding? OvertimeRounding { get; set; }
        /// <summary>金額（時間×単価）の1円未満の端数処理。「合計計算端数設定」</summary>
        public RoundingMode? AmountRounding { get; set; }

        /// <summary>CSVの値（画面表示・確認用。項目名→値）</summary>
        public Dictionary<string, string> Values { get; set; } = [];

        /// <summary>
        /// 時間の端数処理を1日ごとに行うか（「合計計算端数設定」が「日毎処理」なら true、「合計」なら false、項目がなければ null）。
        /// CSVの値から求める（DB の列を増やさないため）
        /// </summary>
        [JsonIgnore]
        public bool? RoundDaily => Values.TryGetValue("合計計算端数設定", out var text) ? ParseRoundDaily(text) : null;

        /// <summary>「日毎処理」→ true、「合計」「月」→ false、それ以外（「切り捨て」など）→ null</summary>
        public static bool? ParseRoundDaily(string text) =>
            text.Contains("日毎") || text.Contains("日ごと") || text.Contains("毎日") ? true
            : text.Contains("合計") || text.Contains("月") ? false
            : null;

        [JsonIgnore]
        public (string EmployeeNo, string OrderNo) Key => (EmployeeNo, OrderNo);
    }

    /// <summary>
    /// スタッフナビゲーターの「月別社会保険料一覧CSV」（給与管理｜月別社会保険料一覧、マニュアルP586～587）の1行。
    /// スタッフナビゲーターが実際に控除した社会保険料（本人負担・事業主負担）。
    /// </summary>
    public class InsuranceRecord
    {
        public int LineNo { get; set; }
        public string EmployeeNo { get; set; } = "";
        public string Name { get; set; } = "";
        public string TaxCategory { get; set; } = "";

        public long Health { get; set; }
        public long Care { get; set; }
        public long Pension { get; set; }
        public long PensionFund { get; set; }
        public long Employment { get; set; }
        public long Total { get; set; }

        public long EmployerHealth { get; set; }
        public long EmployerCare { get; set; }
        public long EmployerPension { get; set; }
        public long EmployerPensionFund { get; set; }
        public long EmployerChildAllowance { get; set; }
        public long EmployerEmployment { get; set; }
        public long EmployerAccident { get; set; }
        public long EmployerTotal { get; set; }
    }
}
