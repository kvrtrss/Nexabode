using Nexabode.Models;
using Nexabode.Services;
using Xunit;

public class BedListRulesTests
{
    private static Bed MakeBed(string room, string? floor, string label) =>
        new Bed { BedLabel = label, Room = new Room { RoomName = room, Floor = floor } };

    private static List<string> Names(IEnumerable<Bed> beds) =>
        beds.Select(b => $"{b.Room.RoomName}/{b.BedLabel}").ToList();

    [Fact]
    public void Order_PutsFloorsInOrderInsteadOfMixingThem()
    {
        var beds = new[]
        {
            MakeBed("Room 301", "3", "Luxury Bed 1"),
            MakeBed("Room 104", "1", "Single Bed 1"),
            MakeBed("Room 204", "2", "Bunk Bed 1"),
            MakeBed("Room 101", "1", "Single Bed 1")
        };

        Assert.Equal(
            new[] { "Room 101/Single Bed 1", "Room 104/Single Bed 1", "Room 204/Bunk Bed 1", "Room 301/Luxury Bed 1" },
            Names(BedListRules.Order(beds)));
    }

    [Fact]
    public void Order_FloorsGoBasementGroundNumbersThenNoFloor()
    {
        var beds = new[]
        {
            MakeBed("No floor room", null, "A"),
            MakeBed("Room 10", "10", "A"),
            MakeBed("Room 2", "2", "A"),
            MakeBed("Ground room", "Ground", "A"),
            MakeBed("Basement room", "Basement", "A")
        };

        Assert.Equal(
            new[] { "Basement room/A", "Ground room/A", "Room 2/A", "Room 10/A", "No floor room/A" },
            Names(BedListRules.Order(beds)));
    }

    [Fact]
    public void Order_RoomsAndBedsInsideAFloorFollowTheirNumbers()
    {
        var beds = new[]
        {
            MakeBed("Room 10", "1", "Bunk Bed 2"),
            MakeBed("Room 2", "1", "Bunk Bed 10"),
            MakeBed("Room 2", "1", "Bunk Bed 9")
        };

        Assert.Equal(
            new[] { "Room 2/Bunk Bed 9", "Room 2/Bunk Bed 10", "Room 10/Bunk Bed 2" },
            Names(BedListRules.Order(beds)));
    }

    [Fact]
    public void Order_TreatsDifferentSpellingsOfOneFloorAsTheSameFloor()
    {
        var beds = new[]
        {
            MakeBed("Room 102", "Floor 1", "A"),
            MakeBed("Room 101", "01", "A")
        };

        Assert.Equal(new[] { "Room 101/A", "Room 102/A" }, Names(BedListRules.Order(beds)));
    }

    [Theory]
    [InlineData("Room 2", "Room 10", -1)]
    [InlineData("Room 10", "Room 2", 1)]
    [InlineData("room 5", "ROOM 5", 0)]
    [InlineData("Room 007", "Room 7", 0)]
    [InlineData("Room 1", "Room 1A", -1)]
    [InlineData("", "A", -1)]
    public void NaturalCompare_ReadsNumbersAsNumbers(string a, string b, int expectedSign) =>
        Assert.Equal(expectedSign, Math.Sign(BedListRules.NaturalCompare(a, b)));
}
