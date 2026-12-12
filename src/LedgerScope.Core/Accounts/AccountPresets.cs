using static LedgerScope.Core.Accounts.AccountCategory;
using static LedgerScope.Core.Accounts.StatementGroup;

namespace LedgerScope.Core.Accounts;

/// <summary>はじめから使える科目表</summary>
public static class AccountPresets
{
    public enum Kind
    {
        /// <summary>商品売買業（日商簿記 3 級の範囲の科目）</summary>
        Commerce,
        /// <summary>診療所（医業収益・医薬品費など、病院会計準則の考え方に近い科目を足したもの）</summary>
        Clinic,
    }

    public static string Label(this Kind k) => k switch
    {
        Kind.Commerce => "商品売買業（簿記 3 級の科目）",
        Kind.Clinic => "診療所（医業の科目）",
        _ => k.ToString(),
    };

    public static ChartOfAccounts Create(Kind kind) => kind == Kind.Clinic
        // 診療所では、在庫は商品ではなく医薬品・診療材料
        ? new([.. Common().Select(a => a.Code == WellKnown.Inventory ? a with { Name = "医薬品・診療材料", Kana = "いやくひんしんりょうざいりょう" } : a), .. ClinicOnly()])
        : new([.. Common(), .. CommerceOnly()]);

