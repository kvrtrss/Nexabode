using Nexabode.Models;
using Nexabode.Services;
using Xunit;

// A tenant's own stays are compared on every day they are on record. The case that was missed: move in on a day,
// move out the same day, move in again that day. The bed is free again, but two stay records cover the day.
public class StayConflictsTests
{
    private static readonly DateOnly Dec8 = new(2026, 12, 8);

    // The tenant moved in on Dec 8 and moved out on Dec 8 (confirmed as left on the same day).
    private static (Tenant Tenant, Occupancy Stay) MovedInAndOutOnDec8(TestDb testDb, out int bedId)
    {
        using var db = testDb.Create();
        var (tenant, stay) = Seed.TenantWithStay(db, moveIn: Dec8);
        stay.MoveOutDate = Dec8;
        stay.MovedOutOn = Dec8;
        db.SaveChanges();
        bedId = stay.BedId;
        return (tenant, stay);
    }

    [Fact]
    public void MovingInAgainOnTheDayOfMovingOut_IsAStayClashForTheTenant()
    {
        using var testDb = new TestDb();
        var (tenant, _) = MovedInAndOutOnDec8(testDb, out _);

        using var db = testDb.Create();
        var clash = StayConflicts.ForTenant(db, tenant.Id, new StayRange(0, Dec8, null));

        var found = Assert.Single(clash);
        Assert.Equal(Dec8, found.Overlap.Start);
    }

    [Fact]
    public void MovingInAgainOnTheDayOfMovingOut_IsNotABedClash()
    {
        // The bed is free from the day the tenant left, so the bed check stays as it was.
        using var testDb = new TestDb();
        MovedInAndOutOnDec8(testDb, out var bedId);

        using var db = testDb.Create();
        Assert.Empty(StayConflicts.ForBed(db, bedId, new StayRange(0, Dec8, null)));
    }

    [Fact]
    public void MovingInTheDayAfterMovingOut_IsNotAClash()
    {
        using var testDb = new TestDb();
        var (tenant, _) = MovedInAndOutOnDec8(testDb, out _);

        using var db = testDb.Create();
        Assert.Empty(StayConflicts.ForTenant(db, tenant.Id, new StayRange(0, Dec8.AddDays(1), null)));
    }

    [Fact]
    public void AnotherTenantsStay_IsNotAClashForThisTenant()
    {
        using var testDb = new TestDb();
        MovedInAndOutOnDec8(testDb, out _);

        using var db = testDb.Create();
        // Ben's own stay ended before Dec 8, so the only stay on Dec 8 is Maria's, which must not count for Ben.
        var (other, benStay) = Seed.TenantWithStay(db, "Ben", moveIn: new DateOnly(2026, 1, 1));
        benStay.MoveOutDate = new DateOnly(2026, 6, 30);
        db.SaveChanges();

        Assert.Empty(StayConflicts.ForTenant(db, other.Id, new StayRange(0, Dec8, null)));
    }

    [Fact]
    public void EditingAStayToStartOnADayAnotherStayEnds_IsReported()
    {
        using var testDb = new TestDb();
        var (tenant, first) = MovedInAndOutOnDec8(testDb, out var bedId);

        using var db = testDb.Create();
        var second = new Occupancy { TenantId = tenant.Id, BedId = bedId, MoveInDate = Dec8.AddDays(2), AgreedRent = 1000 };
        db.Occupancies.Add(second);
        db.SaveChanges();

        var reported = StayConflicts.NewForTenant(db, second, new StayRange(second.Id, Dec8, null));
        Assert.Equal(first.Id, Assert.Single(reported).OccupancyId);
    }

    [Fact]
    public void ACancelledStay_IsNotAClash()
    {
        using var testDb = new TestDb();
        var (tenant, first) = MovedInAndOutOnDec8(testDb, out _);

        using (var db = testDb.Create())
        {
            db.Occupancies.Find(first.Id)!.IsCancelled = true;
            db.SaveChanges();
        }

        using var check = testDb.Create();
        Assert.Empty(StayConflicts.ForTenant(check, tenant.Id, new StayRange(0, Dec8, null)));
    }
}
