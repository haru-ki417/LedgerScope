using System.Globalization;
using System.Text;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;

namespace LedgerScope.Core.Import;

/// <summary>銀行の入出金明細の 1 行</summary>
/// <param name="Line">CSV の何行目か</param>
/// <param name="Date">日付</param>
/// <param name="Description">摘要（相手の名前など）</param>
/// <param name="Withdrawal">出金</param>
/// <param name="Deposit">入金</param>
/// <param name="Balance">残高（ない明細もある）</param>
public sealed record BankRow(int Line, DateOnly Date, string Description, long Withdrawal, long Deposit, long? Balance)
{
    public long Amount => Withdrawal > 0 ? Withdrawal : Deposit;
    public bool IsWithdrawal => Withdrawal > 0;
}

/// <summary>摘要に含まれる言葉で、相手の科目を決める決まり</summary>
/// <param name="Keyword">摘要に含まれる言葉（全角・半角、大文字・小文字は区別しない）</param>
/// <param name="AccountCode">相手の科目</param>
/// <param name="TaxIncluded">税込みの金額として、消費税を分けるか</param>
public sealed record MatchRule(string Keyword, string AccountCode, bool TaxIncluded = false);

/// <summary>読み込んだ結果。読めなかった行は Problems に理由を入れる。</summary>
public sealed record BankParseResult(IReadOnlyList<BankRow> Rows, IReadOnlyList<string> Problems, string? Format);

/// <summary>
/// 銀行の入出金明細（CSV）を読み、仕訳の下書きにする。
/// 列の名前（日付・摘要・出金・入金・残高）から列を探すので、銀行ごとの並びの違いに対応できる。
/// 文字コード（Shift_JIS / UTF-8）はブラウザー側で読み分けてから渡す。
/// </summary>
public static class BankStatement
{
    private static readonly string[] DateNames = ["日付", "取引日", "年月日", "お取引日", "取扱日", "date"];
    private static readonly string[] DescNames = ["摘要", "お取引内容", "取引内容", "内容", "明細", "お取引先", "description", "memo"];
    private static readonly string[] OutNames = ["出金", "お引出し", "お引出", "引出", "支払", "出金額", "お支払金額", "withdrawal", "debit"];
    private static readonly string[] InNames = ["入金", "お預入れ", "お預入", "預入", "入金額", "お預り金額", "deposit", "credit"];
    private static readonly string[] AmountNames = ["金額", "amount"];
    private static readonly string[] BalanceNames = ["残高", "差引残高", "balance"];

    public static BankParseResult Parse(string csv)
    {
        var records = Csv.Read(csv);
        var problems = new List<string>();
        int header = -1;
        int cDate = -1, cDesc = -1, cOut = -1, cIn = -1, cAmt = -1, cBal = -1;
        for (int i = 0; i < Math.Min(records.Count, 30) && header < 0; i++)
        {
            var r = records[i].Select(Norm).ToList();
            cDate = Find(r, DateNames);
            cDesc = Find(r, DescNames);
            cOut = Find(r, OutNames);
            cIn = Find(r, InNames);
            cAmt = Find(r, AmountNames);
            cBal = Find(r, BalanceNames);
            if (cDate >= 0 && cDesc >= 0 && ((cOut >= 0 && cIn >= 0) || cAmt >= 0)) header = i;
        }
        if (header < 0) return new BankParseResult([], ["列の名前（日付・摘要・出金・入金、または金額）が見つかりませんでした。明細の 1 行目に列の名前がある CSV を選んでください。"], null);

        var rows = new List<BankRow>();
        for (int i = header + 1; i < records.Count; i++)
        {
            var rec = records[i];
            if (rec.All(string.IsNullOrWhiteSpace)) continue;
            string Cell(int c) => c >= 0 && c < rec.Count ? rec[c].Trim() : "";
            int lineNo = i + 1;
            if (!TryDate(Cell(cDate), out var date)) { problems.Add($"{lineNo} 行目: 日付「{Cell(cDate)}」を読めませんでした。"); continue; }
            long wd, dp;
            if (cOut >= 0 && cIn >= 0)
            {
                wd = Money.Parse(Cell(cOut)) ?? 0;
                dp = Money.Parse(Cell(cIn)) ?? 0;
            }
            else
            {
                long amt = Money.Parse(Cell(cAmt)) ?? 0;
                wd = amt < 0 ? -amt : 0;
                dp = amt > 0 ? amt : 0;
            }
            if (wd < 0 || dp < 0 || (wd > 0 && dp > 0)) { problems.Add($"{lineNo} 行目: 出金と入金を読み分けられませんでした。"); continue; }
            if (wd == 0 && dp == 0) { problems.Add($"{lineNo} 行目: 金額が 0 なので飛ばしました。"); continue; }
            long? bal = Money.Parse(Cell(cBal));
            rows.Add(new BankRow(lineNo, date, Cell(cDesc), wd, dp, bal));
        }
        string format = cOut >= 0 ? "出金・入金の列" : "金額の列（マイナスが出金）";
        return new BankParseResult(rows, problems, format);
    }

