using LedgerScope.Core.Accounts;
using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>固定資産の科目と、その減価償却累計額</summary>
internal static class AssetKinds
{
    public static readonly string[] Names = ["備品", "建物", "車両運搬具", "機械装置", "構築物", "リース資産"];

    public static string Code(string name) => name switch
    {
        "建物" => Building,
        "車両運搬具" => Vehicle,
        "機械装置" => Machinery,
        "構築物" => Structures,
        "リース資産" => LeaseAssets,
        _ => Equipment,
    };

    public static string Accumulated(string assetCode) =>
        AccountPresets.Catalog.FirstOrDefault(a => a.IsContra && a.ContraOf == assetCode)?.Code ?? AccumulatedDepreciationEquipment;
}

/// <summary>減価償却の方法</summary>
internal static class DepMethods
{
    public const string Straight = "定額法";
    public const string Declining = "定率法（償却率を指定）";
    public const string Declining200 = "200% 定率法（税法の償却率表）";
    public const string Units = "生産高比例法";

    public static readonly string[] All = [Straight, Declining, Declining200, Units];
}

/// <summary>Topic の外から使う計算の道具</summary>
internal static class Topicx
{
    public static long Floor(decimal v) => (long)decimal.Truncate(v);
}

/// <summary>減価償却（定額法・定率法・200% 定率法・生産高比例法、月割）</summary>
public sealed class DepreciationTopic : Topic
{
    public override string Id => "depreciation";
    public override string Title => "減価償却（定額法・定率法・生産高比例法）";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "4 つの方法で当期の減価償却費を出します。期中に取得した資産は月割にし、償却の予定表も作ります。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "資産", "備品", AssetKinds.Names),
        Pick("method", "方法", DepMethods.Declining, DepMethods.All),
        Money("cost", "取得原価", 1_000_000),
        Date("acquired", "取得日", new(2025, 4, 1)),
        Date("date", "決算日", new(2027, 3, 31)),
        Money("accumulated", "期首の減価償却累計額", 200_000),
        Count("life", "耐用年数", 10, "年") with { Visible = x => !x.Is("method", DepMethods.Units) },
        Money("residual", "残存価額", 0) with { Visible = x => x.Choice("method") is DepMethods.Straight or DepMethods.Units },
        Pct("rate", "償却率", 20m) with { Visible = x => x.Is("method", DepMethods.Declining) },
        Num("totalUnits", "見積総利用量（総走行距離・総生産量）", 100_000, "km など") with { Visible = x => x.Is("method", DepMethods.Units) },
        Num("units", "当期の利用量", 18_000, "km など") with { Visible = x => x.Is("method", DepMethods.Units) },
        Pick("style", "記帳方法", "間接法", "間接法", "直接法"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string method = v.Choice("method");
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long cost = v.Money("cost"), residual = v.Money("residual"), acc = v.Money("accumulated");
        Require(cost > 0, "取得原価を入れてください。");
        Require(acc >= 0 && acc < cost, "期首の減価償却累計額は、0 以上・取得原価未満にしてください。");
        var acquired = v.Date("acquired");
        var date = v.Date("date");
        var fyStart = date.AddYears(-1).AddDays(1);
        Require(acquired <= date, "取得日は決算日以前にしてください。");
        int months = acquired >= fyStart ? Months(acquired, date) : 12;
        int firstYearMonths = Months(acquired, FirstYearEnd(acquired, date));
        int life = v.Count("life");
        if (method == DepMethods.Declining200) Require(Closing.Depreciation.SupportsDeclining(life), "200% 定率法は耐用年数 2〜10 年に対応しています。");
        Require(method == DepMethods.Units || life >= 1, "耐用年数を入れてください。");

        long amount;
        switch (method)
        {
            case DepMethods.Units:
            {
                decimal total = v.Number("totalUnits"), used = v.Number("units");
                Require(total > 0, "見積総利用量を入れてください。");
                amount = Math.Min(Floor((cost - residual) * used / total), cost - residual - acc);
                r.Step("当期の減価償却費", amount, $"({Y(cost)} − {Y(residual)}) × {D(used)} ÷ {D(total)}", true);
                break;
            }
            case DepMethods.Declining:
            {
                long annual = Floor((cost - acc) * Ratio(v.Number("rate")));
                amount = Floor(annual * months / 12m);
                r.Step("当期の減価償却費", amount, $"(取得原価 {Y(cost)} − 累計額 {Y(acc)}) × {P(v.Number("rate"))}{(months < 12 ? $" × {months}/12" : "")}", true);
                break;
            }
            case DepMethods.Declining200:
            {
                var t = Closing.Depreciation.Table200[life];
                amount = Closing.Depreciation.DecliningBalance(cost, acc, life, months, firstYearMonths);
                r.Step("償却率・改定償却率・保証率", $"{D(t.Rate)}・{D(t.RevisedRate)}・{D(t.GuaranteeRate, "0.#####")}");
                r.Step("償却保証額", Floor(cost * t.GuaranteeRate), "取得原価 × 保証率。ふつうの償却額がこれを下回ったら、改定償却率に切りかえ");
                r.Step("当期の減価償却費", amount, $"期首の帳簿価額 {Y(cost - acc)} × 償却率{(months < 12 ? $" × {months}/12" : "")}", true);
                break;
            }
            default:
                amount = Math.Min(Floor((decimal)(cost - residual) / life * months / 12m), cost - residual - acc);
                r.Step("当期の減価償却費", amount, $"({Y(cost)} − {Y(residual)}) ÷ {life} 年{(months < 12 ? $" × {months}/12" : "")}", true);
                break;
        }
        if (months < 12) r.Step("月割", $"{months} か月", $"{acquired:yyyy/M/d} に取得。取得した月から決算の月まで");
        r.Step("期末の帳簿価額", cost - acc - amount, "取得原価 − 期首の累計額 − 当期の減価償却費");

        if (method != DepMethods.Units)
        {
            var schedule = method switch
            {
                DepMethods.Declining200 => Closing.Depreciation.Schedule(cost, 0, life, Closing.DepreciationMethod.DecliningBalance200, firstYearMonths),
                DepMethods.Declining => DecliningSchedule(cost, v.Number("rate"), life, firstYearMonths),
                _ => Closing.Depreciation.Schedule(cost, residual, life, Closing.DepreciationMethod.StraightLine, firstYearMonths, taxStyle: false),
            };
            r.Table("償却の予定表", ["年目", "期首の帳簿価額", "減価償却費", "累計額", "期末の帳簿価額"],
                schedule.Select(s => R($"{s.Year} 年目", Y(s.OpeningBookValue), Y(s.Amount), Y(s.Accumulated), Y(s.ClosingBookValue))));
        }
        bool direct = v.Is("style", "直接法");
        r.Adjusting("決算", date, $"{N(assetCode)}の減価償却（{method}・{v.Choice("style")}）", Dr(Depreciation, amount), Cr(direct ? assetCode : AssetKinds.Accumulated(assetCode), amount));
        return r;
    }

    private static DateOnly FirstYearEnd(DateOnly acquired, DateOnly date)
    {
        var end = date;
        while (end.AddYears(-1) >= acquired) end = end.AddYears(-1);
        return end;
    }

    private static List<Closing.ScheduleRow> DecliningSchedule(long cost, decimal ratePct, int life, int firstYearMonths)
    {
        var rows = new List<Closing.ScheduleRow>();
        long acc = 0;
        for (int y = 1; y <= Math.Max(life, 1); y++)
        {
            long a = Topicx.Floor((cost - acc) * ratePct / 100m * (y == 1 ? firstYearMonths : 12) / 12m);
            if (a <= 0) break;
            rows.Add(new(y, cost - acc, a, acc + a, cost - acc - a));
            acc += a;
        }
        return rows;
    }
}

/// <summary>固定資産の売却・除却・廃棄・買換え（期中、月割の減価償却つき）</summary>
public sealed class AssetDisposal : Topic
{
    private const string Sale = "売却";
    private const string Retire = "除却（使うのをやめて保管）";
    private const string Scrap = "廃棄";
    private const string TradeIn = "買換え（下取り）";

