# ADR-0001: Technologie-Stack

Datum: 2026-07-07 · Status: Akzeptiert

## Entscheidung
- **.NET 10 LTS** (Support bis Nov. 2028; .NET 8 läuft Nov. 2026 aus), ASP.NET Core Web API, EF Core 10
- **PostgreSQL 16+** mit Row-Level-Security als zweite Verteidigungslinie der Mandantentrennung
- **Hangfire** (+ Hangfire.PostgreSql) als Job-Scheduler — Dashboard inklusive, einfacher als Quartz.NET; eigenes Schema `hangfire` ohne RLS
- **React 19 + Vite + TypeScript + Tailwind**, TanStack Query v5
- **Modularer Monolith light**: 3 Backend-Projekte (Api / Domain / Infrastructure) + Tests. Bewusst KEIN Clean-Architecture-Maximalismus — Overkill für Solo.
- Modulgrenzen als Ordner in Wm.Domain: Identity, Crm, Assets, Maintenance, Messaging, Documents

## Begründung
Boring Technology, alles selbst-hostbar (Hetzner/DSGVO), eine Sprache im Backend, minimale Betriebskomplexität für Solo-Entwickler mit 5–10 h/Woche.

## Konsequenzen
- Migrations-Sonderweg für RLS: siehe docs/HOWTO-migrations.md
- Kernlogik (Fristen, Aufgabengenerierung, Versand) wird selbst geschrieben, KI nur für Boilerplate/Review
