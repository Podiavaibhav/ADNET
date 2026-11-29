using Microsoft.Data.SqlClient;

namespace AdPilot.Infrastructure.Setup;

/// <summary>
/// Initial database and login setup. This is the only place that uses the
/// bootstrap (sa) login: it creates the database, the two logins and their
/// database users, then gets out of the way. Migrations run as the migrator and
/// the application connects as adpilot_app.
/// </summary>
public sealed class DatabaseProvisioner
{
    public sealed record Options(
        string BootstrapConnection,
        string MigratorConnection,
        string AppConnection,
        string MigratorUser,
        string MigratorPassword,
        string AppUser,
        string AppPassword);

    public async Task ProvisionAsync(Options options, CancellationToken ct = default)
    {
        var target = new SqlConnectionStringBuilder(options.MigratorConnection);
        var database = target.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new InvalidOperationException("The migrator connection string must name a database.");
        }

        await using var master = new SqlConnection(
            new SqlConnectionStringBuilder(options.BootstrapConnection) { InitialCatalog = "master", ConnectTimeout = 300 }.ConnectionString);
        await master.OpenAsync(ct);

        await ExecuteAsync(master, $"IF DB_ID(N'{Escape(database)}') IS NULL CREATE DATABASE [{Escape(database)}];", ct);

        await EnsureLoginAsync(master, options.MigratorUser, options.MigratorPassword, ct);
        await EnsureLoginAsync(master, options.AppUser, options.AppPassword, ct);

        // db_owner for the migrator: schema DDL and CREATE SECURITY POLICY both
        // need more than db_ddladmin provides (proved by an integration test).
        await ExecuteAsync(master, $"""
            IF SUSER_ID(N'{Escape(options.MigratorUser)}') IS NOT NULL
               AND IS_SRVROLEMEMBER('sysadmin', N'{Escape(options.MigratorUser)}') = 1
                ALTER SERVER ROLE sysadmin DROP MEMBER [{Escape(options.MigratorUser)}];
            """, ct);

        await using (var db = new SqlConnection(
                         new SqlConnectionStringBuilder(options.BootstrapConnection)
                         {
                             InitialCatalog = database,
                             ConnectTimeout = 300,
                         }.ConnectionString))
        {
            await db.OpenAsync(ct);
            await EnsureUserAsync(db, options.MigratorUser, ct);
            await ExecuteAsync(db, $"""
                IF IS_ROLEMEMBER('db_owner', N'{Escape(options.MigratorUser)}') = 0
                    ALTER ROLE db_owner ADD MEMBER [{Escape(options.MigratorUser)}];
                """, ct);

            await EnsureUserAsync(db, options.AppUser, ct);
            // Grants live in a migration so a fresh database and an upgrade path
            // are identical.
            await ExecuteAsync(db, $"""
                IF IS_ROLEMEMBER('db_datareader', N'{Escape(options.AppUser)}') = 1
                    ALTER ROLE db_datareader DROP MEMBER [{Escape(options.AppUser)}];
                IF IS_ROLEMEMBER('db_datawriter', N'{Escape(options.AppUser)}') = 1
                    ALTER ROLE db_datawriter DROP MEMBER [{Escape(options.AppUser)}];
                IF IS_ROLEMEMBER('db_owner', N'{Escape(options.AppUser)}') = 1
                    ALTER ROLE db_owner DROP MEMBER [{Escape(options.AppUser)}];
                """, ct);
        }
    }

    private static async Task EnsureLoginAsync(
        SqlConnection connection, string user, string password, CancellationToken ct)
    {
        // CHECK_POLICY is off because these are documented local demo passwords.
        await ExecuteAsync(connection, $"""
            IF SUSER_ID(N'{Escape(user)}') IS NULL
                CREATE LOGIN [{Escape(user)}] WITH PASSWORD = N'{Escape(password)}',
                    CHECK_POLICY = OFF, CHECK_EXPIRATION = OFF;
            """, ct);
    }

    private static async Task EnsureUserAsync(SqlConnection connection, string user, CancellationToken ct)
    {
        await ExecuteAsync(connection, $"""
            IF USER_ID(N'{Escape(user)}') IS NULL
                CREATE USER [{Escape(user)}] FOR LOGIN [{Escape(user)}];
            """, ct);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 300;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static string Escape(string value) => value.Replace("'", "''");
}
