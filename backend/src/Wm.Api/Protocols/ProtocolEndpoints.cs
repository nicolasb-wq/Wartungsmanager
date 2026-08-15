using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Wm.Api.Common;
using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Protocols;

/// <summary>B6 — Protokolle (Vertrag §6). Start idempotent per Client-UUID,
/// PATCH idempotent (Freeze ⇒ 409), complete lesend-idempotent.</summary>
public static class ProtocolEndpoints
{
    public static void MapProtocolEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization();

        // POST /tasks/{taskId}/protocol  {clientProtocolId} → 201 (neu) / 200 (idempotent)
        api.MapPost("/tasks/{taskId:guid}/protocol", async (
            Guid taskId, StartProtocolRequest req, ProtocolRepository repo, CancellationToken ct) =>
        {
            if (req.ClientProtocolId == Guid.Empty)
                return Validator.Single("clientProtocolId", "Es fehlt eine gültige Protokoll-Id.");
            var (protocol, created) = await repo.StartAsync(taskId, req.ClientProtocolId, ct);
            var dto = ProtocolDto.From(protocol);
            return created
                ? Results.Created($"/api/v1/protocols/{protocol.Id}", dto)
                : Results.Ok(dto);
        });

        // GET /protocols/{id} → 200/404
        api.MapGet("/protocols/{id:guid}", async (Guid id, ProtocolRepository repo, CancellationToken ct) =>
        {
            var p = await repo.GetAsync(id, ct);
            return p is null ? NotFound("Protokoll nicht gefunden.") : Results.Ok(ProtocolDto.From(p));
        });

        // GET /tasks/{taskId}/checklist → 200 (Offline-Start: Vorlage zum Vorab-Cachen).
        // Rein lesend; die Aufgabe muss existieren (404 sonst). Item-Ids bewusst NICHT
        // enthalten — sie entstehen erst beim echten Start (Reconciliation via Position).
        api.MapGet("/tasks/{taskId:guid}/checklist", async (
            Guid taskId, ProtocolRepository repo, CancellationToken ct) =>
        {
            var items = await repo.GetChecklistForTaskAsync(taskId, ct);
            return Results.Ok(items
                .Select(i => new ChecklistItemDto(i.Position, i.Label, i.ItemType, i.Unit))
                .ToList());
        });

        // GET /tasks/{taskId}/protocol-draft → 200/404 (Client macht daraus null)
        api.MapGet("/tasks/{taskId:guid}/protocol-draft", async (
            Guid taskId, ProtocolRepository repo, CancellationToken ct) =>
        {
            var p = await repo.FindDraftByTaskAsync(taskId, ct);
            return p is null ? NotFound("Kein Entwurf zu dieser Aufgabe.") : Results.Ok(ProtocolDto.From(p));
        });

        // PATCH /protocols/{id}/items/{itemId} → 200/404/409
        api.MapPatch("/protocols/{id:guid}/items/{itemId:guid}", async (
            Guid id, Guid itemId, JsonElement body, ProtocolRepository repo, CancellationToken ct) =>
        {
            if (!TryParsePatch(body, out var patch, out var problem))
                return problem!;
            var item = await repo.PatchItemAsync(id, itemId, patch, ct);
            return item is null ? NotFound("Prüfpunkt nicht gefunden.") : Results.Ok(ProtocolItemDto.From(item));
        });

        // POST /protocols/{id}/items/{itemId}/photos (multipart) → {photoId} (025, 1→N).
        // EIN weiteres Mangelfoto BINÄR anhängen. Feldarbeit (kein Büro-Gate). Draft-only:
        // nach Abschluss wirft der Foto-Freeze-Trigger (025) ⇒ 409. Größendeckel je Foto.
        api.MapPost("/protocols/{id:guid}/items/{itemId:guid}/photos", async (
            Guid id, Guid itemId, IFormFile file, ProtocolRepository repo, CancellationToken ct) =>
        {
            if (file.Length == 0)
                return Validator.Single("file", "Es wurde keine Bilddatei übertragen.");
            // Upload-Grenzen AN DEN PDF-RENDERER angeglichen (ProtocolHtmlDocument: nur JPEG/PNG,
            // max. 2 MB). Vorher nahm der Upload jedes image/* bis 5 MB an — ein HEIC-Foto (iPhone-
            // Standard) oder ein 3–5-MB-JPEG wurde gespeichert, ließ aber beim Rendern DataUri werfen
            // (unbehandelter 500). Nach Abschluss ist das Protokoll eingefroren (Foto nicht mehr
            // entfernbar) ⇒ die PDF war DAUERHAFT nicht mehr erzeugbar. Jetzt sofort abgewiesen.
            if (file.Length > 2 * 1024 * 1024)
                return Results.Problem(detail: "Das Foto ist zu groß (max. 2 MB).",
                    statusCode: StatusCodes.Status413PayloadTooLarge, title: "Foto zu groß");
            var ctype = string.IsNullOrWhiteSpace(file.ContentType)
                ? "image/jpeg"
                : file.ContentType.Split(';')[0].Trim().ToLowerInvariant();
            if (ctype is not ("image/jpeg" or "image/png"))
                return Validator.Single("file",
                    "Nur JPEG- oder PNG-Bilder sind erlaubt (der Protokoll-PDF-Renderer akzeptiert nur diese Formate).");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var photoId = await repo.AddPhotoAsync(id, itemId, ms.ToArray(), ctype, ct);
            return photoId is { } pid
                ? Results.Ok(new { photoId = pid })
                : NotFound("Prüfpunkt nicht gefunden.");
        }).DisableAntiforgery();

