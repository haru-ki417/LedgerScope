using LedgerScope.Core.Accounts;
using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>有価証券の保有目的（どの科目で持つか）</summary>
internal static class Purpose
{
    public const string Trading = "売買目的有価証券";
    public const string HeldToMaturity = "満期保有目的債券";
    public const string Subsidiary = "子会社株式・関連会社株式";
    public const string AvailableForSale = "その他有価証券";

    public static string Code(string purpose) => purpose switch
    {
        Trading => TradingSecurities,
        HeldToMaturity => WellKnown.HeldToMaturity,
        Subsidiary => SubsidiaryStock,
        _ => WellKnown.AvailableForSale,
    };
}

/// <summary>株式を何回かに分けて買い、一部を売る（平均原価法）</summary>
public sealed class SecuritiesTrade : Topic
{
    public override string Id => "securities-trade";
    public override string Title => "有価証券の売買（平均原価法）";
    public override Grade Grade => Grade.Second;
    public override string Area => "有価証券";
    public override string Summary => "同じ銘柄を何回かに分けて買ったとき、手数料を含めた平均の単価で売却損益を出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("purpose", "保有目的", Purpose.Trading, Purpose.Trading, Purpose.AvailableForSale, Purpose.Subsidiary),
        Table("buys", "購入",
            [C("date", "日付", InputKind.Date), C("qty", "株数", InputKind.Whole, "株"), C("price", "1 株の単価", InputKind.Number, "円"), C("fee", "手数料")],
            ["2026-05-10", "1000", "800", "20,000"],
            ["2026-09-15", "1000", "850", "20,000"]),
        Pick("pay", "購入代金の支払", "未払金（後日払い）", "未払金（後日払い）", "普通預金", "当座預金"),
        Date("sellDate", "売却した日", new(2027, 1, 20)),
        Count("sellQty", "売却した株数", 1200, "株"),
        Num("sellPrice", "売却の 1 株の単価", 900, "円"),
        Money("sellFee", "売却の手数料", 0, "売却損益に含めます（支払手数料にする方法もあります）"),
        Pick("receive", "売却代金の受け取り", "未収入金（後日受け取り）", "未収入金（後日受け取り）", "普通預金", "当座預金"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string code = Purpose.Code(v.Choice("purpose"));
        string payCode = v.Choice("pay") switch { "普通預金" => OrdinaryDeposit, "当座預金" => CurrentDeposit, _ => OtherPayable };
        string recvCode = v.Choice("receive") switch { "普通預金" => OrdinaryDeposit, "当座預金" => CurrentDeposit, _ => OtherReceivable };
        var buys = v.Rows("buys");
        Require(buys.Count > 0, "購入を 1 行以上入れてください。");

        long qty = 0, cost = 0;
        var rows = new List<ResultRow>();
        foreach (var b in buys)
        {
            int q = b.Count("qty");
            Require(q > 0, $"購入 {b.No} 行目の株数は 1 以上にしてください。");
            long c = Round(q * b.Number("price")) + b.Money("fee");
            qty += q;
            cost += c;
            rows.Add(R(b.Text("date"), D(q), Y(c), D(c / (decimal)q, "#,0.##"), D(qty), Y(cost)));
            r.Entry("購入", b.Date("date"), $"株式 {q:#,0} 株を購入（@{D(b.Number("price"))}、手数料 {Y(b.Money("fee"))} 円を含める）", Dr(code, c), Cr(payCode, c));
        }
        r.Table("取得原価の推移", ["日付", "株数", "取得原価", "単価", "持株", "取得原価の累計"], rows);

        int sell = v.Count("sellQty");
        Require(sell > 0 && sell <= qty, $"売却した株数は 1〜{qty:#,0} 株にしてください。");
        decimal avg = cost / (decimal)qty;
        long soldCost = Round(avg * sell);
        long proceeds = Round(sell * v.Number("sellPrice")) - v.Money("sellFee");
        long gain = proceeds - soldCost;
        r.Step("平均の単価", D(avg, "#,0.##") + " 円", $"取得原価の合計 {Y(cost)} 円 ÷ {qty:#,0} 株");
        r.Step("売った株の帳簿価額", soldCost, $"@{D(avg, "#,0.##")} × {sell:#,0} 株");
        r.Step("売却代金（手数料を引いた額）", proceeds, $"@{D(v.Number("sellPrice"))} × {sell:#,0} 株 − {Y(v.Money("sellFee"))}");
        r.Step(gain >= 0 ? "売却益" : "売却損", Math.Abs(gain), "売却代金 − 帳簿価額", true);
        r.Step("残りの株", $"{qty - sell:#,0} 株・{Yen(cost - soldCost)}");

        bool afs = code == WellKnown.AvailableForSale || code == SubsidiaryStock;
        string gainCode = afs ? GainOnInvestmentSecurities : GainOnSecurities;
        string lossCode = afs ? LossOnInvestmentSecurities : LossOnSecurities;
        r.Entry("売却", v.Date("sellDate"), $"株式 {sell:#,0} 株を売却（@{D(v.Number("sellPrice"))}）",
            Dr(recvCode, proceeds), gain < 0 ? Dr(lossCode, -gain) : Dr(lossCode, 0), Cr(code, soldCost), Cr(gainCode, Math.Max(0, gain)));
        if (afs) r.Note("その他有価証券・子会社株式を売ったときの損益は、ふつう「投資有価証券売却益（損）」として特別損益に表示します。");
        return r;
    }
}

/// <summary>債券を利払日の間に売買したときの端数利息</summary>
public sealed class BondAccruedInterest : Topic
{
    public override string Id => "bond-accrued-interest";
    public override string Title => "債券の売買と端数利息";
    public override Grade Grade => Grade.Second;
    public override string Area => "有価証券";
    public override string Summary => "利払日と利払日の間に債券を売買したとき、前の利払日から売買の日までの利息（端数利息）を日割りで計算します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("role", "立場", "買った", "買った", "売った"),
        Pick("purpose", "保有目的", Purpose.Trading, Purpose.Trading, Purpose.HeldToMaturity, Purpose.AvailableForSale),
        Date("date", "売買した日", new(2026, 11, 18)),
        Date("prev", "直前の利払日", new(2026, 9, 30), "利払日の翌日から売買した日までを日割りにします（1 年 365 日）"),
        Money("face", "額面", 1_000_000),
        Pct("rate", "年利率", 0.73m),
        Num("price", "額面 100 円あたりの価格", 98.5m, "円"),
        Money("book", "売った債券の帳簿価額", 980_000, "売ったときだけ使います"),
        Pick("cash", "代金の受け払い", "当座預金", "当座預金", "普通預金", "現金", "未払金・未収入金"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long face = v.Money("face");
        Require(face > 0, "額面を入れてください。");
        var date = v.Date("date");
        var prev = v.Date("prev");
        Require(prev < date, "直前の利払日は、売買した日より前にしてください。");
        int days = Days(prev, date);
        long interest = Floor(face * Ratio(v.Number("rate")) * days / 365m);
        long price = Round(face * v.Number("price") / 100m);
        bool buy = v.Is("role", "買った");
        string code = Purpose.Code(v.Choice("purpose"));
        string cash = v.Choice("cash") switch
        {
            "普通預金" => OrdinaryDeposit,
            "現金" => Cash,
            "未払金・未収入金" => buy ? OtherPayable : OtherReceivable,
            _ => CurrentDeposit,
        };

        r.Step("日数", $"{days} 日", $"{prev:M/d} の翌日から {date:M/d} まで（片落とし）");
        r.Step("端数利息", interest, $"{Y(face)} × {P(v.Number("rate"))} × {days} 日 ÷ 365 日（円未満切り捨て）", true);
        r.Step("債券の代金", price, $"{Y(face)} × {D(v.Number("price"))} ÷ 100");
        if (buy)
        {
            r.Step("支払う合計", price + interest, "代金 + 端数利息");
            r.Entry("購入", date, "債券の購入（端数利息を含めて支払う）", Dr(code, price), Dr(SecuritiesInterest, interest), Cr(cash, price + interest));
            r.Note("買い手は、次の利払日に半年分の利息をまるごと受け取ります。立て替えた端数利息を「有価証券利息」の借方に入れておくと、受け取った利息との差がこの会社の持っていた期間の分になります。");
        }
        else
        {
            long book = v.Money("book");
            long gain = price - book;
            r.Step("帳簿価額", book);
            r.Step(gain >= 0 ? "売却益" : "売却損", Math.Abs(gain), "代金 − 帳簿価額", true);
            r.Step("受け取る合計", price + interest, "代金 + 端数利息");
            r.Entry("売却", date, "債券の売却（端数利息を含めて受け取る）",
                Dr(cash, price + interest), Dr(LossOnSecurities, Math.Max(0, -gain)), Cr(code, book), Cr(GainOnSecurities, Math.Max(0, gain)), Cr(SecuritiesInterest, interest));
        }
        return r;
    }
}

/// <summary>有価証券の期末評価（保有目的ごと）</summary>
public sealed class SecuritiesValuation : Topic
{
    public override string Id => "securities-valuation";
    public override string Title => "有価証券の期末評価";
    public override Grade Grade => Grade.Second;
    public override string Area => "有価証券";
    public override string Summary => "売買目的は時価に、その他有価証券は全部純資産直入法（税効果つき）で時価に、子会社株式は原価のまま評価します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("purpose", "保有目的", Purpose.AvailableForSale, Purpose.Trading, Purpose.AvailableForSale, Purpose.Subsidiary),
        Table("items", "銘柄",
            [C("name", "銘柄", InputKind.Text), C("book", "帳簿価額"), C("fair", "期末の時価")],
            ["B 社株式", "400,000", "460,000"],
            ["C 社株式", "300,000", "270,000"]),
        Date("date", "決算日", new(2027, 3, 31)),
        Pick("tax", "税効果会計", "適用する", "適用する", "適用しない"),
        Pct("taxRate", "法定実効税率", 30m),
        Pick("method", "売買目的の評価差額", "切放法", "切放法", "洗替法"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string purpose = v.Choice("purpose");
        var date = v.Date("date");
        var next = date.AddDays(1);
        var items = v.Rows("items");
        Require(items.Count > 0, "銘柄を 1 行以上入れてください。");
        var rows = items.Select(i => (Name: i.Text("name"), Book: i.Money("book"), Fair: i.Money("fair"))).ToList();
        r.Table("評価差額", ["銘柄", "帳簿価額", "時価", "評価差額"],
            [.. rows.Select(x => R(x.Name, Y(x.Book), Y(x.Fair), Y(x.Fair - x.Book))),
             Total("合計", Y(rows.Sum(x => x.Book)), Y(rows.Sum(x => x.Fair)), Y(rows.Sum(x => x.Fair - x.Book)))]);

        switch (purpose)
        {
            case Purpose.Trading:
            {
                long diff = rows.Sum(x => x.Fair - x.Book);
                r.Step(diff >= 0 ? "有価証券評価益" : "有価証券評価損", Math.Abs(diff), "時価 − 帳簿価額（銘柄の合計）", true);
                var lines = diff >= 0
                    ? new[] { Dr(TradingSecurities, diff), Cr(SecuritiesValuationGain, diff) }
                    : new[] { Dr(SecuritiesValuationLoss, -diff), Cr(TradingSecurities, -diff) };
                r.Adjusting("決算", date, "売買目的有価証券を時価に評価替え", lines);
                if (v.Is("method", "洗替法"))
                    r.Entry("翌期首", next, "評価差額の振り戻し（洗替法）", [.. lines.Select(l => l.Flipped())]);
                else r.Note("切放法では、時価にした金額がそのまま次の期の帳簿価額になります（振り戻しはしない）。");
                break;
            }
            case Purpose.AvailableForSale:
            {
                bool tax = v.Is("tax", "適用する");
                decimal rate = Ratio(v.Number("taxRate"));
                foreach (var x in rows)
                {
                    long diff = x.Fair - x.Book;
                    if (diff == 0) continue;
                    long t = tax ? Floor(Math.Abs(diff) * rate) : 0;
                    long net = Math.Abs(diff) - t;
                    var lines = diff > 0
                        ? new[] { Dr(WellKnown.AvailableForSale, diff), Cr(DeferredTaxLiability, t), Cr(ValuationDifference, net) }
                        : new[] { Dr(DeferredTaxAsset, t), Dr(ValuationDifference, net), Cr(WellKnown.AvailableForSale, -diff) };
                    r.Step($"{x.Name}: 評価差額", diff, "時価 − 帳簿価額");
                    if (tax) r.Step($"{x.Name}: {(diff > 0 ? "繰延税金負債" : "繰延税金資産")}", t, $"{Y(Math.Abs(diff))} × {P(v.Number("taxRate"))}");
                    r.Adjusting("決算", date, $"{x.Name}を時価に評価替え（全部純資産直入法）", lines);
                    r.Entry("翌期首", next, $"{x.Name}の評価差額の振り戻し", [.. lines.Select(l => l.Flipped())]);
                }
                r.Note("その他有価証券の評価差額は、損益計算書を通さず、純資産の「その他有価証券評価差額金」に直接入れます（全部純資産直入法）。翌期首には必ず振り戻します（洗替法）。");
                break;
            }
            default:
            {
                foreach (var x in rows)
                {
                    if (x.Fair <= x.Book / 2)
                    {
                        long loss = x.Book - x.Fair;
                        r.Step($"{x.Name}: 評価損（強制評価減）", loss, "時価が帳簿価額の半分以下に下がった", true);
                        r.Adjusting("決算", date, $"{x.Name}の時価が著しく下落したので評価損を計上", Dr(InvestmentSecuritiesValuationLoss, loss), Cr(SubsidiaryStock, loss));
                    }
                }
                r.Note("子会社株式・関連会社株式は、時価が変わっても取得原価のままにします。ただし時価がおおむね 50% 以上下がって回復の見込みがないときは、時価まで下げて評価損を出します（1 級）。");
                break;
            }
        }
        return r;
    }
}

/// <summary>満期保有目的債券の償却原価法（定額法）</summary>
public sealed class AmortizedCost : Topic
{
    public override string Id => "amortized-cost";
    public override string Title => "満期保有目的債券（償却原価法・定額法）";
    public override Grade Grade => Grade.Second;
    public override string Area => "有価証券";
    public override string Summary => "額面より安く（高く）買った債券の差額を、満期までの月数で割って毎期の利息に足していきます。";

