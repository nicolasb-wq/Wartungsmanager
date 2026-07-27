using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Auth;

/// <summary>Stand des Löschantrags für die Anzeige.</summary>
public sealed record OrgDeletionState(
    string OrgName, DateTimeOffset? RequestedAt, DateOnly? EffectiveOn, DateTimeOffset? DeletedAt)
{
    public bool Pending => RequestedAt is not null && DeletedAt is null;
}

/// <summary>
/// Z-25 — Konto- und Betriebslöschung durch den Betreiber selbst (Variante A).
///
/// Apple (App Store Review Guideline 5.1.1(v), seit 30.06.2022) und Google (User Data
/// policy, durchgesetzt ab 15.04.2024) verlangen beide: Wer Kontoerstellung in der App
/// anbietet, muss die Löschung IN DER APP anbieten. Deaktivieren oder Sperren genügt
/// ausdrücklich nicht. Ohne das wird die App bei beiden Stores abgelehnt — das war der
/// letzte Punkt, der eine Einreichung unabhängig von Hardware blockiert hat.
///
/// „Alles löschen" ist hier nicht zulässig: Rechnungen unterliegen der Aufbewahrungs-
/// pflicht (GoBD, §147 AO), und die Freeze-Trigger sperren gestellte Rechnungen bewusst
/// gegen Änderung. Google erlaubt genau dafür eine Ausnahme, WENN sie offengelegt wird.
/// Deshalb ANONYMISIEREN statt löschen — derselbe Weg, den das Projekt für Kundendaten
/// schon geht (Migration 026). Die Ausführung macht die DB-Funktion
/// <c>anonymize_organization</c>; nur sie darf den Freeze-Bypass öffnen.
///
/// DREI SICHERUNGEN gegen den unbeabsichtigten oder feindlichen Klick:
///  1. Nur Admin (Endpoint-Policy).
///  2. Der Betriebsname muss ZEICHENGENAU eingetippt werden — kein Ja/Nein-Dialog.
///  3. 30 Tage Frist, jederzeit widerrufbar. Der Betrieb bleibt in dieser Zeit voll
///     benutzbar; wer sich Zugang verschafft hat, kann ihn nicht sofort zerstören, und
///     der echte Betreiber sieht den Banner und kann eingreifen.
/// </summary>
public sealed class OrgDeletionService(WmDbContext ctx, ITenantContext tenant)
{
    /// <summary>Widerrufsfrist. Bewusst großzügig: der Betreiber soll die Mail auch nach
    /// einem Urlaub noch sehen und reagieren können.</summary>
    public const int GraceDays = 30;

    public Task<OrgDeletionState?> GetAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () => await ctx.Organizations.AsNoTracking()
            .Where(o => o.Id == tenant.RequiredOrganizationId)
            .Select(o => new OrgDeletionState(
                o.Name, o.DeletionRequestedAt, o.DeletionEffectiveOn, o.DeletedAt))
            .Cast<OrgDeletionState?>()
            .SingleOrDefaultAsync(ct), ct);

    public enum RequestResult { Ok, NotFound, NameMismatch, AlreadyRequested }

    /// <summary>
    /// Löschantrag stellen. <paramref name="confirmName"/> muss dem Betriebsnamen
    /// entsprechen (Leerraum wird getrimmt, Groß-/Kleinschreibung muss stimmen — wer den
    /// eigenen Betrieb löscht, kann ihn auch richtig schreiben).
    /// </summary>
    public Task<(RequestResult Result, DateOnly? EffectiveOn)> RequestAsync(
        string confirmName, Guid? actorUserId, DateTimeOffset now, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var org = await ctx.Organizations
                .SingleOrDefaultAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            if (org is null || org.DeletedAt is not null) return (RequestResult.NotFound, (DateOnly?)null);
            if (org.DeletionRequestedAt is not null) return (RequestResult.AlreadyRequested, org.DeletionEffectiveOn);
            if (!string.Equals(org.Name.Trim(), (confirmName ?? "").Trim(), StringComparison.Ordinal))
                return (RequestResult.NameMismatch, (DateOnly?)null);

            // v2-Fund V2-12 (V2-3-Familie): der Berliner Kalendertag, nicht der UTC-Tag. Sonst wäre
            // die Löschfrist um einen Tag verschoben, wenn der Antrag kurz nach Berliner Mitternacht
            // kommt — und die Fälligkeitsprüfung (ExecuteIfDueAsync) vergleicht gegen den Berlin-Tag.
            var effective = Wm.Domain.Common.WmZone.LocalDate(now).AddDays(GraceDays);
            org.DeletionRequestedAt = now;
            org.DeletionRequestedBy = actorUserId;
            org.DeletionEffectiveOn = effective;
            await ctx.SaveChangesAsync(ct);
            return (RequestResult.Ok, (DateOnly?)effective);
        }, ct);

    /// <summary>Antrag widerrufen. false, wenn keiner offen ist (oder schon ausgeführt).</summary>
    public Task<bool> CancelAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var org = await ctx.Organizations
                .SingleOrDefaultAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            if (org is null || org.DeletedAt is not null || org.DeletionRequestedAt is null) return false;
            org.DeletionRequestedAt = null;
            org.DeletionRequestedBy = null;
            org.DeletionEffectiveOn = null;
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>
    /// Führt einen FÄLLIGEN Antrag aus (Nachtjob, im Scope dieser Org). Ruft die
    /// DEFINER-Funktion; nur sie darf den Freeze-Bypass öffnen. false, wenn nichts fällig
    /// ist — die Prüfung liegt bewusst hier und nicht nur im Job, damit ein versehentlicher
    /// Direktaufruf nicht einen laufenden Widerruf überrennt.
    /// </summary>
    public Task<bool> ExecuteIfDueAsync(DateOnly today, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var orgId = tenant.RequiredOrganizationId;
            var faellig = await ctx.Organizations.AsNoTracking().AnyAsync(
                o => o.Id == orgId && o.DeletedAt == null
                     && o.DeletionEffectiveOn != null && o.DeletionEffectiveOn <= today, ct);
            if (!faellig) return false;

            await ctx.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT anonymize_organization({orgId})", ct);
            return true;
        }, ct);
}
