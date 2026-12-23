namespace ZCalc.Model;

internal sealed class ExpressionHistory
{
    private const int MaxEntries = 30;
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
        UpdateStorage();
    }

    public IReadOnlyList<string> Entries => entries;

    public bool StorageUnavailable { get; private set; }

    public void Add(string expression)
    {
        entries.Add(expression);
        Trim(entries);
        UpdateStorage(expression);
    }

    private void UpdateStorage(string? expression = null)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            string directory = Path.GetDirectoryName(path)!;
            if (expression is null && !Directory.Exists(directory))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            using FileStream historyLock = OpenLock(path + ".lock");
            List<string> stored = ReadEntries(path);
            if (expression is not null)
            {
                stored.Add(expression);
            }
            else
            {
                entries.AddRange(stored.TakeLast(MaxEntries));
            }

            bool trimmed = Trim(stored);
            if (trimmed || expression is not null)
            {
                WriteEntries(path, stored);
            }

            if (expression is not null)
            {
                entries.Clear();
                entries.AddRange(stored);
            }

        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StorageUnavailable = true;
        }
    }

    private static FileStream OpenLock(string lockPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(25);
            }
        }
    }

    private static List<string> ReadEntries(string path)
    {
        try
        {
            return File.ReadLines(path)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(MaxEntries + 1)
                .ToList();
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static bool Trim(List<string> history)
    {
        int excess = history.Count - MaxEntries;
        if (excess <= 0)
        {
            return false;
        }

        history.RemoveRange(0, excess);
        return true;
    }

    private static void WriteEntries(string path, List<string> history)
    {
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllLines(temporaryPath, history);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
