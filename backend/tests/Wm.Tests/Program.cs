// Wm.Tests — Testrunner ohne externe Abhängigkeiten.
// HINWEIS: Der Umsetzungsplan sieht xUnit + Testcontainers vor (AP 1.3). Diese
// Sandbox hat keinen NuGet-Zugang, daher ein minimaler eigener Runner. Die Tests
// sind als einzelne [Fact]-artige Methoden strukturiert und 1:1 nach xUnit
// portierbar (Assert-API bewusst xUnit-kompatibel benannt). Siehe NEXT.md.

using System.Reflection;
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

// Test-Suiten per REFLEXION entdecken statt manuell registrieren (Härtung, Totalprüfung).
// Vorher trug ein Mensch jede Klasse als `foreach (… XTests.All) Run(…)` ein; eine neu
// angelegte *Tests-Klasse, die niemand eintrug, lief NIE — und der Gesamtlauf blieb
// trotzdem grün (stille Nicht-Registrierung, genau die Art Lücke, die eine Prüfung
// verstecken soll). Jetzt wird jede Klasse mit `public static IEnumerable<(string, Action)> All`
// automatisch gefunden und ausgeführt; Reihenfolge stabil über den Klassennamen.
var suites = Assembly.GetExecutingAssembly().GetTypes()
    .Select(t => t.GetProperty("All", BindingFlags.Public | BindingFlags.Static))
    .Where(p => p is not null && typeof(IEnumerable<(string, Action)>).IsAssignableFrom(p!.PropertyType))
    .Select(p => p!)
    .OrderBy(p => p.DeclaringType!.Name, StringComparer.Ordinal)
    .ToList();

// Boden gegen kaputte Reflexion/leeren Lauf: der Runner darf nicht unbemerkt „0 Tests"
// als grün melden (analog der Frontend-Meta-Tests „findet überhaupt … zum Prüfen").
if (suites.Count < 30)
{
    Console.WriteLine($"::error::Test-Entdeckung fand nur {suites.Count} Suiten (erwartet ≥ 30) — Reflexion kaputt oder Suiten verschwunden.");
    Environment.Exit(1);
}

foreach (var p in suites)
{
    Console.WriteLine($"\n=== {p.DeclaringType!.Name} ===");
    var all = (IEnumerable<(string, Action)>)p.GetValue(null)!;
    foreach (var (name, test) in all) Run(name, test);
}

Console.WriteLine($"\n{passed} bestanden, {failed} fehlgeschlagen ({suites.Count} Suiten).");
if (failed > 0)
{
    Console.WriteLine("\nFehlgeschlagen:");
    failures.ForEach(f => Console.WriteLine("  - " + f));
    Environment.Exit(1);
}
