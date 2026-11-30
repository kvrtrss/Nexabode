namespace Nexabode.Services;

// The statuses of rooms and beds, and the rules and wording for putting a room under maintenance and for hiding a room or
// a bed to tidy the list. No database or screens in here, so it can be tested on its own.
//
// Hiding is not deleting: a hidden room or bed keeps every stay, charge and payment. It is also deactivated, so it never
// appears for new tenants, and it is left out of the Rooms & Beds list until "Show hidden" is ticked.
public static class RoomStatusRules
{
    public static string RoomStatus(bool isActive, bool isMaintenance) =>
        !isActive ? "Inactive" : isMaintenance ? "Maintenance" : "Active";

    // A bed is Inactive when it or its room is inactive, Maintenance when it or its room is under maintenance.
    public static string BedStatus(bool roomActive, bool roomMaintenance, bool bedActive, bool bedMaintenance,
                                   DateOnly? moveIn, DateOnly today)
    {
        if (!roomActive || !bedActive) return "Inactive";
        if (roomMaintenance || bedMaintenance) return "Maintenance";
        if (moveIn == null) return "Available";
        return moveIn > today ? "Reserved" : "Occupied";
    }

    // "rooms under maintenance", "inactive rooms": for tooltips and empty messages.
    public static string RoomWords(string status) =>
        status == "Maintenance" ? "rooms under maintenance" : status.ToLowerInvariant() + " rooms";

    // ---------- Room maintenance ----------

    public static string? RoomMaintenanceStartBlocked(string room, bool isActive, bool inMaintenance, bool hasCurrentOrUpcomingStays)
    {
        if (inMaintenance) return $"{room} is already under maintenance.";
        if (!isActive) return $"{room} is inactive. Activate it first, then start maintenance.";
        if (hasCurrentOrUpcomingStays)
            return $"Maintenance cannot be started because {room} has a tenant or an upcoming move-in. Move them out first.";
        return null;
    }

    public static string? RoomMaintenanceEndBlocked(string room, bool inMaintenance) =>
        inMaintenance ? null : $"{room} is not under maintenance.";

    // ---------- Hide and show again ----------

    public static string? HideBlocked(string kind, string name, bool isHidden, bool hasCurrentOrUpcomingStays)
    {
        if (isHidden) return $"{name} is already hidden.";
        if (hasCurrentOrUpcomingStays)
            return $"{name} cannot be hidden because it still has a tenant or an upcoming move-in. Move them out first.";
        return null;
    }

    public static string? ShowBlocked(string name, bool isHidden) =>
        isHidden ? null : $"{name} is not hidden.";

    public static string HideRoomNote(string room, int beds) =>
        $"Hide {room}" + (beds > 0 ? $" and its {Fmt.Count(beds, "bed")}" : "") + " from the Rooms & Beds list?\n\n" +
        "Nothing is deleted: every stay, charge, payment and report stays as it is. The room is deactivated too, so it no longer " +
        "appears when moving a tenant in.\n\n" +
        "To see it again, tick Show hidden on the Rooms & Beds page, open the room and choose Show room again. " +
        "It comes back inactive; choose Activate room when you want to use it.";

    public static string HideBedNote(string bed) =>
        $"Hide {bed} from the Rooms & Beds list?\n\n" +
        "Nothing is deleted: every stay, charge, payment and report stays as it is. The bed is deactivated too, so it no longer " +
        "appears when moving a tenant in.\n\n" +
        "To see it again, tick Show hidden on the Rooms & Beds page, select the bed and choose Show bed again. " +
        "It comes back inactive; choose Activate bed when you want to use it.";

    // "Show hidden (3)": rooms hidden, plus beds hidden inside rooms that are still listed.
    public static string ShowHiddenLabel(int hidden) => hidden > 0 ? $"Show hidden ({hidden})" : "Show hidden";
}
