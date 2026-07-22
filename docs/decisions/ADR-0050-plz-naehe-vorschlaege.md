# ADR-0050: PLZ-Nähe-Vorschläge beim Verschieben (Etappe ③)

Status: akzeptiert (2026-07-22, Nutzerwahl „Postleitzahl/Region — empfohlen, Start").
Bezug: `Domain/Maintenance/Application/CustomerRescheduleService.cs` (`PlzProximity`,
`ICustomerReschedulePort.GetNearbyDaysAsync`), `Infrastructure/Adapters/CustomerRescheduleEfAdapter.cs`,
Frontend `pages/TerminVerschieben.tsx`, `api/mockReschedule.ts`. Ersetzt die schlichten
Werktags-Vorschläge aus ADR-0049 (②a) im Verschiebe-Flow.

## Kontext
Beim login-losen Verschieben (ADR-0049) bekam der Kunde bisher **beliebige Werktage** im
Fälligkeitsfenster vorgeschlagen. Gewünscht (große Vision, Etappe ③): **nur Tage
vorschlagen, an denen ohnehin schon ein Techniker in der Nähe** einen Termin hat — spart
Anfahrt, bündelt Touren. Die Nähe-Logik soll **frei und offline** sein (kein Geodienst).

## Entscheidung
„Nähe" = **gleiche PLZ-Leitregion** (die ersten `PlzProximity.RegionPrefixLength = 2`
Stellen der Postleitzahl, z. B. „20" = Großraum Hamburg). Die Vorschläge sind genau die
Tage im Fenster `[MinDate, DueUntil]`, an denen in **derselben Region** bereits ein
**terminierter/bestätigter** Termin (mit `ScheduledStart`) einer **anderen** Aufgabe der Org
liegt — aufsteigend, ohne Duplikate, höchstens 6.

- **Reine Region-Funktion** `PlzProximity.RegionOf(plz)` (getrimmt; null bei zu kurz/leer)
  — unit-getestet, im Domänencode.
- **Port** `GetNearbyDaysAsync(taskId, from, to, max)`: der EF-Adapter läuft im aus der
  Aufgabe abgeleiteten Org-Scope (dieselbe Zwei-Transaktions-Absicherung wie GetView),
  bestimmt die PLZ-Region der Aufgabe und filtert nahe, terminierte Termine im Fenster
  (`PostalCode.StartsWith(region)` → LIKE). Kein Treffer / keine PLZ ⇒ leere Liste.
- **Strikt Nähe, kein Werktags-Fallback:** Gibt es keine nahe Tour, werden **keine** Chips
  gezeigt — der Kunde wählt frei per Datumsfeld (das Fenster begrenzt weiter). Bewusst, statt
  irreführend „freie" Werktage vorzuschlagen, an denen niemand in der Nähe wäre.

## Begründung
- **PLZ-Region ist der frei/offline-Start**, den der Nutzer gewählt hat: keine Geokodierung,
  keine Fremd-API, kein Datenschutz-Zusatzrisiko — nur ein String-Präfix-Vergleich in SQL.
- **Nur terminierte/bestätigte Termine zählen.** Ein „scheduled"-Termin bedeutet, dass
  tatsächlich jemand hinfährt; offene (due) Aufgaben sagen nichts über Anwesenheit aus.
- **Keine eigene Aufgabe, keine stornierten.** `t.Id != taskId` und Status-Filter halten die
  Vorschläge sauber (eine Aufgabe ist nicht „nah zu sich selbst").
- **Grob als Start, sauber gekapselt.** 2-stellige Region ist bewusst weit; die Konstante
  `RegionPrefixLength` und die Kapselung in `PlzProximity` erlauben eine spätere
  Verfeinerung (3 Stellen, Nachbar-Regionen-Tabelle) **ohne** Flow-/Contract-Änderung.

## Konsequenzen / Grenzen (ehrlich)
- **PLZ-Präfix ≈ Nähe, nicht = Nähe.** Zwei Orte mit „20…" können 40 km auseinander liegen;
  angrenzende Regionen (20/21/22 = Hamburg-Umland) gelten als NICHT nah. Für den Start
  akzeptiert; Etappe ③+ kann eine Nachbar-Regionen-Tabelle nachrüsten.
- **„Tag" = UTC-Kalendertag** des `ScheduledStart` (die App speichert UTC, keine TZ-Infra).
  Bei Terminen kurz vor Mitternacht (lokal) kann der abgeleitete Tag um eins abweichen —
  dasselbe Verhalten wie der ICS-Feed; dokumentiert, für DE-Zeitzone praktisch irrelevant.
- Zwei getrennte Adapter-Aufrufe je Seitenaufruf (GetView + GetNearbyDays), jeder mit
  eigener Org-Scope-Ableitung — bewusst, Korrektheit vor dem Einsparen einer Lookup-Query.

## Test-Nachweis
- Unit (`RescheduleTests`): `PlzProximity.RegionOf` (2-stellig, getrimmt, zu kurz/leer ⇒ null,
  20 ≠ 80). → 211 Unit.
- Integration (`CustomerRescheduleAdapterTests`): `GetNearbyDaysAsync` liefert NUR gleiche
  Region im Fenster, terminiert, dedupliziert + sortiert (nah/selber-Tag/anderer-Tag vs.
  andere-Region/nach-Fenster/storniert); leer ohne PLZ. Endpoint-Test: der View zeigt genau
  den Nähe-Tag (20144), nicht den fernen (80331). → 188 Integration.
- Frontend: Portal zeigt „Wir sind ohnehin in Ihrer Nähe am …"; leere Liste ⇒ Hinweis +
  freies Datumsfeld. E2E `reschedule-portal-e2e` grün; 160 Vitest, tsc+Build grün.
