using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;
using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Reports;

/// <summary>表の 1 行（ラベルと金額。小計なら IsTotal）</summary>
public sealed record ReportLine(string Label, long Amount, int Indent = 1, bool IsTotal = false, bool IsHeading = false);

/// <summary>帳簿の残高を、期首（開始仕訳）と期末（決算整理後）で取る</summary>
internal static class Snapshot
{
    public static Dictionary<string, long> Opening(Book book)
    {
        var d = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var e in book.Entries.Where(e => book.EffectiveKind(e) == EntryKind.Opening))
            foreach (var l in e.Lines) d[l.AccountCode] = d.GetValueOrDefault(l.AccountCode) + (l.Side == Side.Debit ? l.Amount : -l.Amount);
        return d;
    }

    /// <summary>借方をプラスにした決算整理後の残高</summary>
    public static Dictionary<string, long> Closing(Book book) =>
        Balances.Collect(book, Stage.AfterAdjustment).ToDictionary(kv => kv.Key, kv => kv.Value.Net, StringComparer.Ordinal);

    public static long Signed(JournalLine l) => l.Side == Side.Debit ? l.Amount : -l.Amount;
}

/// <summary>
/// キャッシュ・フロー計算書。
/// 直接法: 現金預金が動いた仕訳ごとに、相手の科目で営業・投資・財務に分ける（相手が複数なら金額で按分）。
/// 間接法: 税引前当期純利益から、お金の出入りのない費用・収益と、運転資本の増減を調整する（営業活動の合計は直接法と一致させる）。
/// </summary>
public sealed class CashFlowStatement
{
    public enum Activity
    {
        Operating,
        Investing,
        Financing,
        /// <summary>減価償却費・評価損益など、それだけではお金が動かない科目（同じ仕訳のほかの科目に合わせる）</summary>
        Neutral,
    }

    public required IReadOnlyList<ReportLine> Operating { get; init; }
    public required IReadOnlyList<ReportLine> OperatingIndirect { get; init; }
    public required IReadOnlyList<ReportLine> Investing { get; init; }
    public required IReadOnlyList<ReportLine> Financing { get; init; }
    public required long OperatingTotal { get; init; }
    public required long InvestingTotal { get; init; }
    public required long FinancingTotal { get; init; }
    public required long CashAtStart { get; init; }
    public required long CashAtEnd { get; init; }

    public long NetChange => OperatingTotal + InvestingTotal + FinancingTotal;

    /// <summary>期首 + 増減 = 期末 になっているか</summary>
    public bool IsConsistent => CashAtStart + NetChange == CashAtEnd;

    public static readonly string[] CashAccounts = [Cash, CurrentDeposit, OrdinaryDeposit];

    private static readonly HashSet<string> NonCashExpense = new(StringComparer.Ordinal)
    {
        WellKnown.Depreciation, GoodwillAmortization, SoftwareAmortization, PatentAmortization, ImpairmentLoss, CompressionLoss,
    };

    private static readonly HashSet<string> InvestingGainLoss = new(StringComparer.Ordinal)
    {
        GainOnSaleOfFixedAssets, LossOnSaleOfFixedAssets, LossOnRetirement, GainOnSecurities, LossOnSecurities, SecuritiesValuationGain, SecuritiesValuationLoss,
        GainOnInvestmentSecurities, LossOnInvestmentSecurities, InvestmentSecuritiesValuationLoss, InsuranceGain, FireLoss, GainOnBondRedemption, LossOnBondRedemption, NegativeGoodwill, SubsidyGain,
    };

    private static readonly HashSet<string> Provisions = new(StringComparer.Ordinal)
    {
        Allowance, WarrantyProvision, BonusProvision, RepairProvision, ConstructionLossProvision, RetirementBenefit, GuaranteeObligation,
    };

