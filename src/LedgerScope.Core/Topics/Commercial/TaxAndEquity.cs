using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>税効果会計</summary>
public sealed class DeferredTax : Topic
{
    private static readonly string[] Kinds =
    [
        "貸倒引当金の繰入限度超過額",
        "減価償却費の償却限度超過額",
        "その他の引当金（賞与・退職給付など）の損金不算入",
        "その他有価証券の評価差額（評価損）",
        "その他有価証券の評価差額（評価益）",
    ];

    public override string Id => "deferred-tax";
    public override string Title => "税効果会計";
    public override Grade Grade => Grade.Second;
    public override string Area => "税金";
    public override string Summary => "会計の費用と税法の損金のずれ（一時差異）に実効税率を掛け、繰延税金資産・負債と法人税等調整額を出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        Pct("rate", "法定実効税率", 30m),
        new Input("items", "一時差異", InputKind.Text)
        {
            Columns = [new("kind", "種類", InputKind.Choice, Kinds), new("start", "期首の差異", InputKind.Money), new("end", "期末の差異", InputKind.Money)],
            DefaultRows = [[Kinds[0], "20,000", "30,000"], [Kinds[1], "0", "60,000"]],
        },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        decimal rate = Ratio(v.Number("rate"));
        var rows = new List<ResultRow>();
        long plChange = 0, dtaEnd = 0, dtlEnd = 0;
        foreach (var it in v.Rows("items"))
        {
            int k = Array.IndexOf(Kinds, it.Text("kind"));
            Require(k >= 0, $"一時差異 {it.No} 行目の種類を選んでください。");
            long s = it.Money("start"), e = it.Money("end");
            long ds = Floor(s * rate), de = Floor(e * rate);
            rows.Add(R(it.Text("kind"), Y(s), Y(e), Y(de - ds)));
            if (k <= 2)
            {
                plChange += de - ds;
                dtaEnd += de;
            }
            else if (k == 3)
            {
                dtaEnd += de;
                r.Note("その他有価証券の評価差額の税効果は、法人税等調整額を使わず、評価差額金から直接差し引きます（「有価証券の期末評価」の論点）。");
            }
            else dtlEnd += de;
        }
        r.Table("一時差異と繰延税金", ["種類", "期首の差異", "期末の差異", "繰延税金の増減"], rows);
        r.Step("法人税等調整額", -plChange, plChange >= 0 ? "繰延税金資産が増えた分だけ、法人税等を減らす（貸方）" : "繰延税金資産が減った分だけ、法人税等を増やす（借方）", true);
        r.Step("期末の繰延税金資産", dtaEnd);
        if (dtlEnd > 0) r.Step("期末の繰延税金負債", dtlEnd);
        if (plChange > 0) r.Adjusting("決算", date, "税効果会計（将来減算一時差異の増加）", Dr(DeferredTaxAsset, plChange), Cr(DeferredTaxExpense, plChange));
        else if (plChange < 0) r.Adjusting("決算", date, "税効果会計（将来減算一時差異の解消）", Dr(DeferredTaxExpense, -plChange), Cr(DeferredTaxAsset, -plChange));
        r.Note("貸借対照表では、繰延税金資産と繰延税金負債を相殺し、差額を「投資その他の資産」か「固定負債」に表示します。");
        return r;
    }
}

