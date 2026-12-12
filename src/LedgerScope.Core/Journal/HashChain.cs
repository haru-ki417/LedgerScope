using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace LedgerScope.Core.Journal;

/// <summary>
/// 仕訳の指紋（ハッシュ）を作って確かめる。
/// 仕訳の中身を決まった順・決まった書き方の JSON にして、1 つ前の指紋と一緒に SHA-256 にかける。
/// どれか 1 つの仕訳の金額や日付をあとから書きかえると、その仕訳から先の指紋がすべて合わなくなる。
/// </summary>
public static class HashChain
{
    /// <summary>最初の仕訳の「1 つ前の指紋」</summary>
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";

    public static string Compute(JournalEntry e) =>
        Compute(e.PrevHash, e.No, e.Date, e.Description, e.Lines, e.Kind, e.Source, e.ReversesNo, e.Reason, e.RecordedAt);

    public static string Compute(
        string prevHash, int no, DateOnly date, string description, IReadOnlyList<JournalLine> lines,
        EntryKind kind, string? source, int? reversesNo, string? reason, DateTimeOffset recordedAt)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false, SkipValidation = false }))
        {
            w.WriteStartArray();
            w.WriteStringValue(prevHash);
            w.WriteNumberValue(no);
            w.WriteStringValue(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            w.WriteStringValue(kind.ToString());
            if (reversesNo is { } r) w.WriteNumberValue(r); else w.WriteNullValue();
            w.WriteStringValue(description);
            w.WriteStartArray();
            foreach (var l in lines)
            {
                w.WriteStartArray();
                w.WriteStringValue(l.AccountCode);
                w.WriteStringValue(l.Side == Accounts.Side.Debit ? "D" : "C");
                w.WriteNumberValue(l.Amount);
                w.WriteStringValue(l.Memo ?? "");
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteStringValue(source ?? "");
            w.WriteStringValue(reason ?? "");
            w.WriteNumberValue(recordedAt.ToUnixTimeMilliseconds());
            w.WriteEndArray();
        }
        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    /// <summary>鎖を先頭から確かめる。最初に合わなかった仕訳を返す（すべて合えば null）。</summary>
    public static ChainCheck Verify(IReadOnlyList<JournalEntry> entries)
    {
        string prev = Genesis;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.No != i + 1) return new ChainCheck(false, e.No, $"仕訳番号が飛んでいます（{i + 1} のはずが {e.No}）。");
            if (e.PrevHash != prev) return new ChainCheck(false, e.No, $"仕訳 {e.No} の「前の指紋」が、仕訳 {e.No - 1} の指紋と合いません。仕訳が抜かれたか、入れかえられています。");
            string h = Compute(e);
            if (h != e.Hash) return new ChainCheck(false, e.No, $"仕訳 {e.No} の中身が、記入したときから変わっています。");
            prev = e.Hash;
        }
        return new ChainCheck(true, null, entries.Count == 0 ? "仕訳はまだありません。" : $"{entries.Count} 件の仕訳すべての指紋が合いました。記入したあとに書きかえられていません。");
    }
}

/// <summary>鎖を確かめた結果</summary>
/// <param name="IsIntact">すべて合ったか</param>
/// <param name="BrokenAt">最初に合わなかった仕訳番号</param>
/// <param name="Message">説明</param>
public sealed record ChainCheck(bool IsIntact, int? BrokenAt, string Message);
