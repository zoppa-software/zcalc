using System.Numerics;
using Xunit;
using ZCalc.Model;

namespace ZCalc.Tests;

public class BcdArithmeticTests
{
    private static readonly BigInteger Scale = BigInteger.Pow(10, 64);
    private static readonly BigInteger Limit = Scale * Scale / 2;

    [Theory]
    [InlineData('+')]
    [InlineData('-')]
    [InlineData('*')]
    [InlineData('/')]
    [InlineData('%')]
    public void Arithmetic_MatchesScaledIntegerReference(char op)
    {
        BigInteger[] edges = [
            -Limit, -Limit + 1, -Scale, -1, 0, 1, Scale - 1, Scale, Scale + 1, Limit - 1
        ];
        foreach (var a in edges) {
            foreach (var b in edges) {
                Check(op, a, b);
            }
        }

        var random = new Random(20261227);
        BigInteger Sample(int length)
        {
            byte[] bytes = new byte[length];
            random.NextBytes(bytes);
            return new BigInteger(bytes) % Limit;
        }

        for (int i = 0; i < 200; i++) {
            Check(op, Sample(random.Next(1, 55)), Sample(random.Next(1, 55)));
        }
    }

    private static void Check(char op, BigInteger a, BigInteger b)
    {
        var left = CalculatorNumber.FromRatio(a, Scale);
        var right = CalculatorNumber.FromRatio(b, Scale);
        CalculatorNumber Calculate() => op switch {
            '+' => left + right,
            '-' => left - right,
            '*' => left * right,
            '/' => left / right,
            '%' => left % right,
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        };

        if (b.IsZero && op is '/' or '%') {
            Assert.Throws<DivideByZeroException>(() => Calculate());
            return;
        }

        BigInteger expected = op switch {
            '+' => a + b,
            '-' => a - b,
            '*' => a * b / Scale,
            '/' => a * Scale / b,
            '%' => a % b,
            _ => throw new ArgumentOutOfRangeException(nameof(op)),
        };
        if (expected < -Limit || expected >= Limit) {
            Assert.Throws<OverflowException>(() => Calculate());
        }
        else {
            Assert.Equal(CalculatorNumber.FromRatio(expected, Scale).ToExpressionLiteral(),
                Calculate().ToExpressionLiteral());
        }
    }
}
