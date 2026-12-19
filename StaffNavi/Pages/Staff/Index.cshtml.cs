using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using StaffNavi.Models;
using StaffNavi.Services;

namespace StaffNavi.Pages.Staff
{
    /// <summary>
    /// スタッフ検索（上部の検索ボックスの結果）。スタッフ全データCSVを取り込んでいれば、タイムシートがなくても見つかる
    /// </summary>
    public class IndexModel(LaborService labor, LaborRepository repo) : PageModel
    {
        /// <summary>一度に表示する人数</summary>
        public const int MaxRows = 200;

        [BindProperty(SupportsGet = true)]
        public string? Q { get; set; }

        public List<StaffMember> Items { get; private set; } = [];
        public int Total { get; private set; }
        /// <summary>スタッフ番号 → 就業先。タイムシートを取り込んだスタッフだけ</summary>
        public Dictionary<string, HashSet<string>> Workplaces { get; private set; } = [];

        public void OnGet()
        {
            Workplaces = labor.GetStaffWorkplaces();
            var staff = repo.GetStaff();
            // スタッフ情報になくても、タイムシートにいる人は番号で探せるようにする
            var known = staff.Select(s => s.EmployeeNo).ToHashSet();
            staff.AddRange(Workplaces.Keys.Where(no => !known.Contains(no)).Select(no => new StaffMember { EmployeeNo = no, Name = "（スタッフ情報なし）" }));

            var site = (Q ?? "").Trim();
            var found = staff
                .Where(s => StaffSearch.Matches(s, Q) || Workplaces.GetValueOrDefault(s.EmployeeNo)?.Any(w => w.Contains(site)) == true)
                // 在職者を先に、スタッフ番号順
                .OrderBy(s => s.Retired).ThenBy(s => s.EmployeeNo.PadLeft(8, '0'))
                .ToList();
            Total = found.Count;
            Items = found.Take(MaxRows).ToList();
        }
    }
}
