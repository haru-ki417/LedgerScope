using System.Collections;

namespace LedgerScope.Core.Accounts;

/// <summary>勘定科目の一覧（科目表）。コードの順に並べて持つ。</summary>
public sealed class ChartOfAccounts : IReadOnlyList<Account>
{
    private readonly List<Account> _items;
    private readonly Dictionary<string, Account> _byCode;

    public ChartOfAccounts(IEnumerable<Account> accounts)
    {
        _items = [.. accounts.OrderBy(a => a.Code, StringComparer.Ordinal)];
        _byCode = new Dictionary<string, Account>(StringComparer.Ordinal);
        foreach (var a in _items)
        {
            if (!_byCode.TryAdd(a.Code, a)) throw new ArgumentException($"科目コード {a.Code} が重複しています。", nameof(accounts));
            if (!a.Group.Allows(a.Category)) throw new ArgumentException($"{a.Name}: {a.Category.Label()}の科目は「{a.Group.Label()}」に置けません。", nameof(accounts));
        }
        if (!_byCode.ContainsKey(WellKnown.IncomeSummary)) throw new ArgumentException("決算振替に使う「損益」勘定（9000）がありません。", nameof(accounts));
        if (!_byCode.ContainsKey(WellKnown.RetainedEarnings)) throw new ArgumentException("「繰越利益剰余金」（3200）がありません。", nameof(accounts));
    }

    public Account this[int index] => _items[index];
    public int Count => _items.Count;
    public IEnumerator<Account> GetEnumerator() => _items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public Account Get(string code) =>
        _byCode.TryGetValue(code, out var a) ? a : throw new KeyNotFoundException($"科目コード {code} がありません。");

    public bool TryGet(string code, out Account account) => _byCode.TryGetValue(code, out account!);

    public bool Contains(string code) => _byCode.ContainsKey(code);

    /// <summary>名前（または読み・コード）で探す。入力の補完に使う。</summary>
    public IEnumerable<Account> Search(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return _items.Where(a => a.IsActive);
        var t = text.Trim();
        return _items.Where(a => a.IsActive && (a.Name.Contains(t, StringComparison.Ordinal) || a.Code.StartsWith(t, StringComparison.Ordinal) || (a.Kana?.Contains(t, StringComparison.Ordinal) ?? false)))
            .OrderBy(a => a.Name.StartsWith(t, StringComparison.Ordinal) || (a.Kana?.StartsWith(t, StringComparison.Ordinal) ?? false) ? 0 : 1)
            .ThenBy(a => a.Code, StringComparer.Ordinal);
    }

    /// <summary>名前から科目を探す（CSV の取り込みや、ほかのアプリから仕訳を受け取るとき）</summary>
    public Account? FindByName(string name) => _items.FirstOrDefault(a => a.Name == name.Trim());

    /// <summary>科目を足した、新しい科目表を返す</summary>
    public ChartOfAccounts With(Account account)
    {
        if (Contains(account.Code)) throw new ArgumentException($"科目コード {account.Code} はもう使われています。", nameof(account));
        if (_items.Any(a => a.Name == account.Name)) throw new ArgumentException($"「{account.Name}」はもうあります。", nameof(account));
        return new ChartOfAccounts(_items.Append(account));
    }

    /// <summary>科目を置きかえた、新しい科目表を返す（名前・使用中かの変更）</summary>
    public ChartOfAccounts Replace(Account account)
    {
        var old = Get(account.Code);
        if (old.Category != account.Category) throw new ArgumentException("区分は変えられません（過去の仕訳の意味が変わってしまうため）。", nameof(account));
        return new ChartOfAccounts(_items.Select(a => a.Code == account.Code ? account : a));
    }

    /// <summary>次に使える科目コード（その区分の番台で、空いている番号）</summary>
    public string NextCode(AccountCategory category)
    {
        int start = category switch
        {
            AccountCategory.Asset => 1000,
            AccountCategory.Liability => 2000,
            AccountCategory.Equity => 3000,
            AccountCategory.Revenue => 4000,
            _ => 5000,
        };
        for (int c = start + 900; c < start + 1000; c++)
        {
            string code = c.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!Contains(code)) return code;
        }
        throw new InvalidOperationException("この区分の科目コードがいっぱいです。");
    }
}

