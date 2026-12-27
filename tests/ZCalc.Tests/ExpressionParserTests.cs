using Xunit;
using ZCalc.Model;

namespace ZCalc.Tests;

public class ExpressionParserTests
{
    [Theory]
    [InlineData("5e63")]
    [InlineData("1e99999999999999999999")]
    [InlineData("1 << 1e63")]
    [InlineData("2 ** 300")]
    public void Evaluate_RejectsOverflow(string expression)
    {
        Assert.Throws<OverflowException>(() => ExpressionParser.Evaluate(expression));
    }

    [Theory]
    [InlineData("2*(3+4)", "14")]
    [InlineData("  12 +  3 * - 4 ", "0")]
    [InlineData("1　+　2", "3")]
    [InlineData("10-3-2", "5")]
    [InlineData("24/4/3", "2")]
    [InlineData("-5%2", "-1")]
    [InlineData("20%6*3", "6")]
    [InlineData("1.2e-12 * 5E+8", "0.0006")]
    [InlineData(".125e+2 + 1.e-1", "12.6")]
    [InlineData("0e99999999999999999999 + 1e-99999999999999999999", "0")]
    [InlineData("1e-64 * 1e63", "0.1")]
    [InlineData("-5e63 / 1e63", "-5")]
    [InlineData("(0xAB << 8) | 0xCD", "43981")]
    [InlineData("1 + 2 << 1 + 1 & 7", "4")]
    [InlineData("16 >> 1 >> 2", "2")]
    [InlineData("-5 >> 1", "-3")]
    [InlineData("-5 >> 1e63", "-1")]
    [InlineData("0 << 1e63", "0")]
    [InlineData("2*2**3**2", "1024")]
    [InlineData("2 ** -3", "0.125")]
    [InlineData("-2**2", "4")]
    [InlineData("~1 & 7 ^ 3 | 16", "21")]
    [InlineData("1 | 3 ^ 2 & 1 + 1", "1")]
    [InlineData("0xFF & 0b1010", "10")]
    [InlineData("0o7.4+0B.1", "8")]
    [InlineData("0xF.", "15")]
    [InlineData("1. + .5", "1.5")]
    [InlineData("---1", "-1")]
    [InlineData("~ ~ 2", "2")]
    [InlineData("SQRT(9 + log(10)*7)", "4")]
    [InlineData("sin(0)+cos(0)+tan(0)", "1")]
    [InlineData("weekday(#2026-12-27#)", "7")]
    [InlineData("##2025-01-01T12:00## + #01:00:00#", "2025-01-01 13:00:00")]
    [InlineData("#2026/1/2#-#2026/1/1#", "1.00:00:00")]
    [InlineData("rand(3,3,3)", "3, 3, 3")]
    [InlineData("rand(3,3,3,1)", "3, 3, 3")]
    [InlineData("rand(2,2,1,0)+3", "5")]
    [InlineData("RaNd(1+2,sqrt(9),2)", "3, 3")]
    [InlineData("rand(rand(1,1),1)+1", "2")]
    public void Evaluate_FormatsExpectedResult(string expression, string expected)
    {
        Assert.Equal(expected, ExpressionParser.Evaluate(expression).Format(10));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1+")]
    [InlineData("1 2")]
    [InlineData("(1+2")]
    [InlineData("1+2)")]
    [InlineData("0x")]
    [InlineData(".")]
    [InlineData("1.2.3")]
    [InlineData("1e+")]
    [InlineData("1e 2")]
    [InlineData("2***3")]
    [InlineData("rand(1)")]
    [InlineData("rand(1,2,3,1,0)")]
    [InlineData("sqrt(1,2)")]
    public void Evaluate_RejectsMalformedExpressions(string expression)
    {
        Assert.Throws<FormatException>(() => ExpressionParser.Evaluate(expression));
    }

    [Theory]
    [InlineData("sqrt(-1)", "InvalidSqrt")]
    [InlineData("ans", "MissingAnswer")]
    [InlineData("1 << -1", "InvalidShiftCount")]
    [InlineData("1 >> 0.5", "InvalidShiftCount")]
    [InlineData("1.5 << 1", "BitwiseIntegerOnly")]
    [InlineData("2 ** 0.5", "InvalidPowerExponent")]
    [InlineData("2 ** 1001", "InvalidPowerExponent")]
    [InlineData("log(0)", "InvalidLog")]
    [InlineData("##bad##", "InvalidTemporalLiteral")]
    [InlineData("weekday(1)", "InvalidWeekdayArgument")]
    [InlineData("0.5 & 1", "BitwiseIntegerOnly")]
    [InlineData("rand(2,1)", "InvalidRandom")]
    [InlineData("rand(1,2,0)", "InvalidRandom")]
    [InlineData("rand(1,2,10001)", "InvalidRandom")]
    [InlineData("rand(1.5,2)", "InvalidRandom")]
    [InlineData("rand(1,2,1.5)", "InvalidRandom")]
    [InlineData("rand(1,2,3,4)", "InvalidRandomRepeat")]
    [InlineData("rand(1,2,1,0.5)", "InvalidRandomRepeat")]
    [InlineData("rand(-1,1,4,0)", "InsufficientRandomRange")]
    [InlineData("rand(1,2,2)+1", "MultipleRandomValues")]
    public void Evaluate_ReportsValidationError(string expression, string key)
    {
        var error = Assert.Throws<FormatException>(() => ExpressionParser.Evaluate(expression));
        Assert.Equal(Messages.Get(key), error.Message);
    }

    [Theory]
    [InlineData("0xG", 3, 16)]
    [InlineData("0b102", 5, 2)]
    [InlineData("0b1.129", 6, 2)]
    [InlineData("1　+　0xZ", 7, 16)]
    public void Evaluate_ReportsInvalidDigitAtCharacterPosition(string expression, int position, int radix)
    {
        var error = Assert.Throws<FormatException>(() => ExpressionParser.Evaluate(expression));
        Assert.Equal(Messages.Get("InvalidRadixDigit", position, radix), error.Message);
    }

    [Fact]
    public void Evaluate_ReportsUnknownFunctionName()
    {
        var error = Assert.Throws<FormatException>(() => ExpressionParser.Evaluate("foo(1)"));
        Assert.Equal(Messages.Get("UnknownFunction", "foo"), error.Message);
    }

    [Fact]
    public void Evaluate_EnforcesNestingLimit()
    {
        string limit = new string('(', 128) + "1" + new string(')', 128);
        Assert.Equal("1", ExpressionParser.Evaluate(limit).Format(10));
        var error = Assert.Throws<FormatException>(() => ExpressionParser.Evaluate($"({limit})"));
        Assert.Equal(Messages.Get("NestingLimit"), error.Message);
    }

    [Fact]
    public void Rand_WithoutRepeats_CanDrawEntireRange()
    {
        var result = ExpressionParser.Evaluate("rand(-5000,4999,10000,1-1)");
        string[] values = result.Format(10).Split(", ");
        Assert.Equal(Enumerable.Range(-5000, 10000), values.Select(int.Parse).Order());
        Assert.Equal(values[^1], result.ToExpressionLiteral());
        Assert.Equal(10000, result.Format(16).Split(", ").Distinct().Count());
    }

    [Fact]
    public void Rand_WithoutRepeats_PreservesDistinctLargeIntegers()
    {
        const string prefix = "123456789012345678901234567890";
        var result = ExpressionParser.Evaluate($"rand({prefix}0,{prefix}2,3,0)");
        Assert.Equal(new[] { prefix + "0", prefix + "1", prefix + "2" }, result.Format(10).Split(", ").Order());
    }

    [Fact]
    public void Rand_WithoutRepeats_SamplesLargeRange()
    {
        var result = ExpressionParser.Evaluate("rand(-100000000000000000000,100000000000000000000,100,0)");
        string[] values = result.Format(10).Split(", ");
        Assert.Equal(100, values.Distinct().Count());
        Assert.All(values, value => Assert.InRange(decimal.Parse(value), -100000000000000000000m, 100000000000000000000m));
    }

    [Fact]
    public void Rand_ProducesRequestedCountWithinInclusiveBounds()
    {
        string[] values = ExpressionParser.Evaluate("rand(-3,3,10000)").Format(10).Split(", ");
        Assert.Equal(10000, values.Length);
        Assert.All(values, value => Assert.InRange(int.Parse(value), -3, 3));
    }
}
