using Nexabode.Models;
using Nexabode.Services;

// The month progress checklist on the Dashboard: each step ticks itself from the records.
public class MonthProgressTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);
    private const string Month = "2026-11";

    [Fact]
    public void Rent_IsOpenUntilGenerated_ThenDone()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Ana");

        var before = MonthProgress.Build(db, Today).Single(s => s.Title == "Rent generated");
        Assert.False(before.Done);
        Assert.Equal(NoticeTarget.RentBilling, before.Target);

        Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);

        var after = MonthProgress.Build(db, Today).Single(s => s.Title == "Rent generated");
        Assert.True(after.Done);
    }

    [Fact]
    public void Collection_IsDoneOnlyWhenEveryChargeOfTheMonthIsPaid()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Ben");
        var charge = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 20), Month);

        Assert.False(MonthProgress.Build(db, Today).Single(s => s.Title == "Charges collected").Done);

        var payment = new Payment { TenantId = stay.TenantId, PaymentDate = Today, Amount = 1000 };
        db.Payments.Add(payment);
        db.SaveChanges();
        db.PaymentAllocations.Add(new PaymentAllocation { PaymentId = payment.Id, ChargeId = charge.Id, AmountApplied = 1000 });
        db.SaveChanges();

        Assert.True(MonthProgress.Build(db, Today).Single(s => s.Title == "Charges collected").Done);
    }

    [Fact]
    public void Overdue_StepFollowsTheDueDate()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Cleo");
        Seed.AddCharge(db, stay, 500, new DateOnly(2026, 11, 5), Month);   // due before today, unpaid

        var step = MonthProgress.Build(db, Today).Single(s => s.Title == "Nothing overdue");
        Assert.False(step.Done);
        Assert.Contains("1 overdue charge", step.Detail);
    }

    [Fact]
    public void Count_IgnoresOptionalSteps()
    {
        var steps = new List<ProgressStep>
        {
            new("A", "", true, NoticeTarget.None, ""),
            new("B", "", false, NoticeTarget.None, ""),
            new("C", "", false, NoticeTarget.None, "", Optional: true),
        };

        Assert.Equal((1, 2), MonthProgress.Count(steps));
    }

    [Fact]
    public void UtilityBillsAdded_IsOptional_AndSplitStepAppearsOnlyWithABill()
    {
        using var test = new TestDb();
        using var db = test.Create();
        Seed.TenantWithStay(db, "Dan");

        var none = MonthProgress.Build(db, Today);
        Assert.True(none.Single(s => s.Title == "Utility bills added").Optional);
        Assert.DoesNotContain(none, s => s.Title == "Utility bills split");

        db.UtilityBills.Add(new UtilityBill { UtilityType = "Water", BillingMonth = Month, TotalAmount = 300 });
        db.SaveChanges();

        var withBill = MonthProgress.Build(db, Today);
        Assert.False(withBill.Single(s => s.Title == "Utility bills split").Done);   // not split yet
    }
}
