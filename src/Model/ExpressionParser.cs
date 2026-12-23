using System.Numerics;

namespace ZCalc.Model;

internal sealed class ExpressionParser(string expression)
{
    private int position;

    public static ExpressionValue Evaluate(string expression)
    {
        var parser = new ExpressionParser(expression);
        ExpressionValue result = parser.ReadBitwiseOr(depth: 0);
        parser.SkipWhitespace();
        if (parser.position != expression.Length)
        {
            throw parser.InvalidExpression();
        }

        return result;
    }

    private ExpressionValue ReadBitwiseOr(int depth)
    {
        ExpressionValue value = ReadBitwiseXor(depth);
        while (Take('|'))
        {
            value = value.Apply('|', ReadBitwiseXor(depth));
        }

        return value;
    }

    private ExpressionValue ReadBitwiseXor(int depth)
    {
        ExpressionValue value = ReadBitwiseAnd(depth);
        while (Take('^'))
        {
            value = value.Apply('^', ReadBitwiseAnd(depth));
        }

        return value;
    }

    private ExpressionValue ReadBitwiseAnd(int depth)
    {
        ExpressionValue value = ReadSum(depth);
        while (Take('&'))
        {
            value = value.Apply('&', ReadSum(depth));
        }

        return value;
    }

    private ExpressionValue ReadSum(int depth)
    {
        ExpressionValue value = ReadProduct(depth);
        while (true)
        {
            if (Take('+'))
            {
                value = value.Apply('+', ReadProduct(depth));
            }
            else if (Take('-'))
            {
                value = value.Apply('-', ReadProduct(depth));
            }
            else
            {
                return value;
            }
        }
    }

    private ExpressionValue ReadProduct(int depth)
    {
        ExpressionValue value = ReadOperand(depth);
        while (true)
        {
            if (Take('*'))
            {
                value = value.Apply('*', ReadOperand(depth));
            }
            else if (Take('/'))
            {
                value = value.Apply('/', ReadOperand(depth));
            }
            else if (Take('%'))
            {
                value = value.Apply('%', ReadOperand(depth));
            }
            else
            {
                return value;
            }
        }
    }

    private ExpressionValue ReadOperand(int depth)
    {
        SkipWhitespace();
        int prefixStart = position;
        while (position < expression.Length && expression[position] is '+' or '-' or '~')
        {
            position++;
            SkipWhitespace();
        }

        int prefixEnd = position;
        ExpressionValue value;
        if (Take('('))
        {
            value = ReadParenthesizedExpression(depth);
        }
        else if (Take('#'))
        {
            value = ReadTemporalLiteral();
        }
        else if (position < expression.Length && char.IsAsciiLetter(expression[position]))
        {
            value = ReadFunction(depth);
        }
        else
        {
            value = ReadNumber();
        }

        for (int i = prefixEnd - 1; i >= prefixStart; i--)
        {
            value = expression[i] switch
            {
                '+' or '-' or '~' => value.ApplyPrefix(expression[i]),
                _ => value,
            };
        }

        return value;
    }

    private CalculatorNumber ReadFunction(int depth)
    {
        int start = position;
        while (position < expression.Length && char.IsAsciiLetter(expression[position]))
        {
            position++;
        }

        string name = expression[start..position].ToLowerInvariant();
        if (name is not ("sqrt" or "sin" or "cos" or "tan" or "log" or "weekday"))
        {
            throw new FormatException(Messages.Get("UnknownFunction", name));
        }

        if (!Take('('))
        {
            throw InvalidExpression();
        }

        ExpressionValue value = ReadParenthesizedExpression(depth);
        if (name == "weekday")
        {
            return value.GetWeekday();
        }

        CalculatorNumber argument = value.RequireNumber();
        return name switch
        {
            "sqrt" when argument.Sign < 0 => throw new FormatException(Messages.Get("InvalidSqrt")),
            "sqrt" => CalculatorNumber.Sqrt(argument),
            "sin" => CalculatorNumber.Sin(argument),
            "cos" => CalculatorNumber.Cos(argument),
            "tan" => CalculatorNumber.Tan(argument),
            "log" when argument.Sign <= 0 => throw new FormatException(Messages.Get("InvalidLog")),
            _ => CalculatorNumber.Log10(argument),
        };
    }

    private ExpressionValue ReadParenthesizedExpression(int depth)
    {
        if (depth >= 128)
        {
            throw new FormatException(Messages.Get("NestingLimit"));
        }

        ExpressionValue value = ReadBitwiseOr(depth + 1);
        if (!Take(')'))
        {
            throw InvalidExpression();
        }

        return value;
    }

    private ExpressionValue ReadTemporalLiteral()
    {
        string delimiter = "#";
        if (position < expression.Length && expression[position] == '#')
        {
            position++;
            delimiter = "##";
        }

        int end = expression.IndexOf(delimiter, position, StringComparison.Ordinal);
        if (end < 0)
        {
            throw InvalidExpression();
        }

        ReadOnlySpan<char> literal = expression.AsSpan(position, end - position).Trim();
        position = end + delimiter.Length;
        return ExpressionValue.ParseTemporal(literal);
    }

    private CalculatorNumber ReadNumber()
    {
        SkipWhitespace();
        if (position + 1 < expression.Length && expression[position] == '0')
        {
            int radix = char.ToLowerInvariant(expression[position + 1]) switch
            {
                'b' => 2,
                'o' => 8,
                'x' => 16,
                _ => 0,
            };

            if (radix != 0)
            {
                position += 2;
                return ReadRadixNumber(radix);
            }
        }

        int start = position;
        ReadDigits();
        bool hasDigits = position > start;

        if (position < expression.Length && expression[position] == '.')
        {
            position++;
            int fraction = position;
            ReadDigits();
            hasDigits |= position > fraction;
        }

        if (!hasDigits)
        {
            throw InvalidExpression();
        }

        return CalculatorNumber.Parse(expression[start..position]);
    }

    private CalculatorNumber ReadRadixNumber(int radix)
    {
        BigInteger numerator = BigInteger.Zero;
        BigInteger denominator = BigInteger.One;
        bool hasPoint = false;
        bool hasDigits = false;

        while (position < expression.Length)
        {
            char token = char.ToLowerInvariant(expression[position]);
            if (token == '.' && !hasPoint)
            {
                hasPoint = true;
                position++;
                continue;
            }

            if (!char.IsAsciiLetterOrDigit(token))
            {
                break;
            }

            int digit = char.IsAsciiDigit(token) ? token - '0' : token - 'a' + 10;
            if (digit >= radix)
            {
                throw new FormatException(Messages.Get("InvalidRadixDigit", position + 1, radix));
            }

            numerator = numerator * radix + digit;
            if (hasPoint)
            {
                denominator *= radix;
            }

            hasDigits = true;
            position++;
        }

        if (!hasDigits)
        {
            throw InvalidExpression();
        }

        return CalculatorNumber.FromRatio(numerator, denominator);
    }

    private void ReadDigits()
    {
        while (position < expression.Length && char.IsAsciiDigit(expression[position]))
        {
            position++;
        }
    }

    private bool Take(char token)
    {
        SkipWhitespace();
        if (position == expression.Length || expression[position] != token)
        {
            return false;
        }

        position++;
        return true;
    }

    private void SkipWhitespace()
    {
        while (position < expression.Length && char.IsWhiteSpace(expression[position]))
        {
            position++;
        }
    }

    private FormatException InvalidExpression() =>
        new(Messages.Get("InvalidExpression", position + 1));
}
