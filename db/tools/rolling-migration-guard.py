#!/usr/bin/env python3
# Muster-Waechter: MIGRATIONEN MUESSEN RUECKWAERTSKOMPATIBEL SEIN.
#
# Hintergrund: Seit deploy/rollout.sh laeuft das Deployment ROLLIEREND — erst wird
# migriert, dann werden die beiden API-Instanzen NACHEINANDER ersetzt. Zwischen
# diesen Schritten arbeiten fuer einige Sekunden die ALTE und die NEUE
# Programmversion auf DEMSELBEN Schema. Eine Migration, die der alten Version den
# Boden wegzieht, erzeugt in diesem Fenster echte Fehler beim Nutzer — genau das,
# was der ausfallfreie Deploy verhindern soll.
#
# Regel: erweitern jetzt, aufraeumen im NAECHSTEN Release ("expand / contract").
#   Release N:   Spalte HINZUFUEGEN (nullable oder mit DEFAULT), beide Versionen leben.
#   Release N+1: alte Spalte entfernen — jetzt liest sie niemand mehr.
#
# Geprueft werden nur Migrationen ab FLOOR: der Bestand darunter ist laengst
# ausgerollt und wurde seinerzeit mit Ausfall eingespielt; ihn nachtraeglich
# umzuschreiben brachte nichts und wuerde nur die Historie verfaelschen.
#
# Braucht eine Migration doch ein Wartungsfenster, wird das AUSDRUECKLICH in der
# Datei vermerkt (dann ist es eine bewusste Entscheidung, kein Versehen):
#   -- deploy: wartungsfenster (Begruendung)
import glob
import os
import re
import sys

# Ab dieser Nummer gilt die Regel (066 ist die letzte vor dem rollierenden Deploy).
FLOOR = 67
OPT_OUT = re.compile(r'--\s*deploy:\s*wartungsfenster', re.I)

# Regeln auf NORMALISIERTEN Anweisungen (Kommentare entfernt, Whitespace kollabiert).
REGELN = [
    (re.compile(r'\bALTER\s+TABLE\b.*\bDROP\s+COLUMN\b', re.I),
     'DROP COLUMN — die alte Programmversion liest die Spalte noch. Erst im naechsten Release entfernen.'),
    # Temporaere Tabellen (Namenskonvention "_name", z. B. _protos in anonymize_customer)
    # sind funktionslokal und beruehren keine laufende Version.
    (re.compile(r'\bDROP\s+TABLE\b(?!\s+IF\s+EXISTS\s+_)(?!\s+_)', re.I),
     'DROP TABLE — die alte Programmversion greift noch darauf zu. Erst im naechsten Release entfernen.'),
    (re.compile(r'\bALTER\s+TABLE\b.*\bRENAME\b', re.I),
     'RENAME — die alte Programmversion kennt nur den alten Namen. Stattdessen: neu anlegen, umstellen, spaeter aufraeumen.'),
    (re.compile(r'\bALTER\s+TABLE\b.*\bALTER\s+(COLUMN\s+)?\w+\s+(SET\s+DATA\s+)?TYPE\b', re.I),
     'Typaenderung — die alte Programmversion bildet den alten Typ ab. Stattdessen: neue Spalte, umstellen, spaeter aufraeumen.'),
    # NOT NULL ohne DEFAULT: die alte Version kennt die Spalte nicht und laesst sie
    # beim INSERT weg ⇒ ihre Schreibvorgaenge scheitern sofort.
    (re.compile(r'\bALTER\s+TABLE\b.*\bADD\s+COLUMN\b(?!.*\bDEFAULT\b).*\bNOT\s+NULL\b', re.I),
     'ADD COLUMN ... NOT NULL ohne DEFAULT — die alte Programmversion laesst die Spalte beim INSERT weg. DEFAULT setzen oder nullable anlegen.'),
    # CHECK ohne NOT VALID: die alte Version kann die neue Bedingung noch verletzen.
    (re.compile(r'\bADD\s+CONSTRAINT\b.*\bCHECK\b(?!.*\bNOT\s+VALID\b)', re.I),
     'ADD CONSTRAINT ... CHECK ohne NOT VALID — die alte Programmversion kann die Bedingung noch verletzen. Erst NOT VALID, im naechsten Release VALIDATE.'),
]


