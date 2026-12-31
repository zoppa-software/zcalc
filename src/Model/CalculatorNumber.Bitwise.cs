using System.Numerics;

namespace ZCalc.Model;

// ビット演算を担当します。
internal readonly partial struct CalculatorNumber
{
    /// <summary>パックBCDの整数部が占めるバイト数。</summary>
    private const int IntegerBytes = ByteCount - FractionBytes;

    /// <summary>整数の全ビットを反転します。</summary>
    /// <param name="value">ビットを反転する整数。</param>
    /// <returns>全ビットを反転した値（−1 − value）。</returns>
    /// <exception cref="FormatException">値が整数ではありません。</exception>
    public static CalculatorNumber operator ~(CalculatorNumber value)
    {
        value.RequireInteger();

        // ~x = -1 - x。10の補数表現では、整数部の各桁を9から引くだけで求められます。
        PackedDigits result = value.digits;
        for (int i = 0; i < IntegerBytes; i++) {
            result[i] = (byte)(0x99 - result[i]);
        }

        return new CalculatorNumber(result);
    }

    /// <summary>2つの整数のビットごとに論理積（AND）を求めます。</summary>
    /// <param name="left">左辺の整数。</param>
    /// <param name="right">右辺の整数。</param>
    /// <returns>ビットごとの論理積（AND）。</returns>
    /// <exception cref="FormatException">いずれかの値が整数ではありません。</exception>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator &(CalculatorNumber left, CalculatorNumber right) =>
        Bitwise(left, right, '&');

    /// <summary>2つの整数のビットごとに排他的論理和（XOR）を求めます。</summary>
    /// <param name="left">左辺の整数。</param>
    /// <param name="right">右辺の整数。</param>
    /// <returns>ビットごとの排他的論理和（XOR）。</returns>
    /// <exception cref="FormatException">いずれかの値が整数ではありません。</exception>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator ^(CalculatorNumber left, CalculatorNumber right) =>
        Bitwise(left, right, '^');

    /// <summary>2つの整数のビットごとに論理和（OR）を求めます。</summary>
    /// <param name="left">左辺の整数。</param>
    /// <param name="right">右辺の整数。</param>
    /// <returns>ビットごとの論理和（OR）。</returns>
    /// <exception cref="FormatException">いずれかの値が整数ではありません。</exception>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator |(CalculatorNumber left, CalculatorNumber right) =>
        Bitwise(left, right, '|');

    /// <summary>
    /// 整数値を指定したビット数だけシフトします。
    /// </summary>
    /// <param name="value">シフトする整数値。</param>
    /// <param name="count">シフトする負でないビット数。</param>
    /// <param name="left">true なら左シフト、false なら符号を保持する算術右シフト。</param>
    /// <returns>シフト後の整数値。</returns>
    /// <exception cref="FormatException">値またはシフト数が整数ではないか、シフト数が負です。</exception>
    /// <exception cref="OverflowException">左シフトの結果が表現可能な整数範囲を超えています。</exception>
    public static CalculatorNumber Shift(CalculatorNumber value, CalculatorNumber count, bool left)
    {
        BigInteger integer = value.AsInteger("BitwiseIntegerOnly");
        BigInteger distance = count.AsInteger("InvalidShiftCount");
        if (distance.Sign < 0) {
            throw new FormatException(Messages.Get("InvalidShiftCount"));
        }

        // シフト量を int に変換する前に、全桁が押し出される場合を処理します。
        if (distance >= (Half / Scale).GetBitLength()) {
            // 左シフトでゼロ以外の値をシフトするとオーバーフローします。
            if (left && !integer.IsZero) {
                throw new OverflowException();
            }

            // 算術右シフトでは負数は−1、非負数は0になります。ゼロの左シフトも0です。
            return FromRatio(integer.Sign < 0 ? -1 : 0, 1);
        }

        int shift = (int)distance;
        return FromRatio(left ? integer << shift : integer >> shift, 1);
    }

    /// <summary>
    /// ビット演算に使用できる整数値であることを確認します。
    /// </summary>
    /// <exception cref="FormatException">小数部がゼロではありません。</exception>
    private void RequireInteger()
    {
        if (digits[IntegerBytes..].ContainsAnyExcept((byte)0)) {
            throw new FormatException(Messages.Get("BitwiseIntegerOnly"));
        }
    }

    /// <summary>2つの整数にビット演算を適用します。</summary>
    /// <param name="left">左辺の整数。</param>
    /// <param name="right">右辺の整数。</param>
    /// <param name="op">演算子（&amp;、|、^）。</param>
    /// <returns>符号付きの演算結果。</returns>
    /// <exception cref="FormatException">いずれかの値が整数ではありません。</exception>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    private static CalculatorNumber Bitwise(CalculatorNumber left, CalculatorNumber right, char op)
    {
        left.RequireInteger();
        right.RequireInteger();

        // 除算で整数部を書き換えるため、被演算子のコピーを使います。
        PackedDigits a = left.digits;
        PackedDigits b = right.digits;
        PackedDigits result = default;

        // 符号拡張バイト同士にも同じ演算を適用し、結果の符号を求めます。
        int maskA = left.IsNegative ? 255 : 0;
        int maskB = right.IsNegative ? 255 : 0;
        int maskResult = Combine(maskA, maskB, op);

        // 結果が負なら、反転した非負の値を組み立ててから再度反転します。
        CombineBytes(a[..IntegerBytes], b[..IntegerBytes], result[..IntegerBytes],
            maskA, maskB, maskResult, op);
        var magnitude = FromMagnitude(result, negative: false);
        return maskResult == 0 ? magnitude : ~magnitude;
    }

    /// <summary>整数部を下位8ビットずつ取り出して演算し、上位から順にパックBCDへ戻します。</summary>
    /// <param name="a">左辺の整数部。除算のたびに商で上書きします。</param>
    /// <param name="b">右辺の整数部。除算のたびに商で上書きします。</param>
    /// <param name="result">ゼロで初期化した格納先。結果が負の場合は全ビットを反転した値を格納します。</param>
    /// <param name="maskA">左辺の符号拡張バイト（負なら0xFF、それ以外は0）。</param>
    /// <param name="maskB">右辺の符号拡張バイト（負なら0xFF、それ以外は0）。</param>
    /// <param name="maskResult">結果の符号拡張バイト。負の結果を反転するために使います。</param>
    /// <param name="op">演算子（&amp;、|、^）。</param>
    /// <exception cref="OverflowException">組み立てた値が整数部の格納容量を超えています。</exception>
    private static void CombineBytes(Span<byte> a, Span<byte> b, Span<byte> result,
        int maskA, int maskB, int maskResult, char op)
    {
        // 先頭に符号拡張分を補って256で割ると、負数でも商は算術右シフト、
        // 余りは2の補数表現の下位8ビットに対応します。
        int lowA = DivideSmall(a, 256, maskA);
        int lowB = DivideSmall(b, 256, maskB);
        int low = Combine(lowA, lowB, op) ^ maskResult;

        // 両方の商が符号拡張だけ（0または−1）になるまで上位バイトを処理します。
        if (a.ContainsAnyExcept(maskA == 0 ? (byte)0 : (byte)0x99) ||
            b.ContainsAnyExcept(maskB == 0 ? (byte)0 : (byte)0x99)) {
            CombineBytes(a, b, result, maskA, maskB, maskResult, op);
        }

        // 再帰から戻るたびに上位の結果を256倍し、今回の演算結果を下位8ビットに加えます。
        if (MultiplyAdd(result, 256, low) != 0) {
            throw new OverflowException();
        }
    }

    /// <summary>2つの整数に指定したビット演算を適用します。</summary>
    /// <param name="a">左辺の整数。</param>
    /// <param name="b">右辺の整数。</param>
    /// <param name="op">演算子（&amp;、|、^）。</param>
    /// <returns>ビット演算の結果。</returns>
    /// <exception cref="ArgumentOutOfRangeException">未対応の演算子が指定されました。</exception>
    private static int Combine(int a, int b, char op) => op switch {
        '&' => a & b,
        '|' => a | b,
        '^' => a ^ b,
        _ => throw new ArgumentOutOfRangeException(nameof(op)),
    };
}
