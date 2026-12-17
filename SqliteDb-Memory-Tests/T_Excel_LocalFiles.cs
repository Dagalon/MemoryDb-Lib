using XLS_Memory_Lib;

namespace SqliteDb_Memory_Tests;

public class ExcelLocalFiles
{
    [TestCase(true)]
    [TestCase(false)]
    public void ExcelCsvFirstRowUsesOnlyTheFirstDataRowForTypes(bool duck)
    {
        var path = Path.GetTempFileName();
        var alias = "csv" + Guid.NewGuid().ToString("N");
        try
        {
            var status = duck ? MemoryDbDuckDbExcelFunctions.Open(alias, "") : MemoryDbSqliteExcelFunctions.Open(alias, "");
            Assert.That(status, Is.EqualTo("SUCCESS"));

            var unusedRange = new object[0, 0];
            string Import() => duck
                ? MemoryDbDuckDbExcelFunctions.CreateTable(alias, "items", unusedRange, 0, path)
                : MemoryDbSqliteExcelFunctions.CreateTable(alias, "items", unusedRange, path, 0);

            File.WriteAllText(path, "id;code;date;active\n1;;2025-01-15;true\n2;007;2025-01-16;false\n");
            Assert.That(Import(), Is.EqualTo("SUCCESS"));
            var sql = $"SELECT code FROM {alias}.items WHERE id = 2";
            var code = duck
                ? MemoryDbDuckDbExcelFunctions.Scalar(alias, sql, 0)
                : MemoryDbSqliteExcelFunctions.Scalar(alias, sql, 0);
            Assert.That(code.ToString(), Is.EqualTo("7"));

            File.WriteAllText(path, "id;code\n1;ok\nbad;invalid\n");
            var resultImport = Import();
            Assert.That(resultImport, !Does.Contain("ERROR"));
        }
        finally
        {
            if (duck) MemoryDbDuckDbExcelFunctions.Close(alias);
            else MemoryDbSqliteExcelFunctions.Close(alias);
            File.Delete(path);
        }
    }

    [Test]
    public void DuckDbExcelCreatesTableFromCsvPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"duck'{Guid.NewGuid():N}.csv");
        var alias = "csv" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(path, "id;name\n42;\"Ana;Lopez\"\n");
            Assert.That(MemoryDbDuckDbExcelFunctions.Open(alias, ""), Is.EqualTo("SUCCESS"));
            Assert.That(MemoryDbDuckDbExcelFunctions.CreateCsvTable(alias, "items", path, 0), Is.EqualTo("SUCCESS"));
            var value = MemoryDbDuckDbExcelFunctions.Scalar(alias, $"SELECT name FROM {alias}.items WHERE id = 42", 0);
            Assert.That(value, Is.EqualTo("Ana;Lopez"));
        }
        finally
        {
            MemoryDbDuckDbExcelFunctions.Close(alias);
            File.Delete(path);
        }
    }

    [Test]
    public void LiteDbExcelCreatesCollectionAndRollsBackInvalidCsvReplacement()
    {
        var path = Path.GetTempFileName();
        var alias = "csv" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.That(MemoryDbLiteDbExcelFunctions.Create(alias), Is.EqualTo("SUCCESS"));
            File.WriteAllText(path, "code;name\n007;\"Ana;Lopez\"\n");
            Assert.That(MemoryDbLiteDbExcelFunctions.CreateCsvCollection(alias, "items", path, 0), Is.EqualTo("SUCCESS"));

            File.WriteAllText(path, "code;name\n008;Luis\n009\n");
            Assert.That(MemoryDbLiteDbExcelFunctions.CreateCsvCollection(alias, "items", path, 0), Does.Contain("ERROR"));

            var manager = LiteDb_Memory_Lib.ConnectionManager.Instance();
            var documents = manager.GetCollection<LiteDB.BsonDocument>(alias, "items")!.FindAll().ToArray();
            Assert.That(documents, Has.Length.EqualTo(1));
            Assert.That(documents[0]["code"].AsString, Is.EqualTo("007"));
            Assert.That(documents[0]["name"].AsString, Is.EqualTo("Ana;Lopez"));
        }
        finally
        {
            MemoryDbLiteDbExcelFunctions.Close(alias);
            File.Delete(path);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CreateDbCanOpenAndReopenLocalFile(bool duck)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var alias = "local" + Guid.NewGuid().ToString("N");
        try
        {
            for (var pass = 0; pass < 2; pass++)
            {
                var status = duck ? MemoryDbDuckDbExcelFunctions.Open(alias, path) : MemoryDbSqliteExcelFunctions.Open(alias, path);
                Assert.That(status, Does.Not.Contain("ERROR"));
                var manager = duck
                    ? (System.Data.Common.DbConnection)DuckDb_Memory_Lib.ConnectionManager.GetInstance().GetConnection(alias)
                    : SqliteDB_Memory_Lib.ConnectionManager.GetInstance().GetConnection(alias);
                using (var cmd = manager.CreateCommand())
                {
                    cmd.CommandText = pass == 0
                        ? $"CREATE TABLE {alias}.items(id INTEGER); INSERT INTO {alias}.items VALUES (42)"
                        : $"SELECT id FROM {alias}.items";
                    if (pass == 0) cmd.ExecuteNonQuery();
                    else Assert.That(Convert.ToInt32(cmd.ExecuteScalar()), Is.EqualTo(42));
                }
                if (duck) MemoryDbDuckDbExcelFunctions.Close(alias);
                else MemoryDbSqliteExcelFunctions.Close(alias);
            }
        }
        finally
        {
            if (duck) MemoryDbDuckDbExcelFunctions.Close(alias);
            else MemoryDbSqliteExcelFunctions.Close(alias);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}
