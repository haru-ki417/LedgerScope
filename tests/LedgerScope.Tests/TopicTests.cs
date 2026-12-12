using LedgerScope.Core;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Topics;
using LedgerScope.Core.Topics.Commercial;
using LedgerScope.Core.Topics.Industrial;
using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Tests;

/// <summary>
/// 論点ツールを、検定の過去問レベルの例題で確かめる。
/// 例題の数字は各ツールの既定の値（画面を開いたときに出る値）にしてあり、答えは手で計算した値。
/// </summary>
public class TopicTests
{
    // ---------------------------------------------------------------- 道具

    private static long Step(TopicResult r, string label)
    {
        var s = r.Steps.FirstOrDefault(x => x.Label == label) ?? throw new Xunit.Sdk.XunitException($"「{label}」の段がありません。あるのは: {string.Join("、", r.Steps.Select(x => x.Label))}");
        return Money.Parse(s.Value.Replace("円", "", StringComparison.Ordinal)) ?? throw new Xunit.Sdk.XunitException($"「{label}」の値が金額ではありません: {s.Value}");
    }

    private static EntryDraft Entry(TopicResult r, string descriptionPart) =>
        r.Entries.Select(e => e.Draft).FirstOrDefault(d => d.Description.Contains(descriptionPart, StringComparison.Ordinal))
        ?? throw new Xunit.Sdk.XunitException($"「{descriptionPart}」の仕訳がありません。あるのは: {string.Join("、", r.Entries.Select(e => e.Draft.Description))}");

    private static long Dr(EntryDraft d, string code) => d.Lines.Where(l => l.AccountCode == code && l.Side == Side.Debit).Sum(l => l.Amount);
    private static long Cr(EntryDraft d, string code) => d.Lines.Where(l => l.AccountCode == code && l.Side == Side.Credit).Sum(l => l.Amount);

    public static TheoryData<string> AllTopics()
    {
        var d = new TheoryData<string>();
        foreach (var t in TopicCatalog.All) d.Add(t.Id);
        return d;
    }

    // ---------------------------------------------------------------- すべての論点

    [Theory]
    [MemberData(nameof(AllTopics))]
    public void すべての論点が例題で計算でき_仕訳は貸借が一致し_科目はカタログにある(string id)
    {
        var t = TopicCatalog.Find(id)!;
        var r = t.Example();
        Assert.True(r.Steps.Count > 0 || r.Tables.Count > 0, "結果が空です");
        foreach (var e in r.Entries)
        {
            Assert.Equal(e.Draft.DebitTotal, e.Draft.CreditTotal);
            Assert.All(e.Draft.Lines, l => Assert.True(l.Amount > 0));
            if (e.Postable) Assert.All(e.Draft.Lines, l => Assert.True(AccountPresets.Catalog.Contains(l.AccountCode), $"{l.AccountCode} がカタログにありません"));
        }
        Assert.False(string.IsNullOrWhiteSpace(t.Title));
        Assert.Contains(t.Grade, Enum.GetValues<Grade>());
    }

    [Fact]
    public void 論点のIDは重複しない() =>
        Assert.Equal(TopicCatalog.All.Count, TopicCatalog.All.Select(t => t.Id).Distinct().Count());

    [Fact]
    public void 入力が正しくないときは分かる言葉で知らせる()
    {
        var t = new SecuritiesTrade();
        var v = t.NewValues().Set("sellQty", "99999");
        var ex = Assert.Throws<TopicInputException>(() => t.Compute(v));
        Assert.Contains("売却した株数", ex.Message);
        v = t.NewValues().Set("sellPrice", "あいう");
        Assert.Throws<TopicInputException>(() => t.Compute(v));
    }

    // ---------------------------------------------------------------- 有価証券

    [Fact]
    public void 有価証券の売買_平均原価法()
    {
        // 1,000 株 @800（手数料 20,000）と 1,000 株 @850（手数料 20,000）→ 平均 @845。1,200 株を @900 で売る
        var r = new SecuritiesTrade().Example();
        Assert.Equal(1_014_000, Step(r, "売った株の帳簿価額"));
        Assert.Equal(66_000, Step(r, "売却益"));
        var sale = Entry(r, "売却");
        Assert.Equal(1_080_000, Dr(sale, OtherReceivable));
        Assert.Equal(1_014_000, Cr(sale, TradingSecurities));
        Assert.Equal(66_000, Cr(sale, GainOnSecurities));
    }

