#!/usr/bin/env python3
# V2-B3 Muster-Wächter: KEIN Mail-Versand innerhalb einer DB-Transaktion (InTxAsync).
#
# Hintergrund (Totalprüfung v2, Fund V2-8): Ein SMTP-Roundtrip darf keine Tenant-
# Transaktion offen halten — das hält eine DB-Sperre über die Netzlatenz des
# Mailservers und kann bei einem Commit-Fehler NACH dem Versand einen Doppelversand
# erzeugen. Der Versand gehoert AUS der Transaktion heraus. Dieser Waechter haelt die
# Fehler-Familie fern, analog zum Zeitzonen-Waechter (V2-B1) im selben CI-Job.
#
# Heuristik: unzweideutige Mail-Signale — `new OutgoingMail(` oder ein Aufruf
# `<…mail…|…smtp…|…transport…|sender|notifier|client>.SendAsync(` — innerhalb einer
# `InTxAsync(...)`-Lambda. Der Empfaenger-Teil deckt jetzt auch die idiomatischen
# Feldnamen ab (privates `_mailer`, `_smtpClient`, `mailTransport`, `sender`, `notifier`),
# die die enge Erstfassung (\bmail|email|transport|client) NICHT fing — z. B. rutschte
# `_mailer.SendAsync(...)` durch. Absichtlich so gewaehlt, dass der DB-`repo.SendAsync`
# (Techniker-Nachricht, legitim in einer Transaktion) NICHT anschlaegt: keiner der
# Mail-Wortstaemme kommt in „repo" vor (siehe Negativ-Selbsttest). Aktueller Code: 0 Treffer.
import glob
import re
import sys

MAIL = re.compile(
    r'new\s+OutgoingMail\s*\('
    r'|\b_?\w*(?:mail|smtp|transport|sender|notifier)\w*\s*\.SendAsync\s*\('
    r'|\b_?(?:email|client)\w*\s*\.SendAsync\s*\(')


def scan(src: str):
    """Findet Mail-Signale innerhalb jeder InTxAsync(...)-Lambda. Liefert [(zeile, token)]."""
    hits, i = [], 0
    while True:
        m = re.search(r'InTxAsync\s*(?:<[^>]*>)?\s*\(', src[i:])
        if not m:
            break
        start = i + m.end()          # direkt hinter der oeffnenden Klammer von InTxAsync(
        depth, j = 1, start           # Klammern zaehlen bis zur passenden schliessenden )
        while j < len(src) and depth > 0:
            c = src[j]
            if c in '([{':
                depth += 1
            elif c in ')]}':
                depth -= 1
            j += 1
        for mm in MAIL.finditer(src[start:j]):
            hits.append((src.count('\n', 0, start + mm.start()) + 1, mm.group(0)))
        i = j
    return hits


# Selbsttests: der Waechter darf nicht unbemerkt verstummen (Regex/Logik kaputt) UND darf
# den legitimen DB-Aufruf nicht faelschlich anschlagen (sonst wird der Waechter aufgeweicht).
assert scan('ctx.InTxAsync(async () => { await transport.SendAsync(new OutgoingMail(a), ct); })'), \
    'mailtx-guard Selbsttest fehlgeschlagen — der Waechter erkennt seinen eigenen Beispiel-Verstoss nicht mehr.'
assert scan('ctx.InTxAsync(async () => { await _mailer.SendAsync(msg, ct); })'), \
    'mailtx-guard Selbsttest fehlgeschlagen — privates Feld _mailer.SendAsync wird nicht erkannt.'
assert not scan('ctx.InTxAsync(async () => { await repo.SendAsync(technikerNachricht, ct); })'), \
    'mailtx-guard Selbsttest fehlgeschlagen — der legitime DB-repo.SendAsync wird faelschlich als Verstoss erkannt.'

viol = 0
for f in sorted(glob.glob('backend/src/**/*.cs', recursive=True)):
    for line, tok in scan(open(f, encoding='utf-8', errors='replace').read()):
        print(f'::error file={f},line={line}::Mail-Versand ({tok}) innerhalb InTxAsync '
              f'— den Versand AUS der Transaktion herausziehen (V2-8/V2-B3).')
        viol += 1

if viol:
    sys.exit(1)
print('mailtx-guard: kein Mail-Versand in einer Transaktion gefunden (ok).')
