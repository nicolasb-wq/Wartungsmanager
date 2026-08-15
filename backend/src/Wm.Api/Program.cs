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
using Wm.Api.Diagnostics;
using Wm.Api.Feed;
using Wm.Api.Jobs;
using Wm.Api.Portal;
using Wm.Api.Protocols;
using Wm.Api.Reschedule;
using Wm.Api.Sales;
using Wm.Api.Tasks;
using Wm.Api.Technicians;
using Wm.Api.Users;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure;
using Wm.Infrastructure.Auth;

var builder = WebApplication.CreateBuilder(args);

// --- Reverse-Proxy (Caddy): X-Forwarded-* auswerten. OHNE das wäre HINTER dem
// Proxy (a) die Per-IP-Rate-Limit-Partition für ALLE Clients die eine Proxy-IP (ein
// gemeinsamer Eimer statt pro Quelle) und (b) die ICS-Feed-URL würde
// mit dem internen "http://api:8080" statt "https://<domain>" gebaut. Die API
// hat im Compose KEINEN Host-Port (nur Caddy erreicht sie), daher ist genau
// diesem einen Proxy zu vertrauen — sonst würden nur localhost-Proxys zählen. ---
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    // Review-Fix F14: Ist Security:KnownProxies konfiguriert (kommagetrennte IPs), werden NUR diese
    // Proxys vertraut — nötig, sobald der API-Port direkt veröffentlicht wird. Ohne Konfiguration bleibt
    // es beim „trust all", das NUR sicher ist, weil die API im Compose keinen Host-Port hat (nur Caddy
    // erreicht sie intern) — sonst könnte jeder Client X-Forwarded-For fälschen (Rate-Limit-Umgehung am
    // /api/auth-Limiter, Feed-URL-Host-Spoofing).
    var knownProxies = builder.Configuration["Security:KnownProxies"];
    if (!string.IsNullOrWhiteSpace(knownProxies))
        foreach (var ip in knownProxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (System.Net.IPAddress.TryParse(ip, out var addr))
                o.KnownProxies.Add(addr);
});

// Enums als snake_case-Strings über den gesamten JSON-Verkehr (Vertrag: 'in_progress',
// 'ok', 'na' …). Deckt Request-Body-Bindung UND Response-Serialisierung ab.
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.SnakeCaseLower)));

// --- Infrastruktur (DbContext als wm_app + Interceptors + Adapter + Services) ---
var connectionString = builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException("ConnectionStrings:App fehlt.");
builder.Services.AddWmInfrastructure(connectionString);

// Datenaufbewahrungs-Frist (ADR-0035/0041) zentral: Retention-Bericht UND Wochen-Digest
// teilen sich diese eine Quelle (Default 10 Jahre, konfigurierbar).
builder.Services.AddSingleton(new Wm.Domain.Crm.RetentionPolicy(
    builder.Configuration.GetValue<int?>("Retention:CustomerYears") ?? 10));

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
            // Signaturverfahren FEST auf HS256 pinnen (TokenService signiert damit). Ohne
            // diese Liste akzeptiert der Validator jedes Verfahren, das zum Schlüssel passt;
            // sollte je ein asymmetrischer Schlüssel hinzukommen, verhindert das Pinning eine
            // alg-Verwechslung (RS256→HS256). Heute defense-in-depth (Schlüssel ist symmetrisch).
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        };
    });
