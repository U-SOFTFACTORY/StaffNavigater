namespace StaffNavi.Services
{
    /// <summary>マスタの登録状況（2026/12/09 打合せ用）</summary>
    public enum MasterDataStatus
    {
        /// <summary>公表値などの正しい値を登録済み</summary>
        Registered,
        /// <summary>デモ用の仮の値（本番では先方の値に入れ替える）</summary>
        Provisional,
        /// <summary>未登録（画面例の値のみ、または空）</summary>
        Unregistered,
    }

    /// <summary>
    /// マスタ一覧の1行。
    /// </summary>
    /// <param name="ScreenKey">画面（SnScreens のキー）</param>
    /// <param name="Name">マスタ・項目の名前</param>
    /// <param name="Current">現在入っている値</param>
    /// <param name="Who">入力する人</param>
    /// <param name="ByClient">先方に入力してもらうもの</param>
    /// <param name="Timing">更新の時期</param>
    public record MasterItem(string ScreenKey, string Name, MasterDataStatus Status, string Current, string Who, bool ByClient, string Timing)
    {
        public SnScreen Screen => SnScreens.Get(ScreenKey);

        public string StatusLabel => Status switch
        {
            MasterDataStatus.Registered => "登録済",
            MasterDataStatus.Provisional => "仮の値（デモ用）",
            _ => "未登録",
        };

        public string StatusClass => Status switch
        {
            MasterDataStatus.Registered => "ok",
            MasterDataStatus.Provisional => "tmp",
            _ => "none",
        };
    }

    /// <summary>
    /// すべてのマスタの登録状況。先方に入力してもらうものを識別するための一覧。
    /// 「登録済」は公表値（厚生労働省・協会けんぽ・国税庁など、またはいただいた資料の値）。
    /// </summary>
    public static class MasterInventory
    {
        private const string Client = "ディーラウンド";
        private const string Us = "弊社（USF）";

        public static readonly MasterItem[] All =
        [
            new("Basic", "会社情報・派遣元情報", MasterDataStatus.Provisional, "見本の会社名・住所・担当者", Client, true, "変更時"),
            new("Basic", "給与関連（時間外単価の掛率・時間外割増・端数処理）", MasterDataStatus.Provisional, "デモの設定値（普通残・深夜・休出の掛率、1円未満の端数）", Client, true, "変更時"),
            new("Basic", "保険料（社会保険料の徴収方法・端数処理）", MasterDataStatus.Provisional, "デモの設定値（翌月徴収・50銭以下切捨て）", Client, true, "変更時"),
            new("Basic", "単価（単価の初期値）", MasterDataStatus.Provisional, "デモの設定値", Client, true, "変更時"),
            new("Basic", "保険料（雇用保険料率）", MasterDataStatus.Registered, "2024〜2026年度の料率（一般の事業）", Us, false, "毎年4月"),
            new("Basic", "税（所得税の計算方法・電算機計算の特例の税率）", MasterDataStatus.Unregistered, "マニュアルの画面例の値のみ", Us + "／計算方法の選択はディーラウンド", true, "毎年1月"),
            new("Health", "健康保険料率（都道府県別）・標準報酬月額の等級表", MasterDataStatus.Registered, "2024〜2026年度・47都道府県（協会けんぽ。いただいた社会保険料額算出表の値）", Us, false, "毎年3月（4月分から）"),
            new("Care", "介護保険料率", MasterDataStatus.Registered, "2024〜2026年度（全国一律）", Us, false, "毎年3月（4月分から）"),
            new("Pension", "厚生年金保険料率・等級表", MasterDataStatus.Registered, "18.3%・1〜32等級", Us, false, "法改正時"),
            new("PensionFund", "厚生年金基金の掛金", MasterDataStatus.Unregistered, "なし", "ディーラウンド（基金に加入している場合のみ）", true, "基金の改定時"),
            new("IncomeTax", "源泉徴収税額表（月額表 甲欄・乙欄）", MasterDataStatus.Unregistered, "マニュアルの画面例の一部（0〜105,000円）のみ", Us, false, "税制改正時（通常1月）"),
            new("Commute", "通勤手当の非課税限度額", MasterDataStatus.Registered, "2016/01/01・2025/04/01（令和7年度改正）の限度額", Us, false, "税制改正時"),
            new("LeaveKind", "休暇区分（特休・休２〜休４の有給／無給）", MasterDataStatus.Provisional, "特別休暇＝有給、休暇2〜4＝無給（デモの設定）", Client, true, "変更時"),
            new("WorkCondition", "就業条件（就業時間帯・休憩・深夜時間帯・時間外／休日勤務）", MasterDataStatus.Provisional, "SS日勤・夜勤・早番遅番の例", Client, true, "変更時"),
            new("Client", "クライアント・就業先事業所（所在地）", MasterDataStatus.Provisional, "架空のクライアント・SS", Client + "（件数が多いため入力方法は要相談）", true, "随時"),
            new("Staff", "スタッフ（締日・支払日、社保・雇用保険の加入、税区分・住民税）", MasterDataStatus.Provisional, "架空のスタッフ", Client + "（件数が多いため入力方法は要相談）", true, "随時"),
            new("Order", "受注（就業先・就業時間）", MasterDataStatus.Provisional, "架空の受注", Client + "（件数が多いため入力方法は要相談）", true, "随時"),
            new("Assign", "引当者（給与単価・割増）", MasterDataStatus.Provisional, "架空の引当・単価", Client + "（件数が多いため入力方法は要相談）", true, "随時"),
            new("Area", "エリア設定（都道府県 → 支部9エリア）", MasterDataStatus.Provisional, "宮崎県 → 鹿児島の1件のみ（打合せで伺った例）", Client, true, "支部の変更時"),
            new("MinWage", "地域別最低賃金", MasterDataStatus.Registered, "2024〜2026年度・47都道府県と発効日（厚生労働省の一覧）", Us, false, "毎年10月ごろ"),
            new("IndustryWage", "特定（産業別）最低賃金", MasterDataStatus.Unregistered, "なし", Us + "／対象となる就業先の判定はディーラウンド", true, "毎年12月ごろ"),
            new("ChildSupport", "子ども・子育て支援金率", MasterDataStatus.Registered, "2026年度 0.23%", Us, false, "毎年3月（4月分から）"),
        ];

        /// <summary>画面ごとの状況（いちばん悪い状況）</summary>
        public static MasterDataStatus StatusOf(string screenKey) =>
            All.Where(i => i.ScreenKey == screenKey).Select(i => i.Status).DefaultIfEmpty(MasterDataStatus.Registered).Max();
    }
}