        // GET /protocols/{id}/items/{itemId}/photos → { photoIds: [...] } (Aufnahmereihenfolge).
        api.MapGet("/protocols/{id:guid}/items/{itemId:guid}/photos", async (
            Guid id, Guid itemId, ProtocolRepository repo, CancellationToken ct) =>
            Results.Ok(new { photoIds = await repo.ListPhotoIdsAsync(id, itemId, ct) }));

        // GET /protocols/{id}/items/{itemId}/photos/{photoId} → Bild (bytes) / 404.
        api.MapGet("/protocols/{id:guid}/items/{itemId:guid}/photos/{photoId:guid}", async (
            Guid id, Guid itemId, Guid photoId, ProtocolRepository repo, CancellationToken ct) =>
        {
            var photo = await repo.GetPhotoAsync(id, itemId, photoId, ct);
            return photo is null ? NotFound("Kein Foto vorhanden.") : Results.File(photo.Bytes, photo.ContentType);
        });

        // DELETE /protocols/{id}/items/{itemId}/photos/{photoId} → 204 / 404. Draft-only
        // (frozen ⇒ Trigger ⇒ 409).
        api.MapDelete("/protocols/{id:guid}/items/{itemId:guid}/photos/{photoId:guid}", async (
            Guid id, Guid itemId, Guid photoId, ProtocolRepository repo, CancellationToken ct) =>
            await repo.DeletePhotoAsync(id, itemId, photoId, ct)
                ? Results.NoContent()
                : NotFound("Kein Foto vorhanden."));

        // ---- ADR-0053 (⑤): Dokumentationsfotos der WARTUNG — optional an einen Prüfpunkt
        //      (Teil aus der Liste) ODER ein freies Teil (partLabel) ODER ohne Teil. ----

        // POST /protocols/{id}/photos (multipart: file, itemId?, partLabel?) → {photoId}.
        // Feldarbeit (kein Büro-Gate). Draft-only (frozen ⇒ Foto-Trigger ⇒ 409). Grenzen wie der
        // Mangelfoto-Upload oben: an den PDF-Renderer angeglichen (JPEG/PNG, 2 MB) — sonst derselbe
        // Dauer-500 bei eingefrorenem Protokoll.
        api.MapPost("/protocols/{id:guid}/photos", async (
            Guid id, IFormFile file, [FromForm] Guid? itemId, [FromForm] string? partLabel,
            ProtocolRepository repo, CancellationToken ct) =>
        {
            if (file.Length == 0)
                return Validator.Single("file", "Es wurde keine Bilddatei übertragen.");
            if (file.Length > 2 * 1024 * 1024)
                return Results.Problem(detail: "Das Foto ist zu groß (max. 2 MB).",
                    statusCode: StatusCodes.Status413PayloadTooLarge, title: "Foto zu groß");
            var ctype = string.IsNullOrWhiteSpace(file.ContentType)
                ? "image/jpeg"
                : file.ContentType.Split(';')[0].Trim().ToLowerInvariant();
            if (ctype is not ("image/jpeg" or "image/png"))
                return Validator.Single("file",
                    "Nur JPEG- oder PNG-Bilder sind erlaubt (der Protokoll-PDF-Renderer akzeptiert nur diese Formate).");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var photoId = await repo.AddProtocolPhotoAsync(id, itemId, partLabel, ms.ToArray(), ctype, ct);
            return photoId is { } pid
                ? Results.Ok(new { photoId = pid })
                : NotFound("Wartung oder Prüfpunkt nicht gefunden.");
        }).DisableAntiforgery();

        // GET /protocols/{id}/photos → [{ id, itemId, itemLabel, partLabel, createdAt }].
        api.MapGet("/protocols/{id:guid}/photos", async (
            Guid id, ProtocolRepository repo, CancellationToken ct) =>
            Results.Ok(await repo.ListProtocolPhotosAsync(id, ct)));

