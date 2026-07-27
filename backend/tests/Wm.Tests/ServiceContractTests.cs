using Wm.Domain.Sales;

namespace Wm.Tests;

/// <summary>Wartungsvertrag (ADR-0076) — Laufzeit-/Abrechnungs-Mathematik + Zustandsautomat (rein).</summary>
public static class ServiceContractTests
{
    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("ContractMath.IntervalMonths: monatlich=1, quartalsweise=3, jährlich=12", () =>
        {
            Assert.Equal(1, ContractMath.IntervalMonths(BillingInterval.Monthly));
            Assert.Equal(3, ContractMath.IntervalMonths(BillingInterval.Quarterly));
            Assert.Equal(12, ContractMath.IntervalMonths(BillingInterval.Yearly));
        }),

        ("ContractMath.TermFitsInterval: Laufzeit muss ganzes Vielfaches des Intervalls sein (F9)", () =>
        {
            Assert.True(ContractMath.TermFitsInterval(5, BillingInterval.Monthly));    // monatlich passt immer
            Assert.True(ContractMath.TermFitsInterval(12, BillingInterval.Quarterly)); // 4 Quartale
            Assert.False(ContractMath.TermFitsInterval(14, BillingInterval.Quarterly));// 14/3 ≠ ganz
            Assert.True(ContractMath.TermFitsInterval(24, BillingInterval.Yearly));    // 2 Jahre
            Assert.False(ContractMath.TermFitsInterval(30, BillingInterval.Yearly));   // 2,5 Jahre
        }),

        ("ContractMath.EndOn: Start + Laufzeit (Monate)", () =>
        {
            Assert.Equal(new DateOnly(2028, 7, 15), ContractMath.EndOn(new DateOnly(2026, 1, 15), 30));   // 2 J 6 M
            Assert.Equal(new DateOnly(2027, 1, 1), ContractMath.EndOn(new DateOnly(2026, 1, 1), 12));
        }),

        ("ContractMath.NextInvoiceAfter: driftfrei — Monatsende rastet wieder auf den Tag ein (F1)", () =>
        {
            // Start 31.01.: naives AddMonths(1) bliebe bei 28. hängen; NextInvoiceAfter rechnet vom Start.
            var start = new DateOnly(2025, 1, 31);
            var m = BillingInterval.Monthly;
            Assert.Equal(new DateOnly(2025, 2, 28), ContractMath.NextInvoiceAfter(start, start, m));                    // k=0 → +1
            Assert.Equal(new DateOnly(2025, 3, 31), ContractMath.NextInvoiceAfter(start, new DateOnly(2025, 2, 28), m)); // k=1 → +2 (rastet auf 31)
            Assert.Equal(new DateOnly(2025, 4, 30), ContractMath.NextInvoiceAfter(start, new DateOnly(2025, 3, 31), m)); // k=2 → +3
        }),

        ("ContractMath: Monatsende-Vertrag ergibt GENAU Laufzeit-viele Perioden (kein 13. Monat, F1)", () =>
        {
            // 12 Monate, Start 31.01.2025 → Ende 31.01.2026. Perioden anhand des Stopp-Tests zählen.
            var start = new DateOnly(2025, 1, 31);
            var end = ContractMath.EndOn(start, 12);
            var interval = BillingInterval.Monthly;
            int perioden = 0;
            var periodStart = start;
            while (perioden < 24)   // Sicherheitslimit
            {
                perioden++;
                var next = ContractMath.NextInvoiceAfter(start, periodStart, interval);
                if (next >= end) break;
                periodStart = next;
            }
            Assert.Equal(12, perioden);   // vor dem Fix wären es 13

            // Quartalsweise, 12 Monate, Start 31.01. → 4 Perioden (vor dem Fix 5).
            perioden = 0; periodStart = start; var q = BillingInterval.Quarterly; var endQ = ContractMath.EndOn(start, 12);
            while (perioden < 24)
            {
                perioden++;
                var next = ContractMath.NextInvoiceAfter(start, periodStart, q);
                if (next >= endQ) break;
                periodStart = next;
            }
            Assert.Equal(4, perioden);
        }),

        ("ContractMath.NextBillingDate: rückt um ein Intervall weiter", () =>
        {
            Assert.Equal(new DateOnly(2027, 1, 1), ContractMath.NextBillingDate(new DateOnly(2026, 1, 1), BillingInterval.Yearly));
            Assert.Equal(new DateOnly(2026, 4, 1), ContractMath.NextBillingDate(new DateOnly(2026, 1, 1), BillingInterval.Quarterly));
            Assert.Equal(new DateOnly(2026, 2, 1), ContractMath.NextBillingDate(new DateOnly(2026, 1, 1), BillingInterval.Monthly));
        }),

        ("ContractMath.RenewedEnd: um Verlängerungslaufzeit, sonst um die ursprüngliche Laufzeit", () =>
        {
            Assert.Equal(new DateOnly(2028, 1, 1), ContractMath.RenewedEnd(new DateOnly(2027, 1, 1), 12, null));   // Fallback = Laufzeit
            Assert.Equal(new DateOnly(2027, 7, 1), ContractMath.RenewedEnd(new DateOnly(2027, 1, 1), 12, 6));      // explizit 6 Monate
        }),

        ("ContractMath.TermLabel: Monate zu Jahre/Monate-Text", () =>
        {
            Assert.Equal("2 Jahre 6 Monate", ContractMath.TermLabel(30));
            Assert.Equal("1 Jahr", ContractMath.TermLabel(12));
            Assert.Equal("2 Jahre", ContractMath.TermLabel(24));
            Assert.Equal("6 Monate", ContractMath.TermLabel(6));
            Assert.Equal("1 Monat", ContractMath.TermLabel(1));
        }),

