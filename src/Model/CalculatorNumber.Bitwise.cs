namespace ZCalc.Model;

internal readonly partial struct CalculatorNumber
{
    private const int IntegerBytes = ByteCount - FractionBytes;

    public static CalculatorNumber operator &(CalculatorNumber left, CalculatorNumber right) =>
        Bitwise(left, right, '&');

    public static CalculatorNumber operator |(CalculatorNumber left, CalculatorNumber right) =>
        Bitwise(left, right, '|');

    public static CalculatorNumber operator ^(CalculatorNumber left, CalculatorNumber right) =>
        Bitwise(left, right, '^');

    public static CalculatorNumber operator ~(CalculatorNumber value)
    {
        value.RequireInteger();
        // ~x = -1 - x。整数部の9の補数だけで求められる。
        PackedDigits result = value.digits;
        for (int i = 0; i < IntegerBytes; i++) {
            result[i] = (byte)(0x99 - result[i]);
        }

        return new CalculatorNumber(result);
    }

    private void RequireInteger()
    {
        if (digits[IntegerBytes..].ContainsAnyExcept((byte)0)) {
            throw new FormatException(Messages.Get("BitwiseIntegerOnly"));
        }
    }

    private static CalculatorNumber Bitwise(CalculatorNumber left, CalculatorNumber right, char op)
    {
        left.RequireInteger();
        right.RequireInteger();
        PackedDigits a = left.digits;
        PackedDigits b = right.digits;
        PackedDigits result = default;
        int maskA = left.IsNegative ? 255 : 0;
        int maskB = right.IsNegative ? 255 : 0;
        int maskResult = Combine(maskA, maskB, op);
        // 負数は ~x を絶対値の代わりに組み立て、最後に反転する。
        CombineBytes(a[..IntegerBytes], b[..IntegerBytes], result[..IntegerBytes],
            maskA, maskB, maskResult, op);
        var magnitude = FromMagnitude(result, negative: false);
        return maskResult == 0 ? magnitude : ~magnitude;
    }

    private static int Combine(int a, int b, char op) => op switch {
        '&' => a & b,
        '|' => a | b,
        '^' => a ^ b,
        _ => throw new ArgumentOutOfRangeException(nameof(op)),
    };

    private static void CombineBytes(Span<byte> a, Span<byte> b, Span<byte> result,
        int maskA, int maskB, int maskResult, char op)
    {
        // 先頭に符号拡張分を補って256で割ると、負数でも商は算術右シフト、
        // 余りは2の補数の下位8ビットになる。64桁の整数では最大27段。
        int lowA = DivideSmall(a, 256, maskA);
        int lowB = DivideSmall(b, 256, maskB);
        int low = Combine(lowA, lowB, op) ^ maskResult;
        if (a.ContainsAnyExcept(maskA == 0 ? (byte)0 : (byte)0x99) ||
            b.ContainsAnyExcept(maskB == 0 ? (byte)0 : (byte)0x99)) {
            CombineBytes(a, b, result, maskA, maskB, maskResult, op);
        }

        if (MultiplyAdd(result, 256, low) != 0) {
            throw new OverflowException();
        }
    }
}
