using Wm.Domain.Maintenance;

namespace Wm.Domain.Documents.Application;

/// <summary>
/// Ports des Protokoll-Abschlusses. RLS-Vertrag wie überall (Tenant-Scope).
/// Die complete-Operation ist der heikelste Schreibpfad des Systems — der Port
/// kapselt die Transaktion, der Service die Reihenfolge und Idempotenz.
/// </summary>
public interface IProtocolPort
{
    Task<ProtocolState?> GetStateAsync(Guid protocolId, CancellationToken ct = default);

    /// <summary>
    /// ALLES, was der Abschluss versiegelt und der Hash bezeugen muss: Prüfpunkte
    /// (inkl. Mangel-Entwurf und Typ) und sämtliche Fotos mit Bild-Prüfsumme.
    /// Die Unterschriftsfelder fehlen bewusst — sie werden erst im
    /// complete-Aufruf geschrieben und kommen von dort.
    /// </summary>
    Task<ProtocolHashInput> GetHashInputAsync(Guid protocolId, CancellationToken ct = default);

    /// <summary>
    /// Friert das Protokoll atomar ein: status='completed', content_hash +
    /// content_hash_version, signer, completed_at — UND setzt in DERSELBEN
    /// Transaktion Task→completed und last_completed_on am Plan. MUSS
    /// transaktional sein (alles oder nichts).
    /// </summary>
    Task CompleteAsync(Guid protocolId, string contentHash, int contentHashVersion,
        string? signerName, string? signatureDataUrl, bool customerAbsent,
        Guid taskId, Guid planId, DateOnly completedOn, CancellationToken ct = default);
}

/// <summary>Die aus der DB lesbaren Hash-Bestandteile eines Protokolls.</summary>
public sealed record ProtocolHashInput(
    IReadOnlyList<ProtocolHash.ProtocolItemContent> Items,
    IReadOnlyList<ProtocolHash.ProtocolPhotoContent> Photos);

public sealed record ProtocolState(
    Guid ProtocolId, Guid TaskId, Guid PlanId,
    ProtocolStatus Status, string? ContentHash,
    int ContentHashVersion = ProtocolHash.V1,
    string? SignerName = null, string? SignatureDataUrl = null, bool CustomerAbsent = false,
    DateTimeOffset? AnonymizedAt = null);
