using Wm.Api.Common;
using Wm.Domain.Crm;

namespace Wm.Api.Crm;

/// <summary>Vertrag §2 CustomerDto — Antwortform (nie die Entity serialisieren).</summary>
public sealed record CustomerDto(
    Guid Id, string DisplayName, string? Email, string? Phone,
    string? Street, string? PostalCode, string? City, bool EmailConsent, string? Notes)
{
    public static CustomerDto From(Customer c) => new(
        c.Id, c.DisplayName, c.Email, c.Phone, c.Street, c.PostalCode, c.City, c.EmailConsent, c.Notes);
}

/// <summary>
/// Vertrag §2 CustomerInput. Felder bewusst nullable, damit fehlende JSON-Werte
/// nicht als Deserialisierungsfehler (400) durchschlagen — die Validierung
/// liefert ein sauberes 422. Leere Strings werden zu null normalisiert (≡ Mock).
/// </summary>
public sealed record CustomerInput(
    string? DisplayName, string? Email, string? Phone, string? Street,
    string? PostalCode, string? City, bool EmailConsent, string? Notes)
{
    public IResult? Validate() => new Validator()
        .Require("displayName", DisplayName, "Der Kundenname darf nicht leer sein.")
        .Email("email", Email)
        .PostalCode("postalCode", PostalCode)
        .ToResult();

    /// <summary>Baut die Entity (Validierung vorausgesetzt). OrganizationId setzt der Interceptor.</summary>
    public Customer ToEntity() => new()
    {
        DisplayName = DisplayName!.Trim(),
        Email = Norm(Email),
        Phone = Norm(Phone),
        Street = Norm(Street),
        PostalCode = Norm(PostalCode),
        City = Norm(City),
        EmailConsent = EmailConsent,
        Notes = Norm(Notes),
    };

    private static string? Norm(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
