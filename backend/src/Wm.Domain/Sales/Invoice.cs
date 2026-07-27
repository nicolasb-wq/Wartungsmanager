using Wm.Domain.Common;

namespace Wm.Domain.Sales;

/// <summary>D2 (ADR-0063) — Status einer Rechnung. Fluss: Entwurf → Gestellt →
/// Bezahlt; Storniert für Fehlausstellungen (aus Entwurf oder Gestellt).</summary>
public enum InvoiceStatus { Draft, Issued, Paid, Cancelled }

/// <summary>Rechnung (Kopf). Geld liegt in den Positionen (Cent); Summen rechnet
/// <see cref="QuoteMath"/> (dieselbe Geld-Mathematik wie beim Angebot).
/// <see cref="TaxRatePercent"/>/<see cref="SmallBusiness"/>/<see cref="PaymentTermDays"/> sind ein
/// SCHNAPPSCHUSS bei Erstellung. <see cref="Number"/> ist erst ab „Gestellt" gesetzt
/// (fortlaufend, lückenlos); <see cref="IssuedOn"/>/<see cref="DueOn"/> ebenfalls; <see cref="PaidOn"/>
/// bei „Bezahlt".</summary>
public class Invoice : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid CustomerId { get; set; }
    public int? Number { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public int TaxRatePercent { get; set; }
    public bool SmallBusiness { get; set; }
    public int PaymentTermDays { get; set; } = 14;
    public string? Title { get; set; }
    public string? Notes { get; set; }
    public Guid? SourceQuoteId { get; set; }
    /// <summary>Prüfbefund P-10: Herkunft aus einem Wartungsvertrag + die abgedeckte Periode.
    /// Zusammen bilden sie (mit der Org) den eindeutigen Schlüssel, der eine Doppelabrechnung
    /// derselben Periode auf DATENBANKEBENE ausschließt — nicht nur im Anwendungscode.
    /// NULL bei freien Rechnungen und bei Bestandsbelegen vor Migration 051.</summary>
    public Guid? SourceContractId { get; set; }
    public DateOnly? BilledPeriodStart { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public DateOnly? PaidOn { get; set; }
    /// <summary>Mahnwesen (ADR-0070): erreichte Mahnstufe (0..3; <see cref="Dunning"/>),
    /// Datum der letzten Mahnung und die aktuell fällige Mahngebühr in Cent (Migration 040).</summary>
    public int ReminderLevel { get; set; }
    public DateOnly? LastRemindedOn { get; set; }
    public int ReminderFeeCents { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<InvoiceLine> Lines { get; set; } = [];
}

/// <summary>Rechnungsposition: Beschreibung, Menge, Einzelpreis netto in Cent.</summary>
public class InvoiceLine : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid InvoiceId { get; set; }
    public int Position { get; set; }
    public required string Description { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public int UnitPriceCents { get; set; }
    /// <summary>D3b (ADR-0067): aus einem Lagerartikel erzeugt ⇒ Abgang beim Stellen (Migration 038).</summary>
    public Guid? SourceMaterialId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Zahlungen (ADR-0071) — ein Zahlungseingang zu einer Rechnung (auch Teilzahlung).
/// Positiver Betrag in Cent, Zahlungsdatum ohne Uhrzeit. Löschbar (Korrektur), auditiert.</summary>
public class InvoicePayment : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid InvoiceId { get; set; }
    public int AmountCents { get; set; }
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Zahlungen (ADR-0071) — reine Zahlungs-Mathematik, getrennt von IO/DB (unit-testbar).
/// „Bezahlt" = Summe der Zahlungen; „offen" = Forderung − bezahlt (nie negativ);
/// „voll bezahlt", sobald die Zahlungen die Forderung decken.</summary>
public static class InvoicePayments
{
    public static long PaidCents(IEnumerable<int> amounts) => amounts.Sum(a => (long)a);
    public static long OpenCents(long totalCents, long paidCents) => Math.Max(0, totalCents - paidCents);
    public static bool IsFullyPaid(long totalCents, long paidCents) => totalCents > 0 && paidCents >= totalCents;
}

/// <summary>Erlaubte Statuswechsel der Rechnung.</summary>
public static class InvoiceStateMachine
{
    private static readonly IReadOnlyDictionary<InvoiceStatus, InvoiceStatus[]> Allowed =
        new Dictionary<InvoiceStatus, InvoiceStatus[]>
        {
            [InvoiceStatus.Draft] = [InvoiceStatus.Issued, InvoiceStatus.Cancelled],
            [InvoiceStatus.Issued] = [InvoiceStatus.Paid, InvoiceStatus.Cancelled],
            [InvoiceStatus.Paid] = [],                       // Endzustand
            [InvoiceStatus.Cancelled] = [],                  // Endzustand
        };

    public static bool CanTransition(InvoiceStatus from, InvoiceStatus to)
        => Allowed.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

    public static void EnsureTransition(InvoiceStatus from, InvoiceStatus to)
    {
        if (from != to && !CanTransition(from, to))
            throw new InvalidInvoiceTransitionException(from, to);
    }
}

public sealed class InvalidInvoiceTransitionException(InvoiceStatus from, InvoiceStatus to)
    : Exception($"Statuswechsel von {from} nach {to} ist nicht erlaubt.")
{
    public InvoiceStatus From { get; } = from;
    public InvoiceStatus To { get; } = to;
}

/// <summary>
/// Mahnwesen (ADR-0070) — die reine Mahn-Mathematik/Benennung, getrennt von IO/DB, damit sie
/// unit-testbar ist und Backend wie Frontend dieselbe Logik abbilden. Stufen:
/// 0 = nicht gemahnt · 1 = Zahlungserinnerung (gebührenfrei) · 2 = 1. Mahnung · 3 = 2. Mahnung.
/// Die Mahngebühr ist deterministisch aus der Stufe: <c>max(0, Stufe-1) × Gebühr-je-Stufe</c>
/// (Zahlungserinnerung frei; 1. Mahnung 1×, 2. Mahnung 2×). Dadurch ist erneutes Senden
/// derselben Stufe idempotent (keine doppelte Gebühr).
/// </summary>
public static class Dunning
{
    /// <summary>Höchste Mahnstufe (2. Mahnung). Weiter wird nicht eskaliert.</summary>
    public const int MaxLevel = 3;

    /// <summary>Nächste Stufe bei einem Mahn-Klick (gedeckelt bei <see cref="MaxLevel"/>).</summary>
    public static int NextLevel(int current) => Math.Min(Math.Max(current, 0) + 1, MaxLevel);

    /// <summary>Fällige Mahngebühr (Cent) auf der gegebenen Stufe: 0 bis Stufe 1, danach je Stufe
    /// eine Gebühr (Stufe 2 → 1×, Stufe 3 → 2×).</summary>
    public static int FeeCents(int level, int perLevelFeeCents)
        => Math.Max(0, level - 1) * Math.Max(0, perLevelFeeCents);

    /// <summary>Bezeichnung der Mahnstufe für Betreff/Anzeige.</summary>
    public static string StageLabel(int level) => level switch
    {
        1 => "Zahlungserinnerung",
        2 => "1. Mahnung",
        3 => "2. Mahnung",
        _ => "—",
    };
}

/// <summary>
/// Mahnwesen (ADR-0075) — Standard-Betreff/-Text einer Mahnung, server-seitig für die Sammel-Mahnung
/// (dort wird nicht je Rechnung von Hand editiert). Spiegelt bewusst die Frontend-Vorlage
/// (<c>lib/dunning.ts</c>); Beträge kommen fertig gerechnet herein (eine Wahrheit: Backend).
/// </summary>
public static class ReminderText
{
    public static (string Subject, string Body) Build(
        string orgName, int? number, int level, long grossCents, long feeCents, long paidCents, DateOnly? dueOn)
    {
        var stage = Dunning.StageLabel(level);
        var bez = number is { } n ? $"Nr. {n}" : "(Entwurf)";
        var gruss = "Mit freundlichen Grüßen" + (string.IsNullOrEmpty(orgName) ? "" : "\n" + orgName);

        var anrede = level >= 2
            ? $"leider konnten wir für unsere Rechnung {bez} bis heute keinen Zahlungseingang feststellen."
            : $"sicher ist es Ihrer Aufmerksamkeit entgangen — unsere Rechnung {bez} ist noch offen.";
        var gebuehrZeile = feeCents > 0 ? $"\nMahngebühr: {Euro(feeCents)}" : "";
        // Prüfbefund Z2-6: Teilzahlungen MÜSSEN sichtbar abgezogen werden. Ohne die „bereits
        // gezahlt"-Zeile und den offenen Restbetrag forderte der Mahnbrief den vollen Bruttobetrag
        // (1.190 € Rechnung + 5 € Gebühr trotz 1.000 € Anzahlung ⇒ 1.195 € statt 195 €). Der offene
        // Betrag ist die EINZIGE Wahrheit — hier zentral gerechnet (OpenCents), nicht vom Aufrufer.
        var gezahltZeile = paidCents > 0 ? $"\nBereits gezahlt: −{Euro(paidCents)}" : "";
        var totalCents = InvoicePayments.OpenCents(grossCents + feeCents, paidCents);
        var bitte = level >= 2
            ? "Wir bitten Sie, den offenen Gesamtbetrag umgehend zu begleichen."
            : "Wir bitten Sie, den offenen Betrag zeitnah zu begleichen.";

        var subject = $"{stage}: Rechnung {bez}" + (string.IsNullOrEmpty(orgName) ? "" : $" von {orgName}");
        var body = "Sehr geehrte Damen und Herren,\n\n"
            + anrede + "\n\n"
            + $"Rechnungsbetrag: {Euro(grossCents)}"
            + (dueOn is { } d ? $" (fällig am {d:dd.MM.yyyy})" : "")
            + gebuehrZeile
            + gezahltZeile + "\n"
            + $"Zu zahlender Gesamtbetrag: {Euro(totalCents)}\n\n"
            + bitte + " Die Rechnung finden Sie zur Erinnerung im Anhang.\n"
            + "Sollte sich Ihre Zahlung mit dieser Nachricht überschnitten haben, betrachten Sie sie bitte als gegenstandslos.\n\n"
            + gruss;
        return (subject, body);
    }

    // Deutsches Format MIT Tausender-Punkt („1.190,00 €", CLAUDE.md-Designregel) — „#,##0.00"
    // gruppiert, „0.00" tat es nicht. So stimmt der Mahnbrief mit der Frontend-Vorschau (Intl de-DE)
    // überein statt „1190,00 €" zu zeigen.
    private static string Euro(long cents)
        => (cents / 100m).ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " €";
}
