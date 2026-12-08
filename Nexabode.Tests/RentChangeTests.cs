using Nexabode.Models;
using Nexabode.Services;
using Xunit;

public class RentChangeTests
{
    // The test clock is frozen on 2026-11-13, so November is "this month".
    private static readonly DateOnly Due = new(2026, 11, 5);

    [Fact]
    public void NewRent_UpdatesTheGeneratedChargeOfThisMonth_ButNotEarlierMonths()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (_, stay) = Seed.TenantWithStay(db, rent: 1000, moveIn: new DateOnly(2026, 1, 1));
        var october = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 10, 5), "2026-10");
        var november = Seed.AddCharge(db, stay, 1000, Due, "2026-11");

        var edit = StayEditService.Snapshot(stay);
        edit.Rent = 1500;

        var plan = RentRecalculation.Plan(db, stay, edit, fullRentForPartialMonths: true);

        var item = Assert.Single(plan);   // only November
        Assert.Equal(november.Id, item.Charge.Id);
        Assert.Equal(RentAction.UpdateInPlace, item.Action);
        Assert.Equal(1500m, item.NewAmount);
        Assert.DoesNotContain(plan, p => p.Charge.Id == october.Id);
    }

    [Fact]
    public void SameRent_ChangesNothing()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (_, stay) = Seed.TenantWithStay(db, rent: 1000, moveIn: new DateOnly(2026, 1, 1));
        Seed.AddCharge(db, stay, 1000, Due, "2026-11");

        var plan = RentRecalculation.Plan(db, stay, StayEditService.Snapshot(stay), fullRentForPartialMonths: true);

        Assert.Empty(plan);
    }

    [Fact]
    public void Apply_ChangesTheChargeAmount()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (_, stay) = Seed.TenantWithStay(db, rent: 1000, moveIn: new DateOnly(2026, 1, 1));
        var november = Seed.AddCharge(db, stay, 1000, Due, "2026-11");

        var edit = StayEditService.Snapshot(stay);
        edit.Rent = 800;
        edit.Reason = "Rent lowered";

        var plan = RentRecalculation.Plan(db, stay, edit, fullRentForPartialMonths: true);
        StayEditService.Apply(db, stay, edit);
        RentRecalculation.Apply(db, plan, stay, edit.Reason);
        db.SaveChanges();

        Assert.Equal(800m, db.Charges.Find(november.Id)!.Amount);
    }
}
