using System.Globalization;
using System.Numerics;

namespace ZCalc.Model;

internal readonly struct ExpressionValue
{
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

    private readonly CalculatorNumber number;
    private readonly DateTime? dateTime;
    private readonly TimeSpan? duration;
    private readonly CalculatorNumber[]? samples;
    private readonly bool distinctSamples;

    private ExpressionValue(CalculatorNumber number) => this.number = number;
    private ExpressionValue(DateTime dateTime) => this.dateTime = dateTime;
    private ExpressionValue(TimeSpan duration) => this.duration = duration;
    private ExpressionValue(CalculatorNumber[] samples, bool distinct)
    {
        this.samples = samples;
        distinctSamples = distinct;
        number = samples[^1];
    }

    public static ExpressionValue RandomIntegers(BigInteger min, BigInteger max, int count, bool allowRepeats)
    {
        BigInteger range = max - min;
        if (!allowRepeats && count > range + 1) {
            throw new FormatException(Messages.Get("InsufficientRandomRange"));
        }

        var swaps = allowRepeats ? null : new Dictionary<BigInteger, BigInteger>(count);
        Span<byte> buffer = stackalloc byte[range.GetByteCount(isUnsigned: true)];
        var values = new CalculatorNumber[count];
        for (int i = 0; i < count; i++) {
            int bits = (int)range.GetBitLength();
            BigInteger offset = 0;
            if (bits > 0) {
                Span<byte> bytes = buffer[..((bits + 7) / 8)];
                // 余分な上位ビットを落とし、範囲外の候補は引き直して偏りを防ぐ。
                do {
                    Random.Shared.NextBytes(bytes);
                    bytes[^1] &= (byte)(255 >> (bytes.Length * 8 - bits));
                    offset = new BigInteger(bytes, isUnsigned: true);
                } while (offset > range);
            }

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

            values[i] = CalculatorNumber.FromRatio(min + offset, 1);
        }

        return count == 1 ? new ExpressionValue(values[0]) : new ExpressionValue(values, !allowRepeats);
    }

    public static implicit operator ExpressionValue(CalculatorNumber number) => new(number);

    public static ExpressionValue ParseTemporal(ReadOnlySpan<char> literal)
    {
        if (DateTime.TryParseExact(literal, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime date)) {
            return new(date);
        }

        if (literal.Contains(':') &&
            TimeSpan.TryParseExact(literal, "c", CultureInfo.InvariantCulture, out TimeSpan span)) {
            return new(span);
        }

        throw new FormatException(Messages.Get("InvalidTemporalLiteral"));
    }

    public CalculatorNumber GetWeekday()
    {
        if (dateTime is not DateTime date) {
            throw new FormatException(Messages.Get("InvalidWeekdayArgument"));
        }

        int weekday = ((int)date.DayOfWeek + 6) % 7 + 1;
        return CalculatorNumber.FromRatio(weekday, 1);
    }

    public CalculatorNumber RequireNumber()
    {
        if (samples is not null) {
            throw new FormatException(Messages.Get("MultipleRandomValues"));
        }

        return dateTime.HasValue || duration.HasValue ? throw InvalidTemporalOperation() : number;
    }

    public ExpressionValue ApplyPrefix(char operation) => (operation, dateTime, duration) switch {
        ('+', null, _) => this,
        ('-', null, TimeSpan span) => new(-span),
        ('-', _, _) => -RequireNumber(),
        ('~', _, _) => ~RequireNumber(),
        _ => throw InvalidTemporalOperation(),
    };

    public ExpressionValue Apply(string operation, ExpressionValue right)
    {
        if (operation == "+") {
            switch (dateTime, duration, right.dateTime, right.duration) {
                case (DateTime date, _, _, TimeSpan span):
                    return AddTicks(date, span.Ticks);
                case (_, TimeSpan leftSpan, DateTime rightDate, _):
                    return AddTicks(rightDate, leftSpan.Ticks);
                case (_, TimeSpan left, _, TimeSpan rightSpan):
                    return new(left + rightSpan);
            }
        }

        if (operation == "-") {
            switch (dateTime, duration, right.dateTime, right.duration) {
                case (DateTime left, _, DateTime rightDate, _):
                    return new(left - rightDate);
                case (DateTime date, _, _, TimeSpan span):
                    return AddTicks(date, checked(-span.Ticks));
                case (_, TimeSpan leftSpan, _, TimeSpan rightSpan):
                    return new(leftSpan - rightSpan);
            }
        }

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

    public ExpressionValue ForReuse() => samples is null ? this : new(number);

    public string Format(int radix, int precision = CalculatorNumber.DefaultPrecision)
    {
        if (samples is not null) {
            // 異なる整数が表示時の丸めで同じ表示になるのを防ぐ。
            if (distinctSamples && radix == 10) {
                return string.Join(", ", samples.Select(n => n.ToExpressionLiteral()));
            }
            return string.Join(", ", samples.Select(n => radix == 10 ? n.FormatDecimal(precision) : n.ToRadixString(radix)));
        }

        if (dateTime is DateTime date) {
            return date.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        }

        if (duration is TimeSpan span) {
            return span.ToString("c", CultureInfo.InvariantCulture);
        }

        return radix == 10 ? number.FormatDecimal(precision) : number.ToRadixString(radix);
    }

    public string ToExpressionLiteral() => dateTime.HasValue || duration.HasValue
        ? $"#{Format(10)}#"
        : number.ToExpressionLiteral();

    private static ExpressionValue AddTicks(DateTime date, long ticks)
    {
        if (ticks < -date.Ticks || ticks > DateTime.MaxValue.Ticks - date.Ticks) {
            throw new OverflowException();
        }

        return new(date.AddTicks(ticks));
    }

    private static FormatException InvalidTemporalOperation() =>
        new(Messages.Get("InvalidTemporalOperation"));
}
