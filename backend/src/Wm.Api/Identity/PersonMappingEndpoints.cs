using Wm.Api.Common;
using Wm.Domain.Identity;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Identity;

/// <summary>
/// CC-1 — Konto→Person-Mapping (ADR-IDENTITY/A1 ACCEPTED).
///
/// Der Umfang ist bewusst klein: das Arbeitspaket erlaubt Endpunkte nur, soweit CC-1 sie
/// ausdrücklich braucht. Gebraucht werden sie für die verlangte Evidenz-Ausgabe
/// (Mappingbestand, Liste ungemappter Fälle) und für die AUSDRÜCKLICHE Zuordnung samt
/// Korrektur. Es gibt hier bewusst KEINE Suche, KEINEN Vorschlag und KEINE Trefferliste
/// — heuristisches Matching ist verboten (DEC-590).
///
/// ADMIN-ONLY. Eine Mappingzuordnung ist eine Identitätsentscheidung mit
/// datenschutzrechtlicher Wirkung; sie gehört nicht in die Tagesbedienung. Wichtig:
/// technisches Admin-Recht ist NICHT dasselbe wie eine fachliche Mapping-Berechtigung —
/// letztere ist noch nicht entschieden (Governance-Restpunkt), deshalb wird hier die
/// engste vorhandene lokale Grenze verwendet und nicht eine neue erfunden.
///
/// Ein Mapping erzeugt WEDER ROLE noch REL noch Scope noch Berechtigung (DEC-590).
/// </summary>
public static class PersonMappingEndpoints
{
    public static void MapPersonMappingEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/identity").RequireAuthorization("admin");

        // GET /identity/mappings?appUserId=&onlyCurrent= → Mappingbestand (Evidence).
        api.MapGet("/mappings", async (
            Guid? appUserId, bool? onlyCurrent, PersonMappingRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.ListAsync(appUserId, onlyCurrent ?? false, ct))
                .Select(PersonMappingDto.From).ToList()));

        // GET /identity/unmapped → Konten ohne aktives Mapping.
        // „Ungemappt bleibt ungemappt, nichts wird geraten" — diese Liste ist
        // Arbeitsvorrat, ausdrücklich KEIN Vorschlag.
        api.MapGet("/unmapped", async (PersonMappingRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.ListUnmappedAccountsAsync(ct))
                .Select(a => new UnmappedAccountDto(a.AppUserId, a.DisplayName, a.Role, a.IsActive))
                .ToList()));

        // GET /identity/mappings/resolve/{appUserId}?at= → Auflösung.
        // OHNE `at`: heutige Auflösung (M-CURRENT). MIT `at`: die Auflösung, die DAMALS
        // galt (M-THEN-VALID) — nicht die heutige. Ohne diese Trennung deutete eine
        // spätere Korrektur die Vergangenheit still um (DEC-590/A0).
        api.MapGet("/mappings/resolve/{appUserId:guid}", async (
            Guid appUserId, DateTimeOffset? at, PersonMappingRepository repo, CancellationToken ct) =>
        {
            var r = at is { } zeitpunkt
                ? await repo.ResolveThenValidAsync(appUserId, zeitpunkt, ct)
                : await repo.ResolveCurrentAsync(appUserId, ct);
            // 200 mit resolved=false, NICHT 404: ungemappt ist ein gültiger Zustand und
            // kein Fehler (A1 §5). Ein 404 verleitete Aufrufer dazu, es als Defekt zu
            // behandeln und „nachzuhelfen".
            return Results.Ok(new ResolutionDto(
                appUserId, r is not null, at,
                r?.CanonicalPersonRef, r?.MappingId, r?.Status, r?.Confidence,
                r?.ObservedAt, r?.ValidatedAt));
        });

        // POST /identity/mappings → ausdrückliches Mapping (idempotent).
        api.MapPost("/mappings", async (
            CreateMappingRequest req, PersonMappingRepository repo,
            Wm.Infrastructure.Audit.AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (req.AppUserId == Guid.Empty)
                return Validator.Single("appUserId", "Es fehlt ein Benutzerkonto.");
            if (string.IsNullOrWhiteSpace(req.CanonicalPersonRef))
                return Validator.Single("canonicalPersonRef",
                    "Es fehlt die kanonische Personreferenz. Sie muss ausdrücklich angegeben "
                    + "werden — es wird nicht über Name oder E-Mail gesucht.");
            if (!EnumWire.TryParse<MappingEvidenceKind>(req.EvidenceKind, out var evidence))
                return Validator.Single("evidenceKind",
                    "Ungültige Belastbarkeitsart. Erlaubt: manual_confirmation, admin_validation, "
                    + "verified_user_confirmation, import_source.");
            var status = PersonMappingStatus.Active;
            if (!string.IsNullOrWhiteSpace(req.Status)
                && !EnumWire.TryParse(req.Status, out status))
                return Validator.Single("status", "Ungültiger Mappingstatus.");
            var confidence = MappingConfidence.Unspecified;
            if (!string.IsNullOrWhiteSpace(req.Confidence)
                && !EnumWire.TryParse(req.Confidence, out confidence))
                return Validator.Single("confidence", "Ungültige Konfidenzangabe.");

            var m = await repo.CreateAsync(req.AppUserId, req.CanonicalPersonRef, evidence,
                status, confidence, req.Note, http.ActorUserId(), ct);
            // Nachvollziehbarkeit ist Pflicht (WM-IDMAP §16). Bewusst OHNE Personendaten
            // im Freitext — nur die opake Referenz, die ohnehin gespeichert ist.
            await audit.AppendAsync(http.ActorUserId(), "identity.mapping.created",
                "person_mapping", m.Id.ToString(),
                $"Konto {m.AppUserId} ausdrücklich der Person {m.CanonicalPersonRef} zugeordnet "
                + $"(Belastbarkeit: {evidence}).", ct);
            return Results.Ok(PersonMappingDto.From(m));
        });

        // POST /identity/mappings/{id}/correct → zeitbezogene Korrektur.
        api.MapPost("/mappings/{id:guid}/correct", async (
            Guid id, CorrectMappingRequest req, PersonMappingRepository repo,
            Wm.Infrastructure.Audit.AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.CanonicalPersonRef))
                return Validator.Single("canonicalPersonRef", "Es fehlt die neue Personreferenz.");
            if (!EnumWire.TryParse<MappingEvidenceKind>(req.EvidenceKind, out var evidence))
                return Validator.Single("evidenceKind", "Ungültige Belastbarkeitsart.");
            var closing = PersonMappingStatus.Superseded;
            if (!string.IsNullOrWhiteSpace(req.ClosingStatus)
                && !EnumWire.TryParse(req.ClosingStatus, out closing))
                return Validator.Single("closingStatus", "Ungültiger Abschlussstatus.");

            var neu = await repo.CorrectAsync(id, req.CanonicalPersonRef, evidence,
                req.Note, http.ActorUserId(), closing, ct);
            await audit.AppendAsync(http.ActorUserId(), "identity.mapping.corrected",
                "person_mapping", neu.Id.ToString(),
                $"Zuordnung des Kontos {neu.AppUserId} korrigiert auf {neu.CanonicalPersonRef}; "
                + $"vorheriger Stand {id} bleibt als Historie erhalten.", ct);
            return Results.Ok(PersonMappingDto.From(neu));
        });
    }
}

