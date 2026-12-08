using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;
using Xunit;

// A month's rent is the rent charge plus the adjustment charges added to it. The Rent Billing page must show that
// total, not just the original charge.
public class RentTotalsTests
{
    private static readonly DateOnly Due = new(2026, 11, 5);

    // ---------- The arithmetic (no database) ----------

    [Fact]
    public void NoAdjustments_IsJustTheRentCharge()
    {
        var total = new RentTotal(new RentPiece(Due, 500m, 500m), Array.Empty<RentPiece>());

        Assert.False(total.HasAdjustments);
        Assert.Equal(500m, total.Amount);
        Assert.Equal(500m, total.Paid);
        Assert.Equal(0m, total.Balance);
        Assert.Equal("", total.Note);
        Assert.Equal(Due, total.StatusDueDate);
    }

    [Fact]
    public void PaidRent_WithAnUnpaidAdjustment_ShowsTheTotalAndWhatIsStillOwed()
    {
        var adjustmentDue = new DateOnly(2026, 11, 13);
        var total = new RentTotal(new RentPiece(Due, 500m, 500m), new[] { new RentPiece(adjustmentDue, 100m, 0m) });

        Assert.True(total.HasAdjustments);
        Assert.Equal(600m, total.Amount);
        Assert.Equal(500m, total.Paid);
        Assert.Equal(100m, total.Balance);
        Assert.Equal(100m, total.AdjustmentTotal);
        Assert.Equal("includes 1 adjustment (₱100.00)", total.Note);
        Assert.Equal(adjustmentDue, total.StatusDueDate);   // judged by what is still owed, not the old paid rent
    }

    [Fact]
    public void Overdue_IsJudgedPartByPart()
    {
        var adjustmentDue = new DateOnly(2026, 11, 13);
        var total = new RentTotal(new RentPiece(Due, 500m, 500m), new[] { new RentPiece(adjustmentDue, 100m, 0m) });

        // The rent was due on Nov 5 but is paid. The adjustment is due on Nov 13 and is not late until after that.
        Assert.Equal(0m, total.OverdueBalance(new DateOnly(2026, 11, 13)));
        Assert.Equal(100m, total.OverdueBalance(new DateOnly(2026, 11, 14)));
    }

    [Fact]
    public void UnpaidRentPastDue_StaysOverdue_EvenWithALaterAdjustment()
    {
        var total = new RentTotal(new RentPiece(Due, 500m, 100m),
                                  new[] { new RentPiece(new DateOnly(2026, 11, 20), 50m, 0m) });

        Assert.Equal(Due, total.StatusDueDate);   // the oldest unpaid part decides
        Assert.Equal(400m, total.OverdueBalance(new DateOnly(2026, 11, 13)));   // only the rent part is late
        Assert.Equal(450m, total.Balance);
    }

    [Fact]
    public void SeveralAdjustments_AreCountedAndAdded()
    {
        var total = new RentTotal(new RentPiece(Due, 500m, 500m), new[]
        {
            new RentPiece(Due, 100m, 100m),
            new RentPiece(Due, 50m, 0m)
        });

        Assert.Equal(650m, total.Amount);
        Assert.Equal(600m, total.Paid);
        Assert.Equal("includes 2 adjustments (₱150.00)", total.Note);
    }

    // ---------- Against the database ----------

    private static Charge Adjustment(AppDbContext db, Occupancy stay, Charge rent, decimal amount, DateOnly due,
                                     bool voided = false)
    {
        var adjustment = new Charge
        {
            OccupancyId = stay.Id, BillingMonth = rent.BillingMonth, ChargeType = ChargeType.Other,
            Description = "Rent adjustment - November 2026 (rent changed)", Amount = amount, DueDate = due,
            AdjustsChargeId = rent.Id, IsVoided = voided
        };
        db.Charges.Add(adjustment);
        db.SaveChanges();
        return adjustment;
    }

    private static void Pay(AppDbContext db, int tenantId, decimal amount, int chargeId)
    {
        db.Payments.Add(new Payment
        {
            TenantId = tenantId, PaymentDate = new DateOnly(2026, 11, 10), Amount = amount, Method = "Cash",
            Allocations = { new PaymentAllocation { ChargeId = chargeId, AmountApplied = amount } }
        });
        db.SaveChanges();
    }

    private static RentTotal Load(AppDbContext db, int rentId)
    {
        var rent = db.Charges.IgnoreQueryFilters().Include(c => c.Allocations).Single(c => c.Id == rentId);
        return RentTotals.Of(rent, RentTotals.AdjustmentsFor(db, new[] { rentId }).GetValueOrDefault(rentId));
    }

