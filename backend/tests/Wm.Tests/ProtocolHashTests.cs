using Wm.Domain.Maintenance;
using static Wm.Domain.Maintenance.ProtocolHash;

namespace Wm.Tests;

public static class ProtocolHashTests
{
    private static ProtocolItemContent Item(int pos, string label = "Sichtprüfung",
        ItemResult? result = ItemResult.Ok, decimal? value = null, string? unit = null,
        string? note = null)
        => new(pos, label, result, value, unit, note);

    /// <summary>Der v1-Vektor, byte-genau. Ändert sich dieser Hash, ist der
    /// Revisionsnachweis JEDES vor Migration 065 abgeschlossenen Protokolls entwertet.</summary>
    private static readonly ProtocolItemContent[] V1Vektor =
    [
        new(10, "Sichtprüfung", null, null, null, null),
        new(20, "Druck", ItemResult.Defect, 1.50m, "bar", "ölig"),
    ];

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("EINGEFROREN: der v1-Hash eines festen Vektors darf sich NIE ändern", () =>
        {
            // Ein Revisionsnachweis, dessen Regeln sich unbemerkt verschieben, entwertet
            // rückwirkend den gesamten Altbestand. Dieser Vektor ist die Sperre davor —
            // er deckt zugleich UTF-8 (Umlaute), Skalen-Normalisierung (1.50 ⇒ 1.5),
            // Feld-Weglassen und den historischen null⇒"ok"-Kollaps ab.
            Assert.Equal(
                "ed0e135f1c65e1ce599984783aa7cdf49beeb3af60a3e832cd08e0d9e2cf15e4",
                ComputeContentHash(V1Vektor));
            Assert.Equal(
                "{\"items\":[{\"position\":10,\"label\":\"Sichtprüfung\",\"result\":\"ok\"},"
                + "{\"position\":20,\"label\":\"Druck\",\"result\":\"defect\",\"value\":1.5,"
                + "\"unit\":\"bar\",\"note\":\"ölig\"}]}",
                BuildCanonicalJson(V1Vektor));
        }),

        ("Compute(…, V1) ist identisch mit dem alten Einstiegspunkt", () =>
        {
            // Beim Prüfen von Altbestand läuft der Hash über Compute(…, gespeicherteFassung).
            // Liefe der auch nur ein Byte anders als der damalige ComputeContentHash, meldete
            // die Prüfung jedes Altprotokoll als manipuliert.
            var content = new ProtocolContent(V1Vektor, [], "M. Meyer", false, "deadbeef");
            Assert.Equal(ComputeContentHash(V1Vektor), Compute(content, V1));
        }),

        ("EINGEFROREN: der v2-Hash eines festen Vektors", () =>
        {
            var items = new ProtocolItemContent[]
            {
                new(10, "Sichtprüfung", null, null, null, null),
                new(20, "Druck", ItemResult.Defect, 1.50m, "bar", "ölig",
                    ChecklistItemType.Measurement, "Riss", DefectSeverity.High, true),
            };
            var foto = new ProtocolPhotoContent(
                new Guid("11111111-1111-1111-1111-111111111111"), 20, null, "image/jpeg",
                new string('a', 64));
            var hash = Compute(new ProtocolContent(items, [foto], null, true, null), V2);
            Assert.Equal("c47336ff95a618c07394bdf24a05a1899545fceb274093046039f212f48fa5e8", hash);
        }),

        ("v2: NICHT beurteilt ≠ mit OK abgehakt (der Kernbefund von v1)", () =>
        {
            // v1 hashte beides als "ok": ein nie geprüfter Punkt war vom bewusst
            // freigegebenen nicht unterscheidbar — und ihn nachträglich auszufüllen
            // war hash-neutral.
            var offen = new ProtocolContent([Item(10, result: null)], [], null, true, null);
            var okay = new ProtocolContent([Item(10, result: ItemResult.Ok)], [], null, true, null);
            Assert.False(Compute(offen, V2) == Compute(okay, V2),
                "offener Prüfpunkt muss sich vom abgehakten unterscheiden");
            Assert.Equal(Compute(offen, V1), Compute(okay, V1));   // v1-Verhalten dokumentiert
        }),

