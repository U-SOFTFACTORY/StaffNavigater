using System.Text;
using StaffNavi.Models;

namespace StaffNavi.Services
{
    /// <summary>スタッフの検索条件の照合（検索画面・勤務表・賃金台帳で共通）</summary>
    public static class StaffSearch
    {
        /// <summary>空白を除き、全角英数字・半角カナの違いをなくす</summary>
        public static string Normalize(string? text) =>
            (text ?? "").Normalize(NormalizationForm.FormKC).Replace(" ", "").ToUpperInvariant();

        /// <summary>
        /// 氏名・カナ・スタッフ番号のどれかに含まれるか。
        /// スタッフナビゲーターの8桁表示（例：01000026）でも、先頭の0を除いて照合する
        /// </summary>
        public static bool Matches(StaffMember staff, string? query)
        {
            var key = Normalize(query);
            if (key == "")
            {
                return true;
            }
            return Normalize(staff.Name).Contains(key) || Normalize(staff.Kana).Contains(key) || MatchesNo(staff.EmployeeNo, key);
        }

        private static bool MatchesNo(string employeeNo, string key) =>
            employeeNo.Contains(key) || (key.Length == 8 && key.All(char.IsAsciiDigit) && employeeNo.TrimStart('0') == key.TrimStart('0'));
    }
}
