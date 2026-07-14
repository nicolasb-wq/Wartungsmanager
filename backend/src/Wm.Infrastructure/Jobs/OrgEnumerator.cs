using Npgsql;

namespace Wm.Infrastructure.Jobs;

/// <summary>
/// B7 — Liefert alle Organisations-Ids für die org-übergreifende Job-Iteration.
/// Nutzt bewusst die MIGRATOR-Verbindung: die org_job_read-Policy (Migration 013)
/// gibt wm_migrator lesenden Zugriff auf alle Orgs, während wm_app strikt
/// isoliert bleibt. Dummy-Org als current_org, damit die tenant_isolation-Policy
/// (gilt für alle Rollen) nicht am fehlenden GUC scheitert.
/// </summary>
public sealed class OrgEnumerator(string migratorConnectionString)
{
    public async Task<IReadOnlyList<Guid>> AllOrganizationIdsAsync(CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(migratorConnectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await using (var setCmd = new NpgsqlCommand(
            "SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true)", conn, tx))
            await setCmd.ExecuteScalarAsync(ct);

        var ids = new List<Guid>();
        await using (var cmd = new NpgsqlCommand("SELECT id FROM organization ORDER BY created_at", conn, tx))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct))
                ids.Add(reader.GetGuid(0));

        await tx.CommitAsync(ct);
        return ids;
    }
}