    public override string Id => "asset-disposal";
    public override string Title => "固定資産の売却・除却・買換え";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "期中に手放した固定資産の、その期の減価償却費（月割）と帳簿価額を出し、売却損益・除却損を計算します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("event", "取引", Sale, Sale, Retire, Scrap, TradeIn),
        Pick("asset", "資産", "備品", AssetKinds.Names),
        Money("cost", "取得原価", 800_000),
        Money("accumulated", "期首の減価償却累計額", 480_000),
        Pick("method", "減価償却の方法", DepMethods.Straight, DepMethods.Straight, DepMethods.Declining),
        Count("life", "耐用年数", 5, "年") with { Visible = x => x.Is("method", DepMethods.Straight) },
        Money("residual", "残存価額", 0) with { Visible = x => x.Is("method", DepMethods.Straight) },
        Pct("rate", "償却率", 20m) with { Visible = x => x.Is("method", DepMethods.Declining) },
        Date("fyStart", "期首", new(2026, 4, 1)),
        Date("date", "手放した日", new(2026, 9, 30)),
        Money("price", "売却価額", 250_000) with { Visible = x => x.Is("event", Sale) },
        Money("scrapValue", "見積処分価額（貯蔵品にする）", 50_000) with { Visible = x => x.Is("event", Retire) },
        Money("scrapCost", "廃棄にかかった費用", 20_000) with { Visible = x => x.Is("event", Scrap) },
        Money("tradeIn", "下取り価額", 200_000) with { Visible = x => x.Is("event", TradeIn) },
        Money("newPrice", "新しい資産の価格", 1_000_000) with { Visible = x => x.Is("event", TradeIn) },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        string accCode = AssetKinds.Accumulated(assetCode);
        long cost = v.Money("cost"), acc = v.Money("accumulated");
        Require(acc < cost, "期首の減価償却累計額は、取得原価より小さくしてください。");
        var date = v.Date("date");
        int months = Months(v.Date("fyStart"), date);
        Require(months >= 0 && months <= 12, "手放した日は期首から 1 年以内にしてください。");
        long annual = v.Is("method", DepMethods.Straight)
            ? Floor((decimal)(cost - v.Money("residual")) / Math.Max(1, v.Count("life")))
            : Floor((cost - acc) * Ratio(v.Number("rate")));
        long dep = Math.Min(Floor(annual * months / 12m), cost - acc);
        long book = cost - acc - dep;
        r.Step("当期の減価償却費（月割）", dep, $"1 年分 {Y(annual)} × {months}/12");
        r.Step("手放したときの帳簿価額", book, "取得原価 − 期首の累計額 − 当期の減価償却費");

