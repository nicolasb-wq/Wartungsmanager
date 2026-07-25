using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Auth;

/// <summary>A3 (ADR-0068) — Rechtstexte des Betriebs: Impressum, Datenschutzerklärung, AGB.
/// Frei bearbeitbare Langtexte, optional (leer ⇒ null). Impressum + Datenschutz zeigt auch
/// die login-lose Kunden-Portalseite an.</summary>
public sealed record LegalTexts(string? Impressum, string? Datenschutz, string? Agb);

/// <summary>
/// Liest/aktualisiert die Rechtstexte der eigenen Org (RLS-scoped). Genau ein Satz je
/// Betrieb (am organization-Datensatz), analog zum <see cref="CompanyProfileService"/>.
/// </summary>
public sealed class LegalTextsService(WmDbContext ctx, ITenantContext tenant)
{
    public Task<LegalTexts?> GetAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () => await ctx.Organizations.AsNoTracking()
            .Where(o => o.Id == tenant.RequiredOrganizationId)
            .Select(o => new LegalTexts(o.LegalImpressum, o.LegalDatenschutz, o.LegalAgb))
            .Cast<LegalTexts?>()
            .SingleOrDefaultAsync(ct), ct);

    /// <summary>Leere/Whitespace-Eingaben werden zu null normalisiert.</summary>
    public Task<LegalTexts?> UpdateAsync(LegalTexts t, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var n = Normalize(t);
            var affected = await ctx.Organizations
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.LegalImpressum, n.Impressum)
                    .SetProperty(o => o.LegalDatenschutz, n.Datenschutz)
                    .SetProperty(o => o.LegalAgb, n.Agb), ct);
            return affected == 0 ? null : n;
        }, ct);

    private static LegalTexts Normalize(LegalTexts t) =>
        new(Trim(t.Impressum), Trim(t.Datenschutz), Trim(t.Agb));

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
