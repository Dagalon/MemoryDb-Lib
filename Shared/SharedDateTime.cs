using System.Globalization;

namespace MemoryDb_Lib.Shared;

internal static class SharedDateTime
{
    private static readonly string[] DayFirstFormats =
    [
        "d/M/yyyy", "dd/MM/yyyy", "d/M/yyyy H:mm", "d/M/yyyy HH:mm",
        "dd/MM/yyyy H:mm", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm:ss",
        "d/M/yyyy HH:mm:ss", "dd/MM/yyyy H:mm:ss", "dd/MM/yyyy HH:mm:ss",
        "d/M/yyyy H:mm:ss.FFFFFFF", "dd/MM/yyyy HH:mm:ss.FFFFFFF"
    ];

    public static bool TryParse(string? value, out DateTime result)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            return true;

        return DateTime.TryParseExact(value, DayFirstFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out result);
    }
}
