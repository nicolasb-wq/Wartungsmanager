# NEXT.md — Roadmap bis zur arbeitsfähigen Software (Stand: 2026-07-14)

> Vollständige Session-Historie: `docs/NEXT-archiv-2026-07-09.md`

## Verifizierter Ist-Stand (in DIESER Session selbst getestet, nicht übernommen)
- ✅ **Beleg per E-Mail (A2)** (2026-07-25, ADR-0069): Angebote UND Rechnungen lassen sich als
   **PDF im Anhang per E-Mail** an die Kundschaft senden — Knopf „Per E-Mail senden" auf beiden
   Detailseiten öffnet ein Panel mit **vorbelegtem, bearbeitbarem** Empfänger/Betreff/Text
   (Nutzerwahl). **Testmodus** leitet wie bei den Erinnerungen an die **Betriebsadresse** um
   (`[TESTMODUS]`-Betreff), sonst geht es an die Kunden-E-Mail (Empfänger leer ⇒ hinterlegte
   Kundenadresse; fehlt beides ⇒ 422). Baut auf B8 (Mail) + D1b/D2b (PDF) auf; der Anhang wurde am
   `OutgoingMail`/`SmtpMailTransport` nachgerüstet (multipart), neuer `DocumentMailService`,
   `POST /quotes|invoices/{id}/email` (office-only) mit Audit `quote|invoice.emailed`. **Keine
   Datenmodell-Änderung** (Versand übers Audit-Protokoll; Detail-DTOs += `customerEmail` fürs
   Vorbelegen). Bewusst **ohne Einwilligungs-Schranke** (gezieltes 1:1-Zusenden des eigenen Belegs,
   kein Massenversand). **Ehrliche Grenze:** echtes Ausliefern in Prod braucht **SMTP-Zugangsdaten**
   (bis dahin Logging-Fallback); kein Sende-Verlauf je Beleg, keine Empfangsbestätigung; „Ich bin
   kein Anwalt". **Bewiesen:** +4 Integration (Testmodus-Umleitung mit echt gerendertem %PDF-Anhang;
   ohne Testmodus an Kunden-E-Mail; kein Empfänger→422; leerer Betreff→422) → 240 Integration; tsc+
   Build grün, **190 Vitest** (+3 `documentEmail`); **Browser-E2E** `rechnung-email-e2e.mjs`
   (Rechnung öffnen → senden → Erfolgsmeldung „Testmodus → Betriebsadresse") grün, in `run-all-e2e.sh`.
- ✅ **Rechtstexte (A3)** (2026-07-25, ADR-0068): neuer Einstellungen-Abschnitt „Rechtstexte" —
   **Impressum, Datenschutzerklärung, AGB** als frei bearbeitbare Langtexte (admin-only). „Vorlage
   einfügen" erzeugt einen deutschen Textbaustein und **befüllt bekannte Betriebsangaben**
   (Firmenname/Anschrift/Kontakt/USt-IdNr.), Lücken bleiben als `[Platzhalter]`. **Impressum +
   Datenschutz erscheinen zusätzlich auf der login-losen Kunden-Terminseite** (dort gehören sie
   rechtlich hin) — über die bereits im Org-Scope gejointe `RescheduleView`, ohne neuen anonymen
   Endpoint/Slug/RLS-Policy; AGB nur intern. Datenmodell: `organization` += `legal_impressum`/
   `legal_datenschutz`/`legal_agb` (Migration 039, **vorab angekündigt**, Spalten wie ADR-0062, kein
   neues Aggregat). `PUT/GET /org/legal` admin-only mit Audit `org.legal_changed`. **Ehrliche
   Grenze: Ich bin kein Anwalt** — Vorlagen sind Starthilfe, keine Rechtsberatung (in der UI
   vermerkt); außer der Terminseite keine öffentliche Rechtstexte-Seite; kein Versionsverlauf.
   **Bewiesen:** +4 Integration (leer→setzen→lesen, AGB-Whitespace→null; fremde Org 0; 401;
   Durchstich Impressum/Datenschutz auf `/reschedule/{token}`, AGB nicht) → 236 Integration; 238
   Unit; tsc+Build grün, **187 Vitest** (+4 `legalTemplates`); **Browser-E2E** `rechtstexte-e2e.mjs`
   (Betriebsangaben → Vorlage einfügen → speichern → `GET /org/legal` enthält „§ 5 DDG"/„20095
   Hamburg", AGB null) grün, in `run-all-e2e.sh`.
- ✅ **Material auf Rechnung/Angebot (D3b, schließt D3 + die Belegkette ab)** (2026-07-25,
   ADR-0067): auf einer Entwurfs-Rechnung „+ Material aus Lager" → Artikel als Position
   (Beschreibung + **Verkaufspreis**, Menge editierbar); beim **Stellen** der Rechnung bucht jede
   Material-Position automatisch einen **Lager-Abgang** (Bewegung „consumption", Notiz „Rechnung
   Nr. N") — Entwürfe/Bearbeiten fassen den Bestand nicht an, verworfene Entwürfe bewegen nichts.
   Abgang **ohne Negativ-Sperre** (Material real verbraucht; Zählfehler per Korrektur). Angebot:
   Material übernimmt nur Beschreibung+Preis (kein Abgang). Datenmodell: `invoice_line` +=
   `source_material_id` (Migration 038, **vorab angekündigt**). Geteilter `MaterialPicker`.
   **Ehrliche Grenze:** Storno bucht (noch) nicht zurück (manuell per Korrektur); kein Reservieren
   im Entwurf. **Bewiesen:** +1 Integration (Bestand 20 → Rechnung Material Menge 3 → Entwurf 20 →
   Stellen bucht −3 → Bestand 17, consumption „Rechnung Nr.") → 232 Integration; tsc+Build grün,
   183 Vitest; **Browser-E2E** `material-rechnung-e2e.mjs` (Artikel 10 → freie Rechnung → Material
   übernehmen → stellen → Bestand 9, Abgang −1) grün, in `run-all-e2e.sh`.
- ✅ **Lager / Materialverwaltung (D3a)** (2026-07-25, ADR-0066): neue Büro-Seiten Lager + Detail.
   **Artikel** mit Bestand, **Mindestbestand** (Nachbestell-Warnung „nachbestellen"), **Einkaufs-
   + Verkaufspreis**. **Bestandsbewegungen** (Zugang/Abgang/Korrektur, append-only Historie);
   der Bestand wird beim Buchen transaktional fortgeschrieben. **Abgang unter 0 wird abgewiesen**
   (422). Artikel werden **ausgemustert** (aktiv=false) statt gelöscht; Bearbeiten ändert nur die
   Stammdaten, nie den Bestand. Datenmodell: neue Tabellen `material`/`material_movement`
   (Migration 037, RLS; material kein DELETE, movement append-only; Mengen numeric(12,2), Geld
   Cent) — **vorab angekündigt**. **Kein Bezug zu Rechnungen in D3a** (Nutzerwahl mit Verknüpfung
   → das ist Folge **D3b**: Material in Angebot/Rechnung übernehmen, Abgang bucht automatisch).
   **Ehrliche Grenze:** kein Lieferanten-/Bestellwesen, keine Chargen/Serien/Mehrlager, kein
   Lagerwert. **Bewiesen:** +4 Integration (anlegen→Zugang→Abgang→zu-viel-422→Liste-isLow;
   Bearbeiten ohne Bestandsänderung; fremde Org 0; 401; Schema 27 Entitäten) → 231 Integration;
   tsc+Build grün, 183 Vitest; **Browser-E2E** `lager-e2e.mjs` (Artikel „nachbestellen" → Zugang 10
   → Bestand 10, Warnung weg) grün, in `run-all-e2e.sh`.
- ✅ **Auswertungen (D4)** (2026-07-25, ADR-0065): neue Büro-Seite mit **Jahres-Kennzahlen** über
   die vorhandenen Belege (**keine Datenmodell-Änderung**). Alle vier (Nutzerwahl): **Umsatz**
   (bezahlte Rechnungen, mit Monatsbalken), **Offene Posten** (gestellt/unbezahlt + überfällig),
   **Angebots-Erfolgsquote** (angenommen/abgelehnt + offenes Volumen), **Wartungen & Mängel**
   (erledigte Protokolle + offene Mängel). **Jahr umschaltbar** (←/→, Zukunft gesperrt); „Aktuell"-
   Kacheln (Momentanwert) und „Jahr n"-Kacheln getrennt dargestellt. Ein Read-Endpoint
   `GET /reports/yearly?year=` (office-only), **live aggregiert, kein Cache**; Geld über dieselbe
   `QuoteMath`. **Ehrliche Grenze:** In-Memory-Aggregation (für Betriebsgröße unkritisch); Umsatz =
   bezahlte Rechnungen (Ist-Prinzip), **keine Buchhaltung/Gewinn**; Demo-Mock zählt erledigte
   Wartungen nicht mit (→ 0). **Bewiesen:** +3 Integration (gemischter Datensatz → alle Kennzahlen
   exakt: Umsatz 11900 im März, offen 29750/überfällig 5950, Angebote 1/1/1 + Vol. 35700, 1 Wartung,
   1 Mangel; fremde Org 0; 401) → 227 Integration; tsc+Build grün, 183 Vitest; **Browser-E2E**
   `auswertung-e2e.mjs` (bezahlte Rechnung → Seite zeigt 119,00 € Jahresumsatz; Jahr umschaltbar)
   grün, in `run-all-e2e.sh`.
- ✅ **Rechnung als PDF (D2b, schließt D2 ab)** (2026-07-25, ADR-0064): die Bildschirm-Rechnung aus
   D2a ist als **PDF herunterladbar** (Knopf auf der Rechnungs-Detailseite). Gleiche Chromium-
   Pipeline wie Protokoll-/Angebots-PDF. Zeigt Absender, Empfänger, **Rechnungsnummer, Rechnungs-
   datum, Fälligkeit**, Positionen/Summen (§ 19-Hinweis bei Kleinunternehmer), einen **Zahlungs-
   hinweis mit Bankverbindung** (bzw. Dankestext bei bezahlt) und Steuer-IDs im Fuß. **Entwurf →
   Wasserzeichen ENTWURF, storniert → STORNIERT.** Endpoint `GET /invoices/{id}/pdf` office-only,
   fremd/unbekannt → 404 (RLS); **kein Cache** (Beleg veränderlich → frisch rendern, keine neue
   Tabelle). **Ehrliche Grenze:** kein Versand (Download), kein Logo; **„Ich bin kein Anwalt"** —
   § 14-Pflichtangaben/echte Storno-Rechnung mit Steuerberater. **Bewiesen:** +6 Unit (Stempel/
   Datum/Bankhinweis/bezahlt/Escaping/Summen) → 238 Unit; +3 Integration gegen ECHTES Chromium
   (PDF 200 %PDF/>1000 B, unbekannt 404, 401) → 224 Integration; tsc+Build grün, 183 Vitest;
   **Browser-E2E** `rechnung-e2e.mjs` erweitert (Knopf lädt echtes ~41-KB-PDF `%PDF-`) grün.
- ✅ **Rechnungen am Bildschirm (D2a, eröffnet die Belegkette Rechnung)** (2026-07-25, ADR-0063):
   aus einem **angenommenen Angebot** (Knopf „Rechnung erstellen" → Positionen/MwSt übernommen)
   ODER **frei** für einen Kunden (Seite „Rechnungen"). Neue Seiten Rechnungen + Detail (Büro-only).
   **Fortlaufende Nummer erst bei „Gestellt"** (rechtlich sauber, lückenlos) — samt **Rechnungs-
   datum** und **Fälligkeit** (= Datum + Zahlungsziel); „Bezahlt" setzt das Zahldatum; „Storniert"
   aus Entwurf/Gestellt. Positionen nur im Entwurf editierbar; ohne Positionen nicht stellbar;
   Angebot nur einmal abrechenbar. **Zahlungsangaben vollständig** (Nutzerwahl): Zahlungsziel-
   Standard + **Bankverbindung (IBAN/BIC/Bank)** in den Betriebsangaben (fürs Rechnungs-PDF in D2b).
   Datenmodell: neue Tabellen `invoice`/`invoice_line` (Migration 036, RLS, kein DELETE auf
   `invoice`, Nummer NULL-bar); `organization` += `next_invoice_number`/`default_payment_term_days`/
   `iban`/`bic`/`bank_name` (**vorab angekündigt**). Summen über dieselbe `QuoteMath` wie das
   Angebot. **Kein PDF in D2a** (Folge D2b). **Ehrliche Grenze:** kein Mahnwesen/keine Teilzahlung;
   **„Ich bin kein Anwalt"** — § 14-Pflichtangaben/Storno-Ausgestaltung mit Steuerberater. **Bewiesen:**
   +3 Unit (StateMachine) → 232 Unit; +6 Integration (aus Angebot→gestellt Nr.1/Datum/Fälligkeit→
   bezahlt; Sprung 422; gestellt-editieren 409; nicht-angenommen 422; nur-einmal 422; leer-stellen
   422; Cross-Org; 401) → 221 Integration; tsc+Build (streng) grün, 183 Vitest; **Browser-E2E**
   `rechnung-e2e.mjs` (angenommenes Angebot → Rechnung 476,00 € → gestellt #1 fällig +14 T → bezahlt;
   Serverwahrheit paid/47600 Cent/alle Datumsangaben) grün, in `run-all-e2e.sh`.
- ✅ **Betriebsangaben (Absender) fürs Angebots-PDF (D1c)** (2026-07-25, ADR-0062): schließt die
   ehrliche Grenze aus D1b — das PDF trägt jetzt einen **echten Absender**. Neuer Admin-Abschnitt
   „Betriebsangaben" unter Einstellungen (Anschrift, Telefon, E-Mail, USt-IdNr., Steuernummer);
   erscheinen im PDF-Kopf (Anschrift/Kontakt) und -Fuß (Steuer-IDs), **nur was gesetzt ist**,
   HTML-escaped. Datenmodell: `organization` += 7 optionale Spalten (Migration 035, **vorab
   angekündigt**). **Eigener Endpoint** `GET/PUT /org/company` (admin-only, org-scoped) statt
   die OrgSettings zu überladen; leere Eingaben → null; E-Mail grob geprüft (ein „@"). **Ehrliche
   Grenze:** kein Logo; **„Ich bin kein Anwalt"** — welche Pflichtangaben ein Angebot/eine
   Rechnung tragen muss und der § 19-Wortlaut gehören mit dem Steuerberater abgestimmt; E-Mail-
   Prüfung bewusst grob. **Bewiesen:** +1 Unit (Absenderblock: Kopf/Fuß, nur-gesetzt, escaped,
   teilweise) → 229 Unit; +4 Integration (Default leer→setzen→lesen mit Trim→null, ungültige
   E-Mail 422, fremde Org 0, 401) → 215 Integration; tsc+Build grün, 183 Vitest; **Browser-E2E**
   `angebote-e2e.mjs` erweitert (Absender per API gesetzt → PDF rendert mit Kopf/Fuß, ~49 KB
   `%PDF-` statt ~44 KB) grün. **GitHub:** ab dieser Sitzung wird nach jedem Increment auf
   `nicolasb-wq/Wartungsmanager` (master) gepusht (löst die ZIP-Übergabe ab).
- ✅ **Angebot als PDF (D1b)** (2026-07-25, ADR-0061): das Bildschirm-Angebot aus D1 ist jetzt
   als **PDF herunterladbar** (Knopf auf der Angebots-Detailseite). Nutzt dieselbe erprobte
   Pipeline wie das Protokoll-PDF (HTML-Vorlage in der Domäne → headless Chromium über die
   Node-Brücke). **Jederzeit abrufbar; Entwürfe tragen ein sichtbares Wasserzeichen „ENTWURF"**
   (Default-Wahl), ab „Gesendet" ohne. Summen kommen **doppelt-deckungsgleich** über dieselben
   `QuoteMath`-Funktionen wie Repo/Frontend; Geld deutsch formatiert; alle Nutzertexte
   HTML-escaped (Dokumentfälschung/SSRF-Schutz). **Bewusst ohne Cache** (Entwurf veränderlich →
   frisch rendern, keine neue Tabelle/Migration). Endpoint `GET /quotes/{id}/pdf` office-only,
   fremd/unbekannt → 404 (RLS). **Ehrliche Grenze:** Absenderblock schlank (Betriebsname +
   Empfänger, noch keine volle Betriebsadresse/USt-IdNr. — kleiner Folgeschritt); kein Logo;
   **„Ich bin kein Anwalt"** — Pflichtangaben/§ 19-Wortlaut mit Steuerberater abstimmen.
   **Bewiesen:** +8 Unit (FormatEuro/GermanQuantity/ENTWURF/MwSt-vs-§19/Summen/Escaping/SSRF/
   Betreff-Notiz) → 228 Unit; +4 Integration gegen ECHTES Chromium (PDF 200 %PDF/>1000 B,
   unbekannt 404, fremde Org 404, 401) → 211 Integration; tsc+Build (streng) grün, 183 Vitest;
   **Browser-E2E** `angebote-e2e.mjs` erweitert (Knopf lädt echtes 44-KB-PDF `%PDF-` über die
   API) grün.
- ✅ **Angebote aus Mängeln (D1, eröffnet Block D)** (2026-07-25, ADR-0060): der Betrieb kann
   aus einem offenen Mangel auf der Seite „Chancen" per Knopf ein **Angebot** erzeugen (Büro-only).
   Positionen `Menge × Einzelpreis` (Geld in ganzen Cent, kaufmännische Rundung), Kunde aus der
   Mangelkette abgeleitet, Mangel wechselt dabei `offen → angeboten`. **MwSt** als Org-Vorgabe
   (Standard 19 %, einstellbar) + **Kleinunternehmer-Schalter** (§ 19 UStG ⇒ ohne MwSt), beim
   Erstellen als Schnappschuss ins Angebot kopiert. **Fortlaufende Nummer** je Betrieb; **Status**
   Entwurf→Gesendet→Angenommen/Abgelehnt (Zustandsautomat, Positionen nur im Entwurf editierbar).
   Neue Tabellen `quote`/`quote_line` (Migration 034, RLS+FORCE, kein DELETE auf `quote`);
   `organization` += `next_quote_number`/`quote_tax_rate_percent`/`small_business`. **Kein PDF/
   kein Versand in D1** (Nutzerwahl — PDF ist Folge D1b). **Ehrliche Grenze:** internes
   Bildschirm-Dokument; keine Rabatte/Einheiten je Position; Kleinunternehmer-Hinweistext gehört
   aufs spätere PDF (**„Ich bin kein Anwalt"** — mit dem Steuerberater abzustimmen); Positionen-
   Speichern ersetzt alle Zeilen (kein Zeilen-Diff). **Bewiesen:** Rechenlogik doppelt+deckungs-
   gleich (Backend `QuoteMath` + Frontend `lib/money.ts`, gleiche Rundung/Testfälle); +5 Unit
   (QuoteMath/StateMachine) → 220 Unit; +Integration (Erstellen-aus-Mangel netto 2000/MwSt 380/
   brutto 2380, Sprung-422, Bearbeiten-409, ohne-Kunde-422, Cross-Org, 401) → 207 Integration;
   +4 Vitest (money) → 183 Vitest; tsc+Build (streng) grün; **Browser-E2E** `angebote-e2e.mjs`
   (echtes Chromium: Mangel→Angebot #1→150,00 €→Live-Brutto 178,50 €→gesendet; Serverwahrheit
   Status `sent`/17850 Cent/Mangel angeboten) grün, in `run-all-e2e.sh` aufgenommen.
- ✅ **Einsatzplan „wer hat wann was" (C4, schließt Block C ab)** (2026-07-23, ADR-0059):
   neue Büro-Seite (office-only) mit Raster Techniker × Tage, **umschaltbar Woche/Tag**, plus
   eigene **„Nicht zugewiesen"-Zeile** für terminierte Aufgaben ohne Techniker (Nutzerwahl).
   Navigation ←/Heute/→; heutiger Tag hervorgehoben; Termine je Tag nach Uhrzeit. **Rein
   Frontend, kein neuer Endpunkt/Schema** — reine Sicht auf `tasksApi.list()` (hat schon
   technicianId/scheduledStart/Kunde/Anlage/Ort) + technicians, offline über den Read-Cache.
   Rasterlogik rein in `lib/dispatch.ts` (unit-getestet). **Ehrliche Grenze:** nur-lesen
   (Umterminieren/Zuweisen bleibt in „Aufgaben"; kein Drag&Drop); Tag nach lokaler Zeit.
   **Bewiesen:** +4 Vitest (Gruppierung/Sortierung/Nicht-zugewiesen/leer/unbekannt) → 179
   Vitest; Playwright-Smoke (Raster + Woche/Tag-Umschalter + Navigation) grün; tsc+Build grün.
- ✅ **PLZ-Nähe zweistufig (C3)** (2026-07-23, ADR-0058): die Nähe-Vorschläge beim login-losen
   Verschieben (③) werden feiner — statt nur der 2-stelligen Leitregion („20") zählt zuerst die
   engere **3-stellige** Region („200"). `PlzProximity.Tier` liefert die Stufe (0 = 3-stellig
   nah, 1 = nur 2-stellig nah, null = nicht nah); der Adapter wählt Tage nach (Stufe, Datum) —
   3-stellig-nahe zuerst, mit 2-stellig-nahen aufgefüllt — und zeigt sie chronologisch. Rein
   Logik, **keine Schema-/Frontend-Änderung**, weiter frei/offline (nur Präfix-Vergleich, kein
   Geodienst). **Ehrliche Grenze:** „Nachbarschaft" bleibt präfix-basiert (zwei Nachbarorte mit
   verschiedenem 2-stelligem Präfix gelten weiter NICHT als nah — bewusst verworfene ±1-Option).
   **Bewiesen:** +1 Unit (Tier-Stufen) → 215 Unit; +1 Integration (bei max=1 gewinnt der
   3-stellig-nahe spätere Tag gegen den nur 2-stellig-nahen früheren) → 202 Integration.
- ✅ **Auslastung gegen Soll-Kapazität (C2)** (2026-07-23, ADR-0057): die Techniker-Übersicht
   zeigt statt eines relativen Balkens eine echte Auslastung — geplante Termine der nächsten
   7 Tage gegen eine **Soll-Kapazität in Terminen/Woche** („12/15 diese Woche · 80 %", über
   100 % = überbucht in Warnfarbe). Nutzerwahl: **pro Techniker mit Standardwert.** Migration
   033: `organization.default_weekly_capacity` (Default 15, CHECK 1–200) + optional
   `app_user.weekly_capacity` (leer ⇒ Standard). Effektiv = eigener Wert oder Standard.
   Einstellbar unter „Einstellungen → Versand" (Org-Standard) und je Techniker in der
   Benutzerverwaltung. API additiv erweitert (`capacityPerWeek`/`defaultWeeklyCapacity`/
   `weeklyCapacity`). **Ehrliche Grenze:** „diese Woche" = rollierende nächste 7 Tage (nicht
   Kalenderwoche); keine Stunden/Dauer (bewusst — kein Dauer-Modell). **Bewiesen:** +2
   Integration (Standard greift / eigener Wert überschreibt / 422 bei 0) → 201 Integration;
   214 Unit; tsc+Build; 175 Vitest; Playwright-Smoke der Techniker-Seite grün.
- ✅ **Nachrichten-Lesestand pro Nutzer (C1)** (2026-07-23, ADR-0056): behebt, dass bei
   MEHREREN Büro-Nutzern der Erste, der einen Techniker-Verlauf öffnet, alle als gelesen
   quittierte — die anderen bekamen nie ihren „neu"-Hinweis. Neu: ein Lesestand JE (Verlauf,
   Nutzer) (Tabelle `technician_message_read`, Wasserstands-Zeitstempel) statt der globalen
   `read_at`-Spalte (die entfällt; UPDATE-Recht auf `technician_message` entzogen ⇒ reines
   Append). Ungelesen = Nachrichten anderer nach dem eigenen Lesestand; Büro-Badge rechnet
   pro Büro-Nutzer. **API/Frontend unverändert** (nur die Bedeutung wird pro Nutzer korrekt).
   **Ehrliche Grenze:** bei der Migration gehen alte Lesestände verloren (einmal „ungelesen"
   bis jeder öffnet); das Pro-Nachricht-Häkchen bleibt grob („jemand hat gelesen"). **Bewiesen:**
   +1 Integration (zwei Büro-Nutzer: A liest → A 0 / B weiter 1) → 199 Integration; Schema
   21 Entities inkl. `technician_message_read`; 214 Unit; API-Build grün.
- ✅ **Wartungs-Dokumentationsfotos offline-fähig (Etappe ⑤b)** (2026-07-23, ADR-0055):
   holt die in ⑤ bewusst online-only gelassenen Fotos auf dieselbe Offline-Pipeline wie die
   Mangelfotos — ein im Funkloch aufgenommenes Foto liegt durabel als Blob in IndexedDB +
   Outbox-Eintrag und lädt beim Reconnect hoch (mit Positions-Reconciliation, falls das
   Protokoll offline gestartet wurde). Neue Outbox-Arten `wphoto`/`wphoto-delete`; vier
   Dekorator-Methoden im `offlineProtocol.ts`; die Sektion „Fotos zur Wartung" nutzt jetzt
   `offlineProtocols`. **Eigentlicher Fehler (teuer, deshalb genannt):** offline zunächst
   funktionslos — nicht die Offline-Schicht, sondern React Querys Default `networkMode: 'online'`
   PAUSIERT Query+Mutation offline; die Komponente hatte das projektübliche `networkMode: 'always'`
   an Liste/Upload/Löschung vergessen. Nebenbei: `[role=dialog]`-Einschränkung der Mangelfoto-
   E2E-Selektoren (die Seite trägt seit ⑤ zwei Datei-Inputs). **Bewiesen:** +6 Vitest
   (Round-Trip, freies Teil, lokale/Server-Löschung, Reconciliation mit/ohne Teil) → 175 Vitest;
   neuer E2E `offline-wphoto-e2e` gegen echte DB+API GRÜN, Mangelfoto-E2Es weiter GRÜN;
   tsc+Build grün.
- ✅ **Sprache → Text beim Protokollieren (Etappe ⑥, schließt die Vision ①–⑥ ab)**
   (2026-07-22, ADR-0054): der Techniker spricht die Beschreibung ins Mikrofon (Web Speech
   API, browser-nativ, kostenlos), der Text landet im Feld. „🎤 Diktieren"-Knopf an der
   Mangelbeschreibung + der Bemerkung; fehlt die Browser-API, wird der Knopf ausgeblendet
   (Graceful-Hide, kein Bruch). Dünner testbarer Vertrag `lib/speech.ts`
   (`createDictation`/`isSpeechSupported`/`appendTranscript`, Factory injizierbar). **Ehrliche
   Grenze:** Verfügbarkeit browserabhängig (Chrome/Edge/Android-WebView ja, Firefox nein,
   iOS-Safari eingeschränkt); Chrome schickt die Audiodaten durch einen Google-Dienst
   (Plattform-Verhalten) — datenschutzrechtlich im Produktivbetrieb prüfen (ich bin kein
   Anwalt). Kein Server-seitiges STT (bewusst, frei/offline-Wahl). **Bewiesen:** 5 Vitest
   (`speech.ts` via Fake-Recognizer, ohne echte API) → 169 Vitest; Playwright-Smoke (Knopf
   sichtbar bei vorhandener API); tsc+Build grün.
- ✅ **Fotos vor Ort der Wartung/dem Teil zuordnen (Etappe ⑤)** (2026-07-22, ADR-0053):
   Dokumentationsfotos je Wartung, zuordenbar zu einem **Prüfpunkt (Teil aus der Liste) ODER
   einem freien Teil ODER ohne Teil** (Kunde/Wartung ergeben sich aus dem Protokoll).
   Erweitert die Foto-Pipeline (022/025) von „nur Mangelfoto am Prüfpunkt": Migration 031
   `protocol_photo += protocol_id (NOT NULL, Backfill) + part_label`; Freeze-Trigger auf
   `protocol_id` umgestellt (deckt jetzt item-lose Fotos ab, DSGVO-Bypass bleibt); die
   Anonymisierung löscht Fotos jetzt je Wartung (auch ohne Teil — können PII enthalten),
   Audit-Redaktion (027) unverändert. Neue Endpunkte `POST/GET/GET{id}/DELETE
   /protocols/{id}/photos` (multipart file + itemId?/partLabel?, 5-MB-Deckel). Frontend:
   „Fotos zur Wartung"-Sektion im Protokoll (Kamera, Teil-Auswahl/Freitext, Thumbnails).
   **Ehrliche Grenze (in ⑤):** war ONLINE-only — inzwischen mit ⑤b (ADR-0055) auf dieselbe
   Offline-Outbox wie die Mangelfotos gehoben. **Bewiesen:** +2 Integration (Zuordnung/
   Auslieferung/Löschen/404, Freeze 409 item-los) + GDPR (Löschung je Wartung + Audit weiter
   grün) → 198 Integration; 2 Vitest (Mock) → 164 Vitest; Playwright-Smoke der Sektion;
   214 Unit, tsc+Build grün.
- ✅ **Büro↔Techniker-Nachrichten (Etappe ④b)** (2026-07-22, ADR-0052, ERSTE neue Tabelle der
   Vision): Verlauf je Techniker, BEIDE Richtungen, optionaler Termin-Bezug. Migration 030
   `technician_message` (RLS/Tenant, GRANT ohne DELETE). Richtung + Lesestatus abgeleitet
   (sender==technician; `read_at` quittiert Gegenseite ⇒ „ungelesen"-Zähler beidseitig).
   Büro (office) `GET/POST /technicians/{id}/messages`, Techniker (self) `GET/POST /me/messages`
   + `/me/messages/unread-count`. Termin-Bezug wird vor dem Insert auf Org-Sichtbarkeit geprüft
   (kein Fremd-Leak) ⇒ 422; leerer Text ⇒ 422; fremder Techniker ⇒ 404. Frontend: Büro sendet
   aus der Techniker-Karte (Verlauf + „X neu"-Badge), Techniker hat eine rollen-eigene Seite
   „Nachrichten". **Ehrliche Grenze:** `read_at` ist EIN Zeitstempel je Nachricht (bei mehreren
   Büro-Nutzern markiert der Erste „gelesen" für alle) — für den Pilot ok; keine Push/Mail bei
   neuer Nachricht. **Bewiesen:** 5 Integration (beide Richtungen, Quittung, Zähler, Termin-Bezug/
   422, Fremd-Org 404, 401) + SchemaMapping auf 20 Entities → 196 Integration; Mock-Vitest →
   162 Vitest; Playwright-Smoke des Büro-Chats + responsive-E2E grün; 214 Unit, tsc+Build grün.
- ✅ **Techniker-Übersicht fürs Büro (Etappe ④a)** (2026-07-22, ADR-0051): neuer office-only
   „Techniker"-Bereich — je aktivem Techniker Auslastung, zugeordnete Kunden und vergangene/
   kommende Termine. Read-only Aggregation OHNE Schema-Änderung; die Zählregeln liegen zentral
   in `TechnicianWorkload.Compute` (wie WeeklyDigest), das SQL ist ein org-gescopeter Grobfilter.
   Auslastung bewusst **relativ** (Balken = upcoming/max über alle Techniker) statt einer
   erfundenen Kapazitätszahl. Nav-Eintrag nur fürs Büro/Admin (`isOffice`); Bottom-Tabs
   `min-w-0`, damit der 8. Eintrag auf dem Handy nicht überläuft. **Bewiesen:** 4 Unit
   (`TechnicianWorkload`) → 214 Unit; 3 Integration (Aggregation über HTTP, strikt org-scoped,
   401 ohne Auth) → 191 Integration; 1 Vitest (Mock) + Playwright-Smoke der Seite +
   responsive-E2E grün, 161 Vitest, tsc+Build grün.
   - **Große Vision ①–⑥ vollständig umgesetzt.** Optionale Folge-Etappen: ⑤b Wartungs-Fotos
     offline-fähig; pro-Nutzer-Lesespur für Techniker-Nachrichten; absolute Techniker-Kapazität.
- ✅ **PLZ-Nähe-Vorschläge beim Verschieben (Etappe ③)** (2026-07-22, ADR-0050): der Kunde
   bekommt im Verschiebe-Portal nur noch Tage vorgeschlagen, an denen ohnehin schon ein
   Techniker in **seiner PLZ-Region** (erste 2 PLZ-Stellen, „Leitregion") einen terminierten
   Termin hat — spart Anfahrt. Frei/offline, kein Geodienst: reine `PlzProximity.RegionOf`
   + eine `GetNearbyDaysAsync`-Query (gleiche Region, terminiert/bestätigt, im Fenster, ohne
   die eigene/stornierte, dedupliziert). **Strikt Nähe, kein Werktags-Fallback:** keine nahe
   Tour ⇒ keine Chips, der Kunde wählt frei (das Portal zeigt einen Hinweis). Grob als Start,
   die Präfix-Länge ist eine Konstante (später auf 3 Stellen/Nachbar-Regionen verfeinerbar
   ohne Flow-Änderung). **Ehrliche Grenze:** PLZ-Präfix ≈ Nähe (angrenzende Regionen gelten
   als nicht nah); „Tag" = UTC-Kalendertag wie beim Feed. **Bewiesen:** 1 Unit (`PlzProximity`)
   → 211 Unit; 2 Adapter-Tests (`GetNearbyDaysAsync`: Region/Fenster/Status/Dedup, leer ohne
   PLZ) + aktualisierter Endpoint-Test (nur Nähe-Tag vorgeschlagen) → 188 Integration; Portal
   relabelt + Leer-Zustand, E2E grün, 160 Vitest, tsc+Build grün.
- ✅ **Verschiebe-Link in der Erinnerungs-Mail (Etappe ②b)** (2026-07-22, ADR-0049): die
   Staffel-Erinnerung (ADR-0048) trägt jetzt den personalisierten login-losen Verschiebe-Link
   je Aufgabe. `RescheduleLink.For(base, taskId, secret)` baut `{base}/termin/{token}` (rein/
   testbar); die öffentliche Basis-URL kommt aus `App:PublicBaseUrl` (die Mail entsteht im Job
   OHNE HTTP-Request; Prod-Default `https://${WM_DOMAIN}`, Dev-Fallback Vite-Dev). **Leer ⇒
   kein Link** (fail-safe, nie ein localhost-/kaputter Link beim Kunden). `QueuedNotification`
   trägt die `RelatedTaskId`; der `EmailSender` hängt den Link NUR an `customer_reminder*`-
   Vorlagen (generische Mails + Mails ohne Aufgabe bleiben linkfrei). Token = derselbe wie im
   Portal (ein Secret, ein Verfahren). **Bewiesen:** 1 Unit (`RescheduleLink`) → 210 Unit;
   3 Integration (`EmailSenderLinkTests`) + `SmtpMailTransportTests` (Link im echten SMTP-Body)
   → 186 Integration; Build grün.
- ✅ **Login-loses Termin-Verschieben (Portal, Etappe ②a)** (2026-07-22, ADR-0049): der Kunde
   nennt OHNE Anmeldung über einen signierten Link (`/termin/:token`) einen Wunschtermin —
   der Wunsch ist ein REQUEST, das Büro bestätigt ihn (Badge „📅 Kundenwunsch" in der
   Aufgabenliste). Muster wie der ICS-Feed: HMAC-Token (`RescheduleToken`, 2-teilig, teilt
   das Feed-Secret) + RLS-Lookup-Policy (Migration 029) + Adapter in ZWEI Transaktionen
   (Erst-Suche org-übergreifend, dann Anzeige im abgeleiteten Org-Scope). Öffentliche
   Endpunkte `GET/POST /reschedule/{token}` außerhalb der Auth (404 ohne Detail, 422 mit
   Grund), pro-IP rate-limited; Caddy proxyt `/reschedule/*`, die SPA-Seite liegt getrennt
   unter `/termin/*`. Vorschläge vorerst schlichte Werktage (Etappe ③ ersetzt sie durch
   PLZ-Nähe). **Gefundener + behobener Bug:** in EINER Transaktion blieb `app.current_org`
   die Null-UUID → JOINs leer → 404 trotz gültigem Token; mit direktem Adapter-Test isoliert.
   **Bewiesen:** 7 Unit (Token/Fenster) → 209 Unit; 4+3 Integration (Endpoint + Adapter-
   Direkttest) → 183 Integration; 4 Frontend-Vitest (HTTP-Client-Ursprung/422 + Mock-Parität)
   → 160 Vitest; E2E `reschedule-portal-e2e` (login-los, wählen+absenden+Bestätigung); tsc+Build grün.
   - **Nächste Etappen (offen):** ④b Techniker-Nachrichten („Rechnung mitnehmen"),
     ⑤ Foto→Teil/Wartung zuordnen, ⑥ Sprache→Text (Web Speech API).
- ✅ **Staffel-Erinnerungen (einstellbar, Standard 7/2/1)** (2026-07-22, ADR-0048, Etappe ①
   der großen Kunden-Vision): statt EINER Erinnerungsmail jetzt mehrere Stufen je Betrieb
   frei wählbar (Migration 028, `reminder_lead_days_list int[]`). Der Planer feuert je Stufe
   genau eine Mail über einen eigenen Template-Namen (`customer_reminder:N`) — der Dedup-
   Index trägt das bereits, KEIN Schema-Umbau. Aneinander grenzende Fenster ⇒ höchstens eine
   Stufe je Aufgabe pro Lauf (keine Bündelung, Nachhol-Fähigkeit). Org-Einstellung „Vorlauf"
   ist eine Liste (Eingabe „7, 2, 1"); Backend + Frontend normalisieren identisch (1–5
   Stufen, je 1–90 Tage). **Bewiesen:** 3 Planer-Unit-Tests (Staffel/Fenster/Dedup), 202
   Unit; Integration (OrgSettings-Liste/422, Default {7,2,1}, Reminder-Lauf), 176 Integration;
   8 Frontend-Vitest (`parseLeadDays`), 156 Vitest, tsc+Build+axe grün.
   - **Nächste Etappen (offen):** ② Termin-Verschieben per Mail-Link (Kunde ohne Login),
     ③ PLZ-Nähe-Vorschläge, ④ Techniker-Übersicht+Nachrichten, ⑤ Foto→Teil, ⑥ Sprache→Text.
- ✅ **Kalender-Abo per Ein-Klick-Button** (2026-07-22, ADR-0047): statt roher Feed-URL +
  „Kopieren" jetzt drei Buttons **Google / Outlook / Apple**, die direkt in den Abo-Dialog
  des jeweiligen Kalenders führen (Apple via `webcal://`, Google via `render?cid`, Outlook
  via OWA-`addsubscription`). Reine, testbare Linkbildung `calendarSubscribeLinks`; die rohe
  Adresse + „Kopieren" bleibt als ausklappbarer Rückfall (anderer Kalender / Outlook
  geschäftlich). **Grenze (ehrlich):** Google/Outlook holen den Feed serverseitig → die
  Feed-URL muss öffentlich erreichbar sein (Prod-Domain; `localhost` in der Demo nicht).
  **Bewiesen:** 5 Vitest (`calendarSubscribeLinks`), 148 Vitest gesamt, tsc+Build grün,
  axe-Pass grün (Einstellungen mit den neuen Buttons gescannt).
- ✅ **iOS-Hülle vorbereitet** (2026-07-22, ADR-0046, Schwester zu ADR-0017 Android):
  `@capacitor/ios@8.4.2` installiert, `ios`-Block in `capacitor.config.ts`
  (`contentInset:'never'` → Insets trägt das CSS, ADR-0045), iOS-Skripte (`cap:sync`,
  `cap:sync:ios`, `cap:open:ios`), Runbook `docs/IOS-RELEASE.md`. Der App-Code war schon
  iOS-tauglich (`isNativePlatform()` deckt beide Plattformen, Secure-Storage → iOS-Keychain,
  Backend-CORS erlaubt `capacitor://localhost` bereits) — es fehlte nur die Hülle.
  **Ehrlich:** `cap add ios` + Xcode-Archive-Build + Signierung laufen NUR auf einem Mac
  (kein macOS/Xcode im Container); Web-/Config-Seite ist vorbereitet + beweisbar. **Bewiesen:**
  `npx cap ls` liest die Config mit ios-Block fehlerfrei, tsc + Build grün.
- ✅ **Geräte-Tauglichkeit: Safe-Area + responsive Shell** (2026-07-22, ADR-0045):
  Computer/Tablet/Handy gleichermaßen — im Browser, als PWA und in der nativen Hülle. Die
  Shell schaltet bei `md` (768px) zwischen Seiten-Sidebar (Tablet/Desktop) und Bottom-Tabs
  (Handy). Neu: **Safe-Area-Insets** (`env(safe-area-inset-*)` via `calc()`) für
  Sidebar/Main/Bottom-Tabs — die fixierten Tabs saßen zuvor auf iPhone/notched Tablets
  unter der System-UI. **Bewiesen:** Browser-E2E `responsive-e2e` (Handy 390 / Tablet 820 /
  Desktop 1280: korrekte Nav je Größe + kein horizontaler Overflow Δ=0px), Build enthält
  alle vier Safe-Area-Insets, 143 Vitest, tsc+Build grün, axe-Pass grün. In die gesammelte
  Suite aufgenommen.
- ✅ **Voller Testlauf grün** (2026-07-22, `run-all-tests.sh` als Kapstein): ALLE Ebenen
  in EINEM Lauf bestanden — SQL-Suite, .NET-Integration (175), .NET-Unit (199),
  Frontend-Typecheck, Vitest (143), gesammelte E2E (**15 E2E**: kernpfad, 8 Offline-Slices
  inkl. batch-schedule/assign, gdpr-pdf, photo, offline-reload, a11y).
- ✅ **Bulk-Zuweisen („Nur zuweisen") offline-fähig** (2026-07-22, ADR-0044, schließt die
  letzte Online-only-Aktion der Aufgaben-Batch-Leiste): die Task-Outbox trägt jetzt zwei
  kinds — `reschedule` (Slot+Techniker) und `assign` (nur Techniker) — mit EINEM Schlüssel
  je Aufgabe (LWW kind-übergreifend). `offlineTasks.bulkAssign` schreibt offline je Aufgabe
  einen assign-Eintrag; der Auto-Sync spielt sie nach. Das Overlay spiegelt die
  Server-Semantik exakt (due/postponed → scheduled OHNE Slot). **Bewiesen:** 4 Vitest
  (Overlay due→scheduled; offline→Outbox→Reconnect; LWW erst-zuweisen-dann-terminieren;
  online direkt), 143 Vitest gesamt, tsc+Build grün, Browser-E2E `offline-assign-e2e` (2
  fällige Aufgaben offline zuweisen → 2 durable Outbox-Einträge → Reconnect → beide
  scheduled+Techniker ohne Slot → Outbox leer), in die gesammelte Suite aufgenommen.
- ✅ **Wochen-Digest-Vorschau für Admins** (2026-07-22, ADR-0043): `POST
  /jobs/weekly-digest/preview` (admin, RLS) rendert den internen Montags-Digest der eigenen
  Org — Kennzahlen (überfällig/fällig/unbestätigt/Retention) + Betreff + Text — OHNE zu
  senden. `WeeklyDigestService.PreviewAsync` teilt sich `ExecuteAsync(send)` mit `RunAsync`
  (ein Renderpfad, kann nicht divergieren); `DigestResult` trägt jetzt Subject+Body. In
  „Einstellungen → Versand" ein Knopf „Wochen-Digest-Vorschau" (zeigt Betreff+Text, „es
  wird nichts gesendet"). Read-only ⇒ nicht auditiert. **Bewiesen:** Unit (Preview rendert
  Text inkl. Retention-Zeile, sendet NICHT), 199 Unit; Integration (Admin: Zahlen+Body mit
  überfälliger Aufgabe + Retention-Kandidat, Techniker 403), 175 Integration; Frontend
  Mock-Parität + durchstich-Assertion, 139 Vitest, tsc+Build grün, axe-Pass grün.
- ✅ **DSGVO-Auskunft (Art. 15) auch als PDF** (2026-07-22, ADR-0042, ergänzt ADR-0029):
  `GET /customers/{id}/export.pdf` (admin, auditiert) liefert denselben personenbezogenen
  Datenbestand wie der JSON-Export, aber als menschenlesbares, ausdruckbares A4-PDF —
  gerendert über DIESELBE HTML→PDF-Brücke wie das Protokoll-PDF (kein zweiter Renderer).
  Neue reine Vorlage `CustomerExportHtmlDocument` (voll HTML-escaped ⇒ keine
  Dokumentfälschung; keine Foto-Binärdaten ⇒ kein SSRF). Kundenakte bietet nun „Auskunft
  als PDF" + „als JSON". **Bewiesen:** Backend-Unit (HTML: Sektionen/PII, Foto als ZAHL,
  Escaping, keine externen Ressourcen), Integration (`export.pdf` → echtes `%PDF` gegen
  Chromium, fremde Org 404, Techniker 403), 173 Integrationstests grün; Frontend
  Mock-Parität + 139 Vitest, tsc + Build grün. **Nachgereicht (2026-07-22):** Browser-E2E
  `gdpr-pdf-e2e` beweist den UI-Download-Flow (Admin → Kundenakte → „Auskunft als PDF" →
  200/application/pdf/attachment + echte `%PDF`-Bytes), in die gesammelte Suite aufgenommen.
- ✅ **Wochen-Digest mit Datenaufbewahrungs-Zeile** (2026-07-22, ADR-0041, macht die
  Retention-Pflicht aus ADR-0035 zum Push): der montägliche interne Digest zeigt jetzt
  „🗂 N gelöschte Kunden zur Datenaufbewahrung fällig (Anonymisierung ausstehend)", sobald
  soft-gelöschte Kunden die Frist überschreiten und noch PII tragen. `HasContent`
  schließt die Zahl ein (Retention-Rückstand ist NICHT „grüner Bereich"). Die Zählung
  nutzt exakt dieselbe Regel wie der Retention-Bericht; die Frist steht nun zentral im
  Domänen-Record `RetentionPolicy` (Default 10 J.), den Endpoint UND Digest teilen.
  **Bewiesen:** Unit (neuer Digest-Fall: 2 fällige ⇒ RetentionDue==2 + Zeile + kein
  „grüner Bereich"), 198 Unit-Tests grün; Integration (`MessagingAdapterTests`: Adapter
  zählt 0 → nach „vor 11 J. gelöscht" 1 → bei Frist 20 J. wieder 0), `RetentionTests`
  (Endpoint auf `RetentionPolicy` umgestellt) grün.
- ✅ **Sammel-/Batch-Terminierung offline-fähig** (2026-07-22, ADR-0040, schließt die
  letzte Online-only-Lücke der Terminierung): mehrere fällige Aufgaben lassen sich im
  Funkloch in EINEM Rutsch einem Techniker als lückenlose Anschlusstermine zuweisen.
  `offlineTasks.bulkSchedule` reicht online direkt an den Server durch; offline füllt es
  die BESTEHENDE Task-Outbox (ADR-0033) mit je einer Position pro Aufgabe, zeigt sie
  optimistisch als terminiert und spielt sie beim Reconnect einzeln nach — kein neuer
  Endpoint, keine Migration, keine zweite Outbox. **Bewiesen:** 2 Vitest (offline →
  Outbox+optimistisch+Reconnect; online → direkt), 138 Vitest gesamt, tsc + Build grün,
  Browser-E2E `offline-batch-schedule-e2e` (3 fällige Aufgaben offline → „3 terminiert" +
  3 durable Outbox-Einträge → Reconnect → alle `scheduled` mit Slots 08:00/09:00/10:00 →
  Outbox leer), in die gesammelte Suite aufgenommen.
- ✅ **Globaler Offline-/Sync-Indikator im App-Shell** (2026-07-22, ADR-0039): ein
  persistenter `role="status"`-Hinweis ganz oben im `<main>` — also auf JEDER Seite
  hinter Auth — zeigt den app-weiten Zustand statt nur der drei Insel-Banner auf
  Aufgaben/Protokoll/Kundenakte. `useOfflineStatus()` summiert die `pending`-Zahlen ALLER
  drei Outboxen (Protokolle ADR-0018, Anlagen ADR-0023, Tasks ADR-0033) und liest den
  Online-Zustand; der Text („Offline — N Änderungen warten auf Verbindung" / „N
  Änderungen werden synchronisiert …" / „Offline — zwischengespeicherter Stand") steckt
  in der reinen, testbaren Funktion `offlineStatusText`; online+leer ⇒ ausgeblendet.
  **Bewiesen:** 4 Vitest (`offlineStatusText`: null bei online+leer; Sync-Text; Offline
  mit/ohne ausstehende; Singular/Plural inkl. „wird"/„wartet"), 136 Vitest gesamt, tsc +
  Build grün, gesammelte E2E-Suite **12 grün** (Shell-Änderung ohne Regression).
- ✅ **Retention-Reminder auf der Übersicht** (2026-07-22, ADR-0038, schließt die
  ADR-0035-Grenze „nie hingeschaut"): ein admin-only Hinweis auf der Landeseite zeigt
  fällige Datenaufbewahrungs-Kandidaten („N Kunden … zur Datenaufbewahrung fällig →
  Einstellungen"), gespeist aus `retentionCandidates` (nur für Admins abgefragt).
  Schlanke präsentationale `RetentionNotice`-Komponente (`role="status"`). **Bewiesen:**
  3 Vitest via echtem Client-Render (leer bei 0, Hinweis+Link bei >0, Singular), 132
  Vitest gesamt, tsc + Build grün, Übersicht bleibt a11y-sauber.
- ✅ **Einzel-Terminieren offline** (2026-07-22, ADR-0037, schließt die ADR-0033-Grenze
  „Erst-Terminieren bleibt online" für den Einzel-Pfad): eine FÄLLIGE Aufgabe lässt
  sich per Klick terminieren — auch im Funkloch. Per-Zeile-Button jetzt auch für
  `due`/`postponed` („Terminieren", sonst „Umterminieren"); Techniker-Liste
  offline-lesbar (`cachedTechnicians`). Reuse: dieselbe `offlineTasks`-Outbox + der
  Reschedule-Endpoint (der `due → scheduled` schon konnte) — kein neuer Endpoint, keine
  Migration. **Bewiesen:** Backend via bestehende `TaskRescheduleTests`, 129 Vitest
  (+1 Mock-Parität), Browser-E2E `offline-schedule-e2e` (fällige Aufgabe offline
  terminieren → durabel in `taskOutbox` → Reconnect → Server `scheduled`); gesammelte
  E2E-Suite **12 grün**.
- ✅ **Globaler ErrorBoundary** (2026-07-22, ADR-0036): kein weißer Bildschirm mehr bei
  unerwartetem Render-Fehler. Klassischer Boundary (getDerivedStateFromError +
  componentDidCatch) umschließt in `main.tsx` den ganzen Baum; zeigt eine bedienbare
  Ausweichansicht (`role="alert"`, „Erneut versuchen"/„Neu laden") + die (durch die
  Offline-Outboxen gedeckte) Zusicherung, dass unsynchronisierte Daten lokal bleiben.
  Fängt bewusst nur Render-/Lifecycle-Fehler (Event/async decken die Query-Zustände).
  **Bewiesen:** 3 Vitest via ECHTEM Client-Render (neue devDependency `jsdom`, weil
  renderToStaticMarkup Boundaries nicht anwendet) — Render-Throw → Ausweichansicht;
  128 Vitest gesamt, tsc + Build grün.
- ✅ **Datenaufbewahrung / Retention** (2026-07-22, ADR-0035, Nutzerwahl „soft-gelöscht
  nach 10 J., Bericht + Admin-Bestätigung"): Art. 5(1)(e) Speicherbegrenzung.
  `GET /customers/retention-candidates` (admin, RLS) listet soft-gelöschte Kunden mit
  `deleted_at` älter als die Frist (Default 10 J., `Retention:CustomerYears`), die noch
  PII tragen (Sentinel `display_name ≠ 'Gelöschter Kunde'`); der Admin stößt die
  Anonymisierung je Kandidat über den bestehenden `POST /{id}/anonymize` an (kein
  stiller Massen-Löschlauf). Einstellungen-Sektion „Datenaufbewahrung" mit Liste +
  Anonymisieren-Button je Zeile.
  - **Grenzen (bewusst):** manuell angestoßen (kein Automatik-Job); „Ich bin kein
    Anwalt" zur Frist/Erfüllung. **Bewiesen:** **166 Integration** (+3 `RetentionTests`:
    nur lange-gelöscht-nicht-anonymisiert fällig, org-gescopet, admin-only 403), **125
    Vitest** (+1), 197 Unit, tsc + Build grün.
- ✅ **Screenreader-/Tastatur-Durchgang Kernflows** (2026-07-22, ADR-0034, ergänzt den
  axe-Pass um das, was axe NICHT prüft):
  - **Umschalt-Buttons ansagbar:** Ergebnis (✓ OK/! Mangel/n. a.) + Schweregrad tragen
    jetzt `aria-pressed` + `role="group"`-Label — die Auswahl war zuvor nur farblich.
    Laufzeit belegt: `aria-pressed` springt beim Klick false→true.
  - **Live-Regions:** „Lädt …" (App-Boot, Protokoll, Kunden, Kundenakte, Einstellungen)
    und „Gespeichert ✓" sind jetzt `role="status"`; Mangel-Textarea bekam ein
    `aria-label`. (Protokoll-SyncBanner + Formularfehler nutzten bereits role=alert/status.)
  - **Grenze:** code-/DOM-basiert, kein menschlicher Hörtest (NVDA/VoiceOver bleibt
    wünschenswert). **Bewiesen:** 124 Vitest, tsc + Build grün, axe-Pass weiter grün
    (11 Ansichten × hell+dunkel), Laufzeit-Check der aria-pressed-Toggles.
- ✅ **Umterminieren offline-fähig** (2026-07-22, ADR-0033, hebt ADR-0026-Grenze auf):
  eine terminierte Aufgabe lässt sich im Funkloch umterminieren.
  - **Aufgaben-Liste offline-lesbar:** jetzt über `cachedTaskList` + `networkMode:
    'always'` (+ Offline-Hinweis) — war zuvor die einzige offline leere Kernliste.
  - **Reschedule-Outbox** (`offlineTasks.ts`, idb-Store `taskOutbox`, DB v6): offline
    queued (LWW je Aufgabe), optimistisches Overlay + „⏳ wird synchronisiert"; App-
    weiter Auto-Sync (online-Event + 15 s) flusht mit. **Konflikt-Nachlauf:** lehnt
    der Server beim Sync ab (DB-Netz 017), wird das im Aufgaben-Banner gemeldet
    (offline gibt es keinen Sofort-Konflikt).
  - **Grenze:** nur Umterminieren (Erst-Terminieren bleibt online); Konflikt beim Sync
    = Offline-Umtermin verworfen, Nutzer entscheidet neu.
  - **Bewiesen:** **124 Vitest** (+5: Overlay/LWW/Sync/Konflikt), Browser-E2E
    `offline-reschedule-e2e` (offline umterminieren → durabel in `taskOutbox` →
    Reconnect → Server hat den neuen Slot → Outbox leer), tsc grün. In die gesammelte
    E2E-Suite aufgenommen.
- ✅ **Top-Level-Testrunner** (2026-07-22, ADR-0032, `run-all-tests.sh`): EIN Kommando
  fährt ALLE Ebenen seriell (SQL-Suite, .NET-Integration, .NET-Unit, tsc, Vitest,
  gesammelte E2E) und meldet eine Gesamt-Übersicht. Seriell ist erzwungen — SQL-Suite,
  Integration und E2E legen je die DB `wartungsmanager` neu an. `SKIP_E2E=1` für
  schnelle Läufe. **Bewiesen:** voller Durchlauf **GRÜN** über alle Ebenen (SQL,
  Integration 163, Unit 197, tsc, Vitest 119, E2E 10/10).
- ✅ **Security-Review neue Flächen** (2026-07-22, ADR-0031): gezielte Durchsicht der
  neuen Endpoints (anonymize/export/reschedule) + Rate-Limit-Config + Audit-Redaktion.
  - **Hauptbefund behoben:** `reschedule` (neu) UND `bulk-schedule` (Altbestand)
    setzten `assigned_user_id` OHNE Org-Prüfung des Technikers. Da der FK auf die
    GLOBALE `app_user`-Tabelle zeigt und der Überlappungs-Constraint org-übergreifend
    ist, war ein **Cross-Org-Terminkonflikt-Orakel** möglich (fremder Kalender per
    „Konflikt ja/nein" abfragbar). Fix: beide Endpoints prüfen den Zieltechniker jetzt
    org-gescopet (`TechnicianExistsAsync`) ⇒ unbekannt/fremd = 422, bevor ein Slot
    berührt wird. **Bewiesen:** **163 Integration** (+1: erfundener GUID ⇒ 422, echter
    Techniker fremder Org ⇒ 422, Aufgabe unverändert).
  - **Unauffällig:** anonymize/export (admin+RLS+Audit, Bearer⇒kein CSRF),
    Audit-Redaktion (nur DEFINER-Fenster), Rate-Limit-Config (Prod-Defaults intakt).
- ✅ **Accessibility vertieft** (2026-07-22, ADR-0027 Nachtrag): die offenen a11y-
  Punkte geschlossen. Protokoll-Seite jetzt im axe-Scan (Mock-Build startet über
  „Aufgaben → Wartung starten" ein Protokoll). Modale Dialoge (`MangelDialog`,
  `AbschlussDialog`) bekommen echte Semantik über einen wiederverwendbaren Hook
  `useModalA11y`: `role=dialog` + `aria-modal` + `aria-labelledby`, **Fokus-Falle**,
  **Escape** schließt, **Fokus-Rückgabe** an den Auslöser. **Bewiesen:** a11y-e2e
  jetzt **11 Ansichten × hell + dunkel** (inkl. Protokoll + Mangel-Dialog) = 0
  serious/critical; 119 Vitest, tsc + Build grün.
- ✅ **Audit-PII-Restrisiko geschlossen** (2026-07-22, ADR-0030, Migration 027 —
  schließt den offenen Punkt aus ADR-0025). Zweigleisig:
  - **Präventiv:** keine PII mehr in neue Audit-Summaries — `protocol.completed`
    ohne Unterzeichner-Namen, `defect.status_changed` ohne Mangel-Freitext (beide
    referenzieren die Entität über die `entity_id`).
  - **Reaktiv:** `anonymize_customer` redigiert zusätzlich die kundenbezogenen
    Audit-Zeilen (Kunde/Protokolle/Mängel) — Freitext → Platzhalter — über eine neue
    UPDATE-Policy, die NUR im Anonymisierungs-Fenster greift (`app.current_org` +
    `anonymizing_bypass()`). Struktur der Zeile (wer/was/wann) bleibt.
  - **Integrität gewahrt:** `wm_app` kann das Audit-Log weiterhin NICHT ändern (kein
    Privileg, Policy trifft nie zu). **Bewiesen:** **162 Integration** (+1: Redaktion
    kundenbezogener Freitexte, Kontrollzeile unberührt), 197 Unit, SQL-Suite mit neuem
    G2 (Audit-Redaktion) + G5 (append-only bleibt).
- ✅ **DSGVO-Auskunft / Datenexport (Art. 15)** (2026-07-22, ADR-0029): read-only
  Gegenstück zur Löschung. `GET /customers/{id}/export` (admin-gated, auditiert)
  liefert den vollständigen PII-Datenbestand als herunterladbares JSON — Stammdaten,
  Objekte+Anlagen, Wartungshistorie (Unterzeichner, Freitexte, Foto-Anzahl) und
  Versandjournal. Assembly in EINER org-gescopeten Transaktion (RLS); fremde Org ⇒ 404.
  - **Grenze (bewusst):** Unterschrift/Fotos als Metadaten (Flag/Anzahl), nicht als
    Roh-Bytes im JSON — Binärartefakte auf gesondertes Verlangen. „Ich bin kein Anwalt"
    zur Frage, ob das die „Kopie" i. S. v. Art. 15 Abs. 3 abschließend erfüllt.
  - **Bewiesen:** **161 Integration** (+3 `GdprExportTests`: Inhalt Stammdaten/Objekt/
    eingefrorene Historie, fremde Org 404, Techniker 403), **119 Vitest** (+2 Mock-
    Parität), tsc + Build grün.
- ✅ **Gesammelte E2E-Regressions-Suite** (2026-07-22, ADR-0028,
  `frontend/e2e/run-all-e2e.sh`): EIN Runner fährt ALLE 10 Browser-E2E in drei
  Server-Profilen gegen eine frische DB + API und meldet eine Übersicht.
  - **Profile:** A) Vite-Dev :5173 real-Modus (Kernpfad + 7 Online/Offline-Slices),
    B) Vite-Preview :4173 real-Build **mit Service Worker** (Web-Offline-Reload),
    C) Vite-Preview :4173 Mock-Build (axe-core-Scan). `FILTER=` grenzt ein.
  - **Dabei 4 echte Fehler behoben (kein Skip):** (1) `offline-e2e` öffnete IndexedDB
    mit hartkodierter Version 1 → VersionError (DB ist v5) → OHNE Version öffnen;
    (2) `offline-browse` Race gegen den asynchronen Read-Cache → Poll statt Einzel-
    Read; (3) `kernpfad` Mess-Punkt-Gate (✓ OK gesperrt ohne Messwert) → Felder erst
    füllen; (4) **429 im Batch** — die Suite feuert ~10 Registrierungen/Logins von
    EINER IP und lief ins Auth-Rate-Limit (30/min, Item-3). Permit-Limits jetzt
    konfigurierbar (`RateLimiting:AuthIpPermitLimit`/`:AuthEmailPermitLimit`),
    **Defaults = Prod-Werte unverändert**, nur die Test-Instanz hebt sie an.
  - **Bewiesen:** voller Lauf **GRÜN — 10/10 E2E** (kernpfad, offline-e2e, offline-
    start, offline-browse, offline-kunden, offline-asset, offline-photo, photo,
    offline-reload, a11y); Rate-Limit-Integrationstests weiter grün (Defaults intakt).
- ✅ **Accessibility-Pass** (2026-07-22, ADR-0027, WCAG 2.1 AA, axe-core-geprüft):
  systematische Barrierefreiheits-Runde mit objektivem Maßstab.
  - **Fixes:** globaler `:focus-visible`-Ring (nur Tastatur), Skip-Link →
    `#hauptinhalt` (`main` als Landmark, `tabIndex=-1`), benannte Navigations-
    Landmarks (aria-label), `aria-pressed` am Theme-Umschalter, zugängliche Namen für
    alle Bedienelemente (Filter-Selects/-Input in Aufgaben, Rollen-Select in
    Einstellungen, Status-Select in Chancen), Signatur-Canvas als `role="img"` +
    aria-label. **Kontrast ≥4.5:1** durch angepasste Tokens in BEIDEN Modi: hell
    Akzent `#c2410c`/Warn `#8a6a00`/OK `#217a3b`; dunkel — gefüllte Akzentfläche
    trägt DUNKLE Schrift (`--color-accent-ink`), Überfällig `#f0685a` (ein Akzent
    kann im Dunkelmodus nicht zugleich weiße Schrift tragen UND als Text auf Dunkel
    lesbar sein — daher die Ink-Umkehr).
  - **Bewiesen:** neues **`e2e/a11y-e2e.mjs`** (axe-core im echten Chromium gegen den
    Mock-Build) — **9 Ansichten × 2 Farbschemata (hell + dunkel) = 0 serious/critical
    WCAG-Verstöße**; 117 Vitest, tsc + Build grün. Lauf: Mock-Build → `vite preview
    :4173` → `node e2e/a11y-e2e.mjs`. Neue devDependency: `axe-core`.
  - **Grenze (bewusst):** axe deckt ~30–50 % der WCAG-Punkte automatisch — kein
    Ersatz für einen Screenreader-Test; Protokoll-Seite nur manuell (aria-label),
    nicht im Scan; Einbindung in die gesammelte Suite folgt in Seq-8.
- ✅ **Umterminieren per Klick** (2026-07-22, ADR-0026, Nutzerwahl „Datum/Zeit +
  Techniker wechselbar, Konflikt blockiert hart"): eine EINZELNE terminierte Aufgabe
  schnell verschieben, ohne den Batch-Umweg.
  - **Backend:** dünner Einzel-Endpoint `POST /tasks/{id}/reschedule` (office-gated)
    ruft denselben `BulkSchedulingService` mit genau EINER Position auf — kein neues
    Domänenmodell, KEINE Migration (Update von scheduled_start/-end/assigned_user).
    Techniker wählbar; Konflikt beim Techniker blockiert hart (kein Override — das
    DB-Netz aus Migration 017 verböte ihn ohnehin), alter Slot bleibt. **Bewiesen:**
    **158 Integration** (+3 `TaskRescheduleTests`: neuer Slot + Techniker-Wechsel,
    Konflikt lässt alten Slot, 403 für Techniker-Rolle), 197 Unit.
  - **Frontend:** `tasksApi.reschedule` (http + mock, teilt die bulkSchedule-Regeln);
    in „Aufgaben" klappt je terminierter Zeile ein Inline-Editor (Datum/Uhrzeit/Dauer/
    Techniker, aus dem aktuellen Termin vorbelegt) auf; Konflikt bleibt inline stehen.
    **Bewiesen:** **117 Vitest** (+2: Verschieben+Techniker-Wechsel, Konflikt behält
    alten Slot), tsc + Build grün.
  - **Grenze (bewusst):** online-only (keine Outbox) — Dispo ist Bürotätigkeit; nur
    bereits terminierbare Stati (kein erledigt/storniert), wie im Batch.
- ✅ **DSGVO-Löschung per Anonymisierung** (2026-07-22, ADR-0025, Migration 026,
  Nutzerwahl „Anonymisieren"): PII wird unwiederbringlich überschrieben/entfernt,
  Struktur + Zeitpunkte + Audit-Spur bleiben (Revisionssicherheit).
  - **Backend:** `SECURITY DEFINER`-Funktion `anonymize_customer(uuid)` (Owner
    `wm_migrator`) räumt entlang Kunde→Objekt→Anlage→Plan→Aufgabe→Protokoll auf: Fotos
    + PDF gelöscht, Unterschrift/Freitexte NULL, `defect.description='(anonymisiert)'`,
    Objekt-Adresse/Zugangswissen NULL, `notification.recipient_email` maskiert, Kunde
    maskiert + soft-deleted. **Eng begrenzter Freeze-Bypass:** die Trigger (008/009/025)
    lassen die Änderung NUR durch, wenn `app.anonymizing='on'` UND
    `current_user='wm_migrator'` — beides nur INNERHALB der DEFINER-Funktion. Endpoint
    `POST /customers/{id}/anonymize` **admin-only + auditiert**; fremde Org ⇒ 404 (RLS).
    **Bewiesen:** **155 Integration** (+2 `GdprAnonymizeTests`: Freeze-Protokoll wird
    anonymisiert & bleibt danach eingefroren/409; fremde Org 404), 197 Unit, volle
    **SQL-Suite inkl. neuem `gdpr_anonymize_test.sql`** (G1 App-Rolle kann Bypass NICHT
    forcieren, G2 DEFINER durchbricht Freeze + PII weg, G3 Freeze gilt danach weiter,
    G4 fremde Org ⇒ false).
  - **Frontend:** `customersApi.anonymize` in http + mock; `KundenDetail`-Gefahrenzone
    (admin-only, nur online, Bestätigungsdialog „unwiderruflich") ruft den Endpoint,
    danach zurück zur Liste (Kunde weg). **Bewiesen:** **115 Vitest** (+2 Mock-Parität:
    PII weg/Name maskiert/aus Liste; unbekannt ⇒ Fehler), tsc + Build grün.
  - **Nebenfund gefixt:** ein latenter Typfehler in `offlineProtocol.ts` (`outboxKey`
    ohne `photoId` im Param-Typ) fiel bei `tsc -b` auf (Seq-4-Rest) — behoben.
  - **Offener Punkt (bewusst):** Alt-Audit-`summary`-Texte werden NICHT angefasst
    (append-only/Integrität) und könnten historisch Namen enthalten. „Ich bin kein
    Anwalt" — Anonymisieren-statt-Löschen ist juristisch abwägungsbedürftig (Art. 17
    vs. Aufbewahrung), siehe ADR-0025.
- ✅ **Mehrere Fotos je Mangel** (2026-07-22, erweitert ADR-0022 1→N, Migration 025):
  - **Backend:** FK umgedreht — `protocol_photo.protocol_item_id` (viele Fotos je
    Prüfpunkt), Einzel-FKs entfernt; NEUER Foto-Freeze-Trigger; Endpoints
    `POST/GET …/photos` + `GET/DELETE …/photos/{photoId}`; `DefectDto.PhotoIds[]`; PDF
    lädt N Fotos je Mangel. **Bewiesen:** 153 Integration (Foto-Tests auf N), 197
    Unit, SQL-Suiten.
  - **Frontend online:** `uploadPhoto→photoId`, `listPhotos`, `getPhoto(…,photoId)`,
    `deletePhoto` in http + mock; MangelDialog erfasst mehrere Fotos LIVE (Thumbnails,
    einzeln löschbar). **Bewiesen:** 113 Vitest, Browser-E2E `photo-e2e` (2 Fotos).
  - **Frontend offline:** Blobs je STABILER lokaler Foto-Id (Reconciliation ändert nur
    die itemId, kein Blob-Umzug); Outbox-Kinds `photo` (mit photoId) + `photo-delete`;
    `listPhotos` mischt Server + ausstehende lokale. **Bewiesen:** Browser-E2E
    `offline-photo-e2e` (Funkloch-Foto durabel → Reconnect → Server hat es),
    `offline-start-e2e` (Reconciliation) grün.
- ✅ **Web-Offline-Reload** (2026-07-22, ADR-0024, Nutzerwahl „Access-Token
  persistieren"; kehrt die RAM-only-Härtung aus ADR-0018 fürs Web um) — zwei Teile:
  - **(a) App-Shell offline** (unkritisch): Post-Build-Schritt
    `scripts/inject-sw-precache.mjs` spielt die content-gehashten Entry-Assets aus
    `dist/index.html` in den `PRECACHE` von `dist/sw.js` (Cache-Version = Hash der
    Liste ⇒ Bust je Deploy), OHNE `vite-plugin-pwa`. **Bewiesen:** Build injiziert die
    Assets (verifiziert in `dist/sw.js`, Platzhalter ersetzt).
  - **(b) Sitzung übersteht den Reload** (Sicherheits-Reversal fürs Web): der Web-Weg
    persistiert NUR den kurzlebigen Access-Token in IndexedDB (`webSessionStore`,
    Store `session`); der Refresh-Token bleibt im HttpOnly-Cookie. `createCookieAuth().
    restore()` bootet bei `ApiError(0)` aus der Ablage statt auszuloggen; Logout/401
    leeren sie sofort; `loadMe()` über den Read-Cache (Rolle bleibt offline erhalten).
    **Bewusste XSS-Abwägung** (dokumentiert in ADR-0024). **Bewiesen:** **113 Vitest**
    (+5 Cookie-Transport/Offline-Boot per fetch-Stub), tsc + Build grün, **Browser-E2E
    grün** gegen den PROD-Preview (`offline-reload-e2e.mjs`: Login → SW kontrolliert →
    Token in IndexedDB → **voller Offline-Reload** → Shell lädt aus dem SW-Cache UND
    Sitzung bleibt, kein Login-Screen).
- ✅ **Offline-Schreiben von Anlagen-Stammdaten** (2026-07-22, ADR-0023, Nutzerwahl
  „Voll offline-fähig — CRUD + Merge"; kehrt ADR-0014 für Anlagen um) — in 3 bewiesenen
  Schichten:
  - **L1 Backend** (Migration 024): `asset.updated_at` + `deleted_at`. `PATCH /assets/{id}`
    = feldweiser Merge (nur geänderte Felder, je Feld Base+Neuwert): `aktuell==base` ⇒
    sauber übernehmen (disjunkte Edits mergen konfliktfrei), sonst LWW (`editedAt` vs
    `updated_at`) + Feld in `conflicts[]` gemeldet. `DELETE ...?baseUpdatedAt=` = Tombstone
    mit 409-Löschkonflikt. PUT bleibt für online. Bewiesen: **153 Integration** (+3
    `AssetMergeTests`), 197 Unit, 8 SQL-Suiten.
  - **L2 Frontend online**: `Asset.updatedAt`, `AssetMergeSpec/Outcome`, `diffAssetToMerge`,
    `updateAssetMerge`/`deleteAsset` in http + mock (mit streng monotonem updatedAt).
    Bewiesen: **103 Vitest** (+3).
  - **L3 Offline** (`offlineAssets.ts`, IndexedDB v4: Stores `assets` + `assetOutbox`):
    Outbox-kinds create/update/delete; Offline-CREATE mintet lokale Id, beim Sync
    **Reconciliation** local→server-Id (ausstehende update/delete umgeschlüsselt);
    Overlay zeigt Offline-Schreibvorgänge sofort; KundenDetail nutzt den Dekorator
    (create/edit-merge/löschen, `networkMode:'always'`, Konflikt-/Löschhinweis).
    Bewiesen: **108 Vitest** (+5 `offlineAssets`: Reconciliation, Merge, Delete),
    tsc + Build grün, **Browser-E2E grün** (`offline-asset-e2e.mjs`: Anlage im Funkloch
    anlegen → durabel in `assetOutbox` → Reconnect → Server hat sie, Outbox leer).
- ✅ **Verschlüsselung-at-rest der Backups** (2026-07-22, Nutzerwahl „Backup/Off-Site",
  `docs/DISASTER-RECOVERY.md`): Dumps + PITR-Basis-Backups werden mit `age` im
  **Public-Key-Modus** verschlüsselt (`*.sql.gz.age` / `*.tar.gz.age`) — auf dem
  Server nur der **öffentliche** Empfänger, entschlüsseln nur mit der OFFLINE
  verwahrten privaten Identität (selbst ein kompromittierter Server kann bestehende
  Backups nicht lesen). Opt-in über `BACKUP_AGE_RECIPIENTS_FILE` (leer ⇒ Klartext
  wie bisher, abwärtskompatibel); `restore.sh` entschlüsselt `.age` transparent per
  `RESTORE_AGE_IDENTITY`; eigenes `Dockerfile.backup` (postgres:16 + age). **Bewiesen
  (real):** `deploy/backup-crypt-drill.sh` — Ciphertext ist **kein gzip** und enthält
  den Klartext-Marker **nicht**, entschlüsselt aber vollständig; Drop → `restore.sh`
  → Daten UND RLS zurück (Drill grün). Der bestehende Klartext-DR-Drill bleibt grün
  (Opt-in). ⚠️ **Schlüsselverlust ist irreversibel** — private `identity.txt` offline
  + redundant verwahren (wie Signing-Key). **Ehrlich:** WAL im Archiv bleiben lokal
  Klartext (archive_command-Verschlüsselung wäre write-blocking-Risiko) — für volle
  Off-Site-WAL-Verschlüsselung rclone-`crypt`; Compose-Bau nicht containergeprüft.
- ✅ **WAL-Archiving / Point-in-Time-Recovery** (2026-07-22, Härtung,
  `docs/DISASTER-RECOVERY.md`): Zweite Sicherungsebene neben dem täglichen Dump.
  `postgres`-Dienst mit `archive_mode=on` + `archive_command` ins neue
  `wal_archive`-Volume; `backup.sh basebackup` (sonntags im loop) zieht physische
  `pg_basebackup`-Anker + `pg_archivecleanup` rotiert alte WAL; `pg-init-
  replication.sh` erlaubt dem backup-Dienst die Replikationsverbindung (intern,
  passwortgeschützt); `offsite-sync.sh` spiegelt das PITR-Set nach `$REMOTE/pitr`.
  Damit RPO nahe 0 statt bis ~24 h. **Bewiesen (real):** `deploy/pitr-drill.sh` baut
  eine eigene Wegwerf-Instanz, archiviert WAL, macht ein Basis-Backup, und
  rekonstruiert per `recovery_target_time` **exakt eine gewählte Zielzeit** — die
  NACH dem Ziel geschriebene Zeile fehlt korrekt, die davor sind da (Drill grün).
  **Ehrlich:** Die Compose-Verdrahtung selbst ist config-, nicht containergeprüft
  (kein Docker in dieser Umgebung) — auf dem Zielserver einmal end-to-end
  verifizieren (Schritt in DISASTER-RECOVERY.md „Grenzen/offen").
- ✅ **Rate-Limit-Partitionsschlüssel gekettet** (2026-07-22, Härtung, ADR-0007 §7):
  Der Auth-Limiter partitioniert nicht mehr nur pro IP, sondern GEKETTET (beide müssen
  zustimmen): **großzügig pro Client-IP** (30/min — fängt Fluten/Credential-Stuffing aus
  einer Quelle, sperrt aber CGNAT-/NAT-Nachbarn nicht gegenseitig aus) **UND eng pro Konto
  (E-Mail, 8/min)** — macht Passwortraten gegen EIN Konto unpraktikabel, unabhängig von
  der Quell-IP. Umsetzung: `GlobalLimiter` + `PartitionedRateLimiter.CreateChained` (eine
  benannte Endpoint-Policy kann nur EINEN Schlüssel); eine Peek-Middleware liest die
  E-Mail VOR dem Limiter aus dem gepufferten Body (nur login/register) und spult ihn fürs
  Model-Binding zurück; fehlt sie, greift allein das IP-Limit (fail-open). **Bewiesen:**
  **150 Integration** (+2 `RateLimitTests`: Konto-Limit sperrt EIN Konto nach 8; IP-Limit
  fängt 31 verschiedene Konten aus einer Quelle), **197 Unit**, 5 SQL-Suiten grün — die
  bestehenden Auth-Flows (Register/Login re-lesen den Body nach dem Peek) bleiben grün.
- ✅ **Mangelfoto BINÄR statt Data-URL** (2026-07-22, ADR-0022, Nutzerwahl „Ansatz B",
  kehrt ADR-0012 um) — in 3 bewiesenen Schichten:
  - **L1 Backend:** `protocol_photo` (bytea, RLS wie protocol_pdf) + Upload/Serve-
    Endpoints (Draft-only, Freeze→409, 5-MB-Deckel) + PDF liest Bytes (data_url-
    Fallback). Bewiesen: **148 Integration** (+2), **197 Unit**, SQL-Suiten.
  - **L2 Frontend online:** `compressPhoto`→Blob, `DefectView`(hasPhoto)/`DefectDraft`,
    `uploadPhoto`(multipart)/`getPhoto`; MangelDialog erfasst Blob + lädt separat hoch.
    Bewiesen: **98 Vitest** (+1), Browser-E2E `photo-e2e.mjs`.
  - **L3 Offline:** IndexedDB-Store `photos` + Outbox-Art `photo`; Upload beim Sync,
    Positions-Reconciliation schlüsselt auch Fotos auf echte Server-Item-Ids um.
    Bewiesen: **100 Vitest** (+2), Browser-E2E `offline-photo-e2e.mjs` (Funkloch-Foto
    durabel → Reconnect → Server hat es).
  - **Cleanup erledigt (Migration 023):** data_url-Foto-Spalten (021) + alle
    `PhotoDataUrl`-Felder entfernt — Mangelfoto ist jetzt ausschließlich binär
    (Unterschrift bleibt data-URL). Alt-Integrationstest auf binär umgestellt.
- ✅ **Offline-Härtung: Kunden/Objekte offline einsehbar** (2026-07-22): generischer,
  je-Schlüssel memoisierter `cachedRead(key, fetcher)` (Read-Through über den
  `reads`-Store). KundenDetail (Kunde, Objekte, Räume, Anlagen, Kategorien) + die
  Kunden-Liste (je Suche/Seite) nutzen ihn mit `networkMode:'always'` + Offline-
  Badge. Schreibaktionen bleiben online (Büro/Dispo, ADR-0014). **Bewiesen:** 97
  Vitest (+1 `cachedRead`), tsc + Build grün, **Browser-E2E grün**
  (`offline-kunden-e2e.mjs`: Akte online gecacht → offline bei Client-Navigation
  Kunde + Objekt weiter sichtbar + Offline-Hinweis). Offen: Fotos als Blob.
- ✅ **Offline-Start eines Protokolls** (2026-07-22, ADR-0019, Nutzerwahl „Ansatz A"):
  Neuer rein-lesender `GET /tasks/{id}/checklist` (Vorlage ohne Item-Ids) → Client
  cacht sie online (`reads`, `checklist:<taskId>`; „Heute" wärmt sichtbare Aufgaben
  vor). `offlineProtocols.startOrResume`: online echter Start/Resume, offline lokales
  Gerüst (Client-Id) + neue Outbox-Art `start`. **Sync in zwei Pässen:** erst `start`
  (Server adoptiert die Client-Id, liefert echte Item-Ids), dann werden die Patches
  per POSITION auf diese Ids umgeschlüsselt (sonst 404). Grenzen: Offline-Start nur
  mit vorgeladener Vorlage (sonst klarer Hinweis); Fortsetzen eines Server-Drafts
  bleibt online. Auth/Mandantentrennung/Tabellen unangetastet. **Bewiesen:** Backend
  **146** Integration (+2), Frontend **96** Vitest (+3 inkl. Positions-Reconciliation),
  tsc + Build grün, **Browser-E2E grün** (`offline-start-e2e.mjs`: Funkloch-Start +
  Erfassung durabel → Reconnect adoptiert Protokoll unter Client-Id, Punkt am
  richtigen Prüfpunkt).
- ✅ **Offline-Härtung: Aufgaben offline einsehbar** (2026-07-22, `api/offlineReads.ts`):
  Read-Through-Cache legt jede erfolgreiche GET-Liste in IndexedDB (Store `reads`,
  DB-Version 2) ab und liefert sie bei Netzfehler zurück. `Heute.tsx` (Feld-Ansicht
  des Technikers) nutzt die gecachten `tasks`/`technicians` mit `networkMode:'always'`,
  zeigt einen Offline-Hinweis und **deaktiviert Start/Fortsetzen offline** (Offline-
  START bleibt separates Inkrement). **Bewiesen:** 93 Vitest (+4 Cache-Unit-Tests),
  tsc + Build grün, **Browser-E2E grün** (`offline-browse-e2e.mjs`: Liste online
  durabel gecacht → offline bei Client-Navigation weiter da + Offline-Hinweis).
  Ehrlich: voller Offline-**Reload** loggt auf dem WEB weiter aus (Cookie-Refresh
  braucht Netz — behebt nur die native App, 2.2); offen bleiben Offline-Start,
  Offline-Browsen weiterer Listen (Kunden/Objekte), Fotos als Blob statt data-URL.
- ✅ **Disaster-Recovery-Drill** (2026-07-22, `deploy/restore-drill.sh`,
  `docs/DISASTER-RECOVERY.md`): der volle Round-Trip wurde REAL gegen PostgreSQL 16
  durchgespielt — migrate → 2 Mandanten seeden → `backup.sh` → **`DROP DATABASE`** →
  Recovery (leere DB → `migrate.sh` für Rollen/CONNECT → `restore.sh`) → Prüfung.
  **7/7 Checks grün:** Datenintegrität (Orgs/Kunden zurück) UND — sicherheitskritisch
  — die **Mandantentrennung (RLS) überlebt** den Restore (wm_app@A sieht nur A,
  @B nur B). Runbook mit exakter Recovery-Reihenfolge. Offen dokumentiert: kein
  Point-in-Time/WAL-Archiving (Datenverlustfenster bis ~24 h zum letzten Dump).
- 🚧 **Multi-Plattform Stufe 2 (Android via Capacitor)** (2026-07-21) — Nutzerwahl „Capacitor 8":
  - **2.1 Capacitor-Fundament (ADR-0017):** Native Android-Hülle um DENSELBEN
    Web-Build (`frontend/capacitor.config.ts`, `webDir:'dist'`, `appId
    de.wartungsmanager.app`, `androidScheme https`). `npx cap add android` +
    `npx cap sync` kopieren den unveränderten Vite-Build ins native Projekt.
    **Bewiesen:** `applicationId` im nativen `android/app/build.gradle`,
    `index.html`+`sw.js` im nativen Asset-Ordner; Frontend unverändert grün
    (tsc clean, 79 Vitest, Vite-Build). `android/` als Quellcode eingecheckt
    (Build-Ausgaben/kopierte Assets/generierte Config via Capacitor-`.gitignore`
    ausgeschlossen; **kein Keystore committet**). Capacitor 8.4.2, Node 22.22.2.
  - **Umgebungs-Grenze:** Container hat JDK+Gradle+Node22, aber **kein Android SDK**
    → signierte AAB + Store-Upload laufen auf der Dev-Maschine (Runbook Stufe 2.3).
  - **2.2 App-taugliche Auth (ADR-0018):** ADDITIVER Body-Transport, plattform-
    gewählt. App-Clients senden `X-Auth-Transport: body` ⇒ Refresh-Token reist im
    Body (rein wie raus), verwahrt in Keychain/Keystore (`@aparajita/capacitor-
    secure-storage` 8.0.0). Server liest ihn auf dem App-Weg NUR aus dem Body (nie
    Cookie ⇒ keine XSS-Exfiltration); der Browser bekommt ihn NIE im Body — dort
    UNVERÄNDERT HttpOnly-Cookie. Offline-Boot aus sicherer Ablage (löst die 1.3-
    Reload-Grenze). Auth-MODELL unverändert (JWT-Claims, Rotation, Diebstahl-
    Erkennung, Mandantentrennung erben den App-Weg 1:1). **Bewiesen:** Backend
    **142 Integration** (+3: App-Rotation, Browser-kein-Leak, App-401) + **197 Unit**;
    Frontend **85 Vitest** (+6 Body-Transport inkl. Offline-Boot), tsc + Build grün;
    Plugin via `cap sync` im nativen Projekt registriert.
  - **2.3 Signing-Runbook + Build-Verdrahtung:** `docs/ANDROID-RELEASE.md` — Schritt
    für Schritt auf der Dev-Maschine (absoluter `VITE_API_BASE`-Build → `cap sync` →
    `cap open` → signierte AAB → Play), mit ⚠️ **Signing-Key-Warnung** (Play App
    Signing als Rettungsanker) und juristischem Vorbehalt (Datenschutz „kein Anwalt").
    Laufzeit-Wächter `nativeApiBaseWarning` (relative Basis in der App ⇒ lauter
    Konsolen-Fehler) + Convenience-Scripts `cap:sync`/`cap:open:android`. **Bewiesen:**
    tsc clean, **88 Vitest** (+3 Wächter-Tests), Build grün. Nicht-bestätigtes (Play-
    Test-Auflagen, JDK-/SDK-Versionen) im Runbook als *prüfbedürftig* markiert.
  - **Stufe 2 damit vollständig** (2.1 Fundament · 2.2 Auth · 2.3 Runbook) — bereit
    zur Abnahme; danach erst Stufe 3 (iOS: `cap add ios`, Xcode, App Store).
- ✅ **Security-Review App-Auth** (2026-07-21, `docs/SECURITY-REVIEW-auth-2026-07-21.md`):
  adversarialer Review des Body-Transport-Auth. 2 Befunde behoben: (1) **CORS** eng
  für Capacitor-Herkünfte OHNE Credentials (App käme sonst cross-origin nicht durch;
  Cookie-Weg bleibt zu) — 2 Integrationstests; (2) Wächter lehnt jetzt Klartext-
  `http://` ab (Refresh reist im Body) — 1 Unit-Test. Geprüft & ok: XSS-Exfil
  geschlossen, CSRF (SameSite+kein-Credentials-CORS), Rotation/Diebstahl geerbt,
  Rate-Limit gilt für Body-Endpoints, kein Token-Logging. **Bewiesen:** 144
  Integration (+2), 89 Vitest (+1), tsc + Build grün. Rest-Risiken dokumentiert.
  - **Offen 2.3:** Signing-Runbook (⚠️ Play App Signing als Rettungsanker),
    Icon/Splash aus dem echten Logo, End-to-end-Nachweis auf der Dev-Maschine.
- 🚧 **Multi-Plattform Stufe 1 (Web app-tauglich machen)** (2026-07-21):
  - **1.1 API-Versionierung:** Endpunkte unter `/api/v1`; `/api/*` als serverseitiger
    Übergangs-Alias (Rewrite, entfernbar). `/api/version` (anonym) + Min-Client-Gate
    (`X-Client-Version` < `Client__MinVersion` ⇒ 426; Default-Floor 0.0.0 sperrt nie;
    `/api/version`+`/health` ausgenommen). Auth-MODELL unverändert, nur Cookie-Path
    → `/api/v1/auth`. Frontend BASE + `X-Client-Version`. Bewiesen: 197 Unit, **139**
    Integration (+4; 135 Alt via Alias grün), 72 Vitest, Durchstich **11** live gegen
    `/api/v1`, Smoke via `/api`-Alias (PDF 53 KB). (Commit c133695)
  - **1.2 PWA-Fundament:** `manifest.webmanifest` + Icons 192/512/maskable (aus dem
    Logo gerendert) + hand-gerollter Service Worker (network-first HTML, cache-first
    gehashte Assets, Offline-Shell-Fallback, **kein** /api-Cache — das ist 1.3). SW-
    Registrierung nur im PROD-Build, kein erzwungener Reload. iOS-Meta additiv.
    Caddy: `no-cache` für sw.js/Shell. **End-to-end bewiesen** (Chromium gegen
    Prod-Build): SW aktiv, Manifest installierbar, Seite SW-kontrolliert, **offline
    bootet die App-Shell** (kein Whitescreen, Anmelde-UI sichtbar).
  - **1.3 Offline-Erfassung + Outbox (der K.-o.-Fix, ADR-0016):** Lokal-first-
    Dekorator (`lib/offlineProtocol.ts` über `lib/idb.ts`) NUR um den bereits online
    gestarteten Entwurf: jede Änderung ZUERST in IndexedDB + Outbox, Server-Write
    best-effort; Patch je (Protokoll,Punkt) idempotent (state-set, Last-Write-Wins).
    `get` merged offene Outbox-Patches über den Server-/Lokalstand; Sync (serielle
    Kette) bei `online`-Event/periodisch/nach jedem Write; Abschluss offline wird
    gequeued („Abschluss wartet auf Verbindung"); Server-Freeze (ADR-0009) ⇒ 409 =
    Konflikt-Autorität, Sync verwirft + meldet sichtbar. **Wichtig:** die 4 Offline-
    Query/Mutations brauchen React Query `networkMode:'always'`, sonst pausiert es sie
    offline. **Bewiesen:** tsc clean, **79 Vitest** (7 neue Offline-Unit-Tests) + Build
    grün; **Offline-Browser-E2E grün** (Funkloch → 2 Änderungen durabel in IndexedDB,
    Reconnect → 3 Punkte am Server synchronisiert, Offline-Banner sichtbar).
  - **Bekannte Grenze (Stufe 2):** voller Reload im Offline-Zustand loggt aus (Token-
    Refresh braucht Netz) — Entwurf NICHT verloren (Outbox), aber offline nach Reload
    nicht einsehbar bis zur app-tauglichen Auth (Body-Refresh + sichere Token-Ablage).
    Ebenso offen: Offline-Start (Template-Cache), Offline-Browsen anderer Daten,
    Fotos als Blob statt data-URL. Auth-App-Refresh final mit Stufe 2 (Android).
- ✅ **Drei-Block-Ausbau: DX + Härtung + Erinnerungen** (2026-07-18):
  - **Block 1 (DX):** `dev-up.sh`/`dev-down.sh` — Ein-Befehl-Dev-Umgebung
    (PG/Mailpit erkennen-oder-starten → `migrate.sh` getrackt → API :5000 +
    Frontend :5173 im Hintergrund, setsid-Prozessgruppen-Teardown). `initdb.d`-
    Mount aus docker-compose entfernt ⇒ EIN Migrationspfad (dev==prod, ADR-0013).
    Bewiesen gegen laufende PG (Wächter/--recreate-db/idempotent/Health/Proxy/
    sauberer Teardown). Nebenbei `.gitignore`-Inline-Kommentar-Bug behoben
    (`.dev/` + `deploy/rclone/` matchten nie).
  - **Block 2 (Härtung):** Rollen-Policy `office` (admin+office) auf ALLE
    Büro-Mutationen (CRM/Pläne/Bulk-Terminierung/CSV-Import/Verkaufschancen);
    Feldarbeit (Aufgabenstatus/Protokolle) + GETs bleiben offen; admin-only
    unverändert (ADR-0014). **Nutzerentscheidung „Feld darf":** Anlagen-Stammdaten
    (Anlage/Raum anlegen + Anlage korrigieren, z. B. Seriennummer) sind Feldarbeit;
    Objekte/Pläne/CRM bleiben Büro. Frontend spiegelt (`useAuth().isOffice`):
    office-only Schreib-Aktionen für Techniker ausgeblendet, Lesesichten +
    Anlagen-Bearbeitung bleiben, Plan-Karte read-only. Bewiesen: RoleAuthorizationTests (3).
  - **Block 3 (Erinnerungen echt versenden, ADR-0015):** SMTP-Weg erstmals
    bewiesen (SmtpMailTransportTests gegen In-Process-Sink — vorher IMMER
    gefälscht). **Stillen Template-Drift behoben:** Planer nutzt
    `customer_reminder`, `MailTemplates` mappte nur `reminder_upcoming` ⇒ jede
    Kunden-Erinnerung fiel in den generischen Fallback. `POST /api/jobs/run-
    reminders` (admin-only, per-Org/RLS) + Frontend-Knopf „Erinnerungen jetzt
    senden". Dev sendet an Mailpit; CI/E2E `Mail__Host=""` (kein SMTP-Netz).
    **LIVE bewiesen** gegen echten SMTP-Server: register→seed→run-reminders →
    Betreff `[TESTMODUS] Erinnerung: Ihre Wartung steht an` an der Betriebsadresse.
  - Ebenen grün: **197** Unit · **135** Integration (+7) · **8** SQL-Suiten ·
    **72** Vitest · Durchstich **11** (+1, live) · Smoke (PDF 52 KB) · beide
    Builds · 0 Warnungen. ADR-0013/0014/0015; api-contract §1/§8a; PILOT/README.
- ✅ **Cross-Audit Runde 2 — Selbst-Review + Härtung** (2026-07-18): Unabhängiger
  Regressions-Agent auf den eigenen Audit-Diff → **4 Regressionen behoben**:
  Heute-Filter versteckte auch VERGANGENE (verpasste) Termine → `<= HEUTE`;
  `HEUTE`/`TODAY`/Plan-`HEUTE` als Modul-Konstanten veralteten über Mitternacht →
  in den Render verschoben (Dashboard-Muster); `completedOn` blieb UTC → lokaler
  Tag; Aufgaben-Badge/Panel/Select-all auf `ausgewaehlt.length` vereinheitlicht.
  Zusätzlich das **Fehleranzeige-Muster über ALLE mutierenden Seiten** vereinheit-
  licht (Protokoll-Autosave im Feld, Aufgaben, Verkaufschancen, Plan, KundenDetail)
  — still scheiternde Mutationen (Funkloch/409/500) sind jetzt sichtbar (`role=
  alert`), statt Datenverlust ohne Rückmeldung. Doku-/Kommentar-Hygiene
  (README hangfire 016→019, veraltete Kommentare). Ein weiterer frischer Prüf-
  durchlauf fand nichts Neues (PdfEndpoint autorisiert + RLS-gebunden, keine
  Modul-`Date`-Fallen mehr, kein setState-im-Render). Ebenen unverändert grün:
  **197** Unit · **128** Integration · **8** SQL · **72** Vitest · Durchstich **10**
  · Smoke (PDF 53 KB) · beide Builds. Backend seit Wave 4 unverändert.
- ✅ **Projektweiter Cross-Audit + Abarbeitung** (2026-07-18): 6 parallele Prüf-
  Agenten (Frontend↔Backend-Contract, DB/EF/Migrationen, TODOs/Doku, Deploy/Ops,
  Backend-Sicherheit, Frontend-Konsistenz) → konsolidierte, priorisierte Liste,
  in 4 Waves abgearbeitet, jeder Fix verifiziert. **Kernbefunde behoben:**
  **(kritisch)** Caddy proxte `/feed/*` nicht (ICS-Abo in Prod kaputt); Backend
  verwarf `photoDataUrl` still (Datenverlust) → Foto-Persistenz komplett nachgerüstet
  (Migration 021, Entwurf→Materialisierung→PDF); kein Query-Cache-Reset bei Login/
  Logout (Cross-Tenant-Bleed). **(mittel)** Doppel-Complete→500 statt 409;
  Status-Wechsel-TOCTOU; `completedOn` unvalidiert; EXCLUDE-Constraint(017) vs.
  App-BookedStatuses (Migration 020); `Mail__FromAddress`→`FromEmail` + `UseTls`
  (Klartext-SMTP); PILOT-ENV-Namen; KundenDetail-Felder nicht leerbar; „Heute"
  ignorierte das Datum; UTC-vs-Lokalzeit; 422-Feldfehler unsichtbar;
  checklist_item_template DeleteBehavior; doppelte Migrationsnummer 016→019 +
  Guard. **(bewusst belassen, dokumentiert):** Mock-Toleranz gegenüber Backend
  (reine Demo-Fidelität, realer Pfad durchstich-verifiziert); Rollen-Policy für
  Aufgaben-/Protokoll-Mutationen (by design, kleiner Betrieb); AuditLog-Nullability
  (org-scoped Realität, DB-Spielraum als Reserve); ForwardedHeaders trust-all (nur
  hinter Caddy sicher — Warnung ergänzt). **Sicherheit gegengeprüft: keine
  Cross-Tenant-Lecks, keine SQL-Injection.** Alle Ebenen grün: **197** Unit · **128**
  Integration (+2) · **8** SQL-Suiten · **72** Vitest · Durchstich **10** ·
  Smoke-Test grün (PDF 53 KB) · beide Frontend-Builds · Build 0 Warnungen.
- ✅ **D4 Off-Site-Backup-Spiegel + Backup-Bugfix** (2026-07-18): Der bisher nur als
  Kommentar angedeutete Off-Site-Spiegel ist jetzt ein echtes, geprüftes Skript:
  `deploy/offsite-sync.sh` (POSIX-sh, läuft auch im rclone-Container) spiegelt die
  `.sql.gz`-Dumps per rclone auf ein entferntes Ziel (S3/B2). Zwei Wege dokumentiert
  (Host-Cron ODER Compose-Profil „offsite" mit `rclone/rclone`-Image, non-invasiv —
  Default-Deploy unberührt); `.env.example` + `.gitignore` (`deploy/rclone/`)
  ergänzt. **Nebenbei einen realen Backup-Bug gefunden & behoben:** `backup.sh`
  ließ bei fehlgeschlagenem `pg_dump` eine abgeschnittene 20-Byte-`.sql.gz` liegen,
  die `restore.sh latest`/Off-Site für ein gültiges Backup gehalten hätten — jetzt
  **atomar** (erst `*.partial`, nur bei Erfolg umbenennen). Alles BEWIESEN (rclone
  v1.60.1 gegen lokalen Remote): Fehlversuch → 0 Dateien/exit 1, echtes Dump 68 KB
  ohne `.partial`; Sync erstmalig (Prüfsummen lokal≡off-site), idempotent („nothing
  to transfer"), Rotation spiegelt Löschung. Reiner Deploy-/Doku-Umbau, App-Code
  unberührt (197 · 126 · 8 · 72 · Durchstich 10 tragen unverändert).
- ✅ **D4 Backup-Restore geprüft** (2026-07-17): Das fehlende Gegenstück zu
  `backup.sh` — ein Backup zählt erst, wenn der Restore bewiesen ist. Neues
  `deploy/restore.sh` (jüngstes/benanntes `.sql.gz`, Sicherheitsabfrage, `FORCE=1`
  für Automation) in den `backup`-Dienst gemountet + in PILOT.md/README als
  Disaster-Recovery dokumentiert (Reihenfolge: postgres → migrate legt Rollen an →
  restore → api neu; `pg_dump` sichert GRANTs/RLS, aber NICHT die Rollen). **End-to-
  end BEWIESEN** (nicht behauptet): frische DB → Marker-Org+Kunde einfügen →
  `backup.sh once` (68 KB Dump) → **DB komplett gedroppt + leer neu angelegt (0
  Tabellen)** → `restore.sh` → 19 Tabellen + Marker zurück; **RLS intakt**: als
  `wm_app` ohne Org-Kontext fail-closed (Fehler statt Datenleck), mit Org-Kontext
  genau die eigene Zeile. Reiner Deploy-/Doku-Umbau, Code unberührt (197 · 126 · 8
  · 72 · Durchstich 10 tragen unverändert).
- ✅ **D4 Container-Readiness + .env-Preflight** (2026-07-17): Zwei weitere Go-Live-
  Netze — beide hier BEWIESEN. **(1)** Der Docker-`HEALTHCHECK` der API prüft jetzt
  Readiness (`/health/ready`, DB-Verbindung) statt reiner Liveness; Caddy wartet in
  Compose per `condition: service_healthy`, bis die API die DB wirklich erreicht.
  Der Healthcheck-Einzeiler (node-`http.get`, kein curl nötig — node ist im
  Playwright-Runtime immer da) lokal beidseitig geprüft: **exit 0** gegen die
  laufende API, **exit 1** gegen einen toten Port. **(2)** Neues
  `deploy/preflight.sh` prüft `deploy/.env` VOR `docker compose up` (Secrets/Domain
  gesetzt, keine `CHANGEME`-Platzhalter, Geheimnisse ≥ 32 Zeichen; gibt nie Werte
  aus). Beidseitig bewiesen: **ROT** gegen die Platzhalter-Vorlage (7 Befunde),
  **GRÜN** gegen ein vollständiges Test-`.env`. In PILOT.md als Deploy-Schritt 0
  verdrahtet. compose-YAML valide. Reiner Deploy-/Doku-Umbau, Code unberührt (197 ·
  126 · 8 · 72 · Durchstich 10 tragen unverändert).
- ✅ **D4 Go-Live-Härtung + Smoke-Test bewiesen** (2026-07-17): Auf dem Weg zum
  echten Pilot (bleibt Nutzeraktion) den Deploy-Pfad geprüft und einen realen
  Befund behoben: **Caddy proxte `/health/ready` NICHT** — der Matcher hatte nur
  `/api/* /health`, ein externer Readiness-Probe wäre im SPA-Fallback gelandet und
  hätte `index.html` statt der DB-Readiness geliefert. Fix: Matcher um `/health/*`
  erweitert. Bestätigt, dass der SPA-History-Fallback die neue Client-Route `/plan`
  bedient (`try_files … /index.html`). PILOT-Runbook um den `/health/ready`-
  Preflight ergänzt (fängt DB-Probleme VOR dem Smoke-Test — falsches App-Passwort /
  Migration noch nicht durch). **Go-Live-Smoke-Test lokal bewiesen** (nicht
  behauptet): gegen frisch migrierte DB + laufende API grün über den ganzen
  Kernpfad INKL. **PDF-Rendering (52 917 Bytes, `%PDF-`)** — der deploy-kritische
  Chromium-Pfad. Reiner Deploy-/Doku-Umbau, Code unberührt (alle Testebenen tragen
  unverändert: 197 · 126 · 8 · 72 · Durchstich 10).
- ✅ **Umterminieren aus der Wochenansicht** (2026-07-17): Termine lassen sich jetzt
  auch direkt in der Wochenansicht anklicken und umterminieren — nicht mehr nur über
  den Umweg Tagesansicht. Das Reschedule-Formular wurde in eine geteilte Komponente
  (`Umterminieren`) gezogen (Tag + Woche nutzen dasselbe, kein Duplikat); in der
  Woche erscheint es in voller Breite unter der Zeile des betroffenen Technikers.
  Der Wochentags-Kopf bleibt ein eigener „Tag öffnen"-Sprung. Erledigte Termine
  sind (wie im Tag) nicht umterminierbar. Rein Frontend-Umbau, Backend + Kontrakt
  unberührt (Durchstich deckt den Reschedule-Pfad bereits ab). Ebenen: **197** Unit
  · **126** Integration · **8** SQL-Suiten · **72** Vitest · Durchstich 10 · beide
  Builds grün.
- ✅ **Auslastungs-Indikator im Plan** (2026-07-17): Jeder Techniker zeigt jetzt
  seine belegte Zeit gegen einen 8-h-Richttag. Tagesansicht: „N Termine · H:MM h" +
  Balken je Techniker (Akzent < 85 %, warn bis 100 %, rot bei Überbuchung > 100 %).
  Wochenansicht: Wochensumme „H:MM h / Woche" je Techniker + Mini-Balken je Tag.
  Rein Frontend, read-only, Backend unberührt. Pure Logik + Tests in `lib/plan.ts`
  (`bookedMinutes`, `formatHours`, `utilizationPct` — inkl. Überbuchung > 100 %).
  Ebenen: **197** Unit · **126** Integration · **8** SQL-Suiten · **72** Vitest (+3)
  · Durchstich 10 · beide Builds grün.
- ✅ **Wochenansicht im Plan** (2026-07-17): Die „Plan"-Seite hat jetzt einen
  Tag/Woche-Umschalter. Wochenansicht = Mo–So-Überblick je Techniker (Wochenstart
  Montag, deutscher Standard), der Vor/Zurück-Stepper springt dann in 7-Tage-
  Schritten; ein Klick auf einen Wochentag springt in dessen Tagesansicht (dort das
  Umterminieren). Rein Frontend, read-only (nutzt vorhandene Endpoints), Backend
  unberührt. Wochen-Arithmetik pure + getestet in `lib/plan.ts` (`weekStart`
  Mo-basiert inkl. Monatsgrenze, `weekDays` 7×Mo–So, `weekdayLabel`). Ebenen:
  **197** Unit · **126** Integration · **8** SQL-Suiten · **69** Vitest (+4) ·
  Durchstich 10 · beide Builds grün.
- ✅ **Technikerkalender-Tagesansicht + Umterminieren** (2026-07-17): Neue Seite
  „Plan" (Route/Nav) zeigt pro Techniker die nach Uhrzeit sortierte Tagesagenda des
  gewählten Tages (Vor/Zurück-Stepper + „Heute"), auf Basis der jetzt im DTO
  sichtbaren `scheduledStart/End`. Jeder Termin lässt sich **per Klick umterminieren**
  (Datum/Zeit/Dauer/Techniker, vorbelegt) — dieselbe Konfliktprüfung wie die
  Batch-Terminierung: Migration 017 blockt Überlappungen hart, kein Override; die
  Umterminierung einer schon terminierten Aufgabe ist ein Attribut-Update
  (Scheduled→Scheduled), kein verbotener Selbstübergang. Die Zeit-Arithmetik
  (`slotIso`) wanderte in `lib/plan.ts` und wird von „Aufgaben" + „Plan" GETEILT
  (kein Duplikat). Rein Frontend (nutzt vorhandene Endpoints), daher Backend
  unberührt. Bewiesen: **8** neue pure Unit-Tests (`lib/plan.ts`: localDay-Round-Trip,
  shiftDay über Monats-/Jahresgrenzen, Agenda-Gruppierung/Sortierung, Ausschluss
  von Fremd-Techniker/-Tag/storniert/slotlos, back-to-back-Slots) + Durchstich um
  den Umterminieren-Fall erweitert (schon terminierte Aufgabe wandert auf freien
  Slot). Ebenen: **197** Unit · **126** Integration · **8** SQL-Suiten · **65**
  Vitest (+8) · **Durchstich 10** · beide Frontend-Builds grün.
- ✅ **Terminierung mit Datum in der UI** (2026-07-17): Die im Backend fertige
  Batch-Terminierung (`BulkScheduler` + `POST /tasks/bulk-schedule`) hat jetzt ihre
  Oberfläche. In „Aufgaben" werden ausgewählte Wartungen einem Techniker als
  **Anschlusstermine** in den Tag gelegt (Datum + Startzeit + Dauer je Wartung →
  lückenlose halboffene Slots [Start,Ende), back-to-back = kein Konflikt). Der
  Teilfehler-Report zeigt je Position Erfolg/Fehler samt **Konfliktdetail** (mit
  welcher Anlage der Slot kollidiert); der belegte Termin steht danach in der Liste.
  **Frontend↔Backend erweitert (kein Drift):** `TaskRow`/`TaskDto` exponieren jetzt
  `scheduledStart/End` (vorher unsichtbar), `MaintenanceTask` + `TasksApi.bulkSchedule`
  (real+mock) gespiegelt. **Bewusste Design-Entscheidung / Befund:** Der
  `overrideConflicts`-Pfad des Endpoints wird in der UI NICHT angeboten — Migration
  017 verbietet überlappende Techniker-Slots physisch, ein Override würde von der DB
  ohnehin abgelehnt (der Adapter dreht ihn zum Teilfehler). Konflikte blockieren
  also hart; das hält Mock und Backend deckungsgleich. Nebenbei: `KnownNetworks`
  → `KnownIPNetworks` (ASPDEPR005 weg → Build wieder **0 Warnungen**). Bewiesen auf
  3 Ebenen: Unit-Mock (6 Fälle: Slot gesetzt, Anschluss ok, Overlap blockt,
  anderer Techniker ok, erledigt/Duplikat Teilfehler), Durchstich gegen die echte
  API (Anschlusstermine grün, Slot im DTO sichtbar, Overlap hart abgelehnt, freier
  Slot geht durch), plus alle Bestandsebenen. Ebenen: **197** Unit · **126**
  Integration · **8** SQL-Suiten · **57** Vitest (+6) · **Durchstich 10** (+1).
- ✅ **CI-Pipeline vollständig** (2026-07-17): `.github/workflows/ci.yml` von der
  veralteten Phase-A-Fassung auf den echten Ist-Stand gehoben — **5 Jobs**, jeder
  spiegelt eine Testebene, die die Session lokal fährt: `backend` (restore +
  **NuGet-Schwachstellen-Gate** `grep "has the following vulnerable"` ⇒ exit 1 +
  Release-Build + dependency-freier Unit-Runner `dotnet run`), `integration-tests`
  (postgres:16-Service, `dotnet test Wm.IntegrationTests` — Fixture provisioniert
  DB selbst), `rls-sql-tests` (`bash db/tests/run_tests.sh`, alle 8 SQL-Suiten),
  `frontend` (`npm ci` → `tsc -b` → Vitest → beide Build-Modi inkl.
  `VITE_API_MODE=real`), `durchstich` (frische DB migrieren → Wm.Api auf :5210 →
  echte Frontend-HTTP-Module gegen laufende API, browserlos). **Verifiziert:**
  YAML syntaktisch gültig (`python3 -c "import yaml"` → 5 Jobs); Vuln-Gate beidseitig
  bewiesen (PASS auf sauberer Solution `dotnet list --vulnerable` = keine, würde
  FAILEN bei simulierter Schwachstelle). Läuft erst bei gehostetem Repo — bis dahin
  bleibt die lokale 5-Ebenen-Verifikation die Instanz (Übergabe per Zip, kein GitHub).
- ✅ **Revisionssicheres Aktivitätsprotokoll** (2026-07-14): Die audit_log-Tabelle
  (seit 001, ungenutzt) ist jetzt ein append-only Aktivitätsprotokoll. Migration
  018: semantische `action`-Codes + `summary` (deutsch) + Index; **append-only auf
  Privileg-Ebene** — Massen-Grant aus 002 gab wm_app versehentlich UPDATE/DELETE,
  jetzt entzogen (der SQL-Test AU3/AU4 hat genau das aufgedeckt). `AuditLogger`
  (best-effort, Actor aus „sub") an den kritischen Aktionen: Scharfschalten/
  Versand-Einstellungen, Benutzer anlegen/ändern, Protokoll-Abschluss (nur beim
  ersten, idempotenz-sicher), Verkaufschancen-Status. `GET /api/audit` admin-only,
  paged, Actor-Name per Join; Einstellungen → „Aktivitätsprotokoll". Bewiesen auf
  3 Ebenen: Integration (Aktion→Eintrag, admin-only 403, RLS), SQL (append-only:
  UPDATE/DELETE verweigert), Durchstich (Actor aufgelöst). Ebenen: **197** Unit ·
  **126** Integration · **8** SQL-Suiten · **51** Vitest · Durchstich 9.
- ✅ **Voll-Review + Härtung** (2026-07-14): tiefer Durchgang Datei für Datei.
  Behoben (jeweils mit Test): **(Sicherheit/Korrektheit)** ForwardedHeaders —
  hinter Caddy teilten sich sonst ALLE Clients einen Rate-Limit-Eimer und die
  ICS-Feed-URL wurde mit dem internen `http://api:8080` statt `https://<domain>`
  gebaut; Frontend-401-Handling — tote/widerrufene Sitzung führt jetzt zur
  Anmeldeseite statt stiller Fehler. **(Performance)** Migration 016 — 7 fehlende
  FK-Indizes (Postgres legt für FKs keine an → Seq-Scans + langsame FK-Prüfungen).
  **(Robustheit)** `/health/ready` prüft die DB-Verbindung (Liveness `/health`
  bleibt reine Prozess-Probe). **(UX)** „Heute" defaultet auf den eingeloggten
  Nutzer statt einer fest verdrahteten Mock-Techniker-ID. Ebenen nach Review:
  **196** Unit · **120** Integration (+2) · **6** SQL · **51** Vitest · Smoke-Test grün.
- ✅ **BulkScheduler-Doppelbuchung behoben** (Folge-Slice zum Review, 2026-07-14):
  Das im Review gefundene TOCTOU-Fenster ist geschlossen. Migration 017 —
  GiST-Ausschluss-Constraint (`btree_gist`) verbietet überlappende
  Techniker-Zeitfenster PHYSISCH (halboffen `[start,ende)`, identisch zur
  App-Logik; storniert/anderer Techniker/Anschlusstermine bleiben erlaubt) — egal
  über wie viele parallele Transaktionen der Schreibversuch kommt. Der Adapter
  schreibt jede Buchung in EIGENER Transaktion und meldet vom DB-Netz abgelehnte
  Positionen als Teilfehler zurück (Semantik von „alles-oder-nichts" auf
  per-Aufgabe umgestellt — Teilfehler-Prinzip). Bewiesen auf 3 Ebenen: Unit
  (Service dreht abgelehnte Position auf Fehler), Integration (Adapter lehnt
  Overlap ab, terminiert die gültige trotzdem), SQL-Suite
  (`schedule_overlap_test.sql` S1–S5 als wm_app). Ebenen: **197** Unit · **122**
  Integration · **7** SQL-Suiten · **51** Vitest.
- ✅ **D4-Software fertig** (2026-07-14): Testmodus steuerbar (Banner + Org-Versand-
  Einstellungen, admin-only), Go-Live-Smoke-Test (`deploy/smoke-test.mjs`, lokal
  grün inkl. PDF) + Pilot-Runbook (`deploy/PILOT.md`). Live-Betrieb = Nutzeraktion.
  Ebenen: **196** Unit · **118** Integration · **6** SQL · **51** Vitest · Durchstich 9.
- ✅ **C3/C4 + Benutzerverwaltung (AP 2.x) fertig** (2026-07-14): ICS-Feed- und
  CSV-UI angebunden (Frontend-Drift zu); Benutzer-/Techniker-Verwaltung
  (backend admin-only + /me + UI). Ebenen: **196** Unit · **113** Integration ·
  **6** SQL · **51** Vitest · Durchstich 8 Fälle. Details unten (Phase C / AP 2.x).
- ✅ **Phase D (Deploy) D1–D3 fertig** (2026-07-14): API-Image (nur MCR) gebaut,
  PDF-Render im Container + **voller C5-Kernpfad grün gegen den containerisierten
  API**, `migrate.sh` idempotent, Frontend-Build grün, Compose validiert. Nur D4
  (echter Pilot) braucht den realen Server. Details/Grenzen unter Phase D.
- ✅ **C5 „arbeitsfähig" ERREICHT** (2026-07-14): echter Browser-E2E-Kernpfad
  grün (Registrieren → … → signiertes Protokoll → PDF-Download). Ebenen:
  **196** .NET-Unit · **107** Integration · **6/6** SQL-Suiten · **51** Vitest ·
  **E2E grün** (`frontend/e2e/run-e2e.sh`) · tsc sauber. Details unter Phase C.
- ✅ **191** .NET-Tests · **67** EF-Integrationstests (43 B3 + 24 B4) · **5/5**
  SQL-Suiten (jetzt inkl. Migration 010) · **51** Vitest · tsc sauber
- ✅ **B1/B2 VERIFIZIERT**: Wm.Infrastructure + Wm.Api kompilieren erstmals
  (NuGet verfügbar!), `dotnet build` sauber ohne Warnungen
- ✅ **B3 abgeschlossen**: Enum-Roundtrip (alle 8 Enums, jeder Wert, inkl. NULL),
  Schema-Abgleich, RLS über EF — gegen echtes PostgreSQL 16, lokal + CI
- ✅ **B4 abgeschlossen**: alle 9 Port-Adapter + Migration 010 + DI-Komposition,
  24 Adapter-Integrationstests, 2 Mutationen getötet (Details unten)
- ✅ **B5 abgeschlossen**: Auth komplett (Migration 011, AuthService, JWT,
  Endpoints, Rate-Limit), 8 Integrationstests + SQL-Suite A1–A4 + HTTP-Smoke
- ✅ **B6 abgeschlossen**: ALLE Endpoints des Vertrags (§2–§9) + Migration 012.
- ✅ **B7+B8 abgeschlossen** — **PHASE B KOMPLETT (B1–B8)**. Mail-Versand
  (MailKit/SMTP + Logging-Fallback) und Hangfire-Jobs (Generierung, Reminder
  Plan→Send, Digest) je Org-Scope. Aktueller Ist-Stand: **195** .NET · **104**
  Integration (HTTP+EF+Jobs) · **6/6** SQL-Suiten · **51** Vitest · tsc sauber
- ✅ **Phase A abgeschlossen** (A1–A4), siehe unten

## Session 2026-07-13 (Fortsetzung) — B7 Jobs + B8 Mail (Phase B abgeschlossen)
- **B8 Mail**: MailKit-SMTP-Adapter (Dev: Mailpit) + LoggingMailTransport-
  Fallback (ohne SMTP-Host wird nur geloggt — nichts geht versehentlich raus).
  EmailSender (Testmodus-Banner im Betreff) + InternalMailSender (Digest).
  AddWmMail aktiviert die in B4 zurückgestellten ReminderSend-/WeeklyDigest-
  Services. Template-Rendering minimal (Port liefert nur Template-Namen).
- **B7 Jobs**: Migration 013 (org_job_read-Policy TO wm_migrator, ADR-0008 —
  KEIN BYPASSRLS). OrgEnumerator (Migrator-Verbindung, Dummy-Org gegen
  tenant_isolation). MaintenanceJobs: GenerateAll / RunReminders (Plan→Send,
  Reihenfolge!) / RunWeeklyDigest — je Org via TenantScopeRunner, Fehler pro Org
  isoliert (ein defekter Mandant killt den Lauf nicht). Hangfire gated hinter
  Jobs:Enabled (Dev/Test laufen ohne Hangfire-Server), Cron 02/03/Mo-06 Uhr.
- **Job-Tests (Integration, echtes PG)**: OrgEnumerator sieht alle Orgs über die
  Policy; RunReminders plant+sendet end-to-end im Testmodus (Umleitung an
  Betriebsadresse, [TESTMODUS]-Banner) — beweist B7+B8 zusammen; leerer Fall
  sendet nichts. Fake-IMailTransport zählt statt zu senden.
- Neue Pins: MailKit 4.17.0 · Hangfire.AspNetCore 1.8.23 · Hangfire.PostgreSql 1.21.1.
- **Betriebs-Config (ENV in Prod):** Auth__JwtSecret, Feed__Secret (Pflicht
  außerhalb Dev), Mail__Host/Port/FromEmail (leer ⇒ Logging), Jobs__Enabled=true
  aktiviert Hangfire, ConnectionStrings__Migrator (für OrgEnumerator).

## Session 2026-07-13 (Fortsetzung) — B6 Endpoints (Vertrag §2–§9)
In 5 vertikalen Slices (je committed, je HTTP-integrationsgetestet über
WebApplicationFactory gegen die echte Fixture-DB):
- **B6a Fundament + CRM**: DomainExceptionHandler (RFC-7807: Transition→409,
  Freeze P0001→409, Unique 23505→409, *NotFound→404, Incomplete/Validierung→422),
  Paged/PageParams, Validator (ADR-0004: von Hand statt FluentValidation),
  SearchNormalization. CustomerRepository (Soft-Delete per WHERE, Consent-
  Zeitstempel). WmApiFactory-Testinfra (echter Register-Flow → Bearer + orgId).
- **B6b Assets/Plan**: Property/Room/Asset-CRUD (FK-Parent→404), Katalog-Suche
  (ä→a ≡ Mock — BEFUND: Mock-Kommentar verspricht „ae", Code liefert nur „a"),
  Plan PUT→Recalc {plan,deleted,created}, DELETE→Regel-6, generate.
- **B6c Tasks**: neuer BulkAssignService (Domäne, 1:1 mockTasks.bulkAssign,
  4 Paritätstests), TaskQueryRepository, global SnakeCaseLower-Enums
  ('in_progress'), Status/BulkAssign/BulkSchedule. BEFUND: EF übersetzt Sort/
  Filter nur über ANONYME Zwischentypen, nicht über benannte records.
- **B6d Protokolle** (Kern-E2E): Migration 012 (Item-Mangel-Entwurf), Start
  idempotent per Client-UUID + Template-Instanziierung (Plan-Override ?? Katalog-
  Default), PatchItem echt-partiell (Freeze→409), complete lesend-idempotent +
  Defect-Materialisierung. BEFUND: complete liefert das Protocol (httpApis-
  Referenz), nicht den Vertrag-Text {hash,wasAlreadyComplete}.
- **B6e Defects/Feed/CSV**: DefectService-Pipeline + Anzeige-Join, /me/feed-url
  (Ausgeben/Rotieren) + anonymer /feed/{token}.ics (außerhalb Auth, MapInbound
  Claims=false für sub), CSV-Export (BOM+Streaming) + Import (multipart, Dedup).
- Mutationsproben je Slice getötet (Soft-Delete-Filter, Defect-Materialisierung).

## Session 2026-07-13 (Fortsetzung) — B5 Auth
Umsetzung exakt nach Vertrag §1 + Entscheidung 2; alle Entwurfsentscheidungen
in **ADR-0007** (eigener app_user-Flow statt Identity-Schema, global eindeutige
E-Mail als V1-Produktentscheidung, GUC-Policy-Lookups für Login/Refresh,
HS256, Rotation mit Diebstahl-Erkennung, Cookie-Transport).
- Migration 011: ux_app_user_email_global, login_email_lookup- +
  refresh_token_lookup-Policy, refresh_token-Tabelle (nur SHA-256-Hashes).
  Neue SQL-Suite `auth_rls_test.sql` (A1–A4) in run_tests.sh — jetzt 6 Suiten.
  Stolperer dabei: feste UUIDs kollidierten mit der RLS-Suite (bekanntes
  Nicht-Idempotenz-Thema) → eigener a-Präfix-UUID-Raum.
- Wm.Infrastructure/Auth: TokenService (JWT HS256 + 256-Bit-Refresh),
  AuthService (Register atomar, Login ohne Enumeration, Refresh-Rotation,
  Logout idempotent). Wm.Api: JwtBearer-Validierung, TenantClaimMiddleware
  (org-Claim → RLS-Kontext), Rate-Limit 10/min/IP auf /api/auth, Endpoints
  mit HttpOnly-Cookie (Secure außerhalb Dev, Path=/api/auth).
- **Mutationsanalyse mit Erkenntnis:** expliziter RevokedAt-Check deaktiviert ⇒
  Test blieb GRÜN — äquivalenter Mutant, weil die atomare Rotations-Guard
  (UPDATE … WHERE revoked_at IS NULL ⇒ 0 Zeilen ⇒ revoke-all) denselben Fall
  fängt. Beide Netze deaktiviert ⇒ Test rot. Ergebnis: zwei unabhängige
  Sicherheitsnetze, Test prüft Verhalten statt Implementierung.
- **HTTP-Smoke gegen laufende API** (echter Boot, echte DB): 201 Register mit
  org-Claim im JWT, 409 Dublette, 401 falsches Passwort, 200 Login mit
  wm_refresh-Cookie, 200 Refresh (Rotation), 204 Logout, 401 danach, 429 ab
  Limit. Dev-JwtSecret wird pro Prozessstart zufällig erzeugt (nichts committet).
- Neue Pins: Microsoft.Extensions.Identity.Core 10.0.9 ·
  Microsoft.IdentityModel.JsonWebTokens 8.19.1 · JwtBearer 10.0.9.

## Session 2026-07-13 (Fortsetzung) — B4
**Migration 010** (`reminder_settings_feed`): organization.external_reminders_enabled
+ reminder_lead_days (CHECK 1–90), app_user.ics_token_version, app_config
(systemweit, wm_app NUR SELECT — Kill-Switch legt der Betreiber um, nie die App),
feed_user_lookup-Policy auf app_user (permissive SELECT-Policy über
transaktionslokales GUC app.feed_user, NULLIF-gehärtet gegen ''::uuid).

**B4-Entscheidungen (im Code dokumentiert):**
- Tx-Helfer (`Persistence/Tx.cs`): Adapter sind selbst-transaktional (Pflicht
  wegen set_config), nutzen aber eine laufende Transaktion mit (komponierbar).
- InsertTasks/Enqueue per raw SQL mit ON CONFLICT DO NOTHING (EF kann das nicht;
  Portvertrag verlangt überspringen statt werfen). organization_id dabei explizit.
- Protocol.CompleteAsync filtert auf status=draft: der Race-Verlierer sieht
  0 Zeilen und wirft InvalidOperationException (→ B6: 409), OHNE in den
  Freeze-Trigger zu laufen; der Trigger bleibt letzte physische Instanz
  (per Mutation bewiesen: Filter raus ⇒ Trigger-Fehler ⇒ Test rot).
- Feed-Lookup: Dummy-Org (Null-UUID) + app.feed_user, beide transaktionslokal;
  GetFeedUserAsync setzt danach tenant.OrganizationId (Portvertrag). Getestet:
  Lookup ohne Kontext, inaktiv/unbekannt ⇒ null, Events strikt user-gebunden,
  Folge-Queries auf gepoolter Connection unbeschädigt (NULLIF-Beweis).
- DI: AddWmInfrastructure registriert nur heute Auflösbares —
  ReminderSendService/WeeklyDigestService kommen mit den Mail-Sendern in B8,
  IcsFeedService mit dem Feed-Secret in B6 (ValidateOnBuild-Falle vermieden).
- KEIN ICustomerRepository-Port vorhanden — Kunden-CRUD entsteht in B6 direkt
  am Endpoint; der Soft-Delete-per-WHERE-Vertragspunkt ist in den B4-Adaptern
  (Candidates, HasValidConsent) bereits eingehalten und getestet.

**Mutationsanalyse B4:** (a) status=due-Filter aus DeleteUnscheduledFuture
entfernt ⇒ Test rot (terminierte Aufgabe gelöscht). (b) draft-Filter aus
CompleteAsync entfernt ⇒ Test rot (Doppel-Complete läuft in Freeze-Trigger,
falsche Exception). Beide zurückgedreht, alles grün.

## Session 2026-07-13 — B1/B2-Verifikation + B3 (erste Session MIT NuGet)
**Kompilierbefunde B2** (KEINER war die vorab markierte Risikostelle):
1. `TenantTransactionInterceptor`: EF-10-Signatur ist
   `TransactionStartedAsync(DbConnection, TransactionEndEventData, DbTransaction
   result, CT) → ValueTask<DbTransaction>`. Zusätzlich Sync-Pfad
   (`TransactionStarted`) überschrieben — `BeginTransaction()` ohne Async lief
   sonst am `set_config` vorbei (fail-closed bliebe, aber sync-Zugriffe tot).
2. Fehlendes `using Wm.Domain.Messaging` (Notification) in WmDbContext.
3. `TaskStatus`-Kollision mit System.Threading.Tasks → using-Alias.
4. Die VORHERGESAGTE Schwachstelle traf zu, nur anders: ValueConverter-Lambdas
   sind Expression Trees — `out var`/`throw` verboten (CS8198/CS8188). Strikte
   Lookups nach `ToDb`/`FromDb`-Methoden ausgelagert. `MapEnumNullable` radikal
   vereinfacht: EF reicht NULL am Converter vorbei, Non-Null-Converter direkt
   auf die nullable Property (durch `ProtocolItemResult_Null_Roundtrip` bewiesen).

**B3-Befund (ECHT, nur durch Integrationstest auffindbar):** Die Domäne hat
bewusst keine Navigations zu Organization/Plan/Task ⇒ EF kannte den FK-Graphen
nicht und sortierte Inserts in EINEM SaveChanges falsch (asset VOR organization,
23503). Fix: alle FK-Beziehungen der Migrationen explizit in `WmModelConfig`
(`ApplyForeignKeys`), DeleteBehavior spiegelt DB (Restrict; Ausnahme
protocol_item = Cascade wie 008). Hätte sonst jeden B4-Adapter getroffen.

**Mutationsanalyse B3:** (a) Map-Wert `in_progress`→`inprogress` verfälscht ⇒
Roundtrip rot (23514 CHECK). (b) `set_config` im Interceptor deaktiviert ⇒
alle 7 RLS-Tests rot (Seed scheitert fail-closed). Beide zurückgedreht, grün.

**Abweichung von der B3-Planung (Begründung):** KEIN Testcontainers — in dieser
Umgebung läuft kein Docker-Daemon. Stattdessen verbindet sich die Fixture per
PGHOST/PGUSER/PGPASSWORD (Defaults localhost/postgres/postgres) und
provisioniert die DB selbst: DROP+CREATE+alle Migrationen je Testlauf. Gleiches
Muster wie run_tests.sh, gleicher CI-Service (postgres:16, eigener Job
`integration-tests`). DB-Name MUSS `wartungsmanager` sein (002 grantet CONNECT
hart auf den Namen) ⇒ SQL-Suite und Integrationstests nie parallel starten.
Die Wm.Tests-Portierung nach xUnit (Original-B3-Notiz) wurde NICHT gemacht —
der eigene Runner funktioniert; Portierung wäre Fleiß ohne Erkenntnisgewinn.

## Review-Befunde 2026-07-09 (alle behoben + mutationsgetestet)
1. **BulkScheduler (ECHT, live-Repro):** Umterminierung einer bereits terminierten
   Aufgabe schlug fehl („Scheduled → Scheduled nicht erlaubt") — die Zustands-
   maschine kennt keine Selbstübergänge, aber Umterminierung ist ein
   Attribut-Update. Fix: explizite Reschedule-Ausnahme NUR für Scheduled;
   3 neue Tests inkl. Gegenprobe (Confirmed/InProgress/… bleiben gesperrt).
   Alle 182 Alt-Tests waren grün ⇒ echte Suitelücke, jetzt geschlossen.
2. **Frontend-Parität Defects:** Mock + UI erlaubten JEDEN Statusübergang
   (open→done ohne Angebot, Reaktivierung aus done) — gegen das echte Backend
   409er. Fix: `lib/defectTransitions.ts` spiegelt die DefectStateMachine,
   Mock wirft, UI bietet nur erlaubte Ziele an (terminal = Badge). +4 Vitest.
   Zusätzlich Tiebreak-Sortierung localeCompare → Codepoint (Backend: Ordinal).
3. **ICS-Escaping:** einsames `\r` (ohne `\n`) blieb roh im Output — illegales
   Steuerzeichen zerstört die ICS-Zeilenstruktur. Fix + Test (inkl. Nachweis,
   dass `\r\n` durch die Ersetzungskette kein Doppel-Escape bekommt).

## Bewusst NICHT als Fehler gewertet (geprüft, Entwarnung)
- WeeklyDigest „unbestätigt" zählt Scheduled-Tasks: korrekt, denn `Confirmed`
  ist ein eigener Status — Scheduled = terminiert-aber-unbestätigt.
- ProtocolCompletionService: ECHTER paralleler Doppel-Complete (nicht Retry)
  liefe in den Freeze-Trigger und erhielte einen Fehler. Akzeptiert:
  Sicherheit vor Komfort; der EF-Adapter übersetzt den Triggerfehler in 409.
- CsvExport-Apostroph vor `-`: dokumentierter Injection-Trade-off (ADR-Notiz).

---

# DER PLAN — vom heutigen Stand zur arbeitsfähigen Software

**Definition „arbeitsfähig":** Ein SHK-Betrieb kann sich registrieren, Kunden/
Objekte/Anlagen anlegen, Wartungspläne führen, Aufgaben terminieren, mobil
Protokolle mit Unterschrift abschließen, PDFs erhalten, Erinnerungen versenden
— gegen eine ECHTE Datenbank, hinter echter Auth, deploybar per Docker Compose.

**Lagebild:** Domänen- und Anwendungslogik sind fertig und testhart (186 Tests).
Was fehlt, ist ausschließlich die VERDRAHTUNG: EF-Adapter für die Ports, API-
Endpoints, Auth, Frontend-Umstellung Mock→HTTP, Jobs, PDF, Deploy. Nichts davon
ist fachliches Neuland — es ist Infrastruktur um einen fertigen Kern.

## Phase A — Restarbeiten OHNE NuGet (in dieser Sandbox machbar) ✅ ABGESCHLOSSEN 2026-07-09
- [x] **A1 WeeklyDigestService**: gegen `IWeeklyDigestDataPort` + `IInternalMailSender`
      verdrahtet. Entscheidung „leerer Digest wird dennoch gesendet" (beruhigende
      Montags-Mail) zentral im Service, mutationsgetestet. 5 Orchestrierungs-Tests.
- [x] **A2 Property/Asset-Edit-UI**: `AnlageBearbeitenFormular` in `AnlagenZeile`
      ergänzt — alle Asset-Felder editierbar, partielles Update erhält Zuordnung.
      (Objekt-Edit existierte bereits; nur Anlagen-Edit fehlte.)
- [x] **A3 API-Vertragsdokument**: `docs/api-contract.md` — jeder Endpoint aus
      Service ODER Frontend-Typ abgeleitet, gegen Code verifiziert. **Alle 5 vormals
      offenen B-Entscheidungen jetzt ENTSCHIEDEN** (bulk-assign/schedule als zwei
      Vorgänge; Refresh-Token HttpOnly-Cookie; DTO-Mapping handschriftlich;
      Plan-PUT-Antwort; Defect-Aggregat additiv). Phase B = reine Umsetzung.
- [x] **A4 Frontend-API-Schalter**: `src/api/http/{client,httpApis}.ts`,
      `VITE_API_MODE=real` schaltet Mock→HTTP. tsc + beide Builds grün.
      Real-Bundle kleiner (Mock wird tree-shaked). Integrationstest = Phase C.
      Befund gefixt: `erasableSyntaxOnly` verbot Parameter-Properties in ApiError.
- [x] **CI-Workflow gehärtet** (`.github/workflows/ci.yml`): ECHTER Befund —
      referenzierte `Wartungsmanager.sln` existiert nicht (Datei ist `.slnx`).
      Korrigiert + expliziter `dotnet restore` vorangestellt (sonst scheitert der
      EF-Build vor dem Paket-Download). Frontend-Job um `tsc --noEmit` und
      `VITE_API_MODE=real`-Build erweitert. **Die CI ist damit das Sicherheitsnetz
      für Phase B** — sie baut Wm.Api/Wm.Infrastructure mit NuGet-Zugang, den die
      Sandbox nicht hat (heute erneut empirisch bestätigt: api.nuget.org → 403).

## Phase A — Restarbeiten OHNE NuGet — (Original-Checkliste, erledigt)
- [ ] **A1 WeeklyDigestService**: Digest-Logik (fertig, getestet) als Application-
      Service gegen Port verdrahten (Muster: ReminderPlanningService). ~1 Slice.
- [ ] **A2 Property/Asset-Edit-UI**: dokumentierte Lücke schließen —
      updateProperty/updateAsset existieren im Mock, Formulare fehlen.
- [ ] **A3 API-Vertragsdokument**: `docs/api-contract.md` — alle Endpoints mit
      Route, DTO, Statuscodes aus den vorhandenen Services ableiten. Das ist die
      Blaupause für Phase B und verhindert Ad-hoc-Design unter NuGet-Zeitdruck.
- [ ] **A4 Frontend-API-Schalter**: `src/api/index.ts` bekommt einen ENV-Schalter
      Mock↔HTTP (`VITE_API=mock|http`), HTTP-Implementierung gegen A3-Vertrag
      geschrieben (kompiliert & typgeprüft; Integrationstest erst Phase C).

## Phase B — EF-Adapter + API (BRAUCHT NuGet: lokale Maschine oder CI)
> **Verifikationsmodus (Weg B gewählt):** Der Code hier wird gegen die vorhandenen
> Interfaces/Verträge geschrieben und ist NICHT lokal kompiliert (NuGet-403).
> Die GitHub-CI (`.github/workflows/ci.yml`, Backend-Job) baut+restored die
> EF-Projekte und ist die Verifikationsinstanz. **Nach jedem Push CI-Status prüfen.**
> Was HIER testbar war, wurde getestet (z. B. `ToSnake` isoliert, 20 Fälle grün).

Reihenfolge strikt, jede Nummer endet grün (in der CI):
- [x] **B1 Restore + Pins**: `Wm.Infrastructure.csproj` — Npgsql.EFCore **10.0.2**,
      Microsoft.EntityFrameworkCore.Design **10.0.4** (recherchiert 2026-07-09,
      stabile Releases). Kein EFCore.NamingConventions (ADR-0003).
- [x] **B2 WmDbContext scharf**: `WmModelConfig.Apply` — snake_case (getestet),
      Singular-Tabellennamen, **ADR-0005: alle 8 Enums per HasConversion<string>**
      mit exakten DB-Textwerten inkl. Sonderfälle (InProgress→in_progress, Na→na).
      Strikte Rückkonvertierung (unbekannter DB-Wert wirft). `created_at` als
      DB-generiert markiert. In OnModelCreating vor dem Tenant-Filter verdrahtet.
      Tenant-Interceptors (transaktionslokales set_config) existierten bereits.
      ADR-0003 geschrieben. ✅ **VERIFIZIERT 2026-07-13**: kompiliert + 43
      Integrationstests grün (inkl. FK-Nachrüstung `ApplyForeignKeys`, s. o.).
- [x] **B3 Integrationstest-Fundament (AP 1.3)** ✅ 2026-07-13:
      `backend/tests/Wm.IntegrationTests` (xUnit, echtes PG statt Testcontainers,
      s. Abweichungs-Notiz oben). Pflichttest 1: Enum-Roundtrip JEDES Werts aller
      8 Enums via EF (CHECK validiert physisch) + Roh-Text-Gegenlese (Doppel-
      buchführung) + NULL-Fall. Pflichttest 2: Schema-Abgleich EF ⊆ DB inkl.
      Nullability-Falle (EF nullable vs. DB NOT NULL ohne Default) + Gegenprobe
      15 Entities. Pflichttest 3: RLS über EF — Org-Isolation (Liste + Id-Query),
      IgnoreQueryFilters hält stand (Defense in Depth), fail-closed EF-seitig
      (RequiredOrganizationId wirft) UND DB-seitig (PostgresException ohne
      set_config), Auto-OrganizationId per Interceptor, Einschleusen fremder
      Org scheitert an WITH CHECK (42501), Cross-Org-UPDATE ändert 0 Zeilen.
      **WICHTIGES BETRIEBSMUSTER für B4+: explizite Transaktion um JEDE Unit of
      Work** — erst BeginTransaction feuert den set_config-Interceptor; ein
      SELECT/SaveChanges ohne Transaktion scheitert als wm_app IMMER (fail-closed).
- [x] **B4 Port-Adapter** ✅ 2026-07-13: alle 9 Ports als EF-Adapter in
      `src/Wm.Infrastructure/Adapters/` + Migration 010 + `AddWmInfrastructure`.
      Alle Vertragspunkte umgesetzt UND integrationsgetestet (24 Tests):
      InsertTasks skip-on-conflict (auch: storniert blockiert nicht),
      DeleteUnscheduledFuture nur due & > ref, GetFeedUser org-übergreifend
      via Policy dann strikt user-scoped, Soft-Delete per WHERE,
      PersistScheduled + CompleteAsync atomar (Rollback bewiesen),
      Enqueue-Dedup, Kill-Switch fail-closed. Details im Sessionblock oben.
- [x] **B5 Auth (AP 2.1)** ✅ 2026-07-13: JWT + Refresh-Rotation (HttpOnly-
      Cookie), Registrierung legt Organization + Admin atomar an, Diebstahl-
      Erkennung, Rate-Limit, TenantClaimMiddleware. ADR-0007. 8 Integrations-
      tests + SQL A1–A4 + HTTP-Smoke gegen laufende API. Sessionblock oben.
- [x] **B6 Endpoints** ✅ 2026-07-13: ALLE Endpoints §2–§9 in 5 Slices, DTOs
      handschriftlich, zentraler RFC-7807-Handler, BulkAssignService (§5).
      101 HTTP-Integrationstests über WebApplicationFactory. ADR-0004 geschrieben.
      Details im Sessionblock oben. NÄCHSTES: B7 (Hangfire-Jobs) + B8 (Mail).
- [x] **B7 Hangfire-Jobs** ✅ 2026-07-13: MaintenanceJobs (GenerateAll, Reminder
      Plan→Send, WeeklyDigest) je Org-Scope via TenantScopeRunner, Fehler pro Org
      isoliert. Migration 013 + OrgEnumerator (ADR-0008). Hangfire gated. 3 Tests.
- [x] **B8 Mail-Versand** ✅ 2026-07-13: MailKit-SMTP (Dev: Mailpit) +
      Logging-Fallback. EmailSender (Testmodus-Banner) + InternalMailSender.
      Reminder-/Digest-Services aktiviert. Durch den Reminder-Job-Test bewiesen.

## Phase B — (Original-Notizen)

## Phase C — Durchstich & Härtung
- [x] **C1 Frontend↔Backend-Durchstich** ✅ 2026-07-13: `frontend/src/api/http/
      __tests__/durchstich.test.ts` fährt die ECHTEN httpApis-Module (client.ts +
      httpApis.ts) gegen eine laufende Wm.Api. 5 Tests inkl. vollem Protokoll-
      Kernpfad (Kunde→Objekt→Anlage→Plan→Aufgabe→Protokoll starten→Prüfpunkt mit
      Mangel→abschließen→Verkaufschance) — der C5-Kern, nur ohne Browser/PDF.
      **ERGEBNIS: KEIN Drift** — die nie ausgeführte A4-HTTP-Schicht passt zu den
      B6-Endpoints (Routen, Feldnamen, Enum-Drahtwerte, Statuscodes/404→null).
      Test wird ohne WM_API_URL übersprungen (npm test bleibt 51 grün + 5 skip).
      Lauf: DB migrieren → API auf :5210 starten → `WM_API_URL=http://127.0.0.1:5210
      VITE_API_BASE=http://127.0.0.1:5210/api npx vitest run durchstich`.
      Zwei Test-Eigenbefunde (keine Code-Bugs): PUT plan recalculiert schon (kein
      separater generate nötig); Anlagenlabels müssen im geteilten Org-Scope
      eindeutig sein. Verbleibend für „alle Seiten auf HTTP": die UI-Komponenten
      selbst gegen die echte API (Browser) — Teil von C5.
- [x] **C2 PDF (AP 8)** ✅ 2026-07-13: ProtocolHtmlDocument → PDF via
      Playwright/Chromium über eine Node-Brücke (render-pdf.mjs; das .NET-Binding
      hätte Versions-Matching-Risiko mit dem vorinstallierten Browser). ADR-0006:
      bytea in eigener Tabelle protocol_pdf (Migration 014) — NICHT Spalte an
      protocol (Freeze-Trigger blockt sonst das nachträgliche Befüllen). Lazy +
      Cache: erster GET /protocols/{id}/pdf rendert+speichert, weitere liefern
      das gespeicherte PDF (eingefrorenes Protokoll ⇒ nie stale). Draft⇒409,
      unbekannt⇒404. 3 HTTP-Tests gegen ECHTES Chromium (Render-Test skippt ohne
      Browser). Demo-PDF (2 Seiten, Umlaute/Footer/Hash) visuell verifiziert.
      **Deploy-Konsequenz (D):** API-Container braucht Node + Playwright + Chromium.
      Befund beim Test: Seed muss den echten Flow nachbilden (Items im Draft
      anlegen, DANN completed) — sonst blockt der Item-Freeze-Trigger den Insert.
- [x] **C3 ICS-Feed live** ✅ 2026-07-14: Backend war fertig (anonymer Endpoint
      außerhalb Auth, 404-einheitlich, HMAC + tokenVersion-Widerruf; ICS ist
      RFC-5545-konform — Folding auf 75 Oktette UTF-8-sicher, CRLF, Escaping, UTC).
      **Geschlossene Lücke: Frontend-Drift** — es gab keine UI. Neu: `feedApi`
      (real+mock), Einstellungen-Seite „Kalender-Abo" (URL anzeigen/kopieren/
      rotieren). **Live verifiziert** (Durchstich, echter Client↔API): getUrl →
      gültiges VCALENDAR-Dokument über anonymen Abruf, Rotieren macht die alte URL
      404. DoD-Rest (echtes Google/Outlook-Abo) braucht die deployte URL (Phase D).
- [x] **C4 CSV-Import/Export** ✅ 2026-07-14: Backend war fertig (Export streaming,
      UTF-8-BOM, `;`+CRLF, Formel-Injection-Härtung; Import multipart mit
      imported/skipped/errors). **Geschlossene Lücke: Frontend-Drift** — neu:
      `CustomersApi.exportCsv/importCsv` (real+mock), Buttons auf der Kunden-Seite
      (Export-Download, Import mit Ergebnisbericht). **Live verifiziert**
      (Durchstich): Import zählt korrekt (1 importiert, 1 übersprungen, ≥1 Fehler),
      Export trägt BOM und die importierte Zeile. Durchstich jetzt 7 Fälle.
- [x] **C5 E2E-Kernpfad** ✅ 2026-07-14: Ein echter Browser-Test (Chromium via
      global installiertem Playwright) fährt die UI gegen die ECHTE API im
      real-Modus: Registrieren → Kunde → Objekt → Anlage (Katalogtyp Gastherme,
      bringt Checkliste) → Plan → Aufgabe → Wartung starten → Checkliste + echte
      Canvas-Unterschrift → abschließen → **PDF-Download** (58 KB, `%PDF`, mit
      eingebetteter Unterschrift). Dieser eine grüne Lauf IST „arbeitsfähig".
      Skript: `frontend/e2e/kernpfad.mjs`; Orchestrierung `frontend/e2e/run-e2e.sh`
      (frische DB migrieren → API :5000 → Vite :5173 → Browser → Abbau).
      **Drei Lücken geschlossen, die C5 erst möglich machten** (der Plan hatte
      Auth-UI auf „AP 2.1 später" vertagt, aber der Kernpfad beginnt mit
      Registrieren):
      1. **Auth-UI + Gate:** `pages/Anmelden.tsx` (Login/Register), `auth/
         AuthContext.tsx` (Access-Token im RAM, stiller Refresh beim Laden +
         Timer, Abmelden), `App.tsx` hinter dem Gate. Auth-API real+mock
         (`createHttpAuth`/`createMockAuth`), im HTTP-Client verdrahtet. Der
         Mock-Modus bleibt „offen" (auto-angemeldet) — Demo ohne Backend bleibt
         reibungslos.
      2. **Unterschrift persistiert (ADR-0009, Migration 015):** Bisher landete
         das Signaturbild nie in der DB (`Signature: null` im PDF). Jetzt reist es
         als PNG-Data-URL im `complete`-Request und wird im selben atomaren
         `draft→completed`-UPDATE gespeichert (Freeze-Trigger lässt genau diesen
         Übergang durch), danach im PDF gerendert.
      3. **PDF-Download-Knopf** in der Abgeschlossen-Ansicht + Blob-Fetch mit
         Bearer (`apiFetchBlob`/`downloadPdf`) — vorher stand dort nur „PDF folgt
         per Job", kein UI-Weg zum PDF.
      **Direktstart** (Ein-Personen-Betrieb): „Wartung starten" direkt aus der
      Aufgabenliste (kein Techniker-Umweg) — nutzt, dass `StartAsync` auf einer
      `due`-Aufgabe erlaubt ist. Terminierung/Zuweisung mit Techniker bleibt für
      einen späteren Slice (braucht Benutzer-/Techniker-Verwaltung, AP 2.x).
      **Testbefund (kein Bug):** Ein frischer Plan (Intervall 12 Mon., ohne
      bevorzugten Monat) legt die erste Fälligkeit auf Anlagemonat+12 — knapp
      HINTER den 12-Monats-Horizont, also noch keine Aufgabe (korrektes
      Domänenverhalten, `TaskGeneration` Regel 3c). Der E2E wählt daher den
      aktuellen Monat als bevorzugten Monat.
      Alle Ebenen grün: 196 .NET-Unit · 107 Integration · 6 SQL-Suiten · 51
      Vitest · E2E grün (run-e2e.sh).

## Phase D — Deploy (Hetzner)
Alle Artefakte unter `deploy/` (+ `docs/decisions/ADR-0010`). Details/Anleitung:
`deploy/README.md`. In DIESER Sandbox real verifiziert, wo möglich (siehe unten).
- [x] **D1 Docker-Images** ✅ 2026-07-14: `Dockerfile.api` (ADR-0010: 2-Stufen,
      **nur mcr.microsoft.com** — SDK-Build → self-contained → Playwright-Image
      als Runtime, so kommen Node+Chromium fertig mit; `api.package.json` pinnt
      playwright 1.56.1). `Dockerfile.frontend` (Vite-Build → Caddy). `Caddyfile`
      (SPA + Reverse-Proxy /api+/health, Auto-HTTPS). `compose.prod.yml` (5 Dienste,
      PG-Volume, Secrets aus `deploy/.env`, `.env.example` als Vorlage; `.dockerignore`).
      **Verifiziert:** API-Image gebaut (4,09 GB); PDF-Render IM Container grün
      (`%PDF`); Container bootet in Prod-Konfig (Jobs an, `/health` ok); **voller
      C5-Kernpfad grün GEGEN den containerisierten API** (Browser → signiertes PDF
      ~38 KB); Frontend-Build (`VITE_API_MODE=real`) grün.
- [x] **D2 Migrationslauf** ✅ 2026-07-14: `deploy/migrate.sh` — idempotent über
      Tracking-Tabelle `schema_migrations` (Checksumme, Append-only-Warnung), läuft
      als Superuser (Migrationen brauchen CREATE ROLE/OWNER), setzt danach die
      **Rollen-Passwörter aus Secrets** (überschreibt die Dev-Defaults aus 002).
      Als `migrate`-Dienst in Compose vor `api` (`service_completed_successfully`).
      **Verifiziert:** 1. Lauf 16 neu, 2. Lauf 0 neu / 16 vorhanden. Neu (damals 016,
      im Cross-Audit auf **019** umbenannt wegen Nummern-Kollision):
      `hangfire`-Schema `AUTHORIZATION wm_migrator` (Hangfire durfte sonst als
      Nicht-DB-Owner sein Schema nicht anlegen → 42501 beim Boot).
- [x] **D3 Backups + TLS** ✅ 2026-07-14: `deploy/backup.sh` (nächtliches `pg_dump
      | gzip`, Rotation über `BACKUP_KEEP_DAYS`, Off-Site-Hinweis rclone/S3) als
      `backup`-Dienst. TLS: Caddy Auto-HTTPS (Let's Encrypt) im `Caddyfile`, sobald
      `WM_DOMAIN` ein echter Host ist; Zertifikate im Volume `caddy_data`.
- [~] **D4 Pilotbetrieb** — Software fertig & verifiziert (2026-07-14), der
      eigentliche Live-Betrieb bleibt Nutzeraktion (echter Server/Domain/Betrieb):
      * **Testmodus steuerbar gemacht** (war die Lücke): Org-Versand-Einstellungen
        `GET/PUT /api/org/settings` (admin-only) — Testmodus/Erinnerungen/Vorlauf.
        App-weites **„Testmodus aktiv"-Banner** + Bereich „Einstellungen → Versand"
        mit Go-Live-Rückfrage. Der globale Kill-Switch bleibt bewusst ops-only.
      * **Go-Live-Smoke-Test** `deploy/smoke-test.mjs` (reines HTTP, keine Deps):
        Health → Registrieren → Kunde → Anlage → Plan → Protokoll (signiert) →
        **PDF** gegen die Live-URL. Lokal grün (53 KB PDF). Auch als Health-Probe.
      * **Runbook** `deploy/PILOT.md`: Preflight → Deploy → Smoke → Admin →
        Testmodus → Onboarding → Feedbackschleife → Scharfschalten.
      * Verifiziert: 5 Integrationstests (Default AN, Toggle, 422, admin-only 403,
        RLS), Durchstich-Fall (Toggle wirkt in /me). Alle Ebenen grün:
        196 Unit · 118 Integration · 6 SQL · 51 Vitest · Smoke-Test grün.
      (Braucht den echten Server + Domain — nicht in der Sandbox durchführbar.)

### Sandbox-Grenze (ehrlich dokumentiert)
`docker compose up` als Ganzes lief hier NICHT: `postgres:16` und `caddy:2-alpine`
liegen auf Docker Hub, dessen Blob-CDN die Egress-Policy der Sandbox mit 403 blockt
(`mcr.microsoft.com` und npmjs sind frei — daher baut das API-Image). Ersatz-Nachweis:
API-Container gegen **natives** PostgreSQL 16 (identische Migrationen/Rollen), Compose
per `docker compose config` validiert, Frontend über den nachgewiesenen Vite-Build.
Auf dem Zielserver (Hetzner) ziehen die Docker-Hub-Images regulär.

### Bekannter Folgepunkt — ERLEDIGT ✅ 2026-07-14
`Hangfire.PostgreSql` zog transitiv `Newtonsoft.Json` 11.0.1 (NU1903 /
GHSA-5crp-9r3c-p9vr, DoS über tief verschachteltes JSON). Behoben per direktem
Sicherheits-Pin auf 13.0.3 in Wm.Api.csproj (hebt die Auflösung an; Hangfire
1.8.x ist kompatibel; wir selbst nutzen System.Text.Json). Ergebnis:
`dotnet list package --vulnerable` = keine, **Gesamt-Build 0 Warnungen**,
197 Unit + 126 Integration weiter grün (Jobs unberührt).

## Meilenstein-Gates (nach jeder Phase, KEIN Weiterschreiten ohne)
1. Alle Testebenen grün (dann inkl. Integrationstests aus B3)
2. Gesamt-Review nach je 3 abgeschlossenen Nummern (etablierte Kadenz)
3. NEXT.md-Statusblock + Commit + Archiv nach /mnt/user-data/outputs/

## Arbeitsteilung Sandbox ↔ lokale Maschine (WICHTIG)
Phase A läuft hier. **Phase B+ braucht NuGet** — nachweislich geblockt (403).
Optionen: (a) lokal auf deinem Rechner mit Claude Code, (b) CI-Pipeline baut
und testet (Workflow existiert), (c) Sandbox-Netzfreigabe für nuget.org.
Die Architektur (Ports & Adapters) wurde GENAU dafür gewählt: Phase B ist
mechanische Adapter-Arbeit gegen dokumentierte Verträge, kein Neu-Design.

## Festgehaltene Versionen (AP-0.1-Regel)
- .NET SDK 10.0.109 · PostgreSQL 16.14 · Node 22 · React 19.2.7 · Vite 8.1.x ·
  Tailwind 4.3.x · react-router-dom + @tanstack/react-query
- NuGet-Pins (B1, verifiziert 2026-07-13): Npgsql.EntityFrameworkCore.PostgreSQL
  10.0.2 · Microsoft.EntityFrameworkCore.Design 10.0.4 · Tests: xunit 2.9.3 ·
  xunit.runner.visualstudio 3.1.5 · Microsoft.NET.Test.Sdk 18.7.0

## Entscheidungen (ADRs)
- ADR-0003 snake_case-Strategie (bei B2) · ADR-0004 Validierungslib (bei B6)
- ADR-0006 PDF-Ablage: Object Storage vs. bytea (bei C2)
- ADR-0009 Unterschrift als Data-URL im Abschluss (bei C5, Migration 015)
- ADR-0010 Container-Strategie: self-contained .NET auf MCR-Playwright-Image (bei D1)
- ADR-0011 Techniker-Überlappungssperre nur für aktive Buchungen (Cross-Audit, Migration 020)
- ADR-0012 Mangelfoto als Data-URL am Prüfpunkt (Cross-Audit, Migration 021) + hasPhoto-Indikator

## Benutzer-/Techniker-Verwaltung (AP 2.x) ✅ 2026-07-14
Schließt die Lücke, die den Techniker-Umweg bei C5 blockierte — jetzt können
Admins Benutzer/Techniker anlegen, Terminierung/Zuweisung läuft über die UI.
- **Backend:** `UserService` (list/create/update/setPassword, RLS-scoped, Identity-
  Hasher). `GET /api/me` (Profil inkl. Rolle + Org). `/api/users`-CRUD **admin-only**
  über die neue Autorisierungs-Policy „admin" (`RequireRole`, Rolle steckt schon im
  JWT als ClaimTypes.Role). Validierung (E-Mail/Passwort≥10/Rolle), Doppel-E-Mail
  ⇒ 409, **Selbst-Aussperr-Schutz** (eigene Admin-Rolle/Aktivierung nicht entziehbar).
  Keine Migration nötig (app_user existiert seit 001). **6 Integrationstests**:
  /me-Rolle, Admin legt Techniker an (→ zuweisbar + login-fähig), Nicht-Admin ⇒ 403,
  Doppel-E-Mail ⇒ 409 / ungültige Rolle ⇒ 422, Deaktivieren + Selbst-Schutz,
  Mandantenisolation.
- **Frontend:** `meApi` + `usersApi` (real+mock), `AuthContext` lädt `/me` und
  stellt `isAdmin` bereit; Einstellungen-Seite „Benutzer"-Bereich (Liste, Anlegen,
  Rolle/Aktiv ändern) — nur für Admins sichtbar. Damit füllt sich das
  Techniker-Dropdown in „Aufgaben"/„Heute".
- **Live verifiziert (Durchstich, jetzt 8 Fälle):** /me = admin, Admin legt Techniker
  an → erscheint in `technicians()` → Aufgabe per `bulkAssign` zugewiesen
  (technicianId gesetzt).
- Alle Ebenen grün: **196** Unit · **113** Integration (+6) · **6** SQL · **51** Vitest.

## Nächste Schritte
- **Terminierung mit Datum (BulkSchedule) in der UI** ✅ 2026-07-17 (s. Ist-Stand oben).
  Offener Folgegedanke, falls gewünscht: der Techniker-Slot ist jetzt im DTO — eine
  Tages-/Wochenansicht („wer hat wann was") wäre der natürliche nächste Ausbau,
  ebenso das Umterminieren per Klick statt nur über die Mehrfachauswahl.
- **D4 Live-Betrieb** (Nutzeraktion): echten Server + Domain aufsetzen, `deploy/
  PILOT.md` abarbeiten, echten Pilotbetrieb onboarden, echtes Google/Outlook-Abo
  gegen die Live-URL testen (C3-DoD). Die Software dafür ist fertig + smoke-getestet.

## Sandbox-Betriebswissen
- PostgreSQL stirbt zwischen Tool-Aufrufen: `pg_ctlcluster 16 main start`
- SQL-Läufe IMMER via `run_tests.sh` (droppt DB) oder frisch migrieren —
  Tests seeden feste UUIDs und sind gegen eine benutzte DB NICHT idempotent
  (heutiger Stolperer beim Review, kein Code-Fehler)
- Alle psql-Schritte mit `timeout 30` wrappen

## Betriebswissen Remote-Umgebung (Claude Code Cloud, ab 2026-07-13)
- **NuGet funktioniert** (api.nuget.org via Proxy erreichbar) — Phase-B-Blocker weg
- .NET SDK NICHT vorinstalliert: `packages.microsoft.com` ist im Proxy freigeschaltet
  → `apt-get install dotnet-sdk-10.0` (liefert exakt 10.0.109); dot.net-Skript 403
- Kein Docker-Daemon (CLI ja, Socket nein) → kein Testcontainers, keine compose-DB;
  lokales PG 16 nutzen (`pg_ctlcluster 16 main start`, postgres-PW auf 'postgres'
  gesetzt für TCP)
- Integrationstests: `cd backend && dotnet test tests/Wm.IntegrationTests`

## Übergabe-Workflow (Entscheidung Nico, 2026-07-13): KEIN GitHub
- Das Projekt wird NICHT zu GitHub gepusht. Quelle der Wahrheit ist dieses
  eingebettete Git-Repo (`wartungsmanager/.git`) mit vollständiger Historie.
- Session-Ende-Ritual: NEXT.md aktualisieren → committen → `wartungsmanager/`
  INKLUSIVE `.git/` als Zip packen (ohne bin/obj/node_modules/dist) und an
  Nico senden. Session-Start: Zip entpacken, `git log` lesen, weiterarbeiten.
- `.github/workflows/ci.yml` bleibt im Projekt gepflegt — sie ist die
  Blaupause für jede künftige CI (läuft nur, wenn das Repo doch mal irgendwo
  gehostet wird); die Verifikation passiert bis dahin LOKAL in der Session
  (alle vier Testebenen, siehe Ist-Stand).
