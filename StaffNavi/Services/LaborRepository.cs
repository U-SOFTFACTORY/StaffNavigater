using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// 労務資料作成支援システムのデータ保存先。
    /// 保存先は設定「Storage:Provider」で切り替える（Json＝App_Data の JSON ファイル（デモ）／MySql＝MariaDB・MySQL）。
    /// 画面・計算はこのクラスだけを使い、保存先の違いを意識しない。
    /// </summary>
    public abstract class LaborRepository
    {
        /// <summary>保存データの形式のバージョン（形式を変えたら上げる。JSON のデモデータは古い形式なら起動時に作り直す）</summary>
        public const int DataVersion = 5;

        /// <summary>操作ログの表示件数（JSON では残す件数も同じ）</summary>
        protected const int MaxLogs = 3000;

        /// <summary>保存先の名前（画面・ログの表示用）</summary>
        public abstract string ProviderName { get; }

        /// <summary>データが1件もないか（初回起動の判定）</summary>
        public abstract bool IsEmpty { get; }

        /// <summary>保存されているデータの形式のバージョン（未設定は 0）</summary>
        public abstract int StoredVersion { get; }

        public bool IsInitialized => !IsEmpty && StoredVersion == DataVersion;

        public abstract void MarkInitialized();

        public abstract List<WorkOrder> GetOrders();
        public abstract void SaveOrders(List<WorkOrder> orders);

        /// <summary>現在のスタッフ（最新のスタッフ取込の内容）</summary>
        public abstract List<StaffMember> GetStaff();

        public abstract List<ImportBatch> GetBatches();
        public ImportBatch? GetBatch(string id) => GetBatches().FirstOrDefault(b => b.Id == id);
        public abstract BatchData GetBatchData(string id);
        public abstract void AddBatch(ImportBatch batch, BatchData data);

        public abstract List<Correction> GetCorrections();
        public abstract void AddCorrection(Correction correction);
        public abstract bool RevokeCorrection(string id, string user, string reason, DateTimeOffset at);

        /// <summary>操作ログ（古い順。最新 MaxLogs 件）</summary>
        public abstract List<OperationLog> GetLogs();
        public abstract void AddLog(string user, string category, string message, DateTimeOffset? at = null);

        public abstract LaborSettings GetSettings();
        public abstract void SaveSettings(LaborSettings settings);

        public abstract PendingImport? GetPending(string token);
        public abstract void SavePending(PendingImport pending);
        public abstract void DeletePending(string token);

        public abstract List<AdvanceRequest> GetAdvances();
        public abstract void UpdateAdvances(Action<List<AdvanceRequest>> mutate);
        public abstract AdvanceSettings GetAdvanceSettings();
        public abstract void SaveAdvanceSettings(AdvanceSettings settings);

        public abstract List<MinimumWage> GetMinimumWages();
        public abstract void SaveMinimumWages(List<MinimumWage> list);
        public abstract List<InsuranceRates> GetInsuranceRates();
        public abstract void SaveInsuranceRates(List<InsuranceRates> list);

        /// <summary>エリア設定（都道府県 → エリア名）</summary>
        public abstract Dictionary<string, string> GetAreaMap();
        public abstract void SaveAreaMap(Dictionary<string, string> map);

        public abstract List<WageAdjustment> GetWageAdjustments();
        public abstract void UpdateWageAdjustments(Action<List<WageAdjustment>> mutate);

        /// <summary>全データを消す（デモデータの初期化用）</summary>
        // ログインユーザー（ユーザー管理画面で発行した人）
        public abstract List<AppUser> GetUsers();
        public AppUser? GetUser(string loginId) =>
            GetUsers().FirstOrDefault(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase));
        /// <summary>ユーザーを追加・更新する（ログインIDで判定）</summary>
        public abstract void SaveUser(AppUser user);
        public abstract void DeleteUser(string loginId);

        // MFA（認証アプリ）の登録。管理者（設定ファイルのユーザー）の分も入れる
        public abstract List<UserMfa> GetMfaList();
        public UserMfa? GetMfa(string loginId) =>
            GetMfaList().FirstOrDefault(m => string.Equals(m.LoginId, loginId, StringComparison.OrdinalIgnoreCase));
        /// <summary>MFA の登録を追加・更新する（ログインIDで判定）</summary>
        public abstract void SaveMfa(UserMfa mfa);
        /// <summary>MFA の登録を消す（次のログインで認証アプリを登録し直す）</summary>
        public abstract void DeleteMfa(string loginId);

        public abstract void Clear();

        protected static bool IsPendingToken(string token) => Guid.TryParseExact(token, "N", out _);
    }

    /// <summary>JSONファイルによる保存先（デモ用。App_Data に保存）</summary>
    public class JsonLaborRepository(DataStore store) : LaborRepository
    {
        private const string StaffFile = "staff.json";
        private const string BatchesFile = "batches.json";
        private const string CorrectionsFile = "corrections.json";
        private const string LogsFile = "logs.json";
        private const string SettingsFile = "settings.json";
        private const string OrdersFile = "orders.json";
        private const string VersionFile = "version.json";
        private const string AdvancesFile = "advances.json";
        private const string AdvanceSettingsFile = "advance-settings.json";
        private const string MinimumWagesFile = "master-minimum-wages.json";
        private const string InsuranceRatesFile = "master-insurance-rates.json";
        private const string AreaMapFile = "master-areas.json";
        private const string WageAdjustmentsFile = "wage-adjustments.json";
        private const string UsersFile = "users.json";
        private const string MfaFile = "user-mfa.json";

        public override string ProviderName => "JSON";

        public override bool IsEmpty => !store.Exists(BatchesFile);

        public override int StoredVersion => store.Read(VersionFile, () => 0);

        public override void MarkInitialized() => store.Write(VersionFile, DataVersion);

        public override List<WorkOrder> GetOrders() => store.Read(OrdersFile, () => new List<WorkOrder>());

        public override void SaveOrders(List<WorkOrder> orders) => store.Write(OrdersFile, orders);

        public override List<StaffMember> GetStaff() => store.Read(StaffFile, () => new List<StaffMember>());

        public override List<ImportBatch> GetBatches() => store.Read(BatchesFile, () => new List<ImportBatch>());

        public override BatchData GetBatchData(string id) => store.Read($"batches/{SafeId(id)}.json", () => new BatchData());

        public override void AddBatch(ImportBatch batch, BatchData data)
        {
            store.Write($"batches/{SafeId(batch.Id)}.json", data);
            store.Update(BatchesFile, () => new List<ImportBatch>(), list => list.Add(batch));
            if (batch.Kind == ImportKind.Staff)
            {
                store.Write(StaffFile, data.Staff);
            }
        }

        public override List<Correction> GetCorrections() => store.Read(CorrectionsFile, () => new List<Correction>());

        public override void AddCorrection(Correction correction) =>
            store.Update(CorrectionsFile, () => new List<Correction>(), list => list.Add(correction));

        public override bool RevokeCorrection(string id, string user, string reason, DateTimeOffset at)
        {
            var found = false;
            store.Update(CorrectionsFile, () => new List<Correction>(), list =>
            {
                var target = list.FirstOrDefault(c => c.Id == id && !c.Revoked);
                if (target != null)
                {
                    target.Revoked = true;
                    target.RevokedBy = user;
                    target.RevokedAt = at;
                    target.RevokeReason = reason;
                    found = true;
                }
            });
            return found;
        }

        public override List<OperationLog> GetLogs() => store.Read(LogsFile, () => new List<OperationLog>());

        public override void AddLog(string user, string category, string message, DateTimeOffset? at = null) =>
            store.Update(LogsFile, () => new List<OperationLog>(), list =>
            {
                list.Add(new OperationLog { At = at ?? Clock.Now, User = user, Category = category, Message = message });
                if (list.Count > MaxLogs)
                {
                    list.RemoveRange(0, list.Count - MaxLogs);
                }
            });

        public override LaborSettings GetSettings() => store.Read(SettingsFile, () => new LaborSettings());

        public override void SaveSettings(LaborSettings settings) => store.Write(SettingsFile, settings);

        public override PendingImport? GetPending(string token) =>
            IsPendingToken(token) ? store.Read<PendingImport?>($"pending/{token}.json", () => null) : null;

        public override void SavePending(PendingImport pending) => store.Write($"pending/{pending.Token}.json", pending);

        public override void DeletePending(string token)
        {
            if (IsPendingToken(token))
            {
                store.Delete($"pending/{token}.json");
            }
        }

        public override List<AdvanceRequest> GetAdvances() => store.Read(AdvancesFile, () => new List<AdvanceRequest>());

        public override void UpdateAdvances(Action<List<AdvanceRequest>> mutate) => store.Update(AdvancesFile, () => new List<AdvanceRequest>(), mutate);

        public override AdvanceSettings GetAdvanceSettings() => store.Read(AdvanceSettingsFile, () => new AdvanceSettings());

        public override void SaveAdvanceSettings(AdvanceSettings settings) => store.Write(AdvanceSettingsFile, settings);

        public override List<MinimumWage> GetMinimumWages() => store.Read(MinimumWagesFile, MasterData.CreateMinimumWages);

        public override void SaveMinimumWages(List<MinimumWage> list) => store.Write(MinimumWagesFile, list);

        public override List<InsuranceRates> GetInsuranceRates() => store.Read(InsuranceRatesFile, MasterData.CreateInsuranceRates);

        public override void SaveInsuranceRates(List<InsuranceRates> list) => store.Write(InsuranceRatesFile, list);

        public override Dictionary<string, string> GetAreaMap() => store.Read(AreaMapFile, MasterData.CreateAreaMap);

        public override void SaveAreaMap(Dictionary<string, string> map) => store.Write(AreaMapFile, map);

        public override List<WageAdjustment> GetWageAdjustments() => store.Read(WageAdjustmentsFile, () => new List<WageAdjustment>());

        public override void UpdateWageAdjustments(Action<List<WageAdjustment>> mutate) => store.Update(WageAdjustmentsFile, () => new List<WageAdjustment>(), mutate);

        public override List<AppUser> GetUsers() => store.Read(UsersFile, () => new List<AppUser>());

        public override void SaveUser(AppUser user) =>
            store.Update(UsersFile, () => new List<AppUser>(), list =>
            {
                list.RemoveAll(u => string.Equals(u.LoginId, user.LoginId, StringComparison.OrdinalIgnoreCase));
                list.Add(user);
            });

        public override List<UserMfa> GetMfaList() => store.Read(MfaFile, () => new List<UserMfa>());

        public override void SaveMfa(UserMfa mfa) =>
            store.Update(MfaFile, () => new List<UserMfa>(), list =>
            {
                list.RemoveAll(m => string.Equals(m.LoginId, mfa.LoginId, StringComparison.OrdinalIgnoreCase));
                list.Add(mfa);
            });

        public override void DeleteUser(string loginId) =>
            store.Update(UsersFile, () => new List<AppUser>(), list =>
                list.RemoveAll(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase)));

        public override void DeleteMfa(string loginId) =>
            store.Update(MfaFile, () => new List<UserMfa>(), list =>
                list.RemoveAll(m => string.Equals(m.LoginId, loginId, StringComparison.OrdinalIgnoreCase)));

        public override void Clear()
        {
            // 全データを消しても、発行したユーザーと MFA の登録は消さない
            var users = GetUsers();
            var mfa = GetMfaList();
            store.Clear();
            if (users.Count > 0)
            {
                store.Write(UsersFile, users);
            }
            if (mfa.Count > 0)
            {
                store.Write(MfaFile, mfa);
            }
        }

        private static string SafeId(string id) =>
            id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? id : throw new ArgumentException("不正なIDです。", nameof(id));
    }
}
