using Nexabode.Models;
using Nexabode.Services;
using Xunit;

public class StayChangeBlockedTests
{
    private static RentPlanItem Item(RentAction action) => new()
    {
        Charge = new Charge(),
        Month = new DateOnly(2026, 12, 1),
        Action = action,
        CurrentTotal = 1000m,
        PaidTotal = 1000m,
        NewAmount = 800m
    };

    [Theory]
    [InlineData(RentAction.UpdateInPlace)]
    [InlineData(RentAction.AddAdjustment)]
    [InlineData(RentAction.Void)]
    public void ChangesThatCanBeMadeAutomatically_AreNotBlocked(RentAction action)
    {
        var report = new StayImpactReport();
        report.RentPlan.Add(Item(action));

        Assert.Null(report.BlockedText());
    }

    [Theory]
    [InlineData(RentAction.FlagOverpaid)]
    [InlineData(RentAction.NeedsReview)]
    public void ChangesThatLeavePaidMoneyOutOfStep_AreBlocked(RentAction action)
    {
        var report = new StayImpactReport();
        report.RentPlan.Add(Item(action));

        var text = report.BlockedText();

        Assert.NotNull(text);
        Assert.Contains("December 2026 rent", text);
        Assert.Contains("void that payment", text);
    }
}