    [Fact]
    public void 端数利息_額面100万円_年0_73パーセント_49日()
    {
        var r = new BondAccruedInterest().Example();
        Assert.Equal(980, Step(r, "端数利息"));
        var e = Entry(r, "債券の購入");
        Assert.Equal(985_000, Dr(e, TradingSecurities));
        Assert.Equal(980, Dr(e, SecuritiesInterest));
        Assert.Equal(985_980, Cr(e, CurrentDeposit));
    }

    [Fact]
    public void その他有価証券_全部純資産直入法と税効果()
    {
        var r = new SecuritiesValuation().Example();
        var b = Entry(r, "B 社株式を時価");
        Assert.Equal(60_000, Dr(b, AvailableForSale));
        Assert.Equal(18_000, Cr(b, DeferredTaxLiability));
        Assert.Equal(42_000, Cr(b, ValuationDifference));
        var c = Entry(r, "C 社株式を時価");
        Assert.Equal(9_000, Dr(c, DeferredTaxAsset));
        Assert.Equal(21_000, Dr(c, ValuationDifference));
        Assert.Equal(30_000, Cr(c, AvailableForSale));
        Assert.Contains(r.Entries, e => e.Draft.Description.Contains("振り戻し", StringComparison.Ordinal));
    }

    [Fact]
    public void 売買目的有価証券は評価差額を純額で評価損益にする()
    {
        var t = new SecuritiesValuation();
        var r = t.Compute(t.NewValues().Set("purpose", "売買目的有価証券"));
        Assert.Equal(30_000, Step(r, "有価証券評価益"));
        Assert.Equal(30_000, Cr(Entry(r, "売買目的有価証券を時価"), SecuritiesValuationGain));
    }

    [Fact]
    public void 満期保有目的債券_償却原価法_定額法()
    {
        // 額面 2,000,000 を 1,940,000 で取得、5 年 → 毎年 12,000
        var r = new AmortizedCost().Example();
        Assert.Equal(12_000, Step(r, "当期の償却額"));
        Assert.Equal(12_000, Cr(Entry(r, "償却原価法"), SecuritiesInterest));
    }

    // ---------------------------------------------------------------- 債権・現金預金

    [Fact]
    public void 手形の割引_割引料()
    {
        // 600,000 × 4.38% × 73/365 = 5,256
        var r = new Notes().Example();
        Assert.Equal(5_256, Step(r, "割引料"));
        var e = Entry(r, "割り引く");
        Assert.Equal(594_744, Dr(e, CurrentDeposit));
        Assert.Equal(5_256, Dr(e, LossOnNotesDiscount));
    }

    [Fact]
    public void 銀行勘定調整表_両者区分調整法()
    {
        var r = new BankReconciliation().Example();
        Assert.Equal(1_170_000, Step(r, "調整後の残高（会社）"));
        Assert.Equal(1_170_000, Step(r, "調整後の残高（銀行）"));
        Assert.Equal(3, r.Entries.Count); // 未渡小切手 2 つと連絡未通知だけを修正
        Assert.Equal(80_000, Cr(Entry(r, "買掛金の支払"), AccountsPayable));
        Assert.Equal(30_000, Cr(Entry(r, "費用の支払"), OtherPayable));
    }

    [Fact]
    public void 貸倒懸念債権_キャッシュフロー見積法()
    {
        // 2 年後の 1,000,000 を 5% で割り引くと 907,029 → 貸倒見積高 92,971
        var r = new DoubtfulAccounts().Example();
        Assert.Equal(92_971, Step(r, "貸倒見積高"));
    }

    // ---------------------------------------------------------------- 商品・収益認識

    [Fact]
    public void 売上原価_棚卸減耗損と商品評価損()
    {
        var r = new CostOfSalesTopic().Example();
        Assert.Equal(20_000, Step(r, "棚卸減耗損"));
        Assert.Equal(19_000, Step(r, "商品評価損"));
        Assert.Equal(2_919_000, Step(r, "損益計算書の売上原価"));
        Assert.Equal(361_000, Step(r, "貸借対照表の商品"));
    }

