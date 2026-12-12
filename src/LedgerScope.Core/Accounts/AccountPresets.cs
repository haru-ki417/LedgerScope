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
        /// <summary>株式会社（日商簿記 2 級の商業簿記と、1 級の主な論点の科目まで）</summary>
        Corporate,
        /// <summary>製造業（株式会社の科目に、工業簿記の材料・仕掛品・製品・賃金・製造間接費・原価差異を足したもの）</summary>
        Manufacturing,
    }

    public static string Label(this Kind k) => k switch
    {
        Kind.Commerce => "商品売買業（簿記 3 級の科目）",
        Kind.Clinic => "診療所（医業の科目）",
        Kind.Corporate => "株式会社（簿記 2 級・1 級の科目）",
        Kind.Manufacturing => "製造業（工業簿記の科目も）",
        _ => k.ToString(),
    };

    public static ChartOfAccounts Create(Kind kind) => kind switch
    {
        // 診療所では、在庫は商品ではなく医薬品・診療材料
        Kind.Clinic => new([.. Common().Select(a => a.Code == WellKnown.Inventory ? a with { Name = "医薬品・診療材料", Kana = "いやくひんしんりょうざいりょう" } : a), .. ClinicOnly()]),
        Kind.Corporate => new([.. CorporateBase(), .. Advanced()]),
        Kind.Manufacturing => new([.. CorporateBase(), .. Advanced(), .. Factory()]),
        _ => new([.. Common(), .. CommerceOnly()]),
    };

    /// <summary>
    /// すべての科目（2 級・1 級・工業簿記まで）。論点ツールの仕訳に、帳簿にない科目が出てきたとき、ここから足す。
    /// </summary>
    public static ChartOfAccounts Catalog { get; } = Create(Kind.Manufacturing);

    /// <summary>株式会社の基本の科目（差入保証金・長期貸付金は「投資その他の資産」に置く）</summary>
    private static IEnumerable<Account> CorporateBase() =>
        Common().Select(a => a.Code is "1570" or "1580" ? a with { Group = Investments } : a).Concat(CommerceOnly());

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

    /// <summary>2 級の商業簿記と、1 級の主な論点で使う科目</summary>
    private static IEnumerable<Account> Advanced() =>
    [
        // ---- 流動資産
        new(WellKnown.ContractAsset, "契約資産", Asset, CurrentAssets, Kana: "けいやくしさん"),
        new(WellKnown.DishonoredNotes, "不渡手形", Asset, CurrentAssets, Kana: "ふわたりてがた"),
        new(WellKnown.NonTradeNotesReceivable, "営業外受取手形", Asset, CurrentAssets, Kana: "えいぎょうがいうけとりてがた"),
        new(WellKnown.TradingSecurities, "売買目的有価証券", Asset, CurrentAssets, Kana: "ばいばいもくてきゆうかしょうけん"),
        new(WellKnown.Merchandise, "商品", Asset, CurrentAssets, Kana: "しょうひん"),
        new(WellKnown.PrepaidInterest, "前払利息", Asset, CurrentAssets, Kana: "まえばらいりそく"),
        new(WellKnown.Unsettled, "未決算", Asset, CurrentAssets, Kana: "みけっさん"),
        // ---- 有形固定資産
        new(WellKnown.Structures, "構築物", Asset, FixedAssets, Kana: "こうちくぶつ"),
        new(WellKnown.Machinery, "機械装置", Asset, FixedAssets, Kana: "きかいそうち"),
        new(WellKnown.LeaseAssets, "リース資産", Asset, FixedAssets, Kana: "りーすしさん"),
        new(WellKnown.ConstructionInProgress, "建設仮勘定", Asset, FixedAssets, Kana: "けんせつかりかんじょう"),
        new(WellKnown.AccumulatedDepreciationMachinery, "機械装置減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.Machinery, Kana: "きかいそうちげんかしょうきゃくるいけいがく"),
        new(WellKnown.AccumulatedDepreciationLease, "リース資産減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.LeaseAssets, Kana: "りーすしさんげんかしょうきゃくるいけいがく"),
        new(WellKnown.AccumulatedDepreciationStructures, "構築物減価償却累計額", Asset, FixedAssets, IsContra: true, ContraOf: WellKnown.Structures, Kana: "こうちくぶつげんかしょうきゃくるいけいがく"),
        // ---- 無形固定資産
        new(WellKnown.Goodwill, "のれん", Asset, IntangibleAssets, Kana: "のれん"),
        new(WellKnown.Software, "ソフトウェア", Asset, IntangibleAssets, Kana: "そふとうぇあ"),
        new(WellKnown.SoftwareInProgress, "ソフトウェア仮勘定", Asset, IntangibleAssets, Kana: "そふとうぇあかりかんじょう"),
        new(WellKnown.Patent, "特許権", Asset, IntangibleAssets, Kana: "とっきょけん"),
        // ---- 投資その他の資産
        new(WellKnown.HeldToMaturity, "満期保有目的債券", Asset, Investments, Kana: "まんきほゆうもくてきさいけん"),
        new(WellKnown.SubsidiaryStock, "子会社株式", Asset, Investments, Kana: "こがいしゃかぶしき"),
        new(WellKnown.AffiliateStock, "関連会社株式", Asset, Investments, Kana: "かんれんがいしゃかぶしき"),
        new(WellKnown.AvailableForSale, "その他有価証券", Asset, Investments, Kana: "そのたゆうかしょうけん"),
        new(WellKnown.LongTermPrepaid, "長期前払費用", Asset, Investments, Kana: "ちょうきまえばらいひよう"),
        new(WellKnown.DeferredTaxAsset, "繰延税金資産", Asset, Investments, Kana: "くりのべぜいきんしさん"),
        new(WellKnown.Branch, "支店", Asset, Investments, Kana: "してん"),

        // ---- 負債
        new(WellKnown.NonTradeNotesPayable, "営業外支払手形", Liability, CurrentLiabilities, Kana: "えいぎょうがいしはらいてがた"),
        new(WellKnown.ContractLiability, "契約負債", Liability, CurrentLiabilities, Kana: "けいやくふさい"),
        new(WellKnown.DividendsPayable, "未払配当金", Liability, CurrentLiabilities, Kana: "みばらいはいとうきん"),
        new(WellKnown.RefundLiability, "返金負債", Liability, CurrentLiabilities, Kana: "へんきんふさい"),
        new(WellKnown.WarrantyProvision, "商品保証引当金", Liability, CurrentLiabilities, Kana: "しょうひんほしょうひきあてきん"),
        new(WellKnown.BonusProvision, "賞与引当金", Liability, CurrentLiabilities, Kana: "しょうよひきあてきん"),
        new(WellKnown.RepairProvision, "修繕引当金", Liability, CurrentLiabilities, Kana: "しゅうぜんひきあてきん"),
        new(WellKnown.ConstructionLossProvision, "工事損失引当金", Liability, CurrentLiabilities, Kana: "こうじそんしつひきあてきん"),
        new(WellKnown.GuaranteeObligation, "保証債務", Liability, CurrentLiabilities, Kana: "ほしょうさいむ"),
        new(WellKnown.Bonds, "社債", Liability, LongTermLiabilities, Kana: "しゃさい"),
        new(WellKnown.LeaseObligation, "リース債務", Liability, LongTermLiabilities, Kana: "りーすさいむ"),
        new(WellKnown.RetirementBenefit, "退職給付引当金", Liability, LongTermLiabilities, Kana: "たいしょくきゅうふひきあてきん"),
        new(WellKnown.AssetRetirementObligation, "資産除去債務", Liability, LongTermLiabilities, Kana: "しさんじょきょさいむ"),
        new(WellKnown.DeferredTaxLiability, "繰延税金負債", Liability, LongTermLiabilities, Kana: "くりのべぜいきんふさい"),
        new(WellKnown.LongTermOtherPayable, "長期未払金", Liability, LongTermLiabilities, Kana: "ちょうきみばらいきん"),
        new(WellKnown.HeadOffice, "本店", Liability, LongTermLiabilities, Kana: "ほんてん"),

        // ---- 純資産
        new(WellKnown.CapitalReserve, "資本準備金", Equity, CapitalSurplus, Kana: "しほんじゅんびきん"),
        new(WellKnown.OtherCapitalSurplus, "その他資本剰余金", Equity, CapitalSurplus, Kana: "そのたしほんじょうよきん"),
        new(WellKnown.GeneralReserve, "別途積立金", Equity, RetainedEarnings, Kana: "べっとつみたてきん"),
        new(WellKnown.TreasuryStock, "自己株式", Equity, StatementGroup.TreasuryStock, IsContra: true, Kana: "じこかぶしき"),
        new(WellKnown.ValuationDifference, "その他有価証券評価差額金", Equity, ValuationDifferences, Kana: "そのたゆうかしょうけんひょうかさがくきん"),

        // ---- 収益
        new(WellKnown.ServiceRevenue, "役務収益", Revenue, StatementGroup.Sales, Kana: "えきむしゅうえき"),
        new(WellKnown.ConstructionRevenue, "工事収益", Revenue, StatementGroup.Sales, Kana: "こうじしゅうえき"),
        new(WellKnown.DividendIncome, "受取配当金", Revenue, NonOperatingIncome, Kana: "うけとりはいとうきん"),
        new(WellKnown.SecuritiesInterest, "有価証券利息", Revenue, NonOperatingIncome, Kana: "ゆうかしょうけんりそく"),
        new(WellKnown.GainOnSecurities, "有価証券売却益", Revenue, NonOperatingIncome, Kana: "ゆうかしょうけんばいきゃくえき"),
        new(WellKnown.SecuritiesValuationGain, "有価証券評価益", Revenue, NonOperatingIncome, Kana: "ゆうかしょうけんひょうかえき"),
        new(WellKnown.FxGain, "為替差益", Revenue, NonOperatingIncome, Kana: "かわせさえき"),
        new(WellKnown.GainOnBondRedemption, "社債償還益", Revenue, NonOperatingIncome, Kana: "しゃさいしょうかんえき"),
        new(WellKnown.WarrantyReversal, "商品保証引当金戻入", Revenue, NonOperatingIncome, Kana: "しょうひんほしょうひきあてきんもどしいれ"),
        new(WellKnown.GuaranteeReversal, "保証債務取崩益", Revenue, NonOperatingIncome, Kana: "ほしょうさいむとりくずしえき"),
        new(WellKnown.EquityMethodGain, "持分法による投資利益", Revenue, NonOperatingIncome, Kana: "もちぶんほうによるとうしりえき"),
        new(WellKnown.GainOnInvestmentSecurities, "投資有価証券売却益", Revenue, ExtraordinaryGains, Kana: "とうしゆうかしょうけんばいきゃくえき"),
        new(WellKnown.SubsidyGain, "国庫補助金受贈益", Revenue, ExtraordinaryGains, Kana: "こっこほじょきんじゅぞうえき"),
        new(WellKnown.InsuranceGain, "保険差益", Revenue, ExtraordinaryGains, Kana: "ほけんさえき"),
        new(WellKnown.NegativeGoodwill, "負ののれん発生益", Revenue, ExtraordinaryGains, Kana: "ふののれんはっせいえき"),

        // ---- 費用
        new(WellKnown.CostOfGoodsSold, "売上原価", Expense, CostOfSales, Kana: "うりあげげんか"),
        new(WellKnown.ServiceCost, "役務原価", Expense, CostOfSales, Kana: "えきむげんか"),
        new(WellKnown.ConstructionCost, "工事原価", Expense, CostOfSales, Kana: "こうじげんか"),
        new(WellKnown.InventoryValuationLoss, "商品評価損", Expense, CostOfSales, Kana: "しょうひんひょうかそん"),
        new(WellKnown.ConstructionLossProvisionExpense, "工事損失引当金繰入", Expense, CostOfSales, Kana: "こうじそんしつひきあてきんくりいれ"),
        new(WellKnown.InventoryShrinkage, "棚卸減耗損", Expense, SellingAndAdmin, Kana: "たなおろしげんもうそん"),
        new(WellKnown.WarrantyExpense, "商品保証引当金繰入", Expense, SellingAndAdmin, Kana: "しょうひんほしょうひきあてきんくりいれ"),
        new(WellKnown.BonusProvisionExpense, "賞与引当金繰入", Expense, SellingAndAdmin, Kana: "しょうよひきあてきんくりいれ"),
        new(WellKnown.RepairProvisionExpense, "修繕引当金繰入", Expense, SellingAndAdmin, Kana: "しゅうぜんひきあてきんくりいれ"),
        new(WellKnown.RetirementBenefitExpense, "退職給付費用", Expense, SellingAndAdmin, Kana: "たいしょくきゅうふひよう"),
        new(WellKnown.GoodwillAmortization, "のれん償却", Expense, SellingAndAdmin, Kana: "のれんしょうきゃく"),
        new(WellKnown.SoftwareAmortization, "ソフトウェア償却", Expense, SellingAndAdmin, Kana: "そふとうぇあしょうきゃく"),
        new(WellKnown.ResearchAndDevelopment, "研究開発費", Expense, SellingAndAdmin, Kana: "けんきゅうかいはつひ"),
        new(WellKnown.Bonus, "賞与", Expense, SellingAndAdmin, Kana: "しょうよ"),
        new(WellKnown.PatentAmortization, "特許権償却", Expense, SellingAndAdmin, Kana: "とっきょけんしょうきゃく"),
        new(WellKnown.LeaseExpense, "支払リース料", Expense, SellingAndAdmin, Kana: "しはらいりーすりょう"),
        new(WellKnown.LossOnNotesDiscount, "手形売却損", Expense, NonOperatingExpenses, Kana: "てがたばいきゃくそん"),
        new(WellKnown.LossOnSecurities, "有価証券売却損", Expense, NonOperatingExpenses, Kana: "ゆうかしょうけんばいきゃくそん"),
        new(WellKnown.SecuritiesValuationLoss, "有価証券評価損", Expense, NonOperatingExpenses, Kana: "ゆうかしょうけんひょうかそん"),
        new(WellKnown.FxLoss, "為替差損", Expense, NonOperatingExpenses, Kana: "かわせさそん"),
        new(WellKnown.LossOnElectronicReceivable, "電子記録債権売却損", Expense, NonOperatingExpenses, Kana: "でんしきろくさいけんばいきゃくそん"),
        new(WellKnown.BondInterest, "社債利息", Expense, NonOperatingExpenses, Kana: "しゃさいりそく"),
        new(WellKnown.LossOnBondRedemption, "社債償還損", Expense, NonOperatingExpenses, Kana: "しゃさいしょうかんそん"),
        new(WellKnown.BondIssuanceCost, "社債発行費", Expense, NonOperatingExpenses, Kana: "しゃさいはっこうひ"),
        new(WellKnown.StockIssuanceCost, "株式交付費", Expense, NonOperatingExpenses, Kana: "かぶしきこうふひ"),
        new(WellKnown.OrganizationCost, "創立費", Expense, NonOperatingExpenses, Kana: "そうりつひ"),
        new(WellKnown.EquityMethodLoss, "持分法による投資損失", Expense, NonOperatingExpenses, Kana: "もちぶんほうによるとうしそんしつ"),
        new(WellKnown.GuaranteeExpense, "保証債務費用", Expense, NonOperatingExpenses, Kana: "ほしょうさいむひよう"),
        new(WellKnown.FireLoss, "火災損失", Expense, ExtraordinaryLosses, Kana: "かさいそんしつ"),
        new(WellKnown.ImpairmentLoss, "減損損失", Expense, ExtraordinaryLosses, Kana: "げんそんそんしつ"),
        new(WellKnown.CompressionLoss, "固定資産圧縮損", Expense, ExtraordinaryLosses, Kana: "こていしさんあっしゅくそん"),
        new(WellKnown.LossOnInvestmentSecurities, "投資有価証券売却損", Expense, ExtraordinaryLosses, Kana: "とうしゆうかしょうけんばいきゃくそん"),
        new(WellKnown.InvestmentSecuritiesValuationLoss, "投資有価証券評価損", Expense, ExtraordinaryLosses, Kana: "とうしゆうかしょうけんひょうかそん"),
        new(WellKnown.DeferredTaxExpense, "法人税等調整額", Expense, IncomeTaxes, Kana: "ほうじんぜいとうちょうせいがく"),
    ];

    /// <summary>工業簿記の科目（材料・仕掛品・製品と、製造の勘定）</summary>
    private static IEnumerable<Account> Factory() =>
    [
        new(WellKnown.Materials, "材料", Asset, CurrentAssets, Kana: "ざいりょう"),
        new(WellKnown.WorkInProcess, "仕掛品", Asset, CurrentAssets, Kana: "しかかりひん"),
        new(WellKnown.FinishedGoods, "製品", Asset, CurrentAssets, Kana: "せいひん"),
        new(WellKnown.Wages, "賃金・給料", Expense, Manufacturing, Kana: "ちんぎんきゅうりょう"),
        new(WellKnown.Overhead, "製造間接費", Expense, Manufacturing, Kana: "せいぞうかんせつひ"),
        new(WellKnown.OutsourcedProcessing, "外注加工賃", Expense, Manufacturing, Kana: "がいちゅうかこうちん"),
        new(WellKnown.FactoryExpenses, "経費", Expense, Manufacturing, Kana: "けいひ"),
        new(WellKnown.MaterialPriceVariance, "材料消費価格差異", Expense, Manufacturing, Kana: "ざいりょうしょうひかかくさい"),
        new(WellKnown.WageRateVariance, "賃率差異", Expense, Manufacturing, Kana: "ちんりつさい"),
        new(WellKnown.OverheadVariance, "製造間接費配賦差異", Expense, Manufacturing, Kana: "せいぞうかんせつひはいふさい"),
        new(WellKnown.StandardCostVariance, "原価差異", Expense, Manufacturing, Kana: "げんかさい"),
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
