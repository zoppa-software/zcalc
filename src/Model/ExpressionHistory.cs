namespace ZCalc.Model;

/// <summary>入力された数式の履歴をメモリに保持し、ローカルファイルへの読み書きを管理します。</summary>
internal sealed class ExpressionHistory
{
    /// <summary>履歴の最大件数です。</summary>
    private const int MaxEntries = 30;

    /// <summary>古い順に並んだメモリ上の履歴です。</summary>
    private readonly List<string> entries = [];

    /// <summary>履歴を保存するファイルのパスです。</summary>
    private readonly string? path;

    /// <summary>履歴ファイルの保存先を決め、既存の履歴を読み込みます。</summary>
    public ExpressionHistory()
    {
        // 履歴の保存先を決めるため、ローカルアプリケーションデータフォルダーのパスを取得する。
        string directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(directory)) {
            StorageUnavailable = true;
            return;
        }

        // 履歴ファイルのパスを設定し、既存の履歴の読み込みを試みる。
        path = Path.Combine(directory, "ZCalc", "history.txt");
        UpdateStorage();
    }

    /// <summary>現在の履歴を古い順に取得します。</summary>
    public IReadOnlyList<string> Entries => entries;

    /// <summary>保存先を取得できなかったか、履歴の読み書きで入出力またはアクセス権のエラーが発生した場合は <see langword="true"/> です。</summary>
    public bool StorageUnavailable { get; private set; }

    /// <summary>数式をメモリ上の履歴に追加し、ファイルへの保存を試みます。</summary>
    /// <param name="expression">追加する式です。</param>
    public void Add(string expression)
    {
        entries.Add(expression);
        Trim(entries);
        UpdateStorage(expression);
    }

    /// <summary>件数が上限に収まるよう、古い履歴を削除します。</summary>
    /// <param name="history">履歴のリストです。</param>
    /// <returns>履歴を削除した場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
    private static bool Trim(List<string> history)
    {
        // 上限を超えた件数を求め、超過がなければ一覧を変更せずに戻る。
        int excess = history.Count - MaxEntries;
        if (excess <= 0) {
            return false;
        }

        // 先頭にある古い履歴を、超過した件数分だけ削除する。
        history.RemoveRange(0, excess);
        return true;
    }

    /// <summary>ファイルから履歴を読み込み、数式の追加や件数の調整が必要な場合に書き戻します。</summary>
    /// <param name="expression">追加する数式。既存の履歴を読み込む場合は <see langword="null"/>。</param>
    private void UpdateStorage(string? expression = null)
    {
        // 履歴ファイルのパスを取得できなかった場合は、ファイル操作を省略する。
        if (path is null) {
            return;
        }

        try {
            // 読み込み時に保存先ディレクトリがなければ処理を終え、保存時には必要に応じて作成する。
            string directory = Path.GetDirectoryName(path)!;
            if (expression is null && !Directory.Exists(directory)) {
                return;
            }


            Directory.CreateDirectory(directory);
            // 他のプロセスとの更新競合を防ぐため、読み込みから書き戻しまでロックを保持する。
            using FileStream historyLock = OpenLock(path + ".lock");
            List<string> stored = ReadEntries(path);
            if (expression is not null) {
                stored.Add(expression);
            }
            else {
                entries.AddRange(stored.TakeLast(MaxEntries));
            }

            // 古い履歴を削除した場合や数式を追加した場合に、最新の履歴を書き戻す。
            bool trimmed = Trim(stored);
            if (trimmed || expression is not null) {
                WriteEntries(path, stored);
            }

            // 数式の保存後、他のプロセスが追加した分も含む履歴でメモリ上の一覧を更新する。
            if (expression is not null) {
                entries.Clear();
                entries.AddRange(stored);
            }

        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            StorageUnavailable = true;
        }
    }

    /// <summary>ロックファイルを排他的に開きます。</summary>
    /// <param name="lockPath">ロックファイルのパスです。</param>
    /// <returns>破棄するまで排他ロックを保持するファイルストリーム。</returns>
    private static FileStream OpenLock(string lockPath)
    {
        // 入出力エラーが発生したら 25 ミリ秒待ち、最大 20 回再試行する。
        for (int attempt = 0; ; attempt++) {
            try {
                return File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 20) {
                Thread.Sleep(25);
            }
        }
    }

    /// <summary>履歴ファイルからエントリを読み込みます。</summary>
    /// <param name="path">履歴ファイルのパスです。</param>
    /// <returns>読み込んだ履歴の一覧。ファイルまたは親ディレクトリがなければ空の一覧。</returns>
    private static List<string> ReadEntries(string path)
    {
        try {
            // 空白だけの行を除外し、上限超過を判定できるよう最大件数より 1 件多く取得する。
            return File.ReadLines(path)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(MaxEntries + 1)
                .ToList();
        }
        catch (FileNotFoundException) {
            return [];
        }
        catch (DirectoryNotFoundException) {
            return [];
        }
    }

    /// <summary>履歴をファイルに書き込みます。</summary>
    /// <param name="path">履歴ファイルのパスです。</param>
    /// <param name="history">書き込む履歴のリストです。</param>
    /// <remarks>同じディレクトリの一時ファイルに書き込んでから、履歴ファイルを置き換えます。</remarks>
    private static void WriteEntries(string path, List<string> history)
    {
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N");
        try {
            File.WriteAllLines(temporaryPath, history);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally {
            File.Delete(temporaryPath);
        }
    }
}
