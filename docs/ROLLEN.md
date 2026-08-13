# Rollen & Rechte

Sechs Rollen (Produktkonzept). Etappe A ist umgesetzt: die fünf internen Rollen sind
scharfgeschaltet, „Kunde" folgt in Etappe B (eigene Datenbegrenzung).

## Berechtigungs-Matrix

| Bereich | Administrator | Geschäftsführer | Disponent | Büro | Monteur |
|---|:---:|:---:|:---:|:---:|:---:|
| **Systemverwaltung** (Benutzer, Audit, DSGVO, Kill-Switch, Org-Einstellungen) | ✓ | – | – | – | – |
| **Verkauf/Faktura** (Angebote, Rechnungen, Offene Posten, Mahnwesen, Verträge) | ✓ | ✓ | – | ✓ | – |
| **Planung/Disposition** (Einsatzplan, Techniker, Terminieren, Bulk) | ✓ | ✓ | ✓ | ✓ | – |
| **Stammdaten** (Kunden, Anlagen – bearbeiten) | ✓ | ✓ | ✓ | ✓ | lesen¹ |
| **Auswertungen, Lager** | ✓ | ✓ | ✓ | ✓ | – |
| **Feldarbeit** (Aufgaben, Protokolle, Mängel, Heute) | ✓ | ✓ | ✓ | ✓ | ✓ |

¹ Monteur = heutiger „Techniker" (unverändert). Erweiterter Lese­zugriff auf Stammdaten
ist als separate iOS-Aufgabe 3+4 geparkt und **nicht** Teil dieser Etappe.

## Umsetzung

Die Rechteprüfung ist **serverseitig** maßgeblich (`backend/src/Wm.Api/Program.cs`), drei
Policies bilden die Matrix ab:

| Policy | Rollen |
|---|---|
| `admin` (Systemverwaltung) | Administrator |
| `billing` (Verkauf/Faktura) | Administrator, Geschäftsführer, Büro |
| `office` (Tagesgeschäft) | Administrator, Geschäftsführer, Disponent, Büro |
| *(alle eingeloggten)* — Feldarbeit | jede Rolle (`RequireAuthorization()`) |

Das Frontend spiegelt das nur zur Anzeige (`isAdmin` / `canBill` / `isOffice` in
`AuthContext`, `lib/roles.ts`). Eine abweichende UI-Freigabe führte nur zu einem 403 am
Server, nie zu echtem Zugriff.

## Additiv & rückwärtskompatibel

- DB-Strings der drei bestehenden Rollen bleiben unverändert (`admin`/`office`/`technician`);
  Anzeige-Namen sind Administrator/Büro/Monteur. **Keine Datenmigration** — Migration 057
  erweitert nur die CHECK-Bedingung um die drei neuen Werte.
- Bestehende Nutzer behalten exakt ihre Rechte: „Büro" ⊇ altes „office", „Administrator" ⊇
  altes „admin". Die neuen Rollen (Geschäftsführer, Disponent) sind schlicht zusätzlich
  vergebbare Optionen.

## Etappe B — „Kunde" (Backend umgesetzt, Frontend-Portal folgt)

Datenbegrenzter Zugang: ein Kunden-Login sieht ausschließlich Daten des *eigenen* Kunden.

**Umgesetzt (Backend, getestet):**
- `app_user.customer_id` (Migration 058) mit Invariante `kunde ⟺ customer_id gesetzt` und
  „1 Login = 1 Kunde" (Unique-Index). JWT trägt den Kundenbezug als Claim `cust`.
- Kundenportal `/api/v1/portal/*` (Policy `portal`, nur Rolle Kunde, rein lesend):
  `/portal/me` (eigener Kontakt), `/portal/invoices` (eigene Rechnungen). Jede Query
  begrenzt hart auf die `customer_id` aus dem JWT.
- **Sicherheitsnetz:** Die Standard-Autorisierung schließt die Rolle Kunde generell aus
  (viele Feldarbeits-Endpunkte sind org-, aber nicht kundengescoped) — nur Portal + `/me`
  heben das gezielt auf. Ein Kunde kommt an KEINE Büro-/Faktura-/Admin-/Feld-Flächen.
- Kundenzugang anlegen: verlangt einen gültigen, noch nicht verknüpften Kunden (422/404/409).
- Isolationstests: Kunde A sieht nie Kunde B; kein Seitenausgang; kein Mandantenbruch.

**Frontend (umgesetzt):**
- Eigene, schmale **Portal-Oberfläche** (`KundePortal`): Kontakt + eigene Rechnungen mit den
  vier Zuständen (Laden/Fehler/leer/Daten). Rollen-Routing in `App.tsx`: Rolle Kunde bekommt
  das Portal statt der Büro-Shell.
- Kunde in der Benutzerverwaltung **vergebbar** (Einstellungen) mit Pflicht-**Kundenauswahl**;
  `portalApi` real + mock; Vitest für die Portal-Darstellung.

**Offen (Folgeschritte):**
- Weitere Portal-Sichten: eigene Aufträge/Anlagen (Join `task → plan → asset → property →
  customer`), eigene Dokumente/Protokolle.
- Konzept-Nav im Portal (mehrere Bereiche) statt Einzelseite.
