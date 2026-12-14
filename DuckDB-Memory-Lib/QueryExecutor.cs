using System.Diagnostics;
using DuckDB.NET.Data;
using System.IO;

namespace DuckDb_Memory_Lib;

public static class QueryExecutor
{
    
    /// <summary>
    /// Creates a table with the provided column definitions.
    /// </summary>
    public static EnumsDuckMemory.Output CreateTable(DuckDBConnection db, string idDataBase, string idTable,
        List<string> headers, List<Type>? types = null)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);

        var fieldsDefinition = new List<string>();
        var noFields = headers.Count;

        if (types is null)
        {
            for (var i = 0; i < noFields; i++)
            {
                fieldsDefinition.Add(headers[i]);
            }
               
        }
        else
        {
            for (var i = 0; i < noFields; i++)
            {
                var t = NetTypeToDuckDbType.GetDuckDbType(types[i]);
                fieldsDefinition.Add(DuckTools.QuoteIdentifier(headers[i]) + " " + t);
            }
               
        }

        try
        {
            var tableName = $"{DuckTools.QuoteIdentifier(idDataBase)}.{DuckTools.QuoteIdentifier(idTable)}";
            var qry = $"CREATE TABLE IF NOT EXISTS {tableName}({string.Join(",", fieldsDefinition)})";
            using var cmd = new DuckDBCommand(qry, db);
            cmd.ExecuteNonQuery();
            
            return EnumsDuckMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return EnumsDuckMemory.Output.ERROR_TO_EXECUTE_QUERY;
        }

    }
    
    /// <summary>
    /// Creates or replaces a table from a parquet file.
    /// </summary>
    public static EnumsDuckMemory.Output CreateParquetTable(DuckDBConnection db, string idDataBase, string idTable, string parquetPathFile)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrWhiteSpace(parquetPathFile))
        {
            return EnumsDuckMemory.Output.PATH_IS_NULL_OR_EMPTY;
        }

        if (!File.Exists(parquetPathFile))
        {
            return EnumsDuckMemory.Output.PATH_NOT_FOUND;
        }

        try
        {
            var tableName = $"{DuckTools.QuoteIdentifier(idDataBase)}.{DuckTools.QuoteIdentifier(idTable)}";
            var parquetPath = parquetPathFile.Replace("'", "''");
            var qry = $"CREATE OR REPLACE TABLE {tableName} AS SELECT * FROM read_parquet('{parquetPath}');";
            using var cmd = new DuckDBCommand(qry, db);
            cmd.ExecuteNonQuery();

            return EnumsDuckMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return EnumsDuckMemory.Output.ERROR_TO_EXECUTE_QUERY;
        }
    }
    
    /// <summary>
    /// Creates or replaces a table from a semicolon-delimited CSV with a header.
    /// </summary>
    public static EnumsDuckMemory.Output CreateCsvTable(
        DuckDBConnection db, string idDataBase, string idTable, string csvPath) =>
        CreateCsvTable(db, idDataBase, idTable, csvPath, null);

    public static EnumsDuckMemory.Output CreateCsvTable(
        DuckDBConnection db, string idDataBase, string idTable, string csvPath,
        IReadOnlyList<(string Name, Type Type)>? schema)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrWhiteSpace(csvPath))
            return EnumsDuckMemory.Output.PATH_IS_NULL_OR_EMPTY;

        if (!File.Exists(csvPath))
            return EnumsDuckMemory.Output.PATH_NOT_FOUND;

        try
        {
            // Read through SharedFile so Excel or another process may keep the source open.
            // DuckDB opens paths natively, so stage a consistent readable copy first.
            var sharedReadPath = Path.Combine(Path.GetTempPath(), $"memorydb-{Guid.NewGuid():N}.csv");
            try
            {
                using (var source = MemoryDb_Lib.Shared.SharedFile.OpenRead(csvPath))
                using (var destination = new FileStream(sharedReadPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    source.CopyTo(destination);

            var table = $"{DuckTools.QuoteIdentifier(idDataBase)}.{DuckTools.QuoteIdentifier(idTable)}";
            var columnsOption = "";
            if (schema is not null)
            {
                var columns = schema.Select(column =>
                    $"'{column.Name.Replace("'", "''")}': '{NetTypeToDuckDbType.GetDuckDbType(column.Type)}'");
                columnsOption = $", columns = {{{string.Join(", ", columns)}}}";
            }

            using var cmd = new DuckDBCommand(
                $"CREATE OR REPLACE TABLE {table} AS SELECT * FROM read_csv(?, delim = ';', header = true{columnsOption})", db);
            cmd.Parameters.Add(new DuckDBParameter { Value = sharedReadPath });
            cmd.ExecuteNonQuery();
            return EnumsDuckMemory.Output.SUCCESS;
            }
            finally
            {
                if (File.Exists(sharedReadPath))
                    File.Delete(sharedReadPath);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return EnumsDuckMemory.Output.ERROR_TO_EXECUTE_QUERY;
        }
    }

    /// <summary>
    /// Executes a SQL statement and returns the resulting rows.
    /// </summary>
    public static (EnumsDuckMemory.Output, List<Dictionary<string, object>>) ExecuteQryReader(DuckDBConnection db, string qry)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        try
        {
            using var cmd = new DuckDBCommand(qry, db);
            using var qryResult = cmd.ExecuteReader();

            var resultList = new List<Dictionary<string, object>>();

            if (qryResult.HasRows)
            {
                while (qryResult.Read())
                {
                    resultList.Add(Enumerable.Range(0, qryResult.FieldCount)
                        .ToDictionary(qryResult.GetName, qryResult.GetValue));
                }
            }

            return (EnumsDuckMemory.Output.SUCCESS, resultList);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return (EnumsDuckMemory.Output.ERROR_TO_EXECUTE_QUERY, []);
        }
    }

    /// <summary>
    /// Executes a parameterized SQL statement and returns the resulting rows.
    /// </summary>
    public static (EnumsDuckMemory.Output, List<Dictionary<string, object>>) ExecuteQryReader(DuckDBConnection db, string qry, Dictionary<string, string> parameters)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        try
        {
            using var cmd = new DuckDBCommand(qry, db);
            foreach (var parameter in parameters)
            {
                cmd.Parameters.Add(new DuckDBParameter(
                    NormalizeParameterName(parameter.Key),
                    parameter.Value));
            }

            using var qryResult = cmd.ExecuteReader();
            var resultList = new List<Dictionary<string, object>>();

            if (qryResult.HasRows)
            {
                while (qryResult.Read())
                {
                    resultList.Add(Enumerable.Range(0, qryResult.FieldCount)
                        .ToDictionary(qryResult.GetName, qryResult.GetValue));
                }
            }

            return (EnumsDuckMemory.Output.SUCCESS, resultList);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return (EnumsDuckMemory.Output.ERROR_TO_EXECUTE_QUERY, []);
        }
    }

    private static string NormalizeParameterName(string parameterName)
    {
        return parameterName.TrimStart('@', '$', ':');
    }
}
