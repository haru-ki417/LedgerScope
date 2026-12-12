using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Closing;
using LedgerScope.Core.Journal;
using static LedgerScope.Core.Journal.JournalLine;

namespace LedgerScope.Core.Samples;

/// <summary>
/// 見本の帳簿。会社・取引はすべて架空。毎回同じ中身になるよう、乱数の種を決めて作る。
/// </summary>
public static class SampleBooks
{
    public sealed record Info(string Id, string Title, string Description);

    public static readonly IReadOnlyList<Info> List =
    [
        new("shop", "みどり文具店（決算前）", "商品売買業の 1 年分の取引。決算整理を自分で試せます"),
        new("shop-closed", "みどり文具店（決算まで済み）", "決算整理・決算振替まで記入した状態"),
        new("clinic", "さくら内科クリニック（決算前）", "診療所の 1 年分。医業収益と医業費用の科目"),
    ];

    public static Book Create(string id) => id switch
    {
        "shop" => Shop(false),
        "shop-closed" => Shop(true),
        "clinic" => Clinic(),
        _ => throw new ArgumentException($"見本 {id} はありません。", nameof(id)),
    };

    /// <summary>仕訳の記入日時を、取引の日の夕方にする時計（見本の指紋を毎回同じにするため）</summary>
    private sealed class SampleClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 4, 1, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Post(Book book, SampleClock clock, DateOnly date, string desc, params JournalLine[] lines)
    {
        clock.Now = new DateTimeOffset(date.Year, date.Month, date.Day, 9, 0, 0, TimeSpan.Zero).AddMinutes(book.Entries.Count % 480);
        book.Post(new EntryDraft(date, desc, lines));
    }

    private static long Round(double v, long unit = 100) => (long)Math.Round(v / unit) * unit;

    // ---------------------------------------------------------------- 商品売買業

