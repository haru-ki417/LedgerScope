using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>売上原価（棚卸減耗損・商品評価損）</summary>
public sealed class CostOfSalesTopic : Topic
{
    public override string Id => "cost-of-sales";
    public override string Title => "売上原価（棚卸減耗損・商品評価損）";
    public override Grade Grade => Grade.Second;
    public override string Area => "商品売買";
    public override string Summary => "帳簿の在庫と実地棚卸の差（減耗）と、売れる値段が原価を下回った分（評価損）を出し、売上原価を計算します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        Money("beginning", "期首の商品（繰越商品）", 300_000),
        Money("purchases", "当期の仕入", 3_000_000),
        Count("bookQty", "帳簿の数量", 1000, "個"),
        Count("actualQty", "実地棚卸の数量", 950, "個"),
        Num("unitCost", "1 個の原価", 400, "円"),
        Num("nrv", "1 個の正味売却価額", 380, "円", "売れる見込みの値段から、売るためにかかる費用を引いた額"),
        Pick("account", "売上原価を計算する勘定", "仕入", "仕入", "売上原価"),
        Pick("shrinkTo", "棚卸減耗損の表示", "販売費及び一般管理費", "販売費及び一般管理費", "売上原価に含める"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        int bookQty = v.Count("bookQty"), actual = v.Count("actualQty");
        Require(actual <= bookQty, "実地棚卸の数量が帳簿より多いときは、帳簿の記入もれを先に直してください。");
        decimal cost = v.Number("unitCost"), nrv = v.Number("nrv");
        long beginning = v.Money("beginning"), purchases = v.Money("purchases");
        long ending = Round(bookQty * cost);
        long shrink = Round((bookQty - actual) * cost);
        long writedown = nrv < cost ? Round(actual * (cost - nrv)) : 0;
        long cogs = beginning + purchases - ending;
        bool inCogs = v.Is("shrinkTo", "売上原価に含める");

        r.Step("期末の帳簿棚卸高", ending, $"{bookQty:#,0} 個 × @{D(cost)}");
        r.Step("棚卸減耗損", shrink, $"({bookQty:#,0} − {actual:#,0}) 個 × 原価 @{D(cost)}");
        r.Step("商品評価損", writedown, nrv < cost ? $"{actual:#,0} 個 × (原価 @{D(cost)} − 正味売却価額 @{D(nrv)})" : "正味売却価額が原価以上なので 0");
        r.Step("売上原価（減耗・評価損の前）", cogs, "期首 + 仕入 − 期末の帳簿棚卸高");
        long final = cogs + writedown + (inCogs ? shrink : 0);
        r.Step("損益計算書の売上原価", final, "評価損は売上原価に含める" + (inCogs ? "。減耗損も含める" : "。減耗損は販売費及び一般管理費"), true);
        r.Step("貸借対照表の商品", ending - shrink - writedown, "帳簿棚卸高 − 減耗損 − 評価損");

        string acc = v.Is("account", "仕入") ? Purchases : CostOfGoodsSold;
        if (acc == Purchases)
        {
            r.Adjusting("決算", date, "期首の商品を仕入へ", Dr(Purchases, beginning), Cr(Inventory, beginning));
            r.Adjusting("決算", date, "期末の商品を仕入から差し引く", Dr(Inventory, ending), Cr(Purchases, ending));
        }
        else
        {
            r.Adjusting("決算", date, "期首の商品を売上原価へ", Dr(CostOfGoodsSold, beginning), Cr(Inventory, beginning));
            r.Adjusting("決算", date, "当期の仕入を売上原価へ", Dr(CostOfGoodsSold, purchases), Cr(Purchases, purchases));
            r.Adjusting("決算", date, "期末の商品を売上原価から差し引く", Dr(Inventory, ending), Cr(CostOfGoodsSold, ending));
        }
        r.Adjusting("決算", date, "棚卸減耗損と商品評価損", Dr(InventoryShrinkage, shrink), Dr(InventoryValuationLoss, writedown), Cr(Inventory, shrink + writedown));
        if (inCogs) r.Adjusting("決算", date, "棚卸減耗損を売上原価に含める", Dr(acc, shrink), Cr(InventoryShrinkage, shrink));
        r.Adjusting("決算", date, "商品評価損を売上原価に含める", Dr(acc, writedown), Cr(InventoryValuationLoss, writedown));
        return r;
    }
}

