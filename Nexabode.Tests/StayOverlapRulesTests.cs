using Nexabode.Services;
using Xunit;

public class StayOverlapRulesTests
{
    [Fact]
    public void TheSameBedAndDates_AreADuplicate()
    {
        var day = new DateOnly(2026, 11, 9);
        Assert.True(StayOverlapRules.IsDuplicate("Room 101 / Bed 1", day, null, "Room 101 / Bed 1", day, null));
    }

    [Fact]
    public void ADifferentBedOrDate_IsNotADuplicate()
    {
        var day = new DateOnly(2026, 11, 9);
        Assert.False(StayOverlapRules.IsDuplicate("Room 101 / Bed 1", day, null, "Room 101 / Bed 2", day, null));
        Assert.False(StayOverlapRules.IsDuplicate("Room 101 / Bed 1", day, null, "Room 101 / Bed 1", day.AddDays(1), null));
        Assert.False(StayOverlapRules.IsDuplicate("Room 101 / Bed 1", day, null, "Room 101 / Bed 1", day, day.AddDays(30)));
    }

    [Theory]
    [InlineData(true, true, "probably a duplicate", "Cancel this stay")]
    [InlineData(true, false, "probably a duplicate", "Ask an Owner")]
    [InlineData(false, true, "overlap", "Cancel this stay if one was entered by mistake")]
    [InlineData(false, false, "overlap", "ask an Owner")]
    public void TheOverlapWarning_PointsEachPersonToWhatTheyCanDo(bool duplicate, bool owner, string a, string b)
    {
        var text = StayOverlapRules.OverlapWarning(duplicate, owner);
        Assert.Contains(a, text);
        Assert.Contains(b, text);
    }

    [Fact]
    public void ForAnOwner_AnExactDuplicateIsNotToldToJustEditTheDates() =>
        Assert.DoesNotContain("correct the dates", StayOverlapRules.OverlapWarning(hasExactDuplicate: true, isOwner: true));

    [Fact]
    public void TheMoveInWarning_NamesTheStaysAndAsksBeforeSaving()
    {
        var text = StayOverlapRules.MoveInWarning("Room 1 / Bed 1 is booked for Maria from 2026-12-08 to 2026-12-08.");
        Assert.Contains("more than one stay record", text);
        Assert.Contains("Room 1 / Bed 1", text);
        Assert.EndsWith("Move in anyway?", text);
    }
}
