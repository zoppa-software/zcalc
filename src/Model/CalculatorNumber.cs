using System.Numerics;
using System.Runtime.CompilerServices;

namespace ZCalc.Model;

internal readonly partial struct CalculatorNumber
{
    private const int ByteCount = 64;
    private const int FractionalDigits = 64;
    private const long BlockBase = 10_000_000_000_000_000; // 8バイト分の16桁
    public const int DefaultPrecision = 50;
    public const int MaxPrecision = FractionalDigits;
    private static readonly BigInteger Scale = BigInteger.Pow(10, FractionalDigits);
    private static readonly BigInteger Modulus = Scale * Scale;
    private static readonly BigInteger Half = Modulus / 2;
    // 最大64桁の角度を縮約しても小数部64桁と余裕桁が残るようにする。
    private static readonly BigInteger WorkScale = BigInteger.Pow(10, 160);
    private static readonly BigInteger GuardScale = WorkScale / Scale;
    // マチンの公式で円周率を内部精度まで求める。
    private static readonly BigInteger Pi = 16 * ArcTanReciprocal(5) - 4 * ArcTanReciprocal(239);
    private static readonly BigInteger LogTwo = LogNearOne(2 * WorkScale);
    private static readonly BigInteger LogTen = NaturalLog(10 * WorkScale);

    [InlineArray(ByteCount)]
    private struct PackedDigits
    {
        private byte first;
    }

    // 上位桁から順に1バイト2桁。先頭32バイトが整数部、後半32バイトが小数部。
    private readonly PackedDigits digits;

    private CalculatorNumber(BigInteger units)
    {
        if (units < -Half || units >= Half) {
            throw new OverflowException();
        }

        if (units.Sign < 0) {
            units += Modulus;
        }

        PackedDigits packed = default;
        for (int end = ByteCount; end > 0 && !units.IsZero; end -= 8) {
            units = BigInteger.DivRem(units, BlockBase, out BigInteger remainder);
            long block = (long)remainder;
            for (int i = end - 1; i >= end - 8; i--) {
                int pair = (int)(block % 100);
                packed[i] = Pack(pair);
                block /= 100;
            }
        }

        digits = packed;
    }

    private BigInteger Units
    {
        get
        {
            BigInteger value = 0;
            for (int start = 0; start < ByteCount; start += 8) {
                long block = 0;
                for (int i = start; i < start + 8; i++) {
                    block = block * 100 + Unpack(digits[i]);
                }

                value = value * BlockBase + block;
            }

            return IsNegative ? value - Modulus : value;
        }
    }

    private bool IsNegative => digits[0] >= 0x50;

    public int Sign => IsNegative ? -1 : ((ReadOnlySpan<byte>)digits).ContainsAnyExcept((byte)0) ? 1 : 0;

    public static CalculatorNumber FromRatio(BigInteger numerator, BigInteger denominator) =>
        new(numerator * Scale / denominator);

    internal BigInteger AsInteger(string errorKey)
    {
        BigInteger integer = BigInteger.DivRem(Units, Scale, out BigInteger fraction);
        if (!fraction.IsZero) {
            throw new FormatException(Messages.Get(errorKey));
        }

        return integer;
    }

    public static CalculatorNumber Sqrt(CalculatorNumber value)
    {
        BigInteger units = value.Units;
        if (units.IsZero) {
            return value;
        }

        BigInteger radicand = units * Scale;
        BigInteger root = BigInteger.One << (int)((radicand.GetBitLength() + 1) / 2);
        while (true) {
            BigInteger next = (root + radicand / root) / 2;
            if (next >= root) {
                return new(root);
            }

            root = next;
        }
    }

    public static CalculatorNumber Sin(CalculatorNumber value) =>
        new(TrigonometricSeries(ReduceAngle(value.Units), firstTerm: 2) / GuardScale);

    public static CalculatorNumber Cos(CalculatorNumber value) =>
        new(TrigonometricSeries(ReduceAngle(value.Units), firstTerm: 1) / GuardScale);

    public static CalculatorNumber Tan(CalculatorNumber value)
    {
        BigInteger angle = ReduceAngle(value.Units);
        BigInteger cosine = TrigonometricSeries(angle, firstTerm: 1);
        if (cosine.IsZero) {
            throw new FormatException(Messages.Get("UndefinedTangent"));
        }

        BigInteger sine = TrigonometricSeries(angle, firstTerm: 2);
        return FromRatio(sine, cosine);
    }

    private static BigInteger ReduceAngle(BigInteger units)
    {
        BigInteger angle = units * GuardScale % (2 * Pi);
        if (angle > Pi) {
            angle -= 2 * Pi;
        }
        else if (angle < -Pi) {
            angle += 2 * Pi;
        }

        return angle;
    }

    private static BigInteger TrigonometricSeries(BigInteger angle, int firstTerm)
    {
        BigInteger square = Multiply(angle, angle);
        BigInteger term = firstTerm == 1 ? WorkScale : angle;
        BigInteger sum = term;

        for (int n = firstTerm; !term.IsZero; n += 2) {
            term = -Multiply(term, square) / (n * (n + 1));
            sum += term;
        }

        return sum;
    }

    public static CalculatorNumber Log10(CalculatorNumber value) =>
        new(NaturalLog(value.Units * GuardScale) * Scale / LogTen);

    private static BigInteger Multiply(BigInteger left, BigInteger right) => left * right / WorkScale;

    private static BigInteger ArcTanReciprocal(int denominator)
    {
        BigInteger power = WorkScale / denominator;
        BigInteger sum = power;
        int square = denominator * denominator;

        for (int n = 3; !power.IsZero; n += 2) {
            power /= -square;
            sum += power / n;
        }

        return sum;
    }

    private static BigInteger NaturalLog(BigInteger value)
    {
        // 2 の累乗で引数を [1, 2) に移してから級数を計算する。
        int exponent = 0;
        while (value >= 2 * WorkScale) {
            value /= 2;
            exponent++;
        }

        while (value < WorkScale) {
            value *= 2;
            exponent--;
        }

        return LogNearOne(value) + exponent * LogTwo;
    }

    private static BigInteger LogNearOne(BigInteger value)
    {
        // log(x) = 2 * (z + z^3/3 + z^5/5 + ...), z = (x-1)/(x+1)。
        BigInteger z = (value - WorkScale) * WorkScale / (value + WorkScale);
        BigInteger square = Multiply(z, z);
        BigInteger power = z;
        BigInteger sum = z;

        for (int n = 3; !power.IsZero; n += 2) {
            power = Multiply(power, square);
            sum += power / n;
        }

        return 2 * sum;
    }
}