/// <summary>課税所得と法人税等</summary>
public sealed class TaxableIncome : Topic
{
    public override string Id => "taxable-income";
    public override string Title => "課税所得と法人税等";
    public override Grade Grade => Grade.Second;
    public override string Area => "税金";
    public override string Summary => "税引前当期純利益に、損金にならない費用（加算）と益金にならない収益（減算）を調整して課税所得を出し、法人税等を計算します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        Money("pretax", "税引前当期純利益", 1_000_000),
        new Input("adjust", "申告調整", InputKind.Text)
        {
            Columns = [new("name", "内容", InputKind.Text), new("way", "加算・減算", InputKind.Choice, ["加算", "減算"]), new("amount", "金額", InputKind.Money)],
            DefaultRows = [["貸倒引当金の繰入限度超過額", "加算", "30,000"], ["減価償却費の償却限度超過額", "加算", "60,000"], ["受取配当金の益金不算入額", "減算", "0"]],
        },
        Pct("rate", "税率", 30m),
        Money("interim", "中間納付額（仮払法人税等）", 150_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long pretax = v.Money("pretax");
        long add = 0, sub = 0;
        var rows = new List<ResultRow> { R("税引前当期純利益", Y(pretax)) };
        foreach (var a in v.Rows("adjust"))
        {
            long amt = a.Money("amount");
            if (amt == 0) continue;
            bool plus = a.Text("way") != "減算";
            if (plus) add += amt; else sub += amt;
            rows.Add(R((plus ? "（加算）" : "（減算）") + a.Text("name"), Y(plus ? amt : -amt)));
        }
        long income = pretax + add - sub;
        rows.Add(Total("課税所得", Y(income)));
        r.Table("申告調整", ["項目", "金額"], rows);
        long tax = Math.Max(0, Floor(income * Ratio(v.Number("rate")) / 100m) * 100);
        long interim = v.Money("interim");
        r.Step("課税所得", income, "税引前当期純利益 + 加算 − 減算");
        r.Step("法人税、住民税及び事業税", tax, $"課税所得 × {P(v.Number("rate"))}（100 円未満切り捨て）", true);
        r.Step("未払法人税等", tax - interim, "法人税等 − 中間納付額");
        r.Adjusting("決算", v.Date("date"), "法人税等の計上", Dr(IncomeTaxes, tax), Cr(PrepaidIncomeTax, Math.Min(interim, tax)), Cr(IncomeTaxPayable, Math.Max(0, tax - interim)));
        if (interim > tax) r.Note("中間納付が多すぎた分は、還付される見込みとして「未収還付法人税等」にします。");
        r.Note("加算した差異のうち、将来に解消するもの（一時差異）は、税効果会計で繰延税金資産にします。");
        return r;
    }
}

/// <summary>株式の発行（設立・増資）</summary>
public sealed class StockIssuance : Topic
{
    public override string Id => "stock-issuance";
    public override string Title => "株式の発行（設立・増資）";
    public override Grade Grade => Grade.Second;
    public override string Area => "純資産";
    public override string Summary => "払い込まれた額のうち、資本金にする額と資本準備金にする額を分けます（会社法の最低限は半分）。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("when", "場面", "増資", "設立", "増資"),
        Date("date", "払込の日", new(2026, 10, 1)),
        Count("shares", "発行した株数", 1000, "株"),
        Money("price", "1 株の払込金額", 60_000),
        Pick("capital", "資本金にする額", "会社法の最低限（半分）", "全額", "会社法の最低限（半分）"),
        Money("cost", "株式の発行にかかった費用", 300_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long total = v.Count("shares") * v.Money("price");
        long capital = v.Is("capital", "全額") ? total : (total + 1) / 2;
        r.Step("払込の総額", total, $"{v.Count("shares"):#,0} 株 × {Y(v.Money("price"))}");
        r.Step("資本金", capital, v.Is("capital", "全額") ? "原則は全額" : "最低でも払込の総額の 2 分の 1", true);
        r.Step("資本準備金", total - capital, "資本金にしなかった残り");
        var date = v.Date("date");
        r.Entry("払込", date, v.Is("when", "設立") ? "会社を設立し、株式を発行" : "増資のため株式を発行", Dr(CurrentDeposit, total), Cr(Capital, capital), Cr(CapitalReserve, total - capital));
        long cost = v.Money("cost");
        bool founding = v.Is("when", "設立");
        if (cost > 0) r.Entry("費用", date, founding ? "設立の費用を支払った" : "株式の発行の費用を支払った", Dr(founding ? OrganizationCost : StockIssuanceCost, cost), Cr(Cash, cost));
        r.Note("設立のときの株式発行の費用は「創立費」、増資のときは「株式交付費」（どちらも営業外費用）にします。");
        return r;
    }
}