        string ev = v.Choice("event");
        if (ev == Sale)
        {
            long price = v.Money("price");
            long gain = price - book;
            r.Step(gain >= 0 ? "固定資産売却益" : "固定資産売却損", Math.Abs(gain), "売却価額 − 帳簿価額", true);
            r.Entry(ev, date, $"{N(assetCode)}を売却（代金は後日受け取り）",
                Dr(accCode, acc), Dr(Depreciation, dep), Dr(OtherReceivable, price), Dr(LossOnSaleOfFixedAssets, Math.Max(0, -gain)),
                Cr(assetCode, cost), Cr(GainOnSaleOfFixedAssets, Math.Max(0, gain)));
        }
        else if (ev == Retire)
        {
            long scrap = v.Money("scrapValue");
            long loss = book - scrap;
            r.Step("固定資産除却損", loss, "帳簿価額 − 見積処分価額", true);
            r.Entry(ev, date, $"{N(assetCode)}を除却（処分できる見込みの額は貯蔵品に）",
                Dr(accCode, acc), Dr(Depreciation, dep), Dr(Supplies, scrap), Dr(LossOnRetirement, Math.Max(0, loss)), Cr(assetCode, cost), Cr(GainOnSaleOfFixedAssets, Math.Max(0, -loss)));
        }
        else if (ev == Scrap)
        {
            long c = v.Money("scrapCost");
            r.Step("固定資産廃棄損", book + c, "帳簿価額 + 廃棄の費用", true);
            r.Entry(ev, date, $"{N(assetCode)}を廃棄（費用は現金で支払い）",
                Dr(accCode, acc), Dr(Depreciation, dep), Dr(LossOnRetirement, book + c), Cr(assetCode, cost), Cr(Cash, c));
            r.Note("廃棄の損は「固定資産廃棄損」とすることもあります。ここでは除却損の科目にまとめています。");
        }
        else
        {
            long tradeIn = v.Money("tradeIn"), newPrice = v.Money("newPrice");
            long gain = tradeIn - book;
            r.Step(gain >= 0 ? "固定資産売却益（下取り）" : "固定資産売却損（下取り）", Math.Abs(gain), "下取り価額 − 帳簿価額", true);
            r.Step("あとで払う額", newPrice - tradeIn, "新しい資産の価格 − 下取り価額");
            r.Entry(ev, date, $"{N(assetCode)}を下取りに出して買い換えた",
                Dr(assetCode, newPrice), Dr(accCode, acc), Dr(Depreciation, dep), Dr(LossOnSaleOfFixedAssets, Math.Max(0, -gain)),
                Cr(assetCode, cost), Cr(OtherPayable, newPrice - tradeIn), Cr(GainOnSaleOfFixedAssets, Math.Max(0, gain)));
        }
        return r;
    }
}

