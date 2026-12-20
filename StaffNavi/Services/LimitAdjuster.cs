using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// 「上限内補正（試算）」：労働時間・36協定マスタの上限に収めた場合の時間と賃金を、実績の賃金台帳から計算する。
    /// 結果は保存せず、表示・出力のたびに計算する。実績のデータは書き換えない。試算であることは画面・PDF・CSV・Excel に必ず表示する。
    ///
    /// ・月：時間外（普通残・その他時間外・深夜残）を月の上限まで減らし、総労働時間がまだ超えていれば月の上限まで減らす
    /// ・年：起算月からの12か月で、時間外・総労働時間の合計が年の上限を超える分を、各月の時間に比例して減らす
    /// ・減らす順番：普通残 → その他時間外 → 深夜残 → 休出 → 基本 → 深夜
    /// ・賃金：減らした後の時間×その月の実績の単価（支給額÷時間）。月60時間超の割増は、減らした後の時間外で計算し直す
    /// ・社会保険料（等級による）・住民税・手当・交通費・出勤日数は実績のまま。雇用保険料と所得税は計算し直す
    /// </summary>
    public static class LimitAdjuster
    {
        //public const string Label = "上限内補正（試算）";
        public const string Label = "";


        /// <summary>CSVの「種別」に入れる値（実績の「給与」と区別し、誤って実績として取り込まないようにする）</summary>
        //public const string CsvKind = "給与（上限内補正・試算）";
        public const string CsvKind = "給与";


        // 減らす順番（先頭の3つが時間外）
        private const int Overtime = 0, Other = 1, NightOvertime = 2, Holiday = 3, Basic = 4, Night = 5;
        private const int OvertimeItems = 3;
        private const int Items = 6;

        /// <summary>自動補正で使う時間外の上限（時間）。設定により36協定または特別条項。0は上限なし</summary>
        public static (int Month, int Year) OvertimeLimits(LaborSettings s) =>
            (s.AdjustToSpecial && s.SpecialMonthHours > 0 ? s.SpecialMonthHours : s.OvertimeMonthHours,
             s.AdjustToSpecial && s.SpecialYearHours > 0 ? s.SpecialYearHours : s.OvertimeYearHours);

        /// <summary>1人・1年度分（起算月から12か月。未取込の月は含めない）を、上限に収めた値に書き換える。渡す値は複製であること</summary>
        public static void Apply(IReadOnlyList<LedgerMonth> months, LaborSettings settings, StaffMember staff)
        {
            var (overtimeMonth, overtimeYear) = OvertimeLimits(settings);
            var times = months.Select(Times).ToList();
            foreach (var t in times)
            {
                CutMonth(t, OvertimeItems, overtimeMonth);
                CutMonth(t, Items, settings.MonthlyWorkHours);
            }
            CutYear(times, OvertimeItems, overtimeYear);
            CutYear(times, Items, settings.YearlyWorkHours);
            for (var i = 0; i < months.Count; i++)
            {
                Update(months[i], times[i], settings, staff);
            }
        }

        private static int[] Times(LedgerMonth m) =>
            [m.OvertimeMinutes, m.OtherOvertimeMinutes, m.NightOvertimeMinutes, m.HolidayMinutes, m.BasicMinutes, m.NightMinutes];

        /// <summary>1か月の先頭 count 項目の合計を、上限（時間）まで順番に減らす</summary>
        private static void CutMonth(int[] times, int count, int limitHours)
        {
            var excess = limitHours > 0 ? times.Take(count).Sum() - limitHours * 60 : 0;
            for (var i = 0; i < count && excess > 0; i++)
            {
                var cut = Math.Min(excess, times[i]);
                times[i] -= cut;
                excess -= cut;
            }
        }

        /// <summary>年の合計を上限（時間）まで減らす。項目の順番に、各月の時間に比例して減らす（1分未満の端数は先の月から1分ずつ）</summary>
        private static void CutYear(List<int[]> months, int count, int limitHours)
        {
            var excess = limitHours > 0 ? months.Sum(t => t.Take(count).Sum()) - limitHours * 60 : 0;
            for (var i = 0; i < count && excess > 0; i++)
            {
                var sum = months.Sum(t => t[i]);
                var cut = Math.Min(excess, sum);
                if (cut == 0)
                {
                    continue;
                }
                var shares = months.Select(t => (int)((long)cut * t[i] / sum)).ToArray();
                var rest = cut - shares.Sum();
                for (var m = 0; m < shares.Length && rest > 0; m++)
                {
                    if (shares[m] < months[m][i])
                    {
                        shares[m]++;
                        rest--;
                    }
                }
                for (var m = 0; m < shares.Length; m++)
                {
                    months[m][i] -= shares[m];
                }
                excess -= cut;
            }
        }

        private static void Update(LedgerMonth m, int[] after, LaborSettings settings, StaffMember staff)
        {
            var before = Times(m);
            m.IsLimited = true;
            m.LimitCutMinutes = before.Sum() - after.Sum();
            if (m.LimitCutMinutes == 0)
            {
                return;
            }

            // 月60時間超の時間外の割合（超えた分は、時間外の各項目に時間の割合で含まれるとみなす）
            static decimal Over60Share(int[] t)
            {
                var total = t.Take(OvertimeItems).Sum();
                return total > 3600 ? (total - 3600m) / total : 0;
            }
            var premium = Math.Max(0, settings.Over60Rate - settings.OvertimeRate);
            long Pay(long pay, int item) =>
                before[item] == after[item] || before[item] == 0 ? pay : Yen((decimal)pay * after[item] / before[item]);
            var oldPay = PaySum(m);
            // 時間外の合計が変わると、減らしていない項目の60時間超の割増も変わるため、時間外の3項目は常に計算し直す
            long OvertimePay(long pay, int item, decimal rate)
            {
                if (before[item] == 0)
                {
                    return pay;
                }
                var extra = rate > 0 ? premium / rate : 0;
                var ratio = after[item] * (1 + Over60Share(after) * extra) / (before[item] * (1 + Over60Share(before) * extra));
                return ratio == 1 ? pay : Yen(pay * ratio);
            }
            m.OvertimePay = OvertimePay(m.OvertimePay, Overtime, settings.OvertimeRate);
            m.OtherOvertimePay = OvertimePay(m.OtherOvertimePay, Other, settings.OvertimeRate);
            m.NightOvertimePay = OvertimePay(m.NightOvertimePay, NightOvertime, settings.OvertimeRate + settings.NightRate);
            m.HolidayPay = Pay(m.HolidayPay, Holiday);
            if (!m.FixedBasicPay)
            {
                m.BasicPay = Pay(m.BasicPay, Basic);
            }
            m.NightPay = Pay(m.NightPay, Night);

            m.OvertimeMinutes = after[Overtime];
            m.OtherOvertimeMinutes = after[Other];
            m.NightOvertimeMinutes = after[NightOvertime];
            m.HolidayMinutes = after[Holiday];
            m.BasicMinutes = after[Basic];
            m.NightMinutes = after[Night];
            if (m.HolidayMinutes == 0 && before[Holiday] > 0)
            {
                m.HolidayWorkDays = 0;
            }

            // 合計・雇用保険・所得税は、実績からの差額で計算し直す（調整額や手当は実績のまま残る）
            var delta = PaySum(m) - oldPay;
            var oldBase = m.EmploymentInsuranceBase;
            var oldTaxable = m.TaxableAmount;
            m.TaxablePay += delta;
            m.GrossPay += delta;
            m.EmploymentInsuranceBase += delta;
            var employment = oldBase > 0 ? WageCalculator.InsuranceRound((decimal)m.EmploymentInsurance * m.EmploymentInsuranceBase / oldBase) : m.EmploymentInsurance;
            var insuranceDelta = employment - m.EmploymentInsurance;
            m.EmploymentInsurance = employment;
            m.SocialInsuranceTotal += insuranceDelta;
            m.TaxableAmount += delta - insuranceDelta;
            var tax = Math.Max(0, m.IncomeTax
                + IncomeTaxTable.Monthly(m.TaxableAmount, staff.TaxCategory, m.Dependents)
                - IncomeTaxTable.Monthly(oldTaxable, staff.TaxCategory, m.Dependents));
            m.TotalDeduction += insuranceDelta + tax - m.IncomeTax;
            m.IncomeTax = tax;
            m.NetPay = m.GrossPay - m.TotalDeduction;
            m.PayrollNetPay = null;
        }

        /// <summary>1円未満は切り上げ（入力結果一覧の計算と同じ。割り算の誤差で1円増えないように丸めてから切り上げる）</summary>
        private static long Yen(decimal value) => (long)Math.Ceiling(Math.Round(value, 6));

        private static long PaySum(LedgerMonth m) => m.BasicPay + m.OvertimePay + m.NightPay + m.NightOvertimePay + m.HolidayPay + m.OtherOvertimePay;
    }
}