    public static Activity Classify(Account a)
    {
        string c = a.Code;
        if (NonCashExpense.Contains(c) || InvestingGainLoss.Contains(c) || c is FxGain or FxLoss) return Activity.Neutral;
        if (c is ShortTermDebt or LongTermDebt or Bonds or LeaseObligation or Capital or CapitalReserve or OtherCapitalSurplus or WellKnown.TreasuryStock
            or DividendsPayable or RetainedEarnings or LegalReserve or GeneralReserve or StockIssuanceCost or BondIssuanceCost) return Activity.Financing;
        if (c is "1030" or "1290" or TradingSecurities or OtherPayable or LongTermOtherPayable or NonTradeNotesPayable or NonTradeNotesReceivable or Unsettled) return Activity.Investing;
        if (a.IsNonCurrentAsset && c is not DeferredTaxAsset and not LongTermPrepaid) return Activity.Investing;
        return Activity.Operating;
    }

    private static string OperatingLabel(string code, bool inflow) => code switch
    {
        InterestIncome or DividendIncome or SecuritiesInterest => "利息及び配当金の受取額",
        InterestExpense or BondInterest => "利息の支払額",
        IncomeTaxes or PrepaidIncomeTax or IncomeTaxPayable => "法人税等の支払額",
        "5100" or "5110" or "5120" or Bonus or BonusProvision or Deposits or Wages or RetirementBenefit or RetirementBenefitExpense => "人件費の支出",
        Purchases or CostOfGoodsSold or WellKnown.Inventory or Merchandise or Materials or AccountsPayable or NotesPayable or ElectronicPayable or AdvancePaid or "5020" => "原材料又は商品の仕入れによる支出",
        _ when inflow => "営業収入",
        _ => "その他の営業支出",
    };

    private static string InvestingLabel(Account a, bool inflow) => a.Code switch
    {
        "1030" => inflow ? "定期預金の払戻による収入" : "定期預金の預入による支出",
        "1290" or "1580" => inflow ? "貸付金の回収による収入" : "貸付けによる支出",
        TradingSecurities => inflow ? "有価証券の売却による収入" : "有価証券の取得による支出",
        _ when a.Group == StatementGroup.IntangibleAssets => inflow ? "無形固定資産の売却による収入" : "無形固定資産の取得による支出",
        _ when a.Group == StatementGroup.Investments => inflow ? "投資有価証券などの売却・回収による収入" : "投資有価証券などの取得による支出",
        _ => inflow ? "有形固定資産の売却による収入" : "有形固定資産の取得による支出",
    };

    private static string FinancingLabel(string code, bool inflow) => code switch
    {
        ShortTermDebt => inflow ? "短期借入れによる収入" : "短期借入金の返済による支出",
        LongTermDebt => inflow ? "長期借入れによる収入" : "長期借入金の返済による支出",
        Bonds or BondIssuanceCost => inflow ? "社債の発行による収入" : "社債の償還による支出",
        LeaseObligation => "リース債務の返済による支出",
        WellKnown.TreasuryStock => inflow ? "自己株式の処分による収入" : "自己株式の取得による支出",
        DividendsPayable or RetainedEarnings or LegalReserve or GeneralReserve => "配当金の支払額",
        _ when code is StockIssuanceCost => "株式交付費の支出",
        _ => inflow ? "株式の発行による収入" : "株式の発行に関する支出",
    };

    public static CashFlowStatement Build(Book book)
    {
        var acc = book.Accounts;
        var cash = new HashSet<string>(CashAccounts.Where(acc.Contains), StringComparer.Ordinal);
        var op = new Dictionary<string, long>(StringComparer.Ordinal);
        var inv = new Dictionary<string, long>(StringComparer.Ordinal);
        var fin = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var e in book.Entries)
        {
            var kind = book.EffectiveKind(e);
            if (kind is EntryKind.Opening or EntryKind.Closing) continue;
            long change = e.Lines.Where(l => cash.Contains(l.AccountCode)).Sum(Snapshot.Signed);
            if (change == 0) continue;
            var others = e.Lines.Where(l => !cash.Contains(l.AccountCode)).Select(l => (Line: l, Acc: acc.Get(l.AccountCode), Act: Classify(acc.Get(l.AccountCode)))).ToList();
            var main = others.Where(o => o.Act != Activity.Neutral).OrderByDescending(o => o.Line.Amount).FirstOrDefault();
            var fallback = main.Line is null ? Activity.Operating : main.Act;
            // 相手の科目ごとに、お金の動きを按分する（相手の行の符号を逆にした額。合計は change になる）
            foreach (var o in others)
            {
                long share = -Snapshot.Signed(o.Line);
                var act = o.Act == Activity.Neutral ? fallback : o.Act;
                var target = o.Act == Activity.Neutral ? main : o;
                if (target.Line is null) target = o;
                switch (act)
                {
                    case Activity.Investing:
                        Add(inv, InvestingLabel(target.Acc, change > 0), share);
                        break;
                    case Activity.Financing:
                        Add(fin, FinancingLabel(target.Acc.Code, change > 0), share);
                        break;
                    default:
                        Add(op, OperatingLabel(o.Act == Activity.Neutral ? (target.Acc.Code) : o.Acc.Code, change > 0), share);
                        break;
                }
            }
        }

