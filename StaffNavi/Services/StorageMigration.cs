using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// JSON（App_Data）のデータを MySQL に移す。
    /// 使い方：dotnet StaffNavi.dll --migrate-json-to-mysql
    ///   ・移行元は Storage:DataDirectory の JSON、移行先は ConnectionStrings:StaffNavi の DB（Storage:Provider の値は問わない）
    ///   ・移行先が空でない場合は何もしない（二重登録を防ぐ）
    ///   ・移したあと、件数を移行元と比べて表示する
    ///   ・--masters-only を付けると、マスタ・設定（最低賃金・社会保険料率・エリア設定・計算設定・前払いの設定）だけを移す
    /// </summary>
    public static class StorageMigration
    {
        public const string Command = "--migrate-json-to-mysql";

        /// <summary>マスタ・設定だけを移す（取込データ・補正・前払い・操作ログ・受注は移さない）</summary>
        public const string MastersOnly = "--masters-only";

        public static int Run(IServiceProvider services, StorageOptions storage, string? connectionString, bool mastersOnly = false)
        {
            var source = new JsonLaborRepository(services.GetRequiredService<DataStore>());
            var target = new MySqlLaborRepository(connectionString ?? "");
            Console.WriteLine($"移行元：JSON（{storage.DataDirectory}）");

            if (source.IsEmpty && !mastersOnly)
            {
                Console.WriteLine("移行元にデータがありません。");
                return 1;
            }
            if (!target.IsEmpty)
            {
                Console.WriteLine("移行先の DB にすでにデータがあるため、中止しました（二重登録を防ぐため、空の DB に対して実行してください）。");
                return 1;
            }

            // 設定・マスタ
            target.SaveSettings(source.GetSettings());
            target.SaveAdvanceSettings(source.GetAdvanceSettings());
            target.SaveMinimumWages(source.GetMinimumWages());
            target.SaveInsuranceRates(source.GetInsuranceRates());
            target.SaveAreaMap(source.GetAreaMap());

            if (mastersOnly)
            {
                target.MarkInitialized();
                Console.WriteLine("マスタ・設定を移しました（最低賃金 {0:#,0}件・社会保険料率 {1}年度・エリア設定 {2}件・計算設定・前払いの設定）。",
                    target.GetMinimumWages().Count, target.GetInsuranceRates().Count, target.GetAreaMap().Count);
                return 0;
            }
            target.SaveOrders(source.GetOrders());

            // 取込（取込の順に登録する。スタッフは最新のスタッフ取込が「現在のスタッフ」になる）
            var batches = source.GetBatches();
            foreach (var batch in batches)
            {
                target.AddBatch(batch, source.GetBatchData(batch.Id));
                Console.WriteLine($"  取込 {batch.Id}（{batch.Kind.Label()}・{batch.RowCount:#,0}行）");
            }

            // 補正・修正・前払い・操作ログ
            foreach (var correction in source.GetCorrections())
            {
                target.AddCorrection(correction);
            }
            var adjustments = source.GetWageAdjustments();
            target.UpdateWageAdjustments(list => list.AddRange(adjustments));
            var advances = source.GetAdvances();
            target.UpdateAdvances(list => list.AddRange(advances));
            foreach (var user in source.GetUsers())
            {
                target.SaveUser(user);
            }
            foreach (var mfa in source.GetMfaList())
            {
                target.SaveMfa(mfa);
            }
            foreach (var log in source.GetLogs())
            {
                target.AddLog(log.User, log.Category, log.Message, log.At);
            }
            target.MarkInitialized();

            // 件数の確認
            var checks = new (string Label, int Source, int Target)[]
            {
                ("取込", batches.Count, target.GetBatches().Count),
                ("現在のスタッフ", source.GetStaff().Count, target.GetStaff().Count),
                ("受注", source.GetOrders().Count, target.GetOrders().Count),
                ("補正", source.GetCorrections().Count, target.GetCorrections().Count),
                ("賃金の修正", adjustments.Count, target.GetWageAdjustments().Count),
                ("前払い申請", advances.Count, target.GetAdvances().Count),
                ("操作ログ", source.GetLogs().Count, target.GetLogs().Count),
                ("最低賃金", source.GetMinimumWages().Count, target.GetMinimumWages().Count),
                ("社会保険料率（年度）", source.GetInsuranceRates().Count, target.GetInsuranceRates().Count),
                ("エリア設定", source.GetAreaMap().Count, target.GetAreaMap().Count),
                ("ログインユーザー", source.GetUsers().Count, target.GetUsers().Count),
                ("MFA（認証アプリ）の登録", source.GetMfaList().Count, target.GetMfaList().Count),
            };
            var ok = true;
            Console.WriteLine("件数の確認（移行元 → 移行先）");
            foreach (var (label, from, to) in checks)
            {
                Console.WriteLine($"  {(from == to ? "OK" : "NG")}  {label}：{from:#,0} → {to:#,0}");
                ok &= from == to;
            }
            Console.WriteLine(ok ? "移行が完了しました。" : "件数が合わない項目があります。内容を確認してください。");
            return ok ? 0 : 1;
        }
    }
}
