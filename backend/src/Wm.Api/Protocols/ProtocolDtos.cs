using System.Globalization;
using Wm.Domain.Maintenance;

namespace Wm.Api.Protocols;

/// <summary>Eingebetteter Mangel am Prüfpunkt (Vertrag §6) inkl. optionalem
/// Mangel-Foto (Data-URL, Migration 021).</summary>
/// <summary>PhotoIds (025, ADR-0022 1→N): die Foto-Ids des Mangels (Aufnahme-
/// reihenfolge), abrufbar über GET …/photos/{photoId}. Die Bytes reisen NICHT im DTO.</summary>
public sealed record DefectDto(
    string Description, DefectSeverity Severity, bool RepairRecommended, IReadOnlyList<Guid> PhotoIds);

public sealed record ProtocolItemDto(
    Guid Id, int Position, string Label, ChecklistItemType ItemType, string? Unit,
    ProtocolItemResult? Result, string? MeasuredValue, string? Note, DefectDto? Defect)
{
    public static ProtocolItemDto From(ProtocolItem i) => new(
        i.Id, i.Position, i.Label, i.ItemType, i.Unit, i.Result,
        // Kanonische String-Form mit Punkt (Frontend erwartet String, z. B. "1.8").
        i.MeasuredValue?.ToString(CultureInfo.InvariantCulture), i.Note,
        i.DefectDescription is null
            ? null
            : new DefectDto(i.DefectDescription, i.DefectSeverity ?? DefectSeverity.Medium,
                i.DefectRepairRecommended, i.DefectPhotoIds));
}

public sealed record ProtocolDto(
    Guid Id, Guid TaskId, ProtocolStatus Status, IReadOnlyList<ProtocolItemDto> Items,
    string? ContentHash, string? SignerName, bool CustomerAbsent, string? SignatureDataUrl)
{
    public static ProtocolDto From(Protocol p) => new(
        p.Id, p.TaskId, p.Status, p.Items.Select(ProtocolItemDto.From).ToList(),
        // signatureDataUrl: beim Abschluss persistiert (Migration 015) — die
        // Abgeschlossen-Ansicht und der PDF-Renderer zeigen dasselbe Bild.
        p.ContentHash, p.SignerName, p.CustomerAbsent, p.SignatureDataUrl);
}

/// <summary>
/// Ergebnis der Revisionsprüfung (GET /protocols/{id}/revision). <c>valid</c> ist
/// die Ja/Nein-Antwort, <c>verdict</c> der genaue Grund — „nicht prüfbar" ist
/// ausdrücklich etwas anderes als „stimmt nicht".
/// </summary>
public sealed record RevisionCheckDto(
    Guid ProtocolId, string Verdict, bool Valid, int Version,
    string? StoredHash, string? ComputedHash, string Message);

/// <summary>Checklisten-Vorlage einer Aufgabe (Offline-Start, Stufe-2-Härtung):
/// exakt die Prüfpunkte, die <c>StartAsync</c> anlegen würde — damit der Client
/// das Protokoll-Gerüst OHNE Netz bauen kann. Rein lesend, keine Item-Ids (die
/// vergibt der Server erst beim echten Start; Reconciliation läuft über Position).</summary>
public sealed record ChecklistItemDto(int Position, string Label, ChecklistItemType ItemType, string? Unit);

public sealed record StartProtocolRequest(Guid ClientProtocolId);
public sealed record CompleteRequest(
    string? SignerName, bool CustomerAbsent, DateOnly CompletedOn, string? SignatureDataUrl);
