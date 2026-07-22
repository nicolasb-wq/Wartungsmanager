// B5: Host-Komposition — Infrastruktur (B4), Auth (JWT + Refresh-Cookie),
// Tenant-Middleware, Rate-Limiting. Fach-Endpoints folgen in B6 gegen
// docs/api-contract.md; /health bleibt der Deploy-Probe-Endpunkt.

using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.PostgreSql;
using Wm.Api.Assets;
using Wm.Api.Audit;
using Wm.Api.Auth;
using Wm.Api.Common;
using Wm.Api.Crm;
using Wm.Api.Defects;
using Wm.Api.Feed;
using Wm.Api.Jobs;
using Wm.Api.Protocols;
using Wm.Api.Tasks;
using Wm.Api.Users;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure;
using Wm.Infrastructure.Auth;

var builder = WebApplication.CreateBuilder(args);

// --- Reverse-Proxy (Caddy): X-Forwarded-* auswerten. OHNE das wäre HINTER dem
// Proxy (a) die Rate-Limit-Partition für ALLE Clients die eine Proxy-IP (ein
// gemeinsamer 10/min-Eimer statt pro Angreifer) und (b) die ICS-Feed-URL würde
// mit dem internen "http://api:8080" statt "https://<domain>" gebaut. Die API
// hat im Compose KEINEN Host-Port (nur Caddy erreicht sie), daher ist genau
// diesem einen Proxy zu vertrauen — sonst würden nur localhost-Proxys zählen. ---
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    // WARNUNG: „trust all X-Forwarded-*" ist NUR sicher, weil die API im Compose
    // KEINEN Host-Port hat (nur Caddy erreicht sie im internen Netz). Wird der
    // API-Port je direkt veröffentlicht, MUSS hier stattdessen die Proxy-IP als
    // KnownProxies eingetragen werden — sonst kann jeder Client X-Forwarded-For
    // fälschen (Rate-Limit-Umgehung am /api/auth-Limiter, Feed-URL-Host-Spoofing).
});

// Enums als snake_case-Strings über den gesamten JSON-Verkehr (Vertrag: 'in_progress',
// 'ok', 'na' …). Deckt Request-Body-Bindung UND Response-Serialisierung ab.
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.SnakeCaseLower)));

// --- Infrastruktur (DbContext als wm_app + Interceptors + Adapter + Services) ---
var connectionString = builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException("ConnectionStrings:App fehlt.");
builder.Services.AddWmInfrastructure(connectionString);

// --- RFC-7807 Fehlerformat + zentrales Domänen-Exception-Mapping (Vertrag) ---
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

// --- Auth ---
var authOptions = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
if (string.IsNullOrEmpty(authOptions.JwtSecret))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Auth:JwtSecret ist Pflicht außerhalb von Development (ENV: Auth__JwtSecret).");
    // Dev-Fallback: pro Prozessstart zufällig — zwingt niemandem ein committetes Secret auf.
    authOptions.JwtSecret = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
}
builder.Services.AddWmAuth(authOptions);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Claims 1:1 lassen (kein sub→nameidentifier-Mapping) — die Middleware
        // liest "org", die Feed-Endpoints "sub" direkt aus dem Token.
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = authOptions.Issuer,
            ValidAudience = authOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(
                System.Text.Encoding.UTF8.GetBytes(authOptions.JwtSecret)),
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });
builder.Services.AddAuthorization(o =>
{
    // Rolle steckt als ClaimTypes.Role ("admin"/"office"/"technician") im JWT
    // (TokenService). Drei Ebenen (ADR-0014):
    //   admin   — Benutzer-/Org-Verwaltung, Audit.
    //   office  — Büro-/Dispo-Arbeit: CRM-Schreiben, Pläne, Bulk-Terminierung,
    //             CSV-Import, Verkaufschancen-Status. (admin ist eingeschlossen.)
    //   (alle)  — Feldarbeit: Aufgabenstatus, Protokolle — nur `RequireAuthorization()`.
    o.AddPolicy("admin", p => p.RequireRole("admin"));
    o.AddPolicy("office", p => p.RequireRole("admin", "office"));
});

