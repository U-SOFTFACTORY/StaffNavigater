using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Services;

namespace StaffNavi.Pages.Account
{
    /// <summary>パスワードを忘れたとき：ログインID（メールアドレス）と認証アプリの確認コードで、新しいパスワードを設定する</summary>
    public class ForgotModel(UserService users) : PageModel
    {
        [BindProperty] public string LoginId { get; set; } = "";
        [BindProperty] public string Code { get; set; } = "";
        [BindProperty] public string Next { get; set; } = "";
        [BindProperty] public string Confirm { get; set; } = "";

        public string? Error { get; private set; }

        public void OnGet()
        {
        }

        public IActionResult OnPost()
        {
            if (Next != Confirm)
            {
                Error = "新しいパスワード（確認）が一致しません。";
                return Page();
            }
            Error = users.ResetWithMfa(LoginId, Code, Next);
            if (Error != null)
            {
                Code = "";
                return Page();
            }
            TempData["Error"] = null;
            TempData["Message"] = "パスワードを変更しました。新しいパスワードでログインしてください。";
            return RedirectToPage("/Account/Login");
        }
    }
}
