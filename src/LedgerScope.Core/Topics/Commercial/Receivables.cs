using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>手形・電子記録債権のいろいろな取引</summary>
public sealed class Notes : Topic
{
    private const string Discount = "割引（銀行で現金化）";
    private const string Endorse = "裏書譲渡（支払に回す）";
    private const string Dishonor = "不渡り";
    private const string Renewal = "更改（期日の延長）";
    private const string ElectronicTransfer = "電子記録債権の譲渡";
    private const string ElectronicDiscount = "電子記録債権の割引";
    private const string NonTrade = "営業外の手形（固定資産の売買）";

    public override string Id => "notes";
    public override string Title => "手形・電子記録債権（割引・裏書・不渡り・更改）";
    public override Grade Grade => Grade.Second;
    public override string Area => "債権・債務";
    public override string Summary => "手形の割引の割引料、不渡りのときの請求額、更改の利息などを計算し、仕訳を作ります。保証債務（1 級）にも対応します。";

    protected override IEnumerable<Input> Define()
    {
        Func<Values, bool> rated = x => x.Choice("event") is Discount or Renewal or ElectronicDiscount;
        return
        [
            Pick("event", "取引", Discount, Discount, Endorse, Dishonor, Renewal, ElectronicTransfer, ElectronicDiscount, NonTrade),
            Date("date", "日付", new(2026, 10, 15)),
            Money("face", "額面（債権の額）", 600_000),
            Pct("rate", "年利率（割引率・延長の利率）", 4.38m) with { Visible = rated },
            Count("days", "日数", 73, "日", "割引: 割引日から満期日まで／更改: 延長する日数") with { Visible = rated },
            Pick("origin", "不渡りになった手形", "持っていた手形", "持っていた手形", "割り引いた・裏書した手形（銀行・相手に支払う）") with { Visible = x => x.Is("event", Dishonor) },
            Money("costs", "請求にかかった費用・延滞利息", 3_000) with { Visible = x => x.Is("event", Dishonor) },
            Pick("interestBy", "更改の利息", "現金で受け取る", "現金で受け取る", "新しい手形の額面に含める") with { Visible = x => x.Is("event", Renewal) },
            Pick("guarantee", "保証債務（1 級）", "計上しない", "計上しない", "計上する") with { Visible = x => x.Choice("event") is Discount or Endorse },
            Pct("guaranteeRate", "保証債務の時価（額面に対する割合）", 1m) with { Visible = x => x.Is("guarantee", "計上する") && x.Choice("event") is Discount or Endorse },
            Pick("ntRole", "営業外の手形の立場", "土地を売って手形を受け取った", "土地を売って手形を受け取った", "備品を買って手形を振り出した") with { Visible = x => x.Is("event", NonTrade) },
            Money("ntBook", "売った資産の帳簿価額", 500_000) with { Visible = x => x.Is("event", NonTrade) && x.Is("ntRole", "土地を売って手形を受け取った") },
        ];
    }

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        long face = v.Money("face");
        Require(face > 0, "額面を入れてください。");
        decimal rate = Ratio(v.Number("rate"));
        int days = v.Count("days");
        long Fee() => Floor(face * rate * days / 365m);
        bool guarantee = v.Is("guarantee", "計上する");
        long gAmount = guarantee ? Floor(face * Ratio(v.Number("guaranteeRate"))) : 0;

