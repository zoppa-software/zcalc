using Xunit;
using ZCalc.ViewModel;
using ZCalc.Model;

namespace ZCalc.Tests;

public class NumberFormatTests
{
    [Fact]
    public void Precision_ChangesOnlyDecimalDisplayForCurrentSession()
    {
        var vm = new CalculatorViewModel();
        Assert.Equal("0." + new string('3', 50), vm.Evaluate("1/3").Output);
        Assert.Null(vm.Submit("PRECISION 1").Error);
        Assert.Equal("2", vm.Evaluate("2.5").Output);
        Assert.Equal("2.5", vm.PreviousResult);
        vm.Submit("base 16");
        Assert.Equal("0xFF", vm.Evaluate("255").Output);
        vm.Submit("base 10");
        Assert.Equal("4", vm.Evaluate("3.5").Output);
        Assert.Null(vm.Submit("precision 64").Error);
        Assert.Equal("0." + new string('3', 64), vm.Evaluate("1/3").Output);
        Assert.Equal("0." + new string('3', 50), new CalculatorViewModel().Evaluate("1/3").Output);
    }

    [Theory]
    [InlineData("precision")]
    [InlineData("precision 0")]
    [InlineData("precision 65")]
    [InlineData("precision 2.5")]
    [InlineData("precision 3 4")]
    public void InvalidPrecision_PreservesSetting(string command)
    {
        var vm = new CalculatorViewModel();
        vm.Submit("precision 3");
        Assert.NotNull(vm.Submit(command).Error);
        Assert.Equal("0.667", vm.Evaluate("2/3").Output);
    }

    [Theory]
    [InlineData("12345678901234567890123456785", "12345678901234567890123456780")]
    [InlineData("12345678901234567890123456795", "12345678901234567890123456800")]
    public void Decimal_RoundsTiesToEvenWithoutChangingStoredValue(string input, string expected)
    {
        var value = ExpressionParser.Evaluate(input);
        Assert.Equal(expected, value.Format(10, 28));
        Assert.Equal(input, value.ToExpressionLiteral());
    }

    [Theory]
    [InlineData(2, "0b1111.1")]
    [InlineData(8, "0o17.4")]
    [InlineData(16, "0xF.8")]
    public void Radix_ProducesReusableLiteral(int radix, string expected)
    {
        string literal = ExpressionParser.Evaluate("15.5").Format(radix);
        Assert.Equal(expected, literal);
        Assert.Equal("15.5", ExpressionParser.Evaluate(literal).Format(10));
    }

    [Theory]
    [InlineData(2, 96)]
    [InlineData(8, 32)]
    [InlineData(16, 24)]
    public void Radix_MarksTruncatedFraction(int radix, int digits)
    {
        string formatted = ExpressionParser.Evaluate("1/3").Format(radix);
        Assert.EndsWith("…", formatted);
        Assert.Equal(digits, formatted.Split('.')[1].TrimEnd('…').TrimStart('0').Length);
    }

    [Fact]
    public void Evaluate_RejectsMagnitudeAtLimit()
    {
        Assert.Throws<OverflowException>(() => ExpressionParser.Evaluate("5" + new string('0', 63)));
    }
}
