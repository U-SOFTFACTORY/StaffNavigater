using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using QRCoder;
using StaffNavi.Services;

namespace StaffNavi.Pages.Account
{
    /// <summary>
    /// ログイン（2段目：認証アプリの確認コード）。
    /// 認証アプリを登録していない人には QR コードを出して登録してもらう（登録が終わるまでログインできない）。
    /// </summary>
    public class MfaModel(UserService users, LaborRepository repo) : PageModel
    {
        [BindProperty]
        public string Code { get; set; } = "";

        [BindProperty(SupportsGet = true)]
        public string? ReturnUrl { get; set; }

        public string? Error { get; private set; }

        /// <summary>認証アプリの登録の段階か</summary>
        public bool IsSetup { get; private set; }
        public string LoginId { get; private set; } = "";
        public string? QrSvg { get; private set; }
        public string? SecretText { get; private set; }

        public async Task<IActionResult> OnGetAsync()
        {
            var pending = await Pending();
            if (pending == null)
            {
                return RedirectToPage("/Account/Login");
            }
            Prepare(pending);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var pending = await Pending();
            if (pending == null)
            {
                TempData["Error"] = "時間が経ったため、もう一度ログインしてください。";
                return RedirectToPage("/Account/Login");
            }

            var result = users.CompleteMfa(pending, Code, CookieAuthenticationDefaults.AuthenticationScheme);
            if (result.Restart)
            {
                await HttpContext.SignOutAsync(UserService.MfaScheme);
                TempData["Error"] = result.Error;
                return RedirectToPage("/Account/Login");
            }
            if (result.Identity == null)
            {
                Error = result.Error;
                Code = "";
                Prepare(pending);
                return Page();
            }

            await HttpContext.SignOutAsync(UserService.MfaScheme);
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(result.Identity));
            repo.AddLog(result.Identity.Name ?? LoginId, "ログイン", "ログインしました");
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
        }

        private async Task<ClaimsPrincipal?> Pending()
        {
            var auth = await HttpContext.AuthenticateAsync(UserService.MfaScheme);
            return auth.Succeeded && auth.Principal.HasClaim(c => c.Type == UserService.MfaStateClaim) ? auth.Principal : null;
        }

        private void Prepare(ClaimsPrincipal pending)
        {
            LoginId = pending.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
            IsSetup = pending.FindFirstValue(UserService.MfaStateClaim) == "setup";
            if (IsSetup && pending.FindFirstValue(UserService.MfaSecretClaim) is { } secret)
            {
                using var generator = new QRCodeGenerator();
                using var data = generator.CreateQrCode(Totp.Uri(UserService.MfaIssuer, LoginId, secret), QRCodeGenerator.ECCLevel.M);
                QrSvg = new SvgQRCode(data).GetGraphic(5, "#000000", "#ffffff", true, SvgQRCode.SizingMode.ViewBoxAttribute);
                SecretText = Totp.Format(secret);
            }
        }
    }
}
