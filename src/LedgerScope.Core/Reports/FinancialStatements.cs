using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;

namespace LedgerScope.Core.Reports;

/// <summary>財務諸表の 1 行。Amount はその区分で足す向きの金額（評価勘定は差し引くのでマイナス）。</summary>
/// <param name="Label">表示する名前</param>
/// <param name="Amount">金額</param>
/// <param name="Code">科目コード（小計の行は null）</param>
/// <param name="Indent">字下げ（0: 区分の見出し・小計、1: 科目、2: 差し引く科目）</param>
/// <param name="IsSubtotal">小計・利益の行か</param>
public sealed record StatementLine(string Label, long Amount, string? Code = null, int Indent = 1, bool IsSubtotal = false);

/// <summary>財務諸表の区分（流動資産、販売費及び一般管理費 など）</summary>
public sealed record StatementSection(string Title, IReadOnlyList<StatementLine> Lines, long Total);

/// <summary>
/// 損益計算書（報告式）。売上高から順に、売上総利益・営業利益・経常利益・税引前当期純利益・当期純利益を出す。
/// 決算整理後の残高で作る（決算振替は含めない。振替のあとでも同じ表になる）。
/// </summary>
public sealed class IncomeStatement
{
    public required FiscalPeriod Period { get; init; }
    public required StatementSection Sales { get; init; }
    public required StatementSection CostOfSales { get; init; }
    public required StatementSection SellingAndAdmin { get; init; }
    public required StatementSection NonOperatingIncome { get; init; }
    public required StatementSection NonOperatingExpenses { get; init; }
    public required StatementSection ExtraordinaryGains { get; init; }
    public required StatementSection ExtraordinaryLosses { get; init; }
    public required StatementSection IncomeTaxes { get; init; }

    public long GrossProfit => Sales.Total - CostOfSales.Total;
    public long OperatingIncome => GrossProfit - SellingAndAdmin.Total;
    public long OrdinaryIncome => OperatingIncome + NonOperatingIncome.Total - NonOperatingExpenses.Total;
    public long IncomeBeforeTaxes => OrdinaryIncome + ExtraordinaryGains.Total - ExtraordinaryLosses.Total;
    public long NetIncome => IncomeBeforeTaxes - IncomeTaxes.Total;

    public long TotalRevenue => Sales.Total + NonOperatingIncome.Total + ExtraordinaryGains.Total;
    public long TotalExpense => CostOfSales.Total + SellingAndAdmin.Total + NonOperatingExpenses.Total + ExtraordinaryLosses.Total + IncomeTaxes.Total;

    public static IncomeStatement Build(Book book, Stage stage = Stage.AfterAdjustment)
    {
        var totals = Balances.Collect(book, stage == Stage.All ? Stage.AfterAdjustment : stage);
        StatementSection Section(StatementGroup g, string? title = null, StatementGroup? also = null)
        {
            // 製造の勘定（原価差異など）が期末に残っていれば、売上原価に含めて表示する
            var lines = book.Accounts.Where(a => (a.Group == g || a.Group == also) && totals.ContainsKey(a.Code))
                .Select(a =>
                {
                    long v = totals[a.Code].BalanceFor(a);
                    // 評価勘定（保険等査定減など）は、その区分から差し引く
                    return new StatementLine(a.Name, a.IsContra ? -v : v, a.Code, a.IsContra ? 2 : 1);
                })
                .Where(l => l.Amount != 0)
                .ToList();
            return new StatementSection(title ?? g.Label(), lines, lines.Sum(l => l.Amount));
        }
        bool clinic = book.Industry == AccountPresets.Kind.Clinic;
        return new IncomeStatement
        {
            Period = book.Period,
            Sales = Section(StatementGroup.Sales, clinic ? "医業収益" : null),
            CostOfSales = Section(StatementGroup.CostOfSales, clinic ? "材料費（医薬品・診療材料）" : null, StatementGroup.Manufacturing),
            SellingAndAdmin = Section(StatementGroup.SellingAndAdmin, clinic ? "医業費用（材料費を除く）" : null),
            NonOperatingIncome = Section(StatementGroup.NonOperatingIncome, clinic ? "医業外収益" : null),
            NonOperatingExpenses = Section(StatementGroup.NonOperatingExpenses, clinic ? "医業外費用" : null),
            ExtraordinaryGains = Section(StatementGroup.ExtraordinaryGains),
            ExtraordinaryLosses = Section(StatementGroup.ExtraordinaryLosses),
            IncomeTaxes = Section(StatementGroup.IncomeTaxes),
        };
    }

