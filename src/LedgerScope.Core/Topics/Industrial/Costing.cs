using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Industrial;

/// <summary>材料費（先入先出法・移動平均法・総平均法、予定消費価格と材料消費価格差異）</summary>
public sealed class MaterialCost : Topic
{
    private const string Receive = "受入";
    private const string IssueDirect = "払出（直接材料）";
    private const string IssueIndirect = "払出（間接材料）";

    public override string Id => "material-cost";
    public override string Title => "材料費（先入先出法・平均法・予定価格）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "費目別計算";
    public override string Summary => "材料の受け払いから消費額を出し、材料元帳を作ります。予定消費価格を使うときは、材料消費価格差異も出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Pick("method", "消費単価の決め方", "先入先出法", "先入先出法", "移動平均法", "総平均法"),
        Num("openQty", "月初の数量", 100, "kg"),
        Num("openPrice", "月初の単価", 500, "円"),
        new Input("moves", "受け払い（日付の順）", InputKind.Text)
        {
            Columns = [new("kind", "種類", InputKind.Choice, [Receive, IssueDirect, IssueIndirect]), new("qty", "数量", InputKind.Number, null, "kg"), new("price", "単価（受入のとき）", InputKind.Number, null, "円")],
            DefaultRows = [[Receive, "400", "520"], [IssueDirect, "300", ""], [Receive, "200", "530"], [IssueDirect, "250", ""], [IssueIndirect, "50", ""]],
        },
        Num("planned", "予定消費価格（使わないなら 0）", 510, "円"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string method = v.Choice("method");
        var moves = v.Rows("moves");
        decimal openQty = v.Number("openQty"), openPrice = v.Number("openPrice");
        var layers = new List<(decimal Qty, decimal Price)>();
        if (openQty > 0) layers.Add((openQty, openPrice));
        decimal qty = openQty, value = openQty * openPrice;
        decimal directQty = 0, indirectQty = 0, directCost = 0, indirectCost = 0, purchases = 0;
        var ledger = new List<ResultRow> { R("月初", "", "", "", "", D(qty), Y(Round(value))) };

        // 総平均法は、月の受入をすべて合わせた平均単価で払い出す
        decimal totalAvg = 0;
        if (method == "総平均法")
        {
            decimal q = openQty, c = openQty * openPrice;
            foreach (var m in moves.Where(m => m.Text("kind") == Receive)) { q += m.Number("qty"); c += m.Number("qty") * m.Number("price"); }
            totalAvg = q == 0 ? 0 : c / q;
            r.Step("総平均単価", D(totalAvg, "#,0.##") + " 円", "（月初 + 受入の合計額）÷（月初 + 受入の数量）");
        }

        foreach (var m in moves)
        {
            decimal q = m.Number("qty");
            Require(q > 0, $"受け払い {m.No} 行目の数量を入れてください。");
            string kind = m.Text("kind");
            if (kind == Receive)
            {
                decimal p = m.Number("price");
                layers.Add((q, p));
                qty += q;
                value += q * p;
                purchases += q * p;
                ledger.Add(R("受入", D(q), Y(Round(q * p)), "", "", D(qty), Y(Round(value))));
                continue;
            }
            Require(q <= qty, $"受け払い {m.No} 行目: 払い出す数量が在庫より多いです。");
            decimal cost;
            if (method == "先入先出法")
            {
                cost = 0;
                decimal need = q;
                while (need > 0)
                {
                    var (lq, lp) = layers[0];
                    decimal take = Math.Min(lq, need);
                    cost += take * lp;
                    need -= take;
                    if (take == lq) layers.RemoveAt(0); else layers[0] = (lq - take, lp);
                }
            }
            else
            {
                decimal avg = method == "総平均法" ? totalAvg : value / qty;
                cost = q * avg;
            }
            cost = Round(cost);
            qty -= q;
            value -= cost;
            if (kind == IssueDirect) { directQty += q; directCost += cost; } else { indirectQty += q; indirectCost += cost; }
            ledger.Add(R(kind, "", "", D(q), Y((long)cost), D(qty), Y(Round(value))));
        }
        r.Table("材料元帳", ["摘要", "受入の数量", "受入の金額", "払出の数量", "払出の金額", "残高の数量", "残高の金額"], ledger);
        long actual = (long)(directCost + indirectCost);
        r.Step("実際の消費額", actual, $"直接材料 {Y((long)directCost)} + 間接材料 {Y((long)indirectCost)}", true);
        r.Step("月末の材料", Round(value), $"{D(qty)} kg");

        var date = v.Date("date");
        r.Entry("購入", date, "材料を掛けで購入（当月の受入の合計）", Dr(Materials, Round(purchases)), Cr(AccountsPayable, Round(purchases)));
        decimal planned = v.Number("planned");
        if (planned > 0)
        {
            long pd = Round(directQty * planned), pi = Round(indirectQty * planned);
            long variance = pd + pi - actual;
            r.Step("予定消費額", pd + pi, $"消費した数量 {D(directQty + indirectQty)} kg × 予定消費価格 @{D(planned)}");
            r.Step("材料消費価格差異", variance, variance >= 0 ? "有利差異（貸方差異）" : "不利差異（借方差異）", true);
            r.Entry("消費", date, "材料の消費（予定消費価格で）", Dr(WorkInProcess, pd), Dr(Overhead, pi), Cr(Materials, pd + pi));
            if (variance != 0)
                r.Entry("差異", date, "材料消費価格差異を計上", variance < 0 ? [Dr(MaterialPriceVariance, -variance), Cr(Materials, -variance)] : [Dr(Materials, variance), Cr(MaterialPriceVariance, variance)]);
        }
        else
        {
            r.Entry("消費", date, "材料の消費（実際の消費額）", Dr(WorkInProcess, (long)directCost), Dr(Overhead, (long)indirectCost), Cr(Materials, actual));
        }
        r.Note("直接材料費は仕掛品へ、間接材料費は製造間接費へ振り替えます。月末に実地棚卸で足りなければ、棚卸減耗費を製造間接費にします。");
        return r;
    }
}

