using System.Globalization;
using System.Resources;

namespace ZCalc;

internal static class Messages
{
    private static readonly ResourceManager Resources =
        new("ZCalc.Resources.Messages", typeof(Messages).Assembly);

    public static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException($"Missing message resource: {key}");

    public static string Get(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentUICulture, Get(key), arguments);
}
