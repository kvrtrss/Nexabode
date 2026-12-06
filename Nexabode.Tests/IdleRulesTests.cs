using Nexabode.Services;
using Xunit;

public class IdleRulesTests
{
    [Fact]
    public void ANewSettingsFile_SignsOutAfterFiveMinutes() =>
        Assert.Equal(5, new AppSettings().IdleTimeoutMinutes);

    [Theory]
    [InlineData(2, 2)]
    [InlineData(30, 30)]
    [InlineData(0, 0)]        // never
    [InlineData(7, 5)]        // not a choice: the default
    [InlineData(-3, 5)]
    [InlineData(9999, 5)]
    public void Normalize_KeepsAChoice_AndReplacesAnythingElseWithTheDefault(int saved, int expected) =>
        Assert.Equal(expected, IdleRules.Normalize(saved));

    [Fact]
    public void NotExpired_JustBeforeTheLimit() =>
        Assert.False(IdleRules.IsExpired(TimeSpan.FromSeconds(299), 5));

    [Fact]
    public void Expired_AtTheLimit() =>
        Assert.True(IdleRules.IsExpired(TimeSpan.FromMinutes(5), 5));

    [Fact]
    public void NeverExpires_WhenTurnedOff() =>
        Assert.False(IdleRules.IsExpired(TimeSpan.FromHours(10), 0));

    [Theory]
    [InlineData(100, null)]   // plenty of time left: no warning
    [InlineData(269, null)]   // 31 s left
    [InlineData(270, 30)]     // warning begins
    [InlineData(285, 15)]
    [InlineData(299, 1)]
    [InlineData(300, null)]   // already expired: the sign-out takes over
    public void TheWarning_CountsDownInTheLast30Seconds(int idleSeconds, int? expected) =>
        Assert.Equal(expected, IdleRules.WarningSecondsLeft(TimeSpan.FromSeconds(idleSeconds), 5));

    [Fact]
    public void NoWarning_WhenTurnedOff() =>
        Assert.Null(IdleRules.WarningSecondsLeft(TimeSpan.FromMinutes(100), 0));

    [Fact]
    public void ClockChange_IsFoundWhenTheTwoClocksDisagree()
    {
        // Both clocks passed one second: nothing changed.
        Assert.False(IdleRules.ClockChanged(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));

        // A little drift, or a UI that was busy for a moment: not a change.
        Assert.False(IdleRules.ClockChanged(TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(1)));
        Assert.False(IdleRules.ClockChanged(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(1)));

        // The date was moved two days forward (Dec 2 to Dec 4) while one second really passed.
        Assert.True(IdleRules.ClockChanged(TimeSpan.FromDays(2) + TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));

        // The date was moved back.
        Assert.True(IdleRules.ClockChanged(TimeSpan.FromDays(-2) + TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));

        // The time was moved an hour either way.
        Assert.True(IdleRules.ClockChanged(TimeSpan.FromHours(1), TimeSpan.FromSeconds(1)));
        Assert.True(IdleRules.ClockChanged(TimeSpan.FromHours(-1), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ClockChangeMessage_TellsThePersonWhy() =>
        Assert.Contains("date or time", IdleRules.ClockChangedMessage);
}
