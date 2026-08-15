namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 4.2 — Das fachliche Herzstück: "Gegeben Plan + existierende Aufgaben + Horizont
/// ⇒ welche Aufgaben fehlen?" Pure Funktion, keine DB-, Zeit- oder I/O-Abhängigkeit
/// (Zeit kommt als Parameter <c>today</c> rein — dadurch vollständig testbar).
///
/// Regeln (Spezifikation aus dem Umsetzungsplan):
///  1. Horizont: rollierend 12 Monate ab heute (inkl. aktuellem Monat).
///  2. Fälligkeitsfenster = Kalendermonat.
///  3. Anker: last_completed_on + Intervall, falls vorhanden;
///     sonst bevorzugter Monat, nächstmöglich (>= aktueller Monat);
///     sonst Anlagemonat + Intervall.
///  4. Idempotenz: höchstens EINE nicht-stornierte Aufgabe pro Plan und Fälligkeitsmonat.
///     (Zweites Netz: Unique-Index ux_task_plan_duefrom_open in der DB.)
///  5. Keine automatischen Nachholer: Zyklusmonate VOR dem aktuellen Monat werden
///     übersprungen — Nachholen ist eine Büro-Entscheidung, keine Automatik.
///     Konsequenz für Bestandsimporte: liegt last_completed_on weit zurück, erscheint
///     der nächste Termin erst im nächsten regulären Zyklus; das Büro kann den Anker
///     (last_completed_on) beim Import bewusst setzen.
///  6. Planänderung: diese Funktion ist zustandslos — der aufrufende Service löscht
///     offene, unterminierte Zukunfts-Aufgaben und ruft neu auf (AP 4.3).
/// </summary>
/// <summary>
/// Wie die Erzeugung mit Monaten umgeht, deren Aufgabe ABGESAGT wurde.
///
/// Die Absage ist eine bewusste Entscheidung des Büros („diese Wartung findet nicht statt").
/// Ein automatischer Lauf darf sie nicht jede Nacht überstimmen — sonst ist Absagen wirkungslos
/// und die Aufgabe steht am nächsten Morgen wieder da. Eine VERSEHENTLICHE Absage muss aber
/// heilbar bleiben: <see cref="TaskStatus.Cancelled"/> ist terminal (kein Zurück), also ist die
/// erneute Erzeugung der einzige Weg. Deshalb zwei Modi statt einer festen Regel.
/// </summary>
public enum CancelledMonths
{
    /// <summary>Absage RESPEKTIEREN: der Monat gilt als belegt, es entsteht keine neue Aufgabe.
    /// Für alles Automatische (Nachtlauf, Neuberechnung nach Planänderung).</summary>
    Respect,

    /// <summary>Monat wieder FREIGEBEN: eine abgesagte Aufgabe blockiert ihn nicht. Nur für den
    /// ausdrücklichen Bedien-Anstoß („Aufgaben jetzt erzeugen") — die Wiederherstellung nach einer
    /// versehentlichen Absage. Spiegelt den partiellen Unique-Index der DB.</summary>
    Regenerate,
}

public static class TaskGeneration
{
    public const int DefaultHorizonMonths = 12;