    private static Book Shop(bool closed)
    {
        var clock = new SampleClock();
        var book = new Book("みどり文具店", AccountPresets.Kind.Commerce, FiscalPeriod.AprilYear(2026), time: clock);
        var rnd = new Random(20260401);
        var d0 = book.Period.Start;

        clock.Now = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        book.Post(new EntryDraft(d0, "前期繰越",
        [
            Dr(WellKnown.Cash, 300_000), Dr(WellKnown.OrdinaryDeposit, 2_000_000), Dr(WellKnown.AccountsReceivable, 1_050_000),
            Dr(WellKnown.Inventory, 900_000), Dr(WellKnown.Equipment, 600_000),
            Cr(WellKnown.AccumulatedDepreciationEquipment, 120_000), Cr(WellKnown.AccountsPayable, 1_250_000),
            Cr(WellKnown.Capital, 3_000_000), Cr(WellKnown.RetainedEarnings, 480_000),
        ], EntryKind.Opening, "繰越"));

        long prevCredit = 1_050_000, prevPayable = 1_250_000;
        foreach (var month in book.Period.Months())
        {
            double season = month.Month is 3 or 4 ? 1.35 : month.Month is 8 ? 0.8 : 1.0; // 新学期の前後は売れる
            var day = (int d) => new DateOnly(month.Year, month.Month, Math.Min(d, DateTime.DaysInMonth(month.Year, month.Month)));

            // 前の月の売掛金を回収、買掛金を支払う
            if (month != d0)
            {
                Post(book, clock, day(10), "売掛金の回収（なかよし商事）", Dr(WellKnown.OrdinaryDeposit, prevCredit), Cr(WellKnown.AccountsReceivable, prevCredit));
                Post(book, clock, day(25), "買掛金の支払（ひかり紙工）", Dr(WellKnown.AccountsPayable, prevPayable), Cr(WellKnown.OrdinaryDeposit, prevPayable));
            }
            else
            {
                Post(book, clock, day(10), "前期の売掛金の回収", Dr(WellKnown.OrdinaryDeposit, 1_050_000), Cr(WellKnown.AccountsReceivable, 1_050_000));
                Post(book, clock, day(25), "前期の買掛金の支払", Dr(WellKnown.AccountsPayable, 1_250_000), Cr(WellKnown.OrdinaryDeposit, 1_250_000));
            }

            long purchase = Round(1_180_000 * season * (0.9 + rnd.NextDouble() * 0.2), 1000);
            long purchaseTax = Money.TaxOn(purchase, 10);
            Post(book, clock, day(5), "商品の仕入（ひかり紙工、掛け）", Dr(WellKnown.Purchases, purchase), Dr(WellKnown.SuspensePaidTax, purchaseTax), Cr(WellKnown.AccountsPayable, purchase + purchaseTax));
            prevPayable = purchase + purchaseTax;

            long creditSale = Round(1_000_000 * season * (0.9 + rnd.NextDouble() * 0.2), 1000);
            long creditTax = Money.TaxOn(creditSale, 10);
            Post(book, clock, day(20), "学校・会社への売上（なかよし商事、掛け）", Dr(WellKnown.AccountsReceivable, creditSale + creditTax), Cr(WellKnown.Sales, creditSale), Cr(WellKnown.SuspenseReceivedTax, creditTax));
            prevCredit = creditSale + creditTax;

            long cashSale = Round(820_000 * season * (0.9 + rnd.NextDouble() * 0.2), 100);
            long cashTax = Money.TaxOn(cashSale, 10);
            Post(book, clock, day(28), "店頭の売上（1 か月分）", Dr(WellKnown.Cash, cashSale + cashTax), Cr(WellKnown.Sales, cashSale), Cr(WellKnown.SuspenseReceivedTax, cashTax));
            Post(book, clock, day(28), "売上金を普通預金へ預け入れ", Dr(WellKnown.OrdinaryDeposit, cashSale + cashTax - 20_000), Cr(WellKnown.Cash, cashSale + cashTax - 20_000));

            Post(book, clock, day(25), "従業員の給料（2 名）", Dr("5100", 350_000), Cr("2060", 38_000), Cr(WellKnown.OrdinaryDeposit, 312_000));
            Post(book, clock, day(10), "源泉所得税・社会保険料の納付", Dr("2060", 38_000), Dr("5110", 32_000), Cr(WellKnown.OrdinaryDeposit, 70_000));
            Post(book, clock, day(27), "店舗の家賃", Dr("5170", 100_000), Cr(WellKnown.OrdinaryDeposit, 100_000));
            long utility = Round(18_000 + (month.Month is 7 or 8 or 1 or 2 ? 9_000 : 0) + rnd.Next(0, 3000), 10);
            Post(book, clock, day(15), "電気・水道代", Dr("5150", utility), Dr(WellKnown.SuspensePaidTax, Money.TaxOn(utility, 10)), Cr(WellKnown.OrdinaryDeposit, utility + Money.TaxOn(utility, 10)));
            Post(book, clock, day(18), "電話・インターネット代", Dr("5140", 9_800), Dr(WellKnown.SuspensePaidTax, 980), Cr(WellKnown.OrdinaryDeposit, 10_780));
            long supplies = Round(6_000 + rnd.Next(0, 6000), 10);
            Post(book, clock, day(12), "店で使う消耗品（現金）", Dr("5160", supplies), Dr(WellKnown.SuspensePaidTax, Money.TaxOn(supplies, 10)), Cr(WellKnown.Cash, supplies + Money.TaxOn(supplies, 10)));

            switch (month.Month)
            {
                case 6:
                    Post(book, clock, day(30), "火災保険料（1 年分、6 月〜翌 5 月）", Dr("5190", 36_000), Cr(WellKnown.OrdinaryDeposit, 36_000));
                    break;
                case 7:
                    Post(book, clock, day(1), "銀行から借り入れ（5 年、年 2.4%）", Dr(WellKnown.OrdinaryDeposit, 1_000_000), Cr(WellKnown.LongTermDebt, 1_000_000));
                    break;
                case 10:
                    Post(book, clock, day(1), "陳列棚・レジの購入", Dr(WellKnown.Equipment, 480_000), Dr(WellKnown.SuspensePaidTax, 48_000), Cr(WellKnown.OtherPayable, 528_000));
                    break;
                case 11:
                    Post(book, clock, day(30), "陳列棚・レジの代金の支払", Dr(WellKnown.OtherPayable, 528_000), Cr(WellKnown.OrdinaryDeposit, 528_000));
                    Post(book, clock, day(28), "法人税等の中間納付", Dr(WellKnown.PrepaidIncomeTax, 60_000), Cr(WellKnown.OrdinaryDeposit, 60_000));
                    break;
                case 12:
                    Post(book, clock, day(31), "借入金の利息（7〜12 月）", Dr(WellKnown.InterestExpense, 12_000), Cr(WellKnown.OrdinaryDeposit, 12_000));
                    break;
                case 2:
                    Post(book, clock, day(27), "現金の実際の額が帳簿より少ない（原因を調べる）", Dr(WellKnown.CashOverShort, 3_000), Cr(WellKnown.Cash, 3_000));
                    break;
            }
        }

        if (closed)
        {
            clock.Now = new DateTimeOffset(2027, 4, 20, 9, 0, 0, TimeSpan.Zero);
            foreach (var d in Adjustments.CostOfSales(book, 950_000)) book.Post(d);
            book.Post(Adjustments.Depreciation(book, WellKnown.Equipment, Closing.Depreciation.StraightLine(600_000, 0, 5, 12), "前からの備品、定額法 5 年"));
            book.Post(Adjustments.Depreciation(book, WellKnown.Equipment, Closing.Depreciation.StraightLine(480_000, 0, 5, 6), "10 月に買った陳列棚、6 か月分"));
            if (Adjustments.Allowance(book, 2m).Draft is { } a) book.Post(a);
            book.Post(Adjustments.Accrual(book, AccrualKind.PrepaidExpense, "5190", 6_000, "翌年 4・5 月分"));
            book.Post(Adjustments.Accrual(book, AccrualKind.AccruedExpense, WellKnown.InterestExpense, 6_000, "1〜3 月分"));
            if (Adjustments.CashOverShort(book) is { } c) book.Post(c);
            if (Adjustments.ConsumptionTax(book) is { } t) book.Post(t);
            if (Adjustments.IncomeTax(book, 30m).Draft is { } tax) book.Post(tax);
            YearEnd.Close(book);
        }
        return book;
    }

