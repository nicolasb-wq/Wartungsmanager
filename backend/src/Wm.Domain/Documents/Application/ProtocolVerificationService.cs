using Wm.Domain.Maintenance;

namespace Wm.Domain.Documents.Application;

/// <summary>Ergebnis einer Revisionsprüfung.</summary>
public enum RevisionVerdict
{
    /// <summary>Nachgerechneter Hash = gespeicherter Hash.</summary>
    Valid,
    /// <summary>Inhalt passt NICHT mehr zum gespeicherten Hash — Manipulationsverdacht.</summary>
    Mismatch,
    /// <summary>Entwurf: es gibt (noch) nichts zu prüfen.</summary>
    NotCompleted,
    /// <summary>Abgeschlossen, aber ohne Hash — Dateninkonsistenz, kein Manipulationsbefund.</summary>
    MissingHash,
    /// <summary>Regelfassung dem Programmstand unbekannt (Downgrade) — nicht prüfbar.</summary>
    UnknownVersion,
    /// <summary>
    /// Inhalt wurde per DSGVO-Löschung RECHTMÄSSIG entfernt (Migration 066). Der Nachweis
    /// gilt damit nicht mehr — das ist ausdrücklich KEIN Manipulationsbefund. Ohne diesen
    /// eigenen Ausgang beschuldigte die Prüfung jede gesetzlich gebotene Löschung.
    /// </summary>
    Anonymized,
}

/// <summary>
/// AP 7.3 — die fehlende Gegenseite des Revisionsnachweises: NACHRECHNEN.
///
/// Bisher wurde der content_hash beim Abschluss einmal gebildet, gespeichert und
/// nur noch angezeigt. Ein Nachweis, den niemand je nachrechnet, weist nichts nach:
/// wäre der Freeze-Trigger je umgangen worden (DSGVO-Bypass, Migration mit
/// session_replication_role, direkter DB-Zugriff), hätte es keine Stelle im System
/// gegeben, die es bemerkt.
///
/// Nachgerechnet wird IMMER mit der am Protokoll gespeicherten Regelfassung
/// (content_hash_version) — nicht mit der aktuellen. Sonst würde jede künftige
/// Regelverschärfung den gesamten Altbestand fälschlich als manipuliert melden.
/// </summary>
public sealed class ProtocolVerificationService(IProtocolPort port)
{
    public sealed record Result(
        Guid ProtocolId, RevisionVerdict Verdict, int Version,
        string? StoredHash, string? ComputedHash)
    {
        public bool Valid => Verdict == RevisionVerdict.Valid;
    }

    public async Task<Result> VerifyAsync(Guid protocolId, CancellationToken ct = default)
    {
        var state = await port.GetStateAsync(protocolId, ct)
            ?? throw new ProtocolNotFoundException(protocolId);

        if (state.Status != ProtocolStatus.Completed)
            return new Result(protocolId, RevisionVerdict.NotCompleted,
                state.ContentHashVersion, null, null);
        if (string.IsNullOrEmpty(state.ContentHash))
            return new Result(protocolId, RevisionVerdict.MissingHash,
                state.ContentHashVersion, null, null);
        // VOR dem Nachrechnen: die Anonymisierung löscht Unterzeichner, Unterschrift,
        // Notizen, Mangeltexte und Fotos am eingefrorenen Protokoll. Ein Vergleich
        // MÜSSTE danach scheitern — als „manipuliert" gemeldet wäre das eine falsche
        // Beschuldigung gegen eine rechtmäßige Löschung.
        if (state.AnonymizedAt is not null)
            return new Result(protocolId, RevisionVerdict.Anonymized,
                state.ContentHashVersion, state.ContentHash, null);

        var input = await port.GetHashInputAsync(protocolId, ct);
        var content = new ProtocolHash.ProtocolContent(
            input.Items, input.Photos, state.SignerName, state.CustomerAbsent,
            string.IsNullOrEmpty(state.SignatureDataUrl)
                ? null : ProtocolHash.Sha256HexOfText(state.SignatureDataUrl));

        string computed;
        try
        {
            computed = ProtocolHash.Compute(content, state.ContentHashVersion);
        }
        catch (UnknownHashVersionException)
        {
            return new Result(protocolId, RevisionVerdict.UnknownVersion,
                state.ContentHashVersion, state.ContentHash, null);
        }

        // Ordinal + case-insensitive: der Hash ist Hex; ein Altbestand in Großschreibung
        // wäre ein Formatunterschied, kein Manipulationsbefund.
        var gleich = string.Equals(computed, state.ContentHash, StringComparison.OrdinalIgnoreCase);
        return new Result(protocolId, gleich ? RevisionVerdict.Valid : RevisionVerdict.Mismatch,
            state.ContentHashVersion, state.ContentHash, computed);
    }
}
