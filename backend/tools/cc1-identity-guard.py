#!/usr/bin/env python3
# Muster-Waechter CC-1: die drei Nicht-Wirkungen des Konto-Person-Mappings.
#
# Diese Zusicherungen erodieren still. Sie stehen in DEC-590 und im CC-1-Arbeitspaket,
# aber nichts im Code haelt sie fest — ein spaeterer Handgriff, der "nur schnell" die
# Personreferenz in eine Rechtepruefung zieht, faellt in keinem Test auf, weil die
# Funktion danach ja funktioniert. Genau deshalb hier ein Waechter.
#
# G1  Ein Mapping erzeugt KEINE Berechtigung (DEC-590, RI-2).
#     => person_mapping / PersonMapping darf in KEINEM Autorisierungspfad gelesen werden.
# G2  Kein UWM-Bezug (DEC-600 sperrt beide UWM-Mapping-Straenge).
# G3  Kein Kurier-Bezug (anderes Produkt, PA-1: keine WM-Spezifika ins gemeinsame Modell).
import glob
import re
import sys

# G1: Dateien, die Autorisierung entscheiden. Wird der Mapping-Typ hier gelesen, ist die
# Trennung "Identitaet != Zugriff" gebrochen.
AUTHZ_DATEIEN = [
    'backend/src/Wm.Api/Program.cs',                     # Policies, DefaultPolicy
    'backend/src/Wm.Api/Common/*.cs',                    # Middleware, Actor/Tenant-Ermittlung
    'backend/src/Wm.Infrastructure/Auth/*.cs',           # Token, Login, Benutzerverwaltung
    'backend/src/Wm.Infrastructure/Tenancy/*.cs',        # Tenant-Kontext, Interceptors
]
# Die Registrierung in Program.cs (MapPersonMappingEndpoints/AddScoped) ist erlaubt —
# sie verdrahtet den Endpunkt, sie entscheidet nichts. Alles ANDERE ist ein Verstoss.
G1_ERLAUBT = re.compile(r'MapPersonMappingEndpoints|AddScoped<Repositories\.PersonMappingRepository>')
G1_TREFFER = re.compile(r'\bPersonMapping\w*|\bperson_mapping\b')

# G2/G3: fremde Produkte. Bewusst eng: nur eindeutige Produktnamen, damit der Waechter
# nicht bei jedem Wort mit "kurier" anschlaegt.
FREMDPRODUKT = re.compile(
    r'\bunterweisungsmanager\b|\bUnterweisungsManager\b|\bUWM\b|\bkurier\b|\bKurier\b')
QUELLEN = ['backend/src/**/*.cs', 'db/migrations/*.sql']


def zeilen(pfad):
    with open(pfad, encoding='utf-8', errors='replace') as f:
        for nr, z in enumerate(f, 1):
            yield nr, z


verstoesse = 0
gepruefte_authz = 0
for muster in AUTHZ_DATEIEN:
    for pfad in sorted(glob.glob(muster, recursive=True)):
        gepruefte_authz += 1
        for nr, z in zeilen(pfad):
            if z.lstrip().startswith('//'):
                continue
            if G1_TREFFER.search(z) and not G1_ERLAUBT.search(z):
                print(f'::error file={pfad},line={nr}::G1 verletzt: Autorisierungspfad liest das '
                      f'Konto-Person-Mapping. Ein Mapping erzeugt KEINE Berechtigung (DEC-590, RI-2) '
                      f'— Identitaet und Zugriff bleiben getrennt.')
                verstoesse += 1

for muster in QUELLEN:
    for pfad in sorted(glob.glob(muster, recursive=True)):
        for nr, z in zeilen(pfad):
            if z.lstrip().startswith(('//', '--')):
                continue
            m = FREMDPRODUKT.search(z)
            if m:
                print(f'::error file={pfad},line={nr}::G2/G3 verletzt: Bezug auf ein fremdes '
                      f'Produkt ("{m.group(0)}"). DEC-600 sperrt die UWM-Straenge; der Kurier ist '
                      f'ein eigenes Produkt (PA-1).')
                verstoesse += 1

# Selbsttests: der Waechter darf weder verstummen noch falsch anschlagen.
assert G1_TREFFER.search('var p = ctx.PersonMappings.First();'), \
    'Selbsttest: G1 erkennt den Mapping-Zugriff nicht mehr.'
assert G1_ERLAUBT.search('app.MapPersonMappingEndpoints();'), \
    'Selbsttest: die erlaubte Endpunkt-Registrierung wird nicht mehr als erlaubt erkannt.'
assert FREMDPRODUKT.search('using Uwm.Client;') is None, \
    'Selbsttest: "Uwm" in gemischter Schreibweise ist bewusst NICHT erfasst (zu unscharf).'
assert FREMDPRODUKT.search('await uwmService.Read();') is None, \
    'Selbsttest: Teilwoerter duerfen nicht anschlagen.'
assert FREMDPRODUKT.search('// Bezug auf UWM') is not None, \
    'Selbsttest: UWM wird nicht mehr erkannt.'

if verstoesse:
    sys.exit(1)
print(f'cc1-identity-guard: {gepruefte_authz} Autorisierungsdatei(en) geprueft — '
      f'Mapping erzeugt keine Berechtigung, kein UWM-/Kurier-Bezug (ok).')
