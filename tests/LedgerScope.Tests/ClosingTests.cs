using LedgerScope.Core;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Closing;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;
using LedgerScope.Core.Samples;
using static LedgerScope.Core.Journal.JournalLine;

namespace LedgerScope.Tests;

public class ClosingTests
{
    private static readonly DateOnly D = new(2026, 6, 1);

    [Fact]
    public void 定額法_簿記3級の例()
    {
        // 取得原価 600,000 円、残存価額 0、耐用年数 5 年 → 120,000 円
        Assert.Equal(120_000, Depreciation.StraightLine(600_000, 0, 5));
        // 残存価額 10%（60,000 円）なら 108,000 円
        Assert.Equal(108_000, Depreciation.StraightLine(600_000, 60_000, 5));
        // 期中（10 月）に取得して 6 か月使ったら月割
        Assert.Equal(48_000, Depreciation.StraightLine(480_000, 0, 5, 6));
    }

    [Fact]
    public void 定額法の償却率は_1を耐用年数で割って小数第3位未満を切り上げ()
    {
        Assert.Equal(0.167m, Depreciation.StraightLineRate(6));
        Assert.Equal(0.112m, Depreciation.StraightLineRate(9));
        Assert.Equal(0.084m, Depreciation.StraightLineRate(12));
        Assert.Equal(0.100m, Depreciation.StraightLineRate(10));
    }

    [Fact]
    public void 定率法200パーセント_6年_500万円の例と一致し_保証額を下回る年から改定償却率に切りかえる()
    {
        // 償却率 0.333・改定償却率 0.334・保証率 0.09911
        var s = Depreciation.Schedule(5_000_000, 0, 6, DepreciationMethod.DecliningBalance200);
        Assert.Equal(1_665_000, s[0].Amount);
        Assert.Equal(1_110_555, s[1].Amount);
        Assert.Equal(740_740, s[2].Amount);
        // 4 年目: 1,483,705 × 0.333 = 494,073 < 償却保証額 495,550 なので、1,483,705 × 0.334 = 495,557
        Assert.Equal(495_557, s[3].Amount);
        Assert.Equal(495_557, s[4].Amount);
        // 最後は 1 円を残す
        Assert.Equal(1, s[^1].ClosingBookValue);
        Assert.Equal(6, s.Count);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(10)]
    public void 定率法はどの耐用年数でも_耐用年数のうちに1円まで償却する(int life)
    {
        var s = Depreciation.Schedule(10_000_000, 0, life, DepreciationMethod.DecliningBalance200);
        Assert.Equal(life, s.Count);
        Assert.Equal(1, s[^1].ClosingBookValue);
        Assert.All(s, r => Assert.True(r.Amount > 0));
    }

    [Fact]
    public void 税法の定額法は最後に1円を残す()
    {
        var s = Depreciation.Schedule(1_000_000, 0, 6, DepreciationMethod.StraightLine);
        Assert.Equal(167_000, s[0].Amount);
        Assert.Equal(1, s[^1].ClosingBookValue);
        Assert.Equal(999_999, s.Sum(r => r.Amount));
    }

    [Fact]
    public void 売上原価は_期首在庫と仕入を足して期末在庫を引く()
    {
        var b = BookTests.NewBook();
        b.Post(new EntryDraft(b.Period.Start, "前期繰越", [Dr(WellKnown.Inventory, 50_000), Cr(WellKnown.Capital, 50_000)], EntryKind.Opening));
        b.Post(new EntryDraft(D, "仕入", [Dr(WellKnown.Purchases, 300_000), Cr(WellKnown.AccountsPayable, 300_000)]));
        foreach (var d in Adjustments.CostOfSales(b, 70_000)) b.Post(d);
        var pl = IncomeStatement.Build(b);
        Assert.Equal(50_000 + 300_000 - 70_000, pl.CostOfSales.Total);
        Assert.Equal(70_000, Balances.Of(b, WellKnown.Inventory, Stage.AfterAdjustment));
        Assert.Equal(50_000, Balances.Of(b, WellKnown.Inventory, Stage.BeforeAdjustment));
    }

