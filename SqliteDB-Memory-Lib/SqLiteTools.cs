using MemoryDb_Lib.Shared;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SqliteDB_Memory_Lib;

public static partial class SqLiteLiteTools
{
    /// <summary>
    /// Creates or attaches an SQLite database to the provided connection.
    /// </summary>
    public static SqliteOperationResult CreateDatabase(SqliteConnection connection, string? idDataBase, string? path,
        bool walMode = false)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(connection);
        var listDataBase = GetListDataBase(connection);

        if (listDataBase != null && idDataBase != null && listDataBase.Contains(idDataBase))
        {
            return EnumsSqliteMemory.Output.SUCCESS;
        }

        if (string.IsNullOrEmpty(idDataBase))
        {

            if (string.IsNullOrEmpty(path))
            {
                return EnumsSqliteMemory.Output.PATH_AND_ID_IS_NULL_OR_EMPTY;
            }
                   
            idDataBase = Path.GetFileName(path).Split('.')[0];
        }
               
        var attachedOutPut = AttachedDataBase(connection, path, idDataBase);

        if (attachedOutPut != EnumsSqliteMemory.Output.SUCCESS)
        {
            return attachedOutPut;
        }

        if (!string.IsNullOrEmpty(path))
        {
            KeeperRegisterIdDataBase.Register(path, idDataBase);
        }
        if (walMode)
        {
            var walOutput = ActivateWalMode(connection);
            if (!walOutput.IsSuccess)
            {
                return walOutput;
            }
        }

