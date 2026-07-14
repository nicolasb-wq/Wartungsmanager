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

    /// <summary>Kanonische Items des Protokolls (für die Hash-Berechnung).</summary>
    Task<IReadOnlyList<ProtocolHash.ProtocolItemContent>> GetItemsAsync(Guid protocolId, CancellationToken ct = default);

    /// <summary>
    /// Friert das Protokoll atomar ein: status='completed', content_hash, signer,
    /// completed_at — UND setzt in DERSELBEN Transaktion Task→completed und
    /// last_completed_on am Plan. MUSS transaktional sein (alles oder nichts).
    /// </summary>
    Task CompleteAsync(Guid protocolId, string contentHash, string? signerName,
        string? signatureDataUrl, bool customerAbsent, Guid taskId, Guid planId,
        DateOnly completedOn, CancellationToken ct = default);
}

public sealed record ProtocolState(
    Guid ProtocolId, Guid TaskId, Guid PlanId,
    ProtocolStatus Status, string? ContentHash);
