using Wm.Domain.Documents;
using Wm.Domain.Maintenance;
using static Wm.Domain.Documents.ProtocolHtmlDocument;
using static Wm.Domain.Maintenance.ProtocolHash;

namespace Wm.Tests;

/// <summary>Erzeugt ein realistisches Demo-Protokoll (Gastherme-Vorlage aus Migration 006).
/// Der Fußzeilen-Hash wird ECHT über die gezeigten Items berechnet — dieselbe
/// Konsistenz, die später der complete-Endpoint + Render-Job garantieren.</summary>
public static class DemoDocument
{
    public static void Write(string path)
    {
        ProtocolItemContent[] items =
        [
            new(10, "Sichtprüfung Gerät, Abgasweg und Aufstellraum", ItemResult.Ok, null, null, null),
            new(20, "Brenner und Wärmetauscher reinigen", ItemResult.Ok, null, null, null),
            new(30, "Zünd- und Ionisationselektrode prüfen/einstellen", ItemResult.Ok, null, null, null),
            new(40, "Abgasmessung CO2", ItemResult.Ok, 9.2m, "%", null),
            new(50, "Abgastemperatur", ItemResult.Ok, 68m, "°C", null),
            new(60, "Anlagendruck prüfen/nachfüllen", ItemResult.Ok, 1.8m, "bar", "auf 1,8 bar nachgefüllt"),
            new(70, "Vordruck Ausdehnungsgefäß", ItemResult.Defect, 0.4m, "bar",
                "Soll 1,0 bar — Gefäß hält Druck nicht"),
            new(80, "Gas-Dichtheitsprüfung aller lösbaren Verbindungen", ItemResult.Ok, null, null, null),
            new(90, "Sicherheitsventil auf Funktion prüfen", ItemResult.Ok, null, null, null),
            new(100, "Kondensatablauf und Siphon reinigen", ItemResult.Ok, null, null, null),
            new(110, "Funktionstest Heizbetrieb und Warmwasser", ItemResult.Ok, null, null, null),
            new(120, "Bemerkungen", ItemResult.NotApplicable, null, null,
                "Kunde wünscht Angebot für Thermostat-Austausch <nächstes Jahr>"),
        ];

        var model = new Model(
            OrgName: "Heizungsbau Andersen GmbH",
            Logo: null,
            CustomerName: "Bäckerei Petersen",
            CustomerAddress: "Musterweg 1, 20095 Hamburg",
            AssetLabel: "Gastherme Keller (Vaillant ecoTEC plus)",
            AssetLocation: "Heizungsraum UG",
            TechnicianName: "K. Meyer",
            CompletedOn: new DateOnly(2026, 7, 8),
            Items: items,
            Defects:
            [
                new DefectView(
                    "Vordruck des Ausdehnungsgefäßes deutlich zu niedrig (0,4 statt 1,0 bar). " +
                    "Membran vermutlich defekt — Austausch erforderlich.",
                    DefectSeverity.High, RepairRecommended: true,
                    [new ImageRef("image/png", File.ReadAllBytes("/tmp/foto.png"))]),
            ],
            Signature: new ImageRef("image/png", File.ReadAllBytes("/tmp/sig.png")),
            SignerName: "M. Petersen (Inhaberin)",
            CustomerAbsent: false,
            ContentHash: ComputeContentHash(items));   // ECHT berechnet, nicht Platzhalter

        File.WriteAllText(path, Render(model));
        Console.WriteLine($"Demo geschrieben: {path} ({new FileInfo(path).Length / 1024} KB), " +
                          $"Hash: {model.ContentHash[..16]}…");
    }
}