    /// <summary>どちらの業種でも使う科目</summary>
    private static IEnumerable<Account> Common() =>
    [
        // ---- 資産
        new(WellKnown.Cash, "現金", Asset, CurrentAssets, Kana: "げんきん"),
        new(WellKnown.CurrentDeposit, "当座預金", Asset, CurrentAssets, Kana: "とうざよきん"),
        new(WellKnown.OrdinaryDeposit, "普通預金", Asset, CurrentAssets, Kana: "ふつうよきん"),
        new("1030", "定期預金", Asset, CurrentAssets, Kana: "ていきよきん"),
        new(WellKnown.AccountsReceivable, "売掛金", Asset, CurrentAssets, Kana: "うりかけきん"),
        new(WellKnown.NotesReceivable, "受取手形", Asset, CurrentAssets, Kana: "うけとりてがた"),
        new(WellKnown.ElectronicReceivable, "電子記録債権", Asset, CurrentAssets, Kana: "でんしきろくさいけん"),
        new("1130", "クレジット売掛金", Asset, CurrentAssets, Kana: "くれじっとうりかけきん"),
        new(WellKnown.Allowance, "貸倒引当金", Asset, CurrentAssets, IsContra: true, Kana: "かしだおれひきあてきん"),
        new(WellKnown.Inventory, "繰越商品", Asset, CurrentAssets, Kana: "くりこししょうひん"),
        new(WellKnown.Supplies, "貯蔵品", Asset, CurrentAssets, Kana: "ちょぞうひん"),
        new("1250", "前払金", Asset, CurrentAssets, Kana: "まえばらいきん"),
        new("1260", "未収入金", Asset, CurrentAssets, Kana: "みしゅうにゅうきん"),
        new("1270", "立替金", Asset, CurrentAssets, Kana: "たてかえきん"),
        new("1280", "仮払金", Asset, CurrentAssets, Kana: "かりばらいきん"),
        new("1290", "短期貸付金", Asset, CurrentAssets, Kana: "たんきかしつけきん"),
        new(WellKnown.PrepaidExpenses, "前払費用", Asset, CurrentAssets, Kana: "まえばらいひよう"),
        new(WellKnown.AccruedRevenue, "未収収益", Asset, CurrentAssets, Kana: "みしゅうしゅうえき"),
        new(WellKnown.SuspensePaidTax, "仮払消費税", Asset, CurrentAssets, Kana: "かりばらいしょうひぜい"),
        new(WellKnown.ConsumptionTaxReceivable, "未収還付消費税", Asset, CurrentAssets, Kana: "みしゅうかんぷしょうひぜい"),
        new(WellKnown.PrepaidIncomeTax, "仮払法人税等", Asset, CurrentAssets, Kana: "かりばらいほうじんぜいとう"),
        new(WellKnown.CashOverShort, "現金過不足", Asset, CurrentAssets, Kana: "げんきんかぶそく"),
        new(WellKnown.Building, "建物", Asset, FixedAssets, Kana: "たてもの"),
        new(WellKnown.Equipment, "備品", Asset, FixedAssets, Kana: "びひん"),
        new(WellKnown.Vehicle, "車両運搬具", Asset, FixedAssets, Kana: "しゃりょううんぱんぐ"),
        new(WellKnown.Land, "土地", Asset, FixedAssets, Kana: "とち"),
        new("1570", "差入保証金", Asset, FixedAssets, Kana: "さしいれほしょうきん"),
        new("1580", "長期貸付金", Asset, FixedAssets, Kana: "ちょうきかしつけきん"),
        new(WellKnown.AccumulatedDepreciationBuilding, "建物減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.Building, Kana: "たてものげんかしょうきゃくるいけいがく"),
        new(WellKnown.AccumulatedDepreciationEquipment, "備品減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.Equipment, Kana: "びひんげんかしょうきゃくるいけいがく"),
        new(WellKnown.AccumulatedDepreciationVehicle, "車両運搬具減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.Vehicle, Kana: "しゃりょううんぱんぐげんかしょうきゃくるいけいがく"),

        // ---- 負債
        new(WellKnown.AccountsPayable, "買掛金", Liability, CurrentLiabilities, Kana: "かいかけきん"),
        new(WellKnown.NotesPayable, "支払手形", Liability, CurrentLiabilities, Kana: "しはらいてがた"),
        new("2020", "電子記録債務", Liability, CurrentLiabilities, Kana: "でんしきろくさいむ"),
        new("2030", "短期借入金", Liability, CurrentLiabilities, Kana: "たんきかりいれきん"),
        new("2040", "前受金", Liability, CurrentLiabilities, Kana: "まえうけきん"),
        new(WellKnown.OtherPayable, "未払金", Liability, CurrentLiabilities, Kana: "みばらいきん"),
        new("2060", "預り金", Liability, CurrentLiabilities, Kana: "あずかりきん"),
        new("2070", "仮受金", Liability, CurrentLiabilities, Kana: "かりうけきん"),
        new(WellKnown.AccruedExpenses, "未払費用", Liability, CurrentLiabilities, Kana: "みばらいひよう"),
        new(WellKnown.UnearnedRevenue, "前受収益", Liability, CurrentLiabilities, Kana: "まえうけしゅうえき"),
        new(WellKnown.SuspenseReceivedTax, "仮受消費税", Liability, CurrentLiabilities, Kana: "かりうけしょうひぜい"),
        new(WellKnown.ConsumptionTaxPayable, "未払消費税", Liability, CurrentLiabilities, Kana: "みばらいしょうひぜい"),
        new(WellKnown.IncomeTaxPayable, "未払法人税等", Liability, CurrentLiabilities, Kana: "みばらいほうじんぜいとう"),
        new(WellKnown.LongTermDebt, "長期借入金", Liability, LongTermLiabilities, Kana: "ちょうきかりいれきん"),

        // ---- 純資産
        new(WellKnown.Capital, "資本金", Equity, StatementGroup.Capital, Kana: "しほんきん"),
        new("3100", "利益準備金", Equity, RetainedEarnings, Kana: "りえきじゅんびきん"),
        new(WellKnown.RetainedEarnings, "繰越利益剰余金", Equity, RetainedEarnings, Kana: "くりこしりえきじょうよきん"),

        // ---- 収益（共通）
        new(WellKnown.InterestIncome, "受取利息", Revenue, NonOperatingIncome, Kana: "うけとりりそく"),
        new(WellKnown.ReversalOfAllowance, "貸倒引当金戻入", Revenue, NonOperatingIncome, Kana: "かしだおれひきあてきんもどしいれ"),
        new("4520", "償却債権取立益", Revenue, NonOperatingIncome, Kana: "しょうきゃくさいけんとりたてえき"),
        new("4530", "受取家賃", Revenue, NonOperatingIncome, Kana: "うけとりやちん"),
        new(WellKnown.MiscellaneousGain, "雑益", Revenue, NonOperatingIncome, Kana: "ざつえき"),
        new("4800", "固定資産売却益", Revenue, ExtraordinaryGains, Kana: "こていしさんばいきゃくえき"),

        // ---- 費用（共通）
        new("5100", "給料", Expense, SellingAndAdmin, Kana: "きゅうりょう"),
        new("5110", "法定福利費", Expense, SellingAndAdmin, Kana: "ほうていふくりひ"),
        new("5120", "福利厚生費", Expense, SellingAndAdmin, Kana: "ふくりこうせいひ"),
        new("5130", "旅費交通費", Expense, SellingAndAdmin, Kana: "りょひこうつうひ"),
        new("5140", "通信費", Expense, SellingAndAdmin, Kana: "つうしんひ"),
        new("5150", "水道光熱費", Expense, SellingAndAdmin, Kana: "すいどうこうねつひ"),
        new("5160", "消耗品費", Expense, SellingAndAdmin, Kana: "しょうもうひんひ"),
        new("5170", "支払家賃", Expense, SellingAndAdmin, Kana: "しはらいやちん"),
        new("5180", "支払地代", Expense, SellingAndAdmin, Kana: "しはらいちだい"),
        new("5190", "保険料", Expense, SellingAndAdmin, Kana: "ほけんりょう"),
        new("5200", "租税公課", Expense, SellingAndAdmin, Kana: "そぜいこうか"),
        new("5210", "支払手数料", Expense, SellingAndAdmin, Kana: "しはらいてすうりょう"),
        new("5220", "修繕費", Expense, SellingAndAdmin, Kana: "しゅうぜんひ"),
        new("5230", "広告宣伝費", Expense, SellingAndAdmin, Kana: "こうこくせんでんひ"),
        new("5240", "雑費", Expense, SellingAndAdmin, Kana: "ざっぴ"),
        new("5250", "貸倒損失", Expense, SellingAndAdmin, Kana: "かしだおれそんしつ"),
        new(WellKnown.Depreciation, "減価償却費", Expense, SellingAndAdmin, Kana: "げんかしょうきゃくひ"),
        new(WellKnown.ProvisionForAllowance, "貸倒引当金繰入", Expense, SellingAndAdmin, Kana: "かしだおれひきあてきんくりいれ"),
        new(WellKnown.InterestExpense, "支払利息", Expense, NonOperatingExpenses, Kana: "しはらいりそく"),
        new(WellKnown.MiscellaneousLoss, "雑損", Expense, NonOperatingExpenses, Kana: "ざっそん"),
        new("5800", "固定資産売却損", Expense, ExtraordinaryLosses, Kana: "こていしさんばいきゃくそん"),
        new("5810", "固定資産除却損", Expense, ExtraordinaryLosses, Kana: "こていしさんじょきゃくそん"),
        new(WellKnown.IncomeTaxes, "法人税、住民税及び事業税", Expense, IncomeTaxes, Kana: "ほうじんぜいとう"),

        // ---- 決算用
        new(WellKnown.IncomeSummary, "損益", Equity, StatementGroup.Closing, Kana: "そんえき"),
    ];

    /// <summary>商品売買業の科目</summary>
    private static IEnumerable<Account> CommerceOnly() =>
    [
        new(WellKnown.Sales, "売上", Revenue, StatementGroup.Sales, Kana: "うりあげ"),
        new("4100", "受取手数料", Revenue, NonOperatingIncome, Kana: "うけとりてすうりょう"),
        new(WellKnown.Purchases, "仕入", Expense, CostOfSales, Kana: "しいれ"),
        new("5010", "発送費", Expense, SellingAndAdmin, Kana: "はっそうひ"),
    ];

    /// <summary>診療所の科目（医業収益・医業費用）</summary>
    private static IEnumerable<Account> ClinicOnly() =>
    [
        new(WellKnown.MedicalEquipment, "医療用器械備品", Asset, FixedAssets, Kana: "いりょうようきかいびひん"),
        new(WellKnown.AccumulatedDepreciationMedical, "医療用器械備品減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.MedicalEquipment, Kana: "いりょうようきかいびひんげんかしょうきゃくるいけいがく"),
        new(WellKnown.OutpatientRevenue, "外来診療収益", Revenue, StatementGroup.Sales, Kana: "がいらいしんりょうしゅうえき"),
        new(WellKnown.InpatientRevenue, "入院診療収益", Revenue, StatementGroup.Sales, Kana: "にゅういんしんりょうしゅうえき"),
        new("4030", "保健予防活動収益", Revenue, StatementGroup.Sales, Kana: "ほけんよぼうかつどうしゅうえき"),
        new("4040", "その他の医業収益", Revenue, StatementGroup.Sales, Kana: "そのたのいぎょうしゅうえき"),
        new("4050", "保険等査定減", Revenue, StatementGroup.Sales, IsContra: true, Kana: "ほけんとうさていげん"),
        new("4600", "補助金収益", Revenue, NonOperatingIncome, Kana: "ほじょきんしゅうえき"),
        new(WellKnown.Purchases, "医薬品費", Expense, CostOfSales, Kana: "いやくひんひ"),
        new("5020", "診療材料費", Expense, CostOfSales, Kana: "しんりょうざいりょうひ"),
        new("5030", "検査委託費", Expense, SellingAndAdmin, Kana: "けんさいたくひ"),
        new("5040", "医療機器保守料", Expense, SellingAndAdmin, Kana: "いりょうききほしゅりょう"),
        new("5050", "研究研修費", Expense, SellingAndAdmin, Kana: "けんきゅうけんしゅうひ"),
    ];
}
