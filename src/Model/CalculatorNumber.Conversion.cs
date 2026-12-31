using System.Text;

namespace ZCalc.Model;

// 数値の解析と表示形式の変換を担当します。
internal readonly partial struct CalculatorNumber
{
    /// <summary>10進数の文字列を固定小数点数に変換します。</summary>
    /// <param name="text">符号を除いた10進数。小数点と e または E による指数表記を使用できます。</param>
    /// <param name="negative">負号を適用する場合は true。</param>
    /// <returns>指数を反映し、小数第65位以降をゼロ方向に切り捨てた値。</returns>
    /// <exception cref="OverflowException">値が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber Parse(ReadOnlySpan<char> text, bool negative = false)
    {
        // 文字列の末尾に指数表記がある場合、指数を分離して計算します。
        int exponentAt = text.IndexOfAny('e', 'E');

        long exponent = 0;
        if (exponentAt >= 0) {
            // 末尾の指数表記を分離して、指数値を計算します。
            ReadOnlySpan<char> suffix = text[(exponentAt + 1)..];
            bool negativeExponent = suffix[0] == '-';
            if (suffix[0] is '+' or '-') {
                suffix = suffix[1..];
            }

            // 先頭のゼロを削除して、指数値の桁数を減らします。
            suffix = suffix.TrimStart('0');

            // 指数が11桁以上なら小数点は格納範囲の外に移るため、先頭11桁だけで判定できます。
            foreach (char digit in suffix[..Math.Min(suffix.Length, 11)]) {
                exponent = exponent * 10 + digit - '0';
            }

            // 負の指数の場合、指数値を負にします。
            exponent = negativeExponent ? -exponent : exponent;
            text = text[..exponentAt];
        }

        // 指数を反映し、最上位を0としたときの先頭の数字の格納位置を求めます。
        int point = text.IndexOf('.');
        long position = IntegerBytes * 2L - (point < 0 ? text.Length : point) - exponent;
        PackedDigits magnitude = default;
        foreach (char digit in text) {
            // 小数点は無視します。
            if (digit == '.') {
                continue;
            }

            // 小数第65位以降は切り捨てます。
            if (position >= ByteCount * 2) {
                break;
            }

            // 0以外の桁はBCD形式に変換して、対応する位置に格納します。
            if (digit != '0') {
                // 整数部の上限64桁を超える位置に非ゼロの桁があります。
                if (position < 0) {
                    throw new OverflowException();
                }

                // 偶数位置は上位4ビット、奇数位置は下位4ビットに格納します。
                int index = (int)position;
                magnitude[index / 2] |= (byte)((digit - '0') << (4 * (1 - index % 2)));
            }
            position++;
        }

        // 絶対値に符号を適用します。
        return FromMagnitude(magnitude, negative);
    }

    /// <summary>
    /// テキストで表された2進数、8進数、または16進数を解析します。
    /// </summary>
    /// <param name="text">0b、0o、0x のいずれかで始まる符号なしの数値。</param>
    /// <param name="negative">解析した絶対値に負号を適用するかどうか。</param>
    /// <param name="position">無効な桁を報告する際に使用する開始文字位置。</param>
    /// <returns>10進固定小数点数に変換し、小数第65位以降をゼロ方向に切り捨てた値。</returns>
    /// <exception cref="FormatException">指定した基数では無効な桁がテキストに含まれています。</exception>
    /// <exception cref="OverflowException">値が表現可能な範囲を超えています。</exception>
    public static CalculatorNumber ParseRadix(string text, bool negative, int position)
    {
        // 基数を決定します。プレフィックスが '0b'、'0o'、または '0x' の場合、それぞれ 2、8、16 進数として扱います。
        int radix = char.ToLowerInvariant(text[1]) switch { 'b' => 2, 'o' => 8, _ => 16 };
        PackedDigits magnitude = default;
        int point = text.Length;

        // 小数部は後ろから計算するため、先に左から検査して最初の不正な桁を報告します。
        for (int i = 2; i < text.Length; i++) {
            // 小数点の位置を記録します。
            if (text[i] == '.') {
                point = i;
            }
            else if (Digit(text[i]) >= radix) {
                throw new FormatException(Messages.Get("InvalidRadixDigit", position + i, radix));
            }
        }

        // 整数部は先頭から「現在の値 × 基数 ＋ 次の桁」を繰り返します。
        for (int i = 2; i < point; i++) {
            if (MultiplyAdd(magnitude[..IntegerBytes], radix, Digit(text[i])) != 0) {
                throw new OverflowException();
            }
        }

        // 小数部は末尾から「（桁の値 ＋ 現在の小数部）÷ 基数」を繰り返します。
        for (int i = text.Length - 1; i > point; i--) {
            DivideSmall(magnitude[IntegerBytes..], radix, Digit(text[i]));
        }

        // 絶対値に符号を適用します。
        return FromMagnitude(magnitude, negative);
    }

    /// <summary>
    /// 現在の数値を既定の有効桁数で10進文字列に変換します。
    /// </summary>
    /// <returns>数値の10進文字列表現。</returns>
    public override string ToString() => FormatDecimal(DefaultPrecision);

    /// <summary>
    /// 数値を10進数の式リテラルとして書式設定します。
    /// </summary>
    /// <returns>内部の全桁を丸めずに表した10進文字列。</returns>
    public string ToExpressionLiteral() => FormatDecimal(MaxPrecision * 2);

    /// <summary>
    /// 数値を指定した精度で10進文字列に変換します。
    /// </summary>
    /// <param name="precision">変換する際の有効桁数。</param>
    /// <returns>指定した有効桁数に丸めた10進文字列。ちょうど中間の値は偶数側に丸めます。</returns>
    /// <exception cref="ArgumentOutOfRangeException">有効桁数が1未満です。</exception>
    public string FormatDecimal(int precision)
    {
        // 符号と分けて絶対値を変換します。
        PackedDigits magnitude = Magnitude();

        // BCD 形式の各桁を文字列に変換します。各バイトは 2 桁の BCD を表すため、ByteCount * 2 の長さの文字列を作成します。
        Span<char> text = stackalloc char[ByteCount * 2];
        for (int i = 0; i < ByteCount; i++) {
            text[2 * i] = (char)('0' + (magnitude[i] >> 4));
            text[2 * i + 1] = (char)('0' + (magnitude[i] & 15));
        }

        // 有効桁数の下限を確認します。
        if (precision < 1) {
            throw new ArgumentOutOfRangeException(nameof(precision));
        }

        // 指定した有効桁数が格納桁数より少ない場合は偶数丸めを行います。
        if (precision < text.Length) {
            RoundToEven(text, precision);
        }

        // 整数部の先頭と小数部の末尾から不要なゼロを取り除きます。
        ReadOnlySpan<char> integer = text[..(IntegerBytes * 2)].TrimStart('0');
        ReadOnlySpan<char> fraction = text[(IntegerBytes * 2)..].TrimEnd('0');
        if (integer.IsEmpty) {
            integer = "0";
        }

        // 数値の符号を考慮して、最終的な文字列を構築します。
        return string.Concat(IsNegative ? "-" : "", integer, fraction.IsEmpty ? "" : ".", fraction);
    }

    /// <summary>
    /// 現在の数値を指定した基数のプレフィックス付き文字列へ変換します。
    /// </summary>
    /// <param name="radix">使用する基数。2は2進数、8は8進数、16は16進数です。</param>
    /// <returns>整数部は全桁を表示し、小数部を省略した場合は末尾に「…」を付けた文字列。</returns>
    /// <exception cref="ArgumentOutOfRangeException">基数が2、8、または16ではありません。</exception>
    public string ToRadixString(int radix)
    {
        // 基数に応じて、対応するプレフィックスと小数部の桁数制限を設定します。
        const string alphabet = "0123456789ABCDEF";
        (string prefix, int digitLimit) = radix switch {
            2 => ("0b", 96),
            8 => ("0o", 32),
            16 => ("0x", 24),
            _ => throw new ArgumentOutOfRangeException(nameof(radix)),
        };

        // 符号と分けて絶対値を変換します。
        PackedDigits magnitude = Magnitude();
        Span<byte> integer = magnitude[..IntegerBytes];
        Span<byte> fraction = magnitude[IntegerBytes..];
        Span<char> buffer = stackalloc char[IntegerBytes * 8];
        int start = buffer.Length;
        // 整数部を基数で割り、余りを下位桁から順に格納します。
        do {
            buffer[--start] = alphabet[DivideSmall(integer, radix)];
        } while (integer.ContainsAnyExcept((byte)0));

        // 負数では基数のプレフィックスの前に負号を付けます。
        var result = new StringBuilder();
        if (IsNegative) {
            result.Append('-');
        }

        // 整数部の文字列を追加します。
        result.Append(prefix).Append(buffer[start..]);
        if (fraction.ContainsAnyExcept((byte)0)) {
            result.Append('.');
            int significant = 0;

            // 小数部は最初の非ゼロ桁から表示桁数を数えます。
            while (fraction.ContainsAnyExcept((byte)0)) {
                // 有効桁数が指定された制限に達した場合、末尾に省略記号を追加して終了します。
                if (significant == digitLimit) {
                    result.Append('…');
                    break;
                }

                // 小数部に基数を掛け、整数部への繰り上がりを次の桁とします。
                int digit = MultiplyAdd(fraction, radix);
                result.Append(alphabet[digit]);
                if (digit != 0 || significant > 0) {
                    significant++;
                }
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// 数字または16進数の文字を数値へ変換します。
    /// </summary>
    /// <remarks>ASCII文字A～Fおよびa～fは、それぞれ10～15の値になります。</remarks>
    /// <param name="token">変換するASCII数字または16進数の文字。</param>
    /// <returns>文字の数値。</returns>
    private static int Digit(char token) =>
        char.IsAsciiDigit(token) ? token - '0' : char.ToLowerInvariant(token) - 'a' + 10;

    /// <summary>パックBCDの値に整数を掛け、加算した結果を元の領域に書き戻します。</summary>
    /// <param name="value">上位桁から並べたパックBCDの値。</param>
    /// <param name="factor">乗数。</param>
    /// <param name="carry">積に加える値。</param>
    /// <returns>格納領域の上位にあふれた繰り上がり。</returns>
    private static int MultiplyAdd(Span<byte> value, int factor, int carry = 0)
    {
        for (int i = value.Length - 1; i >= 0; i--) {
            int next = Unpack(value[i]) * factor + carry;
            value[i] = Pack(next % 100);
            carry = next / 100;
        }

        return carry;
    }

    /// <summary>パックBCDの値を上位から2桁ずつ割り、商を元の領域に書き戻します。</summary>
    /// <param name="value">上位桁から並べたパックBCDの値。</param>
    /// <param name="divisor">除数。</param>
    /// <param name="remainder">上位から引き継ぐ余り。小数部の変換では整数部に相当する桁の値。</param>
    /// <returns>最下位まで割った後の余り。</returns>
    private static int DivideSmall(Span<byte> value, int divisor, int remainder = 0)
    {
        for (int i = 0; i < value.Length; i++) {
            int next = remainder * 100 + Unpack(value[i]);
            value[i] = Pack(next / divisor);
            remainder = next % divisor;
        }

        return remainder;
    }

    /// <summary>
    /// 10進数の桁列を指定した有効桁数に丸めます。
    /// </summary>
    /// <remarks>ちょうど中間の値は偶数側に丸め、保持しない桁はすべて0に置き換えます。</remarks>
    /// <param name="text">丸める10進桁を格納した文字列。</param>
    /// <param name="precision">保持する有効10進桁数。</param>
    private static void RoundToEven(Span<char> text, int precision)
    {
        // 先頭のゼロをスキップして、最初の有効桁の位置を見つけます。
        int first = text.IndexOfAnyExcept('0');
        int cut = first + precision;
        if (first < 0 || cut >= text.Length) {
            // 値がゼロの場合や、指定した桁数に収まる場合は丸めません。
            return;
        }

        // 最初に捨てる桁が5で後続がすべて0なら、残す末尾の桁が奇数のときだけ繰り上げます。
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
}