/// <summary>固定資産の割賦購入（利息を前払利息にして、支払のたびに費用にする）</summary>
public sealed class Installment : Topic
{
    public override string Id => "installment";
    public override string Title => "固定資産の割賦購入";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "分割払いで買った固定資産を現金正価で計上し、割賦総額との差（利息）を支払のたびに支払利息にします。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "資産", "備品", AssetKinds.Names),
        Date("date", "購入した日", new(2026, 12, 1)),
        Money("cashPrice", "現金正価", 1_200_000),
        Money("total", "割賦の支払総額", 1_260_000),
        Count("times", "支払の回数", 6, "回"),
        Date("first", "1 回目の支払日", new(2026, 12, 31)),
        Count("interval", "支払の間隔", 1, "か月"),
        Date("closing", "決算日", new(2027, 3, 31)),
        Pick("by", "代金の支払い方", "約束手形（営業外支払手形）", "約束手形（営業外支払手形）", "未払金"),
        Pick("interest", "利息の処理", "前払利息にして、支払ごとに費用へ", "前払利息にして、支払ごとに費用へ", "支払利息にして、決算で未経過分を前払に"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long cash = v.Money("cashPrice"), total = v.Money("total");
        int times = v.Count("times"), interval = v.Count("interval");
        Require(total >= cash, "支払総額は現金正価以上です。");
        Require(times >= 1 && times <= 120 && interval >= 1, "回数と間隔を入れてください。");
        long interest = total - cash;
        string payable = v.Choice("by").StartsWith("約束手形", StringComparison.Ordinal) ? NonTradeNotesPayable : OtherPayable;
        bool prepaid = v.Choice("interest").StartsWith("前払", StringComparison.Ordinal);
        r.Step("利息の総額", interest, "支払総額 − 現金正価");
        r.Step("1 回の支払額", total / times, $"{Y(total)} ÷ {times} 回");
        r.Step("1 回あたりの利息", interest / times, "定額法（毎回同じ額）");
        r.Entry("購入", v.Date("date"), $"{N(assetCode)}を割賦で購入", Dr(assetCode, cash), Dr(prepaid ? PrepaidInterest : InterestExpense, interest), Cr(payable, total));

        var closing = v.Date("closing");
        var rows = new List<ResultRow>();
        long paidInterest = 0;
        for (int i = 0; i < times; i++)
        {
            var day = v.Date("first").AddMonths(i * interval);
            long pay = i == times - 1 ? total - total / times * (times - 1) : total / times;
            long inst = i == times - 1 ? interest - interest / times * (times - 1) : interest / times;
            rows.Add(R($"{i + 1} 回目", $"{day:yyyy/M/d}", Y(pay), Y(inst), day <= closing ? "当期" : "翌期以降"));
            if (day > closing) continue;
            paidInterest += inst;
            r.Entry($"{i + 1} 回目の支払", day, $"割賦代金の支払（{i + 1} 回目）", Dr(payable, pay), Cr(CurrentDeposit, pay));
            if (prepaid) r.Entry($"{i + 1} 回目の支払", day, $"支払った回の利息を費用へ（{i + 1} 回目）", Dr(InterestExpense, inst), Cr(PrepaidInterest, inst));
        }
        r.Table("支払の予定", ["回", "支払日", "支払額", "うち利息", "期"], rows);
        r.Step("当期の支払利息", paidInterest, "決算日までに支払った回の利息", true);
        r.Step("決算日の前払利息", interest - paidInterest, "まだ支払っていない回の利息");
        if (!prepaid && interest - paidInterest > 0)
            r.Adjusting("決算", closing, "未経過の利息を前払利息に", Dr(PrepaidInterest, interest - paidInterest), Cr(InterestExpense, interest - paidInterest));
        return r;
    }
}

