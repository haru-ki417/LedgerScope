using LedgerScope.Core.Accounts;

namespace LedgerScope.Core.Journal;

/// <summary>仕訳の種類</summary>
public enum EntryKind
{
    /// <summary>期中のふつうの取引</summary>
    Normal,
    /// <summary>開始仕訳（前の期から繰り越した残高）</summary>
    Opening,
    /// <summary>決算整理仕訳（売上原価・減価償却・貸倒引当金・経過勘定など）</summary>
    Adjusting,
    /// <summary>決算振替仕訳（収益・費用を「損益」へ、当期純利益を繰越利益剰余金へ）</summary>
    Closing,
    /// <summary>取消仕訳（誤った仕訳を、貸借を逆にした仕訳で打ち消したもの）</summary>
    Reversal,
}

public static class EntryKindText
{
    public static string Label(this EntryKind k) => k switch
    {
        EntryKind.Normal => "通常",
        EntryKind.Opening => "開始",
        EntryKind.Adjusting => "決算整理",
        EntryKind.Closing => "決算振替",
        EntryKind.Reversal => "取消",
        _ => k.ToString(),
    };
}

/// <summary>仕訳の 1 行（どの勘定の、借方・貸方に、いくら）</summary>
/// <param name="AccountCode">科目コード</param>
/// <param name="Side">借方か貸方か</param>
/// <param name="Amount">金額（円、1 以上の整数）</param>
/// <param name="Memo">行ごとのメモ（取引先名など）</param>
public sealed record JournalLine(string AccountCode, Side Side, long Amount, string? Memo = null)
{
    public static JournalLine Dr(string code, long amount, string? memo = null) => new(code, Side.Debit, amount, memo);
    public static JournalLine Cr(string code, long amount, string? memo = null) => new(code, Side.Credit, amount, memo);

    /// <summary>貸借を逆にした行（取消仕訳に使う）</summary>
    public JournalLine Flipped() => this with { Side = Account.Opposite(Side) };
}

/// <summary>帳簿に記入する前の仕訳（入力中のもの）</summary>
public sealed record EntryDraft(
    DateOnly Date,
    string Description,
    IReadOnlyList<JournalLine> Lines,
    EntryKind Kind = EntryKind.Normal,
    string? Source = null)
{
    public long DebitTotal => Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount);
    public long CreditTotal => Lines.Where(l => l.Side == Side.Credit).Sum(l => l.Amount);
}

/// <summary>
/// 帳簿に記入した仕訳。いちど記入したら変えない（直すときは取消仕訳を足す）。
/// 1 つ前の仕訳の指紋（ハッシュ）を含めて自分の指紋を作るので、あとから書きかえると鎖が切れて分かる。
/// </summary>
/// <param name="No">仕訳番号（1 から順に、欠番なし）</param>
/// <param name="Date">取引の日付</param>
/// <param name="Description">摘要</param>
/// <param name="Lines">仕訳の行</param>
/// <param name="Kind">種類</param>
/// <param name="Source">どこから来た仕訳か（手入力・銀行明細・決算整理・CapexScope など）</param>
/// <param name="ReversesNo">取消仕訳のとき、取り消した仕訳の番号</param>
/// <param name="Reason">取消の理由</param>
/// <param name="RecordedAt">記入した日時（UTC）</param>
/// <param name="PrevHash">1 つ前の仕訳の指紋</param>
/// <param name="Hash">この仕訳の指紋（SHA-256）</param>
public sealed record JournalEntry(
    int No,
    DateOnly Date,
    string Description,
    IReadOnlyList<JournalLine> Lines,
    EntryKind Kind,
    string? Source,
    int? ReversesNo,
    string? Reason,
    DateTimeOffset RecordedAt,
    string PrevHash,
    string Hash)
{
    public long Total => Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount);

    public IEnumerable<JournalLine> Debits => Lines.Where(l => l.Side == Side.Debit);
    public IEnumerable<JournalLine> Credits => Lines.Where(l => l.Side == Side.Credit);

    public bool Touches(string code) => Lines.Any(l => l.AccountCode == code);
}