builder.Services.AddAuthorization(o =>
{
    // Rolle steckt als ClaimTypes.Role im JWT (TokenService). Sechs Rollen (Konzept),
    // abgebildet auf drei Berechtigungs-Policies. Die feineren Rollen sind additiv:
    // bestehende Nutzer (admin/office/technician) behalten exakt ihre Rechte.
    //   admin    — Systemverwaltung: Benutzer, Org, Audit, DSGVO. NUR Administrator.
    //   billing  — Verkauf/Faktura: Angebote, Rechnungen, Verträge. Disponent AUSGENOMMEN
    //              (plant, fakturiert aber nicht).
    //   office   — Tagesgeschäft: CRM, Anlagen, Planung/Dispo, Bulk-Terminierung, CSV,
    //              Auswertungen, Lager. Schließt Geschäftsführer + Disponent ein.
    //   (alle)   — Feldarbeit: Aufgabenstatus, Protokolle — nur `RequireAuthorization()`.
    // Rollen-Kürzel: administrator=admin, geschaeftsfuehrer=GF, disponent, buero=office,
    // monteur=technician, kunde (Etappe B, noch ohne Rechte).
    o.AddPolicy("admin", p => p.RequireRole("admin"));
    o.AddPolicy("billing", p => p.RequireRole("admin", "office", "geschaeftsfuehrer"));
    o.AddPolicy("office", p => p.RequireRole("admin", "office", "geschaeftsfuehrer", "disponent"));
    // Etappe B: Kundenportal — NUR Rolle Kunde. Die Endpunkte sind rein lesend und begrenzen
    // jede Query auf die customer_id aus dem JWT; kein Zugriff auf Büro-/Faktura-/Admin-Flächen.
    o.AddPolicy("portal", p => p.RequireRole("kunde"));
    // „any": jede eingeloggte Rolle (auch Kunde). Bewusst nur für /me (Rollen-Bootstrap des
    // Frontends) — nirgends sonst, weil die Standardrichtlinie den Kunden sonst überall aussperrt.
    o.AddPolicy("any", p => p.RequireAuthenticatedUser());
    // SICHERHEITSNETZ (Etappe B): Der Kunde darf AUSSCHLIESSLICH das Portal (+ /me) sehen. Viele
    // Feldarbeits-Endpunkte tragen nur `RequireAuthorization()` (jede eingeloggte Rolle) und sind
    // org-, aber nicht kundengescoped — ein Kunde käme dort an fremde Daten. Deshalb schließt die
    // Standardrichtlinie die Rolle Kunde generell aus; Portal (+ /me) heben das gezielt wieder auf.
    o.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(c => !c.User.IsInRole("kunde"))
        .Build();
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
// ADR-0049: login-loses Verschieben teilt sich das Feed-Secret (beide HMAC-Public-Tokens).
// Z-5: Ablauf + Übergangsfrist für Alt-Token. Reschedule:TokenDays (Standard 90) und
// Reschedule:AcceptLegacyTokens (Standard true). Nach der Übergangsfrist auf false stellen —
// jede Nutzung eines Alt-Tokens wird geloggt, man sieht also, wann keine mehr kommen.
var rescheduleTokenOptions = new Wm.Domain.Maintenance.Application.RescheduleTokenOptions(
    TimeSpan.FromDays(builder.Configuration.GetValue("Reschedule:TokenDays", 90)),
    builder.Configuration.GetValue("Reschedule:AcceptLegacyTokens", true));
builder.Services.AddScoped(sp => new Wm.Domain.Maintenance.Application.CustomerRescheduleService(
    sp.GetRequiredService<Wm.Domain.Maintenance.Application.ICustomerReschedulePort>(),
    feedSecret, sp.GetRequiredService<Wm.Domain.Maintenance.Application.IClock>(),
    rescheduleTokenOptions,
    taskId => sp.GetRequiredService<ILoggerFactory>()
        .CreateLogger("Reschedule")
        .LogWarning("Alt-Token (ohne Ablauf) für Aufgabe {TaskId} benutzt — Übergangsfrist läuft noch.", taskId)));

// --- B8: Mail (SMTP/Mailpit oder Logging-Fallback) + Reminder-/Digest-Services ---
var mailOptions = builder.Configuration.GetSection("Mail").Get<Wm.Infrastructure.Mail.MailOptions>()
    ?? new Wm.Infrastructure.Mail.MailOptions();
// ADR-0049 (②b): öffentliche Basis-URL der App für den login-losen Verschiebe-Link in
// Erinnerungs-Mails (die aus dem Job OHNE HTTP-Request stammen). Prod per ENV
// (App__PublicBaseUrl, z. B. https://wartung.example.de); Dev-Fallback = Vite-Dev.
// Leer ⇒ die Mail enthält schlicht keinen Link (fail-safe, kein kaputter Link).
var publicBaseUrl = builder.Configuration["App:PublicBaseUrl"]
    ?? (builder.Environment.IsDevelopment() ? "http://localhost:5173" : "");

// Zweitprüfung Etappe 1 (Z-02) — OHNE Mail:Host greift der Logging-Fallback: er schreibt die Mail
// ins Log und meldet Erfolg. Für Entwicklung und Tests ist das gewollt (nichts geht versehentlich
// raus). In Produktion war es ein Geld- und Wahrheitsproblem: die Mahnung eskalierte die Stufe,
// buchte die MAHNGEBÜHR, schrieb „1. Mahnung verschickt an kunde@…" ins Protokoll und antwortete
// 200 — für ein Schreiben, das nie existierte. Der Kunde trug eine Gebühr für nichts, und das
// Protokoll behauptete eine Zustellung. In compose.prod.yml ist Mail__Host per Default LEER, der
// Zustand war also der Normalfall eines frischen Deployments.
// Gleiche Haltung wie beim P-15-Guard: ein lauter Startfehler ist besser als ein System, das
// scheinbar läuft. Entwicklung bleibt unberührt.
if (!builder.Environment.IsDevelopment())
{
    if (string.IsNullOrWhiteSpace(mailOptions.Host))
        throw new InvalidOperationException(
            "Mail:Host fehlt (deploy/.env: WM_MAIL_HOST). Ohne SMTP-Server würde jede Erinnerung und "
            + "jede Mahnung nur ins Log geschrieben, aber als verschickt verbucht — samt Mahngebühr und "
            + "Protokolleintrag. Bitte den Mailserver eintragen und erneut starten.");
    // compose.prod.yml setzt Mail__FromEmail: ${WM_MAIL_FROM:-} — ein leerer Wert ÜBERSCHREIBT den
    // Code-Default. Ohne Absender lehnt jeder Mailserver ab, und zwar erst zur Versandzeit, mitten
    // im Mahnlauf. Auch das gehört an den Start.
    if (string.IsNullOrWhiteSpace(mailOptions.FromEmail))
        throw new InvalidOperationException(
            "Mail:FromEmail fehlt (deploy/.env: WM_MAIL_FROM). Ohne Absenderadresse lehnt der "
            + "Mailserver jeden Versand ab. Bitte die Absenderadresse eintragen und erneut starten.");
}
builder.Services.AddWmMail(mailOptions, feedSecret, publicBaseUrl);

// --- B7: Job-Orchestratoren (immer registriert/testbar) + Hangfire (gated) ---
// Prüfbefund P-15: Fehlt ConnectionStrings:Migrator, fiel die Org-Aufzählung bisher still auf die
// App-Verbindung zurück. Die Policy org_job_read gilt aber nur TO wm_migrator — die Aufzählung fand
// dann NULL Organisationen, und ALLE fünf Nachtjobs (Aufgaben erzeugen, Erinnerungen, Vertrags-
// abrechnung, Ablauf-Erinnerungen, Wochen-Digest) liefen leer durch. Ohne Fehler, mit der harmlos
// aussehenden Zeile „starte für 0 Organisation(en)" im Log. Ein stiller Totalausfall der Automatik
// ist schlimmer als ein lauter Startfehler — also hier hart abbrechen, statt scheinbar zu laufen.
// Fail-closed war es schon vorher (kein Datenleck), nur eben unsichtbar.
var migratorConnection = builder.Configuration.GetConnectionString("Migrator");
if (string.IsNullOrWhiteSpace(migratorConnection))
{
    if (builder.Configuration.GetValue<bool>("Jobs:Enabled"))
        throw new InvalidOperationException(
            "ConnectionStrings:Migrator fehlt, aber Jobs:Enabled ist gesetzt. Ohne die Migrator-"
            + "Verbindung findet die Org-Aufzählung keine Organisationen und alle Hintergrundjobs "
            + "laufen wirkungslos leer. Bitte die Verbindung setzen (siehe deploy/compose.prod.yml) "
            + "oder Jobs:Enabled=false, wenn die Automatik bewusst aus bleiben soll.");
    migratorConnection = connectionString;   // Jobs aus ⇒ Rückfall unkritisch (nur Testläufe/Dev)
}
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
// Partitionsschlüssel bewusst GEKETTET (beide Limiter müssen zustimmen), nicht nur
// pro IP:
//   1) Pro Client-IP, GROSSZÜGIG — bremst Fluten/Credential-Stuffing aus EINER
//      Quelle (viele Konten, wenige Versuche je Konto), sperrt aber mehrere legitime
//      Nutzer hinter geteilter IP (CGNAT/Firmen-NAT) nicht sofort gegenseitig aus.
//   2) Pro Konto (E-Mail), ENG — macht Online-Passwortraten gegen EIN Konto
//      unpraktikabel, UNABHÄNGIG von der Quell-IP (ein Angreifer kann die Kontosperre
//      nicht durch IP-Wechsel umgehen). Die E-Mail liefert die Peek-Middleware unten
//      (nur login/register tragen eine); fehlt sie, greift allein (1).
// Umgesetzt als GlobalLimiter, weil eine EINZELNE benannte Policy nur EINEN
// Partitionsschlüssel kennt — Ketten geht nur über PartitionedRateLimiter.CreateChained.
// Für Nicht-Auth-Pfade liefern beide NoLimiter (freier Durchlass, vernachlässigbar).
const string AuthEmailKey = "auth-email";   // HttpContext.Items-Schlüssel: von der Peek-Middleware gesetzt
static bool IsAuthPath(HttpContext c) =>
    (c.Request.Path.Value ?? "").StartsWith("/api/v1/auth", StringComparison.Ordinal);
// Öffentlicher, login-loser Verschiebe-Pfad (ADR-0049) — pro-IP begrenzt (Defense-in-Depth
// neben dem HMAC-Token), damit der Schreib-Endpoint nicht als DoS-Fläche dient.
static bool IsReschedulePath(HttpContext c) =>
    (c.Request.Path.Value ?? "").StartsWith("/reschedule/", StringComparison.Ordinal);
// Prüfbefund P-03: Der anonyme ICS-Feed war von BEIDEN Limiter-Zweigen ausgenommen. Das Erraten des
// HMAC-Tokens ist zwar aussichtslos, aber jeder Aufruf kostet eine DB-Abfrage — damit war das die
// billigste Last-Fläche der Anwendung. Kalender-Clients pollen legitim alle paar Minuten, deshalb
// zählt der Feed in dieselbe (großzügige) Pro-IP-Partition wie die Auth-Pfade.
static bool IsFeedPath(HttpContext c) =>
    (c.Request.Path.Value ?? "").StartsWith("/feed/", StringComparison.Ordinal);
// Anonyme Client-Fehlermeldungen (ErrorBoundary): pro-IP eng begrenzt, damit ein
// dauercrashender oder böswilliger Client das Server-Log nicht flutet.
static bool IsClientErrorPath(HttpContext c) =>
    (c.Request.Path.Value ?? "").StartsWith("/api/v1/client-errors", StringComparison.Ordinal);
static string ClientIp(HttpContext c) =>
    c.Connection.RemoteIpAddress?.ToString() ?? "unknown";

// Permit-Limits aus Config (Defaults = Produktionswerte). So kann z. B. die
// gesammelte E2E-Suite (viele Registrierungen/Logins von EINER Quell-IP) sie
// gezielt hochsetzen (RateLimiting__AuthIpPermitLimit=…), ohne die Prod-Defaults
// zu berühren. NICHT nach oben ins Prod-Deployment durchreichen.
var authIpPermit = builder.Configuration.GetValue<int?>("RateLimiting:AuthIpPermitLimit") ?? 30;
var authEmailPermit = builder.Configuration.GetValue<int?>("RateLimiting:AuthEmailPermitLimit") ?? 8;
// P-03: eigenes, bewusst hohes Limit für den ICS-Feed — Kalender-Clients (Google/Outlook/Apple)
// fragen regelmäßig ab; 60/min je IP bremst nur maschinelle Fluten, nie echte Abonnenten.
var feedIpPermit = builder.Configuration.GetValue<int?>("RateLimiting:FeedIpPermitLimit") ?? 60;

// MEHRINSTANZ-KORREKTUR (Blue-Green, deploy/compose.prod.yml): Der ASP.NET-Rate-Limiter
// zählt IM PROZESS. Ab zwei Instanzen hinter dem Lastausgleich hätte jede ihr EIGENES
// Kontingent — das Brute-Force-Limit auf /auth wäre in Summe doppelt so hoch wie
// beabsichtigt, ohne dass es irgendwo auffiele. Für eine Sicherheitsschranke ist das
// ein echter Defekt, kein Schönheitsfehler.
//
// Deshalb wird das konfigurierte Limit auf die Instanzen AUFGETEILT. Die Zusicherung
// "höchstens N Versuche je Minute" gilt damit für den GESAMTEN Verbund:
//   * verteilt der Lastausgleich gleichmässig (Caddy: least_conn), ergibt die Summe
//     genau das beabsichtigte Limit;
//   * trifft ein Angreifer nur EINE Instanz, bekommt er nur seinen Anteil — also
//     STRENGER als beabsichtigt, nie großzügiger.
// Bewusst KEIN gemeinsamer Zähler in der Datenbank: das legte einen Schreibvorgang in
// den Auth-Pfad und schüfe eine neue Ausfallquelle, ohne die Zusicherung zu verbessern.
var instanzen = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:Instances") ?? 1);
static int ProInstanz(int gesamt, int instanzen) => Math.Max(1, gesamt / instanzen);
authIpPermit = ProInstanz(authIpPermit, instanzen);
authEmailPermit = ProInstanz(authEmailPermit, instanzen);
feedIpPermit = ProInstanz(feedIpPermit, instanzen);
var clientErrPermit = ProInstanz(30, instanzen);
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        // (1) großzügig pro Quell-IP
        PartitionedRateLimiter.Create<HttpContext, string>(c =>
            IsAuthPath(c) || IsReschedulePath(c)
                ? RateLimitPartition.GetFixedWindowLimiter("ip:" + ClientIp(c),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authIpPermit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    })
                // P-03: Feed in EIGENER Partition mit eigenem, höherem Limit — ein Kalender-Client
                // pollt regelmäßig und darf dabei nicht das Auth-Kontingent derselben IP aufbrauchen.
                : IsFeedPath(c)
                ? RateLimitPartition.GetFixedWindowLimiter("feed-ip:" + ClientIp(c),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = feedIpPermit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    })
                // Client-Fehlermeldungen: enges Pro-IP-Fenster (Log-Flut-Schutz).
                // Wie oben auf die Instanzen aufgeteilt — sonst wäre die Log-Flut-Grenze
                // im Verbund ebenfalls doppelt so hoch wie angeschrieben.
                : IsClientErrorPath(c)
                ? RateLimitPartition.GetFixedWindowLimiter("clienterr-ip:" + ClientIp(c),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = clientErrPermit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    })
                : RateLimitPartition.GetNoLimiter("open")),
        // (2) eng pro Konto — nur wenn die Peek-Middleware eine E-Mail hinterlegt hat
        PartitionedRateLimiter.Create<HttpContext, string>(c =>
            IsAuthPath(c) && c.Items.TryGetValue(AuthEmailKey, out var e)
                            && e is string email && email.Length > 0
                ? RateLimitPartition.GetFixedWindowLimiter("email:" + email,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authEmailPermit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
                    })
                : RateLimitPartition.GetNoLimiter("open")));
});