/// <summary>剰余金の配当と処分（準備金の積立）</summary>
public sealed class Dividends : Topic
{
    public override string Id => "dividends";
    public override string Title => "剰余金の配当と処分（利益準備金の積立）";
    public override Grade Grade => Grade.Second;
    public override string Area => "純資産";
    public override string Summary => "配当のとき、配当の 10 分の 1 を、準備金の合計が資本金の 4 分の 1 になるまで積み立てます。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "株主総会の日", new(2026, 6, 25)),
        Money("capital", "資本金", 10_000_000),
        Money("capitalReserve", "資本準備金", 1_500_000),
        Money("legalReserve", "利益準備金", 700_000),
        Money("dividend", "配当金", 800_000),
        Pick("source", "配当の財源", "繰越利益剰余金", "繰越利益剰余金", "その他資本剰余金"),
        Money("general", "別途積立金の積立", 200_000),
        Date("payDate", "配当金を払った日", new(2026, 6, 30)),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long cap = v.Money("capital"), cr = v.Money("capitalReserve"), lr = v.Money("legalReserve"), div = v.Money("dividend");
        long limit = Math.Max(0, cap / 4 - (cr + lr));
        long tenth = div / 10;
        long reserve = Math.Min(tenth, limit);
        bool capitalSource = v.Is("source", "その他資本剰余金");
        r.Step("配当の 10 分の 1", tenth, $"{Y(div)} × 1/10");
        r.Step("積み立てられる上限", limit, $"資本金 {Y(cap)} × 1/4 − (資本準備金 {Y(cr)} + 利益準備金 {Y(lr)})");
        r.Step(capitalSource ? "資本準備金の積立" : "利益準備金の積立", reserve, "小さいほう", true);
        long general = capitalSource ? 0 : v.Money("general");
        string from = capitalSource ? OtherCapitalSurplus : RetainedEarnings;
        r.Entry("株主総会", v.Date("date"), $"剰余金の配当と処分（{v.Choice("source")}から）",
            Dr(from, div + reserve + general), Cr(DividendsPayable, div), Cr(capitalSource ? CapitalReserve : LegalReserve, reserve), Cr(GeneralReserve, general));
        r.Entry("支払", v.Date("payDate"), "配当金を支払った", Dr(DividendsPayable, div), Cr(CurrentDeposit, div));
        r.Note("その他資本剰余金から配当したときは資本準備金を、繰越利益剰余金から配当したときは利益準備金を積み立てます。");
        return r;
    }
}

/// <summary>合併・事業譲受（のれん）</summary>
public sealed class Merger : Topic
{
    private static readonly string[] AssetNames = ["現金", "売掛金", "繰越商品", "建物", "備品", "土地"];
    private static readonly string[] LiabilityNames = ["買掛金", "短期借入金", "長期借入金"];

    public override string Id => "merger";
    public override string Title => "合併・事業譲受（のれん）";
    public override Grade Grade => Grade.Second;
    public override string Area => "純資産";
    public override string Summary => "受け入れた資産・負債を時価で計上し、払った対価（株式・現金）との差をのれん（または負ののれん発生益）にします。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("kind", "取引", "合併（株式を交付）", "合併（株式を交付）", "事業譲受（現金で支払）"),
        Date("date", "合併・譲受の日", new(2026, 10, 1)),
        new Input("assets", "受け入れた資産（時価）", InputKind.Text)
        {
            Columns = [new("name", "科目", InputKind.Choice, AssetNames), new("amount", "時価", InputKind.Money)],
            DefaultRows = [["売掛金", "20,000,000"], ["建物", "18,000,000"], ["土地", "12,000,000"]],
        },
        new Input("liabilities", "引き受けた負債（時価）", InputKind.Text)
        {
            Columns = [new("name", "科目", InputKind.Choice, LiabilityNames), new("amount", "時価", InputKind.Money)],
            DefaultRows = [["買掛金", "12,000,000"], ["長期借入金", "18,000,000"]],
        },
        Count("shares", "交付した株数", 1000, "株") with { Visible = x => x.Choice("kind").StartsWith("合併", StringComparison.Ordinal) },
        Money("sharePrice", "1 株の時価", 25_000) with { Visible = x => x.Choice("kind").StartsWith("合併", StringComparison.Ordinal) },
        Money("toCapital", "そのうち資本金にする額", 15_000_000) with { Visible = x => x.Choice("kind").StartsWith("合併", StringComparison.Ordinal) },
        Money("cash", "支払った現金", 22_000_000) with { Visible = x => x.Choice("kind").StartsWith("事業", StringComparison.Ordinal) },
    ];

    private static string AssetCode(string name) => name switch
    {
        "現金" => Cash,
        "売掛金" => AccountsReceivable,
        "繰越商品" => Inventory,
        "建物" => Building,
        "備品" => Equipment,
        _ => Land,
    };

    private static string LiabilityCode(string name) => name switch
    {
        "短期借入金" => ShortTermDebt,
        "長期借入金" => LongTermDebt,
        _ => AccountsPayable,
    };

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var assets = v.Rows("assets").Select(x => (Code: AssetCode(x.Text("name")), Amount: x.Money("amount"))).ToList();
        var liabilities = v.Rows("liabilities").Select(x => (Code: LiabilityCode(x.Text("name")), Amount: x.Money("amount"))).ToList();
        long net = assets.Sum(a => a.Amount) - liabilities.Sum(l => l.Amount);
        bool merger = v.Choice("kind").StartsWith("合併", StringComparison.Ordinal);
        long consideration = merger ? v.Count("shares") * v.Money("sharePrice") : v.Money("cash");
        long goodwill = consideration - net;
        r.Step("受け入れた純資産（時価）", net, "資産の時価 − 負債の時価");
        r.Step(merger ? "交付した株式の時価" : "支払った現金", consideration);
        r.Step(goodwill >= 0 ? "のれん" : "負ののれん発生益", Math.Abs(goodwill), "対価 − 純資産", true);
        var lines = new List<LedgerScope.Core.Journal.JournalLine>();
        lines.AddRange(assets.Select(a => Dr(a.Code, a.Amount)));
        if (goodwill > 0) lines.Add(Dr(Goodwill, goodwill));
        lines.AddRange(liabilities.Select(l => Cr(l.Code, l.Amount)));
        if (merger)
        {
            long cap = Math.Min(v.Money("toCapital"), consideration);
            lines.Add(Cr(Capital, cap));
            lines.Add(Cr(CapitalReserve, consideration - cap));
            r.Step("資本金・資本準備金", $"{Yen(cap)}・{Yen(consideration - cap)}");
        }
        else lines.Add(Cr(CurrentDeposit, consideration));
        if (goodwill < 0) lines.Add(Cr(NegativeGoodwill, -goodwill));
        r.Entry(merger ? "合併" : "事業譲受", v.Date("date"), merger ? "吸収合併（株式を交付）" : "事業を譲り受けた（現金で支払）", [.. lines]);
        r.Note("のれんは 20 年以内に定額法で償却します（「無形固定資産の償却」の論点）。負ののれんは、発生した期の特別利益にします。");
        return r;
    }
}

