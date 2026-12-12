using LedgerScope.Core.Accounts;
using LedgerScope.Core.Books;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;
using static LedgerScope.Core.Journal.JournalLine;

namespace LedgerScope.Core.Closing;

/// <summary>経過勘定の 4 つの型</summary>
public enum AccrualKind
{
    /// <summary>費用の繰延（前払費用）: 払った費用のうち、次の期の分</summary>
    PrepaidExpense,
    /// <summary>費用の見越（未払費用）: この期の費用だが、まだ払っていない分</summary>
    AccruedExpense,
    /// <summary>収益の繰延（前受収益）: 受け取った収益のうち、次の期の分</summary>
    UnearnedRevenue,
    /// <summary>収益の見越（未収収益）: この期の収益だが、まだ受け取っていない分</summary>
    AccruedRevenue,
}

/// <summary>
/// 決算整理仕訳を作る。どれも「作るだけ」で、記入は画面で中身を確かめてから行う。
/// 決算日の日付で、種類は「決算整理」になる。
/// </summary>
public static class Adjustments
{
    public const string SourceName = "決算整理";

    private static EntryDraft Draft(Book book, string description, params JournalLine[] lines) =>
        new(book.Period.End, description, lines, EntryKind.Adjusting, SourceName);

    /// <summary>
    /// 売上原価の計算（仕入勘定で計算する方法）。
    /// 期首の在庫を仕入に足し（仕入 / 繰越商品）、期末の在庫を仕入から引く（繰越商品 / 仕入）。「しいくり・くりしい」。
    /// </summary>
    public static IReadOnlyList<EntryDraft> CostOfSales(Book book, long endingInventory)
    {
        if (endingInventory < 0) throw new ArgumentOutOfRangeException(nameof(endingInventory), "期末の在庫は 0 円以上です。");
        long beginning = Balances.Of(book, WellKnown.Inventory, Stage.BeforeAdjustment);
        string inv = book.Accounts.Get(WellKnown.Inventory).Name;
        string pur = book.Accounts.Get(WellKnown.Purchases).Name;
        var list = new List<EntryDraft>();
        if (beginning > 0) list.Add(Draft(book, $"期首の{inv}を{pur}へ振り替える", Dr(WellKnown.Purchases, beginning), Cr(WellKnown.Inventory, beginning)));
        if (endingInventory > 0) list.Add(Draft(book, $"期末の{inv}を{pur}から差し引く", Dr(WellKnown.Inventory, endingInventory), Cr(WellKnown.Purchases, endingInventory)));
        return list;
    }

