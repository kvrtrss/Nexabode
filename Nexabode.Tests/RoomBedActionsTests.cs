using Microsoft.EntityFrameworkCore;
using Nexabode.Data;
using Nexabode.Models;
using Nexabode.Services;

// Room maintenance and hide / show against a real (in-memory) database. The clock is frozen on 13 Nov 2026.
public class RoomBedActionsTests
{
    private static int EmptyRoom(TestDb test, string name = "Room 40")
    {
        using var db = test.Create();
        var room = new Room { RoomName = name, Beds = { new Bed { BedLabel = "Bed A", MonthlyRate = 1000 } } };
        db.Rooms.Add(room);
        db.SaveChanges();
        return room.Id;
    }

    [Fact]
    public void RoomMaintenance_StartsAndEnds_AndIsWrittenToTheHistory()
    {
        using var test = new TestDb();
        var roomId = EmptyRoom(test);

        using (var db = test.Create())
        {
            Assert.Null(RoomBedActions.StartRoomMaintenance(db, roomId));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            Assert.True(db.Rooms.Single(r => r.Id == roomId).IsMaintenance);
            Assert.Contains("already under maintenance", RoomBedActions.StartRoomMaintenance(db, roomId));

            Assert.Null(RoomBedActions.EndRoomMaintenance(db, roomId));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            Assert.False(db.Rooms.Single(r => r.Id == roomId).IsMaintenance);
            Assert.Equal(new[] { "Maintenance started", "Maintenance ended" },
                db.AuditLog.Where(a => a.EntityType == "Room" && a.EntityId == roomId).OrderBy(a => a.Id).Select(a => a.Field).ToArray());
        }
    }

    [Fact]
    public void RoomMaintenance_IsRefusedWhileATenantIsInTheRoom()
    {
        using var test = new TestDb();
        int roomId;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db);   // an ongoing stay
            roomId = db.Beds.Where(b => b.Id == stay.BedId).Select(b => b.RoomId).Single();
        }

        using var check = test.Create();
        Assert.Contains("tenant or an upcoming move-in", RoomBedActions.StartRoomMaintenance(check, roomId));
        Assert.False(check.Rooms.Single(r => r.Id == roomId).IsMaintenance);
    }

    [Fact]
    public void HideRoom_DeactivatesIt_KeepsEverything_AndShowRoomBringsItBackInactive()
    {
        using var test = new TestDb();
        int roomId, bedId;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db, "Maria");
            stay.MoveOutDate = new DateOnly(2026, 3, 1);   // she left long ago
            db.SaveChanges();
            bedId = stay.BedId;
            roomId = db.Beds.Where(b => b.Id == bedId).Select(b => b.RoomId).Single();
        }

        using (var db = test.Create())
        {
            Assert.Null(RoomBedActions.HideRoom(db, roomId));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var room = db.Rooms.Single(r => r.Id == roomId);
            Assert.True(room.IsArchived);
            Assert.False(room.IsActive);   // never available to new tenants
            Assert.True(db.Beds.Any(b => b.Id == bedId));              // nothing deleted
            Assert.Equal(1, db.Occupancies.Count(o => o.BedId == bedId));   // the stay and its records are kept

            Assert.Contains("already hidden", RoomBedActions.HideRoom(db, roomId));
            Assert.Null(RoomBedActions.ShowRoom(db, roomId));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var room = db.Rooms.Single(r => r.Id == roomId);
            Assert.False(room.IsArchived);
            Assert.False(room.IsActive);   // comes back inactive
            Assert.Equal(new[] { "Hidden", "Shown again" },
                db.AuditLog.Where(a => a.EntityType == "Room" && a.EntityId == roomId).OrderBy(a => a.Id).Select(a => a.Field).ToArray());
        }
    }

    [Fact]
    public void HideRoom_IsRefusedWhileATenantIsInTheRoom()
    {
        using var test = new TestDb();
        int roomId;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db);
            roomId = db.Beds.Where(b => b.Id == stay.BedId).Select(b => b.RoomId).Single();
        }

        using var check = test.Create();
        Assert.Contains("cannot be hidden", RoomBedActions.HideRoom(check, roomId));
        var room = check.Rooms.Single(r => r.Id == roomId);
        Assert.False(room.IsArchived);
        Assert.True(room.IsActive);
    }

    [Fact]
    public void HideBed_AndShowBed_Work_AndClearTheBedMaintenance()
    {
        using var test = new TestDb();
        var roomId = EmptyRoom(test);
        int bedId;
        using (var db = test.Create())
        {
            var bed = db.Beds.Single(b => b.RoomId == roomId);
            bed.IsMaintenance = true;
            db.SaveChanges();
            bedId = bed.Id;
        }

        using (var db = test.Create())
        {
            Assert.Null(RoomBedActions.HideBed(db, bedId));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var bed = db.Beds.Single(b => b.Id == bedId);
            Assert.True(bed.IsArchived);
            Assert.False(bed.IsActive);
            Assert.False(bed.IsMaintenance);
            Assert.Contains("Room 40 / Bed A", db.AuditLog.Single(a => a.EntityType == "Bed" && a.Field == "Hidden").NewValue);

            Assert.Null(RoomBedActions.ShowBed(db, bedId));
            db.SaveChanges();
        }
        using (var db = test.Create())
        {
            var bed = db.Beds.Single(b => b.Id == bedId);
            Assert.False(bed.IsArchived);
            Assert.False(bed.IsActive);   // still inactive until Activate bed
        }
    }

    [Fact]
    public void HideBed_IsRefusedWithATenant_AndMissingRecordsAreReported()
    {
        using var test = new TestDb();
        int bedId;
        using (var db = test.Create())
        {
            var (_, stay) = Seed.TenantWithStay(db);
            bedId = stay.BedId;
        }

        using var check = test.Create();
        Assert.Contains("cannot be hidden", RoomBedActions.HideBed(check, bedId));
        Assert.Contains("could not be found", RoomBedActions.HideBed(check, 999));
        Assert.Contains("could not be found", RoomBedActions.StartRoomMaintenance(check, 999));
    }
}