/// <summary>自己株式（取得・処分・消却）</summary>
public sealed class TreasuryStockTopic : Topic
{
    public override string Id => "treasury-stock";
    public override string Title => "自己株式（取得・処分・消却）";
    public override Grade Grade => Grade.First;
    public override string Area => "純資産";
    public override string Summary => "自社の株式を買い戻したら株主資本から差し引き、売ったときの差額や消したときの額は、その他資本剰余金で調整します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("buyDate", "取得した日", new(2026, 7, 1)),
        Count("buyShares", "取得した株数", 1000, "株"),
        Money("buyPrice", "1 株の取得価額", 5_000),
        Money("fee", "取得の手数料", 50_000),
        Date("sellDate", "処分した日", new(2026, 11, 1)),
        Count("sellShares", "処分した株数", 400, "株"),
        Money("sellPrice", "1 株の処分価額", 6_000),
        Date("retireDate", "消却した日", new(2027, 2, 1)),
        Count("retireShares", "消却した株数", 300, "株"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        int bought = v.Count("buyShares"), sold = v.Count("sellShares"), retired = v.Count("retireShares");
        Require(sold + retired <= bought, "処分と消却の株数の合計が、取得した株数を超えています。");
        long unit = v.Money("buyPrice");
        long cost = bought * unit;
        r.Entry("取得", v.Date("buyDate"), "自己株式を取得（手数料は費用）", Dr(TreasuryStock, cost), Dr(CommissionPaid, v.Money("fee")), Cr(CurrentDeposit, cost + v.Money("fee")));
        long soldCost = sold * unit;
        long proceeds = sold * v.Money("sellPrice");
        long diff = proceeds - soldCost;
        r.Step("処分差額", diff, "処分価額 − 帳簿価額。プラスは自己株式処分差益、マイナスは差損", true);
        if (sold > 0)
            r.Entry("処分", v.Date("sellDate"), "自己株式を処分", Dr(CurrentDeposit, proceeds), Dr(OtherCapitalSurplus, Math.Max(0, -diff)), Cr(TreasuryStock, soldCost), Cr(OtherCapitalSurplus, Math.Max(0, diff)));
        long retiredCost = retired * unit;
        if (retired > 0) r.Entry("消却", v.Date("retireDate"), "自己株式を消却（その他資本剰余金を減らす）", Dr(OtherCapitalSurplus, retiredCost), Cr(TreasuryStock, retiredCost));
        r.Step("残った自己株式", (bought - sold - retired) * unit, $"{bought - sold - retired:#,0} 株 × {Y(unit)}");
        r.Note("取得の手数料は、自己株式の額に含めず「支払手数料」（営業外費用）にします。その他資本剰余金が足りずマイナスになったら、決算で繰越利益剰余金から補います。");
        return r;
    }
}