/// <summary>圧縮記帳（直接減額方式）</summary>
public sealed class Compression : Topic
{
    public override string Id => "compression";
    public override string Title => "圧縮記帳（国庫補助金・直接減額方式）";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "補助金で買った固定資産の取得原価を補助金の分だけ減らし、減らした後の額で減価償却します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "資産", "機械装置", AssetKinds.Names),
        Date("subsidyDate", "補助金を受け取った日", new(2026, 8, 20)),
        Money("subsidy", "国庫補助金", 1_000_000),
        Date("date", "資産を取得した日", new(2026, 10, 1)),
        Money("cost", "取得原価", 3_000_000),
        Date("closing", "決算日", new(2027, 3, 31)),
        Count("life", "耐用年数（定額法・残存価額 0）", 5, "年"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long subsidy = v.Money("subsidy"), cost = v.Money("cost");
        Require(subsidy <= cost, "補助金が取得原価を超えています。");
        var date = v.Date("date");
        var closing = v.Date("closing");
        int months = Months(date, closing);
        int life = Math.Max(1, v.Count("life"));
        long basis = cost - subsidy;
        long dep = Floor((decimal)basis / life * Math.Min(12, months) / 12m);
        r.Step("圧縮後の取得原価", basis, "取得原価 − 補助金", true);
        r.Step("当期の減価償却費", dep, $"{Y(basis)} ÷ {life} 年 × {Math.Min(12, months)}/12", true);
        r.Entry("補助金", v.Date("subsidyDate"), "国庫補助金を受け取った", Dr(OrdinaryDeposit, subsidy), Cr(SubsidyGain, subsidy));
        r.Entry("取得", date, $"{N(assetCode)}を取得", Dr(assetCode, cost), Cr(OrdinaryDeposit, cost));
        r.Entry("取得", date, "補助金の分を圧縮（直接減額）", Dr(CompressionLoss, subsidy), Cr(assetCode, subsidy));
        r.Adjusting("決算", closing, $"{N(assetCode)}の減価償却（圧縮後の額で）", Dr(Depreciation, dep), Cr(AssetKinds.Accumulated(assetCode), dep));
        r.Note("補助金の受贈益（収益）と圧縮損（費用）が同じ額で打ち消し合い、受け取った年に税金がかからないようにする方法です。そのぶん減価償却費が小さくなるので、税金は先に延びるだけです。");
        return r;
    }
}

/// <summary>無形固定資産（ソフトウェア・のれん・特許権）の償却</summary>
public sealed class Intangibles : Topic
{
    public override string Id => "intangibles";
    public override string Title => "無形固定資産の償却（ソフトウェア・のれん・特許権）";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "無形固定資産を残存価額 0・直接法・月割で償却します。前期から持っている分は、残りの月数で割ります。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("kind", "種類", "ソフトウェア", "ソフトウェア", "のれん", "特許権"),
        Money("cost", "取得原価", 1_500_000),
        Date("acquired", "取得日", new(2026, 7, 1)),
        Date("date", "決算日", new(2027, 3, 31)),
        Count("life", "償却期間（年）", 5, "年", "ソフトウェア（自社利用）5 年・のれん 20 年以内・特許権 8 年がよく出ます"),
        Money("bookValue", "期首の帳簿価額（前期から持っているとき）", 0, "当期に取得したなら 0 のまま"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        (string asset, string expense) = v.Choice("kind") switch
        {
            "のれん" => (Goodwill, GoodwillAmortization),
            "特許権" => (Patent, PatentAmortization),
            _ => (Software, SoftwareAmortization),
        };
        long cost = v.Money("cost");
        var acquired = v.Date("acquired");
        var date = v.Date("date");
        var fyStart = date.AddYears(-1).AddDays(1);
        int totalMonths = v.Count("life") * 12;
        Require(totalMonths > 0, "償却期間を入れてください。");
        long amount;
        if (acquired >= fyStart)
        {
            int m = Months(acquired, date);
            amount = Floor(cost * (decimal)m / totalMonths);
            r.Step("当期の償却額", amount, $"{Y(cost)} × {m}/{totalMonths} か月", true);
        }
        else
        {
            long book = v.Money("bookValue");
            Require(book > 0, "前期から持っている資産は、期首の帳簿価額を入れてください。");
            int elapsed = Months(acquired, fyStart.AddDays(-1));
            int remaining = Math.Max(1, totalMonths - elapsed);
            amount = Floor(book * (decimal)Math.Min(12, remaining) / remaining);
            r.Step("残りの月数", $"{remaining} か月", $"{totalMonths} か月 − 期首までに経過した {elapsed} か月");
            r.Step("当期の償却額", amount, $"期首の帳簿価額 {Y(book)} × 12 ÷ 残りの {remaining} か月", true);
        }
        r.Adjusting("決算", date, $"{N(asset)}の償却（直接法）", Dr(expense, amount), Cr(asset, amount));
        r.Note("無形固定資産は、減価償却累計額を使わず資産の科目から直接減らします（直接法）。自社で使うソフトウェアの開発中の支出は「ソフトウェア仮勘定」にためておき、完成したらソフトウェアに振り替えます。");
        return r;
    }
}

