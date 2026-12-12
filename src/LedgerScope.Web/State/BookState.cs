using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Io;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Samples;

namespace LedgerScope.Web.State;

public enum Page
{
    Home,
    Entry,
    Journal,
    Ledger,
    Trial,
    Worksheet,
    Closing,
    Statements,
    Topics,
    Bank,
    Audit,
    Accounts,
    Settings,
}

/// <summary>
/// 開いている帳簿と、画面の状態。帳簿は変えるたびにブラウザーへ保存する（この端末のこのブラウザーの中だけ）。
/// </summary>
public sealed class BookState(BrowserIo io)
{
    private const string StorageKey = "ledgerscope-book-v1";

    public Book Book { get; private set; } = SampleBooks.Create("shop");

    /// <summary>見本を開いているときの見本の名前（自分の帳簿なら null）</summary>
    public string? SampleTitle { get; private set; } = SampleBooks.List[0].Title;

    public ChainCheck Chain { get; private set; } = new(true, null, "");

    public Page Page { get; private set; } = Page.Home;

    /// <summary>総勘定元帳で開く科目</summary>
    public string LedgerAccount { get; set; } = WellKnown.Cash;

    /// <summary>仕訳帳で目立たせる仕訳</summary>
    public int? FocusEntry { get; set; }

    /// <summary>論点ツールで開いている論点と、論点ごとの入力（画面を切りかえても消えないように）</summary>
    public string? TopicId { get; set; }
    public Dictionary<string, LedgerScope.Core.Topics.Values> TopicValues { get; } = [];

    /// <summary>入力中の仕訳（画面を切りかえても消えないように、ここに持つ）</summary>
    public EntryForm Form { get; } = new();

    /// <summary>銀行明細の取り込みで、摘要から科目を決める決まり</summary>
    public List<LedgerScope.Core.Import.MatchRule> Rules { get; } = [.. LedgerScope.Core.Import.BankStatement.DefaultRules(AccountPresets.Kind.Commerce)];

    public void ResetRules()
    {
        Rules.Clear();
        Rules.AddRange(LedgerScope.Core.Import.BankStatement.DefaultRules(Book.Industry));
    }

    public bool SavedLocally { get; private set; }

    public string? Toast { get; private set; }
    public bool ToastIsError { get; private set; }

    public event Action? Changed;

    public void Notify() => Changed?.Invoke();

    public void Go(Page page)
    {
        Page = page;
        Notify();
    }

    public void ShowToast(string message, bool error = false)
    {
        Toast = message;
        ToastIsError = error;
        Notify();
        var mine = message;
        _ = Task.Delay(error ? 7000 : 4200).ContinueWith(_ =>
        {
            if (Toast == mine) { Toast = null; Notify(); }
        }, TaskScheduler.Default);
    }

    public void CloseToast()
    {
        Toast = null;
        Notify();
    }

    // ---------------------------------------------------------------- 開く・保存

    /// <summary>起動したとき: ブラウザーに保存した帳簿があれば開く。なければ見本を開く</summary>
    public async Task RestoreAsync()
    {
        string? json = null;
        try { json = await io.LoadAsync(StorageKey); }
        catch (Microsoft.JSInterop.JSException) { /* 保存が使えない */ }
        if (json is not null)
        {
            try
            {
                var (book, chain) = BookFile.Load(json);
                Book = book;
                Chain = chain;
                SampleTitle = null;
                SavedLocally = true;
            }
            catch (InvalidDataException)
            {
                ShowToast("ブラウザーに保存していた帳簿を読めなかったので、見本を開きました。", true);
            }
        }
        Chain = HashChain.Verify(Book.Entries);
        Notify();
    }

    public void OpenSample(string id)
    {
        Book = SampleBooks.Create(id);
        SampleTitle = SampleBooks.List.First(s => s.Id == id).Title;
        Chain = HashChain.Verify(Book.Entries);
        Form.Reset(Book);
        ResetRules();
        Page = Page.Home;
        SavedLocally = false;
        Notify();
    }

