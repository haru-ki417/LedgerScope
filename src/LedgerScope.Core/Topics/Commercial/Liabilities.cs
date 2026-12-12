using static LedgerScope.Core.Accounts.WellKnown;

namespace LedgerScope.Core.Topics.Commercial;

/// <summary>リース取引（ファイナンス・リースの利子込み法・利子抜き法、オペレーティング・リース）</summary>
public sealed class Lease : Topic
{
    private const string Gross = "ファイナンス・リース（利子込み法）";
    private const string Net = "ファイナンス・リース（利子抜き法）";
    private const string Operating = "オペレーティング・リース";

    public override string Id => "lease";
    public override string Title => "リース取引";
    public override Grade Grade => Grade.Second;
    public override string Area => "リース";
    public override string Summary => "ファイナンス・リースはリース資産とリース債務を計上して減価償却し、オペレーティング・リースは支払リース料にします。期中に始めたときの見越しにも対応します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("kind", "種類", Net, Gross, Net, Operating),
        Date("start", "リースを始めた日", new(2026, 4, 1)),
        Count("years", "リース期間", 5, "年"),
        Money("annual", "1 年分のリース料（1 年ごとに後払い）", 240_000),
        Money("cashPrice", "見積現金購入価額", 1_000_000) with { Visible = x => x.Is("kind", Net) },
        Date("closing", "決算日", new(2027, 3, 31)),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        string kind = v.Choice("kind");
        var start = v.Date("start");
        var closing = v.Date("closing");
        int years = Math.Max(1, v.Count("years"));
        long annual = v.Money("annual");
        long total = annual * years;
        var firstPay = start.AddYears(1).AddDays(-1);
        int months = Math.Min(12, Months(start, closing));
        bool paidThisYear = firstPay <= closing;
        r.Step("リース料の総額", total, $"{Y(annual)} × {years} 年");

        if (kind == Operating)
        {
            r.Note("オペレーティング・リースは、ふつうの賃借と同じに扱います（資産・負債を計上しない）。");
            if (paidThisYear) r.Entry("支払", firstPay, "リース料の支払", Dr(LeaseExpense, annual), Cr(CurrentDeposit, annual));
            else
            {
                long accrued = Floor(annual * months / 12m);
                r.Step("未払リース料（見越し）", accrued, $"{Y(annual)} × {months}/12", true);
                r.Adjusting("決算", closing, "まだ払っていないリース料を見越す", Dr(LeaseExpense, accrued), Cr(AccruedExpenses, accrued));
            }
            return r;
        }

        bool gross = kind == Gross;
        long assetAmount = gross ? total : v.Money("cashPrice");
        Require(assetAmount > 0 && assetAmount <= total, "見積現金購入価額を、リース料の総額以下で入れてください。");
        long interest = total - assetAmount;
        long interestPerYear = interest / years;
        long principalPerYear = annual - interestPerYear;
        r.Step("リース資産・リース債務", assetAmount, gross ? "リース料の総額（利子を含める）" : "見積現金購入価額（利子を除く）", true);
        if (!gross) r.Step("利息の総額", interest, "リース料の総額 − 見積現金購入価額。期間で均等に配分（定額法）");
        r.Entry("リース開始", start, "リース資産とリース債務を計上", Dr(LeaseAssets, assetAmount), Cr(LeaseObligation, assetAmount));

        long dep = Floor((decimal)assetAmount / years * months / 12m);
        if (paidThisYear)
        {
            r.Entry("リース料の支払", firstPay, "リース料の支払（1 回目）", Dr(LeaseObligation, gross ? annual : principalPerYear), Dr(InterestExpense, gross ? 0 : interestPerYear), Cr(CurrentDeposit, annual));
        }
        else if (!gross)
        {
            long accrued = Floor(interestPerYear * months / 12m);
            r.Step("未払利息（見越し）", accrued, $"1 年分の利息 {Y(interestPerYear)} × {months}/12");
            r.Adjusting("決算", closing, "リース債務の利息を見越す", Dr(InterestExpense, accrued), Cr(AccruedExpenses, accrued));
        }
        r.Step("当期の減価償却費", dep, $"{Y(assetAmount)} ÷ リース期間 {years} 年{(months < 12 ? $" × {months}/12" : "")}（残存価額 0）", true);
        r.Adjusting("決算", closing, "リース資産の減価償却（リース期間・残存価額 0）", Dr(Depreciation, dep), Cr(AccumulatedDepreciationLease, dep));
        r.Table("返済の予定", ["年", "支払額", "うち利息", "うち元本", "期末のリース債務"],
            Enumerable.Range(1, years).Select(y =>
            {
                long i = gross ? 0 : interestPerYear;
                long p = gross ? annual : principalPerYear;
                long bal = y == years ? 0 : assetAmount - p * y;
                return R($"{y} 年目", Y(annual), Y(i), Y(p), Y(bal));
            }));
        r.Note("所有権が移るリースでは、耐用年数で減価償却します（リース期間ではなく）。");
        return r;
    }
}

