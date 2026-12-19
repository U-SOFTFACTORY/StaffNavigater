namespace StaffNavi.Services
{
    /// <summary>
    /// マスタ一覧の1行。
    /// </summary>
    /// <param name="ScreenKey">画面（SnScreens のキー）</param>
    /// <param name="Name">マスタ・項目の名前</param>
    /// <param name="Who">入力する人</param>
    /// <param name="ByClient">先方に入力してもらうもの</param>
    /// <param name="Timing">更新の時期</param>
    public record MasterItem(string ScreenKey, string Name, string Who, bool ByClient, string Timing)
    {
        public SnScreen Screen => SnScreens.Get(ScreenKey);
    }

    /// <summary>
    /// すべてのマスタの一覧（入力する人・更新の時期）。先方に入力してもらうものを識別するための一覧。
    /// </summary>
    public static class MasterInventory
    {
        private const string Client = "ディーラウンド";
        private const string Us = "弊社（USF）";

        public static readonly MasterItem[] All =
        [
            new("Basic", "会社情報・派遣元情報", Client, true, "変更時"),
            new("Basic", "給与関連（時間外単価の掛率・時間外割増・端数処理）", Client, true, "変更時"),
            new("Basic", "保険料（社会保険料の徴収方法・端数処理）", Client, true, "変更時"),
            new("Basic", "単価（単価の初期値）", Client, true, "変更時"),
            new("Basic", "保険料（雇用保険料率）", Us, false, "毎年4月"),
            new("Basic", "税（所得税の計算方法・電算機計算の特例の税率）", Us + "／計算方法の選択はディーラウンド", true, "毎年1月"),
            new("Health", "健康保険料率（都道府県別）・標準報酬月額の等級表", Us, false, "毎年3月（4月分から）"),
            new("Care", "介護保険料率", Us, false, "毎年3月（4月分から）"),
            new("Pension", "厚生年金保険料率・等級表", Us, false, "法改正時"),
            new("PensionFund", "厚生年金基金の掛金", "ディーラウンド（基金に加入している場合のみ）", true, "基金の改定時"),
            new("IncomeTax", "源泉徴収税額表（月額表 甲欄・乙欄）", Us, false, "税制改正時（通常1月）"),
            new("Commute", "通勤手当の非課税限度額", Us, false, "税制改正時"),
            new("LeaveKind", "休暇区分（特休・休２〜休４の有給／無給）", Client, true, "変更時"),
            new("WorkCondition", "就業条件（就業時間帯・休憩・深夜時間帯・時間外／休日勤務）", Client, true, "変更時"),
            new("Client", "クライアント・就業先事業所（所在地）", Client, true, "随時"),
            new("Staff", "スタッフ（締日・支払日、社保・雇用保険の加入、税区分・住民税）", Client, true, "随時"),
            new("Order", "受注（就業先・就業時間）", Client, true, "随時"),
            new("Assign", "引当者（給与単価・割増）", Client, true, "随時"),
            new("Area", "エリア設定（都道府県 → 支部9エリア）", Client, true, "支部の変更時"),
            new("WorkLimit", "労働時間・36協定（総労働時間・時間外・特別条項の上限、起算月）", Client, true, "協定の更新時"),
            new("MinWage", "地域別最低賃金", Us, false, "毎年10月ごろ"),
            new("IndustryWage", "特定（産業別）最低賃金", Us + "／対象となる就業先の判定はディーラウンド", true, "毎年12月ごろ"),
            new("ChildSupport", "子ども・子育て支援金率", Us, false, "毎年3月（4月分から）"),
        ];
    }
}
