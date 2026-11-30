using Microsoft.EntityFrameworkCore;
using Nexabode.Data;

namespace Nexabode.Services;

// Room maintenance, and hiding / showing a room or a bed. Each method changes the tracked records and writes the change
// history; the caller saves. Each returns the reason it could not be done, written for the person, or null when done.
public static class RoomBedActions
{
    private static bool RoomHasStays(AppDbContext db, int roomId) =>
        db.Occupancies.CurrentOrUpcoming().Any(o => o.Bed.RoomId == roomId);

    private static bool BedHasStays(AppDbContext db, int bedId) =>
        db.Occupancies.CurrentOrUpcoming().Any(o => o.BedId == bedId);

    // ---------- Room maintenance ----------

    public static string? StartRoomMaintenance(AppDbContext db, int roomId)
    {
        var room = db.Rooms.Find(roomId);
        if (room == null) return "That room could not be found.";

        var blocked = RoomStatusRules.RoomMaintenanceStartBlocked(room.RoomName, room.IsActive, room.IsMaintenance, RoomHasStays(db, roomId));
        if (blocked != null) return blocked;

        room.IsMaintenance = true;
        AuditService.Record(db, "Room", room.Id, null, "Maintenance started", null, room.RoomName, "Room maintenance started");
        return null;
    }

    public static string? EndRoomMaintenance(AppDbContext db, int roomId)
    {
        var room = db.Rooms.Find(roomId);
        if (room == null) return "That room could not be found.";

        var blocked = RoomStatusRules.RoomMaintenanceEndBlocked(room.RoomName, room.IsMaintenance);
        if (blocked != null) return blocked;

        room.IsMaintenance = false;
        AuditService.Record(db, "Room", room.Id, null, "Maintenance ended", null, room.RoomName, "Room maintenance ended");
        return null;
    }

    // ---------- Hide and show a room ----------

    public static string? HideRoom(AppDbContext db, int roomId)
    {
        var room = db.Rooms.Find(roomId);
        if (room == null) return "That room could not be found.";

        var blocked = RoomStatusRules.HideBlocked("room", room.RoomName, room.IsArchived, RoomHasStays(db, roomId));
        if (blocked != null) return blocked;

        room.IsArchived = true;
        room.IsActive = false;        // a hidden room is never available to new tenants
        room.IsMaintenance = false;
        AuditService.Record(db, "Room", room.Id, null, "Hidden", null, room.RoomName, "Room hidden (also deactivated)");
        return null;
    }

    public static string? ShowRoom(AppDbContext db, int roomId)
    {
        var room = db.Rooms.Find(roomId);
        if (room == null) return "That room could not be found.";

        var blocked = RoomStatusRules.ShowBlocked(room.RoomName, room.IsArchived);
        if (blocked != null) return blocked;

        room.IsArchived = false;      // it comes back inactive; Activate room puts it into use
        AuditService.Record(db, "Room", room.Id, null, "Shown again", null, room.RoomName, "Room shown again (still inactive)");
        return null;
    }

    // ---------- Hide and show a bed ----------

    public static string? HideBed(AppDbContext db, int bedId)
    {
        var bed = db.Beds.Include(b => b.Room).FirstOrDefault(b => b.Id == bedId);
        if (bed == null) return "That bed could not be found.";

        var name = $"{bed.Room.RoomName} / {bed.BedLabel}";
        var blocked = RoomStatusRules.HideBlocked("bed", name, bed.IsArchived, BedHasStays(db, bedId));
        if (blocked != null) return blocked;

        bed.IsArchived = true;
        bed.IsActive = false;
        bed.IsMaintenance = false;
        AuditService.Record(db, "Bed", bed.Id, null, "Hidden", null, name, "Bed hidden (also deactivated)");
        return null;
    }

    public static string? ShowBed(AppDbContext db, int bedId)
    {
        var bed = db.Beds.Include(b => b.Room).FirstOrDefault(b => b.Id == bedId);
        if (bed == null) return "That bed could not be found.";

        var name = $"{bed.Room.RoomName} / {bed.BedLabel}";
        var blocked = RoomStatusRules.ShowBlocked(name, bed.IsArchived);
        if (blocked != null) return blocked;

        bed.IsArchived = false;
        AuditService.Record(db, "Bed", bed.Id, null, "Shown again", null, name, "Bed shown again (still inactive)");
        return null;
    }
}
