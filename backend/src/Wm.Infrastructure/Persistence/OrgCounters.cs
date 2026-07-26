using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wm.Infrastructure.Persistence;

/// <summary>
/// Atomare Vergabe der fortlaufenden Org-Nummernkreise (Rechnung/Vertrag/Angebot) — Review-Fix F3.
/// Statt „laden, +1, speichern" im App-Code (Read-modify-write unter READ COMMITTED ⇒ zwei gleichzeitige
/// Vorgänge derselben Org lesen dieselbe Nummer und eine Transaktion stirbt am UNIQUE-Constraint) vergibt
/// ein einzelnes <c>UPDATE … RETURNING</c> die Nummer atomar: die Zeilensperre auf der Org hält bis zum
/// Commit und serialisiert konkurrierende Vergaben. Ausgeführt als reines ADO-Kommando auf der VERBINDUNG
/// der bestehenden Transaktion (EF-<c>SqlQuery</c> würde die Anweisung als Unterabfrage umschließen — das
/// ist für ein datenveränderndes <c>UPDATE … RETURNING</c> nicht möglich). RLS bleibt aktiv (dieselbe
/// wm_app-Verbindung mit gesetztem app.current_org). Liefert die ZU VERWENDENDE Nummer (Wert VOR +1).
/// </summary>
internal static class OrgCounters
{
    public static Task<int> NextInvoiceNumberAsync(WmDbContext ctx, Guid orgId, CancellationToken ct = default)
        => AllocateAsync(ctx, "next_invoice_number", orgId, ct);

    public static Task<int> NextContractNumberAsync(WmDbContext ctx, Guid orgId, CancellationToken ct = default)
        => AllocateAsync(ctx, "next_contract_number", orgId, ct);

    public static Task<int> NextQuoteNumberAsync(WmDbContext ctx, Guid orgId, CancellationToken ct = default)
        => AllocateAsync(ctx, "next_quote_number", orgId, ct);

    // column ist NICHT nutzergesteuert (feste Whitelist oben) ⇒ kein Injection-Risiko; orgId ist parametrisiert.
    private static async Task<int> AllocateAsync(WmDbContext ctx, string column, Guid orgId, CancellationToken ct)
    {
        var conn = ctx.Database.GetDbConnection();
        await using DbCommand cmd = conn.CreateCommand();
        cmd.Transaction = ctx.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText =
            $"UPDATE organization SET {column} = {column} + 1 WHERE id = @o RETURNING ({column} - 1)";
        var p = cmd.CreateParameter();
        p.ParameterName = "o";
        p.Value = orgId;
        cmd.Parameters.Add(p);
        var result = await cmd.ExecuteScalarAsync(ct);
        return (int)result!;
    }
}
