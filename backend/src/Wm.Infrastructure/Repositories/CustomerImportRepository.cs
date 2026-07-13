using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Domain.Crm.Import;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// B6 §9 — Persistiert die validen Importzeilen. Duplikat-Strategie (Name+PLZ,
/// CustomerImport.FindDuplicate) gilt gegen bestehende Kunden UND innerhalb des
/// Batches; alle Einfügungen in EINER Transaktion.
/// </summary>
public sealed class CustomerImportRepository(WmDbContext ctx)
{
    public Task<(int Imported, int SkippedDuplicates)> PersistAsync(
        IReadOnlyList<CustomerImport.ParsedCustomer> valid, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var seen = (await ctx.Customers.AsNoTracking()
                    .Where(c => c.DeletedAt == null)
                    .Select(c => new { c.DisplayName, c.PostalCode }).ToListAsync(ct))
                .Select(e => (e.DisplayName, e.PostalCode)).ToList();

            int imported = 0, skipped = 0;
            foreach (var p in valid)
            {
                if (CustomerImport.FindDuplicate(p, seen)) { skipped++; continue; }
                ctx.Customers.Add(new Customer
                {
                    DisplayName = p.DisplayName, Email = p.Email, Phone = p.Phone,
                    Street = p.Street, PostalCode = p.PostalCode, City = p.City,
                    Notes = p.Notes, EmailConsent = false,
                });
                seen.Add((p.DisplayName, p.PostalCode));
                imported++;
            }
            await ctx.SaveChangesAsync(ct);
            return (imported, skipped);
        }, ct);
}
