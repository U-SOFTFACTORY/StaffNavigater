using System.Text.Json.Serialization;
using StaffNavi.Services;

namespace StaffNavi.Models
{
    /// <summary>
    /// 出欠（スタッフナビゲーターのタイムシートの「出欠」欄。HolidayWork・NoWork は本システムの補正用）
    /// </summary>
    public enum DayKind
    {
        Work,
        Absence,
        PaidLeave,
        HalfPaidLeave,
        SpecialLeave,
        HourlyPaidLeave,
        Leave2,
        Leave3,
        Leave4,
        HolidayWork,
        NoWork,
    }

    /// <summary>取込CSVの種類</summary>
    public enum ImportKind
    {
        Attendance,
        Staff,
        Payroll,
        /// <summary>入力結果一覧CSV（受注引当ごとの単価・時間の端数処理）</summary>
        Conditions,
        /// <summary>月別社会保険料一覧CSV</summary>
        Insurance,
        /// <summary>賃金台帳CSV（スタッフナビゲーターの給与管理｜賃金台帳印刷｜CSV。スタッフ×月の61項目）</summary>
        Ledger,
    }

    public static class DayKindExtensions
    {
        /// <summary>補正画面で選べる出欠</summary>
        public static readonly DayKind[] Selectable = [DayKind.Work, DayKind.HolidayWork, DayKind.HalfPaidLeave, DayKind.PaidLeave, DayKind.SpecialLeave, DayKind.Absence, DayKind.NoWork];

        /// <summary>
        /// タイムシートCSVの「出欠状況」コード。勤務表（実績）の出欠の選択肢の並び（出勤・欠勤・有給・半給・特休・時有給・休２・休３・休４）を
        /// 0から順に割り当てた想定（0＝出勤は実データで確認済み。1以降は要確認）。
        /// </summary>
        private static readonly DayKind[] StatusCodes =
            [DayKind.Work, DayKind.Absence, DayKind.PaidLeave, DayKind.HalfPaidLeave, DayKind.SpecialLeave, DayKind.HourlyPaidLeave, DayKind.Leave2, DayKind.Leave3, DayKind.Leave4];

        public static string Label(this DayKind kind) => kind switch
        {
            DayKind.Work => "出勤",
            DayKind.Absence => "欠勤",
            DayKind.PaidLeave => "有給",
            DayKind.HalfPaidLeave => "半給",
            DayKind.SpecialLeave => "特休",
            DayKind.HourlyPaidLeave => "時有給",
            DayKind.Leave2 => "休２",
            DayKind.Leave3 => "休３",
            DayKind.Leave4 => "休４",
            DayKind.HolidayWork => "休日出勤",
            DayKind.NoWork => "勤務なし",
            _ => "",
        };

        /// <summary>始業・終業の時刻を持つ出欠（半給は半日勤務がある場合に時刻を入れる）</summary>
        public static bool HasTimes(this DayKind kind) => kind is DayKind.Work or DayKind.HolidayWork or DayKind.HalfPaidLeave or DayKind.HourlyPaidLeave;

        /// <summary>時刻の入力が必須の出欠</summary>
        public static bool RequiresTimes(this DayKind kind) => kind is DayKind.Work or DayKind.HolidayWork;

        public static bool TryParseStatus(string? text, out DayKind kind)
        {
            var value = text?.Trim() ?? "";
            if (int.TryParse(value, out var code) && code >= 0 && code < StatusCodes.Length)
            {
                kind = StatusCodes[code];
                return true;
            }
            var found = StatusCodes.FirstOrDefault(k => k.Label() == value, (DayKind)(-1));
            kind = found == (DayKind)(-1) ? DayKind.Work : found;
            return found != (DayKind)(-1);
        }

        public static int StatusCode(this DayKind kind) => Math.Max(0, Array.IndexOf(StatusCodes, kind == DayKind.HolidayWork ? DayKind.Work : kind));
    }

    public static class ImportKindExtensions
    {
        public static string Label(this ImportKind kind) => kind switch
        {
            ImportKind.Attendance => "タイムシート",
            ImportKind.Staff => "スタッフ情報",
            ImportKind.Conditions => "入力結果一覧",
            ImportKind.Insurance => "月別社会保険料一覧",
            ImportKind.Ledger => "賃金台帳",
            _ => "給与計算書",
        };