    /// <summary>表示する順に並べた行（区分の見出し・科目・利益）</summary>
    public IEnumerable<StatementLine> Lines(bool clinic)
    {
        IEnumerable<StatementLine> Block(StatementSection s, bool showTotal = true)
        {
            if (s.Lines.Count == 0) yield break;
            yield return new StatementLine(s.Title, 0, Indent: 0);
            foreach (var l in s.Lines) yield return l;
            if (showTotal) yield return new StatementLine($"{s.Title}合計", s.Total, Indent: 0, IsSubtotal: true);
        }
        foreach (var l in Block(Sales)) yield return l;
        foreach (var l in Block(CostOfSales)) yield return l;
        yield return new StatementLine(clinic ? "医業総利益" : "売上総利益", GrossProfit, Indent: 0, IsSubtotal: true);
        foreach (var l in Block(SellingAndAdmin)) yield return l;
        yield return new StatementLine(clinic ? "医業利益" : "営業利益", OperatingIncome, Indent: 0, IsSubtotal: true);
        foreach (var l in Block(NonOperatingIncome)) yield return l;
        foreach (var l in Block(NonOperatingExpenses)) yield return l;
        yield return new StatementLine("経常利益", OrdinaryIncome, Indent: 0, IsSubtotal: true);
        foreach (var l in Block(ExtraordinaryGains)) yield return l;
        foreach (var l in Block(ExtraordinaryLosses)) yield return l;
        yield return new StatementLine("税引前当期純利益", IncomeBeforeTaxes, Indent: 0, IsSubtotal: true);
        foreach (var l in IncomeTaxes.Lines) yield return l with { Indent = 0 };
        yield return new StatementLine("当期純利益", NetIncome, Indent: 0, IsSubtotal: true);
    }
}

/// <summary>
/// 貸借対照表。資産 = 負債 + 純資産 になる。
/// 決算振替の前でも作れるよう、当期純利益を繰越利益剰余金に足して表示する。
/// </summary>
public sealed class BalanceSheet
{
    public required DateOnly AsOf { get; init; }
    public required StatementSection CurrentAssets { get; init; }
    public required StatementSection FixedAssets { get; init; }
    public required StatementSection IntangibleAssets { get; init; }
    public required StatementSection Investments { get; init; }
    public required StatementSection CurrentLiabilities { get; init; }
    public required StatementSection LongTermLiabilities { get; init; }
    public required StatementSection Equity { get; init; }
    public required long NetIncome { get; init; }

    /// <summary>固定資産の合計（有形・無形・投資その他の資産）</summary>
    public long NonCurrentAssets => FixedAssets.Total + IntangibleAssets.Total + Investments.Total;
    public long TotalAssets => CurrentAssets.Total + NonCurrentAssets;

    /// <summary>資産の部の区分（残高のない無形・投資その他は出さない。基本の科目表の帳簿では「固定資産」とだけ書く）</summary>
    public IEnumerable<StatementSection> AssetSections
    {
        get
        {
            yield return CurrentAssets;
            bool detailed = IntangibleAssets.Lines.Count > 0 || Investments.Lines.Count > 0;
            yield return detailed ? FixedAssets : FixedAssets with { Title = "固定資産" };
            if (IntangibleAssets.Lines.Count > 0) yield return IntangibleAssets;
            if (Investments.Lines.Count > 0) yield return Investments;
        }
    }

    /// <summary>株主資本の合計（資本金・資本剰余金・利益剰余金 − 自己株式）</summary>
    public required long ShareholdersEquity { get; init; }
    public long TotalLiabilities => CurrentLiabilities.Total + LongTermLiabilities.Total;
    public long TotalEquity => Equity.Total;
    public long TotalLiabilitiesAndEquity => TotalLiabilities + TotalEquity;
    public bool IsBalanced => TotalAssets == TotalLiabilitiesAndEquity;

