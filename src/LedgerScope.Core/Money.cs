using System.Globalization;

namespace LedgerScope.Core;

/// <summary>金額の書き方と、消費税の計算</summary>
public static class Money
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>「12,345 円」（マイナスは「△12,345 円」。簿記の書き方）</summary>
    public static string Yen(long v) => (v < 0 ? "△" : "") + Math.Abs(v).ToString("#,0", Inv) + " 円";

    /// <summary>表の中の数字「12,345」（マイナスは「△12,345」、0 は空にしない）</summary>
    public static string Num(long v) => (v < 0 ? "△" : "") + Math.Abs(v).ToString("#,0", Inv);

    /// <summary>表の中の数字。0 のときは空にする（帳簿の見やすさのため）</summary>
    public static string NumOrBlank(long v) => v == 0 ? "" : Num(v);

    /// <summary>大きな金額を「1.2 億」「3,456 万」のように短く</summary>
    public static string Compact(long v)
    {
        long a = Math.Abs(v);
        string s = a >= 100_000_000 ? (a / 100_000_000.0).ToString(a >= 1_000_000_000 ? "#,0" : "0.0", Inv) + " 億円"
            : a >= 10_000 ? (a / 10_000.0).ToString(a >= 1_000_000 ? "#,0" : "0.0", Inv) + " 万円"
            : a.ToString("#,0", Inv) + " 円";
        return (v < 0 ? "△" : "") + s;
    }

    /// <summary>入力された金額の文字を読む（「1,200」「１２００」「1200円」も可）。読めないときは null。</summary>
    public static long? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().Normalize(System.Text.NormalizationForm.FormKC).Replace(",", "", StringComparison.Ordinal).Replace("円", "", StringComparison.Ordinal).Replace("¥", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal).Trim();
        bool neg = t.StartsWith('△') || t.StartsWith('▲') || t.StartsWith('-');
        if (neg) t = t[1..];
        return long.TryParse(t, NumberStyles.None, Inv, out long v) ? (neg ? -v : v) : null;
    }

    /// <summary>
    /// 税込みの金額を、本体と消費税に分ける（税抜方式で記帳するため）。
    /// 消費税 = 税込み × 税率 / (100 + 税率) の 1 円未満を切り捨て。
    /// </summary>
    public static (long Net, long Tax) SplitTaxIncluded(long gross, int ratePercent)
    {
        if (ratePercent <= 0) return (gross, 0);
        long tax = gross * ratePercent / (100 + ratePercent);
        return (gross - tax, tax);
    }

    /// <summary>税抜きの金額にかかる消費税（1 円未満切り捨て）</summary>
    public static long TaxOn(long net, int ratePercent) => net * ratePercent / 100;
}
