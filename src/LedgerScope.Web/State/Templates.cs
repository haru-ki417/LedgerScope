using LedgerScope.Core.Accounts;

namespace LedgerScope.Web.State;

/// <summary>よく使う仕訳のひな形。金額を入れるだけで仕訳になる。</summary>
/// <param name="Title">名前</param>
/// <param name="Description">摘要の例</param>
/// <param name="Debit">借方の科目</param>
/// <param name="Credit">貸方の科目</param>
/// <param name="Tax">消費税を分ける側（null なら分けない）</param>
/// <param name="Hint">しくみの説明</param>
public sealed record Template(string Title, string Description, string Debit, string Credit, Side? Tax, string Hint);

public static class Templates
{
    public static IReadOnlyList<Template> For(AccountPresets.Kind kind) => kind == AccountPresets.Kind.Clinic ? Clinic : Commerce;

    private static readonly IReadOnlyList<Template> Commerce =
    [
        new("現金で売り上げた", "店頭の売上", WellKnown.Cash, WellKnown.Sales, Side.Credit, "現金（資産）が増えるので借方、売上（収益）が発生したので貸方。受け取った消費税は仮受消費税（負債）に。"),
        new("掛けで売り上げた", "掛け売上", WellKnown.AccountsReceivable, WellKnown.Sales, Side.Credit, "あとで代金を受け取る権利（売掛金・資産）が増えるので借方。"),
        new("掛けで仕入れた", "商品の仕入（掛け）", WellKnown.Purchases, WellKnown.AccountsPayable, Side.Debit, "仕入（費用）が発生したので借方、あとで払う義務（買掛金・負債）が増えるので貸方。払った消費税は仮払消費税（資産）に。"),
        new("売掛金を回収した", "売掛金の回収", WellKnown.OrdinaryDeposit, WellKnown.AccountsReceivable, null, "預金（資産）が増え、売掛金（資産）が減る。資産どうしの入れかえで、もうけは変わらない。"),
        new("買掛金を支払った", "買掛金の支払", WellKnown.AccountsPayable, WellKnown.OrdinaryDeposit, null, "買掛金（負債）が減るので借方、預金（資産）が減るので貸方。"),
        new("給料を支払った", "従業員の給料", "5100", WellKnown.OrdinaryDeposit, null, "給料（費用）が発生したので借方。源泉所得税などを差し引くときは、預り金（負債）の行を足す。"),
        new("家賃を支払った", "店舗の家賃", "5170", WellKnown.OrdinaryDeposit, null, "住宅でない建物の家賃は、消費税がかかる取引。必要なら仮払消費税の行を足す。"),
        new("消耗品を買った", "事務用品", "5160", WellKnown.Cash, Side.Debit, "すぐに使い切るものは消耗品費（費用）。"),
        new("銀行から借り入れた", "銀行から借り入れ", WellKnown.OrdinaryDeposit, WellKnown.LongTermDebt, null, "1 年を超えて返すものは長期借入金（固定負債）。"),
        new("備品を買った", "備品の購入", WellKnown.Equipment, WellKnown.OtherPayable, Side.Debit, "商品以外のものを後払いで買ったら、買掛金ではなく未払金。"),
    ];

    private static readonly IReadOnlyList<Template> Clinic =
    [
        new("診療報酬を請求した", "保険診療の請求（社保・国保）", WellKnown.AccountsReceivable, WellKnown.OutpatientRevenue, null, "保険者に請求する分は、入金まで約 2 か月かかるので売掛金（医業未収金）。保険診療は消費税がかからない。"),
        new("窓口で受け取った", "窓口の自己負担", WellKnown.Cash, WellKnown.OutpatientRevenue, null, "患者さんの自己負担分（多くは 3 割）。"),
        new("診療報酬が入金された", "診療報酬の入金", WellKnown.OrdinaryDeposit, WellKnown.AccountsReceivable, null, "請求していた売掛金が預金に変わる。"),
        new("医薬品を仕入れた", "医薬品の購入（掛け）", WellKnown.Purchases, WellKnown.AccountsPayable, null, "医薬品費（材料費）。期末に残った分は決算で棚卸資産に振り替える。"),
        new("診療材料を買った", "診療材料の購入", "5020", WellKnown.OrdinaryDeposit, null, "ガーゼ・注射器などは診療材料費。"),
        new("検査を委託した", "検査会社への委託料", "5030", WellKnown.OrdinaryDeposit, null, "外の検査会社に出した検査の費用。"),
        new("給料を支払った", "職員の給料", "5100", WellKnown.OrdinaryDeposit, null, "給与費（費用）。"),
        new("医療機器を買った", "医療機器の購入", WellKnown.MedicalEquipment, WellKnown.OtherPayable, null, "10 万円以上で 1 年以上使うものは医療用器械備品（固定資産）。決算で減価償却する。"),
        new("査定で減額された", "審査による減額（査定減）", "4050", WellKnown.AccountsReceivable, null, "審査で認められなかった分は、医業収益から差し引く。"),
    ];
}
