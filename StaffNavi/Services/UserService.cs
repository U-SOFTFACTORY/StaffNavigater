using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>
    /// ログインとユーザー管理。
    ///   ・管理者：設定ファイル（appsettings.Production.json の Demo:Users）に書いた人。ユーザー管理画面を使える。
    ///   ・一般ユーザー：管理者がユーザー管理画面で発行した人（DB の app_users）。ログインIDはメールアドレス。パスワードはハッシュで保存する。
    ///   ・全員、パスワードのあとに認証アプリの確認コード（MFA）が必要。初回ログインで認証アプリを登録する。
    ///   ・初期パスワード・再発行したパスワードでログインしたら、パスワードを変えるまで他の画面を使えない。
    ///   ・パスワード・確認コードとも 5 回続けて失敗すると 15 分ロックする。停止したユーザーはログイン中でも次の操作で締め出す。
    /// </summary>
    public partial class UserService(IOptionsMonitor<DemoOptions> demo, LaborRepository repo)
    {
        /// <summary>ユーザー管理画面を使える人（管理者）の認可ポリシー名</summary>
        public const string AdminPolicy = "Admin";

        /// <summary>管理者かどうかを入れるクレーム</summary>
        public const string AdminClaim = "staffnavi:admin";

        /// <summary>ユーザーの出どころ（config＝設定ファイル／db＝ユーザー管理画面で発行）を入れるクレーム</summary>
        public const string SourceClaim = "staffnavi:source";

        /// <summary>パスワードの変更が必要（初期パスワード・再発行したパスワードでログインした）ことを入れるクレーム</summary>
        public const string MustChangeClaim = "staffnavi:must-change";

        /// <summary>パスワードは合っていて、確認コード（MFA）の入力を待っている間の Cookie</summary>
        public const string MfaScheme = "StaffNavi.Mfa";
        /// <summary>MFA の段階（setup＝認証アプリの登録／verify＝確認コードの入力）</summary>
        public const string MfaStateClaim = "staffnavi:mfa";
        /// <summary>登録中の認証アプリの秘密鍵（登録が終わるまでは DB に入れない）</summary>
        public const string MfaSecretClaim = "staffnavi:mfa-secret";

        /// <summary>確認コード（MFA）を通ってログインしたことを入れるクレーム（値は mfa）</summary>
        public const string AmrClaim = "amr";

        /// <summary>認証アプリに表示されるサービス名</summary>
        public const string MfaIssuer = "GSManager";

        public const int MaxFailures = 5;
        public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);
        public const int MinPasswordLength = 8;
        public const int GeneratedPasswordLength = 16;

        private static readonly PasswordHasher<AppUser> Hasher = new();
        private readonly Lock sync = new();

        /// <summary>確認コード（MFA）の失敗回数とロック（ログインIDごと。アプリを再起動すると消える）</summary>
        private readonly Dictionary<string, (int Count, DateTimeOffset? Until)> mfaFailures = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>設定ファイルのユーザー（管理者）</summary>
        public IReadOnlyList<DemoUser> Admins => demo.CurrentValue.Users;

        public bool IsAdminId(string loginId) =>
            Admins.Any(u => string.Equals(u.LoginId, loginId.Trim(), StringComparison.OrdinalIgnoreCase));

        // =================================================================
        // ログイン（1段目：ログインIDとパスワード）
        // =================================================================

        /// <summary>
        /// ログインIDとパスワードを確かめ、成功すれば確認コード（MFA）待ちの Cookie に入れるクレームを返す。失敗したら Error にメッセージを入れる。
        /// 認証アプリを登録していない人には、新しい秘密鍵を作って登録の段階にする。
        /// </summary>
        public (ClaimsIdentity? Identity, string? Error) SignIn(string loginId, string password)
        {
            loginId = loginId.Trim();
            const string invalid = "ログインIDまたはパスワードが正しくありません。";

            ClaimsIdentity identity;
            var admin = Admins.FirstOrDefault(u => string.Equals(u.LoginId, loginId, StringComparison.OrdinalIgnoreCase));
            if (admin != null)
            {
                if (admin.Password == "" || !FixedEquals(admin.Password, password))
                {
                    return (null, invalid);
                }
                identity = Identity(admin.LoginId, admin.Name, admin.Role, true, "config", MfaScheme);
            }
            else
            {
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
                    repo.SaveUser(user);
                    identity = Identity(user.LoginId, user.Name, user.Role, false, "db", MfaScheme);
                }
            }

            if (MfaLockedUntil(identity.FindFirst(ClaimTypes.NameIdentifier)!.Value) is { } mfaUntil)
            {
                return (null, $"確認コードの入力に続けて失敗したため、{mfaUntil:HH:mm} までログインできません。");
            }
            if (repo.GetMfa(loginId) == null)
            {
                identity.AddClaim(new Claim(MfaStateClaim, "setup"));
                identity.AddClaim(new Claim(MfaSecretClaim, Totp.NewSecret()));
            }
            else
            {
                identity.AddClaim(new Claim(MfaStateClaim, "verify"));
            }
            return (identity, null);
        }

        // =================================================================
        // ログイン（2段目：認証アプリの確認コード）
        // =================================================================

        /// <param name="Identity">成功したときのログイン用クレーム</param>
        /// <param name="Error">失敗したときのメッセージ</param>
        /// <param name="Restart">true ならパスワードの入力からやり直す（ロックした・登録が消えたなど）</param>
        public record MfaResult(ClaimsIdentity? Identity, string? Error, bool Restart);

        /// <summary>確認コードを確かめ、成功すればログイン用のクレームを返す（登録の段階なら、ここで認証アプリの登録を保存する）</summary>
        public MfaResult CompleteMfa(ClaimsPrincipal pending, string? code, string scheme)
        {
            var loginId = pending.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            var state = pending.FindFirstValue(MfaStateClaim);
            if (loginId == "" || state == null || !IsStillValid(pending))
            {
                return new(null, "もう一度ログインしてください。", true);
            }

            lock (sync)
            {
                if (MfaLockedUntil(loginId) is { } until)
                {
                    return new(null, $"確認コードの入力に続けて失敗したため、{until:HH:mm} までログインできません。", true);
                }

                if (state == "setup")
                {
                    var secret = pending.FindFirstValue(MfaSecretClaim) ?? "";
                    if (Totp.Verify(secret, code, 0) is not { } step)
                    {
                        return MfaFailed(loginId, pending);
                    }
                    repo.SaveMfa(new UserMfa { LoginId = loginId, Secret = secret, EnabledAt = Clock.Now, LastStep = step });
                    repo.AddLog(pending.Identity?.Name ?? loginId, "ユーザー管理", $"認証アプリ（MFA）を登録しました（{loginId}）");
                }
                else
                {
                    var mfa = repo.GetMfa(loginId);
                    if (mfa == null)
                    {
                        return new(null, "認証アプリの登録が取り消されています。もう一度ログインして、認証アプリを登録し直してください。", true);
                    }
                    if (Totp.Verify(mfa.Secret, code, mfa.LastStep) is not { } step)
                    {
                        return MfaFailed(loginId, pending);
                    }
                    mfa.LastStep = step;
                    repo.SaveMfa(mfa);
                }
                mfaFailures.Remove(loginId);

                // ログイン用のクレーム（MFA の段階・秘密鍵は入れない）
                var identity = new ClaimsIdentity(
                    pending.Claims.Where(c => c.Type != MfaStateClaim && c.Type != MfaSecretClaim).Select(c => new Claim(c.Type, c.Value)), scheme);
                identity.AddClaim(new Claim(AmrClaim, "mfa"));
                if (pending.FindFirstValue(SourceClaim) == "db" && repo.GetUser(loginId) is { } user)
                {
                    user.LastLoginAt = Clock.Now;
                    repo.SaveUser(user);
                    if (user.MustChangePassword)
                    {
                        identity.AddClaim(new Claim(MustChangeClaim, "1"));
                    }
                }
                return new(identity, null, false);
            }
        }

        private MfaResult MfaFailed(string loginId, ClaimsPrincipal pending)
        {
            var (count, _) = mfaFailures.GetValueOrDefault(loginId);
            count++;
            if (count >= MaxFailures)
            {
                var until = Clock.Now.Add(LockTime);
                mfaFailures[loginId] = (0, until);
                repo.AddLog(pending.Identity?.Name ?? loginId, "ログイン", $"確認コードの入力に{MaxFailures}回続けて失敗したため、{LockTime.TotalMinutes:0}分ロックしました（{loginId}）");
                return new(null, $"確認コードの入力に続けて失敗したため、{until:HH:mm} までログインできません。", true);
            }
            mfaFailures[loginId] = (count, null);
            return new(null, "確認コードが正しくありません。認証アプリに表示されている最新の6桁を入力してください。", false);
        }

        private DateTimeOffset? MfaLockedUntil(string loginId)
        {
            lock (sync)
            {
                if (mfaFailures.TryGetValue(loginId, out var f) && f.Until is { } until)
                {
                    if (until > Clock.Now)
                    {
                        return until;
                    }
                    mfaFailures.Remove(loginId);
                }
                return null;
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

        /// <summary>認証アプリを登録済みのログインID</summary>
        public HashSet<string> MfaRegisteredIds() =>
            repo.GetMfaList().Select(m => m.LoginId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>ユーザーを発行する。初期パスワードは自動で作り、次のログインで変更してもらう。成功したら初期パスワードを返す</summary>
        public (string? Password, string? Error) Create(string? loginId, string? name, string? role, string by)
        {
            loginId = (loginId ?? "").Trim().ToLowerInvariant();
            name = (name ?? "").Trim();
            role = (role ?? "").Trim();
            if (loginId.Length > 254 || !EmailPattern().IsMatch(loginId))
            {
                return (null, "ログインIDには、メールアドレスを入力してください。");
            }
            if (name == "")
            {
                return (null, "氏名を入力してください。");
            }
            var password = GeneratePassword();

            lock (sync)
            {
                if (IsAdminId(loginId) || repo.GetUser(loginId) != null)
                {
                    return (null, $"ログインID「{loginId}」はすでに使われています。");
                }
                var now = Clock.Now;
                var user = new AppUser { LoginId = loginId, Name = name, Role = role, MustChangePassword = true, CreatedAt = now, UpdatedAt = now };
                user.PasswordHash = Hasher.HashPassword(user, password);
                repo.SaveUser(user);
                // 以前に同じIDで登録された認証アプリが残っていれば消す
                repo.DeleteMfa(loginId);
            }
            repo.AddLog(by, "ユーザー管理", $"ユーザーを発行しました（{loginId}・{name}）");
            return (password, null);
        }

        /// <summary>氏名・役割を変える</summary>
        public string? Update(string loginId, string? name, string? role, string by)
        {
            name = (name ?? "").Trim();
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
                user.Role = (role ?? "").Trim();
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
            }
            repo.AddLog(by, "ユーザー管理", $"ユーザーの氏名・役割を変更しました（{loginId}・{name}）");
            return null;
        }

        /// <summary>パスワードを再発行する（自動で作る。ロックも解除し、次のログインで変更してもらう）。成功したら新しいパスワードと氏名を返す</summary>
        public (string? Password, string? Name, string? Error) ResetPassword(string loginId, string by)
        {
            var password = GeneratePassword();
            string name;
            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null)
                {
                    return (null, null, "ユーザーが見つかりません。");
                }
                user.PasswordHash = Hasher.HashPassword(user, password);
                user.MustChangePassword = true;
                user.FailedCount = 0;
                user.LockedUntil = null;
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
                name = user.Name;
            }
            repo.AddLog(by, "ユーザー管理", $"パスワードを再発行しました（{loginId}）");
            return (password, name, null);
        }

        /// <summary>認証アプリの登録を取り消す（機種変更などで使えなくなったとき。次のログインで登録し直す）</summary>
        public string? ResetMfa(string loginId, string by)
        {
            lock (sync)
            {
                if (repo.GetUser(loginId) == null && !IsAdminId(loginId))
                {
                    return "ユーザーが見つかりません。";
                }
                repo.DeleteMfa(loginId);
                mfaFailures.Remove(loginId);
            }
            repo.AddLog(by, "ユーザー管理", $"認証アプリ（MFA）の登録を取り消しました（{loginId}）");
            return null;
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

        /// <summary>ユーザーを削除する（認証アプリの登録も消す。操作ログは残す）。自分自身は削除できない</summary>
        public string? Delete(string loginId, string myLoginId, string by)
        {
            if (string.Equals(loginId, myLoginId, StringComparison.OrdinalIgnoreCase))
            {
                return "自分自身は削除できません。";
            }
            lock (sync)
            {
                var user = repo.GetUser(loginId);
                if (user == null)
                {
                    return "ユーザーが見つかりません。";
                }
                repo.DeleteUser(user.LoginId);
                repo.DeleteMfa(user.LoginId);
            }
            repo.AddLog(by, "ユーザー管理", $"ユーザーを削除しました（{loginId}）");
            return null;
        }

        // =================================================================
        // 本人のパスワード変更・パスワードを忘れたとき
        // =================================================================

        /// <summary>本人がパスワードを変える（発行ユーザーだけ。管理者は設定ファイルで変える）</summary>
        public string? ChangeOwnPassword(string loginId, string current, string next)
        {
            if (CheckPassword(next) is { } error)
            {
                return error;
            }
            if (current == next)
            {
                return "今のパスワードと違うパスワードにしてください。";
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
                user.MustChangePassword = false;
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
                repo.AddLog(user.Name, "ユーザー管理", $"パスワードを変更しました（{loginId}）");
            }
            return null;
        }

        /// <summary>
        /// パスワードを忘れたとき：ログインID（メールアドレス）と認証アプリの確認コードで、新しいパスワードに変える。
        /// 認証アプリを登録していない人・管理者は使えない（管理者に再発行してもらう）。
        /// </summary>
        public string? ResetWithMfa(string loginId, string? code, string next)
        {
            loginId = loginId.Trim();
            const string invalid = "ログインID、または認証アプリの確認コードが正しくありません。";
            if (CheckPassword(next) is { } error)
            {
                return error;
            }
            if (MfaLockedUntil(loginId) is { } until)
            {
                return $"確認コードの入力に続けて失敗したため、{until:HH:mm} まで変更できません。";
            }
            lock (sync)
            {
                var user = IsAdminId(loginId) ? null : repo.GetUser(loginId);
                var mfa = user is { Active: true } ? repo.GetMfa(loginId) : null;
                var pending = new ClaimsPrincipal(Identity(loginId, user?.Name ?? loginId, "", false, "db", MfaScheme));
                if (user == null || mfa == null || Totp.Verify(mfa.Secret, code, mfa.LastStep) is not { } step)
                {
                    var result = MfaFailed(loginId, pending);
                    return result.Restart ? result.Error : invalid;
                }
                mfaFailures.Remove(loginId);
                mfa.LastStep = step;
                repo.SaveMfa(mfa);
                user.PasswordHash = Hasher.HashPassword(user, next);
                user.MustChangePassword = false;
                user.FailedCount = 0;
                user.LockedUntil = null;
                user.UpdatedAt = Clock.Now;
                repo.SaveUser(user);
                repo.AddLog(user.Name, "ユーザー管理", $"パスワードを忘れたため、認証アプリで確認して変更しました（{loginId}）");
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

        /// <summary>
        /// 16文字の初期パスワードを作る（英大文字・英小文字・数字・記号をそれぞれ必ず含める）。
        /// 見間違えやすい 0/O・1/l/I と、メールで崩れやすい記号は使わない。
        /// </summary>
        public static string GeneratePassword()
        {
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
            const string lower = "abcdefghijkmnpqrstuvwxyz";
            const string digits = "23456789";
            const string symbols = "#$%&+=?@";
            const string all = upper + lower + digits + symbols;
            var chars = new char[GeneratedPasswordLength];
            chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
            chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
            chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
            chars[3] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
            for (var i = 4; i < chars.Length; i++)
            {
                chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
            }
            RandomNumberGenerator.Shuffle(chars.AsSpan());
            return new string(chars);
        }

        /// <summary>アカウント発行（再発行）をお知らせするメールのひな形</summary>
        public static string MailTemplate(string name, string loginId, string password, string loginUrl, bool reissue)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{name} 様");
            sb.AppendLine();
            if (reissue)
            {
                sb.AppendLine("GSManager（労務資料作成支援システム）のパスワードを再発行しました。");
                sb.AppendLine("下記の仮パスワードでログインし、パスワードの変更をお願いします。");
            }
            else
            {
                sb.AppendLine("GSManager（労務資料作成支援システム）のアカウントを発行しました。");
                sb.AppendLine("下記の初期パスワードでログインし、パスワードの変更をお願いします。");
            }
            sb.AppendLine();
            sb.AppendLine("■ログイン画面");
            sb.AppendLine(loginUrl);
            sb.AppendLine("■ログインID");
            sb.AppendLine(loginId);
            sb.AppendLine(reissue ? "■仮パスワード" : "■初期パスワード");
            sb.AppendLine(password);
            sb.AppendLine();
            sb.AppendLine("■多要素認証（MFA）について");
            sb.AppendLine("昨今のセキュリティ対策のため、本サイトは多要素認証（MFA）に対応しており、");
            sb.AppendLine("ログインの際に、パスワードに加えてスマートフォンの認証アプリに表示される確認コード（6桁）が必要です。");
            sb.AppendLine("事前に、スマートフォンに認証アプリ（Google Authenticator、Microsoft Authenticator など）をインストールしてください。");
            sb.AppendLine();
            if (!reissue)
            {
                sb.AppendLine("1. 初回ログイン時に表示されるQRコードを、認証アプリで読み取ってください。");
                sb.AppendLine("2. 認証アプリに表示される6桁の確認コードを入力すると、登録が完了します。");
                sb.AppendLine("3. 続けて、新しいパスワードを設定してください。");
                sb.AppendLine("4. 次回からは、パスワードを入力したあと、認証アプリの確認コードを入力してログインします。");
            }
            else
            {
                sb.AppendLine("パスワードを入力したあと、これまでどおり認証アプリの確認コードを入力し、新しいパスワードを設定してください。");
            }
            sb.AppendLine();
            sb.AppendLine("※パスワードを忘れた場合は、ログイン画面の「パスワードを忘れた場合」から、認証アプリの確認コードを使って再設定できます。");
            sb.AppendLine("※スマートフォンの機種変更などで認証アプリが使えなくなった場合は、管理者までご連絡ください。");
            return sb.ToString();
        }

        private static bool FixedEquals(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

        [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
        private static partial Regex EmailPattern();
    }
}
