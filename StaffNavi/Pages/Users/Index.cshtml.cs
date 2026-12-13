using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Users
{
    /// <summary>
    /// ユーザー管理（ログインIDの発行・パスワード再発行・停止）。
    /// 設定ファイル（Demo:Users）に書いた管理者だけが開ける（Program.cs の AuthorizeFolder("/Users", Admin)）。
    /// </summary>
    public class IndexModel(UserService users) : PageModel
    {
        public List<AppUser> Items { get; private set; } = [];
        public IReadOnlyList<DemoUser> Admins => users.Admins;

        /// <summary>発行・再発行した直後に一度だけ見せるパスワード（保存はハッシュだけなので、あとからは見られない）</summary>
        public string? IssuedLoginId { get; private set; }
        public string? IssuedPassword { get; private set; }
        public string? Error { get; private set; }

        [BindProperty] public string NewLoginId { get; set; } = "";
        [BindProperty] public string NewName { get; set; } = "";
        [BindProperty] public string NewRole { get; set; } = "";
        [BindProperty] public string? NewPassword { get; set; }

        private string Me => User.Identity?.Name ?? "";

        public void OnGet() => Load();

        public IActionResult OnPostCreate()
        {
            var (password, error) = users.Create(NewLoginId, NewName, NewRole, NewPassword, Me);
            if (error != null)
            {
                Error = error;
            }
            else
            {
                IssuedLoginId = NewLoginId.Trim();
                IssuedPassword = password;
                NewLoginId = NewName = NewRole = "";
                NewPassword = null;
                ModelState.Clear();
            }
            Load();
            return Page();
        }

        public IActionResult OnPostReset(string loginId, string? password)
        {
            var (issued, error) = users.ResetPassword(loginId, password, Me);
            if (error != null)
            {
                Error = error;
            }
            else
            {
                IssuedLoginId = loginId;
                IssuedPassword = issued;
            }
            Load();
            return Page();
        }

        public IActionResult OnPostUpdate(string loginId, string name, string? role)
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

        private void Load() => Items = users.GetUsers();
    }
}
