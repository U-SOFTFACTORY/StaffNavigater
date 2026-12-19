using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using MySqlConnector;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// MariaDB／MySQL による保存先（本番用）。テーブルは Database/001_create_tables.sql で作成する。
    /// 接続文字列は「ConnectionStrings:StaffNavi」（git に入れず、サーバの環境変数などで設定する）。
    /// </summary>
    public class MySqlLaborRepository : LaborRepository
    {
        private static readonly TimeSpan Jst = TimeSpan.FromHours(9);

        /// <summary>JSON 列・設定の保存形式（日本語をそのまま、インデントなし）</summary>
        private static readonly JsonSerializerOptions Json = new()
        {
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
            Converters = { new JsonStringEnumConverter() },
        };

        /// <summary>1回の INSERT で送る行数（取込の一括登録）</summary>
        private const int InsertChunk = 500;

        private readonly string connectionString;

        /// <summary>読み込み→変更→保存をまとめて行う処理（Update 系）を、このアプリの中で1つずつ実行するためのロック</summary>
        private readonly object updateLock = new();

        public MySqlLaborRepository(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("Storage:Provider が MySql のときは、接続文字列 ConnectionStrings:StaffNavi を設定してください。");
            }
            this.connectionString = connectionString;
        }

        public override string ProviderName => "MySQL";

        public override bool IsEmpty =>
            Scalar<long>("SELECT (SELECT COUNT(*) FROM import_batches) + (SELECT COUNT(*) FROM app_settings)") == 0;

        public override int StoredVersion => ReadSetting<int?>("version") ?? 0;

        public override void MarkInitialized() => WriteSetting("version", DataVersion);

        // =================================================================
        // 設定
        // =================================================================

        public override LaborSettings GetSettings() => ReadSetting<LaborSettings>("labor") ?? new LaborSettings();

        public override void SaveSettings(LaborSettings settings) => WriteSetting("labor", settings);

        public override AdvanceSettings GetAdvanceSettings() => ReadSetting<AdvanceSettings>("advance") ?? new AdvanceSettings();

        public override void SaveAdvanceSettings(AdvanceSettings settings) => WriteSetting("advance", settings);

        private T? ReadSetting<T>(string name)
        {
            using var c = Open();
            using var cmd = Command(c, "SELECT value FROM app_settings WHERE name = @name", ("@name", name));
            return cmd.ExecuteScalar() is string text ? JsonSerializer.Deserialize<T>(text, Json) : default;
        }

        private void WriteSetting<T>(string name, T value)
        {
            using var c = Open();
            using var cmd = Command(c,
                "INSERT INTO app_settings (name, value, updated_at) VALUES (@name, @value, @at) " +
                "ON DUPLICATE KEY UPDATE value = VALUES(value), updated_at = VALUES(updated_at)",
                ("@name", name), ("@value", JsonSerializer.Serialize(value, Json)), ("@at", ToDb(Clock.Now)));
            cmd.ExecuteNonQuery();
        }

        // =================================================================
        // 操作ログ
        // =================================================================

        public override List<OperationLog> GetLogs() => Query(
            $"SELECT logged_at, user_id, category, message FROM (SELECT * FROM operation_logs ORDER BY id DESC LIMIT {MaxLogs}) t ORDER BY id",
            r => new OperationLog { At = FromDb(r.GetDateTime(0)), User = r.GetString(1), Category = r.GetString(2), Message = r.GetString(3) });

        public override void AddLog(string user, string category, string message, DateTimeOffset? at = null)
        {
            using var c = Open();
            using var cmd = Command(c, "INSERT INTO operation_logs (logged_at, user_id, category, message) VALUES (@at, @user, @category, @message)",
                ("@at", ToDb(at ?? Clock.Now)), ("@user", user), ("@category", category), ("@message", message));
            cmd.ExecuteNonQuery();
        }

        // =================================================================
        // マスタ
        // =================================================================

        public override List<WorkOrder> GetOrders() => Query(
            "SELECT order_no, name, client, workplace, address, area, job_description, shift_name, shift_start, shift_end, standard_minutes, hourly_wage, commute_per_day " +
            "FROM work_orders ORDER BY order_no",
            r => new WorkOrder
            {
                OrderNo = r.GetString(0), Name = r.GetString(1), Client = r.GetString(2), Workplace = r.GetString(3), Address = r.GetString(4),
                Area = r.GetString(5), JobDescription = r.GetString(6), ShiftName = r.GetString(7), ShiftStart = r.GetInt32(8), ShiftEnd = r.GetInt32(9),
                StandardMinutes = r.GetInt32(10), HourlyWage = r.GetInt32(11), CommutePerDay = r.GetInt32(12),
            });

        public override void SaveOrders(List<WorkOrder> orders) => ReplaceAll("work_orders",
            ["order_no", "name", "client", "workplace", "address", "area", "job_description", "shift_name", "shift_start", "shift_end", "standard_minutes", "hourly_wage", "commute_per_day"],
            orders.Select(o => new object?[] { o.OrderNo, o.Name, o.Client, o.Workplace, o.Address, o.Area, o.JobDescription, o.ShiftName, o.ShiftStart, o.ShiftEnd, o.StandardMinutes, o.HourlyWage, o.CommutePerDay }));

        /// <summary>最低賃金（未登録なら公表値の初期値）</summary>
        public override List<MinimumWage> GetMinimumWages()
        {
            var list = Query("SELECT prefecture, fiscal_year, amount, effective_date FROM minimum_wages ORDER BY fiscal_year, prefecture",
                r => new MinimumWage { Prefecture = r.GetString(0), FiscalYear = r.GetInt32(1), Amount = r.GetInt32(2), EffectiveDate = r.GetFieldValue<DateOnly>(3) });
            return list.Count > 0 ? list : MasterData.CreateMinimumWages();
        }

        public override void SaveMinimumWages(List<MinimumWage> list) => ReplaceAll("minimum_wages",
            ["prefecture", "fiscal_year", "amount", "effective_date"],
            list.Select(m => new object?[] { m.Prefecture, m.FiscalYear, m.Amount, m.EffectiveDate }));

        /// <summary>社会保険料率（未登録なら公表値の初期値）</summary>
        public override List<InsuranceRates> GetInsuranceRates()
        {
            var list = Query(
                "SELECT fiscal_year, apply_from, care_rate, child_support_rate, pension_rate, employment_rate, employment_employer_rate FROM insurance_rates ORDER BY fiscal_year",
                r => new InsuranceRates
                {
                    FiscalYear = r.GetInt32(0), ApplyFrom = r.GetFieldValue<DateOnly>(1), CareRate = r.GetDecimal(2), ChildSupportRate = r.GetDecimal(3),
                    PensionRate = r.GetDecimal(4), EmploymentRate = r.GetDecimal(5), EmploymentEmployerRate = r.GetDecimal(6),
                });
            if (list.Count == 0)
            {
                return MasterData.CreateInsuranceRates();
            }
            var byYear = list.ToDictionary(x => x.FiscalYear);
            foreach (var (year, prefecture, rate) in Query("SELECT fiscal_year, prefecture, rate FROM insurance_health_rates ORDER BY fiscal_year, prefecture",
                r => (r.GetInt32(0), r.GetString(1), r.GetDecimal(2))))
            {
                if (byYear.TryGetValue(year, out var rates))
                {
                    rates.HealthRates[prefecture] = rate;
                }
            }
            // 健康保険料率は北海道から沖縄県の順（JSON と同じ並び）にそろえる
            foreach (var rates in list)
            {
                rates.HealthRates = rates.HealthRates
                    .OrderBy(x => Array.IndexOf(MasterData.PrefectureNames, x.Key) is var i && i < 0 ? int.MaxValue : i)
                    .ToDictionary(x => x.Key, x => x.Value);
            }
            return list;
        }

        public override void SaveInsuranceRates(List<InsuranceRates> list) => InTransaction((c, tx) =>
        {
            Execute(c, tx, "DELETE FROM insurance_health_rates");
            Execute(c, tx, "DELETE FROM insurance_rates");
            BulkInsert(c, tx, "insurance_rates",
                ["fiscal_year", "apply_from", "care_rate", "child_support_rate", "pension_rate", "employment_rate", "employment_employer_rate"],
                list.Select(r => new object?[] { r.FiscalYear, r.ApplyFrom, r.CareRate, r.ChildSupportRate, r.PensionRate, r.EmploymentRate, r.EmploymentEmployerRate }));
            BulkInsert(c, tx, "insurance_health_rates", ["fiscal_year", "prefecture", "rate"],
                list.SelectMany(r => r.HealthRates.Select(h => new object?[] { r.FiscalYear, h.Key, h.Value })));
        });

        /// <summary>エリア設定（未登録なら初期値）。保存時に空にした場合も空のまま返す</summary>
        public override Dictionary<string, string> GetAreaMap()
        {
            var map = Query("SELECT prefecture, area_name FROM area_map", r => (r.GetString(0), r.GetString(1))).ToDictionary(x => x.Item1, x => x.Item2);
            return map.Count > 0 || ReadSetting<bool?>("area-map-saved") == true ? map : MasterData.CreateAreaMap();
        }

        public override void SaveAreaMap(Dictionary<string, string> map)
        {
            ReplaceAll("area_map", ["prefecture", "area_name"], map.Select(x => new object?[] { x.Key, x.Value }));
            WriteSetting("area-map-saved", true);
        }

        // =================================================================
        // 取込
        // =================================================================

        public override List<ImportBatch> GetBatches()
        {
            var batches = Query(
                "SELECT id, kind, file_name, sha256, encoding, imported_at, imported_by, target_month, row_count, warning_count FROM import_batches ORDER BY imported_at, id",
                r => new ImportBatch
                {
                    Id = r.GetString(0), Kind = Enum.Parse<ImportKind>(r.GetString(1)), FileName = r.GetString(2), Sha256 = r.GetString(3), Encoding = r.GetString(4),
                    ImportedAt = FromDb(r.GetDateTime(5)), ImportedBy = r.GetString(6), TargetMonth = NullableString(r, 7), RowCount = r.GetInt32(8), WarningCount = r.GetInt32(9),
                });
            var byId = batches.ToDictionary(b => b.Id);
            foreach (var (id, month) in Query("SELECT batch_id, month FROM import_batch_months ORDER BY batch_id, month", r => (r.GetString(0), r.GetString(1))))
            {
                byId.GetValueOrDefault(id)?.Months.Add(month);
            }
            foreach (var (id, orderNo) in Query("SELECT batch_id, order_no FROM import_batch_orders ORDER BY batch_id, order_no", r => (r.GetString(0), r.GetString(1))))
            {
                byId.GetValueOrDefault(id)?.OrderNos.Add(orderNo);
            }
            return batches;
        }

        public override BatchData GetBatchData(string id)
        {
            var p = ("@id", (object?)id);
            return new BatchData
            {
                Records = Query(
                    "SELECT line_no, employee_no, order_no, work_date, data_no, status, kind, start_min, end_min, break_minutes FROM import_attendance WHERE batch_id = @id ORDER BY line_no",
                    r => new AttendanceRecord
                    {
                        LineNo = r.GetInt32(0), EmployeeNo = r.GetString(1), OrderNo = r.GetString(2), Date = r.GetFieldValue<DateOnly>(3), DataNo = r.GetInt32(4),
                        Status = r.GetString(5), Kind = Enum.Parse<DayKind>(r.GetString(6)), Start = NullableInt(r, 7), End = NullableInt(r, 8), BreakMinutes = r.GetInt32(9),
                    }, p),
                Staff = QueryStaff("WHERE batch_id = @id", p),
                Payroll = Query(
                    "SELECT line_no, employee_no, name, pay_date, `values` FROM import_payroll WHERE batch_id = @id ORDER BY line_no",
                    r => new PayrollRecord
                    {
                        LineNo = r.GetInt32(0), EmployeeNo = r.GetString(1), Name = r.GetString(2), PayDate = r.GetFieldValue<DateOnly>(3),
                        Values = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(4), Json) ?? [],
                    }, p),
                Conditions = Query(
                    "SELECT line_no, close_date, employee_no, staff_name, order_no, order_name, basic, overtime, night, night_overtime, holiday, paid_leave_hourly, premium_base, over60, " +
                    "basic_round_unit, basic_round_mode, overtime_round_unit, overtime_round_mode, amount_rounding, `values` FROM import_conditions WHERE batch_id = @id ORDER BY line_no",
                    r => new PayCondition
                    {
                        LineNo = r.GetInt32(0), CloseDate = r.GetFieldValue<DateOnly>(1), EmployeeNo = r.GetString(2), StaffName = r.GetString(3), OrderNo = r.GetString(4), OrderName = r.GetString(5),
                        Basic = NullableDecimal(r, 6), Overtime = NullableDecimal(r, 7), Night = NullableDecimal(r, 8), NightOvertime = NullableDecimal(r, 9),
                        Holiday = NullableDecimal(r, 10), PaidLeaveHourly = NullableDecimal(r, 11), PremiumBase = NullableDecimal(r, 12), Over60 = NullableDecimal(r, 13),
                        BasicRounding = Rounding(r, 14, 15), OvertimeRounding = Rounding(r, 16, 17),
                        AmountRounding = r.IsDBNull(18) ? null : Enum.Parse<RoundingMode>(r.GetString(18)),
                        Values = JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(19), Json) ?? [],
                    }, p),
                Insurance = Query(
                    "SELECT line_no, employee_no, name, tax_category, health, care, pension, pension_fund, employment, total, employer_health, employer_care, employer_pension, " +
                    "employer_pension_fund, employer_child_allowance, employer_employment, employer_accident, employer_total FROM import_insurance WHERE batch_id = @id ORDER BY line_no",
                    r => new InsuranceRecord
                    {
                        LineNo = r.GetInt32(0), EmployeeNo = r.GetString(1), Name = r.GetString(2), TaxCategory = r.GetString(3),
                        Health = r.GetInt64(4), Care = r.GetInt64(5), Pension = r.GetInt64(6), PensionFund = r.GetInt64(7), Employment = r.GetInt64(8), Total = r.GetInt64(9),
                        EmployerHealth = r.GetInt64(10), EmployerCare = r.GetInt64(11), EmployerPension = r.GetInt64(12), EmployerPensionFund = r.GetInt64(13),
                        EmployerChildAllowance = r.GetInt64(14), EmployerEmployment = r.GetInt64(15), EmployerAccident = r.GetInt64(16), EmployerTotal = r.GetInt64(17),
                    }, p),
                Issues = Query(
                    "SELECT line_no, level, employee_no, issue_date, message FROM import_issues WHERE batch_id = @id ORDER BY seq",
                    r => new ImportIssue
                    {
                        LineNo = r.GetInt32(0), Level = r.GetString(1), EmployeeNo = NullableString(r, 2),
                        Date = r.IsDBNull(3) ? null : r.GetFieldValue<DateOnly>(3), Message = r.GetString(4),
                    }, p),
            };
        }

        /// <summary>取込を登録する（取込履歴と原本データを1つのトランザクションで登録）</summary>
        public override void AddBatch(ImportBatch batch, BatchData data) => InTransaction((c, tx) =>
        {
            BulkInsert(c, tx, "import_batches",
                ["id", "kind", "file_name", "sha256", "encoding", "imported_at", "imported_by", "target_month", "row_count", "warning_count"],
                [[batch.Id, batch.Kind.ToString(), batch.FileName, batch.Sha256, batch.Encoding, ToDb(batch.ImportedAt), batch.ImportedBy, batch.TargetMonth, batch.RowCount, batch.WarningCount]]);
            BulkInsert(c, tx, "import_batch_months", ["batch_id", "month"], batch.Months.Distinct().Select(m => new object?[] { batch.Id, m }));
            BulkInsert(c, tx, "import_batch_orders", ["batch_id", "order_no"], batch.OrderNos.Distinct().Select(o => new object?[] { batch.Id, o }));
            BulkInsert(c, tx, "import_issues", ["batch_id", "seq", "line_no", "level", "employee_no", "issue_date", "message"],
                data.Issues.Select((i, n) => new object?[] { batch.Id, n + 1, i.LineNo, i.Level, i.EmployeeNo, i.Date, i.Message }));
            BulkInsert(c, tx, "import_attendance",
                ["batch_id", "line_no", "employee_no", "order_no", "work_date", "data_no", "status", "kind", "start_min", "end_min", "break_minutes"],
                data.Records.Select(r => new object?[] { batch.Id, r.LineNo, r.EmployeeNo, r.OrderNo, r.Date, r.DataNo, r.Status, r.Kind.ToString(), r.Start, r.End, r.BreakMinutes }));
            BulkInsert(c, tx, "import_staff", StaffColumns, data.Staff.Select(s => StaffRow(batch.Id, s)));
            BulkInsert(c, tx, "import_payroll", ["batch_id", "line_no", "employee_no", "name", "pay_date", "values"],
                data.Payroll.Select(r => new object?[] { batch.Id, r.LineNo, r.EmployeeNo, r.Name, r.PayDate, JsonSerializer.Serialize(r.Values, Json) }));
            BulkInsert(c, tx, "import_conditions",
                ["batch_id", "line_no", "close_date", "employee_no", "staff_name", "order_no", "order_name", "basic", "overtime", "night", "night_overtime", "holiday",
                 "paid_leave_hourly", "premium_base", "over60", "basic_round_unit", "basic_round_mode", "overtime_round_unit", "overtime_round_mode", "amount_rounding", "values"],
                data.Conditions.Select(x => new object?[]
                {
                    batch.Id, x.LineNo, x.CloseDate, x.EmployeeNo, x.StaffName, x.OrderNo, x.OrderName, x.Basic, x.Overtime, x.Night, x.NightOvertime, x.Holiday,
                    x.PaidLeaveHourly, x.PremiumBase, x.Over60, x.BasicRounding?.Unit, x.BasicRounding?.Mode.ToString(), x.OvertimeRounding?.Unit, x.OvertimeRounding?.Mode.ToString(),
                    x.AmountRounding?.ToString(), JsonSerializer.Serialize(x.Values, Json),
                }));
            BulkInsert(c, tx, "import_insurance",
                ["batch_id", "line_no", "employee_no", "name", "tax_category", "health", "care", "pension", "pension_fund", "employment", "total", "employer_health", "employer_care",
                 "employer_pension", "employer_pension_fund", "employer_child_allowance", "employer_employment", "employer_accident", "employer_total"],
                data.Insurance.Select(x => new object?[]
                {
                    batch.Id, x.LineNo, x.EmployeeNo, x.Name, x.TaxCategory, x.Health, x.Care, x.Pension, x.PensionFund, x.Employment, x.Total, x.EmployerHealth, x.EmployerCare,
                    x.EmployerPension, x.EmployerPensionFund, x.EmployerChildAllowance, x.EmployerEmployment, x.EmployerAccident, x.EmployerTotal,
                }));
        });

        /// <summary>現在のスタッフ＝最新のスタッフ取込の内容</summary>
        public override List<StaffMember> GetStaff() => QueryStaff(
            "WHERE batch_id = (SELECT id FROM import_batches WHERE kind = 'Staff' ORDER BY imported_at DESC, id DESC LIMIT 1)");

        private static readonly string[] StaffColumns =
        [
            "batch_id", "employee_no", "name", "kana", "gender", "birth_date", "category", "employment_form", "hire_date", "retired", "retire_date",
            "health_insured", "health_grade", "pension_insured", "pension_grade", "care_insured", "employment_insured", "insurance_prefecture",
            "tax_category", "dependents", "resident_tax", "paid_leave_hours_per_day",
            // 003_staff_address.sql で追加した列
            "postal_code", "address", "phone",
        ];

        private static object?[] StaffRow(string batchId, StaffMember s) =>
        [
            batchId, s.EmployeeNo, s.Name, s.Kana, s.Gender, s.BirthDate, s.Category, s.EmploymentForm, s.HireDate, s.Retired, s.RetireDate,
            s.HealthInsured, s.HealthGrade, s.PensionInsured, s.PensionGrade, s.CareInsured, s.EmploymentInsured, s.InsurancePrefecture,
            s.TaxCategory, s.Dependents, s.ResidentTax, s.PaidLeaveHoursPerDay, s.PostalCode, s.Address, s.Phone,
        ];

        private List<StaffMember> QueryStaff(string where, params (string Name, object? Value)[] parameters) => Query(
            $"SELECT {string.Join(", ", StaffColumns.Skip(1))} FROM import_staff {where} ORDER BY employee_no",
            r => new StaffMember
            {
                EmployeeNo = r.GetString(0), Name = r.GetString(1), Kana = r.GetString(2), Gender = r.GetString(3),
                BirthDate = r.IsDBNull(4) ? null : r.GetFieldValue<DateOnly>(4), Category = r.GetString(5), EmploymentForm = r.GetString(6),
                HireDate = r.IsDBNull(7) ? null : r.GetFieldValue<DateOnly>(7), Retired = r.GetBoolean(8), RetireDate = r.IsDBNull(9) ? null : r.GetFieldValue<DateOnly>(9),
                HealthInsured = r.GetBoolean(10), HealthGrade = r.GetInt32(11), PensionInsured = r.GetBoolean(12), PensionGrade = r.GetInt32(13),
                CareInsured = r.GetBoolean(14), EmploymentInsured = r.GetBoolean(15), InsurancePrefecture = r.GetString(16),
                TaxCategory = r.GetString(17), Dependents = r.GetInt32(18), ResidentTax = r.GetInt32(19), PaidLeaveHoursPerDay = r.GetDecimal(20),
                PostalCode = r.GetString(21), Address = r.GetString(22), Phone = r.GetString(23),
            }, parameters);

        // =================================================================
        // 取込確認待ち（gzip 圧縮した JSON で保存）
        // =================================================================

        public override PendingImport? GetPending(string token)
        {
            if (!IsPendingToken(token))
            {
                return null;
            }
            using var c = Open();
            using var cmd = Command(c, "SELECT body_gzip FROM pending_imports WHERE token = @token", ("@token", token));
            if (cmd.ExecuteScalar() is not byte[] body)
            {
                return null;
            }
            using var gzip = new GZipStream(new MemoryStream(body), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<PendingImport>(gzip, Json);
        }

        public override void SavePending(PendingImport pending)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            {
                JsonSerializer.Serialize(gzip, pending, Json);
            }
            using var c = Open();
            // 取込しないまま残った古い確認待ち（1日以上前）は、ここでまとめて消す
            using (var cleanup = Command(c, "DELETE FROM pending_imports WHERE uploaded_at < @limit", ("@limit", ToDb(Clock.Now.AddDays(-1)))))
            {
                cleanup.ExecuteNonQuery();
            }
            using var cmd = Command(c,
                "REPLACE INTO pending_imports (token, kind, file_name, uploaded_by, uploaded_at, body_gzip) VALUES (@token, @kind, @file, @by, @at, @body)",
                ("@token", pending.Token), ("@kind", pending.Kind?.ToString()), ("@file", pending.FileName), ("@by", pending.UploadedBy),
                ("@at", ToDb(pending.UploadedAt)), ("@body", buffer.ToArray()));
            cmd.ExecuteNonQuery();
        }

        public override void DeletePending(string token)
        {
            if (!IsPendingToken(token))
            {
                return;
            }
            using var c = Open();
            using var cmd = Command(c, "DELETE FROM pending_imports WHERE token = @token", ("@token", token));
            cmd.ExecuteNonQuery();
        }

        // =================================================================
        // 補正・修正・前払い
        // =================================================================

        public override List<Correction> GetCorrections() => Query(
            "SELECT id, batch_id, month, employee_no, staff_name, order_no, order_name, work_date, before_kind, before_start, before_end, before_break, " +
            "after_kind, after_start, after_end, after_break, reason, evidence, corrected_by, corrected_at, revoked, revoked_by, revoked_at, revoke_reason " +
            "FROM corrections ORDER BY corrected_at, id",
            r => new Correction
            {
                Id = r.GetString(0), BatchId = r.GetString(1), Month = r.GetString(2), EmployeeNo = r.GetString(3), StaffName = r.GetString(4),
                OrderNo = r.GetString(5), OrderName = r.GetString(6), Date = r.GetFieldValue<DateOnly>(7),
                Before = r.IsDBNull(8) ? null : new AttendanceValues(Enum.Parse<DayKind>(r.GetString(8)), NullableInt(r, 9), NullableInt(r, 10), NullableInt(r, 11) ?? 0),
                After = new AttendanceValues(Enum.Parse<DayKind>(r.GetString(12)), NullableInt(r, 13), NullableInt(r, 14), r.GetInt32(15)),
                Reason = r.GetString(16), Evidence = NullableString(r, 17), CorrectedBy = r.GetString(18), CorrectedAt = FromDb(r.GetDateTime(19)),
                Revoked = r.GetBoolean(20), RevokedBy = NullableString(r, 21), RevokedAt = r.IsDBNull(22) ? null : FromDb(r.GetDateTime(22)), RevokeReason = NullableString(r, 23),
            });

        public override void AddCorrection(Correction x) => InTransaction((c, tx) => BulkInsert(c, tx, "corrections",
            ["id", "batch_id", "month", "employee_no", "staff_name", "order_no", "order_name", "work_date", "before_kind", "before_start", "before_end", "before_break",
             "after_kind", "after_start", "after_end", "after_break", "reason", "evidence", "corrected_by", "corrected_at", "revoked", "revoked_by", "revoked_at", "revoke_reason"],
            [[
                x.Id, x.BatchId, x.Month, x.EmployeeNo, x.StaffName, x.OrderNo, x.OrderName, x.Date, x.Before?.Kind.ToString(), x.Before?.Start, x.Before?.End, x.Before?.BreakMinutes,
                x.After.Kind.ToString(), x.After.Start, x.After.End, x.After.BreakMinutes, x.Reason, x.Evidence, x.CorrectedBy, ToDb(x.CorrectedAt),
                x.Revoked, x.RevokedBy, x.RevokedAt is { } at ? ToDb(at) : null, x.RevokeReason,
            ]]));

        public override bool RevokeCorrection(string id, string user, string reason, DateTimeOffset at)
        {
            using var c = Open();
            using var cmd = Command(c,
                "UPDATE corrections SET revoked = 1, revoked_by = @user, revoked_at = @at, revoke_reason = @reason WHERE id = @id AND revoked = 0",
                ("@user", user), ("@at", ToDb(at)), ("@reason", reason), ("@id", id));
            return cmd.ExecuteNonQuery() > 0;
        }

        private static readonly string[] WageAdjustmentColumns =
        [
            "id", "month", "employee_no", "staff_name", "item", "calculated", "before_amount", "after_amount", "reason", "evidence",
            "adjusted_by", "adjusted_at", "revoked", "revoked_by", "revoked_at",
        ];

        public override List<WageAdjustment> GetWageAdjustments() => ReadWageAdjustments(null, null);

        private List<WageAdjustment> ReadWageAdjustments(MySqlConnection? c, MySqlTransaction? tx) => Query(c, tx,
            $"SELECT {string.Join(", ", WageAdjustmentColumns)} FROM wage_adjustments ORDER BY adjusted_at, id",
            r => new WageAdjustment
            {
                Id = r.GetString(0), Month = r.GetString(1), EmployeeNo = r.GetString(2), StaffName = r.GetString(3), Item = Enum.Parse<WageItem>(r.GetString(4)),
                Calculated = r.GetInt64(5), Before = r.GetInt64(6), After = r.GetInt64(7), Reason = r.GetString(8), Evidence = NullableString(r, 9),
                AdjustedBy = r.GetString(10), AdjustedAt = FromDb(r.GetDateTime(11)), Revoked = r.GetBoolean(12), RevokedBy = NullableString(r, 13),
                RevokedAt = r.IsDBNull(14) ? null : FromDb(r.GetDateTime(14)),
            });

        /// <summary>賃金の修正を読み込んで変更し、まとめて保存する（件数が少ないため全件を入れ替える）</summary>
        public override void UpdateWageAdjustments(Action<List<WageAdjustment>> mutate)
        {
            lock (updateLock)
            {
                InTransaction((c, tx) =>
                {
                    var list = ReadWageAdjustments(c, tx);
                    mutate(list);
                    Execute(c, tx, "DELETE FROM wage_adjustments");
                    BulkInsert(c, tx, "wage_adjustments", WageAdjustmentColumns, list.Select(x => new object?[]
                    {
                        x.Id, x.Month, x.EmployeeNo, x.StaffName, x.Item.ToString(), x.Calculated, x.Before, x.After, x.Reason, x.Evidence,
                        x.AdjustedBy, ToDb(x.AdjustedAt), x.Revoked, x.RevokedBy, x.RevokedAt is { } at ? ToDb(at) : null,
                    }));
                });
            }
        }

        private static readonly string[] AdvanceColumns =
        [
            "id", "employee_no", "staff_name", "workplace", "work_month", "amount", "fee", "transfer_amount", "available_at_request", "requested_at",
            "scheduled_date", "status", "auto_approved", "approved_by", "approved_at", "transferred_at", "reject_reason", "channel", "updated_at",
        ];

        public override List<AdvanceRequest> GetAdvances() => ReadAdvances(null, null);

        private List<AdvanceRequest> ReadAdvances(MySqlConnection? c, MySqlTransaction? tx) => Query(c, tx,
            $"SELECT {string.Join(", ", AdvanceColumns)} FROM advance_requests ORDER BY requested_at, id",
            r => new AdvanceRequest
            {
                Id = r.GetString(0), EmployeeNo = r.GetString(1), StaffName = r.GetString(2), Workplace = r.GetString(3), WorkMonth = r.GetString(4),
                Amount = r.GetInt64(5), Fee = r.GetInt64(6), TransferAmount = r.GetInt64(7), AvailableAtRequest = r.GetInt64(8), RequestedAt = FromDb(r.GetDateTime(9)),
                ScheduledDate = r.GetFieldValue<DateOnly>(10), Status = Enum.Parse<AdvanceStatus>(r.GetString(11)), AutoApproved = r.GetBoolean(12),
                ApprovedBy = NullableString(r, 13), ApprovedAt = r.IsDBNull(14) ? null : FromDb(r.GetDateTime(14)),
                TransferredAt = r.IsDBNull(15) ? null : FromDb(r.GetDateTime(15)), RejectReason = NullableString(r, 16), Channel = r.GetString(17),
                UpdatedAt = FromDb(r.GetDateTime(18)),
            });

        /// <summary>前払い申請を読み込んで変更し、まとめて保存する（全件を入れ替える）</summary>
        public override void UpdateAdvances(Action<List<AdvanceRequest>> mutate)
        {
            lock (updateLock)
            {
                InTransaction((c, tx) =>
                {
                    var list = ReadAdvances(c, tx);
                    mutate(list);
                    Execute(c, tx, "DELETE FROM advance_requests");
                    BulkInsert(c, tx, "advance_requests", AdvanceColumns, list.Select(x => new object?[]
                    {
                        x.Id, x.EmployeeNo, x.StaffName, x.Workplace, x.WorkMonth, x.Amount, x.Fee, x.TransferAmount, x.AvailableAtRequest, ToDb(x.RequestedAt),
                        x.ScheduledDate, x.Status.ToString(), x.AutoApproved, x.ApprovedBy, x.ApprovedAt is { } a ? ToDb(a) : null,
                        x.TransferredAt is { } t ? ToDb(t) : null, x.RejectReason, x.Channel, ToDb(x.UpdatedAt),
                    }));
                });
            }
        }

        // =================================================================
        // ログインユーザー
        // =================================================================

        public override List<AppUser> GetUsers() => Query(
            "SELECT login_id, name, role, password_hash, active, failed_count, locked_until, last_login_at, created_at, updated_at, must_change_password FROM app_users ORDER BY created_at, login_id",
            r => new AppUser
            {
                LoginId = r.GetString(0), Name = r.GetString(1), Role = r.GetString(2), PasswordHash = r.GetString(3), Active = r.GetBoolean(4),
                FailedCount = r.GetInt32(5), LockedUntil = r.IsDBNull(6) ? null : FromDb(r.GetDateTime(6)),
                LastLoginAt = r.IsDBNull(7) ? null : FromDb(r.GetDateTime(7)), CreatedAt = FromDb(r.GetDateTime(8)), UpdatedAt = FromDb(r.GetDateTime(9)),
                MustChangePassword = r.GetBoolean(10),
            });

        public override void SaveUser(AppUser user)
        {
            using var c = Open();
            using var cmd = Command(c,
                "REPLACE INTO app_users (login_id, name, role, password_hash, must_change_password, active, failed_count, locked_until, last_login_at, created_at, updated_at) " +
                "VALUES (@id, @name, @role, @hash, @must, @active, @failed, @locked, @last, @created, @updated)",
                ("@id", user.LoginId), ("@name", user.Name), ("@role", user.Role), ("@hash", user.PasswordHash), ("@must", user.MustChangePassword), ("@active", user.Active),
                ("@failed", user.FailedCount), ("@locked", user.LockedUntil is { } l ? ToDb(l) : null), ("@last", user.LastLoginAt is { } a ? ToDb(a) : null),
                ("@created", ToDb(user.CreatedAt)), ("@updated", ToDb(user.UpdatedAt)));
            cmd.ExecuteNonQuery();
        }

        // MFA（認証アプリ）の登録（テーブルは Database/002_user_email_mfa.sql で作成する）

        public override List<UserMfa> GetMfaList() => Query(
            "SELECT login_id, secret, enabled_at, last_step FROM user_mfa ORDER BY login_id",
            r => new UserMfa { LoginId = r.GetString(0), Secret = r.GetString(1), EnabledAt = FromDb(r.GetDateTime(2)), LastStep = r.GetInt64(3) });

        public override void SaveMfa(UserMfa mfa)
        {
            using var c = Open();
            using var cmd = Command(c,
                "REPLACE INTO user_mfa (login_id, secret, enabled_at, last_step) VALUES (@id, @secret, @at, @step)",
                ("@id", mfa.LoginId), ("@secret", mfa.Secret), ("@at", ToDb(mfa.EnabledAt)), ("@step", mfa.LastStep));
            cmd.ExecuteNonQuery();
        }

        public override void DeleteUser(string loginId)
        {
            using var c = Open();
            using var cmd = Command(c, "DELETE FROM app_users WHERE login_id = @id", ("@id", loginId));
            cmd.ExecuteNonQuery();
        }

        public override void DeleteMfa(string loginId)
        {
            using var c = Open();
            using var cmd = Command(c, "DELETE FROM user_mfa WHERE login_id = @id", ("@id", loginId));
            cmd.ExecuteNonQuery();
        }

        // =================================================================
        // 全削除（デモデータの初期化用）
        // =================================================================

        public override void Clear() => InTransaction((c, tx) =>
        {
            // 子テーブルから順に消す（TRUNCATE は権限が要るため DELETE を使う）
            foreach (var table in new[]
            {
                "import_issues", "import_attendance", "import_staff", "import_payroll", "import_conditions", "import_insurance",
                "import_batch_months", "import_batch_orders", "import_batches", "pending_imports", "corrections", "wage_adjustments",
                "advance_requests", "operation_logs", "insurance_health_rates", "insurance_rates", "minimum_wages", "area_map", "work_orders", "app_settings",
            })
            {
                Execute(c, tx, $"DELETE FROM {table}");
            }
        });

        // =================================================================
        // DB アクセスの共通処理
        // =================================================================

        private MySqlConnection Open()
        {
            var c = new MySqlConnection(connectionString);
            c.Open();
            return c;
        }

        private static MySqlCommand Command(MySqlConnection c, string sql, params (string Name, object? Value)[] parameters) => Command(c, null, sql, parameters);

        private static MySqlCommand Command(MySqlConnection c, MySqlTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
        {
            var cmd = new MySqlCommand(sql, c, tx) { CommandTimeout = 300 };
            foreach (var (name, value) in parameters)
            {
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }
            return cmd;
        }

        private static void Execute(MySqlConnection c, MySqlTransaction tx, string sql)
        {
            using var cmd = Command(c, tx, sql);
            cmd.ExecuteNonQuery();
        }

        private T Scalar<T>(string sql)
        {
            using var c = Open();
            using var cmd = Command(c, sql);
            return (T)Convert.ChangeType(cmd.ExecuteScalar()!, typeof(T));
        }

        private List<T> Query<T>(string sql, Func<MySqlDataReader, T> map, params (string Name, object? Value)[] parameters) => Query(null, null, sql, map, parameters);

        private List<T> Query<T>(MySqlConnection? connection, MySqlTransaction? tx, string sql, Func<MySqlDataReader, T> map, params (string Name, object? Value)[] parameters)
        {
            var own = connection == null;
            var c = connection ?? Open();
            try
            {
                using var cmd = Command(c, tx, sql, parameters);
                using var r = cmd.ExecuteReader();
                var list = new List<T>();
                while (r.Read())
                {
                    list.Add(map(r));
                }
                return list;
            }
            finally
            {
                if (own)
                {
                    c.Dispose();
                }
            }
        }

        private void InTransaction(Action<MySqlConnection, MySqlTransaction> action)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            action(c, tx);
            tx.Commit();
        }

        /// <summary>全件を入れ替える（マスタの保存）</summary>
        private void ReplaceAll(string table, string[] columns, IEnumerable<object?[]> rows) => InTransaction((c, tx) =>
        {
            Execute(c, tx, $"DELETE FROM {table}");
            BulkInsert(c, tx, table, columns, rows);
        });

        /// <summary>複数行の INSERT でまとめて登録する（InsertChunk 行ずつ）</summary>
        private static void BulkInsert(MySqlConnection c, MySqlTransaction tx, string table, string[] columns, IEnumerable<object?[]> rows)
        {
            var head = $"INSERT INTO {table} ({string.Join(", ", columns.Select(x => $"`{x}`"))}) VALUES ";
            var chunk = new List<object?[]>(InsertChunk);
            foreach (var row in rows)
            {
                if (row.Length != columns.Length)
                {
                    throw new ArgumentException($"{table} の列数と値の数が合いません。");
                }
                chunk.Add(row);
                if (chunk.Count == InsertChunk)
                {
                    Flush();
                }
            }
            Flush();

            void Flush()
            {
                if (chunk.Count == 0)
                {
                    return;
                }
                var sql = new StringBuilder(head);
                using var cmd = new MySqlCommand { Connection = c, Transaction = tx, CommandTimeout = 300 };
                for (var i = 0; i < chunk.Count; i++)
                {
                    sql.Append(i == 0 ? "(" : ",(");
                    for (var j = 0; j < columns.Length; j++)
                    {
                        var name = $"@p{i}_{j}";
                        sql.Append(j == 0 ? name : "," + name);
                        cmd.Parameters.AddWithValue(name, chunk[i][j] ?? DBNull.Value);
                    }
                    sql.Append(')');
                }
                cmd.CommandText = sql.ToString();
                cmd.ExecuteNonQuery();
                chunk.Clear();
            }
        }

        private static DateTime ToDb(DateTimeOffset value) => value.ToOffset(Jst).DateTime;

        private static DateTimeOffset FromDb(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Unspecified), Jst);

        private static string? NullableString(MySqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

        private static int? NullableInt(MySqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);

        private static decimal? NullableDecimal(MySqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDecimal(i);

        private static TimeRounding? Rounding(MySqlDataReader r, int unit, int mode) =>
            r.IsDBNull(unit) || r.IsDBNull(mode) ? null : new TimeRounding(r.GetInt32(unit), Enum.Parse<RoundingMode>(r.GetString(mode)));
    }
}
