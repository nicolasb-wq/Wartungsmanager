using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Z-25 — Konto- und Betriebslöschung (Variante A), gegen die ECHTE API und eine echte
/// Datenbank.
///
/// Warum das gebaut wurde: Apple (Review Guideline 5.1.1(v)) und Google (User Data policy)
/// verlangen beide die Löschung IN DER APP, wenn die App Kontoerstellung anbietet.
/// „Deaktivieren" genügt ausdrücklich nicht. Das war der letzte Punkt, der eine
/// Store-Einreichung unabhängig von Hardware blockiert hat.
///
/// Die Funktion ist UNUMKEHRBAR, sobald sie ausgeführt ist. Deshalb prüft diese Datei
/// nicht nur den Erfolgsfall, sondern vor allem die Sicherungen: falscher Name, fehlende
/// Rolle, fremder Betrieb, Widerruf innerhalb der Frist, keine vorzeitige Ausführung.
/// </summary>
public sealed class BetriebLoeschenTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<HttpResponseMessage> AntragAsync(HttpClient c, string name)
        => await c.PostAsJsonAsync("/api/v1/org/deletion", new { confirmName = name }, Json);

    private static async Task<JsonElement> StandAsync(HttpClient c)
        => await c.GetFromJsonAsync<JsonElement>("/api/v1/org/deletion");

    /// <summary>Der Betriebsname, wie ihn RegisterAsync anlegt.</summary>
    private const string Betrieb = "API-Testbetrieb";

    [Fact]
    public async Task Antrag_setzt_eine_Frist_von_30_Tagen_und_ist_widerrufbar()
    {
        var (c, _) = await RegisterAsync();

        var vorher = await StandAsync(c);
        Assert.False(vorher.GetProperty("pending").GetBoolean());

        var antrag = await AntragAsync(c, Betrieb);
        Assert.Equal(HttpStatusCode.OK, antrag.StatusCode);
        var body = await antrag.Content.ReadFromJsonAsync<JsonElement>();
        var wirksam = body.GetProperty("effectiveOn").GetDateTime();
        Assert.Equal(30, (wirksam.Date - DateTime.UtcNow.Date).Days);

        var nachher = await StandAsync(c);
        Assert.True(nachher.GetProperty("pending").GetBoolean());

        // Widerruf innerhalb der Frist — der wichtigste Weg zurück.
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.DeleteAsync("/api/v1/org/deletion")).StatusCode);
        Assert.False((await StandAsync(c)).GetProperty("pending").GetBoolean());
    }

    [Fact]
    public async Task Falsch_getippter_Betriebsname_loest_nichts_aus()
    {
        var (c, _) = await RegisterAsync();

        foreach (var falsch in new[] { "", "api-testbetrieb", "API-Testbetrie", "irgendwas" })
        {
            var r = await AntragAsync(c, falsch);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        }
        Assert.False((await StandAsync(c)).GetProperty("pending").GetBoolean());

        // Gegenprobe: mit dem richtigen Namen geht es — sonst wäre nicht belegt, dass die
        // Ablehnung am NAMEN liegt und nicht daran, dass der Endpunkt generell abweist.
        Assert.Equal(HttpStatusCode.OK, (await AntragAsync(c, Betrieb)).StatusCode);
    }

    [Fact]
    public async Task Ein_zweiter_Antrag_wird_abgewiesen_statt_die_Frist_zu_verlaengern()
    {
        var (c, _) = await RegisterAsync();
        (await AntragAsync(c, Betrieb)).EnsureSuccessStatusCode();
        var ersteFrist = (await StandAsync(c)).GetProperty("effectiveOn").GetDateTime();

        var zweiter = await AntragAsync(c, Betrieb);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, zweiter.StatusCode);

        // Entscheidend: die Frist ist unverändert. Ein wiederholter Klick darf sie weder
        // verlängern (Löschung verschleppt) noch verkürzen.
        Assert.Equal(ersteFrist, (await StandAsync(c)).GetProperty("effectiveOn").GetDateTime());
    }

    [Fact]
    public async Task Techniker_und_Buero_duerfen_nicht_loeschen()
    {
        var (admin, _) = await RegisterAsync();

        foreach (var rolle in new[] { "technician", "office" })
        {
            var email = $"{rolle}-{Guid.NewGuid():N}@test.de";
            (await admin.PostAsJsonAsync("/api/v1/users", new
            {
                email, displayName = rolle, role = rolle,
                password = "passwort-123456", weeklyCapacity = (int?)null,
            }, Json)).EnsureSuccessStatusCode();

            var c = Factory.CreateClient();
            var login = await c.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "passwort-123456" }, Json);
            login.EnsureSuccessStatusCode();
            c.DefaultRequestHeaders.Authorization = new("Bearer",
                (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());

            Assert.Equal(HttpStatusCode.Forbidden, (await AntragAsync(c, Betrieb)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.DeleteAsync("/api/v1/org/deletion")).StatusCode);
        }
    }

    [Fact]
    public async Task Der_Antrag_eines_Betriebs_beruehrt_den_anderen_nicht()
    {
        var (a, _) = await RegisterAsync();
        var (b, _) = await RegisterAsync();

        (await AntragAsync(a, Betrieb)).EnsureSuccessStatusCode();

        // B hat DENSELBEN Betriebsnamen (RegisterAsync vergibt ihn fest) — genau deshalb ist
        // dieser Test aussagekräftig: der Name allein darf nichts auslösen, es zählt der Scope.
        Assert.False((await StandAsync(b)).GetProperty("pending").GetBoolean());
    }

    [Fact]
    public async Task Vor_Ablauf_der_Frist_passiert_nichts_danach_wird_anonymisiert()
    {
        var (c, orgId) = await RegisterAsync();

        // Etwas Substanz anlegen, damit die Anonymisierung überhaupt etwas zu tun hat.
        var kunde = await IdAsync(c, "/api/v1/customers",
            new { displayName = "Erika Beispiel", email = "erika@example.de", emailConsent = true });
        await IdAsync(c, $"/api/v1/customers/{kunde}/properties",
            new { label = "Objekt", street = "Musterweg 3", postalCode = "20095", city = "Hamburg" });

        (await AntragAsync(c, Betrieb)).EnsureSuccessStatusCode();

        var heute = DateOnly.FromDateTime(DateTime.UtcNow);
        var dienst = () => Fx.CreateContext(new TenantContext { OrganizationId = orgId });

        // 1. Noch nicht fällig ⇒ der Job darf NICHTS tun. Das ist die Sicherung, die den
        //    Widerruf überhaupt erst wertvoll macht.
        await using (var ctx = dienst())
        {
            var svc = new Wm.Infrastructure.Auth.OrgDeletionService(
                ctx, new TenantContext { OrganizationId = orgId });
            Assert.False(await svc.ExecuteIfDueAsync(heute));
        }
        Assert.True((await StandAsync(c)).GetProperty("pending").GetBoolean());

        // 2. Am Stichtag ⇒ ausgeführt.
        await using (var ctx = dienst())
        {
            var svc = new Wm.Infrastructure.Auth.OrgDeletionService(
                ctx, new TenantContext { OrganizationId = orgId });
            Assert.True(await svc.ExecuteIfDueAsync(heute.AddDays(31)));
        }

        // 3. Ergebnis prüfen: Personenbezug weg, Betrieb als gelöscht markiert.
        //    In einer Transaktion, weil der Tenant-GUC erst beim Tx-Start gesetzt wird —
        //    ohne sie wirft die RLS-Policy („invalid input syntax for type uuid").
        await using (var ctx = dienst())
        {
            await TestData.InTx(ctx, async () =>
            {
                var org = await ctx.Organizations.IgnoreQueryFilters()
                    .SingleAsync(o => o.Id == orgId);
                Assert.Equal("Gelöschter Betrieb", org.Name);
                Assert.True(org.DeletedAt is not null);
                Assert.Null(org.CompanyStreet);
                Assert.Null(org.Iban);
                Assert.False(org.ExternalRemindersEnabled);   // keine Mails aus einem toten Betrieb

                var k = await ctx.Customers.IgnoreQueryFilters().SingleAsync(x => x.Id == kunde);
                Assert.Equal("Gelöschter Kunde", k.DisplayName);
                Assert.Null(k.Email);

                var nutzer = await ctx.Users.IgnoreQueryFilters()
                    .Where(u => u.OrganizationId == orgId).ToListAsync();
                Assert.NotEmpty(nutzer);
                Assert.All(nutzer, u =>
                {
                    Assert.Equal("Gelöschter Nutzer", u.DisplayName);
                    Assert.False(u.IsActive);
                    Assert.EndsWith("@invalid.local", u.Email);
                });
            });
        }

        // 4. Ein zweiter Lauf darf nicht noch einmal zuschlagen (Job läuft täglich).
        await using (var ctx = dienst())
        {
            var svc = new Wm.Infrastructure.Auth.OrgDeletionService(
                ctx, new TenantContext { OrganizationId = orgId });
            Assert.False(await svc.ExecuteIfDueAsync(heute.AddDays(60)));
        }
    }

    [Fact]
    public async Task Betrieb_mit_mehreren_Kunden_wird_vollstaendig_anonymisiert()
    {
        // v2-Fund V2-5: `anonymize_organization` ruft `anonymize_customer` in EINER Transaktion
        // je Kunde auf. Weil jeder Aufruf `CREATE TEMP TABLE _protos ON COMMIT DROP` anlegte
        // (und `ON COMMIT DROP` erst beim Commit greift), warf der ZWEITE Kunde 42P07
        // („relation _protos already exists") und die ganze Löschung rollte zurück. Ein realer
        // Betrieb hat immer mehr als einen Kunden — die Store-/DSGVO-Pflicht-Löschung lief also
        // NIE durch. Der bestehende Test legte nur EINEN Kunden an und verfehlte das.
        //
        // Dieser Test legt DREI Kunden an. Vor der Migration 054 wirft der Lauf (bzw. liefert
        // keine Löschung); mit dem Fix werden alle drei anonymisiert.
        var (c, orgId) = await RegisterAsync();

        var ids = new List<Guid>();
        foreach (var n in new[] { "Erika Beispiel", "Hans Muster", "Petra Probe" })
        {
            var kunde = await IdAsync(c, "/api/v1/customers",
                new { displayName = n, email = $"{Guid.NewGuid():N}@example.de", emailConsent = true });
            await IdAsync(c, $"/api/v1/customers/{kunde}/properties",
                new { label = "Objekt", street = "Musterweg 3", postalCode = "20095", city = "Hamburg" });
            ids.Add(kunde);
        }

        (await AntragAsync(c, Betrieb)).EnsureSuccessStatusCode();

        var heute = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId }))
        {
            var svc = new Wm.Infrastructure.Auth.OrgDeletionService(
                ctx, new TenantContext { OrganizationId = orgId });
            // Muss ECHT durchlaufen (true). Vor dem Fix warf der zweite Kunde 42P07.
            Assert.True(await svc.ExecuteIfDueAsync(heute.AddDays(31)));
        }

        await using (var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId }))
        {
            await TestData.InTx(ctx, async () =>
            {
                var org = await ctx.Organizations.IgnoreQueryFilters().SingleAsync(o => o.Id == orgId);
                Assert.Equal("Gelöschter Betrieb", org.Name);
                Assert.True(org.DeletedAt is not null);

                // ALLE drei Kunden anonymisiert — nicht nur der erste (vor dem Fix wäre höchstens
                // einer durchgekommen, tatsächlich rollte alles zurück).
                foreach (var id in ids)
                {
                    var k = await ctx.Customers.IgnoreQueryFilters().SingleAsync(x => x.Id == id);
                    Assert.Equal("Gelöschter Kunde", k.DisplayName);
                    Assert.Null(k.Email);
                }
            });
        }
    }

    [Fact]
    public async Task Nach_der_Loeschung_ist_keine_Anmeldung_mehr_moeglich()
    {
        var email = $"loesch-{Guid.NewGuid():N}@test.de";
        var (c, orgId) = await RegisterAsync(email);
        (await AntragAsync(c, Betrieb)).EnsureSuccessStatusCode();

        await using (var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId }))
        {
            var svc = new Wm.Infrastructure.Auth.OrgDeletionService(
                ctx, new TenantContext { OrganizationId = orgId });
            Assert.True(await svc.ExecuteIfDueAsync(
                DateOnly.FromDateTime(DateTime.UtcNow).AddDays(31)));
        }

        // Das ist der Punkt, an dem sich „gelöscht" von „umbenannt" unterscheidet.
        var frisch = Factory.CreateClient();
        var login = await frisch.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "passwort-123456" }, Json);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    private static async Task<Guid> IdAsync(HttpClient c, string url, object body)
    {
        var r = await c.PostAsJsonAsync(url, body, Json);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