// --- ICS-Feed (§8): HMAC-Secret + Service mit Secret verdrahten ---
var feedSecretRaw = builder.Configuration["Feed:Secret"];
if (string.IsNullOrEmpty(feedSecretRaw))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Feed:Secret ist Pflicht außerhalb von Development (ENV: Feed__Secret).");
    feedSecretRaw = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
}
var feedSecret = System.Text.Encoding.UTF8.GetBytes(feedSecretRaw);
builder.Services.AddSingleton(new FeedOptions { Secret = feedSecret });
builder.Services.AddScoped(sp => new IcsFeedService(
    sp.GetRequiredService<IIcsFeedPort>(), feedSecret));

// --- B8: Mail (SMTP/Mailpit oder Logging-Fallback) + Reminder-/Digest-Services ---
var mailOptions = builder.Configuration.GetSection("Mail").Get<Wm.Infrastructure.Mail.MailOptions>()
    ?? new Wm.Infrastructure.Mail.MailOptions();
builder.Services.AddWmMail(mailOptions);

// --- B7: Job-Orchestratoren (immer registriert/testbar) + Hangfire (gated) ---
var migratorConnection = builder.Configuration.GetConnectionString("Migrator") ?? connectionString;
builder.Services.AddWmJobs(migratorConnection);
// --- C2: PDF-Rendering (Playwright/Chromium via Node) ---
var pdfOptions = builder.Configuration.GetSection("Pdf").Get<Wm.Infrastructure.Pdf.PdfRenderOptions>()
    ?? new Wm.Infrastructure.Pdf.PdfRenderOptions();
builder.Services.AddWmPdf(pdfOptions);

var jobsEnabled = builder.Configuration.GetValue<bool>("Jobs:Enabled");
if (jobsEnabled)
{
    builder.Services.AddHangfire(cfg => cfg
        .SetDataCompatibilityLevel(Hangfire.CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(migratorConnection)));
    builder.Services.AddHangfireServer();
}

// --- Rate-Limit gegen Brute-Force auf /auth (Vertrag §1: Pflicht) ---
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

// Stufe-2 (CORS für die native App): Der Capacitor-WebView lädt Assets von
// https://localhost (Android) bzw. capacitor://localhost (iOS) und ruft die API
// cross-origin. Nur DIESE festen App-Herkünfte werden freigegeben — und BEWUSST
// OHNE AllowCredentials: die App authentifiziert per Bearer + Body-Refresh, nie
// per Cookie. Der Browser läuft same-origin hinter Caddy und ist davon unberührt;
// der HttpOnly-Cookie-Weg wird durch das Fehlen von Credentials NICHT geöffnet.
builder.Services.AddCors(o => o.AddPolicy("app", p => p
    .WithOrigins("https://localhost", "capacitor://localhost")
    .WithMethods("GET", "POST", "PUT", "DELETE")
    .WithHeaders("Authorization", "Content-Type", "X-Auth-Transport", "X-Client-Version", "Idempotency-Key")));

var app = builder.Build();

app.UseForwardedHeaders();   // ZUERST: korrigiert Scheme/Host/RemoteIp aus den Proxy-Headern
app.UseExceptionHandler();   // übersetzt Domänen-Exceptions in RFC-7807

// Stufe-1: Alias + Gate laufen VOR dem Routing (explizit), damit das Endpoint-
// Matching den umgeschriebenen Pfad sieht (sonst greift der Alias nicht).

// Stufe-1: Übergangs-Alias — die API lebt jetzt unter /api/v1. Alt-Aufrufe auf /api/*
// werden intern nach /api/v1/* umgeschrieben, damit bestehende Clients/Tests weiter
// laufen. ENTFERNEN, sobald kein Client mehr das unversionierte /api nutzt.
// Ausgenommen: /api/v1 selbst und das UNVERSIONIERTE /api/version.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value;
    if (path is not null
        && path.StartsWith("/api/", StringComparison.Ordinal)
        && !path.StartsWith("/api/v1/", StringComparison.Ordinal)
        && !path.StartsWith("/api/version", StringComparison.Ordinal))
    {
        ctx.Request.Path = "/api/v1" + path["/api".Length..];
    }
    await next();
});

