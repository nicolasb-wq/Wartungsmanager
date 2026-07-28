using Wm.Domain.Common;

namespace Wm.Domain.Identity;

// Rollen (Konzept, 6 Stück). Reihenfolge/Bestand der ersten drei bleibt UNVERÄNDERT
// (Admin/Office/Technician = administrator/buero/monteur in der Anzeige), damit die
// DB-Strings, JWT-Claims und bestehende Zeilen ohne Datenmigration gültig bleiben.
// Neu additiv: Geschaeftsfuehrer, Disponent, Kunde. Kunde ist noch ohne Rechte (Etappe B).
public enum UserRole { Admin, Office, Technician, Geschaeftsfuehrer, Disponent, Kunde }

public class AppUser : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public UserRole Role { get; set; }
    /// <summary>Rollen-Etappe B: bei Rolle Kunde die Verknüpfung zu genau EINEM Kunden-Datensatz
    /// (sonst null). Der Portal-Pfad begrenzt alle Daten des Kunden-Logins auf diese Id.
    /// Invariante per DB-CHECK (Migration 058): kunde ⟺ customer_id gesetzt.</summary>
    public Guid? CustomerId { get; set; }
    public string? PasswordHash { get; set; }   // verwaltet von ASP.NET Identity (AP 2.1)
    public bool IsActive { get; set; } = true;
    /// <summary>AP 5.3: ICS-Feed-Widerruf — hochzählen macht alte Feed-URLs ungültig (Migration 010).</summary>
    public int IcsTokenVersion { get; set; } = 1;
    /// <summary>C2 (ADR-0057): Soll-Kapazität dieses Technikers (Termine/Woche); null ⇒ es gilt
    /// der org-weite <see cref="Organization.DefaultWeeklyCapacity"/> (Migration 033, CHECK 1–200).</summary>
    public int? WeeklyCapacity { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
