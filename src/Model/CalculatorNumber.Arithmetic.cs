using System.Numerics;

namespace ZCalc.Model;

// 算術演算を担当します。
internal readonly partial struct CalculatorNumber
{
    /// <summary>パックBCDの小数部が占めるバイト数。</summary>
    private const int FractionBytes = FractionalDigits / 2;

    /// <summary>内部表現をそのまま格納して固定小数点数を作成します。</summary>
    /// <param name="packed">負数を10の補数で表したパックBCDの値。</param>
    private CalculatorNumber(PackedDigits packed) => digits = packed;

    /// <summary>固定小数点数の符号を反転します。</summary>
    /// <param name="value">符号を反転する値。</param>
    /// <returns>符号を反転した値。</returns>
    /// <exception cref="OverflowException">最小値の符号を反転すると表現範囲を超えます。</exception>
    public static CalculatorNumber operator -(CalculatorNumber value) => default(CalculatorNumber) - value;

    /// <summary>2つの固定小数点数を加算します。</summary>
    /// <param name="left">左辺の値。</param>
    /// <param name="right">右辺の値。</param>
    /// <returns>左辺と右辺の和。</returns>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator +(CalculatorNumber left, CalculatorNumber right) =>
        Add(left, right, subtract: false);

    /// <summary>左辺から右辺を引きます。</summary>
    /// <param name="left">左辺の値。</param>
    /// <param name="right">右辺の値。</param>
    /// <returns>左辺と右辺の差。</returns>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator -(CalculatorNumber left, CalculatorNumber right) =>
        Add(left, right, subtract: true);

    /// <summary>2つの固定小数点数を乗算します。</summary>
    /// <param name="left">左辺の値。</param>
    /// <param name="right">右辺の値。</param>
    /// <returns>小数第65位以降をゼロ方向に切り捨てた積。</returns>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator *(CalculatorNumber left, CalculatorNumber right)
    {
        // 絶対値同士を掛け、切り捨てた後に符号を適用します。
        PackedDigits a = left.Magnitude();
        PackedDigits b = right.Magnitude();

        // 積の小数部は一時的に128桁になるため、作業領域を通常の2倍にします。
        Span<byte> product = stackalloc byte[ByteCount * 2];

        product.Clear();
        for (int i = ByteCount - 1; i >= 0; i--) {
            // 左辺の2桁がゼロなら、その部分積は不要です。
            int factor = Unpack(a[i]);
            if (factor == 0) {
                continue;
            }

            // 基数100の筆算で部分積と繰り上がりを加算します。
            int carry = 0;
            for (int j = ByteCount - 1; j >= 0; j--) {
                int k = i + j + 1;
                int sum = factor * Unpack(b[j]) + Unpack(product[k]) + carry;
                product[k] = Pack(sum % 100);
                carry = sum / 100;
            }

            product[i] = Pack(carry);
        }

        // 小数第65位以降を除き、整数部の上位64桁に非ゼロの桁がないか確認します。
        ReadOnlySpan<byte> scaled = product[..^FractionBytes];
        if (scaled[..^ByteCount].ContainsAnyExcept((byte)0)) {
            throw new OverflowException();
        }

        return FromMagnitude(scaled[^ByteCount..], left.IsNegative ^ right.IsNegative);
    }

    /// <summary>左辺を右辺で割ります。</summary>
    /// <param name="left">被除数。</param>
    /// <param name="right">除数。</param>
    /// <returns>小数第65位以降をゼロ方向に切り捨てた商。</returns>
    /// <exception cref="DivideByZeroException">除数がゼロです。</exception>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber operator /(CalculatorNumber left, CalculatorNumber right) =>
        Divide(left, right, remainderOnly: false);

    /// <summary>左辺を右辺で割った余りを求めます。</summary>
    /// <param name="left">被除数。</param>
    /// <param name="right">除数。</param>
    /// <returns>商をゼロ方向に整数化したときの余り。ゼロでない場合は被除数と同じ符号になります。</returns>
    /// <exception cref="DivideByZeroException">除数がゼロです。</exception>
    public static CalculatorNumber operator %(CalculatorNumber left, CalculatorNumber right) =>
        Divide(left, right, remainderOnly: true);

    /// <summary>指定した値の整数乗を求めます。</summary>
    /// <param name="value">底。</param>
    /// <param name="exponent">−1000～1000の整数の指数。</param>
    /// <returns>小数第65位以降をゼロ方向に切り捨てた累乗の結果。</returns>
    /// <exception cref="FormatException">指数が整数でないか、指定範囲外です。</exception>
    /// <exception cref="DivideByZeroException">底がゼロで指数が負です。</exception>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber Power(CalculatorNumber value, CalculatorNumber exponent)
    {
        // 指数は−1000～1000の整数に限ります。
        BigInteger integer = exponent.AsInteger("InvalidPowerExponent");
        if (integer < -1000 || integer > 1000) {
            throw new FormatException(Messages.Get("InvalidPowerExponent"));
        }

        // 分子と分母を別々に累乗し、負の指数では両者を入れ替えて最後に一度だけ切り捨てます。
        int count = (int)BigInteger.Abs(integer);
        BigInteger units = BigInteger.Pow(value.Units, count);
        BigInteger scale = BigInteger.Pow(Scale, count);
        return integer.Sign < 0 ? FromRatio(scale, units) : FromRatio(units, scale);
    }

    /// <summary>10の補数表現のまま加算または減算します。</summary>
    /// <param name="left">左辺の値。</param>
    /// <param name="right">右辺の値。</param>
    /// <param name="subtract">true なら減算、false なら加算。</param>
    /// <returns>加算または減算の結果。</returns>
    /// <exception cref="OverflowException">演算結果が表現可能な範囲を超えています。</exception>
    private static CalculatorNumber Add(in CalculatorNumber left, in CalculatorNumber right, bool subtract)
    {
        PackedDigits result = default;

        // 減算では右辺の9の補数に初期繰り上がりの1を加え、10の補数として加算します。
        int carry = subtract ? 1 : 0;
        for (int i = ByteCount - 1; i >= 0; i--) {
            int b = Unpack(right.digits[i]);

            int sum = Unpack(left.digits[i]) + (subtract ? 99 - b : b) + carry;
            result[i] = Pack(sum % 100);
            carry = sum / 100;
        }

        // 同符号の加算または異符号の減算で、結果の符号が左辺と異なればオーバーフローです。
        var number = new CalculatorNumber(result);
        if (left.IsNegative == (right.IsNegative ^ subtract) && number.IsNegative != left.IsNegative) {
            throw new OverflowException();
        }

        return number;
    }

    /// <summary>パックBCDの筆算で商または余りを求めます。</summary>
    /// <param name="left">被除数。</param>
    /// <param name="right">除数。</param>
    /// <param name="remainderOnly">true なら整数商に対する余り、false なら小数部64桁までの商。</param>
    /// <returns>指定に応じた商または余り。</returns>
    /// <exception cref="DivideByZeroException">除数がゼロです。</exception>
    /// <exception cref="OverflowException">商を求める際に結果が表現可能な範囲を超えています。</exception>
    private static CalculatorNumber Divide(in CalculatorNumber left, in CalculatorNumber right, bool remainderOnly)
    {
        if (right.Sign == 0) {
            throw new DivideByZeroException();
        }

        PackedDigits dividend = left.Magnitude();
        PackedDigits divisor = right.Magnitude();

        // 余りを10進で2桁左に送るため、上位に1バイト余分に確保します。
        const int width = ByteCount + 1;

        Span<byte> remainder = stackalloc byte[width];
        remainder.Clear();

        Span<byte> multiples = stackalloc byte[7 * width];

        // 商を2桁（0～99）ずつ求めるため、除数の1、2、4、…、64倍を用意します。
        for (int bit = 0; bit < 7; bit++) {
            Span<byte> multiple = multiples.Slice(bit * width, width);

            // 除数の各組を bit ビット左にシフトし、基数100で繰り上げます。
            int carry = 0;
            for (int j = ByteCount - 1; j >= 0; j--) {
                int pair = (Unpack(divisor[j]) << bit) + carry;
                multiple[j + 1] = Pack(pair % 100);
                carry = pair / 100;
            }

            multiple[0] = Pack(carry);
        }

        // 商を求める場合だけ、被除数の末尾に64桁のゼロを補って小数部まで計算します。
        PackedDigits quotient = default;
        int extra = remainderOnly ? 0 : FractionBytes;

        for (int i = 0; i < ByteCount + extra; i++) {
            // 余りを100倍し、被除数の次の2桁を下ろします。
            remainder[1..].CopyTo(remainder);
            remainder[^1] = i < ByteCount ? dividend[i] : (byte)0;

            // 大きい倍数から順に引けるものを引き、商の次の2桁を求めます。
            int pair = 0;
            for (int bit = 6; bit >= 0; bit--) {
                ReadOnlySpan<byte> multiple = multiples.Slice(bit * width, width);
                if (remainder.SequenceCompareTo(multiple) >= 0) {
                    SubtractMagnitude(remainder, multiple);
                    pair += 1 << bit;
                }
            }

            // 余りだけを求める場合は、商の格納と範囲チェックを省きます。
            if (remainderOnly) {
                continue;
            }

            // 商の先頭 extra バイトは格納範囲外なので、非ゼロならオーバーフローです。
            if (i >= extra) {
                quotient[i - extra] = Pack(pair);
            }
            else if (pair != 0) {
                throw new OverflowException();
            }
        }

        // 余りの符号は被除数に従い、商の符号は両辺の符号が異なる場合に負になります。
        return remainderOnly
            ? FromMagnitude(remainder[1..], left.IsNegative)
            : FromMagnitude(quotient, left.IsNegative ^ right.IsNegative);
    }

    /// <summary>符号なしのパックBCD同士を減算し、差を被減数に書き戻します。</summary>
    /// <param name="value">被減数。減数以上の値を指定します。</param>
    /// <param name="subtrahend">被減数と同じバイト数の減数。</param>
    private static void SubtractMagnitude(Span<byte> value, ReadOnlySpan<byte> subtrahend)
    {
        int borrow = 0;
        for (int i = value.Length - 1; i >= 0; i--) {
            int difference = Unpack(value[i]) - Unpack(subtrahend[i]) - borrow;
            borrow = difference < 0 ? 1 : 0;
            value[i] = Pack(difference + borrow * 100);
        }
    }

    /// <summary>絶対値をパックBCDで取得します。</summary>
    /// <returns>符号なしの絶対値を格納した桁列。</returns>
    private PackedDigits Magnitude()
    {
        PackedDigits result = digits;
        if (IsNegative) {
            Complement(result);
        }

        return result;
    }

    /// <summary>絶対値に符号を適用して固定小数点数を作成します。</summary>
    /// <param name="magnitude">パックBCDで表した絶対値。</param>
    /// <param name="negative">負号を適用する場合は true。</param>
    /// <returns>指定した符号を適用した値。</returns>
    /// <exception cref="OverflowException">符号を適用した値が表現可能な範囲を超えています。</exception>
    private static CalculatorNumber FromMagnitude(ReadOnlySpan<byte> magnitude, bool negative)
    {
        // 絶対値がちょうど5 × 10⁶³のときは負の値だけが表現できます。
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

    /// <summary>パックBCDの値を同じ桁数の10の補数に置き換えます。</summary>
    /// <param name="value">変換対象の桁列。</param>
    private static void Complement(Span<byte> value)
    {
        int carry = 1;
        for (int i = value.Length - 1; i >= 0; i--) {
            // 各桁を9から引き、最下位から1を加えます。
            int pair = 99 - Unpack(value[i]) + carry;

            value[i] = Pack(pair % 100);
            carry = pair / 100;
        }
    }

    /// <summary>パックBCDの1バイトを整数に変換します。</summary>
    /// <param name="pair">10進2桁を格納したバイト。</param>
    /// <returns>0～99の整数。</returns>
    private static int Unpack(byte pair) => (pair >> 4) * 10 + (pair & 15);

    /// <summary>10進2桁をパックBCDの1バイトに変換します。</summary>
    /// <param name="pair">0～99の整数。</param>
    /// <returns>上位4ビットに十の位、下位4ビットに一の位を格納したバイト。</returns>
    private static byte Pack(int pair) => (byte)((pair / 10 << 4) | (pair % 10));
}