        ("ContractMath.AnnualizedCents: Preis je Intervall auf ein Jahr normiert (×12/×4/×1)", () =>
        {
            Assert.Equal(120000, ContractMath.AnnualizedCents(10000, BillingInterval.Monthly));    // 100 €/Monat ⇒ 1.200 €/Jahr
            Assert.Equal(120000, ContractMath.AnnualizedCents(30000, BillingInterval.Quarterly));   // 300 €/Quartal ⇒ 1.200 €/Jahr
            Assert.Equal(30000, ContractMath.AnnualizedCents(30000, BillingInterval.Yearly));       // 300 €/Jahr
        }),

        ("ContractMath.DiscountCents/EffectivePriceCents: Rabatt kaufmännisch gerundet", () =>
        {
            Assert.Equal(3000, ContractMath.DiscountCents(30000, 10));    // 10 % von 300 € = 30 €
            Assert.Equal(27000, ContractMath.EffectivePriceCents(30000, 10));
            Assert.Equal(0, ContractMath.DiscountCents(30000, 0));
            Assert.Equal(30000, ContractMath.EffectivePriceCents(30000, 0));
            Assert.Equal(2, ContractMath.DiscountCents(150, 1));          // 1 % von 1,50 € = 0,015 € ⇒ 0,02 € (gerundet)
            Assert.Equal(0, ContractMath.EffectivePriceCents(30000, 100)); // 100 % ⇒ 0
        }),

        ("ContractMath.IndexedPriceCents: jährliche Preisanpassung, kaufmännisch gerundet", () =>
        {
            Assert.Equal(30900, ContractMath.IndexedPriceCents(30000, 3));   // +3 % von 300 € ⇒ 309 €
            Assert.Equal(30000, ContractMath.IndexedPriceCents(30000, 0));   // 0 % ⇒ unverändert
            Assert.Equal(10100, ContractMath.IndexedPriceCents(10000, 1));   // +1 % von 100 € ⇒ 101 €
            // Z2-9: Bei wiederholter Verlängerung wird der Preis überschrieben und NICHT neu
            // validiert; ein extremer Zwischenwert nahe int.MaxValue darf NICHT ins Negative kippen,
            // sondern sättigt. (Realistische Preise bleiben davon unberührt.)
            Assert.Equal(int.MaxValue, ContractMath.IndexedPriceCents(int.MaxValue, 100));
            Assert.True(ContractMath.IndexedPriceCents(2_000_000_000, 50) >= 0, "kein Vorzeichenüberlauf");
        }),

        ("ContractMath.MonthlyFromAnnual: Jahreswert/12, kaufmännisch gerundet", () =>
        {
            Assert.Equal(2500, ContractMath.MonthlyFromAnnual(30000));   // 300 €/Jahr ⇒ 25,00 €/Monat
            Assert.Equal(10000, ContractMath.MonthlyFromAnnual(120000)); // 1.200 €/Jahr ⇒ 100 €/Monat
            Assert.Equal(0, ContractMath.MonthlyFromAnnual(0));
            Assert.Equal(833, ContractMath.MonthlyFromAnnual(10000));    // 100 €/Jahr ⇒ 8,3333… ⇒ 8,33 € (abgerundet)
            Assert.Equal(750, ContractMath.MonthlyFromAnnual(9000));     // 90 €/Jahr ⇒ 7,50 €/Monat (exakt)
        }),

        ("ContractStateMachine: Entwurf→Aktiv/Verworfen, Aktiv→Gekündigt/Ausgelaufen; Endzustände dicht", () =>
        {
            Assert.True(ContractStateMachine.CanTransition(ContractStatus.Draft, ContractStatus.Active));
            Assert.True(ContractStateMachine.CanTransition(ContractStatus.Draft, ContractStatus.Cancelled));
            Assert.True(ContractStateMachine.CanTransition(ContractStatus.Active, ContractStatus.Cancelled));
            Assert.True(ContractStateMachine.CanTransition(ContractStatus.Active, ContractStatus.Expired));
            Assert.False(ContractStateMachine.CanTransition(ContractStatus.Draft, ContractStatus.Expired));   // kein Sprung
            Assert.False(ContractStateMachine.CanTransition(ContractStatus.Cancelled, ContractStatus.Active));
            Assert.False(ContractStateMachine.CanTransition(ContractStatus.Expired, ContractStatus.Active));
        }),

        ("ContractStateMachine.EnsureTransition: wirft bei illegalem Wechsel, schweigt bei legalem/gleichem (V2-B2)", () =>
        {
            // Legaler Wechsel + Selbst-Wechsel: kein Wurf.
            ContractStateMachine.EnsureTransition(ContractStatus.Draft, ContractStatus.Active);
            ContractStateMachine.EnsureTransition(ContractStatus.Active, ContractStatus.Active);

            // Illegaler Wechsel (Gekündigt → Aktiv): muss werfen. Das ist der Sinn der Ergänzung —
            // ein Aufrufer, der nur EnsureTransition ruft, kann keinen illegalen Wechsel schreiben.
            var geworfen = false;
            try { ContractStateMachine.EnsureTransition(ContractStatus.Cancelled, ContractStatus.Active); }
            catch (InvalidContractTransitionException) { geworfen = true; }
            Assert.True(geworfen);
        }),
    };
}