// Stufe-2 (CORS für die native App): Der Capacitor-WebView lädt Assets von
// https://localhost (Android) bzw. capacitor://localhost (iOS) und ruft die API
// cross-origin. Nur DIESE festen App-Herkünfte werden freigegeben — und BEWUSST
// OHNE AllowCredentials: die App authentifiziert per Bearer + Body-Refresh, nie
// per Cookie. Der Browser läuft same-origin hinter Caddy und ist davon unberührt;
// der HttpOnly-Cookie-Weg wird durch das Fehlen von Credentials NICHT geöffnet.
builder.Services.AddCors(o => o.AddPolicy("app", p => p
    .WithOrigins("https://localhost", "capacitor://localhost")
    // PATCH gehört DAZU: die native App ruft die beiden offline-kritischen PATCH-Endpunkte
    // (PATCH /assets/{id} Merge, PATCH /protocols/{id}/items/{itemId} Autosave) cross-origin auf.
    // Ohne PATCH scheitert der WKWebView/Android-WebView-Preflight — der Web-Client (same-origin
    // hinter Caddy) ist unberührt, weshalb der Defekt in Web-Tests unsichtbar bleibt (Z2-8).
    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
    .WithHeaders("Authorization", "Content-Type", "X-Auth-Transport", "X-Client-Version", "Idempotency-Key")));

