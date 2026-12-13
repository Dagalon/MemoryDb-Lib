using System.Diagnostics;
using SqliteDB_Memory_Lib;

namespace SqliteDb_Memory_Tests;

public class CsvImportPerformance
{
    [Test]
    [Explicit("Requires an external semicolon-delimited CSV with a header.")]
    public void MeasureCreateTableFromCsv() => MeasureImport(useExplicitSchema: false);

    [Test]
    [Explicit("Requires the benchmark CSV with its original eight columns.")]
    public void MeasureCreateTableFromCsvWithSchema() => MeasureImport(useExplicitSchema: true);

    private static void MeasureImport(bool useExplicitSchema)
    {
        var path = Environment.GetEnvironmentVariable("MEMORYDB_BENCHMARK_CSV")
            ?? @"C:\Users\david\Desktop\fake_data.csv";

        Assert.That(File.Exists(path), Is.True, $"CSV file not found: {path}");
        var fileSize = new FileInfo(path).Length;
        var schema = new (string Name, Type Type)[]
        {
            ("id", typeof(int)),
            ("date", typeof(DateTime)),
            ("active", typeof(bool)),
            ("amount", typeof(double)),
            ("category", typeof(string)),
            ("city", typeof(string)),
            ("stock", typeof(int)),
            ("description", typeof(string))
        };

        using var db = SqLiteLiteTools.GetInstance(null);
        db.Open();

        var stopwatch = Stopwatch.StartNew();
        var result = useExplicitSchema
            ? SqLiteLiteTools.CreateTable(db, "main", "benchmark_items", path, schema)
            : SqLiteLiteTools.CreateTable(db, "main", "benchmark_items", path);
        stopwatch.Stop();

        Assert.That(result.IsSuccess, Is.True, $"Import failed: {result}");

        using var query = db.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM benchmark_items";
        var rowCount = Convert.ToInt64(query.ExecuteScalar());
        Assert.That(rowCount, Is.GreaterThan(0), "The CSV must contain at least one data row.");

        var seconds = stopwatch.Elapsed.TotalSeconds;
        TestContext.Out.WriteLine(
            $"CreateTable: {seconds:F3} s | {fileSize:N0} bytes | {rowCount:N0} rows | " +
            $"{fileSize / 1_000_000d / seconds:F2} MB/s | {rowCount / seconds:N0} rows/s");
    }
}
