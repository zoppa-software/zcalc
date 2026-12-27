using System.Globalization;
using System.Text;
using Ebnf;
using ZCalc.ViewModel;

namespace ZCalc.View;

internal static class ConsoleCalculatorView
{
    private const string ArgumentGrammar = """
        arguments  = option, { nul, option };
        option     = language | formula;
        language   = '--lang', nul, locale;
        locale     = 'en' | 'ja';
        formula    = '--formula', nul, expression;
        nul        = ? NUL ?;
        expression = ? nonempty argument ?;
        """;

    public static int Run(string[] args)
    {
        string[] formulas = [];
        if (args.Length != 0) {
            var parser = new EbnfByteParser(EbnfParser.Parse(ArgumentGrammar));
            parser.RegisterSpecialSequence("NUL", c => c == '\0');
            parser.RegisterSpecialSequenceMatcher("nonempty argument", input => {
                int end = input.Span.IndexOf((byte)0);
                int length = end < 0 ? input.Length : end;
                return length == 0 ? -1 : length;
            });
            var arguments = parser.ParseArguments("arguments", args);
            if (arguments is null) {
                Console.Error.WriteLine(Messages.Get("InvalidArguments"));
                return 2;
            }

            if (arguments["locale"].LastOrDefault() is { } locale) {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale.Value);
            }

            formulas = arguments["expression"].Select(match => match.Value).ToArray();
        }

        var viewModel = new CalculatorViewModel();
        if (formulas.Length > 0) {
            int exitCode = 0;
            foreach (string formula in formulas) {
                CalculatorResponse response = viewModel.Evaluate(formula);
                WriteResponse(response);
                if (response.Error is not null) {
                    exitCode = 1;
                }
            }

            return exitCode;
        }

        bool interactive = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        WriteHistoryWarning(viewModel);
        if (interactive) {
            Console.WriteLine(Messages.Get("Startup"));
        }

        while (true) {
            string? line = interactive
                ? ReadExpression(viewModel.History, viewModel.PreviousResult)
                : Console.ReadLine();
            if (line is null) {
                return 0;
            }

            CalculatorResponse response = viewModel.Submit(line);
            WriteHistoryWarning(viewModel);
            if (response.ShouldExit) {
                return 0;
            }

            WriteResponse(response);
        }
    }

    private static void WriteResponse(CalculatorResponse response)
    {
        if (response.Output is string output) {
            Console.WriteLine(output);
        }

        if (response.Error is string error) {
            Console.Error.WriteLine(error);
        }
    }

    private static void WriteHistoryWarning(CalculatorViewModel viewModel)
    {
        if (viewModel.TakeHistoryWarning() is string warning) {
            Console.Error.WriteLine(warning);
        }
    }

    private static string ReadExpression(IReadOnlyList<string> history, string? previousResult)
    {
        const string prompt = "> ";
        int displayed = 0;
        int cursor = 0;
        int start = 0;
        Console.Write(prompt);
        var input = new StringBuilder();
        string draft = "";
        int draftCursor = 0;
        int index = history.Count;

        while (true) {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            switch (key.Key) {
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    return input.ToString();
                case ConsoleKey.F2 when previousResult is not null:
                    input.Insert(cursor, previousResult);
                    cursor += previousResult.Length;
                    Redraw();
                    break;
                case ConsoleKey.UpArrow when index > 0:
                    if (index == history.Count) {
                        draft = input.ToString();
                        draftCursor = cursor;
                    }

                    index--;
                    ReplaceInput(history[index], history[index].Length);
                    break;
                case ConsoleKey.DownArrow when index < history.Count:
                    index++;
                    if (index == history.Count) {
                        ReplaceInput(draft, draftCursor);
                    }
                    else {
                        ReplaceInput(history[index], history[index].Length);
                    }

                    break;
                case ConsoleKey.LeftArrow when cursor > 0:
                    cursor--;
                    Redraw();
                    break;
                case ConsoleKey.RightArrow when cursor < input.Length:
                    cursor++;
                    Redraw();
                    break;
                case ConsoleKey.Backspace when cursor > 0:
                    cursor--;
                    input.Remove(cursor, 1);
                    Redraw();
                    break;
                case ConsoleKey.Delete when cursor < input.Length:
                    input.Remove(cursor, 1);
                    Redraw();
                    break;
                default:
                    // 数式で使う半角文字だけを表示し、制御キーは無視する。
                    if (char.IsAsciiLetterOrDigit(key.KeyChar) || " +-*/%&|^~().#:,".Contains(key.KeyChar)) {
                        input.Insert(cursor, key.KeyChar);
                        cursor++;
                        Redraw();
                    }

                    break;
            }
        }

        void ReplaceInput(string value, int position)
        {
            input.Clear().Append(value);
            cursor = position;
            start = 0;
            Redraw();
        }

        void Redraw()
        {
            // 表示を一行に収め、長い数式でもカーソル位置を表示範囲に含める。
            int width = Console.WindowWidth;
            int capacity = Math.Max(1, (width > 0 ? width : 80) - prompt.Length - 1);
            start = Math.Clamp(start, Math.Max(0, cursor - capacity), Math.Min(cursor, Math.Max(0, input.Length - capacity)));
            int visible = Math.Min(input.Length - start, capacity);
            var window = input.ToString(start, visible).ToCharArray();
            for (int i = 0; i < window.Length; i++) {
                if (!char.IsAscii(window[i]) || char.IsControl(window[i])) {
                    window[i] = char.IsWhiteSpace(window[i]) ? ' ' : '?';
                }
            }

            string text = new(window);
            int erase = Math.Max(0, Math.Min(displayed, capacity) - visible);
            Console.Write($"\r{prompt}{text}{new string(' ', erase)}");
            if (erase > 0 || cursor - start < visible) {
                Console.Write($"\r{prompt}{text[..(cursor - start)]}");
            }

            displayed = visible;
        }
    }
}
