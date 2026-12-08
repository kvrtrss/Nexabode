using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// What restoring one voided payment would change.
public sealed record PaymentRestorePlan(
    int PaymentId, int TenantId, string Tenant, string ReceiptNo, DateOnly Date, decimal Amount,
    bool FromDeposit, decimal RefundToUndo, List<(int ChargeId, decimal Applied, string Line)> Lines);

// Void and restore for one payment (a payment is never deleted, so the receipt is always kept). The caller saves, so the change and its history entry are saved together.
public static class PaymentActions
{
    private static DateOnly Today => DateOnly.FromDateTime(Clock.Today);

    // Returns the reason it could not be done, or null when it was done.
    public static string? Void(AppDbContext db, int paymentId, string reason, decimal givenBack)
    {
        var payment = db.Payments
            .Include(p => p.Allocations).ThenInclude(a => a.Charge)
            .FirstOrDefault(p => p.Id == paymentId);
        if (payment == null) return "That payment could not be found.";
        if (payment.IsVoided) return "This payment is already voided.";

        // A payment made from the deposit gives its money back to the deposit, so nothing is handed to the tenant.
        if (payment.Source == DepositService.PaymentSource) givenBack = 0;
        givenBack = MoneyRounding.Round(givenBack);
        if (givenBack < 0 || givenBack > payment.Amount)
            return $"The amount given back cannot be more than the payment amount ({Fmt.Peso(payment.Amount)}).";

        // Remember what the payment had paid, then free those charges.
        var applied = string.Join("; ", payment.Allocations.Select(a =>
            $"{a.Charge.Description ?? a.Charge.ChargeType.ToString()} ({a.Charge.BillingMonth}) {Fmt.Peso(a.AmountApplied)}"));

        // Note the money given back on the charges this payment had paid, oldest due date first.
        var left = givenBack;
        foreach (var allocation in payment.Allocations.OrderBy(a => a.Charge.DueDate).ThenBy(a => a.ChargeId))
        {
            if (left <= 0) break;
            var give = Math.Min(left, allocation.AmountApplied);
            allocation.Charge.RefundedAmount += give;
            allocation.Charge.RefundedOn = Today;
            left -= give;
        }

        db.PaymentAllocations.RemoveRange(payment.Allocations);
        payment.IsVoided = true;
        payment.VoidReason = reason
            + (applied == "" ? "" : $" (was applied to: {applied})")
            + (givenBack > 0 ? $" (refunded to tenant: {Fmt.Peso(givenBack)})" : "");
        payment.VoidedOn = Today;
        payment.RefundedOnVoid = givenBack;
        AuditService.Record(db, "Payment", payment.Id, payment.TenantId, "Voided",
                            payment.Amount.ToString("0.00", CultureInfo.InvariantCulture), null, reason);
        return null;
    }

    // Reads only. Either a plan, or the reason the payment cannot be restored.
    public static (PaymentRestorePlan? Plan, string? Problem) PlanRestore(AppDbContext db, int paymentId)
    {
        var payment = db.Payments.Include(p => p.Tenant).FirstOrDefault(p => p.Id == paymentId);
        if (payment == null) return (null, "That payment could not be found.");

        var open = db.Charges
            .Include(c => c.UtilityBill)
            .Include(c => c.Allocations)
            .Where(c => c.Occupancy.TenantId == payment.TenantId)
            .ToList()
            .Select(c => (Charge: c, Balance: c.Amount - c.Allocations.Sum(a => a.AmountApplied)))
            .Where(x => x.Balance > 0)
            .OrderBy(x => x.Charge.DueDate).ThenBy(x => x.Charge.Id)
            .ToList();

        var fromDeposit = payment.Source == DepositService.PaymentSource;
        var held = fromDeposit ? DepositService.Summary(db, payment.TenantId).Held : 0m;
        var refundBeforeUpdate = payment.RefundedOnVoid == 0 &&
                                 (payment.VoidReason ?? "").Contains("refunded to tenant", StringComparison.OrdinalIgnoreCase);

        var blocked = RecordActionRules.PaymentRestoreBlocked(payment.IsVoided, payment.Amount, open.Sum(x => x.Balance),
                                                              fromDeposit, held, refundBeforeUpdate);
        if (blocked != null) return (null, blocked);

        var split = PaymentRules.AllocateOldestFirst(payment.Amount, open.Select(x => (x.Charge.Id, x.Balance)));
        if (split.Sum(a => a.Applied) != payment.Amount)
            return (null, "The tenant's unpaid charges could not take the whole payment, so it cannot be restored.");

        var byId = open.ToDictionary(x => x.Charge.Id, x => x.Charge);
        var lines = split.Select(a => (a.ChargeId, a.Applied,
            $"{BillingHelpers.ItemOf(byId[a.ChargeId])} {Fmt.Peso(a.Applied)} ({BillingHelpers.MonthLabel(byId[a.ChargeId].BillingMonth)})")).ToList();

        return (new PaymentRestorePlan(payment.Id, payment.TenantId, payment.Tenant.FullName, payment.ReceiptNo ?? "", payment.PaymentDate,
                                       payment.Amount, fromDeposit, payment.RefundedOnVoid, lines), null);
    }

    // Makes the change on the tracked records and writes the change history. The caller saves.
    public static void ApplyRestore(AppDbContext db, PaymentRestorePlan plan, string reason)
    {
        var payment = db.Payments.First(p => p.Id == plan.PaymentId);

        foreach (var (chargeId, applied, _) in plan.Lines)
            payment.Allocations.Add(new PaymentAllocation { ChargeId = chargeId, AmountApplied = applied });

        // Take back the "refunded" note that voiding left on the charges.
        var left = payment.RefundedOnVoid;
        if (left > 0)
        {
            var ids = plan.Lines.Select(l => l.ChargeId).ToList();
            foreach (var charge in db.Charges.Where(c => ids.Contains(c.Id)).OrderBy(c => c.DueDate).ThenBy(c => c.Id).ToList())
            {
                if (left <= 0) break;
                var take = Math.Min(left, charge.RefundedAmount);
                if (take <= 0) continue;
                charge.RefundedAmount -= take;
                if (charge.RefundedAmount <= 0) charge.RefundedOn = null;
                left -= take;
            }
        }

        AuditService.Record(db, "Payment", payment.Id, payment.TenantId, "Restored",
                            string.IsNullOrWhiteSpace(payment.VoidReason) ? "Voided" : $"Voided: {payment.VoidReason}",
                            payment.Amount.ToString("0.00", CultureInfo.InvariantCulture), reason);

        payment.IsVoided = false;
        payment.VoidReason = null;
        payment.VoidedOn = null;
        payment.RefundedOnVoid = 0;
    }
}
