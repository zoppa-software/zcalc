using System.Globalization;
using System.Text;
using Ebnf;
using ZCalc.ViewModel;

namespace ZCalc.View;

/// <summary>計算機のコンソール入出力を担当します。</summary>
internal static class ConsoleCalculatorView
{
    /// <summary>コマンドライン引数を解析するための EBNF 文法です。</summary>
    private const string ArgumentGrammar = """
        arguments  = option, { nul, option };
        option     = language | formula;
        language   = '--lang', nul, locale;
        locale     = 'en' | 'ja';
        formula    = '--formula', nul, expression;
        nul        = ? NUL ?;
        expression = ? nonempty argument ?;
        """;

    /// <summary>引数で指定された数式を評価するか、標準入力から式やコマンドを受け付けます。</summary>
    /// <param name="args">コマンドライン引数</param>
    /// <returns>正常終了は 0、引数の数式に評価エラーがあれば 1、引数が不正なら 2。</returns>
    public static int Run(string[] args)
    {
        string[] formulas = [];
        if (args.Length != 0) {
            // NUL を引数の区切りとし、数式は空でない引数として読み取る。
            var parser = new EbnfByteParser(EbnfParser.Parse(ArgumentGrammar));
            parser.RegisterSpecialSequence("NUL", c => c == '\0');
            parser.RegisterSpecialSequenceMatcher("nonempty argument", input => {
                int end = input.Span.IndexOf((byte)0);
                int length = end < 0 ? input.Length : end;
                return length == 0 ? -1 : length;
            });

            // コマンドライン引数を解析する。
            var arguments = parser.ParseArguments("arguments", args);
            if (arguments is null) {
                Console.Error.WriteLine(Messages.Get("InvalidArguments"));
                return 2;
            }

            // 言語が複数指定された場合は、最後の指定を画面メッセージに適用する。
            if (arguments["locale"].LastOrDefault() is { } locale) {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale.Value);
            }

            // 引数から数式を取得する。
            formulas = arguments["expression"].Select(match => match.Value).ToArray();
        }

        // 計算機のビューモデルを作成する。
        var viewModel = new CalculatorViewModel();
        if (formulas.Length > 0) {
            int exitCode = 0;
            // 評価エラーがあっても、残りの数式を順に評価する。
            foreach (string formula in formulas) {
                CalculatorResponse response = viewModel.Evaluate(formula);
                WriteResponse(response);
                if (response.Error is not null) {
                    exitCode = 1;
                }
            }

            return exitCode;
        }

        // 入出力がどちらも端末に接続されている場合に、プロンプトとキー操作を有効にする。
        bool interactive = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        WriteHistoryWarning(viewModel);
        if (interactive) {
            Console.WriteLine(Messages.Get("Startup"));
        }

