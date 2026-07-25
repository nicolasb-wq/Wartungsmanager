-- 045_service_contract_renewal_reminder.sql
-- Wartungsverträge (ADR-0076, P9) — Ablauf-/Kündigungs-Erinnerung. Ein täglicher Job erinnert den
-- Betrieb, wenn ein aktiver Vertrag in die Kündigungsfrist läuft (Ende − Kündigungsfrist ≤ heute),
-- damit rechtzeitig gekündigt oder verlängert wird. renewal_reminded_on merkt sich, dass für DIESEN
-- Vertrag bereits erinnert wurde — der Job bleibt idempotent (kein tägliches Wiederholen). Bei einer
-- Verlängerung wird das Feld wieder auf NULL gesetzt, damit die nächste Laufzeit erneut erinnert.

ALTER TABLE service_contract
    ADD COLUMN renewal_reminded_on date;