        // GET /protocols/{id}/photos/{photoId} → Bild (bytes) / 404.
        api.MapGet("/protocols/{id:guid}/photos/{photoId:guid}", async (
            Guid id, Guid photoId, ProtocolRepository repo, CancellationToken ct) =>
        {
            var photo = await repo.GetProtocolPhotoAsync(id, photoId, ct);
            return photo is null ? NotFound("Kein Foto vorhanden.") : Results.File(photo.Bytes, photo.ContentType);
        });

        // DELETE /protocols/{id}/photos/{photoId} → 204 / 404 (frozen ⇒ Trigger ⇒ 409).
        api.MapDelete("/protocols/{id:guid}/photos/{photoId:guid}", async (
            Guid id, Guid photoId, ProtocolRepository repo, CancellationToken ct) =>
            await repo.DeleteProtocolPhotoAsync(id, photoId, ct)
                ? Results.NoContent()
                : NotFound("Kein Foto vorhanden."));

        // GET /protocols/{id}/revision → Revisionsnachweis NACHRECHNEN (AP 7.3).
        // Der content_hash wurde bisher nur geschrieben und angezeigt; geprüft hat ihn
        // nichts. Hier wird er aus dem gespeicherten Inhalt neu gebildet — nach der am
        // Protokoll hinterlegten Regelfassung, nicht nach der aktuellen — und verglichen.
        // Bewusst KEIN Büro-Gate: das ist die Auskunft „stimmt der Nachweis noch",
        // die Prüfer, Kunde und Technik gleichermaßen brauchen.
        api.MapGet("/protocols/{id:guid}/revision", async (
            Guid id, ProtocolVerificationService service, CancellationToken ct) =>
        {
            var r = await service.VerifyAsync(id, ct);
            return Results.Ok(new RevisionCheckDto(
                r.ProtocolId, r.Verdict.ToString().ToLowerInvariant(), r.Valid,
                r.Version, r.StoredHash, r.ComputedHash, RevisionMessage(r.Verdict)));
        });