    /// <summary>減価償却（間接法: 減価償却費 / 減価償却累計額）</summary>
    public static EntryDraft Depreciation(Book book, string assetCode, long amount, string? note = null)
    {
        var asset = book.Accounts.Get(assetCode);
        var accumulated = book.Accounts.FirstOrDefault(a => a.IsContra && a.ContraOf == assetCode)
            ?? throw new InvalidOperationException($"「{asset.Name}」の減価償却累計額の科目がありません。");
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "減価償却費は 1 円以上です。");
        return Draft(book, $"{asset.Name}の減価償却" + (note is null ? "" : $"（{note}）"), Dr(WellKnown.Depreciation, amount), Cr(accumulated.Code, amount));
    }

    /// <summary>
    /// 貸倒引当金（差額補充法）。売上債権の期末残高 × 設定率 を目標にし、今の残高との差だけを繰り入れる。
    /// 今の残高のほうが多ければ、多い分を戻し入れる。
    /// </summary>
    public static (EntryDraft? Draft, long Base, long Target, long Current) Allowance(Book book, decimal ratePercent)
    {
        if (ratePercent < 0 || ratePercent > 100) throw new ArgumentOutOfRangeException(nameof(ratePercent), "設定率は 0〜100% です。");
        var totals = Balances.Collect(book, Stage.BeforeAdjustment);
        long receivables = book.Accounts.Where(a => WellKnown.TradeReceivables.Contains(a.Code) || a.Code == "1130")
            .Sum(a => totals.GetValueOrDefault(a.Code).BalanceFor(a));
        long target = (long)Math.Floor(receivables * ratePercent / 100m);
        long current = totals.GetValueOrDefault(WellKnown.Allowance).BalanceFor(book.Accounts.Get(WellKnown.Allowance));
        long diff = target - current;
        EntryDraft? d = diff switch
        {
            > 0 => Draft(book, $"貸倒引当金の繰入（売上債権 {Money.Num(receivables)} 円の {ratePercent:0.##}%、差額補充法）", Dr(WellKnown.ProvisionForAllowance, diff), Cr(WellKnown.Allowance, diff)),
            < 0 => Draft(book, $"貸倒引当金の戻入（目標 {Money.Num(target)} 円を超える分）", Dr(WellKnown.Allowance, -diff), Cr(WellKnown.ReversalOfAllowance, -diff)),
            _ => null,
        };
        return (d, receivables, target, current);
    }

    /// <summary>経過勘定（前払費用・未払費用・前受収益・未収収益）</summary>
    public static EntryDraft Accrual(Book book, AccrualKind kind, string accountCode, long amount, string? note = null)
    {
        var acc = book.Accounts.Get(accountCode);
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "金額は 1 円以上です。");
        bool expense = kind is AccrualKind.PrepaidExpense or AccrualKind.AccruedExpense;
        if (expense && acc.Category != AccountCategory.Expense) throw new ArgumentException("費用の科目を選んでください。", nameof(accountCode));
        if (!expense && acc.Category != AccountCategory.Revenue) throw new ArgumentException("収益の科目を選んでください。", nameof(accountCode));
        string suffix = note is null ? "" : $"（{note}）";
        return kind switch
        {
            AccrualKind.PrepaidExpense => Draft(book, $"{acc.Name}の前払分を次の期へ繰り延べる{suffix}", Dr(WellKnown.PrepaidExpenses, amount), Cr(accountCode, amount)),
            AccrualKind.AccruedExpense => Draft(book, $"{acc.Name}の未払分を見越して計上する{suffix}", Dr(accountCode, amount), Cr(WellKnown.AccruedExpenses, amount)),
            AccrualKind.UnearnedRevenue => Draft(book, $"{acc.Name}の前受分を次の期へ繰り延べる{suffix}", Dr(accountCode, amount), Cr(WellKnown.UnearnedRevenue, amount)),
            _ => Draft(book, $"{acc.Name}の未収分を見越して計上する{suffix}", Dr(WellKnown.AccruedRevenue, amount), Cr(accountCode, amount)),
        };
    }

    /// <summary>
    /// 消費税の整理（税抜方式）。仮受消費税と仮払消費税を相殺し、差を未払消費税（または未収還付消費税）にする。
    /// </summary>
    public static EntryDraft? ConsumptionTax(Book book)
    {
        var totals = Balances.Collect(book, Stage.BeforeAdjustment);
        long received = totals.GetValueOrDefault(WellKnown.SuspenseReceivedTax).BalanceFor(book.Accounts.Get(WellKnown.SuspenseReceivedTax));
        long paid = totals.GetValueOrDefault(WellKnown.SuspensePaidTax).BalanceFor(book.Accounts.Get(WellKnown.SuspensePaidTax));
        if (received == 0 && paid == 0) return null;
        var lines = new List<JournalLine>();
        if (received > 0) lines.Add(Dr(WellKnown.SuspenseReceivedTax, received));
        if (paid > 0) lines.Add(Cr(WellKnown.SuspensePaidTax, paid));
        long diff = received - paid;
        if (diff > 0) lines.Add(Cr(WellKnown.ConsumptionTaxPayable, diff));
        else if (diff < 0) lines.Add(Dr(WellKnown.ConsumptionTaxReceivable, -diff));
        if (lines.Count < 2) return null;
        return Draft(book, diff >= 0 ? "消費税の整理（納める額を未払消費税に）" : "消費税の整理（戻ってくる額を未収還付消費税に）", [.. lines.OrderBy(l => l.Side)]);
    }

    /// <summary>現金過不足の整理（原因が分からなかった分を雑損・雑益に）</summary>
    public static EntryDraft? CashOverShort(Book book)
    {
        long net = Balances.Collect(book, Stage.BeforeAdjustment).GetValueOrDefault(WellKnown.CashOverShort).Net;
        return net switch
        {
            > 0 => Draft(book, "現金過不足（原因不明の不足）を雑損に", Dr(WellKnown.MiscellaneousLoss, net), Cr(WellKnown.CashOverShort, net)),
            < 0 => Draft(book, "現金過不足（原因不明の超過）を雑益に", Dr(WellKnown.CashOverShort, -net), Cr(WellKnown.MiscellaneousGain, -net)),
            _ => null,
        };
    }

    /// <summary>
    /// 法人税等の計上。税引前当期純利益（ほかの決算整理を記入したあとの値）× 税率。100 円未満は切り捨て。
    /// 中間納付（仮払法人税等）があれば差し引き、残りを未払法人税等にする。
    /// </summary>
    public static (EntryDraft? Draft, long IncomeBeforeTaxes, long Tax) IncomeTax(Book book, decimal ratePercent)
    {
        if (ratePercent < 0 || ratePercent > 100) throw new ArgumentOutOfRangeException(nameof(ratePercent), "税率は 0〜100% です。");
        var pl = IncomeStatement.Build(book, Stage.AfterAdjustment);
        long pretax = pl.IncomeBeforeTaxes + pl.IncomeTaxes.Total; // 法人税等をもう計上していても、計上前の利益で計算する
        if (pl.IncomeTaxes.Total > 0) return (null, pretax, pl.IncomeTaxes.Total);
        if (pretax <= 0) return (null, pretax, 0);
        long tax = (long)Math.Floor(pretax * ratePercent / 100m / 100m) * 100;
        if (tax <= 0) return (null, pretax, 0);
        long prepaid = Balances.Of(book, WellKnown.PrepaidIncomeTax, Stage.AfterAdjustment);
        var lines = new List<JournalLine> { Dr(WellKnown.IncomeTaxes, tax) };
        long fromPrepaid = Math.Min(prepaid, tax);
        if (fromPrepaid > 0) lines.Add(Cr(WellKnown.PrepaidIncomeTax, fromPrepaid));
        if (tax - fromPrepaid > 0) lines.Add(Cr(WellKnown.IncomeTaxPayable, tax - fromPrepaid));
        return (Draft(book, $"法人税等の計上（税引前当期純利益 {Money.Num(pretax)} 円 × {ratePercent:0.##}%）", [.. lines]), pretax, tax);
    }
}
