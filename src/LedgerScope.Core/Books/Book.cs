using LedgerScope.Core.Accounts;
using LedgerScope.Core.Journal;

namespace LedgerScope.Core.Books;

/// <summary>会計期間（事業年度）</summary>
public sealed record FiscalPeriod(DateOnly Start, DateOnly End)
{
    public bool Contains(DateOnly d) => d >= Start && d <= End;

    /// <summary>期間の月の一覧（月ごとの集計に使う）</summary>
    public IEnumerable<DateOnly> Months()
    {
        for (var m = new DateOnly(Start.Year, Start.Month, 1); m <= End; m = m.AddMonths(1)) yield return m;
    }

    public int MonthCount => (End.Year - Start.Year) * 12 + End.Month - Start.Month + 1;

    public FiscalPeriod Next() => new(End.AddDays(1), End.AddYears(1));

    public string Label => Start.Month == 4 && End.Month == 3
        ? $"{Start.Year}年度（{Start:yyyy/MM/dd}〜{End:yyyy/MM/dd}）"
        : $"{Start:yyyy/MM/dd}〜{End:yyyy/MM/dd}";

    /// <summary>4 月 1 日から始まる 1 年</summary>
    public static FiscalPeriod AprilYear(int year) => new(new DateOnly(year, 4, 1), new DateOnly(year + 1, 3, 31));
}

