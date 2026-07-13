using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Wm.Domain.Identity;
using Wm.Infrastructure.Auth;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests;

/// <summary>
/// B5 — AuthService gegen echtes PostgreSQL: Registrierung (Org + Admin in
/// einer Transaktion), Login über die login_email_lookup-Policy, Refresh-
/// Rotation inkl. Diebstahl-Erkennung (ADR-0007), Logout. Jeder Test baut
/// seinen Service frisch (eigener TenantContext, wie ein Request-Scope).
/// </summary>
[Collection("pg")]
public sealed class AuthServiceTests(PostgresFixture fx)
{
    private static readonly AuthOptions Options = new()
    {
        JwtSecret = "integrationstest-geheimnis-mit-mehr-als-32-zeichen",
    };

    private (AuthService Service, TenantContext Tenant) CreateService()
    {
        var tenant = new TenantContext();
        var ctx = fx.CreateContext(tenant);   // lebt so lange wie der Service (Test-Scope)
        return (new AuthService(ctx, tenant, new TokenService(Options), Options,
            new PasswordHasher<AppUser>()), tenant);
    }

    [Fact]
    public async Task Register_legt_Org_und_Admin_atomar_an_und_liefert_Tokens()
    {
        var (auth, tenant) = CreateService();
        var email = $"reg-{Guid.NewGuid():N}@test.de";

        var result = await auth.RegisterAsync("Heizung Huber GmbH", email, "sicheres-passwort-123");

        var orgId = tenant.OrganizationId!.Value;
        Assert.Equal("Heizung Huber GmbH", await fx.RawScalar(
            "SELECT name FROM organization WHERE id = @id", ("id", orgId)));
        Assert.Equal("admin", await fx.RawScalar(
            "SELECT role FROM app_user WHERE email = @e", ("e", email)));

        // Passwort niemals im Klartext:
        var hash = (string?)await fx.RawScalar(
            "SELECT password_hash FROM app_user WHERE email = @e", ("e", email));
        Assert.NotNull(hash);
        Assert.DoesNotContain("sicheres-passwort-123", hash);

        // JWT trägt die org-Claim (Grundlage der Tenant-Middleware):
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(result.AccessToken);
        Assert.Equal(orgId.ToString(), jwt.GetClaim("org").Value);

        // Refresh-Token: nur der Hash liegt in der DB
        Assert.Equal(1L, await fx.RawScalar(
            "SELECT count(*) FROM refresh_token WHERE token_hash = @h",
            ("h", TokenService.HashRefreshToken(result.RefreshToken))));
    }

    [Fact]
    public async Task Register_mit_Dubletten_Email_wirft_DuplicateEmail()
    {
        var email = $"dup-{Guid.NewGuid():N}@test.de";
        await CreateService().Service.RegisterAsync("Betrieb A", email, "passwort-123456");

        var (second, _) = CreateService();
        await Assert.ThrowsAsync<DuplicateEmailException>(
            () => second.RegisterAsync("Betrieb B", email.ToUpperInvariant(), "passwort-654321"));
        // (Groß-/Kleinschreibung: citext macht die Dublette trotzdem sichtbar)
    }

    [Fact]
    public async Task Login_findet_User_ohne_Tenant_Kontext_und_verifiziert_das_Passwort()
    {
        var email = $"login-{Guid.NewGuid():N}@test.de";
        await CreateService().Service.RegisterAsync("Login-Betrieb", email, "korrektes-passwort");

        var (auth, tenant) = CreateService();
        Assert.Null(tenant.OrganizationId);   // Ausgangslage: anonym

        Assert.Null(await auth.LoginAsync(email, "falsches-passwort"));
        Assert.Null(await auth.LoginAsync($"gibtsnicht-{Guid.NewGuid():N}@test.de", "egal"));

        var result = await auth.LoginAsync(email, "korrektes-passwort");
        Assert.NotNull(result);
        Assert.NotNull(tenant.OrganizationId);   // Scope kam aus dem gefundenen User
    }

