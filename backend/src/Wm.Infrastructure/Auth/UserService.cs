using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wm.Domain.Identity;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Auth;

/// <summary>
/// Benutzerverwaltung innerhalb der eigenen Organisation (AP 2.x). Läuft — anders
/// als AuthService.Register — IMMER im Tenant-Scope des eingeloggten Admins: der
/// SaveChanges-Interceptor setzt organization_id, RLS bindet Lesen und Schreiben
/// an die eigene Org. Passwörter werden mit demselben Identity-Hasher wie beim
/// Login gehasht. Nur Admins dürfen diese Methoden erreichen (Policy am Endpoint).
/// </summary>
public sealed class UserService(WmDbContext ctx, IPasswordHasher<AppUser> hasher)
{
    public Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<AppUser>>(async () => await ctx.Users.AsNoTracking()
            .OrderBy(u => u.DisplayName)
            .ToListAsync(ct), ct);

    public Task<AppUser?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () => await ctx.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == id, ct), ct);

    /// <summary>Legt einen Benutzer in der EIGENEN Org an (org_id setzt der Interceptor).
    /// Doppelte E-Mail ⇒ DuplicateEmailException (Vertrag: 409).</summary>
    public async Task<AppUser> CreateAsync(
        string email, string displayName, UserRole role, string password, int? weeklyCapacity,
        CancellationToken ct = default)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(), Email = email, DisplayName = displayName, Role = role,
            WeeklyCapacity = weeklyCapacity,   // C2 (ADR-0057): null ⇒ org-weiter Standard
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        try
        {
            return await ctx.InTxAsync(async () =>
            {
                ctx.Add(user);
                await ctx.SaveChangesAsync(ct);
                return user;
            }, ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new DuplicateEmailException(email);
        }
    }

    /// <summary>Ändert Anzeigename, Rolle, Aktiv-Status und Soll-Kapazität; null, wenn nicht
    /// in der Org. <paramref name="weeklyCapacity"/> null ⇒ org-weiter Standard (C2, ADR-0057).</summary>
    public Task<AppUser?> UpdateAsync(
        Guid id, string displayName, UserRole role, bool isActive, int? weeklyCapacity,
        CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var user = await ctx.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
            if (user is null) return null;
            user.DisplayName = displayName;
            user.Role = role;
            user.IsActive = isActive;
            user.WeeklyCapacity = weeklyCapacity;
            await ctx.SaveChangesAsync(ct);
            return user;
        }, ct);

    /// <summary>Setzt ein neues Passwort (Admin-Reset); false, wenn nicht in der Org.</summary>
    public Task<bool> SetPasswordAsync(Guid id, string password, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var user = await ctx.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
            if (user is null) return false;
            user.PasswordHash = hasher.HashPassword(user, password);
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);
}