// --- Wartung ohne Ausfall: geordnetes Ausklingen beim rollierenden Deploy ---
// MUSS nach dem Webserver registriert werden (der WebApplicationBuilder trägt Kestrel
// als ersten HostedService ein). Der Host stoppt in UMGEKEHRTER Reihenfolge, also läuft
// die Abklingzeit unten, WÄHREND Kestrel noch bedient — genau so ist es gewollt.
builder.Services.AddSingleton(sp => new Wm.Api.Common.GracefulDrain(
    Wm.Api.Common.GracefulDrain.DefaultDelay,
    sp.GetRequiredService<ILogger<Wm.Api.Common.GracefulDrain>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Wm.Api.Common.GracefulDrain>());
// Ausdrücklich statt auf den Vorgabewert zu vertrauen: das Zeitfenster zum Herunterfahren
// MUSS grösser sein als die Abklingzeit, sonst schneidet der Host sie ab. Passt zu
// stop_grace_period in deploy/compose.prod.yml.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(30));

var app = builder.Build();

app.UseForwardedHeaders();   // ZUERST: korrigiert Scheme/Host/RemoteIp aus den Proxy-Headern
app.UseExceptionHandler();   // übersetzt Domänen-Exceptions in RFC-7807

// Stufe-1: Das Min-Client-Gate läuft VOR dem Routing (explizit), damit es den Pfad
// vor dem Endpoint-Matching sieht. (Der frühere /api-Übergangs-Alias ist entfernt —
// alle Clients nutzen /api/v1; unversioniertes /api/* ⇒ 404.)

// Stufe-1: Min-Client-Gate. Eine App, die ihre Version via X-Client-Version meldet
// und unter dem Floor liegt, bekommt 426 (Update erforderlich). Kein Header (Web) ⇒
// unberührt. Fail-open bei kaputtem Header (ClientVersion.IsBelow).
app.Use(async (ctx, next) =>
{
    // /api/version + /health bleiben IMMER erreichbar — sonst könnte eine zu alte
    // App nicht einmal erfahren, dass sie zu alt ist (bzw. der HEALTHCHECK bräche).
    var p = ctx.Request.Path.Value ?? "";
    var exempt = p.StartsWith("/api/version", StringComparison.Ordinal)
                 || p.StartsWith("/health", StringComparison.Ordinal)
                 // Client-Fehlermeldungen sollen NIE an ihrer eigenen Vorbedingung scheitern
                 // (eine abstürzende, evtl. veraltete App muss den Absturz melden können).
                 || p.StartsWith("/api/v1/client-errors", StringComparison.Ordinal);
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

// Peek der Login-/Register-E-Mail VOR dem Rate-Limiter (der Limiter selbst kann den
// Body nicht async lesen). Body wird gepuffert (EnableBuffering) und danach
// zurückgespult, damit das Model-Binding im Endpoint ihn unverändert erneut liest.
// Nur POST auf genau diese beiden Pfade; ein kaputter/leerer Body ⇒ keine E-Mail ⇒
// es greift allein das Per-IP-Limit (fail-open, kein 500).
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    if (HttpMethods.IsPost(ctx.Request.Method)
        && (path.Equals("/api/v1/auth/login", StringComparison.Ordinal)
            || path.Equals("/api/v1/auth/register", StringComparison.Ordinal)))
    {
        ctx.Request.EnableBuffering();
        try
        {
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(
                ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty("email", out var em)
                && em.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var email = em.GetString()?.Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(email)) ctx.Items[AuthEmailKey] = email;
            }
        }
        catch (System.Text.Json.JsonException) { /* kein/kaputtes JSON ⇒ nur IP-Limit */ }
        ctx.Request.Body.Position = 0;   // zurückspulen fürs Endpoint-Model-Binding
    }
    await next();
});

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
    recurring.AddOrUpdate<Wm.Infrastructure.Jobs.MaintenanceJobs>(   // ADR-0076 P3: Vertrags-Rechnungen
        "contract-billing", j => j.RunContractBillingAsync(CancellationToken.None), "0 4 * * *");
    recurring.AddOrUpdate<Wm.Infrastructure.Jobs.MaintenanceJobs>(   // ADR-0076 P9: Ablauf-/Kündigungs-Erinnerung
        "contract-expiry-reminders", j => j.RunContractExpiryRemindersAsync(CancellationToken.None), "0 5 * * *");
    // Z-25: fällige Löschanträge ausführen. Bewusst NACH den anderen Jobs (6 Uhr) — so
    // laufen Rechnungsstellung und Erinnerungen für den letzten Tag noch durch, bevor der
    // Betrieb anonymisiert wird.
    recurring.AddOrUpdate<Wm.Infrastructure.Jobs.MaintenanceJobs>(
        "org-deletions", j => j.RunDueOrgDeletionsAsync(CancellationToken.None), "0 6 * * *");
}

