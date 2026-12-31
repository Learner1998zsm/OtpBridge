using OtpBridge.Core;

namespace OtpBridge.Tests;

public class OtpParserTests
{
    [Theory]
    [InlineData("【支付宝】验证码 482913，5分钟内有效，请勿泄露。", "482913", "支付宝")]
    [InlineData("您的验证码为：482913（登录验证码，10分钟内有效）", "482913", null)]
    [InlineData("【测试】验证码 482 913，5分钟内有效", "482913", "测试")]
    [InlineData("G-482913 is your Google verification code.", "482913", null)]
    [InlineData("Your code is 482913.", "482913", null)]
    [InlineData("123456 is your code", "123456", null)]
    [InlineData("【Apple】Your Apple ID code is: 482913. Don't share it.", "482913", "Apple")]
    [InlineData("482913 是您的验证码", "482913", null)]
    [InlineData("验证码：４８２９１３", "482913", null)]
    [InlineData("验证码 1234 5分钟内有效", "1234", null)]
    [InlineData("验证码：12345", "12345", null)]
    [InlineData("验证码：12345678", "12345678", null)]
    [InlineData("【淘宝】验证码 482913，您正在绑定手机，5分钟内有效。", "482913", "淘宝")]
    public void Parse_HighConfidenceTemplates(string text, string expectedCode, string? expectedService)
    {
        var result = OtpParser.Parse(text);

        Assert.Equal(OtpParseKind.HighConfidence, result.Kind);
        Assert.Equal(expectedCode, result.PrimaryCode);
        Assert.Equal(expectedService, result.ServiceName);
        Assert.Equal(expectedCode, result.Candidates[0].Code);
    }

    [Fact]
    public void Parse_IgnoresOrderNumberWithoutOtpKeyword()
    {
        var result = OtpParser.Parse("订单 123456 已发货");

        Assert.Equal(OtpParseKind.None, result.Kind);
        Assert.Null(result.PrimaryCode);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public void Parse_IgnoresAmountsAndPhoneNumbers()
    {
        var result = OtpParser.Parse("【银行】尾号1234的账户于2026年12月31日支出1234元，验证码123456");

        Assert.Equal(OtpParseKind.HighConfidence, result.Kind);
        Assert.Equal("123456", result.PrimaryCode);
        Assert.Equal("银行", result.ServiceName);
        Assert.DoesNotContain(result.Candidates, candidate => candidate.Code is "1234" or "2026");
    }

    [Fact]
    public void Parse_IgnoresLandlineNumberBeforeOtp()
    {
        var result = OtpParser.Parse("客服电话 400-123-4567，验证码 482913");

        Assert.Equal(OtpParseKind.HighConfidence, result.Kind);
        Assert.Equal("482913", result.PrimaryCode);
        Assert.Single(result.Candidates);
    }

    [Fact]
    public void Parse_ReturnsAmbiguousWhenTwoCodesHaveSimilarScores()
    {
        var result = OtpParser.Parse("验证码 123456，备用验证码 654321");

        Assert.Equal(OtpParseKind.Ambiguous, result.Kind);
        Assert.Null(result.PrimaryCode);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Equal("123456", result.Candidates[0].Code);
        Assert.Equal("654321", result.Candidates[1].Code);
    }

    [Fact]
    public void Parse_ReturnsAmbiguousForTwoPlausibleCandidates()
    {
        var result = OtpParser.Parse("验证码 1234，备用 5678");

        Assert.Equal(OtpParseKind.Ambiguous, result.Kind);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Contains(result.Candidates, candidate => candidate.Code == "1234");
        Assert.Contains(result.Candidates, candidate => candidate.Code == "5678");
    }

    [Fact]
    public void Parse_IgnoresPlainDepositAmount()
    {
        var result = OtpParser.Parse("您的银行卡已到账 1000 元");

        Assert.Equal(OtpParseKind.None, result.Kind);
        Assert.Empty(result.Candidates);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_ReturnsNoneForEmptyText(string? text)
    {
        var result = OtpParser.Parse(text);

        Assert.Equal(OtpParseKind.None, result.Kind);
        Assert.Null(result.PrimaryCode);
        Assert.Empty(result.Candidates);
    }

    [Theory]
    [InlineData("482913", "482913")]
    [InlineData("  482913  ", "482913")]
    [InlineData("482 913", "482913")]
    [InlineData("482-913", "482913")]
    [InlineData("４８２９１３", "482913")]
    [InlineData("1234", "1234")]
    [InlineData("12345678", "12345678")]
    public void ParseClipboard_BareCode_ReturnsHighConfidence(string text, string expectedCode)
    {
        var result = OtpParser.ParseClipboard(text);

        Assert.Equal(OtpParseKind.HighConfidence, result.Kind);
        Assert.Equal(expectedCode, result.PrimaryCode);
        Assert.Null(result.ServiceName);
        Assert.Equal(expectedCode, Assert.Single(result.Candidates).Code);
    }

    [Theory]
    [InlineData("2026")]
    [InlineData("1999")]
    [InlineData("20261231")]
    [InlineData("订单 123456 已发货")]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseClipboard_YearDateOrNonCode_ReturnsNone(string text)
    {
        var result = OtpParser.ParseClipboard(text);

        Assert.Equal(OtpParseKind.None, result.Kind);
        Assert.Null(result.PrimaryCode);
    }

    [Fact]
    public void ParseClipboard_FullSmsText_UsesRegularParser()
    {
        var result = OtpParser.ParseClipboard("【支付宝】验证码 482913，5分钟内有效");

        Assert.Equal(OtpParseKind.HighConfidence, result.Kind);
        Assert.Equal("482913", result.PrimaryCode);
        Assert.Equal("支付宝", result.ServiceName);
    }
}