        // 標準入力からの入力を繰り返し処理する。
        while (true) {
            // 対話モードではプロンプトを表示し、入力行を読み取る。
            string? line = interactive
                ? ReadExpression(viewModel.History, viewModel.PreviousResult)
                : Console.ReadLine();
            if (line is null) {
                return 0;
            }

            // 入力された式やコマンドを処理する。
            CalculatorResponse response = viewModel.Submit(line);
            WriteHistoryWarning(viewModel);
            if (response.ShouldExit) {
                return 0;
            }

            // 処理結果を出力する。
            WriteResponse(response);
        }
    }

    /// <summary>端末での行編集と履歴操作を受け付け、Enter で確定した入力を返します。</summary>
    /// <param name="history">履歴</param>
    /// <param name="previousResult">直前の計算結果</param>
    /// <returns>確定した入力行。</returns>
    private static string ReadExpression(IReadOnlyList<string> history, string? previousResult)
    {
        // 入力欄の表示幅、カーソル位置、表示開始位置を初期化する。
        const string prompt = "> ";
        int displayed = 0;
        int cursor = 0;
        int start = 0;
        Console.Write(prompt);

        // 履歴を開く前の入力内容とカーソル位置を、履歴移動から戻るときのために保持する。
        var input = new StringBuilder();
        string draft = "";
        int draftCursor = 0;
        int index = history.Count;

        while (true) {
            // 押されたキーを画面に表示せずに読み取る。
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);

            switch (key.Key) {
                case ConsoleKey.R when (key.Modifiers & ConsoleModifiers.Control) != 0:
                    // 履歴検索を開始する。
                    string? match = SearchHistory();
                    displayed = 0;
                    if (match is not null) {
                        index = history.Count;
                        ReplaceInput(match, match.Length);
                    }
                    else {
                        Redraw();
                    }
                    break;

                case ConsoleKey.Enter:
                    // Enter で入力行を確定して返す。
                    Console.WriteLine();
                    return input.ToString();

                case ConsoleKey.F2 when previousResult is not null:
                    // F2 でカーソル位置に直前の計算結果を挿入する。
                    input.Insert(cursor, previousResult);
                    cursor += previousResult.Length;
                    Redraw();
                    break;

                case ConsoleKey.UpArrow when index > 0:
                    // 履歴を遡り始めるときに、編集中の入力とカーソル位置を退避する。
                    if (index == history.Count) {
                        draft = input.ToString();
                        draftCursor = cursor;
                    }
                    index--;
                    ReplaceInput(history[index], history[index].Length);
                    break;

                case ConsoleKey.DownArrow when index < history.Count:
                    // 最新の履歴を越えたら、退避していた入力とカーソル位置を復元する。
                    index++;
                    if (index == history.Count) {
                        ReplaceInput(draft, draftCursor);
                    }
                    else {
                        ReplaceInput(history[index], history[index].Length);
                    }
                    break;

                case ConsoleKey.LeftArrow when cursor > 0:
                    // カーソルを左に 1 文字分移動する。
                    cursor--;
                    Redraw();
                    break;

                case ConsoleKey.RightArrow when cursor < input.Length:
                    // カーソルを右に 1 文字分移動する。
                    cursor++;
                    Redraw();
                    break;

                case ConsoleKey.Backspace when cursor > 0:
                    // カーソルの直前の文字を削除する。
                    cursor--;
                    input.Remove(cursor, 1);
                    Redraw();
                    break;

                case ConsoleKey.Delete when cursor < input.Length:
                    // カーソル位置の文字を削除する。
                    input.Remove(cursor, 1);
                    Redraw();
                    break;

                default:
                    // 式やコマンドに使う半角文字だけを入力欄に挿入する。
                    if (IsExpressionCharacter(key.KeyChar)) {
                        input.Insert(cursor, key.KeyChar);
                        cursor++;
                        Redraw();
                    }

                    break;
            }
        }

        /// <summary>入力した検索語を含む履歴を新しい順に検索します。</summary>
        /// <returns>選択した履歴の入力行。キャンセル時は <see langword="null"/>。</returns>
        string? SearchHistory()
        {
            Console.WriteLine();
            var query = new StringBuilder();
            int matchIndex = FindMatch(history.Count);
            string label = Messages.Get("HistorySearchPrompt");
            int previousWidth = 0;

            while (true) {
                // 検索語と現在の候補から表示行を組み立てる。
                string match = matchIndex < 0 ? Messages.Get("HistoryNoMatch") : history[matchIndex];
                string status = $"{label} {query} > {match}";
                int capacity = Math.Max(1, Console.WindowWidth - 1);
                int width = 0;
                int length = 0;

                // 自動折り返しを避けるため、最終列を空けて表示できる文字数を求める。
                foreach (char c in status) {
                    // 表示幅は ASCII 文字を 1 列、その他の文字を 2 列として見積もる。
                    int columns = char.IsAscii(c) ? 1 : 2;
                    if (width + columns > capacity) {
                        break;
                    }

                    length++;
                    width += columns;
                }

                // 制御文字を空白に置き換え、前回の表示が残る部分を空白で消す。
                string visible = new(status[..length].Select(c => char.IsControl(c) ? ' ' : c).ToArray());
                int erase = Math.Max(0, Math.Min(previousWidth, capacity) - width);
                Console.Write($"\r{visible}{new string(' ', erase)}");
                previousWidth = width;

                // 履歴検索中のキー入力を読み取る。
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                switch (key.Key) {
                    case ConsoleKey.Escape:
                        // Esc で履歴検索をキャンセルする。
                        Console.WriteLine();
                        return null;

                    case ConsoleKey.Enter when matchIndex >= 0:
                        // Enter で現在の候補を選択する。
                        Console.WriteLine();
                        return match;

                    case ConsoleKey.R when (key.Modifiers & ConsoleModifiers.Control) != 0:
                        // Ctrl+R で現在の候補より古い一致を探す。
                        int older = FindMatch(matchIndex);
                        if (older >= 0) {
                            matchIndex = older;
                        }
                        break;

                    case ConsoleKey.Backspace when query.Length > 0:
                        // 検索語の末尾を削除し、最新の履歴から検索し直す。
                        query.Length--;
                        matchIndex = FindMatch(history.Count);
                        break;

                    default:
                        // 入力可能な文字を検索語に加え、最新の履歴から検索し直す。
                        if (IsExpressionCharacter(key.KeyChar)) {
                            query.Append(key.KeyChar);
                            matchIndex = FindMatch(history.Count);
                        }
                        break;
                }
            }

            /// <summary>指定位置より前で、検索語を含む最新の履歴を大文字と小文字を区別せずに探します。</summary>
            /// <param name="before">検索範囲の上限となるインデックス。この位置は検索範囲に含みません。</param>
            /// <returns>一致する履歴のインデックス。見つからなければ -1。</returns>
            int FindMatch(int before)
            {
                string term = query.ToString();
                for (int i = before - 1; i >= 0; i--) {
                    if (history[i].Contains(term, StringComparison.OrdinalIgnoreCase)) {
                        return i;
                    }
                }
                return -1;
            }
        }

        /// <summary>入力欄の内容とカーソル位置を置き換え、表示範囲を設定し直します。</summary>
        /// <param name="value">新しい入力内容</param>
        /// <param name="position">カーソル位置</param>
        void ReplaceInput(string value, int position)
        {
            input.Clear().Append(value);
            cursor = position;
            start = 0;
            Redraw();
        }

        /// <summary>端末の幅に合わせて入力欄を描画し、カーソルを編集位置に戻します。</summary>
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

            // 表示範囲の文字列を作り、前回の表示が残る部分を空白で消す。
            string text = new(window);
            int erase = Math.Max(0, Math.Min(displayed, capacity) - visible);
            Console.Write($"\r{prompt}{text}{new string(' ', erase)}");
            if (erase > 0 || cursor - start < visible) {
                Console.Write($"\r{prompt}{text[..(cursor - start)]}");
            }

            displayed = visible;
        }
    }

    /// <summary>対話入力と履歴検索で受け付ける文字かどうかを判定します。</summary>
    /// <param name="c">判定する文字</param>
    /// <returns>入力できる文字なら <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
    private static bool IsExpressionCharacter(char c) =>
        char.IsAsciiLetterOrDigit(c) || " +-*/%&|^~().#:,<>".Contains(c);

    /// <summary>応答の出力内容を標準出力に、エラーを標準エラー出力に書き込みます。</summary>
    /// <param name="response">計算機のレスポンス</param>
    private static void WriteResponse(CalculatorResponse response)
    {
        if (response.Output is string output) {
            Console.WriteLine(output);
        }

        if (response.Error is string error) {
            Console.Error.WriteLine(error);
        }
    }

    /// <summary>未表示の履歴警告を取り出し、標準エラー出力に書き込みます。</summary>
    /// <param name="viewModel">計算機のビューモデル</param>
    private static void WriteHistoryWarning(CalculatorViewModel viewModel)
    {
        // 未表示の履歴警告があれば出力する。
        if (viewModel.TakeHistoryWarning() is string warning) {
            Console.Error.WriteLine(warning);
        }
    }
}
