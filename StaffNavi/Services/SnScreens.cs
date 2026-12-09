namespace StaffNavi.Services
{
    /// <summary>マスタ画面の区分</summary>
    public enum SnScreenGroup
    {
        /// <summary>スタッフナビゲーターと同じ画面で作成する</summary>
        Same,
        /// <summary>スタッフナビゲーターに画面がないもの（本システムのオリジナル画面）</summary>
        Original,
    }

    /// <summary>
    /// マスタ画面の一覧（2026/12/09 打合せ用の画面イメージ）。
    /// スタッフナビゲーター（SN）と同じ配置・項目名で作る画面と、SNにないオリジナルの画面。
    /// </summary>
    /// <param name="Key">ページ名（/SnMasters/{Key}）</param>
    /// <param name="Title">画面名（SNの画面タイトル）</param>
    /// <param name="Menu">SNのメニュー位置</param>
    /// <param name="ManualPage">SNマニュアルのページ（Version 5.19）</param>
    /// <param name="Uses">タイムシート取込時の計算での使い道</param>
    public record SnScreen(string Key, string Title, SnScreenGroup Group, string Category, string Menu, string ManualPage, string[] Uses)
    {
        public string Url => Key == "MinWage" ? "/Masters/Index?tab=minwage" : $"/SnMasters/{Key}";
    }

    public static class SnScreens
    {
        public static readonly SnScreen[] All =
        [
            new("Basic", "基本マスタ登録", SnScreenGroup.Same, "自社の設定", "マスタ管理｜基本マスタ登録", "P43〜63（給与関連P48・税P52・保険料P53・単価P55）",
                ["時間外単価の掛率（普通残・深夜・深夜残・休出・有給時）→ 割増単価", "給与単価計算時端数 → 割増単価の1円未満", "時間外割増（45h〜60h・60h〜）→ 月60時間超の上乗せ", "給与計算端数・控除計算端数 → 賃金・欠勤控除の1円未満", "雇用保険料率・端数 → 雇用保険料", "社会保険料の徴収方法（翌月／当月徴収）→ 控除する月", "所得税計算（税額表／電算機）→ 所得税"]),
            new("Health", "健康保険マスタ", SnScreenGroup.Same, "社会保険・所得税", "マスタ管理｜社会保険・所得税マスタ参照", "P117〜118",
                ["都道府県別の料率（被保険者・事業主）× 標準報酬月額 → 健康保険料"]),
            new("Care", "介護保険マスタ", SnScreenGroup.Same, "社会保険・所得税", "マスタ管理｜社会保険・所得税マスタ参照", "P119",
                ["40〜64歳の人の「健康保険料（介護含）」の料率 → 健康保険料＋介護保険料"]),
            new("Pension", "厚生年金マスタ", SnScreenGroup.Same, "社会保険・所得税", "マスタ管理｜社会保険・所得税マスタ参照", "P121",
                ["等級ごとの標準報酬月額・保険料 → 厚生年金保険料"]),
            new("PensionFund", "厚生年金基金マスタ", SnScreenGroup.Same, "社会保険・所得税", "マスタ管理｜社会保険・所得税マスタ参照", "P123",
                ["基金加入者の厚生年金基金掛金（基金がなければ未使用）"]),
            new("IncomeTax", "所得税マスタ", SnScreenGroup.Same, "社会保険・所得税", "マスタ管理｜社会保険・所得税マスタ参照", "P127",
                ["源泉徴収税額表（月額表）の甲欄（扶養人数別）・乙欄 → 所得税"]),
            new("Commute", "通勤手当非課税額マスタ", SnScreenGroup.Same, "社会保険・所得税", "マスタ管理｜社会保険・所得税マスタ参照", "P128",
                ["交通費のうち非課税の上限 → 課税対象額（所得税）"]),
            new("LeaveKind", "休暇区分マスタ登録", SnScreenGroup.Same, "勤怠", "マスタ管理｜休暇区分マスタ登録", "P73",
                ["タイムシートの休暇区分（特休・休２〜休４）が有給か無給か → 賃金"]),
            new("WorkCondition", "就業条件マスタ", SnScreenGroup.Same, "勤怠", "マスタ管理｜就業条件マスタ", "P106〜111",
                ["就業時間帯・休憩・深夜時間帯 → 受注の就業時間の初期値", "時間外勤務・休日勤務 → 36協定の上限（時間外のチェック）"]),
            new("Client", "クライアントマスタ登録", SnScreenGroup.Same, "クライアント・スタッフ・受注", "クライアント管理｜クライアントマスタ登録", "P153〜172（就業先事業所P165）",
                ["就業先事業所の所在地 → 最低賃金の都道府県"]),
            new("Staff", "スタッフ登録", SnScreenGroup.Same, "クライアント・スタッフ・受注", "スタッフ管理｜スタッフ登録", "P194〜（給与P201・保険P206・税P237）",
                ["給与タブ：締日・支払日 → 支給月", "保険タブ：加入状況・取得日・喪失日・等級 → 社会保険料・雇用保険料", "税タブ：税区分（甲欄・乙欄）・住民税 → 所得税・住民税", "生年月日 → 介護保険（40〜64歳）"]),
            new("Order", "受注データ登録", SnScreenGroup.Same, "クライアント・スタッフ・受注", "受注管理｜受注データ登録", "P419〜446",
                ["就業先 → 最低賃金の都道府県", "就業時間（シフト）→ 所定労働時間・残業の判定", "単価 → 引当者の単価の初期値"]),
            new("Assign", "引当者登録", SnScreenGroup.Same, "クライアント・スタッフ・受注", "受注管理｜受注データ登録｜引当者", "P447〜472（割増賃金P469）",
                ["給与単価（基本・普通残・深夜・深夜残・休出）→ 賃金", "割増自動計算・割増例外・1日の所定労働時間 → 割増基礎単価", "有給手当 → 有給の賃金"]),

            new("Area", "エリア設定マスタ", SnScreenGroup.Original, "エリア", "（本システム）マスタ管理｜エリア設定", "SNにない（ディーラウンドの支部9エリアでの計算。12/9打合せの要望）",
                ["都道府県 → エリア（支部）の都道府県に読み替え → 健康保険の料率", "最低賃金をスタッフの支部で判定する設定のとき → 地域別最低賃金"]),
            new("MinWage", "地域別最低賃金マスタ", SnScreenGroup.Original, "最低賃金", "（本システム）マスタ管理｜最低賃金", "SNは労使協定の計算用に内部で保持（画面なし・P150）",
                ["就業先の都道府県・勤務日の最低賃金 → 単価が下回っていないかの確認"]),
            new("IndustryWage", "特定（産業別）最低賃金マスタ", SnScreenGroup.Original, "最低賃金", "（本システム）マスタ管理｜最低賃金", "SNは労使協定の計算用に内部で保持（画面なし・P150）",
                ["該当する産業の就業先は、地域別より高い特定最低賃金で確認"]),
            new("ChildSupport", "子ども・子育て支援金マスタ", SnScreenGroup.Original, "社会保険", "（本システム）マスタ管理｜社会保険", "SNマニュアル（2026/8版）に記載なし",
                ["支援金率 × 標準報酬月額 → 子ども・子育て支援金（2026年4月分から）"]),
        ];

        public static SnScreen Get(string key) => All.First(s => s.Key == key);
    }
}
