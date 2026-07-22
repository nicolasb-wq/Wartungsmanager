# ADR-0024: Web-Offline-Reload (App-Shell-Precache + persistierter Access-Token)

Status: akzeptiert (2026-07-22, Nutzerentscheidung „Access-Token persistieren").
Bezug: kehrt die RAM-only-Härtung aus ADR-0018 GEZIELT FÜRS WEB um. Dateien:
`public/sw.js`, `scripts/inject-sw-precache.mjs`, `refreshStore.ts` (`webSessionStore`),
`httpApis.ts` (`createCookieAuth` + store), `AuthContext.tsx`, `idb.ts` (Store `session`).

## Kontext
Bislang loggte ein VOLLER Reload im Offline-Zustand die Web-App aus (dokumentiert
in ADR-0018, NEXT.md). Zwei Ursachen:
1. **App-Shell:** der handgeschriebene Service Worker precachte nur statische
   Shell-Dateien, NICHT die content-gehashten `/assets/index-XXXX.js/.css`. Nach
   einem Offline-Reload fehlten die Skripte ⇒ leere Seite.
2. **Sitzung:** der Access-Token lebt nur im RAM; `restore()` beim Boot ruft
   `POST /auth/refresh` (braucht Netz + HttpOnly-Cookie). Offline ⇒ `null` ⇒ Login.

## Entscheidung
1. **App-Shell offline (unkritisch):** Ein Post-Build-Schritt
   (`scripts/inject-sw-precache.mjs`) liest die gehashten Entry-Assets aus
   `dist/index.html` und spielt sie in den `PRECACHE` von `dist/sw.js`; die
   Cache-Version wird zu einem Hash dieser Liste (Cache-Bust je Deploy). Bewusst
   OHNE `vite-plugin-pwa` (Projekt-Minimalismus, der SW bleibt handgeschrieben).
2. **Sitzung übersteht den Offline-Reload (Sicherheits-Reversal fürs Web):** Der
   Web-Weg persistiert NUR den kurzlebigen (15-min) **Access-Token** in IndexedDB
   (`webSessionStore`). `createCookieAuth().restore()` bekommt denselben
   Offline-Fallback wie der native Weg: bei `ApiError(0)` aus der Ablage booten
   statt auszuloggen. Der **Refresh-Token bleibt im HttpOnly-Cookie** und wird NIE
   in JS-lesbaren Speicher gelegt. Bei Logout/401 wird die Ablage sofort geleert.
   `loadMe()` läuft über den Read-Cache, damit die Rolle (office/admin) offline
   erhalten bleibt.

## Begründung
- **Nur der Access-Token, nicht der Refresh-Token:** Der Refresh-Token ist die
  langlebige Kredenz — er bleibt unantastbar im HttpOnly-Cookie. Persistiert wird
  nur das 15-min-Fenster.
- **Bewusste XSS-Abwägung (Nutzerentscheidung):** Ein Access-Token in IndexedDB ist
  bei einer XSS-Lücke lesbar — anders als eine reine RAM-Modulvariable (ADR-0018).
  Abgemildert durch: kurze Lebensdauer, sofortiges Leeren bei Logout/401, und dass
  der Refresh-Token gar nicht erreichbar ist. Für die native App gibt es die sichere
  OS-Ablage (Keychain/Keystore); im Browser existiert kein Äquivalent — deshalb ist
  dies ein bewusst akzeptierter, nutzergewählter Trade-off, kein Versehen.
- Verworfen: `vite-plugin-pwa`/Workbox (neue Abhängigkeit für ein gelöstes Problem);
  `localStorage` (identisches XSS-Profil, aber synchron/„sichtbarer" — IndexedDB reiht
  sich in die vorhandene Offline-Schicht ein).

## Konsequenzen
- Der native Weg (ADR-0018) ist UNVERÄNDERT (er hatte den Offline-Boot schon).
- **Bewiesen:** siehe NEXT.md — Build injiziert die gehashten Assets in `dist/sw.js`
  (verifiziert), Unit-Tests (`webSessionStore` + Cookie-`restore()`-Offline-Boot per
  fetch-Stub), Browser-E2E gegen den PROD-Preview (Login → offline → **Reload** →
  Shell lädt + Sitzung bleibt).
- **Offen (bewusst):** kein sicherer Browser-Speicher möglich; wer maximale
  XSS-Härte will, deaktiviert den Web-store (Fallback = altes RAM-only-Verhalten).