        switch (v.Choice("event"))
        {
            case Discount:
            {
                long fee = Fee();
                r.Step("割引料", fee, $"{Y(face)} × {P(v.Number("rate"))} × {days} 日 ÷ 365 日（円未満切り捨て）", true);
                r.Step("入金額", face - fee, "額面 − 割引料");
                r.Entry("割引", date, "受取手形を銀行で割り引く", Dr(CurrentDeposit, face - fee), Dr(LossOnNotesDiscount, fee), Cr(NotesReceivable, face));
                if (guarantee) r.Entry("割引", date, "割引の保証債務を計上", Dr(GuaranteeExpense, gAmount), Cr(GuaranteeObligation, gAmount));
                r.Note("割引料は、満期までの利息を先に差し引かれたもの。簿記では「手形売却損」（営業外費用）にします。");
                break;
            }
            case Endorse:
                r.Entry("裏書", date, "買掛金の支払のため、受取手形を裏書譲渡", Dr(AccountsPayable, face), Cr(NotesReceivable, face));
                if (guarantee) r.Entry("裏書", date, "裏書の保証債務を計上", Dr(GuaranteeExpense, gAmount), Cr(GuaranteeObligation, gAmount));
                r.Note("裏書した手形が満期に決済されたら、保証債務を取り崩します（保証債務 / 保証債務取崩益）。");
                break;
            case Dishonor:
            {
                long costs = v.Money("costs");
                long claim = face + costs;
                r.Step("不渡手形（請求する額）", claim, "額面 + 費用・延滞利息", true);
                if (v.Is("origin", "持っていた手形"))
                    r.Entry("不渡り", date, "持っていた手形が不渡りになった（費用を含めて請求する）", Dr(DishonoredNotes, claim), Cr(NotesReceivable, face), Cr(CurrentDeposit, costs));
                else
                    r.Entry("不渡り", date, "割り引いた（裏書した）手形が不渡りになり、代わりに支払った", Dr(DishonoredNotes, claim), Cr(CurrentDeposit, claim));
                r.Note("回収できなかった分は、貸倒引当金を取り崩すか貸倒損失にします。不渡手形は貸借対照表では「破産更生債権等」などに含めます。");
                break;
            }
            case Renewal:
            {
                long interest = Fee();
                r.Step("延長の利息", interest, $"{Y(face)} × {P(v.Number("rate"))} × {days} 日 ÷ 365 日", true);
                if (v.Is("interestBy", "現金で受け取る"))
                    r.Entry("更改", date, "手形の更改（旧手形と新手形を交換、利息は現金で受け取る）", Dr(NotesReceivable, face), Dr(Cash, interest), Cr(NotesReceivable, face), Cr(InterestIncome, interest));
                else
                    r.Entry("更改", date, "手形の更改（利息を新しい手形の額面に含める）", Dr(NotesReceivable, face + interest), Cr(NotesReceivable, face), Cr(InterestIncome, interest));
                r.Note("受取人の立場の仕訳です。振出人（支払う側）なら、支払手形と支払利息で同じ形の仕訳になります。");
                break;
            }
            case ElectronicTransfer:
                r.Entry("譲渡", date, "買掛金の支払のため、電子記録債権を譲渡記録", Dr(AccountsPayable, face), Cr(ElectronicReceivable, face));
                break;
            case ElectronicDiscount:
            {
                long fee = Fee();
                r.Step("割引料（売却損）", fee, $"{Y(face)} × {P(v.Number("rate"))} × {days} 日 ÷ 365 日", true);
                r.Entry("割引", date, "電子記録債権を銀行で割り引く（譲渡記録）", Dr(CurrentDeposit, face - fee), Dr(LossOnElectronicReceivable, fee), Cr(ElectronicReceivable, face));
                break;
            }
            default:
                if (v.Is("ntRole", "土地を売って手形を受け取った"))
                {
                    long book = v.Money("ntBook");
                    long gain = face - book;
                    r.Step(gain >= 0 ? "固定資産売却益" : "固定資産売却損", Math.Abs(gain), "代金 − 帳簿価額");
                    r.Entry("売却", date, "土地を売り、代金として約束手形を受け取った", Dr(NonTradeNotesReceivable, face), Dr(LossOnSaleOfFixedAssets, Math.Max(0, -gain)), Cr(Land, book), Cr(GainOnSaleOfFixedAssets, Math.Max(0, gain)));
                }
                else r.Entry("購入", date, "備品を買い、代金として約束手形を振り出した", Dr(Equipment, face), Cr(NonTradeNotesPayable, face));
                r.Note("商品の売買以外（固定資産・有価証券など）で受け払いした手形は、「営業外受取手形」「営業外支払手形」で区別します。");
                break;
        }
        return r;
    }
}

