using System.Windows;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

// Editing and removing a single stay, shared by the Tenants page and the clash tools on Rooms & Beds, so both
// follow exactly the same safety rules. Each returns true when something was saved. 'afterSave' runs as soon
// as the change is saved and before any message is shown, so the screen can refresh behind the message.
public static class StayActions
{

    // ---------- Edit this stay ----------

    public static bool Edit(Window? owner, int stayId, Action? afterSave = null)
    {
        using var db = AppDb.Create();
        var stay = db.Occupancies.Find(stayId);
        if (stay == null) return false;

        var tenantName = db.Tenants.Find(stay.TenantId)?.FullName ?? "";
        var chargeCount = db.Charges.IgnoreQueryFilters().Count(c => c.OccupancyId == stay.Id);

        DepositSummary depositSummary;
        using (var sumDb = AppDb.Create())
            depositSummary = DepositService.Summary(sumDb, stay.TenantId);
        var minDeposit = Math.Max(stay.DepositRefunded, stay.Deposit - depositSummary.Held);

        var beds = BedListRules.Order(db.Beds
                .Include(b => b.Room)
                .ToList()
                .Where(b => b.Id == stay.BedId || (b.IsActive && b.Room.IsActive && !b.IsMaintenance && !b.Room.IsMaintenance)))
            .Select(b => BedChoice.From(b))
            .ToList();

        var current = new StayEdit
        {
            BedId = stay.BedId,
            MoveIn = stay.MoveInDate,
            MoveOut = stay.MoveOutDate,
            Rent = stay.AgreedRent,
            Deposit = stay.Deposit
        };

        var note = chargeCount > 0
            ? $"This stay has {Fmt.Count(chargeCount, "billing record")}. Changing its dates does not change them yet. " +
              "Review them in Rent Billing and Billing Charges afterwards."
            : null;

        var result = StayEditDialog.Ask(owner, $"Edit stay: {tenantName}", note, beds, current,
            hardCheck: r => r.Deposit < minDeposit
                ? $"The deposit cannot be less than {Fmt.Peso(minDeposit)}, the part already refunded or used for unpaid charges."
                : null,
            conflictText: r =>
            {
                using var check = AppDb.Create();
                return StayEditService.DescribeConflicts(check, stay, r.BedId, r.MoveIn, r.MoveOut);
            });
        if (result == null) return false;

        // A short review of what changes, like Edit charge. Back leaves the stay as it was.
        var changes = ConfirmWording.StayChanges(
            StayEditService.BedName(db, stay.BedId), StayEditService.BedName(db, result.BedId),
            stay.MoveInDate, result.MoveIn,
            stay.MoveOutDate, result.MoveOut,
            stay.AgreedRent, result.Rent,
            stay.Deposit, result.Deposit);
        if (changes.Count == 0) return false;
        if (!ConfirmActionDialog.Ask(owner, "Edit stay", ConfirmWording.EditStay(tenantName, changes), "Save changes"))
            return false;

        var report = StayImpact.Analyze(db, stay, result);
        if (report.BlockedText() is string blocked)
        {
            Say.Info(blocked, owner);
            return false;
        }
        if (report.HasBillingImpact && !ImpactDialog.Confirm(owner, tenantName, report.ToText(), "Save the stay"))
            return false;

        List<string> billingDone;
        try
        {
            var beforeRange = new StayRange(stay.Id, stay.MoveInDate, stay.MoveOutDate);
            StayEditService.Apply(db, stay, result);
            billingDone = RentRecalculation.Apply(db, report.RentPlan, stay, result.Reason);
            billingDone.AddRange(RentRestore.VoidedMonthNotes(db, stay, beforeRange));
            foreach (var billPlan in report.UtilityPlans)
                billingDone.AddRange(UtilityRecalculation.Apply(db, billPlan, result.Reason));
            db.SaveChanges();   // the stay, its billing corrections and the audit entries are saved together
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            Say.Info("The stay could not be saved because the data changed at the same moment. " +
                 "Nothing was saved. Please try again.");
            return false;
        }

        afterSave?.Invoke();

        if (billingDone.Count > 0)
            Say.Info("The stay was saved. Billing changes and notes:\n\n" + string.Join("\n\n", billingDone));
        return true;
    }

    // ---------- Cancel this stay ----------

    // For a stay entered by mistake: a duplicate, the wrong tenant, the wrong bed. Owners only. Stays are never
    // deleted. The stay and all its records are kept, but it is marked cancelled so that it no longer holds a bed,
    // causes no clash and is not billed. Only possible when nothing active is left on it: every charge voided and no deposit.
    public static bool CancelStay(Window? owner, int stayId, Action? afterSave = null)
    {
        if (!Session.IsOwner) return false;

        string tenantName, summary;
        using (var look = AppDb.Create())
        {
            var found = look.Occupancies.AsNoTracking().FirstOrDefault(o => o.Id == stayId);
            if (found == null) { afterSave?.Invoke(); return false; }

            var blocked = StayCancelRules.BlockedReason(HasActiveCharges(look, stayId), found.Deposit);
            if (blocked != null) { Say.Info(blocked); return false; }

            tenantName = look.Tenants.Find(found.TenantId)?.FullName ?? "";
            summary = StayEditService.Summary(look, found);
        }

        var answers = FormDialog.Ask(owner, "Cancel this stay", "Continue",
            new[] { ("Reason for cancelling this stay", "") },
            vals => StayCancelRules.ReasonError(vals[0]),
            note: StayCancelRules.FormNote(tenantName, summary));
        if (answers == null) return false;
        var reason = answers[0].Trim();

        if (!ConfirmPasswordDialog.Ask(owner, Session.Administrator, StayCancelRules.PasswordNote(tenantName)))
            return false;

        try
        {
            using var db = AppDb.Create();
            using var transaction = db.Database.BeginTransaction();

            var stay = db.Occupancies.FirstOrDefault(o => o.Id == stayId);
            if (stay == null) { transaction.Rollback(); afterSave?.Invoke(); return false; }

            // Look again at the last moment, in case something changed while the windows were open.
            var blocked = StayCancelRules.BlockedReason(HasActiveCharges(db, stayId), stay.Deposit);
            if (blocked != null) { transaction.Rollback(); Say.Info(blocked); return false; }

            AuditService.Record(db, "Stay", stay.Id, stay.TenantId, "Cancelled",
                                StayEditService.Summary(db, stay), null, reason);
            stay.IsCancelled = true;
            stay.CancelReason = reason;
            stay.CancelledOn = DateOnly.FromDateTime(DateTime.Today);
            db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        {
            Say.Info("The stay could not be cancelled because the data changed at the same moment. Nothing was changed.");
            return false;
        }

        afterSave?.Invoke();
        return true;
    }

    // Charges that are not voided (voided ones are filtered out of this query on purpose).
    private static bool HasActiveCharges(AppDbContext db, int stayId) =>
        db.Charges.Any(c => c.OccupancyId == stayId);
}
