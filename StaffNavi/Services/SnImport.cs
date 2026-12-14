using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// スタッフナビゲーターの「入力結果一覧CSV」「月別社会保険料一覧CSV」の読込。
    /// 単価・時間の端数処理・社会保険料はスタッフナビゲーターの設定（基本マスタ・受注・保険マスタ）で決まるため、
    /// その結果をCSVで取り込み、本システムで同じ設定を二重に持たないようにする。
    /// 実データのサンプルを受領していないため、項目名はマニュアル（P586～587、P619～624）の記載に合わせ、値の書き方の違いはできるだけ吸収する。
    /// </summary>
    public partial class CsvImportService
    {
        /// <summary>入力結果一覧CSVで必須の項目</summary>
        public static readonly string[] ConditionRequired = ["締日", "スタッフ番号", "受注番号"];

        /// <summary>
        /// 入力結果一覧CSVのうち、賃金の計算に使う項目（実際のCSV＝全項目出力の項目名）。
        /// マニュアルにある「単位時間端数（残業）」「合計時間端数設定（基本）（残業）」は、あれば使う（実際のCSVにはない）。
        /// </summary>
        public static readonly string[] ConditionHeaders =
        [
            "締日", "スタッフ番号", "スタッフ氏名", "受注番号", "受注名称",
            "単位時間", "単位時間端数", "合計計算端数設定",
            "単価－基本", "単価－普通残", "単価－深夜", "単価－深夜残", "単価－休出", "単価－有給手当（時）", "割増基礎単価", "時間外労働60h～－単価",
        ];

        /// <summary>月別社会保険料一覧CSVの項目（マニュアルP587の17項目）</summary>
        public static readonly string[] InsuranceHeaders =
        [
            "スタッフ番号", "スタッフ氏名", "税区分",
            "本人－健康保険", "本人－介護保険", "本人－厚生年金", "本人－厚年基金", "本人－雇用保険", "本人－合計額",
            "事業主－健康保険", "事業主－介護保険", "事業主－厚生年金", "事業主－厚年基金", "事業主－児童手当拠出金", "事業主－雇用保険", "事業主－労災保険料", "事業主－合計額",
        ];

        /// <summary>
        /// 項目名の表記ゆれを吸収したキー（半角・全角、ダッシュ記号の違い（―・－・−・-）、空白を同一視する）
        /// </summary>
        public static string SnKey(string name)
        {
            var text = name.Trim().Normalize(NormalizationForm.FormKC);
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (c is '‐' or '‑' or '‒' or '–' or '—' or '―' or '−' or '－' or '-')
                {
                    sb.Append('-');
                }
                else if (!char.IsWhiteSpace(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private void ParseConditions(PendingImport pending, List<string> header, List<string[]> rows)
        {
            var missing = ConditionRequired.Where(h => !header.Contains(SnKey(h))).ToList();
            if (missing.Count > 0)
            {
                AddIssue(pending, 1, ImportIssue.Error, $"必要な項目がありません：{string.Join("、", missing)}");
                return;
            }
            var notUsed = ConditionHeaders.Where(h => !header.Contains(SnKey(h))).ToList();
            if (notUsed.Count > 0)
            {
                pending.Notices.Add($"次の項目がないため、本システムの計算設定（設定画面）で補います：{string.Join("、", notUsed)}");
            }
            var staff = repo.GetStaff().Select(s => s.EmployeeNo).ToHashSet();
            // 同じスタッフ・受注・締日の行は後の行を使う（数か月分のファイルでは月が違えば別の条件）
            var seen = new Dictionary<(string, string, DateOnly), PayCondition>();

            for (var i = 1; i < rows.Count; i++)
            {
                var line = i + 1;
                var row = rows[i];
                if (row.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }
                string Get(string name) => header.IndexOf(SnKey(name)) is var x and >= 0 ? Cell(row, x) : "";
                var condition = new PayCondition
                {
                    LineNo = line,
                    EmployeeNo = TrimNo(Get("スタッフ番号")),
                    StaffName = Get("スタッフ氏名"),
                    OrderNo = Get("受注番号"),
                    OrderName = Get("受注名称"),
                };
                for (var c = 0; c < header.Count; c++)
                {
                    if (header[c] != "" && Cell(row, c) is { Length: > 0 } value)
                    {
                        condition.Values[header[c]] = value;
                    }
                }
                var errors = new List<string>();
                if (!DateOnly.TryParseExact(Get("締日"), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var close))
                {
                    errors.Add($"締日「{Get("締日")}」の形式が正しくありません。");
                }
                condition.CloseDate = close;
                if (condition.EmployeeNo == "")
                {
                    errors.Add("スタッフ番号が未入力です。");
                }
                if (condition.OrderNo == "")
                {
                    errors.Add("受注番号が未入力です。");
                }
                decimal? Price(string name)
                {
                    var text = Get(name).Replace(",", "").Replace("円", "").Trim();
                    if (text == "")
                    {
                        return null;
                    }
                    if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0)
                    {
                        return v;
                    }
                    // 「○」「×」（割増単価を使うかどうか）などの値は金額ではないため使わない
                    return null;
                }
                condition.Basic = Price("単価－基本");
                condition.Overtime = Price("単価－普通残");
                condition.Night = Price("単価－深夜");
                condition.NightOvertime = Price("単価－深夜残");
                condition.Holiday = Price("単価－休出");
                condition.PaidLeaveHourly = Price("単価－有給手当（時）");
                condition.PremiumBase = Price("割増基礎単価");
                condition.Over60 = Price("時間外労働60h～－単価");

                // 実際のCSVは「単位時間」（15分）と「単位時間端数」（切り捨て）が別の列。マニュアルの「15分切捨て」のような1つの値も読む
                var unitText = Get("単位時間");
                TimeRounding? Rounding(string total, string unit)
                {
                    foreach (var name in new[] { total, unit })
                    {
                        var text = Get(name);
                        if (text == "")
                        {
                            continue;
                        }
                        if (ParseTimeRounding(text) is { } r)
                        {
                            return r;
                        }
                        if (unitText != "" && ParseTimeRounding(unitText + text) is { } combined)
                        {
                            return combined;
                        }
                        AddIssue(pending, line, ImportIssue.Warning, $"{name}「{text}」を読み取れないため、本システムの計算設定で計算します。", condition.EmployeeNo);
                    }
                    return null;
                }
                condition.BasicRounding = Rounding("合計時間端数設定（基本）", "単位時間端数");
                condition.OvertimeRounding = Rounding("合計時間端数設定（残業）", "単位時間端数（残業）");
                // 残業用の項目がないCSV（実際のCSV）では、残業も基本と同じ端数処理
                condition.OvertimeRounding ??= condition.BasicRounding;
                // 合計計算端数設定：「日毎処理」＝1日ごとに端数処理／「合計」＝月の合計で端数処理（実際のCSVの値）。
                // 「切り捨て」などの値なら、金額の1円未満の端数処理として読む
                if (Get("合計計算端数設定") is { Length: > 0 } amountText && PayCondition.ParseRoundDaily(amountText) == null)
                {
                    condition.AmountRounding = ParseRoundingMode(amountText);
                    if (condition.AmountRounding == null)
                    {
                        AddIssue(pending, line, ImportIssue.Warning, $"合計計算端数設定「{amountText}」を読み取れないため、本システムの計算設定で計算します。", condition.EmployeeNo);
                    }
                }

                foreach (var error in errors)
                {
                    AddIssue(pending, line, ImportIssue.Error, error, condition.EmployeeNo);
                }
                if (errors.Count > 0)
                {
                    continue;
                }
                if (staff.Count > 0 && !staff.Contains(condition.EmployeeNo))
                {
                    AddIssue(pending, line, ImportIssue.Warning, "スタッフ情報に存在しないスタッフです。", condition.EmployeeNo);
                }
                if (condition.Basic == null)
                {
                    AddIssue(pending, line, ImportIssue.Warning, "単価－基本が空欄のため、基本の単価は受注一覧の支払単価を使います。", condition.EmployeeNo);
                }
                if (seen.TryGetValue((condition.EmployeeNo, condition.OrderNo, condition.CloseDate), out var previous))
                {
                    AddIssue(pending, line, ImportIssue.Warning, $"同じスタッフ・受注の行が複数あります（{previous.LineNo}行目）。後の行の条件を使います。", condition.EmployeeNo);
                    pending.Data.Conditions.Remove(previous);
                }
                seen[(condition.EmployeeNo, condition.OrderNo, condition.CloseDate)] = condition;
                pending.Data.Conditions.Add(condition);
            }

            var months = pending.Data.Conditions.Select(c => c.CloseDate.ToString("yyyy-MM")).Distinct().ToList();
            if (months.Count > 1)
            {
                // 数か月分をまとめて取り込む場合。確定時に締日の月ごとに分けて登録する
                months = months.Order().ToList();
                pending.TargetMonth = months[^1];
                pending.OrderNos = pending.Data.Conditions.Select(c => c.OrderNo).Distinct().Order().ToList();
                var already = months.Where(m => repo.GetBatches().Any(b => b.Kind == ImportKind.Conditions && b.TargetMonth == m)).ToList();
                if (already.Count > 0)
                {
                    pending.Notices.Add($"{string.Join("・", already.Select(Fmt.Month))}締めの入力結果一覧は取込済みです。取込を確定すると、同じスタッフ・受注の条件は今回のデータを使います。");
                }
                pending.Notices.Add($"{Fmt.Month(months[0])}～{Fmt.Month(months[^1])}締め（{months.Count}か月分）の入力結果一覧です。取込を確定すると、締日の月ごとに分けて登録し、各月の賃金をこの単価・端数処理で計算します。");
            }
            else if (months.Count == 1)
            {
                pending.TargetMonth = months[0];
                pending.OrderNos = pending.Data.Conditions.Select(c => c.OrderNo).Distinct().Order().ToList();
                var existing = repo.GetBatches().Where(b => b.Kind == ImportKind.Conditions && b.TargetMonth == months[0]).OrderByDescending(b => b.ImportedAt).FirstOrDefault();
                if (existing != null)
                {
                    pending.Notices.Add($"{Fmt.Month(months[0])}締めの入力結果一覧は {Fmt.DateTime(existing.ImportedAt)} に取込済みです。取込を確定すると、同じスタッフ・受注の条件は今回のデータを使います。");
                }
                pending.Notices.Add($"{Fmt.Month(months[0])}就業分の賃金を、この単価・端数処理で計算します（入力結果一覧にないスタッフ・受注は、設定画面の計算設定で計算します）。");
            }
            else if (pending.ErrorCount == 0)
            {
                AddIssue(pending, 0, ImportIssue.Error, "取込対象の行がありません。");
            }
        }

        private void ParseInsurance(PendingImport pending, List<string> header, List<string[]> rows, string? month)
        {
            var missing = new[] { "スタッフ番号", "本人－健康保険" }.Where(h => !header.Contains(SnKey(h))).ToList();
            if (missing.Count > 0)
            {
                AddIssue(pending, 1, ImportIssue.Error, $"必要な項目がありません：{string.Join("、", missing)}");
                return;
            }
            var target = NormalizeMonth(month) ?? MonthFromFileName(pending.FileName);
            if (target == null)
            {
                AddIssue(pending, 0, ImportIssue.Error, "月別社会保険料一覧CSVには年月の項目がないため、支給月を判別できません。取込画面で「支給月」を選んでから取り込んでください（ファイル名に「2026年11月」のように年月を入れても判別できます）。");
                return;
            }
            pending.TargetMonth = target;
            var staff = repo.GetStaff().Select(s => s.EmployeeNo).ToHashSet();
            var seen = new HashSet<string>();
            for (var i = 1; i < rows.Count; i++)
            {
                var line = i + 1;
                var row = rows[i];
                if (row.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }
                string Get(string name) => header.IndexOf(SnKey(name)) is var x and >= 0 ? Cell(row, x) : "";
                var errors = new List<string>();
                long Amount(string name)
                {
                    var text = Get(name).Replace(",", "").Replace("円", "").Trim();
                    if (text == "")
                    {
                        return 0;
                    }
                    if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v))
                    {
                        return v;
                    }
                    errors.Add($"{name}「{text}」は数値ではありません。");
                    return 0;
                }
                var record = new InsuranceRecord
                {
                    LineNo = line,
                    EmployeeNo = TrimNo(Get("スタッフ番号")),
                    Name = Get("スタッフ氏名"),
                    TaxCategory = Get("税区分"),
                    Health = Amount("本人－健康保険"),
                    Care = Amount("本人－介護保険"),
                    Pension = Amount("本人－厚生年金"),
                    PensionFund = Amount("本人－厚年基金"),
                    Employment = Amount("本人－雇用保険"),
                    Total = Amount("本人－合計額"),
                    EmployerHealth = Amount("事業主－健康保険"),
                    EmployerCare = Amount("事業主－介護保険"),
                    EmployerPension = Amount("事業主－厚生年金"),
                    EmployerPensionFund = Amount("事業主－厚年基金"),
                    EmployerChildAllowance = Amount("事業主－児童手当拠出金"),
                    EmployerEmployment = Amount("事業主－雇用保険"),
                    EmployerAccident = Amount("事業主－労災保険料"),
                    EmployerTotal = Amount("事業主－合計額"),
                };
                if (record.EmployeeNo == "")
                {
                    errors.Add("スタッフ番号が未入力です。");
                }
                else if (!seen.Add(record.EmployeeNo))
                {
                    errors.Add($"スタッフ番号「{record.EmployeeNo}」が重複しています。");
                }
                foreach (var error in errors)
                {
                    AddIssue(pending, line, ImportIssue.Error, error, record.EmployeeNo);
                }
                if (errors.Count > 0)
                {
                    continue;
                }
                if (staff.Count > 0 && !staff.Contains(record.EmployeeNo))
                {
                    AddIssue(pending, line, ImportIssue.Warning, "スタッフ情報に存在しないスタッフです。", record.EmployeeNo);
                }
                var sum = record.Health + record.Care + record.Pension + record.PensionFund + record.Employment;
                if (header.Contains(SnKey("本人－合計額")) && sum != record.Total)
                {
                    AddIssue(pending, line, ImportIssue.Warning, $"本人負担の各項目の合計（{Fmt.Yen(sum)}）と合計額（{Fmt.Yen(record.Total)}）が一致しません。", record.EmployeeNo);
                }
                pending.Data.Insurance.Add(record);
            }
            if (pending.Data.Insurance.Count == 0)
            {
                if (pending.ErrorCount == 0)
                {
                    AddIssue(pending, 0, ImportIssue.Error, "取込対象の行がありません。");
                }
                return;
            }
            var existing = repo.GetBatches().Where(b => b.Kind == ImportKind.Insurance && b.TargetMonth == target).OrderByDescending(b => b.ImportedAt).FirstOrDefault();
            if (existing != null)
            {
                pending.Notices.Add($"{Fmt.Month(target)}支給分は {Fmt.DateTime(existing.ImportedAt)} に取込済みです。取込を確定すると、今回のデータを最新として使用します。");
            }
            pending.Notices.Add($"{Fmt.Month(target)}支給分の社会保険料として使用します。賃金台帳の社会保険料はこの金額（スタッフナビゲーターで実際に控除した額）になり、本システムのマスタで計算した額と違う場合は「要確認」に表示します。");
        }

        /// <summary>時間の端数処理の値を読み取る（例：「15分切捨て」「00:15 切り上げ」「1分単位」「なし」）。読み取れない場合は null</summary>
        public static TimeRounding? ParseTimeRounding(string text)
        {
            var t = SnKey(text);
            if (t is "なし" or "0" or "-" or "しない")
            {
                return TimeRounding.None;
            }
            int? unit = null;
            if (Regex.Match(t, @"(\d+)分") is { Success: true } m)
            {
                unit = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            else if (Regex.Match(t, @"(\d{1,2}):(\d{2})") is { Success: true } hm)
            {
                unit = int.Parse(hm.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(hm.Groups[2].Value, CultureInfo.InvariantCulture);
            }
            else if (Regex.Match(t, @"(\d+)時間") is { Success: true } h)
            {
                unit = int.Parse(h.Groups[1].Value, CultureInfo.InvariantCulture) * 60;
            }
            var mode = ParseRoundingMode(t);
            if (unit is null or <= 0 or > 60)
            {
                return null;
            }
            return unit == 1 ? TimeRounding.None : mode == null ? null : new TimeRounding(unit.Value, mode.Value);
        }

        /// <summary>端数処理の方法（切り捨て／切り上げ／四捨五入）を読み取る</summary>
        public static RoundingMode? ParseRoundingMode(string text)
        {
            var t = SnKey(text);
            if (t.Contains("四捨五入"))
            {
                return RoundingMode.Round;
            }
            if (Regex.IsMatch(t, "切り?捨|切捨"))
            {
                return RoundingMode.Floor;
            }
            if (Regex.IsMatch(t, "切り?上|切上"))
            {
                return RoundingMode.Ceiling;
            }
            return null;
        }

        private static string? NormalizeMonth(string? month) =>
            month != null && DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyy-MM") : null;

        /// <summary>ファイル名から年月を読み取る（例：2026年11月、202611、2026-11、26.11支給）</summary>
        public static string? MonthFromFileName(string fileName)
        {
            var name = Path.GetFileNameWithoutExtension(fileName).Normalize(NormalizationForm.FormKC);
            var patterns = new[] { @"(20\d{2})年(\d{1,2})月", @"(20\d{2})[-_/.](\d{1,2})(?!\d)", @"(20\d{2})(\d{2})(?!\d)", @"(?<!\d)(\d{2})\.(\d{1,2})(?!\d)" };
            foreach (var pattern in patterns)
            {
                if (Regex.Match(name, pattern) is { Success: true } m)
                {
                    var year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    var monthNo = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (year < 100)
                    {
                        year += 2000;
                    }
                    if (monthNo is >= 1 and <= 12)
                    {
                        return $"{year:0000}-{monthNo:00}";
                    }
                }
            }
            return null;
        }
    }
}
