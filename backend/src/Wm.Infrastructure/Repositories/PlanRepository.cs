using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// B6 — CRUD-Adapter für Wartungspläne (Vertrag §4). Höchstens EIN Plan je
/// Anlage (Mock-Invariante). Die Task-Generierung/Recalc bleibt im
/// MaintenancePlanService (B4-Adapter) — dieses Repo macht nur die Plan-Zeile.
/// </summary>
public sealed class PlanRepository(WmDbContext ctx)
{
    public Task<MaintenancePlan?> GetActiveByAssetAsync(Guid assetId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.MaintenancePlans.AsNoTracking()
            .SingleOrDefaultAsync(p => p.AssetId == assetId && p.IsActive, ct), ct);

    public Task<Guid?> GetIdByAssetAsync(Guid assetId, CancellationToken ct = default)
        => ctx.InTxAsync(async () => (await ctx.MaintenancePlans.AsNoTracking()
            .Where(p => p.AssetId == assetId)
            .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)), ct);

    /// <summary>Alle aktiven Plan-Ids der aktuellen Org (B7-Generierungsjob).</summary>
    public Task<IReadOnlyList<Guid>> ActivePlanIdsAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Guid>>(async () => await ctx.MaintenancePlans.AsNoTracking()
            // v2-Fund V2-6 (Verteidigung in der Tiefe): nur Pläne zu NICHT gelöschten Anlagen —
            // selbst falls je ein aktiver Plan an einer gelöschten Anlage hängen bliebe, erzeugt
            // der Job für sie keine Aufgaben mehr.
            .Where(p => p.IsActive && ctx.Assets.Any(a => a.Id == p.AssetId && a.DeletedAt == null))
            .Select(p => p.Id).ToListAsync(ct), ct);

    /// <summary>Upsert: reaktiviert/aktualisiert den Plan der Anlage oder legt ihn an.
    /// null ⇒ Anlage existiert nicht (oder fremde Org). Setzt isActive=true.</summary>
    public Task<MaintenancePlan?> UpsertAsync(
        Guid assetId, int intervalMonths, int? preferredMonth, DateOnly? lastCompletedOn,
        CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // v2-Fund V2-11: `a.DeletedAt == null` ergänzt — sonst ließe sich ein Plan für eine
            // soft-gelöschte Anlage (re)aktivieren, der dann wieder Aufgaben erzeugt (V2-6).
            if (!await ctx.Assets.AnyAsync(a => a.Id == assetId && a.DeletedAt == null, ct))
                return null;

            var plan = await ctx.MaintenancePlans.SingleOrDefaultAsync(p => p.AssetId == assetId, ct);
            var neu = plan is null;
            if (plan is null)
            {
                plan = new MaintenancePlan { AssetId = assetId };
                ctx.MaintenancePlans.Add(plan);
            }
            plan.IntervalMonths = intervalMonths;
            plan.PreferredMonth = preferredMonth;
            // Ein FEHLENDES Datum löscht den Anker NICHT (nur ein neuer Wert überschreibt ihn).
            // last_completed_on ist ein ABGELEITETER Fakt: normalerweise schreibt ihn der
            // Protokollabschluss; im Formular ist er nur fürs Onboarding bestehender Anlagen
            // editierbar. Vorher überschrieb jeder Speichervorgang ihn bedingungslos — und die
            // Bearbeitungsmaske lädt den Plan über GetActiveByAssetAsync, das inaktive Pläne
            // ausblendet. Nach einem Deaktivieren kam das Formular also LEER zurück, und das
            // erneute Speichern (Reaktivieren) setzte den realen Abschlussanker auf null. Die
            // Folgefälligkeit rechnete danach still ab Wunschmonat/Anlagedatum weiter — bei
            // gesetzlich vorgeschriebenen Wartungen ein ernster, unsichtbarer Fehler.
            // Bei einem NEUEN Plan bleibt es bei null (nichts zu bewahren).
            plan.LastCompletedOn = lastCompletedOn ?? plan.LastCompletedOn;
            plan.IsActive = true;
            try
            {
                await ctx.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (
                neu && ex.InnerException is Npgsql.PostgresException { SqlState: "23505" } pg
                && pg.ConstraintName == "ux_plan_asset")
            {
                // V2-9: Ein gleichzeitiger Upsert war schneller und hat den Plan dieser Anlage
                // bereits angelegt (ux_plan_asset). Kein Fehler — den bestehenden Plan laden und
                // zurückgeben, statt mit einem 500 abzubrechen. Der andere Aufruf hat gewonnen.
                ctx.Entry(plan).State = EntityState.Detached;
                return await ctx.MaintenancePlans.SingleOrDefaultAsync(p => p.AssetId == assetId, ct);
            }
            return (MaintenancePlan?)plan;
        }, ct);

    /// <summary>Deaktiviert den Plan der Anlage; liefert die planId (oder null, wenn keiner existiert).</summary>
    public Task<Guid?> DeactivateByAssetAsync(Guid assetId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var plan = await ctx.MaintenancePlans.SingleOrDefaultAsync(p => p.AssetId == assetId, ct);
            if (plan is null) return (Guid?)null;
            plan.IsActive = false;
            await ctx.SaveChangesAsync(ct);
            return plan.Id;
        }, ct);
}