        ("v2: Mangeltext, Schwere und Reparaturempfehlung hängen im Nachweis", () =>
        {
            static string H(string? beschreibung, DefectSeverity? schwere, bool reparatur)
                => Compute(new ProtocolContent(
                    [new(10, "Brennkammer", ItemResult.Defect, null, null, null,
                         ChecklistItemType.Check, beschreibung, schwere, reparatur)],
                    [], null, true, null), V2);

            var basis = H("Riss sichtbar", DefectSeverity.High, true);
            Assert.False(basis == H("Riss sichtbar", DefectSeverity.Low, true), "Schwere");
            Assert.False(basis == H("Riss sichtbar", DefectSeverity.High, false), "Reparatur");
            Assert.False(basis == H("kein Befund", DefectSeverity.High, true), "Beschreibung");
            Assert.False(basis == H(null, null, false), "Mangel ganz entfernt");
        }),

        ("v2: Prüfpunkt-Typ ist Teil des Nachweises", () =>
        {
            static string H(ChecklistItemType t) => Compute(new ProtocolContent(
                [new(10, "Druck", ItemResult.Ok, 1.8m, "bar", null, t)], [], null, true, null), V2);
            Assert.False(H(ChecklistItemType.Check) == H(ChecklistItemType.Measurement));
        }),