    // ---------------------------------------------------------------- 診療所

    private static Book Clinic()
    {
        var clock = new SampleClock();
        var book = new Book("さくら内科クリニック", AccountPresets.Kind.Clinic, FiscalPeriod.AprilYear(2026), time: clock);
        var rnd = new Random(20260402);
        var d0 = book.Period.Start;

        clock.Now = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        book.Post(new EntryDraft(d0, "前期繰越",
        [
            Dr(WellKnown.Cash, 500_000), Dr(WellKnown.OrdinaryDeposit, 8_200_000), Dr(WellKnown.AccountsReceivable, 7_600_000),
            Dr(WellKnown.Inventory, 900_000), Dr(WellKnown.MedicalEquipment, 12_000_000), Dr(WellKnown.Equipment, 1_800_000),
            Cr(WellKnown.AccumulatedDepreciationMedical, 6_000_000), Cr(WellKnown.AccumulatedDepreciationEquipment, 900_000),
            Cr(WellKnown.AccountsPayable, 1_400_000), Cr(WellKnown.LongTermDebt, 9_000_000),
            Cr(WellKnown.Capital, 10_000_000), Cr(WellKnown.RetainedEarnings, 3_700_000),
        ], EntryKind.Opening, "繰越"));

        // 保険診療の請求分（売掛金）は、2 か月後に入金される
        var claims = new Queue<long>([3_700_000, 3_900_000]);
        long prevDrugs = 1_400_000;
        foreach (var month in book.Period.Months())
        {
            var day = (int d) => new DateOnly(month.Year, month.Month, Math.Min(d, DateTime.DaysInMonth(month.Year, month.Month)));
            double season = month.Month is 12 or 1 or 2 ? 1.25 : month.Month is 8 ? 0.85 : 1.0; // 冬はかぜ・インフルエンザで増える
            long visits = (long)(1_250 * season * (0.94 + rnd.NextDouble() * 0.12));
            long claim = Round(visits * 4_300 * 0.75, 1000); // 保険者に請求する分（おおむね 7 割）
            long window = Round(visits * 4_300 * 0.25, 1000); // 窓口で受け取る自己負担

            Post(book, clock, day(10), $"前々月分の診療報酬の入金（社保・国保）", Dr(WellKnown.OrdinaryDeposit, claims.Peek()), Cr(WellKnown.AccountsReceivable, claims.Dequeue()));
            Post(book, clock, day(28), $"外来の診療報酬の請求（{month.Month} 月分、延べ {visits:#,0} 人）", Dr(WellKnown.AccountsReceivable, claim), Cr(WellKnown.OutpatientRevenue, claim));
            claims.Enqueue(claim);
            Post(book, clock, day(28), $"窓口の自己負担（{month.Month} 月分）", Dr(WellKnown.Cash, window), Cr(WellKnown.OutpatientRevenue, window));
            Post(book, clock, day(28), "窓口の現金を普通預金へ", Dr(WellKnown.OrdinaryDeposit, window), Cr(WellKnown.Cash, window));
            if (month.Month is 10 or 11 or 12)
            {
                long vaccine = Round(380_000 + rnd.Next(0, 80_000), 1000);
                Post(book, clock, day(30), "インフルエンザ予防接種（自費）", Dr(WellKnown.Cash, vaccine), Cr("4030", vaccine));
                Post(book, clock, day(30), "予防接種の代金を普通預金へ", Dr(WellKnown.OrdinaryDeposit, vaccine), Cr(WellKnown.Cash, vaccine));
            }
            if (month.Month == 6) Post(book, clock, day(15), "健康診断（企業から受託）", Dr(WellKnown.OrdinaryDeposit, 650_000), Cr("4030", 650_000));

            long drugs = Round(claim * 0.18 * (0.95 + rnd.NextDouble() * 0.1), 1000);
            Post(book, clock, day(5), "医薬品の購入（掛け）", Dr(WellKnown.Purchases, drugs), Cr(WellKnown.AccountsPayable, drugs));
            Post(book, clock, day(25), "医薬品の代金の支払（前月分）", Dr(WellKnown.AccountsPayable, prevDrugs), Cr(WellKnown.OrdinaryDeposit, prevDrugs));
            prevDrugs = drugs;
            long materials = Round(110_000 + rnd.Next(0, 30_000), 1000);
            Post(book, clock, day(8), "診療材料の購入", Dr("5020", materials), Cr(WellKnown.OrdinaryDeposit, materials));
            long lab = Round(visits * 230, 1000);
            Post(book, clock, day(20), "検査会社への委託料", Dr("5030", lab), Cr(WellKnown.OrdinaryDeposit, lab));
            Post(book, clock, day(25), "職員の給料（看護師・事務・パート）", Dr("5100", 2_150_000), Cr("2060", 240_000), Cr(WellKnown.OrdinaryDeposit, 1_910_000));
            Post(book, clock, day(10), "源泉所得税・社会保険料の納付", Dr("2060", 240_000), Dr("5110", 310_000), Cr(WellKnown.OrdinaryDeposit, 550_000));
            Post(book, clock, day(27), "診療所の家賃", Dr("5170", 480_000), Cr(WellKnown.OrdinaryDeposit, 480_000));
            Post(book, clock, day(27), "電子カルテ・医療機器の保守料", Dr("5040", 88_000), Cr(WellKnown.OrdinaryDeposit, 88_000));
            long utility = Round(62_000 + (month.Month is 7 or 8 or 1 or 2 ? 22_000 : 0) + rnd.Next(0, 6000), 10);
            Post(book, clock, day(15), "電気・水道代", Dr("5150", utility), Cr(WellKnown.OrdinaryDeposit, utility));
            Post(book, clock, day(30), "借入金の返済（元金）", Dr(WellKnown.LongTermDebt, 150_000), Dr(WellKnown.InterestExpense, Round(9_000_000 * 0.015 / 12, 1)), Cr(WellKnown.OrdinaryDeposit, 150_000 + Round(9_000_000 * 0.015 / 12, 1)));
            if (month.Month == 6)
            {
                Post(book, clock, day(1), "超音波診断装置の購入（6 年、定率法）", Dr(WellKnown.MedicalEquipment, 4_800_000), Cr(WellKnown.OtherPayable, 4_800_000));
                Post(book, clock, day(30), "超音波診断装置の代金の支払", Dr(WellKnown.OtherPayable, 4_800_000), Cr(WellKnown.OrdinaryDeposit, 4_800_000));
            }
            if (month.Month == 9) Post(book, clock, day(20), "学会・研修の参加費", Dr("5050", 120_000), Cr(WellKnown.OrdinaryDeposit, 120_000));
            if (month.Month == 11) Post(book, clock, day(20), "審査で減額された分（査定減）", Dr("4050", 46_000), Cr(WellKnown.AccountsReceivable, 46_000));
        }
        return book;
    }
}