/// <summary>労務費（予定賃率・賃率差異・未払賃金）</summary>
public sealed class LaborCost : Topic
{
    public override string Id => "labor-cost";
    public override string Title => "労務費（予定賃率・賃率差異）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "費目別計算";
    public override string Summary => "当月の支払と、月初・月末の未払から実際の消費額を出し、予定賃率で直接・間接に分けて、賃率差異を出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Money("paid", "当月の支払額（支給総額）", 1_250_000),
        Money("prevUnpaid", "前月末の未払額", 300_000),
        Money("unpaid", "当月末の未払額", 350_000),
        Money("rate", "予定賃率（1 時間あたり）", 1_200),
        Num("direct", "直接作業時間", 900, "時間"),
        Num("indirect", "間接作業時間", 150, "時間"),
        Num("idle", "手待時間", 20, "時間"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long paid = v.Money("paid"), prev = v.Money("prevUnpaid"), unpaid = v.Money("unpaid");
        long actual = paid - prev + unpaid;
        long rate = v.Money("rate");
        decimal direct = v.Number("direct"), indirect = v.Number("indirect"), idle = v.Number("idle");
        long d = Round(direct * rate), i = Round((indirect + idle) * rate);
        long variance = d + i - actual;
        r.Step("実際の消費額", actual, "当月の支払 − 前月末の未払 + 当月末の未払");
        r.Step("直接労務費（予定）", d, $"直接作業時間 {D(direct)} 時間 × @{Y(rate)}");
        r.Step("間接労務費（予定）", i, $"（間接作業 {D(indirect)} + 手待 {D(idle)}）時間 × @{Y(rate)}");
        r.Step("賃率差異", variance, variance >= 0 ? "有利差異（貸方差異）" : "不利差異（借方差異）", true);
        var date = v.Date("date");
        var start = new DateOnly(date.Year, date.Month, 1);
        r.Entry("月初", start, "前月末の未払賃金を再振替", Dr(AccruedExpenses, prev), Cr(Wages, prev));
        r.Entry("支払", date, "賃金・給料を支払った", Dr(Wages, paid), Cr(OrdinaryDeposit, paid));
        r.Entry("月末", date, "当月末の未払賃金を計上", Dr(Wages, unpaid), Cr(AccruedExpenses, unpaid));
        r.Entry("消費", date, "労務費の消費（予定賃率で）", Dr(WorkInProcess, d), Dr(Overhead, i), Cr(Wages, d + i));
        if (variance != 0)
            r.Entry("差異", date, "賃率差異を計上", variance < 0 ? [Dr(WageRateVariance, -variance), Cr(Wages, -variance)] : [Dr(Wages, variance), Cr(WageRateVariance, variance)]);
        r.Note("直接工の直接作業時間の分だけが直接労務費（仕掛品）。間接作業・手待時間の分と、間接工の賃金は間接労務費（製造間接費）にします。");
        return r;
    }
}

