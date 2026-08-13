using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Wm.Domain.Identity;

namespace Wm.Infrastructure.Auth;

/// <summary>Konfiguration des Auth-Systems (Abschnitt "Auth" in appsettings/ENV).</summary>
public sealed class AuthOptions
{
    /// <summary>HS256-Schlüssel, MINDESTENS 32 Zeichen. Prod: NUR per ENV, nie committen.</summary>
    public string JwtSecret { get; set; } = "";
    public string Issuer { get; set; } = "wartungsmanager";
    public string Audience { get; set; } = "wartungsmanager";
    /// <summary>Kurzlebig — lebt nur im Speicher des Frontends (Vertrag §1 / Entscheidung 2).</summary>
    public int AccessTokenMinutes { get; set; } = 15;
    /// <summary>Lebensdauer des HttpOnly-Cookie-Tokens; Rotation bei jedem Refresh.</summary>
    public int RefreshTokenDays { get; set; } = 30;
}

/// <summary>
/// B5: Erzeugt Access-Tokens (JWT, HS256) und Refresh-Tokens (256 Bit Zufall).
/// Der Refresh-Token verlässt den Server im Klartext (Cookie), gespeichert
/// wird ausschließlich sein SHA-256-Hash (ADR-0007).
/// </summary>
public sealed class TokenService(AuthOptions options)
{
    public string CreateAccessToken(AppUser user)
    {
        var handler = new JsonWebTokenHandler();
        var key = new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(options.JwtSecret));
        var now = DateTime.UtcNow;
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = now,
            Expires = now.AddMinutes(options.AccessTokenMinutes),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = BuildClaims(user),
        });
    }

    private static Dictionary<string, object> BuildClaims(AppUser user)
    {
        var claims = new Dictionary<string, object>
        {
            // "org" ist DIE sicherheitskritische Claim: die Tenant-Middleware
            // leitet daraus app.current_org ab — nie aus Request-Daten (Vertrag).
            [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
            ["org"] = user.OrganizationId.ToString(),
            [ClaimTypes.Role] = user.Role.ToString().ToLowerInvariant(),
            [JwtRegisteredClaimNames.Email] = user.Email,
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
        };
        // Etappe B: der Kundenbezug des Portal-Logins. Nur bei Rolle Kunde gesetzt; die
        // Portal-Queries begrenzen ausschließlich hierauf.
        if (user.CustomerId is { } cust)
            claims["cust"] = cust.ToString();
        return claims;
    }

    /// <summary>256 Bit Zufall, Base64Url — geht als Cookie raus, nie in die DB.</summary>
    public static string CreateRefreshToken()
        => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA-256-Hex — das EINZIGE, was persistiert wird.</summary>
    public static string HashRefreshToken(string refreshToken)
        => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(refreshToken)));
}
