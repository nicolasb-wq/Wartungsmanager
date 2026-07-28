using Wm.Api.Common;
using Wm.Domain.Sales;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Sales;

public sealed record ContractRequest(
    Guid? CustomerId, string? Title, string? Notes, int TermMonths, int PriceCents, int DiscountPercent,
    int PriceIndexPercent, string? BillingInterval, bool AutoRenew, int? RenewTermMonths, int NoticePeriodDays);
public sealed record SetAssetsRequest(IReadOnlyList<Guid>? AssetIds);
public sealed record ActivateContractRequest(DateOnly? StartOn);
public sealed record CancelContractRequest(string? Note);

/// <summary>
/// Wartungsverträge (ADR-0076) — Verwaltung (office-only). Anlegen (Entwurf), Liste, Detail, Entwurf
/// bearbeiten, Aktivieren (Nummer + Laufzeit + erste Abrechnung), Kündigen/Verwerfen.
/// </summary>
public static class ContractEndpoints
{
    public static void MapContractEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/contracts").RequireAuthorization("billing");

        api.MapGet("/", async (int? page, int? pageSize, ServiceContractRepository repo, CancellationToken ct) =>
        {
            var p = PageParams.From(page, pageSize);
            var items = await repo.ListAsync((p.Page - 1) * p.PageSize, p.PageSize, ct);
            return Results.Ok(new Paged<ContractListRow>(items, p.Page, p.PageSize, await repo.CountAsync(ct)));
        });

        // Wiederkehrender Umsatz (P6): MRR/ARR + bald auslaufende Verträge. Für Auswertung + Dashboard.
        api.MapGet("/summary", async (int? windowDays, ServiceContractRepository repo, CancellationToken ct) =>
        {
            var w = Math.Clamp(windowDays ?? 90, 1, 365);
            return Results.Ok(await repo.RevenueSummaryAsync(w, ct));
        });

        api.MapGet("/{id:guid}", async (Guid id, ServiceContractRepository repo, CancellationToken ct) =>
        {
            var c = await repo.GetAsync(id, ct);
            return c is null ? NotFound() : Results.Ok(c);
        });

        api.MapPost("/", async (
            ContractRequest req, ServiceContractRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (Validate(req, out var input) is { } problem) return problem;
            var (error, id) = await repo.CreateAsync(input, ct);
            if (error != CreateContractError.None || id is null)
                return Validator.Single("customerId", "Bitte einen Kunden wählen.");
            var c = await repo.GetAsync(id.Value, ct);
            await audit.AppendAsync(http.ActorUserId(), "contract.created", "service_contract", id.Value.ToString(),
                $"Wartungsvertrag-Entwurf für {c!.CustomerName} angelegt.", ct);
            return Results.Created($"/api/v1/contracts/{id}", c);
        });

        api.MapPut("/{id:guid}", async (
            Guid id, ContractRequest req, ServiceContractRepository repo, CancellationToken ct) =>
        {
            if (Validate(req, out var input) is { } problem) return problem;
            var ok = await repo.UpdateDraftAsync(id, input, ct);
            if (ok is null) return NotFound();
            if (ok == false)
                return Results.Problem(statusCode: 409, title: "Nicht mehr im Entwurf",
                    detail: "Nur ein Vertrag im Status Entwurf kann bearbeitet werden.");
            return Results.Ok(await repo.GetAsync(id, ct));
        });

        // Vertrag als PDF (office-only). Entwürfe tragen den Vermerk ENTWURF. Fremd/unbekannt ⇒ 404.
        api.MapGet("/{id:guid}/pdf", async (Guid id, Wm.Infrastructure.Pdf.ContractPdfService pdf, CancellationToken ct) =>
        {
            var bytes = await pdf.RenderAsync(id, ct);   // ContractNotFoundException ⇒ 404 (Handler)
            return Results.File(bytes, "application/pdf", $"wartungsvertrag-{id}.pdf");
        });

        // Anlagen-Abdeckung (P7): welche Anlagen des Kunden deckt dieser Vertrag ab (+ Plan-Status).
        api.MapGet("/{id:guid}/assets", async (Guid id, ServiceContractRepository repo, CancellationToken ct) =>
        {
            var rows = await repo.AssetCoverageAsync(id, ct);
            return rows is null ? NotFound() : Results.Ok(rows);
        });