        /// <summary>対象月の後ろに付ける文字（給与計算書・月別社会保険料一覧は支給月）</summary>
        public static string MonthSuffix(this ImportKind kind) => kind is ImportKind.Payroll or ImportKind.Insurance or ImportKind.Ledger ? "支給" : "";

        public static string Pill(this ImportKind kind) => kind switch
        {
            ImportKind.Attendance => "pill-blue",
            ImportKind.Payroll => "pill-green",
            ImportKind.Ledger => "pill-green",
            ImportKind.Conditions => "pill-purple",
            ImportKind.Insurance => "pill-orange",
            _ => "pill-gray",
        };
    }

    /// <summary>スタッフ情報（スタッフナビゲーターの「スタッフ全データ」CSVのうち、労務資料に使う項目）</summary>
    public class StaffMember
    {
        /// <summary>スタッフ番号（スタッフナビゲーターと同じく1～8桁の数字）</summary>
        public string EmployeeNo { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kana { get; set; } = "";
        public string Gender { get; set; } = "";
        public DateOnly? BirthDate { get; set; }
        /// <summary>ｽﾀｯﾌ区分（例：派・ｱﾙ《有雇･社保無》）</summary>
        public string Category { get; set; } = "";
        /// <summary>雇用形態（一般／短時間労働者 など）</summary>
        public string EmploymentForm { get; set; } = "";
        public DateOnly? HireDate { get; set; }
        public bool Retired { get; set; }
        public DateOnly? RetireDate { get; set; }
        public bool HealthInsured { get; set; }
        public int HealthGrade { get; set; }
        public bool PensionInsured { get; set; }
        public int PensionGrade { get; set; }
        public bool CareInsured { get; set; }
        public bool EmploymentInsured { get; set; }
        /// <summary>健康保険料率の都道府県（スタッフ全データの「保険料率」。例：東京 → 東京都）</summary>
        public string InsurancePrefecture { get; set; } = "";
        /// <summary>税区分（甲欄／乙欄）</summary>
        public string TaxCategory { get; set; } = "";
        public int Dependents { get; set; }
        /// <summary>住民税（7月以降の月額）</summary>
        public int ResidentTax { get; set; }
        /// <summary>１日あたり有給時間</summary>
        public decimal PaidLeaveHoursPerDay { get; set; } = 8;
        /// <summary>郵便番号・住所（住所1〜3をつなげたもの）・電話番号（賃金台帳のヘッダーに印字する）</summary>
        public string PostalCode { get; set; } = "";
        public string Address { get; set; } = "";
        public string Phone { get; set; } = "";

        /// <summary>指定日時点の年齢</summary>
        public int? AgeAt(DateOnly date)
        {
            if (BirthDate is not { } birth)
            {
                return null;
            }
            var age = date.Year - birth.Year;
            return date < birth.AddYears(age) ? age - 1 : age;
        }
    }

    /// <summary>
    /// 受注（スタッフナビゲーターの受注。SSの勤務帯ごとに受注が分かれ、タイムシートは受注ごとに作成される）
    /// </summary>
    public class WorkOrder
    {
        /// <summary>受注番号（8桁）</summary>
        public string OrderNo { get; set; } = "";
        /// <summary>受注名称</summary>
        public string Name { get; set; } = "";
        /// <summary>請負先</summary>
        public string Client { get; set; } = "";
        /// <summary>就業先（SS）</summary>
        public string Workplace { get; set; } = "";
        public string Address { get; set; } = "";
        public string Area { get; set; } = "";
        public string JobDescription { get; set; } = "";
        /// <summary>業務内容２（勤務帯：A勤・B勤・夜間 など）</summary>
        public string ShiftName { get; set; } = "";
        /// <summary>所定の始業（分。24時以降は 24:00＋）</summary>
        public int ShiftStart { get; set; }
        /// <summary>所定の終業（分。翌日にまたがる場合は 1440 を超える。例：32:00＝1920）</summary>
        public int ShiftEnd { get; set; }
        /// <summary>所定労働時間（分）。これを超えた分を普通残・深夜残とする</summary>
        public int StandardMinutes { get; set; } = 480;
        /// <summary>支払単価（基本・時給）</summary>
        public int HourlyWage { get; set; }
        /// <summary>交通費（日額・非課税）</summary>
        public int CommutePerDay { get; set; }

