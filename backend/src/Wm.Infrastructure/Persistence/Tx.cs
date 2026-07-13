using Microsoft.EntityFrameworkCore;

namespace Wm.Infrastructure.Persistence;

/// <summary>
/// B4-Betriebsmuster (bewiesen in B3): JEDE Datenbank-Operation als wm_app
/// braucht eine explizite Transaktion — erst BeginTransaction feuert den
/// TenantTransactionInterceptor (set_config), ohne ihn scheitert jede
/// RLS-Policy fail-closed. Dieser Helfer macht Adapter-Methoden
/// selbst-transaktional UND komponierbar: Läuft bereits eine Transaktion
/// (größere Unit of Work, z. B. API-Request oder Job-Scope), wird sie
/// mitbenutzt statt geschachtelt.
/// </summary>
internal static class Tx
{
    public static async Task<T> InTxAsync<T>(
        this WmDbContext ctx, Func<Task<T>> action, CancellationToken ct = default)
    {
        if (ctx.Database.CurrentTransaction is not null)
            return await action();

        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        var result = await action();
        await tx.CommitAsync(ct);
        return result;
    }

    public static async Task InTxAsync(
        this WmDbContext ctx, Func<Task> action, CancellationToken ct = default)
    {
        if (ctx.Database.CurrentTransaction is not null)
        {
            await action();
            return;
        }

        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        await action();
        await tx.CommitAsync(ct);
    }
}
