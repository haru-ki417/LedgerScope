using System.Globalization;

namespace LedgerScope.Web.Components;

/// <summary>グラフの目盛り（切りのよい数で区切る）</summary>
public readonly record struct ChartScale(double Min, double Max, double Step)
{
    public IEnumerable<double> Ticks()
    {
        for (double v = Min; v <= Max + Step * 1e-6; v += Step) yield return Math.Round(v, 10);
    }

    public double Map(double v, double top, double bottom) => Max == Min ? bottom : bottom - (v - Min) / (Max - Min) * (bottom - top);

    public static ChartScale Nice(double min, double max, int ticks = 5, bool includeZero = true)
    {
        if (includeZero) { min = Math.Min(0, min); max = Math.Max(0, max); }
        if (double.IsNaN(min) || double.IsNaN(max)) { min = 0; max = 1; }
        if (max - min < 1e-12) { max = min + 1; }
        double raw = (max - min) / Math.Max(1, ticks);
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double norm = raw / mag;
        double step = (norm <= 1 ? 1 : norm <= 2 ? 2 : norm <= 2.5 ? 2.5 : norm <= 5 ? 5 : 10) * mag;
        return new ChartScale(Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    /// <summary>目盛りの数字を短く（1.2億・3,400万・12k など）</summary>
    public static string Compact(double v)
    {
        double a = Math.Abs(v);
        string s = a >= 1e8 ? (a / 1e8).ToString(a >= 1e9 ? "#,0" : "0.#", CultureInfo.InvariantCulture) + "億"
            : a >= 1e4 ? (a / 1e4).ToString(a >= 1e6 ? "#,0" : "0.#", CultureInfo.InvariantCulture) + "万"
            : a.ToString(a >= 100 || a == Math.Floor(a) ? "#,0" : "0.##", CultureInfo.InvariantCulture);
        return (v < 0 ? "-" : "") + s;
    }

    public static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>グラフの 1 本の系列</summary>
public sealed record ChartSeries(string Name, string Color, IReadOnlyList<double> Values, bool Dashed = false);
