using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;

namespace Wm.Tests;

file sealed class FakeProtocolPort : IProtocolPort
{
    public sealed class Row
    {
        public Guid Id;
        public Guid TaskId = Guid.NewGuid();
        public Guid PlanId = Guid.NewGuid();
        public ProtocolStatus Status = ProtocolStatus.Draft;
        public string? ContentHash;
        public string? Signature;
        public List<ProtocolHash.ProtocolItemContent> Items = [];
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
            ? new ProtocolState(r.Id, r.TaskId, r.PlanId, r.Status, r.ContentHash) : null);

    public Task<IReadOnlyList<ProtocolHash.ProtocolItemContent>> GetItemsAsync(Guid id, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ProtocolHash.ProtocolItemContent>>(Rows[id].Items);

    public Task CompleteAsync(Guid id, string hash, string? signer, string? signatureDataUrl,
        bool absent, Guid taskId, Guid planId, DateOnly on, CancellationToken ct = default)
    {
        var r = Rows[id];
        // Freeze-Trigger-Spiegel: ein zweites CompleteAsync auf ein bereits
        // abgeschlossenes Protokoll würde in der echten DB am Trigger scheitern.
        if (r.Status == ProtocolStatus.Completed)
            throw new InvalidOperationException("DB-Freeze: UPDATE auf abgeschlossenes Protokoll (Trigger).");
        r.Status = ProtocolStatus.Completed;
        r.ContentHash = hash;
        r.Signature = signatureDataUrl;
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

        ("Hash entspricht ProtocolHash über dieselben Items (Konsistenz mit Renderer/Revision)", () =>
        {
            var port = new FakeProtocolPort();
            var items = new[] { Item(10), Item(20) };
            var r = port.Seed(items);
            var result = new ProtocolCompletionService(port)
                .CompleteAsync(r.Id, "X", null, false, Today).GetAwaiter().GetResult();
            Assert.Equal(ProtocolHash.ComputeContentHash(items), result.ContentHash);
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
