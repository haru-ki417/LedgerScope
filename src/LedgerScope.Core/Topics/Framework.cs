using System.Globalization;
using System.Text;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Journal;

namespace LedgerScope.Core.Topics;

/// <summary>検定の級</summary>
public enum Grade
{
    Third,
    Second,
    First,
}

/// <summary>商業簿記か工業簿記か</summary>
public enum Branch
{
    Commercial,
    Industrial,
}

public static class GradeText
{
    public static string Label(this Grade g) => g switch
    {
        Grade.Third => "3 級",
        Grade.Second => "2 級",
        _ => "1 級",
    };

    public static string Label(this Branch b) => b == Branch.Commercial ? "商業簿記" : "工業簿記";
}

/// <summary>入力欄の種類</summary>
public enum InputKind
{
    /// <summary>金額（円、整数）</summary>
    Money,
    /// <summary>小数のある数（単価・レート・時間など）</summary>
    Number,
    /// <summary>割合（%）</summary>
    Percent,
    /// <summary>整数（個数・年数・月数）</summary>
    Whole,
    Date,
    /// <summary>選ぶ</summary>
    Choice,
    /// <summary>文字（表の科目名など）</summary>
    Text,
}

/// <summary>表の入力欄の列</summary>
public sealed record Column(string Id, string Label, InputKind Kind, IReadOnlyList<string>? Choices = null, string? Unit = null);

/// <summary>入力欄。既定の値は、検定の過去問レベルの例題にしてある（開いてすぐ結果が見えるように）。</summary>
public sealed record Input(string Id, string Label, InputKind Kind)
{
    public string? Unit { get; init; }
    public string? Help { get; init; }
    public IReadOnlyList<string>? Choices { get; init; }
    /// <summary>表の入力のときの列（null なら 1 つの値）</summary>
    public IReadOnlyList<Column>? Columns { get; init; }
    public string Default { get; init; } = "";
    public IReadOnlyList<string[]> DefaultRows { get; init; } = [];
    /// <summary>この欄を出す条件（ほかの欄の値で切りかえる）</summary>
    public Func<Values, bool>? Visible { get; init; }

    public bool IsTable => Columns is not null;
}

/// <summary>入力が正しくないとき（画面にそのまま出す文）</summary>
public sealed class TopicInputException(string message) : Exception(message);

/// <summary>入力された値（文字のまま持ち、読むときに数にする）</summary>
public sealed class Values
{
    private readonly Dictionary<string, Input> _inputs;

    public Values(IEnumerable<Input> inputs)
    {
        _inputs = inputs.ToDictionary(i => i.Id, StringComparer.Ordinal);
        foreach (var i in _inputs.Values)
        {
            if (i.IsTable) Tables[i.Id] = [.. i.DefaultRows.Select(r => r.ToArray())];
            else Scalars[i.Id] = i.Default;
        }
    }

