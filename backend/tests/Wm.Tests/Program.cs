// Wm.Tests — Testrunner ohne externe Abhängigkeiten.
// HINWEIS: Der Umsetzungsplan sieht xUnit + Testcontainers vor (AP 1.3). Diese
// Sandbox hat keinen NuGet-Zugang, daher ein minimaler eigener Runner. Die Tests
// sind als einzelne [Fact]-artige Methoden strukturiert und 1:1 nach xUnit
// portierbar (Assert-API bewusst xUnit-kompatibel benannt). Siehe NEXT.md.

using Wm.Tests;

if (args.Length > 0 && args[0] == "demo")
{
    DemoDocument.Write(args.Length > 1 ? args[1] : "/tmp/protokoll-demo.html");
    return;
}

int passed = 0, failed = 0;
var failures = new List<string>();

void Run(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"  PASS  {name}");
    }
    catch (Exception ex)
    {
        failed++;
        failures.Add($"{name}: {ex.Message}");
        Console.WriteLine($"  FAIL  {name}\n        {ex.Message}");
    }
}

Console.WriteLine("=== TaskGeneration (AP 4.2) ===");
foreach (var (name, test) in TaskGenerationTests.All) Run(name, test);

Console.WriteLine("\n=== TaskStateMachine (AP 5.1) ===");
foreach (var (name, test) in TaskStateMachineTests.All) Run(name, test);

Console.WriteLine("\n=== CSV-Import (AP 3.4) ===");
foreach (var (name, test) in CsvImportTests.All) Run(name, test);

Console.WriteLine("\n=== Erinnerungs-Engine (AP 6.2) ===");
foreach (var (name, test) in ReminderTests.All) Run(name, test);

Console.WriteLine("\n=== ICS-Feed (AP 5.3) ===");
foreach (var (name, test) in IcsTests.All) Run(name, test);

Console.WriteLine("\n=== Protokoll-Hash & Messwert-Parser (AP 7.2/7.3) ===");
foreach (var (name, test) in ProtocolHashTests.All) Run(name, test);

Console.WriteLine("\n=== Terminkonflikte (AP 5.3) ===");
foreach (var (name, test) in ScheduleConflictTests.All) Run(name, test);

Console.WriteLine("\n=== Bulk-Terminierung (AP 5.2) ===");
foreach (var (name, test) in BulkSchedulerTests.All) Run(name, test);

Console.WriteLine("\n=== Wochen-Digest (AP 6.2) ===");
foreach (var (name, test) in WeeklyDigestTests.All) Run(name, test);

Console.WriteLine("\n=== Wochen-Digest-Service (AP 6.2 Nr. 6) ===");
foreach (var (name, test) in WeeklyDigestServiceTests.All) Run(name, test);

Console.WriteLine("\n=== CSV-Export (AP 10.1) ===");
foreach (var (name, test) in CsvExportTests.All) Run(name, test);
foreach (var (name, test) in InvoiceCsvExportTests.All) Run(name, test);

Console.WriteLine("\n=== Protokoll-HTML (AP 8.1) ===");
foreach (var (name, test) in ProtocolHtmlTests.All) Run(name, test);

Console.WriteLine("\n=== MaintenancePlanService (AP 4.1-4.3) ===");
foreach (var (name, test) in MaintenancePlanServiceTests.All) Run(name, test);

Console.WriteLine("\n=== TaskStatusService (AP 5.1) ===");
foreach (var (name, test) in TaskStatusServiceTests.All) Run(name, test);

Console.WriteLine("\n=== Reminder-Services (AP 6.2) ===");
foreach (var (name, test) in ReminderServiceTests.All) Run(name, test);

Console.WriteLine("\n=== Protokoll-Abschluss (AP 7.3) ===");
foreach (var (name, test) in ProtocolCompletionTests.All) Run(name, test);

Console.WriteLine("\n=== Bulk-Scheduling-Service (AP 5.2) ===");
foreach (var (name, test) in BulkSchedulingServiceTests.All) Run(name, test);

Console.WriteLine("\n=== Bulk-Assign-Service (B6 §5, Mock-Parität) ===");
foreach (var (name, test) in BulkAssignServiceTests.All) Run(name, test);

Console.WriteLine("\n=== Defect-Zustandsmaschine (AP 7.4) ===");
foreach (var (name, test) in DefectStateMachineTests.All) Run(name, test);

Console.WriteLine("\n=== Defect-Service / Verkaufschancen (AP 7.4) ===");
foreach (var (name, test) in DefectServiceTests.All) Run(name, test);

Console.WriteLine("\n=== ICS-Feed-Service (AP 5.3) ===");
foreach (var (name, test) in IcsFeedServiceTests.All) Run(name, test);

Console.WriteLine("\n=== Login-loses Verschieben (ADR-0049) ===");
foreach (var (name, test) in RescheduleTests.All) Run(name, test);
foreach (var (name, test) in RescheduleWiderrufTests.All) Run(name, test);

Console.WriteLine("\n=== Techniker-Auslastung (ADR-0051 ④a) ===");
foreach (var (name, test) in TechnicianWorkloadTests.All) Run(name, test);

Console.WriteLine("\n=== Zeitzonen-Tagesgrenze (Tiefenprüfung) ===");
foreach (var (name, test) in ZeitzonenGrenzeTests.All) Run(name, test);

Console.WriteLine("\n=== Angebote (ADR-0060 D1) ===");
foreach (var (name, test) in QuoteTests.All) Run(name, test);
foreach (var (name, test) in QuoteHtmlTests.All) Run(name, test);
foreach (var (name, test) in InvoiceTests.All) Run(name, test);
foreach (var (name, test) in ServiceContractTests.All) Run(name, test);
foreach (var (name, test) in InvoiceHtmlTests.All) Run(name, test);
foreach (var (name, test) in ContractHtmlTests.All) Run(name, test);

Console.WriteLine($"\n{passed} bestanden, {failed} fehlgeschlagen.");
if (failed > 0)
{
    Console.WriteLine("\nFehlgeschlagen:");
    failures.ForEach(f => Console.WriteLine("  - " + f));
    Environment.Exit(1);
}
