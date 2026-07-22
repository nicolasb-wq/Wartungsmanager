namespace Wm.Domain.Crm;

/// <summary>
/// Datenaufbewahrungs-Frist für Kundendaten (ADR-0035, Art. 5(1)(e) DSGVO).
/// Zentral, damit der Default (10 Jahre) und die Stichtags-Berechnung an EINER
/// Stelle stehen — genutzt vom Retention-Bericht (Endpoint) UND vom Wochen-Digest
/// (ADR-0041). Gefüllt aus der Konfiguration <c>Retention:CustomerYears</c>.
/// </summary>
public sealed record RetentionPolicy(int CustomerYears)
{
    /// <summary>Stichtag: soft-gelöschte Kunden mit <c>DeletedAt</c> davor sind fällig.</summary>
    public DateTimeOffset CutoffFrom(DateTimeOffset now) => now.AddYears(-CustomerYears);
}