/// <summary>銀行勘定調整表（両者区分調整法）</summary>
public sealed class BankReconciliation : Topic
{
    private static readonly string[] Kinds =
    [
        "時間外預入（銀行に加算）",
        "未取立小切手（銀行に加算）",
        "未取付小切手（銀行から減算）",
        "未渡小切手・買掛金の支払（会社に加算）",
        "未渡小切手・費用の支払（会社に加算）",
        "連絡未通知・売掛金の入金（会社に加算）",
        "連絡未通知・手数料などの引落し（会社から減算）",
        "誤記入・入金を少なく記帳（会社に加算）",
        "誤記入・入金を多く記帳（会社から減算）",
    ];

    public override string Id => "bank-reconciliation";
    public override string Title => "銀行勘定調整表";
    public override Grade Grade => Grade.Second;
    public override string Area => "現金・預金";
    public override string Summary => "当座預金の帳簿残高と銀行の残高証明書の差の理由を並べ、両方を正しい残高にそろえます。会社側の修正仕訳も作ります。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        Money("bookBalance", "当座預金の帳簿残高", 1_000_000),
        Money("bankBalance", "銀行の残高証明書の残高", 1_250_000),
        new Input("items", "不一致の原因", InputKind.Text)
        {
            Columns = [new Column("kind", "種類", InputKind.Choice, Kinds), new Column("amount", "金額", InputKind.Money)],
            DefaultRows =
            [
                [Kinds[0], "120,000"],
                [Kinds[3], "80,000"],
                [Kinds[4], "30,000"],
                [Kinds[2], "200,000"],
                [Kinds[5], "60,000"],
            ],
        },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        long book = v.Money("bookBalance"), bank = v.Money("bankBalance");
        var bookRows = new List<ResultRow> { R("当座預金の帳簿残高", Y(book)) };
        var bankRows = new List<ResultRow> { R("銀行の残高証明書", Y(bank)) };
        long bookAdj = 0, bankAdj = 0;
        foreach (var it in v.Rows("items"))
        {
            string kind = it.Text("kind");
            long a = it.Money("amount");
            int k = Array.IndexOf(Kinds, kind);
            Require(k >= 0, $"不一致の原因 {it.No} 行目の種類を選んでください。");
            switch (k)
            {
                case 0: case 1: bankAdj += a; bankRows.Add(R("（加算）" + kind[..kind.IndexOf('（', StringComparison.Ordinal)], Y(a))); break;
                case 2: bankAdj -= a; bankRows.Add(R("（減算）未取付小切手", Y(-a))); break;
                default:
                {
                    bool plus = k is 3 or 4 or 5 or 7;
                    bookAdj += plus ? a : -a;
                    bookRows.Add(R((plus ? "（加算）" : "（減算）") + kind[..kind.IndexOf('（', StringComparison.Ordinal)], Y(plus ? a : -a)));
                    string counter = k switch { 3 => AccountsPayable, 4 => OtherPayable, 5 => AccountsReceivable, 6 => CommissionPaid, _ => AccountsReceivable };
                    string desc = k switch
                    {
                        3 => "未渡小切手（買掛金の支払）を取り消す",
                        4 => "未渡小切手（費用の支払）を取り消し、未払金にする",
                        5 => "売掛金の振込入金の連絡がなかった分を記入",
                        6 => "引落しの連絡がなかった分を記入",
                        7 => "入金を少なく記帳した誤りを直す",
                        _ => "入金を多く記帳した誤りを直す",
                    };
                    r.Adjusting("修正", date, desc, plus ? [Dr(CurrentDeposit, a), Cr(counter, a)] : [Dr(counter, a), Cr(CurrentDeposit, a)]);
                    break;
                }
            }
        }
        bookRows.Add(Total("調整後の残高", Y(book + bookAdj)));
        bankRows.Add(Total("調整後の残高", Y(bank + bankAdj)));
        r.Table("会社の帳簿の側", ["項目", "金額"], bookRows);
        r.Table("銀行の側", ["項目", "金額"], bankRows);
        bool ok = book + bookAdj == bank + bankAdj;
        r.Step("調整後の残高（会社）", book + bookAdj);
        r.Step("調整後の残高（銀行）", bank + bankAdj);
        r.Step("一致するか", ok ? "一致します" : $"{Yen(Math.Abs(book + bookAdj - bank + -bankAdj))} 合いません。原因が足りないか、種類が違います", strong: true);
        r.Note("時間外預入・未取立小切手・未取付小切手は、銀行の処理を待てば解消するので、会社は仕訳しません。会社の誤り・連絡もれ・未渡小切手だけを修正します。");
        return r;
    }
}