/// <summary>決算や連携で、決まった役割を持つ科目のコード</summary>
public static class WellKnown
{
    public const string Cash = "1000";
    public const string CurrentDeposit = "1010";
    public const string OrdinaryDeposit = "1020";
    public const string AccountsReceivable = "1100";
    public const string NotesReceivable = "1110";
    public const string ElectronicReceivable = "1120";
    public const string Allowance = "1190";
    public const string Inventory = "1200";
    public const string Supplies = "1210";
    public const string PrepaidExpenses = "1300";
    public const string AccruedRevenue = "1310";
    public const string SuspensePaidTax = "1400";
    public const string ConsumptionTaxReceivable = "1410";
    public const string PrepaidIncomeTax = "1420";
    public const string CashOverShort = "1490";
    public const string Building = "1500";
    public const string Equipment = "1520";
    public const string MedicalEquipment = "1530";
    public const string Vehicle = "1540";
    public const string Land = "1560";
    public const string AccumulatedDepreciationBuilding = "1590";
    public const string AccumulatedDepreciationEquipment = "1591";
    public const string AccumulatedDepreciationMedical = "1592";
    public const string AccumulatedDepreciationVehicle = "1593";
    public const string AccountsPayable = "2000";
    public const string NotesPayable = "2010";
    public const string OtherPayable = "2050";
    public const string AccruedExpenses = "2100";
    public const string UnearnedRevenue = "2110";
    public const string SuspenseReceivedTax = "2200";
    public const string ConsumptionTaxPayable = "2210";
    public const string IncomeTaxPayable = "2220";
    public const string LongTermDebt = "2500";
    public const string Capital = "3000";
    public const string RetainedEarnings = "3200";
    public const string Sales = "4000";
    public const string OutpatientRevenue = "4010";
    public const string InpatientRevenue = "4020";
    public const string InterestIncome = "4500";
    public const string ReversalOfAllowance = "4510";
    public const string MiscellaneousGain = "4590";
    public const string Purchases = "5000";
    public const string Depreciation = "5400";
    public const string ProvisionForAllowance = "5410";
    public const string InterestExpense = "5600";
    public const string MiscellaneousLoss = "5690";
    public const string IncomeTaxes = "5900";
    public const string IncomeSummary = "9000";

