using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;

namespace Wm.Tests;

file sealed class FakeIcsFeedPort : IIcsFeedPort
{
    public Dictionary<Guid, FeedUser> Users = new();
    public Dictionary<Guid, List<IcsCalendar.IcsEvent>> Events = new();

    public Task<FeedUser?> GetFeedUserAsync(Guid userId, CancellationToken ct = default)
        => Task.FromResult(Users.TryGetValue(userId, out var u) ? u : null);

    public Task<IReadOnlyList<IcsCalendar.IcsEvent>> GetUpcomingEventsAsync(Guid userId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<IcsCalendar.IcsEvent>>(
            Events.TryGetValue(userId, out var e) ? e : []);
}

public static class IcsFeedServiceTests
{
    private static readonly byte[] Secret = "server-only-secret-key"u8.ToArray();
    private static readonly DateTimeOffset Now = new(2026, 7, 8, 6, 0, 0, TimeSpan.Zero);

    private static IcsCalendar.IcsEvent Ev(string summary = "Wartung Gastherme")
        => new(Guid.NewGuid(), summary, "Musterweg 1", null,
               new DateTimeOffset(2026, 8, 3, 8, 0, 0, TimeSpan.FromHours(2)),
               new DateTimeOffset(2026, 8, 3, 9, 0, 0, TimeSpan.FromHours(2)));

    // Rückgabe ohne den file-lokalen Fake-Typ (der darf nicht in public-Signaturen);
    // der Port wird als out geliefert, wo ein Test ihn nachträglich braucht.
    private static IcsFeedService Build(out Guid userId,
        int dbTokenVersion = 1, bool userExists = true, params IcsCalendar.IcsEvent[] events)
    {
        userId = Guid.NewGuid();
        var port = new FakeIcsFeedPort();
        if (userExists)
        {
            port.Users[userId] = new FeedUser(userId, "K. Meyer", dbTokenVersion);
            port.Events[userId] = events.ToList();
        }
        return new IcsFeedService(port, Secret);
    }


    private static string Denied(IcsFeedService.FeedResult r) => r switch
    {
        IcsFeedService.FeedResult.Ok => "ok",
        IcsFeedService.FeedResult.Denied => "denied",
        _ => "?",
    };

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Gültiger Token liefert ICS mit den Terminen des Users", () =>
        {
            var svc = Build(out var userId, dbTokenVersion: 1, events: Ev("Wartung A"));
            var token = IcsFeedToken.Create(userId, 1, Secret);
            var result = svc.GetFeedAsync(token, Now).GetAwaiter().GetResult();
            var ok = result as IcsFeedService.FeedResult.Ok;
            Assert.True(ok is not null, "erwartet Ok");
            Assert.True(ok!.IcsContent.Contains("BEGIN:VCALENDAR"));
            Assert.True(ok.IcsContent.Contains("Wartung A"));
            Assert.True(ok.IcsContent.Contains("K. Meyer"));   // Kalendername
        }),

        ("Manipulierter Token (falsche Signatur) ⇒ Denied", () =>
        {
            var svc = Build(out var userId);
            var token = IcsFeedToken.Create(userId, 1, Secret);
            var manipuliert = token[..^2] + "00";
            Assert.Equal("denied", Denied(svc.GetFeedAsync(manipuliert, Now).GetAwaiter().GetResult()));
        }),

        ("Falsches Secret ⇒ Denied (Angreifer kennt Serverschlüssel nicht)", () =>
        {
            var svc = Build(out var userId);
            var fremderToken = IcsFeedToken.Create(userId, 1, "anderes-secret"u8.ToArray());
            Assert.Equal("denied", Denied(svc.GetFeedAsync(fremderToken, Now).GetAwaiter().GetResult()));
        }),

        ("WIDERRUF: DB-tokenVersion höher als im Token ⇒ Denied (alte URL ungültig)", () =>
        {
            var svc = Build(out var userId, dbTokenVersion: 2);   // User hat widerrufen → Version 2
            var alterToken = IcsFeedToken.Create(userId, 1, Secret);  // trägt noch Version 1
            Assert.Equal("denied", Denied(svc.GetFeedAsync(alterToken, Now).GetAwaiter().GetResult()));
        }),

        ("Nach Widerruf: NEU ausgegebener Token (Version 2) funktioniert wieder", () =>
        {
            var svc = Build(out var userId, dbTokenVersion: 2, events: Ev());
            var neuerToken = IcsFeedToken.Create(userId, 2, Secret);
            Assert.Equal("ok", Denied(svc.GetFeedAsync(neuerToken, Now).GetAwaiter().GetResult()));
        }),

        ("Unbekannter/inaktiver User ⇒ Denied (gleiche Antwort wie ungültiger Token, keine Enumeration)", () =>
        {
            var svc = Build(out var userId, userExists: false);
            var token = IcsFeedToken.Create(userId, 1, Secret);
            Assert.Equal("denied", Denied(svc.GetFeedAsync(token, Now).GetAwaiter().GetResult()));
        }),

        ("Fremdzugriff-Schutz: Token für User A liefert NIE die Termine von User B", () =>
        {
            // User A hat keine Events; User B schon. Ein für A gültiger Token darf
            // ausschließlich A's (leeren) Kalender liefern — der Port ist auf userId begrenzt.
            var port = new FakeIcsFeedPort();
            var userIdA = Guid.NewGuid();
            var userIdB = Guid.NewGuid();
            port.Users[userIdA] = new FeedUser(userIdA, "K. Meyer", 1);
            port.Events[userIdA] = [];   // A hat keine Termine
            port.Users[userIdB] = new FeedUser(userIdB, "Fremd", 1);
            port.Events[userIdB] = [Ev("GEHEIM Termin B")];
            var svc = new IcsFeedService(port, Secret);

            var tokenA = IcsFeedToken.Create(userIdA, 1, Secret);
            var ok = svc.GetFeedAsync(tokenA, Now).GetAwaiter().GetResult() as IcsFeedService.FeedResult.Ok;
            Assert.True(ok is not null);
            Assert.False(ok!.IcsContent.Contains("GEHEIM Termin B"),
                "Kalender von A darf keine Termine von B enthalten");
        }),

        ("Leerer Kalender (User ohne Termine) ist trotzdem gültiges ICS, nicht Denied", () =>
        {
            var svc = Build(out var userId);   // keine Events
            var token = IcsFeedToken.Create(userId, 1, Secret);
            var ok = svc.GetFeedAsync(token, Now).GetAwaiter().GetResult() as IcsFeedService.FeedResult.Ok;
            Assert.True(ok is not null);
            Assert.True(ok!.IcsContent.Contains("BEGIN:VCALENDAR") && ok.IcsContent.Contains("END:VCALENDAR"));
            Assert.False(ok.IcsContent.Contains("BEGIN:VEVENT"));
        }),

        ("Kaputter Token-String (kein Punkt-Format) ⇒ Denied, keine Exception", () =>
        {
            var svc = Build(out _);
            Assert.Equal("denied", Denied(svc.GetFeedAsync("voelliger-muell", Now).GetAwaiter().GetResult()));
            Assert.Equal("denied", Denied(svc.GetFeedAsync("", Now).GetAwaiter().GetResult()));
        }),
    };
}
