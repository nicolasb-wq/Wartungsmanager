# ADR-0058: PLZ-Nähe zweistufig (3-stellig zuerst) (C3)

Status: akzeptiert (2026-07-23, Nutzerwahl „zweistufig: 3-stellig zuerst, 2-stellig
auffüllen"). Bezug: `PlzProximity` + `CustomerRescheduleEfAdapter.GetNearbyDaysAsync`.
Rein Logik — **keine Datenmodell-/Schema-Änderung**, kein neuer Endpoint, kein Geodienst.

## Kontext
Die Nähe-Vorschläge beim login-losen Verschieben (③, ADR-0050) galten „nah", wenn zwei
Objekte dieselbe **2-stellige** Leitregion teilen (z. B. alles mit „20" = Großraum Hamburg).
Das ist grob: Ein Termin am anderen Ende der Leitregion ist kaum „in der Nähe". C3 verfeinert
auf die **3-stellige** Region, ohne Vorschläge zu verlieren.

## Entscheidung
**Zweistufige Nähe** (Nutzerwahl):
- **Stufe 0 (am nächsten):** gleiche engere Region = gleiche ersten **3** Stellen (z. B. „200").
- **Stufe 1 (noch nah):** nur gleiche Leitregion = gleiche ersten **2** Stellen (z. B. „20").
- sonst: nicht nah.

`PlzProximity.Tier(ownPlz, otherPlz)` liefert 0 / 1 / null (rein, unit-getestet). Der Adapter
grobfiltert weiter in der DB auf die 2-stellige Region (schnell), berechnet je Kandidat die
Stufe in-memory, bildet **je Tag die beste Stufe**, wählt die Tage nach **(Stufe, Datum)** —
also 3-stellig-nahe Tage ZUERST, mit 2-stellig-nahen aufgefüllt bis `max` — und gibt die
ausgewählten Tage schließlich **chronologisch** zur Anzeige zurück.

## Begründung
- **Präziser, ohne Lücken.** Reines 3-stellig wäre genauer, brächte aber oft zu wenige
  Vorschläge. „3-stellig zuerst, 2-stellig auffüllen" liefert die besten zuerst und bleibt
  auskunftsfähig — genau die Nutzerwahl.
- **Weiter frei/offline.** Kein Geodienst, keine Nachbar-Tabelle — nur Präfix-Vergleich. Die
  DB-Vorfilterung bleibt auf dem 2-stelligen Präfix (indexfreundlich, kleine Kandidatenmenge),
  die Feinstufe ist reine C#-Rechnung.
- **Anzeige chronologisch.** Ausgewählt wird nach Nähe, gezeigt nach Datum — für den Kunden
  am verständlichsten.

## Konsequenzen / Grenzen (ehrlich)
- **„Nachbarschaft" bleibt Präfix-basiert**, nicht echte Geografie: zwei direkt benachbarte
  Orte mit unterschiedlichem 2-stelligem Präfix gelten weiterhin NICHT als nah (bewusst
  verworfene Option „Nachbar-Leitregionen ±1", weil PLZ nicht sauber sequenziell sind).
- Bei sehr kurzen PLZ (< 3 Stellen) greift automatisch nur Stufe 1 (gleiche Leitregion).
- Reine Priorisierung/Sortierung — die Menge der grundsätzlich „nahen" Tage ändert sich nicht
  gegenüber vorher (2-stellig); nur ihre Reihenfolge/Auswahl unter `max`.

## Test-Nachweis (real ausgeführt)
- **Unit** (`RescheduleTests`, +1): `Tier` — gleiche 3 Stellen ⇒ 0, nur gleiche 2 ⇒ 1, andere
  Leitregion/fehlende PLZ ⇒ null, zu kurz ⇒ Stufe 1 → **215 Unit** grün.
- **Integration** (`CustomerRescheduleAdapterTests`, +1): eigene Region „200"; ein nur
  2-stellig-naher FRÜHER Tag vs. ein 3-stellig-naher SPÄTERER Tag — bei `max=1` gewinnt der
  3-stellig-nahe (spätere), bei genug Platz erscheinen beide chronologisch. Bestehender
  Nähe-Test unverändert grün → **202 Integration**.
- Kein Frontend-Eingriff (die Vorschläge sind reine Datumswerte); API unverändert.
