using Microsoft.JSInterop;

namespace LedgerScope.Web.State;

/// <summary>ブラウザーの機能（ファイルの書き出し・文字の読み分け・保存・コピー）。データはブラウザーの外に送らない。</summary>
public sealed class BrowserIo(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    private async ValueTask<IJSObjectReference> Module() =>
        _module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/io.js");

    public async Task DownloadAsync(string name, string mime, byte[] bytes) =>
        await (await Module()).InvokeVoidAsync("download", name, mime, bytes);

    public async Task DownloadTextAsync(string name, string mime, string text) =>
        await DownloadAsync(name, mime, System.Text.Encoding.UTF8.GetBytes(text));

    public async Task<string> DecodeTextAsync(byte[] bytes) => await (await Module()).InvokeAsync<string>("decodeText", bytes);

    public async Task<bool> OpenHtmlAsync(string html) => await (await Module()).InvokeAsync<bool>("openHtml", html);

    public async Task<bool> CopyTextAsync(string text) => await (await Module()).InvokeAsync<bool>("copyText", text);

    public async Task<string?> LoadAsync(string key) => await (await Module()).InvokeAsync<string?>("load", key);

    public async Task<bool> SaveAsync(string key, string value) => await (await Module()).InvokeAsync<bool>("save", key, value);

    public async Task RemoveAsync(string key) => await (await Module()).InvokeVoidAsync("remove", key);

    public async Task ListenKeysAsync<T>(DotNetObjectReference<T> target) where T : class =>
        await (await Module()).InvokeVoidAsync("listenKeys", target);

    public async Task ClickAsync(string id) => await (await Module()).InvokeVoidAsync("clickElement", id);

    public async Task FocusAsync(string id) => await (await Module()).InvokeVoidAsync("focusElement", id);

    public async Task ScrollTopAsync() => await (await Module()).InvokeVoidAsync("scrollTop");

    /// <summary>選ばれたファイルを読む（大きすぎるファイルは断る）</summary>
    public static async Task<byte[]> ReadFileAsync(Microsoft.AspNetCore.Components.Forms.IBrowserFile file, long maxBytes)
    {
        if (file.Size > maxBytes) throw new InvalidDataException($"ファイルが大きすぎます（{maxBytes / 1024 / 1024} MB まで）。");
        using var ms = new MemoryStream();
        await using (var s = file.OpenReadStream(maxBytes)) await s.CopyToAsync(ms);
        return ms.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null) await _module.DisposeAsync();
    }
}