// Stufe-1: Min-Client-Gate. Eine App, die ihre Version via X-Client-Version meldet
// und unter dem Floor liegt, bekommt 426 (Update erforderlich). Kein Header (Web) ⇒
// unberührt. Fail-open bei kaputtem Header (ClientVersion.IsBelow).
app.Use(async (ctx, next) =>
{
    // /api/version + /health bleiben IMMER erreichbar — sonst könnte eine zu alte
    // App nicht einmal erfahren, dass sie zu alt ist (bzw. der HEALTHCHECK bräche).
    var p = ctx.Request.Path.Value ?? "";
    var exempt = p.StartsWith("/api/version", StringComparison.Ordinal)
                 || p.StartsWith("/health", StringComparison.Ordinal);
    // Floor PER REQUEST aus der Config lesen (nicht build-time gecacht) — so greifen
    // auch Test-/ENV-Overrides sicher. ENV: Client__MinVersion, Default 0.0.0 (sperrt nie).
    var minClientVersion = ctx.RequestServices.GetService<IConfiguration>()?["Client:MinVersion"] ?? "0.0.0";
    var reported = ctx.Request.Headers["X-Client-Version"].ToString();
    if (!exempt && Wm.Api.Common.ClientVersion.IsBelow(reported, minClientVersion))
    {
        ctx.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
        await ctx.Response.WriteAsJsonAsync(new
        {
            title = "Update erforderlich",
            detail = "Diese App-Version wird nicht mehr unterstützt. Bitte aktualisieren.",
            minVersion = minClientVersion,
            yourVersion = reported,
        });
        return;
    }
    await next();
});

app.UseRouting();   // explizit NACH dem Alias/Gate — Routing matcht den umgeschriebenen Pfad
app.UseCors("app");   // NACH Routing, VOR Auth — Preflight/ACAO für die App-Herkünfte
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TenantClaimMiddleware>();   // org-Claim → RLS-Kontext, NACH der Token-Validierung
app.UseAuthorization();

// B7: Recurring-Jobs registrieren (nur wenn Hangfire aktiv). Reihenfolge Reminder:
// Planen (03:00) läuft nach der Generierung (02:00); Digest montags früh.
if (jobsEnabled)
{
    var recurring = app.Services.GetRequiredService<Hangfire.IRecurringJobManager>();
    recurring.AddOrUpdate<Wm.Infrastructure.Jobs.MaintenanceJobs>(
        "generate-tasks", j => j.GenerateAllAsync(CancellationToken.None), "0 2 * * *");
    recurring.AddOrUpdate<Wm.Infrastructure.Jobs.MaintenanceJobs>(
        "send-reminders", j => j.RunRemindersAsync(CancellationToken.None), "0 3 * * *");
    recurring.AddOrUpdate<Wm.Infrastructure.Jobs.MaintenanceJobs>(
        "weekly-digest", j => j.RunWeeklyDigestAsync(CancellationToken.None), "0 6 * * 1");
}

// Stufe-1: Versions-/Kompatibilitäts-Handshake (UNVERSIONIERT, anonym, stabil).
// Clients fragen hier ab, welche API-Version aktiv ist und ab welcher Client-
// Version der Server sie noch bedient.
app.MapGet("/api/version", (IConfiguration cfg) =>
    Results.Ok(new { api = "v1", minClient = cfg["Client:MinVersion"] ?? "0.0.0" }));

// Liveness: läuft der Prozess? (Docker-HEALTHCHECK, immer ok, kein DB-Zugriff).
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
// Readiness: ist die DB erreichbar? (Deploy-/Smoke-Gate, 503 wenn nicht).
app.MapGet("/health/ready", async (Wm.Infrastructure.Persistence.WmDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ready" })
        : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Nicht bereit", detail: "Datenbank nicht erreichbar."));
app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapUserEndpoints();
app.MapOrgSettingsEndpoints();
app.MapAuditEndpoints();
app.MapCustomerEndpoints();
app.MapAssetEndpoints();
app.MapPlanEndpoints();
app.MapTaskEndpoints();
app.MapProtocolEndpoints();
app.MapPdfEndpoint();
app.MapDefectEndpoints();
app.MapJobEndpoints();
app.MapFeedEndpoints();
app.MapCsvEndpoints();

app.Run();

/// <summary>Für WebApplicationFactory-Integrationstests sichtbar (B6/C5).</summary>
public partial class Program;