/// <summary>商品売買の記帳（三分法と売上原価対立法）</summary>
public sealed class MerchandiseMethods : Topic
{
    public override string Id => "merchandise-methods";
    public override string Title => "商品売買の記帳（三分法・売上原価対立法）";
    public override Grade Grade => Grade.Second;
    public override string Area => "商品売買";
    public override string Summary => "同じ仕入・売上を、三分法（仕入・売上・繰越商品）と、売るたびに原価を出す売上原価対立法の両方で仕訳します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("buyDate", "仕入れた日", new(2026, 6, 3)),
        Money("buy", "仕入れた額（掛け）", 200_000),
        Date("sellDate", "売った日", new(2026, 6, 20)),
        Money("sell", "売った額（売価・掛け）", 150_000),
        Money("cost", "売った商品の原価", 100_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long buy = v.Money("buy"), sell = v.Money("sell"), cost = v.Money("cost");
        r.Entry("三分法・仕入", v.Date("buyDate"), "商品を掛けで仕入れた（三分法）", Dr(Purchases, buy), Cr(AccountsPayable, buy));
        r.Entry("三分法・売上", v.Date("sellDate"), "商品を掛けで売った（三分法）", Dr(AccountsReceivable, sell), Cr(Sales, sell));
        r.Entry("対立法・仕入", v.Date("buyDate"), "商品を掛けで仕入れた（売上原価対立法）", Dr(Merchandise, buy), Cr(AccountsPayable, buy));
        r.Entry("対立法・売上", v.Date("sellDate"), "商品を掛けで売り、原価を売上原価へ（売上原価対立法）", Dr(AccountsReceivable, sell), Dr(CostOfGoodsSold, cost), Cr(Sales, sell), Cr(Merchandise, cost));
        r.Step("売上総利益", sell - cost, "売上 − 売上原価", true);
        r.Note("三分法では決算の時に売上原価を計算します（しいくり・くりしい）。売上原価対立法では売るたびに原価を「売上原価」に移すので、決算での売上原価の整理はいりません（期末の「商品」がそのまま在庫）。");
        return r;
    }
}

/// <summary>収益認識: 取引価格を履行義務に配分し、契約資産・契約負債を出す</summary>
public sealed class PerformanceObligations : Topic
{
    private const string Goods = "商品の引渡し（一時点）";
    private const string Service = "サービス（期間にわたる）";
    private const string BillFirst = "契約・引渡しのときに全額を請求";
    private const string BillLater = "すべての義務を果たした後に請求（契約資産）";

