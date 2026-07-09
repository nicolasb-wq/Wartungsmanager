using Wm.Domain.Common;

namespace Wm.Domain.Identity;

public enum UserRole { Admin, Office, Technician }

public class AppUser : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public UserRole Role { get; set; }
    public string? PasswordHash { get; set; }   // verwaltet von ASP.NET Identity (AP 2.1)
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}