        return EnumsSqliteMemory.Output.SUCCESS;
    }

    /// <summary>
    /// Creates a table inside the provided database and optionally seeds it with data.
    /// </summary>
    public static SqliteOperationResult CreateTable(SqliteConnection db, string idDataBase, string idTable, List<string> headers, object[,]? values)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(idDataBase))
        {
            idDataBase = "main";
        }

        try
        {
            DropTable(db, idDataBase, idTable);
            QueryExecutor.CreateTable(db, idDataBase, idTable, values, headers);
            if (values != null)
            {
                QueryExecutor.Insert(db, idDataBase, idTable, headers, values, "");
            }
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }
    
    /// <summary>
    /// Escapes and quotes a SQL identifier (such as a table, column, or database name)
    /// so it can be safely used in SQLite statements, including identifiers containing
    /// reserved keywords, spaces, or special characters.
    /// </summary>
    
    public static string QuoteIdentifier(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("SQL identifier cannot be null or empty.", nameof(identifier));

        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }
    
    /// <summary>
    /// Generates a unique SQL parameter name for use in parameterized SQLite commands.
    /// </summary>
    public static string ParameterName(int index)
    {
        return "@p" + index;
    }


    /// <summary>
    /// Creates a table and populates it with data imported from a CSV file.
    /// </summary>
    public static SqliteOperationResult CreateTable(SqliteConnection db, string idDataBase, string idTable, string pathCsvValues)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(idDataBase))
            idDataBase = "main";
        if (string.IsNullOrEmpty(pathCsvValues))
            return EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY;
        if (!File.Exists(Path.GetFullPath(pathCsvValues)))
            return EnumsSqliteMemory.Output.PATH_NOT_FOUND;

        const int batchSize = 5000;
        try
        {
            string[] fields;
            List<Type> types;
            using (var reader = SharedFile.OpenText(pathCsvValues))
            using (var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                Delimiter = ";",
            }))
            {
                if (!csv.Read())
                    throw new InvalidDataException("Empty CSV file.");
                csv.ReadHeader();
                fields = csv.HeaderRecord ?? throw new InvalidDataException("CSV file has no header row.");
                if (fields.Length == 0)
                    throw new InvalidDataException("CSV file has no header row.");

                var fieldIndexes = fields.Select(field => csv.GetFieldIndex(field)).ToArray();
                types = Enumerable.Repeat(typeof(string), fields.Length).ToList();
                var hasType = new bool[fields.Length];
                while (csv.Read())
                {
                    for (var j = 0; j < fields.Length; j++)
                    {
                        var parsed = NetTypeToSqLiteType.StrTryParse(csv.GetField(fieldIndexes[j]));
                        if (parsed.Item1 is null)
                            continue;
                        var currentType = parsed.Item2;
                        if (!hasType[j])
                        {
                            types[j] = currentType;
                            hasType[j] = true;
                        }
                        else if (types[j] != currentType)
                        {
                            types[j] = typeof(string);
                        }
                    }
                }
                for (var j = 0; j < fields.Length; j++)
                    if (!hasType[j]) types[j] = typeof(string);
            }

            DropTable(db, idDataBase, idTable);
            QueryExecutor.CreateTable(db, idDataBase, idTable, null, [.. fields], types);
            using var insertTransaction = db.BeginTransaction();
            var batch = new List<object[]>(batchSize);
            using (var reader = SharedFile.OpenText(pathCsvValues))
            using (var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                Delimiter = ";",
            }))
            {
                csv.Read();
                csv.ReadHeader();
                var fieldIndexes = fields.Select(field => csv.GetFieldIndex(field)).ToArray();
                while (csv.Read())
                {
                    var row = new object[fields.Length];
                    for (var j = 0; j < fields.Length; j++)
                        row[j] = NetTypeToSqLiteType.StrTryParse(csv.GetField(fieldIndexes[j])).Item1;
                    batch.Add(row);
                    if (batch.Count == batchSize)
                    {
                        InsertCsvBatch(db, insertTransaction, idDataBase, idTable, fields, batch);
                        batch.Clear();
                    }
                }
            }
            if (batch.Count > 0)
                InsertCsvBatch(db, insertTransaction, idDataBase, idTable, fields, batch);
            insertTransaction.Commit();
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.ERROR_TO_WRITE_CSV, ex.Message);
        }
    }

    private static void InsertCsvBatch(SqliteConnection db, SqliteTransaction transaction, string database,
        string table, string[] fields, List<object[]> rows)
    {
        var quotedTable = $"{QuoteIdentifier(database)}.{QuoteIdentifier(table)}";
        var quotedFields = fields.Select(QuoteIdentifier).ToArray();
        var parameterNames = Enumerable.Range(0, fields.Length).Select(ParameterName).ToArray();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO {quotedTable} ({string.Join(", ", quotedFields)}) VALUES ({string.Join(", ", parameterNames)})";
        var parameters = new SqliteParameter[fields.Length];
        for (var j = 0; j < fields.Length; j++)
        {
            parameters[j] = command.CreateParameter();
            parameters[j].ParameterName = parameterNames[j];
            command.Parameters.Add(parameters[j]);
        }
        command.Prepare();
        foreach (var row in rows)
        {
            var hasValue = false;
            for (var j = 0; j < fields.Length; j++)
            {
                parameters[j].Value = row[j] ?? DBNull.Value;
                hasValue |= row[j] is not null && !string.IsNullOrEmpty(row[j].ToString());
            }
            if (hasValue)
                command.ExecuteNonQuery();
        }
    }
    /// <summary>
    /// Write to csv rom two-dimensional array.
    /// </summary>
    public static SqliteOperationResult ArrayToCsv(object[,] data, string filePath)
    {
        try
        {
            using var writer = new StreamWriter(filePath);
            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                Delimiter = ";"
            };
            using var csv = new CsvWriter(writer, config);


            var rows = data.GetLength(0);
            var cols = data.GetLength(1);

            for (var row = 0; row < rows; row++)
            {
                for (var col = 0; col < cols; col++)
                {
                    csv.WriteField(data[row, col]);
                }

                csv.NextRecord();
            }

            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.ERROR_TO_WRITE_CSV, ex.Message);
        }
    }

    /// <summary>
    /// Inserts rows into the target table by using the contents of a CSV file.
    /// </summary>
    public static SqliteOperationResult Insert(SqliteConnection db, string idDataBase, string idTable,
        string pathCsvValues, string extraEnd, string delimiter=";")
    {
        if (string.IsNullOrEmpty(pathCsvValues))
        {
            return EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY;
        }

        if (!File.Exists(Path.GetFullPath(pathCsvValues)))
        {
            return EnumsSqliteMemory.Output.PATH_NOT_FOUND;
        }

        try
        {
            using var reader = SharedFile.OpenText(pathCsvValues);
            var config = new CsvHelper.Configuration.CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = true,
                Delimiter = delimiter
            };
            using var csv = new CsvReader(reader, config);

            csv.Read();
            csv.ReadHeader();

            if (csv.HeaderRecord != null)
            {
                var fieldsToInsert = csv.HeaderRecord.ToList();
               
                var values = new List<List<object>>();
               
                while (csv.Read())
                {
                    var row = fieldsToInsert.Select(field => NetTypeToSqLiteType.StrTryParse(csv.GetField(field))).Select(fieldValue => fieldValue.Item1).ToList();

                    values.Add(row);
                }
                reader.Close();
               
                var noRows = values.Count;
                var noColumns = fieldsToInsert.Count;
                var arrayValues = new object[noRows, noColumns];
                for (var i = 0; i < noRows; i++)
                {
                    for (var j = 0; j < noColumns; j++)
                    {
                        arrayValues[i, j] = values[i][j];
                    }
                }

                var insertResult = Insert(db, idDataBase, idTable, fieldsToInsert, arrayValues, extraEnd);
                return insertResult;
            }
            
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }
       
    /// <summary>
    /// Inserts rows into the target table by using the provided in-memory matrix.
    /// </summary>
    public static SqliteOperationResult Insert(SqliteConnection db, string idDataBase, string idTable, List<String> fields,
        object[,] values, string? extraEnd = null)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);

        if (string.IsNullOrEmpty(idDataBase))
        {
            idDataBase = "main";
        }

        try
        {
            QueryExecutor.Insert(db, idDataBase, idTable, fields, values, extraEnd);
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }

    /// <summary>
    /// Executes a raw SELECT query and returns the rows as dictionaries.
    /// </summary>
    public static List<Dictionary<string, object>> Select(SqliteConnection db, string qry)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        return QueryExecutor.ExecuteQryReader(db, qry);
    }

    /// <summary>
    /// Creates a new SQLite connection using the provided path or an in-memory data source.
    /// </summary>
    public static SqliteConnection GetInstance(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return new SqliteConnection("Data Source=:memory:;Cache=Shared");
        }

        return new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString());
    }

    /// <summary>
    /// Attaches an external database file to the provided connection, creating the file when required.
    /// </summary>
    public static SqliteOperationResult AttachedDataBase(SqliteConnection db, string? path, string? aliasDataBase, bool removeIfExist=false)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        try
        {
            if (!string.IsNullOrEmpty(path))
            {
                path = Path.GetFullPath(path);
                if (removeIfExist && File.Exists(path))
                    File.Delete(path);
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                // Let the database engine initialize the file.
            }
            var strConnection = (string.IsNullOrEmpty(path) ? ":memory:" : path).Replace("'", "''");
            var attachedQry = string.IsNullOrEmpty(aliasDataBase)
                ? $"ATTACH '{strConnection}'"
                : $"ATTACH '{strConnection}' AS {QuoteIdentifier(aliasDataBase)}";

            try
            {
                using var cmd = new SqliteCommand(attachedQry, db);
                cmd.ExecuteNonQuery();
            }
            catch (SqliteException ex)
            {
                CaptureException(ex);
                return new(EnumsSqliteMemory.Output.ERROR_TO_ATTACHED_DATABASE, ex.Message);
            }

            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }

    /// <summary>
    /// Enables write-ahead logging on the supplied SQLite connection.
    /// </summary>
    public static SqliteOperationResult ActivateWalMode(SqliteConnection db)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        try
        {
            using var cmd = new SqliteCommand("PRAGMA journal_mode = 'wal'", db);
            cmd.ExecuteNonQuery();
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }

    /// <summary>
    /// Retrieves the list of database aliases attached to the connection.
    /// </summary>
    public static List<string>? GetListDataBase(SqliteConnection db)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);

        using var cmd = new SqliteCommand("PRAGMA database_list", db);
        using var dataBases = cmd.ExecuteReader();
        List<string> idList = [];

        while (dataBases.Read())
        {
            idList.Add(dataBases[1].ToString()!);
        }

        return idList;
    }
    
    /// <summary>
    /// Resolves the specified SQL input by reading it from a text file when a valid file path is provided; otherwise, returns the input as a SQL statement.
    /// </summary>
    
    public static string ResolveSql(string sqlOrPath)
    {
        if (string.IsNullOrWhiteSpace(sqlOrPath))
            throw new ArgumentException("SQL query or file path cannot be empty.", nameof(sqlOrPath));

        return File.Exists(sqlOrPath) ? SharedFile.ReadAllText(sqlOrPath) : sqlOrPath;
    }

    /// <summary>
    /// Retrieves the list of tables contained in the specified database alias.
    /// </summary>
    public static (SqliteOperationResult Output, List<string>? Tables) GetListTables(SqliteConnection db, string idDataBase)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(idDataBase))
        {
            idDataBase = "main";
        }

        var dataBases = GetListDataBase(db);

        if (dataBases == null || !dataBases.Contains(idDataBase))
        {
            return (EnumsSqliteMemory.Output.DB_NOT_FOUND, null);
        }

        try
        {
            List<string>? tables = [];
            var qry = $"SELECT name FROM {QuoteIdentifier(idDataBase)}.sqlite_master WHERE type = 'table'";
            using var cmd = new SqliteCommand(qry, db);
            using var qryReader = cmd.ExecuteReader();

            while (qryReader.Read())
            {
                tables.Add(qryReader[0].ToString()!);
            }
            if (tables.Count > 0)
            {
                return (EnumsSqliteMemory.Output.SUCCESS, tables);
            }

            tables.Add(NoTablesMessage(idDataBase));
            return (EnumsSqliteMemory.Output.SUCCESS, tables);
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return (new SqliteOperationResult(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message), null);
        }
    }

    /// <summary>
    /// Executes a SQL script stored on disk that does not return rows.
    /// </summary>
    public static SqliteOperationResult ExecuteQryNotReader(SqliteConnection db, string qryFilePath, Dictionary<string, string>? parameters)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(qryFilePath))
        {
            return EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY;
        }

        if (!File.Exists(Path.GetFullPath(qryFilePath)))
        {
            return EnumsSqliteMemory.Output.PATH_NOT_FOUND;
        }

        try
        {
            var qryToExecute = SharedFile.ReadAllText(qryFilePath);
                   
            if (parameters == null)
            {
                QueryExecutor.ExecuteQryNotReader(db, qryToExecute);
            }
            else
            {
                QueryExecutor.ExecuteQryNotReader(db, qryToExecute, parameters);
            }
            
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }

    /// <summary>
    /// Loads a SQL script and replaces the specified placeholders with the provided values.
    /// </summary>
    public static (SqliteOperationResult Output, string? Sql) SubstituteParameters(string qryFilePath, Dictionary<string, string> parameters)
    {
        if (string.IsNullOrEmpty(qryFilePath))
        {
            return (EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY, null);
        }

        if (!File.Exists(Path.GetFullPath(qryFilePath)))
        {
            return (EnumsSqliteMemory.Output.PATH_NOT_FOUND, null);
        }

        try
        {
            var qry = SharedFile.ReadAllText(qryFilePath);

            var result = parameters.Keys.Aggregate(qry, (current, param) => current.Replace(param, parameters[param], StringComparison.OrdinalIgnoreCase));
            return (EnumsSqliteMemory.Output.SUCCESS, result);
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return (new SqliteOperationResult(EnumsSqliteMemory.Output.PATH_NOT_FOUND, ex.Message), null);
        }
    }
    
    /// <summary>
    /// Executes a SQL script stored on disk and returns the resulting rows.
    /// </summary>
    public static (SqliteOperationResult Output, List<Dictionary<string, object>>? Rows) ExecuteQryReader(SqliteConnection db, string qryFilePath, Dictionary<string, string>? parameters)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(qryFilePath))
        {
            return (EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY, null);
        }

        if (!File.Exists(Path.GetFullPath(qryFilePath)))
        {
            return (EnumsSqliteMemory.Output.PATH_NOT_FOUND, null);
        }

        try
        {
            var qryToExecute = SharedFile.ReadAllText(qryFilePath);
                   
            var result = parameters is null ? QueryExecutor.ExecuteQryReader(db, qryToExecute) 
                : QueryExecutor.ExecuteQryReader(db, qryToExecute, parameters);
            
            return (EnumsSqliteMemory.Output.SUCCESS, result);
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return (new SqliteOperationResult(EnumsSqliteMemory.Output.PATH_NOT_FOUND, ex.Message), null);
        }
    }

    /// <summary>
    /// Persists the contents of an attached database to a new file on disk.
    /// </summary>
    public static SqliteOperationResult SaveDataBase(SqliteConnection db, string idDataBase, string idPathFile)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(idDataBase))
        {
            idDataBase = "main";
        }

        if (string.IsNullOrEmpty(idPathFile))
        {
            return EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY;
        }

        try
        {
            using SqliteConnection destination = new SqliteConnection($"Data Source={idPathFile}");
            destination.Open();
            db.BackupDatabase(destination, "main", idDataBase);
            destination.Close();
            
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }

    /// <summary>
    /// Identifies the parameter placeholders present in the provided SQL script.
    /// </summary>
    public static (SqliteOperationResult Output, object[]? Parameters) GetListParameters(string qryFilePath, string qry)
    {
        var qryToExecute = "";  
        if (string.IsNullOrEmpty(qry))
        {
            if (string.IsNullOrEmpty(qryFilePath))
            {
                return (EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY, null);
            }

            if (!File.Exists(qryFilePath))
            {
                return (EnumsSqliteMemory.Output.PATH_NOT_FOUND, null);
            }

            try
            {
                qryToExecute = SharedFile.ReadAllText(qryFilePath);
            }
            catch (Exception ex)
            {
                CaptureException(ex);
                return (new SqliteOperationResult(EnumsSqliteMemory.Output.PATH_NOT_FOUND, ex.Message), null);
            }
        }
        else
        {
            qryToExecute = qry;
        }

        if (!qryToExecute.Contains('@')) 
            return (EnumsSqliteMemory.Output.SUCCESS, new object[] { string.Empty });
            
        var matchExpression = MyRegex().Matches(qryToExecute);
        var result = matchExpression.OfType<Match>().ToList().Select(object (m) => m.Value).ToArray().Distinct().ToArray();
        
        return (EnumsSqliteMemory.Output.SUCCESS, result);
    }

    /// <summary>
    /// Drops a table from the specified database alias when it exists.
    /// </summary>
    public static (SqliteOperationResult Output, string? Message) DropTable(SqliteConnection db, string idDataBase, string idTable)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(idDataBase))
        {
            idDataBase = "main";
        }

        var tablesResult = GetListTables(db, idDataBase);
        if (tablesResult.Item1 != EnumsSqliteMemory.Output.SUCCESS)
        {
            return (tablesResult.Item1, ErrorAccessingDatabaseMessage(idDataBase));
        }

        var listTables = tablesResult.Item2;
        if (listTables == null || !listTables.Contains(idTable))
            return (EnumsSqliteMemory.Output.TABLE_NOT_FOUND, TableNotFoundMessage(idDataBase, idTable));

        try
        {
            var qry = $"DROP TABLE {QuoteIdentifier(idDataBase)}.{QuoteIdentifier(idTable)}";
            using var cmd = new SqliteCommand(qry, db);
            cmd.ExecuteNonQuery();
            return (EnumsSqliteMemory.Output.SUCCESS, string.Empty);
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return (new SqliteOperationResult(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message), ErrorDroppingTableMessage(idDataBase, idTable));
        }
    }

    /// <summary>
    /// Detaches a database alias from the connection.
    /// </summary>
    public static SqliteOperationResult DeleteDataBase(SqliteConnection db, string idDatabase)
    {
        using var operationScope = new MemoryDb_Lib.Shared.OperationScope(db);
        if (string.IsNullOrEmpty(idDatabase))
        {
            return EnumsSqliteMemory.Output.PATH_IS_NULL_OR_EMPTY;
        }

        try
        {
            var qry = $"DETACH DATABASE {QuoteIdentifier(idDatabase)}";
            using var cmd = new SqliteCommand(qry, db);
            cmd.ExecuteNonQuery();
            return EnumsSqliteMemory.Output.SUCCESS;
        }
        catch (Exception ex)
        {
            CaptureException(ex);
            return new(EnumsSqliteMemory.Output.DB_NOT_FOUND, ex.Message);
        }
    }

    private static string NoTablesMessage(string idDataBase) => $"Database '{idDataBase}' does not contain tables.";

    private static string ErrorAccessingDatabaseMessage(string idDataBase) => $"Error accessing database '{idDataBase}'.";

    private static string TableNotFoundMessage(string idDataBase, string idTable) => $"Database '{idDataBase}' does not contain table '{idTable}'.";

    private static string ErrorDroppingTableMessage(string idDataBase, string idTable) => $"Error dropping table '{idTable}' from database '{idDataBase}'.";

    private static void CaptureException(Exception exception)
    {
        Debug.WriteLine(exception);
    }

    [GeneratedRegex(@"@[A-za-z0-9]+")]
    private static partial Regex MyRegex();
}