        string[] opOrder = ["営業収入", "原材料又は商品の仕入れによる支出", "人件費の支出", "その他の営業支出"];
        string[] belowSubtotal = ["利息及び配当金の受取額", "利息の支払額", "法人税等の支払額"];
        var opLines = new List<ReportLine>();
        foreach (var k in opOrder) if (op.TryGetValue(k, out long v) && v != 0) opLines.Add(new(k, v));
        long subtotal = opOrder.Sum(k => op.GetValueOrDefault(k));
        opLines.Add(new("小計", subtotal, 1, true));
        foreach (var k in belowSubtotal) if (op.TryGetValue(k, out long v) && v != 0) opLines.Add(new(k, v));
        long opTotal = op.Values.Sum();

        // ---- 間接法
        var opening = Snapshot.Opening(book);
        var closing = Snapshot.Closing(book);
        long Change(string code) => closing.GetValueOrDefault(code) - opening.GetValueOrDefault(code); // 借方プラス
        long Pl(string code) => closing.GetValueOrDefault(code); // 収益・費用は期首が 0
        var pl = IncomeStatement.Build(book, Stage.AfterAdjustment);
        var ind = new List<ReportLine> { new("税引前当期純利益", pl.IncomeBeforeTaxes) };
        long running = pl.IncomeBeforeTaxes;
        void Ind(string label, long amount)
        {
            if (amount == 0) return;
            ind.Add(new(label, amount));
            running += amount;
        }
        Ind("減価償却費", Pl(WellKnown.Depreciation) + Pl(GoodwillAmortization) + Pl(SoftwareAmortization) + Pl(PatentAmortization));
        Ind("減損損失・圧縮損", Pl(ImpairmentLoss) + Pl(CompressionLoss));
        Ind("引当金の増減額", -Provisions.Where(acc.Contains).Sum(Change));
        Ind("受取利息及び受取配当金", Pl(InterestIncome) + Pl(DividendIncome) + Pl(SecuritiesInterest));
        Ind("支払利息", Pl(InterestExpense) + Pl(BondInterest));
        Ind("投資・財務活動の損益", InvestingGainLoss.Where(c => c != FxGain && c != FxLoss).Sum(Pl));
        Ind("売上債権の増減額", -TradeReceivables.Where(acc.Contains).Sum(Change));
        Ind("棚卸資産の増減額", -new[] { WellKnown.Inventory, Merchandise, Materials, WorkInProcess, FinishedGoods }.Where(acc.Contains).Sum(Change));
        Ind("仕入債務の増減額", -new[] { AccountsPayable, NotesPayable, ElectronicPayable }.Where(acc.Contains).Sum(Change));
        Ind("その他の資産・負債の増減額", subtotal - running);
        ind.Add(new("小計", subtotal, 1, true));
        foreach (var k in belowSubtotal) if (op.TryGetValue(k, out long v) && v != 0) ind.Add(new(k, v));

