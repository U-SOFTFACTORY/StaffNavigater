namespace StaffNavi.Services
{
    /// <summary>賃金台帳の期間（支給月で12か月。開始月は設定または画面で指定する）</summary>
    public readonly record struct LedgerPeriod(int Year, int StartMonth)
    {
        public DateOnly First => new(Year, StartMonth, 1);
        public DateOnly Last => First.AddMonths(11);

        /// <summary>「2026年1月～2026年12月」</summary>
        public string Label => $"{First:yyyy年M月}～{Last:yyyy年M月}";

        /// <summary>操作ログ・出力名に使う短い表記（1月開始は「2026年」）</summary>
        public string ShortLabel => StartMonth == 1 ? $"{Year}年" : Label;

        /// <summary>ファイル名に使う表記（1月開始は「2026」、それ以外は「202511-202610」）</summary>
        public string FileLabel => StartMonth == 1 ? $"{Year}" : $"{First:yyyyMM}-{Last:yyyyMM}";

        /// <summary>列（0～11）の支給月</summary>
        public int MonthAt(int index) => First.AddMonths(index).Month;

        /// <summary>画面で指定された開始月。未指定・範囲外は設定の値</summary>
        public static int ResolveStart(int? start, int defaultStart) => start is >= 1 and <= 12 ? start.Value : defaultStart is >= 1 and <= 12 ? defaultStart : 1;

        /// <summary>指定した支給月を含む期間の開始年</summary>
        public static int YearOf(DateOnly month, int startMonth) => month.Month >= startMonth ? month.Year : month.Year - 1;

        /// <summary>初期表示の期間（今日を含む期間。データがなければ、それより前の最新の期間）</summary>
        public static int DefaultYear(List<int> years, int startMonth)
        {
            var current = YearOf(DateOnly.FromDateTime(Clock.Now.DateTime), startMonth);
            return years.FirstOrDefault(y => y <= current, years.Count > 0 ? years[0] : current);
        }
    }
}
