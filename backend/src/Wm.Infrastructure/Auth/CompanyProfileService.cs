using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Auth;

/// <summary>D1c (ADR-0062) / D2a (ADR-0063) — Absender- und Bankangaben des Betriebs
/// (Anschrift, Kontakt, Steuer-Identität, Bankverbindung, Standard-Zahlungsziel). Strings
/// optional (leer ⇒ null); <see cref="DefaultPaymentTermDays"/> 0..365. Erscheinen im
/// Angebots-/Rechnungs-PDF.</summary>
public sealed record CompanyProfile(
    string? Street, string? PostalCode, string? City,
    string? Phone, string? Email, string? VatId, string? TaxNumber,
    string? Iban, string? Bic, string? BankName, int DefaultPaymentTermDays,
    // Mahnwesen (ADR-0070): Mahngebühr je Mahnstufe in Cent (ab 1. Mahnung fällig).
    int ReminderFeeCents);

/// <summary>
/// Liest/aktualisiert die Absenderangaben der eigenen Org (RLS-scoped). Genau ein
/// Profil je Betrieb (am organization-Datensatz), daher kein eigenes Aggregat.
/// </summary>
public sealed class CompanyProfileService(WmDbContext ctx, ITenantContext tenant)
{
    public Task<CompanyProfile?> GetAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () => await ctx.Organizations.AsNoTracking()
            .Where(o => o.Id == tenant.RequiredOrganizationId)
            .Select(o => new CompanyProfile(
                o.CompanyStreet, o.CompanyPostalCode, o.CompanyCity,
                o.CompanyPhone, o.CompanyEmail, o.VatId, o.TaxNumber,
                o.Iban, o.Bic, o.BankName, o.DefaultPaymentTermDays, o.ReminderFeeCents))
            .Cast<CompanyProfile?>()
            .SingleOrDefaultAsync(ct), ct);

    /// <summary>Leere/Whitespace-Eingaben werden zu null normalisiert (kein „ "-Müll in der DB).</summary>
    public Task<CompanyProfile?> UpdateAsync(CompanyProfile p, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var n = Normalize(p);
            var affected = await ctx.Organizations
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.CompanyStreet, n.Street)
                    .SetProperty(o => o.CompanyPostalCode, n.PostalCode)
                    .SetProperty(o => o.CompanyCity, n.City)
                    .SetProperty(o => o.CompanyPhone, n.Phone)
                    .SetProperty(o => o.CompanyEmail, n.Email)
                    .SetProperty(o => o.VatId, n.VatId)
                    .SetProperty(o => o.TaxNumber, n.TaxNumber)
                    .SetProperty(o => o.Iban, n.Iban)
                    .SetProperty(o => o.Bic, n.Bic)
                    .SetProperty(o => o.BankName, n.BankName)
                    .SetProperty(o => o.DefaultPaymentTermDays, n.DefaultPaymentTermDays)
                    .SetProperty(o => o.ReminderFeeCents, n.ReminderFeeCents), ct);
            return affected == 0 ? null : n;
        }, ct);

    private static CompanyProfile Normalize(CompanyProfile p) => new(
        Trim(p.Street), Trim(p.PostalCode), Trim(p.City),
        Trim(p.Phone), Trim(p.Email), Trim(p.VatId), Trim(p.TaxNumber),
        Trim(p.Iban), Trim(p.Bic), Trim(p.BankName),
        Math.Clamp(p.DefaultPaymentTermDays, 0, 365),
        Math.Clamp(p.ReminderFeeCents, 0, 100_000));

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