/// <summary>製造間接費（予定配賦・予算差異・操業度差異）</summary>
public sealed class OverheadTopic : Topic
{
    public override string Id => "overhead";
    public override string Title => "製造間接費（予定配賦・予算差異・操業度差異）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "費目別計算";
    public override string Summary => "予定配賦率で仕掛品に配賦し、実際の発生額との差（配賦差異）を予算差異と操業度差異に分けます。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Pick("budget", "予算", "公式法変動予算", "公式法変動予算", "固定予算"),
        Num("variableRate", "変動費率（1 時間あたり）", 600, "円") with { Visible = x => x.Is("budget", "公式法変動予算") },
        Money("fixedBudget", "月の固定費の予算（固定予算なら予算の総額）", 900_000),
        Num("normal", "月の基準操業度", 1000, "時間"),
        Num("actualHours", "当月の実際操業度", 950, "時間"),
        Money("actual", "当月の実際発生額", 1_480_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        bool variable = v.Is("budget", "公式法変動予算");
        decimal vr = variable ? v.Number("variableRate") : 0;
        long fixedB = v.Money("fixedBudget");
        decimal normal = v.Number("normal"), hours = v.Number("actualHours");
        Require(normal > 0, "基準操業度を入れてください。");
        decimal fr = fixedB / normal;
        decimal rate = vr + fr;
        long applied = Round(rate * hours);
        long actual = v.Money("actual");
        long allowed = variable ? Round(vr * hours) + fixedB : fixedB;
        long total = applied - actual;
        long budgetVar = allowed - actual;
        long capacity = total - budgetVar;
        r.Step("予定配賦率", D(rate, "#,0.##") + " 円/時間", variable ? $"変動費率 {D(vr)} + 固定費率 {D(fr, "#,0.##")}（{Y(fixedB)} ÷ {D(normal)} 時間）" : $"{Y(fixedB)} ÷ {D(normal)} 時間");
        r.Step("予定配賦額", applied, $"{D(rate, "#,0.##")} × 実際操業度 {D(hours)} 時間");
        r.Step("製造間接費配賦差異", total, "予定配賦額 − 実際発生額" + (total >= 0 ? "（有利）" : "（不利）"), true);
        r.Step("予算許容額", allowed, variable ? $"変動費率 × 実際操業度 + 固定費予算" : "固定予算では予算額のまま");
        r.Step("予算差異", budgetVar, "予算許容額 − 実際発生額" + (budgetVar >= 0 ? "（有利）" : "（不利）"));
        r.Step("操業度差異", capacity, variable ? $"固定費率 × (実際 {D(hours)} − 基準 {D(normal)})" : "配賦差異 − 予算差異");
        var date = v.Date("date");
        r.Entry("配賦", date, "製造間接費を予定配賦", Dr(WorkInProcess, applied), Cr(Overhead, applied));
        if (total != 0) r.Entry("差異", date, "製造間接費配賦差異を計上", total < 0 ? [Dr(OverheadVariance, -total), Cr(Overhead, -total)] : [Dr(Overhead, total), Cr(OverheadVariance, total)]);
        r.Note("配賦差異は毎月繰り越し、会計年度の終わりに売上原価に振り替えます（原価差異の会計処理）。");
        return r;
    }
}

/// <summary>部門別計算（直接配賦法・相互配賦法）</summary>
public sealed class DepartmentAllocation : Topic
{
    public override string Id => "department-allocation";
    public override string Title => "部門別計算（直接配賦法・相互配賦法）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "部門別・個別原価計算";
    public override string Summary => "補助部門の費用を、配賦の基準の割合で製造部門に配り、製造部門費を出します（相互配賦法は簡便法）。";

    private static readonly string[] Ids = ["m1", "m2", "s1", "s2", "s3"];

    protected override IEnumerable<Input> Define() =>
    [
        Pick("method", "方法", "直接配賦法", "直接配賦法", "相互配賦法（簡便法）"),
        new Input("depts", "部門費（第 1 次集計の後）", InputKind.Text)
        {
            Columns = [new("name", "部門", InputKind.Text), new("kind", "種類", InputKind.Choice, ["製造部門", "補助部門"]), new("cost", "部門費", InputKind.Money),
                       new("m1", "→1 列目の部門", InputKind.Number), new("m2", "→2 列目", InputKind.Number), new("s1", "→3 列目", InputKind.Number), new("s2", "→4 列目", InputKind.Number), new("s3", "→5 列目", InputKind.Number)],
            DefaultRows =
            [
                ["切削部", "製造部門", "1,500,000", "", "", "", "", ""],
                ["組立部", "製造部門", "1,200,000", "", "", "", "", ""],
                ["動力部", "補助部門", "600,000", "50", "30", "", "20", ""],
                ["修繕部", "補助部門", "400,000", "40", "40", "20", "", ""],
                ["事務部", "補助部門", "300,000", "50", "50", "", "", ""],
            ],
            Help = "補助部門の行に、各部門へ配る基準（割合・時間・人数など）を、上から 1〜5 列目の部門の順に入れます",
        },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var rows = v.Rows("depts");
        Require(rows.Count is >= 2 and <= 5, "部門は 2〜5 行にしてください。");
        int n = rows.Count;
        string[] names = [.. rows.Select(x => x.Text("name"))];
        bool[] service = [.. rows.Select(x => x.Text("kind") == "補助部門")];
        decimal[,] basis = new decimal[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) basis[i, j] = rows[i].Number(Ids[j]);
        var cost = rows.Select(x => (decimal)x.Money("cost")).ToArray();
        var final = cost.ToArray();
        var table = new List<ResultRow> { R(["部門費", .. cost.Select(c => Y((long)c))]) };

        decimal[] Allocate(int from, decimal amount, bool includeService)
        {
            var share = new decimal[n];
            var targets = Enumerable.Range(0, n).Where(j => j != from && (includeService || !service[j]) && basis[from, j] > 0).ToList();
            decimal total = targets.Sum(j => basis[from, j]);
            if (total == 0) return share;
            long used = 0;
            for (int k = 0; k < targets.Count; k++)
            {
                int j = targets[k];
                long a = k == targets.Count - 1 ? (long)amount - used : Floor(amount * basis[from, j] / total);
                share[j] = a;
                used += a;
            }
            return share;
        }

        bool mutual = v.Choice("method").StartsWith("相互", StringComparison.Ordinal);
        var received = new decimal[n];
        for (int s = 0; s < n; s++)
        {
            if (!service[s]) continue;
            var share = Allocate(s, cost[s], mutual);
            for (int j = 0; j < n; j++) { final[j] += share[j]; if (service[j]) received[j] += share[j]; }
            final[s] -= cost[s];
            table.Add(R([$"{names[s]}費の配賦{(mutual ? "（第 1 次）" : "")}", .. Enumerable.Range(0, n).Select(j => j == s ? Y(-(long)cost[s]) : share[j] == 0 ? "" : Y((long)share[j]))]));
        }
        if (mutual)
        {
            for (int s = 0; s < n; s++)
            {
                if (!service[s] || received[s] == 0) continue;
                var share = Allocate(s, received[s], false);
                for (int j = 0; j < n; j++) final[j] += share[j];
                final[s] -= received[s];
                table.Add(R([$"{names[s]}費の配賦（第 2 次）", .. Enumerable.Range(0, n).Select(j => j == s ? Y(-(long)received[s]) : share[j] == 0 ? "" : Y((long)share[j]))]));
            }
        }
        table.Add(Total(["製造部門費", .. final.Select((c, j) => service[j] ? "" : Y((long)c))]));
        r.Table("部門費配賦表", ["", .. names], table);
        for (int j = 0; j < n; j++) if (!service[j]) r.Step($"{names[j]}の製造部門費", (long)final[j], strong: true);
        r.Note(mutual ? "相互配賦法（簡便法）: 第 1 次は補助部門どうしにも配り、第 2 次は受け取った分を製造部門だけに配ります。" : "直接配賦法: 補助部門どうしのやりとりは無視して、製造部門だけに配ります。");
        return r;
    }
}

/// <summary>個別原価計算（製造指図書ごとの原価）</summary>
public sealed class JobOrderCosting : Topic
{
    private static readonly string[] States = ["完成・引渡済", "完成・未引渡", "未完成"];

    public override string Id => "job-order";
    public override string Title => "個別原価計算（原価計算表）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "部門別・個別原価計算";
    public override string Summary => "製造指図書ごとに直接材料費・直接労務費・製造間接費を集め、完成品原価・売上原価・月末仕掛品を出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Money("rate", "製造間接費の予定配賦率（1 時間あたり）", 1_500),
        new Input("jobs", "製造指図書", InputKind.Text)
        {
            Columns = [new("no", "指図書", InputKind.Text), new("prior", "前月繰越", InputKind.Money), new("material", "直接材料費", InputKind.Money), new("labor", "直接労務費", InputKind.Money), new("hours", "直接作業時間", InputKind.Number, null, "時間"), new("state", "月末の状態", InputKind.Choice, States)],
            DefaultRows = [["#101", "300,000", "0", "120,000", "100", States[0]], ["#102", "0", "400,000", "240,000", "200", States[1]], ["#103", "0", "250,000", "90,000", "80", States[2]]],
        },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long rate = v.Money("rate");
        long done = 0, sold = 0, wip = 0, product = 0;
        var rows = new List<ResultRow>();
        foreach (var j in v.Rows("jobs"))
        {
            long oh = Round(j.Number("hours") * rate);
            long total = j.Money("prior") + j.Money("material") + j.Money("labor") + oh;
            string state = j.Text("state");
            rows.Add(R(j.Text("no"), Y(j.Money("prior")), Y(j.Money("material")), Y(j.Money("labor")), Y(oh), Y(total), state));
            if (state == States[2]) wip += total;
            else
            {
                done += total;
                if (state == States[0]) sold += total; else product += total;
            }
        }
        r.Table("原価計算表", ["指図書", "前月繰越", "直接材料費", "直接労務費", "製造間接費", "合計", "状態"], rows, new HashSet<int> { 1, 2, 3, 4, 5 });
        r.Step("完成品原価", done, "完成した指図書の合計", true);
        r.Step("売上原価", sold, "引き渡した指図書の合計");
        r.Step("月末仕掛品", wip, "未完成の指図書の合計");
        r.Step("月末製品", product, "完成して、まだ引き渡していない指図書");
        var date = v.Date("date");
        r.Entry("完成", date, "完成した製品を製品勘定へ", Dr(FinishedGoods, done), Cr(WorkInProcess, done));
        r.Entry("引渡し", date, "引き渡した製品の原価を売上原価へ", Dr(CostOfGoodsSold, sold), Cr(FinishedGoods, sold));
        r.Note("製造間接費は、直接作業時間 × 予定配賦率で各指図書に配賦しています。前月から続く指図書は、前月までの原価（前月繰越）を足します。");
        return r;
    }
}

/// <summary>総合原価計算の計算（平均法・先入先出法、正常仕損・減損の度外視法）</summary>
internal static class ProcessCalc
{
    public sealed record Data(
        decimal BeginQty, decimal BeginProgress, long BeginMaterial, long BeginConversion,
        decimal InQty, long InMaterial, long InConversion,
        decimal Completed, decimal EndQty, decimal EndProgress,
        decimal SpoilQty, decimal SpoilPoint, long SpoilValue,
        bool Fifo, bool MaterialAtStart, bool? CompletedOnly);

