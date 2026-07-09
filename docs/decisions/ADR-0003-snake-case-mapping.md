# ADR-0003: snake_case-Mapping via expliziter Konfiguration (nicht EFCore.NamingConventions)

Datum: 2026-07-09 · Status: Akzeptiert (Phase B2)

## Kontext
Die Migrationen (SQL-First, ADR-0002) verwenden durchgängig snake_case für
Tabellen- und Spaltennamen, Tabellennamen im Singular (`organization`, `app_user`,
`maintenance_task`). EF Core mappt standardmäßig auf PascalCase-Spalten und
pluralisierte Tabellen — ohne Gegenmaßnahme findet der Adapter die Tabellen nicht.
Zwei Optionen: (a) NuGet-Paket `EFCore.NamingConventions` mit
`UseSnakeCaseNamingConvention()`, (b) explizite Konfiguration in `OnModelCreating`.

## Entscheidung
**Option (b): explizite Konfiguration** in `WmModelConfig.Apply` (Wm.Infrastructure).
Gründe:
- Wir haben ohnehin Singular-Tabellennamen-Sonderfälle, die eine Pauschal-
  Konvention einzeln überschreiben müsste — der Vorteil des Pakets schrumpft.
- Eine Abhängigkeit weniger. Die snake_case-Ableitung ist eine kleine, HIER
  isoliert getestete Funktion (`ToSnake`, 20 Fälle inkl. Akronyme wie
  `QrToken→qr_token`, `AssetCategoryId→asset_category_id`).
- Volle Kontrolle über Sonderfälle an einer Stelle, statt Konventions-Magie.

## Konsequenzen
+ Kein zusätzliches Paket; Mapping-Sonderfälle zentral und lesbar.
+ `ToSnake` ist pure Stringlogik → ohne EF/NuGet testbar (bereits grün).
- Neue Entities müssen (falls Singular-Tabellenname nötig) in `TableNames`
  eingetragen werden; Spalten laufen automatisch über `ToSnake`.
- Der vollständige Schema↔Modell-Abgleich (findet EF alle Spalten?) wird erst
  im B3-Integrationstest gegen echtes PostgreSQL bewiesen (Testcontainers).
