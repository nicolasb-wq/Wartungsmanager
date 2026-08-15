using Wm.Infrastructure.Tenancy;

namespace Wm.Api.Auth;

/// <summary>
/// B5 — DAS Bindeglied Vertrag→RLS: liest die "org"-Claim aus dem validierten
/// JWT und setzt den ITenantContext des Requests. Ab hier gilt die Kette
/// TenantContext → TenantTransactionInterceptor → set_config('app.current_org')
/// → RLS-Policies. Kein Endpoint nimmt organizationId aus Body/Query (Vertrag).
/// Ohne (gültiges) Token bleibt der Kontext leer — jeder Datenzugriff scheitert
/// dann fail-closed (B3-bewiesen), unabhängig von [Authorize]-Attributen.
/// </summary>
public sealed class TenantClaimMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, ITenantContext tenant)
    {
        var orgClaim = http.User.FindFirst("org")?.Value;
        if (orgClaim is not null && Guid.TryParse(orgClaim, out var orgId))
            tenant.OrganizationId = orgId;
        // Portal (Rolle Kunde): der "cust"-Claim bindet die restriktive Policy portal_customer_scope
        // (061) an genau diesen Kunden — DB-seitige Verstärkung der app-seitigen Portal-Begrenzung.
        // Bei allen Nicht-Kunden fehlt der Claim ⇒ CustomerId bleibt null ⇒ Policy erlaubt alles.
        var custClaim = http.User.FindFirst("cust")?.Value;
        if (custClaim is not null && Guid.TryParse(custClaim, out var custId))
            tenant.CustomerId = custId;
        await next(http);
    }
}
