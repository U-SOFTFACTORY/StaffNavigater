using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Services;

namespace StaffNavi.Pages.Account
{
    /// <summary>
    /// 本人のパスワード変更（ユーザー管理画面で発行したユーザーだけ。管理者は設定ファイルで変える）。
    /// 初期パスワード・再発行したパスワードでログインした人は、ここで変えるまで他の画面を使えない（Program.cs）。
    /// </summary>
    public class PasswordModel(UserService users) : PageModel
    {
        [BindProperty] public string Current { get; set; } = "";
        [BindProperty] public string Next { get; set; } = "";
        [BindProperty] public string Confirm { get; set; } = "";

        public string? Error { get; private set; }

        public bool IsAdmin => User.HasClaim(UserService.AdminClaim, "1");

        /// <summary>初期パスワード・再発行したパスワードでログインした（変更が必要）</summary>
        public bool MustChange => User.HasClaim(UserService.MustChangeClaim, "1");

        public void OnGet()
        {
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (IsAdmin)
            {
                return Page();
            }
            if (Next != Confirm)
            {
                Error = "新しいパスワード（確認）が一致しません。";
                return Page();
            }
            Error = users.ChangeOwnPassword(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "", Current, Next);
            if (Error != null)
            {
                return Page();
            }
            if (MustChange)
            {
                // 「変更が必要」の印を外してログインし直す
                var identity = new ClaimsIdentity(User.Claims.Where(c => c.Type != UserService.MustChangeClaim).Select(c => new Claim(c.Type, c.Value)),
                    CookieAuthenticationDefaults.AuthenticationScheme);
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            }
            TempData["Message"] = "パスワードを変更しました。次回から新しいパスワードでログインしてください。";
            return RedirectToPage("/Index");
        }
    }
}