    // ---- 2 級・1 級
    public const string ContractAsset = "1140";
    public const string DishonoredNotes = "1150";
    public const string NonTradeNotesReceivable = "1160";
    public const string TradingSecurities = "1196";
    public const string Merchandise = "1205";
    public const string PrepaidInterest = "1305";
    public const string Unsettled = "1430";
    public const string Structures = "1510";
    public const string Machinery = "1525";
    public const string LeaseAssets = "1550";
    public const string ConstructionInProgress = "1565";
    public const string AccumulatedDepreciationMachinery = "1594";
    public const string AccumulatedDepreciationLease = "1595";
    public const string AccumulatedDepreciationStructures = "1596";
    public const string Goodwill = "1600";
    public const string Software = "1610";
    public const string SoftwareInProgress = "1620";
    public const string Patent = "1630";
    public const string HeldToMaturity = "1650";
    public const string SubsidiaryStock = "1660";
    public const string AffiliateStock = "1665";
    public const string AvailableForSale = "1670";
    public const string LongTermPrepaid = "1680";
    public const string DeferredTaxAsset = "1690";
    public const string Branch = "1700";
    public const string ShortTermDebt = "2030";
    public const string AdvanceReceived = "2040";
    public const string AdvancePaid = "1250";
    public const string OtherReceivable = "1260";
    public const string Deposits = "2060";
    public const string ElectronicPayable = "2020";
    public const string NonTradeNotesPayable = "2015";
    public const string ContractLiability = "2025";
    public const string DividendsPayable = "2045";
    public const string RefundLiability = "2075";
    public const string WarrantyProvision = "2130";
    public const string BonusProvision = "2140";
    public const string RepairProvision = "2150";
    public const string ConstructionLossProvision = "2160";
    public const string GuaranteeObligation = "2170";
    public const string Bonds = "2510";
    public const string LeaseObligation = "2520";
    public const string RetirementBenefit = "2530";
    public const string AssetRetirementObligation = "2540";
    public const string DeferredTaxLiability = "2550";
    public const string LongTermOtherPayable = "2560";
    public const string HeadOffice = "2700";
    public const string CapitalReserve = "3010";
    public const string OtherCapitalSurplus = "3020";
    public const string LegalReserve = "3100";
    public const string GeneralReserve = "3150";
    public const string TreasuryStock = "3250";
    public const string ValuationDifference = "3300";
    public const string Commission = "4100";
    public const string ServiceRevenue = "4060";
    public const string ConstructionRevenue = "4070";
    public const string DividendIncome = "4110";
    public const string SecuritiesInterest = "4120";
    public const string GainOnSecurities = "4130";
    public const string SecuritiesValuationGain = "4140";
    public const string FxGain = "4150";
    public const string EquityMethodGain = "4160";
    public const string GainOnSaleOfFixedAssets = "4800";
    public const string GainOnInvestmentSecurities = "4810";
    public const string SubsidyGain = "4820";
    public const string InsuranceGain = "4830";
    public const string NegativeGoodwill = "4840";
    public const string CostOfGoodsSold = "5005";
    public const string ServiceCost = "5006";
    public const string ConstructionCost = "5007";
    public const string InventoryValuationLoss = "5008";
    public const string ConstructionLossProvisionExpense = "5009";
    public const string Salaries = "5100";
    public const string CommissionPaid = "5210";
    public const string Repairs = "5220";
    public const string BadDebtLoss = "5250";
    public const string InventoryShrinkage = "5260";
    public const string WarrantyExpense = "5270";
    public const string BonusProvisionExpense = "5280";
    public const string RepairProvisionExpense = "5290";
    public const string RetirementBenefitExpense = "5300";
    public const string GoodwillAmortization = "5310";
    public const string SoftwareAmortization = "5320";
    public const string ResearchAndDevelopment = "5330";
    public const string Bonus = "5340";
    public const string PatentAmortization = "5350";
    public const string LossOnNotesDiscount = "5610";
    public const string LossOnSecurities = "5620";
    public const string SecuritiesValuationLoss = "5630";
    public const string FxLoss = "5640";
    public const string LossOnElectronicReceivable = "5650";
    public const string BondInterest = "5660";
    public const string StockIssuanceCost = "5670";
    public const string OrganizationCost = "5675";
    public const string EquityMethodLoss = "5680";
    public const string GuaranteeExpense = "5685";
    public const string LossOnSaleOfFixedAssets = "5800";
    public const string LossOnRetirement = "5810";
    public const string FireLoss = "5820";
    public const string ImpairmentLoss = "5830";
    public const string CompressionLoss = "5840";
    public const string LossOnInvestmentSecurities = "5850";
    public const string InvestmentSecuritiesValuationLoss = "5860";
    public const string DeferredTaxExpense = "5910";
    public const string GainOnBondRedemption = "4170";
    public const string WarrantyReversal = "4545";
    public const string GuaranteeReversal = "4550";
    public const string LossOnBondRedemption = "5665";
    public const string BondIssuanceCost = "5668";
    public const string LeaseExpense = "5370";

    // ---- 工業簿記
    public const string Materials = "1220";
    public const string WorkInProcess = "1230";
    public const string FinishedGoods = "1240";
    public const string Wages = "6000";
    public const string Overhead = "6010";
    public const string OutsourcedProcessing = "6020";
    public const string FactoryExpenses = "6030";
    public const string MaterialPriceVariance = "6100";
    public const string WageRateVariance = "6110";
    public const string OverheadVariance = "6120";
    public const string StandardCostVariance = "6130";

    /// <summary>貸倒引当金を設定する相手（売上債権）</summary>
    public static readonly string[] TradeReceivables = [AccountsReceivable, NotesReceivable, ElectronicReceivable, "1130", ContractAsset];

    /// <summary>現金預金（資金繰りの表示に使う）</summary>
    public static readonly string[] CashAndDeposits = [Cash, CurrentDeposit, OrdinaryDeposit];
}
