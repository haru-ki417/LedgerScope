using System.Globalization;
using System.Net;
using System.Text;
using LedgerScope.Core;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;

namespace LedgerScope.Web.State;

/// <summary>財務諸表のレポート（HTML 1 つ。印刷して PDF にできる）</summary>
public static class Reports
{
    private static string H(string s) => WebUtility.HtmlEncode(s);

    public static string FinancialStatements(Book book)
    {
        var pl = IncomeStatement.Build(book);
        var bs = BalanceSheet.Build(book);
        var tb = TrialBalance.Build(book, Stage.AfterAdjustment);
        var chain = HashChain.Verify(book.Entries);
        bool clinic = book.Industry == AccountPresets.Kind.Clinic;
        bool adjusted = book.Entries.Any(e => e.Kind == EntryKind.Adjusting);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append(CultureInfo.InvariantCulture, $"<title>{H(book.CompanyName)} 財務諸表</title>");
        sb.Append("""
<style>
@page { size: A4; margin: 16mm 14mm; }
body { font: 10.5pt/1.6 "BIZ UDPGothic","Hiragino Sans","Yu Gothic",sans-serif; color: #1d2126; margin: 0 auto; max-width: 820px; padding: 24px; }
h1 { font-size: 17pt; margin: 0 0 2px; } h2 { font-size: 12.5pt; margin: 22px 0 6px; border-bottom: 2px solid #2f5bd3; padding-bottom: 3px; }
.meta { color: #646a72; font-size: 9.5pt; }
table { width: 100%; border-collapse: collapse; } td, th { padding: 3px 8px; border-bottom: 1px solid #e3e0d7; }
th { text-align: left; font-size: 9pt; color: #646a72; } .num { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
.sub td { font-weight: 700; background: #f5f4ef; } .total td { font-weight: 700; border-top: 1px solid #999; } .i1 { padding-left: 22px; } .i2 { padding-left: 38px; color: #646a72; }
.cols { display: grid; grid-template-columns: 1fr 1fr; gap: 24px; } .neg { color: #c2362f; }
.note { background: #fff6e0; padding: 8px 12px; border-radius: 6px; font-size: 9.5pt; margin: 10px 0; }
.foot { margin-top: 28px; font-size: 8.5pt; color: #646a72; border-top: 1px solid #e3e0d7; padding-top: 8px; word-break: break-all; }
h2, table { break-inside: avoid; } tr { break-inside: avoid; }
@media (max-width: 700px) { .cols { grid-template-columns: 1fr; } }
</style></head><body>
""");
        sb.Append(CultureInfo.InvariantCulture, $"<h1>{H(book.CompanyName)} 財務諸表</h1><div class=\"meta\">{H(book.Period.Label)}　・　{H(book.Industry.Label())}</div>");
        if (!adjusted) sb.Append("<div class=\"note\">決算整理が記入されていないため、仮の数字です。</div>");

        sb.Append("<h2>損益計算書</h2><table>");
        foreach (var l in pl.Lines(clinic))
        {
            string cls = l.IsSubtotal ? "total" : l.Code is null ? "sub" : "";
            string indent = l.IsSubtotal || l.Code is null ? "" : $"i{l.Indent}";
            string amount = l.Code is null && !l.IsSubtotal ? "" : Money.Num(l.Amount);
            sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"{cls}\"><td class=\"{indent}\">{H(l.Label)}</td><td class=\"num{(l.Amount < 0 && l.IsSubtotal ? " neg" : "")}\">{amount}</td></tr>");
        }
        sb.Append("</table>");

        sb.Append(CultureInfo.InvariantCulture, $"<h2>貸借対照表（{bs.AsOf:yyyy年M月d日}現在）</h2><div class=\"cols\"><table>");
        sb.Append("<tr class=\"sub\"><td>資産の部</td><td></td></tr>");
        foreach (var sec in new[] { bs.CurrentAssets, bs.FixedAssets })
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td><b>{H(sec.Title)}</b></td><td></td></tr>");
            foreach (var l in sec.Lines) sb.Append(CultureInfo.InvariantCulture, $"<tr><td class=\"i{l.Indent}\">{H(l.Label)}</td><td class=\"num\">{Money.Num(l.Amount)}</td></tr>");
        }
        sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"total\"><td>資産合計</td><td class=\"num\">{Money.Num(bs.TotalAssets)}</td></tr></table><table>");
        sb.Append("<tr class=\"sub\"><td>負債の部</td><td></td></tr>");
        foreach (var sec in new[] { bs.CurrentLiabilities, bs.LongTermLiabilities }.Where(s => s.Lines.Count > 0))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td><b>{H(sec.Title)}</b></td><td></td></tr>");
            foreach (var l in sec.Lines) sb.Append(CultureInfo.InvariantCulture, $"<tr><td class=\"i1\">{H(l.Label)}</td><td class=\"num\">{Money.Num(l.Amount)}</td></tr>");
        }
        sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"total\"><td>負債合計</td><td class=\"num\">{Money.Num(bs.TotalLiabilities)}</td></tr>");
        sb.Append("<tr class=\"sub\"><td>純資産の部</td><td></td></tr>");
        foreach (var l in bs.Equity.Lines) sb.Append(CultureInfo.InvariantCulture, $"<tr><td class=\"i1\">{H(l.Label)}</td><td class=\"num\">{Money.Num(l.Amount)}</td></tr>");
        sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"total\"><td>純資産合計</td><td class=\"num\">{Money.Num(bs.TotalEquity)}</td></tr>");
        sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"total\"><td>負債・純資産合計</td><td class=\"num\">{Money.Num(bs.TotalLiabilitiesAndEquity)}</td></tr></table></div>");

        sb.Append("<h2>決算整理後残高試算表</h2><table><tr><th>勘定科目</th><th class=\"num\">借方残高</th><th class=\"num\">貸方残高</th></tr>");
        foreach (var r in tb.Rows.Where(r => r.DebitBalance != 0 || r.CreditBalance != 0))
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td>{H(r.Account.Name)}</td><td class=\"num\">{Money.NumOrBlank(r.DebitBalance)}</td><td class=\"num\">{Money.NumOrBlank(r.CreditBalance)}</td></tr>");
        sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"total\"><td>合計</td><td class=\"num\">{Money.Num(tb.DebitBalanceTotal)}</td><td class=\"num\">{Money.Num(tb.CreditBalanceTotal)}</td></tr></table>");

        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"foot\">作成: LedgerScope ／ {DateTime.Now:yyyy年M月d日 HH:mm} ／ 仕訳 {book.Entries.Count} 件 ／ ");
        sb.Append(chain.IsIntact ? "改ざんの検知: すべての仕訳の指紋が一致" : "改ざんの検知: 一致しない仕訳あり");
        sb.Append(CultureInfo.InvariantCulture, $"<br>最後の仕訳の指紋（SHA-256）: {book.LastHash}</div>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