        [JsonIgnore]
        public string ShiftLabel => $"{Fmt.Clock(ShiftStart)}-{Fmt.Clock(ShiftEnd)}";

        /// <summary>就業先の都道府県（所在地から判断。最低賃金の判定に使う）</summary>
        [JsonIgnore]
        public string? Prefecture => MasterData.FindPrefecture(Address);
    }

    /// <summary>
    /// 1日分の勤務内容（補正前後の比較単位）。時刻は0:00からの分で持ち、日をまたぐ終業は 24:00 以降（例：32:00）で表す
    /// </summary>
    public record AttendanceValues(DayKind Kind, int? Start, int? End, int BreakMinutes)
    {
        public string Describe()
        {
            if (!Kind.HasTimes() || (Kind == DayKind.HalfPaidLeave && Start == null && End == null))
            {
                return Kind.Label();
            }
            var start = Start != null ? Fmt.Clock(Start) : "--:--";
            var end = End != null ? Fmt.Clock(End) : "--:--";
            return $"{Kind.Label()} {start}-{end} 休憩{BreakMinutes}分";
        }
    }

    /// <summary>タイムシートCSVの1行（原本データ。取込後は変更しない）</summary>
    public class AttendanceRecord
    {
        public int LineNo { get; set; }
        public string EmployeeNo { get; set; } = "";
        public string OrderNo { get; set; } = "";
        public DateOnly Date { get; set; }
        public int DataNo { get; set; } = 1;
        /// <summary>出欠状況（CSVの値そのまま）</summary>
        public string Status { get; set; } = "";
        public DayKind Kind { get; set; }
        public int? Start { get; set; }
        public int? End { get; set; }
        public int BreakMinutes { get; set; }

        [JsonIgnore]
        public AttendanceValues Values => new(Kind, Start, End, BreakMinutes);
    }

    /// <summary>給与計算書CSVの1行／賃金台帳CSVの1行（スタッフナビゲーターの計算結果。項目名→値をそのまま保持する）</summary>
    public class PayrollRecord
    {
        public int LineNo { get; set; }
        public string EmployeeNo { get; set; } = "";
        public string Name { get; set; } = "";
        public DateOnly PayDate { get; set; }
        public Dictionary<string, string> Values { get; set; } = [];
    }

    public class ImportIssue
    {
        public const string Error = "エラー";
        public const string Warning = "警告";

