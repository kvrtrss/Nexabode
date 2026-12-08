using Nexabode.Models;
using Nexabode.Services;
using Xunit;

public class UtilityOverlapTests
{
    private const string Month = "2026-12";
    private static readonly BillPeriod Dec = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

    [Theory]
    [InlineData(null, null, true)]   // whole house vs whole house
    [InlineData(null, 1, true)]      // whole house includes Room 1  (the reported bug)
    [InlineData(1, null, true)]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, false)]        // two different rooms never clash
    public void Scopes_OverlapWhenOneIsTheWholeHouseOrTheSameRoom(int? a, int? b, bool expected) =>
        Assert.Equal(expected, UtilityOverlap.ScopesOverlap(a, b));

    [Fact]
    public void WholeHouseAndRoomBill_OfTheSameUtilityAndDays_Conflict() =>
        Assert.True(UtilityOverlap.Conflicts("Electricity", null, Dec, "electricity ", 1, Dec));

    [Fact]
    public void DifferentUtility_OrDifferentDays_DoNotConflict()
    {
        Assert.False(UtilityOverlap.Conflicts("Electricity", null, Dec, "Water", 1, Dec));
        var jan = new BillPeriod(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));
        Assert.False(UtilityOverlap.Conflicts("Electricity", null, Dec, "Electricity", 1, jan));
    }

    [Fact]
    public void RoomBill_IsFoundWhenAWholeHouseBillIsAdded_AndTheOtherWayRound()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Tenant 1", moveIn: new DateOnly(2026, 1, 1));
        var roomId = db.Beds.Single(b => b.Id == stay.BedId).RoomId;

        db.UtilityBills.Add(new UtilityBill { UtilityType = "Electricity", BillingMonth = Month, TotalAmount = 100, RoomId = roomId });
        db.SaveChanges();

        Assert.Single(UtilityOverlap.ConflictingBills(db, "Electricity", null, Dec, null));      // whole house sees the room bill
        Assert.Empty(UtilityOverlap.ConflictingBills(db, "Electricity", roomId + 99, Dec, null)); // another room does not
        Assert.Empty(UtilityOverlap.ConflictingBills(db, "Water", null, Dec, null));
    }

    [Fact]
    public void Split_WarnsOnlyForTenantsWhoAlreadyHaveAShareOnTheOtherBill()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, "Tenant 1", moveIn: new DateOnly(2026, 1, 1));
        var roomId = db.Beds.Single(b => b.Id == stay.BedId).RoomId;

        var whole = new UtilityBill { UtilityType = "Electricity", BillingMonth = Month, TotalAmount = 100 };
        var room = new UtilityBill { UtilityType = "Electricity", BillingMonth = Month, TotalAmount = 100, RoomId = roomId };
        db.UtilityBills.AddRange(whole, room);
        db.SaveChanges();

        // Nothing is split yet, so nobody is billed twice.
        Assert.Empty(UtilityOverlap.DoubleBilled(db, room, Dec, new[] { tenant.Id }));

        db.Charges.Add(new Charge
        {
            OccupancyId = stay.Id, BillingMonth = Month, ChargeType = ChargeType.Utility, Amount = 100,
            DueDate = new DateOnly(2026, 12, 20), UtilityBillId = whole.Id
        });
        db.SaveChanges();

        var hits = UtilityOverlap.DoubleBilled(db, room, Dec, new[] { tenant.Id });
        Assert.Equal("Tenant 1", Assert.Single(hits).TenantName);
        Assert.Empty(UtilityOverlap.DoubleBilled(db, room, Dec, new[] { tenant.Id + 99 }));
    }

    [Fact]
    public void Restore_IsAllowed_ButReportsTheTenantWhoWouldBeBilledTwice()
    {
        using var t = new TestDb();
        using var db = t.Create();
        var (_, stay) = Seed.TenantWithStay(db, "Tenant 1", moveIn: new DateOnly(2026, 1, 1));
        var roomId = db.Beds.Single(b => b.Id == stay.BedId).RoomId;

        var whole = new UtilityBill { UtilityType = "Electricity", BillingMonth = Month, TotalAmount = 100 };
        var room = new UtilityBill { UtilityType = "Electricity", BillingMonth = Month, TotalAmount = 100, RoomId = roomId };
        db.UtilityBills.AddRange(whole, room);
        db.SaveChanges();

        db.Charges.Add(new Charge { OccupancyId = stay.Id, BillingMonth = Month, ChargeType = ChargeType.Utility,
            Amount = 100, DueDate = new DateOnly(2026, 12, 20), UtilityBillId = whole.Id });
        db.Charges.Add(new Charge { OccupancyId = stay.Id, BillingMonth = Month, ChargeType = ChargeType.Utility,
            Amount = 100, DueDate = new DateOnly(2026, 12, 20), UtilityBillId = room.Id,
            IsVoided = true, VoidReason = RecordActionRules.BillVoidedPrefix + "mistake" });
        room.IsVoided = true;
        db.SaveChanges();

        // The page asks first...
        var hits = UtilityBillActions.RestoreOverlaps(db, room.Id);
        Assert.Equal("Tenant 1", Assert.Single(hits).TenantName);

        // ...and if the owner says yes, the restore itself goes through.
        Assert.Null(UtilityBillActions.Restore(db, room.Id, "Needed again"));
        Assert.False(db.UtilityBills.Find(room.Id)!.IsVoided);
    }
}
