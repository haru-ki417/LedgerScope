namespace LedgerScope.Core.Closing;

public enum DepreciationMethod
{
    /// <summary>定額法（毎年同じ金額）</summary>
    StraightLine,
    /// <summary>200% 定率法（平成 24 年 4 月 1 日以後に取得した資産。初めに多く、だんだん少なく）</summary>
    DecliningBalance200,
}

/// <summary>
/// 減価償却費の計算。
/// ・定額法: (取得原価 − 残存価額) ÷ 耐用年数 × 使った月数 / 12（簿記の検定での書き方。残存価額 0 も可）
/// ・200% 定率法: 期首の帳簿価額 × 償却率。その金額が「取得原価 × 保証率」（償却保証額）を下回る年からは、
///   その年の期首帳簿価額（改定取得価額）× 改定償却率 に切りかえる。最後は備忘価額 1 円を残す。
/// </summary>
public static class Depreciation
{
    /// <summary>200% 定率法の償却率・改定償却率・保証率（国税庁の償却率表。耐用年数 2〜10 年）</summary>
    public static readonly IReadOnlyDictionary<int, (decimal Rate, decimal RevisedRate, decimal GuaranteeRate)> Table200 =
        new Dictionary<int, (decimal, decimal, decimal)>
        {
            [2] = (1.000m, 0m, 0m),
            [3] = (0.667m, 1.000m, 0.11089m),
            [4] = (0.500m, 1.000m, 0.12499m),
            [5] = (0.400m, 0.500m, 0.10800m),
            [6] = (0.333m, 0.334m, 0.09911m),
            [7] = (0.286m, 0.334m, 0.08680m),
            [8] = (0.250m, 0.334m, 0.07909m),
            [9] = (0.222m, 0.250m, 0.07126m),
            [10] = (0.200m, 0.250m, 0.06552m),
        };

    public static bool SupportsDeclining(int usefulLife) => Table200.ContainsKey(usefulLife);

    /// <summary>定額法の償却率（1 ÷ 耐用年数 の小数第 3 位未満を切り上げ。税法の償却率表と同じ）</summary>
    public static decimal StraightLineRate(int usefulLife) => Math.Ceiling(1000m / usefulLife) / 1000m;

    /// <summary>
    /// 簿記の定額法（残存価額あり・月割）。1 円未満は切り捨て。
    /// </summary>
    public static long StraightLine(long cost, long residual, int usefulLife, int monthsUsed = 12)
    {
        Check(cost, usefulLife, monthsUsed);
        if (residual < 0 || residual > cost) throw new ArgumentOutOfRangeException(nameof(residual), "残存価額は 0 以上、取得原価以下にしてください。");
        return (long)Math.Floor((decimal)(cost - residual) / usefulLife * monthsUsed / 12m);
    }

    /// <summary>
    /// 税法の定額法（償却率をかける。残存価額なし、最後に 1 円を残す）。
    /// </summary>
    public static long StraightLineTax(long cost, long accumulated, int usefulLife, int monthsUsed = 12)
    {
        Check(cost, usefulLife, monthsUsed);
        long amount = (long)Math.Floor(cost * StraightLineRate(usefulLife) * monthsUsed / 12m);
        return Math.Clamp(amount, 0, Math.Max(0, cost - accumulated - 1));
    }

    /// <summary>
    /// 200% 定率法の、その年の減価償却費。accumulated は期首までの減価償却累計額。1 円未満は切り捨て。
    /// firstYearMonths は取得した年に使った月数（切りかえの年を正しく見つけるため）。
    /// </summary>
    public static long DecliningBalance(long cost, long accumulated, int usefulLife, int monthsUsed = 12, int firstYearMonths = 12)
    {
        Check(cost, usefulLife, monthsUsed);
        if (!Table200.TryGetValue(usefulLife, out var t)) throw new ArgumentOutOfRangeException(nameof(usefulLife), "定率法は耐用年数 2〜10 年に対応しています（医療機器・備品の範囲）。");
        long bookValue = cost - accumulated;
        if (bookValue <= 1) return 0;
        decimal guarantee = cost * t.GuaranteeRate;
        decimal normal = bookValue * t.Rate;
        decimal amount;
        if (usefulLife == 2 || normal >= guarantee)
        {
            amount = normal;
        }
        else
        {
            // 改定取得価額: 償却額が償却保証額を初めて下回った年の期首帳簿価額。
            // 切りかえたあとは毎年同じ金額（改定取得価額 × 改定償却率）
            long revisedBase = RevisedBase(cost, usefulLife, t.Rate, guarantee, firstYearMonths) ?? bookValue;
            amount = revisedBase * t.RevisedRate;
        }
        long full = (long)Math.Floor(amount);
        long withMonths = monthsUsed == 12 ? full : (long)Math.Floor(amount * monthsUsed / 12m);
        return Math.Clamp(withMonths, 0, bookValue - 1);
    }

    /// <summary>はじめから 1 年ずつ計算して、改定取得価額（切りかえた年の期首帳簿価額）を探す</summary>
    private static long? RevisedBase(long cost, int life, decimal rate, decimal guarantee, int firstYearMonths)
    {
        long bv = cost;
        for (int y = 0; y < life + 2; y++)
        {
            if (bv * rate < guarantee) return bv;
            bv -= (long)Math.Floor(y == 0 ? bv * rate * firstYearMonths / 12m : bv * rate);
        }
        return null;
    }

    /// <summary>はじめの年から最後の年までの償却の予定表（1 年目は使った月数で月割）</summary>
    public static IReadOnlyList<ScheduleRow> Schedule(long cost, long residual, int usefulLife, DepreciationMethod method, int firstYearMonths = 12, bool taxStyle = true)
    {
        var rows = new List<ScheduleRow>();
        long accumulated = 0;
        int maxYears = usefulLife + 2;
        for (int y = 1; y <= maxYears; y++)
        {
            int months = y == 1 ? firstYearMonths : 12;
            long amount = method switch
            {
                DepreciationMethod.DecliningBalance200 => DecliningBalance(cost, accumulated, usefulLife, months, firstYearMonths),
                _ when taxStyle => StraightLineTax(cost, accumulated, usefulLife, months),
                _ => Math.Min(StraightLine(cost, residual, usefulLife, months), cost - residual - accumulated),
            };
            if (amount <= 0) break;
            long opening = cost - accumulated;
            accumulated += amount;
            rows.Add(new ScheduleRow(y, opening, amount, accumulated, cost - accumulated));
        }
        return rows;
    }

    private static void Check(long cost, int usefulLife, int monthsUsed)
    {
        if (cost <= 0) throw new ArgumentOutOfRangeException(nameof(cost), "取得原価は 1 円以上にしてください。");
        if (usefulLife < 1 || usefulLife > 50) throw new ArgumentOutOfRangeException(nameof(usefulLife), "耐用年数は 1〜50 年にしてください。");
        if (monthsUsed < 1 || monthsUsed > 12) throw new ArgumentOutOfRangeException(nameof(monthsUsed), "使った月数は 1〜12 にしてください。");
    }
}

/// <summary>償却の予定表の 1 行</summary>
/// <param name="Year">何年目か</param>
/// <param name="OpeningBookValue">期首の帳簿価額</param>
/// <param name="Amount">その年の減価償却費</param>
/// <param name="Accumulated">期末の減価償却累計額</param>
/// <param name="ClosingBookValue">期末の帳簿価額</param>
public sealed record ScheduleRow(int Year, long OpeningBookValue, long Amount, long Accumulated, long ClosingBookValue);
