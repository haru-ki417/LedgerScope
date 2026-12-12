using LedgerScope.Core.Accounts;
using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>本支店会計（未達取引の整理・本支店勘定の照合・合併財務諸表）</summary>
public sealed class BranchAccounting : Topic
{
    private static readonly string[] Kinds = ["資産", "負債", "純資産", "収益", "費用", "本店・支店"];

    private static readonly string[] Pending =
    [
        "本店から支店への送金（支店が未記帳）",
        "支店から本店への送金（本店が未記帳）",
        "本店から支店への商品の発送（支店が未記帳）",
        "支店が本店の売掛金を回収（本店が未記帳）",
        "本店が支店の買掛金を支払（支店が未記帳）",
    ];

    public override string Id => "branch-accounting";
    public override string Title => "本支店会計（未達取引・合併財務諸表）";
    public override Grade Grade => Grade.Second;
    public override string Area => "本支店・連結";
    public override string Summary => "本店と支店の残高試算表から、未達取引を整理して本店勘定と支店勘定を一致させ、本支店を合わせた損益計算書と貸借対照表を作ります。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        new Input("tb", "決算整理前残高試算表", InputKind.Text)
        {
            Columns = [new("name", "科目", InputKind.Text), new("kind", "区分", InputKind.Choice, Kinds), new("head", "本店", InputKind.Money), new("branch", "支店", InputKind.Money)],
            DefaultRows =
            [
                ["現金", "資産", "1,200,000", "400,000"],
                ["売掛金", "資産", "1,500,000", "800,000"],
                ["繰越商品", "資産", "600,000", "300,000"],
                ["備品", "資産", "1,000,000", "400,000"],
                ["支店", "本店・支店", "1,180,000", ""],
                ["買掛金", "負債", "900,000", "500,000"],
                ["本店", "本店・支店", "", "1,000,000"],
                ["資本金", "純資産", "3,000,000", ""],
                ["繰越利益剰余金", "純資産", "680,000", ""],
                ["売上", "収益", "6,000,000", "3,000,000"],
                ["仕入", "費用", "4,200,000", "2,100,000"],
                ["給料", "費用", "600,000", "300,000"],
                ["支払家賃", "費用", "300,000", "200,000"],
            ],
        },
        new Input("pending", "未達取引", InputKind.Text)
        {
            Columns = [new("kind", "種類", InputKind.Choice, Pending), new("amount", "金額", InputKind.Money)],
            DefaultRows = [[Pending[0], "100,000"], [Pending[2], "80,000"]],
        },
        Money("headInventory", "期末の商品（本店）", 700_000),
        Money("branchInventory", "期末の商品（支店。未達の商品を含める）", 380_000),
    ];

    private sealed class Line
    {
        public required string Name { get; init; }
        public required string Kind { get; init; }
        public long Head { get; set; }
        public long Branch { get; set; }
    }

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        var lines = v.Rows("tb").Select(x => new Line { Name = x.Text("name"), Kind = x.Text("kind"), Head = x.Money("head"), Branch = x.Money("branch") }).ToList();
        Require(lines.All(l => Kinds.Contains(l.Kind)), "残高試算表の区分を選んでください。");
        Line Get(string name, string kind)
        {
            var l = lines.FirstOrDefault(x => x.Name == name);
            if (l is null) { l = new Line { Name = name, Kind = kind }; lines.Add(l); }
            return l;
        }
        // 金額は、その科目のふつうの側でのプラス（本店勘定は支店の帳簿の貸方、支店勘定は本店の帳簿の借方）
        var headAcc = Get("本店", "本店・支店");
        var branchAcc = Get("支店", "本店・支店");
        long bBranch = branchAcc.Head, bHead = headAcc.Branch;

        foreach (var p in v.Rows("pending"))
        {
            long a = p.Money("amount");
            int k = Array.IndexOf(Pending, p.Text("kind"));
            Require(k >= 0, $"未達取引 {p.No} 行目の種類を選んでください。");
            switch (k)
            {
                case 0:
                    Get("現金", "資産").Branch += a; headAcc.Branch += a;
                    r.Worksheet("支店の帳簿", date, "未達: 本店からの送金", Dr(Cash, a), Cr(HeadOffice, a));
                    break;
                case 1:
                    Get("現金", "資産").Head += a; branchAcc.Head -= a;
                    r.Worksheet("本店の帳簿", date, "未達: 支店からの送金", Dr(Cash, a), Cr(WellKnown.Branch, a));
                    break;
                case 2:
                    Get("仕入", "費用").Branch += a; headAcc.Branch += a;
                    r.Worksheet("支店の帳簿", date, "未達: 本店から送られた商品", Dr(Purchases, a), Cr(HeadOffice, a));
                    break;
                case 3:
                    Get("売掛金", "資産").Head -= a; branchAcc.Head += a;
                    r.Worksheet("本店の帳簿", date, "未達: 支店が本店の売掛金を回収", Dr(WellKnown.Branch, a), Cr(AccountsReceivable, a));
                    break;
                default:
                    Get("買掛金", "負債").Branch -= a; headAcc.Branch += a;
                    r.Worksheet("支店の帳簿", date, "未達: 本店が支店の買掛金を支払", Dr(AccountsPayable, a), Cr(HeadOffice, a));
                    break;
            }
        }
        r.Table("本店勘定と支店勘定の照合", ["", "整理前", "整理後"],
        [
            R("支店勘定（本店の帳簿・借方）", Y(bBranch), Y(branchAcc.Head)),
            R("本店勘定（支店の帳簿・貸方）", Y(bHead), Y(headAcc.Branch)),
        ]);
        bool ok = branchAcc.Head == headAcc.Branch;
        r.Step("本店勘定と支店勘定", ok ? $"どちらも {Yen(branchAcc.Head)} で一致します" : "一致しません（未達取引が足りないか、試算表の誤り）", strong: true);
        r.Worksheet("合併", date, "本店勘定と支店勘定を相殺（合併財務諸表では消す）", Dr(HeadOffice, headAcc.Branch), Cr(WellKnown.Branch, branchAcc.Head));

        // 合併
        long inventoryStart = lines.Where(l => l.Name == "繰越商品").Sum(l => l.Head + l.Branch);
        long purchases = lines.Where(l => l.Name == "仕入").Sum(l => l.Head + l.Branch);
        long inventoryEnd = v.Money("headInventory") + v.Money("branchInventory");
        long cogs = inventoryStart + purchases - inventoryEnd;
        var revenues = lines.Where(l => l.Kind == "収益").Select(l => (l.Name, Amount: l.Head + l.Branch)).ToList();
        var expenses = lines.Where(l => l.Kind == "費用" && l.Name != "仕入").Select(l => (l.Name, Amount: l.Head + l.Branch)).ToList();
        long sales = revenues.Where(x => x.Name.StartsWith("売上", StringComparison.Ordinal)).Sum(x => x.Amount);
        long otherRevenue = revenues.Sum(x => x.Amount) - sales;
        long net = sales - cogs + otherRevenue - expenses.Sum(x => x.Amount);
        var pl = new List<ResultRow> { R("売上高", Y(sales)), R("売上原価", Y(cogs)), Total("売上総利益", Y(sales - cogs)) };
        pl.AddRange(expenses.Select(x => R(x.Name, Y(x.Amount))));
        pl.AddRange(revenues.Where(x => !x.Name.StartsWith("売上", StringComparison.Ordinal)).Select(x => R(x.Name + "（収益）", Y(x.Amount))));
        pl.Add(Total("当期純利益", Y(net)));
        r.Table("本支店合併損益計算書", ["科目", "金額"], pl);
        r.Step("売上原価", cogs, $"期首の商品 {Y(inventoryStart)} + 仕入 {Y(purchases)} − 期末の商品 {Y(inventoryEnd)}");
        r.Step("当期純利益（本支店合併）", net, strong: true);

        var bs = new List<ResultRow>();
        long assets = 0, liabilities = 0;
        foreach (var l in lines.Where(l => l.Kind == "資産"))
        {
            long a = l.Name == "繰越商品" ? inventoryEnd : l.Head + l.Branch;
            assets += a;
            bs.Add(R(l.Name == "繰越商品" ? "商品" : l.Name, Y(a), ""));
        }
        foreach (var l in lines.Where(l => l.Kind is "負債" or "純資産"))
        {
            long a = l.Head + l.Branch + (l.Name == "繰越利益剰余金" ? net : 0);
            liabilities += a;
            bs.Add(R(l.Name, "", Y(a)));
        }
        bs.Add(Total("合計", Y(assets), Y(liabilities)));
        r.Table("本支店合併貸借対照表", ["科目", "資産", "負債・純資産"], bs);
        if (assets != liabilities) r.Note("合併貸借対照表の左右が一致しません。残高試算表の数字か、期末の商品を確かめてください。");
        r.Note("本店から支店へ原価で送った商品は、本店では仕入を減らし（支店 / 仕入）、支店では仕入を増やす（仕入 / 本店）ので、合わせると二重にはなりません。");
        return r;
    }
}