    [Fact]
    public void 収益認識_取引価格の配分と契約負債()
    {
        // 360,000 を 300,000 : 100,000 で配分 → 270,000 と 90,000。サービスは 2 年のうち 6 か月（25%）
        var r = new PerformanceObligations().Example();
        Assert.Equal(292_500, Step(r, "当期の収益"));
        Assert.Equal(67_500, Step(r, "決算日の契約負債"));
        var e = Entry(r, "セット販売");
        Assert.Equal(270_000, Cr(e, Sales));
        Assert.Equal(90_000, Cr(e, ContractLiability));
    }

    [Fact]
    public void 変動対価_リベートは返金負債()
    {
        var r = new VariableConsideration().Example();
        var e = Entry(r, "商品を掛けで販売");
        Assert.Equal(450_000, Cr(e, Sales));
        Assert.Equal(50_000, Cr(e, RefundLiability));
    }

    [Fact]
    public void 役務収益と役務原価()
    {
        var r = new ServiceRevenueTopic().Example();
        Assert.Equal(200_000, Step(r, "当期の役務収益"));
        Assert.Equal(80_000, Step(r, "当期の役務原価"));
    }

    [Fact]
    public void 工事契約_原価比例法と工事損失引当金()
    {
        var t = new ConstructionContract();
        Assert.Equal(25_000_000, Step(t.Example(), "当期の工事収益"));
        // 見積総原価が収益を超える: 損失 10,000,000 × (1 − 進捗 20%) = 8,000,000
        var r = t.Compute(t.NewValues().Set("estimate", "110,000,000").Set("cost", "22,000,000"));
        Assert.Equal(8_000_000, Step(r, "工事損失引当金（期末）"));
    }

    // ---------------------------------------------------------------- 固定資産

    [Fact]
    public void 減価償却_定率法_定額法_生産高比例法()
    {
        var t = new DepreciationTopic();
        Assert.Equal(160_000, Step(t.Example(), "当期の減価償却費")); // (1,000,000 − 200,000) × 20%
        Assert.Equal(100_000, Step(t.Compute(t.NewValues().Set("method", "定額法")), "当期の減価償却費"));
        Assert.Equal(180_000, Step(t.Compute(t.NewValues().Set("method", "生産高比例法").Set("accumulated", "0")), "当期の減価償却費"));
        // 期中（10 月）取得の定額法は 6 か月分
        var mid = t.Compute(t.NewValues().Set("method", "定額法").Set("acquired", "2026-10-01").Set("accumulated", "0"));
        Assert.Equal(50_000, Step(mid, "当期の減価償却費"));
    }

    [Fact]
    public void 固定資産の期中売却()
    {
        var r = new AssetDisposal().Example();
        Assert.Equal(80_000, Step(r, "当期の減価償却費（月割）"));
        Assert.Equal(240_000, Step(r, "手放したときの帳簿価額"));
        Assert.Equal(10_000, Step(r, "固定資産売却益"));
    }

    [Fact]
    public void 割賦購入_利息は支払ごとに費用へ()
    {
        var r = new Installment().Example();
        Assert.Equal(40_000, Step(r, "当期の支払利息"));
        Assert.Equal(20_000, Step(r, "決算日の前払利息"));
    }

    [Fact]
    public void 圧縮記帳_直接減額方式()
    {
        var r = new Compression().Example();
        Assert.Equal(2_000_000, Step(r, "圧縮後の取得原価"));
        Assert.Equal(200_000, Step(r, "当期の減価償却費"));
    }

    [Fact]
    public void ソフトウェアの償却_月割()
    {
        Assert.Equal(225_000, Step(new Intangibles().Example(), "当期の償却額"));
    }

    [Fact]
    public void 資本的支出と修繕引当金()
    {
        Assert.Equal(500_000, Step(new CapitalExpenditure().Example(), "修繕費（当期の費用）"));
    }

    [Fact]
    public void 火災_未決算と保険差益()
    {
        var r = new FireInsurance().Example();
        Assert.Equal(3_200_000, Dr(Entry(r, "焼失"), Unsettled));
        Assert.Equal(300_000, Step(r, "保険差益"));
    }