    public override string Id => "performance-obligations";
    public override string Title => "収益認識（履行義務への配分・契約資産・契約負債）";
    public override Grade Grade => Grade.Second;
    public override string Area => "収益認識";
    public override string Summary => "商品と保守サービスのセット販売などで、取引価格を独立販売価格の比で配分し、果たした分だけ収益にします。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "契約・引渡しの日", new(2026, 10, 1)),
        Date("closing", "決算日", new(2027, 3, 31)),
        Money("price", "取引価格（セットの値段）", 360_000),
        Pick("billing", "代金の請求", BillFirst, BillFirst, BillLater),
        new Input("items", "履行義務", InputKind.Text)
        {
            Columns = [new("name", "名称", InputKind.Text), new("kind", "種類", InputKind.Choice, [Goods, Service]), new("ssp", "独立販売価格", InputKind.Money), new("progress", "決算日までに果たした割合", InputKind.Percent, null, "%")],
            DefaultRows = [["商品 A", Goods, "300,000", "100"], ["保守サービス（2 年）", Service, "100,000", "25"]],
        },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long price = v.Money("price");
        var items = v.Rows("items");
        Require(items.Count > 0, "履行義務を 1 行以上入れてください。");
        long sspTotal = items.Sum(i => i.Money("ssp"));
        Require(sspTotal > 0, "独立販売価格を入れてください。");
        var alloc = new List<(string Name, bool Goods, long Amount, decimal Progress)>();
        long used = 0;
        for (int k = 0; k < items.Count; k++)
        {
            var i = items[k];
            long a = k == items.Count - 1 ? price - used : Floor(price * (decimal)i.Money("ssp") / sspTotal);
            used += a;
            decimal p = Math.Clamp(i.Number("progress"), 0, 100);
            alloc.Add((i.Text("name"), i.Text("kind") == Goods, a, p));
        }
        r.Table("取引価格の配分", ["履行義務", "独立販売価格", "配分した額", "果たした割合", "当期の収益"],
            [.. items.Zip(alloc).Select(z => R(z.Second.Name, Y(z.First.Money("ssp")), Y(z.Second.Amount), P(z.Second.Progress), Y(Floor(z.Second.Amount * z.Second.Progress / 100m)))),
             Total("合計", Y(sspTotal), Y(price), "", Y(alloc.Sum(a => Floor(a.Amount * a.Progress / 100m))))]);

        var date = v.Date("date");
        var closing = v.Date("closing");
        long goodsDone = alloc.Where(a => a.Goods).Sum(a => Floor(a.Amount * a.Progress / 100m));
        long serviceDone = alloc.Where(a => !a.Goods).Sum(a => Floor(a.Amount * a.Progress / 100m));
        long revenue = goodsDone + serviceDone;
        r.Step("当期の収益", revenue, "配分した額 × 果たした割合 の合計", true);

        if (v.Is("billing", BillFirst))
        {
            r.Entry("契約・引渡し", date, "セット販売（商品は引渡し時に売上、サービス分は契約負債）", Dr(AccountsReceivable, price), Cr(Sales, goodsDone), Cr(ContractLiability, price - goodsDone));
            r.Adjusting("決算", closing, "期間の経過で果たしたサービス分を収益に", Dr(ContractLiability, serviceDone), Cr(ServiceRevenue, serviceDone));
            r.Step("決算日の契約負債", price - revenue, "まだ果たしていない義務の分（前受け）");
        }
        else
        {
            r.Entry("一部の引渡し", date, "一部の義務を果たした（まだ請求できないので契約資産）", Dr(ContractAsset, goodsDone), Cr(Sales, goodsDone));
            r.Adjusting("決算", closing, "期間の経過で果たしたサービス分を収益に（契約資産）", Dr(ContractAsset, serviceDone), Cr(ServiceRevenue, serviceDone));
            r.Step("決算日の契約資産", revenue, "果たした義務の分のうち、まだ請求できない額");
            r.Note("すべての義務を果たして請求できるようになったら「売掛金 / 契約資産・売上」とし、契約資産を売掛金（顧客との契約から生じた債権）に振り替えます。");
        }
        r.Note("契約資産は「請求する権利が条件つき」、売掛金は「無条件に請求できる権利」、契約負債は「先に受け取った（請求した）が、まだ義務を果たしていない分」です。");
        return r;
    }
}

