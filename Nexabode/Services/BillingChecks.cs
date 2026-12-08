using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// Read-only checks of the billing records (Settings, Data, Check billing records). Nothing here changes any data.
// The database already refuses a second rent charge for the same stay and month, a second share of a bill for the same
// stay, and a second bill for the same month, utility and room. These checks look for what it cannot refuse:
// bills whose days overlap, a tenant charged twice for the same days, money applied beyond what a charge or payment is,
// and splits that no longer match their bill. Voided bills, charges and payments are left out.
public static class BillingChecks
{
    public static List<string> ScanExisting()
    {
        using var db = AppDb.Create();
        return Scan(db);
    }

    public static List<string> Scan(AppDbContext db)
    {
        var problems = new List<string>();

        var bills = db.UtilityBills.Include(b => b.Room).AsNoTracking()
            .Where(b => !b.IsVoided)
            .ToList()
            .OrderBy(b => b.Id)
            .ToList();

        UnreadablePeriods(bills, problems);
        OverlappingBills(db, bills, problems);
        SplitTotals(db, bills, problems);
        OverpaidCharges(db, problems);
        OverAppliedPayments(db, problems);
        return problems;
    }

    private static string BillName(UtilityBill b) =>
        $"{b.UtilityType.Trim()} bill, {UtilityOverlap.ScopeText(b)}, {b.BillingMonth}";

    // A bill whose days run backwards, or whose month can't be read, can't be compared with the others.
    private static void UnreadablePeriods(List<UtilityBill> bills, List<string> problems)
    {
        foreach (var b in bills.Where(b => UtilityRecalculation.PeriodOf(b) == null))
            problems.Add($"{BillName(b)}: the days it covers can't be read (the end may be before the start). " +
                         "Edit the bill and correct its dates.");
    }

    // Bills of the same utility that cover some of the same days and rooms (a whole-house bill covers every room),
    // and the tenants who hold a share of both, who are charged twice for those days.
    private static void OverlappingBills(AppDbContext db, List<UtilityBill> bills, List<string> problems)
    {
        var dated = bills
            .Select(b => (Bill: b, Period: UtilityRecalculation.PeriodOf(b)))
            .Where(x => x.Period != null)
            .Select(x => (x.Bill, Period: x.Period!.Value))
            .ToList();
        if (dated.Count < 2) return;

        var tenantsByBill = db.Charges   // voided shares are filtered out by the model
            .Include(c => c.Occupancy).ThenInclude(o => o.Tenant)
            .AsNoTracking()
            .Where(c => c.UtilityBillId != null && c.AdjustsChargeId == null)
            .ToList()
            .GroupBy(c => c.UtilityBillId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Occupancy.Tenant).DistinctBy(t => t.Id).ToList());

        for (var i = 0; i < dated.Count; i++)
            for (var j = i + 1; j < dated.Count; j++)
            {
                var a = dated[i];
                var b = dated[j];
                if (!UtilityOverlap.Conflicts(a.Bill.UtilityType, a.Bill.RoomId, a.Period,
                                              b.Bill.UtilityType, b.Bill.RoomId, b.Period)) continue;

                var text = $"{a.Bill.UtilityType.Trim()} bills overlap:\n{UtilityOverlap.BillLine(a.Bill)}\n{UtilityOverlap.BillLine(b.Bill)}";

                tenantsByBill.TryGetValue(a.Bill.Id, out var onA);
                tenantsByBill.TryGetValue(b.Bill.Id, out var onB);
                var both = (onA ?? new List<Tenant>()).Where(t => (onB ?? new List<Tenant>()).Any(u => u.Id == t.Id))
                    .Select(t => t.FullName)
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                if (both.Count > 0)
                    text += $"\n{ClashWarnings.JoinNames(both)} {(both.Count == 1 ? "has" : "have")} a share of both, " +
                            "so they are charged for the same days twice.";

                problems.Add(text);
            }
    }

    // A split bill whose shares (with their adjustments) no longer add up to the bill. A bill that has not been split is skipped.
    private static void SplitTotals(AppDbContext db, List<UtilityBill> bills, List<string> problems)
    {
        if (bills.Count == 0) return;
        var billIds = bills.Select(b => b.Id).ToList();

        var shares = db.Charges.AsNoTracking()
            .Where(c => c.UtilityBillId != null && billIds.Contains(c.UtilityBillId.Value) && c.AdjustsChargeId == null)
            .ToList();
        var shareIds = shares.Select(c => c.Id).ToList();
        var adjustments = db.Charges.AsNoTracking()
            .Where(c => c.AdjustsChargeId != null && shareIds.Contains(c.AdjustsChargeId.Value))
            .ToList();

        foreach (var bill in bills)
        {
            var mine = shares.Where(c => c.UtilityBillId == bill.Id).ToList();
            if (mine.Count == 0) continue;

            var mineIds = mine.Select(c => c.Id).ToHashSet();
            var total = mine.Sum(c => c.Amount) + adjustments.Where(a => mineIds.Contains(a.AdjustsChargeId!.Value)).Sum(a => a.Amount);
            if (total == bill.TotalAmount) continue;

            problems.Add($"{BillName(bill)}: the shares add up to {Fmt.Peso(total)}, but the bill is {Fmt.Peso(bill.TotalAmount)}. " +
                         "Open Utility Bills and check the split.");
        }
    }

    // A charge with more money applied to it than the charge is (for example a rent lowered after it was paid).
    private static void OverpaidCharges(AppDbContext db, List<string> problems)
    {
        var charges = db.Charges
            .Include(c => c.Allocations)
            .Include(c => c.Occupancy).ThenInclude(o => o.Tenant)
            .AsNoTracking()
            .ToList()
            .OrderBy(c => c.Occupancy.Tenant.FullName, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.DueDate).ThenBy(c => c.Id);

        foreach (var c in charges)
        {
            var paid = c.Allocations.Sum(a => a.AmountApplied);
            if (paid <= c.Amount) continue;

            var label = c.ChargeType == ChargeType.Rent ? ChargeActions.Label(c) : $"{ChargeActions.Label(c)} ({c.BillingMonth})";
            problems.Add($"{c.Occupancy.Tenant.FullName}: {label} is {Fmt.Peso(c.Amount)}, but {Fmt.Peso(paid)} has been applied to it.");
        }
    }

    // A payment with more applied to charges than the payment itself.
    private static void OverAppliedPayments(AppDbContext db, List<string> problems)
    {
        var payments = db.Payments
            .Include(p => p.Tenant)
            .Include(p => p.Allocations)
            .AsNoTracking()
            .Where(p => !p.IsVoided)
            .ToList()
            .OrderBy(p => p.PaymentDate).ThenBy(p => p.Id);

        foreach (var p in payments)
        {
            var applied = p.Allocations.Sum(a => a.AmountApplied);
            if (applied <= p.Amount) continue;

            problems.Add($"{p.Tenant.FullName}: payment {p.ReceiptNo ?? "(no receipt number)"} of {Fmt.Date(p.PaymentDate)} is for " +
                         $"{Fmt.Peso(p.Amount)}, but {Fmt.Peso(applied)} has been applied to charges.");
        }
    }
}
