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
}