    public static BalanceSheet Build(Book book, Stage stage = Stage.AfterAdjustment)
    {
        var s = stage == Stage.All ? Stage.AfterAdjustment : stage;
        var totals = Balances.Collect(book, s);
        var pl = IncomeStatement.Build(book, s);

        StatementSection Assets(StatementGroup g)
        {
            var lines = new List<StatementLine>();
            var accounts = book.Accounts.Where(a => a.Group == g && totals.ContainsKey(a.Code)).ToList();
            // 貸倒引当金は、残高のある最後の売上債権の下で差し引く
            string? lastReceivable = accounts.Where(a => IsTradeReceivable(a.Code) && totals[a.Code].Net != 0).Select(a => a.Code).LastOrDefault();
            var allowances = accounts.Where(c => c.IsContra && c.ContraOf is null && totals[c.Code].Net != 0).ToList();
            foreach (var a in accounts.Where(a => !a.IsContra))
            {
                long v = totals[a.Code].BalanceFor(a);
                var contras = accounts.Where(c => c.IsContra && c.ContraOf == a.Code && totals[c.Code].Net != 0).ToList();
                if (v == 0 && contras.Count == 0) continue;
                lines.Add(new StatementLine(a.Name, v, a.Code));
                // 減価償却累計額は、その資産のすぐ下で差し引く
                foreach (var c in contras) lines.Add(new StatementLine(c.Name, -totals[c.Code].BalanceFor(c), c.Code, 2));
                if (a.Code == lastReceivable)
                    foreach (var c in allowances) lines.Add(new StatementLine(c.Name, -totals[c.Code].BalanceFor(c), c.Code, 2));
            }
            // 売上債権の残高がないのに貸倒引当金だけある（ふつうはない）
            if (lastReceivable is null)
                foreach (var c in allowances) lines.Add(new StatementLine(c.Name, -totals[c.Code].BalanceFor(c), c.Code, 2));
            return new StatementSection(g.Label(), lines, lines.Sum(l => l.Amount));
        }

        StatementSection Plain(StatementGroup g)
        {
            var lines = book.Accounts.Where(a => a.Group == g && totals.ContainsKey(a.Code))
                .Select(a => new StatementLine(a.Name, totals[a.Code].BalanceFor(a), a.Code))
                .Where(l => l.Amount != 0).ToList();
            return new StatementSection(g.Label(), lines, lines.Sum(l => l.Amount));
        }

        // 純資産: 株主資本（資本金・資本剰余金・利益剰余金・自己株式）と評価・換算差額等。繰越利益剰余金には当期純利益を足す
        long Value(Account a)
        {
            long v = totals.TryGetValue(a.Code, out var t) ? t.BalanceFor(a) : 0;
            if (a.Code == WellKnown.RetainedEarnings) v += pl.NetIncome;
            return a.IsContra ? -v : v;
        }
        var equity = new List<StatementLine>();
        long shareholders = 0, valuation = 0;
        bool detailed = book.Accounts.Any(a => a.Group is StatementGroup.CapitalSurplus or StatementGroup.TreasuryStock or StatementGroup.ValuationDifferences && totals.TryGetValue(a.Code, out var t) && t.Net != 0);
        if (!detailed)
        {
            foreach (var a in book.Accounts.Where(a => a.Group is StatementGroup.Capital or StatementGroup.RetainedEarnings))
            {
                long v = Value(a);
                if (v != 0 || a.Code == WellKnown.RetainedEarnings) equity.Add(new StatementLine(a.Name, v, a.Code));
                shareholders += v;
            }
        }
        else
        {
            equity.Add(new StatementLine("株主資本", 0, Indent: 0));
            void Group(StatementGroup g, string? title)
            {
                var items = book.Accounts.Where(a => a.Group == g).Select(a => (a, v: Value(a))).Where(x => x.v != 0 || x.a.Code == WellKnown.RetainedEarnings).ToList();
                if (items.Count == 0) return;
                if (title is not null) equity.Add(new StatementLine(title, 0, Indent: 1));
                foreach (var (a, v) in items) equity.Add(new StatementLine(a.Name, v, a.Code, title is not null ? 2 : 1));
                long sum = items.Sum(x => x.v);
                if (title is not null) equity.Add(new StatementLine($"{title}合計", sum, Indent: 1, IsSubtotal: true));
                shareholders += sum;
            }
            Group(StatementGroup.Capital, null);
            Group(StatementGroup.CapitalSurplus, "資本剰余金");
            Group(StatementGroup.RetainedEarnings, "利益剰余金");
            Group(StatementGroup.TreasuryStock, null);
            equity.Add(new StatementLine("株主資本合計", shareholders, Indent: 0, IsSubtotal: true));
            var vals = book.Accounts.Where(a => a.Group == StatementGroup.ValuationDifferences).Select(a => (a, v: Value(a))).Where(x => x.v != 0).ToList();
            if (vals.Count > 0)
            {
                equity.Add(new StatementLine("評価・換算差額等", 0, Indent: 0));
                foreach (var (a, v) in vals) equity.Add(new StatementLine(a.Name, v, a.Code));
                valuation = vals.Sum(x => x.v);
                equity.Add(new StatementLine("評価・換算差額等合計", valuation, Indent: 0, IsSubtotal: true));
            }
        }

        return new BalanceSheet
        {
            AsOf = book.Period.End,
            CurrentAssets = Assets(StatementGroup.CurrentAssets),
            FixedAssets = Assets(StatementGroup.FixedAssets),
            IntangibleAssets = Assets(StatementGroup.IntangibleAssets),
            Investments = Assets(StatementGroup.Investments),
            CurrentLiabilities = Plain(StatementGroup.CurrentLiabilities),
            LongTermLiabilities = Plain(StatementGroup.LongTermLiabilities),
            Equity = new StatementSection("純資産", equity, shareholders + valuation),
            ShareholdersEquity = shareholders,
            NetIncome = pl.NetIncome,
        };
    }

    private static bool IsTradeReceivable(string code) => WellKnown.TradeReceivables.Contains(code);
}
