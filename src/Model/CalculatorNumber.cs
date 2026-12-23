using System.Globalization;
using System.Numerics;
using System.Text;

namespace ZCalc.Model;

internal readonly struct CalculatorNumber
{
    private const int FractionalDigits = 120;
    private const int SignificantDigits = 28;
    private static readonly BigInteger Scale = BigInteger.Pow(10, FractionalDigits);
    private static readonly BigInteger MagnitudeLimit = Scale * BigInteger.Pow(10, 60);
    // マチンの公式で円周率を内部精度まで求める。
    private static readonly BigInteger Pi = 16 * ArcTanReciprocal(5) - 4 * ArcTanReciprocal(239);
    private static readonly BigInteger LogTwo = LogNearOne(2 * Scale);
    private static readonly BigInteger LogTen = NaturalLog(10 * Scale);

    private readonly BigInteger units;

    private CalculatorNumber(BigInteger units)
    {
        if (BigInteger.Abs(units) >= MagnitudeLimit)
        {
            throw new OverflowException();
        }

        this.units = units;
    }

    public int Sign => units.Sign;

    public static CalculatorNumber FromRatio(BigInteger numerator, BigInteger denominator) =>
        new(numerator * Scale / denominator);

    public static CalculatorNumber Parse(string value)
    {
        int point = value.IndexOf('.');
        string integer = point < 0 ? value : value[..point];
        string fraction = point < 0 ? "" : value[(point + 1)..];
        fraction = fraction[..Math.Min(fraction.Length, FractionalDigits)];
        string digits = integer + fraction.PadRight(FractionalDigits, '0');
        return new(BigInteger.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture));
    }

    public static CalculatorNumber operator +(CalculatorNumber left, CalculatorNumber right) =>
        new(left.units + right.units);

    public static CalculatorNumber operator -(CalculatorNumber left, CalculatorNumber right) =>
        new(left.units - right.units);

    public static CalculatorNumber operator -(CalculatorNumber value) => new(-value.units);

    public static CalculatorNumber operator *(CalculatorNumber left, CalculatorNumber right) =>
        new(Multiply(left.units, right.units));

    public static CalculatorNumber operator /(CalculatorNumber left, CalculatorNumber right) =>
        new(left.units * Scale / right.units);

    public static CalculatorNumber operator %(CalculatorNumber left, CalculatorNumber right) =>
        new(left.units % right.units);

    public static CalculatorNumber operator &(CalculatorNumber left, CalculatorNumber right) =>
        new((left.AsInteger() & right.AsInteger()) * Scale);

    public static CalculatorNumber operator |(CalculatorNumber left, CalculatorNumber right) =>
        new((left.AsInteger() | right.AsInteger()) * Scale);

    public static CalculatorNumber operator ^(CalculatorNumber left, CalculatorNumber right) =>
        new((left.AsInteger() ^ right.AsInteger()) * Scale);

    public static CalculatorNumber operator ~(CalculatorNumber value) =>
        new(~value.AsInteger() * Scale);

    private BigInteger AsInteger()
    {
        BigInteger integer = BigInteger.DivRem(units, Scale, out BigInteger fraction);
        if (!fraction.IsZero)
        {
            throw new FormatException(Messages.Get("BitwiseIntegerOnly"));
        }

        return integer;
    }

    public static CalculatorNumber Sqrt(CalculatorNumber value)
    {
        if (value.units.IsZero)
        {
            return value;
        }

        BigInteger radicand = value.units * Scale;
        BigInteger root = BigInteger.One << (int)((radicand.GetBitLength() + 1) / 2);
        while (true)
        {
            BigInteger next = (root + radicand / root) / 2;
            if (next >= root)
            {
                return new(root);
            }

            root = next;
        }
    }

    public static CalculatorNumber Sin(CalculatorNumber value) =>
        new(TrigonometricSeries(ReduceAngle(value.units), firstTerm: 2));

    public static CalculatorNumber Cos(CalculatorNumber value) =>
        new(TrigonometricSeries(ReduceAngle(value.units), firstTerm: 1));

    public static CalculatorNumber Tan(CalculatorNumber value)
    {
        BigInteger angle = ReduceAngle(value.units);
        BigInteger cosine = TrigonometricSeries(angle, firstTerm: 1);
        if (cosine.IsZero)
        {
            throw new FormatException(Messages.Get("UndefinedTangent"));
        }

        BigInteger sine = TrigonometricSeries(angle, firstTerm: 2);
        return FromRatio(sine, cosine);
    }

    private static BigInteger ReduceAngle(BigInteger units)
    {
        BigInteger angle = units % (2 * Pi);
        if (angle > Pi)
        {
            angle -= 2 * Pi;
        }
        else if (angle < -Pi)
        {
            angle += 2 * Pi;
        }

        return angle;
    }

    private static BigInteger TrigonometricSeries(BigInteger angle, int firstTerm)
    {
        BigInteger square = Multiply(angle, angle);
        BigInteger term = firstTerm == 1 ? Scale : angle;
        BigInteger sum = term;

        for (int n = firstTerm; !term.IsZero; n += 2)
        {
            term = -Multiply(term, square) / (n * (n + 1));
            sum += term;
        }

        return sum;
    }

    public static CalculatorNumber Log10(CalculatorNumber value) =>
        new(NaturalLog(value.units) * Scale / LogTen);

    public override string ToString()
    {
        BigInteger magnitude = BigInteger.Abs(units);
        int length = magnitude.ToString(CultureInfo.InvariantCulture).Length;
        int discarded = Math.Max(0, length - SignificantDigits);
        BigInteger place = BigInteger.Pow(10, discarded);
        BigInteger rounded = BigInteger.DivRem(magnitude, place, out BigInteger remainder);
        BigInteger twiceRemainder = remainder * 2;
        if (twiceRemainder > place || (twiceRemainder == place && !rounded.IsEven))
        {
            rounded++;
        }

        return FormatDecimal(rounded * place);
    }

    public string ToExpressionLiteral() => FormatDecimal(BigInteger.Abs(units));

    private string FormatDecimal(BigInteger magnitude)
    {
        string digits = magnitude.ToString(CultureInfo.InvariantCulture)
            .PadLeft(FractionalDigits + 1, '0');
        string integer = digits[..^FractionalDigits];
        string fraction = digits[^FractionalDigits..].TrimEnd('0');
        string sign = units.Sign < 0 ? "-" : "";
        return fraction.Length == 0 ? sign + integer : $"{sign}{integer}.{fraction}";
    }

    public string ToRadixString(int radix)
    {
        const string alphabet = "0123456789ABCDEF";
        // 小数は先頭のゼロを除き、96ビット相当まで表示する。
        (string prefix, int digitLimit) = radix switch
        {
            2 => ("0b", 96),
            8 => ("0o", 32),
            16 => ("0x", 24),
            _ => throw new ArgumentOutOfRangeException(nameof(radix)),
        };

        BigInteger integer = BigInteger.DivRem(BigInteger.Abs(units), Scale, out BigInteger fraction);
        var integerDigits = new List<char>();
        do
        {
            integer = BigInteger.DivRem(integer, radix, out BigInteger digit);
            integerDigits.Add(alphabet[(int)digit]);
        }
        while (!integer.IsZero);

        var result = new StringBuilder();
        if (units.Sign < 0)
        {
            result.Append('-');
        }

        result.Append(prefix);
        for (int i = integerDigits.Count - 1; i >= 0; i--)
        {
            result.Append(integerDigits[i]);
        }

        if (!fraction.IsZero)
        {
            result.Append('.');
            int significant = 0;
            while (!fraction.IsZero && significant < digitLimit)
            {
                BigInteger digit = BigInteger.DivRem(fraction * radix, Scale, out fraction);
                result.Append(alphabet[(int)digit]);
                if (significant > 0 || !digit.IsZero)
                {
                    significant++;
                }
            }

            if (!fraction.IsZero)
            {
                result.Append('…');
            }
        }

        return result.ToString();
    }

    private static BigInteger Multiply(BigInteger left, BigInteger right) => left * right / Scale;

    private static BigInteger ArcTanReciprocal(int denominator)
    {
        BigInteger power = Scale / denominator;
        BigInteger sum = power;
        int square = denominator * denominator;

        for (int n = 3; !power.IsZero; n += 2)
        {
            power /= -square;
            sum += power / n;
        }

        return sum;
    }

    private static BigInteger NaturalLog(BigInteger value)
    {
        // 2 の累乗で引数を [1, 2) に移してから級数を計算する。
        int exponent = 0;
        while (value >= 2 * Scale)
        {
            value /= 2;
            exponent++;
        }

        while (value < Scale)
        {
            value *= 2;
            exponent--;
        }

        return LogNearOne(value) + exponent * LogTwo;
    }

    private static BigInteger LogNearOne(BigInteger value)
    {
        // log(x) = 2 * (z + z^3/3 + z^5/5 + ...), z = (x-1)/(x+1)。
        BigInteger z = (value - Scale) * Scale / (value + Scale);
        BigInteger square = Multiply(z, z);
        BigInteger power = z;
        BigInteger sum = z;

        for (int n = 3; !power.IsZero; n += 2)
        {
            power = Multiply(power, square);
            sum += power / n;
        }

        return 2 * sum;
    }
}
