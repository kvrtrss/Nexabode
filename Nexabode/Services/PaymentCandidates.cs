using Microsoft.EntityFrameworkCore;
using Nexabode.Data;

namespace Nexabode.Services;

// Who can be paid for in Record payment. A tenant with nothing unpaid is not listed: there is nothing to pay,
// and a payment bigger than what is owed is only change to give back, never kept as credit.
public static class PaymentCandidates
{
    public const string NobodyOwes = "Nobody has an unpaid balance right now, so there is nothing to record.";

    public static string NothingToPay(string tenant) => $"{tenant} has no unpaid charges, so there is nothing to pay.";

    // The tenants who have at least one charge that is not fully paid. Voided charges and cancelled stays are not counted.
    public static HashSet<int> TenantIdsWithBalance(AppDbContext db) =>
        db.Charges
            .Include(c => c.Allocations)
            .Include(c => c.Occupancy)
            .ToList()
            .Where(c => c.Occupancy != null && c.Amount - c.Allocations.Sum(a => a.AmountApplied) > 0)
            .Select(c => c.Occupancy.TenantId)
            .ToHashSet();
}
