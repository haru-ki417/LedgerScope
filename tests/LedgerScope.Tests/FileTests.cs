using System.Text;
using System.Text.Json.Nodes;
using LedgerScope.Core;
using LedgerScope.Core.Accounts;
using LedgerScope.Core.Import;
using LedgerScope.Core.Io;
using LedgerScope.Core.Journal;
using LedgerScope.Core.Reports;
using LedgerScope.Core.Samples;

namespace LedgerScope.Tests;

public class FileTests
{
    [Fact]
    public void 保存して読み込むと同じ帳簿に戻り_鎖も合う()
    {
        var b = SampleBooks.Create("shop-closed");
        string json = BookFile.Save(b);
        var (loaded, chain) = BookFile.Load(json);
        Assert.True(chain.IsIntact, chain.Message);
        Assert.Equal(b.Entries.Count, loaded.Entries.Count);
        Assert.Equal(b.LastHash, loaded.LastHash);
        Assert.True(loaded.IsClosed);
        Assert.Equal(IncomeStatement.Build(b).NetIncome, IncomeStatement.Build(loaded).NetIncome);
    }

    [Fact]
    public void ファイルの金額を書きかえると_その仕訳で鎖が切れたと分かる()
    {
        var b = SampleBooks.Create("shop");
        var node = JsonNode.Parse(BookFile.Save(b))!;
        node["entries"]![9]!["lines"]![0]!["amount"] = 1;
        node["entries"]![9]!["lines"]![1]!["amount"] = 1;
        var (_, chain) = BookFile.Load(node.ToJsonString());
        Assert.False(chain.IsIntact);
        Assert.Equal(10, chain.BrokenAt);
    }

    [Fact]
    public void 仕訳を1つ抜くと_番号の飛びで分かる()
    {
        var b = SampleBooks.Create("shop");
        var node = JsonNode.Parse(BookFile.Save(b))!;
        node["entries"]!.AsArray().RemoveAt(4);
        var (_, chain) = BookFile.Load(node.ToJsonString());
        Assert.False(chain.IsIntact);
        Assert.Equal(6, chain.BrokenAt);
    }

    [Fact]
    public void ちがう形のファイルは読み込まない()
    {
        Assert.Throws<InvalidDataException>(() => BookFile.Load("{\"format\":\"other\"}"));
        Assert.Throws<InvalidDataException>(() => BookFile.Load("これは JSON ではない"));
        var node = JsonNode.Parse(BookFile.Save(SampleBooks.Create("shop")))!;
        node["entries"]![1]!["lines"]![0]!["account"] = "9999";
        Assert.Throws<InvalidDataException>(() => BookFile.Load(node.ToJsonString()));
    }

    [Fact]
    public void 銀行明細_出金入金の列_カンマ入りの金額_和暦の日付を読む()
    {
        const string csv = "﻿口座番号,1234567\r\n日付,摘要,お引出し,お預入れ,差引残高\r\n2026/04/03,\"デンキ　ダイ\",\"8,800\",,\"991,200\"\r\nR8.4.10,振込　ナカヨシシヨウジ,,\"55,000\",\"1,046,200\"\r\n20260425,ヤチン,150000,,896200\r\n2026/13/01,おかしな日付,1,,1\r\n";
        var r = BankStatement.Parse(csv);
        Assert.Equal(3, r.Rows.Count);
        Assert.Single(r.Problems);
        Assert.Equal(new DateOnly(2026, 4, 3), r.Rows[0].Date);
        Assert.Equal(8_800, r.Rows[0].Withdrawal);
        Assert.Equal(new DateOnly(2026, 4, 10), r.Rows[1].Date);
        Assert.Equal(55_000, r.Rows[1].Deposit);
        Assert.Equal(896_200, r.Rows[2].Balance);
    }

