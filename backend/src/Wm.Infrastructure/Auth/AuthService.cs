using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wm.Domain.Identity;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Auth;

public sealed record AuthResult(string AccessToken, string RefreshToken, DateTimeOffset RefreshExpiresAt);

public sealed class DuplicateEmailException(string email)
    : Exception($"Für '{email}' existiert bereits ein Konto.");

/// <summary>
/// B5 — Registrierung, Login, Refresh-Rotation, Logout (Vertrag §1, ADR-0007).
///
/// RLS-Lage: Login und Refresh laufen VOR jeder Authentifizierung, also ohne
/// Tenant-Kontext. Beide nutzen das in B4 bewährte GUC-Policy-Muster
/// (login_email_lookup / refresh_token_lookup aus Migration 011): Dummy-Org
/// neutralisiert tenant_isolation, das Lookup-GUC öffnet exakt eine Zeile.
/// Nach erfolgreichem Lookup wird der Tenant-Scope aus dem GEFUNDENEN Datensatz
/// gesetzt — nie aus Request-Daten.
///
/// Diebstahl-Erkennung (ADR-0007): Taucht ein bereits widerrufener Refresh-Token
/// wieder auf, wurden Original und Kopie beide benutzt — ALLE Tokens des Users
/// werden widerrufen (Angreifer UND Opfer fliegen raus; das Opfer loggt sich
/// neu ein, der Angreifer steht vor verschlossener Tür).
/// </summary>
public sealed class AuthService(
    WmDbContext ctx,
    ITenantContext tenant,
    TokenService tokens,
    AuthOptions options,
    IPasswordHasher<AppUser> hasher)
{
    // Timing-Angleichung gegen User-Enumeration (s. LoginAsync): ein gültiger Hash im
    // exakten Format des Default-Hashers, EINMAL pro Prozess berechnet. Die DI registriert
    // den plain PasswordHasher<AppUser> (DependencyInjection.cs) mit Default-Parametern, die
    // eine frische Instanz hier reproduziert; der Hasher ignoriert den TUser-Parameter, daher
    // genügt ein Dummy-Nutzer mit leeren Pflichtfeldern.
    private static readonly AppUser DummyUser = new() { Email = "", DisplayName = "" };
    private static readonly string DummyHash =
        new PasswordHasher<AppUser>().HashPassword(DummyUser, "timing-equalizer");

    public async Task<AuthResult> RegisterAsync(
        string orgName, string email, string password, CancellationToken ct = default)
    {
        // Registrierung erzeugt den Tenant SELBST — die org_insert-Policy
        // verlangt id == app.current_org, also Kontext VOR der Transaktion setzen.
        var orgId = Guid.NewGuid();
        tenant.OrganizationId = orgId;

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            Email = email,
            DisplayName = email.Split('@')[0],
            Role = UserRole.Admin,
        };
        user.PasswordHash = hasher.HashPassword(user, password);

        try
        {
            return await ctx.InTxAsync(async () =>
            {
                ctx.Add(new Organization { Id = orgId, Name = orgName, Email = email });
                ctx.Add(user);
                await ctx.SaveChangesAsync(ct);
                return await IssueTokensAsync(user, ct);
            }, ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: "23505" } pg
            && pg.ConstraintName == "ux_app_user_email_global")
        {
            throw new DuplicateEmailException(email);   // Vertrag §1: 409
        }
    }

    public async Task<AuthResult?> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var user = await ctx.InTxAsync(async () =>
        {
            await SetLookupGucAsync($"SELECT set_config('app.login_email', {{0}}, true)", email, ct);
            return await ctx.Users.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(u => u.Email == email && u.IsActive, ct);
        }, ct);

        // Einheitliches Fehlverhalten (keine User-Enumeration): unbekannt,
        // inaktiv und falsches Passwort enden alle in null → 401.
        if (user?.PasswordHash is null)
        {
            // Timing-Angleichung: ohne einen gleichwertigen Hash-Aufwand antwortet ein
            // UNBEKANNTES/inaktives Konto messbar schneller (kein PBKDF2) — ein Laufzeit-
            // Orakel, das genau die oben zugesicherte „keine Enumeration"-Eigenschaft
            // aushebelt. Wir verifizieren gegen einen festen Dummy-Hash (einmal pro Prozess
            // berechnet), damit dieser Pfad denselben PBKDF2-Aufwand trägt wie ein echter Verify.
            hasher.VerifyHashedPassword(DummyUser, DummyHash, password);
            return null;
        }
        var verdict = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verdict == PasswordVerificationResult.Failed)
            return null;

        tenant.OrganizationId = user.OrganizationId;
        return await ctx.InTxAsync(() => IssueTokensAsync(user, ct), ct);
    }

    public async Task<AuthResult?> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var row = await LookupRefreshTokenAsync(refreshToken, ct);
        if (row is null)
            return null;

        tenant.OrganizationId = row.OrganizationId;

        if (row.RevokedAt is not null)
        {
            await RevokeAllOfUserAsync(row.UserId, ct);   // Diebstahl-Signal (ADR-0007)
            return null;
        }
        if (row.ExpiresAt <= DateTimeOffset.UtcNow)
            return null;

        return await ctx.InTxAsync(async () =>
        {
            var user = await ctx.Users.AsNoTracking()
                .SingleOrDefaultAsync(u => u.Id == row.UserId && u.IsActive, ct);
            if (user is null)
                return null;

            // Rotation: alten Token GENAU EINMAL widerrufen. 0 Zeilen = ein
            // paralleler Refresh war schneller ⇒ wie Wiederverwendung behandeln.
            var revoked = await ctx.RefreshTokens
                .Where(t => t.Id == row.Id && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct);
            if (revoked == 0)
            {
                await RevokeAllOfUserAsync(row.UserId, ct);
                return null;
            }
            return await IssueTokensAsync(user, ct);
        }, ct);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        var row = await LookupRefreshTokenAsync(refreshToken, ct);
        if (row is null || row.RevokedAt is not null)
            return;   // idempotent: unbekannt/widerrufen ⇒ nichts zu tun

        tenant.OrganizationId = row.OrganizationId;
        await ctx.InTxAsync(() => ctx.RefreshTokens
            .Where(t => t.Id == row.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct), ct);
    }

    // ---- intern ----

    private sealed record TokenRow(
        Guid Id, Guid UserId, Guid OrganizationId, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt);

    private async Task<TokenRow?> LookupRefreshTokenAsync(string refreshToken, CancellationToken ct)
    {
        var hash = TokenService.HashRefreshToken(refreshToken);
        return await ctx.InTxAsync(async () =>
        {
            await SetLookupGucAsync($"SELECT set_config('app.refresh_lookup', {{0}}, true)", hash, ct);
            return await ctx.RefreshTokens.AsNoTracking().IgnoreQueryFilters()
                .Where(t => t.TokenHash == hash)
                .Select(t => new TokenRow(t.Id, t.UserId, t.OrganizationId, t.ExpiresAt, t.RevokedAt))
                .SingleOrDefaultAsync(ct);
        }, ct);
    }

    /// <summary>Dummy-Org + Lookup-GUC, beides transaktionslokal (Muster aus B4/Feed).</summary>
    private async Task SetLookupGucAsync(string setConfigSql, string value, CancellationToken ct)
    {
        await ctx.Database.ExecuteSqlRawAsync(
            "SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true)", ct);
        await ctx.Database.ExecuteSqlRawAsync(setConfigSql, [value], ct);
    }

    private Task RevokeAllOfUserAsync(Guid userId, CancellationToken ct)
        => ctx.InTxAsync(() => ctx.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct), ct);

    private async Task<AuthResult> IssueTokensAsync(AppUser user, CancellationToken ct)
    {
        var refresh = TokenService.CreateRefreshToken();
        var expiresAt = DateTimeOffset.UtcNow.AddDays(options.RefreshTokenDays);
        ctx.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            OrganizationId = user.OrganizationId,
            UserId = user.Id,
            TokenHash = TokenService.HashRefreshToken(refresh),
            ExpiresAt = expiresAt,
        });
        await ctx.SaveChangesAsync(ct);
        return new AuthResult(tokens.CreateAccessToken(user), refresh, expiresAt);
    }
}