        static List<ReportLine> Lines(Dictionary<string, long> d) => [.. d.Where(kv => kv.Value != 0).Select(kv => new ReportLine(kv.Key, kv.Value))];
        long cashStart = cash.Sum(c => opening.GetValueOrDefault(c));
        long cashEnd = cash.Sum(c => closing.GetValueOrDefault(c));
        return new CashFlowStatement
        {
            Operating = opLines,
            OperatingIndirect = ind,
            Investing = Lines(inv),
            Financing = Lines(fin),
            OperatingTotal = opTotal,
            InvestingTotal = inv.Values.Sum(),
            FinancingTotal = fin.Values.Sum(),
            CashAtStart = cashStart,
            CashAtEnd = cashEnd,
        };
    }

    private static void Add(Dictionary<string, long> d, string key, long amount) => d[key] = d.GetValueOrDefault(key) + amount;
}

/// <summary>株主資本等変動計算書（純資産の科目ごとに、期首から期末までの動きを理由別に並べる）</summary>
public sealed class EquityChangesStatement
{
    public required IReadOnlyList<Account> Columns { get; init; }
    /// <summary>行（理由）と、列（科目）ごとの金額。金額は純資産を増やす向きがプラス（自己株式は減らす向きがマイナス）</summary>
    public required IReadOnlyList<(string Label, long[] Amounts, bool IsTotal)> Rows { get; init; }

    public static EquityChangesStatement Build(Book book)
    {
        var acc = book.Accounts;
        var cols = acc.Where(a => a.Category == AccountCategory.Equity && a.Group != StatementGroup.Closing).ToList();
        var opening = Snapshot.Opening(book);
        int Col(string code) => cols.FindIndex(a => a.Code == code);
        // 純資産を増やす向き = 貸方。自己株式（借方残）も同じ向きで、増えるとマイナスになる
        long[] start = [.. cols.Select(a => -opening.GetValueOrDefault(a.Code))];
        var rows = new List<(string Label, long[] Amounts)>();
        long[] Row(string label)
        {
            var r = rows.FirstOrDefault(x => x.Label == label);
            if (r.Amounts is not null) return r.Amounts;
            var a = new long[cols.Count];
            rows.Add((label, a));
            return a;
        }

        foreach (var e in book.Entries)
        {
            var kind = book.EffectiveKind(e);
            if (kind is EntryKind.Opening or EntryKind.Closing) continue;
            var eq = e.Lines.Where(l => Col(l.AccountCode) >= 0).ToList();
            if (eq.Count == 0) continue;
            bool treasury = eq.Any(l => l.AccountCode == WellKnown.TreasuryStock);
            bool dividend = e.Lines.Any(l => l.AccountCode == DividendsPayable) || eq.Any(l => l.Side == Side.Credit && l.AccountCode is LegalReserve or GeneralReserve);
            bool valuation = eq.All(l => acc.Get(l.AccountCode).Group == StatementGroup.ValuationDifferences);
            if (valuation)
            {
                foreach (var l in eq) Row("株主資本以外の項目の当期変動額（純額）")[Col(l.AccountCode)] -= Snapshot.Signed(l);
            }
            else if (treasury)
            {
                var ts = eq.First(l => l.AccountCode == WellKnown.TreasuryStock);
                string label = ts.Side == Side.Debit ? "自己株式の取得" : eq.Any(l => l.Side == Side.Debit) && !e.Lines.Any(l => CashFlowStatement.CashAccounts.Contains(l.AccountCode)) ? "自己株式の消却" : "自己株式の処分";
                foreach (var l in eq) Row(label)[Col(l.AccountCode)] -= Snapshot.Signed(l);
            }
            else if (dividend)
            {
                // 準備金・積立金の積立は別の行にし、残りを配当にする
                string? source = eq.Where(l => l.Side == Side.Debit).Select(l => l.AccountCode).FirstOrDefault();
                foreach (var l in eq.Where(l => l.Side == Side.Credit))
                {
                    string label = $"{acc.Get(l.AccountCode).Name}の積立";
                    Row(label)[Col(l.AccountCode)] += l.Amount;
                    if (source is not null) Row(label)[Col(source)] -= l.Amount;
                }
                long reserves = eq.Where(l => l.Side == Side.Credit).Sum(l => l.Amount);
                foreach (var l in eq.Where(l => l.Side == Side.Debit)) Row("剰余金の配当")[Col(l.AccountCode)] -= l.Amount - (l.AccountCode == source ? reserves : 0);
            }
            else if (eq.Any(l => l.AccountCode is WellKnown.Capital or CapitalReserve && l.Side == Side.Credit))
            {
                foreach (var l in eq) Row("新株の発行")[Col(l.AccountCode)] -= Snapshot.Signed(l);
            }
            else
            {
                foreach (var l in eq) Row("その他の変動")[Col(l.AccountCode)] -= Snapshot.Signed(l);
            }
        }
        long ni = IncomeStatement.Build(book, Stage.AfterAdjustment).NetIncome;
        int re = Col(RetainedEarnings);
        if (re >= 0 && ni != 0) Row("当期純利益")[re] += ni;

        var ordered = rows.OrderBy(r => r.Label switch
        {
            "新株の発行" => 0,
            "剰余金の配当" => 1,
            "当期純利益" => 9,
            "株主資本以外の項目の当期変動額（純額）" => 20,
            _ when r.Label.EndsWith("の積立", StringComparison.Ordinal) => 2,
            _ when r.Label.StartsWith("自己株式", StringComparison.Ordinal) => 10,
            _ => 15,
        }).ToList();
        long[] change = new long[cols.Count];
        foreach (var (_, a) in ordered) for (int i = 0; i < a.Length; i++) change[i] += a[i];
        long[] end = [.. start.Select((s, i) => s + change[i])];
        var result = new List<(string, long[], bool)> { ("当期首残高", start, false) };
        result.AddRange(ordered.Select(r => (r.Label, r.Amounts, false)));
        result.Add(("当期変動額合計", change, true));
        result.Add(("当期末残高", end, true));
        // 残高も動きもない列は出さない
        var keep = Enumerable.Range(0, cols.Count).Where(i => result.Any(r => r.Item2[i] != 0) || cols[i].Code is WellKnown.Capital or RetainedEarnings).ToList();
        return new EquityChangesStatement
        {
            Columns = [.. keep.Select(i => cols[i])],
            Rows = [.. result.Select(r => (r.Item1, keep.Select(i => r.Item2[i]).ToArray(), r.Item3))],
        };
    }
}

