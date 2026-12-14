using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using SqliteDB_Memory_Lib;

namespace XLS_Memory_Lib;

internal static class CsvFirstRowSchema
{
    internal static (string Name, Type Type)[] Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = new FileStream(Path.GetFullPath(path), FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = ";",
            HasHeaderRecord = true,
            DetectColumnCountChanges = true
        });

        if (!csv.Read())
            throw new InvalidDataException("The CSV must contain a header and at least one data row.");

        csv.ReadHeader();
        var headers = csv.HeaderRecord!;
        if (headers.Any(string.IsNullOrWhiteSpace) ||
            headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
            throw new InvalidDataException("CSV headers must be nonempty and unique.");

        var types = new Type?[headers.Length];
        var hasData = false;
        while (csv.Read())
        {
            hasData = true;
            for (var i = 0; i < headers.Length; i++)
            {
                var field = csv.GetField(i);
                if (string.IsNullOrWhiteSpace(field))
                    continue;

                var current = NetTypeToSqLiteType.StrTryParse(field).Item2;
                types[i] = MergeTypes(types[i], current);
            }
        }

        if (!hasData)
            throw new InvalidDataException("No data row is available to infer the CSV column types.");

        var schema = new (string Name, Type Type)[headers.Length];
        for (var i = 0; i < headers.Length; i++)
        {
            var type = types[i] ?? typeof(string);
            if (IsMonetaryColumn(headers[i]) && IsNumeric(type))
                type = typeof(double);
            schema[i] = (headers[i], type);
        }

        return schema;
    }

    private static Type MergeTypes(Type? current, Type incoming)
    {
        if (current is null || current == incoming)
            return incoming;

        if (IsNumeric(current) && IsNumeric(incoming))
            return typeof(double);

        return typeof(string);
    }

    private static bool IsNumeric(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(float) ||
        type == typeof(double) || type == typeof(decimal);

    private static bool IsMonetaryColumn(string name)
    {
        var normalized = name.Replace("_", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal)
            .ToLowerInvariant();
        return normalized.Contains("cash", StringComparison.Ordinal) ||
               normalized.Contains("amount", StringComparison.Ordinal) ||
               normalized.Contains("price", StringComparison.Ordinal) ||
               normalized.Contains("balance", StringComparison.Ordinal);
    }
}
