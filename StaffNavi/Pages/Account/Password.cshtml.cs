using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Services;

namespace StaffNavi.Pages.Account
{
    /// <summary>本人のパスワード変更（ユーザー管理画面で発行したユーザーだけ。管理者は設定ファイルで変える）</summary>
    public class PasswordModel(UserService users) : PageModel
    {
        [BindProperty] public string Current { get; set; } = "";
        [BindProperty] public string Next { get; set; } = "";
        [BindProperty] public string Confirm { get; set; } = "";

        public string? Error { get; private set; }

        public bool IsAdmin => User.HasClaim(UserService.AdminClaim, "1");

        public void OnGet()
        {
        }

        public IActionResult OnPost()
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
            TempData["Message"] = "パスワードを変更しました。次回から新しいパスワードでログインしてください。";
            return RedirectToPage("/Index");
        }
    }
}
