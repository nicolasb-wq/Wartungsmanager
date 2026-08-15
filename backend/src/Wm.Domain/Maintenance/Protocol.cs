using Wm.Domain.Common;

namespace Wm.Domain.Maintenance;

/// <summary>
/// Spiegelt db/migrations/008_protocols.sql. Id ist CLIENT-generiert (Idempotenz,
/// AP 7.2). Nach Abschluss physisch eingefroren (Trigger, Migration 008/009) —
/// der complete-Endpoint löst Idempotenz daher LESEND (siehe NEXT.md).
/// </summary>
public enum ProtocolStatus { Draft, Completed }
public enum ProtocolItemResult { Ok, Defect, Na }
public enum DefectSeverity { Low, Medium, High }
public enum DefectStatus { Open, Quoted, Done, Dismissed }

public class Protocol : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid TaskId { get; set; }
    public ProtocolStatus Status { get; set; } = ProtocolStatus.Draft;
    public string? ContentHash { get; set; }
    /// <summary>Regelfassung, nach der <see cref="ContentHash"/> gebildet wurde
    /// (Migration 065). Altbestand = 1; nachgerechnet wird IMMER mit dieser Fassung,
    /// sonst entwertet jede Regeländerung rückwirkend alle Nachweise.</summary>
    public int ContentHashVersion { get; set; } = ProtocolHash.V1;
    /// <summary>Gesetzt von der DSGVO-Anonymisierung (Migration 066). Ab hier ist der
    /// <see cref="ContentHash"/> RECHTMÄSSIG entwertet — die Revisionsprüfung meldet
    /// „anonymisiert" statt „manipuliert".</summary>
    public DateTimeOffset? AnonymizedAt { get; set; }
    public string? SignerName { get; set; }
    /// <summary>Unterschriftsbild als Data-URL (PNG), beim Abschluss atomar gesetzt
    /// (Migration 015). Null bei „Kunde nicht anwesend" oder unsignierten Altfällen.</summary>
    public string? SignatureDataUrl { get; set; }
    public bool CustomerAbsent { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public List<ProtocolItem> Items { get; set; } = [];
}

public class ProtocolItem : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid ProtocolId { get; set; }
    public int Position { get; set; }
    public required string Label { get; set; }
    public ChecklistItemType ItemType { get; set; } = ChecklistItemType.Check;
    public ProtocolItemResult? Result { get; set; }
    public decimal? MeasuredValue { get; set; }
    public string? Unit { get; set; }
    public string? Note { get; set; }

    // B6 §6 (Migration 012): Mangel-Entwurf am Prüfpunkt. Wird bei complete zu
    // einer defect-Zeile materialisiert. (Property DefectSeverity teilt den Namen
    // mit dem Enum-Typ — in C# eindeutig aus dem Kontext.)
    public string? DefectDescription { get; set; }
    public DefectSeverity? DefectSeverity { get; set; }
    public bool DefectRepairRecommended { get; set; }
    // Mangelfotos (025, ADR-0022 erweitert 1→N): jetzt trägt jede protocol_photo den
    // Prüfpunkt (ProtocolItemId) — kein Einzel-FK am Item mehr.
    /// <summary>Foto-Ids dieses Prüfpunkts. NICHT gemappt (EF Ignore); LoadAsync füllt
    /// sie fürs DTO. Aufnahmereihenfolge.</summary>
    public List<Guid> DefectPhotoIds { get; set; } = [];

    /// <summary>
    /// Brücke zur Hash-Kanonisierung (AP 7.3) — eine Wahrheit, kein Mapping-Drift.
    /// Ein NICHT beurteilter Prüfpunkt bleibt hier null; vorher kollabierte dieses
    /// Mapping ihn zu „ok", wodurch der Revisionsnachweis eine Prüfung bezeugte, die
    /// nie stattgefunden hat. Ab v2 hasht die Kanonisierung den offenen Zustand
    /// eigenständig (v1 rechnet den alten Kollaps für Altbestand weiter nach).
    /// </summary>
    public ProtocolHash.ProtocolItemContent ToContent() => new(
        Position, Label,
        Result switch
        {
            ProtocolItemResult.Ok => ProtocolHash.ItemResult.Ok,
            ProtocolItemResult.Defect => ProtocolHash.ItemResult.Defect,
            ProtocolItemResult.Na => ProtocolHash.ItemResult.NotApplicable,
            _ => null,
        },
        MeasuredValue, Unit, Note,
        ItemType, DefectDescription, DefectSeverity, DefectRepairRecommended);
}

/// <summary>C2 (ADR-0006): gecachtes Protokoll-PDF. Eigene Tabelle wegen Freeze-Trigger.</summary>
public class ProtocolPdf : ITenantEntity
{
    public Guid ProtocolId { get; set; }   // PK (1:1 zum Protokoll)
    public Guid OrganizationId { get; set; }
    public required byte[] PdfBytes { get; set; }
    public required string ContentHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>ADR-0022: binär abgelegtes Mangelfoto (eigene Tabelle wie ProtocolPdf).
/// Vom Prüfpunkt (Entwurf) bzw. Defect (materialisiert) per FK referenziert.</summary>
public class ProtocolPhoto : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    /// <summary>ADR-0053 (⑤): die Wartung, zu der das Foto gehört (auch ohne Prüfpunkt).</summary>
    public Guid ProtocolId { get; set; }
    /// <summary>025 (1→N): der Prüfpunkt (Teil aus der Liste), zu dem dieses Foto gehört —
    /// optional. Viele Fotos je Prüfpunkt; der Defect teilt sich den Prüfpunkt.</summary>
    public Guid? ProtocolItemId { get; set; }
    /// <summary>ADR-0053 (⑤): freie Teil-Bezeichnung, wenn kein Prüfpunkt passt. Optional.</summary>
    public string? PartLabel { get; set; }
    public required byte[] Bytes { get; set; }
    public string ContentType { get; set; } = "image/jpeg";
    public DateTimeOffset CreatedAt { get; set; }
}

public class Defect : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid ProtocolId { get; set; }
    public Guid? ProtocolItemId { get; set; }
    public required string Description { get; set; }
    public DefectSeverity Severity { get; set; } = DefectSeverity.Medium;
    public bool RepairRecommended { get; set; }
    // Mangelfotos (025): über den geteilten Prüfpunkt (ProtocolItemId → protocol_photo).
    public DefectStatus Status { get; set; } = DefectStatus.Open;
    public DateTimeOffset CreatedAt { get; set; }
}
