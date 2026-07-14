-- 015_protocol_signature.sql
-- C5 (AP 7.3, DoD „arbeitsfähig"): Unterschriftsbild am Protokoll persistieren.
-- Bisher reiste die Unterschrift laut B6-Kommentar „separat" — es gab aber weder
-- Spalte noch Upload-Endpoint, das Bild landete nie in der DB und fehlte im PDF.
-- Für den Kernpfad (Protokoll MIT Unterschrift → PDF) ist das Bild Teil des
-- Abschlusses: als Data-URL (PNG) im selben atomaren draft→completed-UPDATE
-- gesetzt. OLD.status ist dabei 'draft' ⇒ der Freeze-Trigger (008/009) lässt es
-- durch; danach ist auch die Unterschrift eingefroren (Revisionsschutz).
ALTER TABLE protocol ADD COLUMN signature_data_url text;