        ("v2: Fotos — Reihenfolge egal, Bildinhalt nicht", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            ProtocolPhotoContent P(Guid id, string inhalt)
                => new(id, 10, null, "image/jpeg", Sha256HexOfText(inhalt));
            string H(params ProtocolPhotoContent[] fotos) => Compute(
                new ProtocolContent([Item(10)], fotos, null, true, null), V2);

            // Eingelesen wird nach created_at — der Hash darf davon NICHT abhängen.
            Assert.Equal(H(P(a, "eins"), P(b, "zwei")), H(P(b, "zwei"), P(a, "eins")));
            // Ausgetauschtes Bild unter derselben Id ⇒ anderer Hash.
            Assert.False(H(P(a, "eins")) == H(P(a, "manipuliert")));
            // Foto entfernt ⇒ anderer Hash.
            Assert.False(H(P(a, "eins"), P(b, "zwei")) == H(P(a, "eins")));
            // Foto an einen anderen Prüfpunkt gehängt ⇒ anderer Hash.
            Assert.False(H(P(a, "eins")) == H(P(a, "eins") with { ItemPosition = 20 }));
        }),

        ("v2: Unterzeichner, Abwesenheitsvermerk und Unterschrift hängen im Nachweis", () =>
        {
            string H(string? signer, bool absent, string? sig) => Compute(
                new ProtocolContent([Item(10)], [], signer, absent, sig), V2);
            var basis = H("M. Meyer", false, "aa");
            Assert.False(basis == H("K. Schulz", false, "aa"), "Unterzeichner");
            Assert.False(basis == H("M. Meyer", true, "aa"), "Abwesenheitsvermerk");
            Assert.False(basis == H("M. Meyer", false, "bb"), "Unterschriftsbild");
            Assert.False(basis == H("M. Meyer", false, null), "Unterschrift entfernt");
        }),

        ("v2: kein Feld-Verschmieren zwischen Kopfdaten und Prüfpunkten", () =>
        {
            // „signer=X, kein Punkt-Label" darf nicht mit „kein signer, Label=X" kollidieren.
            var a = Compute(new ProtocolContent([Item(10, "")], [], "X", true, null), V2);
            var b = Compute(new ProtocolContent([Item(10, "X")], [], null, true, null), V2);
            Assert.False(a == b);
        }),

        ("Unbekannte Regelfassung wirft — und wird NICHT still als v1 gerechnet", () =>
        {
            var content = new ProtocolContent([Item(10)], [], null, true, null);
            Assert.Throws<UnknownHashVersionException>(() => Compute(content, 99));
            Assert.Throws<UnknownHashVersionException>(() => Compute(content, 0));
        }),

        ("Determinismus: gleicher Inhalt ⇒ identischer Hash (64 Hex-Zeichen)", () =>
        {
            var h1 = ComputeContentHash([Item(10), Item(20, "Druck", value: 1.8m, unit: "bar")]);
            var h2 = ComputeContentHash([Item(10), Item(20, "Druck", value: 1.8m, unit: "bar")]);
            Assert.Equal(h1, h2);
            Assert.Equal(64, h1.Length);
            Assert.True(h1.All(c => "0123456789abcdef".Contains(c)), "lowercase-Hex erwartet");
        }),

        ("Kanonisch: Einfüge-Reihenfolge egal — Position bestimmt die Ordnung", () =>
        {
            var a = ComputeContentHash([Item(10, "Erst"), Item(20, "Zweit")]);
            var b = ComputeContentHash([Item(20, "Zweit"), Item(10, "Erst")]);
            Assert.Equal(a, b);
        }),

        ("Kanonisch: 1.50 und 1.5 sind derselbe Messwert ⇒ derselbe Hash", () =>
        {
            var a = ComputeContentHash([Item(10, "Druck", value: 1.50m, unit: "bar")]);
            var b = ComputeContentHash([Item(10, "Druck", value: 1.5m, unit: "bar")]);
            Assert.Equal(a, b);
            Assert.Equal("1.5", CanonicalDecimal(1.50m));
            Assert.Equal("2", CanonicalDecimal(2.0m));
            Assert.Equal("-0.75", CanonicalDecimal(-0.750m));
        }),

        ("Manipulationsnachweis: EIN geänderter Messwert ⇒ anderer Hash", () =>
        {
            var a = ComputeContentHash([Item(10, "CO2", value: 9.2m, unit: "%")]);
            var b = ComputeContentHash([Item(10, "CO2", value: 9.3m, unit: "%")]);
            Assert.False(a == b, "Hash muss sich bei Messwert-Änderung ändern");
        }),

        ("Manipulationsnachweis: Ergebnis OK→Mangel ⇒ anderer Hash", () =>
        {
            var a = ComputeContentHash([Item(10)]);
            var b = ComputeContentHash([Item(10, result: ItemResult.Defect)]);
            Assert.False(a == b);
        }),

        ("Kein Feld-Verschmieren: (value=1, ohne unit) ≠ (ohne value, unit='1')", () =>
        {
            var a = ComputeContentHash([Item(10, value: 1m)]);
            var b = ComputeContentHash([Item(10, unit: "1")]);
            Assert.False(a == b, "unterschiedliche Felder dürfen nicht kollidieren");
        }),

        ("JSON-Escaping: Anführungszeichen/Umbruch/Umlaute in Notizen sind hash-stabil", () =>
        {
            var note = "Kunde sagt: \"tropft\"\nWärmetauscher ölig";
            var json = BuildCanonicalJson([Item(10, note: note)]);
            Assert.True(json.Contains("\\\"tropft\\\"") && json.Contains("\\n"));
            var h1 = ComputeContentHash([Item(10, note: note)]);
            var h2 = ComputeContentHash([Item(10, note: note)]);
            Assert.Equal(h1, h2);
        }),

        ("Grenzwerte: sehr kleine/große Dezimalwerte bleiben kanonisch ohne Exponent", () =>
        {
            // Sichert die Divisions-Normalisierung gegen wissenschaftliche Notation
            // und Skalen-Artefakte ab — Hash-Format darf sich NIE ändern.
            Assert.Equal("0.0000001", CanonicalDecimal(0.0000001m));
            Assert.Equal("999999999.999", CanonicalDecimal(999999999.9990m));
            Assert.Equal("0", CanonicalDecimal(0.000m));
        }),

        // ---------------- MeasurementParser (AP 7.2) ----------------
        ("Parser: deutsches Komma und englischer Punkt liefern denselben Wert", () =>
        {
            Assert.True(MeasurementParser.TryParse("1,8", out var a));
            Assert.True(MeasurementParser.TryParse("1.8", out var b));
            Assert.Equal(a, b);
            Assert.Equal(1.8m, a);
        }),

        ("Parser: Vorzeichen, Leerzeichen, ganze Zahlen", () =>
        {
            Assert.True(MeasurementParser.TryParse(" -0,5 ", out var v));
            Assert.Equal(-0.5m, v);
            Assert.True(MeasurementParser.TryParse("42", out var g));
            Assert.Equal(42m, g);
        }),

        ("Parser: Mehrdeutiges wird abgelehnt statt still fehlgedeutet", () =>
        {
            Assert.False(MeasurementParser.TryParse("1.234,5", out _));   // Tausender?
            Assert.False(MeasurementParser.TryParse("1,2,3", out _));
            Assert.False(MeasurementParser.TryParse("", out _));
            Assert.False(MeasurementParser.TryParse("abc", out _));
        }),
    };
}
