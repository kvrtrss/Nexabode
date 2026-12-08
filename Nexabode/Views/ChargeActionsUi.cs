using System.Globalization;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

namespace Nexabode.Views;

// The windows for Void charge and Restore charge (a charge is never deleted). Rent Billing and Billing Charges both use them, so a
// charge is handled the same way wherever it is selected. Each returns true when the list should be reloaded.
public static class ChargeActionsUi
{
    private static bool IsSaveConflict(Exception ex) => ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException;

    private const string Conflict = "The change could not be saved because the data changed at the same moment. Nothing was changed. Please try again.";

    // ---------- Void ----------

    public static bool Void(Window? owner, int chargeId)
    {
        string description, tenant;
        decimal amount;
        bool isRent, isUtility;
        using (var look = AppDb.Create())
        {
            var charge = ChargeActions.Load(look, chargeId);
            if (charge == null) { Say.Info("That charge could not be found."); return true; }

            var blocked = RecordActionRules.ChargeVoidBlocked(charge.IsVoided, charge.Allocations.Count > 0,
                                                              ChargeActions.HasActiveAdjustments(look, charge));
            if (blocked != null) { Say.Info(blocked); return false; }

            description = charge.Description ?? charge.ChargeType.ToString();
            tenant = charge.Occupancy.Tenant.FullName;
            amount = charge.Amount;
            isRent = charge.ChargeType == ChargeType.Rent;
            isUtility = charge.ChargeType == ChargeType.Utility;
        }

        var v = FormDialog.Ask(owner, $"Void charge: {tenant}", "Void charge",
            new[] { ("Reason for voiding", "") },
            vals => RecordActionRules.ReasonError(vals[0], "voiding the charge"),
            RecordActionRules.ChargeVoidNote(description, amount, tenant, isRent, isUtility));
        if (v == null) return false;

        return Run(() =>
        {
            using var db = AppDb.Create();
            var problem = ChargeActions.Void(db, chargeId, v[0].Trim());
            if (problem == null) db.SaveChanges();   // the change and its history entry are saved together
            return problem;
        });
    }

    // ---------- Restore ----------

    public static bool Restore(Window? owner, int chargeId)
    {
        ChargeType type;
        using (var look = AppDb.Create())
        {
            var charge = ChargeActions.Load(look, chargeId);
            if (charge == null) { Say.Info("That charge could not be found."); return true; }
            type = charge.ChargeType;
        }

        return type == ChargeType.Rent ? RestoreRent(owner, chargeId) : RestoreOther(owner, chargeId);
    }

    private static bool RestoreOther(Window? owner, int chargeId)
    {
        string description, tenant;
        decimal amount;
        DateOnly due;
        using (var look = AppDb.Create())
        {
            var charge = ChargeActions.Load(look, chargeId)!;
            var isShare = charge.UtilityBillId != null;
            var another = isShare && look.Charges.Any(x => x.Id != charge.Id && x.UtilityBillId == charge.UtilityBillId
                                                           && x.OccupancyId == charge.OccupancyId);
            var blocked = RecordActionRules.ChargeRestoreBlocked(charge.IsVoided, isShare,
                                                                 charge.UtilityBill is { IsVoided: true }, another);
            if (blocked != null) { Say.Info(blocked); return false; }

            description = charge.Description ?? charge.ChargeType.ToString();
            tenant = charge.Occupancy.Tenant.FullName;
            amount = charge.Amount;
            due = charge.DueDate;
        }

        var v = FormDialog.Ask(owner, $"Restore charge: {tenant}", "Restore charge",
            new[] { ("Reason for restoring", "") },
            vals => RecordActionRules.ReasonError(vals[0], "restoring the charge"),
            RecordActionRules.ChargeRestoreNote(description, amount, tenant, due, due < DateOnly.FromDateTime(DateTime.Today)));
        if (v == null) return false;

        return Run(() =>
        {
            using var db = AppDb.Create();
            var problem = ChargeActions.Restore(db, chargeId, v[0].Trim());
            if (problem == null) db.SaveChanges();
            return problem;
        });
    }

    // Voiding rent is final on purpose (a free month, a charge made in error), so a voided rent charge is never created
    // again by itself. When it was the wrong call, or the stay changed afterwards, this restores it: the same charge
    // becomes active again, updated to what the stay would be billed now.
    private static bool RestoreRent(Window? owner, int chargeId)
    {
        var fullRent = AppSettings.Load().FullRentForPartialMonths;
        var today = DateOnly.FromDateTime(DateTime.Today);

        RentRestorePlan plan;
        using (var look = AppDb.Create())
        {
            var (found, problem) = RentRestore.Plan(look, chargeId, fullRent, today);
            if (found == null) { Say.Info(problem ?? "That rent charge could not be restored."); return false; }
            plan = found;
        }

        var answers = FormDialog.Ask(owner, $"Restore rent: {plan.Tenant}", "Restore charge",
            new[] { ("Reason for restoring", "") },
            vals => RentRestoreRules.ReasonError(vals[0]),
            RentRestoreRules.ConfirmNote(plan.Tenant, plan.Month.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                                         plan.OldAmount, plan.OldDescription, plan.NewAmount,
                                         plan.NewDescription, plan.NewDueDate));
        if (answers == null) return false;

        try
        {
            using var db = AppDb.Create();
            using var transaction = db.Database.BeginTransaction();

            // Work it out again at the last moment, in case something changed while the window was open.
            var (fresh, problem) = RentRestore.Plan(db, chargeId, fullRent, today);
            if (fresh == null)
            {
                transaction.Rollback();
                Say.Info(problem ?? "That rent charge could not be restored.");
                return true;
            }

            RentRestore.Apply(db, fresh, answers[0].Trim());
            db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception ex) when (IsSaveConflict(ex))
        {
            Say.Info(Conflict);
        }
        return true;
    }

    // Runs one save. A reason it could not be done is shown, and the list is reloaded either way.
    private static bool Run(Func<string?> action)
    {
        try
        {
            var problem = action();
            if (problem != null) Say.Info(problem);
        }
        catch (Exception ex) when (IsSaveConflict(ex))
        {
            Say.Info(Conflict);
        }
        return true;
    }
}