    protected override IEnumerable<Input> Define() =>
    [
        Money("face", "額面", 2_000_000),
        Money("cost", "取得価額", 1_940_000),
        Date("acquired", "取得日", new(2026, 4, 1)),
        Date("maturity", "満期日", new(2031, 3, 31)),
        Date("date", "決算日", new(2027, 3, 31)),
        Pct("rate", "年利率（クーポン）", 1m),
        Pick("coupon", "利払日", "9 月末・3 月末", "9 月末・3 月末", "6 月末・12 月末", "3 月末（年 1 回）"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long face = v.Money("face"), cost = v.Money("cost");
        var acq = v.Date("acquired");
        var mat = v.Date("maturity");
        var date = v.Date("date");
        Require(mat > acq, "満期日は取得日より後にしてください。");
        int total = Months(acq, mat);
        long diff = face - cost;
        r.Step("額面と取得価額の差", diff, $"{Y(face)} − {Y(cost)}");
        r.Step("取得から満期までの月数", $"{total} か月");

        // 決算ごとの償却額（その期に持っていた月数で按分。最後の期で差額を合わせる）
        var rows = new List<ResultRow>();
        long amortized = 0;
        long thisYear = 0;
        var fyEnd = date;
        while (fyEnd.AddYears(-1) >= acq) fyEnd = fyEnd.AddYears(-1);
        int monthsSoFar = 0;
        for (var end = fyEnd; ; end = end.AddYears(1))
        {
            var start = end.AddYears(-1).AddDays(1);
            var from = start < acq ? acq : start;
            var to = end > mat ? mat : end;
            int m = Months(from, to);
            monthsSoFar += m;
            long cum = monthsSoFar >= total ? diff : Floor(diff * (decimal)monthsSoFar / total);
            long amount = cum - amortized;
            amortized = cum;
            rows.Add(R($"{end:yyyy/M/d}", $"{m}", Y(amount), Y(cost + amortized)));
            if (end == date) thisYear = amount;
            if (end >= mat || rows.Count > 60) break;
        }
        r.Table("償却のスケジュール", ["決算日", "月数", "償却額", "償却後の帳簿価額"], rows);
        r.Step("当期の償却額", thisYear, $"{Y(diff)} × 当期に持っていた月数 ÷ {total} か月", true);
        if (thisYear != 0)
            r.Adjusting("決算", date, "満期保有目的債券の償却原価法（定額法）",
                thisYear > 0 ? [Dr(HeldToMaturity, thisYear), Cr(SecuritiesInterest, thisYear)] : [Dr(SecuritiesInterest, -thisYear), Cr(HeldToMaturity, -thisYear)]);

        decimal rate = Ratio(v.Number("rate"));
        if (rate > 0)
        {
            int times = v.Is("coupon", "3 月末（年 1 回）") ? 1 : 2;
            long coupon = Floor(face * rate / times);
            r.Step("1 回の利息（クーポン）", coupon, $"{Y(face)} × {P(v.Number("rate"))}{(times == 2 ? " × 6/12" : "")}");
            r.Note("利払日には「現金（預金）/ 有価証券利息」でクーポンを受け取ります。決算日が利払日でなければ、前の利払日から決算日までの利息を未収収益として見越します。");
        }
        return r;
    }
}