    /// <summary>決まりに当てはめて、相手の科目を選ぶ（当てはまらなければ null）</summary>
    public static MatchRule? Match(BankRow row, IEnumerable<MatchRule> rules)
    {
        string d = Norm(row.Description);
        return rules.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Keyword) && d.Contains(Norm(r.Keyword), StringComparison.Ordinal));
    }

    /// <summary>明細の 1 行を仕訳の下書きにする（出金: 相手 / 預金、入金: 預金 / 相手）</summary>
    public static EntryDraft ToDraft(Book book, BankRow row, string bankAccount, string counterAccount, bool taxIncluded)
    {
        var lines = new List<JournalLine>();
        long amount = row.Amount;
        var counter = book.Accounts.Get(counterAccount);
        bool split = taxIncluded && book.TaxRatePercent > 0 && counter.Category is AccountCategory.Expense or AccountCategory.Revenue or AccountCategory.Asset;
        if (row.IsWithdrawal)
        {
            if (split)
            {
                var (net, tax) = Money.SplitTaxIncluded(amount, book.TaxRatePercent);
                lines.Add(JournalLine.Dr(counterAccount, net));
                if (tax > 0) lines.Add(JournalLine.Dr(WellKnown.SuspensePaidTax, tax));
            }
            else lines.Add(JournalLine.Dr(counterAccount, amount));
            lines.Add(JournalLine.Cr(bankAccount, amount));
        }
        else
        {
            lines.Add(JournalLine.Dr(bankAccount, amount));
            if (split)
            {
                var (net, tax) = Money.SplitTaxIncluded(amount, book.TaxRatePercent);
                lines.Add(JournalLine.Cr(counterAccount, net));
                if (tax > 0) lines.Add(JournalLine.Cr(WellKnown.SuspenseReceivedTax, tax));
            }
            else lines.Add(JournalLine.Cr(counterAccount, amount));
        }
        string desc = string.IsNullOrWhiteSpace(row.Description) ? (row.IsWithdrawal ? "口座から出金" : "口座へ入金") : row.Description;
        if (desc.Length > Book.MaxDescription) desc = desc[..Book.MaxDescription];
        return new EntryDraft(row.Date, desc, lines, EntryKind.Normal, "銀行明細");
    }

    /// <summary>はじめから入っている決まり（よくある摘要）</summary>
    public static IReadOnlyList<MatchRule> DefaultRules(AccountPresets.Kind kind) =>
    [
        new("家賃", "5170", TaxIncluded: false),
        new("ヤチン", "5170", TaxIncluded: false),
        new("デンキ", "5150", TaxIncluded: true),
        new("スイドウ", "5150", TaxIncluded: true),
        new("エヌ・テイ・テイ", "5140", TaxIncluded: true),
        new("キユウヨ", "5100"),
        new("電気", "5150", TaxIncluded: true),
        new("ガス", "5150", TaxIncluded: true),
        new("水道", "5150", TaxIncluded: true),
        new("NTT", "5140", TaxIncluded: true),
        new("ソフトバンク", "5140", TaxIncluded: true),
        new("ドコモ", "5140", TaxIncluded: true),
        new("給与", "5100"),
        new("給料", "5100"),
        new("社会保険", "5110"),
        new("手数料", "5210", TaxIncluded: true),
        new("テスウリヨウ", "5210", TaxIncluded: true),
        new("保険", "5190"),
        .. kind == AccountPresets.Kind.Clinic
            ? new MatchRule[] { new("社保", WellKnown.AccountsReceivable), new("国保", WellKnown.AccountsReceivable), new("支払基金", WellKnown.AccountsReceivable), new("薬品", WellKnown.AccountsPayable), new("検査", "5030", TaxIncluded: true) }
            : [new("仕入", WellKnown.AccountsPayable), new("売上", WellKnown.AccountsReceivable)],
    ];

    // ---------------------------------------------------------------- 下回り

    /// <summary>比べやすいように、全角を半角に、英字を大文字に、空白を取る</summary>
    public static string Norm(string s) => s.Normalize(NormalizationForm.FormKC).ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal).Replace("　", "", StringComparison.Ordinal);

    private static int Find(List<string> header, string[] names)
    {
        // 完全に一致する列を先に、なければ名前を含む列
        foreach (var n in names.Select(Norm)) { int i = header.IndexOf(n); if (i >= 0) return i; }
        foreach (var n in names.Select(Norm)) { int i = header.FindIndex(h => h.Contains(n, StringComparison.Ordinal)); if (i >= 0) return i; }
        return -1;
    }

    public static bool TryDate(string text, out DateOnly date)
    {
        date = default;
        var t = text.Normalize(NormalizationForm.FormKC).Trim().Replace("年", "/", StringComparison.Ordinal).Replace("月", "/", StringComparison.Ordinal).Replace("日", "", StringComparison.Ordinal).Replace('-', '/').Replace('.', '/');
        int offset = 0;
        if (t.StartsWith("令和", StringComparison.Ordinal)) { offset = 2018; t = t[2..]; }
        else if (t.StartsWith('R') || t.StartsWith('r')) { offset = 2018; t = t[1..]; }
        if (t.Length == 8 && t.All(char.IsAsciiDigit)) t = $"{t[..4]}/{t[4..6]}/{t[6..]}";
        var parts = t.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int y)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int d)) return false;
        y += offset;
        if (y < 100 && offset == 0) y += 2000;
        if (y < 1900 || y > 2200 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        date = new DateOnly(y, m, d);
        return true;
    }
}

/// <summary>CSV の読み書き（"" で囲んだ中のカンマ・改行・"" に対応）</summary>
public static class Csv
{
    public static List<List<string>> Read(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': quoted = true; break;
                case ',': row.Add(cell.ToString()); cell.Clear(); break;
                case '\r': break;
                case '\n': row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = []; break;
                case '﻿' when i == 0: break;
                default: cell.Append(c); break;
            }
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    public static string Escape(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;

    /// <summary>
    /// 文字の欄を書き出す。Excel で開いたときに式として動かないよう、=・+・-・@ で始まる文字の前に ' を付ける（CSV インジェクション対策）。
    /// </summary>
    public static string Text(string s) => Escape(s.Length > 0 && "=+-@\t\r".Contains(s[0], StringComparison.Ordinal) ? "'" + s : s);

    public static string Line(IEnumerable<string> cells) => string.Join(",", cells.Select(Escape));
}
