# ADR-0005: Enums werden in der DB als Text gespeichert (String-Konvertierung in EF)

Datum: 2026-07-08 · Status: Akzeptiert

## Kontext (Review-Befund A, Runde 9)
Alle Status-/Typ-Spalten sind in den Migrationen als `text` mit CHECK-Constraint
definiert (z. B. maintenance_task.status CHECK IN ('due','scheduled',…),
notification.status, protocol.status, protocol_item.result, defect.severity/status,
checklist_item_template.item_type, app_user.role). Die C#-Enums haben aber keine
erzwungene Repräsentation. EF Core mappt Enums standardmäßig als **int** — das würde
`0,1,2…` in eine text+CHECK-Spalte schreiben und zur Laufzeit brechen (bzw. den
CHECK verletzen). Latenter Integrationsfehler, der erst im EF-Adapter zuschlägt.

## Entscheidung
Der EF-Adapter (Wm.Infrastructure, sobald NuGet verfügbar) MUSS **jedes** Enum
per `.HasConversion<string>()` als Text mappen, und die C#-Enum-Member-Namen
müssen in Kleinschreibung den DB-CHECK-Werten entsprechen. Wo Enum-Name und
DB-Wert abweichen (z. B. ProtocolItemResult.Na ↔ 'na', InProgress ↔ 'in_progress',
NotApplicable ↔ 'na'), ist eine explizite Value-Converter-Map nötig.

Konkrete Abbildungen (C# → DB-Text):
- TaskStatus: Due→due, Scheduled→scheduled, Confirmed→confirmed,
  InProgress→in_progress, Completed→completed, Postponed→postponed,
  Failed→failed, Cancelled→cancelled
- NotificationStatus: Queued→queued, … , Blocked→blocked (alle lowercase)
- ProtocolStatus: Draft→draft, Completed→completed
- ProtocolItemResult: Ok→ok, Defect→defect, Na→na
- DefectSeverity: Low→low, Medium→medium, High→high
- DefectStatus: Open→open, Quoted→quoted, Done→done, Dismissed→dismissed
- ChecklistItemType: Check→check, Measurement→measurement, Note→note
- UserRole: Admin→admin, Office→office, Technician→technician

## Konsequenzen
+ Menschlich lesbare DB, CHECK-Constraints greifen, keine Magic Numbers.
+ Enum-Umsortierung im C#-Code kann keine Daten mehr verfälschen (int-Werte irrelevant).
- Value-Converter-Map muss bei neuen Enum-Membern gepflegt werden — Test im
  Adapter-Projekt: Roundtrip jedes Enum-Werts gegen die DB (später).
