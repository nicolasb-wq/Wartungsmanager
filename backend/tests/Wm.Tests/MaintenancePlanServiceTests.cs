using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Tests.Fakes;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

public static class MaintenancePlanServiceTests
{
    private static readonly DateOnly Today = new(2026, 7, 7);

    private static PlanSnapshot Plan(Guid id, int interval = 12, bool active = true,
        DateOnly? lastCompleted = null, int? preferredMonth = null)
        => new(id, interval, preferredMonth, active, lastCompleted, new DateOnly(2026, 7, 1));

    private static (MaintenancePlanService svc, FakePlanAndTaskStore store) Build(PlanSnapshot plan)
    {
        var store = new FakePlanAndTaskStore().AddPlan(plan);
        return (new MaintenancePlanService(store, store, new FixedClock(Today)), store);
    }

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Generierung: neuer Jahresplan erzeugt genau eine Aufgabe im Horizont", () =>
        {
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 12, lastCompleted: new DateOnly(2026, 3, 1)));
            int n = svc.GenerateForPlanAsync(id).GetAwaiter().GetResult();
            Assert.Equal(1, n);
            Assert.Single(store.AllTasks());
        }),

        ("Idempotenz (AP 4.3 DoD): zweiter Lauf fügt NICHTS hinzu", () =>
        {
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 6, lastCompleted: new DateOnly(2026, 4, 1)));
            int first = svc.GenerateForPlanAsync(id).GetAwaiter().GetResult();
            int second = svc.GenerateForPlanAsync(id).GetAwaiter().GetResult();
            Assert.Equal(2, first);   // Okt + Apr
            Assert.Equal(0, second);
            Assert.Equal(2, store.AllTasks().Count);
        }),

        ("Inaktiver Plan erzeugt nichts", () =>
        {
            var id = Guid.NewGuid();
            var (svc, _) = Build(Plan(id, 12, active: false, lastCompleted: new DateOnly(2026, 1, 1)));
            Assert.Equal(0, svc.GenerateForPlanAsync(id).GetAwaiter().GetResult());
        }),

        ("Unbekannter Plan ⇒ PlanNotFoundException (RLS/Existenz)", () =>
        {
            var store = new FakePlanAndTaskStore();
            var svc = new MaintenancePlanService(store, store, new FixedClock(Today));
            Assert.Throws<PlanNotFoundException>(() =>
            {
                try { svc.GenerateForPlanAsync(Guid.NewGuid()).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),

        ("Planänderung (Regel 6): unterminierte Zukunftsaufgabe wird gelöscht und neu berechnet", () =>
        {
            var id = Guid.NewGuid();
            // Alter Plan hatte Intervall 12 → eine due-Aufgabe in der Zukunft (März 2027)
            var (svc, store) = Build(Plan(id, 6, lastCompleted: new DateOnly(2026, 4, 1)));
            store.SeedTaskWithId(id, TaskStatus.Due, new DateOnly(2027, 3, 1));   // Altbestand

            var (deleted, created) = svc.RecalculateAfterPlanChangeAsync(id).GetAwaiter().GetResult();
            Assert.Equal(1, deleted);   // alte unterminierte Zukunftsaufgabe weg
            Assert.Equal(2, created);   // neuer 6-Monats-Rhythmus: Okt 2026 + Apr 2027
            Assert.True(store.AllTasks().All(t => t.DueFrom != new DateOnly(2027, 3, 1)));
        }),

        ("Planänderung: TERMINIERTE Aufgabe bleibt unangetastet (Regel 6)", () =>
        {
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 12, lastCompleted: new DateOnly(2026, 4, 1)));
            store.SeedTaskWithId(id, TaskStatus.Scheduled, new DateOnly(2026, 12, 1));   // fest verplant

            var (deleted, _) = svc.RecalculateAfterPlanChangeAsync(id).GetAwaiter().GetResult();
            Assert.Equal(0, deleted);
            Assert.True(store.AllTasks().Any(t =>
                t.DueFrom == new DateOnly(2026, 12, 1) && t.Status == TaskStatus.Scheduled));
        }),

        ("Planänderung: vergangene due-Aufgabe (überfällig) wird NICHT gelöscht", () =>
        {
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 12, lastCompleted: new DateOnly(2026, 4, 1)));
            store.SeedTaskWithId(id, TaskStatus.Due, new DateOnly(2026, 6, 1));   // überfällig, vor heute

            var (deleted, _) = svc.RecalculateAfterPlanChangeAsync(id).GetAwaiter().GetResult();
            Assert.Equal(0, deleted);   // referenceDate=heute, nur ZUKUNFT wird gelöscht
        }),

        ("Abschluss setzt last_completed_on auf heute → Folgezyklus rechnet real", () =>
        {
            // 6-Monats-Intervall gewählt, damit der Folgetermin (heute+6M = Jan 2027)
            // im 12-Monats-Horizont ab heute liegt. Bei 12M läge der nächste Termin
            // (Juli 2027) außerhalb des Horizonts UND der Juli-2026-Slot ist belegt
            // ⇒ 0 neue Aufgaben wäre dann korrekt (Arithmetik am Whiteboard verifiziert).
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 6));
            var taskId = store.SeedTaskWithId(id, TaskStatus.InProgress, new DateOnly(2026, 7, 1));

            svc.OnTaskCompletedAsync(taskId).GetAwaiter().GetResult();
            Assert.Equal(TaskStatus.Completed,
                store.AllTasks().First(t => t.DueFrom == new DateOnly(2026, 7, 1)).Status);

            // last_completed_on = heute (2026-07-07) + 6M = Jan 2027 (im Horizont)
            int n = svc.GenerateForPlanAsync(id).GetAwaiter().GetResult();
            Assert.Equal(1, n);
            Assert.True(store.AllTasks().Any(t => t.DueFrom == new DateOnly(2027, 1, 1)));
        }),

        ("Abschluss VERSCHIEBT den Anker nachweisbar (Mutationslücke geschlossen)", () =>
        {
            // preferredMonth=3 ⇒ OHNE last_completed_on wäre der nächste Termin März 2027.
            // MIT last_completed_on=heute(2026-07-07)+6M ⇒ Januar 2027. Der Test ist also
            // nur grün, wenn OnTaskCompleted last_completed_on TATSÄCHLICH gesetzt hat.
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 6, preferredMonth: 3));
            var taskId = store.SeedTaskWithId(id, TaskStatus.InProgress, new DateOnly(2026, 7, 1));

            svc.OnTaskCompletedAsync(taskId).GetAwaiter().GetResult();
            svc.GenerateForPlanAsync(id).GetAwaiter().GetResult();

            Assert.True(store.AllTasks().Any(t => t.DueFrom == new DateOnly(2027, 1, 1)),
                "Folgetermin muss aus last_completed_on (Jan 2027) stammen, nicht aus preferredMonth (März)");
            Assert.False(store.AllTasks().Any(t => t.DueFrom == new DateOnly(2027, 3, 1)),
                "März-2027-Termin würde bedeuten, dass last_completed_on NICHT gesetzt wurde");
        }),

        ("Abschluss aus ungültigem Status ⇒ InvalidTransitionException", () =>
        {
            var id = Guid.NewGuid();
            var (svc, store) = Build(Plan(id, 12));
            var taskId = store.SeedTaskWithId(id, TaskStatus.Due, new DateOnly(2026, 7, 1)); // due→completed verboten
            Assert.Throws<InvalidTransitionException>(() =>
            {
                try { svc.OnTaskCompletedAsync(taskId).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),
    };
}

public static class TaskStatusServiceTests
{
    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Erlaubter Übergang wird persistiert (due → scheduled)", () =>
        {
            var store = new FakePlanAndTaskStore();
            var taskId = store.SeedTaskWithId(Guid.NewGuid(), TaskStatus.Due, new DateOnly(2026, 7, 1));
            var svc = new TaskStatusService(store);
            svc.ChangeStatusAsync(taskId, TaskStatus.Scheduled).GetAwaiter().GetResult();
            Assert.Equal(TaskStatus.Scheduled, store.AllTasks()[0].Status);
        }),

        ("Verbotener Übergang ⇒ Exception, Status bleibt unverändert", () =>
        {
            var store = new FakePlanAndTaskStore();
            var taskId = store.SeedTaskWithId(Guid.NewGuid(), TaskStatus.Completed, new DateOnly(2026, 7, 1));
            var svc = new TaskStatusService(store);
            Assert.Throws<InvalidTransitionException>(() =>
            {
                try { svc.ChangeStatusAsync(taskId, TaskStatus.Scheduled).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
            Assert.Equal(TaskStatus.Completed, store.AllTasks()[0].Status);
        }),

        ("Unbekannte Aufgabe ⇒ TaskNotFoundException", () =>
        {
            var svc = new TaskStatusService(new FakePlanAndTaskStore());
            Assert.Throws<TaskNotFoundException>(() =>
            {
                try { svc.ChangeStatusAsync(Guid.NewGuid(), TaskStatus.Scheduled).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),
    };
}
