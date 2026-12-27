using System.Globalization;
using Xunit;
using ZCalc.View;

namespace ZCalc.Tests;

// Console の出力先はプロセス全体で共有される。
[CollectionDefinition("Console", DisableParallelization = true)]
public class ConsoleCollection { }

[Collection("Console")]
public class CommandLineTests
{
    [Fact]
    public void Formula_PrintsResultsInArgumentOrder()
    {
        var result = Run("--formula", "2 * (3 + 4)", "--lang", "ja", "--formula", "0xFF & 0b1010");
        Assert.Equal(0, result.Code);
        Assert.Equal($"14{Environment.NewLine}10{Environment.NewLine}", result.Output);
        Assert.Empty(result.Error);
    }

    [Fact]
    public void Formula_AnswerKeepsLastSuccessfulResult()
    {
        var result = Run("--formula", "0.123456789012345678901234567890123456789012345678901e0",
            "--formula", "1/0", "--formula", "(AnS - 0.1234567890123456789012345678901234567890123456789) * 1e51");
        Assert.Equal(1, result.Code);
        Assert.Equal(new[] { "0.1234567890123456789012345678901234567890123456789",
            "1" },
            result.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Formula_AnswerSupportsDatesAndLastRandomSample()
    {
        var result = Run("--formula", "#2026-01-01#", "--formula", "weekday(ans)",
            "--formula", "rand(ans,ans,2)", "--formula", "ans + 1");
        Assert.Equal(0, result.Code);
        Assert.Equal(new[] { "2026-01-01 00:00:00", "4", "4, 4", "5" },
            result.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(result.Error);
    }

    [Theory]
    [InlineData("ja", "en", "The divisor cannot be zero.")]
    [InlineData("en", "ja", "0 を除数に指定することはできません。")]
    public void Formula_UsesLastLanguageAndContinuesAfterError(string first, string last, string message)
    {
        var result = Run("--lang", first, "--formula", "1/0", "--lang", last, "--formula", "3+4");
        Assert.Equal(1, result.Code);
        Assert.Equal("7" + Environment.NewLine, result.Output);
        Assert.Equal(message + Environment.NewLine, result.Error);
    }

    [Theory]
    [InlineData("--formula", "")]
    [InlineData("--lang", "fr")]
    [InlineData("--LANG", "ja")]
    [InlineData("--unknown", "2")]
    public void InvalidOption_PreventsEvaluationOfEarlierFormulas(string option, string value)
    {
        var result = Run("--formula", "2+3", option, value);
        Assert.Equal(2, result.Code);
        Assert.Empty(result.Output);
        Assert.Equal(Messages.Get("InvalidArguments") + Environment.NewLine, result.Error);
    }

    private static (int Code, string Output, string Error) Run(params string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var originalCulture = CultureInfo.CurrentUICulture;
        using var output = new StringWriter();
        using var error = new StringWriter();
        try
        {
            Console.SetOut(output);
            Console.SetError(error);
            int code = ConsoleCalculatorView.Run(args);
            return (code, output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }
}
