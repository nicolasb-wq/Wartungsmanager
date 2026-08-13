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
        Guid? customerId = null, CancellationToken ct = default)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(), Email = email, DisplayName = displayName, Role = role,
            WeeklyCapacity = weeklyCapacity,   // C2 (ADR-0057): null ⇒ org-weiter Standard
            // Etappe B: der Kundenbezug gilt NUR für Rolle Kunde; sonst immer null (DB-CHECK).
            CustomerId = role == UserRole.Kunde ? customerId : null,
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        try
        {
            return await ctx.InTxAsync(async () =>
            {
                // Kunden-Login: der verknüpfte Kunde muss in DIESER Org existieren (RLS scopt
                // die Prüfung) und darf noch keinen Zugang haben (1 Login = 1 Kunde).
                if (role == UserRole.Kunde)
                {
                    var c = customerId!.Value;
                    if (!await ctx.Customers.AnyAsync(x => x.Id == c, ct))
                        throw new CustomerNotFoundException();
                    if (await ctx.Users.AnyAsync(u => u.CustomerId == c, ct))
                        throw new CustomerAlreadyLinkedException();
                }
                ctx.Add(user);
                await ctx.SaveChangesAsync(ct);
                return user;
            }, ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: "23505", ConstraintName: "app_user_customer_id_uq" })
        {
            throw new CustomerAlreadyLinkedException();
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
            // Wettlauf-Schutz für den Letzter-Admin-Zähler unten: `InTxAsync` läuft auf
            // READ COMMITTED, ein nicht-sperrendes COUNT sähe bei zwei gleichzeitigen
            // gegenseitigen Degradierungen den jeweils anderen noch als aktiv (Write-Skew) —
            // beide kämen durch, der Betrieb bliebe ohne Admin. Ein transaktionsgebundener
            // Advisory-Lock je Betrieb serialisiert alle Rollen-/Aktiv-Änderungen dieses
            // Betriebs; der zweite Aktualisierer zählt dann NACH dem Commit des ersten und
            // wird korrekt geblockt. (Benutzerverwaltung ist selten — Kontention vernachlässigbar.)
            await ctx.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_xact_lock(hashtext('wm_admin_guard:' || current_setting('app.current_org')))",
                ct);

            var user = await ctx.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
            if (user is null) return null;

            // Letzter-Admin-Schutz (V2-B7/Z-13): ein Betrieb darf nie ohne aktiven Admin
            // dastehen. Der Endpunkt verhindert bereits die SELBST-Aussperrung; hier wird der
            // Invariant TRANSAKTIONAL abgesichert (mit dem Advisory-Lock oben auch gegen den
            // Wettlauf) — deckt auch „Admin degradiert den letzten ANDEREN Admin".
            var wirdAktiverAdmin = role == UserRole.Admin && isActive;
            var warAktiverAdmin = user.Role == UserRole.Admin && user.IsActive;
            if (warAktiverAdmin && !wirdAktiverAdmin)
            {
                var andereAktiveAdmins = await ctx.Users
                    .CountAsync(u => u.Id != id && u.Role == UserRole.Admin && u.IsActive, ct);
                if (andereAktiveAdmins == 0) throw new LastAdminException();
            }

            // Etappe B: Ein Rollenwechsel zu/von „Kunde" ist hier nicht erlaubt — er würde den
            // Kundenbezug (customer_id) verwaisen lassen oder erforderlich machen. Kundenzugänge
            // werden separat angelegt/entfernt. So bleibt der DB-CHECK (kunde ⟺ customer_id) intakt.
            if ((user.Role == UserRole.Kunde) != (role == UserRole.Kunde))
                throw new KundeRoleTransitionException();

            user.DisplayName = displayName;
            user.Role = role;
            user.IsActive = isActive;
            user.WeeklyCapacity = weeklyCapacity;
            await ctx.SaveChangesAsync(ct);
            return user;
        }, ct);

    /// <summary>Setzt ein neues Passwort (Admin-Reset); false, wenn nicht in der Org.
    /// Widerruft dabei ALLE offenen Sitzungen des Nutzers (Prüfbefund P-14).</summary>
    public Task<bool> SetPasswordAsync(Guid id, string password, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var user = await ctx.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
            if (user is null) return false;
            user.PasswordHash = hasher.HashPassword(user, password);

            // Prüfbefund P-14: Ohne diesen Widerruf blieb der wichtigste Anwendungsfall des
            // Passwort-Resets wirkungslos. Wer ein Konto übernommen hat, besitzt einen
            // Refresh-Token (30 Tage gültig) und kann sich damit trotz neuem Passwort
            // unbegrenzt frische Access-Tokens holen. Das Passwort zu ändern ist die
            // naheliegendste Reaktion auf eine Kontoübernahme — sie muss die Sitzungen beenden.
            await ctx.RefreshTokens
                .Where(t => t.UserId == id && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct);

            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);
}

/// <summary>Der Vorgang würde den letzten aktiven Admin des Betriebs entfernen
/// (Degradierung oder Deaktivierung). Vertrag: 409 Conflict.</summary>
public sealed class LastAdminException()
    : InvalidOperationException(
        "Der letzte aktive Administrator kann nicht deaktiviert oder degradiert werden — "
        + "ein Betrieb braucht immer mindestens einen aktiven Admin.");

/// <summary>Etappe B: Der verknüpfte Kunde existiert nicht in dieser Org. Vertrag: 422.</summary>
public sealed class CustomerNotFoundException()
    : InvalidOperationException("Der angegebene Kunde wurde nicht gefunden.");

/// <summary>Etappe B: Der Kunde hat bereits einen Portal-Zugang (1 Login = 1 Kunde). Vertrag: 409.</summary>
public sealed class CustomerAlreadyLinkedException()
    : InvalidOperationException("Für diesen Kunden besteht bereits ein Zugang.");

/// <summary>Etappe B: Rollenwechsel zu/von „Kunde" wird über die normale Benutzeränderung nicht
/// unterstützt (Kundenzugänge werden separat angelegt/entfernt). Vertrag: 422.</summary>
public sealed class KundeRoleTransitionException()
    : InvalidOperationException("Die Rolle „Kunde“ kann hier nicht gesetzt oder entzogen werden.");
