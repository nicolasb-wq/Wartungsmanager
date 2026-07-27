using Wm.Domain.Common;

namespace Wm.Domain.Sales;

/// <summary>Wartungsvertrag (ADR-0076) — Status. Fluss: Entwurf → Aktiv → Gekündigt/Ausgelaufen.</summary>
public enum ContractStatus { Draft, Active, Cancelled, Expired }

/// <summary>Abrechnungsintervall eines Vertrags — der Preis gilt JE Intervall.</summary>
public enum BillingInterval { Monthly, Quarterly, Yearly }

/// <summary>
/// Wartungsvertrag (Kopf). Laufzeit als <see cref="TermMonths"/> (Jahre×12+Monate); <see cref="EndOn"/>
/// = Start + Laufzeit. Preis <see cref="PriceCents"/> gilt je <see cref="BillingInterval"/>.
/// <see cref="Number"/>/<see cref="StartOn"/>/<see cref="EndOn"/>/<see cref="NextInvoiceOn"/> entstehen
/// bei „Aktiv". <see cref="TaxRatePercent"/>/<see cref="SmallBusiness"/> sind ein Schnappschuss.
/// Geld in Cent.
/// </summary>
public class ServiceContract : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid CustomerId { get; set; }
    public int? Number { get; set; }
    public ContractStatus Status { get; set; } = ContractStatus.Draft;
    public required string Title { get; set; }
    public string? Notes { get; set; }
    public int TermMonths { get; set; }
    public DateOnly? StartOn { get; set; }
    public DateOnly? EndOn { get; set; }
    public int PriceCents { get; set; }
    /// <summary>Prozentualer Rabatt (0–100) auf den Preis je Intervall (ADR-0076 P8).</summary>
    public int DiscountPercent { get; set; }
    /// <summary>Jährliche Preisanpassung in % (0–100), greift bei automatischer Verlängerung (ADR-0076 P10).</summary>
    public int PriceIndexPercent { get; set; }
    public BillingInterval BillingInterval { get; set; } = BillingInterval.Yearly;
    public int TaxRatePercent { get; set; }
    public bool SmallBusiness { get; set; }
    public bool AutoRenew { get; set; }
    /// <summary>Verlängerung um so viele Monate (null ⇒ um die ursprüngliche Laufzeit).</summary>
    public int? RenewTermMonths { get; set; }
    public int NoticePeriodDays { get; set; } = 90;
    public DateOnly? NextInvoiceOn { get; set; }
    public DateOnly? LastInvoicedOn { get; set; }
    /// <summary>Datum der letzten Ablauf-/Kündigungs-Erinnerung (ADR-0076 P9). Bei Verlängerung
    /// wieder null, damit die neue Laufzeit erneut erinnert wird.</summary>
    public DateOnly? RenewalRemindedOn { get; set; }
    public DateOnly? CancelledOn { get; set; }
    public string? CancelNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Anlagen-Abdeckung (ADR-0076 P7) — verknüpft einen Vertrag mit einer Anlage (m:n). Eine
/// Anlage darf in mehreren Verträgen stehen; die Eindeutigkeit gilt je (Vertrag, Anlage).</summary>
public class ServiceContractAsset : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid ServiceContractId { get; set; }
    public Guid AssetId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Wartungsvertrag (ADR-0076) — reine Laufzeit-/Abrechnungs-Mathematik, getrennt von IO/DB und daher
/// unit-testbar. „Ein Preis je Intervall": der hinterlegte <see cref="ServiceContract.PriceCents"/>
/// ist der Betrag PRO Abrechnung (nicht pro Jahr) — bei monatlicher Abrechnung also der Monatspreis.
/// </summary>
public static class ContractMath
{
    /// <summary>Monate je Abrechnungsintervall (monatlich=1, quartalsweise=3, jährlich=12).</summary>
    public static int IntervalMonths(BillingInterval interval) => interval switch
    {
        BillingInterval.Monthly => 1,
        BillingInterval.Quarterly => 3,
        BillingInterval.Yearly => 12,
        _ => 12,
    };

    /// <summary>Vertragsende = Start + Laufzeit (Monate).</summary>
    public static DateOnly EndOn(DateOnly start, int termMonths) => start.AddMonths(termMonths);

    /// <summary>Passt die Laufzeit glatt zum Abrechnungsintervall (Laufzeit = ganzes Vielfaches des
    /// Intervalls)? Nur dann geht die letzte Periode exakt bis zum Vertragsende auf — sonst entstünde
    /// eine angeschnittene/überzählige Schlussperiode (Review-Fix F9). Monatlich passt immer.</summary>
    public static bool TermFitsInterval(int termMonths, BillingInterval interval)
        => termMonths % IntervalMonths(interval) == 0;

    /// <summary>Rabattbetrag in Cent (P8): Preis × Rabatt% / 100, kaufmännisch gerundet.</summary>
    public static long DiscountCents(long priceCents, int discountPercent)
        => (priceCents * discountPercent + 50) / 100;

    /// <summary>Effektiver Preis je Intervall nach Rabatt (P8): Preis − Rabattbetrag.</summary>
    public static long EffectivePriceCents(long priceCents, int discountPercent)
        => priceCents - DiscountCents(priceCents, discountPercent);

    /// <summary>Auf ein Jahr normierter Vertragswert in Cent (netto): der Preis GILT je Intervall,
    /// also monatlich ×12, quartalsweise ×4, jährlich ×1. Exakt, ohne Rundung — Grundlage für ARR.</summary>
    public static long AnnualizedCents(long priceCents, BillingInterval interval) => interval switch
    {
        BillingInterval.Monthly => priceCents * 12,
        BillingInterval.Quarterly => priceCents * 4,
        BillingInterval.Yearly => priceCents,
        _ => priceCents,
    };