// Stufe-1: Versions-/Kompatibilitäts-Handshake (UNVERSIONIERT, anonym, stabil).
// Clients fragen hier ab, welche API-Version aktiv ist und ab welcher Client-
// Version der Server sie noch bedient.
// §15/§42 — Deployment-Identität. Ohne sie lässt sich beim Blue-Green-Wechsel gar
// nicht FESTSTELLEN, welcher Stand gerade bedient: `docker ps` zeigt nur, dass etwas
// läuft, nicht WAS. `build` und `instance` machen den Wechsel überprüfbar
// (deploy/rollout.sh verifiziert damit nach dem Umschalten) und ein Rollback belegbar.
// Bewusst OHNE Datenbankzugriff: der Endpunkt muss auch dann antworten, wenn die
// Datenbank gerade nicht erreichbar ist — sonst verlöre man die Auskunft genau dann,
// wenn man sie am dringendsten braucht.
var startZeit = DateTimeOffset.UtcNow;
var buildKennung = builder.Configuration["Build:Sha"]
    ?? Environment.GetEnvironmentVariable("WM_BUILD_SHA")
    ?? "unbekannt";
app.MapGet("/api/version", (IConfiguration cfg) =>
    Results.Ok(new
    {
        api = "v1",
        minClient = cfg["Client:MinVersion"] ?? "0.0.0",
        build = buildKennung,
        // Container-Hostname = Container-Id. Unterscheidet blau von grün, ohne dass
        // die Instanz ihre eigene Farbe kennen müsste (die steht im Compose, nicht im Code).
        instance = Environment.MachineName,
        startedAt = startZeit,
    }));

