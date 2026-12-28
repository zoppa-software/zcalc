using System.Numerics;
using System.Text;
using Bnf;
using Ebnf;

namespace ZCalc.Model;

/// <summary>EBNF 文法で数式を解析し、構文木を評価します。</summary>
internal static class ExpressionParser
{
    /// <summary>数式の解析に再利用する EBNF パーサーを保持します。</summary>
    private static readonly EbnfByteParser Parser = CreateParser();

    /// <summary>数式を評価します。</summary>
    /// <param name="expression">評価する数式の文字列</param>
    /// <param name="previousResult">ans の参照先となる直前の計算結果。参照できる結果がなければ <see langword="null"/>。</param>
    /// <returns>評価結果の値</returns>
    public static ExpressionValue Evaluate(string expression, ExpressionValue? previousResult = null)
    {
        // 構文解析の前に括弧の深さを数え、128 段を超える入力を拒否する。
        int depth = 0;
        foreach (char c in expression) {
            if (c == '(' && ++depth > 128) {
                throw new FormatException(Messages.Get("NestingLimit"));
            }
            if (c == ')') {
                depth--;
            }
        }

        // 入力を UTF-8 に変換して root 規則で照合し、構文エラーの位置を文字位置に変換する。
        byte[] source = Encoding.UTF8.GetBytes(expression);
        var root = Parser.Parse("root", source, out int offset);
        if (root is null) {
            throw new FormatException(Messages.Get("InvalidExpression", Position(source, offset)));
        }

        // root の直下にある数式ノードを評価する。
        return EvaluateNode(root.Children[0], previousResult);
    }

    /// <summary>構文木のノードを評価します。</summary>
    /// <param name="node">評価する構文木のノード</param>
    /// <param name="previousResult">ans の参照先となる直前の計算結果。参照できる結果がなければ <see langword="null"/>。</param>
    /// <returns>評価結果の値</returns>
    private static ExpressionValue EvaluateNode(BnfByteMatch node, ExpressionValue? previousResult)
    {
        // 演算のない階層と括弧の内側へ、再帰呼び出しを増やさずに移動する。
        while (node.Children.Count == 1 &&
            (node.RuleName is "expression" or "xor" or "and" or "shift" or "sum" or "product" or "power" or "group" ||
             (node.RuleName == "operand" && node.Children[0].RuleName == "group"))) {
            node = node.Children[0];
        }

        var children = node.Children;
        switch (node.RuleName) {
            case "expression" or "xor" or "and" or "shift" or "sum" or "product":
                // 左端の値に演算子と右オペランドを順に適用する。
                ExpressionValue result = EvaluateNode(children[0], previousResult);
                for (int i = 1; i < children.Count; i += 2) {
                    result = result.Apply(children[i].Value, EvaluateNode(children[i + 1], previousResult));
                }
                return result;

            case "power":
                // べき乗を適用する前に、各オペランドを左から右へ評価する。
                var operands = new ExpressionValue[(children.Count + 1) / 2];
                for (int i = 0; i < operands.Length; i++) {
                    operands[i] = EvaluateNode(children[i * 2], previousResult);
                }

                // 右端から左へべき乗を適用し、右結合として評価する。
                ExpressionValue power = operands[^1];
                for (int i = operands.Length - 2; i >= 0; i--) {
                    power = operands[i].Apply("**", power);
                }
                return power;

            case "operand":
                // 10の補数の最小値は正の絶対値を格納できないため、直前の負号を先に適用する。
                var atom = children[^1];
                int prefix = children.Count - 2;
                bool negative = prefix >= 0 && children[prefix].Value == "-" &&
                    atom.RuleName is "decimal" or "radix";
                if (negative) {
                    prefix--;
                }

                // 数値リテラルは取り込んだ負号とともに読み取り、残りの単項演算子は内側から順に適用する。
                ExpressionValue value = atom.RuleName switch {
                    "decimal" => CalculatorNumber.Parse(atom.Value, negative),
                    "radix" => CalculatorNumber.ParseRadix(atom.Value, negative, Position(atom.Source.Span, atom.Offset)),
                    _ => EvaluateNode(atom, previousResult),
                };
                for (int i = prefix; i >= 0; i--) {
                    value = value.ApplyPrefix(children[i].Value[0]);
                }
                return value;

            case "group":
                // 括弧内の式を評価する。
                return EvaluateNode(children[0], previousResult);

            case "call":
                // 関数名を小文字にそろえてから、関数呼び出しを評価する。
                return EvaluateFunction(children[0].Value.ToLowerInvariant(), children[1], previousResult);

            case "random":
                // rand の引数となる式を取り出して評価する。
                return EvaluateRandom(node[">expression"], previousResult);

            case "answer":
                // ans に直前の計算結果を使い、参照する結果がなければ書式エラーにする。
                return previousResult?.ForReuse() ?? throw new FormatException(Messages.Get("MissingAnswer"));

            case "temporal":
                // 区切りの # と前後の空白を除き、日時または経過時間として読み取る。
                return ExpressionValue.ParseTemporal(node.Value.AsSpan().Trim('#').Trim());

            default:
                // 評価対象として想定していない文法規則を検出したら例外を送出する。
                throw new InvalidOperationException(node.RuleName);
        }
    }

