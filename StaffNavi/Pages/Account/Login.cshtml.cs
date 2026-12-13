using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Security.Claims;
using StaffNavi.Services;

namespace StaffNavi.Pages.Account
{
    public class LoginModel(UserService users, LaborRepository repo) : PageModel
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
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var (identity, error) = users.SignIn(LoginId, Password, CookieAuthenticationDefaults.AuthenticationScheme);
            if (identity == null)
            {
                Error = error;
                return Page();
            }

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            repo.AddLog(identity.Name ?? LoginId, "ログイン", "ログインしました");

            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
        }
    }
}