/// <summary>引当金（賞与・商品保証・修繕・退職給付）</summary>
public sealed class Provisions : Topic
{
    private const string BonusK = "賞与引当金";
    private const string WarrantyK = "商品保証引当金";
    private const string RepairK = "修繕引当金";
    private const string RetirementK = "退職給付引当金";

    public override string Id => "provisions";
    public override string Title => "引当金（賞与・商品保証・修繕・退職給付）";
    public override Grade Grade => Grade.Second;
    public override string Area => "引当金";
    public override string Summary => "決算で、次の期に払う見込みの費用のうち当期の分を引当金にし、実際に払ったときに取り崩します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("kind", "引当金", BonusK, BonusK, WarrantyK, RepairK, RetirementK),
        Date("date", "決算日", new(2027, 3, 31)),
        Money("expected", "次の賞与の支給見込額", 1_800_000) with { Visible = x => x.Is("kind", BonusK) },
        Count("periodMonths", "賞与の対象の月数", 6, "か月") with { Visible = x => x.Is("kind", BonusK) },
        Count("elapsed", "決算日までに経過した月数", 4, "か月") with { Visible = x => x.Is("kind", BonusK) },
        Money("sales", "保証つきで売った額（当期）", 10_000_000) with { Visible = x => x.Is("kind", WarrantyK) },
        Pct("rate", "保証にかかる見込みの割合", 2m) with { Visible = x => x.Is("kind", WarrantyK) },
        Pick("method", "前期の残りの扱い", "差額補充法", "差額補充法", "洗替法") with { Visible = x => x.Is("kind", WarrantyK) },
        Money("amount", "当期の繰入額", 400_000) with { Visible = x => x.Choice("kind") is RepairK or RetirementK },
        Money("balance", "決算前の引当金の残高", 150_000) with { Visible = x => !x.Is("kind", BonusK) },
        Date("useDate", "実際に払った日（次の期）", new(2027, 6, 10)),
        Money("used", "実際に払った額", 1_800_000),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        var date = v.Date("date");
        var useDate = v.Date("useDate");
        long used = v.Money("used");
        string kind = v.Choice("kind");
        switch (kind)
        {
            case BonusK:
            {
                int months = v.Count("periodMonths"), elapsed = v.Count("elapsed");
                Require(months > 0 && elapsed >= 0 && elapsed <= months, "経過した月数は 0〜対象の月数にしてください。");
                long amount = Floor(v.Money("expected") * (decimal)elapsed / months);
                r.Step("賞与引当金", amount, $"{Y(v.Money("expected"))} × {elapsed}/{months} か月", true);
                r.Adjusting("決算", date, "当期に対応する賞与を引当金にする", Dr(BonusProvisionExpense, amount), Cr(BonusProvision, amount));
                r.Entry("支給", useDate, "賞与を支給（引当金を取り崩し、残りは当期の賞与）", Dr(BonusProvision, Math.Min(amount, used)), Dr(Bonus, Math.Max(0, used - amount)), Cr(OrdinaryDeposit, used));
                break;
            }
            case WarrantyK:
            {
                long target = Floor(v.Money("sales") * Ratio(v.Number("rate")));
                long balance = v.Money("balance");
                r.Step("設定する額", target, $"{Y(v.Money("sales"))} × {P(v.Number("rate"))}", true);
                if (v.Is("method", "洗替法"))
                {
                    r.Adjusting("決算", date, "前期の残りを戻し入れる（洗替法）", Dr(WarrantyProvision, balance), Cr(WarrantyReversal, balance));
                    r.Adjusting("決算", date, "商品保証引当金を設定", Dr(WarrantyExpense, target), Cr(WarrantyProvision, target));
                }
                else
                {
                    long diff = target - balance;
                    r.Step("繰入額（差額補充法）", diff, "設定する額 − 残高");
                    if (diff > 0) r.Adjusting("決算", date, "商品保証引当金を繰り入れる（差額補充法）", Dr(WarrantyExpense, diff), Cr(WarrantyProvision, diff));
                    else if (diff < 0) r.Adjusting("決算", date, "商品保証引当金を戻し入れる", Dr(WarrantyProvision, -diff), Cr(WarrantyReversal, -diff));
                }
                r.Entry("修理", useDate, "保証の修理をした（引当金を取り崩す）", Dr(WarrantyProvision, Math.Min(target, used)), Dr(WarrantyExpense, Math.Max(0, used - target)), Cr(Cash, used));
                break;
            }
            default:
            {
                bool repair = kind == RepairK;
                long amount = v.Money("amount");
                long after = v.Money("balance") + amount;
                r.Step("繰入後の引当金", after, "残高 + 繰入額", true);
                r.Adjusting("決算", date, $"{kind}を繰り入れる", Dr(repair ? RepairProvisionExpense : RetirementBenefitExpense, amount), Cr(repair ? RepairProvision : RetirementBenefit, amount));
                r.Entry(repair ? "修繕" : "退職金の支払", useDate, repair ? "修繕をした（引当金を取り崩す）" : "退職金を支払った（引当金を取り崩す）",
                    Dr(repair ? RepairProvision : RetirementBenefit, Math.Min(after, used)), Dr(repair ? Repairs : RetirementBenefitExpense, Math.Max(0, used - after)), Cr(OrdinaryDeposit, used));
                if (repair) r.Note("修繕のうち、資産の価値を高める部分（資本的支出）は引当金を使わず資産に足します（「改良と修繕」の論点）。");
                break;
            }
        }
        return r;
    }
}

