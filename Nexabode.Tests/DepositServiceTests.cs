using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

public class DepositServiceTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);

    // A tenant holding a deposit, with two unpaid charges: 300 due in January and 400 due in February.
    private static int TenantWithDepositAndTwoCharges(TestDb test, decimal deposit)
    {
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, deposit: deposit);
        Seed.AddCharge(db, stay, 300m, new DateOnly(2026, 1, 5), "2026-01");
        Seed.AddCharge(db, stay, 400m, new DateOnly(2026, 2, 5), "2026-02");
        return tenant.Id;
    }

    [Fact]
    public void Apply_PaysTheOldestChargeFirst()
    {
        using var test = new TestDb();
        var tenantId = TenantWithDepositAndTwoCharges(test, deposit: 1000m);

        using (var db = test.Create())
            Assert.Null(DepositService.Apply(db, tenantId, 500m, Today, null));

        using (var db = test.Create())
        {
            var charges = db.Charges.Include(c => c.Allocations).OrderBy(c => c.DueDate).ToList();
            Assert.Equal(300m, charges[0].Allocations.Sum(a => a.AmountApplied));   // the January charge is cleared first
            Assert.Equal(200m, charges[1].Allocations.Sum(a => a.AmountApplied));   // the rest goes to February
            Assert.Equal(500m, DepositService.Summary(db, tenantId).Held);
        }
    }

    [Fact]
    public void Apply_RefusesMoreThanTheDepositStillHeld()
    {
        using var test = new TestDb();
        var tenantId = TenantWithDepositAndTwoCharges(test, deposit: 100m);

        using var db = test.Create();
        var error = DepositService.Apply(db, tenantId, 200m, Today, null);

        Assert.NotNull(error);
        Assert.Contains("deposit still held", error);
        Assert.Equal(0, db.Payments.Count());
    }

    [Fact]
    public void Apply_RefusesMoreThanTheTenantOwes()
    {
        using var test = new TestDb();
        var tenantId = TenantWithDepositAndTwoCharges(test, deposit: 5000m);   // owes only 700 in total

        using var db = test.Create();
        var error = DepositService.Apply(db, tenantId, 800m, Today, null);

        Assert.NotNull(error);
        Assert.Equal(0, db.Payments.Count());
    }

    [Fact]
    public void Refund_ReducesTheDepositHeld()
    {
        using var test = new TestDb();
        var tenantId = TenantWithDepositAndTwoCharges(test, deposit: 1000m);

        using (var db = test.Create())
            Assert.Null(DepositService.Refund(db, tenantId, 400m, Today, null));

        using (var db = test.Create())
            Assert.Equal(600m, DepositService.Summary(db, tenantId).Held);
    }

    [Fact]
    public void Refund_RefusesMoreThanTheDepositStillHeld()
    {
        using var test = new TestDb();
        var tenantId = TenantWithDepositAndTwoCharges(test, deposit: 1000m);

        using var db = test.Create();
        Assert.NotNull(DepositService.Refund(db, tenantId, 1500m, Today, null));
        Assert.Equal(1000m, DepositService.Summary(db, tenantId).Held);
    }

    [Fact]
    public void VoidingAPaymentMadeFromTheDeposit_GivesTheMoneyBack()
    {
        using var test = new TestDb();
        var tenantId = TenantWithDepositAndTwoCharges(test, deposit: 1000m);

        using (var db = test.Create())
            Assert.Null(DepositService.Apply(db, tenantId, 300m, Today, null));

        using (var db = test.Create())
        {
            Assert.Equal(700m, DepositService.Summary(db, tenantId).Held);

            var payment = db.Payments.Single();
            payment.IsVoided = true;
            db.SaveChanges();
        }

        using (var db = test.Create())
            Assert.Equal(1000m, DepositService.Summary(db, tenantId).Held);
    }

    // ---------- Edit deposit and the rent control deposit limit (RA 9653, Section 7) ----------
    // rent 5,000, two months allowed, coverage limit 10,000: the deposit may be up to 10,000.

    [Fact]
    public void EditDeposit_AboveTheLimit_IsFlagged_AgainstTheRentOfTheStayThatChanges()
    {
        using var test = new TestDb();
        int tenantId;
        using (var db = test.Create())
            tenantId = Seed.TenantWithStay(db, deposit: 5000m, rent: 5000m).Tenant.Id;

        using var check = test.Create();
        var over = DepositService.StaysOverDepositLimit(check, tenantId, 12000m, true, 2, 10000m);

        var flagged = Assert.Single(over);
        Assert.Equal(12000m, flagged.NewDeposit);
        Assert.Equal(5000m, flagged.Stay.AgreedRent);
    }

    [Theory]
    [InlineData(10000, true, 10000)]    // exactly the limit: no warning
    [InlineData(15000, false, 10000)]   // warnings off in Settings
    [InlineData(15000, true, 4000)]     // the unit is above the coverage limit, so it is not covered
    public void EditDeposit_WithinTheLimit_OrNotCovered_IsNotFlagged(int newHeld, bool warningsOn, int coverageLimit)
    {
        using var test = new TestDb();
        int tenantId;
        using (var db = test.Create())
            tenantId = Seed.TenantWithStay(db, deposit: 5000m, rent: 5000m).Tenant.Id;

        using var check = test.Create();

        Assert.Empty(DepositService.StaysOverDepositLimit(check, tenantId, newHeld, warningsOn, 2, coverageLimit));
    }

    [Fact]
    public void EditDeposit_MoreDeposit_IsCheckedOnTheNewestStayOnly()
    {
        using var test = new TestDb();
        int tenantId;
        using (var db = test.Create())
        {
            var (tenant, _) = Seed.TenantWithStay(db, deposit: 1000m, rent: 5000m, moveIn: new DateOnly(2026, 1, 1));
            tenantId = tenant.Id;
            var older = db.Occupancies.Single(o => o.TenantId == tenantId);
            var bed = new Bed { Room = new Room { RoomName = "Room 9" }, BedLabel = "Bed 1", MonthlyRate = 2000m };
            db.Occupancies.Add(new Occupancy { TenantId = tenantId, Bed = bed, MoveInDate = new DateOnly(2026, 6, 1), AgreedRent = 2000m, Deposit = 1000m });
            older.MoveOutDate = new DateOnly(2026, 5, 31);
            db.SaveChanges();
        }

        using var check = test.Create();
        // held is 2,000; raising it to 5,000 adds 3,000 to the newest stay (rent 2,000 -> limit 4,000): 4,000 is fine, 4,001 is not
        Assert.Empty(DepositService.StaysOverDepositLimit(check, tenantId, 5000m, true, 2, 10000m));
        var over = Assert.Single(DepositService.StaysOverDepositLimit(check, tenantId, 5001m, true, 2, 10000m));
        Assert.Equal(2000m, over.Stay.AgreedRent);
        Assert.Equal(4001m, over.NewDeposit);
    }

    [Fact]
    public void SetHeldDeposit_StillSavesTheDeposit_AndKeepsTheReasonInTheHistory()
    {
        using var test = new TestDb();
        int tenantId;
        using (var db = test.Create())
            tenantId = Seed.TenantWithStay(db, deposit: 5000m, rent: 5000m).Tenant.Id;

        using (var db = test.Create())
            Assert.Null(DepositService.SetHeldDeposit(db, tenantId, 12000m, "Typed wrong. " + RentControlRules.DepositNote(12000m, 5000m, 2)));

        using (var db = test.Create())
        {
            Assert.Equal(12000m, DepositService.Summary(db, tenantId).Held);
            Assert.Contains(db.AuditLog.ToList(), a => a.Reason.Contains("Deposit warning acknowledged"));
        }
    }
}
