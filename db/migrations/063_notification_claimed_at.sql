-- 063 — Wiederanlauf für den zweiphasigen Erinnerungsversand: Zeitpunkt der Beanspruchung.
--
-- BEFUND (Regression aus dem zweiphasigen Versand): Der Sendedienst beansprucht eine
-- Notification vor dem Versand exklusiv ('queued' → 'sending') und bestätigt danach
-- ('sending' → 'sent'). Stirbt der Prozess DAZWISCHEN (Deploy, Container-Neustart, SIGTERM
-- während des 03:00-Jobs, OOM, oder ein DB-Ausfall, bei dem auch das Zurücksetzen scheitert),
-- bleibt die Zeile auf 'sending' stehen — und zwar für immer:
--   * die Sende-Abfrage zieht ausschließlich 'queued',
--   * der Planer legt sie wegen ux_notification_dedup (statusunabhängig) nie neu an.
-- Die Erinnerung wird also NIE gesendet und NIE wiederholt (stiller Verlust).
--
-- FIX: claimed_at hält fest, WANN beansprucht wurde. Damit kann der Sendedienst zu Beginn
-- jedes Laufs Zeilen zurückholen, die deutlich länger als jeder legitime SMTP-Roundtrip in
-- 'sending' hängen (Frist im Code, 30 Minuten) — sie gehen zurück auf 'queued' und werden im
-- selben Lauf zugestellt. Ohne die Zeitgrenze wäre nicht unterscheidbar, ob ein Versand
-- gerade LÄUFT (paralleler Lauf) oder abgestürzt ist; die Frist macht genau das eindeutig.
--
-- Der Teilindex hält den Wiederanlauf-Scan billig: er umfasst nur die (im Normalbetrieb
-- praktisch leere) Menge der gerade beanspruchten Zeilen.

ALTER TABLE notification
    ADD COLUMN IF NOT EXISTS claimed_at timestamptz;

CREATE INDEX IF NOT EXISTS ix_notification_stale_sending
    ON notification (claimed_at)
    WHERE status = 'sending';