/// <summary>貸倒見積高（財務内容評価法・キャッシュ・フロー見積法）</summary>
public sealed class DoubtfulAccounts : Topic
{
    public override string Id => "doubtful-accounts";
    public override string Title => "貸倒懸念債権の見積り（財務内容評価法・CF 見積法）";
    public override Grade Grade => Grade.First;
    public override string Area => "債権・債務";
    public override string Summary => "返済が危ぶまれる債権の貸倒見積高を、担保を引いて率を掛ける方法か、将来の入金を当初の利率で割り引く方法で出します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("method", "方法", "キャッシュ・フロー見積法", "財務内容評価法", "キャッシュ・フロー見積法"),
        Date("date", "決算日", new(2027, 3, 31)),
        Money("claim", "債権の帳簿価額", 1_000_000),
        Money("collateral", "担保・保証で回収できる見込み", 300_000) with { Visible = x => x.Is("method", "財務内容評価法") },
        Pct("ratio", "残りに掛ける貸倒の割合", 50m) with { Visible = x => x.Is("method", "財務内容評価法") },
        Pct("rate", "当初の約定利子率", 5m) with { Visible = x => x.Is("method", "キャッシュ・フロー見積法") },
        Table("flows", "条件を緩めた後の入金の見込み",
            [C("year", "何年後", InputKind.Whole, "年"), C("amount", "入金額")],
            ["1", "0"], ["2", "1,000,000"]) with { Visible = x => x.Is("method", "キャッシュ・フロー見積法") },
        Money("existing", "今ある貸倒引当金（この債権の分）", 0),
        Pick("account", "債権の科目", "長期貸付金", "長期貸付金", "売掛金", "短期貸付金"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long claim = v.Money("claim");
        long estimate;
        if (v.Is("method", "財務内容評価法"))
        {
            long rest = Math.Max(0, claim - v.Money("collateral"));
            estimate = Floor(rest * Ratio(v.Number("ratio")));
            r.Step("担保で回収できない部分", rest, "債権 − 担保・保証");
            r.Step("貸倒見積高", estimate, $"{Y(rest)} × {P(v.Number("ratio"))}", true);
        }
        else
        {
            decimal rate = Ratio(v.Number("rate"));
            var rows = new List<ResultRow>();
            decimal pv = 0;
            foreach (var f in v.Rows("flows"))
            {
                int y = f.Count("year");
                Require(y >= 1 && y <= 50, "何年後は 1〜50 にしてください。");
                decimal factor = 1m / (decimal)Math.Pow((double)(1 + rate), y);
                decimal p = f.Money("amount") * factor;
                pv += p;
                rows.Add(R($"{y} 年後", Y(f.Money("amount")), D(factor, "0.0000"), Y(Round(p))));
            }
            long pvRounded = Round(pv);
            rows.Add(Total("現在価値の合計", "", "", Y(pvRounded)));
            r.Table("将来の入金を当初の利率で割り引く", ["時期", "入金額", "割引率", "現在価値"], rows);
            estimate = claim - pvRounded;
            r.Step("入金の現在価値", pvRounded, $"当初の約定利子率 {P(v.Number("rate"))} で割り引く");
            r.Step("貸倒見積高", estimate, "債権の帳簿価額 − 現在価値", true);
        }
        long diff = estimate - v.Money("existing");
        var date = v.Date("date");
        if (diff > 0) r.Adjusting("決算", date, "貸倒懸念債権に貸倒引当金を設定", Dr(ProvisionForAllowance, diff), Cr(Allowance, diff));
        else if (diff < 0) r.Adjusting("決算", date, "貸倒引当金の戻入", Dr(Allowance, -diff), Cr(ReversalOfAllowance, -diff));
        r.Note("営業上の債権（売掛金など）の繰入は販売費及び一般管理費、貸付金など営業外の債権の繰入は営業外費用に表示します。");
        return r;
    }
}
