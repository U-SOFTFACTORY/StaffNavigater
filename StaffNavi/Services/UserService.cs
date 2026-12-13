using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// ログインとユーザー管理。
    ///   ・管理者：設定ファイル（appsettings.Production.json の Demo:Users）に書いた人。ユーザー管理画面を使える。
    ///   ・一般ユーザー：管理者がユーザー管理画面で発行した人（DB の app_users）。パスワードはハッシュで保存する。
    ///   ・一般ユーザーは 5 回続けて失敗すると 15 分ロックする。停止したユーザーはログイン中でも次の操作で締め出す。
    /// </summary>
    public partial class UserService(IOptionsMonitor<DemoOptions> demo, LaborRepository repo)
    {
        /// <summary>ユーザー管理画面を使える人（管理者）の認可ポリシー名</summary>
        public const string AdminPolicy = "Admin";

        /// <summary>管理者かどうかを入れるクレーム</summary>
        public const string AdminClaim = "staffnavi:admin";

        /// <summary>ユーザーの出どころ（config＝設定ファイル／db＝ユーザー管理画面で発行）を入れるクレーム</summary>
        public const string SourceClaim = "staffnavi:source";

        public const int MaxFailures = 5;
        public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);
        public const int MinPasswordLength = 8;

        private static readonly PasswordHasher<AppUser> Hasher = new();
        private readonly Lock sync = new();

        /// <summary>設定ファイルのユーザー（管理者）</summary>
        public IReadOnlyList<DemoUser> Admins => demo.CurrentValue.Users;

        public bool IsAdminId(string loginId) =>
            Admins.Any(u => string.Equals(u.LoginId, loginId.Trim(), StringComparison.OrdinalIgnoreCase));

        // =================================================================
        // ログイン
        // =================================================================

        /// <summary>ログインIDとパスワードを確かめ、成功すればログインに使うクレームを返す。失敗したら Error にメッセージを入れる</summary>
        public (ClaimsIdentity? Identity, string? Error) SignIn(string loginId, string password, string scheme)
        {
            loginId = loginId.Trim();
            const string invalid = "ログインIDまたはパスワードが正しくありません。";

            var admin = Admins.FirstOrDefault(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase));
            if (admin != null)
            {
                return admin.Password != "" && admin.Password == password
                    ? (Identity(admin.LoginId, admin.Name, admin.Role, true, "config", scheme), null)
                    : (null, invalid);
            }

            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null || !user.Active)
                {
                    return (null, invalid);
                }
                var now = Clock.Now;
                if (user.LockedUntil is { } until && until > now)
                {
                    return (null, $"ログインに続けて失敗したため、{until:HH:mm} までログインできません。");
                }

                var result = Hasher.VerifyHashedPassword(user, user.PasswordHash, password);
                if (result == PasswordVerificationResult.Failed)
                {
                    user.FailedCount++;
                    if (user.FailedCount >= MaxFailures)
                    {
                        user.FailedCount = 0;
                        user.LockedUntil = now.Add(LockTime);
                        repo.SaveUser(user);
                        repo.AddLog(user.Name, "ログイン", $"ログインに{MaxFailures}回続けて失敗したため、{LockTime.TotalMinutes:0}分ロックしました（{user.LoginId}）");
                        return (null, $"ログインに続けて失敗したため、{user.LockedUntil:HH:mm} までログインできません。");
                    }
                    repo.SaveUser(user);
                    return (null, invalid);
                }

                if (result == PasswordVerificationResult.SuccessRehashNeeded)
                {
                    user.PasswordHash = Hasher.HashPassword(user, password);
                }
                user.FailedCount = 0;
                user.LockedUntil = null;
                user.LastLoginAt = now;
                repo.SaveUser(user);
                return (Identity(user.LoginId, user.Name, user.Role, false, "db", scheme), null);
            }
        }

        private static ClaimsIdentity Identity(string loginId, string name, string role, bool isAdmin, string source, string scheme)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, loginId),
                new(ClaimTypes.Name, name),
                new(ClaimTypes.Role, role),
                new(SourceClaim, source),
            };
            if (isAdmin)
            {
                claims.Add(new Claim(AdminClaim, "1"));
            }
            return new ClaimsIdentity(claims, scheme);
        }

        /// <summary>ログイン中の人がまだ使えるか（停止・削除された発行ユーザー、設定から消えた管理者は締め出す）</summary>
        public bool IsStillValid(ClaimsPrincipal principal)
        {
            var loginId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (loginId == null)
            {
                return false;
            }
            return principal.FindFirstValue(SourceClaim) switch
            {
                "config" => IsAdminId(loginId),
                "db" => repo.GetUser(loginId) is { Active: true },
                // 以前の Cookie（出どころのクレームがない）は、設定ファイルのユーザーならそのまま使える
                _ => IsAdminId(loginId),
            };
        }

        // =================================================================
        // ユーザー管理（管理者だけが使う）
        // =================================================================

        public List<AppUser> GetUsers() => repo.GetUsers();

        /// <summary>ユーザーを発行する。password が空なら自動で作る。成功したら初期パスワードを返す</summary>
        public (string? Password, string? Error) Create(string loginId, string name, string role, string? password, string by)
        {
            loginId = loginId.Trim();
            name = name.Trim();
            role = role.Trim();
            if (!LoginIdPattern().IsMatch(loginId))
            {
                return (null, "ログインIDは、半角英数字と「. _ -」で3〜50文字にしてください。");
            }
            if (name == "")
            {
                return (null, "氏名を入力してください。");
            }
            if (string.IsNullOrWhiteSpace(password))
            {
                password = GeneratePassword();
            }
            else if (CheckPassword(password) is { } error)
            {
                return (null, error);
            }

            lock (sync)
            {
                if (IsAdminId(loginId) || repo.GetUser(loginId) != null)
                {
                    return (null, $"ログインID「{loginId}」はすでに使われています。");
                }
                var now = Clock.Now;
                var user = new AppUser { LoginId = loginId, Name = name, Role = role, CreatedAt = now, UpdatedAt = now };
                user.PasswordHash = Hasher.HashPassword(user, password);
                repo.SaveUser(user);
            }
            repo.AddLog(by, "ユーザー管理", $"ユーザーを発行しました（{loginId}・{name}）");
            return (password, null);
        }

        /// <summary>氏名・役割を変える</summary>
        public string? Update(string loginId, string name, string role, string by)
        {
            name = name.Trim();
            if (name == "")
            {
                return "氏名を入力してください。";
            }
            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null)
                {
                    return "ユーザーが見つかりません。";
                }
                user.Name = name;
                user.Role = role.Trim();
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
            }
            repo.AddLog(by, "ユーザー管理", $"ユーザーの氏名・役割を変更しました（{loginId}・{name}）");
            return null;
        }

        /// <summary>パスワードを再発行する（ロックも解除する）。password が空なら自動で作る。成功したら新しいパスワードを返す</summary>
        public (string? Password, string? Error) ResetPassword(string loginId, string? password, string by)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                password = GeneratePassword();
            }
            else if (CheckPassword(password) is { } error)
            {
                return (null, error);
            }
            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null)
                {
                    return (null, "ユーザーが見つかりません。");
                }
                user.PasswordHash = Hasher.HashPassword(user, password);
                user.FailedCount = 0;
                user.LockedUntil = null;
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
            }
            repo.AddLog(by, "ユーザー管理", $"パスワードを再発行しました（{loginId}）");
            return (password, null);
        }

        /// <summary>利用を停止する・再開する</summary>
        public string? SetActive(string loginId, bool active, string by)
        {
            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null)
                {
                    return "ユーザーが見つかりません。";
                }
                user.Active = active;
                user.FailedCount = 0;
                user.LockedUntil = null;
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
            }
            repo.AddLog(by, "ユーザー管理", active ? $"ユーザーの利用を再開しました（{loginId}）" : $"ユーザーの利用を停止しました（{loginId}）");
            return null;
        }

        /// <summary>本人がパスワードを変える（発行ユーザーだけ。管理者は設定ファイルで変える）</summary>
        public string? ChangeOwnPassword(string loginId, string current, string next)
        {
            if (CheckPassword(next) is { } error)
            {
                return error;
            }
            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null || !user.Active)
                {
                    return "ユーザーが見つかりません。";
                }
                if (Hasher.VerifyHashedPassword(user, user.PasswordHash, current) == PasswordVerificationResult.Failed)
                {
                    return "今のパスワードが正しくありません。";
                }
                user.PasswordHash = Hasher.HashPassword(user, next);
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
                repo.AddLog(user.Name, "ユーザー管理", $"パスワードを変更しました（{loginId}）");
            }
            return null;
        }

        public static string? CheckPassword(string password)
        {
            if (password.Length < MinPasswordLength)
            {
                return $"パスワードは{MinPasswordLength}文字以上にしてください。";
            }
            if (!password.Any(char.IsAsciiLetter) || !password.Any(char.IsAsciiDigit))
            {
                return "パスワードには、半角の英字と数字を両方含めてください。";
            }
            return null;
        }

        /// <summary>12文字のパスワードを作る（見間違えやすい 0/O・1/l/I は使わない）</summary>
        public static string GeneratePassword()
        {
            const string letters = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ";
            const string digits = "23456789";
            const string all = letters + digits;
            var chars = new char[12];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
            }
            // 英字と数字を必ず含める
            chars[RandomNumberGenerator.GetInt32(6)] = letters[RandomNumberGenerator.GetInt32(letters.Length)];
            chars[6 + RandomNumberGenerator.GetInt32(6)] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
            return new string(chars);
        }

        [GeneratedRegex(@"^[A-Za-z0-9._-]{3,50}$")]
        private static partial Regex LoginIdPattern();
    }
}