// Liveness: läuft der Prozess? (Docker-HEALTHCHECK, immer ok, kein DB-Zugriff).
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
// Readiness: ist die DB erreichbar? (Deploy-/Smoke-Gate, 503 wenn nicht).
// Zusätzlich das Ausklingen (GracefulDrain): Wer SIGTERM bekommen hat, meldet SOFORT
// „nicht bereit", bedient aber noch weiter. So nimmt der Proxy diese Instanz aus dem
// Lastausgleich, BEVOR sie Verbindungen ablehnt — der rollierende Deploy bleibt für
// den Nutzer unsichtbar. Ohne diese Abmeldung schickt der Proxy bis zu einem
// Prüfintervall lang Anfragen an einen bereits schliessenden Prozess.
app.MapGet("/health/ready", async (Wm.Infrastructure.Persistence.WmDbContext db,
    Wm.Api.Common.GracefulDrain drain, CancellationToken ct) =>
    drain.IsDraining
        ? Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Wird beendet", detail: "Diese Instanz klingt aus (rollierender Deploy).")
        : await db.Database.CanConnectAsync(ct)
            ? Results.Ok(new { status = "ready" })
            : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Nicht bereit", detail: "Datenbank nicht erreichbar."));
app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapUserEndpoints();
app.MapOrgSettingsEndpoints();
app.MapOrgDeletionEndpoints();   // Z-25: Konto-/Betriebslöschung (Store-Pflicht bei Apple und Google)
app.MapCompanyEndpoints();   // D1c: Absenderangaben des Betriebs (admin-only)
app.MapLegalEndpoints();     // A3: Rechtstexte des Betriebs (admin-only)
app.MapAuditEndpoints();
app.MapCustomerEndpoints();
app.MapAssetEndpoints();
app.MapPlanEndpoints();
app.MapTaskEndpoints();
app.MapTechnicianOverviewEndpoints();   // ADR-0051 (④a): Büro-Sicht „Techniker"
app.MapTechnicianMessageEndpoints();    // ADR-0052 (④b): Büro↔Techniker-Nachrichten
app.MapProtocolEndpoints();
app.MapPdfEndpoint();
app.MapDefectEndpoints();
app.MapQuoteEndpoints();   // D1 (ADR-0060): Angebote aus Mängeln
app.MapInvoiceEndpoints();   // D2 (ADR-0063): Rechnungen aus Angeboten
app.MapContractEndpoints();   // ADR-0076: Wartungsverträge
app.MapPortalEndpoints();   // Rollen-Etappe B: Kundenportal (nur Rolle Kunde, rein lesend)
Wm.Api.Reports.ReportsEndpoints.MapReportsEndpoints(app);   // D4 (ADR-0065): Auswertungen
Wm.Api.Inventory.MaterialEndpoints.MapMaterialEndpoints(app);   // D3 (ADR-0066): Lager
app.MapJobEndpoints();
app.MapFeedEndpoints();
app.MapClientErrorsEndpoints();   // FE-L15: anonyme Client-Render-Fehler ins Server-Log
app.MapRescheduleEndpoints();   // ADR-0049: login-loses Verschieben (öffentlich)
app.MapCsvEndpoints();

app.Run();

/// <summary>Für WebApplicationFactory-Integrationstests sichtbar (B6/C5).</summary>
public partial class Program;