        // Abgedeckte Anlagen setzen (Ersetzen). Nur Anlagen des Vertragskunden.
        api.MapPut("/{id:guid}/assets", async (
            Guid id, SetAssetsRequest req, ServiceContractRepository repo, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            var result = await repo.SetAssetsAsync(id, req.AssetIds ?? [], ct);
            if (result == SetAssetsResult.NotFound) return NotFound();
            if (result == SetAssetsResult.AlienAsset)
                return Validator.Single("assetIds", "Eine Anlage gehört nicht zu diesem Kunden.");
            await audit.AppendAsync(http.ActorUserId(), "contract.assets_set", "service_contract", id.ToString(),
                $"Anlagen-Abdeckung aktualisiert ({(req.AssetIds?.Count ?? 0)} Anlage(n)).", ct);
            return Results.Ok(await repo.AssetCoverageAsync(id, ct));
        });

        // Aus dem Vertrag Wartungspläne erzeugen: für jede abgedeckte Anlage ohne aktiven Plan einen
        // anlegen (Kategorie-Intervall) und die fälligen Aufgaben generieren. Idempotent.
        api.MapPost("/{id:guid}/assets/plans", async (
            Guid id, ServiceContractRepository repo, Wm.Infrastructure.Repositories.PlanRepository plans,
            Wm.Domain.Maintenance.Application.MaintenancePlanService planService, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            var rows = await repo.AssetCoverageAsync(id, ct);
            if (rows is null) return NotFound();
            var toPlan = rows.Where(r => r.InContract && !r.HasActivePlan)
                .Select(r => (r.AssetId, r.DefaultIntervalMonths)).ToList();
            var created = await repo.GeneratePlansAsync(toPlan, plans, planService, ct);   // atomar (F10)
            if (created > 0)
                await audit.AppendAsync(http.ActorUserId(), "contract.plans_generated", "service_contract", id.ToString(),
                    $"{created} Wartungsplan/-pläne aus dem Vertrag erzeugt.", ct);
            return Results.Ok(new { created });
        });

