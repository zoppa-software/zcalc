using System.Globalization;
using System.Numerics;

namespace ZCalc.Model;

/// <summary>数値、日時、経過時間、または複数の乱数からなる評価結果を表します。</summary>
internal readonly struct ExpressionValue
{
    /// <summary>日時の解析に使用するフォーマットの一覧です。</summary>
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF",
        "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
        "yyyy/M/d",
        "yyyy/M/d HH:mm",
        "yyyy/M/d HH:mm:ss.FFFFFFF",
        "yyyy/M/d'T'HH:mm",
        "yyyy/M/d'T'HH:mm:ss.FFFFFFF",
    ];

    /// <summary>数値としての評価結果です。</summary>
    private readonly CalculatorNumber number;

    /// <summary>日時としての評価結果です。</summary>
    private readonly DateTime? dateTime;

    /// <summary>経過時間としての評価結果です。</summary>
    private readonly TimeSpan? duration;

    /// <summary>乱数生成で得られたサンプルの一覧です。</summary>
    private readonly CalculatorNumber[]? samples;

    /// <summary>非復元抽出の場合は <see langword="true"/> です。</summary>
    private readonly bool distinctSamples;


    /// <summary>数値としての評価結果を持つインスタンスを作成します。</summary>
    private ExpressionValue(CalculatorNumber number) => this.number = number;

    /// <summary>日時としての評価結果を持つインスタンスを作成します。</summary>
    private ExpressionValue(DateTime dateTime) => this.dateTime = dateTime;

    /// <summary>経過時間としての評価結果を持つインスタンスを作成します。</summary>
    private ExpressionValue(TimeSpan duration) => this.duration = duration;

    /// <summary>乱数生成で得られたサンプルを持つインスタンスを作成します。</summary>
    /// <param name="samples">サンプルの一覧です。</param>
    /// <param name="distinct">非復元抽出の場合は <see langword="true"/> です。</param>
    private ExpressionValue(CalculatorNumber[] samples, bool distinct)
    {
        this.samples = samples;
        distinctSamples = distinct;
        number = samples[^1];
    }

    /// <summary>数値を暗黙的に ExpressionValue に変換します。</summary>
    public static implicit operator ExpressionValue(CalculatorNumber number) => new(number);

    /// <summary>文字列リテラルを解析して日時または経過時間の ExpressionValue を作成します。</summary>
    /// <param name="literal">解析する文字列リテラルです。</param>
    /// <returns>解析結果の ExpressionValue です。</returns>
    public static ExpressionValue ParseTemporal(ReadOnlySpan<char> literal)
    {
        // まず、カルチャに依存しない所定の書式で日時として解析する。
        if (DateTime.TryParseExact(literal, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime date)) {
            return new(date);
        }

        // 日時に該当せずコロンを含む場合は、標準の c 書式で経過時間として解析する。
        if (literal.Contains(':') &&
            TimeSpan.TryParseExact(literal, "c", CultureInfo.InvariantCulture, out TimeSpan span)) {
            return new(span);
        }

        // どちらとしても解析できなかった場合は例外を投げる。
        throw new FormatException(Messages.Get("InvalidTemporalLiteral"));
    }

    /// <summary>乱数生成で得られた整数のサンプルを持つインスタンスを作成します。</summary>
    /// <param name="min">生成する乱数の最小値です。</param>
    /// <param name="max">生成する乱数の最大値です。</param>
    /// <param name="count">生成する乱数の個数です。</param>
    /// <param name="allowRepeats">乱数の重複を許す場合は <see langword="true"/> です。</param>
    public static ExpressionValue RandomIntegers(BigInteger min, BigInteger max, int count, bool allowRepeats)
    {
        // 両端を含む抽選範囲を求め、非復元抽出に必要な候補数があるか確認する。
        BigInteger range = max - min;
        if (!allowRepeats && count > range + 1) {
            throw new FormatException(Messages.Get("InsufficientRandomRange"));
        }

        // 非復元抽出では、候補を入れ替えた位置だけを辞書に記録する。
        var swaps = allowRepeats ? null : new Dictionary<BigInteger, BigInteger>(count);

        // 最初の抽選範囲に必要なバイト数分のバッファを確保する。
        Span<byte> buffer = stackalloc byte[range.GetByteCount(isUnsigned: true)];

        // 乱数生成の結果を格納する配列を準備する。
        var values = new CalculatorNumber[count];
        for (int i = 0; i < count; i++) {
            // 抽選範囲内の候補位置を求める。候補が 1 個なら位置は 0 とする。
            int bits = (int)range.GetBitLength();
            BigInteger offset = 0;
            if (bits > 0) {
                // 必要なビット数に応じてバッファを切り出す。
                Span<byte> bytes = buffer[..((bits + 7) / 8)];

                // 余分な上位ビットを落とし、範囲外の候補は引き直して偏りを防ぐ。
                do {
                    Random.Shared.NextBytes(bytes);
                    bytes[^1] &= (byte)(255 >> (bytes.Length * 8 - bits));
                    offset = new BigInteger(bytes, isUnsigned: true);
                } while (offset > range);
            }

            // 重複を許さない場合は部分 Fisher–Yates 法で選択位置を調整する。
            if (swaps is not null) {
                // 部分 Fisher–Yates 法。選んだ位置に末尾の候補を移し、抽選範囲を縮める。
                BigInteger selected = swaps.GetValueOrDefault(offset, offset);
                if (offset != range) {
                    swaps[offset] = swaps.GetValueOrDefault(range, range);
                }
                swaps.Remove(range);
                range--;
                offset = selected;
            }

            // 選んだ候補位置を下限に加え、整数の評価値として格納する。
            values[i] = CalculatorNumber.FromRatio(min + offset, 1);
        }

        // 1 個なら数値として、複数なら抽選順の一覧として返す。
        return count == 1 ? new ExpressionValue(values[0]) : new ExpressionValue(values, !allowRepeats);
    }

    /// <summary>曜日を取得します。</summary>
    /// <returns>曜日を表す数値です。月曜日が 1 で日曜日が 7 です。</returns>
    public CalculatorNumber GetWeekday()
    {
        // 日時が設定されていない場合は例外を投げる。
        if (dateTime is not DateTime date) {
            throw new FormatException(Messages.Get("InvalidWeekdayArgument"));
        }

        // 曜日を計算する。月曜日を 1 として日曜日を 7 とする。
        int weekday = ((int)date.DayOfWeek + 6) % 7 + 1;
        return CalculatorNumber.FromRatio(weekday, 1);
    }

    /// <summary>数値を取得します。複数の乱数、日時、経過時間を保持している場合は例外を投げます。</summary>
    /// <returns>保持している数値です。</returns>
    public CalculatorNumber RequireNumber()
    {
        // 複数の乱数をまとめた値は、単一の数値を求める演算では書式エラーにする。
        if (samples is not null) {
            throw new FormatException(Messages.Get("MultipleRandomValues"));
        }

        // 日時や経過時間が設定されている場合は例外を投げる。
        return dateTime.HasValue || duration.HasValue ? throw InvalidTemporalOperation() : number;
    }

    /// <summary>単項演算を適用します。</summary>
    /// <param name="operation">適用する演算子です。</param>
    /// <returns>演算結果の ExpressionValue です。</returns>
    public ExpressionValue ApplyPrefix(char operation) => (operation, dateTime, duration) switch {
        ('+', null, _) => this,
        ('-', null, TimeSpan span) => new(-span),
        ('-', _, _) => -RequireNumber(),
        ('~', _, _) => ~RequireNumber(),
        _ => throw InvalidTemporalOperation(),
    };

    /// <summary>二項演算を適用します。</summary>
    /// <param name="operation">適用する演算子です。</param>
    /// <param name="right">右辺の ExpressionValue です。</param>
    /// <returns>演算結果の ExpressionValue です。</returns>
    public ExpressionValue Apply(string operation, ExpressionValue right)
    {
        if (operation == "+") {
            switch (dateTime, duration, right.dateTime, right.duration) {
                case (DateTime date, _, _, TimeSpan span):
                    // 左辺が日時で右辺が経過時間の場合は日時に経過時間を加算する。
                    return AddTicks(date, span.Ticks);

                case (_, TimeSpan leftSpan, DateTime rightDate, _):
                    // 左辺が経過時間で右辺が日時の場合は日時に経過時間を加算する。
                    return AddTicks(rightDate, leftSpan.Ticks);

                case (_, TimeSpan left, _, TimeSpan rightSpan):
                    // 左辺が経過時間で右辺が経過時間の場合は経過時間同士を加算する。
                    return new(left + rightSpan);
            }
        }

        if (operation == "-") {
            switch (dateTime, duration, right.dateTime, right.duration) {
                case (DateTime left, _, DateTime rightDate, _):
                    // 左辺が日時で右辺が日時の場合は経過時間を計算する。
                    return new(left - rightDate);

                case (DateTime date, _, _, TimeSpan span):
                    // 左辺が日時で右辺が経過時間の場合は日時から経過時間を減算する。
                    return AddTicks(date, checked(-span.Ticks));

                case (_, TimeSpan leftSpan, _, TimeSpan rightSpan):
                    // 左辺が経過時間で右辺が経過時間の場合は経過時間同士を減算する。
                    return new(leftSpan - rightSpan);
            }
        }

        // 日時や経過時間として処理できなかった演算では、両辺に数値を要求する。
        CalculatorNumber leftNumber = RequireNumber();
        CalculatorNumber rightNumber = right.RequireNumber();
        return operation switch {
            "+" => leftNumber + rightNumber,
            "-" => leftNumber - rightNumber,
            "*" => leftNumber * rightNumber,
            "/" => leftNumber / rightNumber,
            "%" => leftNumber % rightNumber,
            "&" => leftNumber & rightNumber,
            "^" => leftNumber ^ rightNumber,
            "|" => leftNumber | rightNumber,
            "<<" => CalculatorNumber.Shift(leftNumber, rightNumber, left: true),
            ">>" => CalculatorNumber.Shift(leftNumber, rightNumber, left: false),
            "**" => CalculatorNumber.Power(leftNumber, rightNumber),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    /// <summary>
    /// 評価結果を種類に応じた表示用の文字列に変換します。
    /// </summary>
    /// <param name="radix">数値の表示に使う基数。</param>
    /// <param name="precision">丸めを行う 10 進表示で使う有効桁数。</param>
    /// <returns>画面表示用の文字列。</returns>
    public string Format(int radix, int precision = CalculatorNumber.DefaultPrecision)
    {
        // 複数の乱数は抽選順にカンマで区切って表示する。
        if (samples is not null) {
            // 非復元抽出の 10 進表示は全桁を出し、丸めで異なる整数が同じ表示になるのを防ぐ。
            if (distinctSamples && radix == 10) {
                return string.Join(", ", samples.Select(n => n.ToExpressionLiteral()));
            }
            return string.Join(", ", samples.Select(n => radix == 10 ? n.FormatDecimal(precision) : n.ToRadixString(radix)));
        }

        // 日時は年月日と時分秒を表示し、必要に応じて秒の小数部を付ける。
        if (dateTime is DateTime date) {
            return date.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        }

        // 経過時間は標準の c 書式で表示する。
        if (duration is TimeSpan span) {
            return span.ToString("c", CultureInfo.InvariantCulture);
        }

        // 単一の数値を指定の基数で表示し、10 進表示では指定の有効桁数に丸める。
        return radix == 10 ? number.FormatDecimal(precision) : number.ToRadixString(radix);
    }

    /// <summary>
    /// ans で再利用する値を取得します。
    /// 複数の乱数は、最後に生成した値を単一の数値として返します。
    /// </summary>
    /// <returns>再利用する評価値。</returns>
    public ExpressionValue ForReuse() => samples is null ? this : new(number);

    /// <summary>
    /// 数式に再入力できる文字列を取得します。日時と経過時間は # で囲み、複数の乱数の場合は最後の値を使います。
    /// </summary>
    /// <returns>再入力用のリテラル。</returns>
    public string ToExpressionLiteral() => dateTime.HasValue || duration.HasValue
        ? $"#{Format(10)}#"
        : number.ToExpressionLiteral();

    /// <summary>
    /// 日時に指定されたティック数を加算し、表現できる範囲を超える場合はオーバーフローとします。
    /// </summary>
    /// <param name="date">加算前の日時。</param>
    /// <param name="ticks">加算するティック数。負の値は日時を過去に移動します。</param>
    /// <returns>加算後の日時を保持する評価値。</returns>
    private static ExpressionValue AddTicks(DateTime date, long ticks)
    {
        if (ticks < -date.Ticks || ticks > DateTime.MaxValue.Ticks - date.Ticks) {
            throw new OverflowException();
        }

        return new(date.AddTicks(ticks));
    }

    /// <summary>
    /// 日時や経過時間に対応していない演算を表す書式例外を作成します。
    /// </summary>
    /// <returns>エラーメッセージを含む書式例外。</returns>
    private static FormatException InvalidTemporalOperation() =>
        new(Messages.Get("InvalidTemporalOperation"));
}
