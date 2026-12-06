using Nexabode.Models;
using Nexabode.Services;

// Which beds Move in offers, and which tenants Record payment offers.
public class BedAndPayerListTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);

    [Fact]
    public void MoveIn_DoesNotOfferABedThatIsOccupied_Reserved_OrBeingLeft()
    {
        using var test = new TestDb();
        int occupied, ended, reserved, free;
        using (var db = test.Create())
        {
            occupied = Seed.TenantWithStay(db, "Ongoing").Stay.BedId;                 // in the bed now, no move-out date

            var (_, endedStay) = Seed.TenantWithStay(db, "Left");
            endedStay.MoveOutDate = new DateOnly(2026, 3, 1);                         // left long ago
            db.SaveChanges();
            ended = endedStay.BedId;

            reserved = Seed.TenantWithStay(db, "Later", moveIn: new DateOnly(2026, 12, 1)).Stay.BedId;   // booked for next month

            var room = new Room { RoomName = "Room Free", Beds = { new Bed { BedLabel = "Bed 1", MonthlyRate = 900 } } };
            db.Rooms.Add(room);
            db.SaveChanges();
            free = room.Beds[0].Id;
        }

        using var check = test.Create();
        var taken = BedListRules.TakenBedIds(check, Today);

        Assert.Contains(occupied, taken);
        Assert.Contains(reserved, taken);
        Assert.DoesNotContain(ended, taken);    // nobody is in it any more, so it can be offered
        Assert.DoesNotContain(free, taken);
    }

    [Fact]
    public void MoveIn_ABedWhoseStayEndsInTheFuture_IsStillTakenToday()
    {
        using var test = new TestDb();
        int bedId;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db, "Leaving");
            stay.MoveOutDate = new DateOnly(2026, 11, 30);   // still there until the end of the month
            db.SaveChanges();
            bedId = stay.BedId;
        }

        using var check = test.Create();
        Assert.Contains(bedId, BedListRules.TakenBedIds(check, Today));
    }

    [Fact]
    public void RecordPayment_OnlyOffersTenantsWhoOweSomething()
    {
        using var test = new TestDb();
        int owes, paid, nothingBilled, partlyPaid;
        using (var db = test.Create())
        {
            var (a, aStay) = Seed.TenantWithStay(db, "Owes");
            Seed.AddCharge(db, aStay, 1000m, new DateOnly(2026, 11, 5), "2026-11");
            owes = a.Id;

            var (b, bStay) = Seed.TenantWithStay(db, "Paid in full");
            var bCharge = Seed.AddCharge(db, bStay, 500m, new DateOnly(2026, 11, 5), "2026-11");
            db.Payments.Add(new Payment
            {
                TenantId = b.Id, PaymentDate = new DateOnly(2026, 11, 6), Amount = 500m, Method = "Cash",
                Allocations = { new PaymentAllocation { ChargeId = bCharge.Id, AmountApplied = 500m } }
            });
            db.SaveChanges();
            paid = b.Id;

            nothingBilled = Seed.TenantWithStay(db, "Nothing billed").Tenant.Id;

            var (d, dStay) = Seed.TenantWithStay(db, "Part paid");
            var dCharge = Seed.AddCharge(db, dStay, 800m, new DateOnly(2026, 11, 5), "2026-11");
            db.Payments.Add(new Payment
            {
                TenantId = d.Id, PaymentDate = new DateOnly(2026, 11, 6), Amount = 300m, Method = "Cash",
                Allocations = { new PaymentAllocation { ChargeId = dCharge.Id, AmountApplied = 300m } }
            });
            db.SaveChanges();
            partlyPaid = d.Id;
        }

        using var check = test.Create();
        var offered = PaymentCandidates.TenantIdsWithBalance(check);

        Assert.Contains(owes, offered);
        Assert.Contains(partlyPaid, offered);     // 500 still owed
        Assert.DoesNotContain(paid, offered);     // a zero balance
        Assert.DoesNotContain(nothingBilled, offered);
    }

    [Fact]
    public void RecordPayment_AVoidedCharge_DoesNotMakeATenantOwe()
    {
        using var test = new TestDb();
        int tenantId;
        using (var db = test.Create())
        {
            var (t, stay) = Seed.TenantWithStay(db, "Voided");
            var charge = Seed.AddCharge(db, stay, 700m, new DateOnly(2026, 11, 5), "2026-11");
            charge.IsVoided = true;
            charge.VoidReason = "Entered twice";
            db.SaveChanges();
            tenantId = t.Id;
        }

        using var check = test.Create();
        Assert.DoesNotContain(tenantId, PaymentCandidates.TenantIdsWithBalance(check));
    }

    [Fact]
    public void Messages_AreShort()
    {
        Assert.Contains("nothing to record", PaymentCandidates.NobodyOwes);
        Assert.Equal("Maria has no unpaid charges, so there is nothing to pay.", PaymentCandidates.NothingToPay("Maria"));
    }
}
