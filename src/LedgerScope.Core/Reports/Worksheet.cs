using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;

namespace LedgerScope.Core.Reports;

/// <summary>精算表の 1 行（8 桁精算表の 4 組の借方・貸方）</summary>
public sealed record WorksheetRow(
    Account Account,
    long TrialDebit, long TrialCredit,
    long AdjustDebit, long AdjustCredit,
    long PlDebit, long PlCredit,
    long BsDebit, long BsCredit);

/// <summary>
/// 8 桁精算表。決算整理前の試算表に、決算整理（修正記入）を足して、
/// 損益計算書の欄と貸借対照表の欄に分ける。両方の欄の差が、同じ当期純利益になる。
/// </summary>
public sealed class Worksheet
{
    private Worksheet(IReadOnlyList<WorksheetRow> rows) => Rows = rows;

    public IReadOnlyList<WorksheetRow> Rows { get; }

    public long TrialDebit => Rows.Sum(r => r.TrialDebit);
    public long TrialCredit => Rows.Sum(r => r.TrialCredit);
    public long AdjustDebit => Rows.Sum(r => r.AdjustDebit);
    public long AdjustCredit => Rows.Sum(r => r.AdjustCredit);
    public long PlDebit => Rows.Sum(r => r.PlDebit);
    public long PlCredit => Rows.Sum(r => r.PlCredit);
    public long BsDebit => Rows.Sum(r => r.BsDebit);
    public long BsCredit => Rows.Sum(r => r.BsCredit);

    /// <summary>損益計算書の欄の差（貸方 − 借方）。プラスなら当期純利益、マイナスなら当期純損失</summary>
    public long NetIncomeFromPl => PlCredit - PlDebit;

    /// <summary>貸借対照表の欄の差（借方 − 貸方）。損益計算書の欄の差と必ず同じになる</summary>
    public long NetIncomeFromBs => BsDebit - BsCredit;

    public bool IsConsistent => TrialDebit == TrialCredit && AdjustDebit == AdjustCredit && NetIncomeFromPl == NetIncomeFromBs;

    public static Worksheet Build(Book book)
    {
        var before = Balances.Collect(book, Stage.BeforeAdjustment);
        var adjust = Balances.AdjustmentsOnly(book);
        var rows = new List<WorksheetRow>();
        foreach (var a in book.Accounts.Where(a => a.Group != StatementGroup.Closing && (before.ContainsKey(a.Code) || adjust.ContainsKey(a.Code))))
        {
            var b = before.GetValueOrDefault(a.Code);
            var j = adjust.GetValueOrDefault(a.Code);
            long trialNet = b.Net; // 借方プラス
            long afterNet = trialNet + j.Net;
            long dr = Math.Max(0, afterNet), cr = Math.Max(0, -afterNet);
            rows.Add(new WorksheetRow(
                a,
                Math.Max(0, trialNet), Math.Max(0, -trialNet),
                j.Debit, j.Credit,
                a.IsIncomeStatement ? dr : 0, a.IsIncomeStatement ? cr : 0,
                a.IsIncomeStatement ? 0 : dr, a.IsIncomeStatement ? 0 : cr));
        }
        return new Worksheet(rows);
    }
}