/// <summary>仕訳を記入できるかを確かめた結果。Errors があれば記入しない。Warnings は記入できるが気をつけること。</summary>
public sealed record Validation(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// 帳簿（1 つの会社の、1 つの会計期間の仕訳帳）。
/// 仕訳は足すだけで、消したり書きかえたりしない。誤りは取消仕訳で打ち消す（あとから何が起きたかを追えるように）。
/// </summary>
public sealed class Book
{
    public const long MaxAmount = 999_999_999_999;
    public const int MaxDescription = 100;
    public const int MaxLines = 40;

    private readonly List<JournalEntry> _entries = [];
    private readonly TimeProvider _time;

    public Book(string companyName, AccountPresets.Kind industry, FiscalPeriod period, ChartOfAccounts? accounts = null, TimeProvider? time = null)
    {
        if (period.End < period.Start) throw new ArgumentException("期末が期首より前です。", nameof(period));
        CompanyName = string.IsNullOrWhiteSpace(companyName) ? "名前のない会社" : companyName.Trim();
        Industry = industry;
        Period = period;
        Accounts = accounts ?? AccountPresets.Create(industry);
        _time = time ?? TimeProvider.System;
    }

    public string CompanyName { get; set; }
    public AccountPresets.Kind Industry { get; }
    public FiscalPeriod Period { get; }
    public ChartOfAccounts Accounts { get; private set; }

    /// <summary>消費税率（%）。仕訳の入力で税込みの金額を分けるときに使う</summary>
    public int TaxRatePercent { get; set; } = 10;

    /// <summary>この日までの仕訳は締めてあり、もう足せない（月次の締めなど）</summary>
    public DateOnly? LockedThrough { get; private set; }

    public IReadOnlyList<JournalEntry> Entries => _entries;

    /// <summary>決算振替まで済んでいるか（済んだら、決算振替の取消以外は足せない）</summary>
    public bool IsClosed => _entries.Any(e => e.Kind == EntryKind.Closing && !IsReversed(e.No));

    public string LastHash => _entries.Count == 0 ? HashChain.Genesis : _entries[^1].Hash;

    public JournalEntry Get(int no) =>
        no >= 1 && no <= _entries.Count ? _entries[no - 1] : throw new KeyNotFoundException($"仕訳 {no} はありません。");

    public bool IsReversed(int no) => _entries.Any(e => e.ReversesNo == no);

    /// <summary>
    /// 決算整理前・後の表示で、仕訳をどちらに数えるか。
    /// 取消仕訳は、取り消した元の仕訳と同じ種類として数える。
    /// </summary>
    public EntryKind EffectiveKind(JournalEntry e) =>
        e.Kind == EntryKind.Reversal && e.ReversesNo is { } r && r >= 1 && r <= _entries.Count ? EffectiveKind(_entries[r - 1]) : e.Kind;

    // ---------------------------------------------------------------- 記入

    public Validation Validate(EntryDraft d)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(d.Description)) errors.Add("摘要を入れてください。");
        else if (d.Description.Trim().Length > MaxDescription) errors.Add($"摘要は {MaxDescription} 文字までです。");

        if (!Period.Contains(d.Date)) errors.Add($"日付が会計期間（{Period.Start:yyyy/MM/dd}〜{Period.End:yyyy/MM/dd}）の外です。");
        if (LockedThrough is { } lk && d.Date <= lk) errors.Add($"{lk:yyyy/MM/dd} までは締めてあるので、その日付では記入できません。");
        if (IsClosed && d.Kind != EntryKind.Closing) errors.Add("決算振替が済んでいます。仕訳を足すには、先に決算振替を取り消してください。");
        if (d.Kind == EntryKind.Reversal) errors.Add("取消仕訳は「取り消す」から作ってください。");

        if (d.Lines.Count < 2) errors.Add("仕訳には、借方と貸方にそれぞれ 1 行以上が必要です。");
        if (d.Lines.Count > MaxLines) errors.Add($"1 つの仕訳は {MaxLines} 行までです。");
        if (!d.Lines.Any(l => l.Side == Side.Debit) || !d.Lines.Any(l => l.Side == Side.Credit))
        {
            if (d.Lines.Count >= 2) errors.Add("借方と貸方の両方に行が必要です。");
        }

        for (int i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            string where = $"{i + 1} 行目";
            if (!Accounts.TryGet(l.AccountCode, out var acc)) { errors.Add($"{where}: 科目を選んでください。"); continue; }
            if (!acc.IsActive) errors.Add($"{where}: 「{acc.Name}」は使用を止めています。");
            if (acc.Group == StatementGroup.Closing && d.Kind != EntryKind.Closing) errors.Add($"{where}: 「{acc.Name}」は決算振替でだけ使います。");
            if (l.Amount <= 0) errors.Add($"{where}: 金額は 1 円以上にしてください。");
            else if (l.Amount > MaxAmount) errors.Add($"{where}: 金額が大きすぎます。");
        }

        long dr = d.DebitTotal, cr = d.CreditTotal;
        if (dr != cr) errors.Add($"借方の合計（{Money.Yen(dr)}）と貸方の合計（{Money.Yen(cr)}）が一致しません。差は {Money.Yen(Math.Abs(dr - cr))} です。");

        if (errors.Count == 0)
        {
            // 同じ科目が借方と貸方の両方にある
            var both = d.Lines.GroupBy(l => l.AccountCode).Where(g => g.Select(l => l.Side).Distinct().Count() > 1).Select(g => Accounts.Get(g.Key).Name).ToList();
            if (both.Count > 0) warnings.Add($"「{string.Join("」「", both)}」が借方と貸方の両方にあります。");

            // 現金がマイナスになる（現金はマイナスになりえない）
            if (d.Lines.Any(l => l.AccountCode == WellKnown.Cash))
            {
                long balance = BalanceOf(WellKnown.Cash, d.Date) + d.Lines.Where(l => l.AccountCode == WellKnown.Cash).Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);
                if (balance < 0) warnings.Add($"この仕訳で {d.Date:M/d} の現金の残高が {Money.Yen(balance)} になります。現金はマイナスになりません。入金の記入もれがないか確かめてください。");
            }

            // 同じ日・同じ金額・同じ摘要の仕訳がもうある（二重記入）
            if (_entries.Any(e => e.Date == d.Date && e.Total == dr && e.Description == d.Description.Trim() && !IsReversed(e.No) && e.Kind != EntryKind.Reversal))
                warnings.Add("同じ日付・摘要・金額の仕訳がもうあります。二重に記入していないか確かめてください。");
        }

        return new Validation(errors, warnings);
    }

    /// <summary>仕訳を記入する。記入できないときは例外（先に Validate で確かめる）。</summary>
    public JournalEntry Post(EntryDraft d)
    {
        var v = Validate(d);
        if (!v.IsValid) throw new InvalidOperationException(string.Join(Environment.NewLine, v.Errors));
        var lines = d.Lines.Select(l => l with { Memo = string.IsNullOrWhiteSpace(l.Memo) ? null : l.Memo.Trim() }).ToArray();
        return Append(d.Date, d.Description.Trim(), lines, d.Kind, d.Source, null, null);
    }

    /// <summary>仕訳を取り消す（貸借を逆にした取消仕訳を足す）。元の仕訳は残る。</summary>
    public JournalEntry Reverse(int no, DateOnly date, string reason)
    {
        var original = Get(no);
        if (original.Kind == EntryKind.Reversal) throw new InvalidOperationException("取消仕訳は取り消せません。元の仕訳を記入し直してください。");
        if (IsReversed(no)) throw new InvalidOperationException($"仕訳 {no} はもう取り消してあります。");
        if (string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("取り消す理由を入れてください（あとで見る人のために残します）。");
        if (!Period.Contains(date)) throw new InvalidOperationException("取り消す日付が会計期間の外です。");
        if (LockedThrough is { } lk && date <= lk) throw new InvalidOperationException($"{lk:yyyy/MM/dd} までは締めてあります。締めた後の日付で取り消してください。");
        if (IsClosed && original.Kind != EntryKind.Closing) throw new InvalidOperationException("決算振替が済んでいます。先に決算振替を取り消してください。");
        if (date < original.Date) throw new InvalidOperationException("元の仕訳より前の日付では取り消せません。");
        var lines = original.Lines.Select(l => l.Flipped()).ToArray();
        return Append(date, $"取消: {original.Description}", lines, EntryKind.Reversal, original.Source, no, reason.Trim());
    }

    private JournalEntry Append(DateOnly date, string description, JournalLine[] lines, EntryKind kind, string? source, int? reversesNo, string? reason)
    {
        int no = _entries.Count + 1;
        var at = _time.GetUtcNow();
        at = DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds()); // 保存しても変わらないよう、ミリ秒にそろえる
        string prev = LastHash;
        string hash = HashChain.Compute(prev, no, date, description, lines, kind, source, reversesNo, reason, at);
        var e = new JournalEntry(no, date, description, lines, kind, source, reversesNo, reason, at, prev, hash);
        _entries.Add(e);
        return e;
    }

    /// <summary>保存したファイルから読んだ仕訳を、そのまま戻す（指紋は読み込んだあとに確かめる）</summary>
    internal void Restore(IEnumerable<JournalEntry> entries, DateOnly? lockedThrough)
    {
        _entries.Clear();
        _entries.AddRange(entries);
        LockedThrough = lockedThrough;
    }

    // ---------------------------------------------------------------- 締め・科目

    /// <summary>この日までを締める（それより前の日付の仕訳を足せなくする）</summary>
    public void Lock(DateOnly through)
    {
        if (!Period.Contains(through)) throw new InvalidOperationException("会計期間の中の日付を選んでください。");
        if (LockedThrough is { } lk && through < lk) throw new InvalidOperationException($"もう {lk:yyyy/MM/dd} まで締めてあります。締めを戻すことはできません。");
        LockedThrough = through;
    }

    public void AddAccount(Account account) => Accounts = Accounts.With(account);

    public void UpdateAccount(Account account)
    {
        if (!account.IsActive && BalanceOf(account.Code, Period.End) != 0) throw new InvalidOperationException($"「{account.Name}」には残高があるので、止められません。");
        Accounts = Accounts.Replace(account);
    }

    // ---------------------------------------------------------------- 残高

    /// <summary>その日までの残高（借方をプラス、貸方をマイナスにした合計）</summary>
    public long BalanceOf(string code, DateOnly asOf, bool includeClosing = true) =>
        _entries.Where(e => e.Date <= asOf && (includeClosing || EffectiveKind(e) != EntryKind.Closing))
            .SelectMany(e => e.Lines).Where(l => l.AccountCode == code)
            .Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);
}
