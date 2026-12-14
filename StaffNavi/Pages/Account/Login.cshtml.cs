using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Security.Claims;
using StaffNavi.Services;

namespace StaffNavi.Pages.Account
{
    /// <summary>ログイン（1段目：ログインIDとパスワード）。成功したら認証アプリの確認コード（/Account/Mfa）へ進む</summary>
    public class LoginModel(UserService users) : PageModel
    {
        [BindProperty]
        public string LoginId { get; set; } = "";

        [BindProperty]
        public string Password { get; set; } = "";

        [BindProperty(SupportsGet = true)]
        public string? ReturnUrl { get; set; }

        public string? Error { get; set; }

        public void OnGet()
        {
            Error = TempData["Error"] as string;
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var (identity, error) = users.SignIn(LoginId, Password);
            if (identity == null)
            {
                Error = error;
                return Page();
            }

            await HttpContext.SignInAsync(UserService.MfaScheme, new ClaimsPrincipal(identity));
            return RedirectToPage("/Account/Mfa", new { ReturnUrl = Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null });
        }
    }
}