    public sealed record Result(long EndMaterial, long EndConversion, long CompletedCost, decimal UnitCost, bool CompletedOnly,
        decimal EuMaterialEnd, decimal EuConversionEnd, decimal EuMaterialDenominator, decimal EuConversionDenominator);

    public static Result Run(Data d)
    {
        decimal bp = d.BeginProgress / 100m, ep = d.EndProgress / 100m, sp = d.SpoilPoint / 100m;
        bool completedOnly = d.CompletedOnly ?? sp > ep;
        decimal eumB = d.MaterialAtStart ? d.BeginQty : d.BeginQty * bp;
        decimal eumE = d.MaterialAtStart ? d.EndQty : d.EndQty * ep;
        decimal eumS = d.MaterialAtStart ? d.SpoilQty : d.SpoilQty * sp;
        decimal eucB = d.BeginQty * bp, eucE = d.EndQty * ep, eucS = d.SpoilQty * sp;

        decimal denM = d.Completed + eumE + (completedOnly ? eumS : 0) - (d.Fifo ? eumB : 0);
        decimal denC = d.Completed + eucE + (completedOnly ? eucS : 0) - (d.Fifo ? eucB : 0);
        // 両者負担のときは、仕損品の評価額を材料費から差し引いてから配分する
        long poolM = (d.Fifo ? d.InMaterial : d.BeginMaterial + d.InMaterial) - (completedOnly ? 0 : d.SpoilValue);
        long poolC = d.Fifo ? d.InConversion : d.BeginConversion + d.InConversion;
        long endM = denM <= 0 ? 0 : (long)Math.Round(poolM * eumE / denM, MidpointRounding.AwayFromZero);
        long endC = denC <= 0 ? 0 : (long)Math.Round(poolC * eucE / denC, MidpointRounding.AwayFromZero);
        long total = d.BeginMaterial + d.BeginConversion + d.InMaterial + d.InConversion;
        long completedCost = total - endM - endC - d.SpoilValue;
        return new Result(endM, endC, completedCost, d.Completed == 0 ? 0 : completedCost / d.Completed, completedOnly, eumE, eucE, denM, denC);
    }
}

/// <summary>単純総合原価計算（平均法・先入先出法、正常仕損・減損）</summary>
public sealed class ProcessCosting : Topic
{
    public override string Id => "process-costing";
    public override string Title => "総合原価計算（平均法・先入先出法・仕損・減損）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "総合原価計算";
    public override string Summary => "完成品換算量で月末仕掛品の原価を出し、完成品総合原価と単位原価を計算します。正常仕損・減損は度外視法で、完成品か両者に負担させます。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Pick("method", "月末仕掛品の評価", "平均法", "平均法", "先入先出法"),
        Pick("material", "材料の投入", "工程の始点で投入", "工程の始点で投入", "加工に応じて投入"),
        Num("beginQty", "月初仕掛品の数量", 200, "個"),
        Pct("beginProgress", "月初仕掛品の加工進捗度", 50m),
        Money("beginMaterial", "月初仕掛品の材料費", 120_000),
        Money("beginConversion", "月初仕掛品の加工費", 60_000),
        Num("inQty", "当月の投入数量", 1000, "個"),
        Money("inMaterial", "当月の材料費", 600_000),
        Money("inConversion", "当月の加工費", 675_000),
        Num("completed", "完成品の数量", 900, "個"),
        Num("endQty", "月末仕掛品の数量", 250, "個"),
        Pct("endProgress", "月末仕掛品の加工進捗度", 40m),
        Num("spoilQty", "正常仕損・減損の数量", 50, "個"),
        Pct("spoilPoint", "仕損・減損の発生点（進捗度）", 100m),
        Money("spoilValue", "仕損品の評価額（処分価額）", 0),
        Pick("burden", "仕損費の負担", "発生点で判断", "発生点で判断", "完成品だけが負担", "完成品と月末仕掛品の両者が負担"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        decimal bq = v.Number("beginQty"), iq = v.Number("inQty"), cq = v.Number("completed"), eq = v.Number("endQty"), sq = v.Number("spoilQty");
        Require(bq + iq == cq + eq + sq, $"数量が合いません: 月初 {D(bq)} + 投入 {D(iq)} ≠ 完成 {D(cq)} + 月末 {D(eq)} + 仕損 {D(sq)}");
        bool? only = v.Choice("burden") switch { "完成品だけが負担" => true, "完成品と月末仕掛品の両者が負担" => false, _ => null };
        var res = ProcessCalc.Run(new(bq, v.Number("beginProgress"), v.Money("beginMaterial"), v.Money("beginConversion"),
            iq, v.Money("inMaterial"), v.Money("inConversion"), cq, eq, v.Number("endProgress"),
            sq, v.Number("spoilPoint"), v.Money("spoilValue"), v.Is("method", "先入先出法"), v.Is("material", "工程の始点で投入"), only));
        r.Table("生産データ（完成品換算量）", ["", "材料費", "加工費"],
        [
            R("月末仕掛品の換算量", D(res.EuMaterialEnd), D(res.EuConversionEnd)),
            R("配分の分母（換算量）", D(res.EuMaterialDenominator), D(res.EuConversionDenominator)),
        ], new HashSet<int> { 1, 2 });
        r.Step("仕損費の負担", res.CompletedOnly ? "完成品だけが負担（発生点が月末仕掛品の進捗度より後）" : "完成品と月末仕掛品の両者が負担");
        r.Step("月末仕掛品の材料費", res.EndMaterial, v.Is("method", "平均法") ? "（月初 + 当月）の材料費 × 月末の換算量 ÷ 分母" : "当月の材料費 × 月末の換算量 ÷ 分母");
        r.Step("月末仕掛品の加工費", res.EndConversion);
        r.Step("月末仕掛品原価", res.EndMaterial + res.EndConversion, strong: true);
        r.Step("完成品総合原価", res.CompletedCost, "月初 + 当月 − 月末仕掛品 − 仕損品の評価額", true);
        r.Step("完成品単位原価", D(res.UnitCost, "#,0.##") + " 円", $"÷ {D(cq)} 個");
        var date = v.Date("date");
        r.Entry("完成", date, "完成品を製品勘定へ", Dr(FinishedGoods, res.CompletedCost), Cr(WorkInProcess, res.CompletedCost));
        if (v.Money("spoilValue") > 0) r.Entry("仕損品", date, "仕損品の評価額を貯蔵品に", Dr(Supplies, v.Money("spoilValue")), Cr(WorkInProcess, v.Money("spoilValue")));
        r.Note("度外視法: 正常仕損・減損の原価を別に計算せず、負担させるほうの換算量だけで配分することで、自然に負担させます。");
        return r;
    }
}

/// <summary>等級別総合原価計算</summary>
public sealed class GradeCosting : Topic
{
    public override string Id => "grade-costing";
    public override string Title => "等級別総合原価計算（等価係数）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "総合原価計算";
    public override string Summary => "同じ工程でつくる大きさ違いの製品に、等価係数 × 完成数量（積数）の比で完成品総合原価を配分します。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Money("total", "完成品総合原価", 2_400_000),
        Table("grades", "等級製品",
            [C("name", "製品", InputKind.Text), C("qty", "完成数量", InputKind.Number, "個"), C("factor", "等価係数", InputKind.Number)],
            ["1 級品", "1000", "1"], ["2 級品", "2000", "0.8"], ["3 級品", "1000", "0.6"]),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long total = v.Money("total");
        var g = v.Rows("grades").Select(x => (Name: x.Text("name"), Qty: x.Number("qty"), Factor: x.Number("factor"))).ToList();
        decimal sum = g.Sum(x => x.Qty * x.Factor);
        Require(sum > 0, "完成数量と等価係数を入れてください。");
        long used = 0;
        var rows = new List<ResultRow>();
        for (int i = 0; i < g.Count; i++)
        {
            var x = g[i];
            decimal w = x.Qty * x.Factor;
            long cost = i == g.Count - 1 ? total - used : Round(total * w / sum);
            used += cost;
            rows.Add(R(x.Name, D(x.Qty), D(x.Factor), D(w), Y(cost), x.Qty == 0 ? "" : D(cost / x.Qty, "#,0.##")));
        }
        rows.Add(Total("合計", "", "", D(sum), Y(total), ""));
        r.Table("等級別の配分", ["製品", "完成数量", "等価係数", "積数", "完成品原価", "単位原価"], rows);
        r.Step("積数 1 あたりの原価", D(total / sum, "#,0.##") + " 円", $"{Y(total)} ÷ 積数 {D(sum)}", true);
        return r;
    }
}