/// <summary>変動対価（リベート・返品）</summary>
public sealed class VariableConsideration : Topic
{
    public override string Id => "variable-consideration";
    public override string Title => "変動対価（リベート・返品の見込み）";
    public override Grade Grade => Grade.Second;
    public override string Area => "収益認識";
    public override string Summary => "あとで返す見込みの額（リベート・返品）を売上から除き、返金負債にします。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("kind", "種類", "リベート", "リベート", "返品"),
        Date("date", "販売の日", new(2027, 2, 10)),
        Money("gross", "販売した額（掛け）", 500_000),
        Pct("rate", "返す見込みの割合", 10m),
        Money("cost", "売った商品の原価（返品のとき）", 300_000) with { Visible = x => x.Is("kind", "返品") },
        Date("settle", "確定・支払の日", new(2027, 3, 25)),
        Money("actual", "実際に返した額", 50_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long gross = v.Money("gross");
        long refund = Floor(gross * Ratio(v.Number("rate")));
        r.Step("返金負債（見込み）", refund, $"{Y(gross)} × {P(v.Number("rate"))}");
        r.Step("売上（収益）", gross - refund, "受け取る見込みの額だけを収益にする", true);
        r.Entry("販売", v.Date("date"), $"商品を掛けで販売（{v.Choice("kind")}の見込みは返金負債）", Dr(AccountsReceivable, gross), Cr(Sales, gross - refund), Cr(RefundLiability, refund));
        long actual = v.Money("actual");
        if (v.Is("kind", "リベート"))
        {
            r.Entry("支払", v.Date("settle"), "リベートを売掛金と相殺", Dr(RefundLiability, Math.Min(actual, refund)), Dr(Sales, Math.Max(0, actual - refund)), Cr(AccountsReceivable, actual));
        }
        else
        {
            long cost = v.Money("cost");
            long costBack = gross == 0 ? 0 : Floor(cost * (decimal)actual / gross);
            r.Entry("返品", v.Date("settle"), "返品を受けた（売掛金を減らす）", Dr(RefundLiability, Math.Min(actual, refund)), Dr(Sales, Math.Max(0, actual - refund)), Cr(AccountsReceivable, actual));
            r.Entry("返品", v.Date("settle"), "返ってきた商品を在庫に戻す（売上原価対立法）", Dr(Merchandise, costBack), Cr(CostOfGoodsSold, costBack));
            r.Note("1 級では、返品される見込みの商品を「返品資産」として売上原価から除きます。");
        }
        if (actual < refund) r.Note($"見込みより少なかった {Y(refund - actual)} 円は、確定した時に返金負債を取り崩して売上にします。");
        return r;
    }
}

/// <summary>役務収益と役務原価（サービス業）</summary>
public sealed class ServiceRevenueTopic : Topic
{
    public override string Id => "service-revenue";
    public override string Title => "役務収益・役務原価（サービス業）";
    public override Grade Grade => Grade.Second;
    public override string Area => "収益認識";
    public override string Summary => "先に受け取った講座料などを、サービスを提供した割合で役務収益にし、かかった費用も同じ割合で役務原価にします。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("received", "代金を受け取った日", new(2026, 12, 1)),
        Money("fee", "受け取った代金", 600_000),
        Date("costDate", "費用を払った日", new(2027, 1, 25)),
        Money("cost", "このサービスのためにかかった費用（直接費）", 240_000),
        Date("date", "決算日", new(2027, 3, 31)),
        Count("total", "サービスの全体の月数", 12, "か月"),
        Count("done", "決算日までに提供した月数", 4, "か月"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long fee = v.Money("fee"), cost = v.Money("cost");
        int total = v.Count("total"), done = v.Count("done");
        Require(total > 0 && done >= 0 && done <= total, "提供した月数は 0〜全体の月数にしてください。");
        long revenue = Floor(fee * (decimal)done / total);
        long costDone = Floor(cost * (decimal)done / total);
        r.Step("当期の役務収益", revenue, $"{Y(fee)} × {done}/{total}", true);
        r.Step("当期の役務原価", costDone, $"{Y(cost)} × {done}/{total}", true);
        r.Step("決算日の契約負債（前受け）", fee - revenue);
        r.Step("決算日の仕掛品（まだ提供していない分の費用）", cost - costDone);
        r.Entry("受け取り", v.Date("received"), "サービスの代金を先に受け取った", Dr(OrdinaryDeposit, fee), Cr(ContractLiability, fee));
        r.Entry("費用", v.Date("costDate"), "サービスのための直接費を仕掛品にためる", Dr(WorkInProcess, cost), Cr(OrdinaryDeposit, cost));
        r.Adjusting("決算", v.Date("date"), "提供した分を役務収益に", Dr(ContractLiability, revenue), Cr(ServiceRevenue, revenue));
        r.Adjusting("決算", v.Date("date"), "提供した分の費用を役務原価に", Dr(ServiceCost, costDone), Cr(WorkInProcess, costDone));
        r.Note("給料などで払った費用のうち、特定のサービスのための分は、いったん「仕掛品」にためておき、収益にしたときに「役務原価」へ移します。");
        return r;
    }
}