    [Fact]
    public void 減損損失_回収可能価額は使用価値()
    {
        var r = new Impairment().Example();
        Assert.Equal(4_329_477, Step(r, "使用価値"));
        Assert.Equal(1_670_523, Step(r, "減損損失"));
    }

    [Fact]
    public void 資産除去債務_現在価値と利息費用()
    {
        var r = new AssetRetirement().Example();
        Assert.Equal(862_609, Step(r, "資産除去債務（取得時）"));
        Assert.Equal(25_878, Step(r, "1 年目の利息費用"));
        Assert.Equal(2_172_521, Step(r, "1 年目の減価償却費"));
    }

    // ---------------------------------------------------------------- リース・引当金・外貨

    [Fact]
    public void リース_利子抜き法と利子込み法()
    {
        var t = new Lease();
        var net = t.Example();
        var pay = Entry(net, "リース料の支払");
        Assert.Equal(200_000, Dr(pay, LeaseObligation));
        Assert.Equal(40_000, Dr(pay, InterestExpense));
        Assert.Equal(200_000, Step(net, "当期の減価償却費"));
        var gross = t.Compute(t.NewValues().Set("kind", "ファイナンス・リース（利子込み法）"));
        Assert.Equal(1_200_000, Step(gross, "リース資産・リース債務"));
        Assert.Equal(240_000, Step(gross, "当期の減価償却費"));
    }

    [Fact]
    public void 賞与引当金()
    {
        var r = new Provisions().Example();
        Assert.Equal(1_200_000, Step(r, "賞与引当金"));
        var pay = Entry(r, "賞与を支給");
        Assert.Equal(1_200_000, Dr(pay, BonusProvision));
        Assert.Equal(600_000, Dr(pay, Bonus));
    }

    [Fact]
    public void 退職給付費用と数理計算上の差異()
    {
        var r = new RetirementBenefits().Example();
        Assert.Equal(80_000, Step(r, "当期に発生した数理計算上の差異"));
        Assert.Equal(828_000, Step(r, "退職給付費用"));
        Assert.Equal(4_328_000, Step(r, "期末の退職給付引当金"));
        Assert.Equal(Step(r, "期末の退職給付引当金"), Step(r, "確かめ算"));
    }

    [Fact]
    public void 外貨建取引_前払金と決算時の換算と決済()
    {
        var r = new ForeignCurrency().Example();
        Assert.Equal(1_096_000, Dr(Entry(r, "商品を輸入"), Purchases));
        Assert.Equal(16_000, Dr(Entry(r, "決算日のレート"), FxLoss));
        Assert.Equal(8_000, Dr(Entry(r, "買掛金を決済"), FxLoss));
        // 取引と同時に予約すれば、決算でも決済でも差損益は出ない
        var t = new ForeignCurrency();
        var f = t.Compute(t.NewValues().Set("forward", "取引と同時に予約"));
        Assert.DoesNotContain(f.Entries, e => e.Draft.Lines.Any(l => l.AccountCode is FxLoss or FxGain));
    }

    // ---------------------------------------------------------------- 税金・純資産

    [Fact]
    public void 税効果会計_繰延税金資産の増加()
    {
        var r = new DeferredTax().Example();
        Assert.Equal(21_000, Dr(Entry(r, "税効果会計"), DeferredTaxAsset));
        Assert.Equal(27_000, Step(r, "期末の繰延税金資産"));
    }

    [Fact]
    public void 課税所得と法人税等()
    {
        var r = new TaxableIncome().Example();
        Assert.Equal(1_090_000, Step(r, "課税所得"));
        Assert.Equal(327_000, Step(r, "法人税、住民税及び事業税"));
        Assert.Equal(177_000, Step(r, "未払法人税等"));
    }

    [Fact]
    public void 増資_資本金は払込の半分以上()
    {
        var r = new StockIssuance().Example();
        Assert.Equal(30_000_000, Step(r, "資本金"));
        Assert.Equal(30_000_000, Step(r, "資本準備金"));
    }