def normalisiere(sql: str) -> str:
    """Zeilenkommentare und Dollar-Quoting raus, Whitespace kollabieren.

    Dollar-Quoting muss weg, weil in plpgsql-Funktionsrümpfen ganz legitim
    Anweisungen stehen (z. B. DROP TABLE auf eine Temp-Tabelle), die nichts mit
    dem Schema der laufenden Anwendung zu tun haben.
    """
    sql = re.sub(r'\$\$.*?\$\$', ' ', sql, flags=re.S)
    sql = re.sub(r'--[^\n]*', ' ', sql)
    return re.sub(r'\s+', ' ', sql)


def pruefe(sql: str):
    """Liefert (anweisung, meldung) je Verstoss."""
    treffer = []
    for anweisung in normalisiere(sql).split(';'):
        if not anweisung.strip():
            continue
        for muster, meldung in REGELN:
            if muster.search(anweisung):
                treffer.append((anweisung.strip()[:120], meldung))
    return treffer


# --- Selbsttests: der Waechter darf weder verstummen noch falsch anschlagen ---
assert pruefe('ALTER TABLE protocol DROP COLUMN alt;'), \
    'Selbsttest: DROP COLUMN wird nicht mehr erkannt.'
assert pruefe('ALTER TABLE task RENAME COLUMN a TO b;'), \
    'Selbsttest: RENAME wird nicht mehr erkannt.'
assert pruefe('ALTER TABLE t ADD COLUMN x integer NOT NULL;'), \
    'Selbsttest: NOT NULL ohne DEFAULT wird nicht mehr erkannt.'
assert pruefe('ALTER TABLE t ALTER COLUMN x TYPE bigint;'), \
    'Selbsttest: Typaenderung wird nicht mehr erkannt.'
assert pruefe('ALTER TABLE t ADD CONSTRAINT c CHECK (x > 0);'), \
    'Selbsttest: CHECK ohne NOT VALID wird nicht mehr erkannt.'
# ... und die legitimen Formen duerfen NICHT anschlagen, sonst weicht man den
# Waechter beim ersten Fehlalarm wieder auf:
assert not pruefe('ALTER TABLE t ADD COLUMN x integer NOT NULL DEFAULT 1;'), \
    'Selbsttest: NOT NULL MIT DEFAULT ist zulaessig und darf nicht anschlagen.'
assert not pruefe('ALTER TABLE t ADD COLUMN x timestamptz;'), \
    'Selbsttest: nullable Spalte ist zulaessig und darf nicht anschlagen.'
assert not pruefe('CREATE TABLE t (id uuid PRIMARY KEY, n int NOT NULL);'), \
    'Selbsttest: NOT NULL in einer NEUEN Tabelle ist zulaessig und darf nicht anschlagen.'
assert not pruefe('DROP TABLE IF EXISTS _protos;'), \
    'Selbsttest: temporaere Tabelle darf nicht anschlagen.'
assert not pruefe('CREATE FUNCTION f() AS $$ BEGIN DROP TABLE IF EXISTS _x; END $$;'), \
    'Selbsttest: Anweisungen im Funktionsrumpf duerfen nicht anschlagen.'
assert not pruefe('ALTER TABLE t ADD CONSTRAINT c CHECK (x > 0) NOT VALID;'), \
    'Selbsttest: CHECK mit NOT VALID ist zulaessig und darf nicht anschlagen.'

verstoesse = 0
geprueft = 0
for pfad in sorted(glob.glob('db/migrations/*.sql')):
    name = os.path.basename(pfad)
    nummer = re.match(r'(\d+)', name)
    if not nummer or int(nummer.group(1)) < FLOOR:
        continue
    sql = open(pfad, encoding='utf-8', errors='replace').read()
    if OPT_OUT.search(sql):
        print(f'{name}: als Wartungsfenster gekennzeichnet — uebersprungen.')
        continue
    geprueft += 1
    for anweisung, meldung in pruefe(sql):
        print(f'::error file={pfad}::Nicht rueckwaertskompatibel: {meldung}\n'
              f'   Anweisung: {anweisung}\n'
              f'   Beim rollierenden Deploy laufen alte und neue Programmversion kurz '
              f'gleichzeitig. Braucht der Schritt wirklich einen Ausfall, in der Datei '
              f'vermerken: -- deploy: wartungsfenster (Begruendung)')
        verstoesse += 1

if verstoesse:
    sys.exit(1)
print(f'rolling-migration-guard: {geprueft} Migration(en) ab {FLOOR:03d} geprueft, '
      f'alle rueckwaertskompatibel (ok).')