    public async Task NewBookAsync(string company, AccountPresets.Kind kind, FiscalPeriod period, int taxRate)
    {
        Book = new Book(company, kind, period) { TaxRatePercent = taxRate };
        SampleTitle = null;
        Chain = HashChain.Verify(Book.Entries);
        Form.Reset(Book);
        ResetRules();
        Page = Page.Entry;
        await PersistAsync();
        Notify();
    }

    public async Task LoadFileAsync(string json)
    {
        var (book, chain) = BookFile.Load(json);
        Book = book;
        Chain = chain;
        SampleTitle = null;
        Form.Reset(Book);
        ResetRules();
        Page = Page.Home;
        await PersistAsync();
        if (!chain.IsIntact) ShowToast("このファイルは、記入したあとに書きかえられています。「監査」で確かめてください。", true);
        Notify();
    }

    /// <summary>次の期の帳簿に切りかえる（今の帳簿はファイルに保存しておく）</summary>
    public async Task ReplaceAsync(Book next)
    {
        Book = next;
        SampleTitle = null;
        Chain = HashChain.Verify(Book.Entries);
        Form.Reset(Book);
        ResetRules();
        Page = Page.Home;
        await PersistAsync();
        Notify();
    }

    /// <summary>見本を自分の帳簿として使い始める（ブラウザーに保存する）</summary>
    public async Task AdoptSampleAsync()
    {
        SampleTitle = null;
        await PersistAsync();
        ShowToast("この帳簿を、このブラウザーに保存しました。");
    }

    public async Task ForgetLocalAsync()
    {
        await io.RemoveAsync(StorageKey);
        SavedLocally = false;
        OpenSample("shop");
    }

    /// <summary>帳簿を変えたあとに呼ぶ: 鎖を確かめ直し、ブラウザーに保存する</summary>
    public async Task CommitAsync()
    {
        Chain = HashChain.Verify(Book.Entries);
        if (SampleTitle is null) await PersistAsync();
        Notify();
    }

    private async Task PersistAsync()
    {
        try { SavedLocally = await io.SaveAsync(StorageKey, BookFile.Save(Book)); }
        catch (Microsoft.JSInterop.JSException) { SavedLocally = false; }
        if (!SavedLocally) ShowToast("ブラウザーに保存できませんでした。「保存」からファイルに書き出してください。", true);
    }

    public string FileBaseName => $"{Book.CompanyName}_{Book.Period.Start:yyyyMMdd}";
}

/// <summary>仕訳の入力欄の中身</summary>
public sealed class EntryForm
{
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public string Description { get; set; } = "";
    public List<FormLine> Lines { get; } = [];
    public bool IsAdjusting { get; set; }

    public void Reset(Book book)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        Date = book.Period.Contains(today) ? today : (book.Entries.Count > 0 ? book.Entries[^1].Date : book.Period.Start);
        Clear();
    }

    public void Clear()
    {
        Description = "";
        IsAdjusting = false;
        Lines.Clear();
        Lines.Add(new FormLine { Side = Side.Debit });
        Lines.Add(new FormLine { Side = Side.Credit });
    }

    public long DebitTotal => Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount ?? 0);
    public long CreditTotal => Lines.Where(l => l.Side == Side.Credit).Sum(l => l.Amount ?? 0);

    public EntryDraft ToDraft() => new(
        Date,
        Description,
        [.. Lines.Where(l => !string.IsNullOrEmpty(l.AccountCode) || l.Amount is > 0).Select(l => new JournalLine(l.AccountCode ?? "", l.Side, l.Amount ?? 0, l.Memo))],
        IsAdjusting ? EntryKind.Adjusting : EntryKind.Normal,
        "手入力");
}

public sealed class FormLine
{
    public Guid Id { get; } = Guid.NewGuid();
    public Side Side { get; set; }
    public string? AccountCode { get; set; }
    public long? Amount { get; set; }
    public string? Memo { get; set; }
}