/// <summary>改良と修繕（資本的支出と収益的支出）・修繕引当金の取崩</summary>
public sealed class CapitalExpenditure : Topic
{
    public override string Id => "capital-expenditure";
    public override string Title => "改良と修繕（資本的支出・収益的支出）";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "工事の支出を、資産の価値を高める分（資本的支出）と元に戻す分（収益的支出）に分け、修繕引当金も取り崩します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "資産", "建物", AssetKinds.Names),
        Date("date", "工事が終わった日", new(2026, 11, 30)),
        Money("total", "工事の代金", 5_000_000),
        Money("capital", "そのうち資本的支出（改良）", 3_000_000),
        Money("provision", "修繕引当金の残高", 1_500_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long total = v.Money("total"), capital = v.Money("capital");
        Require(capital <= total, "資本的支出が代金を超えています。");
        long repair = total - capital;
        long use = Math.Min(repair, v.Money("provision"));
        r.Step("資本的支出（資産に足す）", capital);
        r.Step("収益的支出（修繕）", repair);
        r.Step("修繕引当金の取崩", use, "修繕の分のうち、引当金の残高まで");
        r.Step("修繕費（当期の費用）", repair - use, "修繕 − 取崩", true);
        r.Entry("工事", v.Date("date"), $"{N(assetCode)}の改良・修繕（代金は当座預金）", Dr(assetCode, capital), Dr(RepairProvision, use), Dr(Repairs, repair - use), Cr(CurrentDeposit, total));
        r.Note("資本的支出は資産の取得原価に足し、残りの耐用年数で減価償却します。");
        return r;
    }
}

/// <summary>建設仮勘定</summary>
public sealed class ConstructionInProgressTopic : Topic
{
    public override string Id => "construction-in-progress";
    public override string Title => "建設仮勘定（建設中の固定資産）";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "建設中に払った代金を建設仮勘定にためておき、完成して引き渡しを受けたら本来の科目に振り替えます。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "完成する資産", "建物", AssetKinds.Names),
        Table("payments", "完成までの支払",
            [C("date", "日付", InputKind.Date), C("amount", "支払額")],
            ["2026-05-01", "10,000,000"], ["2026-10-01", "10,000,000"]),
        Date("completed", "完成・引渡しの日", new(2027, 1, 10)),
        Money("total", "建設の代金の総額", 30_000_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long paid = 0;
        foreach (var p in v.Rows("payments"))
        {
            long a = p.Money("amount");
            paid += a;
            r.Entry("建設中", p.Date("date"), "建設の代金の一部を支払った", Dr(ConstructionInProgress, a), Cr(CurrentDeposit, a));
        }
        long total = v.Money("total");
        Require(total >= paid, "支払った額が総額を超えています。");
        r.Step("建設仮勘定（完成まで）", paid);
        r.Step("完成時に払う残り", total - paid);
        r.Entry("完成", v.Date("completed"), $"完成して引渡しを受けた（建設仮勘定を{N(assetCode)}へ）", Dr(assetCode, total), Cr(ConstructionInProgress, paid), Cr(CurrentDeposit, total - paid));
        r.Note("建設仮勘定は使い始めていないので、減価償却しません。完成した日から減価償却を始めます。");
        return r;
    }
}

