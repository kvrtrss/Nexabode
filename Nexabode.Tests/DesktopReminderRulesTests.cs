using Nexabode.Services;
using Xunit;

public class DesktopReminderRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 6);

    private static Notice N(string category, string title, DateOnly? date = null, bool tip = false) =>
        new() { Category = category, Title = title, Date = date ?? Today, IsTip = tip };

    [Fact]
    public void ANoticelessDay_ShowsNothing() =>
        Assert.Null(DesktopReminderRules.Build(Array.Empty<Notice>(), Today));

    [Fact]
    public void TipsAndBackupNotices_AreNotPopUps() =>
        Assert.Null(DesktopReminderRules.Build(new[]
        {
            N("Tip", "Add a second Owner", tip: true),
            N("Backup", "No backup has been made yet"),
            N("Due soon", "Tenant 1 has \u20B91.00 coming due")
        }, Today));

    [Fact]
    public void OnePaymentDueToday_UsesItsOwnSentence()
    {
        var r = DesktopReminderRules.Build(new[] { N("Due today", "Tenant 1 has \u20B91.00 due today") }, Today);
        Assert.NotNull(r);
        Assert.Equal("Tenant 1 has \u20B91.00 due today", r!.Body);
    }

    [Fact]
    public void SeveralPaymentsDueToday_BecomeOneCount()
    {
        var r = DesktopReminderRules.Build(new[]
        {
            N("Due today", "Tenant 1 has \u20B91.00 due today"),
            N("Due today", "Tenant 2 has \u20B92.00 due today"),
            N("Due today", "Tenant 3 has \u20B93.00 due today")
        }, Today);
        Assert.Equal("3 tenants have payments due today", r!.Body);
    }

    [Fact]
    public void OverdueComesBeforeDueToday()
    {
        var r = DesktopReminderRules.Build(new[]
        {
            N("Due today", "Tenant 1 has \u20B91.00 due today"),
            N("Overdue", "Tenant 2 owes \u20B92.00 past the due date", Today.AddDays(-3))
        }, Today);
        Assert.Equal("Tenant 2 owes \u20B92.00 past the due date\nTenant 1 has \u20B91.00 due today", r!.Body);
    }

    [Fact]
    public void OnlyMovesHappeningToday_Count()
    {
        var r = DesktopReminderRules.Build(new[]
        {
            N("MOVE-IN", "Tenant 3 moves in today"),
            N("MOVE-OUT", "Tenant 4 moves out on Dec 9", Today.AddDays(3))
        }, Today);
        Assert.Equal("Tenant 3 moves in today", r!.Body);
    }

    [Fact]
    public void RemindersDueTodayOrLate_Count_ButNotFutureOnes()
    {
        var r = DesktopReminderRules.Build(new[]
        {
            N("Reminder", "Fix the gate", Today),
            N("Reminder", "Pay the water bill", Today.AddDays(-2)),
            N("Reminder", "Renew the permit", Today.AddDays(2))
        }, Today);
        Assert.Equal("2 of your reminders are due", r!.Body);
    }

    [Fact]
    public void ALongBody_IsCutToFitAPopUp()
    {
        var long1 = N("Reminder", new string('a', 200));
        var r = DesktopReminderRules.Build(new[] { N("Overdue", new string('b', 200), Today.AddDays(-1)), long1 }, Today);
        Assert.True(r!.Body.Length <= 250);
        Assert.EndsWith("\u2026", r.Body);
    }

    [Theory]
    [InlineData("09:00", "09:00")]
    [InlineData("7:30", "09:00")]
    [InlineData("", "09:00")]
    [InlineData(null, "09:00")]
    [InlineData("18:00", "18:00")]
    public void TheTime_IsAlwaysValid(string? input, string expected) =>
        Assert.Equal(expected, DesktopReminderRules.NormalizeTime(input));

    [Theory]
    [InlineData("00:00", "00:00")]   // midnight is allowed
    [InlineData("23:59", "23:59")]   // so is the last minute of the day
    [InlineData("00:05", "00:05")]
    [InlineData("24:00", "09:00")]   // not a real time
    [InlineData("12:60", "09:00")]
    public void AnyTimeOfTheDay_IsAccepted(string input, string expected) =>
        Assert.Equal(expected, DesktopReminderRules.NormalizeTime(input));

    [Theory]
    [InlineData("00", "00", "00:00")]
    [InlineData("07", "05", "07:05")]
    [InlineData("23", "59", "23:59")]
    [InlineData(null, null, "09:00")]
    [InlineData("24", "00", "09:00")]
    [InlineData("12", "60", "09:00")]
    public void ThePickers_MakeOneTime(string? hour, string? minute, string expected) =>
        Assert.Equal(expected, DesktopReminderRules.Compose(hour, minute));
}
