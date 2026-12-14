using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using MemoryDb_Lib.Shared;
using Microsoft.Data.Sqlite;

namespace SqliteDB_Memory_Lib;

public static partial class SqLiteLiteTools
{
    /// <summary>
    /// Replaces a table in one transaction by streaming a semicolon-delimited CSV.
    /// The header must match the schema in order. Supported types are string, int,
    /// long, double, bool and DateTime. Empty fields become SQL NULL.
    /// </summary>
    public static SqliteOperationResult CreateTable(
        SqliteConnection db, string idDataBase, string idTable, string pathCsvValues,
        IReadOnlyList<(string Name, Type Type)> schema)
    {
        using var operationScope = new OperationScope(db);
        if (string.IsNullOrEmpty(idDataBase))
            idDataBase = "main";

        if (string.IsNullOrEmpty(pathCsvValues))
            return EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY;

        try
        {
            if (!File.Exists(Path.GetFullPath(pathCsvValues)))
                return EnumsSqliteMemory.Output.PATH_NOT_FOUND;

            if (schema is null || schema.Count == 0)
                throw new ArgumentException("The CSV schema must contain at least one column.", nameof(schema));

            using var reader = SharedFile.OpenText(pathCsvValues);
            using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                Delimiter = ";",
                DetectColumnCountChanges = true
            });

            if (!csv.Read())
                throw new InvalidDataException("Empty CSV file.");

            csv.ReadHeader();
            var header = csv.HeaderRecord;
            if (header is null || !header.SequenceEqual(schema.Select(column => column.Name), StringComparer.Ordinal))
                throw new InvalidDataException("The CSV header must match the schema names and order.");

            var columns = schema.Select(column => QuoteIdentifier(column.Name)).ToArray();
            var definitions = new string[columns.Length];
            var converters = new Func<string, object>[columns.Length];
            for (var j = 0; j < columns.Length; j++)
            {
                var type = schema[j].Type;
                converters[j] = GetCsvValueConverter(type);
                definitions[j] = $"{columns[j]} {NetTypeToSqLiteType.GetDbType(type)}";
            }

            var table = $"{QuoteIdentifier(idDataBase)}.{QuoteIdentifier(idTable)}";
            using var transaction = db.BeginTransaction();
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"DROP TABLE IF EXISTS {table}";
            command.ExecuteNonQuery();
            command.CommandText = $"CREATE TABLE {table} ({string.Join(", ", definitions)})";
            command.ExecuteNonQuery();

            var parameters = new SqliteParameter[columns.Length];
            var parameterNames = new string[columns.Length];
            for (var j = 0; j < columns.Length; j++)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = parameterNames[j] = ParameterName(j);
                command.Parameters.Add(parameter);
                parameters[j] = parameter;
            }

            command.CommandText =
                $"INSERT INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", parameterNames)})";
            command.Prepare();

            while (csv.Read())
            {
                var hasValue = false;
                for (var j = 0; j < columns.Length; j++)
                {
                    var value = csv.GetField(j);
                    if (string.IsNullOrEmpty(value))
                    {
                        parameters[j].Value = DBNull.Value;
                        continue;
                    }

                    hasValue = true;
                    try
                    {
                        parameters[j].Value = converters[j](value);
                    }
                    catch (Exception ex) when (ex is FormatException or OverflowException)
                    {
                        throw new InvalidDataException(
                            $"Invalid {schema[j].Type.Name} in CSV row {csv.Parser.Row}, column '{schema[j].Name}'.", ex);
                    }
                }

                if (hasValue)
                    command.ExecuteNonQuery();
            }

            transaction.Commit();
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.ERROR_TO_WRITE_CSV, ex.Message);
        }
    }

    private static Func<string, object> GetCsvValueConverter(Type type) => type switch
    {
        _ when type == typeof(string) => static value => value,
        _ when type == typeof(int) => static value => int.Parse(value, CultureInfo.InvariantCulture),
        _ when type == typeof(long) => static value => long.Parse(value, CultureInfo.InvariantCulture),
        _ when type == typeof(double) => static value => double.Parse(value, CultureInfo.InvariantCulture),
        _ when type == typeof(bool) => static value => bool.Parse(value) ? 1 : 0,
        _ when type == typeof(DateTime) => static value => MemoryDb_Lib.Shared.SharedDateTime.TryParse(value, out var date)
            ? date : throw new FormatException($"'{value}' is not a supported date."),
        _ => throw new ArgumentException($"Unsupported CSV column type: {type}.", nameof(type))
    };
}
