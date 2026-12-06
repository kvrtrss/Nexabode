using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

// The tenant timeline and the charge flow: both are read from the records that already exist.
public class TenantTimelineTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);
    private const string Month = "2026-11";
    private static string NovemberRent => BillingHelpers.MonthLabel(Month) + " rent";

    private static Payment Pay(AppDbContext db, Tenant tenant, decimal amount, DateOnly date,
                               params (Charge Charge, decimal Applied)[] to)
    {
        var payment = new Payment { TenantId = tenant.Id, PaymentDate = date, Amount = amount, Method = "Cash" };
        foreach (var (charge, applied) in to)
            payment.Allocations.Add(new PaymentAllocation { ChargeId = charge.Id, AmountApplied = applied });
        db.Payments.Add(payment);
        db.SaveChanges();   // gives the payment its receipt number
        return payment;
    }

    // ---------- One tenant ----------

    [Fact]
    public void ARentCharge_ShowsItsPaymentsReceiptsAndWhenItWasSettled()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Ana");
        var charge = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);
        var first = Pay(db, tenant, 400, new DateOnly(2026, 11, 3), (charge, 400));
        var second = Pay(db, tenant, 600, new DateOnly(2026, 11, 10), (charge, 600));

        var item = TenantTimeline.ForTenant(db, tenant.Id, Today).Single(i => i.Title == NovemberRent);

        Assert.Equal("Paid", item.Status);
        Assert.Equal("₱1,000.00", item.Amount);
        Assert.Contains(item.Lines, l => l.Contains(first.ReceiptNo!));
        Assert.Contains(item.Lines, l => l.Contains(second.ReceiptNo!));
        Assert.Contains("Settled on Nov 10, 2026", item.Lines);
    }

    [Fact]
    public void AnUnpaidChargePastItsDueDate_IsOverdueAndShowsTheBalance()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Ben");
        var charge = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);
        Pay(db, tenant, 300, new DateOnly(2026, 11, 4), (charge, 300));

        var item = TenantTimeline.ForTenant(db, tenant.Id, Today).Single(i => i.Title == NovemberRent);

        Assert.Equal("Overdue", item.Status);
        Assert.Contains("Balance ₱700.00", item.Lines);
    }

    [Fact]
    public void APayment_ShowsWhereItsMoneyWent()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Cara");
        var october = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 10, 5), "2026-10");
        var november = Seed.AddCharge(db, stay, 500, new DateOnly(2026, 11, 5), Month);
        var payment = Pay(db, tenant, 1500, new DateOnly(2026, 11, 6), (october, 1000), (november, 500));

        var item = TenantTimeline.ForTenant(db, tenant.Id, Today).Single(i => i.Title == "Payment received");

        Assert.Equal("₱1,500.00", item.Amount);
        Assert.Contains(payment.ReceiptNo!, item.Subtitle);
        Assert.Contains(item.Lines, l => l.StartsWith("Applied to") && l.EndsWith("₱1,000.00"));
        Assert.Contains(item.Lines, l => l.StartsWith("Applied to") && l.EndsWith("₱500.00"));
    }

    [Fact]
    public void AVoidedPayment_StaysInTheTimelineAsVoided()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, _) = Seed.TenantWithStay(db, "Dan");
        var payment = Pay(db, tenant, 500, new DateOnly(2026, 11, 2));
        payment.IsVoided = true;
        payment.VoidReason = "Entered twice";
        payment.VoidedOn = new DateOnly(2026, 11, 3);
        db.SaveChanges();

        var item = TenantTimeline.ForTenant(db, tenant.Id, Today).Single(i => i.Title == "Payment received");

        Assert.Equal("Voided", item.Status);
        Assert.True(item.Muted);
        Assert.Contains(item.Lines, l => l.Contains("Entered twice"));
    }

    [Fact]
    public void AVoidedCharge_AndACancelledStay_AreKeptForTheRecords()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Eli");
        var charge = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);
        charge.IsVoided = true;
        charge.VoidReason = "Free month";
        charge.VoidedOn = new DateOnly(2026, 11, 1);
        var (_, mistake) = Seed.TenantWithStay(db, "Eli again");
        mistake.Tenant = tenant;
        mistake.TenantId = tenant.Id;
        mistake.IsCancelled = true;
        mistake.CancelReason = "Entered by mistake";
        db.SaveChanges();

        var items = TenantTimeline.ForTenant(db, tenant.Id, Today);

        var rent = items.Single(i => i.Title == NovemberRent);
        Assert.Equal("Voided", rent.Status);
        Assert.True(rent.Muted);
        Assert.Contains(rent.Lines, l => l.Contains("Free month"));
        Assert.Contains(items, i => i.Title.StartsWith("Stay cancelled") && i.Muted);
    }

    [Fact]
    public void MovingIn_ShowsTheRentAndDeposit_AndMovingOutShowsToo()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Fay", deposit: 2000, rent: 1500, moveIn: new DateOnly(2026, 9, 1));
        stay.MoveOutDate = new DateOnly(2026, 11, 10);
        stay.MovedOutOn = new DateOnly(2026, 11, 10);
        db.SaveChanges();

        var items = TenantTimeline.ForTenant(db, tenant.Id, Today);

        var movedIn = items.Single(i => i.Title.StartsWith("Moved in"));
        Assert.Contains("Rent ₱1,500.00 a month", movedIn.Lines);
        Assert.Contains("Deposit ₱2,000.00", movedIn.Lines);
        Assert.Contains(items, i => i.Title.StartsWith("Moved out") && i.Date == new DateOnly(2026, 11, 10));
    }

    [Fact]
    public void ARecordedReceiptPrint_IsFoldedIntoThePayment_NotListedAsAChange()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, _) = Seed.TenantWithStay(db, "Gus");
        var payment = Pay(db, tenant, 500, new DateOnly(2026, 11, 2));
        AuditService.Record(db, "Payment", payment.Id, tenant.Id, "Recorded", null, "500.00", "Payment recorded", administrator: "Kurt");
        AuditService.Record(db, "Payment", payment.Id, tenant.Id, "Receipt printed", null, payment.ReceiptNo, "Original printed", administrator: "Kurt");
        AuditService.Record(db, "Payment", payment.Id, tenant.Id, "Receipt printed", null, payment.ReceiptNo, "Duplicate copy, print no. 2", administrator: "Kurt");
        db.SaveChanges();

        var items = TenantTimeline.ForTenant(db, tenant.Id, Today);

        Assert.Single(items.Where(i => i.Category == "Payment"));
        Assert.Contains(items.Single(i => i.Title == "Payment received").Lines, l => l.StartsWith("Receipt printed 2 times"));
    }

    [Fact]
    public void ChangesFromTheHistory_AreListed_ButNotWhatTheRecordsAlreadyShow()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Hal");
        AuditService.Record(db, "Stay", stay.Id, tenant.Id, "Created", null, "x", "Stay recorded", administrator: "Kurt");
        AuditService.Record(db, "Tenant", tenant.Id, tenant.Id, "Contact", "0917", "0918", "Tenant details edited", administrator: "Kurt");
        db.SaveChanges();

        var items = TenantTimeline.ForTenant(db, tenant.Id, Today);

        var change = Assert.Single(items.Where(i => i.Order == 3));
        Assert.Contains("contact changed from 0917 to 0918", change.Title);
        Assert.Contains("by Kurt", change.Subtitle);
        Assert.Contains("Reason: Tenant details edited", change.Lines);
    }

    [Fact]
    public void ATimeline_IsNewestFirst_AndNeverShowsAnotherTenant()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Ivy", moveIn: new DateOnly(2026, 8, 1));
        var (other, otherStay) = Seed.TenantWithStay(db, "Jon");
        Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 10, 5), "2026-10");
        Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);
        Seed.AddCharge(db, otherStay, 900, new DateOnly(2026, 11, 5), Month);
        Pay(db, other, 900, new DateOnly(2026, 11, 6));

        var items = TenantTimeline.ForTenant(db, tenant.Id, Today);

        Assert.Equal(items.OrderByDescending(i => i.Date).Select(i => i.Date), items.Select(i => i.Date));
        Assert.DoesNotContain(items, i => i.Amount == "₱900.00");
        Assert.Equal(1, items.Count(i => i.Title.StartsWith("Moved in")));
    }

    // ---------- One charge ----------

    [Fact]
    public void AUtilityShare_ReadsFromTheBillToTheSettledPayment()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (ana, anaStay) = Seed.TenantWithStay(db, "Ana");
        var (_, benStay) = Seed.TenantWithStay(db, "Ben");
        var bill = new UtilityBill { UtilityType = "Electricity", BillingMonth = Month, TotalAmount = 3000 };
        db.UtilityBills.Add(bill);
        db.SaveChanges();
        Charge Share(Occupancy stay) => new()
        {
            OccupancyId = stay.Id, BillingMonth = Month, ChargeType = ChargeType.Utility, UtilityBillId = bill.Id,
            Description = "Electricity share", Amount = 1500, DueDate = new DateOnly(2026, 11, 20)
        };
        var anaShare = Share(anaStay);
        db.Charges.AddRange(anaShare, Share(benStay));
        db.SaveChanges();
        Pay(db, ana, 1500, new DateOnly(2026, 11, 12), (anaShare, 1500));

        var flow = TenantTimeline.ForCharge(db, anaShare.Id, Today)!;

        Assert.Equal("Ana", flow.Tenant);
        Assert.Equal("Paid", flow.Status);
        Assert.Equal(
            new[] { "Electricity bill added", "Electricity share charged to the tenant", "Payment received", "Settled" },
            flow.Steps.Skip(1).Select(s => s.Title).ToArray());
        Assert.StartsWith("Stay:", flow.Steps[0].Title);
        Assert.Contains("Split between 2 tenants", flow.Steps[1].Lines);
        Assert.Equal(new DateOnly(2026, 11, 12), flow.Steps[^1].Date);
    }

    [Fact]
    public void ARentChargeNobodyPaid_EndsAsOverdueWithItsBalance()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Cy");
        var charge = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);

        var flow = TenantTimeline.ForCharge(db, charge.Id, Today)!;

        var last = flow.Steps[^1];
        Assert.Equal("Overdue", last.Title);
        Assert.Equal("Overdue", last.Status);
        Assert.Contains("Balance ₱1,000.00", last.Lines);
        Assert.StartsWith("Rent generated for", flow.Steps[1].Title);
    }

    [Fact]
    public void ChangesToAChargeAppearInTheFlow_OnlyForThatCharge()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Dee");
        var charge = Seed.AddCharge(db, stay, 1200, new DateOnly(2026, 11, 5), Month);
        var other = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 10, 5), "2026-10");
        AuditService.Record(db, "Charge", charge.Id, tenant.Id, $"Rent {Month}: amount", "1000.00", "1200.00", "Corrected", administrator: "Kurt");
        AuditService.Record(db, "Charge", other.Id, tenant.Id, "Rent 2026-10: amount", "900.00", "1000.00", "Corrected", administrator: "Kurt");
        db.SaveChanges();

        var flow = TenantTimeline.ForCharge(db, charge.Id, Today)!;

        var change = Assert.Single(flow.Steps.Where(s => s.Order == 3));
        Assert.Contains("amount changed from ₱1,000.00 to ₱1,200.00", change.Title);
    }

    [Fact]
    public void AVoidedCharge_EndsAsVoided()
    {
        using var test = new TestDb();
        using var db = test.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Eve");
        var charge = Seed.AddCharge(db, stay, 1000, new DateOnly(2026, 11, 5), Month);
        charge.IsVoided = true;
        charge.VoidReason = "Free month";
        db.SaveChanges();

        var flow = TenantTimeline.ForCharge(db, charge.Id, Today)!;

        Assert.Equal("Voided", flow.Steps[^1].Title);
        Assert.Contains("Reason: Free month", flow.Steps[^1].Lines);
    }

    [Fact]
    public void AMissingCharge_GivesNothing()
    {
        using var test = new TestDb();
        using var db = test.Create();
        Assert.Null(TenantTimeline.ForCharge(db, 999, Today));
    }
}
