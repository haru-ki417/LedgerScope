using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;

namespace LedgerScope.Core.Reports;

/// <summary>どこまでの仕訳を数えるか</summary>
public enum Stage
{
    /// <summary>決算整理前（開始仕訳と期中の仕訳）</summary>
    BeforeAdjustment,
    /// <summary>決算整理後（決算整理仕訳まで。決算振替は含めない。財務諸表はこれで作る）</summary>
    AfterAdjustment,
    /// <summary>決算振替まですべて</summary>
    All,
}

public static class StageText
{
    public static string Label(this Stage s) => s switch
    {
        Stage.BeforeAdjustment => "決算整理前",
        Stage.AfterAdjustment => "決算整理後",
        _ => "決算振替後",
    };
}

/// <summary>勘定ごとの借方合計・貸方合計</summary>
public readonly record struct Totals(long Debit, long Credit)
{
    /// <summary>借方をプラスにした残高</summary>
    public long Net => Debit - Credit;

    /// <summary>その勘定のふつうの側をプラスにした残高（資産なら借方残、負債なら貸方残がプラス）</summary>
    public long BalanceFor(Account a) => a.NormalSide == Side.Debit ? Net : -Net;
}

/// <summary>帳簿から、勘定ごとの合計を集める</summary>
public static class Balances
{
    public static bool Includes(Book book, JournalEntry e, Stage stage) => book.EffectiveKind(e) switch
    {
        EntryKind.Adjusting => stage != Stage.BeforeAdjustment,
        EntryKind.Closing => stage == Stage.All,
        _ => true,
    };

    public static IEnumerable<JournalEntry> Entries(Book book, Stage stage, DateOnly? from = null, DateOnly? to = null) =>
        book.Entries.Where(e => Includes(book, e, stage) && (from is null || e.Date >= from) && (to is null || e.Date <= to));

    public static Dictionary<string, Totals> Collect(Book book, Stage stage, DateOnly? from = null, DateOnly? to = null)
    {
        var d = new Dictionary<string, Totals>(StringComparer.Ordinal);
        foreach (var e in Entries(book, stage, from, to))
        {
            foreach (var l in e.Lines)
            {
                d.TryGetValue(l.AccountCode, out var t);
                d[l.AccountCode] = l.Side == Side.Debit ? t with { Debit = t.Debit + l.Amount } : t with { Credit = t.Credit + l.Amount };
            }
        }
        return d;
    }

    /// <summary>勘定の残高（ふつうの側がプラス）</summary>
    public static long Of(Book book, string code, Stage stage, DateOnly? to = null)
    {
        var t = Collect(book, stage, null, to).GetValueOrDefault(code);
        return t.BalanceFor(book.Accounts.Get(code));
    }

    /// <summary>決算整理仕訳だけの合計（精算表の「修正記入」の欄）</summary>
    public static Dictionary<string, Totals> AdjustmentsOnly(Book book)
    {
        var d = new Dictionary<string, Totals>(StringComparer.Ordinal);
        foreach (var e in book.Entries.Where(e => book.EffectiveKind(e) == EntryKind.Adjusting))
        {
            foreach (var l in e.Lines)
            {
                d.TryGetValue(l.AccountCode, out var t);
                d[l.AccountCode] = l.Side == Side.Debit ? t with { Debit = t.Debit + l.Amount } : t with { Credit = t.Credit + l.Amount };
            }
        }
        return d;
    }
}
