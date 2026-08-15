using Wm.Domain.Maintenance;

namespace Wm.Domain.Documents.Application;

/// <summary>
/// AP 7.3: Protokoll abschließen. Reihenfolge und Idempotenz sind hier
/// sicherheitskritisch (siehe NEXT.md: der DB-Freeze-Trigger blockt jedes UPDATE
/// nach Abschluss, daher MUSS Idempotenz LESEND gelöst werden — ein zweiter
/// complete-Aufruf darf nicht in den Trigger laufen).
/// </summary>
public sealed class ProtocolCompletionService(IProtocolPort port)
{
    public sealed record Result(string ContentHash, bool WasAlreadyComplete);

    /// <summary>
    /// Schließt das Protokoll ab und gibt den Revisions-Hash zurück.
    /// Idempotent: erneuter Aufruf eines bereits abgeschlossenen Protokolls
    /// liefert den GESPEICHERTEN Hash zurück (WasAlreadyComplete=true), ohne
    /// erneut zu schreiben — verträgt Client-Retries (AP 7.2 Idempotency-Key).
    /// </summary>
    public async Task<Result> CompleteAsync(
        Guid protocolId, string? signerName, string? signatureDataUrl, bool customerAbsent,
        DateOnly completedOn, CancellationToken ct = default)
    {
        var state = await port.GetStateAsync(protocolId, ct)
            ?? throw new ProtocolNotFoundException(protocolId);

        // Idempotenz LESEND (vor jedem Schreibversuch):
        if (state.Status == ProtocolStatus.Completed)
            return new Result(state.ContentHash
                ?? throw new InvalidOperationException(
                    "Abgeschlossenes Protokoll ohne content_hash — Dateninkonsistenz."),
                WasAlreadyComplete: true);

        // Abschlussbedingung: entweder Unterschrift ODER "Kunde nicht anwesend".
        if (!customerAbsent && string.IsNullOrWhiteSpace(signerName))
            throw new ProtocolIncompleteException(
                "Abschluss erfordert einen Unterzeichner oder die Markierung Kunde-nicht-anwesend.");

        var input = await port.GetHashInputAsync(protocolId, ct);
        if (input.Items.Count == 0)
            throw new ProtocolIncompleteException("Protokoll ohne Prüfpunkte kann nicht abgeschlossen werden.");

        // Unterschrift nur speichern, wenn der Kunde anwesend war — „nicht anwesend"
        // heißt ausdrücklich ohne Unterschrift (Parität zum Mock und zum PDF-Renderer).
        // Was NICHT gespeichert wird, darf auch nicht mitgehasht werden, sonst prüft
        // der Nachweis später gegen einen Inhalt, den die Zeile nie getragen hat.
        var signature = customerAbsent ? null : signatureDataUrl;

        var content = new ProtocolHash.ProtocolContent(
            input.Items, input.Photos, signerName, customerAbsent,
            string.IsNullOrEmpty(signature) ? null : ProtocolHash.Sha256HexOfText(signature));
        var hash = ProtocolHash.Compute(content, ProtocolHash.CurrentVersion);

        await port.CompleteAsync(protocolId, hash, ProtocolHash.CurrentVersion, signerName,
            signature, customerAbsent, state.TaskId, state.PlanId, completedOn, ct);

        return new Result(hash, WasAlreadyComplete: false);
    }
}

public sealed class ProtocolNotFoundException(Guid id)
    : Exception($"Protokoll {id} nicht gefunden (oder fremde Org — RLS).");
public sealed class ProtocolIncompleteException(string message) : Exception(message);

/// <summary>Ein ECHTER paralleler Doppel-Complete (Race zwischen Idempotenz-Lesen
/// und Schreiben): der Verlierer sieht 0 Entwurfs-Zeilen. Der Controller übersetzt
/// das in 409 (Konflikt) statt in einen 500er.</summary>
public sealed class ProtocolNotDraftException(Guid id)
    : Exception($"Protokoll {id} ist nicht (mehr) im Entwurfsstatus — paralleler Abschluss.");
