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

        public bool IsMySql => string.Equals(Provider, MySql, StringComparison.OrdinalIgnoreCase);
    }
}
