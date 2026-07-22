# ADR-0019: Offline-Start eines Protokolls per Vorlagen-Cache + Positions-Reconciliation

Status: akzeptiert (2026-07-22, Offline-Härtung) · Nutzerentscheidung „Ansatz A" · Bezug: ADR-0009 (Freeze), ADR-0016 (Outbox), lib/offlineProtocol.ts, ProtocolRepository.GetChecklistForTaskAsync

## Kontext
Nach 1.3 (offline ERFASSEN) und der Read-Cache-Härtung (offline EINSEHEN) fehlte
das offline **STARTEN** eines neuen Protokolls — der reale Feldfall „im Keller des
nächsten Hauses ohne Netz die Wartung beginnen". Zwei harte Fakten:
- Es gab **keinen Endpoint**, der die Checkliste einer Aufgabe liefert — der Client
  konnte das Protokoll-Gerüst offline gar nicht bauen.
- Der Server **adoptiert zwar die Client-Protokoll-Id** (`protocol.Id = clientProtocolId`,
  idempotent), vergibt die **Item-Ids** aber selbst (`Guid.NewGuid()`). Offline lokal
  gebaute Prüfpunkte haben andere Ids ⇒ die Offline-Patches liefen sonst ins 404-Leere.

## Entscheidung (Ansatz A, vom Nutzer gewählt)
1. **Neuer rein-lesender Endpoint** `GET /tasks/{id}/checklist` liefert GENAU die
   Prüfpunkte (Position/Label/Typ/Einheit), die `StartAsync` anlegen würde — **ohne
   Item-Ids**. Additiv, ändert nichts Bestehendes. Der Client cacht ihn online
   (IndexedDB `reads`, Schlüssel `checklist:<taskId>`); „Heute" wärmt die Vorlagen
   der sichtbaren Aufgaben vor.
2. **Offline-Start** (`offlineProtocols.startOrResume`): baut aus der gecachten
   Vorlage ein **lokales Protokoll** mit Client-Protokoll-Id und lokalen Item-Ids,
   legt es in den lokalen Store und queued eine neue Outbox-Art **`start`**.
3. **Sync in zwei Pässen:** Pass 1 spielt zuerst die `start`-Einträge — der Server
   adoptiert das Protokoll unter derselben Id und liefert die **echten** Item-Ids.
   Direkt danach werden die ausstehenden Patches dieses Protokolls von der **Position**
   (stabil, aus derselben Vorlagenquelle) auf die echten Server-Item-Ids
   **umgeschlüsselt**. Pass 2 spielt Patches/Abschlüsse — jetzt auf gültige Ids.
4. **Grenzen bewusst:** Offline-Start nur, wenn die Vorlage vorher online geladen
   wurde (sonst klarer Hinweis „einmal online öffnen", `OfflineChecklistMissingError`);
   das **Fortsetzen** einer bereits laufenden (server-seitigen) Wartung bleibt online
   (der Draft-Fund braucht Netz). Auth/Mandantentrennung/Tabellen unangetastet.

## Begründung
- **Positions-Reconciliation statt Server-Item-Ids vom Client:** kein Eingriff in den
  bewährten Start-Endpoint/`StartAsync`. Die Position ist stabil und stammt aus
  derselben `ChecklistItemTemplates`-Quelle, die Server- und Offline-Gerüst speist —
  die Zuordnung ist deterministisch. (Verworfen: Ansatz C, Server nimmt Client-Item-
  Ids — invasiver am Kern, ohne Mehrwert hier.)
- **Client-Protokoll-Id als Reconciliation-Anker:** Der Server nutzt sie ohnehin als
  Id (idempotent) — die Protokoll-Ebene versöhnt sich damit von selbst.

## Konsequenzen
- **Bewiesen:** Backend **2 Integrationstests** (Checkliste == Start-Gerüst; 404 bei
  unbekannter Aufgabe) in **146** Integration gesamt. Frontend **3 Unit-Tests** (Online-
  Start ohne Outbox; Offline-Start + Reconnect **schlüsselt Patch von lokaler auf
  echte Server-Item-Id um**; ohne Cache klarer Fehler) in **96** Vitest. **Browser-E2E
  grün** (`offline-start-e2e.mjs`): Vorlage vorgeladen → im Funkloch neues Protokoll
  gestartet + Punkt erfasst (durabel: Outbox hält `start`+`patch`) → Reconnect →
  Server adoptiert das Protokoll unter der Client-Id, der Punkt landet am richtigen
  Prüfpunkt.
- **Offen (bewusst):** Offline-Fortsetzen eines Server-Drafts; Vorlage-Änderung
  zwischen Cache und Sync (seltene Race — Position könnte abweichen; Admin-Edit an
  laufenden Checklisten ist ungewöhnlich, wäre der Preis der Endpoint-freien Variante).