    [Fact]
    public void 銀行明細_金額が1つの列ならマイナスを出金として読む()
    {
        const string csv = "Date,Description,Amount\n2026-05-01,ATM,-10000\n2026-05-02,Interest,12\n";
        var r = BankStatement.Parse(csv);
        Assert.Equal(2, r.Rows.Count);
        Assert.True(r.Rows[0].IsWithdrawal);
        Assert.Equal(12, r.Rows[1].Deposit);
    }

    [Fact]
    public void 列の名前がない明細は_理由を返す()
    {
        var r = BankStatement.Parse("a,b,c\n1,2,3\n");
        Assert.Empty(r.Rows);
        Assert.Single(r.Problems);
    }

    [Fact]
    public void 摘要の言葉で科目を決め_税込みなら消費税を分けた仕訳にする()
    {
        var b = BookTests.NewBook();
        var row = new BankRow(2, new DateOnly(2026, 4, 3), "ﾃﾞﾝｷ ﾀﾞｲ 電気料金", 8_800, 0, null);
        var rule = BankStatement.Match(row, BankStatement.DefaultRules(AccountPresets.Kind.Commerce));
        Assert.NotNull(rule);
        Assert.Equal("5150", rule.AccountCode);
        var d = BankStatement.ToDraft(b, row, WellKnown.OrdinaryDeposit, rule.AccountCode, rule.TaxIncluded);
        Assert.True(b.Validate(d).IsValid);
        Assert.Contains(d.Lines, l => l.AccountCode == "5150" && l.Amount == 8_000);
        Assert.Contains(d.Lines, l => l.AccountCode == WellKnown.SuspensePaidTax && l.Amount == 800);
        Assert.Contains(d.Lines, l => l.AccountCode == WellKnown.OrdinaryDeposit && l.Side == Side.Credit && l.Amount == 8_800);
    }

    [Fact]
    public void ほかのアプリの仕訳を_科目の名前で合わせて受け取る()
    {
        var b = BookTests.NewBook();
        const string json = """
        {"format":"scope.journal","version":1,"source":"CapexScope","entries":[
          {"date":"2026-06-01","description":"CT の取得","lines":[{"account":"備品","side":"debit","amount":50000000},{"account":"未払金","side":"credit","amount":50000000}]},
          {"date":"2027-03-31","description":"減価償却","adjusting":true,"lines":[{"account":"減価償却費","side":"debit","amount":100},{"account":"ない科目","side":"credit","amount":100}]}
        ]}
        """;
        var (source, entries) = Exchange.ReadJournal(b, json);
        Assert.Equal("CapexScope", source);
        Assert.Empty(entries[0].Problems);
        Assert.Equal(EntryKind.Normal, entries[0].Draft.Kind);
        Assert.NotEmpty(entries[1].Problems);
        Assert.Equal(EntryKind.Adjusting, entries[1].Draft.Kind);
    }

    [Fact]
    public void 財務データの書き出しは決算整理後の残高()
    {
        var b = SampleBooks.Create("clinic");
        var node = JsonNode.Parse(Exchange.ExportFinancials(b))!;
        Assert.Equal("scope.financials", (string?)node["format"]);
        Assert.Equal("clinic", (string?)node["industry"]);
        var outpatient = node["accounts"]!.AsArray().First(a => (string?)a!["name"] == "外来診療収益")!;
        Assert.Equal(Balances.Of(b, WellKnown.OutpatientRevenue, Stage.AfterAdjustment), (long)outpatient["amount"]!);
    }

    [Fact]
    public void CSVの書き出しは_Excelで式として動く文字を無害にする()
    {
        Assert.Equal("'=1+1", Csv.Text("=1+1"));
        Assert.Equal("'-cmd", Csv.Text("-cmd"));
        Assert.Equal("\"a,b\"", Csv.Text("a,b"));
        Assert.Equal("ふつう", Csv.Text("ふつう"));
        var bytes = Exchange.JournalCsv(SampleBooks.Create("shop"));
        Assert.Equal(Exchange.Utf8Bom, bytes[..3]);
        string text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.StartsWith("仕訳番号,日付", text);
    }
}
