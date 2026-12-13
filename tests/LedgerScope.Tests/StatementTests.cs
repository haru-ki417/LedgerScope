using LedgerScope.Core;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Closing;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;
using LedgerScope.Core.Samples;
using LedgerScope.Core.Topics;
using LedgerScope.Core.Topics.Commercial;
using static LedgerScope.Core.Accounts.WellKnown;
using static LedgerScope.Core.Journal.JournalLine;

namespace LedgerScope.Tests;

/// <summary>キャッシュ・フロー計算書・株主資本等変動計算書・製造原価報告書と、新しい見本の帳簿</summary>
public class StatementTests
{
    public static TheoryData<string> Samples()
    {
        var d = new TheoryData<string>();
        foreach (var s in SampleBooks.List) d.Add(s.Id);
        return d;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void 見本の帳簿で_キャッシュフロー計算書の期首と増減と期末が合い_間接法と直接法の営業活動が一致する(string id)
    {
        var book = SampleBooks.Create(id);
        var cf = CashFlowStatement.Build(book);
        Assert.True(cf.IsConsistent, $"期首 {cf.CashAtStart} + 増減 {cf.NetChange} ≠ 期末 {cf.CashAtEnd}");
        var list = cf.OperatingIndirect.ToList();
        int sub = list.FindIndex(l => l.IsTotal);
        Assert.Equal(list[sub].Amount, list.Take(sub).Sum(l => l.Amount));
        Assert.Equal(cf.OperatingTotal, list[sub].Amount + list.Skip(sub + 1).Sum(l => l.Amount));
        Assert.True(BalanceSheet.Build(book).IsBalanced);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void 株主資本等変動計算書の期末残高は貸借対照表の純資産と一致する(string id)
    {
        var book = SampleBooks.Create(id);
        var eq = EquityChangesStatement.Build(book);
        var bs = BalanceSheet.Build(book);
        var end = eq.Rows.Single(r => r.Label == "当期末残高").Amounts;
        Assert.Equal(bs.TotalEquity, end.Sum());
        var start = eq.Rows.Single(r => r.Label == "当期首残高").Amounts;
        var change = eq.Rows.Single(r => r.Label == "当期変動額合計").Amounts;
        for (int i = 0; i < start.Length; i++) Assert.Equal(end[i], start[i] + change[i]);
    }

    [Fact]
    public void 株式会社の見本_配当と積立と増資が理由の行に分かれる()
    {
        var book = SampleBooks.Create("corporate");
        var eq = EquityChangesStatement.Build(book);
        int Col(string code) => eq.Columns.ToList().FindIndex(a => a.Code == code);
        long Cell(string row, string code) => eq.Rows.Single(r => r.Label == row).Amounts[Col(code)];
        Assert.Equal(-1_300_000 + 100_000 + 200_000, Cell("剰余金の配当", RetainedEarnings));
        Assert.Equal(100_000, Cell("利益準備金の積立", LegalReserve));
        Assert.Equal(-100_000, Cell("利益準備金の積立", RetainedEarnings));
        Assert.Equal(200_000, Cell("別途積立金の積立", GeneralReserve));
        Assert.Equal(5_000_000, Cell("新株の発行", WellKnown.Capital));
        Assert.Equal(5_000_000, Cell("新株の発行", CapitalReserve));
    }

    [Fact]
    public void 株式会社の見本_投資と財務の活動が分かれる()
    {
        var cf = CashFlowStatement.Build(SampleBooks.Create("corporate"));
        Assert.Contains(cf.Financing, l => l.Label == "株式の発行による収入" && l.Amount == 10_000_000);
        Assert.Contains(cf.Financing, l => l.Label == "配当金の支払額" && l.Amount == -1_000_000);
        Assert.Contains(cf.Investing, l => l.Label == "無形固定資産の取得による支出" && l.Amount == -1_500_000);
        // 期中に売った備品の代金は、まだ受け取っていない（未収入金）ので、お金の動きはない
        Assert.DoesNotContain(cf.Investing, l => l.Label == "有形固定資産の売却による収入");
    }

    [Fact]
    public void 固定資産を現金で売ると_減価償却費を含めて投資活動になる()
    {
        var book = new Book("テスト", AccountPresets.Kind.Corporate, FiscalPeriod.AprilYear(2026));
        book.Post(new EntryDraft(book.Period.Start, "前期繰越", [Dr(Cash, 1_000_000), Dr(Equipment, 800_000), Cr(AccumulatedDepreciationEquipment, 480_000), Cr(WellKnown.Capital, 1_320_000)], EntryKind.Opening));
        book.Post(new EntryDraft(new DateOnly(2026, 9, 30), "備品の売却", [Dr(AccumulatedDepreciationEquipment, 480_000), Dr(WellKnown.Depreciation, 80_000), Dr(Cash, 250_000), Cr(Equipment, 800_000), Cr(GainOnSaleOfFixedAssets, 10_000)]));
        var cf = CashFlowStatement.Build(book);
        Assert.Equal(250_000, cf.InvestingTotal);
        Assert.Equal(0, cf.OperatingTotal);
        Assert.True(cf.IsConsistent);
        // 間接法: 税引前当期純利益（−70,000）+ 減価償却費 80,000 − 売却益 10,000 = 0
        Assert.Contains(cf.OperatingIndirect, l => l.Label == "減価償却費" && l.Amount == 80_000);
        Assert.Contains(cf.OperatingIndirect, l => l.Label == "投資・財務活動の損益" && l.Amount == -10_000);
    }

    [Fact]
    public void 製造業の見本_製造原価報告書は仕掛品勘定の動きと一致する()
    {
        var book = SampleBooks.Create("factory");
        Assert.True(ManufacturingCostReport.Applies(book));
        var m = ManufacturingCostReport.Build(book);
        long completed = book.Entries.Where(e => e.Description == "製品の完成").Sum(e => e.Total);
        Assert.Equal(completed, m.CostOfGoodsManufactured);
        long wipEnd = Balances.Of(book, WorkInProcess, Stage.AfterAdjustment);
        long total = m.Lines.Single(l => l.Label == "当期総製造費用").Amount;
        Assert.Equal(600_000 + total - wipEnd, m.CostOfGoodsManufactured);
        long cogs = book.Entries.Where(e => e.Description == "売り上げた製品の原価").Sum(e => e.Total);
        Assert.Equal(cogs, m.CostOfSales[^1].Amount);
        Assert.False(ManufacturingCostReport.Applies(SampleBooks.Create("shop")));
        // 予定配賦額 − 実際発生額 は、製造間接費配賦差異の勘定の残高（有利が貸方）と同じ
        long variance = Balances.Collect(book, Stage.AfterAdjustment).GetValueOrDefault(OverheadVariance).Net;
        Assert.Equal(-variance, m.Overhead[^1].Amount);
    }

    [Fact]
    public void 製造業の見本_原価差異は売上原価に含めて表示し_貸借が一致する()
    {
        var book = SampleBooks.Create("factory");
        var pl = IncomeStatement.Build(book);
        Assert.Contains(pl.CostOfSales.Lines, l => l.Code == OverheadVariance || l.Code == WageRateVariance);
        Assert.True(pl.NetIncome > 0);
        var bs = BalanceSheet.Build(book);
        Assert.True(bs.IsBalanced);
        // 決算振替もできる（製造の勘定も損益へ振り替わる）
        YearEnd.Close(book);
        Assert.True(book.IsClosed);
        Assert.Equal(0, Balances.Of(book, OverheadVariance, Stage.All));
    }

    [Fact]
    public void 株式会社の貸借対照表は_無形固定資産と投資その他の資産と株主資本の区分がある()
    {
        var book = SampleBooks.Create("corporate");
        var bs = BalanceSheet.Build(book);
        Assert.Contains(bs.AssetSections, s => s.Title == "無形固定資産");
        Assert.Contains(bs.AssetSections, s => s.Title == "投資その他の資産");
        Assert.Contains(bs.Equity.Lines, l => l.Label == "株主資本合計");
        Assert.Contains(bs.Equity.Lines, l => l.Label == "資本剰余金合計");
        Assert.True(bs.IsBalanced);
        // 基本の科目表の帳簿では「固定資産」とだけ表示する
        Assert.Contains(BalanceSheet.Build(SampleBooks.Create("shop")).AssetSections, s => s.Title == "固定資産");
    }

    [Fact]
    public void 論点ツールの決算整理を記入しても貸借が一致する()
    {
        var book = SampleBooks.Create("corporate");
        var drafts = new List<EntryDraft>();
        void Use(Topic t, Func<Values, Values> set) => drafts.AddRange(t.Compute(set(t.NewValues())).Entries.Where(e => e.Postable && e.Draft.Kind == EntryKind.Adjusting && book.Period.Contains(e.Draft.Date)).Select(e => e.Draft));
        Use(new SecuritiesValuation(), v => v.SetRows("items", ["保有株", "2,000,000", "2,300,000"]));
        Use(new Intangibles(), v => v.Set("acquired", "2026-10-01"));
        Use(new Provisions(), v => v);
        Use(new DeferredTax(), v => v);
        foreach (var d in drafts)
        {
            var missing = d.Lines.Select(l => l.AccountCode).Where(c => !book.Accounts.Contains(c)).Distinct().ToList();
            foreach (var c in missing) book.AddAccount(AccountPresets.Catalog.Get(c));
            book.Post(d);
        }
        Assert.True(drafts.Count >= 4, $"仕訳 {drafts.Count} 件");
        var bs = BalanceSheet.Build(book);
        Assert.True(bs.IsBalanced, $"資産 {bs.TotalAssets} / 負債純資産 {bs.TotalLiabilitiesAndEquity}");
        Assert.Contains(bs.Equity.Lines, l => l.Code == ValuationDifference && l.Amount == 210_000);
        Assert.True(CashFlowStatement.Build(book).IsConsistent, "キャッシュ・フロー");
    }
}