/// <summary>火災（未決算）と保険金</summary>
public sealed class FireInsurance : Topic
{
    public override string Id => "fire-insurance";
    public override string Title => "火災と保険金（未決算）";
    public override Grade Grade => Grade.Second;
    public override string Area => "固定資産";
    public override string Summary => "保険をかけた資産が焼けたら帳簿価額を未決算にし、保険金が決まったら差額を保険差益か火災損失にします。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "焼けた資産", "建物", AssetKinds.Names),
        Date("date", "火災の日", new(2026, 12, 10)),
        Money("cost", "取得原価", 5_000_000),
        Money("accumulated", "減価償却累計額（火災の日まで）", 1_800_000),
        Money("insured", "保険金額（契約の額）", 4_000_000),
        Date("settled", "保険金が決まった日", new(2027, 1, 20)),
        Money("paid", "決まった保険金", 3_500_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long cost = v.Money("cost"), acc = v.Money("accumulated");
        long book = cost - acc;
        long insured = v.Money("insured");
        r.Step("焼けた資産の帳簿価額", book);
        if (insured <= 0)
        {
            r.Step("火災損失", book, "保険がないので帳簿価額をそのまま損失に", true);
            r.Entry("火災", v.Date("date"), $"{N(assetCode)}が焼失（保険なし）", Dr(AssetKinds.Accumulated(assetCode), acc), Dr(FireLoss, book), Cr(assetCode, cost));
            return r;
        }
        r.Entry("火災", v.Date("date"), $"{N(assetCode)}が焼失（保険金が決まるまで未決算）", Dr(AssetKinds.Accumulated(assetCode), acc), Dr(Unsettled, book), Cr(assetCode, cost));
        long paid = v.Money("paid");
        long diff = paid - book;
        r.Step(diff >= 0 ? "保険差益" : "火災損失", Math.Abs(diff), "決まった保険金 − 未決算", true);
        r.Entry("保険金の決定", v.Date("settled"), "保険金が決まった（入金は後日）", Dr(OtherReceivable, paid), Dr(FireLoss, Math.Max(0, -diff)), Cr(Unsettled, book), Cr(InsuranceGain, Math.Max(0, diff)));
        if (insured < book) r.Note("保険金額（契約の額）が帳簿価額より小さいときは、超える分を火災の日に火災損失にして、未決算は保険金額までにする方法もあります。");
        return r;
    }
}

/// <summary>減損会計</summary>
public sealed class Impairment : Topic
{
    public override string Id => "impairment";
    public override string Title => "減損会計（兆候・認識・測定）";
    public override Grade Grade => Grade.First;
    public override string Area => "固定資産";
    public override string Summary => "割引前の将来キャッシュ・フローが帳簿価額を下回ったら減損を認識し、回収可能価額（正味売却価額と使用価値の大きいほう）まで下げます。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "資産", "機械装置", AssetKinds.Names),
        Date("date", "決算日", new(2027, 3, 31)),
        Money("cost", "取得原価", 10_000_000),
        Money("accumulated", "減価償却累計額（当期分を含む）", 4_000_000),
        Money("netSale", "正味売却価額（売った場合の額 − 費用）", 3_800_000),
        Pct("rate", "割引率", 5m),
        Table("flows", "これから生む見込みのキャッシュ・フロー",
            [C("year", "何年後", InputKind.Whole, "年"), C("amount", "金額")],
            ["1", "1,000,000"], ["2", "1,000,000"], ["3", "1,000,000"], ["4", "1,000,000"], ["5", "1,000,000"]),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long book = v.Money("cost") - v.Money("accumulated");
        decimal rate = Ratio(v.Number("rate"));
        long undiscounted = 0;
        decimal pv = 0;
        var rows = new List<ResultRow>();
        foreach (var f in v.Rows("flows"))
        {
            int y = f.Count("year");
            long a = f.Money("amount");
            decimal factor = 1m / (decimal)Math.Pow((double)(1 + rate), y);
            undiscounted += a;
            pv += a * factor;
            rows.Add(R($"{y} 年後", Y(a), D(factor, "0.0000"), Y(Round(a * factor))));
        }
        long value = Round(pv);
        rows.Add(Total("合計", Y(undiscounted), "", Y(value)));
        r.Table("将来のキャッシュ・フロー", ["時期", "金額", "割引率", "現在価値"], rows);
        r.Step("帳簿価額", book);
        r.Step("割引前の将来キャッシュ・フロー", undiscounted);
        if (undiscounted >= book)
        {
            r.Step("判定", "割引前キャッシュ・フローが帳簿価額以上なので、減損を認識しません", strong: true);
            return r;
        }
        long recoverable = Math.Max(v.Money("netSale"), value);
        long loss = book - recoverable;
        r.Step("判定", "割引前キャッシュ・フローが帳簿価額を下回るので、減損を認識します");
        r.Step("使用価値", value, $"将来のキャッシュ・フローを {P(v.Number("rate"))} で割り引いた額");
        r.Step("回収可能価額", recoverable, $"正味売却価額 {Y(v.Money("netSale"))} と使用価値 {Y(value)} の大きいほう");
        r.Step("減損損失", loss, "帳簿価額 − 回収可能価額", true);
        r.Adjusting("決算", v.Date("date"), $"{N(assetCode)}の減損（直接控除）", Dr(ImpairmentLoss, loss), Cr(assetCode, loss));
        r.Note("減損した後は、下げた後の帳簿価額を残りの耐用年数で減価償却します。いちど計上した減損損失は戻し入れません。");
        return r;
    }
}

