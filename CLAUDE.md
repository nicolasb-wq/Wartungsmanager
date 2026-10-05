<!-- ================= LOOP-ANKER (Arbeits-Loop) ================= -->
> **Laufender Arbeits-Loop.** Auftrag: **`AUFTRAG.md`** (Repo-Root).
> Backlog: **`docs/pruefbericht/BACKLOG.md`**. Stand: **`docs/pruefbericht/STATUS.md`**.
> Bei Unklarheit: `STATUS.md` → `BACKLOG.md` → `AUFTRAG.md` lesen, dann weiterarbeiten –
> nicht fragen, nicht raten, nicht abbrechen.
>
> Kurzregeln: ein Backlog-Punkt pro Runde · nur 4 Zustände (offen / erledigt /
> blockiert-extern / entscheidung-nötig) · Tests nie aufweichen oder skippen ·
> Merge nach `main` nur bei grüner Suite · Festfahr-Schutz: nach 2 Fehlversuchen
> `entscheidung-nötig` statt dritter Versuch · Lesearbeit an Subagenten, Zustand in Dateien.
>
> Vorrang bei Konflikten: 1. Datensicherheit & Nachvollziehbarkeit · 2. Korrektheit ·
> 3. Vollständigkeit · 4. Tiefe · 5. Tempo/Token. Rang 1 oder 2 in Gefahr ⇒ anhalten und fragen.
>
> Der abgeschlossene Vorgänger-Auftrag (Totalprüfung v4) liegt in
> `docs/pruefbericht/AUFTRAG-totalpruefung-v4.md`.
<!-- ============================================================== -->

---

## Design-System Wartungsmanager

**Kernentscheidung: asset-zentriert, nicht auftragszentriert.** Hauptobjekt ist die *Anlage*. Aufträge, Prüfungen, Dokumente, Teile und Zeiten hängen an ihr.

**Zwei Rollen, zwei Oberflächen:** Büro (Desktop, dicht, tastaturoptimiert) und Techniker (mobil, große Trefferflächen, offlinefähig).

### Harte Design-Regeln

1. Keine Farb-, Abstands-, Radius-, Dauer- oder Schriftwerte in Komponenten. Nur Tokens aus der tokens.css im Frontend-Styles-Ordner.
2. Status trägt immer Farbe **und** Text. Farbe allein ist nie bedeutungstragend.
3. Jeder Zustand hat eine URL: Filter, Sortierung, geöffnetes Objekt, aktiver Tab.
4. Rückgängig statt Bestätigungsdialog. Dialog nur bei: endgültigem Löschen, Protokollabschluss, Massenaktion > 20 Datensätzen, Rechteänderung.
5. Sichtbarer Fokus über `:focus-visible`. Niemals `outline: none` ohne Ersatz.
6. Formulare einspaltig. Label über dem Feld, niemals Platzhalter als Label.
7. Mobil: Trefferfläche >= 44 px, Eingabefelder >= 16 px Schrift, kein horizontales Scrollen.
8. Deutsche Formate: `1.284` · `13,5 bar` · `13.07.2026` · `14.208 h`. ISO 8601 nur in API.
9. Semantisches HTML vor ARIA. `<button>` ist ein Button, kein `<div onClick>`.
10. Ein Begriff pro Sache: Anlage, Wartung, Prüfung, Auftrag, Störung, Ersatzteil, Kunde, Standort. Nicht: Asset, Objekt, Ticket, Vorgang, Service, Incident.
11. Neue Komponente? Erst in `docs/design/SPEC.md` nachsehen. Nicht spezifiziert = melden, nicht erfinden.
12. Jede Ansicht in **beiden Farbmodi** und bei **375 px und 1440 px** prüfen.

### Wo steht was (nur bei Bedarf lesen)

| Aufgabe | Datei |
|---|---|
| Farbe, Typo, Abstand, Dauer | `tokens.css` im Frontend-Styles-Ordner |
| Layout, Seitentypen, Komponenten | `docs/design/SPEC.md` |
| Warum eine Vorgabe so ist | `docs/design/studie.md` — nur auf Nachfrage |
