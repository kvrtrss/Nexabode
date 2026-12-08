using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;

namespace Nexabode.Services;

// One part of a month's rent: the rent charge itself, or an adjustment charge added to it.
public sealed record RentPiece(DateOnly Due, decimal Amount, decimal Paid)
{
    public decimal Balance => Math.Max(0m, Amount - Paid);
}

// What a month's rent really adds up to: the rent charge plus the adjustment charges added to it (for example when the
// monthly rent was raised after the month's rent was already paid). The paid rent charge itself is never changed;
// the extra is its own adjustment charge (see RentRecalculation). Every place that shows "the rent of this month" must
// add the two together, or it shows less than the tenant really owes. Kept free of screens so it can be tested alone.
public sealed class RentTotal
{
    public RentTotal(RentPiece rent, IEnumerable<RentPiece> adjustments)
    {
        Rent = rent;
        Adjustments = adjustments.ToList();
    }

    public RentPiece Rent { get; }
    public IReadOnlyList<RentPiece> Adjustments { get; }

    public bool HasAdjustments => Adjustments.Count > 0;
    public decimal AdjustmentTotal => Adjustments.Sum(a => a.Amount);
    public decimal AdjustmentPaid => Adjustments.Sum(a => a.Paid);

    // The rent charge plus its adjustments.
    public decimal Amount => Rent.Amount + AdjustmentTotal;
    public decimal Paid => Rent.Paid + AdjustmentPaid;
    public decimal Balance => Amount - Paid;

    private IEnumerable<RentPiece> All => Adjustments.Prepend(Rent);

    // The date the status is judged against: the earliest due date among the parts that still have something owed,
    // so a paid month with a new unpaid adjustment is not called overdue because of the old rent's due date, and an
    // old unpaid part is not hidden by a newer one. When nothing is owed, the rent charge's own due date.
    public DateOnly StatusDueDate
    {
        get
        {
            var open = All.Where(p => p.Balance > 0).Select(p => p.Due).ToList();
            return open.Count > 0 ? open.Min() : Rent.Due;
        }
    }

    // How much of what is still owed is already past its due date.
    public decimal OverdueBalance(DateOnly today) => All.Where(p => p.Due < today).Sum(p => p.Balance);

    // The short note shown under the rent: "includes 1 adjustment (₱1.00)". Empty when there is none.
    public string Note =>
        !HasAdjustments ? "" : $"includes {Fmt.Count(Adjustments.Count, "adjustment")} ({Fmt.Peso(AdjustmentTotal)})";
}

public static class RentTotals
{
    // The adjustment charges added to the given rent charges, by the id of the rent charge they adjust.
    // Voided adjustments are left out: they no longer count. Reads only.
    public static Dictionary<int, List<Charge>> AdjustmentsFor(AppDbContext db, IEnumerable<int> rentChargeIds)
    {
        var ids = rentChargeIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<int, List<Charge>>();

        return db.Charges.IgnoreQueryFilters()
            .Include(c => c.Allocations)
            .Where(c => c.AdjustsChargeId != null && ids.Contains(c.AdjustsChargeId.Value) && !c.IsVoided)
            .ToList()
            .GroupBy(c => c.AdjustsChargeId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id).ToList());
    }

    // The rent charge (loaded with its Allocations) together with its adjustment charges (each with its Allocations).
    public static RentTotal Of(Charge rent, IEnumerable<Charge>? adjustments)
    {
        return new RentTotal(Piece(rent), (adjustments ?? Enumerable.Empty<Charge>()).Select(Piece));
    }

    private static RentPiece Piece(Charge c) =>
        new(c.DueDate, c.Amount, c.Allocations.Sum(a => a.AmountApplied));
}