/// <summary>組別総合原価計算</summary>
public sealed class GroupCosting : Topic
{
    public override string Id => "group-costing";
    public override string Title => "組別総合原価計算";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "総合原価計算";
    public override string Summary => "種類の違う製品（組）ごとに、組直接費をそのまま、組間接費を配賦の基準で配ってから、組ごとに総合原価計算をします（平均法）。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Money("indirect", "組間接費（加工費）", 1_200_000),
        new Input("groups", "組", InputKind.Text)
        {
            Columns =
            [
                new("name", "組", InputKind.Text), new("basis", "配賦の基準（直接作業時間）", InputKind.Number),
                new("bQty", "月初の数量", InputKind.Number), new("bProg", "月初の進捗 %", InputKind.Percent), new("bMat", "月初の材料費", InputKind.Money), new("bConv", "月初の加工費", InputKind.Money),
                new("inQty", "投入数量", InputKind.Number), new("mat", "当月の材料費", InputKind.Money), new("conv", "当月の組直接加工費", InputKind.Money),
                new("done", "完成数量", InputKind.Number), new("eQty", "月末の数量", InputKind.Number), new("eProg", "月末の進捗 %", InputKind.Percent),
            ],
            DefaultRows =
            [
                ["A 組", "600", "100", "50", "50,000", "40,000", "900", "450,000", "500,000", "800", "200", "50"],
                ["B 組", "400", "0", "0", "0", "0", "500", "300,000", "260,000", "400", "100", "40"],
            ],
        },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var groups = v.Rows("groups");
        decimal basis = groups.Sum(g => g.Number("basis"));
        Require(basis > 0, "配賦の基準を入れてください。");
        long indirect = v.Money("indirect");
        long used = 0;
        var date = v.Date("date");
        var rows = new List<ResultRow>();
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            long share = i == groups.Count - 1 ? indirect - used : Round(indirect * g.Number("basis") / basis);
            used += share;
            decimal bq = g.Number("bQty"), iq = g.Number("inQty"), done = g.Number("done"), eq = g.Number("eQty");
            Require(bq + iq == done + eq, $"{g.Text("name")}: 数量が合いません（月初 + 投入 = 完成 + 月末）。");
            var res = ProcessCalc.Run(new(bq, g.Number("bProg"), g.Money("bMat"), g.Money("bConv"), iq, g.Money("mat"), g.Money("conv") + share,
                done, eq, g.Number("eProg"), 0, 0, 0, false, true, false));
            rows.Add(R(g.Text("name"), Y(share), Y(res.EndMaterial + res.EndConversion), Y(res.CompletedCost), D(res.UnitCost, "#,0.##")));
            r.Entry("完成", date, $"{g.Text("name")}の完成品を製品へ", Dr(FinishedGoods, res.CompletedCost), Cr(WorkInProcess, res.CompletedCost));
        }
        r.Table("組ごとの原価", ["組", "組間接費の配賦額", "月末仕掛品", "完成品総合原価", "単位原価"], rows);
        r.Step("組間接費の配賦率", D(indirect / basis, "#,0.##") + " 円", $"{Y(indirect)} ÷ 配賦の基準の合計 {D(basis)}", true);
        r.Note("組ごとの総合原価計算は平均法・材料は始点投入で計算しています。");
        return r;
    }
}

