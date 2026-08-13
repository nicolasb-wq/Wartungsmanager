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

## Etappe B (offen, eigenes Vorhaben)

„Kunde" als datenbegrenzter Zugang: sieht ausschließlich Aufträge/Anlagen/Rechnungen des
*eigenen* Kunden-Datensatzes (eigene RLS-Ebene, Endpunkt-Härtung, negative Tests). Bis dahin
ist die Rolle nicht vergebbar — Anlegen/Ändern wird server- und frontendseitig abgewiesen.
