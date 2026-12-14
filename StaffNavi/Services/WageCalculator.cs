using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>受注（勤務表1枚）ごとの賃金の計算結果</summary>
    public class WageLine
    {
        public OrderSheet Sheet { get; set; } = new();
        /// <summary>基本の単価（最低賃金の判定に使う）</summary>
        public int HourlyWage { get; set; }
        public string? Prefecture { get; set; }
        /// <summary>最低賃金の判定に使った都道府県（設定により就業先の都道府県、またはスタッフの支部）</summary>
        public string? MinimumWagePrefecture { get; set; }
        /// <summary>この月の勤務日に適用される最低賃金のうち最も高いもの</summary>
        public MinimumWage? MinimumWage { get; set; }
        public bool BelowMinimum => MinimumWage != null && HourlyWage < MinimumWage.Amount;

        /// <summary>スタッフナビゲーターの入力結果一覧から取り込んだ計算条件（null の場合は本システムの計算設定で計算）</summary>
        public PayCondition? Condition { get; set; }

        /// <summary>時間区分ごとの単価（円／時間。割増後）</summary>
        public decimal BasicPrice { get; set; }
        public decimal OvertimePrice { get; set; }
        public decimal NightPrice { get; set; }
        public decimal NightOvertimePrice { get; set; }
        public decimal HolidayPrice { get; set; }
        public decimal PaidLeavePrice { get; set; }
        /// <summary>月60時間を超えた時間外に上乗せする単価</summary>
        public decimal Over60Price { get; set; }

        /// <summary>時間の端数処理（基本・深夜／普通残・深夜残・休出）</summary>
        public TimeRounding BasicRounding { get; set; } = TimeRounding.None;
        public TimeRounding OvertimeRounding { get; set; } = TimeRounding.None;
        /// <summary>端数処理を1日ごとに行うか（本システムの計算設定で「1日ごと」の場合）</summary>
        public bool RoundDaily { get; set; }
        public RoundingMode AmountRounding { get; set; } = RoundingMode.Floor;

        /// <summary>計算単位で端数処理した時間（分）</summary>
        public int BasicMinutes { get; set; }
        public int OvertimeMinutes { get; set; }
        public int NightMinutes { get; set; }
        public int NightOvertimeMinutes { get; set; }
        public int HolidayMinutes { get; set; }
        public int PaidLeaveMinutes { get; set; }
        /// <summary>月60時間を超えた時間外のうち、この受注に割り当てた分</summary>
        public int Over60Minutes { get; set; }

        public long BasicPay { get; set; }
        public long OvertimePay { get; set; }
        public long NightPay { get; set; }
        public long NightOvertimePay { get; set; }
        public long HolidayPay { get; set; }
        public long PaidLeavePay { get; set; }
        public long CommutePay { get; set; }

        public long Total => BasicPay + OvertimePay + NightPay + NightOvertimePay + HolidayPay + PaidLeavePay + CommutePay;

        /// <summary>計算条件の出所</summary>
        public string RuleLabel => Condition != null ? "スタッフナビゲーター（入力結果一覧）" : "本システムの計算設定";
    }

    /// <summary>スタッフ1か月分の賃金（計算額と、修正を反映した額）</summary>
    public class WageResult
    {
        public List<WageLine> Lines { get; set; } = [];
        public Dictionary<WageItem, long> Calculated { get; set; } = [];
        /// <summary>項目ごとの有効な修正（最新のもの）</summary>
        public Dictionary<WageItem, WageAdjustment> Adjustments { get; set; } = [];
        /// <summary>この月の修正履歴（取消を含む）</summary>
        public List<WageAdjustment> History { get; set; } = [];
        public int Over60Minutes { get; set; }

        public long Final(WageItem item) => Adjustments.TryGetValue(item, out var a) ? a.After : Calculated.GetValueOrDefault(item);

        public bool IsAdjusted(WageItem item) => Adjustments.ContainsKey(item);

        public long CalculatedTotal => Calculated.Values.Sum();

        public long FinalTotal => WageItemExtensions.All.Sum(Final);

        public int Minutes(Func<WageLine, int> selector) => Lines.Sum(selector);

        /// <summary>すべての受注がスタッフナビゲーターの計算条件で計算されているか</summary>
        public bool AllFromConditions => Lines.Count > 0 && Lines.All(l => l.Condition != null);
    }

    /// <summary>
    /// 賃金の計算。受注ごとの単価×時間区分ごとの時間で求める。
    /// スタッフナビゲーターの入力結果一覧CSVを取り込んでいる場合は、その単価（割増後）・時間の端数処理・金額の端数処理を使い、
    /// ない場合は受注の支払単価×設定の支給率（割増率）・設定の計算単位で計算する。月60時間を超える時間外は割増を上乗せする。
    /// </summary>
    public static class WageCalculator
    {
        public static WageResult Calculate(StaffMonth staffMonth, LaborSettings settings, MasterSet masters, IEnumerable<WageAdjustment> adjustments,
            IReadOnlyDictionary<(string EmployeeNo, string OrderNo), PayCondition>? conditions = null)
        {
            var result = new WageResult();
            foreach (var sheet in staffMonth.Sheets)
            {
                var order = sheet.Order;
                var line = new WageLine
                {
                    Sheet = sheet,
                    Prefecture = order.Prefecture,
                    MinimumWagePrefecture = masters.MinimumWagePrefecture(settings, order.Prefecture, staffMonth.Staff),
                };
                SetRule(line, order, settings, conditions?.GetValueOrDefault((staffMonth.Staff.EmployeeNo, order.OrderNo)));
                var workDays = sheet.Days.Where(d => d.Calc.WorkMinutes > 0 || d.Calc.PaidLeaveMinutes > 0).Select(d => d.Date).ToList();
                if (workDays.Count > 0)
                {
                    line.MinimumWage = workDays.Select(d => masters.MinimumWageFor(line.MinimumWagePrefecture, d)).Where(w => w != null).MaxBy(w => w!.Amount);
                }
                if (line.RoundDaily)
                {
                    foreach (var day in sheet.Days)
                    {
                        var c = day.Calc;
                        line.BasicMinutes += RoundMinutes(c.BasicMinutes, line.BasicRounding);
                        line.OvertimeMinutes += RoundMinutes(c.OvertimeMinutes, line.OvertimeRounding);
                        line.NightMinutes += RoundMinutes(c.NightMinutes, line.BasicRounding);
                        line.NightOvertimeMinutes += RoundMinutes(c.NightOvertimeMinutes, line.OvertimeRounding);
                        line.HolidayMinutes += RoundMinutes(c.HolidayMinutes, line.OvertimeRounding);
                        line.PaidLeaveMinutes += c.PaidLeaveMinutes;
                    }
                }
                else
                {
                    var s = sheet.Summary;
                    line.BasicMinutes = RoundMinutes(s.BasicMinutes, line.BasicRounding);
                    line.OvertimeMinutes = RoundMinutes(s.OvertimeMinutes, line.OvertimeRounding);
                    line.NightMinutes = RoundMinutes(s.NightMinutes, line.BasicRounding);
                    line.NightOvertimeMinutes = RoundMinutes(s.NightOvertimeMinutes, line.OvertimeRounding);
                    line.HolidayMinutes = RoundMinutes(s.HolidayMinutes, line.OvertimeRounding);
                    line.PaidLeaveMinutes = s.PaidLeaveMinutes;
                }
                line.BasicPay = Amount(line.BasicMinutes, line.BasicPrice, line.AmountRounding);
                line.OvertimePay = Amount(line.OvertimeMinutes, line.OvertimePrice, line.AmountRounding);
                line.NightPay = Amount(line.NightMinutes, line.NightPrice, line.AmountRounding);
                line.NightOvertimePay = Amount(line.NightOvertimeMinutes, line.NightOvertimePrice, line.AmountRounding);
                line.HolidayPay = Amount(line.HolidayMinutes, line.HolidayPrice, line.AmountRounding);
                line.PaidLeavePay = Amount(line.PaidLeaveMinutes, line.PaidLeavePrice, line.AmountRounding);
                line.CommutePay = (long)sheet.Summary.AttendanceDays * order.CommutePerDay;
                result.Lines.Add(line);
            }

            // 月60時間を超える時間外（普通残＋深夜残）は、超えた分に上乗せの単価を加える。
            // 掛け持ちの場合は、受注ごとの時間外の割合で按分する。
            var overtime = result.Lines.Sum(l => l.OvertimeMinutes + l.NightOvertimeMinutes);
            result.Over60Minutes = Math.Max(0, overtime - 60 * 60);
            if (result.Over60Minutes > 0)
            {
                var remaining = result.Over60Minutes;
                var lines = result.Lines.Where(l => l.OvertimeMinutes + l.NightOvertimeMinutes > 0).ToList();
                for (var i = 0; i < lines.Count; i++)
                {
                    var l = lines[i];
                    var share = i == lines.Count - 1 ? remaining : (int)((long)result.Over60Minutes * (l.OvertimeMinutes + l.NightOvertimeMinutes) / overtime);
                    remaining -= share;
                    l.Over60Minutes = share;
                    l.OvertimePay += Amount(share, l.Over60Price, l.AmountRounding);
                }
            }

            result.Calculated = new Dictionary<WageItem, long>
            {
                [WageItem.Basic] = result.Lines.Sum(l => l.BasicPay),
                [WageItem.Overtime] = result.Lines.Sum(l => l.OvertimePay),
                [WageItem.Night] = result.Lines.Sum(l => l.NightPay),
                [WageItem.NightOvertime] = result.Lines.Sum(l => l.NightOvertimePay),
                [WageItem.Holiday] = result.Lines.Sum(l => l.HolidayPay),
                [WageItem.PaidLeave] = result.Lines.Sum(l => l.PaidLeavePay),
                [WageItem.Commute] = result.Lines.Sum(l => l.CommutePay),
            };
            result.History = adjustments.OrderBy(a => a.AdjustedAt).ToList();
            foreach (var a in result.History.Where(a => !a.Revoked))
            {
                result.Adjustments[a.Item] = a;
            }
            return result;
        }

        /// <summary>
        /// 単価・端数処理を決める。入力結果一覧の条件がある項目はその値、ない項目は受注の支払単価×設定の支給率・設定の計算単位を使う。
        /// </summary>
        private static void SetRule(WageLine line, WorkOrder order, LaborSettings settings, PayCondition? condition)
        {
            line.Condition = condition;
            var basic = condition?.Basic ?? order.HourlyWage;
            line.HourlyWage = (int)Math.Floor(basic);
            line.BasicPrice = basic;
            line.OvertimePrice = condition?.Overtime ?? basic * settings.OvertimeRate;
            line.NightPrice = condition?.Night ?? basic * (1 + settings.NightRate);
            line.NightOvertimePrice = condition?.NightOvertime ?? basic * (settings.OvertimeRate + settings.NightRate);
            line.HolidayPrice = condition?.Holiday ?? basic * settings.HolidayRate;
            line.PaidLeavePrice = condition?.PaidLeaveHourly ?? basic;
            line.Over60Price = condition?.Over60 ?? Math.Max(0, (condition?.PremiumBase ?? basic) * (settings.Over60Rate - settings.OvertimeRate));

            var setting = new TimeRounding(Math.Max(1, settings.RoundingUnit), settings.RoundingMode);
            if (condition != null)
            {
                // 1日ごとか月の合計かは「合計計算端数設定」（日毎処理／合計）。項目がなければ、
                // マニュアルの「合計時間端数設定」は1か月の合計に対する端数処理のため月の合計（条件に端数処理がないときは計算設定）
                line.BasicRounding = condition.BasicRounding ?? setting;
                line.OvertimeRounding = condition.OvertimeRounding ?? setting;
                line.RoundDaily = condition.RoundDaily
                    ?? (condition.BasicRounding == null && condition.OvertimeRounding == null && settings.RoundingTarget == RoundingTarget.Day);
                line.AmountRounding = condition.AmountRounding ?? RoundingMode.Floor;
            }
            else
            {
                line.BasicRounding = line.OvertimeRounding = setting;
                line.RoundDaily = settings.RoundingTarget == RoundingTarget.Day;
            }
        }

        /// <summary>時間（分）×単価（円／時間）の金額（1円未満は指定の端数処理）</summary>
        private static long Amount(int minutes, decimal price, RoundingMode mode)
        {
            var value = minutes / 60m * price;
            return mode switch
            {
                RoundingMode.Ceiling => (long)Math.Ceiling(value),
                RoundingMode.Round => (long)Math.Round(value, MidpointRounding.AwayFromZero),
                _ => (long)Math.Floor(value),
            };
        }

        /// <summary>計算単位（分）で端数処理する</summary>
        public static int RoundMinutes(int minutes, LaborSettings settings) =>
            RoundMinutes(minutes, new TimeRounding(Math.Max(1, settings.RoundingUnit), settings.RoundingMode));

        public static int RoundMinutes(int minutes, TimeRounding rounding)
        {
            var unit = Math.Max(1, rounding.Unit);
            if (unit == 1 || minutes == 0)
            {
                return minutes;
            }
            return rounding.Mode switch
            {
                RoundingMode.Ceiling => (minutes + unit - 1) / unit * unit,
                RoundingMode.Round => (minutes + unit / 2) / unit * unit,
                _ => minutes / unit * unit,
            };
        }

        /// <summary>
        /// 社会保険料の端数処理（被保険者負担分：50銭以下は切り捨て、50銭を超える場合は切り上げ）。
        /// いただいた「社会保険料額算出表」の ROUND(x-0.001, 0) と同じ結果になる。
        /// </summary>
        public static long InsuranceRound(decimal value)
        {
            var floor = Math.Floor(value);
            return (long)(value - floor > 0.5m ? floor + 1 : floor);
        }
    }
}
