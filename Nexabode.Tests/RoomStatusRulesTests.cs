using Nexabode.Services;

public class RoomStatusRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);

    [Fact]
    public void RoomStatus_InactiveBeatsMaintenance()
    {
        Assert.Equal("Active", RoomStatusRules.RoomStatus(true, false));
        Assert.Equal("Maintenance", RoomStatusRules.RoomStatus(true, true));
        Assert.Equal("Inactive", RoomStatusRules.RoomStatus(false, false));
        Assert.Equal("Inactive", RoomStatusRules.RoomStatus(false, true));
    }

    [Fact]
    public void BedStatus_FollowsItsRoom()
    {
        // room active, bed active
        Assert.Equal("Available", RoomStatusRules.BedStatus(true, false, true, false, null, Today));
        Assert.Equal("Occupied", RoomStatusRules.BedStatus(true, false, true, false, Today.AddDays(-30), Today));
        Assert.Equal("Reserved", RoomStatusRules.BedStatus(true, false, true, false, Today.AddDays(5), Today));

        // the bed's own maintenance, and the room's maintenance, both make it Maintenance
        Assert.Equal("Maintenance", RoomStatusRules.BedStatus(true, false, true, true, null, Today));
        Assert.Equal("Maintenance", RoomStatusRules.BedStatus(true, true, true, false, null, Today));

        // inactive beats maintenance, whether the bed or the room is inactive
        Assert.Equal("Inactive", RoomStatusRules.BedStatus(true, false, false, true, null, Today));
        Assert.Equal("Inactive", RoomStatusRules.BedStatus(false, true, true, false, null, Today));
    }

    [Fact]
    public void Wording()
    {
        Assert.Equal("rooms under maintenance", RoomStatusRules.RoomWords("Maintenance"));
        Assert.Equal("inactive rooms", RoomStatusRules.RoomWords("Inactive"));
        Assert.Equal("Show hidden", RoomStatusRules.ShowHiddenLabel(0));
        Assert.Equal("Show hidden (3)", RoomStatusRules.ShowHiddenLabel(3));
    }

    [Fact]
    public void RoomMaintenance_NeedsAnActiveRoomWithoutTenants()
    {
        Assert.Null(RoomStatusRules.RoomMaintenanceStartBlocked("Room 1", true, false, false));
        Assert.Contains("already under maintenance", RoomStatusRules.RoomMaintenanceStartBlocked("Room 1", true, true, false));
        Assert.Contains("inactive", RoomStatusRules.RoomMaintenanceStartBlocked("Room 1", false, false, false));
        Assert.Contains("upcoming move-in", RoomStatusRules.RoomMaintenanceStartBlocked("Room 1", true, false, true));
        Assert.Null(RoomStatusRules.RoomMaintenanceEndBlocked("Room 1", true));
        Assert.NotNull(RoomStatusRules.RoomMaintenanceEndBlocked("Room 1", false));
    }

    [Fact]
    public void Hide_IsRefusedWithTenants_OrWhenAlreadyHidden()
    {
        Assert.Null(RoomStatusRules.HideBlocked("room", "Room 1", false, false));
        Assert.Contains("already hidden", RoomStatusRules.HideBlocked("room", "Room 1", true, false));
        Assert.Contains("upcoming move-in", RoomStatusRules.HideBlocked("room", "Room 1", false, true));
        Assert.Null(RoomStatusRules.ShowBlocked("Room 1", true));
        Assert.Contains("not hidden", RoomStatusRules.ShowBlocked("Room 1", false));
    }

    [Fact]
    public void HideNotes_SayNothingIsDeleted()
    {
        Assert.Contains("Nothing is deleted", RoomStatusRules.HideRoomNote("Room 1", 2));
        Assert.Contains("2 beds", RoomStatusRules.HideRoomNote("Room 1", 2));
        Assert.Contains("Show bed again", RoomStatusRules.HideBedNote("Room 1 / Bed A"));
    }
}
