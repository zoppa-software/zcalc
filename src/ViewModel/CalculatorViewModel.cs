using ZCalc.Model;

namespace ZCalc.ViewModel;

/// <summary>数式の評価やコマンドの実行に対する応答を表します。</summary>
/// <param name="ShouldExit">終了コマンドを受け付けた場合は <see langword="true"/>、それ以外は <see langword="false"/>。</param>
/// <param name="Output">標準出力に書き込む計算結果やヘルプの文字列。出力がなければ <see langword="null"/>。</param>
/// <param name="Error">標準エラー出力に書き込むエラーメッセージ。エラーがなければ <see langword="null"/>。</param>
internal readonly record struct CalculatorResponse(
    bool ShouldExit = false, string? Output = null, string? Error = null);

/// <summary>計算機の状態を管理し、ユーザーからの入力を処理します。</summary>
internal sealed class CalculatorViewModel
{
    /// <summary>初めて参照するときに作成する数式の履歴を保持します。</summary>
    private readonly Lazy<ExpressionHistory> history = new();

    /// <summary>計算結果を表示する基数を保持します。</summary>
    private int outputRadix = 10;

    /// <summary>10 進表示で使用する有効桁数を保持します。</summary>
    private int precision = CalculatorNumber.DefaultPrecision;

    /// <summary>直前の計算結果を保持します。</summary>
    private ExpressionValue? previousResult;

    /// <summary>履歴警告が報告済みかどうかを保持します。</summary>
    private bool historyWarningReported;

    /// <summary>最後に成功した計算の結果を、数式に再入力できる文字列として取得します。</summary>
    public string? PreviousResult => previousResult?.ToExpressionLiteral();

    /// <summary>入力行をコマンドまたは数式として処理します。数式は評価前に履歴に追加します。</summary>
    /// <param name="line">入力された文字列</param>
    /// <returns>表示内容、エラー、または終了指示を含む応答。空行や設定変更の成功時は既定値。</returns>
    public CalculatorResponse Submit(string line)
    {
        string command = line.Trim();

        // "exit" または "quit" コマンドを受け付けたら、呼び出し元に終了を指示する。
        if (command.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
            command.Equals("quit", StringComparison.OrdinalIgnoreCase)) {
            return new(ShouldExit: true);
        }

        // 空行や空白だけの行には、出力のない応答を返す。
        if (command.Length == 0) {
            return default;
        }

        // "help" コマンドには、表示用のヘルプを返す。
        if (command.Equals("help", StringComparison.OrdinalIgnoreCase)) {
            return new(Output: Messages.Get("Help"));
        }

        // "base" コマンドで出力の基数を変更する。
        string[] words = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words[0].Equals("base", StringComparison.OrdinalIgnoreCase)) {
            if (words.Length != 2 || !int.TryParse(words[1], out int radix) || radix is not (2 or 8 or 10 or 16)) {
                return new(Error: Messages.Get("InvalidBase"));
            }
            outputRadix = radix;
            return default;
        }

        // "precision" コマンドで出力の精度を変更する。
        if (words[0].Equals("precision", StringComparison.OrdinalIgnoreCase)) {
            if (words.Length != 2 || !int.TryParse(words[1], out int digits) ||
                digits is < 1 or > CalculatorNumber.MaxPrecision) {
                return new(Error: Messages.Get("InvalidPrecision"));
            }
            precision = digits;
            return default;
        }

        // 元の入力行を履歴に追加してから数式を評価する。
        history.Value.Add(line);
        return Evaluate(line);
    }

    /// <summary>指定された数式を評価し、成功時に直前の計算結果を更新します。</summary>
    /// <param name="line">評価する式の文字列</param>
    /// <returns>表示設定に従って整形した計算結果、または評価エラーを含む応答。</returns>
    public CalculatorResponse Evaluate(string line)
    {
        try {
            // 直前の計算結果を渡し、数式から ans を参照できるようにする。
            ExpressionValue result = ExpressionParser.Evaluate(line, previousResult);

            // 表示用の文字列を生成し、次の入力で参照できるように計算結果を保持する。
            string output = result.Format(outputRadix, precision);
            previousResult = result;
            return new(Output: output);
        }
        catch (FormatException error) {
            return new(Error: error.Message);
        }
        catch (DivideByZeroException) {
            return new(Error: Messages.Get("DivisionByZero"));
        }
        catch (OverflowException) {
            return new(Error: Messages.Get("Overflow"));
        }
    }

    /// <summary>計算機の履歴を取得します。</summary>
    public IReadOnlyList<string> History => history.Value.Entries;

    /// <summary>履歴ファイルが利用できない場合に、警告を 1 回だけ返します。</summary>
    /// <returns>履歴警告のメッセージ。履歴ファイルが利用できるか、警告を返したことがあれば <see langword="null"/>。</returns>
    public string? TakeHistoryWarning()
    {
        // 履歴警告が未報告で、履歴のストレージが利用できない場合に警告を返す。
        if (!history.Value.StorageUnavailable || historyWarningReported) {
            return null;
        }

        historyWarningReported = true;
        return Messages.Get("HistoryUnavailable");
    }
}