    [Fact]
    public void AdjustmentsFor_LeavesOutVoidedAdjustments_AndOtherChargesOfTheMonth()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, rent: 500m);
        var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-11");
        Pay(db, tenant.Id, 500m, rent.Id);
        var live = Adjustment(db, stay, rent, 100m, new DateOnly(2026, 11, 13));
        Adjustment(db, stay, rent, 70m, new DateOnly(2026, 11, 13), voided: true);
        db.Charges.Add(new Charge   // an ordinary extra charge in the same month is not an adjustment of the rent
        {
            OccupancyId = stay.Id, BillingMonth = "2026-11", ChargeType = ChargeType.Other,
            Description = "Key replacement", Amount = 250m, DueDate = Due
        });
        db.SaveChanges();

        var total = Load(db, rent.Id);

        var only = Assert.Single(total.Adjustments);
        Assert.Equal(live.Amount, only.Amount);
        Assert.Equal(600m, total.Amount);
        Assert.Equal(500m, total.Paid);
    }

    [Fact]
    public void PaymentsOnTheAdjustment_CountAsPaid()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, rent: 500m);
        var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-11");
        Pay(db, tenant.Id, 500m, rent.Id);
        var adjustment = Adjustment(db, stay, rent, 100m, new DateOnly(2026, 11, 13));
        Pay(db, tenant.Id, 100m, adjustment.Id);

        var total = Load(db, rent.Id);

        Assert.Equal(600m, total.Amount);
        Assert.Equal(600m, total.Paid);
        Assert.Equal(0m, total.Balance);
    }

    [Fact]
    public void RaisingThePaidRent_ThroughTheStayEdit_ShowsTheNewTotalOnTheRentPage()
    {
        // The reported case: a paid rent of 5 and the bed changes to one that costs 6.
        using var t = new TestDb();   // frozen on 2026-11-13
        using var db = t.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, rent: 5m, moveIn: new DateOnly(2026, 1, 1));
        var rent = Seed.AddCharge(db, stay, 5m, Due, "2026-11");
        Pay(db, tenant.Id, 5m, rent.Id);

        var edit = StayEditService.Snapshot(stay);
        edit.Rent = 6m;
        edit.Reason = "Moved to a bed that costs more";
        var plan = RentRecalculation.Plan(db, stay, edit, fullRentForPartialMonths: true);
        StayEditService.Apply(db, stay, edit);
        RentRecalculation.Apply(db, plan, stay, edit.Reason);
        db.SaveChanges();

        // The paid charge is untouched; the rent page now adds the adjustment to it.
        Assert.Equal(5m, db.Charges.Single(c => c.Id == rent.Id).Amount);
        var total = Load(db, rent.Id);
        Assert.Equal(6m, total.Amount);
        Assert.Equal(5m, total.Paid);
        Assert.Equal(1m, total.Balance);
        Assert.Equal(5m, total.Rent.Amount);
        Assert.Equal(0m, total.OverdueBalance(new DateOnly(2026, 11, 13)));
    }

    [Fact]
    public void ASecondRentChange_StacksAnotherAdjustment_AndTheTotalFollows()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, rent: 5m, moveIn: new DateOnly(2026, 1, 1));
        var rent = Seed.AddCharge(db, stay, 5m, Due, "2026-11");
        Pay(db, tenant.Id, 5m, rent.Id);

        foreach (var newRent in new[] { 6m, 8m })
        {
            var edit = StayEditService.Snapshot(stay);
            edit.Rent = newRent;
            edit.Reason = "Rent changed";
            var plan = RentRecalculation.Plan(db, stay, edit, fullRentForPartialMonths: true);
            StayEditService.Apply(db, stay, edit);
            RentRecalculation.Apply(db, plan, stay, edit.Reason);
            db.SaveChanges();
        }

        var total = Load(db, rent.Id);
        Assert.Equal(2, total.Adjustments.Count);
        Assert.Equal(8m, total.Amount);
        Assert.Equal(3m, total.Balance);
    }

    // ---------- Voiding rent that has adjustments ----------

    [Fact]
    public void RentWithAdjustments_CannotBeVoidedOnItsOwn_UntilTheAdjustmentsAreVoided()
    {
        using var t = new TestDb();
        int rentId, adjustmentId;
        using (var db = t.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db, rent: 500m);
            var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-11");   // unpaid, so only the adjustment blocks it
            rentId = rent.Id;
            adjustmentId = Adjustment(db, stay, rent, 100m, Due).Id;
        }

        using (var db = t.Create())
        {
            var problem = ChargeActions.Void(db, rentId, "Free month");
            Assert.NotNull(problem);
            Assert.Contains("adjustment", problem);
            Assert.False(db.Charges.IgnoreQueryFilters().Single(c => c.Id == rentId).IsVoided);
        }

        using (var db = t.Create())
        {
            Assert.Null(ChargeActions.Void(db, adjustmentId, "Rent was not changed after all"));
            db.SaveChanges();
        }

        using (var db = t.Create())
        {
            Assert.Null(ChargeActions.Void(db, rentId, "Free month"));
            db.SaveChanges();
            Assert.True(db.Charges.IgnoreQueryFilters().Single(c => c.Id == rentId).IsVoided);
        }
    }

    [Fact]
    public void RentWithoutAdjustments_StillVoidsAsBefore()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (_, stay) = Seed.TenantWithStay(db, rent: 500m);
        var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-11");

        Assert.Null(ChargeActions.Void(db, rent.Id, "Free month"));
    }

    [Fact]
    public void VoidRule_MentionsAdjustments_ButPaymentsAndVoidedComeFirst()
    {
        Assert.Contains("adjustment", RecordActionRules.ChargeVoidBlocked(false, false, true));
        Assert.Contains("payments", RecordActionRules.ChargeVoidBlocked(false, true, true));
        Assert.Contains("already voided", RecordActionRules.ChargeVoidBlocked(true, false, true));
        Assert.Null(RecordActionRules.ChargeVoidBlocked(false, false, false));
    }
}
