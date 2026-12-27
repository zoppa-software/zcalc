using ZCalc.Model;

namespace ZCalc.ViewModel;

internal readonly record struct CalculatorResponse(
    string? Output = null, string? Error = null, bool ShouldExit = false);

internal sealed class CalculatorViewModel
{
    private readonly Lazy<ExpressionHistory> history = new();
    private int outputRadix = 10;
    private int precision = CalculatorNumber.DefaultPrecision;
    private ExpressionValue? previousResult;
    private bool historyWarningReported;

    public IReadOnlyList<string> History => history.Value.Entries;

    public string? PreviousResult => previousResult?.ToExpressionLiteral();

    public CalculatorResponse Submit(string line)
    {
        string command = line.Trim();
        if (command.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
            command.Equals("quit", StringComparison.OrdinalIgnoreCase)) {
            return new(ShouldExit: true);
        }

        if (command.Length == 0) {
            return default;
        }

        if (command.Equals("help", StringComparison.OrdinalIgnoreCase)) {
            return new(Output: Messages.Get("Help"));
        }

        string[] words = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words[0].Equals("base", StringComparison.OrdinalIgnoreCase)) {
            if (words.Length != 2 || !int.TryParse(words[1], out int radix) || radix is not (2 or 8 or 10 or 16)) {
                return new(Error: Messages.Get("InvalidBase"));
            }

            outputRadix = radix;
            return default;
        }

        if (words[0].Equals("precision", StringComparison.OrdinalIgnoreCase)) {
            if (words.Length != 2 || !int.TryParse(words[1], out int digits) ||
                digits is < 1 or > CalculatorNumber.MaxPrecision) {
                return new(Error: Messages.Get("InvalidPrecision"));
            }

            precision = digits;
            return default;
        }

        history.Value.Add(line);
        return Evaluate(line);
    }

    public CalculatorResponse Evaluate(string line)
    {
        try {
            ExpressionValue result = ExpressionParser.Evaluate(line, previousResult);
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

    public string? TakeHistoryWarning()
    {
        if (!history.Value.StorageUnavailable || historyWarningReported) {
            return null;
        }

        historyWarningReported = true;
        return Messages.Get("HistoryUnavailable");
    }
}
