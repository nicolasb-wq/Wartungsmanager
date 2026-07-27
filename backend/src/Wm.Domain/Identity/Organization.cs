namespace Wm.Domain.Identity;

/// <summary>Der Mandant (Handwerksbetrieb). Spiegelt db/migrations/001_core_schema.sql.</summary>
public class Organization
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Email { get; set; }
    public DateOnly? TrialEndsOn { get; set; }
    public string Plan { get; set; } = "trial";
    /// <summary>Phase 6: externe Mails gehen an die Betriebsadresse statt an Kunden (Standard AN).</summary>
    public bool ExternalMailTestMode { get; set; } = true;
    /// <summary>AP 6.2: Org-Schalter für externe Erinnerungen (Migration 010).</summary>
    public bool ExternalRemindersEnabled { get; set; } = true;
    /// <summary>AP 6.2: Vorlauf „X Tage vor Fälligkeitsfenster" (Migration 010, CHECK 1–90).
    /// Seit ADR-0048 durch <see cref="ReminderLeadDaysList"/> abgelöst — Spalte bleibt
    /// physisch, wird vom Erinnerungs-Planer aber nicht mehr genutzt.</summary>
    public int ReminderLeadDays { get; set; } = 14;
    /// <summary>ADR-0048: Staffel-Vorlauf — je Wert eine Erinnerungsmail vor dem Termin
    /// (Standard {7,2,1}; Migration 028). Element-Bereich 1..90 prüft der OrgSettingsService.</summary>
    public int[] ReminderLeadDaysList { get; set; } = [7, 2, 1];
    /// <summary>C2 (ADR-0057): org-weite Soll-Kapazität je Techniker (Termine/Woche); von
    /// <see cref="AppUser.WeeklyCapacity"/> je Techniker überschreibbar (Migration 033, CHECK 1–200).</summary>
    public int DefaultWeeklyCapacity { get; set; } = 15;
    /// <summary>D1 (ADR-0060): nächste fortlaufende Angebotsnummer (Migration 034).</summary>
    public int NextQuoteNumber { get; set; } = 1;
    /// <summary>D1 (ADR-0060): MwSt-Satz für neue Angebote in Prozent (Standard 19).</summary>
    public int QuoteTaxRatePercent { get; set; } = 19;
    /// <summary>D1 (ADR-0060): Kleinunternehmer (§19 UStG) ⇒ neue Angebote weisen keine MwSt aus.</summary>
    public bool SmallBusiness { get; set; }
    /// <summary>D1c (ADR-0062): Absenderangaben des Betriebs fürs Angebots-PDF (Migration 035).
    /// Alle optional — ein frisch registrierter Betrieb hat sie noch nicht.</summary>
    public string? CompanyStreet { get; set; }
    public string? CompanyPostalCode { get; set; }
    public string? CompanyCity { get; set; }
    public string? CompanyPhone { get; set; }
    public string? CompanyEmail { get; set; }
    public string? VatId { get; set; }        // USt-IdNr.
    public string? TaxNumber { get; set; }     // Steuernummer
    /// <summary>D2 (ADR-0063): fortlaufende Rechnungsnummer (erst bei „gestellt" vergeben;
    /// Migration 036), Standard-Zahlungsziel in Tagen und Bankverbindung fürs Rechnungs-PDF.</summary>
    public int NextInvoiceNumber { get; set; } = 1;
    public int DefaultPaymentTermDays { get; set; } = 14;
    public string? Iban { get; set; }
    public string? Bic { get; set; }
    public string? BankName { get; set; }
    /// <summary>Mahnwesen (ADR-0070): Mahngebühr je Mahnstufe in Cent (Standard 500 = 5,00 €;
    /// Migration 040). Ab der 1. Mahnung fällig; Zahlungserinnerung bleibt gebührenfrei.</summary>
    public int ReminderFeeCents { get; set; } = 500;
    /// <summary>Wartungsverträge (ADR-0076): nächste fortlaufende Vertragsnummer (erst bei „aktiv"
    /// vergeben; Migration 042).</summary>
    public int NextContractNumber { get; set; } = 1;
    /// <summary>A3 (ADR-0068): frei bearbeitbare Rechtstexte des Betriebs (Migration 039).
    /// Impressum + Datenschutz erscheinen auch auf der login-losen Kunden-Portalseite;
    /// AGB nur in den Einstellungen. Alle optional.</summary>
    public string? LegalImpressum { get; set; }
    public string? LegalDatenschutz { get; set; }
    public string? LegalAgb { get; set; }
    /// <summary>
    /// Z-25 — Löschantrag des Betreibers (Migration 053). Apple 5.1.1(v) und die Google
    /// User-Data-Policy verlangen die Löschung IN DER APP; „deaktivieren" genügt nicht.
    /// Der Antrag läuft mit 30 Tagen Frist — Schutz vor dem Fehlklick und davor, dass ein
    /// übernommenes Konto in derselben Minute unwiederbringlich zerstört wird.
    /// </summary>
    public DateTimeOffset? DeletionRequestedAt { get; set; }
    public Guid? DeletionRequestedBy { get; set; }
    public DateOnly? DeletionEffectiveOn { get; set; }
    /// <summary>Gesetzt = die Anonymisierung ist ausgeführt, der Betrieb ist erledigt.</summary>
    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