        // POST /protocols/{id}/complete → 200 (Protokoll); NotFound/Incomplete via Handler
        api.MapPost("/protocols/{id:guid}/complete", async (
            Guid id, CompleteRequest req, ProtocolCompletionService service,
            ProtocolRepository repo, Wm.Infrastructure.Audit.AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            // completedOn fließt in plan.last_completed_on → Basis der Folge-Fälligkeit.
            // Fehlt das Feld, ist es default(0001-01-01); ein Zukunftsdatum verschöbe
            // den Zyklus. Beides abweisen (Backdatieren auf ein reales Datum bleibt erlaubt).
            if (req.CompletedOn == default || req.CompletedOn > Wm.Infrastructure.Common.WmTime.Today().AddDays(1))
                return Validator.Single("completedOn", "Abschlussdatum fehlt oder liegt in der Zukunft.");
            // Signatur ist eine PNG-Data-URL; der Renderer deckelt bei 2 MB Bilddaten
            // (ADR-0009). Hier die Rohlänge begrenzen, damit keine Riesenblobs in die DB
            // wandern, die nie gerendert werden (~3 MB decodiert ≈ 4 Mio Base64-Zeichen).
            // Grenze so gewählt, dass die DEKODIERTE Signatur unter dem Render-Limit bleibt
            // (2 MB, ProtocolHtmlDocument.MaxImageBytes): Base64 bläht ~4/3 auf, also < 2,7 Mio.
            // Zeichen ⇒ < 2 MB dekodiert. Eine Canvas-Unterschrift ist real nur wenige KB; das ist
            // ein Sicherheitsdeckel, der zugleich einen 500 beim späteren PDF-Rendern ausschließt.
            if (req.SignatureDataUrl is { Length: > 2_700_000 })
                return Validator.Single("signatureDataUrl", "Die Unterschrift ist zu groß.");

            var result = await service.CompleteAsync(id, req.SignerName, req.SignatureDataUrl,
                req.CustomerAbsent, req.CompletedOn, ct);
            var p = await repo.GetAsync(id, ct);
            if (p is null) return NotFound("Protokoll nicht gefunden.");

            // Nur beim ERSTEN Abschluss protokollieren (complete ist lesend-idempotent).
            if (!result.WasAlreadyComplete)
            {
                var maengel = p.Items.Count(i => i.Result == ProtocolItemResult.Defect);
                // Bewusst OHNE Unterzeichner-Namen (ADR-0030): der Name ist PII und
                // steht bereits im Protokoll selbst; das Audit referenziert das Protokoll
                // über die entity_id — der Freitext bleibt personenbezogen-frei.
                var summary = "Wartungsprotokoll abgeschlossen — "
                    + (p.CustomerAbsent ? "Kunde nicht anwesend" : "unterschrieben")
                    + (maengel > 0 ? $"; {maengel} Mangel/Mängel dokumentiert" : "") + ".";
                await audit.AppendAsync(http.ActorUserId(), "protocol.completed", "protocol",
                    id.ToString(), summary, ct);
            }
            return Results.Ok(ProtocolDto.From(p));
        });
    }

    /// <summary>
    /// Partieller Patch: nur im JSON vorhandene Keys werden übernommen (echte
    /// PATCH-Semantik ≡ Mock Object.assign). Ungültige Werte ⇒ 422.
    /// </summary>
    private static bool TryParsePatch(JsonElement body, out ItemPatch patch, out IResult? problem)
    {
        patch = default!;
        problem = null;
        if (body.ValueKind != JsonValueKind.Object)
        {
            problem = Validator.Single("body", "Ungültiger Patch.");
            return false;
        }

        bool hasResult = body.TryGetProperty("result", out var rE);
        ProtocolItemResult? result = null;
        if (hasResult && rE.ValueKind != JsonValueKind.Null)
        {
            if (!EnumWire.TryParse<ProtocolItemResult>(rE.GetString(), out var r))
            { problem = Validator.Single("result", "Ungültiges Ergebnis."); return false; }
            result = r;
        }

        bool hasMv = body.TryGetProperty("measuredValue", out var mvE);
        decimal? mv = null;
        if (hasMv && mvE.ValueKind != JsonValueKind.Null)
        {
            var raw = mvE.ValueKind == JsonValueKind.String ? mvE.GetString() : mvE.GetRawText();
            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d))
            { problem = Validator.Single("measuredValue", "Der Messwert muss eine Zahl sein."); return false; }
            mv = d;
        }

        bool hasNote = body.TryGetProperty("note", out var nE);
        string? note = hasNote && nE.ValueKind != JsonValueKind.Null ? nE.GetString() : null;

        bool hasDefect = body.TryGetProperty("defect", out var dE);
        DefectDraft? defect = null;
        if (hasDefect && dE.ValueKind != JsonValueKind.Null)
        {
            var desc = dE.TryGetProperty("description", out var descE) ? descE.GetString() : null;
            if (string.IsNullOrWhiteSpace(desc))
            { problem = Validator.Single("defect", "Ein Mangel braucht eine Beschreibung."); return false; }
            var sev = DefectSeverity.Medium;
            if (dE.TryGetProperty("severity", out var sevE) && sevE.ValueKind == JsonValueKind.String
                && EnumWire.TryParse<DefectSeverity>(sevE.GetString(), out var s)) sev = s;
            var repair = dE.TryGetProperty("repairRecommended", out var rr)
                         && rr.ValueKind is JsonValueKind.True or JsonValueKind.False && rr.GetBoolean();
            // Das Mangelfoto reist NICHT im Patch, sondern binär über den Foto-Upload
            // (ADR-0022, POST …/photo). Der Patch trägt nur die Mangel-Textfelder.
            defect = new DefectDraft(desc!.Trim(), sev, repair);
        }

        patch = new ItemPatch(hasResult, result, hasMv, mv, hasNote, note, hasDefect, defect);
        return true;
    }

    private static IResult NotFound(string detail)
        => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden", detail: detail);

    /// <summary>Klartext zum Prüfergebnis — „nicht prüfbar" darf NIE wie
    /// „manipuliert" klingen (und umgekehrt).</summary>
    private static string RevisionMessage(RevisionVerdict v) => v switch
    {
        RevisionVerdict.Valid =>
            "Der Inhalt stimmt mit dem Revisionsnachweis überein.",
        RevisionVerdict.Mismatch =>
            "Der Inhalt passt NICHT mehr zum Revisionsnachweis — das Protokoll wurde nach "
            + "dem Abschluss verändert.",
        RevisionVerdict.NotCompleted =>
            "Das Protokoll ist noch nicht abgeschlossen — es gibt noch keinen Nachweis.",
        RevisionVerdict.MissingHash =>
            "Abgeschlossen, aber ohne Revisionsnachweis — bitte an den Betreiber melden.",
        RevisionVerdict.UnknownVersion =>
            "Der Nachweis wurde mit einer neueren Regelfassung erstellt und kann von diesem "
            + "Programmstand nicht nachgerechnet werden.",
        RevisionVerdict.Anonymized =>
            "Die Inhalte wurden im Rahmen einer DSGVO-Löschung entfernt. Der Revisionsnachweis "
            + "gilt dafür nicht mehr — das ist kein Hinweis auf eine Manipulation.",
        _ => "Unbekanntes Prüfergebnis.",
    };
}
