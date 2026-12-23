using System.Globalization;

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

    private ExpressionValue(CalculatorNumber number) => this.number = number;
    private ExpressionValue(DateTime dateTime) => this.dateTime = dateTime;
    private ExpressionValue(TimeSpan duration) => this.duration = duration;

    public static implicit operator ExpressionValue(CalculatorNumber number) => new(number);

    public static ExpressionValue ParseTemporal(ReadOnlySpan<char> literal)
    {
        if (DateTime.TryParseExact(literal, DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime date))
        {
            return new(date);
        }

        if (literal.Contains(':') &&
            TimeSpan.TryParseExact(literal, "c", CultureInfo.InvariantCulture, out TimeSpan span))
        {
            return new(span);
        }

        throw new FormatException(Messages.Get("InvalidTemporalLiteral"));
    }

    public CalculatorNumber GetWeekday()
    {
        if (dateTime is not DateTime date)
        {
            throw new FormatException(Messages.Get("InvalidWeekdayArgument"));
        }

        int weekday = ((int)date.DayOfWeek + 6) % 7 + 1;
        return CalculatorNumber.FromRatio(weekday, 1);
    }

    public CalculatorNumber RequireNumber() =>
        dateTime.HasValue || duration.HasValue ? throw InvalidTemporalOperation() : number;

    public ExpressionValue ApplyPrefix(char operation) => (operation, dateTime, duration) switch
    {
        ('+', null, _) => this,
        ('-', null, TimeSpan span) => new(-span),
        ('-', _, _) => -RequireNumber(),
        ('~', _, _) => ~RequireNumber(),
        _ => throw InvalidTemporalOperation(),
    };

    public ExpressionValue Apply(char operation, ExpressionValue right)
    {
        if (operation == '+')
        {
            switch (dateTime, duration, right.dateTime, right.duration)
            {
                case (DateTime date, _, _, TimeSpan span):
                    return AddTicks(date, span.Ticks);
                case (_, TimeSpan leftSpan, DateTime rightDate, _):
                    return AddTicks(rightDate, leftSpan.Ticks);
                case (_, TimeSpan left, _, TimeSpan rightSpan):
                    return new(left + rightSpan);
            }
        }

        if (operation == '-')
        {
            switch (dateTime, duration, right.dateTime, right.duration)
            {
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
        return operation switch
        {
            '+' => leftNumber + rightNumber,
            '-' => leftNumber - rightNumber,
            '*' => leftNumber * rightNumber,
            '/' => leftNumber / rightNumber,
            '%' => leftNumber % rightNumber,
            '&' => leftNumber & rightNumber,
            '^' => leftNumber ^ rightNumber,
            '|' => leftNumber | rightNumber,
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    public string Format(int radix)
    {
        if (dateTime is DateTime date)
        {
            return date.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        }

        if (duration is TimeSpan span)
        {
            return span.ToString("c", CultureInfo.InvariantCulture);
        }

        return radix == 10 ? number.ToString() : number.ToRadixString(radix);
    }

    public string ToExpressionLiteral() => dateTime.HasValue || duration.HasValue
        ? $"#{Format(10)}#"
        : number.ToExpressionLiteral();

    private static ExpressionValue AddTicks(DateTime date, long ticks)
    {
        if (ticks < -date.Ticks || ticks > DateTime.MaxValue.Ticks - date.Ticks)
        {
            throw new OverflowException();
        }

        return new(date.AddTicks(ticks));
    }

    private static FormatException InvalidTemporalOperation() =>
        new(Messages.Get("InvalidTemporalOperation"));
}
