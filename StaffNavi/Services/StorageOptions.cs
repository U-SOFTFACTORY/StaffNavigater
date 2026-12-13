namespace StaffNavi.Services
{
    /// <summary>保存先の設定（appsettings の「Storage」）</summary>
    public class StorageOptions
    {
        public const string Json = "Json";
        public const string MySql = "MySql";

        /// <summary>保存先（Json＝App_Data の JSON ファイル／MySql＝MariaDB・MySQL。接続文字列は ConnectionStrings:StaffNavi）</summary>
        public string Provider { get; set; } = Json;

        /// <summary>JSON の保存フォルダ（Provider が Json のとき、および JSON からの移行元）</summary>
        public string DataDirectory { get; set; } = "App_Data";

        /// <summary>
        /// デモデータを使うか。true：データが空なら起動時にデモデータを作り、設定画面の「デモデータを初期化」を使える。
        /// 未指定の場合、Json は true、MySql は false（本番のデータを誤って消さないため）
        /// </summary>
        public bool? DemoData { get; set; }

        public bool IsMySql => string.Equals(Provider, MySql, StringComparison.OrdinalIgnoreCase);

        public bool UseDemoData => DemoData ?? !IsMySql;
    }
}