    [Fact]
    public void 剰余金の配当_利益準備金は10分の1と4分の1の小さいほう()
    {
        var r = new Dividends().Example();
        Assert.Equal(80_000, Step(r, "利益準備金の積立"));
        Assert.Equal(1_080_000, Dr(Entry(r, "剰余金の配当と処分"), RetainedEarnings));
        // 上限に届くとき: 準備金が 2,450,000 なら 50,000 だけ
        var t = new Dividends();
        Assert.Equal(50_000, Step(t.Compute(t.NewValues().Set("legalReserve", "950,000")), "利益準備金の積立"));
    }

    [Fact]
    public void 合併_のれん()
    {
        var r = new Merger().Example();
        Assert.Equal(20_000_000, Step(r, "受け入れた純資産（時価）"));
        Assert.Equal(5_000_000, Step(r, "のれん"));
    }

    [Fact]
    public void 自己株式_処分差益と消却()
    {
        var r = new TreasuryStockTopic().Example();
        Assert.Equal(400_000, Step(r, "処分差額"));
        Assert.Equal(1_500_000, Dr(Entry(r, "消却"), OtherCapitalSurplus));
    }

    [Fact]
    public void 社債_利息法()
    {
        var r = new BondsTopic().Example();
        Assert.Equal(9_700_000, Step(r, "発行価額"));
        Assert.Equal(158_110, Step(r, "1 年目の社債利息"));
        // スケジュールの最後は額面になる
        var table = r.Tables.Single();
        Assert.Equal("10,000,000", table.Rows[^1].Cells[^1]);
    }

    // ---------------------------------------------------------------- 本支店・連結

    [Fact]
    public void 本支店会計_未達整理と合併損益計算書()
    {
        var r = new BranchAccounting().Example();
        Assert.StartsWith("どちらも 1,180,000 円", r.Steps.Single(s => s.Label == "本店勘定と支店勘定").Value, StringComparison.Ordinal);
        Assert.Equal(6_200_000, Step(r, "売上原価"));
        Assert.Equal(1_400_000, Step(r, "当期純利益（本支店合併）"));
        Assert.DoesNotContain(r.Notes, n => n.Contains("一致しません", StringComparison.Ordinal));
        Assert.All(r.Entries, e => Assert.False(e.Postable));
    }

    [Fact]
    public void 連結修正仕訳_取得2年目()
    {
        var r = new Consolidation().Example();
        Assert.Equal(300_000, Step(r, "のれん"));
        var open = Entry(r, "開始仕訳");
        Assert.Equal(1_730_000, Dr(open, "@利益剰余金当期首残高"));
        Assert.Equal(270_000, Dr(open, "@のれん"));
        Assert.Equal(2_000_000, Cr(open, "@非支配株主持分当期首残高"));
        Assert.Equal(240_000, Step(r, "非支配株主に帰属する当期純利益"));
        Assert.Equal(2_160_000, Step(r, "非支配株主持分（期末）"));
        Assert.Equal(40_000, Cr(Entry(r, "期末商品の未実現利益"), "@商品"));
        Assert.Equal(6_000, Dr(Entry(r, "貸倒引当金を修正"), "@貸倒引当金"));
        Assert.All(r.Entries, e => Assert.False(e.Postable));
    }

    [Fact]
    public void 持分法による投資利益()
    {
        var r = new EquityMethod().Example();
        Assert.Equal(140_000, Step(r, "持分法による投資利益"));
    }

    // ---------------------------------------------------------------- 工業簿記

    [Fact]
    public void 材料費_先入先出法と予定価格()
    {
        var t = new MaterialCost();
        var r = t.Example();
        Assert.Equal(311_000, Step(r, "実際の消費額"));
        Assert.Equal(-5_000, Step(r, "材料消費価格差異"));
        Assert.Equal(53_000, Step(r, "月末の材料"));
        Assert.Equal(311_700, Step(t.Compute(t.NewValues().Set("method", "移動平均法")), "実際の消費額"));
        Assert.Equal(312_000, Step(t.Compute(t.NewValues().Set("method", "総平均法")), "実際の消費額"));
    }

    [Fact]
    public void 労務費_予定賃率と賃率差異()
    {
        var r = new LaborCost().Example();
        Assert.Equal(1_300_000, Step(r, "実際の消費額"));
        Assert.Equal(-16_000, Step(r, "賃率差異"));
    }

