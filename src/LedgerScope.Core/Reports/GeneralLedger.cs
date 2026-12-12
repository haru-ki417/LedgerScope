using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;

namespace LedgerScope.Core.Reports;

/// <summary>総勘定元帳の 1 行</summary>
/// <param name="Date">日付</param>
/// <param name="EntryNo">仕訳番号</param>
/// <param name="Description">摘要</param>
/// <param name="Counter">相手の勘定（2 つ以上なら「諸口」）</param>
/// <param name="Debit">借方の金額</param>
/// <param name="Credit">貸方の金額</param>
/// <param name="Balance">この行までの残高（ふつうの側がプラス）</param>
/// <param name="Kind">仕訳の種類</param>
/// <param name="IsReversed">あとで取り消された仕訳か</param>
public sealed record LedgerRow(DateOnly Date, int EntryNo, string Description, string Counter, long Debit, long Credit, long Balance, EntryKind Kind, bool IsReversed);

/// <summary>総勘定元帳（1 つの勘定の動きを、日付の順に並べたもの）</summary>
public sealed class GeneralLedger
{
    private GeneralLedger(Account account, IReadOnlyList<LedgerRow> rows)
    {
        Account = account;
        Rows = rows;
    }

    public Account Account { get; }
    public IReadOnlyList<LedgerRow> Rows { get; }
    public long DebitTotal => Rows.Sum(r => r.Debit);
    public long CreditTotal => Rows.Sum(r => r.Credit);
    public long EndingBalance => Rows.Count == 0 ? 0 : Rows[^1].Balance;

    public static GeneralLedger Build(Book book, string code, Stage stage = Stage.All)
    {
        var account = book.Accounts.Get(code);
        var rows = new List<LedgerRow>();
        long balance = 0;
        foreach (var e in Balances.Entries(book, stage).Where(e => e.Touches(code)).OrderBy(e => e.Date).ThenBy(e => e.No))
        {
            foreach (var line in e.Lines.Where(l => l.AccountCode == code))
            {
                long dr = line.Side == Side.Debit ? line.Amount : 0;
                long cr = line.Side == Side.Credit ? line.Amount : 0;
                balance += account.NormalSide == Side.Debit ? dr - cr : cr - dr;
                var counters = e.Lines.Where(l => l.Side != line.Side).Select(l => l.AccountCode).Distinct().ToList();
                string counter = counters.Count == 1 ? book.Accounts.Get(counters[0]).Name : "諸口";
                rows.Add(new LedgerRow(e.Date, e.No, e.Description, counter, dr, cr, balance, e.Kind, book.IsReversed(e.No)));
            }
        }
        return new GeneralLedger(account, rows);
    }
}