/// <summary>連結会計（資本連結・のれん・非支配株主持分・内部取引・未実現利益）</summary>
public sealed class Consolidation : Topic
{
    public override string Id => "consolidation";
    public override string Title => "連結会計（連結修正仕訳）";
    public override Grade Grade => Grade.Second;
    public override string Area => "本支店・連結";
    public override string Summary => "子会社を取得してから何年たったかに合わせて、開始仕訳・のれん償却・非支配株主持分・配当・内部取引・未実現利益の連結修正仕訳を作ります。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "連結決算日", new(2027, 3, 31)),
        Money("investment", "子会社株式の取得原価", 3_000_000),
        Pct("share", "親会社の持株比率", 60m),
        Money("capital", "子会社の資本金（取得時）", 3_000_000),
        Money("retainedAtAcq", "子会社の利益剰余金（取得時）", 1_500_000),
        Count("years", "取得から当期首までの年数", 1, "年", "当期首に取得したなら 0"),
        Count("goodwillYears", "のれんの償却年数", 10, "年"),
        Money("retainedStart", "子会社の利益剰余金（当期首）", 2_000_000),
        Money("netIncome", "子会社の当期純利益", 600_000),
        Money("dividend", "子会社の配当金", 200_000),
        Money("sales", "親会社から子会社への売上高（当期）", 1_000_000),
        Pct("margin", "親会社の売上総利益率", 20m),
        Money("endInv", "子会社の期末商品のうち親会社から仕入れた分", 200_000),
        Money("startInv", "子会社の期首商品のうち親会社から仕入れた分", 150_000),
        Money("upSales", "子会社から親会社への売上高（当期）", 0),
        Pct("upMargin", "子会社の売上総利益率", 25m),
        Money("upEndInv", "親会社の期末商品のうち子会社から仕入れた分", 0),
        Money("receivable", "親会社の子会社に対する売掛金（期末）", 300_000),
        Money("receivableStart", "親会社の子会社に対する売掛金（期首）", 0),
        Pct("allowance", "親会社の貸倒引当金の設定率", 2m),
        Money("landGain", "親会社が子会社に売った土地の売却益", 100_000),
        Pick("landWhen", "土地を売った時期", "当期", "当期", "前期以前"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        decimal p = Ratio(v.Number("share"));
        Require(p > 0 && p <= 1, "持株比率は 0〜100% にしてください。");
        decimal nci = 1 - p;
        long inv = v.Money("investment"), cap = v.Money("capital"), reAcq = v.Money("retainedAtAcq");
        long equityAtAcq = cap + reAcq;
        long parentShare = Floor(equityAtAcq * p);
        long nciAtAcq = equityAtAcq - parentShare;
        long goodwill = inv - parentShare;
        int years = Math.Max(0, v.Count("years"));
        int gwYears = Math.Max(1, v.Count("goodwillYears"));
        long gwAnnual = goodwill > 0 ? goodwill / gwYears : 0;
        long gwPrior = goodwill > 0 ? gwAnnual * years : 0;
        long reStart = v.Money("retainedStart");
        Require(years > 0 || reStart == reAcq, "当期首に取得したときは、当期首の利益剰余金を取得時と同じにしてください。");
        long nciPrior = Floor((reStart - reAcq) * nci);

        r.Step("取得時の子会社の資本", equityAtAcq, "資本金 + 利益剰余金");
        r.Step("親会社の持分", parentShare, $"× {P(v.Number("share"))}");
        r.Step(goodwill >= 0 ? "のれん" : "負ののれん", Math.Abs(goodwill), "子会社株式 − 親会社の持分", true);
        r.Step("非支配株主持分（取得時）", nciAtAcq, $"× {P(100 - v.Number("share"))}");

        string reS = W("利益剰余金当期首残高"), capS = W("資本金当期首残高"), nciS = W("非支配株主持分当期首残高"), nciC = W("非支配株主持分当期変動額");
        string gw = W("のれん");
        // 開始仕訳（前期までの連結修正をまとめて引き継ぐ）
        long reDebit = reAcq + gwPrior + nciPrior + (goodwill < 0 && years > 0 ? goodwill : 0);
        r.Worksheet("開始仕訳", date, years == 0 ? "投資と資本の相殺消去（取得時）" : $"開始仕訳（取得時の相殺 + 前期までの のれん償却 {Y(gwPrior)}・非支配株主への利益の配分 {Y(nciPrior)}）",
            Dr(capS, cap), Dr(reS, reDebit), Dr(gw, Math.Max(0, goodwill - gwPrior)),
            Cr(W("子会社株式"), inv), Cr(nciS, nciAtAcq + nciPrior), Cr(W("負ののれん発生益"), goodwill < 0 && years == 0 ? -goodwill : 0));
        if (gwAnnual > 0) r.Worksheet("当期", date, $"のれんの償却（{gwYears} 年）", Dr(W("のれん償却"), gwAnnual), Cr(gw, gwAnnual));
        long nciIncome = Floor(v.Money("netIncome") * nci);
        r.Worksheet("当期", date, "子会社の当期純利益を非支配株主に配分", Dr(W("非支配株主に帰属する当期純利益"), nciIncome), Cr(nciC, nciIncome));
        long dividend = v.Money("dividend");
        long divParent = Floor(dividend * p);
        r.Worksheet("当期", date, "子会社の配当金の修正", Dr(W("受取配当金"), divParent), Dr(nciC, dividend - divParent), Cr(W("剰余金の配当"), dividend));

        // 内部取引
        long sales = v.Money("sales");
        r.Worksheet("内部取引", date, "親子間の売上と仕入を相殺", Dr(W("売上高"), sales), Cr(W("売上原価"), sales));
        decimal margin = Ratio(v.Number("margin"));
        long unrealEnd = Floor(v.Money("endInv") * margin);
        long unrealStart = Floor(v.Money("startInv") * margin);
        r.Worksheet("未実現利益", date, "期末商品の未実現利益を消す（ダウンストリーム）", Dr(W("売上原価"), unrealEnd), Cr(W("商品"), unrealEnd));
        if (unrealStart > 0) r.Worksheet("未実現利益", date, "期首商品の未実現利益（前期の消去を引き継ぎ、当期に実現）", Dr(reS, unrealStart), Cr(W("売上原価"), unrealStart));
        long upSales = v.Money("upSales");
        if (upSales > 0)
        {
            r.Worksheet("内部取引", date, "子会社から親会社への売上と仕入を相殺", Dr(W("売上高"), upSales), Cr(W("売上原価"), upSales));
            long upUnreal = Floor(v.Money("upEndInv") * Ratio(v.Number("upMargin")));
            long upNci = Floor(upUnreal * nci);
            r.Worksheet("未実現利益", date, "期末商品の未実現利益を消す（アップストリーム）", Dr(W("売上原価"), upUnreal), Cr(W("商品"), upUnreal));
            r.Worksheet("未実現利益", date, "アップストリームの未実現利益のうち非支配株主の分", Dr(nciC, upNci), Cr(W("非支配株主に帰属する当期純利益"), upNci));
        }

        long rec = v.Money("receivable"), recStart = v.Money("receivableStart");
        decimal ar = Ratio(v.Number("allowance"));
        r.Worksheet("債権債務", date, "親子間の売掛金と買掛金を相殺", Dr(W("買掛金"), rec), Cr(W("売掛金"), rec));
        long allowEnd = Floor(rec * ar), allowStart = Floor(recStart * ar);
        r.Worksheet("債権債務", date, "相殺した売掛金の貸倒引当金を修正", Dr(W("貸倒引当金"), allowEnd), Cr(W("貸倒引当金繰入"), allowEnd - allowStart), Cr(reS, allowStart));

        long land = v.Money("landGain");
        if (land > 0)
        {
            bool now = v.Is("landWhen", "当期");
            r.Worksheet("未実現利益", date, now ? "土地の売却益（未実現）を消す" : "前期以前の土地の売却益（未実現）を引き継ぐ", Dr(now ? W("固定資産売却益") : reS, land), Cr(W("土地"), land));
        }

        long nciEnd = nciAtAcq + nciPrior + nciIncome - (dividend - divParent) - (upSales > 0 ? Floor(Floor(v.Money("upEndInv") * Ratio(v.Number("upMargin"))) * nci) : 0);
        r.Step("のれん（期末）", Math.Max(0, goodwill - gwPrior - gwAnnual));
        r.Step("非支配株主持分（期末）", nciEnd, "取得時 + 取得後の利益の配分 − 配当");
        r.Step("非支配株主に帰属する当期純利益", nciIncome, $"子会社の当期純利益 × {P(100 - v.Number("share"))}");
        r.Note("連結修正仕訳は、親会社と子会社の帳簿には記入しません。連結精算表の上だけで行い、毎年、前期までの修正を「開始仕訳」として最初からやり直します。");
        return r;
    }
}

