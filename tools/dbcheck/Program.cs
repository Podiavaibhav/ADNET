using Microsoft.Data.SqlClient;

var connStr = Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? throw new Exception("Set CONNECTION_STRING");
await using var conn = new SqlConnection(connStr);
await conn.OpenAsync();

var cmd = conn.CreateCommand();
cmd.CommandText = @"
SELECT t.name AS TableName, p.rows AS Cnt
FROM sys.tables t
JOIN sys.partitions p ON t.object_id = p.object_id AND p.index_id IN (0,1)
ORDER BY p.rows DESC";
var r = await cmd.ExecuteReaderAsync();
while (await r.ReadAsync())
    Console.WriteLine($"{r["TableName"],-40} {r["Cnt"]}");
