using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>Ein ungemapptes Konto — ein GÜLTIGER Zustand, kein Defekt (A1 §5).</summary>
public sealed record UnmappedAccount(Guid AppUserId, string DisplayName, UserRole Role, bool IsActive);

/// <summary>
/// Die aufgelöste Person zu einem Konto — oder null, wenn ungemappt.
/// <paramref name="MappingId"/> und <paramref name="ObservedAt"/> gehören dazu, weil eine
/// Auflösung ohne ihre Herkunft nicht nachvollziehbar ist (DEC-590 Provenienz).
/// </summary>
public sealed record ResolvedPerson(
    string CanonicalPersonRef, Guid MappingId, PersonMappingStatus Status,
    MappingConfidence Confidence, DateTimeOffset ObservedAt, DateTimeOffset? ValidatedAt);

/// <summary>
/// CC-1 — Konto→Person-Mapping (ADR-IDENTITY/A1 ACCEPTED, Migration 067).
///
/// Diese Klasse ist die EINZIGE Schreibstelle für Mappings. Sie erzeugt ausdrücklich
/// KEINE Berechtigung: kein Autorisierungspfad des Produkts liest sie, und sie ändert
/// weder <c>app_user</c> noch Rollen noch <c>assigned_user_id</c>.
///
/// Alles läuft im Mandantenkontext (<see cref="Tx.InTxAsync{T}"/> ⇒ RLS): eine fremde
/// Organisation ist damit nicht einmal lesbar, und eine kanonische Personreferenz kann
/// nicht organisationsübergreifend aufgelöst werden (WM-IDMAP §21).
/// </summary>
public sealed class PersonMappingRepository(WmDbContext ctx)
{
    /// <summary>Mappingbestand der Organisation (Evidence-Ausgabe des Pakets).</summary>
    public Task<IReadOnlyList<PersonMapping>> ListAsync(
        Guid? appUserId = null, bool onlyCurrent = false, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<PersonMapping>>(async () =>
        {
            var q = ctx.PersonMappings.AsNoTracking().AsQueryable();
            if (appUserId is { } id) q = q.Where(m => m.AppUserId == id);
            if (onlyCurrent)
                q = q.Where(m => m.Status == PersonMappingStatus.Active && m.ValidTo == null);
            return await q.OrderBy(m => m.AppUserId).ThenByDescending(m => m.ValidFrom)
                .ToListAsync(ct);
        }, ct);

    /// <summary>
    /// Konten OHNE aktives Mapping. Pflicht-Ausgabe des Pakets: „ungemappt bleibt
    /// ungemappt, nichts wird geraten". Diese Liste ist Arbeitsvorrat für eine
    /// AUSDRÜCKLICHE Zuordnung — kein Vorschlag und keine Trefferliste.
    /// </summary>
    public Task<IReadOnlyList<UnmappedAccount>> ListUnmappedAccountsAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<UnmappedAccount>>(async () =>
            await ctx.Users.AsNoTracking()
                .Where(u => !ctx.PersonMappings.Any(m =>
                    m.AppUserId == u.Id
                    && m.Status == PersonMappingStatus.Active && m.ValidTo == null))
                .OrderBy(u => u.DisplayName)
                .Select(u => new UnmappedAccount(u.Id, u.DisplayName, u.Role, u.IsActive))
                .ToListAsync(ct), ct);

    /// <summary>
    /// M-CURRENT (A0): die HEUTE gültige Auflösung. null ⇒ ungemappt, und das ist ein
    /// gültiger Zustand — der Aufrufer darf daraus keinen Fehler machen und schon gar
    /// keine Person raten.
    /// </summary>
    public Task<ResolvedPerson?> ResolveCurrentAsync(Guid appUserId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.PersonMappings.AsNoTracking()
            .Where(m => m.AppUserId == appUserId
                        && m.Status == PersonMappingStatus.Active && m.ValidTo == null)
            .Select(m => new ResolvedPerson(m.CanonicalPersonRef, m.Id, m.Status,
                m.Confidence, m.ObservedAt, m.ValidatedAt))
            .SingleOrDefaultAsync(ct), ct);

    /// <summary>
    /// M-THEN-VALID (A0): die Auflösung, die zum Zeitpunkt <paramref name="at"/> GALT —
    /// nicht die heutige. Ohne diese Trennung würde eine späterere Korrektur die
    /// Vergangenheit stillschweigend umdeuten, und genau das verbietet DEC-590
    /// („damaliger Wissensstand und heutige Auflösung bleiben getrennt").
    /// </summary>
    public Task<ResolvedPerson?> ResolveThenValidAsync(
        Guid appUserId, DateTimeOffset at, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.PersonMappings.AsNoTracking()
            .Where(m => m.AppUserId == appUserId
                        && m.ValidFrom <= at && (m.ValidTo == null || m.ValidTo > at))
            // Nur Stände, die damals belastbar waren. Ein damals bloß vorgeschlagener
            // Stand ist keine damalige Gewissheit.
            .Where(m => m.Status == PersonMappingStatus.Active
                        || m.Status == PersonMappingStatus.Superseded
                        || m.Status == PersonMappingStatus.Merged
                        || m.Status == PersonMappingStatus.Split
                        || m.Status == PersonMappingStatus.Ended)
            .OrderByDescending(m => m.ValidFrom)
            .Select(m => new ResolvedPerson(m.CanonicalPersonRef, m.Id, m.Status,
                m.Confidence, m.ObservedAt, m.ValidatedAt))
            .FirstOrDefaultAsync(ct), ct);

    /// <summary>
    /// AUSDRÜCKLICHES Mapping. Kein Matching, kein Raten — der Aufrufer nennt Konto und
    /// Personreferenz, und er muss die Belastbarkeit angeben.
    ///
    /// IDEMPOTENT (CC-1-Testpflicht „Wiederholung erzeugt keinen zweiten"): Besteht
    /// bereits ein aktiver Stand auf DIESELBE Person, wird er unverändert
    /// zurückgegeben. Besteht einer auf eine ANDERE Person, ist das der Konfliktfall
    /// (WM-IDMAP §23 Fall 7, ausdrücklich unzulässig) — dann wird abgelehnt, statt
    /// stillschweigend umzuhängen. Das Umhängen ist die Korrektur und muss als solche
    /// aufgerufen werden.
    /// </summary>
    public Task<PersonMapping> CreateAsync(
        Guid appUserId, string canonicalPersonRef, MappingEvidenceKind evidence,
        PersonMappingStatus status = PersonMappingStatus.Active,
        MappingConfidence confidence = MappingConfidence.Unspecified,
        string? note = null, Guid? actorUserId = null, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var referenz = (canonicalPersonRef ?? "").Trim();
            if (referenz.Length == 0)
                throw new ArgumentException("Eine kanonische Personreferenz ist erforderlich.",
                    nameof(canonicalPersonRef));

            // Das Konto MUSS im Mandantenkontext existieren. Sonst wäre ein Mapping auf
            // ein fremdes oder erfundenes Konto möglich (IDOR).
            var konto = await ctx.Users.AsNoTracking()
                .Where(u => u.Id == appUserId).Select(u => (Guid?)u.Id).SingleOrDefaultAsync(ct);
            if (konto is null)
                throw new AppUserNotFoundException(appUserId);

            var bestehend = await ctx.PersonMappings
                .Where(m => m.AppUserId == appUserId
                            && m.Status == PersonMappingStatus.Active && m.ValidTo == null)
                .SingleOrDefaultAsync(ct);
            if (bestehend is not null)
            {
                if (bestehend.CanonicalPersonRef == referenz)
                    return bestehend;   // idempotent — kein zweiter Datensatz
                throw new MappingConflictException(appUserId, bestehend.CanonicalPersonRef, referenz);
            }

            var jetzt = DateTimeOffset.UtcNow;
            var neu = new PersonMapping
            {
                Id = Guid.NewGuid(),
                AppUserId = appUserId,
                CanonicalPersonRef = referenz,
                Status = status,
                Confidence = confidence,
                EvidenceKind = evidence,
                ObservedAt = jetzt,
                ValidFrom = jetzt,
                // Belastbar aufgelöst ist es erst ab JETZT — nicht rückdatiert. Ein
                // späteres Erkennen ist keine damalige Gewissheit (WM-IDMAP §19).
                ValidatedAt = status is PersonMappingStatus.Active or PersonMappingStatus.Validated
                    ? jetzt : null,
                Note = note,
                CreatedAt = jetzt,
                CreatedByUserId = actorUserId,
            };
            ctx.PersonMappings.Add(neu);
            await ctx.SaveChangesAsync(ct);
            return neu;
        }, ct);

