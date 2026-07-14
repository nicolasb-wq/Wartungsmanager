using System.Globalization;
using Wm.Domain.Maintenance;

namespace Wm.Api.Protocols;

/// <summary>Eingebetteter Mangel am Prüfpunkt (Vertrag §6). photoDataUrl bleibt
/// vorerst null (Foto-Upload ist separate Arbeit, nicht in der DB).</summary>
public sealed record DefectDto(
    string Description, DefectSeverity Severity, bool RepairRecommended, string? PhotoDataUrl);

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
                i.DefectRepairRecommended, null));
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

public sealed record StartProtocolRequest(Guid ClientProtocolId);
public sealed record CompleteRequest(
    string? SignerName, bool CustomerAbsent, DateOnly CompletedOn, string? SignatureDataUrl);