    [Theory]
    [InlineData(1_000, 3_000)]   // 目標 4,000 − 今 1,000 = 3,000 を繰り入れ
    [InlineData(6_000, -2_000)]  // 今 6,000 は目標より 2,000 多いので戻し入れ
    [InlineData(4_000, 0)]       // ちょうど
    public void 貸倒引当金は差額補充法(long current, long expectedDiff)
    {
        var b = BookTests.NewBook();
        b.Post(new EntryDraft(D, "掛け売上", [Dr(WellKnown.AccountsReceivable, 150_000), Dr(WellKnown.ElectronicReceivable, 50_000), Cr(WellKnown.Sales, 200_000)]));
        b.Post(new EntryDraft(b.Period.Start, "前期繰越", [Dr(WellKnown.Cash, current), Cr(WellKnown.Allowance, current)], EntryKind.Opening));
        var (draft, baseAmount, target, cur) = Adjustments.Allowance(b, 2m);
        Assert.Equal(200_000, baseAmount);
        Assert.Equal(4_000, target);
        Assert.Equal(current, cur);
        if (expectedDiff == 0) { Assert.Null(draft); return; }
        Assert.NotNull(draft);
        b.Post(draft);
        Assert.Equal(4_000, Balances.Of(b, WellKnown.Allowance, Stage.AfterAdjustment));
        var pl = IncomeStatement.Build(b);
        if (expectedDiff > 0) Assert.Contains(pl.SellingAndAdmin.Lines, l => l.Code == WellKnown.ProvisionForAllowance && l.Amount == expectedDiff);
        else Assert.Contains(pl.NonOperatingIncome.Lines, l => l.Code == WellKnown.ReversalOfAllowance && l.Amount == -expectedDiff);
    }

    [Fact]
    public void 経過勘定の4つの型()
    {
        var b = BookTests.NewBook();
        b.Post(new EntryDraft(D, "保険料 1 年分", [Dr("5190", 12_000), Cr(WellKnown.Cash, 12_000)]));
        b.Post(new EntryDraft(D, "家賃の受け取り", [Dr(WellKnown.Cash, 60_000), Cr("4530", 60_000)]));
        b.Post(Adjustments.Accrual(b, AccrualKind.PrepaidExpense, "5190", 2_000));
        b.Post(Adjustments.Accrual(b, AccrualKind.AccruedExpense, WellKnown.InterestExpense, 500));
        b.Post(Adjustments.Accrual(b, AccrualKind.UnearnedRevenue, "4530", 10_000));
        b.Post(Adjustments.Accrual(b, AccrualKind.AccruedRevenue, WellKnown.InterestIncome, 300));
        Assert.Equal(10_000, Balances.Of(b, "5190", Stage.AfterAdjustment));
        Assert.Equal(2_000, Balances.Of(b, WellKnown.PrepaidExpenses, Stage.AfterAdjustment));
        Assert.Equal(500, Balances.Of(b, WellKnown.AccruedExpenses, Stage.AfterAdjustment));
        Assert.Equal(50_000, Balances.Of(b, "4530", Stage.AfterAdjustment));
        Assert.Equal(300, Balances.Of(b, WellKnown.AccruedRevenue, Stage.AfterAdjustment));
        Assert.Throws<ArgumentException>(() => Adjustments.Accrual(b, AccrualKind.PrepaidExpense, WellKnown.Sales, 1));
    }

    [Fact]
    public void 消費税の整理_仮受と仮払の差を未払消費税に()
    {
        var b = BookTests.NewBook();
        b.Post(new EntryDraft(D, "売上", [Dr(WellKnown.Cash, 110_000), Cr(WellKnown.Sales, 100_000), Cr(WellKnown.SuspenseReceivedTax, 10_000)]));
        b.Post(new EntryDraft(D, "仕入", [Dr(WellKnown.Purchases, 60_000), Dr(WellKnown.SuspensePaidTax, 6_000), Cr(WellKnown.Cash, 66_000)]));
        var d = Adjustments.ConsumptionTax(b);
        Assert.NotNull(d);
        b.Post(d);
        Assert.Equal(4_000, Balances.Of(b, WellKnown.ConsumptionTaxPayable, Stage.AfterAdjustment));
        Assert.Equal(0, Balances.Of(b, WellKnown.SuspenseReceivedTax, Stage.AfterAdjustment));
        Assert.Equal(0, Balances.Of(b, WellKnown.SuspensePaidTax, Stage.AfterAdjustment));
    }

    [Fact]
    public void 法人税等は中間納付を差し引いて未払法人税等に()
    {
        var b = BookTests.NewBook();
        b.Post(new EntryDraft(D, "売上", [Dr(WellKnown.Cash, 1_000_000), Cr(WellKnown.Sales, 1_000_000)]));
        b.Post(new EntryDraft(D, "中間納付", [Dr(WellKnown.PrepaidIncomeTax, 100_000), Cr(WellKnown.Cash, 100_000)]));
        var (draft, pretax, tax) = Adjustments.IncomeTax(b, 30m);
        Assert.Equal(1_000_000, pretax);
        Assert.Equal(300_000, tax);
        b.Post(draft!);
        Assert.Equal(200_000, Balances.Of(b, WellKnown.IncomeTaxPayable, Stage.AfterAdjustment));
        Assert.Equal(700_000, IncomeStatement.Build(b).NetIncome);
        // 2 回目は作らない
        Assert.Null(Adjustments.IncomeTax(b, 30m).Draft);
    }

