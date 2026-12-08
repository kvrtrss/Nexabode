using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// Void and restore for one utility bill. A bill that is split is voided together with the shares charged from it.
// The caller saves. Each method returns the reason it could not be done, or null when it was done.
public static class UtilityBillActions
{
    private static DateOnly Today => DateOnly.FromDateTime(Clock.Today);

    // The shares of the bill that are active now, and any adjustment charges made against them.
    private static List<Charge> ActiveShares(AppDbContext db, int billId)
    {
        var shares = db.Charges.Include(c => c.Allocations).Where(c => c.UtilityBillId == billId).ToList();   // voided ones are filtered out
        var ids = shares.Select(s => s.Id).ToList();
        var adjustments = db.Charges.Include(c => c.Allocations)
            .Where(c => c.AdjustsChargeId != null && ids.Contains(c.AdjustsChargeId.Value)).ToList();
        return shares.Concat(adjustments).ToList();
    }

    private static string Describe(UtilityBill b) =>
        $"{b.UtilityType} {b.BillingMonth}, {StayEditService.MoneyText(b.TotalAmount)}";

    // True when money has been applied to any share of the bill (then the bill cannot be voided).
    public static bool SharesHavePayments(AppDbContext db, int billId) =>
        ActiveShares(db, billId).Any(c => c.Allocations.Count > 0);

    // How many shares void/restore would touch (for the window that asks for the reason).
    public static int ShareCount(AppDbContext db, int billId, bool voided) =>
        voided ? VoidedWithBill(db, billId).Count : ActiveShares(db, billId).Count;

    private static List<Charge> VoidedWithBill(AppDbContext db, int billId)
    {
        var prefix = RecordActionRules.BillVoidedPrefix;
        var shares = db.Charges.IgnoreQueryFilters()
            .Where(c => c.UtilityBillId == billId && c.IsVoided && c.VoidReason != null && c.VoidReason.StartsWith(prefix))
            .ToList();
        var ids = shares.Select(s => s.Id).ToList();
        var adjustments = db.Charges.IgnoreQueryFilters()
            .Where(c => c.AdjustsChargeId != null && ids.Contains(c.AdjustsChargeId.Value)
                        && c.IsVoided && c.VoidReason != null && c.VoidReason.StartsWith(prefix))
            .ToList();
        return shares.Concat(adjustments).ToList();
    }

    // Tenants who would be charged twice if this voided bill were restored (they already hold a share of another
    // bill for the same utility and days). Empty when there is no clash. The page asks before restoring.
    public static List<DoubleBilling> RestoreOverlaps(AppDbContext db, int billId)
    {
        var bill = db.UtilityBills.Find(billId);
        if (bill == null || UtilityRecalculation.PeriodOf(bill) is not BillPeriod period) return new();

        var back = VoidedWithBill(db, billId).Where(c => c.AdjustsChargeId == null).Select(c => c.Id).ToList();
        if (back.Count == 0) return new();

        var tenantIds = db.Charges.IgnoreQueryFilters()
            .Where(c => back.Contains(c.Id))
            .Select(c => c.Occupancy.TenantId).Distinct().ToList();
        return UtilityOverlap.DoubleBilled(db, bill, period, tenantIds);
    }

    public static string? Void(AppDbContext db, int billId, string reason)
    {
        var bill = db.UtilityBills.Find(billId);
        if (bill == null) return "That bill could not be found.";

        var charges = ActiveShares(db, billId);
        var blocked = RecordActionRules.BillVoidBlocked(bill.IsVoided, charges.Any(c => c.Allocations.Count > 0));
        if (blocked != null) return blocked;

        foreach (var charge in charges)
        {
            charge.IsVoided = true;
            charge.VoidReason = RecordActionRules.BillVoidedPrefix + reason;
            charge.VoidedOn = Today;
        }

        bill.IsVoided = true;
        bill.VoidReason = reason;
        bill.VoidedOn = Today;

        AuditService.Record(db, "UtilityBill", bill.Id, null, "Voided", Describe(bill),
                            charges.Count > 0 ? $"{Fmt.Count(charges.Count, "share")} voided" : null, reason);
        return null;
    }

    public static string? Restore(AppDbContext db, int billId, string reason)
    {
        var bill = db.UtilityBills.Find(billId);
        if (bill == null) return "That bill could not be found.";

        var blocked = RecordActionRules.BillRestoreBlocked(bill.IsVoided);
        if (blocked != null) return blocked;

        var back = VoidedWithBill(db, billId);

        foreach (var charge in back)
        {
            charge.IsVoided = false;
            charge.VoidReason = null;
            charge.VoidedOn = null;
            charge.IsArchived = false;
        }

        AuditService.Record(db, "UtilityBill", bill.Id, null, "Restored",
                            string.IsNullOrWhiteSpace(bill.VoidReason) ? "Voided" : $"Voided: {bill.VoidReason}",
                            back.Count > 0 ? $"{Describe(bill)}, {Fmt.Count(back.Count, "share")} restored" : Describe(bill), reason);

        bill.IsVoided = false;
        bill.VoidReason = null;
        bill.VoidedOn = null;
        return null;
    }
}
