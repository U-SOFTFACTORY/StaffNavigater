namespace StaffNavi.Models
{
    /// <summary>
    /// ユーザー管理画面で発行したログインユーザー（DB の app_users／JSON の users.json）。
    /// 設定ファイル（Demo:Users）のユーザーは管理者として別に扱い、ここには入れない。
    /// </summary>
    public class AppUser
    {
        /// <summary>ログインID（メールアドレス。2026/12/14 以前に発行した人は英数字のIDのこともある）</summary>
        public string LoginId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        /// <summary>パスワードのハッシュ（ASP.NET Core の PasswordHasher。平文は保存しない）</summary>
        public string PasswordHash { get; set; } = "";
        /// <summary>次のログインでパスワードの変更が必要（初期パスワード・再発行したパスワードのとき）</summary>
        public bool MustChangePassword { get; set; }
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

    /// <summary>
    /// MFA（認証アプリ）の登録（DB の user_mfa／JSON の user-mfa.json）。管理者（設定ファイルのユーザー）の分も入れる。
    /// </summary>
    public class UserMfa
    {
        public string LoginId { get; set; } = "";
        /// <summary>認証アプリの秘密鍵（Base32）</summary>
        public string Secret { get; set; } = "";
        public DateTimeOffset EnabledAt { get; set; }
        /// <summary>最後に使った確認コードの時刻（30秒単位）。同じコードを二度使えないようにする</summary>
        public long LastStep { get; set; }
    }
}
