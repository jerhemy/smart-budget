using SmartBudget.Application.Parsers;

namespace SmartBudget.Tests;

public class QfxParserTests
{
    [Fact]
    public void Reads_a_credit_card_statement_in_sgml_that_starts_with_a_blank_line()
    {
        const string file = """

            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102
            <OFX>
            <SIGNONMSGSRSV1>
            <SONRS>
            <STATUS>
            <CODE>0
            <SEVERITY>INFO
            </STATUS>
            <INTU.BID>10898
            </SONRS>
            </SIGNONMSGSRSV1>
            <CREDITCARDMSGSRSV1>
            <CCSTMTTRNRS>
            <TRNUID>1
            <CCSTMTRS>
            <CURDEF>USD
            <CCACCTFROM>
            <ACCTID>4111000011112222
            </CCACCTFROM>
            <BANKTRANLIST>
            <DTSTART>20261219120000[0:GMT]
            <DTEND>20261219120000[0:GMT]
            <STMTTRN>
            <TRNTYPE>DEBIT
            <DTPOSTED>20261216120000[0:GMT]
            <TRNAMT>-40.54
            <FITID>2026121600001
            <NAME>EXAMPLE GROCER & CO
            </STMTTRN>
            <STMTTRN>
            <TRNTYPE>CREDIT
            <DTPOSTED>20261210120000[0:GMT]
            <TRNAMT>330.78
            <FITID>2026121000002
            <NAME>PAYMENT THANK YOU
            </STMTTRN>
            </BANKTRANLIST>
            </CCSTMTRS>
            </CCSTMTTRNRS>
            </CREDITCARDMSGSRSV1>
            </OFX>
            """;

        var statement = Assert.Single(new QfxParser().ParseOfx(file));

        Assert.Equal("CC||4111000011112222|CREDITCARD", statement.ExternalAccountKey);
        Assert.Equal(2, statement.Transactions.Count);
        Assert.Equal(new DateOnly(2026, 12, 16), statement.Transactions[0].PostedDate);
        Assert.Equal(-40.54m, statement.Transactions[0].Amount);
        Assert.Equal("EXAMPLE GROCER & CO", statement.Transactions[0].Name);
        Assert.Equal(330.78m, statement.Transactions[1].Amount);
    }

    [Fact]
    public void Reads_ofx_2_where_every_tag_is_already_closed()
    {
        const string file =
            """<?xml version="1.0" standalone="no"?><?OFX OFXHEADER="200" VERSION="202" SECURITY="NONE"?>""" +
            "<OFX><SIGNONMSGSRSV1><SONRS><STATUS><CODE>0</CODE><SEVERITY>INFO</SEVERITY>" +
            "<MESSAGE>Login Successful!</MESSAGE></STATUS><LANGUAGE>ENG</LANGUAGE></SONRS></SIGNONMSGSRSV1>" +
            "<CREDITCARDMSGSRSV1><CCSTMTTRNRS><TRNUID>0</TRNUID><CCSTMTRS><CURDEF>USD</CURDEF>" +
            "<CCACCTFROM><ACCTID>XYZ|12345</ACCTID></CCACCTFROM><BANKTRANLIST>" +
            "<DTSTART>20260101000000.000[-7:MST]</DTSTART><DTEND>20261218000000.000[-7:MST]</DTEND>" +
            "<STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20261203000000.000[-7:MST]</DTPOSTED>" +
            "<TRNAMT>-12.50</TRNAMT><FITID>A1</FITID><NAME>BOOKS &amp; MORE</NAME><MEMO></MEMO></STMTTRN>" +
            "</BANKTRANLIST><LEDGERBAL><BALAMT>0.00</BALAMT></LEDGERBAL></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>";

        var statement = Assert.Single(new QfxParser().ParseOfx(file));

        Assert.Equal("XYZ|12345", statement.AccountId);
        var txn = Assert.Single(statement.Transactions);
        Assert.Equal(new DateOnly(2026, 12, 3), txn.PostedDate);
        Assert.Equal(-12.50m, txn.Amount);
        Assert.Equal("BOOKS & MORE", txn.Name);
    }

    [Fact]
    public void A_statement_with_no_activity_still_names_its_account()
    {
        const string file =
            "<OFX><CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><CCACCTFROM><ACCTID>777</ACCTID></CCACCTFROM>" +
            "<BANKTRANLIST><DTSTART>20260101</DTSTART><DTEND>20261218</DTEND></BANKTRANLIST>" +
            "</CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>";

        var statement = Assert.Single(new QfxParser().ParseOfx(file));

        Assert.Equal("777", statement.AccountId);
        Assert.Empty(statement.Transactions);
    }

    [Fact]
    public void Bank_statements_are_still_read()
    {
        const string file = """
            OFXHEADER:100
            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS>
            <BANKACCTFROM><BANKID>111<ACCTID>222<ACCTTYPE>CHECKING</BANKACCTFROM>
            <BANKTRANLIST><STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20250602<TRNAMT>-5.00<FITID>1<NAME>COFFEE</STMTTRN></BANKTRANLIST>
            </STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """;

        var statement = Assert.Single(new QfxParser().ParseOfx(file));

        Assert.Equal("BANK|111|222|CHECKING", statement.ExternalAccountKey);
        Assert.Equal("COFFEE", Assert.Single(statement.Transactions).Name);
    }
}