/// <summary>持分法</summary>
public sealed class EquityMethod : Topic
{
    public override string Id => "equity-method";
    public override string Title => "持分法（関連会社への投資）";
    public override Grade Grade => Grade.First;
    public override string Area => "本支店・連結";
    public override string Summary => "関連会社の利益のうち持分の分を投資の額に足し、配当とのれん相当額の償却を差し引きます（連結財務諸表の上だけの処理）。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "連結決算日", new(2027, 3, 31)),
        Money("investment", "関連会社株式の取得原価", 1_300_000),
        Pct("share", "持株比率", 30m),
        Money("netAssets", "取得時の関連会社の純資産（時価）", 4_000_000),
        Count("years", "のれん相当額の償却年数", 10, "年"),
        Money("netIncome", "関連会社の当期純利益", 500_000),
        Money("dividend", "関連会社の配当金", 100_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        decimal p = Ratio(v.Number("share"));
        long share = Floor(v.Money("netAssets") * p);
        long goodwill = v.Money("investment") - share;
        long amort = goodwill > 0 ? goodwill / Math.Max(1, v.Count("years")) : 0;
        long income = Floor(v.Money("netIncome") * p);
        long div = Floor(v.Money("dividend") * p);
        r.Step("のれん相当額", goodwill, "取得原価 − 純資産 × 持株比率");
        r.Step("持分法による投資利益", income - amort, $"当期純利益の持分 {Y(income)} − のれん相当額の償却 {Y(amort)}", true);
        r.Step("期末の関連会社株式（連結上）", v.Money("investment") + income - amort - div);
        string stock = W("関連会社株式");
        r.Worksheet("当期", date, "関連会社の利益のうち持分の分", Dr(stock, income), Cr(W("持分法による投資損益"), income));
        if (amort > 0) r.Worksheet("当期", date, "のれん相当額の償却", Dr(W("持分法による投資損益"), amort), Cr(stock, amort));
        r.Worksheet("当期", date, "受け取った配当金は投資の回収として株式を減らす", Dr(W("受取配当金"), div), Cr(stock, div));
        r.Note("持分法では、関連会社の資産・負債を合算せず、「関連会社株式」1 行の金額を動かすだけです（一行連結）。");
        return r;
    }
}