        public int LineNo { get; set; }
        public string Level { get; set; } = Warning;
        public string? EmployeeNo { get; set; }
        public DateOnly? Date { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>取込履歴</summary>
    public class ImportBatch
    {
        public string Id { get; set; } = "";
        public ImportKind Kind { get; set; }
        public string FileName { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public string Encoding { get; set; } = "";
        public DateTimeOffset ImportedAt { get; set; }
        public string ImportedBy { get; set; } = "";
        /// <summary>タイムシート：就業月、給与計算書：支給月（yyyy-MM）</summary>
        public string? TargetMonth { get; set; }
        /// <summary>タイムシートに含まれる受注番号</summary>
        public List<string> OrderNos { get; set; } = [];
        /// <summary>このファイルに含まれる月（yyyy-MM。賃金台帳：支給月、入力結果一覧：締日の月）。取込状況の表示用</summary>
        public List<string> Months { get; set; } = [];
        public int RowCount { get; set; }
        public int WarningCount { get; set; }
    }

    /// <summary>取込状況（種類ごと）。月は yyyy-MM</summary>
    public record ImportStatus(ImportKind Kind, string MonthLabel, List<string> Months, List<string> Missing,
        DateTimeOffset? LastImportedAt, string? LastFileName, int? StaffCount)
    {
        public string? Latest => Months.Count > 0 ? Months[^1] : null;
        public bool Imported => LastImportedAt != null;
    }

    public class BatchData
    {
        public List<AttendanceRecord> Records { get; set; } = [];
        public List<StaffMember> Staff { get; set; } = [];
        public List<PayrollRecord> Payroll { get; set; } = [];
        public List<PayCondition> Conditions { get; set; } = [];
        public List<InsuranceRecord> Insurance { get; set; } = [];
        public List<ImportIssue> Issues { get; set; } = [];
    }

    /// <summary>取込確認待ちのCSV</summary>
    public class PendingImport
    {
        public string Token { get; set; } = "";
        public ImportKind? Kind { get; set; }
        public string FileName { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public string Encoding { get; set; } = "";
        public string? TargetMonth { get; set; }
        public List<string> OrderNos { get; set; } = [];
        public string UploadedBy { get; set; } = "";
        public DateTimeOffset UploadedAt { get; set; }
        public List<string> Notices { get; set; } = [];
        public BatchData Data { get; set; } = new();

        /// <summary>このファイルに含まれる月（yyyy-MM。賃金台帳：支給月、入力結果一覧：締日の月）</summary>
        [JsonIgnore]
        public List<string> Months => Kind switch
        {
            ImportKind.Ledger => Data.Payroll.Select(r => r.PayDate.ToString("yyyy-MM")).Distinct().Order().ToList(),
            ImportKind.Conditions => Data.Conditions.Select(c => c.CloseDate.ToString("yyyy-MM")).Distinct().Order().ToList(),
            _ => TargetMonth == null ? [] : [TargetMonth],
        };

        [JsonIgnore]
        public int ErrorCount => Data.Issues.Count(i => i.Level == ImportIssue.Error);

        [JsonIgnore]
        public int WarningCount => Data.Issues.Count(i => i.Level == ImportIssue.Warning);

        [JsonIgnore]
        public int RowCount => Kind switch
        {
            ImportKind.Attendance => Data.Records.Count,
            ImportKind.Payroll or ImportKind.Ledger => Data.Payroll.Count,
            ImportKind.Conditions => Data.Conditions.Count,
            ImportKind.Insurance => Data.Insurance.Count,
            _ => Data.Staff.Count,
        };

        [JsonIgnore]
        public bool CanCommit => Kind != null && ErrorCount == 0;
    }

    /// <summary>労務資料側での補正記録（取込データ・スタッフナビゲーターの正データは変更しない）</summary>
    public class Correction
    {
        public string Id { get; set; } = "";
        public string BatchId { get; set; } = "";
        public string Month { get; set; } = "";
        public string EmployeeNo { get; set; } = "";
        public string StaffName { get; set; } = "";
        public string OrderNo { get; set; } = "";
        public string OrderName { get; set; } = "";
        public DateOnly Date { get; set; }
        public AttendanceValues? Before { get; set; }
        public AttendanceValues After { get; set; } = new(DayKind.Work, null, null, 0);
        public string Reason { get; set; } = "";
        public string? Evidence { get; set; }
        public string CorrectedBy { get; set; } = "";
        public DateTimeOffset CorrectedAt { get; set; }
        public bool Revoked { get; set; }
        public string? RevokedBy { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public string? RevokeReason { get; set; }
    }

    public class OperationLog
    {
        public DateTimeOffset At { get; set; }
        public string User { get; set; } = "";
        public string Category { get; set; } = "";
        public string Message { get; set; } = "";
    }

    /// <summary>時間の端数処理</summary>
    public enum RoundingMode
    {
        /// <summary>切り捨て</summary>
        Floor,
        /// <summary>四捨五入（単位の半分以上を切り上げ）</summary>
        Round,
        /// <summary>切り上げ</summary>
        Ceiling,
    }

    public static class RoundingModeExtensions
    {
        public static string Label(this RoundingMode mode) => mode switch
        {
            RoundingMode.Round => "四捨五入",
            RoundingMode.Ceiling => "切り上げ",
            _ => "切り捨て",
        };
    }

    /// <summary>
    /// 計算に使う都道府県（最低賃金の判定と健康保険料率の計算の両方に使う。名前は最初に最低賃金だけで作った名残）。
    /// 2026/12/14 決定：今はエリア別で運用し、社内の手続きが済んだら県別に切り替える
    /// </summary>
    public enum MinimumWageBasis
    {
        /// <summary>県別：就業先（SS）の都道府県（エリアの読み替えなし。健康保険料率はその月にいちばん長く働いた就業先）</summary>
        Workplace,
        /// <summary>エリア別：スタッフの支部（スタッフ全データCSVの「保険料率」。エリア設定の読み替えあり）</summary>
        StaffBranch,
    }

    /// <summary>時間の端数処理を行う単位</summary>
    public enum RoundingTarget
    {
        /// <summary>1日ごと（区分ごと）</summary>
        Day,
        /// <summary>1か月の合計（区分ごと）</summary>
        Month,
    }

    /// <summary>計算設定（本システムでの賃金計算に使う。保険料率・最低賃金はマスタの値を使う）</summary>
    public class LaborSettings
    {
        public string CompanyName { get; set; } = "";
        /// <summary>給与の支払日（締日は末日、支払いは翌月のこの日。土日の場合は直前の平日）</summary>
        public int PayDayOfMonth { get; set; } = 25;
        /// <summary>賃金台帳の1年の開始月（支給月）。1＝1月～12月、11＝11月～翌年10月。画面で一時的に変えることもできる</summary>
        public int LedgerStartMonth { get; set; } = 1;

        /// <summary>計算単位（分）。1＝1分単位（端数処理なし）</summary>
        public int RoundingUnit { get; set; } = 1;
        public RoundingMode RoundingMode { get; set; } = RoundingMode.Floor;
        public RoundingTarget RoundingTarget { get; set; } = RoundingTarget.Month;

        /// <summary>普通残の支給率（1＋割増率。例：1.25）</summary>
        public decimal OvertimeRate { get; set; } = 1.25m;
        /// <summary>月60時間を超える時間外の支給率（例：1.50）</summary>
        public decimal Over60Rate { get; set; } = 1.50m;
        /// <summary>休出の支給率（例：1.35）</summary>
        public decimal HolidayRate { get; set; } = 1.35m;
        /// <summary>深夜の割増率（例：0.25。深夜＝1＋割増率、深夜残＝普通残＋割増率）</summary>
        public decimal NightRate { get; set; } = 0.25m;

        public decimal IncomeTaxRate { get; set; } = 0.03063m;
        /// <summary>乙欄の所得税率（簡易）</summary>
        public decimal IncomeTaxRateOtsu { get; set; } = 0.1021m;
        /// <summary>スタッフ情報に保険料率（都道府県）がない場合の健康保険の都道府県</summary>
        public string DefaultInsurancePrefecture { get; set; } = "東京都";

        /// <summary>要確認：受注の単価が就業先の都道府県の最低賃金を下回る</summary>
        public bool CheckMinimumWage { get; set; } = true;
        /// <summary>最低賃金の判定に使う都道府県（就業先の都道府県のまま／スタッフの支部）</summary>
        public MinimumWageBasis MinimumWageBasis { get; set; } = MinimumWageBasis.StaffBranch;
        /// <summary>要確認：社会保険の加入状況と月の労働時間が合わない</summary>
        public bool CheckSocialInsurance { get; set; } = true;
        /// <summary>社会保険の確認に使う月の労働時間（時間）</summary>
        public int SocialInsuranceHours { get; set; } = 88;

        // ---- 労働時間・36協定の上限（マスタ管理｜労働時間・36協定マスタ。0＝判定しない） ----
        /// <summary>総労働時間の上限（月・年。時間）</summary>
        public int MonthlyWorkHours { get; set; } = 218;
        public int YearlyWorkHours { get; set; } = 1560;
        /// <summary>36協定の時間外労働の上限（月・年。時間）</summary>
        public int OvertimeMonthHours { get; set; } = 45;
        public int OvertimeYearHours { get; set; } = 360;
        /// <summary>36協定の特別条項の上限（月・年。時間）</summary>
        public int SpecialMonthHours { get; set; } = 60;
        public int SpecialYearHours { get; set; } = 720;
        /// <summary>年間の集計を始める月（36協定の起算月。就業月）</summary>
        public int WorkYearStartMonth { get; set; } = 4;
        /// <summary>上限内補正（試算）で、時間外を特別条項の上限に収めるか（false は36協定の上限）</summary>
        public bool AdjustToSpecial { get; set; }
    }
}
