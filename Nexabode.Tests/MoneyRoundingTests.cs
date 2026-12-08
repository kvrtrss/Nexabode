using Nexabode.Services;
using Xunit;

public class MoneyRoundingTests
{
    [Theory]
    [InlineData("0.125", "0.12")]    // exactly halfway: round to the even centavo
    [InlineData("0.135", "0.14")]
    [InlineData("2.675", "2.68")]
    [InlineData("2.665", "2.66")]
    [InlineData("-0.125", "-0.12")]
    [InlineData("-0.135", "-0.14")]
    [InlineData("0.1249", "0.12")]   // not a halfway case: nearest centavo
    [InlineData("0.1251", "0.13")]
    [InlineData("100.00", "100.00")]
    public void RoundsToTheNearestCentavo_AndHalvesToEven(string value, string expected)
    {
        Assert.Equal(decimal.Parse(expected), MoneyRounding.Round(decimal.Parse(value)));
    }

    [Fact]
    public void DayBasedRent_UsesTheMoneyRule()
    {
        // 1 of 8 days of 1,000.00 is exactly 125.00; 1 of 8 days of 1.00 is exactly 0.125 -> 0.12
        Assert.Equal(0.12m, MoneyRounding.Round(1m * 1 / 8));
        Assert.Equal(125m, MoneyRounding.Round(1000m * 1 / 8));
    }

    [Theory]
    [InlineData(100, 3)]
    [InlineData(100, 6)]
    [InlineData(1000, 7)]
    [InlineData(0.01, 3)]
    [InlineData(2500.50, 4)]
    public void ASplit_AlwaysAddsUpToTheExactTotal(double total, int count)
    {
        var shares = BillingRules.SplitEvenly((decimal)total, count);

        Assert.Equal(count, shares.Length);
        Assert.Equal((decimal)total, shares.Sum());
        Assert.All(shares, s => Assert.Equal(MoneyRounding.Round(s), s));   // every share is a whole centavo
    }

    [Fact]
    public void ASplit_RoundsEachShareWithTheMoneyRule_AndFirstShareTakesTheDifference()
    {
        // 100 / 6 = 16.666..., each share 16.67; six of them are 100.02, so the first share gives back 0.02
        var shares = BillingRules.SplitEvenly(100m, 6);

        Assert.Equal(16.65m, shares[0]);
        Assert.All(shares.Skip(1), s => Assert.Equal(16.67m, s));
    }

    [Fact]
    public void ASplit_ThatDividesExactly_HasEqualShares()
    {
        Assert.Equal(new[] { 250m, 250m, 250m, 250m }, BillingRules.SplitEvenly(1000m, 4));
    }
}
