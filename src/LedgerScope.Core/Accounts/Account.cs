namespace LedgerScope.Core.Accounts;

/// <summary>勘定の 5 つの区分（貸借対照表の資産・負債・純資産と、損益計算書の収益・費用）</summary>
public enum AccountCategory
{
    Asset,
    Liability,
    Equity,
    Revenue,
    Expense,
}

/// <summary>借方（左）か貸方（右）か</summary>
public enum Side
{
    Debit,
    Credit,
}

/// <summary>
/// 財務諸表のどこに表示するか。簿記の表示区分（流動資産・販売費及び一般管理費 など）。
/// 並び順がそのまま財務諸表の並び順になる。
/// </summary>
public enum StatementGroup
{
    CurrentAssets,
    /// <summary>有形固定資産（基本の科目表の帳簿では、固定資産をすべてここに置く）</summary>
    FixedAssets,
    IntangibleAssets,
    /// <summary>投資その他の資産</summary>
    Investments,
    CurrentLiabilities,
    LongTermLiabilities,
    Capital,
    CapitalSurplus,
    RetainedEarnings,
    /// <summary>自己株式（株主資本から差し引く）</summary>
    TreasuryStock,
    /// <summary>評価・換算差額等（その他有価証券評価差額金など）</summary>
    ValuationDifferences,
    Sales,
    CostOfSales,
    SellingAndAdmin,
    NonOperatingIncome,
    NonOperatingExpenses,
    ExtraordinaryGains,
    ExtraordinaryLosses,
    IncomeTaxes,
    /// <summary>製造の勘定（賃金・製造間接費・原価差異など。製品の原価へ流れて、ふつう期末には 0 になる。残れば売上原価に含めて表示）</summary>
    Manufacturing,
    /// <summary>決算振替で使う「損益」勘定など、財務諸表に出さない勘定</summary>
    Closing,
}

/// <summary>勘定科目</summary>
/// <param name="Code">科目コード（4 桁。先頭の数字で区分が分かる: 1 資産・2 負債・3 純資産・4 収益・5 費用・6 製造・9 決算用）</param>
/// <param name="Name">科目名</param>
/// <param name="Category">区分</param>
/// <param name="Group">財務諸表での表示区分</param>
/// <param name="IsContra">評価勘定（減価償却累計額・貸倒引当金など、相手の勘定から差し引いて表示するもの）</param>
/// <param name="ContraOf">評価勘定のとき、差し引く相手の科目コード（貸倒引当金のように複数にかかるときは null）</param>
/// <param name="Kana">検索用の読み（ひらがな）</param>
/// <param name="IsActive">使用中か（使わなくなった科目は消さずに止める。過去の仕訳が読めなくならないように）</param>
public sealed record Account(
    string Code,
    string Name,
    AccountCategory Category,
    StatementGroup Group,
    bool IsContra = false,
    string? ContraOf = null,
    string? Kana = null,
    bool IsActive = true)
{
    /// <summary>残高がふつう出る側。資産・費用は借方、負債・純資産・収益は貸方。評価勘定は逆。</summary>
    public Side NormalSide
    {
        get
        {
            var side = Category is AccountCategory.Asset or AccountCategory.Expense ? Side.Debit : Side.Credit;
            return IsContra ? Opposite(side) : side;
        }
    }

    /// <summary>固定資産（有形・無形・投資その他）の区分か</summary>
    public bool IsNonCurrentAsset => Group is StatementGroup.FixedAssets or StatementGroup.IntangibleAssets or StatementGroup.Investments;

    /// <summary>貸借対照表の勘定か（決算で次の期に残高を繰り越す勘定）</summary>
    public bool IsBalanceSheet => Category is AccountCategory.Asset or AccountCategory.Liability or AccountCategory.Equity && Group != StatementGroup.Closing;

    /// <summary>損益計算書の勘定か（決算で「損益」に振り替えて 0 にする勘定）</summary>
    public bool IsIncomeStatement => Category is AccountCategory.Revenue or AccountCategory.Expense;

    public static Side Opposite(Side side) => side == Side.Debit ? Side.Credit : Side.Debit;

    public override string ToString() => $"{Code} {Name}";
}

public static class AccountCategoryText
{
    public static string Label(this AccountCategory c) => c switch
    {
        AccountCategory.Asset => "資産",
        AccountCategory.Liability => "負債",
        AccountCategory.Equity => "純資産",
        AccountCategory.Revenue => "収益",
        AccountCategory.Expense => "費用",
        _ => c.ToString(),
    };

    public static string Label(this Side s) => s == Side.Debit ? "借方" : "貸方";

    public static string Label(this StatementGroup g) => g switch
    {
        StatementGroup.CurrentAssets => "流動資産",
        StatementGroup.FixedAssets => "有形固定資産",
        StatementGroup.IntangibleAssets => "無形固定資産",
        StatementGroup.Investments => "投資その他の資産",
        StatementGroup.CurrentLiabilities => "流動負債",
        StatementGroup.LongTermLiabilities => "固定負債",
        StatementGroup.Capital => "資本金",
        StatementGroup.CapitalSurplus => "資本剰余金",
        StatementGroup.TreasuryStock => "自己株式",
        StatementGroup.ValuationDifferences => "評価・換算差額等",
        StatementGroup.RetainedEarnings => "利益剰余金",
        StatementGroup.Sales => "売上高",
        StatementGroup.CostOfSales => "売上原価",
        StatementGroup.SellingAndAdmin => "販売費及び一般管理費",
        StatementGroup.NonOperatingIncome => "営業外収益",
        StatementGroup.NonOperatingExpenses => "営業外費用",
        StatementGroup.ExtraordinaryGains => "特別利益",
        StatementGroup.ExtraordinaryLosses => "特別損失",
        StatementGroup.IncomeTaxes => "法人税等",
        StatementGroup.Manufacturing => "製造の勘定",
        StatementGroup.Closing => "決算用",
        _ => g.ToString(),
    };

    /// <summary>その表示区分に置ける区分か（勘定科目を追加するときの確認）</summary>
    public static bool Allows(this StatementGroup g, AccountCategory c) => g switch
    {
        StatementGroup.CurrentAssets or StatementGroup.FixedAssets or StatementGroup.IntangibleAssets or StatementGroup.Investments => c == AccountCategory.Asset,
        StatementGroup.CurrentLiabilities or StatementGroup.LongTermLiabilities => c == AccountCategory.Liability,
        StatementGroup.Capital or StatementGroup.CapitalSurplus or StatementGroup.RetainedEarnings or StatementGroup.TreasuryStock or StatementGroup.ValuationDifferences => c == AccountCategory.Equity,
        StatementGroup.Sales or StatementGroup.NonOperatingIncome or StatementGroup.ExtraordinaryGains => c == AccountCategory.Revenue,
        StatementGroup.CostOfSales or StatementGroup.SellingAndAdmin or StatementGroup.NonOperatingExpenses
            or StatementGroup.ExtraordinaryLosses or StatementGroup.IncomeTaxes or StatementGroup.Manufacturing => c == AccountCategory.Expense,
        StatementGroup.Closing => c == AccountCategory.Equity,
        _ => false,
    };
}