    /// <summary>Preis nach jährlicher Indexierung (P10): Preis + Preis × Index% / 100, kaufmännisch
    /// gerundet. Greift bei automatischer Verlängerung auf den Preis der neuen Laufzeit.</summary>
    public static int IndexedPriceCents(int priceCents, int indexPercent)
    {
        // Z2-9: durchgehend in long rechnen und sättigend auf int begrenzen. Bei automatischer
        // Verlängerung überschreibt das Ergebnis den Preis und wird NICHT erneut gegen die
        // Eingabegrenze (≤ 100 Mio Cent) validiert; ohne Deckel könnte wiederholte Indexierung
        // int.MaxValue überschreiten und ins Negative kippen (negative Vertragsposition).
        long indexed = priceCents + (priceCents * (long)indexPercent + 50) / 100;
        return indexed > int.MaxValue ? int.MaxValue : (int)indexed;
    }

    /// <summary>Monatlich wiederkehrender Umsatz (MRR) aus einem Jahreswert: Jahreswert/12,
    /// kaufmännisch gerundet. Aus der Summe der Jahreswerte ableiten, nicht je Vertrag runden.</summary>
    public static long MonthlyFromAnnual(long annualCents) => (annualCents + 6) / 12;

    /// <summary>Nächster Abrechnungstermin nach dem gegebenen (ein Intervall weiter).</summary>
    public static DateOnly NextBillingDate(DateOnly current, BillingInterval interval)
        => current.AddMonths(IntervalMonths(interval));

    /// <summary>Wie viele volle Abrechnungsperioden zwischen Vertragsbeginn und einem Periodentermin
    /// liegen. Rechnet über Jahr/Monat (nicht über den Tag) — robust gegen die Tageskappung von
    /// <c>AddMonths</c> (z. B. 31. → 28.).</summary>
    public static int PeriodsElapsed(DateOnly start, DateOnly periodStart, BillingInterval interval)
        => ((periodStart.Year - start.Year) * 12 + (periodStart.Month - start.Month)) / IntervalMonths(interval);

    /// <summary>Nächster Abrechnungstermin NACH einem Periodenstart — <b>driftfrei</b> vom Vertragsbeginn
    /// abgeleitet: <c>Start + (k+1)×Intervall</c>. Anders als wiederholtes <see cref="NextBillingDate"/>
    /// summiert sich die Tageskappung von <c>AddMonths</c> nicht auf; der Termin rastet auf dem
    /// ursprünglichen Tag ein, wo der Monat es zulässt. Verhindert eine überzählige Schlussperiode bei
    /// Verträgen mit Beginn am 29.–31. (ADR-0076 P3, Review-Fix F1).</summary>
    public static DateOnly NextInvoiceAfter(DateOnly start, DateOnly periodStart, BillingInterval interval)
        => start.AddMonths((PeriodsElapsed(start, periodStart, interval) + 1) * IntervalMonths(interval));

    /// <summary>Verlängertes Ende bei Auto-Verlängerung (um die Verlängerungslaufzeit, sonst um die
    /// ursprüngliche Laufzeit).</summary>
    public static DateOnly RenewedEnd(DateOnly end, int termMonths, int? renewTermMonths)
        => end.AddMonths(renewTermMonths ?? termMonths);

    /// <summary>„2 Jahre 6 Monate" / „6 Monate" / „1 Jahr" aus Monaten.</summary>
    public static string TermLabel(int months)
    {
        var y = months / 12;
        var m = months % 12;
        var parts = new List<string>(2);
        if (y > 0) parts.Add($"{y} {(y == 1 ? "Jahr" : "Jahre")}");
        if (m > 0) parts.Add($"{m} {(m == 1 ? "Monat" : "Monate")}");
        return parts.Count == 0 ? "0 Monate" : string.Join(" ", parts);
    }
}

/// <summary>Erlaubte Statuswechsel des Vertrags.</summary>
public static class ContractStateMachine
{
    private static readonly IReadOnlyDictionary<ContractStatus, ContractStatus[]> Allowed =
        new Dictionary<ContractStatus, ContractStatus[]>
        {
            [ContractStatus.Draft] = [ContractStatus.Active, ContractStatus.Cancelled],
            [ContractStatus.Active] = [ContractStatus.Cancelled, ContractStatus.Expired],
            [ContractStatus.Cancelled] = [],   // Endzustand
            [ContractStatus.Expired] = [],     // Endzustand
        };

    public static bool CanTransition(ContractStatus from, ContractStatus to)
        => Allowed.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

    // VERBESSERUNG V2-B2: werfende Variante wie bei Invoice/Quote/Defect/Task. Bisher hatte allein
    // der Vertrag KEINE — jeder Aufrufer musste selbst an `CanTransition` denken. Ein Aufrufer, der
    // es vergisst, schriebe einen illegalen Wechsel (z. B. Gekündigt → Aktiv) stillschweigend fest.
    public static void EnsureTransition(ContractStatus from, ContractStatus to)
    {
        if (from != to && !CanTransition(from, to))
            throw new InvalidContractTransitionException(from, to);
    }
}

public sealed class InvalidContractTransitionException(ContractStatus from, ContractStatus to)
    : Exception($"Statuswechsel von {from} nach {to} ist nicht erlaubt.");
