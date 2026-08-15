-- 065 — Revisionsnachweis wird VERSIONIERT.
--
-- Befund: `protocol.content_hash` bezeugte weniger, als der Abschluss versiegelt.
--   * Ein NICHT beurteilter Prüfpunkt (result IS NULL) floss als „ok" in den Hash —
--     der Nachweis bescheinigte damit eine Prüfung, die nie stattgefunden hat, und
--     das nachträgliche Ausfüllen eines offen gelassenen Punktes wäre hash-neutral
--     gewesen.
--   * Mangeltext, Mangelschwere, Reparaturempfehlung, Prüfpunkt-Typ, sämtliche Fotos
--     und die Unterschrift werden vom Freeze-Trigger eingefroren, standen aber
--     AUSSERHALB des Hashes — also eingefroren, aber unbewiesen.
--
-- Die Regeln zu ändern, ohne die Fassung mitzuschreiben, würde jeden Altbestand
-- rückwirkend als „Hash passt nicht" erscheinen lassen. Deshalb: Fassung an die Zeile.
-- Bereits abgeschlossene Protokolle behalten 1 und werden weiter nach v1-Regeln
-- nachgerechnet (die v1-Kanonisierung ist im Code eingefroren); neue Abschlüsse
-- schreiben 2.
--
-- ALTER TABLE ist DDL — der Freeze-Trigger (008/009) feuert nur bei row-UPDATE und
-- steht dieser Migration daher nicht im Weg.

-- integer (nicht smallint): der EF-Mapper liest die Spalte in ein int-Property, und
-- Npgsql liefert smallint als short ⇒ Lesefehler zur Laufzeit. Zwei Byte sind hier
-- kein Argument.
ALTER TABLE protocol
    ADD COLUMN IF NOT EXISTS content_hash_version integer NOT NULL DEFAULT 1;

COMMENT ON COLUMN protocol.content_hash_version IS
    'Regelfassung der Hash-Kanonisierung (ProtocolHash): 1 = Altbestand (nur Position/'
    'Label/Ergebnis/Messwert/Einheit/Notiz, leeres Ergebnis als ok), 2 = vollstaendig '
    '(inkl. offener Pruefpunkte, Mangelentwurf, Fotos, Unterschrift).';