/// <summary>社債（発行・償却原価法（利息法）・買入償還）</summary>
public sealed class BondsTopic : Topic
{
    public override string Id => "bonds";
    public override string Title => "社債（償却原価法・買入償還）";
    public override Grade Grade => Grade.First;
    public override string Area => "社債";
    public override string Summary => "額面より安く発行した社債の差額を、利息法（実効利子率）か定額法で毎期の社債利息に足し、途中で買い入れたときの償還損益を出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "発行の日", new(2026, 4, 1)),
        Money("face", "額面の総額", 10_000_000),
        Num("price", "額面 100 円あたりの発行価額", 97, "円"),
        Count("years", "償還までの年数", 5, "年"),
        Pct("coupon", "クーポンの利率（年 1 回、期末払い）", 1m),
        Pick("method", "償却原価法", "利息法", "利息法", "定額法"),
        Pct("effective", "実効利子率", 1.63m) with { Visible = x => x.Is("method", "利息法") },
        Count("redeemYear", "買入償還した年（期首。しないなら 0）", 3, "年目"),
        Pct("redeemRatio", "買い入れた割合（額面に対して）", 40m),
        Num("redeemPrice", "買入価額（額面 100 円あたり）", 98.5m, "円"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long face = v.Money("face");
        long issued = Round(face * v.Number("price") / 100m);
        int years = Math.Max(1, v.Count("years"));
        decimal coupon = Ratio(v.Number("coupon"));
        decimal eff = Ratio(v.Number("effective"));
        bool interestMethod = v.Is("method", "利息法");
        var date = v.Date("date");
        r.Step("発行価額", issued, $"{Y(face)} × {D(v.Number("price"))} ÷ 100");
        r.Entry("発行", date, "社債を発行", Dr(CurrentDeposit, issued), Cr(Bonds, issued));

        var rows = new List<ResultRow>();
        long book = issued;
        var schedule = new List<(int Year, long Opening, long Interest, long Coupon, long Amort, long Closing)>();
        for (int y = 1; y <= years; y++)
        {
            long c = Floor(face * coupon);
            long interest = interestMethod ? Round(book * eff) : c + (face - issued) / years;
            if (y == years) interest = face - book + c;
            long amort = interest - c;
            schedule.Add((y, book, interest, c, amort, book + amort));
            rows.Add(R($"{y} 年目", Y(book), Y(interest), Y(c), Y(amort), Y(book + amort)));
            book += amort;
        }
        r.Table("償却のスケジュール", ["年", "期首の帳簿価額", "社債利息", "クーポン", "償却額", "期末の帳簿価額"], rows);
        var first = schedule[0];
        var end1 = date.AddYears(1).AddDays(-1);
        r.Step("1 年目の社債利息", first.Interest, interestMethod ? $"期首の帳簿価額 {Y(first.Opening)} × 実効利子率 {P(v.Number("effective"))}" : $"クーポン + (額面 − 発行価額) ÷ {years} 年", true);
        r.Entry("1 年目の利払", end1, "クーポンを支払った", Dr(BondInterest, first.Coupon), Cr(CurrentDeposit, first.Coupon));
        r.Adjusting("1 年目の決算", end1, $"償却原価法（{v.Choice("method")}）", Dr(BondInterest, first.Amort), Cr(Bonds, first.Amort));

        int ry = v.Count("redeemYear");
        if (ry >= 1 && ry <= years)
        {
            var at = schedule[ry - 1];
            decimal ratio = Ratio(v.Number("redeemRatio"));
            long bookPart = Round(at.Opening * ratio);
            long paid = Round(face * ratio * v.Number("redeemPrice") / 100m);
            long gain = bookPart - paid;
            r.Step("買い入れた分の帳簿価額", bookPart, $"{ry} 年目の期首の帳簿価額 {Y(at.Opening)} × {P(v.Number("redeemRatio"))}");
            r.Step(gain >= 0 ? "社債償還益" : "社債償還損", Math.Abs(gain), "帳簿価額 − 買入価額", true);
            r.Entry("買入償還", date.AddYears(ry - 1), "社債の一部を買入償還", Dr(Bonds, bookPart), Dr(LossOnBondRedemption, Math.Max(0, -gain)), Cr(CurrentDeposit, paid), Cr(GainOnBondRedemption, Math.Max(0, gain)));
        }
        r.Note("期中に買い入れたときは、買い入れた日までの償却額を先に計上してから、償還損益を出します。");
        return r;
    }
}
