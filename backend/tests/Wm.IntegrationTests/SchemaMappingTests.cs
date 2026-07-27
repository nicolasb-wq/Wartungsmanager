using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests;

/// <summary>
/// B3-Pflichttest 2 — Schema-Abgleich: Findet EF jede Tabelle und jede Spalte,
/// die das Modell mappt? Ein Tippfehler in ToSnake/TableNames flöge sonst erst
/// zur Laufzeit beim ersten Query auf. Richtung: EF ⊆ DB (die DB darf mehr
/// Spalten haben — z. B. audit_log.diff (jsonb) ist bewusst nicht gemappt).
/// </summary>
[Collection("pg")]
public sealed class SchemaMappingTests(PostgresFixture fx)
{
    [Fact]
    public async Task Jede_gemappte_Tabelle_und_Spalte_existiert_in_der_DB()
    {
        // DB-Schema einlesen: Tabelle → (Spalte → is_nullable/has_default)
        var dbColumns = new Dictionary<string, Dictionary<string, (bool Nullable, bool HasDefault)>>();
        await using (var conn = new NpgsqlConnection(fx.AdminConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                """
                SELECT table_name, column_name, is_nullable = 'YES', column_default IS NOT NULL
                FROM information_schema.columns
                WHERE table_schema = 'public'
                """, conn);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var table = reader.GetString(0);
                if (!dbColumns.TryGetValue(table, out var cols))
                    dbColumns[table] = cols = [];
                cols[reader.GetString(1)] = (reader.GetBoolean(2), reader.GetBoolean(3));
            }
        }

        // EF-Modell braucht keine DB-Verbindung — nur den (beliebigen) TenantContext.
        await using var ctx = fx.CreateContext(new TenantContext { OrganizationId = Guid.NewGuid() });

        var findings = new List<string>();
        foreach (var entity in ctx.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null)
                continue;   // nicht tabellen-gemappte Typen (gibt es aktuell nicht)

            if (!dbColumns.TryGetValue(table, out var cols))
            {
                findings.Add($"Tabelle '{table}' (Entity {entity.ClrType.Name}) fehlt in der DB.");
                continue;
            }

            foreach (var prop in entity.GetProperties())
            {
                var column = prop.GetColumnName();
                if (!cols.TryGetValue(column, out var meta))
                {
                    findings.Add($"Spalte '{table}.{column}' (Property {entity.ClrType.Name}.{prop.Name}) fehlt in der DB.");
                    continue;
                }

                // Gefährliche Richtung der Nullability: EF erlaubt null, aber die
                // DB-Spalte ist NOT NULL ohne Default → INSERT knallt zur Laufzeit.
                if (prop.IsNullable && !meta.Nullable && !meta.HasDefault)
                    findings.Add($"'{table}.{column}': EF nullable, DB NOT NULL ohne Default — Laufzeitfalle.");
            }
        }

        Assert.True(findings.Count == 0,
            "Schema-Abgleich fand Drift zwischen EF-Modell und Migrationen:\n  - "
            + string.Join("\n  - ", findings));
    }

    [Fact]
    public async Task Alle_erwarteten_Entities_sind_im_Modell()
    {
        // Gegenprobe zur Vollständigkeit: Wenn jemand ein DbSet löscht, bleibt
        // der Abgleich oben grün (er prüft nur gemappte Typen). Hier die Anzahl.
        await using var ctx = fx.CreateContext(new TenantContext { OrganizationId = Guid.NewGuid() });
        var tables = ctx.Model.GetEntityTypes()
            .Select(e => e.GetTableName())
            .Where(t => t is not null)
            .Distinct()
            .ToList();

        string[] expected =
        [
            "organization", "app_user", "refresh_token", "customer", "property", "room",
            "asset_category", "asset", "maintenance_plan", "maintenance_task",
            "notification", "checklist_template", "checklist_item_template",
            "protocol", "protocol_item", "protocol_pdf", "protocol_photo", "defect", "audit_log",
            "technician_message",   // ADR-0052 (④b)
            "technician_message_read",   // ADR-0056 (C1): pro-Nutzer-Lesestand
            "quote", "quote_line",   // ADR-0060 (D1): Angebote
            "invoice", "invoice_line",   // ADR-0063 (D2): Rechnungen
            "invoice_payment",   // ADR-0071: Zahlungen
            "service_contract",   // ADR-0076: Wartungsverträge
            "service_contract_asset",   // ADR-0076 P7: Anlagen-Abdeckung
            "material", "material_movement",   // ADR-0066 (D3): Lager
        ];
        foreach (var t in expected)
            Assert.Contains(t, tables);
        Assert.Equal(expected.Length, tables.Count);
    }

    [Fact]
    public async Task Die_Nebenlaeufigkeits_Unique_Indizes_existieren()
    {
        // VERBESSERUNG V2-B5: die DB-Netze, die Doppelanlagen unter Nebenläufigkeit strukturell
        // verhindern, festnageln. Fällt eines später weg, kehren V2-9 (zwei Pläne je Anlage),
        // V2-10 (Angebot zweimal berechnet) bzw. P-10 (Vertragsperiode doppelt) zurück — dann
        // schlägt dieser Test an, nicht erst die Produktion.
        foreach (var name in new[]
                 { "ux_plan_asset", "ux_invoice_source_quote_active", "ux_invoice_contract_period" })
        {
            Assert.Equal(1L, await fx.RawScalar(
                "SELECT count(*) FROM pg_indexes WHERE indexname = @n", ("n", name)));
        }
    }
}
