# ADR-0018: App-tauglicher Auth-Transport (Refresh im Body + sichere native Ablage)

Status: akzeptiert (2026-07-21, Multi-Plattform Stufe 2.2) · Bezug: ADR-0007 (Auth-Modell/Refresh-Rotation), ADR-0016 (Offline), ADR-0017 (Capacitor), Stufe-0-Analyse (Auth-App-Befund)

## Kontext
Der Web-Auth-Fluss (B5, ADR-0007) legt den Refresh-Token in ein **HttpOnly-Cookie**
(`Path=/api/v1/auth`, `SameSite=Strict`) — für JS unsichtbar, gegen XSS-Diebstahl
geschützt. Das ist für den Browser goldrichtig, trägt aber in der nativen App nicht:
Der WebView lädt seine Assets von `https://localhost`, die API liegt auf einem
absoluten Host — es gibt **keinen Cookie-Rückweg** zum API-Host. Zudem lebte der
Access-Token nur im RAM; ein Reload im Offline-Zustand loggte aus (dokumentierte
1.3-Grenze), weil der Token-Refresh Netz braucht.

Das war als **Auth-Fluss-Änderung angekündigt** und vom Nutzer freigegeben.

## Entscheidung
Ein **additiver Body-Transport**, ausgewählt per Plattform — dasselbe Auth-MODELL:

1. **Signal:** App-Clients senden `X-Auth-Transport: body`. Nur dann reist der
   Refresh-Token im **Body** (rein zu `/auth/refresh` + `/auth/logout`, raus bei
   `register`/`login`/`refresh` als `AppTokenResponse`). Ohne Header bleibt ALLES
   beim Cookie-Weg — byte-identisch, kein Browser-Verhalten ändert sich.
2. **Kein Leck in den Browser:** Auf dem App-Weg liest der Server den Token
   **ausschließlich aus dem Body, nie aus dem Cookie**. Ein XSS-Skript könnte zwar
   den Header setzen, hat aber keinen Zugriff auf den HttpOnly-Cookie und bekommt
   ihn auch nicht in eine JS-lesbare Body-Antwort gespiegelt. Der Browser erhält den
   Refresh-Token folglich NIE im Body (durch Integrationstest abgesichert).
3. **Sichere Ablage:** Die App hält Refresh- (und für den Offline-Boot auch Access-)
   Token in **iOS Keychain / Android Keystore** (`@aparajita/capacitor-secure-storage`
   8.0.0, Capacitor-8-kompatibel), NICHT in localStorage (Klartext).
4. **Offline-Boot:** Scheitert der Refresh beim Start an einem **Netzfehler**, bootet
   die App aus der sicheren Ablage in die Shell (statt auszuloggen); die Offline-
   Schicht (ADR-0016) arbeitet lokal weiter, bei Reconnect erneuert der Timer/401-
   Pfad. Ein echter **401** (rotiert/widerrufen) verwirft die Sitzung wie bisher.
5. **Modell unverändert:** JWT-Claims, Refresh-**Rotation** und die **Diebstahl-
   Erkennung** (Wiederverwendung eines rotierten Tokens ⇒ alle Tokens des Users
   widerrufen, ADR-0007) laufen im `AuthService` transport-unabhängig — der App-Weg
   erbt sie 1:1 (durch Integrationstest bewiesen). **Mandantentrennung unangetastet.**

## Begründung
- **Additiv statt Umbau:** Der `AuthService` gab schon immer `AuthResult(Access,
  Refresh, Exp)` zurück; nur die Endpoint-Schicht entschied Cookie-vs-Body. Die
  Erweiterung ist deshalb minimal und lässt den bewährten Web-Weg unberührt.
- **Sicherheit bewusst abgewogen:** In der App ist der Refresh-Token dem eigenen
  vertrauenswürdigen WebView zugänglich — Standard-Mobile-Muster, abgesichert durch
  OS-Keystore. Ich bin kein Security-Auditor; für den Produktivbetrieb ist ein
  Pen-Test der App empfehlenswert (Runbook Stufe 2.3).

## Konsequenzen
- **Bewiesen (2.2):**
  - Backend **3 Integrationstests** (App bekommt Refresh im Body und rotiert; der
    Browser-Weg leakt ihn NIE in den Body, sondern setzt den HttpOnly-Cookie; App-
    Refresh ohne Body-Token ⇒ 401). Volle Suite grün: **142 Integration** (139→142),
    **197 Unit**.
  - Frontend **6 Unit-Tests** (Body-Transport gegen gestubbtes fetch: Ablegen,
    Online-Rotation, **Offline-Boot aus der Ablage**, 401-Verwerfen, kein Netz-Call
    ohne Ablage, Logout legt Body-Token vor + leert). Gesamt **85 Vitest**, tsc +
    Build grün. Plugin im nativen Projekt registriert (`cap sync`).
- **Bekannte Grenze / On-Device (Stufe 2.3):** Die tatsächliche Keychain/Keystore-
  Verschlüsselung ist hier (kein Android SDK/Gerät) NICHT auf dem Gerät verifiziert —
  das gehört in den Emulator-/Geräte-Nachweis des Runbooks. Nuance: Reconnect mit
  bereits abgelaufenem Access-Token kann kurz zur Anmeldung führen (Refresh-Token in
  der Ablage bleibt gültig ⇒ nächster Start meldet still wieder an).
