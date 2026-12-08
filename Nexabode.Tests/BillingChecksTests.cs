using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;
using Xunit;

// "Check billing records" in Settings: it only reads, and reports what the database rules cannot refuse.
public class BillingChecksTests
{
    private static readonly DateOnly Due = new(2026, 12, 15);

    private static UtilityBill AddBill(AppDbContext db, string type, string month, decimal total, int? roomId = null,
                                       DateOnly? start = null, DateOnly? end = null, bool voided = false)
    {
        var bill = new UtilityBill
        {
            UtilityType = type, BillingMonth = month, TotalAmount = total, RoomId = roomId,
            PeriodStart = start, PeriodEnd = end, IsVoided = voided
        };
        db.UtilityBills.Add(bill);
        db.SaveChanges();
        return bill;
    }

    private static Charge AddShare(AppDbContext db, Occupancy stay, UtilityBill bill, decimal amount)
    {
        var share = new Charge
        {
            OccupancyId = stay.Id, BillingMonth = bill.BillingMonth, ChargeType = ChargeType.Utility,
            Description = bill.UtilityType + " share", Amount = amount, DueDate = Due, UtilityBillId = bill.Id
        };
        db.Charges.Add(share);
        db.SaveChanges();
        return share;
    }

    private static Payment AddPayment(AppDbContext db, Tenant tenant, decimal amount, Charge charge, decimal applied)
    {
        var payment = new Payment { TenantId = tenant.Id, PaymentDate = new DateOnly(2026, 12, 1), Amount = amount };
        db.Payments.Add(payment);
        db.SaveChanges();
        db.PaymentAllocations.Add(new PaymentAllocation { PaymentId = payment.Id, ChargeId = charge.Id, AmountApplied = applied });
        db.SaveChanges();
        return payment;
    }

    [Fact]
    public void CleanRecords_HaveNoProblems()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db);
        var rent = Seed.AddCharge(db, stay, 1000m, Due, "2026-12");
        AddPayment(db, tenant, 1000m, rent, 1000m);
        var bill = AddBill(db, "Electricity", "2026-12", 1000m);
        AddShare(db, stay, bill, 1000m);

        Assert.Empty(BillingChecks.Scan(db));
    }

    [Fact]
    public void AWholeHouseBillAndARoomBill_ForTheSameDays_AreReported_WithTheTenantChargedTwice()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Maria");
        var whole = AddBill(db, "Electricity", "2026-12", 1000m);
        var room = AddBill(db, "Electricity", "2026-12", 400m, roomId: stay.Bed.RoomId);
        AddShare(db, stay, whole, 1000m);
        AddShare(db, stay, room, 400m);

        var problem = Assert.Single(BillingChecks.Scan(db).Where(p => p.Contains("bills overlap")));
        Assert.Contains("Maria has a share of both", problem);
    }

    [Fact]
    public void TwoBillsThatOverlapWithNobodyChargedTwice_AreStillReported_WithoutTheTenantLine()
    {
        using var test = new TestDb();
        using var db = test.Create();
        Seed.TenantWithStay(db);
        AddBill(db, "Water", "2026-12", 300m);
        AddBill(db, "Water", "2026-11", 300m, start: new DateOnly(2026, 11, 20), end: new DateOnly(2026, 12, 5));

        var problem = Assert.Single(BillingChecks.Scan(db));
        Assert.Contains("Water bills overlap", problem);
        Assert.DoesNotContain("share of both", problem);
    }

    [Theory]
    [InlineData("Water", false, false)]      // a different utility never clashes
    [InlineData("Electricity", false, true)] // the same utility, different months: no overlap
    [InlineData("Electricity", true, false)] // the same utility and month, but one bill is voided
    public void BillsThatDoNotClash_AreNotReported(string secondType, bool secondVoided, bool otherMonth)
    {
        using var test = new TestDb();
        using var db = test.Create();
        Seed.TenantWithStay(db);
        AddBill(db, "Electricity", "2026-12", 500m);
        AddBill(db, secondType, otherMonth ? "2026-11" : "2026-12", 500m, voided: secondVoided);

        Assert.Empty(BillingChecks.Scan(db));
    }

    [Fact]
    public void ABillWhoseEndIsBeforeItsStart_IsReported()
    {
        using var test = new TestDb();
        using var db = test.Create();
        AddBill(db, "Water", "2026-12", 300m, start: new DateOnly(2026, 12, 20), end: new DateOnly(2026, 12, 5));

        var problem = Assert.Single(BillingChecks.Scan(db));
        Assert.Contains("can't be read", problem);
    }

    [Fact]
    public void ASplitThatDoesNotAddUpToTheBill_IsReported()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, first) = Seed.TenantWithStay(db, "Maria");
        var (_, second) = Seed.TenantWithStay(db, "Ben");
        var bill = AddBill(db, "Electricity", "2026-12", 1000m);
        AddShare(db, first, bill, 400m);
        AddShare(db, second, bill, 400m);

        var problem = Assert.Single(BillingChecks.Scan(db));
        Assert.Contains("₱800.00", problem);
        Assert.Contains("₱1,000.00", problem);
    }

    [Fact]
    public void ABillThatWasNeverSplit_IsNotReported()
    {
        using var test = new TestDb();
        using var db = test.Create();
        AddBill(db, "Electricity", "2026-12", 1000m);

        Assert.Empty(BillingChecks.Scan(db));
    }

    [Fact]
    public void AChargeWithMoreAppliedThanItsAmount_IsReported()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Maria");
        var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-12");
        AddPayment(db, tenant, 600m, rent, 600m);

        var problem = Assert.Single(BillingChecks.Scan(db));
        Assert.Contains("Maria", problem);
        Assert.Contains("₱500.00", problem);
        Assert.Contains("₱600.00", problem);
    }

    [Fact]
    public void APaymentWithMoreAppliedThanItsAmount_IsReported()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Maria");
        var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-12");
        AddPayment(db, tenant, 300m, rent, 400m);

        var problem = Assert.Single(BillingChecks.Scan(db));
        Assert.Contains("payment", problem);
        Assert.Contains("₱300.00", problem);
        Assert.Contains("₱400.00", problem);
    }

    [Fact]
    public void TheCheck_ChangesNothing()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db);
        var rent = Seed.AddCharge(db, stay, 500m, Due, "2026-12");
        AddPayment(db, tenant, 600m, rent, 600m);
        var charges = db.Charges.Count();
        var allocations = db.PaymentAllocations.Count();

        BillingChecks.Scan(db);

        Assert.Equal(charges, db.Charges.Count());
        Assert.Equal(allocations, db.PaymentAllocations.Count());
        Assert.Equal(500m, db.Charges.Single().Amount);
    }
}
