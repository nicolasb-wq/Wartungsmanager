using System.Text;
using Wm.Domain.Maintenance;

namespace Wm.Tests;

public static class IcsTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 7, 8, 6, 0, 0, TimeSpan.Zero);

    private static IcsCalendar.IcsEvent Ev(string summary = "Wartung Gastherme",
        string? location = "Musterweg 1, 20095 Hamburg", string? desc = null)
        => new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), summary, location, desc,
               new DateTimeOffset(2026, 8, 3, 8, 0, 0, TimeSpan.FromHours(2)),   // 08:00 MESZ
               new DateTimeOffset(2026, 8, 3, 9, 30, 0, TimeSpan.FromHours(2)));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Review-Befund: einsames CR im Nutzertext wird escaped, nie roh ausgegeben", () =>
        {
            // Ein nacktes \r (ohne \n) — z. B. aus Alt-Systemen oder Copy-Paste —
            // zerstörte zuvor die ICS-Zeilenstruktur (illegales Steuerzeichen).
            Assert.Equal("Zeile1\\nZeile2", IcsCalendar.Escape("Zeile1\rZeile2"));
            // \r\n bleibt EIN \n (kein Doppel-Escape durch die Ersetzungskette):
            Assert.Equal("A\\nB", IcsCalendar.Escape("A\r\nB"));
            var ics = IcsCalendar.Build("K",
                [Ev() with { Description = "Hinweis\rvom Altsystem" }], Stamp);
            Assert.False(ics.Replace("\r\n", "").Contains('\r'),
                "kein rohes CR außerhalb der CRLF-Zeilenenden");
        }),

        ("Struktur: VCALENDAR/VEVENT-Rahmen, CRLF-Zeilenenden, PUBLISH", () =>
        {
            var ics = IcsCalendar.Build("Techniker Meyer", [Ev()], Stamp);
            Assert.True(ics.StartsWith("BEGIN:VCALENDAR\r\n"), "muss mit BEGIN:VCALENDAR + CRLF starten");
            Assert.True(ics.Contains("\r\nBEGIN:VEVENT\r\n") && ics.Contains("\r\nEND:VEVENT\r\n"));
            Assert.True(ics.EndsWith("END:VCALENDAR\r\n"));
            Assert.False(ics.Replace("\r\n", "").Contains('\n'), "keine nackten LF erlaubt");
        }),

        ("Zeitzonen: MESZ 08:00 wird zu 06:00 UTC mit Z-Suffix", () =>
        {
            var ics = IcsCalendar.Build("K", [Ev()], Stamp);
            Assert.True(ics.Contains("DTSTART:20260803T060000Z"), "Start muss UTC sein");
            Assert.True(ics.Contains("DTEND:20260803T073000Z"), "Ende muss UTC sein");
        }),

        ("Escaping: Komma, Semikolon, Zeilenumbruch in SUMMARY/LOCATION", () =>
        {
            var ics = IcsCalendar.Build("K",
                [Ev(summary: "Wartung; dringend", location: "Hof, hinten\nKlingel 2")], Stamp);
            Assert.True(ics.Contains(@"SUMMARY:Wartung\; dringend"));
            Assert.True(ics.Contains(@"LOCATION:Hof\, hinten\nKlingel 2"));
        }),

        ("Folding: keine Zeile überschreitet 75 Oktette — auch mit Umlauten", () =>
        {
            var langeBeschreibung = string.Concat(Enumerable.Repeat("Prüfpunkt Wärmetauscher ä ö ü ß — ", 8));
            var ics = IcsCalendar.Build("K", [Ev(desc: langeBeschreibung)], Stamp);
            foreach (var line in ics.Split("\r\n"))
                Assert.True(Encoding.UTF8.GetByteCount(line) <= 75,
                    $"Zeile hat {Encoding.UTF8.GetByteCount(line)} Oktette: {line[..Math.Min(30, line.Length)]}…");
        }),

        ("Folding: entfaltete Zeile ergibt wieder den Originalinhalt (verlustfrei)", () =>
        {
            var original = "DESCRIPTION:" + IcsCalendar.Escape(
                string.Concat(Enumerable.Repeat("Ölbrenner düsen prüfen ", 10)));
            var gefaltet = IcsCalendar.Fold(original);
            var entfaltet = gefaltet.Replace("\r\n ", "");
            Assert.Equal(original, entfaltet);
        }),

        ("Leerer Kalender ist trotzdem gültiges Dokument", () =>
        {
            var ics = IcsCalendar.Build("Leer", [], Stamp);
            Assert.True(ics.Contains("BEGIN:VCALENDAR") && ics.Contains("END:VCALENDAR"));
            Assert.False(ics.Contains("VEVENT"));
        }),

        // ---------------- Feed-Token ----------------
        ("Token: Roundtrip erstellt und validiert", () =>
        {
            var secret = "geheim-nur-server"u8.ToArray();
            var userId = Guid.NewGuid();
            var token = IcsFeedToken.Create(userId, 1, secret);
            Assert.True(IcsFeedToken.TryValidate(token, secret, out var uid, out var v));
            Assert.Equal(userId, uid);
            Assert.Equal(1, v);
        }),

        ("Token: manipulierte Signatur oder falsches Secret ⇒ ungültig", () =>
        {
            var secret = "geheim"u8.ToArray();
            var token = IcsFeedToken.Create(Guid.NewGuid(), 1, secret);
            Assert.False(IcsFeedToken.TryValidate(token[..^2] + "zz", secret, out _, out _));
            Assert.False(IcsFeedToken.TryValidate(token, "anderes"u8.ToArray(), out _, out _));
        }),

        ("Token: Widerruf via tokenVersion — alter Token trägt alte Version im Payload", () =>
        {
            // Widerrufs-Mechanik: DB speichert aktuelle Version je User; der Endpoint
            // vergleicht validierte Token-Version mit DB-Version. Hier: Payload-Beweis.
            var secret = "geheim"u8.ToArray();
            var userId = Guid.NewGuid();
            var alt = IcsFeedToken.Create(userId, 1, secret);
            Assert.True(IcsFeedToken.TryValidate(alt, secret, out _, out var version));
            Assert.Equal(1, version);   // DB sagt inzwischen 2 ⇒ Endpoint lehnt ab
            var neu = IcsFeedToken.Create(userId, 2, secret);
            Assert.True(IcsFeedToken.TryValidate(neu, secret, out _, out var v2));
            Assert.Equal(2, v2);
        }),
    };
}
