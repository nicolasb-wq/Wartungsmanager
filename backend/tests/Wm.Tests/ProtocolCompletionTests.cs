using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;

namespace Wm.Tests;

// Bewusst NICHT `file`-lokal: die Revisionsprüfung unten teilt sich denselben
// Fake (dieselbe Zusicherung, dieselbe Abschluss-Mechanik), und ein file-lokaler
// Typ darf in keiner Member-Signatur auftauchen.
internal sealed class FakeProtocolPort : IProtocolPort
{
    public sealed class Row
    {
        public Guid Id;
        public Guid TaskId = Guid.NewGuid();
        public Guid PlanId = Guid.NewGuid();
        public ProtocolStatus Status = ProtocolStatus.Draft;
        public string? ContentHash;
        public int ContentHashVersion = ProtocolHash.V1;
        public string? Signer;
        public string? Signature;
        public bool CustomerAbsent;
        public DateTimeOffset? AnonymizedAt;
        public List<ProtocolHash.ProtocolItemContent> Items = [];
        public List<ProtocolHash.ProtocolPhotoContent> Photos = [];
        public int CompleteCallCount;
    }

    public readonly Dictionary<Guid, Row> Rows = new();

    public Row Seed(params ProtocolHash.ProtocolItemContent[] items)
    {
        var r = new Row { Id = Guid.NewGuid(), Items = items.ToList() };
        Rows[r.Id] = r;
        return r;
    }

    public Task<ProtocolState?> GetStateAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(Rows.TryGetValue(id, out var r)
            ? new ProtocolState(r.Id, r.TaskId, r.PlanId, r.Status, r.ContentHash,
                r.ContentHashVersion, r.Signer, r.Signature, r.CustomerAbsent,
                r.AnonymizedAt) : null);

    public Task<ProtocolHashInput> GetHashInputAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult(new ProtocolHashInput(Rows[id].Items, Rows[id].Photos));

    public Task CompleteAsync(Guid id, string hash, int hashVersion, string? signer,
        string? signatureDataUrl, bool absent, Guid taskId, Guid planId, DateOnly on,
        CancellationToken ct = default)
    {
        var r = Rows[id];
        // Freeze-Trigger-Spiegel: ein zweites CompleteAsync auf ein bereits
        // abgeschlossenes Protokoll würde in der echten DB am Trigger scheitern.
        if (r.Status == ProtocolStatus.Completed)
            throw new InvalidOperationException("DB-Freeze: UPDATE auf abgeschlossenes Protokoll (Trigger).");
        r.Status = ProtocolStatus.Completed;
        r.ContentHash = hash;
        r.ContentHashVersion = hashVersion;
        r.Signer = signer;
        r.Signature = signatureDataUrl;
        r.CustomerAbsent = absent;
        r.CompleteCallCount++;
        return Task.CompletedTask;
    }
}