    [Fact]
    public async Task Login_inaktiver_User_wird_abgelehnt()
    {
        var email = $"inaktiv-{Guid.NewGuid():N}@test.de";
        await CreateService().Service.RegisterAsync("Ex-Betrieb", email, "passwort-123456");
        await using (var admin = new Npgsql.NpgsqlConnection(fx.AdminConnectionString))
        {
            await admin.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(
                "UPDATE app_user SET is_active = false WHERE email = @e", admin);
            cmd.Parameters.AddWithValue("e", email);
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Null(await CreateService().Service.LoginAsync(email, "passwort-123456"));
    }

    [Fact]
    public async Task Refresh_rotiert_und_erkennt_Wiederverwendung_als_Diebstahl()
    {
        var email = $"rot-{Guid.NewGuid():N}@test.de";
        var registered = await CreateService().Service.RegisterAsync(
            "Rotations-Betrieb", email, "passwort-123456");

        // Rotation: alter Token wird widerrufen, neuer kommt zurück
        var (auth1, _) = CreateService();
        var rotated = await auth1.RefreshAsync(registered.RefreshToken);
        Assert.NotNull(rotated);
        Assert.NotEqual(registered.RefreshToken, rotated.RefreshToken);

        // Wiederverwendung des ALTEN Tokens = Diebstahl-Signal:
        var (auth2, _) = CreateService();
        Assert.Null(await auth2.RefreshAsync(registered.RefreshToken));

        // ...und ALLE Tokens des Users sind jetzt tot — auch der frisch rotierte:
        var (auth3, _) = CreateService();
        Assert.Null(await auth3.RefreshAsync(rotated.RefreshToken));

        var alive = await fx.RawScalar("""
            SELECT count(*) FROM refresh_token t
            JOIN app_user u ON u.id = t.user_id
            WHERE u.email = @e AND t.revoked_at IS NULL
            """, ("e", email));
        Assert.Equal(0L, alive);
    }

    [Fact]
    public async Task Refresh_mit_abgelaufenem_Token_wird_abgelehnt()
    {
        var email = $"exp-{Guid.NewGuid():N}@test.de";
        var registered = await CreateService().Service.RegisterAsync(
            "Ablauf-Betrieb", email, "passwort-123456");

        await using (var admin = new Npgsql.NpgsqlConnection(fx.AdminConnectionString))
        {
            await admin.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(
                "UPDATE refresh_token SET expires_at = now() - interval '1 minute' WHERE token_hash = @h", admin);
            cmd.Parameters.AddWithValue("h", TokenService.HashRefreshToken(registered.RefreshToken));
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Null(await CreateService().Service.RefreshAsync(registered.RefreshToken));
    }

    [Fact]
    public async Task Logout_widerruft_den_Token_idempotent()
    {
        var email = $"out-{Guid.NewGuid():N}@test.de";
        var registered = await CreateService().Service.RegisterAsync(
            "Logout-Betrieb", email, "passwort-123456");

        await CreateService().Service.LogoutAsync(registered.RefreshToken);
        await CreateService().Service.LogoutAsync(registered.RefreshToken);   // zweites Mal: kein Fehler

        Assert.Null(await CreateService().Service.RefreshAsync(registered.RefreshToken));
    }

    [Fact]
    public async Task RefreshTokens_sind_mandantenisoliert_ueber_EF()
    {
        var emailA = $"iso-a-{Guid.NewGuid():N}@test.de";
        var (authA, tenantA) = CreateService();
        await authA.RegisterAsync("Iso-Betrieb A", emailA, "passwort-123456");

        var (authB, tenantB) = CreateService();
        await authB.RegisterAsync("Iso-Betrieb B", $"iso-b-{Guid.NewGuid():N}@test.de", "passwort-123456");

        // Org B sieht durch den normalen EF-Weg KEINE Tokens von Org A:
        await using var ctxB = fx.CreateContext(new TenantContext { OrganizationId = tenantB.OrganizationId });
        var visible = await TestData.InTx(ctxB, () => ctxB.RefreshTokens.ToListAsync());
        Assert.All(visible, t => Assert.Equal(tenantB.OrganizationId, t.OrganizationId));
        Assert.DoesNotContain(visible, t => t.OrganizationId == tenantA.OrganizationId);
    }
}
