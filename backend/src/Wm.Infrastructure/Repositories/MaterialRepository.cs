using Microsoft.EntityFrameworkCore;
using Wm.Domain.Inventory;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>Listenzeile eines Lagerartikels (mit Nachbestell-Flag).</summary>
public sealed record MaterialRow(
    Guid Id, string Name, string Unit, decimal Stock, decimal MinStock,
    int PurchasePriceCents, int SalePriceCents, bool Active, bool IsLow);

/// <summary>Eine Bestandsbewegung in der Historie.</summary>
public sealed record MovementView(Guid Id, decimal Delta, string Reason, string? Note, DateTimeOffset CreatedAt);

/// <summary>Artikel-Detail (Stammdaten + Bewegungshistorie).</summary>
public sealed record MaterialDetail(
    Guid Id, string Name, string Unit, decimal Stock, decimal MinStock,
    int PurchasePriceCents, int SalePriceCents, bool Active, bool IsLow,
    IReadOnlyList<MovementView> Movements);

/// <summary>Eingabe-Stammdaten (Anlegen/Bearbeiten). Bestand ändert sich NUR über Bewegungen.</summary>
public sealed record MaterialInput(
    string Name, string Unit, decimal MinStock, int PurchasePriceCents, int SalePriceCents, bool Active);

public enum SetMovementResult { Ok, NotFound, NegativeStock }

/// <summary>
/// D3 (ADR-0066) — Lager. Artikel-Stammdaten + Bestandsbewegungen (append-only Historie);
/// der Bestand wird beim Buchen einer Bewegung in DERSELBEN Transaktion fortgeschrieben.
/// Alles im Tenant-Scope (RLS).
/// </summary>
public sealed class MaterialRepository(WmDbContext ctx)
{
    private const int HistoryLimit = 100;

    public Task<Guid> CreateAsync(MaterialInput input, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var m = new Material
            {
                Id = Guid.NewGuid(), Name = input.Name.Trim(),
                Unit = string.IsNullOrWhiteSpace(input.Unit) ? "Stk" : input.Unit.Trim(),
                Stock = 0, MinStock = input.MinStock,
                PurchasePriceCents = input.PurchasePriceCents, SalePriceCents = input.SalePriceCents,
                Active = input.Active,
            };
            ctx.Materials.Add(m);
            await ctx.SaveChangesAsync(ct);
            return m.Id;
        }, ct);

    public Task<IReadOnlyList<MaterialRow>> ListAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<MaterialRow>>(async () =>
            await ctx.Materials.AsNoTracking()
                .OrderByDescending(m => m.Active).ThenBy(m => m.Name)
                .Select(m => new MaterialRow(
                    m.Id, m.Name, m.Unit, m.Stock, m.MinStock,
                    m.PurchasePriceCents, m.SalePriceCents, m.Active,
                    m.Active && m.Stock < m.MinStock))
                .ToListAsync(ct), ct);

    public Task<MaterialDetail?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var m = await ctx.Materials.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new { x.Id, x.Name, x.Unit, x.Stock, x.MinStock, x.PurchasePriceCents, x.SalePriceCents, x.Active })
                .SingleOrDefaultAsync(ct);
            if (m is null) return null;

            var movements = await ctx.MaterialMovements.AsNoTracking()
                .Where(mv => mv.MaterialId == id)
                .OrderByDescending(mv => mv.CreatedAt).Take(HistoryLimit)
                .Select(mv => new MovementView(mv.Id, mv.Delta, Wire(mv.Reason), mv.Note, mv.CreatedAt))
                .ToListAsync(ct);

            return new MaterialDetail(m.Id, m.Name, m.Unit, m.Stock, m.MinStock,
                m.PurchasePriceCents, m.SalePriceCents, m.Active, m.Active && m.Stock < m.MinStock, movements);
        }, ct);

    /// <summary>Stammdaten bearbeiten (nicht den Bestand). null ⇒ unbekannt.</summary>
    public Task<bool?> UpdateAsync(Guid id, MaterialInput input, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var m = await ctx.Materials.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return (bool?)null;
            m.Name = input.Name.Trim();
            m.Unit = string.IsNullOrWhiteSpace(input.Unit) ? "Stk" : input.Unit.Trim();
            m.MinStock = input.MinStock;
            m.PurchasePriceCents = input.PurchasePriceCents;
            m.SalePriceCents = input.SalePriceCents;
            m.Active = input.Active;
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>Bestandsbewegung buchen (Bestand fortschreiben + Historie). Ein Abgang, der
    /// den Bestand unter 0 zöge, wird abgewiesen (NegativeStock ⇒ 422).</summary>
    public Task<SetMovementResult> AddMovementAsync(
        Guid id, decimal delta, MovementReason reason, string? note, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Nebenläufigkeit (Totalprüfung, Lost-Update): Bestand ist eine Read-Modify-Write-
            // Invariante. Ohne Zeilensperre läsen zwei gleichzeitige Abgänge denselben Bestand,
            // bestünden beide die 0-Prüfung und schrieben beide zurück — 14 gebucht, aber nur 7
            // abgezogen (Phantom-Bestand, Historie doppelt). Ein FOR-UPDATE-Riegel auf die
            // Materialzeile serialisiert konkurrierende Bewegungen; der zweite Aktualisierer liest
            // DANACH den bereits fortgeschriebenen Bestand und wird korrekt abgewiesen. RLS scopt
            // die Sperre auf den Mandanten (analog Advisory-Lock der Letzter-Admin-Prüfung).
            await ctx.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM material WHERE id = {id} FOR UPDATE", ct);
            var m = await ctx.Materials.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return SetMovementResult.NotFound;
            var next = m.Stock + delta;
            if (next < 0) return SetMovementResult.NegativeStock;

            m.Stock = next;
            ctx.MaterialMovements.Add(new MaterialMovement
            {
                Id = Guid.NewGuid(), MaterialId = id, Delta = delta, Reason = reason,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            });
            await ctx.SaveChangesAsync(ct);
            return SetMovementResult.Ok;
        }, ct);

    private static string Wire(MovementReason r) => r switch
    {
        MovementReason.Purchase => "purchase", MovementReason.Consumption => "consumption",
        MovementReason.Correction => "correction", _ => "correction",
    };
}
