using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

// Void and restore against a real (in-memory) database.
public class RecordActionsTests
{
    private static readonly DateOnly Due = new(2026, 11, 5);

    private static Charge OtherCharge(AppDbContext db, Occupancy stay, decimal amount)
    {
        var charge = new Charge
        {
            OccupancyId = stay.Id, BillingMonth = "2026-11", ChargeType = ChargeType.Other,
            Description = "Key replacement", Amount = amount, DueDate = Due
        };
        db.Charges.Add(charge);
        db.SaveChanges();
        return charge;
    }

    private static Payment Pay(AppDbContext db, int tenantId, decimal amount, int chargeId, DateOnly? date = null)
    {
        var payment = new Payment
        {
            TenantId = tenantId, PaymentDate = date ?? new DateOnly(2026, 11, 10), Amount = amount, Method = "Cash",
            Allocations = { new PaymentAllocation { ChargeId = chargeId, AmountApplied = amount } }
        };
        db.Payments.Add(payment);
        db.SaveChanges();   // the receipt number is given here
        return payment;
    }

    // ---------- Charges ----------

    [Fact]
    public void Charge_VoidThenRestore_RoundTripsAndWritesTheHistory()
    {
        using var test = new TestDb();
        int id;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db);
            id = OtherCharge(db, stay, 250m).Id;
        }

        using (var db = test.Create())
        {
            Assert.Null(ChargeActions.Void(db, id, "Entered twice"));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var charge = db.Charges.IgnoreQueryFilters().Single(c => c.Id == id);
            Assert.True(charge.IsVoided);
            Assert.Equal("Entered twice", charge.VoidReason);
            Assert.False(db.Charges.Any(c => c.Id == id));   // gone from the normal list

            Assert.Null(ChargeActions.Restore(db, id, "It was right after all"));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var charge = db.Charges.Single(c => c.Id == id);   // visible again
            Assert.False(charge.IsVoided);
            Assert.Null(charge.VoidReason);
            Assert.Null(charge.VoidedOn);
            Assert.Equal(2, db.AuditLog.Count(a => a.EntityType == "Charge" && a.EntityId == id));
        }
    }

    [Fact]
    public void Charge_WithPayments_CannotBeVoided()
    {
        using var test = new TestDb();
        int id;
        using (var db = test.Create())
        {
            var (tenant, stay) = Seed.TenantWithStay(db);
            var charge = OtherCharge(db, stay, 250m);
            Pay(db, tenant.Id, 100m, charge.Id);
            id = charge.Id;
        }

        using var check = test.Create();
        Assert.Contains("payments", ChargeActions.Void(check, id, "Mistake"));
        Assert.True(check.Charges.Any(c => c.Id == id));
    }

    // ---------- Utility bills ----------

    private static (int BillId, int ShareId, int TenantId) SplitBill(TestDb test, bool paid = false)
    {
        using var db = test.Create();
        var (tenant, stay) = Seed.TenantWithStay(db);
        var bill = new UtilityBill { UtilityType = "Water", BillingMonth = "2026-11", TotalAmount = 400m, DueDate = Due };
        db.UtilityBills.Add(bill);
        db.SaveChanges();
        var share = new Charge
        {
            OccupancyId = stay.Id, BillingMonth = "2026-11", ChargeType = ChargeType.Utility,
            Description = "Water share", Amount = 400m, DueDate = Due, UtilityBillId = bill.Id
        };
        db.Charges.Add(share);
        db.SaveChanges();
        if (paid) Pay(db, tenant.Id, 100m, share.Id);
        return (bill.Id, share.Id, tenant.Id);
    }

    [Fact]
    public void Bill_VoidThenRestore_TakesItsSharesWithIt()
    {
        using var test = new TestDb();
        var (billId, shareId, _) = SplitBill(test);

        using (var db = test.Create())
        {
            Assert.Null(UtilityBillActions.Void(db, billId, "Wrong meter reading"));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            Assert.True(db.UtilityBills.Single(b => b.Id == billId).IsVoided);
            Assert.False(db.Charges.Any(c => c.Id == shareId));   // the share no longer counts

            // A voided bill cannot be voided again, and a share of it cannot be restored alone.
            Assert.NotNull(UtilityBillActions.Void(db, billId, "Again"));
            Assert.Contains("bill", ChargeActions.Restore(db, shareId, "Back"), StringComparison.OrdinalIgnoreCase);

            Assert.Null(UtilityBillActions.Restore(db, billId, "Reading was right"));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            Assert.False(db.UtilityBills.Single(b => b.Id == billId).IsVoided);
            Assert.True(db.Charges.Any(c => c.Id == shareId));   // the split is back
        }
    }

    [Fact]
    public void Bill_Void_IsRefusedWhenASharehasPayments()
    {
        using var test = new TestDb();
        var (billId, _, _) = SplitBill(test, paid: true);

        using var db = test.Create();
        Assert.Contains("payments", UtilityBillActions.Void(db, billId, "Mistake"));
        Assert.False(db.UtilityBills.Single(b => b.Id == billId).IsVoided);
    }

    [Fact]
    public void Bill_Restore_DoesNotBringBackSharesFromAnEarlierUndoneSplit()
    {
        using var test = new TestDb();
        var (billId, shareId, _) = SplitBill(test);

        using (var db = test.Create())
        {
            // What "Undo split" does: the share is voided with its own reason.
            var share = db.Charges.Single(c => c.Id == shareId);
            share.IsVoided = true;
            share.VoidReason = "Split undone: wrong amount";
            db.SaveChanges();

            Assert.Null(UtilityBillActions.Void(db, billId, "Duplicate bill"));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            Assert.Null(UtilityBillActions.Restore(db, billId, "Needed after all"));
            db.SaveChanges();
        }
        using (var db = test.Create())
            Assert.True(db.Charges.IgnoreQueryFilters().Single(c => c.Id == shareId).IsVoided);   // still voided
    }

    // ---------- Payments ----------

    [Fact]
    public void Payment_VoidThenRestore_ReappliesItAndUndoesTheRefund()
    {
        using var test = new TestDb();
        int tenantId, chargeId, paymentId;
        using (var db = test.Create())
        {
            var (tenant, stay) = Seed.TenantWithStay(db);
            var charge = OtherCharge(db, stay, 1000m);
            tenantId = tenant.Id;
            chargeId = charge.Id;
            paymentId = Pay(db, tenant.Id, 600m, charge.Id).Id;
        }

        using (var db = test.Create())
        {
            Assert.Null(PaymentActions.Void(db, paymentId, "Wrong tenant", givenBack: 100m));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var charge = db.Charges.Include(c => c.Allocations).Single(c => c.Id == chargeId);
            Assert.Empty(charge.Allocations);
            Assert.Equal(100m, charge.RefundedAmount);
            Assert.Equal(100m, db.Payments.Single(p => p.Id == paymentId).RefundedOnVoid);

            var (plan, problem) = PaymentActions.PlanRestore(db, paymentId);
            Assert.Null(problem);
            Assert.Equal(600m, plan!.Lines.Sum(l => l.Applied));
            PaymentActions.ApplyRestore(db, plan, "It was the right tenant");
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var payment = db.Payments.Include(p => p.Allocations).Single(p => p.Id == paymentId);
            Assert.False(payment.IsVoided);
            Assert.Null(payment.VoidReason);
            Assert.Equal(600m, payment.Allocations.Sum(a => a.AmountApplied));

            var charge = db.Charges.Include(c => c.Allocations).Single(c => c.Id == chargeId);
            Assert.Equal(600m, charge.Allocations.Sum(a => a.AmountApplied));
            Assert.Equal(0m, charge.RefundedAmount);
            Assert.Null(charge.RefundedOn);
            Assert.Equal(2, db.AuditLog.Count(a => a.EntityType == "Payment" && a.EntityId == paymentId));
        }
    }

    [Fact]
    public void Payment_Restore_IsRefusedWhenTheChargesNoLongerNeedIt()
    {
        using var test = new TestDb();
        int paymentId;
        using (var db = test.Create())
        {
            var (tenant, stay) = Seed.TenantWithStay(db);
            var charge = OtherCharge(db, stay, 600m);
            paymentId = Pay(db, tenant.Id, 600m, charge.Id).Id;

            Assert.Null(PaymentActions.Void(db, paymentId, "Mistake", 0m));
            db.SaveChanges();

            // The charge is paid by another payment in the meantime.
            Pay(db, tenant.Id, 600m, charge.Id);
        }

        using var check = test.Create();
        var (plan, problem) = PaymentActions.PlanRestore(check, paymentId);
        Assert.Null(plan);
        Assert.Contains("no unpaid charges", problem);
    }
}
