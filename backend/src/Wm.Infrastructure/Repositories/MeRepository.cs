using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>B6 §8 — ICS-Feed-Token-Verwaltung des eingeloggten Users.</summary>
public sealed class MeRepository(WmDbContext ctx)
{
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
