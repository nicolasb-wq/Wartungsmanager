namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 5.2 Schritt 2: Batch-Terminierung mit Teilfehler-Report.
/// Regeln:
///  * Teilfehler brechen NIE den Batch ab — jede Position bekommt ihr Ergebnis
///  * Statusprüfung über die Zustandsmaschine (nur due/postponed/scheduled → scheduled)
///  * Konfliktprüfung gegen Bestand UND gegen bereits erfolgreiche Positionen
///    DESSELBEN Batches (sonst terminiert ein Batch zwei Aufgaben auf denselben Slot!)
///  * Konflikte blockieren, außer der Nutzer hat bewusst Override gewählt (UI-Warnung)
/// Pure Funktion — der Controller lädt Zustände/Slots und persistiert die Erfolge
/// in EINER Transaktion (AP 5.2: "in einer Transaktion, Teilfehler-Report zurück").
/// </summary>
public static class BulkScheduler
{
    public sealed record Request(Guid TaskId, Guid TechnicianId,
        DateTimeOffset Start, DateTimeOffset End);

    public sealed record ItemOutcome(
        Guid TaskId, bool Success, string? Error,
        IReadOnlyList<ScheduleConflicts.Conflict> Conflicts);

    public sealed record Report(IReadOnlyList<ItemOutcome> Items)
    {
        public int SucceededCount => Items.Count(i => i.Success);
        public int FailedCount => Items.Count(i => !i.Success);
    }

    public static Report Apply(
        IReadOnlyList<Request> requests,
        IReadOnlyDictionary<Guid, TaskStatus> currentStatusByTask,
        IReadOnlyCollection<ScheduleConflicts.Slot> existingSlots,
        bool overrideConflicts = false)
    {
        var outcomes = new List<ItemOutcome>(requests.Count);
        // Bestand + im Batch bereits vergebene Slots (Intra-Batch-Konflikte!)
        var effectiveSlots = new List<ScheduleConflicts.Slot>(existingSlots);
        var seenTaskIds = new HashSet<Guid>();   // Review-Befund: doppelte TaskIds
        // im Batch würden die Umterminierungs-Ausnahme der Konfliktprüfung
        // unterlaufen (gleiche Task kollidiert nie mit sich selbst) und still
        // last-wins terminieren — daher explizit als Teilfehler abweisen.

        foreach (var r in requests)
        {
            if (!seenTaskIds.Add(r.TaskId))
            {
                outcomes.Add(Fail(r, "Aufgabe ist doppelt im Batch enthalten."));
                continue;
            }
            if (r.End <= r.Start)
            {
                outcomes.Add(Fail(r, "Terminende muss nach dem Beginn liegen."));
                continue;
            }
            if (!currentStatusByTask.TryGetValue(r.TaskId, out var status))
            {
                outcomes.Add(Fail(r, "Aufgabe nicht gefunden."));
                continue;
            }
            // Umterminierung: eine bereits terminierte Aufgabe bleibt 'scheduled' —
            // das ist ein Attribut-Update (Slot/Techniker), KEIN Statusübergang.
            // Die Zustandsmaschine kennt bewusst keine Selbstübergänge; ohne diese
            // Ausnahme schlüge jede Umterminierung fehl (Review-Befund, live per
            // Repro bewiesen: 'Scheduled → Scheduled ist nicht erlaubt').
            bool isReschedule = status == TaskStatus.Scheduled;
            if (!isReschedule && !TaskStateMachine.CanTransition(status, TaskStatus.Scheduled))
            {
                outcomes.Add(Fail(r,
                    $"Statusübergang {status} → Scheduled ist nicht erlaubt."));
                continue;
            }

            var slot = new ScheduleConflicts.Slot(r.TaskId, r.TechnicianId, r.Start, r.End);
            var conflicts = ScheduleConflicts.FindConflicts(slot, effectiveSlots);
            if (conflicts.Count > 0 && !overrideConflicts)
            {
                outcomes.Add(new ItemOutcome(r.TaskId, false,
                    "Terminkonflikt beim Techniker.", conflicts));
                continue;
            }

            effectiveSlots.Add(slot);   // Erfolg belegt den Slot für Folge-Positionen
            outcomes.Add(new ItemOutcome(r.TaskId, true, null, conflicts));
        }
        return new Report(outcomes);

        static ItemOutcome Fail(Request r, string error) => new(r.TaskId, false, error, []);
    }
}