    public static IReadOnlyList<DueWindow> ComputeMissingTasks(
        PlanSnapshot plan,
        IReadOnlyCollection<ExistingTask> existingTasks,
        DateOnly today,
        int horizonMonths = DefaultHorizonMonths,
        CancelledMonths cancelled = CancelledMonths.Respect)
    {
        if (plan is null) throw new ArgumentNullException(nameof(plan));
        if (existingTasks is null) throw new ArgumentNullException(nameof(existingTasks));
        if (plan.IntervalMonths < 1) throw new ArgumentOutOfRangeException(
            nameof(plan), "IntervalMonths muss >= 1 sein.");
        if (plan.PreferredMonth is < 1 or > 12) throw new ArgumentOutOfRangeException(
            nameof(plan), "PreferredMonth muss 1–12 sein.");   // Review-Befund 1:
            // Validierung ZENTRAL, nicht nur im 3b-Zweig — sonst rutscht ein
            // ungültiger Wert bei gesetztem LastCompletedOn durch.
        if (horizonMonths < 1) throw new ArgumentOutOfRangeException(nameof(horizonMonths));

        if (!plan.IsActive) return Array.Empty<DueWindow>();

        // Monatsarithmetik als fortlaufender Index (Jahr*12 + Monat0) —
        // damit sind Monatsende-, Schaltjahr- und Jahreswechsel-Fälle trivial korrekt,
        // weil Tage in der Zykluslogik gar nicht vorkommen.
        int currentMonthIndex = MonthIndex(today.Year, today.Month);
        int horizonEndIndex = currentMonthIndex + horizonMonths - 1;

        int anchorIndex = ComputeAnchorIndex(plan, currentMonthIndex);

        // Regel 5: Zyklusmonate vor dem aktuellen Monat überspringen (kein Nachholer-Spam).
        // Vorspulen in ganzen Intervallschritten, damit der Rhythmus erhalten bleibt.
        if (anchorIndex < currentMonthIndex)
        {
            int missedCycles = CeilDiv(currentMonthIndex - anchorIndex, plan.IntervalMonths);
            anchorIndex += missedCycles * plan.IntervalMonths;
        }

        // Regel 4: bereits belegte Monate sammeln. Abgesagte Aufgaben zählen je nach Modus mit:
        //  * Respect (automatisch)  — ja: die Absage des Büros bleibt stehen. Ohne das legte der
        //    Nachtjob eine abgesagte Wartung am nächsten Morgen wieder an; Absagen war wirkungslos.
        //  * Regenerate (Bedienung) — nein: der Monat ist wieder frei, damit eine versehentliche
        //    Absage per „Aufgaben jetzt erzeugen" heilbar ist. Entspricht dem partiellen
        //    Unique-Index der DB, der stornierte Zeilen ebenfalls nicht sperrt.
        var occupied = new HashSet<int>();
        foreach (var t in existingTasks)
        {
            if (t.PlanId != plan.PlanId) continue;
            if (t.Status == TaskStatus.Cancelled && cancelled == CancelledMonths.Regenerate) continue;
            occupied.Add(MonthIndex(t.DueFrom.Year, t.DueFrom.Month));
        }

        var result = new List<DueWindow>();
        for (int m = anchorIndex; m <= horizonEndIndex; m += plan.IntervalMonths)
        {
            if (occupied.Contains(m)) continue;
            var (year, month) = FromMonthIndex(m);
            result.Add(DueWindow.ForMonth(year, month));
        }
        return result;
    }

    /// <summary>Regel 3: Anker-Monat bestimmen (als Monatsindex).</summary>
    private static int ComputeAnchorIndex(PlanSnapshot plan, int currentMonthIndex)
    {
        // 3a: realer letzter Abschluss + Intervall
        if (plan.LastCompletedOn is { } completed)
            return MonthIndex(completed.Year, completed.Month) + plan.IntervalMonths;

        // 3b: bevorzugter Monat, nächstmöglich (>= aktueller Monat; der laufende
        //     Monat zählt als "nächstmöglich", weil sein Fenster bis Monatsende läuft)
        if (plan.PreferredMonth is { } pref)
        {
            int candidate = (currentMonthIndex / 12) * 12 + (pref - 1);
            if (candidate < currentMonthIndex) candidate += 12;
            return candidate;
        }

        // 3c: Anlagemonat + Intervall
        return MonthIndex(plan.CreatedOn.Year, plan.CreatedOn.Month) + plan.IntervalMonths;
    }

    private static int MonthIndex(int year, int month) => year * 12 + (month - 1);

    private static (int Year, int Month) FromMonthIndex(int index)
        => (index / 12, index % 12 + 1);

    private static int CeilDiv(int a, int b) => (a + b - 1) / b;
}