/// <summary>標準原価計算（原価差異の分析）</summary>
public sealed class StandardCosting : Topic
{
    public override string Id => "standard-costing";
    public override string Title => "標準原価計算（差異分析）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "標準原価計算";
    public override string Summary => "標準原価と実際原価の差を、価格差異・数量差異・賃率差異・時間差異・予算差異・能率差異・操業度差異に分けます。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "月末の日", new(2026, 10, 31)),
        Money("stdPrice", "標準の材料単価（1 kg）", 200),
        Num("stdQty", "製品 1 個の標準消費量", 5, "kg"),
        Money("stdWage", "標準の賃率（1 時間）", 1_500),
        Num("stdHours", "製品 1 個の標準直接作業時間", 2, "時間"),
        Money("varRate", "変動費率（1 時間）", 800),
        Money("fixedBudget", "月の固定費の予算", 2_640_000),
        Num("normal", "月の基準操業度（直接作業時間）", 2200, "時間"),
        Num("bQty", "月初仕掛品の数量", 100, "個"),
        Pct("bProg", "月初仕掛品の進捗度", 50m),
        Num("done", "完成品の数量", 1000, "個"),
        Num("eQty", "月末仕掛品の数量", 200, "個"),
        Pct("eProg", "月末仕掛品の進捗度", 40m),
        Num("actPrice", "実際の材料単価", 210, "円"),
        Num("actQty", "実際の材料消費量", 5600, "kg"),
        Num("actWage", "実際の賃率", 1520, "円"),
        Num("actHours", "実際の直接作業時間", 2100, "時間"),
        Money("actOverhead", "実際の製造間接費", 4_300_000),
        Pick("efficiency", "能率差異", "変動費と固定費から（三分法）", "変動費と固定費から（三分法）", "変動費だけから（固定費の能率差異は操業度差異に）"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        decimal sp = v.Money("stdPrice"), sq = v.Number("stdQty"), sw = v.Money("stdWage"), sh = v.Number("stdHours");
        decimal vr = v.Money("varRate"), normal = v.Number("normal");
        long fixedB = v.Money("fixedBudget");
        Require(normal > 0, "基準操業度を入れてください。");
        decimal fr = fixedB / normal, ohRate = vr + fr;
        decimal unit = sp * sq + sw * sh + ohRate * sh;
        decimal done = v.Number("done");
        decimal mEU = done + v.Number("eQty") - v.Number("bQty");
        decimal cEU = done + v.Number("eQty") * v.Number("eProg") / 100m - v.Number("bQty") * v.Number("bProg") / 100m;
        r.Table("標準原価カード", ["費目", "標準単価", "標準の量", "金額"],
        [
            R("直接材料費", Y((long)sp), D(sq) + " kg", Y(Round(sp * sq))),
            R("直接労務費", Y((long)sw), D(sh) + " 時間", Y(Round(sw * sh))),
            R("製造間接費", D(ohRate, "#,0.##"), D(sh) + " 時間", Y(Round(ohRate * sh))),
            Total("製品 1 個の標準原価", "", "", Y(Round(unit))),
        ]);
        r.Step("当月投入（材料）", D(mEU) + " 個", "完成 + 月末 − 月初（材料は始点投入）");
        r.Step("当月投入（加工）", D(cEU) + " 個", "完成 + 月末の換算量 − 月初の換算量");

        decimal ap = v.Number("actPrice"), aq = v.Number("actQty"), aw = v.Number("actWage"), ah = v.Number("actHours");
        long actOh = v.Money("actOverhead");
        decimal stdQtyTotal = mEU * sq, stdHoursTotal = cEU * sh;
        long priceVar = Round((sp - ap) * aq);
        long qtyVar = Round(sp * (stdQtyTotal - aq));
        long rateVar = Round((sw - aw) * ah);
        long timeVar = Round(sw * (stdHoursTotal - ah));
        long allowed = Round(vr * ah) + fixedB;
        long budgetVar = allowed - actOh;
        bool three = v.Choice("efficiency").StartsWith("変動費と固定費", StringComparison.Ordinal);
        long effVar = Round((three ? ohRate : vr) * (stdHoursTotal - ah));
        long capVar = three ? Round(fr * (ah - normal)) : Round(fr * (stdHoursTotal - normal));
        static string S(long x) => (x >= 0 ? "有利 " : "不利 ") + LedgerScope.Core.Money.Num(Math.Abs(x));
        r.Table("原価差異", ["差異", "金額", "計算"],
        [
            R("価格差異", S(priceVar), $"(標準 {D(sp)} − 実際 {D(ap)}) × 実際消費量 {D(aq)}"),
            R("数量差異", S(qtyVar), $"標準 {D(sp)} × (標準消費量 {D(stdQtyTotal)} − 実際 {D(aq)})"),
            R("賃率差異", S(rateVar), $"(標準 {D(sw)} − 実際 {D(aw)}) × 実際時間 {D(ah)}"),
            R("時間差異", S(timeVar), $"標準 {D(sw)} × (標準時間 {D(stdHoursTotal)} − 実際 {D(ah)})"),
            R("予算差異", S(budgetVar), $"予算許容額 {Y(allowed)} − 実際 {Y(actOh)}"),
            R("能率差異", S(effVar), $"{(three ? "標準配賦率" : "変動費率")} {D(three ? ohRate : vr, "#,0.##")} × (標準時間 − 実際時間)"),
            R("操業度差異", S(capVar), $"固定費率 {D(fr, "#,0.##")} × ({(three ? "実際時間" : "標準時間")} − 基準操業度)"),
        ], new HashSet<int> { 1 });
        long totalVar = priceVar + qtyVar + rateVar + timeVar + budgetVar + effVar + capVar;
        r.Step("原価差異の合計", totalVar, totalVar >= 0 ? "有利（貸方差異）" : "不利（借方差異）", true);

        long actualMat = Round(ap * aq), actualLab = Round(aw * ah);
        long stdCompleted = Round(unit * done);
        long stdBegin = Round((sp * sq) * v.Number("bQty") + (sw * sh + ohRate * sh) * v.Number("bQty") * v.Number("bProg") / 100m);
        long stdEnd = Round((sp * sq) * v.Number("eQty") + (sw * sh + ohRate * sh) * v.Number("eQty") * v.Number("eProg") / 100m);
        r.Step("完成品の標準原価", stdCompleted, $"@{D(unit, "#,0.##")} × {D(done)} 個");
        r.Step("月初・月末仕掛品の標準原価", $"{Yen(stdBegin)}・{Yen(stdEnd)}");
        var date = v.Date("date");
        r.Entry("投入", date, "実際原価を仕掛品へ（パーシャル・プラン）", Dr(WorkInProcess, actualMat + actualLab + actOh), Cr(Materials, actualMat), Cr(Wages, actualLab), Cr(Overhead, actOh));
        r.Entry("完成", date, "完成品を標準原価で製品へ", Dr(FinishedGoods, stdCompleted), Cr(WorkInProcess, stdCompleted));
        r.Entry("差異", date, "仕掛品勘定で原価差異を出す", totalVar < 0 ? [Dr(StandardCostVariance, -totalVar), Cr(WorkInProcess, -totalVar)] : [Dr(WorkInProcess, totalVar), Cr(StandardCostVariance, totalVar)]);
        r.Note("パーシャル・プランは仕掛品勘定の借方を実際原価で記入し、差異が仕掛品勘定で出ます。シングル・プランは借方も標準原価で記入し、差異は材料・賃金・製造間接費の勘定で出ます。");
        return r;
    }
}

/// <summary>直接原価計算と CVP 分析</summary>
public sealed class DirectCosting : Topic
{
    public override string Id => "direct-costing";
    public override string Title => "直接原価計算・CVP 分析（損益分岐点）";
    public override Grade Grade => Grade.Second;
    public override Branch Branch => Branch.Industrial;
    public override string Area => "直接原価計算";
    public override string Summary => "費用を変動費と固定費に分けて貢献利益を出し、全部原価計算との利益の差（固定費調整）、損益分岐点、安全余裕率、目標利益の販売量を出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Money("price", "販売単価", 2_000),
        Num("sold", "販売量", 4000, "個"),
        Num("produced", "生産量", 5000, "個"),
        Num("beginQty", "期首の製品の数量", 0, "個"),
        Money("beginFixed", "期首の製品に含まれる固定製造原価", 0),
        Money("varMfg", "1 個の変動製造原価", 800),
        Money("varSell", "1 個の変動販売費", 200),
        Money("fixedMfg", "固定製造原価", 2_000_000),
        Money("fixedSga", "固定販売費・一般管理費", 1_000_000),
        Money("target", "目標の営業利益", 1_500_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long price = v.Money("price");
        decimal sold = v.Number("sold"), produced = v.Number("produced"), bq = v.Number("beginQty");
        Require(bq + produced >= sold, "販売量が、期首の製品と生産量の合計を超えています。");
        Require(produced > 0, "生産量を入れてください。");
        long vm = v.Money("varMfg"), vs = v.Money("varSell"), fm = v.Money("fixedMfg"), fs = v.Money("fixedSga");
        long sales = Round(price * sold);
        long variable = Round((vm + vs) * sold);
        long contribution = sales - variable;
        long directIncome = contribution - fm - fs;
        decimal fixedPerUnit = fm / produced;
        decimal endQty = bq + produced - sold;
        long endFixed = Round(fixedPerUnit * endQty);
        long beginFixed = v.Money("beginFixed");
        // 全部原価計算: 先入先出で、期首の製品から先に売れたとする
        long absorptionIncome = directIncome + endFixed - beginFixed;
        r.Table("損益計算書の比較", ["", "直接原価計算", "全部原価計算"],
        [
            R("売上高", Y(sales), Y(sales)),
            R("変動費", Y(variable), ""),
            Total("貢献利益", Y(contribution), ""),
            R("固定費", Y(fm + fs), ""),
            Total("営業利益", Y(directIncome), Y(absorptionIncome)),
        ], new HashSet<int> { 1, 2 });
        r.Step("固定費調整", absorptionIncome - directIncome, $"期末の製品に含まれる固定製造原価 {Y(endFixed)} − 期首の分 {Y(beginFixed)}");
        decimal cmRatio = sales == 0 ? 0 : (decimal)contribution / sales;
        decimal cmUnit = price - vm - vs;
        Require(cmUnit > 0, "1 個の貢献利益がプラスになるように、販売単価を変動費より大きくしてください。");
        decimal bepQty = (fm + fs) / cmUnit;
        long bepSales = Round(bepQty * price);
        r.Step("貢献利益率", P(cmRatio * 100), "貢献利益 ÷ 売上高");
        r.Step("損益分岐点の販売量", D(Math.Ceiling(bepQty)) + " 個", $"固定費 {Y(fm + fs)} ÷ 1 個の貢献利益 {D(cmUnit)}", true);
        r.Step("損益分岐点の売上高", bepSales, "販売量 × 販売単価（= 固定費 ÷ 貢献利益率）", true);
        r.Step("安全余裕率", P(sales == 0 ? 0 : (sales - bepSales) * 100m / sales), "（売上高 − 損益分岐点の売上高）÷ 売上高");
        r.Step("目標の営業利益を出す販売量", D(Math.Ceiling((fm + fs + v.Money("target")) / cmUnit)) + " 個", $"（固定費 + 目標 {Y(v.Money("target"))}）÷ 1 個の貢献利益");
        if (directIncome > 0) r.Step("経営レバレッジ係数", D(contribution / (decimal)directIncome, "0.##"), "貢献利益 ÷ 営業利益。売上が 1% 変わると利益が何 % 変わるか");
        r.Note("直接原価計算では固定製造原価をその期の費用にするので、在庫が増えても利益は増えません。全部原価計算では在庫に固定費が残るので、作りすぎると利益が大きく見えます。");
        return r;
    }
}
