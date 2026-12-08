using System.Globalization;

namespace EventLedger.AccountService.Infrastructure;

public static class TimeFormat
{
    // Strict ISO-8601: an explicit 'Z' or numeric offset is mandatory (no ambiguous local times).
    private static readonly string[] IsoFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"
    ];

    private const string StorageFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public static bool TryParseIso(string input, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(input, IsoFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out value);

    /// <summary>Fixed-width UTC text; lexicographic order == chronological order (used for SQL ORDER BY).</summary>
    public static string ToStorage(DateTimeOffset value) =>
        value.UtcDateTime.ToString(StorageFormat, CultureInfo.InvariantCulture);

    public static DateTimeOffset FromStorage(string text) =>
        DateTimeOffset.ParseExact(text, StorageFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    /// <summary>Public representation, always UTC with a 'Z' suffix, e.g. 2026-05-15T14:02:11Z.</summary>
    public static string ToIso(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        var text = utc.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var fraction = utc.Ticks % TimeSpan.TicksPerSecond;
        if (fraction != 0)
        {
            text += "." + fraction.ToString("0000000", CultureInfo.InvariantCulture).TrimEnd('0');
        }
        return text + "Z";
    }
}
