#r "nuget: Microsoft.Data.SqlClient, 6.0.1"
using Microsoft.Data.SqlClient;

var host = "vantage-db.ctagmycu2yyz.ap-southeast-2.rds.amazonaws.com";
var user = Environment.GetEnvironmentVariable("RDS_USER") ?? "adpilot_admin";
var pass = Environment.GetEnvironmentVariable("RDS_PASS") ?? "";

var connStr = $"Server=tcp:{host},1433;Database=AdPilot;User ID={user};Password={pass};Encrypt=True;TrustServerCertificate=True;Connect Timeout=30;";

using var conn = new SqlConnection(connStr);
conn.Open();
Console.WriteLine("Connected to AdPilot database.");

using var cmd = conn.CreateCommand();
cmd.CommandText = "ALTER ROLE db_owner ADD MEMBER [adpilot_admin];";
cmd.ExecuteNonQuery();
Console.WriteLine("Done: adpilot_admin restored to db_owner.");
