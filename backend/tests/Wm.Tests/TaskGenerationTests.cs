using Wm.Domain.Maintenance;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

public static class TaskGenerationTests
{
    private static readonly Guid PlanId = Guid.NewGuid();

    private static PlanSnapshot Plan(
        int interval = 12, int? preferredMonth = null, bool active = true,
        DateOnly? lastCompleted = null, DateOnly? created = null)
        => new(PlanId, interval, preferredMonth, active, lastCompleted,
               created ?? new DateOnly(2026, 7, 1));

    private static IReadOnlyList<DueWindow> Gen(
        PlanSnapshot plan, DateOnly today, params ExistingTask[] existing)
        => TaskGeneration.ComputeMissingTasks(plan, existing, today);

    /// <summary>Wie <see cref="Gen"/>, aber mit ausdrücklichem Absage-Modus.</summary>
    private static IReadOnlyList<DueWindow> Gen(
        PlanSnapshot plan, DateOnly today, CancelledMonths cancelled, params ExistingTask[] existing)
        => TaskGeneration.ComputeMissingTasks(
            plan, existing, today, TaskGeneration.DefaultHorizonMonths, cancelled);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        // ---------- Regel 3a: Anker = last_completed_on + Intervall ----------
        ("Anker: letzter Abschluss + 12M ergibt genau einen Termin im Horizont", () =>
        {
            var r = Gen(Plan(12, lastCompleted: new DateOnly(2026, 3, 15)),
                        new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2027, 3, 1), r[0].DueFrom);
            Assert.Equal(new DateOnly(2027, 3, 31), r[0].DueUntil);
        }),

        ("Anker: Abschluss + Intervall im aktuellen Monat wird generiert (Fenster läuft noch)", () =>
        {
            var r = Gen(Plan(12, lastCompleted: new DateOnly(2025, 7, 20)),
                        new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2026, 7, 1), r[0].DueFrom);
        }),

        ("Regel 5: weit zurückliegender Abschluss erzeugt KEINE Nachholer in der Vergangenheit", () =>
        {
            // Abschluss vor 26 Monaten, Intervall 12 → Zyklen -14, -2, +10 Monate.
            // Nur der Zukunfts-Zyklus (+10 = Mai 2027) darf entstehen.
            var r = Gen(Plan(12, lastCompleted: new DateOnly(2024, 5, 10)),
                        new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2027, 5, 1), r[0].DueFrom);
            Assert.True(r.All(w => w.DueFrom >= new DateOnly(2026, 7, 1)),
                "Kein Fenster darf vor dem aktuellen Monat liegen.");
        }),

        // ---------- Regel 3b: bevorzugter Monat ----------
        ("Anker: bevorzugter Monat später im Jahr → dieses Jahr", () =>
        {
            var r = Gen(Plan(12, preferredMonth: 10), new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2026, 10, 1), r[0].DueFrom);
        }),

        ("Anker: bevorzugter Monat bereits vorbei → nächstes Jahr", () =>
        {
            var r = Gen(Plan(12, preferredMonth: 3), new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2027, 3, 1), r[0].DueFrom);
        }),

        ("Anker: bevorzugter Monat = aktueller Monat → aktueller Monat (nächstmöglich)", () =>
        {
            var r = Gen(Plan(12, preferredMonth: 7), new DateOnly(2026, 7, 31));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2026, 7, 1), r[0].DueFrom);
        }),

        ("Priorität: last_completed_on schlägt bevorzugten Monat", () =>
        {
            var r = Gen(Plan(12, preferredMonth: 10, lastCompleted: new DateOnly(2026, 1, 5)),
                        new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2027, 1, 1), r[0].DueFrom); // Jan+12, nicht Okt
        }),

        // ---------- Regel 3c: Anlagemonat + Intervall ----------
        ("Anker: ohne Abschluss/Präferenz gilt Anlagemonat + Intervall", () =>
        {
            var r = Gen(Plan(6, created: new DateOnly(2026, 7, 2)), new DateOnly(2026, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2027, 1, 1), r[0].DueFrom);
        }),

        // ---------- Regel 1+2: Horizont & Fenster ----------
        ("Horizont: Intervall 1 Monat füllt alle 12 Horizontmonate ab Anker", () =>
        {
            var r = Gen(Plan(1, lastCompleted: new DateOnly(2026, 6, 30)),
                        new DateOnly(2026, 7, 7));
            Assert.Equal(12, r.Count);
            Assert.Equal(new DateOnly(2026, 7, 1), r[0].DueFrom);
            Assert.Equal(new DateOnly(2027, 6, 1), r[^1].DueFrom);
        }),

        ("Horizont: Intervall 6 Monate ergibt 2 Termine", () =>
        {
            var r = Gen(Plan(6, lastCompleted: new DateOnly(2026, 4, 1)),
                        new DateOnly(2026, 7, 7));
            Assert.Equal(2, r.Count);
            Assert.Equal(new DateOnly(2026, 10, 1), r[0].DueFrom);
            Assert.Equal(new DateOnly(2027, 4, 1), r[1].DueFrom);
        }),

        ("Horizont: Intervall 36 Monate, Termin außerhalb → leer", () =>
        {
            var r = Gen(Plan(36, lastCompleted: new DateOnly(2025, 1, 1)),
                        new DateOnly(2026, 7, 7)); // fällig 2028-01, Horizont endet 2027-06
            Assert.Empty(r);
        }),

        ("Fenster: Februar im Schaltjahr endet am 29.", () =>
        {
            var r = Gen(Plan(12, lastCompleted: new DateOnly(2027, 2, 10)),
                        new DateOnly(2027, 7, 7));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2028, 2, 1), r[0].DueFrom);
            Assert.Equal(new DateOnly(2028, 2, 29), r[0].DueUntil); // 2028 ist Schaltjahr
        }),

        ("Fenster: Februar im Nicht-Schaltjahr endet am 28.", () =>
        {
            var r = Gen(Plan(12, lastCompleted: new DateOnly(2026, 2, 28)),
                        new DateOnly(2026, 7, 7));
            Assert.Equal(new DateOnly(2027, 2, 28), r[0].DueUntil);
        }),

        ("Jahreswechsel: Abschluss Dez + 1M → Januar Folgejahr", () =>
        {
            var r = Gen(Plan(1, lastCompleted: new DateOnly(2026, 12, 31)),
                        new DateOnly(2026, 12, 15));
            Assert.Equal(new DateOnly(2027, 1, 1), r[0].DueFrom);
        }),

        ("Monatsende: Abschluss am 31.01. + 1M landet sauber im Februar", () =>
        {
            // Klassische DateTime.AddMonths-Falle (31.01.+1M=28.02. je nach API) —
            // unsere Monatsindex-Arithmetik ist davon unabhängig.
            var r = Gen(Plan(1, lastCompleted: new DateOnly(2026, 1, 31)),
                        new DateOnly(2026, 7, 7));
            Assert.Equal(new DateOnly(2026, 7, 1), r[0].DueFrom); // vorgespult auf aktuellen Monat, Rhythmus monatlich
        }),

        // ---------- Regel 4: Idempotenz / Duplikatvermeidung ----------
        ("Idempotenz: zweiter Lauf mit bereits erzeugten Aufgaben liefert leer", () =>
        {
            var plan = Plan(6, lastCompleted: new DateOnly(2026, 4, 1));
            var today = new DateOnly(2026, 7, 7);
            var first = Gen(plan, today);
            var existing = first.Select(w => new ExistingTask(PlanId, w.DueFrom, TaskStatus.Due)).ToArray();
            var second = Gen(plan, today, existing);
            Assert.Empty(second);
        }),

        ("Bedien-Anstoß: stornierte Aufgabe blockiert den Monat NICHT (wie DB-Index)", () =>
        {
            // Heilungsweg nach einer VERSEHENTLICHEN Absage: „Aufgaben jetzt erzeugen" gibt den
            // Monat wieder frei. „Storniert" ist terminal, also ist das der einzige Rückweg.
            var plan = Plan(12, lastCompleted: new DateOnly(2026, 3, 1));
            var r = Gen(plan, new DateOnly(2026, 7, 7), CancelledMonths.Regenerate,
                        new ExistingTask(PlanId, new DateOnly(2027, 3, 1), TaskStatus.Cancelled));
            Assert.Single(r);
            Assert.Equal(new DateOnly(2027, 3, 1), r[0].DueFrom);
        }),

        ("Automatiklauf: stornierte Aufgabe wird NICHT wieder angelegt (Absage bleibt stehen)", () =>
        {
            // Der eigentliche Befund: Vorher legte der Nachtjob eine abgesagte Wartung am nächsten
            // Morgen wieder an — Absagen war damit wirkungslos, und zwar täglich neu. Der
            // Automatiklauf (Standard) respektiert die Entscheidung des Büros jetzt.
            var plan = Plan(12, lastCompleted: new DateOnly(2026, 3, 1));
            var r = Gen(plan, new DateOnly(2026, 7, 7), CancelledMonths.Respect,
                        new ExistingTask(PlanId, new DateOnly(2027, 3, 1), TaskStatus.Cancelled));
            Assert.Empty(r);
            // Und der Standard IST der Automatikmodus (kein Aufrufer darf sich versehentlich
            // die alte, überstimmende Semantik einhandeln).
            Assert.Empty(Gen(plan, new DateOnly(2026, 7, 7),
                        new ExistingTask(PlanId, new DateOnly(2027, 3, 1), TaskStatus.Cancelled)));
        }),

        ("Idempotenz: terminierte/abgeschlossene Aufgabe blockiert ihren Monat", () =>
        {
            var plan = Plan(12, lastCompleted: new DateOnly(2026, 3, 1));
            var r = Gen(plan, new DateOnly(2026, 7, 7),
                        new ExistingTask(PlanId, new DateOnly(2027, 3, 1), TaskStatus.Scheduled));
            Assert.Empty(r);
        }),

        ("Isolation: Aufgaben fremder Pläne werden ignoriert", () =>
        {
            var plan = Plan(12, lastCompleted: new DateOnly(2026, 3, 1));
            var r = Gen(plan, new DateOnly(2026, 7, 7),
                        new ExistingTask(Guid.NewGuid(), new DateOnly(2027, 3, 1), TaskStatus.Due));
            Assert.Single(r); // fremde Aufgabe blockiert nichts
        }),

        // ---------- Regel 5: Abschluss verschiebt den Zyklus aufs reale Datum ----------
        ("Realer Abschluss verschiebt Folgezyklus (2 Monate später erledigt → 2 Monate später fällig)", () =>
        {
            // Plan wäre im März fällig gewesen, wurde real erst im Mai erledigt:
            var r = Gen(Plan(12, lastCompleted: new DateOnly(2026, 5, 18)),
                        new DateOnly(2026, 7, 7));
            Assert.Equal(new DateOnly(2027, 5, 1), r[0].DueFrom);
        }),

        // ---------- Regel 6 / Sonstiges ----------
        ("Inaktiver Plan erzeugt nichts", () =>
        {
            var r = Gen(Plan(12, active: false, lastCompleted: new DateOnly(2026, 1, 1)),
                        new DateOnly(2026, 7, 7));
            Assert.Empty(r);
        }),

        ("Planänderung: Neuberechnung nach Intervalländerung liefert neuen Rhythmus", () =>
        {
            // Service löscht offene Zukunfts-Aufgaben (Regel 6) und ruft mit neuem Intervall auf:
            var geändert = Plan(6, lastCompleted: new DateOnly(2026, 4, 1)); // vorher 12
            var r = Gen(geändert, new DateOnly(2026, 7, 7));
            Assert.Equal(2, r.Count);
            Assert.Equal(new DateOnly(2026, 10, 1), r[0].DueFrom);
        }),

        ("Validierung: Intervall < 1 wird abgewiesen", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Gen(Plan(0), new DateOnly(2026, 7, 7)));
        }),

        ("Validierung: PreferredMonth 13 wird abgewiesen", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Gen(Plan(12, preferredMonth: 13), new DateOnly(2026, 7, 7)));
        }),

        ("Review-Befund 1: PreferredMonth 99 wird AUCH mit gesetztem LastCompletedOn abgewiesen", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Gen(Plan(12, preferredMonth: 99, lastCompleted: new DateOnly(2026, 3, 1)),
                    new DateOnly(2026, 7, 7)));
        }),

        ("Fenster sind konsistent: DueFrom ist Monatserster, DueUntil Monatsletzter", () =>
        {
            var r = Gen(Plan(1, lastCompleted: new DateOnly(2026, 6, 1)),
                        new DateOnly(2026, 7, 7));
            Assert.True(r.All(w => w.DueFrom.Day == 1), "DueFrom muss Monatserster sein.");
            Assert.True(r.All(w => w.DueUntil.AddDays(1).Day == 1), "DueUntil muss Monatsletzter sein.");
        }),
    };
}