    /// <summary>関数呼び出しを評価します。</summary>
    /// <param name="name">関数名</param>
    /// <param name="argumentNode">引数の構文木ノード</param>
    /// <param name="previousResult">ans の参照先となる直前の計算結果。参照できる結果がなければ <see langword="null"/>。</param>
    /// <returns>評価結果の値</returns>
    private static ExpressionValue EvaluateFunction(string name, BnfByteMatch argumentNode, ExpressionValue? previousResult)
    {
        // 指定位置の引数を評価し、整数に変換する。前に、関数名が対応済みか確認する。
        if (name is not ("sqrt" or "sin" or "cos" or "tan" or "log" or "weekday")) {
            throw new FormatException(Messages.Get("UnknownFunction", name));
        }

        // 引数の式を評価してから、関数に応じた型を確認する。
        ExpressionValue value = EvaluateNode(argumentNode, previousResult);

        // weekday は日時から曜日を求める。
        if (name == "weekday") {
            return value.GetWeekday();
        }

        // 数学関数では数値を要求し、平方根と対数の定義域も確認する。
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

    /// <summary>rand の引数を評価し、指定範囲から整数を抽選します。</summary>
    /// <param name="arguments">引数の構文木ノードリスト</param>
    /// <param name="previousResult">ans の参照先となる直前の計算結果。参照できる結果がなければ <see langword="null"/>。</param>
    /// <returns>評価結果の値</returns>
    private static ExpressionValue EvaluateRandom(BnfByteMatchList arguments, ExpressionValue? previousResult)
    {
        // 指定位置の引数を評価し、整数に変換する。
        BigInteger Integer(int index) => EvaluateNode(arguments[index], previousResult).RequireNumber().AsInteger("InvalidRandom");

        // 範囲の両端と抽選個数を取得する。個数を省略した場合は 1 個とする。
        BigInteger min = Integer(0);
        BigInteger max = Integer(1);
        BigInteger count = arguments.Count >= 3 ? Integer(2) : 1;

        // 下限と上限の順序を確認し、抽選個数を 1～10000 個に制限する。
        if (min > max || count < 1 || count > 10000) {
            throw new FormatException(Messages.Get("InvalidRandom"));
        }

        // 復元抽出は 1、非復元抽出は 0 として受け付ける。省略時は復元抽出とする。
        BigInteger repeat = arguments.Count == 4
            ? EvaluateNode(arguments[3], previousResult).RequireNumber().AsInteger("InvalidRandomRepeat")
            : BigInteger.One;
        if (!repeat.IsZero && !repeat.IsOne) {
            throw new FormatException(Messages.Get("InvalidRandomRepeat"));
        }

        // 指定した抽出方式で整数を生成し、評価結果として返す。
        return ExpressionValue.RandomIntegers(min, max, (int)count, repeat.IsOne);
    }

    /// <summary>埋め込み文法を読み込み、特殊列の照合処理を登録します。</summary>
    /// <returns>作成された EBNF パーサーのインスタンス。</returns>
    private static EbnfByteParser CreateParser()
    {
        // アセンブリから数式の文法を開き、リソースがなければ初期化を中断する。
        using var stream = typeof(ExpressionParser).Assembly.GetManifestResourceStream("ZCalc.Expression.ebnf")
            ?? throw new InvalidOperationException("Missing expression grammar.");

        // 文法リソースをテキストとして読み取るリーダーを作成する。
        using var reader = new StreamReader(stream);

        // 文法ファイルを読み込んで EBNF パーサーを作成する。
        var parser = new EbnfByteParser(EbnfParser.Parse(reader.ReadToEnd()));

        // Unicode の空白、ASCII の数字・英字・英数字、閉じる # までのリテラル内容を照合する。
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

    /// <summary>入力の先頭から条件を満たす ASCII 文字の並びを照合します。</summary>
    /// <param name="input">入力のバイト列</param>
    /// <param name="matches">文字が条件を満たすかどうかを判定するデリゲート</param>
    /// <returns>一致した部分のバイト数。先頭が一致しない場合や入力が空の場合は -1。</returns>
    private static int MatchRun(ReadOnlySpan<byte> input, Func<char, bool> matches)
    {
        int length = 0;
        while (length < input.Length && matches((char)input[length])) {
            length++;
        }

        return length == 0 ? -1 : length;
    }

    /// <summary>UTF-8 のバイトオフセットを C# の文字列上の位置に変換します。</summary>
    /// <param name="source">入力のバイト列</param>
    /// <param name="offset">バイトオフセット</param>
    /// <returns>UTF-16 コード単位で数えた位置（1 始まり）。</returns>
    private static int Position(ReadOnlySpan<byte> source, int offset) =>
        Encoding.UTF8.GetCharCount(source[..offset]) + 1;
}
