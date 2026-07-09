using Wm.Domain.Common;

namespace Wm.Domain.Crm;

public class Property : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid CustomerId { get; set; }
    public required string Label { get; set; }
    public string? Street { get; set; }
    public string? PostalCode { get; set; }
    public string? City { get; set; }
    public string? AccessNotes { get; set; }
    public double? Lat { get; set; }   // Geocoding: bewusst später (YAGNI, AP 3.2)
    public double? Lon { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<Room> Rooms { get; set; } = [];
}

public class Room : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid PropertyId { get; set; }
    public required string Name { get; set; }
}