    /// <summary>
    /// KORREKTUR — zeitbezogen, nicht rückwirkend (DEC-590).
    /// Der alte Stand wird ABGESCHLOSSEN (<c>valid_to</c> + Endstatus) und ein NEUER mit
    /// <c>supersedes_id</c> angelegt. Der alte Inhalt bleibt unverändert lesbar; deshalb
    /// beantwortet <see cref="ResolveThenValidAsync"/> die Vergangenheit weiterhin
    /// richtig. Beides in EINER Transaktion — sonst gäbe es einen Moment ohne oder mit
    /// zwei aktiven Ständen.
    /// </summary>
    public Task<PersonMapping> CorrectAsync(
        Guid mappingId, string newCanonicalPersonRef, MappingEvidenceKind evidence,
        string? note = null, Guid? actorUserId = null,
        PersonMappingStatus closingStatus = PersonMappingStatus.Superseded,
        CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var referenz = (newCanonicalPersonRef ?? "").Trim();
            if (referenz.Length == 0)
                throw new ArgumentException("Eine kanonische Personreferenz ist erforderlich.",
                    nameof(newCanonicalPersonRef));
            if (closingStatus is PersonMappingStatus.Active or PersonMappingStatus.Proposed
                or PersonMappingStatus.Validated)
                throw new ArgumentException(
                    "Der abzuschliessende Stand braucht einen Endstatus (superseded/misassigned/"
                    + "merged/split/ended).", nameof(closingStatus));

            var alt = await ctx.PersonMappings
                .Where(m => m.Id == mappingId && m.ValidTo == null)
                .SingleOrDefaultAsync(ct)
                ?? throw new MappingNotFoundException(mappingId);

            var jetzt = DateTimeOffset.UtcNow;
            // Nur abschliessen — der Trigger aus 067 verbietet jede andere Änderung.
            alt.Status = closingStatus;
            alt.ValidTo = jetzt;

            var neu = new PersonMapping
            {
                Id = Guid.NewGuid(),
                AppUserId = alt.AppUserId,               // Ebene 2 wandert unverändert mit
                CanonicalPersonRef = referenz,
                Status = PersonMappingStatus.Active,
                Confidence = MappingConfidence.Unspecified,
                EvidenceKind = evidence,
                ObservedAt = jetzt,
                ValidFrom = jetzt,
                ValidatedAt = jetzt,
                SupersedesId = alt.Id,
                Note = note,
                CreatedAt = jetzt,
                CreatedByUserId = actorUserId,
            };
            ctx.PersonMappings.Add(neu);
            await ctx.SaveChangesAsync(ct);
            return neu;
        }, ct);

    /// <summary>
    /// Laufenden Stand ohne Nachfolger beenden (z. B. als strittig oder beendet
    /// markieren). Löscht nichts — die Historie bleibt vollständig.
    /// </summary>
    public Task CloseAsync(Guid mappingId, PersonMappingStatus closingStatus,
        string? note = null, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (closingStatus is PersonMappingStatus.Active or PersonMappingStatus.Proposed
                or PersonMappingStatus.Validated)
                throw new ArgumentException("Endstatus erforderlich.", nameof(closingStatus));
            var m = await ctx.PersonMappings.Where(x => x.Id == mappingId && x.ValidTo == null)
                .SingleOrDefaultAsync(ct) ?? throw new MappingNotFoundException(mappingId);
            m.Status = closingStatus;
            m.ValidTo = DateTimeOffset.UtcNow;
            if (note is not null) m.Note = note;
            await ctx.SaveChangesAsync(ct);
        }, ct);
}

public sealed class MappingNotFoundException(Guid id)
    : Exception($"Mappingstand {id} nicht gefunden oder bereits abgeschlossen.");

public sealed class AppUserNotFoundException(Guid id)
    : Exception($"Benutzerkonto {id} nicht gefunden (oder fremde Organisation — RLS).");

/// <summary>
/// Zwei Personen beanspruchen dasselbe Konto (WM-IDMAP §23 Fall 7) — ausdrücklich
/// unzulässig. Umhängen ist eine KORREKTUR und muss als solche aufgerufen werden,
/// damit der alte Stand als Historie erhalten bleibt.
/// </summary>
public sealed class MappingConflictException(Guid appUserId, string bestehend, string angefragt)
    : Exception($"Konto {appUserId} ist bereits aktiv der Person '{bestehend}' zugeordnet; "
        + $"'{angefragt}' wurde abgelehnt. Ein Konto darf höchstens einer Person aktiv "
        + "zugeordnet sein. Für eine Umzuordnung die Korrektur verwenden — sie erhält den "
        + "bisherigen Stand als Historie.");
