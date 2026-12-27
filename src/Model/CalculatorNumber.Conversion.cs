using System.Text;

namespace ZCalc.Model;

internal readonly partial struct CalculatorNumber
{
    // BCD列に小さな整数を掛け、下位に1桁分を加える。戻り値は上位への繰り上がり。
    private static int MultiplyAdd(Span<byte> value, int factor, int carry = 0)
    {
        for (int i = value.Length - 1; i >= 0; i--) {
            int next = Unpack(value[i]) * factor + carry;
            value[i] = Pack(next % 100);
            carry = next / 100;
        }

        return carry;
    }

    // 上位に余りを補い、商をBCD列に書き戻す。
    private static int DivideSmall(Span<byte> value, int divisor, int remainder = 0)
    {
        for (int i = 0; i < value.Length; i++) {
            int next = remainder * 100 + Unpack(value[i]);
            value[i] = Pack(next / divisor);
            remainder = next % divisor;
        }

        return remainder;
    }

    public static CalculatorNumber Parse(ReadOnlySpan<char> text, bool negative = false)
    {
        int exponentAt = text.IndexOfAny('e', 'E');
        long exponent = 0;
        if (exponentAt >= 0) {
            ReadOnlySpan<char> suffix = text[(exponentAt + 1)..];
            bool negativeExponent = suffix[0] == '-';
            if (suffix[0] is '+' or '-') {
                suffix = suffix[1..];
            }

            suffix = suffix.TrimStart('0');
            // 11桁以上なら、入力の長さを考慮しても表現範囲から外れる。
            foreach (char digit in suffix[..Math.Min(suffix.Length, 11)]) {
                exponent = exponent * 10 + digit - '0';
            }

            exponent = negativeExponent ? -exponent : exponent;
            text = text[..exponentAt];
        }

        int point = text.IndexOf('.');
        long position = IntegerBytes * 2L - (point < 0 ? text.Length : point) - exponent;
        PackedDigits magnitude = default;
        foreach (char digit in text) {
            if (digit == '.') {
                continue;
            }

            if (position >= ByteCount * 2) {
                break;
            }

            if (digit != '0') {
                if (position < 0) {
                    throw new OverflowException();
                }

                int index = (int)position;
                magnitude[index / 2] |= (byte)((digit - '0') << (4 * (1 - index % 2)));
            }

            position++;
        }

        return FromMagnitude(magnitude, negative);
    }

    public static CalculatorNumber ParseRadix(string text, bool negative, int position)
    {
        int radix = char.ToLowerInvariant(text[1]) switch { 'b' => 2, 'o' => 8, _ => 16 };
        PackedDigits magnitude = default;
        int point = text.Length;
        // 小数部の計算順にかかわらず、最初の不正な桁を報告する。
        for (int i = 2; i < text.Length; i++) {
            if (text[i] == '.') {
                point = i;
            }
            else if (Digit(text[i]) >= radix) {
                throw new FormatException(Messages.Get("InvalidRadixDigit", position + i, radix));
            }
        }

        for (int i = 2; i < point; i++) {
            if (MultiplyAdd(magnitude[..IntegerBytes], radix, Digit(text[i])) != 0) {
                throw new OverflowException();
            }
        }

        // 小数部は末尾から (桁 + 既存の小数部) / 基数 を繰り返す。
        for (int i = text.Length - 1; i > point; i--) {
            DivideSmall(magnitude[IntegerBytes..], radix, Digit(text[i]));
        }

        return FromMagnitude(magnitude, negative);
    }

    private static int Digit(char token) =>
        char.IsAsciiDigit(token) ? token - '0' : char.ToLowerInvariant(token) - 'a' + 10;

    public override string ToString() => FormatDecimal(DefaultPrecision);

    public string ToExpressionLiteral() => FormatDecimal(MaxPrecision * 2);

    public string FormatDecimal(int precision)
    {
        PackedDigits magnitude = Magnitude();
        Span<char> text = stackalloc char[ByteCount * 2];
        for (int i = 0; i < ByteCount; i++) {
            text[2 * i] = (char)('0' + (magnitude[i] >> 4));
            text[2 * i + 1] = (char)('0' + (magnitude[i] & 15));
        }

        if (precision < 1) {
            throw new ArgumentOutOfRangeException(nameof(precision));
        }
        if (precision < text.Length) {
            RoundToEven(text, precision);
        }

        ReadOnlySpan<char> integer = text[..(IntegerBytes * 2)].TrimStart('0');
        ReadOnlySpan<char> fraction = text[(IntegerBytes * 2)..].TrimEnd('0');
        if (integer.IsEmpty) {
            integer = "0";
        }

        return string.Concat(IsNegative ? "-" : "", integer, fraction.IsEmpty ? "" : ".", fraction);
    }

    private static void RoundToEven(Span<char> text, int precision)
    {
        int first = text.IndexOfAnyExcept('0');
        int cut = first + precision;
        if (first < 0 || cut >= text.Length) {
            return;
        }

        bool increment = text[cut] > '5' || (text[cut] == '5' &&
            ((text[cut - 1] & 1) != 0 || text[(cut + 1)..].ContainsAnyExcept('0')));
        text[cut..].Fill('0');
        if (increment) {
            // 最上位桁は絶対値でも最大5なので、繰り上がりは必ず収まる。
            int i = cut - 1;
            while (text[i] == '9') {
                text[i--] = '0';
            }
            text[i]++;
        }
    }

    public string ToRadixString(int radix)
    {
        const string alphabet = "0123456789ABCDEF";
        (string prefix, int digitLimit) = radix switch {
            2 => ("0b", 96),
            8 => ("0o", 32),
            16 => ("0x", 24),
            _ => throw new ArgumentOutOfRangeException(nameof(radix)),
        };

        PackedDigits magnitude = Magnitude();
        Span<byte> integer = magnitude[..IntegerBytes];
        Span<byte> fraction = magnitude[IntegerBytes..];
        Span<char> buffer = stackalloc char[IntegerBytes * 8];
        int start = buffer.Length;
        do {
            buffer[--start] = alphabet[DivideSmall(integer, radix)];
        } while (integer.ContainsAnyExcept((byte)0));

        var result = new StringBuilder();
        if (IsNegative) {
            result.Append('-');
        }
        result.Append(prefix).Append(buffer[start..]);
        if (fraction.ContainsAnyExcept((byte)0)) {
            result.Append('.');
            int significant = 0;
            while (fraction.ContainsAnyExcept((byte)0)) {
                if (significant == digitLimit) {
                    result.Append('…');
                    break;
                }
                int digit = MultiplyAdd(fraction, radix);
                result.Append(alphabet[digit]);
                if (digit != 0 || significant > 0) {
                    significant++;
                }
            }
        }

        return result.ToString();
    }
}
