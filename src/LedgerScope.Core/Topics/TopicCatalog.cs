using LedgerScope.Core.Topics.Commercial;
using LedgerScope.Core.Topics.Industrial;

namespace LedgerScope.Core.Topics;

/// <summary>論点ツールの一覧（並び順がそのまま画面の順）</summary>
public static class TopicCatalog
{
    public static IReadOnlyList<Topic> All { get; } =
    [
        // ---- 商業簿記 2 級
        new CostOfSalesTopic(),
        new MerchandiseMethods(),
        new BankReconciliation(),
        new Notes(),
        new SecuritiesTrade(),
        new BondAccruedInterest(),
        new SecuritiesValuation(),
        new AmortizedCost(),
        new DepreciationTopic(),
        new AssetDisposal(),
        new Installment(),
        new Compression(),
        new Intangibles(),
        new CapitalExpenditure(),
        new ConstructionInProgressTopic(),
        new FireInsurance(),
        new Lease(),
        new Provisions(),
        new ForeignCurrency(),
        new PerformanceObligations(),
        new VariableConsideration(),
        new ServiceRevenueTopic(),
        new DeferredTax(),
        new TaxableIncome(),
        new StockIssuance(),
        new Dividends(),
        new Merger(),
        new BranchAccounting(),
        new Consolidation(),
        // ---- 1 級
        new DoubtfulAccounts(),
        new Impairment(),
        new AssetRetirement(),
        new RetirementBenefits(),
        new BondsTopic(),
        new TreasuryStockTopic(),
        new EquityMethod(),
        new ConstructionContract(),
        // ---- 工業簿記
        new MaterialCost(),
        new LaborCost(),
        new OverheadTopic(),
        new DepartmentAllocation(),
        new JobOrderCosting(),
        new ProcessCosting(),
        new GradeCosting(),
        new GroupCosting(),
        new StandardCosting(),
        new DirectCosting(),
    ];

    public static Topic? Find(string id) => All.FirstOrDefault(t => t.Id == id);
}
