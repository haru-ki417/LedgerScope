namespace LedgerScope.Web.State;

/// <summary>目次（左の列と、狭い画面の下の列）</summary>
public static class Nav
{
    public sealed record Item(Page Page, string Icon, string Label, string? Key = null);
    public sealed record Group(string Title, IReadOnlyList<Item> Items);

    public static readonly IReadOnlyList<Group> Groups =
    [
        new("帳簿", [
            new(Page.Home, "home", "ホーム", "1"),
            new(Page.Entry, "edit", "仕訳を入力", "2"),
            new(Page.Journal, "book", "仕訳帳", "3"),
            new(Page.Ledger, "ledger", "総勘定元帳", "4"),
        ]),
        new("決算", [
            new(Page.Trial, "scale", "試算表", "5"),
            new(Page.Worksheet, "table", "精算表", "6"),
            new(Page.Closing, "flag", "決算整理・振替", "7"),
            new(Page.Statements, "report", "財務諸表", "8"),
        ]),
        new("論点", [
            new(Page.Topics, "calc", "論点ツール"),
        ]),
        new("データ", [
            new(Page.Bank, "bank", "銀行明細の取り込み", "9"),
            new(Page.Audit, "shield", "監査・改ざん検知", "0"),
            new(Page.Accounts, "tag", "勘定科目"),
            new(Page.Settings, "settings", "帳簿の設定"),
        ]),
    ];

    /// <summary>数字キーで開くページ</summary>
    public static Page? ByKey(string key) => Groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key == key)?.Page;

    public static readonly IReadOnlyList<(Page Page, string Icon, string Label)> Bottom =
    [
        (Page.Home, "home", "ホーム"),
        (Page.Entry, "edit", "入力"),
        (Page.Journal, "book", "仕訳帳"),
        (Page.Statements, "report", "財務諸表"),
    ];
}

/// <summary>キー操作から、仕訳の入力画面の「記入」を呼ぶ</summary>
public static class EntryCommands
{
    public static Action? Submit { get; set; }
}