/// <summary>退職給付会計（退職給付費用・数理計算上の差異）</summary>
public sealed class RetirementBenefits : Topic
{
    public override string Id => "retirement-benefits";
    public override string Title => "退職給付会計（勤務費用・利息費用・期待運用収益・数理差異）";
    public override Grade Grade => Grade.First;
    public override string Area => "引当金";
    public override string Summary => "退職給付債務と年金資産の動きから退職給付費用を出し、見込みと実際の差（数理計算上の差異）を年数で費用にしていきます。";

    protected override IEnumerable<Input> Define() =>
    [
        Date("date", "決算日", new(2027, 3, 31)),
        Money("pbo", "期首の退職給付債務", 10_000_000),
        Money("assets", "期首の年金資産", 6_000_000),
        Money("service", "勤務費用", 800_000),
        Pct("discount", "割引率", 2m),
        Pct("expected", "長期期待運用収益率", 3m),
        Money("contribution", "年金の掛金（会社が拠出）", 500_000),
        Money("pension", "年金資産から払われた退職給付", 300_000),
        Money("lumpSum", "会社が直接払った退職一時金", 0),
        Money("pboActual", "期末の退職給付債務（実際）", 10_750_000),
        Money("assetsActual", "期末の年金資産（実際）", 6_350_000),
        Money("unrecognized", "期首の未認識数理計算上の差異（不利な差異はプラス）", 0),
        Count("years", "数理差異の費用処理年数（発生した年から）", 10, "年"),
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        long pbo = v.Money("pbo"), assets = v.Money("assets");
        long service = v.Money("service");
        long interest = Floor(pbo * Ratio(v.Number("discount")));
        long expected = Floor(assets * Ratio(v.Number("expected")));
        long contribution = v.Money("contribution"), pension = v.Money("pension"), lump = v.Money("lumpSum");
        long pboExpected = pbo + service + interest - pension - lump;
        long assetsExpected = assets + expected + contribution - pension;
        long pboDiff = v.Money("pboActual") - pboExpected; // 債務が見込みより多い = 不利
        long assetDiff = assetsExpected - v.Money("assetsActual"); // 資産が見込みより少ない = 不利
        long newDiff = pboDiff + assetDiff;
        int years = Math.Max(1, v.Count("years"));
        long amort = Floor((decimal)newDiff / years);
        long prior = v.Money("unrecognized");
        long priorAmort = Floor((decimal)prior / years);
        long cost = service + interest - expected + amort + priorAmort;

        r.Table("退職給付債務と年金資産", ["項目", "退職給付債務", "年金資産"],
        [
            R("期首", Y(pbo), Y(assets)),
            R("勤務費用", Y(service), ""),
            R("利息費用", Y(interest), ""),
            R("期待運用収益", "", Y(expected)),
            R("掛金の拠出", "", Y(contribution)),
            R("年金からの支給", Y(-pension), Y(-pension)),
            R("退職一時金", Y(-lump), ""),
            Total("期末の見込み", Y(pboExpected), Y(assetsExpected)),
            R("期末の実際", Y(v.Money("pboActual")), Y(v.Money("assetsActual"))),
            Total("差異（不利はプラス）", Y(pboDiff), Y(assetDiff)),
        ]);
        r.Step("利息費用", interest, $"期首の債務 × 割引率 {P(v.Number("discount"))}");
        r.Step("期待運用収益", expected, $"期首の年金資産 × {P(v.Number("expected"))}");
        r.Step("当期に発生した数理計算上の差異", newDiff, newDiff >= 0 ? "不利な差異（費用を増やす）" : "有利な差異（費用を減らす）");
        r.Step("数理差異の費用処理額", amort + priorAmort, $"{Y(newDiff)} ÷ {years} 年{(prior != 0 ? $" + 期首分 {Y(prior)} ÷ {years} 年" : "")}");
        r.Step("退職給付費用", cost, "勤務費用 + 利息費用 − 期待運用収益 + 数理差異の費用処理額", true);
        long liabilityStart = pbo - assets - prior;
        long liabilityEnd = liabilityStart + cost - contribution - lump;
        r.Step("期末の退職給付引当金", liabilityEnd, "期首の引当金 + 退職給付費用 − 掛金 − 一時金");
        r.Step("確かめ算", v.Money("pboActual") - v.Money("assetsActual") - (prior - priorAmort + newDiff - amort), "期末の債務 − 年金資産 − 未認識の差異（上と同じになる）");
        var date = v.Date("date");
        if (contribution > 0) r.Entry("掛金", date, "年金の掛金を拠出", Dr(RetirementBenefit, contribution), Cr(OrdinaryDeposit, contribution));
        if (lump > 0) r.Entry("一時金", date, "退職一時金を支払った", Dr(RetirementBenefit, lump), Cr(OrdinaryDeposit, lump));
        r.Adjusting("決算", date, "退職給付費用を計上", Dr(RetirementBenefitExpense, cost), Cr(RetirementBenefit, cost));
        r.Note("年金からの支給は、債務と年金資産が同じ額だけ減るので、会社の仕訳はありません。連結では未認識の差異を「退職給付に係る調整累計額」（その他の包括利益）に入れます。");
        return r;
    }
}

