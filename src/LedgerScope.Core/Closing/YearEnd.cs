using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;

namespace LedgerScope.Core.Closing;

/// <summary>
/// 決算振替と、次の期への繰り越し。
/// ① 収益の勘定を「損益」へ ② 費用の勘定を「損益」へ ③ 「損益」の残り（当期純利益）を繰越利益剰余金へ。
/// これで収益・費用の勘定は 0 になり、貸借対照表の勘定の残高だけが次の期へ残る。
/// </summary>
public static class YearEnd
{
    public const string SourceName = "決算振替";

    public static IReadOnlyList<EntryDraft> ClosingEntries(Book book)
    {
        if (book.IsClosed) throw new InvalidOperationException("決算振替はもう済んでいます。");
        var totals = Balances.Collect(book, Stage.AfterAdjustment);
        var date = book.Period.End;
        var list = new List<EntryDraft>();

        EntryDraft? Transfer(AccountCategory category, string description)
        {
            var lines = new List<JournalLine>();
            long toSummary = 0; // 「損益」に入れる額（貸方プラス）
            foreach (var a in book.Accounts.Where(a => a.Category == category && a.IsIncomeStatement))
            {
                long net = totals.GetValueOrDefault(a.Code).Net; // 借方プラス
                if (net == 0) continue;
                // 残高と逆の側に同じ額を記入して 0 にする
                lines.Add(net > 0 ? JournalLine.Cr(a.Code, net) : JournalLine.Dr(a.Code, -net));
                toSummary -= net;
            }
            if (lines.Count == 0) return null;
            lines.Add(toSummary > 0 ? JournalLine.Cr(WellKnown.IncomeSummary, toSummary) : JournalLine.Dr(WellKnown.IncomeSummary, -toSummary));
            return new EntryDraft(date, description, [.. lines.OrderBy(l => l.Side)], EntryKind.Closing, SourceName);
        }

        if (Transfer(AccountCategory.Revenue, "収益の勘定を損益へ振り替える") is { } r) list.Add(r);
        if (Transfer(AccountCategory.Expense, "費用の勘定を損益へ振り替える") is { } x) list.Add(x);

        long netIncome = IncomeStatement.Build(book, Stage.AfterAdjustment).NetIncome;
        if (netIncome > 0)
            list.Add(new EntryDraft(date, "当期純利益を繰越利益剰余金へ振り替える", [JournalLine.Dr(WellKnown.IncomeSummary, netIncome), JournalLine.Cr(WellKnown.RetainedEarnings, netIncome)], EntryKind.Closing, SourceName));
        else if (netIncome < 0)
            list.Add(new EntryDraft(date, "当期純損失を繰越利益剰余金へ振り替える", [JournalLine.Dr(WellKnown.RetainedEarnings, -netIncome), JournalLine.Cr(WellKnown.IncomeSummary, -netIncome)], EntryKind.Closing, SourceName));
        return list;
    }

    /// <summary>決算振替をすべて記入する</summary>
    public static IReadOnlyList<JournalEntry> Close(Book book)
    {
        var drafts = ClosingEntries(book);
        // 1 つでも記入できなければ、何も記入しない
        foreach (var d in drafts)
        {
            var v = book.Validate(d);
            if (!v.IsValid) throw new InvalidOperationException(string.Join(Environment.NewLine, v.Errors));
        }
        return [.. drafts.Select(book.Post)];
    }

    /// <summary>決算振替を取り消して、仕訳を足せる状態に戻す（振替の仕訳を、取消仕訳で打ち消す）</summary>
    public static IReadOnlyList<JournalEntry> Reopen(Book book, string reason)
    {
        var closing = book.Entries.Where(e => e.Kind == EntryKind.Closing && !book.IsReversed(e.No)).OrderByDescending(e => e.No).ToList();
        if (closing.Count == 0) throw new InvalidOperationException("決算振替はまだ記入されていません。");
        return [.. closing.Select(e => book.Reverse(e.No, book.Period.End, reason))];
    }

    /// <summary>
    /// 次の期の帳簿を作る。貸借対照表の勘定の期末残高を、開始仕訳として入れる。
    /// reverseAccruals が true なら、経過勘定の再振替仕訳（期首に、決算整理の逆を記入）も入れる。
    /// </summary>
    public static Book CarryForward(Book book, bool reverseAccruals = true, TimeProvider? time = null)
    {
        if (!book.IsClosed) throw new InvalidOperationException("先に決算振替を済ませてください。");
        var next = new Book(book.CompanyName, book.Industry, book.Period.Next(), book.Accounts, time) { TaxRatePercent = book.TaxRatePercent };
        var totals = Balances.Collect(book, Stage.All);
        var lines = new List<JournalLine>();
        foreach (var a in book.Accounts.Where(a => a.IsBalanceSheet))
        {
            long net = totals.GetValueOrDefault(a.Code).Net;
            if (net > 0) lines.Add(JournalLine.Dr(a.Code, net));
            else if (net < 0) lines.Add(JournalLine.Cr(a.Code, -net));
        }
        if (lines.Count >= 2)
            next.Post(new EntryDraft(next.Period.Start, "前期繰越", [.. lines.OrderBy(l => l.Side).ThenBy(l => l.AccountCode, StringComparer.Ordinal)], EntryKind.Opening, "繰越"));

        if (reverseAccruals)
        {
            string[] accrualAccounts = [WellKnown.PrepaidExpenses, WellKnown.AccruedExpenses, WellKnown.UnearnedRevenue, WellKnown.AccruedRevenue];
            foreach (var e in book.Entries.Where(e => e.Kind == EntryKind.Adjusting && !book.IsReversed(e.No) && e.Lines.Any(l => accrualAccounts.Contains(l.AccountCode))))
            {
                next.Post(new EntryDraft(next.Period.Start, $"再振替: {e.Description}", [.. e.Lines.Select(l => l.Flipped())], EntryKind.Normal, "再振替"));
            }
        }
        return next;
    }
}
