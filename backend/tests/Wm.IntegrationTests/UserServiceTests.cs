using Microsoft.AspNetCore.Identity;
using Wm.Domain.Identity;
using Wm.Infrastructure.Auth;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests;

/// <summary>
/// Letzter-Admin-Schutz (V2-B7/Z-13): ein Betrieb darf nie ohne aktiven Admin dastehen.
/// Der HTTP-Endpunkt fängt bereits die Selbst-Aussperrung ab; der transaktionale Invariant
/// in UserService.UpdateAsync deckt zusätzlich „letzten ANDEREN Admin degradieren" und den
/// Wettlauf. Diese Ebene lässt sich nur direkt am Service prüfen (der Endpunkt schirmt den
/// Einzel-Akteur-Fall mit 422 ab, bevor der Service greift).
/// </summary>
[Collection("pg")]
public sealed class UserServiceTests(PostgresFixture fx)
{
    private static readonly AuthOptions Options = new()
    {
        JwtSecret = "integrationstest-geheimnis-mit-mehr-als-32-zeichen",
    };

    /// <summary>Registriert Org + Admin und liefert einen tenant-gebundenen UserService dazu.</summary>
    private async Task<(UserService Svc, Guid AdminId)> SetupAsync()
    {
        var tenant = new TenantContext();
        var ctx = fx.CreateContext(tenant);
        var hasher = new PasswordHasher<AppUser>();
        var auth = new AuthService(ctx, tenant, new TokenService(Options), Options, hasher);
        var email = $"admin-{Guid.NewGuid():N}@test.de";
        await auth.RegisterAsync("Admin-Schutz-Test", email, "sicheres-passwort-123");
        var svc = new UserService(ctx, hasher);
        var users = await svc.ListAsync();
        return (svc, users.Single(u => u.Email == email).Id);
    }

    [Fact]
    public async Task Einziger_Admin_kann_nicht_degradiert_werden()
    {
        var (svc, adminId) = await SetupAsync();
        await Assert.ThrowsAsync<LastAdminException>(() =>
            svc.UpdateAsync(adminId, "Chef", UserRole.Office, isActive: true, weeklyCapacity: null));
    }

    [Fact]
    public async Task Einziger_Admin_kann_nicht_deaktiviert_werden()
    {
        var (svc, adminId) = await SetupAsync();
        await Assert.ThrowsAsync<LastAdminException>(() =>
            svc.UpdateAsync(adminId, "Chef", UserRole.Admin, isActive: false, weeklyCapacity: null));
    }

    [Fact]
    public async Task Mit_zweitem_Admin_ist_Degradierung_erlaubt_bis_nur_noch_einer_bleibt()
    {
        var (svc, admin1) = await SetupAsync();
        // Zweiter Admin: jetzt gibt es zwei aktive Admins.
        var admin2 = await svc.CreateAsync(
            $"admin2-{Guid.NewGuid():N}@test.de", "Zweiter Chef", UserRole.Admin,
            "sicheres-passwort-123", weeklyCapacity: null);

        // admin1 degradieren ist jetzt ERLAUBT (admin2 bleibt aktiver Admin).
        var updated = await svc.UpdateAsync(admin1, "Ex-Chef", UserRole.Office, isActive: true, weeklyCapacity: null);
        Assert.NotNull(updated);
        Assert.Equal(UserRole.Office, updated!.Role);

        // Jetzt ist admin2 der einzige aktive Admin → seine Degradierung ist gesperrt.
        await Assert.ThrowsAsync<LastAdminException>(() =>
            svc.UpdateAsync(admin2.Id, "Zweiter Chef", UserRole.Technician, isActive: true, weeklyCapacity: null));
    }
}
