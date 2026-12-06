using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// One line of the month's progress checklist. A step is done when the thing it describes is true in the records,
// so nothing is ticked by hand: doing the action (generating rent, splitting a bill, recording a payment) ticks it.
public sealed record ProgressStep(
    string Title,
    string Detail,
    bool Done,
    NoticeTarget Target,
    string OpenLabel,
    bool Optional = false);   // shown, but not counted in "x of y done"

// Works out how far the current month is: rent generated, utility bills added and split, charges collected,
// nothing overdue, backup made. Nothing is stored; it is read from the records each time.
public static class MonthProgress
{
    public static List<ProgressStep> Build(AppDbContext db, DateOnly today)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var key = BillingHelpers.MonthKey(monthStart);
        var steps = new List<ProgressStep>();

        AddRent(db, monthStart, key, steps);
        AddUtilities(db, key, steps);
        AddCollection(db, today, key, steps);
        AddBackup(steps);

        return steps;
    }

    // "3 of 5 done" counts only the steps that are not optional.
    public static (int Done, int Total) Count(IEnumerable<ProgressStep> steps)
    {
        var counted = steps.Where(s => !s.Optional).ToList();
        return (counted.Count(s => s.Done), counted.Count);
    }

    private static void AddRent(AppDbContext db, DateOnly monthStart, string key, List<ProgressStep> steps)
    {
        // Voided rent charges count as billed, the same rule Rent Billing and the notifications use.
        var billed = db.Charges.IgnoreQueryFilters()
            .Where(c => c.ChargeType == ChargeType.Rent && c.BillingMonth == key)
            .Select(c => c.OccupancyId)
            .ToList()
            .ToHashSet();

        var stays = db.Occupancies.ToList()
            .Where(o => StayRules.DaysIn(new StayRange(o.Id, o.MoveInDate, o.MoveOutDate), monthStart) > 0)
            .ToList();

        var tenants = stays.Select(o => o.TenantId).Distinct().Count();
        if (tenants == 0) return;   // nobody stays this month, so there is no rent to generate

        var missing = stays.Where(o => !billed.Contains(o.Id)).Select(o => o.TenantId).Distinct().Count();
        steps.Add(new ProgressStep(
            "Rent generated",
            missing == 0 ? $"All {Fmt.Count(tenants, "tenant")} charged" : $"{tenants - missing} of {Fmt.Count(tenants, "tenant")} charged",
            missing == 0, NoticeTarget.RentBilling, "Open Rent Billing"));
    }

    private static void AddUtilities(AppDbContext db, string key, List<ProgressStep> steps)
    {
        var bills = db.UtilityBills.Include(b => b.Charges)
            .Where(b => b.BillingMonth == key && !b.IsVoided)
            .ToList();

        if (bills.Count == 0)
        {
            // Not every house has utility bills every month, so this is shown but does not hold the progress back.
            steps.Add(new ProgressStep("Utility bills added", "None entered yet", false,
                NoticeTarget.UtilityBills, "Open Utility Bills", Optional: true));
            return;
        }

        steps.Add(new ProgressStep("Utility bills added", Fmt.Count(bills.Count, "bill") + " entered", true,
            NoticeTarget.UtilityBills, "Open Utility Bills", Optional: true));

        var split = bills.Count(b => b.Charges.Count > 0);
        steps.Add(new ProgressStep("Utility bills split",
            split == bills.Count ? $"All {Fmt.Count(bills.Count, "bill")} split" : $"{split} of {Fmt.Count(bills.Count, "bill")} split",
            split == bills.Count, NoticeTarget.UtilityBills, "Open Utility Bills"));
    }

    private static void AddCollection(AppDbContext db, DateOnly today, string key, List<ProgressStep> steps)
    {
        var charges = db.Charges.Include(c => c.Allocations)
            .Where(c => !c.IsVoided)
            .ToList();

        var month = charges.Where(c => c.BillingMonth == key).ToList();
        if (month.Count > 0)
        {
            var total = month.Sum(c => c.Amount);
            var paid = month.Sum(c => Math.Min(c.Amount, c.Allocations.Sum(a => a.AmountApplied)));
            var settled = month.All(c => c.Amount - c.Allocations.Sum(a => a.AmountApplied) <= 0);
            steps.Add(new ProgressStep("Charges collected",
                settled ? $"All {Fmt.Peso(total)} collected" : $"{Fmt.Peso(paid)} of {Fmt.Peso(total)} collected",
                settled, NoticeTarget.BillingCharges, "Open Billing Charges"));
        }

        var overdue = charges.Count(c => c.DueDate < today && c.Amount - c.Allocations.Sum(a => a.AmountApplied) > 0);
        steps.Add(new ProgressStep("Nothing overdue",
            overdue == 0 ? "No overdue charges" : Fmt.Count(overdue, "overdue charge"),
            overdue == 0, NoticeTarget.BillingCharges, "Open Billing Charges"));
    }

    private static void AddBackup(List<ProgressStep> steps)
    {
        var days = BackupReminder.DaysSinceBackup();
        var done = !BackupReminder.IsDue;
        steps.Add(new ProgressStep("Backup up to date",
            days == null ? "No backup yet" : days == 0 ? "Backed up today" : $"Last backup {Fmt.Count(days.Value, "day")} ago",
            done, NoticeTarget.Settings, "Go to backup settings"));
    }
}
