using System.Numerics;

namespace ZCalc.Model;

internal readonly partial struct CalculatorNumber
{
    private const int FractionBytes = FractionalDigits / 2;

    private CalculatorNumber(PackedDigits packed) => digits = packed;

    // 1バイトのBCDを2桁ずつ計算し、作業領域にもBCDで格納する。
    private static int Unpack(byte pair) => (pair >> 4) * 10 + (pair & 15);
    private static byte Pack(int pair) => (byte)((pair / 10 << 4) | (pair % 10));

    public static CalculatorNumber Power(CalculatorNumber value, CalculatorNumber exponent)
    {
        BigInteger integer = exponent.AsInteger("InvalidPowerExponent");
        if (integer < -1000 || integer > 1000) {
            throw new FormatException(Messages.Get("InvalidPowerExponent"));
        }

        // 分子と分母を整数で累乗し、最後に一度だけ小数第65位以降を切り捨てる。
        int count = (int)BigInteger.Abs(integer);
        BigInteger units = BigInteger.Pow(value.Units, count);
        BigInteger scale = BigInteger.Pow(Scale, count);
        return integer.Sign < 0 ? FromRatio(scale, units) : FromRatio(units, scale);
    }

    public static CalculatorNumber operator +(CalculatorNumber left, CalculatorNumber right) =>
        Add(left, right, subtract: false);

    public static CalculatorNumber operator -(CalculatorNumber left, CalculatorNumber right) =>
        Add(left, right, subtract: true);

    public static CalculatorNumber operator -(CalculatorNumber value) => default(CalculatorNumber) - value;

    private static CalculatorNumber Add(in CalculatorNumber left, in CalculatorNumber right, bool subtract)
    {
        PackedDigits result = default;
        // 減算は右辺の9の補数と初期繰り上がり1を加える。最小値も反転せずに扱える。
        int carry = subtract ? 1 : 0;
        for (int i = ByteCount - 1; i >= 0; i--) {
            int b = Unpack(right.digits[i]);
            int sum = Unpack(left.digits[i]) + (subtract ? 99 - b : b) + carry;
            result[i] = Pack(sum % 100);
            carry = sum / 100;
        }

        var number = new CalculatorNumber(result);
        if (left.IsNegative == (right.IsNegative ^ subtract) && number.IsNegative != left.IsNegative) {
            throw new OverflowException();
        }

        return number;
    }

    private static void Complement(Span<byte> value)
    {
        int carry = 1;
        for (int i = value.Length - 1; i >= 0; i--) {
            int pair = 99 - Unpack(value[i]) + carry;
            value[i] = Pack(pair % 100);
            carry = pair / 100;
        }
    }

    private PackedDigits Magnitude()
    {
        PackedDigits result = digits;
        if (IsNegative) {
            Complement(result);
        }

        return result;
    }

    private static CalculatorNumber FromMagnitude(ReadOnlySpan<byte> magnitude, bool negative)
    {
        // 絶対値がちょうど 5×10^63 のときは負の値だけが表現可能。
        if (magnitude[0] > 0x50 ||
            (magnitude[0] == 0x50 && (!negative || magnitude[1..].ContainsAnyExcept((byte)0)))) {
            throw new OverflowException();
        }

        PackedDigits result = default;
        magnitude.CopyTo(result);
        if (negative) {
            Complement(result);
        }

        return new CalculatorNumber(result);
    }

    public static CalculatorNumber operator *(CalculatorNumber left, CalculatorNumber right)
    {
        PackedDigits a = left.Magnitude();
        PackedDigits b = right.Magnitude();
        Span<byte> product = stackalloc byte[ByteCount * 2];
        product.Clear();
        for (int i = ByteCount - 1; i >= 0; i--) {
            int factor = Unpack(a[i]);
            if (factor == 0) {
                continue;
            }

            int carry = 0;
            for (int j = ByteCount - 1; j >= 0; j--) {
                int k = i + j + 1;
                int sum = factor * Unpack(b[j]) + Unpack(product[k]) + carry;
                product[k] = Pack(sum % 100);
                carry = sum / 100;
            }

            product[i] = Pack(carry);
        }

        // 下位の小数部を切り捨て、格納範囲に収まらない上位桁を検出する。
        ReadOnlySpan<byte> scaled = product[..^FractionBytes];
        if (scaled[..^ByteCount].ContainsAnyExcept((byte)0)) {
            throw new OverflowException();
        }

        return FromMagnitude(scaled[^ByteCount..], left.IsNegative ^ right.IsNegative);
    }

    public static CalculatorNumber operator /(CalculatorNumber left, CalculatorNumber right) =>
        Divide(left, right, remainderOnly: false);

    public static CalculatorNumber operator %(CalculatorNumber left, CalculatorNumber right) =>
        Divide(left, right, remainderOnly: true);

    private static CalculatorNumber Divide(in CalculatorNumber left, in CalculatorNumber right, bool remainderOnly)
    {
        if (right.Sign == 0) {
            throw new DivideByZeroException();
        }

        PackedDigits dividend = left.Magnitude();
        PackedDigits divisor = right.Magnitude();
        // 余りを2桁左に送るため、作業領域には1バイト余分に確保する。
        const int width = ByteCount + 1;
        Span<byte> remainder = stackalloc byte[width];
        remainder.Clear();
        Span<byte> multiples = stackalloc byte[7 * width];
        // 商の各組 (0～99) を求めるため、除数の1, 2, 4, …, 64倍を用意する。
        for (int bit = 0; bit < 7; bit++) {
            Span<byte> multiple = multiples.Slice(bit * width, width);
            int carry = 0;
            for (int j = ByteCount - 1; j >= 0; j--) {
                int pair = (Unpack(divisor[j]) << bit) + carry;
                multiple[j + 1] = Pack(pair % 100);
                carry = pair / 100;
            }

            multiple[0] = Pack(carry);
        }

        PackedDigits quotient = default;
        int extra = remainderOnly ? 0 : FractionBytes;
        for (int i = 0; i < ByteCount + extra; i++) {
            remainder[1..].CopyTo(remainder);
            remainder[^1] = i < ByteCount ? dividend[i] : (byte)0;
            int pair = 0;
            for (int bit = 6; bit >= 0; bit--) {
                ReadOnlySpan<byte> multiple = multiples.Slice(bit * width, width);
                if (remainder.SequenceCompareTo(multiple) >= 0) {
                    SubtractMagnitude(remainder, multiple);
                    pair += 1 << bit;
                }
            }

            if (remainderOnly) {
                continue;
            }

            if (i >= extra) {
                quotient[i - extra] = Pack(pair);
            }
            else if (pair != 0) {
                throw new OverflowException();
            }
        }

        return remainderOnly
            ? FromMagnitude(remainder[1..], left.IsNegative)
            : FromMagnitude(quotient, left.IsNegative ^ right.IsNegative);
    }

    private static void SubtractMagnitude(Span<byte> value, ReadOnlySpan<byte> subtrahend)
    {
        int borrow = 0;
        for (int i = value.Length - 1; i >= 0; i--) {
            int difference = Unpack(value[i]) - Unpack(subtrahend[i]) - borrow;
            borrow = difference < 0 ? 1 : 0;
            value[i] = Pack(difference + borrow * 100);
        }
    }
}
