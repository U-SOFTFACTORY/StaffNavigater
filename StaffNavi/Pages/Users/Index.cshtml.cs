using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Users
{
    /// <summary>
    /// ユーザー管理（ログインID＝メールアドレスの発行・パスワード再発行・認証アプリの登録の取り消し・停止）。
    /// 設定ファイル（Demo:Users）に書いた管理者だけが開ける（Program.cs の AuthorizeFolder("/Users", Admin)）。
    /// </summary>
    public class IndexModel(UserService users) : PageModel
    {
        public List<AppUser> Items { get; private set; } = [];
        public IReadOnlyList<DemoUser> Admins => users.Admins;
        /// <summary>認証アプリを登録済みのログインID</summary>
        public HashSet<string> MfaIds { get; private set; } = [];

        /// <summary>発行・再発行した直後に一度だけ見せるパスワード（保存はハッシュだけなので、あとからは見られない）</summary>
        public string? IssuedLoginId { get; private set; }
        public string? IssuedPassword { get; private set; }
        /// <summary>ご本人に送るメールのひな形</summary>
        public string? IssuedMail { get; private set; }
        public bool IssuedIsReissue { get; private set; }
        public string? Error { get; private set; }

        // 空欄は null で届く（ASP.NET Core の既定）ので、使う側で null を空文字として扱う
        [BindProperty] public string? NewLoginId { get; set; } = "";
        [BindProperty] public string? NewName { get; set; } = "";
        [BindProperty] public string? NewRole { get; set; } = "";

        private string Me => User.Identity?.Name ?? "";
        private string LoginUrl => $"{Request.Scheme}://{Request.Host}{Request.PathBase}/";

        public void OnGet() => Load();

        public IActionResult OnPostCreate()
        {
            var (password, error) = users.Create(NewLoginId, NewName, NewRole, Me);
            if (error != null)
            {
                Error = error;
            }
            else
            {
                IssuedLoginId = (NewLoginId ?? "").Trim().ToLowerInvariant();
                IssuedPassword = password;
                IssuedMail = UserService.MailTemplate((NewName ?? "").Trim(), IssuedLoginId, password!, LoginUrl, false);
                NewLoginId = NewName = NewRole = "";
                ModelState.Clear();
            }
            Load();
            return Page();
        }

        public IActionResult OnPostReset(string loginId)
        {
            var (issued, name, error) = users.ResetPassword(loginId, Me);
            if (error != null)
            {
                Error = error;
            }
            else
            {
                IssuedLoginId = loginId;
                IssuedPassword = issued;
                IssuedIsReissue = true;
                IssuedMail = UserService.MailTemplate(name!, loginId, issued!, LoginUrl, true);
            }
            Load();
            return Page();
        }

        public IActionResult OnPostResetMfa(string loginId)
        {
            if (users.ResetMfa(loginId, Me) is { } error)
            {
                TempData["Error"] = error;
            }
            else
            {
                TempData["Message"] = $"{loginId} の認証アプリの登録を取り消しました。次のログインで、認証アプリを登録し直します。";
            }
            return RedirectToPage();
        }

        public IActionResult OnPostUpdate(string loginId, string? name, string? role)
        {
            if (users.Update(loginId, name, role ?? "", Me) is { } error)
            {
                TempData["Error"] = error;
            }
            else
            {
                TempData["Message"] = $"{loginId} の氏名・役割を変更しました。";
            }
            return RedirectToPage();
        }

        public IActionResult OnPostActive(string loginId, bool active)
        {
            if (users.SetActive(loginId, active, Me) is { } error)
            {
                TempData["Error"] = error;
            }
            else
            {
                TempData["Message"] = active ? $"{loginId} の利用を再開しました。" : $"{loginId} の利用を停止しました（ログイン中の場合も、次の操作でログアウトされます）。";
            }
            return RedirectToPage();
        }

        public IActionResult OnPostDelete(string loginId)
        {
            if (users.Delete(loginId, User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "", Me) is { } error)
            {
                TempData["Error"] = error;
            }
            else
            {
                TempData["Message"] = $"{loginId} を削除しました（ログイン中の場合も、次の操作でログアウトされます）。";
            }
            return RedirectToPage();
        }

        private void Load()
        {
            Items = users.GetUsers();
            MfaIds = users.MfaRegisteredIds();
        }
    }
}
