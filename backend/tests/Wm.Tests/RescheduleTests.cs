using System.Text;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

/// <summary>ADR-0049 — login-loses Verschieben: Token-Signatur + Fenster-Regeln (rein).</summary>
public static class RescheduleTests
{
    private static readonly byte[] Secret = Encoding.UTF8.GetBytes("test-reschedule-secret-0123456789");
    private static readonly byte[] Other = Encoding.UTF8.GetBytes("ein-ganz-anderes-geheimnis-xxxxxx");
    private static readonly DateOnly Today = new(2026, 7, 7);   // ein Dienstag
    private static readonly DateTimeOffset Jetzt = new(2026, 7, 7, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lauf = TimeSpan.FromDays(90);

    /// <summary>Prüfung mit den Standardwerten (jetzt, 90 Tage, Alt-Format erlaubt).</summary>
    private static RescheduleToken.Parsed? Pruefe(string token)
        => RescheduleToken.TryValidate(token, Secret, Jetzt, Lauf, acceptLegacy: true);

    /// <summary>Signiert wie der Server — für den Nachweis, dass das Präfix trennt.</summary>
    private static string SigniereWieServer(string payload)
        => Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(
            Secret, Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Token: erzeugt & validiert dieselbe Aufgaben-Id (Round-Trip)", () =>
        {
            var task = Guid.NewGuid();
            var token = RescheduleToken.Create(task, Secret, Jetzt);
            var p = Pruefe(token);
            Assert.True(p is not null);
            Assert.Equal(task, p!.Value.TaskId);
            Assert.Equal(Jetzt.ToUnixTimeSeconds(), p.Value.IssuedAt!.Value.ToUnixTimeSeconds());
            Assert.False(p.Value.IsLegacy);
        }),

        ("Token: falsches Secret ⇒ ungültig (Angreifer kennt Serverschlüssel nicht)", () =>
        {
            var token = RescheduleToken.Create(Guid.NewGuid(), Secret, Jetzt);
            Assert.True(RescheduleToken.TryValidate(token, Other, Jetzt, Lauf, true) is null);
        }),

        ("Token: manipulierte Signatur/Struktur ⇒ ungültig", () =>
        {
            var token = RescheduleToken.Create(Guid.NewGuid(), Secret, Jetzt);
            Assert.True(Pruefe(token + "ff") is null);
            Assert.True(Pruefe("kein-punkt-format") is null);
            Assert.True(Pruefe("r2.aa.bb.cc") is null);
        }),

        // ---- Z-5: Ablauf ----------------------------------------------------------------

        ("Z-5 Ablauf: nach der Lebensdauer ist der Link tot", () =>
        {
            var token = RescheduleToken.Create(Guid.NewGuid(), Secret, Jetzt);
            // Einen Tag vor Ablauf noch gültig …
            Assert.True(RescheduleToken.TryValidate(
                token, Secret, Jetzt.AddDays(89), Lauf, true) is not null);
            // … eine Sekunde nach Ablauf nicht mehr.
            Assert.True(RescheduleToken.TryValidate(
                token, Secret, Jetzt + Lauf + TimeSpan.FromSeconds(1), Lauf, true) is null);
        }),

        ("Z-5 Ablauf: Token aus der Zukunft wird abgelehnt (verstellte Uhr / Gebastel)", () =>
        {
            var token = RescheduleToken.Create(Guid.NewGuid(), Secret, Jetzt.AddDays(3));
            Assert.True(RescheduleToken.TryValidate(token, Secret, Jetzt, Lauf, true) is null);
        }),

        ("Z-5: das Präfix ist mitsigniert ⇒ ein Feed-Token kann nicht durchrutschen", () =>
        {
            // Feed-Token haben die Form „{user}.{ver}.{sig}" und werden mit DEMSELBEN
            // Geheimnis signiert. Ohne das mitsignierte „r2" wäre die signierte Zeichenkette
            // identisch aufgebaut („{guid}.{zahl}") — die Signatur hätte gepasst.
            var user = Guid.NewGuid();
            var feedPayload = $"{user:N}.7";
            var feedSig = SigniereWieServer(feedPayload);
            Assert.True(Pruefe($"{feedPayload}.{feedSig}") is null);        // 3 Teile ⇒ kein Format
            Assert.True(Pruefe($"r2.{feedPayload}.{feedSig}") is null);     // Präfix ⇒ Signatur passt nicht
        }),

        // ---- Z-5: Übergangsfrist --------------------------------------------------------

        ("Z-5 Übergang: Alt-Token gilt, solange die Frist läuft — danach nicht mehr", () =>
        {
            var task = Guid.NewGuid();
            var alt = RescheduleToken.CreateLegacy(task, Secret);

            var mitFrist = RescheduleToken.TryValidate(alt, Secret, Jetzt, Lauf, acceptLegacy: true);
            Assert.True(mitFrist is not null);
            Assert.Equal(task, mitFrist!.Value.TaskId);
            Assert.True(mitFrist.Value.IsLegacy);              // kann sein Alter nicht belegen
            Assert.True(mitFrist.Value.IssuedAt is null);

            Assert.True(RescheduleToken.TryValidate(
                alt, Secret, Jetzt, Lauf, acceptLegacy: false) is null);
        }),

        ("Z-5 Übergang: auch ein Alt-Token braucht die richtige Signatur", () =>
        {
            var alt = RescheduleToken.CreateLegacy(Guid.NewGuid(), Secret);
            Assert.True(RescheduleToken.TryValidate(alt, Other, Jetzt, Lauf, true) is null);
        }),

        ("Fenster: frühestes Datum ist morgen, aber nicht vor Fensterbeginn", () =>
        {
            // Fenster beginnt in der Zukunft ⇒ MinDate = Fensterbeginn.
            Assert.Equal(new DateOnly(2026, 7, 20),
                RescheduleWindow.MinDate(new DateOnly(2026, 7, 20), Today));
            // Fenster hat schon begonnen ⇒ MinDate = morgen.
            Assert.Equal(Today.AddDays(1),
                RescheduleWindow.MinDate(new DateOnly(2026, 7, 1), Today));
        }),

        ("Fenster: IsAllowed nur zwischen MinDate und DueUntil", () =>
        {
            var from = new DateOnly(2026, 7, 1); var until = new DateOnly(2026, 7, 31);
            Assert.True(RescheduleWindow.IsAllowed(Today.AddDays(1), from, until, Today));   // morgen ok
            Assert.False(RescheduleWindow.IsAllowed(Today, from, until, Today));              // heute zu früh
            Assert.False(RescheduleWindow.IsAllowed(new DateOnly(2026, 8, 1), from, until, Today)); // nach Fenster
        }),

        ("Verschiebbar: offene/terminierte Aufgaben ja, abgeschlossene/storniert nein", () =>
        {
            Assert.True(RescheduleWindow.IsReschedulable(TaskStatus.Due));
            Assert.True(RescheduleWindow.IsReschedulable(TaskStatus.Scheduled));
            Assert.False(RescheduleWindow.IsReschedulable(TaskStatus.Completed));
            Assert.False(RescheduleWindow.IsReschedulable(TaskStatus.Cancelled));
        }),

        ("Nähe (③): PLZ-Region = erste 2 Stellen; zu kurz/leer ⇒ null", () =>
        {
            Assert.Equal("20", PlzProximity.RegionOf("20095"));
            Assert.Equal("20", PlzProximity.RegionOf("20144"));
            Assert.Equal("80", PlzProximity.RegionOf(" 80331 "));   // getrimmt
            Assert.True(PlzProximity.RegionOf("2") is null);         // zu kurz
            Assert.True(PlzProximity.RegionOf("") is null);
            Assert.True(PlzProximity.RegionOf(null) is null);
            // Verschiedene Regionen sind NICHT nah (20 ≠ 80).
            Assert.True(PlzProximity.RegionOf("20095") != PlzProximity.RegionOf("80331"));
        }),

        ("Nähe zweistufig (C3): 3-stellig = Stufe 0, nur 2-stellig = Stufe 1, sonst null", () =>
        {
            // Gleiche engere Region („200") ⇒ am nächsten (0).
            Assert.Equal(0, PlzProximity.Tier("20095", "20099"));   // beide „200"
            Assert.Equal(0, PlzProximity.Tier(" 20095 ", "20099"));  // getrimmt
            // Gleiche Leitregion („20"), aber andere engere Region („201"/„205" ≠ „200") ⇒ Stufe 1.
            Assert.Equal(1, PlzProximity.Tier("20095", "20144"));   // „200" vs „201"
            Assert.Equal(1, PlzProximity.Tier("20095", "20537"));   // „200" vs „205"
            // Andere Leitregion ⇒ gar nicht nah.
            Assert.True(PlzProximity.Tier("20095", "80331") is null);
            // Fehlende/zu kurze PLZ ⇒ null.
            Assert.True(PlzProximity.Tier("20095", null) is null);
            Assert.True(PlzProximity.Tier("2", "20095") is null);
            // Zu kurz für 3 Stellen, aber gleiche Leitregion ⇒ Stufe 1 (nicht 0).
            Assert.Equal(1, PlzProximity.Tier("20", "20095"));
        }),

        ("Link (②b): {base}/termin/{token}, Token validiert, Basis-Slash egal", () =>
        {
            var task = Guid.NewGuid();
            var link = RescheduleLink.For("https://wartung.example.de", task, Secret, Jetzt);
            Assert.True(link.StartsWith("https://wartung.example.de/termin/"));
            var token = link["https://wartung.example.de/termin/".Length..];
            Assert.Equal(task, Pruefe(token)!.Value.TaskId);
            // Trailing Slash der Basis darf keinen Doppel-Slash erzeugen.
            var link2 = RescheduleLink.For("https://wartung.example.de/", task, Secret, Jetzt);
            Assert.False(link2.Contains("//termin"));
            Assert.Equal(link, link2);
        }),
    };
}
