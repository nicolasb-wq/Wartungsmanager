using Wm.Domain.Common;

namespace Wm.Domain.Identity;

/// <summary>
/// CC-1 — Fachliche Zustände eines Mappings nach DEC-590 / WM-IDMAP §17.
/// Für die REL-020-Projektion zählt ausschliesslich <see cref="Active"/>.
/// </summary>
public enum PersonMappingStatus
{
    /// <summary>Vorgeschlagen — noch nicht belastbar. Erlaubt neben einem aktiven Stand.</summary>
    Proposed,
    /// <summary>Geprüft, aber noch nicht in Kraft.</summary>
    Validated,
    /// <summary>In Kraft. HÖCHSTENS EINER je Konto (physisch erzwungen, Migration 067).</summary>
    Active,
    /// <summary>Strittig — keine Projektion bis zur Klärung (WM-IDMAP §23 Fall 10).</summary>
    Disputed,
    /// <summary>Ruhend, z. B. bei deaktiviertem Konto. Das Mapping besteht fort.</summary>
    Dormant,
    /// <summary>Durch einen neueren Stand abgelöst (Korrektur).</summary>
    Superseded,
    /// <summary>Beendet.</summary>
    Ended,
    /// <summary>Als Fehlzuordnung erkannt — der Stand bleibt als Historie erhalten.</summary>
    Misassigned,
    /// <summary>Im Rahmen einer Personenzusammenführung abgelöst (nur Ebene 1).</summary>
    Merged,
    /// <summary>Durch eine Trennung abgelöst.</summary>
    Split,
}

/// <summary>
/// Identitätskonfidenz ist EIGENSCHAFT des Mappings, keine Schwelle im Code (A1 §4):
/// ein Mapping mit niedriger Konfidenz ist ein Mapping mit Vermerk, kein automatisch
/// abgelehntes. Der Code trifft daran also KEINE Entscheidung.
/// </summary>
public enum MappingConfidence { Low, Medium, High, Unspecified }

/// <summary>
/// Belastbarkeitsart der Zuordnung (WM-IDMAP §16). Bewusst OHNE E-Mail, Telefon,
/// Name und Ähnlichkeit: heuristisches Matching ist verboten (DEC-590), also kann es
/// hier auch nicht dokumentiert werden.
/// </summary>
public enum MappingEvidenceKind
{
    /// <summary>Manuelle Bestätigung — muss nachvollziehbar sein.</summary>
    ManualConfirmation,
    /// <summary>Administrative Validierung — dokumentationspflichtig.</summary>
    AdminValidation,
    /// <summary>Verifizierte Nutzerbestätigung — starkes Element, rückabwickelbar.</summary>
    VerifiedUserConfirmation,
    /// <summary>Belastbare Importquelle.</summary>
    ImportSource,
}

/// <summary>
/// CC-1: Zuordnung eines lokalen <see cref="AppUser"/>-Kontos (OBJ-030) zu einer
/// kanonischen Venture-OS-Person (OBJ-010).
///
/// WAS DAS NICHT IST — und der Grund, warum das hier so ausdrücklich steht:
///  * KEINE Person. <see cref="AppUser"/> bleibt die technische Identität und wird
///    NICHT zu OBJ-010 umgedeutet (DEC-540).
///  * KEINE Personendatenbank. Gespeichert wird eine OPAKE Referenz
///    (<see cref="CanonicalPersonRef"/>) und die Herkunft — KEINE Profildaten. Es darf
///    im Produkt keine zweite Personenwahrheit entstehen (DEC-590).
///  * KEINE Berechtigung. Ein Mapping erzeugt weder ROLE noch REL noch Scope noch
///    Policy noch Assignment noch Organisationsmitgliedschaft (DEC-590, RI-2). Kein
///    Autorisierungspfad im Produkt liest diesen Typ.
///  * KEIN Automatismus. Es wird NIE über Name, E-Mail, Telefon oder Ähnlichkeit
///    gemappt. Unklare Fälle bleiben ungemappt, und das ist ein GÜLTIGER Zustand.
///
/// ZWEI-EBENEN-PROVENIENZ (DEC-590): Ebene 2 (Quellsystem, Kontoreferenz,
/// Beobachtungszeitpunkt) ist unveränderlich; Ebene 1 (die Personauflösung) ist
/// korrigierbar — aber NIE durch Überschreiben. Eine Korrektur schliesst den alten
/// Stand ab und legt einen neuen mit <see cref="SupersedesId"/> an. Der Trigger aus
/// Migration 067 setzt das physisch durch.
/// </summary>
public class PersonMapping : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }

    // ---- Ebene 2: lokale Herkunft, unveränderlich ----
    /// <summary>Immer „wartungsmanager" — eine zweite Mappingquelle ist ausgeschlossen
    /// (CC-1-Verbotsliste). Der DB-CHECK hält das fest.</summary>
    public string SourceSystem { get; set; } = "wartungsmanager";
    /// <summary>R3 (DEC-610): genau EINE lokale Quellentität je Mappingdatensatz.</summary>
    public Guid AppUserId { get; set; }
    /// <summary>WANN dieser Stand festgestellt wurde — nicht der fachliche Beginn.
    /// Für Altbestand ist der fachliche Beginn unbekannt und wird NICHT erfunden.</summary>
    public DateTimeOffset ObservedAt { get; set; }

    // ---- Ebene 1: kanonische Personauflösung, korrigierbar ----
    /// <summary>Opake Referenz auf OBJ-010 — kein Fremdschlüssel, keine Profildaten.</summary>
    public required string CanonicalPersonRef { get; set; }
    public PersonMappingStatus Status { get; set; }
    public MappingConfidence Confidence { get; set; } = MappingConfidence.Unspecified;
    public MappingEvidenceKind EvidenceKind { get; set; }

    // ---- Zeitliche Gültigkeit ----
    public DateTimeOffset ValidFrom { get; set; }
    /// <summary>null = laufender Stand.</summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>Ab wann die Person belastbar aufgelöst ist. Eine spätere Validierung
    /// bedeutet NICHT, dass die Person früher schon bekannt war (WM-IDMAP §19).</summary>
    public DateTimeOffset? ValidatedAt { get; set; }

    /// <summary>Ablösebezug: der Stand, den dieser ersetzt. Macht die Korrekturkette
    /// lesbar, ohne einen alten Stand zu verändern.</summary>
    public Guid? SupersedesId { get; set; }
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }

    /// <summary>Nur ein aktiver Stand darf für eine Projektion genutzt werden (WM-IDMAP §17).</summary>
    public bool IsCurrent => Status == PersonMappingStatus.Active && ValidTo is null;
}