/// <summary>資産除去債務</summary>
public sealed class AssetRetirement : Topic
{
    public override string Id => "asset-retirement";
    public override string Title => "資産除去債務";
    public override Grade Grade => Grade.First;
    public override string Area => "固定資産";
    public override string Summary => "将来の取り壊し・原状回復の費用の現在価値を、資産と負債の両方に計上し、時の経過による利息を毎年足していきます。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("asset", "資産", "機械装置", AssetKinds.Names),
        Date("date", "取得日", new(2026, 4, 1)),
        Money("cost", "取得原価（除去費用を除く）", 10_000_000),
        Money("removal", "見積もった除去費用（耐用年数の終わり）", 1_000_000),
        Pct("rate", "割引率", 3m),
        Count("life", "耐用年数（定額法・残存価額 0）", 5, "年"),
        Money("actual", "実際の除去費用", 1_050_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string assetCode = AssetKinds.Code(v.Choice("asset"));
        long cost = v.Money("cost"), removal = v.Money("removal");
        int life = Math.Max(1, v.Count("life"));
        decimal rate = Ratio(v.Number("rate"));
        long obligation = Round(removal / (decimal)Math.Pow((double)(1 + rate), life));
        long asset = cost + obligation;
        r.Step("資産除去債務（取得時）", obligation, $"{Y(removal)} ÷ (1 + {P(v.Number("rate"))})^{life}", true);
        r.Step("資産に計上する額", asset, "取得原価 + 資産除去債務");
        var date = v.Date("date");
        r.Entry("取得", date, $"{N(assetCode)}を取得し、除去費用の現在価値を資産・負債に計上", Dr(assetCode, asset), Cr(CurrentDeposit, cost), Cr(AssetRetirementObligation, obligation));

        long annualDep = Floor((decimal)asset / life);
        long ob = obligation;
        var rows = new List<ResultRow>();
        for (int y = 1; y <= life; y++)
        {
            long interest = y == life ? removal - ob : Round(ob * rate);
            ob += interest;
            long dep = y == life ? asset - annualDep * (life - 1) : annualDep;
            rows.Add(R($"{y} 年目", Y(interest), Y(ob), Y(dep)));
            if (y == 1)
            {
                var end = date.AddYears(1).AddDays(-1);
                r.Adjusting("1 年目の決算", end, "時の経過による資産除去債務の増加（利息費用）", Dr(Depreciation, interest), Cr(AssetRetirementObligation, interest));
                r.Adjusting("1 年目の決算", end, $"{N(assetCode)}の減価償却（除去費用の分を含む）", Dr(Depreciation, dep), Cr(AssetKinds.Accumulated(assetCode), dep));
                r.Step("1 年目の利息費用", interest, $"期首の債務 {Y(obligation)} × {P(v.Number("rate"))}");
                r.Step("1 年目の減価償却費", dep, $"{Y(asset)} ÷ {life} 年");
            }
        }
        r.Table("資産除去債務の推移", ["年", "利息費用", "期末の債務", "減価償却費"], rows);
        long actual = v.Money("actual");
        var removed = date.AddYears(life).AddDays(-1);
        long diff = actual - removal;
        r.Step("履行差額", diff, "実際の除去費用 − 見積もった除去費用（減価償却費と同じ区分に表示）");
        r.Entry("除去", removed, "資産を除去し、資産除去債務を履行", Dr(AssetRetirementObligation, removal), Dr(Depreciation, Math.Max(0, diff)), Cr(CurrentDeposit, actual), Cr(Depreciation, Math.Max(0, -diff)));
        r.Note("時の経過による調整額（利息費用）と履行差額は、損益計算書では減価償却費と同じ区分に表示します。");
        return r;
    }
}