/// <summary>外貨建取引（取引時・決算時・決済時の換算、為替予約）</summary>
public sealed class ForeignCurrency : Topic
{
    private const string Import = "輸入（仕入・買掛金）";
    private const string Export = "輸出（売上・売掛金）";

    public override string Id => "foreign-currency";
    public override string Title => "外貨建取引（換算・為替差損益・為替予約）";
    public override Grade Grade => Grade.Second;
    public override string Area => "外貨";
    public override string Summary => "取引の日・決算の日・決済の日のレートで換算し、為替差損益を出します。前払金・前受金と為替予約（振当処理）にも対応します。";

    protected override IEnumerable<Input> Define() =>
    [
        Pick("role", "取引", Import, Import, Export),
        Num("amount", "取引の額", 10_000, "ドル"),
        Num("advance", "前払金・前受金", 2_000, "ドル"),
        Date("advanceDate", "前払・前受の日", new(2027, 2, 1)),
        Num("advanceRate", "前払・前受の日のレート", 108, "円/ドル"),
        Date("date", "取引の日", new(2027, 3, 1)),
        Num("rate", "取引の日のレート", 110, "円/ドル"),
        Date("closing", "決算日", new(2027, 3, 31)),
        Num("closingRate", "決算日のレート", 112, "円/ドル"),
        Date("settle", "決済の日", new(2027, 4, 30)),
        Num("settleRate", "決済の日のレート", 113, "円/ドル"),
        Pick("forward", "為替予約（振当処理）", "しない", "しない", "取引と同時に予約", "取引の後に予約"),
        Num("forwardRate", "予約レート", 111, "円/ドル") with { Visible = x => !x.Is("forward", "しない") },
        Date("forwardDate", "予約した日", new(2027, 3, 15)) with { Visible = x => x.Is("forward", "取引の後に予約") },
    ];