public sealed record CreateMappingRequest(
    Guid AppUserId, string? CanonicalPersonRef, string? EvidenceKind,
    string? Status, string? Confidence, string? Note);

public sealed record CorrectMappingRequest(
    string? CanonicalPersonRef, string? EvidenceKind, string? ClosingStatus, string? Note);

public sealed record PersonMappingDto(
    Guid Id, Guid AppUserId, string SourceSystem, string CanonicalPersonRef,
    PersonMappingStatus Status, MappingConfidence Confidence, MappingEvidenceKind EvidenceKind,
    DateTimeOffset ObservedAt, DateTimeOffset ValidFrom, DateTimeOffset? ValidTo,
    DateTimeOffset? ValidatedAt, Guid? SupersedesId, string? Note, bool IsCurrent)
{
    public static PersonMappingDto From(PersonMapping m) => new(
        m.Id, m.AppUserId, m.SourceSystem, m.CanonicalPersonRef, m.Status, m.Confidence,
        m.EvidenceKind, m.ObservedAt, m.ValidFrom, m.ValidTo, m.ValidatedAt,
        m.SupersedesId, m.Note, m.IsCurrent);
}

public sealed record UnmappedAccountDto(Guid AppUserId, string DisplayName, UserRole Role, bool IsActive);

/// <summary>
/// <paramref name="Resolved"/>=false heisst UNGEMAPPT — ein gültiger Zustand, kein Fehler.
/// <paramref name="At"/> ist gesetzt, wenn die DAMALIGE Auflösung erfragt wurde.
/// </summary>
public sealed record ResolutionDto(
    Guid AppUserId, bool Resolved, DateTimeOffset? At,
    string? CanonicalPersonRef, Guid? MappingId, PersonMappingStatus? Status,
    MappingConfidence? Confidence, DateTimeOffset? ObservedAt, DateTimeOffset? ValidatedAt);
