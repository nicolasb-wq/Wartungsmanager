using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// B6 — CRUD-Adapter für Kunden (Vertrag §2). Reiner Datenzugriff (keine
/// Domänenlogik), lebt daher in Infrastructure und wird direkt von den
/// Endpoints genutzt. Zwei Vertragspunkte:
///  * Soft-Delete per WHERE deleted_at IS NULL (NICHT als zweiter QueryFilter —
///    der einzige QueryFilter ist der Tenant-Filter in WmDbContext).
///  * Consent-Zeitstempel wird bei Consent-Änderung gepflegt (AP 3.1).
/// Selbst-transaktional (Tx-Helfer): jede Operation feuert set_config für RLS.
/// </summary>
public sealed class CustomerRepository(WmDbContext ctx)
{
    public Task<(IReadOnlyList<Customer> Items, int Total)> ListAsync(
        string? search, int skip, int take, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var query = ctx.Customers.AsNoTracking().Where(c => c.DeletedAt == null);

            var q = search?.Trim();
            if (!string.IsNullOrEmpty(q))
            {
                // Suchsemantik ≡ mockStore: Name/Ort per ILIKE, PLZ als Präfix.
                var like = $"%{Escape(q)}%";
                var prefix = $"{Escape(q)}%";
                query = query.Where(c =>
                    EF.Functions.ILike(c.DisplayName, like, "\\")
                    || (c.City != null && EF.Functions.ILike(c.City, like, "\\"))
                    || (c.PostalCode != null && EF.Functions.ILike(c.PostalCode, prefix, "\\")));
            }

            var total = await query.CountAsync(ct);
            // Server sortiert (Frontend übernimmt die Reihenfolge); deutsche
            // Umlaut-Feinordnung ist nicht vertragsrelevant.
            var items = await query
                .OrderBy(c => c.DisplayName)
                .Skip(skip).Take(take)
                .ToListAsync(ct);
            return ((IReadOnlyList<Customer>)items, total);
        }, ct);

    public Task<Customer?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Customers.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, ct), ct);

    /// <summary>Alle nicht-gelöschten Kunden für den CSV-Export (§9). Materialisiert
    /// in eine Liste — die CSV-Zeilen werden dann lazy gerendert.</summary>
    public Task<IReadOnlyList<Customer>> AllForExportAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Customer>>(async () => await ctx.Customers.AsNoTracking()
            .Where(c => c.DeletedAt == null).OrderBy(c => c.DisplayName).ToListAsync(ct), ct);

    public Task<Customer> CreateAsync(Customer entity, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            entity.Id = entity.Id == Guid.Empty ? Guid.NewGuid() : entity.Id;
            ApplyConsentTimestamp(entity, previousConsent: false, previousAt: null);
            ctx.Customers.Add(entity);
            await ctx.SaveChangesAsync(ct);
            return entity;
        }, ct);

    public Task<Customer?> UpdateAsync(Guid id, Customer values, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var existing = await ctx.Customers
                .SingleOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, ct);
            if (existing is null)
                return null;

            var prevConsent = existing.EmailConsent;
            var prevAt = existing.EmailConsentAt;

            existing.DisplayName = values.DisplayName;
            existing.Email = values.Email;
            existing.Phone = values.Phone;
            existing.Street = values.Street;
            existing.PostalCode = values.PostalCode;
            existing.City = values.City;
            existing.Notes = values.Notes;
            existing.EmailConsent = values.EmailConsent;
            ApplyConsentTimestamp(existing, prevConsent, prevAt);

            await ctx.SaveChangesAsync(ct);
            return existing;
        }, ct);

    public Task<bool> SoftDeleteAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Soft-Delete per WHERE: setzt deleted_at, Datensatz bleibt physisch.
            var affected = await ctx.Customers
                .Where(c => c.Id == id && c.DeletedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.DeletedAt, DateTimeOffset.UtcNow), ct);
            if (affected > 0)
            {
                // Aktive Wartungsverträge dieses Kunden beenden — sonst würde der Abrechnungs-Job weiter
                // Rechnungen gegen die gelöschte Partei erzeugen (Review-Fix F2).
                var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
                await ctx.ServiceContracts
                    .Where(sc => sc.CustomerId == id && sc.Status == Wm.Domain.Sales.ContractStatus.Active)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(sc => sc.Status, Wm.Domain.Sales.ContractStatus.Cancelled)
                        .SetProperty(sc => sc.NextInvoiceOn, (DateOnly?)null)
                        .SetProperty(sc => sc.CancelledOn, today)
                        .SetProperty(sc => sc.CancelNote, "Kunde gelöscht"), ct);
            }
            return affected > 0;
        }, ct);

    /// <summary>DSGVO-Anonymisierung (026, ADR-0025): ruft die SECURITY-DEFINER-
    /// Funktion auf, die ALLE PII des Kunden (inkl. eingefrorener Protokolle,
    /// Unterschrift, Fotos, PDF, Freitexte) unwiederbringlich überschreibt/entfernt
    /// — Struktur + Audit-Spur bleiben. Läuft in der org-gescopeten Transaktion
    /// (RLS); false ⇒ Kunde unbekannt/fremde Org (404).</summary>
    public Task<bool> AnonymizeAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () => await ctx.Database
            .SqlQuery<bool>($"SELECT anonymize_customer({id}) AS \"Value\"").SingleAsync(ct), ct);

    /// <summary>DSGVO-Auskunft (Art. 15, ADR-0029): stellt den vollständigen
    /// personenbezogenen Datenbestand des Kunden zusammen (Read-only, org-gescopet ⇒
    /// RLS). null ⇒ Kunde unbekannt/fremde Org (404). Deckt dieselbe Kette wie die
    /// Anonymisierung ab; Fotos werden als Anzahl je Prüfpunkt beziffert (Binärdaten),
    /// die Unterschrift nur als Vorhandensein-Flag (kein Roh-Datenurl im Auskunfts-JSON).</summary>
    public Task<CustomerExport?> ExportAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync<CustomerExport?>(async () =>
        {
            var c = await ctx.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return null;

            var props = await ctx.Properties.AsNoTracking()
                .Where(p => p.CustomerId == id).OrderBy(p => p.CreatedAt).ToListAsync(ct);
            var propIds = props.Select(p => p.Id).ToList();

            var assets = await ctx.Assets.AsNoTracking()
                .Where(a => propIds.Contains(a.PropertyId)).OrderBy(a => a.CreatedAt).ToListAsync(ct);

            // Protokolle über die Kette Objekt→Anlage→Plan→Aufgabe→Protokoll (+ Anlagen-Label).
            var protoRows = await (
                from proto in ctx.Protocols.AsNoTracking()
                join t in ctx.MaintenanceTasks.AsNoTracking() on proto.TaskId equals t.Id
                join pl in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals pl.Id
                join a in ctx.Assets.AsNoTracking() on pl.AssetId equals a.Id
                where propIds.Contains(a.PropertyId)
                orderby proto.StartedAt
                select new { proto, assetLabel = a.Label }).ToListAsync(ct);
            var protoIds = protoRows.Select(r => r.proto.Id).ToList();

            var items = await ctx.ProtocolItems.AsNoTracking()
                .Where(i => protoIds.Contains(i.ProtocolId))
                .OrderBy(i => i.Position).ToListAsync(ct);

            var notes = await ctx.Notifications.AsNoTracking()
                .Where(n => n.RecipientCustomerId == id).OrderBy(n => n.CreatedAt).ToListAsync(ct);

            var assetsByProperty = assets.ToLookup(a => a.PropertyId);
            var itemsByProto = items.ToLookup(i => i.ProtocolId);

            var exportProps = props.Select(p => new ExportProperty(
                p.Id, p.Label, p.Street, p.PostalCode, p.City, p.AccessNotes, p.Lat, p.Lon, p.CreatedAt,
                assetsByProperty[p.Id].Select(a => new ExportAsset(
                    a.Id, a.Label, a.Manufacturer, a.Model, a.SerialNumber, a.InstalledOn, a.DeletedAt)).ToList()
            )).ToList();

            var history = protoRows.Select(r => new ExportProtocol(
                r.proto.Id, r.proto.Status.ToString(), r.proto.StartedAt, r.proto.CompletedAt,
                r.proto.SignerName, r.proto.SignatureDataUrl is not null, r.proto.CustomerAbsent, r.assetLabel,
                itemsByProto[r.proto.Id].Select(i => new ExportProtocolItem(
                    i.Position, i.Label, i.Result?.ToString(), i.MeasuredValue, i.Unit,
                    i.Note, i.DefectDescription, i.DefectPhotoIds.Count)).ToList()
            )).ToList();

            var exportNotes = notes.Select(n => new ExportNotification(
                n.Id, n.Template, n.RecipientEmail, n.IsExternal, n.Status.ToString(), n.CreatedAt, n.SentAt)).ToList();

            var customer = new ExportCustomer(
                c.Id, c.DisplayName, c.Email, c.Phone, c.Street, c.PostalCode, c.City, c.Notes,
                c.EmailConsent, c.EmailConsentAt, c.CreatedAt, c.DeletedAt);

            return new CustomerExport(DateTimeOffset.UtcNow, customer, exportProps, history, exportNotes);
        }, ct);

    /// <summary>Datenaufbewahrung (ADR-0035): soft-gelöschte Kunden, deren Löschung
    /// länger als die Aufbewahrungsfrist zurückliegt und die noch NICHT anonymisiert
    /// sind (Sentinel: display_name ≠ 'Gelöschter Kunde'). Org-gescopet (RLS). Der
    /// Admin bestätigt die Anonymisierung je Kandidat bewusst — kein stiller Lauf.</summary>
    public Task<IReadOnlyList<Customer>> RetentionCandidatesAsync(
        DateTimeOffset cutoff, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Customer>>(async () => await ctx.Customers.AsNoTracking()
            .Where(c => c.DeletedAt != null && c.DeletedAt < cutoff && c.DisplayName != "Gelöschter Kunde")
            .OrderBy(c => c.DeletedAt).ToListAsync(ct), ct);

    /// <summary>AP 3.1: Consent AN ⇒ Zeitstempel sicherstellen; Consent AUS ⇒ löschen.</summary>
    private static void ApplyConsentTimestamp(Customer c, bool previousConsent, DateTimeOffset? previousAt)
    {
        if (c.EmailConsent)
            c.EmailConsentAt = previousConsent ? previousAt : DateTimeOffset.UtcNow;
        else
            c.EmailConsentAt = null;
    }

    /// <summary>Escapt LIKE-Sonderzeichen (\ % _) für ILIKE mit ESCAPE '\'.</summary>
    private static string Escape(string s)
        => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
