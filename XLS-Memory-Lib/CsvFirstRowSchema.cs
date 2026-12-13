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
        using var stream = File.OpenRead(path);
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

        if (!csv.Read())
            throw new InvalidDataException("No data row is available to infer the CSV column types.");

        var schema = new (string Name, Type Type)[headers.Length];
        for (var i = 0; i < headers.Length; i++)
            schema[i] = (headers[i], NetTypeToSqLiteType.StrTryParse(csv.GetField(i)).Item2);

        return schema;
    }
}
