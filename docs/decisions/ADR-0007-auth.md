# ADR-0007: Auth — eigener app_user-basierter Flow, JWT HS256, Refresh-Rotation

Status: akzeptiert (2026-07-13, B5) · Bezug: Vertrag §1 + Entscheidung 2

## Kontext
Der API-Vertrag verlangt Register/Login/Refresh/Logout mit JWT und rotierendem
Refresh-Token als HttpOnly-Cookie. Das Schema ist SQL-first (Migrationen sind
die Wahrheit), RLS erzwingt Mandantentrennung — Login und Refresh laufen aber
VOR jeder Authentifizierung, also ohne Tenant-Kontext.

## Entscheidungen
1. **Kein volles ASP.NET Identity.** Nur `PasswordHasher<AppUser>`
   (Identity-Default: PBKDF2, versioniertes Format) gegen unsere eigene
   `app_user.password_hash`-Spalte. Das Identity-Schema (AspNetUsers …) würde
   mit dem SQL-first-Schema kollidieren und bringt nichts, was wir brauchen.
2. **E-Mail global eindeutig** (`ux_app_user_email_global`, citext).
   Produktentscheidung V1: ein User gehört genau EINER Org — Login per E-Mail
   wäre sonst mehrdeutig. Mehrfach-Zugehörigkeit wäre ein eigenes Feature
   (User↔Org-Verknüpfungstabelle) und ist bewusst NICHT V1.
3. **Anonyme Lookups über GUC-Policies** (Muster aus B4/ICS-Feed):
   `login_email_lookup` und `refresh_token_lookup` sind permissive
   SELECT-Policies über transaktionslokale GUCs (`app.login_email`,
   `app.refresh_lookup`), NULLIF-gehärtet. Dummy-Org (Null-UUID) neutralisiert
   `tenant_isolation`. Kein BYPASSRLS, kein Sonder-Login — die Policy öffnet
   exakt EINE Zeile. Nach dem Lookup wird der Tenant-Scope aus dem GEFUNDENEN
   Datensatz gesetzt, nie aus Request-Daten.
4. **JWT HS256, selbst ausgestellt** (Microsoft.IdentityModel.JsonWebTokens).
   Claims: `sub`, `org` (DIE RLS-Claim), `role`, `email`, `jti`. 15 min
   Lebensdauer, nur im RAM des Frontends. Symmetrisches Secret (≥ 32 Zeichen,
   Prod nur per ENV, Fail-fast beim Start). Asymmetrisch (RS256) lohnt erst,
   wenn ein zweiter Dienst Tokens prüfen muss — YAGNI.
5. **Refresh-Rotation mit Diebstahl-Erkennung.** 256-Bit-Zufallstoken, in der
   DB liegt NUR der SHA-256-Hash. Jeder Refresh widerruft den alten Eintrag
   atomar (`UPDATE … WHERE revoked_at IS NULL`; 0 Zeilen ⇒ paralleler
   Zugriff). Taucht ein widerrufener Token wieder auf ⇒ ALLE Tokens des Users
   widerrufen. Zwei unabhängige Netze: expliziter RevokedAt-Check UND die
   atomare Guard (Mutationstest: erst wenn BEIDE fallen, wird der Test rot).
6. **Cookie-Transport** (Vertrag Entscheidung 2): `wm_refresh`, HttpOnly,
   SameSite=Strict, Path=/api/auth, Secure außerhalb Development. Access-Token
   im Response-Body.
7. **Einheitliche 401** für unbekannt/inaktiv/falsches Passwort — keine
   User-Enumeration. Rate-Limit auf der /auth-Gruppe, bewusst GEKETTET
   (Härtung 2026-07-22, beide Limiter müssen zustimmen): **großzügig pro
   Client-IP** (30/min — bremst Fluten/Credential-Stuffing aus einer Quelle,
   sperrt aber CGNAT-/NAT-Nachbarn nicht gegenseitig aus) **UND eng pro Konto
   (E-Mail, 8/min)** — macht Online-Passwortraten gegen EIN Konto unpraktikabel,
   unabhängig von der Quell-IP (keine Umgehung durch IP-Wechsel). Umgesetzt als
   `GlobalLimiter` + `PartitionedRateLimiter.CreateChained`, weil eine benannte
   Endpoint-Policy nur EINEN Partitionsschlüssel kennt. Die E-Mail wird von einer
   Peek-Middleware VOR dem Limiter aus dem gepufferten Body gelesen (nur
   login/register); fehlt sie (refresh/logout, kaputter Body), greift allein das
   IP-Limit. Setzt korrekte Client-IPs aus `UseForwardedHeaders` voraus.

## Konsequenzen
- Registrierung legt Organization + Admin-User + ersten Refresh-Token in EINER
  Transaktion an; E-Mail-Dublette wird vom Unique-Index abgefangen (→ 409).
- `refresh_token` ist normale RLS-Tabelle (Isolation getestet: SQL A1–A4 +
  EF-Integrationstest); die Lookup-Policies sind die einzigen Ausnahmen.
- Passwort-Reset, E-Mail-Verifikation, weitere User je Org: Folgearbeiten
  (nach C-Phase), Schema dafür bereit.