    [Fact]
    public void 製造間接費_予算差異と操業度差異()
    {
        var r = new OverheadTopic().Example();
        Assert.Equal(1_425_000, Step(r, "予定配賦額"));
        Assert.Equal(-55_000, Step(r, "製造間接費配賦差異"));
        Assert.Equal(-10_000, Step(r, "予算差異"));
        Assert.Equal(-45_000, Step(r, "操業度差異"));
    }

    [Fact]
    public void 部門別計算_直接配賦法と相互配賦法()
    {
        var t = new DepartmentAllocation();
        var d = t.Example();
        Assert.Equal(2_225_000, Step(d, "切削部の製造部門費"));
        Assert.Equal(1_775_000, Step(d, "組立部の製造部門費"));
        var m = t.Compute(t.NewValues().Set("method", "相互配賦法（簡便法）"));
        Assert.Equal(2_220_000, Step(m, "切削部の製造部門費"));
        Assert.Equal(1_780_000, Step(m, "組立部の製造部門費"));
    }

    [Fact]
    public void 個別原価計算_原価計算表()
    {
        var r = new JobOrderCosting().Example();
        Assert.Equal(1_510_000, Step(r, "完成品原価"));
        Assert.Equal(570_000, Step(r, "売上原価"));
        Assert.Equal(460_000, Step(r, "月末仕掛品"));
        Assert.Equal(940_000, Step(r, "月末製品"));
    }

    [Fact]
    public void 総合原価計算_平均法_終点の正常仕損は完成品が負担()
    {
        var t = new ProcessCosting();
        var r = t.Example();
        Assert.Equal(220_000, Step(r, "月末仕掛品原価"));
        Assert.Equal(1_235_000, Step(r, "完成品総合原価"));
        var f = t.Compute(t.NewValues().Set("method", "先入先出法"));
        Assert.Equal(150_000, Step(f, "月末仕掛品の材料費"));
        Assert.Equal(71_053, Step(f, "月末仕掛品の加工費"));
        Assert.Equal(1_233_947, Step(f, "完成品総合原価"));
    }

    [Fact]
    public void 総合原価計算_数量が合わないと知らせる()
    {
        var t = new ProcessCosting();
        Assert.Throws<TopicInputException>(() => t.Compute(t.NewValues().Set("completed", "950")));
    }

    [Fact]
    public void 等級別総合原価計算_積数で配分()
    {
        var r = new GradeCosting().Example();
        var rows = r.Tables.Single().Rows;
        Assert.Equal("750,000", rows[0].Cells[4]);
        Assert.Equal("1,200,000", rows[1].Cells[4]);
        Assert.Equal("450,000", rows[2].Cells[4]);
    }

    [Fact]
    public void 組別総合原価計算_組間接費を配賦()
    {
        var r = new GroupCosting().Example();
        var a = r.Tables.Single().Rows[0].Cells;
        Assert.Equal("720,000", a[1]);
        Assert.Equal("240,000", a[2]);
        Assert.Equal("1,520,000", a[3]);
    }

    [Fact]
    public void 標準原価計算_7つの差異の合計は実際と標準の差()
    {
        var r = new StandardCosting().Example();
        Assert.Equal(-358_000, Step(r, "原価差異の合計"));
        var rows = r.Tables[1].Rows;
        Assert.Equal("不利 56,000", rows[0].Cells[1]);
        Assert.Equal("不利 20,000", rows[1].Cells[1]);
        Assert.Equal("不利 42,000", rows[2].Cells[1]);
        Assert.Equal("不利 60,000", rows[3].Cells[1]);
        Assert.Equal("有利 20,000", rows[4].Cells[1]);
        Assert.Equal("不利 80,000", rows[5].Cells[1]);
        Assert.Equal("不利 120,000", rows[6].Cells[1]);
    }

    [Fact]
    public void 直接原価計算とCVP分析()
    {
        var r = new DirectCosting().Example();
        Assert.Equal(400_000, Step(r, "固定費調整"));
        Assert.Equal(6_000_000, Step(r, "損益分岐点の売上高"));
        Assert.Equal("25%", r.Steps.Single(s => s.Label == "安全余裕率").Value);
    }
}
