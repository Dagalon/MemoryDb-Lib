using ExcelDna.Integration;

namespace XLS_Memory_Lib;

public static class MemoryDbDuckDbExcelFunctions
{
    private const string Category = "Memory DB - DuckDB";

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.CREATE_DB", Description = "Opens or creates a named DuckDB in-memory connection, optionally from a database file path.", Category = Category, IsThreadSafe = true)]
    public static string Open(string name, string path)
    {
        using var operationScope = Manager.AcquireOperation(name);
        try
        {
            var conn = Manager.GetConnection(name);
            var output = DuckDb_Memory_Lib.DuckTools.CreateDatabase(conn, NullIfBlank(name), NullIfBlank(path));

            return ExcelOutput.FromStatus(output);
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.ATTACH", Description = "Attaches a DuckDB database file or in-memory database to an existing connection.", Category = Category, IsThreadSafe = true)]
    public static string Attach(string alias, string databaseId, string path = "", bool removeIfExist = false)
    {
        using var operationScope = Manager.AcquireOperation(alias);
        try
        {
            var connection = Manager.GetConnection(alias);
            return ExcelOutput.FromStatus(DuckDb_Memory_Lib.DuckTools.AttachedDataBase(connection, NullIfBlank(path), NullIfBlank(databaseId), removeIfExist));
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.DATABASES", Description = "Lists attached DuckDB databases for a named connection.", Category = Category, IsThreadSafe = true)]
    public static object[,] Databases(string databaseId)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            var names = DuckDb_Memory_Lib.DuckTools.GetListDataBase(Manager.GetConnection(databaseId)) ?? [];
            return Tables.Vector("Database", names);
        }
        catch (Exception ex)
        {
            return Tables.ErrorTable(ex.Message);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.TABLES", Description = "Lists DuckDB tables in the selected attached database.", Category = Category, IsThreadSafe = true)]
    public static object[,] TablesList(string databaseId, object dependency)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            var (status, tables) = DuckDb_Memory_Lib.DuckTools.GetListTables(Manager.GetConnection(databaseId), string.IsNullOrWhiteSpace(databaseId) ? "main" : databaseId);
            return status == DuckDb_Memory_Lib.EnumsDuckMemory.Output.SUCCESS
                ? Tables.Vector("Table", tables ?? [])
                : Tables.ErrorTable(status.ToString());
        }
        catch (Exception ex)
        {
            return Tables.ErrorTable(ex.Message);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.CREATE.TABLE", Description = "Creates a DuckDB table from an Excel range or a semicolon-delimited CSV. CSV types are inferred from the first data row.", Category = Category, IsThreadSafe = true)]
    public static string CreateTable(string databaseId, string table, object[,] range, object dependency,
        [ExcelArgument(Description = "Optional CSV path. When provided, the Excel range is ignored.")] string path = "")
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            if (string.IsNullOrEmpty(path))
            {
                var rangeOutput = Relational.RelationalCreateTable(table, range, databaseId, isDuckDb: true);
                return ExcelOutput.FromOperationString(rangeOutput);
            }

            var schema = CsvFirstRowSchema.Read(path);
            var connection = Manager.GetConnection(databaseId);
            var output = DuckDb_Memory_Lib.QueryExecutor.CreateCsvTable(
                connection, string.IsNullOrWhiteSpace(databaseId) ? "main" : databaseId, table, path, schema);
            return ExcelOutput.FromStatus(output);
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.CREATE.CSV.TABLE", Description = "Creates or replaces a DuckDB table from a semicolon-delimited CSV with headers.", Category = Category, IsThreadSafe = true)]
    public static string CreateCsvTable(string databaseId, string table, string csvPath, object dependency)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            var connection = Manager.GetConnection(databaseId);
            var output = DuckDb_Memory_Lib.QueryExecutor.CreateCsvTable(
                connection, string.IsNullOrWhiteSpace(databaseId) ? "main" : databaseId, table, csvPath);
            return ExcelOutput.FromStatus(output);
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.CREATE.PARQUET.TABLE", Description = "Creates or replaces a DuckDB table from a parquet file path.", Category = Category, IsThreadSafe = true)]
    public static string CreateParquetTable(string databaseId, string table, string parquetPath, object dependency)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            var connection = Manager.GetConnection(databaseId);
            var output = DuckDb_Memory_Lib.QueryExecutor.CreateParquetTable(
                connection,
                string.IsNullOrWhiteSpace(databaseId) ? "main" : databaseId,
                table,
                parquetPath);

            return ExcelOutput.FromStatus(output);
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.INSERT", Description = "Inserts rows into a DuckDB table from an Excel range. First row must contain headers.", Category = Category, IsThreadSafe = true)]
    public static string Insert(string databaseId, string table, object[,] range, object dependency)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        if (!Tables.TryRangeToHeadersAndValues(range, out var headers, out var values, out var error)) return ExcelOutput.Error(error);
        try
        {
            Relational.RelationalInsertRows(table, headers, values, databaseId, isDuckDb: true);
            return ExcelOutput.Success;
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.EXECUTE", Description = "Executes a non-query SQL statement against a named DuckDB connection.", Category = Category, IsThreadSafe = true)]
    public static string Execute(string databaseId, string sql, object dependency) => Relational.RelationalExecute(databaseId, sql, isDuckDb: true);

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.SCALAR", Description = "Executes a scalar SQL query against a named DuckDB connection.", Category = Category, IsThreadSafe = true)]
    public static object Scalar(string databaseId, string sql, object dependency) => Relational.RelationalScalar(databaseId, sql, isDuckDb: true);

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.QUERY", Description = "Executes a DuckDB query or a SQL file and spills the result as a two-dimensional array.", Category = Category, IsThreadSafe = true)]
    public static object[,] Query(string databaseId, string sql, bool includeHeaders, object[,] parameters, object dependency)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            var sqlText = DuckDb_Memory_Lib.DuckTools.ResolveSql(sql);
            return Relational.RelationalQuery(databaseId, sqlText, includeHeaders, isDuckDb: true, parameters: parameters);
        }
        catch (Exception ex)
        {
            return new object[,] { { ExcelOutput.Error(ex) } };
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.DROP.TABLE", Description = "Drops a DuckDB table from the selected attached database.", Category = Category, IsThreadSafe = true)]
    public static string? DropTable(string databaseId, string table)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        try
        {
            var (status, msg) = DuckDb_Memory_Lib.DuckTools.DropTable(Manager.GetConnection(databaseId), databaseId, table);
            return status.Output switch
            {
                DuckDb_Memory_Lib.EnumsDuckMemory.Output.SUCCESS => ExcelOutput.Success,
                DuckDb_Memory_Lib.EnumsDuckMemory.Output.TABLE_NOT_FOUND => ExcelOutput.Error(msg ?? status.Output.ToString()),
                _ => ExcelOutput.Error(status.ExceptionMessage ?? status.Output.ToString())
            };
        }
        catch (Exception ex)
        {
            return ExcelOutput.Error(ex);
        }
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.CLOSE", Description = "Closes a named DuckDB connection.", Category = Category, IsThreadSafe = true)]
    public static string Close(string databaseId)
    {
        using var operationScope = Manager.AcquireOperation(databaseId);
        Manager.CloseConnection(databaseId);
        return ExcelOutput.Success;
    }

    [ExcelFunction(Name = "MEMORY_DB.DUCKDB.CLOSE.ALL", Description = "Closes all DuckDB connections.", Category = Category, IsThreadSafe = true)]
    public static string CloseAll()
    {
        Manager.CloseAllConnections();
        return ExcelOutput.Success;
    }

    private static DuckDb_Memory_Lib.ConnectionManager Manager => DuckDb_Memory_Lib.ConnectionManager.GetInstance();
    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