    [Fact]
    public void 現金過不足の不足は雑損_超過は雑益()
    {
        var b = BookTests.NewBook();
        b.Post(new EntryDraft(D, "現金が足りない", [Dr(WellKnown.CashOverShort, 800), Cr(WellKnown.Cash, 800)]));
        var d = Adjustments.CashOverShort(b)!;
        Assert.Contains(d.Lines, l => l.AccountCode == WellKnown.MiscellaneousLoss && l.Amount == 800);
    }

    [Fact]
    public void 決算振替で収益と費用は0になり_当期純利益は繰越利益剰余金へ_次の期へ繰り越せる()
    {
        var b = SampleBooks.Create("shop");
        foreach (var d in Adjustments.CostOfSales(b, 950_000)) b.Post(d);
        var pl = IncomeStatement.Build(b);
        long reBefore = Balances.Of(b, WellKnown.RetainedEarnings, Stage.AfterAdjustment);
        var bsBefore = BalanceSheet.Build(b);

        YearEnd.Close(b);
        Assert.True(b.IsClosed);
        var all = Balances.Collect(b, Stage.All);
        foreach (var a in b.Accounts.Where(a => a.IsIncomeStatement || a.Group == StatementGroup.Closing))
            Assert.Equal(0, all.GetValueOrDefault(a.Code).Net);
        Assert.Equal(reBefore + pl.NetIncome, Balances.Of(b, WellKnown.RetainedEarnings, Stage.All));
        // 振替のあとでも、財務諸表は同じ
        Assert.Equal(pl.NetIncome, IncomeStatement.Build(b).NetIncome);
        Assert.Equal(bsBefore.TotalAssets, BalanceSheet.Build(b).TotalAssets);
        // 振替のあとは仕訳を足せない
        Assert.False(b.Validate(new EntryDraft(b.Period.End, "後から", [Dr(WellKnown.Cash, 1), Cr(WellKnown.Sales, 1)])).IsValid);

        var next = YearEnd.CarryForward(b);
        Assert.Equal(new DateOnly(2027, 4, 1), next.Period.Start);
        Assert.Equal(EntryKind.Opening, next.Entries[0].Kind);
        var nextBs = BalanceSheet.Build(next);
        Assert.Equal(bsBefore.TotalAssets, nextBs.TotalAssets);
        Assert.Equal(Balances.Of(b, WellKnown.Cash, Stage.All), Balances.Of(next, WellKnown.Cash, Stage.All));
        Assert.True(TrialBalance.Build(next, Stage.All).IsBalanced);
    }

    [Fact]
    public void 決算振替は取り消して戻せる()
    {
        var b = SampleBooks.Create("shop-closed");
        Assert.True(b.IsClosed);
        YearEnd.Reopen(b, "決算整理のもれ");
        Assert.False(b.IsClosed);
        Assert.True(b.Validate(new EntryDraft(b.Period.End, "もれていた整理", [Dr("5160", 1_000), Cr(WellKnown.Supplies, 1_000)], EntryKind.Adjusting)).IsValid);
    }

    [Fact]
    public void 経過勘定は次の期の初めに再振替する()
    {
        var b = SampleBooks.Create("shop-closed");
        var next = YearEnd.CarryForward(b);
        var re = next.Entries.Where(e => e.Source == "再振替").ToList();
        Assert.Equal(2, re.Count);
        Assert.Equal(0, Balances.Of(next, WellKnown.PrepaidExpenses, Stage.All));
        Assert.Equal(0, Balances.Of(next, WellKnown.AccruedExpenses, Stage.All));
    }

    [Theory]
    [InlineData("shop")]
    [InlineData("shop-closed")]
    [InlineData("clinic")]
    public void 見本の帳簿は試算表も貸借対照表も精算表も一致し_鎖も切れていない(string id)
    {
        var b = SampleBooks.Create(id);
        Assert.True(TrialBalance.Build(b, Stage.BeforeAdjustment).IsBalanced);
        Assert.True(TrialBalance.Build(b, Stage.All).IsBalanced);
        Assert.True(BalanceSheet.Build(b).IsBalanced);
        Assert.True(Worksheet.Build(b).IsConsistent);
        Assert.True(HashChain.Verify(b.Entries).IsIntact);
        // 現金がマイナスになった日はない
        foreach (var m in b.Period.Months()) Assert.True(b.BalanceOf(WellKnown.Cash, m.AddMonths(1).AddDays(-1)) >= 0);
        // 毎回同じ中身になる
        Assert.Equal(b.LastHash, SampleBooks.Create(id).LastHash);
    }

    [Fact]
    public void 見本の文具店は黒字_決算まで済んだほうは決算整理の仕訳がある()
    {
        var closed = SampleBooks.Create("shop-closed");
        var pl = IncomeStatement.Build(closed);
        Assert.True(pl.NetIncome > 0);
        Assert.True(pl.IncomeTaxes.Total > 0);
        Assert.Contains(closed.Entries, e => e.Kind == EntryKind.Adjusting && e.Description.Contains("減価償却"));
        Assert.True(closed.IsClosed);
    }
}