/// <summary>工事契約（進捗度に応じた収益・工事損失引当金）</summary>
public sealed class ConstructionContract : Topic
{
    public override string Id => "construction-contract";
    public override string Title => "工事契約（原価比例法・工事損失引当金）";
    public override Grade Grade => Grade.First;
    public override string Area => "収益認識";
    public override string Summary => "かかった原価の割合で工事の進み具合を測り、その割合で収益を出します。赤字が見込まれるときは工事損失引当金を積みます。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        Money("revenue", "工事収益の総額（契約の額）", 100_000_000),
        Money("estimate", "見積もった総原価（当期末）", 80_000_000),
        Money("prevCost", "前期までにかかった原価", 0),
        Money("cost", "当期にかかった原価", 20_000_000),
        Money("prevRevenue", "前期までに計上した収益", 0),
        Money("billed", "これまでに請求・受け取った額", 10_000_000),
        Money("prevProvision", "前期までの工事損失引当金", 0),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long total = v.Money("revenue"), est = v.Money("estimate");
        Require(est > 0, "見積もった総原価を入れてください。");
        long cum = v.Money("prevCost") + v.Money("cost");
        decimal progress = Math.Min(1m, (decimal)cum / est);
        long cumRevenue = Floor(total * progress);
        long revenue = cumRevenue - v.Money("prevRevenue");
        r.Step("進捗度", P(progress * 100), $"これまでの原価 {Y(cum)} ÷ 見積総原価 {Y(est)}");
        r.Step("当期の工事収益", revenue, $"{Y(total)} × 進捗度 − 前期までの収益 {Y(v.Money("prevRevenue"))}", true);
        r.Step("当期の工事原価", v.Money("cost"));
        r.Step("当期の工事利益", revenue - v.Money("cost"));
        var date = v.Date("date");
        long billed = v.Money("billed");
        long asset = cumRevenue - billed;
        r.Adjusting("決算", date, "進捗度に応じて工事収益を計上", Dr(ContractAsset, revenue), Cr(ConstructionRevenue, revenue));
        r.Step(asset >= 0 ? "契約資産（収益のうち未請求）" : "契約負債（請求のうち未完成）", Math.Abs(asset), "これまでの収益 − これまでの請求");

        long loss = est - total;
        if (loss > 0)
        {
            long provision = Floor(loss * (1 - progress));
            long add = provision - v.Money("prevProvision");
            r.Step("工事全体の損失の見込み", loss, "見積総原価 − 工事収益の総額");
            r.Step("工事損失引当金（期末）", provision, "損失の見込み × (1 − 進捗度)。すでに出た損失以外の、これから出る分", true);
            if (add > 0) r.Adjusting("決算", date, "工事損失引当金を繰り入れる", Dr(ConstructionLossProvisionExpense, add), Cr(ConstructionLossProvision, add));
            else if (add < 0) r.Adjusting("決算", date, "工事損失引当金を取り崩す", Dr(ConstructionLossProvision, -add), Cr(ConstructionLossProvisionExpense, -add));
        }
        r.Note("工事原価は、材料費・労務費などを支払うたびに「工事原価（未成工事支出金）」に集めておきます。");
        return r;
    }
}
