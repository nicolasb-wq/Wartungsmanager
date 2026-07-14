using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>Profil des eingeloggten Nutzers (für GET /api/me) inkl. Org-Name/Testmodus.</summary>
public sealed record MeProfile(
    Guid Id, string Email, string DisplayName, UserRole Role, Guid OrganizationId,
    string OrgName, bool ExternalMailTestMode);

/// <summary>B6 §8 — ICS-Feed-Token-Verwaltung des eingeloggten Users.</summary>
public sealed class MeRepository(WmDbContext ctx)
{
    /// <summary>Profil des eingeloggten Users (RLS-scoped) mit Org-Kontext; null unbekannt.</summary>
    public Task<MeProfile?> GetProfileAsync(Guid userId, CancellationToken ct = default)
        => ctx.InTxAsync(async () => await (
            from u in ctx.Users.AsNoTracking()
            join o in ctx.Organizations.AsNoTracking() on u.OrganizationId equals o.Id
            where u.Id == userId
            select new MeProfile(u.Id, u.Email, u.DisplayName, u.Role, u.OrganizationId,
                o.Name, o.ExternalMailTestMode)
        ).SingleOrDefaultAsync(ct), ct);

    public Task<int?> GetTokenVersionAsync(Guid userId, CancellationToken ct = default)
        => ctx.InTxAsync(async () => (int?)await ctx.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.IcsTokenVersion)
            .Cast<int?>().SingleOrDefaultAsync(ct), ct);

    /// <summary>Zählt die Token-Version hoch (alte Feed-URLs werden ungültig) und
    /// liefert die NEUE Version — oder null, wenn der User nicht existiert.</summary>
    public Task<int?> RotateTokenVersionAsync(Guid userId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var affected = await ctx.Users.Where(u => u.Id == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.IcsTokenVersion, u => u.IcsTokenVersion + 1), ct);
            if (affected == 0)
                return (int?)null;
            return await ctx.Users.AsNoTracking()
                .Where(u => u.Id == userId).Select(u => u.IcsTokenVersion).SingleAsync(ct);
        }, ct);
}
