namespace Wm.Domain.Maintenance;

/// <summary>Spiegelt db/migrations/006_checklists.sql. OrganizationId null = System-Vorlage.</summary>
public enum ChecklistItemType { Check, Measurement, Note }

public class ChecklistTemplate
{
    public Guid Id { get; set; }
    public Guid? OrganizationId { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<ChecklistItemTemplate> Items { get; set; } = [];
}

public class ChecklistItemTemplate
{
    public Guid Id { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid TemplateId { get; set; }
    public int Position { get; set; }
    public required string Label { get; set; }
    public ChecklistItemType ItemType { get; set; } = ChecklistItemType.Check;
    public string? Unit { get; set; }
}
