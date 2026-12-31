using System.Numerics;
using System.Runtime.CompilerServices;

namespace ZCalc.Model;

/// <summary>電卓の計算に使用する10進固定小数点数を表します。</summary>
/// <remarks>
/// 整数部と小数部をそれぞれ64桁で保持し、表現できる範囲は−5 × 10⁶³以上、5 × 10⁶³未満です。
/// </remarks>
internal readonly partial struct CalculatorNumber
{
    /// <summary>10進表示の既定の有効桁数。</summary>
    public const int DefaultPrecision = 50;

    /// <summary>10進表示で指定できる最大の有効桁数。</summary>
    public const int MaxPrecision = FractionalDigits;

    /// <summary>整数部と小数部をそれぞれ64桁で保持するためのバイト数。</summary>
    private const int ByteCount = 64;

    /// <summary>小数部の桁数。</summary>
    private const int FractionalDigits = 64;

    /// <summary>1ブロックあたりの基数。</summary>
    private const long BlockBase = 10_000_000_000_000_000; // 8バイト分の16桁

    /// <summary>固定小数点数を整数に変換する倍率（10⁶⁴）。</summary>
    private static readonly BigInteger Scale = BigInteger.Pow(10, FractionalDigits);

    /// <summary>128桁の10の補数表現で用いる法（10¹²⁸）。</summary>
    private static readonly BigInteger Modulus = Scale * Scale;

    /// <summary>10の補数表現で負数となる最小の符号なし整数値。</summary>
    private static readonly BigInteger Half = Modulus / 2;

    /// <summary>三角関数や対数の計算で小数部を160桁保持するための倍率。</summary>
    private static readonly BigInteger WorkScale = BigInteger.Pow(10, 160);

    /// <summary>内部値を演算用のスケールに変換する倍率（10⁹⁶）。</summary>
    private static readonly BigInteger GuardScale = WorkScale / Scale;

    /// <summary>マチンの公式で求めた円周率（演算用スケール）。</summary>
    private static readonly BigInteger Pi = 16 * ArcTanReciprocal(5) - 4 * ArcTanReciprocal(239);

    /// <summary>2の自然対数（演算用スケール）。</summary>
    private static readonly BigInteger LogTwo = LogNearOne(2 * WorkScale);

    /// <summary>10の自然対数（演算用スケール）。</summary>
    private static readonly BigInteger LogTen = NaturalLog(10 * WorkScale);

    /// <summary>パックBCD形式の10進数値を格納します。</summary>
    /// <remarks>上位桁から順に1バイトに2桁を格納します。先頭32バイトが整数部、残り32バイトが小数部です。</remarks>
    private readonly PackedDigits digits;

    /// <summary>最小単位（10⁻⁶⁴）の個数から固定小数点数を作成します。</summary>
    /// <param name="units">元の値を10⁶⁴倍した符号付き整数。</param>
    /// <exception cref="OverflowException">値が表現可能な範囲を超えています。</exception>
    private CalculatorNumber(BigInteger units)
    {
        // 内部表現の範囲を超える場合は例外をスローします。
        if (units < -Half || units >= Half) {
            throw new OverflowException();
        }

        // 内部表現の符号付き整数値を非負の範囲に変換します。
        if (units.Sign < 0) {
            units += Modulus;
        }

        // BigInteger をパックBCD形式に変換します。
        PackedDigits packed = default;
        for (int end = ByteCount; end > 0 && !units.IsZero; end -= 8) {
            // 8バイト分の整数値を取り出します。
            units = BigInteger.DivRem(units, BlockBase, out BigInteger remainder);

            // 取り出した整数値をパックBCD形式に変換します。
            long block = (long)remainder;
            for (int i = end - 1; i >= end - 8; i--) {
                int pair = (int)(block % 100);
                packed[i] = Pack(pair);
                block /= 100;
            }
        }

        digits = packed;
    }

    /// <summary>数値の符号を取得します。</summary>
    /// <value>数値が負の場合は -1、正の場合は 1、ゼロの場合は 0 を返します。</value>
    public int Sign => IsNegative ? -1 : ((ReadOnlySpan<byte>)digits).ContainsAnyExcept((byte)0) ? 1 : 0;

    /// <summary>値が負かどうかを判定します。</summary>
    /// <remarks>
    /// 10の補数表現では最上位の10進桁が5以上なら負数です。
    /// パックBCDではこの桁が先頭バイトの上位4ビットにあるため、0x50以上かどうかで判定できます。
    /// </remarks>
    private bool IsNegative => digits[0] >= 0x50;

    /// <summary>小数部を含む値全体を10⁶⁴倍した符号付き整数を取得します。</summary>
    private BigInteger Units {
        get {
            // パックBCD形式を BigInteger に変換します。
            BigInteger value = 0;
            for (int start = 0; start < ByteCount; start += 8) {
                // 8バイト分の整数値を取り出します。
                long block = 0;
                for (int i = start; i < start + 8; i++) {
                    block = block * 100 + Unpack(digits[i]);
                }

                // 取り出した整数値を BigInteger に変換します。
                value = value * BlockBase + block;
            }

            // 内部表現の符号付き整数値を元の範囲に変換します。
            return IsNegative ? value - Modulus : value;
        }
    }

    /// <summary>分子を分母で割り、固定小数点数を作成します。</summary>
    /// <param name="numerator">分子。</param>
    /// <param name="denominator">ゼロ以外の分母。</param>
    /// <returns>小数第65位以降をゼロ方向に切り捨てた商。</returns>
    public static CalculatorNumber FromRatio(BigInteger numerator, BigInteger denominator) =>
        new(numerator * Scale / denominator);

    /// <summary>値が整数であることを確認し、BigInteger に変換します。</summary>
    /// <param name="errorKey">整数でない場合に使用するメッセージのキー。</param>
    /// <returns>変換した整数。</returns>
    /// <exception cref="FormatException">小数部がゼロではありません。</exception>
    internal BigInteger AsInteger(string errorKey)
    {
        // 内部単位をスケールで割った余りがゼロでない場合は整数ではありません。
        BigInteger integer = BigInteger.DivRem(Units, Scale, out BigInteger fraction);
        if (!fraction.IsZero) {
            throw new FormatException(Messages.Get(errorKey));
        }

        return integer;
    }

    /// <summary>ニュートン法で平方根を求めます。</summary>
    /// <param name="value">平方根を求める非負の値。</param>
    /// <returns>小数第65位以降を切り捨てた平方根。</returns>
    public static CalculatorNumber Sqrt(CalculatorNumber value)
    {
        // 内部単位を取得します。
        BigInteger units = value.Units;
        if (units.IsZero) {
            return value;
        }

        // 内部単位をスケールして平方根を計算します。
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

    /// <summary>指定した角度の正弦を計算します。</summary>
    /// <param name="value">ラジアンで表した角度。</param>
    /// <returns>指定した角度の正弦。</returns>
    public static CalculatorNumber Sin(CalculatorNumber value) =>
        new(TrigonometricSeries(ReduceAngle(value.Units), firstTerm: 2) / GuardScale);

    /// <summary>指定した角度の余弦を計算します。</summary>
    /// <param name="value">ラジアンで表した角度。</param>
    /// <returns>指定した角度の余弦。</returns>
    public static CalculatorNumber Cos(CalculatorNumber value) =>
        new(TrigonometricSeries(ReduceAngle(value.Units), firstTerm: 1) / GuardScale);

    /// <summary>指定した角度の余弦がゼロの場合は正接を計算できません。</summary>
    /// <param name="value">ラジアンで表した角度。</param>
    /// <returns>指定した角度の正接。</returns>
    /// <exception cref="FormatException">余弦の計算結果がゼロです。</exception>
    public static CalculatorNumber Tan(CalculatorNumber value)
    {
        // 角度を−πからπまでの範囲に縮約します。
        BigInteger angle = ReduceAngle(value.Units);

        // 正弦を余弦で割って正接を求めます。
        BigInteger cosine = TrigonometricSeries(angle, firstTerm: 1);
        if (cosine.IsZero) {
            throw new FormatException(Messages.Get("UndefinedTangent"));
        }

        // 正弦を余弦で割って正接を求めます。
        BigInteger sine = TrigonometricSeries(angle, firstTerm: 2);
        return FromRatio(sine, cosine);
    }

    /// <summary>
    /// 数値の常用対数を計算します。
    /// </summary>
    /// <param name="value">常用対数を求める正の値。</param>
    /// <returns>指定した数値の常用対数。</returns>
    public static CalculatorNumber Log10(CalculatorNumber value) =>
        new(NaturalLog(value.Units * GuardScale) * Scale / LogTen);

    /// <summary>
    /// 角度を負のπからπまでの範囲に縮約します。
    /// </summary>
    /// <param name="units">スケール済み単位で表した角度値。</param>
    /// <returns>負のπからπまでの範囲に縮約した角度。</returns>
    private static BigInteger ReduceAngle(BigInteger units)
    {
        // 演算用のスケールに変換し、2πで割った余りを求めます。
        BigInteger angle = units * GuardScale % (2 * Pi);

        // 角度を負のπからπまでの範囲に縮約します。
        if (angle > Pi) {
            angle -= 2 * Pi;
        }
        else if (angle < -Pi) {
            angle += 2 * Pi;
        }

        return angle;
    }

    /// <summary>
    /// 指定した固定小数点形式の角度について三角関数級数を評価します。
    /// </summary>
    /// <param name="angle">級数の計算に使用する固定小数点形式の角度。</param>
    /// <param name="firstTerm">漸化式の n の初期値。1なら余弦、2なら正弦を計算します。</param>
    /// <returns>三角関数級数の累積計算結果。</returns>
    private static BigInteger TrigonometricSeries(BigInteger angle, int firstTerm)
    {
        // 角度の二乗を計算します。
        BigInteger square = Multiply(angle, angle);

        // 級数の初項を計算します。
        BigInteger term = firstTerm == 1 ? WorkScale : angle;
        BigInteger sum = term;

        // 級数を評価します。
        for (int n = firstTerm; !term.IsZero; n += 2) {
            term = -Multiply(term, square) / (n * (n + 1));
            sum += term;
        }

        return sum;
    }

    /// <summary>
    /// 指定した分母の逆数のアークタンジェントを計算します。
    /// </summary>
    /// <param name="denominator">逆数の分母。</param>
    /// <returns>指定した分母の逆数のアークタンジェント。</returns>
    private static BigInteger ArcTanReciprocal(int denominator)
    {
        // arctan(1/x) = 1/x - 1/(3x³) + 1/(5x⁵) - 1/(7x⁷) + ...。
        BigInteger power = WorkScale / denominator;
        BigInteger sum = power;
        int square = denominator * denominator;

        // 級数を評価します。
        for (int n = 3; !power.IsZero; n += 2) {
            power /= -square;
            sum += power / n;
        }

        return sum;
    }

    /// <summary>
    /// スケール済みの整数値の自然対数を計算します。
    /// </summary>
    /// <remarks>対数を評価する前に値を2の累乗で正規化し、指数による対数を加算します。</remarks>
    /// <param name="value">演算用スケールで表した正の値。</param>
    /// <returns>指定した値の自然対数。</returns>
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

    /// <summary>
    /// 1に近い固定小数点形式の値の自然対数を計算します。
    /// </summary>
    /// <remarks>1に近い値では収束が速い奇数乗べき級数を使用します。</remarks>
    /// <param name="value">評価する固定小数点形式の値。</param>
    /// <returns>固定小数点形式で表した値の自然対数。</returns>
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

    /// <summary>
    /// 2つの固定小数点形式の値を乗算し、結果を演算用スケールへ変換します。
    /// </summary>
    /// <param name="left">左側の固定小数点形式の値。</param>
    /// <param name="right">右側の固定小数点形式の値。</param>
    /// <returns>演算用スケールで表した2つの値の積。</returns>
    private static BigInteger Multiply(BigInteger left, BigInteger right) => left * right / WorkScale;

    /// <summary>1バイトに2桁をパックした構造体です。</summary>
    [InlineArray(ByteCount)]
    private struct PackedDigits
    {
        /// <summary>指定したインデックスのバイトを取得または設定します。</summary>
        private byte first;
    }
}
