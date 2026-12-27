using System.Numerics;
using System.Text;
using Bnf;
using Ebnf;

namespace ZCalc.Model;

internal static class ExpressionParser
{
    private static readonly EbnfByteParser Parser = CreateParser();

    private static EbnfByteParser CreateParser()
    {
        using var stream = typeof(ExpressionParser).Assembly.GetManifestResourceStream("ZCalc.Expression.ebnf")
            ?? throw new InvalidOperationException("Missing expression grammar.");
        using var reader = new StreamReader(stream);
        var parser = new EbnfByteParser(EbnfParser.Parse(reader.ReadToEnd()));
        parser.RegisterSpecialSequenceMatcher("ws", input => {
            int offset = 0;
            while (offset < input.Length &&
                   Rune.DecodeFromUtf8(input.Span[offset..], out Rune rune, out int size) == System.Buffers.OperationStatus.Done &&
                   Rune.IsWhiteSpace(rune)) {
                offset += size;
            }

            return offset;
        });
        parser.RegisterSpecialSequenceMatcher("digits", input => MatchRun(input.Span, char.IsAsciiDigit));
        parser.RegisterSpecialSequenceMatcher("letters", input => MatchRun(input.Span, char.IsAsciiLetter));
        parser.RegisterSpecialSequenceMatcher("alnum", input => MatchRun(input.Span, char.IsAsciiLetterOrDigit));
        parser.RegisterSpecialSequenceMatcher("literal", input => input.Span.IndexOf((byte)'#'));
        return parser;
    }

    private static int MatchRun(ReadOnlySpan<byte> input, Func<char, bool> matches)
    {
        int length = 0;
        while (length < input.Length && matches((char)input[length])) {
            length++;
        }

        return length == 0 ? -1 : length;
    }

    public static ExpressionValue Evaluate(string expression)
    {
        // 構文木を作る前に過剰な入れ子を拒否する。
        int depth = 0;
        foreach (char c in expression) {
            if (c == '(' && ++depth > 128) {
                throw new FormatException(Messages.Get("NestingLimit"));
            }

            if (c == ')') {
                depth--;
            }
        }

        byte[] source = Encoding.UTF8.GetBytes(expression);
        var root = Parser.Parse("root", source, out int offset);
        if (root is null) {
            throw new FormatException(Messages.Get("InvalidExpression", Position(source, offset)));
        }

        return EvaluateNode(root.Children[0]);
    }

    private static int Position(ReadOnlySpan<byte> source, int offset) =>
        Encoding.UTF8.GetCharCount(source[..offset]) + 1;

    private static ExpressionValue EvaluateNode(BnfByteMatch node)
    {
        var children = node.Children;
        switch (node.RuleName) {
            case "expression" or "xor" or "and" or "sum" or "product":
                ExpressionValue result = EvaluateNode(children[0]);
                for (int i = 1; i < children.Count; i += 2) {
                    result = result.Apply(children[i].Value[0], EvaluateNode(children[i + 1]));
                }

                return result;
            case "operand":
                // 10の補数の最小値は正の絶対値を格納できないため、直前の負号を先に適用する。
                var atom = children[^1];
                int prefix = children.Count - 2;
                bool negative = prefix >= 0 && children[prefix].Value == "-" &&
                    atom.RuleName is "decimal" or "radix";
                if (negative) {
                    prefix--;
                }

                ExpressionValue value = atom.RuleName switch {
                    "decimal" => CalculatorNumber.Parse(atom.Value, negative),
                    "radix" => CalculatorNumber.ParseRadix(atom.Value, negative, Position(atom.Source.Span, atom.Offset)),
                    _ => EvaluateNode(atom),
                };
                for (int i = prefix; i >= 0; i--) {
                    value = value.ApplyPrefix(children[i].Value[0]);
                }

                return value;
            case "group":
                return EvaluateNode(children[0]);
            case "call":
                return EvaluateFunction(children[0].Value.ToLowerInvariant(), children[1]);
            case "random":
                return EvaluateRandom(node[">expression"]);
            case "temporal":
                return ExpressionValue.ParseTemporal(node.Value.AsSpan().Trim('#').Trim());
            default:
                throw new InvalidOperationException(node.RuleName);
        }
    }

    private static ExpressionValue EvaluateFunction(string name, BnfByteMatch argumentNode)
    {
        if (name is not ("sqrt" or "sin" or "cos" or "tan" or "log" or "weekday")) {
            throw new FormatException(Messages.Get("UnknownFunction", name));
        }

        ExpressionValue value = EvaluateNode(argumentNode);
        if (name == "weekday") {
            return value.GetWeekday();
        }

        CalculatorNumber argument = value.RequireNumber();
        return name switch {
            "sqrt" when argument.Sign < 0 => throw new FormatException(Messages.Get("InvalidSqrt")),
            "sqrt" => CalculatorNumber.Sqrt(argument),
            "sin" => CalculatorNumber.Sin(argument),
            "cos" => CalculatorNumber.Cos(argument),
            "tan" => CalculatorNumber.Tan(argument),
            "log" when argument.Sign <= 0 => throw new FormatException(Messages.Get("InvalidLog")),
            _ => CalculatorNumber.Log10(argument),
        };
    }

    private static ExpressionValue EvaluateRandom(BnfByteMatchList arguments)
    {
        BigInteger Integer(int index) => EvaluateNode(arguments[index]).RequireNumber().AsInteger("InvalidRandom");

        BigInteger min = Integer(0);
        BigInteger max = Integer(1);
        BigInteger count = arguments.Count >= 3 ? Integer(2) : 1;
        if (min > max || count < 1 || count > 10000) {
            throw new FormatException(Messages.Get("InvalidRandom"));
        }

        BigInteger repeat = arguments.Count == 4
            ? EvaluateNode(arguments[3]).RequireNumber().AsInteger("InvalidRandomRepeat")
            : BigInteger.One;
        if (!repeat.IsZero && !repeat.IsOne) {
            throw new FormatException(Messages.Get("InvalidRandomRepeat"));
        }

        return ExpressionValue.RandomIntegers(min, max, (int)count, repeat.IsOne);
    }
}
