using Wm.Api.Common;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Users;

public sealed record CompanyProfileDto(
    string? Street, string? PostalCode, string? City,
    string? Phone, string? Email, string? VatId, string? TaxNumber,
    string? Iban, string? Bic, string? BankName, int DefaultPaymentTermDays,
    int ReminderFeeCents);

/// <summary>
/// D1c (ADR-0062) — Absenderangaben des Betriebs (admin-only). Anschrift, Kontakt und
/// Steuer-Identität; erscheinen im Angebots-PDF. Alle Felder optional.
/// </summary>
public static class CompanyEndpoints
{
    private const int MaxLen = 200;

    public static void MapCompanyEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/org/company").RequireAuthorization("admin");

        api.MapGet("/", async (CompanyProfileService svc, CancellationToken ct) =>
        {
            var p = await svc.GetAsync(ct);
            return p is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.")
                : Results.Ok(ToDto(p));
        });

        api.MapPut("/", async (
            CompanyProfileDto req, CompanyProfileService svc, AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            var v = new Validator();
            foreach (var (field, value) in new[]
            {
                ("street", req.Street), ("postalCode", req.PostalCode), ("city", req.City),
                ("phone", req.Phone), ("email", req.Email), ("vatId", req.VatId), ("taxNumber", req.TaxNumber),
                ("iban", req.Iban), ("bic", req.Bic), ("bankName", req.BankName),
            })
                v.Check(value is null || value.Length <= MaxLen, field, $"Höchstens {MaxLen} Zeichen.");
            // Wenn eine E-Mail angegeben ist, muss sie wenigstens ein „@" mit Text drumherum haben.
            v.Check(string.IsNullOrWhiteSpace(req.Email) || LooksLikeEmail(req.Email!),
                "email", "Bitte eine gültige E-Mail-Adresse angeben.");
            v.Check(req.DefaultPaymentTermDays is >= 0 and <= 365,
                "defaultPaymentTermDays", "Das Zahlungsziel muss zwischen 0 und 365 Tagen liegen.");
            v.Check(req.ReminderFeeCents is >= 0 and <= 100_000,
                "reminderFeeCents", "Die Mahngebühr muss zwischen 0 und 1000 € liegen.");
            if (v.ToResult() is { } problem) return problem;

            var updated = await svc.UpdateAsync(new CompanyProfile(
                req.Street, req.PostalCode, req.City, req.Phone, req.Email, req.VatId, req.TaxNumber,
                req.Iban, req.Bic, req.BankName, req.DefaultPaymentTermDays, req.ReminderFeeCents), ct);
            if (updated is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.");

            await audit.AppendAsync(http.ActorUserId(), "org.company_changed", "organization",
                http.User.FindFirst("org")?.Value ?? "", "Betriebsangaben (Absender) geändert.", ct);
            return Results.Ok(ToDto(updated));
        });
    }

    private static bool LooksLikeEmail(string s)
    {
        var at = s.IndexOf('@');
        return at > 0 && at < s.Length - 1 && !s.Contains(' ');
    }

    private static CompanyProfileDto ToDto(CompanyProfile p) => new(
        p.Street, p.PostalCode, p.City, p.Phone, p.Email, p.VatId, p.TaxNumber,
        p.Iban, p.Bic, p.BankName, p.DefaultPaymentTermDays, p.ReminderFeeCents);
}