public static class ProtocolCompletionTests
{
    private static readonly DateOnly Today = new(2026, 7, 8);
    private static ProtocolHash.ProtocolItemContent Item(int pos = 10)
        => new(pos, "Sichtprüfung", ProtocolHash.ItemResult.Ok, null, null, null);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Abschluss berechnet Hash, friert ein, gibt WasAlreadyComplete=false", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item(10), Item(20));
            var svc = new ProtocolCompletionService(port);
            var result = svc.CompleteAsync(r.Id, "M. Meyer", "data:image/png;base64,AAAA", false, Today)
                .GetAwaiter().GetResult();
            Assert.False(result.WasAlreadyComplete);
            Assert.Equal(64, result.ContentHash.Length);
            Assert.Equal(ProtocolStatus.Completed, port.Rows[r.Id].Status);
            // C5: Unterschrift wird beim Abschluss persistiert (wandert ins PDF).
            Assert.Equal("data:image/png;base64,AAAA", port.Rows[r.Id].Signature);
        }),

        ("'Kunde nicht anwesend' verwirft die Unterschrift (keine Signatur ohne Anwesenheit)", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, null, "data:image/png;base64,AAAA", true, Today).GetAwaiter().GetResult();
            Assert.True(port.Rows[r.Id].Signature is null);   // absent ⇒ Signatur bewusst null
        }),

        ("Hash entspricht ProtocolHash über denselben Inhalt (Konsistenz mit Renderer/Revision)", () =>
        {
            var port = new FakeProtocolPort();
            var items = new[] { Item(10), Item(20) };
            var r = port.Seed(items);
            var result = new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, "X", null, false, Today).GetAwaiter().GetResult();
            var erwartet = ProtocolHash.Compute(
                new ProtocolHash.ProtocolContent(items, [], "X", false, null),
                ProtocolHash.CurrentVersion);
            Assert.Equal(erwartet, result.ContentHash);
        }),

        ("Abschluss schreibt die Regelfassung MIT (sonst später nicht nachrechenbar)", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, "X", null, false, Today).GetAwaiter().GetResult();
            Assert.Equal(ProtocolHash.CurrentVersion, port.Rows[r.Id].ContentHashVersion);
        }),

        ("Unterzeichner geht in den Hash ein — ein anderer Name ⇒ anderer Nachweis", () =>
        {
            var port = new FakeProtocolPort();
            var (a, b) = (port.Seed(Item()), port.Seed(Item()));
            var svc = new ProtocolCompletionService(port);
            var h1 = svc.CompleteAsync(a.Id, "M. Meyer", null, false, Today).GetAwaiter().GetResult();
            var h2 = svc.CompleteAsync(b.Id, "K. Schulz", null, false, Today).GetAwaiter().GetResult();
            Assert.False(h1.ContentHash == h2.ContentHash,
                "Der Unterzeichner ist Teil des versiegelten Inhalts");
        }),

        ("„Kunde nicht anwesend\" verwirft die Signatur — und hasht sie dann auch nicht mit", () =>
        {
            // Sonst prüfte der Nachweis gegen ein Bild, das die Zeile nie getragen hat:
            // Nachrechnen läse null, gehasht worden wäre die Data-URL ⇒ Dauer-Mismatch.
            var port = new FakeProtocolPort();
            var (mit, ohne) = (port.Seed(Item()), port.Seed(Item()));
            var svc = new ProtocolCompletionService(port);
            var h1 = svc.CompleteAsync(mit.Id, null, "data:image/png;base64,AAAA", true, Today)
                .GetAwaiter().GetResult();
            var h2 = svc.CompleteAsync(ohne.Id, null, null, true, Today).GetAwaiter().GetResult();
            Assert.Equal(h1.ContentHash, h2.ContentHash);
        }),

        ("IDEMPOTENZ (Client-Retry): zweiter Aufruf gibt gespeicherten Hash, schreibt NICHT erneut", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            var svc = new ProtocolCompletionService(port);
            var first = svc.CompleteAsync(r.Id, "X", null, false, Today).GetAwaiter().GetResult();
            var second = svc.CompleteAsync(r.Id, "X", null, false, Today).GetAwaiter().GetResult();   // Retry
            Assert.Equal(first.ContentHash, second.ContentHash);
            Assert.True(second.WasAlreadyComplete);
            Assert.Equal(1, port.Rows[r.Id].CompleteCallCount);   // NUR einmal geschrieben — kein Trigger-Crash
        }),

        ("Abschlussbedingung: ohne Unterschrift und ohne 'nicht anwesend' ⇒ Fehler", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            Assert.Throws<ProtocolIncompleteException>(() =>
            {
                try { new ProtocolCompletionService(port).CompleteAsync(r.Id, "  ", null, false, Today).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
            Assert.Equal(ProtocolStatus.Draft, port.Rows[r.Id].Status);   // nichts geschrieben
        }),

        ("'Kunde nicht anwesend' erlaubt Abschluss OHNE Unterzeichner", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            var result = new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, null, null, true, Today).GetAwaiter().GetResult();
            Assert.False(result.WasAlreadyComplete);
            Assert.Equal(ProtocolStatus.Completed, port.Rows[r.Id].Status);
        }),

        ("Protokoll ohne Prüfpunkte kann nicht abgeschlossen werden", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed();   // keine Items
            Assert.Throws<ProtocolIncompleteException>(() =>
            {
                try { new ProtocolCompletionService(port).CompleteAsync(r.Id, "X", null, false, Today).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),

        ("Unbekanntes Protokoll ⇒ ProtocolNotFoundException", () =>
        {
            Assert.Throws<ProtocolNotFoundException>(() =>
            {
                try { new ProtocolCompletionService(new FakeProtocolPort())
                    .CompleteAsync(Guid.NewGuid(), "X", null, false, Today).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),
    };
}

/// <summary>
/// AP 7.3 — Nachrechnen des Revisionsnachweises. Der Hash war bisher eine Einbahnstraße
/// (schreiben, anzeigen); geprüft hat ihn nichts. Diese Tests fahren den vollen Kreis:
/// abschließen ⇒ prüfen ⇒ Inhalt hinter dem Freeze verändern ⇒ Prüfung MUSS anschlagen.
/// </summary>
public static class ProtocolVerificationTests
{
    private static readonly DateOnly Today = new(2026, 7, 8);

    private static ProtocolHash.ProtocolItemContent Item(
        int pos = 10, ProtocolHash.ItemResult? result = ProtocolHash.ItemResult.Ok,
        string? note = null, string? defect = null)
        => new(pos, "Sichtprüfung", result, null, null, note,
            ChecklistItemType.Check, defect, defect is null ? null : DefectSeverity.High, false);

    private static ProtocolVerificationService.Result Verify(FakeProtocolPort port, Guid id)
        => new ProtocolVerificationService(port).VerifyAsync(id).GetAwaiter().GetResult();

    private static FakeProtocolPort.Row Abgeschlossen(
        FakeProtocolPort port, params ProtocolHash.ProtocolItemContent[] items)
    {
        var r = port.Seed(items.Length == 0 ? [Item()] : items);
        new ProtocolCompletionService(port)
            .CompleteAsync(r.Id, "M. Meyer", "data:image/png;base64,AAAA", false, Today)
            .GetAwaiter().GetResult();
        return r;
    }

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Frisch abgeschlossenes Protokoll prüft sich als GÜLTIG", () =>
        {
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port, Item(10), Item(20, note: "Filter gewechselt"));
            var v = Verify(port, r.Id);
            Assert.True(v.Valid, v.Verdict.ToString());
            Assert.Equal(ProtocolHash.CurrentVersion, v.Version);
            Assert.Equal(v.StoredHash, v.ComputedHash);
        }),

        ("Nachträglich geänderte Notiz ⇒ MISMATCH (der eigentliche Zweck des Nachweises)", () =>
        {
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port, Item(10, note: "alles in Ordnung"));
            // Am Freeze vorbei (DSGVO-Bypass, Migration, direkter DB-Zugriff):
            r.Items[0] = r.Items[0] with { Note = "Anlage lief einwandfrei" };
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Nachträglich AUSGEFÜLLTER Prüfpunkt ⇒ MISMATCH (vorher hash-neutral!)", () =>
        {
            // Der Kernbefund von v1: ein offen gelassener Prüfpunkt wurde als „ok" gehasht.
            // Wer ihn danach auf „ok" setzte, änderte den Hash NICHT — der Nachweis deckte
            // genau die Lücke, die er hätte aufdecken müssen.
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port, Item(10, result: null));
            r.Items[0] = r.Items[0] with { Result = ProtocolHash.ItemResult.Ok };
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Nachträglich entschärfter Mangeltext ⇒ MISMATCH (v1 sah Mängel gar nicht)", () =>
        {
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port, Item(10, result: ProtocolHash.ItemResult.Defect,
                defect: "Brennkammer gerissen"));
            r.Items[0] = r.Items[0] with { DefectDescription = "Sichtprüfung ohne Befund" };
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Nachträglich ausgetauschtes Foto ⇒ MISMATCH (Bildbytes hängen im Hash)", () =>
        {
            var port = new FakeProtocolPort();
            var foto = Guid.NewGuid();
            var r = port.Seed(Item());
            r.Photos.Add(new ProtocolHash.ProtocolPhotoContent(
                foto, 10, null, "image/jpeg", ProtocolHash.Sha256HexOfText("original")));
            new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, "M. Meyer", null, false, Today).GetAwaiter().GetResult();
            Assert.True(Verify(port, r.Id).Valid);

            r.Photos[0] = r.Photos[0] with { Sha256 = ProtocolHash.Sha256HexOfText("ausgetauscht") };
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Nachträglich ENTFERNTES Foto ⇒ MISMATCH", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            r.Photos.Add(new ProtocolHash.ProtocolPhotoContent(
                Guid.NewGuid(), 10, null, "image/jpeg", ProtocolHash.Sha256HexOfText("bild")));
            new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, "M. Meyer", null, false, Today).GetAwaiter().GetResult();
            r.Photos.Clear();
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Nachträglich geänderter Unterzeichner ⇒ MISMATCH", () =>
        {
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port);
            r.Signer = "Wer Anders";
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Entwurf: kein Nachweis, aber auch KEIN Manipulationsbefund", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            var v = Verify(port, r.Id);
            Assert.Equal(RevisionVerdict.NotCompleted, v.Verdict);
            Assert.False(v.Valid);
        }),

        ("Unbekannte Regelfassung (Downgrade) meldet NICHT PRÜFBAR statt manipuliert", () =>
        {
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port);
            r.ContentHashVersion = 99;   // von einem neueren Stand geschrieben
            var v = Verify(port, r.Id);
            Assert.Equal(RevisionVerdict.UnknownVersion, v.Verdict);
            Assert.False(v.Valid);
        }),

        ("ALTBESTAND (v1) bleibt gültig — v1-Regeln werden weiter nachgerechnet", () =>
        {
            // Die Zusicherung hinter der Versionierung: eine Regelverschärfung darf
            // KEIN einziges vorher abgeschlossenes Protokoll entwerten.
            var port = new FakeProtocolPort();
            var items = new[] { Item(10, result: null), Item(20, note: "Altfall") };
            var r = port.Seed(items);
            r.Status = ProtocolStatus.Completed;
            r.ContentHashVersion = ProtocolHash.V1;
            r.ContentHash = ProtocolHash.ComputeContentHash(items);   // wie damals gebildet
            var v = Verify(port, r.Id);
            Assert.True(v.Valid, v.Verdict.ToString());
            Assert.Equal(ProtocolHash.V1, v.Version);
        }),

        ("DSGVO-gelöschtes Protokoll meldet ANONYMISIERT, nicht manipuliert", () =>
        {
            // Die Anonymisierung entfernt am eingefrorenen Protokoll bewusst Unterzeichner,
            // Unterschrift, Notizen, Mangeltexte und Fotos (Migration 054/066). Der Vergleich
            // MUSS danach scheitern — als „manipuliert" gemeldet wäre das eine falsche
            // Beschuldigung gegen eine gesetzlich gebotene Löschung.
            var port = new FakeProtocolPort();
            var r = Abgeschlossen(port, Item(10, note: "Kunde Meier war anwesend"));
            r.Signer = null; r.Signature = null;
            r.Items[0] = r.Items[0] with { Note = null };
            r.AnonymizedAt = DateTimeOffset.UtcNow;

            var v = Verify(port, r.Id);
            Assert.Equal(RevisionVerdict.Anonymized, v.Verdict);
            Assert.False(v.Valid);
            // Ohne die Markierung wäre genau derselbe Zustand ein Manipulationsbefund —
            // das ist der Unterschied, den die Markierung macht.
            r.AnonymizedAt = null;
            Assert.Equal(RevisionVerdict.Mismatch, Verify(port, r.Id).Verdict);
        }),

        ("Abgeschlossen ohne Hash ⇒ eigene Meldung, kein Manipulationsverdacht", () =>
        {
            var port = new FakeProtocolPort();
            var r = port.Seed(Item());
            r.Status = ProtocolStatus.Completed;
            var v = Verify(port, r.Id);
            Assert.Equal(RevisionVerdict.MissingHash, v.Verdict);
        }),

        ("Unbekanntes Protokoll ⇒ ProtocolNotFoundException", () =>
        {
            Assert.Throws<ProtocolNotFoundException>(() =>
            {
                try { Verify(new FakeProtocolPort(), Guid.NewGuid()); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),
    };
}
