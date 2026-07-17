using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wm.Domain.Audit;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Audit;

/// <summary>Protokollzeile inkl. aufgelöstem Actor-Namen (für die Admin-Anzeige).</summary>
public sealed record AuditRow(
    long Id, DateTimeOffset CreatedAt, Guid? UserId, string? ActorName,
    string Action, string Entity, string EntityId, string Summary);

/// <summary>Ergebnis-Seite des Aktivitätsprotokolls (neueste zuerst, paged).</summary>
public sealed record AuditPage(IReadOnlyList<AuditRow> Items, int Total);

/// <summary>
/// Schreibt und liest das Aktivitätsprotokoll (append-only, Migration 018). Der
/// Actor (handelnde Person) kommt vom Endpoint aus dem "sub"-Claim — so bleibt
/// die Infrastruktur frei von HTTP-Abhängigkeiten. Anfügen ist BEST-EFFORT: ein
/// fehlschlagendes Journal darf die eigentliche Nutzeraktion nie kippen.
/// </summary>
public sealed class AuditLogger(WmDbContext ctx, ILogger<AuditLogger> logger)
{
    public async Task AppendAsync(
        Guid? actorUserId, string action, string entity, string entityId, string summary,
        CancellationToken ct = default)
    {
        try
        {
            await ctx.InTxAsync(async () =>
            {
                ctx.Add(new AuditLog
                {
                    UserId = actorUserId, Action = action, Entity = entity,
                    EntityId = entityId, Summary = summary,
                    // OrganizationId setzt der SaveChanges-Interceptor (ITenantEntity).
                });
                await ctx.SaveChangesAsync(ct);
            }, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Audit-Eintrag '{Action}' konnte nicht geschrieben werden.", action);
        }
    }

    /// <summary>Neueste zuerst, paged (RLS-scoped auf die eigene Org). Der Actor-Name
    /// wird per Left-Join auf app_user aufgelöst (System-/Job-Aktionen: null).</summary>
    public Task<AuditPage> ListAsync(int page, int pageSize, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var total = await ctx.AuditLogs.AsNoTracking().CountAsync(ct);
            var items = await (
                from a in ctx.AuditLogs.AsNoTracking()
                join u in ctx.Users.AsNoTracking() on a.UserId equals u.Id into gj
                from u in gj.DefaultIfEmpty()
                orderby a.Id descending
                select new AuditRow(
                    a.Id, a.CreatedAt, a.UserId, u != null ? u.DisplayName : null,
                    a.Action, a.Entity, a.EntityId, a.Summary))
                .Skip((page - 1) * pageSize).Take(pageSize)
                .ToListAsync(ct);
            return new AuditPage(items, total);
        }, ct);
}
