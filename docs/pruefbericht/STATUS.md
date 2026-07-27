# STATUS — Totalprüfung v4 (Master-Checkliste)

**Gedächtnis des Auftrags.** Nach jedem Arbeitspaket fortschreiben. Vollauftrag: `../../AUFTRAG.md`.
Wiederaufnahme: diese Datei lesen, exakt beim „nächsten Schritt" weitermachen.

Branch: `release/totalpruefung`. Konfidenz-Marker: Bestätigt / Glaube ich / Unsicher / Weiß-nicht.

## Ehrliche Einordnung des Ausgangspunkts (Bestätigt)
Vor dem Verankern des Auftrags (Schritt 0) lief bereits ein **Teil-Zyklus 1** — er wurde aus einer
kompaktierten Zusammenfassung getrieben, die den Auftrag als „v2" missverstand und Schritt 0, die
3-Zyklen-Struktur und die Vollständigkeits-Pflicht verlor. Das dort Erledigte ist real und wird
angerechnet (nicht neu gebaut), aber Zyklus 1 ist NICHT abgeschlossen. Bereits erledigt & grün:
- Etappe 0 (CI grün belegt), 16 Funde behoben (V2-1…V2-12, FE-1..3, B7), Deploy-Härtung, lokale
  Generalprobe, 3 Regressionswächter, Merge eines grünen Stands nach `master`.
Das zählt als **Fortschritt in Zyklus 1**, deckt aber Etappe A (Vollabdeckung), B (Quoten),
C (Design-Restliste umsetzen), D, E noch nicht vollständig.

---

## Master-Checkliste (Etappe × Zyklus)

Legende: ☐ offen · ▶ teilweise · ✅ fertig+belegt

| Etappe | Z1 | Z2 | Z3 | Kurzstand |
|---|:--:|:--:|:--:|---|
| **0** CI reparieren | ✅ | ☐ | ☐ | CI grün belegt (Run #83). Z2/Z3: erneut prüfen. |
| **A** 5 Brillen, ganze Codebasis, Arbeitspakete, PRUEFABDECKUNG | ▶ | ☐ | ☐ | Backend/Migrationen tief; **Frontend/Tests/Config/Skripte/CI/Container noch NICHT paketweise voll abgedeckt**. |
| **B** Verbesserungen ≥10/≥5/≥15 umgesetzt | ▶ | ☐ | ☐ | V2-B1/B2/B5 + Liste; **Quoten NICHT erfüllt**. |
| **C** Design PC/Smartphone/Tablet, 4 Zustände, Touch, A11y, Formulare | ▶ | ☐ | ☐ | Datenkritisches gefixt; **Design-Restliste B2–B6/C1–C8 dokumentiert, NICHT umgesetzt**. |
| **D** Android baubar inkl. Tablet | ☐ | ☐ | ☐ | Nur als „egress-blockiert" notiert; **nicht selbst gebaut/geprüft**. |
| **E** iOS bis Mac-Grenze + Store-Anforderungen recherchiert | ▶ | ☐ | ☐ | IOS-UEBERGABE existiert; **Store-Anforderungen nicht neu recherchiert**, iPad-Config nicht v4-geprüft. |
| **F** Deployment-Reife + GO-LIVE + Generalprobe | ✅ | ☐ | ☐ | Deploy-Härtung + Generalprobe belegt. Z2/Z3: erneut. |
| **G** Bericht & Abschluss (erst nach Z3) | ☐ | — | ☐ | Berichte existieren; finaler Abschluss erst hinter dem Gate nach Z3. |

**Abschluss-Gate (noch NICHT erreicht):** jede Zeile in FEHLERLISTE.md und VERBESSERUNGEN.md hat einen
der 3 Endzustände (behoben / blockiert-extern / entscheidung-nötig) UND alle Master-Punkte ✅.

---

## Aktueller Arbeitsstand
- **Aktuelles Arbeitspaket:** Schritt 0 abgeschlossen → als Nächstes **Arbeitspaket-Definition** in
  PRUEFABDECKUNG.md (nummerierte Pakete à 10–20 Dateien) und **Zyklus-1 Etappe-A-Vollabdeckung**
  der noch offenen Bereiche (Frontend, Tests, Config, Skripte, CI, Container).
- **Zuletzt erledigt:** Schritt 0 — AUFTRAG.md, CLAUDE.md-Anker, diese STATUS.md.
- **Nächster konkreter Schritt:** PRUEFABDECKUNG.md in Arbeitspakete gliedern; Paket-für-Paket per
  Subagent durch Brillen 1–3 fahren, Befunde in FEHLERLISTE.md, fixen; Etappe B parallel füllen.
- **Offene Fragen an den Nutzer (entscheidung-nötig):**
  1. Android-Signing-Key erzeugen? (Name + Passwort-Verwahrung) — Schlüsselverlust unumkehrbar.
  2. Zweiter Admin / „Passwort vergessen"-Selbstbedienung: Produktentscheidung gegen Selbst-Aussperren.

## Arbeitspaket-Fortschritt (Zyklus 1)
Wird in PRUEFABDECKUNG.md paketweise geführt; hier nur der Zeiger auf das aktuelle Paket.
