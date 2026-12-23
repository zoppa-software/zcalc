namespace ZCalc.Model;

internal sealed class ExpressionHistory
{
    private readonly List<string> entries = [];
    private readonly string? path;

    public ExpressionHistory()
    {
        string directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(directory))
        {
            StorageUnavailable = true;
            return;
        }

        path = Path.Combine(directory, "ZCalc", "history.txt");

        try
        {
            entries.AddRange(File.ReadAllLines(path).Where(line => !string.IsNullOrWhiteSpace(line)));
        }
        catch (FileNotFoundException)
        {
            // 初回の入力時に作成する。
        }
        catch (DirectoryNotFoundException)
        {
            // 初回の入力時に作成する。
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StorageUnavailable = true;
        }
    }

    public IReadOnlyList<string> Entries => entries;

    public bool StorageUnavailable { get; private set; }

    public void Add(string expression)
    {
        entries.Add(expression);
        if (path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, expression + Environment.NewLine);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StorageUnavailable = true;
        }
    }
}
