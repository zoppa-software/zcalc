using System.Globalization;
using System.Numerics;
using System.Text;
using Xunit;
using ZCalc.Model;

namespace ZCalc.Tests;

public class BcdConversionTests
{
    private static readonly BigInteger Scale = BigInteger.Pow(10, 64);
    private static readonly BigInteger Limit = Scale / 2;

    [Fact]
    public void Bitwise_UsesSignedIntegerSemanticsAndChecksResultRange()
    {
        BigInteger[] edges = [-Limit, -Limit + 1, -257, -256, -1, 0, 1, 255, 256, Limit - 1];
        foreach (var a in edges) {
            foreach (var b in edges) {
                CheckBits(a, b);
            }
        }

        var random = new Random(20261228);
        byte[] bytes = new byte[27];
        BigInteger Sample()
        {
            random.NextBytes(bytes);
            return new BigInteger(bytes) % Limit;
        }

        for (int i = 0; i < 200; i++) {
            CheckBits(Sample(), Sample());
        }
    }

    private static void CheckBits(BigInteger a, BigInteger b)
    {
        var left = CalculatorNumber.FromRatio(a, 1);
        var right = CalculatorNumber.FromRatio(b, 1);
        Check(~a, () => ~left);
        Check(a & b, () => left & right);
        Check(a | b, () => left | right);
        Check(a ^ b, () => left ^ right);

        static void Check(BigInteger expected, Func<CalculatorNumber> evaluate)
        {
            if (expected < -Limit || expected >= Limit) {
                Assert.Throws<OverflowException>(() => evaluate());
            }
            else {
                Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), evaluate().ToExpressionLiteral());
            }
        }
    }

    [Theory]
    [InlineData("~(-1.1)")]
    [InlineData("1|0.5")]
    [InlineData("-0.1^1")]
    [InlineData("1&-0.1")]
    public void Bitwise_RejectsFractionalOperands(string expression)
    {
        var error = Assert.Throws<FormatException>(() => ExpressionParser.Evaluate(expression));
        Assert.Equal(Messages.Get("BitwiseIntegerOnly"), error.Message);
    }

    [Theory]
    [InlineData(2, "0b", 96)]
    [InlineData(8, "0o", 32)]
    [InlineData(16, "0x", 24)]
    public void Radix_ConvertsLongFractionsAndLargeIntegers(int radix, string prefix, int limit)
    {
        const string alphabet = "0123456789ABCDEF";
        var random = new Random(radix);
        for (int i = 0; i < 50; i++) {
            BigInteger integer = Limit - 1 - random.NextInt64();
            string integerText = "";
            for (var n = integer; n > 0; n /= radix) {
                integerText = alphabet[(int)(n % radix)] + integerText;
            }

            BigInteger numerator = 0;
            var fractionText = new StringBuilder();
            for (int j = 0; j < 260; j++) {
                int digit = random.Next(radix);
                numerator = numerator * radix + digit;
                fractionText.Append(alphabet[digit]);
            }

            BigInteger fraction = numerator * Scale / BigInteger.Pow(radix, fractionText.Length);
            string literal = prefix + integerText + "." + fractionText;
            var value = CalculatorNumber.ParseRadix(literal, negative: true, position: 1);
            string expected = FormattableString.Invariant($"-{integer}.{fraction:D64}").TrimEnd('0').TrimEnd('.');
            Assert.Equal(expected, value.ToExpressionLiteral());
            Assert.Equal(expected, CalculatorNumber.Parse(expected.AsSpan(1), negative: true).ToExpressionLiteral());

            var output = new StringBuilder("-" + prefix + integerText);
            if (!fraction.IsZero) {
                output.Append('.');
            }
            int count = 0;
            while (!fraction.IsZero && count < limit) {
                var digit = BigInteger.DivRem(fraction * radix, Scale, out fraction);
                output.Append(alphabet[(int)digit]);
                if (!digit.IsZero || count > 0) {
                    count++;
                }
            }
            if (!fraction.IsZero) {
                output.Append('…');
            }
            Assert.Equal(output.ToString(), value.ToRadixString(radix));
        }
    }

    [Theory]
    [InlineData("0.99999999999999999999999999995", "1")]
    [InlineData("-1.2345678901234567890123456785001", "-1.234567890123456789012345679")]
    [InlineData("0.0000000000000000000000000000000000000000000000000000000000000001",
                "0.0000000000000000000000000000000000000000000000000000000000000001")]
    public void Decimal_RoundsOnlyForDisplay(string input, string expected)
    {
        var number = ExpressionParser.Evaluate(input);
        Assert.Equal(expected, number.Format(10, 28));
        Assert.Equal(input, number.ToExpressionLiteral());
    }
}
