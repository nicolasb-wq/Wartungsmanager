using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Pdf;

namespace Wm.Infrastructure.Mail;

public enum DocumentKind { Quote, Invoice }

public enum DocumentMailStatus { Sent, RedirectedTestMode, NoRecipient, NotFound, RecipientNotAllowed }

/// <summary>Ergebnis eines Beleg-Mailversands. <see cref="SentTo"/> = tatsächliche Empfängeradresse
/// (im Testmodus die Betriebsadresse). <see cref="RealDelivery"/> = false heißt: der Logging-Fallback
/// hat die Mail nur ins Log geschrieben (kein SMTP konfiguriert, nur Entwicklung/Test möglich —
/// Program.cs bricht in Produktion ohne Mail:Host den Start ab, Z-02). Das Protokoll muss diesen
/// Unterschied benennen, sonst behauptet es eine Zustellung, die es nie gab.</summary>
public sealed record DocumentMailResult(DocumentMailStatus Status, string? SentTo, bool RealDelivery = true);

/// <summary>
/// A2 (ADR-0069) — verschickt einen Beleg (Angebot/Rechnung) als PDF im Anhang an die Kundschaft.
/// Baut auf der bestehenden Mail-Technik (B8) auf: Empfänger aus den Kundendaten (bzw. eine vom
/// Büro angegebene Adresse), PDF über den jeweiligen PDF-Service, Versand über den
/// <see cref="IMailTransport"/>. <b>Testmodus</b> (Org-Schalter) leitet wie bei den Erinnerungen
/// an die Betriebsadresse um, mit [TESTMODUS]-Hinweis — so geht während der Einführung nichts
/// versehentlich an echte Kunden. Alles im Tenant-Scope des Requests (RLS).
/// </summary>
public sealed class DocumentMailService(
    WmDbContext ctx, IMailTransport transport,
    QuotePdfService quotePdf, InvoicePdfService invoicePdf)
{
    public async Task<DocumentMailResult> SendAsync(
        DocumentKind kind, Guid documentId, string? requestedTo, string subject, string body,
        CancellationToken ct = default)
    {
        // 1. Empfänger + Testmodus im Org-Scope ermitteln (Beleg → Kunde → Org).
        var head = await ctx.InTxAsync(async () => kind == DocumentKind.Quote
            ? await (from q in ctx.Quotes.AsNoTracking()
                     join c in ctx.Customers.AsNoTracking() on q.CustomerId equals c.Id
                     join o in ctx.Organizations.AsNoTracking() on q.OrganizationId equals o.Id
                     where q.Id == documentId
                     select new Head(c.Email, o.Email, o.ExternalMailTestMode)).SingleOrDefaultAsync(ct)
            : await (from i in ctx.Invoices.AsNoTracking()
                     join c in ctx.Customers.AsNoTracking() on i.CustomerId equals c.Id
                     join o in ctx.Organizations.AsNoTracking() on i.OrganizationId equals o.Id
                     where i.Id == documentId
                     select new Head(c.Email, o.Email, o.ExternalMailTestMode)).SingleOrDefaultAsync(ct), ct);

        if (head is null) return new DocumentMailResult(DocumentMailStatus.NotFound, null);

        // Prüfbefund P-17: Die vom Büro angegebene Adresse hatte Vorrang und wurde NIRGENDS geprüft.
        // Damit war die Installation als authentifizierter Mail-Relay nutzbar: Betreff (200 Zeichen)
        // und Text (5000 Zeichen) sind frei wählbar, ein PDF hängt dran, und der Versand läuft über
        // den SMTP-Server und die Absender-Reputation des Betreibers. Ein Angreifer braucht dafür
        // nur ein eigenes Konto — die Selbstregistrierung ist offen und macht ihn sofort zum Admin
        // seiner Org, wo er auch den Testmodus abschalten kann.
        //
        // Erlaubt ist ab jetzt NUR die beim Kunden hinterlegte Adresse oder die Betriebsadresse.
        // Das deckt den echten Bedarf ab (an den Kunden schicken; sich selbst eine Kopie schicken),
        // schließt aber beliebige Fremdadressen aus. Eine abweichende Wunschadresse pflegt das Büro
        // künftig am Kunden ein — dort gehört sie ohnehin hin.
        var gewuenscht = Trim(requestedTo);
        if (gewuenscht is not null
            && !string.Equals(gewuenscht, Trim(head.CustomerEmail), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(gewuenscht, Trim(head.OrgEmail), StringComparison.OrdinalIgnoreCase))
            return new DocumentMailResult(DocumentMailStatus.RecipientNotAllowed, null);

        var customerEmail = gewuenscht ?? Trim(head.CustomerEmail);
        var testMode = head.TestMode;
        var recipient = testMode ? Trim(head.OrgEmail) : customerEmail;
        if (string.IsNullOrEmpty(recipient))
            return new DocumentMailResult(DocumentMailStatus.NoRecipient, null);

        // 2. PDF rendern (der PDF-Service läuft in eigener Tx, ebenfalls im Tenant-Scope).
        var (pdf, fileName) = kind == DocumentKind.Quote
            ? (await quotePdf.RenderAsync(documentId, ct), $"angebot-{documentId}.pdf")
            : (await invoicePdf.RenderAsync(documentId, ct), $"rechnung-{documentId}.pdf");

        // 3. Betreff/Body — im Testmodus mit Hinweis, wohin es normalerweise ginge.
        var finalSubject = testMode ? $"[TESTMODUS] {subject}" : subject;
        var finalBody = testMode
            ? $"[TESTMODUS aktiv — diese Nachricht ginge normalerweise an "
              + $"{customerEmail ?? "die Kunden-E-Mail"}.]\n\n{body}"
            : body;

        await transport.SendAsync(new OutgoingMail(recipient, finalSubject, finalBody, pdf, fileName), ct);
        return new DocumentMailResult(
            testMode ? DocumentMailStatus.RedirectedTestMode : DocumentMailStatus.Sent, recipient,
            transport.IsRealDelivery);
    }

    private sealed record Head(string? CustomerEmail, string? OrgEmail, bool TestMode);
    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
