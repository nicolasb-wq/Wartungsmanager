using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests;

/// <summary>
/// B3-Fundament: provisioniert je Testlauf eine FRISCHE Datenbank auf einem
/// echten PostgreSQL 16 und spielt alle Migrationen aus db/migrations ein —
/// die Migrationen sind die Schema-Wahrheit, exakt wie in run_tests.sh und CI.
///
/// Verbindung über Standard-PG-Umgebungsvariablen (PGHOST/PGPORT/PGUSER/
/// PGPASSWORD), Defaults localhost/5432/postgres/postgres. Der DB-Name ist
/// fix "wartungsmanager", weil Migration 002 CONNECT hart auf diesen Namen
/// grantet. Konsequenz (dokumentiert): SQL-Suite und Integrationstests teilen
/// sich den Namen — beide droppen+migrieren zu Beginn, nie parallel starten.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string DbName = "wartungsmanager";

    private string _host = "localhost";
    private string _port = "5432";
    private string _superUser = "postgres";
    private string _superPass = "postgres";

    /// <summary>Anwendungs-Login (RLS erzwungen — wm_app ist NICHT Owner).</summary>
    public string AppConnectionString { get; private set; } = "";

    /// <summary>Superuser auf die Test-DB — NUR für Roh-Verifikation (umgeht RLS).</summary>
    public string AdminConnectionString { get; private set; } = "";

    /// <summary>Migrator-Login (Tabellen-Owner) — für den Job-OrgEnumerator (B7).</summary>
    public string MigratorConnectionString { get; private set; } = "";

    public async Task InitializeAsync()
    {
        _host = Environment.GetEnvironmentVariable("PGHOST") ?? _host;
        _port = Environment.GetEnvironmentVariable("PGPORT") ?? _port;
        _superUser = Environment.GetEnvironmentVariable("PGUSER") ?? _superUser;
        _superPass = Environment.GetEnvironmentVariable("PGPASSWORD") ?? _superPass;

        var adminToPostgres = ConnString("postgres", _superUser, _superPass);
        AdminConnectionString = ConnString(DbName, _superUser, _superPass);
        AppConnectionString = ConnString(DbName, "wm_app", "app_dev_pw");
        MigratorConnectionString = ConnString(DbName, "wm_migrator", "migrator_dev_pw");

        await using (var conn = new NpgsqlConnection(adminToPostgres))
        {
            await conn.OpenAsync();
            await Exec(conn, $"DROP DATABASE IF EXISTS {DbName} WITH (FORCE)");
            await Exec(conn, $"CREATE DATABASE {DbName}");
        }

        var migrationsDir = FindMigrationsDir();
        await using (var conn = new NpgsqlConnection(AdminConnectionString))
        {
            await conn.OpenAsync();
            foreach (var file in Directory.GetFiles(migrationsDir, "*.sql")
                                          .OrderBy(f => f, StringComparer.Ordinal))
            {
                try
                {
                    await Exec(conn, await File.ReadAllTextAsync(file));
                }
                catch (PostgresException ex)
                {
                    throw new InvalidOperationException(
                        $"Migration {Path.GetFileName(file)} fehlgeschlagen: {ex.MessageText}", ex);
                }
            }
        }
    }

    public Task DisposeAsync() => Task.CompletedTask; // DB bleibt zur Post-mortem-Analyse stehen

    /// <summary>
    /// WmDbContext wie in Produktion verdrahtet: wm_app-Login + beide
    /// Tenant-Interceptors. Jeder Test entscheidet über den TenantContext.
    /// </summary>
    public WmDbContext CreateContext(ITenantContext tenant)
    {
        var options = new DbContextOptionsBuilder<WmDbContext>()
            .UseNpgsql(AppConnectionString)
            .AddInterceptors(
                new TenantTransactionInterceptor(tenant),
                new TenantSaveChangesInterceptor(tenant))
            .Options;
        return new WmDbContext(options, tenant);
    }

    /// <summary>
    /// Roh-Wert einer Spalte als Superuser lesen (RLS-Bypass, bewusst) —
    /// verifiziert, was WIRKLICH in der DB steht, unabhängig vom EF-Mapping.
    /// </summary>
    public async Task<object?> RawScalar(string sql, params (string Name, object Value)[] args)
    {
        await using var conn = new NpgsqlConnection(AdminConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value);
        return await cmd.ExecuteScalarAsync();
    }

    /// <summary>Roh-Anweisung als Superuser ausführen (RLS-Bypass, bewusst).</summary>
    public Task<int> RawExec(string sql, params (string Name, object Value)[] args)
        => RawExec(sql, bypassTriggers: false, args);

    /// <summary>
    /// Wie <see cref="RawExec(string, ValueTuple{string, object}[])"/>, aber mit
    /// <c>session_replication_role = replica</c> — die Trigger feuern NICHT. Damit lässt
    /// sich nachstellen, was eine Migration oder ein Datenbank-Zugriff von Hand anrichtet:
    /// eine Änderung AM Freeze VORBEI. Genau dafür gibt es den Revisionsnachweis.
    /// </summary>
    public async Task<int> RawExec(string sql, bool bypassTriggers,
        params (string Name, object Value)[] args)
    {
        // `session_replication_role` ist eine SITZUNGS-Einstellung. Über eine GEPOOLTE
        // Verbindung würde sie den Test überleben und in irgendeinem späteren Test die
        // Freeze-Trigger stillschweigend abschalten — ein Testlauf, der grün ist, weil
        // die Netze aus waren. Deshalb für den Bypass eine eigene, ungepoolte Verbindung
        // und die Einstellung am Ende trotzdem ausdrücklich zurücksetzen.
        var cs = bypassTriggers ? AdminConnectionString + ";Pooling=false" : AdminConnectionString;
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync();
        if (bypassTriggers) await Exec(conn, "SET session_replication_role = replica");
        try
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            foreach (var (name, value) in args)
                cmd.Parameters.AddWithValue(name, value);
            return await cmd.ExecuteNonQueryAsync();
        }
        finally
        {
            if (bypassTriggers) await Exec(conn, "SET session_replication_role = DEFAULT");
        }
    }

    private string ConnString(string db, string user, string pass) =>
        $"Host={_host};Port={_port};Database={db};Username={user};Password={pass};Include Error Detail=true";

    private static async Task Exec(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Sucht db/migrations relativ zum Test-Assembly (bin/... → Repo-Wurzel).</summary>
    private static string FindMigrationsDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "db", "migrations");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("db/migrations nicht gefunden — Test außerhalb des Repos gestartet?");
    }
}

[CollectionDefinition("pg")]
public sealed class PgCollection : ICollectionFixture<PostgresFixture>;
