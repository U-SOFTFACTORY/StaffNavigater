namespace StaffNavi.Models
{
    /// <summary>
    /// ユーザー管理画面で発行したログインユーザー（DB の app_users／JSON の users.json）。
    /// 設定ファイル（Demo:Users）のユーザーは管理者として別に扱い、ここには入れない。
    /// </summary>
    public class AppUser
    {
        public string LoginId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        /// <summary>パスワードのハッシュ（ASP.NET Core の PasswordHasher。平文は保存しない）</summary>
        public string PasswordHash { get; set; } = "";
        /// <summary>false にするとログインできなくなる（停止）</summary>
        public bool Active { get; set; } = true;
        /// <summary>続けてログインに失敗した回数（成功すると 0 に戻す）</summary>
        public int FailedCount { get; set; }
        /// <summary>この日時まではログインできない（失敗が続いたときのロック）</summary>
        public DateTimeOffset? LockedUntil { get; set; }
        public DateTimeOffset? LastLoginAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }
}