/// <summary>製造原価報告書（仕掛品勘定の動きから作る）と、製造間接費・売上原価の内訳</summary>
public sealed class ManufacturingCostReport
{
    public required IReadOnlyList<ReportLine> Lines { get; init; }
    public required IReadOnlyList<ReportLine> Overhead { get; init; }
    public required IReadOnlyList<ReportLine> CostOfSales { get; init; }
    public required long CostOfGoodsManufactured { get; init; }

    /// <summary>製造業の帳簿（仕掛品の勘定がある）か</summary>
    public static bool Applies(Book book) => book.Accounts.Contains(WorkInProcess) && book.Entries.Any(e => e.Touches(WorkInProcess));

    public static ManufacturingCostReport Build(Book book)
    {
        var opening = Snapshot.Opening(book);
        var closing = Snapshot.Closing(book);
        long direct = 0, labor = 0, expense = 0, overheadApplied = 0, otherIn = 0, toProduct = 0, otherOut = 0;
        long indMat = 0, indLabor = 0, indExp = 0;
        long productIn = 0, productToCogs = 0;
        foreach (var e in Balances.Entries(book, Stage.AfterAdjustment))
        {
            if (book.EffectiveKind(e) == EntryKind.Opening) continue;
            var wip = e.Lines.Where(l => l.AccountCode == WorkInProcess).Sum(Snapshot.Signed);
            var others = e.Lines.Where(l => l.AccountCode != WorkInProcess).ToList();
            if (wip != 0)
            {
                // 仕掛品が借方なら貸方の科目で、貸方なら借方の科目で、仕掛品の額を按分する
                var side = wip > 0 ? Side.Credit : Side.Debit;
                var counter = others.Where(l => l.Side == side).ToList();
                long pool = counter.Sum(l => l.Amount);
                long amount = Math.Abs(wip), used = 0;
                for (int i = 0; i < counter.Count; i++)
                {
                    var o = counter[i];
                    long share = i == counter.Count - 1 ? amount - used : (long)Math.Round((decimal)amount * o.Amount / pool, MidpointRounding.AwayFromZero);
                    used += share;
                    if (wip > 0)
                    {
                        switch (o.AccountCode)
                        {
                            case Materials: direct += share; break;
                            case Wages: labor += share; break;
                            case WellKnown.Overhead: overheadApplied += share; break;
                            case OutsourcedProcessing or FactoryExpenses: expense += share; break;
                            default: otherIn += share; break;
                        }
                    }
                    else if (o.AccountCode == FinishedGoods) toProduct += share;
                    else otherOut += share;
                }
            }
            var oh = e.Lines.Where(l => l.AccountCode == WellKnown.Overhead).Sum(Snapshot.Signed);
            if (oh > 0 && !e.Lines.Any(l => l.AccountCode == OverheadVariance))
            {
                // 製造間接費の借方（実際の発生額）を、貸方の科目で按分する
                var counter = e.Lines.Where(l => l.AccountCode != WellKnown.Overhead && l.Side == Side.Credit).ToList();
                long pool = counter.Sum(l => l.Amount), used = 0;
                for (int i = 0; i < counter.Count; i++)
                {
                    var o = counter[i];
                    long share = i == counter.Count - 1 ? oh - used : (long)Math.Round((decimal)oh * o.Amount / pool, MidpointRounding.AwayFromZero);
                    used += share;
                    if (o.AccountCode == Materials) indMat += share;
                    else if (o.AccountCode == Wages) indLabor += share;
                    else indExp += share;
                }
            }
            if (e.Lines.Any(l => l.AccountCode == FinishedGoods))
            {
                foreach (var l in e.Lines.Where(l => l.AccountCode == FinishedGoods))
                {
                    if (l.Side == Side.Debit) productIn += l.Amount;
                    else if (e.Lines.Any(x => x.AccountCode == CostOfGoodsSold && x.Side == Side.Debit)) productToCogs += l.Amount;
                }
            }
        }
        long wipStart = opening.GetValueOrDefault(WorkInProcess), wipEnd = closing.GetValueOrDefault(WorkInProcess);
        long total = direct + labor + expense + overheadApplied + otherIn;
        var lines = new List<ReportLine>
        {
            new("直接材料費", direct),
            new("直接労務費", labor),
            new("製造間接費（配賦額）", overheadApplied),
        };
        if (expense != 0) lines.Insert(2, new("直接経費", expense));
        if (otherIn != 0) lines.Add(new("その他（原価差異の戻しなど）", otherIn));
        lines.Add(new("当期総製造費用", total, 0, true));
        lines.Add(new("期首仕掛品棚卸高", wipStart));
        lines.Add(new("合計", total + wipStart, 0, true));
        lines.Add(new("期末仕掛品棚卸高", -wipEnd));
        if (otherOut != 0) lines.Add(new("他の勘定への振替（原価差異・仕損品など）", -otherOut));
        lines.Add(new("当期製品製造原価", toProduct, 0, true));

        long ohActual = indMat + indLabor + indExp;
        var overhead = new List<ReportLine>
        {
            new("間接材料費", indMat), new("間接労務費", indLabor), new("間接経費", indExp),
            new("実際発生額", ohActual, 0, true),
            new("予定配賦額", overheadApplied),
            new("製造間接費配賦差異（有利はプラス）", overheadApplied - ohActual, 0, true),
        };
        long fgStart = opening.GetValueOrDefault(FinishedGoods), fgEnd = closing.GetValueOrDefault(FinishedGoods);
        var cogs = new List<ReportLine>
        {
            new("期首製品棚卸高", fgStart), new("当期製品製造原価", productIn), new("合計", fgStart + productIn, 0, true),
            new("期末製品棚卸高", -fgEnd), new("製品の売上原価", fgStart + productIn - fgEnd, 0, true),
        };
        return new ManufacturingCostReport { Lines = lines, Overhead = overhead, CostOfSales = cogs, CostOfGoodsManufactured = toProduct };
    }
}
