using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>上限を超えた内容（Severe：上限・特別条項の超過、それ以外：特別条項の範囲内）</summary>
    public record WorkTimeIssue(bool Severe, string Text);

    /// <summary>1か月分の労働時間と、年の初めからの累計（分）</summary>
    public class WorkTimeMonth
    {
        /// <summary>総労働時間（有給・休暇は含めない）</summary>
        public int WorkMinutes { get; set; }
        /// <summary>時間外労働（普通残＋深夜残＋その他時間外。休日労働は含めない）</summary>
        public int OvertimeMinutes { get; set; }
        public int YearWorkMinutes { get; set; }
        public int YearOvertimeMinutes { get; set; }
        /// <summary>元データ（取込ファイル名）</summary>
        public string Source { get; set; } = "";
        public List<WorkTimeIssue> Issues { get; } = [];
    }

    /// <summary>スタッフ1人の1年分（起算月から12か月）</summary>
    public class WorkTimeRow
    {
        public StaffMember Staff { get; set; } = new();
        public WorkTimeMonth?[] Months { get; } = new WorkTimeMonth?[12];
        public int WorkMinutes => Months.Sum(m => m?.WorkMinutes ?? 0);
        public int OvertimeMinutes => Months.Sum(m => m?.OvertimeMinutes ?? 0);
        /// <summary>年の上限を超えた内容</summary>
        public List<WorkTimeIssue> YearIssues { get; set; } = [];
        public bool HasIssue => YearIssues.Count > 0 || Months.Any(m => m?.Issues.Count > 0);
        public bool HasSevere => YearIssues.Any(i => i.Severe) || Months.Any(m => m?.Issues.Any(i => i.Severe) == true);
    }

    /// <summary>
    /// 総労働時間・36協定（特別条項）の上限チェック。上限はマスタ管理｜労働時間・36協定マスタで設定する。
    /// 上限を超えた月・年を検出して知らせるだけで、勤務時間（実績）は書き換えない。
    /// </summary>
    public class WorkTimeService(LaborService labor, LaborRepository repo)
    {
        /// <summary>月の判定</summary>
        public static List<WorkTimeIssue> JudgeMonth(LaborSettings s, int workMinutes, int overtimeMinutes) =>
            Judge("月", workMinutes, overtimeMinutes, s.MonthlyWorkHours, s.OvertimeMonthHours, s.SpecialMonthHours);

        /// <summary>年の判定（累計）</summary>
        public static List<WorkTimeIssue> JudgeYear(LaborSettings s, int workMinutes, int overtimeMinutes) =>
            Judge("年", workMinutes, overtimeMinutes, s.YearlyWorkHours, s.OvertimeYearHours, s.SpecialYearHours);

        /// <summary>上限ちょうどは超過にしない。上限が0の項目は判定しない</summary>
        private static List<WorkTimeIssue> Judge(string unit, int work, int overtime, int workLimit, int limit, int special)
        {
            var issues = new List<WorkTimeIssue>();
            if (workLimit > 0 && work > workLimit * 60)
            {
                issues.Add(new(true, $"総労働時間が{unit}{workLimit:#,0}時間を超えています（{Fmt.Hours(work)}、超過 {Fmt.Hours(work - workLimit * 60)}）"));
            }
            if (special > 0 && overtime > special * 60)
            {
                issues.Add(new(true, $"時間外労働が特別条項の{unit}{special}時間を超えています（{Fmt.Hours(overtime)}、超過 {Fmt.Hours(overtime - special * 60)}）"));
            }
            else if (limit > 0 && overtime > limit * 60)
            {
                issues.Add(new(special == 0, $"時間外労働が36協定の{unit}{limit}時間を超えています（{Fmt.Hours(overtime)}、超過 {Fmt.Hours(overtime - limit * 60)}）" +
                    (special > 0 ? "。特別条項の範囲内です" : "")));
            }
            return issues;
        }

        /// <summary>指定した就業月を含む年度（起算月の年）</summary>
        public static int YearOf(DateOnly month, int startMonth) => month.Month >= startMonth ? month.Year : month.Year - 1;

        /// <summary>データのある年度（新しい順）</summary>
        public List<int> GetYears()
        {
            var start = repo.GetSettings().WorkYearStartMonth;
            // 支給年の台帳には前年12月〜当年11月の就業分が入る
            return labor.GetYears()
                .SelectMany(y => new[] { YearOf(new DateOnly(y - 1, 12, 1), start), YearOf(new DateOnly(y, 11, 1), start) })
                .Distinct().OrderDescending().ToList();
        }

        /// <summary>
        /// 1年分（起算月から12か月。就業月）の労働時間。
        /// 値はこのシステムで計算した台帳（入力結果一覧、なければ補正後の勤務表）を使い、時間のない月は勤務表、賃金台帳CSV、給与計算書の順に補う。
        /// </summary>
        public List<WorkTimeRow> GetYear(int year, string? employeeNo = null)
        {
            var settings = repo.GetSettings();
            var first = new DateOnly(year, settings.WorkYearStartMonth, 1);
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            var rows = new Dictionary<string, WorkTimeRow>();
            // 台帳はあるが時間が入っていない月（時間の列がない入力結果一覧など）。0時間とはみなさず、ほかの取込で補う
            var noTime = new HashSet<int>();

            void Put(string emp, LedgerMonth? ledger)
            {
                if (ledger == null)
                {
                    return;
                }
                var index = (ledger.PeriodEnd.Year - first.Year) * 12 + ledger.PeriodEnd.Month - first.Month;
                if (index is < 0 or > 11)
                {
                    return;
                }
                var work = ledger.ActualWorkTime ?? ledger.BasicMinutes + ledger.OvertimeMinutes + ledger.NightMinutes + ledger.NightOvertimeMinutes + ledger.HolidayMinutes + ledger.OtherOvertimeMinutes;
                if (work == 0)
                {
                    noTime.Add(index);
                    return;
                }
                if (!rows.TryGetValue(emp, out var row))
                {
                    rows[emp] = row = new WorkTimeRow { Staff = staff.GetValueOrDefault(emp) ?? new StaffMember { EmployeeNo = emp, Name = ledger.Name } };
                }
                // 先に入れた値（このシステムの計算）を優先する
                row.Months[index] ??= new WorkTimeMonth
                {
                    WorkMinutes = work,
                    OvertimeMinutes = ledger.ActualOvertime ?? ledger.OvertimeMinutes + ledger.NightOvertimeMinutes + ledger.OtherOvertimeMinutes,
                    Source = ledger.Source,
                };
            }

            // 就業月の給与は翌月支給なので、支給年は2年にまたがることがある
            var payYears = new[] { first.AddMonths(1).Year, first.AddMonths(12).Year }.Distinct().ToList();
            var hasPayroll = repo.GetBatches().Any(b => b.Kind == ImportKind.Payroll);
            foreach (var payYear in payYears)
            {
                foreach (var (emp, months) in labor.GetLedgerBook(payYear, employeeNo))
                {
                    Array.ForEach(months, m => Put(emp, m));
                }
                var workMonths = labor.GetMonths();
                foreach (var month in noTime.Select(i => first.AddMonths(i).ToString("yyyy-MM")).Where(workMonths.Contains).ToList())
                {
                    var view = labor.Build(month);
                    foreach (var s in view.Staff.Where(s => employeeNo == null || s.Staff.EmployeeNo == employeeNo))
                    {
                        Put(s.Staff.EmployeeNo, LaborCalculator.Estimate(s, view));
                    }
                }
                foreach (var ((emp, _), ledger) in labor.GetSnLedgerMonths(employeeNo, payYear))
                {
                    Put(emp, ledger);
                }
                if (hasPayroll)
                {
                    foreach (var (emp, months) in labor.GetLedgerBook(payYear, employeeNo, LedgerSource.Payroll))
                    {
                        Array.ForEach(months, m => Put(emp, m));
                    }
                }
            }

            foreach (var row in rows.Values)
            {
                int work = 0, overtime = 0;
                foreach (var m in row.Months.OfType<WorkTimeMonth>())
                {
                    m.YearWorkMinutes = work += m.WorkMinutes;
                    m.YearOvertimeMinutes = overtime += m.OvertimeMinutes;
                    m.Issues.AddRange(JudgeMonth(settings, m.WorkMinutes, m.OvertimeMinutes));
                }
                row.YearIssues = JudgeYear(settings, work, overtime);
            }
            return rows.Values.OrderBy(r => r.Staff.EmployeeNo.PadLeft(8, '0')).ToList();
        }
    }
}