    public Dictionary<string, string> Scalars { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<string[]>> Tables { get; } = new(StringComparer.Ordinal);

    public Values Set(string id, string value)
    {
        Scalars[id] = value;
        return this;
    }

    public Values SetRows(string id, params string[][] rows)
    {
        Tables[id] = [.. rows];
        return this;
    }

    private Input Def(string id) => _inputs.TryGetValue(id, out var i) ? i : throw new KeyNotFoundException(id);

    public string Raw(string id) => Scalars.TryGetValue(id, out var v) ? v ?? "" : "";

    public string Choice(string id) => Raw(id);

    public bool Is(string id, string choice) => Raw(id) == choice;

    public long Money(string id) => ParseMoney(Raw(id), Def(id).Label);

    public decimal Number(string id) => ParseNumber(Raw(id), Def(id).Label);

    public int Count(string id) => ParseInt(Raw(id), Def(id).Label);

    public DateOnly Date(string id) => ParseDate(Raw(id), Def(id).Label);

    /// <summary>空欄なら null</summary>
    public long? MoneyOrNull(string id) => string.IsNullOrWhiteSpace(Raw(id)) ? null : Money(id);

    public IReadOnlyList<Row> Rows(string id)
    {
        var def = Def(id);
        var cols = def.Columns ?? throw new InvalidOperationException($"{id} は表ではありません。");
        var rows = Tables.TryGetValue(id, out var r) ? r : [];
        return [.. rows.Where(cells => cells.Any(c => !string.IsNullOrWhiteSpace(c))).Select((cells, n) => new Row(def.Label, n + 1, cols, cells))];
    }

    internal static long ParseMoney(string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        return LedgerScope.Core.Money.Parse(text) ?? throw new TopicInputException($"「{label}」は金額で入れてください（例: 1,200,000）。");
    }

    internal static decimal ParseNumber(string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var t = text.Trim().Normalize(NormalizationForm.FormKC).Replace(",", "", StringComparison.Ordinal).Replace("%", "", StringComparison.Ordinal).Replace("円", "", StringComparison.Ordinal);
        bool neg = t.StartsWith('△') || t.StartsWith('▲');
        if (neg) t = t[1..];
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? (neg ? -v : v) : throw new TopicInputException($"「{label}」は数で入れてください。");
    }

    internal static int ParseInt(string text, string label)
    {
        var d = ParseNumber(text, label);
        if (d != Math.Floor(d) || d > int.MaxValue || d < int.MinValue) throw new TopicInputException($"「{label}」は整数で入れてください。");
        return (int)d;
    }

    internal static DateOnly ParseDate(string text, string label)
    {
        var t = text.Trim().Normalize(NormalizationForm.FormKC).Replace('/', '-').Replace('.', '-');
        return DateOnly.TryParseExact(t, ["yyyy-M-d", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new TopicInputException($"「{label}」は日付で入れてください（例: 2027-03-31）。");
    }
}

/// <summary>表の入力の 1 行</summary>
public sealed class Row(string table, int no, IReadOnlyList<Column> cols, string[] cells)
{
    public int No => no;

    private (string Text, string Label) Cell(string id)
    {
        int i = cols.ToList().FindIndex(c => c.Id == id);
        if (i < 0) throw new KeyNotFoundException(id);
        return (i < cells.Length ? cells[i] ?? "" : "", $"{table} {no} 行目の{cols[i].Label}");
    }

    public string Text(string id) => Cell(id).Text.Trim();
    public long Money(string id) { var (t, l) = Cell(id); return Values.ParseMoney(t, l); }
    public decimal Number(string id) { var (t, l) = Cell(id); return Values.ParseNumber(t, l); }
    public int Count(string id) { var (t, l) = Cell(id); return Values.ParseInt(t, l); }
    public DateOnly Date(string id) { var (t, l) = Cell(id); return Values.ParseDate(t, l); }
}

/// <summary>計算の 1 段（何を、いくらに、どう計算したか）</summary>
public sealed record Step(string Label, string Value, string? How = null, bool Strong = false);

/// <summary>結果の表</summary>
public sealed record ResultTable(string Title, IReadOnlyList<string> Headers, IReadOnlyList<ResultRow> Rows)
{
    /// <summary>数の列（右寄せにする）。既定では 1 列目以外</summary>
    public IReadOnlySet<int>? NumericColumns { get; init; }

    public bool IsNumeric(int col) => NumericColumns?.Contains(col) ?? col > 0;
}

public sealed record ResultRow(IReadOnlyList<string> Cells, bool IsTotal = false);

/// <summary>
/// 結果の仕訳（いつの仕訳か付き）。Postable が false の仕訳は、帳簿に記入しない精算表の上の仕訳（連結修正仕訳など）。
/// 科目コードが「@」で始まる行は、帳簿の科目ではなく精算表の項目（@ の後ろが名前）。
/// </summary>
public sealed record ResultEntry(string When, EntryDraft Draft, bool Postable = true);

/// <summary>計算の結果</summary>
public sealed class TopicResult
{
    public List<Step> Steps { get; } = [];
    public List<ResultTable> Tables { get; } = [];
    public List<ResultEntry> Entries { get; } = [];
    public List<string> Notes { get; } = [];

    public TopicResult Step(string label, long yen, string? how = null, bool strong = false)
    {
        Steps.Add(new(label, LedgerScope.Core.Money.Yen(yen), how, strong));
        return this;
    }

    public TopicResult Step(string label, string value, string? how = null, bool strong = false)
    {
        Steps.Add(new(label, value, how, strong));
        return this;
    }

    public TopicResult Note(string text)
    {
        Notes.Add(text);
        return this;
    }

    /// <summary>
    /// 仕訳を足す。同じ科目・同じ側の行はまとめ、0 円の行は除く（マイナスの金額は反対の側にする）。行がそろわなければ足さない。
    /// </summary>
    public TopicResult Entry(string when, DateOnly date, string description, params JournalLine[] lines) =>
        AddEntry(when, date, description, EntryKind.Normal, lines);

    public TopicResult Adjusting(string when, DateOnly date, string description, params JournalLine[] lines) =>
        AddEntry(when, date, description, EntryKind.Adjusting, lines);

    /// <summary>帳簿には記入しない、精算表の上の仕訳（連結修正仕訳・本支店の合併など）</summary>
    public TopicResult Worksheet(string when, DateOnly date, string description, params JournalLine[] lines) =>
        AddEntry(when, date, description, EntryKind.Adjusting, lines, postable: false);

    private TopicResult AddEntry(string when, DateOnly date, string description, EntryKind kind, JournalLine[] lines, bool postable = true)
    {
        var merged = lines.Where(l => l.Amount != 0)
            .Select(l => l.Amount < 0 ? l with { Side = Account.Opposite(l.Side), Amount = -l.Amount } : l)
            .GroupBy(l => (l.AccountCode, l.Side))
            .Select(g => g.First() with { Amount = g.Sum(x => x.Amount) })
            .ToList();
        var netted = merged;
        if (netted.Count < 2) return this;
        var ordered = netted.Where(l => l.Side == Side.Debit).Concat(netted.Where(l => l.Side == Side.Credit)).ToArray();
        long dr = ordered.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), cr = ordered.Where(l => l.Side == Side.Credit).Sum(l => l.Amount);
        if (dr != cr) throw new InvalidOperationException($"「{description}」の仕訳の貸借が一致しません（借方 {dr}・貸方 {cr}）。計算の誤りです。");
        Entries.Add(new(when, new EntryDraft(date, description, ordered, kind, "論点ツール"), postable && ordered.All(l => !l.AccountCode.StartsWith('@'))));
        return this;
    }

    public TopicResult Table(string title, IReadOnlyList<string> headers, IEnumerable<ResultRow> rows, IReadOnlySet<int>? numeric = null)
    {
        Tables.Add(new ResultTable(title, headers, [.. rows]) { NumericColumns = numeric });
        return this;
    }
}

/// <summary>論点ツール（1 つの論点の計算と仕訳）</summary>
public abstract class Topic
{
    private IReadOnlyList<Input>? _inputs;

    public abstract string Id { get; }
    public abstract string Title { get; }
    public abstract Grade Grade { get; }
    public virtual Branch Branch => Branch.Commercial;
    /// <summary>分野（有価証券・固定資産 など。一覧のまとまり）</summary>
    public abstract string Area { get; }
    /// <summary>何ができるかの 1 文</summary>
    public abstract string Summary { get; }

    public IReadOnlyList<Input> Inputs => _inputs ??= [.. Define()];

    protected abstract IEnumerable<Input> Define();

    /// <summary>計算する。入力が正しくなければ TopicInputException。</summary>
    public abstract TopicResult Compute(Values v);

    public Values NewValues() => new(Inputs);

    /// <summary>既定の値（例題）で計算する</summary>
    public TopicResult Example() => Compute(NewValues());

    // ---------------------------------------------------------------- 入力欄を作る短い書き方

    protected static Input Money(string id, string label, long value, string? help = null) =>
        new(id, label, InputKind.Money) { Default = LedgerScope.Core.Money.Num(value), Unit = "円", Help = help };

    protected static Input Num(string id, string label, decimal value, string? unit = null, string? help = null) =>
        new(id, label, InputKind.Number) { Default = value.ToString(CultureInfo.InvariantCulture), Unit = unit, Help = help };

    protected static Input Pct(string id, string label, decimal value, string? help = null) =>
        new(id, label, InputKind.Percent) { Default = value.ToString(CultureInfo.InvariantCulture), Unit = "%", Help = help };

    protected static Input Count(string id, string label, int value, string? unit = null, string? help = null) =>
        new(id, label, InputKind.Whole) { Default = value.ToString(CultureInfo.InvariantCulture), Unit = unit, Help = help };

    protected static Input Date(string id, string label, DateOnly value, string? help = null) =>
        new(id, label, InputKind.Date) { Default = value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Help = help };

    protected static Input Pick(string id, string label, string value, params string[] choices) =>
        new(id, label, InputKind.Choice) { Default = value, Choices = choices };

    protected static Input Table(string id, string label, Column[] columns, params string[][] rows) =>
        new(id, label, InputKind.Text) { Columns = columns, DefaultRows = rows };

    protected static Column C(string id, string label, InputKind kind = InputKind.Money, string? unit = null) => new(id, label, kind, null, unit);

    protected static Column CPick(string id, string label, params string[] choices) => new(id, label, InputKind.Choice, choices);

    // ---------------------------------------------------------------- 計算の道具

    /// <summary>科目名（カタログから。「@」で始まるコードは精算表の項目名）</summary>
    protected static string N(string code) => NameOf(code);

    public static string NameOf(string code) => code.StartsWith('@') ? code[1..] : AccountPresets.Catalog.TryGet(code, out var a) ? a.Name : code;

    /// <summary>精算表の項目（帳簿の科目ではないもの）</summary>
    protected static string W(string name) => "@" + name;

    protected static JournalLine Dr(string code, long amount, string? memo = null) => JournalLine.Dr(code, amount, memo);
    protected static JournalLine Cr(string code, long amount, string? memo = null) => JournalLine.Cr(code, amount, memo);

    protected static string Y(long v) => LedgerScope.Core.Money.Num(v);
    protected static string Yen(long v) => LedgerScope.Core.Money.Yen(v);
    protected static string D(decimal v, string format = "#,0.####") => (v < 0 ? "△" : "") + Math.Abs(v).ToString(format, CultureInfo.InvariantCulture);
    protected static string P(decimal pct) => D(pct, "0.###") + "%";

    /// <summary>円未満を切り捨て（マイナスは 0 に向けて）</summary>
    protected static long Floor(decimal v) => (long)decimal.Truncate(v);

    /// <summary>円未満を四捨五入</summary>
    protected static long Round(decimal v) => (long)Math.Round(v, 0, MidpointRounding.AwayFromZero);

    protected static ResultRow R(params string[] cells) => new(cells);
    protected static ResultRow Total(params string[] cells) => new(cells, true);

    /// <summary>月数（開始月から終了月まで、両端を含む）</summary>
    protected static int Months(DateOnly from, DateOnly to) => Math.Max(0, (to.Year - from.Year) * 12 + to.Month - from.Month + 1);

    /// <summary>日数（片落とし: from の翌日から to まで）</summary>
    protected static int Days(DateOnly from, DateOnly to) => to.DayNumber - from.DayNumber;

    protected static void Require(bool ok, string message)
    {
        if (!ok) throw new TopicInputException(message);
    }

    protected static decimal Ratio(decimal pct) => pct / 100m;
}
