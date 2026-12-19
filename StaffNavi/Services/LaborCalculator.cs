using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// 1日分の労働時間。区分はスタッフナビゲーターのタイムシートの時間区分（基本／普通残／深夜／深夜残／休出）に合わせ、互いに重複しない。
    /// </summary>
    public record DayCalc(int WorkMinutes, int BasicMinutes, int OvertimeMinutes, int NightMinutes, int NightOvertimeMinutes, int HolidayMinutes, int PaidLeaveMinutes)
    {
        public static readonly DayCalc Empty = new(0, 0, 0, 0, 0, 0, 0);

        /// <summary>タイムシートの「合計」（労働時間＋有給時間）</summary>
        public int TotalMinutes => WorkMinutes + PaidLeaveMinutes;
    }

    public class MonthSummary
    {
        /// <summary>出勤日数（複数の受注で勤務した日も1日と数える）</summary>
        public int WorkDays { get; set; }
        public int HolidayWorkDays { get; set; }
        public int AbsenceDays { get; set; }
        public decimal PaidLeaveDays { get; set; }
        public int SpecialLeaveDays { get; set; }
        public int Leave2Days { get; set; }
        public int Leave3Days { get; set; }
        public int Leave4Days { get; set; }
        public int WorkMinutes { get; set; }
        /// <summary>基本時間</summary>
        public int BasicMinutes { get; set; }
        /// <summary>普通残時間</summary>
        public int OvertimeMinutes { get; set; }
        /// <summary>深夜時間（所定内の深夜）</summary>
        public int NightMinutes { get; set; }
        /// <summary>深夜残時間（時間外の深夜）</summary>
        public int NightOvertimeMinutes { get; set; }
        /// <summary>休出時間</summary>
        public int HolidayMinutes { get; set; }
        /// <summary>有給時間</summary>
        public int PaidLeaveMinutes { get; set; }
        public int BreakMinutes { get; set; }
        public int WarningCount { get; set; }
        public int CorrectionCount { get; set; }

        public int AttendanceDays => WorkDays + HolidayWorkDays;

        public int TotalMinutes => WorkMinutes + PaidLeaveMinutes;

        /// <summary>時間外労働の合計（普通残＋深夜残）</summary>
        public int TotalOvertimeMinutes => OvertimeMinutes + NightOvertimeMinutes;
    }

    /// <summary>
    /// 労働時間の計算と、給与計算書が未取込の月の賃金の試算
    /// </summary>
    public static class LaborCalculator
    {
        private const int Day = 24 * 60;
        private const int NightStart = 22 * 60;
        private const int NightEnd = 5 * 60;

        /// <summary>
        /// 実際の勤務表（実績）と同じ考え方で時間区分を求める。
        /// 休憩は深夜帯から差し引き（深夜帯がなければ日中から）、始業から数えて受注の所定労働時間を超えた分を普通残・深夜残とする。
        /// 例：所定7時間・22:00-32:00・休憩1:00 → 基本1:00／普通残2:00／深夜6:00（合計9:00）
        /// </summary>
        public static DayCalc Calculate(AttendanceValues? values, WorkOrder order, decimal paidLeaveHoursPerDay = 8)
        {
            var paid = PaidLeaveMinutes(values?.Kind, paidLeaveHoursPerDay);
            if (values == null || !values.Kind.HasTimes() || values.Start == null || values.End == null)
            {
                return DayCalc.Empty with { PaidLeaveMinutes = paid };
            }
            var start = values.Start.Value;
            var end = values.End.Value <= start ? values.End.Value + Day : values.End.Value;
            var minutes = new List<bool>(end - start);
            for (var t = start; t < end; t++)
            {
                minutes.Add(IsNight(t));
            }
            RemoveBreak(minutes, values.BreakMinutes);
            var work = minutes.Count;
            if (values.Kind == DayKind.HolidayWork)
            {
                return new DayCalc(work, 0, 0, 0, 0, work, paid);
            }
            var standard = Math.Max(0, order.StandardMinutes - paid);
            int basic = 0, overtime = 0, night = 0, nightOvertime = 0;
            for (var i = 0; i < minutes.Count; i++)
            {
                var over = i >= standard;
                if (minutes[i])
                {
                    if (over) nightOvertime++; else night++;
                }
                else
                {
                    if (over) overtime++; else basic++;
                }
            }
            return new DayCalc(work, basic, overtime, night, nightOvertime, 0, paid);
        }

        public static int PaidLeaveMinutes(DayKind? kind, decimal hoursPerDay) => kind switch
        {
            DayKind.PaidLeave => (int)(hoursPerDay * 60),
            DayKind.HalfPaidLeave => (int)(hoursPerDay * 30),
            _ => 0,
        };

        public static List<string> Validate(AttendanceValues? values, DayCalc calc)
        {
            var warnings = new List<string>();
            if (values == null || !values.Kind.HasTimes())
            {
                return warnings;
            }
            if (values.Start == null || values.End == null)
            {
                if (values.Kind.RequiresTimes() || values.Start != null || values.End != null)
                {
                    warnings.Add(values.Start == null && values.End == null ? "始業・終業が未入力です（打刻漏れ）" :
                        values.Start == null ? "始業が未入力です（打刻漏れ）" : "終業が未入力です（打刻漏れ）");
                }
                return warnings;
            }
            if (calc.WorkMinutes > 480 && values.BreakMinutes < 60)
            {
                warnings.Add("休憩時間不足（8時間超の勤務は60分以上）");
            }
            else if (calc.WorkMinutes > 360 && values.BreakMinutes < 45)
            {
                warnings.Add("休憩時間不足（6時間超の勤務は45分以上）");
            }
            if (calc.WorkMinutes > 720)
            {
                warnings.Add("長時間勤務（1日12時間超）");
            }
            return warnings;
        }

        /// <summary>
        /// 本システムでの賃金台帳の計算。支給額は勤務表（補正後）から計算した賃金（手で修正した項目は修正後の額）、
        /// 社会保険料は等級の標準報酬月額×マスタの保険料率（健康保険は都道府県別・支給日の年度）で求める。
        /// 支給月の月別社会保険料一覧（スタッフナビゲーター）を取り込んでいる場合は、社会保険料はその金額（実際に控除した額）を使う（useImportedInsurance = false でマスタの計算額）。
        /// </summary>
        public static LedgerMonth Estimate(StaffMonth staffMonth, MonthView view, bool useImportedInsurance = true)
        {
            var staff = staffMonth.Staff;
            var settings = view.Settings;
            var wages = staffMonth.Wages;
            var ledger = LedgerMonth.FromSummary(staff, staffMonth.Summary, view.PayDate, view.FirstDay, view.LastDay);
            ledger.IsEstimate = true;
            ledger.AdjustmentCount = wages.Adjustments.Count;
            // 時間は計算単位で端数処理した値（賃金の計算に使った時間）
            ledger.BasicMinutes = wages.Minutes(l => l.BasicMinutes);
            ledger.OvertimeMinutes = wages.Minutes(l => l.OvertimeMinutes);
            ledger.NightMinutes = wages.Minutes(l => l.NightMinutes);
            ledger.NightOvertimeMinutes = wages.Minutes(l => l.NightOvertimeMinutes);
            ledger.HolidayMinutes = wages.Minutes(l => l.HolidayMinutes);
            ledger.ActualWorkTime = staffMonth.Summary.WorkMinutes;
            ledger.ActualOvertime = staffMonth.Summary.TotalOvertimeMinutes;
            ledger.BasicPay = wages.Final(WageItem.Basic);
            ledger.OvertimePay = wages.Final(WageItem.Overtime);
            ledger.NightPay = wages.Final(WageItem.Night);
            ledger.NightOvertimePay = wages.Final(WageItem.NightOvertime);
            ledger.HolidayPay = wages.Final(WageItem.Holiday);
            ledger.PaidLeavePay = wages.Final(WageItem.PaidLeave);
            ledger.CommuteNonTaxable = wages.Final(WageItem.Commute);
            ledger.TaxablePay = ledger.BasicPay + ledger.OvertimePay + ledger.NightPay + ledger.NightOvertimePay + ledger.HolidayPay + ledger.PaidLeavePay;
            ledger.NonTaxablePay = ledger.CommuteNonTaxable;
            ledger.GrossPay = ledger.TaxablePay + ledger.NonTaxablePay;
            if (ledger.GrossPay == 0)
            {
                return ledger;
            }
            ledger.EmploymentInsuranceBase = ledger.GrossPay;
            // 健康保険料率の都道府県は「計算に使う都道府県」の設定（県別＝その月の主な就業先／エリア別＝スタッフの支部をエリア設定で読み替え）に従う
            var mainWorkplace = wages.Lines.Where(l => !string.IsNullOrEmpty(l.Prefecture)).OrderByDescending(l => l.Sheet.Summary.WorkMinutes).FirstOrDefault()?.Prefecture;
            MasterInsurance(ledger, staff, settings, view.Masters, view.PayDate, mainWorkplace);
            if (useImportedInsurance && view.Insurance?.GetValueOrDefault(staff.EmployeeNo) is { } imported)
            {
                ledger.CalculatedInsuranceTotal = ledger.HealthInsurance + ledger.CareInsurance + ledger.ChildSupport + ledger.Pension + ledger.EmploymentInsurance;
                // 月別社会保険料一覧の健康保険は子ども・子育て支援金を含む（先方回答 2026/12/10）。内訳として支援金を分けて持つ（台帳・CSVでは健康保険に合算して表示）
                ledger.ChildSupport = Math.Min(ledger.ChildSupport, imported.Health);
                ledger.HealthInsurance = imported.Health - ledger.ChildSupport;
                ledger.CareInsurance = imported.Care;
                ledger.Pension = imported.Pension;
                ledger.PensionFund = imported.PensionFund;
                ledger.EmploymentInsurance = imported.Employment;
                ledger.InsuranceSource = "月別社会保険料一覧";
            }
            ledger.ResidentTax = staff.ResidentTax;
            FinishDeductions(ledger, staff);
            return ledger;
        }

        /// <summary>
        /// 社会保険料をマスタで計算する。健康保険・介護保険・厚生年金は等級の標準報酬月額×料率（健康保険は「計算に使う都道府県」の料率・支給日の年度）、
        /// 雇用保険は雇用保険対象額（ledger.EmploymentInsuranceBase）×料率。端数は50銭以下切り捨て・50銭超切り上げ
        /// </summary>
        public static void MasterInsurance(LedgerMonth ledger, StaffMember staff, LaborSettings settings, MasterSet masters, DateOnly payDate, string? mainWorkplace)
        {
            var rates = masters.RatesFor(payDate);
            var (healthPrefecture, healthLabel) = masters.HealthPrefecture(settings, staff, mainWorkplace);
            ledger.InsurancePrefecture = healthLabel;
            ledger.InsuranceYear = rates?.FiscalYear;
            if (rates == null)
            {
                return;
            }
            if (staff.HealthInsured)
            {
                decimal standard = StandardRemuneration.Health(staff.HealthGrade);
                // 子ども・子育て支援金は健康保険料に合算して控除する（先方回答 2026/12/10）。合算した額で端数処理し、内訳として支援金を分ける
                var healthRate = rates.HealthRates.GetValueOrDefault(healthPrefecture);
                var childRate = masters.ChildSupportRateFor(payDate);
                ledger.ChildSupport = WageCalculator.InsuranceRound(standard * childRate / 2);
                ledger.HealthInsurance = WageCalculator.InsuranceRound(standard * (healthRate + childRate) / 2) - ledger.ChildSupport;
                // 介護保険は「健康保険（支援金含む）＋介護保険」を合算した額で端数処理し、健康保険分を引いた残り（スタッフナビゲーターと同じ。2026/12/16 確認）
                ledger.CareInsurance = staff.CareInsured && CareAge(staff, payDate)
                    ? WageCalculator.InsuranceRound(standard * (healthRate + childRate + rates.CareRate) / 2) - WageCalculator.InsuranceRound(standard * (healthRate + childRate) / 2)
                    : 0;
            }
            if (staff.PensionInsured)
            {
                ledger.Pension = WageCalculator.InsuranceRound(StandardRemuneration.Pension(staff.PensionGrade) * rates.PensionRate / 2);
            }
            ledger.EmploymentInsurance = staff.EmploymentInsured ? WageCalculator.InsuranceRound(ledger.EmploymentInsuranceBase * rates.EmploymentRate) : 0;
        }

        /// <summary>
        /// 介護保険料を控除する年齢か。40歳到達月から65歳到達月の前月までが対象（到達日＝誕生日の前日）。
        /// 保険料は前月分を翌月の給与で控除するため、支給月の前月で判定する。
        /// スタッフ全データの「介護保険」が「対象」でも、65歳以上はスタッフナビゲーターでも控除していない（2026/12/16 確認）。生年月日がなければ判定しない
        /// </summary>
        public static bool CareAge(StaffMember staff, DateOnly payDate)
        {
            if (staff.BirthDate is not { } birth)
            {
                return true;
            }
            var month = new DateOnly(payDate.Year, payDate.Month, 1).AddMonths(-1);
            static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);
            var reach40 = MonthOf(birth.AddYears(40).AddDays(-1));
            var reach65 = MonthOf(birth.AddYears(65).AddDays(-1));
            return reach40 <= month && month < reach65;
        }

        /// <summary>
        /// 社保合計・課税対象額・所得税（源泉徴収税額表の月額表）・総控除額・差引支給額を求める。
        /// 社会保険料・住民税・控除（ledger.OtherDeduction）は先に入れておく。incomeTaxAdjustment は入力結果一覧の「所得税調整」
        /// </summary>
        public static void FinishDeductions(LedgerMonth ledger, StaffMember staff, long incomeTaxAdjustment = 0)
        {
            ledger.SocialInsuranceTotal = ledger.HealthInsurance + ledger.CareInsurance + ledger.ChildSupport + ledger.Pension + ledger.PensionFund + ledger.EmploymentInsurance;
            ledger.TaxableAmount = ledger.TaxablePay - ledger.SocialInsuranceTotal;
            ledger.Dependents = staff.Dependents;
            ledger.IncomeTax = IncomeTaxTable.Monthly(ledger.TaxableAmount, staff.TaxCategory, staff.Dependents) + incomeTaxAdjustment;
            ledger.TotalDeduction = ledger.SocialInsuranceTotal + ledger.IncomeTax + ledger.YearEndAdjustment + ledger.ResidentTax + ledger.OtherDeduction;
            ledger.NetPay = ledger.GrossPay - ledger.TotalDeduction;
        }

        /// <summary>1日分の支給見込額（交通費を除く）。前払い可能額の計算に使う。単価の掛け方は試算（Estimate）と同じ</summary>
        public static long DayPay(DayCalc c, decimal wage, LaborSettings settings) => Floor(
            c.BasicMinutes / 60m * wage
            + c.OvertimeMinutes / 60m * wage * settings.OvertimeRate
            + c.NightMinutes / 60m * wage * (1 + settings.NightRate)
            + c.NightOvertimeMinutes / 60m * wage * (settings.OvertimeRate + settings.NightRate)
            + c.HolidayMinutes / 60m * wage * settings.HolidayRate
            + c.PaidLeaveMinutes / 60m * wage);

        private static bool IsNight(int minute)
        {
            var t = minute % Day;
            return t >= NightStart || t < NightEnd;
        }

        /// <summary>休憩分を深夜帯の最初から差し引く（深夜帯が休憩より短い場合は勤務の中間から差し引く）</summary>
        private static void RemoveBreak(List<bool> minutes, int breakMinutes)
        {
            var remaining = Math.Min(Math.Max(0, breakMinutes), minutes.Count);
            if (remaining == 0)
            {
                return;
            }
            if (minutes.Count(m => m) >= remaining)
            {
                var first = minutes.IndexOf(true);
                for (var i = first; i < minutes.Count && remaining > 0;)
                {
                    if (minutes[i])
                    {
                        minutes.RemoveAt(i);
                        remaining--;
                    }
                    else
                    {
                        i++;
                    }
                }
                return;
            }
            var middle = Math.Max(0, (minutes.Count - remaining) / 2);
            minutes.RemoveRange(middle, remaining);
        }

        public static long Floor(decimal value) => (long)Math.Floor(value);

        public static long Round(decimal value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    /// <summary>標準報酬月額（健康保険は1～50等級、厚生年金は1～32等級）</summary>
    public static class StandardRemuneration
    {
        private static readonly int[] HealthTable =
        [
            58_000, 68_000, 78_000, 88_000, 98_000, 104_000, 110_000, 118_000, 126_000, 134_000,
            142_000, 150_000, 160_000, 170_000, 180_000, 190_000, 200_000, 220_000, 240_000, 260_000,
            280_000, 300_000, 320_000, 340_000, 360_000, 380_000, 410_000, 440_000, 470_000, 500_000,
            530_000, 560_000, 590_000, 620_000, 650_000, 680_000, 710_000, 750_000, 790_000, 830_000,
            880_000, 930_000, 980_000, 1_030_000, 1_090_000, 1_150_000, 1_210_000, 1_270_000, 1_330_000, 1_390_000,
        ];

        public static int Health(int grade) => HealthTable[Math.Clamp(grade, 1, 50) - 1];

        /// <summary>厚生年金の等級 n は健康保険の等級 n+3 と同じ金額（上限は32等級 650,000円）</summary>
        public static int Pension(int grade) => HealthTable[Math.Clamp(grade, 1, 32) + 2];

        /// <summary>報酬月額に対応する健康保険の等級（試算データ作成用）</summary>
        public static int HealthGradeFor(long monthly)
        {
            for (var i = 0; i < HealthTable.Length - 1; i++)
            {
                if (monthly < (HealthTable[i] + HealthTable[i + 1]) / 2)
                {
                    return i + 1;
                }
            }
            return 50;
        }

        public static int PensionGradeFor(int healthGrade) => Math.Clamp(healthGrade - 3, 1, 32);
    }
}
