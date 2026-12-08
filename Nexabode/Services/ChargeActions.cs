using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// Void and restore for one charge (a charge is never deleted, so the record of it is always kept). Each method changes the tracked records and writes the change history;
// the caller saves (so the change and its history entry are saved together). Each returns the reason it could not
// be done, written for the person, or null when it was done.
public static class ChargeActions
{
    public static Charge? Load(AppDbContext db, int chargeId) =>
        db.Charges.IgnoreQueryFilters()
            .Include(c => c.Allocations)
            .Include(c => c.UtilityBill)
            .Include(c => c.Occupancy).ThenInclude(o => o.Tenant)
            .FirstOrDefault(c => c.Id == chargeId);

    // What the charge is called in the change history, e.g. "Rent 2026-11" or "Electricity share".
    public static string Label(Charge c) =>
        c.ChargeType == ChargeType.Rent ? $"Rent {c.BillingMonth}" : (c.Description ?? c.ChargeType.ToString());

    private static DateOnly Today => DateOnly.FromDateTime(Clock.Today);

    // True for a rent charge that has adjustment charges (not voided) added to it. Only rent is checked: the rent
    // page shows the rent and its adjustments as one amount, so the rent cannot be voided out from under them.
    public static bool HasActiveAdjustments(AppDbContext db, Charge charge) =>
        charge.ChargeType == ChargeType.Rent &&
        db.Charges.IgnoreQueryFilters().Any(c => c.AdjustsChargeId == charge.Id && !c.IsVoided);

    public static string? Void(AppDbContext db, int chargeId, string reason)
    {
        var charge = Load(db, chargeId);
        if (charge == null) return "That charge could not be found.";

        var blocked = RecordActionRules.ChargeVoidBlocked(charge.IsVoided, charge.Allocations.Count > 0,
                                                          HasActiveAdjustments(db, charge));
        if (blocked != null) return blocked;

        charge.IsVoided = true;
        charge.VoidReason = reason;
        charge.VoidedOn = Today;
        AuditService.Record(db, "Charge", charge.Id, charge.Occupancy.TenantId, $"{Label(charge)}: voided",
                            StayEditService.MoneyText(charge.Amount), null, reason);
        return null;
    }

    // For a charge that is not rent. A rent charge is restored with RentRestore, which also recalculates it.
    public static string? Restore(AppDbContext db, int chargeId, string reason)
    {
        var charge = Load(db, chargeId);
        if (charge == null) return "That charge could not be found.";
        if (charge.ChargeType == ChargeType.Rent) return "A rent charge is restored with Restore charge on Rent Billing or Billing Charges.";

        var isShare = charge.UtilityBillId != null;
        var billVoided = isShare && charge.UtilityBill is { IsVoided: true };
        var another = isShare && db.Charges.Any(x => x.Id != charge.Id && x.UtilityBillId == charge.UtilityBillId
                                                     && x.OccupancyId == charge.OccupancyId);   // voided ones are filtered out

        var blocked = RecordActionRules.ChargeRestoreBlocked(charge.IsVoided, isShare, billVoided, another);
        if (blocked != null) return blocked;

        AuditService.Record(db, "Charge", charge.Id, charge.Occupancy.TenantId, $"{Label(charge)}: restored",
                            string.IsNullOrWhiteSpace(charge.VoidReason) ? "Voided" : $"Voided: {charge.VoidReason}",
                            StayEditService.MoneyText(charge.Amount), reason);

        charge.IsVoided = false;
        charge.VoidReason = null;
        charge.VoidedOn = null;
        charge.IsArchived = false;   // it has a balance again
        return null;
    }
}
