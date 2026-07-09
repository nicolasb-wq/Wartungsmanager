using Wm.Domain.Maintenance;
using static Wm.Domain.Maintenance.ProtocolHash;

namespace Wm.Tests;

public static class ProtocolHashTests
{
    private static ProtocolItemContent Item(int pos, string label = "Sichtprüfung",
        ItemResult result = ItemResult.Ok, decimal? value = null, string? unit = null,
        string? note = null)
        => new(pos, label, result, value, unit, note);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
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
