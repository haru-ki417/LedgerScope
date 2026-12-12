using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;

namespace LedgerScope.Core.Reports;

/// <summary>合計残高試算表の 1 行</summary>
public sealed record TrialBalanceRow(Account Account, long DebitTotal, long CreditTotal)
{
    public long DebitBalance => Math.Max(0, DebitTotal - CreditTotal);
    public long CreditBalance => Math.Max(0, CreditTotal - DebitTotal);

    /// <summary>ふつうと逆の側に残高がある（現金の貸方残高など。記入の誤りのことが多い）</summary>
    public bool IsAbnormal => Account.NormalSide == Side.Debit ? CreditBalance > 0 : DebitBalance > 0;
}

/// <summary>
/// 合計残高試算表。すべての勘定の借方合計・貸方合計・残高を並べる。
/// 複式簿記では、どの仕訳も借方と貸方が同じ金額なので、合計どうし・残高どうしは必ず一致する。
/// </summary>
public sealed class TrialBalance
{
    private TrialBalance(Stage stage, DateOnly asOf, IReadOnlyList<TrialBalanceRow> rows)
    {
        Stage = stage;
        AsOf = asOf;
        Rows = rows;
    }

    public Stage Stage { get; }
    public DateOnly AsOf { get; }
    public IReadOnlyList<TrialBalanceRow> Rows { get; }

    public long DebitTotal => Rows.Sum(r => r.DebitTotal);
    public long CreditTotal => Rows.Sum(r => r.CreditTotal);
    public long DebitBalanceTotal => Rows.Sum(r => r.DebitBalance);
    public long CreditBalanceTotal => Rows.Sum(r => r.CreditBalance);
    public bool IsBalanced => DebitTotal == CreditTotal && DebitBalanceTotal == CreditBalanceTotal;

    public static TrialBalance Build(Book book, Stage stage, DateOnly? asOf = null)
    {
        var to = asOf ?? book.Period.End;
        var totals = Balances.Collect(book, stage, null, to);
        var rows = book.Accounts
            .Where(a => totals.ContainsKey(a.Code))
            .Select(a => new TrialBalanceRow(a, totals[a.Code].Debit, totals[a.Code].Credit))
            .ToList();
        return new TrialBalance(stage, to, rows);
    }
}
