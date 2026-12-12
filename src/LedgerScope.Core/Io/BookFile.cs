using System.Text.Json;
using System.Text.Json.Serialization;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;

namespace LedgerScope.Core.Io;

/// <summary>
/// 帳簿を 1 つの JSON ファイルにする・戻す。
/// 読み込むときは、指紋の鎖を確かめて、書きかえられたファイルを見つける（読み込みは止めずに知らせる）。
/// </summary>
public static class BookFile
{
    public const string Format = "ledgerscope.book";
    public const int Version = 1;
    public const long MaxBytes = 20 * 1024 * 1024;

    public static string Save(Book book) => JsonSerializer.Serialize(ToDto(book), BookJson.Default.BookDto);

    public static (Book Book, ChainCheck Chain) Load(string json, TimeProvider? time = null)
    {
        BookDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(json, BookJson.Default.BookDto);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("帳簿のファイルとして読めませんでした（JSON の形が違います）。", ex);
        }
        if (dto is null || dto.Format != Format) throw new InvalidDataException("LedgerScope の帳簿のファイルではありません。");
        if (dto.Version > Version) throw new InvalidDataException("新しい版の LedgerScope で保存されたファイルです。アプリを新しくしてください。");
        if (dto.Accounts is null || dto.Entries is null) throw new InvalidDataException("ファイルの中身が足りません。");

        ChartOfAccounts chart;
        try
        {
            chart = new ChartOfAccounts(dto.Accounts.Select(a => new Account(a.Code, a.Name, a.Category, a.Group, a.IsContra, a.ContraOf, a.Kana, a.IsActive)));
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("勘定科目の一覧が正しくありません。" + ex.Message, ex);
        }
        var book = new Book(dto.Company ?? "", dto.Industry, new FiscalPeriod(dto.Start, dto.End), chart, time) { TaxRatePercent = Math.Clamp(dto.TaxRatePercent, 0, 30) };
        var entries = dto.Entries.Select(e => new JournalEntry(
            e.No, e.Date, e.Description ?? "", [.. (e.Lines ?? []).Select(l => new JournalLine(l.Account, l.Side, l.Amount, l.Memo))],
            e.Kind, e.Source, e.ReversesNo, e.Reason, e.RecordedAt, e.PrevHash ?? "", e.Hash ?? "")).ToList();
        foreach (var e in entries)
        {
            foreach (var l in e.Lines)
            {
                if (!chart.Contains(l.AccountCode)) throw new InvalidDataException($"仕訳 {e.No} に、科目の一覧にない科目（{l.AccountCode}）があります。");
                if (l.Amount <= 0 || l.Amount > Book.MaxAmount) throw new InvalidDataException($"仕訳 {e.No} の金額が正しくありません。");
            }
        }
        book.Restore(entries, dto.LockedThrough);
        return (book, HashChain.Verify(book.Entries));
    }

    private static BookDto ToDto(Book b) => new()
    {
        Format = Format,
        Version = Version,
        Company = b.CompanyName,
        Industry = b.Industry,
        Start = b.Period.Start,
        End = b.Period.End,
        TaxRatePercent = b.TaxRatePercent,
        LockedThrough = b.LockedThrough,
        Accounts = [.. b.Accounts.Select(a => new AccountDto { Code = a.Code, Name = a.Name, Category = a.Category, Group = a.Group, IsContra = a.IsContra, ContraOf = a.ContraOf, Kana = a.Kana, IsActive = a.IsActive })],
        Entries = [.. b.Entries.Select(e => new EntryDto
        {
            No = e.No, Date = e.Date, Description = e.Description, Kind = e.Kind, Source = e.Source, ReversesNo = e.ReversesNo, Reason = e.Reason,
            RecordedAt = e.RecordedAt, PrevHash = e.PrevHash, Hash = e.Hash,
            Lines = [.. e.Lines.Select(l => new LineDto { Account = l.AccountCode, Side = l.Side, Amount = l.Amount, Memo = l.Memo })],
        })],
    };
}

// ---------------------------------------------------------------- 保存の形（変えるときは Version を上げる）

public sealed class BookDto
{
    public string? Format { get; set; }
    public int Version { get; set; }
    public string? Company { get; set; }
    public AccountPresets.Kind Industry { get; set; }
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public int TaxRatePercent { get; set; } = 10;
    public DateOnly? LockedThrough { get; set; }
    public List<AccountDto>? Accounts { get; set; }
    public List<EntryDto>? Entries { get; set; }
}

public sealed class AccountDto
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public AccountCategory Category { get; set; }
    public StatementGroup Group { get; set; }
    public bool IsContra { get; set; }
    public string? ContraOf { get; set; }
    public string? Kana { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class EntryDto
{
    public int No { get; set; }
    public DateOnly Date { get; set; }
    public string? Description { get; set; }
    public EntryKind Kind { get; set; }
    public string? Source { get; set; }
    public int? ReversesNo { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string? PrevHash { get; set; }
    public string? Hash { get; set; }
    public List<LineDto>? Lines { get; set; }
}

public sealed class LineDto
{
    public string Account { get; set; } = "";
    public Side Side { get; set; }
    public long Amount { get; set; }
    public string? Memo { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(BookDto))]
internal sealed partial class BookJson : JsonSerializerContext;
