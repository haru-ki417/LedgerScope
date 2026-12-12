using Microsoft.AspNetCore.Components;
using LedgerScope.Web.State;

namespace LedgerScope.Web.Components;

/// <summary>帳簿の状態が変わったら描き直す部品の元</summary>
public abstract class StateComponent : ComponentBase, IDisposable
{
    [Inject] protected BookState S { get; set; } = default!;
    [Inject] protected BrowserIo Io { get; set; } = default!;

    protected LedgerScope.Core.Books.Book B => S.Book;

    protected override void OnInitialized() => S.Changed += OnChanged;

    private void OnChanged() => InvokeAsync(StateHasChanged);

    protected string Name(string code) => B.Accounts.TryGet(code, out var a) ? a.Name : code;

    /// <summary>画面を離れるときの後片付け</summary>
    protected virtual void OnDisposing() { }

    public void Dispose()
    {
        OnDisposing();
        S.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
