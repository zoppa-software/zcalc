using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;
using ZCalc.Model;

namespace ZCalc.Tests;

public class PackedBcdTests
{
    private static readonly string Unit = "0." + new string('0', 63) + "1";
    private static readonly string Minimum = "-5" + new string('0', 63);
    private static readonly string Maximum = "4" + new string('9', 63) + "." + new string('9', 64);

    private static string Bytes(string expression)
    {
        CalculatorNumber number = ExpressionParser.Evaluate(expression).RequireNumber();
        return Convert.ToHexString(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref number, 1)));
    }

    [Fact]
    public void Storage_ContainsOnly64BytesOfPackedDigits()
    {
        Assert.Equal(64, Unsafe.SizeOf<CalculatorNumber>());
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<CalculatorNumber>());
        Assert.Equal(new string('0', 60) + "12345678" + new string('0', 60), Bytes("1234.5678"));
        Assert.Equal(new string('0', 128), Bytes("-0"));
        Assert.Equal(new string('0', 127) + "1", Bytes(Unit));
        Assert.Equal(new string('9', 128), Bytes("-" + Unit));
        Assert.Equal(new string('9', 64) + new string('0', 64), Bytes("-1"));
        Assert.Equal("5" + new string('0', 127), Bytes(Minimum));
        Assert.Equal("4" + new string('9', 127), Bytes(Maximum));
    }

    [Fact]
    public void Limits_RoundTripAndRejectOverflow()
    {
        Assert.Equal(Minimum, ExpressionParser.Evaluate(Minimum).ToExpressionLiteral());
        Assert.Equal(Maximum, ExpressionParser.Evaluate(Maximum).ToExpressionLiteral());
        string hex = ExpressionParser.Evaluate(Minimum).Format(16);
        Assert.Equal(Minimum, ExpressionParser.Evaluate(hex).ToExpressionLiteral());
        Assert.Equal("-" + Unit, ExpressionParser.Evaluate($"{Minimum}+{Maximum}").ToExpressionLiteral());
        Assert.Throws<OverflowException>(() => ExpressionParser.Evaluate($"{Minimum}-{Unit}"));
        Assert.Throws<OverflowException>(() => ExpressionParser.Evaluate($"{Maximum}+{Unit}"));
        Assert.Throws<OverflowException>(() => ExpressionParser.Evaluate($"-({Minimum})"));
    }

    [Fact]
    public void Fraction_TruncatesTowardZeroAfter64DecimalPlaces()
    {
        Assert.Equal(Unit, ExpressionParser.Evaluate(Unit + "9").ToExpressionLiteral());
        Assert.Equal("-" + Unit, ExpressionParser.Evaluate("-" + Unit + "9").ToExpressionLiteral());
        Assert.Equal("0", ExpressionParser.Evaluate($"-{Unit}/2").ToExpressionLiteral());
        Assert.Equal("0", ExpressionParser.Evaluate($"{Unit}*0.9").ToExpressionLiteral());
        Assert.Equal("0." + new string('3', 64), ExpressionParser.Evaluate("1/3").ToExpressionLiteral());
        Assert.Equal("1", ExpressionParser.Evaluate($"{Unit}/{Unit}").ToExpressionLiteral());
    }

    [Theory]
    [InlineData("sin(1)", "0.8414709848078965066525023216")]
    [InlineData("cos(1)", "0.5403023058681397174009366074")]
    [InlineData("log(2)", "0.3010299956639811952137388947")]
    [InlineData("sqrt(2)", "1.414213562373095048801688724")]
    public void Functions_RetainDisplayPrecision(string expression, string expected)
    {
        Assert.Equal(expected, ExpressionParser.Evaluate(expression).Format(10, 28));
    }
}
