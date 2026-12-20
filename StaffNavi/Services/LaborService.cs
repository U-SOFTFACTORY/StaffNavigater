using System.Globalization;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    public class DayEntry
    {
        public DateOnly Date { get; set; }
        public string OrderNo { get; set; } = "";
        public AttendanceRecord? Original { get; set; }
        public AttendanceValues? Effective { get; set; }
        public Correction? Correction { get; set; }
        public List<Correction> History { get; set; } = [];
        public DayCalc Calc { get; set; } = DayCalc.Empty;
        public List<string> Warnings { get; set; } = [];

        public bool IsCorrected => Correction != null;

        public bool HasData => Effective != null && Effective.Kind != DayKind.NoWork;

        /// <summary>勤務表の「所定」欄（休日出勤のときは休日）</summary>
        public string Calendar => Effective?.Kind == DayKind.HolidayWork ? "休日" : "平日";
    }

    /// <summary>スタッフ×受注ごとの勤務表（スタッフナビゲーターの「勤務表（実績）」1枚分）</summary>
    public class OrderSheet
    {
        public WorkOrder Order { get; set; } = new();
        public string BatchId { get; set; } = "";
        public string FileName { get; set; } = "";
        public DateTimeOffset ImportedAt { get; set; }
        public List<DayEntry> Days { get; set; } = [];
        public MonthSummary Summary { get; set; } = new();
    }

    public class StaffMonth
    {
        public StaffMember Staff { get; set; } = new();
        public List<OrderSheet> Sheets { get; set; } = [];
        public MonthSummary Summary { get; set; } = new();

        /// <summary>賃金の計算結果（修正を含む）</summary>
        public WageResult Wages { get; set; } = new();

        /// <summary>月単位の要確認（最低賃金・社会保険の加入状況など）</summary>
        public List<string> MonthWarnings { get; set; } = [];

        public IEnumerable<DayEntry> AllDays => Sheets.SelectMany(s => s.Days);

        public IEnumerable<string> Workplaces => Sheets.Select(s => s.Order.Workplace).Distinct();

        /// <summary>主な就業先（労働時間が最も長い受注）</summary>
        public string MainWorkplace => Sheets.OrderByDescending(s => s.Summary.TotalMinutes).Select(s => s.Order.Workplace).FirstOrDefault() ?? "";

        public bool IsMultiSite => Sheets.Select(s => s.Order.Workplace).Distinct().Count() > 1;
    }

    public class MonthView
    {
        public string Month { get; set; } = "";
        public List<ImportBatch> Batches { get; set; } = [];
        public LaborSettings Settings { get; set; } = new();
        public MasterSet Masters { get; set; } = new([], []);
        /// <summary>入力結果一覧CSVの計算条件（スタッフ番号・受注番号 → 条件）。取り込んでいない月は空</summary>
        public Dictionary<(string EmployeeNo, string OrderNo), PayCondition> Conditions { get; set; } = [];
        /// <summary>計算条件を取り込んだ入力結果一覧</summary>
        public List<ImportBatch> ConditionBatches { get; set; } = [];
        /// <summary>支給月の月別社会保険料一覧（スタッフ番号 → 保険料）。取り込んでいない場合は null</summary>
        public Dictionary<string, InsuranceRecord>? Insurance { get; set; }
        public ImportBatch? InsuranceBatch { get; set; }
        public List<StaffMonth> Staff { get; set; } = [];

        public int CorrectionCount => Staff.Sum(s => s.Summary.CorrectionCount);
        public int WarningCount => Staff.Sum(s => s.Summary.WarningCount);
        public DateOnly FirstDay => DateOnly.ParseExact(Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);

        /// <summary>給与締日（末締）</summary>
        public DateOnly CloseDate => LastDay;

        /// <summary>給与支払日（翌月の設定日。土日の場合は直前の金曜日）</summary>
        public DateOnly PayDate => LaborService.PayDateFor(FirstDay, Settings);

        public string SourceLabel => string.Join("、", Batches.Select(b => b.FileName));

        public IEnumerable<OrderSheet> Sheets => Staff.SelectMany(s => s.Sheets);
    }

    /// <summary>賃金台帳の作成元</summary>
    public enum LedgerSource
    {
        /// <summary>本システムの計算（勤務表の補正・賃金の修正を反映）</summary>
        Calculated,
        /// <summary>スタッフナビゲーターの給与計算書CSV</summary>
        Payroll,
        /// <summary>スタッフナビゲーターの賃金台帳CSV（先方Excelの「csv」シートと同じデータ）</summary>
        SnLedger,
    }

    public static class LedgerSourceExtensions
    {
        /// <summary>画面のパラメータ（calc／payroll／ledger）から作成元を求める。未指定なら、賃金台帳CSVを取り込んでいれば賃金台帳CSV、なければ本システムの計算</summary>
        public static LedgerSource Parse(string? value, bool hasSnLedger) => value switch
        {
            "calc" => LedgerSource.Calculated,
            "payroll" => LedgerSource.Payroll,
            "ledger" => LedgerSource.SnLedger,
            _ => hasSnLedger ? LedgerSource.SnLedger : LedgerSource.Calculated,
        };

        public static string Key(this LedgerSource source) => source switch
        {
            LedgerSource.Payroll => "payroll",
            LedgerSource.SnLedger => "ledger",
            _ => "calc",
        };

        public static string Label(this LedgerSource source) => source switch
        {
            LedgerSource.Payroll => "給与計算書",
            LedgerSource.SnLedger => "賃金台帳CSV",
            _ => "このシステムで計算",
        };
    }

    /// <summary>
    /// 取込データ（原本）に補正内容を重ねて、勤務表・賃金台帳用のデータを組み立てる
    /// </summary>
    public class LaborService(LaborRepository repo)
    {
        /// <summary>就業月の翌月の支払日（土日は直前の平日）</summary>
        public static DateOnly PayDateFor(DateOnly workMonth, LaborSettings settings)
        {
            var next = new DateOnly(workMonth.Year, workMonth.Month, 1).AddMonths(1);
            var date = new DateOnly(next.Year, next.Month, Math.Min(settings.PayDayOfMonth, DateTime.DaysInMonth(next.Year, next.Month)));
            while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                date = date.AddDays(-1);
            }
            return date;
        }

        public List<ImportBatch> GetAttendanceBatches(string month) =>
            repo.GetBatches().Where(b => b.Kind == ImportKind.Attendance && b.TargetMonth == month).OrderBy(b => b.ImportedAt).ToList();

        /// <summary>受注ごとに最新のタイムシート取込を使う（受注番号 → 取込）</summary>
        public Dictionary<string, ImportBatch> GetEffectiveOrders(string month)
        {
            var result = new Dictionary<string, ImportBatch>();
            foreach (var batch in GetAttendanceBatches(month))
            {
                foreach (var orderNo in batch.OrderNos)
                {
                    result[orderNo] = batch;
                }
            }
            return result;
        }

        /// <summary>現在使われている取込のID</summary>
        public HashSet<string> GetEffectiveBatchIds()
        {
            var ids = GetMonths().SelectMany(m => GetEffectiveOrders(m).Values.Select(b => b.Id)).ToHashSet();
            foreach (var g in repo.GetBatches().Where(b => b.Kind == ImportKind.Payroll).GroupBy(b => b.TargetMonth))
            {
                ids.Add(g.OrderByDescending(b => b.ImportedAt).First().Id);
            }
            foreach (var b in repo.GetBatches().Where(b => b.Kind == ImportKind.Ledger))
            {
                ids.Add(b.Id);
            }
            foreach (var g in repo.GetBatches().Where(b => b.Kind == ImportKind.Insurance).GroupBy(b => b.TargetMonth))
            {
                ids.Add(g.OrderByDescending(b => b.ImportedAt).First().Id);
            }
            foreach (var month in repo.GetBatches().Where(b => b.Kind == ImportKind.Conditions).Select(b => b.TargetMonth).Distinct())
            {
                ids.UnionWith(GetConditions(month!).Values.Select(v => v.BatchId));
            }
            var staff = repo.GetBatches().Where(b => b.Kind == ImportKind.Staff).OrderByDescending(b => b.ImportedAt).FirstOrDefault();
            if (staff != null)
            {
                ids.Add(staff.Id);
            }
            return ids;
        }

        /// <summary>
        /// 就業月（締日の月）の計算条件（入力結果一覧CSV）。同じスタッフ・受注は後から取り込んだものを使う。
        /// pending を指定すると、取込確認中の入力結果一覧を取り込んだ場合の条件を返す。
        /// </summary>
        public Dictionary<(string EmployeeNo, string OrderNo), (PayCondition Condition, string BatchId)> GetConditions(string month, PendingImport? pending = null)
        {
            var result = new Dictionary<(string, string), (PayCondition, string)>();
            foreach (var batch in repo.GetBatches().Where(b => b.Kind == ImportKind.Conditions && b.TargetMonth == month).OrderBy(b => b.ImportedAt))
            {
                foreach (var c in repo.GetBatchData(batch.Id).Conditions)
                {
                    result[c.Key] = (c, batch.Id);
                }
            }
            if (pending?.Kind == ImportKind.Conditions && pending.TargetMonth == month)
            {
                foreach (var c in pending.Data.Conditions)
                {
                    result[c.Key] = (c, "pending");
                }
            }
            return result;
        }

        /// <summary>支給月の月別社会保険料一覧（最新の取込）</summary>
        public (ImportBatch? Batch, Dictionary<string, InsuranceRecord>? Records) GetInsurance(string payMonth, PendingImport? pending = null)
        {
            if (pending?.Kind == ImportKind.Insurance && pending.TargetMonth == payMonth)
            {
                var pendingBatch = new ImportBatch { Id = "pending", Kind = ImportKind.Insurance, FileName = pending.FileName, ImportedAt = pending.UploadedAt, TargetMonth = payMonth };
                return (pendingBatch, pending.Data.Insurance.ToDictionary(r => r.EmployeeNo));
            }
            var batch = repo.GetBatches().Where(b => b.Kind == ImportKind.Insurance && b.TargetMonth == payMonth).OrderByDescending(b => b.ImportedAt).FirstOrDefault();
            return batch == null ? (null, null) : (batch, repo.GetBatchData(batch.Id).Insurance.ToDictionary(r => r.EmployeeNo));
        }

        /// <summary>支給月に対応する就業月（タイムシートを取り込んだ月のうち、支払日がその月のもの）</summary>
        public string? WorkMonthForPay(string payMonth)
        {
            var settings = repo.GetSettings();
            return GetMonths().FirstOrDefault(m => PayDateFor(DateOnly.ParseExact(m + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture), settings).ToString("yyyy-MM") == payMonth);
        }

        /// <summary>
        /// 社会保険料の照合（支給月の月別社会保険料一覧と、本システムのマスタで計算した額）。
        /// 一覧にあってタイムシートのないスタッフは Master が null。
        /// </summary>
        public List<InsuranceCheckRow> GetInsuranceCheck(string payMonth, PendingImport? pending = null)
        {
            var rows = new List<InsuranceCheckRow>();
            var (_, records) = GetInsurance(payMonth, pending);
            var workMonth = WorkMonthForPay(payMonth);
            var listed = new HashSet<string>();
            if (workMonth != null)
            {
                var view = Build(workMonth, pending);
                foreach (var s in view.Staff)
                {
                    var master = LaborCalculator.Estimate(s, view, useImportedInsurance: false);
                    var record = records?.GetValueOrDefault(s.Staff.EmployeeNo);
                    if (record == null && master.SocialInsuranceTotal == 0)
                    {
                        continue;
                    }
                    listed.Add(s.Staff.EmployeeNo);
                    rows.Add(new InsuranceCheckRow(s.Staff, record, master, record != null ? InsuranceComparison.Compare(master, record) : []));
                }
            }
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            foreach (var record in records?.Values.Where(r => !listed.Contains(r.EmployeeNo)) ?? [])
            {
                rows.Add(new InsuranceCheckRow(staff.GetValueOrDefault(record.EmployeeNo) ?? new StaffMember { EmployeeNo = record.EmployeeNo, Name = record.Name }, record, null, []));
            }
            return rows.OrderBy(r => r.Status).ThenBy(r => r.Staff.EmployeeNo.PadLeft(8, '0')).ToList();
        }

        public List<string> GetMonths() =>
            repo.GetBatches().Where(b => b.Kind == ImportKind.Attendance && b.TargetMonth != null)
                .Select(b => b.TargetMonth!).Distinct().OrderDescending().ToList();

        public MonthView? GetMonth(string? month)
        {
            var months = GetMonths();
            var target = string.IsNullOrEmpty(month) ? months.FirstOrDefault() : months.FirstOrDefault(m => m == month);
            return target == null ? null : Build(target);
        }

        /// <summary>
        /// 就業月の勤務表を組み立てる。pending を指定すると、取込確認中のタイムシートを取り込んだ場合の結果（賃金の計算を含む）を返す。
        /// </summary>
        public MonthView Build(string month, PendingImport? pending = null)
        {
            var settings = repo.GetSettings();
            var orders = repo.GetOrders().ToDictionary(o => o.OrderNo);
            var staffMaster = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            var effective = GetEffectiveOrders(month);
            ImportBatch? pendingBatch = null;
            if (pending?.Kind == ImportKind.Attendance && pending.TargetMonth == month)
            {
                pendingBatch = new ImportBatch { Id = "pending", Kind = ImportKind.Attendance, FileName = pending.FileName, ImportedAt = pending.UploadedAt, TargetMonth = month, OrderNos = pending.OrderNos };
                foreach (var orderNo in pending.OrderNos)
                {
                    effective[orderNo] = pendingBatch;
                }
            }
            var batchIds = effective.Values.Select(b => b.Id).ToHashSet();
            var corrections = repo.GetCorrections()
                .Where(c => batchIds.Contains(c.BatchId))
                .OrderBy(c => c.CorrectedAt)
                .ToLookup(c => (c.EmployeeNo, c.OrderNo, c.Date));
            var adjustments = repo.GetWageAdjustments().Where(a => a.Month == month).ToLookup(a => a.EmployeeNo);

            var view = new MonthView
            {
                Month = month,
                Settings = settings,
                Masters = MasterSet.Load(repo),
                Batches = effective.Values.Distinct().OrderBy(b => b.ImportedAt).ToList(),
            };
            var conditions = GetConditions(month, pending);
            view.Conditions = conditions.ToDictionary(c => c.Key, c => c.Value.Condition);
            var conditionBatchIds = conditions.Values.Select(c => c.BatchId).ToHashSet();
            view.ConditionBatches = repo.GetBatches().Where(b => conditionBatchIds.Contains(b.Id)).OrderBy(b => b.ImportedAt).ToList();
            if (conditionBatchIds.Contains("pending"))
            {
                view.ConditionBatches.Add(new ImportBatch { Id = "pending", Kind = ImportKind.Conditions, FileName = pending!.FileName, ImportedAt = pending.UploadedAt, TargetMonth = month });
            }
            (view.InsuranceBatch, view.Insurance) = GetInsurance(view.PayDate.ToString("yyyy-MM"), pending);
            var records = new List<(AttendanceRecord Record, ImportBatch Batch)>();
            foreach (var batch in view.Batches)
            {
                var data = batch == pendingBatch ? pending!.Data.Records : repo.GetBatchData(batch.Id).Records;
                records.AddRange(data
                    .Where(r => effective.GetValueOrDefault(r.OrderNo)?.Id == batch.Id)
                    .Select(r => (r, batch)));
            }

            foreach (var group in records.GroupBy(r => r.Record.EmployeeNo).OrderBy(g => g.Key.PadLeft(8, '0')))
            {
                var staff = staffMaster.GetValueOrDefault(group.Key) ?? new StaffMember { EmployeeNo = group.Key, Name = "（スタッフ情報なし）" };
                var staffMonth = new StaffMonth { Staff = staff };
                foreach (var byOrder in group.GroupBy(r => r.Record.OrderNo).OrderBy(g => g.Key))
                {
                    var batch = byOrder.First().Batch;
                    var order = orders.GetValueOrDefault(byOrder.Key) ?? new WorkOrder { OrderNo = byOrder.Key, Name = $"（未登録の受注 {byOrder.Key}）" };
                    var byDate = byOrder.Select(r => r.Record).ToDictionary(r => r.Date);
                    var sheet = new OrderSheet { Order = order, BatchId = batch.Id, FileName = batch.FileName, ImportedAt = batch.ImportedAt };
                    for (var date = view.FirstDay; date <= view.LastDay; date = date.AddDays(1))
                    {
                        var original = byDate.GetValueOrDefault(date);
                        var history = corrections[(group.Key, order.OrderNo, date)].ToList();
                        var active = history.LastOrDefault(c => !c.Revoked);
                        var values = active != null ? active.After : original?.Values;
                        var calc = LaborCalculator.Calculate(values, order, staff.PaidLeaveHoursPerDay);
                        sheet.Days.Add(new DayEntry
                        {
                            Date = date,
                            OrderNo = order.OrderNo,
                            Original = original,
                            Effective = values,
                            Correction = active,
                            History = history,
                            Calc = calc,
                            Warnings = LaborCalculator.Validate(values, calc),
                        });
                    }
                    staffMonth.Sheets.Add(sheet);
                }
                CheckAcrossOrders(staffMonth);
                foreach (var sheet in staffMonth.Sheets)
                {
                    sheet.Summary = Summarize(sheet.Days);
                }
                staffMonth.Summary = Summarize(staffMonth.AllDays.ToList());
                staffMonth.Wages = WageCalculator.Calculate(staffMonth, settings, view.Masters, adjustments[staff.EmployeeNo], view.Conditions);
                CheckMonth(staffMonth, view);
                staffMonth.Summary.WarningCount += staffMonth.MonthWarnings.Count;
                view.Staff.Add(staffMonth);
            }
            return view;
        }

        /// <summary>
        /// 月単位の要確認。
        /// ・受注の単価が、就業先の都道府県の最低賃金（その月の勤務日に適用されるもの）を下回る
        /// ・社会保険の加入状況と月の労働時間が合わない（加入者なのに基準時間未満、未加入なのに基準時間以上）
        /// ・総労働時間・時間外労働が、労働時間・36協定マスタの月の上限を超える
        /// </summary>
        private static void CheckMonth(StaffMonth staffMonth, MonthView view)
        {
            var settings = view.Settings;
            if (settings.CheckMinimumWage)
            {
                foreach (var line in staffMonth.Wages.Lines.Where(l => l.BelowMinimum))
                {
                    var min = line.MinimumWage!;
                    var basis = settings.MinimumWageBasis == MinimumWageBasis.StaffBranch ? $"スタッフの支部（{line.MinimumWagePrefecture}）" : line.MinimumWagePrefecture;
                    staffMonth.MonthWarnings.Add($"{line.Sheet.Order.Name}：単価 {Fmt.Yen(line.HourlyWage)}円が{basis}の最低賃金 {Fmt.Yen(min.Amount)}円（{min.EffectiveDate:yyyy/MM/dd}発効）を下回っています");
                }
            }
            var staff = staffMonth.Staff;
            // 月の途中で入社・退職した人は、1か月分の勤務ではないため対象外
            var fullMonth = (staff.HireDate == null || staff.HireDate <= view.FirstDay) && (staff.RetireDate == null || staff.RetireDate >= view.LastDay);
            if (settings.CheckSocialInsurance && settings.SocialInsuranceHours > 0 && fullMonth)
            {
                var minutes = staffMonth.Summary.WorkMinutes;
                var limit = settings.SocialInsuranceHours * 60;
                if (staff.HealthInsured && minutes < limit)
                {
                    staffMonth.MonthWarnings.Add($"社会保険の加入者ですが、月の労働時間が{settings.SocialInsuranceHours}時間未満です（{Fmt.Hours(minutes)}）。加入要件を確認してください");
                }
                else if (!staff.HealthInsured && minutes >= limit)
                {
                    staffMonth.MonthWarnings.Add($"社会保険の未加入者ですが、月の労働時間が{settings.SocialInsuranceHours}時間以上です（{Fmt.Hours(minutes)}）。加入漏れの可能性があります");
                }
            }
            // 総労働時間・36協定（特別条項）の月の上限。年の累計は「労働時間チェック」画面で判定する
            staffMonth.MonthWarnings.AddRange(WorkTimeService.JudgeMonth(settings, staffMonth.Summary.WorkMinutes, staffMonth.Summary.TotalOvertimeMinutes).Select(i => i.Text));
            CheckInsurance(staffMonth, view);
        }

        /// <summary>
        /// 社会保険料の照合。支給月の月別社会保険料一覧（スタッフナビゲーターで実際に控除した額）を取り込んでいる場合、
        /// 本システムのマスタ（料率・等級）で計算した額と比べ、違う場合を要確認にする。
        /// </summary>
        private static void CheckInsurance(StaffMonth staffMonth, MonthView view)
        {
            if (view.Insurance == null)
            {
                return;
            }
            var master = LaborCalculator.Estimate(staffMonth, view, useImportedInsurance: false);
            var record = view.Insurance.GetValueOrDefault(staffMonth.Staff.EmployeeNo);
            if (record == null)
            {
                if (master.SocialInsuranceTotal > 0)
                {
                    staffMonth.MonthWarnings.Add($"社会保険料：月別社会保険料一覧（{Fmt.Month(view.InsuranceBatch!.TargetMonth!)}支給）にこのスタッフがいません（本システムの計算では {Fmt.Yen(master.SocialInsuranceTotal)}円）");
                }
                return;
            }
            var diffs = InsuranceComparison.Compare(master, record).Where(d => d.Differs).ToList();
            if (diffs.Count > 0)
            {
                staffMonth.MonthWarnings.Add("社会保険料がスタッフナビゲーターの控除額と一致しません（" +
                    string.Join("、", diffs.Select(d => $"{d.Label} 本システム{Fmt.Yen(d.Calculated)}円／スタッフナビゲーター{Fmt.Yen(d.Imported)}円")) +
                    "）。等級・料率・加入状況を確認してください");
            }
        }

        /// <summary>
        /// 掛け持ち（同じ日に複数の受注で勤務）のチェック。勤務時間の重複、同日の合計労働時間が8時間を超える日を要確認にする。
        /// あわせて退職日以降の勤務もチェックする。
        /// </summary>
        private static void CheckAcrossOrders(StaffMonth staffMonth)
        {
            var retire = staffMonth.Staff.Retired ? staffMonth.Staff.RetireDate : null;
            foreach (var day in staffMonth.AllDays.Where(d => d.Calc.WorkMinutes > 0 && retire != null && d.Date > retire))
            {
                day.Warnings.Add($"退職日（{retire:yyyy/MM/dd}）より後の勤務です");
            }
            if (staffMonth.Sheets.Count < 2)
            {
                return;
            }
            foreach (var sameDay in staffMonth.AllDays.Where(d => d.Calc.WorkMinutes > 0).GroupBy(d => d.Date).Where(g => g.Count() > 1))
            {
                var days = sameDay.ToList();
                var total = days.Sum(d => d.Calc.WorkMinutes);
                foreach (var day in days)
                {
                    var others = days.Where(d => d != day).ToList();
                    var (start, end) = Range(day.Effective!);
                    if (others.Any(o => Range(o.Effective!) is var r && r.Start < end && start < r.End))
                    {
                        day.Warnings.Add($"他の受注（{string.Join("・", others.Select(o => o.OrderNo))}）と勤務時間が重複しています");
                    }
                    else if (total > 480)
                    {
                        day.Warnings.Add($"掛け持ち：同日の合計労働時間が8時間超（{Fmt.Hours(total)}）。時間外の扱いを要確認");
                    }
                }
            }
        }

        private static (int Start, int End) Range(AttendanceValues values)
        {
            var start = values.Start ?? 0;
            var end = values.End ?? start;
            return (start, end <= start ? end + 24 * 60 : end);
        }

        private static MonthSummary Summarize(List<DayEntry> days)
        {
            var summary = new MonthSummary();
            var workDates = new HashSet<DateOnly>();
            var holidayDates = new HashSet<DateOnly>();
            foreach (var day in days)
            {
                switch (day.Effective?.Kind)
                {
                    case DayKind.Work: workDates.Add(day.Date); break;
                    case DayKind.HolidayWork: holidayDates.Add(day.Date); break;
                    case DayKind.PaidLeave: summary.PaidLeaveDays += 1; break;
                    case DayKind.HalfPaidLeave: summary.PaidLeaveDays += 0.5m; break;
                    case DayKind.Absence: summary.AbsenceDays++; break;
                    case DayKind.SpecialLeave: summary.SpecialLeaveDays++; break;
                    case DayKind.Leave2: summary.Leave2Days++; break;
                    case DayKind.Leave3: summary.Leave3Days++; break;
                    case DayKind.Leave4: summary.Leave4Days++; break;
                }
                summary.WorkMinutes += day.Calc.WorkMinutes;
                summary.BasicMinutes += day.Calc.BasicMinutes;
                summary.OvertimeMinutes += day.Calc.OvertimeMinutes;
                summary.NightMinutes += day.Calc.NightMinutes;
                summary.NightOvertimeMinutes += day.Calc.NightOvertimeMinutes;
                summary.HolidayMinutes += day.Calc.HolidayMinutes;
                summary.PaidLeaveMinutes += day.Calc.PaidLeaveMinutes;
                summary.BreakMinutes += day.Calc.WorkMinutes > 0 ? day.Effective!.BreakMinutes : 0;
                summary.WarningCount += day.Warnings.Count;
                summary.CorrectionCount += day.IsCorrected ? 1 : 0;
            }
            summary.WorkDays = workDates.Count;
            summary.HolidayWorkDays = holidayDates.Except(workDates).Count();
            return summary;
        }

        /// <summary>賃金台帳の対象年（支給月。startMonth から12か月の期間の、開始年）</summary>
        public List<int> GetYears(int startMonth = 1)
        {
            var settings = repo.GetSettings();
            var months = repo.GetBatches().Where(b => b.Kind == ImportKind.Payroll && b.TargetMonth != null).Select(b => MonthStart(b.TargetMonth!))
                .Concat(GetMonths().Select(m => PayDateFor(DateOnly.ParseExact(m + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture), settings)))
                .Concat(SnLedgerBatches().SelectMany(b => SnLedgerOf(b).Keys).Select(k => k.Month))
                // 入力結果一覧（締日の月）は、支払日の年（締日の翌月）
                .Concat(repo.GetBatches().Where(b => b.Kind == ImportKind.Conditions && b.TargetMonth != null)
                    .Select(b => PayDateFor(DateOnly.ParseExact(b.TargetMonth! + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture), settings)));
            return months.Select(m => LedgerPeriod.YearOf(m, startMonth)).Distinct().OrderDescending().ToList();
        }

        /// <summary>
        /// 賃金台帳の対象スタッフ（スタッフ番号順）。スタッフ情報にない人（賃金台帳CSVだけにある人）も、CSVの氏名・性別で含める
        /// </summary>
        public List<StaffMember> LedgerStaff(Dictionary<string, LedgerMonth?[]> book)
        {
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            return book.Select(x => staff.GetValueOrDefault(x.Key) ?? (x.Value.FirstOrDefault(c => c != null) is { } m
                    ? new StaffMember { EmployeeNo = x.Key, Name = m.Name, Gender = m.Gender }
                    : null))
                .OfType<StaffMember>()
                .OrderBy(s => s.EmployeeNo.PadLeft(8, '0'))
                .ToList();
        }

        /// <summary>賃金台帳CSVを取り込んでいるか</summary>
        public bool HasSnLedger() => repo.GetBatches().Any(b => b.Kind == ImportKind.Ledger);

        /// <summary>
        /// 賃金台帳CSVの値（スタッフ番号・支給月 → 1か月分）。同じスタッフ・月は、後から取り込んだファイルの値を使う。
        /// 同じファイルに同じ月の給与データが複数ある場合は合算する。
        /// </summary>
        public Dictionary<(string Emp, DateOnly Month), LedgerMonth> GetSnLedgerMonths(string? employeeNo = null, int? year = null)
        {
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            var result = new Dictionary<(string, DateOnly), LedgerMonth>();
            foreach (var batch in SnLedgerBatches())
            {
                foreach (var (key, cached) in SnLedgerOf(batch))
                {
                    if ((employeeNo == null || key.Emp == employeeNo) && (year == null || key.Month.Year == year))
                    {
                        var ledger = cached.Clone();
                        ledger.Category = staff.GetValueOrDefault(key.Emp)?.Category ?? "";
                        result[key] = ledger;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 取込状況（種類ごとに、取り込んだ月の範囲・最新月・抜けている月・最終取込日時）。
        /// 毎月の運用で取り込む入力結果一覧・賃金台帳・スタッフ情報は未取込でも表示し、それ以外は取込があるときだけ表示する。
        /// </summary>
        public List<ImportStatus> GetImportStatus()
        {
            var batches = repo.GetBatches();
            var result = new List<ImportStatus>();
            foreach (var (kind, monthLabel, always) in new[]
            {
                (ImportKind.Conditions, "締日の月", true),
                (ImportKind.Ledger, "支給月", true),
                (ImportKind.Staff, "", true),
                (ImportKind.Attendance, "就業月", false),
                (ImportKind.Payroll, "支給月", false),
                (ImportKind.Insurance, "支給月", false),
            })
            {
                var list = batches.Where(b => b.Kind == kind).ToList();
                if (list.Count == 0 && !always)
                {
                    continue;
                }
                var months = list.SelectMany(BatchMonths).Distinct().Order().ToList();
                var missing = new List<string>();
                if (months.Count > 1)
                {
                    var set = months.ToHashSet();
                    for (var m = MonthStart(months[0]); m < MonthStart(months[^1]); m = m.AddMonths(1))
                    {
                        if (!set.Contains($"{m:yyyy-MM}"))
                        {
                            missing.Add($"{m:yyyy-MM}");
                        }
                    }
                }
                var last = list.OrderByDescending(b => b.ImportedAt).FirstOrDefault();
                result.Add(new ImportStatus(kind, monthLabel, months, missing, last?.ImportedAt, last?.FileName,
                    kind == ImportKind.Staff ? repo.GetStaff().Count : null));
            }
            return result;
        }

        private static DateOnly MonthStart(string month) => DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>取込に含まれる月。以前の取込（Months を持たない）は、賃金台帳CSVならデータから求め、それ以外は対象月を使う</summary>
        private IEnumerable<string> BatchMonths(ImportBatch batch)
        {
            if (batch.Months.Count > 0)
            {
                return batch.Months;
            }
            if (batch.Kind == ImportKind.Ledger)
            {
                return SnLedgerOf(batch).Keys.Select(k => $"{k.Month:yyyy-MM}").Distinct();
            }
            return batch.TargetMonth == null || batch.Kind == ImportKind.Staff ? [] : [batch.TargetMonth];
        }

        /// <summary>賃金台帳CSVの取込（取込日時の順）</summary>
        private List<ImportBatch> SnLedgerBatches() =>
            repo.GetBatches().Where(b => b.Kind == ImportKind.Ledger).OrderBy(b => b.ImportedAt).ToList();

        /// <summary>
        /// 取込ごとの賃金台帳CSVの値（キャッシュ）。1年分・全員のCSVは保存データが数十MBになり、
        /// 画面を開くたびに読み直すと遅いため、一度読んだ取込はメモリに保持する（取込データは確定後に変わらない）。
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<(string Emp, DateOnly Month), LedgerMonth>> snLedgerCache = new();

        private Dictionary<(string Emp, DateOnly Month), LedgerMonth> SnLedgerOf(ImportBatch batch) => snLedgerCache.GetOrAdd(batch.Id, _ =>
        {
            // 削除された取込のキャッシュは捨てる
            var alive = repo.GetBatches().Select(b => b.Id).ToHashSet();
            foreach (var id in snLedgerCache.Keys.Where(id => !alive.Contains(id)))
            {
                snLedgerCache.TryRemove(id, out var _);
            }
            var inBatch = new Dictionary<(string Emp, DateOnly Month), LedgerMonth>();
            foreach (var record in repo.GetBatchData(batch.Id).Payroll)
            {
                var key = (record.EmployeeNo, new DateOnly(record.PayDate.Year, record.PayDate.Month, 1));
                var ledger = SnLedgerFormat.ToLedger(record, null, batch.FileName);
                if (inBatch.TryGetValue(key, out var existing))
                {
                    existing.Merge(ledger);
                }
                else
                {
                    inBatch[key] = ledger;
                }
            }
            return inBatch;
        });

        /// <summary>
        /// 入力結果一覧から計算した賃金台帳（スタッフ番号・支給月の添字 → 1か月分）。支給年が year の月だけ。
        /// 締日の月ごとに、同じスタッフ・受注は後から取り込んだ行を使い（GetConditions）、スタッフごとに合算して ConditionLedger で計算する
        /// </summary>
        public Dictionary<(string Emp, int Index), LedgerMonth> GetConditionLedgers(int year, string? employeeNo = null)
        {
            var settings = repo.GetSettings();
            var masters = MasterSet.Load(repo);
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            var orderPrefectures = repo.GetOrders().GroupBy(o => o.OrderNo).ToDictionary(g => g.Key, g => g.First().Prefecture);
            var result = new Dictionary<(string, int), LedgerMonth>();
            var months = repo.GetBatches().Where(b => b.Kind == ImportKind.Conditions && b.TargetMonth != null).Select(b => b.TargetMonth!).Distinct();
            foreach (var month in months)
            {
                var conditions = GetConditions(month);
                var batchNames = repo.GetBatches().Where(b => conditions.Values.Any(c => c.BatchId == b.Id)).Select(b => b.FileName).Distinct();
                var source = "入力結果一覧（" + string.Join("、", batchNames) + "）";
                foreach (var group in conditions.Values.Select(v => v.Condition).Where(c => employeeNo == null || c.EmployeeNo == employeeNo).GroupBy(c => c.EmployeeNo))
                {
                    var member = staff.GetValueOrDefault(group.Key) ?? new StaffMember { EmployeeNo = group.Key, Name = group.First().StaffName };
                    var ledger = ConditionLedger.Build(member, group.OrderBy(c => c.LineNo).ToList(), settings, masters, source, orderPrefectures);
                    if (ledger.PayDate.Year == year)
                    {
                        result[(group.Key, ledger.PayDate.Month - 1)] = ledger;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 指定した期間（開始月から12か月。支給月）の賃金台帳。年をまたぐ場合は、2年分の台帳から該当する月を並べる。
        /// </summary>
        public Dictionary<string, LedgerMonth?[]> GetLedgerBook(LedgerPeriod period, string? employeeNo = null, LedgerSource source = LedgerSource.Calculated, bool limited = false) =>
            limited ? GetLimitedBook(period, employeeNo, source) : JoinYears(period, year => GetLedgerBook(year, employeeNo, source));

        /// <summary>
        /// 上限内補正（試算）の賃金台帳。年の上限は起算月からの12か月（就業月）で判定するため、表示する期間にかかる年度をすべて計算してから、期間の月を取り出す。
        /// 保存はせず、実績から都度計算する
        /// </summary>
        private Dictionary<string, LedgerMonth?[]> GetLimitedBook(LedgerPeriod period, string? employeeNo, LedgerSource source)
        {
            var settings = repo.GetSettings();
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            var years = new Dictionary<int, Dictionary<string, LedgerMonth?[]>>();
            Dictionary<string, LedgerMonth?[]> Book(int year) => years.TryGetValue(year, out var b) ? b : years[year] = GetLedgerBook(year, employeeNo, source);
            // 就業月の翌月に支給するため、年度の最初の支給月は起算月の翌月
            var start = settings.WorkYearStartMonth % 12 + 1;
            for (var year = LedgerPeriod.YearOf(period.First, start); year <= LedgerPeriod.YearOf(period.Last, start); year++)
            {
                foreach (var (emp, months) in JoinYears(new LedgerPeriod(year, start), Book))
                {
                    LimitAdjuster.Apply(months.OfType<LedgerMonth>().ToList(), settings, staff.GetValueOrDefault(emp) ?? new StaffMember { EmployeeNo = emp });
                }
            }
            return JoinYears(period, Book);
        }

        /// <summary>支給年ごとの台帳から、期間（開始月から12か月）の月を並べる</summary>
        private static Dictionary<string, LedgerMonth?[]> JoinYears(LedgerPeriod period, Func<int, Dictionary<string, LedgerMonth?[]>> book)
        {
            if (period.StartMonth == 1)
            {
                return book(period.Year);
            }
            var offset = period.StartMonth - 1;
            var result = new Dictionary<string, LedgerMonth?[]>();
            foreach (var (year, from, to) in new[] { (period.Year, offset, 12), (period.Year + 1, 0, offset) })
            {
                foreach (var (emp, months) in book(year))
                {
                    for (var m = from; m < to; m++)
                    {
                        if (months[m] != null)
                        {
                            if (!result.TryGetValue(emp, out var row))
                            {
                                result[emp] = row = new LedgerMonth?[12];
                            }
                            row[(m - offset + 12) % 12] = months[m];
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 指定年（支給年）の賃金台帳。スタッフ番号 → 支給月（1～12月）ごとの値。
        /// source が Calculated（既定）の場合は、勤務表（補正後）から本システムで計算した値（賃金の修正を反映）を使い、
        /// 給与計算書CSVの差引支給額を比較用に持つ。Payroll の場合は、給与計算書CSVを取り込んだ月はその値、未取込の月は本システムの計算値を使う。
        /// </summary>
        public Dictionary<string, LedgerMonth?[]> GetLedgerBook(int year, string? employeeNo = null, LedgerSource source = LedgerSource.Calculated)
        {
            var settings = repo.GetSettings();
            var staff = repo.GetStaff().ToDictionary(s => s.EmployeeNo);
            var book = new Dictionary<string, LedgerMonth?[]>();
            LedgerMonth?[] Row(string emp) => book.TryGetValue(emp, out var row) ? row : book[emp] = new LedgerMonth?[12];

            var payrollBook = new Dictionary<(string Emp, int Index), LedgerMonth>();
            var payrolls = repo.GetBatches().Where(b => b.Kind == ImportKind.Payroll && b.TargetMonth?.StartsWith($"{year}-") == true)
                .GroupBy(b => b.TargetMonth).Select(g => g.OrderByDescending(b => b.ImportedAt).First());
            foreach (var batch in payrolls)
            {
                foreach (var record in repo.GetBatchData(batch.Id).Payroll.Where(r => employeeNo == null || r.EmployeeNo == employeeNo))
                {
                    payrollBook[(record.EmployeeNo, record.PayDate.Month - 1)] = LedgerMonth.FromPayroll(record, staff.GetValueOrDefault(record.EmployeeNo), batch.FileName);
                }
            }
            if (source == LedgerSource.Payroll)
            {
                foreach (var ((emp, index), ledger) in payrollBook)
                {
                    Row(emp)[index] = ledger;
                }
            }
            // 賃金台帳CSV（スタッフナビゲーター）。給与計算書CSVがない月は、本システムの計算との比較（参考の差引支給額）にも使う
            var compareBook = new Dictionary<(string Emp, int Index), LedgerMonth>(payrollBook);
            foreach (var ((emp, month), ledger) in GetSnLedgerMonths(employeeNo, year))
            {
                if (source == LedgerSource.SnLedger)
                {
                    Row(emp)[month.Month - 1] = ledger;
                }
                compareBook.TryAdd((emp, month.Month - 1), ledger);
            }

            // 入力結果一覧を取り込んだ月は、入力結果一覧から本システムで計算する（タイムシートからの試算より優先）
            if (source == LedgerSource.Calculated)
            {
                foreach (var ((emp, index), ledger) in GetConditionLedgers(year, employeeNo))
                {
                    ledger.PayrollNetPay = compareBook.GetValueOrDefault((emp, index))?.NetPay;
                    Row(emp)[index] = ledger;
                }
            }

            var workMonths = GetMonths().Where(m => PayDateFor(DateOnly.ParseExact(m + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture), settings).Year == year);
            foreach (var month in workMonths)
            {
                var view = Build(month);
                var index = view.PayDate.Month - 1;
                foreach (var s in view.Staff.Where(s => employeeNo == null || s.Staff.EmployeeNo == employeeNo))
                {
                    var row = Row(s.Staff.EmployeeNo);
                    if (row[index] == null)
                    {
                        var estimate = LaborCalculator.Estimate(s, view);
                        estimate.Source = view.SourceLabel;
                        estimate.PayrollNetPay = compareBook.GetValueOrDefault((s.Staff.EmployeeNo, index))?.NetPay;
                        row[index] = estimate;
                    }
                    else
                    {
                        // 給与計算書の月でも、勤務表の補正件数は表示する
                        row[index]!.CorrectionCount = s.Summary.CorrectionCount;
                    }
                }
            }

            return book;
        }

        /// <summary>スタッフ番号 → 就業先（取り込んだタイムシートのすべての月）</summary>
        public Dictionary<string, HashSet<string>> GetStaffWorkplaces()
        {
            var orders = repo.GetOrders().ToDictionary(o => o.OrderNo, o => o.Workplace);
            var result = new Dictionary<string, HashSet<string>>();
            foreach (var batch in repo.GetBatches().Where(b => b.Kind == ImportKind.Attendance))
            {
                foreach (var r in repo.GetBatchData(batch.Id).Records)
                {
                    if (!result.TryGetValue(r.EmployeeNo, out var set))
                    {
                        result[r.EmployeeNo] = set = [];
                    }
                    set.Add(orders.GetValueOrDefault(r.OrderNo, r.OrderNo));
                }
            }
            return result;
        }

        public string? AddCorrection(string month, string employeeNo, string orderNo, DateOnly date, AttendanceValues after,
            string reason, string? evidence, string user)
        {
            var view = GetMonth(month);
            var staffMonth = view?.Staff.FirstOrDefault(s => s.Staff.EmployeeNo == employeeNo);
            var sheet = staffMonth?.Sheets.FirstOrDefault(s => s.Order.OrderNo == orderNo);
            var day = sheet?.Days.FirstOrDefault(d => d.Date == date);
            if (view == null || staffMonth == null || sheet == null || day == null)
            {
                return "対象の勤務データが見つかりません。";
            }
            if (string.IsNullOrWhiteSpace(reason))
            {
                return "補正理由を入力してください。";
            }
            if (after.Kind.HasTimes())
            {
                if (after.Kind.RequiresTimes() && (after.Start == null || after.End == null))
                {
                    return "出勤・休日出勤の場合は、始業と終業を入力してください（日をまたぐ場合は 32:00 のように入力）。";
                }
                if (after.Start != null && after.End != null && after.End <= after.Start)
                {
                    return "終業は始業より後の時刻を入力してください。日をまたぐ場合は 24:00 以降（例：翌朝8時 → 32:00）で入力します。";
                }
                if (after.BreakMinutes is < 0 or > 600)
                {
                    return "休憩時間の値が正しくありません。";
                }
            }
            else
            {
                after = new AttendanceValues(after.Kind, null, null, 0);
            }
            var current = day.Effective ?? new AttendanceValues(DayKind.NoWork, null, null, 0);
            if (after == current)
            {
                return "変更内容がありません。";
            }

            var now = Clock.Now;
            var correction = new Correction
            {
                Id = $"C{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
                BatchId = sheet.BatchId,
                Month = view.Month,
                EmployeeNo = employeeNo,
                StaffName = staffMonth.Staff.Name,
                OrderNo = orderNo,
                OrderName = sheet.Order.Name,
                Date = date,
                Before = day.Effective,
                After = after,
                Reason = reason.Trim(),
                Evidence = string.IsNullOrWhiteSpace(evidence) ? null : evidence.Trim(),
                CorrectedBy = user,
                CorrectedAt = now,
            };
            repo.AddCorrection(correction);
            repo.AddLog(user, "補正", $"{staffMonth.Staff.Name}（{employeeNo}）{date:yyyy/MM/dd} {sheet.Order.Name}：" +
                $"{correction.Before?.Describe() ?? "データなし"} → {after.Describe()}（理由：{correction.Reason}）", now);
            return null;
        }

        /// <summary>計算した賃金を項目ごとに修正する（計算結果は残し、修正後の金額・理由を履歴として記録する）</summary>
        public string? AddWageAdjustment(string month, string employeeNo, WageItem item, long amount, string reason, string? evidence, string user)
        {
            var view = GetMonth(month);
            var staffMonth = view?.Staff.FirstOrDefault(s => s.Staff.EmployeeNo == employeeNo);
            if (view == null || staffMonth == null)
            {
                return "対象のスタッフが見つかりません。";
            }
            if (string.IsNullOrWhiteSpace(reason))
            {
                return "修正理由を入力してください。";
            }
            if (amount is < 0 or > 10_000_000)
            {
                return "金額の値が正しくありません。";
            }
            var before = staffMonth.Wages.Final(item);
            if (before == amount)
            {
                return "変更内容がありません。";
            }
            var now = Clock.Now;
            var adjustment = new WageAdjustment
            {
                Id = $"W{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
                Month = view.Month,
                EmployeeNo = employeeNo,
                StaffName = staffMonth.Staff.Name,
                Item = item,
                Calculated = staffMonth.Wages.Calculated.GetValueOrDefault(item),
                Before = before,
                After = amount,
                Reason = reason.Trim(),
                Evidence = string.IsNullOrWhiteSpace(evidence) ? null : evidence.Trim(),
                AdjustedBy = user,
                AdjustedAt = now,
            };
            repo.UpdateWageAdjustments(list => list.Add(adjustment));
            repo.AddLog(user, "賃金修正", $"{staffMonth.Staff.Name}（{employeeNo}）{Fmt.Month(view.Month)} {item.Label()}：" +
                $"{Fmt.Yen(before)}円 → {Fmt.Yen(amount)}円（理由：{adjustment.Reason}）", now);
            return null;
        }

        /// <summary>賃金の修正を取り消す（計算額に戻す。記録は削除しない）</summary>
        public string? RevokeWageAdjustment(string id, string user)
        {
            WageAdjustment? target = null;
            repo.UpdateWageAdjustments(list =>
            {
                target = list.FirstOrDefault(a => a.Id == id && !a.Revoked);
                if (target != null)
                {
                    // 同じ項目の修正はまとめて取り消し、計算額に戻す
                    foreach (var a in list.Where(a => !a.Revoked && a.Month == target.Month && a.EmployeeNo == target.EmployeeNo && a.Item == target.Item))
                    {
                        a.Revoked = true;
                        a.RevokedBy = user;
                        a.RevokedAt = Clock.Now;
                    }
                }
            });
            if (target == null)
            {
                return "対象の修正が見つからないか、すでに取消済みです。";
            }
            repo.AddLog(user, "賃金修正", $"{target.StaffName}（{target.EmployeeNo}）{Fmt.Month(target.Month)} {target.Item.Label()} の修正を取り消し、計算額に戻しました");
            return null;
        }

        public string? RevokeCorrection(string id, string reason, string user)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                return "取消理由を入力してください。";
            }
            var target = repo.GetCorrections().FirstOrDefault(c => c.Id == id);
            if (target == null || !repo.RevokeCorrection(id, user, reason.Trim(), Clock.Now))
            {
                return "対象の補正が見つからないか、すでに取消済みです。";
            }
            repo.AddLog(user, "補正取消", $"{target.StaffName}（{target.EmployeeNo}）{target.Date:yyyy/MM/dd} の補正を取り消しました（理由：{reason.Trim()}）");
            return null;
        }
    }
}
