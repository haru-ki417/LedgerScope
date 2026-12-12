using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Import;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;

namespace LedgerScope.Core.Io;

/// <summary>
/// ほかのアプリとのやりとり。
/// ・財務データ（scope.financials）: 決算整理後の勘定の残高。HospitalScope で経営分析に使う。
/// ・仕訳（scope.journal）: CapexScope などが作った仕訳の下書き。科目は名前で合わせる。
/// ・CSV: 仕訳帳と試算表（Excel で文字化けしないよう、先頭に BOM を付けた UTF-8）。
/// </summary>
public static class Exchange
{
    public const string FinancialsFormat = "scope.financials";
    public const string JournalFormat = "scope.journal";

    public static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    // ---------------------------------------------------------------- 財務データ

    public static string ExportFinancials(Book book)
    {
        var totals = Balances.Collect(book, Stage.AfterAdjustment);
        var pl = IncomeStatement.Build(book);
        var dto = new FinancialsDto
        {
            Format = FinancialsFormat,
            Version = 1,
            Source = "LedgerScope",
            Company = book.CompanyName,
            Industry = book.Industry == AccountPresets.Kind.Clinic ? "clinic" : "commerce",
            PeriodStart = book.Period.Start,
            PeriodEnd = book.Period.End,
            NetIncome = pl.NetIncome,
            Accounts = [.. book.Accounts.Where(a => a.Group != StatementGroup.Closing && totals.ContainsKey(a.Code))
                .Select(a => new FinancialAccountDto
                {
                    Code = a.Code,
                    Name = a.Name,
                    Category = a.Category.ToString(),
                    Group = a.Group.ToString(),
                    IsContra = a.IsContra,
                    Amount = totals[a.Code].BalanceFor(a),
                })
                .Where(a => a.Amount != 0)],
        };
        return JsonSerializer.Serialize(dto, ExchangeJson.Default.FinancialsDto);
    }

    // ---------------------------------------------------------------- 仕訳の受け取り

    /// <summary>受け取った仕訳。Problems があれば、その仕訳は記入しない。</summary>
    public sealed record ImportedEntry(EntryDraft Draft, IReadOnlyList<string> Problems);

    public static (string Source, IReadOnlyList<ImportedEntry> Entries) ReadJournal(Book book, string json)
    {
        JournalDto? dto;
        try { dto = JsonSerializer.Deserialize(json, ExchangeJson.Default.JournalDto); }
        catch (JsonException ex) { throw new InvalidDataException("仕訳のファイルとして読めませんでした。", ex); }
        if (dto is null || dto.Format != JournalFormat || dto.Entries is null) throw new InvalidDataException("仕訳のファイル（scope.journal）ではありません。");
        var list = new List<ImportedEntry>();
        foreach (var e in dto.Entries.Take(1000))
        {
            var problems = new List<string>();
            var lines = new List<JournalLine>();
            foreach (var l in e.Lines ?? [])
            {
                var acc = (l.Code is not null && book.Accounts.TryGet(l.Code, out var byCode) && byCode.Name == l.Account) ? byCode : book.Accounts.FindByName(l.Account ?? "");
                if (acc is null) { problems.Add($"科目「{l.Account}」がこの帳簿にありません。「勘定科目」で足してから読み込んでください。"); continue; }
                Side side = string.Equals(l.Side, "credit", StringComparison.OrdinalIgnoreCase) || l.Side == "貸方" ? Side.Credit : Side.Debit;
                lines.Add(new JournalLine(acc.Code, side, l.Amount, l.Memo));
            }
            var draft = new EntryDraft(e.Date, e.Description ?? "", lines, e.Adjusting ? EntryKind.Adjusting : EntryKind.Normal, dto.Source ?? "取り込み");
            if (problems.Count == 0) problems.AddRange(book.Validate(draft).Errors);
            list.Add(new ImportedEntry(draft, problems));
        }
        return (dto.Source ?? "ほかのアプリ", list);
    }

    // ---------------------------------------------------------------- CSV

    public static byte[] JournalCsv(Book book)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Csv.Line(["仕訳番号", "日付", "種類", "摘要", "借方科目", "借方金額", "貸方科目", "貸方金額", "メモ", "取消", "出どころ", "指紋"]));
        foreach (var e in book.Entries)
        {
            bool reversed = book.IsReversed(e.No);
            foreach (var l in e.Lines)
            {
                string name = book.Accounts.Get(l.AccountCode).Name;
                bool dr = l.Side == Side.Debit;
                sb.AppendLine(string.Join(",",
                    e.No.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    e.Date.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture),
                    Csv.Text(e.Kind.Label()),
                    Csv.Text(e.Description),
                    dr ? Csv.Text(name) : "",
                    dr ? l.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                    dr ? "" : Csv.Text(name),
                    dr ? "" : l.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Csv.Text(l.Memo ?? ""),
                    reversed ? "取消済み" : e.ReversesNo is { } r ? $"仕訳{r}を取消" : "",
                    Csv.Text(e.Source ?? ""),
                    e.Hash[..16]));
            }
        }
        return [.. Utf8Bom, .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public static byte[] TrialBalanceCsv(TrialBalance tb)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Csv.Line(["科目コード", "科目", "区分", "借方合計", "貸方合計", "借方残高", "貸方残高"]));
        foreach (var r in tb.Rows)
            sb.AppendLine(string.Join(",", r.Account.Code, Csv.Text(r.Account.Name), r.Account.Category.Label(), r.DebitTotal, r.CreditTotal, r.DebitBalance, r.CreditBalance));
        sb.AppendLine(string.Join(",", "", "合計", "", tb.DebitTotal, tb.CreditTotal, tb.DebitBalanceTotal, tb.CreditBalanceTotal));
        return [.. Utf8Bom, .. Encoding.UTF8.GetBytes(sb.ToString())];
    }
}

// ---------------------------------------------------------------- やりとりの形

public sealed class FinancialsDto
{
    public string? Format { get; set; }
    public int Version { get; set; }
    public string? Source { get; set; }
    public string? Company { get; set; }
    public string? Industry { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long NetIncome { get; set; }
    public List<FinancialAccountDto>? Accounts { get; set; }
}

public sealed class FinancialAccountDto
{
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? Group { get; set; }
    public bool IsContra { get; set; }
    public long Amount { get; set; }
}

public sealed class JournalDto
{
    public string? Format { get; set; }
    public int Version { get; set; }
    public string? Source { get; set; }
    public List<JournalEntryDto>? Entries { get; set; }
}

public sealed class JournalEntryDto
{
    public DateOnly Date { get; set; }
    public string? Description { get; set; }
    public bool Adjusting { get; set; }
    public List<JournalLineDto>? Lines { get; set; }
}

public sealed class JournalLineDto
{
    public string? Code { get; set; }
    public string? Account { get; set; }
    public string? Side { get; set; }
    public long Amount { get; set; }
    public string? Memo { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FinancialsDto))]
[JsonSerializable(typeof(JournalDto))]
internal sealed partial class ExchangeJson : JsonSerializerContext;
