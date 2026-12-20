using System.Globalization;
using System.Text.RegularExpressions;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// 入力結果一覧CSV（スタッフナビゲーター）から、本システムで賃金台帳の1か月分を計算する。
    /// 入力結果一覧は1行＝スタッフ×受注の月合計（日数・時間・単価・手当・控除）。行ごとに支給額を計算し、スタッフごとに合算したうえで、
    /// 社会保険料（マスタ）・所得税（源泉徴収税額表の月額表）・住民税・控除を差し引く。
    ///
    /// 行ごとの計算式は、2026年8月締めの入力結果一覧（4,080行）で、スタッフナビゲーターの「計算結果－○○」とすべて一致することを確認した（2026/12/16）：
    ///   ・時給：時間×単価（基本・普通残・深夜・深夜残・休出・時間外1～4）。1円未満は切り上げ
    ///   ・月給：基本＝単価－基本（月額）。残業などは時給と同じ
    ///   ・月60時間超：「60H超過－○○」の時間×「時間外労働60h～－単価」を上乗せ（1円未満切り上げ）
    ///   ・交通費：「単価－交通費1」の日額×「交通費調整－日額日数」＋「交通費調整－非課税」
    ///   ・課税手当・非課税手当・控除：金額のまま
    /// 有給手当・遅早控除・欠勤控除・休暇手当・休暇控除は、受領データでは金額がなく式を確かめられないため、スタッフナビゲーターの計算結果の値を使う。
    /// </summary>
    public static class ConditionLedger
    {
        private static readonly string[] TimeItems = ["基本", "普通残", "深夜", "深夜残", "休出", "時間外1", "時間外2", "時間外3", "時間外4"];

        /// <summary>1行（スタッフ×受注）の計算結果</summary>
        public class RowResult
        {
            public PayCondition Condition { get; init; } = new();
            /// <summary>項目名（基本・普通残…・交通費・課税手当1…・控除1…）→ 本システムの計算額</summary>
            public Dictionary<string, long> Amounts { get; } = [];
            /// <summary>スタッフナビゲーターの計算結果と違う項目（項目名・本システム・スタッフナビゲーター）</summary>
            public List<(string Item, long Calculated, long Sn)> Differences { get; } = [];
            public long Gross { get; set; }
            public long Deduction { get; set; }
        }

        /// <summary>入力結果一覧の項目の値（項目名は取込時と同じ正規化で探す）</summary>
        public static string Get(PayCondition c, string name) => c.Values.GetValueOrDefault(CsvImportService.SnKey(name)) ?? "";

        private static decimal Number(PayCondition c, string name) =>
            decimal.TryParse(Get(c, name).Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;

        private static long Yen(PayCondition c, string name) => (long)Number(c, name);

        /// <summary>「hh:mm」（100時間以上もある）を分にする</summary>
        private static int Minutes(PayCondition c, string name)
        {
            var parts = Get(c, name).Split(':');
            return parts.Length == 2 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) ? h * 60 + m : 0;
        }

        /// <summary>1行分の総労働時間と時間外労働（分）。Build の時間の項目と同じ列を使う（有給・遅早は含めない）</summary>
        public static (int Work, int Overtime) WorkTime(PayCondition c)
        {
            var other = Minutes(c, "時間－時間外1") + Minutes(c, "時間－時間外2") + Minutes(c, "時間－時間外3") + Minutes(c, "時間－時間外4");
            var overtime = Minutes(c, "時間－普通残") + Minutes(c, "時間－深夜残") + other;
            return (Minutes(c, "時間－基本") + Minutes(c, "時間－深夜") + Minutes(c, "時間－休出") + overtime, overtime);
        }

        private static long Ceiling(decimal value) => (long)Math.Ceiling(value);

        /// <summary>「単価－交通費1」（例：「用具,マイカー,,往復 9km,日額 300円,」）の日額</summary>
        public static decimal CommuteDaily(PayCondition c)
        {
            var m = Regex.Match(Get(c, "単価－交通費1"), "日額\\s*([0-9,]+)円");
            return m.Success ? decimal.Parse(m.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture) : 0;
        }

        /// <summary>1行分の支給額・控除額を計算し、スタッフナビゲーターの計算結果と比べる</summary>
        public static RowResult CalculateRow(PayCondition c)
        {
            var result = new RowResult { Condition = c };
            var monthly = Get(c, "形態") == "月給";
            var over60Price = Number(c, "時間外労働60h～－単価");
            foreach (var item in TimeItems)
            {
                var price = Number(c, "単価－" + item);
                long amount = monthly && item == "基本" ? (long)price : Ceiling(Minutes(c, "時間－" + item) * price / 60m);
                var over60 = Minutes(c, "60H超過－" + item);
                if (over60 > 0)
                {
                    amount += Ceiling(over60 * over60Price / 60m);
                }
                result.Amounts[item] = amount;
            }
            result.Amounts["交通費"] = (long)(CommuteDaily(c) * Number(c, "交通費調整－日額日数")) + Yen(c, "交通費調整－非課税");
            for (var i = 1; i <= 10; i++)
            {
                result.Amounts[$"課税手当{i}"] = Yen(c, $"課税手当{i}－金額");
                result.Amounts[$"控除{i}"] = Yen(c, $"控除{i}－金額");
            }
            for (var i = 1; i <= 5; i++)
            {
                result.Amounts[$"非課税手当{i}"] = Yen(c, $"非課税手当{i}－金額");
            }
            // 式を確かめられない項目は計算結果の値
            foreach (var item in new[] { "有給手当", "有給手当(時)", "遅早控除", "欠勤控除", "休暇手当", "休暇控除" })
            {
                result.Amounts[item] = Yen(c, "計算結果－" + item);
            }
            foreach (var (item, amount) in result.Amounts)
            {
                var snText = Get(c, "計算結果－" + item);
                if (snText != "" && Yen(c, "計算結果－" + item) is var sn && sn != amount)
                {
                    result.Differences.Add((item, amount, sn));
                }
            }
            long A(string item) => result.Amounts.GetValueOrDefault(item);
            result.Gross = TimeItems.Sum(A) + A("有給手当") + A("有給手当(時)") + A("休暇手当") + A("交通費")
                + Enumerable.Range(1, 10).Sum(i => A($"課税手当{i}")) + Enumerable.Range(1, 5).Sum(i => A($"非課税手当{i}"))
                - A("遅早控除") - A("欠勤控除") - A("休暇控除") + Yen(c, "交通費調整－課税");
            result.Deduction = Enumerable.Range(1, 10).Sum(i => A($"控除{i}"));
            return result;
        }

        /// <summary>
        /// スタッフ1人・1か月分（同じ締日の全受注の行）の賃金台帳。staff はスタッフ情報（社会保険の等級・税区分・扶養人数）。
        /// 社会保険料はマスタで計算し、入力結果一覧の「○○保険料調整」「所得税調整」を加える。住民税は入力結果一覧の「住民税」
        /// </summary>
        public static LedgerMonth Build(StaffMember staff, IReadOnlyList<PayCondition> rows, LaborSettings settings, MasterSet masters, string source,
            IReadOnlyDictionary<string, string?>? orderPrefectures = null)
        {
            var results = rows.Select(CalculateRow).ToList();
            var first = rows[0];
            var close = first.CloseDate;
            var payDate = DateOnly.TryParse(Get(first, "給与支払日"), CultureInfo.GetCultureInfo("ja-JP"), out var p) ? p : close.AddMonths(1);
            var ledger = new LedgerMonth
            {
                EmployeeNo = staff.EmployeeNo,
                Name = staff.Name != "" ? staff.Name : first.StaffName,
                Gender = staff.Gender,
                Category = staff.Category,
                PayDate = payDate,
                // 対象期間：締日の前回締日の翌日から（月末締めなら月初から）
                PeriodStart = close.Day == DateTime.DaysInMonth(close.Year, close.Month) ? new DateOnly(close.Year, close.Month, 1) : close.AddMonths(-1).AddDays(1),
                PeriodEnd = close,
                IsEstimate = true,
                Source = source,
                FixedBasicPay = rows.All(c => Get(c, "形態") == "月給"),
                ConditionDifferenceCount = results.Sum(r => r.Differences.Count),
            };
            decimal Days(string name) => rows.Sum(c => Number(c, name));
            int Mins(string name) => rows.Sum(c => Minutes(c, name));
            long Sum(string item) => results.Sum(r => r.Amounts.GetValueOrDefault(item));

            ledger.WorkDays = Days("日数－出勤");
            ledger.AbsenceDays = Days("日数－欠勤");
            ledger.HolidayWorkDays = Days("日数－休出");
            ledger.LateEarlyDays = Days("日数－遅早");
            ledger.PaidLeaveDays = Days("日数－有給");
            ledger.SpecialLeaveDays = Days("日数－特別休暇");
            ledger.Leave2Days = Days("日数－休暇２");
            ledger.Leave3Days = Days("日数－休暇３");
            ledger.Leave4Days = Days("日数－休暇４");
            ledger.BasicMinutes = Mins("時間－基本");
            ledger.OvertimeMinutes = Mins("時間－普通残");
            ledger.NightMinutes = Mins("時間－深夜");
            ledger.NightOvertimeMinutes = Mins("時間－深夜残");
            ledger.HolidayMinutes = Mins("時間－休出");
            ledger.OtherOvertimeMinutes = Mins("時間－時間外1") + Mins("時間－時間外2") + Mins("時間－時間外3") + Mins("時間－時間外4");
            ledger.PaidLeaveMinutes = Mins("時間－有給");
            ledger.LateEarlyMinutes = Mins("時間－遅早");

            ledger.BasicPay = Sum("基本");
            ledger.OvertimePay = Sum("普通残");
            ledger.NightPay = Sum("深夜");
            ledger.NightOvertimePay = Sum("深夜残");
            ledger.HolidayPay = Sum("休出");
            ledger.OtherOvertimePay = Sum("時間外1") + Sum("時間外2") + Sum("時間外3") + Sum("時間外4");
            ledger.PaidLeavePay = Sum("有給手当") + Sum("有給手当(時)");
            ledger.CommuteNonTaxable = Sum("交通費");
            ledger.CommuteTaxable = rows.Sum(c => Yen(c, "交通費調整－課税"));
            // 賃金台帳CSVと同じく、控除の項目はマイナスで持つ
            ledger.LateEarlyDeduction = -Sum("遅早控除");
            ledger.AbsenceDeduction = -Sum("欠勤控除");
            ledger.LeavePay = Sum("休暇手当");
            ledger.LeaveDeduction = -Sum("休暇控除");
            ledger.OtherTaxable = Enumerable.Range(1, 10).Sum(i => Sum($"課税手当{i}"));
            ledger.OtherNonTaxable = Enumerable.Range(1, 5).Sum(i => Sum($"非課税手当{i}"));
            // 合計は先方Excel（印刷用）の式と同じ（SnLedgerFormat と同じ考え方）
            ledger.TaxablePay = ledger.BasicPay + ledger.OvertimePay + ledger.NightPay + ledger.NightOvertimePay + ledger.HolidayPay + ledger.OtherOvertimePay
                + ledger.PaidLeavePay + ledger.CommuteTaxable + ledger.LateEarlyDeduction + ledger.AbsenceDeduction + ledger.LeavePay + ledger.LeaveDeduction + ledger.OtherTaxable;
            ledger.NonTaxablePay = ledger.CommuteNonTaxable + ledger.OtherNonTaxable;
            ledger.GrossPay = ledger.TaxablePay + ledger.NonTaxablePay;
            ledger.EmploymentInsuranceBase = ledger.TaxablePay + ledger.CommuteNonTaxable;
            ledger.OtherDeduction = Enumerable.Range(1, 10).Sum(i => Sum($"控除{i}"));
            ledger.ResidentTax = rows.Sum(c => Yen(c, "住民税"));

            if (ledger.GrossPay != 0)
            {
                // 健康保険料率の都道府県（県別の場合）は、いちばん長く働いた受注の就業先。入力結果一覧には都道府県がないため、受注マスタから求める（なければスタッフの支部）
                var main = rows.OrderByDescending(c => TimeItems.Sum(t => Minutes(c, "時間－" + t))).Select(c => orderPrefectures?.GetValueOrDefault(c.OrderNo)).FirstOrDefault(x => !string.IsNullOrEmpty(x));
                LaborCalculator.MasterInsurance(ledger, staff, settings, masters, payDate, main);
                ledger.HealthInsurance += rows.Sum(c => Yen(c, "健康保険料調整"));
                ledger.CareInsurance += rows.Sum(c => Yen(c, "介護保険料調整"));
                ledger.Pension += rows.Sum(c => Yen(c, "厚生年金保険料調整"));
                ledger.PensionFund += rows.Sum(c => Yen(c, "厚生年金基金保険料調整"));
                ledger.EmploymentInsurance += rows.Sum(c => Yen(c, "雇用保険料調整"));
            }
            LaborCalculator.FinishDeductions(ledger, staff, rows.Sum(c => Yen(c, "所得税調整")));
            return ledger;
        }
    }
}