    public override TopicResult Compute(Values v)
    {
        var r = new TopicResult();
        bool import = v.Is("role", Import);
        decimal amount = v.Number("amount"), adv = v.Number("advance");
        Require(amount > 0 && adv >= 0 && adv <= amount, "前払金・前受金は取引の額以下にしてください。");
        decimal rest = amount - adv;
        string advCode = import ? AdvancePaid : AdvanceReceived;
        string trade = import ? AccountsPayable : AccountsReceivable;
        string pl = import ? Purchases : Sales;
        long advYen = Round(adv * v.Number("advanceRate"));
        string forward = v.Choice("forward");
        decimal tradeRate = forward == "取引と同時に予約" ? v.Number("forwardRate") : v.Number("rate");
        long restYen = Round(rest * tradeRate);

        void Fx(string when, DateOnly date, string desc, long diff)
        {
            // diff: 円での債権・債務の増加額（買掛金が増えれば差損、売掛金が増えれば差益）
            if (diff == 0) return;
            long a = Math.Abs(diff);
            var lines = import
                ? (diff > 0 ? new[] { Dr(FxLoss, a), Cr(trade, a) } : [Dr(trade, a), Cr(FxGain, a)])
                : (diff > 0 ? new[] { Dr(trade, a), Cr(FxGain, a) } : [Dr(FxLoss, a), Cr(trade, a)]);
            if (when == "決算") r.Adjusting(when, date, desc, lines);
            else r.Entry(when, date, desc, lines);
        }

        if (adv > 0)
        {
            r.Entry("前払・前受", v.Date("advanceDate"), import ? "手付金を前払い" : "手付金を前受け",
                import ? [Dr(advCode, advYen), Cr(CurrentDeposit, advYen)] : [Dr(CurrentDeposit, advYen), Cr(advCode, advYen)]);
        }
        r.Step("前払金・前受金（その日のレートのまま）", advYen, $"{D(adv)} ドル × {D(v.Number("advanceRate"))} 円");
        r.Step(import ? "買掛金（残り）" : "売掛金（残り）", restYen, $"{D(rest)} ドル × {D(tradeRate)} 円{(forward == "取引と同時に予約" ? "（予約レート）" : "")}");
        r.Step(import ? "仕入" : "売上", advYen + restYen, "前払・前受の分 + 残りの分", true);
        r.Entry("取引", v.Date("date"), import ? "商品を輸入（掛け）" : "商品を輸出（掛け）",
            import ? [Dr(pl, advYen + restYen), Cr(advCode, advYen), Cr(trade, restYen)] : [Dr(advCode, advYen), Dr(trade, restYen), Cr(pl, advYen + restYen)]);

        long book = restYen;
        if (forward == "取引の後に予約")
        {
            long fwd = Round(rest * v.Number("forwardRate"));
            r.Step("予約したときの換算替え", fwd - book, $"{D(rest)} ドル × (予約レート {D(v.Number("forwardRate"))} − 取引の日 {D(tradeRate)})");
            Fx("予約", v.Date("forwardDate"), "為替予約をして、予約レートに換算替え", fwd - book);
            book = fwd;
        }

        var closing = v.Date("closing");
        var settle = v.Date("settle");
        if (forward == "しない" && settle > closing)
        {
            long atClosing = Round(rest * v.Number("closingRate"));
            r.Step("決算日の換算替え", atClosing - book, $"{D(rest)} ドル × (決算日 {D(v.Number("closingRate"))} − 帳簿のレート)。前払金・前受金は換算替えしない");
            Fx("決算", closing, $"{(import ? "買掛金" : "売掛金")}を決算日のレートに換算替え", atClosing - book);
            book = atClosing;
        }
        long settled = forward == "しない" ? Round(rest * v.Number("settleRate")) : book;
        long fx = settled - book;
        r.Step("決済の為替差損益", import ? -fx : fx, forward == "しない" ? $"{D(rest)} ドル × 決済の日 {D(v.Number("settleRate"))} − 帳簿の額" : "予約レートで決まっているので出ない");
        r.Entry("決済", settle, import ? "買掛金を決済" : "売掛金を決済",
            import ? [Dr(trade, book), Dr(FxLoss, Math.Max(0, fx)), Cr(CurrentDeposit, settled), Cr(FxGain, Math.Max(0, -fx))]
                   : [Dr(CurrentDeposit, settled), Dr(FxLoss, Math.Max(0, -fx)), Cr(trade, book), Cr(FxGain, Math.Max(0, fx))]);
        r.Note("決算で換算替えするのは貨幣項目（外貨の現金・預金、売掛金・買掛金など）だけです。前払金・前受金・商品などは取引の日のレートのままにします。");
        return r;
    }
}
