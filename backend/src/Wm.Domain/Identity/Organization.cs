namespace Wm.Domain.Identity;

/// <summary>Der Mandant (Handwerksbetrieb). Spiegelt db/migrations/001_core_schema.sql.</summary>
public class Organization
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Email { get; set; }
    public DateOnly? TrialEndsOn { get; set; }
    public string Plan { get; set; } = "trial";
    /// <summary>Phase 6: externe Mails gehen an die Betriebsadresse statt an Kunden (Standard AN).</summary>
    public bool ExternalMailTestMode { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}
