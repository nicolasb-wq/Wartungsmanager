using Wm.Infrastructure.Pdf;
using Wm.Infrastructure.Repositories;

namespace Wm.IntegrationTests;

/// <summary>
/// ADR-0042 — reine HTML-Erzeugung der DSGVO-Auskunft (ohne DB/Chromium). Prüft die
/// sicherheits-/inhaltsrelevanten Garantien: ESCAPING (keine Dokumentfälschung),
/// alle Sektionen vorhanden, Foto-ZÄHLUNG statt Binärdaten.
/// </summary>
public sealed class CustomerExportHtmlDocumentTests
{
    private static CustomerExport Sample(string notes = "VIP") => new(
        ExportedAt: new DateTimeOffset(2026, 7, 22, 9, 0, 0, TimeSpan.Zero),
        Customer: new ExportCustomer(Guid.NewGuid(), "Max Mustermann", "max@example.de", "+49 40 1",
            "Musterweg 1", "20095", "Hamburg", notes, true,
            new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero), null),
        Properties: [new ExportProperty(Guid.NewGuid(), "Filiale", "Musterweg 1", "20095", "Hamburg",
            "Schlüssel bei Frau Müller", null, null,
            new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
            [new ExportAsset(Guid.NewGuid(), "Therme", "Vaillant", "ecoTEC", "SN-1",
                new DateOnly(2019, 5, 1), null)])],
        MaintenanceHistory: [new ExportProtocol(Guid.NewGuid(), "completed",
            new DateTimeOffset(2023, 6, 1, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2023, 6, 1, 9, 0, 0, TimeSpan.Zero),
            "Max Mustermann", true, false, "Therme",
            [new ExportProtocolItem(10, "Sichtprüfung", "ok", null, null, "Alles gut", null, 0),
             new ExportProtocolItem(20, "Abgas", "defect", 9.4m, "%", null, "Riss im Wärmetauscher", 2)])],
        Notifications: [new ExportNotification(Guid.NewGuid(), "reminder", "max@example.de", true,
            "sent", new DateTimeOffset(2023, 5, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2023, 5, 1, 6, 0, 0, TimeSpan.Zero))]);

    [Fact]
    public void Alle_Sektionen_und_Kern_PII_stehen_im_HTML()
    {
        var html = CustomerExportHtmlDocument.Render(Sample(), "Heizungsbau Andersen");
        Assert.Contains("Art. 15 DSGVO", html);
        Assert.Contains("Heizungsbau Andersen", html);        // Verantwortlicher im Kopf
        Assert.Contains("Max Mustermann", html);
        Assert.Contains("max@example.de", html);
        Assert.Contains("Schlüssel bei Frau Müller", html);   // Objekt/Zugangswissen
        Assert.Contains("Therme", html);
        Assert.Contains("Riss im Wärmetauscher", html);       // Mangel-Freitext
        Assert.Contains("9,4", html);                          // Messwert mit deutschem Komma
        Assert.Contains("Wartungshistorie", html);
        Assert.Contains("Versandjournal", html);
    }

    [Fact]
    public void Foto_wird_als_Zahl_genannt_keine_Binaerdaten()
    {
        var html = CustomerExportHtmlDocument.Render(Sample(), "Betrieb");
        Assert.Contains("2 Fotos", html);
        Assert.DoesNotContain("<img", html);                   // Export trägt keine Foto-Binärdaten
        Assert.DoesNotContain("data:image", html);
    }

    [Fact]
    public void Escaping_neutralisiert_HTML_in_Freitext()
    {
        var html = CustomerExportHtmlDocument.Render(
            Sample("</td></table><h1>BEZAHLT</h1>"), "Betrieb");
        Assert.DoesNotContain("<h1>BEZAHLT</h1>", html);       // keine Dokumentfälschung
        Assert.Contains("&lt;h1&gt;BEZAHLT&lt;/h1&gt;", html);
    }

    [Fact]
    public void Selbststaendig_keine_externen_Ressourcen_oder_Skripte()
    {
        var html = CustomerExportHtmlDocument.Render(Sample(), "Betrieb");
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
    }
}
