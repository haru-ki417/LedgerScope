using LedgerScope.Core;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;
using static LedgerScope.Core.Journal.JournalLine;

namespace LedgerScope.Tests;

internal sealed class FixedClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now = Now.AddSeconds(1);
}

public class BookTests
{
    internal static Book NewBook(AccountPresets.Kind kind = AccountPresets.Kind.Commerce) =>
        new("テスト商店", kind, FiscalPeriod.AprilYear(2026), time: new FixedClock(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero)));

    private static readonly DateOnly May1 = new(2026, 5, 1);

    [Fact]
    public void 資産と費用は借方_負債と純資産と収益は貸方_評価勘定は逆()
    {
        var c = AccountPresets.Create(AccountPresets.Kind.Commerce);
        Assert.Equal(Side.Debit, c.Get(WellKnown.Cash).NormalSide);
        Assert.Equal(Side.Debit, c.Get(WellKnown.Purchases).NormalSide);
        Assert.Equal(Side.Credit, c.Get(WellKnown.AccountsPayable).NormalSide);
        Assert.Equal(Side.Credit, c.Get(WellKnown.Capital).NormalSide);
        Assert.Equal(Side.Credit, c.Get(WellKnown.Sales).NormalSide);
        Assert.Equal(Side.Credit, c.Get(WellKnown.AccumulatedDepreciationEquipment).NormalSide);
        Assert.Equal(Side.Credit, c.Get(WellKnown.Allowance).NormalSide);
    }

    [Fact]
    public void 科目表は_区分に合わない表示区分やコードの重複を受け付けない()
    {
        var c = AccountPresets.Create(AccountPresets.Kind.Commerce);
        Assert.Throws<ArgumentException>(() => c.With(new Account("1999", "おかしな科目", AccountCategory.Asset, StatementGroup.Sales)));
        Assert.Throws<ArgumentException>(() => c.With(new Account(WellKnown.Cash, "現金2", AccountCategory.Asset, StatementGroup.CurrentAssets)));
        Assert.Throws<ArgumentException>(() => c.With(new Account("1998", "現金", AccountCategory.Asset, StatementGroup.CurrentAssets)));
        var added = c.With(new Account(c.NextCode(AccountCategory.Expense), "会議費", AccountCategory.Expense, StatementGroup.SellingAndAdmin));
        Assert.NotNull(added.FindByName("会議費"));
    }

    [Fact]
    public void 貸借が一致する仕訳は記入でき_番号は1から順につく()
    {
        var b = NewBook();
        var e1 = b.Post(new EntryDraft(May1, "現金で売り上げた", [Dr(WellKnown.Cash, 11_000), Cr(WellKnown.Sales, 10_000), Cr(WellKnown.SuspenseReceivedTax, 1_000)]));
        var e2 = b.Post(new EntryDraft(May1, "商品を掛けで仕入れた", [Dr(WellKnown.Purchases, 5_000), Cr(WellKnown.AccountsPayable, 5_000)]));
        Assert.Equal(1, e1.No);
        Assert.Equal(2, e2.No);
        Assert.Equal(11_000, b.BalanceOf(WellKnown.Cash, May1));
        Assert.Equal(e1.Hash, e2.PrevHash);
    }

    [Theory]
    [InlineData(1000, 900, "一致しません")]
    [InlineData(0, 0, "1 円以上")]
    public void 貸借が一致しない仕訳や0円の行は記入できない(long dr, long cr, string message)
    {
        var b = NewBook();
        var v = b.Validate(new EntryDraft(May1, "誤り", [Dr(WellKnown.Cash, dr), Cr(WellKnown.Sales, cr)]));
        Assert.False(v.IsValid);
        Assert.Contains(v.Errors, e => e.Contains(message));
        Assert.Throws<InvalidOperationException>(() => b.Post(new EntryDraft(May1, "誤り", [Dr(WellKnown.Cash, dr), Cr(WellKnown.Sales, cr)])));
        Assert.Empty(b.Entries);
    }

    [Fact]
    public void 会計期間の外の日付_摘要なし_片側だけ_知らない科目は記入できない()
    {
        var b = NewBook();
        Assert.False(b.Validate(new EntryDraft(new DateOnly(2027, 4, 1), "期の外", [Dr(WellKnown.Cash, 1), Cr(WellKnown.Sales, 1)])).IsValid);
        Assert.False(b.Validate(new EntryDraft(May1, " ", [Dr(WellKnown.Cash, 1), Cr(WellKnown.Sales, 1)])).IsValid);
        Assert.False(b.Validate(new EntryDraft(May1, "片側", [Dr(WellKnown.Cash, 1), Dr(WellKnown.Purchases, 1)])).IsValid);
        Assert.False(b.Validate(new EntryDraft(May1, "科目なし", [Dr("0000", 1), Cr(WellKnown.Sales, 1)])).IsValid);
        Assert.False(b.Validate(new EntryDraft(May1, "損益は決算振替だけ", [Dr(WellKnown.IncomeSummary, 1), Cr(WellKnown.Sales, 1)])).IsValid);
    }

    [Fact]
    public void 現金がマイナスになる仕訳と_二重記入らしい仕訳には注意を出す()
    {
        var b = NewBook();
        var v = b.Validate(new EntryDraft(May1, "現金で払った", [Dr("5160", 3_000), Cr(WellKnown.Cash, 3_000)]));
        Assert.True(v.IsValid);
        Assert.Contains(v.Warnings, w => w.Contains("現金"));

        b.Post(new EntryDraft(May1, "家賃", [Dr("5170", 50_000), Cr(WellKnown.OrdinaryDeposit, 50_000)]));
        var again = b.Validate(new EntryDraft(May1, "家賃", [Dr("5170", 50_000), Cr(WellKnown.OrdinaryDeposit, 50_000)]));
        Assert.Contains(again.Warnings, w => w.Contains("二重"));
    }

    [Fact]
    public void 取消は貸借を逆にした仕訳を足し_元の仕訳は残る()
    {
        var b = NewBook();
        b.Post(new EntryDraft(May1, "誤って記入", [Dr(WellKnown.Cash, 7_000), Cr(WellKnown.Sales, 7_000)]));
        var r = b.Reverse(1, new DateOnly(2026, 5, 2), "金額の誤り");
        Assert.Equal(2, b.Entries.Count);
        Assert.Equal(EntryKind.Reversal, r.Kind);
        Assert.Equal(1, r.ReversesNo);
        Assert.True(b.IsReversed(1));
        Assert.Equal(0, b.BalanceOf(WellKnown.Cash, new DateOnly(2026, 5, 2)));
        Assert.Throws<InvalidOperationException>(() => b.Reverse(1, new DateOnly(2026, 5, 3), "二度目"));
        Assert.Throws<InvalidOperationException>(() => b.Reverse(2, new DateOnly(2026, 5, 3), "取消の取消"));
        Assert.Throws<InvalidOperationException>(() => b.Reverse(1, new DateOnly(2026, 5, 3), " "));
    }

    [Fact]
    public void 締めた日までは記入できず_締めは戻せない()
    {
        var b = NewBook();
        b.Lock(new DateOnly(2026, 5, 31));
        Assert.False(b.Validate(new EntryDraft(May1, "締めた月", [Dr(WellKnown.Cash, 1), Cr(WellKnown.Sales, 1)])).IsValid);
        Assert.True(b.Validate(new EntryDraft(new DateOnly(2026, 6, 1), "次の月", [Dr(WellKnown.Cash, 1), Cr(WellKnown.Sales, 1)])).IsValid);
        Assert.Throws<InvalidOperationException>(() => b.Lock(new DateOnly(2026, 4, 30)));
    }

    [Fact]
    public void 残高のある科目は止められない()
    {
        var b = NewBook();
        b.Post(new EntryDraft(May1, "消耗品", [Dr("5160", 1_000), Cr(WellKnown.OrdinaryDeposit, 1_000)]));
        var acc = b.Accounts.Get("5160");
        Assert.Throws<InvalidOperationException>(() => b.UpdateAccount(acc with { IsActive = false }));
        b.UpdateAccount(b.Accounts.Get("5230") with { IsActive = false });
        Assert.False(b.Validate(new EntryDraft(May1, "広告", [Dr("5230", 1), Cr(WellKnown.Cash, 1)])).IsValid);
    }

    /// <summary>
    /// 複式簿記の性質: どんな仕訳を何件記入しても、試算表は一致し、貸借対照表は「資産 = 負債 + 純資産」になる。
    /// 乱数で作った仕訳で確かめる（性質に基づくテスト）。
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void どんな仕訳を記入しても試算表と貸借対照表は一致する(int seed)
    {
        var b = NewBook();
        var rnd = new Random(seed);
        var codes = b.Accounts.Where(a => a.Group != StatementGroup.Closing).Select(a => a.Code).ToArray();
        for (int i = 0; i < 300; i++)
        {
            int n = rnd.Next(1, 4);
            var lines = new List<JournalLine>();
            long total = 0;
            for (int k = 0; k < n; k++)
            {
                long amt = rnd.Next(1, 500_000);
                total += amt;
                lines.Add(Dr(codes[rnd.Next(codes.Length)], amt));
            }
            // 貸方は 1〜2 行に分ける
            long first = rnd.Next(1, (int)Math.Min(total, int.MaxValue));
            if (rnd.Next(2) == 0 || first == total) lines.Add(Cr(codes[rnd.Next(codes.Length)], total));
            else { lines.Add(Cr(codes[rnd.Next(codes.Length)], first)); lines.Add(Cr(codes[rnd.Next(codes.Length)], total - first)); }
            var date = b.Period.Start.AddDays(rnd.Next(0, 365));
            b.Post(new EntryDraft(date, $"取引{i}", lines));
        }
        var tb = TrialBalance.Build(b, Stage.AfterAdjustment);
        Assert.True(tb.IsBalanced);
        var bs = BalanceSheet.Build(b);
        Assert.True(bs.IsBalanced, $"資産 {bs.TotalAssets} / 負債+純資産 {bs.TotalLiabilitiesAndEquity}");
        var ws = Worksheet.Build(b);
        Assert.True(ws.IsConsistent);
        Assert.Equal(IncomeStatement.Build(b).NetIncome, ws.NetIncomeFromPl);
        Assert.True(HashChain.Verify(b.Entries).IsIntact);
    }

    [Fact]
    public void 総勘定元帳は日付順に残高を出し_相手が2つ以上なら諸口()
    {
        var b = NewBook();
        b.Post(new EntryDraft(new DateOnly(2026, 4, 10), "売上", [Dr(WellKnown.Cash, 11_000), Cr(WellKnown.Sales, 10_000), Cr(WellKnown.SuspenseReceivedTax, 1_000)]));
        b.Post(new EntryDraft(new DateOnly(2026, 4, 5), "元入れ", [Dr(WellKnown.Cash, 100_000), Cr(WellKnown.Capital, 100_000)]));
        var gl = GeneralLedger.Build(b, WellKnown.Cash);
        Assert.Equal(2, gl.Rows.Count);
        Assert.Equal("資本金", gl.Rows[0].Counter);
        Assert.Equal(100_000, gl.Rows[0].Balance);
        Assert.Equal("諸口", gl.Rows[1].Counter);
        Assert.Equal(111_000, gl.EndingBalance);
    }

    [Theory]
    [InlineData(1_100, 1_000, 100)]
    [InlineData(1_099, 1_000, 99)]
    [InlineData(108, 99, 9)]
    [InlineData(0, 0, 0)]
    public void 税込みの金額を本体と消費税に分ける(long gross, long net, long tax)
    {
        Assert.Equal((net, tax), Money.SplitTaxIncluded(gross, 10));
    }

    [Theory]
    [InlineData("1,200", 1200)]
    [InlineData("１２００円", 1200)]
    [InlineData("△500", -500)]
    [InlineData("¥3,000", 3000)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void 金額の文字を読む(string text, int? expected) => Assert.Equal((long?)expected, Money.Parse(text));

    [Fact]
    public void 金額は簿記の書き方で表示する()
    {
        Assert.Equal("1,234 円", Money.Yen(1234));
        Assert.Equal("△1,234 円", Money.Yen(-1234));
        Assert.Equal("1.2 億円", Money.Compact(123_456_789));
        Assert.Equal("3,457 万円", Money.Compact(34_567_000));
    }
}