        api.MapPost("/{id:guid}/activate", async (
            Guid id, ActivateContractRequest req, ServiceContractRepository repo, AuditLogger audit,
            Wm.Domain.Maintenance.Application.IClock clock, HttpContext http, CancellationToken ct) =>
        {
            // v2-Fund V2-1 (= Erstprüfung P-11, dessen Fix nur dokumentiert, nie umgesetzt war):
            // `startOn` steuert EndOn UND NextInvoiceOn. Ungeprüft erlaubt ein absurdes Datum weit
            // in der Vergangenheit (Tippfehler „2021" statt „2026") rückwirkende Abrechnung über
            // Jahre und ein „aktiver" Vertrag mit bereits vergangenem EndOn; eines weit in der
            // Zukunft („2199") bläht das ARR auf und wird nie abgerechnet.
            //
            // Fenster: 18 Monate zurück bis 12 Monate voraus. BEWUSST großzügig nach hinten —
            // ein Betrieb aktiviert einen Vertrag durchaus rückwirkend „zum Jahresanfang"
            // (die Abrechnung holt die fälligen Perioden je Nacht nach). Ein engeres Fenster
            // (die in P-11 dokumentierten 90 Tage) hätte genau das verboten und die eigenen
            // Abrechnungstests gebrochen, die 5–7 Monate zurückdatieren — vermutlich der Grund,
            // warum der P-11-Fix nie tatsächlich landete. Geblockt wird nur der Unfug (Jahre).
            if (req.StartOn is { } start)
            {
                var heute = clock.Today;
                if (start < heute.AddMonths(-18) || start > heute.AddYears(1))
                    return Validator.Single("startOn",
                        "Das Startdatum muss zwischen 18 Monaten in der Vergangenheit und einem Jahr "
                        + "in der Zukunft liegen.");
            }

            var result = await repo.ActivateAsync(id, req.StartOn, ct);
            if (result == ActivateContractResult.NotFound) return NotFound();
            if (result == ActivateContractResult.Forbidden)
                return Validator.Single("status", "Nur ein Vertrag im Status Entwurf kann aktiviert werden.");
            var c = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "contract.activated", "service_contract", id.ToString(),
                $"Wartungsvertrag Nr. {c!.Number} aktiviert (Laufzeit bis {c.EndOn}).", ct);
            return Results.Ok(c);
        });

        // „Jetzt abrechnen" — die anstehende Periode eines aktiven Vertrags sofort in Rechnung stellen.
        api.MapPost("/{id:guid}/invoice", async (
            Guid id, Wm.Infrastructure.Billing.ContractBillingService billing, ServiceContractRepository repo,
            AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var result = await billing.BillNowAsync(id, ct);
            switch (result)
            {
                case Wm.Infrastructure.Billing.ContractBillingResult.NotFound: return NotFound();
                case Wm.Infrastructure.Billing.ContractBillingResult.NotActive:
                    return Validator.Single("status", "Nur ein aktiver Vertrag kann abgerechnet werden.");
                case Wm.Infrastructure.Billing.ContractBillingResult.Nothing:
                    return Validator.Single("status", "Für diesen Vertrag ist keine Abrechnung offen.");
                // P-10: Ein paralleler Aufruf (zweiter Tab, oder der Nachtjob) hat genau diese
                // Periode bereits abgerechnet. Kein Fehler — nur nichts mehr zu tun. Der Vertrag
                // wird trotzdem im aktuellen Stand zurückgegeben, damit die Oberfläche stimmt.
                case Wm.Infrastructure.Billing.ContractBillingResult.AlreadyBilled:
                    return Results.Ok(await repo.GetAsync(id, ct));
            }
            var c = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "contract.invoiced", "service_contract", id.ToString(),
                $"Wartungsvertrag Nr. {c!.Number} abgerechnet (nächste Abrechnung: {c.NextInvoiceOn?.ToString() ?? "—"}).", ct);
            return Results.Ok(c);
        });

        api.MapPost("/{id:guid}/cancel", async (
            Guid id, CancelContractRequest req, ServiceContractRepository repo, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            var result = await repo.CancelAsync(id, req.Note, ct);
            if (result == CancelContractResult.NotFound) return NotFound();
            if (result == CancelContractResult.Forbidden)
                return Validator.Single("status", "Dieser Vertrag kann nicht (mehr) gekündigt werden.");
            var c = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "contract.cancelled", "service_contract", id.ToString(),
                $"Wartungsvertrag {(c!.Number is { } n ? "Nr. " + n : "(Entwurf)")} gekündigt/verworfen.", ct);
            return Results.Ok(c);
        });
    }

    /// <summary>Prüft die Eingabe und baut den <see cref="ContractInput"/>; null ⇒ ok.</summary>
    private static IResult? Validate(ContractRequest req, out ContractInput input)
    {
        input = null!;
        var v = new Validator();
        v.Check(!string.IsNullOrWhiteSpace(req.Title) && req.Title.Length <= 200, "title", "Titel fehlt oder ist zu lang.");
        v.Check(req.TermMonths is >= 1 and <= 600, "termMonths", "Laufzeit muss zwischen 1 und 600 Monaten liegen.");
        v.Check(req.PriceCents is >= 0 and <= 100_000_000, "priceCents", "Der Preis muss zwischen 0 und 1.000.000 € liegen.");
        v.Check(req.DiscountPercent is >= 0 and <= 100, "discountPercent", "Der Rabatt muss zwischen 0 und 100 % liegen.");
        v.Check(req.PriceIndexPercent is >= 0 and <= 100, "priceIndexPercent", "Die Preisanpassung muss zwischen 0 und 100 % liegen.");
        v.Check(req.NoticePeriodDays is >= 0 and <= 365, "noticePeriodDays", "Kündigungsfrist muss zwischen 0 und 365 Tagen liegen.");
        v.Check(req.RenewTermMonths is null or (>= 1 and <= 600), "renewTermMonths", "Verlängerungslaufzeit muss zwischen 1 und 600 Monaten liegen.");
        var okInterval = EnumWire.TryParse(req.BillingInterval ?? "yearly", out BillingInterval interval);
        v.Check(okInterval, "billingInterval", "Ungültiges Abrechnungsintervall (monthly, quarterly, yearly).");
        // F9: Laufzeit muss ein ganzes Vielfaches des Intervalls sein (quartalsweise ⇒ volle Quartale,
        // jährlich ⇒ volle Jahre) — sonst würde die letzte Periode über das Vertragsende hinausragen.
        v.Check(!okInterval || ContractMath.TermFitsInterval(req.TermMonths, interval), "termMonths",
            "Die Laufzeit muss zum Abrechnungsintervall passen (quartalsweise: volle Quartale, jährlich: volle Jahre).");
        // F16: auch die (optionale) Verlängerungslaufzeit muss zum Intervall passen (saubere Folge-Perioden).
        v.Check(!okInterval || req.RenewTermMonths is null || ContractMath.TermFitsInterval(req.RenewTermMonths.Value, interval),
            "renewTermMonths", "Die Verlängerungslaufzeit muss zum Abrechnungsintervall passen.");
        if (v.ToResult() is { } problem) return problem;

        input = new ContractInput(req.CustomerId, req.Title!, req.Notes, req.TermMonths, req.PriceCents,
            req.DiscountPercent, req.PriceIndexPercent, interval, req.AutoRenew, req.RenewTermMonths, req.NoticePeriodDays);
        return null;
    }

    private static IResult NotFound()
        => Results.Problem(statusCode: 404, title: "Nicht gefunden", detail: "Wartungsvertrag nicht gefunden.");
}
