-- 016_hangfire_schema.sql
-- D (Deploy): Hangfire legt beim Start sein eigenes Schema an. Der Job-Scheduler
-- verbindet sich als wm_migrator (Migrator-Connection, ADR-0008) — der besitzt
-- aber KEIN CREATE auf der Datenbank, also scheitert Hangfires `CREATE SCHEMA
-- hangfire` mit 42501. Statt wm_migrator pauschal CREATE-on-DATABASE zu geben,
-- legen wir das Schema hier vor und übereignen es dem Migrator: Hangfire findet
-- es dann vor (sein DO-Block überspringt das Anlegen) und erstellt seine Tabellen
-- als Schema-Eigentümer. Least privilege bleibt gewahrt.
CREATE SCHEMA IF NOT EXISTS hangfire AUTHORIZATION wm_migrator;
